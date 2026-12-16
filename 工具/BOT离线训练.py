"""使用正式规则做一轮离线配对筛选。只输出实验档案，不写入玩家配置。

python 工具/BOT离线训练.py 工具/bot-training-example.json -o logs/training --jobs 3
python 工具/BOT离线训练.py 工具/bot-training-example.json -o logs/training --resume
python 工具/bot_batch.py --replay logs/training/screen-01/manifest.json -o logs/replay
"""

import argparse
import math
import random
import subprocess
from collections import Counter, defaultdict
from pathlib import Path

from bot_batch import (BAD_DATA, DEFAULT_WEIGHTS, add_options, batch, encode, fingerprint, load, prepare,
                       require, save, schedule, sha)
from BOT强度报告 import summarize

POINTS = {"Win": 1, "Draw": 0.5, "Loss": 0}
WEIGHTS = dict(AssetBias="资产节奏", DrawBias="补牌", InvestigationBias="调查", StrengthBias="战斗",
               PowerBias="势力", ResponseBias="预留响应")
DECISIONS = dict(baseline="保留基线", candidate="留存候选", invalid="异常，暂停筛选", paused="等待续跑")


def generate(plan):
    require(plan["Purpose"] == "training" and
            {**DEFAULT_WEIGHTS, **plan["Subject"].get("Parameters", {})} == DEFAULT_WEIGHTS,
            "首轮训练要求默认零偏移基线")
    ranges = plan["Ranges"]
    require(set(ranges) == set(DEFAULT_WEIGHTS) and all(len(r) == 2 and all(type(v) is int for v in r)
            and r[0] <= 0 <= r[1] for r in ranges.values()), "每项权重都需要包含 0 的整数范围")
    count = plan["CandidateCount"]
    require(type(count) is int and 1 <= count < math.prod(b - a + 1 for a, b in ranges.values()),
            "扰动范围内没有足够的非零候选")
    require(type(plan["SearchSeed"]) is int and not set(plan["Screen"]["Seeds"]) & set(plan["Confirm"]["Seeds"]),
            "需要确定的搜索种子和互不重叠的两组训练种子")
    rng = random.Random(plan["SearchSeed"])
    candidates = []
    used = {encode(DEFAULT_WEIGHTS)}
    while len(candidates) < count:
        weights = {k: rng.randint(*ranges[k]) for k in DEFAULT_WEIGHTS}
        key = encode(weights)
        if key not in used:
            used.add(key)
            candidates.append(dict(ParameterVersion="trial-" + sha(key)[:10], Parameters=weights))
    return candidates


def paired_plan(plan, candidate, stage):
    return dict(Purpose="training", Full=True, Subject=dict(plan["Subject"], Parameters=DEFAULT_WEIGHTS),
                Opponents=plan["Opponents"], Holdout=plan["Holdout"], Candidate=candidate,
                SubjectSeats=[1, 2], FirstPlayers=plan[stage]["FirstPlayers"], Seeds=plan[stage]["Seeds"])


def traces(folder, manifest):
    """仅看受测席，按实际参与打分的支付方案计数。并列最高分集合变化不等于最终动作变化。"""
    versions = {v: dict(Scored=0, Windows=0, TopChanged=0, Weights={
        k: dict(Nonzero=0, Total=0, MaxAbs=0) for k in DEFAULT_WEIGHTS}) for v in ("baseline", "candidate")}
    baselines, decisions = [], defaultdict(set)
    for job, row in zip(manifest["Jobs"], manifest["Rows"], strict=True):
        require(job["Id"] == row["Id"], "回执顺序与清单不一致")
        match = load(folder / row["Report"])
        decisions[job["Pair"]].add(match["DecisionsSha256"])
        seat = job["SubjectSeat"]
        params = job["Input"]["Seats"][seat - 1]["Parameters"]
        if job["Variant"] == "baseline":
            baselines.append([job["Id"], match["ActionsSha256"], match["DecisionsSha256"], match["Result"]])
        counts = versions[job["Variant"]]
        windows = defaultdict(list)
        for trace in match["ScoreTraces"]:
            if trace["Seat"] != seat:
                continue
            counts["Scored"] += 1
            changes = trace["Contributions"]
            require(set(changes) == set(DEFAULT_WEIGHTS) and
                    math.isclose(trace["BaseScore"] + sum(changes.values()), trace["Score"], abs_tol=1e-7),
                    "评分贡献与总分不符")
            for k, value in changes.items():
                require(math.isfinite(value) and math.isclose(value, params[k] * trace["Features"][k], abs_tol=1e-7),
                        f"{k} 与特征乘积不符")
                stats = counts["Weights"][k]
                stats["Nonzero"] += int(value != 0)
                stats["Total"] += value
                stats["MaxAbs"] = max(stats["MaxAbs"], abs(value))
            windows[trace["DecisionIndex"]].append(trace)
        for index, choices in windows.items():
            def leaders(field):
                best = max(t[field] for t in choices)
                return [i for i, t in enumerate(choices) if math.isclose(t[field], best, abs_tol=1e-7)]
            before, after = leaders("BaseScore"), leaders("Score")
            counts["Windows"] += 1
            if before != after:
                counts["TopChanged"] += 1
                if "Example" not in counts:
                    old = next((i for i in before if i not in after), before[0])
                    new = next((i for i in after if i not in before), after[0])
                    counts["Example"] = dict(Report=row["Report"], DecisionIndex=index,
                                             Before=choices[old], After=choices[new])
    require(all(v["Scored"] for v in versions.values()), "缺少受测席评分记录")
    return versions, sha(encode(baselines)), sum(len(v) > 1 for v in decisions.values())


