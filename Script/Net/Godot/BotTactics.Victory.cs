using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Manager;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        // Card-specific knowledge stops at describing which public threats a card can answer.
        private enum AnswerKind { None, Human, Unique, Defense, Sacrifice }
        private static AnswerKind AnswerOf(ZoneCardRef card) =>
            IsCard(card, "JC091") ? AnswerKind.Human :
            IsCard(card, "JZ055") ? AnswerKind.Unique :
            IsCard(card, "JC089") ? AnswerKind.Defense :
            IsCard(card, "JZ054") ? AnswerKind.Sacrifice : AnswerKind.None;

        private bool Covers(ZoneCardRef card, ZoneCardRef enemy, int targets)
        {
            var kind = AnswerOf(card);
            if (kind == AnswerKind.None) return false;
            if (kind == AnswerKind.Sacrifice) return targets == 1;
            if (kind == AnswerKind.Defense && enemy.CurrentDefense - enemy.Damage != 1) return false;
            var quote = _snapshot.View?.PlayTargets?.Find(p => p.SourceUid == card.Uid);
            return quote?.TargetUids?.Contains(enemy.Uid) == true;
        }

        // Compare what is lost when this copy leaves the hand. A duplicate or a cheaper
        // answer with a legal target lowers the cost. The bonus never creates an action.
        internal int AnswerCommitment(ZoneCardRef card, IReadOnlyList<ZoneCardRef> hand)
        {
            var kind = AnswerOf(card);
            if (kind == AnswerKind.None || hand.Any(c => c.Uid != card.Uid && AnswerOf(c) == kind)) return 0;
            int keep = 0;
            if (IsCard(RivalCouncil, "MSJC004"))
                keep = kind switch { AnswerKind.Human => 68, AnswerKind.Defense => 12, _ => 0 };
            var foes = RitualTargets();
            foreach (var foe in foes)
            {
                if (!Covers(card, foe, foes.Length) || Template(foe)?.PlayableFromGraveyard == true) continue;
                bool spare = hand.Any(c => c.Uid != card.Uid && Covers(c, foe, foes.Length) &&
                    MeetsLoyalty(Template(c), newAsset: Template(card)) && Template(c).Cost <= _player.AvailableMana + 1);
                if (spare) continue;
                int weight = 24 + Math.Clamp(Template(foe)?.Cost ?? 0, 0, 8) * 6;
                if (foe.CurrentInvestigation > 0 && Pending(foe.ZoneDetailId, CombatType.Investigation)) weight += 26;
                if (IsWinningClaim(foe.ZoneDetailId, foe.ControllerId) && ProjectedClaimant(foe.ZoneDetailId) == foe.ControllerId)
                    weight += 75;
                keep = Math.Max(keep, weight);
            }
            return keep;
        }

        internal int AnswerPriority(ZoneCardRef spell, ZoneCardRef enemy, IReadOnlyList<ZoneCardRef> hand)
        {
            if (enemy == null || !Character(enemy) || enemy.ControllerId != 3 - _seat) return 0;
            if (Template(enemy)?.PlayableFromGraveyard == true && enemy.CurrentInvestigation == 0 &&
                ProjectedClaimant(enemy.ZoneDetailId) != enemy.ControllerId && LostClaim(enemy) <= 0)
                return -65;
            if (AnswerOf(spell) != AnswerKind.Human) return 0;
            if (hand.Any(c => AnswerOf(c) == AnswerKind.Defense && Covers(c, enemy, 0) &&
                _snapshot.View.PlayTargets.Any(p => p.SourceUid == c.Uid && !p.NormalPlayBlocked) &&
                Template(c)?.Cost <= _player.AvailableMana)) return -45;
            return RemainingDefense(enemy) > 1 ? 26 : 0;
        }

        // A single snapshot owns this cache. Never project draws, replacements or the
        // identities of concealed characters. Resolve earned battle marks before power.
        private readonly record struct District(int Mine, int Theirs, int Points, int Power, int Blades,
            int OurFame, int TheirFame, bool SkipBattle, int Eyes, int EnemyEyes, bool Elder);
        private Dictionary<string, District> _districts;

        private District ReadDistrict(string area)
        {
            _districts ??= new();
            if (_districts.TryGetValue(area, out var saved)) return saved;
            int rival = 3 - _seat;
            int Fame(int side)
            {
                var active = _field[area].Where(c => c.ControllerId == side && Character(c) &&
                    !c.IsTapped && !c.PrintedEffectsSuppressed);
                if (!active.Any(c => c.GrantedKeywords?.Contains("威名") == true ||
                    Template(c)?.HasUnconditionalInherentKeyword("威名") == true)) return 0;
                return 1 + active.Count(c => IsCard(c, "BH010"));
            }
            var (mine, theirs) = ClaimMarks(area);
            int eyes = Total(area, _seat, CombatType.Investigation);
            int enemyEyes = Total(area, rival, CombatType.Investigation);
            bool elder = _field[area].Any(c => c.ControllerId == rival && Character(c) &&
                !c.IsTapped && !c.PrintedEffectsSuppressed && IsCard(c, "LC011"));
            return _districts[area] = new District(mine, theirs, ScoreFromClaim(area, _seat, DestructionMarks(area)),
                Total(area, _seat, CombatType.Power) - Total(area, rival, CombatType.Power),
                Total(area, _seat, CombatType.Strength) - Total(area, rival, CombatType.Strength),
                Fame(_seat), Fame(rival), !Pending(area, CombatType.Strength), eyes, enemyEyes, elder);
        }

        private (int Owner, int Speed) ForecastDistrict(string area, District d, int power = 0,
            int blade = 0, int eye = 0, int fame = 0)
        {
            int mine = d.Mine, theirs = d.Theirs, gap = d.Blades + blade;
            if (!d.SkipBattle && !(d.Elder && d.EnemyEyes > d.Eyes + eye))
            {
                if (gap > 0) mine += Math.Max(d.OurFame, fame);
                if (gap < 0) theirs += d.TheirFame;
                if (Claimable(area, mine, theirs)) return (_seat, mine - d.Mine);
                if (Claimable(area, theirs, mine)) return (3 - _seat, d.Theirs - theirs);
            }
            int delta = d.Power + power;
            mine += Math.Max(0, delta);
            theirs += Math.Max(0, -delta);
            int owner = Claimable(area, mine, theirs) ? _seat : Claimable(area, theirs, mine) ? 3 - _seat : 0;
            return (owner, mine - d.Mine - (theirs - d.Theirs));
        }

        private bool FinishesThrough(string area, int side)
        {
            var player = _snapshot.Players.Find(p => p.PlayerId == side);
            var opponent = _snapshot.Players.Find(p => p.PlayerId == 3 - side);
            if (player == null || opponent == null) return false;
            int score = player.ScoreTotal;
            int other = opponent.ScoreTotal;
            foreach (var slot in _snapshot.AreaCards.OrderBy(c => AreaSlot(c.Uid)))
            {
                if (slot.Uid == area)
                    return IsWinningClaim(area, side) ||
                        score + ScoreFromClaim(area, side, DestructionMarks(area)) >= player.VictoryThreshold;
                if (!Pending(slot.Uid, CombatType.Power)) continue;
                int winner = ForecastDistrict(slot.Uid, ReadDistrict(slot.Uid)).Owner;
                if (winner == side)
                    score += ScoreFromClaim(slot.Uid, side, DestructionMarks(slot.Uid));
                if (winner == 3 - side)
                    other += ScoreFromClaim(slot.Uid, 3 - side, DestructionMarks(slot.Uid));
                if (score >= player.VictoryThreshold || other >= opponent.VictoryThreshold) return false;
            }
            return false;
        }

        internal int DistrictInvestment(string area, PlayerCardData card)
        {
            if (area == null || card == null || !Pending(area, CombatType.Power) || Prize(area).Threshold <= 0 ||
                card.HasUnconditionalInherentKeyword("迟缓") || _stack.Any(e => e.WonAreaUid == area)) return 0;
            var d = ReadDistrict(area);
            int rival = 3 - _seat;
            if (Claimable(area, d.Mine, d.Theirs) || Claimable(area, d.Theirs, d.Mine)) return 0;
            bool first = _snapshot.FirstPlayerId == _seat;
            int blades = card.GetTotalStrength(first);
            int power = card.Power + (first ? card.FirstStrikePower : 0);
            int eye = card.GetTotalInvestigation(first);
            if (card.EffectDataList?.Any(e => e.MayUseStrengthIconsInOtherContests) == true &&
                !_cards.Any(c => c.Zone == CardZone.CouncilZone && c.ZoneOwnerId == _seat &&
                    c.Counters?.GetValueOrDefault(CouncilMarks.Exposed) > 0))
            {
                eye += blades;
                power += blades;
            }
            if (card.UID?.StartsWith("JC016_", StringComparison.Ordinal) == true &&
                !_field[area].Any(c => c.ControllerId == rival && Character(c))) power++;
            int fame = card.HasUnconditionalInherentKeyword("威名") ? 1 : 0;
            if (card.UID?.StartsWith("BH010_", StringComparison.Ordinal) == true) fame = Math.Max(1, d.OurFame) + 1;
            if (power + blades + fame == 0) return 0;
            var before = ForecastDistrict(area, d);
            var after = ForecastDistrict(area, d, power, blades, eye, fame);
            bool take = after.Owner == _seat && before.Owner != _seat;
            bool deny = before.Owner == rival && after.Owner != rival;
            int bonus = 0;
            if (take) bonus += FinishesThrough(area, _seat) ? 170 : 6 * d.Points;
            if (deny) bonus += FinishesThrough(area, rival) ? 150 : 5 * d.Points;
            if (take || deny || after.Owner != 0) return bonus;
            if (d.Points < 3 || d.Mine + d.Theirs == 0 && d.OurFame == 0) return 0;
            int need = Math.Max(Prize(area).Threshold, d.Theirs + 1) - d.Mine;
            int Turns(int speed) => speed <= 0 ? 9 : (need + speed - 1) / speed;
            if (after.Speed > 0 && Turns(after.Speed) < Turns(before.Speed))
                bonus += (d.Points - 2) * (Turns(after.Speed) <= 2 ? 12 : 5);
            if (blades > 0 && d.OurFame > 0 && d.Blades is >= 0 and <= 1 && !d.SkipBattle &&
                !(d.Elder && d.EnemyEyes > d.Eyes + eye)) bonus += (d.Points - 2) * 5;
            return bonus;
        }
    }
}
