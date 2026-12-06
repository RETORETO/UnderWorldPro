using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ039 方碑徽记 效果（附属卡，子类别 徽章，费用 2，橙；结附于本方秘社）。
    /// 卡文：**结附于本方秘社　快速行动，横置：本回合中你下一张正面打出或翻面的【方碑序列】牌的所需费用减少 1。
    ///       快速行动2，横置：将你墓地中的目标角色牌置于你的牌库顶。**
    ///
    /// 实现：
    ///  · 前缀「结附于本方秘社」＝打出目标规则 `Council + Friendly`（结附秘社的附属进 `AttachedZone`）。
    ///  · 两个能力都是**附属卡自身的激活能力**（`AttachmentActivated`），「横置」＝横置**本卡** ⇒
    ///    `ActivateCondition = "横置本角色"`（引擎在该 token 上直接 `source.SetTapped(true)`，
    ///    对附属卡同样成立；横置后本回合不能再发第二个能力，与卡面一致）。
    ///  · ① 「快速行动**N**，横置」的 N 是**费用**（与 `AttachmentActivated` 的 `Cost` 字段一一对应；
    ///    项目既有口径见 JC033/JC032）。① 的 N 未写 ⇒ `Cost` 保持 0。
    ///  · ① 减费＝`Gain{"费用减少", …, "一次性"}`：`Args[2]` 过滤串 `组织:方碑序列`（`CostModFilter` 语法），
    ///    `Args[3]="一次性"` ＝"**下一张**"（消费一次即移除），`Args[4]="打出,现身"` ＝卡文
    ///    "正面打出**或翻面**"两条付费通道都享受。
    ///    ⚠ `Duration` 必须含"回合结束"——`Gain` 只在 `timed` 时才登记费用修正（否则该行直接被跳过）。
    ///  · ② 「快速行动**2**」⇒ `Cost = 2`。目标＝`Graveyard + Friendly` + `Filter="类别:角色"`
    ///    （"**你**墓地中的目标**角色牌**"）。动作 `MoveToZone{"目标","牌库顶","正面","自己"}`：
    ///    `Args[3]="自己"` ⇒ 放进**来源控制者**的牌库顶（墓地牌的拥有者未必＝本卡控制者）。
    ///    `MoveToZone` 本批新增 `"牌库顶"` 目的区分支（此前只有"牌库底"）。
    /// </summary>
    public static class XQ039_fangbeihuiji_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ039_fangbeihuiji", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Godot.Collections.Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Council, TargetRestriction.Friendly),
            };

            // ① 快速行动，横置：下一张【方碑序列】牌费用 -1
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ039_1_NextFangbeiCostMinusOne",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速行动",
                ActivateCondition = "横置本角色",     // 横置本卡（附属）
                Cost = 0,                             // 卡文未写数字 ⇒ 免费
                Forced = false,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "费用减少", "1", "组织:方碑序列", "一次性", "打出,现身" },
                    },
                },
                Duration = "直到回合结束",
                FaqNote = "本回合中你下一张正面打出**或**付费翻面的【方碑序列】牌费用减少 1（用掉即失效）。",
            });

            // ② 快速行动2，横置：墓地中的目标角色牌 → 你的牌库顶
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ039_2_GraveyardCharacterToDeckTop",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速行动",
                ActivateCondition = "横置本角色",
                Cost = 2,                             // 「快速行动**2**」的 2 是费用
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    Filter = "类别:角色",              // 只取角色牌
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },   // "你墓地"
                    NeedsSelection = true,
                },
                Actions = new Array<EffectAction>
                {
                    // 目标 → 牌库顶（"你的"＝来源控制者的牌库；Args[3]="自己"）
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "牌库顶", "正面", "自己" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "把你墓地中的一张角色牌放到你的牌库顶（支付 2 并横置本卡）。",
            });
        }
    }
}
