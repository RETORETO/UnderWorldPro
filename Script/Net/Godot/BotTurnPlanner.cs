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
    internal sealed class BotTurnPlanner
    {
        private readonly BotBrain.ActionContext _context;
        private readonly int _mana;
        private readonly List<ZoneCardRef> _hand;
        private readonly PlayerCardData[] _assets;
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
        }

        internal void Add(BotBrain.PlannedAction move, double score)
        {
            if (score > 0 && move.Args.Length > 0) _moves.Add((move, score));
        }

        internal void AddShield(BotBrain.PlannedAction move, string target, double score, BotTactics.ShieldPressure pressure)
        {
            if (score > 0) _shieldMoves.Add((move, target, score, pressure));
        }

        internal void ConsiderGenesisFinish(BotBrain.PlannedAction finish, bool mayAdvance) => _genesis.Add((finish, mayAdvance));

        internal BotBrain.PlannedAction? Select(BotBrain.PlannedAction? fallback, double score)
        {
            var moves = _moves.OrderByDescending(m => m.Score)
                .DistinctBy(m => (m.Action.Kind, Source(m.Action))).Take(24).ToArray();
            var branches = _context.Difficulty == BotDifficulty.Hard ? moves.Take(10).ToArray() : Array.Empty<(BotBrain.PlannedAction Action, double Score)>();
            var genesis = GenesisRoutes();
            double OpportunityCost(BotBrain.PlannedAction move) => GenesisOpportunityCost(move, genesis);
            double best = score - (fallback is { } initial ? OpportunityCost(initial) : 0);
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
                if (value <= best) continue;
                fallback = move.Action;
                best = value;
            }
            foreach (var options in _shieldMoves.ToLookup(move => move.Target))
            {
                var cheapest = options.OrderBy(move => move.Pressure.Expense).ToArray();
                foreach (var finish in options.Where(move => move.Pressure.Removal))
                {
                    int remaining = finish.Pressure.Counters;
                    int expense = finish.Pressure.Expense;
                    int spend = Spend(finish.Action);
                    var used = new HashSet<string> { Source(finish.Action) };
                    BotBrain.PlannedAction? first = null;
                    foreach (var breaker in cheapest)
                    {
                        int cost = Spend(breaker.Action);
                        if (spend + cost > _mana || !used.Add(Source(breaker.Action))) continue;
                        first ??= breaker.Action;
                        spend += cost;
                        expense += breaker.Pressure.Expense;
                        if (--remaining == 0) break;
                    }
                    double payoff = finish.Pressure.Worth - expense;
                    double value = Math.Min(finish.Score + 12, 35 + payoff) -
                        (first is { } opening ? OpportunityCost(opening) : 0);
                    if (remaining != 0 || payoff <= 0 || value <= best) continue;
                    best = value;
                    fallback = first;
                }
            }
            foreach (var line in genesis)
            {
                if (line.Value <= best) continue;
                fallback = line.First;
                best = line.Value;
            }
            return SequenceThreats(fallback, moves);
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
                for (int used = 0; used <= helpers.Length; used++)
                {
                    var selected = helpers.Take(used).ToArray();
                    double tapExpense = selected.Sum(m => m.Loss);
                    int start = progress + selected.Sum(m => m.Amount);
                    string[] sources = selected.Select(m => Source(m.Action)).Prepend(plan).ToArray();
                    int maxPaid = advance || canFundAdvance ? Math.Min(Math.Max(0, 7 - start), _mana + 1 - activation) : 0;
                    for (int paid = 0; paid <= maxPaid; paid++)
                    {
                        int cost = activation + paid;
                        double payoff = Value(start + paid) - tapExpense - cost * 3;
                        if (payoff < 34) continue;
                        var first = used != 0 ? selected[0].Action : paid != 0 ? advanceAction : finish;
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
            retained = routes.Where(r => r.Payment <= mana + (builds ? 0 : r.Funding) &&
                    (!builds || r.Funding == 0) && !r.Sources.Contains(Source(move)) &&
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
            if (_costs.TryGetValue(move.Key, out int amount)) return amount;
            return _costs[move.Key] = ReadCost(move);
        }

        private int ReadCost(BotBrain.PlannedAction move) => move.Kind switch
        {
            PlayerIntent.Kind.EstablishAsset => -1,
            PlayerIntent.Kind.PlayCard => PlayCost(Source(move)),
            PlayerIntent.Kind.RevealCovert => _context.RevealCost?.Invoke(Source(move)) ?? PlayCost(Source(move)),
            PlayerIntent.Kind.DeployCovert or PlayerIntent.Kind.AdvancePlan => 1,
            PlayerIntent.Kind.ActivateAbility when move.Args.Length > 1 =>
                Math.Max(0, _context.AbilityCost?.Invoke(Source(move), move.Args[1]) ?? 0),
            _ => _mana + 1,
        };

        private bool Compatible(BotBrain.PlannedAction first, BotBrain.PlannedAction next)
        {
            if (Spend(first) > _mana || Spend(first) + Spend(next) > _mana) return false;
            return Independent(first, next);
        }

        private bool Compatible(BotBrain.PlannedAction first, BotBrain.PlannedAction middle, BotBrain.PlannedAction last)
        {
            if (Spend(first) + Spend(middle) + Spend(last) > _mana ||
                !Independent(first, last) || !Independent(middle, last)) return false;
            var one = Project(first);
            var two = Project(middle);
            if (one.Target == null || one.Target != two.Target || one.Damage <= 0 || two.Damage <= 0) return true;
            var three = Project(last);
            return one.Target != three.Target && one.Target.Uid != Source(last) ||
                one.Damage + two.Damage < one.Target.CurrentDefense - one.Target.Damage - one.Target.Trauma;
        }

        private bool Independent(BotBrain.PlannedAction first, BotBrain.PlannedAction next)
        {
            if (Source(first) == Source(next)) return false;
            if (first.Kind == next.Kind && first.Kind is PlayerIntent.Kind.EstablishAsset or PlayerIntent.Kind.DeployCovert)
                return false;
            // Do not use a card as a resource for one action and as a declared target for another.
            if (first.Kind == PlayerIntent.Kind.EstablishAsset && next.Args.Skip(1).Contains(Source(first)) ||
                next.Kind == PlayerIntent.Kind.EstablishAsset && first.Args.Skip(1).Contains(Source(next))) return false;
            var opening = Project(first);
            var follow = Project(next);
            if (opening.Target == null) return true;
            if (opening.Removes && (opening.Target.Uid == Source(next) || opening.Target == follow.Target)) return false;
            if (opening.Verb == ActionVerb.Tap && (opening.Target == follow.Target && follow.Verb == ActionVerb.Tap ||
                opening.Target.Uid == Source(next) && Ability(next)?.ActivateCondition?.Contains("横置本", StringComparison.Ordinal) == true))
                return false;
            return opening.Target != follow.Target || opening.Verb != ActionVerb.PreventDamage || follow.Verb != ActionVerb.PreventDamage;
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
                int health = Math.Max(1, opening.Target.CurrentDefense - opening.Target.Damage - opening.Target.Trauma);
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
            if (target == null || target.IsHidden || target.Counters?.GetValueOrDefault(GameMarkers.Shield) > 0) return default;
            int damage = action.Verb == ActionVerb.DealDamage && action.Args?.Any(a => a is "自身" or "创伤" or "不可防止") != true &&
                !_tactics.PreventsDamage(target) && Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out int n) ? n : 0;
            bool leaves = action.Verb is ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.Seal or ActionVerb.Latent ||
                damage > 0 && damage >= target.CurrentDefense - target.Damage - target.Trauma;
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
                    x.card.Card.ExtraCost == null)
                .Select(x => QuickResponseForecast.Describe(BotTactics.CastEffect(x.card.Card), x.card.Cost, "hand:" + x.index))
                .Where(answer => answer != null).Select(answer => answer with { ExpendsEffect = true });
            return (hand == null ? field : field.Concat(hand)).ToArray();
        }

        private sealed record Commitment(BotBrain.PlannedAction Action, PlayerCardData Card, int Cost, string Area, double Value);

        private Commitment Describe(BotBrain.PlannedAction action)
        {
            if (action.Kind is not (PlayerIntent.Kind.PlayCard or PlayerIntent.Kind.RevealCovert) ||
                Template(action) is not { } card) return null;
            string area = action.Kind == PlayerIntent.Kind.RevealCovert
                ? _board.FirstOrDefault(c => c?.Uid == Source(action))?.ZoneDetailId : action.Args.ElementAtOrDefault(1);
            int cost = Spend(action);
            double value = 5 + cost * 2 + card.Strength * 2 + card.Power * 3 + card.Investigation * 2;
            var actions = card.EffectDataList?.Where(effect => effect?.Actions != null).SelectMany(effect => effect.Actions);
            if (actions != null)
                value += actions.Sum(effect => effect?.Verb switch
                {
                    ActionVerb.Draw or ActionVerb.Search => 4,
                    ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.TerminateStackPlay => 5,
                    _ => 0,
                });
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
            if ((ActionVerb)response.Verb == ActionVerb.DealDamage && (response.Damage < card.Defense ||
                !response.Unpreventable && _tactics.IncomingSpiritPreventsDamage(move.Area, card))) return 0;
            double retained = (ActionVerb)response.Verb == ActionVerb.Bounce ? 4 : 0;
            if (card.EffectDataList?.Any(effect => effect?.Timing is EffectTiming.EnterTrigger or EffectTiming.UncoverTrigger) == true)
                retained += 4;
            return Math.Max(0, move.Value - retained);
        }

        private BotBrain.PlannedAction? SequenceThreats(BotBrain.PlannedAction? selected,
            (BotBrain.PlannedAction Action, double Score)[] ranked)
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
                !(spent.ExpendsEffect && answer.SourceUid == spent.SourceUid && answer.EffectId == spent.EffectId);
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
            double bestAdvantage = 2;
            foreach (var row in ranked)
            {
                var alternative = Describe(row.Action);
                if (alternative == null || !Compatible(row.Action, direct) || Baseline(alternative) < 3 ||
                    !replies.Any(reply => Loss(alternative, reply) > 0 || Disrupted(reply, alternative))) continue;
                double value = Sequence(alternative, core);
                double advantage = value - Sequence(core, alternative) + Math.Min(3, Math.Max(0, core.Value - alternative.Value) * 0.08);
                if (advantage <= bestAdvantage || value <= Outcome(core, budget) + 2) continue;
                selected = row.Action;
                bestAdvantage = advantage;
            }
            if (selected?.Key == direct.Key && Retain(core) > Outcome(core, budget) + 3 &&
                !_hand.Any(card => card.Uid != Source(direct) && _context.TemplateOf(card.Uid)?.UID == core.Card.UID))
            {
                foreach (var row in ranked)
                    if (Source(row.Action) != Source(direct) && Describe(row.Action) is { } safer && Outcome(safer, budget) > 3)
                        return row.Action;
                return new BotBrain.PlannedAction { Kind = PlayerIntent.Kind.Pass, Key = "pass", Args = Array.Empty<string>() };
            }
            return selected;
        }
    }
}
