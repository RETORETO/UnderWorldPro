using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ019_chaoyuejixian_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ019_chaoyuejixian", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ019_1_NonAsset";
            data.EffectDataList.Add(nonAsset);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ019_2_BarrierAndAttachedCharacterDestructionProtection",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    StructuredFilter = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                },
                Duration = "直到回合结束",
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Gain, Args = new Array<string> { "屏障", "1", "目标" } },
                    new() { Verb = ActionVerb.PreventDestructionUntilTurnEnd, RequirePredicate = "TargetHasAttachedCard" },
                },
                CardText = "快速行动：目标本方角色获得屏障直到回合结束。若有附属结附于其上，则本回合中该角色不能被消灭。",
            });
            data.EffectDataList.Add(KeywordEffects.MysticGambit(2, "BQ019_3_MysticGambit2"));
        }
    }
}
