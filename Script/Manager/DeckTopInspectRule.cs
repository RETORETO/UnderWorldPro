using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【LC001 西比尔①·持续可见性授权】的**单一真相源**。
    ///
    /// 卡文：「**持续：你可以随时检视你的牌库顶牌。**」
    ///
    /// 这是一条**不经过效果结算的查看通道**（"随时"＝任何时刻都能看，一次性 `Predict`/`Inspect`
    /// 表达不了），因此与 `CovertInspectRule`（JC057）同款：判定是**静态纯函数**，
    /// 读"卡面印刷规则 ＋ 实例态"，不依赖 `EffectEngine` 实例 ⇒ 单机 / 联机客户端 / 服务端同解。
    ///
    /// 可见性口径（用户 2026-11-08 口径："lc001 在场的时候，控制者鼠标悬浮在卡组可以查看顶卡 ui"）：
    ///  · 只看**自己的**牌库顶，且**只在西比尔类卡正面在争夺区时**成立（暗藏者不提供持续规则，与
    ///    `CovertInspectRule.HasPrintedLocalCovertInspect` 同一口径）；
    ///  · 牌库其余部分与对手牌库**仍然不可见**（信息隔离不变）；
    ///  · 不下发"牌库顺序"，只下发**顶那一张**的身份（`SnapshotFilter.ForPlayer` 按座位填
    ///    `GameSnapshot.DeckTopReveal`）。
    /// </summary>
    public static class DeckTopInspectRule
    {
        /// <summary>
        /// 该玩家此刻是否可以检视**自己牌库顶**（＝控制着至少一张正面在场上、印刷了本授权的卡）。
        /// </summary>
        /// <param name="playerId">查看者（≤0 ⇒ 不可，fail-closed）。</param>
        /// <param name="cm">卡管理器（枚举场上卡）。</param>
        public static bool CanInspectOwnDeckTop(int playerId, CardManager cm)
        {
            if (playerId <= 0 || cm == null) return false;
            foreach (var card in cm.GetAreaCards())
            {
                if (card == null || card.ControllerId != playerId) continue;
                if (HasPrintedOwnDeckTopInspect(card)) return true;
            }
            // 附属类来源兜底（理论上西比尔是角色；与 JC057 的兜底同款，覆盖"结附在角色上的同款声明"）
            var zm = cm.ZoneManagerRef;
            if (zm != null)
            {
                foreach (var card in zm.GetZoneCards(CardZone.AttachedZone, 0))
                {
                    if (card == null || card.ControllerId != playerId) continue;
                    if (HasPrintedOwnDeckTopInspect(card)) return true;
                }
            }
            return false;
        }

        /// <summary>该卡是否**印刷**了「随时检视你的牌库顶牌」（`StaticKind.AllowInspectOwnDeckTop`）。</summary>
        public static bool HasPrintedOwnDeckTopInspect(CardInstance card)
        {
            if (card == null) return false;
            // 【S09·J08】与 JC057 同款：印刷文本视作空白 ⇒ 失去这条授权（`ApplyTextBlank` 只注销持续效果，
            // `EffectiveEffects` 不变，故必须在"读印刷规则"这一层显式判）。
            if (card.TextBlanked) return false;
            // 【用户口径·2026-09】背面朝上的卡（暗藏者）**不提供**持续/静止规则 ⇒ 授权失效
            // （与 `RegisterPersistent` 的暗藏门禁同口径；本判定读印刷规则，故必须在此单独判一次）。
            if (card.IsCovert) return false;
            if (card.CurrentZone != CardZone.AreaZone && card.CurrentZone != CardZone.AttachedZone) return false;

            var effects = card.EffectiveEffectView;
            if (effects == null) return false;
            for (int i = 0; i < effects.Count; i++)
            {
                var e = effects[i];
                if (e?.StaticEffects == null) continue;
                foreach (var s in e.StaticEffects)
                    if (s != null && s.Kind == StaticKind.AllowInspectOwnDeckTop) return true;
            }
            return false;
        }
    }
}
