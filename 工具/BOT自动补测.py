"""按全池队列和同程序集历史补测。每轮独立清单，失败任务隔离成单局复现输入。

python -B 工具/BOT自动补测.py logs/pool -o logs/retry --cards WM008,XQ033 --budget 4 --rounds 2 --limit 2
python -B 工具/BOT全池核查.py logs/pool logs/retry/round-01 logs/retry/round-02 -o logs/audit
"""

import argparse
import subprocess
from collections import Counter, defaultdict
from pathlib import Path

import bot_batch as b
import BOT全卡池探索 as pool
import BOT全池核查 as audit


def gaps(tasks, records, failures, opts, counts=None):
    available = set(opts.cards.upper().split(",")) - {""}
    b.require(available <= {t["Code"] for t in tasks.values()}, "牌号不在分支队列中")
    isolated = {f["任务"] for f in failures}
    evidence = {k: dict(v, 命中=v["阶段"]["实战断言"] if opts.asserted else v["命中"]) for k, v in records.items()}
    queue = pool.prioritize({k: v.copy() for k, v in tasks.items()}, evidence, opts.seed)
    pending, active, matched = [], [], 0
    for task in queue:
        if ((available and task["Code"] not in available) or (opts.branch and task["Branch"] != opts.branch)
                or (opts.effect and task["Effect"] != opts.effect)):
            continue
        if counts is not None and (task["Branch"] != "play" or task["Effect"] or task["Block"]):
            continue
        matched += 1
        key = task["Key"]
        # 同场任一席已有成功打出即退出逐牌队列，保留未完成的效果分支供普通补测使用。
        if counts is not None:
            if counts[task["Uid"]]["打出受理"] and key not in isolated:
                continue
        elif task["Hits"] and key not in isolated:
            continue
        reason = ("异常隔离" if key in isolated else task["Block"] or
                  ("达到尝试上限" if task["Attempts"] >= opts.attempts else ""))
        pending.append(dict(任务=key, 尝试=task["Attempts"], 限制=reason))
        if not reason:
            active.append(task)
    # 优先补已有实测缺口，再轮转至完全未尝试的分支。
    b.require(matched, "没有符合牌号、效果和分支的任务")
    active.sort(key=lambda t: (not t["Attempts"], counts is not None and t["Zone"] == "Graveyard"))
    if counts is not None:
        # 同一张牌有手牌和墓地两个合法来源时，每轮只安排一次。
        unique = {}
        for task in active:
            unique.setdefault(task["Code"], task)
        active = list(unique.values())
    return pending, active


def make_plan(chosen, records, decks, opts, number):
    used = {r["种子"] for r in records.values()}
    seed = opts.seed
    while seed in used:
        seed += 1
    last = next((r for r in reversed(records.values()) if r["任务"] == chosen[0]["Key"]), None)
    pos = 3 - last["席位"] if last else 1 + (number - 1) % 2
    first = (3 - last["先手"] if number % 2 else last["先手"]) if last else 1
    pairs = []
    for task in chosen:
        previous = next((r for r in reversed(records.values()) if r["任务"] == task["Key"]), None)
        old = previous["卡组"][2 - previous["席位"]] if previous else None
        options = ([opts.partner_deck] if opts.partner_deck else []) + opts.opponents
        opponent = options[(options.index(old) + 1) % len(options)] if old in options else options[0]
        if opts.partner_deck and old != opts.partner_deck:
            opponent = opts.partner_deck
        partner = decks.get(opponent, {"Id": opponent})
        pairs.append([task["Code"], decks[task["Deck"]], partner, dict(
            ExploreEffect=task["Effect"], ExploreZone=task["Zone"], ExploreBranch=task["Branch"])])
    return dict(Purpose="exploration", Seeds=[seed], SubjectSeats=[pos], FirstPlayers=[first],
                Full=opts.full, ExplorationPairs=pairs)


