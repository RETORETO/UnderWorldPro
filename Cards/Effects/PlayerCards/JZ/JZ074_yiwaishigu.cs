using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.JZ
{
    /// <summary>
    /// JZ074 意外事故 效果（事务卡 / 突发状况，费用 1，颜色 中立）。
    /// 卡文：**快速行动：遏制1。抓一张牌。**
    /// FAQ：◆即使对方玩家在地区上没有势力标志可被移除，玩家也可以打出意外事故，仅仅是为了抓一张牌。
    ///
    /// 实现（零新原语）：
    ///  · 「快速行动」＝`OnSorceryCast` ＋ `PlayTiming.Response`；
    ///  · 「遏制1」＝`Curb{"1","对手"}`（`CurbRule` 唯一实现：先移除对手 1 个势力标志，
    ///    标志不足则改由对手牺牲一个角色）；
    ///  · 「抓一张牌」＝`Draw`，**不设 `ThenDependent`**：两条动作彼此独立，
    ///    遏制那边即使"无可移除/无可牺牲"也不该截断抓牌（这正是 FAQ 明写的
    ///    "仅仅是为了抓一张牌"）。
    /// </summary>
    public static class JZ074_yiwaishigu_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("JZ074_yiwaishigu", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "JZ074_1_Curb1ThenDraw",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Forced = true,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Curb,
                        Args = new Array<string> { "1", "对手" },
                    },
                    new EffectAction { Verb = ActionVerb.Draw },
                },
                Duration = "瞬时",
                CardText = "快速行动：遏制1。抓一张牌。",
                FaqNote = "两段独立：对手既无势力标志、又无可牺牲角色时，遏制那段什么都不发生，**抓牌照常**。",
            });
        }
    }
}
