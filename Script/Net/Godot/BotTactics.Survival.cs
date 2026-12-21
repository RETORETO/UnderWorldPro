using System;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    [Flags]
    internal enum SurvivalTrial { None = 0, Maneuver = 1, Shield = 2, Peace = 4 }

    internal sealed partial class BotTactics
    {
        internal SurvivalTrial Survival { get; init; }
        internal bool Trial(SurvivalTrial option) => (Survival & option) != 0;

        internal bool PendingFriendlyGate(string target) =>
            target != null && Find(target)?.ControllerId == _seat &&
            _stack.Any(e => !e.FaceDown && (e.ControllerId > 0 ? e.ControllerId : e.OwnerId) == _seat &&
                (e.EffectId == "JC006_1_BounceDomainCharacter" ||
                 e.SourceTemplateUid?.StartsWith("JC006_", StringComparison.Ordinal) == true ||
                 IsCard(Find(e.SourceUid), "JC006")) &&
                e.Targets?.Any(t => t.CardUid == target) == true && !ProjectedStack.Skipped.Contains(e));

        // Public upper bound for one destination, never a simultaneous board total.
        private bool Mobile(ZoneCardRef c) => c.ControllerId == 3 - _seat && !c.IsHidden && !c.IsCovert &&
            c.Zone == CardZone.AreaZone && c.ZoneDetailId != null && !c.IsTapped && Character(c) &&
            (c.GrantedKeywords?.Contains("机动") == true || Template(c)?.EffectDataList?.Any(e =>
                e?.Timing == EffectTiming.ManeuverTrigger && e.Actions?.Any(a => a?.Verb == ActionVerb.Move) == true) == true);

        internal int ManeuverRisk(string area)
        {
            if (area == null || !Pending(area, CombatType.Strength)) return 0;
            int incoming = 0;
            if (_phase <= PreCombat)
                foreach (var c in _cards)
                {
                    if (c.ZoneDetailId == area || !Mobile(c)) continue;
                    // PreCombat has already collected moves. Count only unresolved moves to this area.
                    if (_phase == PreCombat && !_stack.Any(e => e.SourceUid == c.Uid && !e.FaceDown &&
                        e.Targets?.Any(t => t.AreaUid == area) == true && !ProjectedStack.Skipped.Contains(e))) continue;
                    incoming += Math.Max(0, Stat(c, CombatType.Strength));
                }
            return Math.Max(0, Total(area, 3 - _seat, CombatType.Strength) + incoming -
                Total(area, _seat, CombatType.Strength));
        }

        private int SeekerRisk(string area) => Trial(SurvivalTrial.Maneuver) ? ManeuverRisk(area) : BattleRisk(area);

        internal bool ShieldStart(string area, int remaining, Func<string, int?> quote)
        {
            if (!Trial(SurvivalTrial.Shield) || Silver || SorceryLocked || remaining < 0 ||
                _phase > PreCombat || LibraryBudget() < 2 || SeekerRisk(area) < 2) return false;
            return _cards.Any(c => OwnHandCard(c, "JC078") && MeetsLoyalty(Template(c)) &&
                (quote?.Invoke(c.Uid) ?? Template(c)?.Cost ?? -1) is int price && price >= 0 && price <= remaining);
        }

        // Peace is action-only. Protect the covert body until combat ends if
        // one visible mobile attacker accounts for the lethal swing.
        internal bool PeaceSetup(ZoneCardRef key)
        {
            if (!Trial(SurvivalTrial.Peace) || key == null || !IsCard(key, "XG001") || Silver ||
                !key.IsCovert || SorceryLocked || MustRace() || LibraryBudget() < 2 ||
                !_cards.Any(c => OwnHandCard(c, "BQ073") && MeetsLoyalty(Template(c)))) return false;
            var area = key.ZoneDetailId;
            if (area == null || (_phase < EndCleanup && ProjectedClaimant(area) != 0)) return false;
            int blades = Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength);
            int largest = 0;
            foreach (var c in _cards.Where(Mobile))
            {
                int n = Stat(c, CombatType.Strength);
                if (c.ZoneDetailId != area) blades += n;
                largest = Math.Max(largest, n);
            }
            return largest > 0 && blades >= 2 && blades - largest < 2;
        }
    }
}
