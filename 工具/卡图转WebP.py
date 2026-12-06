#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""卡图批量转 WebP（A-1 / W1）

范围（**只转卡图，不动 UI 背景/卡背**）：
    Cards/Image/PlayerCards/**   玩家卡
    Cards/Image/CouncilCards/**  秘社卡
    Cards/Image/AreaCards/**     地区卡
UI 贴图（原 `Cards/Image/` 根层的 `桌面*.jpg` / `CardBack.jpg` / `手牌.jpg` 等）2026-11-20 已
迁到 `Assets/`（`Backdrops|CardBacks|Piles|Panels`），**不在本脚本范围**：它们体积小、被多处代码
按路径字面量加载，且 `CardUI` 只允许 1 处 `.jpg`（`Assets/CardBacks/card_back.jpg`）。

规则：
    · 长边 > MAX_EDGE 才缩放（LANCZOS），否则保持原始像素 —— 卡图原图多为 400×560，
      已经只比显示尺寸（140×196 的 ~2.9 倍）略大，再缩小收益很小、只会变糊。
    · 统一 quality=QUALITY，method=6（最慢但最省）。
    · 生成 `{同名}.webp`，随后删除 `.jpg` 与 `.jpg.import`
      （不删 .import 的话 Godot 会留一条指向已不存在 jpg 的导入记录）。

用法：
    python 工具/卡图转WebP.py --dry-run      # 只统计，不写盘
    python 工具/卡图转WebP.py --backup       # 先备份到 --backup-dir 再转
    python 工具/卡图转WebP.py                # 直接转（默认**不**备份，先自己确认）

【A-1b·2026-11-08 画质回补】A-1 落地的 512/q78 在真机上被判"清晰度有所下降"，
量化后确认损失来自两件事叠加：① 源图 512 + q78（第一遍有损）② Godot 导入又缩到
process/size_limit=448 且再压一遍 q85（第二遍有损）。按 30 张实测 PSNR（对原图）：
    改造前 512→512q78 = 37.54 ／ A-1 现状 512q78→448q85 = 34.78（-2.8dB）
    640q86→640q85 = 37.98（+14MB）／ 768q88→768q85 = 38.19（+20MB）
选 640 档：回到并略超改造前，pck 79→94MB。因此本脚本默认改成 640/86，
并且**必须**同步把卡图 `.import` 的 `process/size_limit` 改为 0（否则又被缩回 448）。

    python 工具/卡图转WebP.py --from-backup --dry-run   # 从原图备份重转，先看体积
    python 工具/卡图转WebP.py --from-backup             # 真正重转（覆盖已有 .webp）
"""

import argparse
import io
import os
import shutil
import sys

MAX_EDGE = 640
QUALITY = 86
SUBTREES = ("PlayerCards", "CouncilCards", "AreaCards")
DEFAULT_BACKUP = os.environ.get("UWPRO_BACKUP_ROOT", "")
DEFAULT_BACKUP_SUB = "Cards_Image_原jpg"


def iter_jpgs(image_root):
    """遍历卡图子树下的 .jpg。image_root 是 `.../Cards/Image` 这一级。"""
    for sub in SUBTREES:
        base = os.path.join(image_root, sub)
        for dirpath, _dirnames, filenames in os.walk(base):
            for name in filenames:
                if name.lower().endswith(".jpg"):
                    yield os.path.join(dirpath, name)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--proj", default=os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--backup", action="store_true")
    ap.add_argument("--backup-dir", default=DEFAULT_BACKUP)
    ap.add_argument("--max-edge", type=int, default=MAX_EDGE)
    ap.add_argument("--quality", type=int, default=QUALITY)
    ap.add_argument(
        "--from-backup",
        action="store_true",
        help="源图取自原图备份（工程内的 .jpg 已被 A-1 删掉），转出的 .webp 覆盖写回工程",
    )
    args = ap.parse_args()

    try:
        from PIL import Image
    except ImportError:
        print("需要 Pillow：pip install pillow", file=sys.stderr)
        return 2

    root = args.proj
    proj_image = os.path.join(root, "Cards", "Image")

    if args.from_backup:
        src_root = os.path.join(args.backup_dir, DEFAULT_BACKUP_SUB)
        if not os.path.isdir(src_root):
            print(f"备份目录不存在：{src_root}", file=sys.stderr)
            return 2
        files = sorted(iter_jpgs(src_root))
        if not files:
            print(f"备份里没有 .jpg：{src_root}", file=sys.stderr)
            return 2
        print(f"源目录（原图备份）：{src_root}")
    else:
        src_root = proj_image
        files = sorted(iter_jpgs(src_root))
        if not files:
            print("没有找到待转卡图（可能已经转过了）")
            return 0

    before = sum(os.path.getsize(p) for p in files)
    print(f"待转 {len(files)} 张，合计 {before / 1048576:.1f} MB "
          f"（长边上限 {args.max_edge} / q{args.quality}）")

    if args.backup and not args.dry_run and not args.from_backup:
        dst = os.path.join(args.backup_dir, DEFAULT_BACKUP_SUB)
        if os.path.isdir(dst):
            print(f"备份目录已存在，跳过备份：{dst}")
        else:
            print(f"备份到 {dst} …")
            for p in files:
                rel = os.path.relpath(p, proj_image)
                out = os.path.join(dst, rel)
                os.makedirs(os.path.dirname(out), exist_ok=True)
                shutil.copy2(p, out)

    after = 0
    scaled = kept = failed = 0
    for i, p in enumerate(files, 1):
        # 目标永远写回工程（--from-backup 时源在备份目录，不能就地写）
        rel = os.path.relpath(p, src_root)
        webp = os.path.join(proj_image, os.path.splitext(rel)[0] + ".webp")
        try:
            im = Image.open(p)
            im = im.convert("RGB")
            w, h = im.size
            m = max(w, h)
            if m > args.max_edge:
                s = args.max_edge / float(m)
                im = im.resize((max(1, round(w * s)), max(1, round(h * s))), Image.LANCZOS)
                scaled += 1
            else:
                kept += 1
            if args.dry_run:
                buf = io.BytesIO()
                im.save(buf, "WEBP", quality=args.quality, method=6)
                after += len(buf.getvalue())
            else:
                os.makedirs(os.path.dirname(webp), exist_ok=True)
                im.save(webp, "WEBP", quality=args.quality, method=6)
                after += os.path.getsize(webp)
                if not args.from_backup:
                    os.remove(p)
                    imp = p + ".import"
                    if os.path.exists(imp):
                        os.remove(imp)
        except Exception as e:  # noqa: BLE001
            failed += 1
            print(f"[失败] {p}: {e}", file=sys.stderr)
        if i % 100 == 0:
            print(f"  … {i}/{len(files)}")

    print(f"{'[dry-run] ' if args.dry_run else ''}完成：缩放 {scaled} / 原尺寸 {kept} / 失败 {failed}")
    print(f"体积 {before / 1048576:.1f} MB → {after / 1048576:.1f} MB "
          f"（-{100.0 - after * 100.0 / max(1, before):.0f}%）")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
