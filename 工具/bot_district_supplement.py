"""Replace excluded starting slots with fresh seeds. Keep original exclusions for audit."""
from pathlib import Path
import argparse
import os
from bot_district_batch import b, w, collector, collect_one, branch, review, pivots, ThreatBook


def run(root):
    cfg=b.load(root/"run.json")
    errors=b.load(root/"excluded.json")
    starts=cfg["starts"]
    book=ThreatBook()
    os.environ["UW_TIMING_REPORT_DIR"]=str(root/"reports")
    folder=root/"supplement"
    m=w.Match(folder,b.engine_path())
    def check():
        base=collector.freeze(m,cfg["seed"],starts)
        b.require(all(b.encode(v)==b.encode(cfg[k]) for k,v in base.items()) and
                  m.assembly==b.sha(b.DLL.read_bytes()) and m.cards==b.card_data_sha(),"different runtime")
        for name,sha in cfg["scripts"].items():
            b.require(b.sha(Path(__file__).with_name(name).read_bytes())==sha,"different selection code")
    check()
    cases=[]
    for error in errors:
        if error["stage"]!="base":
            continue
        index=error["seed"]-cfg["seed"]
        seed=cfg["seed"]+starts+index
        seat,job=w.make_game(seed,index,w.TRAIN,"training")
        old=b.load(root/f"{index//100:02}"/f"{index%100:04}"/"base/input.json")
        b.require(dict(old,Seed=seed)==job,"different matchup")
        cases.append((index,seat,job))
    b.save(folder/"cases.json",cases)
    selected=[]
    for case in cases:
        i,seat,job=case
        collect_one(m,case,False)
        x=pivots.select(folder/f"{i:04}/base",seat,book)
        if x:
            selected.append(dict(i=i,job=job,seat=seat,**x))
    b.save(folder/"pivots/selected.json",selected)
    pairs=[branch(m,x) for x in selected]
    check()
    b.save(folder/"pivots/pairs.json",pairs)
    print(len(cases),review.review(folder))


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root",type=Path)
    run(parser.parse_args().root.resolve())
