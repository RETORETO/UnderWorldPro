using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Manager;

namespace Script.Tests
{
    public sealed class JcCouncilAdmissionTests : TestRunner
    {
        private static PlayerCardData Card(string id) => ChoiceSpecTextSource.LoadByCardId(id);
        private static CouncilCardData Council(int n) => ChoiceSpecTextSource.LoadCouncilByCardId($"MSJC{n:D3}");

        // 按卡文顺序固定阵营及组织样本，不从待验证的限制或检索串反推。
        private static readonly string[] Common =
            { "JC001", "JC014", "JC028", "JC042", "JC056", "JC070", "JC084", "JC098" };
        private static readonly string[] Unique =
            { "JC010", "JC023", "JC037", "JC051", "JC066", "JC080", "JC094", "JC108" };

        private static void Check(CouncilCardData c, bool legal, List<PlayerCardData> deck, string label)
        {
            Assert.AreEqual(legal, c.ValidateDeck(deck), c.UID + " " + label);
            Assert.AreEqual(legal, c.ValidateDeckDetailed(deck).Count == 0, c.UID + " 房间详情 " + label);
        }

        [Scenario("SCN-MSJC001-DECK")]
        [Scenario("SCN-MSJC002-DECK")]
        [Scenario("SCN-MSJC003-DECK")]
        [Scenario("SCN-MSJC004-DECK")]
        [Scenario("SCN-MSJC005-DECK")]
        [Scenario("SCN-MSJC006-DECK")]
        [Scenario("SCN-MSJC007-DECK")]
        [Scenario("SCN-MSJC008-DECK")]
        [Scenario("SCN-MSJC009-DECK")]
        public void Test基础秘社构筑_同色二十四和二十五及无派系限制()
        {
            // 单测秘社限制。全局同名份数、总张数由卡组加载器另验。
            for (int i = 0; i < 8; i++)
            {
                var council = Council(i + 1);
                var deck = Enumerable.Repeat(Card(Common[i]), 24).ToList();
                deck.Add(Card(Common[(i + 1) % 8]));
                deck.Add(Card("JC125"));
                Check(council, false, deck, "24 张同色，异色和中立均不凑数");
                deck.Add(Card(Unique[i]));
                Check(council, true, deck, "25 张同色");
            }
            var free = Council(9);
            Check(free, true, Common.Select(Card).ToList(), "八派混编");
            Check(free, true, Enumerable.Repeat(Card("JC125"), 30).ToList(), "纯中立");
        }

        [Scenario("SCN-MSJC010-DECK")]
        [Scenario("SCN-MSJC011-DECK")]
        [Scenario("SCN-MSJC012-DECK")]
        [Scenario("SCN-MSJC014-DECK")]
        [Scenario("SCN-MSJC016-DECK")]
        [Scenario("SCN-MSJC017-DECK")]
        public void Test进阶秘社构筑_本色中立和例外条件()
        {
            void Verify(int n, string own, string[] allowed, params string[] banned)
            {
                var c = Council(n);
                var deck = new List<PlayerCardData> { Card(own), Card("JC125") };
                Check(c, true, deck, "本色和中立");
                deck.AddRange(allowed.Select(Card));
                Check(c, true, deck, string.Join(" ", allowed));
                foreach (var id in banned)
                    Check(c, false, deck.Append(Card(id)).ToList(), id);
            }
            Verify(10, "JC001", new[] { "JC071", "JC074" }, "JC070", "JC014"); // 星空角色、事务
            Verify(11, "JC017", new[] { "JC042" }, "JC059", "JC046"); // 只有白刀的人类、黑刀非人
            Verify(12, "JC030", new[] { "LC004", "JC086" }, "JC042"); // 吸血鬼、奴仆分别成立
            Verify(14, "JC060", new[] { "JC014", "JC091" }, "JC042"); // 魔法领域为 -1
            Verify(16, "JC084", new[] { "JC031", "JC044" }, "JC042", "JC014");
            Verify(17, "JC098", new[] { "JC077", "WM051" }, "JC014"); // 灵体角色、梦境事务
        }

