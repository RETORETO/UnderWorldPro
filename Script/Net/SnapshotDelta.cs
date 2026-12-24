using System.Collections.Generic;
using Script.Enums;

namespace Script.Net
{
    /// <summary>
    /// 每个座位独立还原 Zones 和未变化的地区牌堆。握手支持历史增量时，
    /// 四类事件列表也可复用前一包的末尾，具体协议见 SnapshotHistory。
    /// 其它状态随 Snap 完整下发，包括整个堆叠及选择请求。
    ///
    /// 🔴 与 B-3（同帧合并推送）的本质区别 —— 这一条是**无损**的：
    /// 客户端把增量**还原成完整快照**后才交给既有链路（`ApplySnapshot → SnapshotDiff → RouteRenderCommands`），
    /// 不丢弃任何中间态，也不改变"客户端看到什么状态"，只改"这些状态用多少字节表达"。
    /// B-3 之所以被撤回，正是因为它会丢掉爆发中的中间态（`CardPoseLedger` / `CardTransitionPlanner`
    /// 的起点判据依赖"看到过上一状态"）。本文件不引入那一类风险。
    ///
    /// 🔴 **绝不能复用 `SnapshotDiff` 当线路增量**：它产出的是**渲染指令**（Add/Move/Update/StackPush），
    /// 只挑「位置与十来项属性变了」，既不覆盖 `AreaCards`/`WorldDeck`/`Marks`/决策请求等还原所需字段，
    /// 也对**新增字段**（本工程几乎每批卡都在给 `ZoneCardRef` 加字段）完全无感 ⇒ 静默丢状态。
    /// 这里走的是"整张卡替换"（`Changed` 直接带完整 `ZoneCardRef`），新增字段自动随行。
    /// </summary>
    public class SnapshotDelta
    {
        /// <summary>本包序号（服务端按座位单调自增）。</summary>
        public int Seq;

        /// <summary>本包所基于的上一份快照的序号（＝发本包前该座位流的 <c>Seq</c>；<b>不是</b>数组下标）。</summary>
        public int BaseSeq;

        /// <summary>
        /// 还原前的状态，Zones、地区牌堆和四类事件列表按本包的复用标记补全。
        /// 这样新增任何一个快照字段都自动随行，不需要在增量包里再抄一遍字段表。
        /// </summary>
        public GameSnapshot Snap;

        /// <summary>新 `Zones` 的 **uid 全序**。客户端据此决定列表顺序、并**隐含删除**
        /// （旧基准里有、这里没列出的 uid 就是被移除的）。
        ///
        /// 为什么连全序都发（约 1.6KB）：`Zones` 的顺序在客户端被牌库/手牌桶复用，若靠"补丁拼接"得出顺序，
        /// 会出现"内容对、次序不同"的隐性偏差；直接给全序＝客户端重建结果与服务端逐字一致。</summary>
        public List<string> ZoneOrder = new List<string>();

        /// <summary>基准里没有的卡（整张下发）。</summary>
        public List<ZoneCardRef> ZoneAdded = new List<ZoneCardRef>();

        /// <summary>基准里有但内容变了的卡（**整张**下发，不做字段级 patch）。</summary>
        public List<ZoneCardRef> ZoneChanged = new List<ZoneCardRef>();

        /// <summary>
        /// 【地区牌堆复用】为 true 时本包**不带** `Snap.WorldDeckCards`，客户端沿用基准里的那一份。
        ///
        /// 为什么要单独列出来：实测（116 张卡的场面）整份过滤后快照 128.5KB，其中
        /// `Zones` 102.7KB、**`WorldDeckCards` 25.0KB**、其余全部合计只有 1.7KB。
        /// 地区牌堆是**全隐藏占位**、只在抽/还地区卡时才变，若每包都重发，Zones 增量省下来的钱
        /// 会被它一口吃掉（实测 29.6KB 里有 25KB 是它）。
        ///
        /// 判定用 `ZoneCardHash`（与 Zones 同口径），所以"地区卡顺序/占位序号变了"也一定能被发现。
        /// </summary>
        public bool ReuseWorldDeck;