def analyze(folder, manifest, stage):
    result = summarize([folder], "training")
    save(folder / "强度报告.json", result)
    require(not result["Excluded"] and result["ValidPairs"] * 2 == len(manifest["Jobs"]),
            f"缺少有效配对，见 {folder / '强度报告.json'}")
    evidence, reference, changed = traces(folder, manifest)
    by_seat, by_seed = Counter(), Counter()
    gains = []
    for pair in result["Pairs"]:
        delta = POINTS[pair["Candidate"]] - POINTS[pair["Baseline"]]
        by_seat[pair["Seat"]] += delta
        by_seed[pair["Seed"]] += delta
        gains.append(delta)
    stage.update(Totals=result["Totals"], Gain=sum(gains),
                 DecisiveChanges=sum(pair["Baseline"] != pair["Candidate"] for pair in result["Pairs"]), Improved=sum(g > 0 for g in gains),
                 Declined=sum(g < 0 for g in gains), BySeat=dict(by_seat), BySeed=dict(by_seed),
                 BaselineSha256=reference, Scores=evidence, ChangedPairs=changed, Status="complete")


def ranking(stage):
    return (-stage["Gain"], stage["Declined"], sum(abs(v) for v in stage["Parameters"].values()))


def decide(screen, confirm):
    gaps = []
    if screen["Gain"] < 0:
        gaps.append("初筛净分下降")
    if confirm["Gain"] <= 0:
        gaps.append("复筛净分未提高")
    if sum(v > 0 for v in confirm["BySeed"].values()) < 2:
        gaps.append("复筛净分提高的种子不足两个")
    if min(confirm["BySeat"].values()) < 0:
        gaps.append("复筛有席位净分下降")
    if not confirm["ChangedPairs"]:
        gaps.append("复筛无实际决策变化")
    return ("baseline", "，".join(gaps)) if gaps else ("candidate", "两组训练均达到保留条件，仅入档供后续验证")


def publish(out, report):
    save(out / "训练报告.json", report)
    plan = report["Plan"]
    opponents = "、".join(s["Id"] if isinstance(s, dict) else s for s in plan["Opponents"])
    lines = ["# BOT 首轮离线训练", "",
             f"受测方 {plan['Subject']['Id']}，对手 {opponents}，搜索种子 {plan['SearchSeed']}。"
             f"初筛种子 {plan['Screen']['Seeds']}，复筛种子 {plan['Confirm']['Seeds']}。"
             f"已记录 {sum(s['Games'] for s in report['Stages'])}/{report['PlannedGames']} 局。"
             "初筛各版重复运行相同基线，逐版配对比较，未使用留出组。", "",
             f"**{DECISIONS[report['Decision']]}**　{report['Reason']}。未改动玩家配置。", "",
             "胜 1、和 0.5、负 0。初筛按净分降序，再按退步对数、偏移绝对值之和及生成顺序升序。"
             "保留候选要求初筛净分不降，复筛净分提高、至少两个复筛种子有正收益且两席均未退步。", "",
             "| 阶段与清单 | 版本 | 基线胜和负 | 候选胜和负 | 净分变化 | 进步 / 退步 | 取舍 |",
             "| --- | --- | --- | --- | ---: | --- | --- |"]
    complete = []
    for s in report["Stages"]:
        label = f"[{s['Folder']}]({s['Folder']}/manifest.json)"
        if s["Status"] != "complete":
            lines.append(f"| {label} | {s['ParameterVersion']} | — | — | — | — | {s['Status']} |")
            continue
        complete.append(s)
        old, new = (" / ".join(str(s["Totals"][v][k]) for k in POINTS) for v in ("Baseline", "Candidate"))
        lines.append(f"| {label} | {s['ParameterVersion']} | {old} | {new} | {s['Gain']:+g} | "
                     f"{s['Improved']} / {s['Declined']} | {s.get('Reason', '待比较')} |")
    lines += ["", "## 评分记录", "", "每列按受测席实际参与评分的支付方案统计偏移量、非零贡献次数和累计加减分。"
              "最高分集合按规划前同一决策窗口比较，最终行动由对局记录核实。", "",
              "| 权重 | 范围 | 默认 | " + " | ".join(s["Folder"] for s in complete) + " |",
              "| --- | --- | --- |" + " --- |" * max(1, len(complete))]
    for k in DEFAULT_WEIGHTS:
        cells = []
        for s in complete:
            weight = s["Scores"]["candidate"]["Weights"][k]
            cells.append(f"{s['Parameters'][k]:+} / {weight['Nonzero']} / {weight['Total']:+.2f}")
        lines.append(f"| {WEIGHTS[k]} {k} | {plan['Ranges'][k]} | 0 | " + " | ".join(cells) + " |")
    for s in complete:
        stats = s["Scores"]["candidate"]
        lines += ["", f"- [{s['Folder']} 配对结果]({s['Folder']}/强度报告.json)　共 {stats['Scored']} 个评分方案，"
                      f"{stats['TopChanged']}/{stats['Windows']} 个窗口最高分集合变化，"
                      f"{s['ChangedPairs']}/{sum(s['Totals']['Candidate'].values())} 对的实际行动或选择不同。"]
        if "Example" in stats:
            ex = stats["Example"]
            lines[-1] += f"[决策索引 {ex['DecisionIndex']} 的评分样本]({s['Folder']}/{ex['Report']})"
    save(out / "训练报告.md", ("\n".join(lines) + "\n").encode())
    print(report["Decision"], report["Reason"], out / "训练报告.md")
    return report


