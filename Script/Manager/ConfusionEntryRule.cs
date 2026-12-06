using System;
using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【LC 批B4·2026-11-08】**「混乱」进场落点规则**（唯一真相源）。
    ///
    /// 用户 2026-11-07 口径（原话）：「混乱效果补充：**持续效果**，具有混乱的角色进入地区时
    /// **不论有没有选择目标地区，还是现身触发，还是通过别的卡置入地区，都随机进入地区**
    /// （**还是有概率随机进入原本的地区**）」。
    ///
    /// 用户 2026-11-22 复核口径（补齐覆盖范围，并推翻一条旧解读）：
    ///  · 混乱必须覆盖**全部"进入地区"的方式**：从手牌打出、翻面现身、`move` 命令 / 别的卡置入、
    ///    从墓地回场……**原先指定的落点一律不作数**（不是"参考值"，只用于无混乱时的原样返回）；
    ///    ⇒ 随机池恒为**当前全部地区**，原定地区若在池中则仍可能被抽到。
    ///  · **「因混乱进入仅有自身单独存在的地区须消灭自身」是错误解读，已删除**（原 FAQ 段已移除，
    ///    不要以任何理由把这条加回来）。
    ///
    /// 由此得到三条判据：
    ///  ① 改区式进场（手牌 / 墓地 / 封印区 / 资产区 / 堆叠 → 争夺区）在 `ZoneManager.MoveToArea`
    ///     这个唯一出口统一处理 ⇒ 天然覆盖"打出选了地区 / 别的卡置入 / `move` 命令 / 从墓地回场"；
    ///     争夺区→争夺区的**机动不重掷**（那不是"进入"，否则会无限改道）。
    ///  ② **原地翻面式现身**（暗藏者翻正，AreaZone → AreaZone）不经过"改区"，故由
    ///     `CardManager.RevealCard` 调用同一个 <see cref="ResolveLanding"/> 补掷（同一随机源、同一池）。
    ///  ③ 随机池＝**当前所有地区**（含原落点，故有概率不变）；FAQ 只剩一条：不能随机进入**戒严地区**
    ///     ⇒ 由 `isBlocked` 过滤。过滤后为空则原样返回（fail-safe，绝不把卡放到不存在的地区）。
    ///
    /// 暗藏派遣的卡面效果休眠（`IsCovert` 短路）。正面打出及现身时，持续效果可能尚未注册，
    /// 需要实时判定卡面授予的前提。
    /// </summary>
    public static class ConfusionEntryRule
    {
        public const string Keyword = "混乱";

        public static bool HasConfusion(CardInstance card, EffectEngine engine = null)
        {
            if (card == null || card.IsCovert || card.IsKeywordSuppressed(Keyword)) return false;
            if (card.HasKeyword(Keyword)) return true;
            if (card.PlayerTemplate?.EffectDataList == null) return false;

            foreach (var effect in card.PlayerTemplate.EffectDataList)
            {
                if (effect?.Timing != EffectTiming.Continuous || effect.ContinuousGrants == null) continue;
                foreach (var grant in effect.ContinuousGrants)
                {
                    if (grant?.Kind == "Keyword" && grant.Value == Keyword
                        && (!EffectEngine.HasPrereqSpec(effect) || engine?.EvaluatePrereq(card, effect) == true))
                        return true;
                }
            }
            return false;
        }

        /// <summary>是否是一次「进入地区」（而不是场上机动/换控制者）。</summary>
        public static bool IsEntry(CardZone fromZone, CardZone toZone)
            => fromZone != CardZone.AreaZone && toZone == CardZone.AreaZone;

        /// <summary>
        /// 求最终落点。无混乱 / 无地区列表 / 无随机源 ⇒ **原样返回**（老路径逐字不变）。
        /// <para>
        /// `intendedAreaUid` 只是"无混乱时的返回值"，**不参与随机决策**（用户 2026-11-22：原先指定的落点
        /// 不作数）；随机池＝`allAreas` 全量（含原地区），因此"有概率仍是原本的地区"。
        /// 过滤后为空（全是戒严地区）⇒ 也原样返回（fail-safe）。
        /// </para>
        /// </summary>
        public static string ResolveLanding(CardInstance card, string intendedAreaUid,
            IList<string> allAreas, IRandomSource rng, Func<string, bool> isBlocked, EffectEngine engine = null)
        {
            if (!HasConfusion(card, engine) || allAreas == null || allAreas.Count == 0 || rng == null)
                return intendedAreaUid;

            var pool = new List<string>();
            foreach (var a in allAreas)
                if (!string.IsNullOrEmpty(a) && (isBlocked == null || !isBlocked(a))) pool.Add(a);
            if (pool.Count == 0) return intendedAreaUid;
            return pool[rng.Next(pool.Count)];
        }
    }
}
