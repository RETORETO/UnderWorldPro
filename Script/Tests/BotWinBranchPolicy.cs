using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Script.Net;
using Script.IO;
using Script.Net.Godot;
using static Script.Net.Godot.BotBrain;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Tests
{
    // Only SeededBotMatchTests opts in. The normal BOT and choice path are unchanged.
    internal sealed partial class BotWinBranchPolicy : IExploration
    {
        public sealed record Packet(int Index, int Turn, int Phase, int Area, string State, string CandidateSet,
            string Original, string BaseKind, string[] BaseArgs, string Pick, string AltKind, string[] AltArgs,
            string Family, string Context, bool Selected);
        public sealed record Input(string Mode, int Seat, Packet Target, Dictionary<string, double> Weights,
            int StartTurn = 0, bool ContestOnly = false, int Rotation = 0, string Trial = null);
        // Frozen layers are offline policies only. They cannot inject a target or a replay action.
        private sealed record Layer(int Seat, int StartTurn, int Rotation, string Trial, Dictionary<string,double> Weights);
        private readonly List<BotWinBranchPolicy> _parents = new();
        private BotWinBranchPolicy _opponent;
        internal IExploration ForSeat(int seat) => seat == Seat ? this : _opponent;
        private readonly Input _input;
        private readonly Func<int> _index;
        private readonly string _file;
        private readonly List<Packet> _rows = new();
        private bool _used;
        private BotWinBranchPolicy(Input input, Func<int> index, string file)
            => (_input, _index, _file) = (input, index, file);
        public int Seat => _input.Seat;
        public bool PreserveBaseline => true;
        internal bool TimingTrial => _input.Mode.StartsWith("timing-", StringComparison.Ordinal);

        internal static BotWinBranchPolicy Open(BotExperiment experiment, Func<int> index, string control = null)
        {
            var file = control ?? Environment.GetEnvironmentVariable("UW_WIN_BRANCH");
            if (file == null) return null;
            if (experiment == null || !experiment.Full || experiment.Purpose is not ("training" or "evaluation"))
                throw new InvalidDataException("Win branch requires a frozen full offline experiment");
            var input = JsonSerializer.Deserialize<Input>(File.ReadAllText(file));
            if (input.Seat is not (1 or 2) || input.Mode is not ("timing-chain" or "timing-route" or "timing-route-replay" or "timing-flip-only" or "timing-last-card" or "timing-reserve" or "timing-pivot" or "timing-return" or "timing-future" or "timing-budget" or "timing-safe" or "timing-stack" or "timing-eye" or "timing-cover" or "timing-collect" or "timing-same" or "timing-alternate" or "collect" or "alternate" or "same" or "policy" or "mark-collect" or "mark-early" or "mark-late" or "mark-same" or "mark-policy") ||
                (input.Mode is "timing-route-replay" or "timing-flip-only" or "timing-last-card" or "timing-reserve" or "timing-same" or "timing-alternate" or "alternate" or "same" or "mark-early" or "mark-late" or "mark-same") != (input.Target != null) ||
                (input.Mode is "policy" or "mark-policy") != (input.Weights != null))
                throw new InvalidDataException("Invalid win branch config");
            var branch = new BotWinBranchPolicy(input, index, file);
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            if (document.RootElement.TryGetProperty("Frozen", out var frozen))
            {
                foreach (var layer in frozen.Deserialize<Layer[]>())
                {
                    if (layer.Seat is not (1 or 2) || layer.StartTurn < 1 || layer.Rotation < 0 ||
                        layer.Trial is not ("instant" or "eye" or "battle" or "adapt" or "hold" or "quick" or "greenArea") ||
                        layer.Weights == null) throw new InvalidDataException("Invalid frozen layer");
                    var owner = layer.Seat == input.Seat ? branch : branch._opponent ??=
                        new BotWinBranchPolicy(new Input("policy", layer.Seat, null, new(), int.MaxValue), index, file);
                    owner._parents.Add(new BotWinBranchPolicy(new Input("policy", layer.Seat, null,
                        layer.Weights, layer.StartTurn, Rotation: layer.Rotation, Trial: layer.Trial), index, file));
                }
            }
            return branch;
        }

        internal void Save()
        {
            if (_parents.Count > 0 || _opponent != null)
                File.WriteAllText(_file + ".frozen", JsonSerializer.Serialize(
                    _parents.Concat(_opponent?._parents ?? new()).Select(p =>
                        new { p.Seat, Fired = p._rows.Any(x => x.Selected) })));
            if (_input.Trial!=null) File.WriteAllText(_file+".steps",JsonSerializer.Serialize(_steps));
            File.WriteAllText(_file + ".result", JsonSerializer.Serialize(_rows));
        }
        public string[] Mulligan(IReadOnlyList<ZoneCardRef> hand, string[] normal) => normal;
        public ChoiceResult SelectChoice(GameSnapshot snapshot, int seat, ChoiceRequest request, ChoiceResult normal) => normal;

        private static bool Simple(PlannedAction a) => a.Kind is Kind.Pass or Kind.PlayCard or Kind.ActivateAbility
            or Kind.EstablishAsset or Kind.RevealCovert or Kind.DeployCovert &&
            a.SacrificeUids == null && a.ActivationMaterials == null && a.VariableMana == null &&
            a.ActivationArea == null && a.ActivationPayload == null && a.CoreRenown == null && a.DelayedPlay == null;
        private static string Key(PlannedAction a) =>
            JsonSerializer.Serialize(new { Kind = a.Kind.ToString(), Args = a.Args ?? Array.Empty<string>() });
        private static string Hash(string value) => BotExperiment.Hash(System.Text.Encoding.UTF8.GetBytes(value));
        private static bool Same(PlannedAction a, PlannedAction b) => Key(a) == Key(b);
        private static string Family(PlannedAction a, PlannedAction b)
        {
            if (a.Kind == Kind.EstablishAsset || b.Kind == Kind.EstablishAsset) return "economy";
            if (a.Kind == b.Kind || a.Kind == Kind.DeployCovert || b.Kind == Kind.DeployCovert) return "deployment";
            if (a.Kind == Kind.Pass || b.Kind == Kind.Pass || a.Kind == Kind.ActivateAbility || b.Kind == Kind.ActivateAbility)
                return "response";
            return "deployment";
        }
        private static int Cost(PlannedAction action, Dictionary<string, ZoneCardRef> cards)
        {
            if (action.Kind is not (Kind.PlayCard or Kind.RevealCovert)) return 0;
            return Template(action, cards) is { } t ? t.Cost : -1;
        }
        private static Script.Data.Cards.PlayerCardData Template(PlannedAction action, Dictionary<string, ZoneCardRef> cards)
            => action.Args is { Length: > 0 } && cards.TryGetValue(action.Args[0], out var card) && card.TemplateUid != null
                ? CardTemplateLookup.ResolveByUid(card.TemplateUid) as Script.Data.Cards.PlayerCardData : null;

        public PlannedAction Select(GameSnapshot s, int seat, PlannedAction normal,
            IReadOnlyList<(PlannedAction Action, double Score)> offers)
        {
            // Resolve a running continuation first. Earlier accepted decisions have priority.
            foreach (var parent in _parents)
                if (parent._sequenceUid != null) return parent.Select(s, seat, normal, offers);
            if (_sequenceUid == null)
                foreach (var parent in _parents)
                {
                    var prior = parent.Select(s, seat, normal, offers);
                    if (prior.Key != normal.Key) return prior;
                }
            if (seat==Seat && _sequenceUid!=null) return ContinueSequence(s,seat,normal,offers);
            if (seat != Seat || _used || (!_input.Mode.StartsWith("mark-", StringComparison.Ordinal) && (!Simple(normal) || offers.Count < 2)) ||
                (_input.Target != null && _reserved == null && _deferredIndex == null && _index() != _input.Target.Index)) return normal;
            var cards = s.Zones.Concat(s.AreaCards).Where(x => x.Uid != null && !x.IsHidden)
                .GroupBy(x => x.Uid).ToDictionary(x => x.Key, x => x.First());
            var own = s.Players.Single(x => x.PlayerId == seat);
            var other = s.Players.Single(x => x.PlayerId != seat);
            var baseline = Key(normal);
            var alternatives = offers.Where(x => Simple(x.Action) && !Same(normal, x.Action))
                .GroupBy(x => Key(x.Action)).Select(x => x.First())
                .Where(x => double.IsFinite(x.Score) || x.Action.Kind != normal.Kind)
                .OrderByDescending(x => x.Score).ThenBy(x => Key(x.Action), StringComparer.Ordinal)
                .Take(TimingTrial || _input.StartTurn>0 ? int.MaxValue : 24).ToArray();
            if (alternatives.Length == 0 && !_input.Mode.StartsWith("mark-", StringComparison.Ordinal)) return normal;
            string state = null, candidateSet = null, isolatedKey = null, isolatedAxis = null;
            Packet Describe(PlannedAction a, bool selected)
            {
                if (state == null)
                {
                    var copy = s.ShallowCopy();
                    copy.PublicHistoryMatchId = null;
                    state = Hash(SnapshotSerializer.Serialize(copy));
                    candidateSet = Hash(JsonSerializer.Serialize(offers.Select(x => Key(x.Action))
                        .OrderBy(x => x, StringComparer.Ordinal)));
                }
                var group = isolatedAxis ?? Family(normal, a);
                return new(_index(), s.TurnCount, s.CurrentPhase, s.CombatAreaNo, state, candidateSet,
                    baseline, normal.Kind.ToString(), normal.Args ?? Array.Empty<string>(), Key(a), a.Kind.ToString(),
                    a.Args ?? Array.Empty<string>(), group, Feature(a), selected);
            }
            var timing = TimingTrial ? new BotTactics(s, seat) : null;
            string Feature(PlannedAction a)
            {
                if (isolatedKey != null) return isolatedKey;
                if (TimingTrial) return TimingInfo(s, cards, timing, normal, a);
                var phase = s.Stack.Count > 0 ? "stack" : s.CombatAreaNo > 0 ? "combat" : "open";
                var mana = own.AvailableMana < 2 ? "low" : own.AvailableMana < 4 ? "mid" : "high";
                var tempo = s.TurnCount <= 3 ? "early" : "late";
                var score = Math.Sign(own.ScoreTotal - other.ScoreTotal);
                var delta = Math.Sign(Cost(a, cards) - Cost(normal, cards));
                return $"{normal.Kind}>{a.Kind}|{phase}|{mana}|{tempo}|{score}|{delta}";
            }
            if (_input.StartTurn>0)
                return Isolated(s,seat,normal,alternatives,cards,Describe,out isolatedKey,out isolatedAxis);
            if (_input.Mode=="timing-route-replay" && _reserved!=null && s.TurnCount!=_routeTurn) return normal;
            if (_input.Mode is "timing-route" or "timing-chain" || _input.Mode=="timing-route-replay" && _reserved!=null)
                return BellRoute(s,seat,normal,offers,cards,timing,Describe);
            if (_input.Mode is "timing-route-replay" or "timing-flip-only" or "timing-reserve" or "timing-last-card")
            {
                if (_reserved != null) return ContinueReserve(s,seat,normal,offers,cards,timing,Describe);
                if (_input.Mode == "timing-last-card" && cards.Values.Count(x =>
                    x.Zone == Script.Enums.CardZone.Hand && x.ZoneOwnerId == seat) != 1) return normal;
                if (normal.Kind != Kind.PlayCard || !MainWindow(s,seat) ||
                    Template(normal,cards)?.UID?.Split('_')[0] is not ("JC044" or "JC045")) return normal;
                foreach (var entry in alternatives)
                {
                    var a = entry.Action;
                    if (a.Kind != Kind.DeployCovert || !a.Args.SequenceEqual(normal.Args) || Key(a)!=_input.Target.Pick)
                        continue;
                    var point = Describe(a,false);
                    if (point.State!=_input.Target.State || point.CandidateSet!=_input.Target.CandidateSet ||
                        point.Original!=_input.Target.Original || point.Turn!=_input.Target.Turn) break;
                    _reserved = a.Args[0];
                    if (_input.Mode=="timing-route-replay")
                    {
                        _routeUid=_reserved;
                        _routeTurn=s.TurnCount;
                    }
                    _rows.Add(point with {Selected=true});
                    return a;
                }
                return normal;
            }
            if (_input.Mode is "timing-pivot" or "timing-return")
            {
                if (_input.Mode == "timing-return")
                {
                    if (normal.Kind != Kind.PlayCard || Template(normal,cards)?.UID != "JC081_yaluoer" ||
                        !cards.Values.Any(c => c.Zone == Script.Enums.CardZone.AreaZone && !c.IsCovert &&
                            c.ControllerId != seat && c.OwnerId == seat && c.TemplateUid == "JC081_yaluoer"))
                        return normal;
                    foreach (var entry in alternatives)
                    {
                        var a = entry.Action;
                        if (a.Kind != Kind.Pass && (!double.IsFinite(entry.Score) || entry.Score <= 0 ||
                            a.Args?.FirstOrDefault() == normal.Args[0])) continue;
                        _rows.Add(Describe(a,true));
                        return a;
                    }
                    return normal;
                }
                if (normal.Kind != Kind.Pass || s.Stack.Count != 0 || s.CurrentPhase is < 5 or > 8)
                    return normal;
                int best = 0;
                var pick = normal;
                foreach (var entry in alternatives)
                {
                    var a = entry.Action;
                    string id = a.Args?.ElementAtOrDefault(0);
                    if (id == null) continue;
                    int priority = a.Kind == Kind.ActivateAbility &&
                        a.Args.ElementAtOrDefault(1) == "XQ029_1_GainDarkEyeRenownThenDeckBottom"
                        ? timing.PivotPriority(id, false)
                        : a.Kind == Kind.PlayCard && a.Args.Length == 3 && Template(a,cards)?.UID == "JC078_guangnengdun"
                        ? timing.PivotPriority(a.Args[2], true) : 0;
                    if (priority <= best) continue;
                    best = priority;
                    pick = a;
                }
                if (best > 0) _rows.Add(Describe(pick,true) with { Family = "pivot-" + best });
                return pick;
            }
            if (_input.Mode is "timing-eye" or "timing-cover" or "timing-stack" or "timing-future" or "timing-budget" or "timing-safe")
            {
                var decision = EyePlan(s, seat, cards, normal, offers, timing, _input.Mode);
                if (!Same(normal, decision)) _rows.Add(Describe(decision, true));
                return decision;
            }
            if (_input.Mode.StartsWith("mark-", StringComparison.Ordinal))
                return MarkSelect(s, seat, normal, offers, Describe);
            if (_input.Mode == "timing-collect")
            {
                foreach (var entry in alternatives)
                    if (TimingPair(normal, entry.Action)) _rows.Add(Describe(entry.Action, false));
                return normal;
            }
            if (_input.Mode == "collect")
            {
                // At most one candidate per directed action pair per window. Exact duplicates only.
                foreach (var a in alternatives.GroupBy(x => x.Action.Kind).Select(g => g.First().Action))
                    _rows.Add(Describe(a, false));
                return normal;
            }
            if (_input.Mode == "policy")
            {
                var a = alternatives.Select(x => (x.Action, Score: _input.Weights.GetValueOrDefault(Feature(x.Action))))
                    .OrderByDescending(x => x.Score).First();
                if (a.Score <= 0) return normal;
                _used = true;
                _rows.Add(Describe(a.Action, true));
                return a.Action;
            }
            foreach (var entry in alternatives)
            {
                if (Key(entry.Action) != _input.Target.Pick) continue;
                var actual = Describe(entry.Action, true);
                if (actual with { Selected = false } is var compare &&
                    (compare.State != _input.Target.State || compare.CandidateSet != _input.Target.CandidateSet ||
                    compare.Original != _input.Target.Original || compare.Turn != _input.Target.Turn ||
                    compare.Phase != _input.Target.Phase || compare.Area != _input.Target.Area)) break;
                _used = true;
                _rows.Add(actual);
                return _input.Mode is "same" or "timing-same" ? normal : entry.Action;
            }
            return normal; // Missing receipt is invalid data, never an unchanged label.
        }
    }
}
