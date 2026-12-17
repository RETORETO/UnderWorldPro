"""从完整天使落点训练组复用同条件基线，分别检验找盾、保护天使的出牌顺序、长老与主教。"""
import argparse
from pathlib import Path

import bot_batch as b


def run(parent, workers):
    source = parent / "tenure"
    base = b.manifest_data(source / "manifest.json")
    plan = base["Plan"]
    b.require(plan["Purpose"] == "training" and plan["Subject"]["Id"] == "white-anglican"
              and plan["Subject"]["StrategyVersion"] == "angel-score" and not base["Remaining"]
              and len(base["Rows"]) == len(base["Jobs"]) and all(r["OK"] for r in base["Rows"]), "需要完整圣公会训练组")
    rows = {r["Id"]: r for r in base["Rows"]}
    for suffix in ("shield", "cover", "support"):
        dest = parent / suffix
        variant = dict(plan, Candidate={"StrategyVersion": "angel-" + suffix})
        jobs = b.schedule(variant)
        runtime = b.fingerprint(jobs, variant)
        b.require(runtime == base["Runtime"], "运行环境变化，不能沿用基线")
        # 将同一用途和完全相同输入的回执交给续跑入口重新验证。原始数据保留在源目录。
        if not (dest / "manifest.json").exists():
            b.save(dest / "manifest.json", dict(Version=1, Plan=variant, Runtime=runtime,
                   InputSha256=b.sha(b.encode([variant, runtime])), Jobs=jobs, Rows=[], Remaining=len(jobs)))
        existing = b.manifest_data(dest / "manifest.json")
        b.require(existing["Plan"] == variant and existing["Runtime"] == runtime, "目标目录属于另一批实验")
        for j in jobs:
            if j["Variant"] != "baseline":
                continue
            uid = j["Id"]
            row = rows[uid]
            b.verify_receipt(source, j, base, row)
            if (dest / "receipts" / (uid + ".json")).exists():
                continue
            for folder, ext in (("inputs", ".json"), ("matches", ".json"), ("runner", ".json"), ("runner", ".log")):
                path = Path(folder) / (uid + ext)
                b.save(dest / path, (source / path).read_bytes())
            b.save(dest / "receipts" / (uid + ".json"), dict(row, Log=str(dest / "runner" / (uid + ".log"))))
        parser = argparse.ArgumentParser()
        b.add_options(parser)
        opts = parser.parse_args(["--no-build", "--resume", "--jobs", str(workers)])
        opts.out = dest
        result, _ = b.batch(opts, variant)
        b.require(not result["Remaining"] and all(row["OK"] for row in result["Rows"]), "分项未完整通过")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("parent", type=Path)
    parser.add_argument("--jobs", type=int, choices=range(1, 9), default=5)
    args = parser.parse_args()
    run(args.parent.resolve(), args.jobs)
