using System;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal double AnchorMode(int mode)
        {
            bool curbMatters = (_snapshot?.AreaCards ?? new()).Any(area =>
            {
                if (area?.Uid == null) return false;
                var (_, rawEnemy) = Marks(area.Uid);
                if (rawEnemy == 0) return false;
                var (mine, enemy) = ClaimMarks(area.Uid);
                int margin = Pending(area.Uid, CombatType.Power) ? Total(area.Uid, 3 - _seat, CombatType.Power) -
                    Total(area.Uid, _seat, CombatType.Power) : 0;
                int ours = mine + Math.Max(0, -margin), theirs = enemy + Math.Max(0, margin);
                return Claimable(area.Uid, theirs, ours) && !Claimable(area.Uid, theirs - 1, ours);
            });
            bool lateFoe = (_snapshot?.Players?.Any(p => p?.PlayerId == 3 - _seat && p.ScoreTotal >= p.VictoryThreshold - 2) ?? false)
                && (_snapshot?.AreaMarks?.Any(m => (_seat == 1 ? m.P2 : m.P1) > 0) == true);
            return mode == 0 ? (curbMatters || lateFoe ? 30 : 0) : DeckSize(_seat) > 0 ? 10 : -5;
        }

        internal double NightmareLanding(string area)
        {
            if (CardTemplateLookup.ResolveByUid("TK005_mengyan") is not PlayerCardData token) return 0;
            int opponentDomains = _field[area].Where(c => c.ControllerId == 3 - _seat).Sum(c => c.MagicDomains?.Count ?? 0);
            int ownDomains = _field[area].Where(c => c.ControllerId == _seat).Sum(c => c.MagicDomains?.Count ?? 0);
            return Landing(area, token) + (ownDomains + token.MagicDomains.Count > opponentDomains ? 8 : 0) +
                RadioTokenLanding(area, token.Power + token.FirstStrikePower);
        }

        internal double TaskSearch(ZoneCardRef card)
        {
            var template = Template(card);
            if (template?.IsTaskArea != true) return 0;
            bool coreInReserve = _cards.Any(c => c.Zone == CardZone.CoreZone && c.ZoneOwnerId == _seat);
            bool stocked = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat) >= (_player?.HandLimit ?? 7) - 1;
            double priority = IsCard(card, "BH059") && coreInReserve ? 140
                : IsCard(card, "BQ112") ? (stocked || DrawBlocked(_seat) ? 28 : 65)
                : IsCard(card, "BQ114") ? (stocked || DrawBlocked(_seat) ? 65 : 28) : 12;
            bool duplicate = _cards.Any(c => c.Uid != card.Uid && c.ZoneOwnerId == _seat &&
                c.Zone is CardZone.Hand or CardZone.ScoreZone && c.TemplateUid == card.TemplateUid);
            return priority - (duplicate ? 40 : 0);
        }

        internal bool MoveCoreToTask(string moverUid, string taskUid)
        {
            var mover = Find(moverUid);
            string from = mover?.ZoneDetailId;
            if (mover == null || from == null || from == taskUid || taskUid == null) return false;
            var (ours, enemy) = ClaimMarks(taskUid);
            int star = mover.IsTapped ? 0 : Stat(mover, CombatType.Power);
            int theirStrength = Total(taskUid, 3 - _seat, CombatType.Strength), ownStrength = Total(taskUid, _seat, CombatType.Strength);
            if (Pending(taskUid, CombatType.Strength) &&
                theirStrength - ownStrength - (mover.IsTapped ? 0 : Stat(mover, CombatType.Strength)) >= RemainingDefense(mover))
                return false;
            if (Template(Region(taskUid))?.IsTaskArea == true && CoreDeckRule.IsCoreCharacter(Template(mover)) &&
                mover.ControllerId == _seat && CoreContactMoveValue(taskUid) >= 150) return true;
            var (originMine, originEnemy) = ClaimMarks(from);
            int originGap = Total(from, _seat, CombatType.Power) - Total(from, 3 - _seat, CombatType.Power);
            bool keepClaim = Claimable(from, originMine + Math.Max(0, originGap), originEnemy + Math.Max(0, -originGap)) &&
                !Claimable(from, originMine + Math.Max(0, originGap - star), originEnemy + Math.Max(0, star - originGap));
            int gap = Total(taskUid, _seat, CombatType.Power) + star - Total(taskUid, 3 - _seat, CombatType.Power);
            if (Claimable(taskUid, ours + Math.Max(0, gap), enemy + Math.Max(0, -gap)))
                return !keepClaim || ClaimPrize(taskUid, _seat) >= ClaimPrize(from, _seat);
            return !keepClaim && gap > 0;
        }

        internal double TentacleLanding(string area)
        {
            var token = CardTemplateLookup.ResolveByUid("TK010_chushou") as PlayerCardData;
            var region = _snapshot?.AreaCards?.Find(a => a?.Uid == area);
            bool friendlyTask = region?.ControllerId == _seat && Template(region)?.IsTaskArea == true;
            double gain = Landing(area, token);
            return gain + (friendlyTask ? CommandPoint(area, tentacle: true) : 0);
        }

        internal double ShoggothCommandMode(int mode)
        {
            if (mode == 2) return (_snapshot?.AreaCards ?? new()).Where(a => a?.Uid != null)
                .Select(a => TentacleLanding(a.Uid)).Append(12).Max();
            if (mode == 1) return _cards.Any(c => c.ControllerId == _seat && Character(c) && !c.IsTapped &&
                Template(c)?.SubCategories?.Contains("触手") == true) ? 14 : 3;
            var sacrifices = _cards.Where(c => c.ControllerId == _seat && Character(c)).ToArray();
            if (sacrifices.Length <= 1 && CoreOnField != null) return -40;
            return (Renown < 2 ? 18 : 8) + sacrifices.Select(CommandSacrifice).DefaultIfEmpty(-12).Max();
        }
    }
}