def isolate(out, failures, engine):
    cases = {}
    for failure in failures:
        uid = failure["回执"]
        if uid in cases:
            continue
        path = Path(failure["清单"])
        manifest = b.manifest_data(path)
        source = next(j["Input"] for j in manifest["Jobs"] if j["Id"] == uid)
        row = next(r for r in manifest["Rows"] if r["Id"] == uid)
        saved = path.parent / "matches" / (uid + ".json")
        builtins = {}
        if saved.exists() and b.sha(saved.read_bytes()) == row.get("ReportSha256"):
            builtins = b.load(saved).get("BuiltinDeckPaths") or {}
        config = dict(source, Seats=[])
        for profile in source["Seats"]:
            seat = profile.copy()
            location = seat.pop("DeckPath", None) or builtins.get(profile["Id"])
            if location and not seat.get("DeckJson"):
                key = b.deck_key(location)
                raw = (b.ROOT / key).read_bytes()
                b.require(b.sha(raw) == manifest["Runtime"]["Decks"][key], "异常局原始卡组已变化")
                seat["DeckJson"] = raw.decode("utf-8-sig")
            config["Seats"].append(seat)
        entry = out / "failures" / (uid + ".json")
        b.save(entry, config)
        command = subprocess.list2cmdline([str(engine), "--headless", "--path", str(b.ROOT),
                "res://Scenes/TestsRunner.tscn", "--", "--only=BotBugScreenTests", f"--bot-experiment={entry}"])
        cases[uid] = dict(任务=failure["任务"], 首差异=failure["首差异"], 原始清单=str(path),
                          程序集摘要=manifest["Runtime"]["AssemblySha256"],
                          原始输入=uid, 单局输入=str(entry), 输入摘要=b.sha(b.encode(config)), 回归命令=command)
    return list(cases.values())


