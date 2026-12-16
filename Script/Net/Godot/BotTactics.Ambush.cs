using System;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private bool SweepOnly => (PlanOptions & BotPlanOptions.SweepOnly) != 0;
        internal bool PlannedAmbush => (PlanOptions & BotPlanOptions.PlannedAmbush) != 0;

        // The deployed card itself is the persistent plan. Rebuild the budget once per
        // legal decision, never on a proposed (possibly rejected) deploy or a stale UID.
        private sealed record AmbushPlan(string Uid, string Area, PlayerCardData Body, int Price, int Horizon, double Net);
        private AmbushPlan _ambush;
        private bool _ambushChecked;

        internal bool DecisiveStar(string area)
        {
            int gap = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            return ClaimSwing(area, gap, gap + 1) >= 90;
        }

        // Do the known marks already close the district before the paid reveal?
        private bool ExpiresBeforeReveal(string area, int addedPower, int horizon)
        {
            if (horizon == 0) return false;
            if (ProjectedClaimant(area) != 0) return true;
            var (mine, theirs) = ClaimMarks(area);
            int lead = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power) + addedPower;
            return Claimable(area, mine + Math.Max(0, lead) * horizon, theirs) ||
                Claimable(area, theirs + Math.Max(0, -lead) * horizon, mine);
        }

        private bool FlipsStrength(PlayerCardData body, string area)
        {
            int deficit = Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength);
            return body.Cost >= 3 && HostileBodies(area) > 0 && Pending(area, CombatType.Strength) &&
                deficit >= 0 && PrintedStat(body, CombatType.Strength, _snapshot.FirstPlayerId == _seat) > deficit;
        }

        private double PlannedConcealment(ZoneCardRef card, PlayerCardData body, string area, int price,
            BotCurvePlanner curve, int spendable)
        {
            bool sweep = ClearsDistrict(body);
            if (SweepOnly && !sweep) return 0;
            bool canCommit = _snapshot.FirstPlayerId == _seat &&
                _snapshot.Players.Find(p => p.PlayerId == 3 - _seat)?.AvailableMana >= 2;
            if (!sweep)
                return canCommit && body.Cost + price <= spendable && curve.MissingLoyalty(body) == 0 &&
                    FlipsStrength(body, area) && curve.EarlySpend(price + body.Cost) == 0 ? 68 : 0;
            if (DecisiveStar(area)) return 0;
            int delay = curve.AmbushHorizon(body, body.Cost, card.Uid, price);
            if (delay < 0 || ExpiresBeforeReveal(area, 1, delay) ||
                _field[area].Any(c => c.ControllerId == _seat && (Character(c) || c.IsCovert)) ||
                DistrictSweep(area) < 0) return -55;
            int enemies = HostileBodies(area);
            if (delay == 0)
            {
                // A clear already worth casting face up should not pay the premium.
                if (!canCommit || body.Cost + price > spendable || enemies != 1) return -32;
                return 172;
            }
            if (price > 1 || curve.EarlySpend(price) > 0 || curve.CanCastNow(card.Uid, spendable) ||
                enemies == 0 || _cards.Any(c => c.ControllerId == _seat && c.IsCovert && !c.IsHidden &&
                    c.Zone == CardZone.AreaZone && ClearsDistrict(Template(c)))) return -46;
            return (delay == 1 ? 82 : 56) + Math.Min(24, DistrictSweep(area)) + (AreaSlot(area) == 1 ? 6 : 0);
        }

        private AmbushPlan CurrentAmbush(BotCurvePlanner curve)
        {
            if (_ambushChecked) return _ambush;
            _ambushChecked = true;
            foreach (var card in _cards)
            {
                if (card.ControllerId != _seat || !card.IsCovert || card.IsHidden ||
                    card.Zone != CardZone.AreaZone || card.IsTapped || card.Uid == null) continue;
                var body = Template(card);
                if (!ClearsDistrict(body) || !AmbushWindow(card, body) || HasPendingEnemyTarget(card.Uid)) continue;
                string area = card.ZoneDetailId;
                double net = DistrictSweep(area, card.Uid);
                if (net <= 0 || HostileBodies(area) == 0) continue;
                // A negative quote includes missing loyalty. Project only a visible deficit.
                // After establishing the asset the server must issue a new payable quote.
                if (_snapshot.View.BasicPaidRevealQuotes?.TryGetValue(card.Uid, out int quote) != true) continue;
                if (quote < 0)
                {
                    if (curve.MissingLoyalty(body) == 0) continue;
                    quote = body.Cost;
                }
                int delay = curve.AmbushHorizon(body, quote, null);
                if (delay < 0 || ExpiresBeforeReveal(area, 0, delay) ||
                    delay > 0 && curve.MissingLoyalty(body) == 0 && quote <= NextRoundMana(_seat) ||
                    delay == 0 && _snapshot.View.PayableRevealUids?.Contains(card.Uid) != true) continue;
                if (_ambush == null || delay < _ambush.Horizon || delay == _ambush.Horizon && net > _ambush.Net)
                    _ambush = new AmbushPlan(card.Uid, area, body, quote, delay, net);
            }
            return _ambush;
        }

        internal double AmbushFollowUp(BotCurvePlanner curve, string uid, string area, bool body, bool establish)
        {
            if (!PlannedAmbush || curve == null || CurrentAmbush(curve) is not { } plan) return 0;
            if (body && area == plan.Area) return -52;
            if (plan.Horizon == 0) return 0;
            int delay = establish ? curve.AmbushHorizon(plan.Body, plan.Price, null, firstAsset: uid)
                : curve.AmbushHorizon(plan.Body, plan.Price, uid);
            if (delay < 0 || delay > plan.Horizon) return establish ? -54 : -36;
            if (!establish) return 0;
            return plan.Horizon == 1 && _player.AvailableMana + 1 >= plan.Price ? 88 : 14;
        }

        private double? PlannedReveal(ZoneCardRef card, PlayerCardData body)
        {
            string area = card.ZoneDetailId;
            bool sweep = ClearsDistrict(body);
            if (!sweep && (SweepOnly || !FlipsStrength(body, area))) return null;
            int slot = AreaSlot(area);
            bool window = _phase == PreCombat && slot == 1 ||
                _phase == CombatPower && slot == _snapshot.CombatAreaNo + 1 ||
                _phase is CombatInvestigation or CombatStrength && slot == _snapshot.CombatAreaNo;
            if (!window || _stack.Length > 0) return BotArchetypePolicy.Hold;
            if (!sweep) return 48;
            double net = DistrictSweep(area, card.Uid);
            if (net > 0 && HostileBodies(area) > 0) return 72 + Math.Min(80, net * 2);
            // A vacated district frees the budget. Do not destroy allies for an empty ambush.
            return net == 0 && DecisiveStar(area) ? 64 : BotArchetypePolicy.Hold;
        }

        private int FundedAmbushReserve(string source)
        {
            if (_phase > CombatPower || _stack.Length != 0 ||
                _snapshot.View?.PayableRevealUids is not { Count: > 0 } payable) return 0;
            int reserve = 0;
            foreach (string uid in payable)
            {
                if (uid == source || Find(uid) is not { IsHidden: false } card ||
                    _snapshot.View.BasicPaidRevealQuotes?.TryGetValue(uid, out int price) != true ||
                    price <= reserve || price > _player.AvailableMana - _player.TemporaryMana ||
                    HasPendingEnemyTarget(uid)) continue;
                var body = Template(card);
                string area = card.ZoneDetailId;
                if (!AmbushWindow(card, body) || !Pending(area, CombatType.Power) || HostileBodies(area) == 0) continue;
                if (ClearsDistrict(body) ? DistrictSweep(area, uid) > 0 : !SweepOnly && FlipsStrength(body, area))
                    reserve = price;
            }
            return reserve;
        }
    }
}
