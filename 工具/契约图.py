"""契约图（S10.3）：从两份生成物派生「改动文件 → 契约 → 应跑套件」。

只做**派生**，不持有任何契约知识：

* 契约知识（谁消费哪个契约、哪个契约要回归哪些套件、哪个契约有哪些必要场景）
  来自 `生成/contract-consumers.json`，而它由 C# 反射 `EffectContractRegistry` 导出；
* 证据知识（哪个场景由哪个套件证明）来自 `生成/scenario-bindings.json`；
* 文件系统事实（哪个类型定义在哪个文件）由本模块扫 `Script/**/*.cs` 得到——这是结构事实，
  不是语义断言，扫一次比在两张表里各抄一份可靠。

旧实现把 `FILE_CONTRACTS` / `CONTRACT_SUITES` 硬编码在 `工具/规则契约.py` 里，问题有三：
① 契约改了，自己那一行没人提醒；② 套件名写错（`Pending` 之类）静默不命中，影响面悄悄缩水；
③ 无法发现"某契约一个套件都不指向"。现在这三点都有对应判据（见 `baseline_gaps`／`dead_filters`／`empty_contracts`）。
"""

from __future__ import annotations

import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
GEN = ROOT / "文档/进度与核查/规则契约/生成"
SCRIPT_ROOT = ROOT / "Script"

GRAPH_FILE = GEN / "contract-consumers.json"
BINDINGS_FILE = GEN / "scenario-bindings.json"
BASELINE_FILE = ROOT / "工具/契约图基线.json"

# 类型声明：允许特性、修饰符任意顺序，捕获 (kind, name)。
# `record struct` 会先被 `record` 匹配到名字 `struct`（因为 struct 也可能是名），
# 所以显式排除重复匹配：要求名字不是关键字。
_KINDS = ("class", "record", "struct", "interface", "enum")
_KEYWORDS = set(_KINDS) | {"where", "partial"}
TYPE_DECL = re.compile(
    r"^[ \t]*(?:\[[^\]]*\][ \t]*)*"
    r"(?:(?:public|internal|private|protected|static|sealed|abstract|partial|readonly|unsafe|new|file)[ \t]+)*"
    r"(class|record|struct|interface|enum)[ \t]+([A-Za-z_][A-Za-z0-9_]*)",
    re.M,
)


def read_json(path: Path):
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except FileNotFoundError:
        return None
    except UnicodeDecodeError as e:
        raise SystemExit(f"❌ 不是 UTF-8 文本：{path} → {e}")


def build_type_index(script_root: Path = SCRIPT_ROOT) -> dict[str, list[str]]:
    """类型名 → 定义它的文件（**可能多个**：partial class 就是这么用的，改哪个都算改这个类型）。"""
    index: dict[str, list[str]] = {}
    if not script_root.exists():
        return index
    roots = [script_root]
    if script_root == SCRIPT_ROOT:
        roots.append(ROOT / 'Cards')
    for p in sorted(p for folder in roots for p in folder.rglob("*.cs")):
        rel = p.relative_to(ROOT).as_posix()
        try:
            text = p.read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        for m in TYPE_DECL.finditer(text):
            kind, name = m.group(1), m.group(2)
            if name in _KEYWORDS:
                continue
            bucket = index.setdefault(name, [])
            if rel not in bucket:
                bucket.append(rel)
    return index


def symbol_segments(symbol: str) -> list[str]:
    """`EffectEngine.Draw（…）` → ['EffectEngine','Draw']；`Contracts.LockedCardRef` → ['Contracts','LockedCardRef']。"""
    s = re.sub(r"[（(].*$", "", symbol or "").strip()      # 去掉中文/英文括号注释
    s = re.sub(r"<.*$", "", s).strip()                      # 去掉泛型参数
    return [seg for seg in s.split(".") if seg.strip()]


def resolve_symbol(symbol: str, index: dict[str, list[str]]) -> tuple[list[str], str | None]:
    """返回 (文件列表, 失败原因)，只取**第一个**命中已知类型的段。

    取第一段而非最后一段：`EffectEngine.Draw` 的类型是 `EffectEngine`，
    `Contracts.LockedCardRef` 的类型是 `LockedCardRef`（`Contracts` 不是类型，自然跳过）。
    """
    segs = symbol_segments(symbol)
    if not segs:
        return [], "符号为空"
    for seg in segs:
        files = index.get(seg)
        if files:
            return list(files), None
    return [], f"找不到定义类型 {segs[0] if len(segs) == 1 else '／'.join(segs)} 的文件"


