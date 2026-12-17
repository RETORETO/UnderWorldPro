"""多轮训练、锁定候选、分档配对评测。固定用例和对战均需当前程序集。

python -B 工具/BOT多轮训练.py 工具/bot-multi-example.json -o logs/multi --jobs 4
python -B 工具/BOT多轮训练.py 工具/bot-multi-example.json --unlisted --train-only -o logs/neutral
python -B 工具/BOT多轮训练.py 工具/bot-multi-example.json --unlisted --resume -o logs/neutral
python -B 工具/bot_batch.py --replay logs/neutral/round-01/manifest.json -o logs/neutral-replay
"""

import argparse
import math
import random
import subprocess
import time
from collections import defaultdict
from pathlib import Path
from statistics import mean

from bot_batch import (BAD_DATA, DEFAULT_WEIGHTS, add_options, batch, deck_key, encode, fingerprint, load,
                       prepare, require, run_suite, save, schedule, seat, sha)
from BOT强度报告 import summarize
from BOT离线训练 import POINTS, traces

LEVELS = ("Normal", "Medium", "Hard")
CHECKS = {"seat-isolation", "priority", "legal-actions", "score-contributions", "private-view",
          "reserve-and-combo", "reset-baseline"}


def fixed_gate(folder, engine, timeout, runtime, subject, proposal):
    entry = folder / "gate-input.json"
    result = folder / "gate-input.json.result.json"
    runner = folder / "gate-runner.json"
    receipt = folder / "gate.json"
    data = dict(Subject=subject, Candidate={**subject, **proposal})
    if not receipt.exists():
        save(entry, data)
        result.unlink(missing_ok=True)
        _, _, ok = run_suite(engine, runner.with_suffix(""), ["--only=BotTrainingGateTests",
                             f"--bot-gate={entry}"], timeout)
        require(ok, f"固定套件失败，见 {runner}")
    require(entry.read_bytes() == encode(data), "固定局面输入与本轮参数不符")
    evidence, suite = load(result), load(runner)
    require(suite["ok"] is True and suite["status"] == "completed" and
            any(s["name"] == "BotTrainingGateTests" and s["status"] == "ok" for s in suite["suites"])
            and evidence["Assembly"] == suite["assemblyId"] and
            evidence["AssemblySha256"] == runtime["AssemblySha256"] and
            evidence["InputSha256"] == sha(encode(data)), "固定套件程序集或参数摘要异常")
    checks = evidence["Checks"]
    require(CHECKS <= {r["Name"] for r in checks} and all(r["Passed"] is True for r in checks), "固定检查缺失或退化")
    digest = dict(Input=evidence["InputSha256"], Result=sha(encode(evidence)), Runner=sha(encode(suite)))
    require(not receipt.exists() or digest == load(receipt), "固定套件回执被更换")
    save(receipt, digest)
    return evidence["Assembly"]


def p95(samples):
    require(samples and all(math.isfinite(x) and x >= 0 for x in samples), "缺少有效决策耗时")
    return sorted(samples)[math.ceil(len(samples) * .95) - 1]


def stats(entries):
    pairs = [p for p, _, _ in entries]
    wins = [sum(p[v] == "Win" for p in pairs) for v in ("Baseline", "Candidate")]
    return dict(Pairs=len(pairs), BaselineWinRate=wins[0] / len(pairs), CandidateWinRate=wins[1] / len(pairs),
                Delta=(wins[1] - wins[0]) / len(pairs),
                LossToWin=sum(p["Baseline"] == "Loss" and p["Candidate"] == "Win" for p in pairs),
                WinToLoss=sum(p["Baseline"] == "Win" and p["Candidate"] == "Loss" for p in pairs),
                Draws=[sum(p[v] == "Draw" for p in pairs) for v in ("Baseline", "Candidate")],
                Gain=sum(POINTS[p["Candidate"]] - POINTS[p["Baseline"]] for p in pairs),
                P95Ms=[p95([x for e in entries for x in e[i]]) for i in (1, 2)])


def uncertainty(entries, key):
    groups = defaultdict(list)
    for e in entries:
        groups[str(e[0][key])].append(e)
    deltas = {k: stats(v)["Delta"] for k, v in groups.items()}
    # 配对和换席样本随所属对手或种子整体重采样，避免把同局条件的复用看作独立样本。
    rng = random.Random(71)
    values = list(deltas.values())
    draws = sorted(mean(rng.choices(values, k=len(values))) for _ in range(1000))
    return dict(Deltas=deltas, Interval95=[draws[24], draws[974]])


