"""核验第三批固定组合和定向实战，不把共现、候选或合法空选算作生效。"""
import argparse
import csv
import re
from collections import Counter
from pathlib import Path

import bot_batch as batch
from BOT全池核查 import witness

CASES = Path(__file__).with_name("bot-combo-13.json")
CHECK = batch.require
MATRIX = {
    "JC059": ("地区光环", "同区其他本方防御+1，敌方不变，换区转移加成，退场归零"),
    "XG017": ("声望光环", "本方声望角色跨区防御+1，敌方不变，来源撤销恢复"),
    "XQ031": ("声望光环", "本方声望角色防御+1并获得屏障，离场撤销"),
    "XQ030": ("图标限制", "本方防御+1且黑白刀均为0，离场恢复原有图标"),
    "BH013": ("结附与离场", "仅宿主防御+2、刀+1，移走宿主附属进墓"),
    "BH014": ("结附与离场", "仅宿主防御+1，刀不变，移走宿主附属进墓"),
    "JC089": ("结附与离场", "仅宿主防御−1、刀+2，移走宿主附属进墓"),
    "WM064": ("结附与离场", "宿主防御+2、刀+2、罪犯和声望，撤销保留原有类别"),
    "WM074": ("地区光环", "本区双方迟缓，换区或撤销最后来源后恢复，反序撤销一致"),
    "LC010": ("地区光环", "仅本方同区僧侣每份防御+1，换区、换控制者、反序撤销与再入"),
    "JZ073": ("地区附属", "三标志防御3，本地区屏障关闭，异地保留，回合末恢复"),
    "JC047": ("受伤触发", "同区伤害1，仅仍受结附的存活宿主追加创伤1，换版和死亡排除"),
    "WM008": ("响应终止", "同区持刀角色回各自牌库，终止后均留场，再施放合法，事务进墓"),
    "WM066": ("封印与消灭", "有紫且封印时梦魇+1，结算时封印已移除或角色换版则跳过消灭"),
    "BQ048": ("核心调用", "调用繁荣者仅生成1个本方合法落区触手，换核改读新核心，重置不生成"),
    "BH023": ("复合支付", "四个单项及12种有序双项共16条，每条仅扣4时间，逐项核两区伤害、资产、回顶、毁灭"),
    "CQ028": ("多选换版", "同一墓地版本最多回场1次，响应离墓再入则0次"),
}
THIRD = {"JC059": "叠加本区防御+1，先后撤销两来源", "BH013": "先封锁或先附加刀，移除迷雾后按当时附属恢复",
         "JC107": "先消灭附属则宿主留场并还原，先移走宿主则附属进墓"}
GRAVE_COUNTS = {"CQ027_5_": 8, "BQ085_2_": 8, "JZ053_2_": 16}
LOOPS = {
    "TestVision_BQ015_MSJC010_WM004_WM002": ("愿景与貘组", "9胜，8次闪烁，敌方暴露7并弃光手牌，本方隐秘2",
        {"WM002_3_": 9, "WM004_1_": 8, "MSJC010_3_": 1, "BQ015_4_": 1}),
    "TestVision_PalaceAllowsOnlyOneSealedRole": ("无垠宫殿", "两张封印减费2，本回合只打出1张封印角色", {"BQ015_4_": 1}),
    "TestCultists_CQ012_CQ014_XG013_BQ047": ("召令与灭世魔", "首发3个，10轮净增10个，额外牺牲1个验证回手，移走盖罗涅后无法续接",
        {"CQ014_2_": 11, "XG013_2_": 21, "Keyword_传闻": 10}),
    "TestPoison_BQ082_ScholarsOnly": ("双毒药专家互拉被阻断", "对抗胜1次，不可选择学者，无独有牺牲", {}),
    "TestPoison_BQ082_MixedGrave": ("毒药专家混合墓地", "对抗胜1次，只有本方非学者角色在本地区横置进场", {"BQ082_2_": 1}),
    "TestPoison_BQ082_LostTarget": ("毒药专家目标换版", "对抗胜1次，复活0次，无独有牺牲", {}),
    "TestGrave_CQ027_BQ085_JZ053": ("尸舞、骨根与骸堆", "8轮净增8个角色，场上9只行尸", GRAVE_COUNTS),
    "TestGrave_CQ027_BQ085_JZ053_BQ086": ("萨迪金", "每轮按同区死亡数要求牺牲，3轮内清空6名敌方角色", GRAVE_COUNTS),
    "TestGrave_CQ027_BQ085_JZ053_JZ056": ("亡者之夜", "8轮后行尸白星合计9，防御各2，附属撤销后归零和1",
        {**GRAVE_COUNTS, "JZ056_1_": 1}),
    "TestGrave_CQ027_BQ085_JZ053_TargetChanged": ("骸堆目标换版", "移出墓地后返回，骸堆复活0次，骨根仍回场",
        {"CQ027_5_": 1, "BQ085_2_": 0, "JZ053_2_": 2}),
    "TestGrave_CQ027_BQ085_JZ053_ThirdGhoul": ("第三份祭品为食尸鬼", "首轮多名墓地候选中仍可选骸堆，完成8轮", GRAVE_COUNTS),
    "TestGrave_CQ027_BQ085_JZ053_Orders": ("三张祭品选择次序", "6种排列各一轮，骸堆均成功自复活",
        {"CQ027_5_": 6, "BQ085_2_": 6, "JZ053_2_": 12}),
}


