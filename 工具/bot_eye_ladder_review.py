"""Review the incremental whole-game effects, excluding witness replays and invalid games."""
import argparse
from pathlib import Path
from collections import Counter
import bot_batch as b
from bot_eye_review import events
from bot_eye_ladder import MODES


def compare(rows, left, right):
    valid = [r for r in rows if "error" not in r]
    changes = [r for r in valid if r["changed"][right]]
    b.require(all(r[left]==r[right] or r["changed"][right] for r in valid), "result changed without action")
    return dict(valid=len(valid), invalid=len(rows)-len(valid), score=sum(r[right] for r in valid),
                changed=len(changes), up=[r["seed"] for r in changes if r[right]>r[left]],
                down=[r["seed"] for r in changes if r[right]<r[left]],
                net=sum(r[right]-r[left] for r in changes))


def review(root):
    trial = root/"ladder"
    rows = b.load(trial/"games.json")
    valid = [r for r in rows if "error" not in r]
    modes = ("base",)+MODES
    aggregate = {"base":dict(score=sum(r["base"] for r in valid),valid=len(valid))}
    for prev,mode in zip(modes,MODES):
        aggregate[mode] = compare(rows,prev,mode)
    history = []
    for row in valid:
        for mode in modes:
            path = (root/f'{row["i"]:04}' if mode=="base" else trial/str(row["seed"]))/mode
            history.extend(dict(seed=row["seed"],mode=mode,**event) for event in events(path,row["seat"]))
    for mode in modes:
        arm = [e for e in history if e["mode"]==mode]
        uses = [e for e in arm if e["card"]=="XQ029"]
        aggregate[mode].update(activations=len(uses),early=sum(e["phase"]<5 for e in uses),
                               due=sum(e["due"] for e in uses),
                               shields=dict(Counter(e["body"] for e in arm if e["card"]=="JC078")))
    b.save(trial/"events.json",history)
    b.save(trial/"summary.json",aggregate)
    print(aggregate)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    review(parser.parse_args().root.resolve())
