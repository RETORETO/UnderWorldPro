#!/usr/bin/env python3
"""静态版本锁影响面清单；候选发现器，不判定运行时合规。

python 工具/scan-card-version-locks.py [--out DIRECTORY]
扫描所有 .tres 及其对应声明源码；去除 C# 注释后提取声明，不执行构建器。
输出逐卡 CSV、声明命中证据 CSV、摘要 JSON；动态构建/授予只能作为后续人工追踪。
"""
import argparse
import csv
import importlib.util
import json
import re
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
spec = importlib.util.spec_from_file_location("cardtext_audit", ROOT / "工具/cardtext-audit.py")
audit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(audit)

# 保留字符串，去注释并保留行号；mask 用来数对象初始化器的括号，避免字符串里的括号干扰。
TOKEN = re.compile(r'@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\'|//[^\n]*|/\*[\s\S]*?\*/')


def uncomment(text):
    return TOKEN.sub(lambda m: re.sub(r"[^\n]", " ", m[0]) if m[0].startswith(("//", "/*")) else m[0], text)


def blocks(code, typename):
    masked = TOKEN.sub(lambda m: re.sub(r"[^\n]", " ", m[0]), code)
    for match in re.finditer(r"new\s+" + typename + r"\s*(?:\(\s*\))?\s*\{", masked):
        start = match.end() - 1
        depth = 1
        pos = start + 1
        while pos < len(masked) and depth:
            depth += (masked[pos] == "{") - (masked[pos] == "}")
            pos += 1
        if depth:
            raise ValueError(f"unclosed {typename} at {start}")
        yield start, code[start:pos]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, default=ROOT / "文档/进度与核查/单卡版本锁范围数据")
    args = parser.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    rows, evidence = [], []
    paths = sorted((ROOT / "Cards/Data").rglob("*.tres"))
    for data in paths:
        uid, name = audit.read_uid_name(str(data))
        if not uid:
            raise ValueError(f"missing UID: {data}")
        raw_data = data.read_text(encoding="utf-8-sig")
        text = "\n".join(audit.read_effects(str(data)))
        card_text = re.search(r'^CardText\s*=\s*"((?:\\.|[^"\\])*)"', raw_data, re.M)
        if card_text:
            text = text + ("\n" if text else "") + audit._unescape(card_text[1])
        kind = data.relative_to(ROOT / "Cards/Data").parts[0]
        source = {"PlayerCards": ROOT / "Cards/Effects", "AreaCards": ROOT / "Cards/Effects",
                  "CouncilCards": ROOT / "Cards/Script/CouncilCards"}[kind] / data.relative_to(ROOT / "Cards/Data")
        if kind == "CouncilCards":
            source = ROOT / "Cards/Script" / data.relative_to(ROOT / "Cards/Data")
        source = source.with_suffix(".cs")
        if not source.exists():
            alternatives = list(source.parent.glob(source.stem + "_Effects.cs"))
            if len(alternatives) == 1:
                source = alternatives[0]
        code = uncomment(source.read_text(encoding="utf-8-sig")) if source.exists() else ""
        reasons = set()

        def hit(family, offset, detail):
            reasons.add(family)
            evidence.append({"卡号": uid.split("_")[0], "卡名": name, "族": family,
                             "源码": source.relative_to(ROOT).as_posix(),
                             "行号": code.count("\n", 0, offset) + 1, "证据": detail})

        for offset, block in blocks(code, "TargetSpec"):
            kinds = re.findall(r"\bKind(?:Alt)?\s*=\s*TargetKind\.(\w+)", block)
            if any(k not in {"None", "Area", "Player"} for k in kinds) and not re.search(r"NeedsSelection\s*=\s*false", block):
                hit("卡目标声明", offset, "/".join(kinds))
        for match in re.finditer(r"\bTargetRule\.Make\(\s*TargetKind\.(\w+)", code):
            if match[1] not in {"None", "Area", "Player"}:
                hit("卡目标规则", match.start(), match[1])
        for offset, block in blocks(code, "EffectAction"):
            verb = re.search(r"Verb\s*=\s*ActionVerb\.(\w+)", block)
            if not verb:
                continue
            verb = verb[1]
            if verb in {"Search", "EachPlayerPick", "EachPlayerFreePlaceFromHand", "Discard", "DiscardAny", "Seal",
                        "UnsealToArea", "PlaceHandCardToArea", "RevealSealedAndQueueFreePlay", "SecretDuel", "Sacrifice",
                        "SacrificeChoice", "BribeOrSacrifice", "RandomHandDisposition", "RandomDestroyLowestCost"}:
                hit("选卡原语候选", offset, verb + ": " + " ".join(block.split())[:400])
            args_match = re.search(r'\bArgs\s*=\s*new\s+Array<string>\s*\{([^}]*)\}', block)
            arg_values = re.findall(r'"((?:\\.|[^"\\])*)"', args_match[1]) if args_match else []
            if verb == "Search" and len(arg_values) > 1 and arg_values[1] == "结附" and (len(arg_values) < 3 or arg_values[2] != "地区"):
                hit("检索后选宿主", offset, " ".join(block.split())[:400])
            if verb in {"PayOptional", "PrepareUpkeep", "PayOrSacrificeSelf", "SacrificeSelfOptional", "SecretDuel", "CopyCounter"}:
                hit("动作挂起候选", offset, verb)
            if verb in {"ScheduleTurnEndLatent", "TrackFriendlyDeathsUntilTurnEnd"}:
                hit("延时指定卡原语", offset, verb)
            if re.search(r'"(?:触发卡|结附宿主|封印宿主)"', block):
                hit("上下文及宿主指代", offset, verb + ": " + " ".join(block.split())[:400])
        feature_patterns = {
            "结算前询问": r'\b(?:AskBranch|ChooseCardName)\s*=\s*true|\bValueExpr\s*=\s*"玩家选择"',
            "延时指定卡原语": r'\bRevealSelfAtNextPrepare\s*=\s*true',
            "通用承诺声明": r'\bnew\s+PendingEffectSpec\b',
            "选牌后选去向": r'\bChooseSearchDestination\s*=\s*true',
            "来源锁声明": r'\bRequireSourceVersionUnchanged\s*=\s*true',
        }
        for family, pattern in feature_patterns.items():
            for match in re.finditer(pattern, code):
                hit(family, match.start(), match[0])
        # 原始卡文保留作语义复核输入；“直到回合结束”的即时授予不当成延时执行。
        delay = bool(re.search(r"在下(?:一|个)|下一个|下回合|在(?:本)?回合结束时|回合结束时.{0,35}(?:将其|令其|移回|放置|返回|潜伏|消灭)", text))
        chosen_text = bool(re.search(r"目标|选择.{0,15}(?:牌|角色|附属|资产|暗藏者)|寻找|检索|展示.{0,12}牌|弃.{0,8}(?:张|牌)", text))
        rows.append({"卡号": uid.split("_")[0], "卡名": name, "类型": kind,
                     "包": data.parent.name, "UID": uid,
                     "存在声明源码": bool(code), "源码有EffectData": bool(re.search(r"new\s+EffectData\b", code)),
                     "有资源卡文": bool(text), "卡文选卡候选": chosen_text, "卡文延时候选": delay,
                     "命中族": ";".join(sorted(reasons)),
                     "数据": data.relative_to(ROOT).as_posix(),
                     "源码": source.relative_to(ROOT).as_posix() if code else "", "卡文": text})
    reviewed = {
        "JC051": "已修复：选牌即锁版本，宿主选择后复检再取牌；3条复现负例转绿，见重点卡修复记录",
        "DQ029": "已修复：接受手牌选择即锁版本，落点窗口不再覆盖；2条复现负例转绿，见重点卡修复记录",
        "JC024": "已修复前段自指BUG：发动到潜伏结算启用来源版本锁；后段潜伏后版本锁保留，见重点卡修复记录",
        "XQ009": "新增真实打出→现身后登记→兑现正负例通过，无需改延时逻辑，见重点卡修复记录",
        "WM087": "新增真实打出→死亡→离墓回墓负例及独立回收正例通过，无需改延时逻辑，见重点卡修复记录",
        "BH026": "未来制作：资源有指定角色回合结束潜伏，未找到对应效果脚本",
        "JC119": "免费打出路径已有回手后版本闸及队列锁；待完整链路复验",
        "JZ032": "检索结附地区，无额外宿主选卡窗；普通选卡契约待复验，勿归JC051缺口",
    }
    for row in rows:
        row["初判"] = reviewed.get(row["卡号"], "声明候选：按命中族待复验，未确认有错" if row["命中族"] else
                                     "资源语义候选：未找到对应声明源码，未来制作核查" if row["卡文选卡候选"] and not row["存在声明源码"] else
                                     "本扫描未命中：不表示已证明豁免或合规")
    for filename, values in [("cards.csv", rows), ("candidates.csv", [r for r in rows if r["命中族"]]), ("evidence.csv", evidence)]:
        with (args.out / filename).open("w", encoding="utf-8-sig", newline="") as out:
            writer = csv.DictWriter(out, fieldnames=list(values[0]))
            writer.writeheader()
            writer.writerows(values)
    families = {f: sorted({r["卡号"] for r in evidence if r["族"] == f}) for f in sorted({r["族"] for r in evidence})}
    summary = {"scope": "static candidates, not compliance verdicts", "cards": len(rows),
               "by_type": dict(Counter(r["类型"] for r in rows)),
               "source_files": sum(r["存在声明源码"] for r in rows),
               "explicit_effect_data": sum(r["源码有EffectData"] for r in rows),
               "declaration_candidate_cards": sum(bool(r["命中族"]) for r in rows),
               "family_counts": {f: len(ids) for f, ids in families.items()}, "families": families,
               "text_delay_candidates": [r["卡号"] for r in rows if r["卡文延时候选"]],
               "text_selection_without_source": [r["卡号"] for r in rows if r["卡文选卡候选"] and not r["存在声明源码"]]}
    # 数据 UID 必须唯一；不静默合并不同卡。
    if len({r["UID"] for r in rows}) != len(rows):
        raise ValueError("duplicate card UID")
    (args.out / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    listing = ["# 声明候选按族卡号清单（自动生成）", "",
               "由 `python 工具/scan-card-version-locks.py` 生成；各族重叠，不能累加。候选不等于有错，人工结论见上级《单卡版本锁卡片范围》。", ""]
    for family, ids in families.items():
        listing += [f"## {family}（{len(ids)} 张）", "", "、".join(ids), ""]
    (args.out / "families.md").write_text("\n".join(listing), encoding="utf-8")
    print(json.dumps({k: v for k, v in summary.items() if k not in {"families", "text_delay_candidates", "text_selection_without_source"}}, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
