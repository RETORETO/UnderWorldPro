"""Balanced timing starts for three player decks. Keep all raw receipts outside the project."""
import argparse
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import os
import shutil
import bot_batch as b
import bot_win_train as w
import bot_timing_collect as collector
from bot_district_batch import checked

SUBJECTS = ("yellow-white-spells", "green-black-renown", "red-black-bell")


def game(deck, i, retry=0, evaluate=False):
    opponents = [d for d in (*w.TRAIN, "white-anglican") if d != deck]
    if evaluate and i >= 600:
        opponents = w.HELD
    seed = (95000000 if evaluate else 94000000) + SUBJECTS.index(deck)*10000 + 2500*retry + i
    seat, job = w.make_game(seed, i, opponents, "evaluation" if evaluate else "training")
    job["Seats"][seat-1].update(Id=deck, StrategyVersion=w.STRATEGIES.get(deck, "baseline"))
    for profile in job["Seats"]:
        if profile["Id"] == "white-anglican":
            profile["StrategyVersion"] = "angel-pivot"
    return seat, job


def setup(root):
    root.mkdir(parents=True, exist_ok=True)
    os.environ["UW_TIMING_REPORT_DIR"] = str(root/"reports")
    m = w.Match(root, b.engine_path())
    cfg = collector.freeze(m, 94000000, 7200)
    cfg.update(subjects=SUBJECTS, opponents=(*w.TRAIN,"white-anglican"),
               scheduler=b.sha(Path(__file__).read_bytes()))
    if not (root/"run.json").exists():
        b.save(root/"run.json", cfg)
    b.require(b.encode(cfg)==b.encode(b.load(root/"run.json")), "experiment drift")
    return m


def collect(root, workers):
    m = setup(root)
    def start(case):
        deck, i = case
        failed = []
        for retry in range(4):
            seat, job = game(deck, i, retry)
            prefix = f"{deck}/{job['Seed']}/"
            try:
                base = checked(m, prefix+"base", job, seat, "timing-collect")
            except ValueError as e:
                failed.append([job["Seed"], str(e)])
                continue
            if i < 4:
                off = checked(m, prefix+"off", job, seat, "off")
                b.require(all(base[k]==off[k] for k in ("winner","decisionHash","actionHash")), "observer drift")
                if base["packets"]:
                    p = base["packets"][0]
                    w.check(base, checked(m,prefix+"same",job,seat,"timing-same",p), p, "same")
            return dict(i=i, deck=deck, seat=seat, job=job, excluded=failed)
        raise ValueError(failed)
    with ThreadPoolExecutor(workers) as pool:
        for n in range(24):
            index = root/f"starts-{n:02}.json"
            if index.exists():
                continue
            b.require(shutil.disk_usage(root).free>5*1024**3,"low disk")
            rows = list(pool.map(start, [(d,i) for i in range(100*n,100*n+100) for d in SUBJECTS]))
            setup(root)
            b.save(index, rows)
            print(n, sum(len(r["excluded"]) for r in rows), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--workers", type=int, default=10)
    args = parser.parse_args()
    collect(args.root.resolve(),args.workers)
