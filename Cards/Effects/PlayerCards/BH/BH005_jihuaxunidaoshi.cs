using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH005_jihuaxunidaoshi_Effects
    {
        public static void Register()
        {
            CardEffectFactory.Register("BH005_jihuaxunidaoshi", card =>
            {
                card.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
                card.SecretPlan = true;
                card.SecretPlanNeedsCovertMark = true;
                card.CanAdvance = true;
                card.EffectDataList.Add(new EffectData
                {
                    EffectId = "BH005_4_AdvanceTwoTransformEnterDraw",
                    Timing = EffectTiming.OnMarkerPlaced,
                    Scope = ZoneScope.AttachTarget,
                    Forced = true,
                    RequiredPlacedMarkerNames = GameMarkers.Advance,
                    RequiredPlacedMarkerThreshold = 2,
                    EventCardMustBeSelf = true,
                    RevealSecretPlanOnTrigger = true,
                    RequireSourceVersionUnchanged = true,
                    NeedsAreaTarget = true,
                    Target = new TargetSpec { Kind = TargetKind.Area, NeedsSelection = true, AllAreas = true },
                    Actions = new Array<EffectAction>
                    {
                        new() { Verb = ActionVerb.TransformAttachmentIntoArea },
                        new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1" }, ThenDependent = true },
                    },
                    CardText = "强制触发：达成推进2时，进入目标地区并转变，然后抓一张牌。",
                });
            });

            CardEffectFactory.Register("ZHBH005_jihuaxunidaoshi", card =>
            {
                card.CanAdvance = true;
                var wit = KeywordEffects.ZhiMou();
                wit.EffectId = "ZHBH005_1_Wit";
                card.EffectDataList.Add(wit);
                card.EffectDataList.Add(new EffectData
                {
                    EffectId = "ZHBH005_2_WhiteEyePerAdvanceMarker",
                    Timing = EffectTiming.Continuous,
                    Scope = ZoneScope.AreaZone,
                    PrereqSpec = new ContinuousPrereqSpec { ScaleExpr = "计数:卡上标志:推进标志:自身" },
                    ContinuousGrants = new Array<EffectGrant>
                    {
                        new() { Kind = "Icon", Value = "白眼", Amount = 1 },
                        new() { Kind = "Attribute", Value = "先手调查", Amount = 1 },
                    },
                    CardText = "持续：计划：虚拟导师上每有一个推进标志，就获得额外的［白眼］。",
                });
            });
        }
    }
}
