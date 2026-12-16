using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private bool StagedReveal => (PlanOptions & BotPlanOptions.StagedReveal) != 0;
        private string _revealUid, _revealReason;
        private HashSet<string> _removalChoices;

        internal string StageTrace(BotBrain.PlannedAction move)
        {
            if (_removalChoices?.Contains(move.Key) == true) return "surplus-removal";
            if (move.Kind == PlayerIntent.Kind.RevealCovert && move.Args[0] == _revealUid) return _revealReason;
            return move.Kind == PlayerIntent.Kind.Pass && _revealReason?.StartsWith("surplus-wait-", StringComparison.Ordinal) == true
                ? _revealReason : null;
        }

        private bool RemainingContest(string area) => !_stack.Any(e => e.WonAreaUid == area) &&
            (Pending(area, CombatType.Investigation) || Pending(area, CombatType.Strength) || Pending(area, CombatType.Power));

        // Priority during a contest is AFTER resolution. Skipped steps have no
        // priority window, including skipped power at the preceding location.
        private CombatType? NextAt(string area)
        {
            if (_phase < PreCombat || _phase > CombatPower || _stack.Length != 0) return null;
            int slot = AreaSlot(area);
            if (slot <= 0 || _snapshot.AreaCards.Any(a => a?.Uid != null &&
                AreaSlot(a.Uid) > 0 && AreaSlot(a.Uid) < slot && RemainingContest(a.Uid))) return null;
            if (Pending(area, CombatType.Investigation)) return CombatType.Investigation;
            if (Pending(area, CombatType.Strength)) return CombatType.Strength;
            if (Pending(area, CombatType.Power)) return CombatType.Power;
            return null;
        }

        private bool BreaksTie(int afterCost) =>
            _snapshot.FirstPlayerId == _seat && _player.RemainingTieBreaks > 0 && afterCost >= 1;

        private bool WinsWithBody(string area, PlayerCardData body, CombatType type, int afterCost)
        {
            int gain = PrintedStat(body, type, _snapshot.FirstPlayerId == _seat);
            if (gain <= 0 || !Pending(area, type)) return false;
            int before = Total(area, _seat, type) - Total(area, 3 - _seat, type);
            if (type == CombatType.Investigation && (before > 0 || !CanDrawInCombat)) return false;
            if (type == CombatType.Strength && !_field[area].Any(c => !c.IsHidden && !c.IsCovert &&
                c.ControllerId == 3 - _seat && c.CurrentDefense > 0 && !HasBattleImmunity(c) &&
                !PreventsDamage(c))) return false;
            return before + gain > 0 || before + gain == 0 && BreaksTie(afterCost);
        }

        private double StagedTiming(BotBrain.SpareDeployment plan, ZoneCardRef card, PlayerCardData body)
        {
            const double wait = BotArchetypePolicy.Hold;
            if (body == null || card.IsTapped || NextAt(plan.Area) is not CombatType type) return wait;
            _revealUid = card.Uid;
            string stage = type == CombatType.Investigation ? "draw" : type == CombatType.Strength ? "battle" : "power";
            _revealReason = "surplus-wait-" + stage;
            double Reveal(double score)
            {
                _revealReason = "surplus-" + stage;
                return score;
            }
            if (ClearsDistrict(body))
            {
                double net = DistrictSweep(plan.Area, card.Uid);
                if (net < 0) return wait;
                if (net > 0 && HostileBodies(plan.Area) > 0) return Reveal(155);
            }
            int left = _player.AvailableMana - _snapshot.View.BasicPaidRevealQuotes[plan.Uid];
            if (type != CombatType.Power)
            {
                if (!WinsWithBody(plan.Area, body, type, left)) return wait;
                return Reveal(type == CombatType.Investigation ? 210 : 124);
            }

            // Face-up power replaces the star, including a suppressed star.
            int gain = PrintedStat(body, type, _snapshot.FirstPlayerId == _seat) - Stat(card, type);
            if (gain <= 0) return wait;
            int lead = Total(plan.Area, _seat, type) - Total(plan.Area, 3 - _seat, type);
            double claim = ClaimSwing(plan.Area, lead, lead + gain);
            if (claim > 0 || lead < 0 || lead == 0 && !BreaksTie(left)) return Reveal(105);
            return wait;
        }

        // Check a *currently offered*, targeted play during the action window.
        // The hand and all prices may have changed since covert deployment.
        internal double CompareRemoval(BotBrain.SpareDeployment plan, string key, string sourceUid, string targetUid,
            EffectData effect, int cost, double reserved)
        {
            if (_phase is not (ActionFirst or ActionSecond) || _stack.Length != 0 || !StagedReveal ||
                cost <= 0 || cost > _player.AvailableMana || effect?.Actions is not { Count: 1 } actions ||
                Find(sourceUid) is not { IsHidden: false, Zone: CardZone.Hand } source || source.ZoneOwnerId != _seat ||
                Find(targetUid) is not { IsHidden: false, IsCovert: false, IsTapped: false } target ||
                target.ControllerId != 3 - _seat || target.ZoneDetailId != plan.Area || !Character(target) ||
                _snapshot.View.PlayTargets?.Find(p => p.SourceUid == sourceUid) is not
                    { NormalPlayBlocked: false, ChoicePending: false } play || !play.TargetUids.Contains(targetUid)) return 0;
            var action = actions[0];
            if (action == null || !string.IsNullOrEmpty(action.RequirePredicate) ||
                action.Verb is not (ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.PutCardOnDeckTop or ActionVerb.Tap)
                || action.Verb == ActionVerb.Destroy && HasBattleImmunity(target)) return 0;
            var card = Find(plan.Uid);
            if (!MatchesDeployment(plan, card) || card.IsTapped || Template(card) is not { } body) return 0;
            int reveal = _snapshot.View.BasicPaidRevealQuotes[plan.Uid];
            int ordinaryLeft = _player.AvailableMana - Math.Max(cost, _player.TemporaryMana);
            if (ordinaryLeft >= DelayedReserve(plan)) return 0;
            int left = _player.AvailableMana - _player.TemporaryMana - reveal;
            bool draw = WinsWithBody(plan.Area, body, CombatType.Investigation, left);
            int eyes = Stat(target, CombatType.Investigation);
            int margin = Total(plan.Area, _seat, CombatType.Investigation) -
                Total(plan.Area, 3 - _seat, CombatType.Investigation);
            bool stopsDraw = Pending(plan.Area, CombatType.Investigation) && eyes > 0 && margin < 0 && margin + eyes >= 0;
            bool skipBattle = stopsDraw && !target.PrintedEffectsSuppressed &&
                Template(target)?.EffectDataList?.Any(e => e?.Timing == EffectTiming.OnInvestigationWon &&
                    CardActions(e).Any(a => a.Verb == ActionVerb.SkipAreaCombat && a.Args?.Contains("战斗") == true)) == true;
            bool battle = !skipBattle && WinsWithBody(plan.Area, body, CombatType.Strength, left);
            bool breaksDraw = ordinaryLeft < reveal || ordinaryLeft == reveal && margin +
                PrintedStat(body, CombatType.Investigation, _snapshot.FirstPlayerId == _seat) == 0;
            if (draw && breaksDraw && margin + eyes <= 0) return -145;
            if (!stopsDraw && (draw || battle || Stat(target, CombatType.Strength) == 0 && Stat(target, CombatType.Power) == 0))
                return 0;
            if (ClearsDistrict(body) && DistrictSweep(plan.Area, card.Uid) > 0) return 0;
            (_removalChoices ??= new()).Add(key);
            // Refund only the surplus commitment, leaving other response costs intact.
            return (reserved >= 140 ? 140 : 0) + (skipBattle ? 48 : stopsDraw ? 24 : 0);
        }

        // Use the current host's remaining defense. A mixed attachment which
        // grants combat icons is only a removal against a host it will kill.
        internal bool HarmfulHost(PlayerCardData attachment, string targetUid)
        {
            if (Find(targetUid) is not { IsHidden: false, IsCovert: false, CurrentDefense: > 0 } target ||
                !Character(target) || attachment?.EffectDataList == null) return false;
            foreach (var e in attachment.EffectDataList)
            {
                if (e is not { Timing: EffectTiming.Continuous, GrantToHost: true, ContinuousPrereq: "常驻",
                    PrereqSpec: null, ContinuousGrants.Count: > 0 }) continue;
                int loss = -e.ContinuousGrants.Where(g => g is { Kind: "Attribute", Value: "防御" }).Sum(g => g.Amount);
                if (loss <= 0) continue;
                if (target.ControllerId == _seat && loss >= RemainingDefense(target)) return true;
                if (target.ControllerId == 3 - _seat && loss < RemainingDefense(target) &&
                    e.ContinuousGrants.Any(g => g is { Kind: "Icon", Amount: > 0 })) return true;
            }
            return false;
        }
    }
}
