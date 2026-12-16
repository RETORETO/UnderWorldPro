"""复查完整开发回归中，第五回合交接无黑眼且手牌不超过两张的基线败局。
python -B 工具/BOT断档复盘.py logs/player-training/bell50-v8/tempo/策略消融.json -o logs/player-training/bell50-v9/drought
"""
import argparse
import re
from collections import Counter, defaultdict
from pathlib import Path

import bot_batch as b
import BOT策略消融 as ab
from bot_decision_audit import labels

FACE = {"PlayCard", "RevealCovert"}
KINDS = {"PlayCard": "打", "RevealCovert": "现", "EstablishAsset": "资", "DeployCovert": "藏",
         "ActivateAreaAbility": "地区", "ActivateAbility": "启", "Pass": "让"}
NO_CARD = "未见黑眼"
HIGH_ONLY = "只见高费眼"
NO_WINDOW = "有较低费眼，未见正面候选"
MISSED = "有正面候选，当回合未用眼"
PLAYED = "正面用眼后未留住"


def eye(code):
    return "Eye" in labels(code)


def codes(match, seat):
    """实例到牌号只从本席评分或己方场面建立，冲突时不猜。"""
    names = defaultdict(set)
    for r in match["ScoreTraces"]:
        if r["Seat"] == seat and r["TemplateUid"] and r["SourceUid"]:
            names[r["SourceUid"]].add(r["TemplateUid"].split("_")[0])
    for sample in match["PhaseSamples"]:
        if sample["Turn"] > 5:
            continue
        for player in sample["Players"]:
            if player["Player"] == seat:
                for c in player.get("Field") or []:
                    if c.get("Code"):
                        names[c["Uid"]].add(c["Code"])
    return {uid: next(iter(values)) for uid, values in names.items() if len(values) == 1}


def card_name(code):
    name = re.search(r'^CardName = "([^"]+)"', ab.printed_card(code) or "", re.M)
    return name[1] if name else code


def turns(match, seat):
    mapping = codes(match, seat)
    samples = defaultdict(list)
    for j, sample in enumerate(match["PhaseSamples"]):
        if sample["Turn"] not in range(1, 6):
            continue
        player = next((x for x in sample["Players"] if x["Player"] == seat), None)
        if player and player.get("Hand") is not None:
            samples[sample["Turn"]].append((j, sample, player))
    opportunities = defaultdict(list)
    for o in match["Opportunities"]:
        if o["Seat"] == seat and o["Kind"] in FACE and o.get("Args"):
            opportunities[o["DecisionIndex"]].append(o)
    timeline = []
    for t in range(1, 6):
        start = next(((j, p) for j, snap, p in samples[t] if snap["ObservedAt"] == "PhaseEntry" and
                      snap["Phase"] == "ActionFirst"), None)
        end = next(((j, p) for j, snap, p in reversed(samples[t]) if snap["Phase"] == "EndPassTurn" and
                    p.get("Field") is not None), None)
        b.require(start and end, f"T{t} 缺手牌或交接快照")
        board = [c["Code"] for c in end[1]["Field"] if not c["Hidden"] and eye(c.get("Code"))]
        seen = sorted({c for _, snap, p in samples[t] for c in p["Hand"] if eye(c)})
        events, offers, unknown = [], {}, []
        for i, decision in enumerate(match["ActionDecisions"]):
            if decision["Seat"] != seat or decision["Turn"] != t:
                continue
            kind = decision["SelectedKind"]
            args = decision.get("SelectedArguments") or []
            uid = args[0] if args else None
            event = dict(Index=i, Kind=kind, Phase=decision["Phase"], Uid=uid, Code=mapping.get(uid), Args=args)
            if kind != "Pass":
                events.append(event)
                if kind in FACE | {"EstablishAsset", "DeployCovert"} and not mapping.get(uid):
                    unknown.append(i)
            for o in opportunities[i]:
                source = o["Args"][0]
                if source not in mapping:
                    unknown.append(i)
                    continue
                if not eye(mapping[source]):
                    continue
                record = offers.setdefault((source, o["Kind"]), dict(Uid=source, Code=mapping[source],
                                           Kind=o["Kind"], Windows={}))
                window = record["Windows"].setdefault(i, dict(Chosen=event, Keys=[], Areas=[]))
                window["Keys"].append(o["Key"])
                if o["Kind"] == "PlayCard" and len(o["Args"]) == 2 and o["Args"][1]:
                    if o["Args"][1] not in window["Areas"]:
                        window["Areas"].append(o["Args"][1])
        used = {ev["Uid"] for ev in events if ev["Kind"] in FACE and eye(ev["Code"])}
        for offer in offers.values():
            offer["Used"] = offer["Uid"] in used
        prep = next((p for _, snap, p in samples[t] if snap["ObservedAt"] == "PhaseEntry" and
                     snap["Phase"] == "StartPrepare"), {})
        timeline.append(dict(Turn=t, StartSample=start[0], StartHand=start[1]["Hand"], Mana=start[1]["Mana"],
                             PrepareHand=prep.get("Hand"), PrepareMana=prep.get("Mana"),
                             Assets=start[1]["Assets"], EndSample=end[0], EndHand=end[1]["Hand"], EndEyes=board,
                             Seen=seen, Events=events, Offers=list(offers.values()), Unknown=sorted(set(unknown))))
    return timeline


