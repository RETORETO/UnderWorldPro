"""Offline win-rate fit from one verified, legal action change per game."""
import argparse
import collections as C
from concurrent.futures import ThreadPoolExecutor
import json
import os
from pathlib import Path
import random
import re
import subprocess
import time

import bot_batch as b

TRAIN = ("green-black-renown", "red-black-bell", "red-monastery",
         "black-purple-criminals", "yellow-white-spells")
HELD = ("grey-white-exposure", "purple-matriarch")
STRATEGIES = {"white-anglican": "angel-tenure", "green-black-renown": "renown-victory",
              "red-black-bell": "curve-patient-eye"}
FAMILIES = ("response", "economy", "deployment")
JOB = re.compile(r"^P([12]) (\w+) (.*) -> [0-9]+/\w+/[0-9]+$")


def make_game(seed, index, decks, purpose="training"):
    seat = 1 + index // 2 % 2
    first = 1 + index % 2
    def profile(deck):
        return dict(Id=deck, Difficulty="Medium", StrategyVersion=STRATEGIES.get(deck, "baseline"))
    profiles = [profile("white-anglican"), profile(decks[index // 4 % len(decks)])]
    if seat == 2:
        profiles.reverse()
    return seat, dict(Seed=seed, FirstPlayer=first, Purpose=purpose, Full=True, Seats=profiles)


class Match:
    def __init__(self, out, engine):
        self.out, self.engine = out, engine
        self.cards = b.card_data_sha()
        self.assembly = b.sha(b.DLL.read_bytes())
        self.decks = {b.deck_key(str(p)): b.sha(p.read_bytes()) for p in (b.ROOT / "Decks").glob("*.json")}

    def run(self, name, job, seat, mode, target=None, weights=None, *, timing_trace=False):
        root = self.out / name
        root.mkdir(parents=True, exist_ok=True)
        try:
            source, control = root / "input.json", root / "control.json"
            b.save(source, job)
            b.save(control, dict(Seat=seat, Mode=mode, Target=target, Weights=weights))
            result = control.with_suffix(".json.result")
            result.unlink(missing_ok=True)  # stale receipts cannot qualify
            env = dict(os.environ, UW_WIN_BRANCH=str(control), TEST_BUFFER_LOG="1")
            if timing_trace:
                env["UW_NN_TRACE_DIR"] = str(root.resolve())
                env.pop("UW_NN_COMPARE_DIR", None)
                if mode == "off":
                    env.pop("UW_WIN_BRANCH", None)
            cmd = [str(self.engine), "--headless", "--path", str(b.ROOT),
                   "res://Scenes/TestsRunner.tscn", "--", "--only=BotBugScreenTests",
                   f"--bot-experiment={source}", f"--report={root / 'suite.json'}"]
            start = time.monotonic()
            try:
                rr = subprocess.run(cmd, cwd=b.ROOT, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                    env=env, timeout=130)
            except subprocess.TimeoutExpired as ex:
                (root / "runner.log").write_bytes(ex.stdout or b"")
                raise ValueError("engine timeout") from ex
            log = root / "runner.log"
            log.write_bytes(rr.stdout)
            paths = b.match_paths(log)
            b.require(rr.returncode == 0 and len(paths) == 1 and b.load(root / "suite.json").get("ok"),
                      f"invalid engine run ({rr.returncode})")
            b.verify_payment_log(rr.stdout)
            path = Path(paths[0])
            report = b.load(path)
            runtime = dict(AssemblySha256=self.assembly, Decks=self.decks)
            b.validate(report, dict(Input=job, Id=b.sha(b.encode(job))), runtime)
            d = dict(seat=seat, winner=report["Result"]["Winner"], path=str(path),
                     actions=report["Actions"], actionHash=report["ActionsSha256"],
                     decisionHash=report["DecisionsSha256"], decks=report["DeckSha256"],
                     elapsed=round(time.monotonic()-start, 2), packets=[] if timing_trace and mode == "off" else b.load(result),
                     reportSha=b.sha(path.read_bytes()))
            b.save(root / "receipt.json", {k: v for k, v in d.items() if k not in ("packets", "actions")})
            return d
        except (ValueError, KeyError, TypeError, OSError) as err:
            bad = dict(error=str(err), name=name)
            b.save(root / "error.json", bad)
            return bad


def accepted(line, seat, kind, args):
    m = JOB.fullmatch(line)
    return m and int(m[1]) == seat and m[2] == kind and json.loads(m[3]) == args


def check(base, rerun, packet, mode):
    b.require("error" not in base and "error" not in rerun, base.get("error") or rerun.get("error"))
    b.require(base["decks"] == rerun["decks"], "deck mismatch")
    b.require(len(rerun["packets"]) == 1, "override checkpoint mismatch or unavailable")
    actual = rerun["packets"][0]
    b.require(actual == {**packet, "Selected": True}, "override receipt mismatch")
    if mode == "same":
        b.require(all(base[k] == rerun[k] for k in ("actionHash", "decisionHash", "winner")),
                  "same-action replay changed")
    else:
        first = next(((x, y) for x, y in zip(base["actions"], rerun["actions"]) if x != y), None)
        b.require(first and accepted(first[0], base["seat"], packet["BaseKind"], packet["BaseArgs"])
                  and accepted(first[1], base["seat"], packet["AltKind"], packet["AltArgs"]),
                  "first effective action or prior choice/action prefix mismatch")
    return True


def reward(winner, seat):
    return .5 if winner == 0 else float(winner == seat)


def get_cases(start, count, decks, purpose):
    return [(i, *make_game(start+i, i, decks, purpose)) for i in range(count)]


def fit(rows):
    counts = C.Counter()
    sums = C.Counter()
    for row in rows:
        ctx = row["context"]
        for cell in (ctx, "|".join(ctx.split("|")[:2])):
            counts[cell] += 1
            sums[cell] += row["gain"]
    # Shrink on signed terminal deltas. Back off to the same directed action and window.
    return {r["context"]: sums[key] / (counts[key] + 24)
            for r in rows for ctx in [r["context"]] for coarse in ["|".join(ctx.split("|")[:2])]
            for key in [ctx if counts[ctx] >= 12 else coarse] if counts[key] >= 12}


def summarize(rows):
    return dict(n=len(rows), up=sum(r["gain"] > 0 for r in rows),
                down=sum(r["gain"] < 0 for r in rows),
                mean=sum(r["gain"] for r in rows)/max(1, len(rows)),
                families=dict(C.Counter(r["family"] for r in rows)))


def sample(packets, seed):
    rng = random.Random(seed)
    for family in FAMILIES:
        choices = [p for p in packets if p["Family"] == family]
        if choices:
            # Balance across kinds without over-weighting windows with many targets.
            strata = C.defaultdict(list)
            for p in choices:
                strata[(p["BaseKind"], p["AltKind"], p["Phase"])].append(p)
            yield rng.choice(rng.choice(list(strata.values())))


def choose_policy(rows, dev):
    weights = fit(rows)
    probes = []
    # Development veto, not the final result. At most one action per baseline game.
    for cut in (.025, .05, .08, .12):
        picked = {}
        for r in dev:
            weight = weights.get(r["context"], 0)
            if weight >= cut and (r["seed"] not in picked or weight > picked[r["seed"]][0]):
                picked[r["seed"]] = weight, r
        summary = summarize([r for _, r in picked.values()])
        probes.append(dict(cut=cut, **summary))
    supported = [x for x in probes if x["n"] >= 12 and x["n"]*x["mean"] >= 2]
    best = max(supported, key=lambda x: (x["n"]*x["mean"], x["cut"]), default=None)
    return weights, probes, best


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("out", type=Path)
    p.add_argument("--workers", type=int, default=4)
    p.add_argument("--train", type=int, default=235, help="number of training starts, up to 3 labels each")
    p.add_argument("--dev", type=int, default=64)
    p.add_argument("--eval", type=int, default=800)
    p.add_argument("--pilot-only", action="store_true")
    p.add_argument("--seed", type=int, default=507000)
    args = p.parse_args()
    args.out = args.out.resolve()
    args.out.mkdir(parents=True, exist_ok=False)
    m = Match(args.out, b.engine_path())
    b.save(args.out / "manifest.json", dict(cards=m.cards, assembly=m.assembly, engine=str(m.engine),
           tool=b.sha(Path(__file__).read_bytes()), baseSeed=args.seed, train=TRAIN, holdout=HELD,
           workingTree=subprocess.check_output(["git", "diff", "--binary"], cwd=b.ROOT).decode("utf-8", "replace")))
    with ThreadPoolExecutor(args.workers) as pool:
        def collect(tag, cases):
            def one(case):
                i, seat, job = case
                prefix = f"{tag}/{i:04}"
                base = m.run(prefix+"/base", job, seat, "collect")
                return prefix, seat, job, base
            groups = list(pool.map(one, cases))
            print(tag, "baselines",len(groups), "invalid",sum("error" in x[3] for x in groups), flush=True)
            return groups

        def tasks(groups):
            for prefix, seat, job, base in groups:
                if "error" in base:
                    continue
                for packet in sample(base["packets"], job["Seed"]):
                    yield prefix, seat, job, base, packet

        def branch(x):
            prefix, seat, job, base, packet = x
            run = m.run(prefix+"/"+packet["Family"], job, seat, "alternate", target=packet)
            try:
                check(base, run, packet, "alternate")
            except ValueError as err:
                return dict(error=str(err), seed=job["Seed"], family=packet["Family"])
            return dict(seed=job["Seed"], family=packet["Family"], context=packet["Context"],
                        gain=reward(run["winner"], seat)-reward(base["winner"], seat),
                        seat=seat, first=job["FirstPlayer"], base=base["winner"], alt=run["winner"],
                        baseHash=base["actionHash"], altHash=run["actionHash"])

        def label(tag, selections):
            rows, invalid = [], []
            for i, result in enumerate(pool.map(branch, selections), 1):
                (invalid if "error" in result else rows).append(result)
                if i % 20 == 0:
                    b.save(args.out/(tag+".json"),dict(rows=rows, invalid=invalid))
                    print(tag, "attempted",i,"valid",len(rows),"invalid",len(invalid), flush=True)
            b.save(args.out/(tag+".json"),dict(rows=rows, invalid=invalid))
            return rows, invalid

        pilot = collect("pilot", get_cases(args.seed, 20, TRAIN, "training"))
        candidates = list(tasks(pilot))
        # Interleave families and preserve the same treatment path even for unchanged controls.
        candidates = sorted(candidates, key=lambda x: (x[2]["Seed"] % 4,
                            ((x[2]["Seed"]-args.seed)//4)))
        b.require(set(x[4]["Family"] for x in candidates)==set(FAMILIES), "pilot found no candidate for a required family; see baseline error receipts")
        controls = [next(x for x in candidates if x[4]["Family"]==family) for family in FAMILIES]
        control_rows = []
        for prefix, seat, job, base, packet in controls:
            same = m.run(prefix+"/control-"+packet["Family"], job, seat, "same", target=packet)
            check(base, same, packet, "same")
            control_rows.append(dict(seed=job["Seed"], family=packet["Family"], digest=base["actionHash"]))
        b.save(args.out/"controls.json", control_rows)
        rows, rejects = label("pilot-labels", candidates[:40])
        summary = dict(pilot=summarize(rows), pilotInvalid=len(rejects), controls=len(controls))
        b.save(args.out/"summary.json", summary)
        b.require(len(rows)>=36 and len(rows)+len(rejects)==40 and set(r["family"] for r in rows)==set(FAMILIES),
                  "pilot gate: too few valid verified pairs, or missing required families")
        if args.pilot_only:
            return
        train = collect("train", get_cases(args.seed+10000, args.train, TRAIN, "training"))
        train_rows, train_invalid = label("train-labels", tasks(train))
        dev = collect("dev", get_cases(args.seed+20000, args.dev, TRAIN, "training"))
        dev_rows, dev_invalid = label("dev-labels", tasks(dev))
        summary.update(training=summarize(train_rows), development=summarize(dev_rows),
                       trainInvalid=len(train_invalid), devInvalid=len(dev_invalid))
        b.save(args.out/"summary.json", summary)
        b.require(len(train_rows)>=600 and len(train_invalid)*10 <= len(train_rows)+len(train_invalid),
                  "insufficient verified training sample or invalid rate above 10%")
        weights, probes, best = choose_policy(train_rows, dev_rows)
        gate = {k:v for k,v in weights.items() if best is not None and v >= best["cut"]}
        b.save(args.out/"model.json",dict(schema="paired-terminal-v1", weights=weights, gate=gate, dev=probes,
                                        training=summary["training"], chosen=best, cards=m.cards, assembly=m.assembly))
        summary.update(fitted=True, modelCells=len(weights), chosen=best, eligibleCells=len(gate))
        b.save(args.out/"summary.json", summary)
        print("model", summary, flush=True)
        if not gate:
            print("No development-backed override; retain the baseline.", flush=True)
            return

        def evaluate(case):
            i, seat, job = case
            root = f"evaluation/{i:04}"
            base = m.run(root+"/base",job,seat,"policy",weights={})
            model = m.run(root+"/candidate",job,seat,"policy",weights=gate)
            if "error" in base or "error" in model:
                return dict(error=base.get("error") or model.get("error"),seed=job["Seed"])
            try:
                b.require(base["decks"] == model["decks"], "evaluation decks changed")
                if model["packets"]:
                    b.require(len(model["packets"]) == 1, "too many interventions")
                    r = model["packets"][0]
                    pair = next(((x,y) for x,y in zip(base["actions"], model["actions"]) if x != y), None)
                    b.require(pair and accepted(pair[0],seat,r["BaseKind"],r["BaseArgs"]) and
                              accepted(pair[1],seat,r["AltKind"],r["AltArgs"]), "bad evaluation prefix")
                else:
                    b.require(all(base[k]==model[k] for k in ("actionHash","decisionHash","winner")),
                              "silent evaluation change")
            except ValueError as err:
                return dict(error=str(err),seed=job["Seed"])
            return dict(family="all", seed=job["Seed"], seat=seat, first=job["FirstPlayer"],
                        opponent=job["Seats"][2-seat]["Id"], base=base["winner"], alt=model["winner"],
                        changed=bool(model["packets"]), gain=reward(model["winner"],seat)-reward(base["winner"],seat))

        # Calendar/seed source frozen before results; no tuning against these outcomes.
        eval_rows, eval_invalid = [], []
        cases = get_cases(args.seed+40000, args.eval, TRAIN+HELD, "evaluation")
        for i,r in enumerate(pool.map(evaluate,cases),1):
            (eval_invalid if "error" in r else eval_rows).append(r)
            if i%20==0 or i==len(cases):
                b.save(args.out/"evaluation.json",dict(rows=eval_rows,invalid=eval_invalid))
                print("evaluation",i,len(eval_rows),len(eval_invalid),flush=True)
        summary.update(evaluation=summarize(eval_rows), evaluationInvalid=len(eval_invalid),
                       byOpponent={d:summarize([r for r in eval_rows if r["opponent"]==d]) for d in TRAIN+HELD})
        b.save(args.out/"summary.json", summary)


if __name__ == "__main__":
    main()
