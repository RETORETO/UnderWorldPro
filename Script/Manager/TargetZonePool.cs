using System.Collections.Generic;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【K14·目标种类扩展（墓地 / 手牌 / 资产）】候选池与合法性判定的**单一实现**（用户 2026-09 口径）。
    ///
    /// 规则口径（已确认）：
    ///  · **允许指定对手的手牌 / 墓地 / 资产**（卡面用"你墓地"/"对手墓地"等限定 → 由 `TargetSpec.Restrictions` 的
    ///    `Friendly`/`Enemy` 表达，本类据 `sourceController` 求值）；
    ///  · **结算时若目标的位置版本号变动则丢失目标** —— 复用既有 D16 版本号逻辑
    ///    （`ZoneManager.FireMoved` 对**除"争夺区→争夺区"外的一切区域切换**都 `BumpVersion`，
    ///     含"进入/离开资产区"；`TurnManager.IsTargetLost` 比对入栈版本号），本类不新增任何丢失判据。
    ///
    /// 覆盖面：`TargetSpec.Kind` 为 `Graveyard` / `Hand` / `Asset` 的目标（这三类是"区域牌堆目标"，
    /// 不属于争夺区，因此候选池与选择窗口都不走"场上点选"，而走**选卡窗**，见 `TurnManager.EnsureTargetThenPush`）。
    ///
    /// 候选合法性 = ① 大类（按实例所在区域映射）② `TargetSpec.Filter` 文本筛选
    /// （语法复用 `DeckSearchFilter`：`类别:` / `子类别:` / `费用<=N` / `关键字:` / `组织:` / `卡名:`，未知字段 fail-closed）
    /// ③ `TargetSpec.Restrictions`（`Friendly`/`Enemy`/`StaticSubCategory`… 与打出处共用 `TargetValidity.CheckRestrictions`）。
    /// </summary>
    public static class TargetZonePool
    {
        public static bool IsSealedOnCouncilOf(CardInstance card, int seat)
            => seat is 1 or 2 && card?.CurrentZone == CardZone.SealedZone
               && card.SealedBy is { CurrentZone: CardZone.CouncilZone } council
               && council.EffectiveControllerId == seat;

        /// <summary>该目标大类是否属于"非争夺区目标"（墓地 / 手牌 / 资产 / 附属 / 秘社 / 封印）——决定候选池与选择窗口的分支。
        /// 【2026-09 用户口径】候选池**允许扩大**到 附属区 + 秘社群（此前取目标候选只扫争夺区，
        /// 导致"横置目标角色**或附属**"这类卡（JC013 等）永远取不到附属目标）。
        /// 这些区域里的卡都没有场上 CardUI（附属/秘社虽在场上但通过宿主/秘社容器渲染，无法用"点场上的卡"统一命中），
        /// 故统一走**选卡窗**（单机 `PromptPickCard`／联机 `Kind.SelectZoneCard`）。</summary>
        public static bool IsZonePileKind(TargetKind kind)
            => kind == TargetKind.Graveyard || kind == TargetKind.Hand || kind == TargetKind.Asset
            || kind == TargetKind.Attachment || kind == TargetKind.Council || kind == TargetKind.Seal
            // 【XQ 批M·2026-11-04】堆叠区（XQ004 抹除现实「终止目标堆叠中的卡牌」）：
            // 打出中的卡本体在响应窗口期间就在 `CardZone.Stack`，场上没有它的 CardUI ⇒ 走选卡窗。
            // 用户口径："以堆叠区内卡为对象采用 CAT2"（`CardPickChannel.IsCat1` 对 Stack 本来返回 false）。
            || kind == TargetKind.StackCard;

        /// <summary>该 TargetSpec 是否按"非争夺区目标"处理（`Kind` 或 `KindAlt` 任一命中即可；
        /// 【P3】复合目标限制 `SpecAlt` 那条命中也算）。</summary>
        public static bool IsZonePileSpec(TargetSpec spec)
            => spec != null && (IsZonePileKind(spec.Kind) || IsZonePileKind(spec.KindAlt)
                                || (spec.SpecAlt != null && IsZonePileSpec(spec.SpecAlt)));

        /// <summary>
        /// 【2026-09·JC043② 用户口径】该目标大类虽然"不在争夺区"，但**有场上的卡 UI 可以直接点**：
        /// 附属/封印（渲染在宿主卡旁）、秘社（渲染在秘社群）。
        /// 这些目标**不再**走"按钮列表选卡窗"，而走**场上高亮 + 点击**（与争夺区角色同一交互）；
        /// 只有真正"没有场上 UI"的（墓地/手牌/牌库/资产区等）才用列表窗。
        /// </summary>
        public static bool IsFieldVisibleKind(TargetKind kind)
            => kind == TargetKind.Attachment || kind == TargetKind.Seal || kind == TargetKind.Council;

        /// <summary>该 TargetSpec 是否涉及"场上可点目标"（`Kind`/`KindAlt`/`SpecAlt` 任一命中）。</summary>
        public static bool IsFieldVisibleSpec(TargetSpec spec)
            => spec != null && (IsFieldVisibleKind(spec.Kind) || IsFieldVisibleKind(spec.KindAlt)
                                || (spec.SpecAlt != null && IsFieldVisibleSpec(spec.SpecAlt)));

        private static CardZone? ZoneOf(TargetKind kind)
            => kind == TargetKind.Graveyard ? CardZone.Graveyard
             : kind == TargetKind.Hand ? CardZone.Hand
             : kind == TargetKind.Asset ? CardZone.AssetZone
             : kind == TargetKind.Attachment ? CardZone.AttachedZone
             : kind == TargetKind.Council ? CardZone.CouncilZone
             : kind == TargetKind.Seal ? CardZone.SealedZone
             : kind == TargetKind.StackCard ? CardZone.Stack
             : (CardZone?)null;   // null = "本池不负责（争夺区/地区/玩家等）"

        /// <summary>该目标大类在提示文案里的说法（供选择窗口）。</summary>
        public static string DescribeZone(TargetKind kind)
            => kind == TargetKind.Graveyard ? "墓地"
             : kind == TargetKind.Hand ? "手牌"
             : kind == TargetKind.Asset ? "资产区"
             : kind == TargetKind.Attachment ? "附属区"
             : kind == TargetKind.Council ? "秘社"
             : kind == TargetKind.Seal ? "封印区"
             : kind == TargetKind.StackCard ? "堆叠"
             : "区域";

        /// <summary>
        /// 按 TargetSpec 枚举候选实例：只枚举**非争夺区**（墓地/手牌/资产/附属/秘社/封印；争夺区由既有候选池负责）。
        /// `KindAlt` 非 None 时两个大类的候选合并（OR 语义）。
        /// `localAreaUid` 非空且 `spec.IsLocalZone` 时，只保留 `ZoneDetailId == localAreaUid` 的候选（"本地区"语义；
        /// 秘社无地区归属，会被排除）。
        /// 顺序：先 `Kind` 的各玩家桶（P1→P2），再 `KindAlt` 的桶——确定性顺序，便于双端同解与测试断言。
        /// </summary>
        public static List<CardInstance> Collect(TargetSpec spec, int sourceController, ZoneManager zm,
            PlayerManager pm = null, string localAreaUid = null)
        {
            var result = new List<CardInstance>();
            if (spec == null || zm == null || !IsZonePileSpec(spec)) return result;
            CollectOne(spec, sourceController, zm, pm, localAreaUid, result);
            // 【P3·复合目标限制】别名那条（OR）：并集去重，本体候选在前（确定性顺序，便于双端同解与测试断言）。
            if (spec.SpecAlt != null && IsZonePileSpec(spec.SpecAlt))
                CollectOne(spec.SpecAlt, sourceController, zm, pm, localAreaUid, result);
            return result;
        }

        private static void CollectOne(TargetSpec spec, int sourceController, ZoneManager zm,
            PlayerManager pm, string localAreaUid, List<CardInstance> result)
        {
            var kinds = new List<TargetKind> { spec.Kind };
            if (spec.KindAlt != TargetKind.None && spec.KindAlt != spec.Kind) kinds.Add(spec.KindAlt);

            foreach (var kind in kinds)
            {
                var zone = ZoneOf(kind);
                if (zone == null) continue;   // 该大类由别的候选池负责
                // TargetValidity 使用当前引擎查墓地封锁。只共享当前候选扫描，不跨异步选择或支付。
                using var scan = zone == CardZone.Graveyard ? EffectEngine.Instance?.JoinReadOnlyProjection() : null;
                for (int p = 1; p <= 2; p++)
                {
                    var cards = zone == CardZone.Graveyard ? zm.GetGraveyardCardsForEffect(sourceController, p)
                        : kind == TargetKind.Attachment ? zm.GetFieldAttachments(p)
                        : zm.GetZoneCards(zone.Value, p);
                    foreach (var c in cards)
                    {
                        if (c == null || c.IsHidden && !(c.IsPlanFaceDown && c.CurrentZone == CardZone.AttachedZone)) continue;
                        if (result.Contains(c)) continue;        // 两个大类可能命中同一张（如附属同时也是资产？防御性去重）
                        if (spec.IsLocalZone && !string.IsNullOrEmpty(localAreaUid)
                            && !string.Equals(c.ZoneDetailId ?? "", localAreaUid, System.StringComparison.Ordinal)) continue;
                        if (!MatchesOne(spec, c, sourceController, pm)) continue;
                        result.Add(c);
                    }
                }
            }
        }

        /// <summary>单个候选是否合法（大类 ∨ `KindAlt` ＋ 结构化 `Filter` ＋ `Restrictions`；`SpecAlt` 整条 OR）。</summary>
        public static bool Matches(TargetSpec spec, CardInstance c, int sourceController, PlayerManager pm = null)
            => MatchesOne(spec, c, sourceController, pm);

        private static bool MatchesOne(TargetSpec spec, CardInstance c, int sourceController, PlayerManager pm = null)
        {
            if (spec == null || c == null) return false;
            // 【S03·单一评估入口】不再自己拼"大类映射 + Filter + Restrictions"三段，
            // 直接走 `TargetValidity.Evaluate`（取目标阶段）——激活/结算两处也走同一个函数，
            // 于是"候选里能选的 / 发动时认的 / 结算时仍认的"天然同解（JC039／JC117／XQ039 的根因）。
            // `SpecAlt` 的整条 OR 也在 `Evaluate` 内部处理，此处不再各写一遍。
            // 注：`Filter` 只在 pile 声明上参与结构化筛选（争夺区声明里的 Filter 存量是自然语言特例，
            // 见 `TargetValidity.MatchesPileFilter`）；"本地区"由调用方按区域枚举负责（与旧实现一致）。
            var ctx = TargetEvaluationContext.Selection(null, pm, sourceController);
            if (!TargetValidity.Evaluate(spec, c, ctx).valid) return false;
            // 【保留旧口径】非 pile 声明上的 `Filter` 历史上在候选侧**无条件**按检索语法过滤
            // （如 MSLC06 模式目标的"不具有魔法领域图标"）；`Evaluate` 里 `MatchesPileFilter` 只对 pile 生效，
            // 故这里把争夺区那一半的原行为补回来，避免"候选比旧版更宽"的静默回归。
            if (!IsZonePileSpec(spec) && !string.IsNullOrWhiteSpace(spec.Filter)
                && !DeckSearchFilter.Matches(spec.Filter, c)) return false;
            return true;
        }

        /// <summary>把候选实例转成 UID 列表（丢给既有选择窗口/决策请求用）。</summary>
        public static List<string> CollectUids(TargetSpec spec, int sourceController, ZoneManager zm,
            PlayerManager pm = null, string localAreaUid = null)
            => Collect(spec, sourceController, zm, pm, localAreaUid).ConvertAll(c => c.UID);

        /// <summary>
        /// 【2026-11-01·批次五】**完整候选＝非争夺区（`Collect`）∪ 争夺区角色/暗藏者**。
        ///
        /// 为什么必须有这一层：`Collect` 只覆盖"区域牌堆"（墓地/手牌/资产/附属/秘社/封印），
        /// 遇到 `Kind=Character` 的那一半会**直接跳过**（`ZoneOf` 返回 null）。于是卡文写了
        /// "目标**角色或附属**"这类混合声明（MSJC013 计时者①）时：
        ///  · 场上只有角色、秘社上没有附属 ⇒ 候选 0 ⇒ `HasLegalTarget` 假 ⇒ **能力恒置灰**
        ///    （用户实测："在秘社上没有附属的时候按钮置灰了"）；
        ///  · 两种都有 ⇒ 候选只剩附属一张 ⇒ 玩家根本选不到角色。
        ///
        /// 触发路径（`TurnManager.GetTargetUidsForSpec`）早已用 `AreaKindsOf + AppendAreaZoneCandidates`
        /// 补上了这一半，但**可发动性判定**与**客户端候选**没有 ⇒ 三处口径不一致。本方法把那一半
        /// 收成**一份实现**，三者共用（与"目标合法性只有一处实现"的纪律一致）。
        ///
        /// 顺序：非争夺区在前（`Collect` 既有顺序），争夺区按 `GetAreaCards()` 顺序追加——确定性，双端同解。
        /// </summary>
        public static List<CardInstance> CollectUnified(TargetSpec spec, int sourceController, CardManager cm,
            ZoneManager zm, PlayerManager pm = null, string localAreaUid = null, CardInstance source = null)
        {
            var result = Collect(spec, sourceController, zm, pm, localAreaUid);
            if (spec == null || cm == null) return result;
            if (!AnyAreaKind(spec)) return result;   // 声明里没有角色/暗藏者 ⇒ 争夺区那一半不参与

            bool local = spec.IsLocalZone
                || (spec.Restrictions != null && spec.Restrictions.Contains(TargetRestriction.LocalZone));
            bool canTargetSelf = spec.CanTargetSelf;
            foreach (var c in cm.GetAreaCards() ?? new List<CardInstance>())
            {
                if (c == null || c.IsHidden || c.IsDying) continue;
                if (c == source && !canTargetSelf) continue;
                if (result.Contains(c)) continue;
                if (local && !string.IsNullOrEmpty(localAreaUid)
                    && !string.Equals(c.ZoneDetailId ?? "", localAreaUid, System.StringComparison.Ordinal)) continue;
                if (!Matches(spec, c, sourceController, pm)) continue;
                result.Add(c);
            }

            // 【JZ072/073·2026-11-27】「角色」候选还要包含**住在附属区、但按卡面仍是角色**的双类别卡
            // （结附于地区：JZ072/JZ073；结附于角色：JC121）——`GetAreaCards()` 只扫 `AreaZone`，
            // 扫不到它们 ⇒ 可发动性判定与客户端候选都会漏（表现为"目标角色的效果选不到、按钮还置灰"）。
            // 与 `TurnManager.AppendAreaZoneCandidates` 的补充枚举同一判据（`IsAttachedCharacterQualified`）。
            // 上方 AnyAreaKind 已限定为角色或暗藏者，两者都要枚举地区附属并复检朝向。
            if (zm != null)
            {
                foreach (var c in zm.GetZoneCards(CardZone.AttachedZone, 0))
                {
                    if (c == null || c.IsHidden || c.IsDying) continue;
                    if (!CardManager.IsAttachedCharacterQualified(c)) continue;
                    if (c == source && !canTargetSelf) continue;
                    if (result.Contains(c)) continue;
                    if (local && !string.IsNullOrEmpty(localAreaUid)
                        && !string.Equals(c.ZoneDetailId ?? "", localAreaUid, System.StringComparison.Ordinal)) continue;
                    if (!Matches(spec, c, sourceController, pm)) continue;
                    result.Add(c);
                }
                zm.ApplyCovertDisplayOrder(result, card => card);
            }
            return result;
        }

        /// <summary>该目标声明（含 `KindAlt` / `SpecAlt` 的 OR）是否可能命中**争夺区**大类。</summary>
        private static bool AnyAreaKind(TargetSpec spec)
        {
            if (spec == null) return false;
            if (spec.Kind is TargetKind.Character or TargetKind.Covert) return true;
            if (spec.KindAlt is TargetKind.Character or TargetKind.Covert) return true;
            return spec.SpecAlt != null && AnyAreaKind(spec.SpecAlt);
        }
    }
}
