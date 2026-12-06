using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ007 圣水 效果（附属卡，子类别 装备/物品，费用 1，蓝；结附于目标本方角色）。
    /// 卡文：**结附于目标本方角色　快速行动，牺牲圣水：所有位于本地区，且具有魔法领域图标的角色，
    ///       其印刷防御力成为 1 直到回合结束。**
    /// FAQ：圣水的快速行动能力生效回合中，角色防御力**仍可被其他改变防御力的能力影响**
    ///      （如阿瓦隆隐士、阿瓦隆岛的迷雾）。
    ///
    /// 实现：
    ///  · 打出目标＝`Character + Friendly`（卡文"本方角色"）。
    ///  · 「快速行动」＝ `ActivateWindow = "快速行动"`（拥有优先权即可发动，堆叠开放时可响应插队）；
    ///    「牺牲圣水」＝ `ActivateCondition = "牺牲本卡"`（**入堆叠之前**支付的发动代价：本卡进墓地，
    ///    状态变更照常广播）。本批给 `ActivateCondition` 补了 `"牺牲本卡"` 这个别名——
    ///    它与既有的 `"牺牲本角色"` 走**同一段**逻辑（都是牺牲 `source` 自身），只是让附属卡的作者不必写"角色"。
    ///  · 群体：`MassMode = AllInArea`（本次结算地区＝来源所在地区，即**角色所结附的地区**；不设 `AllAreas`）。
    ///    牺牲后来源已进墓地（`ZoneDetailId` 被清空），故 `MassTargetPool` 本批补了"回落死亡地快照"的兜底，
    ///    否则集合会算成空 ⇒ 效果静默不生效。
    ///  · 筛选：`Kind = Character`（角色；暗藏者不算）＋ `Restrictions = [HasMagicDomainIcon]`（"具有魔法领域图标"）。
    ///    不加 `Friendly/Enemy` —— 卡文写"角色"，敌我双方都在内。
    ///  · 「印刷防御力**成为** 1」＝ `Gain{"印刷防御力","1"}`（走 `CardInstance.PrintedDefenseOverride`，
    ///    改的是**重算输入**而不是派生字段）；`Duration = "直到回合结束"` ⇒ 登记时效项，到期清覆盖回落模板值。
    ///    与 FAQ 一致："成为 1"之后仍会被其它 +N/-N 修正叠加（那是 7c 账本，与本次覆盖并行）。
    /// </summary>
    public static class XQ007_shengshui_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ007_shengshui", Build);

        private static void Build(PlayerCardData data)
        {
            data.TargetRules = new Godot.Collections.Array<TargetRule>
            {
                TargetRule.Make(TargetKind.Character, TargetRestriction.Friendly),
            };

            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ007_1_SacrificeSetPrintedDefenseOne",
                Timing = EffectTiming.AttachmentActivated,
                ActivateWindow = "快速行动",
                ActivateCondition = "牺牲本卡",       // 发动代价：牺牲圣水（入堆叠前）
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = false,           // 群体：不选单目标
                    MassMode = MassMode.AllInArea,    // 本地区所有符合条件的角色
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.HasMagicDomainIcon },
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Gain,
                        Args = new Array<string> { "印刷防御力", "1" },
                    },
                },
                // ⚠ 必须含"回合结束"：`Gain` 的时效判定读 `Duration.Contains("回合结束")`，
                // 否则 `PrintedDefenseOverride` 会一直留到该角色离场（"成为 1"变成永久）。
                Duration = "直到回合结束",
                FaqNote = "牺牲圣水：本地区所有具有魔法领域图标的角色，其印刷防御力成为 1 直到回合结束；"
                        + "期间仍可被其它改变防御力的效果影响（本卡离场不撤销该效果，时效到回合结束）。",
            });
        }
    }
}
