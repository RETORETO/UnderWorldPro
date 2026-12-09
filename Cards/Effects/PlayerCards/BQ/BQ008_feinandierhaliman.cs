using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ008_feinandierhaliman_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ008_feinandierhaliman", card =>
        {
            var exposed = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark,
                Param = CouncilMarks.Exposed,
                Amount = 1,
            };
            var leader = KeywordEffects.Leader();
            leader.EffectId = "BQ008_1_LeaderWhileExposed";
            leader.CardText = "【暴露】领袖";
            leader.PrereqSpec = exposed;
            card.EffectDataList.Add(leader);

            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BQ008_2_NonAssetWhileExposed";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.PrereqSpec = exposed;
            card.EffectDataList.Add(nonAsset);

            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ008_3_Spirit",
                CardText = "灵体",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousEffect = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Target = new TargetSpec { NeedsSelection = false },
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ008_4_FriendlyMageEntersSealsTappedCharacter",
                CardText = "触发：每当一个本方法师角色进场时，将目标已横置的角色封印在本方秘社上。",
                Timing = EffectTiming.EnterTriggerOther,
                Scope = ZoneScope.AreaZone,
                Forced = false,
                EventCardRequiresFieldCharacter = true,
                EventCardFilter = "子类别:法师",
                EventCardRelation = "本方",
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    CanTargetSelf = true,
                    NeedsSelection = true,
                    AllAreas = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Tapped },
                },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Seal, Args = new Array<string> { "目标", "本方秘社" } },
                },
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ008_5_DoubleCouncilSpiritAnchors",
                CardText = "持续：当计算本方秘社上封印的牌之数量时，每张封印在其上的精神锚点可视作两张牌。",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                StaticEffects = new Array<StaticEffect> { new() { Kind = StaticKind.DoubleCouncilSpiritAnchors } },
                Target = new TargetSpec { NeedsSelection = false },
                FaqNote = "自动按最大可达数量计算，每张符合筛选的精神锚点算两张。每张牌仍是一个实体。",
            });
        });
    }
}