def evaluate(folder, manifest, assembly, plan):
    result = summarize([folder], manifest["Plan"]["Purpose"])
    save(folder / "强度报告.json", result)
    require(not result["Excluded"] and result["ValidPairs"] * 2 == len(manifest["Jobs"]),
            f"{folder.name} 存在异常或缺少完整配对")
    rows = {r["Id"]: r for r in manifest["Rows"]}
    entries, groups = [], defaultdict(list)
    for i, pair in enumerate(result["Pairs"]):
        samples = []
        for job in manifest["Jobs"][2*i:2*i+2]:
            row = rows[job["Id"]]
            require(row["Assembly"] == assembly and job["Pair"] == pair["Pair"], "固定套件或配对版本不一致")
            timing = next(t for t in row["Timing"] if t["Seat"] == pair["Seat"])
            raw = timing["SamplesMs"]
            require(len(raw) == timing["Count"] and math.isclose(p95(raw), timing["P95Ms"], abs_tol=1e-6),
                    "原始计时与宿主统计不符")
            samples.append(raw)
        entries.append((pair, *samples))
        turn = "先手" if pair["Seat"] == pair["FirstPlayer"] else "后手"
        groups[pair["Opponent"] + "/" + turn].append(entries[-1])
    total = stats(entries)
    old, new = total["P95Ms"]
    total.update(PerformanceOK=new <= max(old * plan["MaxP95Ratio"], old + plan["P95ToleranceMs"]),
                 ByMatchup={k: stats(g) for k, g in groups.items()},
                 BySeed=uncertainty(entries, "Seed"), ByOpponent=uncertainty(entries, "Opponent"))
    return total


def selection(metrics, trained):
    reasons = []
    if not trained:
        reasons.append("候选训练收益未达标")
    if not metrics["PerformanceOK"]:
        reasons.append("决策耗时退化")
    if metrics["Gain"] <= 0 or metrics["Delta"] <= 0:
        reasons.append("胜率或积分未提升")
    for field, label in (("BySeed", "种子"), ("ByOpponent", "对手")):
        group = metrics[field]
        if len(group["Deltas"]) < 3:
            reasons.append(f"{label}不足三组")
        elif group["Interval95"][0] <= 0:
            reasons.append(f"按{label}重采样未能确认正收益")
    return not reasons, "，".join(reasons) or "分组收益及性能检查通过"


def proposal(plan, parent, number):
    rng = random.Random(plan["SearchSeed"] + number)
    step, shared = plan["Step"], plan["SharedWeights"]
    limits = {k: 12 if k == "AssetBias" else 6 for k in DEFAULT_WEIGHTS}
    for _ in range(100):
        # 落盘时 JSON 会按键名排序，扰动必须始终按固定的特征顺序消耗随机数。
        weights = {k: max(-limits[k], min(limits[k], parent["Parameters"][k] + rng.randint(-step[k], step[k])))
                   for k in DEFAULT_WEIGHTS}
        if weights not in (parent["Parameters"], shared, versions(plan)["Parameters"]):
            variant = dict(ParameterVersion=f"round-{number}-" + sha(encode(weights))[:10], Parameters=weights)
            if parent.get("StrategyVersion", "baseline") != "baseline":
                variant["StrategyVersion"] = parent["StrategyVersion"]
            return variant
    raise ValueError("未产生有效扰动")


def study_plan(source, unlisted):
    subject = source["Unlisted" if unlisted else "Subject"]
    shift = source["UnlistedSeedOffset"] if unlisted else 0
    plan = dict(source, Subject=subject, SearchSeed=source["SearchSeed"] + shift, Seeds=[x + shift for x in source["Seeds"]],
                Holdout=dict(source["Holdout"], Seeds=[x + shift for x in source["Holdout"]["Seeds"]]))
    require(set(plan["SharedWeights"]) == set(plan["Step"]) == set(DEFAULT_WEIGHTS)
            and all(type(v) is int and v >= 0 for v in plan["Step"].values()), "仅支持六个非负整数扰动步长")
    require(len(plan["Seeds"]) == len(set(plan["Seeds"])) == len(plan["Opponents"]) >= 1,
            "每轮须有一个不同的训练种子及一个轮换对手")
    require(len(set(plan["Holdout"]["Seeds"])) >= 2 and len(plan["Holdout"]["Opponents"]) >= 2,
            "每档至少两个独立种子和两个留出对手")
    return plan