        // Null means a complete list (including a reset to empty), as in older clients.
        public HistorySuffix History;
        public HistorySuffix Moves;
        public HistorySuffix Shuffles;
        public HistorySuffix Repositions;
    }

    /// <summary>
    /// 【B-2】把增量还原成**完整快照**（客户端侧纯函数）。
    ///
    /// 顺序取 `ZoneOrder` 全序 ⇒ 还原结果与服务端那份**逐字一致**（不只是"内容等价"），
    /// 才能让上层拿 `SnapshotSerializer.Serialize` 直接比对来做守门断言。
    /// </summary>
    public static class SnapshotDeltaApply
    {
        public static GameSnapshot Apply(GameSnapshot baseSnap, SnapshotDelta delta)
        {
            if (delta?.Snap == null || baseSnap == null) return null;

            var index = new Dictionary<string, ZoneCardRef>();
            if (baseSnap.Zones != null)
                for (int i = 0; i < baseSnap.Zones.Count; i++)
                {
                    var z = baseSnap.Zones[i];
                    if (z != null && !string.IsNullOrEmpty(z.Uid)) index[z.Uid] = z;
                }

            if (delta.ZoneAdded != null)
                for (int i = 0; i < delta.ZoneAdded.Count; i++)
                {
                    var z = delta.ZoneAdded[i];
                    if (z != null && !string.IsNullOrEmpty(z.Uid)) index[z.Uid] = z;
                }

            if (delta.ZoneChanged != null)
                for (int i = 0; i < delta.ZoneChanged.Count; i++)
                {
                    var z = delta.ZoneChanged[i];
                    if (z != null && !string.IsNullOrEmpty(z.Uid)) index[z.Uid] = z;
                }

            var order = delta.ZoneOrder ?? new List<string>();
            var zones = new List<ZoneCardRef>(order.Count);
            for (int i = 0; i < order.Count; i++)
                if (index.TryGetValue(order[i], out var z)) zones.Add(z);

            // `delta.Snap` 就是"除 Zones 之外的新状态"，补上 Zones 即为完整快照（不必逐字段抄）
            var snap = delta.Snap;
            if (!SnapshotHistory.Restore(baseSnap, delta)) return null;

            // 地区牌堆被省略 ⇒ 沿用基准那一份（服务端已确认过指纹一致，不是猜测）。
            // 🔴 判据用 `delta.ReuseWorldDeck` 这个显式标志，**不能**用"反序列化出来的 WorldDeckCards 是否为 null"：
            // `ZoneCardRef` 列表字段有初始化器，JSON 里缺这个键时反序列化得到的是**空表**而不是 null，
            // 用 null 当哨兵会静默变成"地区牌堆被清空"（客户端地区牌堆直接消失）。
            if (delta.ReuseWorldDeck) snap.WorldDeckCards = baseSnap.WorldDeckCards;

            snap.Zones = zones;
            return snap;
        }
    }

    /// <summary>
    /// 【B-2】`ZoneCardRef` 的**全字段**指纹（FNV-1a 64），用于服务端判定"这张卡要不要重发"。
    ///
    /// 为什么不用 `SnapshotDiff.Changed`：那份比较只看十来项（暗藏/横置/伤害/四项数值），
    /// 对 `Counters`/`GrantedKeywords`/`StaticFlags`/`SubCategories`/`UsedAbility*` 等**完全无感** ⇒
    /// 用它会漏发"只改了指示物/关键字"的卡，表现为客户端角标不更新。
    ///
    /// 🔴 维护纪律：`ZoneCardRef` 每加一个字段，这里必须同步加一行。
    /// 守门在 `SnapshotDeltaTests`：用反射遍历 `ZoneCardRef` 的**全部** public 字段，逐个改成非默认值后
    /// 断言指纹必须变化 —— 漏掉哪个字段，用例会直接报出字段名。
    /// </summary>
    public static class ZoneCardHash
    {
        private const long FnvOffset = unchecked((long)14695981039346656037UL);
        private const long FnvPrime = 1099511628211L;

