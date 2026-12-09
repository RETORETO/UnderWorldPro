using System.Collections.Generic;
using System.Linq;
using Cards.Effects.PlayerCards.BH;
using Cards.Effects.PlayerCards.BQ;
using Godot;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【神秘学博弈族引擎通道 + 8 卡实现（T-IMPL-MYSTERY-B4）单元测试】
    /// 覆盖：`KeywordEffects.MysticGambit`、手牌弃置本卡代价通道（角色/事务/附属三卡型）、
    /// `BH040, BH046, BQ002, BQ011, BQ020, BQ074, BQ090, BQ102`。
    /// 全部用例走真实生产触发/投影/网关/结算路径，禁止使用首项兜底应答，多候选窗显式指定非首候选 UID。
    /// </summary>
    public class MysticGambitBatchTests : TestRunner
    {
        private static void RegisterAllEffects()
        {
            Cards.Effects.AllEffects.RegisterAll();
            BHEffects.RegisterAll();
            BQEffects.RegisterAll();
        }

        private static GameInitializer NewGame(int areas = 3, bool seedAssets = true)
        {
            RegisterAllEffects();
            var g = new GameInitializer { DebugSeed = 20261206 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            if (seedAssets)
            {
                for (int pid = 1; pid <= 2; pid++)
                {
                    for (int i = 0; i < 8; i++)
                    {
                        var t = JzWmFixture.Probe($"mg-asset-{pid}-{i}");
                        foreach (CardColor c in System.Enum.GetValues(typeof(CardColor))) t.Colors.Add(c);
                        t.MagicDomains.Add(MagicDomain.Mind);
                        t.MagicDomains.Add(MagicDomain.Star);
                        t.MagicDomains.Add(MagicDomain.Death);
                        var inst = g.CardManager.CreateCardInstance(t, pid);
                        g.ZoneManager.MoveToAsset(inst, pid);
                    }
                }
            }
            g.TurnManager.FirstPlayerId = 1;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = 1;
            return g;
        }

        private static PlayerCardData LoadCard(string pack, string uid)
        {
            RegisterAllEffects();
            var t = ResourceLoader.Load<PlayerCardData>($"res://Cards/Data/PlayerCards/{pack}/{uid}.tres");
            Assert.IsNotNull(t, $"应加载卡模板：{pack}/{uid}");
            CardEffectFactory.EnsureEffects(t);
            return t;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            var e = tmpl?.EffectDataList?.FirstOrDefault(x => x != null && x.EffectId == effectId);
            Assert.IsNotNull(e, $"模板 {tmpl?.UID} 应包含效果 {effectId}");
            return e;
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

        private static PlayerCardData MakeChar(
            string uid,
            string cardName = null,
            int cost = 1,
            int defense = 3,
            int secretValue = 0,
            CardColor color = CardColor.Brown,
            params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? uid,
                Cost = cost,
                Defense = defense,
                SecretValue = secretValue,
                CategoryFlag = CardCategory.Character,
                _effectsInjected = true,
            };
            t.Colors.Add(color);
            foreach (var s in subs) t.SubCategories.Add(s);
            return t;
        }

        private static PlayerCardData MakeSorcery(
            string uid,
            string cardName = null,
            int cost = 1,
            int secretValue = 0,
            params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? uid,
                Cost = cost,
                Defense = -1,
                SecretValue = secretValue,
                CategoryFlag = CardCategory.Sorcery,
                _effectsInjected = true,
            };
            t.Colors.Add(CardColor.Brown);
            foreach (var s in subs) t.SubCategories.Add(s);
            return t;
        }

        private static PlayerCardData MakeAttachmentWithGambit(string uid, string cardName, int gambitCost = 2, int shownBonus = 0)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName,
                Cost = 1,
                Defense = -1,
                CategoryFlag = CardCategory.Attachment,
                _effectsInjected = true,
            };
            t.Colors.Add(CardColor.Brown);
            t.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Character) };
            t.EffectDataList.Add(KeywordEffects.MysticGambit(
                cost: gambitCost,
                effectId: uid + "_MysticGambit",
                shownBonus: shownBonus));
            return t;
        }

        private static void AnswerSecretDuel(PendingGateway gw, CardInstance p1Show, CardInstance p2Show,
            int expectedWinner, string rewardOption)
        {
            var req1 = gw.PendingRequestAt(0);
            Assert.IsNotNull(req1, "隐秘对抗应弹出 P1 展示选牌窗");
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, req1.RequestKind);
            Assert.AreEqual(1, req1.PlayerId);
            Assert.IsTrue(req1.OptionUids.Contains(p1Show.UID), "P1 展示候选应含指定手牌");
            Assert.IsFalse(req1.OptionUids.Contains(p2Show.UID), "P1 不能选择 P2 的手牌");
            gw.AnswerAt(0, p1Show.UID);

            var req2 = gw.PendingRequestAt(0);
            Assert.IsNotNull(req2, "隐秘对抗应弹出 P2 展示选牌窗");
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, req2.RequestKind);
            Assert.AreEqual(2, req2.PlayerId);
            Assert.IsTrue(req2.OptionUids.Contains(p2Show.UID), "P2 展示候选应含指定手牌");
            Assert.IsFalse(req2.OptionUids.Contains(p1Show.UID), "P2 不能选择 P1 的手牌");
            gw.AnswerAt(0, p2Show.UID);

            var reward = gw.PendingRequestAt(0);
            Assert.IsNotNull(reward, "分出胜负时应弹出隐秘对抗奖励窗");
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward.RequestKind);
            Assert.AreEqual(expectedWinner, reward.PlayerId, $"胜者应为 P{expectedWinner}");
            gw.AnswerAt(0, rewardOption);
        }

        // ==================== 1. 神秘学博弈共享通道（角色 / 事务 / 附属 / 门禁 / 加成边界） ====================

        public void TestMysticGambit_角色手牌发动神秘学博弈2_扣2费弃自身广播OnDiscard并进行无加成隐秘对抗()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            var tmpl = LoadCard("BH", "BH046_sixushuimu");
            var gambit = FindEffect(tmpl, "BH046_3_MysticGambit2");
            var jelly = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(jelly, 1);

            // 准备手牌用于隐秘对抗：P1 展示 1 费，P2 展示 2 费 → 神秘学博弈2 无 +2 加成，应为 P2 胜（2 > 1）
            var p1Dummy = g.CardManager.CreateCardInstance(MakeChar("mg-ch-p1-a", "P1零费", cost: 0), 1);
            var p1Show = g.CardManager.CreateCardInstance(MakeChar("mg-ch-p1-b", "P1一费", cost: 1), 1);
            var p2Dummy = g.CardManager.CreateCardInstance(MakeChar("mg-ch-p2-a", "P2零费", cost: 0), 2);
            var p2Show = g.CardManager.CreateCardInstance(MakeChar("mg-ch-p2-b", "P2二费", cost: 2), 2);
            g.ZoneManager.MoveToHand(p1Dummy, 1);
            g.ZoneManager.MoveToHand(p1Show, 1);
            g.ZoneManager.MoveToHand(p2Dummy, 2);
            g.ZoneManager.MoveToHand(p2Show, 2);

            // 投影与可发动性必须覆盖手牌中的神秘学博弈
            var view = LegalityProjection.Build(g.CardManager, g.PlayerManager, g.TurnManager, g.ZoneManager, 1);
            Assert.IsTrue(view.ActivatableUids.Contains(jelly.UID), "手牌中的 BH046 应出现在合法性投影 ActivatableUids");
            Assert.IsTrue(view.ActivationAbilities.Any(a => a.SourceUid == jelly.UID && a.EffectId == gambit.EffectId && a.Activatable),
                "手牌中的神秘学博弈2 应投影为 Activatable=true");

            var discardedEvents = new List<(int Pid, CardInstance Card)>();
            g.TurnManager.OnCardDiscarded += (pid, c) => discardedEvents.Add((pid, c));
            int manaBefore = g.PlayerManager.GetAvailableMana(1);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(jelly, gambit, null), "手牌中应可成功发动神秘学博弈2");
            Assert.AreEqual(manaBefore - 2, g.PlayerManager.GetAvailableMana(1), "应扣除 2 点费用");
            Assert.AreEqual(CardZone.Graveyard, jelly.CurrentZone, "入堆叠前应将本卡从手牌弃入墓地");
            Assert.AreEqual(1, discardedEvents.Count, "弃置自身必须走标准弃牌通道并广播 OnCardDiscarded");
            Assert.AreEqual(1, discardedEvents[0].Pid);
            Assert.AreEqual(jelly.UID, discardedEvents[0].Card.UID);
            Assert.AreEqual(1, jelly.LastDiscardCausePlayerId, "自己支付代价弃置的致因应记录为 P1（非敌方弃牌）");
            Assert.AreEqual(1, g.StackManager.Entries.Count, "隐秘对抗条目应进入堆叠");

            JzWmFixture.Settle(g);
            // 弃入墓地的 jelly 不应再出现在 P1 隐秘对抗手牌展示候选中
            var p1Req = gw.PendingRequestAt(0);
            Assert.IsNotNull(p1Req);
            Assert.IsFalse(p1Req.OptionUids.Contains(jelly.UID), "已作为代价弃入墓地的来源卡不得进入隐秘对抗展示候选");
            AnswerSecretDuel(gw, p1Show, p2Show, expectedWinner: 2, rewardOption: SecretDuelRule.OwnSecretOption);
            JzWmFixture.Settle(g);

            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 2, CouncilMarks.Secret),
                "神秘学博弈2 不附带 +2 加成：P1(1) vs P2(2) 应由 P2 获胜并放置 1 枚【隐秘】");
            Assert.AreEqual(CardZone.Deck, p1Show.CurrentZone, "对抗结束后展示牌应回牌库底");
            Assert.AreEqual(CardZone.Deck, p2Show.CurrentZone, "对抗结束后展示牌应回牌库底");
        }

        public void TestMysticGambit_事务卡与附属卡手牌均可发动神秘学博弈2_投影与Eligible均覆盖三卡型()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            // 事务卡 BQ011 + 附属卡（合成带 MysticGambit(2)）均置于 P1 手牌
            var sorceryTmpl = LoadCard("BQ", "BQ011_cangyushencengyishi");
            var sorceryCard = g.CardManager.CreateCardInstance(sorceryTmpl, 1);
            var sorceryGambit = FindEffect(sorceryTmpl, "BQ011_2_MysticGambit2");

            var attachTmpl = MakeAttachmentWithGambit("mg-attach-probe", "测试博弈附属", gambitCost: 2);
            var attachCard = g.CardManager.CreateCardInstance(attachTmpl, 1);
            var attachGambit = FindEffect(attachTmpl, "mg-attach-probe_MysticGambit");

            g.ZoneManager.MoveToHand(sorceryCard, 1);
            g.ZoneManager.MoveToHand(attachCard, 1);

            // 1) Eligible / HandScoped / DoubleClick / LegalityProjection 必须全部覆盖事务与附属
            Assert.IsTrue(ActivateEligibility.HasHandScopedActivation(sorceryCard), "事务卡应被识别为含手牌行动");
            Assert.IsTrue(ActivateEligibility.HasHandScopedActivation(attachCard), "附属卡应被识别为含手牌行动");
            Assert.IsTrue(ActivateEligibility.IsDoubleClickActivationSource(sorceryCard), "手牌事务卡应支持双击进入激活");
            Assert.IsTrue(ActivateEligibility.IsDoubleClickActivationSource(attachCard), "手牌附属卡应支持双击进入激活");

            var eligible = ActivateEligibility.GetEligibleAbilities(1, g.TurnManager, g.PlayerManager, g.CardManager);
            Assert.IsTrue(eligible.Any(x => ReferenceEquals(x.Source, sorceryCard) && x.Ability.EffectId == sorceryGambit.EffectId),
                "GetEligibleAbilities 必须包含手牌事务卡的神秘学博弈2");
            Assert.IsTrue(eligible.Any(x => ReferenceEquals(x.Source, attachCard) && x.Ability.EffectId == attachGambit.EffectId),
                "GetEligibleAbilities 必须包含手牌附属卡的神秘学博弈2");

            var view = LegalityProjection.Build(g.CardManager, g.PlayerManager, g.TurnManager, g.ZoneManager, 1);
            Assert.IsTrue(view.ActivatableUids.Contains(sorceryCard.UID), "投影应包含手牌事务卡");
            Assert.IsTrue(view.ActivatableUids.Contains(attachCard.UID), "投影应包含手牌附属卡");

            // 2) 事务卡发动神秘学博弈2 并完整结算隐秘对抗
            var p1CardA = g.CardManager.CreateCardInstance(MakeChar("mg-sa-p1a", "P1低", cost: 0), 1);
            var p1CardB = g.CardManager.CreateCardInstance(MakeChar("mg-sa-p1b", "P1高", cost: 4), 1);
            var p2CardA = g.CardManager.CreateCardInstance(MakeChar("mg-sa-p2a", "P2低", cost: 0), 2);
            var p2CardB = g.CardManager.CreateCardInstance(MakeChar("mg-sa-p2b", "P2中", cost: 2), 2);
            g.ZoneManager.MoveToHand(p1CardA, 1);
            g.ZoneManager.MoveToHand(p1CardB, 1);
            g.ZoneManager.MoveToHand(p2CardA, 2);
            g.ZoneManager.MoveToHand(p2CardB, 2);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(sorceryCard, sorceryGambit, null), "手牌事务卡应可发动神秘学博弈2");
            Assert.AreEqual(CardZone.Graveyard, sorceryCard.CurrentZone, "事务卡发动后应弃置入墓");
            JzWmFixture.Settle(g);
            AnswerSecretDuel(gw, p1CardB, p2CardB, expectedWinner: 1, rewardOption: SecretDuelRule.OwnSecretOption);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret), "事务卡博弈 P1 胜应放 1 枚【隐秘】");

            // 3) 附属卡发动神秘学博弈2 并完整结算隐秘对抗
            var p1CardC = g.CardManager.CreateCardInstance(MakeChar("mg-sa-p1c", "P1再高", cost: 5), 1);
            var p2CardC = g.CardManager.CreateCardInstance(MakeChar("mg-sa-p2c", "P2再低", cost: 1), 2);
            g.ZoneManager.MoveToHand(p1CardC, 1);
            g.ZoneManager.MoveToHand(p2CardC, 2);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(attachCard, attachGambit, null), "手牌附属卡应可发动神秘学博弈2");
            Assert.AreEqual(CardZone.Graveyard, attachCard.CurrentZone, "附属卡发动后应弃置入墓");
            JzWmFixture.Settle(g);
            AnswerSecretDuel(gw, p1CardC, p2CardC, expectedWinner: 1, rewardOption: SecretDuelRule.ExposeOpponentOption);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 2, CouncilMarks.Exposed), "附属卡博弈 P1 胜选暴露应给对手放 1 枚【暴露】");
        }

        public void TestMysticGambit_费用不足与非行动窗口与不在手牌均禁发且不弃牌()
        {
            // 分支 A：费用不足（仅 1 费，需求 2 费）→ 禁发且不弃牌
            {
                var g = NewGame(seedAssets: false);
                var asset1 = g.CardManager.CreateCardInstance(JzWmFixture.Probe("mg-only-1mana"), 1);
                g.ZoneManager.MoveToAsset(asset1, 1);

                var tmpl = LoadCard("BQ", "BQ002_minruidemaotouying");
                var gambit = FindEffect(tmpl, "BQ002_2_MysticGambit2");
                var owl = g.CardManager.CreateCardInstance(tmpl, 1);
                g.ZoneManager.MoveToHand(owl, 1);

                Assert.IsFalse(ActivateEligibility.CheckActivateEffect(owl, gambit, g.TurnManager, g.PlayerManager, g.CardManager, out string reason, 1),
                    "费用不足时 CheckActivateEffect 应为 false");
                Assert.IsFalse(string.IsNullOrEmpty(reason), "费用不足应返回可读拒绝原因");
                Assert.IsFalse(g.EffectEngine.ActivateAbility(owl, gambit, null), "费用不足时 ActivateAbility 应拒绝");
                Assert.AreEqual(CardZone.Hand, owl.CurrentZone, "拒绝发动后来源卡必须留在手牌");
                Assert.AreEqual(1, g.PlayerManager.GetAvailableMana(1), "拒绝发动后不得扣费");
            }

            // 分支 B：堆叠非空（非行动窗口）→ 手牌行动禁发且不弃牌
            {
                var g = NewGame();
                var tmpl = LoadCard("BQ", "BQ090_taotairuozhe");
                var gambit = FindEffect(tmpl, "BQ090_3_MysticGambit2");
                var card = g.CardManager.CreateCardInstance(tmpl, 1);
                g.ZoneManager.MoveToHand(card, 1);

                g.StackManager.Push(new StackEntry(2, "占用堆叠"));
                Assert.IsFalse(ActivateEligibility.CanActivateEffect(card, gambit, g.TurnManager, g.PlayerManager, g.CardManager, 1),
                    "堆叠非空时手牌行动不得发动");
                Assert.IsFalse(g.EffectEngine.ActivateAbility(card, gambit, null), "非行动窗口应拒绝发动");
                Assert.AreEqual(CardZone.Hand, card.CurrentZone, "非行动窗口被拒后卡牌应仍在手牌");
            }

            // 分支 C：卡牌在争夺区或墓地（不在手牌）→ 不可发动神秘学博弈
            {
                var g = NewGame();
                var tmpl = LoadCard("BQ", "BQ002_minruidemaotouying");
                var gambit = FindEffect(tmpl, "BQ002_2_MysticGambit2");
                var owl = JzWmFixture.Field(g, tmpl, 1, 0);

                Assert.IsFalse(ActivateEligibility.CanActivateEffect(owl, gambit, g.TurnManager, g.PlayerManager, g.CardManager, 1),
                    "在争夺区的角色不可发动手牌行动神秘学博弈");
                Assert.IsFalse(g.EffectEngine.ActivateAbility(owl, gambit, null), "在场上应拒绝发动神秘学博弈");

                g.ZoneManager.MoveToGraveyard(owl, 1);
                Assert.IsFalse(ActivateEligibility.CanActivateEffect(owl, gambit, g.TurnManager, g.PlayerManager, g.CardManager, 1),
                    "在墓地的卡牌不可发动神秘学博弈");
                Assert.IsFalse(g.EffectEngine.ActivateAbility(owl, gambit, null), "在墓地应拒绝发动神秘学博弈");
            }
        }

        public void TestMysticGambit_可选shownBonus仅作用于本次对抗且空手跳过时不泄漏至下次对抗()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            // 1) 空手空牌库发动带 shownBonus=2 的博弈变体 → 步骤①后仍无手牌，对抗跳过，且绝不泄漏至下一次普通隐秘对抗
            var bonusTmpl = MakeAttachmentWithGambit("mg-bonus2-skip", "测试加2博弈", gambitCost: 2, shownBonus: 2);
            var bonusGambit = FindEffect(bonusTmpl, "mg-bonus2-skip_MysticGambit");
            var cardSkip = g.CardManager.CreateCardInstance(bonusTmpl, 1);
            g.ZoneManager.MoveToHand(cardSkip, 1);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(cardSkip, bonusGambit, null), "带 shownBonus=2 的博弈应可发动");
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, gw.PendingCount, "双方空手空牌库时对抗跳过，不应弹出任何选择窗");
            Assert.AreEqual(0, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret), "跳过时不得放置标志");

            // 2) 紧接着用普通无加成 MysticGambit(2) 进行对抗：P1 展示 1 费 vs P2 展示 2 费 → 若之前 +2 泄漏则 P1 错胜；正确应为 P2 胜
            var plainTmpl = LoadCard("BH", "BH046_sixushuimu");
            var plainGambit = FindEffect(plainTmpl, "BH046_3_MysticGambit2");
            var plainCard = g.CardManager.CreateCardInstance(plainTmpl, 1);
            g.ZoneManager.MoveToHand(plainCard, 1);

            var p1LowA = g.CardManager.CreateCardInstance(MakeChar("mg-leak-p1a", "P1零", cost: 0), 1);
            var p1LowB = g.CardManager.CreateCardInstance(MakeChar("mg-leak-p1b", "P1一", cost: 1), 1);
            var p2MidA = g.CardManager.CreateCardInstance(MakeChar("mg-leak-p2a", "P2零", cost: 0), 2);
            var p2MidB = g.CardManager.CreateCardInstance(MakeChar("mg-leak-p2b", "P2二", cost: 2), 2);
            g.ZoneManager.MoveToHand(p1LowA, 1);
            g.ZoneManager.MoveToHand(p1LowB, 1);
            g.ZoneManager.MoveToHand(p2MidA, 2);
            g.ZoneManager.MoveToHand(p2MidB, 2);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(plainCard, plainGambit, null));
            JzWmFixture.Settle(g);
            AnswerSecretDuel(gw, p1LowB, p2MidB, expectedWinner: 2, rewardOption: SecretDuelRule.OwnSecretOption);
            JzWmFixture.Settle(g);

            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 2, CouncilMarks.Secret),
                "前一次空手跳过带 +2 的对抗不得向后续普通隐秘对抗泄漏加成");
        }

        // ==================== 2. BH040 西哈努克唤灵者 ====================

        [Scenario("SCN-BH040-REVEAL-LOCAL-COVERT-UNDEAD")]
        public void TestBH040_现身触发拉本方墓地不死生物角色暗藏置于本地区_排除非不死生物与敌方墓地()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            string area1 = JzWmFixture.Area(g, 1);
            var tmpl = LoadCard("BH", "BH040_xihanukehuanlingzhe");
            var caller = g.CardManager.CreateCardInstance(tmpl, 1);
            caller.SetCovert(true);
            g.ZoneManager.MoveToArea(caller, area1, 1);

            // 墓地布置：2 张合法本方不死生物角色 + 1 张非不死生物角色 + 1 张不死生物事务 + 1 张敌方不死生物角色
            var undead1 = g.CardManager.CreateCardInstance(MakeChar("bh040-u1", "食尸鬼甲", cost: 1, subs: new[] { "不死生物" }), 1);
            var undead2 = g.CardManager.CreateCardInstance(MakeChar("bh040-u2", "骷髅乙", cost: 2, subs: new[] { "不死生物", "战士" }), 1);
            var human = g.CardManager.CreateCardInstance(MakeChar("bh040-h1", "路人甲", cost: 1, subs: new[] { "人类" }), 1);
            var undeadSpell = g.CardManager.CreateCardInstance(MakeSorcery("bh040-s1", "亡灵术", cost: 1, subs: new[] { "不死生物", "法术" }), 1);
            var enemyUndead = g.CardManager.CreateCardInstance(MakeChar("bh040-eu1", "敌方僵尸", cost: 1, subs: new[] { "不死生物" }), 2);
            g.ZoneManager.MoveToGraveyard(undead1, 1);
            g.ZoneManager.MoveToGraveyard(undead2, 1);
            g.ZoneManager.MoveToGraveyard(human, 1);
            g.ZoneManager.MoveToGraveyard(undeadSpell, 1);
            g.ZoneManager.MoveToGraveyard(enemyUndead, 2);

            Assert.IsTrue(g.TurnManager.RevealCovert(1, caller.UID), "西哈努克唤灵者应可付费现身");
            JzWmFixture.Settle(g);

            // 现身触发入栈前应弹出 SelectZoneCard，且候选严格仅含本方墓地不死生物角色
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "现身触发应弹出本方墓地不死生物角色目标选择窗");
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, req.RequestKind);
            Assert.IsTrue(req.OptionUids.Contains(undead1.UID), "候选应含不死生物甲");
            Assert.IsTrue(req.OptionUids.Contains(undead2.UID), "候选应含不死生物乙");
            Assert.IsFalse(req.OptionUids.Contains(human.UID), "非不死生物角色不得进入候选");
            Assert.IsFalse(req.OptionUids.Contains(undeadSpell.UID), "非角色不死生物牌不得进入候选");
            Assert.IsFalse(req.OptionUids.Contains(enemyUndead.UID), "敌方墓地不死生物不得进入候选");

            // 显式选择第 2 个合法候选 undead2
            gw.AnswerAt(0, undead2.UID);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.AreaZone, undead2.CurrentZone, "所选不死生物角色应置于争夺区");
            Assert.AreEqual(area1, undead2.ZoneDetailId, "应置于西哈努克唤灵者现身所在的本地区");
            Assert.IsTrue(undead2.IsCovert, "必须以暗藏者状态置入本地区");
            Assert.AreEqual(CardZone.Graveyard, undead1.CurrentZone, "未选中的另一张不死生物应留在墓地");
        }

        [Scenario("SCN-BH040-MYSTIC-GAMBIT-PAID-SACRIFICE")]
        public void TestBH040_神秘学博弈牺牲一个角色_网关选牺牲代价并弃自身触发死亡与OnDiscard()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            var tmpl = LoadCard("BH", "BH040_xihanukehuanlingzhe");
            var bh040 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh040, 1);

            // 场上 2 个本方正面角色 + 1 个本方暗藏者 + 1 个敌方正面角色
            var ally1 = JzWmFixture.Field(g, MakeChar("bh040-sac-1", "牺牲候选甲"), 1, 0);
            var ally2 = JzWmFixture.Field(g, MakeChar("bh040-sac-2", "牺牲候选乙"), 1, 1);
            var allyCovert = JzWmFixture.Field(g, MakeChar("bh040-sac-cov", "本方暗藏"), 1, 0);
            allyCovert.SetCovert(true);
            var enemy = JzWmFixture.Field(g, MakeChar("bh040-sac-enemy", "敌方角色"), 2, 0);

            // 准备隐秘对抗展示牌：P1 展示 3 费 vs P2 展示 1 费 → P1 胜
            var p1Low = g.CardManager.CreateCardInstance(MakeChar("bh040-duel-p1a", "P1低", cost: 0), 1);
            var p1High = g.CardManager.CreateCardInstance(MakeChar("bh040-duel-p1b", "P1高", cost: 3), 1);
            var p2LowA = g.CardManager.CreateCardInstance(MakeChar("bh040-duel-p2a", "P2零", cost: 0), 2);
            var p2LowB = g.CardManager.CreateCardInstance(MakeChar("bh040-duel-p2b", "P2一", cost: 1), 2);
            g.ZoneManager.MoveToHand(p1Low, 1);
            g.ZoneManager.MoveToHand(p1High, 1);
            g.ZoneManager.MoveToHand(p2LowA, 2);
            g.ZoneManager.MoveToHand(p2LowB, 2);

            var discardedUids = new List<string>();
            g.TurnManager.OnCardDiscarded += (_, c) => discardedUids.Add(c.UID);
            int manaBefore = g.PlayerManager.GetAvailableMana(1);

            var actTask = g.TurnManager.ActivateAbilityWithChoicesAsync(
                1, bh040.UID, "BH040_2_MysticGambitSacrificeCharacter", null, -1);

            var sacReq = gw.PendingRequestAt(0);
            Assert.IsNotNull(sacReq, "BH040 神秘学博弈·牺牲一个角色应先弹出牺牲选择窗");
            Assert.AreEqual(ChoiceRequest.Kind.SelectActivationCost, sacReq.RequestKind);
            Assert.IsTrue(sacReq.OptionUids.Contains(ally1.UID), "应含本方正面角色甲");
            Assert.IsTrue(sacReq.OptionUids.Contains(ally2.UID), "应含本方正面角色乙");
            Assert.IsFalse(sacReq.OptionUids.Contains(allyCovert.UID), "暗藏者不得作为牺牲角色候选");
            Assert.IsFalse(sacReq.OptionUids.Contains(enemy.UID), "敌方角色不得作为牺牲角色候选");

            // 显式选择第 2 个角色 ally2 牺牲
            gw.AnswerAt(0, ally2.UID);
            Assert.IsTrue(actTask.IsCompleted && actTask.Result, "选择合法牺牲角色后应成功发动并入栈");
            Assert.AreEqual(manaBefore, g.PlayerManager.GetAvailableMana(1), "BH040 神秘学博弈代价为牺牲角色+弃置本卡，不消耗法力费用");
            Assert.AreEqual(CardZone.Graveyard, ally2.CurrentZone, "选中的第 2 个本方角色应被牺牲入墓");
            Assert.AreEqual(CardZone.AreaZone, ally1.CurrentZone, "未选中的第 1 个本方角色应留在场上");
            Assert.AreEqual(CardZone.Graveyard, bh040.CurrentZone, "BH040 本身应从手牌弃置入墓");
            Assert.IsTrue(discardedUids.Contains(bh040.UID), "BH040 弃置自身必须广播 OnCardDiscarded");

            JzWmFixture.Settle(g);
            AnswerSecretDuel(gw, p1High, p2LowB, expectedWinner: 1, rewardOption: SecretDuelRule.OwnSecretOption);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret), "P1 获胜后应获得 1 枚【隐秘】");
        }

        public void TestBH040_无合法可牺牲角色时禁发神秘学博弈_暗藏者不可作牺牲代价()
        {
            var g = NewGame();
            ClearHandsAndDecks(g);

            var tmpl = LoadCard("BH", "BH040_xihanukehuanlingzhe");
            var gambit = FindEffect(tmpl, "BH040_2_MysticGambitSacrificeCharacter");
            var bh040 = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(bh040, 1);

            // 仅有本方暗藏者与敌方角色，无本方正面角色
            var covert = JzWmFixture.Field(g, MakeChar("bh040-only-cov", "本方暗藏"), 1, 0);
            covert.SetCovert(true);
            JzWmFixture.Field(g, MakeChar("bh040-only-enemy", "敌方角色"), 2, 0);

            Assert.IsFalse(ActivateEligibility.CanActivateEffect(bh040, gambit, g.TurnManager, g.PlayerManager, g.CardManager, 1),
                "无本方正面可牺牲角色时不可发动 BH040 神秘学博弈");
            var view = LegalityProjection.Build(g.CardManager, g.PlayerManager, g.TurnManager, g.ZoneManager, 1);
            Assert.IsFalse(view.ActivatableUids.Contains(bh040.UID), "无牺牲候选时投影不应将 BH040 标为可发动");
            Assert.IsFalse(g.EffectEngine.ActivateAbility(bh040, gambit, null), "无牺牲候选时 ActivateAbility 必须拒绝");
            Assert.AreEqual(CardZone.Hand, bh040.CurrentZone, "拒绝发动后 BH040 应留在手牌");
        }

        // ==================== 3. BH046 思绪水母 ====================

        [Scenario("SCN-BH046-SPIRIT-AND-REAL-REVEAL-SELF-SEAL")]
        public void TestBH046_灵体常驻与现身触发将牌库顶牌封印在自身上()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            ClearHandsAndDecks(g);

            var tmpl = LoadCard("BH", "BH046_sixushuimu");
            var topCard = PutOnDeckTop(g, 1, MakeChar("bh046-top", "牌库顶牌"));
            var secondCard = g.CardManager.CreateCardInstance(MakeChar("bh046-bot", "牌库二号"), 1);
            g.ZoneManager.MoveToDeckTop(secondCard, 1, toTop: false);

            var jelly = g.CardManager.CreateCardInstance(tmpl, 1);
            jelly.SetCovert(true);
            g.ZoneManager.MoveToArea(jelly, JzWmFixture.Area(g, 0), 1);

            Assert.IsTrue(g.TurnManager.RevealCovert(1, jelly.UID), "思绪水母应可付费现身");
            JzWmFixture.Settle(g);

            Assert.IsTrue(jelly.HasActiveKeyword("灵体"), "思绪水母正面在场应具有关键词「灵体」");
            Assert.AreEqual(CardZone.SealedZone, topCard.CurrentZone, "原牌库顶牌应被封印进入 SealedZone");
            Assert.AreEqual(jelly.UID, topCard.SealedBy?.UID, "原牌库顶牌应封印在思绪水母自身上");
            Assert.IsFalse(g.TurnManager.GetDeckOf(1).Contains(topCard), "已封印牌必须移出牌库，不可双持");
            Assert.AreEqual(1, g.TurnManager.GetDeckOf(1).Count, "牌库应仅剩第 2 张牌");
        }

        [Scenario("SCN-BH046-STALE-REVEAL-SEAL-REJECTED")]
        public void TestBH046_现身触发版本锁保护_结算前离场不封印牌库顶牌()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            ClearHandsAndDecks(g);

            var tmpl = LoadCard("BH", "BH046_sixushuimu");
            var topCard = PutOnDeckTop(g, 1, MakeChar("bh046-vlock-top", "牌库顶牌"));
            var jelly = g.CardManager.CreateCardInstance(tmpl, 1);
            jelly.SetCovert(true);
            g.ZoneManager.MoveToArea(jelly, JzWmFixture.Area(g, 0), 1);

            Assert.IsTrue(g.TurnManager.RevealCovert(1, jelly.UID));
            // 结算现身条目，把现身触发压入堆叠
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.IsFalse(g.StackManager.IsEmpty, "思绪水母现身触发应在堆叠中等待结算");

            // 结算前令思绪水母离场进墓地 → 版本锁触发，不应将牌库顶封印到已离场卡上
            g.CardManager.MoveCardToGraveyard(jelly);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Deck, topCard.CurrentZone, "思绪水母结算前离场时，牌库顶牌应留在牌库中");
            Assert.IsNull(topCard.SealedBy, "不应封印到已离场的思绪水母上");
        }

        // ==================== 4. BQ002 敏锐的猫头鹰 ====================

        [Scenario("SCN-BQ002-ACTUAL-COUNCIL-SECRET-REBUILDS-WHITE-EYE")]
        public void TestBQ002_持续隐秘获得白眼_无隐秘不获得且抵消后立即撤销()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            var tmpl = LoadCard("BQ", "BQ002_minruidemaotouying");
            var owl = JzWmFixture.Field(g, tmpl, 1, 0);

            Assert.AreEqual(0, owl.CurrentFirstStrikeInvestigation, "本方秘社无【隐秘】标志时不应获得［白眼］");

            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(1, owl.CurrentFirstStrikeInvestigation, "本方秘社获得【隐秘】标志后敏锐的猫头鹰应获得［白眼］（先手调查 +1）");

            // 放置 1 枚【暴露】与【隐秘】等量抵消 → 立即失去［白眼］
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.AreEqual(0, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret), "隐秘与暴露应等量抵消归零");
            Assert.AreEqual(0, owl.CurrentFirstStrikeInvestigation, "【隐秘】标志归零后应立即撤销［白眼］");
        }

        [Scenario("SCN-BQ008-EXPOSURE-SPIRIT-MAGE-ENTRY-SEALS-TAPPED")]
        public void TestBQ008_暴露词条与灵体_本方法师真实进场封印横置目标()
        {
            var game = NewGame();
            string area = JzWmFixture.Area(game);
            var card = BtFixture.Hand(game, "BQ008_feinandierhaliman");
            var tapped = JzWmFixture.Field(game, MakeChar("bq008-tapped"), 2, 1);
            var untapped = JzWmFixture.Field(game, MakeChar("bq008-untapped"), 2, 1);
            tapped.SetTapped(true);
            Assert.IsFalse(InherentKeywordRule.HasActiveInherentKeyword(card, "非资产", game.EffectEngine));
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsFalse(game.TurnManager.EstablishAsset(1, card.UID));
            Assert.AreEqual(CardZone.Hand, card.CurrentZone);
            var gate = TestGateway.InstallAny(game, new PendingGateway());
            Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID, targetUid: area), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.IsTrue(LeaderRule.IsLeader(card));
            Assert.IsTrue(card.HasActiveKeyword("灵体"));
            var target = gate.PendingRequestAt(0);
            Assert.IsNotNull(target, "费南迪尔本人也是本方法师");
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, target.RequestKind);
            Assert.IsTrue(target.OptionUids.Contains(tapped.UID));
            Assert.IsFalse(target.OptionUids.Contains(untapped.UID));
            gate.CancelAt(0);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.AreaZone, tapped.CurrentZone);

            JzWmFixture.Field(game, MakeChar("bq008-own-other"), 1, 0);
            JzWmFixture.Field(game, MakeChar("bq008-enemy-mage", subs: new[] { "法师" }), 2, 0);
            Assert.AreEqual(0, gate.PendingCount);
            var mage = game.CardManager.CreateCardInstance(MakeChar("bq008-own-mage", subs: new[] { "法师" }), 1);
            game.ZoneManager.MoveToHand(mage, 1);
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.TurnManager.PlayCard(1, mage.UID, targetUid: area), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.IsNotNull(gate.PendingRequestAt(0));
            gate.AnswerAt(0, tapped.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(CouncilMarks.GetCouncil(game.ZoneManager, 1), tapped.SealedBy);
            Assert.AreEqual(CardZone.AreaZone, untapped.CurrentZone);

            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.IsFalse(LeaderRule.IsLeader(card));
            Assert.IsTrue(card.HasActiveKeyword("灵体"));
        }

        [Scenario("SCN-BQ009-CAST-COPY-LIMIT-FRIENDLY-SEAL-MODES")]
        public void TestBQ009_普通结算空_只在貘组构筑不限_本方秘社封印可遏制或预测或放弃()
        {
            var anchor = LoadCard("BQ", "BQ009_jingshenmaodian");
            var mozu = ResourceLoader.Load<CouncilCardData>("res://Cards/Data/CouncilCards/JC/MSJC010_mozu.tres");
            var four = Enumerable.Repeat(anchor, 4);
            Assert.IsTrue(DeckCopyLimit.Inspect(four).Single().IsViolation);
            Assert.IsFalse(DeckCopyLimit.Inspect(four, new[] { mozu }).Single().IsViolation);
            var list = new DeckList { DeckName = "精神锚点构筑验证" };
            list.Cards.Add(new DeckList.DeckEntry { TemplatePath = anchor.ResourcePath, Copies = 4 });
            list.Cards.Add(new DeckList.DeckEntry
            {
                TemplatePath = "res://Cards/Data/PlayerCards/JC/JC125_wuzhiluren.tres",
                Copies = 46,
            });
            list.Councils.Add(new DeckList.DeckEntry { TemplatePath = mozu.ResourcePath, Copies = 1 });
            var validator = new GameDeckValidator();
            Assert.IsTrue(validator.Validate(DeckListLoader.ToJsonText(list), null, out _, out _, out int count, out string error), error);
            Assert.AreEqual(50, count);

            var game = NewGame();
            var gate = TestGateway.InstallAny(game, new PendingGateway { SuspendEffectMode = true });
            var ownCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var enemyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            var character = JzWmFixture.Field(game, MakeChar("bq009-host"));
            string area = JzWmFixture.Area(game);
            var normal = BtFixture.Hand(game, anchor.UID);
            int hand = game.CardManager.GetHandCardsByOwner(1).Count;
            int deck = game.TurnManager.GetDeckOf(1).Count;
            Assert.IsTrue(game.TurnManager.PlayCard(1, normal.UID));
            JzWmFixture.Settle(game);
            Assert.AreEqual(CardZone.Graveyard, normal.CurrentZone);
            Assert.AreEqual(hand - 1, game.CardManager.GetHandCardsByOwner(1).Count);
            Assert.AreEqual(deck, game.TurnManager.GetDeckOf(1).Count);
            Assert.AreEqual(0, gate.PendingCount);
            foreach (var host in new[] { enemyCouncil, character })
            {
                Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, anchor.UID), host));
                JzWmFixture.Settle(game);
                Assert.AreEqual(0, gate.PendingCount);
            }

            Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, anchor.UID), ownCouncil));
            Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, gate.PendingRequestAt(0)?.RequestKind);
            gate.CancelAt(0);
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, gate.PendingCount);

            game.AreaManager.AddPowerMark(area, 2, 2);
            Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, anchor.UID), ownCouncil));
            gate.AnswerModeAt(0, 0);
            JzWmFixture.Settle(game);
            Assert.AreEqual(ChoiceRequest.Kind.CurbMarks, gate.PendingRequestAt(0)?.RequestKind);
            gate.AnswerAllocationAt(0, (area, 1));
            Assert.AreEqual(1, game.AreaManager.GetPowerMark(area, 2));

            Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, anchor.UID), ownCouncil));
            gate.AnswerModeAt(0, 1);
            JzWmFixture.Settle(game);
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, gate.PendingRequestAt(0)?.RequestKind);
            Assert.AreEqual(1, gate.PendingRequestAt(0).OptionUids.Count);
            gate.AnswerManyAt(0);
            Assert.IsFalse(game.TurnManager.IsAtomicLocked);
        }

        [Scenario("SCN-BQ002-BQ011-BQ020-BQ032-PAID-HAND-MYSTIC-GAMBIT")]
        [Scenario("SCN-BH046-PAID-HAND-MYSTIC-GAMBIT")]
        public void TestBQ002_BQ011_BQ020_BQ032_BH046_实卡手牌博弈支付弃置后进行双方展示()
        {
            foreach (var (uid, effectId) in new[]
            {
                ("BQ002_minruidemaotouying", "BQ002_2_MysticGambit2"),
                ("BQ011_cangyushencengyishi", "BQ011_2_MysticGambit2"),
                ("BQ020_yexun", "BQ020_3_MysticGambit2"),
                ("BQ032_yanhuisiyi", "BQ032_3_MysticGambit2"),
                ("BH046_sixushuimu", "BH046_3_MysticGambit2"),
            })
            {
                var game = NewGame();
                ClearHandsAndDecks(game);
                var source = BtFixture.Hand(game, uid);
                var own = game.CardManager.CreateCardInstance(MakeChar("bq-gambit-own", secretValue: 4), 1);
                var enemy = game.CardManager.CreateCardInstance(MakeChar("bq-gambit-enemy", secretValue: 1), 2);
                game.ZoneManager.MoveToHand(own, 1);
                game.ZoneManager.MoveToHand(enemy, 2);
                game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(MakeChar("bq-gambit-own-alternate"), 1), 1);
                game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(MakeChar("bq-gambit-enemy-alternate"), 2), 2);
                var gate = TestGateway.InstallAny(game, new PendingGateway());
                int mana = game.PlayerManager.GetAvailableMana(1);
                var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
                router.ActivateAbility(source.UID, effectId, null, 1);
                Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1), uid);
                Assert.AreEqual(CardZone.Graveyard, source.CurrentZone, uid);
                Assert.AreEqual(0, gate.PendingCount);
                JzWmFixture.Settle(game);
                Assert.IsFalse(gate.PendingRequestAt(0).OptionUids.Contains(source.UID), uid);
                AnswerSecretDuel(gate, own, enemy, 1, SecretDuelRule.OwnSecretOption);
                Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret), uid);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
        }

        [Scenario("SCN-BQ032-EXPOSED-ASSET-AND-PAID-REVEAL-STRIKE")]
        public void TestBQ032_暴露阻止建立资产_实际付费现身袭击同区目标()
        {
            var game = NewGame();
            ClearHandsAndDecks(game);
            var card = BtFixture.Hand(game, "BQ032_yanhuisiyi");
            var local = JzWmFixture.Field(game, MakeChar("bq032-local"), 2, 0);
            var distant = JzWmFixture.Field(game, MakeChar("bq032-distant"), 2, 1);
            string area = JzWmFixture.Area(game);
            Assert.IsFalse(InherentKeywordRule.HasActiveInherentKeyword(card, "非资产", game.EffectEngine));
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Exposed, 1);
            Assert.IsFalse(game.TurnManager.EstablishAsset(1, card.UID));
            Assert.AreEqual(CardZone.Hand, card.CurrentZone);
            Assert.IsTrue(game.TurnManager.DeployCovert(1, card.UID, area));
            JzWmFixture.Settle(game);
            Assert.IsTrue(card.IsCovert);
            var gate = TestGateway.InstallAny(game, new PendingGateway());
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.TurnManager.RevealCovert(1, card.UID));
            JzWmFixture.Settle(game);
            var choice = gate.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, choice?.RequestKind);
            Assert.IsTrue(choice.OptionUids.Contains(local.UID));
            Assert.IsFalse(choice.OptionUids.Contains(distant.UID));
            gate.AnswerAt(0, local.UID);
            JzWmFixture.Settle(game);
            Assert.AreEqual(1, local.Damage);
            Assert.AreEqual(0, distant.Damage);
            Assert.IsFalse(card.IsCovert);
        }

        // ==================== 5. BQ011 藏于深层意识 ====================

        [Scenario("SCN-BQ011-SEARCH-ONE-WITHOUT-SECRET")]
        public void TestBQ011_无隐秘寻找1张封印本方秘社并洗牌()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            var c1 = PutOnDeckTop(g, 1, MakeChar("bq011-d1", "牌一"));
            var c2 = PutOnDeckTop(g, 1, MakeChar("bq011-d2", "牌二"));
            var c3 = PutOnDeckTop(g, 1, MakeChar("bq011-d3", "牌三"));

            var spell = g.CardManager.CreateCardInstance(LoadCard("BQ", "BQ011_cangyushencengyishi"), 1);
            g.ZoneManager.MoveToHand(spell, 1);

            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID), "应可正常打出 BQ011");
            JzWmFixture.Settle(g);

            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "无【隐秘】时应弹出单选检索窗");
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind);
            Assert.IsTrue(req.OptionUids.Contains(c2.UID));

            // 显式选择非首项 c2
            gw.AnswerAt(0, c2.UID);
            JzWmFixture.Settle(g);

            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            Assert.AreEqual(CardZone.SealedZone, c2.CurrentZone, "所选牌应封印在 SealedZone");
            Assert.AreEqual(p1Council.UID, c2.SealedBy?.UID, "所选牌应封印在本方秘社上");
            Assert.AreEqual(2, g.TurnManager.GetDeckOf(1).Count, "牌库应剩余 2 张牌");
            Assert.IsTrue(g.TurnManager.GetDeckOf(1).Contains(c1) && g.TurnManager.GetDeckOf(1).Contains(c3));
        }

        [Scenario("SCN-BQ011-SEARCH-THREE-WITH-SECRET-OR-DECK-SIZE")]
        public void TestBQ011_有隐秘改为寻找3张封印本方秘社_且兼容牌库不足3张()
        {
            // 分支 A：本方秘社有【隐秘】且牌库 5 张 → 必须寻找 3 张封印在本方秘社上
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);
                CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);

                var d1 = PutOnDeckTop(g, 1, MakeChar("bq011-h1", "牌1"));
                var d2 = PutOnDeckTop(g, 1, MakeChar("bq011-h2", "牌2"));
                var d3 = PutOnDeckTop(g, 1, MakeChar("bq011-h3", "牌3"));
                var d4 = PutOnDeckTop(g, 1, MakeChar("bq011-h4", "牌4"));
                var d5 = PutOnDeckTop(g, 1, MakeChar("bq011-h5", "牌5"));

                var spell = g.CardManager.CreateCardInstance(LoadCard("BQ", "BQ011_cangyushencengyishi"), 1);
                g.ZoneManager.MoveToHand(spell, 1);

                Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID));
                JzWmFixture.Settle(g);

                var req = gw.PendingRequestAt(0);
                Assert.IsNotNull(req, "有【隐秘】时应弹出多选检索窗");
                Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind);
                Assert.AreEqual(3, req.SelectCount, "有【隐秘】时上限应为 3 张");
                Assert.AreEqual(3, req.SelectMin, "有【隐秘】时为强制寻找 3 张（SelectMin=3）");

                // 显式选择非前三组合（d1, d3, d5）
                gw.AnswerManyAt(0, d1.UID, d3.UID, d5.UID);
                JzWmFixture.Settle(g);

                var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
                Assert.AreEqual(3, p1Council.SealedCards.Count, "本方秘社应封印恰好 3 张牌");
                Assert.AreEqual(p1Council.UID, d1.SealedBy?.UID);
                Assert.AreEqual(p1Council.UID, d3.SealedBy?.UID);
                Assert.AreEqual(p1Council.UID, d5.SealedBy?.UID);
                Assert.AreEqual(2, g.TurnManager.GetDeckOf(1).Count, "牌库应剩余 2 张未选中牌");
                Assert.IsTrue(g.TurnManager.GetDeckOf(1).Contains(d2) && g.TurnManager.GetDeckOf(1).Contains(d4));
            }

            // 分支 B：本方秘社有【隐秘】但牌库仅 2 张 → 上下限均为 2 张，全部封印在本方秘社上
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);
                CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);

                var s1 = PutOnDeckTop(g, 1, MakeChar("bq011-s1", "仅存1"));
                var s2 = PutOnDeckTop(g, 1, MakeChar("bq011-s2", "仅存2"));

                var spell = g.CardManager.CreateCardInstance(LoadCard("BQ", "BQ011_cangyushencengyishi"), 1);
                g.ZoneManager.MoveToHand(spell, 1);

                Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID));
                JzWmFixture.Settle(g);

                var req = gw.PendingRequestAt(0);
                Assert.IsNotNull(req);
                Assert.AreEqual(2, req.SelectCount, "牌库仅 2 张时上限应收敛为 2");
                Assert.AreEqual(2, req.SelectMin, "牌库仅 2 张时下限应收敛为 2");
                gw.AnswerManyAt(0, s2.UID, s1.UID);
                JzWmFixture.Settle(g);

                var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
                Assert.AreEqual(2, p1Council.SealedCards.Count, "牌库全部 2 张牌均应封印在本方秘社上");
                Assert.AreEqual(0, g.TurnManager.GetDeckOf(1).Count);
            }
        }

        // ==================== 6. BQ020 夜巡 ====================

        [Scenario("SCN-BQ020-EXPOSURE-AND-RESPONSE-ADJACENT-COVERT-MOVE-DRAW")]
        public void TestBQ020_暴露非资产开关与快速行动移动本方暗藏者至相邻地区并抓1张()
        {
            var g = NewGame(areas: 3);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            string a0 = JzWmFixture.Area(g, 0);
            string a1 = JzWmFixture.Area(g, 1);
            string a2 = JzWmFixture.Area(g, 2);

            var tmpl = LoadCard("BQ", "BQ020_yexun");
            var card = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(card, 1);

            // 【暴露】非资产开关
            Assert.IsTrue(EstablishAssetEligibility.IsEligible(card), "无【暴露】标志时 BQ020 可用于建立资产");
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsFalse(EstablishAssetEligibility.IsEligible(card), "本方秘社有【暴露】标志时 BQ020 具有非资产");

            // 目标校验：仅限本方暗藏者（排除本方正面角色与敌方暗藏者）
            var ownCovert = JzWmFixture.Field(g, MakeChar("bq020-own-cov", "本方暗藏"), 1, 1);
            ownCovert.SetCovert(true);
            var ownFaceUp = JzWmFixture.Field(g, MakeChar("bq020-own-up", "本方正面"), 1, 1);
            var enemyCovert = JzWmFixture.Field(g, MakeChar("bq020-en-cov", "敌方暗藏"), 2, 1);
            enemyCovert.SetCovert(true);

            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(card, ownCovert), "本方暗藏者应为合法目标");
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(card, ownFaceUp), "正面角色不可作为夜巡目标");
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(card, enemyCovert), "敌方暗藏者不可作为夜巡目标");

            var drawCard = PutOnDeckTop(g, 1, MakeChar("bq020-draw", "夜巡摸牌"));

            // 堆叠非空仍可作为快速行动打出
            g.StackManager.Push(new StackEntry(2, "前置堆叠"));
            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, targetCardUid: ownCovert.UID), "BQ020 应可作为快速行动响应打出");
            JzWmFixture.Invoke(g, "ResolveStackTop");

            // 结算弹出强制相邻地区选择窗（地区一的相邻地区为 a0 与 a2）
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "夜巡结算应弹出相邻地区选择窗");
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, req.RequestKind);
            Assert.AreEqual(1, req.PlayerId, "由打出夜巡的玩家选择相邻地区");
            Assert.IsTrue(req.ForceChoice, "夜巡移动为强制动作（无「可以」）");
            Assert.AreEqual(2, req.OptionUids.Count);
            Assert.IsTrue(req.OptionUids.Contains(a0) && req.OptionUids.Contains(a2));
            Assert.IsFalse(req.OptionUids.Contains(a1), "当前所在地区不是相邻地区");

            // 显式选择第 2 个相邻地区 a2
            gw.AnswerAt(0, a2);
            Assert.AreEqual(a2, ownCovert.ZoneDetailId, "目标本方暗藏者应移动到选中的相邻地区 a2");
            Assert.IsTrue(ownCovert.IsCovert, "移动后仍应保持暗藏者状态");
            Assert.AreEqual(CardZone.Hand, drawCard.CurrentZone, "移动后应抓一张牌");
        }

        [Scenario("SCN-BQ020-NO-DESTINATION-DRAWS-BUT-INVALID-TARGET-FIZZLES")]
        public void TestBQ020_单地区无相邻地区时仍抓1张牌_目标丢失时整张事务卡失效()
        {
            // 分支 A：仅 1 个地区（无相邻地区）→ 移动无效但不阻断逗号后的「抓一张牌」
            {
                var g = NewGame(areas: 1);
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);

                var ownCovert = JzWmFixture.Field(g, MakeChar("bq020-1a-cov", "唯一地区暗藏"), 1, 0);
                ownCovert.SetCovert(true);
                var drawCard = PutOnDeckTop(g, 1, MakeChar("bq020-1a-draw", "仍抓之牌"));

                var spell = g.CardManager.CreateCardInstance(LoadCard("BQ", "BQ020_yexun"), 1);
                g.ZoneManager.MoveToHand(spell, 1);

                Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, targetCardUid: ownCovert.UID));
                JzWmFixture.Settle(g);
                Assert.AreEqual(0, gw.PendingCount, "无相邻地区时不弹窗");
                Assert.AreEqual(JzWmFixture.Area(g, 0), ownCovert.ZoneDetailId, "暗藏者留在原地区");
                Assert.AreEqual(CardZone.Hand, drawCard.CurrentZone, "无「然后」约束，无相邻地区时仍应抓一张牌");
            }

            // 分支 B：目标暗藏者在结算前离开场上 → D16 目标丢失，整张事务卡失效且不抓牌
            {
                var g = NewGame(areas: 3);
                TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);

                var ownCovert = JzWmFixture.Field(g, MakeChar("bq020-lost-cov", "丢失暗藏"), 1, 1);
                ownCovert.SetCovert(true);
                var drawCard = PutOnDeckTop(g, 1, MakeChar("bq020-lost-draw", "不应抓到"));

                var spell = g.CardManager.CreateCardInstance(LoadCard("BQ", "BQ020_yexun"), 1);
                g.ZoneManager.MoveToHand(spell, 1);

                Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, targetCardUid: ownCovert.UID));
                g.CardManager.MoveCardToGraveyard(ownCovert);
                JzWmFixture.Settle(g);

                Assert.AreEqual(CardZone.Deck, drawCard.CurrentZone, "唯一目标丢失时整张事务卡不结算，不应抓牌");
                Assert.AreEqual(CardZone.Graveyard, spell.CurrentZone, "失效的事务卡应进墓地");
            }
        }

        // ==================== 7. BQ074 病理探究 ====================

        [Scenario("SCN-BQ074-EXPOSED-ASSET-DRAW-DISCARD-AND-GAMBIT")]
        public void TestBQ074_暴露非资产与行动抓三弃一_非首项自选弃置且支持手牌神秘学博弈2()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            var tmpl = LoadCard("BQ", "BQ074_binglitanjiu");
            var spell = g.CardManager.CreateCardInstance(tmpl, 1);
            var hold = g.CardManager.CreateCardInstance(MakeChar("bq074-hold", "原手牌"), 1);
            g.ZoneManager.MoveToHand(spell, 1);
            g.ZoneManager.MoveToHand(hold, 1);

            // 【暴露】非资产开关
            Assert.IsTrue(EstablishAssetEligibility.IsEligible(spell), "无【暴露】时 BQ074 可建立资产");
            CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Exposed, 1);
            g.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsFalse(EstablishAssetEligibility.IsEligible(spell), "有【暴露】时 BQ074 不可建立资产");

            var d1 = PutOnDeckTop(g, 1, MakeChar("bq074-d1", "摸一"));
            var d2 = PutOnDeckTop(g, 1, MakeChar("bq074-d2", "摸二"));
            var d3 = PutOnDeckTop(g, 1, MakeChar("bq074-d3", "摸三"));

            Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID), "应可正常打出 BQ074");
            JzWmFixture.Settle(g);

            // 抓 3 后手牌为 4 张，应弹出自选弃 1 窗；显式弃置非首项 d2
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "抓三张牌后应弹出 SelectHandCard 弃置 1 张手牌");
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, req.RequestKind);
            Assert.AreEqual(4, req.OptionUids.Count, "原 1 张 + 摸 3 张 = 4 张手牌可选");
            Assert.IsTrue(req.OptionUids.Contains(d2.UID));
            gw.AnswerAt(0, d2.UID);
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Graveyard, d2.CurrentZone, "选中的 d2 应弃入墓地");
            Assert.AreEqual(3, g.CardManager.GetHandCardsByOwner(1).Count, "抓三弃一后手牌应为 3 张");
            Assert.IsTrue(g.CardManager.GetHandCardsByOwner(1).Contains(hold)
                && g.CardManager.GetHandCardsByOwner(1).Contains(d1)
                && g.CardManager.GetHandCardsByOwner(1).Contains(d3));

            // 另取一张 BQ074 在手牌发动神秘学博弈2
            g.TurnManager.PriorityPlayerId = 1;
            var copy = g.CardManager.CreateCardInstance(tmpl, 1);
            var gambit = FindEffect(tmpl, "BQ074_3_MysticGambit2");
            g.ZoneManager.MoveToHand(copy, 1);
            g.ZoneManager.MoveToHand(g.CardManager.CreateCardInstance(MakeChar("bq074-p2-other", "P2其他牌"), 2), 2);
            var p2Show = g.CardManager.CreateCardInstance(MakeChar("bq074-p2", "P2零", cost: 0), 2);
            g.ZoneManager.MoveToHand(p2Show, 2);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(copy, gambit, null), "BQ074 事务卡在手牌应可发动神秘学博弈2");
            Assert.AreEqual(CardZone.Graveyard, copy.CurrentZone);
            JzWmFixture.Settle(g);
            AnswerSecretDuel(gw, d3, p2Show, expectedWinner: 1, rewardOption: SecretDuelRule.OwnSecretOption);
            JzWmFixture.Settle(g);
            // 原有 1 枚【暴露】与新放 1 枚【隐秘】抵消归 0
            Assert.AreEqual(0, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Exposed), "赢得博弈选放【隐秘】应抵消原 1 枚【暴露】");
            Assert.AreEqual(d3, g.TurnManager.GetDeckOf(1).Last());
            Assert.AreEqual(p2Show, g.TurnManager.GetDeckOf(2).Last());
        }

        // ==================== 8. BQ090 淘汰弱者 ====================

        [Scenario("SCN-BQ090-NONASSET-THREE-COST-LIMIT-AND-GAMBIT")]
        public void TestBQ090_常驻非资产与快速行动消灭印刷费用至多3的目标角色_排除4费与暗藏者()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            var tmpl = LoadCard("BQ", "BQ090_taotairuozhe");
            var card = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(card, 1);

            Assert.IsFalse(EstablishAssetEligibility.IsEligible(card), "BQ090 应为常驻非资产");

            var cost3Enemy = JzWmFixture.Field(g, MakeChar("bq090-c3", "三费敌军", cost: 3), 2, 0);
            var cost0Ally = JzWmFixture.Field(g, MakeChar("bq090-c0", "零费友军", cost: 0), 1, 1);
            var cost4Enemy = JzWmFixture.Field(g, MakeChar("bq090-c4", "四费敌军", cost: 4), 2, 0);
            var cost2Covert = JzWmFixture.Field(g, MakeChar("bq090-cov", "二费暗藏", cost: 2), 2, 0);
            cost2Covert.SetCovert(true);

            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(card, cost3Enemy), "印刷费用=3 的敌方角色应合法");
            Assert.IsTrue(g.CardManager.IsLegalPlayTarget(card, cost0Ally), "印刷费用=0 的本方角色应合法");
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(card, cost4Enemy), "印刷费用=4 的角色不可指定");
            Assert.IsFalse(g.CardManager.IsLegalPlayTarget(card, cost2Covert), "暗藏者不可指定");

            // 快速行动：堆叠非空时仍可打出并消灭 3 费角色
            g.StackManager.Push(new StackEntry(2, "前置堆叠"));
            Assert.IsTrue(g.TurnManager.PlayCard(1, card.UID, targetCardUid: cost3Enemy.UID), "BQ090 应可作为快速行动响应打出");
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(CardZone.Graveyard, cost3Enemy.CurrentZone, "印刷费用 3 的目标角色应被消灭入墓");
            g.StackManager.Clear();
            g.TurnManager.PriorityPlayerId = 1;

            // 手牌发动神秘学博弈2
            var copy = g.CardManager.CreateCardInstance(tmpl, 1);
            var gambit = FindEffect(tmpl, "BQ090_3_MysticGambit2");
            g.ZoneManager.MoveToHand(copy, 1);
            g.ZoneManager.MoveToHand(g.CardManager.CreateCardInstance(MakeChar("bq090-p1-other", "P1其他牌"), 1), 1);
            g.ZoneManager.MoveToHand(g.CardManager.CreateCardInstance(MakeChar("bq090-p2-other", "P2其他牌"), 2), 2);
            var p1Show = g.CardManager.CreateCardInstance(MakeChar("bq090-p1", "P1四费", cost: 4), 1);
            var p2Show = g.CardManager.CreateCardInstance(MakeChar("bq090-p2", "P2一费", cost: 1), 2);
            g.ZoneManager.MoveToHand(p1Show, 1);
            g.ZoneManager.MoveToHand(p2Show, 2);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(copy, gambit, null));
            Assert.AreEqual(CardZone.Graveyard, copy.CurrentZone);
            JzWmFixture.Settle(g);
            AnswerSecretDuel(gw, p1Show, p2Show, expectedWinner: 1, rewardOption: SecretDuelRule.OwnSecretOption);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret));
            Assert.AreEqual(p1Show, g.TurnManager.GetDeckOf(1).Last());
            Assert.AreEqual(p2Show, g.TurnManager.GetDeckOf(2).Last());
        }

        // ==================== 9. BQ102 心理阴影 ====================

        [Scenario("SCN-BQ102-SPIRIT-AND-PAID-TEMPORARY-GRANTS")]
        public void TestBQ102_灵体与快速封印手牌至本方秘社每回合一次获黑刀黑星加1防_回合结束撤销()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            var tmpl = LoadCard("BQ", "BQ102_xinliyinying");
            var quickBuff = FindEffect(tmpl, "BQ102_2_QuickSealHandBuffSelf");
            var shadow = JzWmFixture.Field(g, tmpl, 1, 0);

            Assert.IsTrue(shadow.HasActiveKeyword("灵体"), "心理阴影正面在场应具有灵体");

            // 0 手牌时不可发动快速行动
            Assert.IsFalse(ActivateEligibility.CanActivateEffect(shadow, quickBuff, g.TurnManager, g.PlayerManager, g.CardManager, 1),
                "手牌为空时不可发动封印手牌代价的快速行动");
            Assert.IsFalse(g.EffectEngine.ActivateAbility(shadow, quickBuff, null));

            // 放入 2 张手牌，经网关显式选择第 2 张封印到本方秘社；堆叠非空验证快速行动时机
            var h1 = g.CardManager.CreateCardInstance(MakeChar("bq102-h1", "手牌甲"), 1);
            var h2 = g.CardManager.CreateCardInstance(MakeChar("bq102-h2", "手牌乙"), 1);
            g.ZoneManager.MoveToHand(h1, 1);
            g.ZoneManager.MoveToHand(h2, 1);

            int baseStr = shadow.CurrentStrength;
            int basePow = shadow.CurrentPower;
            int baseDef = shadow.CurrentDefense;

            g.StackManager.Push(new StackEntry(2, "响应验证堆叠"));
            var task = g.TurnManager.ActivateAbilityWithChoicesAsync(1, shadow.UID, quickBuff.EffectId, null, -1);
            var costReq = gw.PendingRequestAt(0);
            Assert.IsNotNull(costReq, "快速行动封印手牌代价应弹出 SelectZoneCard");
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, costReq.RequestKind);
            Assert.IsTrue(costReq.OptionUids.Contains(h1.UID) && costReq.OptionUids.Contains(h2.UID));

            gw.AnswerAt(0, h2.UID);
            Assert.IsTrue(task.IsCompleted && task.Result, "选择第 2 张手牌作封印代价后应成功响应入栈");

            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            Assert.AreEqual(CardZone.SealedZone, h2.CurrentZone, "选中的手牌应在入栈前封印进 SealedZone");
            Assert.AreEqual(p1Council.UID, h2.SealedBy?.UID, "选中的手牌应封印在本方秘社上");
            Assert.AreEqual(CardZone.Hand, h1.CurrentZone, "未选中的手牌应留在手牌中");

            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.AreEqual(baseStr + 1, shadow.CurrentStrength, "应获得［黑刀］（战斗 +1）");
            Assert.AreEqual(basePow + 1, shadow.CurrentPower, "应获得［黑星］（势力 +1）");
            Assert.AreEqual(baseDef + 1, shadow.CurrentDefense, "应获得 +1 防御力");

            // 同回合第二次发动必须被 MaxUsesPerTurn=1 拦截（即使仍有手牌 h1）
            g.StackManager.Clear();
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(ActivateEligibility.CheckActivateEffect(shadow, quickBuff, g.TurnManager, g.PlayerManager, g.CardManager, out string limitReason, 1),
                "该能力每回合只能发动一次");
            Assert.IsTrue(limitReason != null && limitReason.Contains("次数"), $"拒绝原因应明确指出次数用尽，实际：{limitReason}");
            Assert.IsFalse(g.EffectEngine.ActivateAbility(shadow, quickBuff, null, -1, null, null, null, null, new List<string> { h1.UID }),
                "同回合第二次发动必须被拒绝");
            Assert.AreEqual(CardZone.Hand, h1.CurrentZone, "被限次拒绝时不得消费手牌");

            // 回合结束撤销全部增益
            g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
            Assert.AreEqual(baseStr, shadow.CurrentStrength, "回合结束应撤销［黑刀］");
            Assert.AreEqual(basePow, shadow.CurrentPower, "回合结束应撤销［黑星］");
            Assert.AreEqual(baseDef, shadow.CurrentDefense, "回合结束应撤销 +1 防御力");
        }

        [Scenario("SCN-BQ102-REAL-HAND-GAMBIT-AND-SEPARATE-FIELD-ABILITY")]
        public void TestBQ102_在手牌仅可发动神秘学博弈2在场上仅可发动快速封印_区隔互不串扰()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            var tmpl = LoadCard("BQ", "BQ102_xinliyinying");
            var fieldBuff = FindEffect(tmpl, "BQ102_2_QuickSealHandBuffSelf");
            var handGambit = FindEffect(tmpl, "BQ102_3_MysticGambit2");

            var inHand = g.CardManager.CreateCardInstance(tmpl, 1);
            var extraHand = g.CardManager.CreateCardInstance(MakeChar("bq102-extra", "余手牌", cost: 4), 1);
            var enemyHand = g.CardManager.CreateCardInstance(MakeChar("bq102-en", "敌手牌", cost: 1), 2);
            g.ZoneManager.MoveToHand(inHand, 1);
            g.ZoneManager.MoveToHand(g.CardManager.CreateCardInstance(MakeChar("bq102-p1-other", "P1其他牌"), 1), 1);
            g.ZoneManager.MoveToHand(g.CardManager.CreateCardInstance(MakeChar("bq102-p2-other", "P2其他牌"), 2), 2);
            g.ZoneManager.MoveToHand(extraHand, 1);
            g.ZoneManager.MoveToHand(enemyHand, 2);

            // 在手牌：仅神秘学博弈2 可发动，场上快速封印不可发动
            Assert.IsFalse(ActivateEligibility.CanActivateEffect(inHand, fieldBuff, g.TurnManager, g.PlayerManager, g.CardManager, 1),
                "在手牌时不得发动场上快速封印能力");
            Assert.IsTrue(ActivateEligibility.CanActivateEffect(inHand, handGambit, g.TurnManager, g.PlayerManager, g.CardManager, 1),
                "在手牌时应可发动神秘学博弈2");

            var viewHand = LegalityProjection.Build(g.CardManager, g.PlayerManager, g.TurnManager, g.ZoneManager, 1);
            Assert.IsTrue(viewHand.ActivationAbilities.Any(a => a.SourceUid == inHand.UID && a.EffectId == handGambit.EffectId && a.Activatable));
            Assert.IsTrue(viewHand.ActivationAbilities.Any(a => a.SourceUid == inHand.UID && a.EffectId == fieldBuff.EffectId && !a.Activatable));

            // 另一张在争夺区：仅场上快速封印可发动，神秘学博弈2 不可发动
            var onField = JzWmFixture.Field(g, tmpl, 1, 0);
            Assert.IsTrue(ActivateEligibility.CanActivateEffect(onField, fieldBuff, g.TurnManager, g.PlayerManager, g.CardManager, 1),
                "在场上且有手牌时应可发动快速封印能力");
            Assert.IsFalse(ActivateEligibility.CanActivateEffect(onField, handGambit, g.TurnManager, g.PlayerManager, g.CardManager, 1),
                "在场上时不得发动手牌行动神秘学博弈2");

            // 实际发动手牌那张的神秘学博弈2 并走完隐秘对抗
            Assert.IsTrue(g.EffectEngine.ActivateAbility(inHand, handGambit, null));
            Assert.AreEqual(CardZone.Graveyard, inHand.CurrentZone);
            JzWmFixture.Settle(g);
            AnswerSecretDuel(gw, extraHand, enemyHand, expectedWinner: 1, rewardOption: SecretDuelRule.OwnSecretOption);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret));
            Assert.AreEqual(extraHand, g.TurnManager.GetDeckOf(1).Last());
            Assert.AreEqual(enemyHand, g.TurnManager.GetDeckOf(2).Last());
        }
    }
}
