"""复测 2026-12-15 精简 3A 冻结清单。输出是固定局面核验，不能当成 BOT 自然对战统计。"""
import argparse
import csv
import io
import json
import re
from collections import Counter
from pathlib import Path

import bot_batch as batch
from bot_batch import require
from BOT组合核查 import fixed


DIGEST = "5AFB80AFD29E3EEA00BE42B80CCAC1D5A6E7C2F82AB910D44EADDCCFEFDCD4FD"
SUITE = "BotFrozenInteractionTests"

# 数字仅对上述清单有效。这里只描述用例断言的含义，任何失败、缺号或版本漂移都阻止写出通过报告。
BLOCK = {
    24: "暗藏者移动时仍处于背面，不能使用正面进区能力。",
    29: "检视手牌不触发场上暗藏者的被检视能力。",
    31: "蠕虫原本没有罪犯类别。额外授予类别后单独验证潜伏伤害。",
    42: "秘密计划在附属区，不是枪火谈判的暗藏者候选。",
    46: "封印在秘社上，减防要求角色宿主。",
    54: "创伤落在来源自身，未命中另一张角色。",
    60: "检视手牌与牌库顶不会触发场上的被检视能力。",
    61: "横置的是暗藏者，不能引发敌方角色横置监听。",
    69: "复活食尸鬼不满足式神进场。",
    71: "封印在秘社上，未封印在圣甲虫产业附属上。",
    77: "封印在秘社上，横置或重置要求角色宿主。",
    82: "现身者缺少吸血鬼类别。",
    89: "标志置于秘社，断钢剑只复制宿主标志。另测宿主标志翻倍。",
    91: "检视玩家手牌不触发场上秘密计划的检视监听。",
    93: "蠕虫原本没有罪犯类别。另以 WM064 授予人类罪犯类别后实际打出跑路。",
    108: "整副牌库封印至秘社，不满足角色或附属宿主。",
    113: "现身者缺少吸血鬼类别。",
    115: "装备实际结附于猎手。未满足吸血鬼或忍者宿主。",
    118: "警犬进入任务地区时不是核心角色。",
    133: "封印在实验室上，不满足秘社封印。另用秘社作对照。",
    135: "秘密计划不属于可消灭的暗藏者。",
    139: "墓地行动将自身封印至秘社，幽明生不是宿主。",
    144: "现身者缺少吸血鬼类别。",
    168: "角色回手，消灭槽处理附属，保护角色不产生死亡磨牌。",
    176: "XQ017 是人类，不能指定为非人类目标。保护前后均拒绝。",
    189: "潜伏后再移动，不触发正面进区能力。闪烁对照使旧目标失效。",
    196: "回手角色与被消灭的附属分属两个槽，角色未死亡。",
}

SPECIAL = {
    2: "正常回场与出墓再入墓各产生一个行尸，旧版本不可复活新对象。",
    3: "角色回场，目标支付费用阻止后续夺取。",
    9: "圣甲虫产业附属进入秘社后，实验室封印灵体，牌库底一张置入手中。",
    14: "换核后按宣告快照调用原核心两次，分别牺牲并取得隐秘。",
    22: "饮血实际结附，敌方进入付费防止弃牌流程。",
    35: "仅结附不触发物种管控中心。角色进场已入栈后再结附，死亡磨二。",
    57: "换核后保留原快照，核对两次名誉支付和两次抓牌。",
    62: "全部潜伏后蠕虫能力触发，同区无其他正面角色可伤害。",
    100: "先有行尸实例可供命名，横置研究生成行尸，通缉令牺牲并消灭新实例。",
    146: "饮血实际结附，敌方进入付费防止弃牌流程。",
    153: "闪烁重新进场，失去原附属，新的进场触发仍可消灭角色。",
    158: "卡文明示伤害不能被防止，防伤对照仍造成伤害与追加创伤。",
    169: "地区拥有足够时间标志，闪烁后仍受清场并死亡转变。",
    171: "两个已有角色加一个行尸能支付，终止后仅两个，无法支付。",
    172: "另以 JC060 赋予魔法领域，比较推进五清场与附属保护。",
    180: "实际通缉命名后比较有无保护时的死亡与移除休整标志。",
    185: "闪烁导致再次进场，依旧触发管控中心。死亡找回无名尸体。",
    187: "一个祭品只够第一次调用。高费弃牌可完整终止，低费弃牌不能。",
    193: "宿主死亡复活横置引发闪烁。先闪烁移走附属无法触发复活。",
}

