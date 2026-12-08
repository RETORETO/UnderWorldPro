using Godot.Collections;
using Script.Data.Effects;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH059_peideluodecangshenchu_Effects
    {
        public static void Register() => CardEffectFactory.Register("BH059_peideluodecangshenchu", card =>
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BH059_1_NonAsset";
            card.EffectDataList.Add(nonAsset);

            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH059_2_PlaceCoreAtTask",
                Timing = EffectTiming.EnterTrigger,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.MoveCoreFromCoreArea, Args = new Array<string> { "本地区" } },
                },
                CardText = "进场触发：将你的核心角色从本方核心区放置进场并置于本地区。",
            });

            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH059_3_WinRenownDrawAndOptionalCoreToHand",
                Timing = EffectTiming.AreaWinTrigger,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { "名誉点", "2", "己方秘社" } },
                    new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                    new()
                    {
                        Verb = ActionVerb.MoveCoreFromCoreArea,
                        Args = new Array<string> { "手牌" },
                        RequirePredicate = "CoreCharacterInCoreArea",
                        Optional = true,
                    },
                },
                CardText = "赢取触发：你获得2【名誉点】，抓一张牌。你可以将本方核心角色从核心区置于你的手上。",
            });
        });
    }
}
