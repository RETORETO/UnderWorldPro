"""按清单调度独立 Godot 对战。默认一局一个进程，探索可以分组运行，每局保留回执。

python 工具/bot_batch.py 工具/bot-paired-example.json -o logs/paired --budget 2
python 工具/bot_batch.py 工具/bot-paired-example.json -o logs/paired --resume
python 工具/bot_batch.py --replay logs/paired/manifest.json -o logs/replay
python 工具/bot_batch.py 工具/bot-paired-example.json --purpose evaluation -o logs/held-out
python 工具/BOT强度报告.py logs/paired/manifest.json -o logs/paired
"""

import argparse
import hashlib
import itertools
import json
import os
import re
import subprocess
from collections import Counter
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DLL = ROOT / ".godot/mono/temp/bin/Debug/UWPro.dll"
STRENGTH = ("training", "evaluation")
PURPOSES = (*STRENGTH, "regression", "exploration")
PARAMS = {"StrategyVersion", "ParameterVersion", "Parameters"}
DEFAULT_WEIGHTS = dict.fromkeys(("AssetBias", "DrawBias", "InvestigationBias", "StrengthBias",
                                 "PowerBias", "ResponseBias"), 0)
BRANCH_FIELDS = ("ExploreEffect", "ExploreZone", "ExploreBranch")
EXPLORE_FIELDS = (*BRANCH_FIELDS, "ExploreSetup")
BAD_DATA = (ValueError, KeyError, TypeError, AttributeError, OSError, IndexError)
MATCH_LINE = re.compile(r"^\[SeededBotMatch\] \S+ seed=\d+ actions=\d+ (.+?\.json)\s*$", re.M)


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def encode(data):
    return json.dumps(data, sort_keys=True, ensure_ascii=False, separators=(",", ":"), allow_nan=False).encode()


def sha(raw):
    return hashlib.sha256(raw).hexdigest().upper()


def save(path, value):
    path.parent.mkdir(exist_ok=True, parents=True)
    temp = path.with_suffix(".tmp")
    temp.write_bytes(value if isinstance(value, bytes) else encode(value))
    temp.replace(path)


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def engine_path():
    if os.environ.get("GODOT_BIN"):
        return Path(os.environ["GODOT_BIN"])
    lines = (ROOT / "GodotPath.txt").read_text(encoding="utf-8-sig").splitlines()
    path = Path(next(line.strip() for line in lines if line.strip() and not line.lstrip().startswith("#")))
    console = path.with_name(path.stem + "_console.exe")
    return console if console.exists() else path


def seat(value):
    row = {"Id": value} if isinstance(value, str) else value
    require(isinstance(row, dict) and row.get("Id"), "座位需要 Id")
    return row


def opponent_keys(group):
    keys = set()
    for item in group["Opponents"]:
        profile = seat(item)
        keys.add(("id", profile["Id"].casefold()))
        if profile.get("DeckJson"):
            keys.add(("deck", sha(encode(json.loads(profile["DeckJson"])))))
        if profile.get("DeckPath"):
            keys.add(("path", profile["DeckPath"].casefold()))
    return keys


def opening_key(pair):
    if len(pair) != 4 or not isinstance(pair[3], dict) or not isinstance(pair[0], str):
        return pair[0]
    return "|".join([pair[0], *(pair[3].get(k) or "" for k in BRANCH_FIELDS)])


