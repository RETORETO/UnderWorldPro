using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG006_cioushicanpianyiwu_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG006_cioushicanpianyiwu", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "XG006_1_NonAsset";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.CouncilMark, Param = "暴露", Amount = 1 };
            data.EffectDataList.Add(nonAsset);
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG006_3_ChooseDomain", Timing = EffectTiming.EnterTrigger, Scope = ZoneScope.AttachTarget,
                CardText = "进场触发：选择一种魔法领域。",
                RequireSourceVersionUnchanged = true,
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.RememberMagicDomain } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG006_4_DiscountSelectedDomain", Timing = EffectTiming.Continuous, Scope = ZoneScope.AttachTarget,
                CardText = "持续：只要磁欧石残片遗物未横置，你打出的所选魔法领域之法术牌，其所需费用减少1。",
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.SelfUntapped },
                ContinuousCostMod = new ContinuousCostModSpec
                {
                    Amount = 1, PerTurn = false, Filter = "子类别:法术",
                    RequireRememberedMagicDomain = true, CostScope = "打出",
                },
            });
        }
    }
}
