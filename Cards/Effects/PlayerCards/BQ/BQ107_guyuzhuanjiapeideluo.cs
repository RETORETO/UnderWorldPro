using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ107_guyuzhuanjiapeideluo_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ107_guyuzhuanjiapeideluo", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ107_2_ReplaceSeatedCore",
                Timing = EffectTiming.EnterTrigger,
                Condition = new EffectCondition { Predicate = "CoreCharacterInCoreArea" },
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction> { new() { Verb = ActionVerb.ReplaceCoreFromCatalog } },
                CardText = "进场触发：若本方核心角色牌位于核心区，从游戏外选择另一张副名为修格斯的角色牌并将其替换为你的新核心角色。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ107_3_PayRenownWhenCoreInvoked",
                Timing = EffectTiming.OnCoreAbilityInvoked,
                Condition = new EffectCondition { Predicate = "TriggerBySelf" },
                OptionalPayCost = 1,
                OptionalPayUsesRenown = true,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction> { new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } } },
                CardText = "触发：当你发动一次【核心】能力时，你可以支付1【名誉点】然后抓一张牌。",
            });
        });
    }
}
