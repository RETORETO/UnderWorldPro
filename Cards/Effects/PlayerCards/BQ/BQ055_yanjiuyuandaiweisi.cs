using Script.Data.Cards;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ055_yanjiuyuandaiweisi_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ055_yanjiuyuandaiweisi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(KeywordEffects.Public("BQ055_1_Public"));
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ055_2_CoreCostReduction",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousCostMod = new ContinuousCostModSpec
                {
                    Amount = 1,
                    CostScope = "打出,现身",
                    PerTurn = false,
                    RequireFriendlyCoreCharacter = true,
                },
                CardText = "持续：打出或付费现身本方核心角色的费用减少1。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ055_3_CoreInPlayShownBonus",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.OwnCoreInPlay },
                SecretDuelShownBonus = 3,
                CardText = "持续：在进行隐秘对抗时，若本方核心角色在场，你所展示的牌获得+3。",
            });
        }
    }
}
