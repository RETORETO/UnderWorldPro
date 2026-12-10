using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private readonly Dictionary<int, double> _privilegeBaseline = new();

        private double TieBenefit(string area, CombatType type, int first)
        {
            int other = 3 - first;
            if (type == CombatType.Investigation)
                return DrawBlocked(first) || DeckSize(first) <= 1 ? 0 : 9;
            if (type == CombatType.Strength)
            {
                var defenders = _field[area].Where(c => c.ControllerId == other && Character(c) &&
                    !PreventsDamage(c) && !HasBattleImmunity(c)).ToArray();
                return defenders.Length == 0 ? 0 : 6 + defenders.Where(c => RemainingDefense(c) <= 1)
                    .Select(c => Math.Min(20, TraumaBoardValue(c))).DefaultIfEmpty(0).Max();
            }
            var (mine, enemy) = ClaimMarks(area);
            int leading = first == _seat ? mine : enemy;
            int following = first == _seat ? enemy : mine;
            return Claimable(area, leading + 1, following) ? Math.Min(100, 12 + ClaimPrize(area, first)) : 7;
        }

        private double BestPrivilege(int first, string placement = null, PlayerCardData entrant = null, bool covert = false,
            ZoneCardRef replaced = null)
        {
            double best = 0;
            foreach (var area in _snapshot?.AreaCards ?? new())
            {
                if (area?.Uid == null || _stack.Any(entry => entry.WonAreaUid == area.Uid)) continue;
                var (mine, enemy) = ClaimMarks(area.Uid);
                if (Claimable(area.Uid, mine, enemy) || Claimable(area.Uid, enemy, mine)) continue;
                foreach (var type in new[] { CombatType.Investigation, CombatType.Strength, CombatType.Power })
                {
                    if (!Pending(area.Uid, type)) continue;
                    int firstTotal = Total(area.Uid, first, type), otherTotal = Total(area.Uid, 3 - first, type);
                    int add = placement != area.Uid ? 0 : covert ? (type == CombatType.Power ? 1 : 0)
                        : PrintedStat(entrant, type, first == _seat);
                    if (placement == area.Uid && replaced?.IsTapped == true) add = 0;
                    if (replaced?.ZoneDetailId == area.Uid && !replaced.IsTapped) add -= Stat(replaced, type);
                    if (first == _seat) firstTotal += add;
                    else otherTotal += add;
                    if (firstTotal > 0 && firstTotal == otherTotal)
                        best = Math.Max(best, TieBenefit(area.Uid, type, first));
                }
            }
            return best;
        }

        internal double PlacementPrivilege(string area, PlayerCardData card, int cost, int reserve, bool covert = false,
            string replacingUid = null)
        {
            int first = _snapshot?.FirstPlayerId ?? 0;
            if (first is not (1 or 2) || _snapshot.Players?.Find(p => p?.PlayerId == first) is not { } player ||
                player.RemainingTieBreaks <= 0) return 0;
            int payment = first == _seat ? Math.Max(0, cost - player.TemporaryMana) + reserve : 0;
            if (player.AvailableMana - player.TemporaryMana <= payment) return 0;
            if (!_privilegeBaseline.TryGetValue(first, out double before))
                _privilegeBaseline[first] = before = BestPrivilege(first);
            double change = BestPrivilege(first, area, card, covert, Find(replacingUid)) - before;
            return Math.Clamp((first == _seat ? change : -change) * 0.5, -14, 14);
        }

        private bool SavePrivilegeForLater(ChoiceRequest request)
        {
            if (_player?.RemainingTieBreaks != 1 || request.AreaUid == null) return false;
            return BestPrivilege(_seat) > TieBenefit(request.AreaUid, (CombatType)request.CombatTypeValue, _seat) + 6;
        }
    }
}
