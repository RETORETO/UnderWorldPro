using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Script.Enums;
using Script.IO;

namespace Script.Net.Godot
{
    // Local, player-view-only observation. Only public combat outcomes and the player's own draws supplement the filtered snapshot.
    internal sealed class HumanDemonstration
    {
        private readonly ClientMatchView _view;
        private readonly MatchHost _host;
        private readonly int _seat;
        private readonly SmartBotClient _review;
        private readonly List<BotBrain.PlannedAction> _offers = new();
        private readonly Dictionary<string, ChoiceRequest> _requests = new();
        private readonly StreamWriter _file;
        private long _history;
        private int _frame, _attempt, _failures, _pmCount;
        private readonly List<int> _awaitingProjection = new();
        private readonly Dictionary<string, int> _pmReplies = new();
        private GameSnapshot _last;
        private bool _closed;
        private readonly Dictionary<string,int> _pending = new();
        private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

        private static string Composition(DeckList deck)
        {
            string Group(List<DeckList.DeckEntry> entries) => string.Join("|", entries.GroupBy(e => e.TemplatePath)
                .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key + "=" + g.Sum(e => e.Copies)));
            return Group(deck.Cards) + ":" + Group(deck.Councils) + ":" + deck.CoreCharacterPath;
        }

        internal static string ProfilePath(DeckList deck)
        {
            string key = Composition(deck);
            return BotDeckCatalog.Profiles.FirstOrDefault(p => DeckListLoader.Load(p.DeckPath) is { } other &&
                Composition(other) == key)?.DeckPath;
        }

