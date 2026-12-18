"""校验 bot-priority-136.json 的固定用例、同源动作和探索回执。不会改写十问评级。

在项目根执行 python -B ../outputs/bot-136-20261216/复跑.py 使用归档输入与回执。
检查其他报告可通过 --tests、--original、--support 和 -o 指定路径。
"""
import argparse
import csv
import glob
import re
from collections import Counter, defaultdict
from functools import lru_cache
from pathlib import Path

import bot_batch as batch
import BOT全池核查 as pool
from bot_batch import load, require


PLAN = Path(__file__).with_name("bot-priority-136.json")


def fixed(files):
    methods, suites, assemblies = {}, set(), set()
    for path in files:
        report = load(path)
        require(report["ok"] and report["status"] == "completed" and report["exitCode"] == 0 and not report["engineErrors"]
                and not report["casesFailed"] and not report["casesKnownFailed"], f"固定报告异常 {path}")
        assemblies.add(report["assemblyId"])
        for suite in report["suites"]:
            require(suite["name"] not in suites and suite["status"] == "ok", f"重复或异常套件 {suite['name']}")
            suites.add(suite["name"])
            for case in suite["methods"]:
                name = suite["name"] + "." + case["name"]
                require(name not in methods and case["status"] == "passed", f"重复或失败 {name}")
                methods[name] = (case, path.name)
    require(len(assemblies) == 1, "固定报告须来自同一程序集")
    return methods, assemblies.pop(), len(suites)


def verify_case(key, rule, methods):
    card, effect, zone, branch = key.split("|")
    for name in [rule["test"], *rule["controls"]]:
        require(name in methods, f"{key} 缺少 {name}")
    case, file = methods[rule["test"]]
    if not rule["verbs"]:
        # 规则、界面、持续和无效果号的打出/现身入口，另验具体断言，不伪造动作。
        require(not effect or branch == "observe" or branch.startswith("rule:"), f"缺少动作约束 {key}")
        return file, "专项断言"
    mode = branch.split(":mode:")[1] if ":mode:" in branch else None
    for origin in ([zone, "Graveyard"] if zone == "HeadquartersZone" else [zone]):
        matching = [t for t in case.get("effectTraces", [])
                    if t.get("template", "").split("_")[0] == card and t.get("effect") == effect
                    and (t.get("origin") or t.get("zone")) == origin and t.get("outcome") == "Succeeded"
                    and (mode is None or str(t.get("modes")) == mode)]
        require(any(t.get("verbs") == rule["verbs"] for t in matching), f"{key} 未找到 {origin} 同源动作 {rule['verbs']}")
    return file, "双区断言" if zone == "HeadquartersZone" else "同源断言"


def read_games(folders, assembly, plan):
    originals, helpers, seen = {}, defaultdict(list), set()
    versions = set()
    for index, folder in enumerate(folders):
        manifest = batch.manifest_data(folder / "manifest.json")
        versions.add((manifest["Runtime"]["AssemblySha256"], manifest["Runtime"]["CardDataSha256"]))
        require(load(folder / "scan/pool.json")["Assembly"] == assembly, f"扫描与用例不同版 {folder}")
        tasks = {t["Key"]: t for t in load(folder / "queue.json")}
        errors = []
        games, pending, dup = pool.collect([folder], tasks, assembly, errors)
        require(not errors and not pending and not dup and len(games) == len(manifest["Jobs"]),
                f"{folder} 未完成或回执异常 {str(errors)[:200]}")
        for g in games:
            key = g["任务"]
            require(key in plan and g["标识"] not in seen, f"越界或重复 {key}")
            seen.add(g["标识"])
            require(g["完整局配置"] and g["终局"] and not any(g[f] for f in ("挂起", "拒绝", "未回执", "无效操作")),
                    f"对局异常 {g['回执']}")
            if index:
                helpers[key].append(g)
            else:
                require(key not in originals, f"重复原局 {key}")
                originals[key] = g
    require(len(versions) == 1, "对局的程序集或卡池摘要不一致")
    return originals, helpers, versions.pop()


@lru_cache(maxsize=8)
def log_lines(path):
    return path.read_text("utf-8", errors="replace").splitlines()


def segment(game):
    # 分组进程的日志包含多局。先按报告名切分，再取同效果的首次动作链。
    path = next(Path(x["Log"]) for x in load(Path(game["清单"]))["Rows"] if x["Id"] == game["回执"])
    name = Path(load(Path(game["对局"]))["ReportPath"]).name
    lines = log_lines(path)
    start = 0
    for end, line in enumerate(lines):
        if "SeededBotMatch" in line and ".json" in line:
            if name in line:
                return lines[start:end]
            start = end + 1
    raise ValueError(f"找不到原局日志 {name}")


