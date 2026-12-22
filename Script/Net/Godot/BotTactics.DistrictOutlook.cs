using System;
using System.Linq;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        // Compare the first visible finish in district order. Do not project future draws,
        // concealed identities or replacement districts. A queued claim is already committed.
        private int? _visibleFinish;
        private int FinishSeat(string changed = null, int powerDelta = 0, int marker = 0)
        {
            int enemy = 3 - _seat;
            int[] gains = new int[3];
            bool Scores(string area, int owner)
            {
                gains[owner] += ScoreFromClaim(area, owner, DestructionMarks(area));
                var p = _snapshot.Players.Find(x => x.PlayerId == owner);
                return IsWinningClaim(area, owner) || p.VictoryThreshold > 0 &&
                    p.ScoreTotal + gains[owner] >= p.VictoryThreshold;
            }
            foreach (var a in _snapshot.AreaCards.Where(a => a?.Uid != null).OrderBy(a => AreaSlot(a.Uid)))
            {
                string area = a.Uid;
                if (Prize(area).Threshold <= 0) continue;
                int owner = ProjectedClaimant(area);
                if (area == changed && !_stack.Any(e => e.WonAreaUid == area))
                {
                    var (us, them) = ClaimMarks(area);
                    us += marker;
                    int gap = Pending(area, CombatType.Power)
                        ? Total(area, _seat, CombatType.Power) - Total(area, enemy, CombatType.Power) + powerDelta : 0;
                    us += Math.Max(0, gap);
                    them += Math.Max(0, -gap);
                    owner = Claimable(area, us, them) ? _seat : Claimable(area, them, us) ? enemy : 0;
                }
                if (owner != 0 && Scores(area, owner)) return owner;
            }
            return 0;
        }

        internal int FinishSwing(string area, int powerDelta, int marker = 0)
        {
            if (area == null || powerDelta == 0 && marker == 0 || Prize(area).Threshold <= 0 ||
                _stack.Any(e => e.WonAreaUid == area)) return 0;
            if (marker > 0)
            {
                var (us, them) = ClaimMarks(area);
                if (Claimable(area, us + marker, them) && IsWinningClaim(area, _seat)) return 245;
            }
            int before = _visibleFinish ??= FinishSeat();
            int after = FinishSeat(area, powerDelta, marker);
            if (before == after) return 0;
            if (after == _seat) return 220;
            if (after == 3 - _seat) return -225;
            return before == _seat ? -205 : 190;
        }

        internal int InvestigationGain(string area, int gain)
        {
            if (area == null || gain <= 0 || !Pending(area, CombatType.Investigation)) return 0;
            int margin = Total(area, _seat, CombatType.Investigation) - Total(area, 3-_seat, CombatType.Investigation);
            int next = margin + gain;
            int value = margin < 0 && next >= 0 && !DrawBlocked(3-_seat) ? 23 : 0;
            if (margin <= 0 && next > 0 && CanDrawInCombat) value += 36;
            return value;
        }

        // A facedown body contributes one power even if its face has none.
        internal int CovertPressure(string area)
        {
            if (!Pending(area, CombatType.Power) || _stack.Any(e => e.WonAreaUid == area)) return 0;
            int gap = Total(area, _seat, CombatType.Power) - Total(area, 3-_seat, CombatType.Power);
            bool covered = _field[area].Any(x => x.ControllerId == _seat && x.IsCovert);
            var (us, them) = ClaimMarks(area);
            bool take = gap >= 0 && !Claimable(area, us + gap, them) && Claimable(area, us + gap + 1, them);
            int setup = _snapshot.TurnCount <= 4 ? 22 : 9;
            return setup + (take ? 45 : gap == 0 ? 25 : gap == -1 ? 15 : 0)
                + (covered ? -16 : 14);
        }

        internal int CovertPointCost(ZoneCardRef c)
        {
            string area = c.ZoneDetailId;
            if (_poolVersion != NightPressure || c.IsTapped || c.CovertPowerSuppressed ||
                !Pending(area, CombatType.Power) || Template(c) is not { } body || body.Power > 0) return 0;
            int gap = Total(area, _seat, CombatType.Power) - Total(area, 3-_seat, CombatType.Power);
            if (gap is not (0 or 1)) return 0;
            if (IsCard(c, "JZ022") && EnemyHand <= 3 ||
                IsCard(c, "JZ024") && EnemyHand <= 3 && LocalVictims(area).Length > 0 ||
                StrikeBody(c) && HasVictim(area)) return 0;
            int eyes = PrintedStat(body, CombatType.Investigation, _snapshot.FirstPlayerId == _seat);
            if (BatEye(c) && _snapshot.FirstPlayerId == _seat) eyes = Math.Max(eyes, 1);
            if (InvestigationGain(area, eyes) > 0) return 0;
            var (us, them) = ClaimMarks(area);
            bool changesClaim = gap == 1 ? Claimable(area, us + 1, them) : Claimable(area, them + 1, us);
            return changesClaim ? 95 : _snapshot.TurnCount <= 5 ? 34 : 15;
        }

        private int SpreadCost(ZoneCardRef card, string area)
        {
            if (Template(card)?.Cost < 4 || !IsCard(RivalCouncil, "MSJC004") || _snapshot.TurnCount < 4) return 0;
            return _field[area].Any(x => x.ControllerId == _seat && !x.IsHidden &&
                (Character(x) || x.IsCovert) && Template(x)?.Cost >= 4) ? 40 : 0;
        }
    }
}