def train(args, plan):
    out = args.out.resolve()
    record = out / "study.json"
    require(args.resume == record.exists(), "首次训练使用新目录，续跑请指定 --resume")
    trials = generate(plan)
    screen, confirm = (paired_plan(plan, trials[0], phase) for phase in ("Screen", "Confirm"))
    jobs = schedule(screen)
    planned = len(jobs) * len(trials) + len(schedule(confirm))
    engine = prepare(args)
    runtime = fingerprint(jobs, screen)
    study = dict(Version=1, Plan=plan, DefaultWeights=DEFAULT_WEIGHTS, Candidates=trials,
                 PlannedGames=planned, RuntimeSha256=sha(encode(runtime)))
    if args.resume:
        require(load(record) == study, "训练计划、候选、卡组或程序集已变，请另建目录")
    else:
        save(record, study)
    report = dict(study, Stages=[], Decision="paused", Reason="本次预算已用完，待续跑")
    budget = args.budget
    for i in range(len(trials) + 1):
        if budget == 0:
            return publish(out, report)
        final = i == len(trials)
        if final:
            best = min(report["Stages"], key=ranking)
            for s in report["Stages"]:
                s["Reason"] = "进入复筛" if s is best else "初筛排序靠后"
            trial = {k: best[k] for k in ("Parameters", "ParameterVersion")}
        else:
            trial = trials[i]
        folder = out / ("confirm" if final else f"screen-{i + 1:02d}")
        stage = dict(trial, Folder=folder.name, Games=0, Status="paused")
        report["Stages"].append(stage)
        child = argparse.Namespace(**{**vars(args), "out": folder, "engine": engine, "no_build": True,
                                      "resume": args.resume and (folder / "manifest.json").exists(), "budget": budget})
        manifest, _ = batch(child, paired_plan(plan, trial, "Confirm" if final else "Screen"))
        stage["Games"] = len(manifest["Rows"])
        if budget is not None:
            budget -= manifest["Launched"]
        try:
            require(manifest["Runtime"] == runtime, "不同批次的程序集或卡组发生变化")
            require(all(r["OK"] for r in manifest["Rows"]), f"{folder.name} 有异常局，须通过续跑复核")
            if manifest["Remaining"]:
                return publish(out, report)
            analyze(folder, manifest, stage)
            if not final:
                require(stage["BaselineSha256"] == report["Stages"][0]["BaselineSha256"], "初筛基线复现不一致")
        except BAD_DATA as error:
            stage["Status"] = "invalid"
            report.update(Decision="invalid", Reason=str(error))
            return publish(out, report)
    decision, reason = decide(best, stage)
    stage["Reason"] = "保留候选供后续验证" if decision == "candidate" else "保留基线"
    chosen = {} if decision == "baseline" else trial
    report.update(Decision=decision, Reason=reason, RetainedSeat={**screen["Subject"], **chosen})
    return publish(out, report)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("plan", type=Path)
    parser.add_argument("-o", "--out", required=True, type=Path)
    add_options(parser)
    opts = parser.parse_args()
    try:
        raise SystemExit(int(train(opts, load(opts.plan))["Decision"] == "invalid"))
    except (*BAD_DATA, subprocess.SubprocessError) as exc:
        parser.error(str(exc))
