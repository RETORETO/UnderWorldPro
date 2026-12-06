#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
原语缺口排期 —— 按「一次做完能解锁多少张**未做**卡」排序。

用途
    回答两个问题：
      ① 接下来做哪几条原语，能连续写最多的卡？（→ 净解锁）
      ② 某个族的原语做完后，还差什么才能把那批卡写完？（→ 卡级共现）

    与《原语需求-XX.md》§「缺口按一次能解锁多少张排序」的关系：
    那几张表是**人工手算的一次性快照**，只在单个包内、且不排除已做的卡。
    本脚本把同一件事做成**可重跑的**：跨包、排除已实现卡、并区分净/毛解锁。

用法
    python 工具/缺口排期.py                    # 全库，按净解锁降序
    python 工具/缺口排期.py --pkg WM,JZ        # 只看这两个包的未做卡
    python 工具/缺口排期.py --family 传闻      # 单族明细：哪些卡、还差什么
    python 工具/缺口排期.py --top 8            # 只列前 8 族

判据（三条，都取实测、不猜）
    已做    卡目录 Cards/Effects/PlayerCards/<包>/<卡号>_*.cs 存在。
            全库 0 个 .tres 使用 EffectDataList ⇒ 「有脚本」是唯一效果载体，
            没有脚本即效果未实现。⚠ 反向偏差：只做了部分效果的卡算「已做」，
            会低估未做量；要看单卡明细用 --family。
    命中族  复用 工具/cardtext-audit.py 的 GAP_FAMILIES 词表与切句逻辑（不复制一份，
            否则两边一改就漂移）。
    族状态  解析 文档/进度与核查/原语缺口台账.md §二 的「状态」列：
            含 ✅ ⇒ 已实现（不再计入缺口）；含 🟡 ⇒ 部分实现（仍计入）。
            台账族名与词表族名不完全相同的走 LEDGER_ALIAS 显式登记。

两个解锁量（本脚本的存在意义）
    毛解锁 = 命中该族、且未做的卡数。做完这一族，这些卡**不一定**能写。
    净解锁 = 命中该族、未做、**且不再需要任何其它仍缺族**的卡数。
             做完这一族，这些卡立刻可以开始写脚本。
    WM013 就是反例：它同时要「副名筛选」和「费用减免族」，只做其中一个，净解锁 = 0。
    排序按净解锁，其次毛解锁 —— 因为只有净解锁换来的是「不用再切回引擎」。