def first_eye_window(match, seat):
    """按本席手牌快照首次见到印刷费用不超过五的黑眼分组。"""
    turns, first = set(), 6
    for sample in match["PhaseSamples"]:
        t = sample["Turn"]
        if not 1 <= t <= 5:
            continue
        side = next((s for s in sample["Players"] if s["Player"] == seat), None)
        if not side or side.get("Hand") is None:
            continue
        turns.add(t)
        if any(eye(c) and ab.eye_price(c) and ab.eye_price(c)[0] <= 5 for c in side["Hand"]):
            first = min(first, t)
    if len(turns) != 5:
        return "缺快照"
    return "前两回合" if first <= 2 else "三至五回合" if first <= 5 else "未见"


def classify(timeline):
    if any(t["Unknown"] for t in timeline):
        return "实例证据不足"
    if any(t["Offers"] and not any(o["Used"] for o in t["Offers"]) for t in timeline):
        return MISSED
    if any(e["Kind"] in FACE and eye(e["Code"]) for t in timeline for e in t["Events"]):
        return PLAYED
    seen = {c for t in timeline for c in t["Seen"]}
    if not seen:
        return NO_CARD
    return HIGH_ONLY if all(ab.eye_price(c) and ab.eye_price(c)[0] > 5 for c in seen) else NO_WINDOW


def departures(lines, timeline, seat):
    """只核对已正面登场的本席牌。用同地区赢区结算或同一实例离场证据归类。"""
    actors = {e["Uid"]: e["Code"] for t in timeline for e in t["Events"] if e["Kind"] in FACE and eye(e["Code"])}
    names = {card_name(code): code for code in actors.values()}
    turn, rows = 0, []
    for i, line in enumerate(lines):
        if "[TurnManager] 阶段推进: StartReset -> StartPrepare" in line:
            turn += 1
        if turn > 5:
            break
        if "事件 OnCardLeft 上下文:" not in line or turn == 0:
            continue
        event = re.search(r"ctx=([^,]+), src=[^,]+, area=([^,]+), byP(\d+),", line)
        if not event or int(event[3]) != seat or event[1] not in names:
            continue
        name, area = event[1], event[2]
        code = names[name]
        result = dict(Turn=turn, Area=area, Code=code, Line=i+1, Cause="离场原因待核", Evidence=[])
        left = range(i-1, max(-1, i-22), -1)
        after = range(i+1, min(i+82, len(lines)))
        claim = next((j for j in left if f"地区卡实例 {area} 已进入玩家P" in lines[j]), None)
        if claim is not None:
            for j in after:
                won = re.search(r"地区 " + re.escape(area) + r" 赢取结算完成，P(\d+) 获得 (\d+) 分", lines[j])
                if won:
                    result.update(Cause="己方赢区" if int(won[1]) == seat else "对方赢区",
                                  Points=int(won[2]), Evidence=[claim+1, j+1])
                    break
        for uid, identity in actors.items():
            if identity != code:
                continue
            death = next((j for j in left if f": {name} (UID: {uid})，死亡地={area}" in lines[j]
                          and "卡牌死亡(" in lines[j]), None)
            library = next((j for j in after if j < i+15 and
                            f"{name}（{uid}）→ 玩家{seat} 牌库底" in lines[j]), None)
            if library:
                result.update(Cause="回到牌库", Uid=uid, Evidence=[library+1])
                break
            if death is None:
                continue
            cause = "消灭" if "死亡(Destroy)" in lines[death] else "死亡"
            result.update(Cause=cause, Uid=uid, Evidence=[death+1])
            for action in timeline[turn-1]["Events"]:
                if action["Kind"] != "PlayCard" or action["Code"] != "JC089" or uid not in action["Args"][1:]:
                    continue
                lowered = next((j for j in left if f"{name} **防御力下降**" in lines[j] and "上限0" in lines[j]), None)
                if lowered is not None:
                    result.update(Cause="己方毒血后防御归零", DecisionIndex=action["Index"],
                                  Evidence=[lowered+1, death+1])
            break
        if "Points" in result:
            # 只比较同实例实际打出时同一决策的地区候选。移动过、歧义或已换区的不猜。
            choices = []
            for t in timeline[:turn]:
                for offer in t["Offers"]:
                    if offer["Code"] != code or offer["Kind"] != "PlayCard":
                        continue
                    for index, window in offer["Windows"].items():
                        action = window["Chosen"]
                        if action["Kind"] == "PlayCard" and action["Args"] == [offer["Uid"], area]:
                            other = sorted(set(window["Areas"]) - {area})
                            choices.append(dict(Index=index, Turn=t["Turn"], Other=other))
            if len(choices) == 1:
                result["Placement"] = choices[0]
        rows.append(result)
    return rows


