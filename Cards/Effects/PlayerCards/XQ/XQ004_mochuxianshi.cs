using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Cards.Effects.PlayerCards.XQ
{
    /// <summary>
    /// XQ004 抹除现实 效果（事务卡 / 法术·命运，费用 4）。
    /// 卡文：快速行动：终止目标堆叠中的卡牌。（正面打出或翻面的牌都进入堆叠。将被终止的卡牌置于其拥有者的墓地
    ///       且不生效。）
    /// FAQ：◆抹除现实不可选择因能力置入场上的卡牌（如白骨仆人、癫狂的先知、温迪戈、盛夏王庭传令官）。
    ///
    /// 实现（用户 2026-11-04 三条口径）：
    ///  · **只能终止"卡的打出"**：目标大类＝`TargetKind.StackCard`，候选池＝`CardZone.Stack` 里的卡
    ///    （`TargetZonePool` 本批新增该区）。行动/触发产生的**效果型条目没有卡本体**，不在候选里 ⇒ 天然选不到；
    ///    FAQ 那些"因能力置入场"的卡**从不经堆叠**，同理天然不在候选里。
    ///  · **整个效果不结算**：动词 `TerminateStackPlay` 把该卡的**卡片型条目整条摘除**，
    ///    不是"目标丢失还能部分结算"。
    ///  · **打出事件仍算发生**：只摘条目、不回滚任何触发——已因"打出"入堆的其它效果照常结算。
    ///  · 被终止的卡**置于其拥有者的墓地**：`MoveCardToGraveyard`（区域移动，**不是死亡**，不广播死亡时机）。
    ///
    /// 交互通道（用户口径"以堆叠区内卡为对象采用 CAT2"）：堆叠区的卡场上没有 CardUI，
    /// `CardPickChannel.IsCat1` 对 `CardZone.Stack` 返回 false ⇒ 整单走**卡面选择窗**。
    /// </summary>
    public static class XQ004_mochuxianshi_Effects
    {
        public static void Register()
            => CardEffectFactory.Register("XQ004_mochuxianshi", Build);

        private static void Build(PlayerCardData data)
        {
            data.EffectDataList.Add(new EffectData
            {
                EffectId = "XQ004_A_TerminateStackPlay",
                Timing = EffectTiming.OnSorceryCast,   // 事务卡"打出即结算"
                PlayTiming = PlayTiming.Response,      // 卡文「快速行动」⇒ 响应档（可插队）
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.StackCard,
                    NeedsSelection = true,
                    // 判据㉕：卡文没写"其他" ⇒ 允许取自身（事务卡自身在结算前已出堆叠，实际取不到）
                    CanTargetSelf = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.TerminateStackPlay, Args = new Array<string> { "目标" } },
                },
                Duration = "瞬时",
                CardText = "终止目标堆叠中的卡牌。（正面打出或翻面的牌都进入堆叠。"
                         + "将被终止的卡牌置于其拥有者的墓地且不生效。）",
                FaqNote = "只能终止**卡的打出**：行动能力、触发效果在堆叠里没有实体卡，不能被它选为目标；"
                        + "因能力直接放置进场的卡从不经过堆叠，同样选不到。被终止的卡不结算任何效果，"
                        + "但它「被打出」这件事已经发生——因此触发的其它效果照常结算。",
            });
        }
    }
}
