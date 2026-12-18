using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal BotPlanOptions PlanOptions { get; init; }
        private bool PreserveDraw => (PlanOptions & BotPlanOptions.PreserveDraw) != 0;

        // Compare the projected claim with a turn of retained investigation.
        // Already won areas leave play even if a marker is subsequently spent.
        private bool CanKeepEngine(string area)
        {
            if (string.IsNullOrEmpty(area) || !Pending(area, CombatType.Power) ||
                _stack.Any(e => e.WonAreaUid == area) || DrawBlocked(_seat) || LibraryBudget() < 2 ||
                IsWinningClaim(area, _seat) || IsWinningClaim(area, 3 - _seat)) return false;
            var (mine, theirs) = ClaimMarks(area);
            if (Prize(area).Threshold <= 0 || Claimable(area, mine, theirs) || Claimable(area, theirs, mine)) return false;
            int eyes = 0;
            foreach (var c in _field[area])
            {
                if (!ActiveFieldCard(c) || c.ControllerId != _seat || c.IsTapped ||
                    c.CurrentInvestigation < 1) continue;
                if (Character(c) && Pending(area, CombatType.Strength) && !PreventsDamage(c) &&
                    BattleLoss(c) >= RemainingDefense(c)) continue;
                eyes += c.CurrentInvestigation;
            }
            if (eyes <= Total(area, 3 - _seat, CombatType.Investigation)) return false;
            if (RaceEnabled && !ShouldKeepDrawing(area)) return false;
            // Do not delay one district when multiple expected claims together can finish the match.
            foreach (var side in _snapshot.Players)
            {
                if (side == null) continue;
                int score = side.ScoreTotal;
                foreach (var location in _snapshot.AreaCards)
                {
                    if (location?.Uid == null || (location.Uid != area && ProjectedClaimant(location.Uid) != side.PlayerId))
                        continue;
                    score += Math.Max(0, ScoreFromClaim(location.Uid, side.PlayerId, DestructionMarks(location.Uid)));
                }
                if (score >= side.VictoryThreshold) return false;
            }
            return true;
        }

        internal double TimePaymentValue(string uid)
        {
            double normal = TimePaymentPriority(uid);
            if (!PreserveDraw) return normal;
            var priest = Find(uid);
            if (priest == null || !ActiveFieldCard(priest) || priest.IsTapped || priest.ControllerId != _seat ||
                !(IsCard(priest, "JC045") || IsCard(priest, "TK009")) || priest.CurrentPower <= 0) return normal;
            string area = priest.ZoneDetailId;
            int lead = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            if (lead < 1 || !CanKeepEngine(area)) return normal;
            var (mine, foe) = ClaimMarks(area);
            bool closing = Claimable(area, mine + lead, foe);
            if (RaceEnabled && !closing) return normal;
            if (closing)
            {
                int available = _field[area].Where(c => c.ControllerId == _seat && ActiveFieldCard(c) &&
                    !c.IsTapped && (IsCard(c, "JC045") || IsCard(c, "TK009")))
                    .Sum(c => Math.Min(c.CurrentPower, c.Counters?.GetValueOrDefault(GameMarkers.Time) ?? 0));
                if (Claimable(area, mine + Math.Max(0, lead - available), foe)) return normal;
                return 26;
            }
            return lead > 1 && mine + lead * 2 >= Prize(area).Threshold ? 12 : normal;
        }

        // When the same placement is possible elsewhere, discourage adding just enough
        // power to cash in a productive region. A contested area or a winning claim takes precedence.
        internal double EarlyClaimPenalty(string area, int addedPower)
        {
            if (!PreserveDraw || addedPower <= 0 || string.IsNullOrEmpty(area)) return 0;
            int lead = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            if (lead < 0) return 0;
            var (mine, foe) = ClaimMarks(area);
            if (Claimable(area, mine + lead, foe) || !Claimable(area, mine + lead + addedPower, foe) ||
                !CanKeepEngine(area)) return 0;
            return ClaimPrize(area, _seat) + 6;
        }

        private static bool ClearsDistrict(PlayerCardData card) =>
            card?.EffectDataList?.Any(e => e?.Timing == EffectTiming.EnterTrigger &&
                e.Target is { MassMode: MassMode.AllInArea, CanTargetSelf: false, IncludeCovert: true } &&
                e.Actions?.Any(action => action?.Verb == ActionVerb.Destroy) == true) == true;

        private bool IsAmbushBody(PlayerCardData card) =>
            card != null && card.CategoryFlag.HasFlag(CardCategory.Character) && card.ExtraCost == null &&
            !card.CannotBePlayedNormally && !card.PlayFromGraveyardOnly && card.Cost > 0 &&
            (ClearsDistrict(card) || card.Strength >= 2 ||
                PrintedStat(card, CombatType.Investigation, _snapshot.FirstPlayerId == _seat) > 0);

        private int HostileBodies(string area) => _field[area].Count(c => c.ControllerId == 3 - _seat &&
            (c.IsCovert || Character(c) && !HasBattleImmunity(c)));

        internal double ConcealOpportunity(ZoneCardRef card, PlayerCardData body, string area, int price,
            BotCurvePlanner curve, int spendable)
        {
            if (!IsAmbushBody(body) || curve == null) return 0;
            if (price > spendable)
                return PlannedAmbush && ClearsDistrict(body) && !DecisiveStar(area) ? -46 : 0;
            if (PlannedAmbush) return PlannedConcealment(card, body, area, price, curve, spendable);
            bool sweep = ClearsDistrict(body);
            int horizon = curve.RevealHorizon(card.Uid, price);
            // The original placement for a star is still evaluated separately.
            if (horizon < 0) return sweep ? -40 : 0;
            if (!sweep && (horizon != 0 || body.Cost + price > spendable)) return 0;
            var opponent = _snapshot.Players.Find(p => p.PlayerId == 3 - _seat);
            bool canCommit = _snapshot.FirstPlayerId == _seat && opponent?.AvailableMana >= 2;
            int enemies = HostileBodies(area);
            if (sweep)
            {
                if (ProjectedClaimant(area) != 0 || DistrictSweep(area) < 0 ||
                    _field[area].Any(c => c.ControllerId == _seat && (Character(c) || c.IsCovert))) return -36;
                // Avoid delaying a valuable immediate sweep, and avoid exposing a second
                // friendly body to the same entry effect.
                if (horizon == 0 && (enemies >= 2 || !canCommit || body.Cost + price > spendable)) return 0;
                if (horizon > 0 && (price > 1 || curve.EarlySpend(price) > 0)) return -36;
                int pressure = enemies > 0 ? 14 : 0;
                return (horizon == 0 ? 162 : horizon == 1 ? 78 : 58) + pressure +
                    (AreaSlot(area) == 1 ? 6 : 0);
            }
            // Ordinary combat tricks are only worth the surcharge if they can change
            // a contest and the opponent still has a deployment window.
            if (!canCommit || enemies == 0 || body.Cost < 3) return 0;
            int deficit = Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength);
            bool swing = deficit >= 0 && PrintedStat(body, CombatType.Strength, _snapshot.FirstPlayerId == _seat) > deficit;
            return swing ? 74 : 0;
        }

        private bool AmbushWindow(ZoneCardRef card, PlayerCardData body)
        {
            if (!IsAmbushBody(body) || card.IsHidden || card.IsTapped || !card.IsCovert ||
                card.ControllerId != _seat || card.Zone != CardZone.AreaZone ||
                string.IsNullOrEmpty(card.ZoneDetailId) || _phase > CombatPower) return false;
            if (_phase >= CombatInvestigation && AreaSlot(card.ZoneDetailId) < _snapshot.CombatAreaNo) return false;
            return true;
        }

        // Null keeps the incumbent tactical choice. A threatened source can always respond.
        internal double? AmbushTiming(ZoneCardRef card, PlayerCardData body, bool threatened)
        {
            if (threatened || !AmbushWindow(card, body)) return null;
            if (PlannedAmbush) return PlannedReveal(card, body);
            string area = card.ZoneDetailId;
            bool current = _phase == PreCombat && AreaSlot(area) == 1 ||
                _phase is CombatInvestigation or CombatStrength or CombatPower &&
                AreaSlot(area) == _snapshot.CombatAreaNo;
            bool sweep = ClearsDistrict(body);
            if (!current)
            {
                // Wait until the opponent has finished committing. A later area is
                // reached in the preceding area's power window, before its own investigation.
                if (_phase == CombatPower && AreaSlot(area) == _snapshot.CombatAreaNo + 1)
                    current = true;
                else if (sweep || HostileBodies(area) > 0) return BotArchetypePolicy.Hold;
            }
            if (!current) return null;
            if (sweep)
            {
                double net = DistrictSweep(area, card.Uid);
                if (net > 0) return 58 + Math.Min(70, 2 * net);
                if (net < 0 && !IsWinningClaim(area, _seat)) return BotArchetypePolicy.Hold;
            }
            return 38;
        }

        internal int AmbushReserve(string source)
        {
            if (PlannedAmbush) return FundedAmbushReserve(source);
            if (_phase > CombatPower || _snapshot.View?.PayableRevealUids is not { Count: > 0 } payable) return 0;
            int reserve = 0;
            foreach (string uid in payable)
            {
                if (uid == source || Find(uid) is not { IsHidden: false } card ||
                    _snapshot.View.BasicPaidRevealQuotes?.TryGetValue(uid, out int cost) != true ||
                    cost <= reserve || cost > _player.AvailableMana) continue;
                var body = Template(card);
                if (!AmbushWindow(card, body) || HasPendingEnemyTarget(uid)) continue;
                string area = card.ZoneDetailId;
                if (ClearsDistrict(body) ? DistrictSweep(area, uid) > 0 : HostileBodies(area) > 0 &&
                    Pending(area, CombatType.Strength)) reserve = cost;
            }
            return reserve;
        }
    }
}
