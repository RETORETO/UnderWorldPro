"""名单外卡组的正式规则基线、离线诊断与限额试训。绝不自动评测或发布。

python -B 工具/BOT新卡组试训.py 工具/bot-bell50.json -o logs/player-training/new --jobs 4
"""
import argparse
import re
import subprocess
from collections import Counter, defaultdict
from pathlib import Path

import bot_batch as b
import BOT多轮训练 as multi
from BOT冻结版本 import catalog
from bot_decision_audit import analyze
from BOT策略消融 import BASE as CURVE_BASE, ALL_VARIANTS

STRATEGIES = ("baseline", CURVE_BASE, *ALL_VARIANTS)


def deck_profile(subject):
    path = b.ROOT / b.deck_key(subject["DeckPath"])
    raw = path.read_bytes()
    deck = b.load(path)
    colors, curve, cards = Counter(), Counter(), []
    for item in deck["cards"]:
        n = item["copies"]
        b.require(type(n) is int and n > 0, "张数无效")
        resource = b.ROOT / b.deck_key(item["templatePath"])
        body = resource.read_text(encoding="utf-8-sig").split("[resource]")[-1]
        fields = dict(re.findall(r"^(\w+) = (.+)$", body, re.M))
        color = [int(v) for v in re.findall(r"\d+", fields.get("Colors", ""))]
        for value in set(color):
            colors["棕黄白绿灰紫蓝黑红"[value]] += n
        cost = int(fields.get("Cost", 0))
        curve[cost] += n
        cards.append(dict(Code=resource.stem.split("_")[0], Name=fields["CardName"].strip('"'),
                          Copies=n, Cost=cost, Eye=int(fields.get("Investigation", 0)),
                          WhiteEye=int(fields.get("FirstStrikeInvestigation", 0))))
    return dict(Id=subject["Id"], Name=deck["deckName"], Sha256=b.sha(raw.removeprefix(b"\xef\xbb\xbf")),
                Composition=b.composition(deck), Count=sum(curve.values()), Colors=dict(colors),
                Curve={str(k): v for k, v in sorted(curve.items())}, Cards=cards, Councils=deck["councils"])


def baseline_plan(source, level):
    plan = multi.study_plan(source, True)
    seeds = source["BaselineSeeds"]
    b.require(seeds and len(set(seeds)) == len(seeds) and not set(seeds).intersection(
        plan["Seeds"] + plan["Holdout"]["Seeds"]), "基线种子必须独立且不重复")
    b.require(plan["FirstPlayers"] == [1, 2], "新卡组须交换席位与先手，FirstPlayers 使用 [1, 2]")
    roster = catalog()
    subject = plan["Subject"]
    # 复跑已转入名单的旧试训配置时，牌表必须仍与注册 ID 绑定，不能冒用同名身份。
    if subject["Id"] in roster:
        path = b.ROOT / b.deck_key(subject["DeckPath"])
        b.require(path.is_file() and b.sha(path.read_bytes().removeprefix(b"\xef\xbb\xbf")) == roster[subject["Id"]],
                  "已入名单的试训只能复跑同一份牌表")
    b.require(set(subject) <= {"Id","DeckPath","Name","Archetype","StrategyVersion"}
              and subject.get("StrategyVersion", "baseline") in STRATEGIES,
              "试训卡组须独立注册，使用 DeckPath 指向牌表")
    ids = plan["Opponents"]
    hold = plan["Holdout"]["Opponents"]
    b.require(set(ids + hold) <= set(roster) - {subject["Id"]} and len(set(ids + hold)) == len(ids + hold),
              "训练、留出对手须为不同的内置 ID")
    base = multi.versions(plan)
    profile = dict(subject, Difficulty=level)
    if base["Parameters"] != b.DEFAULT_WEIGHTS:
        profile.update(base)
    return dict(Purpose="regression", Full=True, Subject=profile, SubjectSeats=[1, 2],
                FirstPlayers=plan["FirstPlayers"], Opponents=[dict(Id=x, Difficulty=level) for x in ids], Seeds=seeds)


def ability_windows(match, seat):
    # 一个动作窗口可能有多组目标与支付方式。每种能力在本窗口每层只计一次。
    stages = defaultdict(lambda: defaultdict(set))
    for group, label, key in (("Opportunities", "Offered", "Args"), ("ScoreTraces", "Scored", "Args"),
                              ("ActionDecisions", "Selected", "SelectedArguments")):
        for index, row in enumerate(match[group]):
            if row["Seat"] != seat or row.get("SelectedKind", row.get("Kind")) != "ActivateAbility":
                continue
            i = row.get("DecisionIndex", index)
            stages[row[key][1]][label].add(i)
    return {effect: dict(Offered=len(s["Offered"]), Scored=len(s["Scored"]), Selected=len(s["Selected"]),
                         FirstOpportunity=min(s["Offered"], default=None)) for effect, s in stages.items()}


