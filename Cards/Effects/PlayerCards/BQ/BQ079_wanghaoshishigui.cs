using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ079_wanghaoshishigui_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ079_wanghaoshishigui", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ079_1_PrepareGraveyardUpkeep",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AreaZone,
                Forced = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.ReturnGraveCardToBottomOrSacrificeSource, RequireSourceVersionUnchanged = true },
                },
                CardText = "准备步骤强制触发：将你墓地中的一张牌置于你的牌库底，否则牺牲亡嚎食尸鬼。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ079_2_OwnCorpseGraveyardMarkers",
                Timing = EffectTiming.OnEnterGraveyard,
                Scope = ZoneScope.AreaZone,
                EventCardFilter = "名称:无名尸体",
                Condition = new EffectCondition { Predicate = "TriggerBySelf" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new()
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { GameMarkers.IconBlade, "1", "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                    new()
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { GameMarkers.Defense, "1", "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                CardText = "触发：每当一张名为无名尸体的牌进入你的墓地时，在亡嚎食尸鬼上放置一个［黑刀］和+1防御力能力图标标志。",
            });
        }
    }
}
