using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM033 钟楼怪客（角色 / 熵·法师）。
    ///
    /// 卡文：
    ///   时间标志1
    ///   【隐秘】传闻
    ///   行动，自钟楼怪客上移除一个时间标志：将一张法术或灾难牌从本方墓地移回你的手中。该能力每回合只能发动一次。
    ///
    /// 落地十问要点：
    ///  · 「时间标志1」＝ `KeywordEffects.Marker("时间标志", 1)`（进场带 1 个时间标志）。
    ///  · 「**【隐秘】**传闻」＝ 传闻关键词 ＋ `PrereqSpec = CouncilMark(隐秘)`：本方秘社没有【隐秘】标志时
    ///    **传闻不成立**（`FamousKeywordRule.HasInherentFamous` 会读本前提，不走 `HasActiveKeyword` 的模板兜底）。
    ///  · 「移除一个时间标志」是**代价**，不是动作 ⇒ `CounterCost`。代价付不出 ⇒ 整个能力不可发动
    ///    （`RemoveCounter` 的"费用型 fail-closed"口径），而不是"能移多少移多少"。
    ///  · 「本方墓地」⇒ 目标 `Friendly`；「法术或灾难」⇒ 两个子类别是 **OR**（筛选串里 `,` ＝或）。
    ///  · 「每回合只能发动一次」＝ `MaxUsesPerTurn = 1`（是**发动次数**，不是"每回合首次"）。
    /// </summary>
    public static class WM033_zhonglouguaike_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM033_zhonglouguaike", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 时间标志1（关键词，进场即带标志）
            var timeMarker = KeywordEffects.Marker("时间标志", 1);
            timeMarker.EffectId = "WM033_1_TimeMarker";
            timeMarker.RequireSourceVersionUnchanged = true;
            data.EffectDataList.Add(timeMarker);

            // ② 【隐秘】传闻 —— 声明**持续授予**该关键词（不是把 `Famous()` 塞进效果表：
            //    触发模板由 `KeywordEffects.RuntimeTriggerTemplates()` 按关键词合成，卡侧只负责"我有没有这个词"）。
            //    `HasInherentKeyword`（模板层）与 `FamousKeywordRule.HasInherentFamous`（含前提）读的都是**本条**。
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM033_2_FamousIfSecret",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "本方秘社有【隐秘】标志",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.CouncilMark,
                    Param = CouncilMarks.Secret,
                    Amount = 1,
                },
                ContinuousEffect = "【隐秘】传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "本方秘社有【隐秘】标志时本卡才具有传闻；没有标志时被丢进墓地不触发封印。",
            });

            // ③ 行动，移除一个时间标志：从本方墓地取回一张法术或灾难牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM033_3_RemoveTimeToRecoverSpell",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                MaxUsesPerTurn = 1,
                CounterCost = new CounterCostSpec
                {
                    // 「时间标志」/「时间标记」是同一物件的两种写法 ⇒ 代价侧两种都列
                    Markers = new Array<string> { "时间标志", "时间标记" },
                    Amount = 1,
                    SelfOnly = true,
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    NeedsSelection = true,
                    Filter = "子类别:法术,灾难",                       // `,` ＝ 或
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly }, // "本方墓地"
                },
                Actions = new Array<EffectAction>
                {
                    // 墓地 → 拥有者手牌（"移回你的手中"）
                    new EffectAction { Verb = ActionVerb.Bounce },
                },
                Duration = "瞬时",
                FaqNote = "行动＋移除本卡 1 个时间标志：把本方墓地中一张法术或灾难牌移回手中；每回合只能发动一次。"
                        + "本卡上没有时间标志时能力不可发动（代价付不出）。",
            });
        }
    }
}
