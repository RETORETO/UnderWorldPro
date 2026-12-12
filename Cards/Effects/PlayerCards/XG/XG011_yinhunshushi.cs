using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    /// <summary>
    /// XG011 阴魂术士 效果（角色，费用 4 ＋ 棕忠诚 1；阴魂/法师/诅咒；王座会）。
    /// 卡文：**【隐秘】灵体　现身触发：若本方秘社上有【隐秘】，袭击1。若本方秘社上有【隐秘】【隐秘】，
    ///        则再袭击1。若本方秘社上有【隐秘】【隐秘】【隐秘】，则再袭击1。**
    ///
    /// 两条：
    ///  ① 【隐秘】灵体 —— 持续授予 `Keyword=灵体` ＋ `PrereqSpec=CouncilMark(隐秘,1)`
    ///     （`KeywordEffects` 无 `Spirit()` 工厂，手写口径与 CQ025/TK005 同源；标志增减由
    ///      `CardManager.AddCounter/RemoveCounter` 的 `ReevaluatePrereqs` 自动生效/失效）。
    ///  ② 现身袭击 —— 用户 2026-11-17 裁定：「**现身最多获得三次独立触发的袭击1**」。
    ///     ⚠ 不是"可叠加的袭击"（不是把点数加成一条**袭击3**，也不是按【隐秘】数量缩放一次），
    ///     而是**三次互相独立的袭击1触发**：各自进触发排序窗、各自选目标、各自结算与防御吸收。
    ///     每多一个【隐秘】多获得一次（1/2/3 个【隐秘】⇒ 最多 3 次），三句条件各看**当时**的标志数。
    ///     实现＝三条独立 `UncoverTrigger` 效果，各带 `Condition=CouncilMarkAtLeast(隐秘,N)`，
    ///     每条都用 `KeywordEffects.Strike(1)`（`IsStrike` 标记、同地区目标、每条来源各自成一个触发）
    ///     ——**不新造**伤害动作，也不合并点数为单条大袭击。
    ///
    /// ⚠ 卡文写的是"**本方秘社上**有【隐秘】"，条件谓词 `CouncilMarkAtLeast` 的归属恒为效果控制者自己
    ///   （与持续前提 `CouncilMark` 同口径），不要改成读对手。
    /// </summary>
    public static class XG011_yinhunshushi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XG011_yinhunshushi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】灵体
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG011_1_SpiritIfSecret",
                CardText = "【隐秘】灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "秘社上有【隐秘】标志时才是灵体；标志消失即失去（自动重算，不需要脚本刷新）。",
            });

            // ② 现身袭击三档（1 / 2 / 3 个【隐秘】各追加一次袭击1）
            data.EffectDataList.Add(StrikeTier(1));
            data.EffectDataList.Add(StrikeTier(2));
            data.EffectDataList.Add(StrikeTier(3));
        }

        /// <summary>第 need 档：本方秘社上有 ≥ need 个【隐秘】时，本次现身**再获得一次独立的**袭击1。</summary>
        private static EffectData StrikeTier(int need)
        {
            var e = KeywordEffects.Strike(1);
            e.EffectId = need == 1 ? "XG011_2_Strike1IfSecret" : $"XG011_{need + 1}_StrikeExtraIfSecret{need}";
            e.CardText = need == 1
                ? "现身触发：若本方秘社上有【隐秘】，袭击1。"
                : $"（本方秘社上有 {need} 个【隐秘】时）再获得一次独立的袭击1。";
            e.Condition = new EffectCondition
            {
                Predicate = "CouncilMarkAtLeast",
                PredicateAtTriggerOnly = true,
                Param = $"{CouncilMarks.Secret},{need}",
            };
            e.FaqNote = "三句是**三次独立的袭击1**（各成一条触发），不是一条袭击3；"
                + "现身时锁定各档资格，每次都要单独选目标、单独结算。";
            return e;
        }
    }
}