        [Scenario("SCN-MSJC013-DECK")]
        [Scenario("SCN-MSJC015-DECK")]
        public void Test计时者及隐士构筑_外色十二与十三()
        {
            foreach (int n in new[] { 13, 15 })
            {
                var c = Council(n);
                var deck = Enumerable.Repeat(Card("JC014"), 11).ToList();
                deck.Add(Card(n == 13 ? "JC042" : "JC070"));
                deck.Add(Card("JC125"));
                deck.Add(Card("JC001"));
                Check(c, true, deck, "12 张外色，另含本色和中立");
                deck.Add(Card("JC028"));
                Check(c, false, deck, "不同外色合计 13");
            }
        }

        private static CardInstance Install(GameInitializer g, int n)
        {
            var template = Council(n);
            Assert.IsTrue(g.EffectEngine.ReplaceCouncil(1, template), template.UID);
            var council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            Assert.AreEqual(template.UID, council.CouncilTemplate.UID);
            g.PlayerManager.SetFirstPlayer(1);
            return council;
        }

        private static CardInstance Top(GameInitializer g, string cardId)
        {
            var card = g.CardManager.CreateCardInstance(Card(cardId), 1);
            card.CurrentZone = CardZone.Deck;
            g.DeckManager.GetDeckPlayer1().Insert(0, card);
            return card;
        }

        private static void Pay(GameInitializer g, CardInstance c, int option, int cost,
            CardInstance target = null, string area = null)
        {
            var ability = c.CouncilTemplate.ActivationOptions[option].EffectDataList[0];
            int before = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(c, ability, target, -1, null, area), ability.EffectId);
            BtFixture.AssertStacked(g, c);
            Assert.IsTrue(c.IsTapped, ability.EffectId);
            Assert.AreEqual(before - cost, g.PlayerManager.GetAvailableMana(1), ability.EffectId);
        }

