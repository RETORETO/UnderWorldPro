using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    public static class JZ056_wangzhezhiye_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ056_wangzhezhiye", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ056_1_ChooseUndeadCategory",
                CardText = "进场触发：选择食尸鬼、行尸或骷髅类别。",
                Timing = EffectTiming.EnterTrigger, Scope = ZoneScope.AttachTarget,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.RememberSubCategory, Args = new Array<string> { "食尸鬼,行尸,骷髅" } },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ056_2_ChosenCategoryDefense",
                CardText = "持续：你所选择的类别之本方角色获得［白星］和+1防御力。",
                Timing = EffectTiming.Continuous, Scope = ZoneScope.AttachTarget,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                IsAura = true, AuraKeyByEffect = true, AuraFilterSubCategory = "$已选类别",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "先手势力", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ056_3_GraveyardCategoryTrauma",
                CardText = "若你的墓地中有七张或更多牌，则这些角色再获得［黑刀］和创伤1。",
                Timing = EffectTiming.Continuous, Scope = ZoneScope.AttachTarget,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                IsAura = true, AuraKeyByEffect = true, AuraFilterSubCategory = "$已选类别",
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.GraveyardAtLeast, Amount = 7 },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "战斗", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "创伤", Amount = 1 },
                },
            });
        }
    }
}

