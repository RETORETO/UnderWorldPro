using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ024_jizhuiqiangzhizhuangjia_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BQ024_jizhuiqiangzhizhuangjia", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.CurrentSubCategory, "人类|吸血鬼"),
            };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ024_2_DrawWithoutExposure",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AttachTarget,
                Forced = true,
                Condition = new EffectCondition { Predicate = "CouncilMarkEquals", Param = CouncilMarks.Exposed + ",0" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new() { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } } },
                CardText = "进场触发：若本方秘社上没有【暴露】，抓一张牌。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ024_3_GrantPerControlledCharacterAttachment",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                GrantToHost = true,
                PrereqSpec = new ContinuousPrereqSpec { ScaleExpr = "计数:角色附属:本方" },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Icon", Value = "黑刀", Amount = 1 },
                    new() { Kind = "Attribute", Value = "战斗", Amount = 1 },
                    new() { Kind = "Icon", Value = "黑星", Amount = 1 },
                    new() { Kind = "Attribute", Value = "势力", Amount = 1 },
                    new() { Kind = "Attribute", Value = "防御", Amount = 1 },
                },
                CardText = "持续：你每操控一个结附于角色上的附属，受此结附的角色就获得［黑刀］［黑星］和+1防御力。",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ024_4_PreventHostTrauma",
                Timing = EffectTiming.Static,
                Scope = ZoneScope.AttachTarget,
                PreventsAttachedCharacterTrauma = true,
                CardText = "持续：防止受此结附的角色将受到的创伤。",
            });
        }
    }
}