        /// <summary>整张卡的指纹。</summary>
        public static long Of(ZoneCardRef c)
        {
            if (c == null) return 0L;
            long h = FnvOffset;

            h = MixStr(h, c.Uid);
            h = MixInt(h, c.StableId);
            h = MixStr(h, c.TemplateUid);
            h = MixInt(h, c.ControllerId);
            h = MixInt(h, c.OwnerId);
            h = MixInt(h, (int)c.Zone);
            h = MixInt(h, c.ZoneOwnerId);
            h = MixStr(h, c.ZoneDetailId);

            h = MixBool(h, c.IsHidden);
            h = MixBool(h, c.IsCovert);
            h = MixInt(h, c.FaceFlipCount);   // 【闪烁·2026-11-22】净朝向不变的"翻面再翻面"也要下发
            h = MixBool(h, c.IsSealed);
            h = MixBool(h, c.IsAttached);
            h = MixBool(h, c.IsSeal);
            h = MixBool(h, c.IsSealedFaceDown);
            h = MixBool(h, c.IsPlanFaceDown);
            h = MixInt(h, c.InspectionViewerId);
            h = MixStr(h, c.ChosenSubCategory);
            h = MixStr(h, c.RememberedPrintedCost?.ToString());
            h = MixStr(h, c.RememberedMagicDomain?.ToString());
            h = MixBool(h, c.HasGuard);
            h = MixStr(h, c.AttachedToUid);
            h = MixStr(h, c.SealedByUid);

            h = MixBool(h, c.IsTapped);
            h = MixInt(h, c.Damage);
            h = MixInt(h, c.Trauma);
            h = MixInt(h, c.HasDamageShield ? 1 : 0);
            h = MixInt(h, c.CurrentInvestigation);
            h = MixInt(h, c.CurrentStrength);
            h = MixInt(h, c.CurrentPower);
            h = MixInt(h, c.CurrentDefense);
            h = c._magicDomains.IsDeferred ? MixInt(h, 0) : MixIntList(h, c._magicDomains.Existing);

            h = c._staticFlags.IsDeferred ? MixInt(h, 0) : MixIntList(h, c._staticFlags.Existing);
            h = c._subCategories.IsDeferred ? MixInt(h, 0) : MixStrList(h, c._subCategories.Existing);
            h = c._removedSubCategories.IsDeferred ? MixInt(h, 0) : MixStrList(h, c._removedSubCategories.Existing);
            h = MixInt(h, c.CategoryFlagOverride);
            h = MixStr(h, c.CardNameOverride);
            h = MixBool(h, c.PrintedEffectsSuppressed);
            h = c._grantedKeywords.IsDeferred ? MixInt(h, 0) : MixStrList(h, c._grantedKeywords.Existing);
            h = MixInt(h, c.BarrierActive.HasValue ? c.BarrierActive.Value ? 2 : 1 : 0);
            h = MixInt(h, c.SpiritActive.HasValue ? c.SpiritActive.Value ? 2 : 1 : 0);
            h = MixBool(h, c.ShieldTriggerBlocked);
            h = c._grantedIcons.IsDeferred ? MixInt(h, 0) : MixStrList(h, c._grantedIcons.Existing);
            h = c._grantedAttributes.IsDeferred ? unchecked(MixInt(h, 0) * FnvPrime) : MixIntMap(h, c._grantedAttributes.Existing);
            h = MixInt(h, c.CurrentFirstStrikeInvestigation);
            h = MixInt(h, c.CurrentFirstStrikeStrength);
            h = MixBool(h, c.CovertPowerSuppressed);
            // 【2026-11-19·R12】失去层变化不一定改四项数值（例如本来就没有该图标），
            // 但会让客户端"具有/数量"查询分叉 ⇒ 必须入指纹。
            h = MixStrList(h, c.IconLossAttrs);
            h = MixIntMap(h, c.FinalIconCounts);

            h = MixBool(h, c.EnteredThisTurn);
            h = MixInt(h, c.VersionId);
            h = c._counters.IsDeferred ? unchecked(MixInt(h, 0) * FnvPrime) : MixIntMap(h, c._counters.Existing);

            h = MixStr(h, c.BaseTemplateUid);
            h = MixBool(h, c.IsTransformed);
            // 【CQ005·2026-11-30】复制品的来源模板/保留能力：变化时 `TemplateUid` 与四项数值**可能都不变**
            // （复制另一个同费用同属性的角色），不入指纹客户端就永远收不到"它变成了复制品"。
            h = MixStr(h, c.CopySourceTemplateUid);
            h = MixStr(h, c.CopyRetainedEffectId);
            h = MixBool(h, c.AbilityUsedThisTurn);
            h = c._usedAbilityIds.IsDeferred ? MixInt(h, 0) : MixStrList(h, c._usedAbilityIds.Existing);
            h = c._usedAbilityCounts.IsDeferred ? MixInt(h, 0) : MixIntList(h, c._usedAbilityCounts.Existing);
            h = c._usedAbilityIdsGame.IsDeferred ? MixInt(h, 0) : MixStrList(h, c._usedAbilityIdsGame.Existing);
            h = c._usedAbilityCountsGame.IsDeferred ? MixInt(h, 0) : MixIntList(h, c._usedAbilityCountsGame.Existing);
            // 【P05·2026-11-13】"下一次…时"的机会态也要参与指纹：机会在**发动时**登记、
            // 在**获胜收集时**消费，两者都不改其它字段 ⇒ 不入指纹则客户端收不到这次变化。
            h = c._opportunityIds.IsDeferred ? MixInt(h, 0) : MixStrList(h, c._opportunityIds.Existing);

            return h;
        }