        internal static HumanDemonstration Open(ClientSession session, MatchHost host, int seat,
            DeckList deck, string opponent, BotDifficulty level, string testFolder = null)
        {
            try
            {
                if (deck == null || session?.MatchView == null || session.MatchView.Demonstration != null ||
                    testFolder == null && System.Environment.GetEnvironmentVariable("UW_DISABLE_DEMOS") == "1") return null;
                string root = testFolder ?? global::Godot.ProjectSettings.GlobalizePath("user://human-demonstrations");
                Directory.CreateDirectory(root);
                string path = Path.Combine(root, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",
                    System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N") + ".jsonl");
                return new HumanDemonstration(session, host, seat, deck, opponent, level, path, testFolder != null);
            }
            catch (Exception e) { Warn(e); return null; }
        }

        private HumanDemonstration(ClientSession session, MatchHost host, int seat, DeckList deck,
            string opponent, BotDifficulty level, string path, bool test)
        {
            _view = session.MatchView;
            _host = host;
            _seat = seat;
            var profile = ProfilePath(deck);
            var release = BotRelease.Resolve(profile, BotDifficulty.Medium);
            var json = DeckListLoader.ToJsonText(deck);
            bool curve = BotCurvePlanner.IsCurve(release.Strategy);
            _review = new SmartBotClient(session, false, autoLobby: false, autoPoll: false, reviewOnly: true)
            {
                Archetype = BotTactics.DecisionStyle(release.Strategy, BotDeckCatalog.BaseStyle(BotDeckCatalog.ProfileIdOf(profile))),
                Throne = BotTactics.UsesThrone(release.Strategy),
                Survival = BotCurvePlanner.SurvivalOptions(release.Strategy),
                Difficulty = BotDifficulty.Medium,
                Parameters = release.Parameters, Release = release, DeckJson = curve ? json : null,
                PlanCurve = curve, PlanOptions = BotCurvePlanner.Options(release.Strategy),
                CurveGoals = curve ? BotCurvePlanner.PrintedGoals(json) : null,
                ObserveOpportunity = _offers.Add
            };
            _file = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read),
                new UTF8Encoding(false)) { AutoFlush = true };
            try
            {
                Write(new { type = "header", version = 1, purpose = test ? "integration-test" : "human-demonstration",
                    utc = DateTime.UtcNow, seat, deck = JsonSerializer.Deserialize<JsonElement>(json),
                    profile = _review.Archetype, reviewer = "Medium", releaseVersion = release.Version, release.Strategy,
                    release.Fallback, opponent, difficulty = level.ToString(),
                    build = typeof(BotBrain).Assembly.ManifestModule.ModuleVersionId });
                _view.Demonstration = this;
                _view.OnClientSnapshot += Snapshot;
                _host.OnIntentJudged += Judged;
                _host.OnChoiceJudged += Answered;
                _host.Game.CombatManager.ContestObserved += Combat;
                _host.Game.TurnManager.OnCardDrawn += Draw;
                if (_view.LastSnapshot != null) Snapshot(_view.LastSnapshot);
            }
            catch { Close(); throw; }
        }

        private void Write(object row) => _file.WriteLine(JsonSerializer.Serialize(row, Json));
        private static void Warn(Exception e) =>
            global::Godot.GD.Print("[HumanDemo] recording unavailable: " + e.GetType().Name);
        private void Observe(Action action)
        {
            if (_closed) return;
            try { action(); }
            catch (Exception e) { Close(); Warn(e); }
        }

        private void Close()
        {
            if (_closed) return;
            _closed = true;
            _view.Demonstration = null;
            _view.OnClientSnapshot -= Snapshot;
            _host.OnIntentJudged -= Judged;
            _host.OnChoiceJudged -= Answered;
            _host.Game.CombatManager.ContestObserved -= Combat;
            _host.Game.TurnManager.OnCardDrawn -= Draw;
            try { _file.Dispose(); } catch (Exception e) { Warn(e); }
        }

        internal void Finish(int? winner, string reason = null)
        {
            Observe(() => Write(new { type = "end", winner, reason, completed = winner.HasValue,
                score = winner.HasValue ? new[] { _host.Game.PlayerManager.GetScoreTotal(1),
                    _host.Game.PlayerManager.GetScoreTotal(2) } : null,
                pmCommands = _pmCount, pending = _pending.Count, reviewErrors = _failures, frames = _frame, attempts = _attempt }));
            Close();
        }


        internal static object State(GameSnapshot s, int seat)
        {
            if (s.View?.ViewerPlayerId != seat || seat is not (1 or 2)) throw new InvalidDataException();
            object Card(ZoneCardRef c)
            {
                bool mask = c.IsHidden || c.IsCovert && c.ControllerId != seat;
                return new { id = c.Uid, card = mask ? null : c.TemplateUid, zone = c.Zone.ToString(),
                    owner = c.ZoneOwnerId, player = c.ControllerId, area = c.ZoneDetailId,
                    c.IsCovert, c.IsTapped, stats = mask ? null : new[] { c.CurrentInvestigation,
                        c.CurrentStrength, c.CurrentPower, c.CurrentDefense, c.Damage, c.Trauma },
                    domain = mask ? null : c.RememberedMagicDomain?.ToString() };
            }
            return new { turn = s.TurnCount, phase = ((TurnManager.TurnPhase)s.CurrentPhase).ToString(),
                area = s.CombatAreaNo, priority = s.PriorityPlayerId, first = s.FirstPlayerId,
                seats = s.Players.Select(p => new { p.PlayerId, p.AvailableMana, p.TemporaryMana, p.ScoreTotal,
                    p.VictoryThreshold, p.HandLimit, p.EstablishAssetCount, p.DeployCovertCount,
                    hand = s.Zones.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == p.PlayerId),
                    deck = s.Zones.Count(c => c.Zone == CardZone.Deck && c.ZoneOwnerId == p.PlayerId) }),
                cards = s.Zones.Where(c => c.Zone != CardZone.Deck && c.Zone != CardZone.Stack &&
                    (c.Zone != CardZone.Hand || c.ZoneOwnerId == seat)).Select(Card),
                areas = s.AreaCards.Select(c => new { c.Uid, c.TemplateUid, c.ZoneDetailId }),
                marks = s.AreaMarks.Select(m => new { m.AreaUid, m.P1, m.P2 }),
                stack = s.Stack.Select(e => new { e.ControllerId, hidden = e.FaceDown || e.PlayFaceDown,
                    source = e.FaceDown || e.PlayFaceDown ? null : e.SourceUid,
                    card = e.FaceDown || e.PlayFaceDown ? null : e.SourceTemplateUid,
                    effect = e.FaceDown || e.PlayFaceDown ? null : e.EffectId,
                    targets = e.FaceDown || e.PlayFaceDown ? null : e.Targets?.Select(t =>
                        new { t.CardUid, t.AreaUid, t.PlayerId }) }) };
        }

        private void Snapshot(GameSnapshot s) => Observe(() =>
        {
            if (s?.View?.ViewerPlayerId != _seat || ReferenceEquals(s, _last)) return;
            _last = s;
            // Restoring a PM checkpoint can rewind the public history sequence.
            if (_awaitingProjection.Count > 0 && (s.PublicHistory?.LastOrDefault()?.Seq ?? 0) < _history)
                _history = 0;
            var events = (s.PublicHistory ?? new()).Where(h => h.Seq > _history).Select(h => new
            {
                h.Seq, h.Turn, h.Phase, h.CombatArea, h.Seat, kind = h.Kind.ToString(),
                name = h.NameForViewer(_seat), h.PublicTemplateUid, h.PublicEffectId, h.TargetText,
                h.ActionText, result = h.ResultForViewer(_seat), h.PaidMana, h.Points, h.ActionSeq, h.Outcome
            }).ToArray();
            Write(new { type = "frame", frame = ++_frame, state = State(s, _seat), events,
                followsPm = _awaitingProjection.Count > 0 ? _awaitingProjection : null });
            _awaitingProjection.Clear();
            if (events.Length > 0) _history = events.Max(h => h.Seq);
        });

        private static object Move(BotBrain.PlannedAction m) => new { kind = m.Kind.ToString(), args = m.Args,
            m.SacrificeUids, m.VariableMana, m.ActivationArea, m.ActivationPayload, m.CoreRenown };

        internal void Intent(PlayerIntent intent) => Observe(() =>
        {
            if (intent.PlayerId != _seat || intent.IntentKind == PlayerIntent.Kind.ClockSync) return;
            var s = _view.LastSnapshot;
            Snapshot(s);
            if (intent.IntentKind == PlayerIntent.Kind.DebugCommand)
            {
                _pending[intent.IntentId] = ++_attempt;
                _pmReplies[intent.IntentId] = _attempt;
                Write(new { type = "pm", attempt = _attempt, utc = DateTime.UtcNow, frame = _frame,
                    number = ++_pmCount, command = intent.Args?.FirstOrDefault(), seat = _seat });
                return;
            }
            _offers.Clear();
            object suggestion = null;
            if (intent.IntentKind is not (PlayerIntent.Kind.Concede or PlayerIntent.Kind.InspectByHover) && s?.View?.ViewerPlayerId == _seat && BotBrain.CanPlanAction(s, _seat))
            {
                try { if (_review.PlanAction(s) is { } action) suggestion = Move(action); }
                catch (Exception) { _failures++; _offers.Clear(); }
            }
            _pending[intent.IntentId] = ++_attempt;
            Write(new { type = "intent", attempt = _attempt, frame = _frame, pmCount = _pmCount, kind = intent.IntentKind.ToString(),
                args = intent.Args, suggestion, candidates = _offers.Select(Move),
                projection = intent.IntentKind == PlayerIntent.Kind.Pass && s?.View?.ViewerPlayerId == _seat
                    ? new { s.View.QuickPlayUids, s.View.PayableRevealUids, s.View.BasicPaidRevealQuotes,
                        s.View.ActivatableUids, s.View.AdvancePlanUids, s.View.DeployCosts } : null });
        });

        internal void Request(ChoiceRequest req) => Observe(() =>
        {
            if (req.PlayerId != _seat) return;
            _requests[req.RequestId] = req.CopyForLocal();
        });

        internal void Reply(ChoiceResult result) => Observe(() =>
        {
            var s = _view.LastSnapshot;
            Snapshot(s);
            _requests.TryGetValue(result.RequestId, out var req);
            ChoiceResult suggestion = null;
            if (req != null && s?.View?.ViewerPlayerId == _seat)
            {
                try { suggestion = _review.PlanChoice(req, s); }
                catch (Exception) { _failures++; }
            }
            _pending[result.RequestId] = ++_attempt;
            Write(new { type = "choice", attempt = _attempt, frame = _frame, pmCount = _pmCount, kind = req?.RequestKind.ToString(),
                SourceUid = req?.SourceUid, SourceEffectId = req?.SourceEffectId, OptionUids = req?.OptionUids, OptionLabels = req?.OptionLabels,
                refs = req?.OptionCardRefs?.Where(c => c != null && !c.IsHidden).Select(c => new { c.Uid, c.TemplateUid }),
                result, suggestion });
        });

        private void Combat(CombatManager.CombatType contest, string area, int slot, int winner, int points)
            => Observe(() => Write(new { type = "combat", frame = _frame, turn = _host.Game.TurnManager.TurnCount,
                contest = contest.ToString(), area, slot, winner, points }));

        private void Draw(int player, Script.Game.Entities.CardInstance card)
        {
            if (player != _seat) return;
            Observe(() =>
            {
                var entry = _host.Game.StackManager.Resolving;
                bool silver = entry?.ControllerId == _seat &&
                    (entry.EffectDataEffect?.EffectId ?? entry.StackEffect?.EffectDataRef?.EffectId) == "XG001_1_DrawOnSorcery";
                Write(new { type = "draw", frame = _frame, turn = _host.Game.TurnManager.TurnCount,
                    uid = card.UID, card = card.PlayerTemplate?.UID, silver });
            });
        }

        private void Ack(string id, bool ok)
        {
            if (id != null && _pending.Remove(id, out int attempt)) Write(new { type = "ack", attempt, ok });
        }

        private void Judged(int seat, PlayerIntent intent, bool ok)
        {
            if (seat == _seat && intent != null) Observe(() => Ack(intent.IntentId, ok));
        }

        // The host can adjudicate several commands before the client polls even one result.
        // Bind each PM to the first projection delivered AFTER its own ordered client reply.
        internal void Delivered(IntentResult result)
        {
            if (result?.IntentId == null || !_pmReplies.Remove(result.IntentId, out int attempt)) return;
            Observe(() =>
            {
                _awaitingProjection.Add(attempt);
                Write(new { type = "pm-result", attempt, frame = _frame, utc = DateTime.UtcNow,
                    ok = result.Success, error = result.Error });
            });
        }

        private void Answered(int seat, ChoiceAck ack)
        {
            if (seat == _seat) Observe(() => { Ack(ack.RequestId, ack.Ok); if (ack.Ok) _requests.Remove(ack.RequestId); });
        }
    }
}
