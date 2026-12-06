using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【LC015 莲月合一·持续】「**若江莲封印在其上，你所打出的法术牌和阴牌不需要支付费用，
    /// 也不需符合忠诚需求**」的**单一真相源**。
    ///
    /// 为什么不是一条普通 `ContinuousGrants`：本效果不改任何卡的属性/关键字，而是改变
    /// **"打出这张牌要付多少钱、要不要查忠诚"** 这条流程判定 ⇒ 只能落在打出的权威入口
    /// （`TurnManager.PlayCard`）上；做成授予表反而要再造一个"费用修正"通道。
    ///
    /// 与 `DeckTopInspectRule` / `EternalCardRule` 同款：**静态纯函数**，客户端/服务端同解。
    ///
    /// 两条判定：
    ///  ① **受益卡**：印刷**子类别**含 `法术` 或 `阴`（两者都是子类别，**不是** `CardCategory.Sorcery`）；
    ///  ② **授权源**：该玩家控制、**正面**、在场（争夺区/结附区/封印区）、印刷了
    ///     `StaticKind.FreeCastSpellAndShadow`，且其 `SealedCards` 里有**卡名完全等于**「江莲」的卡。
    ///
    /// ⚠ 「免付费」与「免忠诚」是**同一个前提**的两个后果，必须一起给/一起收
    /// （与 LC002④ 的「免付费但仍需忠诚」正好相反，别把两条口径搞混）。
    /// </summary>
    public static class SorceryFreeCastRule
    {
        /// <summary>受益卡判定：子类别含 `法术` 或 `阴`（读**印刷**模板，手牌/墓地也是这个口径）。</summary>
        public static bool IsBeneficiary(PlayerCardData tmpl)
        {
            if (tmpl?.SubCategories == null) return false;
            foreach (var sub in tmpl.SubCategories)
            {
                if (string.IsNullOrEmpty(sub)) continue;
                if (sub == "法术" || sub == "阴") return true;
            }
            return false;
        }

        /// <summary>
        /// 该玩家此刻打出这张牌是否「免付费 ＋ 免忠诚」。
        /// </summary>
        /// <param name="playerId">打出者（≤0 ⇒ false，fail-closed）。</param>
        /// <param name="tmpl">被打出的牌的**模板**（读印刷子类别）。</param>
        /// <param name="cm">卡管理器（枚举场上卡）。</param>
        public static bool IsFreeCast(int playerId, PlayerCardData tmpl, CardManager cm)
        {
            if (playerId <= 0 || tmpl == null || cm == null) return false;
            if (!IsBeneficiary(tmpl)) return false;
            return HasJiangLianSealed(playerId, cm);
        }

        /// <summary>该玩家是否控制着"其上封印了**江莲**"的莲月合一（正面、在场）。</summary>
        public static bool HasJiangLianSealed(int playerId, CardManager cm)
        {
            if (playerId <= 0 || cm == null) return false;
            foreach (var card in EnumerateOnField(cm))
            {
                if (card == null || card.ControllerId != playerId) continue;
                if (!HasPrintedFreeCastGrant(card)) continue;
                if (HasSealedNamed(card, "江莲")) return true;
            }
            return false;
        }

        /// <summary>该卡是否**印刷**了本授权（`StaticKind.FreeCastSpellAndShadow`）。</summary>
        public static bool HasPrintedFreeCastGrant(CardInstance card)
        {
            if (card == null) return false;
            // 暗藏者不提供持续规则（与其余 Static 判定同口径）
            if (card.IsCovert) return false;
            if (!IsOnField(card)) return false;

            foreach (var e in card.EffectiveEffects)
            {
                if (e?.StaticEffects == null) continue;
                foreach (var s in e.StaticEffects)
                    if (s != null && s.Kind == StaticKind.FreeCastSpellAndShadow) return true;
            }
            return false;
        }

        /// <summary>该卡的封印牌里是否有**卡名完全等于** <paramref name="name"/> 的卡（卡文「若**江莲**封印在其上」）。</summary>
        public static bool HasSealedNamed(CardInstance host, string name)
        {
            if (host?.SealedCards == null || string.IsNullOrEmpty(name)) return false;
            foreach (var sealedCard in host.SealedCards)
            {
                var t = sealedCard?.PlayerTemplate;
                if (t == null) continue;
                if (string.Equals(t.CardName, name, System.StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static System.Collections.Generic.IEnumerable<CardInstance> EnumerateOnField(CardManager cm)
        {
            foreach (var c in cm.GetAreaCards()) yield return c;
            var zm = cm.ZoneManagerRef;
            if (zm == null) yield break;
            foreach (var c in zm.GetZoneCards(CardZone.AttachedZone, 0)) yield return c;
        }

        private static bool IsOnField(CardInstance card)
        {
            var z = card.CurrentZone;
            return z == CardZone.AreaZone || z == CardZone.AttachedZone || z == CardZone.SealedZone;
        }
    }
}
