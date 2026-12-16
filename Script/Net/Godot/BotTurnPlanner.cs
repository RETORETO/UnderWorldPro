using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;

namespace Script.Net.Godot
{
    /// <summary>Ranks legal first steps by what they leave available once priority returns.</summary>
    internal sealed partial class BotTurnPlanner
    {
        private readonly BotBrain.ActionContext _context;
        private readonly int _mana;
        private readonly List<ZoneCardRef> _hand;
        private readonly PlayerCardData[] _assets;
        private readonly string[] _readyAssets;
        private readonly BotTactics _tactics;
        private readonly IReadOnlyList<ZoneCardRef> _board;
        private readonly GameSnapshot _snapshot;
        private readonly int _opponentSeat;
        private readonly List<(BotBrain.PlannedAction Finish, bool MayAdvance)> _genesis = new();
        private readonly IReadOnlyList<string> _advanceable;
        private readonly Dictionary<string, Step> _steps = new();
        private readonly Dictionary<string, int> _costs = new();
        private readonly List<(BotBrain.PlannedAction Action, double Score)> _moves = new();
        private readonly List<(BotBrain.PlannedAction Action, string Target, double Score, BotTactics.ShieldPressure Pressure)>
            _shieldMoves = new();

        internal BotTurnPlanner(GameSnapshot snapshot, int seat, int mana, List<ZoneCardRef> hand, BotBrain.ActionContext context,
            BotTactics tactics)
        {
            _context = context;
            _snapshot = snapshot;
            _opponentSeat = 3 - seat;
            _mana = mana;
            _hand = hand;
            _tactics = tactics;
            _board = snapshot.Zones ?? new List<ZoneCardRef>();
            _advanceable = snapshot.View?.AdvancePlanUids ?? new List<string>();
            _assets = snapshot.Zones?.Where(c => c?.Zone == CardZone.AssetZone && c.ZoneOwnerId == seat)
                .Select(c => context.TemplateOf(c.Uid)).Where(c => c != null).ToArray() ?? Array.Empty<PlayerCardData>();
            _readyAssets = _board.Where(c => c?.Zone == CardZone.AssetZone && c.ZoneOwnerId == seat && !c.IsTapped)
                .Select(c => c.Uid).OfType<string>().ToArray();
        }

        internal (BotBrain.PlannedAction Action, double Score) Add(BotBrain.PlannedAction move, double score,
            Func<BotBrain.PlannedAction, double> reserve = null,
            Func<BotBrain.PlannedAction, double, double, double> adjust = null, double reserved = 0)
        {
            if (move.Args.Length == 0) return (move, score);
            if (move.Kind == PlayerIntent.Kind.DeployCovert && (_tactics.PlanOptions & BotPlanOptions.Spare) != 0)
                (_covertOffers ??= new())[(Source(move), move.Args[1])] = move;
            var best = (Action: move, Score: double.NegativeInfinity);
            void Register(BotBrain.PlannedAction action, double value)
            {
                double variantReserve = reserve?.Invoke(action) ?? 0;
                value -= variantReserve;
                if (adjust != null) value = adjust(action, value, reserved + variantReserve);
                if (value > best.Score) best = (action, value);
                if (value > 0) _moves.Add((action, value));
            }
            if (move.CoreRenown is int preferred && CoreQuote(move) is { } core)
            {
                Register(move, score);
                for (int renown = core.MinRenown; renown <= core.MaxRenown; renown++)
                {
                    if (renown == preferred) continue;
                    var variant = move;
                    variant.CoreRenown = renown;
                    Register(variant, score - Math.Abs(renown - preferred) * 2);
                }
                return best;
            }
            if (move.ActivationMaterials != null || PaymentQuote(move)?.PaymentOptions is not { Count: > 0 } options)
            {
                Register(move, score);
                return best;
            }
            var plans = _tactics.ActivationPlans(Source(move), move.Args[1], move.Args.ElementAtOrDefault(2), options).ToArray();
            if (plans.Length == 0) return (move, double.NegativeInfinity);
            double minimum = plans.Min(plan => plan.Loss);
            foreach (var plan in plans)
            {
                var action = move;
                action.ActivationMaterials = plan.Materials;
                action.VariableMana = plan.Variable;
                Register(action, score - (plan.Loss - minimum) * 0.35);
            }
            return best;
        }

        internal void AddShield(BotBrain.PlannedAction move, string target, double score, BotTactics.ShieldPressure pressure)
        {
            if (score > 0) _shieldMoves.Add((move, target, score, pressure));
        }

        internal void ConsiderGenesisFinish(BotBrain.PlannedAction finish, bool mayAdvance) => _genesis.Add((finish, mayAdvance));

