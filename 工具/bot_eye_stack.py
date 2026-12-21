"""Paired diagnostic restricted to prior early stack activations, no training labels."""
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
import argparse
import bot_batch as b
import bot_win_train as w
from bot_timing_study import frames, code
from bot_eye_policy import audit

SAFE=set("LC013 JC079 XG022 XQ028 XQ029 JZ047 JC076 LC011 XG036 JZ040 JZ032".split())


def run(root):
    prior=root/"eye"
    m=w.Match(root,b.engine_path())
    cfg=b.load(root/"manifest.json")
    b.require(m.cards==cfg["cards"] and m.decks==cfg["decks"],"deck or card drift")
    trial=root/"stack"
    trial.mkdir(exist_ok=False)
    events=b.load(prior/"events.json")
    cases=[]
    for i,seat,job in w.get_cases(cfg["seed"],cfg["starts"],w.TRAIN,"training"):
        ids={e["index"] for e in events if e["seed"]==job["Seed"] and e["mode"]=="cover"
             and e["card"]=="XQ029" and e["stack"] and not e["due"]}
        if not ids:
            continue
        for f in frames(prior/f"{i:04}/cover",seat):
            if f["index"] not in ids or len(f["stack"])!=1:
                continue
            s=f["stack"][0]
            if not s["hidden"] and s["effect"] is None and code(s) in SAFE:
                cases.append((i,seat,job))
                break
    b.save(trial/"source.json",dict(cases=cases,assembly=m.assembly,sha=b.sha(Path(__file__).read_bytes())))
    def play(case):
        i,seat,job=case
        prefix=f"stack/{i:04}/"
        old=b.load(prior/f"{i:04}/cover/receipt.json")
        base=m.run(prefix+"cover",job,seat,"timing-cover",timing_trace=True)
        b.require(all(base.get(k)==old[k] for k in ("actionHash","decisionHash","winner")), "baseline drift")
        alt=m.run(prefix+"stack",job,seat,"timing-stack",timing_trace=True)
        # Both arms already change original decisions. Compare each against the original prefix.
        from bot_timing_study import baseline
        original=baseline(root/f"{i:04}/base",job)
        for result in (base,alt):
            audit(result,seat,original)
        return dict(i=i,seat=seat,seed=job["Seed"],changed=base["actionHash"]!=alt["actionHash"],
                    gain=w.reward(alt["winner"],seat)-w.reward(base["winner"],seat))
    with ThreadPoolExecutor(6) as pool:
        results=list(pool.map(play,cases))
    b.require(b.sha(b.DLL.read_bytes())==m.assembly and m.cards==b.card_data_sha(),"build drift")
    b.save(trial/"games.json",results)
    print(results)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    run(parser.parse_args().root.resolve())
