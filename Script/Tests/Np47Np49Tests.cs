using System.Collections.Generic;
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
    /// 【NP47 ＋ NP49·2026-11-17】两条原语，各配一张卡：
    ///
    ///  · **NP47**「本回合中，若你**曾**赢得隐秘对抗」（CQ009② 结束步骤触发）
    ///    —— 要的是**回合内历史事实**，而既有谓词 `WinnerIsSelf` 只判"**本次**对抗事件的胜者"。
    ///    记账＝`TimedMod{Kind=SecretDuelWonThisTurn}`，写入点唯一（`SecretDuelApplyRewardAndFinish`），
    ///    回合结束自动出栈；谓词＝`WonSecretDuelThisTurn`。
    ///  · **NP49**「将一张你**墓地**中的牌封印在目标敌方角色上；若封印的是**梦魇**牌，你获得该角色的操控权」
    ///    （CQ032③）—— 两件事：`Seal` 取墓地要能选、`Seal` 要登记"封印的是哪张牌"，
    ///    让"若封印的是梦魇牌"这条**跨对象**从属条件可读（宿主角色 ≠ 被判定的牌）。
    ///
    /// 反向验证（均在工单回执里逐条记录、实测转红后恢复）：
    ///  ① 删掉记账写入点 ⇒ 本套正例全红；
    ///  ② 谓词改成 `WinnerIsSelf` ⇒ 结束步骤正例红；
    ///  ③ `Seal` 不登记动作结果 ⇒ CQ032 正例红（永远不夺控）；
    ///  ④ 判据换成"宿主角色"而不是"被封印的牌" ⇒ 正例红、非梦魇反例红；
    ///  ⑤ `UnsealToArea` 的目的地改回"只认 targetAreaId" ⇒ 本地区用例红。
    /// 注：`ExpireTurnEndEffects` 的 kind 白名单**不是**必要条件（循环末尾无条件 `RemoveAt`，
    /// 白名单只是省掉"拿空 TargetUid 去查卡"的无用功），故不列入负例。
    /// </summary>
    public class Np47Np49Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        // ==================== 装配 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261119 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static List<string> Areas(GameInitializer game) => game.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData LoadCq(string name)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + name + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        /// <summary>探针模板（不挂效果）：子类别、费用、类别都可指定。</summary>
        private static PlayerCardData Probe(string uid, int cost = 2, int defense = 5,
            string[] subs = null, CardCategory cat = CardCategory.Character)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = cat,
                Strength = 0, Defense = defense,
                Colors = new Array<CardColor> { CardColor.Brown },
                SubCategories = new Array<string>(),
            };
            if (subs != null) foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance InGrave(GameInitializer game, PlayerCardData tmpl, int playerId)
        {
            var c = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToGraveyard(c, playerId);
            return c;
        }

        /// <summary>把该玩家墓地的牌全部挪回牌库顶，让"墓地候选"完全可控。</summary>
        private static void ClearGrave(GameInitializer game, int playerId)
        {
            foreach (var c in new List<CardInstance>(game.ZoneManager.GetZoneCards(CardZone.Graveyard, playerId)))
                game.ZoneManager.MoveToDeckTop(c, playerId, toTop: true);
        }

        /// <summary>双方各放一张秘社（隐秘/暴露只存在于秘社卡上；`StartMatch` 自带的那张要先清掉）。</summary>
        private static void PutCouncils(GameInitializer game)
        {
            var data = Godot.ResourceLoader.Load<CouncilCardData>(CouncilDir + "MSJC015_yinshi.tres");
            for (int pid = 1; pid <= 2; pid++)
            {
                game.ZoneManager.ClearCouncilZone(pid);
                game.ZoneManager.MoveToCouncil(game.CardManager.CreateCardInstance(data, pid), pid);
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

        private static CardInstance PutOnDeckTop(GameInitializer game, string uid, int pid, int cost)
        {
            var c = game.CardManager.CreateCardInstance(Probe(uid, cost), pid);
            game.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static EffectData DuelEffect()
            => new EffectData
            {
                EffectId = "T_SecretDuel_Np47",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.SecretDuel } },
                Duration = "瞬时",
            };

        /// <summary>跑一场 P1 必胜（6 费 vs 1 费）的隐秘对抗，返回后 P1 的"本回合赢过"应已记账。</summary>
        private static void WinDuelForP1(GameInitializer game)
        {
            PutCouncils(game);
            ClearHandsAndDecks(game);
            var src = PutOnDeckTop(game, "T_np47_win", 1, cost: 6);
            PutOnDeckTop(game, "T_np47_lose", 2, cost: 1);
            game.EffectEngine.ResolveEffect(DuelEffect(), src, null);
        }

        // ==================== NP47：回合内记账 ====================

        /// <summary>
        /// 赢一场 ⇒ 记到胜者头上（且**只**记给胜者）；回合结束清掉（"上一回合的胜利不算"）。
        /// 反向验证：删掉 `SecretDuelApplyRewardAndFinish` 里的登记 ⇒ 第一条断言红。
        /// </summary>
        public void TestNp47_赢家记账且回合结束清空()
        {
            var game = NewGame();
            Assert.IsFalse(game.EffectEngine.HasWonSecretDuelThisTurn(1), "前置：开局没赢过");

            WinDuelForP1(game);

            Assert.IsTrue(game.EffectEngine.HasWonSecretDuelThisTurn(1), "★P1 赢了这场 ⇒ 本回合记一笔");
            Assert.IsFalse(game.EffectEngine.HasWonSecretDuelThisTurn(2), "输家不记（不是「有人赢过」就算）");

            game.EffectEngine.ExpireTurnEndEffects(game.EffectEngine.CurrentTurn);
            Assert.IsFalse(game.EffectEngine.HasWonSecretDuelThisTurn(1),
                "★回合结束必须清掉：卡文是「**本回合中**」，上一回合的胜利不算");
        }

        /// <summary>平手不是"赢"⇒ 双方都不记。反向验证：把登记挪到 `if (st.Winner > 0)` 之外 ⇒ 红。</summary>
        public void TestNp47_平手不记账()
        {
            var game = NewGame();
            PutCouncils(game);
            ClearHandsAndDecks(game);
            var src = PutOnDeckTop(game, "T_np47_tie1", 1, cost: 3);
            PutOnDeckTop(game, "T_np47_tie2", 2, cost: 3);
            game.EffectEngine.ResolveEffect(DuelEffect(), src, null);

            Assert.IsFalse(game.EffectEngine.HasWonSecretDuelThisTurn(1), "平手 ⇒ P1 不算赢过");
            Assert.IsFalse(game.EffectEngine.HasWonSecretDuelThisTurn(2), "平手 ⇒ P2 不算赢过");
        }

        /// <summary>
        /// 谓词读的是**历史**，与 `WinnerIsSelf`（本次事件）互不替代：
        /// 同一次调用里 `WonSecretDuelThisTurn` 成立、而 `WinnerIsSelf` **不**成立（没有对抗事件上下文）。
        /// 这正是工单 §2 强调的区别——把两者当一回事，"结束步骤"里就永远不成立。
        /// </summary>
        public void TestNp47_谓词读历史而非本次事件()
        {
            var game = NewGame();
            WinDuelForP1(game);

            var probe = OnField(game, Probe("T_np47_pred"), 1, Areas(game)[0]);
            var ee = game.EffectEngine;

            Assert.IsTrue(ee.EvaluateCondition("WonSecretDuelThisTurn", probe, null),
                "★P1 本回合赢过 ⇒ 谓词成立（即便此刻压根没有对抗事件）");
            Assert.IsFalse(ee.EvaluateCondition("WinnerIsSelf", probe, null),
                "同一时刻 `WinnerIsSelf` 不成立 —— 两个谓词判的不是同一件事");

            var enemyProbe = OnField(game, Probe("T_np47_pred_p2"), 2, Areas(game)[0]);
            Assert.IsFalse(ee.EvaluateCondition("WonSecretDuelThisTurn", probe, null, null, -1, null, "敌方"),
                "口径「敌方」：P2 没赢过 ⇒ 不成立");
            Assert.IsTrue(ee.EvaluateCondition("WonSecretDuelThisTurn", enemyProbe, null, null, -1, null, "敌方"),
                "口径「敌方」按**来源卡控制者的对面**算：P2 的卡看 P1 ⇒ P1 赢过 ⇒ 成立");
            Assert.IsFalse(ee.EvaluateCondition("WonSecretDuelThisTurn", probe, null, null, -1, null, "本回合"),
                "未登记的口径 fail-closed（不许悄悄按「本方」算）");
        }

        /// <summary>
        /// CQ009②：结束步骤把墓地一张 ≤3 费的三类角色牌放进**本地区**。
        /// 两半都验：有记账 ⇒ 真的落地到来源卡所在地区；没记账 ⇒ 一张都不动（前提确实在起作用）。
        /// </summary>
        public void TestNp47_Cq009结束步骤放置墓地牌到本地区()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ009_yiliannafulangsuowa");
            var effect = Find(tmpl, "CQ009_2_ReanimateFromGraveIfWonDuelThisTurn");
            Assert.IsNotNull(effect, "CQ009② 必须已落地（NP47）");
            Assert.AreEqual(EffectTiming.OnTurnEnded, effect.Timing, "时机＝结束步骤");
            Assert.AreEqual("WonSecretDuelThisTurn", effect.Condition?.Predicate, "前提＝回合内历史记账");
            // 【CQ-F07·2026-11-30】卡文写「…的**目标**…角色牌」⇒ 必须声明目标（入堆叠前选定并锁版本）。
            Assert.AreEqual(TargetKind.Graveyard, effect.Target?.Kind, "★目标种类＝墓地中的牌（卡文写了「目标」）");
            Assert.IsTrue(effect.Target.Restrictions != null
                && effect.Target.Restrictions.Contains(TargetRestriction.Friendly), "「你墓地中」＝本方");

            var srcArea = Areas(game)[0];
            var otherArea = Areas(game)[1];
            var source = OnField(game, tmpl, 1, srcArea);

            // —— 反例：本回合没赢过 ⇒ 前提不成立，墓地那张牌不许动
            ClearGrave(game, 1);
            var stillInGrave = InGrave(game, Probe("T_np47_grave_no", cost: 2, subs: new[] { "吸血鬼" }), 1);
            // 目标必须显式给（F07 起本效果要求"入堆叠前已锁定目标"，直接结算路径同样按此契约传参）
            game.EffectEngine.ResolveEffect(effect, source, stillInGrave, "");
            Assert.AreEqual(CardZone.Graveyard, stillInGrave.CurrentZone,
                "★没赢过 ⇒ 不进场地（若这里动了，说明前提根本没生效）");

            // —— 正例：真赢一场，再结算一次
            WinDuelForP1(game);
            Assert.IsTrue(game.EffectEngine.HasWonSecretDuelThisTurn(1), "前置：本回合已赢过");
            ClearGrave(game, 1);
            var toArea = InGrave(game, Probe("T_np47_grave_yes", cost: 2, subs: new[] { "吸血鬼" }), 1);
            // 同一张卡不能同时进两个用例：上一张已被判定留在墓地，这里重新摆一张干净的场
            game.EffectEngine.ResolveEffect(effect, source, toArea, "");

            Assert.AreEqual(CardZone.AreaZone, toArea.CurrentZone, "★赢过 ⇒ 从墓地放置进场");
            Assert.AreEqual(srcArea, toArea.ZoneDetailId, "★「并置于**本地区**」＝来源卡所在的那个地区");
            Assert.AreNotEqual(otherArea, toArea.ZoneDetailId, "不是随便挑一个地区落地");
        }

        /// <summary>
        /// 【CQ-F07·2026-11-30】CQ009② 的真实入口：**结束步骤**触发 → 入堆叠前弹『从墓地选目标牌』
        /// （候选只含 ≤3 费的三类角色牌）→ 响应 → 结算按**锁定的那张**落地，落点是**触发时**的地区快照。
        ///
        /// 判别力：把 `Target` 改回 `Kind=None` ⇒ 第一条断言红（不弹选牌窗）；
        /// 把落点改回 `source.ZoneDetailId` ⇒ 末尾那条红（来源被挪走后落进新地区）。
        /// </summary>
        [Scenario("SCN-CQ009-TARGET-AT-PUSH")]
        public void TestCQ009_结束步骤目标在入栈前选定且落点用触发时快照()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ009_yiliannafulangsuowa");
            var srcArea = Areas(game)[0];
            var otherArea = Areas(game)[1];
            var source = OnField(game, tmpl, 1, srcArea);

            ClearGrave(game, 1);
            var cheap = InGrave(game, Probe("T_f07_cheap", cost: 2, subs: new[] { "吸血鬼" }), 1);
            var pricey = InGrave(game, Probe("T_f07_pricey", cost: 4, subs: new[] { "吸血鬼" }), 1);
            var plain = InGrave(game, Probe("T_f07_plain", cost: 2, subs: new[] { "士兵" }), 1);

            WinDuelForP1(game);
            var gw = new AutoAnswerGateway { PreferUid = cheap.UID };
            TestGateway.Install(game, gw);

            game.TurnManager.EnterPhase(TurnManager.TurnPhase.EndCleanup);

            var req = gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectZoneCard);
            Assert.IsNotNull(req, "★入堆叠前必须弹『选墓地目标牌』窗（Kind=SelectZoneCard）");
            Assert.IsTrue(req.OptionUids.Contains(cheap.UID), "候选含 ≤3 费三类角色牌");
            Assert.IsFalse(req.OptionUids.Contains(pricey.UID), "4 费不在候选（印刷费用 ≤3）");
            Assert.IsFalse(req.OptionUids.Contains(plain.UID), "子类别不符（士兵）不在候选");

            var top = game.StackManager.Top;
            Assert.IsNotNull(top, "触发已入堆叠");
            Assert.AreEqual("CQ009_2_ReanimateFromGraveIfWonDuelThisTurn", top.EffectDataEffect?.EffectId,
                "堆叠条目＝CQ009②");

            // 结算前把来源挪到另一个地区：落点必须仍是**触发时**的地区
            game.ZoneManager.MoveToArea(source, otherArea, 1);
            JzWmFixture.Invoke(game, "ResolveStackTop");

            Assert.AreEqual(CardZone.AreaZone, cheap.CurrentZone, "★按锁定的目标落地");
            Assert.AreEqual(srcArea, cheap.ZoneDetailId,
                "★落点＝触发时来源所在地区（来源结算前被挪走也不能改落点）");
        }

        /// <summary>【CQ-F07】锁定的目标在结算前离墓 ⇒ 不回场（不替换成别的牌、也不从新区域拉回）。</summary>
        [Scenario("SCN-CQ009-TARGET-LOST")]
        public void TestCQ009_目标离墓后不替换不落地()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ009_yiliannafulangsuowa");
            var srcArea = Areas(game)[0];
            var source = OnField(game, tmpl, 1, srcArea);

            ClearGrave(game, 1);
            var picked = InGrave(game, Probe("T_f07_pick", cost: 2, subs: new[] { "吸血鬼" }), 1);
            var other = InGrave(game, Probe("T_f07_other", cost: 3, subs: new[] { "法师" }), 1);

            WinDuelForP1(game);
            var gw = new AutoAnswerGateway { PreferUid = picked.UID };
            TestGateway.Install(game, gw);
            game.TurnManager.EnterPhase(TurnManager.TurnPhase.EndCleanup);
            Assert.IsNotNull(gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectZoneCard), "前置：已选过目标");

            // 响应期间目标被捞回手牌
            game.ZoneManager.MoveToHand(picked, 1);
            JzWmFixture.Invoke(game, "ResolveStackTop");

            Assert.AreEqual(CardZone.Hand, picked.CurrentZone, "★锁定的目标已离墓 ⇒ 不从手牌拉回场");
            Assert.AreEqual(CardZone.Graveyard, other.CurrentZone, "★不得替换成另一张牌落地");
        }

        /// <summary>
        /// `UnsealToArea` 的目的地口径：缺省仍是"本次结算的目标地区"，`Args[5]="本地区"` 才是来源地区。
        /// 反向验证：把实现改成"targetAreaId 为空就回落到来源地区" ⇒ 第一条断言红（静默改行为的典例）。
        /// </summary>
        public void TestNp47_目的地缺省不串到本地区()
        {
            var game = NewGame();
            var srcArea = Areas(game)[0];
            var otherArea = Areas(game)[1];
            var source = OnField(game, Probe("T_np47_dest_src"), 1, srcArea);

            EffectData Unseal(string dest)
            {
                var a = new EffectAction { Verb = ActionVerb.UnsealToArea };
                a.Args.Add("墓地");
                a.Args.Add("正面");
                a.Args.Add("自身");
                a.Args.Add("");            // 筛选：不限
                a.Args.Add("");            // 归属：不改写
                if (dest != null) a.Args.Add(dest);
                return new EffectData
                {
                    EffectId = "T_Unseal_" + (dest ?? "default"),
                    Timing = EffectTiming.OnSorceryCast,
                    Actions = new Array<EffectAction> { a },
                    Duration = "瞬时",
                };
            }

            // ① 缺省目的地 ＝ 传入的 targetAreaId（不是来源地区）
            var c1 = InGrave(game, Probe("T_np47_dest_a"), 1);
            game.EffectEngine.ResolveEffect(Unseal(null), source, null, otherArea);
            Assert.AreEqual(otherArea, c1.ZoneDetailId, "★缺省：落在本次结算的目标地区");

            // ② 显式"本地区"＝来源卡此刻所在地区（即便传入的 targetAreaId 指向别处）
            var c2 = InGrave(game, Probe("T_np47_dest_b"), 1);
            game.EffectEngine.ResolveEffect(Unseal("本地区"), source, null, otherArea);
            Assert.AreEqual(srcArea, c2.ZoneDetailId, "★「本地区」＝来源卡所在地区，不受 targetAreaId 影响");
        }

        // ==================== NP49：墓地封印 ＋ 跨对象从属条件 ====================

        /// <summary>
        /// CQ032③ 正例：墓地里是**梦魇**牌 ⇒ 封印成立 **且** 夺控到回合结束。
        /// 反向验证：`Seal` 不登记动作结果 / 判据换成宿主角色 ⇒ 本条红。
        /// </summary>
        public void TestNp49_封印墓地梦魇牌并夺控()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ032_xunyoudeligelaituo");
            var effect = Find(tmpl, "CQ032_3_SealGraveCardOnEnemyThenStealIfNightmare");
            Assert.IsNotNull(effect, "CQ032③ 必须已落地（NP49）");
            Assert.AreEqual(EffectTiming.OnSecretDuelWon, effect.Timing, "时机＝赢得一次隐秘对抗");
            Assert.AreEqual("WinnerIsSelf", effect.Condition?.Predicate, "门禁＝本卡控制者赢得这次对抗");

            var area = Areas(game)[0];
            var source = OnField(game, tmpl, 1, area);
            var host = OnField(game, Probe("T_np49_host", defense: 6), 2, area);
            ClearGrave(game, 1);
            var nightmare = InGrave(game, Probe("T_np49_nightmare", cost: 2, subs: new[] { "梦魇" }), 1);

            game.EffectEngine.ResolveEffect(effect, source, host, "", 1);

            Assert.IsTrue(host.SealedCards != null && host.SealedCards.Contains(nightmare),
                "★封印成立：那张墓地牌进了宿主的封印区");
            Assert.AreEqual(CardZone.SealedZone, nightmare.CurrentZone, "被封印的牌在封印区");
            Assert.IsTrue(ReferenceEquals(host, nightmare.SealedBy), "封印关系是双向的");
            Assert.AreEqual(1, host.ControllerId, "★封印的是梦魇牌 ⇒ 你获得**该角色**的操控权");
        }

        /// <summary>
        /// 反例：墓地里不是梦魇牌 ⇒ **封印照常成立，但不夺控**。
        /// 反向验证：把判据从"被封印的牌"换成"宿主角色"（或直接删掉 `RequirePredicate`）⇒ 本条红。
        /// </summary>
        public void TestNp49_非梦魇牌封印但不夺控()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ032_xunyoudeligelaituo");
            var effect = Find(tmpl, "CQ032_3_SealGraveCardOnEnemyThenStealIfNightmare");

            var area = Areas(game)[0];
            var source = OnField(game, tmpl, 1, area);
            // ⚠ 宿主**自己就是梦魇**：若实现把判据写成"宿主是梦魇"（而不是"被封的那张牌"），本条立刻红
            var host = OnField(game, Probe("T_np49_host2", defense: 6, subs: new[] { "梦魇" }), 2, area);
            ClearGrave(game, 1);
            var plain = InGrave(game, Probe("T_np49_plain", cost: 2, subs: new[] { "凡人" }), 1);

            game.EffectEngine.ResolveEffect(effect, source, host, "", 1);

            Assert.IsTrue(host.SealedCards != null && host.SealedCards.Contains(plain),
                "前半句照常成立：封印一张普通牌");
            Assert.AreEqual(2, host.ControllerId, "★封的不是梦魇 ⇒ **不**夺控（控制者仍是 P2）");
        }

        /// <summary>
        /// 反例：墓地没有合格牌 ⇒ 封印未落地 ⇒ **不夺控**（不能凭空夺控）。
        /// 钉住的是 `ThenDependent` 这一半：没有它，`Seal` 失败后 `GainControl` 照跑。
        /// </summary>
        [Scenario("SCN-CQ032-SEAL-STEAL")]
        public void TestNp49_封印未落地不夺控()
        {
            var game = NewGame();
            var tmpl = LoadCq("CQ032_xunyoudeligelaituo");
            var effect = Find(tmpl, "CQ032_3_SealGraveCardOnEnemyThenStealIfNightmare");

            var area = Areas(game)[0];
            var source = OnField(game, tmpl, 1, area);
            var host = OnField(game, Probe("T_np49_host3", defense: 6), 2, area);
            ClearGrave(game, 1);

            game.EffectEngine.ResolveEffect(effect, source, host, "", 1);

            Assert.AreEqual(2, host.ControllerId, "★没有可封的牌 ⇒ 不许夺控");
            Assert.IsTrue(host.SealedCards == null || host.SealedCards.Count == 0, "宿主上不该凭空多出封印牌");
        }

        /// <summary>
        /// `Seal` 必须登记"上一条动作产出了哪张牌"：成功 ⇒ `Completed` 且对象是被封的牌；
        /// 失败（无可封的牌）⇒ `NotPerformed` 且**没有**对象。
        /// 这是 CQ032「若封印的是梦魇牌」能读的前提；不登记时谓词只能读到更早动作的产物。
        /// </summary>
        public void TestNp49_封印登记动作结果()
        {
            var game = NewGame();
            var area = Areas(game)[0];
            var source = OnField(game, Probe("T_np49_out_src"), 1, area);
            var host = OnField(game, Probe("T_np49_out_host", defense: 6), 2, area);

            EffectData SealFromGrave()
                => new EffectData
                {
                    EffectId = "T_SealFromGrave",
                    Timing = EffectTiming.OnSorceryCast,
                    Actions = new Array<EffectAction>
                    {
                        new EffectAction { Verb = ActionVerb.Seal, Args = new Array<string> { "墓地", "目标", "" } },
                    },
                    Duration = "瞬时",
                };

            ClearGrave(game, 1);
            var sealedCard = InGrave(game, Probe("T_np49_out_card", subs: new[] { "梦魇" }), 1);
            game.EffectEngine.ResolveEffect(SealFromGrave(), source, host, "");

            var ok = game.EffectEngine.LastActionOutcome;
            Assert.IsNotNull(ok, "成功封印后必须有动作结果");
            Assert.AreEqual(ActionVerb.Seal, ok.Verb, "动词＝Seal");
            Assert.AreEqual(ActionOutcomeKind.Completed, ok.Kind, "做成了");
            Assert.AreEqual(sealedCard.UID, ok.ObjectUid, "★对象＝**被封印的那张牌**（跨对象判据的全部依据）");

            // 失败路径：墓地里没有牌
            var host2 = OnField(game, Probe("T_np49_out_host2", defense: 6), 2, area);
            ClearGrave(game, 1);
            game.EffectEngine.ResolveEffect(SealFromGrave(), source, host2, "");
            var bad = game.EffectEngine.LastActionOutcome;
            Assert.IsNotNull(bad, "失败也要有结果（否则读不到「这次没做成」）");
            Assert.AreEqual(ActionOutcomeKind.NotPerformed, bad.Kind, "没做成");
            Assert.IsTrue(string.IsNullOrEmpty(bad.ObjectUid), "失败时不许留上一张牌当产物（否则动词对了、卡是旧的）");
        }
    }
}
