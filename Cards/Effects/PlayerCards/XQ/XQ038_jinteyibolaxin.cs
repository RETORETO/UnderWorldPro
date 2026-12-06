using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ038 金特·易卜拉欣 效果（角色，人类/学者，方碑序列，费用 3）。
    /// 卡文：**进场触发：将目标玩家牌库顶的三张牌置于其墓地。**
    ///       **行动2，横置，弃一张手牌：将你墓地中的目标角色牌置于你的手中。**
    ///
    /// ① 进场触发：
    ///  · 时机 ＝ `EnterTrigger`；目标 ＝ `Kind=Player`（+ `NeedsSelection`，K24：入堆叠前选定并锁定）。
    ///    按裁定「目标玩家」＝任意玩家（含自己）⇒ 不加 `Restrictions`。
    ///  · 动作 ＝ `MillTopToGraveyard{"3","目标玩家"}`（本批给该动词补了 `Args[1]`＝谁）。
    ///  · "置于**其**墓地"＝磨的是**那位玩家**的牌库、进那位玩家的墓地（不是发动者的）。
    ///
    /// ② 行动2，横置，弃一张手牌：
    ///  · 费用 ＝ `Cost = 2`（「行动**2**」的 2 是费用）；
    ///  · 代价 ＝ `ActivateCondition = "横置本角色"`（横置本卡）＋ **弃一张手牌**
    ///    （`CardCost{FromZone="手牌", Count=1}` + **`AsDiscard = true`**，本批新增：
    ///     走 `TurnManager.DiscardCards` 这一唯一弃牌出口 ⇒ 手牌→墓地并**广播 `OnDiscard`**，
    ///     与"置入墓地"不同——弃牌时机、"遏制X"计数都成立）。
    ///    代价在**入堆叠之前**付清（`PayCardCost` 在 `ActivateAbility` 内、入堆之前），手牌为空则不可发动。
    ///  · 目标 ＝ `Graveyard + Friendly + Filter="类别:角色"`（"**你**墓地中的目标**角色牌**"）；
    ///  · 去向 ＝ `MoveToZone{"目标","手牌","正面"}`（"置于**你的**手中"）。
    /// </summary>
    public static class XQ038_jinteyibolaxin_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ038_jinteyibolaxin", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 进场触发：目标玩家牌库顶三张 → 其墓地
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ038_1_MillThreeTargetPlayerOnEnter",
                Timing = EffectTiming.EnterTrigger,
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Player,
                    NeedsSelection = true,
                    // 不加 Restrictions：卡文只写"目标玩家"＝任意玩家（含自己）
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MillTopToGraveyard,
                        Args = new Array<string> { "3", "目标玩家" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "进场时指定一位玩家（任意，含自己），把**该玩家**牌库顶三张牌置入**该玩家**的墓地。",
            });

            // ② 行动2，横置，弃一张手牌：你墓地中的目标角色牌 → 你的手中
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ038_2_GraveyardCharacterToHand",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                ActivateCondition = "横置本角色",       // 横置本卡（另一半代价"弃一张手牌"见 CardCost）
                Cost = 2,                              // 「行动2」的 2 是费用
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Graveyard,
                    Filter = "类别:角色",               // 只取角色牌
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },   // "你墓地"
                    NeedsSelection = true,
                },
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌",
                    HostSelf = false,                  // 取来源控制者的手牌，不是"本卡封印的牌"
                    Count = 1,
                    Mandatory = true,                  // 弃不出手牌就不能发动
                    AsDiscard = true,                  // 弃（广播 OnDiscard），不是"置入墓地"
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "目标", "手牌", "正面" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "支付 2、横置本角色、弃一张手牌：把你墓地中的一张角色牌放回你的手牌。",
            });
        }
    }
}
