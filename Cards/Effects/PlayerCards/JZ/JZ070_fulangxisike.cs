using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    public static class JZ070_fulangxisike_Effects
    {
        public static void Register() => CardEffectFactory.Register("JZ070_fulangxisike", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ070_1_TattooScaling",
                CardText = "持续：在其上每结附一个纹身，弗朗西斯科就获得［黑眼］和+1防御力。",
                Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                PrereqSpec = new ContinuousPrereqSpec { ScaleExpr = "计数:结附附属:纹身:自身" },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "调查", Amount = 1 },
                    new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ070_2_SearchTattoo",
                CardText = "快速行动1，横置：从你的牌库或墓地中寻找一张纹身附属牌，将其结附于本地区的目标人类角色上，然后若从牌库寻找过牌则洗牌。",
                Timing = EffectTiming.CharacterActivated, ActivateWindow = "快速行动",
                Cost = 1, ActivateCondition = "横置本角色",
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character, CanTargetSelf = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.LocalZone, TargetRestriction.CurrentSubCategory },
                    Param = "人类",
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Search, Args = new Array<string>
                        { "类别:附属;子类别:纹身", "结附", "", "牌库或墓地" } },
                },
            });
        }
    }
}

