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
    /// 【BQ 第三批（T-IMPL-BQ-B2）·10 张封印/标志类规则齐备卡与 7 项共享原语单元测试】
    /// 覆盖：`BQ001, BQ005, BQ010, BQ012, BQ018, BQ053, BQ064, BQ084, BQ096, BQ097`。
    /// 全部用例走真实生产触发/网关/结算路径，禁止使用首项兜底应答，多候选窗显式指定非首候选 uid。
    /// </summary>
    public class BqThirdBatchTests : TestRunner
    {
        private static void RegisterThirdBatch()
        {
            Cards.Effects.AllEffects.RegisterAll();
            BQEffects.RegisterAll();
        }

        private static GameInitializer NewGame(int areas = 3, bool seedAssets = true)
        {
            RegisterThirdBatch();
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
                        var t = JzWmFixture.Probe($"bq3-asset-{pid}-{i}");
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

        private static PlayerCardData LoadBq(string uid)
        {
            RegisterThirdBatch();
            var t = ResourceLoader.Load<PlayerCardData>($"res://Cards/Data/PlayerCards/BQ/{uid}.tres");
            Assert.IsNotNull(t, $"应加载 BQ 卡模板：{uid}");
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
            CardColor color = CardColor.Brown,
            MagicDomain? domain = null,
            params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? uid,
                Cost = cost,
                Defense = defense,
                CategoryFlag = CardCategory.Character,
                _effectsInjected = true,
            };
            t.Colors.Add(color);
            if (domain.HasValue) t.MagicDomains.Add(domain.Value);
            foreach (var s in subs) t.SubCategories.Add(s);
            return t;
        }

        private static PlayerCardData MakeSorcery(
            string uid,
            string cardName = null,
            int cost = 1,
            MagicDomain? domain = null)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? uid,
                Cost = cost,
                Defense = -1,
                CategoryFlag = CardCategory.Sorcery,
                _effectsInjected = true,
            };
            if (domain.HasValue) t.MagicDomains.Add(domain.Value);
            return t;
        }

        private static PlayerCardData MakeAttachment(string uid, string cardName = null)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? uid,
                Cost = 1,
                Defense = -1,
                CategoryFlag = CardCategory.Attachment,
                _effectsInjected = true,
            };
            t.TargetRules = new Array<TargetRule> { TargetRule.Make(TargetKind.Area) };
            return t;
        }

        private static PlayerCardData MakeSpiritChar(string uid, string cardName = null, int cost = 2)
        {
            var t = MakeChar(uid, cardName, cost: cost, defense: 3, domain: MagicDomain.Star);
            t.EffectDataList.Add(new EffectData
            {
                EffectId = $"{uid}_Spirit",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "灵体",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "灵体", Amount = 1 },
                },
                Duration = "常驻",
            });
            return t;
        }

        private static int GetCounter(CardInstance card, string marker)
            => card?.Counters != null && card.Counters.TryGetValue(marker, out int v) ? v : 0;

        // ==================== 1. BQ001 脑叶专家 ====================

        [Scenario("SCN-BQ001-ACTUAL-ANCHOR-DUEL-BONUS")]
        public void TestBQ001_隐秘对抗按本方秘社封印精神锚点数加值_他名与敌方秘社不计()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            var expert = JzWmFixture.Field(g, LoadBq("BQ001_naoyezhuanjia"), 1, 0);
            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            var p2Council = CouncilMarks.GetCouncil(g.ZoneManager, 2);
            Assert.IsNotNull(p1Council);
            Assert.IsNotNull(p2Council);

            // P1 秘社封印：2 张「精神锚点」+ 1 张他名牌；P2 秘社封印：1 张「精神锚点」
            var a1 = g.CardManager.CreateCardInstance(MakeSorcery("bq001-a1", "精神锚点"), 1);
            var a2 = g.CardManager.CreateCardInstance(MakeSorcery("bq001-a2", "精神锚点"), 1);
            var other = g.CardManager.CreateCardInstance(MakeSorcery("bq001-other", "杂牌"), 1);
            var enemyAnchor = g.CardManager.CreateCardInstance(MakeSorcery("bq001-enemy-a", "精神锚点"), 2);
            g.TurnManager.SealCard(a1, p1Council);
            g.TurnManager.SealCard(a2, p1Council);
            g.TurnManager.SealCard(other, p1Council);
            g.TurnManager.SealCard(enemyAnchor, p2Council);
            JzWmFixture.Settle(g);

            // 原语自检：3 段旧语法统计全部（3），4 段新语法按名称精确筛选（2）
            Assert.AreEqual(3, JzWmFixture.Count(g, expert, "计数:秘社封印牌:自己"), "3 段旧语法应向后兼容统计全部 3 张封印牌");
            Assert.AreEqual(2, JzWmFixture.Count(g, expert, "计数:秘社封印牌:自己:名称:精神锚点"), "带过滤段应只数本方秘社上精确名为「精神锚点」的 2 张");

            // 实战隐秘对抗：P1 展示 1 费（1+2=3） vs P2 展示 2 费（2）⇒ P1 获胜
            var p1Dummy = g.CardManager.CreateCardInstance(MakeChar("bq001-p1-d", cost: 0), 1);
            var p1Shown = g.CardManager.CreateCardInstance(MakeChar("bq001-p1-s", cost: 1), 1);
            var p2Dummy = g.CardManager.CreateCardInstance(MakeChar("bq001-p2-d", cost: 0), 2);
            var p2Shown = g.CardManager.CreateCardInstance(MakeChar("bq001-p2-s", cost: 2), 2);
            g.ZoneManager.MoveToHand(p1Dummy, 1);
            g.ZoneManager.MoveToHand(p1Shown, 1);
            g.ZoneManager.MoveToHand(p2Dummy, 2);
            g.ZoneManager.MoveToHand(p2Shown, 2);

            _ = g.EffectEngine.PmStartSecretDuelAsync(1);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0)?.RequestKind);
            gw.AnswerAt(0, p1Shown.UID); // 显式选第 2 张
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0)?.RequestKind);
            gw.AnswerAt(0, p2Shown.UID); // 显式选第 2 张

            var reward = gw.PendingRequestAt(0);
            Assert.IsNotNull(reward, "P1 展示 1 费 + 2 枚精神锚点加值 = 3 > P2 的 2，应由 P1 获胜选奖励");
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward.RequestKind);
            Assert.AreEqual(1, reward.PlayerId);
            gw.AnswerAt(0, SecretDuelRule.OwnSecretOption);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret));
        }

        [Scenario("SCN-BQ008-DOUBLE-ANCHORS-CHANGES-ACTUAL-DUEL")]
        public void TestBQ008_本方锚点双计使脑叶专家赢下真实隐秘对抗()
        {
            foreach (bool publicSource in new[] { false, true })
            {
                var game = NewGame();
                ClearHandsAndDecks(game);
                TestGateway.Install(game, new AutoAnswerGateway());
                JzWmFixture.Field(game, LoadBq("BQ001_naoyezhuanjia"));
                var source = BtFixture.Hand(game, "BQ008_feinandierhaliman");
                var area = JzWmFixture.Area(game);
                game.PlayerManager.GrantTemporaryMana(1, 10);
                Assert.IsTrue(publicSource ? game.TurnManager.PlayCard(1, source.UID, targetUid: area)
                    : game.TurnManager.DeployCovert(1, source.UID, area));
                JzWmFixture.Settle(game);
                var own = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var opponent = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, "BQ009_jingshenmaodian", 2), own));
                Assert.IsTrue(game.TurnManager.SealCard(game.CardManager.CreateCardInstance(MakeSorcery("bq008-duel-ordinary"), 1), own));
                Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, "BQ009_jingshenmaodian", 2), opponent));
                JzWmFixture.Settle(game);

                var shown1 = game.CardManager.CreateCardInstance(MakeChar("bq008-shown1", cost: 1), 1);
                var shown2 = game.CardManager.CreateCardInstance(MakeChar("bq008-shown2", cost: 2), 2);
                for (int player = 1; player <= 2; player++)
                    game.ZoneManager.MoveToHand(game.CardManager.CreateCardInstance(MakeChar($"bq008-decoy{player}"), player), player);
                game.ZoneManager.MoveToHand(shown1, 1);
                game.ZoneManager.MoveToHand(shown2, 2);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                _ = game.EffectEngine.PmStartSecretDuelAsync(1);
                gateway.AnswerAt(0, shown1.UID);
                gateway.AnswerAt(0, shown2.UID);

                if (publicSource)
                {
                    var reward = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward?.RequestKind);
                    Assert.AreEqual(1, reward.PlayerId);
                    gateway.AnswerAt(0, SecretDuelRule.OwnSecretOption);
                }
                Assert.AreEqual(publicSource ? 1 : 0, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret));
                Assert.AreEqual(0, gateway.PendingCount);
            }
        }

        [Scenario("SCN-BQ001-UNCOVER-SEAL-STAR-AND-DRAW")]
        public void TestBQ001_现身触发选星领域手牌封印本方秘社并抓牌_无星领域手牌时不抓牌()
        {
            // 正例：2 张【星】领域 + 1 张非【星】领域手牌 → 候选仅含【星】领域，显式选第 2 张，封印并抓 1
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);

                var drawTop = PutOnDeckTop(g, 1, MakeChar("bq001-draw-top"));
                var nonStar = g.CardManager.CreateCardInstance(MakeChar("bq001-mind", domain: MagicDomain.Mind), 1);
                var star1 = g.CardManager.CreateCardInstance(MakeChar("bq001-star-1", domain: MagicDomain.Star), 1);
                var star2 = g.CardManager.CreateCardInstance(MakeChar("bq001-star-2", domain: MagicDomain.Star), 1);
                g.ZoneManager.MoveToHand(nonStar, 1);
                g.ZoneManager.MoveToHand(star1, 1);
                g.ZoneManager.MoveToHand(star2, 1);

                var expert = g.CardManager.CreateCardInstance(LoadBq("BQ001_naoyezhuanjia"), 1);
                expert.SetCovert(true);
                g.ZoneManager.MoveToArea(expert, JzWmFixture.Area(g, 0), 1);
                Assert.IsTrue(g.CardManager.RevealCard(expert), "脑叶专家现身应成功");
                JzWmFixture.Settle(g);

                var req = gw.PendingRequestAt(0);
                Assert.IsNotNull(req, "现身触发应下发 SelectHandCard 选【星】领域牌");
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, req.RequestKind);
                Assert.IsFalse(req.OptionUids.Contains(nonStar.UID), "非【星】领域手牌不得进入候选");
                Assert.AreEqual(2, req.OptionUids.Count, "应仅列出 2 张【星】领域手牌");
                gw.AnswerAt(0, star2.UID); // 显式选第 2 张
                JzWmFixture.Settle(g);

                var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
                Assert.AreEqual(CardZone.SealedZone, star2.CurrentZone, "所选【星】领域牌应被封印");
                Assert.IsTrue(p1Council.SealedCards.Contains(star2), "应封印在本方秘社上");
                Assert.AreEqual(CardZone.Hand, drawTop.CurrentZone, "完成封印后应抓 1 张牌");
            }

            // 反例：手牌无【星】领域牌 → 未完成封印，ThenDependent 阻断抓牌
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                ClearHandsAndDecks(g);

                var drawTop = PutOnDeckTop(g, 1, MakeChar("bq001-no-draw-top"));
                var nonStar = g.CardManager.CreateCardInstance(MakeChar("bq001-only-mind", domain: MagicDomain.Mind), 1);
                g.ZoneManager.MoveToHand(nonStar, 1);

                var expert = g.CardManager.CreateCardInstance(LoadBq("BQ001_naoyezhuanjia"), 1);
                expert.SetCovert(true);
                g.ZoneManager.MoveToArea(expert, JzWmFixture.Area(g, 0), 1);
                Assert.IsTrue(g.CardManager.RevealCard(expert));
                JzWmFixture.Settle(g);

                Assert.AreEqual(0, gw.PendingCount, "无【星】领域手牌时不应弹出选牌窗");
                Assert.AreEqual(CardZone.Deck, drawTop.CurrentZone, "未完成封印时 ThenDependent 必须阻断抓牌");
            }
        }

        // ==================== 2. BQ005 多重梦境迷宫 ====================

        [Scenario("SCN-BQ005-NONASSET-AND-UNTAP-ON-OWN-COUNCIL-SEAL")]
        public void TestBQ005_非资产与本方秘社封印触发重置_敌方秘社与角色封印不触发()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            var tmpl = LoadBq("BQ005_duozhongmengjingmigong");
            var inHand = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(inHand, 1);
            Assert.IsFalse(EstablishAssetEligibility.IsEligible(inHand), "BQ005 具有非资产，不得用于建立资产");

            var maze = JzWmFixture.Field(g, tmpl, 1, 0);
            var ally = JzWmFixture.Field(g, MakeChar("bq005-ally"), 1, 0);
            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            var p2Council = CouncilMarks.GetCouncil(g.ZoneManager, 2);

            maze.SetTapped(true);
            Assert.IsTrue(maze.IsTapped);

            // 反例 1：封印至敌方秘社不触发重置
            var cEnemy = g.CardManager.CreateCardInstance(MakeSorcery("bq005-s1"), 1);
            g.TurnManager.SealCard(cEnemy, p2Council);
            JzWmFixture.Settle(g);
            Assert.IsTrue(maze.IsTapped, "牌被封印至敌方秘社不得重置多重梦境迷宫");

            // 反例 2：封印至本方角色（非秘社）不触发重置
            var cChar = g.CardManager.CreateCardInstance(MakeSorcery("bq005-s2"), 1);
            g.TurnManager.SealCard(cChar, ally);
            JzWmFixture.Settle(g);
            Assert.IsTrue(maze.IsTapped, "牌被封印至角色（非秘社）不得重置多重梦境迷宫");

            // 正例：任意牌被封印至本方秘社 → 触发重置多重梦境迷宫
            var cCouncil = g.CardManager.CreateCardInstance(MakeSorcery("bq005-s3"), 2);
            g.TurnManager.SealCard(cCouncil, p1Council);
            JzWmFixture.Settle(g);
            Assert.IsFalse(maze.IsTapped, "牌被封印至本方秘社后应触发重置多重梦境迷宫");
        }

        [Scenario("SCN-BQ005-TAP-REAL-PERMANENT-KINDS")]
        public void TestBQ005_快速行动横置目标角色附属或资产_三路合法与可指定自身()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            var tmpl = LoadBq("BQ005_duozhongmengjingmigong");
            var act = FindEffect(tmpl, "BQ005_3_QuickTapAnyPermanent");
            var maze = JzWmFixture.Field(g, tmpl, 1, 0);
            var enemyChar = JzWmFixture.Field(g, MakeChar("bq005-echar"), 2, 1);
            var enemyAtt = g.CardManager.CreateCardInstance(MakeAttachment("bq005-eatt"), 2);
            g.ZoneManager.AttachAndRegister(enemyAtt, null, JzWmFixture.Area(g, 1));
            var enemyAsset = g.ZoneManager.GetZoneCards(CardZone.AssetZone, 2)[0];

            // 三路候选与自身合法性全路径校验（TargetZonePool.CollectUnified + ActivateEligibility）
            var unified = TargetZonePool.CollectUnified(act.Target, 1, g.CardManager, g.ZoneManager, g.PlayerManager, maze.ZoneDetailId, maze);
            Assert.IsTrue(unified.Contains(enemyChar), "候选池应包含正面角色");
            Assert.IsTrue(unified.Contains(enemyAtt), "候选池应包含附属");
            Assert.IsTrue(unified.Contains(enemyAsset), "候选池应包含资产");
            Assert.IsTrue(unified.Contains(maze), "未写「其他」，候选池应包含自身");
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(maze, act, enemyChar, g.CardManager, g.PlayerManager));
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(maze, act, enemyAtt, g.CardManager, g.PlayerManager));
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(maze, act, enemyAsset, g.CardManager, g.PlayerManager));
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(maze, act, maze, g.CardManager, g.PlayerManager));

            // 实测横置敌方角色
            Assert.IsTrue(g.EffectEngine.ActivateAbility(maze, act, enemyChar));
            JzWmFixture.Settle(g);
            Assert.IsTrue(maze.IsTapped, "发动代价应横置自身");
            Assert.IsTrue(enemyChar.IsTapped, "应横置目标角色");

            // 重置后再实测横置敌方附属
            maze.SetTapped(false);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(maze, act, enemyAtt));
            JzWmFixture.Settle(g);
            Assert.IsTrue(enemyAtt.IsTapped, "应横置目标附属");

            // 重置后再实测横置敌方资产
            maze.SetTapped(false);
            Assert.IsTrue(g.EffectEngine.ActivateAbility(maze, act, enemyAsset));
            JzWmFixture.Settle(g);
            Assert.IsTrue(enemyAsset.IsTapped, "应横置目标资产");
        }

        // ==================== 3. BQ010 读心术 ====================

        [Scenario("SCN-BQ010-YELLOW-ASSET-SELF-SEAL-AND-FRIENDLY-COUNCIL-INSPECTION")]
        public void TestBQ010_隐秘对抗后资产具黄自封印本方秘社_无牌库双持并连锁触发检视手牌()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendPlayer = true });
            ClearHandsAndDecks(g);

            var tmpl = LoadBq("BQ010_duxinshu");
            var dummy1 = g.CardManager.CreateCardInstance(MakeChar("bq010-d1", cost: 0), 1);
            var mindRead = g.CardManager.CreateCardInstance(tmpl, 1);
            var p2Card = g.CardManager.CreateCardInstance(MakeChar("bq010-p2-hand", cost: 5), 2);
            var p2Keep = g.CardManager.CreateCardInstance(MakeChar("bq010-p2-keep", cost: 1), 2);
            g.ZoneManager.MoveToHand(dummy1, 1);
            g.ZoneManager.MoveToHand(mindRead, 1);
            g.ZoneManager.MoveToHand(p2Card, 2);
            g.ZoneManager.MoveToHand(p2Keep, 2);

            _ = g.EffectEngine.PmStartSecretDuelAsync(1);
            gw.AnswerAt(0, mindRead.UID); // P1 显式选读心术（1 费 + 2 隐秘 = 3）
            gw.AnswerAt(0, p2Card.UID);   // P2 展示 5 费 → P2 胜

            var reward = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward?.RequestKind);
            gw.AnswerAt(0, SecretDuelRule.OwnSecretOption);

            // 结算 OnSecretDuelEnded 自封印（期间先回牌库底，再从牌库移除并封印至 P1 秘社）
            JzWmFixture.Settle(g);

            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            Assert.AreEqual(CardZone.SealedZone, mindRead.CurrentZone, "资产区有【黄】时对抗后读心术应封印在本方秘社");
            Assert.IsTrue(p1Council.SealedCards.Contains(mindRead), "读心术应在 P1 秘社 SealedCards 中");
            Assert.IsFalse(g.TurnManager.GetDeckOf(1).Contains(mindRead), "必须从牌库列表移除，严禁牌库与封印区双持");

            // 连锁触发 BQ010_4：当读心术被封印在本方秘社上时，选择目标玩家并检视手牌
            var playerReq = gw.PendingRequestAt(0);
            Assert.IsNotNull(playerReq, "自封印至本方秘社应连锁触发 SelectPlayer 选择检视对象");
            Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, playerReq.RequestKind);
            gw.AnswerPlayerAt(0, 2);
            JzWmFixture.Settle(g);

            Assert.IsTrue(gw.CountOf(ChoiceRequest.Kind.InspectCards) >= 1, "结算后应下发 InspectCards 检视目标玩家手牌");
        }

        [Scenario("SCN-BQ010-NO-YELLOW-OR-WRONG-SEAL-HOST")]
        public void TestBQ010_无黄资产不自封印_封印于敌方秘社或角色不触发检视()
        {
            // 反例 A：无【黄】资产 → 隐秘对抗后不自封印
            {
                var g = NewGame(seedAssets: false);
                var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendPlayer = true });
                ClearHandsAndDecks(g);
                JzWmFixture.Asset(g, 1, CardColor.Red); // 仅红资产，无黄

                var mindRead = g.CardManager.CreateCardInstance(LoadBq("BQ010_duxinshu"), 1);
                var p2Card = g.CardManager.CreateCardInstance(MakeChar("bq010-no-y-p2", cost: 5), 2);
                g.ZoneManager.MoveToHand(g.CardManager.CreateCardInstance(MakeChar("bq010-no-y-p1-keep"), 1), 1);
                g.ZoneManager.MoveToHand(g.CardManager.CreateCardInstance(MakeChar("bq010-no-y-p2-keep"), 2), 2);
                g.ZoneManager.MoveToHand(mindRead, 1);
                g.ZoneManager.MoveToHand(p2Card, 2);

                _ = g.EffectEngine.PmStartSecretDuelAsync(1);
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0)?.RequestKind);
                gw.AnswerAt(0, mindRead.UID);
                Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gw.PendingRequestAt(0)?.RequestKind);
                gw.AnswerAt(0, p2Card.UID);
                Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, gw.PendingRequestAt(0)?.RequestKind);
                gw.AnswerAt(0, SecretDuelRule.OwnSecretOption);
                JzWmFixture.Settle(g);

                Assert.AreEqual(CardZone.Deck, mindRead.CurrentZone, "无【黄】资产时读心术应留在牌库，不得自封印");
                Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectPlayer), "未封印不应触发检视");
            }

            // 反例 B：读心术被封印在敌方秘社或角色上 → 不触发 BQ010_4
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendPlayer = true });
                var mindRead = g.CardManager.CreateCardInstance(LoadBq("BQ010_duxinshu"), 1);
                var allyChar = JzWmFixture.Field(g, MakeChar("bq010-host-char"), 1, 0);
                var p2Council = CouncilMarks.GetCouncil(g.ZoneManager, 2);

                g.TurnManager.SealCard(mindRead, p2Council);
                JzWmFixture.Settle(g);
                Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectPlayer), "封印在敌方秘社不得触发读心术检视");

                g.TurnManager.SealCard(mindRead, allyChar);
                JzWmFixture.Settle(g);
                Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectPlayer), "封印在角色（非秘社）不得触发读心术检视");
            }
        }

        [Scenario("SCN-BQ010-PAID-INSPECT-TARGET-HAND-AND-INDEPENDENT-DRAW")]
        public void TestBQ010_暴露非资产条件生效_行动打出检视手牌并独立抓牌()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            var tmpl = LoadBq("BQ010_duxinshu");
            var mindRead = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(mindRead, 1);
            var drawTop = PutOnDeckTop(g, 1, MakeChar("bq010-cast-draw"));

            // 【暴露】非资产：无暴露时可建立资产；有暴露时禁止建立资产
            Assert.IsTrue(EstablishAssetEligibility.IsEligible(mindRead), "无【暴露】标志时读心术可用于建立资产");
            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            CouncilMarks.Add(p1Council, g.CardManager, CouncilMarks.Exposed, 1);
            Assert.IsFalse(EstablishAssetEligibility.IsEligible(mindRead), "本方秘社有【暴露】标志时读心术获得非资产");
            CouncilMarks.Remove(p1Council, g.CardManager, CouncilMarks.Exposed, 1);
            Assert.IsTrue(EstablishAssetEligibility.IsEligible(mindRead), "移除【暴露】标志后恢复可建立资产");

            // 打出读心术指定 P2（P2 手牌为空）仍应独立抓 1 张牌
            Assert.IsTrue(g.TurnManager.PlayCard(1, mindRead.UID, targetPlayerId: 2), "打出读心术应成功");
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, drawTop.CurrentZone, "即使目标玩家手牌为空，抓一张牌为独立句仍应抓 1");
            Assert.AreEqual(CardZone.Graveyard, mindRead.CurrentZone, "事务卡结算完应进墓地");

            var nextTop = PutOnDeckTop(g, 1, MakeChar("bq010-second-draw"));
            var rivalHand = g.CardManager.CreateCardInstance(MakeChar("bq010-rival-hand"), 2);
            g.ZoneManager.MoveToHand(rivalHand, 2);
            var nextRead = BtFixture.Hand(g, tmpl.UID);
            g.TurnManager.PriorityPlayerId = 1;
            gw.SuspendInspect = true;
            Assert.IsTrue(g.TurnManager.PlayCard(1, nextRead.UID, targetPlayerId: 2), g.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(g);
            var inspect = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.InspectCards, inspect?.RequestKind);
            Assert.AreEqual(1, inspect.PlayerId);
            Assert.IsTrue(inspect.OptionUids.Contains(rivalHand.UID));
            Assert.IsFalse(inspect.OptionUids.Contains(drawTop.UID));
            gw.AnswerManyAt(0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(CardZone.Hand, nextTop.CurrentZone);
            Assert.AreEqual(CardZone.Graveyard, nextRead.CurrentZone);
        }

        // ==================== 4. BQ012 水镜占卜 ====================

        [Scenario("SCN-BQ012-ADD-DIVINATION-THEN-PREDICT-AND-DRAW")]
        public void TestBQ012_水镜占卜先放卜卦标志再按最新总数预测并抓等量牌()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            ClearHandsAndDecks(g);

            var d1 = PutOnDeckTop(g, 1, MakeChar("bq012-d1"));
            var d2 = PutOnDeckTop(g, 1, MakeChar("bq012-d2"));
            var d3 = PutOnDeckTop(g, 1, MakeChar("bq012-d3"));
            var d4 = PutOnDeckTop(g, 1, MakeChar("bq012-d4"));

            var cast1 = g.CardManager.CreateCardInstance(LoadBq("BQ012_shuijingzhanbu"), 1);
            var cast2 = g.CardManager.CreateCardInstance(LoadBq("BQ012_shuijingzhanbu"), 1);
            g.ZoneManager.MoveToHand(cast1, 1);
            g.ZoneManager.MoveToHand(cast2, 1);
            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);

            // 第一次打出：0 → 1 个卜卦标志，预测 1，抓 1
            Assert.IsTrue(g.TurnManager.PlayCard(1, cast1.UID));
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, GetCounter(p1Council, "卜卦标志"), "第一次打出应先放置 1 个卜卦标志");
            var pred1 = gw.PendingRequestAt(0);
            Assert.IsNotNull(pred1, "应弹出预测 1 窗口");
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, pred1.RequestKind);
            Assert.AreEqual(1, pred1.Amount, "第一次 X 应计入刚放下的标志 = 1");
            gw.AnswerOnlyCandidate();
            JzWmFixture.Settle(g);

            int handAfter1 = g.CardManager.GetHandCardsByOwner(1).Count;
            Assert.AreEqual(2, handAfter1, "原余 cast2 + 新抓 1 张 = 2 张手牌");
            Assert.AreEqual(1, JzWmFixture.Count(g, cast2, "计数:卡上标志:卜卦标志:己方秘社"), "EffectValueResolver 应支持己方秘社计数");

            // 第二次打出：1 → 2 个卜卦标志，预测 2，抓 2（且挂起预测后 Resume 仍保留 $X=2）
            Assert.IsTrue(g.TurnManager.PlayCard(1, cast2.UID));
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, GetCounter(p1Council, "卜卦标志"), "第二次打出应累计至 2 个卜卦标志");
            var pred2 = gw.PendingRequestAt(0);
            Assert.IsNotNull(pred2, "应弹出预测 2 窗口");
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, pred2.RequestKind);
            Assert.AreEqual(2, pred2.Amount, "第二次 X 应实时重算为 2");
            gw.AnswerLast(); // 显式非首候选
            JzWmFixture.Settle(g);

            Assert.AreEqual(3, g.CardManager.GetHandCardsByOwner(1).Count, "第二次应再抓 2 张牌，共余 3 张手牌");
            Assert.AreEqual(1, g.TurnManager.GetDeckOf(1).Count, "4 张牌库抓走 1+2=3 张后应剩 1 张");
            Assert.IsNotNull(d1); Assert.IsNotNull(d2); Assert.IsNotNull(d3); Assert.IsNotNull(d4);
        }

        // ==================== 5. BQ018 仲夏欢宴 ====================

        [Scenario("SCN-BQ018-SPIRIT-AND-ACTUAL-WEIMING-WIN")]
        public void TestBQ018_威名灵体与秘社封印精神锚点进场授白刀黑刀屏障_回合结束撤销()
        {
            // 反例：本方秘社仅有他名封印牌、或敌方秘社封印有「精神锚点」→ 条件不满足，不触发
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
                var p2Council = CouncilMarks.GetCouncil(g.ZoneManager, 2);

                g.TurnManager.SealCard(g.CardManager.CreateCardInstance(MakeSorcery("bq018-other", "非锚点"), 1), p1Council);
                g.TurnManager.SealCard(g.CardManager.CreateCardInstance(MakeSorcery("bq018-eanchor", "精神锚点"), 2), p2Council);
                JzWmFixture.Settle(g);

                var feast = JzWmFixture.Field(g, LoadBq("BQ018_zhongxiahuanyan"), 1, 0);
                JzWmFixture.Settle(g);

                Assert.IsFalse(JzWmFixture.Condition(g, feast, "秘社封印有", "精神锚点"), "敌方秘社或他名封印牌不得满足「秘社封印有」");
                Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.SelectTarget), "条件不满足时不得弹出选目标窗");
                Assert.IsTrue(feast.HasActiveKeyword("灵体"), "仲夏欢宴常驻具有灵体");
                Assert.IsTrue(feast.HasActiveKeyword("威名"));
                string area = JzWmFixture.Area(g);
                int before = g.AreaManager.GetPowerMark(area, 1);
                bool completed = false;
                g.CombatManager.ResolveAreaCombat(CombatManager.CombatType.Strength, area, 1, () => completed = true);
                Assert.IsTrue(completed);
                JzWmFixture.Settle(g);
                Assert.AreEqual(before + 1, g.AreaManager.GetPowerMark(area, 1));
            }

            // 正例：本方秘社封印有「精神锚点」→ 候选仅含灵体角色（排除非灵体，含自身与另一灵体），授白刀+黑刀+屏障直到回合结束
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);

                g.TurnManager.SealCard(g.CardManager.CreateCardInstance(MakeSorcery("bq018-anchor", "精神锚点"), 1), p1Council);
                JzWmFixture.Settle(g);

                var mortal = JzWmFixture.Field(g, MakeChar("bq018-mortal"), 1, 0);
                var otherSpirit = JzWmFixture.Field(g, MakeSpiritChar("bq018-spirit2"), 1, 1);
                var feast = JzWmFixture.Field(g, LoadBq("BQ018_zhongxiahuanyan"), 1, 0);

                var req = gw.PendingRequestAt(0);
                Assert.IsNotNull(req, "本方秘社封印有精神锚点时应弹出 SelectTarget 选择灵体角色");
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, req.RequestKind);
                Assert.IsFalse(req.OptionUids.Contains(mortal.UID), "非灵体角色不得进入候选");
                Assert.IsTrue(req.OptionUids.Contains(otherSpirit.UID), "其他灵体角色应进入候选");
                Assert.IsTrue(req.OptionUids.Contains(feast.UID), "仲夏欢宴自身是灵体角色且未写「其他」，应进入候选");

                int baseFss = feast.CurrentFirstStrikeStrength;
                int baseStr = feast.CurrentStrength;
                gw.AnswerAt(0, feast.UID); // 显式指定仲夏欢宴自身（非首候选）
                JzWmFixture.Settle(g);

                Assert.AreEqual(baseFss + 1, feast.CurrentFirstStrikeStrength, "目标灵体角色应获得［白刀］（先手战力 +1）");
                Assert.AreEqual(baseStr + 1, feast.CurrentStrength, "目标灵体角色应获得［黑刀］（战力 +1）");
                Assert.IsTrue(feast.HasGuard || feast.HasActiveKeyword("屏障"), "目标灵体角色应获得屏障");

                // 回合结束自动撤销
                g.EffectEngine.ExpireTurnEndEffects(g.EffectEngine.CurrentTurn);
                Assert.AreEqual(baseFss, feast.CurrentFirstStrikeStrength, "回合结束应撤销［白刀］");
                Assert.AreEqual(baseStr, feast.CurrentStrength, "回合结束应撤销［黑刀］");
                Assert.IsFalse(feast.HasGuard || feast.HasActiveKeyword("屏障"), "回合结束应撤销屏障");
            }
        }

        // ==================== 6. BQ053 老看守 ====================

        [Scenario("SCN-BQ053-ENTER-REMOVE-ONE-RUNAWAY")]
        [Scenario("SCN-BQ053-OWN-DEPARTURE-REMOVE-ONE-RUNAWAY")]
        public void TestBQ053_公开护卫1与进场离场各移除一个失控标志_他人离场不触发()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            var tmpl = LoadBq("BQ053_laokanshou");
            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            g.CardManager.AddCounter(p1Council, "失控标志", 3);
            Assert.AreEqual(3, GetCounter(p1Council, "失控标志"));

            // 手牌期检查「公开」
            var inHand = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(inHand, 1);
            Assert.IsTrue(inHand.HasActiveKeyword("公开"), "BQ053 具有公开关键词");

            // 进场：护卫 1 + 移除 1 个失控标志（3 → 2）
            var guard1 = JzWmFixture.Field(g, tmpl, 1, 0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, guard1.GetAttribute("护卫"), "BQ053 应具有护卫 1");
            Assert.AreEqual(2, GetCounter(p1Council, "失控标志"), "进场触发应移除 1 个失控标志（3→2）");

            // 反例：其他本方角色离场/死亡不得触发老看守离场触发
            var bystander = JzWmFixture.Field(g, MakeChar("bq053-bystander"), 1, 0);
            g.CardManager.DestroyInstance(bystander);
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, GetCounter(p1Council, "失控标志"), "其他角色离场不得触发老看守离场触发");

            // 正例 1：老看守自身死亡离场 → 再移除 1 个（2 → 1）
            g.CardManager.DestroyInstance(guard1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, GetCounter(p1Council, "失控标志"), "老看守死亡离场应移除 1 个失控标志（2→1）");

            // 正例 2：老看守非死亡离场（回手）→ 同样移除 1 个（1 → 0），且 0 标志时安全不报错
            var guard2 = JzWmFixture.Field(g, tmpl, 1, 0);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, GetCounter(p1Council, "失控标志"), "第二张进场移除最后 1 个失控标志（1→0）");
            g.ZoneManager.MoveToHand(guard2, 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, GetCounter(p1Council, "失控标志"), "0 个失控标志时离场移除应保持为 0");
        }

        public void TestBQ053_潜伏只收一次自身离场_现身不是再次离场()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());
            var council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            var guard = JzWmFixture.Field(g, LoadBq("BQ053_laokanshou"), 1, 0);
            JzWmFixture.Settle(g);
            g.CardManager.AddCounter(council, "失控标志", 3);

            guard.SetCovert(true);
            Assert.IsTrue(guard.IsCovert);
            Assert.AreEqual(1, g.StackManager.Entries.Count(e => e.SourceCardUid == guard.UID
                && e.EffectDataEffect?.EffectId == "BQ053_4_LeaveRemoveOutOfControl"));
            JzWmFixture.Settle(g);
            Assert.AreEqual(2, GetCounter(council, "失控标志"), "潜伏的离场本身必须结算");

            g.CardManager.RevealCard(guard);
            Assert.IsFalse(g.StackManager.Entries.Any(e => e.SourceCardUid == guard.UID
                && e.EffectDataEffect?.EffectId == "BQ053_4_LeaveRemoveOutOfControl"));
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, GetCounter(council, "失控标志"), "翻正只有进场触发再移一枚");
        }

        // ==================== 7. BQ064 提取样本 ====================

        [Scenario("SCN-BQ064-REMOVE-ACTUAL-RUNAWAY-THEN-DRAW")]
        public void TestBQ064_提取样本移除全部失控标志并按实际移除数抓等量牌_零标志抓零张()
        {
            // 正例：本方秘社 3 个失控标志、敌方秘社 2 个 → 仅移除本方 3 个并抓 3 张牌
            {
                var g = NewGame();
                TestGateway.Install(g, new AutoAnswerGateway());
                ClearHandsAndDecks(g);

                for (int i = 0; i < 5; i++) PutOnDeckTop(g, 1, MakeChar($"bq064-d-{i}"));
                var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
                var p2Council = CouncilMarks.GetCouncil(g.ZoneManager, 2);
                g.CardManager.AddCounter(p1Council, "失控标志", 3);
                g.CardManager.AddCounter(p2Council, "失控标志", 2);

                var sample = g.CardManager.CreateCardInstance(LoadBq("BQ064_tiquyangben"), 1);
                g.ZoneManager.MoveToHand(sample, 1);
                Assert.IsTrue(g.TurnManager.PlayCard(1, sample.UID));
                JzWmFixture.Settle(g);

                Assert.AreEqual(0, GetCounter(p1Council, "失控标志"), "本方秘社全部失控标志应被移除");
                Assert.AreEqual(2, GetCounter(p2Council, "失控标志"), "敌方秘社失控标志不受影响");
                Assert.AreEqual(3, g.CardManager.GetHandCardsByOwner(1).Count, "移除 3 个失控标志应抓 3 张牌");
            }

            // 边界：本方秘社 0 个失控标志 → 移除 0、抓 0 张牌
            {
                var g = NewGame();
                TestGateway.Install(g, new AutoAnswerGateway());
                ClearHandsAndDecks(g);

                PutOnDeckTop(g, 1, MakeChar("bq064-zero-d1"));
                var sample = g.CardManager.CreateCardInstance(LoadBq("BQ064_tiquyangben"), 1);
                g.ZoneManager.MoveToHand(sample, 1);
                Assert.IsTrue(g.TurnManager.PlayCard(1, sample.UID));
                JzWmFixture.Settle(g);

                Assert.AreEqual(0, g.CardManager.GetHandCardsByOwner(1).Count, "0 个失控标志时应抓 0 张牌");
                Assert.AreEqual(1, g.TurnManager.GetDeckOf(1).Count, "牌库不应被消耗");
            }
        }

        // ==================== 8. BQ084 战栗凶灵 ====================

        [Scenario("SCN-BQ084-REAL-ENTRY-NONASSET-SPIRIT-AND-REANIMATION")]
        public void TestBQ084_战栗凶灵进场洗回秘社封印精神锚点并复活墓地角色至本地区()
        {
            var g = NewGame();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            Assert.AreEqual(0, g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Count, "摆入两张指定角色前先确认本方墓地为空");

            var tmpl = LoadBq("BQ084_zhanlixiongling");
            var inHand = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(inHand, 1);
            Assert.IsFalse(EstablishAssetEligibility.IsEligible(inHand), "BQ084 具有非资产");

            // P1 秘社封印：1 张杂牌 + 2 张「精神锚点」（第 2 张拥有者为 P2，验证洗入『其拥有者』牌库）
            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            var junk = g.CardManager.CreateCardInstance(MakeSorcery("bq084-junk", "杂牌"), 1);
            var anchor1 = g.CardManager.CreateCardInstance(MakeSorcery("bq084-a1", "精神锚点"), 1);
            var anchor2P2 = g.CardManager.CreateCardInstance(MakeSorcery("bq084-a2-p2", "精神锚点"), 2);
            g.TurnManager.SealCard(junk, p1Council);
            g.TurnManager.SealCard(anchor1, p1Council);
            g.TurnManager.SealCard(anchor2P2, p1Council);

            // P1 墓地：2 张角色 + 1 张法术；P2 墓地：1 张角色
            var gyChar1 = g.CardManager.CreateCardInstance(MakeChar("bq084-gy1"), 1);
            var gyChar2 = g.CardManager.CreateCardInstance(MakeChar("bq084-gy2"), 1);
            var gySpell = g.CardManager.CreateCardInstance(MakeSorcery("bq084-gyspell"), 1);
            var enemyGyChar = g.CardManager.CreateCardInstance(MakeChar("bq084-egy"), 2);
            g.ZoneManager.MoveToGraveyard(gyChar1, 1);
            g.ZoneManager.MoveToGraveyard(gyChar2, 1);
            g.ZoneManager.MoveToGraveyard(gySpell, 1);
            g.ZoneManager.MoveToGraveyard(enemyGyChar, 2);
            JzWmFixture.Settle(g);

            string targetArea = JzWmFixture.Area(g, 1);
            var wraith = JzWmFixture.Field(g, tmpl, 1, 1);
            Assert.IsTrue(wraith.HasActiveKeyword("灵体"), "BQ084 应具有常驻灵体");

            // 窗 1：入栈前选本方墓地目标角色
            var gyReq = gw.PendingRequestAt(0);
            Assert.IsNotNull(gyReq, "进场触发应先选本方墓地目标角色");
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gyReq.RequestKind);
            Assert.IsFalse(gyReq.OptionUids.Contains(gySpell.UID), "墓地非角色牌不得进入候选");
            Assert.IsFalse(gyReq.OptionUids.Contains(enemyGyChar.UID), "敌方墓地角色不得进入候选");
            Assert.AreEqual(2, gyReq.OptionUids.Count);
            gw.AnswerAt(0, gyChar2.UID); // 显式选第 2 张墓地角色

            // 结算推到窗 2：可选从本方秘社封印区选 1 张「精神锚点」洗入其拥有者牌库
            JzWmFixture.Settle(g);
            var sealReq = gw.PendingRequestAt(0);
            Assert.IsNotNull(sealReq, "结算时应弹出 SelectZoneCard 选秘社封印区「精神锚点」");
            Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, sealReq.RequestKind);
            Assert.IsFalse(sealReq.ForceChoice, "「你可以」应允许取消");
            Assert.IsFalse(sealReq.OptionUids.Contains(junk.UID), "非「精神锚点」封印牌不得进入候选");
            Assert.AreEqual(2, sealReq.OptionUids.Count);
            var p1Deck = g.TurnManager.GetDeckOf(1).ToArray();
            var p2Shuffled = g.TurnManager.GetDeckOf(2).Append(anchor2P2).Reverse().ToArray();
            g.DeckManager.Initialize(g.CardManager, new WmFeedbackD5Tests.FixedShuffleRng());
            gw.AnswerAt(0, anchor2P2.UID); // 显式选第 2 张（拥有者为 P2）
            JzWmFixture.Settle(g);

            Assert.AreEqual(CardZone.Deck, anchor2P2.CurrentZone, "所选精神锚点应洗入其拥有者牌库");
            Assert.IsTrue(g.TurnManager.GetDeckOf(2).SequenceEqual(p2Shuffled), "加入后洗拥有者 P2 的牌库");
            Assert.IsTrue(g.TurnManager.GetDeckOf(1).SequenceEqual(p1Deck), "本方操控者 P1 的牌库顺序保持不变");
            Assert.IsFalse(p1Council.SealedCards.Contains(anchor2P2), "应从 P1 秘社 SealedCards 移除");
            Assert.AreEqual(CardZone.AreaZone, gyChar2.CurrentZone, "所选墓地角色应被放置进场");
            Assert.AreEqual(targetArea, gyChar2.ZoneDetailId, "墓地角色应置于战栗凶灵所在的本地区");
            Assert.IsFalse(gyChar2.IsCovert, "应正面进场");
        }

        [Scenario("SCN-BQ084-NEEDS-ANCHOR-RETURN-BEFORE-REANIMATION")]
        public void TestBQ084_无精神锚点或玩家取消洗回时阻断墓地角色进场()
        {
            // 分支 A：有精神锚点但玩家取消选择 → 不洗牌且阻断复活
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
                var anchor = g.CardManager.CreateCardInstance(MakeSorcery("bq084-c-a1", "精神锚点"), 1);
                g.TurnManager.SealCard(anchor, p1Council);
                var gyChar = g.CardManager.CreateCardInstance(MakeChar("bq084-c-gy"), 1);
                g.ZoneManager.MoveToGraveyard(gyChar, 1);
                JzWmFixture.Settle(g);

                JzWmFixture.Field(g, LoadBq("BQ084_zhanlixiongling"), 1, 0);
                gw.AnswerOnlyCandidate(); // 选唯一墓地角色
                JzWmFixture.Settle(g);
                Assert.AreEqual(ChoiceRequest.Kind.SelectZoneCard, gw.PendingRequestAt(0)?.RequestKind);
                gw.CancelAt(0); // 玩家取消洗回
                JzWmFixture.Settle(g);

                Assert.AreEqual(CardZone.SealedZone, anchor.CurrentZone, "取消时精神锚点应保留在秘社封印区");
                Assert.AreEqual(CardZone.Graveyard, gyChar.CurrentZone, "取消洗回时 ThenDependent 必须阻断墓地角色进场");
            }

            // 分支 B：本方秘社封印区仅有非精神锚点牌 → 无合格候选，阻断复活
            {
                var g = NewGame();
                var gw = TestGateway.InstallAny(g, new PendingGateway());
                var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
                var junk = g.CardManager.CreateCardInstance(MakeSorcery("bq084-n-junk", "其他牌"), 1);
                g.TurnManager.SealCard(junk, p1Council);
                var gyChar = g.CardManager.CreateCardInstance(MakeChar("bq084-n-gy"), 1);
                g.ZoneManager.MoveToGraveyard(gyChar, 1);
                JzWmFixture.Settle(g);

                JzWmFixture.Field(g, LoadBq("BQ084_zhanlixiongling"), 1, 0);
                gw.AnswerOnlyCandidate();
                JzWmFixture.Settle(g);

                Assert.AreEqual(0, gw.PendingCount, "无合格精神锚点时不应弹洗回窗");
                Assert.AreEqual(CardZone.Graveyard, gyChar.CurrentZone, "无合格精神锚点时 ThenDependent 必须阻断复活");
            }
        }

        // ==================== 9. BQ096 烈焰宁芙妃卓拉 ====================

        [Scenario("SCN-BQ096-TRUE-LOCAL-DOMAIN-DAMAGE-AND-GRAVE-SEAL")]
        public void TestBQ096_烈焰宁芙妃卓拉行动封印两张墓地牌打本地区魔法领域角色_边界校验()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            var tmpl = LoadBq("BQ096_lieyanningfufeizhuola");
            var act = FindEffect(tmpl, "BQ096_2_ActionTapSealTwoGraveDeal1");
            var nymph = JzWmFixture.Field(g, tmpl, 1, 0);
            var localMagic = JzWmFixture.Field(g, MakeChar("bq096-local-magic", defense: 3, domain: MagicDomain.Mind), 2, 0);
            var localNoMagic = JzWmFixture.Field(g, MakeChar("bq096-local-plain", defense: 3, domain: null), 2, 0);
            var farMagic = JzWmFixture.Field(g, MakeChar("bq096-far-magic", defense: 3, domain: MagicDomain.Star), 2, 1);

            // 目标合法性：仅本地区具有魔法领域图标的角色（含自身）合法
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(nymph, act, localMagic, g.CardManager, g.PlayerManager));
            Assert.IsTrue(ActivateEligibility.IsLegalActivateTarget(nymph, act, nymph, g.CardManager, g.PlayerManager), "未写「其他」，自身具星领域应合法");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(nymph, act, localNoMagic, g.CardManager, g.PlayerManager), "无魔法领域图标不得作为目标");
            Assert.IsFalse(ActivateEligibility.IsLegalActivateTarget(nymph, act, farMagic, g.CardManager, g.PlayerManager), "非本地区角色不得作为目标");

            // 代价门禁：墓地只有 1 张牌时拒绝发动且不横置自身
            var g1 = g.CardManager.CreateCardInstance(MakeSorcery("bq096-g1"), 1);
            g.ZoneManager.MoveToGraveyard(g1, 1);
            Assert.IsFalse(g.EffectEngine.ActivateAbility(nymph, act, localMagic, -1, null, null, null, null,
                new List<string> { g1.UID }), "墓地不足 2 张牌不得发动");
            Assert.IsFalse(nymph.IsTapped, "拒绝发动不得产生横置副作用");

            // 墓地凑足 3 张，显式指定第 2、3 张作为封印代价 → 横置自身、封印 2 张至本方秘社、打 1 点伤害
            var g2 = g.CardManager.CreateCardInstance(MakeSorcery("bq096-g2"), 1);
            var g3 = g.CardManager.CreateCardInstance(MakeSorcery("bq096-g3"), 1);
            g.ZoneManager.MoveToGraveyard(g2, 1);
            g.ZoneManager.MoveToGraveyard(g3, 1);

            Assert.IsTrue(g.EffectEngine.ActivateAbility(nymph, act, localMagic, -1, null, null, null, null,
                new List<string> { g2.UID, g3.UID }), "支付 2 张墓地牌代价应成功发动");
            JzWmFixture.Settle(g);

            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            Assert.IsTrue(nymph.IsTapped, "应横置自身");
            Assert.AreEqual(CardZone.Graveyard, g1.CurrentZone, "未选中的第 1 张应留在墓地");
            Assert.IsTrue(p1Council.SealedCards.Contains(g2), "第 2 张墓地牌应被封印在本方秘社");
            Assert.IsTrue(p1Council.SealedCards.Contains(g3), "第 3 张墓地牌应被封印在本方秘社");
            Assert.AreEqual(1, localMagic.Damage, "目标角色应受到 1 点伤害");
        }

        [Scenario("SCN-BQ096-LIVE-SEALED-THRESHOLD-WHITE-EYES")]
        public void TestBQ096_秘社封印满七张获得三白眼_解封回落六张立即撤销()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            var nymph = JzWmFixture.Field(g, LoadBq("BQ096_lieyanningfufeizhuola"), 1, 0);
            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
            var p2Council = CouncilMarks.GetCouncil(g.ZoneManager, 2);

            // 【隐秘】灵体
            Assert.IsFalse(nymph.HasActiveKeyword("灵体"), "无【隐秘】标志时不应具有灵体");
            CouncilMarks.Add(p1Council, g.CardManager, CouncilMarks.Secret, 1);
            Assert.IsTrue(nymph.HasActiveKeyword("灵体"), "本方秘社有【隐秘】标志时应获得灵体");

            // 敌方秘社封满 7 张不满足本方 BQ096 前提
            for (int i = 0; i < 7; i++)
                g.TurnManager.SealCard(g.CardManager.CreateCardInstance(MakeSorcery($"bq096-e-{i}"), 2), p2Council);
            Assert.AreEqual(0, IconCountRule.CountOnCard(nymph, "白眼"), "敌方秘社封满 7 张不得授予 P1 妃卓拉白眼");

            // 本方秘社封至 6 张：仍未达门槛
            var sealedList = new List<CardInstance>();
            for (int i = 0; i < 6; i++)
            {
                var s = g.CardManager.CreateCardInstance(MakeSorcery($"bq096-s-{i}"), 1);
                g.TurnManager.SealCard(s, p1Council);
                sealedList.Add(s);
            }
            Assert.AreEqual(0, IconCountRule.CountOnCard(nymph, "白眼"), "封印 6 张时不应获得白眼");
            Assert.AreEqual(0, nymph.GetAttribute("先手调查"));

            // 第 7 张封印落地 → 立即获得［白眼］［白眼］［白眼］
            var s7 = g.CardManager.CreateCardInstance(MakeSorcery("bq096-s-6"), 1);
            g.TurnManager.SealCard(s7, p1Council);
            Assert.AreEqual(3, IconCountRule.CountOnCard(nymph, "白眼"), "封印满 7 张时应获得 3 个［白眼］");
            Assert.AreEqual(3, nymph.GetAttribute("先手调查"), "先手调查属性应 +3");
            Assert.IsTrue(nymph.HasIcon("白眼"));

            // 移走 1 张（回落至 6 张）→ 立即撤销
            g.TurnManager.ReturnCardToDeck(s7, 1, toTop: false);
            Assert.AreEqual(0, IconCountRule.CountOnCard(nymph, "白眼"), "回落至 6 张时应立即失去 3 个［白眼］");
            Assert.AreEqual(0, nymph.GetAttribute("先手调查"), "回落至 6 张时先手调查属性应归 0");
        }

        // ==================== 10. BQ097 灰败 ====================

        [Scenario("SCN-BQ097-NONASSET-SPIRIT-AND-SEALED-THRESHOLD")]
        public void TestBQ097_灰败非资产隐秘灵体与秘社封印七张获黑眼黑星_回落即撤销()
        {
            var g = NewGame();
            TestGateway.Install(g, new AutoAnswerGateway());

            var tmpl = LoadBq("BQ097_huibai");
            var inHand = g.CardManager.CreateCardInstance(tmpl, 1);
            g.ZoneManager.MoveToHand(inHand, 1);
            Assert.IsFalse(EstablishAssetEligibility.IsEligible(inHand), "BQ097 具有非资产");

            var ash = JzWmFixture.Field(g, tmpl, 1, 0);
            var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);

            Assert.IsFalse(ash.HasActiveKeyword("灵体"));
            CouncilMarks.Add(p1Council, g.CardManager, CouncilMarks.Secret, 1);
            Assert.IsTrue(ash.HasActiveKeyword("灵体"), "有【隐秘】标志时灰败获得灵体");

            for (int i = 0; i < 6; i++)
                g.TurnManager.SealCard(g.CardManager.CreateCardInstance(MakeSorcery($"bq097-s-{i}"), 1), p1Council);
            Assert.AreEqual(0, ash.GetAttribute("调查"), "6 张封印时不获得［黑眼］");
            Assert.AreEqual(0, ash.GetAttribute("势力"), "6 张封印时不获得［黑星］");

            var s7 = g.CardManager.CreateCardInstance(MakeSorcery("bq097-s-6"), 1);
            g.TurnManager.SealCard(s7, p1Council);
            Assert.AreEqual(1, IconCountRule.CountOnCard(ash, "黑眼"), "满 7 张应获得［黑眼］");
            Assert.AreEqual(1, ash.GetAttribute("调查"));
            Assert.AreEqual(1, IconCountRule.CountOnCard(ash, "黑星"), "满 7 张应获得［黑星］");
            Assert.AreEqual(1, ash.GetAttribute("势力"));

            g.ZoneManager.MoveToHand(s7, 1);
            Assert.AreEqual(0, ash.GetAttribute("调查"), "回落 6 张应立即撤销［黑眼］");
            Assert.AreEqual(0, ash.GetAttribute("势力"), "回落 6 张应立即撤销［黑星］");
        }

        [Scenario("SCN-BQ008-DOUBLE-ANCHORS-LIVE-THRESHOLD-AND-PHYSICAL-COUNT")]
        public void TestBQ008_七张门槛自动取上限且暗藏空白夺控与离场后立即清除()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());
            var nymph = JzWmFixture.Field(game, LoadBq("BQ096_lieyanningfufeizhuola"));
            var ash = JzWmFixture.Field(game, LoadBq("BQ097_huibai"));
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var enemyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            var anchor = BtFixture.Hand(game, "BQ009_jingshenmaodian");
            Assert.IsTrue(game.TurnManager.SealCard(anchor, council));
            for (int i = 0; i < 5; i++)
                Assert.IsTrue(game.TurnManager.SealCard(game.CardManager.CreateCardInstance(MakeSorcery($"bq008-seal-{i}"), 1), council));
            Assert.IsTrue(game.TurnManager.SealCard(BtFixture.Hand(game, "BQ009_jingshenmaodian", 2), enemyCouncil));
            JzWmFixture.Settle(game);

            void AssertThreshold(bool live)
            {
                Assert.AreEqual(live ? 3 : 0, nymph.GetAttribute("先手调查"));
                Assert.AreEqual(live ? 1 : 0, ash.GetAttribute("调查"));
                Assert.AreEqual(live ? 1 : 0, ash.GetAttribute("势力"));
            }

            var template = LoadBq("BQ008_feinandierhaliman");
            var first = BtFixture.Hand(game, template.UID);
            Assert.IsTrue(game.TurnManager.DeployCovert(1, first.UID, JzWmFixture.Area(game)));
            JzWmFixture.Settle(game);
            AssertThreshold(false);
            BtFixture.Action(game);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            Assert.IsTrue(game.TurnManager.RevealCovert(1, first.UID));
            JzWmFixture.Settle(game);
            AssertThreshold(true);
            Assert.AreEqual(6, council.SealedCards.Count);
            Assert.AreEqual(1, council.SealedCards.Count(card => card == anchor));

            var nonCouncilSeal = BtFixture.Hand(game, "BQ009_jingshenmaodian");
            Assert.IsTrue(game.TurnManager.SealCard(nonCouncilSeal, first));
            Assert.AreEqual(7, JzWmFixture.Count(game, ash, "计数:秘社封印牌:自己"));
            var blanker = BtFixture.Hand(game, "JC101_zhishishenyuan");
            BtFixture.Action(game);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            Assert.IsTrue(game.TurnManager.PlayCard(1, blanker.UID, targetCardUid: first.UID), game.TurnManager.LastPlayDenyReason);
            JzWmFixture.Settle(game);
            Assert.IsTrue(first.TextBlanked);
            AssertThreshold(false);
            game.ZoneManager.MoveToHand(blanker, 1);
            AssertThreshold(true);

            game.ZoneManager.ChangeController(first, 2);
            AssertThreshold(false);
            Assert.AreEqual(2, JzWmFixture.Count(game, first, "计数:秘社封印牌:自己"));
            game.ZoneManager.ChangeController(first, 1);
            AssertThreshold(true);
            game.ZoneManager.MoveToHand(first, 1);
            AssertThreshold(false);
            Assert.AreEqual(6, council.SealedCards.Count);
        }

        [Scenario("SCN-BQ097-GRAVEYARD-ACTION-SEALS-SELF-THEN-DRAWS")]
        public void TestBQ097_墓地行动横置未横置本方法师角色自封印本方秘社并抓牌_版本变更阻断()
        {
            // 分支 A：非法代价拒接 + 合法法师代价成功自封印并抓 1
            {
                var g = NewGame();
                TestGateway.Install(g, new AutoAnswerGateway());
                ClearHandsAndDecks(g);

                var drawTop = PutOnDeckTop(g, 1, MakeChar("bq097-draw-1"));
                var tmpl = LoadBq("BQ097_huibai");
                var gyAct = FindEffect(tmpl, "BQ097_4_GraveyardActionTapMageSealSelfDraw");

                var ash = g.CardManager.CreateCardInstance(tmpl, 1);
                g.ZoneManager.MoveToGraveyard(ash, 1);

                var nonMage = JzWmFixture.Field(g, MakeChar("bq097-nonmage", subs: new[] { "战士" }), 1, 0);
                var tappedMage = JzWmFixture.Field(g, MakeChar("bq097-tappedmage", subs: new[] { "法师" }), 1, 0);
                tappedMage.SetTapped(true);
                var covertMage = JzWmFixture.Field(g, MakeChar("bq097-covertmage", subs: new[] { "法师" }), 1, 0);
                covertMage.SetCovert(true);
                var enemyMage = JzWmFixture.Field(g, MakeChar("bq097-enemymage", subs: new[] { "法师" }), 2, 0);

                // 无合法未横置正面本方法师时全部拒接
                Assert.IsFalse(g.EffectEngine.ActivateAbility(ash, gyAct, null, -1, null, null, null, null, new List<string> { nonMage.UID }));
                Assert.IsFalse(g.EffectEngine.ActivateAbility(ash, gyAct, null, -1, null, null, null, null, new List<string> { tappedMage.UID }));
                Assert.IsFalse(g.EffectEngine.ActivateAbility(ash, gyAct, null, -1, null, null, null, null, new List<string> { covertMage.UID }));
                Assert.IsFalse(g.EffectEngine.ActivateAbility(ash, gyAct, null, -1, null, null, null, null, new List<string> { enemyMage.UID }));

                // 放 2 个合法未横置本方法师，显式选第 2 个横置作代价
                var mage1 = JzWmFixture.Field(g, MakeChar("bq097-mage1", subs: new[] { "法师" }), 1, 0);
                var mage2 = JzWmFixture.Field(g, MakeChar("bq097-mage2", subs: new[] { "法师" }), 1, 1);
                Assert.IsTrue(g.EffectEngine.ActivateAbility(ash, gyAct, null, -1, null, null, null, null, new List<string> { mage2.UID }));
                Assert.IsFalse(mage1.IsTapped, "未选中的第 1 个法师不应横置");
                Assert.IsTrue(mage2.IsTapped, "作为代价的第 2 个法师应在入栈前横置");

                JzWmFixture.Settle(g);
                var p1Council = CouncilMarks.GetCouncil(g.ZoneManager, 1);
                Assert.AreEqual(CardZone.SealedZone, ash.CurrentZone, "灰败应从墓地封印在本方秘社上");
                Assert.IsTrue(p1Council.SealedCards.Contains(ash));
                Assert.AreEqual(CardZone.Hand, drawTop.CurrentZone, "封印完成后应抓 1 张牌");
            }

            // 分支 B：版本锁保护——入栈后结算前灰败离开墓地，不封印且 ThenDependent 阻断抓牌
            {
                var g = NewGame();
                TestGateway.Install(g, new AutoAnswerGateway());
                ClearHandsAndDecks(g);

                var drawTop = PutOnDeckTop(g, 1, MakeChar("bq097-vlock-draw"));
                var tmpl = LoadBq("BQ097_huibai");
                var gyAct = FindEffect(tmpl, "BQ097_4_GraveyardActionTapMageSealSelfDraw");
                var ash = g.CardManager.CreateCardInstance(tmpl, 1);
                g.ZoneManager.MoveToGraveyard(ash, 1);
                var mage = JzWmFixture.Field(g, MakeChar("bq097-vlock-mage", subs: new[] { "法师" }), 1, 0);

                Assert.IsTrue(g.EffectEngine.ActivateAbility(ash, gyAct, null, -1, null, null, null, null, new List<string> { mage.UID }));
                // 结算前移离墓地（版本变更）
                g.ZoneManager.MoveToHand(ash, 1);
                JzWmFixture.Settle(g);

                Assert.AreEqual(CardZone.Hand, ash.CurrentZone, "离开墓地后版本变更，不得再把灰败封印");
                Assert.AreEqual(CardZone.Deck, drawTop.CurrentZone, "未完成封印时 ThenDependent 必须阻断抓牌");
            }
        }

        // ==================== 11. 批 3 全 10 卡 ChoiceSpecs 自洽对账 ====================

        public void TestBQThirdBatch_全部十卡ChoiceSpecs自洽与EffectId时机逐条对齐()
        {
            RegisterThirdBatch();
            var uidByCode = new System.Collections.Generic.Dictionary<string, string>
            {
                { "BQ001", "BQ001_naoyezhuanjia" },
                { "BQ005", "BQ005_duozhongmengjingmigong" },
                { "BQ010", "BQ010_duxinshu" },
                { "BQ012", "BQ012_shuijingzhanbu" },
                { "BQ018", "BQ018_zhongxiahuanyan" },
                { "BQ053", "BQ053_laokanshou" },
                { "BQ064", "BQ064_tiquyangben" },
                { "BQ084", "BQ084_zhanlixiongling" },
                { "BQ096", "BQ096_lieyanningfufeizhuola" },
                { "BQ097", "BQ097_huibai" },
            };

            var specs = ChoiceSpecsBq.Build().ToDictionary(s => s.CardId);
            foreach (var kv in uidByCode)
            {
                var tmpl = LoadBq(kv.Value);
                Assert.IsTrue(tmpl.EffectDataList.Count > 0, $"{kv.Key} 应至少注册 1 条 EffectData");
                var seenIds = new System.Collections.Generic.HashSet<string>();
                foreach (var e in tmpl.EffectDataList)
                {
                    Assert.IsNotNull(e, $"{kv.Key} 不得含空 EffectData");
                    Assert.IsFalse(string.IsNullOrWhiteSpace(e.EffectId), $"{kv.Key} 每条 EffectData 的 EffectId 必须非空");
                    Assert.IsTrue(seenIds.Add(e.EffectId), $"{kv.Key} EffectId 不得重复：{e.EffectId}");
                }
                Assert.IsTrue(specs.TryGetValue(kv.Key, out var spec), $"ChoiceSpecsBq 应包含 {kv.Key}");
                if (spec.HasChoiceWindow)
                {
                    Assert.IsTrue(spec.Expectations.Count > 0, $"{kv.Key} HasChoiceWindow=true 时须有 Expectations");
                    foreach (var exp in spec.Expectations)
                    {
                        if (!string.IsNullOrEmpty(exp.EffectId))
                        {
                            var eff = FindEffect(tmpl, exp.EffectId);
                            Assert.AreEqual(eff.Timing, exp.Timing, $"{kv.Key}.{exp.EffectId} Timing 须与脚本严格一致");
                        }
                    }
                }
                else
                {
                    Assert.IsFalse(string.IsNullOrWhiteSpace(spec.NoWindowReason), $"{kv.Key} NoWindow 必须说明理由");
                }
            }
        }
    }
}
