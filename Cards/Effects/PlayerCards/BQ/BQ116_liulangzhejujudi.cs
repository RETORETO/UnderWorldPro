using Godot.Collections;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ116_liulangzhejujudi_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ116_liulangzhejujudi", card =>
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ116_1_NonAsset";
            card.EffectDataList.Add(nonAsset);
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ116_2_InvokeCoreAndOptionalMove",
                Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.InvokeCoreAbility },
                    new() { Verb = ActionVerb.Move, Args = new Array<string> { "本方核心角色" },
                        RequirePredicate = "OwnCoreIsInPlay", Optional = true },
                },
                CardText = "进场触发：发动一次【核心】能力。你可以将本方核心角色移动至本地区。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ116_3_CoreEntryDiscountAndCannotBeRespondedTo",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.ScoreZone,
                ContinuousPrereq = "常驻",
                ContinuousCostMod = new ContinuousCostModSpec
                {
                    Amount = 1, CostScope = "打出,现身", RequireFriendlyCoreCharacter = true, PerTurn = false,
                },
                FriendlyCoreEntryCannotBeRespondedTo = true,
                CardText = "持续：若流浪者聚居地在本方计分区中，打出或付费现身本方核心角色的费用减少1，且该角色牌不能被响应。",
            });
        });
    }
}
