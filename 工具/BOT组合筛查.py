"""精简 3A。只跑索引与既有固定回归，冻结待验清单，不启动探索对战。"""
import argparse
import csv
import re
import subprocess
import sys
from collections import Counter
from pathlib import Path

import bot_batch as b
import bot_interactions as scan
from BOT组合核查 import fixed

GENERATED = b.ROOT / "文档/进度与核查/规则契约/生成"


def inputs(args, out):
    folder = out / "原始"
    engine = b.prepare(args)
    for name, flags in [
        ("pool-run", ["--only=BotPoolTests", f"--bot-pool={folder / 'pool.json'}"]),
        ("fixed", ["--only=BotCombinationTests,BotComboLoopTests", "--effect-trace"]),
    ]:
        _, log, ok = b.run_suite(engine, folder / name, flags, args.timeout)
        b.require(ok, f"引擎未完成，见 {log}")
    return folder


def load_index():
    fp = b.load(GENERATED / "fingerprint.json")
    path = GENERATED / "card-abilities.csv"
    b.require(b.sha(path.read_bytes()).lower() == fp["artifacts"][path.name], "能力表指纹不符")
    for name, digest in fp["inputs"].items():
        if name.startswith("Cards/"):
            b.require(b.sha((b.ROOT / name).read_bytes()).lower() == digest,
                      f"卡片输入已变化，请更新规则契约导出后再筛查 {name}")
    with path.open(encoding="utf-8-sig") as stream:
        return list(csv.DictReader(stream)), fp["artifacts"][path.name]


def enrich(cards):
    seen = set()
    for base in ("PlayerCards", "CouncilCards"):
        for path in sorted((b.ROOT / "Cards/Data" / base).rglob("*.tres")):
            code = path.stem.split("_")[0]
            if code not in cards:
                continue
            b.require(code not in seen, f"资源牌号不唯一 {code}")
            seen.add(code)
            text = path.read_text(encoding="utf-8-sig")
            attrs = dict(re.findall(r'^(CardName|Organization|SubCategories) = (.*)$', text, re.M))
            card = cards[code]
            card["Organization"] = attrs.get("Organization", "").strip('"')
            card["Traits"] = re.findall(r'"([^"]+)"', attrs.get("SubCategories", ""))
            if card["Kind"] == "council":
                card["Name"] = attrs.get("CardName", code).strip('"')
    b.require(seen == set(cards), f"未找到资源 {sorted(set(cards) - seen)}")


def validate(pool, run, report):
    b.require(pool["Assembly"] and pool["Assembly"] == run["assemblyId"] == report["assemblyId"], "回归和扫描版本不一致")
    for data in (run, report):
        b.require(data["ok"] and data["status"] == "completed" and data["casesPassed"] and not any(
            data[k] for k in ("casesFailed", "casesKnownFailed", "engineErrors")), "引擎报告有异常")
    b.require({s["name"] for s in run["suites"]} == {"BotPoolTests"}, "缺少卡池扫描")
    b.require({"BotCombinationTests", "BotComboLoopTests"} <= {s["name"] for s in report["suites"]}, "缺少组合回归")
    return fixed(report)


def table(path, rows):
    if not rows:
        path.write_bytes(b"")
        return
    with path.open("w", encoding="utf-8-sig", newline="") as stream:
        w = csv.DictWriter(stream, fieldnames=list(rows[0]))
        w.writeheader()
        w.writerows(rows)


def line(row, cards, status):
    return dict(类型=row.kind, 牌号=" × ".join(row.codes), 牌名=" × ".join(cards[c]["Name"] for c in row.codes),
                机制=row.group, 风险分=row.score, 状态=status, 关系路径=row.path, 建议对照=row.check, 已有用例=row.prior)