def build(graph_doc: dict | None = None, bindings_doc: dict | None = None,
          index: dict[str, list[str]] | None = None) -> dict:
    """派生整张图。缺生成物直接抛错——**空图不得当作"没有影响"**。"""
    graph_doc = graph_doc if graph_doc is not None else read_json(GRAPH_FILE)
    bindings_doc = bindings_doc if bindings_doc is not None else read_json(BINDINGS_FILE)
    if graph_doc is None:
        raise SystemExit(f"❌ 缺 {GRAPH_FILE.relative_to(ROOT)} —— 先跑 export；没有契约图无法判断影响面")
    if bindings_doc is None:
        raise SystemExit(f"❌ 缺 {BINDINGS_FILE.relative_to(ROOT)} —— 先跑 export；没有场景绑定无法派生套件")
    index = index if index is not None else build_type_index()

    contracts = graph_doc.get("contracts") or []
    if not contracts:
        raise SystemExit("❌ 契约图为空（SCAN.EMPTY）—— 空扫描不得当作没有影响")

    scenario_suites: dict[str, set[str]] = {}
    for b in bindings_doc.get("bindings") or []:
        scenario_suites.setdefault(b.get("scenarioId"), set()).add(b.get("suite"))

    file_contracts: dict[str, set[str]] = {}
    unresolved: list[dict] = []
    contract_suites: dict[str, dict] = {}
    empty_contracts: list[str] = []

    for c in contracts:
        cid = c.get("contractId")

        primary: set[str] = set()
        for scn in c.get("requiredScenarioIds") or []:
            primary |= scenario_suites.get(scn, set())
        related = set(c.get("relatedSuites") or [])
        contract_suites[cid] = {
            "primary": sorted(primary),
            "related": sorted(related),
            "suites": sorted(primary | related),
            "deadFilters": list(c.get("deadFilters") or []),
        }
        if not (primary | related):
            empty_contracts.append(cid)

        for cons in c.get("consumers") or []:
            files, why = resolve_symbol(cons.get("symbol") or "", index)
            if why:
                unresolved.append({
                    "contractId": cid,
                    "symbol": cons.get("symbol"),
                    "stage": cons.get("stage"),
                    "reason": why,
                })
                continue
            for f in files:
                file_contracts.setdefault(f, set()).add(cid)

    return {
        "generatedFrom": {
            "graph": GRAPH_FILE.relative_to(ROOT).as_posix(),
            "bindings": BINDINGS_FILE.relative_to(ROOT).as_posix(),
            "suites": len(graph_doc.get("suites") or []),
            "contracts": len(contracts),
            "typesIndexed": len(index),
        },
        "contracts": sorted({c.get("contractId") for c in contracts}),
        "fileContracts": {k: sorted(v) for k, v in sorted(file_contracts.items())},
        "contractSuites": contract_suites,
        "scenarioSuites": {k: sorted(v) for k, v in sorted(scenario_suites.items())},
        "unresolved": unresolved,
        "emptyContracts": empty_contracts,
    }


def baseline_gaps(graph: dict, baseline: dict | None = None) -> dict:
    """与基线比对：**缩水即红**（防"派生版悄悄少算"），扩张只作提示。

    基线是旧硬编码表的留档（`工具/契约图基线.json`）。之所以不要求完全相等：
    派生版本来就能算出旧表漏掉的条目（例如 `EffectEngine.cs` 现在还属于
    `EVENT.SEALED_HOST` 与 `COST.SHARED_ONESHOT`），把"算得更全"判成红会逼人往回改。
    """
    baseline = baseline if baseline is not None else (read_json(BASELINE_FILE) or {})
    base_files = baseline.get("fileContracts") or {}
    base_suites = baseline.get("contractSuites") or {}
    retired = baseline.get("retired") or []

    # 退役条目：旧表里**本来就写错**的项。删掉必须留下理由（`retired`），不能静默消失——
    # 静默删除与"派生漏算"在结果上无法区分，这正是缩水检测要防的。
    retired_files = {(r.get("file"), r.get("contract")) for r in retired
                     if r.get("kind") == "fileContract"}
    retired_suites = {(r.get("contractId"), r.get("suite")) for r in retired
                      if r.get("kind") == "contractSuite"}

    file_shrink: list[dict] = []
    for f, cs in base_files.items():
        got = set(graph["fileContracts"].get(f) or [])
        missing = [c for c in cs if c not in got and (f, c) not in retired_files]
        if missing:
            file_shrink.append({"file": f, "missingContracts": missing})

    suite_shrink: list[dict] = []
    for cid, names in base_suites.items():
        got = set((graph["contractSuites"].get(cid) or {}).get("suites") or [])
        missing = [s for s in names if s not in got and (cid, s) not in retired_suites]
        if missing:
            suite_shrink.append({"contractId": cid, "missingSuites": missing})

    added = sorted(set(graph["fileContracts"]) - set(base_files))
    return {
        "fileShrinkage": file_shrink,
        "suiteShrinkage": suite_shrink,
        "newFiles": added,
        "retired": retired,
    }
