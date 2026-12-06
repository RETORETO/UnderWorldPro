using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG017_zhuanjiayantaohui_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG017_zhuanjiayantaohui", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(KeywordEffects.Public("XG017_1_Public"));
            var renown = KeywordEffects.RenownKeyword();
            renown.EffectId = "XG017_2_Renown";
            renown.PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Exposed, Amount = 1 };
            data.EffectDataList.Add(renown);
            var renownTrigger = KeywordEffects.Renown();
            renownTrigger.EffectId = "XG017_2_RenownTrigger";
            renownTrigger.PrereqSpec = renown.PrereqSpec;
            data.EffectDataList.Add(renownTrigger);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG017_3_RenownAura", Timing = EffectTiming.Continuous, Scope = ZoneScope.AreaZone,
                CardText = "持续：所有其他本方声望角色获得+1防御力。",
                IsAura = true, AuraFilterKeyword = "声望",
                ContinuousGrants = new Array<EffectGrant> { new EffectGrant { Kind = "Attribute", Value = "防御", Amount = 1 } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG017_4_AdvanceOnRenownEntry", Timing = EffectTiming.EnterTriggerOther,
                CardText = "触发：每当一个本方声望角色进场时，目标本方计划推进1。",
                EventCardFilter = "类别:角色;关键字:声望", EventCardRelation = "本方",
                Target = new TargetSpec
                {
                    Kind = TargetKind.Attachment, NeedsSelection = true, Param = "计划",
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.Friendly, TargetRestriction.StaticSubCategory, TargetRestriction.HostIsCouncil,
                    },
                },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.AdvancePlan, Args = new Array<string> { "1", "目标" } } },
            });
        }
    }
}
