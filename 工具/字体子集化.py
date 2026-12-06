#!/usr/bin/env python3
# -*- coding: utf-8 -*-
r"""字体子集化（A-3）

【为什么要做】`Fonts/NotoSansSC-Regular.ttf` 10.11MB（30890 码点，CJK 全量），打包进 pck 后
占 `.fontdata` 8.3MB —— 卡图外置（A-2）之后，这是 pck 里仅次于 .NET 程序集（30.3MB）的第二大项。

【做法】把字体裁到「工程实际用字 ∪ GB2312 全字表」：
  · 工程实际用字 = Script/**/*.cs + Cards/**/*.tres + Cards/**/*.json + Decks/**/*.json
    + Scenes/**/*.tscn + project.godot 里出现过的**每一个字符**（卡文、UI 文案、提示语都在里面）；
  · GB2312 全字表（6763 汉字 + 682 符号）= 兜底，保证玩家昵称 / 联机对手名这类
    **运行期才出现的任意中文**也能显示。实测合并后 7703 字 → NotoSansSC 2.38MB（-76%）。

🔴 **风险与红线**
  · 只按「工程实际用字」裁（0.66MB）会让**新增卡文/新增文案**立刻变方框 —— 所以必须带 GB2312。
  · GB2312 之外的生僻字（如「喆」「珺」这类 GBK 才有的人名用字）仍会缺字；要覆盖它们得整表
    升到 GBK（22015 字 → 7.35MB，只剩 2.8MB 收益），不划算。**改名用生僻字的玩家会看到方框**，
    这是明确取舍。
  · 因此必须配套守门测试 `FontSubsetTests`：把工程实际用字逐字去问字体「有没有这个字形」，
    新增文案若引入子集外的字，测试立刻红 —— **改了文案就要重跑本脚本**。
  · 原始字体备份在 `<备份目录>\\Fonts_原ttf\\`（不在工程内，不会被 Godot 导入）。

🔴 **源必须是原始全量字体**：子集化不可逆（丢掉的字形回不来），所以本脚本默认从
`<备份目录>\Fonts_原ttf\` 读源；那里没有才退回工程内文件并大声警告
（对已经子集过的文件再跑一次，新字补不进去 —— 只会得到同样的体积）。

用法：
    python 工具/字体子集化.py --dry-run                    # 只算体积，不写盘
    python 工具/字体子集化.py                              # 从原图备份重做子集，覆盖 Fonts/
    python 工具/字体子集化.py --source-dir "<备份目录>"
"""

import argparse
import glob
import os
import sys

# 原始全量字体备份目录（在工程外，不会被 Godot 导入）
DEFAULT_FONT_BACKUP = os.environ.get("UWPRO_FONT_BACKUP_ROOT", "")

# 参与「实际用字」统计的文件（相对工程根，recursive glob）
SCAN_GLOBS = [
    "Script/**/*.cs",
    "Cards/**/*.tres",
    "Cards/**/*.json",
    "Cards/**/*.cs",     # 卡牌效果实现（含注释里的中文），守门测试会扫到，子集必须覆盖

    "Decks/**/*.json",
    "Scenes/**/*.tscn",
    "*.godot",
]

# 要子集化的字体（NotoEmoji 不裁：玩家昵称里可能带任意 emoji，866KB 换这层保险是值的）
TARGETS = ["Fonts/NotoSansSC-Regular.ttf", "Fonts/DejaVuSans.ttf"]


def gb2312_charset():
    """GB2312 全字表：区 0xA1~0xF7，位 0xA1~0xFE。"""
    out = set()
    for hi in range(0xA1, 0xF8):
        for lo in range(0xA1, 0xFF):
            try:
                out.add(bytes([hi, lo]).decode("gb2312"))
            except Exception:  # noqa: BLE001 — 该码位在 GB2312 里不存在，跳过
                pass
    return out


def collect_project_chars(root):
    chars = set()
    for pattern in SCAN_GLOBS:
        for path in glob.glob(os.path.join(root, pattern), recursive=True):
            try:
                with open(path, encoding="utf-8", errors="ignore") as fh:
                    chars |= set(fh.read())
            except OSError:
                pass
    return chars


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--proj", default=os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    ap.add_argument("--source-dir", default=DEFAULT_FONT_BACKUP,
                    help="原始全量字体所在目录（子集化不可逆，默认取原图备份）")
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()

    try:
        from fontTools import subset as fsub
    except ImportError:
        print("需要 fontTools：pip install fonttools brotli", file=sys.stderr)
        return 2

    root = args.proj
    project_chars = collect_project_chars(root)
    gb = gb2312_charset()
    charset = sorted(project_chars | gb)
    print(f"工程实际用字 {len(project_chars)} / GB2312 {len(gb)} / 合并 {len(charset)}")
    text = "".join(charset)

    total_before = total_after = 0
    for rel in TARGETS:
        dst = os.path.join(root, rel)                      # 写回工程
        src = os.path.join(args.source_dir, os.path.basename(rel))   # 读原始全量
        if not os.path.exists(src):
            src = dst
            print(f"[警告] 原始字体缺失，退回工程内文件（新字补不进去）：{src}", file=sys.stderr)
        if not os.path.exists(src):
            print(f"[跳过] 不存在：{rel}", file=sys.stderr)
            continue
        before = os.path.getsize(src)
        opt = fsub.Options()
        opt.layout_features = ["*"]
        opt.name_IDs = ["*"]          # 保留字体名，Godot 里 Font 的 family 名不变
        opt.notdef_outline = True
        opt.drop_tables += ["DSIG"]
        font = fsub.load_font(src, opt)
        sub = fsub.Subsetter(options=opt)
        sub.populate(text=text)
        sub.subset(font)

        out = dst if not args.dry_run else os.path.join(root, ".workbuddy", "tmp", "_sub_" + os.path.basename(rel))
        if args.dry_run:
            os.makedirs(os.path.dirname(out), exist_ok=True)
        font.save(out)
        after = os.path.getsize(out)
        total_before += before
        total_after += after
        print(f"  {rel:34s} {before / 1048576:6.2f} MB -> {after / 1048576:6.2f} MB")

    if total_before:
        print(f"{'[dry-run] ' if args.dry_run else ''}合计 "
              f"{total_before / 1048576:.2f} MB -> {total_after / 1048576:.2f} MB "
              f"（-{(1 - total_after / total_before) * 100:.0f}%）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
