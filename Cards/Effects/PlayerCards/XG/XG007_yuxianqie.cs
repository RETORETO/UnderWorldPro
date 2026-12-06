using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG007_yuxianqie_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG007_yuxianqie", Build);

        private static void Build(PlayerCardData data)
        {
            var marker = KeywordEffects.Marker("时间标志", 1, "XG007_2_TimeMarker");
            marker.CardText = "【隐秘】时间标志1";
            marker.Condition = new EffectCondition { Predicate = "CouncilMarkAtLeast", Param = "隐秘,1", PredicateAtTriggerOnly = true };
            marker.RequireSourceVersionUnchanged = true;
            data.EffectDataList.Add(marker);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG007_3_EnemyLocalDeathDraw", Timing = EffectTiming.OnCardDied, Scope = ZoneScope.AreaZone,
                CardText = "触发：每当本地区的一个敌方角色死亡时，抓一张牌。",
                EventCardFilter = "类别:角色", EventCardRelation = "敌方", EventCardSameAreaAsSelf = true,
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG007_4_DeathToDeckTop", Timing = EffectTiming.OnCardDied, Scope = ZoneScope.AreaZone,
                CardText = "死亡触发：若余弦切死亡时其上有时间标志，你可以将它从墓地置于你的牌库顶。",
                EventCardMustBeSelf = true, EventCardHasCounter = "时间标志", TargetIsEventCard = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "牌库顶", "正面", "自己", "", "锁定死亡对象" } },
                },
            });
        }
    }
}