def action_log(game):
    token = "执行动作序列: EffectId=" + game["任务"].split("|")[1] + ","
    inside = False
    for line in segment(game):
        if inside:
            if any(k in line for k in ("结算会话完成", "[Stack] 结算收尾", "执行动作序列: EffectId=")):
                break
            if "[EffectEngine]" in line:
                yield line.split("[EffectEngine]")[-1].strip()
        elif token in line:
            inside = True


def original_note(rule, game):
    if not game:
        return "固定局面", ""
    if not game["命中"]:
        return "未触发", game["状态"]
    e = game["证据"]
    trace = e["Resolution"]
    if not e["EffectId"]:
        before, after = e["SourceBefore"], e["SourceAfter"]
        require(e["Accepted"] and e["MatchedOutcome"] == "Succeeded" and before["Uid"] == after["Uid"], game["任务"])
        if e["CardUid"] == "JZ037":
            require(e["Paid"] == 9 and before["Zone"] == "Hand" and after["Zone"] == "Graveyard", "JZ037 打出异常")
            return "入口通过", "实付 9 费，原实例由手牌经堆叠进入墓地"
        require(e["CardUid"] == "LC002" and game["状态"] == "asserted" and before["Covert"] and not after["Covert"]
                and e["Paid"] == e["ExpectedPrice"] == 4, "LC002 付费现身异常")
        return "入口通过", "实付 4 费，同一实例由暗藏转为正面"
    if rule["group"] == "未派发":
        facts = trace.get("Undispatched")
        if not trace["Steps"] and facts:
            # 按卡文判定。JC047 不影响暗藏者，WM012 暴露也能阻断。
            empty = {"BH034": "locks", "BH054": "secret", "JC047": "roles", "JC056": "localCovert",
                     "JZ033": "inRuins", "LC015": "sisters", "WM009": "attachments", "XQ024": "cheap"}
            c = e["CardUid"]
            if ((c in empty and facts.get(empty[c]) == 0)
                    or (c == "WM012" and (facts.get("allies") == 0 or facts.get("exposed", 0) > 0))
                    or (c == "JZ076" and facts.get("ownMarks", 0) > 0)
                    or (c == "JC050" and facts.get("roles") == facts.get("covert") == 0)
                    or (c == "WM084" and len(facts) == 6 and not any(facts.values()))):
                return "条件不满足", " ".join(f"{k}={v}" for k, v in facts.items())
    if rule["group"] == "部分动作":
        for line in action_log(game):
            if re.search("未找到符合条件的牌|无可用「鲜血」|实际移除 0|无创伤可移除|无标志可移除|无合法候选 → 跳过|"
                         "主体为空|无可授予对象|被移动对象为空|没有『刚由封印回手』的牌|回收完毕：0 张|"
                         "Seal 跳过：宿主为空|自动选宿主.*视为无合法宿主|自己的手牌无需展示", line):
                return "局部跳过", line[:170]
    return "仅作对局旁证", " / ".join(s["Verb"] for s in trace["Steps"])


