#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""规则契约统一命令入口（执行包 §7.2 交付接口）。

子命令：
  export          用受控 headless 构建做真对象导出，重建 文档/进度与核查/规则契约/生成/
  check           校验人工输入、契约引用、场景绑定与覆盖范围
  check --generated  只比较不重写；生成物陈旧则退出非 0
  impact          改动 → 契约 → 消费者 → 应跑测试（确定集＋未知集；由派生影响图算，无硬编码表）
  graph           自检派生影响图：符号可定位／过滤器有效／契约非空／相对基线未缩水
  record-evidence 把一次受控运行的报告登记为证据（不执行测试；只认运行清单，不用当前工作区补造）
  verify-evidence 验证某次证据是否可信、是否仍适用（不执行测试、不改规格状态）
  snapshot        拍输入快照（build-and-test.sh 运行前调用，供随后写运行清单）
  finish-run      写运行清单（build-and-test.sh 退出前调用；登记／导出只读它）

退出码：0 校验成功；1 门禁差异／证据不满足；2 参数错误；3 读写／外部工具失败；
        4 构建输入漂移导致证据不可信；5 证据覆盖不全（跑通了但必要场景没跑到，不足以作验收证据）。
        与 build-and-test.sh 的退出码分开解释。

设计纪律（来自执行包）：
  · 语义校验只有一份实现 —— 在 C#（`RuleManagementValidator`）。本脚本只读它写出的
    `生成/validation.json`，不重写一遍语义；Python 只做交叉引用、陈旧检测与影响面。
  · 不引入第三方依赖（仅标准库）。
  · 生成物确定性：本脚本不改写 C# 产物内容，只写指纹 sidecar。
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
GEN = ROOT / "文档" / "进度与核查" / "规则契约" / "生成"
RULES = ROOT / "规则"
LOGS = ROOT / "logs"
EVIDENCE_ROOT = LOGS / "rule-contracts"

# 【S10.3】派生影响图。模块与脚本同目录（`工具/`），`import` 前必须把该目录放进 sys.path——
# 用 `python 工具/规则契约.py` 时脚本所在目录本就在 sys.path[0]，但从别处 import 时不保证。
sys.path.insert(0, str(ROOT / "工具"))
import 契约图  # noqa: E402  （本地工具模块，无第三方依赖）

ARTIFACTS = ["card-abilities.json", "card-abilities.md", "card-abilities.csv", "validation.json",
             "scenario-bindings.json", "contract-consumers.json", "migration.json"]

# 【S10.3】这里曾经有两张硬编码表 `FILE_CONTRACTS`（文件→契约）与 `CONTRACT_SUITES`（契约→套件）。
# 它们已经删掉，改为**派生**：
#   · 文件→契约：`生成/contract-consumers.json`（C# 反射契约注册表得到的消费者符号）
#                  ＋ `工具/契约图.py` 扫 `Script/**/*.cs` 得到的类型→文件索引；
#   · 契约→套件：`生成/scenario-bindings.json`（证据承载套件）
#                  ＋ 契约自带的 `RelatedSuiteFilters`（回归套件，导出时展开成真实套件名）。
# 旧表留档在 `工具/契约图基线.json`，只用于"缩水检测"（派生结果少于基线即红）。


# 【S10.4】`--json` 稳定输出用：把 `out()` 的行同时收进缓冲，命令结束再落盘。
# 决策仍以**退出码**为准（`verdict` 只是给它一个人读的名字），不靠解析自然语言。
_OUT_CAPTURE: list[str] | None = None
_CTX: dict = {"verdict": None}


def out(msg: str = "") -> None:
    if _OUT_CAPTURE is not None:
        _OUT_CAPTURE.append(msg)
    print(msg)


def die(code: int, msg: str) -> "NoReturn":
    out("❌ " + msg)
    sys.exit(code)


def read_json(path: Path):
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except FileNotFoundError:
        return None
    except json.JSONDecodeError as e:
        die(3, f"JSON 解析失败：{path} → {e}")


def current_cost_range() -> dict | None:
    """当前卡池的费用范围（来自导出索引）。**取不到返回 None，不返回 0–0**——
    把"没读到"当成"范围是 0–0"会让 U02 的失效判定变成假绿。"""
    idx = read_json(GEN / "card-abilities.json")
    if not idx:
        return None
    lo, hi = idx.get("costMin"), idx.get("costMax")
    if lo is None or hi is None:
        return None
    return {"min": lo, "max": hi}


def u02_entries(recorded: dict | None, current: dict | None,
                drift: dict[str, list[str]] | None,
                validation_doc: dict | None) -> list[dict]:
    """U02 待更新条目（纯函数：输入全部显式给出，便于用夹具跑到每个分支）。

    四条来源，**都不得当成通过**：
    ① 卡池出现费用 >20 的卡 ⇒ JC083 的「0–20」范围需要重新裁定；
    ② 费用上限已 >20 但导出没把卡入队 ⇒ 导出漏判（否则"队列为空"会被当成"没问题"）；
    ③ 证据记录的费用范围与当前卡池不一致 ⇒ 该证据 Stale，不能再给 U02 背书；
    ④ 卡资源有新增／删除（N02）⇒ 旧费用索引不再代表当前卡池。
       这一条是"新增 21 费资源仍沿用旧证据"的断点：即便旧索引里最大费用还是 19，
       新卡的加入本身就让「卡池不存在 >20 费卡」这个前提失去依据。
    """
    val = validation_doc or {}
    over20 = [c for c in (val.get("costOver20Queue") or []) if c]
    entries: list[dict] = []
    if over20:
        entries.append({
            "reason": "卡池出现费用 >20 的卡，JC083 的 0–20 范围需要重新裁定",
            "cards": over20,
            "owner": "U02",
        })
    elif current and (current.get("max") or 0) > 20:
        entries.append({
            "reason": (f"费用上限已到 {current.get('max')}，但导出的 costOver20Queue 为空 —— "
                       "导出没把 >20 费卡入队（这条不算通过，需修导出）"),
            "current": current,
            "owner": "U02",
        })
    if recorded and current and recorded != current:
        entries.append({
            "reason": "证据记录的费用范围与当前卡池不一致 ⇒ 该证据 Stale，不能给 U02 背书",
            "recorded": recorded,
            "current": current,
            "owner": "U02",
        })
    if drift:
        added = [p for p in (drift.get("added") or []) if p.startswith("Cards/")]
        removed = [p for p in (drift.get("removed") or []) if p.startswith("Cards/")]
        if added or removed:
            entries.append({
                "reason": ("卡池资源有新增／删除 ⇒ 当前费用范围未经导出确认，"
                           "旧证据不得继续为 U02 的 0–20 假设背书"),
                "added": added,
                "removed": removed,
                "owner": "U02",
            })
    return entries


