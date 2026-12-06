using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【隐秘对抗·「隐秘：」后段】2026-11-10 用户口径：
    /// 「用『隐秘：』开头的效果代表这张卡**用于隐秘对抗时**触发……隐秘对抗结束后卡回到卡组的场合
    ///  解开原子锁，效果进入排序窗口。」
    ///
    /// 唯一门禁＝**本卡是本次对抗的展示牌**
    /// （`TriggerContext.SecretDuelShown` / `IsSecretDuelParticipant`）。
    /// 首个消费者：WM061 ②「在本次隐秘对抗后，将你牌库顶的一张牌置于本方墓地」。
    ///
    /// 几条负例为什么必须在（《测试规范》§10.3b：假绿唯一解法＝负例）：
    ///  · **未参与的场上同名卡**：`OnSecretDuelEnded` 是广播，若按"扫场上"收集，任何一次对抗结束
    ///    都会让场上所有同名卡触发 —— 不报错、日志正常，只是**多磨一张**，最难发现；
    ///  · **回底顺序**：若先结算再回底，展示牌还在手牌（BQ010 会把它从手牌拿走，`SecretDuelReturnShownToBottom`
    ///    见 `CurrentZone != Hand` 就不追回），且「隐秘：」效果的来源区快照错成手牌；
    ///  · **平手**：`OnSecretDuelEnded` **含平手**（胜者 -1），只有卡文明示获胜才加胜者谓词。
    /// </summary>
    public class SecretDuelAfterEffectTests : TestRunner
    {
        private const string WmDir = "res://Cards/Data/PlayerCards/WM/";
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        [Scenario("SCN-WM001-REAL-DUEL-PREDICTION")]
        public void TestWM001_实际对抗后黄资产才预测且未展示不触发()
        {
            foreach (var (yellow, shown) in new[] { (true, true), (false, true), (true, false) })
            {
                var game = BtFixture.Game();
                ClearHandsAndDecks(game);
                foreach (var asset in game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).ToArray())
                    game.ZoneManager.MoveToGraveyard(asset, 1);
                if (yellow) JzWmFixture.Asset(game, 1, CardColor.Yellow);
                var student = BtFixture.Hand(game, "WM001_cuxinxuesheng");
                var alternative = BtFixture.Hand(game, "WM085_maoshidezhaohuan");
                PutOnDeckTop(game, "wm001_prediction", 1, 0);
                PutOnDeckTop(game, "wm001_opponent", 2, 3);
                var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
                var input = TestGateway.InstallAny(game, new PendingGateway());
                BtFixture.Action(game);
                Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
                JzWmFixture.Settle(game);
                input.AnswerAt(0, shown ? student.UID : alternative.UID);
                JzWmFixture.Settle(game);
                if (input.PendingRequestAt(0)?.RequestKind == Script.Net.ChoiceRequest.Kind.ForceChoice)
                {
                    input.AnswerAt(0, SecretDuelRule.OwnSecretOption);
                    JzWmFixture.Settle(game);
                }
                var request = input.PendingRequestAt(0);
                if (yellow && shown)
                {
                    Assert.IsNotNull(request);
                    Assert.AreEqual(Script.Net.ChoiceRequest.Kind.Prediction, request.RequestKind);
                    Assert.AreEqual(1, request.Amount);
                    Assert.AreEqual(1, request.PlayerId);
                    input.AnswerLast();
                    JzWmFixture.Settle(game);
                }
                else Assert.IsNull(request);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
                Assert.IsTrue(game.StackManager.IsEmpty);
            }
        }

        [Scenario("SCN-WM036-REAL-DUEL-TARGET-MARKER")]
        public void TestWM036_真实对抗后计时者才选附属放标志()
        {
            foreach (bool chronologist in new[] { false, true })
            {
                var game = BtFixture.Game();
                ClearHandsAndDecks(game);
                game.ZoneManager.ClearCouncilZone(1);
                var template = ResourceLoader.Load<CouncilCardData>(CouncilDir +
                    (chronologist ? "MSJC013_jishizhe" : "MSJC001_weimushouwang") + ".tres");
                var council = game.CardManager.CreateCardInstance(template, 1);
                game.ZoneManager.MoveToCouncil(council, 1);
                var host = JzWmFixture.Field(game, JzWmFixture.Probe("wm036_duel_host"));
                var attachment = BtFixture.Hand(game, "WM038_xintulaoyin");
                game.ZoneManager.AttachAndRegister(attachment, host);
                JzWmFixture.Settle(game);
                int before = attachment.Counters.TryGetValue("时间标志", out int held) ? held : 0;
                var source = PutOnDeckTop(game, "wm036_placeholder", 1, 0);
                game.ZoneManager.MoveToGraveyard(source, 1);
                var shown = BtFixture.Hand(game, "WM036_jinguijin");
                game.ZoneManager.MoveToDeckTop(shown, 1);
                PutOnDeckTop(game, "wm036_duel_opponent", 2, 2);
                var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
                TestGateway.Install(game, new AutoAnswerGateway { PreferUid = attachment.UID });
                BtFixture.Action(game);
                Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
                JzWmFixture.Settle(game);
                Assert.AreEqual(before + (chronologist ? 1 : 0),
                    attachment.Counters.TryGetValue("时间标志", out int count) ? count : 0);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
                Assert.IsTrue(game.StackManager.IsEmpty);
            }
        }

        [Scenario("SCN-WM085-REAL-DUEL-PRINTED-BONUS")]
        public void TestWM085_真实展示加三战胜费用二且未展示不加分()
        {
            foreach (bool showSource in new[] { true, false })
            {
                var game = BtFixture.Game();
                ClearHandsAndDecks(game);
                var source = BtFixture.Hand(game, "WM085_maoshidezhaohuan");
                var alternative = PutOnDeckTop(game, "wm085_alternative", 1, 0);
                PutOnDeckTop(game, "wm085_opponent", 2, 2);
                var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
                TestGateway.Install(game, new AutoAnswerGateway { PreferUid = showSource ? source.UID : alternative.UID });
                BtFixture.Action(game);
                Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
                JzWmFixture.Settle(game);
                Assert.AreEqual(showSource ? 1 : 0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret));
                Assert.AreEqual(showSource ? 0 : 1, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret));
                Assert.AreEqual(CardZone.Deck, showSource ? source.CurrentZone : alternative.CurrentZone);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM004-REAL-DUEL-FLICKER-OR-DECLINE")]
        public void TestWM004_真实隐秘对抗平手也可选择闪烁或放弃()
        {
            foreach (var (yellow, showSource, accept) in new[]
                { (3, true, true), (3, true, false), (2, true, false), (3, false, false) })
            {
                var game = BtFixture.Game();
                ClearHandsAndDecks(game);
                var card = BtFixture.Hand(game, "WM004_xiangweizhuanhuashi");
                var ally = JzWmFixture.Field(game, JzWmFixture.Probe("wm004_ally"));
                var enemy = JzWmFixture.Field(game, JzWmFixture.Probe("wm004_enemy"), 2);
                var listener = JzWmFixture.Field(game, card.PlayerTemplate);
                var assets = game.ZoneManager.GetZoneCards(CardZone.AssetZone, 1).ToArray();
                foreach (var asset in assets) game.ZoneManager.MoveToGraveyard(asset, 1);
                for (int i = 0; i < yellow; i++) JzWmFixture.Asset(game, 1, CardColor.Yellow);
                var alternative = PutOnDeckTop(game, "wm004_alternative", 1, 4);
                PutOnDeckTop(game, "wm004_enemy_show", 2, 4);
                var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
                int allyVersion = ally.VersionId;
                int enemyVersion = enemy.VersionId;
                string area = ally.ZoneDetailId;
                Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
                JzWmFixture.Settle(game);
                gateway.AnswerAt(0, showSource ? card.UID : alternative.UID);

                if (yellow == 3 && showSource)
                {
                    var order = gateway.PendingRequestAt(0);
                    Assert.IsNotNull(order, "平手不拦该隐秘效果");
                    Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder, order.RequestKind);
                    Assert.IsTrue(order.OptionUids.SequenceEqual(new[] { card.UID }), "场上同名不参与收集");
                    Assert.IsFalse(order.OptionForced[0]);
                    Assert.AreEqual(CardZone.Deck, card.CurrentZone);
                    Assert.AreEqual(card, game.TurnManager.GetDeckOf(1).Last());
                    gateway.AnswerAt(0, accept ? card.UID : "");
                    if (accept)
                    {
                        var target = gateway.PendingRequestAt(0);
                        Assert.IsNotNull(target);
                        Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, target.RequestKind);
                        Assert.IsTrue(target.OptionUids.Contains(ally.UID));
                        Assert.IsFalse(target.OptionUids.Contains(enemy.UID));
                        gateway.AnswerAt(0, ally.UID);
                        BtFixture.AssertStacked(game, card);
                        Assert.AreEqual(allyVersion, ally.VersionId, "结算前未闪烁");
                        JzWmFixture.Settle(game);
                    }
                }
                Assert.IsNull(gateway.PendingRequestAt(0));
                Assert.AreEqual(accept, ally.VersionId != allyVersion);
                Assert.AreEqual(area, ally.ZoneDetailId);
                Assert.AreEqual(CardZone.AreaZone, ally.CurrentZone);
                Assert.IsFalse(ally.IsCovert);
                Assert.AreEqual(enemyVersion, enemy.VersionId);
                Assert.AreEqual(CardZone.AreaZone, listener.CurrentZone);
                Assert.IsTrue(game.StackManager.IsEmpty);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM005-DUEL-SHOWN-AND-BOARD-SEPARATE")]
        public void TestWM005_展示牌和场上胜利为不同触发且展示触发可放弃()
        {
            var game = BtFixture.Game();
            ClearHandsAndDecks(game);
            var envoy = BtFixture.Hand(game, "WM005_jiangongshijie");
            var listener = JzWmFixture.Field(game, envoy.PlayerTemplate);
            JzWmFixture.Asset(game, 1, CardColor.Yellow, MagicDomain.Blood);
            PutOnDeckTop(game, "envoy_draw", 1, 0);
            PutOnDeckTop(game, "opposing_show", 2, 0);
            var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
            Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
            JzWmFixture.Settle(game);
            gateway.AnswerAt(0, envoy.UID);
            gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
            var order = gateway.PendingRequestAt(0);
            Assert.IsNotNull(order);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder, order.RequestKind);
            Assert.AreEqual(2, order.OptionUids.Count, "只有展示牌的隐秘段和在场实例的胜利触发");
            Assert.IsTrue(order.OptionUids.ToHashSet().SetEquals(new[] { envoy.UID, listener.UID }));
            Assert.IsTrue(order.OptionForced.All(forced => !forced), "隐秘段可以放弃");
            Assert.AreEqual(CardZone.Deck, envoy.CurrentZone);
            Assert.AreEqual(CardZone.AreaZone, listener.CurrentZone);
            gateway.AnswerAt(0, "");
            Assert.IsTrue(game.StackManager.IsEmpty);
        }

        /// <summary>
        /// 【WM005＋WM009·2026-11-30 人工反馈】**同一次对抗收尾只开一个排序窗**。
        ///
        /// 场上 WM005-3 监听 `OnSecretDuelWon`，本次**展示牌** WM009-1 监听 `OnSecretDuelEnded`。
        /// 收尾四步（奖励 → 获胜事件 → 展示牌回底 → 结束事件）属于**同一次操作**，
        /// 必须落进同一个触发收集批次：修复前没有显式批次 ⇒ 两类事件各自开窗，
        /// 玩家得先给"抓一张"排序、再给"支付 2 消灭附属"排序，无法安排两者的先后。
        /// </summary>
        [Scenario("SCN-WM005-WM009-SAME-BATCH")]
        public void TestWM005与WM009_同一次对抗收尾只开一个排序窗()
        {
            var game = BtFixture.Game();
            ClearHandsAndDecks(game);
            var listener = JzWmFixture.Field(game, LoadWm("WM005_jiangongshijie"));  // 场上：只监听获胜
            for (int i = 0; i < 3; i++) JzWmFixture.Asset(game, 1, CardColor.Yellow, MagicDomain.Blood);
            // WM009 的目标：一个真实附属（结附到本方秘社，不与任何地区判定纠缠）
            var attachTmpl = Probe("t_wm009_attach", cost: 0);
            attachTmpl.CategoryFlag = CardCategory.Attachment;
            attachTmpl.Defense = -1;
            var attached = game.CardManager.CreateCardInstance(attachTmpl, 1);
            var councils = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1);
            Assert.IsTrue(councils.Count > 0, "前置：玩家1 有秘社");
            game.ZoneManager.AttachAndRegister(attached, councils[0]);

            var wm009 = BtFixture.Hand(game, "WM009_chenguichen");
            PutOnDeckTop(game, "p1_draw_probe", 1, 0);
            PutOnDeckTop(game, "p2_show", 2, 0);
            var duel = BtFixture.Hand(game, "WM083_yinmiduikang");

            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
            Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
            JzWmFixture.Settle(game);
            gateway.AnswerAt(0, wm009.UID);                        // 展示牌＝WM009
            gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);    // 奖励选择

            var order = gateway.PendingRequestAt(0);
            Assert.IsNotNull(order, "★收尾应停在触发排序窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder, order.RequestKind,
                "当前挂起的应是排序窗（不是支付/目标等其它决策）");
            Assert.AreEqual(1, gateway.CountOf(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder),
                "★同一次对抗收尾只能开一个排序窗（修复前：获胜事件与结束事件各开一个 ⇒ 2 次）");
            var ids = new HashSet<string>(order.OptionUids);
            Assert.IsTrue(ids.Contains(listener.UID), "★同一次排序里含 WM005-3（场上赢得对抗）");
            Assert.IsTrue(ids.Contains(wm009.UID), "★同一次排序里含 WM009-1（本次展示牌的「隐秘：」后段）");
            Assert.AreEqual(2, order.OptionUids.Count, "只有这两条，没有重复收集");
            Assert.AreEqual(CardZone.Deck, wm009.CurrentZone, "展示牌已按规则回底（收集发生在回底之后）");

            // —— 全放弃：一条都不入堆叠、不扣费、附属不动
            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            gateway.AnswerAt(0, "");
            Assert.IsTrue(game.StackManager.IsEmpty, "★放弃 ⇒ 一条都不入堆叠");
            Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "放弃不扣费");
            Assert.AreEqual(CardZone.AttachedZone, attached.CurrentZone, "放弃不消灭附属");
        }

        /// <summary>
        /// 【WM005＋WM009·2026-11-30】同一条断言走**调试/PM 入口**（`PmStartSecretDuelAsync`）。
        ///
        /// 为什么必须两条入口都测：普通卡效果路径外面还有原子锁（`ReleaseAtomicAndFlushTriggers`
        /// 会把锁内收集的触发合并开窗），所以"一个排序窗"**碰巧**成立；PM 入口直接调对抗流程、
        /// 没有那层锁 ⇒ 收尾四步各自开窗就暴露成 **2 个** `SelectTriggerOrder` 请求。
        /// 用 `AutoAnswerGateway`（每个请求都同步回包）让整条 async 链在测试里同步跑完。
        /// </summary>
        [Scenario("SCN-WM005-WM009-PM-BATCH")]
        public void TestWM005与WM009_PM发起的对抗也只开一个排序窗()
        {
            var game = BtFixture.Game();
            ClearHandsAndDecks(game);
            var listener = JzWmFixture.Field(game, LoadWm("WM005_jiangongshijie"));
            for (int i = 0; i < 3; i++) JzWmFixture.Asset(game, 1, CardColor.Yellow, MagicDomain.Blood);

            // WM009-1 的目标窗必须有合法候选，否则该触发在收集期就被过滤（窗里就少一条）
            var attachTmpl = Probe("t_wm009_attach_pm", cost: 0);
            attachTmpl.CategoryFlag = CardCategory.Attachment;
            attachTmpl.Defense = -1;
            var attached = game.CardManager.CreateCardInstance(attachTmpl, 1);
            game.ZoneManager.AttachAndRegister(attached, game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0]);

            var wm009 = BtFixture.Hand(game, "WM009_chenguichen");
            PutOnDeckTop(game, "pm_p1_probe", 1, 0);
            PutOnDeckTop(game, "pm_p2_probe", 2, 0);

            var gw = new AutoAnswerGateway { PreferUid = wm009.UID, NumberAnswer = 1 };
            TestGateway.InstallAny(game, gw);
            game.EffectEngine.PmStartSecretDuelAsync(1).GetAwaiter().GetResult();

            Assert.AreEqual(1, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder),
                "★PM/调试入口：同一次对抗收尾也只能开一个排序窗（修复前是 2 个：获胜事件一个、结束事件一个）");
            var order = gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder);
            Assert.IsNotNull(order, "应有一次触发排序请求");
            var ids = new HashSet<string>(order.OptionUids);
            Assert.IsTrue(ids.Contains(listener.UID), "同一次排序里含 WM005-3");
            Assert.IsTrue(ids.Contains(wm009.UID), "同一次排序里含 WM009-1（本次展示牌）");
            JzWmFixture.Settle(game);
        }

        [Scenario("SCN-WM010-GRAVE-DUEL-RETURN-STALE-SOURCE")]
        public void TestWM010_真实隐秘胜利后墓地来源被葬礼移走不回手()
        {
            foreach (bool respond in new[] { false, true })
            {
                var game = BtFixture.Game();
                ClearHandsAndDecks(game);
                var plan = BtFixture.Hand(game, "WM010_jihuasaergongzhidi");
                game.ZoneManager.MoveToGraveyard(plan, 1);
                PutOnDeckTop(game, "wm010_winner", 1, 4);
                PutOnDeckTop(game, "wm010_loser", 2, 0);
                var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
                Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
                JzWmFixture.Settle(game);
                var reward = gateway.PendingRequestAt(0);
                Assert.IsNotNull(reward);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ForceChoice, reward.RequestKind);
                gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);

                var order = gateway.PendingRequestAt(0);
                Assert.IsNotNull(order);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder, order.RequestKind);
                Assert.IsTrue(order.OptionUids.SequenceEqual(new[] { plan.UID }));
                Assert.IsFalse(order.OptionForced[0]);
                gateway.AnswerAt(0, plan.UID);
                var entry = game.StackManager.Entries.Single(e => e.SourceCardUid == plan.UID);
                Assert.AreEqual(plan.VersionId, entry.SourceVersionId);
                Assert.AreEqual(CardZone.Graveyard, plan.CurrentZone);

                if (respond) BtFixture.Response(game, "XQ049_zangli", plan);
                JzWmFixture.Settle(game);
                Assert.AreEqual(respond ? CardZone.Deck : CardZone.Hand, plan.CurrentZone,
                    "只有发动时墓地中的原版本可被该效果置入手中");
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-WM069-DUEL-WINNER-SEAL-FROM-DECK")]
        public void TestWM069_展示获胜可从牌库底封印原实例且其余情形不触发()
        {
            foreach (var (enemyCost, showWm069, accept, moveSource) in new[]
            {
                (2, true, true, false), (2, true, false, false), (6, true, false, false),
                (5, true, false, false), (2, false, false, false), (2, true, true, true),
            })
            {
                bool seals = accept && !moveSource;
                var game = BtFixture.Game();
                ClearHandsAndDecks(game);
                var card = BtFixture.Hand(game, "WM069_rudongdezaihuo");
                var sameName = JzWmFixture.Field(game, card.PlayerTemplate);
                var template = JzWmFixture.Probe("wm069_duel_host");
                template.Defense = -1;
                template.Strength = 1;
                var host = JzWmFixture.Field(game, template, 2);
                JzWmFixture.Asset(game, 1, CardColor.Purple);
                var alternative = PutOnDeckTop(game, "wm069_alternative", 1, 3);
                PutOnDeckTop(game, "wm069_opponent", 2, enemyCost);
                var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
                Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
                JzWmFixture.Settle(game);
                gateway.AnswerAt(0, showWm069 ? card.UID : alternative.UID);
                if (enemyCost != 5) gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);

                if (showWm069 && enemyCost == 2)
                {
                    var order = gateway.PendingRequestAt(0);
                    Assert.IsNotNull(order, "展示本卡且获胜应出现排序项");
                    Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder, order.RequestKind);
                    Assert.AreEqual(1, order.OptionUids.Count);
                    Assert.AreEqual(card.UID, order.OptionUids[0]);
                    Assert.IsFalse(order.OptionForced[0]);
                    Assert.AreEqual(CardZone.Deck, card.CurrentZone);
                    Assert.AreEqual(card, game.TurnManager.GetDeckOf(1).Last());
                    gateway.SuspendTriggerOrder = false;
                    gateway.AnswerAt(0, accept ? card.UID : "");
                    if (accept)
                    {
                        var target = gateway.PendingRequestAt(0);
                        Assert.IsNotNull(target);
                        Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, target.RequestKind);
                        Assert.IsTrue(target.OptionUids.Contains(host.UID), "敌方角色可作宿主");
                        gateway.AnswerAt(0, host.UID);
                        if (moveSource)
                        {
                            Assert.IsFalse(game.StackManager.IsEmpty, "选完目标后在结算前换版");
                            int version = card.VersionId;
                            game.ZoneManager.MoveToHand(card, 1);
                            Assert.IsTrue(card.VersionId != version);
                        }
                        JzWmFixture.Settle(game);
                    }
                }

                Assert.IsNull(gateway.PendingRequestAt(0));
                Assert.IsTrue(game.StackManager.IsEmpty);
                Assert.AreEqual(seals ? CardZone.SealedZone : showWm069 && !moveSource ? CardZone.Deck : CardZone.Hand, card.CurrentZone);
                Assert.AreEqual(seals ? host : null, card.SealedBy);
                Assert.AreEqual(seals ? 1 : 0, host.SealedCards?.Count ?? 0);
                Assert.AreEqual(showWm069 && !accept, game.TurnManager.GetDeckOf(1).Contains(card));
                Assert.AreEqual(CardZone.AreaZone, sameName.CurrentZone);
                Assert.AreEqual(seals, game.EffectEngine.IsTextBlank(host));
                Assert.AreEqual(seals ? 1 : 0, gateway.CountOf(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder)
                    - (showWm069 && enemyCost == 2 ? 1 : 0), "成功封印才独立收集一次压制触发");
            }
        }

        [Scenario("SCN-WM090-DUEL-PRINTED-AND-LIVE-BONUS")]
        public void TestWM090_茶叶按印刷隐秘值计分且暗藏卧底不减分()
        {
            foreach (bool covered in new[] { true, false })
            {
                var game = BtFixture.Game();
                ClearHandsAndDecks(game);
                var mole = JzWmFixture.Field(game, LoadWm("WM076_wodi"), 2);
                JzWmFixture.Settle(game);
                Assert.AreEqual(1, mole.ControllerId);
                if (covered) mole.SetCovert(true);
                var tea = game.CardManager.CreateCardInstance(LoadWm("WM090_chayezhanbufa"), 1);
                game.ZoneManager.MoveToDeckTop(tea, 1);
                PutOnDeckTop(game, "tea_opponent", 2, 2);
                var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
                BtFixture.Action(game);
                Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
                JzWmFixture.Settle(game);
                Assert.AreEqual(covered ? 1 : 0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret));
                Assert.AreEqual(covered ? 0 : 1, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret));
            }
        }

        [Scenario("SCN-SECRET-DUEL-REWARD-CANCELLATION-DISPLAY")]
        public void Test隐秘奖励_提示实际抵消对象并应用玩家选定的奖励()
        {
            foreach (bool chooseOwn in new[] { true, false })
            {
                var game = BtFixture.Game();
                ClearHandsAndDecks(game);
                PutOnDeckTop(game, "reward_winner", 1, 3);
                PutOnDeckTop(game, "reward_loser", 2, 2);
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed);
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret);
                var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
                JzWmFixture.Settle(game);
                var reward = gateway.PendingRequestAt(0);
                Assert.IsNotNull(reward);
                Assert.AreEqual(1, reward.PlayerId);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ForceChoice, reward.RequestKind);
                Assert.IsTrue(reward.OptionLabels[0].Contains("抵消己方秘社的 1 个【暴露】"));
                Assert.IsTrue(reward.OptionLabels[1].Contains("抵消对手秘社的 1 个【隐秘】"));
                Assert.AreEqual(CardZone.Stack, duel.CurrentZone);
                gateway.AnswerAt(0, chooseOwn ? SecretDuelRule.OwnSecretOption : SecretDuelRule.ExposeOpponentOption);
                Assert.AreEqual(chooseOwn ? 0 : 1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed));
                Assert.AreEqual(chooseOwn ? 1 : 0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Secret));
                Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret));
                Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed));
                Assert.AreEqual(CardZone.Graveyard, duel.CurrentZone);
            }
        }

        /// <summary>
        /// 【WM067-2·补证 2026-12-02】「双方卡牌上的隐秘能力框视作空白」必须连**「隐秘：」段的后续收益**一起封：
        /// 「隐秘：」段是**展示牌的**那一截框，框空白 ⇒ 它既不能加分（印刷/条件隐秘值，已由
        /// `SCN-WM067-BLANK-SECRET-BOX` 覆盖），也不能在本次对抗结束后触发。
        ///
        /// 判别力（正反两例同批）：
        ///  · 未横置 WM067（框空白）⇒ 展示 WM061 后**不应**出现排序窗，牌库一张不少；
        ///  · 同布景把 WM067 横置（框恢复）⇒ 排序窗里恰好是 WM061 那一条，答「执行」后真的磨一张。
        /// 只验一侧都过不了：把门禁写成"永远收集"或"永远不收集"，另一侧立刻红。
        ///
        /// 门禁位置：`TriggerRegistry` 收集前的 `isSecretDuelEnded && IsSecretBoxBlanked()` 提前返回
        /// （与「文本空白＝失去效果」同一处语义，但判据各自独立）。
        /// </summary>
        [Scenario("SCN-WM067-BLANK-SECRET-BOX-SUPPRESSES-SHOWN-AFTER-EFFECT")]
        public void TestWM067_隐秘框空白时展示牌的隐秘段后效不收集()
        {
            foreach (bool tapped in new[] { false, true })
            {
                var game = BtFixture.Game();
                ClearHandsAndDecks(game);
                var mutant = JzWmFixture.Field(game, LoadWm("WM067_jianmingtubianti"));
                mutant.IsTapped = tapped;   // false ⇒ 隐秘框空白；true ⇒ 正常
                Assert.AreEqual(!tapped, game.EffectEngine.IsSecretBoxBlanked(),
                    "前置：未横置时双方隐秘框空白");

                var shown = BtFixture.Hand(game, "WM061_tuguitu");   // 隐秘段：「在本次隐秘对抗后，将你牌库顶一张牌置于本方墓地」
                for (int i = 0; i < 3; i++) PutOnDeckTop(game, $"wm067_p1_fodder{i}", 1, 0);
                PutOnDeckTop(game, "wm067_p2_probe", 2, 3);          // 对手展示牌费用更高 ⇒ 我方必胜（赢家奖励窗才有意义）
                var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
                // 判据只数"我方牌库顶那几张探针"：对抗本身会把 WM083 送墓、也可能抓一张，
                // 直接比墓地总数会把这两件事算进后效里（首版就红在这）。
                int Fodder() => game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1)
                    .Count(c => (c.PlayerTemplate?.UID ?? "").StartsWith("wm067_p1_fodder"));

                var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
                Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
                JzWmFixture.Settle(game);
                gateway.AnswerAt(0, shown.UID);                       // 展示牌＝WM061
                gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);   // 奖励选择

                var order = gateway.PendingRequestAt(0);
                if (!tapped)
                {
                    Assert.AreEqual(0, gateway.CountOf(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder),
                        "★框空白期间，展示牌的「隐秘：」段不得收进排序窗");
                    Assert.IsNull(order, "★不应停在排序窗（这一局没有别的监听者）");
                    Assert.AreEqual(0, Fodder(),
                        "★后效没有触发 ⇒ 我方牌库没有一张被磨进墓地");
                }
                else
                {
                    Assert.IsNotNull(order, "★框恢复后应停在排序窗");
                    Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder, order.RequestKind);
                    Assert.AreEqual(1, order.OptionUids.Count, "只有展示牌那一条");
                    Assert.AreEqual(shown.UID, order.OptionUids[0], "★收进来的正是本次展示的 WM061");
                    Assert.IsFalse(order.OptionForced[0], "「隐秘：」段可以放弃");

                    gateway.SuspendTriggerOrder = false;
                    gateway.AnswerAt(0, shown.UID);
                    JzWmFixture.Settle(game);
                    Assert.AreEqual(1, Fodder(),
                        "★答「执行」后后效真的结算（恰好一张牌库顶的牌被磨进本方墓地）");
                }
                Assert.AreEqual(CardZone.Graveyard, duel.CurrentZone, "对抗本身照常收尾");
            }
        }

        // ==================== 搭台辅助 ====================

        /// <summary>
        /// 【WM061-2·2026-12-05】「隐秘：在本次隐秘对抗后，将你牌库顶的一张牌置于本方墓地」
        /// —— 本卡必须**真的作为展示牌参与过**这一场。
        ///
        /// 正例证据在 `TestWM067_隐秘框空白时展示牌的隐秘段后效不收集` 的 `tapped=true` 分支
        /// （展示 WM061 ⇒ 排序窗里只有它这一条 ⇒ 答「执行」后真磨一张）。本用例补**反例**：
        /// 同一场对抗、本方改用另一张牌展示 ⇒ WM061 没参与 ⇒ 不收集、牌库一张不少。
        /// 只验正例挡不住"任何对抗结束都磨一张"这类错实现。
        /// </summary>
        [Scenario("SCN-WM061-NOT-SHOWN-NO-MILL")]
        public void TestWM061_未作为展示牌参与时磨牌段不收集()
        {
            var game = BtFixture.Game();
            ClearHandsAndDecks(game);
            BtFixture.Hand(game, "WM061_tuguitu");                       // 在手，但**不**选它展示
            var alternative = BtFixture.Hand(game, "WM085_maoshidezhaohuan");
            for (int i = 0; i < 3; i++) PutOnDeckTop(game, $"wm061_p1_fodder{i}", 1, 0);
            PutOnDeckTop(game, "wm061_p2_probe", 2, 3);
            var duel = BtFixture.Hand(game, "WM083_yinmiduikang");
            // 只数"我方牌库顶那几张探针"：对抗本身会把 WM083 送墓、也可能抓一张，直接比墓地总数会算错
            int Fodder() => game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1)
                .Count(c => (c.PlayerTemplate?.UID ?? "").StartsWith("wm061_p1_fodder"));

            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
            Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
            JzWmFixture.Settle(game);
            gateway.AnswerAt(0, alternative.UID);                          // 展示牌＝另一张

            Assert.AreEqual(0, gateway.CountOf(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder),
                "★WM061 没参与这场对抗 ⇒ 它的「隐秘：」段不得进排序窗");
            Assert.AreEqual(0, Fodder(), "★一张都不磨（没参与就不触发）");
        }

        /// <summary>
        /// 【WM009-1·2026-12-05】「在本次隐秘对抗后，若你的资产区具有【黄】，你可以**支付2**，然后消灭目标附属」
        /// —— 补**正例**：付了 2 点才真的消灭。
        ///
        /// 已有反例在 `TestWM005与WM009_同一次对抗收尾只开一个排序窗`（放弃 ⇒ 不扣费、附属不动）。
        /// 只有反例挡不住"把 `OptionalPayCost` 写成 0（白嫖）"这类错实现 —— 这里钉住"付 2 才生效"。
        /// </summary>
        [Scenario("SCN-WM009-OPTIONAL-PAY-DESTROYS")]
        public void TestWM009_支付2才消灭目标附属()
        {
            var game = BtFixture.Game();
            ClearHandsAndDecks(game);
            for (int i = 0; i < 3; i++) JzWmFixture.Asset(game, 1, CardColor.Yellow, MagicDomain.Blood);

            // 目标：一个真实附属（结附到本方秘社，不牵涉地区判定）
            var attachTmpl = Probe("t_wm009_pay_attach", cost: 0);
            attachTmpl.CategoryFlag = CardCategory.Attachment;
            attachTmpl.Defense = -1;
            var attached = game.CardManager.CreateCardInstance(attachTmpl, 1);
            var councils = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1);
            Assert.IsTrue(councils.Count > 0, "前置：玩家1 有秘社");
            game.ZoneManager.AttachAndRegister(attached, councils[0]);

            var wm009 = BtFixture.Hand(game, "WM009_chenguichen");
            PutOnDeckTop(game, "p1_draw_probe", 1, 0);
            PutOnDeckTop(game, "p2_show", 2, 0);
            var duel = BtFixture.Hand(game, "WM083_yinmiduikang");

            var gateway = TestGateway.InstallAny(game, new PendingGateway { SuspendTriggerOrder = true });
            Assert.IsTrue(game.TurnManager.PlayCard(1, duel.UID, freePlay: true));
            JzWmFixture.Settle(game);
            gateway.AnswerAt(0, wm009.UID);                        // 展示牌＝WM009
            gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);    // 奖励选择

            var order = gateway.PendingRequestAt(0);
            Assert.IsNotNull(order, "收尾应停在触发排序窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder, order.RequestKind);
            Assert.IsTrue(order.OptionUids.Contains(wm009.UID), "排序窗里应有 WM009-1 这一条");

            int manaBefore = game.PlayerManager.GetAvailableMana(1);
            gateway.AnswerAt(0, wm009.UID);                        // 执行 WM009-1

            // 顺序＝「取完目标 → 入堆叠之前问一次是/否」（与 JC105 同一份用户口径）。
            var pick = gateway.PendingRequestAt(0);
            Assert.IsNotNull(pick, "「消灭**目标**附属」⇒ 应先开取目标窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, pick.RequestKind, "第一步＝取目标");
            Assert.IsTrue(pick.OptionUids.Contains(attached.UID), "候选里应有那张附属");
            gateway.AnswerAt(0, attached.UID);

            var pay = gateway.PendingRequestAt(0);
            Assert.IsNotNull(pay, "「你可以支付2」⇒ 取完目标、入堆叠前应开是/否窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ForceChoice, pay.RequestKind, "是/否二选一");
            Assert.IsTrue((pay.Prompt ?? "").Contains("2"), $"提示里应写明费用 2（实际：{pay.Prompt}）");
            Assert.AreEqual(CardZone.AttachedZone, attached.CurrentZone, "支付之前附属还在");

            var labels = pay.OptionLabels.ToList();
            int yes = labels.FindIndex(l => l != null && l.Contains("支付") && !l.Contains("不"));
            Assert.IsTrue(yes >= 0, $"支付窗应有『支付 2』（实际：{string.Join("|", labels)}）");
            Assert.AreEqual("支付 2", labels[yes], "按钮文案写明金额（与 JC105 同款）");
            gateway.AnswerAt(0, pay.OptionUids[yes]);
            JzWmFixture.Settle(game);

            Assert.AreEqual(manaBefore - 2, game.PlayerManager.GetAvailableMana(1), "★确实支付了 2 点");
            Assert.AreEqual(CardZone.Graveyard, attached.CurrentZone, "★付了才消灭目标附属");
        }

        private static PlayerCardData LoadWm(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var t = ResourceLoader.Load<PlayerCardData>(WmDir + uid + ".tres");
            Assert.IsNotNull(t, $"{uid} 的 .tres 应可加载");
            CardEffectFactory.EnsureEffects(t);
            return t;
        }

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261110 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        /// <summary>探针卡：只用来当"展示牌/动作来源"，不带任何效果。</summary>
        private static PlayerCardData Probe(string uid, int cost = 1, int secret = 0)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = cost,
                CategoryFlag = CardCategory.Character,
                Strength = 0,
                Defense = 1,
                SecretValue = secret,
                Colors = new Godot.Collections.Array<CardColor> { CardColor.Brown },
            };
            t._effectsInjected = true;
            return t;
        }

        /// <summary>给双方各放一张秘社（`StartMatch` 自带的那张必须先清掉，否则标志会落在另一张实例上）。</summary>
        private static void PutCouncils(GameInitializer game)
        {
            var tmpl = ResourceLoader.Load<CouncilCardData>(CouncilDir + "MSJC015_yinshi.tres");
            for (int pid = 1; pid <= 2; pid++)
            {
                game.ZoneManager.ClearCouncilZone(pid);
                game.ZoneManager.MoveToCouncil(game.CardManager.CreateCardInstance(tmpl, pid), pid);
            }
        }

        /// <summary>清空双方手牌与牌库，让"步骤①取牌库顶"的输入完全可控。</summary>
        private static void ClearHandsAndDecks(GameInitializer game)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(game.CardManager.GetHandCardsByOwner(pid)))
                    game.ZoneManager.MoveToGraveyard(c, pid);
                foreach (var c in new List<CardInstance>(game.TurnManager.GetDeckOf(pid)))
                {
                    game.TurnManager.RemoveCardFromDeckOf(pid, c);
                    game.ZoneManager.MoveToGraveyard(c, pid);
                }
            }
        }

        /// <summary>放到牌库**顶**（索引 0）。后放的压在上面 ⇒ 最后一次调用的是顶张。</summary>
        private static CardInstance PutOnDeckTop(GameInitializer game, string uid, int pid, int cost)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid, cost), pid);
            game.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static CardInstance PutInHand(GameInitializer game, string uid, int pid, int cost)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid, cost), pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tmpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        /// <summary>一次隐秘对抗（无网关 ⇒ 展示牌取手牌第一张，确定性）。</summary>
        private static EffectData DuelEffect()
            => new EffectData
            {
                EffectId = "T_SecretDuel",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.SecretDuel },
                },
                Duration = "瞬时",
            };

        /// <summary>动作来源卡：放墓地里（不属于手牌/牌库/场上，不污染任何输入）。</summary>
        private static CardInstance DeadSource(GameInitializer game, int pid)
        {
            var src = game.CardManager.CreateCardInstance(Probe("T_sd_src"), pid);
            game.ZoneManager.MoveToGraveyard(src, pid);
            return src;
        }

        /// <summary>
        /// 对抗会**把触发推进排序窗并直接入堆叠**（无视图时降级为"按收集顺序入栈"），
        /// 但不会自己结算 —— 这里反射调用私有 `ResolveStackTop` 把堆叠跑空。
        /// </summary>
        private static void SettleStack(GameInitializer game)
        {
            var m = typeof(TurnManager).GetMethod("ResolveStackTop", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(m, "找不到 ResolveStackTop（改名了就更新本用例）");
            m.Invoke(game.TurnManager, null);
        }

        private static bool Has(List<CardInstance> list, CardInstance card)
        {
            foreach (var c in list) if (ReferenceEquals(c, card)) return true;
            return false;
        }

        // ==================== ① 正例：本卡参与 ⇒ 对抗结束后磨一张 ====================

        /// <summary>
        /// WM061 作为展示牌参与对抗 ⇒ 「在本次隐秘对抗后，将你牌库顶的一张牌置于本方墓地」触发。
        /// 同时钉住**回底后再磨**：牌库 [C,B,A] → 步骤①取 C → 回底 WM061 ⇒ [B,A,WM061]
        /// → 磨掉的是 **B**，最终 [A,WM061]。
        /// </summary>
        [Scenario("SCN-WM061-BOUNDARY-DA54CF0C57")]
        public void Test隐秘段_本卡参与才触发磨牌()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);

            var wm = game.CardManager.CreateCardInstance(LoadWm("WM061_tuguitu"), 1);
            game.ZoneManager.MoveToHand(wm, 1);                       // 先入手 ⇒ 手牌第一张 = WM061

            var a = PutOnDeckTop(game, "T_sd_a", 1, cost: 1);
            var b = PutOnDeckTop(game, "T_sd_b", 1, cost: 1);
            var c = PutOnDeckTop(game, "T_sd_c", 1, cost: 2);          // 顶张
            PutInHand(game, "T_sd_p2", 2, cost: 1);                    // P2 的展示牌（1 点，必输）

            game.EffectEngine.ResolveEffect(DuelEffect(), DeadSource(game, 1), null);
            SettleStack(game);

            var deck = game.TurnManager.GetDeckOf(1);
            var grave = game.CardManager.GetGraveyardCardsByOwner(1);

            Assert.IsTrue(Has(deck, wm), "WM061 应已回牌库底（展示牌归位）");
            Assert.IsFalse(Has(deck, c), "前置：步骤①把牌库顶 C 置入了手牌（它该回底）");
            Assert.IsFalse(Has(deck, b), "回底之后牌库顶是 B ⇒ B 应被磨掉");
            Assert.IsTrue(Has(grave, b), "B 应在本方墓地（『将你牌库顶的一张牌置于本方墓地』）");
            Assert.IsTrue(deck.Count > 0 && ReferenceEquals(deck[0], a),
                "最终牌库顶应是 A（磨的是**回底之后**的牌库顶，不是回底前那张）");
        }

        // ==================== ② 负例：未参与的场上同名卡不得触发 ====================

        /// <summary>
        /// 场上有一张 WM061，但**本次对抗的展示牌不是它** ⇒ 一条都不许触发。
        ///
        /// 判别力：若按"扫场上实例"收集（旧行为），这张场上的 WM061 会收到广播 ⇒ 磨掉我方牌库顶 D。
        /// 断言写两处：牌库张数与"顶张仍是 D"，任一处被磨都会红。
        /// </summary>
        [Scenario("SCN-WM061-BOUNDARY-DA54CF0C57")]
        public void Test隐秘段_未参与的场上同名卡不触发()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);
            var areas = game.AreaManager.GetOrderedAreaUids();

            OnField(game, LoadWm("WM061_tuguitu"), 1, areas[0]);       // 场上同名卡（不参与对抗）

            var show = PutInHand(game, "T_sd_show", 1, cost: 9);        // P1 的展示牌（先入手 ⇒ 第一张）
            var d = PutOnDeckTop(game, "T_sd_d", 1, cost: 1);
            var e = PutOnDeckTop(game, "T_sd_e", 1, cost: 1);           // 顶张，会被步骤①取走
            PutInHand(game, "T_sd_p2b", 2, cost: 1);

            game.EffectEngine.ResolveEffect(DuelEffect(), DeadSource(game, 1), null);
            SettleStack(game);

            var deck = game.TurnManager.GetDeckOf(1);
            var grave = game.CardManager.GetGraveyardCardsByOwner(1);

            Assert.IsFalse(Has(grave, d), "场上那张 WM061 没参与本次对抗 ⇒ 不得磨牌（磨到了 D）");
            Assert.IsTrue(Has(deck, d), "D 应仍在牌库");
            Assert.IsTrue(Has(deck, show), "P1 的展示牌（探针）应回牌库底");
            Assert.IsFalse(Has(deck, e), "前置：步骤①取走了顶张 E");
        }

        // ==================== ③ 平手也算「本次对抗后」 ====================

        /// <summary>
        /// 平手（点数相等，无人获胜）**仍然是"本次隐秘对抗后"** ⇒ WM061 照常触发。
        /// 判别力：任何用 `WinnerIsSelf` 之类"赢了"谓词实现的做法，会在本用例变红。
        /// </summary>
        public void Test隐秘段_平手也触发()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);

            var wm = game.CardManager.CreateCardInstance(LoadWm("WM061_tuguitu"), 1);
            game.ZoneManager.MoveToHand(wm, 1);                         // 2 费 + 隐秘 2 = 4 点

            var a = PutOnDeckTop(game, "T_sd_tie_a", 1, cost: 1);
            var b = PutOnDeckTop(game, "T_sd_tie_b", 1, cost: 1);       // 顶张
            PutInHand(game, "T_sd_tie_p2", 2, cost: 4);                 // 4 费无隐秘 = 4 点 ⇒ 平手

            game.EffectEngine.ResolveEffect(DuelEffect(), DeadSource(game, 1), null);
            SettleStack(game);

            var deck = game.TurnManager.GetDeckOf(1);
            var grave = game.CardManager.GetGraveyardCardsByOwner(1);

            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret), "平手 ⇒ 不放【隐秘】");
            Assert.AreEqual(0, CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed), "平手 ⇒ 不放【暴露】");
            Assert.IsTrue(Has(grave, a), "平手也要触发『本次对抗后磨一张』（磨到 A）");
            Assert.IsFalse(Has(deck, b), "前置：顶张 B 被步骤①取走");
            Assert.IsTrue(Has(deck, wm), "WM061 回牌库底");
        }

        // ==================== ④ 只有参与的**那张**触发，与拥有者身份无关 ====================

        /// <summary>
        /// P2 展示 WM061、P1 展示探针：只有 **P2 那张**触发（磨 P2 的牌库）；
        /// P1 场上的同名卡依旧不触发（P1 牌库不动）。
        /// </summary>
        public void Test隐秘段_只触发参与的那张不按玩家归属()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);
            var areas = game.AreaManager.GetOrderedAreaUids();

            OnField(game, LoadWm("WM061_tuguitu"), 1, areas[0]);        // P1 场上：不参与

            PutInHand(game, "T_sd_p1_show", 1, cost: 9);                // P1 展示牌（9 点，胜）
            // 牌库放两张：顶张会被步骤①取进手牌（不回底），垫底那张留在牌库当"会不会被磨"的观测点。
            var p1Low = PutOnDeckTop(game, "T_sd_p1_low", 1, cost: 1);
            var p1Top = PutOnDeckTop(game, "T_sd_p1_top", 1, cost: 1);

            var wm2 = game.CardManager.CreateCardInstance(LoadWm("WM061_tuguitu"), 2);
            game.ZoneManager.MoveToHand(wm2, 2);                        // P2 展示牌 = WM061
            var p2Low = PutOnDeckTop(game, "T_sd_p2_low", 2, cost: 1);
            var p2Top = PutOnDeckTop(game, "T_sd_p2_top", 2, cost: 1);  // 步骤①取走

            game.EffectEngine.ResolveEffect(DuelEffect(), DeadSource(game, 1), null);
            SettleStack(game);

            var deck1 = game.TurnManager.GetDeckOf(1);
            var deck2 = game.TurnManager.GetDeckOf(2);
            var grave2 = game.CardManager.GetGraveyardCardsByOwner(2);

            Assert.IsFalse(Has(deck1, p1Top), "前置：P1 牌库顶被步骤①取进手牌");
            Assert.IsTrue(Has(deck1, p1Low), "P1 牌库剩的那张不得被磨（P1 那张 WM061 在场上、没参与对抗）");
            Assert.IsFalse(Has(deck2, p2Top), "前置：P2 牌库顶被步骤①取进手牌");
            Assert.IsTrue(Has(grave2, p2Low), "P2 的 WM061 参与了 ⇒ 磨 P2 牌库顶（回底之后那张）");
            Assert.IsTrue(Has(deck2, wm2), "P2 的 WM061 回牌库底");
        }

        // ==================== ⑤ 顺序：先回底、再结算 ====================

        /// <summary>
        /// 「卡回到卡组**之后**效果才进排序窗」——用**牌库只有 1 张**的边界钉住"磨的是归位后的牌库顶"：
        /// 步骤①把唯一那张取进手牌 ⇒ 牌库空 ⇒ 回底 WM061 ⇒ 牌库 [WM061] ⇒ 磨 1 张**磨到它自己**。
        ///
        /// ⚠ 诚实说明：本用例**区分不了**两种顺序 —— 触发是"先收集、后结算"，真正的结算发生在
        /// `SettleStack`（那时回底早就做完了），所以顺序反着写它照样绿（已实测）。
        /// 顺序由 ⑥ 的源码契约钉住；本用例管的是"磨的确实是归位后的牌库顶"（含"牌库只剩展示牌 ⇒ 它自己被磨"）。
        /// </summary>
        public void Test隐秘段_磨的是归位后的牌库顶()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);

            var wm = game.CardManager.CreateCardInstance(LoadWm("WM061_tuguitu"), 1);
            game.ZoneManager.MoveToHand(wm, 1);
            var only = PutOnDeckTop(game, "T_sd_only", 1, cost: 1);
            PutInHand(game, "T_sd_only_p2", 2, cost: 1);

            game.EffectEngine.ResolveEffect(DuelEffect(), DeadSource(game, 1), null);
            SettleStack(game);

            var deck = game.TurnManager.GetDeckOf(1);
            var grave = game.CardManager.GetGraveyardCardsByOwner(1);

            // 展示牌必须是 WM061（手牌第一张）。若不是，说明"步骤①的顶张排到了它前面"，
            // 本用例的边界前提不成立 —— 下面两条断言会在这种情况下直接红，不要调宽断言。
            Assert.IsTrue(Has(grave, wm),
                "WM061 应被自己磨进墓地（先回底、牌库只剩它 ⇒ 磨 1 = 它自己）。"
                + "若这里红，先确认展示牌确实是 WM061（手牌顺序）");
            Assert.IsTrue(Has(game.TurnManager.GetHandOf(1), only),
                "only 是步骤①置入手牌的那张、不是展示牌 ⇒ 不回底，仍留在手牌（不得被磨）");
            Assert.AreEqual(0, deck.Count, "牌库应被磨空");
        }

        // ==================== ⑥ 源码契约：回底必须写在广播之前 ====================

        /// <summary>
        /// 顺序属于**跨文件契约**（`EffectEngine.SecretDuelApplyRewardAndFinish` 里
        /// 回底 → `emit.SecretDuelEnded`）。它**不是**行为差异（本管线先收集后结算，两序最终结果一样，
        /// ⑤ 已实测），而是用户 2026-11-10 口径的**意图护栏**：收集发生在广播那一刻、会读来源卡实时状态，
        /// 所以"回底在前"才是对的时点。留这条契约，防后续"整理顺序"时对调两行又把口径丢了。
        /// </summary>
        public void Test源码契约_回底先于隐秘对抗结束广播()
        {
            string path = ProjectSettings.GlobalizePath("res://Script/Manager/EffectEngine.cs");
            var lines = System.IO.File.ReadAllLines(path);

            int start = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("private void SecretDuelApplyRewardAndFinish", System.StringComparison.Ordinal))
                { start = i; break; }
            }
            Assert.IsTrue(start >= 0, "找不到 SecretDuelApplyRewardAndFinish（改名了就更新本用例）");

            var sb = new System.Text.StringBuilder();
            for (int i = start; i < lines.Length; i++) sb.AppendLine(lines[i]);
            string body = sb.ToString();

            int ret = body.IndexOf("SecretDuelReturnShownToBottom(st.Shown1)", System.StringComparison.Ordinal);
            int ended = body.IndexOf("emit.SecretDuelEnded(", System.StringComparison.Ordinal);

            Assert.IsTrue(ret >= 0, "方法体里找不到 `SecretDuelReturnShownToBottom(st.Shown1)`（回底动作被挪走？）");
            Assert.IsTrue(ended >= 0, "方法体里找不到 `emit.SecretDuelEnded(`（广播点被挪走？）");
            Assert.IsTrue(ret < ended,
                "回底必须写在 `emit.SecretDuelEnded` **之前**：卡回到卡组之后，「隐秘：」效果才进排序窗。"
                + "反序会让 BQ010 把展示牌从手牌拿走（回底见 CurrentZone != Hand 就不追回）");
        }
    }
}
