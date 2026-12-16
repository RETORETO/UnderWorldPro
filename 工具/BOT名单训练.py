"""依次初筛内置卡组，仅让训练净分提高且实际决策改变的候选进入三档独立评测。"""
import argparse
import subprocess
from pathlib import Path

import bot_batch as b
from BOT多轮训练 import run, immutable, LEVELS
from BOT冻结版本 import catalog


def matrix(source, ids):
    # 保持样例的训练对手和留出对手相对位置，每套牌表拥有独立种子区间。
    pivot = ids.index(source["Subject"]["Id"])
    for n, subject in enumerate(ids):
        def rotate(names):
            return [ids[(ids.index(k) + n - pivot) % len(ids)] for k in names]
        shift = 100 * n
        hold = source["Holdout"]
        yield dict(source, Subject={"Id": subject}, SearchSeed=source["SearchSeed"] + shift,
                   Opponents=rotate(source["Opponents"]), Seeds=[seed + shift for seed in source["Seeds"]],
                   Holdout=dict(Opponents=rotate(hold["Opponents"]), Seeds=[seed + shift for seed in hold["Seeds"]]))


def screen(args):
    root = args.out.resolve()
    ids = list(catalog())
    requested = args.subjects or ids
    b.require(set(requested) <= set(ids) and len(requested) == len(set(requested)), "卡组名重复或不存在")
    b.require(args.budget is None, "按牌表逐一完成，限制局数请用 BOT多轮训练.py")
    engine = b.prepare(args)
    plans = [p for p in matrix(b.load(args.plan), ids) if p["Subject"]["Id"] in requested]
    b.require((root / "plans.json").exists() == args.resume, "首次使用新目录，恢复时增加 --resume")
    immutable(root / "plans.json", plans)
    reports = {}

    def attempt(plan, train_only):
        key = plan["Subject"]["Id"]
        folder = root / key
        options = argparse.Namespace(**{**vars(args), "out": folder, "engine": engine, "no_build": True,
                                    "train_only": train_only, "unlisted": False, "resume": (folder / "study.json").exists()})
        config = folder / "plan.json"
        immutable(config, plan)
        try:
            report = run(options, plan)
            reports[key] = dict(Status=report["Status"], Games=report["Games"], Error=report.get("Error"),
                                Trained=report.get("Lock", {}).get("Trained", False),
                                Trial=report.get("Lock", {}).get("Trial"), Choices=report.get("Choices", []),
                                Gain=[r["Metrics"]["Gain"] for r in report["Stages"][:len(plan["Seeds"])]])
        except (*b.BAD_DATA, subprocess.SubprocessError) as error:
            reports[key] = dict(Status="invalid", Error=str(error), Trained=False)
        b.save(root / "screen.json", reports)
        print(key, reports[key]["Status"], reports[key].get("Gain"), reports[key].get("Error") or "", flush=True)

    for plan in plans:
        key = plan["Subject"]["Id"]
        # 恢复时已经开始独立评测的必须沿用已锁定版本，避免重置完成报告。
        started = any((root / key / ("evaluation-" + level)).exists() for level in LEVELS)
        attempt(plan, not started)
    if not args.train_only:
        for plan in plans:
            row = reports[plan["Subject"]["Id"]]
            if row["Trained"] and row["Status"] == "trained":
                attempt(plan, False)
    return int(any(r["Status"] == "invalid" for r in reports.values()))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("plan", type=Path, help="使用内置 ID 指定对手的多轮训练计划")
    parser.add_argument("--subjects", nargs="+", help="选定内置 ID，省略时遍历整个名单")
    parser.add_argument("--base", type=Path, help="内置卡组默认读取 Cards/bot_release.json")
    parser.add_argument("--level", choices=LEVELS, default="Normal", help="搜索档位，锁定后仍逐档验证")
    parser.add_argument("--ledger", type=Path, help="所有训练批次共用的样本账本")
    parser.add_argument("-o", "--out", required=True, type=Path)
    parser.add_argument("--train-only", action="store_true")
    b.add_options(parser)
    raise SystemExit(screen(parser.parse_args()))
