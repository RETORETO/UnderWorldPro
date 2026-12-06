using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM011 亚太区投资部主管（角色 / 人类·雇员 / 猎魔人 / 费用 1 / 紫1 / 战力0 / 防御1）。
    ///
    /// 卡文：迟缓 快速行动，横置：你获得1。
    ///
    /// 落地十问要点：
    ///  · 第 1 问（主体）＝角色，生效区默认争夺区。
    ///  · 第 2 问（关键词）：「迟缓」＝`KeywordEffects.Slow()`（进场即横置，判定收口在
    ///    `SlowKeywordRule.ShouldEnterTapped`，由 `ZoneManager.MoveToArea` 唯一进场出口调用）。
    ///  · 第 3 问（时机）：「快速行动」＝角色激活能力 `CharacterActivated` ＋ `ActivateWindow = "快速"`
    ///    （有优先权即可发动，含响应窗口）。
    ///  · 第 5 问（费用）：「横置」是**发动代价**（不是结算动作）⇒ `ActivateCondition = "横置本角色"`，
    ///    已横置时该能力不可发动（`Cost` 缺省 0）。
    ///  · 第 4/6/7 问：无目标、无"可以"、单一动作。
    ///  · 第 8 问（取值时点）：「你获得1」＝`GrantTemporaryMana{1}`：**1 点临时费用**（无色），
    ///    支付时优先花费，任意步骤结束时清除（用户 2026-09 §7.4b A26 口径，与 JC115 同一通道）。
    ///    ⚠ 不要写成 `Gain`（那是属性/图标通道）或 `PlaceCounter`（那是卡上标志）。
    /// </summary>
    public static class WM011_yataiqutouzibuzhuguan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM011_yataiqutouzibuzhuguan", Build);

        private static void Build(PlayerCardData data)
        {
            // 「迟缓」＝持续关键字：该角色横置进场
            var slow = KeywordEffects.Slow();
            slow.EffectId = "WM011_1_Slow";
            slow.CardText = "迟缓";
            data.EffectDataList.Add(slow);

            // 快速行动，横置：你获得1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM011_2_TapForTemporaryMana",
                CardText = "快速行动，横置：你获得1。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",                 // 卡文"快速行动"
                ActivateCondition = "横置本角色",         // 横置本卡自身作代价
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.GrantTemporaryMana,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "横置本卡：获得 1 点临时费用（无色）；临时费用支付时优先花费，并在任意步骤结束时清除。",
            });
        }
    }
}
