using System;
using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【状态触发·2026-11-10】「**条件达成即触发**」的唯一判据收口。
    ///
    /// 卡文形态（JZ / WM 两包共有，做一次同时解锁）：
    ///  · MSJZ02 盛夏王廷「**强制触发：当你操控四个或更多仙灵角色时**，转变」；
    ///  · JZ065 葛丽特和汉塞尔「强制触发：当此卡**封印着三张或更多牌**时，转变」；
    ///  · WM010-4 / WM045-4 / WM046-4 / WM047-4（秘密计划）「达成推进 N 时…」；
    ///  · WM049⑤「秘社有三隐秘 ⇒ 置入计分区」。
    ///
    /// 与"事件型触发"的根本差别：**没有事件**。它们的条件是"此刻的局面"，而局面变化来自
    /// 进场/离场/标志增减/换面/封印…十几种互不相同的动作 ⇒ 不能挂 `GameEvent`，
    /// 只能"在局面收尾时重算一遍条件"（见 `TurnManager.TryEvaluateStateTriggers`）。
    ///
    /// 三条硬约束（做错都是**静默**的，不报错）：
    ///  ① **必须带已触发标记**（`CardInstance.MarkStateTriggerFired`）且**在入堆叠之前**写入 ——
    ///    否则"条件为真 → 入堆 → 结算 → 局面又触发一次重算"会无限循环；
    ///  ② 谓词必须**白名单**（`AllowedPredicates`）—— `EffectEngine.EvaluateCondition` 的 `default`
    ///     分支是**恒真**（历史原因：老卡谓词笔误不许卡死）。直接复用会把"谓词名写错"变成"永远达成"，
    ///     而状态触发是**强制触发**，误触发会直接改动局面。故未登记谓词 ⇒ **不触发**（fail-closed）；
    ///  ③ 判定只此一处。卡脚本/`TriggerRegistry`/`TurnManager` 都不得自己判"条件是否成立"。
    /// </summary>
    public static class StateTriggerRule
    {
        /// <summary>
        /// 允许做"状态条件"的谓词白名单。
        ///
        /// 入选标准：**只依赖当前局面、可幂等重算**（同样的局面一定得到同样的答案）。
        /// 反例（**不得**加入）：`WinnerIsSelfInSameArea`（依赖某次对抗的胜负上下文）、
        /// `成功封印`（依赖一次具体动作）——它们没有"当下是否成立"的概念，重算必然出错。
        ///
        /// 增补流程：先确认 `EffectEngine.EvaluateCondition` 里该谓词**读的都是实时局面**、
        /// 且在**缺少上下文参数**时 fail-closed（返回 false 并打日志），再把它加进来。
        /// </summary>
        public static readonly HashSet<string> AllowedPredicates = new HashSet<string>(StringComparer.Ordinal)
        {
            "AllySubCategoryCountAtLeast",   // 操控 ≥N 个某子类别角色（MSJZ02 仙灵 ≥4）
            "CardMarkerAtLeast",             // 本卡上某标志 ≥N（秘密计划「达成推进 N」）
            "SealedAtLeast",                 // 本卡封印牌 ≥N（JZ065 封印 ≥3）
            "CouncilMarkAtLeast",            // 本方秘社某标志 ≥N（WM049⑤ 隐秘 ≥3）
            "AreaMarkerAtLeast",             // 某地区内卡上标志之和 ≥N
            "BoardMarkerAtLeast",            // 场上所有卡上标志之和 ≥N
            "HandAtLeast",                   // 手牌 ≥N
            "DomainLoyaltyAtLeast",          // 某领域忠诚 ≥N
        };

        /// <summary>该效果是不是"状态触发"。</summary>
        public static bool IsStateTrigger(EffectData data)
            => data != null && data.Timing == EffectTiming.StateCondition;

        /// <summary>
        /// 卡面是否声明了任意一条状态触发（模板级、与实例无关）。
        /// 供调用方在"每张卡都扫一遍"之前做廉价预筛（成品卡 99% 没有，扫 EffectDataList 也不是零成本）。
        /// </summary>
        public static bool HasStateTrigger(PlayerCardData tmpl)
        {
            var list = tmpl?.EffectDataList;
            if (list == null) return false;
            foreach (var e in list)
                if (IsStateTrigger(e)) return true;
            return false;
        }

        /// <summary>该谓词是否允许作为状态条件（fail-closed：未登记 ⇒ false）。</summary>
        public static bool IsAllowedPredicate(string predicate)
            => !string.IsNullOrEmpty(predicate) && AllowedPredicates.Contains(predicate);

        /// <summary>取该状态触发的记账键（`EffectId`；空则用固定串，避免"没填 Id 就永不记账"⇒ 无限循环）。</summary>
        public static string KeyOf(EffectData data)
            => string.IsNullOrEmpty(data?.EffectId) ? "__StateTrigger__" : data.EffectId;

        /// <summary>该卡这条状态触发本局是否已触发过。</summary>
        public static bool HasFired(CardInstance card, EffectData data)
            => card != null && HasFiredKey(card, KeyOf(data));

        /// <summary>按记账键判是否已触发（`TriggerRegistry` 收集时用，避免重复算键）。</summary>
        public static bool HasFiredKey(CardInstance card, string key)
            => card != null && card.HasFiredStateTrigger(key);

        /// <summary>
        /// 登记"已触发"。**调用点必须在真正入堆叠之前**（`TriggerRegistry.EvaluateStateTriggers`），
        /// 否则一旦入堆后立刻又触发一次局面重算（放标志/转变都会触发），就会再收一遍。
        /// </summary>
        public static void MarkFired(CardInstance card, EffectData data)
            => MarkFiredKey(card, KeyOf(data));

        /// <summary>按记账键登记已触发。</summary>
        public static void MarkFiredKey(CardInstance card, string key)
        {
            if (card == null) return;
            card.MarkStateTriggerFired(key);
            if (card.PlayerTemplate != null)
                GD.Print($"[StateTrigger] ✅ {card.PlayerTemplate.CardName} 的状态触发「{key}」已入堆（本局不再重触发）");
        }
    }
}
