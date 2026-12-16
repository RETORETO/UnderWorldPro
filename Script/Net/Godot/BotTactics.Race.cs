using System;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private bool RaceEnabled => (PlanOptions & BotPlanOptions.Race) != 0;
        private sealed record RaceView(int Hand, int DrawLeads, int Ours, int Theirs)
        {
            internal bool Urgent => Math.Min(Ours, Theirs) <= 2;
            internal bool Short => Hand <= 2 && DrawLeads == 0;
        }
        private RaceView _race;
        private RaceView Race => _race ??= EstimateRace();

        // 1 = this combat, 2 = the next one, 3 = no visible finish inside the horizon.
        // Keep each area in at most one projection. Never predict replacement districts or draws.
        private RaceView EstimateRace()
        {
            int hand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && !c.IsHidden);
            int draws = 0;
            int[] now = new int[3], later = new int[3];
            foreach (var location in _snapshot.AreaCards)
            {
                if (location?.Uid is not string area || Prize(area).Threshold <= 0) continue;
                int owner = ProjectedClaimant(area);
                if (owner == 0)
                {
                    if (Total(area, _seat, CombatType.Investigation) > Total(area, 3 - _seat, CombatType.Investigation))
                        draws++;
                    var (a, b) = ClaimMarks(area);
                    int delta = Pending(area, CombatType.Power)
                        ? Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power) : 0;
                    int next = _field[area].Sum(c => (c.ControllerId == _seat ? 1 : -1) * NextActionPower(c));
                    a += Math.Max(0, delta) + Math.Max(0, next);
                    b += Math.Max(0, -delta) + Math.Max(0, -next);
                    owner = Claimable(area, a, b) ? _seat : Claimable(area, b, a) ? 3 - _seat : 0;
                    if (owner == 0) continue;
                    later[owner] += Points(area, owner);
                }
                else now[owner] += Points(area, owner);
            }
            int Points(string area, int owner) => IsWinningClaim(area, owner)
                ? _snapshot.Players.Find(p => p.PlayerId == owner).VictoryThreshold
                : ScoreFromClaim(area, owner, DestructionMarks(area));
            int Horizon(int seat)
            {
                var side = _snapshot.Players.Find(p => p.PlayerId == seat);
                int gap = side.VictoryThreshold - side.ScoreTotal - now[seat];
                return gap <= 0 ? 1 : gap <= later[seat] ? 2 : 3;
            }
            return new RaceView(hand, draws, Horizon(_seat), Horizon(3 - _seat));
        }

        private bool ShouldKeepDrawing(string area)
        {
            // If this district stays open it is already counted in DrawLeads.
            int other = Race.DrawLeads - (ProjectedClaimant(area) == 0 ? 1 : 0);
            return !Race.Urgent && Race.Hand <= 2 && other <= 0;
        }

        // Only value a change of contest result. Existing Landing still scores the
        // ordinary board value and the district prize for every strategy version.
        internal double RacePlacement(string area, PlayerCardData card, bool covert = false)
        {
            if (!RaceEnabled || !Pending(area, CombatType.Power) || Prize(area).Threshold <= 0 ||
                _stack.Any(e => e.WonAreaUid == area)) return 0;
            bool first = _snapshot.FirstPlayerId == _seat;
            int Gain(CombatType type) => covert ? (type == CombatType.Power ? 1 : 0) : PrintedStat(card, type, first);
            int Margin(CombatType type) => Total(area, _seat, type) - Total(area, 3 - _seat, type);
            bool Turns(CombatType type) => Gain(type) > 0 && Pending(area, type) &&
                Margin(type) <= 0 && Margin(type) + Gain(type) > 0;
            int before = Margin(CombatType.Power), after = before + Gain(CombatType.Power);
            var (a, b) = ClaimMarks(area);
            if (Claimable(area, a, b) || Claimable(area, b, a)) return 0;
            bool take = !Claimable(area, a + Math.Max(0, before), b) && Claimable(area, a + Math.Max(0, after), b);
            bool defend = Claimable(area, b + Math.Max(0, -before), a) && !Claimable(area, b + Math.Max(0, -after), a);
            double value = 0;
            if (defend && Race.Theirs <= 2) value += Race.Theirs == 1 ? 42 : 18;
            if (take && (Race.Urgent || IsWinningClaim(area, _seat))) value += 22;
            if (Race.Urgent)
            {
                if (Turns(CombatType.Power) && !take) value += 9;
                if (Turns(CombatType.Strength) && HostileBodies(area) > 0) value += 10;
            }
            else if (Race.Short && Turns(CombatType.Investigation) && LibraryBudget() >= 2 && !DrawBlocked(_seat))
                value += 16;
            return value;
        }
    }
}
