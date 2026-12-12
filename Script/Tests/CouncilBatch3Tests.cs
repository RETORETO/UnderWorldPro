using System.Collections.Generic;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Cards.Script.CouncilCards.JC;

namespace Script.Tests
{
    /// <summary>
    /// 【秘社批次三】2026-11-01 用户第四轮报障的回归锚点（三条根因，全在"链路缺口"而非卡数据）：
    ///
    ///  ① **MSJC015 隐士"开局【隐秘】标志看不见"**
    ///     根因：开局效果只挂在**单机** `GameInitializer.StartMatch()` 上；联机路径
    ///     `ServerMatchFactory.Create()` 只 `DealOpeningHands()`，第一回合要等调度结算后
    ///     才 `StartGame()` ⇒ **整条联机链路从未执行过开局效果**。
    ///     修法：`ApplyCouncilOpeningEffectsOnce()` 幂等入口，同时挂在 `StartMatch` 与
    ///     `TurnManager.OnTurnStarted(1)`（＝用户要的"调度之后"），并在执行后显式下发快照。
    ///
    ///  ② **MSJC010 貘组②"UI 上出现了两个"**
    ///     根因：卡文"获得**或**失去"被拆成两个 `CouncilActivationOption` ⇒ 选项窗两个近同名条目。
    ///     修法：合并成**一个选项 + 两条 EffectData**（`ChildLabels` 给二级窗文案），
    ///     视图按"一选项一按钮、点开再二选一"渲染（`ArenaOl.OnCouncilDoubleClicked`）。
    ///
    ///  ③ **"可以点击但效果无反馈"（颂亡者①）**
    ///     根因：`EffectEngine.ActivateAbility` 返回 void，30 余处门禁失败只打服务端日志
    ///     ⇒ 客户端上行后拿不到任何错误。修法：改为返回 bool，路由层 false 即抛异常
    ///     → `IntentResult.Error` → 客户端提示窗。
    /// </summary>
    public class CouncilBatch3Tests : TestRunner
    {
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        private static CouncilCardData Load(string file)
            => ResourceLoader.Load<CouncilCardData>(CouncilDir + file + ".tres");

