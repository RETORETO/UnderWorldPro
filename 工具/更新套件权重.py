#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""从最近一次全量报告刷新 `Script/Tests/suite-weights.json`（分片权重）。

为什么权重文件要入库：
    `--shard=i/N` 必须在**任何机器上切出同一份结果**。若各机用自己跑出来的耗时切分，
    就会出现"A 机第 1 片里的套件，B 机第 2 片也有"（重跑）或"两机都没有"（漏跑）。
    所以权重是入库的输入数据，刷新是显式的一步，不是运行时的副作用。

用法：
    python 工具/更新套件权重.py                 # 读 logs/gate-full.json
    python 工具/更新套件权重.py logs/xxx.json    # 指定报告
    python 工具/更新套件权重.py --check          # 只报告差异，不写文件（CI 里防止有人忘了刷新）
"""
import json
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "Script", "Tests", "suite-weights.json")
# 实测 >0ms 的套件一律记录真实耗时，不再省略短套件。
# 历史教训（2026-11-28）：曾把 <120ms 的套件省略、统一按 DEFAULT=400 估算。
# 对分片无害（短套件多估一点不影响 LPT 分配、也不漏跑）；但 fast 层预算审计是
# 把 TestTiers.Fast 每个套件的 WeightOf 直接累加，14 个短套件被估成 5600ms
# （实测合计 799ms），虚增 4801ms，把门禁顶过 15000ms 预算 —— 一个隐藏耦合。
# 治本：权重文件本就是"实测耗时表"，就完整记录；缺记录只应发生在新套件尚未
# 跑过全量时，那才是 DEFAULT 的正当用途。
KEEP_MS = 1
DEFAULT = 400


def load_report(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def build(report):
    return {s["name"]: int(s["durationMs"]) for s in report["suites"] if int(s["durationMs"]) >= KEEP_MS}


def latest_report():
    """默认取最近一次**成套**的全量报告（套件数 ≥100），避免拿到 --only 的小报告把权重洗掉。"""
    best = None
    for name in os.listdir(os.path.join(ROOT, "logs")):
        if not name.endswith(".json"):
            continue
        path = os.path.join(ROOT, "logs", name)
        try:
            with open(path, encoding="utf-8") as f:
                d = json.load(f)
            if len(d.get("suites", [])) >= 100 and d.get("status") == "completed":
                mtime = os.path.getmtime(path)
                if best is None or mtime > best[0]:
                    best = (mtime, path)
        except Exception:
            continue
    return best[1] if best else os.path.join(ROOT, "logs", "gate-full.json")


def main(argv):
    args = [a for a in argv[1:] if not a.startswith("--")]
    check = "--check" in argv
    path = args[0] if args else latest_report()
    if not os.path.exists(path):
        print(f"[权重] 找不到报告：{path}\n       先跑一次 bash .workbuddy/tools/build-and-test.sh full")
        return 1

    report = load_report(path)
    weights = build(report)

    payload = {
        "_comment": "由 工具/更新套件权重.py 从全量报告生成，供 --shard=i/N 按实测耗时均分，"
                    "同时供 fast 层预算审计按实测耗时累加。"
                    "手工编辑无效（会被覆盖），也不要为了'让某片快一点'改数字。"
                    f"实测 >0ms 的套件全部记录；只有 0ms 或尚未跑过全量的新套件按 {DEFAULT}ms 估算。",
        "generatedFrom": os.path.basename(path),
        "generatedAt": report.get("startedAt"),
        "totalMs": report.get("durationMs"),
        "defaultMs": DEFAULT,
        "weights": weights,
    }
    text = json.dumps(payload, ensure_ascii=False, indent=2, sort_keys=False) + "\n"

    old = None
    if os.path.exists(OUT):
        with open(OUT, encoding="utf-8") as f:
            old = json.load(f)

    if check:
        if old is None:
            print("[权重] ❌ 权重文件不存在")
            return 1
        added = sorted(set(weights) - set(old.get("weights", {})))
        removed = sorted(set(old.get("weights", {})) - set(weights))
        changed = [k for k in weights if k in old.get("weights", {})
                   and abs(weights[k] - old["weights"][k]) > max(2000, 0.3 * weights[k])]
        if not (added or removed or changed):
            print("[权重] ✅ 与报告一致")
            return 0
        print(f"[权重] ⚠ 与报告不一致：新增 {len(added)} / 移除 {len(removed)} / 显著变化 {len(changed)}")
        for k in (added + removed + changed)[:20]:
            print(f"        {k}")
        return 1

    with open(OUT, "w", encoding="utf-8") as f:
        f.write(text)

    total = sum(int(s["durationMs"]) for s in report["suites"])
    print(f"[权重] 已写 {OUT}")
    print(f"       记录 {len(weights)} 个套件（0ms 的另有 "
          f"{len(report['suites']) - len(weights)} 个不记），覆盖耗时 "
          f"{sum(weights.values()) / total * 100:.1f}%")
    for n in (2, 3, 4):
        loads = lpt(weights, report, n)
        print(f"       {n} 片估算：{' / '.join(f'{x / 1000:.0f}s' for x in loads)}")
    return 0


def lpt(weights, report, count):
    """与 C# 侧 ShardPlanner 同一算法的快速复算，仅用于打印估算。"""
    items = [(s["name"], weights.get(s["name"], DEFAULT)) for s in report["suites"]]
    items.sort(key=lambda x: -x[1])
    loads = [0] * count
    for _, w in items:
        i = loads.index(min(loads))
        loads[i] += w
    return loads


if __name__ == "__main__":
    sys.exit(main(sys.argv))