def diagnose(folder, plan, profile):
    manifest = b.manifest_data(folder / "manifest.json")
    b.require(manifest["Plan"] == plan and manifest["Runtime"] == b.fingerprint(manifest["Jobs"], plan),
              "基线计划、程序集或资源已变化")
    rows = {r["Id"]: r for r in manifest["Rows"]}
    b.require(not manifest["Remaining"] and len(rows) == len(manifest["Jobs"]), "基线不完整")
    games, excluded = [], []
    for job in manifest["Jobs"]:
        uid, seat = job["Id"], job["SubjectSeat"]
        try:
            m = b.verify_receipt(folder, job, manifest, rows[uid])
            b.require(m["FairPlay"] is True and m["HardDeckReorders"] == [0, 0] and
                      m["DeckSha256"][seat-1] == profile["Sha256"] and m["Result"]["Winner"] in (0, 1, 2)
                      and all(c["Replies"] == c["Accepted"] for c in m["Coverage"]["Choices"]),
                      "公平、构筑或回包检查失败")
            result = m["Result"]
            games.append(dict(Id=uid, Seat=seat, First=seat == m["FirstPlayer"], Seed=m["Seed"],
                              Opponent=m["Experiment"]["Seats"][2-seat]["Id"],
                              Outcome="Draw" if not result["Winner"] else "Win" if result["Winner"] == seat else "Loss",
                              Turns=result["Turn"], InvestigationWins=m["EvaluationMetrics"][seat-1]["InvestigationWins"],
                              Abilities=ability_windows(m, seat), **analyze(m, seat)))
        except b.BAD_DATA as error:
            excluded.append(dict(Id=uid, Error=str(error), Input=job["Input"]))
    return dict(Deck=profile, InputSha256=manifest["InputSha256"], Games=games, Excluded=excluded)


def summary(data):
    games = data["Games"]
    names = {row["Code"]: row["Name"] for row in data["Deck"]["Cards"]}
    groups = defaultdict(Counter)
    powers = defaultdict(Counter)
    assets = Counter()
    for game in games:
        for key in ("合计", game["Opponent"], "先手" if game["First"] else "后手"):
            groups[key][game["Outcome"]] += 1
        for effect, row in game["Abilities"].items():
            for step in ("Offered", "Scored", "Selected"):
                powers[effect][step] += int(row[step] > 0)
        assets.update(game["Assets"])
    openings = [tuple(sorted(g["Opening"])) for g in games if g["Opening"] is not None]
    lines = [f'## {len(games)} 局，调度后 {len(set(openings))} 种手牌组合（忽略顺序）', '',
             '| 对照 | 胜 | 平 | 负 |', '|---|---:|---:|---:|']
    for k, row in groups.items():
        lines.append(f'| {k} | {row["Win"]} | {row["Draw"]} | {row["Loss"]} |')
    lines += ['', '各阶段分别按出现过该效果的局数计数，同一局多次出现只计一次。机会记录不保证行动有收益或最终结算。',
              '', '| 主动能力 | 有机会记录 | 进入评分 | 被选择 |','|---|---:|---:|---:|']
    for k, row in sorted(powers.items()):
        lines.append(f'| {names.get(k.split("_")[0], "")} {k} | {row["Offered"]} | {row["Scored"]} | {row["Selected"]} |')
    lines += ['', '调查按印刷图标统计，白眼单列。留场只检查回合交接时的正面牌，不保证实际赢得调查。',
              '', '| 指标 | 命中局 / 可观测局 |','|---|---:|']
    for key, label in (("OpeningEye", "调度后有黑眼"), ("OpeningWhiteEye", "调度后有白眼"),
                       ("T2EyeOffered", "第二回合黑眼正面打出或现身机会"),
                       ("T2EyeSelected", "第二回合选择正面打出黑眼或现身"),
                       ("T2EyeRetained", "第二回合留场黑眼"), ("T2WhiteEyeRetained", "第二回合留场白眼")):
        values = [g["Metrics"][key] for g in games if key in g["Metrics"]]
        if values:
            lines.append(f'| {label} | {sum(values)} / {len(values)} |')
    if "JZ040" in names and "JC042" in names:
        lines += ["", "### 鸣钟关键路线", "",
                  "第二回合先手行动步骤开始时只看受测席的场面和手牌。组件共存仍需检查费用、忠诚及响应。下表按局计。", "",
                  "| 观察项 | 局数 |", "|---|---:|"]
        for k, label in (("T2DiscountPieces", "第二回合有信徒在场且持有灾难使者、祭司或头骨"),
                         ("T2DiscountTargetAsset", "其中起初仅一张后续，本回合将同名牌建为资产"),
                         ("SkullPlayed", "打出头骨"), ("SkullActivated", "选择牺牲头骨"),
                         ("VoodooPlayed", "打出或现身汀巴巴迪"), ("SameAreaObserved", "汀巴巴迪同行尸正面同区"),
                         ("ComboOffered", "记录到用行尸支付的候选"), ("ComboActivated", "选择献祭行尸"),
                         ("RepeatActivations", "同回合同一汀巴巴迪多次发动")):
            lines.append(f'| {label} | {sum(g["Metrics"].get(k, 0)>0 for g in games)} |')
    lines += ['', '| 建为资产的牌 | 总张数 | 涉及局数 |', '|---|---:|---:|']
    for k, count in assets.most_common():
        lines.append(f'| {names.get(k,k)} | {count} | {sum(k in g["Assets"] for g in games)} |')
    return '\n'.join(lines)


