using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG045_toubantoutiao_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG045_toubantoutiao", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG045_2_ChangeRenown", Timing = EffectTiming.AttachmentActivated, Scope = ZoneScope.AttachTarget,
                CardText = "行动1，横置：目标角色获得或失去声望直到本回合结束。",
                ActivateWindow = "行动", ActivateCondition = "横置本角色", Cost = 1, Duration = "回合结束",
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true },
                Modes = new Array<EffectMode>
                {
                    new EffectMode { Label = "获得声望", Actions = new Array<EffectAction>
                        { new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "声望", "1", "目标" } } } },
                    new EffectMode { Label = "失去声望", Actions = new Array<EffectAction>
                        { new EffectAction { Verb = ActionVerb.Lose, Args = new Array<string> { "声望", "1", "目标" } } } },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG045_3_TapRenownForExposure", Timing = EffectTiming.AttachmentActivated, Scope = ZoneScope.AttachTarget,
                CardText = "行动，横置三个本方声望角色：在敌方秘社上放置一个【暴露】标志。",
                ActivateWindow = "行动",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                CardCost = new CardCostSpec
                {
                    FromZone = "本方正面角色", HostSelf = false, Count = 3, UntappedOnly = true,
                    Filter = "类别:角色;关键字:声望",
                    CostAction = new EffectAction { Verb = ActionVerb.Tap, Args = new Array<string> { "目标" } },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { CouncilMarks.Exposed, "1", "对手秘社" } },
                },
            });
        }
    }
}
