using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ092_bahamaqundaojijinzhongxin_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ092_bahamaqundaojijinzhongxin", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Area) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ092_2_TapWithScarabForTemporaryMana",
                CardText = "快速行动，横置，横置一个副名为圣甲虫产业的本方附属：你获得1费直到本步骤结束。",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速",
                ActivateCondition = "横置本角色",
                CardCost = new CardCostSpec
                {
                    FromZone = "本方正面附属",
                    Filter = "类别:附属;副名:圣甲虫产业",
                    UntappedOnly = true,
                    ExcludeSource = true,
                    CostAction = new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "目标" } },
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.GrantTemporaryMana, Args = new Array<string> { "1" } },
                },
                FaqNote = "入堆叠前分别横置本卡和另一个副名为「圣甲虫产业」的本方附属。结算所得临时费用保留到当前步骤结束。",
            });
            data.EffectDataList.Add(KeywordEffects.MysticGambit(cost: 2, effectId: "BQ092_3_MysticGambit2"));
        }
    }
}