        internal BotBrain.PlannedAction? Select(BotBrain.PlannedAction? fallback, double score,
            Dictionary<string, BotBrain.PlanTrace> trace = null)
        {
            var moves = _moves.OrderByDescending(m => m.Score)
                .GroupBy(m => (m.Action.Kind, Source(m.Action)))
                .SelectMany(group => group.Take(group.First().Action.ActivationMaterials != null ||
                    group.First().Action.CoreRenown.HasValue ? 4 : 2))
                .OrderByDescending(m => m.Score).Take(24).ToArray();
            var branches = _context.Difficulty == BotDifficulty.Hard ? moves.Take(10).ToArray() : Array.Empty<(BotBrain.PlannedAction Action, double Score)>();
            var genesis = GenesisRoutes();
            double OpportunityCost(BotBrain.PlannedAction move) => GenesisOpportunityCost(move, genesis);
            if (fallback is { ActivationMaterials: null } original)
            {
                var quoted = moves.FirstOrDefault(row => row.Action.Key == original.Key && row.Action.ActivationMaterials != null);
                if (quoted.Action.ActivationMaterials != null) fallback = quoted.Action;
            }
            double best = score - (fallback is { } initial ? OpportunityCost(initial) : 0);
            if (trace != null && fallback is { Key: not null } firstOffer)
                trace[firstOffer.Key] = new BotBrain.PlanTrace(best, null);
            void RecordPlan(BotBrain.PlannedAction move, double value)
            {
                if (trace != null && move.Key != null && value >= (trace.GetValueOrDefault(move.Key)?.PlanScore ?? double.NegativeInfinity))
                    trace[move.Key] = new BotBrain.PlanTrace(value, null);
            }
            foreach (var move in moves)
            {
                double lookAhead = moves.Where(next => Compatible(move.Action, next.Action))
                    .Select(next => Continuation(move.Action, next.Action, next.Score) +
                        branches.Where(last => Compatible(move.Action, next.Action, last.Action))
                            .Select(last => Math.Min(13, Continuation(next.Action, last.Action, last.Score) * 0.6))
                            .DefaultIfEmpty(0).Max()).DefaultIfEmpty(0).Max();
                if (move.Action.Kind == PlayerIntent.Kind.EstablishAsset)
                    lookAhead = Math.Max(lookAhead, UnlocksHand(move.Action));
                double route = genesis.Where(line => line.First.Key == move.Action.Key).Select(line => line.Value)
                    .DefaultIfEmpty(0).Max();
                double value = Math.Max(move.Score + lookAhead - OpportunityCost(move.Action), route);
                RecordPlan(move.Action, value);
                if (value <= best) continue;
                fallback = move.Action;
                best = value;
            }
            foreach (var options in _shieldMoves.ToLookup(move => move.Target))
            {
                var cheapest = options.OrderBy(move => move.Pressure.Expense).ToArray();
                foreach (var finish in options.Where(move => move.Pressure.Removal))
                {
                    int count = finish.Pressure.Counters;
                    int budget = _mana - Spend(finish.Action);
                    var available = cheapest.Where(move => Source(move.Action) != Source(finish.Action))
                        .GroupBy(move => Source(move.Action)).ToArray();
                    if (count > available.Length || budget < 0) continue;
                    var routes = new Dictionary<(int Count, int Cost), (int Expense, BotBrain.PlannedAction? First)>
                    {
                        [(0, 0)] = (finish.Pressure.Expense, null),
                    };
                    foreach (var source in available)
                    {
                        foreach (var (paid, route) in routes.Where(pair => pair.Key.Count < count).ToArray())
                            foreach (var breaker in source)
                            {
                                var key = (paid.Count + 1, paid.Cost + Spend(breaker.Action));
                                int expense = route.Expense + breaker.Pressure.Expense;
                                if (key.Item2 > budget || routes.TryGetValue(key, out var existing) && existing.Expense <= expense)
                                    continue;
                                routes[key] = (expense, route.First ?? breaker.Action);
                            }
                    }
                    var chosen = routes.Where(pair => pair.Key.Count == count).OrderBy(pair => pair.Value.Expense)
                        .ThenBy(pair => pair.Key.Cost).Select(pair => pair.Value).FirstOrDefault();
                    if (chosen.First is not { } first) continue;
                    double payoff = finish.Pressure.Worth - chosen.Expense;
                    double value = Math.Min(finish.Score + 12, 35 + payoff) -
                        OpportunityCost(first);
                    if (payoff <= 0) continue;
                    _context.ObserveCandidate?.Invoke(first);
                    RecordPlan(first, value);
                    if (value <= best) continue;
                    best = value;
                    fallback = first;
                }
            }
            foreach (var line in genesis)
            {
                // A legal first step can enter through a route without a standalone offer.
                _context.ObserveCandidate?.Invoke(line.First);
                RecordPlan(line.First, line.Value);
                if (line.Value <= best) continue;
                fallback = line.First;
                best = line.Value;
            }
            var selected = SequenceThreats(fallback, moves, trace);
            if (selected?.Key == fallback?.Key) selected = SequenceDeployment(selected, best, moves, trace);
            return _covertOffers == null ? selected : SpendSurplus(selected, trace);
        }

        private sealed record GenesisRoute(BotBrain.PlannedAction First, double Value, double Utility, int Payment,
            int Funding, string[] Sources);

