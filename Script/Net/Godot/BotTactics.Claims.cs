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

        internal double CurbLoss(string area, int take, int perspective = 0)
        {
            if (take <= 0) return 0;
            var (mine, enemy) = ClaimMarks(area);
            int player = perspective > 0 ? perspective : _seat;
            if (player != _seat) (mine, enemy) = (enemy, mine);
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
