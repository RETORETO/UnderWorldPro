using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XG
{
    public static class XG046_xingguangjulebu_Effects
    {
        public static void Register() => CardEffectFactory.Register("XG046_xingguangjulebu", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Area) };
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG046_2_DiscardToPlaceOwnPower", Timing = EffectTiming.AttachmentActivated, Scope = ZoneScope.AttachTarget,
                CardText = "行动，弃一张演出或艺术家牌：在星光俱乐部上放置一个本方势力标志。双方玩家都能发动该能力，且每回合各只能发动一次。",
                ActivateWindow = "行动", ActivatableByBothSides = true,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                MaxUsesPerTurn = 1, MaxUsesPerTurnPerActivator = true,
                CardCost = new CardCostSpec { FromZone = "手牌", HostSelf = false, AsDiscard = true, Filter = "子类别:演出,艺术家" },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceOwnedPowerOnAttachment, RequireSourceVersionUnchanged = true },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG046_3_RewardDuelWinner", Timing = EffectTiming.OnSecretDuelWon, Scope = ZoneScope.AttachTarget,
                CardText = "强制触发：每当有玩家赢得隐秘对抗时，在星光俱乐部上放置一个该玩家的势力标志。",
                Forced = true,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceOwnedPowerOnAttachment, RequireSourceVersionUnchanged = true,
                        Args = new Array<string> { "事件玩家" } },
                },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XG046_4_CountPowerForAreaWin", Timing = EffectTiming.Continuous, Scope = ZoneScope.AttachTarget,
                CardText = "计算一张地区牌上的势力标志是否达到该地区的势力值上限时，星光俱乐部上的势力标志一起计算。",
                AttachedPowerCountsForAreaWin = true,
            });
        }
    }
}
