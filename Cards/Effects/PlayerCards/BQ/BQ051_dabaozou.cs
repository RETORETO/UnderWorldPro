using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ051_dabaozou_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ051_dabaozou", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ051_2_DestroyNonCoreAtCoreOrTentacleAreasThenFillRunaway",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.MainPhase,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character, NeedsSelection = false, AllAreas = true,
                    MassMode = MassMode.AllInArea, MassSequential = true,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.InFriendlyCoreOrTentacleArea, TargetRestriction.NotRegisteredCoreCharacter,
                    },
                    SpecAlt = new TargetSpec
                    {
                        Kind = TargetKind.Covert, NeedsSelection = false,
                        Restrictions = new Array<TargetRestriction> { TargetRestriction.InFriendlyCoreOrTentacleArea },
                    },
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Destroy, MassInArea = true },
                    new() { Verb = ActionVerb.PlaceCounter, PerTargetValueExpr = "加算:3:乘算:-1:计数:秘社标志:失控标志:自己",
                        Args = new Array<string> { CouncilMarks.Runaway, "$X", "己方秘社" } },
                },
                CardText = "行动：消灭本方核心角色和触手角色所在地区上的所有非核心角色和暗藏者。在本方秘社上放置若干个失控标志直到其数量为三个。",
            });
        });
    }
}
