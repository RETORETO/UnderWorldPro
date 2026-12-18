using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using Script.IO;
using Script.Net.Lobby;

namespace Script.Net.Godot
{
    // Explicit --wp-auto=botcheck only. No alternate transport or direct changes to the game state.
    // In the human slot a scripted client submits ordinary inputs. The launcher still treats it as a human.
    internal sealed class BotMemoryDiagnostic
    {
        private LocalMatchLauncher _local;
        private SmartBotClient _first, _second;
        private MatchHost _match;
        private int _index, _steps, _illegal, _acks, _errors, _intents, _idle, _last;
        private readonly List<double> _times = new();
        private bool _submitted, _started, _previous;
        private static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        internal bool Tick()
        {
            try
            {
                if (_local == null)
                {
                    if (_index == 0)
                    {
                        _previous = LocalMatchLauncher.AutoEnterArena;
                        Check(LocalMatchLauncher.Instance == null, "another match is active");
                        CheckTable();
                    }
                    LocalMatchLauncher.AutoEnterArena = false;
                    Check(LocalMatchLauncher.Start(out string error), error);
                    _local = LocalMatchLauncher.Instance;
                    _local.SetProcess(false);
                    _steps = _acks = _intents = _errors = _illegal = _idle = _last = 0;
                    _submitted = _started = false;
                    _times.Clear();
                    GD.Print($"[BotCheck] start={_index}");
                }
                for (int i = 0; i < 10; i++)
                {
                    Check(++_steps < 20000 && _idle < 1200 && _local.LastError == null, _local.LastError ?? "stall");
                    _local.PumpOnce(0.05);
                    if (_started && _index == 0) _first.Poll(0.05);
                    if (!_submitted && _local.IsWaitingDecksStage)
                    {
                        _local.Seat1IsBot = _index != 0;
                        _local.Seat2IsBot = true;
                        _local.Seat1BotDifficulty = _index == 1 ? BotDifficulty.Medium : BotDifficulty.Normal;
                        _local.Seat2BotDifficulty = _index == 1 ? BotDifficulty.Hard : BotDifficulty.Medium;
                        Check(_local.SubmitDeckForSeat(1, BotDeckCatalog.Profiles[0].DeckPath, out var err), err);
                        Check(_local.SubmitDeckForSeat(2, BotDeckCatalog.Profiles[^1].DeckPath, out err), err);
                        _submitted = true;
                    }
                    if (_submitted && !_started && _local.BothDecksReady)
                    {
                        Check(_local.BeginMatch(null, null, out var err), err);
                        Check(_local.IsBotSeat(1) == (_index != 0) && _local.IsBotSeat(2), "seat mode");
                        _first = _local.Seat1Bot ?? new SmartBotClient(_local.Seat1, true, BotDeckCatalog.Profiles[0].DeckPath,
                            autoLobby: false, autoPoll: false);
                        _second = _local.Bot;
                        Watch(_first, 1);
                        Watch(_second, 2);
                        _started = true;
                    }
                    if (!_started) continue;
                    var room = _local.Host.Lobby.GetRoom(_local.RoomId);
                    if (_match == null && room?.Match is MatchHost authority)
                    {
                        _match = authority;
                        Check(_second.PlanCurve && _second.CurveGoals?.Length > 0 &&
                            _second.Archetype == "red-black-bell", "bell planner");
                        Check(!_match.Game.DeckManager.BotLibrary.CanReorder(1) &&
                            _match.Game.DeckManager.BotLibrary.CanReorder(2) == (_index == 1), "library mode");
                        _match.OnIntentJudged += Intent;
                        _match.OnChoiceJudged += Ack;
                    }
                    int count = _first.ActionsSent + _second.ActionsSent + _first.ChoicesAnswered + _second.ChoicesAnswered;
                    _idle = count == _last ? _idle + 1 : 0;
                    _last = count;
                    Check(!_first.GaveUp && !_second.GaveUp, "client gave up");
                    if (room?.Phase != RoomPhase.Finished) continue;
                    int pending = _match?.Gateway?.PendingCount() ?? 0;
                    int actions = _first.ActionsSent + _second.ActionsSent;
                    int choices = _first.ChoicesAnswered + _second.ChoicesAnswered;
                    _times.Sort();
                    double p95 = _times.Count == 0 ? -1 : _times[(int)Math.Ceiling(_times.Count * .95) - 1];
                    var report = new
                    {
                        Mode = _index == 0 ? "scripted-human" : "two-bots", Web = OS.HasFeature("web"),
                        First = _first.Difficulty.ToString(), Second = _second.Difficulty.ToString(),
                        FirstVersion = _first.Release?.Version, SecondVersion = _second.Release?.Version,
                        FirstDecisions = _first.FrozenDecisions, SecondDecisions = _second.FrozenDecisions,
                        Actions = actions, Judged = _intents, Choices = choices, Acks = _acks, Errors = _errors,
                        Rejected = _first.IntentRejections + _second.IntentRejections, Illegal = _illegal,
                        Pending = pending, Samples = _times.Count, P95Ms = p95, Winner = room.Summary?.WinnerSeat,
                    };
                    GD.Print("[BotCheck] " + JsonSerializer.Serialize(report));
                    Check(_match != null && _second.FrozenDecisions > 0 && (_index == 0 || _first.FrozenDecisions > 0)
                        && _errors == 0 && report.Rejected == 0 && _illegal == 0 && pending == 0 && p95 >= 0
                        && _acks == choices && _intents == actions && room.Summary != null, "unverified terminal");
                    Stop();
                    if (++_index == 2)
                    {
                        GD.Print("[BotCheck] PASS");
                        return Finish(0);
                    }
                    return false;
                }
            }
            catch (Exception error)
            {
                GD.PrintErr("[BotCheck] FAIL " + error);
                Stop();
                return Finish(1);
            }
            return false;
        }

