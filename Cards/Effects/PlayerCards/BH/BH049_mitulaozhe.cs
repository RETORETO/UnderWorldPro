using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH049_mitulaozhe_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH049_mitulaozhe", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BH049_1_NonAsset";
            data.EffectDataList.Add(nonAsset);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH049_2_DeathRevealAndDistributeDeckTop",
                Timing = EffectTiming.OnCardDied,
                Scope = ZoneScope.AreaZone,
                EventCardMustBeSelf = true,
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.RevealDeckTopToHandSealAndGrave },
                },
                CardText = "死亡触发：展示你牌库顶的三张牌，将其中一张置于你的手中，另一张封印在目标角色上，将余下一张置于你的墓地。",
            });
        }
    }
}
