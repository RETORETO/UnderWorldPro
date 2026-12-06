using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    public static class WM026_guniweier_Effects
    {
        public static void Register() => CardEffectFactory.Register("WM026_guniweier", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM026_1_ReturnFromDeathAndTransform",
                CardText = "触发：当古妮薇尔死亡时，将其从墓地移回死亡时所在的地区，然后转变。",
                Timing = EffectTiming.OnCardDied,
                Scope = ZoneScope.AreaZone,
                EventCardMustBeSelf = true,
                TargetIsEventCard = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "争夺区", "正面", "拥有者", "死亡地", "锁定死亡对象" },
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.TransformCard,
                        Args = new Array<string> { "目标" },
                        ThenDependent = true,
                    },
                },
            });
        }
    }
}