        private static long MixInt(long h, int v) => unchecked((h ^ (uint)v) * FnvPrime);

        private static long MixBool(long h, bool v) => unchecked((h ^ (v ? 1u : 0u)) * FnvPrime);

        /// <summary>null 与空串必须可区分（`TemplateUid=null` 是隐藏占位的标志）。</summary>
        private static long MixStr(long h, string s)
        {
            if (s == null) return unchecked((h ^ 0x9E3779B9u) * FnvPrime);
            h = MixInt(h, s.Length);
            for (int i = 0; i < s.Length; i++) h = unchecked((h ^ s[i]) * FnvPrime);
            return h;
        }

        private static long MixIntList(long h, List<int> list)
        {
            if (list == null) return unchecked((h ^ 0x85EBCA6Bu) * FnvPrime);
            h = MixInt(h, list.Count);
            for (int i = 0; i < list.Count; i++) h = MixInt(h, list[i]);
            return h;
        }

        private static long MixIntList(long h, List<MagicDomain> list)
        {
            if (list == null) return unchecked((h ^ 0x85EBCA6Bu) * FnvPrime);
            h = MixInt(h, list.Count);
            for (int i = 0; i < list.Count; i++) h = MixInt(h, (int)list[i]);
            return h;
        }

        private static long MixStrList(long h, List<string> list)
        {
            if (list == null) return unchecked((h ^ 0xC2B2AE35u) * FnvPrime);
            h = MixInt(h, list.Count);
            for (int i = 0; i < list.Count; i++) h = MixStr(h, list[i]);
            return h;
        }

        /// <summary>字典按"逐项指纹的异或"聚合 ⇒ 与遍历顺序无关（`Dictionary` 顺序不作保证）。</summary>
        private static long MixIntMap(long h, Dictionary<string, int> map)
        {
            if (map == null) return unchecked((h ^ 0x27D4EB2Fu) * FnvPrime);
            long acc = 0L;
            foreach (var kv in map)
            {
                long e = FnvOffset;
                e = MixStr(e, kv.Key);
                e = MixInt(e, kv.Value);
                acc ^= e;
            }
            h = MixInt(h, map.Count);
            return unchecked((h ^ acc) * FnvPrime);
        }
    }
}
