#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
【隐秘能力值回填】把卡文「隐秘：+N」写进 .tres 的 `SecretValue` 字段（用户 2026-10-31）。

判定口径：
  · 无条件：`隐秘：+3` / `隐秘：+2，在本次隐秘对抗后，…`（数字前**没有**逗号 ⇒ 前半句不是条件）
    ⇒ 写 `SecretValue`
  · 有条件：`隐秘：若你的手牌数量等于或大于四张，+3`（数字前有逗号 ⇒ 前半句是条件）
    ⇒ 写 `SecretValueConditional = N` ＋ `SecretValueCondition = 谓词[=参数]`，
      **条件必须人工登记在下面的 CONDITIONAL 表里**；没登记的只打报告，**绝不猜一个数写进去**。

用法：python 工具/backfill-secret-value.py [--dry]   （从任意目录跑都行）
"""
import os
import re
import sys

# 真源在 工具/（入库）⇒ 用脚本位置推工程根，不再依赖 CWD
PROJECT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
ROOT = os.path.join(PROJECT, "Cards", "Data", "PlayerCards")
DRY = "--dry" in sys.argv

# 有条件隐秘值的人工登记表：卡 UID → (N, 条件)。
# 条件语法＝`谓词名` 或 `谓词名=参数`，谓词走 EffectEngine.EvaluateCondition（与其它条件同一套）。
# 新增卡要人工读卡文登记；`TestSecretValueConditional_卡库回填与卡文一致` 会守住"卡文有 N、字段没填"。
CONDITIONAL = {
    "BH037_saiyiladeyunshifengbao": (3, "HandAtLeast=4"),
    "WM053_xueshujiaoliuhuiyi":     (1, "HandAtLeast=4"),
    "WM054_zongci":                 (2, "HandAtLeast=4"),
    "WM052_yinju":                  (5, "秘社是=隐士"),
    "XG020_jinling":                (3, "资产区有=子类别:政治家"),
}
# WM032（若场上有已毁灭的地区，或计分区有毁灭标志）**故意未登记**：
# 阻塞于「毁灭（地区）」机制未实现（原语台账 #5）。机制落地后补进上表并删掉这条注释。

EFFECTS_RE = re.compile(r"(Effects = Array\[String\]\(\[)(.*)(\]\))", re.S)
# 隐秘能力值：`隐秘：` + 到第一个 [+N] 为止
VALUE_RE = re.compile(r"隐秘\s*[:：]\s*([^+＋\-−]{0,40}?)\s*([+＋])\s*(\d+)")


def scan(text):
    """返回 (无条件值或 None, 原始片段)。一个文件最多取一个值（卡面只有一个隐秘能力框）。"""
    m = VALUE_RE.search(text)
    if not m:
        return None, None
    prefix, sign, num = m.group(1), m.group(2), m.group(3)
    # 数字前出现逗号（，或 ,）⇒ 前半句是条件 ⇒ 有条件形态，不回填
    if "，" in prefix or "," in prefix:
        return None, ("条件", prefix.strip() + sign + num)
    return int(num), ("无条件", prefix.strip() + sign + num)


def main():
    written, conditioned, conditional, missing, already = [], [], [], [], []
    for pack in sorted(os.listdir(ROOT)):
        d = os.path.join(ROOT, pack)
        if not os.path.isdir(d):
            continue
        for f in sorted(os.listdir(d)):
            if not f.endswith(".tres"):
                continue
            path = os.path.join(d, f)
            text = open(path, encoding="utf-8", errors="replace").read()
            em = EFFECTS_RE.search(text)
            if not em:
                continue
            body = em.group(2)
            value, kind = scan(body)
            uid = f[:-5]
            if value is None:
                if kind and kind[0] == "条件":
                    cond = CONDITIONAL.get(uid)
                    if cond is None:
                        conditional.append((uid, kind[1]))
                        continue
                    n, expr = cond
                    if re.search(r"^SecretValueConditional = ", text, re.M):
                        already.append((uid, n))
                        continue
                    if not DRY:
                        ins = ('SecretValueCondition = "%s"\nSecretValueConditional = %d' % (expr, n))
                        new = re.sub(r"(^Cost = -?\d+$)", lambda m: m.group(1) + "\n" + ins,
                                     text, count=1, flags=re.M)
                        open(path, "w", encoding="utf-8", newline="\n").write(new)
                    conditioned.append((uid, n, expr))
                elif "隐秘" in body and "隐秘对抗" not in body and "【隐秘】" not in body:
                    missing.append(uid)
                continue
            if value == 0:
                continue
            if re.search(r"^SecretValue = ", text, re.M):
                already.append((uid, value))
                continue
            if not DRY:
                # 插在 `Cost = N` 之后（Godot .tres 按属性名赋值，行序无关）
                new = re.sub(r"(^Cost = -?\d+$)", r"\1\nSecretValue = %d" % value, text, count=1, flags=re.M)
                open(path, "w", encoding="utf-8", newline="\n").write(new)
            written.append((uid, value))

    print("已回填 %d 张（无条件）" % len(written))
    for u, v in written:
        print("  +%d  %s" % (v, u))
    if conditioned:
        print("已回填 %d 张（有条件，来自 CONDITIONAL 登记表）" % len(conditioned))
        for u, n, expr in conditioned:
            print("  +%d  %s  [%s]" % (n, u, expr))
    if already:
        print("已存在字段 %d 张（跳过）：%s" % (len(already), already))
    if conditional:
        print("\n⚠ 有条件形态但**未登记** %d 张 —— 未回填（字段保持 0；登记到 CONDITIONAL 后再跑）：" % len(conditional))
        for u, s in conditional:
            print("  %s：隐秘：%s" % (u, s))
    if missing:
        print("\n卡文含「隐秘」但未识别出能力值 %d 张（人工核对）：%s" % (len(missing), ", ".join(missing)))


if __name__ == "__main__":
    main()
