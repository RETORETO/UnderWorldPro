using Godot.Collections;
using Script.Data.Effects;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH022_xiuzhengzhetijia_Effects
    {
        public static void Register() => CardEffectFactory.Register("BH022_xiuzhengzhetijia", card =>
        {
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH022_1_InvestigationAndDefensePerSecret",
                Timing = EffectTiming.Continuous,
                PrereqSpec = new ContinuousPrereqSpec { ScaleExpr = "计数:秘社标志:隐秘:自己" },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Icon", Value = "黑眼" },
                    new() { Kind = "Attribute", Value = "调查" },
                    new() { Kind = "Attribute", Value = "防御" },
                },
                CardText = "持续：本方秘社上每有一个【隐秘】，修正者提嘉就获得［黑眼］和+1防御力。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH022_2_BarrierForOneCouncilSecret",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速行动",
                CounterCost = new CounterCostSpec { CouncilOnly = true, Markers = new Array<string> { CouncilMarks.Secret }, Amount = 1 },
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Gain, Args = new Array<string> { "屏障", "1", "自身" } },
                },
                Duration = "直到回合结束",
                CardText = "快速行动，从本方秘社上移除一个【隐秘】：修正者提嘉获得屏障直到回合结束。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BH022_3_CoreSacrificeThenSecret",
                Timing = EffectTiming.CoreAbility,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.SacrificeChoice, Args = new Array<string> { "角色", "自己", "任意" }, RequireActualSacrifice = true },
                    new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { CouncilMarks.Secret, "1", "己方秘社" }, ThenDependent = true },
                },
                CardText = "【核心】牺牲一个角色，然后在本方秘社上放置一个【隐秘】标志。",
            });
        });
    }
}
