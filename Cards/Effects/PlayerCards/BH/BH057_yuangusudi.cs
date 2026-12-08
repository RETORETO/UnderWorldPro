using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH057_yuangusudi_Effects
    {
        public static void Register() => CardEffectFactory.Register("BH057_yuangusudi", card =>
        {
            card.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH057_2_EachPlayerChoosesCharacterCategory",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AttachTarget,
                RequireSourceVersionUnchanged = true,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction> { new() { Verb = ActionVerb.EachPlayerRememberCharacterSubCategory } },
                CardText = "进场触发：双方玩家各选择一个角色类别。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH057_3_OpponentMayPayToDrawWhenChosenCategoryEnters",
                Timing = EffectTiming.EnterTriggerOther,
                Scope = ZoneScope.AttachTarget,
                Forced = true,
                EventCardRequiresFieldCharacter = true,
                Condition = new EffectCondition
                {
                    Predicate = "EnteringCharacterMatchesRememberedSubCategory",
                    PredicateAtTriggerOnly = true,
                },
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.EntrantsOpponentMayPayToDraw, Args = new Array<string> { "1" } },
                },
                CardText = "强制触发：每当一个所选类别的角色进场时，其操控者的敌方玩家可以支付1，然后抓一张牌。",
            });
        });
    }
}