def plans(source, level, opening_start, confirm_seeds):
    base = baseline_plan(source, level)
    study = multi.study_plan(source, True)
    parts = {"baseline": base}
    if opening_start is not None:
        seeds = list(range(opening_start, opening_start + 8 * len(base["Opponents"])))
        parts["openings"] = dict(base, Seeds=seeds, OneGamePerSeed=True)
    used = [seed for p in parts.values() for seed in p["Seeds"]] + confirm_seeds
    b.require(len(used) == len(set(used)) and not set(used).intersection(
        study["Seeds"] + study["Holdout"]["Seeds"]), "各阶段种子不得重叠")
    b.require(all(type(seed) is int and 0 <= seed <= 2147483647 for seed in used), "种子无效")
    return parts, study, used


def run(args):
    source = b.load(args.plan)
    if args.strategy:
        source["Unlisted"]["StrategyVersion"] = args.strategy
    if args.compare_only:
        b.require(not args.confirm_seeds, "只做路线对照时不使用复筛种子")
        source["Unlisted"]["StrategyVersion"] = "curve-v1"
    out = args.out.resolve()
    stages, study, diagnostics = plans(source, args.level, args.opening_start, args.confirm_seeds)
    base = stages["baseline"]
    profile = deck_profile(base["Subject"])
    b.require(args.resume or not (out / "baseline/manifest.json").exists(), "使用新目录或 --resume")
    engine = b.prepare(args)
    runtime = b.fingerprint(b.schedule(base), base)
    registration = dict(Deck=profile, Level=args.level, Plan=source, DiagnosticSeeds=diagnostics, Runtime=runtime)
    if args.compare_only:
        registration["CompareOnly"] = True
    multi.immutable(out / "registration.json", registration)
    ledger = b.ROOT / "logs/player-training/bot-history.json"
    remaining = args.budget
    colors = '、'.join(f'{k}色 {v} 张' for k, v in profile["Colors"].items())
    curve = '、'.join(f'{k} 费 {v} 张' for k, v in profile["Curve"].items())
    lines = [f'# {profile["Name"]} · {args.level} 试训', '',
             f'受测策略 {base["Subject"].get("StrategyVersion", "baseline")}。',
             f'主牌 {profile["Count"]} 张，{colors}。{curve}。',
             '基线、扩充起手、训练和复筛分开统计。这些数据均不得作为发布盲测。']

    def execute(name, plan):
        nonlocal remaining
        folder = out / name
        multi.immutable(out / (name + "-plan.json"), plan)
        options = argparse.Namespace(**{**vars(args), "out": folder, "no_build": True,
            "engine": engine, "budget": remaining, "resume": (folder / "manifest.json").exists()})
        manifest, _ = b.batch(options, plan)
        b.require(manifest["Runtime"] == runtime, "跨批次运行环境不一致")
        if remaining is not None:
            remaining -= manifest["Launched"]
        failures = [r for r in manifest["Rows"] if not r["OK"]]
        b.save(folder / "异常.json", failures)
        b.require(not failures, f"{name} 存在异常，检查回执，停止筛选")
        return manifest

    for name, plan in stages.items():
        if remaining == 0:
            return
        manifest = execute(name, plan)
        if manifest["Rows"] and name == "baseline":
            first = b.verify_receipt(out / name, manifest["Jobs"][0], manifest, manifest["Rows"][0])
            owner = b.sha(b.encode([str(out), "diagnostics", diagnostics, runtime]))
            multi.register(ledger, owner, dict(study, Seeds=diagnostics), first, runtime)
        if manifest["Remaining"]:
            return
        data = diagnose(out / name, plan, profile)
        b.save(out / name / "决策诊断.json", data)
        b.require(not data["Excluded"], f"{name} 回执或公平检查失败")
        lines.extend(["", "固定矩阵" if name == "baseline" else "独立种子起手诊断", "", summary(data)])
        b.save(out / "试训.md", ("\n".join(lines) + "\n").encode())
        if args.compare_only:
            import BOT路线对照 as compare
            if remaining == 0:
                return
            control = dict(plan, Subject={k: v for k, v in plan["Subject"].items() if k != "StrategyVersion"})
            if execute(name + "-control", control)["Remaining"]:
                return
            comparison = compare.collect([out / (name + "-control"), out / name])
            b.save(out / name / "路线对照.json", comparison)
            b.save(out / name / "路线对照.md", compare.summary(comparison).encode())
            lines.extend(["", f'[同程序集新旧配对]({name}/路线对照.md)'])
            b.save(out / "试训.md", ("\n".join(lines) + "\n").encode())
    if args.compare_only:
        return
    if remaining == 0:
        return
    training = out / "training"
    options = argparse.Namespace(**{**vars(args), "out": training, "engine": engine, "no_build": True,
        "unlisted": True, "train_only": True, "ledger": ledger, "budget": remaining,
        "resume": (training / "study.json").exists()})
    report = multi.run(options, source)
    b.require(report["Status"] != "invalid", report.get("Error", "训练异常"))
    if report["Status"] != "trained":
        return
    lock = report["Lock"]
    b.require(b.load(training / "study.json")["Runtime"] == runtime and lock["DeckSha256"] == profile["Sha256"],
              "训练锁定版本与基线不一致")
    lines.extend(["", "## 六项权重", "", f'[逐轮结果](training/多轮报告.md)共 {report["Games"]} 局。'])
    if not lock["Trained"]:
        lines.append("训练无晋级，保留原版。")
    else:
        lines.append(f'训练候选 {lock["Trial"]["ParameterVersion"]}，未发布。')
        if args.confirm_seeds and remaining is None:
            confirm = dict(base, Purpose="training", Seeds=args.confirm_seeds, Holdout=study["Holdout"],
                           Subject={**base["Subject"], **lock["Rollback"]}, Candidate=lock["Trial"])
            manifest = execute("confirm", confirm)
            b.require(not manifest["Remaining"], "复筛未完成")
            metrics = multi.evaluate(out / "confirm", manifest, manifest["Rows"][0]["Assembly"], study)
            b.save(out / "confirm/复筛.json", metrics)
            lines.append(f'新种子训练复筛 {metrics["Pairs"]} 对，原版胜率 {metrics["BaselineWinRate"]:.1%}，'
                         f'候选胜率 {metrics["CandidateWinRate"]:.1%}，净积分变化 {metrics["Gain"]:+g}。')
            lines.append(f'负转胜 {metrics["LossToWin"]} 对，胜转负 {metrics["WinToLoss"]} 对。'
                         '复筛沿用训练对手，不能作为独立评测。')
        elif args.confirm_seeds:
            lines.append("复筛待运行。去掉 --budget 后使用 --resume，仍不启动盲测。")
    b.save(out / "试训.md", ("\n".join(lines) + "\n").encode())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("plan", type=Path)
    parser.add_argument("-o", "--out", type=Path, required=True)
    parser.add_argument("--level", choices=multi.LEVELS, default="Hard")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--strategy", choices=STRATEGIES, help="指定贯穿诊断和权重训练的策略版本")
    mode.add_argument("--compare-only", action="store_true", help="只做原策略与 curve-v1 的同程序集开发对照")
    parser.add_argument("--opening-start", type=int, help="每个训练对手额外八局不同种子的起手诊断")
    parser.add_argument("--confirm-seeds", type=int, nargs="+", default=[], help="锁定后使用训练对手和这些新种子复筛")
    b.add_options(parser)
    try:
        run(parser.parse_args())
    except (*b.BAD_DATA, subprocess.SubprocessError) as error:
        parser.error(str(error))