def verify_loop_trace(name, traces):
    """同一个数量可能来自错误对象、重复回执或无效触发。按结算时的实例与版本核对。"""
    def events(prefix, outcome="Succeeded"):
        return [t for t in traces if t.get("outcome") == outcome and (t.get("effect") or "").startswith(prefix)]

    def versions(prefix, instances, count):
        completed = events(prefix)
        ids = [(t["source"], t["sourceAtDispatch"]) for t in completed]
        CHECK(len(completed) == len(set(ids)) == count and
              len({uid for uid, _ in ids if uid}) == instances, f"{name} 来源实例或版本不符 {prefix}")
        return completed

    if name.startswith("TestVision_BQ015"):
        versions("WM002_3_", 1, 9)
        versions("WM004_1_", 2, 8)
    elif name.startswith("TestCultists_"):
        versions("CQ014_2_", 1, 11)
        versions("Keyword_传闻", 1, 10)
    elif name in ("TestPoison_BQ082_LostTarget", "TestPoison_BQ082_ScholarsOnly"):
        stopped = events("BQ082_2_", "Incomplete")
        CHECK(not events("BQ082_2_") and len(stopped) == 1 and
              stopped[0]["verbs"] == ["SecretDuel", "MoveToZone"], "毒药专家须先对抗，没有合法目标时无法复活")
    elif name == "TestPoison_BQ082_MixedGrave":
        win, = versions("BQ082_2_", 1, 1)
        CHECK(win["verbs"] == ["SecretDuel", "MoveToZone"] and win["origin"] == win["zoneAtDispatch"] == "AreaZone"
              and win["gateVersion"] == win["sourceAtDispatch"], "毒药专家仅能复活一次合法目标")
    elif name.endswith("_TargetChanged"):
        CHECK(events("BQ085_2_", "Skipped") and not events("BQ085_2_"), "缺少骸堆旧目标失效证据")
    elif name.startswith("TestGrave_") and not name.endswith("_Orders"):
        versions("CQ027_5_", 2, 8)
        versions("BQ085_2_", 1, 8)