def positive(g):
    """仅识别补测动作的直接证据，完整效果另由对应的固定断言判定。"""
    if not g["命中"]:
        return ""
    e = g["证据"]
    t, me = e["Resolution"], e["Seat"]
    c, source, target = e["CardUid"], e["SourceUid"], e["TargetUid"]
    if e["MatchedOutcome"] != "Succeeded":
        return ""
    steps = t["ActionChanges"]

    def changes(verb, field):
        return [(x["Uid"], x["From"], x["To"]) for s in steps if s["Verb"] == verb
                for x in s["Changes"] if x["Field"] == field and s["Effect"] == e["EffectId"]]

    def moved(verb, before, after):
        return {uid for uid, a, b in changes(verb, "zone") if (a, b) == (before, after)}

    def gained(verb, field):
        return {uid for uid, a, b in changes(verb, field) if int(b or 0) > int(a or 0)}

    def linked(verb, field):
        return {uid: b for uid, a, b in changes(verb, field) if b and b != a}

    def facts(verb):
        return next((s["Facts"] for s in steps if s["Verb"] == verb), {})

    if c == "WM084" and len(moved("MoveToZone", "AreaZone", "AssetZone") & gained("Tap", "tap")) == 2:
        return "两张角色各自横置后转入资产区"
    if c == "BH034" and (target, str(3 - me), str(me)) in changes("GainControl", "controller"):
        return "宿主控制权改变"
    if c == "BH054" and any(u == target and int(b or 0) == int(a or 0) + 2 for u, a, b in changes("Flicker", "version")):
        return "目标闪烁，版本递增两次"
    if c in ("JZ076", "BQ094"):
        for area, a, b in changes("PlaceToken", "power" + str(me)):
            if int(b or 0) - int(a or 0) == 1 and (c == "JZ076" or area == t["DeathArea"]):
                return f"{area} 本方势力增加一枚"
    if c in ("JC047", "JZ033") and (gained("DealDamage", "damage") or moved("DealDamage", "AreaZone", "Graveyard")):
        return "伤害步骤增加伤害或造成角色死亡"
    if c in ("JC050", "WM009") and moved("Destroy", "AreaZone" if c == "JC050" else "AttachedZone", "Graveyard"):
        return "消灭步骤有场上对象实际入墓"
    if c == "JC056" and gained("Tap", "tap"):
        return "实际横置"
    if c == "LC015" and any(linked("Seal", "seal").get(uid) == source for uid in moved("Seal", "AreaZone", "SealedZone")):
        return "角色进入封印区并锁定本卡为宿主"
    if c == "WM012" and gained("Gain", "guard") - {source}:
        return "其他角色获得屏障"
    if c == "XQ024" and gained("Latent", "covert"):
        return "角色转为暗藏"
    if c == "BH030" and gained("EachPlayerPick", "covert") and gained("PlaceCounter", "renown"):
        return "角色潜伏并增加名誉"
    if c == "BQ049" and e["Branch"].endswith(":0") and moved("SacrificeChoice", "AreaZone", "Graveyard"):
        if any(uid == f"P{me}" and int(b or 0) - int(a or 0) == 4 for uid, a, b in changes("PlaceCounter", "renown")):
            return "实牺牲并获得四名誉"
    if c in ("BQ108", "JC113") and moved("SacrificeChoice", "AttachedZone", "Graveyard"):
        return "至少一方实际牺牲附属"
    if c == "LC004":
        discarded = {uid for uid, a, b in changes("Discard", "hand") if int(a or 0) - int(b or 0) == 1}
        sacrifices = [s for s in steps if s["Verb"] == "SacrificeChoice" and s["Effect"] == e["EffectId"]]
        if discarded == {"P1", "P2"} and len(moved("Discard", "Hand", "Graveyard")) == 2 and len(sacrifices) == 4:
            groups = []
            for s, zone in zip(sacrifices, ("AreaZone", "AttachedZone", "AreaZone", "AssetZone")):
                groups.append({x["Uid"] for x in s["Changes"] if x["Field"] == "zone"
                               and x["From"] == zone and x["To"] == "Graveyard"})
            covert = {u for u, a, _ in changes("SacrificeChoice", "covert") if a == "1"}
            if all(groups) and not groups[0] & covert and groups[2] <= covert:
                return "双方各实弃一张，角色、附属、暗藏者、资产四个步骤均有对应实例入墓"
    if c == "JC119":
        # 死亡释放发生在此效果派发前，免费打出发生在解锁后。登记不保证打出成功。
        for request in load(Path(g["对局"]))["ChoiceDecisions"]:
            if (request["Turn"] != e["Turn"] or request["Seat"] != me or request["Kind"] != "SelectHandCard"
                    or request["Effect"] != e["EffectId"] or request["Source"] != source):
                continue
            picked = request["Result"]["SelectedUid"]
            if request["Result"]["Cancelled"] or not picked or picked not in request["Options"]:
                continue
            label = request["Labels"][request["Options"].index(picked)]
            registered = played = False
            for line in segment(g):
                if "登记免费打出：" in line:
                    registered = f"登记免费打出：玩家{me} 的 {picked}（" in line
                    played = False
                elif registered and "免费打出跳过" in line:
                    registered = False
                elif registered and f" 免费打出：{label}（" in line:
                    played = True
                elif registered and "成功打出卡牌 UID=" in line:
                    if played and f"玩家{me} 成功打出卡牌 UID={picked}," in line:
                        return f"本次死亡选出的{label}（{picked}）已免费打出"
                    registered = False
    if c == "JC065" and any(uid in moved("SacrificeChoice", "AreaZone", "Graveyard") and a == "1"
                              for uid, a, _ in changes("SacrificeChoice", "covert")):
        return "暗藏者被实际牺牲"
    if c == "BQ003" and facts("Search").get("selectedOnTop") == 1:
        return "所选精神锚点在洗牌后位于牌库顶"
    if c in ("BQ036", "JC007", "XG005") and moved("Search", "Deck", "Hand"):
        return "检索对象由牌库入手"
    if c in ("BQ006", "JZ009", "BQ059", "WM085", "XG021", "JZ051"):
        for uid in moved("Search", "Deck", "AreaZone"):
            area = linked("Search", "area").get(uid)
            if area and (c not in ("JZ009", "BQ059") or area == t["Enqueued"]["AreaUid"]):
                return f"检索实际进入 {area}"
        if c == "JZ051":
            for uid in moved("Search", "Deck", "Graveyard"):
                for line in segment(g):
                    if "卡牌死亡" in line and "无名尸体" in line and f"UID: {uid}" in line and "死亡地=" + t["Enqueued"]["AreaUid"] in line:
                        return "无名尸体进场后在本区死亡，已对上同一实例与死亡地区"
    if c in ("JC051", "XG010", "JZ032", "WM086"):
        verb = "ReturnTargetAttachmentFromGraveyard" if c == "WM086" else "Search"
        uids = moved(verb, "Graveyard" if c in ("WM086", "JZ032") else "Deck", "AttachedZone")
        if c == "WM086":
            uids &= {target}
        if c == "JZ032":
            if any(uid in uids and area == e["SourceBefore"]["AreaUid"] for uid, area in linked(verb, "area").items()):
                return "从墓地取出沙漏，结附牺牲来源的原地区"
        elif uids.intersection(linked(verb, "host")):
            return "目标进入附属区且有实际结附位置"
    if (c == "LC013" and target and facts("Predict").get("orderMatched") == 1
            and len(moved("Draw", "Deck", "Hand")) == 1 and source in moved("Seal", "Stack", "SealedZone")
            and linked("Seal", "seal").get(source) == target):
        return "预测顺序已验证，实抓一张，原实例封印在所选黄昏地区"
    if c in ("BQ053", "BQ064", "WM016", "WM039", "WM040", "WM042", "WM058", "WM056"):
        if c in ("WM058", "WM056"):
            removed = changes("RemoveToken", "power" + str(me if c == "WM056" else 3 - me))
            if c == "WM056":
                added = changes("PlaceToken", f"power{me}")
                if (len(added) != 1 or len(removed) != 1 or removed[0][0] != target
                        or added[0][0] != e["SourceBefore"]["AreaUid"] or target == added[0][0]
                        or int(added[0][2] or 0) - int(added[0][1] or 0) != 1
                        or int(removed[0][1] or 0) - int(removed[0][2] or 0) != 1):
                    return ""
                return "指定地区减少一枚本方势力，来源地区增加一枚"
        else:
            mark = "失控标志" if c.startswith("BQ") else "隐秘" if c == "WM016" else "暴露"
            removed = changes("RemoveCounter", "mark:" + mark)
        n = sum(int(a or 0) - int(b or 0) for _, a, b in removed)
        if n > 0 and (c != "BQ064" or len(moved("Draw", "Deck", "Hand")) == n):
            return f"实际移除 {n} 枚标志"
    if c in ("LC010", "LC019", "LC020") and any(uid == target and int(a or 0) > int(b or 0)
                                                 for uid, a, b in changes("RemoveTrauma", "trauma")):
        return "目标创伤下降"
    if c in ("BH031", "BQ067") and facts("Gain").get("coreInPlay") and gained("Gain", "guard"):
        return "核心在场，屏障生效"
    if c == "BQ049" and e["Branch"].endswith(":1") and gained("Gain", "keyword:机动"):
        return "实际授予机动"
    if c == "BQ109":
        if facts("Move").get("coreInPlay") and target in linked("Move", "area").values():
            return "核心移至指定地区"
        if facts("Gain").get("coreInPlay") and gained("Gain", "attribute:防御") and moved("Draw", "Deck", "Hand"):
            return "核心加防并抓牌"
    if c == "XQ030" and moved("ReturnDiedThisTurnToHand", "Graveyard", "Hand"):
        return "本回合死亡对象回手"
    if c in ("BH015", "BQ027", "BQ032", "BQ034", "BQ037") and facts("DrinkBlood").get("bloodAvailable", 0) > 0:
        if gained("DrinkBlood", "blood").intersection(linked("DrinkBlood", "host")):
            return "至少一张鲜血实际结附"
    if c == "BQ010" and t["TargetPlayer"] == 3 - me and moved("Draw", "Deck", "Hand"):
        # 检视请求在结算尾合并，来源是模板号，不能只看当前动作中的选择。
        requests = [x for x in load(Path(g["对局"]))["ChoiceDecisions"] if x["Turn"] == e["Turn"]
                    and x["Kind"] == "InspectCards" and x["Effect"] == e["EffectId"]]
        if len(requests) == 1 and requests[0]["Seat"] == me and not requests[0]["Result"]["Cancelled"] and (
                len(requests[0]["Options"]) == facts("Inspect").get("handCount", 0) > 0):
            return "检视对方手牌，检视窗只下发给发动席，随后抓牌"
    if c == "XQ026" and source in moved("Sacrifice", "AttachedZone", "Graveyard") and target in moved("Destroy", "AreaZone", "Graveyard"):
        return "命名后牺牲通缉令并消灭对应角色"
    if c == "LC002" and any(u == source and a == "1" and not b for u, a, b in changes("Uncover", "covert")):
        return "同一来源由暗藏转为正面"
    return ""