def schedule(plan):
    """同一输入的两版紧邻运行。只允许替换受测席的策略和参数版本及参数值。"""
    purpose = plan["Purpose"]
    require(purpose in PURPOSES, "未知对战用途")
    paired = purpose in STRENGTH
    if paired:
        require(not set(plan).intersection((*EXPLORE_FIELDS, "ExploreCard", "ExploreSeat", "ExplorationPairs",
                                            "EvaluationPolicy", "OpeningSeeds", "ReplayOpenings")),
                "竞技计划不允许探索或校准设置")
        hold = plan.get("Holdout") or {}
        require(all(g.get("Seeds") and g.get("Opponents") for g in (plan, hold)), "训练和留出组均需对手及种子")
        require(not set(plan["Seeds"]) & set(hold["Seeds"]), "留出种子不能用于训练")
        require(not opponent_keys(plan) & opponent_keys(hold), "留出对手不能用于训练")
        require(plan.get("Full", True) is True, "强度对局需要完整终局")
        require(plan.get("Candidate") and set(plan["Candidate"]) <= PARAMS, "候选版只能覆盖策略版本和参数")
    group = plan["Holdout"] if purpose == "evaluation" else plan
    pairs = plan.get("ExplorationPairs") if purpose == "exploration" else None
    if not pairs:
        pairs = [(plan.get("ExploreCard"), plan["Subject"], o) for o in group["Opponents"]]
    seeds = group["Seeds"]
    require(all(type(s) is int and 0 <= s <= 2147483647 for s in seeds), "种子须在非负 32 位整数范围")
    jobs = {}
    targets = {k: plan[k] for k in EXPLORE_FIELDS if k in plan}
    opening = plan.get("OpeningSeeds", {})
    if opening:
        require(purpose == "exploration" and len(seeds) == len(plan["SubjectSeats"]) == 1 and
                set(opening) <= {k for p in pairs for k in (p[0], opening_key(p))} and
                all(type(s) is int and 0 <= s <= 2147483647 for s in opening.values()), "起手提示只适用于单席单种子的探索")
    if plan.get("OneGamePerSeed"):
        # 仅供常规诊断扩充自然起手。不得减少训练/评测中同种子、换席、换先手的配对。
        require(purpose == "regression" and plan.get("Full") is True and "ReplayOpenings" not in plan
                and plan.get("SubjectSeats") == plan.get("FirstPlayers") == [1, 2]
                and pairs and seeds and len(set(seeds)) == len(seeds) and len(seeds) % (4 * len(pairs)) == 0,
                "独立种子诊断需要完整的对手、席位和先手矩阵")
        rotation = itertools.cycle(itertools.product(pairs, [1, 2], [1, 2]))
        schedule_rows = ((p, seed, seat_id, first) for seed, (p, seat_id, first) in zip(seeds, rotation))
    elif "ReplayOpenings" in plan:
        replay = plan["ReplayOpenings"]
        require(purpose == "exploration" and not opening and len(replay) == len(pairs)
                and set(replay) == {opening_key(p) for p in pairs}, "复现清单须与探索分支一一对应")
        require(all(isinstance(v, list) and len(v) == 3 and all(type(i) is int for i in v)
                    and 0 <= v[0] <= 2147483647 and v[1] in (1, 2) and v[2] in (1, 2)
                    for v in replay.values()), "复现种子、席位或先手无效")
        schedule_rows = ((p, *replay[opening_key(p)]) for p in pairs)
    else:
        schedule_rows = itertools.product(pairs, seeds, plan.get("SubjectSeats", [1, 2]), plan.get("FirstPlayers", [1, 2]))
    for pair, seed, pos, first in schedule_rows:
        require(len(pair) in (3, 4), "每项探索配对需指定牌号、探索方、对手和可选目标")
        card, subject, opponent = pair[:3]
        seed = opening.get(opening_key(pair), opening.get(card, seed))
        target = {**targets, **(pair[3] if len(pair) == 4 else {})}
        require(set(target) <= set(EXPLORE_FIELDS) and (not target or purpose == "exploration"),
                "探索目标字段无效或用途错误")
        require(pos in (1, 2) and first in (1, 2), "座位及先手须为 1 或 2")
        require(bool(card) == (purpose == "exploration"), "探索牌号只能在探索局使用")
        seats = [seat(subject), seat(opponent)]
        if pos == 2:
            seats.reverse()
        base = dict(Purpose=purpose, Seed=seed, FirstPlayer=first, Full=plan.get("Full", True), Seats=seats)
        if card:
            base.update(ExploreCard=card, ExploreSeat=pos, **target)
        key = sha(encode(base))
        versions = {"baseline" if paired else "single": base}
        if paired:
            candidate = seats.copy()
            candidate[pos - 1] = {**seat(subject), **plan["Candidate"]}
            require(candidate != seats, "候选输入和基线完全相同，请设置独立 ParameterVersion")
            versions["candidate"] = dict(base, Seats=candidate)
        for variant, config in versions.items():
            uid = sha(encode(config))
            job = dict(Id=uid, Pair=key, Variant=variant, SubjectSeat=pos, Input=config)
            require(uid not in jobs or jobs[uid] == job, "输入重复且配对关系冲突")
            jobs[uid] = job
    require(jobs, "没有可调度的对局")
    return list(jobs.values())


