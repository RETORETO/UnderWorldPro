using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private (int Mine, int Enemy) ClaimMarks(string area)
        {
            var mark = _snapshot?.AreaMarks?.Find(m => m?.AreaUid == area);
            int one = mark?.P1ForClaim ?? mark?.P1 ?? 0;
            int two = mark?.P2ForClaim ?? mark?.P2 ?? 0;
            return _seat == 1 ? (one, two) : (two, one);
        }

        private bool Claimable(string area, int claimant, int other)
        {
            int threshold = Prize(area).Threshold;
            return threshold > 0 && claimant >= threshold && claimant > other;
        }

        private double ClaimPrize(string area, int player)
        {
            int ruin = DestructionMarks(area);
            return IsWinningClaim(area, player) ? 95 : Math.Min(45, 7 + ScoreFromClaim(area, player, ruin) * 4 +
                (IsShoggothTask(area, player) ? 10 : 0) + (HasDoomCouncil(player) ? 12 * ruin : 0));
        }

        private int ScoreFromClaim(string area, int player, int ruin)
        {
            int printed = Prize(area).Score;
            return (HasDoomCouncil(player) ? Math.Min(0, printed) : printed) - ruin;
        }

        private double ClaimSwing(string area, int before, int after)
        {
            if (before == after || _stack.Any(entry => entry.WonAreaUid == area)) return 0;
            var (mine, enemy) = ClaimMarks(area);
            if (Claimable(area, mine, enemy) || Claimable(area, enemy, mine)) return 0;
            double Outcome(int gap)
            {
                int ours = mine + Math.Max(0, gap), theirs = enemy + Math.Max(0, -gap);
                if (Claimable(area, ours, theirs)) return ClaimPrize(area, _seat);
                if (Claimable(area, theirs, ours))
                    return -ClaimPrize(area, 3 - _seat) * (IsWinningClaim(area, 3 - _seat) ? 1 : 0.65);
                return 0;
            }
            return Outcome(after) - Outcome(before);
        }

        internal double DistrictConcession(string area)
        {
            int enemy = 3 - _seat;
            if (area == null || !Pending(area, CombatType.Power) || ProjectedClaimant(area) != enemy ||
                IsWinningClaim(area, enemy) || IsWinningClaim(area, _seat)) return 0;
            int lead = Total(area, enemy, CombatType.Power) - Total(area, _seat, CombatType.Power);
            var (mine, theirs) = ClaimMarks(area);
            var (threshold, _) = Prize(area);
            if (lead <= 0 || theirs + lead < threshold || theirs + lead - mine < threshold) return 0;

            double EngineWeight(ZoneCardRef card)
            {
                if (!ActiveFieldCard(card)) return 0;
                int investigation = Stat(card, CombatType.Investigation);
                var template = Template(card);
                bool engine = RefillStrength(template, DrawBlocked(card.ControllerId)) > 0 ||
                    template?.EffectDataList?.Any(effect => effect?.Timing is
                        Script.Data.Effects.EffectTiming.OnTurnStarted or Script.Data.Effects.EffectTiming.OnTurnEnded &&
                        effect.Actions?.Count > 0) == true;
                return investigation <= 0 && !engine ? 0 :
                    investigation * 4 + (engine ? 8 : 0) + Math.Max(0, template?.Cost ?? 0) * 0.6;
            }
            var foe = _snapshot.Players?.Find(p => p?.PlayerId == enemy);
            int points = Math.Max(0, ScoreFromClaim(area, enemy, DestructionMarks(area)));
            int score = foe?.ScoreTotal ?? 0;
            bool race = foe != null && score + points + 2 >= foe.VictoryThreshold;
            double risk = points * (race ? 6 : 4) + Math.Max(0, score - 3) * 2;
            double engineLead = _field[area].Sum(card => (card.ControllerId == _seat ? -1 : 1) * EngineWeight(card));
            return Math.Clamp(engineLead - risk, 0, 30);
        }

        internal double DistrictAttachmentTenure(string area)
        {
            if (area == null) return 0;
            if (_stack.Any(entry => entry.WonAreaUid == area)) return 35;
            var (threshold, _) = Prize(area);
            if (threshold <= 0) return 0;
            var (mine, enemy) = ClaimMarks(area);
            int speed = Math.Abs(Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power));
            if (speed == 0) return 0;
            int remaining = Math.Max(0, threshold - Math.Max(mine, enemy));
            int turns = (remaining + speed - 1) / speed;
            return Math.Max(0, 3 - turns) * 5 + DistrictConcession(area) * 0.5;
        }

        private double MovementClaimSwing(ZoneCardRef role, string destination, bool untap = false)
        {
            string origin = role.ZoneDetailId;
            int Gap(string area) => Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            int before = Gap(origin);
            int ownPower = Stat(role, CombatType.Power) * (role.ControllerId == _seat ? 1 : -1);
            int departure = role.IsTapped ? 0 : ownPower, arrival = role.IsTapped && !untap ? 0 : ownPower;
            if (origin == destination)
                return Pending(origin, CombatType.Power) ? ClaimSwing(origin, before, before + arrival - departure) : 0;
            int followers = _field[origin].Where(card => card.AttachedToUid == role.Uid && !card.IsTapped)
                .Sum(card => Stat(card, CombatType.Power) * (card.ControllerId == _seat ? 1 : -1));
            int after = Gap(destination);
            return (Pending(origin, CombatType.Power) ? ClaimSwing(origin, before, before - departure - followers) : 0)
                + (Pending(destination, CombatType.Power) ? ClaimSwing(destination, after, after + arrival + followers) : 0);
        }

        private int NextRoundClaimMargin(string area, int addedPower = 0)
        {
            if (Prize(area).Threshold <= 0 || ProjectedClaimant(area) != 0) return int.MinValue;
            var (mine, enemy) = ClaimMarks(area);
            if (Pending(area, CombatType.Power))
            {
                int gap = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
                mine += Math.Max(0, gap);
                enemy += Math.Max(0, -gap);
            }
            int ready = _field[area].Where(card => card.ControllerId == _seat).Sum(NextActionPower);
            int opposing = _field[area].Where(card => card.ControllerId == 3 - _seat)
                .Sum(NextActionPower);
            int next = ready + addedPower - opposing;
            return mine + Math.Max(0, next) - Math.Max(Prize(area).Threshold, enemy + Math.Max(0, -next) + 1);
        }

        private bool IsWinningClaim(string area, int player, int? destruction = null)
        {
            int ruin = destruction ?? DestructionMarks(area);
            var owner = _snapshot?.Players?.Find(p => p?.PlayerId == player);
            var foe = _snapshot?.Players?.Find(p => p?.PlayerId == 3 - player);
            int total = (owner?.ScoreTotal ?? 0) + ScoreFromClaim(area, player, ruin);
            return (HasDoomCouncil(player) && CapturedDestruction(player) + ruin >= 3) ||
                (owner != null && total >= owner.VictoryThreshold &&
                    (foe == null || foe.ScoreTotal < foe.VictoryThreshold || total > foe.ScoreTotal)) ||
                (IsShoggothTask(area, player) && (_snapshot.TaskAreaWins?.GetValueOrDefault(player) ?? 0) >= 2);
        }

        private bool IsShoggothTask(string area, int player)
        {
            var areaRef = _snapshot?.AreaCards?.Find(c => c?.Uid == area);
            return CardTemplateLookup.ResolveByUid(areaRef?.TemplateUid) is PlayerCardData data && data.IsTaskArea &&
                _cards.Any(c => c.ControllerId == player && c.Zone == CardZone.CouncilZone &&
                    IsCard(c, "MSBQ02") && !c.PrintedEffectsSuppressed);
        }

        internal double CurbLoss(string area, int take, int perspective = 0, int spent = 0, int opponentSpent = 0)
        {
            if (take <= 0) return 0;
            var (mine, enemy) = ClaimMarks(area);
            int player = perspective > 0 ? perspective : _seat;
            if (player != _seat) (mine, enemy) = (enemy, mine);
            mine = Math.Max(0, mine - spent);
            enemy = Math.Max(0, enemy - opponentSpent);
            int margin = Pending(area, CombatType.Power) ? Total(area, player, CombatType.Power) - Total(area, 3 - player, CombatType.Power) : 0;
            int before = mine + Math.Max(0, margin);
            int foe = enemy + Math.Max(0, -margin);
            int after = Math.Max(0, before - take);
            double loss = take * (margin >= 0 ? 2 : 1);
            if (Claimable(area, before, foe) && !Claimable(area, after, foe)) loss += ClaimPrize(area, player);
            if (!Claimable(area, foe, before) && Claimable(area, foe, after)) loss += ClaimPrize(area, 3 - player);
            return loss;
        }
    }
}
