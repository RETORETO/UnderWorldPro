using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    public static class JZ023_xueyanzhaojiren_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ023_xueyanzhaojiren", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ023_1_VampireUncover",
                CardText = "触发：当另一个本方吸血鬼角色在本地区现身时，你可以支付1，然后在该角色上放置一个［黑刀］能力图标标志，然后目标玩家弃一张手牌。",
                Timing = EffectTiming.UncoverTriggerOther, Scope = ZoneScope.AreaZone, OptionalPayCost = 1,
                EventCardFilter = "类别:角色;子类别:吸血鬼", EventCardRelation = "本方",
                EventCardExcludeSelf = true, EventCardSameAreaAsSelf = true, TargetIsEventCard = true,
                Target = new TargetSpec { Kind = TargetKind.Player, NeedsSelection = true },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "黑刀", "1", "触发卡" } },
                    new EffectAction { Verb = ActionVerb.Discard, Args = new Array<string> { "1", "目标玩家" }, ThenDependent = true },
                },
            });
        }
    }
}

