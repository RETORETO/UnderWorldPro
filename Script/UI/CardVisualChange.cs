using System.Collections.Generic;
using Script.Net;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-05·M6】"两份快照之间，卡还在原区但看起来变了"的唯一判据。
    ///
    /// 为什么必须从 `ArenaOl` 里抽出来：它决定**要不要抓动画起点**（`CaptureSnapshotPositions`）。
    /// 漏一个字段，对应的动画就完全不存在（没有起点 ⇒ `ApplyAt` 无从回跳 ⇒ 瞬变），
    /// 而这种"漏了"在真机上只表现为"某张卡瞬移了"，从代码上极难反推。
    /// 抽成纯函数后每个字段都能被单测锁住（`CardVisualChangeTests`）。
    ///
    /// 已覆盖的视觉字段（每一条都对应一类真机缺陷）：
    ///  · `IsCovert`         —— 暗藏 / 现身 ⇒ 正反面切换（原地翻面动画的唯一触发源）；
    ///  · `IsTapped`         —— 横置 / 重置 ⇒ 视觉宽 140→196 ⇒ 同排重新平铺（整排让位）；
    ///  · `IsSealedFaceDown` —— 背面封印 ⇒ 视角相关的正反面；
    ///  · `IsAttached`/`IsSeal` —— 结附 / 解除、封印 / 揭露 ⇒ cat-2 折叠态（角标 ↔ 场上展开）；
    ///  · `ControllerId`     —— **控制权转移**：争夺区的卡 `Zone`/`ZoneOwnerId`(-1)/`ZoneDetailId` 全不变，
    ///                          只有控制者变 ⇒ `SnapshotDiff` 只给一条 `UpdateCard`。
    ///                          不认这一条，卡会从"我方争夺区"瞬移到"对方争夺区"。
    ///  · `IsTransformed`    —— **转变**（JZ065 等双面卡）：不换区、不增删卡，只换模板与倒置标记。
    ///                          不认这一条 ⇒ `animate=false` ⇒ 连起点表都不建 ⇒
    ///                          卡图倒置动画一次都播不出来（2026-11-27 用户复报"依然没有动画"）。
    ///
    /// 刻意**不**认的字段：`Damage`/`Trauma`/`CurrentStrength` 等数值 —— 它们只改卡面角标文字，
    /// 不引起位置或朝向变化；把它们算进来会让"每次伤害结算都给整桌抓起点"，白跑一遍全表。
    /// </summary>
    public static class CardVisualChange
    {
        public static bool HasChange(List<ZoneCardRef> prevZones, List<ZoneCardRef> nextZones)
        {
            if (prevZones == null || nextZones == null) return false;
            // Stable order is common while resolving a stack. Only build a UID
            // index when alignment breaks (including a concealed identity change).
            if (prevZones.Count == nextZones.Count)
            {
                int i = 0;
                for (; i < nextZones.Count; i++)
                {
                    var old = prevZones[i];
                    var current = nextZones[i];
                    if (old == null || current == null || string.IsNullOrEmpty(old.Uid) || old.Uid != current.Uid) break;
                    if (!ReferenceEquals(old, current) && Changed(old, current)) return true;
                }
                if (i == nextZones.Count) return false;
            }

            // 【性能】同区状态变化的量级是 O(卡数)/每份快照，正常情况下 prev/next 都是不同实例。
            // `ReferenceEquals` 早退只对"同一份快照对象被重复投递"生效（无变化快照占多数）。
            var prevByUid = new Dictionary<string, ZoneCardRef>(prevZones.Count);
            foreach (var c in prevZones)
                if (c != null && !string.IsNullOrEmpty(c.Uid)) prevByUid[c.Uid] = c;

            foreach (var c in nextZones)
            {
                if (c == null || string.IsNullOrEmpty(c.Uid)) continue;
                if (!prevByUid.TryGetValue(c.Uid, out var p)) continue;
                if (ReferenceEquals(p, c)) continue;
                if (Changed(p, c)) return true;
            }
            return false;
        }

        /// <summary>单张卡：是否属于"会改变视觉的同类状态变化"。</summary>
        public static bool Changed(ZoneCardRef p, ZoneCardRef c)
        {
            if (p == null || c == null) return false;
            return p.IsCovert != c.IsCovert
                // 【闪烁·2026-11-22】`Flicker`（潜伏→立刻现身）**净朝向不变** ⇒ 上面那条判不出来。
                // 认这一条：`animate` 才为真，`ApplySnapshot` 之后才有机会给那张卡播"翻面再翻面"。
                || p.FaceFlipCount != c.FaceFlipCount
                || p.IsTapped != c.IsTapped
                || p.IsSealedFaceDown != c.IsSealedFaceDown
                // 【转变·2026-11-27】转变是"同区视觉变化"的极端情形：模板换面 + 卡图 180°。
                // `SnapshotDiff` 只给一条 `UpdateCard`，若不认这一条，`animate` 为假 ⇒ 不抓起点 ⇒
                // `ApplyAll` 的 `from` 里没有该卡 ⇒ `BeginArtInvertFrom` 永不调用，倒置只能瞬变。
                || p.IsTransformed != c.IsTransformed
                // 【秘密计划】展示（背面→正面）是"原地翻面"，不认这条就只会下一帧直接变脸、没有动画
                || p.IsPlanFaceDown != c.IsPlanFaceDown
                || p.IsAttached != c.IsAttached
                || p.IsSeal != c.IsSeal
                || p.ControllerId != c.ControllerId
                // 【批5·2026-11-12 用户实测·第 2 条】子类别改写（XQ015 人类→吸血鬼）也必须算"看起来变了"。
                // 为什么非放这里不可：`SnapshotDiff` 根本不比子类别 ⇒ 这类快照 `cmds` 为空，
                // 于是零变化早退（`cmds.Count == 0 && !animate`）直接把整层重建跳过，
                // 连分区签名都不会被评估 ⇒ 卡面「子类型」文字永久停在旧值（用户："要等下一次出牌才变吸血鬼"）。
                || !SameSubCategorySet(p, c);
        }

        /// <summary>
        /// 子类别集合是否相同（**与顺序无关**）。
        ///
        /// 服务端投影来自 `CardInstance.EffectiveSubCategories`（底层 `HashSet`），枚举顺序随增删历史漂移
        /// ⇒ 若逐序比较，内容没变也会判"变了"，让每份快照都白抓一次起点。故两侧各自排序后逐项比。
        /// </summary>
        private static bool SameSubCategorySet(ZoneCardRef a, ZoneCardRef b)
            => SameSorted(a?.SubCategories, b?.SubCategories)
            && SameSorted(a?.RemovedSubCategories, b?.RemovedSubCategories);

        private static bool SameSorted(List<string> x, List<string> y)
        {
            int nx = x?.Count ?? 0, ny = y?.Count ?? 0;
            if (nx != ny) return false;
            if (nx == 0 || ReferenceEquals(x, y)) return true;
            // Snapshot projection normally emits the same order. Sort only reordered lists.
            int first = 0;
            while (first < nx && x[first] == y[first]) first++;
            if (first == nx) return true;
            if (first == nx - 1) return false;
            var sx = new List<string>(x);
            var sy = new List<string>(y);
            sx.Sort(System.StringComparer.Ordinal);
            sy.Sort(System.StringComparer.Ordinal);
            for (int i = 0; i < nx; i++)
                if (!string.Equals(sx[i], sy[i], System.StringComparison.Ordinal)) return false;
            return true;
        }
    }
}