def fixed(report):
    CHECK(report["ok"] and report["status"] == "completed" and not report["casesKnownFailed"], "固定回归未通过")
    suites = {s["name"]: s for s in report["suites"]}
    pairs, loops, seen = [], [], set()
    for case in suites["BotCombinationTests"]["methods"]:
        name = case["name"]
        if name == "TestDualEntry":
            continue
        keys = name.split("_")
        codes = keys[1:]
        key = tuple(sorted(codes))
        CHECK(case["status"] == "passed" and len(set(codes)) == len(codes) == {"TestPair": 2, "TestTriple": 3}[keys[0]]
              and key not in seen, f"组合重复或未通过 {name}")
        seen.add(key)
        relation, expected = MATRIX[codes[0]]
        if len(codes) == 3:
            expected += "。再验证" + THIRD[codes[2]]
        pairs.append(dict(类型="双卡" if len(codes) == 2 else "三卡", 牌号=" × ".join(codes), 关系=relation,
                          核查目标及预期变化=expected, 用例=name, 结果="通过"))
    declared = {m for f in (batch.ROOT / "Script/Tests").glob("BotCombinationTests*.cs")
                for m in re.findall(r"public void (Test(?:Pair|Triple)_\w+)\(", f.read_text(encoding="utf-8"))}
    CHECK({r["用例"] for r in pairs} == declared and len(pairs) == len(declared) >= 72, "固定组合缺少用例")
    for case in suites["BotComboLoopTests"]["methods"]:
        label, expected, counts = LOOPS[case["name"]]
        CHECK(case["status"] == "passed", label)
        verify_loop_trace(case["name"], case["effectTraces"])
        effects = Counter(t["effect"] for t in case["effectTraces"] if t.get("outcome") == "Succeeded")
        for prefix, n in counts.items():
            CHECK(sum(v for k, v in effects.items() if k and k.startswith(prefix)) == n, f"{label} 结算次数错误 {prefix}")
        if counts.get("BQ085_2_"):
            resolved = [t for t in case["effectTraces"] if t.get("outcome") == "Succeeded"]
            returns = [t for t in resolved if t["effect"].startswith(("BQ085_2_", "CQ027_5_"))]
            raised = [t for t in resolved if t["effect"].startswith("JZ053_2_")]
            CHECK(all(t["zoneAtDispatch"] == "Graveyard" and "MoveToZone" in t["verbs"] for t in returns)
                  and all(t["origin"] == "AreaZone" for t in returns if t["effect"].startswith("BQ085_2_"))
                  and Counter(t["source"] for t in returns) == Counter(t["eventCard"] for t in raised),
                  f"{label} 离墓实例与尸舞触发不符")
        loops.append(dict(验证=label, 核查结果=expected,
                          实际完成次数="、".join(f"{k} × {v}" for k, v in effects.items()), 用例=case["name"]))
    CHECK(len(loops) == len(LOOPS) and {r["用例"] for r in loops} == set(LOOPS), "循环用例缺失")
    return pairs, loops

