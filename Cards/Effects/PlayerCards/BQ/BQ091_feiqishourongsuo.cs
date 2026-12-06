using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    /// <summary>
    /// BQ091 废弃收容所（附属 / 设施·研究 / 费用 1 / 方碑序列 / 副名：圣甲虫产业）。
    /// 卡文：**结附于目标地区
    ///        准备阶段触发：将你的牌库顶牌置于墓地。
    ///        持续：若你的墓地中有七张或更多牌，废弃收容所获得［黑眼］。**
    ///
    /// 实现要点：
    ///  · 打出目标：`TargetRule.Make(TargetKind.Area)`（结附于目标地区）。
    ///  ① 准备阶段触发：`Timing = OnTurnStarted` ＋ `Scope = ZoneScope.AttachTarget` ＋ `MillTopToGraveyard{"1","自己"}`（同 XG028）。
    ///  ② 持续：`Scope = ZoneScope.AttachTarget` ＋ `PrereqKind.GraveyardAtLeast(7)`（同 CQ026），
    ///     双通道授予本附属自身［黑眼］（`Icon:黑眼` + `Attribute:调查`；`GrantToHost = false`）。
    /// </summary>
    public static class BQ091_feiqishourongsuo_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ091_feiqishourongsuo", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附于目标地区
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            // ① 准备阶段触发：将你的牌库顶牌置于墓地
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ091_1_PrepStepMill1",
                CardText = "准备阶段触发：将你的牌库顶牌置于墓地。",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AttachTarget,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MillTopToGraveyard,
                        Args = new Array<string> { "1", "自己" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "结附于地区期间，每回合准备阶段可触发将控制者牌库顶 1 张牌置于墓地。",
            });

            // ② 持续：若你的墓地中有七张或更多牌，废弃收容所获得［黑眼］
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ091_2_BlackEyeIfGraveyardAtLeast7",
                CardText = "持续：若你的墓地中有七张或更多牌，废弃收容所获得［黑眼］。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "若你的墓地中有七张或更多牌",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    Kind = PrereqKind.GraveyardAtLeast,
                    Amount = 7,
                },
                ContinuousEffect = "废弃收容所获得［黑眼］",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "黑眼", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "调查", Amount = 1 },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Duration = "常驻",
                FaqNote = "统计控制者墓地总牌数（不限类别）；达到 7 张时本附属自身获得［黑眼］（图标与调查数值双通道），低于 7 张即失去。",
            });
        }
    }
}
