using System;
using System.Linq;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal BotBrain.PlannedAction Pivot(BotBrain.PlannedAction pass,
            System.Collections.Generic.IEnumerable<(BotBrain.PlannedAction Action, double Score)> offers)
        {
            int best = 0;
            var pick = pass;
            foreach (var action in offers.OrderByDescending(o => o.Score)
                .ThenBy(o => string.Join("|", o.Action.Args ?? Array.Empty<string>()), StringComparer.Ordinal)
                .Select(o => o.Action))
            {
                if (action.Args is not { Length: >= 2 } args || action.SacrificeUids != null ||
                    action.ActivationMaterials != null || action.VariableMana != null ||
                    action.ActivationArea != null || action.ActivationPayload != null ||
                    action.CoreRenown != null || action.DelayedPlay != null) continue;
                int rank = action.Kind == PlayerIntent.Kind.ActivateAbility &&
                    args[1] == "XQ029_1_GainDarkEyeRenownThenDeckBottom" ? PivotPriority(args[0], false)
                    : action.Kind == PlayerIntent.Kind.PlayCard && args.Length == 3 &&
                      IsCard(Find(args[0]), "JC078") ? PivotPriority(args[2], true) : 0;
                if (rank <= best) continue;
                best = rank;
                pick = action;
            }
            return pick;
        }

        internal int PivotPriority(string uid, bool shield)
        {
            var c = Find(uid);
            if (_stack.Length != 0 || c == null || c.ControllerId != _seat || c.IsTapped ||
                !Character(c) || string.IsNullOrEmpty(c.ZoneDetailId) || _player.AvailableMana < 1)
                return 0;
            string area = c.ZoneDetailId;
            bool investigation = BeforeLocalContest(area, CombatType.Investigation);
            if (shield)
            {
                if (!BeforeLocalContest(area, CombatType.Strength) || PreventsDamage(c) ||
                    HasBattleImmunity(c) || BattleLoss(c) < RemainingDefense(c)) return 0;
            }
            else if (!IsCard(c, "XQ029") || c.PrintedEffectsSuppressed ||
                     !investigation && !BeforeLocalContest(area, CombatType.Power)) return 0;
            int enemy = 3 - _seat;
            int gap = Total(area, _seat, CombatType.Investigation) - Total(area, enemy, CombatType.Investigation);
            bool draw = !shield && investigation && gap == 0 && !DrawBlocked(_seat) &&
                _cards.Count(z => z.ZoneOwnerId == _seat && z.Zone == Script.Enums.CardZone.Deck) > 1;
            if (!Pending(area, CombatType.Power)) return draw ? 1 : 0;

            var (mine, theirs) = ClaimMarks(area);
            if (Prize(area).Threshold <= 0 || Claimable(area,mine,theirs) || Claimable(area,theirs,mine))
                return 0;
            bool Famous(ZoneCardRef z) => Character(z) && !z.IsTapped &&
                (z.GrantedKeywords?.Contains("声望") == true ||
                 !z.PrintedEffectsSuppressed && Template(z)?.HasInherentKeyword("声望") == true);
            int Difference(Func<ZoneCardRef,bool> has) => _field[area].Where(has)
                .Sum(z => z.ControllerId == _seat ? 1 : -1);
            int renown = Difference(Famous);
            int power = Total(area, _seat, CombatType.Power) - Total(area, enemy, CombatType.Power);
            int Winner(int strength, int fame)
            {
                int a = mine + Math.Max(0,strength), z = theirs + Math.Max(0,-strength);
                if (Claimable(area,a,z)) return _seat;
                if (Claimable(area,z,a)) return enemy;
                if (fame > 0 && Claimable(area,a+1,z)) return _seat;
                if (fame < 0 && Claimable(area,z+1,a)) return enemy;
                return 0;
            }
            int before = Winner(power,renown);
            int after = Winner(power,renown + (Famous(c) ? 0 : 1));
            if (shield)
            {
                int clocks = Difference(z => Character(z) && !z.IsTapped &&
                    !z.PrintedEffectsSuppressed && IsCard(z,"JC045"));
                before = Winner(power - Stat(c,CombatType.Power) + clocks, renown - (Famous(c) ? 1 : 0));
                after = Winner(power,renown);
            }
            bool take = before != _seat && after == _seat;
            bool deny = before == enemy && after != enemy;
            if (take && (IsWinningClaim(area,_seat) || AnglicanFinish(area,0))) return 5;
            if (deny && IsWinningClaim(area,enemy)) return 4;
            if (shield) return (take || deny) && Prize(area).Score > 0 ? 3 : 0;
            return draw && !take && !deny ? 1 : 0;
        }
    }
}
