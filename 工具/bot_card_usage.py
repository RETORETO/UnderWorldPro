"""仅消费全池核查通过、按输入去重后的对局。打出、特殊入口和十问各自记账。"""
from collections import Counter, defaultdict

import bot_batch as b


def classify(rows, problems, prep=""):
    """按最远到达阶段归因，低阶段的窗口再多也不能覆盖已有的候选证据。"""
    if problems:
        return "对局异常待定位", "先按回执复现，区分提交方、协作方和引擎问题"
    if not rows:
        return "未实测", "调度专项任务"
    if not any(x["阶段"]["入组"] for x in rows):
        return "构筑缺牌", "核查牌表与房间过滤"
    if any(x["阶段"]["提交"] for x in rows):
        return "提交后未受理", "核对裁决和检查点未回执"
    if any(x["阶段"]["候选"] for x in rows):
        return "有候选未提交", "核对选择策略、模式和窗口"
    if any(x["阶段"]["机会"] for x in rows):
        return "有机会未生成候选", "复核投影和候选筛选"
    if not any(x["阶段"]["入手"] for x in rows) and all("|Hand|" in x["任务"] for x in rows):
        return "未入手", "换席、换种子并核对起手"
    for field, reason, advice in (
            ("NoTarget", "缺合法目标", "补宿主、目标或协作方"),
            ("Unaffordable", "费用不足", "补费用来源并延长准备时间"),
            ("NeedsValidation", "额外前置待确认", "核对额外费用和模式")):
        if any(x["证据"].get(field, 0) for x in rows):
            return reason, advice
    if prep:
        return "构筑配合待核对", prep
    return "规则窗口或前置未满足", "检查忠诚、所在区和时机，不能据此认定规则错误"


def branch_diagnostics(tasks, runs, errors, preparation):
    """失败局即使同任务后来成功也保留。明细与逐牌补打分别统计。"""
    by_task, failed = defaultdict(list), defaultdict(list)
    for row in runs:
        by_task[row["任务"]].append(row)
    for error in errors:
        failed[error["任务"]].append(error)
    result = []
    for key in sorted(set(by_task) | set(failed)):
        t, rows, issues = tasks[key], by_task[key], failed[key]
        if not issues and any(r["命中"] for r in rows):
            continue
        code = t["Code"]
        entry = t["Branch"].split(":")[0]
        problem = issues[0] if issues else {}
        prep = preparation.get(code, "")
        # 归因和复现要指向同一条证据。优先留下异常输入，再按最远阶段及是否走完终局选择。
        def progress(row):
            return tuple(bool(row["阶段"].get(s)) for s in
                         ("入栈", "受理", "提交", "候选", "机会", "入手", "入组")) + (
                             bool(row.get("同席同效果结算")), bool(row.get("终局")))
        example = problem or max(rows, key=progress)
        nearby = sum(r.get("同席同效果结算", 0) for r in rows)
        outcomes = Counter(r.get("证据", {}).get("MatchedOutcome") or "无返回"
                           for r in rows if r["阶段"].get("入栈"))
        if issues:
            if problem.get("终局状态") in ("invariant-failed", "engine-exception", "assertion-failed"):
                reason, advice = "规则或引擎异常待复核", "重放并对照首个不变量、断言或异常堆栈"
            elif problem.get("拒绝"):
                reason, advice = "服务端拒绝待复核", "对照实际提交席、投影报价与服务端门禁"
            else:
                reason, advice = "运行或证据异常", "单局隔离，检查日志和回执"
        elif any(r["阶段"]["入栈"] for r in rows):
            reason, advice = "已入栈未完成", "检查响应、取消、失效目标与检查点"
            if set(outcomes) == {"Skipped"}:
                advice = "核对结算时的前置条件、目标和跳过原因"
            elif set(outcomes) == {"Incomplete"}:
                advice = "核对分步结算、支付、选择或响应是否结束"
        elif entry == "trigger":
            if nearby:
                reason, advice = "同效果有结算但来源未对应", "核对触发前后区域变化、实例和模式，不能直接记作命中"
            elif not any(r["阶段"]["入手"] for r in rows) and t["Kind"] == "main":
                reason, advice = "未观察到入手或触发", "核对进入对应来源区的途径"
            else:
                reason, advice = "触发条件或来源未匹配", "核对来源区变化和实际触发时机"
        elif any(r["阶段"]["受理"] for r in rows):
            reason, advice = "受理后未命中分支", "核对模式、实际结算与来源"
        elif entry == "forbidden":
            reason, advice = "禁止打出门禁待验证", "复核手牌可见性、门禁与未提交证据"
        else:
            reason, advice = classify(rows, issues, prep)
        result.append(dict(牌号=code, 牌名=t["Name"], 任务=key, 有效局=len(rows), 异常局=len(issues),
                           反复未命中=int(len(rows) + len(issues) >= 2 and not any(r["命中"] for r in rows)),
                           归因=reason, 建议=advice, 完整终局=sum(bool(r.get("终局")) for r in rows),
                           结算回报=" | ".join(f"{key} × {n}" for key, n in sorted(outcomes.items())),
                           同席同牌结算=sum(r.get("同席同牌结算", 0) for r in rows), 同席同效果结算=nearby,
                           构筑配合提示=prep, 首差异=problem.get("首差异", ""), 复现回执=example["回执"],
                           复现标识=example.get("标识", ""), 复现种子=example.get("种子", ""),
                           复现席位=example.get("席位", ""), 复现先手=example.get("先手", "")))
    return sorted(result, key=lambda r: (-r["异常局"], -r["反复未命中"], r["任务"]))


