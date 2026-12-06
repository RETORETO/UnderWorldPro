using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG027_hanlangdeyuanling_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG027_hanlangdeyuanling", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG027_1_Spirit", Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                CardText = "灵体",
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG027_2_CurseDiscount", Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                CardText = "持续：你所打出的诅咒牌其所需费用减少1。",
                ContinuousCostMod = new ContinuousCostModSpec { Amount = 1, PerTurn = false, Filter = "子类别:诅咒" },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG027_3_PaidGraveyardEntry", Timing = EffectTiming.OnCardDied, Scope = ZoneScope.Graveyard,
                CardText = "墓地触发：每当一个敌方角色死亡时，你可以支付1，然后将悍狼的怨灵以暗藏者状态从墓地放置进场，并置于该死亡角色之前所在的地区。",
                EventCardFilter = "类别:角色", EventCardRelation = "敌方", OptionalPayCost = 1,
                RequireSourceVersionUnchanged = true,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MoveToZone, RequireSourceVersionUnchanged = true,
                        Args = new Array<string> { "自身", "争夺区", "暗藏", "", "事件地区", "锁定墓地对象" } },
                },
            });
        }
    }
}
