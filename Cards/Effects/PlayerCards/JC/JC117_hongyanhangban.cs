using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JC
{
    /// <summary>
    /// JC117 红眼航班 效果（附属 / 结附于本方秘社）。
    /// 卡文：结附于本方秘社 快速行动1，横置：将目标本方角色移动到目标地区。该能力只能在行动阶段发动。
    /// FAQ：◆若对方的卡牌或能力对指定目标角色有位置要求，你可以**响应**发动红眼航班把该角色移到其他地区使其目标不合法；
    ///      ◆移动时**必须进入另一个地区**，不能选择他正位于的那个地区（**不能原地移动**）。
    ///
    /// 实现（**K15 扩展：激活能力的"目标地区"**）：
    ///  · 打出目标＝本方秘社（`TargetRules = Council + Friendly`）；
    ///  · 激活能力：**`ActivateWindow = "快速"` ＋ `OnlyPhases = "行动阶段"`**（`B-JC117-1`，2026-10-30 用户实测）：
    ///    卡文是"**快速行动1**"，语义＝**拥有优先权即可发动**（可响应、可在对手的行动步骤发动），
    ///    "该能力只能在行动阶段发动"是**阶段白名单**（先手/后手行动步骤）——两者是两件事：
    ///    前者由 `ActivateWindow` 管（"行动"＝限定**自己**的行动步骤 + 堆叠为空，实测导致"对手行动阶段用不了"），
    ///    后者由 `PhaseGateRule` 按 `OnlyPhases` 判。故窗口必须写"快速"，否则快速效果被降格成普通行动。
    ///  · `Cost = 1`（"快速行动1"）、`ActivateCondition = "横置本角色"`（横置此附属＝它的费用/代价）；
    ///  · **双目标表达**：`Target` ＝ 目标**本方角色**；`NeedsAreaTarget = true` ＝ 另需选定一个**目标地区**
    ///    （入堆叠时锁定，随 `StackEntry.TargetAreaId` 下发）；`AreaTargetExcludesCardArea = true` ＝
    ///    **不能原地移动**（FAQ：目标地区不能是该角色当前所在地区）；
    ///  · 动作＝`Move{"目标"}`：落点取本次结算的 `targetAreaId`（既有机动语义）。
    /// </summary>
    public static class JC117_hongyanhangban_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JC117_hongyanhangban", Build);

        private static void Build(PlayerCardData data)
        {
            // 打出目标＝本方秘社（"结附于本方秘社"）
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JC117_1_MoveFriendlyToTargetArea",
                CardText = "快速行动1，横置：将目标本方角色移动到目标地区。该能力只能在行动阶段发动。",
                Timing = EffectTiming.AttachmentActivated,
                // 【B-JC117-1·2026-10-30 用户实测】卡文"**快速**行动1" ⇒ 窗口＝快速（拥有优先权即可发动）：
                // 可响应、可在**对手的行动步骤**发动。此前误写 "行动"（＝自己行动步骤 + 堆叠为空 + 行动权），
                // 实测表现为"不是对手行动阶段无法使用移动角色的效果"。
                ActivateWindow = "快速",
                // 卡文末句"**该能力只能在行动阶段发动**"再显式声明一次**阶段白名单**（`EffectData.OnlyPhases`）：
                // 白名单由 `PhaseGateRule` 统一判定（`ActivateEligibility` 高亮/候选 + `EffectEngine.ActivateAbility`
                // 权威门禁都消费）⇒ 两层一致，且卡文规则有了独立的、可单测的落点。
                // 注意：白名单是"**行动阶段**"（先手/后手两个行动步骤都算），**不区分是谁的**行动步骤。
                OnlyPhases = "行动阶段",                         // = ActionFirst | ActionSecond
                Cost = 1,                                      // "快速行动1"
                ActivateCondition = "横置本角色",               // 横置此附属
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },   // "目标本方角色"
                },
                NeedsAreaTarget = true,                        // 另需选定"目标地区"
                AreaTargetExcludesCardArea = true,              // FAQ：不能原地移动
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Move, Args = new Array<string> { "目标" } },   // 落点＝targetAreaId
                },
                Duration = "瞬时",
                FaqNote = "**快速**行动阶段发动（拥有优先权即可，可在对手的行动步骤响应）：横置本附属并支付 1 费"
                        + " → 把本方一个角色移到**另一个**地区（不能选择他当前所在地区）。"
                        + "阶段限制只有一条：**只能在行动阶段（先手/后手两个行动步骤）发动**，其它阶段一律不可发动。"
                        + "\n【⑥-2 清单①：锁了谁】入堆叠时锁定**被移动角色**的版本号（`StackEntry.TargetVersionId`）"
                        + "＋**来源附属**的版本号；锁定点之后任一张版本号变动（翻面、换控制者、换类别、附属被消灭）"
                        + "⇒ 本次移动不结算（判『身份变了』，不是判目标丢失）。"
                        + "\n【⑥-2 清单②：合法性中途变了怎么办】结算前照常复检敌我与目标地区合法性（`TargetValidity`/`GetLegalAreaTargets`）："
                        + "目标不再是本方角色 ⇒ `Illegal` 不结算；**获得屏障不刷版本号，故屏障本身不作废本次移动**"
                        + "（屏障只在『被敌方卡牌指定为目标』的候选侧生效，见判据⑥-2 警示）。",
            });
        }
    }
}
