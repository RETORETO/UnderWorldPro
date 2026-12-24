using System;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    // 真实资源与生产入口复核。
    public sealed class WmAdmissionCoverageTests : TestRunner
    {
        private static PlayerCardData Load(string id)
        { var t = ChoiceSpecTextSource.LoadByCardId(id); Assert.IsNotNull(t, id); return t; }
        private static CardInstance Hand(GameInitializer g, string id)
        { var c = g.CardManager.CreateCardInstance(Load(id), 1); g.ZoneManager.MoveToHand(c, 1); return c; }
        private static EffectData Effect(CardInstance c, string id)
            => c.PlayerTemplate.EffectDataList.Single(e => e.EffectId == id);
        private static void Top(GameInitializer g) => JzWmFixture.Invoke(g, "ResolveStackTop");
        private static void Tick(GameInitializer g)
        { for (int i = 0; i < 6; i++) Top(g); }
        private static void Domains(GameInitializer g)
            => JzWmFixture.Asset(g, 1, CardColor.White, Enum.GetValues<MagicDomain>());

        [Scenario("SCN-WM012-WIRING-65A9D5B1BD")]
        [Scenario("SCN-WM012-BOUNDARY-65A9D5B1BD")]
        [Scenario("SCN-WM017-WIRING-87A4D514F4")]
        [Scenario("SCN-WM017-BOUNDARY-87A4D514F4")]
        [Scenario("SCN-WM042-BOUNDARY-33B7B04644")]
        [Scenario("SCN-WM075-BOUNDARY-47B36FC5A7")]
        [Scenario("SCN-WM082-BOUNDARY-3B7498A273")]
        [Scenario("SCN-WM089-BOUNDARY-ADC9463FF7")]
        [Scenario("SCN-WM095-BOUNDARY-85A8C15961")]
        public void TestWM传闻_真实牌从手牌和牌库入墓时封印而其他来源不触发()
        {
            foreach (string id in new[] { "WM012", "WM017", "WM042", "WM075", "WM082", "WM089", "WM095" })
            foreach (var origin in new[] { CardZone.Hand, CardZone.Deck, CardZone.Exiled })
                AssertFamousTransition(id, origin, origin != CardZone.Exiled);
        }

        [Scenario("SCN-WM006-BOUNDARY-A296EDB3E7")]
        [Scenario("SCN-WM033-BOUNDARY-0AE6913E24")]
        [Scenario("SCN-WM050-BOUNDARY-63A3398357")]
        [Scenario("SCN-WM066-BOUNDARY-73E6777D55")]
        [Scenario("SCN-WM073-BOUNDARY-A94EC9727C")]
        public void TestWM条件传闻_真实入墓时按本方隐秘而非敌方隐秘判定()
        {
            foreach (string id in new[] { "WM006", "WM033", "WM050", "WM066", "WM073" })
            foreach (var origin in new[] { CardZone.Hand, CardZone.Deck })
            {
                AssertFamousTransition(id, origin, true, secretSeat: 1);
                AssertFamousTransition(id, origin, false, secretSeat: 2);
            }
        }

        private static void AssertFamousTransition(string id, CardZone origin, bool shouldSeal, int secretSeat = 0)
        {
            var game = BtFixture.Game();
            if (secretSeat > 0)
                CouncilMarks.Add(CouncilMarks.GetCouncil(game.ZoneManager, secretSeat), game.CardManager, CouncilMarks.Secret, 1);
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("rumor_host"));
            var card = game.CardManager.CreateCardInstance(Load(id), 1);
            if (origin == CardZone.Exiled) game.ZoneManager.MoveToExiled(card);
            else if (origin == CardZone.Deck) game.TurnManager.ReturnCardToDeck(card, 1, toTop: true);
            else game.ZoneManager.MoveCard(card, origin, 1);
            Assert.AreEqual(origin, card.CurrentZone, id);
            if (origin == CardZone.Exiled) game.ZoneManager.MoveToGraveyard(card, 1, GraveyardEntryCause.Move);
            else WmFeedbackD3Tests.SendByRealEffect(game, card);
            JzWmFixture.Settle(game);
            Assert.AreEqual(shouldSeal ? CardZone.SealedZone : CardZone.Graveyard, card.CurrentZone, id);
            if (shouldSeal) Assert.AreEqual(host.UID, card.SealedBy?.UID, id);
        }

        [Scenario("SCN-WM010-WIRING-261E3611A0")]
        [Scenario("SCN-WM010-BOUNDARY-261E3611A0")]
        [Scenario("SCN-WM045-WIRING-261E3611A0")]
        [Scenario("SCN-WM045-BOUNDARY-261E3611A0")]
        [Scenario("SCN-WM046-WIRING-261E3611A0")]
        [Scenario("SCN-WM046-BOUNDARY-261E3611A0")]
        [Scenario("SCN-WM047-WIRING-261E3611A0")]
        [Scenario("SCN-WM047-BOUNDARY-261E3611A0")]
        [Scenario("SCN-WM092-WIRING-261E3611A0")]
        [Scenario("SCN-WM092-BOUNDARY-261E3611A0")]
        public void TestWM秘密计划_真实打出区分正面和秘密且推进只花一费()
        {
            foreach (string id in new[] { "WM010", "WM045", "WM046", "WM047", "WM092" })
            foreach (bool secret in new[] { false, true })
            {
                var game = BtFixture.Game();
                var card = Hand(game, id);
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                Assert.IsFalse(SecretPlanRule.CanPlayFaceDown(game.ZoneManager, card), $"{id} 无隐秘不能秘密打出");
                if (secret) CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret, 1);
                Assert.AreEqual(secret, SecretPlanRule.CanPlayFaceDown(game.ZoneManager, card), id);
                Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, targetCardUid: council.UID, playFaceDown: secret), id);
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone, id);
                Assert.AreEqual(council.UID, card.AttachedTo?.UID, id);
                Assert.AreEqual(secret, card.IsPlanFaceDown, id);
                Assert.IsFalse(card.IsCovert, $"{id} 秘密计划不是暗藏者");
                BtFixture.Action(game);
                int mana = game.PlayerManager.GetAvailableMana(1);
                int progress = card.Counters.TryGetValue("推进标志", out var startingProgress) ? startingProgress : 0;
                Assert.IsTrue(game.TurnManager.AdvancePlan(1, card.UID, out var error), $"{id} {error}");
                Assert.AreEqual(mana - 1, game.PlayerManager.GetAvailableMana(1), id);
                Assert.AreEqual(progress + 1, card.Counters["推进标志"], id);
                Assert.AreEqual(secret, card.IsPlanFaceDown, $"{id} 推进不翻面");
            }
        }

        [Scenario("SCN-WM089-WIRING-64960D78B5")]
        [Scenario("SCN-WM089-BOUNDARY-64960D78B5")]
        public void TestWM089_正面打出拒绝而传闻不受影响()
        {
            var game = BtFixture.Game();
            var card = Hand(game, "WM089");
            string area = JzWmFixture.Area(game);
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, card.UID, targetUid: area));
            Assert.AreEqual(CardZone.Hand, card.CurrentZone);
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.IsFalse(game.PlayerActionService.DeployCovert(1, card.UID, area), "事务牌不具备秘密派遣资格");
            AssertFamousTransition("WM089", CardZone.Hand, true);
        }

        [Scenario("SCN-WM011-WIRING-B34C42D7B4")]
        [Scenario("SCN-WM011-BOUNDARY-B34C42D7B4")]
        [Scenario("SCN-WM023-BOUNDARY-7362B74CBA")]
        [Scenario("SCN-WM080-BOUNDARY-A6B495470F")]
        public void TestWM迟缓_实卡打出和现身都会横置()
        {
            foreach (string id in new[] { "WM011", "WM023", "WM080", "WM059" })
            foreach (bool reveal in new[] { false, true })
            {
                var game = BtFixture.Game();
                var card = Hand(game, id);
                var area = JzWmFixture.Area(game);
                Domains(game);
                bool slow = id != "WM059";
                if (reveal)
                {
                    Assert.IsTrue(game.PlayerActionService.DeployCovert(1, card.UID, area), id);
                    JzWmFixture.Settle(game);
                    Assert.IsTrue(card.IsCovert, id);
                    card.SetTapped(false);
                    game.CardManager.RevealCard(card);
                }
                else
                {
                    Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, targetUid: area), id);
                }

                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, id);
                Assert.IsFalse(card.IsCovert, id);
                Assert.AreEqual(slow, card.IsTapped, $"{id} 现身={reveal}");
            }
        }

        [Scenario("SCN-WM053-BOUNDARY-D879F5889D")]
        public void TestWM053_真实打出只补足四张且不弃超出的牌()
        {
            foreach (int handAtResolution in new[] { 2, 4, 6 })
            {
                var game = BtFixture.Game();
                var spell = Hand(game, "WM053");
                var ordinary = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Where(c => c.UID != spell.UID).ToList();
                Assert.IsTrue(ordinary.Count >= handAtResolution);
                foreach (var extra in ordinary.Skip(handAtResolution))
                    game.ZoneManager.MoveToDeckBottom(extra, 1, false);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID));
                Assert.AreEqual(handAtResolution, game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
                JzWmFixture.Settle(game);
                Assert.AreEqual(Math.Max(4, handAtResolution), game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
                Assert.IsTrue(ordinary.Take(handAtResolution).All(c => c.CurrentZone == CardZone.Hand));
            }
        }

        [Scenario("SCN-WM034-BOUNDARY-A185F19B33")]
        [Scenario("SCN-WM077-BOUNDARY-053E2E78C3")]
        public void TestWM时间标志_正面进场一次而同实例跨区不重复放置()
        {
            foreach (string id in new[] { "WM034", "WM077" })
            {
                var game = BtFixture.Game();
                var card = Hand(game, id);
                var first = JzWmFixture.Area(game);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, targetUid: first));
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, card.Counters["时间标志"], id);
                var second = JzWmFixture.Area(game, 1);
                Assert.IsTrue(game.CardManager.MoveCardToArea(card, second));
                JzWmFixture.Settle(game);
                Assert.AreEqual(second, card.ZoneDetailId, id);
                Assert.AreEqual(1, card.Counters["时间标志"], id);
            }
        }

        [Scenario("SCN-WM006-WIRING-467CA60A6E")]
        [Scenario("SCN-WM006-BOUNDARY-467CA60A6E")]
        [Scenario("SCN-WM025-WIRING-4793FE3965")]
        [Scenario("SCN-WM025-BOUNDARY-4793FE3965")]
        [Scenario("SCN-WM034-BOUNDARY-0130E21E3B")]
        [Scenario("SCN-WM035-WIRING-427B5AD09C")]
        [Scenario("SCN-WM035-BOUNDARY-427B5AD09C")]
        [Scenario("SCN-WM071-BOUNDARY-415CADB9AF")]
        public void TestWM领袖_实卡与不同名领袖共享名额且敌方不参与牺牲选择()
        {
            foreach (string id in new[] { "WM006", "WM025", "WM034", "WM035", "WM071" })
            {
                var game = BtFixture.Game();
                var source = JzWmFixture.Field(game, Load(id));
                JzWmFixture.Settle(game);
                var enemy = JzWmFixture.Field(game, Load("JC011"), 2);
                JzWmFixture.Settle(game);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                var ally = JzWmFixture.Field(game, Load("JC011"));
                var request = gateway.PendingRequestAt(0);
                Assert.IsNotNull(request, id);
                Assert.AreEqual(1, request.PlayerId, id);
                Assert.IsTrue(request.OptionUids.Contains(source.UID), id);
                Assert.IsTrue(request.OptionUids.Contains(ally.UID), id);
                Assert.IsFalse(request.OptionUids.Contains(enemy.UID), id);
                gateway.AnswerAt(0, ally.UID);
                Assert.AreEqual(CardZone.AreaZone, source.CurrentZone, id);
                Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone, id);
                Assert.AreEqual(CardZone.Graveyard, ally.CurrentZone, id);
            }
        }

        [Scenario("SCN-WM042-BOUNDARY-1CAC2EAD65")]
        [Scenario("SCN-WM042-BOUNDARY-27DEB2577C")]
        [Scenario("SCN-WM042-BOUNDARY-76F26B6361")]
        public void TestWM042_两种实卡模式分别处理双方秘社并遵循互斥抵消()
        {
            foreach (int mode in new[] { 0, 1 })
            {
                var game = BtFixture.Game();
                var card = Hand(game, "WM042");
                string startingMark = mode == 0 ? CouncilMarks.Secret : CouncilMarks.Exposed;
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, startingMark);
                Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, modeIndex: mode));
                Assert.AreEqual(mode, game.StackManager.Entries.Single(e => e.SourceCardUid == card.UID).ModeIndex);
                Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, startingMark), "响应前不写标志");
                JzWmFixture.Settle(game);
                Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, startingMark));
                Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed));
                Assert.AreEqual(mode == 0 ? 1 : 0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed));
            }
        }

        [Scenario("SCN-WM043-BOUNDARY-06F67304B3")]
        [Scenario("SCN-WM043-BOUNDARY-D6A0875C69")]
        [Scenario("SCN-WM043-BOUNDARY-E80C87AD30")]
        public void TestWM043_真实放标志与消灭模式都接受角色和暗藏者但消灭须已锁定()
        {
            foreach (bool covert in new[] { false, true })
            {
                var game = BtFixture.Game();
                var target = JzWmFixture.Field(game, JzWmFixture.Probe("wm043_target"), 2);
                target.SetCovert(covert);
                var remove = Hand(game, "WM043");
                int mana = game.PlayerManager.GetAvailableMana(1);
                Assert.IsFalse(game.TurnManager.PlayCard(1, remove.UID, targetCardUid: target.UID, modeIndex: 1));
                Assert.AreEqual(CardZone.Hand, remove.CurrentZone);
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
                var mark = Hand(game, "WM043");
                Assert.IsTrue(game.TurnManager.PlayCard(1, mark.UID, targetCardUid: target.UID, modeIndex: 0));
                Assert.IsFalse(target.Counters.ContainsKey("锁定标志"), "响应前不放置");
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, target.Counters["锁定标志"]);
                BtFixture.Action(game);
                Assert.IsTrue(game.TurnManager.PlayCard(1, remove.UID, targetCardUid: target.UID, modeIndex: 1));
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.Graveyard, target.CurrentZone);
            }
        }

        [Scenario("SCN-WM007-BOUNDARY-BDE462B1BB")]
        public void TestWM007_仅能打向已横置角色并在结算时造成四点伤害()
        {
            var game = BtFixture.Game();
            var card = Hand(game, "WM007");
            var target = JzWmFixture.Field(game, JzWmFixture.Probe("wm007_target"), 2);
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, card.UID, targetCardUid: target.UID));
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.Hand, card.CurrentZone);
            target.SetTapped(true);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, targetCardUid: target.UID));
            Assert.AreEqual(0, target.Damage);
            JzWmFixture.Settle(game);
            Assert.AreEqual(4, target.Damage);
        }

        [Scenario("SCN-WM030-BOUNDARY-59D05A544A")]
        public void TestWM030_本方两枚隐秘只授予本方邪教徒黑眼并到阈值以下撤销()
        {
            var game = BtFixture.Game();
            JzWmFixture.Field(game, Load("WM030"));
            var ally = JzWmFixture.Field(game, JzWmFixture.Probe("wm030_ally", "邪教徒"), 1, 1);
            var wrong = JzWmFixture.Field(game, JzWmFixture.Probe("wm030_wrong", "人类"));
            var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("wm030_enemy", "邪教徒"), 2);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret, 2);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);
            Assert.AreEqual(0, IconCountRule.CountOnCard(ally, "黑眼"));
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);
            Assert.AreEqual(1, IconCountRule.CountOnCard(ally, "黑眼"));
            Assert.AreEqual(0, IconCountRule.CountOnCard(wrong, "黑眼"));
            Assert.AreEqual(0, IconCountRule.CountOnCard(enemy, "黑眼"));
            game.CardManager.RemoveCounter(CouncilMarks.GetCouncil(game.ZoneManager, 1), CouncilMarks.Secret, 1);
            Assert.AreEqual(0, IconCountRule.CountOnCard(ally, "黑眼"));
        }

        [Scenario("SCN-WM050-BOUNDARY-35731348CB")]
        [Scenario("SCN-WM050-BOUNDARY-39D7485800")]
        public void TestWM050_双方暴露分别计数并可各自撤销()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, Load("WM050"));
            int defense = source.CurrentDefense;
            int icons = IconCountRule.CountOnCard(source, "黑刀");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 2);
            Assert.AreEqual(icons + 4, IconCountRule.CountOnCard(source, "黑刀"));
            Assert.AreEqual(defense + 2, source.CurrentDefense);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed);
            Assert.AreEqual(icons + 6, IconCountRule.CountOnCard(source, "黑刀"));
            Assert.AreEqual(defense + 3, source.CurrentDefense);
            game.CardManager.RemoveCounter(CouncilMarks.GetCouncil(game.ZoneManager, 1), CouncilMarks.Exposed, 2);
            Assert.AreEqual(icons + 2, IconCountRule.CountOnCard(source, "黑刀"));
            Assert.AreEqual(defense + 1, source.CurrentDefense);
            game.CardManager.RemoveCounter(CouncilMarks.GetCouncil(game.ZoneManager, 2), CouncilMarks.Exposed, 1);
            Assert.AreEqual(icons, IconCountRule.CountOnCard(source, "黑刀"));
            Assert.AreEqual(defense, source.CurrentDefense);
        }

        [Scenario("SCN-WM020-BOUNDARY-0EA14CA311")]
        [Scenario("SCN-WM020-BOUNDARY-FEF17FAF28")]
        [Scenario("SCN-WM020-BOUNDARY-A0414A4917")]
        public void TestWM020_受结附人类获得图标而机动和护卫分别随标志变化()
        {
            var game = BtFixture.Game();
            Domains(game);
            var card = Hand(game, "WM020");
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("wm020_human", "人类"));
            var other = JzWmFixture.Field(game, JzWmFixture.Probe("wm020_other"));
            int defense = host.CurrentDefense;
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, card.UID, targetCardUid: other.UID));
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, targetCardUid: host.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, IconCountRule.CountOnCard(host, "黑刀"));
            Assert.AreEqual(defense + 1, host.CurrentDefense);
            Assert.IsFalse(host.HasActiveKeyword("机动"));
            Assert.AreEqual(0, host.GetAttribute("护卫"));
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret);
            Assert.IsFalse(host.HasActiveKeyword("机动"));
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);
            Assert.IsTrue(host.HasActiveKeyword("机动"));
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            game.CardManager.RemoveCounter(council, CouncilMarks.Secret, 1);
            CouncilMarks.Add(council, game.CardManager, CouncilMarks.Exposed);
            Assert.IsFalse(host.HasActiveKeyword("机动"));
            Assert.AreEqual(2, host.GetAttribute("护卫"));
            game.ZoneManager.MoveToHand(card, 1);
            Assert.AreEqual(0, IconCountRule.CountOnCard(host, "黑刀"));
            Assert.AreEqual(defense, host.CurrentDefense);
            Assert.AreEqual(0, host.GetAttribute("护卫"));
        }

        [Scenario("SCN-WM038-BOUNDARY-D77FD50733")]
        public void TestWM038_只向受结附的人类授予邪教徒且离场撤销()
        {
            var game = BtFixture.Game();
            var card = Hand(game, "WM038");
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("wm038_human", "人类"));
            var other = JzWmFixture.Field(game, JzWmFixture.Probe("wm038_other", "人类"));
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, targetCardUid: host.UID));
            JzWmFixture.Settle(game);
            Assert.IsTrue(host.HasSubCategory("邪教徒"));
            Assert.IsFalse(other.HasSubCategory("邪教徒"));
            game.ZoneManager.MoveToHand(card, 1);
            Assert.IsFalse(host.HasSubCategory("邪教徒"));
            Assert.IsTrue(host.HasSubCategory("人类"));
        }

        [Scenario("SCN-WM035-BOUNDARY-F9B750909A")]
        public void TestWM035_光环只授予本方人类且离场撤销跨区类别()
        {
            var game = BtFixture.Game();
            var ally = JzWmFixture.Field(game, JzWmFixture.Probe("wm035_human", "人类"), 1, 1);
            var nonHuman = JzWmFixture.Field(game, JzWmFixture.Probe("wm035_nonhuman"));
            var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("wm035_enemy", "人类"), 2);
            var source = JzWmFixture.Field(game, Load("WM035"));
            Assert.IsTrue(ally.HasSubCategory("宿主"));
            Assert.IsTrue(source.HasSubCategory("宿主"));
            Assert.IsFalse(nonHuman.HasSubCategory("宿主"));
            Assert.IsFalse(enemy.HasSubCategory("宿主"));
            game.ZoneManager.MoveToHand(source, 1);
            Assert.IsFalse(ally.HasSubCategory("宿主"));
        }

        [Scenario("SCN-WM034-WIRING-E4C269AD7A")]
        [Scenario("SCN-WM034-BOUNDARY-E4C269AD7A")]
        public void TestWM034_准备步骤没有时间标志才牺牲且无关标志不保命()
        {
            foreach (bool hasTime in new[] { true, false })
            {
                var game = BtFixture.Game();
                var card = JzWmFixture.Field(game, Load("WM034"));
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, card.Counters["时间标志"]);
                if (!hasTime) game.CardManager.RemoveCounter(card, "时间标志", 1);
                game.CardManager.AddCounter(card, "锁定标志", 1);
                JzWmFixture.Invoke(game, "DoPrepare");
                Assert.AreEqual(!hasTime, game.StackManager.Entries.Any(e =>
                    e.EffectDataEffect?.EffectId == "WM034_3_SacrificeWithoutTimeMarkers"));
                JzWmFixture.Settle(game);
                Assert.AreEqual(hasTime ? CardZone.AreaZone : CardZone.Graveyard, card.CurrentZone);
            }
        }

        [Scenario("SCN-WM080-BOUNDARY-6064767E99")]
        public void TestWM080_准备步骤只在自己封印有牌时受到创伤()
        {
            foreach (bool ownHost in new[] { false, true })
            {
                var game = BtFixture.Game();
                var card = JzWmFixture.Field(game, Load("WM080"));
                var other = JzWmFixture.Field(game, JzWmFixture.Probe("wm080_other"));
                var sealedCard = game.CardManager.CreateCardInstance(JzWmFixture.Probe("wm080_sealed"), 1);
                Assert.IsTrue(game.TurnManager.SealCard(sealedCard, ownHost ? card : other));
                JzWmFixture.Settle(game);
                JzWmFixture.Invoke(game, "DoPrepare");
                Assert.AreEqual(0, card.Trauma, "须等待响应和结算");
                JzWmFixture.Settle(game);
                Assert.AreEqual(ownHost ? 1 : 0, card.Trauma);
                Assert.AreEqual(0, card.Damage);
                Assert.AreEqual(0, other.Trauma);
            }
        }

        [Scenario("SCN-WM097-BOUNDARY-129E07D93B")]
        public void TestWM097_真实发动先横置且标志在结算时只放在自己上()
        {
            var game = BtFixture.Game();
            var card = Hand(game, "WM097");
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, targetCardUid: council.UID));
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            var effect = Effect(card, "WM097_1_TapPlaceTimeMarker");
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(card, effect, null));
            Assert.IsTrue(card.IsTapped);
            Assert.IsFalse(card.Counters.ContainsKey("时间标志"));
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, card.Counters["时间标志"]);
            Assert.IsFalse(council.Counters.ContainsKey("时间标志"));
            BtFixture.Action(game);
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(card, effect, null), "横置后不能重复支付");
        }

        [Scenario("SCN-WM078-BOUNDARY-0E47A8CD0C")]
        [Scenario("SCN-WM082-BOUNDARY-9C10B18C83")]
        public void TestWM禁止装备_相同真实宿主拒绝装备但允许普通附属()
        {
            foreach (string id in new[] { "WM078", "WM082" })
            {
                var game = BtFixture.Game();
                var host = JzWmFixture.Field(game, Load(id));
                JzWmFixture.Settle(game);
                foreach (bool equipment in new[] { true, false })
                {
                    var data = JzWmFixture.Probe(equipment ? "equipment" : "ordinary_attachment", equipment ? "装备" : "设施");
                    data.CategoryFlag = CardCategory.Attachment;
                    data.Cost = 0;
                    data.TargetRules.Add(TargetRule.Make(TargetKind.Character));
                    var attachment = game.CardManager.CreateCardInstance(data, 1);
                    game.ZoneManager.MoveToHand(attachment, 1);
                    Assert.AreEqual(!equipment, game.PlayerActionService.PlayCard(1, attachment.UID, targetCardUid: host.UID), id);
                    JzWmFixture.Settle(game);
                    Assert.AreEqual(equipment ? CardZone.Hand : CardZone.AttachedZone, attachment.CurrentZone, id);
                    Assert.AreEqual(equipment ? null : host.UID, attachment.AttachedTo?.UID, id);
                }
            }
        }

        [Scenario("SCN-WM070-BOUNDARY-66B018B7B7")]
        [Scenario("SCN-WM071-BOUNDARY-897AC848A1")]
        public void TestWM混乱_真实打出与效果现身采用随机落点()
        {
            foreach (string id in new[] { "WM070", "WM071" })
            foreach (bool reveal in new[] { false, true })
            {
                var game = BtFixture.Game();
                var card = Hand(game, id);
                var selected = JzWmFixture.Area(game);
                var rolled = JzWmFixture.Area(game, 1);
                game.TurnManager.SetRandomSource(new FixedRng(1));
                if (reveal)
                {
                    Assert.IsTrue(game.PlayerActionService.DeployCovert(1, card.UID, selected));
                    JzWmFixture.Settle(game);
                    Assert.AreEqual(selected, card.ZoneDetailId, "派遣时不现身");
                    game.CardManager.RevealCard(card);
                }
                else
                {
                    Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, targetUid: selected));
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(rolled, card.ZoneDetailId, $"{id} 现身={reveal}");
                Assert.IsFalse(card.IsCovert, id);
            }
        }

        [Scenario("SCN-WM069-WIRING-E992B3F012")]
        [Scenario("SCN-WM069-BOUNDARY-E992B3F012")]
        [Scenario("SCN-WM066-BOUNDARY-7F71B7A86A")]
        public void TestWM灵体_有领域优势才防伤且条件灵体只读本方隐秘()
        {
            foreach (string id in new[] { "WM066", "WM069" })
            foreach (bool ownSecret in new[] { false, true })
            {
                var game = BtFixture.Game();
                CouncilMarks.Add(game.ZoneManager, game.CardManager, ownSecret ? 1 : 2, CouncilMarks.Secret);
                var domain = JzWmFixture.Probe("wm_spirit_domain");
                domain.MagicDomains.Add(MagicDomain.Death);
                JzWmFixture.Field(game, domain);
                var role = JzWmFixture.Field(game, Load(id));
                bool prevented = id == "WM069" || ownSecret;
                Assert.AreEqual(prevented, DamageRules.IsSpirit(role), id);
                int startingDefense = role.CurrentDefense;
                game.CardManager.DealDamageToInstance(role, 1);
                if (!prevented && startingDefense == 1)
                    Assert.AreEqual(CardZone.Graveyard, role.CurrentZone, id);
                else
                    Assert.AreEqual(prevented ? 0 : 1, role.Damage, id);

                if (!prevented) continue;
                var enemyDomain = JzWmFixture.Probe("wm_enemy_domain");
                foreach (var value in Enum.GetValues<MagicDomain>().Where(d => (int)d >= 0))
                    enemyDomain.MagicDomains.Add(value);
                JzWmFixture.Field(game, enemyDomain, 2);
                game.CardManager.DealDamageToInstance(role, startingDefense);
                Assert.AreEqual(CardZone.Graveyard, role.CurrentZone, "敌方领域不少时防止失效");
            }
        }

        [Scenario("SCN-WM031-WIRING-2F33C14DA7")]
        [Scenario("SCN-WM031-BOUNDARY-2F33C14DA7")]
        [Scenario("SCN-WM078-BOUNDARY-C32597AC85")]
        public void TestWM创伤_只有同区实际出战的角色计入转换上限()
        {
            foreach (var (id, capacity) in new[] { ("WM031", 1), ("WM078", 2) })
            {
                var game = BtFixture.Game();
                var card = JzWmFixture.Field(game, Load(id));
                JzWmFixture.Settle(game);
                string area = card.ZoneDetailId;
                Assert.AreEqual(capacity, game.CombatManager.TraumaCapacity(area, 1), id);
                Assert.AreEqual(0, game.CombatManager.TraumaCapacity(area, 2), "敌方不能使用");
                Assert.AreEqual(0, game.CombatManager.TraumaCapacity(JzWmFixture.Area(game, 1), 1), "异区不能使用");
                card.SetTapped(true);
                Assert.AreEqual(0, game.CombatManager.TraumaCapacity(area, 1), "横置未参战");
            }
        }

        [Scenario("SCN-WM005-BOUNDARY-02DAFC7690")]
        [Scenario("SCN-WM025-BOUNDARY-4294D855CB")]
        [Scenario("SCN-WM048-BOUNDARY-D7CA16FDD6")]
        public void TestWM条件词条_护卫屏障声望随本方标志即时生效及撤销()
        {
            foreach (var (id, mark) in new[] { ("WM005", CouncilMarks.Exposed), ("WM025", CouncilMarks.Secret),
                                             ("WM048", CouncilMarks.Secret) })
            {
                var game = BtFixture.Game();
                var card = JzWmFixture.Field(game, Load(id));
                int Read() => id switch
                {
                    "WM005" => game.CombatManager.GuardNeeds(new() { card })[0],
                    "WM025" => TargetValidity.IsBarrierBlocking(card, 2) ? 1 : 0,
                    _ => RenownRule.CountRenownCharacters(game.ZoneManager, card.ZoneDetailId, 1),
                };
                Assert.AreEqual(0, Read(), id);
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, mark);
                Assert.AreEqual(0, Read(), $"{id} 对手秘社不满足");
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                CouncilMarks.Add(council, game.CardManager, mark);
                Assert.AreEqual(id == "WM005" ? 2 : 1, Read(), id);
                if (id == "WM025") Assert.IsFalse(TargetValidity.IsBarrierBlocking(card, 1), "不阻挡本方");
                game.CardManager.RemoveCounter(council, mark, 1);
                Assert.AreEqual(0, Read(), $"{id} 最后一枚移除后撤销");
            }
        }

        [Scenario("SCN-WM028-BOUNDARY-2E2B43F223")]
        public void TestWM028_仅操控者是先手时准备步骤强制入栈()
        {
            foreach (int firstPlayer in new[] { 1, 2 })
            {
                var game = BtFixture.Game();
                var card = Hand(game, "WM028");
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, card.UID, targetCardUid: council.UID));
                JzWmFixture.Settle(game);
                game.TurnManager.FirstPlayerId = firstPlayer;
                game.PlayerManager.SetFirstPlayer(firstPlayer);
                JzWmFixture.Invoke(game, "DoPrepare");
                Assert.AreEqual(firstPlayer == 1 ? 1 : 0, game.StackManager.Entries.Count(e =>
                    e.SourceCardUid == card.UID && e.EffectDataEffect?.EffectId == "WM028_1_PrepareSecretDuelIfFirstPlayer"));
                JzWmFixture.Settle(game);
            }
        }

        [Scenario("SCN-WM061-BOUNDARY-FD3544CDDB")]
        public void TestWM061_真实打出从双方各自牌库顶准确置墓五张()
        {
            var game = BtFixture.Game();
            var spell = Hand(game, "WM061");
            var top = new System.Collections.Generic.List<CardInstance>();
            for (int seat = 1; seat <= 2; seat++)
            for (int index = 0; index < 6; index++)
            {
                var card = game.CardManager.CreateCardInstance(JzWmFixture.Probe($"wm061_{seat}_{index}"), seat);
                game.ZoneManager.MoveToDeckTop(card, seat, true);
                top.Add(card);
            }
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID));
            Assert.IsTrue(top.All(c => c.CurrentZone == CardZone.Deck), "入栈后尚未磨牌");
            JzWmFixture.Settle(game);
            for (int index = 0; index < top.Count; index++)
            {
                var card = top[index];
                bool milled = index % 6 != 0;
                Assert.AreEqual(milled ? CardZone.Graveyard : CardZone.Deck, card.CurrentZone, card.PlayerTemplate.UID);
                Assert.AreEqual(milled, game.CardManager.GetGraveyardCardsByOwner(card.OwnerId).Contains(card));
            }
        }

        [Scenario("SCN-WM071-BOUNDARY-46A3745832")]
        [Scenario("SCN-WM071-BOUNDARY-EBB991F3C3")]
        public void TestWM071_被夺控后入墓或被封印都只洗回拥有者牌库()
        {
            foreach (bool seal in new[] { false, true })
            {
                var game = BtFixture.Game();
                var card = JzWmFixture.Field(game, Load("WM071"));
                game.ZoneManager.ChangeController(card, 2);
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("wm071_rebirth_host"), 2);
                if (seal) Assert.IsTrue(game.TurnManager.SealCard(card, host));
                else game.CardManager.DestroyInstance(card, 2);
                Assert.AreEqual(seal ? CardZone.SealedZone : CardZone.Graveyard, card.CurrentZone);
                BtFixture.AssertStacked(game, card);
                JzWmFixture.Settle(game);
                Assert.AreEqual(CardZone.Deck, card.CurrentZone);
                Assert.IsTrue(game.TurnManager.GetDeckOf(1).Contains(card), "回拥有者牌库");
                Assert.IsFalse(game.TurnManager.GetDeckOf(2).Contains(card), "不回原操控者牌库");
                Assert.IsFalse(host.SealedCards.Contains(card), "清理双向宿主引用");
                Assert.IsTrue(card.SealedBy == null);
            }
        }

        [Scenario("SCN-WM072-BOUNDARY-6C3B3E5518")]
        public void TestWM072_只把目标地区实际移除的敌方势力转成等量本方()
        {
            foreach (int enemyMarks in new[] { 0, 2 })
            {
                var game = BtFixture.Game();
                var spell = Hand(game, "WM072");
                string target = JzWmFixture.Area(game);
                string other = JzWmFixture.Area(game, 1);
                game.AreaManager.AddPowerMark(target, 2, enemyMarks);
                game.AreaManager.AddPowerMark(other, 2, 1);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, targetUid: target));
                Assert.AreEqual(enemyMarks, game.AreaManager.GetPowerMark(target, 2), "等待响应时标志不变");
                JzWmFixture.Settle(game);
                Assert.AreEqual(0, game.AreaManager.GetPowerMark(target, 2));
                Assert.AreEqual(enemyMarks, game.AreaManager.GetPowerMark(target, 1));
                Assert.AreEqual(1, game.AreaManager.GetPowerMark(other, 2));
                Assert.AreEqual(0, game.AreaManager.GetPowerMark(other, 1));
            }
        }

        [Scenario("SCN-WM060-BOUNDARY-4763EF1446")]
        public void TestWM060_实际现身后只计原地区其他本方正面罪犯()
        {
            foreach (bool moveBeforeResolution in new[] { false, true })
            {
                var game = BtFixture.Game();
                JzWmFixture.Field(game, JzWmFixture.Probe("wm060_local_1", "罪犯"));
                JzWmFixture.Field(game, JzWmFixture.Probe("wm060_local_2", "罪犯"));
                JzWmFixture.Field(game, JzWmFixture.Probe("wm060_enemy", "罪犯"), 2);
                JzWmFixture.Field(game, JzWmFixture.Probe("wm060_distant", "罪犯"), 1, 1);
                JzWmFixture.Field(game, JzWmFixture.Probe("wm060_innocent"));
                JzWmFixture.Field(game, JzWmFixture.Probe("wm060_covert", "罪犯")).SetCovert(true);
                string original = JzWmFixture.Area(game);
                string other = JzWmFixture.Area(game, 1);
                foreach (var (seat, area) in new[] { (1, original), (1, other), (2, original) })
                {
                    var attachment = PlayCriminalAttachment(game, seat, area);
                    JzWmFixture.Settle(game);
                    Assert.AreEqual(CardZone.AttachedZone, attachment.CurrentZone);
                    Assert.AreEqual(area, attachment.ZoneDetailId);
                }
                BtFixture.Action(game);
                var card = Hand(game, "WM060");
                Assert.IsTrue(game.PlayerActionService.DeployCovert(1, card.UID, original));
                JzWmFixture.Settle(game);
                game.CardManager.RevealCard(card);
                Assert.IsTrue(game.StackManager.Entries.Any(e => e.EffectDataEffect?.EffectId == "WM060_2_UncoverPlaceTokensByOtherCriminals"));
                Assert.AreEqual(0, game.AreaManager.GetPowerMark(original, 1));
                if (moveBeforeResolution) Assert.IsTrue(game.CardManager.MoveCardToArea(card, other));
                JzWmFixture.Settle(game);
                Assert.AreEqual(3, game.AreaManager.GetPowerMark(original, 1), "触发地区有两名本方罪犯角色和一张本方罪犯附属");
                Assert.AreEqual(0, game.AreaManager.GetPowerMark(other, 1));
            }
        }

        [Scenario("SCN-WM052-BOUNDARY-5743215328")]
        public void TestWM052_公开角色可以经效果暗藏且只在隐士秘社预测()
        {
            foreach (bool hermit in new[] { false, true })
            {
                var game = BtFixture.Game();
                if (hermit)
                {
                    game.ZoneManager.ClearCouncilZone(1);
                    var refuge = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadCouncilByCardId("MSJC015"), 1);
                    game.ZoneManager.MoveToCouncil(refuge, 1);
                    Assert.AreEqual("隐士", CouncilMarks.GetCouncil(game.ZoneManager, 1).CouncilTemplate.CardName);
                }
                var target = Hand(game, "WM001");
                Assert.IsTrue(target.PlayerTemplate.HasInherentKeyword("公开"));
                var nonCharacter = Hand(game, "WM007");
                var input = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });
                var spell = Hand(game, "WM052");
                string area = JzWmFixture.Area(game, 1);
                var secondCard = Hand(game, "WM004");
                var topCard = Hand(game, "WM013");
                game.ZoneManager.MoveToDeckTop(secondCard, 1, toTop: true);
                game.ZoneManager.MoveToDeckTop(topCard, 1, toTop: true);
                var deck = game.TurnManager.GetDeckOf(1).ToArray();
                Assert.AreEqual(topCard, deck[0]);
                Assert.AreEqual(secondCard, deck[1]);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, targetUid: area));
                var pick = input.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, pick?.RequestKind);
                Assert.AreEqual(1, pick.PlayerId);
                Assert.IsTrue(pick.OptionUids.Contains(target.UID), "FAQ 允许展示公开角色");
                Assert.IsFalse(pick.OptionUids.Contains(nonCharacter.UID), "事务不在手牌角色候选内");
                input.AnswerAt(0, target.UID);
                Top(game);

                var display = input.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.InspectCards, display?.RequestKind);
                Assert.AreEqual(2, display.PlayerId);
                Assert.AreEqual(target.UID, display.OptionUids.Single());
                Assert.AreEqual(target.Template.UID, display.OptionCardRefs.Single().TemplateUid);
                Assert.AreEqual(CardZone.Stack, spell.CurrentZone, "对手尚未确认展示时事务仍在结算");
                Assert.AreEqual(CardZone.Hand, target.CurrentZone);
                Assert.IsTrue(game.TurnManager.DecisionHoldDepth > 0);
                Assert.AreEqual(0, input.CountOf(ChoiceRequest.Kind.Prediction));
                input.AnswerManyAt(0);
                Assert.AreEqual(CardZone.AreaZone, target.CurrentZone);
                Assert.AreEqual(area, target.ZoneDetailId);
                Assert.IsTrue(target.IsCovert);
                Assert.AreEqual(hermit ? 1 : 0, input.CountOf(ChoiceRequest.Kind.Prediction));
                if (hermit)
                {
                    var prediction = input.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.Prediction, prediction?.RequestKind);
                    Assert.AreEqual(1, prediction.PlayerId);
                    Assert.AreEqual(1, prediction.Amount);
                    Assert.AreEqual(topCard.UID, prediction.OptionUids.Single());
                    input.AnswerManyAt(0);  // 不留顶，将唯一一张置于牌库底。
                }
                JzWmFixture.Settle(game);
                var expectedDeck = hermit ? deck.Skip(1).Append(deck[0]) : deck;
                Assert.IsTrue(expectedDeck.SequenceEqual(game.TurnManager.GetDeckOf(1)), "除隐士预测指定的置底外，牌序应保持");
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone);
                Assert.AreEqual(CardZone.Hand, nonCharacter.CurrentZone);
                Assert.AreEqual(0, input.PendingCount);
                Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM008-BOUNDARY-06782E3BDB")]
        public void TestWM008_只终止真实堆叠中的事务并使其不造成伤害()
        {
            var game = BtFixture.Game();
            var victim = JzWmFixture.Field(game, JzWmFixture.Probe("wm008_victim"));
            victim.SetTapped(true);
            var incoming = BtFixture.Hand(game, "WM007_tianguozhihuo", 2);
            var counter = Hand(game, "WM008");
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(game.PlayerActionService.PlayCard(2, incoming.UID, targetCardUid: victim.UID));
            Assert.AreEqual(CardZone.Stack, incoming.CurrentZone);
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(game.PlayerActionService.PlayCard(1, counter.UID, targetCardUid: victim.UID));
            Assert.AreEqual(CardZone.Hand, counter.CurrentZone);
            Assert.IsTrue(game.PlayerActionService.PlayCard(1, counter.UID, targetCardUid: incoming.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, incoming.CurrentZone);
            Assert.AreEqual(2, incoming.ControllerId);
            Assert.AreEqual(0, victim.Damage);
            Assert.IsTrue(game.StackManager.IsEmpty);
        }

        [Scenario("SCN-WM039-WIRING-A68FB6ABE0")]
        [Scenario("SCN-WM039-BOUNDARY-A68FB6ABE0")]
        [Scenario("SCN-WM040-BOUNDARY-EBBDE4DA06")]
        [Scenario("SCN-WM071-BOUNDARY-0F024F0CBA")]
        [Scenario("SCN-WM082-BOUNDARY-1FFB7E77BB")]
        public void TestWM机动_从对抗前入栈并移动且条件词条只认本方标志()
        {
            foreach (var (id, mark) in new[] { ("WM039", ""), ("WM040", CouncilMarks.Exposed),
                         ("WM071", CouncilMarks.Secret), ("WM082", "") })
            {
                var game = BtFixture.Game();
                var role = JzWmFixture.Field(game, Load(id));
                JzWmFixture.Settle(game);
                string original = role.ZoneDetailId;
                string destination = game.AreaManager.GetOrderedAreaUids().First(a => a != original);
                if (!string.IsNullOrEmpty(mark))
                {
                    CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, mark);
                    JzWmFixture.Invoke(game, "DoPreCombat");
                    Assert.IsFalse(game.StackManager.Entries.Any(e => e.SourceCardUid == role.UID), id + " 敌方标志不提供机动");
                    CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, mark);
                }
                var gateway = TestGateway.InstallAny(game, new AutoAnswerGateway { PreferUid = destination });
                JzWmFixture.Invoke(game, "DoPreCombat");
                var entry = game.StackManager.Entries.Single(e => e.SourceCardUid == role.UID);
                Assert.AreEqual(destination, entry.TargetAreaId, id);
                Assert.AreEqual(original, role.ZoneDetailId, "待响应时还未移动");
                var request = gateway.Requests.FirstOrDefault(r => r.OptionUids.Contains(destination));
                Assert.IsNotNull(request, "实际选择其他地区");
                Assert.IsFalse(request.OptionUids.Contains(original), "不允许原地");
                JzWmFixture.Settle(game);
                Assert.AreEqual(destination, role.ZoneDetailId, id);
            }
        }

        [Scenario("SCN-WM020-WM040-MANEUVER-ONE-PER-HOST")]
        public void TestWM020_印刷机动与结附授予共用一次触发()
        {
            var cases = new[] { ("WM040", false, false, false), ("WM040", false, true, false),
                ("WM040", true, false, false), ("WM039", false, true, false), ("WM040", true, false, true) };
            foreach (var (id, exposed, secret, boardGrant) in cases)
            {
                var game = BtFixture.Game();
                Domains(game);
                var host = JzWmFixture.Field(game, Load(id));
                JzWmFixture.Settle(game);
                var attachment = Hand(game, "WM020");
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, attachment.UID, targetCardUid: host.UID),
                    $"外骨骼应可真实结附于 {id}");
                JzWmFixture.Settle(game);
                Assert.AreEqual(host, attachment.AttachedTo);

                CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed);
                CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);
                if (exposed) CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed);
                if (secret) CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);
                if (boardGrant)
                {
                    // 隐秘与暴露互斥；董事局进场可以在暴露成立时另行授予机动。
                    JzWmFixture.Field(game, Load("JC024"));
                    JzWmFixture.Settle(game);
                    Assert.IsTrue(host.HasKeyword("机动"), "董事局的进场触发应实际授予机动");
                }

                string original = host.ZoneDetailId;
                string destination = game.AreaManager.GetOrderedAreaUids().First(area => area != original);
                TestGateway.InstallAny(game, new AutoAnswerGateway { PreferUid = destination });
                JzWmFixture.Invoke(game, "DoPreCombat");

                bool canManeuver = id == "WM039" || exposed || secret || boardGrant;
                int count = game.StackManager.Entries.Count(entry => entry.SourceCardUid == host.UID
                    && entry.EffectDataEffect?.Timing == EffectTiming.ManeuverTrigger);
                Assert.AreEqual(canManeuver ? 1 : 0, count, $"{id} 本方暴露={exposed}，隐秘={secret}，董事局授予={boardGrant}");
                if (boardGrant)
                    CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed);
                JzWmFixture.Settle(game);
                Assert.AreEqual(canManeuver ? destination : original, host.ZoneDetailId,
                    $"{id} 机动应按合法来源结算；移除暴露也不能取消董事局授予的机动");
            }
        }

        [Scenario("SCN-WM056-BOUNDARY-B0A1A212DE")]
        public void TestWM056_相邻地区只搬实际本方标志并按回合限制发动()
        {
            foreach (bool ownMark in new[] { false, true })
            {
                var game = BtFixture.Game();
                var source = JzWmFixture.Field(game, Load("WM056"));
                var effect = Effect(source, "WM056_1_MoveAdjacentPowerMark");
                string here = source.ZoneDetailId, other = JzWmFixture.Area(game, 1);
                int markSeat = ownMark ? 1 : 2;
                game.AreaManager.AddPowerMark(other, markSeat, 1);
                Assert.IsFalse(game.PlayerActionService.ActivateAbility(source, effect, null, -1, null, here));
                int mana = game.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, null, -1, null, other));
                Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(1, game.AreaManager.GetPowerMark(other, markSeat), "响应前仍在来源地区");
                JzWmFixture.Settle(game);
                Assert.AreEqual(ownMark ? 1 : 0, game.AreaManager.GetPowerMark(here, 1));
                Assert.AreEqual(ownMark ? 0 : 1, game.AreaManager.GetPowerMark(other, markSeat));
                Assert.IsFalse(source.IsTapped);
                BtFixture.Action(game);
                Assert.IsFalse(game.PlayerActionService.ActivateAbility(source, effect, null, -1, null, other), "同一版本同一回合至多一次");
                game.TurnManager.NextTurn();
                BtFixture.Action(game);
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, null, -1, null, other), "下一回合可再发动");
                JzWmFixture.Settle(game);
            }
        }

        [Scenario("SCN-WM078-BOUNDARY-9A62C58FBF", "TURN_INSTANCE_LIMIT")]
        public void TestWM078_同回合移动耗费两点且仅在实例换版或新回合刷新()
        {
            var game = BtFixture.Game();
            string first = JzWmFixture.Area(game), second = JzWmFixture.Area(game, 1);
            var source = JzWmFixture.Field(game, Load("WM078"));
            var effect = Effect(source, "WM078_3_MoveAdjacentOncePerTurn");
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(source, effect, null, -1, null, first));
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, null, -1, null, second));
            Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(first, source.ZoneDetailId);
            JzWmFixture.Settle(game);
            Assert.AreEqual(second, source.ZoneDetailId);
            BtFixture.Action(game);
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(source, effect, null, -1, null, first));
            int version = source.VersionId;
            game.ZoneManager.MoveToHand(source, 1);
            game.ZoneManager.MoveToArea(source, second, 1);
            Assert.AreNotEqual(version, source.VersionId);
            BtFixture.Action(game);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, null, -1, null, first));
            JzWmFixture.Settle(game);
            Assert.AreEqual(first, source.ZoneDetailId);
            game.TurnManager.NextTurn();
            BtFixture.Action(game);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, null, -1, null, second));
            JzWmFixture.Settle(game);
            Assert.AreEqual(second, source.ZoneDetailId);
        }

        [Scenario("SCN-WM034-BOUNDARY-D0F670EC36")]
        public void TestWM034_只能花自己时间标志且响应后消灭其他双方角色()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, Load("WM034"));
            JzWmFixture.Settle(game);
            var ally = JzWmFixture.Field(game, JzWmFixture.Probe("wm034_ally"));
            var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("wm034_enemy"), 2, 1);
            game.CardManager.AddCounter(ally, "时间标志", 1);
            game.CardManager.RemoveCounter(source, "时间标志", 1);
            var effect = Effect(source, "WM034_3_DestroyAllOthers");
            BtFixture.Action(game);
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(source, effect, null, -1, null, null, ally.UID));
            Assert.IsFalse(source.IsTapped);
            Assert.AreEqual(1, ally.Counters["时间标志"]);
            game.CardManager.AddCounter(source, "时间标志", 1);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, effect, null, -1, null, null, source.UID));
            Assert.IsTrue(source.IsTapped);
            Assert.IsFalse(source.Counters.ContainsKey("时间标志"));
            Assert.AreEqual(CardZone.AreaZone, ally.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, ally.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, enemy.CurrentZone);
        }

        [Scenario("SCN-WM033-BOUNDARY-D41E9868BC", "TURN_INSTANCE_LIMIT")]
        public void TestWM033_仅以本卡时间标志付费且每版每回合只从本方墓地取回法术或灾难()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, Load("WM033"));
            JzWmFixture.Settle(game);
            var ally = JzWmFixture.Field(game, JzWmFixture.Probe("wm033_ally"));
            var disaster = BtFixture.Hand(game, "WM009_chenguichen");
            var opposingDisaster = BtFixture.Hand(game, "WM009_chenguichen", 2);
            var nonSpell = BtFixture.Hand(game, "WM004_xiangweizhuanhuashi");
            game.ZoneManager.MoveToGraveyard(disaster, 1);
            game.ZoneManager.MoveToGraveyard(opposingDisaster, 2);
            game.ZoneManager.MoveToGraveyard(nonSpell, 1);
            game.CardManager.AddCounter(ally, "时间标志", 1);
            game.CardManager.RemoveCounter(source, "时间标志", 1);
            var ability = Effect(source, "WM033_3_RemoveTimeToRecoverSpell");
            BtFixture.Action(game);
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(source, ability, disaster, -1, null, null, ally.UID),
                "其他角色上的标志不能代付");
            Assert.AreEqual(1, ally.Counters["时间标志"]);
            Assert.IsTrue(game.StackManager.IsEmpty);

            game.CardManager.AddCounter(source, "时间标志", 2);
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(source, ability, opposingDisaster));
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(source, ability, nonSpell));
            Assert.AreEqual(2, source.Counters["时间标志"]);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, ability, disaster));
            Assert.AreEqual(1, source.Counters["时间标志"]);
            Assert.AreEqual(CardZone.Graveyard, disaster.CurrentZone, "等待结算时仍在墓地");
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, disaster.CurrentZone);
            game.ZoneManager.MoveToGraveyard(disaster, 1);
            BtFixture.Action(game);
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(source, ability, disaster));
            Assert.AreEqual(1, source.Counters["时间标志"]);

            game.ZoneManager.MoveToHand(source, 1);
            game.ZoneManager.MoveToArea(source, JzWmFixture.Area(game), 1);
            JzWmFixture.Settle(game);
            BtFixture.Action(game);
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, ability, disaster));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Hand, disaster.CurrentZone);
        }

        [Scenario("SCN-WM-PUBLIC-DEPLOY")]
        public void TestWM001_WM013_WM029_真实公开派遣被拒且不扣费()
        {
            foreach (string id in new[] { "WM001", "WM013", "WM029" })
            {
                var g = BtFixture.Game(); var c = Hand(g, id); int mana = g.PlayerManager.GetAvailableMana(1);
                Assert.IsFalse(g.PlayerActionService.DeployCovert(1, c.UID, JzWmFixture.Area(g)), id);
                Assert.AreEqual(CardZone.Hand, c.CurrentZone, id);
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1), id);
                var ordinary = Hand(g, "WM004");
                Assert.IsTrue(g.PlayerActionService.DeployCovert(1, ordinary.UID, JzWmFixture.Area(g)), "不误拦普通卡且未消耗派遣次数");
            }
        }

        [Scenario("SCN-WM-NONASSET-REAL-ACTION")]
        public void TestWM非资产_逐卡建立资产入口拒绝且不误拦普通牌()
        {
            foreach (string id in new[] { "WM008", "WM009", "WM010", "WM036", "WM051", "WM053",
                "WM061", "WM072", "WM075", "WM083", "WM087", "WM088", "WM089" })
            {
                var g = BtFixture.Game(); var c = Hand(g, id);
                int count = g.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count;
                Assert.IsFalse(g.PlayerActionService.EstablishAsset(1, c.UID), id);
                Assert.AreEqual(CardZone.Hand, c.CurrentZone, id);
                Assert.AreEqual(count, g.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).Count, id);
                var ordinary = Hand(g, "WM004");
                Assert.IsTrue(g.PlayerActionService.EstablishAsset(1, ordinary.UID), "不误拦普通牌");
            }
        }

        [Scenario("SCN-WM052-UNWRITTEN-NONASSET")]
        public void TestWM052_卡文未写非资产必须允许真实建立资产()
        {
            var g = BtFixture.Game(); var c = Hand(g, "WM052");
            Assert.IsTrue(g.PlayerActionService.EstablishAsset(1, c.UID), "当前真实卡文没有非资产，不能照抄旧脚本补限制");
            Assert.AreEqual(CardZone.AssetZone, c.CurrentZone);
        }

        [Scenario("SCN-WM001-ENTER-DISCARD-PENDING")]
        public void TestWM001_真实进场抓牌后等弃牌回答且只执行一次()
        {
            var g = BtFixture.Game(); var gw = TestGateway.InstallAny(g, new PendingGateway());
            int before = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            var c = JzWmFixture.Field(g, Load("WM001")); Top(g);
            Assert.AreEqual(1, gw.PendingCount, "必须真实挂起弃牌请求");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, req.RequestKind);
            Assert.IsTrue(req.ForceChoice, "卡文没有可以，弃一张必须作答");
            Assert.AreEqual(1, req.PlayerId);
            Assert.AreEqual(before + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "先抓一张再选弃牌");
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone);
            gw.AnswerAt(0, req.OptionUids[0]); Tick(g);
            Assert.AreEqual(before, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            Assert.IsFalse(g.EffectEngine.HasPendingInput);
        }

        [Scenario("SCN-WM001-ENTER-DRAW-BLOCKED-NO-DISCARD")]
        public void TestWM001_愿景阻止实际抓牌时保留原有手牌()
        {
            var game = BtFixture.Game();
            var vision = BtFixture.Hand(game, "BQ015_yuanjing");
            Assert.IsTrue(game.TurnManager.PlayCard(1, vision.UID, freePlay: true));
            JzWmFixture.Settle(game);
            Assert.IsTrue(game.EffectEngine.IsPlayerDrawBlocked(1));
            var top = CouncilMarks.GetCouncil(game.ZoneManager, 1).SealedCards[0];
            game.TurnManager.ReturnCardToDeck(top, 1, toTop: true);

            var student = Hand(game, "WM001");
            var retained = Hand(game, "WM004");
            int handBefore = game.TurnManager.GetHandOf(1).Count;
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            BtFixture.Action(game);
            Assert.IsTrue(game.TurnManager.PlayCard(1, student.UID, JzWmFixture.Area(game), freePlay: true));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, student.CurrentZone);
            Assert.AreEqual(CardZone.Deck, top.CurrentZone);
            Assert.AreEqual(CardZone.Hand, retained.CurrentZone);
            Assert.AreEqual(handBefore - 1, game.TurnManager.GetHandOf(1).Count);
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.SelectHandCard));
        }

        [Scenario("SCN-WM003-CONDITIONAL-PUBLIC-DEPLOY")]
        [Scenario("SCN-WM040-BOUNDARY-3E2CBBE3C3")]
        [Scenario("SCN-WM050-BOUNDARY-AC6E27BF8E")]
        [Scenario("SCN-WM060-BOUNDARY-69ABDFA68F")]
        [Scenario("SCN-WM003-BOUNDARY-B713E90B47")]
        [Scenario("SCN-WM023-BOUNDARY-C5CFF3EB95")]
        [Scenario("SCN-WM049-BOUNDARY-D63EA7C38C")]
        public void TestWM003_有暴露才禁止真实暗藏派遣()
        {
            var clientCards = new Script.Net.Godot.NetClientCardManager();
            var clientZones = new ZoneManager();
            try
            {
                clientZones.Initialize(clientCards, null);
                clientCards.SetZoneManager(clientZones);
                foreach (string id in new[] { "WM003", "WM023", "WM040", "WM049", "WM050", "WM060" })
                {
                    var game = BtFixture.Game();
                    var source = Hand(game, id);
                    var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                    Assert.IsNotNull(council, "真实秘社承载暴露标志");
                    Assert.IsTrue(game.TurnManager.CanDeployCovert(source), id);

                    // 用投影状态重建另一个卡片管理器时，也应读取该视角最新的本方标志。
                    game.CardManager.AddCounter(council, CouncilMarks.Exposed, 1);
                    clientZones.ApplySnapshot(game.BuildSnapshotFor(1).Zones
                        .Where(c => c.Uid == source.UID || c.Uid == council.UID).ToList());
                    var projectedCard = clientCards.GetInstance(source.UID);
                    Assert.IsNotNull(projectedCard);
                    Assert.IsFalse(DeployCovertEligibility.IsEligible(projectedCard), id + " 客户端有暴露时不可派遣");

                    int mana = game.PlayerManager.GetAvailableMana(1);
                    Assert.IsFalse(game.PlayerActionService.DeployCovert(1, source.UID, JzWmFixture.Area(game)), id);
                    Assert.AreEqual(CardZone.Hand, source.CurrentZone);
                    Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));

                    game.CardManager.RemoveCounter(council, CouncilMarks.Exposed, 1);
                    clientZones.ApplySnapshot(game.BuildSnapshotFor(1).Zones
                        .Where(c => c.Uid == source.UID || c.Uid == council.UID).ToList());
                    Assert.IsTrue(DeployCovertEligibility.IsEligible(clientCards.GetInstance(source.UID)), id + " 暴露撤销后投影恢复");
                    Assert.IsTrue(game.PlayerActionService.DeployCovert(1, source.UID, JzWmFixture.Area(game)), id);
                    Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
                    Assert.IsTrue(source.IsCovert);
                }
            }
            finally
            {
                clientZones.Free();
                clientCards.Free();
            }
        }

        [Scenario("SCN-WM041-PLAY-ACTIVE-PUBLIC")]
        [Scenario("SCN-WM041-BOUNDARY-DA4D91487B")]
        public void TestWM041_只响应打出时确实公开的角色()
        {
            foreach (var (id, exposed, expected) in new[]
            {
                ("WM003", false, false), ("WM040", true, true), ("WM050", false, false),
                ("WM050", true, true), ("WM001", false, true),
            })
            {
                var game = BtFixture.Game();
                Domains(game);
                Domains(game);
                var watcher = JzWmFixture.Field(game, Load("WM041"));
                Tick(game);
                if (exposed) CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed);
                var role = Hand(game, id);
                BtFixture.Action(game);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, role.UID, JzWmFixture.Area(game)), id);
                Assert.AreEqual(expected, game.StackManager.Entries.Any(e => e.SourceCardUid == watcher.UID
                    && e.EffectDataEffect?.EffectId == "WM041_4_ExposedOnPublicCharacterPlay"), id);
                if (expected)
                {
                    int before = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed);
                    int hand = game.TurnManager.GetHandOf(1).Count;
                    Assert.AreEqual(watcher.UID, game.StackManager.Top?.SourceCardUid);
                    Top(game);
                    Assert.AreEqual(before + 1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed), id);
                    Assert.AreEqual(hand + 1, game.TurnManager.GetHandOf(1).Count, id);
                }
                Tick(game);
            }
        }

        // 双方各选实际手牌，获胜者选奖励；下个请求交由卡片能力处理。
        internal static void FinishDuel(PendingGateway gateway, CardInstance left, CardInstance right)
        {
            foreach (var shown in new[] { left, right })
            {
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, request?.RequestKind);
                Assert.IsTrue(request.OptionUids.Contains(shown.UID));
                gateway.AnswerAt(0, shown.UID);
            }
            var reward = gateway.PendingRequestAt(0);
            if (reward?.RequestKind == ChoiceRequest.Kind.ForceChoice)
                gateway.AnswerAt(0, reward.OptionUids[0]);
        }

        private static CardInstance AttachFireSuppression(GameInitializer game)
        {
            var source = game.CardManager.CreateCardInstance(Load("WM019"), 1);
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            game.ZoneManager.AttachAndRegister(source, council);
            return source;
        }

        [Scenario("SCN-WM019-ATTACHED-CHARACTER-CURRENT-BLADES")]
        public void TestWM019_附属区正面角色的黑白刀同时计入且纯附属不计()
        {
            var game = BtFixture.Game();
            var source = AttachFireSuppression(game);
            var child = game.CardManager.CreateCardInstance(Load("JZ072"), 1);
            game.ZoneManager.AttachAndRegister(child, null, JzWmFixture.Area(game));
            game.CardManager.AddCounter(child, "白刀", 1);
            game.CardManager.AddCounter(child, "黑刀", 1);
            var foe = JzWmFixture.Field(game, JzWmFixture.Probe("wm019-one-blade"), 2);
            game.CardManager.AddCounter(foe, "白刀", 1);
            var plain = game.CardManager.CreateCardInstance(Load("XG028"), 2);
            game.ZoneManager.AttachAndRegister(plain, null, JzWmFixture.Area(game));
            game.CardManager.AddCounter(plain, "黑刀", 1);
            int hand = game.TurnManager.GetHandOf(1).Count;
            game.TurnManager.EmitPoints.OnTurnStarted();
            BtFixture.AssertStacked(game, source);
            JzWmFixture.Settle(game);
            Assert.AreEqual(hand + 1, game.TurnManager.GetHandOf(1).Count, "角色刀数二比一，走抓牌分支");
        }

        [Scenario("SCN-WM019-BOUNDARY-0104B20AB3")]
        public void TestWM019_图标较多只入栈抓牌且结算沿用触发时分支()
        {
            var game = BtFixture.Game();
            var source = AttachFireSuppression(game);
            var friendly = JzWmFixture.Field(game, JzWmFixture.Probe("wm019-more"));
            game.CardManager.AddCounter(friendly, "白刀", 1);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            int hand = game.TurnManager.GetHandOf(1).Count;
            int mana = game.PlayerManager.GetAvailableMana(1);
            game.TurnManager.EmitPoints.OnTurnStarted();

            BtFixture.AssertStacked(game, source);
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.SelectTarget));
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.ForceChoice));
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.SelectEffectMode));
            game.ZoneManager.MoveToHand(friendly, 1);
            hand++;
            JzWmFixture.Settle(game);
            Assert.AreEqual(hand + 1, game.TurnManager.GetHandOf(1).Count);
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
        }

        [Scenario("SCN-WM019-PAY-BEFORE-STACK")]
        public void TestWM019_图标相等或较少先选目标再确认支付且拒付不入栈()
        {
            foreach (bool pay in new[] { true, false })
            {
                var game = BtFixture.Game();
                var source = AttachFireSuppression(game);
                var target = JzWmFixture.Field(game, JzWmFixture.Probe("wm019-target"));
                var another = JzWmFixture.Field(game, JzWmFixture.Probe("wm019-another"));
                var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("wm019-enemy"), 2);
                if (!pay) game.CardManager.AddCounter(enemy, "黑刀", 1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                int mana = game.PlayerManager.GetAvailableMana(1);
                int hand = game.TurnManager.GetHandOf(1).Count;
                game.TurnManager.EmitPoints.OnTurnStarted();

                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
                Assert.IsTrue(request.OptionUids.ToHashSet().SetEquals(new[] { target.UID, another.UID }));
                Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.ForceChoice));
                Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.SelectEffectMode));
                Assert.IsTrue(game.StackManager.IsEmpty);
                gateway.AnswerAt(0, another.UID);

                request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, request?.RequestKind);
                Assert.IsTrue(request.OptionLabels.SequenceEqual(new[] { "支付 2", "不支付" }));
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
                Assert.IsTrue(game.StackManager.IsEmpty);
                gateway.AnswerAt(0, request.OptionUids[pay ? 0 : 1]);
                Assert.AreEqual(mana - (pay ? 2 : 0), game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(!pay, game.StackManager.IsEmpty);
                Assert.IsFalse(another.Counters.ContainsKey("黑刀"));
                if (pay)
                {
                    BtFixture.AssertStacked(game, source);
                    game.CardManager.AddCounter(target, "白刀", 1);
                }
                JzWmFixture.Settle(game);
                Assert.AreEqual(pay ? 1 : 0, another.Counters.TryGetValue("黑刀", out int count) ? count : 0);
                Assert.IsFalse(target.Counters.ContainsKey("黑刀"));
                Assert.AreEqual(hand, game.TurnManager.GetHandOf(1).Count);
            }
        }

        [Scenario("SCN-WM022-BOUNDARY-735B9C3C84")]
        [Scenario("SCN-WM022-BOUNDARY-49C345C620")]
        public void TestWM022_真实现身赢得隐抗后可让自己或对手自选弃牌()
        {
            foreach (int targetSeat in new[] { 1, 2 })
            {
                var game = BtFixture.Game();
                var source = game.CardManager.CreateCardInstance(Load("WM022"), 1);
                source.SetCovert(true);
                game.ZoneManager.MoveToArea(source, JzWmFixture.Area(game), 1);
                var (high, low) = DealWm022DuelHands(game);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendPlayer = true });
                game.CardManager.RevealCard(source);
                BtFixture.AssertStacked(game, source);
                Top(game);
                FinishDuel(gateway, high, low);

                var choosePlayer = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, choosePlayer?.RequestKind);
                Assert.AreEqual(1, choosePlayer.PlayerId);
                Assert.IsTrue(choosePlayer.OptionPlayerIds.ToHashSet().SetEquals(new[] { 1, 2 }));
                gateway.AnswerPlayerAt(0, targetSeat);
                BtFixture.AssertStacked(game, source);
                Top(game);

                var discard = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, discard?.RequestKind);
                Assert.AreEqual(targetSeat, discard.PlayerId);
                var otherHand = game.TurnManager.GetHandOf(3 - targetSeat);
                int otherCount = otherHand.Count;
                Assert.IsFalse(discard.OptionUids.Any(uid => otherHand.Any(card => card.UID == uid)));
                var chosen = game.CardManager.GetInstance(discard.OptionUids.Last());
                gateway.AnswerAt(0, chosen.UID);
                Tick(game);
                Assert.AreEqual(CardZone.Graveyard, chosen.CurrentZone);
                Assert.AreEqual(otherCount, game.TurnManager.GetHandOf(3 - targetSeat).Count);

                var (nextHigh, nextLow) = DealWm022DuelHands(game);
                game.EffectEngine.ResolveEffect(Effect(source, "WM022_1_UncoverSecretDuel"), source, null);
                FinishDuel(gateway, nextHigh, nextLow);
                Assert.AreEqual(1, gateway.CountOf(ChoiceRequest.Kind.SelectPlayer));
                Assert.IsTrue(game.StackManager.IsEmpty);
            }
        }

        private static (CardInstance High, CardInstance Low) DealWm022DuelHands(GameInitializer game)
        {
            var highTemplate = JzWmFixture.Probe("wm022-high");
            highTemplate.Cost = 9;
            var high = game.CardManager.CreateCardInstance(highTemplate, 1);
            var low = game.CardManager.CreateCardInstance(JzWmFixture.Probe("wm022-low"), 2);
            game.ZoneManager.MoveToHand(high, 1);
            game.ZoneManager.MoveToHand(low, 2);
            return (high, low);
        }

        [Scenario("SCN-WM022-BOUNDARY-49C345C620")]
        public void TestWM022_本方已获胜过则随后现身再获胜不触发弃牌()
        {
            var game = BtFixture.Game();
            var source = game.CardManager.CreateCardInstance(Load("WM022"), 1);
            var initiator = JzWmFixture.Field(game, JzWmFixture.Probe("wm022-duel-initiator"));
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendPlayer = true });
            var (firstHigh, firstLow) = DealWm022DuelHands(game);
            game.EffectEngine.ResolveEffect(Effect(source, "WM022_1_UncoverSecretDuel"), initiator, null);
            FinishDuel(gateway, firstHigh, firstLow);
            Assert.IsTrue(game.EffectEngine.HasWonSecretDuelThisTurn(1));

            source.SetCovert(true);
            game.ZoneManager.MoveToArea(source, JzWmFixture.Area(game), 1);
            var (nextHigh, nextLow) = DealWm022DuelHands(game);
            game.CardManager.RevealCard(source);
            BtFixture.AssertStacked(game, source);
            Top(game);
            FinishDuel(gateway, nextHigh, nextLow);
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.SelectPlayer));
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.IsTrue(game.StackManager.IsEmpty);
        }

        [Scenario("SCN-WM016-REAL-DUEL-TARGETS")]
        [Scenario("SCN-WM016-BOUNDARY-2A366692D5")]
        public void TestWM016_实际展示后仅猎手或仙灵可选且结算复检()
        {
            foreach (string pick in new[] { "猎手", "仙灵", "普通", "变类" })
            {
                var game = BtFixture.Game();
                var hunter = JzWmFixture.Field(game, JzWmFixture.Probe("wm016-hunter", "猎手"));
                var fairy = JzWmFixture.Field(game, JzWmFixture.Probe("wm016-fairy", "仙灵"), 2, 1);
                var plain = JzWmFixture.Field(game, JzWmFixture.Probe("wm016-plain"), 2);
                var card = Hand(game, "WM016");
                var other = game.TurnManager.GetHandOf(2)[0];
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                game.EffectEngine.ResolveEffect(new EffectData
                {
                    Actions = new Godot.Collections.Array<EffectAction> { new EffectAction { Verb = ActionVerb.SecretDuel } },
                }, hunter, null);
                FinishDuel(gateway, card, other);
                Assert.AreEqual(CardZone.Deck, card.CurrentZone, "展示牌先归位");
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
                Assert.AreEqual(1, request.PlayerId);
                Assert.IsTrue(request.OptionUids.Contains(hunter.UID));
                Assert.IsTrue(request.OptionUids.Contains(fairy.UID));
                Assert.IsFalse(request.OptionUids.Contains(plain.UID));
                var chosen = pick == "普通" ? plain : pick == "仙灵" ? fairy : hunter;
                gateway.AnswerAt(0, chosen.UID);
                Assert.AreEqual(pick != "普通", game.StackManager.Entries.Any(e => e.SourceCardUid == card.UID),
                    "权威提交拒绝候选外的普通角色");
                if (pick == "变类")
                    hunter.ExternalSubCategoryOverride = (_, name) => name == "猎手" ? SubCategoryOverride.Removed : SubCategoryOverride.None;
                Tick(game);
                Assert.AreEqual(pick is "猎手" or "仙灵" ? 1 : 0, chosen.FirstStrikeInvestigationTotal);
                game.EffectEngine.ExpireTurnEndEffects(int.MaxValue);
                Assert.AreEqual(0, chosen.FirstStrikeInvestigationTotal, "白眼在回合末撤销");
            }
        }

        [Scenario("SCN-WM016-BOUNDARY-0A6B1738AB")]
        public void TestWM016_被弃时仅本方秘社有隐秘才触发传闻()
        {
            foreach (bool marked in new[] { false, true })
            {
                var game = BtFixture.Game();
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("wm016-famous-host"));
                var source = Hand(game, "WM016");
                CouncilMarks.Add(game.ZoneManager, game.CardManager, marked ? 1 : 2, CouncilMarks.Secret);
                game.TurnManager.DiscardCards(1, new System.Collections.Generic.List<CardInstance> { source }, causePlayerId: 2, byEffect: true);
                Assert.AreEqual(marked, game.StackManager.Entries.Any(e => e.SourceCardUid == source.UID));
                Tick(game);
                Assert.AreEqual(marked ? CardZone.SealedZone : CardZone.Graveyard, source.CurrentZone);
                Assert.AreEqual(marked, host.SealedCards.Contains(source));
            }
        }

        [Scenario("SCN-WM016-BOUNDARY-6F3CEAB719")]
        public void TestWM016_目标秘社有零一三枚时最多移除两枚()
        {
            foreach (int marks in new[] { 0, 1, 3 })
            {
                var game = BtFixture.Game();
                var source = Hand(game, "WM016");
                var friendly = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var opposing = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);
                if (marks > 0) CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret, marks);
                Assert.IsTrue(game.PlayerActionService.PlayCard(1, source.UID, targetCardUid: opposing.UID));
                Tick(game);
                Assert.AreEqual(System.Math.Max(0, marks - 2), CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret));
                Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret));
                Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
            }
        }

        [Scenario("SCN-WM041-BOUNDARY-C934A91296")]
        [Scenario("SCN-WM041-BOUNDARY-B53C25DCAC")]
        public void TestWM041_领袖名额共享且声望只随本方暴露变化()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, Load("WM041"));
            Assert.IsTrue(source.HasActiveKeyword("领袖"));
            Assert.IsFalse(source.HasActiveKeyword("声望"));
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed);
            Assert.IsFalse(source.HasActiveKeyword("声望"));
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed);
            Assert.IsTrue(source.HasActiveKeyword("声望"));
            game.CardManager.RemoveCounter(CouncilMarks.GetCouncil(game.ZoneManager, 1), CouncilMarks.Exposed, 1);
            Assert.IsFalse(source.HasActiveKeyword("声望"));
            source.SetTapped(true);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var other = JzWmFixture.Field(game, Load("JC011"));
            Assert.IsTrue(other.PlayerTemplate.HasInherentKeyword("领袖"));
            var request = gateway.PendingRequestAt(0);
            Assert.IsTrue(request.OptionUids.Contains(source.UID) && request.OptionUids.Contains(other.UID));
            gateway.AnswerAt(0, other.UID);
            Assert.AreEqual(CardZone.AreaZone, source.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, other.CurrentZone);
        }

        [Scenario("SCN-WM057-BOUNDARY-B9DBEAE2AE")]
        public void TestWM057_敌方有自己的隐秘方可付费发动()
        {
            var game = BtFixture.Game();
            var source = JzWmFixture.Field(game, Load("WM057"));
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            var ability = Effect(source, "WM057_1_SecretDuelBothSides");
            int firstMana = game.PlayerManager.GetAvailableMana(1);
            int secondMana = game.PlayerManager.GetAvailableMana(2);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret);
            Assert.IsFalse(game.EffectEngine.ActivateAbility(source, ability, null));
            Assert.IsFalse(source.IsTapped);
            Assert.AreEqual(secondMana, game.PlayerManager.GetAvailableMana(2));
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret);
            Assert.IsTrue(game.EffectEngine.ActivateAbility(source, ability, null));
            Assert.IsTrue(source.IsTapped);
            Assert.AreEqual(firstMana, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(secondMana - 2, game.PlayerManager.GetAvailableMana(2));
            Assert.AreEqual(source.UID, game.StackManager.Top?.SourceCardUid);
        }

        [Scenario("SCN-WM057-WIN-PRIVATE-INSPECTION")]
        [Scenario("SCN-WM057-BOUNDARY-03BA489D4D")]
        [Scenario("SCN-WM057-LOST-INSPECTION-STILL-CURBS")]
        public void TestWM057_胜后可选保密计划或暗藏者且只对选择者检视()
        {
            foreach (string selection in new[] { "计划", "暗藏者", "放弃", "已展示" })
            {
                var game = BtFixture.Game();
                var source = JzWmFixture.Field(game, Load("WM057"));
                var covert = JzWmFixture.Field(game, JzWmFixture.Probe("wm057-covert"), 2);
                covert.SetCovert(true);
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                var plan = game.CardManager.CreateCardInstance(Load("WM010"), 2);
                var faceUp = game.CardManager.CreateCardInstance(Load("WM010"), 2);
                game.ZoneManager.AttachAndRegister(plan, council);
                game.ZoneManager.AttachAndRegister(faceUp, council);
                SecretPlanRule.SetFaceDown(plan, true, "测试秘密计划");
                string hiddenUid = SnapshotFilter.MakeHiddenRef(ZoneManager.ProjectCard(plan, CardZone.AttachedZone, -1), 0).Uid;
                Assert.IsTrue(game.BuildSnapshotFor(1).Zones.Any(c => c.Uid == hiddenUid && c.IsHidden && c.TemplateUid == null));
                Assert.IsFalse(game.PlayerActionService.InspectByHover(1, plan.UID), "普通悬浮权限仍拒绝");

                var leftTemplate = JzWmFixture.Probe("wm057-high");
                leftTemplate.SecretValue = 100;
                var left = game.CardManager.CreateCardInstance(leftTemplate, 1);
                game.ZoneManager.MoveToHand(left, 1);
                var right = game.TurnManager.GetHandOf(2)[0];
                string area = JzWmFixture.Area(game);
                game.AreaManager.AddPowerMark(area, 2, 1);
                BtFixture.Action(game);
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });
                Assert.IsTrue(game.EffectEngine.ActivateAbility(source, Effect(source, "WM057_1_SecretDuelBothSides"), null));
                Top(game);
                FinishDuel(gateway, left, right);
                var request = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, request?.RequestKind);
                Assert.AreEqual(1, request.PlayerId);
                Assert.IsTrue(request.OptionUids.Contains(hiddenUid));
                Assert.IsTrue(request.OptionUids.Contains(covert.UID));
                Assert.IsFalse(request.OptionUids.Contains(plan.UID) || request.OptionUids.Contains(faceUp.UID));
                Assert.AreEqual(0, request.OptionCardRefs.Count, "选目标时不能提前发牌面");

                var selected = selection == "暗藏者" ? covert : plan;
                gateway.AnswerAt(0, selected == plan ? hiddenUid : covert.UID);
                Assert.AreEqual(selected.UID, game.StackManager.Top?.TargetCardUid, "占位回包锁定真实实例");
                if (selection == "已展示") SecretPlanRule.SetFaceDown(plan, false, "响应展示");
                Top(game);
                if (selection == "已展示")
                {
                    Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 2), "可选检视目标丢失时，先行遏制仍须结算");
                    Assert.AreEqual(0, gateway.PendingCount, "结算失去目标时不能检视");
                    Assert.IsFalse(game.TurnManager.IsAtomicLocked);
                    continue;
                }
                Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 2), "先遏制，后检视");
                var optional = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, optional?.RequestKind);
                gateway.AnswerAt(0, optional.OptionUids[selection == "放弃" ? 1 : 0]);
                var inspect = gateway.PendingRequestAt(0);
                if (selection == "放弃")
                {
                    Assert.IsNull(inspect, "放弃时没有检视");
                }
                else
                {
                    Assert.AreEqual(ChoiceRequest.Kind.InspectCards, inspect?.RequestKind);
                    Assert.AreEqual(1, inspect.PlayerId);
                    Assert.AreEqual(selected.PlayerTemplate.UID, inspect.OptionCardRefs.Single().TemplateUid);
                    if (selected == plan)
                        Assert.IsTrue(game.BuildSnapshotFor(1).Zones.Any(c => c.Uid == hiddenUid && c.TemplateUid == null));
                    gateway.AnswerAt(0, selected.UID);
                }
                Assert.IsFalse(game.EffectEngine.HasPendingInput);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
                Assert.IsFalse(game.PlayerActionService.InspectByHover(1, plan.UID));
            }
        }

        [Scenario("SCN-WM003-SEARCH-PAYMENT-PENDING")]
        public void TestWM003_真实发动入栈前付五费横置检索挂起不提前抓牌()
        {
            var g = BtFixture.Game(); var c = JzWmFixture.Field(g, Load("WM003"));
            int mana = g.PlayerManager.GetAvailableMana(1), hand = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            Assert.IsTrue(g.EffectEngine.ActivateAbility(c, Effect(c, "WM003_2_SearchOneToHand"), null));
            Assert.IsTrue(c.IsTapped); Assert.AreEqual(mana - 5, g.PlayerManager.GetAvailableMana(1));
            BtFixture.AssertStacked(g, c); Top(g);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, gw.PendingRequestAt(0).RequestKind);
            Assert.IsTrue(gw.PendingRequestAt(0).ForceChoice, "寻找一张，不是可以寻找");
            Assert.AreEqual(hand, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            string chosen = gw.PendingRequestAt(0).OptionUids[0]; gw.AnswerManyAt(0, new[] { chosen }); Tick(g);
            Assert.IsTrue(g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Any(x => x.UID == chosen));
            Assert.AreEqual(hand + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            Assert.IsFalse(g.EffectEngine.HasPendingInput);
        }

        [Scenario("SCN-WM011-TAP-TEMP-MANA")]
        public void TestWM011_真实激活横置支付在入栈前临时费用在结算后()
        {
            var g = BtFixture.Game(); var c = JzWmFixture.Field(g, Load("WM011"));
            Assert.IsTrue(c.IsTapped, "迟缓进场横置"); c.SetTapped(false);
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(c, Effect(c, "WM011_2_TapForTemporaryMana"), null));
            Assert.IsTrue(c.IsTapped); Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
            BtFixture.AssertStacked(g, c); Tick(g);
            Assert.AreEqual(mana + 1, g.PlayerManager.GetAvailableMana(1));
        }

        [Scenario("SCN-WM013-MOVE-AUTHORITY")]
        public void TestWM013_真实双移动拒绝自身敌方和远处对象且不支付()
        {
            foreach (int mode in new[] { 0, 1, 2, 3 })
            {
                var g = BtFixture.Game(); var c = JzWmFixture.Field(g, Load("WM013"));
                var target = mode == 0 ? c : JzWmFixture.Field(g, JzWmFixture.Probe("wm-move"), mode == 1 ? 2 : 1, mode == 2 ? 1 : 0);
                string destination = JzWmFixture.Area(g, 1); int mana = g.PlayerManager.GetAvailableMana(1);
                bool accepted = g.EffectEngine.ActivateAbility(c, Effect(c, "WM013_3_MoveSelfAndAllyToAdjacent"), target, -1, null, destination);
                Assert.AreEqual(mode == 3, accepted, "只有本地区另一个本方角色合法，mode=" + mode);
                if (!accepted) { Assert.IsFalse(c.IsTapped); Assert.IsTrue(g.StackManager.IsEmpty); }
                else { Tick(g); Assert.AreEqual(destination, c.ZoneDetailId); Assert.AreEqual(destination, target.ZoneDetailId); }
                Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
            }
        }

        [Scenario("SCN-WM013-MOVE-POSITIVE")]
        public void TestWM013_真实双移动合法正例独立验证()
        {
            var g = BtFixture.Game(); var c = JzWmFixture.Field(g, Load("WM013"));
            var target = JzWmFixture.Field(g, JzWmFixture.Probe("wm-legal-ally"));
            string destination = JzWmFixture.Area(g, 1);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(c, Effect(c, "WM013_3_MoveSelfAndAllyToAdjacent"), target, -1, null, destination));
            Tick(g); Assert.AreEqual(destination, c.ZoneDetailId); Assert.AreEqual(destination, target.ZoneDetailId);
        }

        [Scenario("SCN-WM031-REAL-FIRST-MARKER")]
        public void TestWM031_真实脚本同回合两个标志先后入场只收集首次一次()
        {
            var g = BtFixture.Game();
            foreach (string area in g.AreaManager.GetOrderedAreaUids())
            {
                var neighbour = g.CardManager.CreateCardInstance(JzWmFixture.Probe("wm-first-neighbour"), 2);
                g.ZoneManager.MoveToArea(neighbour, area, 2);
            }
            var c = JzWmFixture.Field(g, Load("WM031")); Assert.AreEqual(CardZone.AreaZone, c.CurrentZone);
            TestGateway.InstallAny(g, new PendingGateway());
            g.TurnManager.BeginTriggerBatch();
            g.CardManager.AddCounter(c, "锁定", 1);
            g.CardManager.AddCounter(c, "时间标志", 1);
            g.TurnManager.EndTriggerBatch();
            int count = g.StackManager.Entries.Count(e => e.EffectDataEffect?.EffectId == "WM031_3_FirstCounterTraumaEachPlayer");
            Assert.AreEqual(1, count, "首次是事件事实，不能等第一次结算后才按次数限制过滤第二个事件");
        }

        [Scenario("SCN-WM031-CONDITIONAL-CONFUSION-ENTRY")]
        public void TestWM031_没有暴露时不得按条件混乱随机改落点()
        {
            var g = BtFixture.Game();
            Assert.AreEqual(0, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Exposed));
            string requested = JzWmFixture.Area(g);
            var c = JzWmFixture.Field(g, Load("WM031"));
            Assert.AreEqual(CardZone.AreaZone, c.CurrentZone, "本方无暴露，不启用混乱改落点（混乱也不再附带消灭）");
            Assert.AreEqual(requested, c.ZoneDetailId, "前提未满足不随机改落点");
        }

        [Scenario("SCN-WM060-OTHER-CRIMINAL-ENTER")]
        public void TestWM060_真实其他本方罪犯进场必须触发抓弃遏制()
        {
            var g = BtFixture.Game(); JzWmFixture.Field(g, Load("WM060")); Tick(g);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            int before = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            JzWmFixture.Field(g, JzWmFixture.Probe("wm-enter-enemy-criminal", "罪犯"), 2);
            JzWmFixture.Field(g, JzWmFixture.Probe("wm-enter-friendly-noncriminal", "人类"));
            Tick(g);
            Assert.IsTrue(g.StackManager.IsEmpty, "敌方罪犯和本方非罪犯均不能触发");
            Assert.AreEqual(0, gw.PendingCount);
            Assert.AreEqual(before, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);

            string area = JzWmFixture.Area(g);
            g.AreaManager.AddPowerMark(area, 2, 2);
            JzWmFixture.Field(g, JzWmFixture.Probe("wm-enter-criminal", "罪犯")); Top(g);
            Assert.AreEqual(before + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "其他本方罪犯进场后应先抓牌");
            var discard = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, discard?.RequestKind);
            Assert.AreEqual(2, g.AreaManager.GetPowerMark(area, 2), "弃牌挂起时不能提前遏制");
            gw.AnswerAt(0, discard.OptionUids[0]);
            Tick(g);
            Assert.AreEqual(before, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
            Assert.AreEqual(0, g.AreaManager.GetPowerMark(area, 2), "弃牌完成后遏制2");
        }

        private static CardInstance PlayCriminalAttachment(GameInitializer game, int seat, string area)
        {
            var attachment = BtFixture.Hand(game, "XG028_weijinpinlinshishourongsuo", seat);
            game.TurnManager.CurrentPhase = seat == 1 ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = seat;
            Assert.IsTrue(game.TurnManager.PlayCard(seat, attachment.UID, targetUid: area, freePlay: true));
            return attachment;
        }

        [Scenario("SCN-WM060-OTHER-CRIMINAL-ATTACHMENT-ENTER")]
        public void TestWM060_只有本方罪犯附属进场触发抓弃遏制()
        {
            var game = BtFixture.Game();
            JzWmFixture.Field(game, Load("WM060"));
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            string area = JzWmFixture.Area(game);
            game.AreaManager.AddPowerMark(area, 2, 2);

            var enemy = PlayCriminalAttachment(game, 2, area);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, enemy.CurrentZone);
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.SelectHandCard));
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(area, 2));

            string other = JzWmFixture.Area(game, 1);
            var friendly = PlayCriminalAttachment(game, 1, other);
            int handBefore = game.TurnManager.GetHandOf(1).Count;
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AttachedZone, friendly.CurrentZone);
            Assert.AreEqual(other, friendly.ZoneDetailId);
            Assert.AreEqual(handBefore + 1, game.TurnManager.GetHandOf(1).Count);
            var discard = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, discard?.RequestKind);
            gateway.AnswerAt(0, discard.OptionUids[0]);
            Tick(game);
            Assert.AreEqual(handBefore, game.TurnManager.GetHandOf(1).Count);
            Assert.AreEqual(0, game.AreaManager.GetPowerMark(area, 2));
        }

        [Scenario("SCN-WM060-SELF-ENTER-EXCLUDED")]
        public void TestWM060_真实自身进场不是其他本方罪犯不得触发()
        {
            var g = BtFixture.Game(); var gw = TestGateway.InstallAny(g, new PendingGateway());
            int before = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            JzWmFixture.Field(g, Load("WM060")); Top(g);
            Assert.AreEqual(before, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "卡文写其他，不得改成自身进场");
            Assert.AreEqual(0, gw.PendingCount);
        }

        [Scenario("SCN-WM033-STABLE-EFFECT-ID")]
        public void TestWM033_每个真实能力含时间标志必须有正式EffectId()
        {
            var effects = Load("WM033").EffectDataList;
            Assert.IsTrue(effects.Count >= 3);
            Assert.IsTrue(effects.All(e => !string.IsNullOrWhiteSpace(e.EffectId)), "时间标志1也必须具有正式EffectId，不能靠导出器的<无ID>#0代替");
            Assert.AreEqual(effects.Count, effects.Select(e => e.EffectId).Distinct().Count());
            var g = BtFixture.Game();
            var card = JzWmFixture.Field(g, Load("WM033"));
            Tick(g);
            Assert.IsTrue(card.Counters.TryGetValue("时间标志", out int amount));
            Assert.AreEqual(1, amount);
        }

        [Scenario("SCN-WM074-PREDICTION-PENDING")]
        [Scenario("SCN-WM074-BOUNDARY-43FAE111E9")]
        public void TestWM074_真实预测挂起不提前放暴露回答后恰好放一个()
        {
            var g = BtFixture.Game(); var c = g.CardManager.CreateCardInstance(Load("WM074"), 1);
            var ally = JzWmFixture.Field(g, JzWmFixture.Probe("wm074-local-ally"));
            var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("wm074-local-enemy"), 2);
            var remote = JzWmFixture.Field(g, JzWmFixture.Probe("wm074-remote"), 1, 1);
            g.ZoneManager.AttachAndRegister(c, null, JzWmFixture.Area(g));
            Assert.IsTrue(ally.HasActiveKeyword("迟缓") && enemy.HasActiveKeyword("迟缓"));
            Assert.IsFalse(remote.HasActiveKeyword("迟缓"));
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            int before = CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Exposed);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(c, Effect(c, "WM074_3_PredictThenExposed"), null), "地区附属在AttachedZone必须能发动"); Top(g);
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, gw.PendingRequestAt(0).RequestKind);
            Assert.AreEqual(before, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Exposed));
            Assert.AreEqual(CardZone.AttachedZone, c.CurrentZone);
            gw.AnswerManyAt(0, gw.PendingRequestAt(0).OptionUids.ToArray()); Tick(g);
            Assert.AreEqual(before + 1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Exposed));
            Assert.IsFalse(g.EffectEngine.HasPendingInput);
            g.ZoneManager.MoveToGraveyard(c, 1);
            Assert.IsFalse(ally.HasActiveKeyword("迟缓") || enemy.HasActiveKeyword("迟缓"));
        }

        [Scenario("SCN-WM077-SEARCH-PENDING")]
        public void TestWM077_真实检索先支付时间标志再挂起未回答不变牌库顶()
        {
            var g = BtFixture.Game(); var c = JzWmFixture.Field(g, Load("WM077")); Tick(g);
            Assert.AreEqual(1, c.Counters.TryGetValue("时间标志", out int had) ? had : 0);
            // 候选是环境牌；能力来源与发动/支付/入栈/检索均为真实卡。
            var candidate = g.CardManager.CreateCardInstance(Load("WM088"), 1);
            g.PlayerActionService.ReturnCardToDeck(1, candidate.UID, true);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var top = g.DeckManager.GetDeckPlayer1().Select(x => x.UID).ToArray();
            Assert.IsTrue(g.EffectEngine.ActivateAbility(c, Effect(c, "WM077_2_RemoveMarkerSearchToDeckTop"), null));
            Assert.AreEqual(0, c.Counters.TryGetValue("时间标志", out int left) ? left : 0); BtFixture.AssertStacked(g, c); Top(g);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, gw.PendingRequestAt(0).RequestKind);
            Assert.IsTrue(gw.PendingRequestAt(0).ForceChoice, "寻找一张，不是可以寻找");
            Assert.IsTrue(top.SequenceEqual(g.DeckManager.GetDeckPlayer1().Select(x => x.UID)), "等待检索期间不能先洗牌");
            Assert.IsTrue(gw.PendingRequestAt(0).OptionUids.Contains(candidate.UID));
            gw.AnswerManyAt(0, new[] { candidate.UID }); Tick(g);
            Assert.AreEqual(candidate.UID, g.DeckManager.GetDeckPlayer1()[0].UID);
            Assert.IsFalse(g.EffectEngine.HasPendingInput);
        }

        [Scenario("SCN-WM080-DOMAIN-AUTHORITY")]
        public void TestWM080_真实封印目标魔法领域自身本地区限制且拒绝不横置()
        {
            foreach (int mode in new[] { 0, 1, 2, 3 })
            {
                var g = BtFixture.Game(); var c = JzWmFixture.Field(g, Load("WM080")); c.SetTapped(false);
                var tpl = JzWmFixture.Probe("wm-domain"); if (mode > 0) tpl.MagicDomains.Add(MagicDomain.Blood);
                var target = mode == 3 ? c : JzWmFixture.Field(g, tpl, 2, mode == 2 ? 1 : 0);
                bool accepted = g.EffectEngine.ActivateAbility(c, Effect(c, "WM080_2_QuickSealLocalDomainCharacter"), target);
                Assert.AreEqual(mode == 1, accepted);
                if (!accepted) { Assert.IsFalse(c.IsTapped); Assert.IsTrue(g.StackManager.IsEmpty); }
                else { Tick(g); Assert.IsTrue(c.SealedCards.Contains(target)); }
            }
        }

        [Scenario("SCN-WM088-OPTIONAL-NO-TARGET")]
        public void TestWM088_不选择可选秘社也能真实打出并抓二()
        {
            var g = BtFixture.Game(); Domains(g); var c = Hand(g, "WM088");
            int before = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            Assert.IsTrue(g.TurnManager.PlayCard(1, c.UID, null, null, modeIndex: 0), "明确选择放置模式后，后段可选不能强迫先指定秘社才能抓牌"); Tick(g);
            Assert.AreEqual(before + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "打出一张后抓二");
            Assert.AreEqual(CardZone.Graveyard, c.CurrentZone);
        }

        [Scenario("SCN-WM088-DRAW-WITH-OPTIONAL-EXPOSURE")]
        public void TestWM088_跳过标志与秘社丢失及有效目标都抓二()
        {
            foreach (var (mode, lost) in new[] { (2, false), (0, true), (0, false), (1, false) })
            {
                var g = BtFixture.Game();
                var card = Hand(g, "WM088");
                var council = CouncilMarks.GetCouncil(g.ZoneManager, 2);
                if (mode == 1) CouncilMarks.Add(council, g.CardManager, CouncilMarks.Exposed, 1);
                int before = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
                Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, targetCardUid: mode == 2 ? null : council.UID,
                    modeIndex: mode));
                if (lost) g.ZoneManager.MoveToGraveyard(council, 2);
                Tick(g);
                Assert.AreEqual(before + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
                Assert.AreEqual(mode == 0 && !lost ? 1 : 0,
                    CouncilMarks.CountFor(g.ZoneManager, 2, CouncilMarks.Exposed));
                Assert.AreEqual(CardZone.Graveyard, card.CurrentZone);
            }
        }

        [Scenario("SCN-WM031-EXPOSED-CONFUSION-ENTRY")]
        public void TestWM031_有暴露时正面进场仍执行混乱()
        {
            var g = BtFixture.Game();
            var council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            CouncilMarks.Add(council, g.CardManager, CouncilMarks.Exposed, 1);
            var areas = g.AreaManager.GetOrderedAreaUids();
            g.TurnManager.SetRandomSource(new FixedRng(1));   // 池索引 1 ⇒ areas[1]
            var card = JzWmFixture.Field(g, Load("WM031"));
            // 【2026-11-22 用户裁定】「因混乱进入仅有自身单独存在的地区须消灭自身」是错误解读，已删除：
            // 本条不再靠"死亡"间接证明混乱生效，直接断言落点被随机改判（更强）。
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "混乱只改落点，不附带任何消灭");
            Assert.AreEqual(areas[1], card.ZoneDetailId, "★有【暴露】⇒ 混乱生效：正面进场落点被随机改判");
        }

        private sealed class FixedRng : Script.Game.IRandomSource
        {
            private readonly int _idx;
            public FixedRng(int idx) { _idx = idx; }
            public int Next(int maxExclusive) => maxExclusive <= 0 ? 0 : System.Math.Min(_idx, maxExclusive - 1);
            public int Next(int minInclusive, int maxExclusive) => minInclusive + Next(maxExclusive - minInclusive);
            public void Shuffle<T>(System.Collections.Generic.IList<T> list) { }
        }

        private static void RequireAbility(string id, EffectTiming timing)
            => Assert.IsTrue(Load(id).EffectDataList.Any(e => e.Timing == timing), id + "卡文的完整能力段不能被关键词/许可单测替代；这里只验声明缺漏，不冒充行为验收");
        [Scenario("SCN-WM012-MISSING-ENTER")]
        public void TestWM012_真实卡必须有进场授予屏障能力()
        {
            RequireAbility("WM012", EffectTiming.EnterTrigger);
            foreach (bool exposed in new[] { false, true })
            {
                var g = BtFixture.Game();
                if (exposed) CouncilMarks.Add(CouncilMarks.GetCouncil(g.ZoneManager, 1), g.CardManager, CouncilMarks.Exposed, 1);
                var fairy = JzWmFixture.Field(g, JzWmFixture.Probe("fairy", "仙灵"), 1, 1);
                var hunter = JzWmFixture.Field(g, JzWmFixture.Probe("hunter", "猎手"));
                var other = JzWmFixture.Field(g, JzWmFixture.Probe("other", "人类"));
                var enemy = JzWmFixture.Field(g, JzWmFixture.Probe("enemy", "仙灵"), 2);
                var source = JzWmFixture.Field(g, Load("WM012"));
                Tick(g);
                Assert.AreEqual(!exposed, fairy.HasGuard);
                Assert.AreEqual(!exposed, hunter.HasGuard);
                Assert.IsFalse(other.HasGuard || enemy.HasGuard || source.HasGuard);
                g.EffectEngine.ExpireTurnEndEffects(g.TurnManager.TurnCount);
                Assert.IsFalse(fairy.HasGuard || hunter.HasGuard);
            }
        }

        [Scenario("SCN-WM040-MISSING-ENTER")]
        public void TestWM040_真实卡必须有进场移除暴露遏制能力()
        {
            RequireAbility("WM040", EffectTiming.EnterTrigger);
            var g = BtFixture.Game();
            for (int player = 1; player <= 2; player++)
                CouncilMarks.Add(CouncilMarks.GetCouncil(g.ZoneManager, player), g.CardManager, CouncilMarks.Exposed, player);
            string area = JzWmFixture.Area(g);
            g.AreaManager.AddPowerMark(area, 2, 3);
            g.AreaManager.AddPowerMark(JzWmFixture.Area(g, 1), 1, 1);
            JzWmFixture.Field(g, Load("WM040"));
            Tick(g);
            Assert.AreEqual(0, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Exposed));
            Assert.AreEqual(0, CouncilMarks.CountFor(g.ZoneManager, 2, CouncilMarks.Exposed));
            Assert.AreEqual(0, CurbRule.TotalMarks(g.AreaManager, 2));
            Assert.AreEqual(1, CurbRule.TotalMarks(g.AreaManager, 1));
        }

        [Scenario("SCN-WM051-MISSING-SORCERY")]
        public void TestWM051_真实卡必须有行动封印能力()
        {
            RequireAbility("WM051", EffectTiming.OnSorceryCast);
            var g = BtFixture.Game();
            var source = Hand(g, "WM051");
            var template = JzWmFixture.Probe("seal-cost-two");
            template.Cost = 2;
            var target = g.CardManager.CreateCardInstance(template, 2);
            g.ZoneManager.MoveToArea(target, JzWmFixture.Area(g), 1);
            int mana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, source.UID, targetCardUid: target.UID));
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(1));
            CouncilMarks.Add(CouncilMarks.GetCouncil(g.ZoneManager, 1), g.CardManager, CouncilMarks.Secret, 1);
            Assert.IsTrue(g.TurnManager.PlayCard(1, source.UID, targetCardUid: target.UID));
            Tick(g);
            Assert.AreEqual(CardZone.SealedZone, target.CurrentZone);
            Assert.AreEqual(CouncilMarks.GetCouncil(g.ZoneManager, 2), target.SealedBy);
        }

        [Scenario("SCN-WM086-MISSING-SORCERY")]
        [Scenario("SCN-WM086-BOUNDARY-3825BF6591")]
        public void TestWM086_真实卡必须有行动墓地装备回场能力()
        {
            RequireAbility("WM086", EffectTiming.OnSorceryCast);
            var g = BtFixture.Game();
            Domains(g);
            var source = g.CardManager.CreateCardInstance(Load("WM086"), 1);
            g.ZoneManager.MoveToAsset(source, 1);
            source.SetTapped(true);
            var chosenHost = JzWmFixture.Field(g, JzWmFixture.Probe("chosen-host"), 2);
            var wrongCard = BtFixture.Grave(g, JzWmFixture.Probe("not-equipment"));
            var equipment = BtFixture.Grave(g, JzWmFixture.Load("XQ", "XQ047_fangdanzhanshubeixin"));
            int beforeMana = g.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(g.TurnManager.PlayCard(1, source.UID, targetCardUid: equipment.UID),
                "未操控超能力者，不能从资产区打出");
            Assert.AreEqual(beforeMana, g.PlayerManager.GetAvailableMana(1));
            var firstHost = JzWmFixture.Field(g, JzWmFixture.Probe("first-host", "超能力者"));
            Assert.IsFalse(g.TurnManager.PlayCard(1, source.UID, targetCardUid: wrongCard.UID));
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            Assert.IsTrue(g.TurnManager.PlayCard(1, source.UID, targetCardUid: equipment.UID));
            Assert.AreEqual(beforeMana - source.PlayerTemplate.Cost, g.PlayerManager.GetAvailableMana(1));
            Top(g);
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, req?.RequestKind);
            Assert.IsTrue(req.OptionUids.Contains(firstHost.UID) && req.OptionUids.Contains(chosenHost.UID));
            Assert.AreEqual(CardZone.Graveyard, equipment.CurrentZone);
            gw.AnswerAt(0, chosenHost.UID);
            Tick(g);
            Assert.AreEqual(CardZone.AttachedZone, equipment.CurrentZone);
            Assert.AreEqual(chosenHost, equipment.AttachedTo);
            Assert.AreEqual(CardZone.Graveyard, source.CurrentZone);
        }
    }
}
