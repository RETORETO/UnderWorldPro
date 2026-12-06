using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG023_abaiduosidewange_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG023_abaiduosidewange", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "XG023_1_NonAsset";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Exposed, Amount = 1 };
            data.EffectDataList.Add(nonAsset);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG023_2_BarrierDuelAndPredict", Timing = EffectTiming.OnSorceryCast, PlayTiming = PlayTiming.Response,
                CardText = "快速行动：你和你墓地中的牌获得屏障直到回合结束。进行一次隐秘对抗。然后若你的隐秘等级高于敌方玩家，预测1。",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "屏障", "1", "本方玩家及其墓地" } },
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                    new EffectAction { Verb = ActionVerb.Predict, ThenDependent = true, RequirePredicate = "隐秘等级高于对手",
                        Args = new Array<string> { "1" } },
                },
            });
        }
    }
}
