"""One-action timing trials. Only terminal deltas are rewards. No live policy changes."""
import argparse
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
import gzip
import json
from pathlib import Path
import sys

import bot_batch as b
import bot_win_train as w
from bot_covert_threat import ThreatBook, code


def freeze(m, seed, count):
    files = [Path(__file__), Path(w.__file__), Path(__file__).with_name("bot_covert_threat.py"),
             b.ROOT/"Cards/card_templates.json", b.ROOT/"Script/IO/BotDeckCatalog.cs"]
    return dict(seed=seed, starts=count, assembly=m.assembly, cards=m.cards, decks=m.decks,
                engine=b.sha(m.engine.read_bytes()), opponents=w.TRAIN, unused=w.HELD,
                tools={f.name:b.sha(f.read_bytes()) for f in files})


def collect(m, jobs, workers):
    def collect_one(case):
        i, seat, job = case
        prefix = f"{i:04}/"
        base = m.run(prefix+"base", job, seat, "timing-collect", timing_trace=True)
        b.require("error" not in base, prefix+str(base.get("error")))
        if i < 4:
            off = m.run(prefix+"off", job, seat, "off", timing_trace=True)
            b.require(all(base[k] == off.get(k) for k in ("winner","actionHash","decisionHash")),
                      prefix+"baseline mismatch")
            if base["packets"]:
                packet = base["packets"][0]
                same = m.run(prefix+"same", job, seat, "timing-same", packet, timing_trace=True)
                w.check(base, same, packet, "same")
        return len(base["packets"])
    with ThreadPoolExecutor(workers) as pool:
        for i,n in enumerate(pool.map(collect_one,jobs),1):
            print("base",i,n,flush=True)

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out", type=Path)
    parser.add_argument("--seed", type=int, default=781000)
    parser.add_argument("--starts", type=int, default=40)
    parser.add_argument("--workers", type=int, default=5)
    args = parser.parse_args()
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=False)
    m = w.Match(out, b.engine_path())
    jobs = w.get_cases(args.seed,args.starts,w.TRAIN,"training")
    b.save(out/"manifest.json",freeze(m,args.seed,args.starts))
    collect(m,jobs,args.workers)

