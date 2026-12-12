"""检查桌面和 Web 的人机、双 BOT 终局与 GUI 冒烟日志，保留分平台证据摘要。

python -B 工具/BOT内存验收.py --desktop logs/desktop --web logs/web -o logs/memory.json
两个前缀各对应 -botcheck.log、-botmatch.log、-botvsbot.log，Web 还须有两张同名 GUI 截图。
"""
import argparse
import json
import math
from pathlib import Path
import re

import bot_batch as b
from BOT冻结版本 import catalog


def terminals(text, web, count):
    b.require(text.count(f"[BotCheck] loaded={count} fallback=3") == 1
              and text.count("[BotCheck] PASS") == 1 and "[BotCheck] FAIL" not in text,
              "冻结表、回退检查或终局标记缺失")
    rows = [json.loads(line) for line in re.findall(r"\[BotCheck\] (\{[^\r\n]+\})", text)]
    b.require(len(rows) == 2, "应有两场终局，检查是否混入上次日志")
    for r, (mode, left, right) in zip(rows, (("scripted-human", "Normal", "Normal"),
                                            ("two-bots", "Medium", "Hard"))):
        b.require(r["Web"] is web and (r["Mode"], r["First"], r["Second"]) == (mode, left, right),
                  "平台、测试模式或档位不符")
        b.require(r["SecondDecisions"] > 0 and r["SecondVersion"]
                  and (r["FirstDecisions"] > 0 and r["FirstVersion"] if mode == "two-bots"
                       else r["FirstDecisions"] == 0 and r["FirstVersion"] is None), "冻结版本未进入对应席位的决策")
        b.require(all(r[k] == 0 for k in ("Rejected", "Illegal", "Pending", "Errors"))
                  and r["Actions"] == r["Judged"] > 0 and r["Choices"] == r["Acks"] > 0
                  and r["Winner"] in (0, 1, 2) and r["Samples"] > 0
                  and math.isfinite(r["P95Ms"]) and r["P95Ms"] >= 0, "抢跑、拒绝、挂起、回包或耗时异常")
    return rows


def collect(prefix, web, count):
    result = {"GUI": {}, "来源摘要": {}}
    for mode in ("botcheck", "botmatch", "botvsbot"):
        path = Path(f"{prefix}-{mode}.log")
        raw = path.read_bytes()
        text = raw.decode("utf-8-sig", errors="replace")
        b.require(f"auto='{mode}'" in text and "ERROR:" not in text and "Unhandled exception" not in text
                  and "status of 404" not in text and "fallback=none" in text, f"启动参数、资源或配置异常 {path}")
        if web:
            b.require(re.search(r"=+ 未捕获异常 =+\s*\(无\)\s*$", text) and "canvas=" in text,
                      f"Web 画布、控制台或采集异常 {path}")
        result["来源摘要"][path.name] = b.sha(raw)
        if mode == "botcheck":
            result["终局"] = terminals(text, web, count)
            continue
        bots = re.findall(r"\[BotRelease\] seat=(\d) id=(\S+) level=(\S+) version=(\S+) fallback=(\S+)", text)
        b.require(sorted(s for s, *_ in bots) == (["2"] if mode == "botmatch" else ["1", "2"])
                  and all(f == "none" for *_, f in bots) and "[LocalMatchLauncher] 本地对局已开始" in text,
                  f"房间未启动或 BOT 席位异常 {path}")
        result["GUI"][mode] = bots
        if web:
            shot = path.with_suffix(".png")
            data = shot.read_bytes()
            b.require(data.startswith(b"\x89PNG\r\n\x1a\n"), "Web 冒烟截图缺失")
            result["来源摘要"][shot.name] = b.sha(data)
    return result


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--desktop", required=True, type=Path)
    ap.add_argument("--web", required=True, type=Path)
    ap.add_argument("-o", "--out", required=True, type=Path)
    args = ap.parse_args()
    count = 3 * len(catalog())
    data = {"桌面": collect(args.desktop, False, count), "Web": collect(args.web, True, count)}
    b.save(args.out, data)
    for name, row in data.items():
        for terminal in row["终局"]:
            print(name, terminal["Mode"], "行动", terminal["Actions"], "回包", terminal["Acks"],
                  "P95", terminal["P95Ms"], "ms")
