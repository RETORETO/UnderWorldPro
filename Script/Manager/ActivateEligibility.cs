using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Game.Entities;
using System.Collections.Generic;
using System.Linq;
using Script.Enums;

namespace Script.Manager
{
    /// <summary>
    /// D9 激活框架：可发动性判定服务。
    /// 判定一张场上卡当前是否可被玩家发动角色激活能力，条件：
    ///  1) 卡面含 CharacterActivated（或 AttachmentActivated）效果；
    ///  2) 当前玩家拥有优先权（TurnManager.PriorityPlayerId == 卡控制者）；
    ///  3) 费用足够（PlayerManager.GetAvailableMana >= Cost）；
    ///  4) 若有需选目标的效果，则场上存在至少一个合法目标（角色/暗藏者等）。
    /// 调用方可据此给卡牌加"可发动高亮边框"，或在拖拽落点校验时复用 IsLegalActivateTarget。
    /// </summary>
    public static class ActivateEligibility
    {
        /// <summary>
        /// 【2026-11-10·E2】`ActivateWindow` 是否属于**快速档**（快速 / 快速行动）。
        ///
        /// 为什么单独抽出来：旧实现三处都用 `ActivateWindow.Contains("行动")` 判"行动窗口"，
        /// 而 **「快速行动」这个字符串本身也包含「行动」** ⇒ 写成「快速行动」的能力被误锁成
        /// "仅在自己行动步骤 + 堆叠为空 + 有行动权"，完全失去响应能力（卡文明确是快速行动）。
        /// 数据侧现有四种写法：`行动`(77) / `快速`(50) / `快速行动`(3，XQ007/XQ030/XQ039) / `准备`(1)，
        /// 判定必须**先看"快速"**，不能只看"行动"。
        /// </summary>
        public static bool IsQuickActionWindow(string window)
            => !string.IsNullOrEmpty(window) && window.Contains("快速", System.StringComparison.Ordinal);

        /// <summary>
        /// 【2026-11-10·E2】是否受"行动窗口"门禁（自己行动步骤 + 堆叠为空 + 有行动权）。
        /// `emptyMeansAction`：规则门禁传 true，未声明窗口的激活能力按普通行动处理。
        /// 「快速行动」/「快速」一律 false（优先权即可发动），`准备` 等其它值也 false（由 `PhaseGateRule` 管）。
        /// </summary>
        public static bool NeedsActionWindow(string window, bool emptyMeansAction = false)
        {
            if (IsQuickActionWindow(window)) return false;
            if (string.IsNullOrEmpty(window)) return emptyMeansAction;
            return window.Contains("行动", System.StringComparison.Ordinal);
        }

        internal static bool CanStartPlayerActivation(TurnManager turn, EffectData effect, int playerId, out string reason)
        {
            reason = null;
            if (turn.PlayerManagerRef?.IsGameOver == true) { reason = "对局已结束"; return false; }
            if (turn.IsAtomicLocked) { reason = "正在等待结算或选择，不能发动能力"; return false; }
            if (turn.PriorityPlayerId != playerId) { reason = "当前没有优先权"; return false; }
            if (turn.IsStackLockedByNonResponsivePlay()) { reason = "当前堆叠不能被响应"; return false; }
            if (PhaseGateRule.IsExcluded(effect, turn)) { reason = "当前阶段不能发动该能力"; return false; }
            return !NeedsActionWindow(effect.ActivateWindow, emptyMeansAction: true)
                || turn.CanEnterBasicActionMask(playerId, out reason);
        }

        /// <summary>
        /// 【2026-11-01 收敛·秘社批次】**单条激活能力**"此刻能否发动"的**唯一实现**。
        ///
        /// 为什么必须单一：本轮用户一次性报出 6 张秘社卡"满足前置时按钮灰色"，根因不是某张卡写错，
        /// 而是**同一件事有四处判定**且互不同步：
        ///  ① 服务端 `CanActivate`（候选/高亮/意图入口）；
        ///  ② `GetEligibleAbilities`（效果候选枚举）；
        ///  ③ 联机投影 `LegalityProjection`（客户端据此置灰，旧实现只判 `Condition.Predicate`）；
        ///  ④ 客户端 `ArenaOl.IsActivationEffectDisabled`（又一套本地粗判）。
        /// ④ 只看得见"次数/横置/目标候选"，**看不见**"牌作代价候选不足（爱弗罗德/貘组/颂亡者）"、
        /// "手牌无合格封印候选（貘组①）"、"目标地区无候选" ⇒ "能点、点了被服务端拒"；
        /// ③ 只看前置谓词 ⇒ "前置不满足却亮着"。两边都是多套口径的必然结果。
        ///
        /// 本方法按**权威结算路径**（`EffectEngine.ActivateAbility` 的门禁顺序）逐条复刻：
        /// 时机（角色/附属 vs 秘社）由调用方过滤，其余全在这里，一处改动四处同步。
        /// </summary>
        public static bool CanActivateEffect(CardInstance card, EffectData e, TurnManager tm, PlayerManager pm,
            CardManager cm, int activatorId = 0)
            => CheckActivateEffect(card, e, tm, pm, cm, out _, activatorId);

        /// <summary>
        /// 【2026-11-01】同上，但**带回第一条不满足的原因**（`reason`＝可直接给玩家看的短句）。
        ///
        /// 为什么要有：用户本轮连续报"场上有合法目标，按钮依然置灰并显示【无合法目标】"。
        /// 旧实现里 `CanActivateEffect` 只返回 bool，UI 那边 `EffectDisabledReason` 只能按
        /// "次数/前置/已横置"三条猜，其余**一律**落到"（无合法目标）"——于是"费用不够""不在行动窗口"
        /// "牌作代价候选不足"这些完全不同的原因全被显示成"无合法目标"，玩家和我都只能瞎猜。
        /// 现在原因就在**判定发生的地方**产出，UI 只负责显示，不可能再对不上。
        /// </summary>
        public static bool CheckActivateEffect(CardInstance card, EffectData e, TurnManager tm, PlayerManager pm,
            CardManager cm, out string reason, int activatorId = 0)
        {
            var (ok, why) = CheckActivateCore(card, e, tm, pm, cm, activatorId);
            reason = ok ? null : why;
            return ok;
        }

        /// <summary>门禁主体（返回"是否可发动 + 第一条不满足的原因"）。
        ///
        /// <para>【2026-11-17·R01】`activatorId`＝**谁在发动**（已认证的请求者座位）；0＝未提供，
        /// 退化为"当前优先权玩家"（旧行为，向后兼容）。</para>
        ///
        /// <para>为什么必须是参数而不是恒取 `tm.PriorityPlayerId`：判定要回答的是"**这个座位**此刻能不能发动"。
        /// 联机投影按查看者逐份生成（`LegalityProjection.Build(viewerPlayerId)`），若发动者恒取优先权玩家，
        /// 那么"优先权在 P1"时 P2 的那份投影也会把 P1 的 XQ022 标成可发动 ⇒ P2 视角亮着绿框、
        /// 但按下去服务端只认 P1（用户实测：F1/F2 切视角后 XQ022 高亮不随视角变化）。
        /// 判定语义：**发动者必须自己持有优先权**（双方可发动也不例外——"双方都能发动"只是解除了
        /// "必须是来源控制者"的限制，没有解除"必须轮到你"）。</para>
        /// </summary>
        internal static bool CanForecastQuickResponse(CardInstance card, EffectData effect, TurnManager tm,
            PlayerManager pm, CardManager cm, int actor) =>
            effect?.ActivateWindow?.StartsWith("快速", System.StringComparison.Ordinal) == true &&
            CheckActivateCore(card, effect, tm, pm, cm, actor, forecastResponse: true).ok;

