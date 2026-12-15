"""一条命令复跑 226 个旧分支、13 个组合开局、固定局面和循环对照。"""
import argparse
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import subprocess
import sys

import BOT全池核查 as audit
import bot_batch as batch
import bot_ten_review as ten


def groups():
    expectations, bindings = audit.catalog()
    selected = ten.review_suites(bindings, expectations)
    combos = {"BotCombinationTests", "BotComboLoopTests"}
    gui = {name for name in selected if "Gui" in name}
    # 连续跑整批 WM 时曾在 Godot 回收托管对象时中止。每组独立进程，不复用上组资源。
    wm = sorted(name for name in selected if name.startswith("WMCardBatch"))
    rest = sorted(selected - combos - gui - set(wm))
    return ([sorted(combos)] + [[name] for name in wm]
            + [rest[i:i+10] for i in range(0, len(rest), 10)] + [sorted(gui)])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("-o", "--out", type=Path, required=True, help="本次运行的新目录")
    parser.add_argument("--jobs", type=int, choices=range(1, 9), default=4)
    parser.add_argument("--timeout", type=int, default=900, help="单个引擎进程的最长秒数")
    parser.add_argument("--engine", type=Path)
    parser.add_argument("--no-build", action="store_true")
    parser.add_argument("--resume", action="store_true", help="复用同版对战回执，固定测试始终重跑")
    args = parser.parse_args()
    out = args.out.resolve()
    if out.exists() and not args.resume and any(out.iterdir()):
        parser.error("输出目录非空，请指定新目录或使用 --resume")
    args.budget = None
    engine = batch.prepare(args)
    tests = out / "fixed"
    tests.mkdir(parents=True, exist_ok=True)
    suites = groups()

    def fixed(pair):
        i, group = pair
        path = tests / f"group-{i:02d}.json"
        log = path.with_suffix(".log")
        with log.open("wb") as stream:
            result = subprocess.run([engine, "--headless", "--quiet", "--path", batch.ROOT,
                                     "res://Scenes/TestsRunner.tscn", "--", "--only=" + ",".join(group),
                                     "--effect-trace", f"--report={path}"], cwd=batch.ROOT,
                                    stdout=stream, stderr=subprocess.STDOUT, timeout=args.timeout)
        batch.require(result.returncode == 0, f"固定测试退出码 {result.returncode}，见 {log}")
        report = batch.load(path)
        actual = {s["name"] for s in report["suites"] if s["status"] == "ok"}
        batch.require(report["ok"] and actual == set(group), f"固定回归遗漏或异常，见 {path}")
        print(f"{path.name} 通过 {report['casesPassed']} 例", flush=True)
        return path

    with ThreadPoolExecutor(max_workers=args.jobs) as workers:
        files = list(workers.map(fixed, enumerate(suites)))

    def tool(script, *flags):
        subprocess.run([sys.executable, "-B", str(Path(__file__).with_name(script)), *flags],
                       check=True, cwd=batch.ROOT)

    for directory, plan in [("review", ten.OPENINGS), ("combo", ten.INDEX.with_name("bot-combo-13.json"))]:
        folder = out / directory
        resume = ["--resume"] if args.resume and (folder / "manifest.json").exists() else []
        tool("BOT全卡池探索.py", "-o", folder, "--no-build", "--engine", engine, "--jobs", str(args.jobs),
             "--timeout", str(args.timeout), "--full", "--explore-group", "4", "--replay-openings",
             "--scenarios", plan, *resume)
    tool("BOT全池核查.py", out / "review", "--require-review", "--combo-batch", out / "combo",
         *(arg for file in files for arg in ("--tests", file)), "-o", out / "验收")


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        sys.exit(f"复核未通过 {error}")
