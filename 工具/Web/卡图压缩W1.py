#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""W1 卡图压缩：批量调整卡面 .import 参数（有损 + 限制长边）。

背景（2026-11-04 实测，见 文档/设计/Web/卡图Web化加载方案.md）：
  Godot 4 的 2D 有损模式底层即 WebP 编码，无需真的把 .jpg 转 .webp。
  现状 compress/mode=0（无损）导致 779 张卡面 ctex 占 424MB。
  改为 mode=1 + lossy_quality=0.78 + size_limit=512 后实测约 33MB，画质同尺寸几乎无差。

作用范围（严格白名单，勿扩大）：
  Cards/Image/PlayerCards/**   玩家卡
  Cards/Image/CouncilCards/**  秘社卡
  Cards/Image/AreaCards/**     地区卡（横版 560x400）
  不含：
  Assets/**                    界面贴图（2026-11-20 由 Cards/Image 根层迁来）：背景/卡背/堆叠/皮革
                               —— 加 size_limit 会被压扁毁掉；卡背大面积图案交给人工判断，本次不动

用法：
  python 工具/Web/卡图压缩W1.py            # dry-run，只统计并打印样例 diff
  python 工具/Web/卡图压缩W1.py --apply    # 实际写入
  python 工具/Web/卡图压缩W1.py --revert --apply   # 逆向还原（mode=1->0, q=0.78->0.7, limit=512->0）
"""
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
IMAGE_DIR = os.path.join(ROOT, "Cards", "Image")
TARGET_DIRS = ("PlayerCards", "CouncilCards", "AreaCards")

MODE_FROM, MODE_TO = "compress/mode=0", "compress/mode=1"
QUAL_FROM, QUAL_TO = "compress/lossy_quality=0.7", "compress/lossy_quality=0.78"
LIMIT_FROM, LIMIT_TO = "process/size_limit=0", "process/size_limit=512"


def collect():
    out = []
    for d in TARGET_DIRS:
        base = os.path.join(IMAGE_DIR, d)
        if not os.path.isdir(base):
            continue
        for dp, _dn, fn in os.walk(base):
            for f in fn:
                if f.endswith(".import"):
                    out.append(os.path.join(dp, f))
    return sorted(out)


def patch(text, revert=False):
    """返回 (新文本, 实际替换条数)。只替换完整行，避免误伤子串。"""
    pairs = [(MODE_TO, MODE_FROM), (QUAL_TO, QUAL_FROM), (LIMIT_TO, LIMIT_FROM)] if revert \
        else [(MODE_FROM, MODE_TO), (QUAL_FROM, QUAL_TO), (LIMIT_FROM, LIMIT_TO)]
    n = 0
    for old, new in pairs:
        pat = re.compile(r"^" + re.escape(old) + r"$", re.MULTILINE)
        text, k = pat.subn(new, text)
        n += k
    return text, n


def main():
    apply = "--apply" in sys.argv
    revert = "--revert" in sys.argv
    files = collect()
    if not files:
        print("!! 没找到任何目标 .import，检查路径")
        return 1

    changed, missed, already, samples = 0, [], [], []
    for p in files:
        # 先读后写（曾因 open(...,"w") 在参数求值阶段截断文件而清空 19 个 .import）
        with open(p, "r", encoding="utf-8", newline="") as f:
            src = f.read()
        dst, n = patch(src, revert=revert)
        if n == 0:
            # 区分「已是目标状态（幂等重跑）」与「参数异常（需人工看）」
            done = ((MODE_FROM in src and QUAL_FROM in src and LIMIT_FROM in src) if revert
                    else (MODE_TO in src and QUAL_TO in src and LIMIT_TO in src))
            (already if done else missed).append(p)
            continue
        if n != 3:
            print(f"!! 参数不全（{n}/3）: {os.path.relpath(p, ROOT)}")
        if dst != src:
            changed += 1
            if len(samples) < 3:
                samples.append((p, src, dst))
            if apply:
                with open(p, "w", encoding="utf-8", newline="") as f:
                    f.write(dst)

    action = ("已还原" if revert else "已改写") if apply else "将改写(dry-run)"
    print(f"{action}: {changed} / {len(files)} 个 .import")
    if already:
        print(f"已是目标状态、无需改动: {len(already)} 个")
    if missed:
        print(f"!! 参数与预期不符，需人工检查: {len(missed)} 个")
        for p in missed[:5]:
            print("   ", os.path.relpath(p, ROOT))

    for p, src, dst in samples:
        print(f"\n--- 样例: {os.path.relpath(p, ROOT)} ---")
        for a, b in zip(src.splitlines(), dst.splitlines()):
            if a != b:
                print(f"  - {a}\n  + {b}")

    if not apply:
        print("\n[dry-run] 未写入任何文件。确认无误后加 --apply 执行。")
    return 0


if __name__ == "__main__":
    sys.exit(main())