def verify_change(task, game):
    e = game["Exploration"]
    code, source, target = task["Code"], e["SourceUid"], e.get("TargetUid")
    trace = e["Resolution"]
    actions = trace["ActionChanges"]
    facts = {k: v for a in actions for k, v in a["Facts"].items()}
    decisions = [q for q in game["ChoiceDecisions"] if q["Source"] == source and q["Seat"] == e["Seat"]
                 and q["Turn"] == e["Turn"] and not q["Result"]["Cancelled"]]
    before = {a["Uid"]: a for a in e["TargetsBefore"]}
    after = {a["Uid"]: a for a in e["TargetsAfter"]}

    def one(kind, multi=False):
        choices = [q for q in decisions if q["Kind"] == kind]
        CHECK(len(choices) == 1, f"{code} 缺少唯一选择 {kind}")
        q = choices[0]
        ids = q["Result"]["SelectedUids"] if multi else [q["Result"]["SelectedUid"]]
        CHECK(ids and len(ids) == len(set(ids)) and set(ids) <= set(q["Options"]), f"{code} 非法选择")
        return ids if multi else ids[0]

    def changes(verb, field):
        return [c for a in actions if a["Verb"] == verb for c in a["Changes"] if c["Field"] == field]

    def changed(verb, field, uid, old, new):
        return any(c["Uid"] == uid and c["From"] == old and c["To"] == new for c in changes(verb, field))

    def delta(verb, field, uid, amount):
        return any((not uid or c["Uid"] == uid) and int(c["To"] or 0) - int(c["From"] or 0) == amount
                   for c in changes(verb, field))

    CHECK(e["MatchedOutcome"] == "Succeeded" and e["MatchedCompleted"] == e["MatchedEnqueued"] == 1
          and trace["Source"] == source and trace["Resolved"] == e["SourceAfter"], f"{code} 未收尾")
    def draw():
        return delta("Draw", "hand", "P" + str(e["Seat"]), 1)
    if code == "CQ028":
        card, area = one("SelectZoneCard"), one("SelectTarget")
        CHECK(e["MatchedModes"] == "1,3" and changed("PutToArea", "zone", card, "Graveyard", "AreaZone")
              and changed("PutToArea", "area", card, None, area) and draw(), "复活或抓牌缺失")
        return f"{card} 墓地回场到 {area}，随后手牌+1"
    if code == "JC053":
        CHECK(e["Paid"] == 2 and draw(), "徽记扣费或抓牌缺失")
        return "支付2，本方手牌+1"
    if code == "JC062":
        picks = one("FieldMultiPick", True)
        CHECK(trace["SharedCastEffects"] == ["JC062_1_InspectUpToTwoCoverts", "JC062_2_DrawOne"]
              and len(picks) <= 2 and all(before[p]["Covert"] for p in picks) and draw()
              and [s["Target"] for s in trace["Steps"] if s["Verb"] == "Inspect"] == picks
              and e["Verbs"] == task["Actions"], "共栈检视或抓牌缺失")
        return "检视 " + "、".join(picks) + "，同一栈项手牌+1，仅记本行子效果"
    if code == "JZ051":
        paid = one("SelectZoneCard", True)
        CHECK(len(paid) == facts["sealedCorpses"] == 3 and e["SourceAfter"]["AreaUid"] == one("SelectTarget")
              and changed("MoveToZone", "zone", source, "Graveyard", "AreaZone"), "封印或回场缺失")
        return "选择3个不同实例，秘社封印3张无名尸体，温迪戈在指定地区回场"
    if code == "JZ073":
        CHECK(e["SourceAfter"]["Zone"] == "AttachedZone" and e["Paid"] == 1 and
              facts["localRoles"] == facts["barrierDenied"] > 0, "本区屏障未压制")
        return f"支付1，本区 {facts['barrierDenied']} 个角色被禁止屏障"
    if code == "WM064":
        CHECK(before[target]["Covert"] and not after[target]["Covert"] and after[target]["Zone"] == "AreaZone"
              and changed("Uncover", "covert", target, "1", None), "目标未现身")
        return f"{before[target]['Template'][:5]} 从暗藏转为正面"
    if code == "WM081":
        count = facts["wellSeals"]
        CHECK(count > 0 and delta("DealDamage", "trauma", target, count), "枯井与创伤数不符")
        return f"本方同区枯井封印 {count} 张，{before[target]['Template'][:5]} 创伤+{count}"
    if code == "XG019":
        picks = [q["Result"]["SelectedUid"] for q in decisions if q["Kind"] == "SelectTarget"
                 and q["Result"]["SelectedUid"] in q["Options"]]
        CHECK(len(set(picks)) == len(picks) == 3 and e["MatchedModes"] == "0" and e["Verbs"] == ["Destroy"] * 2
              and all(before[p]["Covert"] and before[p]["AreaUid"] == picks[0] and after[p]["Zone"] == "Graveyard"
                      and changed("Destroy", "zone", p, "AreaZone", "Graveyard") for p in picks[1:]), "消灭未命中两名暗藏者")
        return f"同区两名暗藏者 {picks[1]}、{picks[2]} 均进墓"
    if code == "XG029":
        seal, host = one("SelectZoneCard"), one("SelectTarget")
        CHECK(changed("TransferSealedCard", "seal", seal, source, host) and
              delta("TransferSealedCard", "trauma", host, 1), "转移或创伤缺失")
        return f"封印从 {source} 转至 {host}，新宿主创伤+1"
    if code == "XG045":
        CHECK(len(one("FieldMultiPick", True)) == facts["tappedRenown"] == 3 and
              delta("PlaceCounter", "mark:暴露", None, 1), "三张横置或暴露未记录")
        return "横置3名声望角色，暴露+1"
    CHECK(code == "XQ046" and e["SourceAfter"]["Zone"] == "AreaZone" and e["SourceAfter"]["AreaSlot"] > 0
          and not e["SourceAfter"]["Covert"], "零防御角色未留场")
    return f"正面留场于 {e['SourceAfter']['AreaTemplate'][:5]} 第{e['SourceAfter']['AreaSlot']}槽"