LOOPS = {
    201: ("资源受限", "第二张战栗凶灵进场，唯一的精神锚点已洗回，下一具尸体留墓。"),
    202: ("单次回接", "锚点可接回另一张毒药专家。第二次对抗后，墓地中的毒药专家是学者，无法继续互拉。"),
    203: ("可重复", "三次展示相位转化师，毒药专家四次对抗复活四个目标。仅两份黄忠诚时没有闪烁。"),
    204: ("单次回接", "十字架只复活一次，第二轮进场牺牲后不再复活。"),
    205: ("单次回接", "先复活猫触发对抗。猫只进场一次，后续转入第 203 组，共闪烁三次。两黄时中断。"),
    206: ("资源受限", "牺牲宿主后解封另一张战栗凶灵，原锚点与附属已消耗。"),
    207: ("资源受限", "牺牲三份得到一个梦魇，骨根已经离墓。"),
    208: ("可重复", "对手萨迪金使我方再次牺牲，夷灭者再次发动。双方消耗角色和支付资源。"),
    209: ("前置阻断", "薇儿丹迪自身离场才清本区。被消灭的角色不属于牺牲。"),
    210: ("可重复", "双方各一份，首次抓牌后互相跟抓六次，再主动放弃。对方有暴露时不跟抓。"),
    211: ("单次回接", "屠夫被牺牲后复活消灭低费角色，再触发萨迪金。第二次牺牲没有十字架。"),
    212: ("前置阻断", "哲人石令角色复活，原标志清空，场上没有可再次牺牲的同区角色。"),
    213: ("资源受限", "无名尸体回手与骨根离墓共产两名行尸。未补回三份祭品。"),
    214: ("前置阻断", "复活横置的是己方角色，无法再次启动要求敌方横置的能力。"),
    215: ("资源受限", "敌方牺牲后只生成一个梦魇，不足三份。"),
    216: ("资源受限", "解封生成邪教徒，可付一次降费。原宿主与附属均已离场。"),
    217: ("资源受限", "牺牲灵体并封印后产生一个梦魇，骨根已在场，未补齐祭品。"),
    218: ("前置阻断", "梦境进场可将目标牌封印在秘社上，缺少横置所需的角色宿主。"),
    219: ("前置阻断", "被闪烁的法师不触发式神进场。另让式神进场封印到己方宿主，不触发敌方横置。"),
    220: ("资源受限", "己方牺牲、敌方离场清场与两次反向牺牲可连锁，萨迪金本身被清除。"),
}

EXPECTED = {
    "一次性降费": "检查原价、指定牌的折扣与消费后恢复。",
    "离墓": "核对真实离墓、目的区和尸舞产生的行尸数。",
    "重新进场": "核对角色重新进场并检查后续能力。",
    "死亡": "核对离场与死亡后续。",
    "堆叠终止": "实际打出并入栈，对照不响应与终止后的目标状态。",
    "对抗获胜": "核对对抗与胜后触发。",
    "其他进场": "核对符合前置的进场与旁观触发。",
    "指示物支付": "少一份不能启动。补入新生成的实例后支付，核对移出与结算。",
    "封印其他": "核对封印落点与监听。",
    "对抗结束": "核对展示和对抗结束后的监听。",
    "消灭": "消灭暗藏者并检查其被消灭时的触发。",
    "入墓": "核对入墓后的触发与去向。",
    "受伤": "核对伤害量与后续创伤或致死结果。",
    "核心调用": "核对实际调用的核心、牺牲或目标与收益。",
    "封印自身": "核对封印落点与监听。",
    "首次对抗": "首次展示牌被封印，同回合第二次回到牌库。",
    "牌库入墓": "核对同批磨牌、后续弃牌和抓牌触发次数。",
    "离场": "核对离场后的标志、附属回收或封印。",
    "现身": "核对现身与自身的触发。",
    "其他现身": "核对吸血鬼现身与旁观触发。",
    "弃牌": "核对弃牌触发和结算去向。",
    "结附": "核对宿主、附属和抓弃牌结果。",
    "创伤": "创伤后触发，手牌实际增加两张。",
    "移动": "核对换区与目的地的实际触发。",
    "其他移动": "核对换区与追踪锁定或任务奖励。",
    "调用监听": "逐次核对发动核心、支付名誉及抓牌。",
    "放标志": "核对放标志的目标和后续收益。",
    "抓牌": "核对手牌净增与抓牌监听。",
    "检视": "核对检视实际命中场上的暗藏者。",
    "横置": "核对首次横置触发闪烁，重复横置不再触发。",
    "暗藏": "核对潜伏与同区伤害。",
    "保护": "对照正常离场与获得保护后的存活及死亡触发。",
    "闪烁": "对照闪烁前后的目标版本和结算。",
    "防伤": "对照伤害值与防止后不再触发的伤害后续。",
    "终止": "实际打出并终止，对照无响应时的后续和终止后的状态。",
}