        [Scenario("SCN-MSJC001-ACT")]
        [Scenario("SCN-MSJC002-ACT")]
        [Scenario("SCN-MSJC003-ACT")]
        [Scenario("SCN-MSJC004-ACT")]
        [Scenario("SCN-MSJC005-ACT")]
        [Scenario("SCN-MSJC006-ACT")]
        [Scenario("SCN-MSJC007-ACT")]
        [Scenario("SCN-MSJC008-ACT")]
        [Scenario("SCN-MSJC009-ACT")]
        public void Test先手标志_有标志抓一张丢失标志不抓()
        {
            for (int n = 1; n <= 9; n++)
            {
                var g = BtFixture.Game();
                var c = Install(g, n);
                int initial = g.CardManager.GetHandCardsByOwner(1).Count;
                var top = Top(g, "JC125");
                Pay(g, c, 0, 3);
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.Hand, top.CurrentZone, c.CouncilTemplate.UID);
                Assert.AreEqual(initial + 1, g.CardManager.GetHandCardsByOwner(1).Count);

                c.SetTapped(false);
                BtFixture.Action(g);
                var next = Top(g, "JC125");
                Pay(g, c, 0, 3);
                g.PlayerManager.SetFirstPlayer(2);
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.Deck, next.CurrentZone, c.CouncilTemplate.UID);
                Assert.AreEqual(initial + 1, g.CardManager.GetHandCardsByOwner(1).Count);
            }
        }

        [Scenario("SCN-MSJC001-ACT")]
        [Scenario("SCN-MSJC002-ACT")]
        [Scenario("SCN-MSJC003-ACT")]
        [Scenario("SCN-MSJC004-ACT")]
        [Scenario("SCN-MSJC005-ACT")]
        [Scenario("SCN-MSJC006-ACT")]
        [Scenario("SCN-MSJC007-ACT")]
        [Scenario("SCN-MSJC008-ACT")]
        public void Test组织检索_只取同组织独有牌并拒绝第二次()
        {
            for (int i = 0; i < 8; i++)
            {
                var g = BtFixture.Game();
                var c = Install(g, i + 1);
                var ability = c.CouncilTemplate.ActivationOptions[1].EffectDataList[0];
                var hit = Top(g, Unique[i]);
                var foreign = Top(g, Unique[(i + 1) % 8]);
                var common = Top(g, Common[i]);
                int initial = g.CardManager.GetHandCardsByOwner(1).Count;
                Pay(g, c, 1, 4);
                Assert.AreEqual(1, c.GetAbilityUsesThisGame(ability.EffectId));
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.Hand, hit.CurrentZone, ability.EffectId);
                Assert.AreEqual(CardZone.Deck, common.CurrentZone);
                Assert.AreEqual(CardZone.Deck, foreign.CurrentZone);
                Assert.AreEqual(initial + 1, g.CardManager.GetHandCardsByOwner(1).Count);
                c.SetTapped(false);
                BtFixture.Action(g);
                Top(g, Unique[i]); // 再给合法检索对象，并确保有 4 费
                int before = g.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(before >= 4);
                Assert.IsFalse(g.EffectEngine.ActivateAbility(c, ability, null), ability.EffectId);
                Assert.AreEqual(1, c.GetAbilityUsesThisGame(ability.EffectId));
                Assert.AreEqual(before, g.PlayerManager.GetAvailableMana(1));
                Assert.IsFalse(c.IsTapped);
                Assert.IsTrue(g.StackManager.IsEmpty);
            }
        }

        [Scenario("SCN-MSJC010-ACT")]
        public void Test貘组_封印星领域手牌后抓一张()
        {
            var g = BtFixture.Game();
            var c = Install(g, 10);
            foreach (var old in g.CardManager.GetHandCardsByOwner(1).ToList())
                g.ZoneManager.MoveToGraveyard(old, 1);
            var wrong = BtFixture.Hand(g, Card("JC001").UID);
            var star = BtFixture.Hand(g, Card("JC013").UID);
            var draw = Top(g, "JC125");
            Pay(g, c, 0, 2);
            Assert.AreEqual(CardZone.Hand, star.CurrentZone, "封印不是发动代价");
            Assert.AreEqual(CardZone.Deck, draw.CurrentZone);
            JzWmFixture.Settle(g);
            Assert.IsTrue(c.SealedCards.Contains(star) && star.IsSeal);
            Assert.AreEqual(CardZone.Hand, wrong.CurrentZone);
            Assert.AreEqual(CardZone.Hand, draw.CurrentZone);
            Assert.AreEqual(2, g.CardManager.GetHandCardsByOwner(1).Count);
        }

        [Scenario("SCN-MSJC011-ACT")]
        public void Test执行部_指定第二区只给本方黑刀角色撤回()
        {
            var g = BtFixture.Game();
            var c = Install(g, 11);
            var local = JzWmFixture.Field(g, Card("JC014"), 1, 1);
            var extra = JzWmFixture.Field(g, Card("JC014"), 1, 1);
            var whiteOnly = JzWmFixture.Field(g, Card("JC059"), 1, 1);
            var other = JzWmFixture.Field(g, Card("JC014"), 1, 0);
            var enemy = JzWmFixture.Field(g, Card("JC014"), 2, 1);
            Assert.IsFalse(local.HasKeyword("撤回"));
            Pay(g, c, 1, 3, area: JzWmFixture.Area(g, 1));
            JzWmFixture.Settle(g);
            Assert.IsTrue(local.HasKeyword("撤回"));
            Assert.IsTrue(extra.HasKeyword("撤回"));
            Assert.IsFalse(whiteOnly.HasKeyword("撤回"));
            Assert.IsFalse(other.HasKeyword("撤回"));
            Assert.IsFalse(enemy.HasKeyword("撤回"));
            var late = JzWmFixture.Field(g, Card("JC014"), 1, 1);
            Assert.IsFalse(late.HasKeyword("撤回"), "结算后才进场不追授");
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.IsFalse(local.HasKeyword("撤回"));
            Assert.IsFalse(extra.HasKeyword("撤回"));
        }

        [Scenario("SCN-MSJC013-ACT")]
        public void Test计时者_付二费后仅给选定角色或秘社附属放一个时间标志()
        {
            foreach (bool chooseAttachment in new[] { true, false })
            {
                var g = BtFixture.Game();
                var c = Install(g, 13);
                var character = JzWmFixture.Field(g, Card("JC125"), 2, 1);
                var attachment = g.CardManager.CreateCardInstance(Card("JC012"), 1);
                g.ZoneManager.AttachAndRegister(attachment, c);
                var selected = chooseAttachment ? attachment : character;
                var other = chooseAttachment ? character : attachment;
                Pay(g, c, 0, 2, selected);
                Assert.IsFalse(selected.Counters.ContainsKey("时间标志"));
                JzWmFixture.Settle(g);
                Assert.IsTrue(selected.Counters.TryGetValue("时间标志", out int count) && count == 1);
                Assert.IsFalse(other.Counters.ContainsKey("时间标志"));
            }
        }

        [Scenario("SCN-MSJC016-ACT")]
        public void Test颂亡者_真实发牌起手五张()
        {
            var g = new GameInitializer { DebugSeed = 20261212 };
            g.InitializeAll();
            var deck = new DeckList { DeckName = "颂亡者起手" };
            deck.Cards.Add(new DeckList.DeckEntry
            {
                TemplatePath = "res://Cards/Data/PlayerCards/JC/JC125_wuzhiluren.tres", Copies = 30
            });
            deck.Councils.Add(new DeckList.DeckEntry
            {
                TemplatePath = "res://Cards/Data/CouncilCards/JC/MSJC016_songwangzhe.tres", Copies = 1
            });
            g.P1DeckOverride = deck;
            g.DealOpeningHands();
            Assert.AreEqual("MSJC016_songwangzhe", CouncilMarks.GetCouncil(g.ZoneManager, 1).CouncilTemplate.UID);
            Assert.AreEqual(5, g.CardManager.GetHandCardsByOwner(1).Count);
            Assert.AreEqual(25, g.DeckManager.GetDeckPlayer1().Count);
        }

        [Scenario("SCN-MSJC017-ACT")]
        public void Test梦魇族群_底抓不改先手封顶和墓地灵体置顶()
        {
            var g = BtFixture.Game();
            var c = Install(g, 17);
            var host = JzWmFixture.Field(g, Card("JC125"), 2, 1);
            var top = Top(g, "JC098");
            var deck = g.DeckManager.GetDeckPlayer1();
            var bottom = deck.Last();
            g.TurnManager.DrawCardsForPlayer(1, 1);
            Assert.AreEqual(CardZone.Hand, bottom.CurrentZone);
            Assert.AreEqual(top.UID, deck[0].UID);

            Pay(g, c, 0, 3, host);
            JzWmFixture.Settle(g);
            Assert.IsTrue(top.IsSeal && host.SealedCards.Contains(top));
            Assert.IsFalse(deck.Contains(top));

            c.SetTapped(false);
            BtFixture.Action(g);
            var plain = BtFixture.Grave(g, Card("JC125"));
            var spirit = BtFixture.Grave(g, Card("JC099"));
            Pay(g, c, 1, 4, spirit);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Graveyard, plain.CurrentZone);
            Assert.AreEqual(CardZone.Deck, spirit.CurrentZone);
            Assert.AreEqual(spirit.UID, deck[0].UID, "从底抓牌不改变置顶的方向");
        }
    }
}