def review(timeline):
    notes = []
    for t in timeline:
        n = t["Turn"]
        for o in t["Offers"]:
            if o["Used"]:
                continue
            i = max(o["Windows"])
            chosen = o["Windows"][i]["Chosen"]
            later = next((e for e in t["Events"] if e["Index"] >= i and e["Uid"] == o["Uid"] and
                          e["Kind"] in ("EstablishAsset", "DeployCovert")), None)
            after = ""
            if later:
                use = "建立资产" if later["Kind"] == "EstablishAsset" else "暗藏"
                after = f"，同一张牌在 #{later['Index']} 被用于{use}"
            notes.append(f"T{n} #{i} 可用{card_name(o['Code'])}，选择{action_text(chosen)}{after}。")
        used = [e for e in t["Events"] if e["Kind"] in FACE and eye(e["Code"])]
        if n < 3 or t["Offers"] or used:
            continue
        for code in sorted(set(t["StartHand"])):
            if not eye(code) or not ab.eye_price(code):
                continue
            price = ab.eye_price(code)[0]
            if price > n:
                continue
            prior = [e for e in t["Events"] if e["Kind"] == "RevealCovert" and e["Phase"] < 3]
            if prior and t["Mana"] < price:
                known = code in (t["PrepareHand"] or [])
                info = "准备阶段入口已见该牌，可复查延后现身。" if known else "准备阶段入口未见该牌，不能假定预知抽牌。"
                notes.append(f"T{n} #{prior[0]['Index']} 行动前现身{card_name(prior[0]['Code'])}，"
                             f"行动起点余 {t['Mana']} 费，{card_name(code)}原价 {price} 费。{info}")
            elif t["Mana"] < price <= t["Mana"]+1:
                assets = [e for e in t["Events"] if e["Kind"] == "EstablishAsset"]
                if assets and any(e["Index"] < assets[0]["Index"] and e["Kind"] == "PlayCard"
                                  for e in t["Events"]):
                    notes.append(f"T{n} {card_name(code)}距原价差 1 费，出牌后才建资产。可复查先建是否补齐支付。")
            elif t["Mana"] >= price:
                previous = [e["Code"] for v in timeline if v["Turn"] < n for e in v["Events"]
                            if e["Kind"] == "EstablishAsset"]
                hint = ""
                if len(previous) == t["Assets"] and code == "JC045":
                    red = sum(bool(re.search(r"^Colors = Array\[int\]\(\[[^\]]*\b8\b", ab.printed_card(c) or "", re.M))
                              for c in previous)
                    hint = f"此前建资产的牌中印刷红色 {red} 张，祭司需红色忠诚 2。"
                notes.append(f"T{n} {card_name(code)}原价未超起点费用但无正面候选。{hint}需复查实际忠诚、时机和目标限制。")
    return notes


