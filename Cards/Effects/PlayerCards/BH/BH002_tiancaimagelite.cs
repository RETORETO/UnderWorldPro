using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.BH
{
    /// <summary>
    /// BH002 天才玛格丽特（角色 / 人类·法师 / 帷幕守望 / 独有“玛格丽特” / 费用 5 / 蓝忠诚 4 / 调查 2 / 战力 2 / 势力 1 / 防御 2）。
    ///
    /// 卡文：**智谋　快速行动3，弃一张牌：若堆叠中的目标卡牌之印刷费用小于或等于你所弃的牌，则终止之。**
    ///
    /// 落地十问要点：
    ///  · ①「智谋」＝ 无条件持续关键字声明（`BH002_1a_ZhiMouKeyword`）＋ `KeywordEffects.ZhiMou()`（`BH002_1b_ZhiMou`），
    ///    与 BH001/BH007 同构，防双触；
    ///  · ②「快速行动3，弃一张牌：若堆叠中的目标卡牌之印刷费用小于或等于你所弃的牌，则终止之。」：
    ///      - `CharacterActivated` ＋ `Scope = ZoneScope.AreaZone` ＋ `ActivateWindow = "快速"` ＋ `Cost = 3`；
    ///      - 代价 `CardCost{FromZone = "手牌", Count = 1, Mandatory = true, AsDiscard = true}`：
    ///        入堆叠前支付（无手牌不可发动），走 `TurnManager.DiscardCards` 唯一出口并写入 `ActivationCardPayment.PrintedCost`；
    ///      - 目标 `TargetKind.StackCard` ＋ `NeedsSelection = true` ＋ `CanTargetSelf = true`（仅命中堆叠中实体卡牌）；
    ///      - 条件写在 `Condition.BranchPredicate = "TargetCostAtMostPaidCard"`（`Predicate = "Always"`）：
    ///        发动门禁与资格查询在支付代价前执行，不得提前读取 `_currentCardPayment`；结算时按已锁定的
    ///        目标印刷费用与所弃牌印刷费用比对，满足则执行 `TerminateStackPlay{"目标"}`，否则目标照常留栈结算。
    /// </summary>
    public static class BH002_tiancaimagelite_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("BH002_tiancaimagelite", Build);

        private static void Build(PlayerCardData data)
        {
            // ①-a 智谋（固有关键字声明）
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH002_1a_ZhiMouKeyword",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：智谋（调查对抗获胜后在本地区放置一个本方势力标志）",
                Duration = "常驻",
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "智谋", Amount = 1 },
                },
                CardText = "智谋",
                FaqNote = "固有智谋关键字声明；触发本体由 BH002_1b_ZhiMou 承担，`TriggerRegistry` 不重复合成。",
            });

            // ①-b 智谋（调查对抗获胜触发本体）
            var zhiMou = KeywordEffects.ZhiMou();
            zhiMou.EffectId = "BH002_1b_ZhiMou";
            data.EffectDataList.Add(zhiMou);

            // ② 快速行动3，弃一张牌：若堆叠中的目标卡牌之印刷费用小于或等于你所弃的牌，则终止之
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "BH002_2_QuickDiscardCounterByCost",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.AreaZone,
                ActivateWindow = "快速",
                Cost = 3,
                Forced = false,
                CardCost = new CardCostSpec
                {
                    FromZone = "手牌",
                    Count = 1,
                    Mandatory = true,
                    AsDiscard = true,
                },
                Condition = new EffectCondition
                {
                    Predicate = "Always",
                    BranchPredicate = "TargetCostAtMostPaidCard",
                },
                Target = new TargetSpec
                {
                    Kind = TargetKind.StackCard,
                    NeedsSelection = true,
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.TerminateStackPlay,
                        Args = new Array<string> { "目标" },
                    },
                },
                Duration = "瞬时",
                CardText = "快速行动3，弃一张牌：若堆叠中的目标卡牌之印刷费用小于或等于你所弃的牌，则终止之。",
                FaqNote = "支付 3 点费用并从手牌弃置 1 张牌（发动代价，无手牌或堆叠无实体卡牌时不可发动）；"
                        + "结算时比较目标牌与所弃牌的印刷费用，目标印刷费用 <= 所弃牌印刷费用则终止之，否则不终止。",
            });
        }
    }
}
