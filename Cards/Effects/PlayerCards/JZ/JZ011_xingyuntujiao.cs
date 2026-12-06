using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ011 幸运兔脚 效果（附属，`Cost = 1`，装备／护身符）。
    /// 卡文：**结附于目标本方角色** 快速行动，牺牲幸运兔脚：受此结附的角色获得屏障直到本回合结束。预测1。
    ///
    /// · 结附目标 ＝ `TargetKind.Character` + `Friendly`（"目标**本方**角色"，卡文有"本方"就必须写）；
    /// · 激活窗口 ＝ `ActivateWindow = "快速"`：卡文"**快速**行动"⇒ **拥有优先权即可发动**
    ///   （可响应、可在对手的行动步骤发动）。
    ///   ⚠ **不能写 `"快速行动"`**：`EffectEngine` 的窗口门禁判的是 `ActivateWindow.Contains("行动")`
    ///   ⇒ 写"快速行动"会被降格成普通行动（限自己的行动步骤 + 堆叠为空），快速效果就此失效（JC117 踩过）。
    /// · 代价 ＝ `ActivateCondition = "牺牲本卡"`（入堆叠**之前**牺牲本附属，与 XQ007 圣水同款），不收费用；
    /// · `Gain{屏障, 1, 结附宿主}` 在结算时复核付代价前确定的宿主 UID 与版本；
    /// · `Predict{"1"}` 独立执行，宿主变版时也照常预测；
    /// · `Duration = "直到回合结束"`：`Gain` 的时效判定读 `Duration.Contains("回合结束")`，
    ///   缺了这句屏障会一直留着（到角色离场为止）。
    /// </summary>
    public static class JZ011_xingyuntujiao_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ011_xingyuntujiao", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附目标＝本方角色
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ011_1_SacrificeForBarrierAndPredict",
                CardText = "快速行动，牺牲幸运兔脚：受此结附的角色获得屏障直到本回合结束。预测1。",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速",              // "**快速**行动"（含"行动"字样会被降格，见文件头）
                ActivateCondition = "牺牲本卡",        // "牺牲幸运兔脚"＝牺牲本附属（入堆叠前付）
                LockAttachHostBeforeCost = true,
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "屏障", "1", "结附宿主" },   // "受此结附的角色"
                    },
                    new EffectAction
                    {
                        Verb = ActionVerb.Predict,
                        Args = new Array<string> { "1" },
                    },
                },
                Duration = "直到回合结束",
                FaqNote = "牺牲本卡作为发动代价（不收费用），拥有优先权即可发动；" +
                          "受结附的角色获得屏障直到本回合结束，随后预测1。",
            });
        }
    }
}