        private static (bool ok, string reason) CheckActivateCore(CardInstance card, EffectData e, TurnManager tm,
            PlayerManager pm, CardManager cm, int activatorId = 0, bool forecastResponse = false)
        {
            if (card == null || e == null || tm == null || cm == null) return (false, "判定所需数据缺失");
            // 通用门禁 G0：暗藏/背面朝上的卡不可作为激活来源（唯一例外＝显式声明"暗藏者限定"的能力）。
            if (card.IsCovert && e.RequireSourceCovert != true) return (false, "暗藏者/背面朝上，不能发动");
            // 【P3·K20】印刷文本视作空白 ⇒ 该卡失去效果
            if (EffectEngine.Instance?.IsTextBlank(card) == true) return (false, "印刷文本视作空白（已失去效果）");
            // 控制权语义（D28/D29）：以**当前控制者**为发动方，且必须持有优先权
            // 【XQ 批K·2026-11-04】`ActivatableByBothSides`（XQ022）例外：发动方＝当前优先权玩家，
            // 即使它**不是**来源卡的控制者。
            // 【2026-11-17·R01】发动方改为**显式参数**（默认仍是优先权玩家，旧调用不变）：
            // 先判"这个座位此刻有没有行动权"，再判"控制者/双方可发动"这层归属。
            int actor = activatorId > 0 ? activatorId : tm.PriorityPlayerId;
            if (!forecastResponse && tm.PriorityPlayerId > 0 && actor != tm.PriorityPlayerId)
                return (false, $"当前没有优先权（行动权在 P{tm.PriorityPlayerId}）");
            if (!IsBothSidesActivatable(e) && card.ControllerId != actor) return (false, "当前没有优先权");
            // 【WM 批B·2026-11-09】**条件式**双向发动（WM057/WM063）：无条件声明之外的附加前提，
            // 只有"非控制者那一方"发动时才判（控制者自己不受限，见 `MeetsBothSidesPrereq` 注释）。
            if (IsBothSidesActivatable(e)
                && !MeetsBothSidesPrereq(e, card, actor, cm, out string bothReason))
                return (false, bothReason ?? "条件式双向发动的前提不满足");
            // 规则层原子锁：激活本身是原子操作，期间不可再发动
            // 【2026-11-03·用户指正】不再提供 `ignoreAtomicLock` 放宽：投影与权威入口共用本判定。
            // 理由：① 触发效果走 `TriggerRegistry` → `RunTriggerPhase` → 入堆叠，从不经过本门禁；
            // ② 最终态快照恒在锁外生成（`MatchHost.TryHandleIntent` 是 `HandleIntent` 之后才 `PushSnapshot`，
            //    `OnEngineChainSettled` 先 `ExitAtomicWhenIdle()` 再 `NotifyResolutionSettled()`）；
            // ③ 锁内只有"逐人决策中间态"快照，那一刻玩家本就该冻结 ⇒ 显示"不可发动"是真相。
            // 权威规则侧另有一份独立判定（`EffectEngine.ActivateAbility` 第 0 步）。
            if (tm.IsAtomicLocked) return (false, "结算未闭合（原子锁）");
            // 【XQ 批2】"本地区所有角色不能发动…行动能力" ⇒ 不生成候选（不是"生成了但点了无效"）
            if (EffectEngine.Instance?.IsAbilityLocked(card, "行动") == true) return (false, "本地区禁止发动行动能力");
            // 【WM096·2026-12-01】「受此结附的角色…其行动能力不能发动」（琥珀囚笼）：
            // 普通行动和快速行动共用激活门禁。触发能力走触发收集流程。
            if (EffectEngine.Instance?.IsHostLocked(card) == true) return (false, "受结附影响：行动能力不能发动");

            // 【LC028·2026-11-11 用户裁定】「不能被响应」**也封激活（行动）效果**：
            // 堆叠里还有一张声明该条的卡没结算前，任何**激活效果**都不可发动。
            // **触发效果不受限**——进场/死亡/回合开始等触发走 `TriggerRegistry` → `RunTriggerPhase`，
            // 从不经过本门禁（见上一条注释的第①点），所以这里不需要额外的白名单。
            if (tm.IsStackLockedByNonResponsivePlay())
                return (false, "堆叠中有「不能被响应」的卡尚未结算，不能发动激活效果");

            var pmRef = pm ?? cm.PlayerManagerRef;
            // 【XQ 批K】"双方都能发动" ⇒ 费用看**发动者**（actor），而不是控制者的
            // 【2026-11-17·R01】actor 已含"已认证请求者"语义（默认仍是优先权玩家）
            int manaPayerId = IsBothSidesActivatable(e) ? actor : card.ControllerId;
            int mana = pmRef?.GetAvailableMana(manaPayerId) ?? 0;

            // 方案C：效果粒度生效区（角色=争夺区 / 附属=附属区 / 秘社=秘社区 / 显式 Scope）
            if (!EffectEngine.IsEffectActiveInZone(e, card)) return (false, "当前所在区域不生效");
            // 【K26】阶段排除
            if (PhaseGateRule.IsExcluded(e, tm)) return (false, "当前阶段不可发动");
            // 【K23】/【A57】次数上限
            if (card.IsAbilityLimitReached(e.TurnUseKey(actor), e.MaxUsesPerTurn)) return (false, "本回合次数已用尽");
            if (card.IsGameAbilityLimitReached(e.EffectId, e.MaxUsesPerGame)) return (false, "本局次数已用尽");
            // 【K1】动态值 X 不可用（`代价数量` 例外：X 在入堆叠前才由支付产生，见 JC055②）
            if (!EffectEngine.IsCostPaidValue(e)
                && EffectEngine.Instance != null
                && EffectEngine.Instance.EvaluateDynamicValue(e, card, null, null, -1, out _, out _)
                   == EffectEngine.DynamicValueState.Blocked) return (false, "动态值 X 无法确定");
            // 【P3·K21】来源前提（暗藏者限定 / 地区子类别）
            if (!MeetsSourcePrereqs(card, e, AreaManagerRef, out string prereqReason))
                return (false, prereqReason ?? "来源前提不满足");
            // 费用
            if (e.RenownCost > 0 && EffectEngine.Instance?.HasRenown(manaPayerId, e.RenownCost) != true)
                return (false, $"名誉点不足（需 {e.RenownCost}）");
            // 【LC 秘社批2·2026-11-08·MSLC03】「支付 N【名誉点】**或** M」：名誉点够就**不必**看费用
            // （两条支付方式任一成立即可发动）。名誉点余额取自秘社上的指示物，与实扣侧同源。
            bool renownPays = e.RenownAltCost > 0
                              && EffectEngine.Instance != null
                              && EffectEngine.Instance.HasRenown(manaPayerId, e.RenownAltCost);
            if (!renownPays && e.Cost > mana)
                return (false, e.RenownAltCost > 0
                    ? $"费用不足（需 {e.Cost} 费用或 {e.RenownAltCost} 名誉点，可用 {mana} 费用 / {EffectEngine.Instance?.GetRenown(manaPayerId) ?? 0} 名誉点）"
                    : $"费用不足（需 {e.Cost}，可用 {mana}）");
            // 窗口门禁（D9）：行动类激活仅限【自己行动步骤 + 堆叠为空 + 有行动权】
            // 【2026-11-10·E2】走 `NeedsActionWindow`：「快速行动」含"行动"但属快速档，不能被锁进行动窗口。
            if (NeedsActionWindow(e.ActivateWindow, emptyMeansAction: true))
            {
                if (!tm.CanEnterBasicActionMask(actor)) return (false, "不在你的行动步骤（或堆叠未空）");
            }
            // 横置本角色作为代价 ⇒ 已横置不可再发动
            if (!string.IsNullOrEmpty(e.ActivateCondition) &&
                e.ActivateCondition.Contains("横置本角色") && card.IsTapped) return (false, "已横置，无法再横置自身");
            // 【神秘学博弈·手牌弃置自身代价】要求来源卡当前位于手牌区
            if (!string.IsNullOrEmpty(e.ActivateCondition) &&
                e.ActivateCondition.Contains("弃置本卡") && card.CurrentZone != CardZone.Hand)
                return (false, "此牌不在手牌中，无法弃置发动");
            // 【P3·K22】牺牲代价候选
            if (e.SacrificeCost != null && GetSacrificeCandidates(card, e).Count == 0) return (false, "没有可牺牲的候选");
            // 【NP48】"牺牲 N 个角色"：候选**不足 N 个**就不可发动（不是"有几个牺牲几个"）
            if (e.SacrificeManyCost != null)
            {
                int need = e.SacrificeManyCost.Count > 1 ? e.SacrificeManyCost.Count : 1;
                var manyCands = EffectEngine.Instance?.GetSacrificeCandidates(
                    card, e.SacrificeManyCost.Detail ?? new SacrificeCostSpec());
                int avail = manyCands?.Count ?? 0;
                if (avail < need) return (false, $"可牺牲的角色不足（需 {need}，仅 {avail}）");
            }
            // 【P3·K5】标志代价候选
            if (e.CounterCost != null && GetCounterCostCandidates(card, e).Count == 0) return (false, "没有可移除的标志");
            // 【P3·K15】目标地区候选
            if (e.NeedsAreaTarget)
            {
                int areaCount = GetAreaTargetCandidates(card, e).Count;
                if (areaCount == 0) return (false, "没有可选的目标地区");
                if (e.AreaTargetExcludesCardArea && areaCount < 2) return (false, "只有一个地区可选（要求不能原地）");
            }
            // 【P3】结算条件（前置谓词）
            if (!ConditionAllowsActivation(e, card)) return (false, "前置条件不满足");
            if (e.TargetPendingEntryAimingAtFriendlyCharacter && !tm.GetEntriesTargetingFriendlyCharacter(actor).Any())
                return (false, "没有以本方角色为目标的堆叠条目");
            // 卡目标：`Kind == None` 不参与（`EffectData.Target` 默认值非 null，忘了清空会永远不可发动）
            // 【XQ029·2026-11-11】`Target.Optional`＝"然后**你可以**…"的目标：没有合法候选也允许发动
            // （结算时依赖目标的动作会因目标为空而自动跳过，其余动作照常）。
            if (!forecastResponse && e.Target != null && e.Target.Kind != TargetKind.None && e.Target.NeedsSelection
                && !e.Target.Optional
                && !HasLegalTarget(card, e, cm, pmRef, tm.AreaManagerRef)) return (false, "没有合法的卡目标");
            if (!forecastResponse && !tm.CanFillActivationCardSlots(e, card, manaPayerId))
                return (false, "没有足够的合法目标填满必选卡槽");
            // 【秘社批次】牌作代价：候选不足 N 张且强制 ⇒ 不可发动
            if (!string.IsNullOrEmpty(e.TapCharacterCostFilter)
                && (EffectEngine.Instance?.GetTapCharacterCostCandidates(card, e, manaPayerId).Count ?? 0) == 0)
                return (false, "没有可横置的本方角色作为代价");
            if (e.CardCost != null)
            {
                int need = e.CardCost.Count > 0 ? e.CardCost.Count : 1;
                var cand = EffectEngine.Instance?.GetCardCostCandidates(card, e.CardCost, null, manaPayerId);
                int avail = cand?.Count ?? 0;
                // 【2026-11-01·颂亡者②】`ExcludeTargetCard`：目标卡（要进场的死域角色）不能同时作封印代价，
                // 而发动门禁时目标尚未选定 ⇒ 保守地要求候选数 ≥ need+1（多留 1 张给目标卡）。
                // 由此"至少墓地 8 张"＝ 7 张封印 + 1 张目标。
                int needTotal = e.CardCost.ExcludeTargetCard ? need + 1 : need;
                if (avail < needTotal && e.CardCost.Mandatory)
                    return (false, $"牌作代价不足（需 {needTotal} 张，可用 {avail} 张）");
            }
            // 【秘社批次·MSJC010①】"从手牌封印一张符合条件的牌"：无合格候选 ⇒ 不可发动
            // （用户实测："手牌没有【星辰】领域的卡时不能发动，现在可以发动"——本条此前只写在
            //  服务端 `CanActivateCouncil` 里，投影/客户端看不到 ⇒ 按钮亮着、点了被拒）
            if (!EffectEngine.HasSealHandCandidate(e, card, tm)) return (false, "手牌中没有符合条件的封印候选");
            return (true, null);
        }

