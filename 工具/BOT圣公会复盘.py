"""复核圣公会完整训练配对。区分天使费用、计分来源和角色打出次数。"""
import argparse
from functools import lru_cache
import re
from collections import Counter
from pathlib import Path

import bot_batch as b
from BOT基础操作复盘 import review


@lru_cache(None)
def printed_character(code):
    if not code or not re.fullmatch(r"[A-Z]+[0-9]+", code):
        return False
    folder = b.ROOT / "Cards/Data/PlayerCards" / code.rstrip("0123456789")
    path = next(folder.glob(code + "_*.tres"), None)
    if not path:
        return False
    flag = re.search(r"^CategoryFlag = ([0-9]+)", path.read_text(encoding="utf-8-sig"), re.M)
    return bool(flag and int(flag[1]) & 1)


def angel_tenure(match, seat, log):
    """同一张天使在同一地区跨回合留场。只用阶段入口，避免多次响应造成重复计数。"""
    result = Counter()
    table = {}
    for sample in match["PhaseSamples"]:
        if sample.get("ObservedAt") != "PhaseEntry":
            continue
        table.setdefault((sample["Turn"], sample["Phase"]), {p["Player"]: p["Field"] for p in sample["Players"]})

    def angels(field):
        return {(c["Uid"], c["Area"]) for c in field
                if c["Code"] == "JC081" and c["Area"] and not c["Hidden"]}

    # 以自己行动阶段开始时的公开占位为参照。对手后续新投入的角色不倒推回出牌时。
    action = "ActionFirst" if match["FirstPlayer"] == seat else "ActionSecond"
    traces = {(t["DecisionIndex"], t["Key"]) for t in match["ScoreTraces"]
              if t["Seat"] == seat and (t["TemplateUid"] or "").startswith("JC081_")}
    for i, move in enumerate(match["ActionDecisions"]):
        if move["Seat"] != seat or move["SelectedKind"] != "PlayCard" or (i, move["SelectedKey"]) not in traces:
            continue
        args = move["SelectedArguments"]
        before = table.get((move["Turn"], action))
        if not before or len(args) != 2:
            continue
        # 此批对手场上正面附属不算角色，暗藏无需辨认牌面。
        occupied = [c for c in before[3-seat] if c["Area"] == args[1] and not c["AttachedTo"]
                    and (c["Hidden"] or printed_character(c["Code"]))]
        result["AngelPlays"] += 1
        result["OccupiedAtStart"] += bool(occupied)
        result["CovertAtStart"] += any(c["Hidden"] for c in occupied)
    won = set()
    turns = re.split(r"=== 开始回合 (\d+)，", log)
    for turn, block in zip(turns[1::2], turns[2::2]):
        for area in re.findall(rf"地区\d+\((\S+?)\) 调查对抗 结算结果（网络化）— 获胜方: 玩家{seat}，", block):
            won.add((int(turn), area))
    for (turn, phase), fields in table.items():
        if phase != "PreCombat":
            continue
        current = angels(fields[seat])
        if not current:
            continue
        result["AngelCombatTurns"] += 1
        result["AngelAreaEyes"] += sum((turn, area) in won for _, area in current)
        following = table.get((turn + 1, "PreCombat"))
        if following:
            result["NextObserved"] += 1
            result["Stayed"] += bool(current & angels(following[seat]))
        if turn == 3:
            result["T3Combat"] += 1
            for next_turn in (4, 5):
                later = table.get((next_turn, "PreCombat"))
                current &= angels(later[seat]) if later else set()
                result[f"T3Through{next_turn}"] += bool(current)
    result["InvestigationWins"] = match["EvaluationMetrics"][seat - 1]["InvestigationWins"]
    return result