def deck_key(path):
    path = ROOT / path.removeprefix("res://")
    return str(path.relative_to(ROOT) if path.is_relative_to(ROOT) else path)


def composition(deck):
    # 别名、显示名、文件路径、牌序和分行记录都不能把同一套牌变为留出对手。
    result = {}
    for category in ("cards", "councils"):
        amounts = Counter()
        for item in deck[category]:
            amounts[item["templatePath"]] += item["copies"]
        result[category] = amounts
    return sha(encode(result))


def check_holdout(plan, paths, runtime):
    def opponents(group):
        keys = set()
        for opponent in group["Opponents"]:
            src = seat(opponent)
            if src.get("DeckJson"):
                keys.add(composition(json.loads(src["DeckJson"])))
            else:
                path = src.get("DeckPath") or paths[src["Id"]]
                keys.add(runtime["Compositions"][deck_key(path)])
        return keys
    require(not opponents(plan) & opponents(plan["Holdout"]), "训练与留出对手实际使用相同卡组")


def fingerprint(jobs, plan):
    # 目录中的内置牌组也会被 Id 间接引用。任一牌表或程序集变化时开启新批次。
    files = set((ROOT / "Decks").glob("*.json"))
    profiles = [s for j in jobs for s in j["Input"]["Seats"]]
    if plan["Purpose"] in STRENGTH:
        profiles.extend(seat(o) for group in (plan, plan["Holdout"]) for o in group["Opponents"])
    for profile in profiles:
        if path := profile.get("DeckPath"):
            files.add(ROOT / deck_key(path))
    decks, compositions = {}, {}
    for path in files:
        key = deck_key(str(path))
        data = path.read_bytes()
        decks[key] = sha(data)
        try:
            compositions[key] = composition(json.loads(data))
        except BAD_DATA:
            # 目录内其他 JSON 也参与原文指纹，但不能作为预留对手的有效牌表。
            continue
    runtime = {"AssemblySha256": sha(DLL.read_bytes()), "Decks": decks, "Compositions": compositions}
    # 卡牌数值变化不会改变程序集，所有用途都要绑定同一套资源。
    runtime["CardDataSha256"] = card_data_sha()
    return runtime


def card_data_sha():
    root = ROOT / "Cards/Data"
    cards = {p.relative_to(root).as_posix(): sha(p.read_bytes()) for p in root.rglob("*.tres")}
    require(cards, "缺少卡牌资源，无法生成运行指纹")
    return sha(encode(cards))


def diagnostics(match):
    audit = match.get("Coverage") or {}
    return dict(Rejections=match.get("Rejections"), NoOps=match.get("AcknowledgedNoOps"),
                Pending=sum(abs(r["Pending"]) for r in audit.get("Effects", [])),
                Unacknowledged=sum(abs(r["Unacknowledged"]) for r in audit.get("Actions", [])),
                Timing=match.get("DecisionTiming"), Outcome=match.get("Outcome"),
                FirstDifference=(match.get("Exploration") or {}).get("FirstDifference"))


