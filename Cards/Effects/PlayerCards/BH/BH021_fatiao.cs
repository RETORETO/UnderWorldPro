using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH021_fatiao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH021_fatiao", Build);

        private static void Build(PlayerCardData data)
        {
            var time = KeywordEffects.Marker(GameMarkers.Time, 2);
            time.EffectId = "BH021_1_TimeMarker2";
            data.EffectDataList.Add(time);

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH021_2_DeathRemoveCoreRestMarker",
                Timing = EffectTiming.OnCardDied,
                Scope = ZoneScope.AreaZone,
                EventCardMustBeSelf = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.RemoveOwnCoreRestMarkers, Args = new Array<string> { "1" } },
                },
                CardText = "死亡触发：自本方核心区上移除一个休整标志。",
            });
        }
    }
}