def opening(match, seat, log):
    def held(turn, phase):
        sample = next((v for v in match["PhaseSamples"] if v["Turn"] == turn and v["Phase"] == phase), None)
        return sample is not None and "JC081" in next(
            p["Hand"] for p in sample["Players"] if p["Player"] == seat)

    v = Counter(MeditationPoints=0, RuinPenalty=0, ProfessorGames=0, ProfessorAssets=0, ChildPlays=0,
                Initial=int(held(0, "Mulligan")), AfterMulligan=int(held(1, "StartReset")),
                BeforeActions=int(held(3, "ActionFirst")), Win=int(match["Result"]["Winner"] == seat))
    traces = {(t["DecisionIndex"], t["Key"]): (t["TemplateUid"] or "").split("_")[0]
              for t in match["ScoreTraces"] if t["Seat"] == seat}
    searches, covered, followed = set(), set(), set()
    for i, move in enumerate(match["ActionDecisions"]):
        if move["Seat"] != seat:
            continue
        kind, key = move["SelectedKind"], move["SelectedKey"]
        code = traces.get((i, key))
        if kind == "PlayCard" and code in ("LC011", "XQ031", "XG022", "JC078"):
            v[code + "Plays"] += 1
        if kind == "PlayCard" and any(c["Key"] == key and (c.get("Plan") or {}).get("Decision") == "angel-cover"
                                       for c in move["Candidates"]):
            covered.add(move["Turn"])
        if kind == "ActivateAbility" and "XG022_5_TapFindShield" in key:
            searches.add(move["Turn"])
        if kind == "PlayCard" and code == "JC081":
            if move["Turn"] in covered:
                followed.add(move["Turn"])
            if move["Turn"] in searches:
                v["SearchThenAngel"] += 1
        if kind == "ActivateAbility" and "XQ032_2_RemoveFourToScoreAndDrawThree" in key:
            # 计分属于发动代价。后续抓牌被终止也不会退分。
            v["MeditationPoints"] += 1
        if code == "JC080":
            if kind == "EstablishAsset":
                v["ProfessorAssets"] += 1
            if kind == "PlayCard":
                v["ProfessorGames"] = 1
        if kind == "PlayCard" and code == "JC079":
            v["ChildPlays"] += 1
        if move["Turn"] > 3:
            continue
        if kind == "MulliganReport":
            v["ReturnedSeven"] = int(len(move["SelectedArguments"]) == 7)
        if move["Turn"] < 3 and kind == "DeployCovert":
            v["EarlyCovert"] += 1
        if kind == "ActivateAbility" and "XG022_5_TapFindShield" in key:
            v["ShieldSearches"] += 1
        if kind == "PlayCard" and move["Turn"] == 3 and code == "JC081":
            v["Direct"] = 1

    # Turn boundaries and the server payment line distinguish actual costs from a client quote.
    turns = re.split(r"=== 开始回合 (\d+)，", log)
    third = dict(zip(turns[1::2], turns[2::2])).get("3", "")
    if v["Direct"]:
        payment = re.search(r"亚洛尔：展示 .*?减免 (\d+)(.*?)卡牌 亚洛尔 进入堆叠", third, re.S)
        b.require(payment is not None, "第三回合出牌缺少展示或入栈凭据")
        paid = re.search(rf"\[TurnManager\] 玩家{seat} 支付 (\d+) 费用", payment[2])
        b.require(paid is not None or int(payment[1]) == 7, "无法确认亚洛尔实际费用")
        price = int(paid[1]) if paid else 0
        v["Paid" + str(price)] = 1
        v["Landed"] = int("角色卡 亚洛尔 结算 → 放置地区" in third)
        v["CheapLanding"] = int(price <= 1 and v["Landed"])
    v["AngelEver"] = int(bool(re.search(r"亚洛尔.*(现身结算 →|结算 → 放置地区)", log)))
    v["Sacrificed"] = int(f"SacrificeChoice：玩家{seat} 牺牲 亚洛尔（立即落地）" in log)
    v["CoverTurns"] = len(covered)
    v["CoverThenAngel"] = len(followed)
    v["ShieldMatuta"] = log.count(f"成为目标：马图塔·帕度柯妮 ← 「光能盾」（打出者=玩家{seat}）")
    # 本批对手均无长老与主教。若后续出现镜像，以下两项仍是整局日志事件。
    v["ElderSkips"] = len(re.findall(r"执行动作序列: EffectId=LC011_1_SkipCombatAfterInvestigationWon,[^\n]*\n"
                                     r"[^\n]*地区略过对抗（本回合）：\S+ 略过\[战斗\]", log))
    v["FoundShields"] = log.count(f"检索：光能盾 加入玩家{seat} 手牌")
    v["BishopBarrierGame"] = int("光环补授 莫兰大主教 → 凯拉·歌迪亚教授 ← 「Keyword」:「屏障」" in log)
    # 只记明确跳过整组可选触发的请求。免费放置也能触发凯拉，不能用直接打出次数推断。
    v["ProfessorDeclines"] = sum(
        row["Seat"] == seat and row["Kind"] == "SelectTriggerOrder" and row["Result"]["Cancelled"]
        and any("凯拉·歌迪亚教授" in label for label in (row.get("Labels") or []) if label)
        for row in match["ChoiceDecisions"])
    v["ProfessorDelayGames"] = int(v["ProfessorDeclines"] > 0)
    # 圣婴先行计分可能直接结束游戏，此时最后一个地区的印刷分并未入账。
    v["ChildPoints"] = log.count(f"MoveToZone：圣婴 → 计分区（玩家{seat}）")
    # 赢取日志只记印刷分。按实例跟踪毁灭标志，计入赢取当时的净分。
    destroyed = set()
    events = re.compile(
        r"\[AreaManager\.Destroy\] 地区 (\S+?)\(槽位\d+\) 被毁灭：|"
        r"\[AreaManager\.Destroy\] 地区 (\S+) 清除非势力标志：[^\n]*毁灭标志|"
        rf"\[AreaManager\] 地区 (\S+) 赢取结算完成，P{seat} 获得 (-?\d+) 分")
    v["AreaPoints"] = 0
    for marked, cleared, won, points in events.findall(log):
        if marked:
            destroyed.add(marked)
        elif cleared:
            destroyed.discard(cleared)
        else:
            v["RuinPenalty"] += int(won in destroyed)
            v["AreaPoints"] += int(points) - int(won in destroyed)
    v["TotalScore"] = match["Result"][f"Score{seat}"]
    v["Unattributed"] = v["TotalScore"] - v["AreaPoints"] - v["MeditationPoints"] - v["ChildPoints"]
    return v


