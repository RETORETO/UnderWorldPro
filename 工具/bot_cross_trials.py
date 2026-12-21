"""Freeze one decision per start before comparing outcomes. Use after bot_cross_starts.py."""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import argparse
import time
import bot_cross_options as options
import bot_cross_starts as starts
import bot_district_pivots as pivots
import bot_timing_study as study
import bot_batch as b
import bot_win_train as w
import bot_district_batch as batch


def play(m, row):
    job, seat, deck = row["job"], row["seat"], row["deck"]
    seed = job["Seed"]
    folder = f"{deck}/{seed}"
    base = study.baseline(m.out/folder/"base", job)
    item = dict(deck=deck, seed=seed, seat=seat, first=job["FirstPlayer"]==seat,
                opponent=job["Seats"][2-seat]["Id"], base=w.reward(base["winner"],seat),
                baseHash=base["reportSha"])
    if not row["option"]:
        return item
    x = row["option"]
    p = x["packet"]
    item.update({k:v for k,v in x.items() if k!="packet"})
    try:
        alt = batch.checked(m,folder+"/branch",job,seat,"timing-alternate",p)
        w.check(base,alt,p,"alternate")
        index = p["Index"]
        action = b.load(Path(alt["path"]))["ActionDecisions"][index]
        b.require(action["Seat"]==seat and (action["SelectedKind"],action["SelectedArguments"] or [])==
                  (p["AltKind"],p["AltArgs"]), "selected action mismatch")
        if x["family"].startswith("wait-") or x["family"]=="conceal":
            item["later"] = study.after(dict(x,seat=seat),m.out/folder/"branch",alt)
        first = next(i for i,(a,z) in enumerate(zip(base["actions"],alt["actions"])) if a!=z)
        item.update(gain=w.reward(alt["winner"],seat)-item["base"],altHash=alt["reportSha"],
                    prefix=b.sha(b.encode(base["actions"][:first])))
    except (ValueError,TypeError,IndexError,KeyError,OSError,StopIteration) as e:
        item["error"] = repr(e)
    return item


def run(root, workers, wait):
    m = starts.setup(root)
    book = study.ThreatBook()
    def verify():
        starts.setup(root)
        files = [Path(__file__), Path(options.__file__), Path(pivots.__file__),
                 Path(study.__file__), Path(batch.__file__), Path(b.__file__),root/"run.json"]
        cfg = {p.name:b.sha(p.read_bytes()) for p in files}
        frozen = root/"selection.json"
        if not frozen.exists():
            b.save(frozen,cfg)
        b.require(b.load(frozen)==cfg,"selection drift")
    verify()
    def select(row):
        folder = root/row["deck"]/str(row["job"]["Seed"])/"base"
        return dict(row,option=options.choose(folder,row["seat"],book))
    with ThreadPoolExecutor(workers) as pool:
        for n in range(24):
            source = root/f"starts-{n:02}.json"
            dest = root/f"results-{n:02}.json"
            if dest.exists():
                continue
            while not source.exists():
                if not wait:
                    return
                time.sleep(10)
            verify()
            target = root/f"selected-{n:02}.json"
            if not target.exists():
                rows = [select(r) for r in b.load(source)]
                b.save(target,rows)
            rows = b.load(target)
            b.require([{k:v for k,v in r.items() if k!="option"} for r in rows]==b.load(source),
                      "start mismatch")
            results = list(pool.map(lambda r:play(m,r),rows))
            verify()
            b.save(dest, results)
            print(n, sum("gain" in r for r in results),sum("error" in r for r in results),flush=True)


if __name__=="__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    parser.add_argument("--workers",type=int,default=4)
    parser.add_argument("--wait",action="store_true")
    args = parser.parse_args()
    run(args.root.resolve(),args.workers,args.wait)
