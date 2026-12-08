using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    public static class BH026_yuguodesushizhuangzhi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH026_yuguodesushizhuangzhi", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH026_2_PreparePlaceTimeMarker",
                Timing = EffectTiming.OnTurnStarted,
                Scope = ZoneScope.AttachTarget,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { GameMarkers.Time, "1", "自身" },
                        RequireSourceVersionUnchanged = true,
                    },
                },
                CardText = "准备步骤触发：在雨果的溯时装置上放置一个时间标志。",
            });

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH026_3_RevealTopOptionalEntryThenLatent",
                Timing = EffectTiming.AttachmentActivated,
                Scope = ZoneScope.AttachTarget,
                ActivateWindow = "行动",
                Cost = 1,
                ActivateCondition = "横置本角色",
                CounterCost = new CounterCostSpec
                {
                    Markers = new Array<string> { GameMarkers.Time, "时间标记" },
                    Amount = 2,
                    SplitAmountAcrossCards = true,
                },
                NeedsAreaTarget = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new() { Verb = ActionVerb.RevealTopOptionalCharacterEntryThenLatent },
                },
                CardText = "行动，1，横置，自本方卡牌上移除两个时间标志：展示你的牌库顶牌。若该牌是角色牌，你可以将其放置进场并位于目标地区。在回合结束时令该角色潜伏。",
            });
        }
    }
}
