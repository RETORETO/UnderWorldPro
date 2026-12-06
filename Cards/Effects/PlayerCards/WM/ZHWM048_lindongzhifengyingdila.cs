using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// ZHWM048 凛冬之风·英迪拉（角色 / 鸟 / 易形者背面）。
    ///
    /// 卡文：【隐秘】机动　快速行动1：转变。
    ///
    /// 与正面 WM048 同一实现口径：
    ///  · 「【隐秘】机动」＝本方秘社有【隐秘】标志时才获得「机动」（`Maneuver()` 的结构化关键字）。
    ///  · 「快速行动1」＝`CharacterActivated` ＋ `ActivateWindow="快速"` ＋ `Cost = 1`，**不横置**。
    ///  · 「转变」＝`TransformCard{"自身"}` ⇒ 翻回 WM048。
    /// </summary>
    public static class ZHWM048_lindongzhifengyingdila_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("ZHWM048_lindongzhifengyingdila", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 【隐秘】机动
            //    ⚠ 机动不是"持续授予的关键字"，而是**触发式**能力（`ManeuverTrigger`，
            //    对抗阶段开始时可选移动一次）。因此「【隐秘】」这个前提不能写成 `PrereqSpec`
            //    （那是持续效果的实时前提），要写成 **收集期条件** `CouncilMarkAtLeast{隐秘,1}`。
            var maneuver = KeywordEffects.Maneuver();
            maneuver.EffectId = "ZHWM048_1_StealthManeuver";
            maneuver.CardText = "【隐秘】机动";
            maneuver.Condition = new EffectCondition
            {
                Predicate = "CouncilMarkAtLeast",
                Param = "隐秘,1",
            };
            data.EffectDataList.Add(maneuver);

            // ② 快速行动1：转变
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "ZHWM048_2_QuickTransform",
                RequireSourceVersionUnchanged = true,
                CardText = "快速行动1：转变。",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                Cost = 1,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.TransformCard,
                        Args = new Array<string> { "自身" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "支付1（不横置）：转变为正面 WM048（同一实例，标志与结附关系保留）。",
            });
        }
    }
}
