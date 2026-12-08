using Godot.Collections;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ112_bingfenggulingqin_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ112_bingfenggulingqin", card =>
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ112_2_NonAsset";
            card.EffectDataList.Add(nonAsset);

            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ112_3_DrawAndOptionalMoveCore",
                Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                    new() { Verb = ActionVerb.Move, Args = new Array<string> { "本方核心角色" },
                        RequirePredicate = "OwnCoreIsInPlay", Optional = true },
                },
                CardText = "进场触发：抓一张牌，你可以将本方核心角色移动至本地区。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ112_4_WinRenownPlaceCoreAtFirstAndShield",
                Timing = EffectTiming.AreaWinTrigger,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "名誉点", "2", "己方秘社" } },
                    new() { Verb = ActionVerb.MoveCoreFromCoreArea, Args = new Array<string> { "地区一" },
                        RequirePredicate = "CoreCharacterInCoreArea", Optional = true },
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { GameMarkers.Shield, "1", "本方核心角色" } },
                },
                CardText = "赢取触发：你获得2【名誉点】。你可以将本方核心角色从核心区放置进场，并位于地区一。在本方核心角色上放置一个护盾标志。",
            });
        });
    }
}
