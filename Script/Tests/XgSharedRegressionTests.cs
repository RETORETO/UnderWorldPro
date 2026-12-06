using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>XG 第三轮共享规则回归。</summary>
    public class XgSharedRegressionTests : TestRunner
    {
        private static CardInstance ToHand(GameInitializer game, string pack, string uid, int player = 1)
        {
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Load(pack, uid), player);
            game.ZoneManager.MoveToHand(card, player);
            return card;
        }

        private static void GiveLoyalty(GameInitializer game, int player, PlayerCardData template)
        {
            foreach (var r in template.ColorLoyaltyRequirements)
                for (int i = 0; i < r.Amount; i++) JzWmFixture.Asset(game, player, r.Color);
            foreach (var r in template.DomainLoyaltyRequirements)
                for (int i = 0; i < r.Amount; i++) JzWmFixture.Asset(game, player, CardColor.Gray, r.Domain);
        }

        private static void Pump(GameInitializer game)
        {
            for (int i = 0; i < 40 && !game.StackManager.IsEmpty; i++)
                JzWmFixture.Invoke(game, "ResolveStackTop");
        }

        // 【B-JC073-1】授予宿主的屏障只授给宿主。
        [Scenario("SCN-XG003-GRANT-TO-HOST-NOT-SELF")]
        public void TestXG003_授予宿主的屏障不该算作来源卡自身词条()
        {
            var game = BtFixture.Game();
            TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            game.PlayerManager.GrantTemporaryMana(1, 30);
            game.PlayerManager.GrantTemporaryMana(2, 30);

            var host = JzWmFixture.Field(game, JzWmFixture.Probe("xg003_leak_host"), 2, 0);
            var dreamcatcher = ToHand(game, "JC", "JC073_suzubumengwang", 2);
            GiveLoyalty(game, 2, dreamcatcher.PlayerTemplate);
            Assert.IsTrue(game.TurnManager.PlayCard(2, dreamcatcher.UID, targetCardUid: host.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, dreamcatcher.CurrentZone);

            // 正向：宿主真的拿到【屏障】（这条现在就成立，保证红点定位在"来源卡自身"那一半）
            Assert.IsTrue(host.HasActiveKeyword("屏障"), "前置：卡文说宿主获得屏障");

            // 反例：捕梦网自己没印屏障，卡面也没说它自己有 ⇒ 敌方事务牌必须能指定它
            Assert.IsFalse(dreamcatcher.HasActiveKeyword("屏障"),
                "★「受此结附的角色获得屏障」⇒ 屏障属于**宿主**，来源卡自身不得具有");
            dreamcatcher.SnapshotKeywordFactsAtDeath();
            Assert.IsFalse(dreamcatcher.HadActiveKeywordAtDeath("屏障"), "死亡快照的模板回退也不能补宿主词条");
            game.TurnManager.PriorityPlayerId = 1;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            var spell = ToHand(game, "XG", "XG003_aliadeniedemozhou", 1);
            GiveLoyalty(game, 1, spell.PlayerTemplate);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: dreamcatcher.UID),
                $"★敌方事务牌必须能指定结附中的捕梦网（拒绝原因：{game.TurnManager.LastPlayDenyReason}）");
            Pump(game);
            Assert.AreEqual(CardZone.Deck, dreamcatcher.CurrentZone);
            Assert.IsFalse(host.HasActiveKeyword("屏障"), "附属离场后宿主失去屏障");
        }

        // 【B-XG003-1】第三备选资产在取目标与结算均有效。
        [Scenario("SCN-XG003-ASSET-THIRD-KIND")]
        public void TestXG003_资产作为第三备选大类也必须能结算()
        {
            var game = BtFixture.Game();
            TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);
            game.PlayerManager.GrantTemporaryMana(1, 30);
            var asset = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC093_yuanlingzhouren"), 2);
            game.ZoneManager.MoveToAsset(asset, 2);
            Assert.AreEqual(CardZone.AssetZone, asset.CurrentZone);

            var spell = ToHand(game, "XG", "XG003_aliadeniedemozhou", 1);
            GiveLoyalty(game, 1, spell.PlayerTemplate);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetCardUid: asset.UID),
                "目标资产必须能作为目标打出");
            Pump(game);
            Assert.AreEqual(CardZone.Deck, asset.CurrentZone, "★「具有魔法领域图标的资产」必须被置于牌库");
            Assert.AreEqual(asset.UID, game.ZoneManager.GetZoneCards(CardZone.Deck, 2).Last().UID,
                "★落点必须是拥有者的牌库底");
        }

        // 【B-XG035-1】检索落点使用宿主死亡时的地区，挂起后也保持。
        [Scenario("SCN-XG035-DEATH-AREA-AFTER-MOVE")]
        public void TestXG035_宿主移区后死亡时检索按死亡地区落位且无需忠诚()
        {
            var game = BtFixture.Game();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            string attachArea = JzWmFixture.Area(game, 0);
            string deathArea = JzWmFixture.Area(game, 1);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("xg035_host_b", "人类"), 1, 0);
            var source = ToHand(game, "XG", "XG035_tongkudezhuanbian", 1);
            GiveLoyalty(game, 1, source.PlayerTemplate);
            Assert.IsTrue(game.TurnManager.PlayCard(1, source.UID, targetCardUid: host.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(attachArea, host.ZoneDetailId);

            var candidate = game.CardManager.CreateCardInstance(
                JzWmFixture.Load("BQ", "BQ002_minruidemaotouying"), 1);
            Assert.IsTrue(candidate.PlayerTemplate.ColorLoyaltyRequirements.Count > 0
                          || candidate.PlayerTemplate.DomainLoyaltyRequirements.Count > 0,
                "前置：该真实非人类角色带忠诚要求（用于证明无需支付忠诚）");
            game.TurnManager.ReturnCardToDeck(candidate, 1, toTop: true);
            var human = game.CardManager.CreateCardInstance(
                JzWmFixture.Load("JC", "JC076_wudaosengren"), 1);
            game.TurnManager.ReturnCardToDeck(human, 1, toTop: true);

            game.ZoneManager.MoveToArea(host, deathArea, 1);
            game.CardManager.DestroyInstance(host, 2);
            for (int i = 0; i < 40 && !game.StackManager.IsEmpty && gateway.PendingCount == 0; i++)
                JzWmFixture.Invoke(game, "ResolveStackTop");
            var request = gateway.Requests.LastOrDefault(r => r != null
                && r.RequestKind == Script.Net.ChoiceRequest.Kind.SelectDeckCard);
            Assert.IsNotNull(request, "★有【隐秘】⇒ 宿主死亡必须触发检索");
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, "死亡触发回复前来源已离场");
            Assert.AreEqual(CardZone.Deck, candidate.CurrentZone, "选择挂起时候选仍在牌库");
            var options = request.OptionUids == null ? new System.Collections.Generic.List<string>() : request.OptionUids.ToList();
            Assert.IsTrue(options.Contains(candidate.UID), "非人类角色牌入候选");
            Assert.IsFalse(options.Contains(human.UID), "★人类角色牌不入候选（「非人类角色牌」）");
            for (int i = 0; i < gateway.PendingCount; i++)
            {
                var req = gateway.PendingRequestAt(i);
                if (req != null && req.RequestKind == Script.Net.ChoiceRequest.Kind.SelectDeckCard)
                { gateway.AnswerAt(i, candidate.UID); break; }
            }
            Pump(game);
            while (gateway.PendingCount > 0) gateway.AnswerAt(0, "");
            Assert.AreEqual(CardZone.AreaZone, candidate.CurrentZone, "★「放置进场」");
            Assert.AreEqual(deathArea, candidate.ZoneDetailId,
                "★「位于**本地区**」＝宿主死亡时所在地区（不是结附时地区）");
            Assert.AreNotEqual(attachArea, candidate.ZoneDetailId, "反证：不是结附时的地区");
            Assert.AreEqual(CardZone.Deck, human.CurrentZone, "没被选的人类牌仍在牌库");
        }
    }
}
