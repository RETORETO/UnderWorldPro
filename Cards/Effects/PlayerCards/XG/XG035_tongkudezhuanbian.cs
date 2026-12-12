using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG035_tongkudezhuanbian_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG035_tongkudezhuanbian", Build);

        private static void Build(PlayerCardData data)
        {
            var host = TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly);
            host.Restrictions.Add(TargetRestriction.CurrentSubCategory);
            host.Param = "人类";
            data.TargetRules = new Array<TargetRule> { host };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG035_2_SearchOnHostDeath", Timing = EffectTiming.OnCardDied, Scope = ZoneScope.AttachTarget,
                CardText = "触发：当受此结附的角色死亡时，若本方秘社上有【隐秘】，你可以从本方牌库中寻找一张非人类角色牌，将其放置进场并位于本地区，然后洗牌。",
                EventCardIsAttachHost = true, EventCardFilter = "类别:角色",
                Condition = new EffectCondition { Predicate = "CouncilMarkAtLeast", Param = "隐秘,1", PredicateAtTriggerOnly = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Search, Args = new Array<string>
                        { "类别:角色;!子类别:人类", "进场", "触发时本地区", "牌库", "自己", "可以" } },
                },
            });
        }
    }
}
