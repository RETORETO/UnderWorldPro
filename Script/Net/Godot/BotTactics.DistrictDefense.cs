using System;
using System.Linq;
using System.Collections.Generic;
using Script.Data.Effects;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        // Public board only. A positive delta improves our power margin.
        // A second pass holds the current board fixed, not a guess at hidden cards.
        private readonly record struct RaceLane(string Id, int Mine, int Enemy, int Gap,
            int NextGap, int Points, bool Finisher);
        private List<RaceLane> _raceLanes;
        private int _raceNeed;
        private int _raceDeadline;

        private int EnemyDeadline(string area, int delta, int futureDelta)
        {
            int now = 0, next = 0;
            foreach (var lane in _raceLanes)
            {
                int change = lane.Id == area ? delta : 0;
                int gap = lane.Gap - change;
                int mine = lane.Mine + Math.Max(0, -gap);
                int rival = lane.Enemy + Math.Max(0, gap);
                if (Claimable(lane.Id, mine, rival)) continue;
                if (Claimable(lane.Id, rival, mine))
                {
                    if (lane.Finisher) return 1;
                    now += lane.Points;
                    continue;
                }
                gap = lane.NextGap - (lane.Id == area ? futureDelta : 0);
                if (gap > 0 && Claimable(lane.Id, rival + gap, mine))
                    next += lane.Finisher ? _raceNeed : lane.Points;
            }
            return now >= _raceNeed ? 1 : now + next >= _raceNeed ? 2 : 3;
        }

        private void ReadRace()
        {
            _raceLanes = new();
            int enemy = 3 - _seat;
            var foe = _snapshot.Players?.FirstOrDefault(p => p.PlayerId == enemy);
            if (foe == null || foe.VictoryThreshold <= 0) return;
            _raceNeed = foe.VictoryThreshold - foe.ScoreTotal - _cards.Count(c =>
                c.ControllerId == enemy && c.Zone == CardZone.AttachedZone && ActiveFieldCard(c) &&
                IsCard(c, "XQ032") && c.Counters?.GetValueOrDefault("冥想标志") >= 4);
            if (_raceNeed <= 0) return;
            foreach (var slot in _snapshot.AreaCards)
            {
                var id = slot?.Uid;
                if (id == null || Prize(id).Threshold <= 0 || !Pending(id, CombatType.Power) ||
                    _stack.Any(s => s.WonAreaUid == id)) continue;
                var (mine, rival) = ClaimMarks(id);
                if (Claimable(id, mine, rival) || Claimable(id, rival, mine)) continue;
                int gap = 0, nextGap = 0;
                foreach (var c in _field[id])
                {
                    int sign = c.ControllerId == enemy ? 1 : c.ControllerId == _seat ? -1 : 0;
                    if (!c.IsTapped) gap += sign * PowerWithInitiative(c, _snapshot.FirstPlayerId);
                    if (!c.IsTapped || CanResetNextAction(c)) nextGap += sign * PowerWithInitiative(c, NextFirstSeat);
                }
                if (gap < 0 && Claimable(id, mine - gap, rival) && IsWinningClaim(id, _seat))
                {
                    _raceLanes.Clear();
                    return;
                }
                int points = ScoreFromClaim(id, enemy, DestructionMarks(id)) + (IsCard(slot, "DQ012") ? 2 : 0)
                    + _field[id].Count(c => c.ControllerId == enemy && ActiveFieldCard(c) && IsCard(c, "JC079"));
                _raceLanes.Add(new(id, mine, rival, gap, nextGap, points, IsWinningClaim(id, enemy)));
            }
            _raceDeadline = EnemyDeadline(null, 0, 0);
        }

        internal int DefenseSwing(string area, int delta, int? futureDelta = null)
        {
            if (_stack.Length != 0) return 0;
            return PowerChange(area, delta, futureDelta ?? delta);
        }

        // Never initiate a response for this estimate. Only discourage voluntary
        // loss of public covert power while the player has a legal reveal offer.
        internal int DefenseReveal(string area, int delta, int futureDelta)
        {
            if (_stack.Length == 0 || delta >= 0 || _stack.Any(s => s.WonAreaUid != null)) return 0;
            return Math.Min(0, PowerChange(area, delta, futureDelta));
        }

        private int PowerChange(string area, int delta, int futureDelta)
        {
            if (area == null || delta == 0 && futureDelta == 0) return 0;
            if (_raceLanes == null) ReadRace();
            if (_raceLanes.Count == 0) return 0;
            int after = EnemyDeadline(area, delta, futureDelta);
            if (after == _raceDeadline) return 0;
            int urgency = Math.Min(after, _raceDeadline) == 1 ? 155 : 38;
            return after > _raceDeadline ? urgency : -urgency;
        }

        internal int DefenseAnswer(string uid, EffectData effect)
        {
            if (uid == null || Find(uid) is not { IsHidden: false, IsCovert: false, IsTapped: false } body ||
                body.ControllerId != 3 - _seat || body.Zone != CardZone.AreaZone) return 0;
            bool tap = effect?.Actions is [ { Verb: ActionVerb.Tap } action ] && SimpleSpiritAction(action);
            if (!tap && !SingleRemoval(effect)) return 0;
            return DefenseSwing(body.ZoneDetailId, PowerWithInitiative(body, _snapshot.FirstPlayerId),
                tap || effect.Actions[0].Verb == ActionVerb.Bounce ? 0 : PowerWithInitiative(body, NextFirstSeat));
        }
    }
}