def scope(path):
    raw = path.read_bytes()
    require(batch.sha(raw) == DIGEST, "需要 2026-12-15 原始冻结清单 CSV，不能以新扫描替换")
    rows = list(csv.DictReader(io.StringIO(raw.decode("utf-8-sig"))))
    cases = {}
    code = (batch.ROOT / "Script/Tests" / (SUITE + ".Cases.cs")).read_text(encoding="utf-8-sig")
    for i, row in enumerate(rows, 1):
        ids = row["牌号"].split(" × ")
        name = f"TestFrozen{i:03d}_" + "_".join(ids)
        effects = re.findall(r"/(\w+)#(\d+)", row["关系路径"])
        require(len(effects) >= 2 and int(row["序号"]) == i, name + " 缺少关系或编号错位")
        args = [i, *(ids + ["-", "-"])[:3], effects[0][0], int(effects[0][1]), effects[1][0],
                effects[2][0] if row["类型"] == "三卡" else ""]
        match = re.search(r"void " + name + r"\(\) => new Trial\((.*?)\)\.(Run|Loop)\(\);", code)
        require(match and json.loads("[" + match[1] + "]") == args and
                (match[2] == "Loop") == (i in LOOPS), name + " 与清单的牌号、模式或效果不符")
        cases[name] = row
    require(len(cases) == 220 and Counter(r["类型"] for r in rows) == {"双卡": 150, "三卡": 50, "循环": 20},
            "清单不完整")
    return cases


def verify_trace(n, traces):
    # 问题复现点与重复链另查引擎轨迹。触发收集、未完成和真正成功执行分开计。
    def completed(prefix, verb):
        return [t for t in traces if t["effect"].startswith(prefix) and t.get("outcome") == "Succeeded"
                and verb in t["verbs"]]

    if n in (9, 133):
        require(len(completed("BQ076_", "Seal")) == 1, "附属进场未引发实际封印")
    if n in (35, 153):
        entered = [t for t in traces if t["kind"] == "Collected" and t["effect"].startswith("BH033_")]
        require(len(entered) == (1 if n == 35 else 3), "物种管控中心收集了错误的进场者")
    if n == 93:
        require(any(t["kind"] == "EventToGraveyard" for t in completed("WM062_", "Latent")),
                "缺少跑路的真实出牌证据")
    if n in (209, 212, 220):
        require(len(completed("CQ013_3_", "Destroy")) == 1, "薇儿丹迪自身离场应只清场一次")
    if n == 202:
        chain = [t for t in traces if t.get("outcome") and t["effect"].startswith(("BQ082_2_", "BQ084_3_"))]
        require([(t["effect"][:7], t["outcome"]) for t in chain] ==
                [("BQ082_2", "Succeeded"), ("BQ084_3", "Succeeded"), ("BQ082_2", "Incomplete")]
                and chain[0]["source"] != chain[2]["source"] and "PutToArea" in chain[1]["verbs"]
                and all(t["verbs"] == ["SecretDuel", "MoveToZone"] for t in chain[::2]),
                "精神锚点须接回另一张毒药专家，第二次对抗仍执行但不可复活学者")
    if n in (203, 205):
        require(len(completed("WM004_1_", "Flicker")) == 3 and
                len(completed("BQ082_2_", "SecretDuel")) == 5, "闪烁三次与两黄对照不一致")
    if n == 208:
        require(all(len(completed(p, "SacrificeChoice")) == 2 for p in ("BQ044_1_", "BQ086_2_")),
                "未观察到两轮牺牲")
    if n == 210:
        require([t["seat"] for t in completed("WM006_4_", "Draw")] == [2, 1] * 3, "跟抓席位或次数不符")