def validate(match, job, runtime):
    """核对实际席位输入和执行结果。短局仅用于探索或常规回归。"""
    config, actual = job["Input"], match["Experiment"]
    purpose = config["Purpose"]
    require(match.get("Purpose") == purpose and match.get("Suite") == "BotBugScreenTests", "用途或运行入口混入")
    if purpose != "exploration":
        require(match["EvaluationPolicy"] is None and match.get("Exploration") is None and
                not actual.get("ExploreCard") and actual.get("ExploreSeat", 1) == 1,
                "混入探索、校准或其他非正式规则")
    else:
        e = match.get("Exploration") or {}
        require(match.get("EvaluationPolicy") == "exploration-only" and e.get("CardUid") == config["ExploreCard"]
                and e.get("Seat") == config["ExploreSeat"], "探索分支或席位不一致")
        require(not e.get("FirstDifference") and e.get("Status") not in ("failed", "rejected"), "探索断言异常")
    require(match.get("Assembly") and match["AssemblySha256"] == runtime["AssemblySha256"], "程序集不匹配")
    require(match["ExperimentSha256"] == job["Id"] == sha(encode(config)), "实验输入摘要不匹配")
    require(all(actual.get(k) == v for k, v in config.items() if k != "Seats"), "实验设置不匹配")
    require(all(actual.get(k) == config.get(k) for k in EXPLORE_FIELDS), "探索目标与输入不匹配")
    require(match["Seed"] == config["Seed"] and match["FirstPlayer"] == config["FirstPlayer"]
            and match["RequestedFirstPlayer"] == config["FirstPlayer"], "种子或先手不匹配")
    require(len(actual["Seats"]) == len(match["DeckSha256"]) == len(match["Difficulties"]) == 2, "席位数量错误")
    for i, (src, dst) in enumerate(zip(config["Seats"], actual["Seats"])):
        require(all(dst.get(k) == v for k, v in src.items() if k != "Parameters"), "座位配置不匹配")
        # 第二批旧程序集只展开 AssetBias，其余五个参数在当时都等价于零。
        require(dst["StrategyVersion"] == src.get("StrategyVersion", "baseline") and
                dst["ParameterVersion"] == src.get("ParameterVersion", "baseline") and
                set(dst["Parameters"]) in ({"AssetBias"}, set(DEFAULT_WEIGHTS)) and
                {**DEFAULT_WEIGHTS, **dst["Parameters"]} == {**DEFAULT_WEIGHTS, **src.get("Parameters", {})},
                "参数或版本不匹配")
        require(dst["Difficulty"] == match["Difficulties"][i] == src.get("Difficulty", "Normal"), "难度错误")
        body = dst["DeckJson"].encode()
        require(sha(body) == match["DeckSha256"][i], "卡组摘要不匹配")
        if "DeckJson" not in src:
            require(dst["DeckPath"] == (src.get("DeckPath") or match["BuiltinDeckPaths"][src["Id"]]), "卡组路径不符")
            key = deck_key(dst["DeckPath"])
            # 隔离构建验收时，项目外的牌表会按绝对路径登记。回到主项目核查时可能转成相对路径。
            # 只允许回退到已经逐字核对的原输入路径，仍需验证同一份内容摘要。
            digest = runtime["Decks"].get(key)
            if digest is None and Path(dst["DeckPath"]).is_absolute():
                digest = runtime["Decks"].get(str(Path(dst["DeckPath"])))
            require(digest in (sha(body), sha(b"\xef\xbb\xbf" + body)), "卡组内容与输入文件不符")
    require(match["Outcome"] == "terminal" or (not config["Full"] and match["Outcome"] == "checkpoint"),
            "未正常终局或未到达检查点")
    if purpose in STRENGTH:
        require(match.get("FairPlay") is True and match.get("HardDeckReorders") == [0, 0],
                "缺少公平对战证明或存在特权重排")
        winner = match["Result"]["Winner"]
        require(actual["Full"] is True and not actual.get("ExploreCard") and type(winner) is int
                and winner in (0, 1, 2), "非正式强度局或缺少终局结果")
    stats = diagnostics(match)
    require(stats["Rejections"] == stats["NoOps"] == 0, "有拒绝或无效操作")
    # 截止检查点时可能已有下一次提交排队，留存未回执与挂起数，只有终局要求闭合。
    require(match["Outcome"] != "terminal" or stats["Pending"] == stats["Unacknowledged"] == 0,
            "终局有未回执操作或待收尾效果")
    require(match["Coverage"]["Version"] == 1 and sorted(t["Seat"] for t in stats["Timing"]) == [1, 2]
            and all(t["Count"] >= 0 and t["TotalMs"] >= t["P95Ms"] >= 0 for t in stats["Timing"]), "缺少覆盖或决策计时")
    require(match["Actions"] and sha("\n".join(match["Actions"]).encode()) == match["ActionsSha256"]
            and re.fullmatch("[0-9A-F]{64}", match["DecisionsSha256"]), "动作或选择摘要异常")