def collect(report):
    digest = b.card_data_sha()
    index = {(g["Group"], g["Versions"][ab.BASE]["Id"]): g for g in report["Games"]}
    b.require(len(index) == len(report["Games"]) > 0, "重复或空的对照表")
    groups, seen, cohort = [], set(), Counter()
    selected = []
    for ix, group in enumerate(report["Groups"], 1):
        source = group["Batches"][ab.BASE]
        path, manifest, rows = ab.read(Path(source["Manifest"]), digest)
        plan = manifest["Plan"]
        b.require(b.seat(plan["Subject"]).get("StrategyVersion") == ab.BASE and
                  plan["Seeds"] == group["Seeds"] and manifest["InputSha256"] == source["InputSha256"] and
                  not seen.intersection(plan["Seeds"]) and "Replay" not in manifest, "基线、种子或计划不符")
        seen.update(plan["Seeds"])
        identity = (ab.normalized(plan), manifest["Runtime"])
        identity[0].pop("Seeds")
        b.require(not groups or groups[0] == identity, "跨组配置或资源不一致")
        groups.append(identity)
        for job in manifest["Jobs"]:
            uid, seat = job["Id"], job["SubjectSeat"]
            game = index.pop((ix, uid))
            point = game["Versions"][ab.BASE]
            row = rows[uid]
            match = b.verify_receipt(path.parent, job, manifest, row)
            opponent = match["Experiment"]["Seats"][2-seat]["Id"]
            b.require(match["Seed"] == game["Seed"] and seat == game["Seat"] and
                      match["FirstPlayer"] == game["FirstPlayer"] and opponent == game["Opponent"] and
                      point["ReportSha256"] == row["ReportSha256"] and match.get("Opportunities") and
                      not any(row[k] for k in ("FirstDifference", "NoOps", "Pending", "Unacknowledged", "Rejections")),
                      f"对局输入或回执不符 {uid}")
            data = ab.diagnose(match, seat)
            b.require(data["Result"] == point["Result"] and data["MidgameSamples"] == point["MidgameSamples"],
                      f"基线终局或交接证据不符 {uid}")
            value = data["Result"]
            cohort[value] += 1
            end = next((s for s in data["MidgameSamples"] if s["Turn"] == 5), None)
            if not end:
                continue
            cohort[value+"有快照"] += 1
            if end["EyeAreas"] != 0 or end["Hand"] > 2:
                continue
            cohort[value+"断档"] += 1
            cohort[value+first_eye_window(match, seat)] += 1
            if value != "负":
                continue
            logpath = path.parent / "runner" / (uid + ".log")
            raw = logpath.read_bytes()
            b.require(b.match_paths(logpath) == [match["ReportPath"]], "日志与对局路径不符")
            trace = turns(match, seat)
            events = departures(raw.decode("utf-8-sig", errors="replace").splitlines(), trace, seat)
            selected.append(dict(Seed=game["Seed"], Seat=seat, FirstPlayer=game["FirstPlayer"],
                                 Opponent=opponent, EndHand=end["Hand"], Category=classify(trace), Timeline=trace,
                                 Departures=events, Checks=review(trace), Log=str(logpath),
                                 LogSha256=b.sha(raw), Report=str(path.parent / row["Report"]),
                                 ReportSha256=row["ReportSha256"]))
    b.require(not index and digest == b.card_data_sha(), "分组不全或卡牌资源变化")
    return dict(Cohort=dict(cohort), Category=dict(Counter(c["Category"] for c in selected)),
                Departures=dict(Counter(e["Cause"] for c in selected for e in c["Departures"])),
                Cases=sorted(selected, key=lambda g: (g["Seed"], g["Seat"])))


def action_text(e):
    return f"{KINDS.get(e['Kind'], e['Kind'])}{e['Code'] or ''}"


