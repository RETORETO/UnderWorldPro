using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG020_jinling_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG020_jinling", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly) };

            var nonAsset = KeywordEffects.NonAsset();
            nonAsset.EffectId = "XG020_1_NonAsset";
            nonAsset.CardText = "非资产";
            data.EffectDataList.Add(nonAsset);
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG020_2_ChoosePrintedCost",
                Timing = EffectTiming.EnterTrigger,
                Scope = ZoneScope.AttachTarget,
                CardText = "进场触发：你选择一个数字。",
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.RememberPrintedCost } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG020_3_BlockRememberedCost",
                Timing = EffectTiming.Static,
                Scope = ZoneScope.AttachTarget,
                CardText = "持续：敌方玩家不能正面打出或付费翻面印刷费用为你选择之数字的牌。",
                BlockEnemyPlayAtRememberedCost = true,
            });
        }
    }
}