def versions(plan):
    profile = plan["Subject"]
    offsets = plan["DeckOffsets"].get(profile["Id"], {})
    require(set(offsets) <= set(DEFAULT_WEIGHTS), "未知卡组专属权重")
    base = dict(StrategyVersion=profile.get("StrategyVersion", "baseline"), ParameterVersion="live",
                Parameters={k: v + offsets.get(k, 0) for k, v in plan["SharedWeights"].items()})
    return base


def pairing(plan, parent, trial, history, number, level):
    testing = number is None
    def opponent(profile):
        return dict(seat(profile), Difficulty=level)
    fixed = plan["Opponents"] if testing else [plan["Opponents"][number - 1]]
    archived = {**plan["Subject"], **history, "ParameterVersion": "archive-" + history["ParameterVersion"]}
    return dict(Purpose="evaluation" if testing else "training", Full=True, SubjectSeats=[1, 2],
                FirstPlayers=plan["FirstPlayers"], Subject=dict(plan["Subject"], **parent, Difficulty=level),
                Candidate=trial, Seeds=plan["Seeds"] if testing else [plan["Seeds"][number - 1]],
                Opponents=[opponent(p) for p in [*fixed, archived]],
                Holdout=dict(Seeds=plan["Holdout"]["Seeds"], Opponents=[opponent(o) for o in plan["Holdout"]["Opponents"]]))


def advance(current, parent, history, row, viable):
    """训练和冻结共用晋级规则。调用方必须先从配对回执计算指标。"""
    metrics = row["Metrics"]
    if not metrics["PerformanceOK"]:
        return parent, history, "耗时退化，淘汰"
    viable.append(row)
    history = {**current, **row["Candidate"]}
    if metrics["Gain"] > 0 and metrics["ChangedPairs"]:
        return history, history, "训练净分提高，保留为下一轮父版本"
    return parent, history, "训练收益不足，父版本不变"


def pick_trial(current, parent, viable):
    require(viable, "所有候选均未通过性能门槛")
    trained = parent != current
    selected = parent if trained else max(viable, key=lambda r: r["Metrics"]["Gain"])["Candidate"]
    trial = {k: selected[k] for k in ("ParameterVersion", "Parameters")}
    if current.get("StrategyVersion", "baseline") != "baseline":
        require(selected.get("StrategyVersion") == current["StrategyVersion"], "训练过程切换了策略版本")
        trial["StrategyVersion"] = current["StrategyVersion"]
    require(trial["Parameters"] != current["Parameters"], "受测版本必须具有实际参数变化")
    return trained, trial


def trial_for_level(base, trial):
    # 跨档仅移植六项权重，保持受测档自己已发布的决策范围。
    if "StrategyVersion" in trial or base.get("StrategyVersion", "baseline") != "baseline":
        return {**trial, "StrategyVersion": base.get("StrategyVersion", "baseline")}
    return trial


def immutable(path, data):
    if path.exists():
        require(load(path) == data, f"输入或锁定版本变化，无法复用 {path}")
    else:
        save(path, data)


def register(path, owner, plan, match, runtime, locked=None):
    # 两套 BOT 可以并行训练。账本的读、修改与原子写入必须位于同一临界区。
    path.parent.mkdir(exist_ok=True, parents=True)
    guard = path.with_suffix(".lock")
    for _ in range(100):
        try:
            guard.mkdir()
            break
        except FileExistsError:
            time.sleep(.02)
    else:
        raise ValueError(f"样本账本正在使用，请稍后续跑 {path}")
    try:
        update_ledger(path, owner, plan, match, runtime, locked)
    finally:
        guard.rmdir()


def update_ledger(path, owner, plan, match, runtime, locked):
    def deck(profile):
        src = seat(profile)
        key = deck_key(src.get("DeckPath") or match["BuiltinDeckPaths"][src["Id"]])
        return runtime["Compositions"][key]
    train = {deck(p) for p in [*plan["Opponents"], plan["Subject"]]}
    hold = {deck(p) for p in plan["Holdout"]["Opponents"]}
    require(not train & hold and len(hold) >= 2, "留出卡组存在别名重叠")
    ledger = load(path) if path.exists() else {}
    subject = deck(plan["Subject"])
    history = ledger.setdefault(subject, {})
    for other, entry in history.items():
        if other == owner:
            require(entry["Lock"] in (None, locked) or locked is None, "本批次已用于其他锁定候选")
            continue
        require(not set(entry["Seeds"]) & set(plan["Holdout"]["Seeds"]) and not set(entry["Decks"]) & hold,
                "留出样本曾用于训练或独立验收，请更换留出对手和种子")
    if owner not in history or locked:
        history[owner] = dict(Seeds=plan["Seeds"] + (plan["Holdout"]["Seeds"] if locked else []),
                              Decks=sorted(train | (hold if locked else set())), Lock=locked)
        save(path, ledger)


