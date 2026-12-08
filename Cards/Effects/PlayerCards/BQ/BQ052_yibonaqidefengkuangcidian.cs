using Godot.Collections;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BQ
{
    public static class BQ052_yibonaqidefengkuangcidian_Effects
    {
        public static void Register() => CardEffectFactory.Register("BQ052_yibonaqidefengkuangcidian", card =>
        {
            card.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ052_2_PrepareGenerateRandomTentacle",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AttachTarget,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.GenerateToken, Args = new Array<string> { "TK010_chushou", "1", "随机地区" } },
                },
                CardText = "准备步骤触发：在随机地区上生成一个触手指示物角色。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ052_3_TentaclePowerWhenCoreOrSecret",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AttachTarget,
                IsAura = true,
                AuraKeyByEffect = true,
                AuraRelation = "本方",
                AuraFilterCardUid = "TK010_chushou",
                PrereqSpec = new ContinuousPrereqSpec
                {
                    AnyOf = new Array<ContinuousPrereqSpec>
                    {
                        new() { Kind = PrereqKind.OwnCoreInPlay },
                        new() { Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Secret, Amount = 1 },
                    },
                },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new() { Kind = "Icon", Value = "黑星" },
                    new() { Kind = "Attribute", Value = "势力" },
                },
                CardText = "持续：若本方核心角色在场上，或本方秘社上有【隐秘】，则所有本方触手角色获得［黑星］。",
            });
            card.EffectDataList.Add(new EffectData
            {
                EffectId = "BQ052_4_SacrificeThreeTentaclesToPlaceCore",
                Timing = EffectTiming.AttachmentActivated,
                Scope = ZoneScope.AttachTarget,
                ActivateWindow = "行动",
                SacrificeManyCost = new SacrificeManyCostSpec { Count = 3, Detail = new SacrificeCostSpec { CardName = "触手" } },
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.MoveCoreFromCoreArea, Args = new Array<string> { "随机地区" } },
                },
                CardText = "行动，牺牲三个本方触手角色：将本方核心角色从核心区放置进场并置于随机地区。",
            });
        });
    }
}
