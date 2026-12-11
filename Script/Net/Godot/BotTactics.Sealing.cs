using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.IO;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private static int PrintedStat(PlayerCardData card, CombatType type, bool first) => card == null ? 0 : type switch
        {
            CombatType.Investigation => card.Investigation + (first ? card.FirstStrikeInvestigation : 0),
            CombatType.Strength => card.Strength + (first ? card.FirstStrikeStrength : 0),
            _ => card.Power + (first ? card.FirstStrikePower : 0),
        };

        private double EntryContestSwing(string area, ZoneCardRef target, PlayerCardData entrant, PlayerCardData mirrored = null)
        {
            double score = 0;
            foreach (var type in new[] { CombatType.Investigation, CombatType.Strength, CombatType.Power })
            {
                if (!Pending(area, type)) continue;
                int margin = Total(area, _seat, type) - Total(area, 3 - _seat, type);
                bool first = _snapshot?.FirstPlayerId == _seat;
                int before = margin + PrintedStat(entrant, type, first);
                int removed = target.IsTapped ? 0 : Stat(target, type);
                int delta = (target.ControllerId == _seat ? -removed : removed) + PrintedStat(mirrored, type, first);
                if (type == CombatType.Investigation && DrawBlocked(_seat) && DrawBlocked(3 - _seat)) continue;
                int after = before + delta;
                double swing = type switch
                {
                    CombatType.Investigation => InvestigationStake(_seat, after) - InvestigationStake(_seat, before)
                        + InvestigationStake(3 - _seat, -before) - InvestigationStake(3 - _seat, -after),
                    CombatType.Strength => Math.Clamp(ExpectedBattleLoss(area, -before) - ExpectedBattleLoss(area, -after), -24, 24)
                        + (before <= 0 && after > 0 ? 6 : before > 0 && after <= 0 ? -6 : 0),
                    _ => ClaimSwing(area, before, after),
                };
                score += swing + Math.Clamp(delta, -4, 4);
            }
            return score;
        }

        private double InvestigationStake(int player, int gap)
        {
            if (gap <= 0 || DrawBlocked(player)) return 0;
            if (DeckSize(player) <= 1) return -25;
            int hand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == player);
            int limit = _snapshot.Players?.Find(p => p?.PlayerId == player)?.HandLimit ?? 7;
            return hand < limit ? 10 : 4;
        }

        internal double EntryTactics(PlayerCardData entrant, string area)
        {
            if (entrant?.UID?.StartsWith("JC066_", StringComparison.Ordinal) == true)
                return _field[area].Select(c => SealingRemoval(null, c, entrant, area)).Append(0).Max();
            if (entrant?.UID?.StartsWith("JZ063_", StringComparison.Ordinal) == true)
                return _field[area].Select(c => EyeTap(c, entrant)).Append(0).Max();
            if (entrant?.UID?.StartsWith("JC043_", StringComparison.Ordinal) == true)
                return AttachmentEntryRemoval(area);
            if (entrant?.UID?.StartsWith("JC052_", StringComparison.Ordinal) == true)
                return Math.Max(0, DistrictSweep(area));
            if (entrant?.UID?.StartsWith("JC113_", StringComparison.Ordinal) == true)
                return AttachmentSacrificeSwing();
            return 0;
        }

        internal double EyeTap(ZoneCardRef target, PlayerCardData entrant = null)
        {
            if (target == null || target.ControllerId != 3 - _seat || target.IsTapped || !Character(target) ||
                target.HasGuard || target.Counters?.GetValueOrDefault(GameMarkers.Shield) > 0 ||
                Stat(target, CombatType.Investigation) <= 0 || string.IsNullOrEmpty(target.ZoneDetailId)) return -20;
            return EntryContestSwing(target.ZoneDetailId, target, entrant);
        }

        internal double SealingRemoval(string source, ZoneCardRef target, PlayerCardData entrant = null, string placement = null)
        {
            var host = Find(source);
            string area = placement ?? host?.ZoneDetailId;
            if (target == null || area == null || target.Uid == source || target.ZoneDetailId != area ||
                target.Zone != CardZone.AreaZone || !target.IsCovert && !Character(target) ||
                HasBattleImmunity(target)) return -35;
            bool enemy = target.ControllerId == 3 - _seat;
            if (enemy && (target.HasGuard || target.Counters?.GetValueOrDefault(GameMarkers.Shield) > 0)) return -15;
            var mirrored = IsCard(host, "JC066") || entrant?.UID?.StartsWith("JC066_", StringComparison.Ordinal) == true
                ? Template(target) : null;
            double body = 7 + Math.Max(0, Template(target)?.Cost ?? 0) * 2;
            double risk = host != null && BattleLoss(host) >= RemainingDefense(host) && !PreventsDamage(host) ? 0.45 : 1;
            return (enemy ? body * risk : -body) + EntryContestSwing(area, target, entrant, mirrored);
        }

        private bool AreaShowsWater(ZoneCardRef area) =>
            (CardTemplateLookup.ResolveByUid(area?.TemplateUid) as AreaCardData)?.SubCategories?.Contains("水域") == true;

        internal double InvestigationSealValue(string area)
        {
            if (string.IsNullOrEmpty(area) || !Pending(area, CombatType.Investigation) ||
                _cards.Any(c => IsCard(c, "JZ066") && c.Zone == CardZone.SealedZone && c.SealedByUid == area))
                return 0;
            int ours = Total(area, _seat, CombatType.Investigation), theirs = Total(area, 3 - _seat, CombatType.Investigation);
            if (ours == theirs || Math.Max(ours, theirs) == 0) return 0;
            int winner = ours > theirs ? _seat : 3 - _seat;
            int hand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == winner);
            int limit = _snapshot?.Players?.Find(p => p?.PlayerId == winner)?.HandLimit ?? 7;
            int reward = DrawBlocked(winner) ? 0 : DeckSize(winner) <= 1 ? -90 : hand < limit - 1 ? 14 : 5;
            return (winner == _seat ? -1 : 1) * (reward + Math.Min(6, Math.Abs(ours - theirs) + 1) * 2);
        }

        internal bool HasInvestigationSealTarget => _snapshot?.AreaCards?.Any(a => AreaShowsWater(a) &&
            InvestigationSealValue(a.Uid) > 0) == true;

        internal double GiftHost(ZoneCardRef host)
        {
            if (host == null || host.IsHidden || host.IsCovert) return 0;
            if (host.ControllerId != _seat) return 0;
            if (host.Zone == CardZone.CouncilZone) return 18;
            if (host.Zone == CardZone.AreaZone && BattleLoss(host) >= RemainingDefense(host) && !PreventsDamage(host))
                return 19;
            return 7 + Math.Max(0, host.CurrentDefense) * 2;
        }

        internal int GiftDraws(ZoneCardRef card)
        {
            if (DrawBlocked(_seat)) return 0;
            return Template(card)?.EffectDataList?.Where(e => e?.Timing == EffectTiming.OnSealed)
                .Sum(e => e.Actions?.Where(CountsAsDraw).Sum(a =>
                    Script.IO.WebSafeText.TryParseInt(a.Args?.FirstOrDefault(), out int n) ? Math.Max(0, n) : 1) ?? 0) ?? 0;
        }

        internal double GiftPayload(ZoneCardRef card, ZoneCardRef host, int budget)
        {
            var template = Template(card);
            if (template == null) return 0;
            if (IsCard(card, "WM069") && host is { Zone: CardZone.AreaZone } && Character(host) && MeetsPurpleLoyalty())
                return host.ControllerId == _seat ? -30 : 31;
            int draws = GiftDraws(card);
            var generated = template.EffectDataList?.Any(e => e?.Timing == EffectTiming.OnSealed &&
                e.Actions?.Any(a => a?.Verb == ActionVerb.GenerateToken) == true) == true;
            bool reusable = template.EffectDataList?.Any(e => e?.Scope == ZoneScope.SealedZone) == true;
            return Math.Min(draws, Math.Max(0, budget)) * 12 - Math.Max(0, draws - budget) * 15
                + (generated ? 13 : 0) + (reusable ? 6 : 0) + (host?.ControllerId == _seat ? Math.Max(0, template.Cost) : 0);
        }

        private bool MeetsPurpleLoyalty() => _cards.Any(c => c.Zone == CardZone.AssetZone && c.ZoneOwnerId == _seat &&
            Template(c)?.Colors.Contains(CardColor.Purple) == true);
    }
}