def publish(out, report):
    save(out / "多轮报告.json", report)
    lines = [f"# {report['Subject']} 多轮训练与独立评测", "",
             f"状态　{report['Status']}。完成 {report['Games']} 局，计划 {report['Planned']} 局。",
             "同一候选锁定后分别对照三档现行版本。按对手和种子分别整组重采样 1000 次，"
             "两组区间下界都须大于零且各至少三组，才考虑换版。紧凑矩阵仅验证流程。", "",
             "| 批次 | 对照 | 配对 | 胜率差 | 负转胜 | 胜转负 | 和局 旧/新 | P95 毫秒 旧/新 |",
             "| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |"]
    for row in report["Stages"]:
        m = row["Metrics"]
        for label, group in [("全部", m), *m["ByMatchup"].items()]:
            lines.append(f"| [{row['Folder']}]({row['Folder']}/manifest.json) | {label} | {group['Pairs']} | "
                         f"{group['Delta']:+.1%} | {group['LossToWin']} | {group['WinToLoss']} | "
                         f"{group['Draws'][0]}/{group['Draws'][1]} | {group['P95Ms'][0]:.2f}/{group['P95Ms'][1]:.2f} |")
    lines += ["", "## 取舍与回退", ""]
    for row in report["Stages"]:
        m = row["Metrics"]
        intervals = "、".join(f"{label} [{m[k]['Interval95'][0]:+.1%}, {m[k]['Interval95'][1]:+.1%}]"
                             for k, label in (("ByOpponent", "对手"), ("BySeed", "种子")))
        lines.append(f"- {row['Folder']}　{row['Parent']} → {row['Candidate']['ParameterVersion']}。"
                     f"胜率差 95% 区间按{intervals}。{row.get('Reason', '待核查')}。")
    if report.get("Error"):
        lines.append(f"- {report['Error']}")
    save(out / "多轮报告.md", ("\n".join(lines) + "\n").encode())
    print(report["Status"], out / "多轮报告.md", flush=True)
    return report


def level_bases(plan, unlisted, path=None):
    if unlisted:
        return {level: versions(plan) for level in LEVELS}
    from BOT冻结版本 import catalog, previous_profiles
    from bot_batch import ROOT
    profiles = previous_profiles(path or ROOT / "Cards/bot_release.json", catalog())
    key = plan["Subject"]["Id"]
    return {level: dict(StrategyVersion=row.get("StrategyVersion","baseline"), ParameterVersion=row["ParameterVersion"],
                        Parameters=row["Parameters"])
            for level in LEVELS for row in [profiles[key, level]]}


