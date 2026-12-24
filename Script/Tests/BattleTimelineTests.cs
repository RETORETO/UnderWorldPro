using System;
using System.IO;
using System.Linq;
using Script.UI;
using Script.UI.Online;
using Script.Game;
using Script.Enums;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Tests
{
    public class BattleTimelineTests : TestRunner
    {
        private static void Pump(LocalMatchLauncher local, Func<bool> done)
        {
            for (int i = 0; i < 240 && !done() && !local.IsFailed; ++i) local.PumpOnce(0.05);
            Assert.IsTrue(done(), local.LastError ?? $"未推进：{local.StageName}");
        }

        private static LocalMatchLauncher Room()
        {
            Assert.IsTrue(LocalMatchLauncher.Start(out var error), error);
            var local = LocalMatchLauncher.Instance;
            Pump(local, () => local.IsWaitingDecksStage);
            return local;
        }

        private static MatchHost Host(LocalMatchLauncher local) =>
            (MatchHost)local.Host.Lobby.GetRoom(local.RoomId).Match;

        private static void LocalTest(Action test)
        {
            bool previous = LocalMatchLauncher.AutoEnterArena;
            LocalMatchLauncher.AutoEnterArena = false;
            try { test(); }
            finally
            {
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = previous;
            }
        }

        public void TestRoomToolsAndSeedRange() => LocalTest(() =>
        {
            Assert.IsTrue(RoomTools.TrySeed("  ", out var blank) && blank == null);
            Assert.IsTrue(RoomTools.TrySeed(" 0 ", out var zero) && zero == 0);
            Assert.IsTrue(RoomTools.TrySeed("-2147483648", out var min) && min == int.MinValue);
            Assert.IsTrue(RoomTools.TrySeed("2147483647", out var max) && max == int.MaxValue);
            foreach (var bad in new[] { "-", "1.5", "4a", "2147483648", "-2147483649", "12345678901234567890" })
                Assert.IsFalse(RoomTools.TrySeed(bad, out _), bad);

            var local = Room();
            var scene = Godot.ResourceLoader.Load<Godot.PackedScene>("res://Scenes/Net/LocalRoomOl.tscn").Instantiate<LocalRoomOl>();
            try
            {
                GameManager.Instance.AddChild(scene);
                scene._Process(0.25);
                Pump(local, () => local.BothDecksReady);
                scene._Process(0.25);
                Godot.Button Button(string path) => scene.GetNode<Godot.Button>("Panel/" + path);
                void Click(string path)
                {
                    var button = Button(path);
                    Assert.IsTrue(button.IsVisibleInTree() && !button.Disabled, path);
                    button.EmitSignal(Godot.BaseButton.SignalName.Pressed);
                }
                string[] tools = { "RoomTools/ImportBattle", "RoomTools/SetSeed", "RoomTools/BotStatsButton" };
                foreach (var tool in tools) Assert.IsFalse(Button(tool).IsVisibleInTree());
                Click("ToggleTools");
                foreach (var tool in tools) Assert.IsTrue(Button(tool).IsVisibleInTree());
                Click("RoomTools/SetSeed");
                Assert.IsTrue(Button("BeginButton").Disabled);
                var input = scene.GetNode<Godot.LineEdit>("Panel/SeedEditor/SeedInput");
                input.Text = "2147483648";
                input.EmitSignal(Godot.LineEdit.SignalName.TextChanged, input.Text);
                Assert.IsTrue(Button("SeedEditor/Apply").Disabled);
                input.Text = "-1";
                input.EmitSignal(Godot.LineEdit.SignalName.TextChanged, input.Text);
                Click("SeedEditor/Apply");
                Click("ToggleTools");
                foreach (var tool in tools) Assert.IsFalse(Button(tool).IsVisibleInTree());
                Click("BeginButton");
                Pump(local, () => local.IsInMatchStage);
                Assert.AreEqual(SeededRandomSource.SeedOverride ?? -1, ((SeededRandomSource)Host(local).Game.RandomSource).Seed);
                Assert.IsFalse(local.UsesSave);
            }
            finally { scene.Free(); }
        });

        public void TestCopySeedAndRepeatOpening() => LocalTest(() =>
        {
            const string deck = "res://Decks/default_deck.json";
            string opening = null;
            int? chosen = null;
            for (int round = 0; round < 2; round++)
            {
                var local = Room();
                Assert.IsTrue(local.BeginMatch(deck, deck, out var error, chosen), error);
                Pump(local, () => local.IsInMatchStage);
                var game = Host(local).Game;
                int actual = ((SeededRandomSource)game.RandomSource).Seed;
                Assert.IsTrue(local.Seat1.MatchView.LastSnapshot.ExportSeed == actual);
                Assert.IsTrue(local.Seat2.MatchView.LastSnapshot.ExportSeed == actual);
                if (round == 0)
                {
                    opening = BattleSave.Fingerprint(game);
                    var arena = Godot.ResourceLoader.Load<Godot.PackedScene>("res://Scenes/Net/ArenaOl.tscn").Instantiate<ArenaOl>();
                    try
                    {
                        string copied = null;
                        arena.WriteSeedClipboard = text => copied = text;
                        GameManager.Instance.AddChild(arena);
                        arena.AttachLocalSeats(local.Seat1, local.Seat2);
                        var copy = arena.GetNode<Godot.Button>("ActionPanel/Timeline/ExportSeed");
                        Assert.IsTrue(copy.Visible && !copy.Disabled);
                        copy.EmitSignal(Godot.BaseButton.SignalName.Pressed);
                        Assert.AreEqual(WebSafeText.Int(actual), copied);
                        Assert.IsTrue(RoomTools.TrySeed(copied, out chosen) && chosen == actual);
                        Assert.IsFalse(local.UsesSave);
                    }
                    finally { arena.DetachLauncher(); arena.Free(); }
                }
                else Assert.AreEqual(opening, BattleSave.Fingerprint(game), "复制出的种子应复现双方牌序、手牌和地区");
                LocalMatchLauncher.StopIfRunning();
            }
        });

        public void TestLocalUndoAndSaveRoundTrip() => LocalTest(() =>
        {
            var local = Room();
            const string path = "res://Decks/default_deck.json";
            Assert.IsTrue(local.BeginMatch(path, path, out var error), error);
            Pump(local, () => local.IsInMatchStage);
            var host = Host(local);
            Assert.IsFalse(host.CanExport);
            local.Seat1.SendMatchIntent(Kind.MulliganReport);
            local.Seat2.SendMatchIntent(Kind.MulliganReport);
            Pump(local, () => host.CanExport);
            var turn = host.Game.TurnManager;
            for (int i = 0; i < 10 && !turn.IsActionPhase(); i++)
            {
                (turn.PriorityPlayerId == 1 ? local.Seat1 : local.Seat2).SendMatchIntent(Kind.Pass);
                local.PumpOnce(0.05);
            }
            local.Seat1.SendMatchIntent(Kind.DebugCommand, "setassetfromdeck 1 1");
            Pump(local, () => host.Game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count == 1);
            var seat = turn.PriorityPlayerId;
            var hand = host.Game.ZoneManager.GetZoneCards(CardZone.Hand, seat);
            string uid = hand[0].UID;
            string before = BattleSave.Fingerprint(host.Game);
            (seat == 1 ? local.Seat1 : local.Seat2).SendMatchIntent(Kind.EstablishAsset, uid);
            Pump(local, () => host.Game.CardManager.GetInstance(uid).CurrentZone == CardZone.AssetZone);
            string after = BattleSave.Fingerprint(host.Game);
            Assert.AreNotEqual(before, after);
            Assert.IsFalse(local.UsesSave);
            try { local.ExportBattle(_ => throw new System.IO.IOException()); }
            catch (System.IO.IOException) { }
            Assert.IsFalse(local.UsesSave);
            string json = null;
            string external = Path.Combine(Path.GetTempPath(), $"UW-{Guid.NewGuid():N}.uwbattle");
            try
            {
                local.ExportBattle(s => BattleFiles.WriteFile(external, s));
                json = BattleFiles.ReadFile(external);
            }
            finally { if (File.Exists(external)) File.Delete(external); }
            Assert.IsTrue(local.UsesSave);
            var arena = Godot.ResourceLoader.Load<Godot.PackedScene>("res://Scenes/Net/ArenaOl.tscn").Instantiate<ArenaOl>();
            try
            {
                GameManager.Instance.AddChild(arena);
                arena.AttachLocalSeats(local.Seat1, local.Seat2, 2);
                var undo = arena.GetNode<Godot.Button>("ActionPanel/Timeline/Undo");
                Assert.IsTrue(undo.Visible && !undo.Disabled);
                Assert.IsTrue(arena.GetNode<Godot.Button>("ActionPanel/Timeline/Export").Visible);
                Assert.IsFalse(arena.GetNode<Godot.Button>("ActionPanel/Timeline/Consent").Visible);
                undo.EmitSignal(Godot.BaseButton.SignalName.Pressed);
                Pump(local, () => local.Seat1.MatchView.LastSnapshot.Timeline == 1);
                arena._Process(0.05);
                Assert.IsFalse(undo.Disabled, "前面的 PM 命令仍可撤销");
            }
            finally { arena.DetachLauncher(); arena.Free(); }
            Assert.AreEqual(before, BattleSave.Fingerprint(host.Game));
            Assert.IsTrue(host.Game.PlayerManager.HasEstablishAssetCharge(seat));
            Assert.IsTrue(local.Seat2.MatchView.LastSnapshot.CanUndo);
            LocalMatchLauncher.StopIfRunning();
            local = Room();
            try { local.ImportBattle("{"); Assert.IsTrue(false, "应拒绝损坏的存档"); }
            catch (InvalidDataException) { }
            Assert.IsTrue(local.IsWaitingDecksStage && !local.UsesSave);
            local.ImportBattle(json);
            Pump(local, () => local.IsInMatchStage);
            host = Host(local);
            Assert.IsTrue(local.UsesSave);
            Assert.AreEqual(after, BattleSave.Fingerprint(host.Game));
            local.Seat1.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.Seat2.MatchView.LastSnapshot.Timeline == 2);
            Assert.AreEqual(before, BattleSave.Fingerprint(host.Game));
            (seat == 1 ? local.Seat1 : local.Seat2).SendMatchIntent(Kind.EstablishAsset, uid);
            Pump(local, () => host.Game.CardManager.GetInstance(uid).CurrentZone == CardZone.AssetZone);
            Assert.AreEqual(after, BattleSave.Fingerprint(host.Game));
        });

        public void TestUndoWindowDoesNotRefillAfterBranch()
        {
            var points = new UndoWindow();
            Assert.IsFalse(points.AtLimit);
            for (int i = 1; i <= 1600; i++) points.Add(i * 8);
            Assert.AreEqual(600 * 8 + 1, points.Floor);
            for (int i = 1600; i > 600; i--)
            {
                Assert.AreEqual(i * 8, points.Last);
                points.Pop();
            }
            Assert.IsTrue(points.AtLimit);
            int floor = points.Floor;
            points.Reset(floor);
            for (int i = 1; i <= 601; i++) points.Add(i * 8);
            Assert.AreEqual(601 * 8, points.Last);
            points.Pop();
            Assert.IsTrue(points.AtLimit);
            points.Reset();
            for (int i = 0; i < 1000; i++) points.Add(i);
            for (int i = 0; i < 1000; i++) points.Pop();
            Assert.IsFalse(points.AtLimit);
        }

        private static LocalMatchLauncher StartTimelineRoom()
        {
            var local = Room();
            const string deck = "res://Decks/default_deck.json";
            Assert.IsTrue(local.BeginMatch(deck, deck, out var error, 71), error);
            Pump(local, () => local.IsInMatchStage);
            local.Seat1.SendMatchIntent(Kind.MulliganReport);
            local.Seat2.SendMatchIntent(Kind.MulliganReport);
            Pump(local, () => Host(local).CanExport);
            return local;
        }

        public void TestTenThousandRecordsAndResume() => LocalTest(() =>
        {
            var local = StartTimelineRoom();
            var host = Host(local);
            var save = host.ExportLocalSave();
            var uid = host.Game.ZoneManager.GetZoneCards(CardZone.Hand, 1)[0].UID;
            while (save.Steps.Count < BattleSave.MaxSteps)
            {
                var verb = (BattleSave.MaxSteps - save.Steps.Count) % 2 == 0 ? "tap " : "untap ";
                save.Steps.Add(new BattleStep { Seat = 1, Action = PlayerIntent.Create(1, Kind.DebugCommand, verb + uid) });
            }
            var json = save.Encode();
            LocalMatchLauncher.StopIfRunning();
            local = Room();
            local.ImportBattle(json);
            Pump(local, () => local.IsInMatchStage);
            host = Host(local);
            Assert.IsTrue(host.ExportLocalSave().UndoFloor > 0);
            local.Seat1.SendMatchIntent(Kind.DebugCommand, "tap " + uid);
            Pump(local, () => host.SaveLimitReached);
            Assert.IsFalse(local.CanExport);
            Assert.IsTrue(local.Seat1.MatchView.LastSnapshot.CanUndo);
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            long memory = GC.GetTotalMemory(false);
            local.Seat1.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.Seat1.MatchView.LastSnapshot.Timeline == 2);
            Godot.GD.Print($"[UndoTest] 10001 records {elapsed.ElapsedMilliseconds} ms, managed delta {GC.GetTotalMemory(false)-memory} bytes");
            Assert.IsTrue(local.CanExport);
            Assert.AreEqual(save.State, BattleSave.Fingerprint(host.Game));
            Assert.AreEqual(BattleSave.MaxSteps, host.ExportLocalSave().Steps.Count);
        });

        public void TestUndoAfterChangedBranchAndFileRoundTrip() => LocalTest(() =>
        {
            var local = StartTimelineRoom();
            var host = Host(local);
            string uid = host.Game.ZoneManager.GetZoneCards(CardZone.Hand, 1)[0].UID;
            void Pm(string command)
            {
                local.Seat1.SendMatchIntent(Kind.DebugCommand, command);
                local.PumpOnce(0.05);
            }
            Pm("tap " + uid);
            var boundary = BattleSave.Fingerprint(host.Game);
            var save = host.ExportLocalSave();
            save.UndoFloor = save.Steps.Count;
            string json = save.Encode();
            LocalMatchLauncher.StopIfRunning();
            local = Room();
            local.ImportBattle(json);
            Pump(local, () => local.IsInMatchStage);
            host = Host(local);
            Assert.IsTrue(local.Seat1.MatchView.LastSnapshot.UndoLimitReached);
            Pm("untap " + uid);
            Pm("list");
            Pm("untap " + uid);
            Assert.IsTrue(local.Seat1.MatchView.LastSnapshot.CanUndo);
            local.Seat2.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.Seat1.MatchView.LastSnapshot.Timeline == 2);
            Assert.AreEqual(boundary, BattleSave.Fingerprint(host.Game));
            Assert.IsTrue(local.Seat1.MatchView.LastSnapshot.UndoLimitReached);
            local.Seat1.SendMatchIntent(Kind.Undo);
            local.PumpOnce(0.05);
            Assert.AreEqual(2, local.Seat1.MatchView.LastSnapshot.Timeline);
            Assert.AreEqual(save.UndoFloor, host.ExportLocalSave().UndoFloor);
            var arena = Godot.ResourceLoader.Load<Godot.PackedScene>("res://Scenes/Net/ArenaOl.tscn").Instantiate<ArenaOl>();
            try
            {
                string copied = null;
                arena.WriteSeedClipboard = text => copied = text;
                GameManager.Instance.AddChild(arena);
                arena.AttachLocalSeats(local.Seat1, local.Seat2);
                var undo = arena.GetNode<Godot.Button>("ActionPanel/Timeline/Undo");
                Assert.IsFalse(undo.Disabled);
                undo.EmitSignal(Godot.BaseButton.SignalName.Pressed);
                var dialog = arena.GetChildren().OfType<Godot.ConfirmationDialog>().Single(d => d.Title == "已达到撤销上限");
                Assert.IsTrue(dialog.DialogText.Contains("1,000"));
                dialog.EmitSignal(Godot.AcceptDialog.SignalName.Confirmed);
                Assert.AreEqual(WebSafeText.Int(save.Seed), copied);
                Assert.AreEqual(boundary, BattleSave.Fingerprint(host.Game));
            }
            finally { arena.DetachLauncher(); arena.Free(); }
        });

        public void TestRollbackFailureRetainsGame() => LocalTest(() =>
        {
            var local = StartTimelineRoom();
            var host = Host(local);
            var first = host.Game.TurnManager.PriorityPlayerId;
            (first == 1 ? local.Seat1 : local.Seat2).SendMatchIntent(Kind.Pass);
            Pump(local, () => local.Seat1.MatchView.LastSnapshot.CanUndo);
            var game = host.Game;
            var clock = host.Clock;
            var rebuild = host.RebuildGame;
            host.RebuildGame = _ => throw new InvalidDataException("模拟重放失败");
            local.Seat1.SendMatchIntent(Kind.Undo);
            local.PumpOnce(0.05);
            Assert.IsTrue(ReferenceEquals(game, host.Game) && ReferenceEquals(clock, host.Clock));
            Assert.AreEqual(0, local.Seat1.MatchView.LastSnapshot.Timeline);
            host.RebuildGame = rebuild;
            local.Seat2.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.Seat1.MatchView.LastSnapshot.Timeline == 1);
            Assert.AreEqual(first, host.Game.TurnManager.PriorityPlayerId);
        });

        public void TestUndoAcrossTurn() => LocalTest(() =>
        {
            var local = StartTimelineRoom();
            var host = Host(local);
            int turn = host.Game.TurnManager.TurnCount;
            string previous = null;
            for (int i = 0; i < 60 && host.Game.TurnManager.TurnCount == turn; ++i)
            {
                previous = BattleSave.Fingerprint(host.Game);
                (host.Game.TurnManager.PriorityPlayerId == 1 ? local.Seat1 : local.Seat2).SendMatchIntent(Kind.Pass);
                local.PumpOnce(0.05);
            }
            Assert.AreEqual(turn + 1, host.Game.TurnManager.TurnCount);
            local.Seat1.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.Seat1.MatchView.LastSnapshot.Timeline == 1);
            Assert.AreEqual(turn, host.Game.TurnManager.TurnCount);
            Assert.AreEqual(previous, BattleSave.Fingerprint(host.Game));
        });

        public void TestReplayTargetedPmDrawSameInstance() => LocalTest(() =>
        {
            var local = StartTimelineRoom();
            var host = Host(local);
            var original = BattleSave.Fingerprint(host.Game);
            var copies = host.Game.DeckManager.GetDeckPlayer1()
                .GroupBy(c => c.PlayerTemplate.UID).First(group => group.Count() >= 2);
            var number = copies.Key.Split('_')[0];
            var uids = copies.Select(c => c.UID).ToArray();
            local.Seat1.SendMatchIntent(Kind.DebugCommand, "draw 1 " + number);
            local.PumpOnce(0.05);
            var picked = uids.Single(id => host.Game.CardManager.GetInstance(id).CurrentZone == CardZone.Hand);
            var drawn = BattleSave.Fingerprint(host.Game);
            local.Seat1.SendMatchIntent(Kind.DebugCommand, "tap " + picked);
            local.PumpOnce(0.05);
            Assert.IsTrue(host.Game.CardManager.GetInstance(picked).IsTapped);
            local.Seat1.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.Seat1.MatchView.LastSnapshot.Timeline == 1);
            Assert.AreEqual(drawn, BattleSave.Fingerprint(host.Game));
            Assert.AreEqual(CardZone.Hand, host.Game.CardManager.GetInstance(picked).CurrentZone);
            local.Seat1.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.Seat1.MatchView.LastSnapshot.Timeline == 2);
            Assert.AreEqual(original, BattleSave.Fingerprint(host.Game));
        });

        public void TestUndoEmptyPassAcrossPhase() => LocalTest(() =>
        {
            var local = StartTimelineRoom();
            var host = Host(local);
            Assert.IsFalse(local.Seat1.MatchView.LastSnapshot.CanUndo);
            var before = BattleSave.Fingerprint(host.Game);
            var phase = host.Game.TurnManager.CurrentPhase;
            void Pass()
            {
                var seat = host.Game.TurnManager.PriorityPlayerId;
                (seat == 1 ? local.Seat1 : local.Seat2).SendMatchIntent(Kind.Pass);
                local.PumpOnce(0.05);
            }
            Pass();
            var first = BattleSave.Fingerprint(host.Game);
            Pass();
            Assert.AreNotEqual(phase, host.Game.TurnManager.CurrentPhase);
            int priority = host.Game.TurnManager.PriorityPlayerId;
            host.Clock.Reset(priority, host.Now() - host.Clock.TimeoutMs + 5000);
            local.Seat1.SendMatchIntent(Kind.Undo);
            local.Seat2.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.Seat1.MatchView.LastSnapshot.Timeline == 1);
            local.PumpOnce(0.05);
            Assert.AreEqual(1, local.Seat2.MatchView.LastSnapshot.Timeline);
            int active = host.Game.TurnManager.PriorityPlayerId;
            Assert.IsTrue(host.Clock.RemainingMs(active, host.Now()) >= host.Clock.TimeoutMs - 2000);
            Assert.AreEqual(first, BattleSave.Fingerprint(host.Game));
            local.Seat2.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.Seat2.MatchView.LastSnapshot.Timeline == 2);
            Assert.AreEqual(before, BattleSave.Fingerprint(host.Game));
            Assert.IsFalse(local.Seat2.MatchView.LastSnapshot.CanUndo);
        });

        public void TestWM060UndoDiscardDuringOpponentCurb() => LocalTest(() =>
        {
            var local = Room();
            const string deck = "res://Decks/default_deck.json";
            Assert.IsTrue(local.BeginMatch(deck, deck, out var error, 71), error);
            Pump(local, () => local.IsInMatchStage);
            var host = Host(local);
            // Set up identical field cards in the original engine and its replay.
            static GameInitializer Setup(GameInitializer game)
            {
                game.TurnManager.OnTurnStarted += turn =>
                {
                    if (turn != 1) return;
                    game.TurnManager.SetTriggerView(new EnterAllTriggerView());
                    JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM060_duoqingdaliya"));
                    game.AreaManager.AddPowerMark(JzWmFixture.Area(game), 2, 2);
                    game.AreaManager.AddPowerMark(JzWmFixture.Area(game, 1), 2, 2);
                    JzWmFixture.Field(game, JzWmFixture.Probe("wm-enter-criminal", "罪犯"));
                };
                return game;
            }
            Setup(host.Game);
            var rebuild = host.RebuildGame;
            host.RebuildGame = seed => Setup(rebuild(seed));
            local.Seat1.MatchView.OnClientChoiceRequest += _ => { };
            local.Seat2.MatchView.OnClientChoiceRequest += _ => { };
            local.Seat1.SendMatchIntent(Kind.MulliganReport);
            local.Seat2.SendMatchIntent(Kind.MulliganReport);
            Pump(local, () => host.Game.TurnManager.TurnCount == 1);
            if (host.Gateway.PeekPendingRequest(1) is { RequestKind: ChoiceRequest.Kind.SelectTriggerOrder } order)
            {
                local.Seat1.SendChoiceResult(new ChoiceResult { RequestId = order.RequestId, SelectedIndices = { 0 } });
                local.PumpOnce(0.05);
            }
            for (int i = 0; i < 4 && host.Gateway.PendingCount() == 0; i++)
            {
                (host.Game.TurnManager.PriorityPlayerId == 1 ? local.Seat1 : local.Seat2).SendMatchIntent(Kind.Pass);
                local.PumpOnce(0.05);
            }
            var discard = host.Gateway.PeekPendingRequest(1);
            Assert.IsNotNull(discard, "抓牌后应询问弃牌");
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, discard.RequestKind);
            var before = BattleSave.Fingerprint(host.Game);
            void Pick(ChoiceRequest request, int i) =>
                local.Seat1.SendChoiceResult(new ChoiceResult { RequestId = request.RequestId,
                    SelectedUid = request.OptionUids[i], SelectedUids = { request.OptionUids[i] } });
            Pick(discard, 0);
            Pump(local, () => host.Gateway.PendingCount(2) == 1);
            var curb = host.Gateway.PeekPendingRequest(2);
            Assert.AreEqual(ChoiceRequest.Kind.CurbMarks, curb.RequestKind);
            local.Seat2.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.Seat2.MatchView.LastSnapshot.Timeline == 1);
            Assert.AreEqual(0, host.Gateway.PendingCount(2));
            Assert.AreEqual(before, BattleSave.Fingerprint(host.Game));
            var again = host.Gateway.PeekPendingRequest(1);
            Assert.AreNotEqual(discard.RequestId, again.RequestId);
            Pick(again, 1);
            Pump(local, () => host.Gateway.PendingCount(2) == 1);
            Assert.AreNotEqual(curb.RequestId, host.Gateway.PeekPendingRequest(2).RequestId);
            Assert.AreEqual(CardZone.Hand, host.Game.CardManager.GetInstance(discard.OptionUids[0]).CurrentZone);
            Assert.AreNotEqual(CardZone.Hand, host.Game.CardManager.GetInstance(discard.OptionUids[1]).CurrentZone);
        });

        public void TestReopenSecretDuelChoice() => LocalTest(() =>
        {
            var local = StartTimelineRoom();
            var host = Host(local);
            var original = BattleSave.Fingerprint(host.Game);
            local.Seat1.MatchView.OnClientChoiceRequest += _ => { };
            local.Seat2.MatchView.OnClientChoiceRequest += _ => { };
            local.Seat1.SendMatchIntent(Kind.DebugCommand, "secretduel 1");
            Pump(local, () => host.Gateway.PendingCount() > 0);
            var req = host.Gateway.PeekPendingRequest(1) ?? host.Gateway.PeekPendingRequest(2);
            string Reply(ChoiceRequest question) => ChoiceSerializer.SerializeResult(new ChoiceResult
                { RequestId = question.RequestId, SelectedUid = question.OptionUids[0], Confirmed = true });
            string stale = Reply(req);
            Assert.IsTrue(host.TryHandleChoiceResult(stale, req.PlayerId));
            local.PumpOnce(0.05);
            local.Seat1.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.Seat1.MatchView.LastSnapshot.Timeline == 1);
            var restored = host.Gateway.PeekPendingRequest(req.PlayerId);
            Assert.IsNotNull(restored);
            Assert.AreNotEqual(req.RequestId, restored.RequestId);
            Assert.IsTrue(host.Clock.IsTiming(req.PlayerId));
            Assert.IsFalse(host.TryHandleChoiceResult(stale, req.PlayerId));
            Assert.IsTrue(host.TryHandleChoiceResult(Reply(restored), req.PlayerId));
            Assert.IsNotNull(host.Gateway.PeekPendingRequest(2), "改选后应继续向乙提问");
            local.PumpOnce(0.05);
            local.Seat1.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.Seat1.MatchView.LastSnapshot.Timeline == 2);
            local.Seat1.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.Seat1.MatchView.LastSnapshot.Timeline == 3);
            Assert.AreEqual(original, BattleSave.Fingerprint(host.Game));
            Assert.AreEqual(0, host.Gateway.PendingCount());
        });

        public void TestBotMustWaitAtRestoredChoice() => LocalTest(() =>
        {
            var local = Room();
            local.Seat1IsBot = true;
            var deck = BotDeckCatalog.DefaultDeckPath;
            Assert.IsTrue(local.BeginMatch(deck, deck, out var error, 71), error);
            Pump(local, () => local.IsInMatchStage);
            local.Seat2.MatchView.OnClientChoiceRequest += _ => { };
            local.Seat2.SendMatchIntent(Kind.MulliganReport);
            Pump(local, () => local.CanExport);
            var host = Host(local);
            local.Seat2.SendMatchIntent(Kind.DebugCommand, "secretduel 1");
            Pump(local, () => host.Gateway.PendingCount(2) == 1);
            var answered = local.Seat1Bot.ChoicesAnswered;
            local.Seat2.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.BotsPaused);
            for (int i = 0; i < 10; i++) local.PumpOnce(0.05);
            Assert.AreEqual(answered, local.Seat1Bot.ChoicesAnswered);
            Assert.AreEqual(1, host.Gateway.PendingCount(1));
            Assert.IsFalse(host.Clock.IsTiming(1));
            local.ContinueBots();
            Pump(local, () => host.Gateway.PendingCount(2) == 1);
            Assert.AreEqual(answered + 1, local.Seat1Bot.ChoicesAnswered);
        });

        public void TestOnlineConsentAndStaleInput()
        {
            var bus = new LoopbackTransport();
            bus.Start();
            var room = new RoomSession { RoomId = "consent" };
            var factory = new ServerMatchFactory(null, bus) { MatchSeed = 71 };
            room.Seat(1).Deck = room.Seat(2).Deck = DeckListLoader.Load("res://Decks/default_deck.json");
            // 确保任意种子起手都有一费角色和同色资产。
            room.Seat(1).Deck.Cards = room.Seat(1).Deck.Cards.Take(1).ToList();
            room.Seat(1).Deck.Cards[0].Copies = 52;
            var host = (MatchHost)factory.Create(room);
            var streams = new[] { null, new SnapshotStreamAssembler(), new SnapshotStreamAssembler() };
            IntentResult result = null;
            bool Send(int seat, Kind kind, string uid = null, int? epoch = null, string target = null)
            {
                var intent = PlayerIntent.Create(seat, kind);
                intent.Timeline = epoch ?? streams[seat].Last.Timeline;
                if (uid != null) intent.Args.Add(uid);
                if (target != null) intent.Args.Add(target);
                result = null;
                host.HandleMessage($"p{seat}", NetEnvelope.Types.Intent, IntentSerializer.SerializeIntent(intent));
                return result?.Success == true;
            }
            try
            {
                foreach (int seat in new[] { 1, 2 })
                {
                    bus.RegisterSession($"p{seat}", msg =>
                    {
                        if (SnapshotStreamAssembler.IsSnapshotMessage(msg))
                            Assert.IsTrue(streams[seat].TryAccept(msg, out _));
                        else if (NetEnvelope.UnwrapType(msg) == NetEnvelope.Types.IntentResult)
                            result = IntentSerializer.DeserializeResult(NetEnvelope.UnwrapPayload(msg));
                    });
                    host.BindSeat(seat, $"p{seat}");
                }
                host.StartServing();
                host.StartMulligan();
                Assert.IsFalse(host.CanExport);
                Assert.IsTrue(Send(1, Kind.MulliganReport));
                Assert.IsTrue(Send(2, Kind.MulliganReport));
                var turn = host.Game.TurnManager;
                for (int i = 0; i < 10 && !turn.IsActionPhase(); ++i) Send(turn.PriorityPlayerId, Kind.Pass);
                int player = turn.PriorityPlayerId;
                string uid = host.Game.ZoneManager.GetZoneCards(CardZone.Hand, player)[0].UID;
                Assert.IsTrue(Send(player, Kind.EstablishAsset, uid));
                Assert.IsFalse(Send(2, Kind.Undo));
                var original = BattleSave.Fingerprint(host.Game);
                Assert.IsFalse(Send(2, Kind.DebugCommand, "snapmark"));
                Assert.IsFalse(Send(2, Kind.DebugCommand, "setassetfromdeck 2 1"));
                Assert.IsFalse(Send(1, Kind.DrawCards, "1"));
                Assert.IsTrue(streams[1].Last.ExportSeed == null && streams[2].Last.ExportSeed == null);
                Assert.IsTrue(Send(2, Kind.UndoRequest));
                Assert.IsFalse(Send(1, Kind.DebugCommand, "setassetfromdeck 1 1"));
                Assert.IsFalse(Send(2, Kind.DebugCommand, "setassetfromdeck 2 1"));
                Assert.AreEqual(original, BattleSave.Fingerprint(host.Game));
                Assert.IsFalse(Send(2, Kind.UndoAccept));
                Assert.AreEqual(2, streams[1].Last.UndoRequestedBy);
                Assert.IsTrue(streams[1].Last.ExportSeed == null && streams[2].Last.ExportSeed == null);
                Assert.IsTrue(Send(1, Kind.UndoClose));
                Assert.IsFalse(Send(1, Kind.UndoAccept));
                Assert.IsFalse(Send(2, Kind.DebugCommand, "snaprestore"));
                Assert.IsTrue(Send(1, Kind.UndoRequest));
                Assert.IsTrue(Send(2, Kind.UndoAccept));
                Assert.IsTrue(streams[1].Last.CanUndo && streams[2].Last.CanUndo);
                int seed = ((SeededRandomSource)host.Game.RandomSource).Seed;
                Assert.IsTrue(streams[1].Last.ExportSeed == seed && streams[2].Last.ExportSeed == seed);
                Assert.IsTrue(Send(1, Kind.DebugCommand, "setassetfromdeck 1 1"));
                Assert.IsTrue(Send(2, Kind.DebugCommand, "setassetfromdeck 2 1"));
                Assert.AreNotEqual(original, BattleSave.Fingerprint(host.Game));
                Assert.IsTrue(Send(2, Kind.Undo));
                Assert.AreEqual(1, streams[1].Last.Timeline);
                Assert.AreEqual(1, streams[2].Last.Timeline);
                Assert.IsFalse(Send(player, Kind.EstablishAsset, uid, 0));
                Assert.IsTrue(Send(1, Kind.Undo));
                Assert.AreEqual(original, BattleSave.Fingerprint(host.Game));
                Assert.IsTrue(Send(1, Kind.Undo));
                Assert.IsTrue(Send(player, Kind.EstablishAsset, uid));
                Assert.IsTrue(Send(1, Kind.Undo));
                Assert.IsTrue(Send(player, Kind.EstablishAsset, uid));
                string card = host.Game.ZoneManager.GetZoneCards(CardZone.Hand, player)[0].UID;
                string area = host.Game.AreaManager.GetOrderedAreaUids()[0];
                string ready = BattleSave.Fingerprint(host.Game);
                Assert.IsTrue(Send(player, Kind.PlayCard, card, target: area), result?.Error);
                Assert.IsFalse(host.Game.StackManager.IsEmpty);
                string played = BattleSave.Fingerprint(host.Game);
                Assert.IsTrue(Send(host.Game.TurnManager.PriorityPlayerId, Kind.Pass));
                string pending = BattleSave.Fingerprint(host.Game);
                Assert.IsTrue(Send(host.Game.TurnManager.PriorityPlayerId, Kind.Pass));
                Assert.AreEqual(CardZone.AreaZone, host.Game.CardManager.GetInstance(card).CurrentZone);
                Assert.IsTrue(Send(2, Kind.Undo));
                Assert.AreEqual(pending, BattleSave.Fingerprint(host.Game), "结算前应仍在堆叠，保留第一次让过");
                Assert.IsTrue(Send(1, Kind.Undo));
                Assert.AreEqual(played, BattleSave.Fingerprint(host.Game));
                Assert.IsTrue(Send(2, Kind.Undo));
                Assert.AreEqual(ready, BattleSave.Fingerprint(host.Game), "再撤销应回到打出前，恢复费用");
                Assert.IsTrue(Send(2, Kind.UndoClose));
                Assert.IsFalse(streams[1].Last.UndoEnabled || streams[2].Last.UndoEnabled);
                Assert.IsTrue(streams[1].Last.ExportSeed == null && streams[2].Last.ExportSeed == null);
                Assert.IsFalse(Send(1, Kind.Undo));
                Assert.IsFalse(Send(2, Kind.Undo));
                Assert.IsFalse(Send(1, Kind.DebugCommand, "setassetfromdeck 1 1"));
                Assert.IsFalse(Send(2, Kind.DebugCommand, "setassetfromdeck 2 1"));
                Assert.AreEqual(ready, BattleSave.Fingerprint(host.Game));
            }
            finally { host.StopServing(); factory.Destroy(room); bus.Stop(); }
        }

        public void TestChallengeExportAndImportSkipProgress() => LocalTest(() =>
        {
            var local = Room();
            var rival = SoloChallenge.Rivals.First(r => r.Id == "white-anglican");
            local.Challenge = rival;
            local.Seat2IsBot = true;
            Assert.IsTrue(local.BeginMatch("res://Decks/default_deck.json", rival.Deck.DeckPath, out var error, int.MinValue), error);
            Pump(local, () => local.IsInMatchStage);
            local.Seat1.SendMatchIntent(Kind.MulliganReport);
            Pump(local, () => local.CanExport && Host(local).Game.TurnManager.PriorityPlayerId == 1);
            Assert.IsTrue(local.RecordsChallenge);
            string json = null;
            local.ExportBattle(s => json = s);
            Assert.IsFalse(local.RecordsChallenge);
            LocalMatchLauncher.StopIfRunning();

            local = Room();
            local.ImportBattle(json);
            Pump(local, () => local.IsInMatchStage);
            Assert.IsFalse(local.RecordsChallenge);
            Assert.AreEqual(rival, local.Challenge);
            Assert.IsTrue(local.Seat1.MatchView.LastSnapshot.ExportSeed == (SeededRandomSource.SeedOverride ?? int.MinValue));
            Assert.IsTrue(local.Seat2IsBot && !local.Seat1IsBot);
            var saved = BattleSave.Decode(json);
            Assert.AreEqual(saved.State, BattleSave.Fingerprint(Host(local).Game));
            saved.Steps[0].Action = PlayerIntent.Create(saved.Steps[0].Seat, Kind.DebugCommand, "restore");
            saved.Steps[0].Reply = null;
            try { saved.Encode(); Assert.IsTrue(false, "不允许从文件重放任意调试指令"); }
            catch (InvalidDataException) { }
        });

        public void TestBotsResumeAfterRewindAndImport() => CheckBotsResume("green-black-renown");
        public void TestBotsReplayOpeningSearchBeforeMulligan() => CheckBotsResume("blue-dragon-feast");

        private static void CheckBotsResume(string profile) => LocalTest(() =>
        {
            var local = Room();
            local.Seat1IsBot = local.Seat2IsBot = true;
            local.Seat2BotDifficulty = BotDifficulty.Hard;
            Assert.IsTrue(local.BeginMatch(BotDeckCatalog.DefaultDeckPath, BotDeckCatalog.Profiles.First(p => p.Id == profile).DeckPath, out var error), error);
            Pump(local, () => local.IsInMatchStage && local.CanExport &&
                local.Seat1.MatchView.LastSnapshot.CanUndo && Host(local).Game.TurnManager.TurnCount >= 2);
            local.Seat1.SendMatchIntent(Kind.Undo);
            Pump(local, () => local.BotsPaused);
            string json = null;
            local.ExportBattle(s => json = s);
            if (profile == "blue-dragon-feast")
                Assert.IsTrue(BattleSave.Decode(json).Steps.Any(s => s.Seat == 2 && s.Reply != null),
                    "需要保留秘社起手检索的 BOT 决策");
            var saved = BattleSave.Fingerprint(Host(local).Game);
            int turn = Host(local).Game.TurnManager.TurnCount;
            local.ContinueBots();
            Pump(local, () => Host(local).Game.TurnManager.TurnCount > turn);
            LocalMatchLauncher.StopIfRunning();
            local = Room();
            local.ImportBattle(json);
            Pump(local, () => local.IsInMatchStage);
            Assert.IsTrue(local.BotsPaused && local.BothSeatsAreBots);
            Assert.AreEqual(BotDifficulty.Hard, local.Bot.Difficulty);
            Assert.AreEqual(saved, BattleSave.Fingerprint(Host(local).Game));
            local.ContinueBots();
            Pump(local, () => Host(local).Game.TurnManager.TurnCount > turn);
        });
    }
}
