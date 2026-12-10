using System;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private bool RadioLive(string id) => _cards.Any(c => IsCard(c, id) && c.ControllerId == _seat && ActiveFieldCard(c));

        private bool RumorPayload(ZoneCardRef card) => card.GrantedKeywords?.Contains("传闻") == true ||
            Template(card) is { } data && (data.HasUnconditionalInherentKeyword("传闻") || RadioLive("WM095") &&
                data.SubCategories.Any(subtype => subtype is "梦境" or "梦魇" or "幽灵"));

        internal double RadioDiscard(string uid)
        {
            var card = Find(uid);
            if (card == null) return -50;
            if (IsCard(card, "WM066") && !RadioLive("WM066") || IsCard(card, "WM004") && !RadioLive("WM004")) return -100;
            if (!RumorPayload(card)) return -32 - Math.Max(0, Template(card)?.Cost ?? 0);
            return IsCard(card, "XQ041") ? LibraryBudget() > 1 && !DrawBlocked(_seat) ? 60 : 25
                : IsCard(card, "WM089") ? 45 : IsCard(card, "WM095") && RadioLive("WM095") ? 21
                : 25 - Math.Max(0, Template(card)?.Cost ?? 0) * 1.5;
        }

        private int NeededPower(string area)
        {
            int threshold = Prize(area).Threshold;
            if (threshold <= 0 || !Pending(area, CombatType.Power)) return 0;
            var (ours, theirs) = ClaimMarks(area);
            int diff = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            if (Claimable(area, theirs + Math.Max(0, -diff), ours) && diff < -2) return 0;
            return Math.Max(0, Math.Max(threshold, theirs + 1) - ours - diff);
        }

        internal double RadioTokenLanding(string area)
        {
            if (_archetype != "rumor-radio" || _snapshot.FirstPlayerId != _seat || _phase < CombatInvestigation || _phase > CombatPower)
                return 0;
            int need = NeededPower(area);
            if (need is <= 0 or > 5) return 0;
            return (need == 1 ? 28 : 8 + need * 2) + Prize(area).Score;
        }

        internal int RadioRevealReserve(Func<string, int?> quote)
        {
            if (_archetype != "rumor-radio" || _snapshot.TurnCount < 3 || _phase > ActionSecond || !RadioLive("WM095")) return 0;
            var anchor = _cards.FirstOrDefault(c => c.ControllerId == _seat && c.IsCovert && IsCard(c, "WM004"));
            if (anchor == null || !_cards.Any(c => c.ControllerId == _seat && c.Zone == CardZone.AreaZone && IsCard(c, "WM066"))) return 0;
            return Math.Max(0, quote?.Invoke(anchor.Uid) ?? Template(anchor)?.Cost ?? 0);
        }

        internal double RadioAnchorAbility(string sourceUid, string effectId, int spendable)
        {
            var anchor = Find(sourceUid);
            if (anchor == null) return 0;
            bool threatened = _stack.Any(e => IsEnemy(e) && AimsAt(e, sourceUid) &&
                (e.Impact.HasFlag(StackImpact.Removal) || e.Impact.HasFlag(StackImpact.Damage) && !PreventsDamage(anchor)));
            bool returning = _stack.Any(e => e.SourceUid == sourceUid && e.EffectId == "WM004_3_QuickDiscardReturnSelf");
            bool flickering = _stack.Any(e => e.SourceUid == sourceUid && e.EffectId == "WM004_2_QuickFlickerSelf");
            bool sealedCards = _cards.Any(c => c.Zone == CardZone.SealedZone && c.SealedByUid == sourceUid && c.OwnerId == _seat);
            bool payload = _cards.Any(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && RadioDiscard(c.Uid) > 0);
            bool useful = _snapshot.FirstPlayerId == _seat && _phase is CombatInvestigation or CombatStrength or CombatPower &&
                _snapshot.AreaCards.Any(c => c?.Uid != null && NeededPower(c.Uid) is > 0 and <= 5);
            if (effectId == "WM004_2_QuickFlickerSelf")
                return spendable >= 2 && !flickering && (threatened || returning && sealedCards && (!payload || !useful)) ? 103 : 0;
            if (returning || flickering) return 0;
            if (threatened && payload && spendable < 2) return 95;
            return spendable >= 2 && useful && payload && RadioLive("WM095") && RadioLive("WM066") ? 89 : 0;
        }

        internal double RumorHost(string uid, ZoneCardRef payload)
        {
            var host = Find(uid);
            if (host == null || !Character(host)) return -80;
            if (_archetype == "rumor-radio" && host.ControllerId == _seat && IsCard(host, "WM004")) return 85;
            double value = PurpleHost(host, payload);
            var incoming = _stack.Any(e => AimsAt(e, uid) && e.Impact.HasFlag(StackImpact.Removal));
            if (incoming && payload?.OwnerId == _seat) value += 14;
            if (_archetype == "black-purple-criminals" && IsCard(host, "CQ031") && host.ControllerId == _seat && RadioLive("WM060"))
                value += 14;
            return value;
        }
    }
}
