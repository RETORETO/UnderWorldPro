using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ034 灵感 效果（事务卡，研究，圣贤，费用 1）。
    /// 卡文：**快速行动：抓一张牌。 手牌触发：当你从手牌弃掉灵感时，你可以支付1，若你如此做，抓一张牌。**
    /// 按弃牌前的手牌身份逐张判断，实际入墓后才收集。每张灵感分别支付、入栈和结算。
    ///
    /// ① 快速行动：抓一张牌
    ///  · 事务卡"打出即结算"＝`Timing = OnSorceryCast`；
    ///  · 「快速行动」＝`PlayTiming.Response`（有优先权即可打出，含响应窗口，C 档；见 `TurnManager.PlayCard`）。
    ///
    /// ② 手牌触发：从手牌弃掉本卡 → 可支付 1 → 抓一张
    ///  · 时机 `OnDiscard` ＋ `Scope = Graveyard` ＋ `EventCardMustBeSelf`（与 XQ010 同款三件套：
    ///    `OnDiscard` 是"任何卡被弃"都广播，缺 `EventCardMustBeSelf` 会让每次弃牌都引爆墓地里所有灵感）；
    ///  · 【P02·2026-11-13】**「你可以支付1」＝发动时的可选固定费用**（`OptionalPayCost = 1`，与 JC061/JC100
    ///    同一通道 `TurnManager.EnsureOptionalPayThenPushAsync`）：费用在**入堆叠之前**问、付，选否则**整条不入堆叠**。
    ///    旧实现把它写成动作链里的 `Pay{"1"}` ＋ `Draw{ThenDependent}` —— 那是"效果结算时再从兜里掏钱"，
    ///    与项目"发动代价在入堆叠之前付清、不可被响应"的口径不符（且响应窗口里能看到堆叠条目才扣费）。
    ///    卡文/FAQ 没有"支付发生在结算时"的表述，故按发动时代价改写。
    ///  · 「若你如此做，抓一张牌」：支付已由上方门禁保证 ⇒ 动作只剩 `Draw{"1"}`，**不再需要** `ThenDependent`
    ///    （未支付时根本不会入堆叠，谈不上"前段失败跳过后段"）。
    ///  · `Forced = false`：卡文"**你可以**"。
    /// </summary>
    public static class XQ034_linggan_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ034_linggan", Build);

        private static void Build(PlayerCardData data)
        {
            // ① 快速行动：抓一张牌
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ034_1_QuickDraw",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,     // "快速行动"
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "快速行动：抓一张牌（事务卡打出即结算，可在响应窗口打出）。",
            });

            // ② 手牌触发：从手牌被弃掉 → 可支付 1 → 抓一张
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ034_2_DrawOnDiscardFromHand",
                Timing = EffectTiming.OnDiscard,
                Scope = ZoneScope.Graveyard,     // 「结算时在墓地」（触发时的手牌身份由 SourceZoneAtTrigger=Hand 快照表达）
                EventCardMustBeSelf = true,      // 只认"弃掉的是灵感自己"
                Forced = false,                  // 卡文"你可以"
                OptionalPayCost = 1,             // 「你可以支付1」＝入堆叠前的可选固定费用（选否 ⇒ 整条不入堆叠）
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // 支付已由 `OptionalPayCost` 门禁在入堆叠前完成 ⇒ 结算只剩"若你如此做"的那半句。
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                FaqNote = "按弃牌前的手牌身份逐张判断，实际弃入墓地后，每张灵感均可分别支付1入栈，结算抓一张。不支付则该张不入栈。",
            });
        }
    }
}
