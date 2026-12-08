using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ111_shenghuafangdumianju_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ111_shenghuafangdumianju", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.CurrentSubCategory, "人类"),
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ111_1_RecycleOnHostLeave",
                CardText = "回收（当受此结附的角色离场时，将该附属移回你的手中）",
                Timing = EffectTiming.OnCardLeft,
                Scope = ZoneScope.AttachTarget,
                EventCardIsAttachHost = true,
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.MoveToZone, Args = new Array<string> { "自身", "手牌" } },
                },
                Duration = "瞬时",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ111_2_GrantHostDefenseAndDeathTrigger",
                CardText = "持续：受此结附的角色获得+1防御力和“死亡触发：将你牌库顶的两张牌置于本方墓地。”的能力。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                GrantToHost = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Attribute", Value = "防御", Amount = 1 },
                },
                GrantedAbility = new EffectData
                {
                    EffectId = "BQ111_3_GrantedDeathMill",
                    CardText = "死亡触发：将你牌库顶的两张牌置于本方墓地。",
                    Timing = EffectTiming.OnCardDied,
                    EventCardMustBeSelf = true,
                    Actions = new Array<EffectAction>
                    {
                        new() { Verb = ActionVerb.MillTopToGraveyard, Args = new Array<string> { "2" } },
                    },
                    Duration = "瞬时",
                },
            });
        }
    }
}