def export(out, folder):
    pool, run, report = (b.load(folder / name) for name in ("pool.json", "pool-run.json", "fixed.json"))
    pairs, loops = validate(pool, run, report)
    existing = {tuple(sorted(p["牌号"].split(" × "))): p["用例"] for p in pairs}
    index, index_hash = load_index()
    cards, modes = scan.catalog(pool, index)
    enrich(cards)
    edges = list(scan.relationships(cards, modes))
    rows = list(scan.candidates(edges, modes, existing))
    b.require(len({(r.kind, r.path) for r in rows}) == len(rows), "重复路径")
    calls = Counter(e.src.key for e in edges)
    listens = Counter(e.dst.key for e in edges)
    table(out / "模式索引.csv", [
        dict(模式=m.key, 牌名=cards[m.code]["Name"], 类别=cards[m.code]["Kind"], 来源=m.origin, 时机=m.timing,
             来源区=m.zones, 目标=m.target, 前置=m.condition, 限自身=m.only_self, 排除自身=m.excludes_self,
             动作=" | ".join(f"{v}({a})" for v, a in m.actions), 发出=calls[m.key], 接收=listens[m.key])
        for m in modes])
    prior = Counter(r.prior for r in rows if r.prior)
    table(out / "已有组合.csv", [dict(p, 同牌号候选路径=prior[p["用例"]]) for p in pairs])
    table(out / "已有循环.csv", loops)
    found = []
    for method, (label, chain) in scan.KNOWN.items():
        codes = [s.split("_")[0] for s in chain]
        b.require(method in {t["用例"] for t in loops}, f"循环基准缺用例 {method}")
        found.append(dict(原组合=label, 连接点=" × ".join(sorted(codes)), 找到闭合路径=prior[method],
                          对照用例=method, 范围="仅比较连接点，完整启动条件由固定用例验证"))
    blocked = "TestPoison_BQ082_ScholarsOnly"
    b.require(blocked in {t["用例"] for t in loops} and not any(
        e.src.code == e.dst.code == "BQ082" and e.event == "EnterTrigger" for e in edges),
        "毒药专家不能复活学者，须通过双专家阻断回归")
    found.append(dict(原组合="双毒药专家", 连接点="BQ082", 找到闭合路径=0, 对照用例=blocked,
                      范围="官方补丁反例，墓地学者不可选"))
    table(out / "循环对照.csv", found)
    counts, tasks, full = {}, [], []
    reserved = set(existing)
    for _, chain in scan.KNOWN.values():
        codes = {s.split("_")[0] for s in chain}
        reserved.update(r.key for r in rows if set(r.codes) <= codes)
    for kind, limit in scan.LIMITS.items():
        group = [r for r in rows if r.kind == kind]
        todo = scan.shortlist([r for r in group if r.key not in reserved], limit)
        keys = {r.key for r in todo}
        b.require(len(keys) == len(todo) <= limit and not keys.intersection(r.key for r in group if r.prior),
                  "超限或重复占用名额 " + kind)
        counts[kind] = dict(路径=len(group), 不同牌号组=len({r.key for r in group}),
                            已有同组=len({r.key for r in group if r.prior}), 入选=len(todo), 上限=limit)
        for r in todo:
            tasks.append(dict(序号=len(tasks)+1, **line(r, cards, "待验证")))
        reserved.update(keys)
        picked = set(todo)
        for r in sorted(group, key=lambda x: (-x.score, x.path)):
            status = "已有连接点" if kind == "循环" else "已有同牌号"
            full.append(line(r, cards, status if r.prior else "待验证" if r in picked else "仅归档"))
    by_card = Counter(m.code for m in modes)
    related = Counter(c for r in rows for c in r.codes)
    selected = Counter(c for r in tasks for c in r["牌号"].split(" × "))
    table(out / "逐牌范围.csv", [
        dict(牌号=c, 牌名=card["Name"], 类型=card["Kind"], 模式数=by_card[c], 候选路径=related[c],
             入选=selected[c], 范围="待验证" if selected[c] else "未入选" if related[c] else "未生成候选")
        for c, card in sorted(cards.items())])
    table(out / "冻结清单.csv", tasks)
    table(out / "候选明细.csv", full)
    table(out / "机制分布.csv", [
        dict(类型=k, 机制=g, 原始路径=n, 入选=sum(t["类型"] == k and t["机制"] == g for t in tasks))
        for (k, g), n in sorted(Counter((r.kind, r.group) for r in rows).items())])
    manifest = dict(版本=pool["Assembly"], 能力表=index_hash, 卡池=b.sha((folder / "pool.json").read_bytes()),
                    筛查脚本={p.name: b.sha(p.read_bytes()) for p in (Path(__file__), Path(scan.__file__))},
                    基础卡=len(pool["Cards"]), 转变面=len(pool["Forms"]),
                    秘社=sum(c["Kind"] == "council" for c in cards.values()),
                    模式数=len(modes), 无平铺动作=sum(not m.actions for m in modes),
                    关系涉及牌号=len(related),
                    已有组合=len(pairs), 已有循环用例=len(loops), 固定通过=report["casesPassed"],
                    已有循环连接点命中=sum(bool(r["找到闭合路径"]) for r in found),
                    入选牌号数=len(selected),
                    统计=counts, 清单摘要=b.sha((out / "冻结清单.csv").read_bytes()),
                    任务=tasks)
    b.save(out / "冻结清单.json", manifest)
    print(f"{len(cards)} 个牌面，{len(modes)} 个模式，固定通过 {report['casesPassed']} 例")
    print(counts)
    return manifest


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("-o", "--out", required=True, type=Path, help="每轮使用新目录，已有清单不覆盖")
    p.add_argument("--engine", type=Path)
    p.add_argument("--timeout", type=int, default=360)
    p.add_argument("--reuse", type=Path, help="只复核已保存的同次输入目录，使用其中的卡池和固定报告")
    args = p.parse_args()
    args.no_build, args.budget = False, None
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=True)
    b.require(not any(out.iterdir()), "输出目录非空，已冻结的结果不能覆盖")
    export(out, args.reuse.resolve() if args.reuse else inputs(args, out))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, KeyError, subprocess.SubprocessError) as err:
        sys.exit(f"组合筛查失败 {err}")