def write_u02_queue(recorded: dict | None, current: dict | None,
                    drift: dict[str, list[str]] | None = None) -> Path:
    """把 U02 待更新队列写到 `生成/u02-queue.json`（内容确定性，不含时间戳，可进版本库比对）。"""
    val = read_json(GEN / "validation.json") or {}
    doc = {
        "schemaVersion": 1,
        "note": ("U02 待更新队列。**这是队列不是豁免**：条目存在即表示 U02 的范围假设已经不可信，"
                 "不得用旧证据合成通过；处理完（重新裁定范围并重跑 export）后条目应自动消失。\n"
                 "本文件由 `python 工具/规则契约.py verify-evidence` 写出，禁止手改。"),
        "costRange": {"recorded": recorded, "current": current},
        "entries": u02_entries(recorded, current, drift, val),
    }
    path = GEN / "u02-queue.json"
    path.write_text(json.dumps(doc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    return path


def known_contracts() -> list[str]:
    """已注册契约 id 的**唯一来源**＝C# 反射导出的契约图。

    S10.3 之前这里是 Python 里的一份常量副本，契约改名/新增时必须记得同步，忘了就"引用合法"变假绿。
    """
    doc = read_json(GEN / "contract-consumers.json")
    if not doc or not (doc.get("contracts") or []):
        die(1, "缺契约图生成物（生成/contract-consumers.json）—— 先跑 "
               "`python 工具/规则契约.py export --run-id <id>`；没有契约清单无法判定引用是否合法")
    return [c.get("contractId") for c in doc["contracts"] if c.get("contractId")]


def sha256(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def now_iso() -> str:
    """UTC 时间戳（带 Z）。只用于运行清单的时间字段，不参与任何判据比较。"""
    return datetime.now(timezone.utc).replace(microsecond=0).isoformat().replace("+00:00", "Z")


def inputs_digest(inputs: dict | None) -> str:
    """输入集合的**单个摘要**：把 {路径: sha} 规范序列化后取 sha256。

    为什么要它：证据轴要回答"这份通过结论还对应现在的代码吗"，逐文件比较要几百毫秒且
    容易在消费方被省略；一个摘要可以被 `check` 直接复算并要求相等，省不掉。
    """
    canon = json.dumps(inputs or {}, ensure_ascii=False, sort_keys=True, separators=(",", ":"))
    return hashlib.sha256(canon.encode("utf-8")).hexdigest()


# 卡资源／卡脚本按后缀纳入指纹。**不是白名单式的"挑几个目录"**：目录会新增（秘社、地区卡
# 就是这样漏掉的），后缀不会。
CARD_INPUT_SUFFIXES = {".tres", ".tscn", ".cs", ".json", ".res", ".gd", ".tbl"}


def card_input_scan(root: Path | None = None) -> tuple[list[Path], list[str]]:
    """扫描 `Cards/` 树，返回 (纳入指纹的文件, 被排除的相对路径＋理由)。

    <para>旧实现只取 `Cards/Data/PlayerCards/**/*.tres` 与 `Cards/Effects/**/*.cs`，
    37 个秘社资源（`Cards/Data/CouncilCards`）、29 个地区资源（`Cards/Data/AreaCards`）、
    37 个秘社脚本（`Cards/Script`）全部不在指纹里——改秘社开局手牌或能力装配，旧证据照样"适用"。
    这不是"范围偏窄"，而是**证据对整类卡失明**。</para>

    <para>排除项只有两类：`Cards/Image/` 下的二进制卡图（只影响表现，不影响规则语义；
    纳入会让每次换图都让证据 Stale，信息量为零），以及 Godot 的 `*.uid` 旁挂文件
    （由引擎按资源内容生成，改它不改行为）。**除此之外不白名单任何目录**：将来 `Cards/` 下
    出现新的资源类型，它会落进返回的 excluded 列表并被 selftest 判红，而不是悄悄漏采。</para>
    """
    root = root or ROOT
    cards = root / "Cards"
    included: list[Path] = []
    excluded: list[str] = []
    if not cards.is_dir():
        return included, excluded
    for p in sorted(cards.rglob("*")):
        if not p.is_file():
            continue
        rel = p.relative_to(root).as_posix()
        if rel.startswith("Cards/Image/") or p.suffix.lower() == ".uid":
            continue
        if p.suffix.lower() in CARD_INPUT_SUFFIXES:
            included.append(p)
        else:
            excluded.append(rel)
    return included, excluded


def uncovered_card_files(root: Path | None = None) -> list[str]:
    """`Cards/` 下**应该**进指纹却没进的资源／脚本（防复发守卫）。

    判据不看目录名，只看后缀：只要它可能是卡数据或卡脚本（`CARD_INPUT_SUFFIXES`），
    又不以 `Cards/Image/` 开头，就必须在 `fingerprint_map()` 里。
    """
    root = root or ROOT
    have = set(fingerprint_map(root=root))
    included, _ = card_input_scan(root)
    return [p.relative_to(root).as_posix() for p in included
            if p.relative_to(root).as_posix() not in have]


def input_files(root: Path | None = None) -> list[Path]:
    """导出与证据所依赖的**全部输入**（N01）。

    <para>此前只采样规则 JSON、卡资源／卡脚本、`Contracts/` 顶层与 `AbilityNodeExporter`，
    结果是改动 `Script/Manager/EffectEngine.cs`（真正决定结算／支付的那一层）**不会**让证据失效：
    文件甚至不进 `fingerprint_map()`。派生影响图能算出"谁消费这个契约"，但验证器从未用它算依赖。</para>

    <para>现在按"能不能改变卡片行为"取全集，而不是按"看起来像规格"取子集：
    引擎／领域逻辑／协议／客户端渲染／测试宿主全在 `Script/` 下，一并纳入；
    构建配置（Godot 工程、SDK 目标、构建脚本）也纳入——换运行时版本同样让旧证据失去意义。
    **二进制不入**：它们由这些源码构建，纳入只会让每次重编译都变 Stale 而信息量为零。</para>
    """
    root = root or ROOT
    files: list[Path] = []
    # ① 人工规格（裁定／承诺／受管范围／缺口）
    files += sorted((root / "规则").glob("*.json"))
    # ② 卡数据与卡脚本：**整个 Cards/ 树**，不是"看起来像玩家卡的子集"
    included, _excluded = card_input_scan(root)
    files += included
    # ③ 引擎／领域／协议／UI／测试宿主：卡片行为的实际执行者
    files += sorted((root / "Script").rglob("*.cs"))
    # ④ 构建与运行配置
    for rel in ("project.godot", "UWPro.csproj", "UWPro.sln",
                "工具/build-and-test.sh", "工具/build-check.sh"):
        p = root / rel
        if p.is_file():
            files.append(p)
    # ⑤ 判定实现（`工具/*.py`）**故意不纳入**：它不是被判定的事实，而是每次都要重跑的判据。
    #    把它混进输入只会让"改了注释／改了报错文案"变成"证据过期"，而证据内容一个字都没变；
    #    真正的风险（判据变松）由 `selftest` 的分项反例和 C# 证据套件负责，不是靠指纹。

    seen: set[str] = set()
    uniq: list[Path] = []
    for p in files:
        if not p.is_file():
            continue
        key = p.relative_to(root).as_posix()
        if key in seen:
            continue
        seen.add(key)
        uniq.append(p)
    return uniq


def fingerprint_map(root: Path | None = None) -> dict[str, str]:
    root = root or ROOT
    return {p.relative_to(root).as_posix(): sha256(p) for p in input_files(root)}


def classify_drift(expected: dict, current: dict) -> dict[str, list[str]]:
    """把双向差集分成 新增／删除／内容变化（N02）。

    只遍历历史 `inputs` 会漏掉"新增文件"：卡池里多了一张 21 费卡，旧输入与产物都没变，
    于是旧证据照旧通过。分类是为了让消息能说清"是新增了卡资源"还是"改了引擎"。
    """
    old, now = set(expected), set(current)
    added = sorted(now - old)
    removed = sorted(old - now)
    changed = sorted(k for k in (old & now) if expected.get(k) != current.get(k))
    return {"added": added, "removed": removed, "changed": changed}


def drift_flat(drift: dict[str, list[str]]) -> list[str]:
    return drift["added"] + drift["removed"] + drift["changed"]


def artifact_map() -> dict[str, str]:
    """生成物的内容摘要。只对**存在**的文件计算：缺失由调用方判为失败。"""
    return {a: sha256(GEN / a) for a in ARTIFACTS if (GEN / a).is_file()}


def git_head() -> str:
    try:
        p = subprocess.run(["git", "rev-parse", "HEAD"], cwd=ROOT,
                           capture_output=True, text=True, encoding="utf-8")
    except OSError:
        return ""
    return p.stdout.strip() if p.returncode == 0 else ""


# ───────────────────────────── 运行清单／绑定（H02）─────────────────────────────
# 问题：`record-evidence` 曾经只检查"报告完成、有逐方法结果"，然后写入**此刻**的
# `git_head()/fingerprint_map()`，并把 `driftDuringRun` 固定写成 `[]`。
# 于是「旧代码跑绿 → 改代码 → 不跑测试 → 用旧报告登记」能生成一份"当前代码通过"的证据。
# 摘要只能证明"报告登记后没被改写"，证明不了"报告是当前代码跑出来的"。
#
# 修法：**运行期自己记账**。`build-and-test.sh` 在编译前拍输入快照，跑完写 `logs/<name>.run.json`
# （运行前后输入＋漂移＋报告摘要＋二进制摘要＋退出码）。登记与导出**只读这份清单**，
# 不接受"用当前工作区补造运行历史"。

def run_manifest_path(report_rel: str) -> Path:
    """报告 `logs/<name>.json` 对应的运行清单 `logs/<name>.run.json`。"""
    return LOGS / (Path(report_rel).stem + ".run.json")


def cmd_snapshot(args) -> int:
    if not args.out:
        die(2, "snapshot 需要 --out <file>")
    dst = Path(args.out)
    if not dst.is_absolute():
        dst = ROOT / dst
    inputs = fingerprint_map()
    if not inputs:
        die(1, "输入集合为空（SCAN.EMPTY）—— 快照无意义")
    doc = {
        "schemaVersion": 1,
        "kind": "input-snapshot",
        "source": "工具/build-and-test.sh",
        "commit": git_head(),
        "takenAt": now_iso(),
        "count": len(inputs),
        "inputs": inputs,
    }
    dst.parent.mkdir(parents=True, exist_ok=True)
    dst.write_text(json.dumps(doc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    out(f"[snapshot] {len(inputs)} 个输入 → {dst}")
    return 0


def cmd_finish_run(args) -> int:
    """把一次受控运行的事实写成清单（由 `build-and-test.sh` 在退出前调用）。"""
    name, report = (args.name or "").strip(), (args.report or "").strip()
    if not name or not report:
        die(2, "finish-run 需要 --name 与 --report")
    before = read_json(Path(args.inputs_before)) if args.inputs_before else None
    if not before or not before.get("inputs"):
        die(1, f"缺运行前输入快照（{args.inputs_before}）—— 本次运行不能作为证据来源")
    after = fingerprint_map()
    drift = classify_drift(before["inputs"], after)
    rp = Path(report)
    if not rp.is_absolute():
        rp = ROOT / report
    binary = Path(args.binary) if args.binary else None
    doc = {
        "schemaVersion": 1,
        "kind": "run",
        "name": name,
        "source": "工具/build-and-test.sh",
        "complete": True,
        "command": args.command or "",
        "exitCode": int(args.exit or 0),
        "commit": git_head(),
        "startedAt": before.get("takenAt"),
        "finishedAt": now_iso(),
        "inputsBefore": before["inputs"],
        "inputsAfter": after,
        "drift": drift_flat(drift),
        "driftDetail": drift,
        "report": rp.relative_to(ROOT).as_posix() if rp.is_relative_to(ROOT) else str(rp),
        "reportSha256": sha256(rp) if rp.is_file() else None,
        "binary": {
            "path": (binary.relative_to(ROOT).as_posix()
                     if binary and binary.is_relative_to(ROOT) else str(binary or "")),
            "sha256": sha256(binary) if binary and binary.is_file() else None,
        },
    }
    dst = run_manifest_path(doc["report"])
    dst.parent.mkdir(parents=True, exist_ok=True)
    dst.write_text(json.dumps(doc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    out(f"[run] 运行清单 → {dst.relative_to(ROOT)}（exit={doc['exitCode']}，"
        f"输入 {len(after)} 个，运行期漂移 {len(doc['drift'])} 处）")
    return 0


def require_run_binding(report_rel: str, report_path: Path) -> dict:
    """读并核对运行清单；不满足就直接拒绝（返回 inputs / drift / run 三件）。

    <para>拒绝的口径分三种，都不许"降级为通过"：</para>
    <list type="number">
    <item>**没有清单**（历史报告）：exit 2 —— 它可以留作历史结果，但不能升级为当前验收。</item>
    <item>**清单与报告对不上**（报告被改写／换过／运行未完成或有失败）：exit 1。</item>
    <item>**运行结束时的输入与当前工作区不一致**：exit 1 —— 这份报告证明的不是当前代码。</item>
    </list>
    """
    rel = report_rel.replace("\\", "/")
    mf_path = run_manifest_path(rel)
    if not mf_path.is_file():
        die(2, f"缺运行清单 {mf_path.relative_to(ROOT).as_posix()} —— 该报告不是受控运行产生的"
               "（或运行早于清单机制）。历史报告只能作为历史结果，**不能升级为当前验收通过**；"
               "请用 `bash 工具/build-and-test.sh <名字>` 重跑后再登记。")
    mf = read_json(mf_path) or {}
    problems: list[str] = []
    if not mf.get("complete"):
        problems.append("运行清单未标记 complete")
    if mf.get("exitCode") not in (0, "0"):
        problems.append(f"记录为 exitCode={mf.get('exitCode')}（非 0 的一轮不得作为证据）")
    if (mf.get("report") or "") != rel:
        problems.append(f"清单指向的报告是 {mf.get('report')}，与登记的 {rel} 不一致")
    if (mf.get("reportSha256") or "") != sha256(report_path):
        problems.append("报告内容与运行时记录的摘要不一致（运行后被改写或换过）")
    if mf.get("drift"):
        problems.append("运行期间输入发生漂移：" + ", ".join((mf.get("drift") or [])[:5]))
    after = mf.get("inputsAfter") or {}
    if not after:
        problems.append("清单没有运行后输入（无法证明这份报告对应哪份代码）")
    else:
        d = classify_drift(after, fingerprint_map())
        if drift_flat(d):
            problems.append("运行结束时的输入与当前工作区不一致 —— 这份报告证明的不是当前代码，请重跑")
            for label, key in (("新增", "added"), ("删除", "removed"), ("内容变化", "changed")):
                if d[key]:
                    problems.append(f"   [{label}] " + ", ".join(d[key][:6]))
    if problems:
        out(f"❌ 运行绑定不成立：{len(problems)} 项")
        for p in problems:
            out("  " + p)
        sys.exit(1)
    return {
        "inputs": after,
        "drift": list(mf.get("drift") or []),
        "run": {
            "name": mf.get("name"),
            "command": mf.get("command"),
            "exitCode": mf.get("exitCode"),
            "commit": mf.get("commit"),
            "startedAt": mf.get("startedAt"),
            "finishedAt": mf.get("finishedAt"),
            "report": mf.get("report"),
            "reportSha256": mf.get("reportSha256"),
            "inputsAfter": after,
            "drift": list(mf.get("drift") or []),
            "binary": mf.get("binary") or {},
            "manifest": mf_path.relative_to(ROOT).as_posix(),
        },
    }


def diff_maps(expected: dict, current: dict) -> list[str]:
    """双向差集：既抓「内容变了」，也抓「新增／删除」。"""
    keys = set(expected) | set(current)
    return sorted(k for k in keys if expected.get(k) != current.get(k))


def load_binding(require_artifacts: bool) -> tuple[dict, list[str]]:
    """读生成绑定（`生成/fingerprint.json`）并做**结构完整性**检查。

    返回 `(fingerprint, problems)`；任何一项缺失都进 problems —— 让调用方明确拒绝，
    而不是在缺字段时退化成空集合（空集合与「全部未变」当前无法区分，这正是 F02 的成因）。
    """
    fp = read_json(GEN / "fingerprint.json")
    problems: list[str] = []
    if fp is None:
        problems.append("生成目录没有 fingerprint.json —— 无法判断绑定了哪份输入（先跑 export）")
        return {}, problems
    inputs = fp.get("inputs") or {}
    if not inputs:
        problems.append("fingerprint.json 的 inputs 为空 —— 空输入集不得视为「无变化」")
    if require_artifacts:
        arts = fp.get("artifacts") or {}
        if not arts:
            problems.append("fingerprint.json 缺 artifacts 摘要（旧格式或未记录）—— 重跑 export")
        else:
            missing = [a for a in ARTIFACTS if a not in arts]
            if missing:
                problems.append("fingerprint.json 未记录产物摘要：" + ", ".join(missing))
    return fp, problems


# ───────────────────────────── 报告 ↔ 方法 ↔ 场景（N03）─────────────────────────────

CASE_PASSED = "passed"


def report_method_index(rep: dict, label: str) -> tuple[dict[tuple[str, str], str], list[str]]:
    """从运行报告抽出 `{(套件,用例): 状态}`，并把"报告里根本没有逐方法流水"判成问题。

    <para>此前只检查 `status=completed` 与 `casesFailed=0`：一份只有
    `{"status":"completed","casesFailed":0}` 的空运行也能当证据。逐方法流水（schema 3 的
    `suites[].methods[]`）是"这条用例真的执行过"的唯一记录，缺了它任何场景都无法被核对。</para>
    """
    problems: list[str] = []
    index: dict[tuple[str, str], str] = {}
    suites = rep.get("suites")
    if not isinstance(suites, list) or not suites:
        problems.append(f"{label} 没有 suites —— 空运行（只有 status／casesFailed）不能证明任何用例执行过")
        return index, problems
    empty: list[str] = []
    for s in suites:
        name = (s or {}).get("name") or ""
        methods = (s or {}).get("methods")
        if not isinstance(methods, list) or not methods:
            empty.append(name or "?")
            continue
        for m in methods:
            mn = (m or {}).get("name") or ""
            if not mn:
                continue
            index[(name, mn)] = ((m.get("status") or "")).strip().lower()
    if empty:
        problems.append(f"{label} 有 {len(empty)} 个套件没有逐方法结果（methods 为空）："
                        f"{', '.join(empty[:5])} —— 报告需为 schema 3，旧报告不得当场景证据")
    return index, problems


def load_scenario_bindings() -> dict:
    doc = read_json(GEN / "scenario-bindings.json")
    if doc is None or not (doc.get("bindings") or []):
        die(1, "缺 生成/scenario-bindings.json（或绑定为空）—— 先跑 export；"
               "没有绑定就无法把场景连到具体用例")
    return doc


def derive_scenarios(bindings_doc: dict, index: dict[tuple[str, str], str]) -> list[dict]:
    """场景结论**只由真实报告派生**：绑定给出 (套件, 用例)，报告给出这轮结果。

    没有第二处"自报 passed"可写入；把场景写成 passed 却不带方法，核不上就报错。
    """
    rows: list[dict] = []
    for b in bindings_doc.get("bindings") or []:
        sid = ((b or {}).get("scenarioId") or "").strip()
        suite = ((b or {}).get("suite") or "").strip()
        method = ((b or {}).get("method") or "").strip()
        if not sid:
            continue
        outcome = index.get((suite, method))
        status = "Passed" if outcome == CASE_PASSED else ("Failed" if outcome else "NotRun")
        rows.append({"scenarioId": sid, "suite": suite, "method": method,
                     "outcome": outcome or "missing", "status": status})
    return rows


def coverage_level(kind: str, rows: list[dict]) -> str:
    """导出成功 / 部分场景 / 完整验收三档，互不冒充（执行包 §10 要求分开报）。"""
    if kind == "export":
        return "export-only"
    if any(r["status"] == "Failed" for r in rows):
        return "scenario-failed"
    if any(r["status"] == "NotRun" for r in rows):
        return "scenario-partial"
    return "scenario-full"


def build_coverage(data: dict, rows: list[dict], level: str, rep_meta: dict,
                   applicable: bool) -> dict:
    """把"结构接入"（migration.json）与"证据结论"（本轮报告）拼成两轴（N04）。

    `migration.json` 的 state 只描述**结构**（有承诺／无承诺／承诺齐全）；本文件给出**证据轴**
    （Passed／Failed／NotRun／NoBinding／ExportOnly，不适用的整轮记 Stale／Untrusted）。
    两轴必须分开看：把"已绑定"读成"已验收"就是 N04 指出的高估。
    """
    mig = read_json(GEN / "migration.json") or {}
    exp_doc = read_json(RULES / "卡片验收承诺.json") or {}
    need: dict[str, list[str]] = {}
    for e in exp_doc.get("expectations") or []:
        eid = (e or {}).get("expectationId")
        if eid:
            need[eid] = list((e or {}).get("requiredScenarios") or [])

    status_by_scn = {r["scenarioId"]: r["status"] for r in rows}
    bound_ids = set(status_by_scn)

    nodes: list[dict] = []
    counts: dict[str, int] = {}
    for c in mig.get("cards") or []:
        for n in (c or {}).get("nodes") or []:
            state = (n or {}).get("state") or ""
            scns: set[str] = set()
            for eid in (n or {}).get("coveredBy") or []:
                scns |= set(need.get(eid) or [])
            if not applicable:
                ev = "Stale" if level == "stale" else ("Untrusted" if level == "untrusted" else "Rejected")
            elif state == "Pending":
                ev = "NoPromise"
            elif data.get("kind") == "export":
                ev = "ExportOnly"
            elif not scns:
                ev = "NoPromiseScenario"
            elif not (scns & bound_ids):
                ev = "NoBinding"
            else:
                sts = [status_by_scn.get(s, "NotRun") for s in sorted(scns)]
                ev = ("Failed" if "Failed" in sts
                      else ("NotRun" if "NotRun" in sts else "Passed"))
            counts[ev] = counts.get(ev, 0) + 1
            nodes.append({"cardUid": (c or {}).get("cardUid"), "path": n.get("path"),
                          "state": state, "evidence": ev})

    mig_path = GEN / "migration.json"
    return {
        "schemaVersion": 1,
        "run": data.get("runId"),
        "kind": data.get("kind"),
        "level": level,
        "applicable": applicable,
        # 【H03】**身份**：消费方（`check`）不能只信 applicable 这个布尔值，必须能用它复算
        # "这份结论对应的证据记录、报告、输入与结构清单还是不是同一批"。
        "evidence": {
            "runId": data.get("runId"),
            "reportSha256": data.get("reportSha256"),
            "inputsDigest": inputs_digest(data.get("inputs") or {}),
            "verdict": level,
        },
        "structure": {
            "migrationSha256": sha256(mig_path) if mig_path.is_file() else None,
            "nodeCount": len(nodes),
        },
        "report": rep_meta,
        "costRange": data.get("costRange"),
        "scenarios": {
            "bound": len(rows),
            "passed": sum(1 for r in rows if r["status"] == "Passed"),
            "failed": sum(1 for r in rows if r["status"] == "Failed"),
            "notRun": sum(1 for r in rows if r["status"] == "NotRun"),
        },
        "details": rows,
        "nodes": nodes,
        "counts": dict(sorted(counts.items())),
        "note": ("证据轴与结构轴正交：`state` 来自 migration.json（只描述接入），`evidence` 来自本轮报告。"
                 "`ExportOnly` 明确表示导出套件成功**不等于**卡片场景通过；`NoBinding` 表示承诺要求的场景"
                 "还没有任何 [Scenario] 绑定（在 规则/场景缺口.json 排队）。"),
    }


def write_coverage(payload: dict, dst_dir: Path) -> tuple[Path, Path]:
    text = json.dumps(payload, ensure_ascii=False, indent=2) + "\n"
    a = dst_dir / "coverage.json"
    a.write_text(text, encoding="utf-8", newline="\n")
    # 稳定副本只在**真实证据目录**下更新：selftest 的夹具目录在 logs/selftest/ 里，
    # 不能让夹具结论覆盖"当前证据轴"这份对外指针。
    stable = EVIDENCE_ROOT / "coverage.json"
    try:
        under = dst_dir.resolve().is_relative_to(EVIDENCE_ROOT.resolve())
    except (OSError, ValueError):
        under = False
    if under:
        stable.parent.mkdir(parents=True, exist_ok=True)
        stable.write_text(text, encoding="utf-8", newline="\n")
    return a, stable


# ───────────────────────────── export ─────────────────────────────

def cmd_export(args) -> int:
    run_id = args.run_id
    if not run_id:
        die(2, "export 需要 --run-id（唯一；禁止覆盖已有结果）")

    log = LOGS / f"{run_id}-export.json"
    if log.exists():
        die(2, f"run-id 已存在：{log} —— 换一个，不要覆盖历史证据")

    out(f"[export] run-id={run_id}")
    from 新增工作门禁 import bash_executable
    cmd = [bash_executable(), "工具/build-and-test.sh", f"{run_id}-export", "--only=RuleManagementExportTests"]
    out("[export] " + " ".join(cmd))
    proc = subprocess.run(cmd, cwd=ROOT)
    if proc.returncode != 0:
        die(3, f"headless 导出失败（build-and-test 退出 {proc.returncode}）——不得冒用旧二进制产物")

    arts = ["card-abilities.json", "card-abilities.md", "card-abilities.csv", "validation.json"]
    missing = [a for a in arts if not (GEN / a).exists()]
    if missing:
        die(3, "导出产物缺失：" + ", ".join(missing))

    # 【H02】输入与漂移来自**运行期清单**（编译前快照 vs 运行后快照），不是"出口处再拍一张"
    report_rel = f"logs/{run_id}-export.json"
    rp = ROOT / report_rel
    if not rp.is_file():
        die(3, f"导出报告不存在：{report_rel} —— 没有运行记录，产物不得当证据")
    binding = require_run_binding(report_rel, rp)
    after = fingerprint_map()
    drift = binding["drift"]
    arts = artifact_map()
    missing_art = [a for a in ARTIFACTS if a not in arts]
    if missing_art:
        die(3, "导出产物摘要不完整（文件未落盘？）：" + ", ".join(missing_art))

    # 【N03】报告必须绑定摘要，且必须能证明"这次导出真的跑了"：
    # 光有 status=completed 与 casesFailed=0 的空报告，此前可以给任何产物背书。
    rep = read_json(rp)
    if not isinstance(rep, dict) or rep.get("status") != "completed":
        die(3, f"导出报告未完成：{report_rel} status={(rep or {}).get('status')}")
    rep_index, rep_problems = report_method_index(rep, report_rel)
    if rep_problems:
        die(3, "；".join(rep_problems))
    if not any(s == "RuleManagementExportTests" for (s, _m) in rep_index):
        die(3, "导出报告里没有 RuleManagementExportTests —— 这些产物不是本次真对象导出写的")
    bad = [f"{s}::{m}" for (s, m), st in rep_index.items() if st != CASE_PASSED]
    if bad:
        die(3, "导出套件有非通过用例：" + ", ".join(bad[:5]))

    payload = {
        "kind": "export",
        "runId": run_id,
        "commit": git_head(),
        "report": report_rel,
        # 【N03】报告摘要进绑定：换掉报告后摘要对不上，证据立即失效
        "reportSha256": sha256(rp),
        # 【公开仓库脱敏】不记录 bash 的绝对路径，否则本机目录随指纹入库
        "command": "bash " + " ".join(cmd[1:]),
        "inputs": after,
        "artifacts": arts,
        "driftDuringRun": drift,
        # 【H02】运行绑定的原始事实（谁跑的、跑前跑后输入、二进制摘要）；verify 会逐项核对
        "run": binding["run"],
        # 【S10.4】把"证据产生时的卡池费用范围"记下来：U02（JC083 只认 0–20）的假设就绑在这里，
        # 卡池一旦出现 >20 费或上限变化，这份证据立即 Stale —— 不能继续拿它给 U02 背书。
        "costRange": current_cost_range(),
    }
    EVIDENCE_ROOT.mkdir(parents=True, exist_ok=True)
    ev = EVIDENCE_ROOT / run_id
    ev.mkdir(exist_ok=True)
    # newline="\n" 与其它产物一致：否则 Windows 下 `Path.write_text` 会把换行翻成 CRLF，
    # 提交后又在检出时被 git 归一化，同一份指纹在"导出后"与"检出后"字节不同（虽不影响 JSON 语义）。
    fp_text = json.dumps(payload, ensure_ascii=False, indent=2) + "\n"
    (ev / "fingerprint.json").write_text(fp_text, encoding="utf-8", newline="\n")
    # 同步一份到生成目录，供 check 绑定当前输入、check --generated 判断陈旧与产物完好
    (GEN / "fingerprint.json").write_text(fp_text, encoding="utf-8", newline="\n")

    if drift:
        out(f"⚠ 导出期间输入漂移 {len(drift)} 个文件，本次证据标 Untrusted：")
        for d in drift[:10]:
            out("   " + d)
        return 4

    idx = read_json(GEN / "card-abilities.json") or {}
    val = read_json(GEN / "validation.json") or {}
    out(f"[export] 卡 {idx.get('cardsLoaded')} 张 / 节点 {idx.get('nodeCount')} 个 / "
        f"失败 {len(idx.get('failures') or [])} / 费用 {idx.get('costMin')}–{idx.get('costMax')}")
    out(f"[export] 校验：裁定 {len(val.get('rulingViolations') or [])} / "
        f"承诺 {len(val.get('expectationViolations') or [])} / "
        f"覆盖 {len(val.get('coverageViolations') or [])}")
    return cmd_check(args)


# ───────────────────────────── 证据轴身份（H03）─────────────────────────────

def coverage_axis_problems(cov_doc: dict, ev_root: Path | None = None, gen: Path | None = None,
                           cur_inputs: dict | None = None) -> list[str]:
    """`check` 消费证据轴时的判据：**按身份复算**，不信 `applicable` 这个布尔值。

    <para>审计的复现顺序是：verify 成功 → 只改报告 → verify 失败（摘要不符）→ 但稳定
    `coverage.json` 仍是 `applicable=true, level=scenario-full` → `check` 继续绿。
    布尔值是缓存，缓存会过期。这里要求：文档里记的指纹摘要、报告摘要、输入摘要、
    结构清单摘要，全部与磁盘上现在的事实一致，才允许把这份结论当作"当前"。</para>
    """
    ev_root = ev_root or EVIDENCE_ROOT
    gen = gen or GEN
    probs: list[str] = []
    label = f"{ev_root.relative_to(ROOT).as_posix() if ev_root.is_relative_to(ROOT) else ev_root}/coverage.json"
    lvl = (cov_doc.get("level") or "")
    if not cov_doc.get("applicable") or lvl in ("stale", "untrusted", "problems", "rejected", "unbound"):
        probs.append(f"[证据轴] {label} 当前为 level={lvl or '<空>'}、applicable={cov_doc.get('applicable')} "
                     f"—— 证据已不适用，重跑 verify-evidence 后再引用")
        return probs
    ev = cov_doc.get("evidence") or {}
    run_id = (cov_doc.get("run") or "").strip()
    fp_run = ev_root / run_id / "fingerprint.json" if run_id else None
    if not run_id:
        probs.append(f"[证据轴] {label} 没有 run —— 无法定位它读的是哪份证据")
        return probs
    if not fp_run.is_file():
        probs.append(f"[证据轴] 指向 run={run_id}，但 {fp_run.relative_to(ROOT).as_posix()} 不存在")
        return probs
    if not ev.get("fingerprintSha256"):
        probs.append(f"[证据轴] {label} 缺身份信息（旧格式）—— 重跑 verify-evidence 生成带身份的指针")
        return probs
    if sha256(fp_run) != ev["fingerprintSha256"]:
        probs.append(f"[证据轴] 证据记录 {run_id}/fingerprint.json 在 verify 之后被改写（摘要不符）")
        return probs
    rec = read_json(fp_run) or {}
    if inputs_digest(rec.get("inputs") or {}) != ev.get("inputsDigest"):
        probs.append(f"[证据轴] {label} 里的输入摘要与该证据记录不一致")
    cur = cur_inputs if cur_inputs is not None else fingerprint_map()
    if inputs_digest(cur) != ev.get("inputsDigest"):
        probs.append(f"[证据轴] 当前输入与 {label} 记录的不一致（代码／卡资源已变）"
                     f"—— 该通过结论已过期，重跑 export 与测试后再 verify")
    rep_rel = (rec.get("report") or "").strip()
    rp = (ROOT / rep_rel) if rep_rel else None
    if not rp or not rp.is_file():
        probs.append(f"[证据轴] 证据引用的报告不存在：{rep_rel or '<空>'}")
    elif (ev.get("reportSha256") or "") != sha256(rp):
        probs.append(f"[证据轴] 报告 {rep_rel} 的内容与 {label} 记录的不一致（被替换或重写）")
    st = cov_doc.get("structure") or {}
    mig = gen / "migration.json"
    if not mig.is_file():
        probs.append("[证据轴] 迁移清单缺失 —— 无法确认两轴同批")
    elif not st.get("migrationSha256"):
        probs.append("[证据轴] 缺结构轴摘要（旧格式）—— 无法确认两轴来自同一批产物")
    elif sha256(mig) != st["migrationSha256"]:
        probs.append("[证据轴] 迁移清单在 verify 之后被重建（结构轴已变）—— 两轴不再同批")
    n_cov = len(cov_doc.get("nodes") or [])
    n_mig = ((read_json(mig) or {}).get("counts") or {}).get("nodes") or 0
    if n_cov != n_mig:
        probs.append(f"[证据轴] {label} 覆盖 {n_cov} 个节点，迁移清单是 {n_mig} 个"
                     f"（两轴不是同一批，拼着读会得出错误结论）")
    return probs


# ───────────────────────────── check ─────────────────────────────

def check_artifact_integrity(fp: dict) -> list[str]:
    """产物必须**存在且与指纹一致**：只比输入不算「生成物无漂移」（F03）。"""
    probs: list[str] = []
    recorded = fp.get("artifacts") or {}
    current = artifact_map()
    for a in ARTIFACTS:
        if a not in current:
            probs.append(f"产物缺失：{a}")
        elif a not in recorded:
            probs.append(f"指纹未记录该产物：{a}")
        elif current[a] != recorded[a]:
            probs.append(f"产物内容与指纹不一致（被手改或被别的输入重建）：{a}")
    return probs


def check_artifact_structure() -> list[str]:
    """产物**内容**必须可用：空扫描／字段缺失／数量自相矛盾都算损坏。"""
    probs: list[str] = []
    idx = read_json(GEN / "card-abilities.json")
    if idx is None:
        probs.append("card-abilities.json 无法读取")
    else:
        nodes = idx.get("nodes")
        if not isinstance(nodes, list) or not nodes:
            probs.append("card-abilities.json 的 nodes 为空（SCAN.EMPTY）")
        elif idx.get("nodeCount") != len(nodes):
            probs.append(f"card-abilities.json 自相矛盾：nodeCount={idx.get('nodeCount')}，"
                         f"实际 nodes={len(nodes)}")
        if idx.get("cardsLoaded", 0) <= 0:
            probs.append("card-abilities.json 的 cardsLoaded 为 0（空扫描）")
        if idx.get("failures"):
            probs.append(f"card-abilities.json 记录导出失败 {len(idx['failures'])} 条 —— 不得当作完好")

    val = read_json(GEN / "validation.json")
    if val is None:
        probs.append("validation.json 无法读取")
    else:
        for key in ("rulingViolations", "expectationViolations", "coverageViolations"):
            if not isinstance(val.get(key), list):
                probs.append(f"validation.json 缺 {key}（校验结果不完整）")

    for a in ("card-abilities.md", "card-abilities.csv"):
        p = GEN / a
        if p.is_file() and p.stat().st_size < 64:
            probs.append(f"{a} 只有 {p.stat().st_size} 字节（疑似被清空）")
    return probs


def cmd_check_generated() -> int:
    fp, binding = load_binding(require_artifacts=True)
    problems = list(binding)
    if not binding:
        problems += check_artifact_integrity(fp)
        problems += check_artifact_structure()
        stale = diff_maps(fp.get("inputs") or {}, fingerprint_map())
        if stale:
            out(f"❌ 生成物陈旧：{len(stale)} 个输入在生成之后发生变化")
            for s in stale[:20]:
                out("   " + s)
            problems.append(f"输入陈旧 {len(stale)} 项")
    if problems:
        out(f"❌ 生成物不可用：{len(problems)} 项")
        for p in problems[:20]:
            out("  " + p)
        return 1
    out("✅ 生成物与当前输入一致、产物完好（无陈旧／无手改）")
    return 0


def contract_binding_problems(bindings_doc: dict | None, bound: set[str] | None = None) -> list[str]:
    """【SYS-07·2026-11-24】契约级"必要场景"必须绑定到真实用例，未绑定即报，且**点名契约 id**。

    <para>为什么单独抽成函数：这条判据现在有两个消费方——`check`（结构轴）与 `selftest`
    的"删掉一条共享场景"负例。判据若各写一份，迟早给出两个答案（一个绿一个红）；而 SYS-07
    要求的正是"删共享场景 ⇒ 验收指向对应的系统契约"，负例必须跑**同一份**实现。</para>

    <para>`bound` 可由调用方传入（`check` 已经在遍历绑定条目时收集过一遍，避免二次扫描）。</para>
    """
    if not bindings_doc:
        return []
    if bound is None:
        bound = {(r or {}).get("scenarioId") for r in (bindings_doc.get("bindings") or [])}
    problems: list[str] = []
    for c in bindings_doc.get("contracts") or []:
        for s in c.get("requiredScenarioIds") or []:
            if s and s not in bound:
                problems.append(f"[{c.get('contractId')}] 契约必要场景 {s} 未绑定"
                                f"（契约级不许进缺口队列）")
    return problems


# ───────────────────── ③.8 包级验收（2026-11-25） ─────────────────────
# 「卡做完了」与「已接入门禁」一直是两本账：台账 `✅已核查` 只证明人工核对过行为，
# 受管范围／承诺只证明已登记 —— 两本账之间原先**没有任何硬链接**，于是一整包（TK）可以
# 零接入、零承诺，照样参加验收而不红。包级状态把「这个包整体通过」变成**必须兑现的声明**：
# 声明 `已通过`，两条轴都要满足 —— ①整包接入（卡级 Managed 或每个顶层效果节点登记＋承诺）；
# ②台账里没有 `🟡/⬜/⛔`（= 没有人还在等核查、没有未开始、没有阻塞）。

CARD_DATA = ROOT / "Cards" / "Data"
LEDGER_DIR = ROOT / "文档" / "进度与核查" / "效果台账"
PKG_STATE = RULES / "包验收状态.json"
PKG_STATES = ("已通过", "未通过")
LEDGER_ROW = re.compile(r"^\|\s*([A-Z][A-Z0-9_]*?)-\d+\s*\|")
LEDGER_STATUS = ("✅ 已核查", "➖ 非效果", "🟡 已接线", "⬜ 未开始", "⛔ 阻塞")
OPEN_STATUS = ("🟡 已接线", "⬜ 未开始", "⛔ 阻塞")


def is_top_level_node_path(path: str) -> bool:
    """顶层效果节点判据（与审计文档同一口径）：`Effects/` 开头，且不在 Actions／Modes／Triggers 子路径下。"""
    if not path or not path.startswith("Effects/"):
        return False
    return not any(seg in path for seg in ("/Actions/", "/Modes/", "/Triggers/"))


def card_packages() -> dict[str, str]:
    """卡 UID → 所属卡包。唯一来源＝模板所在目录（`PlayerCards/<包>/`、`CouncilCards/<包>/`），不靠卡号猜。"""
    mapping: dict[str, str] = {}
    for sub in ("PlayerCards", "CouncilCards"):
        base = CARD_DATA / sub
        if not base.is_dir():
            continue
        for pkg_dir in sorted(base.iterdir()):
            if not pkg_dir.is_dir():
                continue
            for tmpl in pkg_dir.glob("*.tres"):
                uid = tmpl.stem.split("_")[0]
                mapping.setdefault(uid, pkg_dir.name)
    return mapping


def ledger_open_rows() -> dict[str, dict[str, int]]:
    """台账里每张卡尚未收口的行（`🟡/⬜/⛔`）→ `{卡号: {状态: 条数}}`。

    <para>卡号口径与 `EffectLedgerAuditTests` 一致：`MSJC015_yinshi-1` ⇒ `MSJC015`（按第一个 `_` 截断）。
    这里只读状态列，不做语义判断 —— 语义仍只在 C# 与人工核查。</para>
    """
    pending: dict[str, dict[str, int]] = {}
    if not LEDGER_DIR.is_dir():
        return pending
    for path in sorted(LEDGER_DIR.glob("*.md")):
        text = path.read_text(encoding="utf-8-sig")
        for line in text.splitlines():
            if not line.startswith("| "):
                continue
            cells = [c.strip() for c in line.strip().strip("|").split("|")]
            m = LEDGER_ROW.match(line)
            if not m:
                continue
            status = next((c for c in cells if c in LEDGER_STATUS), None)
            if status not in OPEN_STATUS:
                continue
            uid = m.group(1).split("_")[0]
            slot = pending.setdefault(uid, {})
            slot[status] = slot.get(status, 0) + 1
    return pending


def package_admission_problems(idx: dict | None, exps: dict | None,
                               scope: dict | None, states: dict | None) -> list[str]:
    """【包级验收】声明 `已通过` 的包必须两轴齐全；未声明的包直接报（不许"忘了声明"）。

    <para>为什么只查"已通过"的包：未通过的包本来就没有通过宣告，查它等于把历史存量一次性判红。
    这条判据只防**假的通过宣告**，并且拦住"先宣告完成、以后再接入"这种顺序。</para>
    """
    problems: list[str] = []
    if states is None:
        return ["包验收状态文件缺失：规则/包验收状态.json（包能否宣称「整体通过」必须显式登记）"]
    owners = card_packages()
    if not owners:
        return ["卡包归属无法确定：Cards/Data/PlayerCards 下没有模板文件"]

    declared: dict[str, str] = {}
    for p in states.get("packages") or []:
        name = (p or {}).get("package")
        state = (p or {}).get("state")
        if not name:
            problems.append("[包验收] 条目缺 package")
            continue
        if name in declared:
            problems.append(f"[包验收] 包 {name} 重复声明")
        if state not in PKG_STATES:
            problems.append(f"[包验收] 包 {name} 的 state={state} 非法（只允许 {'／'.join(PKG_STATES)}）")
        declared[name] = state
    for name in sorted(set(owners.values()) - set(declared)):
        problems.append(f"[包验收] 包 {name} 没有声明状态（模板目录存在但 规则/包验收状态.json 未登记）")

    nodes = (idx or {}).get("nodes") or []
    tops: dict[str, list[str]] = {}
    for n in nodes:
        path = (n or {}).get("nodePath") or ""
        if is_top_level_node_path(path):
            tops.setdefault(n.get("cardUid"), []).append(path)
    managed = {(c or {}).get("cardUid") for c in (scope or {}).get("cards") or []}
    registered = {((n or {}).get("cardUid"), (n or {}).get("nodePath"))
                  for n in (scope or {}).get("nodes") or []}
    promised = {((e or {}).get("cardUid"), (e or {}).get("nodePath"))
                for e in (exps or {}).get("expectations") or []}
    pending = ledger_open_rows()

    for pkg in sorted(declared):
        if declared[pkg] != "已通过":
            continue
        missing: list[str] = []
        for card in sorted(c for c in tops if owners.get(c) == pkg):
            if card in managed:
                continue
            for path in sorted(tops[card]):
                if (card, path) in registered and (card, path) in promised:
                    continue
                missing.append(f"{card}@{path}")
        if missing:
            head = ", ".join(missing[:8])
            more = f" …其余 {len(missing) - 8} 个" if len(missing) > 8 else ""
            problems.append(f"[包验收] 包 {pkg} 宣告已通过，但 {len(missing)} 个顶层节点未接入"
                            f"（受管范围 nodes 未登记，或没有对应承诺）：{head}{more}")
        open_cards = {c: v for c, v in pending.items() if owners.get(c) == pkg}
        if open_cards:
            bits = []
            for card, counter in sorted(open_cards.items())[:6]:
                tag = "/".join(f"{k.split(' ')[0]}×{n}" for k, n in counter.items())
                bits.append(f"{card}({tag})")
            more = f" …其余 {len(open_cards) - 6} 张" if len(open_cards) > 6 else ""
            problems.append(f"[包验收] 包 {pkg} 宣告已通过，但台账仍有 {len(open_cards)} 张卡未收口"
                            f"（🟡 待人工核查／⬜ 未开始／⛔ 阻塞都不算通过）：{', '.join(bits)}{more}")
    return problems



def cmd_check(args) -> int:
    if args.generated:
        return cmd_check_generated()

    problems: list[str] = []

    rulings = read_json(RULES / "裁定记录.json")
    exps = read_json(RULES / "卡片验收承诺.json")
    idx = read_json(GEN / "card-abilities.json")
    val = read_json(GEN / "validation.json")
    # 【S10.3】契约 id 不再来自 Python 常量，而是 C# 注册表导出的契约图（唯一来源）
    known = set(known_contracts())

    if rulings is None or exps is None:
        die(3, "人工输入文件缺失（规则/裁定记录.json 或 规则/卡片验收承诺.json）")
    if idx is None or val is None:
        die(1, "生成物缺失 —— 先跑 `python 工具/规则契约.py export --run-id <id>`")

    # ⓪ 【F01】校验结果必须绑定**当前输入**：`validation.json` 由 C# 在导出时写出，
    #    Python 不再重写语义；一旦当前输入与之不符，旧结果不得为它背书（否则重复 ID、
    #    改 status、改语义字段都能靠旧 validation.json 过门禁）。
    fp, binding = load_binding(require_artifacts=True)
    if binding:
        out(f"❌ 无法确认校验结果对应当前输入：{len(binding)} 项")
        for p in binding:
            out("  " + p)
        return 1
    drift = classify_drift(fp.get("inputs") or {}, fingerprint_map())
    stale = drift_flat(drift)
    if stale:
        out(f"❌ 校验结果不对应当前输入：{len(stale)} 处差异（新增／删除／内容变化都算）—— "
            f"先重跑 `export`，不要用旧 validation.json 背书")
        for label, key in (("新增", "added"), ("删除", "removed"), ("内容变化", "changed")):
            if drift[key]:
                out(f"   [{label} {len(drift[key])}] " + ", ".join(drift[key][:8]))
        return 1
    integrity = check_artifact_integrity(fp)
    if integrity:
        out(f"❌ 生成物不可用：{len(integrity)} 项")
        for p in integrity[:20]:
            out("  " + p)
        return 1

    # ① C# 唯一语义校验结果必须为空（不在 Python 里重写一遍语义）
    for key, label in (("rulingViolations", "裁定"), ("expectationViolations", "承诺"),
                       ("coverageViolations", "覆盖"), ("managedScopeViolations", "受管范围"),
                       ("scenarioViolations", "场景绑定")):
        items = val.get(key) or []
        for v in items:
            problems.append(f"[{label}] {v.get('recordId')} {v.get('field')} @ {v.get('location')}：{v.get('message')}")

    # ② 空扫描
    if not (exps.get("expectations") or []):
        problems.append("承诺集合为空（SCAN.EMPTY）")
    if not (idx.get("nodes") or []):
        problems.append("能力索引为空（SCAN.EMPTY）")

    # ③ 交叉引用：承诺指向的能力与**节点路径**都必须在真索引里存在
    nodes = idx.get("nodes") or []
    by_card: dict[str, set[str]] = {}
    node_paths: dict[str, set[str]] = {}
    for n in nodes:
        card = n.get("cardUid")
        path = n.get("nodePath")
        if card and path:
            node_paths.setdefault(card, set()).add(path)
        if n.get("kind") not in ("ability", "mode", "cardRule"):
            continue
        key = n.get("effectId") or n.get("cardRuleKey")
        if key:
            by_card.setdefault(card, set()).add(key)
    for e in exps.get("expectations") or []:
        eid = e.get("expectationId")
        card = e.get("cardUid")
        key = e.get("effectId") or e.get("cardRuleKey")
        path = e.get("nodePath")
        if card not in by_card:
            problems.append(f"[{eid}] 卡 {card} 在能力索引中不存在")
        elif key not in by_card[card]:
            problems.append(f"[{eid}] 能力 {key} 在 {card} 的能力索引中不存在")
        if card in node_paths and path and path not in node_paths[card]:
            problems.append(f"[{eid}] 节点路径 {path} 不在 {card} 的真实索引中（不得指向不存在的分支）")
        for c in e.get("contractIds") or []:
            if c not in known:
                problems.append(f"[{eid}] 未注册契约 {c}")
        scns = e.get("requiredScenarios") or []
        if not scns:
            problems.append(f"[{eid}] 缺必要场景")
        if len(set(scns)) != len(scns):
            problems.append(f"[{eid}] 场景 id 重复")

    # ③.5 受管范围必须非空且卡在索引里（覆盖检查的范围来源）
    scope = read_json(RULES / "受管范围.json")
    if scope is None:
        problems.append("受管范围文件缺失：规则/受管范围.json（覆盖检查没有范围来源）")
    else:
        cards = scope.get("cards") or []
        if not cards:
            problems.append("受管范围为空（SCAN.EMPTY）")
        for c in cards:
            uid = (c or {}).get("cardUid")
            if uid and uid not in by_card and uid not in node_paths:
                problems.append(f"[受管范围] 卡 {uid} 在能力索引中不存在")

    # ③.6 【S10.2】场景绑定：契约级必须绑定；缺口队列不得与绑定重叠（陈旧豁免）；孤立缺口报错
    bindings = read_json(GEN / "scenario-bindings.json")
    bound: set[str] = set()
    if bindings is None:
        problems.append("生成物缺失：生成/scenario-bindings.json（先跑 export）")
    else:
        rows = bindings.get("bindings") or []
        if not rows:
            problems.append("场景绑定为空（SCAN.EMPTY）——没有任何用例声明 [Scenario]，证据无从成立")
        for r in rows:
            sid = (r or {}).get("scenarioId")
            if sid:
                bound.add(sid)
            if not (r or {}).get("suite") or not (r or {}).get("method"):
                problems.append(f"[{sid or '<空场景>'}] 绑定条目缺套件名或用例名")
        # 契约级必要场景必须绑定（判据唯一实现；`selftest` 的"删共享场景"负例跑同一份）
        problems += contract_binding_problems(bindings, bound)
    gapscn: dict[str, dict] = {}
    gaps_path = RULES / "场景缺口.json"
    if gaps_path.is_file():
        gd = read_json(gaps_path) or {}
        for g in gd.get("entries") or []:
            sid = (g or {}).get("scenarioId")
            if not sid:
                problems.append("[场景缺口] 条目缺 scenarioId")
                continue
            if sid in bound:
                problems.append(f"[场景缺口] {sid} 已有用例绑定，缺口条目必须删除（陈旧豁免）")
            if not ((g or {}).get("reason") and (g or {}).get("owner")):
                problems.append(f"[场景缺口] {sid} 缺 reason／owner（不可追溯的豁免）")
            if sid.startswith("SCN-CONTRACT-"):
                problems.append(f"[场景缺口] {sid} 是契约级场景，不允许进缺口队列")
            gapscn[sid] = g
    referenced: set[str] = set()
    for e in exps.get("expectations") or []:
        referenced |= set(e.get("requiredScenarios") or [])
    for s in gapscn:
        if s not in referenced:
            problems.append(f"[场景缺口] {s} 没有被任何承诺引用（孤立豁免）")
    out(f"[场景] 绑定 {len(bound)} 个场景（{len([r for r in (bindings or {}).get('bindings') or []])} 条）"
        f" / 缺口队列 {len(gapscn)} 条")

    # ③.7 【N04／H03】证据轴若存在，必须与结构轴同批，且**按身份复算**（不能只信缓存的布尔值）
    cov_doc = read_json(EVIDENCE_ROOT / "coverage.json")
    if cov_doc:
        problems += coverage_axis_problems(cov_doc)

    # ③.8 【包级验收】宣告"已验收"的包必须整包接入 —— 否则"卡做完了"可以永远不等"接入门禁"
    pkg_states = read_json(PKG_STATE)
    problems += package_admission_problems(idx, exps, scope, pkg_states)
    if pkg_states:
        done_pkgs = [p.get("package") for p in pkg_states.get("packages") or []
                     if (p or {}).get("state") == "已通过"]
        out(f"[包验收] 已通过 {len(done_pkgs)} 个包"
            + (f"（{', '.join(done_pkgs)}）" if done_pkgs else "（其余包未宣告通过，不参与本判据）"))

    # ④ 裁定引用：scope 指向的卡必须存在；关联契约／承诺必须存在（N05：后续裁定入库后不再散落在执行记录里）
    exp_ids = {e.get("expectationId") for e in exps.get("expectations") or []}
    for r in rulings.get("rulings") or []:
        scope = r.get("scope") or {}
        card = scope.get("cardUid")
        rid = r.get("rulingId")
        if card and card not in by_card:
            problems.append(f"[{rid}] scope.cardUid={card} 在能力索引中不存在")
        for cid in r.get("contractIds") or []:
            if cid not in known:
                problems.append(f"[{rid}] 关联契约 {cid} 未注册（关联引用不得指向不存在的契约）")
        for eid in r.get("expectationIds") or []:
            if eid not in exp_ids:
                problems.append(f"[{rid}] 关联承诺 {eid} 不存在")

    if problems:
        out(f"❌ 校验失败：{len(problems)} 项")
        for p in problems[:40]:
            out("  " + p)
        if len(problems) > 40:
            out(f"  …其余 {len(problems) - 40} 项省略")
        return 1

    out(f"✅ 校验通过：裁定 {len(rulings.get('rulings') or [])} 条 / "
        f"承诺 {len(exps.get('expectations') or [])} 条 / 能力节点 {len(nodes)} 个")
    return 0


# ───────────────────────────── impact ─────────────────────────────

def git_changed(ref: str) -> list[str]:
    try:
        p = subprocess.run(["git", "-c", "core.quotepath=false", "diff", "--name-only", ref],
                           cwd=ROOT, capture_output=True, text=True, encoding="utf-8")
    except OSError as e:
        die(3, f"git 调用失败：{e}")
    if p.returncode != 0:
        die(3, f"git diff 失败：{p.stderr.strip()}")
    return [l.strip().replace("\\", "/") for l in p.stdout.splitlines() if l.strip()]


def cmd_impact(args) -> int:
    # `--files` 用于重放/自测：直接给改动清单，不依赖 git 状态（判据必须可复现，不能只能靠"碰巧改了某文件"）
    if getattr(args, "files", None):
        changed = [x.strip().replace("\\", "/") for x in args.files.split(",") if x.strip()]
    else:
        changed = git_changed(args.diff or "HEAD")
    idx = read_json(GEN / "card-abilities.json")
    if idx is None:
        die(1, "生成物缺失 —— 先跑 export；没有真索引无法判断影响面（不得返回空集当安全）")

    # 【S10.3】影响图派生（契约图 ＋ 场景绑定）：不再读任何硬编码表
    graph = 契约图.build()
    all_contracts = set(graph["contracts"])
    scenario_suites = graph.get("scenarioSuites") or {}

    contracts: set[str] = set()
    cards: set[str] = set()
    unknown: list[str] = []

    card_contracts: dict[str, set[str]] = {}
    for n in idx.get("nodes") or []:
        for c in n.get("contractIds") or []:
            card_contracts.setdefault(n.get("cardUid"), set()).add(c)

    # 承诺里声明的 contractIds 也算（**人写的"这张卡受哪个契约管辖"**）。
    # 只看能力索引会漏：索引按节点标注，JC055 的减费节点就没带 COST.SHARED_ONESHOT，
    # 但承诺 EXP-JC055-B 明确写了它——改这张卡却不建议跑费用套件就是漏跑。
    exp_doc = read_json(RULES / "卡片验收承诺.json") or {}
    for e in exp_doc.get("expectations") or []:
        uid = e.get("cardUid")
        if not uid:
            continue
        for c in e.get("contractIds") or []:
            card_contracts.setdefault(uid, set()).add(c)

    # 卡 → 承诺场景 → 承载套件：改一张卡时，**证明它的那些套件**必须跑（不只是它所属契约的套件）
    card_scenarios: dict[str, set[str]] = {}
    for e in exp_doc.get("expectations") or []:
        uid = e.get("cardUid")
        if not uid:
            continue
        card_scenarios.setdefault(uid, set()).update(e.get("requiredScenarios") or [])

    card_suites: dict[str, set[str]] = {}

    def add_card(uid: str) -> None:
        cards.add(uid)
        contracts.update(card_contracts.get(uid, set()))
        for scn in card_scenarios.get(uid, set()):
            for s in scenario_suites.get(scn, []):
                card_suites.setdefault(uid, set()).add(s)

    for f in changed:
        # ① 卡脚本／卡数据（先判，避免被通用前缀吞掉）
        m = re.match(r"Cards/Effects/PlayerCards/[A-Z]{2}/([A-Z]{2}\d{3})_", f)
        if m:
            add_card(m.group(1))
            continue
        m = re.match(r"Cards/Data/PlayerCards/[A-Z]{2}/(Z?[A-Z]{2}\d{3})_", f)
        if m:
            uid = m.group(1)
            add_card(uid[2:] if uid.startswith("ZH") else uid)
            continue

        # ② 人工规格与契约定义：影响**全部**契约
        if f.startswith("规则/") or f.startswith("Script/Data/Effects/Contracts/"):
            contracts |= all_contracts
            continue
        if f.startswith("Script/Tests/"):
            # 测试侧改动不改变契约语义，但会改变绑定；由 fast 层兜住
            continue
        if f.startswith("文档/") or f.startswith("logs/") or f.startswith(".workbuddy/"):
            continue

        # ③ 框架代码：查派生图（消费者符号 → 类型 → 文件）
        hit = graph["fileContracts"].get(f)
        if hit:
            contracts |= set(hit)
            continue
        unknown.append(f)

    suites: list[str] = []
    for c in sorted(contracts):
        for s in (graph["contractSuites"].get(c) or {}).get("suites") or []:
            if s not in suites:
                suites.append(s)
    card_hit: list[str] = []
    for uid in sorted(card_suites):
        for s in sorted(card_suites[uid]):
            if s not in suites:
                suites.append(s)
                card_hit.append(f"{s}（{uid} 的场景证据）")

    if unknown:
        suites.append("--tier=fast")
        suites.append("<未知依赖：建议分片或全量>")

    payload = {
        "diffRef": args.diff or "HEAD",
        "changedFiles": changed,
        "contracts": sorted(contracts),
        "cards": sorted(cards),
        "knownSuites": suites,
        "unknownDependencies": unknown,
        # 派生图的健康度也进 JSON：调用方不必解析自然语言
        "graph": {
            "contracts": len(all_contracts),
            "filesMapped": len(graph["fileContracts"]),
            "typesIndexed": graph["generatedFrom"].get("typesIndexed"),
            "unresolvedConsumers": graph["unresolved"],
            "emptyContracts": graph["emptyContracts"],
        },
        "advice": "unknownDependencies 非空 ⇒ 保守扩大到分片／全量，不得当作安全空集；"
                  "graph.unresolvedConsumers 非空 ⇒ 影响面可能不全，同样扩大",
    }
    if args.json:
        Path(args.json).write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n",
                                   encoding="utf-8")
        out(f"[impact] 写入 {args.json}")

    out(f"[impact] 改动 {len(changed)} 个文件 → 契约 {len(contracts)} 个 / 卡 {len(cards)} 张 / "
        f"未知依赖 {len(unknown)} 个")
    for c in sorted(contracts):
        out(f"  契约 {c}")
    if suites:
        out("  建议套件：" + ", ".join(suites))
    if graph["unresolved"]:
        out(f"  ⚠ 契约图有 {len(graph['unresolved'])} 个消费者符号解析不到文件"
            f"（如 {graph['unresolved'][0]['symbol']}）—— 影响面可能不全，建议分片或全量")
    if unknown:
        out("  ⚠ 未知依赖（保守扩大）：" + ", ".join(unknown[:10]))
        return 1
    return 1 if graph["unresolved"] else 0


# ───────────────────────────── selftest（S10.5）─────────────────────────────

def cmd_selftest(args) -> int:
    """用**临时夹具**把证据机制自己跑一遍，产出稳定 JSON 给 C# 套件读。

    <para>为什么不是"再写一份判定"：这里调用的都是**真实命令**（`impact`／`verify-evidence`／
    `export` 的重复 run-id 守卫／`契约图.build`），只是把输入换成夹具。夹具全在
    `logs/selftest/<run-id>/` 下，**不写真实证据目录**（`logs/rule-contracts/`）。</para>

    <para>判据分级：`pass`（真跑且符合预期）／`fail`／`skipped`（前置条件不存在，必须写 reason——
    跳过不等于通过，C# 套件要求每条都有 status，且 skipped 必须带 reason）。</para>
    """
    run_id = args.run_id
    if not run_id:
        die(2, "selftest 需要 --run-id（唯一；写到 logs/selftest/<run-id>/）")
    box = LOGS / "selftest" / run_id
    if box.exists():
        die(2, f"run-id 已存在：{box} —— 换一个，不要覆盖历史夹具")
    box.mkdir(parents=True)

    items: list[dict] = []

    def add(item_id: str, status: str, detail: str = "", **extra) -> None:
        entry = {"id": item_id, "status": status, "detail": detail}
        entry.update(extra)
        items.append(entry)

    def run_quiet(argv: list[str]) -> tuple[int, list[str]]:
        """跑一条真实命令并收集输出（保持控制台不可见，避免污染 selftest 的输出）。"""
        global _OUT_CAPTURE
        prev = _OUT_CAPTURE
        _OUT_CAPTURE = []
        try:
            code = main(argv)
            lines = list(_OUT_CAPTURE or [])
        except SystemExit as e:      # die() 走的是 sys.exit
            code = int(e.code or 0)
            lines = list(_OUT_CAPTURE or [])
        finally:
            _OUT_CAPTURE = prev
        return code, lines

    def impact(files: list[str], tag: str) -> tuple[int, dict]:
        dst = box / f"impact-{tag}.json"
        code, _ = run_quiet(["impact", "--files", ",".join(files), "--json", str(dst)])
        return code, (read_json(dst) or {})

    # ① 改一个目标消费者 ⇒ 只命中它所属契约
    #
    # 【2026-11-24·SYS-07】期望值原先写死 `["TARGET.ELIGIBILITY"]`，但 `TargetValidity.cs` 里的
    # `TargetValidity.CheckRestrictions` **同时**是 `FILTER.CURRENT_KEYWORD` 的已接线消费者
    # （关键词限制读当前有效关键词，见注册表），故按文件取影响面必然命中两条契约——这是
    # "一个文件挂多个契约消费者"的**合法**形态，不是判据失效。判据本意是"不得扩散到全部契约"，
    # 故改为**精确集合**：再来第三条契约消费该文件时必须显式确认并更新本夹具（扩散会被看见）。
    code, p = impact(["Script/Manager/TargetValidity.cs"], "target")
    expect_target = {"TARGET.ELIGIBILITY", "FILTER.CURRENT_KEYWORD"}
    got = set(p.get("contracts") or [])
    ok = code == 0 and got == expect_target
    add("IMPACT-TARGET-CONSUMER", "pass" if ok else "fail",
        f"contracts={p.get('contracts')}（期望 {sorted(expect_target)}：该文件挂着目标资格与关键词筛选"
        f"两条契约的消费者，不得扩散到全部）", exitCode=code)

    # ② 改人工裁定 ⇒ 影响全部契约（规格来源变了，不能只算某个契约）
    code, p = impact(["规则/裁定记录.json"], "rules")
    ok = code == 0 and len(p.get("contracts") or []) == len(known_contracts())
    add("IMPACT-RULING-ALL", "pass" if ok else "fail",
        f"contracts={len(p.get('contracts') or [])}／全部={len(known_contracts())}", exitCode=code)

    # ③ 改一张卡 ⇒ 命中该卡，且带上它受管辖的共享契约（JC055 的费用共享）
    code, p = impact(["Cards/Effects/PlayerCards/JC/JC055_annisiduola.cs"], "card")
    ok = (code == 0 and p.get("cards") == ["JC055"]
          and "COST.SHARED_ONESHOT" in (p.get("contracts") or []))
    add("IMPACT-CARD-SCOPED", "pass" if ok else "fail",
        f"cards={p.get('cards')} contracts={p.get('contracts')}", exitCode=code)

    # ④ 未知依赖 ⇒ 非 0 且明确列出（不得当安全空集）
    code, p = impact(["Script/Net/__no_such_file__.cs"], "unknown")
    ok = code == 1 and (p.get("unknownDependencies") or [])
    add("IMPACT-UNKNOWN-EXPANDS", "pass" if ok else "fail",
        f"exit={code} unknown={p.get('unknownDependencies')}", exitCode=code)

    # ⑤ 只改旧报告/文档 ⇒ 不冒充语义变更
    code, p = impact(["文档/设计/规则统一管理-S10S11制作计划-2026-11-15.md", "logs/x.txt"], "docs")
    ok = code == 0 and not (p.get("contracts") or []) and not (p.get("unknownDependencies") or [])
    add("IMPACT-DOCS-NO-SEMANTICS", "pass" if ok else "fail",
        f"exit={code} contracts={p.get('contracts')} unknown={p.get('unknownDependencies')}",
        exitCode=code)

    # ⑥ 运行期漂移 ⇒ Untrusted（exit 4），与 Stale 明确分开
    fx_drift = box / "evidence-drift"
    code = _make_fixture_evidence(fx_drift, drift=True, cost_range=current_cost_range())
    if code != 0:
        add("EVIDENCE-UNTRUSTED", "skipped", "夹具条件不足（无当前导出可引用）")
    else:
        dst = box / "verify-drift.json"
        rc, _ = run_quiet(["verify-evidence", "--run", str(fx_drift), "--json", str(dst)])
        verdict = (read_json(dst) or {}).get("verdict")
        ok = rc == 4 and verdict == "untrusted"
        add("EVIDENCE-UNTRUSTED", "pass" if ok else "fail",
            f"exit={rc} verdict={verdict}（期望 4/untrusted）", exitCode=rc)

    # ⑦ 费用范围漂移 ⇒ Stale（exit 1）＋ U02 队列条目
    fx_cost = box / "evidence-cost-drift"
    now = current_cost_range()
    fake = None if not now else {"min": now["min"], "max": now["max"] + 1}
    code = _make_fixture_evidence(fx_cost, drift=False, cost_range=fake)
    if code != 0:
        add("EVIDENCE-U02-STALE", "skipped", "夹具条件不足（无当前导出可引用）")
    else:
        dst = box / "verify-cost.json"
        rc, _ = run_quiet(["verify-evidence", "--run", str(fx_cost), "--json", str(dst)])
        verdict = (read_json(dst) or {}).get("verdict")
        q = read_json(GEN / "u02-queue.json") or {}
        queued = any("费用范围" in (e.get("reason") or "") for e in (q.get("entries") or []))
        ok = rc == 1 and verdict == "stale" and queued
        add("EVIDENCE-U02-STALE", "pass" if ok else "fail",
            f"exit={rc} verdict={verdict} queued={queued}（期望 1/stale/入队）", exitCode=rc)

    # ⑦.4 【H01】采样面必须覆盖 Cards 全树（秘社／地区卡与卡脚本都曾整类漏采）
    included, excluded = card_input_scan()
    miss_card = uncovered_card_files()
    dirs: set[str] = set()
    for p in included:
        parts = p.relative_to(ROOT).parts
        for n in (2, 3):
            if len(parts) > n:
                dirs.add("/".join(parts[:n]))
    need_dirs = {"Cards/Data/PlayerCards", "Cards/Data/CouncilCards",
                 "Cards/Data/AreaCards", "Cards/Effects", "Cards/Script"}
    ok = (not miss_card and need_dirs <= dirs and not excluded)
    add("INPUT-CARD-TREE-COVERED", "pass" if ok else "fail",
        f"纳入 {len(included)} 个卡文件／目录命中 {sorted(need_dirs - dirs)} 缺 ／ "
        f"应采未采 {len(miss_card)} 个／未识别的卡文件 {len(excluded)} 个"
        + (f"（{excluded[:3]}）" if excluded else ""))

    # ⑦.5 【N02】新增／删除输入文件必须让证据失效（双向比较，不是只遍历历史清单）
    tmp = box / "input-scan"
    (tmp / "Cards" / "Data" / "PlayerCards" / "JC").mkdir(parents=True)
    (tmp / "Cards" / "Data" / "PlayerCards" / "JC" / "JC900_a.tres").write_text(
        "[gd_resource]\ncost = 3\n", encoding="utf-8")
    scan_before = fingerprint_map(root=tmp)
    (tmp / "Cards" / "Data" / "PlayerCards" / "JC" / "JC901_b.tres").write_text(
        "[gd_resource]\ncost = 21\n", encoding="utf-8")
    scan_after = fingerprint_map(root=tmp)
    d_add = classify_drift(scan_before, scan_after)
    ok = d_add["added"] == ["Cards/Data/PlayerCards/JC/JC901_b.tres"] and not d_add["removed"]
    add("INPUT-ADDED-FILE-STALE", "pass" if ok else "fail",
        f"added={d_add['added']}（新增 21 费资源必须落进差异集）")
    scan_del = {k: v for k, v in scan_after.items() if "JC901" not in k}
    d_del = classify_drift(scan_after, scan_del)
    ok = d_del["removed"] == ["Cards/Data/PlayerCards/JC/JC901_b.tres"]
    add("INPUT-REMOVED-FILE-STALE", "pass" if ok else "fail",
        f"removed={d_del['removed']}")

    # ⑦.6 【N03】空运行（只有 status／casesFailed）不得给任何东西背书
    fx_empty = box / "evidence-empty-run"
    code = _make_bad_report_evidence(fx_empty, "empty")
    if code != 0:
        add("EVIDENCE-EMPTY-RUN-REJECTED", "skipped", "夹具条件不足（无当前报告可复制）")
    else:
        dstj = box / "verify-empty.json"
        rc, _ = run_quiet(["verify-evidence", "--run", str(fx_empty), "--json", str(dstj)])
        doc = read_json(dstj) or {}
        verdict = doc.get("verdict")
        # 明细在 JSON 的 lines 里：`--json` 内部会自己捕获一次输出，外层 run_quiet 只拿到收尾提示
        named = any("没有 suites" in l for l in (doc.get("lines") or []))
        add("EVIDENCE-EMPTY-RUN-REJECTED",
            "pass" if (rc == 1 and verdict == "problems" and named) else "fail",
            f"exit={rc} verdict={verdict} 点名无逐方法流水={named}（期望 1/problems）", exitCode=rc)

    # ⑦.7 【N03】自报"从未运行过的场景"必须被拒（不能靠 scnearios 里的 passed 充数）
    fx_scn = box / "evidence-fake-scenario"
    code = _make_bad_report_evidence(fx_scn, "fake-scenario")
    if code != 0:
        add("EVIDENCE-FAKE-SCENARIO-REJECTED", "skipped", "夹具条件不足（无当前报告可复制）")
    else:
        dstj = box / "verify-fake-scenario.json"
        rc, _ = run_quiet(["verify-evidence", "--run", str(fx_scn), "--json", str(dstj)])
        doc = read_json(dstj) or {}
        verdict = doc.get("verdict")
        named = any("SCN-NEVER-RAN" in l for l in (doc.get("lines") or []))
        add("EVIDENCE-FAKE-SCENARIO-REJECTED",
            "pass" if (rc == 1 and verdict == "problems" and named) else "fail",
            f"exit={rc} verdict={verdict} 点名该场景={named}（期望 1/problems）", exitCode=rc)

    # ⑦.8 【N03/N04】导出证据必须自报"export-only"，不得冒充卡片场景验收
    fx_ok = box / "evidence-export-only"
    rec_cost = current_cost_range()   # 用当前事实，不用可能过期的导出记录（否则夹具先被判 stale）
    code = _make_fixture_evidence(fx_ok, drift=False, cost_range=rec_cost)
    if code != 0:
        add("EVIDENCE-EXPORT-ONLY", "skipped", "夹具条件不足（无当前导出可引用）")
    else:
        dstj = box / "verify-export-only.json"
        rc, lines = run_quiet(["verify-evidence", "--run", str(fx_ok), "--json", str(dstj)])
        cov = read_json(fx_ok / "coverage.json") or {}
        ok = (rc == 0 and (read_json(dstj) or {}).get("verdict") == "pass"
              and cov.get("level") == "export-only")
        add("EVIDENCE-EXPORT-ONLY", "pass" if ok else "fail",
            f"exit={rc} level={cov.get('level')}（期望 0/export-only）", exitCode=rc)

    # ⑦.9 【H02】没有运行时绑定的"历史报告"不得升级为当前验收
    fx_unbound = box / "evidence-unbound"
    code = _make_fixture_evidence(fx_unbound, drift=False, cost_range=rec_cost)
    if code != 0:
        add("EVIDENCE-UNBOUND-REJECTED", "skipped", "夹具条件不足（无当前报告可复制）")
    else:
        fp_u = read_json(fx_unbound / "fingerprint.json") or {}
        fp_u.pop("run", None)
        (fx_unbound / "fingerprint.json").write_text(
            json.dumps(fp_u, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
        dstj = box / "verify-unbound.json"
        rc, _ = run_quiet(["verify-evidence", "--run", str(fx_unbound), "--json", str(dstj)])
        doc = read_json(dstj) or {}
        named = any("run 运行时绑定" in l for l in (doc.get("lines") or []))
        add("EVIDENCE-UNBOUND-REJECTED",
            "pass" if (rc == 1 and doc.get("verdict") == "problems" and named) else "fail",
            f"exit={rc} verdict={doc.get('verdict')} 点名缺运行绑定={named}（期望 1/problems）",
            exitCode=rc)

    # ⑦.10 【H03】顺序反例：verify 成功 → 报告被改 → verify 失败 ⇒ 当前证据轴必须不可继续通过
    fx_root = box / "evroot"
    fx_root.mkdir()
    fx_ax = fx_root / "axis"
    code = _make_fixture_evidence(fx_ax, drift=False, cost_range=rec_cost)
    if code != 0:
        add("EVIDENCE-REJECTION-INVALIDATES-AXIS", "skipped", "夹具条件不足（无当前导出可引用）")
    else:
        global EVIDENCE_ROOT
        prev_ev = EVIDENCE_ROOT
        try:
            EVIDENCE_ROOT = fx_root
            rc1, _ = run_quiet(["verify-evidence", "--run", str(fx_ax)])
            good = (read_json(fx_root / "coverage.json") or {}).get("applicable")
            rep_file = fx_ax / "run.json"
            rep_file.write_text(rep_file.read_text(encoding="utf-8") + " ", encoding="utf-8")
            rc2, _ = run_quiet(["verify-evidence", "--run", str(fx_ax)])
            now_cov = read_json(fx_root / "coverage.json") or {}
        finally:
            EVIDENCE_ROOT = prev_ev
        probs = coverage_axis_problems(now_cov, ev_root=fx_root)
        ok = (rc1 == 0 and good is True and rc2 == 1
              and now_cov.get("applicable") is False and now_cov.get("level") == "rejected"
              and probs)
        add("EVIDENCE-REJECTION-INVALIDATES-AXIS", "pass" if ok else "fail",
            f"先验 exit={rc1}/applicable={good}，改报告后 exit={rc2}/"
            f"level={now_cov.get('level')}/applicable={now_cov.get('applicable')}，"
            f"消费方复算出 {len(probs)} 项（期望 0/True → 1/rejected/False 且消费方报错）",
            exitCode=rc2)

    # ⑦.11 【H02】旧报告 + 新代码：登记必须拒绝（这是审计复现的那条路径）
    old_name = f"selftest-{run_id}-old-report"
    old_rep = LOGS / f"{old_name}.json"
    src_rep_rel = (read_json(GEN / "fingerprint.json") or {}).get("report") or ""
    src_rep = ROOT / src_rep_rel if src_rep_rel else None
    if not src_rep or not src_rep.is_file():
        add("RECORD-OLD-REPORT-REJECTED", "skipped", "夹具条件不足（无当前报告可复制）")
    else:
        shutil.copyfile(src_rep, old_rep)
        cur_inputs = fingerprint_map()
        # 清单声称"跑完时是另一份输入"，等价于"报告来自旧代码"
        stale_inputs = dict(cur_inputs)
        first = sorted(stale_inputs)[0]
        stale_inputs[first] = "0" * 64
        (LOGS / f"{old_name}.run.json").write_text(json.dumps({
            "schemaVersion": 1, "kind": "run", "name": old_name, "complete": True,
            "command": "fixture", "exitCode": 0, "commit": git_head(),
            "startedAt": None, "finishedAt": None,
            "inputsBefore": stale_inputs, "inputsAfter": stale_inputs,
            "drift": [], "driftDetail": {"added": [], "removed": [], "changed": []},
            "report": f"logs/{old_name}.json", "reportSha256": sha256(old_rep),
            "binary": {},
        }, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
        rc, _ = run_quiet(["record-evidence", "--run-id", f"{run_id}-old-report",
                           "--report", f"logs/{old_name}.json", "--check-only"])
        old_rep.unlink(missing_ok=True)
        (LOGS / f"{old_name}.run.json").unlink(missing_ok=True)
        add("RECORD-OLD-REPORT-REJECTED", "pass" if rc == 1 else "fail",
            f"exit={rc}（期望 1：运行后输入与当前工作区不一致，拒绝登记）", exitCode=rc)

    # ⑧ run-id 唯一：同名标签不得覆盖历史
    existing = LOGS / f"{run_id}-export.json"
    existing.write_text("{}\n", encoding="utf-8")
    rc, lines = run_quiet(["export", "--run-id", run_id])
    existing.unlink(missing_ok=True)
    ok = rc == 2 and any("run-id 已存在" in l for l in lines)
    add("EXPORT-RUNID-UNIQUE", "pass" if ok else "fail",
        f"exit={rc}（期望 2 且提示 run-id 已存在）", exitCode=rc)

    # ⑨ 未执行场景不得由同套件补齐：契约必要场景必须逐条绑定
    bind = read_json(GEN / "scenario-bindings.json") or {}
    bound = {b.get("scenarioId") for b in (bind.get("bindings") or [])}
    missing = [s for c in (bind.get("contracts") or [])
               for s in (c.get("requiredScenarioIds") or []) if s not in bound]
    add("SCENARIO-NO-SUITE-CROSSTALK", "pass" if not missing else "fail",
        f"未绑定契约场景 {len(missing)} 个" + (f"：{missing[:3]}" if missing else ""))

    # ⑨.5 【SYS-07·负例】**删掉一条共享场景的绑定** ⇒ 验收必须**点名对应系统契约**。
    #     只报"某场景没人跑"不够：消费方要知道该找哪个契约/哪批共享证据；而不报则等于静默放行。
    #     夹具＝真实绑定表副本去掉一条绑定条目（真实现 `contract_binding_problems` 复算，不改生成物）。
    contracts_scn = [c for c in (bind.get("contracts") or [])
                     if c.get("requiredScenarioIds") and c.get("contractId")]
    if not contracts_scn:
        add("CONTRACT-SHARED-SCENARIO-DELETED", "skipped",
            "夹具条件不足（没有契约声明必要场景）")
    else:
        victim_contract = max(contracts_scn, key=lambda c: len(c.get("requiredScenarioIds") or []))
        victim_scn = sorted(victim_contract["requiredScenarioIds"])[0]
        trimmed = {
            "bindings": [b for b in (bind.get("bindings") or [])
                         if (b or {}).get("scenarioId") != victim_scn],
            "contracts": bind.get("contracts") or [],
        }
        probs_now = contract_binding_problems(trimmed)
        named = [p for p in probs_now
                 if p.startswith(f"[{victim_contract['contractId']}]") and victim_scn in p]
        intact = contract_binding_problems(bind)   # 未删的同一份数据必须干净，否则红因无法归到"删场景"
        ok = bool(named) and not intact
        add("CONTRACT-SHARED-SCENARIO-DELETED", "pass" if ok else "fail",
            f"删 {victim_scn} 后命中 {len(named)} 条（期望 ≥1 且点名 "
            f"{victim_contract['contractId']}），未删时违规 {len(intact)} 条（期望 0）"
            + ("" if ok else f"；实际：{probs_now[:3]}"))

    # ⑩ 空扫描必须报错（不得把"没扫到"当成"没有影响"）
    empty_ok = False
    try:
        契约图.build(graph_doc={"contracts": []},
                    bindings_doc={"bindings": []},
                    index={})
    except SystemExit:
        empty_ok = True
    add("GRAPH-EMPTY-SCAN", "pass" if empty_ok else "fail",
        "空契约图必须抛错" if not empty_ok else "空契约图被拒绝")

    # ⑪ U02 的「出现 >20 费卡」分支：用夹具把四条来源各跑一遍（不再以 skipped 收场）
    e_over = u02_entries(None, {"min": 0, "max": 21}, None, {"costOver20Queue": ["ZZ999"]})
    e_miss = u02_entries(None, {"min": 0, "max": 21}, None, {"costOver20Queue": []})
    e_none = u02_entries(None, {"min": 0, "max": 19}, None, {"costOver20Queue": []})
    e_add = u02_entries(None, None, {"added": ["Cards/Data/PlayerCards/JC/JC999_x.tres"],
                                     "removed": [], "changed": []}, {"costOver20Queue": []})
    ok = (any(">20 的卡" in x["reason"] for x in e_over)
          and any("为空" in x["reason"] for x in e_miss)
          and not e_none
          and any("新增／删除" in x["reason"] for x in e_add))
    add("U02-OVER20-QUEUE", "pass" if ok else "fail",
        f"over20={len(e_over)} 漏入队={len(e_miss)} 正常={len(e_none)} 资源新增={len(e_add)}"
        "（四条来源分别命中；夹具输入，不改真实卡池）")

    # ⑫ 构建口径一致：`UWPro.csproj` 与两个命令行构建脚本必须排除同一批"非源码目录"
    #
    # 病根（2026-11-16 实报）：`规则契约` 审计会把**探针要改的文件**复制到
    # `logs/rule-review-<日期>/fixture-*/` 下（保留相对路径，如
    # `fixture-xxx/Cards/Script/CouncilCards/LC/MSLC01_lianxihui.cs`）。
    # Godot.NET.Sdk 默认 glob `**/*.cs`，于是同一份 `[GlobalClass] public partial class`
    # 被编两遍 ⇒ `CS0579 “GlobalClass”特性重复` ＋ `CS0111 已定义相同参数类型的成员`。
    # 两个脚本（`工具/build-check.sh`、`工具/build-and-test.sh`）一直用 `find ... ! -path`
    # 排除这三个目录，只有 csproj 路径漏了 ⇒ 三条构建路径口径不一致。
    # 判据：三处都必须排除 {logs, 文档, .workbuddy}；缺任一处即 fail（对应三种构建路径之一会红）。
    must_exclude = ["logs", "文档", ".workbuddy"]
    csproj_text = (ROOT / "UWPro.csproj").read_text(encoding="utf-8")
    csproj_removed = [p.replace("\\", "/")
                      for p in re.findall(r'<Compile\s+Remove="([^"]+)"', csproj_text)]
    miss_csproj = [d for d in must_exclude
                   if not any(p.startswith(d + "/") for p in csproj_removed)]
    script_miss = {}
    delegated = {}
    for script_name in ("工具/build-check.sh", "工具/build-and-test.sh"):
        text = (ROOT / script_name).read_text(encoding="utf-8", errors="replace")
        # 【2026-11-17】两种收源码的方式，二选一，都必须能挡住 logs/ 探针副本：
        #   (a) 脚本委托官方构建 ⇒ 必须真的点名 `UWPro.csproj`（排除由 csproj 的 Compile Remove 承担）；
        #   (b) 脚本自己 `find`／手拼响应文件 ⇒ 必须自带三条 `! -path "*/<d>/*"`。
        # 现状：`工具/build-and-test.sh` 自 2026-11-16 起走 (a)（"改回官方构建"，见脚本内注释），
        # 若仍按 (b) 一刀切判，这项守卫会恒假红 ⇒ 守卫本身失效。
        # ⚠ 判据只读**非注释行**：脚本注释里会成段解释旧做法（`csc.dll` 手拼），
        #   早先按全文匹配，被注释里那三个字误判成"自己收源码"，反而要求它排除目录。
        body = "\n".join(ln for ln in text.splitlines() if not ln.lstrip().startswith("#"))
        if "UWPro.csproj" in body:
            delegated[script_name] = "csproj"
        else:
            lack = [d for d in must_exclude if f"*/{d}/*" not in body]
            if lack:
                script_miss[script_name] = lack
    ok = not miss_csproj and not script_miss
    add("BUILD-SCOPE-EXCLUDES-FIXTURES", "pass" if ok else "fail",
        f"csproj 缺 {miss_csproj}；脚本缺 {script_miss}（logs/ 下的探针副本会被重复编译）"
        if not ok else
        f"csproj 排除 {must_exclude}（Compile Remove {len(csproj_removed)} 条）；"
        f"委托 csproj 的脚本 {sorted(delegated)}；自收源码的脚本已自带排除")

    failed = [i for i in items if i["status"] == "fail"]

    # 夹具改过 u02 队列，结尾按**真实证据**的记录值还原，避免把夹具的假缺口留在生成物里
    real_fp = read_json(GEN / "fingerprint.json") or {}
    write_u02_queue(real_fp.get("costRange"), current_cost_range())
    payload = {
        "schemaVersion": 1,
        "runId": run_id,
        "generatedBy": "python 工具/规则契约.py selftest（真实命令 + 临时夹具，不写真实证据目录）",
        "counts": {
            "total": len(items),
            "passed": sum(1 for i in items if i["status"] == "pass"),
            "failed": len(failed),
            "skipped": sum(1 for i in items if i["status"] == "skipped"),
        },
        "items": items,
    }
    dst = box / "selftest.json"
    dst.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n",
                   encoding="utf-8", newline="\n")
    # 稳定副本：C# 套件读这一份（避免它去猜"最新一次"是哪个 run-id）
    stable = LOGS / "rule-contracts" / "selftest.json"
    stable.parent.mkdir(parents=True, exist_ok=True)
    stable.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n",
                      encoding="utf-8", newline="\n")

    out(f"[selftest] {len(items)} 项：通过 {payload['counts']['passed']} / "
        f"失败 {len(failed)} / 跳过 {payload['counts']['skipped']}")
    for i in items:
        out(f"  [{i['status']}] {i['id']} —— {i['detail']}")
    out(f"[selftest] 写入 {dst.relative_to(ROOT)}（稳定副本 {stable.relative_to(ROOT)}）")
    return 1 if failed else 0


def _attach_run(payload: dict, drift: list[str], exit_code: int = 0) -> dict:
    """给夹具证据补一条**看起来合法**的运行时绑定（H02 的判据本身另有反例覆盖）。"""
    payload["run"] = {
        "name": Path(payload.get("report") or "").stem,
        "command": "fixture",
        "exitCode": exit_code,
        "commit": payload.get("commit"),
        "startedAt": None,
        "finishedAt": None,
        "report": payload.get("report"),
        "reportSha256": payload.get("reportSha256"),
        "inputsAfter": payload.get("inputs"),
        "drift": list(drift),
        "binary": {},
        "manifest": None,
    }
    return payload


def _make_fixture_evidence(dst: Path, drift: bool, cost_range: dict | None) -> int:
    """造一份**假证据**：输入/产物摘要全取自当前真实导出，只有被测字段是假的。

    这样 `verify-evidence` 走的仍是完整判定链（完整性→报告链→场景→漂移→摘要），
    只是把"要触发的那一处"改成假的；不碰 `logs/rule-contracts/` 里的真证据。

    报告必须是**真的**（连同摘要一起复制）：否则夹具会先被"报告未绑定／空运行"拦下，
    测不到漂移分支本身。
    """
    if dst.exists():
        return 2
    fp = read_json(GEN / "fingerprint.json")
    if not fp:
        return 1
    src_rel = (fp.get("report") or "").strip()
    src = ROOT / src_rel if src_rel else None
    if not src or not src.is_file():
        return 1
    dst.mkdir(parents=True)
    report = dst / "run.json"
    shutil.copyfile(src, report)
    payload = dict(fp)
    payload["kind"] = "export"
    payload["runId"] = dst.name
    payload["report"] = report.relative_to(ROOT).as_posix()
    payload["reportSha256"] = sha256(report)
    # 输入／产物取**当前事实**：夹具只允许"被测那一处"是假的，否则会先被漂移分支拦下，
    # 测不到本项要测的分支（H01 扩容输入面后这条立刻暴露出来）。
    payload["inputs"] = fingerprint_map()
    payload["artifacts"] = artifact_map()
    payload["driftDuringRun"] = ["Script/Manager/EffectEngine.cs"] if drift else []
    payload["costRange"] = cost_range
    _attach_run(payload, payload["driftDuringRun"])
    (dst / "fingerprint.json").write_text(
        json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    return 0


def _make_bad_report_evidence(dst: Path, mode: str) -> int:
    """造"看起来有证据、其实没有执行记录"的夹具（N03 的两条反例）。

    mode=`empty`：报告只有 `status/casesFailed`（旧空运行）；
    mode=`fake-scenario`：真报告 ＋ 自报一个从未绑定／从未运行过的场景。
    """
    if dst.exists():
        return 2
    fp = read_json(GEN / "fingerprint.json")
    if not fp:
        return 1
    dst.mkdir(parents=True)
    report = dst / "run.json"
    payload = dict(fp)
    payload["kind"] = "test"
    payload["runId"] = dst.name
    payload["report"] = report.relative_to(ROOT).as_posix()
    payload["inputs"] = fingerprint_map()
    payload["artifacts"] = artifact_map()
    payload["costRange"] = current_cost_range()
    if mode == "empty":
        report.write_text(json.dumps({"status": "completed", "casesFailed": 0},
                                     ensure_ascii=False) + "\n", encoding="utf-8")
    else:
        src_rel = (fp.get("report") or "").strip()
        src = ROOT / src_rel if src_rel else None
        if not src or not src.is_file():
            return 1
        shutil.copyfile(src, report)
        payload["scenarios"] = [{"id": "SCN-NEVER-RAN", "status": "passed"}]
    payload["reportSha256"] = sha256(report)
    _attach_run(payload, [])
    (dst / "fingerprint.json").write_text(
        json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    return 0


# ───────────────────────────── graph（S10.3）─────────────────────────────

def cmd_graph(args) -> int:
    """自检派生影响图：**四条判据全是"缺了就红"**，不做"看起来还行"的宽容。

    ① 消费者符号必须能解析到文件（否则改那个文件算不出影响面 = 漏跑）；
    ② 契约的回归过滤器必须命中至少一个真实套件（旧硬编码里写错的名字就是这样静默失效的）；
    ③ 每个契约至少有一个套件（既无证据套件又无回归套件 ⇒ 该契约根本没被测）；
    ④ 相对基线不得**缩水**（派生版少算了旧表算得出的条目 ⇒ 影响面悄悄变小）。
    """
    graph = 契约图.build()
    gaps = 契约图.baseline_gaps(graph)

    problems: list[str] = []
    for u in graph["unresolved"]:
        problems.append(f"消费者符号无法定位文件：{u['contractId']} :: {u['symbol']} —— {u['reason']}")
    for cid, info in sorted(graph["contractSuites"].items()):
        for f in info.get("deadFilters") or []:
            problems.append(f"回归过滤器命中 0 个套件：{cid} :: 「{f}」")
    for cid in graph["emptyContracts"]:
        problems.append(f"契约没有任何套件：{cid}（既无场景证据、也无回归套件）")
    for x in gaps["fileShrinkage"]:
        problems.append(f"影响面缩水：{x['file']} 少了契约 {', '.join(x['missingContracts'])}")
    for x in gaps["suiteShrinkage"]:
        problems.append(f"套件缩水：{x['contractId']} 少了 {', '.join(x['missingSuites'])}")

    payload = {
        "generatedFrom": graph["generatedFrom"],
        "counts": {
            "contracts": len(graph["contracts"]),
            "filesMapped": len(graph["fileContracts"]),
            "scenariosMapped": len(graph.get("scenarioSuites") or {}),
        },
        "contractSuites": {
            cid: {"primary": i["primary"], "related": i["related"], "suites": i["suites"]}
            for cid, i in sorted(graph["contractSuites"].items())
        },
        "fileContracts": graph["fileContracts"],
        "unresolved": graph["unresolved"],
        "emptyContracts": graph["emptyContracts"],
        "baseline": gaps,
        "problems": problems,
    }
    if args.json:
        Path(args.json).write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n",
                                   encoding="utf-8")
        out(f"[graph] 写入 {args.json}")

    out(f"[graph] 契约 {len(graph['contracts'])} / 映射文件 {len(graph['fileContracts'])} / "
        f"类型 {graph['generatedFrom']['typesIndexed']} / 解析失败 {len(graph['unresolved'])}")
    if gaps["newFiles"]:
        out(f"  派生比基线多出 {len(gaps['newFiles'])} 个文件（算得更全，不算问题；"
            f"如 {', '.join(gaps['newFiles'][:3])}）")
    if problems:
        out(f"❌ 影响图有 {len(problems)} 项问题：")
        for p in problems[:20]:
            out("  " + p)
        return 1
    out("✅ 影响图自检通过（符号可定位／过滤器有效／契约非空／相对基线未缩水）")
    return 0


# ───────────────────────────── verify-evidence ─────────────────────────────

def _seal_coverage(payload: dict, fp_path: Path | None) -> dict:
    """给证据轴文档盖上"它读的是哪份证据记录"的章（H03）。"""
    payload.setdefault("evidence", {})
    payload["evidence"]["fingerprintSha256"] = (
        sha256(fp_path) if fp_path and Path(fp_path).is_file() else None)
    return payload


def _stamp_rejected(dst_dir: Path, data: dict | None, level: str,
                    problems: list[str]) -> Path | None:
    """把**失败结论**写进证据轴，并（在真实证据目录下）覆盖稳定指针。

    <para>此前的漏洞：校验在 `problems` 分支直接 return，`coverage.json` 保持上一次
    "applicable=true / scenario-full" 的旧结论。用户已经被告知"这份报告不可信"，
    但消费当前证据轴的工具仍能读到"通过"——证据轴于是不是当前状态，而是一份陈年缓存。</para>

    <para>现在失败也落盘：`applicable=false`、`level=rejected`、`problems` 列在文档里。
    历史运行目录 `logs/rule-contracts/<run>/` 的同名文件只描述那次运行，不受影响。</para>
    """
    if not dst_dir.is_dir():
        return None
    try:
        payload = build_coverage(data or {}, [], level, {"path": (data or {}).get("report")}, False)
    except Exception:                      # 结构轴缺失等：宁可少写，不要写出一份假文档
        return None
    _seal_coverage(payload, dst_dir / "fingerprint.json")
    payload["problems"] = problems[:20]
    payload["note"] = ("本轮校验失败 ⇒ 证据轴标为不适用。`applicable=false` 表示**当前不得引用**"
                       "任何通过结论；修完输入后重跑 export／测试并重新 verify。")
    doc, _stable = write_coverage(payload, dst_dir)
    return doc


def cmd_verify_evidence(args) -> int:
    run = args.run
    if not run:
        die(2, "verify-evidence 需要 --run <run-dir 或 run-id>")
    d = Path(run)
    if not d.is_absolute() and not d.exists():
        d = (EVIDENCE_ROOT / run) if (EVIDENCE_ROOT / run).exists() else (LOGS / run)
    if not d.exists():
        die(1, f"证据不存在：{d}")

    fp = d / "fingerprint.json"
    if not fp.exists():
        out(f"⚠ {d} 没有 fingerprint.json —— 该证据无法判断是否仍适用（不合成通过）")
        _stamp_rejected(d, None, "problems", ["没有 fingerprint.json（无法判断是否仍适用）"])
        _CTX["verdict"] = "problems"
        return 1
    data = read_json(fp) or {}

    # ⓪ 【F02】**完整记录才谈「适用」**：空记录曾被真空遍历判成通过。
    #    证据＝输入范围（非空）＋产物摘要（非空）＋**摘要绑定的**运行报告（已完成且 0 失败）
    #    ＋（非导出证据）逐场景结果可核对。缺任何一项都直接拒绝，不进入「是否仍适用」判断。
    problems: list[str] = []
    kind = (data.get("kind") or "").strip()
    if not kind:
        problems.append("缺 kind —— 无法确定这是哪类证据")
    if not (data.get("runId") or "").strip():
        problems.append("缺 runId")
    if not re.fullmatch(r"[0-9a-f]{40}", (data.get("commit") or "").strip()):
        problems.append("缺 commit（40 位提交号）—— 证据未绑定版本")
    inputs = data.get("inputs") or {}
    if not inputs:
        problems.append("inputs 为空（SCAN.EMPTY）—— 空输入集不能证明任何东西")
    arts = data.get("artifacts") or {}
    if not arts:
        problems.append("缺 artifacts 摘要 —— 没有产物绑定")

    # ⓪.5 【H02】运行绑定：报告必须是**当前代码**跑出来的，不能是"用当前工作区补造的历史"
    run_meta = data.get("run") or {}
    if not run_meta:
        problems.append("缺 run 运行时绑定 —— 这份证据没有运行清单（谁跑的／跑前跑后输入／二进制），"
                        "只能作为历史结果，不能升级为当前验收")
    else:
        if (run_meta.get("reportSha256") or "") != (data.get("reportSha256") or ""):
            problems.append("[run] 运行时记录的报告摘要与证据不一致（报告在运行后被改写或换过）")
        if (run_meta.get("inputsAfter") or {}) != inputs:
            problems.append("[run] 运行时记录的运行后输入与证据 inputs 不一致"
                            "（登记时被当前工作区覆盖过？）")
        if run_meta.get("exitCode") not in (0, "0"):
            problems.append(f"[run] 记录为 exitCode={run_meta.get('exitCode')}（非 0 的一轮不得作为证据）")
        if list(run_meta.get("drift") or []) != list(data.get("driftDuringRun") or []):
            problems.append("[run] 运行时漂移记录与证据 driftDuringRun 不一致")

    report_rel = (data.get("report") or "").strip()
    rep_meta: dict = {"path": report_rel}
    index: dict[tuple[str, str], str] = {}
    if not report_rel:
        problems.append("缺 report —— 没有运行报告的记录不能算证据")
    else:
        rp = Path(report_rel)
        if not rp.is_absolute():
            rp = ROOT / report_rel
        if not rp.is_file():
            problems.append(f"运行报告不存在：{report_rel}")
        else:
            # 【N03】报告必须被摘要绑定：否则换一份报告照样"仍适用"
            want = (data.get("reportSha256") or "").strip()
            if not want:
                problems.append("缺 reportSha256 —— 报告未被摘要绑定（可被替换／重写后照样通过）")
            elif sha256(rp) != want:
                problems.append("运行报告内容与证据绑定的摘要不一致（被替换或被重写）")
            rep = read_json(rp)
            if not isinstance(rep, dict):
                problems.append(f"运行报告不是可读 JSON：{report_rel}")
            else:
                rep_meta.update({
                    "path": report_rel,
                    "sha256": sha256(rp),
                    "schemaVersion": rep.get("schemaVersion"),
                    "status": rep.get("status"),
                    "casesFailed": rep.get("casesFailed"),
                    "suites": len(rep.get("suites") or []),
                    "command": data.get("command"),
                })
                if rep.get("status") != "completed":
                    problems.append(f"运行未完成：status={rep.get('status')}")
                failed = rep.get("casesFailed")
                if failed is None:
                    problems.append("运行报告缺 casesFailed —— 无法判断是否 0 失败")
                elif failed != 0:
                    problems.append(f"运行有 {failed} 个失败用例")
                # 【N03】逐方法流水：没有它就无从判断某个场景的用例到底跑没跑
                index, rp_problems = report_method_index(rep, report_rel)
                problems += rp_problems
                if kind == "export" and index and not any(
                        s == "RuleManagementExportTests" for (s, _m) in index):
                    problems.append("导出证据的报告里没有 RuleManagementExportTests —— "
                                    "该报告不是这次导出产生的")

    # ① 场景 ↔ 绑定 ↔ 报告结果（不信任任何自报 status）
    rows: list[dict] = []
    if kind and kind != "export" and index:
        bindings = load_scenario_bindings()
        rows = derive_scenarios(bindings, index)
        bad = [f"{r['scenarioId']}({r['suite']}::{r['method']}={r['outcome']})"
               for r in rows if r["status"] == "Failed"]
        if bad:
            problems.append("场景在该轮未通过：" + ", ".join(bad[:10]))
        # "没跑到"不算这条证据**说谎**，而是**覆盖不足** ⇒ 留给 level 判 exit 5，
        # 不塞进 problems（否则局部跑与伪造报告会得到同一个退出码，分不出严重程度）。
        # 自报场景只作交叉核对：写了就必须有绑定且确实通过，不能凭声明充数
        derived = {r["scenarioId"]: r["status"] for r in rows}
        for s in data.get("scenarios") or []:
            sid = (s or {}).get("id") or (s or {}).get("scenarioId") or "?"
            if sid not in derived:
                problems.append(f"证据自报场景 {sid} 没有任何 [Scenario] 绑定 —— 无法核对执行记录")
            elif derived[sid] != "Passed":
                problems.append(f"证据自报场景 {sid} 为通过，但执行记录是 {derived[sid]}")

    if problems:
        out(f"❌ 证据记录不完整／不可信：{len(problems)} 项")
        for p in problems:
            out("  " + p)
        # 【H03】失败也要落盘：否则稳定指针停在上一次的 "applicable=true"，
        # 消费方读到的仍是旧通过结论（这正是审计复现的顺序）。
        _stamp_rejected(d, data, "rejected", problems)
        _CTX["verdict"] = "problems"
        return 1

    # ② 输入漂移（**双向**：新增／删除／内容变化都算，N02）
    recorded_inputs = inputs
    drift = classify_drift(recorded_inputs, fingerprint_map())
    flat = drift_flat(drift)
    recorded_cost = data.get("costRange")
    now_cost = current_cost_range()
    cost_drift = bool(recorded_cost and now_cost and recorded_cost != now_cost)
    # 队列每次都用**当前事实**重写：没有缺口时写成空队列，缺口消失后条目自动消失。
    # （只写不清理的队列会变成"永久的假警报"，和永久豁免一样有害。）
    q = write_u02_queue(recorded_cost, now_cost, drift)

    def coverage(level: str, applicable: bool):
        payload = _seal_coverage(build_coverage(data, rows, level, rep_meta, applicable), fp)
        return write_coverage(payload, d)

    if data.get("driftDuringRun"):
        out("⚠ 该次运行期间输入发生漂移，证据 Untrusted：" + ", ".join(data["driftDuringRun"][:5]))
        coverage("untrusted", False)
        _CTX["verdict"] = "untrusted"
        return 4
    if cost_drift:
        out("⚠ 证据 Stale（U02：费用范围已变，本证据不再适用）："
            f"记录 {recorded_cost} → 当前 {now_cost}")
        if q:
            out(f"   已写入待更新队列：{q.relative_to(ROOT)}")
        coverage("stale", False)
        _CTX["verdict"] = "stale"
        return 1
    if flat:
        out(f"⚠ 证据已过期（Stale）：输入集合与证据产生时不一致，{len(flat)} 处差异")
        for label, key in (("新增", "added"), ("删除", "removed"), ("内容变化", "changed")):
            if drift[key]:
                out(f"   [{label}] {len(drift[key])} 个：{', '.join(drift[key][:5])}")
        if q:
            out(f"   已写入待更新队列：{q.relative_to(ROOT)}")
        coverage("stale", False)
        _CTX["verdict"] = "stale"
        return 1
    current_arts = artifact_map()
    changed_arts = sorted(a for a in arts if current_arts.get(a) != arts[a])
    if changed_arts:
        out("⚠ 证据绑定的产物已被改动（Stale）：" + ", ".join(changed_arts))
        coverage("stale", False)
        _CTX["verdict"] = "stale"
        return 1
    if q:
        out(f"[u02] 队列已按当前事实重写：{q.relative_to(ROOT)}")

    # ③ 覆盖等级：导出成功 ≠ 卡片场景通过；部分场景 ≠ 完整验收（N03／N04）
    level = coverage_level(kind, rows)
    cov_path, cov_stable = coverage(level, True)
    if kind == "export":
        out(f"✅ 证据仍适用：{d}（导出产物与当前输入一致；等级 export-only —— "
            f"**不构成卡片场景验收**）")
        _CTX["verdict"] = "pass"
        _CTX["level"] = level
        return 0
    if level != "scenario-full":
        out(f"⚠ 证据覆盖不全（{level}）：已绑定场景 {len(rows)} 个，"
            f"通过 {sum(1 for r in rows if r['status'] == 'Passed')} / "
            f"未跑到 {sum(1 for r in rows if r['status'] == 'NotRun')} —— "
            f"不足以作为验收证据；明细 {cov_path.relative_to(ROOT)}")
        _CTX["verdict"] = "incomplete"
        _CTX["level"] = level
        return 5
    out(f"✅ 证据仍适用且覆盖完整（scenario-full）：{len(rows)} 个绑定场景在该轮全部通过；"
        f"证据轴 {cov_stable.relative_to(ROOT)}")
    _CTX["verdict"] = "pass"
    _CTX["level"] = level
    return 0


# ───────────────────────────── record-evidence（N03）─────────────────────────────

def cmd_record_evidence(args) -> int:
    """把一次**受控运行的报告**登记为证据（不执行测试）。

    <para>为什么需要它：`export` 只跑导出套件，其成功不能给卡片场景背书；而"某张卡的场景过了"
    必须来自一次真实运行的报告。本命令只做绑定：报告（含摘要）＋**运行期清单**＋产物摘要＋费用范围，
    场景结论在 `verify-evidence` 里由「绑定 × 报告」现算，**不落任何自报 passed**。</para>

    <para>【H02】输入与漂移**只能来自运行清单**（`logs/<name>.run.json`，由 `build-and-test.sh`
    在编译前／跑完后各拍一次）。此前这里写的是"此刻"的 `fingerprint_map()` 与空的
    `driftDuringRun`，于是「旧报告＋新代码」也能登记成"当前代码通过"。没有清单的历史报告
    一律拒绝——它可以留作历史结果，不能升级为当前验收。</para>
    """
    run_id = args.run_id
    report = args.report
    if not run_id or not report:
        die(2, "record-evidence 需要 --run-id 与 --report")
    dst = EVIDENCE_ROOT / run_id
    if dst.exists():
        die(2, f"run-id 已存在：{dst} —— 换一个，不要覆盖历史证据")
    rp = Path(report)
    if not rp.is_absolute():
        rp = ROOT / report
    if not rp.is_file():
        die(1, f"报告不存在：{report}")
    rep = read_json(rp)
    if not isinstance(rep, dict):
        die(1, f"报告不是可读 JSON：{report}")
    if rep.get("status") != "completed":
        die(1, f"报告未完成：status={rep.get('status')}（未完成的一轮不得登记为证据）")
    index, rp_problems = report_method_index(rep, report)
    if rp_problems:
        die(1, "；".join(rp_problems))

    rel = rp.relative_to(ROOT).as_posix() if rp.is_relative_to(ROOT) else str(rp)
    binding = require_run_binding(rel, rp)

    kind = (args.kind or "test").strip()
    payload = {
        "kind": kind,
        "runId": run_id,
        "commit": binding["run"].get("commit") or git_head(),
        "report": rel,
        "reportSha256": sha256(rp),
        "command": args.command or binding["run"].get("command") or "",
        "inputs": binding["inputs"],
        "artifacts": artifact_map(),
        "driftDuringRun": binding["drift"],
        "costRange": current_cost_range(),
        "run": binding["run"],
        "note": ("本文件只登记绑定；场景通过与否由 `verify-evidence` 用「scenario-bindings × 报告」现算，"
                 "不接受自报结论。输入／漂移来自运行清单（运行前后两次快照），不是登记时的工作区。"),
    }
    if getattr(args, "check_only", False):
        out(f"[record-evidence] --check-only：绑定成立（报告 {rel}，套件 "
            f"{len({s for s, _ in index})} 个／用例 {len(index)} 条，输入 {len(binding['inputs'])} 个）；未写盘")
        return 0
    dst.mkdir(parents=True)
    (dst / "fingerprint.json").write_text(
        json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    out(f"[record-evidence] 已登记 {dst.relative_to(ROOT)}（报告 {payload['report']}，"
        f"套件 {len({s for s, _ in index})} 个／用例 {len(index)} 条，"
        f"运行清单 {binding['run'].get('manifest')}）")
    return 0


# ───────────────────────────── main ─────────────────────────────

def _run_with_json(command: str, fn, json_path: str) -> int:
    """跑一个命令并额外落一份稳定 JSON。

    **决策仍然是退出码**：`verdict` 只是给退出码起个人读的名字（pass／stale／untrusted／problems），
    调用方读 `exitCode` 或 `verdict` 都行，但绝不能靠解析 `lines` 里的自然语言。
    """
    global _OUT_CAPTURE
    _CTX["verdict"] = None
    _CTX["level"] = None
    prev_capture = _OUT_CAPTURE       # 可能已在更外层被捕获（selftest 会把命令套起来跑）
    _OUT_CAPTURE = []
    try:
        code = fn()
    finally:
        lines = list(_OUT_CAPTURE or [])
        _OUT_CAPTURE = prev_capture
    payload = {
        "command": command,
        "exitCode": code,
        "verdict": _CTX.get("verdict") or ("pass" if code == 0 else "problems"),
        # 覆盖等级（export-only / scenario-partial / scenario-full）——"通过"不等于"验收完整"
        "level": _CTX.get("level"),
        "lines": lines,
    }
    Path(json_path).write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n",
                               encoding="utf-8", newline="\n")
    out(f"[{command}] JSON 结论写入 {json_path}（exitCode={code}, verdict={payload['verdict']}）")
    return code


def main(argv: list[str]) -> int:
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass

    ap = argparse.ArgumentParser(prog="规则契约.py", description="规则契约统一命令入口")
    sub = ap.add_subparsers(dest="cmd")

    p_exp = sub.add_parser("export", help="真对象导出并重建生成物")
    p_exp.add_argument("--run-id", required=False)
    p_exp.add_argument("--generated", action="store_true", help=argparse.SUPPRESS)

    p_admit = sub.add_parser("admit", help="本次新增／修改工作必须接入；结构与运行证据分阶段验收")
    p_admit.add_argument("--base", required=True, help="固定任务基线提交／目标分支 merge-base")
    p_admit.add_argument("--phase", choices=["structure", "evidence"], required=True)
    p_admit.add_argument("--run", action="append", help="证据运行号，可重复；全部必须适用于当前输入")
    p_admit.add_argument("--json", required=True, help="生成的接入报告路径")

    p_accept = sub.add_parser("accept-work", help="新增工作统一交付：导出、结构检查、定向回归与证据验收")
    p_accept.add_argument("--base", required=True)
    p_accept.add_argument("--run-id", required=True)

    p_chk = sub.add_parser("check", help="校验人工输入与引用")
    p_chk.add_argument("--generated", action="store_true", help="只比较生成物是否陈旧，不重写")
    p_chk.add_argument("--json", default=None, help="把结论写成稳定 JSON（决策仍以退出码为准）")
    p_chk.set_defaults(run_id=None, json=None, diff=None, run=None)

    p_imp = sub.add_parser("impact", help="改动 → 契约 → 应跑测试")
    p_imp.add_argument("--diff", default="HEAD")
    p_imp.add_argument("--files", default=None,
                       help="直接给逗号分隔的改动文件（重放/自测用；给了就不看 git 状态）")
    p_imp.add_argument("--json", default=None)

    p_ev = sub.add_parser("verify-evidence", help="验证证据是否可信且仍适用")
    p_ev.add_argument("--run", default=None)
    p_ev.add_argument("--json", default=None, help="把结论写成稳定 JSON（决策仍以退出码为准）")

    p_rec = sub.add_parser("record-evidence", help="把一次受控运行的报告登记为证据（不执行测试）")
    p_rec.add_argument("--run-id", default=None)
    p_rec.add_argument("--report", default=None, help="相对仓库根的测试报告路径（logs/*.json）")
    p_rec.add_argument("--kind", default="test", help="test（默认）／export")
    p_rec.add_argument("--command", default="", help="产生该报告的实际命令（缺省取运行清单里的）")
    p_rec.add_argument("--check-only", action="store_true",
                       help="只核对运行绑定，不写证据（复核／反例用）")

    p_snap = sub.add_parser("snapshot", help="拍一份输入快照（build-and-test.sh 运行前调用）")
    p_snap.add_argument("--out", default=None)

    p_fin = sub.add_parser("finish-run", help="写运行清单（build-and-test.sh 运行后调用）")
    p_fin.add_argument("--name", default=None)
    p_fin.add_argument("--report", default=None)
    p_fin.add_argument("--inputs-before", dest="inputs_before", default=None)
    p_fin.add_argument("--exit", default="0")
    p_fin.add_argument("--command", default="")
    p_fin.add_argument("--binary", default=None)

    p_g = sub.add_parser("graph", help="自检派生影响图（符号可定位／过滤器有效／未缩水）")
    p_g.add_argument("--json", default=None)

    p_st = sub.add_parser("selftest", help="用临时夹具跑一遍证据机制（S10.5）")
    p_st.add_argument("--run-id", default=None)

    args = ap.parse_args(argv)
    if not args.cmd:
        ap.print_help()
        return 2
    for attr, val in (("run_id", None), ("json", None), ("diff", None), ("run", None),
                      ("report", None), ("kind", None), ("command", None), ("out", None),
                      ("name", None), ("inputs_before", None), ("exit", "0"),
                      ("binary", None), ("check_only", False)):
        if not hasattr(args, attr):
            setattr(args, attr, val)

    if args.cmd == "export":
        return cmd_export(args)
    if args.cmd == "admit":
        import 新增工作门禁
        return 新增工作门禁.command(sys.modules[__name__], args)
    if args.cmd == "accept-work":
        import 新增工作门禁
        return 新增工作门禁.accept_work(sys.modules[__name__], args)
    if args.cmd == "record-evidence":
        return cmd_record_evidence(args)
    if args.cmd == "snapshot":
        return cmd_snapshot(args)
    if args.cmd == "finish-run":
        return cmd_finish_run(args)
    if args.cmd == "check" and getattr(args, "json", None) and not args.generated:
        return _run_with_json("check", lambda: cmd_check(args), args.json)
    if args.cmd == "check":
        return cmd_check(args)
    if args.cmd == "impact":
        return cmd_impact(args)
    if args.cmd == "verify-evidence" and getattr(args, "json", None):
        return _run_with_json("verify-evidence", lambda: cmd_verify_evidence(args), args.json)
    if args.cmd == "verify-evidence":
        return cmd_verify_evidence(args)
    if args.cmd == "graph":
        return cmd_graph(args)
    if args.cmd == "selftest":
        return cmd_selftest(args)
    ap.print_help()
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
