using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Cards.Effects.PlayerCards.WM
{
    /// <summary>
    /// WM004 相位转化师（角色 / 人类·法师 / 帷幕守望 / 费用 4 / 调查1 / 战力0 / 防御2）。
    ///
    /// 卡文：
    ///   隐秘：在本次隐秘对抗后，若你的资产区具有【黄黄黄】，你可以令目标本方角色闪烁。
    ///   快速行动2：闪烁。
    ///   快速行动，弃一张牌：将相位转化师移回其拥有者手上。
    ///
    /// 落地十问要点：
    ///  · 第 1 问（主体）＝角色（`CategoryFlag=1`），生效区默认争夺区，故三条效果都不写 `Scope`。
    ///  · 第 3 问（时机）：
    ///    ① 「在**本次**隐秘对抗后」＝ `OnSecretDuelEnded`。它的门禁**由引擎内建**
    ///      （收集侧只扫本次两张展示牌 `TriggerContext.SecretDuelShown`，并豁免生效区判定），
    ///      卡侧既不写"是否参与"，也不用"赢了"类谓词——该时机**含平手**。
    ///    ② / ③ 「快速行动N」＝ `CharacterActivated` ＋ `ActivateWindow="快速"`（有优先权即可发动，含响应窗口）。
    ///  · 第 4 问（目标）：
    ///    ① 「目标**本方**角色」＝ `Kind=Character` ＋ `Restrictions=[Friendly]` ＋ `NeedsSelection`；
    ///      卡文没写"另一个" ⇒ `CanTargetSelf=true`（与本卡自身闪烁不冲突）。
    ///    ② 「闪烁」（无目标）＝ `Target=None`，`Flicker` 在目标为空时取来源卡自身
    ///      （`EffectEngine` 的 `case ActionVerb.Flicker`：`target ?? source`）。
    ///    ③ 「将相位转化师移回其拥有者手上」＝ 对象固定为本卡 ⇒ `MoveToZone{"自身","手牌"}`
    ///      （"手牌"去向经 `MoveCardToHand(inst, inst.OwnerId)`，归属是**拥有者**，被夺控也回原主）。
    ///  · 第 5 问（费用）：② 的「2」＝ `Cost=2`（快速行动的费用通道）；
    ///    ③ 「弃一张牌」＝ `CardCost{FromZone="手牌", Count=1, AsDiscard=true}`——**发动代价**，
    ///      入堆叠前付清、不可被响应；弃牌走 `TurnManager.DiscardCards` 唯一出口（会广播 `OnDiscard`）。
    ///      ⚠ 不用 `Discard` 动作：那是结算内动作，与"付不出就不能发动"不是一回事。
    ///  · 第 6 问（强制/可选）：① 卡文写「你可以」⇒ 保持 `Forced` 缺省 `false`（触发排序窗可放弃）；
    ///    ② ③ 没有"可以"，发动即执行。
    ///  · 第 7 问（原子性）：三条各是**一条** `EffectData`、单一动作，不涉及原子锁。
    ///  · 第 8 问（取值时点）：① 的资产区条件写在 `Condition.Predicate`（结算时按当时资产区重判）；
    ///    闪烁本身会令角色经历"暗藏→现身"，其上附属被消灭、标记被重置（见 JZ005 闪烁定义卡）。
    /// </summary>
    public static class WM004_xiangweizhuanhuashi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("WM004_xiangweizhuanhuashi", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 隐秘：在本次隐秘对抗后，若你的资产区具有【黄黄黄】，你可以令目标本方角色闪烁
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM004_1_FlickerAfterDuelIfYellow3",
                CardText = "在本次隐秘对抗后，若你的资产区具有【黄黄黄】，你可以令目标本方角色闪烁。",
                Timing = EffectTiming.OnSecretDuelEnded,
                Condition = new EffectCondition
                {
                    // 「资产区具有【黄黄黄】」＝资产区黄色忠诚 ≥ 3（与 JZ026 同一判据、同一参数语法）
                    Predicate = "AssetLoyaltyAtLeast",
                    Param = "颜色:黄,3",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    Restrictions = new Array<TargetRestriction> { TargetRestriction.Friendly },
                    NeedsSelection = true,
                    CanTargetSelf = true,           // 卡文没写"另一个"
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Flicker },
                },
                Duration = "瞬时",
                FaqNote = "只有本卡作为展示牌参与了本次隐秘对抗才会触发（平手也算「本次对抗后」）；"
                        + "资产区黄色图标不足 3 个时整条不触发。闪烁只对正面角色生效。",
            });

            // ② 快速行动2：闪烁（自身）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM004_2_QuickFlickerSelf",
                RequireSourceVersionUnchanged = true,
                CardText = "快速行动2：闪烁。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                Cost = 2,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 无目标 ⇒ `Flicker` 取来源卡自身
                    new EffectAction { Verb = ActionVerb.Flicker },
                },
                Duration = "瞬时",
                FaqNote = "支付 2 点费用，令相位转化师潜伏后立刻现身（净结果仍是正面角色，"
                        + "期间其上附属被消灭、标记与临时授予重置，横置保留）。",
            });

            // ③ 快速行动，弃一张牌：将相位转化师移回其拥有者手上
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "WM004_3_QuickDiscardReturnSelf",
                RequireSourceVersionUnchanged = true,
                CardText = "快速行动，弃一张牌：将相位转化师移回其拥有者手上。",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                // 「弃一张牌」＝发动代价（入堆叠前付清）：手牌任选一张弃置，没有手牌则**不能发动**
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌",
                    Count = 1,
                    Mandatory = true,
                    AsDiscard = true,                 // 走 DiscardCards 唯一出口（广播 OnDiscard）
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.MoveToZone,
                        Args = new Array<string> { "自身", "手牌" },
                    },
                },
                Duration = "瞬时",
                FaqNote = "没有手牌时这张能力无法发动（代价付不出）。回到**拥有者**手里，被夺控过也回原主。",
            });
        }
    }
}
