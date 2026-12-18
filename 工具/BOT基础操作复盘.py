"""对同一受测席的公平训练配对做基础操作复盘，不用于晋级。"""
import argparse
from collections import Counter
from pathlib import Path

import bot_batch as b
from bot_decision_audit import labels


def metrics(match, seat):
    v = Counter(Win=int(match["Result"]["Winner"] == seat),
                Investigation=match["EvaluationMetrics"][seat - 1]["InvestigationWins"])
    states = {}
    for snap in match["PhaseSamples"]:
        if snap["Phase"] == "EndPassTurn" and snap["Turn"] in (2, 3, 4):
            states[snap["Turn"]] = next(p for p in snap["Players"] if p["Player"] == seat)
    for turn, player in states.items():
        eyes = {c["Area"] for c in player["Field"] if not c["Hidden"] and "Eye" in labels(c["Code"])}
        prefix = f"T{turn}"
        v[prefix + "Sample"] = 1
        v[prefix + "Eye"] = int(bool(eyes))
        v[prefix + "Areas"] = len(eyes)
        v[prefix + "Hand"] = len(player["Hand"])
        v[prefix + "Assets"] = player["Assets"]
        v[prefix + "Stall"] = int(not eyes and len(player["Hand"]) <= 2)
    b.require(match["ScoreTraces"], "缺少候选评分，不能统计出牌频率")
    chosen = {(i, d["SelectedKey"]) for i, d in enumerate(match["ActionDecisions"]) if d["Seat"] == seat}
    for t in match["ScoreTraces"]:
        if t["Seat"] != seat or (t["DecisionIndex"], t["Key"]) not in chosen:
            continue
        d = match["ActionDecisions"][t["DecisionIndex"]]
        code = (t.get("TemplateUid") or "").split("_")[0]
        if d["SelectedKind"] == "EstablishAsset" and d["Turn"] <= 3 and "Eye" in labels(code):
            v["EarlyEyeAsAsset"] += 1
        if d["SelectedKind"] == "PlayCard" and code == "JC049":
            v["Whisper"] += 1
            v["WhisperAfterInvestigation"] += int(d["Phase"] == 6)
            v["WhisperActionPhase"] += int(d["Phase"] in (3, 4))
            v["WhisperPower"] += int(d["Phase"] == 8)
            v["WhisperEnd"] += int(d["Phase"] in (9, 10, 11))
        if "JC096_1_SacrificeThenDraw" in d["SelectedKey"]:
            v["Hound"] += 1
    return v


def review(folder, purpose="training"):
    manifest = b.manifest_data(folder / "manifest.json")
    b.require(purpose in b.STRENGTH and manifest["Plan"]["Purpose"] == purpose and not manifest["Remaining"],
              "仅复盘指定用途的完整公平配对")
    b.require(manifest["Runtime"]["CardDataSha256"] == b.card_data_sha(), "本地印刷属性已变更")
    rows = {r["Id"]: r for r in manifest["Rows"]}
    pairs = {}
    totals = {"baseline": Counter(), "candidate": Counter()}
    for j in manifest["Jobs"]:
        m = b.verify_receipt(folder, j, manifest, rows[j["Id"]])
        s = j["SubjectSeat"]
        b.require(m["FairPlay"] and m["HardDeckReorders"] == [0, 0] and m["Outcome"] == "terminal"
                  and not m["Rejections"] and not m["AcknowledgedNoOps"], "异常样本")
        v = metrics(m, s)
        totals[j["Variant"]].update(v)
        pairs.setdefault(j["Pair"], {})[j["Variant"]] = (
            (m["Seed"], s, m["FirstPlayer"], m["DeckSha256"], m["Experiment"]["Seats"][2-s]["Id"]),
            v["Win"], m["DecisionsSha256"])
    flips = Counter()
    changed = []
    for key, pair in pairs.items():
        left, right = pair["baseline"], pair["candidate"]
        b.require(left[0] == right[0], "场次条件不同")
        flips[right[1] - left[1]] += 1
        if left[2] != right[2]:
            changed.append(key)
    return dict(Pairs=len(pairs), Gains=flips[1], Losses=flips[-1], Totals=totals, Changed=changed)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    args = parser.parse_args()
    result = review(args.folder)
    b.save(args.folder / "基础操作复盘.json", result)
    print(result["Pairs"], result["Gains"], result["Losses"], len(result["Changed"]))
