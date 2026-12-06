using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ004 传送门 效果（附属，`Cost = 1`，法器／空间）。
    /// 卡文：**结附于目标地区** 行动，横置：选择**本地区**的目标本方角色或本方暗藏者，将其移动到**另一个地区**。
    ///
    /// · 结附目标 ＝ `TargetRule.Make(TargetKind.Area)`（"结附于目标地区"，与 JZ075 同款）；
    /// · 激活 ＝ `AttachmentActivated` + `ActivateWindow="行动"`（卡文"行动"⇒ 自己的行动步骤、堆叠为空）
    ///   + `ActivateCondition="横置本角色"`（横置**本附属**）；
    ///   ⚠ 卡文没写"行动N"⇒ 不写 `Cost`（缺省 0）；横置是**代价**，不是费用。
    /// · 目标 ＝ "目标本方角色**或**本方暗藏者"：暗藏者是翻面的角色卡，`MapInstanceToTargetKind`
    ///   会把 `IsCovert` 映射成 `TargetKind.Covert` ⇒ 必须用 `KindAlt`（大类 OR 的唯一表达），
    ///   写 `Kind=Character` 单条会把本方暗藏者整批挡在候选之外。
    ///   "**本地区**"＝`TargetSpec.IsLocalZone`（判据读**来源卡**的 `ZoneDetailId`＝所结附地区）。
    /// · "**另一个**地区"＝`NeedsAreaTarget` + `AreaTargetExcludesCardArea`
    ///   （目标地区不能是该角色当前所在地区；与 JC117 同款语义，见其 FAQ"不能原地移动"）。
    /// · 动作 ＝ `Move{"目标"}`：落点取本次结算的 `targetAreaId`（既有机动语义，走 `ZoneManager.MoveToArea`，
    ///   照常触发进场/移动时机）。
    /// </summary>
    public static class JZ004_chuansongmen_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ004_chuansongmen", Build);

        private static void Build(PlayerCardData data)
        {
            // 结附目标＝任意地区
            data.TargetRules = new Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Area),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ004_1_MoveLocalFriendlyToAnotherArea",
                CardText = "结附于目标地区 行动，横置：选择本地区的目标本方角色或本方暗藏者，将其移动到另一个地区。",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",      // "横置"＝横置本附属自身
                Forced = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    KindAlt = TargetKind.Covert,       // "角色**或**暗藏者"
                    NeedsSelection = true,
                    Restrictions = new Array<TargetRestriction>
                    {
                        TargetRestriction.Friendly,    // "本方"
                        TargetRestriction.LocalZone,   // "本地区"＝所结附地区
                    },
                },
                NeedsAreaTarget = true,                // 另需选定"目标地区"
                AreaTargetExcludesCardArea = true,     // "**另一个**地区"：不能原地移动
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Move, Args = new Array<string> { "目标" } },   // 落点＝targetAreaId
                },
                Duration = "瞬时",
                FaqNote = "只能在行动阶段、自己的行动步骤、堆叠为空时发动；横置本附属为代价（不收费用）。" +
                          "只能选**本附属所在地区**的本方角色/暗藏者，且目标地区必须是**另一个**地区（不能原地移动）。",
            });
        }
    }
}
