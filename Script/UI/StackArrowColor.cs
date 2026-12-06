using Godot;
using Script.Game.Entities;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-03·用户口径】堆叠箭头配色 —— **唯一真源**。
    ///
    /// 口径原话：「红方玩家打出的卡，激活效果箭头红色；蓝方玩家打出的卡，激活效果箭头蓝色。
    /// 特别地如果是地区效果需要取对象，**由哪个玩家做出选择，箭头就绘制成哪一方的颜色**」。
    ///
    /// 关键语义：箭头归属**"打出/发动并做出选择的那一方"**，不是"牌归谁"。
    ///  · 出牌 / 激活：打出的玩家（`StackEntry.ControllerId`，激活类由 `controllerOverride`
    ///    写成**发动者**——地区行动能力双方都能发动同一张地区卡，控制者是赢取者但发动者是别人）；
    ///  · 地区效果（地区卡不可能是谁"打出"的）：选目标窗由谁应答，就是谁的颜色。
    ///
    /// 🔴 服务端侧"选择者"的唯一推导是 `TurnManager.TriggerChooserSeat`，它同时决定
    /// ①选目标/选模式的 `ChoiceRequest.PlayerId`、②入堆叠的 `StackEntry.ControllerId`。
    /// 本类**只读** `ControllerId`，不另作推断 —— 两处各推一次就会出现
    /// "窗推给了蓝方、箭头却是红的"（旧实现正是如此：一半回退 `ControllerId`、一半回退 `OwnerPlayerId`）。
    /// </summary>
    public static class StackArrowColor
    {
        /// <summary>
        /// 箭头归属座位：`ControllerId`（服务端权威）→ `OwnerId` 兜底 → 0（未知）。
        /// 回退链只用于"老服务端没下发 ControllerId"（`StackManager.ApplySnapshot` 同一口径）。
        /// </summary>
        public static int SeatOf(StackEntry entry)
        {
            if (entry == null) return 0;
            if (entry.ControllerId > 0) return entry.ControllerId;
            if (entry.OwnerId > 0) return entry.OwnerId;
            return 0;
        }

        /// <summary>
        /// 座位 → 箭头色。座位1＝红方、座位2＝蓝方（与争夺区半区边框、合计条**同源色**
        /// `PlayerSide.ColorOf`）。
        /// <para>
        /// 其它（0＝未知：老服务端没下发 / 规则性条目没有归属）一律给
        /// <see cref="CardBadgeStyle.Neutral"/> **灰色**。旧实现 `ControllerId == 1 ? 红 : 蓝`
        /// 会把未知一律画成蓝色 ⇒ 被误当成"蓝方效果"（用户明确要求改成灰色以免混淆）。
        /// 注意不能直接用 `PlayerSide.ColorOf(0)`：它对非 1/2 返回的是暖金，仍属"某一方的识别色"。
        /// </para>
        /// </summary>
        public static Color ColorOf(StackEntry entry)
        {
            int seat = SeatOf(entry);
            if (seat == 1 || seat == 2) return PlayerSide.ColorOf(seat);
            return CardBadgeStyle.Neutral;
        }

        /// <summary>
        /// 【2026-11-05·DQ029】**单条箭头**的配色：`StackTargetRef.Seat`（这一条目标由谁做出选择）
        /// 优先，未标注才回落条目级 `ControllerId`。
        ///
        /// 为什么需要逐条：口径原话「如果是地区效果需要取对象，**由哪个玩家做出选择，箭头就绘制成哪一方的颜色**」。
        /// 一般效果只有一位选择者，条目级就够；但"由赢取者开始，**每位玩家各**从手中放置一张"（DQ029）
        /// 一根条目里有**两位**选择者——各人的手牌/目标都归各自选，用条目级颜色会把蓝方那次也画成红色。
        /// `Seat` 是服务端在**入堆叠时**随每条目标一起记录的（＝当时做选择的玩家），客户端不另行推断。
        /// </summary>
        public static Color ColorOf(StackEntry entry, Script.Game.Entities.StackTargetRef target)
        {
            int seat = target != null ? target.Seat : 0;
            if (seat == 1 || seat == 2) return PlayerSide.ColorOf(seat);
            return ColorOf(entry);
        }
    }
}
