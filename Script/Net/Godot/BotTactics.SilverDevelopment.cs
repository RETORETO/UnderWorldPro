using System;
using System.Linq;
using System.Collections.Generic;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        // The snapshot is scoped to this decision. Count public claims together:
        // conceding a single district may be safe while conceding two is lethal.
        private (bool Race, int Value)? _silverConcession;
        internal (bool Race, int Value) SilverConcession()
        {
            if (_silverConcession is { } cached) return cached;
            int enemy = 3 - _seat;
            var foe = _snapshot.Players.FirstOrDefault(p => p.PlayerId == enemy);
            if (foe == null || foe.VictoryThreshold <= 0) return (true, 0);
            int score = foe.ScoreTotal + _cards.Count(c => c.ControllerId == enemy &&
                c.Zone == CardZone.AttachedZone && ActiveFieldCard(c) && IsCard(c, "XQ032") &&
                c.Counters?.GetValueOrDefault("冥想标志") >= 4);
            int threshold = foe.VictoryThreshold;
            int value = 0;
            bool race = false;
            foreach (var slot in _snapshot.AreaCards)
            {
                string id = slot?.Uid;
                if (id == null || Prize(id).Threshold <= 0 || !Pending(id, CombatType.Power)) continue;
                int winner = ProjectedClaimant(id);
                if (winner == 0) continue;
                if (IsWinningClaim(id, winner)) race = true;
                if (winner != enemy) continue;
                // Assume the opponent accepts Wulingyuan's optional threshold reduction.
                if (IsCard(slot, "DQ012")) threshold = Math.Max(1, threshold - 2);
                score += Math.Max(0, ScoreFromClaim(id, enemy, DestructionMarks(id)));
                int relief = 0;
                foreach (var body in _field[id])
                {
                    if (body.IsCovert || body.IsHidden || !ActiveFieldCard(body)) continue;
                    if (body.ControllerId == enemy && IsCard(body, "JC079")) score++;
                    int weight = 10 * Math.Min(2, Stat(body, CombatType.Investigation)) +
                        3 * Math.Min(2, Stat(body, CombatType.Strength));
                    relief += body.ControllerId == enemy ? weight : -weight;
                }
                // Sun Moon Lake can bounce the new engine after the claim.
                if (!IsCard(slot, "DQ025")) value += Math.Clamp(12 + relief, 0, 32);
            }
            race |= score >= threshold;
            _silverConcession = (race, race ? 0 : Math.Min(value, 36));
            return _silverConcession.Value;
        }

        internal int SilverDevelopment(string area, bool covert, bool revealing, int remaining,
            Func<string, int?> quote, BotPlanOptions trials)
        {
            if (_archetype != "yellow-white-spells" || string.IsNullOrEmpty(area) ||
                Prize(area).Threshold <= 0 || !Pending(area, CombatType.Power) ||
                DrawBlocked(_seat) || SorceryLocked || LibraryBudget() <= SilverDraws + 2) return 0;
            var (race, relief) = SilverConcession();
            if (race) return 0;
            int enemy = 3 - _seat;
            int added = revealing ? 0 : 1;
            int lead = SilverPower(area, _seat) + added - SilverPower(area, enemy);
            var (mine, theirs) = ClaimMarks(area);
            int ours = mine + Math.Max(0, lead), rival = theirs + Math.Max(0, -lead);
            if (Claimable(area, ours, rival) && IsWinningClaim(area, _seat)) return 0;
            bool closing = Claimable(area, ours, rival) || Claimable(area, rival, ours);
            bool crowded = _field[area].Any(c => c.ControllerId == _seat && !c.IsCovert && IsCard(c, "XG001"));
            int danger = BattleRisk(area);
            bool safe = danger < 2 || !covert && SilverCover(area, remaining, quote);
            bool fuel = !covert && OwnSpellOptions(remaining, quote) > 0;
            int bonus = 0;
            if (!revealing && (trials & BotPlanOptions.SilverLane) != 0)
            {
                if (crowded) bonus -= danger >= 2 ? 145 : 55;
                if (ProjectedClaimant(area) == enemy && relief > 0) bonus -= 45;
                if (!closing && safe && !crowded)
                {
                    int nextMine = ours + Math.Max(0, lead), nextEnemy = rival + Math.Max(0, -lead);
                    bool lasts = !Claimable(area, nextMine, nextEnemy) && !Claimable(area, nextEnemy, nextMine);
                    if (lasts) bonus += 16;
                    if (relief > 0 && (fuel || MindRelics > 0 || _cards.Any(c => OwnHandCard(c, "XG006"))))
                        bonus += relief;
                }
            }
            if ((trials & BotPlanOptions.SilverEntry) != 0 && !covert && !Silver && safe && !closing)
            {
                // Launch before spending the last cheap spell, including a zero-cost spell.
                if (fuel) bonus += 36 + relief;
                else if (relief > 0 && MindRelics > 0 && danger == 0) bonus += 18;
            }
            return bonus;
        }
    }
}

