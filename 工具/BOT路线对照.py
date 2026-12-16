"""对照两个完整回归批次。只给旧批次时检查并汇总单批，不产生配对结论。"""
import argparse
import json
from collections import Counter
from pathlib import Path

import bot_batch as b
from bot_decision_audit import analyze, labels

CARDS = {"JC094": ("Voodoo", "六费汀巴巴迪"), "JC052": ("Skuld", "七费诗寇蒂"),
         "JZ040": ("Skull", "头骨")}


def normalized(data, seat=None):
    """仅忽略受测席策略版本，其他计划和实际输入逐字段一致。"""
    if seat is None:
        subject = dict(b.seat(data["Subject"]))
        subject.pop("StrategyVersion", None)
        return dict(data, Subject=subject)
    seats = list(data["Seats"])
    subject = dict(seats[seat - 1])
    subject.pop("StrategyVersion", None)
    seats[seat - 1] = subject
    return dict(data, Seats=seats)


def check_plans(old, new):
    b.require(normalized(old["Plan"]) == normalized(new["Plan"]), "回归计划不匹配")
    versions = tuple(b.seat(m["Plan"]["Subject"]).get("StrategyVersion", "baseline") for m in (old, new))
    b.require(versions in (("baseline", "baseline"), ("baseline", "curve-v1")),
              "只允许基线跨程序集对照或 baseline 到 curve-v1")
    left, right = dict(old["Runtime"]), dict(new["Runtime"])
    same = left.pop("AssemblySha256") == right.pop("AssemblySha256")
    b.require(left == right, "牌表或卡牌资源不一致")
    b.require(not same or versions[0] != versions[1], "相同程序集且策略未改变")


def inspect_match(m, seat):
    winner = m["Result"]["Winner"]
    b.require(m.get("FairPlay") is True and m.get("HardDeckReorders") == [0, 0]
              and m["Outcome"] == "terminal" and type(winner) is int and winner in (0, 1, 2)
              and not m.get("LastRejection") and not any(c["Rejected"] for c in m["Coverage"]["Choices"]),
              "非公平终局或存在拒绝")
    b.require(all(m.get(k) for k in ("PhaseSamples", "ActionDecisions", "Opportunities", "ScoreTraces")),
              "缺少诊断轨迹")
    audit = analyze(m, seat)
    metrics = audit["Metrics"]
    deck = json.loads(m["Experiment"]["Seats"][seat-1]["DeckJson"])
    codes = {Path(item["templatePath"]).stem.split("_")[0] for item in deck["cards"]}
    metrics["InvestigationWins"] = m["EvaluationMetrics"][seat-1]["InvestigationWins"]
    metrics["Turns"] = m["Result"]["Turn"]
    for code, t in (("JC094", 6), ("JC052", 7)):
        if code not in codes:
            continue
        tag = CARDS[code][0]
        metrics[tag + "OnTime"] = int(metrics.get(tag + "FirstPlayedTurn", t + 1) <= t)
        row = next((p for x in m["PhaseSamples"] if x["Turn"] == t and x["Phase"] == "ActionFirst"
                    and x.get("ObservedAt") == "PhaseEntry" for p in x["Players"] if p["Player"] == seat), None)
        if row and row.get("Hand") is not None:
            metrics[tag + "InHand"] = int(code in row["Hand"])
            metrics[tag + "StartMana"] = row["Mana"]
            metrics[tag + "StartAssets"] = row["Assets"]
    actions = [a for a in m["Coverage"]["Actions"] if a["Seat"] == seat]
    active = Counter()
    for action in actions:
        if action["Kind"] == "ActivateAbility" and action["Accepted"]:
            active[action["EffectId"]] += action["Accepted"]
    metrics["Active"] = sum(active.values())
    for code in codes.intersection(CARDS):
        tag = CARDS[code][0]
        metrics[tag + "Asset"] = sum(a["Accepted"] for a in actions if a["Kind"] == "EstablishAsset"
                                     and a["TemplateUid"].split("_")[0] == code)
    return dict(Result="平" if not winner else "胜" if winner == seat else "负", Active=dict(active),
                Metrics=metrics, Events=audit["Events"], Assets=audit["Assets"])


def read(path, digest):
    if path.is_dir():
        path /= "manifest.json"
    m = b.manifest_data(path)
    b.require(m["Plan"]["Purpose"] == "regression" and all(j["Input"]["Full"] is True for j in m["Jobs"]),
              "仅支持正式完整回归")
    b.require(m["Runtime"]["CardDataSha256"] == digest, "当前卡牌印刷数据与回执不符")
    b.require(m["Remaining"] == 0 and len(m["Rows"]) == len(m["Jobs"]), "回归批次尚未完成")
    return path, m, {r["Id"]: r for r in m["Rows"]}