def run(opts):
    out = opts.out.resolve()
    folders = [p.resolve() for p in opts.history]
    state = out / "retry-plan.json"
    b.require(opts.resume == state.exists(), "已有补测请使用 --resume，首次运行使用新目录")
    b.require(1 <= opts.rounds <= 8 and 1 <= opts.limit <= 32 and 1 <= opts.attempts <= 8,
              "最多 8 轮、每轮 32 局、每任务 8 次尝试")
    engine = b.prepare(opts)
    tasks, scan = audit.load_queue(folders[0], audit.catalog()[0])
    assembly, digest = scan["Assembly"], b.sha(b.DLL.read_bytes())
    data_sha = b.card_data_sha()
    source = []
    for folder in folders:
        manifest = folder / "manifest.json"
        if manifest.exists():
            data = b.manifest_data(manifest)
            b.require(data["Runtime"].get("CardDataSha256", data_sha) == data_sha, "历史卡牌数据已变化")
            b.require(data["Runtime"]["AssemblySha256"] == digest and
                      all(r.get("Assembly") in (None, assembly) for r in data["Rows"]), "历史程序集摘要变化")
            source.append(b.sha(manifest.read_bytes()))
    decks = {}
    for deck in scan["Plan"]["Decks"]:
        path = folders[0] / "decks" / (deck["Id"] + ".json")
        b.require(path.read_bytes() == deck["DeckJson"].encode(), "历史构筑卡组不符")
        decks[deck["Id"]] = dict(Id=deck["Id"], Archetype="generic", DeckPath=str(path))
    b.require(not opts.partner_deck or opts.partner_deck in decks, "配合卡组不在扫描清单")
    settings = {k: vars(opts)[k] for k in ("cards", "effect", "branch", "seed", "opponents", "partner_deck",
                                          "full", "limit", "rounds", "attempts", "asserted")}
    by_card = getattr(opts, "play_coverage", False)
    if by_card:
        b.require(not opts.asserted and not opts.effect and opts.branch in (None, "play"),
                  "逐牌模式按打出受理补测，不能混用指定效果或实战断言")
        settings["play_coverage"] = True
    if getattr(opts, "target_opening", False):
        b.require(scan.get("OpeningHints"), "当前扫描没有起手提示")
        settings["target_opening"] = True
    config = dict(History=list(map(str, folders)), Inputs=source, Assembly=digest, Settings=settings,
                  Pool=b.sha(b.encode([scan, tasks])))
    b.require(not opts.resume or b.load(state) == config, "历史、程序或补测设置已变化")
    b.save(state, config)
    problems = []
    counts = defaultdict(Counter) if by_card else None
    previous, _, duplicates = audit.collect(folders, tasks, assembly, problems, counts)
    records = {r["标识"]: r for r in previous}
    rounds, budget, reason = [], opts.budget, "达到轮次上限"
    for i in range(1, opts.rounds + 1):
        _, active = gaps(tasks, records, problems, opts, counts)
        if not active:
            reason = "没有可继续调度的缺口"
            break
        if budget == 0:
            reason = "本次预算用完"
            break
        plan = make_plan(active[:opts.limit], records, decks, opts, i)
        if settings.get("target_opening"):
            plan["OpeningSeeds"] = pool.opening_seeds(scan, active[:opts.limit], plan["SubjectSeats"][0], opts.seed + i)
        folder = out / f"round-{i:02d}"
        path = folder / "manifest.json"
        child = argparse.Namespace(**{**vars(opts), "out": folder, "engine": engine, "budget": budget,
                                      "no_build": True, "resume": path.exists()})
        # 失败局单独隔离。已完成的轮次只核验回执，不让恢复操作反复触发同一个失败。
        stored = b.manifest_data(path) if path.exists() else None
        if stored and len(stored["Rows"]) == len(stored["Jobs"]):
            b.require(stored["Plan"] == plan, "补测清单与轮转结果不一致")
            manifest = stored
        else:
            manifest, _ = b.batch(child, plan)
            if budget is not None:
                budget -= manifest["Launched"]
        b.require(manifest["Runtime"].get("CardDataSha256", data_sha) == data_sha and
                  manifest["Runtime"]["AssemblySha256"] == digest and
                  all(r.get("Assembly") in (None, assembly) for r in manifest["Rows"]), "补测期间程序集变化")
        runs, unplayed, repeated = audit.collect([folder], tasks, assembly, problems, counts)
        duplicates += repeated
        for row in runs:
            if row["标识"] in records:
                duplicates += 1
            else:
                records[row["标识"]] = row
        rounds.append(dict(目录=str(folder), 种子=plan["Seeds"][0], 席位=plan["SubjectSeats"][0],
                           已运行=len(manifest["Rows"]), 未完成=len(unplayed)))
        if unplayed:
            reason = "本次预算用完"
            break
    pending, active = gaps(tasks, records, problems, opts, counts)
    issues = isolate(out, problems, engine)
    report = dict(停止原因=reason, 程序集=assembly, 历史有效局=len(previous), 新增有效局=len(records)-len(previous),
                  去重局=duplicates, 轮次=rounds, 异常=issues, 剩余任务=pending, 可调度=len(active))
    b.save(out / "补测报告.json", report)
    for label, rows in (("剩余任务", pending), ("异常回归", issues)):
        path = out / (label + ".csv")
        path.unlink(missing_ok=True)
        pool.table(path, rows)
    print(f"{reason}，新增有效局 {len(records)-len(previous)}，异常 {len(issues)}，剩余 {len(pending)} 项。")
    return int(bool(issues))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("history", nargs="+", type=Path, help="首目录含全卡池扫描结果，之后可附加其他探索批次")
    parser.add_argument("-o", "--out", required=True, type=Path)
    parser.add_argument("--cards", default="", help="逗号分隔的牌号")
    parser.add_argument("--branch")
    parser.add_argument("--effect")
    parser.add_argument("--partner-deck", help="优先改用扫描得到的配合卡组 ID")
    parser.add_argument("--opponents", nargs="+", default=["white-anglican", "green-black-renown", "red-monastery"])
    parser.add_argument("--seed", type=int, default=901)
    parser.add_argument("--rounds", type=int, default=3)
    parser.add_argument("--limit", type=int, default=4)
    parser.add_argument("--attempts", type=int, default=4)
    parser.add_argument("--asserted", action="store_true", help="已有结算仍可补测，直到有实战断言")
    parser.add_argument("--play-coverage", action="store_true", help="只补任一席均未成功 PlayCard 的牌号")
    parser.add_argument("--target-opening", action="store_true", help="按牌号和轮次选择有利于起手的洗牌种子")
    parser.add_argument("--full", action="store_true")
    b.add_options(parser)
    try:
        raise SystemExit(run(parser.parse_args()))
    except (*b.BAD_DATA, subprocess.SubprocessError) as exc:
        parser.error(str(exc))
