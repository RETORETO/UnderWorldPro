using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    public static class JZ042_morizhongjianglin_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ042_morizhongjianglin", Build);

        private static void Build(PlayerCardData data)
        {
            data.ExtraCost = new ExtraCostSpec
            {
                Kind = ExtraCostKind.DynamicDiscount,
                DiscountExpr = "乘算:4:计数:已毁灭地区",
                CounterDiscountOptional = true,
                CounterDiscount = new CounterCostSpec
                {
                    Markers = new Array<string> { "时间标志" },
                    AmountByPlayerChoice = true,
                },
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ042_1_ReplaceCouncil",
                CardText = "末日钟降临不能被响应。行动：将你的秘社牌替换为末日钟。",
                Timing = EffectTiming.OnSorceryCast,
                CannotBeRespondedTo = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.ReplaceCouncil,
                        Args = new Array<string> { "res://Cards/Data/CouncilCards/JZ/MSJZ03_morizhong.tres" } },
                },
            });
        }
    }
}
