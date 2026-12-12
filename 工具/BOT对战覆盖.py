"""汇总 BOT 实际对战的 Coverage v1。只读取完整对局，不依赖 Godot 或第三方库。"""

import argparse
import csv
import json
from collections import Counter, defaultdict
from pathlib import Path


def reports(paths):
    seen = set()
    for source in paths:
        if not source.exists():
            raise FileNotFoundError(source)
        for path in sorted(source.glob("*.json")) if source.is_dir() else [source]:
            path = path.resolve()
            if path in seen:
                continue
            seen.add(path)
            data = json.loads(path.read_text(encoding="utf-8-sig"))
            if (not isinstance(data, dict) or data.get("Exploration") or data.get("EvaluationPolicy") == "exploration-only"
                    or not data.get("Coverage")
                    or (data.get("Outcome") != "terminal" and data.get("Status") != "finished")):
                if not source.is_dir():
                    raise ValueError(f"{path} 缺少完整对局的 Coverage")
                continue
            if data["Coverage"]["Version"] != 1:
                raise ValueError(f"{path} 的覆盖格式版本不受支持")
            yield data


def write_table(path, header, rows):
    with path.open("w", encoding="utf-8-sig", newline="") as f:
        writer = csv.writer(f)
        writer.writerow(header)
        writer.writerows(rows)


def aggregate(matches, out):
    dimensions = {
        "Cards": ("TemplateUid", "Seat"),
        "Actions": ("TemplateUid", "Seat", "SourceZone", "Kind", "EffectId"),
        "Choices": ("TemplateUid", "Seat", "EffectId", "Kind", "CostSlot"),
        "Effects": ("TemplateUid", "Seat", "EffectId", "EntryKind"),
        "Modes": ("TemplateUid", "Seat", "EffectId", "EntryKind", "Indices"),
        "Dispatches": ("TemplateUid", "Seat", "EffectId", "EntryKind", "ActionEffectId", "Verb"),
    }
    tables = {k: defaultdict(Counter) for k in dimensions}
    totals = defaultdict(Counter)
    names = {}
    by_area, by_slot = defaultdict(Counter), defaultdict(Counter)
    count = 0
    for match in matches:
        count += 1
        for card in match.get("CardPlays", match.get("Cards", [])):
            uid = card["TemplateUid"]
            names[uid] = card["CardName"]
            for seat in (1, 2):
                plays = card[f"Seat{seat}"]
                totals[uid]["Plays"] += plays
                if plays:
                    tables["Cards"][uid, seat]["Plays"] += plays
        for group in ("Cards", "Actions", "Choices", "Effects"):
            for row in match["Coverage"][group]:
                uid = row["TemplateUid"]
                key = tuple(row[k] for k in dimensions[group])
                values = {k: v for k, v in row.items() if type(v) is int and k != "Seat"}
                tables[group][key].update(values)
                # 总览只看正面打出窗口。暗藏、建资产和起动能力在 Actions 逐类列出。
                if group == "Cards" or group == "Effects" or (group == "Actions" and row["Kind"] == "PlayCard"):
                    totals[uid].update(values)
                if group == "Choices":
                    totals[uid]["Replies"] += row["Replies"]
                if group == "Effects":
                    for mode in row["Modes"]:
                        tables["Modes"][key + (mode["Indices"],)]["Enqueued"] += mode["Enqueued"]
                    for action in row["Actions"]:
                        amount = action["Dispatched"]
                        tables["Dispatches"][key + (action["EffectId"], action["Verb"])]["Dispatched"] += amount
                        totals[uid]["Dispatched"] += amount
        for area in match["CharacterPlaysByArea"]:
            for target in (by_area[area["AreaCardNumber"], area["AreaCardName"]], by_slot[area["Position"]]):
                target.update({k: area[k] for k in ("Seat1", "Seat2", "Total")})

    if not count:
        raise ValueError("没有可汇总的完整对局")
    out.mkdir(parents=True, exist_ok=True)
    columns = dict(DeckCopies="卡组张数", OpeningHand="起手", Draws="抽到", HandEntries="后续入手",
                   AssetEntries="进入资产", FieldEntries="进场", GraveyardEntries="入墓", SealedEntries="被封印",
                   Opportunities="初筛可打窗口", NoTarget="无目标", Unaffordable="费用不足", Blocked="受限",
                   NeedsValidation="待验证", CandidateWindows="出牌候选窗口", CandidateVariants="出牌候选方案",
                   UnofferedOpportunities="初筛可打未入选窗口", Selected="出牌提交", Accepted="出牌受理",
                   Rejected="出牌拒绝", Plays="实际打出", Replies="选择回包", Triggered="触发派发", Enqueued="入栈",
                   Suspended="挂起", Completed="结算完成", Skipped="跳过", Incomplete="未完成", Terminated="终止",
                   Cleared="清除", Pending="待收尾", Dispatched="动作派发")
    write_table(out / "卡牌总览.csv", ["牌号", "牌名", *columns.values(), "模板"],
                ([uid.split("_")[0], names[uid], *(totals[uid][k] for k in columns), uid] for uid in sorted(names)))
    for group, table in tables.items():
        keys = sorted({k for counter in table.values() for k in counter})
        write_table(out / f"{group}.csv", [*dimensions[group], *keys],
                    ([*key, *(counter[k] for k in keys)] for key, counter in sorted(table.items())))
    write_table(out / "地区.csv", ["地区编号", "地区名", "一席", "二席", "总计"],
                ([*key, c["Seat1"], c["Seat2"], c["Total"]] for key, c in sorted(by_area.items())))
    write_table(out / "槽位.csv", ["位置编号", "一席", "二席", "总计"],
                ([key, c["Seat1"], c["Seat2"], c["Total"]] for key, c in sorted(by_slot.items())))
    print(f"{count} 场，{len(names)} 种牌，实际打出 {sum(totals[k]['Plays'] for k in names)} 次，"
          f"零打出 {sum(totals[k]['Plays'] == 0 for k in names)} 种。输出到 {out}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("paths", nargs="+", type=Path, help="单局 JSON 或包含 JSON 的目录，目录只读第一层")
    parser.add_argument("-o", "--out", required=True, type=Path, help="输出 CSV 的目录")
    args = parser.parse_args()
    try:
        aggregate(reports(args.paths), args.out)
    except (OSError, KeyError, ValueError) as error:
        parser.error(str(error))
