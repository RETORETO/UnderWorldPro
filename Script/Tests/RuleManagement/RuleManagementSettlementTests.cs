using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【S07】结算会话、决策规范与清理（`SETTLEMENT.SESSION`）。
    ///
    /// <para>修的是什么：结算"是否还在飞"此前由三个互不知道的字段拼出来
    /// （`_pendingChain` / `_pendingResolve` / `_deferredSorcery`），后果都是**外部可见**的：</para>
    ///  · **重复收尾**：同一轮收尾被两次调用各跑一遍（快照发两份、免费打出队列重跑）；
    ///  · **换局残留**：`ResetAll` 只清前两个字段，`_deferredSorcery` 与检视批次活过换局 ⇒
    ///    上一局的旧回包能把旧卡续进新局。
    ///
    /// <para>本套件只认**可观察事实**：会话状态、决策持锁深度、手牌增量、`HasPendingSettlement`。
    /// 不断言"日志里出现了某句话"。</para>
    /// </summary>
    public class RuleManagementSettlementTests : TestRunner
    {
        private const string JcDir = "res://Cards/Data/PlayerCards/JC/";
        private const string XqDir = "res://Cards/Data/PlayerCards/XQ/";

        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261114 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string dir, string file)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(dir + file + ".tres");
            Assert.IsNotNull(tmpl, "应能加载模板：" + file);
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character, int defense = 3,
            string subs = null)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 0, CategoryFlag = cat, Defense = defense,
            };
            if (!string.IsNullOrEmpty(subs)) t.SubCategories.Add(subs);
            t._effectsInjected = true;
            return t;
        }

        private static EffectData Effect(PlayerCardData tpl, string id)
        {
            foreach (var e in tpl.EffectDataList) if (e != null && e.EffectId == id) return e;
            return null;
        }

        private static CardInstance ToHand(GameInitializer game, PlayerCardData tpl, int pid)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid).Count;

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        /// <summary>给玩家 n 个可横置的资产（＝可用费用 ＋ **全色全领域忠诚**，见 S05 记录里的坑）。</summary>
        private static void GiveMana(GameInitializer game, int pid, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var asset = new PlayerCardData
                {
                    UID = $"T_s07_asset_{pid}_{i}", CardName = $"探针资产_{pid}_{i}",
                    Cost = 0, CategoryFlag = CardCategory.Attachment, Defense = -1,
                };
                foreach (CardColor c in System.Enum.GetValues<CardColor>()) asset.Colors.Add(c);
                foreach (MagicDomain d in System.Enum.GetValues<MagicDomain>()) asset.MagicDomains.Add(d);
                asset._effectsInjected = true;
                var inst = game.CardManager.CreateCardInstance(asset, pid);
                game.ZoneManager.MoveToAsset(inst, pid);
            }
        }

        private static void AdvanceToAction(GameInitializer game, int pid)
        {
            var tm = game.TurnManager;
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
        }

        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>牌库顶放两张探针（保证"抓 2 张"抓得到，结果会是 Completed 而不是部分完成）。</summary>
        private static void SeedDeck(GameInitializer game, int pid, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var c = game.CardManager.CreateCardInstance(Probe($"T_s07_deck_{pid}_{i}"), pid);
                game.ZoneManager.MoveToDeckBottom(c, pid, true);
            }
        }

        /// <summary>把 JC130（「抓两张，然后弃一张」）摆到"弃牌窗已打开"的状态，返回网关。</summary>
        private static (GameInitializer game, PendingGateway gw, CardInstance spell, int handBefore)
            OpenJC130DiscardWindow()
        {
            var game = NewGame();
            Area(game, 0);
            ToHand(game, Probe("T_s07_130_h1"), 1);
            ToHand(game, Probe("T_s07_130_h2"), 1);
            SeedDeck(game, 1, 2);
            var spell = ToHand(game, Load(JcDir, "JC130_shenruyanjiu"), 1);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);

            int before = HandCount(game, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, null, null), "前置：JC130 应能打出");
            ResolveStack(game);
            return (game, gw, spell, before);
        }

        // ==================== ① 挂起中：状态、持锁、后段未落地 ====================

        /// <summary>
        /// 等玩家选"弃哪张"期间：会话必须是 `AwaitingInput`、决策持锁在握、**牌还没弃**（后段未落地）。
        /// 回包后：会话 `Completed`、持锁释放、确实弃掉一张。
        /// </summary>
        public void TestJC130_弃牌窗挂起时状态与持锁()
        {
            var (game, gw, _, before) = OpenJC130DiscardWindow();

            Assert.AreEqual(1, gw.PendingCount, "此刻应恰好有一个待回包请求（弃牌窗）");
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "待回包请求不得为空");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, req.RequestKind, "等的是'选一张手牌'");
            // 请求号必须真实存在：会话的"重复回包"判据全靠它，空号会让去重静默失效。
            Assert.IsFalse(string.IsNullOrEmpty(req.RequestId), "网关请求必须带 RequestId（否则无法判重复回包）");

            var session = game.EffectEngine.CurrentSettlement;
            Assert.IsNotNull(session, "结算中必须有会话");
            Assert.AreEqual(SettlementState.AwaitingInput, session.State, "等回包 ⇒ AwaitingInput");
            Assert.AreEqual(req.RequestId, session.PendingRequestId, "会话要知道自己在等哪个请求");

            Assert.IsTrue(game.TurnManager.DecisionHoldDepth > 0, "挂起期间必须持有决策持锁");

            // 抓牌已完成、弃牌未发生：手牌 ＝ 起点 − 1（法术离手）＋ 2（抓牌）
            Assert.AreEqual(before + 1, HandCount(game, 1), "挂起期间：抓 2 已完成、弃 1 尚未发生");

            int discardTarget = HandCount(game, 1);
            gw.AnswerOldest();

            Assert.AreEqual(discardTarget - 1, HandCount(game, 1), "回包后确实弃掉一张");
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, "回包后必须释放决策持锁");
            Assert.AreEqual(SettlementState.Completed, session.State, "链跑完 ⇒ Completed");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "收尾后不得再有挂起");
        }

        // ==================== ② 重复收尾只执行一次 ====================

        /// <summary>
        /// 同一结算世代内再调一次收尾 ⇒ 必须被拦下（快照/免费打出都是外部可见副作用）。
        /// 判据取自会话自身（`DuplicateTailCount`），不依赖日志。
        /// </summary>
        public void Test重复收尾只执行一次()
        {
            var (game, gw, _, _) = OpenJC130DiscardWindow();
            gw.AnswerOldest();

            var session = game.EffectEngine.CurrentSettlement;
            Assert.IsNotNull(session, "结算后仍应能取到会话（已 Completed）");
            int tailsBefore = session.TailRuns;
            int dupBefore = session.DuplicateTailCount;

            game.TurnManager.OnEngineChainSettled();

            Assert.AreEqual(dupBefore + 1, session.DuplicateTailCount,
                "同一世代重复收尾必须被识别并跳过");
            Assert.AreEqual(tailsBefore, session.TailRuns, "被跳过的那次不得计入已执行收尾");
        }

        // ==================== ③ 取消有明确落点并解锁 ====================

        /// <summary>
        /// 玩家在弃牌窗点取消：**不弃牌**（该选择的既定语义），但持锁必须释放、会话不得卡在等待。
        /// 取消 ≠ 整条链 Aborted —— 会话应正常收尾（`Completed`）。
        /// </summary>
        public void Test弃牌取消不弃牌但释放持锁()
        {
            var (game, gw, _, before) = OpenJC130DiscardWindow();
            int handAtWindow = HandCount(game, 1);
            var session = game.EffectEngine.CurrentSettlement;

            gw.AnswerAt(0, "");   // 空串＝取消

            Assert.AreEqual(handAtWindow, HandCount(game, 1), "取消弃牌 ⇒ 一张都不弃");
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, "取消也必须释放决策持锁（否则整局死锁）");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "取消后不得留下挂起");
            Assert.IsNotNull(session);
            Assert.AreEqual(SettlementState.Completed, session.State,
                "取消是'该选择的既定语义'，不等于整条链 Aborted");
            // 对照：抓牌确实发生过（否则"不弃牌"可以靠"整条效果都没跑"通过）
            Assert.AreEqual(before + 1, HandCount(game, 1), "抓 2 仍应发生（只有弃牌被取消）");
        }

        // ==================== ④ 换局：终止会话、丢弃残留 ====================

        /// <summary>
        /// 换局后：会话必须 `Aborted`、挂起与延后上下文必须清空、决策持锁归零；
        /// 之后到达的旧续算请求（模拟上一局的 UI 回调）**不得**再续算。
        ///
        /// 为什么这是真缺陷：`ResetAll` 此前只清 `_pendingChain` / `_pendingResolve`，
        /// `_deferredSorcery`（检视确认后待续的事务卡）与检视批次活过换局 ⇒ 旧回包把上局的卡续进新局。
        /// </summary>
        public void Test换局终止会话且旧续算不再执行()
        {
            var (game, gw, _, _) = OpenJC130DiscardWindow();
            var oldSession = game.EffectEngine.CurrentSettlement;
            Assert.IsNotNull(oldSession);
            Assert.AreEqual(SettlementState.AwaitingInput, oldSession.State, "前置：此刻正在等回包");

            game.ResetMatch();

            Assert.AreEqual(SettlementState.Aborted, oldSession.State,
                "换局必须把上一局的会话置为 Aborted（否则旧回包无法判定自己已过期）");
            Assert.IsFalse(string.IsNullOrEmpty(oldSession.AbortReason), "终止必须留下原因");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement,
                "换局必须同时清掉挂起链与延后结算（旧实现漏了 `_deferredSorcery` 与检视批次）");
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, "换局后决策持锁必须归零");

            // 旧续算请求（链式回调）到达：必须被入口闸门丢掉，且不改变任何状态
            int genBefore = game.EffectEngine.SettlementGeneration;
            game.EffectEngine.ContinuePendingChain();
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "旧续算不得重新制造挂起");
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, "旧续算不得重新持锁");
            Assert.AreEqual(genBefore, game.EffectEngine.SettlementGeneration,
                "丢弃旧续算不应再推进代次");

            // 真实形态：上一局挂着的**网关回包**在新局之后才到（玩家点了窗口 / 网络延迟）。
            // 必须按『取消』处理，一个卡位都不能动——否则就是"旧回包把旧卡续进新局"。
            int p1Hand = HandCount(game, 1);
            int p2Hand = HandCount(game, 2);
            gw.AnswerOldest();
            Assert.AreEqual(p1Hand, HandCount(game, 1), "旧回包不得弃新局的手牌");
            Assert.AreEqual(p2Hand, HandCount(game, 2), "旧回包不得影响对手手牌");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "旧回包处理后仍不得留下挂起");
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, "旧回包不得重新持锁");
        }

        // ==================== ⑤ 会话契约本身：请求号只消费一次 ====================

        /// <summary>
        /// 同一 `RequestId` 只允许成功续算一次；终态后 `Begin/AwaitInput/Resume` 一律拒绝。
        /// 这三条是"重复回包不执行两次""换局后旧回包不算数"的**判据本身**，所以直接测契约。
        /// </summary>
        public void Test会话_请求号只消费一次且终态不可逆()
        {
            var s = new SettlementSession(1, 0);
            Assert.AreEqual(SettlementState.Idle, s.State, "新会话应为 Idle");
            Assert.IsTrue(s.Begin(), "Idle → Active");
            Assert.IsFalse(s.Begin(), "已在执行时再 Begin 不算数");

            Assert.IsTrue(s.AwaitInput("r1"));
            Assert.AreEqual(SettlementState.AwaitingInput, s.State);
            Assert.IsTrue(s.Resume("r1"), "首次回包应被消费");
            Assert.IsFalse(s.Resume("r1"), "**同一请求号第二次回包必须被拒**");
            Assert.AreEqual(1, s.DuplicateResumeCount, "重复回包要计数，便于诊断");
            Assert.AreEqual(1, s.ResumeCount, "只算一次续算");

            Assert.IsTrue(s.AwaitInput("r2"));
            Assert.IsTrue(s.Resume("r2"), "另一个请求号照常消费");

            // 无请求号的链式挂起：不做去重（没有 correlation id），但仍要能续算
            Assert.IsTrue(s.AwaitInput(""));
            Assert.IsTrue(s.Resume(""), "无号挂起允许续算（幂等由调用方先清空链保证）");

            Assert.IsTrue(s.Complete());
            Assert.IsTrue(s.IsTerminal);
            Assert.IsFalse(s.Complete(), "终态不可再次完成");
            Assert.IsFalse(s.Resume("r3"), "终态后不得续算");
            Assert.IsFalse(s.AwaitInput("r3"), "终态后不得再进入等待");

            // 收尾闸门：同一世代只放行一次（"重复收尾不执行两次"的判据本身）；
            // 每次挂起/续算都会推进世代，故正常的多段挂起链不会被自己挡住。
            var tail = new SettlementSession(3, 0);
            tail.Begin();
            Assert.IsTrue(tail.TryBeginTail(), "第一轮收尾应放行");
            Assert.IsFalse(tail.TryBeginTail(), "**同一世代第二次收尾必须被拒**");
            Assert.AreEqual(1, tail.TailRuns, "被拒的那次不得计入已执行");
            Assert.IsTrue(tail.AwaitInput("x"), "再挂起一次 → 世代推进");
            Assert.IsTrue(tail.Resume("x"));
            Assert.IsTrue(tail.TryBeginTail(), "世代已变 ⇒ 新一轮收尾照常放行（多段挂起链不被误挡）");

            var aborted = new SettlementSession(2, 0);
            aborted.Begin();
            Assert.IsTrue(aborted.Abort("换局"));
            Assert.AreEqual(SettlementState.Aborted, aborted.State);
            Assert.IsFalse(aborted.Abort("再次换局"), "已终止不再重复终止");
            Assert.IsFalse(aborted.Begin(), "终止后不得重新开始");
        }

        // ==================== ⑤b 真实卡：XQ044 检索窗（执行包点名） ====================

        /// <summary>
        /// 【S07·执行包点名 XQ044 Search】检索窗挂起期间的可观察事实：
        ///  · 会话 `AwaitingInput`、决策持锁在握、`HasPendingSettlement` 为真；
        ///  · 梦境牌**仍在牌库**（未取出）、目标角色身上**没有多出封印**（后段未落地）；
        ///  · **事务卡仍在堆叠区** —— `HasPendingSettlement` 为真 ⇒ 送墓被暂缓（"函数返回不是完成信号"）。
        /// 回包后才落地：梦境牌封印到目标、事务卡进墓**一次**、会话 `Completed`、持锁归零。
        ///
        /// 为什么"事务卡在堆叠区"必须单独断：这张卡的价值全在"检索没做完之前它不能先死"——
        /// 卡一旦先送墓，`TargetKind.Graveyard` 之类的后续解析就会把它自己当候选（FIX06 的原症状）。
        /// </summary>
        [Scenario("SCN-CONTRACT-PENDING-ZONE")]
        [Scenario("SCN-XQ044-1-PENDING-STILL-ON-STACK")]
        public void TestXQ044_检索窗挂起时未落地且事务卡暂缓送墓()
        {
            var game = NewGame();
            var area = Area(game, 0);
            var target = OnField(game, Probe("T_s07_044_host"), 2, area);
            var dream = game.CardManager.CreateCardInstance(Probe("T_s07_044_dream", subs: "梦境"), 1);
            game.ZoneManager.MoveToDeckBottom(dream, 1);
            var spell = ToHand(game, Load(XqDir, "XQ044_suifengrumeng"), 1);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, target.UID),
                "前置：XQ044 应能打出（目标角色＋牌库里有梦境牌）");
            ResolveStack(game);

            Assert.AreEqual(1, gw.PendingCount, "检索窗必须真的挂起（有唯/多候选都要问玩家）");
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "待回包请求不得为空");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectDeckCard, req.RequestKind, "等的是'从牌库选一张'");
            Assert.IsFalse(string.IsNullOrEmpty(req.RequestId), "请求号非空（重复回包判据靠它）");

            var session = game.EffectEngine.CurrentSettlement;
            Assert.IsNotNull(session, "结算中必须有会话");
            Assert.AreEqual(SettlementState.AwaitingInput, session.State, "等回包 ⇒ AwaitingInput");
            Assert.IsTrue(game.TurnManager.DecisionHoldDepth > 0, "挂起期间必须持有决策持锁");
            Assert.IsTrue(game.EffectEngine.HasPendingSettlement, "挂起期间必须报告'结算未完成'");

            // 【S07·2026-11-14 用户裁定 C】"不可取消，必须选一张"：有候选的检索窗没有取消出口。
            Assert.IsTrue(req.ForceChoice,
                "★检索窗有候选时必须 `ForceChoice`（卡文没写『可以』⇒ 客户端不得提供取消）");

            Assert.AreEqual(CardZone.Deck, dream.CurrentZone, "挂起期间：检索出的牌还在牌库（未落地）");
            Assert.IsNull(dream.SealedBy, "挂起期间：不得已经封印");
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone,
                "★挂起期间事务卡必须暂缓送墓（仍在堆叠区）——否则后续'选牌/目标'解析会把它自己当候选");

            gw.AnswerAt(0, dream.UID);

            Assert.AreEqual(target.UID, dream.SealedBy?.UID ?? "",
                "回包后：梦境牌封印到本次目标角色（SealedBy ＝ 宿主）");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务卡在整链结束后进墓");
            Assert.AreEqual(SettlementState.Completed, session.State, "链跑完 ⇒ Completed");
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, "回包后必须释放决策持锁");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "收尾后不得再有挂起");
        }

        // ==================== ⑤c0 真实卡：强制检索下"取消回包"仍取一张 ====================

        /// <summary>
        /// 【S07·2026-11-14 用户裁定 C】"不可取消，必须选一张"。
        ///
        /// 玩家侧没有取消出口（`ForceChoice`，上一条用例已断言）；但**异常/旧客户端**仍可能回
        /// `Cancelled=true`。这时不能"什么都不做"（那等于把强制检索变成可选），必须按
        /// `fail-safe` 取第一张合法候选——判据在 `SearchViaGatewayForAsync` 的"回包不是合法候选 ⇒ 取 matches[0]"。
        ///
        /// ★没有这一条，"`ForceChoice=true`"只是把按钮藏起来，服务端行为没被验证。
        /// </summary>
        public void TestXQ044_检索窗取消回包仍按强制检索取一张()
        {
            var game = NewGame();
            var area = Area(game, 0);
            var target = OnField(game, Probe("T_s07_044f_host"), 2, area);
            var dream = game.CardManager.CreateCardInstance(Probe("T_s07_044f_dream", subs: "梦境"), 1);
            game.ZoneManager.MoveToDeckBottom(dream, 1);
            var spell = ToHand(game, Load(XqDir, "XQ044_suifengrumeng"), 1);
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, target.UID), "前置：应能打出");
            ResolveStack(game);
            Assert.AreEqual(1, gw.PendingCount, "前置：检索窗应挂起");

            gw.AnswerAt(0, "");      // 取消（真实玩家点不到；这是异常/旧客户端路径）

            Assert.AreEqual(target.UID, dream.SealedBy?.UID ?? "",
                "★取消回包也必须取一张（强制检索 fail-safe 取第一张匹配），不能变成『什么都没做』");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "事务卡照常收尾进墓");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "不得留下挂起");
        }

        // ==================== ⑤c 真实卡：XQ021 指示物窗（执行包点名） ====================

        /// <summary>
        /// 【S07·执行包点名 XQ021 指示物】两类指示物 ⇒ 选择窗真挂起：
        /// 确认前两类计数**都不动**、会话 `AwaitingInput`、持锁在握；
        /// 回包只选「锁定标志」⇒ 只有它 +1，会话 `Completed`。
        ///
        /// 与 `XQCardBatchMTests.TestXQ021_挂起选择回包后仅所选标志加一` 的分工：
        /// 那条验的是"指示物选择本身"，本条验的是**它在结算会话里的位置**（挂起记账/持锁/收尾）。
        /// </summary>
        [Scenario("SCN-XQ021-A-PENDING-NO-CHANGE")]
        public void TestXQ021_指示物窗挂起时计数不变()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var area = Area(game, 0);
            var target = OnField(game, Probe("T_s07_021_t"), 1, area);
            game.CardManager.AddCounter(target, "时间标志", 1);
            game.CardManager.AddCounter(target, "锁定标志", 1);
            var fodder = OnField(game, Probe("T_s07_021_f"), 1, area);   // 额外费用：牺牲一个角色
            var spell = ToHand(game, Load(XqDir, "XQ021_chenfuyumingyun"), 1);
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);

            Assert.IsTrue(game.PlayerActionService.PlayCard(1, spell.UID, null, target.UID, fodder.UID),
                "前置：XQ021 应能打出（代价＝牺牲一个角色）");
            ResolveStack(game);

            Assert.AreEqual(1, gw.PendingCount, "两类指示物 ⇒ 选择窗必须真的挂起");
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "待回包请求不得为空");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectCounter, req.RequestKind, "等的是'选哪一类指示物'");
            Assert.AreEqual(2, req.OptionLabels.Count, "候选＝目标身上现有的两类指示物");
            // 【S07·2026-11-14 用户裁定 A】"任意一项选择了取消不支付任何代价" —— 前提是指示物窗本身
            // 不可取消（否则会出现"牺牲已付、效果落空"）。`ForceChoice` 就是这条前提的机器判据。
            Assert.IsTrue(req.ForceChoice, "★指示物窗不可取消（玩家无从『取消』，代价才不会白付）");

            var session = game.EffectEngine.CurrentSettlement;
            Assert.IsNotNull(session, "结算中必须有会话");
            Assert.AreEqual(SettlementState.AwaitingInput, session.State, "等回包 ⇒ AwaitingInput");
            Assert.IsTrue(game.TurnManager.DecisionHoldDepth > 0, "挂起期间必须持有决策持锁");

            Assert.AreEqual(1, target.Counters["时间标志"], "确认前：时间标志不得增加");
            Assert.AreEqual(1, target.Counters["锁定标志"], "确认前：锁定标志不得增加");

            gw.AnswerAt(0, "锁定标志");

            Assert.AreEqual(2, target.Counters["锁定标志"], "所选类别 +1");
            Assert.AreEqual(1, target.Counters["时间标志"], "未选类别不得变（否则等于没让玩家选）");
            Assert.AreEqual(SettlementState.Completed, session.State, "链跑完 ⇒ Completed");
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, "回包后必须释放决策持锁");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "收尾后不得再有挂起");
        }

        // ==================== ⑤c2 真实卡：XQ021 的"任一项取消 ⇒ 不支付任何代价" ====================

        /// <summary>资产区里已横置（＝已用于支付费用）的卡数。</summary>
        private static int TappedAssets(GameInitializer game, int pid)
        {
            int n = 0;
            foreach (var c in game.ZoneManager.GetZoneCards(CardZone.AssetZone, pid))
                if (c != null && c.IsTapped) n++;
            return n;
        }

        /// <summary>
        /// 【S07·2026-11-14 用户裁定 A】"两项都选择后再支付，任意一项选择了取消不支付任何代价，取消发动。"
        ///
        /// 现状核对：XQ021 的两项选择是**目标**（打出时锁定）与**额外费用牺牲谁**（打出时选定），
        /// 二者都在 `PlayCard` 的支付之前。故"牺牲对象不合法"⇒ 整次打出不成立，
        /// 必须**一笔费用都不付、一张卡都不动、一个窗都不下发**（入堆叠前就拒绝）。
        ///
        /// ★反面（旧实现的可能形态）：先扣费/先牺牲、再校验目标 —— 那样玩家会"付了代价什么都没发生"。
        /// 这条用例正是把"支付顺序"钉在可观察事实上。
        /// </summary>
        [Scenario("SCN-XQ021-EXTRA-SACRIFICE-FAILED-NO-EFFECT")]
        public void TestXQ021_牺牲对象不合法时整次打出不成立且不支付()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var area = Area(game, 0);
            var target = OnField(game, Probe("T_s07_021x_t"), 1, area);
            game.CardManager.AddCounter(target, "时间标志", 1);
            game.CardManager.AddCounter(target, "锁定标志", 1);
            var enemy = OnField(game, Probe("T_s07_021x_e"), 2, area);   // **对手**角色：不能当本方牺牲
            var spell = ToHand(game, Load(XqDir, "XQ021_chenfuyumingyun"), 1);
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);

            int handBefore = HandCount(game, 1);
            int tappedBefore = TappedAssets(game, 1);

            Assert.IsFalse(
                game.PlayerActionService.PlayCard(1, spell.UID, null, target.UID, enemy.UID),
                "牺牲对象不是我方场上角色 ⇒ 整次打出不成立");

            Assert.AreEqual(handBefore, HandCount(game, 1), "★手牌不变：卡没有被打出");
            Assert.AreEqual(tappedBefore, TappedAssets(game, 1), "★一笔费用都没付（资产未横置）");
            Assert.AreEqual(0, gw.Requests.Count, "★不得下发任何决策窗（入堆叠前就拒绝）");
            Assert.AreEqual(CardZone.AreaZone, enemy.CurrentZone, "★对手角色不得被牺牲");
            Assert.AreEqual(1, target.Counters["时间标志"], "目标身上的指示物不得变（效果未发动）");
            Assert.AreEqual(1, target.Counters["锁定标志"], "同上");
        }

        // ==================== ⑤d 真实卡：JC062 检视后抓牌（`_deferredSorcery` 路径） ====================

        /// <summary>
        /// 【S07·执行包点名 JC062 检视后抓牌】这是**唯一走 `_deferredSorcery` 的形态**：
        /// 事务卡有两条效果，第一条挂起"检视结果确认"，第二条（抓一张）必须排到确认之后。
        ///
        /// 挂起期间必须：会话 `AwaitingInput`、持锁在握、**手牌只减了打出这一张**（尚未抓牌）、
        /// `HasPendingSettlement` 为真（含 `_deferredSorcery`）、事务卡仍在堆叠区。
        /// 确认后：确实抓 1 张、事务卡进墓一次、会话 `Completed`。
        /// </summary>
        public void TestJC062_检视确认前不抓牌且延后结算可续()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });
            var c1 = OnField(game, Probe("T_s07_062_c1"), 2, Area(game, 0));
            c1.SetCovert(true);
            SeedDeck(game, 1, 2);
            var spell = ToHand(game, Load(JcDir, "JC062_diaochadangan"), 1);
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);

            int before = HandCount(game, 1);
            var choices = new List<TargetChoice> { TargetChoice.Card(c1.UID) };
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, null, null, choices),
                "前置：JC062 应能打出");
            ResolveStack(game);

            Assert.AreEqual(1, gw.PendingCount, "检视结果必须真的挂起等确认");
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "待回包请求不得为空");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.InspectCards, req.RequestKind, "等的是'看完了，确认'");
            // 【S07·2026-11-14 用户裁定 B】"效果开始结算后已经不能取消" ⇒ 展示/检视窗没有取消出口。
            Assert.IsTrue(req.ForceChoice, "★展示窗不可取消（客户端不得提供取消；取消回包只是异常兜底）");
            Assert.AreEqual(1, req.OptionUids.Count, "检视的牌必须在同一个窗里列出");
            Assert.AreEqual(c1.UID, req.OptionUids[0], "列出的就是被检视的那个暗藏者");

            var session = game.EffectEngine.CurrentSettlement;
            Assert.IsNotNull(session, "结算中必须有会话");
            Assert.AreEqual(SettlementState.AwaitingInput, session.State, "等确认 ⇒ AwaitingInput");
            Assert.IsTrue(game.TurnManager.DecisionHoldDepth > 0, "挂起期间必须持有决策持锁");
            Assert.IsTrue(game.EffectEngine.HasPendingSettlement,
                "含 `_deferredSorcery` 的挂起也必须报告'未完成'（否则送墓会提前发生）");

            Assert.AreEqual(before - 1, HandCount(game, 1),
                "★确认前：抓一张牌尚未结算（手牌只少了打出的事务卡）");
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone, "挂起期间事务卡必须暂缓送墓");

            gw.AnswerManyAt(0);      // 点唯一的『确认』

            Assert.AreEqual(before, HandCount(game, 1), "★确认后：确实抓了 1 张");
            Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "整链结束后事务卡进墓");
            Assert.AreEqual(SettlementState.Completed, session.State, "链跑完 ⇒ Completed");
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, "续算完成后必须释放决策持锁");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "收尾后不得再有挂起");
        }

        // ==================== ⑤e 真实卡：JC114 三段挂起（执行包点名"多次挂起"） ====================

        /// <summary>
        /// 【S07·执行包点名 JC114 检视／牺牲多次挂起】一次发动里连开**三个**窗：
        /// ① 检视结果确认（`InspectCards`）→ ② 是否牺牲（`NumberInput`）→ ③ 由施术者指定弃哪张（`SelectHandCard`）。
        ///
        /// 每一段都断言三件事：**后一段尚未发生**、**持锁仍在**、**本段回包后进入下一段**。
        /// 只有"三段全绿"才说明挂起-续算链没有在中途丢锁或提前执行后续动作。
        /// </summary>
        public void TestJC114_三段挂起逐段保持持锁且后段未执行()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game,
                new PendingGateway { SuspendInspect = true, SuspendNumberInput = true });
            var card = OnField(game, Load(JcDir, "JC114_haoqideheike"), 1, Area(game, 0));
            card.SetTapped(false);
            var effect = Effect(card.PlayerTemplate as PlayerCardData, "JC114_1_RevealHandOptionalSacrificeDiscard");
            Assert.IsNotNull(effect, "JC114 应有'展示→可选牺牲→弃牌'的能力");
            ToHand(game, Probe("T_s07_114_v1"), 2);
            ToHand(game, Probe("T_s07_114_v2"), 2);
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);
            int before = HandCount(game, 2);

            Assert.IsTrue(game.EffectEngine.ActivateAbility(card, effect, null, 2), "前置：JC114 应能发动");
            ResolveStack(game);

            var session = game.EffectEngine.CurrentSettlement;
            Assert.IsNotNull(session, "结算中必须有会话");

            // ---- ① 检视结果确认 ----
            Assert.AreEqual(1, gw.PendingCount, "第一段：检视结果窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.InspectCards, gw.PendingRequestAt(0).RequestKind);
            Assert.IsTrue(gw.PendingRequestAt(0).ForceChoice, "★第一段展示窗不可取消（用户裁定 B）");
            Assert.AreEqual(SettlementState.AwaitingInput, session.State, "第一段：AwaitingInput");
            Assert.IsTrue(game.TurnManager.DecisionHoldDepth > 0, "第一段：持锁在握");
            Assert.AreEqual(before, HandCount(game, 2), "第一段：还没牺牲、还没弃牌");
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "第一段：本卡仍在场上");

            // ---- ② 是否牺牲 ----
            gw.AnswerManyAt(0);
            Assert.AreEqual(1, gw.PendingCount, "第二段：'是否牺牲'窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.NumberInput, gw.PendingRequestAt(0).RequestKind,
                "可选牺牲问的是 0/1");
            Assert.AreEqual(SettlementState.AwaitingInput, session.State, "第二段：AwaitingInput");
            Assert.IsTrue(game.TurnManager.DecisionHoldDepth > 0, "第二段：持锁仍在");
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "第二段：还没答'是' ⇒ 未牺牲");
            Assert.AreEqual(before, HandCount(game, 2), "第二段：尚未弃牌");

            // ---- ③ 由施术者指定弃哪张 ----
            gw.AnswerAmountAt(0, 1);      // 是，牺牲
            Assert.AreEqual(1, gw.PendingCount, "第三段：'指定弃哪张'窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0).RequestKind);
            Assert.AreEqual(CardZone.Graveyard, card.CurrentZone, "第三段：牺牲已发生");
            Assert.AreEqual(before, HandCount(game, 2), "第三段：弃牌尚未发生");
            Assert.IsTrue(game.TurnManager.DecisionHoldDepth > 0, "第三段：持锁仍在");

            gw.AnswerAt(0, gw.PendingRequestAt(0).OptionUids[0]);

            Assert.AreEqual(before - 1, HandCount(game, 2), "最后：确实弃掉 1 张");
            Assert.AreEqual(0, gw.PendingCount, "不得残留挂起窗口");
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, "三段走完必须彻底释放持锁");
            Assert.AreEqual(SettlementState.Completed, session.State, "链跑完 ⇒ Completed");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "收尾后不得再有挂起");
        }

        // ==================== ⑤f 延后结算跨换局（`_deferredSorcery` 清理） ====================

        /// <summary>
        /// 【S07】`_deferredSorcery`（检视确认后待续的事务卡）在换局时必须一并丢弃。
        ///
        /// 这是 S07 查出的**真缺陷**的专门用例：`ResetAll` 原先只清 `_pendingChain` / `_pendingResolve`，
        /// 于是上一局"等检视确认"的事务卡活过换局，旧回包一到就把**上一局的卡**续进新局（抓牌落到新局手牌）。
        /// 判据：换局后 `HasPendingSettlement` 必须为假；旧回包到达后新局双方手牌**一张不动**。
        /// </summary>
        public void TestJC062_延后结算跨换局不把旧卡续进新局()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });
            var c1 = OnField(game, Probe("T_s07_062x_c1"), 2, Area(game, 0));
            c1.SetCovert(true);
            SeedDeck(game, 1, 2);
            var spell = ToHand(game, Load(JcDir, "JC062_diaochadangan"), 1);
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);

            var choices = new List<TargetChoice> { TargetChoice.Card(c1.UID) };
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, null, null, choices), "前置：JC062 应能打出");
            ResolveStack(game);

            var oldSession = game.EffectEngine.CurrentSettlement;
            Assert.IsNotNull(oldSession, "结算中必须有会话");
            Assert.IsTrue(game.EffectEngine.HasPendingSettlement,
                "前置：此刻同时挂着检视确认与延后结算（`_deferredSorcery`）");

            game.ResetMatch();

            Assert.AreEqual(SettlementState.Aborted, oldSession.State, "换局必须把上一局的会话置为 Aborted");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement,
                "★换局必须清掉延后结算（含 `_deferredSorcery`）——否则旧回包会把旧卡续进新局");
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, "换局后决策持锁必须归零");

            int p1 = HandCount(game, 1), p2 = HandCount(game, 2);
            gw.AnswerManyAt(0);           // 上一局的"确认"在新局之后才到

            Assert.AreEqual(p1, HandCount(game, 1), "★旧回包不得让新局抓牌");
            Assert.AreEqual(p2, HandCount(game, 2), "旧回包不得影响对手手牌");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "旧回包处理后仍不得留下挂起");
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, "旧回包不得重新持锁");
        }

        // ==================== ⑤f′ 延后结算的**独立**判据（2026-11-16 第三轮 §四.3） ====================

        /// <summary>读 `EffectEngine` 的私有结算字段（判"独立来源"必须看单个字段；公开面只有三者的并集）。</summary>
        private static object SettlementField(GameInitializer game, string name)
            => typeof(EffectEngine)
                .GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.GetValue(game.EffectEngine);

        /// <summary>
        /// 【独立判据①·行为】检视确认窗挂起的那一刻，`_deferredSorcery` 必须真的被写入，
        /// 且事务卡**不得**被提前送墓（送墓提前会让 `TargetKind.Graveyard` 把卡自己当候选）。
        ///
        /// ⚠ 实测口径修正（2026-11-16 第二回）：原稿在这里断言"另外两个字段都为空、只有它非空"，
        /// 跑出来是**红的**——`EffectEngine.cs:16316` 的写入点本身就受 `if (_pendingChain != null)` 守卫，
        /// 即真实路径里 `_deferredSorcery != null ⇒ _pendingChain != null` **恒成立**；
        /// 顺着 `ContinuePendingChain`（先清 `_pendingChain` 再走 `OnEngineChainSettled`）核过一遍，
        /// 也不存在"`_pendingChain` 已清、它还在"的窗口。所以"只有它非空"是**不可达状态**，
        /// 拿它当前置就是在测一个不存在的世界。这里只留可达的行为断言；
        /// "该析取项不许被删"改由下面的源码契约判据守（那条才真能因删项变红）。
        /// </summary>
        public void Test延后结算_挂起时事务卡不提前送墓()
        {
            var game = NewGame();
            TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });
            var c1 = OnField(game, Probe("T_s07_def_c1"), 2, Area(game, 0));
            c1.SetCovert(true);
            SeedDeck(game, 1, 2);
            var spell = ToHand(game, Load(JcDir, "JC062_diaochadangan"), 1);
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);

            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, null, null,
                new List<TargetChoice> { TargetChoice.Card(c1.UID) }), "前置：JC062 应能打出");
            ResolveStack(game);

            Assert.IsNotNull(SettlementField(game, "_deferredSorcery"),
                "★检视挂起时必须有**延后结算**待续（事务卡剩余动作还没跑）");
            Assert.IsTrue(game.EffectEngine.HasPendingSettlement,
                "挂起期间必须报告「未完成」——否则收尾会提前送墓、抓牌整段丢失");
            Assert.AreEqual(CardZone.Stack, spell.CurrentZone, "★事务卡不得提前送墓");
        }

        /// <summary>
        /// 【独立判据①·契约】`HasPendingSettlement` 的三个析取项一个都不许被删。
        ///
        /// 为什么只能判源码：上一条已证明 `_deferredSorcery` 恒与 `_pendingChain` 同时非空，
        /// 因此**删掉该析取项后行为完全不变**、任何行为断言都看不出差别（这是本项最容易假绿的地方）。
        /// 唯一能变红的写法是锁住表达式本身：谁把它当成"冗余项"清理掉，这里立刻报红。
        /// </summary>
        public void Test未完成判定必须同时含三个来源()
        {
            string path = ProjectSettings.GlobalizePath("res://Script/Manager/EffectEngine.cs");
            string src = System.IO.File.ReadAllText(path);
            int fn = src.IndexOf("public bool HasPendingSettlement", System.StringComparison.Ordinal);
            Assert.IsTrue(fn > 0, "找不到 HasPendingSettlement（扫描目标变了就要更新本用例）");
            int end = src.IndexOf(";", fn, System.StringComparison.Ordinal);
            Assert.IsTrue(end > fn, "HasPendingSettlement 表达式没有以分号结束，源码结构变了");
            string expr = src.Substring(fn, end - fn + 1);

            Assert.IsTrue(expr.Contains("_pendingChain"), $"『链式续算』来源被删了：{expr}");
            Assert.IsTrue(expr.Contains("_pendingResolve"), $"『动作级续算』来源被删了：{expr}");
            Assert.IsTrue(expr.Contains("_deferredSorcery"),
                $"★『延后结算』来源被删了（删了行为也不变，只能在这里变红）：{expr}");
        }

        /// <summary>
        /// 【独立判据②】延后结算**只续算一次**：链收尾后再次调用 `ContinueDeferredSettlement()` 不得再抓牌。
        ///
        /// 真实风险：`OnEngineChainSettled` 与 `ResolveStackTop` 末尾**都会**调用结算收尾，
        /// 若续算入口不清空字段（或清空晚于重算），同一次确认会把"抓一张"执行两遍。
        /// </summary>
        public void Test延后结算_续算只发生一次()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });
            var c1 = OnField(game, Probe("T_s07_def2_c1"), 2, Area(game, 0));
            c1.SetCovert(true);
            SeedDeck(game, 1, 2);
            var spell = ToHand(game, Load(JcDir, "JC062_diaochadangan"), 1);
            GiveMana(game, 1, 4);
            AdvanceToAction(game, 1);

            int before = HandCount(game, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, null, null,
                new List<TargetChoice> { TargetChoice.Card(c1.UID) }), "前置：JC062 应能打出");
            ResolveStack(game);
            gw.AnswerManyAt(0);                      // 确认检视

            Assert.AreEqual(before, HandCount(game, 1), "前置：确认后确实抓了 1 张");
            Assert.IsNull(SettlementField(game, "_deferredSorcery"), "续算必须已消费延后结算");

            game.EffectEngine.ContinueDeferredSettlement();   // 重复调用（真实收尾会走到两次）
            game.EffectEngine.ContinueDeferredSettlement();
            Assert.AreEqual(before, HandCount(game, 1), "★再次续算不得重复抓牌（延后结算已被消费）");
        }

        // ==================== ⑤g 真实卡：XQ002 自行洗回牌库不被收尾清理拉回 ====================

        /// <summary>
        /// 【S07·执行包点名 XQ002】效果把**本卡自己**洗回牌库后，整链收尾的事务清理
        /// 必须尊重这个去向（"不在墓地就收进墓地"的旧写法会把它拽回墓地 ⇒ 洗完等于没洗）。
        ///
        /// 与 `XQCardBatchFTests` 那条的分工：那条验效果本身，本条验**在结算会话收尾语境下**的清理判据
        /// （`HasPendingSettlement` 为假之后才清理、且只清理一次）。
        /// </summary>
        [Scenario("SCN-XQ002-1-SELF-SHUFFLED-NOT-PULLED-BACK")]
        public void TestXQ002_自行洗回牌库不被收尾清理拉回()
        {
            var game = NewGame();
            Area(game, 0);
            var card = ToHand(game, Load(XqDir, "XQ002_lunhuimiyi"), 1);
            GiveMana(game, 1, 6);
            AdvanceToAction(game, 1);

            Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, null, null, null, -1, null, null,
                false, false, false, 2), "前置：XQ002 应能打出（目标玩家＝2）");
            ResolveStack(game);

            var session = game.EffectEngine.CurrentSettlement;
            Assert.IsNotNull(session, "结算应留下会话");
            Assert.AreEqual(SettlementState.Completed, session.State, "链跑完 ⇒ Completed");
            Assert.IsFalse(game.EffectEngine.HasPendingSettlement, "收尾后不得再有挂起");

            Assert.AreEqual(CardZone.Deck, card.CurrentZone,
                "★本卡被 `ShuffleIntoDeck{\"自身\"}` 洗回牌库 ⇒ 收尾清理不得把它拽回墓地");
            foreach (var g in game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1))
                Assert.IsFalse(ReferenceEquals(g, card), "★墓地里绝不能出现它");
        }

        // ==================== ⑥ 收尾闸门：无会话时不得误拦 ====================

        /// <summary>
        /// 没有任何结算（无会话）时收尾必须照常执行——闸门只能拦"已终止/重复"，不能拦正常调用。
        /// 这条防的是"加了闸门反而把地区赢取/解原子锁整段跳过"。
        /// </summary>
        public void Test无会话时收尾照常执行()
        {
            var game = NewGame();
            Assert.IsTrue(game.EffectEngine.TryBeginSettlementTail(),
                "无会话（纯逻辑/旧路径）必须放行，不能因为'没有会话'就把收尾拦掉");
        }
    }
}