def match_paths(log):
    """异步选目标/费用时 Intent 已受理，最终 PlayCard 仍可能被规则层拒绝。"""
    raw = log.read_text(encoding="utf-8-sig", errors="replace")
    denied = re.search(r"\[TurnManager\] 出牌被拒[^\r\n]*", raw)
    if denied:
        raise ValueError("受理后出牌失败 " + denied[0])
    return MATCH_LINE.findall(raw)


def run_suite(engine, dest, flags, timeout):
    dest.parent.mkdir(parents=True, exist_ok=True)
    report, log = dest.with_suffix(".json"), dest.with_suffix(".log")
    report.unlink(missing_ok=True)
    command = [str(engine), "--headless", "--path", str(ROOT), "res://Scenes/TestsRunner.tscn",
               "--", *flags, f"--report={report}"]
    # Windows 下 Godot 直接写文件会逐行阻塞。按进程缓冲，超时也保存中断前输出。
    try:
        result = subprocess.run(command, cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=timeout)
    except subprocess.TimeoutExpired as exc:
        log.write_bytes(exc.stdout or b"")
        raise
    log.write_bytes(result.stdout)
    return report, log, result.returncode == 0 and report.is_file() and load(report).get("ok") is True


def verify_payment_log(raw):
    # PlayCard 回执可能早于异步选择额外费用，失败时并不一定记入 Rejections。
    require("无合法牺牲对象 → 不能打出".encode("utf-8") not in raw, "额外费用缺少合法牺牲对象")


def verify_receipt(folder, job, manifest, row):
    uid = job["Id"]
    require(row.get("Id") == uid and row.get("OK") is True and not row.get("Error"),
            row.get("Error") or "没有合格回执")
    require(sha((folder / "inputs" / (uid + ".json")).read_bytes()) == uid, "原始实验输入被替换")
    require(row["Report"] == f"matches/{uid}.json", "回执文件名不符")
    raw = (folder / row["Report"]).read_bytes()
    match = json.loads(raw)
    validate(match, job, manifest["Runtime"])
    if match["Purpose"] in STRENGTH:
        require(row.get("CardDataSha256") and row["CardDataSha256"] == manifest["Runtime"]["CardDataSha256"],
                "卡牌资源摘要缺失或不符")
        log = folder / "runner" / (uid + ".log")
        raw_log = log.read_bytes()
        verify_payment_log(raw_log)
        require(row["LogSha256"] == sha(raw_log) and len(match_paths(log)) == 1,
                "对战日志被替换或缺少唯一对局")
        check_holdout(manifest["Plan"], match["BuiltinDeckPaths"], manifest["Runtime"])
    require(sha(raw) == row["ReportSha256"], "对局报告被替换")
    require(row["Assembly"] == match["Assembly"], "程序集标识漂移")
    require(all(row.get(k) == v for k, v in diagnostics(match).items()), "回执统计与实际对局不符")
    runner = load(folder / "runner" / (uid + ".json"))
    require(runner["ok"] is True and runner["assemblyId"] == match["Assembly"] and
            runner["status"] == "completed" and any(s["name"] == "BotBugScreenTests" and s["status"] == "ok"
            for s in runner["suites"]), "对战套件未通过或程序集不匹配")
    return match


def compare(old, new):
    for key, fields in (("ActionsSha256", ("Actions",)),
                        ("DecisionsSha256", ("ActionDecisions", "ChoiceDecisions"))):
        if old[key] != new[key]:
            for field in fields:
                for i, (a, b) in enumerate(itertools.zip_longest(old[field], new[field]), 1):
                    if field != "Actions" and a and b:
                        a, b = ({k: v for k, v in item.items() if k not in ("RequestId", "Candidates")}
                                for item in (a, b))
                    if a != b:
                        return f"{field} 第 {i} 项差异"
            return f"{key} 差异"
    if old["Result"] != new["Result"] or old["Outcome"] != new["Outcome"]:
        return "终局结果差异"
    return None


