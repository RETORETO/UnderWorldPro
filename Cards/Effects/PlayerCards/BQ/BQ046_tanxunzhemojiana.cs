using Godot.Collections;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ046_tanxunzhemojiana_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ046_tanxunzhemojiana", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ046_1_TakeBottomForRenown",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                RenownCost = 1,
                MaxUsesPerTurn = 1,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.DrawFromBottom, Args = new Array<string> { "1", "不计抓牌" } },
                },
                CardText = "行动，支付1【名誉点】：将你牌库底的一张牌置于手中。该能力每回合只能发动一次。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ046_2_CorePredict3",
                Timing = EffectTiming.CoreAbility,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Predict, Args = new Array<string> { "3" } },
                },
                CardText = "【核心】预测3。",
            });
        });
    }
}
