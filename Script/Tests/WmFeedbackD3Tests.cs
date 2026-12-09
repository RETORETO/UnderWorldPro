using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 对局反馈·D3】S04 传闻的**入墓致因**。
    ///
    /// 传闻要求从手牌或牌库实际进墓地，致因为牌效或卡牌要求的弃牌代价。
    ///
    /// 为什么要单独一条：旧实现只筛"进入前所在区"（`PreviousZone` ∈ 手牌/牌库），于是
    ///  · 恢复步骤的**手牌上限弃牌**（规则要求，不是效果）也会触发传闻；
    ///  · PM/后台的**普通搬运**同样会触发。
    /// 两者都是"没被效果弄进墓地"，属于静默多触发（不报错，只是多打了几次封印）。
    ///
    /// 本用例用真实传闻卡 WM012「号月歌者」（卡面直接「传闻」，无【隐秘】前提），
    /// 逐条走真实入口：效果弃牌（XG043）、效果磨牌（WM061）、规则弃牌、PM 搬运、
    /// 场上离场（`DestroyInstance`）。判据统一看"这张牌最后有没有被封印到目标角色上"。
    /// </summary>
    public class WmFeedbackD3Tests : TestRunner
    {
        private const string FamousUid = "WM012_haoyuegezhe";

        private static GameInitializer NewGame()
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);
            return game;
        }

        /// <summary>真实传闻牌进手牌 + 场上给一个合法目标角色（传闻要"场上一个角色"）。</summary>
        private static CardInstance Setup(GameInitializer game)
        {
            JzWmFixture.Field(game, JzWmFixture.Probe("s04_target", "人类"), 2, 0);
            var famous = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", FamousUid), 1);
            game.ZoneManager.MoveToHand(famous, 1);
            Assert.IsTrue(famous.HasActiveKeyword("传闻"), "用例前提：WM012 卡面固有【传闻】");
            return famous;
        }

        private static void Settle(GameInitializer game)
        {
            for (int i = 0; i < 40 && !game.StackManager.IsEmpty; i++) JzWmFixture.Invoke(game, "ResolveStackTop");
            while (game.StackManager.Entries.Count > 0) JzWmFixture.Invoke(game, "ResolveStackTop");
        }

        internal static void SendByRealEffect(GameInitializer game, CardInstance card)
        {
            bool fromHand = card.CurrentZone == CardZone.Hand;
            if (!fromHand) Assert.AreEqual(CardZone.Deck, card.CurrentZone);
            else TestGateway.Install(game, new AutoAnswerGateway { PreferUid = card.UID });
            var spell = BtFixture.Hand(game, fromHand ? "XG043_anyemimou" : "WM061_tuguitu");
            game.PlayerManager.GrantTemporaryMana(1, 12);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetPlayerId: fromHand ? 1 : -1),
                "通过真实事务牌的打出与堆叠结算送墓");
            JzWmFixture.Invoke(game, "ResolveStackTop");
        }

        /// <summary>
        /// 正例：**效果造成**的两条路径都要触发。
        /// ① XG043 效果弃牌；② WM061 效果磨牌。
        /// </summary>
        [Scenario("SCN-WM-S04-XG043-ASYNC-DISCARD-FACT")]
        public void TestS04_XG043回包实际弃牌后才收集传闻()
        {
            var game = NewGame();
            var famous = Setup(game);
            var spell = BtFixture.Hand(game, "XG043_anyemimou");
            var input = TestGateway.InstallAny(game, new PendingGateway());
            int discarded = 0;
            game.TurnManager.OnCardDiscarded += (seat, card) =>
            {
                if (card == famous)
                {
                    Assert.AreEqual(1, seat);
                    Assert.AreEqual(CardZone.Graveyard, card.CurrentZone);
                    discarded++;
                }
            };
            game.PlayerManager.GrantTemporaryMana(1, 12);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetPlayerId: 1));
            JzWmFixture.Settle(game);
            var choice = input.PendingRequestAt(0);
            Assert.IsNotNull(choice);
            Assert.AreEqual(1, choice.PlayerId);
            Assert.IsTrue(choice.OptionUids.Contains(famous.UID));
            Assert.AreEqual(CardZone.Hand, famous.CurrentZone);
            Assert.AreEqual(0, discarded);
            var second = choice.OptionUids[0] == famous.UID ? choice.OptionUids[1] : choice.OptionUids[0];
            input.AnswerAt(0, famous.UID);
            Assert.AreEqual(0, discarded, "同批尚未选齐时不提前弃牌");
            Assert.AreEqual(CardZone.Hand, famous.CurrentZone);
            var next = input.PendingRequestAt(0);
            Assert.IsNotNull(next);
            Assert.IsFalse(next.OptionUids.Contains(famous.UID));
            Assert.IsTrue(next.OptionUids.Contains(second));
            input.AnswerAt(0, second);
            Assert.AreEqual(1, discarded);
            Assert.AreEqual(CardZone.Graveyard, famous.CurrentZone);
            for (int i = 0; i < 8; i++)
            {
                var pending = input.PendingRequestAt(0);
                if (pending != null) input.AnswerAt(0, pending.OptionUids[0]);
                if (game.StackManager.IsEmpty && input.PendingCount == 0) break;
                JzWmFixture.Invoke(game, "ResolveStackTop");
            }
            Assert.AreEqual(CardZone.SealedZone, famous.CurrentZone);
            Assert.AreEqual(1, discarded);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-WM-S04-FAMOUS-EFFECT-CAUSE-POSITIVE")]
        public void TestS04_效果弃牌与效果磨牌都触发传闻()
        {
            // ① 效果弃牌
            {
                var game = NewGame();
                var famous = Setup(game);
                SendByRealEffect(game, famous);
                Settle(game);
                Assert.AreEqual(CardZone.SealedZone, famous.CurrentZone,
                    "★效果弃牌（从手牌置入墓地）⇒ 传闻必须触发并封印到目标角色上");
            }

            // ② 效果磨牌（牌库顶 → 墓地，在结算链内）
            {
                var game = NewGame();
                var famous = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", FamousUid), 1);
                game.ZoneManager.MoveToHand(famous, 1);
                var target = JzWmFixture.Field(game, JzWmFixture.Probe("s04_target2", "人类"), 2, 0);
                Assert.IsNotNull(target);
                game.TurnManager.ReturnCardToDeck(famous, 1, toTop: true);
                Assert.AreEqual(CardZone.Deck, famous.CurrentZone);

                SendByRealEffect(game, famous);
                Settle(game);
                Assert.AreEqual(CardZone.SealedZone, famous.CurrentZone,
                    "★效果磨牌（从牌库置入墓地）⇒ 传闻必须触发");
            }
        }

        [Scenario("SCN-WM-S04-FAMOUS-DISCARD-COST")]
        public void TestS04_WM004弃牌支付代价触发传闻()
        {
            var game = NewGame();
            var famous = Setup(game);
            var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi"));
            TestGateway.Install(game, new AutoAnswerGateway { PreferUid = famous.UID });
            var action = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                "WM004_3_QuickDiscardReturnSelf", null, -1);
            Assert.IsTrue(action.IsCompletedSuccessfully && action.Result, "实际发动以弃牌支付代价");
            Assert.AreEqual(CardZone.Graveyard, famous.CurrentZone, "费用牌实际入墓才收集传闻");
            Assert.AreEqual(famous.UID, game.StackManager.Top?.SourceCardUid, "弃牌触发在发动条目上方");
            Settle(game);
            Assert.AreEqual(CardZone.SealedZone, famous.CurrentZone);
            Assert.AreEqual(CardZone.Hand, source.CurrentZone);
        }

        [Scenario("SCN-WM095-WM004-XQ041-DISCARD-COST-FAMOUS")]
        public void TestWM095_启迪之梦获传闻后可为相位转化师支付代价并封印()
        {
            foreach (bool payCost in new[] { true, false })
            {
                var game = NewGame();
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var radio = BtFixture.Hand(game, "WM095_wuyediantai");
                var dream = BtFixture.Hand(game, "XQ041_qidizhimeng");
                Assert.IsFalse(FamousKeywordRule.HasEffectiveFamous(dream), "电台未结附时启迪之梦没有传闻");
                game.PlayerManager.GrantTemporaryMana(1, 12);
                Assert.IsTrue(game.TurnManager.PlayCard(1, radio.UID, targetCardUid: council.UID),
                    "真实打出午夜电台并指定本方秘社");
                Settle(game);
                Assert.AreEqual(CardZone.AttachedZone, radio.CurrentZone);
                Assert.AreEqual(council, radio.AttachedTo);
                Assert.IsTrue(FamousKeywordRule.HasEffectiveFamous(dream), "电台实际授予手中的启迪之梦传闻");

                JzWmFixture.Field(game, JzWmFixture.Probe("wm095_seal_target"), 2, 0);
                BtFixture.Action(game);
                if (payCost)
                {
                    var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi"));
                    TestGateway.Install(game, new AutoAnswerGateway { PreferUid = dream.UID });
                    var action = game.TurnManager.ActivateAbilityWithChoicesAsync(1, source.UID,
                        "WM004_3_QuickDiscardReturnSelf", null, -1);
                    Assert.IsTrue(action.IsCompletedSuccessfully && action.Result, "正常发动并支付启迪之梦");
                    Assert.AreEqual(CardZone.Graveyard, dream.CurrentZone, "入栈前已弃掉费用牌");
                    Assert.AreEqual(dream.UID, game.StackManager.Top?.SourceCardUid, "传闻在回手能力上方入栈");
                    Assert.AreEqual("Keyword_传闻", game.StackManager.Top?.EffectDataEffect?.EffectId);
                    Settle(game);
                    Assert.AreEqual(CardZone.Hand, source.CurrentZone, "相位转化师的能力仍正常结算");
                    Assert.AreEqual(CardZone.SealedZone, dream.CurrentZone, "支付卡牌弃牌代价也会触发授予的传闻");
                }
                else
                {
                    SendByRealEffect(game, dream);
                    Settle(game);
                    Assert.AreEqual(CardZone.SealedZone, dream.CurrentZone, "改由实际效果弃牌时，授予的传闻照常封印");
                }
            }
        }

        [Scenario("SCN-WM-S04-FAMOUS-EXPLICIT-ENTRY-CAUSE")]
        public void TestS04_手牌直接效果送墓触发而未知与非效果磨牌不触发()
        {
            foreach (var (cause, fromDeck, seal) in new[]
                     {
                         (GraveyardEntryCause.Effect, false, true),
                         (GraveyardEntryCause.Unknown, false, false),
                         (GraveyardEntryCause.Mill, true, false),
                     })
            {
                var game = NewGame();
                var famous = Setup(game);
                if (fromDeck) game.TurnManager.ReturnCardToDeck(famous, 1, toTop: true);
                game.CardManager.MoveCardToGraveyard(famous, cause);
                Settle(game);
                Assert.AreEqual(seal ? CardZone.SealedZone : CardZone.Graveyard, famous.CurrentZone, cause.ToString());
            }
        }

        /// <summary>
        /// 反例：规则或普通搬运造成的入墓不触发。
        /// ① 规则弃牌（恢复步骤手牌上限，`DiscardCards` 不带致因玩家 ⇒ byEffect=false）；
        /// ② 普通搬运（`GraveyardEntryCause.Move`）；
        /// ③ 场上离场（`PreviousZone = AreaZone`，旧门禁已挡，此处防回归）。
        /// </summary>
        [Scenario("SCN-WM-S04-FAMOUS-NON-EFFECT-CAUSE-NEGATIVE")]
        public void TestS04_规则弃牌与普通搬运都不触发传闻()
        {
            // ① 规则弃牌
            {
                var game = NewGame();
                var famous = Setup(game);
                Assert.AreEqual(1, game.TurnManager.DiscardCards(1, new[] { famous }, 1),
                    "前置：不传致因玩家（＝规则弃牌）也要真的弃出");
                Settle(game);
                Assert.AreEqual(CardZone.Graveyard, famous.CurrentZone,
                    "★规则弃牌（手牌上限）不是效果造成 ⇒ 不得触发传闻");
            }

            // ② 真实 PM 搬运，分别从手牌和牌库出发。
            foreach (bool fromDeck in new[] { false, true })
            {
                var game = NewGame();
                var famous = Setup(game);
                if (fromDeck) game.TurnManager.ReturnCardToDeck(famous, 1, toTop: true);
                Assert.IsTrue(game.PMCommandManager.TryExecuteCommand($"move 1 {famous.UID} grave", out var error), error);
                Settle(game);
                Assert.AreEqual(CardZone.Graveyard, famous.CurrentZone,
                    "★PM/后台普通搬运不是效果造成 ⇒ 不得触发传闻");
            }

            // ③ 场上离场（来源区不是手牌/牌库）
            {
                var game = NewGame();
                var famous = JzWmFixture.Field(game, JzWmFixture.Load("WM", FamousUid), 1, 0);
                JzWmFixture.Field(game, JzWmFixture.Probe("s04_target3", "人类"), 2, 0);
                game.CardManager.DestroyInstance(famous, 2);
                Settle(game);
                Assert.AreEqual(CardZone.Graveyard, famous.CurrentZone,
                    "★从场上离场（不是从手牌/牌库置入）⇒ 不得触发传闻");
            }
        }

        [Scenario("SCN-WM033-FAMOUS-AFTER-JZ050-SEARCH-REPLY")]
        public void TestS04_JZ050现身检索回包后触发WM033传闻()
        {
            var game = NewGame();
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var host = JzWmFixture.Field(game, JzWmFixture.Probe("s04_search_host"), 2, 0);
            var rumor = BtFixture.Hand(game, "WM033_zhonglouguaike");
            game.TurnManager.ReturnCardToDeck(rumor, 1, toTop: true);
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            var source = BtFixture.Hand(game, "JZ050_muxueshishigui");
            game.ZoneManager.MoveToArea(source, JzWmFixture.Area(game), 1);
            source.SetCovert(true);
            game.PlayerManager.GrantTemporaryMana(1, 12);
            Assert.IsTrue(game.TurnManager.RevealCovert(1, source.UID));
            for (int i = 0; i < 8 && gateway.PendingCount == 0 && !game.StackManager.IsEmpty; i++)
                JzWmFixture.Invoke(game, "ResolveStackTop");
            var search = gateway.PendingRequestAt(0);
            Assert.IsNotNull(search, "现身触发必须挂起等待检索回包");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectDeckCard, search.RequestKind);
            Assert.IsTrue(search.OptionUids.Contains(rumor.UID));
            Assert.AreEqual(CardZone.Deck, rumor.CurrentZone);
            gateway.AnswerAt(0, rumor.UID);
            Assert.AreEqual(CardZone.Graveyard, rumor.CurrentZone);
            for (int i = 0; i < 8 && gateway.PendingCount == 0 && !game.StackManager.IsEmpty; i++)
                JzWmFixture.Invoke(game, "ResolveStackTop");
            var seal = gateway.PendingRequestAt(0);
            if (seal != null)
            {
                Assert.IsTrue(seal.OptionUids.Contains(host.UID));
                gateway.AnswerAt(0, host.UID);
            }
            Settle(game);
            Assert.AreEqual(CardZone.SealedZone, rumor.CurrentZone, "选库送墓回包后仍须触发传闻");
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

    }
}
