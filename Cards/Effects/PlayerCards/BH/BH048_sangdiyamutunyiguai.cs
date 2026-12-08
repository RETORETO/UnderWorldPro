using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH048_sangdiyamutunyiguai_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH048_sangdiyamutunyiguai", Build);

        private static void Build(PlayerCardData data)
        {
            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "BH048_1_NonAssetIfExposed";
            nonAsset.CardText = "【暴露】非资产";
            nonAsset.PrereqSpec = new ContinuousPrereqSpec
            {
                Kind = PrereqKind.CouncilMark, Param = CouncilMarks.Exposed, Amount = 1,
            };
            data.EffectDataList.Add(nonAsset);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH048_2_Spirit",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousGrants = new Array<EffectGrant> { new() { Kind = "Keyword", Value = "灵体", Amount = 1 } },
                CardText = "灵体",
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH048_3_SkipNextDrawOutsideDrawStep",
                Timing = EffectTiming.UncoverTrigger,
                Scope = ZoneScope.AreaZone,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction> { new() { Verb = ActionVerb.SkipNextDrawOutsideDrawStep } },
                CardText = "现身触发：本回合中，当有玩家下一次将在非抓牌步骤抓牌时，略过该次抓牌。",
            });
        }
    }
}