def manifest_data(path):
    manifest = load(path)
    require(manifest["Version"] == 1 and manifest["Jobs"] == schedule(manifest["Plan"]), "清单与排程不一致")
    require(manifest["InputSha256"] == sha(encode([manifest["Plan"], manifest["Runtime"]])), "清单输入摘要不符")
    ids = [r["Id"] for r in manifest["Rows"]]
    require(len(ids) == len(set(ids)) and set(ids) <= {j["Id"] for j in manifest["Jobs"]}, "清单存在重复或未登记回执")
    require(len({r["Assembly"] for r in manifest["Rows"] if r["OK"]}) <= 1, "程序集标识混入")
    return manifest


def add_options(parser):
    parser.add_argument("--explore-group", type=int, choices=range(1, 17), default=1,
                        help="每个测试进程顺序运行的探索局数，组内异常逐局隔离复测")
    parser.add_argument("--jobs", type=int, choices=range(1, 9), default=3)
    parser.add_argument("--budget", type=int, help="本次最多新增或重试的局数，续跑不重复消耗预算")
    parser.add_argument("--timeout", type=int, default=320, help="单进程超时秒数")
    parser.add_argument("--engine", type=Path)
    parser.add_argument("--no-build", action="store_true")
    parser.add_argument("--resume", action="store_true", help="校验已有回执并续跑缺失和失败的局")


def prepare(args):
    require(args.timeout > 0 and (args.budget is None or args.budget > 0), "超时与预算须为正数")
    engine = args.engine.resolve() if args.engine else engine_path()
    require(engine.is_file(), "找不到 Godot .NET，请指定 --engine")
    if not args.no_build:
        subprocess.run(["dotnet", "build", "-v:q"], cwd=ROOT, check=True)
    return engine