class Usage:
    def __init__(self, scan):
        self.cards = scan["Cards"] + scan["Forms"]
        self.forms = {c["Uid"]: c["Original"] for c in scan["Forms"]}
        self.grave_only = {c["Uid"] for c in self.cards if c["PlayFromGraveyardOnly"]}
        self.prep = {code: " | ".join(d.get("PreparationGaps", []))
                     for d in scan["Plan"]["Decks"] for code in d["Targets"]}
        self.total = defaultdict(Counter)
        self.proof = {}

    def record(self, match, token):
        totals = defaultdict(Counter)
        coverage = match["Coverage"]
        for c in coverage["Cards"]:
            totals[c["TemplateUid"]]["入场"] += c["FieldEntries"]
        for action in coverage["Actions"]:
            uid, n = action["TemplateUid"], action["Accepted"]
            if not uid or not n:
                continue
            totals[uid][action["Kind"]] += n
            if action["Kind"] == "PlayCard":
                b.require(uid not in self.grave_only or action["SourceZone"] == "Graveyard",
                          "仅可从墓地打出的卡牌来源不符 " + uid)
                totals[uid]["打出局数"] = 1
                totals[uid][action["SourceZone"] + "打出"] += n
        for effect in coverage["Effects"]:
            uid = effect["TemplateUid"]
            totals[uid]["结算"] += effect["Completed"]
            totals[uid]["派发"] += sum(a["Dispatched"] for a in effect["Actions"])
            if effect["EffectId"] in ("XQ019_1_HandActionPlaceInAreaOne", "XQ035_2_GraveyardActionSealThenReturn",
                                     "Keyword_传闻", "WM089_2_Famous", "TK011_4_WinAreaGainRenown"):
                totals[uid][effect["EffectId"]] += effect["Completed"]
        for event in match["Exploration"].get("Transformations", []):
            uid = event["Face"]
            # 秘社也能转变。只有扫描登记的玩家牌原面与对应换面能记到这个分母。
            if uid not in self.forms:
                continue
            b.require(event["Instance"] and event["Original"].split("_")[0] == self.forms[uid] and
                      event["Seat"] in (1, 2) and event["Turn"] >= 0, "转变来源与牌面不符")
            totals[uid]["转变"] += 1
        for uid, row in totals.items():
            self.total[uid].update(row)
            for field, n in row.items():
                if n:
                    self.proof.setdefault((uid, field), token)

    @staticmethod
    def route(card):
        if card["Normal"] or card["PlayFromGraveyardOnly"]:
            return "打出", "PlayCard"
        if card["Kind"] == "form":
            return "原牌换面", "转变"
        if card["Hidden"]:
            return "暗藏并观察现身", "RevealCovert"
        if card["Code"] == "TK007":
            return "先手平局裁定", None
        if card["Kind"] == "token" and card["Code"] != "TK011":
            return "衍生物入场", "入场"
        return {
            "WM089": ("墓地传闻", "Keyword_传闻"),
            "XQ019": ("手牌发动", "XQ019_1_HandActionPlaceInAreaOne"),
            "XQ035": ("墓地发动", "XQ035_2_GraveyardActionSealThenReturn"),
            "TK011": ("核心区触发", "TK011_4_WinAreaGainRenown"),
        }.get(card["Code"], ("待定义特殊入口", None))

    def report(self, runs, errors, tasks, scenarios):
        by_code, failed = defaultdict(list), defaultdict(list)
        for collection, mapping in ((runs, by_code), (errors, failed)):
            for r in collection:
                t = tasks[r["任务"]]
                if t["Branch"] == "play" and not t["Effect"]:
                    mapping[t["Code"]].append(r)
        rows, retry, special = [], [], []
        for c in self.cards:
            code, uid = c["Code"], c["Uid"]
            totals = self.total[uid]
            name, field = self.route(c)
            trial = by_code[code]
            count = totals[field] if field else 0
            ok = count > 0 and (not c["Hidden"] or totals["DeployCovert"] > 0)
            state, advice = ("已观察", "") if ok else ("特殊入口未命中", "按产生规则补测")
            if code == "TK007":
                state = "固定场景通过" if scenarios.get("SCN-TK007-TIE-BREAK", {}).get("passed") else "待验证先手平局裁定"
                advice = "系统标志不计为实战卡牌"
            elif field == "PlayCard" and not ok:
                state, advice = classify(trial, failed[code], self.prep.get(code))
                zone = "CoreZone" if c["Kind"] == "core" else "Graveyard" if c["PlayFromGraveyardOnly"] else "Hand"
                key = f"{code}||{zone}|play"
                if key in tasks and not tasks[key]["Block"]:
                    retry.append(dict(Key=key))
            row = dict(牌号=code, 牌名=c["Name"], 类型=c["Kind"], 入口=name, 状态=state,
                       打出次数=totals["PlayCard"], 打出局数=totals["打出局数"], 手牌打出=totals["Hand打出"],
                       墓地打出=totals["Graveyard打出"], 核心打出=totals["CoreZone打出"],
                       资产区打出=totals["AssetZone打出"], 封印区打出=totals["SealedZone打出"],
                       其他来源打出=totals["PlayCard"] - sum(totals[z + "打出"] for z in
                            ("Hand", "Graveyard", "CoreZone", "AssetZone", "SealedZone")),
                       建立资产=totals["EstablishAsset"],
                       暗藏=totals["DeployCovert"], 现身=totals["RevealCovert"], 入场=totals["入场"],
                       换面=totals["转变"], 入口次数=count, 派发=totals["派发"], 结算=totals["结算"],
                       直接打出专项局=len(trial), 专项异常局=len(failed[code]),
                       无目标窗口=sum(x["证据"].get("NoTarget", 0) for x in trial),
                       费用不足窗口=sum(x["证据"].get("Unaffordable", 0) for x in trial),
                       首次入口对局=self.proof.get((uid, field), ""), 建议=advice)
            rows.append(row)
            if field != "PlayCard":
                special.append(row)
        plays = [r for r in rows if r["入口"] == "打出"]
        summary = dict(可打出=len(plays), 已打出=sum(bool(r["打出次数"]) for r in plays),
                       打出总次数=sum(r["打出次数"] for r in plays),
                       未打出归因=Counter(r["状态"] for r in plays if not r["打出次数"]),
                       特殊入口状态=Counter(r["状态"] for r in special))
        diagnostics = branch_diagnostics(tasks, runs, errors, self.prep)
        summary.update(分支归因=Counter(x["归因"] for x in diagnostics),
                       反复未命中分支=sum(x["反复未命中"] for x in diagnostics))
        return dict(汇总=summary, 逐牌=rows, 特殊入口=special, 待补打出=retry, 分支归因=diagnostics)
