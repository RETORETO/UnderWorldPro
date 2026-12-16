using System.Linq;
using Script.Enums;
using Script.IO;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.Tests
{
    public class BqCoreAreaTests : TestRunner
    {
        private const string CouncilPath = "res://Cards/Data/CouncilCards/BQ/MSBQ02_xiugesi.tres";
        private const string CorePath = "res://Cards/Data/PlayerCards/BQ/BQ046_tanxunzhemojiana.tres";
        private const string ProsperityCorePath = "res://Cards/Data/PlayerCards/BQ/BQ043_fanrongzheyisenhade.tres";
        private const string SacrificeCorePath = "res://Cards/Data/PlayerCards/BQ/BQ044_yimiezheebeiniya.tres";
        private const string TrackingCorePath = "res://Cards/Data/PlayerCards/BQ/BQ045_zhuizongzhehekate.tres";
        private const string CorrectionCorePath = "res://Cards/Data/PlayerCards/BH/BH022_xiuzhengzhetijia.tres";
        private const string CivilianPath = "res://Cards/Data/PlayerCards/JC/JC125_wuzhiluren.tres";
        private const string HideoutPath = "res://Cards/Data/PlayerCards/BH/BH059_peideluodecangshenchu.tres";

        [Scenario("SCN-MSBQ02-CORE-DECK-SEPARATE-AND-REQUIRED")]
        public void TestMSBQ02_核心选择独立于五十张主牌且经过房间卡组权威校验()
        {
            var deck = ShoggothDeck();
            var validator = new GameDeckValidator();
            string json = DeckListLoader.ToJsonText(deck);
            Assert.IsTrue(validator.Validate(json, null, out var restored, out _, out int count, out string error), error);
            Assert.AreEqual(50, count);
            Assert.AreEqual(CorePath, restored.CoreCharacterPath);
            Assert.IsFalse(restored.Cards.Any(entry => entry.TemplatePath == CorePath));

            deck.Cards[0].Copies--;
            Assert.IsFalse(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out count, out error));
            Assert.AreEqual(49, count);
            deck.Cards[0].Copies++;

            deck.Cards[0].Copies++;
            deck.Cards[1].Copies--;
            Assert.IsFalse(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out count, out error));
            Assert.AreEqual(50, count);
            Assert.IsTrue(error.Contains("命令"));
            deck.Cards[0].Copies--;
            deck.Cards[1].Copies++;

            deck.Cards[0].Copies--;
            deck.Cards.Add(new DeckList.DeckEntry
            {
                TemplatePath = "res://Cards/Data/PlayerCards/BQ/BQ039_donghezhitong.tres", Copies = 1,
            });
            Assert.IsFalse(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out count, out error));
            Assert.AreEqual(50, count);
            Assert.IsTrue(error.Contains("颜色") || error.Contains("派系"), error);
            deck.Cards.RemoveAt(deck.Cards.Count - 1);
            deck.Cards[0].Copies++;

            deck.CoreCharacterPath = "";
            Assert.IsFalse(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out _, out error));
            Assert.IsTrue(error.Contains("从卡池加入恰好一张"));
            deck.CoreCharacterPath = CivilianPath;
            Assert.IsFalse(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out _, out error));
            Assert.IsTrue(error.Contains("副名为「修格斯」"));

            var otherCouncil = DeckListLoader.Load("res://Decks/default_deck.json");
            otherCouncil.CoreCharacterPath = CorePath;
            Assert.IsFalse(validator.Validate(DeckListLoader.ToJsonText(otherCouncil), null, out _, out _, out _, out error));
            Assert.IsTrue(error.Contains("只有修格斯秘社"));
            otherCouncil.CoreCharacterPath = "";
            otherCouncil.Cards.Add(new DeckList.DeckEntry { TemplatePath = CorePath, Copies = 1 });
            Assert.IsFalse(validator.Validate(DeckListLoader.ToJsonText(otherCouncil), null, out _, out _, out _, out error));
            Assert.IsTrue(error.Contains("主牌组不能包含"));
        }

        public void Test核心从列表提取且读取只保留第一张秘社和正式玩家卡()
        {
            var deck = ShoggothDeck();
            deck.CoreCharacterPath = "";
            deck.Councils[0].Copies = 3;
            deck.Councils.Add(new DeckList.DeckEntry { TemplatePath = "res://invalid-second-council.tres" });
            deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = CorePath });
            deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = "res://Cards/Data/PlayerCards/TK/TK001_xingshi.tres", Copies = 30 });
            deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = "res://Cards/Data/PlayerCards/BH/ZHBH005_jihuaxunidaoshi.tres", Copies = 30 });
            var validator = new GameDeckValidator();
            // 提交原始牌表时拒绝指示物和转变面。旧牌表经导入、重新保存后才可提交。
            var raw = DeckListLoader.ToJsonText(deck);
            Assert.IsFalse(validator.Validate(raw, null, out _, out _, out _, out var invalid));
            Assert.IsTrue(invalid.Contains("TK001"), invalid);
            deck = DeckListLoader.LoadFromText(raw);
            Assert.IsTrue(deck.Cards.All(c => !DeckListLoader.IsIgnoredPlayerCardPath(c.TemplatePath)));
            Assert.IsTrue(validator.Validate(DeckListLoader.ToJsonText(deck), null,
                out var valid, out _, out int count, out var error), error);
            Assert.AreEqual(50, count);
            Assert.AreEqual(50, valid.TotalCardCount);
            Assert.AreEqual(1, valid.TotalCouncilCount);
            Assert.AreEqual(CouncilPath, valid.Councils[0].TemplatePath);
            Assert.AreEqual(CorePath, valid.CoreCharacterPath);

            deck.Cards.Single(c => c.TemplatePath == CorePath).Copies = 2;
            Assert.IsFalse(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out count, out error));
            Assert.AreEqual(50, count);
            Assert.IsTrue(error.Contains("当前 2 张"), error);
        }

        public void Test替换秘社只更新首位并保留其余秘社顺序()
        {
            var game = StartCoreGame();
            try
            {
                var first = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var nextTemplate = CardTemplateLookup.LoadCouncilByPath("res://Cards/Data/CouncilCards/JC/MSJC009_mishe.tres");
                var second = game.CardManager.CreateCardInstance(nextTemplate, 1);
                game.ZoneManager.MoveToCouncil(second, 1);
                Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, nextTemplate));
                var current = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1);
                Assert.AreEqual(2, current.Count);
                Assert.AreEqual(nextTemplate.UID, current[0].CouncilTemplate.UID);
                Assert.AreEqual(second.UID, current[1].UID);
                Assert.AreEqual(CardZone.Exiled, first.CurrentZone);
            }
            finally { game.Free(); }
        }

        [Scenario("SCN-A12-PRINTED-SHOGGOTH-COUNCIL-REQUIRED")]
        public void TestA12_修格斯限定十张真实卡牌逐张允许本方构筑并拒绝同组织秘社()
        {
            string[] cards =
            {
                "BQ050_pohuaiyu", "BQ051_dabaozou", "BQ060_liebian",
                "BQ063_shenhuaweiyan", "BQ066_jietouxianren", "BQ107_guyuzhuanjiapeideluo",
                "BQ112_bingfenggulingqin", "BQ113_chanwu", "BQ114_dongyuanshaosuo",
                "BQ115_shuimeizhenqu",
            };
            const string otherCouncil = "res://Cards/Data/CouncilCards/JC/MSJC005_guojiajigou.tres";
            var validator = new GameDeckValidator();
            foreach (string key in cards)
            {
                var deck = ShoggothDeck();
                string path = $"res://Cards/Data/PlayerCards/BQ/{key}.tres";
                var template = CardTemplateLookup.LoadPlayerByPath(path);
                Assert.IsNotNull(template, key);
                Assert.AreEqual("MSBQ02_xiugesi", template.RequiredCouncilUid);
                deck.Cards[0].Copies--;
                deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = path, Copies = 1 });
                Assert.IsTrue(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out int total, out string reason), reason);
                Assert.AreEqual(50, total);
                deck.CoreCharacterPath = null;
                deck.Councils[0].TemplatePath = otherCouncil;
                Assert.IsFalse(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out _, out reason), key);
                Assert.IsTrue(reason.Contains($"「{template.CardName}」仅限【修格斯】"), reason);
            }

            foreach (string key in new[] { "BQ112_bingfenggulingqin", "BQ114_dongyuanshaosuo", "BQ115_shuimeizhenqu" })
            {
                var uniqueDeck = ShoggothDeck();
                uniqueDeck.Cards[0].Copies -= 2;
                uniqueDeck.Cards.Add(new DeckList.DeckEntry
                {
                    TemplatePath = $"res://Cards/Data/PlayerCards/BQ/{key}.tres",
                    Copies = 2,
                });
                Assert.IsFalse(validator.Validate(DeckListLoader.ToJsonText(uniqueDeck), null, out _, out _, out _, out string uniqueError), key);
                Assert.IsTrue(uniqueError.Contains("同名卡张数超出限制"), uniqueError);
            }
        }

        [Scenario("SCN-CORE-LOYALTY-FIVE-REAL-PRINTS")]
        public void TestR67_五张印刷核忠诚的核心均可构筑且须由席位的核心区供应()
        {
            var deck = ShoggothDeck();
            var game = StartCoreGame();
            var gray = JzWmFixture.Load("JC", "JC057_jiankongyuan");
            var red = JzWmFixture.Load("JZ", "JZ030_moshilunzhe");
            for (int player = 1; player <= 2; player++)
                foreach (var asset in new[] { gray, red })
                    game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(asset, player), player);
            var candidates = Script.Data.Cards.CoreDeckRule.GetCoreCharacterTemplates();
            Assert.IsTrue(candidates.Select(card => card.ResourcePath).OrderBy(path => path)
                .SequenceEqual(new[] { CorePath, ProsperityCorePath, SacrificeCorePath, TrackingCorePath, CorrectionCorePath }
                    .OrderBy(path => path)));
            var validator = new GameDeckValidator();
            foreach (var candidate in candidates)
            {
                deck.CoreCharacterPath = candidate.ResourcePath;
                Assert.IsTrue(candidate.RequiresCoreLoyalty, candidate.UID);
                Assert.IsTrue(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out _, out string reason), reason);
                Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, candidate), candidate.UID);
                Assert.IsFalse(game.PlayerManager.CanPayLoyalty(2, candidate), candidate.UID);
            }
        }

        [Scenario("SCN-TK011-PERSISTENT-CORE-AREA-OPENING-AND-FILTERED-SNAPSHOT")]
        public void TestTK011_服务端房间开局五手牌另放核心_双端看见区域且核心离区后仍保留()
        {
            var validator = new GameDeckValidator();
            Assert.IsTrue(validator.Validate(DeckListLoader.ToJsonText(ShoggothDeck()), null, out var validated,
                out _, out _, out string error), error);

            var room = new RoomSession { RoomId = "tk011-opening" };
            room.Seat(1).Deck = validated;
            room.Seat(2).Deck = DeckListLoader.Load("res://Decks/default_deck.json");
            var factory = new ServerMatchFactory(null, new LoopbackTransport()) { MatchSeed = 20261208 };
            var host = (MatchHost)factory.Create(room);
            try
            {
                var game = host.Game;
                var core = game.ZoneManager.GetCoreCharacter(1);
                Assert.IsNotNull(core);
                Assert.AreEqual("BQ046_tanxunzhemojiana", core.PlayerTemplate.UID);
                Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
                Assert.AreEqual(5, game.TurnManager.GetHandOf(1).Count);
                Assert.AreEqual(45, game.TurnManager.GetDeckOf(1).Count);
                Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.CoreZone, 2).Count);
                Assert.IsFalse(game.AreaManager.GetOrderedAreaUids().Contains(core.UID));
                Assert.IsFalse(game.ZoneManager.GetZoneCards(CardZone.AreaZone, 0).Contains(core));

                for (int seat = 1; seat <= 2; seat++)
                {
                    var snap = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(game.BuildSnapshotFor(seat)));
                    Assert.IsTrue(snap.CoreAreaPlayers.SequenceEqual(new[] { 1 }));
                    var reference = snap.Zones.Single(card => card.Zone == CardZone.CoreZone);
                    Assert.AreEqual(1, reference.ZoneOwnerId);
                    Assert.AreEqual(core.PlayerTemplate.UID, reference.TemplateUid);
                    using var client = new ClientMatchView(new NetClientCardManager(), seat, ownsCardManager: true);
                    client.ApplySnapshot(snap);
                    Assert.AreEqual(core.PlayerTemplate.UID,
                        client.ClientZoneManager.GetZoneCards(CardZone.CoreZone, 1).Single().PlayerTemplate.UID);
                }

                game.ZoneManager.MoveToHand(core, 1);
                var opponentSnapshot = game.BuildSnapshotFor(2);
                Assert.IsTrue(opponentSnapshot.CoreAreaPlayers.SequenceEqual(new[] { 1 }));
                Assert.IsFalse(opponentSnapshot.Zones.Any(card => card.Zone == CardZone.CoreZone));
                Assert.IsFalse(opponentSnapshot.Zones.Any(card => card.Uid == core.UID), "核心移到对手手牌后按普通手牌隐藏");
                Assert.IsTrue(ReferenceEquals(core, game.ZoneManager.GetCoreCharacter(1)), "区域存在且核心仍为同一实例");

                game.ResetMatch();
                var newCore = game.ZoneManager.GetCoreCharacter(1);
                Assert.IsNotNull(newCore);
                Assert.IsFalse(ReferenceEquals(core, newCore));
                Assert.AreEqual(CardZone.CoreZone, newCore.CurrentZone);
                Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.CoreZone, 1).Count);
            }
            finally
            {
                factory.Destroy(room);
            }
        }

        [Scenario("SCN-TK011-CORE-RETURN-AFTER-DEATH")]
        [Scenario("SCN-TK011-REST-ONLY-ON-RETURN")]
        public void TestTK011_核心死亡后由原所属席位选择返核_实际返回加休整()
        {
            var game = StartCoreGame();
            var core = game.ZoneManager.GetCoreCharacter(1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, JzWmFixture.Area(game), entryControllerId: 2));
            Assert.AreEqual(0, gateway.PendingCount, "普通入场不能提出返核");
            Assert.AreEqual(2, core.ControllerId);
            Assert.IsTrue(game.CardManager.DestroyInstance(core, 1));
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, request?.RequestKind);
            Assert.AreEqual(1, request.PlayerId);
            Assert.AreEqual(CardZone.Graveyard, core.CurrentZone);
            Assert.AreEqual(0, game.ZoneManager.GetCoreRestMarks(1));
            Assert.IsTrue(game.TurnManager.IsAtomicLocked);

            gateway.AnswerAt(0, global::TurnManager.ReturnCoreUid);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            Assert.AreEqual(1, core.ControllerId);
            Assert.AreEqual(1, game.ZoneManager.GetCoreRestMarks(1));
            Assert.AreEqual(1, game.BuildSnapshotFor(2).CoreRestMarks[1]);
            Assert.IsFalse(game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Contains(core));
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-TK011-CORE-RETURN-ON-LATENT-AND-DECK-MOVE")]
        public void TestTK011_潜伏时可放弃_正面洗回才可返回_旧决定不影响新版本()
        {
            var game = StartCoreGame();
            var core = game.ZoneManager.GetCoreCharacter(1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, JzWmFixture.Area(game)));
            core.SetCovert(true);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            Assert.IsTrue(core.IsCovert);
            gateway.CancelAt(0);
            Assert.AreEqual(CardZone.AreaZone, core.CurrentZone);
            Assert.AreEqual(0, game.ZoneManager.GetCoreRestMarks(1));

            game.ZoneManager.MoveToDeckBottom(core, 1);
            Assert.IsTrue(game.TurnManager.GetDeckOf(1).Contains(core));
            Assert.AreEqual(0, gateway.PendingCount, "已放弃返核的暗藏者离场不再提出返核");
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, JzWmFixture.Area(game)));
            Assert.IsFalse(core.IsCovert);
            game.ZoneManager.MoveToDeckBottom(core, 1);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            Assert.IsTrue(game.TurnManager.GetDeckOf(1).Contains(core));
            gateway.AnswerAt(0, global::TurnManager.ReturnCoreUid);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            Assert.IsFalse(game.TurnManager.GetDeckOf(1).Contains(core));
            Assert.AreEqual(1, game.ZoneManager.GetCoreRestMarks(1));

            Assert.IsTrue(game.CardManager.MoveCardToArea(core, JzWmFixture.Area(game)));
            game.ZoneManager.MoveToGraveyard(core, 1);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            game.ZoneManager.MoveToHand(core, 1);
            gateway.AnswerAt(0, global::TurnManager.ReturnCoreUid);
            Assert.AreEqual(CardZone.Hand, core.CurrentZone);
            Assert.AreEqual(1, game.ZoneManager.GetCoreRestMarks(1));
            Assert.AreEqual(0, gateway.PendingCount, "从墓地回手不会为新版本提出返核");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-TK011-CORE-RETURN-FACE-UP-VERSION-ONLY")]
        public void TestTK011_核心区内及离开核心区变版均不询问_正面在场变版才可返核()
        {
            var game = StartCoreGame();
            var core = game.ZoneManager.GetCoreCharacter(1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            int initialVersion = core.VersionId;
            core.BumpVersion();
            core.SetCovert(true);
            core.SetCovert(false);
            Assert.IsTrue(core.VersionId > initialVersion);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            Assert.AreEqual(0, gateway.PendingCount);

            int beforeMove = core.VersionId;
            game.ZoneManager.MoveToHand(core, 1);
            Assert.IsTrue(core.VersionId > beforeMove);
            Assert.AreEqual(CardZone.Hand, core.CurrentZone);
            Assert.AreEqual(0, gateway.PendingCount, "原区域为核心区时不得出现返核窗");
            Assert.AreEqual(0, game.ZoneManager.GetCoreRestMarks(1));

            Assert.IsTrue(game.CardManager.MoveCardToArea(core, JzWmFixture.Area(game)));
            Assert.AreEqual(0, gateway.PendingCount, "进场时原区域为手牌");
            core.BumpVersion();
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, global::TurnManager.ReturnCoreUid);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            Assert.AreEqual(1, game.ZoneManager.GetCoreRestMarks(1));
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-TK011-CORE-AREA-PERSISTS-THROUGH-COUNCIL-REPLACEMENT")]
        [Scenario("SCN-TK011-CORE-AREA-WIN-RENOWN-AFTER-COUNCIL-REPLACEMENT")]
        [Scenario("SCN-R67-CORE-LOYALTY-FOLLOWS-PERSISTENT-SEAT")]
        public void TestTK011_实际打出JZ042更换秘社时区内和区外核心均保留原身份与休整()
        {
            foreach (bool remainsInCoreZone in new[] { true, false })
            {
                var game = StartCoreGame();
                var core = game.ZoneManager.GetCoreCharacter(1);
                var originalCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                string area = JzWmFixture.Area(game);
                Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));
                Assert.IsTrue(game.CardManager.DestroyInstance(core, 2));
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
                gateway.AnswerAt(0, global::TurnManager.ReturnCoreUid);
                Assert.AreEqual(1, game.ZoneManager.GetCoreRestMarks(1));
                if (!remainsInCoreZone) Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));
                CardZone before = core.CurrentZone;

                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("JZ", "JZ042_morizhongjianglin"), 1);
                game.ZoneManager.MoveToHand(spell, 1);
                foreach (var requirement in spell.PlayerTemplate.ColorLoyaltyRequirements)
                    for (int amount = 0; amount < requirement.Amount; amount++)
                    {
                        var redAsset = JzWmFixture.Load("JZ", "JZ030_moshilunzhe");
                        Assert.IsTrue(redAsset.Colors.Contains(requirement.Color));
                        game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(redAsset, 1), 1);
                    }
                game.PlayerManager.GrantTemporaryMana(1, spell.PlayerTemplate.Cost);
                game.TurnManager.FirstPlayerId = 1;
                game.PlayerManager.SetFirstPlayer(1);
                game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
                game.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID));
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
                var replacement = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                Assert.AreEqual("MSJZ03_morizhong", replacement.CouncilTemplate.UID);
                Assert.IsFalse(ReferenceEquals(originalCouncil, replacement));
                Assert.IsFalse(game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).Contains(originalCouncil));
                Assert.IsTrue(ReferenceEquals(core, game.ZoneManager.GetCoreCharacter(1)));
                Assert.AreEqual(before, core.CurrentZone);
                Assert.AreEqual(1, game.ZoneManager.GetCoreRestMarks(1));
                var grayAsset = JzWmFixture.Load("JC", "JC057_jiankongyuan");
                for (int seat = 1; seat <= 2; seat++)
                    game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(grayAsset, seat), seat);
                Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, core.PlayerTemplate));
                Assert.IsFalse(game.PlayerManager.CanPayLoyalty(2, core.PlayerTemplate));
                if (remainsInCoreZone)
                {
                    game.TurnManager.PriorityPlayerId = 1;
                    Assert.IsFalse(game.TurnManager.CheckPlayCardGate(1, core.UID, out string reason, out _));
                    Assert.IsTrue(reason.Contains("持续效果封锁"), reason);
                }
                for (int seat = 1; seat <= 2; seat++)
                {
                    var snap = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(game.BuildSnapshotFor(seat)));
                    Assert.IsTrue(snap.CoreAreaPlayers.SequenceEqual(new[] { 1 }));
                    Assert.AreEqual(1, snap.CoreRestMarks[1]);
                    Assert.IsTrue(snap.Zones.Any(card => card.Uid == replacement.UID && card.Zone == CardZone.CouncilZone));
                    Assert.IsTrue(snap.Zones.Any(card => card.Uid == core.UID && card.Zone == before));
                    using var client = new ClientMatchView(new NetClientCardManager(), seat, ownsCardManager: true);
                    client.ApplySnapshot(snap);
                    Assert.IsTrue(client.ClientPlayerManager.HasCoreLoyalty(1), $"座位{seat}投影保留席位1的核忠诚");
                    Assert.IsTrue(client.ClientPlayerManager.CanPayLoyalty(1, core.PlayerTemplate), $"座位{seat}可重建灰与核忠诚");
                    Assert.IsFalse(client.ClientPlayerManager.CanPayLoyalty(2, core.PlayerTemplate), $"座位{seat}可知席位2只有灰忠诚");
                }

                string otherArea = game.AreaManager.GetOrderedAreaUids().First(uid => uid != area);
                int p1Renown = game.EffectEngine.GetRenown(1);
                int p2Renown = game.EffectEngine.GetRenown(2);
                gateway.DeclineTriggerOrder = true;
                game.AreaManager.RequestAreaWin(otherArea, 2);
                Assert.IsFalse(game.StackManager.Entries.Any(entry => entry.EffectDataEffect?.EffectId == "TK011_4_WinAreaGainRenown"));
                JzWmFixture.Settle(game);
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked, "对手已放弃地区自身的可选赢取触发");
                gateway.DeclineTriggerOrder = false;
                int sortCount = gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder);
                string ownWinArea = game.AreaManager.GetOrderedAreaUids().First(uid => uid != area);
                game.AreaManager.RequestAreaWin(ownWinArea, 1);
                Assert.AreEqual(sortCount + 1, gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder));
                var trigger = game.StackManager.Entries.Single(entry => entry.EffectDataEffect?.EffectId == "TK011_4_WinAreaGainRenown");
                Assert.AreEqual("TK011_xiugesidehexinqu", trigger.StackEffect.Source.PlayerTemplate.UID);
                Assert.AreEqual(1, trigger.OwnerId);
                Assert.IsNull(game.CardManager.GetInstance(trigger.SourceCardUid), "持久区域不注册为可选牌");
                Assert.AreEqual(p1Renown, game.EffectEngine.GetRenown(1), "仍在响应窗口时不结算名誉点");
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
                Assert.AreEqual(p1Renown, game.EffectEngine.GetRenown(1));
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
                Assert.AreEqual(p1Renown + 2, game.EffectEngine.GetRenown(1));
                Assert.AreEqual(p2Renown, game.EffectEngine.GetRenown(2));
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, game.ZoneManager.GetCoreRestMarks(1));

                TestGateway.Clear(game);
                game.ResetMatch();
                Assert.AreEqual(0, game.ZoneManager.GetCoreRestMarks(1));
                Assert.IsFalse(ReferenceEquals(core, game.ZoneManager.GetCoreCharacter(1)));
            }
        }

        [Scenario("SCN-R67-NORMAL-CORE-PLAY-AFTER-COMPATIBLE-COUNCIL-REPLACEMENT")]
        public void TestR67_兼容秘社替换后权威收取休整费用并正常打出核心()
        {
            var (game, gateway, core, area, router) = PrepareCoreRecast(1, 12, 0);
            var nextCouncil = CardTemplateLookup.LoadCouncilByPath("res://Cards/Data/CouncilCards/JC/MSJC009_mishe.tres");
            Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, nextCouncil));
            Assert.AreEqual("MSJC009_mishe", CouncilMarks.GetCouncil(game.ZoneManager, 1).CouncilTemplate.UID);
            Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, core.PlayerTemplate));
            int before = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(router.PlayCard(1, core.UID, area, null, out string reason), reason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, core.CurrentZone);
            Assert.AreEqual(before - core.PlayerTemplate.Cost - 2, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(1, game.ZoneManager.GetCoreRestMarks(1));
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-TK011-CORE-PLAY-REST-MIXED-PAYMENT")]
        public void TestTK011_权威出牌可混付休整且仅本方投影_直到确认仍留核心区()
        {
            var (game, gateway, core, area, router) = PrepareCoreRecast(2, 6, 4);
            Assert.IsTrue(game.BuildSnapshotFor(1).View.CorePlayUids.Contains(core.UID));
            Assert.IsFalse(game.BuildSnapshotFor(2).View.CorePlayUids.Contains(core.UID));
            Assert.IsTrue(router.PlayCard(1, core.UID, area, null, out string reason), reason);
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.NumberInput, request?.RequestKind);
            Assert.AreEqual(1, request.PlayerId);
            Assert.AreEqual(3, request.CoreRegularMana);
            Assert.AreEqual(4, request.CoreRestTotal);
            Assert.AreEqual(1, request.NumberMin);
            Assert.AreEqual(4, request.NumberMax);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            Assert.AreEqual(6, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(4, game.EffectEngine.GetRenown(1));

            gateway.AnswerAmountAt(0, 2);
            Assert.AreEqual(CardZone.Stack, core.CurrentZone);
            Assert.AreEqual(1, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(2, game.EffectEngine.GetRenown(1));
            Assert.AreEqual(2, game.ZoneManager.GetCoreRestMarks(1));
            Assert.IsFalse(game.BuildSnapshotFor(1).View.CorePlayUids.Contains(core.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, core.CurrentZone);
            Assert.IsTrue(game.CardManager.GetAreaInstancesBySlot(area).Contains(core));
            Assert.AreEqual(2, game.ZoneManager.GetCoreRestMarks(1));
        }

        [Scenario("SCN-TK011-CORE-PLAY-REST-SINGLE-SPLIT-OR-INSUFFICIENT")]
        public void TestTK011_只可能全付费用或全付名誉时直接完成_名誉不能填常规费用缺口()
        {
            foreach (var (mana, renown) in new[] { (5, 0), (3, 2) })
            {
                var (game, gateway, core, area, router) = PrepareCoreRecast(1, mana, renown);
                Assert.IsTrue(router.PlayCard(1, core.UID, area, null, out string reason), reason);
                Assert.AreEqual(CardZone.Stack, core.CurrentZone);
                Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.NumberInput));
                Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(0, game.EffectEngine.GetRenown(1));
            }

            foreach (var (mana, renown) in new[] { (2, 5), (3, 1) })
            {
                var (game, gateway, core, area, router) = PrepareCoreRecast(1, mana, renown);
                Assert.IsFalse(game.BuildSnapshotFor(1).View.CorePlayUids.Contains(core.UID));
                Assert.IsFalse(router.PlayCard(1, core.UID, area, null, out string reason));
                Assert.IsTrue(reason.Contains("休整费用"), reason);
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(renown, game.EffectEngine.GetRenown(1));
                Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
                Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.NumberInput));
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-TK011-CORE-PLAY-REST-DECLINE-STALE-OR-INVALID")]
        public void TestTK011_取消_错误分配_报价变化均不扣出牌资源()
        {
            var (game, gateway, core, area, router) = PrepareCoreRecast(1, 5, 2);
            Assert.IsFalse(router.PlayCard(1, core.UID, "不存在的地区", null, out _));
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.NumberInput));

            Assert.IsTrue(router.PlayCard(1, core.UID, area, null, out string reason), reason);
            gateway.CancelAt(0);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);

            Assert.IsTrue(router.PlayCard(1, core.UID, area, null, out reason), reason);
            gateway.AnswerAmountAt(0, 3);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            Assert.AreEqual(2, game.EffectEngine.GetRenown(1));

            Assert.IsTrue(router.PlayCard(1, core.UID, area, null, out reason), reason);
            game.EffectEngine.SpendRenown(1, 1);
            gateway.AnswerAmountAt(0, 1);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            Assert.AreEqual(5, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(1, game.EffectEngine.GetRenown(1));
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);

            Assert.IsTrue(router.PlayCard(1, core.UID, area, null, out reason), reason);
            gateway.AnswerAmountAt(0, 1);
            Assert.AreEqual(CardZone.Stack, core.CurrentZone);
        }

        [Scenario("SCN-TK011-EFFECT-PLACES-CORE-WITHOUT-REST-PAYMENT")]
        public void TestTK011_效果直接置入地区绕过休整报价()
        {
            var (game, gateway, core, area, _) = PrepareCoreRecast(2, 1, 0);
            Assert.IsFalse(game.BuildSnapshotFor(1).View.CorePlayUids.Contains(core.UID));
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));
            Assert.AreEqual(CardZone.AreaZone, core.CurrentZone);
            Assert.AreEqual(2, game.ZoneManager.GetCoreRestMarks(1));
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.NumberInput));
            Assert.AreEqual(1, game.PlayerManager.GetAvailableMana(1));
        }

        [Scenario("SCN-BQ046-RENOWN-BOTTOM-ONCE-PER-TURN")]
        public void TestBQ046_行动真扣名誉点取牌库底而且每回合一次()
        {
            var (game, gateway, core, area, _) = PrepareCoreRecast(0, 8, 0);
            var action = core.PlayerTemplate.EffectDataList.Single(effect => effect.EffectId == "BQ046_1_TakeBottomForRenown");
            var prediction = core.PlayerTemplate.EffectDataList.Single(effect => effect.EffectId == "BQ046_2_CorePredict3");
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(core, action, null), "普通费用不能代付名誉点");
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(core, prediction, null), "【核心】不能主动发动");
            game.CardManager.AddCounter(CouncilMarks.GetCouncil(game.ZoneManager, 1), EffectEngine.RenownMarker, 2);
            var bottom = game.TurnManager.GetDeckOf(1).Last();
            int handBefore = game.TurnManager.GetHandOf(1).Count;
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(core, action, null));
            Assert.AreEqual(1, game.EffectEngine.GetRenown(1));
            Assert.AreEqual(CardZone.Deck, bottom.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, bottom.CurrentZone);
            Assert.AreEqual(handBefore + 1, game.TurnManager.GetHandOf(1).Count);
            Assert.AreEqual(8, game.PlayerManager.GetAvailableMana(1));
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(core, action, null));
            Assert.AreEqual(1, game.EffectEngine.GetRenown(1));
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.Prediction));
        }

        [Scenario("SCN-BQ048-MODE-CORE-ABILITY-CROSS-ZONE-PREDICT")]
        public void TestBQ048_核心模式读取选定实例且核心在核心区_正面场上_墓地都进行真实预测()
        {
            foreach (var zone in new[] { CardZone.CoreZone, CardZone.AreaZone, CardZone.Graveyard })
            {
                var (game, gateway, core, area, router) = PrepareCoreRecast(0, 8, 0);
                if (zone != CardZone.CoreZone) Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));
                if (zone == CardZone.Graveyard)
                {
                    Assert.IsTrue(game.CardManager.DestroyInstance(core, 2));
                    gateway.CancelAt(0);
                }
                Assert.AreEqual(zone, core.CurrentZone);
                var top = game.TurnManager.PeekDeckOf(1, 3).ToArray();
                var spell = PlayCoreCommandMode(game, gateway, router, 2);
                Assert.AreEqual(CardZone.Stack, spell.CurrentZone);
                while (!game.StackManager.IsEmpty && gateway.PendingCount == 0)
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                var prediction = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.Prediction, prediction?.RequestKind);
                Assert.AreEqual(1, prediction.PlayerId);
                Assert.IsTrue(prediction.OptionUids.SequenceEqual(top.Select(card => card.UID)));
                gateway.AnswerManyAt(0, top[1].UID);
                Assert.AreEqual(top[1], game.TurnManager.PeekDeckOf(1, 1).Single());
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BQ048-MODE-CORE-RESET-AND-MARK")]
        public void TestBQ048_重置仅本局选定核心且放真实黑刀标志()
        {
            var (game, gateway, core, area, router) = PrepareCoreRecast(0, 8, 0);
            var otherShoggoth = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ043_fanrongzheyisenhade"));
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));
            core.SetTapped(true);
            otherShoggoth.SetTapped(true);
            var spell = PlayCoreCommandMode(game, gateway, router, 0);
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.IsFalse(core.IsTapped);
            Assert.IsTrue(otherShoggoth.IsTapped);
            Assert.AreEqual(1, core.Counters["黑刀"]);
            Assert.IsFalse(otherShoggoth.Counters.ContainsKey("黑刀"));
        }

        [Scenario("SCN-BQ048-MODE-CORE-OR-TENTACLE-AREA-DAMAGE")]
        public void TestBQ048_伤害模式筛实际核心和本方触手所在地区()
        {
            foreach (bool anchorIsCore in new[] { false, true })
            {
                var (game, gateway, core, first, router) = PrepareCoreRecast(0, 8, 0);
                var tentacle = JzWmFixture.Load("TK", "TK010_chushou");
                var firstTarget = JzWmFixture.Field(game, JzWmFixture.Probe("core_area_target"), 2, 0);
                var secondTarget = JzWmFixture.Field(game, JzWmFixture.Probe("tentacle_area_target"), 2, 1);
                if (anchorIsCore)
                {
                    Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
                    JzWmFixture.Field(game, tentacle, 2, 1);
                }
                else JzWmFixture.Field(game, tentacle, 1, 1);

                var spell = PlayCoreCommandMode(game, gateway, router, 1);
                var pick = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, pick?.RequestKind);
                var wanted = anchorIsCore ? firstTarget : secondTarget;
                var blocked = anchorIsCore ? secondTarget : firstTarget;
                Assert.IsTrue(pick.OptionUids.Contains(wanted.UID));
                Assert.IsFalse(pick.OptionUids.Contains(blocked.UID));
                gateway.AnswerAt(0, wanted.UID);
                Assert.AreEqual(CardZone.Stack, spell.CurrentZone);
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, wanted.Damage);
                Assert.AreEqual(0, blocked.Damage);
            }
        }

        [Scenario("SCN-BH059-SHOGGOTH-COUNCIL-ONLY")]
        public void TestBH059_房间只允许真正修格斯秘社携带任务牌()
        {
            var deck = ShoggothDeck();
            deck.Cards[0].Copies--;
            deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = HideoutPath, Copies = 1 });
            var validator = new GameDeckValidator();
            Assert.IsTrue(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out _, out string reason), reason);

            deck.CoreCharacterPath = "";
            deck.Councils[0].TemplatePath = "res://Cards/Data/CouncilCards/JC/MSJC005_guojiajigou.tres";
            Assert.IsFalse(validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out _, out reason));
            Assert.IsTrue(reason.Contains("佩德罗的藏身处") && reason.Contains("修格斯"), reason);
        }

        [Scenario("SCN-BH059-TASK-ENTERS-AND-PLACES-CORE-WITHOUT-SURCHARGE")]
        public void TestBH059_正常打出任务地区再将核心直接置入_不再扣休整()
        {
            var (game, gateway, core, _, router) = PrepareCoreRecast(2, 4, 0);
            var hideout = GivePlayerCard(game, "BH", "BH059_peideluodecangshenchu");
            Assert.IsTrue(hideout.HasActiveKeyword("非资产"));
            Assert.IsTrue(game.PlayerManager.HasEstablishAssetCharge(1));
            Assert.IsFalse(router.EstablishAsset(1, hideout.UID, out _));
            Assert.AreEqual(CardZone.Hand, hideout.CurrentZone);
            Assert.IsTrue(game.PlayerManager.HasEstablishAssetCharge(1));
            Assert.IsTrue(router.PlayCard(1, hideout.UID, null, null, out string reason), reason);
            Assert.AreEqual(CardZone.Stack, hideout.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.IsTrue(game.AreaManager.GetOrderedAreaUids().Contains(hideout.UID));
            Assert.AreEqual(CardZone.AreaZone, core.CurrentZone);
            Assert.AreEqual(hideout.UID, core.ZoneDetailId);
            Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(2, game.ZoneManager.GetCoreRestMarks(1));
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.NumberInput));
        }

        [Scenario("SCN-BH059-TASK-WIN-RENOWN-DRAW-OPTIONAL-CORE")]
        public void TestBH059_实际赢取任务后得名誉并抓牌_核心回手只在选择时发生()
        {
            foreach (bool takeCore in new[] { false, true })
            {
                var (game, gateway, core, _, router) = PrepareCoreRecast(0, 4, 0);
                var hideout = GivePlayerCard(game, "BH", "BH059_peideluodecangshenchu");
                gateway.DeclineTriggerOrder = true;
                Assert.IsTrue(router.PlayCard(1, hideout.UID, null, null, out string reason), reason);
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
                gateway.DeclineTriggerOrder = false;
                int handBefore = game.TurnManager.GetHandOf(1).Count;

                game.AreaManager.AddPowerMark(hideout.UID, 1, 2);
                game.AreaManager.TryStartAreaWin(game.StackManager);
                Assert.IsTrue(game.StackManager.IsEmpty, "印刷门槛为3，两枚势力不能赢取");
                game.AreaManager.AddPowerMark(hideout.UID, 1, 1);
                game.AreaManager.TryStartAreaWin(game.StackManager);
                Assert.IsFalse(game.StackManager.IsEmpty);
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.ScoreZone, hideout.CurrentZone);
                Assert.AreEqual(4, game.EffectEngine.GetRenown(1), "TK011 赢区触发与藏身处赢取触发各给2");
                Assert.AreEqual(handBefore + 1, game.TurnManager.GetHandOf(1).Count);
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, request?.RequestKind);
                Assert.AreEqual("BH059_3_WinRenownDrawAndOptionalCoreToHand", request.SourceEffectId);

                if (takeCore)
                {
                    gateway.AnswerAt(0, EffectEngine.DirectAskYesUid);
                    Assert.AreEqual(CardZone.Hand, core.CurrentZone);
                    Assert.AreEqual(0, gateway.PendingCount, "从核心区直接回手不产生返核询问");
                    Assert.AreEqual(0, game.ZoneManager.GetCoreRestMarks(1));
                }
                else gateway.CancelAt(0);
                Assert.AreEqual(takeCore ? CardZone.Hand : CardZone.CoreZone, core.CurrentZone);
                Assert.AreEqual(handBefore + (takeCore ? 2 : 1), game.TurnManager.GetHandOf(1).Count);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-MSBQ02-RUNAWAY-RED-PLAY-PAID-REVEAL-AND-RECOVERY")]
        public void TestMSBQ02_红牌打出和付费现身强制加失控_到三限制并可恢复()
        {
            var (game, gateway, core, area, router) = PrepareCoreRecast(0, 16, 0);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var spell = PlayCoreCommandMode(game, gateway, router, 0);
            Assert.IsTrue(game.StackManager.Entries.Any(entry => entry.EffectDataEffect?.EffectId == "MSBQ02_2_RunawayOnRedPlayOrPaidReveal"
                && entry.EffectDataEffect.Forced));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, CouncilMarks.CountOn(council, CouncilMarks.Runaway));
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);

            var paid = GivePlayerCard(game, "BQ", "BQ043_fanrongzheyisenhade");
            foreach (var rule in paid.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < rule.Amount; i++) JzWmFixture.Asset(game, 1, rule.Color);
            paid.SetCovert(true);
            game.ZoneManager.MoveToArea(paid, area, 1);
            Assert.IsTrue(game.TurnManager.RevealCovert(1, paid.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, CouncilMarks.CountOn(council, CouncilMarks.Runaway));

            var free = GivePlayerCard(game, "BQ", "BQ044_yimiezheebeiniya");
            free.SetCovert(true);
            game.ZoneManager.MoveToArea(free, area, 1);
            Assert.IsTrue(game.CardManager.RevealCard(free));
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, CouncilMarks.CountOn(council, CouncilMarks.Runaway));

            var plain = GivePlayerCard(game, "JC", "JC125_wuzhiluren");
            Assert.IsTrue(game.TurnManager.CheckPlayCardGate(1, plain.UID, out _, out _));
            Assert.IsFalse(core.HasKeyword(ConfusionEntryRule.Keyword));
            PlayCoreCommandMode(game, gateway, router, 0);
            JzWmFixture.Settle(game);
            Assert.AreEqual(3, CouncilMarks.CountOn(council, CouncilMarks.Runaway));
            Assert.IsTrue(core.HasKeyword(ConfusionEntryRule.Keyword));
            Assert.IsTrue(game.BuildSnapshotFor(2).Zones.Single(card => card.Uid == core.UID)
                .GrantedKeywords.Contains(ConfusionEntryRule.Keyword));
            Assert.IsFalse(router.PlayCard(1, plain.UID, area, null, out string reason));
            Assert.IsTrue(reason.Contains("失控"), reason);
            Assert.IsTrue(game.TurnManager.CheckPlayCardGate(1, core.UID, out reason, out _), reason);

            var blockedReveal = GivePlayerCard(game, "JC", "JC125_wuzhiluren");
            blockedReveal.SetCovert(true);
            game.ZoneManager.MoveToArea(blockedReveal, area, 1);
            Assert.IsFalse(game.TurnManager.RevealCovert(1, blockedReveal.UID));
            Assert.IsTrue(game.CardManager.RevealCard(blockedReveal));
            PlayCoreCommandMode(game, gateway, router, 0);
            JzWmFixture.Settle(game);
            Assert.AreEqual(3, CouncilMarks.CountOn(council, CouncilMarks.Runaway));
            game.CardManager.RemoveCounter(council, CouncilMarks.Runaway, 1);
            Assert.IsFalse(core.HasKeyword(ConfusionEntryRule.Keyword));
            Assert.IsTrue(game.TurnManager.CheckPlayCardGate(1, plain.UID, out reason, out _), reason);
        }

        [Scenario("SCN-MSBQ02-RENOWN-NEXT-COMMAND-DISCOUNT-ONLY")]
        public void TestMSBQ02_快速行动真付名誉点只为下一张命令减费()
        {
            var (game, gateway, _, area, router) = PrepareCoreRecast(0, 12, 0);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var action = council.CouncilTemplate.ActivationOptions.Single().EffectDataList.Single();
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(council, action, null));
            game.CardManager.AddCounter(council, EffectEngine.RenownMarker, 1);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(council, action, null));
            Assert.AreEqual(0, game.EffectEngine.GetRenown(1));
            Assert.IsFalse(council.IsTapped);
            JzWmFixture.Settle(game);

            var plain = GivePlayerCard(game, "JC", "JC125_wuzhiluren");
            Assert.IsTrue(router.PlayCard(1, plain.UID, area, null, out string reason), reason);
            JzWmFixture.Settle(game);
            var command = PlayCoreCommandMode(game, gateway, router, 0);
            int availableAfterDiscount = game.PlayerManager.GetAvailableMana(1);
            Assert.AreEqual(13, availableAfterDiscount, "初始12，加红忠诚资产1，印刷1费被一次性减到0");
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, command, command.PlayerTemplate.CardName));
            JzWmFixture.Settle(game);
            PlayCoreCommandMode(game, gateway, router, 0);
            Assert.AreEqual(availableAfterDiscount, game.PlayerManager.GetAvailableMana(1), "新增红忠诚资产1，第二张支付印刷费用1");
        }

        [Scenario("SCN-BQ043-ENTER-SEARCH-REAL-TASK-AND-WIN-REWARD")]
        public void TestBQ043_进场检索任务洗牌后展示放顶_真实赢取触发抓牌与名誉()
        {
            var (game, gateway, core, area, router) = PrepareCoreRecast(0, 12, 0, ProsperityCorePath);
            var firstTask = GivePlayerCard(game, "BH", "BH059_peideluodecangshenchu");
            var chosenTask = GivePlayerCard(game, "BH", "BH058_huangjiaojiayouzhan");
            game.ZoneManager.MoveToDeckBottom(firstTask, 1);
            game.ZoneManager.MoveToDeckBottom(chosenTask, 1);
            int deckBefore = game.TurnManager.GetDeckOf(1).Count;
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));
            JzWmFixture.Settle(game);
            var pick = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, pick?.RequestKind);
            Assert.AreEqual(1, pick.PlayerId);
            Assert.IsTrue(pick.OptionUids.SequenceEqual(new[] { firstTask.UID, chosenTask.UID }));
            gateway.AnswerAt(0, chosenTask.UID);
            Assert.AreEqual(chosenTask, game.TurnManager.PeekDeckOf(1, 1).Single());
            Assert.AreEqual(deckBefore, game.TurnManager.GetDeckOf(1).Count);
            Assert.IsTrue(game.BuildSnapshotFor(2).RevealLog.Any(reveal => reveal.Card?.Uid == chosenTask.UID));

            Assert.AreEqual(1, game.TurnManager.DrawCardsForPlayer(1, 1));
            Assert.IsTrue(router.PlayCard(1, chosenTask.UID, null, null, out string reason), reason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, chosenTask.CurrentZone);
            int handBeforeWin = game.TurnManager.GetHandOf(1).Count;
            game.AreaManager.AddPowerMark(chosenTask.UID, 1, chosenTask.PlayerTemplate.TaskRequiredPower);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            JzWmFixture.Settle(game);

            Assert.AreEqual(CardZone.ScoreZone, chosenTask.CurrentZone);
            Assert.AreEqual(handBeforeWin + 1, game.TurnManager.GetHandOf(1).Count);
            Assert.AreEqual(3, game.EffectEngine.GetRenown(1), "伊森哈德的1名誉点与核心区的2名誉点各结算一次");
            Assert.AreEqual(0, game.EffectEngine.GetRenown(2));
        }

        [Scenario("SCN-BQ043-CORE-GENERATES-REAL-TENTACLE")]
        [Scenario("SCN-TK010-CORE-DEFENSE-AND-LOCAL-WHITE-STRIKES")]
        public void TestBQ043_TK010_真实核心调用生成触手_防御绑定选定核心且白刀看实时地区()
        {
            var (game, gateway, core, _, router) = PrepareCoreRecast(0, 8, 0, ProsperityCorePath);
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            int printedDefense = core.CurrentDefense;
            var command = PlayCoreCommandMode(game, gateway, router, 2);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, command.CurrentZone);
            var token = game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1)
                .Single(card => card.PlayerTemplate?.UID == "TK010_chushou");
            Assert.IsTrue(areas.Contains(token.ZoneDetailId));
            Assert.AreEqual(0, token.CurrentFirstStrikeStrength);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);

            string otherArea = areas.Single(uid => uid != token.ZoneDetailId);
            var otherShoggoth = GivePlayerCard(game, "BQ", "BQ045_zhuizongzhehekate");
            int otherDefense = otherShoggoth.CurrentDefense;
            Assert.IsTrue(game.CardManager.MoveCardToArea(otherShoggoth, token.ZoneDetailId));
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, token.ZoneDetailId));
            JzWmFixture.Settle(game);
            Assert.AreEqual(otherDefense, otherShoggoth.CurrentDefense, "副名相同的另一张角色不能拿核心光环");
            Assert.AreEqual(printedDefense + 1, core.CurrentDefense);
            Assert.AreEqual(2, token.CurrentFirstStrikeStrength);
            Assert.AreEqual(2, token.CurrentIconCount("先手战斗"));

            Assert.IsTrue(game.CardManager.MoveCardToArea(core, otherArea));
            Assert.AreEqual(printedDefense + 1, core.CurrentDefense, "防御光环跨地区");
            Assert.AreEqual(0, token.CurrentFirstStrikeStrength, "两枚白刀只能在同地区获得");
            Assert.IsTrue(game.CardManager.DestroyInstance(token, 2));
            Assert.AreEqual(printedDefense, core.CurrentDefense);
        }

        [Scenario("SCN-BQ044-REAL-SACRIFICE-FEE-AND-OPPONENT-OPTIONS")]
        public void TestBQ044_仅真实牺牲触发_按失控报价并由敌方选择角色或附属()
        {
            var (game, gateway, core, area, _) = PrepareCoreRecast(0, 12, 0, SacrificeCorePath);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));
            var enemy = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
            var enemyGear = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", "BQ022_hejinzhihu"), 2);
            game.ZoneManager.AttachAndRegister(enemyGear, enemy);
            var ordinaryDeath = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"));
            Assert.IsTrue(game.CardManager.DestroyInstance(ordinaryDeath, 2));
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.IsTrue(game.StackManager.IsEmpty);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            game.CardManager.AddCounter(council, CouncilMarks.Runaway, 2);
            foreach (var (runaway, accept) in new[] { (2, true), (3, false) })
            {
                if (runaway == 3) game.CardManager.AddCounter(council, CouncilMarks.Runaway, 1);
                var victim = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"));
                int mana = game.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(game.CardManager.ResolveDeath(victim, CardManager.DeathCause.Sacrifice));
                var pay = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, pay?.RequestKind);
                Assert.AreEqual(1, pay.PlayerId);
                Assert.AreEqual(runaway == 2 ? "支付 1" : "是", pay.OptionLabels[0]);
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
                gateway.AnswerAt(0, pay.OptionUids[accept ? 0 : 1]);
                Assert.AreEqual(mana - (accept ? 1 : 0), game.PlayerManager.GetAvailableMana(1));
                if (!accept)
                {
                    Assert.IsTrue(game.StackManager.IsEmpty);
                    Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone);
                    continue;
                }
                JzWmFixture.Settle(game);
                var choose = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, choose?.RequestKind);
                Assert.AreEqual(2, choose.PlayerId);
                Assert.IsTrue(choose.OptionUids.OrderBy(uid => uid).SequenceEqual(new[] { enemy.UID, enemyGear.UID }.OrderBy(uid => uid)));
                gateway.AnswerAt(0, enemyGear.UID);
                Assert.AreEqual(CardZone.Graveyard, enemyGear.CurrentZone);
                Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone);
            }
        }

        [Scenario("SCN-BQ044-CORE-REAL-SACRIFICE-DRAW-AND-CURB")]
        public void TestBQ044_命令调用核心_本方牺牲后抓牌且遏制()
        {
            var (game, gateway, core, area, router) = PrepareCoreRecast(0, 12, 0, SacrificeCorePath);
            var victim = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"));
            var enemy = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
            game.AreaManager.AddPowerMark(area, 2, 1);
            var command = PlayCoreCommandMode(game, gateway, router, 2);
            int hand = game.TurnManager.GetHandOf(1).Count;
            JzWmFixture.Settle(game);
            var choose = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, choose?.RequestKind);
            Assert.AreEqual(1, choose.PlayerId);
            Assert.IsTrue(choose.OptionUids.SequenceEqual(new[] { victim.UID }));
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 2));
            gateway.AnswerAt(0, victim.UID);
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, command.CurrentZone);
            Assert.AreEqual(hand + 1, game.TurnManager.GetHandOf(1).Count);
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 2));
        }

        [Scenario("SCN-BQ045-CORE-TARGETS-COVERT-AND-CURBS")]
        [Scenario("SCN-BQ045-COMMAND-DECLARES-CORE-TARGET-BEFORE-STACK")]
        [Scenario("SCN-BQ045-ACTIVATION-TAPS-ONLY-UNTAPPED-FRIENDLY-TENTACLE")]
        public void TestBQ045_核心标记暗藏者并遏制_实际行动支付费用横置触手后消灭并得名誉()
        {
            var (game, gateway, core, area, router) = PrepareCoreRecast(0, 14, 0, TrackingCorePath);
            var covert = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2, 1);
            covert.SetCovert(true);
            var unmarked = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
            game.AreaManager.AddPowerMark(area, 2, 1);
            var command = PlayCoreCommandMode(game, gateway, router, 2);
            var pick = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, pick?.RequestKind);
            Assert.AreEqual("BQ045_3_CoreLockAndCurb", pick.SourceEffectId);
            Assert.AreEqual(1, pick.PlayerId);
            Assert.IsTrue(pick.OptionUids.Contains(covert.UID) && pick.OptionUids.Contains(unmarked.UID));
            Assert.IsFalse(covert.Counters.ContainsKey("锁定标志"));
            Assert.AreEqual(CardZone.Hand, command.CurrentZone);
            Assert.IsTrue(game.StackManager.IsEmpty);
            gateway.AnswerAt(0, covert.UID);
            var entry = game.StackManager.Entries.Single(item => item.SourceCard == command);
            Assert.IsTrue(entry.Targets.Any(target => target.CardUid == covert.UID));
            Assert.AreEqual(covert.VersionId, entry.CoreTargetDeclaration.Targets.Single().Version);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, gateway.CountOf(ChoiceRequest.Kind.SelectTarget));
            Assert.AreEqual(1, covert.Counters["锁定标志"]);
            Assert.IsFalse(unmarked.Counters.ContainsKey("锁定标志"));
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 2));

            Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));
            var token = JzWmFixture.Load("TK", "TK010_chushou");
            var friendly = JzWmFixture.Field(game, token, 1, 1);
            var tapped = JzWmFixture.Field(game, token);
            tapped.SetTapped(true);
            var enemy = JzWmFixture.Field(game, token, 2);
            game.TurnManager.PriorityPlayerId = 1;
            int mana = game.PlayerManager.GetAvailableMana(1);
            const string ability = "BQ045_2_TapTentacleDestroyLockedAndRenown";
            router.ActivateAbility(core.UID, ability, unmarked.UID, 1);
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            router.ActivateAbility(core.UID, ability, covert.UID, 1);
            var cost = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.FieldMultiPick, cost?.RequestKind);
            Assert.IsTrue(cost.OptionUids.SequenceEqual(new[] { friendly.UID }));
            Assert.IsFalse(friendly.IsTapped);
            gateway.AnswerManyAt(0, friendly.UID);
            Assert.IsTrue(friendly.IsTapped);
            Assert.IsFalse(enemy.IsTapped);
            Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, unmarked.CurrentZone);
            Assert.AreEqual(1, game.EffectEngine.GetRenown(1));
        }

        [Scenario("SCN-BQ045-CORE-DECLARED-TARGET-LOST-KEEPS-INDEPENDENT-CURB")]
        public void TestBQ045_已入栈目标潜伏后丢失_不重选目标但独立遏制仍结算()
        {
            var (game, gateway, _, area, router) = PrepareCoreRecast(0, 14, 0, TrackingCorePath);
            var starter = JzWmFixture.Load("JC", "JC125_wuzhiluren");
            var target = JzWmFixture.Field(game, starter, 2);
            var other = JzWmFixture.Field(game, starter, 2, 1);
            game.AreaManager.AddPowerMark(area, 2, 1);
            var command = PlayCoreCommandMode(game, gateway, router, 2);
            gateway.AnswerAt(0, target.UID);
            var entry = game.StackManager.Entries.Single(e => e.SourceCard == command);
            int oldVersion = entry.CoreTargetDeclaration.Targets.Single().Version;
            target.SetCovert(true);
            Assert.IsTrue(target.VersionId != oldVersion);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, gateway.CountOf(ChoiceRequest.Kind.SelectTarget));
            Assert.IsFalse(target.Counters.ContainsKey("锁定标志"));
            Assert.IsFalse(other.Counters.ContainsKey("锁定标志"));
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 2));
            Assert.AreEqual(CardZone.Graveyard, command.CurrentZone);
        }

        [Scenario("SCN-BQ045-ACTIVATED-CORE-TARGET-CHOICE-PRECEDES-RENOWN-AND-STACK")]
        public void TestBQ045_BH029在支付名誉和入栈前选核心目标()
        {
            var (game, gateway, _, _, router) = PrepareCoreRecast(0, 10, 1, TrackingCorePath);
            var ally = JzWmFixture.Field(game, JzWmFixture.Load("BH", "BH029_yitizhiyuanzu"));
            var target = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2, 1);
            const string action = "BH029_4_PayRenownInvokeCore";
            router.ActivateAbility(ally.UID, action, null, 1);
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.AreEqual(1, game.EffectEngine.GetRenown(1));
            Assert.IsTrue(game.StackManager.IsEmpty);
            game.CardManager.AddCounter(CouncilMarks.GetCouncil(game.ZoneManager, 1), EffectEngine.RenownMarker, 2);
            router.ActivateAbility(ally.UID, action, null, 1);
            Assert.AreEqual("BQ045_3_CoreLockAndCurb", gateway.PendingRequestAt(0)?.SourceEffectId);
            Assert.AreEqual(3, game.EffectEngine.GetRenown(1));
            Assert.IsTrue(game.StackManager.IsEmpty);
            gateway.AnswerAt(0, target.UID);
            var entry = game.StackManager.Entries.Single(e => e.EffectDataEffect?.EffectId == action);
            Assert.IsTrue(entry.Targets.Any(item => item.CardUid == target.UID));
            Assert.AreEqual(1, game.EffectEngine.GetRenown(1));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, gateway.CountOf(ChoiceRequest.Kind.SelectTarget));
            Assert.AreEqual(1, target.Counters["锁定标志"]);
        }

        [Scenario("SCN-BQ045-CORE-DECLARES-TARGET-EARLY-ENOUGH-FOR-SHIELD")]
        public void TestBQ045_声明时的核心目标可以用护盾响应()
        {
            var (game, gateway, _, area, router) = PrepareCoreRecast(0, 14, 0, TrackingCorePath);
            var target = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
            const string shield = Script.Data.Effects.GameMarkers.Shield;
            game.CardManager.AddCounter(target, shield);
            game.AreaManager.AddPowerMark(area, 2, 1);
            var command = PlayCoreCommandMode(game, gateway, router, 2);
            gateway.AnswerAt(0, target.UID);
            var entry = game.StackManager.Entries.Single(item => item.SourceCard == command);
            Assert.IsTrue(game.StackManager.Entries.Any(item => item.StackEffect?.Source == target
                && item.StackEffect.CausePlay == entry && item.EffectDataEffect?.EffectId == "Keyword_Shield_Targeted"));
            JzWmFixture.Settle(game);
            Assert.IsFalse(target.Counters.TryGetValue(shield, out int remaining) && remaining > 0);
            Assert.IsFalse(target.Counters.ContainsKey("锁定标志"));
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 2));
        }

        [Scenario("SCN-BQ045-ENTRY-TRIGGERS-DECLARE-CORE-TARGET-BEFORE-STACK")]
        public void TestBQ045_两张任务的进场触发在入栈前选核心目标()
        {
            foreach (string cardKey in new[] { "BQ115_shuimeizhenqu", "BQ116_liulangzhejujudi" })
            {
                var (game, gateway, _, _, router) = PrepareCoreRecast(0, 20, 0, TrackingCorePath);
                var target = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
                var task = GivePlayerCard(game, "BQ", cardKey);
                Assert.IsTrue(router.PlayCard(1, task.UID, null, null, out string reason), reason);
                JzWmFixture.Settle(game);
                Assert.AreEqual("BQ045_3_CoreLockAndCurb", gateway.PendingRequestAt(0)?.SourceEffectId);
                Assert.IsTrue(game.StackManager.IsEmpty);
                gateway.AnswerAt(0, target.UID);
                var entry = game.StackManager.Entries.Single(e => e.StackEffect?.Source == task);
                Assert.IsTrue(entry.Targets.Any(item => item.CardUid == target.UID));
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, gateway.CountOf(ChoiceRequest.Kind.SelectTarget));
                Assert.AreEqual(1, target.Counters["锁定标志"]);
            }
        }

        [Scenario("SCN-BQ045-SCORED-BQ113-DECLARES-ONLY-AFTER-OPT-IN")]
        public void TestBQ045_蝉屋计分区允许放弃_确认后直接选目标并执行核心()
        {
            var (game, gateway, _, _, router) = PrepareCoreRecast(0, 24, 0, TrackingCorePath);
            var dwelling = GivePlayerCard(game, "BQ", "BQ113_chanwu");
            game.ZoneManager.MoveToScore(dwelling, 1);
            var victim = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
            foreach (bool invoke in new[] { false, true })
            {
                var own = GivePlayerCard(game, "JC", "JC125_wuzhiluren");
                var enemy = game.CardManager.CreateCardInstance(own.PlayerTemplate, 2);
                game.ZoneManager.MoveToHand(enemy, 2);
                game.TurnManager.PriorityPlayerId = 1;
                PlayCoreCommandMode(game, gateway, router, 1, "BQ060_liebian");
                JzWmFixture.Settle(game);
                gateway.AnswerAt(0, own.UID);
                gateway.AnswerAt(0, enemy.UID);
                gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
                Assert.AreEqual("BQ113_4b_ScoredSecretDuelWinInvokesCore", gateway.PendingRequestAt(0)?.SourceEffectId);
                gateway.AnswerAt(0, invoke ? EffectEngine.DirectAskYesUid : EffectEngine.DirectAskNoUid);
                if (!invoke)
                {
                    Assert.AreEqual(0, gateway.PendingCount);
                    Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.SelectTarget));
                    continue;
                }
                Assert.AreEqual("BQ045_3_CoreLockAndCurb", gateway.PendingRequestAt(0)?.SourceEffectId);
                Assert.IsFalse(game.StackManager.Entries.Any(entry => entry.StackEffect?.Source == dwelling));
                gateway.AnswerAt(0, victim.UID);
                Assert.AreEqual(1, victim.Counters["锁定标志"]);
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        [Scenario("SCN-BQ045-CONDITIONAL-SHIELD-PROTECTS-ACTUAL-TARGET")]
        public void TestBQ045_隐秘标志决定进场护盾_抵消真正敌方指定效果()
        {
            foreach (bool secretAtEntry in new[] { false, true })
            {
                var (game, gateway, core, area, _) = PrepareCoreRecast(0, 8, 0, TrackingCorePath);
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var enemyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                game.CardManager.AddCounter(secretAtEntry ? council : enemyCouncil, CouncilMarks.Secret, 1);
                Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));
                JzWmFixture.Settle(game);
                const string shield = Script.Data.Effects.GameMarkers.Shield;
                Assert.AreEqual(secretAtEntry ? 1 : 0, core.Counters.TryGetValue(shield, out int count) ? count : 0);

                var enemy = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC003_weimuhuwei"), 2);
                game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionSecond;
                game.TurnManager.PriorityPlayerId = 2;
                game.PlayerManager.GrantTemporaryMana(2, 3);
                int orderCount = gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder);
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(enemy, enemy.PlayerTemplate.EffectDataList[0], core));
                JzWmFixture.Settle(game);
                Assert.IsTrue(enemy.IsTapped);
                Assert.AreEqual(!secretAtEntry, core.IsTapped);
                Assert.AreEqual(0, core.Counters.TryGetValue(shield, out count) ? count : 0);
                Assert.AreEqual(orderCount + (secretAtEntry ? 1 : 0), gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder));
            }
        }

        [Scenario("SCN-BH022-PRINTED-CORE-LOYALTY-COUNCIL-ONLY")]
        [Scenario("SCN-BH022-REAL-SECRET-SCALE-AND-BARRIER-COST")]
        [Scenario("SCN-BH022-CORE-SECRET-REQUIRES-ACTUAL-SACRIFICE")]
        public void TestBH022_核心构筑与权威忠诚_只按本方秘社隐秘变动_先真牺牲再加隐秘()
        {
            var deck = ShoggothDeck();
            deck.CoreCharacterPath = CorrectionCorePath;
            Assert.IsTrue(new GameDeckValidator().Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out _, out string deckReason), deckReason);
            var (game, gateway, core, area, router) = PrepareCoreRecast(0, 18, 0, CorrectionCorePath);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var enemyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            Assert.AreEqual("修格斯", core.PlayerTemplate.SubCardName);
            Assert.IsTrue(core.PlayerTemplate.RequiresCoreLoyalty);
            Assert.IsTrue(game.TurnManager.CheckPlayCardGate(1, core.UID, out string reason, out _), reason);
            var stolen = game.CardManager.CreateCardInstance(core.PlayerTemplate, 2);
            game.ZoneManager.MoveToHand(stolen, 2);
            JzWmFixture.Asset(game, 2, core.PlayerTemplate.ColorLoyaltyRequirements[0].Color);
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(game.TurnManager.CheckPlayCardGate(2, stolen.UID, out reason, out var stage));
            Assert.IsTrue(reason.Contains("【核】"), reason ?? stage.ToString());
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;

            PlayCoreCommandMode(game, gateway, router, 2);
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.IsFalse(council.Counters.ContainsKey(CouncilMarks.Secret), "没有真牺牲时不能结算然后");
            var victim = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"));
            game.TurnManager.PriorityPlayerId = 1;
            game.PlayerActionService.ResetActionCharges(1);
            PlayCoreCommandMode(game, gateway, router, 2);
            JzWmFixture.Settle(game);
            var pick = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, pick?.RequestKind);
            Assert.IsTrue(pick.OptionUids.SequenceEqual(new[] { victim.UID }));
            Assert.IsFalse(council.Counters.ContainsKey(CouncilMarks.Secret));
            gateway.AnswerAt(0, victim.UID);
            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone);
            Assert.AreEqual(1, council.Counters[CouncilMarks.Secret]);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));

            game.CardManager.AddCounter(council, CouncilMarks.Secret, 1);
            game.CardManager.AddCounter(enemyCouncil, CouncilMarks.Secret, 3);
            Assert.AreEqual(core.PlayerTemplate.Investigation + 2, core.CurrentInvestigation);
            Assert.AreEqual(core.PlayerTemplate.Defense + 2, core.CurrentDefense);
            game.TurnManager.PriorityPlayerId = 1;
            const string ability = "BH022_2_BarrierForOneCouncilSecret";
            router.ActivateAbility(core.UID, ability, null, 1);
            var spend = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectActivationCost, spend?.RequestKind);
            Assert.IsTrue(spend.OptionUids.SequenceEqual(new[] { council.UID }));
            Assert.AreEqual(2, council.Counters[CouncilMarks.Secret]);
            gateway.AnswerAt(0, council.UID);
            Assert.AreEqual(1, council.Counters[CouncilMarks.Secret]);
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(core, 2));
            JzWmFixture.Settle(game);
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(core, 2));
            Assert.AreEqual(3, enemyCouncil.Counters[CouncilMarks.Secret]);
            Assert.AreEqual(core.PlayerTemplate.Investigation + 1, core.CurrentInvestigation);
            Assert.AreEqual(core.PlayerTemplate.Defense + 1, core.CurrentDefense);
            game.EffectEngine.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(core, 2));
        }

        [Scenario("SCN-BQ107-REAL-REPLACE-CORE-RETAIN-REST-AND-USE-NEW-ABILITY")]
        [Scenario("SCN-BQ107-OPTIONAL-RENOWN-DRAWS-ON-REAL-CORE-INVOCATION")]
        public void TestBQ107_实打换核旧牌消失而休整保留_后续命令用新卡文并可付名誉抓牌()
        {
            var (game, gateway, oldCore, area, router) = PrepareCoreRecast(2, 20, 2);
            var pedro = GivePlayerCard(game, "BQ", "BQ107_guyuzhuanjiapeideluo");
            int deaths = 0;
            game.CardManager.OnCardDied += card => { if (card == oldCore) deaths++; };
            Assert.IsTrue(router.PlayCard(1, pedro.UID, area, null, out string reason), reason);
            JzWmFixture.Settle(game);
            var replace = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, replace?.RequestKind);
            Assert.AreEqual(1, replace.PlayerId);
            Assert.IsTrue(replace.OptionUids.Contains("BH022_xiuzhengzhetijia"));
            Assert.IsFalse(replace.OptionUids.Contains(oldCore.BaseTemplate.UID));
            Assert.AreEqual(4, replace.OptionUids.Count);
            Assert.AreEqual(oldCore, game.ZoneManager.GetCoreCharacter(1));
            gateway.AnswerAt(0, "BQ043_fanrongzheyisenhade");
            var newCore = game.ZoneManager.GetCoreCharacter(1);
            Assert.AreEqual("BQ043_fanrongzheyisenhade", newCore.PlayerTemplate.UID);
            Assert.AreEqual(newCore, game.ZoneManager.GetZoneCards(CardZone.CoreZone, 1).Single());
            Assert.AreEqual(CardZone.Exiled, oldCore.CurrentZone);
            Assert.IsNull(game.CardManager.GetInstance(oldCore.UID));
            Assert.AreEqual(0, deaths);
            Assert.AreEqual(2, game.ZoneManager.GetCoreRestMarks(1));
            for (int viewer = 1; viewer <= 2; viewer++)
            {
                var snap = game.BuildSnapshotFor(viewer);
                Assert.AreEqual(newCore.UID, snap.Zones.Single(card => card.Zone == CardZone.CoreZone).Uid);
                Assert.IsFalse(snap.Zones.Any(card => card.Uid == oldCore.UID));
            }

            game.TurnManager.PriorityPlayerId = 1;
            PlayCoreCommandMode(game, gateway, router, 2);
            int hand = game.TurnManager.GetHandOf(1).Count;
            int mana = game.PlayerManager.GetAvailableMana(1);
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.Prediction), "旧核心的预测没有被调用");
            Assert.IsTrue(game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).Any(card => card.PlayerTemplate.UID == "TK010_chushou"));
            var pay = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, pay?.RequestKind);
            Assert.AreEqual("支付 1 名誉点", pay.OptionLabels[0]);
            Assert.AreEqual(2, game.EffectEngine.GetRenown(1));
            Assert.AreEqual(hand, game.TurnManager.GetHandOf(1).Count);
            gateway.AnswerAt(0, pay.OptionUids[0]);
            Assert.AreEqual(1, game.EffectEngine.GetRenown(1));
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            JzWmFixture.Settle(game);
            Assert.AreEqual(hand + 1, game.TurnManager.GetHandOf(1).Count);
        }

        [Scenario("SCN-BQ107-NO-REPLACEMENT-WHEN-OFF-SEAT-OR-CANCELLED")]
        public void TestBQ107_核心在争夺区无换核候选窗_取消或非法回答保留旧核心()
        {
            foreach (var (seated, cancel) in new[] { (true, true), (true, false), (false, false) })
            {
                var (game, gateway, core, area, router) = PrepareCoreRecast(0, 16, 0);
                if (!seated) Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));
                var pedro = GivePlayerCard(game, "BQ", "BQ107_guyuzhuanjiapeideluo");
                Assert.IsTrue(router.PlayCard(1, pedro.UID, area, null, out string reason), reason);
                JzWmFixture.Settle(game);
                if (seated)
                {
                    Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gateway.PendingRequestAt(0)?.RequestKind);
                    if (cancel) gateway.CancelAt(0);
                    else gateway.AnswerAt(0, core.BaseTemplate.UID);
                }
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.AreEqual(core, game.ZoneManager.GetCoreCharacter(1));
                Assert.AreEqual(seated ? CardZone.CoreZone : CardZone.AreaZone, core.CurrentZone);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BQ063-AREA-MODES-ONLY-FRIENDLY-CORE-AND-TENTACLE-AREAS")]
        public void TestBQ063_两种场上模式覆盖本方核心与触手两个地区_敌方触手地区保持原状()
        {
            foreach (int mode in new[] { 0, 1 })
            {
                var (game, gateway, core, first, router) = PrepareCoreRecast(0, 18, 0);
                string second = JzWmFixture.Area(game, 1);
                var task = GivePlayerCard(game, "BH", "BH058_huangjiaojiayouzhan");
                Assert.IsTrue(game.ZoneManager.PlaceTaskArea(task, 1));
                Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
                var token = JzWmFixture.Load("TK", "TK010_chushou");
                var friendlyTentacle = JzWmFixture.Field(game, token, 1, 1);
                var enemyTentacle = game.CardManager.CreateCardInstance(token, 2);
                Assert.IsTrue(game.CardManager.MoveCardToArea(enemyTentacle, task.UID));
                var role = JzWmFixture.Load("JC", "JC125_wuzhiluren");
                var firstRole = JzWmFixture.Field(game, role, 2);
                var secondRole = JzWmFixture.Field(game, role, 2, 1);
                var excluded = game.CardManager.CreateCardInstance(role, 1);
                Assert.IsTrue(game.CardManager.MoveCardToArea(excluded, task.UID));
                Assert.AreEqual(second, secondRole.ZoneDetailId);
                if (mode == 1)
                    foreach (var card in new[] { firstRole, secondRole, excluded }) card.SetCovert(true);
                game.AreaManager.AddPowerMark(first, 2, 1);

                var spell = PlayCoreCommandMode(game, gateway, router, mode, "BQ063_shenhuaweiyan");
                JzWmFixture.Settle(game);
                if (mode == 0)
                {
                    Assert.IsTrue(core.IsCovert);
                    Assert.AreEqual(CardZone.Exiled, friendlyTentacle.CurrentZone, "指示物潜伏变版时按其生命周期消失");
                    Assert.IsTrue(firstRole.IsCovert && secondRole.IsCovert);
                    Assert.IsFalse(excluded.IsCovert || enemyTentacle.IsCovert);
                    if (gateway.PendingCount > 0) gateway.CancelAt(0);
                }
                else
                {
                    Assert.AreEqual(CardZone.AreaZone, core.CurrentZone);
                    Assert.AreEqual(CardZone.AreaZone, friendlyTentacle.CurrentZone);
                    Assert.AreEqual(CardZone.Hand, firstRole.CurrentZone);
                    Assert.AreEqual(CardZone.Hand, secondRole.CurrentZone);
                    Assert.AreEqual(CardZone.AreaZone, excluded.CurrentZone);
                    Assert.IsTrue(excluded.IsCovert);
                }
                Assert.AreEqual(0, game.AreaManager.GetPowerMark(first, 2));
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            }
        }

        [Scenario("SCN-R68-BQ063-TWO-DECLARED-CORE-INVOCATIONS-SURVIVE-REAL-REPLACEMENT")]
        public void TestBQ063_换核后此前入栈的两次调用仍预测三_随后独立命令执行新核心()
        {
            var (game, gateway, original, area, router) = PrepareCoreRecast(1, 20, 0);
            game.AreaManager.AddPowerMark(area, 2, 1);
            var spell = PlayCoreCommandMode(game, gateway, router, 2, "BQ063_shenhuaweiyan");
            var entry = game.StackManager.Entries.Single(x => x.SourceCard == spell);
            Assert.AreEqual(original, entry.CoreAbilitySourceAtDeclaration);
            Assert.AreEqual("BQ046_2_CorePredict3", entry.CoreAbilityAtDeclaration?.EffectId);

            var pedro = GivePlayerCard(game, "BQ", "BQ107_guyuzhuanjiapeideluo");
            // 在原命令仍等响应时，经实际进场和进场触发完成替换。
            Assert.IsTrue(game.CardManager.MoveCardToArea(pedro, area));
            Assert.AreEqual("BQ107_2_ReplaceSeatedCore", game.StackManager.Entries.Last().EffectDataEffect?.EffectId);
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, "BQ043_fanrongzheyisenhade");
            Assert.AreEqual("BQ043_fanrongzheyisenhade", game.ZoneManager.GetCoreCharacter(1).PlayerTemplate.UID);
            Assert.IsNull(game.CardManager.GetInstance(original.UID));
            Assert.AreEqual(1, game.ZoneManager.GetCoreRestMarks(1));
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone);

            JzWmFixture.Invoke(game, "ResolveStackTop");
            for (int invocation = 0; invocation < 2; invocation++)
            {
                var prediction = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.Prediction, prediction?.RequestKind);
                Assert.AreEqual(3, prediction.OptionUids.Count);
                Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 2));
                gateway.AnswerManyAt(0, prediction.OptionUids[0]);
            }
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Assert.AreEqual(2, gateway.CountOf(ChoiceRequest.Kind.Prediction));
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 2));

            game.TurnManager.PriorityPlayerId = 1;
            PlayCoreCommandMode(game, gateway, router, 2);
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, gateway.CountOf(ChoiceRequest.Kind.Prediction));
            Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1)
                .Count(card => card.PlayerTemplate.UID == "TK010_chushou"));
        }

        [Scenario("SCN-Q04-BQ063-FAILED-FIRST-CORE-TRIES-SECOND-AND-CURBS")]
        [Scenario("SCN-BQ045-CORE-BQ063-TWO-DECLARATIONS-BEFORE-STACK")]
        public void TestBQ063_第一次核心回包无效_仍用快照独立发动第二次并遏制()
        {
            var (game, gateway, core, area, router) = PrepareCoreRecast(0, 18, 0, TrackingCorePath);
            var target = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
            var ineligible = GivePlayerCard(game, "JC", "JC125_wuzhiluren");
            game.AreaManager.AddPowerMark(area, 2, 3);
            var spell = PlayCoreCommandMode(game, gateway, router, 2, "BQ063_shenhuaweiyan");
            Assert.IsTrue(game.StackManager.IsEmpty);
            var first = AssertCoreTargetRequest();
            Assert.IsFalse(first.OptionUids.Contains(ineligible.UID));
            gateway.AnswerAt(0, ineligible.UID);
            var second = AssertCoreTargetRequest();
            Assert.IsFalse(ReferenceEquals(first, second));
            Assert.AreEqual(2, gateway.CountOf(ChoiceRequest.Kind.SelectTarget));
            Assert.IsFalse(target.Counters.ContainsKey("锁定标志"));
            Assert.AreEqual(3, game.AreaManager.GetPowerMark(area, 2), "未能发动的第一次核心不能遏制");

            gateway.AnswerAt(0, target.UID);
            var entry = game.StackManager.Entries.Single(x => x.SourceCard == spell);
            Assert.AreEqual(core, entry.CoreAbilitySourceAtDeclaration);
            Assert.AreEqual("BQ045_3_CoreLockAndCurb", entry.CoreAbilityAtDeclaration?.EffectId);
            Assert.IsNull(entry.CoreTargetDeclaration.Targets[0]);
            Assert.AreEqual(target.UID, entry.CoreTargetDeclaration.Targets[1].Uid);
            Assert.IsFalse(target.Counters.ContainsKey("锁定标志"));
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, gateway.CountOf(ChoiceRequest.Kind.SelectTarget));
            Assert.AreEqual(1, target.Counters["锁定标志"], "第二次发动应成功应用核心能力");
            TakeCurb();
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(area, 2));
            TakeCurb();
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 2));
            Assert.AreEqual(2, gateway.CountOf(ChoiceRequest.Kind.CurbMarks), "仅成功的核心和神话威严本体分别遏制");
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);

            ChoiceRequest AssertCoreTargetRequest()
            {
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
                Assert.AreEqual("BQ045_3_CoreLockAndCurb", request.SourceEffectId);
                Assert.AreEqual(1, request.PlayerId);
                Assert.IsTrue(request.ForceChoice);
                Assert.IsTrue(request.OptionUids.SequenceEqual(new[] { target.UID }));
                return request;
            }

            void TakeCurb()
            {
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.CurbMarks, request?.RequestKind);
                Assert.AreEqual(2, request.PlayerId);
                Assert.AreEqual(1, request.Amount);
                gateway.AnswerAllocationAt(0, (area, 1));
            }
        }

        [Scenario("SCN-Q04-BQ063-NO-CORE-TARGETS-ONLY-COMMAND-CURBS")]
        public void TestBQ063_两次核心都无合法目标_仅神话威严自己的遏制生效()
        {
            var (game, gateway, _, area, router) = PrepareCoreRecast(0, 18, 0, TrackingCorePath);
            game.AreaManager.AddPowerMark(area, 2, 2);

            var single = PlayCoreCommandMode(game, gateway, router, 2);
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, gateway.PendingCount, "位格压迫没有自己的遏制动作");
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(area, 2));
            Assert.AreEqual(CardZone.Graveyard, single.CurrentZone);

            game.TurnManager.PriorityPlayerId = 1;
            var doubleInvocation = PlayCoreCommandMode(game, gateway, router, 2, "BQ063_shenhuaweiyan");
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.SelectTarget), "无合法目标时不创建空确认窗");
            Assert.AreEqual(ChoiceRequest.Kind.CurbMarks, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAllocationAt(0, (area, 1));
            Assert.AreEqual(1, gateway.CountOf(ChoiceRequest.Kind.CurbMarks));
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 2));
            Assert.AreEqual(CardZone.Graveyard, doubleInvocation.CurrentZone);
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        // §604.4、605.1：第一项的牺牲在结算期执行，不属于宣告费用，也没有“然后”。
        public void TestBQ049_首模式无祭品时仍获得四名誉()
        {
            var (game, gateway, core, _, router) = PrepareCoreRecast(0, 24, 0);
            var enemy = JzWmFixture.Field(game, ChoiceSpecTextSource.LoadByCardId("JC125"), 2);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            Assert.AreEqual(0, game.EffectEngine.GetRenown(1));
            PlayCoreCommandMode(game, gateway, router, 0, "BQ049_tunshimanyan");
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone);
            Assert.AreEqual(4, game.EffectEngine.GetRenown(1));
        }

        [Scenario("SCN-BQ049-THREE-MODES-AND-FRIENDLY-TASK-MARK-ONLY")]
        public void TestBQ049_三模式牺牲加名誉_限本方机动_正反任务地区生成触手()
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 24, 0);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            var role = JzWmFixture.Load("JC", "JC125_wuzhiluren");
            var own = JzWmFixture.Field(game, role);
            var enemy = JzWmFixture.Field(game, role, 2);
            PlayCoreCommandMode(game, gateway, router, 0, "BQ049_tunshimanyan");
            JzWmFixture.Settle(game);
            var sacrifice = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, sacrifice?.RequestKind);
            Assert.IsTrue(sacrifice.OptionUids.Contains(own.UID) && !sacrifice.OptionUids.Contains(enemy.UID));
            Assert.AreEqual(0, game.EffectEngine.GetRenown(1));
            gateway.AnswerAt(0, own.UID);
            Assert.AreEqual(CardZone.Graveyard, own.CurrentZone);
            Assert.AreEqual(4, game.EffectEngine.GetRenown(1));

            var token = JzWmFixture.Load("TK", "TK010_chushou");
            var friendlyTentacle = JzWmFixture.Field(game, token, 1, 1);
            var enemyTentacle = JzWmFixture.Field(game, token, 2);
            var nonCore = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ045_zhuizongzhehekate"));
            game.TurnManager.PriorityPlayerId = 1;
            PlayCoreCommandMode(game, gateway, router, 1, "BQ049_tunshimanyan");
            JzWmFixture.Settle(game);
            Assert.IsTrue(core.HasActiveKeyword("机动"));
            Assert.IsTrue(friendlyTentacle.HasActiveKeyword("机动"));
            Assert.IsFalse(enemyTentacle.HasActiveKeyword("机动") || nonCore.HasActiveKeyword("机动"));
            Assert.AreEqual(5, game.EffectEngine.GetRenown(1));
            game.EffectEngine.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.IsFalse(core.HasActiveKeyword("机动") || friendlyTentacle.HasActiveKeyword("机动"));

            var task = GivePlayerCard(game, "BH", "BH058_huangjiaojiayouzhan");
            var enemyTask = game.CardManager.CreateCardInstance(task.PlayerTemplate, 2);
            Assert.IsTrue(game.ZoneManager.PlaceTaskArea(task, 1));
            Assert.IsTrue(game.ZoneManager.PlaceTaskArea(enemyTask, 2));
            foreach (string destination in new[] { first, enemyTask.UID, task.UID })
            {
                game.TurnManager.PriorityPlayerId = 1;
                var spell = PlayCoreCommandMode(game, gateway, router, 2, "BQ049_tunshimanyan");
                var choose = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, choose?.RequestKind);
                Assert.IsTrue(new[] { first, task.UID, enemyTask.UID }.All(choose.OptionUids.Contains));
                gateway.AnswerAt(0, destination);
                Assert.AreEqual(destination, game.StackManager.Entries.Single(x => x.SourceCard == spell).TargetAreaId);
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1, destination)
                    .Count(card => card.PlayerTemplate.UID == "TK010_chushou"));
                Assert.AreEqual(destination == task.UID ? 1 : 0, game.AreaManager.GetPowerMark(destination, 1));
            }
        }

        [Scenario("SCN-BQ062-REAL-TARGETS-PREDICT-LOCK-DRAW-AND-DUEL-COMMAND-BONUS")]
        public void TestBQ062_三模式限定真正核心或触手_锁定暗藏且实际抓牌_命令加成只给本方()
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 24, 0);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            var token = JzWmFixture.Load("TK", "TK010_chushou");
            var tentacle = JzWmFixture.Field(game, token, 1, 1);
            var enemyTentacle = JzWmFixture.Field(game, token, 2, 1);
            var otherShoggoth = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ045_zhuizongzhehekate"));
            var covert = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
            covert.SetCovert(true);
            PlayCoreCommandMode(game, gateway, router, 0, "BQ062_xinxiguanzhu");
            var choose = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, choose?.RequestKind);
            Assert.IsTrue(choose.OptionUids.OrderBy(uid => uid).SequenceEqual(new[] { core.UID, tentacle.UID }.OrderBy(uid => uid)));
            gateway.AnswerAt(0, tentacle.UID);
            JzWmFixture.Settle(game);
            var prediction = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, prediction?.RequestKind);
            Assert.AreEqual(2, prediction.OptionUids.Count);
            Assert.AreEqual(1, tentacle.Counters["黑眼"]);
            Assert.IsFalse(core.Counters.ContainsKey("黑眼") || otherShoggoth.Counters.ContainsKey("黑眼"));
            gateway.AnswerManyAt(0, prediction.OptionUids.Last());

            game.TurnManager.PriorityPlayerId = 1;
            PlayCoreCommandMode(game, gateway, router, 1, "BQ062_xinxiguanzhu");
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(covert.UID));
            gateway.AnswerAt(0, covert.UID);
            int hand = game.TurnManager.GetHandOf(1).Count;
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, covert.Counters["锁定标志"]);
            Assert.AreEqual(hand + 1, game.TurnManager.GetHandOf(1).Count);
            Assert.IsFalse(enemyTentacle.Counters.ContainsKey("锁定标志"));

            game.TurnManager.PriorityPlayerId = 1;
            var stale = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2, 1);
            PlayCoreCommandMode(game, gateway, router, 1, "BQ062_xinxiguanzhu");
            gateway.AnswerAt(0, stale.UID);
            hand = game.TurnManager.GetHandOf(1).Count;
            game.CardManager.ReturnCardToHand(stale);
            JzWmFixture.Settle(game);
            Assert.AreEqual(hand, game.TurnManager.GetHandOf(1).Count, "已入栈的卡目标离场后整项失效");

            foreach (bool showOwnCommand in new[] { false, true })
            {
                var ownShown = showOwnCommand ? GivePlayerCard(game, "BQ", "BQ049_tunshimanyan")
                    : GivePlayerCard(game, "JC", "JC057_jiankongyuan");
                var enemyShown = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", "BQ049_tunshimanyan"), 2);
                game.ZoneManager.MoveToHand(enemyShown, 2);
                Assert.AreEqual(ownShown.PlayerTemplate.Cost, enemyShown.PlayerTemplate.Cost);
                game.TurnManager.PriorityPlayerId = 1;
                PlayCoreCommandMode(game, gateway, router, 2, "BQ062_xinxiguanzhu");
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, gateway.PendingRequestAt(0)?.PlayerId);
                gateway.AnswerAt(0, ownShown.UID);
                Assert.AreEqual(2, gateway.PendingRequestAt(0)?.PlayerId);
                gateway.AnswerAt(0, enemyShown.UID);
                if (showOwnCommand)
                {
                    var rewards = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, rewards?.RequestKind);
                    Assert.AreEqual(1, rewards.PlayerId);
                    gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
                }
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.AreEqual(showOwnCommand, game.EffectEngine.HasWonSecretDuelThisTurn(1));
                Assert.IsFalse(game.EffectEngine.HasWonSecretDuelThisTurn(2));
            }
        }

        [Scenario("SCN-BQ109-THREE-MODES-AUTHORITATIVE-AREA-TARGETS-AND-LOST-CORE")]
        public void TestBQ109_三模式移动已在场核心_可暂强防或抓牌_任务目标拒绝普通地区()
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 20, 0);
            string second = JzWmFixture.Area(game, 1);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            core.SetTapped(true);
            PlayCoreCommandMode(game, gateway, router, 0, "BQ109_jichuceshi");
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(second));
            gateway.AnswerAt(0, second);
            JzWmFixture.Settle(game);
            Assert.AreEqual(second, core.ZoneDetailId);
            Assert.IsFalse(core.IsTapped);

            int defense = core.CurrentDefense;
            game.TurnManager.PriorityPlayerId = 1;
            PlayCoreCommandMode(game, gateway, router, 1, "BQ109_jichuceshi");
            int hand = game.TurnManager.GetHandOf(1).Count;
            JzWmFixture.Settle(game);
            Assert.AreEqual(defense + 1, core.CurrentDefense);
            Assert.AreEqual(hand + 1, game.TurnManager.GetHandOf(1).Count);
            game.EffectEngine.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.AreEqual(defense, core.CurrentDefense);

            var task = game.CardManager.CreateCardInstance(JzWmFixture.Load("BH", "BH058_huangjiaojiayouzhan"), 2);
            Assert.IsTrue(game.ZoneManager.PlaceTaskArea(task, 2));
            game.TurnManager.PriorityPlayerId = 1;
            var denied = PlayCoreCommandMode(game, gateway, router, 2, "BQ109_jichuceshi");
            var target = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, target?.RequestKind);
            Assert.IsTrue(target.OptionUids.SequenceEqual(new[] { task.UID }));
            int mana = game.PlayerManager.GetAvailableMana(1);
            gateway.AnswerAt(0, first);
            Assert.AreEqual(CardZone.Hand, denied.CurrentZone);
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(first, 1));

            PlayCoreCommandMode(game, gateway, router, 2, "BQ109_jichuceshi");
            gateway.AnswerAt(0, task.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(task.UID, 1));
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(task.UID, 2));

            game.ZoneManager.MoveToHand(core, 1);
            gateway.AnswerAt(0, global::TurnManager.ReturnCoreUid);
            game.TurnManager.PriorityPlayerId = 1;
            PlayCoreCommandMode(game, gateway, router, 0, "BQ109_jichuceshi");
            gateway.AnswerAt(0, first);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone, "移动不能把核心区内的角色视作场上角色");
        }

        [Scenario("SCN-BQ060-THREE-MODES-CORE-SHIELD-DUEL-AND-TENTACLE")]
        public void TestBQ060_三种模式实卡放盾_隐秘对抗_目标地区生成触手()
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 18, 0);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            var other = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ045_zhuizongzhehekate"));
            PlayCoreCommandMode(game, gateway, router, 0, "BQ060_liebian");
            JzWmFixture.Settle(game);
            const string shield = Script.Data.Effects.GameMarkers.Shield;
            Assert.AreEqual(1, core.Counters[shield]);
            Assert.IsFalse(other.Counters.ContainsKey(shield));

            var own = GivePlayerCard(game, "BQ", "BQ107_guyuzhuanjiapeideluo");
            var enemy = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
            game.ZoneManager.MoveToHand(enemy, 2);
            game.TurnManager.PriorityPlayerId = 1;
            PlayCoreCommandMode(game, gateway, router, 1, "BQ060_liebian");
            JzWmFixture.Settle(game);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gateway.PendingRequestAt(0)?.RequestKind);
            Assert.AreEqual(1, gateway.PendingRequestAt(0).PlayerId);
            gateway.AnswerAt(0, own.UID);
            Assert.AreEqual(2, gateway.PendingRequestAt(0)?.PlayerId);
            gateway.AnswerAt(0, enemy.UID);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
            Assert.IsTrue(game.EffectEngine.HasWonSecretDuelThisTurn(1));
            Assert.AreEqual(CardZone.Deck, own.CurrentZone);
            Assert.AreEqual(CardZone.Deck, enemy.CurrentZone);

            string second = JzWmFixture.Area(game, 1);
            game.TurnManager.PriorityPlayerId = 1;
            PlayCoreCommandMode(game, gateway, router, 2, "BQ060_liebian");
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(second));
            gateway.AnswerAt(0, second);
            JzWmFixture.Settle(game);
            var token = game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).Single(c => c.PlayerTemplate.UID == "TK010_chushou");
            Assert.AreEqual(second, token.ZoneDetailId);
            Assert.AreEqual(1, core.Counters[shield]);
        }

        [Scenario("SCN-BQ067-FRIENDLY-COUNCIL-CORE-DEFENSE-PER-REST")]
        [Scenario("SCN-BQ067-RENOWN-AND-SACRIFICE-FUND-TEMPORARY-CORE-BARRIER")]
        public void TestBQ067_结附本方秘社给真实核心按休整加防_付名誉牺牲换临时屏障()
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(2, 14, 1);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var enemyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            var mimic = GivePlayerCard(game, "BQ", "BQ067_nitai");
            foreach (var loyalty in mimic.PlayerTemplate.ColorLoyaltyRequirements)
                for (int copies = 0; copies < loyalty.Amount; copies++) JzWmFixture.Asset(game, 1, loyalty.Color);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            int coreDefense = core.CurrentDefense;
            var other = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ045_zhuizongzhehekate"));
            int otherDefense = other.CurrentDefense;
            Assert.IsFalse(router.PlayCard(1, mimic.UID, null, enemyCouncil.UID, out _));
            Assert.AreEqual(CardZone.Hand, mimic.CurrentZone);
            Assert.IsTrue(router.PlayCard(1, mimic.UID, null, council.UID, out string reason), reason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(council, mimic.AttachedTo);
            Assert.AreEqual(coreDefense + 3, core.CurrentDefense);
            Assert.AreEqual(otherDefense, other.CurrentDefense);
            Assert.AreEqual(1, game.ZoneManager.RemoveCoreRestMarks(1, 1));
            Assert.AreEqual(coreDefense + 2, core.CurrentDefense);

            game.TurnManager.PriorityPlayerId = 1;
            router.ActivateAbility(mimic.UID, "BQ067_3_SacrificeForCoreBarrier", null, 1);
            Assert.AreEqual(0, game.EffectEngine.GetRenown(1));
            Assert.AreEqual(CardZone.Graveyard, mimic.CurrentZone);
            Assert.AreEqual(coreDefense, core.CurrentDefense, "牺牲入栈前已撤销原光环");
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(core, 2));
            JzWmFixture.Settle(game);
            Assert.IsTrue(TargetValidity.IsBarrierBlocking(core, 2));
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(other, 2));
            game.EffectEngine.ExpireTurnEndEffects(game.TurnManager.TurnCount);
            Assert.IsFalse(TargetValidity.IsBarrierBlocking(core, 2));
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-BQ052-PREPARE-GENERATES-RANDOM-TENTACLE-AND-CONDITIONAL-POWER")]
        [Scenario("SCN-BQ052-THREE-REAL-TENTACLES-PAY-FOR-RANDOM-CORE-PLACEMENT")]
        public void TestBQ052_准备步骤随机生成_核心或隐秘只加一黑星_牺牲三触手实际放置核心()
        {
            foreach (string order in new[] { "012", "021", "102", "120", "201", "210" })
                CheckTentacleOrder(order);
        }

        private void CheckTentacleOrder(string order)
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(2, 20, 0);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var dictionary = GivePlayerCard(game, "BQ", "BQ052_yibonaqidefengkuangcidian");
            foreach (var loyalty in dictionary.PlayerTemplate.ColorLoyaltyRequirements)
                for (int copies = 0; copies < loyalty.Amount; copies++) JzWmFixture.Asset(game, 1, loyalty.Color);
            Assert.IsTrue(router.PlayCard(1, dictionary.UID, null, council.UID, out string reason), reason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(council, dictionary.AttachedTo);
            game.TurnManager.EnterPhase(global::TurnManager.TurnPhase.StartPrepare);
            Assert.IsTrue(game.StackManager.Entries.Any(entry => entry.EffectDataEffect?.EffectId == "BQ052_2_PrepareGenerateRandomTentacle"));
            JzWmFixture.Settle(game);
            var firstToken = game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1).Single(c => c.PlayerTemplate.UID == "TK010_chushou");
            Assert.IsTrue(game.AreaManager.GetOrderedAreaUids().Contains(firstToken.ZoneDetailId));
            int printedPower = firstToken.PlayerTemplate.Power;
            Assert.AreEqual(printedPower, firstToken.CurrentPower);
            var token = JzWmFixture.Load("TK", "TK010_chushou");
            var enemy = JzWmFixture.Field(game, token, 2);
            var decoy = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 1);
            int decoyPower = decoy.CurrentPower;
            game.CardManager.AddCounter(council, CouncilMarks.Secret, 1);
            Assert.AreEqual(printedPower + 1, firstToken.CurrentPower);
            Assert.AreEqual(printedPower, enemy.CurrentPower);
            Assert.AreEqual(decoyPower, decoy.CurrentPower);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            Assert.AreEqual(printedPower + 1, firstToken.CurrentPower, "两个前提同时满足也只加一");
            game.CardManager.RemoveCounter(council, CouncilMarks.Secret);
            Assert.AreEqual(printedPower + 1, firstToken.CurrentPower, "核心仍在场");
            game.ZoneManager.MoveToHand(core, 1);
            gateway.AnswerAt(0, global::TurnManager.ReturnCoreUid);
            Assert.AreEqual(printedPower, firstToken.CurrentPower);
            int rest = game.ZoneManager.GetCoreRestMarks(1);

            var secondToken = JzWmFixture.Field(game, token, 1, 1);
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            const string ability = "BQ052_4_SacrificeThreeTentaclesToPlaceCore";
            router.ActivateAbility(dictionary.UID, ability, null, 1);
            Assert.AreEqual(0, gateway.PendingCount, "两张本方触手加敌方触手和本方普通角色仍不足三张");
            Assert.AreEqual(CardZone.AreaZone, firstToken.CurrentZone);
            var thirdToken = JzWmFixture.Field(game, token, 1);
            router.ActivateAbility(dictionary.UID, ability, null, 1);
            var pay = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectActivationCost, pay?.RequestKind);
            Assert.AreEqual(3, pay.Amount);
            Assert.IsTrue(pay.OptionUids.OrderBy(uid => uid).SequenceEqual(
                new[] { firstToken.UID, secondToken.UID, thirdToken.UID }.OrderBy(uid => uid)));
            int mana = game.PlayerManager.GetAvailableMana(1);
            var uids = new[] { firstToken.UID, secondToken.UID, thirdToken.UID };
            gateway.AnswerManyAt(0, order.Select(i => uids[i - '0']).ToArray());
            Assert.IsTrue(new[] { firstToken, secondToken, thirdToken }.All(c => c.CurrentZone == CardZone.Exiled));
            Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, core.CurrentZone);
            Assert.IsTrue(game.AreaManager.GetOrderedAreaUids().Contains(core.ZoneDetailId));
            Assert.AreEqual(rest, game.ZoneManager.GetCoreRestMarks(1));
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
        }

        [Scenario("SCN-BQ066-SEARCH-ACTUAL-TASK-DEPLOY-AND-SHUFFLE")]
        [Scenario("SCN-BQ066-ACTUAL-CORE-ENTERS-TASK-SACRIFICE-AND-MARK")]
        public void TestBQ066_搜索任务从牌库直接成为地区并洗牌_只有所登记核心进入才牺牲加标志()
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 18, 0);
            var ownCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var contact = GivePlayerCard(game, "BQ", "BQ066_jietouxianren");
            foreach (var loyalty in contact.PlayerTemplate.ColorLoyaltyRequirements)
                for (int copies = 0; copies < loyalty.Amount; copies++) JzWmFixture.Asset(game, 1, loyalty.Color);
            var alternateTask = GivePlayerCard(game, "BH", "BH059_peideluodecangshenchu");
            var chosenTask = GivePlayerCard(game, "BH", "BH058_huangjiaojiayouzhan");
            game.ZoneManager.MoveToDeckBottom(alternateTask, 1);
            game.ZoneManager.MoveToDeckBottom(chosenTask, 1);
            int deck = game.TurnManager.GetDeckOf(1).Count;
            var deckOrder = game.TurnManager.GetDeckOf(1).Where(c => c != chosenTask).Select(c => c.UID).ToArray();
            Assert.IsTrue(router.PlayCard(1, contact.UID, null, ownCouncil.UID, out string reason), reason);
            JzWmFixture.Settle(game);
            var choose = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, choose?.RequestKind);
            Assert.IsTrue(choose.OptionUids.SequenceEqual(new[] { alternateTask.UID, chosenTask.UID }));
            gateway.AnswerAt(0, chosenTask.UID);
            Assert.AreEqual(deck - 1, game.TurnManager.GetDeckOf(1).Count);
            Assert.IsFalse(deckOrder.SequenceEqual(game.TurnManager.GetDeckOf(1).Select(c => c.UID)));
            Assert.AreEqual(CardZone.AreaZone, chosenTask.CurrentZone);
            Assert.AreEqual(chosenTask, game.AreaManager.GetAreaInstance(chosenTask.UID));
            Assert.AreEqual(CardZone.Deck, alternateTask.CurrentZone);

            var decoy = GivePlayerCard(game, "BQ", "BQ045_zhuizongzhehekate");
            Assert.IsTrue(game.CardManager.MoveCardToArea(decoy, chosenTask.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, contact.CurrentZone);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, contact.CurrentZone);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, chosenTask.UID));
            Assert.IsTrue(game.StackManager.Entries.Any(entry =>
                entry.EffectDataEffect?.EffectId == "BQ066_3_CoreEntersTaskSacrificeAndPlacePower"));
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(chosenTask.UID, 1));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, contact.CurrentZone);
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(chosenTask.UID, 1));
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(first, 1));
        }

        [Scenario("SCN-BQ050-EXPOSED-ONLY-NON-ASSET-AND-REGISTERED-CORE-DISCOUNT")]
        public void TestBQ050_暴露才禁止成为资产且当前实际正面核心使报价减三()
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 1, 0);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var destruction = GivePlayerCard(game, "BQ", "BQ050_pohuaiyu");
            game.CardManager.AddCounter(council, CouncilMarks.Exposed, 1);
            Assert.IsFalse(router.EstablishAsset(1, destruction.UID, out _));
            Assert.AreEqual(CardZone.Hand, destruction.CurrentZone);
            Assert.IsTrue(game.PlayerManager.HasEstablishAssetCharge(1));
            game.CardManager.RemoveCounter(council, CouncilMarks.Exposed);
            Assert.IsTrue(router.EstablishAsset(1, destruction.UID, out string reason), reason);
            Assert.AreEqual(CardZone.AssetZone, destruction.CurrentZone);
            var command = GivePlayerCard(game, "BQ", "BQ050_pohuaiyu");
            JzWmFixture.Asset(game, 1, command.PlayerTemplate.ColorLoyaltyRequirements[0].Color);
            var target = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
            gateway.SuspendEffectMode = true;
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.PlayerManager.GetAvailableMana(1) < destruction.PlayerTemplate.Cost);
            DeclareDamage();
            Assert.AreEqual(CardZone.Hand, command.CurrentZone);
            Assert.IsTrue(game.TurnManager.LastPlayDenyReason.Contains("费用不足"), game.TurnManager.LastPlayDenyReason);

            var decoy = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ045_zhuizongzhehekate"));
            Assert.AreEqual(core.PlayerTemplate.SubCardName, decoy.PlayerTemplate.SubCardName);
            DeclareDamage();
            Assert.AreEqual(CardZone.Hand, command.CurrentZone);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            core.SetCovert(true);
            gateway.CancelAt(0);
            DeclareDamage();
            Assert.AreEqual(CardZone.Hand, command.CurrentZone);
            Assert.IsTrue(game.CardManager.RevealCard(core));
            game.TurnManager.PriorityPlayerId = 1;
            int before = game.PlayerManager.GetAvailableMana(1);
            DeclareDamage();
            Assert.AreEqual(CardZone.Stack, command.CurrentZone);
            Assert.AreEqual(before - 1, game.PlayerManager.GetAvailableMana(1), "实际打出只支付印刷费用4减3");
            JzWmFixture.Settle(game);

            void DeclareDamage()
            {
                Assert.IsTrue(router.PlayCard(1, command.UID, null, null, out reason), reason);
                Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, gateway.PendingRequestAt(0)?.RequestKind);
                gateway.AnswerModeAt(0, 0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
                gateway.AnswerAt(0, target.UID);
                Assert.AreEqual("完成选择", gateway.PendingRequestAt(0)?.OptionLabels.Last());
                gateway.AnswerModeAt(0, 2);
            }
        }

        [Scenario("SCN-R71-BQ050-CANCEL-OR-STALE-REPLY-ABORTS-ENTIRE-DECLARATION")]
        [Scenario("SCN-R71-BQ050-PRINTED-ORDER-AND-INDEPENDENT-LOCKED-TARGETS")]
        public void TestBQ050_可仅选任一项_两项按印刷顺序_取消或旧回包不扣费_结算丢一仍做另一项()
        {
            var (game, gateway, _, _, router) = PrepareCoreRecast(0, 30, 0);
            gateway.SuspendEffectMode = true;
            var target = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC032_xuezuzhanglao"), 2);
            var friendlyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var enemyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            var friendlyAttachment = AddAttachment(friendlyCouncil);
            var enemyAttachment = AddAttachment(enemyCouncil);
            var command = GivePlayerCard(game, "BQ", "BQ050_pohuaiyu");
            foreach (var loyalty in command.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < loyalty.Amount; i++) JzWmFixture.Asset(game, 1, loyalty.Color);
            int before = game.PlayerManager.GetAvailableMana(1);

            Begin(command);
            Assert.AreEqual(2, gateway.PendingRequestAt(0).OptionLabels.Count);
            gateway.AnswerModeAt(0, 2);
            AssertNoCommit(command, before);

            Begin(command);
            ChooseAttachment(enemyAttachment);
            gateway.AnswerModeAt(0, 0);
            gateway.CancelAt(0);
            AssertNoCommit(command, before);

            Begin(command);
            ChooseAttachment(enemyAttachment);
            gateway.AnswerModeAt(0, 0);
            game.ZoneManager.MoveToHand(enemyAttachment, 1);
            game.ZoneManager.AttachAndRegister(enemyAttachment, enemyCouncil);
            gateway.AnswerAt(0, target.UID);
            AssertNoCommit(command, before);

            Begin(command);
            ChooseAttachment(enemyAttachment);
            gateway.AnswerModeAt(0, 0);
            gateway.AnswerAt(0, target.UID);
            var entry = game.StackManager.Entries.Single(item => item.SourceCardUid == command.UID);
            Assert.AreEqual(0, entry.ModePicks[0].ModeIndex);
            Assert.AreEqual(1, entry.ModePicks[1].ModeIndex);
            Assert.AreEqual(before - command.PlayerTemplate.Cost, game.PlayerManager.GetAvailableMana(1));
            int damageWhenAttachmentDied = -1;
            game.CardManager.OnCardDied += card =>
            {
                if (card == enemyAttachment) damageWhenAttachmentDied = target.Damage;
            };
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, damageWhenAttachmentDied, "即使先选消灭，真实伤害也先发生");
            Assert.AreEqual(CardZone.Graveyard, enemyAttachment.CurrentZone);
            Assert.AreEqual(CardZone.AttachedZone, friendlyAttachment.CurrentZone);

            var staleEnemyAttachment = AddAttachment(enemyCouncil);
            var second = GivePlayerCard(game, "BQ", "BQ050_pohuaiyu");
            Begin(second);
            ChooseAttachment(staleEnemyAttachment);
            gateway.AnswerModeAt(0, 0);
            gateway.AnswerAt(0, target.UID);
            game.ZoneManager.MoveToHand(staleEnemyAttachment, 1);
            game.ZoneManager.AttachAndRegister(staleEnemyAttachment, enemyCouncil);
            int damage = target.Damage;
            JzWmFixture.Settle(game);
            Assert.AreEqual(damage + 1, target.Damage);
            Assert.AreEqual(CardZone.AttachedZone, staleEnemyAttachment.CurrentZone, "入过栈的目标版本失效时保护新结附");

            var third = GivePlayerCard(game, "BQ", "BQ050_pohuaiyu");
            Begin(third);
            ChooseAttachment(staleEnemyAttachment);
            gateway.AnswerModeAt(0, 2);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, staleEnemyAttachment.CurrentZone);
            Assert.AreEqual(damage + 1, target.Damage, "仅选消灭不会产生伤害");

            var fourth = GivePlayerCard(game, "BQ", "BQ050_pohuaiyu");
            var otherAttachment = AddAttachment(enemyCouncil);
            var response = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", "BQ019_chaoyuejixian"), 2);
            game.ZoneManager.MoveToHand(response, 2);
            JzWmFixture.Asset(game, 2, response.PlayerTemplate.ColorLoyaltyRequirements[0].Color);
            Begin(fourth);
            ChooseAttachment(otherAttachment);
            gateway.AnswerModeAt(0, 0);
            gateway.AnswerAt(0, target.UID);
            game.TurnManager.Pass(1);
            Assert.AreEqual(2, game.TurnManager.PriorityPlayerId);
            Assert.IsTrue(router.PlayCard(2, response.UID, null, target.UID, out string responseReason), responseReason);
            Assert.AreEqual(CardZone.Stack, response.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(damage + 1, target.Damage, "真实响应赋予屏障后，只跳过已失效的伤害目标");
            Assert.AreEqual(CardZone.Graveyard, otherAttachment.CurrentZone);

            Script.Game.Entities.CardInstance AddAttachment(Script.Game.Entities.CardInstance host)
            {
                var attachment = GivePlayerCard(game, "BQ", "BQ067_nitai");
                game.ZoneManager.AttachAndRegister(attachment, host);
                Assert.AreEqual(host, attachment.AttachedTo);
                return attachment;
            }

            void Begin(Script.Game.Entities.CardInstance spell)
            {
                game.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(router.PlayCard(1, spell.UID, null, null, out string reason), reason);
                Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, gateway.PendingRequestAt(0)?.RequestKind);
                Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
            }

            void ChooseAttachment(Script.Game.Entities.CardInstance attachment)
            {
                gateway.AnswerModeAt(0, 1);
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
                Assert.IsTrue(request.OptionUids.Contains(attachment.UID));
                Assert.IsFalse(request.OptionUids.Contains(friendlyAttachment.UID));
                Assert.AreEqual(1, attachment.EffectiveControllerId, "检查的是秘社归属而非附属本身控制者");
                gateway.AnswerAt(0, attachment.UID);
                Assert.AreEqual("完成选择", gateway.PendingRequestAt(0)?.OptionLabels.Last());
            }

            void AssertNoCommit(Script.Game.Entities.CardInstance spell, int mana)
            {
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(CardZone.Hand, spell.CurrentZone);
                Assert.AreEqual(0, game.StackManager.Entries.Count);
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        [Scenario("SCN-BQ051-CORE-TENTACLE-AREAS-MASS-DESTROY-AND-RUNAWAY-TO-THREE")]
        public void TestBQ051_清除己方核心触手所在区的非核心和暗藏者_秘社失控补至三()
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 18, 0);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            var enemyCore = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", "BQ045_zhuizongzhehekate"), 2);
            Assert.IsTrue(game.ZoneManager.PlaceOpeningCoreCharacter(enemyCore, 2));
            Assert.IsTrue(game.CardManager.MoveCardToArea(enemyCore, first));
            var token = JzWmFixture.Load("TK", "TK010_chushou");
            var friendlyTentacle = JzWmFixture.Field(game, token, 1, 1);
            var third = GivePlayerCard(game, "BH", "BH058_huangjiaojiayouzhan");
            Assert.IsTrue(game.ZoneManager.PlaceTaskArea(third, 1));
            var enemyTentacle = game.CardManager.CreateCardInstance(token, 2);
            Assert.IsTrue(game.CardManager.MoveCardToArea(enemyTentacle, third.UID));
            var exposed = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"));
            exposed.SetGuard(true);
            var covert = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2, 1);
            covert.SetCovert(true);
            var raid = GivePlayerCard(game, "BQ", "BQ051_dabaozou");
            foreach (var loyalty in raid.PlayerTemplate.ColorLoyaltyRequirements)
                for (int copies = 0; copies < loyalty.Amount; copies++) JzWmFixture.Asset(game, 1, loyalty.Color);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            game.CardManager.AddCounter(council, CouncilMarks.Runaway, 1);
            Assert.IsTrue(router.PlayCard(1, raid.UID, null, null, out string reason), reason);
            Assert.AreEqual(CardZone.AreaZone, exposed.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, exposed.CurrentZone, "群体消灭不取目标，屏障不阻止");
            Assert.AreEqual(CardZone.Graveyard, covert.CurrentZone);
            Assert.AreEqual(CardZone.Exiled, friendlyTentacle.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, enemyTentacle.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, core.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, enemyCore.CurrentZone);
            Assert.AreEqual(3, CouncilMarks.CountOn(council, CouncilMarks.Runaway));
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-BQ051-LATENT-CORE-DESTROYED-ONLY-IN-QUALIFYING-AREA")]
        public void TestBQ051_真实潜伏的核心仅在正面本方触手所在区被消灭且不再提出返核()
        {
            foreach (bool withTentacle in new[] { false, true })
            {
                var (game, gateway, core, first, router) = PrepareCoreRecast(0, 18, 0);
                Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var plan = GivePlayerCard(game, "BH", "BH020_jihuabishimiyue");
                var raid = GivePlayerCard(game, "BQ", "BQ051_dabaozou");
                foreach (var card in new[] { plan, raid })
                    foreach (var loyalty in card.PlayerTemplate.ColorLoyaltyRequirements)
                        for (int copies = 0; copies < loyalty.Amount; copies++)
                            JzWmFixture.Asset(game, 1, loyalty.Color);

                Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, targetCardUid: council.UID, playFaceDown: true),
                    game.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(game);
                for (int i = 0; i < 3; i++)
                {
                    game.TurnManager.PriorityPlayerId = 1;
                    Assert.IsTrue(game.TurnManager.AdvancePlan(1, plan.UID, out string reason), reason);
                }
                game.TurnManager.PriorityPlayerId = 1;
                var latent = BtFixture.Effect(plan, "BH020_3_QuickSacrificeLatentUpTo3");
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(plan, latent, null));
                JzWmFixture.Settle(game);
                var pick = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.FieldMultiPick, pick?.RequestKind);
                Assert.IsTrue(pick.OptionUids.Contains(core.UID));
                gateway.AnswerManyAt(0, core.UID);
                var latentReturn = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, latentReturn?.RequestKind);
                Assert.IsTrue(latentReturn.OptionUids.Contains(global::TurnManager.ReturnCoreUid));
                gateway.AnswerAt(0, latentReturn.OptionUids.Single(uid => uid != global::TurnManager.ReturnCoreUid));
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
                Assert.IsTrue(core.IsCovert);
                Assert.AreEqual(core, game.ZoneManager.GetCoreCharacter(1));
                Assert.AreEqual(first, core.ZoneDetailId);

                var tentacle = JzWmFixture.Load("TK", "TK010_chushou");
                JzWmFixture.Field(game, tentacle, 1, withTentacle ? 0 : 1);
                game.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(router.PlayCard(1, raid.UID, null, null, out string denyReason), denyReason);
                JzWmFixture.Settle(game);
                Assert.AreEqual(3, CouncilMarks.CountOn(council, CouncilMarks.Runaway));
                Assert.AreEqual(withTentacle ? CardZone.Graveyard : CardZone.AreaZone, core.CurrentZone);
                if (!withTentacle) Assert.IsTrue(core.IsCovert);
                Assert.AreEqual(0, game.ZoneManager.GetCoreRestMarks(1));
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        [Scenario("SCN-BQ112-REAL-TASK-ENTER-DRAW-AND-OPTIONAL-CORE-MOVE")]
        [Scenario("SCN-BQ112-WIN-AT-FOUR-RENOWN-CORE-PLACE-AND-SHIELD")]
        public void TestBQ112_真实任务进场抓牌移动核心_四势力赢取后核心从核心区免费置入地区一并获盾()
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(2, 14, 0);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            var tomb = GivePlayerCard(game, "BQ", "BQ112_bingfenggulingqin");
            Assert.IsFalse(router.EstablishAsset(1, tomb.UID, out _));
            int hand = game.TurnManager.GetHandOf(1).Count;
            Assert.IsTrue(router.PlayCard(1, tomb.UID, null, null, out string reason), reason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, tomb.CurrentZone);
            Assert.AreEqual(hand, game.TurnManager.GetHandOf(1).Count, "打出任务消耗一张手牌，入场补抓一张");
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            Assert.AreEqual(first, core.ZoneDetailId);
            gateway.AnswerAt(0, EffectEngine.DirectAskYesUid);
            Assert.AreEqual(tomb.UID, core.ZoneDetailId);

            game.ZoneManager.MoveToHand(core, 1);
            gateway.AnswerAt(0, global::TurnManager.ReturnCoreUid);
            Assert.AreEqual(3, game.ZoneManager.GetCoreRestMarks(1));
            int mana = game.PlayerManager.GetAvailableMana(1);
            game.AreaManager.AddPowerMark(tomb.UID, 1, 3);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Assert.IsTrue(game.StackManager.IsEmpty);
            game.AreaManager.AddPowerMark(tomb.UID, 1, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.ScoreZone, tomb.CurrentZone);
            Assert.AreEqual(4, game.EffectEngine.GetRenown(1));
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            gateway.AnswerAt(0, EffectEngine.DirectAskYesUid);
            Assert.AreEqual(CardZone.AreaZone, core.CurrentZone);
            Assert.AreEqual(first, core.ZoneDetailId);
            Assert.AreEqual(1, core.Counters[Script.Data.Effects.GameMarkers.Shield]);
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(3, game.ZoneManager.GetCoreRestMarks(1));
        }

        [Scenario("SCN-BQ112-DECLINED-CORE-PLACEMENT-CANNOT-SHIELD")]
        public void TestBQ112_拒绝放置核心时不放盾_核心进出核心区变版清盾()
        {
            const string shield = Script.Data.Effects.GameMarkers.Shield;
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 14, 0);
            int seatedVersion = core.VersionId;
            var tomb = GivePlayerCard(game, "BQ", "BQ112_bingfenggulingqin");
            Assert.IsTrue(router.PlayCard(1, tomb.UID, null, null, out string reason), reason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, gateway.PendingCount);

            game.AreaManager.AddPowerMark(tomb.UID, 1, 4);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            JzWmFixture.Settle(game);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, EffectEngine.DirectAskNoUid);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.ScoreZone, tomb.CurrentZone);
            Assert.AreEqual(4, game.EffectEngine.GetRenown(1));
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            Assert.AreEqual(seatedVersion, core.VersionId);
            Assert.IsFalse(core.Counters.ContainsKey(shield));

            game.CardManager.AddCounter(core, shield);
            Assert.IsFalse(core.Counters.ContainsKey(shield), "直接请求放置护盾也应被阻止");
            core.AddCounter(shield); // 模拟规则变更前已经留在核心区的护盾。
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, core.CurrentZone);
            Assert.IsTrue(core.VersionId > seatedVersion);
            Assert.IsFalse(core.Counters.ContainsKey(shield));

            game.CardManager.AddCounter(core, shield);
            Assert.AreEqual(1, core.Counters[shield]);
            game.ZoneManager.MoveToHand(core, 1);
            int handVersion = core.VersionId;
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, global::TurnManager.ReturnCoreUid);
            Assert.AreEqual(CardZone.CoreZone, core.CurrentZone);
            Assert.IsTrue(core.VersionId > handVersion);
            Assert.IsFalse(core.Counters.ContainsKey(shield));
        }

        private static void AssertTaskMovesCore(string key)
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 30, 0);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            var task = GivePlayerCard(game, "BQ", key);
            var mine = GivePlayerCard(game, "JC", "JC125_wuzhiluren");
            var other = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
            game.ZoneManager.MoveToHand(other, 2);
            Assert.IsTrue(router.PlayCard(1, task.UID, null, null, out string reason), reason);
            JzWmFixture.Settle(game);
            if (key.StartsWith("BQ113"))
            {
                Assert.AreEqual(1, gateway.PendingRequestAt(0)?.PlayerId);
                gateway.AnswerAt(0, mine.UID);
                Assert.AreEqual(2, gateway.PendingRequestAt(0)?.PlayerId);
                gateway.AnswerAt(0, other.UID);
            }
            else if (key.StartsWith("BQ116"))
            {
                var prediction = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.Prediction, prediction?.RequestKind);
                gateway.AnswerManyAt(0, prediction.OptionUids[0]);
            }
            else Assert.AreEqual(1, game.EffectEngine.GetRenown(1));
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, EffectEngine.DirectAskYesUid);
            JzWmFixture.Settle(game);
            Assert.AreEqual(task.UID, core.ZoneDetailId, "同意后核心应移动到刚进场的任务地区");
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-BQ114-TASK-ENTER-RENOWN-AND-OPTIONAL-MOVE")]
        [Scenario("SCN-BQ114-SCORE-ZONE-CORE-AURA-FOLLOWS-RUNAWAY")]
        public void TestBQ114_实际进场获得名誉并可拒绝移动_赢区后核心实时得加成且任务离开计分区解除()
        {
            AssertTaskMovesCore("BQ114_dongyuanshaosuo");
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 16, 0);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            int power = core.CurrentPower, strength = core.CurrentStrength;
            int defense = core.CurrentDefense, investigation = core.CurrentInvestigation;
            var decoy = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ045_zhuizongzhehekate"));
            int decoyDefense = decoy.CurrentDefense;
            var outpost = GivePlayerCard(game, "BQ", "BQ114_dongyuanshaosuo");
            Assert.IsFalse(router.EstablishAsset(1, outpost.UID, out _));
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            game.CardManager.AddCounter(council, CouncilMarks.Runaway, 2);
            Assert.IsTrue(router.PlayCard(1, outpost.UID, null, null, out string reason), reason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, game.EffectEngine.GetRenown(1));
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, EffectEngine.DirectAskNoUid);
            Assert.AreEqual(first, core.ZoneDetailId);
            Assert.AreEqual(defense, core.CurrentDefense);
            Assert.AreEqual(strength, core.CurrentStrength);

            game.AreaManager.AddPowerMark(outpost.UID, 1, 4);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.ScoreZone, outpost.CurrentZone);
            Assert.AreEqual(investigation + 1, core.CurrentInvestigation, "单份黑眼");
            Assert.AreEqual(power + 1, core.CurrentPower, "单份黑星");
            Assert.AreEqual(defense + 1, core.CurrentDefense, "单份防御");
            Assert.AreEqual(strength + 2, core.CurrentStrength, "两失控给两黑刀");
            Assert.AreEqual(decoyDefense, decoy.CurrentDefense);
            game.CardManager.RemoveCounter(council, CouncilMarks.Runaway);
            Assert.AreEqual(strength + 1, core.CurrentStrength, "移除失控后立即撤一黑刀");
            Assert.AreEqual(defense + 1, core.CurrentDefense);
            game.ZoneManager.MoveToHand(outpost, 1);
            Assert.AreEqual(strength, core.CurrentStrength);
            Assert.AreEqual(investigation, core.CurrentInvestigation);
            Assert.AreEqual(power, core.CurrentPower);
            Assert.AreEqual(defense, core.CurrentDefense);
        }

        [Scenario("SCN-BQ116-TASK-ENTER-INVOKES-CORE-AND-OFFERS-MOVE")]
        [Scenario("SCN-BQ116-REAL-TASK-REQUIRES-FOUR-POWER")]
        [Scenario("SCN-BQ116-SCORED-CORE-PLAY-AND-PAID-REVEAL-ARE-DISCOUNTED-UNRESPONSIVE")]
        public void TestBQ116_任务进场调用实际核心_赢取后打出与付费现身只减真实核心且双端禁止响应()
        {
            AssertTaskMovesCore("BQ116_liulangzhejujudi");
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 24, 0);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            var settlement = GivePlayerCard(game, "BQ", "BQ116_liulangzhejujudi");
            Assert.IsFalse(router.EstablishAsset(1, settlement.UID, out _));
            Assert.IsTrue(router.PlayCard(1, settlement.UID, null, null, out string reason), reason);
            JzWmFixture.Settle(game);
            var prediction = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, prediction?.RequestKind);
            Assert.AreEqual(3, prediction.OptionUids.Count);
            gateway.AnswerManyAt(0, prediction.OptionUids[0]);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, EffectEngine.DirectAskNoUid);
            Assert.AreEqual(first, core.ZoneDetailId);
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, core, core.PlayerTemplate.CardName, core.PlayerTemplate.Organization, "打出"));

            game.AreaManager.AddPowerMark(settlement.UID, 1, 3);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Assert.IsTrue(game.StackManager.IsEmpty);
            game.AreaManager.AddPowerMark(settlement.UID, 1, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.ScoreZone, settlement.CurrentZone);
            Assert.AreEqual(settlement, game.CardManager.GetInstance(settlement.UID), "已赢取任务仍登记于正式卡表");
            Assert.AreEqual(core, game.ZoneManager.GetCoreCharacter(1));
            Assert.AreEqual(1, game.EffectEngine.GetCostModification(1, core, core.PlayerTemplate.CardName,
                core.PlayerTemplate.Organization, "打出"), "已赢取任务向当前在场核心提供打出减费");
            var decoy = GivePlayerCard(game, "BQ", "BQ045_zhuizongzhehekate");
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, decoy, decoy.PlayerTemplate.CardName, decoy.PlayerTemplate.Organization, "打出"));
            var response = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", "BQ019_chaoyuejixian"), 2);
            var enemy = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
            game.ZoneManager.MoveToHand(response, 2);
            JzWmFixture.Asset(game, 2, response.PlayerTemplate.ColorLoyaltyRequirements[0].Color);

            game.ZoneManager.MoveToHand(core, 1);
            gateway.CancelAt(0);
            game.TurnManager.PriorityPlayerId = 1;
            int cost = core.PlayerTemplate.Cost - 1;
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.AreEqual(1, game.EffectEngine.GetCostModification(1, core, core.PlayerTemplate.CardName,
                core.PlayerTemplate.Organization, "打出"), "已赢取任务向手牌中的正式核心提供打出减费");
            Assert.IsTrue(router.PlayCard(1, core.UID, first, null, out reason), reason);
            Assert.AreEqual(mana - cost, game.PlayerManager.GetAvailableMana(1), "核心实际打出支付印刷费用减一");
            Assert.IsTrue(game.TurnManager.IsStackLockedByNonResponsivePlay());
            VerifyUnresponsiveProjection();
            JzWmFixture.Settle(game);
            Assert.IsFalse(game.TurnManager.IsStackLockedByNonResponsivePlay());

            core.SetCovert(true);
            gateway.CancelAt(0);
            game.TurnManager.PriorityPlayerId = 1;
            mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(game.TurnManager.RevealCovert(1, core.UID));
            Assert.AreEqual(mana - cost, game.PlayerManager.GetAvailableMana(1), "核心付费现身支付印刷费用减一");
            Assert.IsTrue(game.TurnManager.IsStackLockedByNonResponsivePlay());
            VerifyUnresponsiveProjection();
            JzWmFixture.Settle(game);
            game.ZoneManager.MoveToHand(settlement, 1);
            Assert.AreEqual(0, game.EffectEngine.GetCostModification(1, core, core.PlayerTemplate.CardName, core.PlayerTemplate.Organization, "现身"));

            void VerifyUnresponsiveProjection()
            {
                if (game.TurnManager.PriorityPlayerId == 1) game.TurnManager.Pass(1);
                Assert.AreEqual(2, game.TurnManager.PriorityPlayerId);
                Assert.IsFalse(router.PlayCard(2, response.UID, null, enemy.UID, out string denial));
                Assert.IsTrue(denial?.Contains("不能被响应") == true, denial);
                Assert.AreEqual(CardZone.Hand, response.CurrentZone);
                for (int viewer = 1; viewer <= 2; viewer++)
                {
                    var snap = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(game.BuildSnapshotFor(viewer)));
                    Assert.IsTrue(snap.Stack.Any(entry => entry.SourceUid == core.UID && entry.NonResponsiveCoreEntry));
                    using var client = new ClientMatchView(new NetClientCardManager(), viewer, ownsCardManager: true);
                    client.ApplySnapshot(snap);
                    Assert.IsTrue(client.ClientTurnManager.IsStackLockedByNonResponsivePlay());
                }
            }
        }

        public void TestCQ039_超元域三费打出四势力赢取两分()
        {
            var (game, gateway, _, _, router) = PrepareCoreRecast(0, 8, 0);
            var area = GivePlayerCard(game, "CQ", "CQ039_chaoyuanyu");
            int score = game.PlayerManager.GetScoreTotal(1);
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(router.PlayCard(1, area.UID, null, null, out string reason), reason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(mana - 3, game.PlayerManager.GetAvailableMana(1));
            game.AreaManager.AddPowerMark(area.UID, 1, 3);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Assert.IsTrue(game.StackManager.IsEmpty);
            Assert.AreEqual(score, game.PlayerManager.GetScoreTotal(1));
            game.AreaManager.AddPowerMark(area.UID, 1, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.ScoreZone, area.CurrentZone);
            Assert.AreEqual(score + 2, game.PlayerManager.GetScoreTotal(1));
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-BQ113-TASK-ENTERS-REAL-SECRET-DUEL-THEN-MAY-MOVE-CORE")]
        [Scenario("SCN-BQ113-REAL-TASK-REQUIRES-FOUR-POWER")]
        [Scenario("SCN-BQ113-SCORED-DUEL-BONUS-TURNS-TIE-INTO-WIN-AND-DIRECT-CORE")]
        public void TestBQ113_进场真实对抗后可移动核心_计分区加一点且只有本方赢才可直接发动核心()
        {
            AssertTaskMovesCore("BQ113_chanwu");
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 30, 0);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            var dwelling = GivePlayerCard(game, "BQ", "BQ113_chanwu");
            Assert.IsFalse(router.EstablishAsset(1, dwelling.UID, out _));
            var (own, enemy) = DuelCards();
            Assert.IsTrue(router.PlayCard(1, dwelling.UID, null, null, out string reason), reason);
            JzWmFixture.Settle(game);
            AnswerDuelCards(own, enemy);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            Assert.IsFalse(game.EffectEngine.HasWonSecretDuelThisTurn(1), "未进入计分区，等值展示平局");
            gateway.AnswerAt(0, EffectEngine.DirectAskNoUid);
            Assert.AreEqual(first, core.ZoneDetailId);
            Assert.AreEqual(0, gateway.PendingCount);

            game.AreaManager.AddPowerMark(dwelling.UID, 1, 3);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Assert.IsTrue(game.StackManager.IsEmpty);
            game.AreaManager.AddPowerMark(dwelling.UID, 1, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.ScoreZone, dwelling.CurrentZone);

            RunCardDuel(enemyKey: "JC125_wuzhiluren");
            Assert.AreEqual(1, gateway.PendingRequestAt(0)?.PlayerId);
            gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
            Assert.IsTrue(game.EffectEngine.HasWonSecretDuelThisTurn(1));
            Assert.AreEqual("BQ113_4b_ScoredSecretDuelWinInvokesCore", gateway.PendingRequestAt(0)?.SourceEffectId);
            Assert.IsFalse(game.StackManager.Entries.Any(entry => entry.SourceCard == dwelling));
            gateway.AnswerAt(0, EffectEngine.DirectAskYesUid);
            var prediction = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, prediction?.RequestKind);
            Assert.AreEqual(3, prediction.OptionUids.Count);
            gateway.AnswerManyAt(0, prediction.OptionUids[0]);
            Assert.AreEqual(0, gateway.PendingCount);

            RunCardDuel(enemyKey: "JC032_xuezuzhanglao");
            Assert.AreEqual(2, gateway.PendingRequestAt(0)?.PlayerId);
            gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
            Assert.IsTrue(game.EffectEngine.HasWonSecretDuelThisTurn(2));
            Assert.AreEqual(0, gateway.PendingCount, "敌方胜出不询问本方蝉屋");

            game.ZoneManager.MoveToHand(dwelling, 1);
            RunCardDuel(enemyKey: "JC125_wuzhiluren");
            Assert.AreEqual(0, gateway.PendingCount, "离开计分区后等值展示再次平局");

            (Script.Game.Entities.CardInstance Own, Script.Game.Entities.CardInstance Enemy) DuelCards(
                string enemyKey = "JC125_wuzhiluren")
            {
                var mine = GivePlayerCard(game, "JC", "JC125_wuzhiluren");
                var theirs = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", enemyKey), 2);
                game.ZoneManager.MoveToHand(theirs, 2);
                return (mine, theirs);
            }

            void AnswerDuelCards(Script.Game.Entities.CardInstance mine, Script.Game.Entities.CardInstance theirs)
            {
                Assert.AreEqual(1, gateway.PendingRequestAt(0)?.PlayerId);
                gateway.AnswerAt(0, mine.UID);
                Assert.AreEqual(2, gateway.PendingRequestAt(0)?.PlayerId);
                gateway.AnswerAt(0, theirs.UID);
            }

            void RunCardDuel(string enemyKey)
            {
                var cards = DuelCards(enemyKey);
                game.TurnManager.PriorityPlayerId = 1;
                PlayCoreCommandMode(game, gateway, router, 1, "BQ060_liebian");
                JzWmFixture.Settle(game);
                AnswerDuelCards(cards.Own, cards.Enemy);
            }
        }

        [Scenario("SCN-BQ115-TASK-ENTERS-INVOKES-CORE-AND-CAN-MOVE-IT")]
        [Scenario("SCN-BQ115-REAL-TASK-REQUIRES-FOUR-POWER")]
        [Scenario("SCN-BQ115-SCORED-CORE-INVOCATION-DIRECT-OPTIONAL-DRAW")]
        public void TestBQ115_未赢取只发动核心并可移动_得分后每次本方核心发动可直接抓牌()
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 25, 0);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            var town = GivePlayerCard(game, "BQ", "BQ115_shuimeizhenqu");
            Assert.IsFalse(router.EstablishAsset(1, town.UID, out _));
            Assert.IsTrue(router.PlayCard(1, town.UID, null, null, out string reason), reason);
            JzWmFixture.Settle(game);
            AnswerPrediction();
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, EffectEngine.DirectAskYesUid);
            Assert.AreEqual(town.UID, core.ZoneDetailId);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));

            game.AreaManager.AddPowerMark(town.UID, 1, 3);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Assert.IsTrue(game.StackManager.IsEmpty);
            game.AreaManager.AddPowerMark(town.UID, 1, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.ScoreZone, town.CurrentZone);

            foreach (bool accept in new[] { false, true })
            {
                InvokeCoreFromCommand();
                var question = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, question?.RequestKind);
                Assert.AreEqual(1, question.PlayerId);
                Assert.AreEqual("BQ115_4_ScoredCoreInvocationMayDraw", question.SourceEffectId);
                Assert.IsFalse(game.StackManager.Entries.Any(entry => entry.SourceCard == town));
                int hand = game.TurnManager.GetHandOf(1).Count;
                gateway.AnswerAt(0, accept ? EffectEngine.DirectAskYesUid : EffectEngine.DirectAskNoUid);
                Assert.AreEqual(hand + (accept ? 1 : 0), game.TurnManager.GetHandOf(1).Count);
                AnswerPrediction();
                Assert.AreEqual(0, gateway.PendingCount);
            }
            game.ZoneManager.MoveToHand(town, 1);
            InvokeCoreFromCommand();
            AnswerPrediction();
            Assert.AreEqual(0, gateway.PendingCount);

            void InvokeCoreFromCommand()
            {
                game.TurnManager.PriorityPlayerId = 1;
                PlayCoreCommandMode(game, gateway, router, 2);
                JzWmFixture.Settle(game);
            }

            void AnswerPrediction()
            {
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.Prediction, request?.RequestKind);
                Assert.AreEqual(3, request.OptionUids.Count);
                gateway.AnswerManyAt(0, request.OptionUids[0]);
            }
        }

        [Scenario("SCN-BQ065-SECRET-PLAN-FRIENDLY-COUNCIL-AND-PRINTED-COST-ADVANCE")]
        [Scenario("SCN-BQ065-RESPONSE-REPLACES-CORE-AND-PRESERVES-SEAT-REST")]
        [Scenario("SCN-BQ065-SOURCE-LOST-OR-CORE-OFF-SEAT-AND-OPTIONAL-SHIELD")]
        public void TestBQ065_实际秘密打出和付费推进_印刷费用阈值_换核计划消失及可选护盾()
        {
            foreach (string branch in new[] { "replacement", "loseSource", "decline", "offSeat" })
            {
                var (game, gateway, core, first, router) = PrepareCoreRecast(2, 25, 0);
                JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ055_yanjiuyuandaiweisi"));
                Assert.AreEqual(1, game.EffectEngine.GetCostModification(1, core, core.PlayerTemplate.CardName,
                    core.PlayerTemplate.Organization, "打出"), "打出报价受到实际减费，但推进阈值仍用印刷费用");
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var enemyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                var plan = GivePlayerCard(game, "BQ", "BQ065_jihuaxiugesi");
                JzWmFixture.Asset(game, 1, plan.PlayerTemplate.ColorLoyaltyRequirements[0].Color);
                gateway.SuspendEffectMode = true;
                Assert.IsTrue(router.PlayCard(1, plan.UID, null, null, out string reason), reason);
                Assert.IsFalse(gateway.PendingRequestAt(0).OptionDisabled[SecretPlanRule.FaceDownModeIndex]);
                gateway.CancelAt(0);
                game.CardManager.AddCounter(council, CouncilMarks.Secret, 1);
                Assert.IsTrue(router.PlayCard(1, plan.UID, null, null, out reason), reason);
                Assert.IsTrue(gateway.PendingRequestAt(0).OptionDisabled[SecretPlanRule.FaceDownModeIndex]);
                gateway.AnswerModeAt(0, SecretPlanRule.FaceDownModeIndex);
                Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(council.UID));
                Assert.IsFalse(gateway.PendingRequestAt(0).OptionUids.Contains(enemyCouncil.UID));
                gateway.AnswerAt(0, council.UID);
                JzWmFixture.Settle(game);
                Assert.AreEqual(council, plan.AttachedTo);
                Assert.IsTrue(plan.IsPlanFaceDown);
                var hidden = game.BuildSnapshotFor(2);
                Assert.IsFalse(hidden.Zones.Any(card => card.Uid == plan.UID && card.TemplateUid == plan.PlayerTemplate.UID));

                Script.Game.Entities.CardInstance pedro = null;
                if (branch == "replacement")
                {
                    pedro = GivePlayerCard(game, "BQ", "BQ107_guyuzhuanjiapeideluo");
                    foreach (var loyalty in pedro.PlayerTemplate.ColorLoyaltyRequirements)
                        for (int i = 0; i < loyalty.Amount; i++) JzWmFixture.Asset(game, 1, loyalty.Color);
                    game.TurnManager.PriorityPlayerId = 1;
                    Assert.IsTrue(game.TurnManager.DeployCovert(1, pedro.UID, first));
                    Assert.IsTrue(pedro.IsCovert);
                }
                if (branch == "offSeat") Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));

                int printed = core.PlayerTemplate.Cost;
                for (int i = 1; i <= printed; i++)
                {
                    game.TurnManager.PriorityPlayerId = 1;
                    int before = game.PlayerManager.GetAvailableMana(1);
                    Assert.IsTrue(router.AdvancePlan(1, plan.UID, out reason), reason);
                    Assert.AreEqual(before - 1, game.PlayerManager.GetAvailableMana(1));
                    if (i < printed)
                    {
                        Assert.AreEqual(0, gateway.PendingCount);
                        Assert.IsTrue(game.StackManager.IsEmpty);
                        Assert.IsTrue(plan.IsPlanFaceDown);
                    }
                }
                string destination = JzWmFixture.Area(game, 1);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
                Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(destination));
                gateway.AnswerAt(0, destination);
                var pending = game.StackManager.Entries.Single(entry =>
                    entry.EffectDataEffect?.EffectId == "BQ065_4_AdvanceToPrintedCoreCostAndPlaceWithOptionalShield");
                Assert.AreEqual(destination, pending.TargetAreaId);
                Assert.IsFalse(plan.IsPlanFaceDown);
                Assert.AreEqual(CardZone.AttachedZone, plan.CurrentZone, "牺牲属于结算，先留出正常响应窗口");

                if (branch == "replacement")
                {
                    Assert.IsTrue(game.TurnManager.RevealCovert(1, pedro.UID), "实际付费现身作为推进触发的响应");
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.AreEqual(CardZone.AreaZone, pedro.CurrentZone);
                    Assert.AreEqual("BQ107_2_ReplaceSeatedCore", game.StackManager.Entries.Last().EffectDataEffect?.EffectId);
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gateway.PendingRequestAt(0)?.RequestKind);
                    gateway.AnswerAt(0, "BQ043_fanrongzheyisenhade");
                    Assert.IsNull(game.CardManager.GetInstance(core.UID));
                    Assert.AreEqual(CardZone.CoreZone, game.ZoneManager.GetCoreCharacter(1).CurrentZone);
                }
                else if (branch == "loseSource")
                {
                    var destroy = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC135_yuzhen"), 2);
                    game.ZoneManager.MoveToHand(destroy, 2);
                    foreach (var loyalty in destroy.PlayerTemplate.ColorLoyaltyRequirements)
                        for (int i = 0; i < loyalty.Amount; i++) JzWmFixture.Asset(game, 2, loyalty.Color);
                    game.PlayerManager.GrantTemporaryMana(2, 10);
                    game.TurnManager.Pass(1);
                    Assert.IsTrue(router.PlayCard(2, destroy.UID, null, plan.UID, out reason), reason);
                    Assert.AreEqual(CardZone.Stack, destroy.CurrentZone);
                }
                int manaAtSettlement = game.PlayerManager.GetAvailableMana(1);
                JzWmFixture.Settle(game);
                var current = game.ZoneManager.GetCoreCharacter(1);
                if (branch is "replacement" or "decline")
                {
                    Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone);
                    Assert.AreEqual(CardZone.AreaZone, current.CurrentZone);
                    Assert.AreEqual(destination, current.ZoneDetailId);
                    Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gateway.PendingRequestAt(0)?.RequestKind);
                    gateway.AnswerAt(0, branch == "replacement" ? EffectEngine.DirectAskYesUid : EffectEngine.DirectAskNoUid);
                    Assert.AreEqual(branch == "replacement" ? 1 : 0, CouncilMarks.CountOn(current, "护盾标志"));
                }
                else
                {
                    Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone);
                    Assert.AreEqual(branch == "offSeat" ? CardZone.AreaZone : CardZone.CoreZone, current.CurrentZone);
                    if (branch == "offSeat") Assert.AreEqual(first, current.ZoneDetailId);
                    Assert.AreEqual(0, CouncilMarks.CountOn(current, "护盾标志"));
                }
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsTrue(game.ZoneManager.HasCoreArea(1));
                Assert.AreEqual(2, game.ZoneManager.GetCoreRestMarks(1));
                Assert.AreEqual(manaAtSettlement, game.PlayerManager.GetAvailableMana(1), "效果放置不收打出或休整费用");
            }
        }

        [Scenario("SCN-BQ053-PUBLIC-AUTHORITATIVE-COVERT-REJECTION-AND-GUARD-ONE")]
        public void TestBQ053_公开真实拒绝派遣暗藏_正常打出具有护卫一()
        {
            var (game, _, _, first, router) = PrepareCoreRecast(0, 10, 0);
            var keeper = GivePlayerCard(game, "BQ", "BQ053_laokanshou");
            foreach (var requirement in keeper.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < requirement.Amount; i++) JzWmFixture.Asset(game, 1, requirement.Color);
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.TurnManager.DeployCovert(1, keeper.UID, first));
            Assert.AreEqual(CardZone.Hand, keeper.CurrentZone);
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(router.PlayCard(1, keeper.UID, first, null, out string reason), reason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, keeper.CurrentZone);
            Assert.AreEqual(1, keeper.GetAttribute("护卫"));
            var other = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"));
            Assert.IsTrue(game.CombatManager.GuardNeeds(new() { keeper, other }).SequenceEqual(new[] { 1, 0 }));
        }

        [Scenario("SCN-BQ056-TRUE-CORE-ENTRY-LOCKS-AND-CURBS")]
        [Scenario("SCN-BQ056-LOCAL-ENEMY-LOCKED-CHARACTER-OR-COVERT-GRANTS-WHITE-EYE")]
        [Scenario("SCN-BQ056-SELF-IS-LEGAL-LOCK-TARGET")]
        public void TestBQ056_只有实际核心进场才锁定并遏制_只算本地敌方锁定角色或暗藏()
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 18, 0);
            var detective = GivePlayerCard(game, "BQ", "BQ056_bianyijingtan");
            foreach (var requirement in detective.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < requirement.Amount; i++) JzWmFixture.Asset(game, 1, requirement.Color);
            Assert.IsTrue(router.PlayCard(1, detective.UID, first, null, out string reason), reason);
            JzWmFixture.Settle(game);
            var localEnemy = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2);
            var distantEnemy = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2, 1);
            var decoy = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ045_zhuizongzhehekate"));
            Assert.AreEqual(core.PlayerTemplate.SubCardName, decoy.PlayerTemplate.SubCardName);
            Assert.IsTrue(game.StackManager.IsEmpty, "另一张同副名卡进场不触发");
            game.CardManager.AddCounter(decoy, "锁定标志", 1);
            game.CardManager.AddCounter(distantEnemy, "锁定标志", 1);
            Assert.IsFalse(detective.HasIcon("白眼"));

            localEnemy.SetCovert(true);
            game.AreaManager.AddPowerMark(first, 2, 1);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            var pick = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, pick?.RequestKind);
            Assert.IsTrue(pick.OptionUids.Contains(localEnemy.UID));
            Assert.IsTrue(pick.OptionUids.Contains(distantEnemy.UID));
            Assert.IsTrue(pick.OptionUids.Contains(detective.UID), "便衣警探自身是合法目标");
            gateway.AnswerAt(0, localEnemy.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, CouncilMarks.CountOn(localEnemy, "锁定标志"));
            Assert.IsTrue(detective.HasIcon("白眼"));
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(first, 2));

            game.CardManager.RemoveCounter(localEnemy, "锁定标志");
            Assert.IsFalse(detective.HasIcon("白眼"));
            Assert.IsTrue(game.CardManager.RevealCard(localEnemy));
            game.CardManager.AddCounter(localEnemy, "锁定标志", 1);
            Assert.IsTrue(detective.HasIcon("白眼"), "锁定的正面敌方角色同样生效");
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, JzWmFixture.Area(game, 1)));
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.IsTrue(game.StackManager.IsEmpty, "本已在场的核心移动不触发进场");
        }

        [Scenario("SCN-BQ058-REAL-TASK-SEARCH-REVEAL-HAND-AND-SHUFFLE")]
        [Scenario("SCN-BQ058-ONLY-REGISTERED-CORE-AURA-AND-WIN-RETURN-REPLACEMENT")]
        public void TestBQ058_检索只展示任务并入手_核心独享图标机动_赢区可移至相邻并避开回底()
        {
            var (game, gateway, core, first, router) = PrepareCoreRecast(0, 23, 0);
            string second = JzWmFixture.Area(game, 1);
            Assert.IsTrue(game.CardManager.MoveCardToArea(core, first));
            var decoy = JzWmFixture.Field(game, JzWmFixture.Load("BQ", "BQ045_zhuizongzhehekate"), 1, 1);
            var task = GivePlayerCard(game, "BH", "BH058_huangjiaojiayouzhan");
            game.TurnManager.ReturnCardToDeck(task, 1, true);
            var squad = GivePlayerCard(game, "BQ", "BQ058_kongzhixiaozu");
            foreach (var requirement in squad.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < requirement.Amount; i++) JzWmFixture.Asset(game, 1, requirement.Color);
            int eye = Script.Manager.IconCountRule.CountOnCard(core, "黑眼");
            int blade = Script.Manager.IconCountRule.CountOnCard(core, "黑刀");
            int decoyEye = Script.Manager.IconCountRule.CountOnCard(decoy, "黑眼");
            Assert.IsTrue(router.PlayCard(1, squad.UID, second, null, out string reason), reason);
            JzWmFixture.Settle(game);
            var search = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, search?.RequestKind);
            Assert.IsTrue(search.OptionUids.SequenceEqual(new[] { task.UID }));
            var deckBefore = game.TurnManager.GetDeckOf(1).Where(card => card != task).Select(card => card.UID).ToArray();
            gateway.AnswerAt(0, task.UID);
            Assert.AreEqual(CardZone.Hand, task.CurrentZone);
            Assert.IsTrue(game.BuildSnapshotFor(2).RevealLog.Any(reveal => reveal.Card?.Uid == task.UID));
            Assert.IsFalse(deckBefore.SequenceEqual(game.TurnManager.GetDeckOf(1).Select(card => card.UID)));
            Assert.AreEqual(eye + 1, Script.Manager.IconCountRule.CountOnCard(core, "黑眼"));
            Assert.AreEqual(blade + 1, Script.Manager.IconCountRule.CountOnCard(core, "黑刀"));
            Assert.IsTrue(core.HasActiveKeyword("机动"));
            Assert.AreEqual(decoyEye, Script.Manager.IconCountRule.CountOnCard(decoy, "黑眼"));
            Assert.IsFalse(decoy.HasActiveKeyword("机动"));

            game.AreaManager.RequestAreaWin(first, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Assert.IsTrue(game.StackManager.Entries.Any(entry =>
                entry.EffectDataEffect?.EffectId == "BQ058_2_WinAreaCanMoveCoreInsteadOfDeckBottom"));
            Assert.AreEqual("TK011_4_WinAreaGainRenown", game.StackManager.Entries.Last().EffectDataEffect?.EffectId);
            JzWmFixture.Invoke(game, "ResolveStackTop");
            Assert.AreEqual("BQ058_2_WinAreaCanMoveCoreInsteadOfDeckBottom",
                game.StackManager.Entries.Last().EffectDataEffect?.EffectId);
            JzWmFixture.Invoke(game, "ResolveStackTop");
            var nearby = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, nearby?.RequestKind);
            Assert.IsTrue(nearby.OptionUids.SequenceEqual(new[] { second }));
            Assert.AreEqual(first, core.ZoneDetailId);
            gateway.AnswerAt(0, second);
            Assert.AreEqual(second, core.ZoneDetailId);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, core.CurrentZone, "区域赢取后核心已不在归位池");
            Assert.AreEqual(CardZone.AreaZone, squad.CurrentZone);

            var areaReward = gateway.PendingRequestAt(0);
            if (areaReward?.OptionUids.Contains(EffectEngine.DirectAskNoUid) == true)
                gateway.AnswerAt(0, EffectEngine.DirectAskNoUid);
            Assert.AreEqual(0, gateway.PendingCount, "处理赢取地区自己的奖励窗口后再进入对抗前步骤");
            string replacement = JzWmFixture.Area(game, 0);
            Assert.AreNotEqual(first, replacement);
            JzWmFixture.Invoke(game, "DoPreCombat");
            Assert.AreEqual(1, gateway.PendingCount);
            Assert.AreEqual(core.UID, gateway.PendingRequestAt(0)?.SourceUid);
            Assert.IsTrue(gateway.PendingRequestAt(0).OptionUids.Contains(replacement));
            gateway.AnswerAt(0, replacement);
            JzWmFixture.Settle(game);
            Assert.AreEqual(replacement, core.ZoneDetailId, "同一核心实走对抗前机动");
            game.ZoneManager.MoveToHand(squad, 1);
            Assert.AreEqual(eye, Script.Manager.IconCountRule.CountOnCard(core, "黑眼"));
            Assert.AreEqual(blade, Script.Manager.IconCountRule.CountOnCard(core, "黑刀"));
            Assert.IsFalse(core.HasActiveKeyword("机动"));
            JzWmFixture.Invoke(game, "DoPreCombat");
            Assert.AreEqual(0, gateway.PendingCount);
        }

        [Scenario("SCN-BQ047-R05-DESTROY-AREA-EACH-SEAT-SELECTS-ONE-SACRIFICE-BATCH")]
        [Scenario("SCN-BQ047-FAMOUS-FROM-HAND-AND-PRINTED-KILL-ONE")]
        public void TestBQ047_毁灭进场地区_只在末日钟下一席一窗四资产同时牺牲_杀伤和传闻生效()
        {
            foreach (bool clock in new[] { false, true })
            {
                var (game, gateway, _, first, router) = PrepareCoreRecast(0, 18, 0);
                if (clock)
                {
                    var doom = CardTemplateLookup.LoadCouncilByPath("res://Cards/Data/CouncilCards/JZ/MSJZ03_morizhong.tres");
                    Assert.IsTrue(game.EffectEngine.ReplaceCouncil(1, doom));
                }
                var demon = GivePlayerCard(game, "BQ", "BQ047_mieshimo");
                foreach (var loyalty in demon.PlayerTemplate.ColorLoyaltyRequirements)
                    for (int i = 0; i < loyalty.Amount; i++) JzWmFixture.Asset(game, 1, loyalty.Color);
                var otherAssets = new[] {
                    JzWmFixture.Asset(game, 2, CardColor.Red), JzWmFixture.Asset(game, 2, CardColor.Red),
                };
                for (int i = 0; i < 3; i++) JzWmFixture.Asset(game, 1, CardColor.Red);
                var leadingAssets = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).ToArray();
                Assert.AreEqual(5, leadingAssets.Length);
                Assert.IsTrue(router.PlayCard(1, demon.UID, first, null, out string reason), reason);
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, game.AreaManager.GetDestroyMarkCount(first));
                Assert.AreEqual(1, demon.GetAttribute("杀伤"));
                if (!clock)
                {
                    Assert.AreEqual(0, gateway.PendingCount);
                    Assert.IsTrue(leadingAssets.All(card => card.CurrentZone == CardZone.AssetZone));

                    var rumored = GivePlayerCard(game, "BQ", "BQ047_mieshimo");
                    game.TurnManager.DiscardCards(1, new[] { rumored }, 1, causePlayerId: 2, byEffect: true);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
                    gateway.AnswerAt(0, demon.UID);
                    JzWmFixture.Settle(game);
                    Assert.AreEqual(CardZone.SealedZone, rumored.CurrentZone);
                    Assert.AreEqual(demon, rumored.SealedBy);
                    continue;
                }
                var firstChoice = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCards, firstChoice?.RequestKind);
                Assert.AreEqual(1, firstChoice.PlayerId);
                Assert.AreEqual(4, firstChoice.NumberMin);
                Assert.AreEqual(4, firstChoice.NumberMax);
                Assert.IsTrue(leadingAssets.All(card => card.CurrentZone == CardZone.AssetZone));

                var sacrificed = leadingAssets.Skip(1).ToArray();
                int movesInSharedBatch = 0;
                game.ZoneManager.OnCardMoved += (card, zone, _, _) =>
                {
                    if (zone == CardZone.Graveyard && sacrificed.Contains(card) && game.CardManager.IsDeathBatchOpen)
                        movesInSharedBatch++;
                };
                gateway.AnswerManyAt(0, sacrificed.Select(card => card.UID).ToArray());
                Assert.AreEqual(4, movesInSharedBatch);
                Assert.IsTrue(sacrificed.All(card => card.CurrentZone == CardZone.Graveyard));
                Assert.AreEqual(CardZone.AssetZone, leadingAssets[0].CurrentZone);
                var otherChoice = gateway.PendingRequestAt(0);
                Assert.AreEqual(2, otherChoice?.PlayerId);
                Assert.AreEqual(2, otherChoice.NumberMin);
                Assert.AreEqual(2, otherChoice.NumberMax);
                Assert.IsTrue(otherAssets.All(card => card.CurrentZone == CardZone.AssetZone));
                gateway.AnswerManyAt(0, otherAssets.Select(card => card.UID).ToArray());
                Assert.IsTrue(otherAssets.All(card => card.CurrentZone == CardZone.Graveyard));
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        [Scenario("SCN-BQ117-OPTIONALLY-TAP-REAL-RESEARCH-AND-GENERATE-EXACT-ZOMBIES")]
        [Scenario("SCN-BQ117-REAL-TASK-WIN-COUNTS-ONLY-FRIENDLY-FACEUP-UNDEAD-AT-LOCKED-AREA")]
        public void TestBQ117_真实进场按实际横置研究数生成行尸_赢取按选区本方不死数放势力()
        {
            var (game, gateway, _, first, router) = PrepareCoreRecast(0, 18, 0);
            string second = JzWmFixture.Area(game, 1);
            var researchA = AttachResearch(1, "BQ075_binglihuayanshi", first);
            var researchB = AttachResearch(1, "BQ091_feiqishourongsuo", second);
            var alreadyTapped = AttachResearch(1, "BQ094_feigemabianliangshiyanshi", first);
            alreadyTapped.SetTapped(true);
            var opposingResearch = AttachResearch(2, "BQ075_binglihuayanshi", second);
            var town = GivePlayerCard(game, "BQ", "BQ117_shikongdexiaozhen");
            foreach (var requirement in town.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < requirement.Amount; i++) JzWmFixture.Asset(game, 1, requirement.Color);
            Assert.IsTrue(router.PlayCard(1, town.UID, null, null, out string reason), reason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, second);
            JzWmFixture.Settle(game);
            var tap = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCards, tap?.RequestKind);
            Assert.AreEqual(0, tap.NumberMin);
            Assert.AreEqual(2, tap.NumberMax);
            Assert.IsTrue(tap.OptionUids.ToHashSet().SetEquals(new[] { researchA.UID, researchB.UID }));
            Assert.IsFalse(researchA.IsTapped || researchB.IsTapped);
            gateway.AnswerManyAt(0, researchB.UID, researchA.UID);
            Assert.IsTrue(researchA.IsTapped && researchB.IsTapped);
            Assert.IsFalse(opposingResearch.IsTapped);
            var zombies = game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1)
                .Where(card => card.PlayerTemplate?.UID == "TK001_xingshi").ToArray();
            Assert.AreEqual(2, zombies.Length);
            Assert.IsTrue(zombies.All(card => card.ZoneDetailId == second));

            var undead = JzWmFixture.Load("XQ", "XQ035_baigupuren");
            JzWmFixture.Field(game, undead);
            JzWmFixture.Field(game, undead, 2, 1);
            var covertUndead = JzWmFixture.Field(game, undead, 1, 1);
            covertUndead.SetCovert(true);
            game.AreaManager.AddPowerMark(town.UID, 1, 2);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            Assert.IsTrue(game.StackManager.IsEmpty);
            game.AreaManager.AddPowerMark(town.UID, 1, 1);
            game.AreaManager.TryStartAreaWin(game.StackManager);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.ScoreZone, town.CurrentZone);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
            Assert.IsFalse(gateway.PendingRequestAt(0).OptionUids.Contains(town.UID));
            gateway.AnswerAt(0, second);
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(second, 1));
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(first, 1));

            researchA.SetTapped(false);
            researchB.SetTapped(false);
            var anotherTown = GivePlayerCard(game, "BQ", "BQ117_shikongdexiaozhen");
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(router.PlayCard(1, anotherTown.UID, null, null, out reason), reason);
            JzWmFixture.Settle(game);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerAt(0, second);
            JzWmFixture.Settle(game);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCards, gateway.PendingRequestAt(0)?.RequestKind);
            gateway.AnswerManyAt(0);
            Assert.IsFalse(researchA.IsTapped || researchB.IsTapped);
            Assert.AreEqual(2, game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1)
                .Count(card => card.PlayerTemplate?.UID == "TK001_xingshi"));
            Assert.AreEqual(0, gateway.PendingCount);

            Script.Game.Entities.CardInstance AttachResearch(int player, string key, string area)
            {
                var item = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", key), player);
                game.ZoneManager.AttachAndRegister(item, null, area);
                Assert.AreEqual(CardZone.AttachedZone, item.CurrentZone);
                return item;
            }
        }

        [Scenario("SCN-MSBQ01-ROOM-BLUE-GREEN-NEUTRAL-AND-SAME-NAME-BLOOD")]
        [Scenario("SCN-MSBQ03-ROOM-BLACK-WHITE-NEUTRAL-AND-SAME-NAME-CORPSE")]
        public void TestMSBQ01与03_正式房间接受限定颜色与同名例外_拒绝额外派系及普通超份()
        {
            var validator = new GameDeckValidator();
            foreach (bool blood in new[] { true, false })
            {
                string council = blood ? "MSBQ01_longzhihuanyan" : "MSBQ03_shengjiachongyaoye";
                var deck = new DeckList { DeckName = council };
                deck.Councils.Add(new DeckList.DeckEntry
                {
                    TemplatePath = $"res://Cards/Data/CouncilCards/BQ/{council}.tres",
                    Copies = 1,
                });
                var ordinary = Add(blood ? "BQ/BQ019_chaoyuejixian" : "BQ/BQ075_binglihuayanshi", 1);
                if (blood)
                {
                    Add("BQ/BQ040_xianxue", 3);
                    Add("XQ/XQ014_xianxue", 3);
                }
                else
                {
                    Add("XQ/XQ046_wumingshiti", 6);
                    Add("BQ/BQ077_jinhaishirenyu", 1);
                }
                int fillerCount = 50 - deck.Cards.Sum(entry => entry.Copies);
                var filler = Add("JC/JC125_wuzhiluren", fillerCount);
                Assert.IsTrue(Validate(out string reason), reason);
                var colors = deck.Cards.SelectMany(entry =>
                    Godot.GD.Load<Script.Data.Cards.PlayerCardData>(entry.TemplatePath).Colors).Distinct();
                var allowed = blood
                    ? new[] { CardColor.Brown, CardColor.Green, CardColor.Blue }
                    : new[] { CardColor.Brown, CardColor.White, CardColor.Black };
                Assert.IsTrue(colors.OrderBy(color => color).SequenceEqual(allowed),
                    "房间合法样本须覆盖此秘社的全部准许派系");

                filler.Copies--;
                var otherColor = Add("BQ/BQ056_bianyijingtan", 1);
                Assert.IsFalse(Validate(out reason));
                Assert.IsTrue(reason?.Contains("不符合秘社") == true && reason.Contains("只能包含"), reason);
                deck.Cards.Remove(otherColor);
                filler.Copies = fillerCount;

                ordinary.Copies = 4;
                filler.Copies -= 3;
                Assert.IsFalse(Validate(out reason));
                Assert.IsTrue(reason?.Contains("同名") == true, reason);

                DeckList.DeckEntry Add(string path, int count)
                {
                    var entry = new DeckList.DeckEntry
                    {
                        TemplatePath = $"res://Cards/Data/PlayerCards/{path}.tres",
                        Copies = count,
                    };
                    deck.Cards.Add(entry);
                    return entry;
                }

                bool Validate(out string explanation)
                    => validator.Validate(DeckListLoader.ToJsonText(deck), null, out _, out _, out _, out explanation);
            }
        }

        private static Script.Game.Entities.CardInstance GivePlayerCard(GameInitializer game, string pack, string key)
        {
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Load(pack, key), 1);
            game.ZoneManager.MoveToHand(card, 1);
            return card;
        }

        internal static void CheckCommandSwap()
        {
            foreach (var (original, replacement, mode, expected) in new[]
            {
                (ProsperityCorePath, "", 0, 0), (ProsperityCorePath, "", 2, 1),
                (ProsperityCorePath, "BQ046", 2, 0), (CorePath, "BQ043", 2, 1)
            })
            {
                var (g, gateway, core, _, router) = PrepareCoreRecast(0, 8, 0, original);
                var command = PlayCoreCommandMode(g, gateway, router, mode);
                BtFixture.AssertStacked(g, command);
                if (replacement.Length > 0)
                    Assert.IsTrue(g.ZoneManager.ReplaceCoreCharacter(1, core, core.VersionId,
                        ChoiceSpecTextSource.LoadByCardId(replacement)));
                JzWmFixture.Settle(g);
                if (replacement == "BQ046")
                {
                    var predict = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.Prediction, predict?.RequestKind);
                    gateway.AnswerManyAt(0, predict.OptionUids.First());
                }
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.AreEqual(CardZone.Graveyard, command.CurrentZone);
                var tokens = g.ZoneManager.GetZoneCards(CardZone.AreaZone, 1)
                    .Where(c => c.PlayerTemplate?.UID == "TK010_chushou").ToList();
                Assert.AreEqual(expected, tokens.Count, replacement + " 结算时核心");
                Assert.IsTrue(tokens.All(t => t.OwnerId == 1 && g.AreaManager.GetOrderedAreaUids().Contains(t.ZoneDetailId)));
                Assert.AreEqual(0, g.ZoneManager.GetZoneCards(CardZone.AreaZone, 2)
                    .Count(c => c.PlayerTemplate?.UID == "TK010_chushou"));
            }
        }

        private static Script.Game.Entities.CardInstance PlayCoreCommandMode(GameInitializer game, PendingGateway gateway,
            GodotIntentRouter router, int mode, string cardKey = "BQ048_weigeyapo")
        {
            gateway.SuspendEffectMode = true;
            var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", cardKey), 1);
            foreach (var rule in spell.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < rule.Amount; i++) JzWmFixture.Asset(game, 1, rule.Color);
            game.ZoneManager.MoveToHand(spell, 1);
            Assert.IsTrue(router.PlayCard(1, spell.UID, null, null, out string reason), reason);
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, request?.RequestKind);
            Assert.AreEqual(3, request.OptionLabels.Count);
            gateway.AnswerModeAt(0, mode);
            return spell;
        }

        private static (GameInitializer Game, PendingGateway Gateway, Script.Game.Entities.CardInstance Core, string Area,
            GodotIntentRouter Router) PrepareCoreRecast(int rest, int mana, int renown, string corePath = CorePath)
        {
            var game = StartCoreGame(corePath);
            var core = game.ZoneManager.GetCoreCharacter(1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendNumberInput = true });
            string area = JzWmFixture.Area(game);
            for (int i = 0; i < rest; i++)
            {
                Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));
                Assert.IsTrue(game.CardManager.DestroyInstance(core, 2));
                gateway.AnswerAt(0, global::TurnManager.ReturnCoreUid);
            }
            Assert.AreEqual(rest, game.ZoneManager.GetCoreRestMarks(1));
            game.TurnManager.FirstPlayerId = 1;
            game.PlayerManager.SetFirstPlayer(1);
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            JzWmFixture.Asset(game, 1, core.PlayerTemplate.ColorLoyaltyRequirements[0].Color);
            game.PlayerManager.GrantTemporaryMana(1, mana - 1);
            if (renown > 0)
                game.CardManager.AddCounter(CouncilMarks.GetCouncil(game.ZoneManager, 1), EffectEngine.RenownMarker, renown);
            return (game, gateway, core, area, new GodotIntentRouter(game.PlayerActionService, game.CardManager));
        }

        private static GameInitializer StartCoreGame(string corePath = CorePath)
        {
            var deck = ShoggothDeck();
            deck.CoreCharacterPath = corePath;
            var game = new GameInitializer { DebugSeed = 20261208, P1DeckOverride = deck };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        internal static DeckList ShoggothDeck()
        {
            var deck = new DeckList { DeckName = "修格斯核心构筑", CoreCharacterPath = CorePath };
            deck.Councils.Add(new DeckList.DeckEntry { TemplatePath = CouncilPath, Copies = 1 });
            deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = CivilianPath, Copies = 38 });
            foreach (var uid in new[] { "BQ048_weigeyapo", "BQ049_tunshimanyan", "BQ062_xinxiguanzhu", "BQ064_tiquyangben" })
                deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = $"res://Cards/Data/PlayerCards/BQ/{uid}.tres", Copies = 3 });
            return deck;
        }

        [Scenario("SCN-BOT-SHOGGOTH-CORE-AND-TASK-PLAY")]
        public void TestBOT_修格斯房间依权威名单重打核心并裸打任务牌()
        {
            var validator = new GameDeckValidator();
            Assert.IsTrue(validator.Validate(DeckListLoader.ToJsonText(ShoggothDeck()), null, out var validated,
                out _, out _, out string error), error);
            var room = new RoomSession { RoomId = "bot-shoggoth-core-task" };
            room.Seat(1).Deck = validated;
            room.Seat(2).Deck = DeckListLoader.Load("res://Decks/default_deck.json");
            var factory = new ServerMatchFactory(null, new LoopbackTransport()) { MatchSeed = 20261208 };
            var host = (MatchHost)factory.Create(room);
            try
            {
                var game = host.Game;
                var router = new GodotIntentRouter(game.PlayerActionService, game.CardManager);
                var core = game.ZoneManager.GetCoreCharacter(1);
                string initialArea = JzWmFixture.Area(game);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendNumberInput = true });
                Assert.IsTrue(game.CardManager.MoveCardToArea(core, initialArea));
                Assert.IsTrue(game.CardManager.DestroyInstance(core, 2));
                gateway.AnswerAt(0, global::TurnManager.ReturnCoreUid);
                Assert.AreEqual(1, game.ZoneManager.GetCoreRestMarks(1));
                game.TurnManager.FirstPlayerId = 1;
                game.PlayerManager.SetFirstPlayer(1);
                game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
                game.TurnManager.PriorityPlayerId = 1;
                JzWmFixture.Asset(game, 1, core.PlayerTemplate.ColorLoyaltyRequirements[0].Color);
                game.PlayerManager.GrantTemporaryMana(1, 6);
                game.CardManager.AddCounter(CouncilMarks.GetCouncil(game.ZoneManager, 1), EffectEngine.RenownMarker, 1);
                foreach (var card in game.TurnManager.GetHandOf(1).ToArray())
                    game.ZoneManager.MoveToGraveyard(card, 1);
                var task = BtFixture.Hand(game, "BH058_huangjiaojiayouzhan");

                BotBrain.PlannedAction? Plan(GameSnapshot snap, params string[] excluded) => BotBrain.DecideAction(
                    snap, 1, uid => game.CardManager.GetInstance(uid)?.PlayerTemplate?.Cost, excluded,
                    uid => (int)(game.CardManager.GetInstance(uid)?.PlayerTemplate?.CategoryFlag ?? CardCategory.None),
                    playTargetOf: uid => BotPlayProfile.Describe(game.CardManager.GetInstance(uid)?.PlayerTemplate));

                var before = game.BuildSnapshotFor(1);
                Assert.IsTrue(before.View.CorePlayUids.Contains(core.UID));
                Assert.IsFalse(game.BuildSnapshotFor(2).View.CorePlayUids.Contains(core.UID));
                var firstPlan = Plan(before);
                Assert.AreEqual(PlayerIntent.Kind.PlayCard, firstPlan?.Kind);
                Assert.AreEqual(core.UID, firstPlan.Value.Args[0]);
                var fallback = Plan(before, firstPlan.Value.Key);
                Assert.AreEqual(PlayerIntent.Kind.PlayCard, fallback?.Kind);
                Assert.AreEqual(core.UID, fallback.Value.Args[0]);
                Assert.AreNotEqual(firstPlan.Value.Args[1], fallback.Value.Args[1]);
                before.Stack.Add(new StackEntrySnap());
                Assert.IsFalse(Plan(before)?.Kind == PlayerIntent.Kind.PlayCard);

                string coreArea = fallback.Value.Args[1];
                Assert.IsTrue(router.PlayCard(1, fallback.Value.Args[0], coreArea, null, out error), error);
                var price = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.NumberInput, price?.RequestKind);
                var reply = BotBrain.DecideChoice(price, game.BuildSnapshotFor(1), 1);
                Assert.IsFalse(reply.Cancelled);
                Assert.AreEqual(price.NumberDefault, reply.SelectedAmounts.Single());
                gateway.AnswerAmountAt(0, reply.SelectedAmounts.Single());
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.AreaZone, core.CurrentZone);
                Assert.AreEqual(coreArea, core.ZoneDetailId);

                game.TurnManager.PriorityPlayerId = 1;
                var taskPlan = Plan(game.BuildSnapshotFor(1));
                Assert.AreEqual(PlayerIntent.Kind.PlayCard, taskPlan?.Kind);
                Assert.AreEqual(task.UID, taskPlan.Value.Args.Single());
                Assert.IsTrue(router.PlayCard(1, taskPlan.Value.Args[0], null, null, out error), error);
                JzWmFixture.Settle(game);
                Assert.AreEqual(task, game.AreaManager.GetOrderedAreaInstances().Last());
                game.AreaManager.AddPowerMark(task.UID, 1, 3);
                game.AreaManager.TryStartAreaWin(game.StackManager);
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.ScoreZone, task.CurrentZone);
                Assert.AreEqual(1, game.AreaManager.GetTaskAreaWinCount(1));
                Assert.AreEqual(0, gateway.PendingCount);
            }
            finally
            {
                factory.Destroy(room);
            }
        }
    }
}
