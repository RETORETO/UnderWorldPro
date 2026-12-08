using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ015_yuanjing_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ015_yuanjing", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ015_2_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ015_3_Famous",
                CardText = "传闻",
                Timing = EffectTiming.Continuous,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "传闻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Keyword", Value = FamousKeywordRule.Keyword, Amount = 1 },
                },
                Duration = "常驻",
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ015_4_SealDeckAndBlockDrawForMatch",
                CardText = "“愿景”不能被响应。 行动：将你牌库中的所有牌封印在本方秘社上。本局游戏中，你不能抓牌。",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                CannotBeRespondedTo = true,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Seal, Args = new Array<string> { "整个牌库", "本方秘社" } },
                    new() { Verb = ActionVerb.BlockDrawForMatch },
                },
                Duration = "瞬时",
                FaqNote = "封印全部牌后，本局内愿景的结算玩家不能抓牌。牌库原本为空时禁抓仍生效。",
            });
        }
    }
}
