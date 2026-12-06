using Script.Enums;
using Script.Net;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-04】"这张卡属于哪个座位"的唯一判定。
    ///
    /// 用途：牌库进出（抽牌 / 洗回）要决定"从哪一侧牌堆起飞 / 飞向哪一侧牌堆"。
    /// 为什么不能只看 `ZoneOwnerId`：那条字段的语义**按区域不同**——
    /// 手牌/牌库/墓地/资产/分数/秘社是"归属玩家"（1/2），而争夺区/附属/封印存的是地区 UID，
    /// 堆叠则是 -1。用它统一判断会把"争夺区的卡"判成不存在的座位 3/7/12。
    ///
    /// 取值顺序：`ZoneOwnerId`（手牌/牌库最准）→ `OwnerId`（卡的归属者）→ `ControllerId`（兜底）。
    /// 三者都不是 1/2 时返回 -1＝"无法归属"，调用方应放弃起飞（宁可瞬现，也不能从错误的牌堆飞出来）。
    /// </summary>
    public static class CardZoneSeat
    {
        public static int Of(ZoneCardRef c)
        {
            if (c == null) return -1;
            if (c.ZoneOwnerId == 1 || c.ZoneOwnerId == 2) return c.ZoneOwnerId;
            if (c.OwnerId == 1 || c.OwnerId == 2) return c.OwnerId;
            if (c.ControllerId == 1 || c.ControllerId == 2) return c.ControllerId;
            return -1;
        }

        /// <summary>
        /// 【2026-11-06·D1】**视觉座位**：这张卡画在桌子的哪半边。
        ///
        /// 与 <see cref="Of"/> 的区别不是口味问题，而是两个不同的问题：
        ///  · `Of` 回答"它属于谁的**牌堆**"（手牌/牌库/墓地/资产/分数/秘社按归属分桶）⇒ 归属者；
        ///  · 本方法回答"它画在**哪半边**" —— 争夺区/附属区里，卡的位置只由**控制者**决定
        ///    （`ArenaOl.SeatForAreaHalf` 用的就是 `EffectiveControllerId`，B-1 已定死这条口径）。
        ///
        /// 为什么必须分开：夺控（`ZoneManager.ChangeController`）**只改 `ControllerId`，`OwnerId` 不变**。
        /// 于是 `Of` 返回的还是原归属者 ⇒ 迁移规划器会认为"桶没变"、不产迁移，
        /// 而排版已经把卡搬到另一半边 ⇒ **卡瞬移，没有位移**。
        /// 这正是"对称区域移动"里唯一结构性的缺口，矩阵扩写时才暴露出来。
        ///
        /// 控制者缺省（0/-1）时回落 `Of`，与 `CardInstance.EffectiveControllerId`
        /// （`ControllerId &gt; 0 ? ControllerId : OwnerId`）同口径。
        /// </summary>
        public static int ForLayout(ZoneCardRef c)
        {
            if (c == null) return -1;

            // 只有这两个区的卡"画在哪半边"由控制者决定：争夺区按控制者分上下半边，
            // 地区附属（cat-1）跟着所在槽位的那半边平铺。其余区域都是"归属者的一侧"。
            if (c.Zone == CardZone.AreaZone || c.Zone == CardZone.AttachedZone)
            {
                if (c.ControllerId == 1 || c.ControllerId == 2) return c.ControllerId;
                return Of(c);   // 控制者未知 ⇒ 与 EffectiveControllerId 一样回落归属
            }
            return Of(c);
        }
    }
}
