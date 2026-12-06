using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG012_shouxingbianhua_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG012_shouxingbianhua", Build);

        private static void Build(PlayerCardData data)
        {
            var vampire = TargetRule.Make(TargetKind.Character, TargetRestriction.CurrentSubCategory);
            vampire.Param = "吸血鬼";
            data.TargetRules = new Array<TargetRule> { vampire };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG012_2_HostIconsAndBat", Timing = EffectTiming.Continuous, Scope = ZoneScope.AttachTarget,
                GrantToHost = true,
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Icon", Value = "白刀", Amount = 1 },
                    new EffectGrant { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new EffectGrant { Kind = "SubCategory", Value = "蝙蝠", Amount = 1 },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG012_2_HostManeuver", Timing = EffectTiming.Continuous, Scope = ZoneScope.AttachTarget,
                GrantToHost = true,
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Secret, Amount = 1 },
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Keyword", Value = "机动", Amount = 1 } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG012_3_Reattach", Timing = EffectTiming.AttachmentActivated, ActivateWindow = "行动", Cost = 2,
                CardText = "行动2：将兽形变化结附到另一个吸血鬼角色上。",
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true, ExcludeAttachHost = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.CurrentSubCategory }, Param = "吸血鬼" },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Attach, Args = new Array<string> { "目标" }, RequireSourceVersionUnchanged = true },
                },
            });
        }
    }
}