        private GenesisRoute[] GenesisRoutes()
        {
            if (_genesis.Count == 0) return Array.Empty<GenesisRoute>();
            var routes = new List<GenesisRoute>();
            var values = new Dictionary<int, double>();
            double Value(int progress)
            {
                if (values.TryGetValue(progress, out double score)) return score;
                return values[progress] = _tactics.GenesisRouteValue(progress);
            }
            var assets = _moves.Where(m => m.Action.Kind == PlayerIntent.Kind.EstablishAsset).ToArray();
            foreach (var (finish, mayAdvance) in _genesis)
            {
                string plan = Source(finish);
                int progress = _tactics.GenesisProgress(plan);
                int activation = Spend(finish);
                bool advance = mayAdvance && _advanceable.Contains(plan);
                bool canFundAdvance = mayAdvance && _mana == 0 && _board.Any(c => c?.Uid == plan && c.Zone == CardZone.AttachedZone &&
                    _board.Any(host => host?.Uid == c.AttachedToUid && host?.Zone == CardZone.CouncilZone && host.ControllerId == c.ControllerId));
                var advanceAction = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.AdvancePlan, Key = "advance:" + plan,
                    Args = new[] { plan } };
                var helpers = _moves.Where(m => m.Action.Args.Length >= 3 && m.Action.Args[2] == plan && Spend(m.Action) == 0)
                    .Select(m => (m.Action, Amount: AdvanceSupport(m.Action), Loss: _tactics.ProgressTapLoss(Source(m.Action))))
                    .Where(m => m.Amount > 0).OrderBy(m => m.Loss / m.Amount).ThenByDescending(m => m.Amount)
                    .DistinctBy(m => Source(m.Action)).Take(7).ToArray();
                var options = new List<GenesisRoute>();
                for (int mask = 0; mask < (1 << helpers.Length); mask++)
                {
                    var selected = helpers.Where((_, index) => (mask & (1 << index)) != 0).ToArray();
                    double tapExpense = selected.Sum(m => m.Loss);
                    int start = progress + selected.Sum(m => m.Amount);
                    string[] sources = selected.Select(m => Source(m.Action)).Prepend(plan).ToArray();
                    int maxPaid = advance || canFundAdvance ? Math.Min(Math.Max(0, 7 - start), _mana + 1 - activation) : 0;
                    for (int paid = 0; paid <= maxPaid; paid++)
                    {
                        int cost = activation + paid;
                        double payoff = Value(start + paid) - tapExpense - cost * 3;
                        if (payoff < 34) continue;
                        var first = selected.Length != 0 ? selected[0].Action : paid != 0 ? advanceAction : finish;
                        if (cost <= _mana)
                        {
                            options.Add(new GenesisRoute(first, payoff + 42, payoff, cost, 0, sources));
                            continue;
                        }
                        if (cost != _mana + 1 || assets.Length == 0) continue;
                        double bestAsset = assets.Max(m => m.Score);
                        foreach (var asset in assets)
                            options.Add(new GenesisRoute(asset.Action, payoff + 42 + asset.Score - bestAsset,
                                payoff, cost, 1, sources.Append(Source(asset.Action)).ToArray()));
                    }
                }
                double bestCurrent = options.Where(r => r.Funding == 0).Select(r => r.Utility).DefaultIfEmpty(0).Max();
                routes.AddRange(options.Where(route => (route.Funding == 0 || route.Utility > bestCurrent + 5) &&
                    !options.Any(other => other.Payment < route.Payment && other.Utility + 5 >= route.Utility &&
                        other.Sources.All(route.Sources.Contains))));
            }
            return routes.ToArray();
        }

