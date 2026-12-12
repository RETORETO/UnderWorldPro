using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JC
{
    /// <summary>
    /// JC115 备用资金 效果（附属卡，`SubCategories = ["资源"]`）。
    /// 卡文：快速行动，横置：你获得1。
    ///
    /// 实现（**P3·K19 临时费用池**，口径见 §7.4b A26）：
    ///  · 激活能力：`Timing = AttachmentActivated` + `ActivateWindow = "快速"`（卡文"快速行动"）
    ///    + `ActivateCondition = "横置本角色"`（本作惯例写法＝横置本卡自身作代价，见 JC012/JC003）；
    ///  · 动作 `GrantTemporaryMana{1}`：给控制者 **+1 点临时费用**——
    ///    **所有费用都是"无色费用"**，临时费用**支付时优先花费**，且**任意步骤结束时清除**
    ///    （六个步骤：先手/后手/预对抗/调查对抗/战斗对抗/势力对抗；清空点＝`TurnManager.EnterPhase` 每次阶段流转）。
    ///
    /// 【2026-10-30 用户口径·双击入口】UI 上**双击**附属 hover 面板里的 JC115 ⇒ 走
    /// `TurnManager.TryTapForTemporaryMana`（与"双击资产区卡横置取费"**完全同一条路径**）：
    /// 直接横置 + 产 1 点临时费用，**不入堆叠、不交移优先权** ⇒ 落实卡文 FAQ「能力不可被响应」。
    /// 本文件声明的 `AttachmentActivated` 效果仍是"能力本体"（数据真源），由
    /// `ActivateEligibility.GetTapTemporaryManaAmount` 识别为"横置后只产出临时费用"的卡。
    /// </summary>
    public static class JC115_beiyongzijin_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JC115_beiyongzijin", Build);

        private static void Build(PlayerCardData data)
        {
            // 【2026-09 整体复查·修复】卡文"**结附于本方秘社**"⇒ 声明打出目标大类（本方秘社）。
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC115_A_TapForTemporaryMana",
                CardText = "快速行动，横置：你获得1。",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速",                 // 卡文"快速行动"
                ActivateCondition = "横置本角色",         // 横置本卡自身作代价（既有惯例写法）
                Cost = 0,
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.GrantTemporaryMana, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "快速行动，横置本卡：获得 1 点临时费用（无色费用）；临时费用在支付时优先花费，"
                        + "在当前步骤结束时清除。响应期间获得的费用在堆叠清空后仍可于同一步骤使用。",
            });
        }
    }
}
