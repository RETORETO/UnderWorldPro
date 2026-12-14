"""从旧的探索清单按原输入复测失败局及受影响牌表，生成新版本专属回执。"""
import argparse
import csv
from pathlib import Path

import bot_batch as b


def select(manifest, decks):
    plan = manifest["Plan"]
    b.require(plan["Purpose"] == "exploration" and plan.get("ExplorationPairs"), "只接受全池探索清单")
    jobs = {j["Id"]: j for j in manifest["Jobs"]}
    rows = {r["Id"]: r for r in manifest["Rows"]}
    b.require(set(rows) == set(jobs), "旧清单仍有未运行任务，先完成原定队列")
    failed = {uid for uid, r in rows.items() if not r["OK"]}
    def subset(pairs):
        result = dict(plan, ExplorationPairs=pairs)
        if "OpeningSeeds" in plan:
            codes = {key for pair in pairs for key in (pair[0], b.opening_key(pair))}
            result["OpeningSeeds"] = {k: s for k, s in plan["OpeningSeeds"].items() if k in codes}
        return result
    pairs = []
    for pair in plan["ExplorationPairs"]:
        if any(p["Id"] in decks for p in pair[1:3]) or (failed and any(
                j["Id"] in failed for j in b.schedule(subset([pair])))):
            pairs.append(pair)
    if not pairs:
        return None
    result = dict(subset(pairs), PreviousInputSha256=manifest["InputSha256"])
    result.pop("PoolSha256", None)
    chosen = b.schedule(result)
    b.require(failed <= {j["Id"] for j in chosen} and all(jobs.get(j["Id"]) == j for j in chosen),
              "复测必须包含所有失败输入，不能变更种子、卡组、席位或目标")
    return result


def run(args):
    engine = b.prepare(args)
    dest = args.out.resolve()
    src = args.source.resolve()
    b.require(src != dest, "请保留原始批次，另选复测目录")
    prior = b.manifest_data(src / "manifest.json")
    plan = select(prior, set(args.decks))
    b.require(plan, "该批没有匹配的牌表或失败记录")
    stamp = b.fingerprint(b.schedule(plan), plan)
    old_decks = prior["Runtime"]["Decks"]
    for key, digest in stamp["Decks"].items():
        # 在隔离的项目副本中运行时，旧清单里的相对路径对应原项目的绝对路径。
        # 任务输入已逐字节比对，仍需核对完整相对路径及内容摘要。
        previous = old_decks.get(key)
        if previous is None and Path(key).is_absolute():
            matches = [value for path, value in old_decks.items()
                       if not Path(path).is_absolute() and Path(key).parts[-len(Path(path).parts):] == Path(path).parts]
            if len(matches) == 1:
                previous = matches[0]
        b.require(previous == digest, f"原始牌表内容已改变，无法按原输入复测 {key}")
    child = argparse.Namespace(**{**vars(args), "engine": engine, "no_build": True})
    current, _ = b.batch(child, plan)
    previous = {r["Id"]: r for r in prior["Rows"]}
    results = []
    for row in current["Rows"]:
        uid = row["Id"]
        old = previous[uid]
        raw = src / "matches" / f"{uid}.json"
        match = {}
        if old.get("ReportSha256"):
            b.require(b.sha(raw.read_bytes()) == old["ReportSha256"], "原始对局已变更")
            match = b.load(raw)
        delta = None
        if row["OK"] and match:
            after = b.load(dest / row["Report"])
            b.require(after["DeckSha256"] == match["DeckSha256"], "复测牌表与原局不一致")
            delta = b.compare(match, after)
        results.append(dict(输入=uid, 原通过=old["OK"], 复测通过=row["OK"], 原拒绝=old.get("Rejections"),
                            复测拒绝=row.get("Rejections"), 原因=match.get("LastRejection") or old.get("Error"),
                            首差异=delta, 原程序集=old.get("Assembly"), 复测程序集=row.get("Assembly"),
                            复测错误=row.get("Error")))
    b.save(dest / "差异回归.json", results)
    if results:
        with (dest / "差异回归.csv").open("w", encoding="utf-8-sig", newline="") as stream:
            writer = csv.DictWriter(stream, fieldnames=list(results[0]))
            writer.writeheader()
            writer.writerows(results)
    print("旧局异常", sum(not r["原通过"] for r in results), "复测异常", sum(not r["复测通过"] for r in results),
          "待运行", current["Remaining"])
    return int(any(not r["复测通过"] for r in results) or bool(current["Remaining"]))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("--decks", nargs="+", default=[], help="同时复测涉及这些牌表 ID 的所有原始任务")
    parser.add_argument("-o", "--out", required=True, type=Path)
    b.add_options(parser)
    raise SystemExit(run(parser.parse_args()))
