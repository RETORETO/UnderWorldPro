"""核验完整公平配对，按对手统计地区实际得分、资产消耗和临时费用。"""

import argparse
import re
from collections import Counter, defaultdict
from pathlib import Path

import bot_batch as b
from BOT强度报告 import check_pair


def metrics(match, seat, log):
    result = match["Result"]
    counts = Counter(Games=1, Wins=int(result["Winner"] == seat), Turns=result["Turn"],
                     Score=result[f"Score{seat}"], RivalScore=result[f"Score{3-seat}"])
    for owner, value in re.findall(r"\[AreaManager\] 地区 \S+ 赢取结算完成，P([12]) 获得 (-?\d+) 分", log):
        prefix = "Own" if int(owner) == seat else "Rival"
        counts[prefix + "Points"] += int(value)
        counts[prefix + "Districts"] += 1
        if int(value) >= 4:
            counts[prefix + "High"] += 1
    for key, pattern in (("Generated", rf"玩家{seat} 获得 (\d+) 点临时费用"),
                         ("Spent", rf"玩家{seat} 支付：先花临时费用 (\d+) 点"),
                         ("Expired", rf"玩家{seat} 步骤结束 → 清除临时费用 (\d+) 点")):
        counts[key] = sum(map(int, re.findall(pattern, log)))
    selected = {(i, d["SelectedKey"]): d for i, d in enumerate(match["ActionDecisions"]) if d["Seat"] == seat}
    for t in match["ScoreTraces"]:
        d = selected.pop((t["DecisionIndex"], t["Key"]), None)
        if not d:
            continue
        kind = d["SelectedKind"]
        if kind not in ("EstablishAsset", "PlayCard", "DeployCovert"):
            continue
        card = (t.get("TemplateUid") or "unknown").split("_")[0]
        counts[f"{kind}.{card}"] += 1
        if kind == "EstablishAsset":
            if d["Turn"] <= 3:
                counts["OpeningAssets"] += 1
            if d["Turn"] >= 5:
                counts[f"LateAsset.{card}"] += 1
    return counts


def review(folder, purpose):
    mf = b.manifest_data(folder / "manifest.json")
    b.require(purpose in b.STRENGTH and mf["Plan"]["Purpose"] == purpose and not mf["Remaining"],
              "只接收指定用途的完整训练或评测批次")
    rows = {r["Id"]: r for r in mf["Rows"]}
    groups = defaultdict(dict)
    for j in mf["Jobs"]:
        pair = groups[j["Pair"]]
        b.require(j["Variant"] not in pair, "重复配对成员")
        pair[j["Variant"]] = j
    totals = defaultdict(lambda: defaultdict(Counter))
    pairs = []
    for group in groups.values():
        jobs = [group["baseline"], group["candidate"]]
        matches = [b.verify_receipt(folder, j, mf, rows[j["Id"]]) for j in jobs]
        pair = check_pair(matches, jobs[0])
        item = {key: pair[key] for key in ("Opponent", "Seed", "Seat", "FirstPlayer", "Baseline", "Candidate")}
        for j, match in zip(jobs, matches):
            log = (folder / "runner" / (j["Id"] + ".log")).read_text(encoding="utf-8-sig")
            counts = metrics(match, j["SubjectSeat"], log)
            variant = j["Variant"]
            totals[pair["Opponent"]][variant].update(counts)
            item[variant + "Metrics"] = dict(Id=j["Id"], **counts)
        pairs.append(item)
    return dict(Purpose=purpose, InputSha256=mf["InputSha256"], Totals=totals, Pairs=pairs)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--purpose", choices=b.STRENGTH, default="training")
    args = parser.parse_args()
    report = review(args.folder, args.purpose)
    b.save(args.folder / "地区与资产复盘.json", report)
    print(f"核验通过 {len(report['Pairs'])} 对")