def verify(cases, report):
    methods = next(s["methods"] for s in report["suites"] if s["name"] == SUITE)
    require(len(methods) == len(cases) and {t["name"] for t in methods} == cases.keys(), "引擎用例与清单不一致")
    results = []
    for case in sorted(methods, key=lambda entry: entry["name"]):
        name = case["name"]
        row = cases[name]
        n = int(row["序号"])
        traces = case.get("effectTraces", [])
        require(case["status"] == "passed" and (traces or n in (42, 135)), name + " 未通过或缺轨迹")
        verify_trace(n, traces)
        kind = row["机制"].split("·")[0]
        if n in LOOPS:
            label, note = LOOPS[n]
        elif n in BLOCK:
            label, note = "前置或对象不符", BLOCK[n]
        elif n in (3, 22, 62, 146):
            label, note = "触发后受限", SPECIAL[n]
        else:
            label = "干扰对照" if n > 150 else "效果核对"
            note = SPECIAL.get(n) or EXPECTED[kind]
        if kind in ("终止", "堆叠终止"):
            first = row["关系路径"].split("/")[1].split("#")[0]
            outcomes = [t.get("outcome") for t in traces if t["effect"] == first]
            require(outcomes.count("Terminated") == 1 and any(r in ("Succeeded", "Incomplete") for r in outcomes),
                    name + " 缺终止或正常结算")
            if "BH002" in name:
                require(any(t["effect"].startswith("BH002_") and t.get("outcome") == "Skipped"
                            for t in traces), name + " 缺低费弃牌对照")
        # 次数含正反例和布置，按实际动作汇总，不能换算为出牌数或连招出现率。
        verbs = Counter(f"{t['effect']}.{v}" for t in traces for v in t["verbs"])
        counts = Counter(t["kind"] for t in traces)
        results.append(dict(序号=n, 类型=row["类型"], 牌号=row["牌号"], 牌名=row["牌名"], 机制=row["机制"],
                            分类=label, 核对结果=note, 用例=name, 结算直测=counts["Direct"],
                            触发结算=counts["Trigger"], 事务结算=counts["EventToGraveyard"],
                            动作含布置及对照=" | ".join(f"{key} × {num}" for key, num in sorted(verbs.items())),
                            原关系=row["关系路径"]))
    return results

def write_csv(path, rows):
    with path.open("w", newline="", encoding="utf-8-sig") as stream:
        dest = csv.DictWriter(stream, fieldnames=rows[0])
        dest.writeheader()
        dest.writerows(rows)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("list", type=Path, help="原始 冻结清单.csv")
    parser.add_argument("report", type=Path, help="包含新旧三个套件的 --effect-trace 报告")
    parser.add_argument("-o", "--out", type=Path, required=True)
    args = parser.parse_args()
    cases = scope(args.list)
    report = batch.load(args.report)
    require(report["ok"] and report["status"] == "completed" and not any(report[k] for k in
            ("engineErrors", "casesFailed", "casesKnownFailed", "crashedSuites")), "引擎报告未通过")
    rows = verify(cases, report)
    old, known = fixed(report)
    require(len(old) == 99 and len(known) == 12, "原有固定组合数量不符")
    out = args.out
    out.mkdir(exist_ok=False, parents=True)
    write_csv(out / "逐项核验.csv", rows)
    write_csv(out / "潜在循环.csv", [r for r in rows if r["类型"] == "循环"])
    write_csv(out / "已有组合.csv", old)
    write_csv(out / "已有循环.csv", known)
    stats = {kind: dict(Counter(r["分类"] for r in rows if r["类型"] == kind))
             for kind in ("双卡", "三卡", "循环")}
    meta = dict(程序集=report["assemblyId"], 原清单摘要=DIGEST, 报告摘要=batch.sha(args.report.read_bytes()),
                固定清单=len(rows), 分类=stats, 已有组合=len(old), 已有循环=len(known),
                含直测=sum(bool(r["结算直测"]) for r in rows),
                报告总通过=report["casesPassed"], 引擎错误=report["engineErrors"])
    batch.save(out / "核验摘要.json", meta)
    print(json.dumps(meta, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