def run(args, source):
    from bot_batch import ROOT
    out = args.out.resolve()
    ledger = args.ledger.resolve() if args.ledger else ROOT / "logs/player-training/bot-history.json"
    plan = study_plan(source, args.unlisted)
    level_train = getattr(args, "level", "Normal")
    bases = level_bases(plan, args.unlisted, getattr(args, "base", None))
    current = bases[level_train]
    root = out / "study.json"
    require(root.exists() == args.resume, "已存在时使用 --resume，首次运行请用新目录")
    check = pairing(plan, current, proposal(plan, current, 1), current, None, "Normal")
    eval_games = len(schedule(check)) * len(LEVELS)
    train_games = sum(len(schedule(pairing(plan, current, proposal(plan, current, n), current, n, level_train)))
                      for n in range(1, len(plan["Seeds"]) + 1))
    engine = prepare(args)
    runtime = fingerprint(schedule(check), check)
    study = dict(Version=2, Plan=plan, Current=current, TrainingLevel=level_train, Bases=bases, Runtime=runtime, Ledger=str(ledger))
    immutable(root, study)
    owner = sha(encode([str(out), study]))
    report = dict(Subject=plan["Subject"]["Id"], Stages=[], Status="paused", Games=0,
                  Planned=train_games + (0 if args.train_only else eval_games), Rollback=current, Anomalies=[])
    remaining = args.budget
    choices = []

    def stage(name, parent, trial, history, number, level):
        nonlocal remaining
        if remaining == 0:
            return None
        folder = out / name
        config = pairing(plan, parent, trial, history, number, level)
        assembly = fixed_gate(folder, engine, args.timeout, runtime, config["Subject"], trial)
        child = argparse.Namespace(**{**vars(args), "out": folder, "engine": engine, "no_build": True,
                                      "resume": (folder / "manifest.json").exists(), "budget": remaining})
        manifest, _ = batch(child, config)
        require(manifest["Runtime"] == runtime, "分批运行期间卡组或程序集更换")
        if remaining is not None:
            remaining -= manifest["Launched"]
        report["Games"] += len(manifest["Rows"])
        jobs = {j["Id"]: j for j in manifest["Jobs"]}
        for receipt in manifest["Rows"]:
            if receipt["OK"]:
                continue
            job = jobs[receipt["Id"]]
            pos = job["SubjectSeat"]
            report["Anomalies"].append(dict(Folder=name, Id=job["Id"], Difficulty=level,
                Opponent=job["Input"]["Seats"][2 - pos]["Id"], First=pos == job["Input"]["FirstPlayer"],
                Seed=job["Input"]["Seed"], Error=receipt.get("Error")))
        require(not report["Anomalies"], f"{name} 有异常局，停止晋级，回执见 {folder}")
        if manifest["Remaining"]:
            return None
        metrics = evaluate(folder, manifest, assembly, plan)
        if number:
            _, _, changed = traces(folder, manifest)
            metrics["ChangedPairs"] = changed
        row = dict(Folder=name, Difficulty=level, Parent=parent["ParameterVersion"], Candidate=trial,
                   Rollback=parent, History=history["ParameterVersion"], Metrics=metrics,
                   DeckOffsets={k: v - plan["SharedWeights"][k] for k, v in trial["Parameters"].items()})
        report["Stages"].append(row)
        return row, load(folder / manifest["Rows"][0]["Report"])

    try:
        parent = history = current
        viable = []
        for i in range(1, len(plan["Seeds"]) + 1):
            trial = proposal(plan, parent, i)
            outcome = stage(f"round-{i:02d}", parent, trial, history, i, level_train)
            if not outcome:
                return publish(out, report)
            row, match = outcome
            register(ledger, owner, plan, match, runtime)
            parent, history, row["Reason"] = advance(current, parent, history, row, viable)
            publish(out, report)
        trained, trial = pick_trial(current, parent, viable)
        lock = dict(Owner=owner, Trial=trial, Trained=trained, Rollback=current, Bases=bases,
                    DeckSha256=match["DeckSha256"][0], Archetype=match["Experiment"]["Seats"][0]["Archetype"])
        immutable(out / "lock.json", lock)
        report["Lock"] = lock
        if args.train_only:
            report["Status"] = "trained"
            return publish(out, report)
        register(ledger, owner, plan, match, runtime, sha(encode(lock)))
        for level in LEVELS:
            base = bases[level]
            level_trial = trial_for_level(base, trial)
            outcome = stage(f"evaluation-{level}", base, level_trial, base, None, level)
            if not outcome:
                return publish(out, report)
            row, evidence = outcome
            require(evidence["DeckSha256"][0] == lock["DeckSha256"], "评测卡组与锁定版本不一致")
            promote, reason = selection(row["Metrics"], trained)
            row["Reason"] = ("选择候选" if promote else "沿用现行版本") + "。" + reason
            choices.append(dict(Id=report["Subject"], Difficulty=level, Archetype=lock["Archetype"],
                                DeckSha256=lock["DeckSha256"], Reason=reason, **{**base, **(level_trial if promote else {})}))
            publish(out, report)
        save(out / "choices.json", choices)
        report.update(Status="completed", Choices=choices)
    except (*BAD_DATA, subprocess.SubprocessError) as error:
        report.update(Status="invalid", Error=str(error))
        (out / "choices.json").unlink(missing_ok=True)
    return publish(out, report)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("plan", type=Path)
    parser.add_argument("-o", "--out", required=True, type=Path)
    parser.add_argument("--base", type=Path, help="内置卡组默认读取 Cards/bot_release.json")
    parser.add_argument("--level", choices=LEVELS, default="Normal", help="搜索档位，锁定后仍逐档验证")
    parser.add_argument("--ledger", type=Path, help="跨批次共享的账本，默认 logs/player-training/bot-history.json")
    parser.add_argument("--unlisted", action="store_true", help="选择计划中名单外卡组及独立种子")
    parser.add_argument("--train-only", action="store_true", help="锁定后暂停，移除此开关并 --resume 开始独立评测")
    add_options(parser)
    opts = parser.parse_args()
    try:
        raise SystemExit(int(run(opts, load(opts.plan))["Status"] == "invalid"))
    except (*BAD_DATA, subprocess.SubprocessError) as exc:
        parser.error(str(exc))
