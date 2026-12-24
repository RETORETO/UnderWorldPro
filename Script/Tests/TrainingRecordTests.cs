using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Script.Enums;
using Script.Net;
using Script.Net.Account;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.Tests
{
    public class TrainingRecordTests : TestRunner
    {
        private static string Temp() => Path.Combine(Path.GetTempPath(),"uwpro-training-"+Guid.NewGuid().ToString("N"));
        private static string Read(byte[] bytes)
        {
            using var zip = new GZipStream(new MemoryStream(bytes),CompressionMode.Decompress);
            using var reader = new StreamReader(zip);
            return reader.ReadToEnd();
        }

        private static (string id, byte[] bytes) Fixture()
        {
            var room = new RoomSession();
            string id = null; byte[] bytes = null;
            var capture = TrainingTrace.Local(room,false,true,"Medium","challenge",(i,b) => { id=i; bytes=b; });
            var full = new GameSnapshot { TurnCount=1, FirstPlayerId=1, ExportSeed=123 };
            full.Zones.Add(new ZoneCardRef { Uid="own",TemplateUid="own-visible",Zone=CardZone.Hand,ZoneOwnerId=1 });
            full.Zones.Add(new ZoneCardRef { Uid="secret",TemplateUid="opponent-private",Zone=CardZone.Hand,ZoneOwnerId=2 });
            full.Zones.Add(new ZoneCardRef { Uid="future",TemplateUid="future-private",Zone=CardZone.Deck,ZoneOwnerId=1 });
            var view = SnapshotFilter.ForPlayer(full,1,new GameViewSnap { ViewerPlayerId=1 });
            capture.View(1,view);
            var deny = PlayerIntent.Create(1,PlayerIntent.Kind.PlayCard,"rejected-private-text");
            capture.Intent(1,deny); capture.Ack(1,deny.IntentId,false);
            var take = PlayerIntent.Create(1,PlayerIntent.Kind.Pass);
            capture.Intent(1,take); capture.Ack(1,take.IntentId,true);
            capture.Winner(2); capture.FinishIfWon(2,3,9);
            capture.FinishIfWon(2,3,9);
            Assert.IsNotNull(bytes);
            var text = Read(bytes);
            Assert.IsTrue(text.Contains("own-visible"));
            Assert.IsFalse(text.Contains("opponent-private") || text.Contains("future-private") || text.Contains("rejected-private-text"));
            Assert.IsFalse(text.Contains("exportSeed"));
            using var end = JsonDocument.Parse(text.TrimEnd().Split('\n').Last());
            Assert.AreEqual(1,end.RootElement.GetProperty("first").GetInt32());
            Assert.AreEqual(2,end.RootElement.GetProperty("winner").GetInt32());
            return (id,bytes);
        }

        public void TestTrainingPrivacyArchiveAndDuplicate()
        {
            var (id,bytes)=Fixture();
            var root=Temp();
            try
            {
                Assert.IsTrue(TrainingRecordStore.Validate(id,bytes,"client"));
                Assert.IsFalse(TrainingRecordStore.Validate(id,bytes,"authority"));
                Assert.IsFalse(TrainingRecordStore.Validate("../escape",bytes,"client"));
                Assert.IsFalse(TrainingRecordStore.Validate(id,new byte[]{1,2,3},"client"));
                Assert.IsFalse(TrainingRecordStore.Validate(id,new byte[TrainingRecordStore.MaxCompressed+1],"client"));
                Assert.IsTrue(TrainingRecordStore.Save(root,"a-123456789abc",id,bytes,"client"));
                Assert.IsTrue(TrainingRecordStore.Save(root,"a-123456789abc",id,bytes,"client"));
                Assert.AreEqual(1,Directory.GetFiles(root,"*.jsonl.gz",SearchOption.AllDirectories).Length);
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
        }

        public void TestBrowserProducedGzipPassesServerValidation()
        {
            var bytes=Godot.FileAccess.GetFileAsBytes("res://Script/Tests/Fixtures/training-web-synthetic.jsonl.gz");
            string json=Read(bytes);
            using var doc=JsonDocument.Parse(json.Split('\n')[0]);
            var id=doc.RootElement.GetProperty("id").GetString();
            Assert.IsTrue(TrainingRecordStore.Validate(id,bytes,"client"));
            Assert.IsFalse(TrainingRecordStore.Validate(id,bytes,"authority"));
            Assert.IsTrue(json.Contains("MulliganReport") && json.Contains("Concede"));
            Assert.IsTrue(json.Contains("\"winner\":2"));
        }

        public void TestClientQueuePersistReadAndAck()
        {
            var (id,bytes)=Fixture();
            string owner="a-"+Guid.NewGuid().ToString("N")[..12];
            string path="user://training-pending/"+owner+"/"+id+".jsonl.gz";
            try
            {
                Assert.IsTrue(TrainingClientQueue.Persist(owner,id,bytes));
                Assert.IsFalse(TrainingClientQueue.Persist(owner,id,bytes));
                Assert.IsTrue(bytes.SequenceEqual(Godot.FileAccess.GetFileAsBytes(path)));
                Assert.IsTrue(TrainingClientQueue.Acknowledge(path));
                Assert.IsTrue(TrainingClientQueue.Acknowledge(path));
                Assert.IsFalse(Godot.FileAccess.FileExists(path));
            }
            finally { TrainingClientQueue.Acknowledge(path); }
        }

        public void TestConsentAndIncompleteOrDebugNeverSaved()
        {
            var room = new RoomSession();
            var root=Temp();
            Assert.IsNull(TrainingTrace.Online(room,root));
            room.Seat(1).TrainingConsent=true;
            Assert.IsNull(TrainingTrace.Online(room,root));
            room.Seat(2).TrainingConsent=true;
            var online=TrainingTrace.Online(room,root);
            Assert.IsNotNull(online); online.Cancel();
            room.Seat(2).IsBot=true;
            int saves=0;
            var trace=TrainingTrace.Local(room,false,true,"Medium","solo",(_,_)=>saves++);
            trace.FinishIfWon(1,0,0); trace.Cancel();
            var pm=TrainingTrace.Local(room,false,true,"Medium","solo",(_,_)=>saves++);
            pm.Intent(1,PlayerIntent.Create(1,PlayerIntent.Kind.DebugCommand,"private"));
            pm.Winner(1); pm.FinishIfWon(1,8,0);
            Assert.AreEqual(0,saves);
        }

        public void TestUploadRequiresBoundAccountAndDoesNotAlterStandings()
        {
            var (id,bytes)=Fixture();
            var dir=Temp(); Directory.CreateDirectory(dir);
            var store=new FileAccountStore(dir);
            var svc=new AccountService(store,AuthTokenService.LoadOrCreate(Path.Combine(dir,"token.key")));
            var bus=new LocalMatchTransport();
            var host=new ServerHost(bus,new ServerConfig { DataDir=dir },null,accounts:svc);
            try
            {
                host.Start(); var client=bus.CreateClient(); LobbyResponse reply=null;
                client.OnSessionMessage((_,message)=>
                {
                    if (NetEnvelope.UnwrapType(message)==NetEnvelope.Types.LobbyResponse)
                        reply=LobbySerializer.DeserializeResponse(NetEnvelope.UnwrapPayload(message));
                });
                client.Start(); int seq=0;
                LobbyResponse Request(LobbyRequest request)
                {
                    reply=null; request.RequestId=(++seq).ToString();
                    client.SendToServer(NetEnvelope.Wrap(NetEnvelope.Types.LobbyRequest,LobbySerializer.Serialize(request)));
                    host.Poll(); client.Poll(); Assert.IsNotNull(reply); return reply;
                }
                var hello=Request(new LobbyRequest { Kind=LobbyRequestKind.Hello,ProtocolVersion=LobbyProtocol.ProtocolVersion,
                    PlayerName="训练测试",GuestKey="AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" });
                Assert.IsTrue(hello.Ok);
                LobbyRequest Upload() => new() { Kind=LobbyRequestKind.UploadTrainingRecord,TrainingId=id,
                    TrainingData=Convert.ToBase64String(bytes) };
                Assert.IsFalse(Request(Upload()).Ok);
                var login=Request(new LobbyRequest { Kind=LobbyRequestKind.Login,AccountName="trainingtest",Password="testpass123" });
                Assert.IsTrue(login.Ok);
                Assert.IsTrue(Request(Upload()).Ok);
                Assert.IsTrue(Request(Upload()).Ok);
                Assert.AreEqual(1,Directory.GetFiles(dir,"*.jsonl.gz",SearchOption.AllDirectories).Length);
                var reloaded=store.Load(login.Account.AccountId);
                Assert.AreEqual(0,reloaded.Wins); Assert.AreEqual(0,reloaded.Losses);
            }
            finally { host.Stop(); if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }

        public void TestActualLocalBotConfiguredAfterJoiningRoomRecordsHuman()
        {
            bool saved=LocalMatchLauncher.AutoEnterArena; LocalMatchLauncher.AutoEnterArena=false;
            try
            {
                Assert.IsTrue(LocalMatchLauncher.Start(out var error),error);
                var local=LocalMatchLauncher.Instance;
                void Pump(Func<bool> done)
                {
                    for(int i=0;i<500 && !done()&&!local.IsFailed;i++) local.PumpOnce(.05);
                    Assert.IsTrue(done(),local.LastError??"未推进");
                }
                Pump(()=>local.IsWaitingDecksStage);
                local.Seat2IsBot=true;
                Assert.IsTrue(local.BeginMatch("res://Decks/圣公会 BOT.json","res://Decks/绿黑速攻 BOT.json",out error),error);
                Pump(()=>local.IsInMatchStage);
                var room=local.Host.Lobby.GetRoom(local.RoomId);
                var match=(MatchHost)room.Match;
                Assert.IsFalse(room.Seat(2).IsBot,"单机房间元数据未声明 JoinAsBot");
                Assert.IsTrue(local.Seat2IsBot);
                Assert.IsNull(TrainingTrace.Local(room,false,false,"Medium","solo",(_,_)=>{}));
                Assert.IsNull(TrainingTrace.Local(room,true,true,"Medium","solo",(_,_)=>{}));
                string id=null; byte[] bytes=null;
                match.Training=TrainingTrace.Local(room,local.Seat1IsBot,local.Seat2IsBot,"Medium","solo",(i,b)=>{id=i;bytes=b;});
                Assert.IsNotNull(match.Training);
                match.PushSnapshot();
                local.Seat1.SendMatchIntent(PlayerIntent.Kind.MulliganReport);
                Pump(()=>match.Game.TurnManager.TurnCount==1);
                local.Seat1.SendMatchIntent(PlayerIntent.Kind.Concede);
                Pump(()=>match.IsOver);
                Assert.IsNotNull(bytes);
                Assert.IsTrue(TrainingRecordStore.Validate(id,bytes,"client"));
                using var doc=JsonDocument.Parse(Read(bytes).Split('\n')[0]);
                var decks=doc.RootElement.GetProperty("decks").EnumerateArray().ToArray();
                Assert.AreEqual(2,decks.Length);
                Assert.IsFalse(decks[0].GetProperty("bot").GetBoolean());
                Assert.IsTrue(decks[1].GetProperty("bot").GetBoolean());
            }
            finally { LocalMatchLauncher.StopIfRunning(); LocalMatchLauncher.AutoEnterArena=saved; }
        }

        public void TestActualLocalHostAcceptedMulliganAndConcedeRecordsOnce()
        {
            bool saved=LocalMatchLauncher.AutoEnterArena; LocalMatchLauncher.AutoEnterArena=false;
            var dir=Temp();
            try
            {
                Assert.IsTrue(LocalMatchLauncher.Start(out var error),error);
                var local=LocalMatchLauncher.Instance;
                void Pump(Func<bool> done)
                {
                    for(int i=0;i<240 && !done()&&!local.IsFailed;i++) local.PumpOnce(.05);
                    Assert.IsTrue(done(),local.LastError??"未推进");
                }
                Pump(()=>local.IsWaitingDecksStage);
                Assert.IsTrue(local.BeginMatch("res://Decks/default_deck.json","res://Decks/default_deck.json",out error),error);
                Pump(()=>local.IsInMatchStage);
                var room=local.Host.Lobby.GetRoom(local.RoomId);
                var match=(MatchHost)room.Match;
                room.Seat(1).TrainingConsent=room.Seat(2).TrainingConsent=true;
                match.Training=TrainingTrace.Online(room,dir);
                match.PushSnapshot();
                local.Seat1.SendMatchIntent(PlayerIntent.Kind.MulliganReport);
                local.Seat2.SendMatchIntent(PlayerIntent.Kind.MulliganReport);
                Pump(()=>match.Game.TurnManager.TurnCount==1);
                local.Seat2.SendMatchIntent(PlayerIntent.Kind.Concede);
                Pump(()=>match.IsOver);
                var paths=Directory.GetFiles(dir,"*.jsonl.gz",SearchOption.AllDirectories);
                Assert.AreEqual(1,paths.Length);
                string text=Read(File.ReadAllBytes(paths[0]));
                Assert.IsTrue(text.Contains("MulliganReport") && text.Contains("Concede"));
                Assert.IsTrue(text.Contains("\"winner\":1"));
            }
            finally
            {
                LocalMatchLauncher.StopIfRunning(); LocalMatchLauncher.AutoEnterArena=saved;
                if(Directory.Exists(dir)) Directory.Delete(dir,true);
            }
        }
    }
}