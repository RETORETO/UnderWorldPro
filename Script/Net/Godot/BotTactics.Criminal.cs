using System;
using System.Linq;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private bool SebastianReady => _cards.Any(c => IsCard(c, "BQ082") &&
            (c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat || c.Zone == CardZone.AreaZone && c.ControllerId == _seat));

        internal static bool SebastianTarget(ZoneCardRef card) =>
            Template(card) is { } template && template.CategoryFlag.HasFlag(CardCategory.Character) &&
            (card._removedSubCategories.Existing?.Contains("学者") == true ||
             card._subCategories.Existing?.Contains("学者") != true && !template.SubCategories.Contains("学者"));

        private static bool CriminalRevivalPayload(ZoneCardRef card) =>
            IsCard(card, "WM060") || IsCard(card, "BQ086") || IsCard(card, "BQ087") ||
            IsCard(card, "CQ031") || IsCard(card, "CQ032") || Template(card) is { Cost: >= 5 } template &&
                template.CategoryFlag.HasFlag(CardCategory.Character);

        private double CriminalPayment(ZoneCardRef card)
        {
            var data = Template(card);
            if (data == null || card.Zone != CardZone.Hand) return double.PositiveInfinity;
            if (SebastianTarget(card) && CriminalRevivalPayload(card) && SebastianReady && !_snapshot.GraveyardLocked) return -9;
            bool duplicates = _cards.Count(other => other.Zone == CardZone.Hand && other.ZoneOwnerId == _seat &&
                other.TemplateUid == card.TemplateUid) > 1;
            return 4 + Math.Max(0, data.Investigation + data.Strength + data.Power) +
                (IsCard(card, "BQ082") || IsCard(card, "WM063") ? 9 : 0) - (duplicates ? 5 : 0);
        }

        internal double CriminalDiscard(string uid) => -CriminalPayment(Find(uid));

        internal double CriminalMarket(string sourceEffect, string targetUid, int spendable)
        {
            if (spendable <= 0 || _stack.Length != 0) return 0;
            var kind = sourceEffect switch
            {
                "WM063_1_DiscardSorceryDraw" => CardCategory.Sorcery,
                "WM063_2_DiscardCharacterCurb" => CardCategory.Character,
                _ => CardCategory.Attachment,
            };
            var hand = _cards.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat).ToArray();
            double cost = hand.Where(c => Template(c)?.CategoryFlag.HasFlag(kind) == true)
                .Select(CriminalPayment).DefaultIfEmpty(double.PositiveInfinity).Min();
            if (double.IsPositiveInfinity(cost)) return 0;
            if (kind == CardCategory.Sorcery)
            {
                if (spendable < 2 || DrawBlocked(_seat) || LibraryBudget() <= 1 || hand.Length < 3) return 0;
                bool spare = hand.Any(c => Template(c)?.CategoryFlag.HasFlag(kind) == true &&
                    CriminalPayment(c) <= cost && (cost <= 0 || _snapshot.View?.PlayTargets?.Any(play =>
                        play.SourceUid == c.Uid && play.NormalPlayBlocked) == true));
                return spare ? 39 - Math.Max(0, cost) : 0;
            }

            if (kind == CardCategory.Attachment)
            {
                var target = Find(targetUid);
                if (target == null || target.ControllerId != _seat || target.IsTapped || !Character(target) ||
                    !Pending(target.ZoneDetailId, CombatType.Strength)) return 0;
                string area = target.ZoneDetailId;
                int gap = Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength);
                return gap is 0 or 1 && cost <= 5 ? 42 - cost : 0;
            }

            int enemy = 3 - _seat;
            var areas = _snapshot.AreaMarks.Where(mark => mark?.AreaUid != null && (_seat == 1 ? mark.P2 : mark.P1) > 0)
                .Select(mark => (Uid: mark.AreaUid, Available: _seat == 1 ? mark.P2 : mark.P1)).ToArray();
            if (areas.Length == 0) return 0;
            bool urgent = areas.Any(area => Pending(area.Uid, CombatType.Power) && IsWinningClaim(area.Uid, enemy) &&
                CurbLoss(area.Uid, Math.Min(2, area.Available), enemy) >= 95);
            var singles = areas.Where(area => area.Available >= 2).Select(area => CurbLoss(area.Uid, 2, enemy));
            var split = areas.SelectMany((area, i) => areas.Skip(i + 1)
                .Select(other => CurbLoss(area.Uid, 1, enemy) + CurbLoss(other.Uid, 1, enemy)));
            double loss = areas.Sum(a => a.Available) == 1 ? CurbLoss(areas[0].Uid, 1, enemy) : singles.Concat(split).Min();
            if (urgent && loss >= 65) return 95 - Math.Max(0, cost);
            bool near = areas.Any(area => area.Available >= Math.Max(2, Prize(area.Uid).Threshold - 2));
            bool used = _snapshot.PublicHistory?.Any(e => e?.Turn == _snapshot.TurnCount && e.Seat == _seat &&
                e.Kind == PublicHistoryKind.Activate && e.PublicEffectId == sourceEffect) == true;
            return near && !used && hand.Length > 3 && (cost < 0 || hand.Length >= 5 && loss >= cost)
                ? 42 + Math.Min(20, loss - cost) : 0;
        }

        internal double CriminalRevival(string uid)
        {
            var card = Find(uid);
            if (card == null || Template(card) is not { } template || !template.CategoryFlag.HasFlag(CardCategory.Character)) return 0;
            int power = Math.Max(0, template.Power);
            bool futureClaim = power > 0 && (_snapshot.AreaCards ?? new()).Any(area => area?.Uid != null &&
                NextRoundClaimMargin(area.Uid) < 0 && NextRoundClaimMargin(area.Uid, power) >= 0);
            return Math.Max(0, template.Cost) * 3 + template.Power * 4 + template.Strength * 2 + template.Investigation * 2
                + (CriminalRevivalPayload(card) ? 12 : 0) + (futureClaim ? 8 : 0);
        }

        internal bool CriminalAcceptsRevivalDuel(string sourceUid)
        {
            if (_snapshot.GraveyardLocked || !Grave(_seat).Any(c => SebastianTarget(c) && CriminalRevival(c.Uid) >= 14)) return false;
            int own = OwnDuelForecast(sourceUid, _ => 2);
            int enemy = EnemyDuelForecast();
            return own >= 6 && own > enemy;
        }
    }
}