def collect(paths):
    labels.cache_clear()
    digest = b.card_data_sha()
    batches = [read(p, digest) for p in paths]
    if len(batches) == 2:
        check_plans(batches[0][1], batches[1][1])
    items = []
    changes = Counter()
    for jobs in zip(*(m["Jobs"] for _, m, _ in batches), strict=True):
        seat = jobs[0]["SubjectSeat"]
        pair, reference = {}, None
        for name, job, (file, manifest, rows) in zip(("Old", "New"), jobs, batches):
            uid = job["Id"]
            row = rows[uid]
            b.require(not row.get("FirstDifference") and seat == job["SubjectSeat"], "异常重放或席位不同")
            match = b.verify_receipt(file.parent, job, manifest, row)
            b.require(len(b.match_paths(file.parent / "runner" / (uid + ".log"))) == 1, "对战日志不唯一")
            key = (normalized(match["Experiment"], seat), match["Transport"], match["DeckSha256"])
            if reference is None:
                reference = key
                pair.update(Seed=match["Seed"], Seat=seat, FirstPlayer=match["FirstPlayer"],
                            Opponent=match["Experiment"]["Seats"][2-seat]["Id"])
            b.require(reference == key, f"实际输入或传输不一致 {uid}")
            pair[name] = dict(Id=uid, ReportSha256=row["ReportSha256"], **inspect_match(match, seat))
        if "New" in pair:
            changes[pair["Old"]["Result"] + "→" + pair["New"]["Result"]] += 1
        items.append(pair)
    b.require(digest == b.card_data_sha(), "诊断期间资源变化")
    return dict(Batches=[dict(Path=str(file), Assembly=m["Runtime"]["AssemblySha256"],
                              InputSha256=m["InputSha256"], CardDataSha256=digest,
                              Strategy=b.seat(m["Plan"]["Subject"]).get("StrategyVersion", "baseline"))
                         for file, m, _ in batches], Changes=dict(changes), Games=items)


def summary(report):
    names = ["Old", "New"][:len(report["Batches"])]
    rows = [[g[name] for g in report["Games"]] for name in names]
    lines = ["# 玩家 BOT 出牌路线对照", "", f"每版 {len(rows[0])} 局。仅用于开发诊断，不能作为独立盲测或发布依据。",
             "", "| 指标 | 旧版 |" + (" 新版 |" if len(rows) == 2 else ""),
             "|---|---:|" + ("---:|" if len(rows) == 2 else "")]

    def line(title, fn):
        lines.append("| " + title + " | " + " | ".join(str(fn(side)) for side in rows) + " |")

    def total(title, key):
        line(title, lambda side: sum(g["Metrics"].get(key, 0) for g in side))

    def turns(side, key):
        hist = Counter(g["Metrics"][key] for g in side if key in g["Metrics"])
        return "、".join(f"T{t}×{n}" for t, n in sorted(hist.items())) or "无"

    line("胜 / 平 / 负", lambda side: " / ".join(str(sum(g["Result"] == x for g in side)) for x in "胜平负"))
    total("赢得调查（次）", "InvestigationWins")
    total("对局回合合计", "Turns")
    for tag, label in (("Eye", "普通眼（含头骨）"), ("WhiteEye", "白眼"), ("Skull", "头骨")):
        if tag == "Skull" and "SkullAsset" not in rows[0][0]["Metrics"]:
            continue
        line("T2 " + label + " 机会 / 选用 / 留场（局）",
             lambda side: " / ".join(f"{sum(vals)}/{len(vals)}" if vals else "无采样"
                                    for suffix in ("Offered", "Selected", "Retained")
                                    for key in ["T2" + tag + suffix]
                                    for vals in [[g["Metrics"][key] for g in side if key in g["Metrics"]]]))
    for tag, title in CARDS.values():
        if tag + "Asset" not in rows[0][0]["Metrics"]:
            continue
        line(title + " 首次机会（局）", lambda side: turns(side, tag + "FirstOfferedTurn"))
        line(title + " 首次打出或现身（局）", lambda side: turns(side, tag + "FirstPlayedTurn"))
        if tag in ("Skuld", "Voodoo"):
            total(title + " 在对应回合或更早登场（局）", tag + "OnTime")
            total(title + " 对应回合行动前在手（局）", tag + "InHand")
        total(title + " 建资产（次）", tag + "Asset")
    for key, title in (("Active", "主动能力受理（次）"), ("SkullActivated", "头骨发动（次）"),
                       ("SameAreaObserved", "汀巴巴迪与行尸同区（局）"), ("ComboOffered", "机会日志明确记录行尸材料（局）"),
                       ("VoodooActivated", "汀巴巴迪发动（次）"), ("ComboActivated", "明确献祭行尸（次）"),
                       ("RepeatActivations", "同回合同一汀巴巴迪追加发动（次）")):
        if key == "Active" or ("SkullAsset" if key == "SkullActivated" else "VoodooAsset") in rows[0][0]["Metrics"]:
            total(title, key)
    if len(rows) == 2:
        lines += ["", "配对结果变化　" + "，".join(f"{k} {v} 局" for k, v in sorted(report["Changes"].items()))]
    lines += ["", "T2 分母为有相应记录的局数。普通眼与先手白眼按印刷值分别统计，回合末留场只看正面角色或附属。",
              "出场按回合号统计，不推断实际付费。行动前在手只看先手行动步骤入口，未包含后来摸到的牌，也不代表能付清忠诚。",
              "机会来自行动机会表，打出和发动来自实际选择，不代表效果结算。固定支付可能不展开成机会材料，献祭次数只认选择里的明确支付。"]
    return "\n".join(lines) + "\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("old", type=Path)
    parser.add_argument("new", type=Path, nargs="?")
    parser.add_argument("-o", "--out", type=Path, required=True)
    args = parser.parse_args()
    try:
        report = collect([args.old, args.new] if args.new else [args.old])
        text = summary(report)
        b.save(args.out / "路线对照.json", report)
        b.save(args.out / "路线对照.md", text.encode())
        print(text)
    except b.BAD_DATA as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    main()
