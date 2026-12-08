using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ067_nitai_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ067_nitai", card =>
        {
            card.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ067_2_CoreDefensePerRestMarker",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                ContinuousPrereq = "常驻",
                IsAura = true,
                AuraTargetsOwnCore = true,
                AuraRelation = "双方",
                AuraTargetScaleExpr = "本方核心区休整数加一",
                ContinuousGrants = new Array<EffectGrant> { new() { Kind = "Attribute", Value = "防御", Amount = 1 } },
                CardText = "持续：本方核心角色获得+1防御力，然后本方核心区每有一个休整标志，就额外获得+1防御力。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ067_3_SacrificeForCoreBarrier",
                Timing = EffectTiming.AttachmentActivated,
                Scope = ZoneScope.AttachTarget,
                ActivateWindow = "快速行动",
                ActivateCondition = "牺牲本卡",
                RenownCost = 1,
                Duration = "直到回合结束",
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Gain, Args = new Array<string> { "屏障", "1", "本方核心角色" } },
                },
                CardText = "快速行动，支付1【名誉点】，牺牲拟态：本方核心角色获得屏障直到回合结束。",
            });
        });
    }
}
