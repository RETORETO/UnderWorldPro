#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""台账对账：把「.tres 卡面 → 导出节点 → 验收承诺 → 实测场景」串成一条可审核的链。

三个数据源各管一段，互相不替代：

  · `文档/进度与核查/规则契约/生成/card-abilities.json`
      —— 由 `工具/规则契约.py export` 从**注册后的真实对象**导出。它回答「这张卡实际有几个义务节点」。
  · `规则/卡片验收承诺.json`
      —— 每条承诺绑一个节点（`nodePath`）和若干场景（`requiredScenarios`）。它回答「这个节点靠哪个场景背书」。
  · 测试报告（`logs/<run>.json`）
      —— 每个用例带 `scenarios` 与其 `status`。它回答「这个场景这一轮真的跑绿了没有」。

台账（`文档/进度与核查/效果台账/玩家卡-<包>.md`）只提供人工状态列；本脚本**不替人填 ✅**，
只把「有节点 + 有承诺 + 有实测通过场景」的行标成 `可收口候选`，其余标成缺口原因。

用法：
    python 工具/台账对账.py --pkg=XG --report=logs/xg-r5-verify.json
    python 工具/台账对账.py --pkg=XG --report=logs/xg-r5-verify.json --write
"""

import argparse
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
GEN = os.path.join(ROOT, "文档", "进度与核查", "规则契约", "生成")
LEDGER_DIR = os.path.join(ROOT, "文档", "进度与核查", "效果台账")
COMMIT_DIR = os.path.join(ROOT, "规则")

# 台账「状态」列取值（见 玩家卡-XG.md 表头）
OPEN_STATES = {"⬜ 未开始", "🟡 已接线", "⛔ 阻塞"}
CLOSED_STATES = {"✅ 已核查", "➖ 非效果"}

# 义务节点：能力 / 模式 / 卡级规则。`kind == "card"` 是印刷值与卡名，不参与覆盖义务。
OBLIGATION_KINDS = {"ability", "mode", "cardRule"}


def read_ledger(pkg):
    """解析台账表：返回 [{id, card, text, state, impl, test, note}]（跳过表头与说明行）。"""
    path = os.path.join(LEDGER_DIR, "玩家卡-%s.md" % pkg)
    if not os.path.exists(path):
        sys.exit("找不到台账：%s" % path)
    rows = []
    for line in open(path, encoding="utf-8"):
        line = line.rstrip("\n")
        if not line.startswith("| %s" % pkg):
            continue
        cells = [c.strip() for c in line.strip().strip("|").split("|")]
        if len(cells) < 6:
            continue
        rows.append({
            "id": cells[0],
            "card": cells[1],
            "text": cells[2],
            "state": cells[3],
            "impl": cells[4],
            "test": cells[5],
            "note": cells[6] if len(cells) > 6 else "",
        })
    return rows


def ledger_key(card_label):
    """`XG015 雾涌海怪` -> `XG015`。"""
    m = re.match(r"^([A-Z]+\d+)", card_label.strip())
    return m.group(1) if m else card_label.strip()


def load_nodes(pkg):
    path = os.path.join(GEN, "card-abilities.json")
    data = json.load(open(path, encoding="utf-8"))
    by_card = {}
    for node in data["nodes"]:
        if node.get("source") != "player":
            continue
        uid = node.get("cardUid") or ""
        if not uid.startswith(pkg):
            continue
        by_card.setdefault(uid, []).append(node)
    return by_card


def load_expectations():
    data = json.load(open(os.path.join(COMMIT_DIR, "卡片验收承诺.json"), encoding="utf-8"))
    by_card = {}
    for exp in data.get("expectations") or []:
        by_card.setdefault(exp.get("cardUid"), []).append(exp)
    return by_card


def load_report(path):
    """场景 -> 状态。支持逗号分隔的多份报告（同一场景任一份通过即算通过）。"""
    if not path:
        return {}, None
    paths = [x.strip() for x in path.split(",") if x.strip()]
    paths = [x for x in paths if os.path.exists(x)]
    if not paths:
        return {}, None
    merged = None
    for one in paths:
        data = json.load(open(one, encoding="utf-8"))
        if merged is None:
            merged = dict(data)
            merged["suites"] = list(data.get("suites") or [])
            merged["failures"] = list(data.get("failures") or [])
            merged["selectedSuites"] = data.get("selectedSuites", 0)
            merged["casesPassed"] = data.get("casesPassed", 0)
        else:
            merged["suites"].extend(data.get("suites") or [])
            merged["failures"] = (merged.get("failures") or []) + list(data.get("failures") or [])
            merged["selectedSuites"] = merged.get("selectedSuites", 0) + data.get("selectedSuites", 0)
            merged["casesPassed"] = merged.get("casesPassed", 0) + data.get("casesPassed", 0)
            merged["casesFailed"] = merged.get("casesFailed", 0) + data.get("casesFailed", 0)
            merged["engineErrors"] = merged.get("engineErrors", 0) + data.get("engineErrors", 0)
            merged["exitCode"] = max(merged.get("exitCode", 0), data.get("exitCode", 0))
    data = merged
    seen = {}
    for suite in data.get("suites") or []:
        for method in suite.get("methods") or []:
            for sid in method.get("scenarios") or []:
                # 同一场景被多个用例引用时，只要有一次通过就算通过
                prev = seen.get(sid)
                if prev is None or (prev != "passed" and method.get("status") == "passed"):
                    seen[sid] = method.get("status")
    return seen, data


def check_scenarios_exist(ids):
    """承诺里写的场景是否真的在源码里出现过（防「承诺引用空气」）。"""
    idx = scenario_index()
    return [sid for sid in ids if sid not in idx]


_SCENARIO_INDEX = None


def scenario_index():
    global _SCENARIO_INDEX
    if _SCENARIO_INDEX is not None:
        return _SCENARIO_INDEX
    pattern = re.compile(r'\[Scenario\(\s*"([^"]+)"')
    idx = set()
    base = os.path.join(ROOT, "Script", "Tests")
    for dirpath, _, files in os.walk(base):
        for name in files:
            if not name.endswith(".cs"):
                continue
            try:
                text = open(os.path.join(dirpath, name), encoding="utf-8", errors="replace").read()
            except OSError:
                continue
            idx.update(pattern.findall(text))
    _SCENARIO_INDEX = idx
    return idx


def audit(pkg, report_path):
    rows = read_ledger(pkg)
    nodes = load_nodes(pkg)
    exps = load_expectations()
    passed, report = load_report(report_path)
    exists = scenario_index()

    cards = {}
    for row in rows:
        key = ledger_key(row["card"])
        cards.setdefault(key, {"rows": [], "uid": key}).setdefault("rows", []).append(row)

    result = []
    for key in sorted(cards):
        card = cards[key]
        oblig = [n for n in nodes.get(key, []) if n.get("kind") in OBLIGATION_KINDS]
        card_exps = exps.get(key, [])
        exp_by_path = {e.get("nodePath"): e for e in card_exps}

        open_rows = [r for r in card["rows"] if r["state"] in OPEN_STATES]
        all_scenarios = []
        for e in card_exps:
            all_scenarios.extend(e.get("requiredScenarios") or [])
        all_scenarios = sorted(set(all_scenarios))
        passed_scenarios = [s for s in all_scenarios if passed.get(s) == "passed"]
        missing_in_code = [s for s in all_scenarios if s not in exists]

        unclaimed = [n["nodePath"] for n in oblig if n["nodePath"] not in exp_by_path]
        no_scenario = [e.get("nodePath") for e in card_exps
                       if not (e.get("requiredScenarios") or [])]
        # 有承诺但所有场景本轮都没跑绿（定向跑的常态，不能当缺口，只标注）
        unverified = [e.get("nodePath") for e in card_exps
                      if e.get("requiredScenarios") and
                      not any(passed.get(s) == "passed" for s in e["requiredScenarios"])]

        result.append({
            "card": key,
            "rows": len(card["rows"]),
            "allRows": card["rows"],
            "openRows": open_rows,
            "closedRows": len([r for r in card["rows"] if r["state"] in CLOSED_STATES]),
            "nodes": oblig,
            "expectations": card_exps,
            "scenarios": all_scenarios,
            "passedScenarios": passed_scenarios,
            "missingInCode": missing_in_code,
            "unclaimedNodes": unclaimed,
            "noScenarioExpectations": no_scenario,
            "unverifiedExpectations": unverified,
        })
    return result, report, passed


def render(result, report, pkg, report_path):
    texts = node_texts(pkg)
    total_rows = sum(c["rows"] for c in result)
    total_open = sum(len(c["openRows"]) for c in result)
    total_nodes = sum(len(c["nodes"]) for c in result)
    total_unclaimed = sum(len(c["unclaimedNodes"]) for c in result)
    total_missing_code = len({s for c in result for s in c["missingInCode"]})
    total_rows_no_node = sum(len([r for r in c["openRows"] if not match_nodes(r, c, texts)])
                             for c in result)
    total_nodes_no_row = sum(len([n for n in c["nodes"] if row_of_node(n, c, texts) == "—"])
                             for c in result)
    total_exps = sum(len(c["expectations"]) for c in result)
    full_exps = sum(1 for c in result for e in c["expectations"]
                    if (e.get("requiredScenarios") or []) and
                    all(s in c["passedScenarios"] for s in e["requiredScenarios"]))

    out = []
    add = out.append
    add("# %s 台账对账（逐条证据链）" % pkg)
    add("")
    add("> 生成：`python 工具/台账对账.py --pkg=%s --report=%s`" % (pkg, report_path or "—"))
    add(">")
    add("> 链：`.tres` 卡面 → 导出节点（`生成/card-abilities.json`）→ 验收承诺（`规则/卡片验收承诺.json`）"
        "→ 场景实测（报告 `%s`）" % os.path.basename(report_path or "—"))
    add(">")
    add("> 本表**不代填台账状态**：`可收口候选` 只说明「有节点＋有承诺＋有实测通过场景」，"
        "标 `✅ 已核查` 仍需人工比对卡面语义。")
    add("")
    if report:
        add("- 报告：`%s`，套件 %s／用例 通过 %s、失败 %s、引擎错误 %s，退出 %s"
            % (report.get("startedAt", "—"), report.get("selectedSuites"),
               report.get("casesPassed"), report.get("casesFailed"),
               report.get("engineErrors"), report.get("exitCode")))
        failures = report.get("failures") or []
        for f in failures:
            add("  - 失败：`%s.%s` —— %s" % (f.get("suite"), f.get("case"), clip(f.get("message", ""), 90)))
    else:
        add("- 报告：**未提供**（只做结构对账，场景一列标为 `未实测`）")
    add("")
    add("## 一、总量")
    add("")
    add("| 指标 | 值 |")
    add("| --- | ---: |")
    add("| 台账行（效果条目） | %d |" % total_rows)
    add("| 未收口行（⬜／🟡／⛔） | %d |" % total_open)
    add("| 义务节点（能力／模式／卡级规则） | %d |" % total_nodes)
    add("| 无承诺的义务节点 | %d |" % total_unclaimed)
    add("| 承诺引用了源码里不存在的场景 | %d |" % total_missing_code)
    add("| 台账未收口行中「卡文与任何节点都对不上」（切分待人工） | %d |" % total_rows_no_node)
    add("| 义务节点中「找不到对应台账行」（切分待人工） | %d |" % total_nodes_no_row)
    add("| 承诺（节点级）／其中本组报告里**全部**引用场景都跑绿 | %d／%d |" % (total_exps, full_exps))
    add("")

    add("## 二、逐卡总表")
    add("")
    add("| 卡 | 台账行 | 未收口 | 义务节点 | 无承诺节点 | 承诺 | 场景(引用/实测绿) | 结论 |")
    add("| --- | ---: | ---: | ---: | ---: | ---: | --- | --- |")
    for c in result:
        verdict = verdict_of(c)
        add("| %s | %d | %d | %d | %d | %d | %d/%d | %s |" % (
            c["card"], c["rows"], len(c["openRows"]), len(c["nodes"]),
            len(c["unclaimedNodes"]), len(c["expectations"]),
            len(c["scenarios"]), len(c["passedScenarios"]), verdict))
    add("")

    add("## 三、未收口卡的逐条明细")
    add("")
    for c in result:
        if not c["openRows"] and not c["unclaimedNodes"] and not c["noScenarioExpectations"]:
            continue
        add("### %s" % c["card"])
        add("")
        add("| 台账行 | 状态 | 卡面原文 | 实测场景 |")
        add("| --- | --- | --- | --- |")
        for r in c["openRows"]:
            hits = []
            for n in match_nodes(r, c, texts):
                e = next((x for x in c["expectations"] if x.get("nodePath") == n["nodePath"]), None)
                hits.extend((e or {}).get("requiredScenarios") or [])
            hits = sorted(set(hits))
            add("| %s | %s | %s | %s |" % (
                r["id"], r["state"], clip(r["text"], 80),
                "、".join("`%s`(%s)" % (s, mark(c, s)) for s in hits) if hits else "—"))
        add("")
        add("| 义务节点 | 承诺 | 台账行 | 场景 | 实测 |")
        add("| --- | --- | --- | --- | --- |")
        for n in c["nodes"]:
            e = next((x for x in c["expectations"] if x.get("nodePath") == n["nodePath"]), None)
            sc = (e or {}).get("requiredScenarios") or []
            add("| `%s` (%s) | %s | %s | %s | %s |" % (
                n["nodePath"], n["kind"], "有" if e else "**缺**",
                row_of_node(n, c, texts), "、".join("`%s`" % s for s in sc) if sc else "—",
                "、".join(mark(c, s) for s in sc) if sc else "—"))
        add("")
        orphan_rows = [r["id"] for r in c["openRows"] if not match_nodes(r, c, texts)]
        if orphan_rows:
            add("> 切分提示：以下台账行按序号找不到对应义务节点（可能一行合并了多个效果，或该行是"
                "共享规则/前缀）：%s" % "、".join(orphan_rows))
            add("")
    if not any(c["openRows"] or c["unclaimedNodes"] or c["noScenarioExpectations"] for c in result):
        add("（无）")
        add("")

    add("## 四、缺口清单")
    add("")
    gaps = 0
    for c in result:
        for path in c["unclaimedNodes"]:
            add("- **缺承诺**：`%s` 的 `%s`" % (c["card"], path))
            gaps += 1
        for path in c["noScenarioExpectations"]:
            add("- **承诺无场景**：`%s` 的 `%s`" % (c["card"], path))
            gaps += 1
        for sid in c["missingInCode"]:
            add("- **场景不存在**：`%s` 承诺引用 `%s`" % (c["card"], sid))
            gaps += 1
    if not gaps:
        add("（无结构性缺口）")
    add("")
    add("## 五、切分待人工（台账行 ↔ 真实节点不是 1:1）")
    add("")
    add("台账是**按卡面句子**切的，导出节点是**按生产对象**切的，两者天然会错位。"
        "下面两类不判违规，只列出来供人工确认归属：")
    add("")
    add("### 5.1 台账行对不上任何节点（多半是「[前缀] 结附于…」「额外费用」这类由共享规则消费的行）")
    add("")
    any_row = False
    for c in result:
        for r in c["openRows"]:
            if match_nodes(r, c, texts):
                continue
            add("- `%s` %s：%s" % (c["card"], r["id"], clip(r["text"], 60)))
            any_row = True
    if not any_row:
        add("（无）")
    add("")
    add("### 5.2 节点找不到对应台账行（多半是卡级规则 `UniqueField`／模式节点／同一行的第二个词条）")
    add("")
    any_node = False
    for c in result:
        for n in c["nodes"]:
            if row_of_node(n, c, texts) != "—":
                continue
            add("- `%s` `%s` (%s)" % (c["card"], n["nodePath"], n["kind"]))
            any_node = True
    if not any_node:
        add("（无）")
    add("")
    add("## 六、场景未在本轮实测的承诺（不是缺口，需下一轮补跑）")
    add("")
    listed = 0
    for c in result:
        for path in c["unverifiedExpectations"]:
            add("- `%s` 的 `%s`" % (c["card"], path))
            listed += 1
    if not listed:
        add("（全部承诺场景都在本轮实测通过）")
    add("")
    return "\n".join(out), {
        "rows": total_rows, "open": total_open, "nodes": total_nodes,
        "unclaimed": total_unclaimed, "missingCode": total_missing_code,
        "rowsNoNode": total_rows_no_node, "nodesNoRow": total_nodes_no_row,
    }


def verdict_of(c):
    if c["missingInCode"]:
        return "**场景不存在**"
    if c["unclaimedNodes"]:
        return "缺承诺"
    if c["noScenarioExpectations"]:
        return "承诺无场景"
    if c["openRows"] and c["passedScenarios"]:
        return "可收口候选"
    if c["openRows"]:
        return "待补实测"
    return "已收口"


def mark(c, sid):
    if sid not in scenario_index():
        return "✗不存在"
    if not c["scenarios"]:
        return "?"
    return "绿" if sid in c["passedScenarios"] else "未实测"


def scenarios_for_row(row, card):
    """台账行 → 场景：按序号后缀（`XG015-1` → `_1_`）在承诺节点的 `effectId` 上找，
    找不到就退回卡级（承诺里 sourceRefs 指向该卡）。只用于人工定位，不参与判定。"""
    suffix = row["id"].split("-")[-1]
    hits = []
    for e in card["expectations"]:
        eid = e.get("effectId") or ""
        if re.search(r"_%s_" % re.escape(suffix), eid) or eid.endswith("_%s" % suffix):
            hits.extend(e.get("requiredScenarios") or [])
    return sorted(set(hits))


def node_texts(pkg):
    """effectId -> CardText（从效果源码里抓 `EffectId` 与紧随其后的 `CardText`）。
    这是台账行与义务节点之间**唯一可靠**的桥：两边都抄自 `.tres` 同一句卡文。"""
    import glob
    out = {}
    cur = None
    pair = re.compile(r'EffectId\s*=\s*"([^"]+)"|CardText\s*=\s*"((?:[^"\\]|\\.)*)"')
    for path in glob.glob(os.path.join(ROOT, "Cards", "Effects", "PlayerCards", pkg, "*.cs")):
        try:
            text = open(path, encoding="utf-8", errors="replace").read()
        except OSError:
            continue
        for m in pair.finditer(text):
            if m.group(1):
                cur = m.group(1)
            elif cur:
                out.setdefault(cur, m.group(2))
    return out


def norm(text):
    """卡文归一：去掉空白与常见标点，只留字面，避免排版差异干扰比对。"""
    text = text or ""
    for ch in " 　\t，。、：；！？【】「」（）()《》\"“”\'’":
        text = text.replace(ch, "")
    return text


def seq_of(effect_id):
    """`XG015_1_Confusion` -> `1`；`XG007_3_X` -> `3`；没有序号返回 None。"""
    m = re.search(r"_(\d+)(?:_|$)", effect_id or "")
    return m.group(1) if m else None


def match_nodes(row, card, texts):
    """台账行 -> 义务节点：优先整句相等，其次双向包含（前缀行会包含多句）。"""
    target = norm(row["text"])
    if not target:
        return []
    hits = []
    for n in card["nodes"]:
        eid = n.get("effectId") or ""
        body = norm(texts.get(eid, ""))
        if not body:
            continue
        if body == target or body in target or target in body:
            hits.append(n)
    if hits:
        return hits
    # 兜底：`EffectData` 没写 `CardText` 的节点，只能按序号对（弱证据，人工以卡面为准）
    suffix = row["id"].split("-")[-1]
    return [n for n in card["nodes"] if seq_of(n.get("effectId") or "") == suffix]



# 卡级规则节点在 `.tres` 里没有独立的整句卡文，只能按台账里的**固定词头**关联。
CARD_RULE_HINTS = {
    "ExtraCost": ["额外费用"],
    "UniqueField": ["独有"],
    "NonAsset": ["非资产"],
    "InherentRules": ["固有"],
}


def row_of_node(node, card, texts=None):
    """义务节点 -> 台账行（用卡文同一句做桥；卡级规则按固定词头；都匹配不到写 `—`）。"""
    texts = texts or {}
    key = node.get("cardRuleKey") or ""
    if key:
        hints = CARD_RULE_HINTS.get(key, [])
        hits = [r["id"] for r in (card.get("allRows") or [])
                if any(h in (r["text"] or "") for h in hints)]
        return "、".join(sorted(set(hits))) if hits else "—"
    body = norm(texts.get(node.get("effectId") or "", ""))
    if not body:
        seq = seq_of(node.get("effectId") or "")
        hits = [r["id"] for r in (card.get("allRows") or [])
                if seq and r["id"].split("-")[-1] == seq]
        return "、".join(hits) if hits else "—"
    hits = []
    for row in card.get("allRows") or []:
        chunk = norm(row["text"])
        if chunk and (chunk == body or body in chunk or chunk in body):
            hits.append(row["id"])
    return "、".join(sorted(set(hits))) if hits else "—"


def rows_of_card_hit_node(row, card):
    suffix = row["id"].split("-")[-1]
    for n in card["nodes"]:
        eid = n.get("effectId") or ""
        if eid and (re.search(r"_%s(_|$)" % re.escape(suffix), eid) or eid.endswith("_%s" % suffix)):
            return True
    return False


def clip(text, n):
    return text if len(text) <= n else text[: n - 1] + "…"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--pkg", default="XG")
    ap.add_argument("--report", default="")
    ap.add_argument("--write", action="store_true")
    args = ap.parse_args()

    result, report, _ = audit(args.pkg, args.report)
    text, stats = render(result, report, args.pkg, args.report)
    print(text)
    print("\n[stats] %s" % json.dumps(stats, ensure_ascii=False))
    if args.write:
        out = os.path.join(ROOT, "文档", "进度与核查", "规则契约",
                           "%s台账对账-2026-12-04.md" % args.pkg)
        with open(out, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(text + "\n")
        print("[write] %s" % out)


if __name__ == "__main__":
    main()