def batch(args, plan, replay=None):
    out = args.out.resolve()
    path = out / "manifest.json"
    jobs = schedule(plan)
    group_size = getattr(args, "explore_group", 1)
    require(group_size == 1 or (plan["Purpose"] == "exploration" and not replay),
            "只有探索批次可以共用进程，重放应逐局隔离")
    require(path.exists() == args.resume, "已有批次请指定 --resume，首次运行请使用新目录")
    engine = prepare(args)
    runtime = fingerprint(jobs, plan)
    stamp = sha(encode([plan, runtime]))
    manifest = dict(Version=1, Plan=plan, Runtime=runtime, InputSha256=stamp, Jobs=jobs, Rows=[])
    originals = {}
    if replay:
        require(replay.resolve() != path, "重放必须另选输出目录")
        original = manifest_data(replay)
        require(original["InputSha256"] == stamp, "重放输入、卡组或程序集已变")
        originals = {r["Id"]: r for r in original["Rows"] if r["OK"]}
        require(originals, "清单缺少可重放的成功回执")
        manifest["Replay"] = {"Source": str(replay.resolve()), "Sha256": sha(encode(original))}
    if args.resume:
        prior = manifest_data(path)
        require(prior["InputSha256"] == stamp and prior.get("Replay") == manifest.get("Replay"),
                "输入、重放清单、卡组、卡牌资源或程序集已变，请使用新目录")
    else:
        save(path, manifest)
    rows, todo = {}, []
    for job in jobs:
        uid = job["Id"]
        if replay and uid not in originals:
            continue
        receipt = out / "receipts" / (uid + ".json")
        if args.resume and receipt.exists():
            try:
                row = load(receipt)
                saved = verify_receipt(out, job, manifest, row)
                if replay:
                    source = verify_receipt(replay.parent, job, original, originals[uid])
                    require(not compare(source, saved), "重放回执与原清单不一致")
                rows[uid] = row
                continue
            except BAD_DATA:
                pass
        todo.append(job)

    def play(job, grouped=None):
        uid = job["Id"]
        entry = out / "inputs" / (uid + ".json")
        save(entry, job["Input"])
        logbase = out / "runner" / uid
        row = {"Id": uid, "OK": False, "Log": str(logbase.with_suffix(".log"))}
        try:
            if grouped is None:
                _, log, ok = run_suite(engine, logbase, ["--only=BotBugScreenTests", f"--bot-experiment={entry}"], args.timeout)
                paths = match_paths(log)
                require(len(paths) == 1, "找不到唯一对局报告")
                origin = Path(paths[0])
            else:
                report, log, origin = grouped
                row["Log"] = str(log)
                save(logbase.with_suffix(".json"), report)
                ok = True
            raw = origin.read_bytes()
            match = json.loads(raw)
            row.update(Report=f"matches/{uid}.json", ReportSha256=sha(raw), Assembly=match.get("Assembly"))
            save(out / row["Report"], raw)
            row.update(diagnostics(match))
            if plan["Purpose"] in STRENGTH:
                row.update(CardDataSha256=runtime["CardDataSha256"], LogSha256=sha(log.read_bytes()))
            require(ok, "TestsRunner 未通过")
            row["OK"] = True
            verify_receipt(out, job, manifest, row)
            if replay:
                prior = verify_receipt(replay.parent, job, original, originals[uid])
                row["FirstDifference"] = compare(prior, match)
                require(not row["FirstDifference"], row["FirstDifference"])
        except subprocess.TimeoutExpired:
            row["Error"] = f"超时 {args.timeout} 秒"
        except BAD_DATA as error:
            row["OK"] = False
            row["Error"] = str(error)
        save(out / "receipts" / (uid + ".json"), row)
        print(uid[:10], job["Variant"], row.get("Error", "OK"), flush=True)
        return row

    def play_group(group):
        if len(group) == 1:
            return [play(group[0])]
        base = out / "groups" / group[0]["Id"]
        inputs = []
        for job in group:
            path = out / "inputs" / (job["Id"] + ".json")
            save(path, job["Input"])
            inputs.append(str(path))
        index = base.with_suffix(".batch.json")
        save(index, inputs)
        try:
            report, log, ok = run_suite(engine, base, ["--only=BotBugScreenTests", f"--bot-experiment={index}"],
                                        args.timeout * len(group))
            paths = match_paths(log)
            require(ok and len(paths) == len(group), "组内运行异常")
            raw = report.read_bytes()
        except (*BAD_DATA, subprocess.TimeoutExpired):
            # 组回执不完整时保留原日志，每局从独立进程重新验收。
            print("探索组异常，逐局重跑", base, flush=True)
            return [play(job) for job in group]
        return [play(job, (raw, log, Path(path))) for job, path in zip(group, paths)]

    launched = todo[:args.budget]
    with ThreadPoolExecutor(max_workers=args.jobs) as pool:
        futures = [pool.submit(play_group, launched[i:i+group_size]) for i in range(0, len(launched), group_size)]
        try:
            for future in as_completed(futures):
                for row in future.result():
                    rows[row["Id"]] = row
        finally:
            for future in futures:
                future.cancel()
    manifest["Rows"] = [rows[j["Id"]] for j in jobs if j["Id"] in rows]
    manifest["Remaining"] = len(todo[args.budget:]) if args.budget else 0
    require(runtime == fingerprint(jobs, plan), "运行期间程序集、牌组或卡牌资源发生变化")
    require(len({r["Assembly"] for r in rows.values() if r["OK"]}) <= 1, "程序集标识混入")
    save(path, manifest)
    print(f"本批累计 {len(rows)} 局，待运行 {manifest['Remaining']} 局，清单 {path}")
    # 调用方可跨多个子批次共用一次执行预算。该计数不写入清单，续跑不会改变原清单摘要。
    return dict(manifest, Launched=len(launched)), engine


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("plan", type=Path, nargs="?")
    parser.add_argument("--purpose", choices=PURPOSES)
    parser.add_argument("--replay", type=Path, help="按已有清单重跑成功输入并比较动作、选择和终局")
    parser.add_argument("-o", "--out", type=Path, required=True)
    add_options(parser)
    opts = parser.parse_args()
    try:
        require(bool(opts.plan) != bool(opts.replay), "指定一份计划或 --replay 清单")
        plan = load(opts.plan) if opts.plan else manifest_data(opts.replay)["Plan"]
        if opts.purpose:
            plan["Purpose"] = opts.purpose
        result, _ = batch(opts, plan, opts.replay)
        raise SystemExit(int(any(not row["OK"] for row in result["Rows"])))
    except (ValueError, KeyError, TypeError, OSError, subprocess.CalledProcessError) as exc:
        parser.error(str(exc))
