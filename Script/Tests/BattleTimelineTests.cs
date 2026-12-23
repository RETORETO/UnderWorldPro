using System;
using System.IO;
using System.Linq;
using Script.UI;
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
            Pump(local, () => local.Seat1.MatchView.LastSnapshot.CanUndo);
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
                Assert.IsTrue(undo.Disabled);
            }
            finally { arena.DetachLauncher(); arena.Free(); }
            Assert.AreEqual(before, BattleSave.Fingerprint(host.Game));
            Assert.IsTrue(host.Game.PlayerManager.HasEstablishAssetCharge(seat));
            Assert.IsFalse(local.Seat2.MatchView.LastSnapshot.CanUndo);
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
            Pump(local, () => local.Seat1.MatchView.LastSnapshot.CanUndo);
            Assert.AreEqual(after, BattleSave.Fingerprint(host.Game));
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
                Assert.IsTrue(Send(2, Kind.UndoRequest));
                Assert.IsFalse(Send(1, Kind.DebugCommand, "setassetfromdeck 1 1"));
                Assert.IsFalse(Send(2, Kind.DebugCommand, "setassetfromdeck 2 1"));
                Assert.AreEqual(original, BattleSave.Fingerprint(host.Game));
                Assert.IsFalse(Send(2, Kind.UndoAccept));
                Assert.AreEqual(2, streams[1].Last.UndoRequestedBy);
                Assert.IsTrue(Send(1, Kind.UndoClose));
                Assert.IsFalse(Send(1, Kind.UndoAccept));
                Assert.IsFalse(Send(2, Kind.DebugCommand, "snaprestore"));
                Assert.IsTrue(Send(1, Kind.UndoRequest));
                Assert.IsTrue(Send(2, Kind.UndoAccept));
                Assert.IsTrue(streams[1].Last.CanUndo && streams[2].Last.CanUndo);
                Assert.IsTrue(Send(1, Kind.DebugCommand, "setassetfromdeck 1 1"));
                Assert.IsTrue(Send(2, Kind.DebugCommand, "setassetfromdeck 2 1"));
                Assert.AreNotEqual(original, BattleSave.Fingerprint(host.Game));
                Assert.IsTrue(Send(2, Kind.Undo));
                Assert.AreEqual(1, streams[1].Last.Timeline);
                Assert.AreEqual(1, streams[2].Last.Timeline);
                Assert.IsFalse(Send(player, Kind.EstablishAsset, uid, 0));
                Assert.IsTrue(Send(player, Kind.EstablishAsset, uid));
                Assert.IsTrue(Send(1, Kind.Undo));
                Assert.IsTrue(Send(player, Kind.EstablishAsset, uid));
                string card = host.Game.ZoneManager.GetZoneCards(CardZone.Hand, player)[0].UID;
                string area = host.Game.AreaManager.GetOrderedAreaUids()[0];
                string ready = BattleSave.Fingerprint(host.Game);
                Assert.IsTrue(Send(player, Kind.PlayCard, card, target: area), result?.Error);
                Assert.IsFalse(host.Game.StackManager.IsEmpty);
                Assert.IsTrue(Send(host.Game.TurnManager.PriorityPlayerId, Kind.Pass));
                string pending = BattleSave.Fingerprint(host.Game);
                Assert.IsTrue(Send(host.Game.TurnManager.PriorityPlayerId, Kind.Pass));
                Assert.AreEqual(CardZone.AreaZone, host.Game.CardManager.GetInstance(card).CurrentZone);
                Assert.IsTrue(Send(2, Kind.Undo));
                Assert.AreEqual(pending, BattleSave.Fingerprint(host.Game), "结算前应仍在堆叠，保留第一次让过");
                Assert.IsTrue(Send(1, Kind.Undo));
                Assert.AreEqual(ready, BattleSave.Fingerprint(host.Game), "再撤销应回到打出前，恢复费用");
                Assert.IsTrue(Send(2, Kind.UndoClose));
                Assert.IsFalse(streams[1].Last.UndoEnabled || streams[2].Last.UndoEnabled);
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
            Assert.IsTrue(local.BeginMatch("res://Decks/default_deck.json", rival.Deck.DeckPath, out var error), error);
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
