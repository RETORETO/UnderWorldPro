using System.Collections.Generic;
using System.Linq;
using Cards.Effects.PlayerCards.BQ;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【BQ 零缺口就绪批（B1-READY）·2 张卡单元测试】
    /// 覆盖：`BQ022 合金指虎` 与 `BQ072 卢锡安博士`。
    /// 全部用例走真实生产触发/网关/结算路径，显式指定候选 uid（不依赖默认首项应答）。
    /// </summary>
    public class BqSecondBatchReadyTests : TestRunner
    {
        private static void RegisterBatchReady()
        {
            Cards.Effects.AllEffects.RegisterAll();
            BQ022_hejinzhihu_Effects.Register();
            BQ072_luxianboshi_Effects.Register();
        }

        private static GameInitializer NewGame(int areas = 3)
        {
            RegisterBatchReady();
            var g = new GameInitializer { DebugSeed = 20261206 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            for (int pid = 1; pid <= 2; pid++)
            {
                for (int i = 0; i < 8; i++)
                {
                    var t = JzWmFixture.Probe($"bq-ready-asset-{pid}-{i}");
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

        private static PlayerCardData LoadBq(string uid)
        {
            RegisterBatchReady();
            var t = ResourceLoader.Load<PlayerCardData>($"res://Cards/Data/PlayerCards/BQ/{uid}.tres");
            Assert.IsNotNull(t, $"应加载 BQ 卡模板：{uid}");
            CardEffectFactory.EnsureEffects(t);
            return t;
        }

        private static void ClearHandsAndDecks(GameInitializer g)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                foreach (var c in new List<CardInstance>(g.CardManager.GetHandCardsByOwner(pid)))
                    g.ZoneManager.MoveToGraveyard(c, pid);
                foreach (var c in new List<CardInstance>(g.TurnManager.GetDeckOf(pid)))
                {
                    g.TurnManager.RemoveCardFromDeckOf(pid, c);
                    g.ZoneManager.MoveToGraveyard(c, pid);
                }
            }
        }

        private static CardInstance PutOnDeckTop(GameInitializer g, int pid, PlayerCardData tmpl)
        {
            var c = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToDeckTop(c, pid, toTop: true);
            return c;
        }

        private static PlayerCardData MakeCharacterProbe(
            string uid,
            int cost = 2,
            CardColor color = CardColor.Brown,
            string subCardName = "",
            params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = uid,
                SubCardName = subCardName,
                Cost = cost,
                Defense = 3,
                CategoryFlag = CardCategory.Character,
                _effectsInjected = true,
            };
            t.Colors.Add(color);
            foreach (var s in subs) t.SubCategories.Add(s);
            return t;
        }

        private static PlayerCardData MakeAttachmentProbe(
            string uid,
            string subCardName = "",
            params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = uid,
                SubCardName = subCardName,
                Cost = 2,
                Defense = -1,
                CategoryFlag = CardCategory.Attachment,
                _effectsInjected = true,
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            t.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Area) };
            return t;
        }

        // ==================== 1. BQ022 合金指虎 ====================

        [Scenario("SCN-BQ022-LOCKED-HOST-BLADE-AND-BATTLE")]
        public void TestBQ022_结附人类或吸血鬼双通道黑刀战斗_拒绝其他子类别与动态转类放行()
        {
            var g = NewGame();
            var tmpl = LoadBq("BQ022_hejinzhihu");
            Assert.IsNotNull(tmpl.TargetRules, "BQ022 应声明结附目标规则");
            Assert.AreEqual(1, tmpl.TargetRules.Count, "BQ022 应使用单条 CurrentSubCategory(人类|吸血鬼) 规则");

            var knuckle = g.CardManager.CreateCardInstance(tmpl, 1);
            var allyHuman = JzWmFixture.Field(g, MakeCharacterProbe("bq022-ally-human", subs: new[] { "人类" }), 1, 0);
            var enemyVampire = JzWmFixture.Field(g, MakeCharacterProbe("bq022-enemy-vamp", subs: new[] { "吸血鬼" }), 2, 0);
            var beast = JzWmFixture.Field(g, MakeCharacterProbe("bq022-beast", subs: new[] { "野兽" }), 1, 0);

            // 目标合法性：敌我双方人类与吸血鬼均合法，其他子类别拒接
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(knuckle, allyHuman), "本方人类角色应为合法结附目标");
            Assert.IsTrue(TargetValidity.Check(knuckle, allyHuman, tmpl.TargetRules[0]).valid, "结算复检应放行人类角色");
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(knuckle, enemyVampire), "敌方吸血鬼角色应为合法结附目标（卡文未限本方）");
            Assert.IsTrue(TargetValidity.Check(knuckle, enemyVampire, tmpl.TargetRules[0]).valid, "结算复检应放行吸血鬼角色");
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(knuckle, beast), "非人类且非吸血鬼角色不得结附合金指虎");
            Assert.IsFalse(TargetValidity.Check(knuckle, beast, tmpl.TargetRules[0]).valid, "结算复检应拒接非人类/非吸血鬼角色");

            // 动态子类别授予：运行时获得吸血鬼类别后放行
            beast.Grant("SubCategory", "吸血鬼", 1);
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(knuckle, beast), "运行时获得吸血鬼子类别后应变为合法目标");
            Assert.IsTrue(TargetValidity.Check(knuckle, beast, tmpl.TargetRules[0]).valid, "结算复检应读当前子类别放行");

            // 结附到人类宿主 → 校验［黑刀］图标与战斗属性双通道
            int baseStr = allyHuman.CurrentStrength;
            g.ZoneManager.AttachAndRegister(knuckle, allyHuman, allyHuman.ZoneDetailId);

            Assert.AreEqual(1, IconCountRule.CountOnCard(allyHuman, "黑刀"), "宿主应获得［黑刀］图标通道");
            Assert.IsTrue(allyHuman.HasIcon("黑刀"), "宿主 HasIcon(黑刀) 应为 true");
            Assert.AreEqual(baseStr + 1, allyHuman.CurrentStrength, "宿主战斗属性应 +1");
            Assert.AreEqual(1, allyHuman.GetAttribute("战斗"), "宿主 GetAttribute(战斗) 应为 1");

            // 合金指虎离场 ⇒ 授予干净撤销
            g.ZoneManager.MoveToGraveyard(knuckle, 1);
            Assert.AreEqual(0, IconCountRule.CountOnCard(allyHuman, "黑刀"), "离场后宿主失去［黑刀］图标");
            Assert.AreEqual(baseStr, allyHuman.CurrentStrength, "离场后宿主战斗属性恢复");
            Assert.AreEqual(0, allyHuman.GetAttribute("战斗"), "离场后宿主战斗加成归 0");
        }

        [Scenario("SCN-BQ022-RECYCLE-FROM-ACTUAL-HOST-LEAVE")]
        public void TestBQ022_回收覆盖宿主死亡潜伏与离场回手_非宿主离场不触发()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            var tmpl = LoadBq("BQ022_hejinzhihu");
            Assert.AreEqual(0, tmpl.EffectDataList.Count(e => e != null && e.Timing == EffectTiming.OnCardDied),
                "C-S4 / A13 口径：回收只挂 OnCardLeft，不得重复挂 OnCardDied");

            var knuckle = g.CardManager.CreateCardInstance(tmpl, 1);
            var host1 = JzWmFixture.Field(g, MakeCharacterProbe("bq022-host1", subs: new[] { "人类" }), 1, 0);
            var bystander = JzWmFixture.Field(g, MakeCharacterProbe("bq022-bystander", subs: new[] { "人类" }), 1, 0);
            g.ZoneManager.AttachAndRegister(knuckle, host1, host1.ZoneDetailId);

            // 反例：非宿主角色死亡不触发回收
            Assert.IsTrue(g.CardManager.ResolveDeath(bystander, CardManager.DeathCause.Destroy));
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.AttachedZone, knuckle.CurrentZone, "非宿主死亡时合金指虎不得回手");

            // 路径 1：宿主死亡 ⇒ 回收移回拥有者手牌
            Assert.IsTrue(g.CardManager.ResolveDeath(host1, CardManager.DeathCause.Destroy));
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, knuckle.CurrentZone, "宿主死亡时回收应将合金指虎移回手牌");

            // 路径 2：宿主潜伏（正面翻面为暗藏者）⇒ 回收移回手牌
            var host2 = JzWmFixture.Field(g, MakeCharacterProbe("bq022-host2", subs: new[] { "吸血鬼" }), 1, 0);
            g.ZoneManager.AttachAndRegister(knuckle, host2, host2.ZoneDetailId);
            host2.SetCovert(true);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, knuckle.CurrentZone, "宿主潜伏翻背时回收应将合金指虎移回手牌");

            // 路径 3：宿主非死亡离场（回手）⇒ 回收移回手牌
            var host3 = JzWmFixture.Field(g, MakeCharacterProbe("bq022-host3", subs: new[] { "人类" }), 1, 0);
            g.ZoneManager.AttachAndRegister(knuckle, host3, host3.ZoneDetailId);
            g.ZoneManager.MoveToHand(host3, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, knuckle.CurrentZone, "宿主回手离场时回收应将合金指虎移回手牌");

            // 路径 4：宿主非死亡离场（回牌库底）⇒ 回收移回手牌
            var host4 = JzWmFixture.Field(g, MakeCharacterProbe("bq022-host4", subs: new[] { "吸血鬼" }), 1, 0);
            g.ZoneManager.AttachAndRegister(knuckle, host4, host4.ZoneDetailId);
            g.TurnManager.ReturnCardToDeck(host4, 1, toTop: false);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, knuckle.CurrentZone, "宿主回牌库离场时回收应将合金指虎移回手牌");
        }

        [Scenario("SCN-BQ-RECYCLE-LATENT-ACCEPT")]
        public void TestBQ022与BQ110_同一宿主被警车追捕潜伏_接受两项回收() => CheckLatentRecycle(accept: true);

        [Scenario("SCN-BQ-RECYCLE-LATENT-DECLINE")]
        public void TestBQ022与BQ110_同一宿主被警车追捕潜伏_放弃两项回收() => CheckLatentRecycle(accept: false);

        private static void CheckLatentRecycle(bool accept)
        {
            // C-S4 / A13：角色翻背是离场，两个回收都由其附属的操控者选择。
            var g = BtFixture.Game();
            var host = JzWmFixture.Field(g, JzWmFixture.Load("JC", "JC002_jushizhenkanhuren"), 2);
            var area = host.ZoneDetailId;
            var knuckle = BtFixture.Hand(g, "BQ022_hejinzhihu");
            var rifle = BtFixture.Hand(g, "BQ110_M16buqiang");
            foreach (var attachment in new[] { knuckle, rifle })
            {
                BtFixture.Action(g);
                Assert.IsTrue(g.TurnManager.PlayCard(1, attachment.UID, targetCardUid: host.UID));
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.AttachedZone, attachment.CurrentZone);
                Assert.AreEqual(host, attachment.AttachedTo);
            }
            Assert.AreEqual(2, IconCountRule.CountOnCard(host, "黑刀"), "翻面前两件装备均在授予宿主黑刀");

            var pursuit = BtFixture.Hand(g, "JC063_jingchezhuibu");
            var gateway = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
            BtFixture.Action(g);
            Assert.IsTrue(g.TurnManager.PlayCard(1, pursuit.UID, targetCardUid: host.UID, modeIndex: 0));
            BtFixture.AssertStacked(g, pursuit);
            Assert.AreEqual(0, gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder));
            JzWmFixture.Settle(g);

            Assert.IsTrue(host.IsCovert);
            Assert.AreEqual(CardZone.AreaZone, host.CurrentZone);
            Assert.AreEqual(area, host.ZoneDetailId);
            Assert.AreEqual(CardZone.Graveyard, pursuit.CurrentZone);
            Assert.AreEqual(1, gateway.PendingCount, "翻背必须产生一个仍在等待回包的回收排序请求");
            var request = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, request.RequestKind);
            Assert.AreEqual(1, request.PlayerId, "回收由两件装备的操控者选择");
            Assert.AreEqual(2, request.OptionUids.Count, "首个排序请求必须同时包含两项回收");
            int knuckleIndex = request.OptionUids.IndexOf(knuckle.UID);
            int rifleIndex = request.OptionUids.IndexOf(rifle.UID);
            Assert.IsTrue(knuckleIndex >= 0 && rifleIndex >= 0, "排序候选必须对应本次翻背宿主的两件装备");
            Assert.IsFalse(request.ForceChoice || request.OptionForced.Any(forced => forced), "两项回收都可放弃");
            Assert.IsTrue(g.TurnManager.IsAtomicLocked, "等待排序回包时保持原子锁");
            Assert.AreEqual(CardZone.Graveyard, knuckle.CurrentZone, "回包前合金指虎已依翻背规则入墓");
            Assert.AreEqual(CardZone.Graveyard, rifle.CurrentZone, "回包前 M16步枪已依翻背规则入墓");
            Assert.AreEqual(0, host.AttachedCards.Count);

            if (accept)
            {
                gateway.AnswerOrderAt(0, rifleIndex, knuckleIndex);
                Assert.AreEqual(2, g.StackManager.Entries.Count);
                Assert.AreEqual(knuckle.UID, g.StackManager.Top.SourceCardUid, "指定步枪先入栈，指虎从栈顶先回手");
                JzWmFixture.Invoke(g, "ResolveStackTop");
                Assert.AreEqual(CardZone.Hand, knuckle.CurrentZone);
                Assert.AreEqual(CardZone.Graveyard, rifle.CurrentZone);
                JzWmFixture.Settle(g);
            }
            else
            {
                gateway.CancelAt(0);
            }

            var expectedZone = accept ? CardZone.Hand : CardZone.Graveyard;
            foreach (var attachment in new[] { knuckle, rifle })
            {
                Assert.AreEqual(expectedZone, attachment.CurrentZone);
                Assert.AreEqual(1, g.ZoneManager.GetZoneCards(expectedZone, 1).Count(c => c == attachment));
                Assert.IsNull(attachment.AttachedTo);
            }
            Assert.AreEqual(0, IconCountRule.CountOnCard(host, "黑刀"), "脱落的装备不再授予宿主黑刀");
            Assert.AreEqual(0, gateway.PendingCount);
            Assert.AreEqual(1, gateway.CountOf(ChoiceRequest.Kind.SelectTriggerOrder), "同一次潜伏只派发一批触发");
            Assert.IsTrue(g.StackManager.IsEmpty);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-CQ038-REAL-HOST-LATENT")]
        public void TestCQ038_同型离场触发在真实宿主潜伏后回手并抓牌()
        {
            var g = BtFixture.Game();
            var host = JzWmFixture.Field(g, JzWmFixture.Load("JC", "JC002_jushizhenkanhuren"), 2);
            JzWmFixture.Asset(g, 1, CardColor.Brown, MagicDomain.Divine);
            var sword = BtFixture.Hand(g, "CQ038_tianzhicongyun");
            BtFixture.Action(g);
            Assert.IsTrue(g.TurnManager.PlayCard(1, sword.UID, targetCardUid: host.UID));
            JzWmFixture.Settle(g);
            Assert.AreEqual(host, sword.AttachedTo);
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);

            var pursuit = BtFixture.Hand(g, "JC063_jingchezhuibu");
            BtFixture.Action(g);
            Assert.IsTrue(g.TurnManager.PlayCard(1, pursuit.UID, targetCardUid: host.UID, modeIndex: 0));
            int handBefore = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.IsTrue(host.IsCovert);
            Assert.AreEqual(CardZone.Graveyard, sword.CurrentZone);
            Assert.AreEqual("CQ038_3_BounceOnHostLeave", g.StackManager.Top?.EffectDataEffect?.EffectId);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, sword.CurrentZone);
            Assert.AreEqual(handBefore + 2, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "先回手，再因本方秘社有【隐秘】抓一张");
        }

        // ==================== 2. BQ072 卢锡安博士 ====================

        [Scenario("SCN-BQ072-ENTER-DUEL-COLOR-BONUS")]
        public void TestBQ072_进场隐秘对抗本方白牌与黑牌加二_他色及敌方不加二()
        {
            // 场景 A：P1 展示【白】1 费（1+2=3） vs P2 展示【红】2 费（2）⇒ P1 胜
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);

                var p1Dummy = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-a-p1-dummy", cost: 0, color: CardColor.Brown), 1);
                var p1White = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-a-p1-white", cost: 1, color: CardColor.White), 1);
                var p2Dummy = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-a-p2-dummy", cost: 0, color: CardColor.Brown), 2);
                var p2Red = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-a-p2-red", cost: 2, color: CardColor.Red), 2);
                g.ZoneManager.MoveToHand(p1Dummy, 1);
                g.ZoneManager.MoveToHand(p1White, 1);
                g.ZoneManager.MoveToHand(p2Dummy, 2);
                g.ZoneManager.MoveToHand(p2Red, 2);

                JzWmFixture.Field(g, LoadBq("BQ072_luxianboshi"), 1, 0);
                JzWmFixture.Settle(g);

                var req1 = gw.PendingRequestAt(0);
                Assert.IsNotNull(req1, "应先向 P1 弹出 SelectHandCard 选展示牌");
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, req1.RequestKind);
                Assert.AreEqual(1, req1.PlayerId);
                gw.AnswerAt(0, p1White.UID); // 显式选第二张（非首候选）

                var req2 = gw.PendingRequestAt(0);
                Assert.IsNotNull(req2, "应随后向 P2 弹出 SelectHandCard 选展示牌");
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, req2.RequestKind);
                Assert.AreEqual(2, req2.PlayerId);
                gw.AnswerAt(0, p2Red.UID); // 显式选第二张（非首候选）

                var reward = gw.PendingRequestAt(0);
                Assert.IsNotNull(reward, "P1 白牌 1+2=3 > P2 红牌 2，应向 P1 弹出胜者奖励 ForceChoice");
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward.RequestKind);
                Assert.AreEqual(1, reward.PlayerId);
                gw.AnswerAt(0, SecretDuelRule.OwnSecretOption);

                Assert.AreEqual(0, gw.PendingCount, "对抗结束后不应残留待答窗口");
                Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret), "P1 获胜应得 1 枚【隐秘】");
                Assert.IsTrue(g.EffectEngine.HasWonSecretDuelThisTurn(1), "应记录 P1 本回合曾赢得隐秘对抗");
            }

            // 场景 B：P1 展示【黑】1 费（1+2=3） vs P2 展示【蓝】2 费（2）⇒ P1 胜
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);

                var p1Dummy = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-b-p1-dummy", cost: 0, color: CardColor.Brown), 1);
                var p1Black = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-b-p1-black", cost: 1, color: CardColor.Black), 1);
                var p2Dummy = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-b-p2-dummy", cost: 0, color: CardColor.Brown), 2);
                var p2Blue = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-b-p2-blue", cost: 2, color: CardColor.Blue), 2);
                g.ZoneManager.MoveToHand(p1Dummy, 1);
                g.ZoneManager.MoveToHand(p1Black, 1);
                g.ZoneManager.MoveToHand(p2Dummy, 2);
                g.ZoneManager.MoveToHand(p2Blue, 2);

                JzWmFixture.Field(g, LoadBq("BQ072_luxianboshi"), 1, 0);
                JzWmFixture.Settle(g);

                gw.AnswerAt(0, p1Black.UID);
                gw.AnswerAt(0, p2Blue.UID);
                var reward = gw.PendingRequestAt(0);
                Assert.IsNotNull(reward, "P1 黑牌 1+2=3 > P2 蓝牌 2，应由 P1 获胜");
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward.RequestKind);
                Assert.AreEqual(1, reward.PlayerId);
                gw.AnswerAt(0, SecretDuelRule.OwnSecretOption);

                Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret), "P1 展示黑牌加二胜出应得【隐秘】");
                Assert.IsTrue(g.EffectEngine.HasWonSecretDuelThisTurn(1), "P1 本回合获胜历史应为 true");
            }

            // 场景 C（反例）：P1 展示非白/非黑的【红】2 费（+0 => 2）vs P2 展示【白】2 费（敌方 +0 => 2）⇒ 平手
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);

                var p1Dummy = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-c-p1-dummy", cost: 0, color: CardColor.Brown), 1);
                var p1Red = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-c-p1-red", cost: 2, color: CardColor.Red), 1);
                var p2Dummy = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-c-p2-dummy", cost: 0, color: CardColor.Brown), 2);
                var p2White = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-c-p2-white", cost: 2, color: CardColor.White), 2);
                g.ZoneManager.MoveToHand(p1Dummy, 1);
                g.ZoneManager.MoveToHand(p1Red, 1);
                g.ZoneManager.MoveToHand(p2Dummy, 2);
                g.ZoneManager.MoveToHand(p2White, 2);

                JzWmFixture.Field(g, LoadBq("BQ072_luxianboshi"), 1, 0);
                JzWmFixture.Settle(g);

                gw.AnswerAt(0, p1Red.UID);
                gw.AnswerAt(0, p2White.UID);

                Assert.AreEqual(0, gw.PendingCount, "P1 红牌不加二、敌方白牌亦不加二，2 vs 2 平手不得弹出胜者奖励窗");
                Assert.AreEqual(0, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret));
                Assert.AreEqual(0, CouncilMarks.CountFor(g.ZoneManager, 2, CouncilMarks.Secret));
                Assert.IsFalse(g.EffectEngine.HasWonSecretDuelThisTurn(1), "平手不得记录 P1 赢得隐秘对抗");
                Assert.IsFalse(g.EffectEngine.HasWonSecretDuelThisTurn(2), "平手不得记录 P2 赢得隐秘对抗");
            }

            foreach (var color in new[] { CardColor.White, CardColor.Black })
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);
                var own = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-own", cost: 1, color: color), 1);
                var enemy = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-enemy", cost: 3, color: color), 2);
                g.ZoneManager.MoveToHand(own, 1);
                g.ZoneManager.MoveToHand(enemy, 2);
                JzWmFixture.Field(g, LoadBq("BQ072_luxianboshi"), 1);
                JzWmFixture.Settle(g);
                Assert.AreEqual(0, gw.PendingCount, $"本方 {color} 牌只加 2，1+2 与敌方同色 3 费牌平手");
                Assert.AreEqual(CardZone.Deck, own.CurrentZone, "平手对抗已完成，两张展示牌均回各自牌库");
                Assert.AreEqual(CardZone.Deck, enemy.CurrentZone);
                Assert.IsFalse(g.EffectEngine.HasWonSecretDuelThisTurn(1) || g.EffectEngine.HasWonSecretDuelThisTurn(2));
            }
        }

        [Scenario("SCN-BQ072-END-SEARCH-ATTACH-SHUFFLE")]
        public void TestBQ072_结束步骤赢得隐秘对抗从顶五搜研究或圣甲虫产业附属结附本地区并洗牌()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);
            string area0 = JzWmFixture.Area(g, 0);

            // 通过 BQ072 进场隐秘对抗让 P1 本回合真实赢得一次隐秘对抗
            var p1Dummy = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-end-p1-d", cost: 0, color: CardColor.Brown), 1);
            var p1White = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-end-p1-w", cost: 2, color: CardColor.White), 1);
            var p2Dummy = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-end-p2-d", cost: 0, color: CardColor.Brown), 2);
            var p2Low = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-end-p2-l", cost: 1, color: CardColor.Red), 2);
            g.ZoneManager.MoveToHand(p1Dummy, 1);
            g.ZoneManager.MoveToHand(p1White, 1);
            g.ZoneManager.MoveToHand(p2Dummy, 2);
            g.ZoneManager.MoveToHand(p2Low, 2);

            var doctor = JzWmFixture.Field(g, LoadBq("BQ072_luxianboshi"), 1, 0);
            JzWmFixture.Settle(g);
            gw.AnswerAt(0, p1White.UID);
            gw.AnswerAt(0, p2Low.UID);
            gw.AnswerAt(0, SecretDuelRule.OwnSecretOption);
            Assert.IsTrue(g.EffectEngine.HasWonSecretDuelThisTurn(1), "前置：P1 本回合已赢得隐秘对抗");

            // 清空牌库后精确摆 6 张牌（栈顶顺序：第 1~5 张在顶五内，第 6 张在顶五外）
            ClearHandsAndDecks(g);
            var outOfTop5 = PutOnDeckTop(g, 1, LoadBq("BQ091_feiqishourongsuo"));
            var plainAtt = PutOnDeckTop(g, 1, LoadBq("BQ022_hejinzhihu"));
            var researchChar = PutOnDeckTop(g, 1, MakeCharacterProbe("bq072-char-4th-research", subs: new[] { "研究" }));
            var scarabChar = PutOnDeckTop(g, 1, MakeCharacterProbe("bq072-char-3rd-scarab", subCardName: "圣甲虫产业", subs: new[] { "人类" }));
            // 现有圣甲虫产业附属也属于研究，单条件探针验证独立的副名分支。
            var scarabOnlyAtt = PutOnDeckTop(g, 1, MakeAttachmentProbe("bq072-att-2nd-scarab", subCardName: "圣甲虫产业", subs: new[] { "设施" }));
            var researchOnlyAtt = PutOnDeckTop(g, 1, JzWmFixture.Load("BH", "BH045_zousichuan"));
            g.DeckManager.Initialize(g.CardManager, new WmFeedbackD5Tests.FixedShuffleRng());

            // 进入结束步骤，触发 BQ072②
            g.TurnManager.EnterPhase(TurnManager.TurnPhase.EndCleanup);
            JzWmFixture.Settle(g);

            Assert.AreEqual(1, gw.PendingCount, "赢得隐秘对抗后，结束步骤应弹出 SelectDeckCard 检索窗");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind);
            Assert.AreEqual(1, req.PlayerId);

            // 校验 OR 筛选与顶 5 边界：仅命中「研究附属」与「圣甲虫产业附属」两张
            Assert.AreEqual(2, req.OptionUids.Count, "顶 5 中应恰有 2 张合法候选（研究附属 OR 圣甲虫产业附属）");
            Assert.IsTrue(req.OptionUids.Contains(researchOnlyAtt.UID), "顶 5 中的纯研究附属应在候选内");
            Assert.IsTrue(req.OptionUids.Contains(scarabOnlyAtt.UID), "顶 5 中的纯圣甲虫产业附属（非研究）应在候选内");
            Assert.IsFalse(req.OptionUids.Contains(scarabChar.UID), "副名为圣甲虫产业的【角色牌】不得命中附属 OR 筛选");
            Assert.IsFalse(req.OptionUids.Contains(researchChar.UID), "子类别为研究的【角色牌】不得命中附属 OR 筛选");
            Assert.IsFalse(req.OptionUids.Contains(plainAtt.UID), "非研究且非圣甲虫产业的普通附属不得命中");
            Assert.IsFalse(req.OptionUids.Contains(outOfTop5.UID), "第 6 张（顶 5 之外）的研究附属不得进入候选");
            Assert.IsTrue(g.TurnManager.GetDeckOf(1).SequenceEqual(new[]
                { researchOnlyAtt, scarabOnlyAtt, scarabChar, researchChar, plainAtt, outOfTop5 }), "选择挂起时牌库仍未洗牌");

            // 显式选择第二项（圣甲虫产业附属，非首候选验证）
            gw.AnswerAt(0, scarabOnlyAtt.UID);
            JzWmFixture.Settle(g);

            Assert.AreEqual(0, gw.PendingCount, "选择完成后应直接结附本地区，无需额外选宿主窗");
            Assert.AreEqual(CardZone.AttachedZone, scarabOnlyAtt.CurrentZone, "所选附属应放置进场进入附属区");
            Assert.IsTrue(scarabOnlyAtt.IsAttached, "所选附属应处于结附状态");
            Assert.IsNull(scarabOnlyAtt.AttachedTo, "结附于地区时 AttachedTo 应为 null");
            Assert.AreEqual(area0, scarabOnlyAtt.ZoneDetailId, "所选附属应直接结附于卢锡安博士所在本地区");
            Assert.IsTrue(g.TurnManager.GetDeckOf(1).SequenceEqual(new[]
                { outOfTop5, plainAtt, researchChar, scarabChar, researchOnlyAtt }), "所选牌移出后，其余整副牌库按注入的洗牌源逆序一次");
            Assert.AreEqual(CardZone.Deck, researchOnlyAtt.CurrentZone, "未选中的研究附属应洗回牌库");
            Assert.AreEqual(CardZone.Deck, outOfTop5.CurrentZone, "顶 5 之外的牌应留在牌库");
            Assert.AreEqual(CardZone.AreaZone, doctor.CurrentZone, "卢锡安博士仍在场上");
        }

        [Scenario("SCN-BQ072-END-SEARCH-GATES-AND-NO-MATCH")]
        public void TestBQ072_未赢对抗或对手赢对抗时不触发_顶五无匹配时洗牌不报错()
        {
            // 反例 1：本回合未进行过隐秘对抗 ⇒ 结束步骤不触发
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);

                // 手牌/牌库皆空时进场，隐秘对抗按规则跳过不发生
                JzWmFixture.Field(g, LoadBq("BQ072_luxianboshi"), 1, 0);
                JzWmFixture.Settle(g);
                Assert.IsFalse(g.EffectEngine.HasWonSecretDuelThisTurn(1), "未发生对抗时不应记录获胜");

                var researchAtt = PutOnDeckTop(g, 1, MakeAttachmentProbe("bq072-neg1-res", subs: new[] { "研究" }));
                g.TurnManager.EnterPhase(TurnManager.TurnPhase.EndCleanup);
                JzWmFixture.Settle(g);

                Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectDeckCard), "未赢得隐秘对抗时不得触发结束步骤检索");
                Assert.AreEqual(CardZone.Deck, researchAtt.CurrentZone, "研究附属应留在牌库不被结附");
            }

            // 反例 2：对手（P2）赢得隐秘对抗（P1 落败）⇒ P1 的卢锡安博士结束步骤不触发
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);

                var p1Dummy = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-neg2-p1-d", cost: 0, color: CardColor.Brown), 1);
                var p1Weak = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-neg2-p1-r", cost: 1, color: CardColor.Red), 1);
                var p2Dummy = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-neg2-p2-d", cost: 0, color: CardColor.Brown), 2);
                var p2Strong = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-neg2-p2-s", cost: 5, color: CardColor.Red), 2);
                g.ZoneManager.MoveToHand(p1Dummy, 1);
                g.ZoneManager.MoveToHand(p1Weak, 1);
                g.ZoneManager.MoveToHand(p2Dummy, 2);
                g.ZoneManager.MoveToHand(p2Strong, 2);

                JzWmFixture.Field(g, LoadBq("BQ072_luxianboshi"), 1, 0);
                JzWmFixture.Settle(g);
                gw.AnswerAt(0, p1Weak.UID);
                gw.AnswerAt(0, p2Strong.UID);
                var reward = gw.PendingRequestAt(0);
                Assert.IsNotNull(reward);
                Assert.AreEqual(2, reward.PlayerId, "前置：P2 赢得本次对抗");
                gw.AnswerAt(0, SecretDuelRule.OwnSecretOption);

                Assert.IsFalse(g.EffectEngine.HasWonSecretDuelThisTurn(1), "P1 未赢得对抗");
                Assert.IsTrue(g.EffectEngine.HasWonSecretDuelThisTurn(2), "P2 赢得对抗");

                var scarabAtt = PutOnDeckTop(g, 1, MakeAttachmentProbe("bq072-neg2-scarab", subCardName: "圣甲虫产业"));
                g.TurnManager.EnterPhase(TurnManager.TurnPhase.EndCleanup);
                JzWmFixture.Settle(g);

                Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectDeckCard), "对手赢得对抗时不得触发本方卢锡安博士结束步骤检索");
                Assert.AreEqual(CardZone.Deck, scarabAtt.CurrentZone, "圣甲虫产业附属应留在牌库");
            }

            // 边界：P1 赢得对抗，但顶 5 中无合法附属（唯一研究附属位于第 6 张）⇒ 不开窗、其余洗牌、牌库数量不变
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);

                var p1Dummy = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-neg3-p1-d", cost: 0, color: CardColor.Brown), 1);
                var p1White = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-neg3-p1-w", cost: 2, color: CardColor.White), 1);
                var p2Dummy = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-neg3-p2-d", cost: 0, color: CardColor.Brown), 2);
                var p2Low = g.CardManager.CreateCardInstance(MakeCharacterProbe("bq072-neg3-p2-l", cost: 1, color: CardColor.Red), 2);
                g.ZoneManager.MoveToHand(p1Dummy, 1);
                g.ZoneManager.MoveToHand(p1White, 1);
                g.ZoneManager.MoveToHand(p2Dummy, 2);
                g.ZoneManager.MoveToHand(p2Low, 2);

                JzWmFixture.Field(g, LoadBq("BQ072_luxianboshi"), 1, 0);
                JzWmFixture.Settle(g);
                gw.AnswerAt(0, p1White.UID);
                gw.AnswerAt(0, p2Low.UID);
                gw.AnswerAt(0, SecretDuelRule.OwnSecretOption);

                ClearHandsAndDecks(g);
                var sixthResearch = PutOnDeckTop(g, 1, MakeAttachmentProbe("bq072-neg3-6th-res", subs: new[] { "研究" }));
                for (int i = 0; i < 5; i++)
                    PutOnDeckTop(g, 1, MakeCharacterProbe($"bq072-neg3-miss-{i}", subs: new[] { "研究" }));
                var expected = g.TurnManager.GetDeckOf(1).AsEnumerable().Reverse().ToArray();
                g.DeckManager.Initialize(g.CardManager, new WmFeedbackD5Tests.FixedShuffleRng());

                g.TurnManager.EnterPhase(TurnManager.TurnPhase.EndCleanup);
                JzWmFixture.Settle(g);

                Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectDeckCard), "顶 5 无合法附属时不得弹出 SelectDeckCard");
                Assert.AreEqual(CardZone.Deck, sixthResearch.CurrentZone, "第 6 张研究附属不得被检出结附");
                Assert.IsTrue(g.TurnManager.GetDeckOf(1).SequenceEqual(expected), "无匹配时原有 6 张牌照样洗牌一次");
            }
        }
    }
}
