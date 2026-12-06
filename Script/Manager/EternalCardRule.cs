using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【LC015 莲月合一·关键词「永恒」】的**单一真相源**。
    ///
    /// 卡文 / FAQ：「莲月合一的永恒关键词代表若此卡**已置入场中**，**不会因任何能力置入墓地**
    /// （但此卡在**堆叠中**可被抹除现实指定）」。
    ///
    /// 语义＝**替代式**（把"将进墓地"这一事件替换为"留在原处"），不是触发式
    /// ⇒ 不广播 `OnCardDied`、不改控制者、不重置任何状态、**不产生任何日志以外的副作用**。
    ///
    /// 死亡入口须在广播前检查，直接移墓在进墓地入口检查。独有复数触发的规则性牺牲照常进墓地。
    ///
    /// 与 `DeckTopInspectRule` / `CovertInspectRule` 同款：判定实现为**静态纯函数**（读卡面印刷规则 ＋ 实例态），
    /// 不依赖 `EffectEngine` 实例 ⇒ 单机 / 联机客户端 / 服务端同解。
    /// </summary>
    public static class EternalCardRule
    {
        /// <summary>
        /// 该卡此刻是否受「永恒」保护（＝**已置入场中**且印刷了永恒）。
        /// 卡在堆叠/手牌/墓地/牌库时**不受保护**（FAQ：堆叠中可被「抹除现实」指定）。
        /// </summary>
        public static bool IsProtectedFromGraveyard(CardInstance card)
        {
            if (card == null) return false;
            if (!IsOnField(card)) return false;      // 「已置入场中」才生效
            return HasEternal(card);
        }

        /// <summary>该卡是否**印刷**了「永恒」（`StaticKind.Eternal`）。</summary>
        public static bool HasEternal(CardInstance card)
        {
            if (card == null) return false;
            // 【用户口径·2026-09】背面朝上的卡（暗藏者）**不提供**持续/静止规则
            // （与 `DeckTopInspectRule.HasPrintedOwnDeckTopInspect` / `RegisterPersistent` 的暗藏门禁同口径）。
            if (card.IsCovert) return false;
            if (!IsOnField(card)) return false;

            foreach (var e in card.EffectiveEffects)
            {
                if (e?.StaticEffects == null) continue;
                foreach (var s in e.StaticEffects)
                    if (s != null && s.Kind == StaticKind.Eternal) return true;
            }
            return false;
        }

        /// <summary>「已置入场中」＝争夺区 / 结附区 / 封印区（封印仍是"在场"，不是墓地）。</summary>
        private static bool IsOnField(CardInstance card)
        {
            var z = card.CurrentZone;
            return z == CardZone.AreaZone || z == CardZone.AttachedZone || z == CardZone.SealedZone;
        }
    }
}