def table(path, rows):
    with path.open("w", encoding="utf-8-sig", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)


def audit(files, original, support, output):
    plan = load(PLAN)
    require(len(plan) == 136, "清单数量不对")
    methods, assembly, suites = fixed(files)
    originals, helpers, (sha, cards) = read_games([original, *support], assembly, plan)
    require(set(originals) == {k for k, v in plan.items() if v["verbs"] and v["group"] != "总部区"
                               or not k.split("|")[1]}, "107 个可调度入口与原局清单不一致")
    detail, games = [], []
    for key, rule in plan.items():
        file, evidence = verify_case(key, rule, methods)
        first = originals.get(key)
        state, signal = original_note(rule, first)
        found = []
        for g in ([first] if first else []) + helpers[key]:
            note = positive(g) if g is not first else ""
            if note:
                found.append(note)
            games.append(dict(任务=key, 类型="原局" if g is first else "配合", 组=Path(g["清单"]).parent.name,
                              种子=g["种子"], 席位=g["席位"], 先手=g["先手"], 命中=g["命中"], 状态=g["状态"],
                              变化=note, 回执=g["回执"], 摘要=g["报告摘要"], 终局=g["终局"], 报告=g["对局"]))
        verdict = {"条件不满足": "合法空操作" if found else "需复核未派发原因",
                   "局部跳过": "合法局部跳过" if found else "需复核局部跳过原因",
                   "未触发": "原局未命中" + ("，配合局已补" if found else "，仅固定核查")}.get(state, "通过")
        detail.append(dict(任务=key, 牌名=rule["card"], 批次=1 if rule["group"] in ("总部区", "场景入口", "未派发") else 2,
                           结论=verdict, 固定正例="通过",
                           范围=rule["group"], 验证内容=rule["check"], 固定核查=evidence, 原局=state, 原局证据=signal,
                           配合局动作旁证=" | ".join(dict.fromkeys(found)), 结算动作=" → ".join(rule["verbs"]),
                           主用例=rule["test"], 补充用例=" | ".join(rule["controls"]), 固定报告=file,
                           原局回执=first["回执"] if first else ""))
    summary = dict(程序集=assembly, 程序集摘要=sha, 卡池摘要=cards, 清单摘要=batch.sha(PLAN.read_bytes()),
                   套件=suites, 用例=len(methods), 固定通过=len(detail), 固定类型=Counter(x["固定核查"] for x in detail),
                   核查范围=Counter(x["范围"] for x in detail), 原局分类=Counter(x["原局"] for x in detail),
                   牌数=len({k.split("|")[0] for k in plan}), 批次=Counter(r["批次"] for r in detail),
                   原局数=len(originals), 配合局数=len(games) - len(originals), 核查结论=Counter(r["结论"] for r in detail),
                   终局=len(games), 原局命中=sum(g["命中"] for g in originals.values()),
                   全部命中分支=len({r["任务"] for r in games if r["命中"]}),
                   配合局动作旁证=Counter(x["范围"] for x in detail if x["配合局动作旁证"]),
                   报告={p.name: batch.sha(p.read_bytes()) for p in files})
    output.mkdir(exist_ok=True, parents=True)
    table(output / "逐项核查.csv", detail)
    table(output / "对局索引.csv", games)
    batch.save(output / "核查汇总.json", summary)
    missing = [r["任务"] for r in detail if (r["范围"] in ("未派发", "部分动作") or r["原局"] == "未触发")
               and not r["配合局动作旁证"]]
    require(not missing, f"缺配合局实效，需重新核对 {missing}")
    require(summary["全部命中分支"] == len(originals), "有可调度的分支从未命中")
    return summary


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--tests", nargs="+", required=True)
    parser.add_argument("--original", required=True, type=Path)
    parser.add_argument("--support", nargs="+", required=True, type=Path)
    parser.add_argument("-o", "--output", required=True, type=Path)
    args = parser.parse_args()
    reports = [Path(p) for pattern in args.tests for p in sorted(glob.glob(pattern))]
    print(audit(reports, args.original, args.support, args.output))