        private static void CheckTable()
        {
            int loaded = 0;
            foreach (var entry in BotDeckCatalog.Profiles)
                foreach (var difficulty in Enum.GetValues<BotDifficulty>())
                {
                    var version = BotRelease.Resolve(entry.DeckPath, difficulty);
                    Check(version.Fallback == null, entry.Id + " " + version.Fallback);
                    loaded++;
                }
            foreach (string invalid in new[] { null, "{", "{\"Data\":{\"Schema\":-1}}" })
            {
                var row = BotRelease.Parse(invalid, "white-anglican", 0, "");
                Check(row.Fallback != null && row.Parameters == BotParameters.Default, "unsafe fallback");
            }
            GD.Print($"[BotCheck] loaded={loaded} fallback=3");
        }

        private void Watch(SmartBotClient bot, int seat)
        {
            Check(bot.Archetype == (seat == 1 ? "white-anglican" : "red-black-bell") && bot.Release?.Fallback == null &&
                  bot.Exploration == null && bot.ObserveScore == null, "seat binding");
            bot.Verbose = false;
            bot.ObserveDecisionMs = _times.Add;
            bot.ObserveSubmission = (snap, kind) =>
            {
                if (snap.View?.ViewerPlayerId != seat || !BotBrain.CanPlanAction(snap, seat)) _illegal++;
                if (kind is PlayerIntent.Kind.EstablishAsset or PlayerIntent.Kind.DeployCovert or PlayerIntent.Kind.AdvancePlan)
                    if (snap.CurrentPhase != (int)(snap.FirstPlayerId == seat ?
                            TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond) || snap.Stack.Count != 0)
                        _illegal++;
            };
        }

        private void Intent(int seat, PlayerIntent intent, bool ok) { _intents++; if (!ok) _errors++; }
        private void Ack(int seat, ChoiceAck ack) { _acks++; if (!ack.Ok) _errors++; }
        private void Stop()
        {
            if (_match != null)
            {
                _match.OnIntentJudged -= Intent;
                _match.OnChoiceJudged -= Ack;
                _match = null;
            }
            _local?.Stop();
            _local = null;
            _first = _second = null;
        }
        private bool Finish(int status)
        {
            LocalMatchLauncher.AutoEnterArena = _previous;
            if (!OS.HasFeature("web") && DisplayServer.GetName() == "headless")
                (Engine.GetMainLoop() as SceneTree)?.Quit(status);
            return true;
        }
    }
}
