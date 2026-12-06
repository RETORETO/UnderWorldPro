using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ003 力场束缚 效果（事务卡，子类别 法术/空间，费用 2）。
    /// 卡文：**快速行动：横置目标角色。**
    ///
    /// 实现：
    ///  · `Timing = OnSorceryCast`（事务卡打出即结算）；
    ///  · `PlayTiming = Response`（卡文"快速行动"）——⚠ **不要**同时设 `LimitToActionPhaseOnly`：
    ///    那是"只能在行动阶段打出"，与"快速"矛盾（句式索引 §1.3 记录过 3 次同类事故）。
    ///  · 目标＝**目标角色**，卡文没写"本地区/本方/另一个" ⇒ **一律不筛**（用户口径 2026-10-29：
    ///    没写的限制不加），故 `Restrictions` 留空、`IsLocalZone=false`；
    ///    "横置目标角色"未排除自身以外的任何角色，但事务卡没有"自身"在场上，故 `CanTargetSelf` 保持缺省 false。
    /// </summary>
    public static class XQ003_lichangshufu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ003_lichangshufu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ003_1_TapCharacter",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,      // 快速行动
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Tap }
                },
                Duration = "瞬时",
                FaqNote = "快速行动：横置目标角色（不限地区、不限阵营）。",
            });
        }
    }
}