def matches(folder, assembly):
    manifest = batch.load(folder / "manifest.json")
    tasks = {r["Key"]: r for r in batch.load(folder / "queue.json")}
    cases = {r["Key"]: r for r in batch.load(CASES)}
    jobs = {r["Id"]: r for r in manifest["Jobs"]}
    CHECK(len(manifest["Rows"]) == len(jobs) == len(cases) == 13, "专项回执数量不符")
    result = []
    for row in manifest["Rows"]:
        game = batch.verify_receipt(folder, jobs[row["Id"]], manifest, row)
        config = game["Experiment"]
        key = "|".join(config["Explore" + k] or "" for k in ("Card", "Effect", "Zone", "Branch"))
        case = cases.pop(key)
        CHECK(row["Assembly"] == assembly and row["Outcome"] == "terminal" and config["Full"]
              and not any(row[f] for f in ("Pending", "Rejections", "Unacknowledged", "NoOps", "FirstDifference"))
              and config["ExploreSetup"] == case["Setup"] and game["Seed"] == case["OpeningSeeds"][str(config["ExploreSeat"])]
              and config["FirstPlayer"] == case["First"] and witness(tasks[key], game)["命中"], f"同版回执核验失败 {key}")
        e = game["Exploration"]
        result.append(dict(任务=key, 卡名=tasks[key]["Name"], 种子=game["Seed"], 席位=e["Seat"], 先手=config["FirstPlayer"],
                           回合=e["Turn"], 来源=e["SourceUid"], 支付=e["Paid"], 派发="、".join(e["Verbs"]),
                           状态变化=verify_change(tasks[key], game), 回执校验值=row["ReportSha256"]))
    return sorted(result, key=lambda x: x["任务"])


def regular_play(folder, assembly):
    """按牌组登记和实际进场分别统计。存在组件不等于 BOT 已经完成连招。"""
    rows = []
    for job in batch.load(folder / "results.json"):
        path = folder / "matches" / f"{job['Index']}.json"
        g = batch.load(path)
        stats = batch.diagnostics(g)
        CHECK(g["Assembly"] == assembly and g["Purpose"] == "regression" and job["OK"]
              and batch.sha(path.read_bytes()) == job["Sha256"] and g["Outcome"] == "terminal"
              and not any(stats[k] for k in ("Rejections", "Pending", "Unacknowledged", "NoOps")),
              f"常规回归未通过 {path}")
        for seat in (1, 2):
            cards = {a["TemplateUid"].split("_")[0]: a for a in g["Coverage"]["Cards"]
                     if a["Seat"] == seat and a["DeckCopies"]}
            poison = cards.get("BQ082", {})
            duel = sum(a["Completed"] for a in g["Coverage"]["Effects"]
                       if a["Seat"] == seat and a["EffectId"].startswith("BQ082_2_"))
            rows.append(dict(场次=job["Index"], 席位=seat, 牌组=Path(g["Decks"][seat - 1]).stem,
                             愿景张数=cards.get("BQ015", {}).get("DeckCopies", 0),
                             相位转化师张数=cards.get("WM004", {}).get("DeckCopies", 0),
                             召令组件="、".join(c for c in ("CQ012", "CQ014", "XG013", "BQ047") if c in cards),
                             尸舞组件="、".join(f"{c}×{cards[c]['DeckCopies']}" for c in
                                              ("CQ027", "JZ053", "BQ085", "BQ086", "JZ056") if c in cards),
                             毒药专家张数=poison.get("DeckCopies", 0), 毒药专家进场=poison.get("FieldEntries", 0),
                             毒药专家触发结算=duel))
    CHECK(len(rows) == 66 and len({row["场次"] for row in rows}) == 33, "未覆盖33场常规回归")
    return rows


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("fixed", type=Path, help="含两个组合套件的 --effect-trace 报告")
    parser.add_argument("replay", type=Path, help="bot-combo-13.json 的 --replay-openings 输出目录")
    parser.add_argument("-o", "--output", type=Path, required=True)
    parser.add_argument("--regular", type=Path, help="同版33场全卡组回归目录")
    args = parser.parse_args()
    report = batch.load(args.fixed)
    pairs, loops = fixed(report)
    trials = matches(args.replay, report["assemblyId"])
    args.output.mkdir(parents=True, exist_ok=True)
    tables = [("组合关系及对照", pairs), ("循环验证", loops), ("补证13项", trials)]
    if args.regular:
        tables.append(("常规对战组件与触发", regular_play(args.regular, report["assemblyId"])))
    for stem, rows in tables:
        with (args.output / (stem + ".csv")).open("w", encoding="utf-8-sig", newline="") as f:
            writer = csv.DictWriter(f, fieldnames=list(rows[0]))
            writer.writeheader()
            writer.writerows(rows)
    print(report["assemblyId"], dict(Counter(r["类型"] for r in pairs)), "循环及对照", len(loops), "专项", len(trials))


if __name__ == "__main__":
    main()