def markdown(report):
    cases = report["Cases"]
    n = report["Cohort"]
    lines = [f"# 玩家 BOT 断档复盘 · {len(cases)} 局", "",
             f"基线 {ab.BASE}，{n.get('负', 0)} 场败局中 {n.get('负有快照', 0)} 场有第五回合交接快照。"
             f"{len(cases)} 场交接时正面黑眼地区为零且手牌不超过两张。"
             f"同期 {n.get('胜有快照', 0)} 场有快照的胜局中有 {n.get('胜断档', 0)} 场也符合。"
             "按结局筛出的复盘样本只能定位问题。单次发牌和一条已走路径不足以判定运气或替代走法的胜率。",
             "", "| 前五回合情况 | 局数 | 种子 |", "|---|---:|---|"]
    for label, count in report["Category"].items():
        seeds = "、".join(str(c["Seed"]) for c in cases if c["Category"] == label)
        lines.append(f"| {label} | {count} | {seeds} |")
    lines += ["", "| 第五回合断档 | 局数 | 前两回合已见 | 第三至五回合才见 | 前五回合未见 | 缺快照 |",
              "|---|---:|---:|---:|---:|---:|"]
    for result in ("胜", "负"):
        values = [n.get(result+k, 0) for k in ("断档", "前两回合", "三至五回合", "未见", "缺快照")]
        lines.append(f"| {result} | " + " | ".join(map(str, values)) + " |")
    lines += ["", "首次见牌只按本席手牌快照中印刷费用不超过五的黑眼统计。这套牌对应灾难使者、钟摆祭司、蚀刻头骨。"
              "出现时间同时受调度、额外抓牌和对局操作影响，不能当作纯随机发牌的概率。"]
    lines += ["", "有候选却整回合未用眼优先单列。其他正面用过眼的局归入未留住。"
              "只见高费眼指快照中只见印刷费用超过 5 的黑眼且没有正面候选。已见范围包括调度后第一回合至第五回合的己方手牌快照。"
              "本报告不查看对手手牌、暗藏身份或未来抽牌。", "",
              "| 已观测离场 | 次数 | 涉及种子 |", "|---|---:|---|"]
    for label, count in report["Departures"].items():
        seeds = "、".join(str(c["Seed"]) for c in cases if any(e["Cause"] == label for e in c["Departures"]))
        lines.append(f"| {label} | {count} | {seeds} |")
    glossary = {code for c in cases for t in c["Timeline"] for code in t["StartHand"]}
    lines += ["", "离场数按本席已正面使用的黑眼牌名、地区及日志核对，一局可能涉及多次。"
              "回归清单已记录回执摘要，纯文本日志以唯一回执路径匹配，另记本次读取的摘要。赢区离场通过同地区计分与离场日志匹配。赢区同时获得分数，是否应延后仍需评估。"
              "毒血记录要求本席对该实例使用 JC089，并出现同实例死亡和防御降至零的日志。"
              "其余支付或顺序建议仅是复查线索，未模拟反事实。", "",
              "## 逐局证据", "",
              "手牌对照表", "", "、".join(f"{code} {card_name(code)}" for code in sorted(glossary)), "",
              "每行取第一行动阶段入口的本席手牌、费用和资产。交接列是仍在场的正面印刷黑眼与剩余手牌数。"
              "准备阶段手牌单列，避免用后来才抓到的牌评价较早的决策。"
              "候选来自本席实际决策窗口的正面打出或现身机会，未保证后续支付和结算。"
              "同一张牌多个地区合并，完整动作键在 JSON。# 为从零起的全局决策索引，L 为从 1 起的日志行。"
              "资、藏、打、现、启分别为建资产、暗藏、正面打出、现身、发动能力。未列让过。", ""]
    for case in cases:
        seat = case["Seat"]
        side = "先手" if case["FirstPlayer"] == seat else "后手"
        lines += [f"### {case['Seed']} · 席 {seat} 开局{side} · {case['Opponent']} · {case['Category']}", "",
                  "| 回合 | 准备阶段手牌 | 费 / 资产 | 行动起点手牌 | 可正面用眼 | 实际顺序 | 交接眼 / 手牌数 |",
                  "|---:|---|---:|---|---|---|---|"]
        for t in case["Timeline"]:
            choices = "、".join(f"{o['Code']} #{','.join(map(str, o['Windows']))}" for o in t["Offers"]) or "—"
            events = " → ".join(f"#{e['Index']} {action_text(e)}" for e in t["Events"]) or "—"
            hand = " ".join(t["StartHand"]) or "空"
            field = " ".join(t["EndEyes"]) or "无"
            prep = "?" if t["PrepareHand"] is None else " ".join(t["PrepareHand"]) or "空"
            lines.append(f"| {t['Turn']} | {prep} | {t['Mana']} / {t['Assets']} | {hand} | {choices} | {events} | "
                         f"{field} / {len(t['EndHand'])} |")
        lines.append("")
        for e in case["Departures"]:
            loc = "、".join("L"+str(v) for v in sorted([e["Line"], *e["Evidence"]]))
            points = f"（{e['Points']} 分）" if "Points" in e else ""
            idx = f" #{e['DecisionIndex']}" if "DecisionIndex" in e else ""
            lines.append(f"- T{e['Turn']}{idx} {card_name(e['Code'])}于 {e['Area']} 离场，{e['Cause']}{points}。{loc}")
            place = e.get("Placement")
            if place and place["Other"]:
                lines.append(f"  - T{place['Turn']} #{place['Index']} 出牌时另有落点 {'、'.join(place['Other'])}。"
                             "可复查是否分散补牌来源，其他地区的存续与得分未知。")
        lines.extend("- "+x for x in case["Checks"])
        lines += [f"- [原始回执]({Path(case['Report']).as_posix()}) · [对战日志]({Path(case['Log']).as_posix()})", ""]
    return "\n".join(lines)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("report", type=Path)
    parser.add_argument("-o", "--out", required=True, type=Path)
    args = parser.parse_args()
    try:
        result = collect(b.load(args.report))
        b.save(args.out / "断档复盘.json", result)
        b.save(args.out / "断档复盘.md", markdown(result).encode("utf-8"))
        print(result["Cohort"], result["Category"], result["Departures"])
    except b.BAD_DATA as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    main()
