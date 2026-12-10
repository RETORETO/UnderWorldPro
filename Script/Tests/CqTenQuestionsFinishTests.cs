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
    ///  · 十问§4.4 `CanTargetSelf`（CQ002②/CQ005②/CQ015 授予能力/CQ016②）与 CQ027 墓地行动版本锁。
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

        [Scenario("SCN-CQ005-REAL-CHARACTER-AND-SELF")]
        public void TestCQ005_可付费选择自己及复制真实敌方角色并保留自身名称能力()
        {
            const string copyEffectId = "CQ005_2_BecomeCopyOfTargetCharacter";
            var g = NewGame();
            var sourceTemplate = JzWmFixture.Load("CQ", "CQ005_huanshenglingmakeximu");
            var targetTemplate = JzWmFixture.Load("CQ", "CQ006_maibunvwang");
            var source = JzWmFixture.Field(g, sourceTemplate, 1, 0);
            var target = JzWmFixture.Field(g, targetTemplate, 2, 1);
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            foreach (var chosen in new[] { source, target, source })
            {
                int manaBefore = g.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(g.PlayerActionService.TryBeginActivationChoiceOnline(1, source.UID, copyEffectId, null, -1),
                    "目标选择应走服务端能力发动入口");
                Assert.AreEqual(1, gw.PendingCount, "等待玩家选目标");
                var request = gw.PendingRequestAt(0);
                Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTarget, request.RequestKind);
                Assert.AreEqual(source.UID, request.SourceUid);
                Assert.IsTrue(request.OptionUids.Contains(source.UID), "卡文未排除自身，马克西姆应是候选");
                Assert.IsTrue(request.OptionUids.Contains(target.UID), "异地区敌方正面角色应是候选");
                Assert.AreEqual(manaBefore, g.PlayerManager.GetAvailableMana(1), "选目标前尚未付费");

                gw.AnswerAt(0, chosen.UID);
                Assert.AreEqual(manaBefore - 2, g.PlayerManager.GetAvailableMana(1), "合法选中后支付行动2");
                Assert.AreEqual(chosen.UID, g.StackManager.Top?.TargetCardUid, "入栈锁定玩家实际选中的目标");
                JzWmFixture.Settle(g);
                Assert.AreEqual(0, gw.PendingCount);
                Assert.AreEqual(sourceTemplate.CardName, source.EffectiveCardName);
                Assert.AreEqual(sourceTemplate.UniqueField, source.PlayerTemplate.UniqueField);
                Assert.AreEqual(sourceTemplate.UID, source.PlayerTemplate.UID);
                Assert.AreEqual(1, source.EffectiveEffects.Count(e => e?.EffectId == copyEffectId), "仅保留一次原复制能力");
            }

            Assert.AreEqual(targetTemplate.UID, source.CopySourceTemplateUid, "复制麦布女王后再选择自己，仍保留复制前的来源身份");
            var opponentView = g.BuildSnapshotFor(2);
            var projected = opponentView.Zones.Single(card => card.Uid == source.UID);
            Assert.AreEqual(targetTemplate.UID, projected.CopySourceTemplateUid, "对手仍能重建正确的有效复制面");
            Assert.AreEqual(targetTemplate.Defense, source.CurrentDefense, "即时重算复制后的防御值");
            Assert.IsTrue(source.EffectiveEffects.Any(e => e?.EffectId == "CQ006_3_AuraBlackEyeToSprites"),
                "复制实卡的能力后仍保留马克西姆原能力");
            Assert.IsFalse(sourceTemplate.EffectDataList.Any(e => e?.EffectId == "CQ006_3_AuraBlackEyeToSprites"),
                "复制只改变实例");

            using var client = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 2,
                ownsCardManager: true);
            client.ApplySnapshot(opponentView);
            var remote = client.ClientCardManager.GetInstance(source.UID);
            Assert.IsNotNull(remote, "对手客户端须重建实际卡片");
            Assert.AreEqual(source.EffectiveCardName, remote.EffectiveCardName);
            Assert.AreEqual(source.CurrentDefense, remote.CurrentDefense);
            Assert.IsTrue(remote.EffectiveEffects.Any(e => e?.EffectId == "CQ006_3_AuraBlackEyeToSprites"),
                "对手重建仍包含麦布女王的有效能力");
            Assert.AreEqual(1, remote.EffectiveEffects.Count(e => e?.EffectId == copyEffectId));
        }

        [Scenario("SCN-CQ005-COPY-PRINTED-MAXIME")]
        public void TestCQ005_选择已复制的另一张马克西姆仍读印刷模板()
        {
            const string copyEffectId = "CQ005_2_BecomeCopyOfTargetCharacter";
            const string copiedAura = "CQ006_3_AuraBlackEyeToSprites";
            var g = NewGame();
            var maxime = JzWmFixture.Load("CQ", "CQ005_huanshenglingmakeximu");
            var queen = JzWmFixture.Load("CQ", "CQ006_maibunvwang");
            var source = JzWmFixture.Field(g, maxime, 1, 0);
            var other = JzWmFixture.Field(g, maxime, 2, 1);
            var queenCard = JzWmFixture.Field(g, queen, 1, 0);
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            g.TurnManager.PriorityPlayerId = 2;
            Copy(other, queenCard);
            Assert.AreEqual(queen.UID, other.CopySourceTemplateUid, "另一张马克西姆已复制麦布女王");
            Assert.IsTrue(other.EffectiveEffects.Any(e => e?.EffectId == copiedAura), "另一张马克西姆当前具有复制得到的效果");

            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            Copy(source, other);
            Assert.AreEqual(maxime.Defense, source.CurrentDefense, "应得到马克西姆的印刷防御力");
            Assert.AreEqual(maxime.SecretValue, source.PlayerTemplate.SecretValue, "应得到马克西姆的印刷隐秘值");
            Assert.IsFalse(source.EffectiveEffects.Any(e => e?.EffectId == copiedAura), "不继承另一实例复制来的能力");
            Assert.AreEqual(1, source.EffectiveEffects.Count(e => e?.EffectId == copyEffectId), "保持一条复制能力");
            Assert.AreEqual(queen.UID, other.CopySourceTemplateUid, "目标实例保持已复制的样子");

            void Copy(CardInstance from, CardInstance to)
            {
                Assert.IsTrue(g.PlayerActionService.TryBeginActivationChoiceOnline(from.ControllerId, from.UID, copyEffectId, null, -1));
                Assert.AreEqual(1, gw.PendingCount);
                Assert.IsTrue(gw.PendingRequestAt(0).OptionUids.Contains(to.UID));
                gw.AnswerAt(0, to.UID);
                Assert.AreEqual(to.UID, g.StackManager.Top?.TargetCardUid);
                JzWmFixture.Settle(g);
                Assert.AreEqual(0, gw.PendingCount);
            }
        }

        // ==================== CQ-F02：CQ026 批次触发 ====================

        private static CardInstance StartCq026FromRealMill(GameInitializer g, PendingGateway gw, PlayerCardData character)
        {
            var millTemplate = JzWmFixture.Load("WM", "WM061_tuguitu");
            var nextCard = PutOnDeckTop(g, 1, millTemplate);
            var milled = new List<CardInstance>();
            for (int i = 0; i < 3; i++) milled.Add(PutOnDeckTop(g, 1, character));
            for (int i = 0; i < 2; i++) milled.Add(PutOnDeckTop(g, 1, millTemplate));
            for (int i = 0; i < 5; i++) PutOnDeckTop(g, 2, character);

            var spell = g.CardManager.CreateCardInstance(millTemplate, 1);
            g.ZoneManager.MoveToHand(spell, 1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, spell.UID), "从手牌打出实卡土归土");
            Assert.AreEqual(0, gw.PendingCount, "事务结算前没有牌库入墓触发");
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.IsTrue(milled.All(c => c.CurrentZone == CardZone.Graveyard), "土归土实际将预定本方顶牌置墓");
            Assert.AreEqual(CardZone.Deck, nextCard.CurrentZone, "预定抓牌在磨牌之后仍留在牌库");

            Assert.AreEqual(1, gw.PendingCount, "两个牌库都置墓，只请求一次本方的触发排序");
            var order = gw.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder, order.RequestKind);
            Assert.AreEqual(1, order.PlayerId);
            Assert.AreEqual(1, order.OptionUids.Count, "同批三张角色只收集一次，敌方批次不触发");
            Assert.IsFalse(order.ForceChoice, "莉芮尔③是可选触发");
            return nextCard;
        }

        private static void ClearCq026Hand(GameInitializer g)
        {
            foreach (var card in g.ZoneManager.GetZoneCards(CardZone.Hand, 1).ToList())
                g.ZoneManager.MoveToGraveyard(card, 1);
        }

        private static void AcceptCq026Trigger(GameInitializer g, PendingGateway gw, CardInstance liriel)
        {
            gw.AnswerOrderAt(0, 0);
            Assert.AreEqual(liriel.UID, g.StackManager.Top?.SourceCardUid, "选择接受后应将莉芮尔的触发入栈");
            Assert.AreEqual("CQ026_3_DiscardThenDrawOnDeckCharToGrave", g.StackManager.Top?.EffectDataEffect?.EffectId);
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(0, gw.CountOf(Script.Net.ChoiceRequest.Kind.ForceChoice), "排序后不再确认是否要弃牌");
        }

        [Scenario("SCN-CQ026-REAL-MILL-DISCARD")]
        public void TestCQ026_实卡磨牌批次触发_完成所选弃牌之后才抓牌()
        {
            var g = NewGame();
            ClearCq026Hand(g);
            var liriel = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ026_mutianshiliruier"));
            var character = JzWmFixture.Load("CQ", "CQ006_maibunvwang");
            var keep = g.CardManager.CreateCardInstance(character, 1);
            var discard = g.CardManager.CreateCardInstance(character, 1);
            g.ZoneManager.MoveToHand(keep, 1);
            g.ZoneManager.MoveToHand(discard, 1);
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
            var nextCard = StartCq026FromRealMill(g, gw, character);
            AcceptCq026Trigger(g, gw, liriel);

            Assert.AreEqual(1, gw.PendingCount, "选弃牌期间结算挂起");
            var handChoice = gw.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, handChoice.RequestKind);
            Assert.IsFalse(handChoice.ForceChoice, "同一选牌窗可直接放弃弃牌");
            Assert.AreEqual(2, handChoice.OptionUids.Count);
            Assert.IsTrue(handChoice.OptionUids.Contains(keep.UID) && handChoice.OptionUids.Contains(discard.UID));
            Assert.AreNotEqual(discard.UID, handChoice.OptionUids[0], "明确选择非首候选");
            Assert.AreEqual(CardZone.Hand, discard.CurrentZone, "回包前尚未弃牌");
            Assert.AreEqual(CardZone.Deck, nextCard.CurrentZone, "回包前也没有抓牌");

            CardZone? discardZoneWhenDrawn = null;
            g.ZoneManager.OnPostMove += (card, zone, _, _) =>
            {
                if (card == nextCard && zone == CardZone.Hand) discardZoneWhenDrawn = discard.CurrentZone;
            };
            gw.AnswerAt(0, discard.UID);
            Assert.AreEqual(CardZone.Graveyard, discard.CurrentZone);
            Assert.AreEqual(CardZone.Hand, keep.CurrentZone);
            Assert.AreEqual(CardZone.Hand, nextCard.CurrentZone, "弃牌成功后抓预定的库顶牌");
            Assert.AreEqual<CardZone?>(CardZone.Graveyard, discardZoneWhenDrawn, "抓牌时所选手牌已弃入墓地");
            Assert.AreEqual(2, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "仅弃一张、抓一张");
            Assert.AreEqual(0, gw.PendingCount);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked, "完成后释放结算锁");
        }

        [Scenario("SCN-CQ026-EMPTY-OR-DECLINED")]
        public void TestCQ026_真实磨牌后放弃触发_取消弃牌_空手均不抓()
        {
            foreach (var (handSize, abandonTrigger) in new[] { (1, true), (1, false), (0, false) })
            {
                var g = NewGame();
                ClearCq026Hand(g);
                var liriel = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ026_mutianshiliruier"));
                var character = JzWmFixture.Load("CQ", "CQ006_maibunvwang");
                for (int i = 0; i < handSize; i++)
                    g.ZoneManager.MoveToHand(g.CardManager.CreateCardInstance(character, 1), 1);
                var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
                var nextCard = StartCq026FromRealMill(g, gw, character);

                if (abandonTrigger)
                    gw.CancelAt(0);
                else
                {
                    AcceptCq026Trigger(g, gw, liriel);
                    if (handSize == 1)
                    {
                        Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0)?.RequestKind);
                        Assert.IsFalse(gw.PendingRequestAt(0).ForceChoice);
                        gw.CancelAt(0);
                    }
                    else
                        Assert.AreEqual(0, gw.CountOf(Script.Net.ChoiceRequest.Kind.SelectHandCard), "空手不询问弃哪张牌");
                }

                Assert.AreEqual(CardZone.Deck, nextCard.CurrentZone, "实际未弃牌时不得抓牌");
                Assert.AreEqual(handSize, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count);
                Assert.AreEqual(0, gw.PendingCount);
                Assert.IsTrue(g.StackManager.IsEmpty);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked, "结束后释放结算锁");
            }
        }

        [Scenario("SCN-CQ026-STALE-DISCARD-DOES-NOT-DRAW")]
        public void TestCQ026_手牌回包身份失效则不弃不抓()
        {
            var g = NewGame();
            ClearCq026Hand(g);
            var liriel = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ026_mutianshiliruier"));
            var character = JzWmFixture.Load("CQ", "CQ006_maibunvwang");
            var selected = g.CardManager.CreateCardInstance(character, 1);
            g.ZoneManager.MoveToHand(selected, 1);
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
            var nextCard = StartCq026FromRealMill(g, gw, character);
            AcceptCq026Trigger(g, gw, liriel);
            Assert.AreEqual(selected.UID, gw.PendingRequestAt(0)?.OptionUids.Single());
            int version = selected.VersionId;
            g.ZoneManager.MoveToGraveyard(selected, 1);
            g.ZoneManager.MoveToHand(selected, 1);
            Assert.AreNotEqual(version, selected.VersionId, "夹具：原候选已经变版并重新回手");

            gw.AnswerAt(0, selected.UID);
            Assert.AreEqual(CardZone.Hand, selected.CurrentZone, "过期选择不能弃置新身份的手牌");
            Assert.AreEqual(CardZone.Deck, nextCard.CurrentZone, "弃牌未执行不得抓牌");
            Assert.AreEqual(0, gw.PendingCount);
            Assert.IsFalse(g.TurnManager.IsAtomicLocked);
        }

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

            // 直接在可选弃牌窗中选末候选 handB。
            Assert.AreEqual(1, gw.PendingCount, "应直接挂起选牌窗");
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0).RequestKind);
            Assert.IsFalse(gw.PendingRequestAt(0).ForceChoice);
            gw.AnswerLast();

            Assert.AreEqual(CardZone.Graveyard, handB.CurrentZone, "选中的第二张手牌应进墓地");
            Assert.AreEqual(CardZone.Hand, handA.CurrentZone, "第一张手牌应保留在手中");
            Assert.AreEqual(2, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "弃 1 抓 1 后手牌数应仍为 2");

            // 拒绝分支：再磨 1 张，选"不执行" ⇒ 不弃不抓
            int handBeforeDecline = g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count;
            PutOnDeckTop(g, 1, JzWmFixture.Probe("cq026-mill-decline"));
            g.EffectEngine.ResolveEffect(mill1, cq026, null);
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(1, gw.PendingCount, "拒绝也通过同一选牌窗");
            gw.CancelAt(0);
            Assert.AreEqual(0, gw.PendingCount, "拒绝后结束结算");
            Assert.AreEqual(handBeforeDecline, g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Count, "拒绝弃牌时不得抓牌");
        }

        // ==================== CQ-F03：CQ030 付费翻面限制 ====================

        [Scenario("SCN-CQ030-PAID-REVEAL-WINDOW")]
        public void TestCQ030_非敌方行动步骤禁止敌方付费翻面_敌方行动步骤与效果翻面放行()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            var cq030 = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ030_fengkuangzhiyingshaqila"), 1, 0);
            var revealTemplate = JzWmFixture.Load("CQ", "CQ005_huanshenglingmakeximu");

            var enemyCovert = JzWmFixture.Field(g, revealTemplate, 2, 1);
            enemyCovert.SetCovert(true);
            var allyCovert = JzWmFixture.Field(g, revealTemplate, 1, 0);
            allyCovert.SetCovert(true);

            // P1 行动步骤（非 P2 行动步骤）：P2 付费现身被拒且保持暗藏
            g.TurnManager.FirstPlayerId = 1;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 2;
            int enemyMana = g.PlayerManager.GetAvailableMana(2);
            Assert.IsTrue(g.EffectEngine.IsPaidRevealBlocked(enemyCovert, 2), "非敌方行动步骤应封锁异地区敌方暗藏者的付费现身");
            Assert.IsFalse(g.TurnManager.RevealCovert(2, enemyCovert.UID), "生产入口 RevealCovert 应拒绝");
            Assert.IsTrue(enemyCovert.IsCovert, "被拒后敌方仍保持暗藏");
            Assert.AreEqual(enemyMana, g.PlayerManager.GetAvailableMana(2), "被禁止的现身不能支付费用");

            // 己方暗藏者在非己方行动步骤仍不受己方 CQ030 限制
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(g.EffectEngine.IsPaidRevealBlocked(allyCovert, 1), "CQ030 不限制己方暗藏者");
            Assert.IsTrue(g.TurnManager.RevealCovert(1, allyCovert.UID), "己方暗藏者可在对手的行动步骤付费现身");
            JzWmFixture.Settle(g);

            // P2 自己的行动步骤（ActionSecond，先手为 P1）：允许 P2 付费现身
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            g.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(g.EffectEngine.IsPaidRevealBlocked(enemyCovert, 2), "敌方行动步骤应允许敌方付费现身");
            Assert.IsTrue(g.TurnManager.RevealCovert(2, enemyCovert.UID), "敌方行动步骤 RevealCovert 应成功");
            Assert.IsFalse(enemyCovert.IsCovert, "付费现身后翻为正面");
            Assert.AreEqual(enemyMana - revealTemplate.Cost, g.PlayerManager.GetAvailableMana(2), "付费现身扣除实卡费用");
            JzWmFixture.Settle(g);
            Assert.AreEqual(JzWmFixture.Area(g, 1), enemyCovert.ZoneDetailId, "结算后回到现身前所在地区");

            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            enemyCovert.SetCovert(true);
            Assert.IsTrue(g.EffectEngine.IsPaidRevealBlocked(enemyCovert, 2), "同一暗藏者此时仍不能付费现身");
            var uncover = new EffectData
            {
                EffectId = "CQ030_TestUncover",
                Timing = EffectTiming.OnSorceryCast,
                Target = new TargetSpec { Kind = TargetKind.Covert, NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Uncover } },
            };
            g.EffectEngine.ResolveEffect(uncover, allyCovert, enemyCovert);
            Assert.IsFalse(enemyCovert.IsCovert, "同一步骤，效果驱动的现身仍会翻面");

            enemyCovert.SetCovert(true);
            Assert.IsTrue(g.EffectEngine.IsPaidRevealBlocked(enemyCovert, 2), "CQ030 正面在场时规则仍生效");
            g.ZoneManager.MoveToGraveyard(cq030, 1);
            Assert.IsFalse(g.EffectEngine.IsPaidRevealBlocked(enemyCovert, 2), "CQ030 离场后限制撤销");
        }

        [Scenario("SCN-CQ030-PAID-REVEAL-EXTRA-COST")]
        public void TestCQ030_付费现身限制在额外费用窗口之前生效()
        {
            var g = NewGame();
            JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ030_fengkuangzhiyingshaqila"), 1, 0);
            var yaluoer = JzWmFixture.Load("JC", "JC081_yaluoer");
            var covert = JzWmFixture.Field(g, yaluoer, 2, 1);
            covert.SetCovert(true);
            var offering = g.CardManager.CreateCardInstance(yaluoer, 2);
            g.ZoneManager.MoveToHand(offering, 2);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var router = new Script.Net.Godot.GodotIntentRouter(g.PlayerActionService, g.CardManager);
            g.TurnManager.PriorityPlayerId = 2;
            int mana = g.PlayerManager.GetAvailableMana(2);
            Assert.IsTrue(g.BuildSnapshotFor(2).View.PaidRevealBlockedUids.Contains(covert.UID));
            Assert.IsFalse(g.BuildSnapshotFor(1).View.PaidRevealBlockedUids.Contains(covert.UID));

            bool rejected = false;
            try { router.RevealCovert(2, covert.UID); }
            catch (System.InvalidOperationException) { rejected = true; }
            Assert.IsTrue(rejected, "禁止现身应立即返回失败");
            Assert.AreEqual(0, gw.PendingCount, "敌方步骤外须在询问额外费用之前拒绝现身");
            Assert.IsTrue(g.StackManager.IsEmpty);
            Assert.IsTrue(covert.IsCovert);
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(2));
            Assert.AreEqual(0, g.BuildSnapshot().RevealLog.Count, "阻断前没有支付或展示手牌");

            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            Assert.IsFalse(g.BuildSnapshotFor(2).View.PaidRevealBlockedUids.Contains(covert.UID));
            router.RevealCovert(2, covert.UID);
            Assert.AreEqual(1, gw.PendingCount, "进入本人行动步骤后可真正进入额外费用交互");
            var prompt = gw.PendingRequestAt(0);
            Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCards, prompt.RequestKind);
            Assert.IsTrue(prompt.OptionUids.Contains(offering.UID));
            Assert.IsTrue(covert.IsCovert);
            Assert.AreEqual(mana, g.PlayerManager.GetAvailableMana(2));
            gw.AnswerManyAt(0, offering.UID);
            Assert.AreEqual(mana - yaluoer.Cost + 1, g.PlayerManager.GetAvailableMana(2), "现实支付按照合格手牌扣一次减费");
            Assert.AreEqual(covert.UID, g.StackManager.Top?.SourceCardUid);
            Assert.AreEqual(CardZone.Hand, offering.CurrentZone, "额外费用只展示所选手牌");
            foreach (int seat in new[] { 1, 2 })
                Assert.IsTrue(g.BuildSnapshotFor(seat).RevealLog.Select(record => record.Card.Uid).SequenceEqual(new[] { offering.UID }),
                    "双方投影都展示且只展示额外费用所选手牌");
            JzWmFixture.Settle(g);
            Assert.IsFalse(covert.IsCovert);
            Assert.AreEqual(CardZone.AreaZone, covert.CurrentZone);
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

        [Scenario("SCN-MSCQ01-DIVINATION-MARKS-AND-PREDICTION")]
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

        [Scenario("SCN-MSCQ01-DIVINATION-ONLY-IN-THIS-DUEL")]
        public void TestMSCQ01_卜卦只加在本次对抗_中止后也不留到下次()
        {
            foreach (bool cancelled in new[] { false, true })
            {
                var g = NewGame();
                var council = ReplaceCouncil(g, 1, "MSCQ01_shuiyue");
                var putMark = council.CouncilTemplate.ActivationOptions[0].EffectDataList[0];
                var triggerDuel = council.CouncilTemplate.ActivationOptions[1].EffectDataList[0];
                for (int i = 0; i < 2; i++)
                {
                    Assert.IsTrue(g.PlayerActionService.ActivateAbility(council, putMark, null));
                    JzWmFixture.Settle(g);
                }
                Assert.AreEqual(2, council.Counters.GetValueOrDefault("卜卦标志"));
                var ordinary = JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi");
                var stronger = JzWmFixture.Load("WM", "WM035_andongnibuluoke");
                Assert.AreEqual(1, stronger.Cost - ordinary.Cost, "第一场对抗需用完整的 +2 翻转比分");
                var hand = new CardInstance[3];
                foreach (int seat in new[] { 1, 2 })
                {
                    foreach (var card in g.TurnManager.GetHandOf(seat)) g.ZoneManager.MoveToGraveyard(card, seat);
                    hand[seat] = g.CardManager.CreateCardInstance(seat == 1 ? ordinary : stronger, seat);
                    g.ZoneManager.MoveToHand(hand[seat], seat);
                    PutOnDeckTop(g, seat, ordinary);
                    PutOnDeckTop(g, seat, ordinary);
                }
                var gateway = TestGateway.InstallAny(g, new PendingGateway());
                int mana = g.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(g.PlayerActionService.ActivateAbility(council, triggerDuel, null), "从实卡秘社发动隐秘对抗");
                Assert.AreEqual(mana - 3, g.PlayerManager.GetAvailableMana(1));
                Assert.IsTrue(council.IsTapped, "入栈前已横置水月");
                JzWmFixture.Invoke(g, "ResolveStackTop");

                foreach (int seat in new[] { 1, 2 })
                {
                    var choice = gateway.PendingRequestAt(0);
                    Assert.AreEqual(Script.Net.ChoiceRequest.Kind.SelectHandCard, choice?.RequestKind);
                    Assert.AreEqual(seat, choice.PlayerId);
                    Assert.IsTrue(choice.OptionUids.Contains(hand[seat].UID));
                    if (cancelled && seat == 1) gateway.CancelAt(0);
                    else gateway.AnswerAt(0, hand[seat].UID);
                }
                if (!cancelled)
                {
                    var reward = gateway.PendingRequestAt(0);
                    Assert.AreEqual(Script.Net.ChoiceRequest.Kind.ForceChoice, reward?.RequestKind);
                    Assert.AreEqual(1, reward.PlayerId, "印刷费用少 1，必须获得卜卦加值 +2 才能让水月方获胜");
                    gateway.AnswerAt(0, reward.OptionUids[0]);
                }
                else Assert.AreEqual(0, g.BuildSnapshot().RevealLog.Count, "展示选择中止后没有公开展示");
                Assert.AreEqual(0, gateway.PendingCount);
                Assert.IsFalse(g.TurnManager.IsAtomicLocked);
                int secret = cancelled ? 0 : 1;
                Assert.AreEqual(secret, CouncilMarks.CountOn(council, CouncilMarks.Secret));

                foreach (int seat in new[] { 1, 2 })
                    foreach (var card in g.TurnManager.GetHandOf(seat)) g.ZoneManager.MoveToGraveyard(card, seat);
                TestGateway.InstallAny(g, new AutoAnswerGateway());
                g.EffectEngine.PmStartSecretDuelAsync(1).GetAwaiter().GetResult();
                Assert.AreEqual(secret, CouncilMarks.CountOn(council, CouncilMarks.Secret),
                    "后续独立隐秘对抗中同模板分数相等，水月不能再次获奖");
            }
        }

        // ==================== CQ-F06：MSCQ02 诺尔维隐修会 ====================

        [Scenario("SCN-MSCQ02-MIXED-AREA-TIME-MARKERS-DESTROY-ON-FOURTH")]
        public void TestMSCQ02_区域牌与双方场上牌的时间标志合计_计时人放第四枚立刻毁灭()
        {
            var game = NewGame(3);
            ReplaceCouncil(game, 1, "MSCQ02_nuoerweiyinxiuhui");
            const string marker = "时间标志";
            string area = JzWmFixture.Area(game, 0);
            string far = JzWmFixture.Area(game, 1);
            var areaCard = game.AreaManager.GetAreaInstance(area);
            var enemy = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 2, 0);
            var blade = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC020_yinbidefeidao"), 2);
            var attachment = AttachCardToHost(game, blade, enemy, 2);
            var timer = game.CardManager.CreateCardInstance(JzWmFixture.Load("XQ", "XQ018_jishiren"), 1);
            timer.SetCovert(true);
            game.ZoneManager.MoveToArea(timer, area, 1);
            game.CardManager.AddCounter(areaCard, marker);
            game.CardManager.AddCounter(enemy, marker);
            game.CardManager.AddCounter(attachment, marker);
            game.CardManager.AddCounter(game.AreaManager.GetAreaInstance(far), marker, 2);
            Assert.AreEqual(0, game.AreaManager.GetDestroyMarkCount(area));
            Assert.AreEqual(0, game.AreaManager.GetDestroyMarkCount(far));
            var phase = game.TurnManager.CurrentPhase;
            TestGateway.InstallAny(game, new AutoAnswerGateway { PreferUid = enemy.UID });

            Assert.IsTrue(game.CardManager.RevealCard(timer));
            Assert.IsTrue(game.StackManager.Entries.Any(entry => entry.SourceCardUid == timer.UID));
            Assert.AreEqual(0, game.AreaManager.GetDestroyMarkCount(area), "放标志效果仍在等待结算");
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, enemy.Counters[marker]);
            Assert.AreEqual(1, game.AreaManager.GetDestroyMarkCount(area));
            Assert.AreEqual(0, game.AreaManager.GetDestroyMarkCount(far));
            Assert.AreEqual(phase, game.TurnManager.CurrentPhase, "第四枚结算当下直接放置毁灭标志");
            game.CardManager.AddCounter(attachment, marker, 2);
            Assert.AreEqual(1, game.AreaManager.GetDestroyMarkCount(area), "同一地区达标后不重复毁灭");
        }

        public void TestMSCQ02_四时间标志自动毁灭_赢取已毁灭地区抓牌()
        {
            var g = NewGame(3);
            TestGateway.Install(g, new AutoAnswerGateway());
            ReplaceCouncil(g, 1, "MSCQ02_nuoerweiyinxiuhui");
            var areas = g.AreaManager.GetOrderedAreaUids();

            // 地区一时间标志 3→4 自动毁灭，地区二无误伤。
            var cA = JzWmFixture.Field(g, JzWmFixture.Probe("mscq02-time-holder"), 1, 0);
            g.CardManager.AddCounter(cA, "时间标志", 3);
            Assert.IsFalse(g.AreaManager.IsAreaDestroyed(areas[0]), "3 个时间标志尚未达阈值");
            g.CardManager.AddCounter(cA, "时间标志", 1);
            Assert.IsTrue(g.AreaManager.IsAreaDestroyed(areas[0]), "达到 4 个时间标志应自动毁灭地区一");
            Assert.IsFalse(g.AreaManager.IsAreaDestroyed(areas[1]), "地区二无误伤");

            // 本方赢得已毁灭地区抓 1，赢得未毁灭地区不抓。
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

        [Scenario("SCN-MSCQ02-DRAW-ONLY-FRIENDLY-DESTROYED-AREA-WIN")]
        public void TestMSCQ02_只有秘社控制者赢取毁灭地区才抓牌()
        {
            foreach (var (winner, destroyed) in new[] { (1, true), (1, false), (2, true) })
            {
                var g = NewGame(3);
                var council = ReplaceCouncil(g, 1, "MSCQ02_nuoerweiyinxiuhui");
                string area = JzWmFixture.Area(g, 0);
                if (destroyed) Assert.IsTrue(g.AreaManager.AddDestroyMark(area));
                var draw = PutOnDeckTop(g, 1, JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi"));
                TestGateway.InstallAny(g, new AutoAnswerGateway());
                g.AreaManager.RequestAreaWin(area, winner);
                g.AreaManager.TryStartAreaWin(g.StackManager);
                JzWmFixture.Settle(g);

                Assert.IsNull(g.AreaManager.GetAreaInstance(area), "真实赢取流程已经移走该地区");
                Assert.AreEqual(CardZone.CouncilZone, council.CurrentZone);
                Assert.AreEqual(winner == 1 && destroyed ? CardZone.Hand : CardZone.Deck, draw.CurrentZone);
            }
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

        // ==================== 十问§4.4 CanTargetSelf 与墓地版本锁 ====================

        public void TestCQ_十问默认允许取自身()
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
        }

        [Scenario("SCN-CQ027-GRAVE-ACTION-SOURCE-VERSION")]
        public void TestCQ027_墓地行动入栈后离墓或返回墓地_旧条目不能拉回场上()
        {
            AssertGraveActionCannotMoveNewVersion(returnToGraveyard: false);
            AssertGraveActionCannotMoveNewVersion(returnToGraveyard: true);
        }

        private static void AssertGraveActionCannotMoveNewVersion(bool returnToGraveyard)
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            var cq027 = g.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ027_gugenlingzhu"), 1);
            g.ZoneManager.MoveToGraveyard(cq027, 1);
            var s1 = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ001_daolingyuanpeienxi"));
            var s2 = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ005_huanshenglingmakeximu"));
            var s3 = JzWmFixture.Field(g, JzWmFixture.Load("CQ", "CQ020_huzhongfuren"));
            var e027 = BtFixture.Effect(cq027, "CQ027_5_GraveyardActionSacrificeThree");
            Assert.IsTrue(g.TurnManager.CanEnterBasicActionMask(1, out string reason), reason);
            string area0 = JzWmFixture.Area(g, 0);
            string sourceUid = cq027.UID;
            int sourceVersion = cq027.VersionId;
            Assert.IsTrue(g.EffectEngine.ActivateAbility(cq027, e027, null, -1, null, area0,
                null, null, null, null, -1, new List<string> { s1.UID, s2.UID, s3.UID }), "墓地行动牺牲三个角色后应入栈");
            Assert.IsFalse(g.StackManager.IsEmpty, "墓地行动在堆叠中等待结算");
            foreach (var sacrificed in new[] { s1, s2, s3 })
                Assert.AreEqual(CardZone.Graveyard, sacrificed.CurrentZone, "三张角色牌应在入栈时已付作牺牲代价");
            g.ZoneManager.MoveToHand(cq027, 1);
            if (returnToGraveyard) g.ZoneManager.MoveToGraveyard(cq027, 1);
            var expectedZone = returnToGraveyard ? CardZone.Graveyard : CardZone.Hand;
            Assert.IsTrue(ReferenceEquals(cq027, g.CardManager.GetInstance(sourceUid)), "回到原墓地也仍是同一实例 UID");
            Assert.IsTrue(cq027.VersionId != sourceVersion, "离开墓地应更新身份版本");
            JzWmFixture.Settle(g);
            Assert.AreEqual(expectedZone, cq027.CurrentZone, "旧堆叠条目不能把已经变版的骨根灵主拉回场上");
        }
    }
}
