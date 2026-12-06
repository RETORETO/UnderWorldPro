using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM006 阿兰斯托曼v3．0（角色）。
    ///
    /// 卡文：
    ///   领袖
    ///   【隐秘】传闻
    ///   持续：阿兰斯托曼v3．0获得+X防御力，且你在隐秘对抗时获得+X，X等于你所操控的其他互联网、媒体、工程师数量之和。
    ///   触发：当对手在非抓牌步骤抓牌时，若本方秘社上没有【暴露】，你可以抓等量的牌。
    ///
    /// 防御授予与隐秘对抗加分共用同一个按当前在场角色计数的表达式。
    ///  · 「对手在**非抓牌步骤**抓牌」已落地（见 ③）：阶段事实由 `TriggerContext.IsDrawStepDraw` 快照，
    ///    收集期用 `NotInDrawStepOnly` 过滤，阵营/秘社门禁用 `TriggerByEnemy&CouncilMarkEquals|暴露,0`。
    ///
    /// 落地十问要点：
    ///  · 「领袖」＝`KeywordEffects.Leader()`：关键字 + `LeaderRule.EnforceOnEntry` 规则性唯一约束。
    ///  · 「【隐秘】传闻」＝持续授予关键词 `传闻` ＋ `PrereqSpec = CouncilMark(隐秘)`。
    ///    传闻是**卡面固有触发型关键词**，触发模板由 `TriggerRegistry.CollectInherentKeywordTriggers` 合成，
    ///    且该通道对「传闻」**额外读前提**（`FamousKeywordRule.HasInherentFamous`）⇒ 没标志不触发。
    ///    这也是它和「机动/威名/声望」的差别：后三者目前**不做前提门禁**，故带前提的那几个关键词本轮一律不做。
    /// </summary>
    public static class WM006_alansituomanv30_Effects
    {
        private const string OtherControlledCards = "计数:操控:本方:互联网,媒体,工程师:排除自身";
        public static void Register()
            => CardEffectFactory.Register("WM006_alansituomanv30", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 领袖
            var leader = KeywordEffects.Leader();
            leader.EffectId = "WM006_1_Leader";
            leader.CardText = "领袖";
            data.EffectDataList.Add(leader);

            // ② 【隐秘】传闻 —— 声明持续授予关键词（不是把 `Famous()` 塞进效果表）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM006_2_FamousIfSecret",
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
                CardText = "【隐秘】传闻",
                FaqNote = "本方秘社有【隐秘】标志时本卡才具有传闻；没有标志时被丢进墓地不触发封印。",
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM006_3_DefenseAndSecretDuelByRoles",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                CardText = "持续：阿兰斯托曼v3．0获得+X防御力，且你在隐秘对抗时获得+X，X等于你所操控的其他互联网、媒体、工程师数量之和。",
                PrereqSpec = new ContinuousPrereqSpec { ScaleExpr = OtherControlledCards },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                },
                SecretDuelPlayerBonusExpr = OtherControlledCards,
            });

            // ④ 触发：当对手在非抓牌步骤抓牌时，若本方秘社上没有【暴露】，你可以抓等量的牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM006_4_DrawWhenEnemyDrawsOutsideDrawStep",
                CardText = "触发：当对手在非抓牌步骤抓牌时，若本方秘社上没有【暴露】，你可以抓等量的牌。",
                Timing = EffectTiming.OnDraw,
                // 两条门禁**同时**成立：对手抓牌 ∧ 本方秘社没有【暴露】（`&` ＝ AND，`|` 段内参数）
                Condition = new EffectCondition { Predicate = "TriggerByEnemy&CouncilMarkEquals|暴露,0" },
                // 「非抓牌步骤」不写进条件：它由广播那一刻的阶段快照 `NotInDrawStepOnly` 在**收集期**过滤
                NotInDrawStepOnly = true,
                ValueExpr = "事件数量",            // X ＝ 本次抓牌张数（一批一广播）
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "$X" } },
                },
                Forced = false,                    // 卡文"你可以" ⇒ 可选触发
                Duration = "瞬时",
                FaqNote = "① 只有**对手**抓牌才触发（自己抓不触发）；② 抓牌步骤里的抓牌不触发，"
                        + "步骤外的效果抓牌才触发；③ 本方秘社上有【暴露】标志时整条不触发；"
                        + "④ X＝该批抓牌张数（一次抓牌动作只广播一次）。",
            });
        }
    }
}