def audit(folder, purpose="training"):
    summary = review(folder, purpose)  # 逐局检查回执、配对条件、规则和异常样本
    manifest = b.manifest_data(folder / "manifest.json")
    b.require(manifest["Jobs"] == b.schedule(manifest["Plan"]), "实际场次与用途计划不符")
    b.require(manifest["Plan"]["Subject"]["Id"] == "white-anglican", "受测席必须是圣公会")
    totals = {key: Counter() for key in ("baseline", "candidate")}
    wins = {key: Counter() for key in totals}
    games = []
    for job in manifest["Jobs"]:
        uid, seat, variant = job["Id"], job["SubjectSeat"], job["Variant"]
        m = b.load(folder / "matches" / (uid + ".json"))
        log = (folder / "runner" / (uid + ".log")).read_text(encoding="utf-8-sig", errors="replace")
        values = opening(m, seat, log)
        values.update(angel_tenure(m, seat, log))
        totals[variant].update(values)
        if values["Win"] and not values["Unattributed"]:
            wins[variant][f"{values['AreaPoints']}+{values['MeditationPoints'] + values['ChildPoints']}"] += 1
        games.append(dict(Id=uid, Pair=job["Pair"], Opponent=m["Experiment"]["Seats"][2-seat]["Id"],
                          Variant=variant, Seed=m["Seed"], Seat=seat, First=m["FirstPlayer"], **values))
    return dict(Purpose=purpose, Pairs=summary["Pairs"], Gains=summary["Gains"], Losses=summary["Losses"],
                Totals=totals, WinScores=wins, Games=games)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--purpose", choices=b.STRENGTH, default="training")
    args = parser.parse_args()
    path = args.folder
    report = audit(path, args.purpose)
    b.save(path / "天使复盘.json", report)
    print({key: value for key, value in report.items() if key != "Games"})
