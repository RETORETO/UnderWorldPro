using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    public static class WM076_wodi_Effects
    {
        public static void Register() => CardEffectFactory.Register("WM076_wodi", Build);
        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM076_1_OpponentTakesControl", Timing = EffectTiming.EnterTrigger, Forced = true,
                RequireSourceVersionUnchanged = true,
                CardText = "进场强制触发：目标敌方玩家获得卧底的操控权。",
                Target = new TargetSpec { Kind = TargetKind.Player, NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Enemy } },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.GainControl,
                    Args = new Array<string> { "自身", "常驻", "目标玩家" } } },
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM076_2_ShownPenalty", Timing = EffectTiming.Continuous,
                CardText = "持续：在进行隐秘对抗时，你所展示的牌获得-3。", SecretDuelShownBonus = -3,
            });
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM076_3_InspectionPermission", Timing = EffectTiming.Continuous,
                CardText = "持续：敌方玩家可以随时检视你的秘密计划和本地区的暗藏者。",
                AllowOpponentInspectOwnPlansAndLocalCovert = true,
            });
        }
    }
}
