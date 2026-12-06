using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-25·P0/P1/P2 契约接入补证】把"会挂起"的能力接到 **真实卡路径** 上，
    /// 用可观察事实钉住 `SETTLEMENT.LIFECYCLE`（等待期不清屏、真结束才清理）与
    /// `AREA_ARRIVAL_REVEAL`（未限定入场方式的进入触发要覆盖各入场路径）。
    ///
    /// 为什么单开一套而不是塞进门禁用例（`新增工作接入门禁.md`）：门禁只验"原语边界"，
    /// 直调 `ResolveEffect` 不算真实路径；本套一律走 `ActivateAbility` / 进入区域 / 现身广播
    /// 这些生产入口，只读会话状态、持锁深度、卡所在区域与手牌增量。
    /// </summary>
    public sealed class JzContractCompletionTests : TestRunner
    {
        private static PlayerCardData Load(string pack, string uid)
            => JzWmFixture.Load(pack, uid);

        private static void Top(GameInitializer game) => JzWmFixture.Invoke(game, "ResolveStackTop");

        /// <summary>付费现身要求 `Cost >= 0`（`JzWmFixture.Probe` 的缺省是 -1，会被当"不可正常打出"直接拒）。</summary>
        private static PlayerCardData Probe(string uid, int cost, params string[] subs)
        {
            var t = JzWmFixture.Probe(uid, subs);
            t.Cost = cost;
            return t;
        }

        private static int Hand(GameInitializer game, int pid) => game.TurnManager.GetHandOf(pid).Count;

        /// <summary>挂起期的三条可观察事实（缺一条就说明"函数返回被当成结算完成"）。</summary>
        private static void AssertAwaiting(GameInitializer game, string what)
        {
            Assert.IsTrue(game.EffectEngine.HasPendingSettlement, what + "：挂起期间必须报告结算未完成");
            Assert.IsTrue(game.TurnManager.DecisionHoldDepth > 0, what + "：挂起期间必须持有决策持锁");
        }

        // ==================== P0：JZ029 进场弃牌 ====================

        /// <summary>
        /// JZ029②「进场触发：目标玩家弃一张手牌。」——会挂起（弃牌窗），此前只绑了
        /// `IDENTITY.SELECTED_OBJECT`，缺 `SETTLEMENT.LIFECYCLE` / `CHOICE.PROTOCOL`。
        ///
        /// 钉住三件事：① 窗真的挂起且持锁；② **回包前**目标玩家手牌一张不少、颈环仍在秘社；
        /// ③ 回包后只弃一张、整链收尾（无挂起、无锁）。
        /// </summary>
        [Scenario("SCN-JZ029-ENTER-DISCARD-LIFECYCLE")]
        public void TestJZ029_进场弃牌挂起期间不提前落地且回包后只弃一张()
        {
            var game = BtFixture.Game();
            // 两边都有手牌：目标玩家可能被指定为任一方，弃牌窗必须都能开
            var mine = BtFixture.Hand(game, "JC048_zuzhoushalou", 1);
            var theirs = BtFixture.Hand(game, "JC048_zuzhoushalou", 2);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var collar = game.CardManager.CreateCardInstance(Load("JZ", "JZ029_ruichijinghuan"), 1);
            var council = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).First();

            game.ZoneManager.AttachAndRegister(collar, council);
            game.TurnManager.FlushStagedTriggersIfIdle();
            Assert.IsFalse(game.StackManager.IsEmpty, "进场触发先入堆叠（排序窗之后才结算）");
            Top(game);                                  // 结算这条触发 —— 弃牌窗在这里才打开

            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "进场触发必须真的挂起等回包（不是同步跑完）");
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, req.RequestKind,
                "弃牌窗＝由目标玩家从自己手牌里选一张（卡文无『随机』）");
            int seat = req.PlayerId;
            Assert.IsTrue(seat == 1 || seat == 2, "弃牌窗必须推给一名真实玩家");
            Assert.IsTrue(req.OptionUids.Count >= 1, "有手牌就必须给出候选");
            int before = Hand(game, seat);

            AssertAwaiting(game, "JZ029 弃牌");
            Assert.AreEqual(before, Hand(game, seat), "★回包前不得先弃牌（等待期只展示不落地）");
            Assert.AreEqual(CardZone.AttachedZone, collar.CurrentZone, "回包前颈环仍在秘社，结算未完成");

            gw.AnswerAt(0, req.OptionUids[0]);
            JzWmFixture.Settle(game);

            Assert.AreEqual(before - 1, Hand(game, seat), "★回包后恰好弃掉一张");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "整链结束后不得再有挂起");
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, "收尾后必须释放决策持锁");
            Assert.IsTrue(game.StackManager.IsEmpty, "堆叠清空才算结算完成");
            Assert.AreEqual(CardZone.AttachedZone, collar.CurrentZone, "颈环不因自身触发离场");
            Assert.IsNotNull(mine);
            Assert.IsNotNull(theirs);
        }

        // ==================== P0：JZ032 牺牲自身取墓地沙漏 ====================

        /// <summary>
        /// JZ032②「行动1，牺牲癫狂的先知：将一张名为诅咒沙漏的牌从本方墓地中放置进场，并结附于本地区。」
        ///
        /// 这是"代价先付 + 检索挂起"的组合：牺牲在入堆叠前付清（本卡先进墓地），检索窗挂起期间
        /// 沙漏仍在墓地，回包后才进争夺区并结附到**死亡前所在地区**。
        /// </summary>
        [Scenario("SCN-JZ032-HOURGLASS-SEARCH-LIFECYCLE")]
        public void TestJZ032_牺牲自身后检索挂起期间沙漏仍在墓地且回包才结附()
        {
            VerifyHourglassSearch(moveCandidateBeforeReply: false);
            VerifyHourglassSearch(moveCandidateBeforeReply: true);
        }

        private static void VerifyHourglassSearch(bool moveCandidateBeforeReply)
        {
            var game = BtFixture.Game();
            BtFixture.Action(game);                     // 行动1 ⇒ 自己的行动步骤 + 有行动权
            var hourglass = BtFixture.Grave(game, Load("JC", "JC048_zuzhoushalou"));
            var prophet = JzWmFixture.Field(game, Load("JZ", "JZ032_diankuangdexianzhi"));
            game.TurnManager.FlushStagedTriggersIfIdle();
            string home = prophet.ZoneDetailId;
            var gw = TestGateway.InstallAny(game, new PendingGateway());

            var effect = BtFixture.Effect(prophet, "JZ032_2_SacrificeSelfFetchHourglassAttachArea");
            Assert.IsTrue(game.EffectEngine.ActivateAbility(prophet, effect, null, -1, prophet.UID),
                "牺牲自身应能发动（代价在入堆叠前付清）");
            Assert.AreEqual(CardZone.Graveyard, prophet.CurrentZone, "★代价先付：本卡立刻进墓地");
            Assert.IsTrue(game.StackManager.Entries.Any(e => e.SourceCardUid == prophet.UID),
                "付完代价必须真的入堆叠");

            Top(game);

            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "墓地检索必须挂起等选牌");
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind, "检索窗＝从坟场/牌库候选里选牌");
            Assert.IsTrue(req.OptionUids.Contains(hourglass.UID), "候选必须是无名尸…即名为诅咒沙漏的那张");

            AssertAwaiting(game, "JZ032 检索");
            Assert.AreEqual(CardZone.Graveyard, hourglass.CurrentZone, "★回包前沙漏仍在墓地（检索未落地）");

            var deckBefore = game.TurnManager.GetDeckOf(1).Select(card => card.UID).ToArray();
            if (moveCandidateBeforeReply) game.ZoneManager.MoveToHand(hourglass, 1);
            gw.AnswerAt(0, hourglass.UID);

            if (moveCandidateBeforeReply)
                Assert.AreEqual(CardZone.Hand, hourglass.CurrentZone, "墓地候选变版后不得从新区域结附");
            else
            {
                Assert.AreEqual(CardZone.AttachedZone, hourglass.CurrentZone, "回包后才放置进场（结附＝附属区）");
                Assert.AreEqual(home, hourglass.ZoneDetailId, "结附到本地区＝死亡前所在地区");
                Assert.IsTrue(hourglass.IsAttached, "必须真的建立结附关系");
            }
            Assert.IsTrue(deckBefore.SequenceEqual(game.TurnManager.GetDeckOf(1).Select(card => card.UID)),
                "检索只访问墓地，阶段结束时不洗牌");
            JzWmFixture.Settle(game);
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "整链结束后不得再有挂起");
            Assert.IsTrue(game.StackManager.IsEmpty, "堆叠清空才算结算完成");
        }

        // ==================== P2：JZ002 进场检索空间法术并封印自身 ====================

        /// <summary>
        /// JZ002「进场触发：从你的牌库中寻找一张空间法术牌，将该牌封印在西姆斯教授上，然后洗牌。」
        ///
        /// 台账这一行的「单测」列此前写着 `待补`（有实现、标 ✅、却没有用例归属）。本用例走真实
        /// 进场触发 + 真实检索窗：先证明候选只认「空间 **且** 法术」两段，再证明回包后封印到自身。
        /// </summary>
        [Scenario("SCN-JZ002-ENTER-SEARCH-SEAL-SELF")]
        public void TestJZ002_进场检索空间法术并封印自身()
        {
            var game = BtFixture.Game();
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var spaceSpell = game.CardManager.CreateCardInstance(Load("JZ", "JZ006_shikonglangchao"), 1);
            game.ZoneManager.MoveToDeckBottom(spaceSpell, 1, true);
            var decoy = game.CardManager.CreateCardInstance(Load("JZ", "JZ004_chuansongmen"), 1);
            game.ZoneManager.MoveToDeckBottom(decoy, 1, true);   // 子类别「法器/空间」不是法术 ⇒ 不进候选

            var professor = JzWmFixture.Field(game, Load("JZ", "JZ002_ximusijiaoshou"));
            game.TurnManager.FlushStagedTriggersIfIdle();
            Top(game);                                  // 结算进场触发 —— 检索窗在这里才打开

            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "进场触发必须真的开检索窗");
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind, "牌库检索窗");
            Assert.IsTrue(req.OptionUids.Contains(spaceSpell.UID), "「空间」法术牌必须是候选");
            Assert.IsFalse(req.OptionUids.Contains(decoy.UID),
                "★「空间**法术**牌」是两段 AND：只有「空间」子类别的法器不是候选");

            gw.AnswerAt(0, spaceSpell.UID);
            JzWmFixture.Settle(game);

            Assert.AreEqual(CardZone.SealedZone, spaceSpell.CurrentZone, "检索去向＝封印");
            Assert.IsTrue(ReferenceEquals(professor, spaceSpell.SealedBy), "封印宿主＝西姆斯教授自己");
            Assert.IsTrue(professor.SealedCards.Contains(spaceSpell), "宿主必须登记这张被封印的牌");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "整链结束后不得再有挂起");
        }

        // ==================== P2：JZ003 进入触发的入场方式覆盖 ====================

        /// <summary>
        /// JZ003②「触发：当一个敌方非人类角色进入本地区时，你可以支付 1，令本卡闪烁。」
        /// 卡文没有限定入场方式 ⇒ 门禁专项 `AREA_ARRIVAL_REVEAL`：必须逐条验
        /// **移入 / 效果现身（原地翻正）/ 玩家付费现身** 三种入场路径，并保留反例。
        ///
        /// 反例两条：① 暗藏者移入**不是**角色进场（没翻正）；② 人类（子类别不为「非人类」的门禁）不触发。
        /// </summary>
        [Scenario("SCN-JZ003-ARRIVAL-REVEAL", "AREA_ARRIVAL_REVEAL")]
        public void TestJZ003_进入触发的三条入场路径与两条反例()
        {
            foreach (var path in new[] { "move", "effect-reveal", "paid-reveal" })
            {
                var game = BtFixture.Game();
                var owl = JzWmFixture.Field(game, Load("JZ", "JZ003_xuexiaoxinshi"));
                JzWmFixture.Settle(game);
                string home = owl.ZoneDetailId;
                string away = JzWmFixture.Area(game, 1);
                var gw = TestGateway.InstallAny(game, new AutoAnswerGateway());
                var kind = ChoiceRequest.Kind.ForceChoice;
                int version = owl.VersionId;
                var enemy = JzWmFixture.Field(game, Probe("jz003-arrival", 2, "非人类"), 2, 1);

                switch (path)
                {
                    case "move":
                        game.ZoneManager.MoveToArea(enemy, home, 2);
                        Assert.AreEqual(1, gw.CountOf(kind), "移入本地区必须收集一条进入触发");
                        break;
                    case "effect-reveal":
                        enemy.SetCovert(true);
                        game.ZoneManager.MoveToArea(enemy, home, 2);
                        Assert.AreEqual(0, gw.CountOf(kind), "反例：暗藏者移入没有翻正 ⇒ 不算进入");
                        game.CardManager.RevealCard(enemy);          // 效果驱动的原地翻正
                        Assert.IsFalse(enemy.IsCovert, "前置：现身成功");
                        Assert.AreEqual(1, gw.CountOf(kind), "★效果现身（原地翻正）也必须收集");
                        break;
                    default:
                        enemy.SetCovert(true);
                        game.ZoneManager.MoveToArea(enemy, home, 2);
                        Assert.AreEqual(0, gw.CountOf(kind), "反例：暗藏者移入不触发");
                        game.PlayerManager.GrantTemporaryMana(2, 3);
                        game.TurnManager.FirstPlayerId = 2;
                        game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
                        game.TurnManager.PriorityPlayerId = 2;
                        Assert.IsTrue(game.TurnManager.RevealCovert(2, enemy.UID), "前置：付费现身应被接受");
                        // 付费现身是**入堆叠**后再翻正（"现身进入堆叠，等待响应窗口结算"）⇒ 结算这一步才收集触发
                        Top(game);
                        Assert.AreEqual(1, gw.CountOf(kind), "★玩家付费现身也必须收集");
                        break;
                }

                JzWmFixture.Settle(game);
                Assert.AreNotEqual(version, owl.VersionId, path + "：支付后必须真的闪烁（原身份仍在）");

                // 反例：人类不是「非人类」，门禁不满足 ⇒ 不收集
                var human = JzWmFixture.Field(game, Probe("jz003-human2", 2, "人类"), 2, 1);
                game.ZoneManager.MoveToArea(human, home, 2);
                Assert.AreEqual(1, gw.CountOf(kind), path + "：人类角色进入不收集");
                Assert.AreEqual(CardZone.AreaZone, human.CurrentZone, "反例里的角色照常进场");
                Assert.IsNotNull(away);
            }

            // 参考实现的门禁本身：卡文命中而未绑专项必须失败（结构侧自检）
            var template = Load("JZ", "JZ003_xuexiaoxinshi");
            var entering = template.EffectDataList.First(e => e.EffectId == "JZ003_2_EnemyNonHumanEntersPayFlicker");
            Assert.AreEqual(EffectTiming.EnterTriggerOther, entering.Timing,
                "「当…进入…地区时」且主语不是本卡 ⇒ 旁观型进入触发");
            Assert.AreEqual(1, entering.OptionalPayCost, "「你可以支付 1」＝可选支付，不是必付");
        }
    }
}