        private int AdvanceSupport(BotBrain.PlannedAction move)
        {
            var effect = Ability(move);
            if (effect?.ActivateCondition?.Contains("横置本", StringComparison.Ordinal) != true ||
                effect.Actions is not { Count: 1 } actions || actions[0] is not
                    { Verb: ActionVerb.AdvancePlan, Optional: false, ThenDependent: false } action ||
                !string.IsNullOrEmpty(action.RequirePredicate) || action.Args?.ElementAtOrDefault(1) == "自身") return 0;
            return Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out int amount) ? Math.Max(0, amount) : 1;
        }

        private double GenesisOpportunityCost(BotBrain.PlannedAction move, GenesisRoute[] routes)
        {
            if (routes.Length == 0) return 0;
            double best = routes.Max(r => r.Utility);
            double retained = routes.Where(r => r.First.Key == move.Key).Select(r => r.Utility).DefaultIfEmpty(0).Max();
            if (retained > 0) return best - retained;
            if (move.Kind == PlayerIntent.Kind.Pass) return best;
            var opening = Project(move);
            int mana = _mana - Spend(move);
            bool builds = move.Kind == PlayerIntent.Kind.EstablishAsset;
            var ability = Ability(move);
            bool usesSource = move.Kind != PlayerIntent.Kind.ActivateAbility || ability == null ||
                ability.ActivateCondition?.Contains("横置本", StringComparison.Ordinal) == true ||
                ability.ActivateCondition?.Contains("牺牲本", StringComparison.Ordinal) == true ||
                ability.Actions?.Any(action => action?.Args?.FirstOrDefault() == "自身" &&
                    action.Verb is ActionVerb.Bounce or ActionVerb.Destroy or ActionVerb.Latent or ActionVerb.MoveToZone) == true;
            retained = routes.Where(r => r.Payment <= mana + (builds ? 0 : r.Funding) &&
                    (!builds || r.Funding == 0) && (!usesSource || !r.Sources.Contains(Source(move))) &&
                    (opening.Target == null || !r.Sources.Contains(opening.Target.Uid) ||
                        !opening.Removes && opening.Verb != ActionVerb.Tap))
                .Select(r => r.Utility).DefaultIfEmpty(0).Max();
            return best - retained;
        }

        private static string Source(BotBrain.PlannedAction move) => move.Args[0];

        private PlayerCardData Template(BotBrain.PlannedAction move) => _context.TemplateOf(Source(move));

        private int PlayCost(string uid) => Math.Max(0, _context.PlayCost?.Invoke(uid) ?? _context.TemplateOf(uid)?.Cost ?? 0);

        private int Spend(BotBrain.PlannedAction move)
        {
            if (move.Key == null) return ReadCost(move);
            if (move.VariableMana.HasValue || move.CoreRenown.HasValue) return ReadCost(move);
            if (_costs.TryGetValue(move.Key, out int amount)) return amount;
            return _costs[move.Key] = ReadCost(move);
        }

        private int ReadCost(BotBrain.PlannedAction move) => move.Kind switch
        {
            PlayerIntent.Kind.EstablishAsset => -1,
            PlayerIntent.Kind.PlayCard when move.SacrificeUids != null => move.SacrificePrice,
            PlayerIntent.Kind.PlayCard when move.CoreRenown is int renown && CoreQuote(move) is { } core =>
                core.OrdinaryMana + core.RestTotal - renown,
            PlayerIntent.Kind.PlayCard => TargetPayment(move) ?? PlayCost(Source(move)),
            PlayerIntent.Kind.RevealCovert => _context.RevealCost?.Invoke(Source(move)) ?? PlayCost(Source(move)),
            PlayerIntent.Kind.DeployCovert or PlayerIntent.Kind.AdvancePlan => 1,
            PlayerIntent.Kind.ActivateAbility when move.Args.Length > 1 =>
                (PaymentQuote(move)?.ManaPayment ?? Math.Max(0, _context.AbilityCost?.Invoke(Source(move), move.Args[1]) ?? 0))
                + (move.VariableMana ?? 0),
            _ => _mana + 1,
        };

        private bool Compatible(BotBrain.PlannedAction first, BotBrain.PlannedAction next)
        {
            if (!ManaRemains(first, next) ||
                !CanForecastPayment(first) || !CanForecastPayment(next)) return false;
            return Independent(first, next) && CountersRemain(first, next);
        }

        private bool Compatible(BotBrain.PlannedAction first, BotBrain.PlannedAction middle, BotBrain.PlannedAction last)
        {
            if (!ManaRemains(first, middle, last) ||
                !CanForecastPayment(last) || !Independent(first, last) || !Independent(middle, last) ||
                !CountersRemain(first, middle, last)) return false;
            var one = Project(first);
            var two = Project(middle);
            if (one.Target == null || one.Target != two.Target || one.Damage <= 0 || two.Damage <= 0) return true;
            var three = Project(last);
            return one.Target != three.Target && one.Target.Uid != Source(last) ||
                one.Damage + two.Damage < one.Target.CurrentDefense - one.Target.Damage;
        }

        private bool Independent(BotBrain.PlannedAction first, BotBrain.PlannedAction next)
        {
            if (Source(first) == Source(next)) return false;
            if (first.SacrificeUids?.Any(uid => uid == Source(next) || next.Args.Skip(1).Contains(uid) ||
                next.SacrificeUids?.Contains(uid) == true) == true ||
                next.SacrificeUids?.Any(uid => uid == Source(first) && first.Kind == PlayerIntent.Kind.EstablishAsset) == true)
                return false;
            if (first.Kind == next.Kind && first.Kind is PlayerIntent.Kind.EstablishAsset or PlayerIntent.Kind.DeployCovert)
                return false;
            // Do not use a card as a resource for one action and as a declared target for another.
            if (first.Kind == PlayerIntent.Kind.EstablishAsset && next.Args.Skip(1).Contains(Source(first)) ||
                next.Kind == PlayerIntent.Kind.EstablishAsset && first.Args.Skip(1).Contains(Source(next))) return false;
            var opening = Project(first);
            var follow = Project(next);
            var firstPayments = FixedPayments(first);
            var nextPayments = FixedPayments(next);
            if (firstPayments != null && firstPayments.Any(payment => payment.Verb != ActionVerb.RemoveCounter &&
                (payment.Uid == Source(next) || (payment.Verb != ActionVerb.Tap && next.Args.Skip(1).Contains(payment.Uid)) ||
                 nextPayments?.Any(p => p.Uid == payment.Uid) == true))) return false;
            if (nextPayments != null && nextPayments.Any(payment =>
                first.Kind == PlayerIntent.Kind.EstablishAsset && payment.Uid == Source(first) ||
                opening.Target?.Uid == payment.Uid && (opening.Removes || opening.Verb == ActionVerb.Tap && payment.Verb == ActionVerb.Tap)))
                return false;
            if (opening.Target == null) return true;
            if (opening.Removes && (opening.Target.Uid == Source(next) || opening.Target == follow.Target)) return false;
            if (opening.Verb == ActionVerb.Tap && (opening.Target == follow.Target && follow.Verb == ActionVerb.Tap ||
                opening.Target.Uid == Source(next) && Ability(next)?.ActivateCondition?.Contains("横置本", StringComparison.Ordinal) == true))
                return false;
            return opening.Target != follow.Target || opening.Verb != ActionVerb.PreventDamage || follow.Verb != ActionVerb.PreventDamage;
        }

        private bool CanForecastPayment(BotBrain.PlannedAction move)
        {
            if (move.SacrificeUids != null) return true;
            if (move.CoreRenown.HasValue) return true;
            if (move.Kind == PlayerIntent.Kind.PlayCard && _snapshot.View?.PlayTargets?.Any(row =>
                row?.SourceUid == Source(move) && row.CorePayment?.RestTotal > 0) == true) return false;
            if (move.Kind == PlayerIntent.Kind.PlayCard && TargetPayment(move).HasValue) return true;
            if (move.Kind is PlayerIntent.Kind.PlayCard or PlayerIntent.Kind.RevealCovert)
                return Template(move)?.ExtraCost == null;
            if (move.ActivationMaterials != null) return true;
            var ability = Ability(move);
            if (FixedPayments(move) != null) return true;
            return ability == null || (!ability.VariableManaCost &&
                (ability.RenownCost == 0 && ability.RenownAltCost == 0 || PaymentQuote(move) != null) &&
                ability.ActivateCondition?.Contains("牺牲本", StringComparison.Ordinal) != true &&
                ability.CardCost == null && ability.SacrificeCost == null &&
                ability.SacrificeManyCost == null && ability.CounterCost == null &&
                string.IsNullOrEmpty(ability.TapCharacterCostFilter));
        }

        private List<ActivationPaymentSnap> FixedPayments(BotBrain.PlannedAction move) =>
            move.SacrificeUids != null ? move.SacrificeUids.Select(uid => new ActivationPaymentSnap(uid, ActionVerb.Sacrifice)).ToList() :
            move.ActivationMaterials != null ? move.ActivationMaterials.Values.SelectMany(cards => cards).ToList() :
            move.Kind == PlayerIntent.Kind.ActivateAbility && move.Args.Length > 1
                ? PaymentQuote(move)?.FixedPayment
                : null;

        private ActivationAbilitySnap PaymentQuote(BotBrain.PlannedAction move) =>
            move.Kind == PlayerIntent.Kind.ActivateAbility && move.Args.Length > 1
                ? _snapshot.View?.ActivationAbilities?.Find(row => row.SourceUid == Source(move) && row.EffectId == move.Args[1])
                : null;

        private CorePaymentSnap CoreQuote(BotBrain.PlannedAction move) =>
            _snapshot.View?.PlayTargets?.Find(row => row.SourceUid == Source(move))?.CorePayment;

        private bool CountersRemain(params BotBrain.PlannedAction[] moves)
        {
            int renown = 0;
            int available = _board.Where(card => card?.Zone == CardZone.CouncilZone && card.ControllerId == _tactics.Seat)
                .Sum(card => card.Counters?.GetValueOrDefault(EffectEngine.RenownMarker) ?? 0);
            foreach (var move in moves)
            {
                var quote = PaymentQuote(move);
                renown += (quote?.RenownPayment ?? 0) + (move.CoreRenown ?? 0);
                if (renown > available) return false;
            }
            var payments = moves.SelectMany(move => (IEnumerable<ActivationPaymentSnap>)FixedPayments(move) ?? Array.Empty<ActivationPaymentSnap>());
            return payments.Where(payment => payment.Verb == ActionVerb.RemoveCounter)
                .GroupBy(payment => (payment.Uid, payment.Marker)).All(group =>
                    group.Sum(payment => payment.Count) <= (_board.FirstOrDefault(card => card?.Uid == group.Key.Uid)
                        ?.Counters?.GetValueOrDefault(group.Key.Marker) ?? 0));
        }

        private bool ManaRemains(params BotBrain.PlannedAction[] moves)
        {
            if (Spend(moves[0]) > _mana || moves.Sum(Spend) > _mana) return false;
            if (_readyAssets.Length == 0 || !moves.Any(move => FixedPayments(move)?.Any(payment =>
                payment.Verb != ActionVerb.RemoveCounter && _readyAssets.Contains(payment.Uid)) == true)) return true;
            var ready = _readyAssets.ToList();
            int temporary = _snapshot.Players?.Find(p => p?.PlayerId == _tactics.Seat)?.TemporaryMana ?? 0;
            int reserved = Math.Max(0, ready.Count + temporary - _mana);
            foreach (var move in moves)
            {
                if (move.Kind == PlayerIntent.Kind.EstablishAsset) { ready.Add(Source(move)); continue; }
                int cost = Spend(move);
                if (cost > temporary + ready.Count - reserved) return false;
                int fromPool = Math.Min(cost, temporary);
                temporary -= fromPool;
                ready.RemoveRange(0, cost - fromPool);
                if (FixedPayments(move) is { } payments)
                    foreach (var payment in payments.Where(payment => payment.Verb != ActionVerb.RemoveCounter))
                        ready.Remove(payment.Uid);
            }
            return true;
        }

        private int? TargetPayment(BotBrain.PlannedAction move)
        {
            if (move.Args.Length < 3 || move.Args[2] == null) return null;
            var costs = _snapshot.View?.PlayTargets?.Find(entry => entry.SourceUid == Source(move))?.TargetCosts;
            return costs?.TryGetValue(move.Args[2], out int cost) == true ? cost : null;
        }

        private double Continuation(BotBrain.PlannedAction first, BotBrain.PlannedAction next, double score)
        {
            double value = Math.Min(19, score * 0.23);
            if (first.Kind == PlayerIntent.Kind.PlayCard && next.Kind == PlayerIntent.Kind.PlayCard
                && Template(first)?.UID?.StartsWith("XG001_", StringComparison.Ordinal) == true
                && !_tactics.DrawBlocked(_tactics.Seat) && _tactics.LibraryBudget() > 1
                && Template(next)?.SubCategories.Contains("法术") == true)
                value += 17;
            var opening = Project(first);
            var follow = Project(next);
            if (opening.Target != null && opening.Target == follow.Target && opening.Damage > 0 && follow.Damage > 0)
            {
                int health = Math.Max(1, opening.Target.CurrentDefense - opening.Target.Damage);
                if (opening.Damage < health && follow.Damage < health && opening.Damage + follow.Damage >= health)
                    value += Math.Min(20, 8 + opening.Target.CurrentPower * 2 + opening.Target.CurrentStrength);
            }
            return value;
        }

        private EffectData Ability(BotBrain.PlannedAction move) => move.Kind == PlayerIntent.Kind.ActivateAbility && move.Args.Length >= 2
            ? _context.AbilityOf?.Invoke(Source(move), move.Args[1]) : null;

        private readonly record struct Step(ZoneCardRef Target, ActionVerb Verb, int Damage, bool Removes);

        private Step Project(BotBrain.PlannedAction move)
        {
            if (move.Key == null) return ReadStep(move);
            if (_steps.TryGetValue(move.Key, out var step)) return step;
            return _steps[move.Key] = ReadStep(move);
        }

        private Step ReadStep(BotBrain.PlannedAction move)
        {
            if (move.Args.Length < 3 || move.Args[2] == null) return default;
            var effect = move.Kind == PlayerIntent.Kind.PlayCard ? BotTactics.CastEffect(Template(move)) : Ability(move);
            if (effect?.Modes?.Count is > 0 || effect?.Actions is not { Count: 1 } actions ||
                actions[0] is not { Optional: false, ThenDependent: false, MassInArea: false } action ||
                !string.IsNullOrEmpty(action.RequirePredicate) || !string.IsNullOrEmpty(action.PerTargetValueExpr)) return default;
            var target = _board.FirstOrDefault(card => card?.Uid == move.Args[2]);
            if (target == null || target.IsHidden || !target.ShieldTriggerBlocked && target.Counters?.GetValueOrDefault(GameMarkers.Shield) > 0)
                return default;
            bool trauma = action.Args?.Contains("创伤") == true;
            int damage = action.Verb == ActionVerb.DealDamage && action.Args?.Any(a => a is "自身" or "结附宿主") != true &&
                (trauma ? !_tactics.PreventsTrauma(target) : action.Args?.Contains("不可防止") == true || !_tactics.PreventsDamage(target)) &&
                Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out int n) ? n : 0;
            bool leaves = action.Verb is ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.Seal or ActionVerb.Latent ||
                damage > 0 && damage >= target.CurrentDefense - target.Damage;
            bool eternal = target.GrantedKeywords?.Contains("永恒") == true || !target.PrintedEffectsSuppressed &&
                _context.TemplateOf(target.Uid)?.HasUnconditionalInherentKeyword("永恒") == true;
            return new Step(target, action.Verb, damage, leaves && !eternal);
        }

        private double UnlocksHand(BotBrain.PlannedAction move)
        {
            var newAsset = Template(move);
            if (newAsset == null) return 0;
            return _hand.Where(card => card.Uid != Source(move)).Select(card =>
            {
                var template = _context.TemplateOf(card.Uid);
                if (template == null || template.Cost < 0 || template.CannotBePlayedNormally || template.PlayFromGraveyardOnly
                    || !template.CategoryFlag.HasFlag(CardCategory.Character)) return 0;
                int cost = PlayCost(card.Uid);
                if (cost > _mana + 1 || !HasLoyalty(template, newAsset)
                    || cost <= _mana && HasLoyalty(template, null)) return 0;
                return Math.Min(34, 18 + template.Strength * 2 + template.Power * 3 + template.Investigation);
            }).DefaultIfEmpty(0).Max();
        }

        private bool HasLoyalty(PlayerCardData card, PlayerCardData newAsset)
        {
            bool colors = card.ColorLoyaltyRequirements?.All(need => need == null
                || _assets.Count(a => a.Colors.Contains(need.Color))
                    + (newAsset?.Colors.Contains(need.Color) == true ? 1 : 0) >= need.Amount) != false;
            return colors && card.DomainLoyaltyRequirements?.All(need => need == null
                || _assets.Count(a => a.MagicDomains.Contains(need.Domain))
                    + (newAsset?.MagicDomains.Contains(need.Domain) == true ? 1 : 0) >= need.Amount) != false;
        }

        private QuickResponseSnap[] KnownAnswers(int enemyMana)
        {
            var field = _snapshot.View?.OpponentQuickResponses ?? new List<QuickResponseSnap>();
            var hand = _context.Opponent?.Hand.Select((card, index) => (card, index))
                .Where(x => x.card.Cost >= 0 && x.card.Cost <= enemyMana && !x.card.BlockedByLoyalty &&
                    (x.card.Card.CanPlayAsResponse() || x.card.GrantedQuickPlay) && !x.card.Card.CannotBePlayedNormally &&
                    x.card.Card.ExtraCost == null &&
                    (!x.card.Card.LimitToActionPhaseOnly || _snapshot.CurrentPhase is
                        (int)TurnManager.TurnPhase.ActionFirst or (int)TurnManager.TurnPhase.ActionSecond))
                .SelectMany(x => x.card.Card.EffectDataList.Where(effect => effect?.Timing == EffectTiming.OnSorceryCast)
                    .SelectMany(effect => QuickResponseForecast.Describe(effect, x.card.Cost, "hand:" + x.index)))
                .Select(answer => answer with { ExpendsEffect = true });
            return (hand == null ? field : field.Concat(hand)).Where(answer => answer.Cost <= enemyMana).ToArray();
        }

        private sealed record Commitment(BotBrain.PlannedAction Action, PlayerCardData Card, int Cost, string Area, double Value);

        private Commitment Describe(BotBrain.PlannedAction action)
        {
            if (action.Kind is not (PlayerIntent.Kind.PlayCard or PlayerIntent.Kind.RevealCovert) ||
                Template(action) is not { } card || card.ExtraCost != null) return null;
            string area = action.Kind == PlayerIntent.Kind.RevealCovert
                ? _board.FirstOrDefault(c => c?.Uid == Source(action))?.ZoneDetailId : action.Args.ElementAtOrDefault(1);
            int cost = Spend(action);
            double value = 5 + cost * 2 + card.Strength * 2 + card.Power * 3 + card.Investigation * 2;
            var effects = card.EffectDataList?.Where(effect => effect != null);
            if (effects != null)
                value += effects.Sum(effect => BotTactics.CardActions(effect).Any(action => action != null) ?
                    effect.Modes?.Count > 0 ? effect.Modes.Select((_, index) =>
                        effect.ActionsFor(index).Sum(ActionValue)).DefaultIfEmpty(0).Max()
                    : effect.Actions.Sum(ActionValue) : 0);
            int ActionValue(EffectAction effect) => effect?.Verb switch
                {
                    ActionVerb.Draw when !_tactics.DrawBlocked(_tactics.Seat) => _hand.Count < 4 ? 4 : 2,
                    ActionVerb.Search => _hand.Count < 4 ? 4 : 2,
                    ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.TerminateStackPlay => 5,
                    _ => 0,
                };
            if (Project(action) is { Removes: true, Target: { } removed })
                value += removed.CurrentStrength + removed.CurrentPower * 2;
            return new Commitment(action, card, cost, area, value);
        }

        private double ResponseLoss(Commitment move, QuickResponseSnap response)
        {
            var card = move.Card;
            bool character = card.CategoryFlag.HasFlag(CardCategory.Character);
            bool attachment = card.CategoryFlag.HasFlag(CardCategory.Attachment);
            bool spell = card.CategoryFlag.HasFlag(CardCategory.Sorcery);
            if (card.EffectDataList?.Any(effect => effect?.CannotBeRespondedTo == true ||
                effect?.PlayTiming == PlayTiming.NonResponsive) == true || response.LocalArea != null && response.LocalArea != move.Area)
                return 0;
            if (response.Filter is "类别:角色" && !character || response.Filter is "类别:附属" && !attachment ||
                response.Filter is "类别:事务" && !spell) return 0;
            bool stackCard = (TargetKind)response.TargetKind == TargetKind.StackCard;
            if (stackCard && card.EffectDataList?.Any(effect => effect?.PreventStackTermination == true) == true) return 0;
            if (!stackCard && ((TargetKind)response.TargetKind == TargetKind.Character && !character ||
                (TargetKind)response.TargetKind == TargetKind.Attachment && !attachment ||
                card.HasUnconditionalInherentKeyword("屏障") || card.HasUnconditionalInherentKeyword("永恒"))) return 0;
            foreach (var rule in response.Restrictions ?? Array.Empty<int>())
            {
                if ((TargetRestriction)rule == TargetRestriction.Tapped && (stackCard ||
                    !card.HasUnconditionalInherentKeyword("迟缓") &&
                    !(move.Action.Kind == PlayerIntent.Kind.RevealCovert && _board.Any(c => c?.Uid == Source(move.Action) && c.IsTapped))))
                    return 0;
                bool hasSubtype = !string.IsNullOrEmpty(response.Parameter) && card.SubCategories.Contains(response.Parameter);
                if ((TargetRestriction)rule is TargetRestriction.StaticSubCategory or TargetRestriction.CurrentSubCategory && !hasSubtype ||
                    (TargetRestriction)rule is TargetRestriction.NotStaticSubCategory or TargetRestriction.NotCurrentSubCategory && hasSubtype)
                    return 0;
            }
            if (stackCard) return move.Action.Kind == PlayerIntent.Kind.PlayCard ? move.Value : 0;
            var revealed = move.Action.Kind == PlayerIntent.Kind.RevealCovert
                ? _board.FirstOrDefault(c => c?.Uid == Source(move.Action)) : null;
            if (!response.Uncounterable && revealed is { ShieldTriggerBlocked: false } &&
                revealed.Counters?.GetValueOrDefault(GameMarkers.Shield) > 0) return 0;
            if ((ActionVerb)response.Verb == ActionVerb.DealDamage)
            {
                if (response.Damage < Math.Max(1, card.Defense - (revealed?.Trauma ?? 0) - (revealed?.Damage ?? 0))) return 0;
                if (response.Trauma ? _tactics.PreventsTrauma(revealed)
                    : !response.Unpreventable && (revealed?.HasDamageShield == true ||
                        _tactics.IncomingSpiritPreventsDamage(move.Area, card))) return 0;
            }
            double retained = (ActionVerb)response.Verb == ActionVerb.Bounce ? 4 : 0;
            if (card.EffectDataList?.Any(effect => effect?.Timing is EffectTiming.EnterTrigger or EffectTiming.UncoverTrigger) == true)
                retained += 4;
            return Math.Max(0, move.Value - retained);
        }

        private BotBrain.PlannedAction? SequenceDeployment(BotBrain.PlannedAction? selected, double score,
            (BotBrain.PlannedAction Action, double Score)[] ranked, Dictionary<string, BotBrain.PlanTrace> trace)
        {
            if (score >= 95 || selected is not { Kind: PlayerIntent.Kind.PlayCard } play ||
                !_hand.Any(card => card.Uid == Source(play)) || Template(play) is not { } card)
                return selected;
            double improvement = _tactics.DeploymentDelayValue(card, play.Args.ElementAtOrDefault(1));
            if (improvement <= 4) return selected;
            var other = ranked.Where(row => !row.Action.Args.Contains(Source(play))).Select(row => (BotBrain.PlannedAction?)row.Action)
                .FirstOrDefault() ?? new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.Pass, Key = "pass", Args = Array.Empty<string>() };
            if (trace != null && other.Key != null)
                trace[other.Key] = new BotBrain.PlanTrace(trace.GetValueOrDefault(other.Key)?.PlanScore, null,
                    "retain-for-next-action", DirectUtility: null, FollowUpUtility: improvement);
            return other;
        }

        private BotBrain.PlannedAction? SequenceThreats(BotBrain.PlannedAction? selected,
            (BotBrain.PlannedAction Action, double Score)[] ranked, Dictionary<string, BotBrain.PlanTrace> trace)
        {
            if (selected is not { } direct || Describe(direct) is not { } core) return selected;
            int budget = _context.Opponent?.Mana ?? _snapshot.Players?.Find(p => p?.PlayerId == _opponentSeat)?.AvailableMana ?? 0;
            var replies = KnownAnswers(budget);
            var projections = new Dictionary<(string, QuickResponseSnap), double>();
            double Loss(Commitment move, QuickResponseSnap response)
            {
                var key = (move.Action.Key ?? Source(move.Action), response);
                if (projections.TryGetValue(key, out double loss)) return loss;
                return projections[key] = ResponseLoss(move, response);
            }
            if (!replies.Any(reply => Loss(core, reply) > 0)) return selected;

            bool StillReady(QuickResponseSnap answer, QuickResponseSnap spent) => spent == null ||
                (answer.TapSourceUid == null || answer.TapSourceUid != spent.TapSourceUid) &&
                !(spent.ExpendsEffect && answer.SourceUid == spent.SourceUid &&
                    (answer.EffectId == spent.EffectId || spent.SourceUid.StartsWith("hand:", StringComparison.Ordinal)));
            double Baseline(Commitment move) => move.Value - move.Cost * 2;
            double AfterAnswer(Commitment move, QuickResponseSnap reply) => Baseline(move) -
                Math.Max(0, Loss(move, reply) - reply.Cost * 1.6 - (reply.SourceUid.StartsWith("hand:", StringComparison.Ordinal) ? 3 : 1));
            bool Disrupted(QuickResponseSnap response, Commitment opener)
            {
                if (opener == null) return false;
                var step = Project(opener.Action);
                return step.Target != null && (step.Removes && step.Target.Uid == response.SourceUid ||
                    (step.Removes || step.Verb == ActionVerb.Tap) && step.Target.Uid == response.TapSourceUid);
            }
            double Outcome(Commitment move, int mana, QuickResponseSnap spent = null, Commitment resolved = null) => replies
                .Where(reply => reply.Cost <= mana && StillReady(reply, spent) && !Disrupted(reply, resolved))
                .Select(reply => AfterAnswer(move, reply)).DefaultIfEmpty(Baseline(move)).Min();
            int boardDeficit = Math.Max(0, _board.Where(c => c is { Zone: CardZone.AreaZone, IsHidden: false, IsCovert: false })
                .Sum(c => (c.ControllerId == _opponentSeat ? 1 : -1) * (c.CurrentPower * 2 + c.CurrentStrength + c.CurrentInvestigation)));
            double Retain(Commitment move) => Math.Max(0, move.Value * 0.28 -
                (_snapshot.FirstPlayerId == _opponentSeat ? 8 : 5) - boardDeficit * 0.45);
            double Sequence(Commitment first, Commitment second) => replies
                .Where(reply => reply.Cost <= budget && Loss(first, reply) > 0)
                .Select(reply => AfterAnswer(first, reply) + Outcome(second, budget - reply.Cost, reply))
                .Append(Baseline(first) + Math.Max(Retain(second), Outcome(second, budget, resolved: first))).Min();
            double directUtility = Outcome(core, budget);
            double bestUtility = directUtility;
            void Record(BotBrain.PlannedAction move, string decision, double? advantage, double? utility)
            {
                if (trace == null || move.Key == null) return;
                double? plan = trace.GetValueOrDefault(move.Key)?.PlanScore;
                trace[move.Key] = new BotBrain.PlanTrace(plan, advantage, decision, directUtility, utility);
            }
            Record(direct, "direct", null, null);
            foreach (var row in ranked)
            {
                var alternative = Describe(row.Action);
                if (alternative == null || !Compatible(row.Action, direct) || Baseline(alternative) < 3 ||
                    !replies.Any(reply => Loss(alternative, reply) > 0 || Disrupted(reply, alternative))) continue;
                double value = Sequence(alternative, core);
                double advantage = value - Sequence(core, alternative) + Math.Min(3, Math.Max(0, core.Value - alternative.Value) * 0.08);
                Record(row.Action, "other-threat-first", advantage, value);
                if (advantage <= 2 || value <= bestUtility + 2) continue;
                selected = row.Action;
                bestUtility = value;
            }
            if (selected?.Key == direct.Key && Retain(core) > Outcome(core, budget) + 3 &&
                !_hand.Any(card => card.Uid != Source(direct) && _context.TemplateOf(card.Uid)?.UID == core.Card.UID))
            {
                foreach (var row in ranked)
                    if (!row.Action.Args.Contains(Source(direct)) &&
                        (Describe(row.Action) is { } safer && Outcome(safer, budget) > 3 ||
                            row.Action.Kind is PlayerIntent.Kind.EstablishAsset or PlayerIntent.Kind.AdvancePlan &&
                            Spend(row.Action) <= _mana))
                    {
                        Record(row.Action, "retain-core", null, Retain(core));
                        return row.Action;
                    }
                var pass = new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.Pass, Key = "pass", Args = Array.Empty<string>() };
                Record(pass, "retain-core", null, Retain(core));
                return pass;
            }
            return selected;
        }
    }
}