        /// <summary>起一局**已发牌、未开第一回合**的对局（模拟联机 `ServerMatchFactory.Create` 的状态）。</summary>
        private static GameInitializer NewLobbyGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261101 };
            game.InitializeAll();
            game.DealOpeningHands();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261101 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static EffectData Opt(CouncilCardData c, int optIndex, int effectIndex = 0)
            => c.ActivationOptions[optIndex].EffectDataList[effectIndex];

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character, int cost = 0)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = cat,
                Defense = cat == CardCategory.Character ? 2 : -1,
            };
            t._effectsInjected = true;
            return t;
        }

        /// <summary>给某玩家若干资产（可用费用＝资产区未横置卡数）。</summary>
        private static void GiveAssets(GameInitializer game, int playerId, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var asset = game.CardManager.CreateCardInstance(
                    Probe($"TS_cb3_asset_{playerId}_{i}", CardCategory.Attachment), playerId);
                game.ZoneManager.MoveToAsset(asset, playerId);
            }
        }

        /// <summary>把玩家 1 摆到"自己的行动步骤 + 持有优先权 + 堆叠为空"（基础行动/行动窗口的前置）。</summary>
        private static void EnterActionStep(GameInitializer game, int playerId = 1)
        {
            game.TurnManager.FirstPlayerId = playerId;
            game.TurnManager.PriorityPlayerId = playerId;
            game.TurnManager.EnterPhase(playerId == 1 ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
        }

        /// <summary>连续让过直到堆叠清空（正常对局由双方"让过"推进，单测里手动推）。</summary>
        private static void ResolveAll(GameInitializer game)
        {
            for (int i = 0; i < 60 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        // ==================== ① 隐士：开局【隐秘】标志（联机路径 + 幂等） ====================

        /// <summary>
        /// 【B-MSJC015-1】用户实测："隐士的触发效果没有生效（请在调度后弹出触发窗口）"——
        /// 即"每局游戏开始时在本方秘社上放置一个【隐秘】标志"在联机对局里从未发生。
        /// 本用例锁两件事：① `ApplyCouncilOpeningEffectsOnce` 真的会放；② 同一局重复调用**不叠加**。
        /// </summary>
        public void TestOpening_联机路径也要放隐秘标志且幂等()
        {
            var game = NewLobbyGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC015_yinshi"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);

            game.ApplyCouncilOpeningEffectsOnce();   // 第一回合开始（联机）触发
            // 【2026-11-01 用户口径·隐士】开局效果入堆叠 ⇒ 调用返回时标志还没落地，解栈后才断言。
            game.TurnManager.StartGame();
            EnterActionStep(game);
            ResolveAll(game);

            Assert.IsTrue(council.Counters.TryGetValue("隐秘", out int n1), "秘社上应有【隐秘】标志");
            Assert.AreEqual(1, n1, "恰好 1 个");

            // 单机 `StartMatch` 与联机 `OnTurnStarted(1)` 是同一条链的两端，重开/重入时必须幂等；
            // 旧实现没有任何闸门 ⇒ 只要两条路径都走到就会放 2 个（而联机路径是 0 个）。
            game.ApplyCouncilOpeningEffectsOnce();
            council.Counters.TryGetValue("隐秘", out int n2);
            Assert.AreEqual(1, n2, "同一局重复触发开局效果不得叠加【隐秘】标志");
        }

        /// <summary>
        /// 【B-MSJC015-1】开局效果是**服务端**结算的，客户端只能靠快照看见 ⇒ 执行后必须显式通知下发。
        /// 断言：执行期间 `OnAsyncSettlementCompleted` 至少触发一次。
        /// </summary>
        public void TestOpening_执行后要下发快照()
        {
            var game = NewLobbyGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC015_yinshi"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);

            int notified = 0;
            game.TurnManager.OnAsyncSettlementCompleted += () => notified++;

            game.ApplyCouncilOpeningEffectsOnce();
            Assert.IsTrue(notified >= 1,
                "开局放了【隐秘】标志就必须下发快照（否则客户端看不到标志，用户实测即「没有生效」）");
        }

        /// <summary>
        /// 【B-MSJC015-1】用户口径："展示给对手暗藏的牌，**需要给对手弹出确认框**，对手确认后再继续后续步骤"。
        ///
        /// 旧实现选完牌直接落地 ⇒ 对手永远看不到"被展示了什么"，"展示"在联机端等于没发生。
        /// 本用例断言四件事：① 选牌窗发给**发动者**；② 紧接着一个 `InspectCards` 发给**对手**；
        /// ③ 对手没确认前牌**不落地**；④ 确认后才以暗藏者状态进场到所选地区。
        /// </summary>
        public void TestYinshi_展示牌必须等对手确认后才落地()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC015_yinshi"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            string area = game.AreaManager.GetOrderedAreaUids()[0];

            // 手牌补足 4 张角色（卡文"手牌 ≥4"；本用例直接结算②，门禁由激活链负责，这里只保证夹具不失真）
            for (int i = 0; i < 4; i++)
            {
                var h = game.CardManager.CreateCardInstance(Probe($"TS_cb3_hand_{i}"), 1);
                game.ZoneManager.MoveToHand(h, 1);
            }

            var gw = TestGateway.InstallAny(game, new PendingGateway { SuspendInspect = true });
            _ = game.EffectEngine.ResolveEffectAsync(Opt(Load("MSJC015_yinshi"), 0), council, null, area);

            var pick = gw.PendingRequestAt(0);
            Assert.IsNotNull(pick, "先挂起「从手中选一张角色牌」");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, pick.RequestKind,
                "候选在手牌 ⇒ 走选牌窗");
            Assert.AreEqual(1, pick.PlayerId, "选牌者是发动者本人");

            string chosen = pick.OptionUids[0];
            gw.AnswerAt(0, chosen);

            var confirm = gw.PendingRequestAt(0);
            Assert.IsNotNull(confirm,
                "选完牌必须挂起**对手确认**——旧实现直接落地，对手看不到展示了什么（＝「展示」形同虚设）");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.InspectCards, confirm.RequestKind,
                "复用检视窗语义（对手看一眼并确认）");
            Assert.AreEqual(2, confirm.PlayerId, "确认框必须发给**对手**（发给自己＝自问自答）");
            Assert.AreEqual(1, confirm.OptionUids.Count, "对手要看的就是被展示的那一张");
            Assert.AreEqual(chosen, confirm.OptionUids[0], "呈示内容必须与发动者选中的是同一张");

            var card = game.CardManager.GetInstance(chosen);
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "对手未确认前不得落地");

            gw.AnswerAt(0, chosen);   // 对手点确认
            Assert.AreEqual(0, gw.PendingCount, "确认后链条应继续走完，不再挂起");
            Assert.AreEqual(CardZone.AreaZone, card.CurrentZone, "确认后才以暗藏者状态进场");
            Assert.AreEqual(area, card.ZoneDetailId, "落点＝所选地区");
            Assert.IsTrue(card.IsCovert, "「以暗藏者状态置于该地区」⇒ 暗藏");
        }

        // ==================== ② 貘组②：一个按钮 + 二级二选一 ====================

        /// <summary>
        /// 【B-MSJC010-1】用户实测："模组第二条效果在 UI 上出现了两个"。
        /// 结构口径：②的"获得/失去灵体"合并在**同一个** `CouncilActivationOption` 里，
        /// 由 `ChildLabels` 提供二级窗文案；选项总数从 4 降到 3。
        /// </summary>
        public void TestMozu_第二条合并成一个选项两条效果()
        {
            var c = Load("MSJC010_mozu");
            Assert.AreEqual(3, c.ActivationOptions.Count,
                "貘组应为 3 个激活选项（①封印星域手牌 / ②获得或失去灵体 / ③置2张封印牌入牌库底后角色牌进场）");

            var opt2 = c.ActivationOptions[1];
            Assert.AreEqual(2, opt2.EffectDataList.Count, "②内部是两条效果（获得 / 失去）");
            Assert.AreEqual("MSJC010_2a_GrantSpirit", opt2.EffectDataList[0].EffectId, "第 1 条＝获得灵体");
            Assert.AreEqual("MSJC010_2b_RemoveSpirit", opt2.EffectDataList[1].EffectId, "第 2 条＝失去灵体");
            Assert.AreEqual(2, opt2.ChildLabels.Count, "二级窗文案必须与效果同序同数（否则按钮文字错位）");
            Assert.IsTrue(opt2.ChildLabels[0].Contains("获得"), "第 1 条文案应说明「获得」");
            Assert.IsTrue(opt2.ChildLabels[1].Contains("失去"), "第 2 条文案应说明「失去」");
        }

        /// <summary>
        /// 【B-MSJC010-1】合并后**服务端门禁不能漏判**：`CanActivateCouncil` 会遍历选项内**全部**效果，
        /// 两条效果共用同一份代价（封印区 1 张）；封印区为空时两条都必须不可发动。
        /// </summary>
        public void TestMozu_合并后两条效果共用同一份代价门禁()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC010_mozu"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);

            var tmpl = Load("MSJC010_mozu");
            Assert.AreEqual(0, game.EffectEngine.GetCardCostCandidates(council, Opt(tmpl, 1, 0).CardCost).Count,
                "封印区为空 ⇒ ②-a 无代价候选");
            Assert.AreEqual(0, game.EffectEngine.GetCardCostCandidates(council, Opt(tmpl, 1, 1).CardCost).Count,
                "封印区为空 ⇒ ②-b 同样无代价候选（两条共用一份 `CardCostSpec`）");
        }

        // ==================== ③ 貘组③：三窗链（地区 → 2 张代价 → 进场牌） ====================

        /// <summary>
        /// 【B-MSJC010-2】用户口径："进堆叠的弹出窗口时候选择目标地区，弹出窗口选择回牌库底的牌，
        /// 弹出窗口选择置入地区的牌"——三窗，第三窗选的是**置入地区的那张牌**。
        ///
        /// 本用例只锁第三窗（`UnsealToArea`）的网关路径：旧实现的注释直说"无网关：确定性兜底取第一个候选"，
        /// 而联机分支虽然存在，候选/落地必须与权威一致（封印区 → 秘社自身宿主 → 筛选【角色】）。
        /// </summary>
        [Scenario("SCN-MSJC010-DEPLOY")]
        public void TestMozu_第三条第三窗让玩家选进场牌()
        {
            var game = NewGame();
            var tmpl = Load("MSJC010_mozu");
            var council = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            string area = game.AreaManager.GetOrderedAreaUids()[0];

            // 两张"封印在貘组上"的角色牌（第三窗的候选）
            var sealedA = game.CardManager.CreateCardInstance(Probe("TS_cb3_seal_a"), 1);
            var sealedB = game.CardManager.CreateCardInstance(Probe("TS_cb3_seal_b"), 1);
            Assert.IsTrue(game.TurnManager.SealCard(sealedA, council), "封印 A 到貘组");
            Assert.IsTrue(game.TurnManager.SealCard(sealedB, council), "封印 B 到貘组");

            var gw = TestGateway.InstallAny(game, new PendingGateway());

            // 直接结算 ③ 的动作序列（代价已由激活链支付；本用例只验"选进场牌"那一窗）
            var e3 = Opt(tmpl, 2);
            var task = game.EffectEngine.ResolveEffectAsync(e3, council, null, area);

            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "第三窗必须真的挂起等玩家选（旧实现直接兜底第一张 ⇒ 玩家没机会选）");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectZoneCard, req.RequestKind,
                "候选在封印区、没有场上节点 ⇒ 走 SelectZoneCard 卡面窗");
            Assert.AreEqual(2, req.OptionUids.Count, "两张封印角色牌都应出现在候选里");

            // 选**第二张**（不用 AnswerOldest：首/末错位类 bug 只有这样才看得见）
            gw.AnswerAt(0, sealedB.UID);
            Assert.AreEqual(0, gw.PendingCount, "只有这一窗，答完就应继续结算");

            Assert.AreEqual(CardZone.AreaZone, sealedB.CurrentZone, "被选中的那张应正面进场到目标地区");
            Assert.AreEqual(area, sealedB.ZoneDetailId, "进场落点＝所选地区");
            Assert.AreEqual(1, sealedB.ControllerId, "卡文「由你操控」⇒ 控制者仍是发动者");
            Assert.AreEqual(CardZone.SealedZone, sealedA.CurrentZone, "没被选中的那张留在封印区");
            Assert.IsNull(sealedB.SealedBy, "进场前必须解除封印关系（否则会「既在封印区又在争夺区」）");

            if (!task.IsCompleted) { /* 防火墙：本链应已同步完成，未完成说明仍有悬挂等待 */ }
        }

        // ==================== ④ 颂亡者①：激活成功返回 true / 门禁失败返回 false ====================

        /// <summary>
        /// 【B-MSJC016-1】用户实测："颂亡者第一个行动效果可以点击但效果无反馈"。
        /// 断言引擎层**确实**磨了 1 张，并**返回 true**（路由层据此不再抛"发动失败"）。
        /// </summary>
        [Scenario("SCN-MSJC016-MILL")]
        public void TestSongwang_磨一张成功且返回true()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC016_songwangzhe"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            GiveAssets(game, 1, 4);   // 3 费够
            EnterActionStep(game);    // ①声明了 `ActivateWindow="行动"` ⇒ 必须真的在自己的行动步骤里

            int deckBefore = game.TurnManager.GetDeckOf(1)?.Count ?? 0;
            int graveBefore = game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1)?.Count ?? 0;

            var e1 = Opt(Load("MSJC016_songwangzhe"), 0);
            bool ok = game.EffectEngine.ActivateAbility(council, e1, null);

            Assert.IsTrue(ok, "费用/时机都满足时 `ActivateAbility` 必须返回 true");
            Assert.IsTrue(game.StackManager.Entries.Count >= 1, "发动成功 ⇒ 入堆叠");

            ResolveAll(game);   // 激活只是"入堆叠"，真正磨牌发生在结算
            Assert.AreEqual(deckBefore - 1, game.TurnManager.GetDeckOf(1)?.Count ?? 0, "结算后牌库 −1");
            Assert.AreEqual(graveBefore + 1, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 1)?.Count ?? 0,
                "结算后墓地 +1（磨牌不是「消灭」，但确实进墓地）");
        }

        /// <summary>
        /// 【B-MSJC016-1】门禁失败**必须回报**：费用不足时返回 false（旧实现返回 void，
        /// 客户端拿不到任何结果 ⇒ 就是"点了没反馈"）。
        /// </summary>
        [Scenario("SCN-MSJC016-MILL")]
        public void TestSongwang_费用不足返回false()
        {
            var game = NewGame();
            var council = game.CardManager.CreateCardInstance(Load("MSJC016_songwangzhe"), 1);
            game.ZoneManager.MoveToCouncil(council, 1);
            EnterActionStep(game);    // 时机满足，唯一不满足的是**费用**
            // 不给资产 ⇒ 0 费，而①要 3 费

            var e1 = Opt(Load("MSJC016_songwangzhe"), 0);
            bool ok = game.EffectEngine.ActivateAbility(council, e1, null);

            Assert.IsFalse(ok, "费用不足必须返回 false，由路由层回填 `IntentResult.Error` 让客户端提示");
            Assert.AreEqual(0, game.StackManager.Entries.Count, "失败不得入堆叠");
        }
    }
}