"""

import argparse
import importlib.util
import os
import re
import sys
from collections import defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.abspath(os.path.join(HERE, ".."))
CARD_ROOT = os.path.join(PROJECT, "Cards", "Data", "PlayerCards")
EFFECT_DIR = os.path.join(PROJECT, "Cards", "Effects", "PlayerCards")
LEDGER = os.path.join(PROJECT, "文档", "进度与核查", "原语缺口台账.md")

# ---------------------------------------------------------------- 词表外缺口
# `cardtext-audit.py` 的 GAP_FAMILIES 只覆盖「能用一个短语抓住」的族。
# 下列缺口是人工逐卡核出来的（散落在 原语需求-WM/JZ 的 §六/§十二/§十三/§十四），
# 词表里没有 ⇒ 会被漏判成「能写」。这里**只登记已有实测证据的**，不猜。
# 状态：open = 仍需扩引擎；加这条的唯一目的是把误判从「能写」里剔除。
EXTRA_GAPS = [
    # (族名, 卡文短语, 缺口层级, 说明)
    ("副名筛选", ("副名",), "原语级",
     "DeckSearchFilter 12 类字段无 `副名:`，且 .tres 的 SubCardName 全库为空 ⇒ 通道+数据双缺；"
     "原语需求-WM §14.2 P1 / §六「副名筛选」；实例 WM013、JZ009、MSJZ01"),
]

UNKNOWN_META = {"state": "unknown", "level": "原语级", "prio": ""}


def extra_gap_hits(text):
    """返回卡文命中的词表外缺口族名集合。"""
    hit = set()
    for fam, phrases, _level, _note in EXTRA_GAPS:
        if any(p in text for p in phrases):
            hit.add(fam)
    return hit


def load_audit():
    """按路径加载 cardtext-audit.py（文件名带连字符，不能普通 import）。"""
    path = os.path.join(HERE, "cardtext-audit.py")
    if not os.path.exists(path):
        sys.exit("[缺口排期] 找不到 工具/cardtext-audit.py —— 词表真源缺失，拒绝猜。")
    spec = importlib.util.spec_from_file_location("cardtext_audit", path)
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


# ---------------------------------------------------------------- 台账族状态

def read_family_status():
    """返回 {族名: {'state':..,'level':..,'prio':..}}；台账里没有的族不出现在结果里。

    台账 §二 列序：| # | 族 | 类别 | 卡数 | 包数 | 包分布 | A | B | C | 缺口层级 | 优先级 | 状态 |
    """
    if not os.path.exists(LEDGER):
        return {}
    status = {}
    in_table = False
    with open(LEDGER, "r", encoding="utf-8", errors="replace") as f:
        for line in f:
            s = line.strip()
            if s.startswith("## 二、总表"):
                in_table = True
                continue
            if in_table and s.startswith("## "):
                break
            if not in_table or not s.startswith("|"):
                continue
            cells = [c.strip() for c in s.strip("|").split("|")]
            if len(cells) < 4 or cells[0] in ("#", "") or set(cells[0]) <= set("-: "):
                continue
            name = cells[1].strip("*").strip()          # 台账族名带 markdown 粗体标记
            state_raw = cells[-1]
            level_raw = cells[-3] if len(cells) >= 6 else ""
            prio_raw = cells[-2] if len(cells) >= 6 else ""
            if "✅" in state_raw:
                state = "done"
            elif "🟡" in state_raw:
                state = "partial"
            else:
                state = "open"
            status[name] = {
                "state": state,
                "level": pick_level(level_raw),
                "prio": re.sub(r"[*️⃣]", "", prio_raw)[:8],
            }
    return status


def pick_level(raw):
    """缺口层级 → 粗估工作量档（键用于查 LEVEL_COST）。判定顺序不可换：
    '机制级（随 1）'、'原语级（关键词语义）' 这类带括号修饰的都按主干算。"""
    if "机制级" in raw:
        return "机制级"
    if "能力级" in raw:
        return "能力级"
    if "原语级" in raw:
        return "原语级"
    if "句式级" in raw:
        return "句式级"
    return "原语级"


# 工作量粗估（相对权重，非绝对时长；来源见 测试规范 §10.7.1 的批次实测节奏）
LEVEL_COST = {
    "句式级": 0.5,     # 加个参数位/筛选字段，连用例半天内
    "原语级": 1.0,     # 新动词/新字段/新谓词 + 负例，约半天到一天
    "能力级": 2.0,     # 跨动作传值/状态迁移/新时机
    "机制级": 4.0,     # 新规则层（新对抗类型/新区域/新状态机），单独立项
}


def family_state(fam, ledger_status, alias):
    """族名对齐：先精确，再走别名（别名是台账名→词表名，这里反查）。"""
    if fam in ledger_status:
        return ledger_status[fam], fam
    for ledger_name, vocab_name in alias.items():
        if vocab_name == fam and ledger_name in ledger_status:
            return ledger_status[ledger_name], ledger_name
    return dict(UNKNOWN_META), None


# ---------------------------------------------------------------- 扫描

def scan_packages(audit, pkgs):
    """返回 [{pkg, cid, done, gaps:set, sentences:int}]，只含有 Effects 的卡。"""
    rows = []
    if not os.path.isdir(CARD_ROOT):
        sys.exit("[缺口排期] 找不到 Cards/Data/PlayerCards —— 工程根推导有误。")
    for pkg in sorted(os.listdir(CARD_ROOT)):
        if pkgs and pkg not in pkgs:
            continue
        pdir = os.path.join(CARD_ROOT, pkg)
        if not os.path.isdir(pdir):
            continue
        done_ids = set()
        edir = os.path.join(EFFECT_DIR, pkg)
        if os.path.isdir(edir):
            for fn in os.listdir(edir):
                if fn.endswith(".cs"):
                    done_ids.add(fn.split("_", 1)[0])
        for fn in sorted(os.listdir(pdir)):
            if not fn.endswith(".tres"):
                continue
            cid = fn.split("_", 1)[0]
            if cid.startswith("ZH"):
                continue          # 转变面（ZH 前缀）不是独立卡：CardIndexBuilder 也跳过它，
                                  # 否则同一张卡会被算两次（2026-11-11 卡索引 667→671 的同类坑）
            try:
                effects = audit.read_effects(os.path.join(pdir, fn))
            except Exception as exc:                       # 解析失败不静默吞掉
                print(f"[缺口排期] ⚠ 解析失败 {pkg}/{fn}: {exc}", file=sys.stderr)
                continue
            if not effects:
                continue
            try:
                with open(os.path.join(pdir, fn), "r", encoding="utf-8", errors="replace") as fh:
                    has_alternate = "AlternateFormPath" in fh.read()
            except OSError:
                has_alternate = False
            gaps = set()
            n_sent = 0
            for text in effects:
                gaps |= extra_gap_hits(text)           # 词表外缺口（人工登记）
                for sent in audit.split_sentences(text):
                    n_sent += 1
                    for fam in audit.hit_gaps(sent):
                        gaps.add(fam)
            rows.append({
                "pkg": pkg,
                "cid": cid,
                "done": cid in done_ids,
                "gaps": gaps,
                "sentences": n_sent,
                "alt": has_alternate,
            })
    return rows


# ---------------------------------------------------------------- 输出

def w(s):
    """显示宽度：CJK/全角按 2 算。"""
    return sum(2 if ord(ch) > 0x2E7F else 1 for ch in s)


def pad(s, width, right=False):
    d = max(0, width - w(s))
    return (" " * d + s) if right else (s + " " * d)


def main():
    ap = argparse.ArgumentParser(description="原语缺口排期：按净解锁排序")
    ap.add_argument("--pkg", default="", help="只看这些包，逗号分隔（缺省=全库）")
    ap.add_argument("--family", default="", help="单族明细：列出命中卡与还缺什么")
    ap.add_argument("--top", type=int, default=0, help="只列前 N 族")
    ap.add_argument("--ready", action="store_true", help="只列「现在就能写」的卡号（不动引擎那批）")
    args = ap.parse_args()

    audit = load_audit()
    pkgs = {p.strip().upper() for p in args.pkg.split(",") if p.strip()}
    ledger_status = read_family_status()
    alias = getattr(audit, "LEDGER_ALIAS", {})

    # 族 → 状态；未知状态的族按 open 处理，但单独提示（可能台账漏行）
    states, unknown = {}, []
    for fam, _phrases, _cat, _note in audit.GAP_FAMILIES:
        meta, matched = family_state(fam, ledger_status, alias)
        states[fam] = meta
        if meta["state"] == "unknown":
            unknown.append(fam)
    for fam, _phrases, level, _note in EXTRA_GAPS:      # 词表外缺口：状态恒为 open
        states.setdefault(fam, {"state": "open", "level": level, "prio": ""})

    rows = scan_packages(audit, pkgs)
    if not rows:
        sys.exit("[缺口排期] 没扫到任何卡 —— 检查 --pkg 拼写。")

    # 每张未做卡的「仍缺族」集合。
    # 关键区分：「索引缺口 / 已有机制」= 引擎已有能力、只是卡文措辞没进句式索引
    # ⇒ 这些卡**不需要动引擎**，现在就能写。把它们排进"待扩原语"会让整张表失真。
    cat_of = {f: c for f, _p, c, _n in audit.GAP_FAMILIES}
    for fam, _p, _l, _n in EXTRA_GAPS:
        cat_of.setdefault(fam, "原语缺口")
    FREE_CATS = ("索引缺口", "已有机制")
    def needs_engine(fam):
        return cat_of.get(fam) not in FREE_CATS

    open_fams = {f for f, meta in states.items() if meta["state"] != "done"}
    pending = []          # (row, 需引擎的仍缺族集合)
    free_ready = []       # 未做、但没有任何需引擎缺口的卡
    for r in rows:
        if r["done"]:
            continue
        missing = {f for f in (r["gaps"] & open_fams) if needs_engine(f)}
        if missing:
            pending.append((r, missing))
        else:
            free_ready.append(r)

    # 单族明细
    if args.ready:
        print(f"\n=== 未命中任何已知缺口族：{len(free_ready)} 张（上界，需逐卡核）===")
        by_pkg = defaultdict(list)
        for r in free_ready:
            by_pkg[r["pkg"]].append(r["cid"])
        for p in sorted(by_pkg, key=lambda x: (-len(by_pkg[x]), x)):
            print(f"\n  {p}（{len(by_pkg[p])}）：{' '.join(sorted(by_pkg[p]))}")
        print("\n⚠ 名单里的人并非都能直接写：词表只覆盖「一个短语能抓住」的族，")
        print("   「下一张 −N 费用减免」「资产区图标计数」「文本框抹除」「逐目标 X」这类抓不到。")
        print("   用途是缩小复核面（从 358 张缩到这批），不是代替逐卡核。")
        return

    # 单族明细
    if args.family:
        fam = args.family
        if fam not in states:
            close = [f for f in states if fam in f]
            hint = ("；相近族：" + "、".join(close)) if close else ""
            sys.exit(f"[缺口排期] 词表里没有族「{fam}」{hint}")
        kind = "需动引擎" if needs_engine(fam) else "不需动引擎（引擎已有，只缺索引/措辞）"
        print(f"\n=== 族「{fam}」· 状态 {states[fam]['state']}/{states[fam]['level']} · {kind} ===")
        hit = [(r, m) for r, m in pending if fam in m]
        solo = [(r, m) for r, m in hit if m == {fam}]
        print(f"命中未做卡 {len(hit)} 张，其中只差这一族 {len(solo)} 张\n")
        if not hit:
            print("  无（该族状态可能已是 ✅；加 --include-done 复核）。")
        for r, m in sorted(hit, key=lambda x: (len(x[1]), x[0]["pkg"], x[0]["cid"])):
            others = sorted(m - {fam})
            tag = "净解锁" if not others else "还缺 " + "/".join(others)
            note = ""
            # .tres 有 AlternateFormPath ⇒ 卡文里的「转变」可能是已实现的卡面换面
            # （CardTemplateLookup.ResolveAlternateForm / RefreshAfterTemplateChange 已落地），
            # 不是「秘社身份切换」。这类必须人工核，别按族名直接排期。
            if "转变" in fam and r.get("alt"):
                note = "  ⚠ 有 AlternateFormPath：转变可能是已实现的卡面换面，需人工核"
            print(f"  {r['pkg']} {r['cid']}  {tag}{note}")
        return

    # 聚合
    gross = defaultdict(list)
    net = defaultdict(list)
    for r, missing in pending:
        for fam in missing:
            gross[fam].append(r)
            if len(missing) == 1:
                net[fam].append(r)

    ratio = {}
    for f in open_fams:
        cost = LEVEL_COST.get(states[f]["level"], 1.0)
        ratio[f] = len(net.get(f, [])) / cost

    order = sorted(
        (f for f in open_fams if gross.get(f) or net.get(f)),
        # 先按「性价比 = 净解锁 / 工作量」降序：解锁 21 张的机制级不如解锁 11 张的句式级。
        # 🟡 部分实现 一律排后：已有基础通道，多数卡现在就能写，不构成排期阻塞。
        key=lambda f: (states[f]["state"] == "partial", -ratio[f],
                       -len(net.get(f, [])), -len(gross.get(f, [])), f),
    )
    order = [f for f in order if states[f]["state"] != "done"]
    if args.top > 0:
        order = order[:args.top]

    scope = "全库" if not pkgs else "/".join(sorted(pkgs))
    total_undone = sum(1 for r in rows if not r["done"])
    print(f"\n===== 原语缺口排期（{scope}）=====")
    print(f"卡库 {len(rows)} 张（有卡文效果）｜已做 {sum(1 for r in rows if r['done'])} 张"
          f"｜未做 {total_undone} 张")
    print(f"  ├─ 未命中任何已知缺口族（粗扫**上界**，需逐卡核）：**{len(free_ready)} 张**")
    print(f"  └─ 命中需引擎缺口：{len(pending)} 张\n")

    if free_ready:
        pdist = defaultdict(int)
        for r in free_ready:
            pdist[r["pkg"]] += 1
        dist = " ".join(f"{p}{n}" for p, n in sorted(pdist.items(), key=lambda x: (-x[1], x[0])))
        print(f"「未命中」按包：{dist}")
        print("  ⚠ 这是上界、不是「都能写」：词表只覆盖一个短语能抓住的族；")
        print("    「下一张 −N 费用减免」「资产区图标计数」「文本框抹除」「逐目标 X」等抓不到")
        print("    （见 原语需求-WM §六 / §14.2）。已知实例 WM013 靠「副名」一条已扣掉，")
        print("    同类漏判仍可能。用途是**把复核面从全部未做卡缩到这一批**，")
        print("    不是代替逐卡核卡文。\n")

    head = ["族", "类别", "层级", "净解锁", "毛解锁", "性价比", "状态", "涉及包"]
    W = [22, 12, 7, 6, 6, 7, 6, 24]
    print("  ".join(pad(h, x) for h, x in zip(head, W)))
    print("  ".join("-" * x for x in W))
    shown_partial_header = False
    for fam in order:
        if states[fam]["state"] == "partial" and not shown_partial_header:
            shown_partial_header = True
            print("  ── 以下为 🟡 部分实现：已有基础通道，多数卡现在就能写，别当阻塞 ──")
        pdist = defaultdict(int)
        for r in gross.get(fam, []):
            pdist[r["pkg"]] += 1
        dist = " ".join(f"{p}{n}" for p, n in sorted(pdist.items(), key=lambda x: (-x[1], x[0])))
        st = {"done": "✅已实现", "partial": "🟡部分", "open": "⬜缺", "unknown": "?未登记"}[states[fam]["state"]]
        print("  ".join([
            pad(fam, W[0]),
            pad(cat_of.get(fam, ""), W[1]),
            pad(states[fam]["level"], W[2]),
            pad(str(len(net.get(fam, []))), W[3], right=True),
            pad(str(len(gross.get(fam, []))), W[4], right=True),
            pad(f"{ratio[fam]:.1f}", W[5], right=True),
            pad(st, W[6]),
            dist,
        ]))

    unknown = [f for f in unknown if cat_of.get(f) not in FREE_CATS]
    if unknown:
        print(f"\n⚠ 台账 §二 里查不到状态的族：{'、'.join(unknown)}")
        print("  （按「仍缺」计入；若其实已实现，请到台账补 ✅ 行，否则排期会一直推荐它。）")

    # 建议下一批：净解锁 > 0 的族里取排序靠前者
    batch = [f for f in order if net.get(f)]
    if batch:
        covered = set()
        for f in batch[:5]:
            covered |= {r["cid"] for r in net[f]}
        print(f"\n建议下一批（净解锁 > 0，按序做）：{' → '.join(batch[:5])}")
        print(f"  做完这 {len(batch[:5])} 族，可连续写 {len(covered)} 张卡，中间不必再回引擎。")
    else:
        print("\n没有净解锁 > 0 的族：所有未做卡都同时缺多族。")
        print("  ⇒ 先按毛解锁排序做「最大的那个」，做完重跑本脚本，净解锁会浮现。")

    print("\n注：一张卡可命中多个族，各列不可相加；毛解锁 ⊃ 净解锁。")
    print("    净解锁才等于「做完就能写脚本」；性价比 = 净解锁 ÷ 工作量权重")
    print(f"    （句式级 {LEVEL_COST['句式级']} / 原语级 {LEVEL_COST['原语级']} / "
          f"能力级 {LEVEL_COST['能力级']} / 机制级 {LEVEL_COST['机制级']}，见 LEVEL_COST）。")
    print("    「索引缺口 / 已有机制」不计入本表——它们不动引擎，已算进上面的「未命中」。")


if __name__ == "__main__":
    main()
