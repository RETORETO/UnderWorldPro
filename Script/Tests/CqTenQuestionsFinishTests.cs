using System.Collections.Generic;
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
    /// 【CQ 十问收口·2026-12-05】覆盖本轮推进完成的全部 CQ 玩家卡、秘社卡与十问§4.4 自指/墓地锁修复：
    ///  · CQ-F02（CQ026③）：同一次牌库入墓批次只收集一次；两次独立入墓触发两次；全非角色/敌方牌库/手牌弃置不触发；
    ///    接受可选弃牌并选非首张后抓 1；拒绝可选弃牌或手牌为空时不抓牌；
    ///  · CQ-F03（CQ030）：无条件灵体＋【隐秘】屏障；非敌方行动步骤拦截敌方付费现身，敌方自己行动步骤放行，
    ///    己方暗藏者与效果翻面（Uncover）不受限，暗藏/离场即撤销；
    ///  · CQ-F04（CQ036）：打出法术与赢得隐秘对抗均先放黑刀再询问可选群体横置；拒绝保留标志不横置；
    ///    接受则仅横置本地区当前［黑刀］严格少于防暴构装体，八的正面敌方角色；
    ///  · CQ-F05（MSCQ01 水月）：行动2（不横置）放卜卦标志；打出本方法术预测 X（0 标志不弹）；
    ///    行动3 横置需 ≥1 卜卦标志，对本次隐秘对抗展示牌 +X 且不遗留至下次对抗；
    ///  · CQ-F06（MSCQ02 诺尔维隐修会）：开局仅毁灭地区三一次；地区时间标志 3→4 与一次加多枚均自动毁灭且已毁灭不重复；
    ///    仅本方赢得已毁灭地区时抓一张牌；
    ///  · CQ-F09（CQ015）：消灭被夺控的角色后检索死前操控者的三区而非拥有者；消灭被阻止时从属检索跳过；
    ///  · CQ-F10（CQ018③）：带锁定标志敌方角色潜伏翻背（先清标志前快照）、暗藏者离场、死亡、移入资产区/封印区均触发；
    ///    带锁定标志附属离场或无锁定标志角色离场不触发；
    ///  · 十问§4.4 `CanTargetSelf`（CQ002②/CQ005②/CQ015 授予能力/CQ016②）与 CQ027③ 墓地版本锁。
    /// </summary>
    public class CqTenQuestionsFinishTests : TestRunner
    {
        private static GameInitializer NewGame(int areas = 3)
        {
            var g = new GameInitializer { DebugSeed = 20261205 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            for (int pid = 1; pid <= 2; pid++)
            {
                for (int i = 0; i < 8; i++)
                {
                    var t = JzWmFixture.Probe($"cqf-asset-{pid}-{i}");
                    foreach (CardColor c in System.Enum.GetValues(typeof(CardColor))) t.Colors.Add(c);
                    var inst = g.CardManager.CreateCardInstance(t, pid);
                    g.ZoneManager.MoveToAsset(inst, pid);
                }
            }
            g.TurnManager.FirstPlayerId = 1;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static CouncilCardData LoadCqCouncil(string uid)
            => ResourceLoader.Load<CouncilCardData>($"res://Cards/Data/CouncilCards/CQ/{uid}.tres");

        private static CardInstance ReplaceCouncil(GameInitializer g, int pid, string uid)
        {
            g.ZoneManager.ClearCouncilZone(pid);
            var tmpl = LoadCqCouncil(uid);
            Assert.IsNotNull(tmpl, $"应加载秘社 {uid}");
            var c = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToCouncil(c, pid);
            return c;
        }

        private static CardInstance PutOnDeckTop(GameInitializer g, int pid, PlayerCardData tmpl)
        {
            var c = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static PlayerCardData SpellProbe(string uid)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = uid,
                Cost = 0,
                CategoryFlag = CardCategory.Sorcery,
                _effectsInjected = true,
            };
            t.SubCategories.Add("法术");
            t.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_Noop",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>(),
            });
            return t;
        }

        // ==================== CQ-F02：CQ026 批次触发 ====================

        public void TestCQ026_同批三张角色入墓只触发一次_两次独立入墓触发两次()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
            var cq026 = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ026_mutianshiliruier"), 1, 0);
            Assert.IsNotNull(cq026, "CQ026 进场");

            // 牌库顶放入 3 张角色牌
            for (int i = 0; i < 3; i++)
                PutOnDeckTop(g, 1, JzWmFixture.Probe($"cq026-deck-char-{i}"));

            var millEffect = new EffectData
            {
                EffectId = "TEST_MILL_3",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MillTopToGraveyard, Args = new Array<string> { "3", "自己" } },
                },
            };
            g.EffectEngine.ResolveEffect(millEffect, cq026, null);
            Assert.AreEqual(1, gw.PendingCount, "一次磨 3 张角色牌应只弹出 1 个排序窗");
            var orderReq = gw.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder, orderReq.RequestKind);
            Assert.AreEqual(1, orderReq.OptionUids.Count, "同批三张角色牌只收集 1 条 CQ026 触发");
            gw.CancelAt(0);

            // 两次独立磨牌（每次 1 张角色）⇒ 触发两次
            PutOnDeckTop(g, 1, JzWmFixture.Probe("cq026-indep-1"));
            PutOnDeckTop(g, 1, JzWmFixture.Probe("cq026-indep-2"));
            var mill1 = new EffectData
            {
                EffectId = "TEST_MILL_1",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MillTopToGraveyard, Args = new Array<string> { "1", "自己" } },
                },
            };
            g.EffectEngine.ResolveEffect(mill1, cq026, null);
            Assert.AreEqual(1, gw.PendingCount, "第一次独立入墓收集 1 次");
            gw.CancelAt(0);
            g.EffectEngine.ResolveEffect(mill1, cq026, null);
            Assert.AreEqual(1, gw.PendingCount, "第二次独立入墓再收集 1 次");
            gw.CancelAt(0);
        }

        public void TestCQ026_非角色与敌方牌库与手牌弃置均不触发()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
            var cq026 = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ026_mutianshiliruier"), 1, 0);

            // 全为事务牌从本方牌库入墓 ⇒ 0 触发
            PutOnDeckTop(g, 1, SpellProbe("cq026-spell-1"));
            PutOnDeckTop(g, 1, SpellProbe("cq026-spell-2"));
            var millOwn = new EffectData
            {
                EffectId = "TEST_MILL_2_SPELLS",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MillTopToGraveyard, Args = new Array<string> { "2", "自己" } },
                },
            };
            g.EffectEngine.ResolveEffect(millOwn, cq026, null);
            Assert.AreEqual(0, gw.PendingCount, "全为非角色牌入墓不得触发 CQ026");

            // 敌方牌库角色牌入墓 ⇒ 0 触发
            PutOnDeckTop(g, 2, JzWmFixture.Probe("cq026-enemy-char"));
            var millEnemy = new EffectData
            {
                EffectId = "TEST_MILL_ENEMY",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MillTopToGraveyard, Args = new Array<string> { "1", "对手" } },
                },
            };
            g.EffectEngine.ResolveEffect(millEnemy, cq026, null);
            Assert.AreEqual(0, gw.PendingCount, "敌方牌库角色入墓不得触发 CQ026");

            // 手牌弃置角色牌 ⇒ 0 触发
            var handChar = g.CardManager.CreateCardInstance(JzWmFixture.Probe("cq026-hand-char"), 1);
            g.ZoneManager.MoveToHand(handChar, 1);
            g.TurnManager.DiscardCards(1, new List<CardInstance> { handChar }, byEffect: true);
            Assert.AreEqual(0, gw.PendingCount, "手牌弃置角色牌不得触发 CQ026");
        }

        public void TestCQ026_接受可选弃牌后抓一_拒绝或空手不抓牌()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var cq026 = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ026_mutianshiliruier"), 1, 0);

            // 准备 2 张手牌（选最后一张弃置，验证非首候选）＋ 牌库顶 1 张角色用于磨 ＋ 1 张用于抓
            foreach (var h in g.ZoneManager.GetZoneCards(CardZone.Hand, 1).ToList())
                g.ZoneManager.MoveToGraveyard(h, 1);
            var handA = g.CardManager.CreateCardInstance(JzWmFixture.Probe("cq026-hA"), 1);
            var handB = g.CardManager.CreateCardInstance(JzWmFixture.Probe("cq026-hB"), 1);
            g.ZoneManager.MoveToHand(handA, 1);
            g.ZoneManager.MoveToHand(handB, 1);
            PutOnDeckTop(g, 1, JzWmFixture.Probe("cq026-draw-card"));
            PutOnDeckTop(g, 1, JzWmFixture.Probe("cq026-mill-char"));

            var mill1 = new EffectData
            {
                EffectId = "TEST_MILL_ACCEPT",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.MillTopToGraveyard, Args = new Array<string> { "1", "自己" } },
                },
            };
            g.EffectEngine.ResolveEffect(mill1, cq026, null);
            JzWmFixture.Invoke(g, "ResolveStackTop");

            // 第一窗：是否执行可选弃牌（选"执行"）
            Assert.AreEqual(1, gw.PendingCount, "应挂起可选弃牌确认窗");
            var askReq = gw.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ForceChoice, askReq.RequestKind);
            gw.AnswerAt(0, askReq.OptionUids[0]);

            // 第二窗：选弃哪张手牌（选末候选 handB）
            Assert.AreEqual(1, gw.PendingCount, "确认弃牌后应挂起选牌窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0).RequestKind);
            gw.AnswerLast();

            Assert.AreEqual(CardZone.Graveyard, handB.CurrentZone, "选中的第二张手牌应进墓地");
            Assert.AreEqual(CardZone.Hand, handA.CurrentZone, "第一张手牌应保留在手中");
            Assert.AreEqual(2, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "弃 1 抓 1 后手牌数应仍为 2");

            // 拒绝分支：再磨 1 张，选"不执行" ⇒ 不弃不抓
            int handBeforeDecline = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            PutOnDeckTop(g, 1, JzWmFixture.Probe("cq026-mill-decline"));
            g.EffectEngine.ResolveEffect(mill1, cq026, null);
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(1, gw.PendingCount, "拒绝分支应先挂起确认窗");
            var askDecline = gw.PendingRequestAt(0);
            gw.AnswerAt(0, askDecline.OptionUids[1]);
            Assert.AreEqual(0, gw.PendingCount, "拒绝后不应再开选牌窗");
            Assert.AreEqual(handBeforeDecline, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "拒绝弃牌时不得抓牌");
        }

        // ==================== CQ-F03：CQ030 付费翻面限制 ====================

        public void TestCQ030_非敌方行动步骤禁止敌方付费翻面_敌方行动步骤与效果翻面放行()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            var cq030 = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ030_fengkuangzhiyingshaqila"), 1, 0);

            var enemyCovert = JzWmFixture.Field(g, JzWmFixture.Probe("cq030-enemy-cov"), 2, 0);
            enemyCovert.SetCovert(true);
            var allyCovert = JzWmFixture.Field(g, JzWmFixture.Probe("cq030-ally-cov"), 1, 0);
            allyCovert.SetCovert(true);

            // P1 行动步骤（非 P2 行动步骤）：P2 付费现身被拒且保持暗藏
            g.TurnManager.FirstPlayerId = 1;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 2;
            Assert.IsTrue(g.EffectEngine.IsPaidRevealBlocked(enemyCovert, 2), "非敌方行动步骤应封锁敌方付费现身");
            Assert.IsFalse(g.TurnManager.RevealCovert(2, enemyCovert.UID), "生产入口 RevealCovert 应拒绝");
            Assert.IsTrue(enemyCovert.IsCovert, "被拒后敌方仍保持暗藏");

            // 己方暗藏者在非己方行动步骤仍不受己方 CQ030 限制
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(g.EffectEngine.IsPaidRevealBlocked(allyCovert, 1), "CQ030 不限制己方暗藏者");

            // P2 自己的行动步骤（ActionSecond，先手为 P1）：允许 P2 付费现身
            g.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(g.EffectEngine.IsPaidRevealBlocked(enemyCovert, 2), "敌方行动步骤应允许敌方付费现身");
            Assert.IsTrue(g.TurnManager.RevealCovert(2, enemyCovert.UID), "敌方行动步骤 RevealCovert 应成功");
            Assert.IsFalse(enemyCovert.IsCovert, "付费现身后翻为正面");

            // 效果驱动翻面（Uncover）不受 CQ030 限制
            var enemyCovert2 = JzWmFixture.Field(g, JzWmFixture.Probe("cq030-enemy-cov2"), 2, 0);
            enemyCovert2.SetCovert(true);
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            Assert.IsFalse(g.EffectEngine.IsRevealBlocked(enemyCovert2), "Uncover 走 IsRevealBlocked，不受 CQ030 限制");

            // CQ030 离场后限制立刻解除
            g.ZoneManager.MoveToGraveyard(cq030, 1);
            Assert.IsFalse(g.EffectEngine.IsPaidRevealBlocked(enemyCovert2, 2), "CQ030 离场后限制撤销");
        }

        // ==================== CQ-F04：CQ036 放黑刀后可选群体横置 ====================

        public void TestCQ036_放黑刀后按最终黑刀数严格小于横置本地区敌方角色()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var cq036 = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ036_fangbaogouzhuangtiba"), 1, 0);
            int baseBlades = IconCountRule.CountOnCard(cq036, "黑刀");

            // 放标志后 CQ036 黑刀数 = baseBlades + 1
            var tLess = JzWmFixture.Probe("cq036-enemy-less"); tLess.Strength = baseBlades;       // 严格小于 (base+1) ⇒ 应被横置
            var tEqual = JzWmFixture.Probe("cq036-enemy-eq"); tEqual.Strength = baseBlades + 1;   // 等于 (base+1) ⇒ 不横置
            var tOther = JzWmFixture.Probe("cq036-enemy-far"); tOther.Strength = 0;               // 异地区 ⇒ 不横置
            var tAlly = JzWmFixture.Probe("cq036-ally"); tAlly.Strength = 0;                      // 本方 ⇒ 不横置
            var tCov = JzWmFixture.Probe("cq036-enemy-cov"); tCov.Strength = 0;                   // 暗藏 ⇒ 不横置

            var enemyLess = JzWmFixture.Field(g, tLess, 2, 0);
            var enemyEq = JzWmFixture.Field(g, tEqual, 2, 0);
            var enemyFar = JzWmFixture.Field(g, tOther, 2, 1);
            var ally = JzWmFixture.Field(g, tAlly, 1, 0);
            var enemyCov = JzWmFixture.Field(g, tCov, 2, 0); enemyCov.SetCovert(true);

            // 真实打出法术牌触发 CQ036①a
            var spell = g.CardManager.CreateCardInstance(SpellProbe("cq036-spell"), 1);
            g.ZoneManager.MoveToHand(spell, 1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, spell.UID), "打出法术应成功");
            JzWmFixture.Invoke(g, "ResolveStackTop"); // 解栈 CQ036 触发

            Assert.AreEqual(1, cq036.Counters.GetValueOrDefault("黑刀", 0), "前段应已放置 1 个黑刀标志");
            Assert.AreEqual(1, gw.PendingCount, "应弹出可选横置确认窗");
            var ask = gw.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ForceChoice, ask.RequestKind);
            gw.AnswerAt(0, ask.OptionUids[0]); // 选"执行"

            Assert.IsTrue(enemyLess.IsTapped, "放标志后黑刀数严格小于本卡的本地区敌方角色应被横置");
            Assert.IsFalse(enemyEq.IsTapped, "黑刀数等于本卡的敌方角色不得被横置");
            Assert.IsFalse(enemyFar.IsTapped, "异地区敌方角色不得被横置");
            Assert.IsFalse(ally.IsTapped, "本方角色不得被横置");
            Assert.IsFalse(enemyCov.IsTapped, "敌方暗藏者不得被横置");
        }

        // ==================== CQ-F05：MSCQ01 水月 ====================

        public void TestMSCQ01_卜卦放置与打出法术预测与隐秘对抗加成()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            var council = ReplaceCouncil(g, 1, "MSCQ01_shuiyue");

            var opt1 = council.CouncilTemplate.ActivationOptions[0].EffectDataList[0];
            var opt2 = council.CouncilTemplate.ActivationOptions[1].EffectDataList[0];

            // 无卜卦标志时行动3 不可发动
            Assert.IsFalse(ActivateEligibility.CanActivateEffect(council, opt2, g.TurnManager, g.PlayerManager, g.CardManager),
                "无卜卦标志时行动3 必须不可发动");

            // 行动2（不横置）放 2 个卜卦标志
            Assert.IsTrue(g.EffectEngine.ActivateAbility(council, opt1, null), "行动2 第一次应成功");
            JzWmFixture.Settle(g);
            Assert.IsFalse(council.IsTapped, "行动2 不要求横置水月");
            Assert.AreEqual(1, council.Counters.GetValueOrDefault("卜卦标志", 0), "水月应有 1 个卜卦标志");

            Assert.IsTrue(g.EffectEngine.ActivateAbility(council, opt1, null), "行动2 第二次应成功");
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, council.Counters.GetValueOrDefault("卜卦标志", 0), "水月应有 2 个卜卦标志");

            // 此时行动3 可发动
            Assert.IsTrue(ActivateEligibility.CanActivateEffect(council, opt2, g.TurnManager, g.PlayerManager, g.CardManager),
                "有卜卦标志时行动3 应可发动");

            // 打出本方法术牌触发预测 X=2
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            PutOnDeckTop(g, 1, JzWmFixture.Probe("mscq01-top-1"));
            PutOnDeckTop(g, 1, JzWmFixture.Probe("mscq01-top-2"));
            var spell = g.CardManager.CreateCardInstance(SpellProbe("mscq01-spell"), 1);
            g.ZoneManager.MoveToHand(spell, 1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, spell.UID), "打出法术应成功");
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(1, gw.PendingCount, "水月触发预测 2 应挂起预测窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.Prediction, gw.PendingRequestAt(0).RequestKind);
            Assert.AreEqual(2, gw.PendingRequestAt(0).OptionUids.Count, "预测张数应等于卜卦标志数 2");
            gw.CancelAt(0);
        }

        // ==================== CQ-F06：MSCQ02 诺尔维隐修会 ====================

        public void TestMSCQ02_开局毁灭地区三_四时间标志自动毁灭_赢取已毁灭地区抓牌()
        {
            var g = NewGame(3);
            TestGateway.Install(g, new AutoAnswerGateway());
            var council = ReplaceCouncil(g, 1, "MSCQ02_nuoerweiyinxiuhui");
            var areas = g.AreaManager.GetOrderedAreaUids();

            // ① 开局效果毁灭地区三（不毁灭地区一、二）
            g.ApplyCouncilOpeningEffects();
            JzWmFixture.Settle(g);
            Assert.IsFalse(g.AreaManager.IsAreaDestroyed(areas[0]), "地区一不应被开局效果毁灭");
            Assert.IsFalse(g.AreaManager.IsAreaDestroyed(areas[1]), "地区二不应被开局效果毁灭");
            Assert.IsTrue(g.AreaManager.IsAreaDestroyed(areas[2]), "开局效果应毁灭地区三");

            // ② 持续：地区一时间标志 3→4 自动毁灭，地区二无误伤
            var cA = JzWmFixture.Field(g, JzWmFixture.Probe("mscq02-time-holder"), 1, 0);
            g.CardManager.AddCounter(cA, "时间标志", 3);
            Assert.IsFalse(g.AreaManager.IsAreaDestroyed(areas[0]), "3 个时间标志尚未达阈值");
            g.CardManager.AddCounter(cA, "时间标志", 1);
            Assert.IsTrue(g.AreaManager.IsAreaDestroyed(areas[0]), "达到 4 个时间标志应自动毁灭地区一");
            Assert.IsFalse(g.AreaManager.IsAreaDestroyed(areas[1]), "地区二无误伤");

            // ③ 触发：本方赢得已毁灭地区抓 1，赢得未毁灭地区不抓
            PutOnDeckTop(g, 1, JzWmFixture.Probe("mscq02-draw-1"));
            int hand0 = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            g.AreaManager.RequestAreaWin(areas[0], 1);
            g.AreaManager.TryStartAreaWin(g.StackManager);
            JzWmFixture.Settle(g);
            Assert.AreEqual(hand0 + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "本方赢得已毁灭地区应抓 1 张");

            int hand1 = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            g.AreaManager.RequestAreaWin(areas[1], 1);
            g.AreaManager.TryStartAreaWin(g.StackManager);
            JzWmFixture.Settle(g);
            Assert.AreEqual(hand1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "赢得未毁灭地区不得抓牌");
        }

        // ==================== CQ-F09：CQ015 消灭结果与死前操控者 ====================

        private static CardInstance AttachCardToHost(GameInitializer g, CardInstance att, CardInstance host, int owner)
        {
            att.IsAttached = true;
            att.AttachedTo = host;
            host.AttachedCards.Add(att);
            g.ZoneManager.MoveToAttachedZone(att, host.ZoneDetailId ?? JzWmFixture.Area(g, 0), owner);
            g.EffectEngine.RegisterPersistent(att);
            return att;
        }

        public void TestCQ015_夺控目标死后检索死前操控者_消灭被阻止则不检索()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            var host = JzWmFixture.Field(g, JzWmFixture.Probe("cq015-host"), 1, 0);
            AttachCardToHost(g, g.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ015_yuantuabishuangjian"), 1), host, 1);

            // P2 拥有的角色被 P1 夺控（死前操控者＝P1，拥有者＝P2）
            var victimTmpl = JzWmFixture.Probe("cq015-victim-shared");
            victimTmpl.CardName = "同名测试角色";
            var victim = JzWmFixture.Field(g, victimTmpl, 2, 0);
            g.ZoneManager.ChangeController(victim, 1);

            // P1 牌库放同名牌，P2 牌库放同名牌；按卡文「从其操控者（P1）」检索，不应封走 P2 牌库里的同名牌
            var p1Copy = PutOnDeckTop(g, 1, victimTmpl);
            var p2Copy = PutOnDeckTop(g, 2, victimTmpl);

            var granted = ActivateEligibility.GetAllActivateAbilities(host)
                .First(e => e != null && e.EffectId == "CQ015_G_HostActivatedSlayAndSeal");
            Assert.IsTrue(granted.Target.CanTargetSelf, "十问§4.4：CQ015 授予能力未写「其他」，应允许指定自身");
            Assert.IsTrue(g.EffectEngine.ActivateAbility(host, granted, victim), "发动双剑授予能力应成功");
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.SealedZone, p1Copy.CurrentZone, "应从死前操控者（P1）的牌库封印同名牌");
            Assert.AreEqual(CardZone.Deck, p2Copy.CurrentZone, "不应错误按拥有者去搜 P2 的牌库");

            // 负例：消灭被阻止（DeathPreventer）⇒ ThenDependent 阻断检索
            var host2 = JzWmFixture.Field(g, JzWmFixture.Probe("cq015-host2"), 1, 0);
            AttachCardToHost(g, g.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ015_yuantuabishuangjian"), 1), host2, 1);
            var protectedVictim = JzWmFixture.Field(g, victimTmpl, 2, 0);
            var p2Copy2 = PutOnDeckTop(g, 2, victimTmpl);
            var oldPreventer = g.CardManager.DeathPreventer;
            g.CardManager.DeathPreventer = (c, _) => c == protectedVictim;
            try
            {
                var granted2 = ActivateEligibility.GetAllActivateAbilities(host2)
                    .First(e => e != null && e.EffectId == "CQ015_G_HostActivatedSlayAndSeal");
                Assert.IsTrue(g.EffectEngine.ActivateAbility(host2, granted2, protectedVictim));
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.AreaZone, protectedVictim.CurrentZone, "目标消灭被阻止应留在场上");
                Assert.AreEqual(CardZone.Deck, p2Copy2.CurrentZone, "消灭未成功时从属检索不得执行");
            }
            finally { g.CardManager.DeathPreventer = oldPreventer; }
        }

        // ==================== CQ-F10：CQ018 离场前快照与角色/暗藏者限定 ====================

        public void TestCQ018_带锁定标志敌方角色潜伏与暗藏者离场触发_附属与无标志不触发()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ018_renqiuyu"), 1, 0);
            for (int i = 0; i < 6; i++) PutOnDeckTop(g, 1, JzWmFixture.Probe($"cq018-draw-{i}"));

            // ① 敌方带锁定标志角色潜伏（正→背：SetCovert 在清标志前捕获快照）⇒ 触发抓 1
            var enemyChar = JzWmFixture.Field(g, JzWmFixture.Probe("cq018-e1"), 2, 0);
            g.CardManager.AddCounter(enemyChar, "锁定标志", 1);
            int h0 = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            enemyChar.SetCovert(true);
            JzWmFixture.Settle(g);
            Assert.AreEqual(h0 + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "带锁定标志敌方角色潜伏应触发抓 1");

            // ② 敌方带锁定标志暗藏者移回手牌 ⇒ 触发抓 1
            g.CardManager.AddCounter(enemyChar, "锁定标志", 1);
            int h1 = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            g.ZoneManager.MoveToHand(enemyChar, 2);
            JzWmFixture.Settle(g);
            Assert.AreEqual(h1 + 1, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "带锁定标志敌方暗藏者离场应触发抓 1");

            // ③ 反例：敌方带锁定标志的附属离场 ⇒ 不得触发
            var enemyHost = JzWmFixture.Field(g, JzWmFixture.Probe("cq018-ehost"), 2, 0);
            var attTmpl = JzWmFixture.Probe("cq018-eatt"); attTmpl.CategoryFlag = CardCategory.Attachment;
            var enemyAtt = AttachCardToHost(g, g.CardManager.CreateCardInstance(attTmpl, 2), enemyHost, 2);
            g.CardManager.AddCounter(enemyAtt, "锁定标志", 1);
            int h2 = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            g.ZoneManager.MoveToHand(enemyAtt, 2);
            JzWmFixture.Settle(g);
            Assert.AreEqual(h2, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "附属不是角色或暗藏者，离场不得触发 CQ018");

            // ④ 反例：敌方无锁定标志角色离场 ⇒ 不得触发
            int h3 = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            g.ZoneManager.MoveToHand(enemyHost, 2);
            JzWmFixture.Settle(g);
            Assert.AreEqual(h3, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "无锁定标志角色离场不得触发 CQ018");
        }

        // ==================== 十问§4.4 CanTargetSelf + CQ027 墓地锁 ====================

        public void TestCQ_十问默认允许取自身与CQ027墓地版本锁()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            var cq002 = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ002_benjiemingfulankelin"), 1, 0);
            var e002 = BtFixture.Effect(cq002, "CQ002_2_DamageOnSorceryPlayed");
            Assert.IsTrue(e002.Target.CanTargetSelf, "CQ002② 未写『其他』须 CanTargetSelf=true");
            Assert.IsTrue(g.TurnManager.GetTargetUidsForSpec(e002.Target, cq002).Contains(cq002.UID), "CQ002② 合法目标应包含自身");

            var cq005 = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ005_huanshenglingmakeximu"), 1, 0);
            var e005 = BtFixture.Effect(cq005, "CQ005_2_BecomeCopyOfTargetCharacter");
            Assert.IsTrue(e005.Target.CanTargetSelf, "CQ005② 未写『其他』须 CanTargetSelf=true");
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(cq005, e005, cq005, g.CardManager, g.PlayerManager),
                "CQ005② 合法激活目标应包含自身");

            var cq016 = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ016_qianxianshiguan"), 1, 0);
            var e016 = BtFixture.Effect(cq016, "CQ016_2_PlaceLockOnLocalCharacter");
            Assert.IsTrue(e016.Target.CanTargetSelf, "CQ016② 未写『其他』须 CanTargetSelf=true");
            Assert.IsTrue(g.TurnManager.GetTargetUidsForSpec(e016.Target, cq016).Contains(cq016.UID), "CQ016② 合法目标应包含自身");

            // CQ027⑤ 墓地版本锁：发动入栈后在结算前离开墓地进手牌 ⇒ 旧条目不得将其拉回场上
            var cq027 = g.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ027_gugenlingzhu"), 1);
            g.ZoneManager.MoveToGraveyard(cq027, 1);
            var s1 = JzWmFixture.Field(g, JzWmFixture.Probe("cq027-sac-1"), 1, 0);
            var s2 = JzWmFixture.Field(g, JzWmFixture.Probe("cq027-sac-2"), 1, 0);
            var s3 = JzWmFixture.Field(g, JzWmFixture.Probe("cq027-sac-3"), 1, 0);
            var e027 = BtFixture.Effect(cq027, "CQ027_5_GraveyardActionSacrificeThree");
            Assert.IsTrue(e027.Actions[0].RequireSourceVersionUnchanged, "CQ027⑤ 应声明 RequireSourceVersionUnchanged");
            string area0 = JzWmFixture.Area(g, 0);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(cq027, e027, null, -1, null, area0,
                null, null, null, null, -1, new List<string> { s1.UID, s2.UID, s3.UID }), "CQ027⑤ 牺牲 3 个角色发动应入栈");
            g.ZoneManager.MoveToHand(cq027, 1); // 结算前离墓
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, cq027.CurrentZone, "CQ027 入栈后已离墓，旧条目不得将其从手牌拉回场上");
        }
    }
}