        /// <summary>返回某玩家当前所有可发动的激活能力（含来源卡与对应 EffectData）。</summary>
        public static bool HasCharacterSealScopedActivation(CardInstance card)
            => card?.CurrentZone == CardZone.SealedZone && CardManager.IsFaceUpAreaCharacter(card.SealedBy)
                && GetAllActivateAbilities(card).Exists(effect => effect?.Scope == ZoneScope.AreaOrSealedOnCharacter);

        public static List<(CardInstance Source, EffectData Ability)> GetEligibleAbilities(int playerId, TurnManager tm, PlayerManager pm, CardManager cm)
        {
            var result = new List<(CardInstance, EffectData)>();
            if (tm == null || pm == null || cm == null) return result;

            // 门禁 2：当前必须拥有优先权
            if (tm.PriorityPlayerId != playerId) return result;

            // 遍历场上卡，按"当前控制者"过滤（核心需求 / D28）：夺控场景下以 ControllerId 归属，
            // 而非 OwnerId，确保控制者才能发动其控制的卡。
            // 【K27】"**手牌行动**"：显式声明 `Scope = ZoneScope.HandZone` 的激活类效果可在**手牌**中发动
            // （JC110「手牌行动4」）→ 候选扫描把该玩家的手牌也纳入（效果粒度生效区判定会筛掉其余手牌效果）。
            var field = cm.GetAreaCards() ?? new List<CardInstance>();
            var scan = new List<CardInstance>(field);
            var handCards = cm.ZoneManagerRef?.GetZoneCards(CardZone.Hand, playerId);
            if (handCards != null)
                foreach (var h in handCards)
                    if (h != null && h.ControllerId == playerId && !scan.Contains(h)) scan.Add(h);
            // 【LC 批B4·2026-11-07】**"墓地行动"**（`Scope = ZoneScope.Graveyard` 的激活类效果，LC026③）：
            // 与手牌行动同构，把该玩家墓地里**显式声明墓地生效区**的卡也纳入候选。
            // 只收声明过的卡（不是整个墓地）：`CanActivateEffect` 的生效区判定本就会筛掉其余效果，
            // 这里先筛一遍是为了别把几十张墓地卡无谓地带进遍历。
            var graveCards = cm.ZoneManagerRef?.GetGraveyardCards(playerId);
            if (graveCards != null)
                foreach (var g in graveCards)
                    if (g != null && g.ControllerId == playerId
                        && g.CurrentZone.IsGraveyardLike()
                        && HasGraveyardScopedActivation(g) && !scan.Contains(g)) scan.Add(g);
            if (cm.ZoneManagerRef != null)
            {
                foreach (var asset in cm.ZoneManagerRef.GetZoneCards(CardZone.AssetZone, playerId))
                    if (HasAssetScopedActivation(asset) && !scan.Contains(asset)) scan.Add(asset);
                foreach (var sealedCard in cm.ZoneManagerRef.GetZoneCards(CardZone.SealedZone, playerId))
                    if (HasCharacterSealScopedActivation(sealedCard) && !scan.Contains(sealedCard))
                        scan.Add(sealedCard);
            }
            foreach (var card in scan)
            {
                if (card == null) continue;
                // 【XQ 批K·2026-11-04】"**双方玩家都能够发动此能力**"（XQ022）：
                // 原来在**遍历效果之前**就按控制者整卡排除，本标志为真的卡必须改成**逐效果**判定
                // （同一张卡上的其余能力仍只归控制者）。`ownCard == false` 时只认 `IsBothSidesActivatable`
                // （无条件 XQ022 ＋ 有前提的 WM057/WM063）。
                bool ownCard = card.ControllerId == playerId;
                // 【P3·K20】"文本视作空白"的卡失去效果 → 不提供任何候选能力（JC101）
                if (Script.Manager.EffectEngine.Instance?.IsTextBlank(card) == true) continue;
                // 【XQ 批2·2026-10-31】"本地区所有角色不能发动…行动能力"（XQ001 联会禁音使）：
                // **不生成候选**（不是"生成了但点了无效"）——UI 不该给出一张点了没反应的卡，
                // 否则玩家会以为是 bug。判定在 EffectEngine（按来源卡当前所在地区实时匹配）。
                if (Script.Manager.EffectEngine.Instance?.IsAbilityLocked(card, "行动") == true)
                {
                    continue;
                }
                // 秘社卡（`CouncilTemplate`）与玩家卡（`PlayerTemplate`）走**同一份**单条判定：
                // 只有"时机"不同，其余门禁完全一致（见 `CanActivateEffect`）。
                if (card?.PlayerTemplate is PlayerCardData)
                {
                    // 【P3·K13】候选＝卡面固有激活能力 ∪ **运行期授予的**激活能力（JC019 镇魔枪授予宿主的那条）
                    foreach (var e in GetAllActivateAbilities(card))
                    {
                        if (e == null) continue;
                        if (e.Timing is not (EffectTiming.CharacterActivated or EffectTiming.AttachmentActivated)) continue;
                        if (!ownCard && !IsBothSidesActivatable(e)) continue;   // 【XQ 批K】XQ022 ／【WM 批B】WM057/063
                        if (!CanActivateEffect(card, e, tm, pm, cm)) continue;
                        result.Add((card, e));
                    }
                }
                else if (card?.CouncilTemplate is CouncilCardData councilTmpl)
                {
                    if (!ownCard) continue;   // 秘社卡未纳入"双方可发动"（暂无卡文需要；`BothSidesPrereq` 在秘社卡上也同样无效）
                    foreach (var opt in councilTmpl.ActivationOptions)
                    {
                        if (opt?.EffectDataList == null) continue;
                        foreach (var e in opt.EffectDataList)
                        {
                            if (e == null || e.Timing != EffectTiming.CouncilActivated) continue;
                            if (!CanActivateEffect(card, e, tm, pm, cm)) continue;
                            result.Add((card, e));
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>判定某张场上卡能否发动其激活能力（用于单卡高亮）。
        /// <param name="pm">本对局的 PlayerManager（多对局隔离 / 客户端投影）：需选目标的效果经它求值条件式限制，缺失会失真。</param>
        /// <summary>
        /// 【2026-09·诊断】"此刻为什么不能发动"的**可读原因**（**仅供日志/UI 提示，不参与任何规则判定**）。
        ///
        /// 背景（用户实测）："JC042/JC044 偶尔出现无法双击唤醒效果，**卡有高亮，而且双击完全没有程序 LOG**"。
        /// 根因是单机双击链路 `Arena.OpenAttachmentActivateChoice` 里 `CanActivate` 不通过时**静默 return**
        /// —— 而高亮是**上一次刷新**（优先权变化/视觉脏标记）算好的；点击那一刻若门禁变为不满足
        /// （原子操作进行中 / 优先权转移 / 费用或次数不够 / 已横置 / 代价候选耗尽 / 阶段窗口已过…），
        /// 就表现为"高亮着却怎么点都没反应、也不打日志"。本方法按 `CanActivate` 的门禁顺序粗查一遍，
        /// 返回第一条不满足的说明（全部通过返回 `null`），供调用方**打日志 + 刷新高亮**（让 UI 与规则自洽）。
        /// 注：与 `CanActivate` 的细分门禁相比本方法更粗（只用于解释），**规则判定仍以 `CanActivate` 为准**。
        /// </summary>
        public static string DiagnoseActivateBlock(CardInstance card, TurnManager tm, PlayerManager pm, CardManager cm)
        {
            if (card == null) return "卡实例为空";
            if (card.IsCovert) return "暗藏/背面朝上，不可作为激活来源";
            if (Script.Manager.EffectEngine.Instance?.IsTextBlank(card) == true) return "印刷文本视作空白（失去效果）";
            var playerId = card.ControllerId;
            if (tm != null && tm.PriorityPlayerId != playerId)
                return $"当前没有优先权（优先权在 P{tm.PriorityPlayerId}，本卡控制者 P{playerId}）";
            if (tm != null && tm.IsAtomicLocked) return "原子操作进行中（结算/决策未闭合，规则层原子锁）";
            if (CanActivate(card, tm, pm, cm)) return null;
            return "该卡当前没有任何可发动的激活能力（费用/阶段窗口/每回合次数/发动代价/目标不满足）";
        }

        /// <summary>
        /// 【2026-10 用户口径·JC093】该激活能力是否**因次数上限用尽**而不可发动
        /// （`MaxUsesPerTurn`／`MaxUsesPerGame`；0＝不限次）——**候选/高亮/逐项置灰/直发判定共用同一份**。
        /// 用途：单机 `Arena.OpenAttachmentActivateChoice` 与联机 `ArenaOl.IsActivationEffectDisabled`
        /// 据此把用尽的能力**置灰**；"全部用尽"时双击**不开面板、无反馈**
        /// （用户口径："使用两次效果后双击不需要反馈"）。
        /// </summary>
        public static bool IsAbilityUsesExhausted(CardInstance card, EffectData e, int activatorId = -1)
            => card != null && e != null
               && (card.IsAbilityLimitReached(e.TurnUseKey(activatorId > 0 ? activatorId : card.ControllerId), e.MaxUsesPerTurn)
                   || card.IsGameAbilityLimitReached(e.EffectId, e.MaxUsesPerGame));

        /// <summary>一组激活能力是否**全部**已因次数上限用尽（UI 据此静默忽略双击，不开面板）。</summary>
        public static bool AllAbilitiesUsesExhausted(CardInstance card, List<EffectData> abilities, int activatorId = -1)
        {
            if (card == null || abilities == null || abilities.Count == 0) return false;
            foreach (var e in abilities)
                if (!IsAbilityUsesExhausted(card, e, activatorId)) return false;
            return true;
        }

        public static bool CanActivate(CardInstance card, TurnManager tm, PlayerManager pm, CardManager cm,
            int activatorId = 0)
        {
            if (card == null) return false;
            // 秘社卡：`PlayerTemplate == null`，改走 `CouncilTemplate.ActivationOptions`（同一份判定）
            if (card.PlayerTemplate is not PlayerCardData)
            {
                if (card.CouncilTemplate is CouncilCardData councilTmpl)
                    return CanActivateCouncil(card, councilTmpl, tm, pm, cm, activatorId);
                return false;
            }
            // 【P3·K13】门禁同样覆盖**运行期授予的**激活能力（否则"授予的能力可发动性"与候选枚举会不一致）
            // 【2026-11-01 收敛】逐条门禁（暗藏/文本空白/优先权/原子锁/能力封锁/生效区/阶段/次数/动态值/
            // 来源前提/费用/窗口/横置/牺牲代价/标志代价/目标地区/结算条件/卡目标/牌作代价/封印手牌候选）
            // 已整体搬进 `CanActivateEffect`——与秘社卡、候选枚举、联机投影**共用一份**。
            // 这里只回答"这张卡有没有一条能发动的能力"。
            foreach (var e in GetAllActivateAbilities(card))
            {
                if (e == null) continue;
                if (e.Timing is not (EffectTiming.CharacterActivated or EffectTiming.AttachmentActivated)) continue;
                if (CanActivateEffect(card, e, tm, pm, cm, activatorId)) return true;
            }
            return false;
        }

        /// <summary>【P3·K15】某激活能力"目标地区"的**合法候选**（未声明 NeedsAreaTarget → 空表）。
        /// 未指定卡目标时（＝候选枚举阶段）只按"地区存在"给候选；选定卡目标后再按
        /// AreaTargetExcludesCardArea（JC117"不能原地移动"）过滤。</summary>
        public static List<string> GetAreaTargetCandidates(CardInstance source, EffectData ability,
            CardInstance cardTarget = null)
            => Script.Manager.EffectEngine.Instance?.GetLegalAreaTargets(source, ability, cardTarget)
               ?? new List<string>();

        /// <summary>【P3·K22】某激活能力"牺牲一个角色"代价的**合法候选**（无此代价 → 空表）。
        /// 单一实现委托 `EffectEngine.GetSacrificeCandidates`（与权威侧复检同源，不会分叉）。</summary>
        /// <summary>【P3·K5】标志代价的候选（供 View 弹选择窗）：单一实现委托
        /// `EffectEngine.GetCounterCostCandidates`（与权威侧复检同源，不会分叉）。</summary>
        public static List<CardInstance> GetCounterCostCandidates(CardInstance source, EffectData ability)
        {
            if (ability?.CounterCost == null || source == null) return new List<CardInstance>();
            return Script.Manager.EffectEngine.Instance?.GetCounterCostCandidates(source, ability.CounterCost)
                   ?? new List<CardInstance>();
        }

        public static List<CardInstance> GetSacrificeCandidates(CardInstance source, EffectData ability)
        {
            if (ability?.SacrificeCost == null || source == null) return new List<CardInstance>();
            return Script.Manager.EffectEngine.Instance?.GetSacrificeCandidates(source, ability.SacrificeCost)
                ?? new List<CardInstance>();
        }

        /// <summary>
        /// 【P3·K21·JC041】**发动来源前提**（候选侧与权威侧**共用同一实现**，避免两处口径分叉）：
        ///  · `RequireSourceCovert`：来源卡必须处于**暗藏者**状态（用户口径 A29 追问答复："这个效果只有作为暗藏者时可以激活"）；
        ///  · `RequireSourceAreaSubCategory`：来源卡**所在地区**须具有该**地区子类别**（本卡＝`水域`）。
        /// 无法判定（AreaManager 未注入/来源不在地区）→ 不满足（fail-closed：宁可不可发动，也不放行越权发动）。
        /// </summary>
        public static bool MeetsSourcePrereqs(CardInstance source, EffectData ability,
            AreaManager areaManager, out string reason)
        {
            reason = null;
            if (source == null || ability == null) { reason = "来源或效果为空"; return false; }
            if (ability.RequireSourceCovert && !source.IsCovert)
            {
                reason = "该能力只能作为**暗藏者**时发动";
                return false;
            }
            if (!string.IsNullOrWhiteSpace(ability.RequireSourceAreaSubCategory))
            {
                string area = source.ZoneDetailId;
                if (string.IsNullOrEmpty(area)) { reason = "来源卡不在任何地区上"; return false; }
                if (areaManager == null) { reason = "AreaManager 未注入，无法判定地区子类别"; return false; }
                if (!areaManager.AreaHasSubCategory(area, ability.RequireSourceAreaSubCategory))
                {
                    reason = $"该能力只能在『{ability.RequireSourceAreaSubCategory}』地区发动（当前地区 {area}）";
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 【WM 批B·2026-11-09】该能力是否按「**双方都能发动**」处理。
        ///
        /// 两个来源任一成立即算：
        ///  ① `ActivatableByBothSides`（无条件，XQ022）；
        ///  ② `BothSidesPrereq` 非空（**有前提**的双方发动，WM057/WM063）。
        ///
        /// 为什么 ② 也算：声明"敌方玩家也可以发动"就是双向发动的声明，前提只是附加限制。
        /// 若只认 ①，写完前提忘了翻布尔会变成「对手连按钮都没有」＋「前提被静默忽略」——
        /// 两个故障都不报错，只能靠翻代码发现。**必须**走本方法，不要在别处再写 `e.ActivatableByBothSides`。
        /// </summary>
        public static bool IsBothSidesActivatable(EffectData e)
            => e != null && (e.ActivatableByBothSides || !string.IsNullOrWhiteSpace(e.BothSidesPrereq));

        /// <summary>
        /// 【WM 批B·2026-11-09】**条件式双向发动**的前提（候选侧与权威侧**共用同一实现**）。
        ///
        /// 语义（逐字照卡文，别推广）：`BothSidesPrereq` 空 ⇒ 不检查（旧行为）。
        /// **控制者自己**发动永远不看这条（WM057/WM063 的卡文限制的是"**敌方玩家**也可以发动"）；
        /// 只有 `activatorId != card.ControllerId`（对手借用这张卡发动）时才判。
        ///
        /// 写法：`秘社标志:隐秘:1` ⇒ 发动者的秘社上有 ≥1 个【隐秘】
        /// （"敌方秘社"是控制者视角，对发动者就是"本方秘社" ⇒ 计数对象＝发动者）。
        /// 未知类别/数量非法 ⇒ **不可发动**（fail-closed，拼错不许退化成"恒成立"）。
        /// </summary>
        public static bool MeetsBothSidesPrereq(EffectData ability, CardInstance card, int activatorId,
            CardManager cm, out string reason)
        {
            reason = null;
            if (ability == null || card == null) { reason = "来源或效果为空"; return false; }
            if (string.IsNullOrWhiteSpace(ability.BothSidesPrereq)) return true;   // 未声明 ⇒ 旧行为
            if (activatorId == card.ControllerId) return true;                      // 控制者不受限

            var segs = ability.BothSidesPrereq.Split(':');
            string kind = segs.Length > 0 ? segs[0].Trim() : "";
            if (kind == "秘社标志")
            {
                string mark = segs.Length > 1 ? segs[1].Trim() : CouncilMarks.Secret;
                int need = 1;
                if (segs.Length > 2 && !Script.IO.WebSafeText.TryParseInt(segs[2].Trim(), out need))
                {
                    reason = $"『条件式双向发动』数量段不是数字：{ability.BothSidesPrereq}";
                    return false;
                }
                var zm = cm?.ZoneManagerRef;
                if (zm == null) { reason = "ZoneManager 未注入，无法判定秘社标志"; return false; }
                int have = CouncilMarks.CountFor(zm, activatorId, mark);
                if (have < need)
                {
                    reason = $"只有发动者的秘社上有 ≥{need} 个【{mark}】时，敌方玩家才能发动（当前 {have} 个）";
                    return false;
                }
                return true;
            }

            reason = $"『条件式双向发动』未登记的前提类别「{kind}」（目前支持 秘社标志）";
            return false;
        }

        /// <summary>本次对局的 AreaManager（候选侧统一从 `EffectEngine.Instance` 取，与权威侧同源）。</summary>
        private static AreaManager AreaManagerRef
            => Script.Manager.EffectEngine.Instance?.TurnManagerRef?.AreaManagerRef;
        /// <summary>【P3·K13】某卡当前可发动的激活能力＝**卡面固有**（`EffectDataList`）∪ **运行期授予**
        /// （JC019 镇魔枪授予宿主的能力）。View 的"多激活效果选择窗口"与候选枚举共用本方法
        /// ——用户 2026-09 口径：宿主原本就有激活效果时，**在既有选择窗口里额外增列 1 项**。</summary>
        public static List<EffectData> GetAllActivateAbilities(CardInstance card)
        {
            var result = new List<EffectData>();
            if (card == null) return result;
            if (card.PlayerTemplate is PlayerCardData tmpl && tmpl.EffectDataList != null)
                foreach (var e in tmpl.EffectDataList)
                    if (e != null && e.Timing is EffectTiming.CharacterActivated or EffectTiming.AttachmentActivated)
                        result.Add(e);
            var granted = Script.Manager.EffectEngine.Instance?.GetGrantedAbilities(card);
            if (granted != null) result.AddRange(granted);
            return result;
        }

        /// <summary>
        /// 【2026-10·K27 收口】该卡是否声明了"**手牌行动**"（`Scope = ZoneScope.HandZone` 的激活类效果）。
        /// 供 View 判定"手牌中的这张卡该走激活（双击 / 拖到合法目标上）而不是普通打出拖拽"。
        /// **单一实现**：原先 `CardUI.HasHandScopedActivation`、`Arena.TryHandleHandActivationDoubleClick`
        /// 各自内联一份判据（容易漂移），统一到此。
        /// </summary>
        public static bool HasHandScopedActivation(CardInstance card)
            => HasZoneScopedActivation(card, ZoneScope.HandZone);

        /// <summary>
        /// 【LC 批B4·2026-11-07】该卡是否声明了"**墓地行动**"（`Scope = ZoneScope.Graveyard` 的激活类效果）。
        /// 与「手牌行动」同构：来源卡在**墓地**时仍可发动该能力（LC026 莫洛托夫鸡尾酒③
        /// 「墓地行动1，横置一个名为无知路人的本方角色：将本卡从墓地移回手中」）。
        /// ⚠ 与 `PlayableFromGraveyard` 不是一回事：那是"从墓地**打出**"（走 `PlayCard`），
        ///   这里是"在墓地里**发动激活能力**"（走 `ActivateAbility`）。
        /// 权威侧无需另加门禁：`EffectEngine.ActivateAbility` 的第 0.8 步 `IsEffectActiveInZone`
        /// 已经认 `Graveyard`，本判据只负责候选枚举与 View 双击入口。
        /// </summary>
        public static bool HasGraveyardScopedActivation(CardInstance card)
            => HasZoneScopedActivation(card, ZoneScope.Graveyard);

        public static bool HasAssetScopedActivation(CardInstance card)
            => card?.CurrentZone == CardZone.AssetZone && HasZoneScopedActivation(card, ZoneScope.AssetZone);

        /// <summary>"在**指定非场上区域**发动的激活能力"的共同判据（手牌行动 / 墓地行动共用一份）。</summary>
        private static bool HasZoneScopedActivation(CardInstance card, ZoneScope scope)
        {
            if (card == null) return false;
            var list = (card.PlayerTemplate as PlayerCardData)?.EffectDataList;
            if (list == null) return false;
            foreach (var e in list)
            {
                if (e == null || e.Scope != scope) continue;
                if (e.Timing is EffectTiming.CharacterActivated or EffectTiming.AttachmentActivated
                    or EffectTiming.CouncilActivated or EffectTiming.ManeuverTrigger) return true;
            }
            return false;
        }

        /// <summary>
        /// 【2026-10-30·双击横置取费】该卡**"横置后只产出临时费用"**时的产出点数（0 = 不是这类卡）。
        ///
        /// 用户口径：JC115 备用资金的"快速行动，横置：你获得1"要与"资产区双击横置取费"**完全同一套逻辑**
        /// （横置即产费、不入堆叠、不可被响应）。故用**数据判定**而非写死卡号，判据四条同时成立：
        ///  ① 时机是激活类（角色/附属激活）；
        ///  ② 代价含"横置本角色"（本作惯例写法＝横置本卡自身，与 `EffectEngine` 解析口径一致）；
        ///  ③ **`Actions` 全是 `GrantTemporaryMana`**（横置后只产出费用，没有别的结算）；
        ///  ④ 激活本身不花钱（`Cost == 0`）、也不受次数上限约束（快通道不经过 `EffectEngine` 的次数登记，
        ///     若某卡声明了每回合/每局次数，必须走正常激活路径，否则会绕过上限）。
        /// 其余带横置代价的附属（JC020/039/053/082/117/012/025/019 等）横置产出的是别的效果 ⇒ 返回 0，
        /// 双击仍走"发动能力"链路。
        /// </summary>
        public static int GetTapTemporaryManaAmount(CardInstance card)
        {
            if (card == null || card.PlayerTemplate == null) return 0;
            int gain = 0;
            foreach (var e in GetAllActivateAbilities(card))
            {
                if (e == null) continue;
                if (e.Timing is not (EffectTiming.CharacterActivated or EffectTiming.AttachmentActivated)) continue;
                if (string.IsNullOrEmpty(e.ActivateCondition) || !e.ActivateCondition.Contains("横置本角色")) continue;
                if (e.Cost != 0) continue;
                if (e.MaxUsesPerTurn > 0 || e.MaxUsesPerGame > 0) continue;
                if (e.Actions == null || e.Actions.Count == 0) continue;

                int sum = 0;
                bool onlyMana = true;
                foreach (var a in e.Actions)
                {
                    if (a == null || a.Verb != ActionVerb.GrantTemporaryMana) { onlyMana = false; break; }
                    int n = 1;   // 缺省数量按 1 处理（与 `EffectEngine` 的 GrantTemporaryMana 解析同口径）
                    if (a.Args != null && a.Args.Count > 0)
                        Script.IO.WebSafeText.TryParseInt(a.Args[0], out n);
                    if (n > 0) sum += n;
                }
                if (onlyMana && sum > 0) gain = sum;
            }
            return gain;
        }

        /// <summary>【2026-10·K27 收口】手牌中的"手牌行动"卡的可激活能力（模板 ∪ 运行期授予的第一条）。</summary>
        public static EffectData GetHandScopedActivateAbility(CardInstance card)
        {
            if (card == null || card.CurrentZone != CardZone.Hand) return null;
            if (!HasHandScopedActivation(card)) return null;
            foreach (var e in GetAllActivateAbilities(card))
            {
                if (e == null || e.Scope != ZoneScope.HandZone) continue;
                if (e.Timing is EffectTiming.CharacterActivated or EffectTiming.AttachmentActivated
                    or EffectTiming.CouncilActivated or EffectTiming.ManeuverTrigger) return e;
            }
            return null;
        }

        /// <summary>
        /// 【K27】"手牌行动"卡**能否以 `target` 为落点发动**（拖拽落点判定，View 只问结论）：
        /// 落点必须是该能力 `Target` 声明允许的合法激活目标（与双击取目标候选同源 `IsLegalActivateTarget`），
        /// 且当前门禁（优先权/阶段/费用/次数/来源生效区）成立。返回 false ⇒ 该落点不是"发动"，交回普通打出流程。
        /// </summary>
        public static bool CanHandActivateOn(CardInstance card, CardInstance target,
            TurnManager tm, PlayerManager pm, CardManager cm)
        {
            var e = GetHandScopedActivateAbility(card);
            if (e == null || target == null) return false;
            if (!CanActivate(card, tm, pm, cm)) return false;
            return IsLegalActivateTarget(card, e, target, cm, pm);
        }

        /// <summary>
        /// 【2026-09 修复·JC019/JC024】**"双击请求激活"的来源判定**（View 与测试共用的单一实现）：
        ///  · 附属（`IsAttached`）：JC012 类；
        ///  · **争夺区正面角色**（非暗藏）：其能力可能来自①运行期授予（JC019 给宿主）②无目标自指激活
        ///    （JC024"快速行动2：将自身潜伏"）——这两类都无法用"拖到目标上"表达，只能靠双击进入；
        ///  · 手牌中的"手牌行动"卡（声明 `Scope=HandZone` 的激活能力，如 JC110）。
        /// 注：本判定只说"这一类来源允许双击进入激活流程"，**是否真的可发动**仍由 `CanActivate` 把关。
        /// </summary>
        public static bool IsDoubleClickActivationSource(CardInstance card)
        {
            if (card == null) return false;
            if (card.IsAttached) return true;
            if (card.CurrentZone == CardZone.AreaZone) return !card.IsCovert;
            if (card.CurrentZone == CardZone.Hand) return HasHandScopedActivation(card);
            // 【LC 批B4】墓地行动（LC026③）：墓地里声明了墓地生效区的卡可双击进入激活流程。
            if (card.CurrentZone.IsGraveyardLike()) return HasGraveyardScopedActivation(card);
            return false;
        }

        /// <summary>
        /// 【2026-09】"**首条**激活能力"的统一取法：`GetAllActivateAbilities`（模板 ∪ **运行期授予**）的第一条。
        /// 单机 `Arena.RefreshActivateHighlights`/`CardDragController.GetActivatingAbility`、
        /// 联机 `ArenaOl.GetFirstOnlineActivateAbility` 都必须用本方法——此前各自只读模板 `EffectDataList`，
        /// 于是 JC019 授予宿主的激活能力在**拖拽路径**上取不到（箭头里 ability=null ⇒ 松手"无合法目标"取消）。
        /// </summary>
        public static EffectData GetFirstActivateAbility(CardInstance card)
        {
            var all = GetAllActivateAbilities(card);
            return all.Count > 0 ? all[0] : null;
        }

        /// <summary>
        /// 【2026-09·用户实测】"**能否用拖拽表达**这次激活"：恰好 **1 条**能力 ＋ 需要选**场上卡**目标。
        ///  · 多条能力（JC024 自带 ＋ JC019 授予 = 2 条）⇒ 必须走**双击效果菜单**；
        ///  · 无目标/自指能力（JC024"快速行动2：将自身潜伏"）⇒ 必须**直接发动**（双击）；
        ///  · 玩家目标（JC111）/地区目标（JC117）⇒ 拖到卡上无法表达；
        /// 以上一律不进入拖拽（否则 UI 会吞掉左键 ⇒ 双击被拖拽覆盖，效果根本用不了）。
        /// `ability` 输出＝可用于拖拽的那条能力（不可拖拽时为 null）。
        /// </summary>
        public static bool CanDragActivate(CardInstance card, out EffectData ability)
        {
            return TryFindDragAbility(GetAllActivateAbilities(card), out ability);
        }

        internal static bool TryFindDragAbility(List<EffectData> abilities, out EffectData ability)
        {
            ability = null;
            // 【2026-11-04·用户口径"同时兼容拖拽取目标和双击激活效果"】
            // 旧口径要求"整张卡恰好 1 条能力"，理由是拖拽会吞掉左键、多能力卡只能靠双击列表。
            // 现在双击已由 `ArenaOl._Input` 的 `!DoubleClick` 门禁放行（第二击不再起拖），
            // 那条理由不再成立；于是判据改为：**恰好有 1 条"可用拖拽表达"的能力** ⇒ 拖拽就是"用这条取目标"，
            // 其余（不需要目标 / 自指 / 玩家·地区目标）仍走双击列表。
            // 用户实例：JC019 结附 JC024 后，宿主同时拥有『潜伏自身』与『对本地区非人类造成1点伤害』，
            // 旧判据把拖拽整个禁掉 ⇒ 用户读作"结附后 JC024 的效果用不了"。
            int draggable = 0;
            foreach (var e in abilities)
            {
                if (!IsDraggableAbility(e)) continue;
                draggable++;
                if (ability == null) ability = e;
            }
            if (draggable == 1) return true;
            // 0 条 ⇒ 交给双击；≥2 条 ⇒ 拖拽无法表达"用哪一条"，同样交给双击列表（不猜）。
            ability = null;
            return false;
        }

        /// <summary>
        /// 【2026-11·JC024 修复】**单条能力**"能否用拖拽表达"（不看"这张卡有几条能力"）。
        ///
        /// 判据与 <see cref="CanDragActivate"/> 完全一致，抽出单条版本的目的：**纯客户端**在解析
        /// "服务端投影说这条能力可拖拽"时必须能拿**本地模板**复检一次（见 `ResolveProjectedDragAbility`）。
        ///
        /// 用户实测：JC024「快速行动2：将自身潜伏」是**自我指代、不需要目标**的能力，
        /// 但联机下左键一按就被"激活拖拽"接管（`ArenaOl.TryBeginOnlineActivateDragAt` 吞掉事件），
        /// 松手又因"无落点"取消 ⇒ **双击永远到不了卡 UI**，表现就是"这张卡的效果完全没法发动"。
        /// </summary>
        public static bool IsDraggableAbility(EffectData e)
        {
            if (e == null) return false;
            // 【2026-10 用户口径·JC108】声明"双击激活"的能力**不进拖拽**（否则左键被全局拖拽吞掉，
            // `CardUI` 收不到双击信号，双击激活链路根本不可达；见 `EffectData.ActivateByDoubleClick`）。
            if (e?.ActivateByDoubleClick == true) return false;
            var spec = e.Target;
            if (spec == null || !spec.NeedsSelection) return false;      // 无目标 ⇒ 双击直接发动
            if (spec.Kind == TargetKind.None) return false;
            if (PlayerTargetPool.IsPlayerSpec(spec)) return false;       // 玩家目标不走卡拖拽
            if (spec.Kind == TargetKind.Area) return false;              // 地区目标走选地区窗
            return true;
        }

        /// <summary>
        /// 【2026-11·JC024 修复】联机"本次拖拽该用哪条能力"的**唯一解析**（View 与测试共用）。
        ///
        /// ① 本地 `CanDragActivate` 优先（模板 ∪ 运行期授予，恰好 1 条 ＋ 需选卡目标）；
        /// ② 本地不成立 → 退回**服务端投影** `Draggable`（纯客户端看不到运行期授予表，JC019 宿主靠这条）；
        /// ③ **投影命中后仍要用本地模板复检**：若本地已知该 `EffectId` 的能力"本来就不该拖拽"
        ///    （不需要目标 / 双击激活 / 玩家或地区目标），一律返回 null。
        ///
        /// 为什么必须有 ③：服务端与客户端**构建版本可能不一致**（测试服未同步、灰度、旧存档进程），
        /// 旧服务端会给"不需要目标"的能力下发 `Draggable=true`（甚至下发一条空目标表），
        /// 客户端若照单全收就会把左键吞进"拖拽→无落点→取消"的死循环 —— 这正是用户报的
        /// "JC024 完全无法激活效果"（日志：`激活拖拽起手 … 合法目标=0` 连刷几十次、无一次双击）。
        /// 交互分工是**端侧事实**（哪条能力该双击、哪条该拖拽），不该由服务端的构建版本来决定。
        /// </summary>
        public static EffectData ResolveProjectedDragAbility(CardInstance card, Script.Net.GameViewSnap view)
        {
            if (card == null) return null;
            if (CanDragActivate(card, out var localAbility)) return localAbility;
            if (view?.ActivationAbilities == null) return null;

            // ③ 本地模板复检：投影说"这条可拖拽"，但本地模板里同名能力**本来就不该拖拽** ⇒ 拒绝。
            var localById = new Dictionary<string, EffectData>();
            foreach (var local in GetAllActivateAbilities(card))
                if (local != null && !string.IsNullOrEmpty(local.EffectId)) localById[local.EffectId] = local;
            foreach (var a in view.ActivationAbilities)
            {
                if (a == null || a.SourceUid != card.UID || !a.Draggable) continue;
                if (!localById.TryGetValue(a.EffectId ?? "", out var known)) continue;   // 纯授予项：以投影为准
                if (!IsDraggableAbility(known)) return null;
            }

            string effectId = null;
            foreach (var a in view.ActivationAbilities)
            {
                if (a == null || a.SourceUid != card.UID || !a.Draggable) continue;
                if (effectId != null) return null;   // 多条可拖拽能力（异常/未投影齐）→ 交给双击菜单
                effectId = a.EffectId;
            }
            if (string.IsNullOrEmpty(effectId)) return null;
            bool hasTargets = view.AbilityTargets != null
                && view.AbilityTargets.Exists(t => t != null && t.SourceUid == card.UID && t.EffectId == effectId);
            if (!hasTargets) return null;   // 无服务端目标投影 → 不起手（不猜目标限制）

            // 代理能力数据：**只用 EffectId + "需选卡目标"**（真实限制与候选全部来自服务端投影，
            // 见 `ArenaOl.ComputeLegalCardTargetUids` 的投影优先分支；上行意图只带 EffectId）。
            return new EffectData
            {
                EffectId = effectId,
                Timing = EffectTiming.CharacterActivated,
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
            };
        }

        /// <summary>秘社激活门禁：遍历 ActivationOptions 各选项的 EffectDataList，任一可发动即返回 true。</summary>
        private static bool CanActivateCouncil(CardInstance card, CouncilCardData councilTmpl, TurnManager tm,
            PlayerManager pm, CardManager cm, int activatorId = 0)
        {
            // 【2026-11-01 收敛】逐条门禁在 `CanActivateEffect`（与玩家卡／候选枚举／联机投影共用一份）。
            // 旧实现在这里另抄了一份，与投影侧（只判 `Condition.Predicate`）和客户端置灰判定
            // （只判次数/横置/目标候选）三家不同步 —— 用户实测的"按钮灰"与"能点却被拒"都由此而来。
            if (card == null || councilTmpl?.ActivationOptions == null) return false;
            foreach (var opt in councilTmpl.ActivationOptions)
            {
                if (opt?.EffectDataList == null) continue;
                foreach (var e in opt.EffectDataList)
                {
                    if (e == null || e.Timing != EffectTiming.CouncilActivated) continue;
                    if (CanActivateEffect(card, e, tm, pm, cm, activatorId)) return true;
                }
            }
            return false;
        }

        /// <summary>判定激活能力 source 以 target 为目标是否合法（拖拽落点校验复用）。</summary>
        /// <remarks>
        /// 【S03·2026-11-14】本方法从"按卡面打出规则分三条分支各判一套"改为**统一评估的薄适配**：
        /// 判据只有一个——激活能力**自己的** `Target` 声明，经 `TargetValidity.Evaluate`（Activation 阶段）
        /// 做「大类 ∨ KindAlt ∨ 暗藏者放宽 ＋ 本地区 ＋ 精筛 Restrictions ＋ pile 结构化 Filter」。
        ///
        /// 修掉的缺陷（J01）：
        ///  · 旧分支"若卡面 `TargetRules` 里没有与激活大类一致的那条 ⇒ 大类过了就返回 true"
        ///    （`return !hasMatchingRule`）⇒ **激活能力自带的限制被整段跳过**：
        ///    JC039 激活②「令目标本方【王座会】角色潜伏」会把敌方角色、别家组织角色都当合法目标；
        ///    JC117 同款；XQ039 则连 pile `Filter`（"你的墓地角色牌"）一起绕过。
        ///  · 旧分支把卡面**打出**规则当作激活约束（"同源"），导致"带打出规则/不带打出规则"的等价能力
        ///    得到不同结论，且打出规则变更会静默改变激活语义。打出规则现在只管打出（`IsLegalPlayTarget`）。
        ///
        /// 本方法的所有消费者（`LegalityProjection`／`GodotIntentRouter`／`ArenaOl` 候选高亮／
        /// `EffectEngine.ActivateAbility` 代价前门禁／`HasLegalTarget`）因此自动同解，无需各自打补丁。
        /// </remarks>
        public static bool IsLegalActivateTarget(CardInstance source, EffectData ability, CardInstance target, CardManager cm,
            PlayerManager pm = null)
            => IsLegalActivateTarget(source, ability?.Target, target, cm, pm);

        internal static bool IsLegalActivateTarget(CardInstance source, TargetSpec spec, CardInstance target, CardManager cm,
            PlayerManager pm = null)
        {
            if (source == null || spec == null || target == null) return false;
            // 【2026-09 修复·A62（与 JC004 同类）】声明"目标含自身"（`Target.CanTargetSelf`）的激活能力，
            // **来源卡本身也可以是合法目标**；此前无条件 `source == target → false` ⇒ 当本地区唯一合法对象
            // 就是自己时（如 JC003 帷幕护卫、JC019 授予宿主的能力），该能力恒判"无合法目标" → 高亮/候选/
            // 双击都被拦（表现为"能力永远不可发动"）。候选枚举侧（`TurnManager.GetTargetUidsForSpec`）
            // 一直是按 `CanTargetSelf` 放行的，此处必须与之一致。
            if (source == target && !spec.CanTargetSelf) return false;
            if (!spec.NeedsSelection) return false;

            // 秘社卡没有 `PlayerTemplate`（无打出规则），玩家卡也不必再看打出规则 ⇒ 同一条评估即可。
            // `TargetEvaluationContext.Activation` 用来源**当前**控制者与地区作敌我/本地区基准
            //（结算阶段才换成入栈快照，见 `TargetValidity.Check`）。
            var ctx = TargetEvaluationContext.Activation(source, pm ?? cm?.PlayerManagerRef);
            return TargetValidity.Evaluate(spec, target, ctx).valid;
        }

        public static bool HasLegalTarget(CardInstance source, EffectData ability, CardManager cm,
            PlayerManager pm = null, AreaManager areaManager = null)
        {
            if (cm == null) return false;
            // 本地区限定：仅枚举来源卡所在地区的卡（基准=source.ZoneDetailId，含暗藏者与角色）；
            // 否则 GetAreaCards 会遍历所有地区，本地区效果会把其他地区的目标也算合法。
            // pm（多对局隔离）：由调用方传入本局 PlayerManager；null 时链路退回进程级静态兜底。
            pm ??= cm.PlayerManagerRef;
            if (ability.Target?.SpecAlt?.Kind == TargetKind.Area
                && areaManager?.GetOrderedAreaUids().Count > 0)
                return true;
            // 【K24】玩家目标：候选＝"任意/本方/对手"限制下合法的玩家（不扫场上的卡）。
            if (PlayerTargetPool.IsPlayerSpec(ability.Target))
            {
                if (ability.Target.Kind != TargetKind.Player && ability.Target.KindAlt != TargetKind.Player) return false;
                return PlayerTargetPool.Collect(ability.Target, source.ControllerId, pm).Count > 0;
            }
            // 【K14】非争夺区目标（墓地/手牌/资产/附属/秘社/封印）：候选来自对应区域而非争夺区（`TargetZonePool` 单一实现）。
            // 【2026-11-01·批次五】**必须用 `CollectUnified`**：混合声明（"目标角色**或附属**"）里"角色"
            // 那一半在争夺区，`Collect` 不枚举它 ⇒ 场上只有角色时会漏成 0 候选、能力恒判"无合法目标"
            // （用户实测 MSJC013 计时者①："在秘社上没有附属的时候按钮置灰了"）。
            if (TargetZonePool.IsZonePileSpec(ability.Target))
            {
                var pile = TargetZonePool.CollectUnified(ability.Target, source.ControllerId, cm,
                    cm.ZoneManagerRef, pm, source.ZoneDetailId, source);
                return pile.Count > 0;
            }
            // 【2026-09·JC027】形态角色经 `ZoneManager.MoveFormZone` 迁入争夺区，本身就在 `_area` 里
            // ⇒ 这里用常规的争夺区成员集合即可（不需要候选侧补丁）。
            var all = ability.Target != null && ability.Target.IsLocalZone
                ? cm.GetAreaInstancesBySlot(source.ZoneDetailId)
                : cm.GetAreaCards();
            if (all == null) return false;
            foreach (var c in all)
            {
                // 【2026-09·A62】"目标含自身"的声明不再跳过来源卡（与候选枚举同口径）
                if (c == source && ability.Target?.CanTargetSelf != true) continue;
                if (IsLegalActivateTarget(source, ability, c, cm, pm)) return true;
            }
            return false;
        }

        /// <summary>
        /// 【P3】激活类效果的**结算条件**（`EffectCondition.Predicate`）是否允许发动。
        /// 语义与 `EffectEngine.ActivateAbility` 的"付费前门禁"完全一致（同一谓词、同一判定入口）：
        /// 条件为空/`Always` → 放行；否则按谓词求值（如 JC053 的 `EnemyPowerMarkRemovedThisTurn`）。
        /// UI 的高亮/候选据此置灰，避免"点了却因条件不满足被拒"。
        /// </summary>
        /// <summary>激活类效果声明的**结算条件**（`EffectCondition.Predicate`，非 `Always`）是否满足；
        /// 不满足 ⇒ 该能力不是合法发动项。**同时供候选侧门禁与 UI 置灰判定使用**（单一实现，避免两套口径）。
        /// 【2026-09 修复·JC053】UI 的"多能力选择窗"此前只判"需横置已横置 / 需目标无候选"，
        /// 漏了本前置条件 ⇒ 用户实测"快速行动①抽牌效果**不满足前置**时没有置灰"。</summary>
        public static bool ConditionAllowsActivation(EffectData e, CardInstance card)
        {
            if (e?.Condition == null || string.IsNullOrEmpty(e.Condition.Predicate)) return true;
            if (e.Condition.Predicate == "Always") return true;
            // 【2026-09 修复·**回归**】纯客户端**没有 `EffectEngine.Instance`**（联机客户端的规则判定一律来自
            // 服务端投影，见 A78）⇒ 这里必须判空。原先直接 `.Instance.EvaluateCondition(...)`：本方法被
            // UI 置灰判定调用（`ArenaOl.IsActivationEffectDisabled`）⇒ 客户端双击时抛 NullReferenceException，
            // **整个双击处理器中断**，表现为"卡有高亮、双击毫无反应、控制台只有 .err 里一条 NRE"
            // （用户实测 JC053；日志已定位到本行）。
            // 客户端不能本地求值 ⇒ 返回 true（**不本地置灰**），由"服务端投影清单里有没有这条能力"决定置灰。
            var ee = EffectEngine.Instance;
            if (ee == null) return true;
            // 【XQ 批J·2026-11-03】**补传 `Condition.Param`**：原先只传到 `triggeringAreaId` 为止，
            // `param` 恒为 null ⇒ 带参谓词（如 `CardMarkerAtLeast`）在"能否发动"侧读到的永远是缺省值，
            // 与结算路径（`ResolveEffect` 传 `data.Condition.Param`）口径不一致。
            return ee.EvaluateCondition(e.Condition.Predicate, card, null, null, -1, null, e.Condition.Param);
        }
    }
}
