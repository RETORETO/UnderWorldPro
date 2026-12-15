using System.Collections.Generic;
using System.Linq;
using Cards.Effects.PlayerCards.BQ;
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
    /// 【BQ 首批 A 类 11 张零缺口卡单元测试】
    /// 覆盖：BQ003 / BQ004 / BQ006 / BQ014 / BQ021 / BQ040 / BQ042 / BQ054 / BQ061 / BQ068 / BQ077。
    /// 纪律：全部候选选择显式使用 AnswerAt / AnswerLast / AnswerOnlyCandidate（严禁默认首项回包）；
    /// 每张卡覆盖正例与边界/反例。
    /// </summary>
    public class BqFirstBatchATests : TestRunner
    {
        private const string BqDir = "res://Cards/Data/PlayerCards/BQ/";

        public static void RegisterBatchA()
        {
            Cards.Effects.AllEffects.RegisterAll();
            BQ003_linghangyuan_Effects.Register();
            BQ004_qishoushejishi_Effects.Register();
            BQ006_mengjingsuzaoshi_Effects.Register();
            BQ014_xinlingtuopuxue_Effects.Register();
            BQ021_huoquzhuangbei_Effects.Register();
            BQ040_xianxue_Effects.Register();
            BQ042_maodunti_Effects.Register();
            BQ054_shaditezhongbing_Effects.Register();
            BQ061_zuanyanguzhidui_Effects.Register();
            BQ068_yiluokuiyizujisi_Effects.Register();
            BQ077_jinhaishirenyu_Effects.Register();
        }

        private static GameInitializer NewGame(int areaCount = 3)
        {
            RegisterBatchA();
            var game = new GameInitializer { DebugSeed = 20261206 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areaCount);
            game.PlayerManager.SetFirstPlayer(1);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        private static PlayerCardData LoadBq(string name)
        {
            RegisterBatchA();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(BqDir + name + ".tres");
            Assert.IsNotNull(tmpl, $"未能加载卡数据：{name}");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static PlayerCardData Probe(
            string uid,
            string cardName = null,
            CardCategory category = CardCategory.Character,
            int cost = 1,
            int defense = 2,
            string[] subs = null,
            CardColor[] colors = null,
            MagicDomain[] domains = null)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = cardName ?? ("探针_" + uid),
                Cost = cost,
                CategoryFlag = category,
                Defense = defense,
                SubCategories = new Array<string>(),
                Colors = new Array<CardColor>(),
                MagicDomains = new Array<MagicDomain>(),
            };
            if (subs != null) foreach (var s in subs) tmpl.SubCategories.Add(s);
            if (colors != null) foreach (var c in colors) tmpl.Colors.Add(c);
            else tmpl.Colors.Add(CardColor.Brown);
            if (domains != null) foreach (var d in domains) tmpl.MagicDomains.Add(d);
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static CardInstance AddAsset(GameInitializer game, int pid, CardColor color, string uid)
        {
            var asset = game.CardManager.CreateCardInstance(
                Probe(uid, category: CardCategory.Sorcery, cost: 0, colors: new[] { color }), pid);
            game.ZoneManager.MoveToAsset(asset, pid);
            return asset;
        }

        private static CardInstance PlaceOnArea(GameInitializer game, PlayerCardData tmpl, int pid, string areaUid, bool covert = false)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, pid);
            if (covert) card.SetCovert(true);
            game.ZoneManager.MoveToArea(card, areaUid, pid);
            return card;
        }

        private static string RegisterArea(GameInitializer game, string uid, int slot, params string[] subs)
        {
            var data = new AreaCardData { UID = uid, CardName = "地区_" + uid };
            foreach (var s in subs ?? System.Array.Empty<string>()) data.SubCategories.Add(s);
            var inst = game.CardManager.CreateCardInstance(data, 0);
            game.AreaManager.RegisterArea(uid, slot, inst);
            return uid;
        }

        private static void ResolveStack(GameInitializer game)
        {
            int guard = 0;
            while (!game.StackManager.IsEmpty && guard++ < 40)
            {
                int seat = game.TurnManager.PriorityPlayerId;
                if (seat is not (1 or 2)) seat = 1;
                game.TurnManager.Pass(seat);
            }
            Assert.IsTrue(game.StackManager.IsEmpty, "堆叠应在有限步内结算完毕");
        }

        // ==================== 1. BQ003 领航员 ====================

        [Scenario("SCN-BQ003-OWN-SORCERY-PLAYS-SEAL-DECK-TOP")]
        public void TestBQ003_打出本方法术封印牌库顶_非法术与敌方法术不触发()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            Assert.IsNotNull(council, "前置：P1 秘社应已就位");

            // 放 BQ003 在场并先清完其进场检索触发（避免堆叠非空挡住后续主阶段打出法术），再给 P1 牌库放 2 张牌
            PlaceOnArea(game, LoadBq("BQ003_linghangyuan"), 1, areas[0]);
            ResolveStack(game);
            var deckTop = game.CardManager.CreateCardInstance(Probe("bq003_top"), 1);
            var deckSecond = game.CardManager.CreateCardInstance(Probe("bq003_sec"), 1);
            game.ZoneManager.MoveToDeckBottom(deckTop, 1);
            game.ZoneManager.MoveToDeckBottom(deckSecond, 1);
            game.DeckManager.SetDeckPlayer1(new List<CardInstance> { deckTop, deckSecond });

            // 1) 正例：P1 打出一张「法术」牌
            var mySpell = game.CardManager.CreateCardInstance(
                Probe("bq003_spell", category: CardCategory.Sorcery, cost: 0, subs: new[] { "法术" }), 1);
            game.ZoneManager.MoveToHand(mySpell, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, mySpell.UID), "P1 打出法术牌应成功");
            ResolveStack(game);

            Assert.AreEqual(CardZone.SealedZone, deckTop.CurrentZone, "牌库顶牌应被封印");
            Assert.AreEqual(council, deckTop.SealedBy, "应封印在本方秘社上");

            // 2) 反例：P1 打出非「法术」事务牌，不触发封印
            var nonSpell = game.CardManager.CreateCardInstance(
                Probe("bq003_tactic", category: CardCategory.Sorcery, cost: 0, subs: new[] { "战术" }), 1);
            game.ZoneManager.MoveToHand(nonSpell, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, nonSpell.UID), "P1 打出非「法术」事务应成功");
            ResolveStack(game);
            Assert.AreNotEqual(CardZone.SealedZone, deckSecond.CurrentZone, "非法术牌不应触发领航员封印牌库顶");

            // 3) 反例：P2（对手）打出「法术」牌，不触发 P1 的领航员
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
            game.TurnManager.PriorityPlayerId = 2;
            var enemySpell = game.CardManager.CreateCardInstance(
                Probe("bq003_enemy_spell", category: CardCategory.Sorcery, cost: 0, subs: new[] { "法术" }), 2);
            game.ZoneManager.MoveToHand(enemySpell, 2);
            Assert.IsTrue(game.TurnManager.PlayCard(2, enemySpell.UID), "P2 打出法术牌应成功");
            ResolveStack(game);
            Assert.AreNotEqual(CardZone.SealedZone, deckSecond.CurrentZone, "敌方法术牌不应触发本方领航员");
        }

        public void TestBQ003_进场检索精神锚点并洗牌置顶()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var gw = new PendingGateway();
            game.SetInputGateway(gw);

            // 牌库放入 2 张真实精神锚点 + 2 张杂牌，确保精神锚点不在顶，并测试选非首项
            var filler1 = game.CardManager.CreateCardInstance(Probe("bq003_f1", cardName: "杂牌甲"), 1);
            var anchor1 = game.CardManager.CreateCardInstance(LoadBq("BQ009_jingshenmaodian"), 1);
            var filler2 = game.CardManager.CreateCardInstance(Probe("bq003_f2", cardName: "精神锚点变体"), 1);
            var anchor2 = game.CardManager.CreateCardInstance(LoadBq("BQ009_jingshenmaodian"), 1);
            game.DeckManager.SetDeckPlayer1(new List<CardInstance> { filler1, anchor1, filler2, anchor2 });

            PlaceOnArea(game, LoadBq("BQ003_linghangyuan"), 1, areas[0]);
            ResolveStack(game);

            Assert.AreEqual(1, gw.PendingCount, "进场检索应挂起等待选牌");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind, "应为牌库检索窗");
            Assert.AreEqual(2, req.OptionUids.Count, "名称精确匹配『精神锚点』：仅命中 2 张精神锚点，排除『精神锚点变体』");
            Assert.IsFalse(req.OptionUids.Contains(filler2.UID), "模糊包含不应命中『名称:精神锚点』");

            // 选第 2 张精神锚点（非首项）
            gw.AnswerLast();
            Assert.AreEqual(0, gw.PendingCount, "回包后不再挂起");

            var deckAfter = game.TurnManager.GetDeckOf(1);
            Assert.IsTrue(deckAfter.Count > 0, "牌库应非空");
            Assert.AreEqual(anchor2.UID, deckAfter[0].UID, "选中的精神锚点应在洗牌后置于牌库顶");
        }

        [Scenario("SCN-BQ003-SEARCH-REVEAL-SHUFFLE-TOP")]
        public void TestBQ003_检索挂起并按展示洗牌置顶顺序续算()
            => AssertBq003SearchOrder(new PendingGateway());

        [Scenario("SCN-BQ003-SEARCH-REVEAL-SHUFFLE-TOP-SYNC")]
        public void TestBQ003_无网关检索仍按展示洗牌置顶顺序结算()
            => AssertBq003SearchOrder(null);

        [Scenario("SCN-BQ003-SEARCH-NO-MATCH-SHUFFLE")]
        public void TestBQ003_没有精神锚点时仍洗牌且不展示()
        {
            foreach (var gateway in new[] { new PendingGateway(), null })
            {
                var game = NewGame();
                game.SetInputGateway(gateway);
                var first = game.CardManager.CreateCardInstance(Probe("bq003_no_match_first"), 1);
                var variant = game.CardManager.CreateCardInstance(Probe("bq003_no_match_variant", "精神锚点变体"), 1);
                SetOrderTestDeck(game, first, variant);

                PlayNavigator(game);
                Assert.AreEqual(0, gateway?.PendingCount ?? 0, "无匹配时没有选牌窗");
                Assert.AreEqual(0, game.BuildSnapshot().RevealLog.Count, "无匹配时没有公开展示");
                Assert.IsTrue(game.TurnManager.GetDeckOf(1).SequenceEqual(new[] { variant, first }), "无匹配仍须洗牌");
            }
        }

        private static void PlayNavigator(GameInitializer game)
        {
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var navigator = game.CardManager.CreateCardInstance(LoadBq("BQ003_linghangyuan"), 1);
            game.ZoneManager.MoveToHand(navigator, 1);
            var loyaltyColor = navigator.PlayerTemplate.ColorLoyaltyRequirements[0].Color;
            AddAsset(game, 1, loyaltyColor, "bq003_order_asset_a");
            AddAsset(game, 1, loyaltyColor, "bq003_order_asset_b");
            Assert.IsTrue(game.TurnManager.PlayCard(1, navigator.UID, targetUid: area), "应能合法打出领航员");
            ResolveStack(game);
            Assert.AreEqual(CardZone.AreaZone, navigator.CurrentZone, "领航员实际进场才触发检索");
        }

        private static void SetOrderTestDeck(GameInitializer game, params CardInstance[] deck)
        {
            foreach (var card in deck) game.ZoneManager.MoveToDeckBottom(card, 1, false);
            game.DeckManager.SetDeckPlayer1(deck.ToList());
            game.DeckManager.Initialize(game.CardManager, new WmFeedbackD5Tests.FixedShuffleRng());
        }

        private static void AssertBq003SearchOrder(PendingGateway gateway)
        {
            var game = NewGame();
            game.SetInputGateway(gateway);
            var first = game.CardManager.CreateCardInstance(Probe("bq003_order_first"), 1);
            var anchorA = game.CardManager.CreateCardInstance(LoadBq("BQ009_jingshenmaodian"), 1);
            var lookalike = game.CardManager.CreateCardInstance(Probe("bq003_order_variant", "精神锚点变体"), 1);
            var anchorB = game.CardManager.CreateCardInstance(LoadBq("BQ009_jingshenmaodian"), 1);
            var deckBefore = new[] { first, anchorA, lookalike, anchorB };
            SetOrderTestDeck(game, deckBefore);

            var selected = gateway == null ? anchorA : anchorB;
            var revealed = new List<CardInstance>();
            List<CardInstance> deckAtReveal = null;
            void OnReveal(CardInstance card, int _)
            {
                revealed.Add(card);
                deckAtReveal = game.TurnManager.GetDeckOf(1).ToList();
            }

            var bus = UiNotificationBus.Instance;
            bus.CardRevealed += OnReveal;
            try
            {
                PlayNavigator(game);
                if (gateway != null)
                {
                    Assert.AreEqual(1, gateway.PendingCount, "检索须等待控制者选牌");
                    var request = gateway.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, request.RequestKind);
                    Assert.AreEqual(1, request.PlayerId);
                    Assert.IsTrue(request.OptionUids.SequenceEqual(new[] { anchorA.UID, anchorB.UID }),
                        "仅完整卡名相符的精神锚点是候选");
                    Assert.IsTrue(game.TurnManager.DecisionHoldDepth > 0, "挂起期保留决策锁");
                    Assert.IsTrue(game.TurnManager.GetDeckOf(1).SequenceEqual(deckBefore), "选牌回包前牌库仍是原序");
                    Assert.AreEqual(0, revealed.Count, "选牌前没有展示任何候选");
                    Assert.AreEqual(0, game.BuildSnapshot().RevealLog.Count, "选择挂起期没有公开展示投影");
                    gateway.AnswerLast();
                    Assert.AreEqual(0, gateway.PendingCount);
                }
            }
            finally { bus.CardRevealed -= OnReveal; }

            Assert.IsTrue(revealed.SequenceEqual(new[] { selected }), "仅展示已选的精神锚点实例一次");
            Assert.IsTrue(deckAtReveal.SequenceEqual(deckBefore), "展示时牌库仍是未洗牌、未置顶的原序");
            var expected = deckBefore.Where(card => card != selected).Reverse().Prepend(selected);
            Assert.IsTrue(game.TurnManager.GetDeckOf(1).SequenceEqual(expected), "其余牌洗成逆序，然后选中的实例置顶");
            Assert.AreEqual(0, game.TurnManager.DecisionHoldDepth, "整段结算结束后释放决策锁");

            var full = game.BuildSnapshot();
            foreach (int seat in new[] { 1, 2 })
            {
                var snapshot = SnapshotFilter.ForPlayer(full, seat);
                Assert.AreEqual(1, snapshot.RevealLog.Count, "双方只收到一条公开展示");
                Assert.AreEqual(selected.UID, snapshot.RevealLog[0].Card.Uid, "投影公开展示的是所选实例");
                Assert.AreEqual(CardZone.Deck, snapshot.RevealLog[0].Card.Zone, "公开展示记录来自牌库");
            }
        }

        // ==================== 2. BQ004 奇兽设计师 ====================

        [Scenario("SCN-BQ004-FRIENDLY-DREAM-SEALS-STAR-THEN-DRAWS")]
        public void TestBQ004_本方梦境进场封印星领域手牌然后抓牌_敌方梦境不触发()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var gw = new PendingGateway();
            game.SetInputGateway(gw);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);

            PlaceOnArea(game, LoadBq("BQ004_qishoushejishi"), 1, areas[0]);

            // 清空原手牌，精确构造：1 张心领域 + 2 张星领域
            foreach (var h in new List<CardInstance>(game.TurnManager.GetHandOf(1)))
                game.ZoneManager.MoveToDeckBottom(h, 1);
            var mindCard = game.CardManager.CreateCardInstance(
                Probe("bq004_mind", domains: new[] { MagicDomain.Mind }), 1);
            var starCard1 = game.CardManager.CreateCardInstance(
                Probe("bq004_star1", domains: new[] { MagicDomain.Star }), 1);
            var starCard2 = game.CardManager.CreateCardInstance(
                Probe("bq004_star2", domains: new[] { MagicDomain.Star }), 1);
            game.ZoneManager.MoveToHand(mindCard, 1);
            game.ZoneManager.MoveToHand(starCard1, 1);
            game.ZoneManager.MoveToHand(starCard2, 1);

            var drawCard = game.CardManager.CreateCardInstance(Probe("bq004_draw"), 1);
            game.DeckManager.SetDeckPlayer1(new List<CardInstance> { drawCard });

            // 1) 反例：敌方梦境进场不触发
            PlaceOnArea(game, Probe("bq004_foe_dream", subs: new[] { "梦境" }), 2, areas[1]);
            ResolveStack(game);
            Assert.AreEqual(0, gw.PendingCount, "敌方梦境进场不应触发奇兽设计师");
            Assert.AreEqual(0, council.SealedCards.Count, "敌方梦境进场后本方秘社仍无封印牌");

            // 2) 正例：本方梦境进场触发，仅星领域手牌可选，选第 2 张后抓 1 张
            PlaceOnArea(game, Probe("bq004_my_dream", subs: new[] { "梦境" }), 1, areas[1]);
            ResolveStack(game);

            Assert.AreEqual(1, gw.PendingCount, "应弹出手牌封印选择窗");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, req.RequestKind, "应为选择手牌窗");
            Assert.AreEqual(2, req.OptionUids.Count, "候选应仅包含 2 张【星】领域手牌");
            Assert.IsFalse(req.OptionUids.Contains(mindCard.UID), "非【星】领域手牌不得出现在候选");

            gw.AnswerLast();
            Assert.AreEqual(CardZone.SealedZone, starCard2.CurrentZone, "选中的第 2 张星领域牌应被封印");
            Assert.AreEqual(council, starCard2.SealedBy, "应封印在本方秘社上");
            Assert.AreEqual(CardZone.Hand, drawCard.CurrentZone, "封印完成后应执行然后抓一张牌");
        }

        [Scenario("SCN-BQ004-NO-STAR-NO-DRAW")]
        public void TestBQ004_无星领域手牌跳过抓牌()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);

            PlaceOnArea(game, LoadBq("BQ004_qishoushejishi"), 1, areas[0]);

            // 手牌仅留非【星】领域牌
            foreach (var h in new List<CardInstance>(game.TurnManager.GetHandOf(1)))
                game.ZoneManager.MoveToDeckBottom(h, 1);
            var mindCard = game.CardManager.CreateCardInstance(
                Probe("bq004_only_mind", domains: new[] { MagicDomain.Mind }), 1);
            game.ZoneManager.MoveToHand(mindCard, 1);

            var topDeck = game.CardManager.CreateCardInstance(Probe("bq004_no_draw"), 1);
            game.DeckManager.SetDeckPlayer1(new List<CardInstance> { topDeck });

            // 验证 ThenDependent 声明
            var trig = FindEffect(LoadBq("BQ004_qishoushejishi"), "BQ004_1_SealStarAndDrawOnDreamEnter");
            Assert.IsNotNull(trig, "应找到奇兽设计师触发效果");
            Assert.IsTrue(trig.Actions[1].ThenDependent, "「然后抓一张牌」必须声明 ThenDependent = true");

            PlaceOnArea(game, Probe("bq004_my_dream2", subs: new[] { "梦境" }), 1, areas[1]);
            Assert.IsFalse(game.StackManager.IsEmpty, "前置：本方梦境进场应使奇兽设计师触发入栈");
            ResolveStack(game);

            Assert.AreEqual(0, council.SealedCards.Count, "无【星】领域手牌时不应封印任何牌");
            Assert.AreEqual(1, game.TurnManager.GetHandOf(1).Count, "未完成封印时从属段抓牌必须跳过");
            Assert.AreEqual(1, game.TurnManager.GetDeckOf(1).Count, "牌库顶牌不得被抓走");
        }

        // ==================== 3. BQ006 梦境塑造师 ====================

        [Scenario("SCN-BQ006-PAID-REVEAL-SEALED-COUNT-DREAM-SEARCH")]
        public void TestBQ006_隐秘灵体前提开关与现身按秘社封印数检索梦境角色()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
            var gw = new PendingGateway();
            game.SetInputGateway(gw);

            // 1) 【隐秘】灵体：无标志 false → 加隐秘 true → 移走 false
            var shaper = PlaceOnArea(game, LoadBq("BQ006_mengjingsuzaoshi"), 1, areas[0], covert: true);
            Assert.IsFalse(shaper.HasActiveKeyword("灵体"), "暗藏或无【隐秘】时不具有灵体");

            // 秘社封印 2 张牌 ⇒ X = 2
            var s1 = game.CardManager.CreateCardInstance(Probe("bq006_s1"), 1);
            var s2 = game.CardManager.CreateCardInstance(Probe("bq006_s2"), 1);
            game.TurnManager.SealCard(s1, council);
            game.TurnManager.SealCard(s2, council);

            // 牌库放入：2 费梦境角色（应中）、4 费梦境角色（超费不中）、1 费人类角色（非梦境不中）、1 费梦境附属（非角色不中）
            var dreamCost2 = game.CardManager.CreateCardInstance(
                Probe("bq006_d2", category: CardCategory.Character, cost: 2, subs: new[] { "梦境" }), 1);
            var dreamCost4 = game.CardManager.CreateCardInstance(
                Probe("bq006_d4", category: CardCategory.Character, cost: 4, subs: new[] { "梦境" }), 1);
            var humanCost1 = game.CardManager.CreateCardInstance(
                Probe("bq006_h1", category: CardCategory.Character, cost: 1, subs: new[] { "人类" }), 1);
            var dreamAttach1 = game.CardManager.CreateCardInstance(
                Probe("bq006_da1", category: CardCategory.Attachment, cost: 1, subs: new[] { "梦境" }), 1);
            game.DeckManager.SetDeckPlayer1(new List<CardInstance> { dreamCost4, humanCost1, dreamAttach1, dreamCost2 });

            // 现身触发：选地区 areas[1] → 检索出 dreamCost2 并放置进场到 areas[1]
            AddAsset(game, 1, CardColor.Yellow, "bq006-yellow");
            game.PlayerManager.GrantTemporaryMana(1, 3);
            Assert.IsTrue(game.TurnManager.RevealCovert(1, shaper.UID), "梦境塑造师付费现身应成功");
            ResolveStack(game);
            Assert.AreEqual(1, gw.PendingCount, "现身触发应先询问目标地区");
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gw.PendingRequestAt(0).RequestKind, "应弹出选择目标地区窗");
            gw.AnswerAt(0, areas[1]);

            ResolveStack(game);

            Assert.AreEqual(1, gw.PendingCount, "结算时应弹出牌库检索窗");
            var searchReq = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, searchReq.RequestKind, "应为牌库检索窗");
            // 仅 dreamCost2 满足「角色 + 梦境 + 费用<=2」，恰 1 个候选
            gw.AnswerOnlyCandidate();

            Assert.AreEqual(CardZone.AreaZone, dreamCost2.CurrentZone, "检索到的梦境角色应进入争夺区");
            Assert.AreEqual(areas[1], dreamCost2.ZoneDetailId, "应放置于所选目标地区");
            Assert.IsFalse(dreamCost2.IsCovert, "应正面放置进场");

            // 验证【隐秘】灵体前提切换
            Assert.IsFalse(shaper.HasActiveKeyword("灵体"), "无【隐秘】标志时不具灵体");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(shaper.HasActiveKeyword("灵体"), "本方秘社有【隐秘】标志时获得灵体");
            CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsFalse(shaper.HasActiveKeyword("灵体"), "移除【隐秘】标志后失去灵体");
        }

        [Scenario("SCN-BQ008-SELF-IS-LEGAL-TAPPED-SEAL-TARGET")]
        public void TestBQ008_横置时可将自身封印在本方秘社()
        {
            var game = NewGame();
            string area = JzWmFixture.Area(game);
            var source = PlaceOnArea(game, LoadBq("BQ008_feinandierhaliman"), 1, area);
            var gateway = TestGateway.InstallAny(game, new PendingGateway());
            var trigger = FindEffect(source.PlayerTemplate, "BQ008_4_FriendlyMageEntersSealsTappedCharacter");
            Assert.IsFalse(game.TurnManager.GetTargetUidsForSpec(trigger.Target, source).Contains(source.UID),
                "未横置的自身不满足目标条件");

            source.SetTapped(true);
            PlaceOnArea(game, Probe("bq008-friendly-mage", subs: new[] { "法师" }), 1, area);
            var pick = gateway.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, pick?.RequestKind);
            Assert.IsTrue(pick.OptionUids.Contains(source.UID), "横置的自身是合法目标");
            gateway.AnswerAt(0, source.UID);
            ResolveStack(game);
            Assert.AreEqual(CouncilMarks.GetCouncil(game.ZoneManager, 1), source.SealedBy);
        }

        [Scenario("SCN-BQ008-DOUBLE-ANCHORS-CHANGES-UNCOVER-SEARCH-AND-PLAY-COST")]
        public void TestBQ008_现身检索可取双计上限且宫殿实际少支付两费()
        {
            foreach (bool publicSource in new[] { false, true })
            {
                var game = BtFixture.Game();
                var area = JzWmFixture.Area(game);
                var otherArea = JzWmFixture.Area(game, 1);
                var source = BtFixture.Hand(game, "BQ008_feinandierhaliman");
                game.PlayerManager.GrantTemporaryMana(1, 25);
                Assert.IsTrue(publicSource ? game.TurnManager.PlayCard(1, source.UID, targetUid: area)
                    : game.TurnManager.DeployCovert(1, source.UID, area));
                JzWmFixture.Settle(game);
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var anchor = BtFixture.Hand(game, "BQ009_jingshenmaodian");
                Assert.IsTrue(game.TurnManager.SealCard(anchor, council));
                JzWmFixture.Settle(game);

                var palace = BtFixture.Hand(game, "BQ100_wuyingongdian");
                BtFixture.Action(game);
                int before = game.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, palace.UID, targetUid: area));
                Assert.AreEqual(before - palace.PlayerTemplate.Cost + (publicSource ? 2 : 1), game.PlayerManager.GetAvailableMana(1));
                JzWmFixture.Settle(game);

                var shaper = PlaceOnArea(game, LoadBq("BQ006_mengjingsuzaoshi"), 1, area, covert: true);
                var dream1 = game.CardManager.CreateCardInstance(Probe("bq008-dream1", cost: 1, subs: new[] { "梦境" }), 1);
                var dream2 = game.CardManager.CreateCardInstance(Probe("bq008-dream2", cost: 2, subs: new[] { "梦境" }), 1);
                var dream3 = game.CardManager.CreateCardInstance(Probe("bq008-dream3", cost: 3, subs: new[] { "梦境" }), 1);
                foreach (var dream in new[] { dream1, dream2, dream3 }) game.ZoneManager.MoveToDeckBottom(dream, 1);
                var gateway = TestGateway.InstallAny(game, new PendingGateway());
                BtFixture.Action(game);
                Assert.IsTrue(game.TurnManager.RevealCovert(1, shaper.UID));
                JzWmFixture.Settle(game);
                Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, gateway.PendingRequestAt(0)?.RequestKind);
                gateway.AnswerAt(0, otherArea);
                JzWmFixture.Settle(game);
                var search = gateway.PendingRequestAt(0);
                Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, search?.RequestKind);
                Assert.IsTrue(search.OptionUids.Contains(dream1.UID));
                Assert.AreEqual(publicSource, search.OptionUids.Contains(dream2.UID));
                Assert.IsFalse(search.OptionUids.Contains(dream3.UID));
                var winner = publicSource ? dream2 : dream1;
                gateway.AnswerAt(0, winner.UID);
                Assert.AreEqual(otherArea, winner.ZoneDetailId);
                Assert.AreEqual(CardZone.AreaZone, winner.CurrentZone);
                Assert.AreEqual(anchor, council.SealedCards.Single());
            }
        }

        [Scenario("SCN-BQ006-ZERO-SEALS-PERMITS-ZERO-COST")]
        public void TestBQ006_秘社零封印时AllowZeroValue允许零费求值()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var tmpl = LoadBq("BQ006_mengjingsuzaoshi");
            var trig = FindEffect(tmpl, "BQ006_2_UncoverSearchDreamToArea");
            Assert.IsNotNull(trig, "应找到梦境塑造师现身触发");
            Assert.IsTrue(trig.AllowZeroValue, "应声明 AllowZeroValue = true 以允许秘社 0 封印时按 X=0 检视/洗牌");

            var shaper = PlaceOnArea(game, tmpl, 1, areas[0]);
            var st = game.EffectEngine.EvaluateDynamicValue(trig, shaper, null, areas[1], -1, out int val, out string why);
            Assert.AreEqual(EffectEngine.DynamicValueState.Ok, st, "秘社 0 张封印牌时应求值成功而非 Blocked：" + why);
            Assert.AreEqual(0, val, "秘社 0 张封印牌时 X 应等于 0");
        }

        // ==================== 4. BQ014 心灵拓扑学 ====================

        [Scenario("SCN-BQ014-NONASSET-LOYALTY-AND-DRAW-SEAL")]
        public void TestBQ014_非资产与隐秘减费不免忠诚及抓三封印手牌()
        {
            var game = NewGame();
            var gw = new PendingGateway();
            game.SetInputGateway(gw);
            var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);

            foreach (var h in new List<CardInstance>(game.TurnManager.GetHandOf(1)))
                game.ZoneManager.MoveToDeckBottom(h, 1);

            var topo = game.CardManager.CreateCardInstance(LoadBq("BQ014_xinlingtuopuxue"), 1);
            game.ZoneManager.MoveToHand(topo, 1);

            // 1) 非资产：不得用于建立资产
            Assert.IsTrue(game.PlayerManager.HasEstablishAssetCharge(1), "前置：P1 应有建立资产次数");
            Assert.IsFalse(EstablishAssetEligibility.IsEligible(topo), "资格检查应拒绝『非资产』牌");
            Assert.IsFalse(game.TurnManager.EstablishAsset(1, topo.UID), "心灵拓扑学具『非资产』，不可用于建立资产");
            Assert.AreEqual(CardZone.Hand, topo.CurrentZone, "拒绝建立资产后应留在手牌");

            // 2) 反例：3 个隐秘把法力费减到 1，但仅有 1 张黄资产（忠诚要求 黄×2）⇒ 不可打出
            AddAsset(game, 1, CardColor.Yellow, "bq014_y1");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 3);
            Assert.IsFalse(game.TurnManager.PlayCard(1, topo.UID), "隐秘减费不免除黄×2 忠诚需求，应拒绝打出");

            // 3) 反例：2 张黄资产（满足忠诚，可用费=2），清零隐秘（费用=4 > 2）⇒ 不可打出
            AddAsset(game, 1, CardColor.Yellow, "bq014_y2");
            CouncilMarks.Remove(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 3);
            Assert.IsFalse(game.TurnManager.PlayCard(1, topo.UID), "0 个隐秘时费用仍为 4，2 费资产不足以打出");

            // 4) 正例：2 个隐秘（4 - 2 = 2 费，黄×2 忠诚满足）⇒ 成功打出，抓 3 张后封印 1 张手牌
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 2);
            var d1 = game.CardManager.CreateCardInstance(Probe("bq014_d1"), 1);
            var d2 = game.CardManager.CreateCardInstance(Probe("bq014_d2"), 1);
            var d3 = game.CardManager.CreateCardInstance(Probe("bq014_d3"), 1);
            var d4 = game.CardManager.CreateCardInstance(Probe("bq014_d4"), 1);
            game.DeckManager.SetDeckPlayer1(new List<CardInstance> { d1, d2, d3, d4 });

            Assert.IsTrue(game.TurnManager.PlayCard(1, topo.UID), "2 个隐秘减至 2 费且满足黄×2 忠诚，应成功打出");
            Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(1), "应正好扣除 2 点费用");

            ResolveStack(game);
            Assert.AreEqual(1, gw.PendingCount, "抓 3 张后应弹出手牌封印选择窗");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, req.RequestKind, "应为选择手牌窗");
            Assert.AreEqual(3, req.OptionUids.Count, "刚抓到的 3 张手牌均应可选");

            string chosenUid = req.OptionUids[req.OptionUids.Count - 1];
            gw.AnswerLast();
            Assert.AreEqual(1, council.SealedCards.Count, "本方秘社应封印 1 张牌");
            Assert.AreEqual(chosenUid, council.SealedCards[0].UID, "被封印的应为显式选中的最后一张手牌");
            Assert.AreEqual(2, game.TurnManager.GetHandOf(1).Count, "抓 3 封 1 后手牌数应为 2");
        }

        // ==================== 5. BQ021 获取装备 ====================

        [Scenario("SCN-BQ021-PAID-SEARCH-SHOW-ATTACHMENT-TO-HAND")]
        public void TestBQ021_非资产与检索装备武器状态附属过滤边界()
        {
            var game = NewGame();
            var gw = new PendingGateway();
            game.SetInputGateway(gw);

            var card = game.CardManager.CreateCardInstance(LoadBq("BQ021_huoquzhuangbei"), 1);
            game.ZoneManager.MoveToHand(card, 1);

            // 非资产校验
            Assert.IsTrue(game.PlayerManager.HasEstablishAssetCharge(1), "前置：P1 应有建立资产次数");
            Assert.IsFalse(EstablishAssetEligibility.IsEligible(card), "资格检查应拒绝『非资产』牌");
            Assert.IsFalse(game.TurnManager.EstablishAsset(1, card.UID), "获取装备具『非资产』，不可用于建立资产");

            // 构造 4 张牌库卡：装备附属（中）、真实状态附属 BQ040（中）、研究附属（子类别不符）、装备角色（类别不符）
            var equipAtt = game.CardManager.CreateCardInstance(
                Probe("bq021_eq", category: CardCategory.Attachment, subs: new[] { "装备" }), 1);
            var weaponAtt = game.CardManager.CreateCardInstance(
                Probe("bq021_weapon", category: CardCategory.Attachment, subs: new[] { "武器" }), 1);
            var statusAtt = game.CardManager.CreateCardInstance(LoadBq("BQ040_xianxue"), 1);
            var researchAtt = game.CardManager.CreateCardInstance(
                Probe("bq021_res", category: CardCategory.Attachment, subs: new[] { "研究" }), 1);
            var equipChar = game.CardManager.CreateCardInstance(
                Probe("bq021_char", category: CardCategory.Character, subs: new[] { "装备" }), 1);
            game.DeckManager.SetDeckPlayer1(new List<CardInstance> { researchAtt, equipChar, equipAtt, weaponAtt, statusAtt });

            AddAsset(game, 1, CardColor.Green, "bq021_g1");
            Assert.IsTrue(game.TurnManager.PlayCard(1, card.UID), "支付 1 绿费打出获取装备应成功");
            ResolveStack(game);

            Assert.AreEqual(1, gw.PendingCount, "应弹出牌库检索窗");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind, "应为牌库检索窗");
            Assert.AreEqual(3, req.OptionUids.Count, "仅命中装备、武器与状态附属，排除研究附属与装备角色");
            Assert.IsTrue(req.OptionUids.Contains(equipAtt.UID), "装备附属应在候选中");
            Assert.IsTrue(req.OptionUids.Contains(weaponAtt.UID), "武器附属应在候选中");
            Assert.IsTrue(req.OptionUids.Contains(statusAtt.UID), "状态附属 BQ040 应在候选中");
            Assert.IsFalse(req.OptionUids.Contains(researchAtt.UID), "研究附属不得命中");
            Assert.IsFalse(req.OptionUids.Contains(equipChar.UID), "角色牌不得命中『附属牌』筛选");

            gw.AnswerAt(0, weaponAtt.UID);
            Assert.AreEqual(CardZone.Hand, weaponAtt.CurrentZone, "选中的武器附属应置入手牌");
            Assert.IsTrue(game.TurnManager.ToSnapshot().RevealLog.Any(r => r.PlayerId == 1 && r.Card.Uid == weaponAtt.UID),
                "检索到的附属牌应进入双方可见的展示记录");
        }

        // ==================== 6. BQ040 鲜血 ====================

        [Scenario("SCN-BQ040-FRIENDLY-OR-ENEMY-VAMPIRE-HOST-GRANTS")]
        public void TestBQ040_鲜血结附吸血鬼双通道加成_非吸血鬼拒接与动态转吸血鬼放行()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var bloodTmpl = LoadBq("BQ040_xianxue");
            Assert.IsNotNull(bloodTmpl.TargetRules, "BQ040 应声明结附目标规则");
            Assert.AreEqual(1, bloodTmpl.TargetRules.Count, "仅一条结附目标规则");

            var vampire = PlaceOnArea(game, Probe("bq040_vamp", defense: 2, subs: new[] { "吸血鬼" }), 1, areas[0]);
            var human = PlaceOnArea(game, Probe("bq040_human", defense: 2, subs: new[] { "人类" }), 1, areas[0]);
            var blood = game.CardManager.CreateCardInstance(bloodTmpl, 1);

            // 目标合法性：吸血鬼通过、普通人类拒绝、动态获得吸血鬼后通过
            Assert.IsTrue(TargetValidity.Check(blood, vampire, bloodTmpl.TargetRules[0]).valid, "吸血鬼角色应为合法宿主");
            Assert.IsFalse(TargetValidity.Check(blood, human, bloodTmpl.TargetRules[0]).valid, "非吸血鬼角色不得结附鲜血");
            AddAsset(game, 1, bloodTmpl.ColorLoyaltyRequirements[0].Color, "bq040-asset");
            game.ZoneManager.MoveToHand(blood, 1);
            Assert.IsFalse(game.TurnManager.PlayCard(1, blood.UID, targetCardUid: human.UID), "真实打出入口拒绝非法宿主");
            Assert.AreEqual(CardZone.Hand, blood.CurrentZone, "非法目标拒绝后鲜血留在手牌");
            human.Grant("SubCategory", "吸血鬼", 1);
            Assert.IsTrue(TargetValidity.Check(blood, human, bloodTmpl.TargetRules[0]).valid, "当前子类别转为吸血鬼后应合法");

            // 结附并校验防御 + 图标 + 战力双通道
            Assert.IsTrue(game.TurnManager.PlayCard(1, blood.UID, targetCardUid: vampire.UID), "真实打出鲜血结附于吸血鬼");
            ResolveStack(game);
            Assert.AreEqual(CardZone.AttachedZone, blood.CurrentZone);
            Assert.AreEqual(vampire, blood.AttachedTo);
            Assert.AreEqual(3, vampire.CurrentDefense, "受鲜血结附的角色防御力应 +1（2 -> 3）");
            Assert.IsTrue(vampire.HasIcon("黑刀"), "受鲜血结附的角色应获得［黑刀］图标通道");
            Assert.AreEqual(1, vampire.GetAttribute("战斗"), "受鲜血结附的角色应获得 +1 战斗属性通道");

            // 附属离场后撤销干净
            game.ZoneManager.MoveToGraveyard(blood, 1);
            Assert.AreEqual(2, vampire.CurrentDefense, "离场注销后防御力应还原");
            Assert.IsFalse(vampire.HasIcon("黑刀"), "离场注销后应失去［黑刀］图标");
            Assert.AreEqual(0, vampire.GetAttribute("战斗"), "离场注销后战斗属性应还原");
        }

        // ==================== 7. BQ042 矛盾体 ====================

        [Scenario("SCN-BQ042-SECRET-SPIRIT-AND-TIME-PAID-ATTACHMENT-DESTROY")]
        public void TestBQ042_时间标志自卡移除与本地区或秘社附属消灭及每回合一次()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var p2Council = CouncilMarks.GetCouncil(game.ZoneManager, 2);
            var tmpl = LoadBq("BQ042_maodunti");
            var act = FindEffect(tmpl, "BQ042_3_RemoveTimeMarkerDestroyAttachment");
            Assert.IsNotNull(act, "应找到矛盾体行动能力");

            // 进场后强制放置 1 个时间标志
            var paradox = PlaceOnArea(game, tmpl, 1, areas[0]);
            ResolveStack(game);
            Assert.AreEqual(1, paradox.Counters.TryGetValue("时间标志", out var tm0) ? tm0 : 0, "进场强制触发应放 1 个时间标志");

            // 【隐秘】灵体前提
            Assert.IsFalse(paradox.HasActiveKeyword("灵体"), "无隐秘标志时不具灵体");
            CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(paradox.HasActiveKeyword("灵体"), "有隐秘标志时获得灵体");

            // 布置 4 个附属：本地区附属（中）、敌方秘社附属（中）、外地区附属（不中）、角色附属（不中）
            var localAreaAtt = game.CardManager.CreateCardInstance(
                Probe("bq042_a0", category: CardCategory.Attachment), 2);
            game.ZoneManager.AttachAndRegister(localAreaAtt, null, areas[0]);

            var farAreaAtt = game.CardManager.CreateCardInstance(
                Probe("bq042_a1", category: CardCategory.Attachment), 2);
            game.ZoneManager.AttachAndRegister(farAreaAtt, null, areas[1]);

            var councilAtt = game.CardManager.CreateCardInstance(
                Probe("bq042_c2", category: CardCategory.Attachment), 2);
            game.ZoneManager.AttachAndRegister(councilAtt, p2Council);

            var hostChar = PlaceOnArea(game, Probe("bq042_host"), 2, areas[0]);
            var charAtt = game.CardManager.CreateCardInstance(
                Probe("bq042_ch_att", category: CardCategory.Attachment), 2);
            game.ZoneManager.AttachAndRegister(charAtt, hostChar);

            var cands = TargetZonePool.Collect(act.Target, 1, game.ZoneManager, game.PlayerManager, areas[0]);
            Assert.AreEqual(2, cands.Count, "合法候选应仅含『本地区附属』与『秘社附属』共 2 张");
            Assert.IsTrue(cands.Contains(localAreaAtt), "本地区附属应在候选中");
            Assert.IsTrue(cands.Contains(councilAtt), "秘社附属应在候选中");
            Assert.IsFalse(cands.Contains(farAreaAtt), "其他地区附属不得入选");
            Assert.IsFalse(cands.Contains(charAtt), "结附于角色的附属不得入选");

            // 1) 正例：移除自身时间标志，消灭本地区附属
            Assert.IsTrue(game.EffectEngine.ActivateAbility(paradox, act, localAreaAtt, -1, null, null, paradox.UID),
                "移除自身时间标志发动消灭本地区附属应成功");
            Assert.AreEqual(0, paradox.Counters.TryGetValue("时间标志", out var tm1) ? tm1 : 0, "入栈前应已移除自身 1 个时间标志");
            ResolveStack(game);
            Assert.AreEqual(CardZone.Graveyard, localAreaAtt.CurrentZone, "目标本地区附属应被消灭入墓");

            // 2) 反例（每回合一次）：补充时间标志后同回合第二次发动应被拒
            game.CardManager.AddCounter(paradox, "时间标志", 1);
            Assert.IsFalse(game.EffectEngine.ActivateAbility(paradox, act, councilAtt, -1, null, null, paradox.UID),
                "每回合只能发动一次，同回合第二次发动应被拒绝");

            // 3) 反例（SelfOnly）：新实例自身无时间标志，另一本方角色有时间标志 ⇒ 不能代付
            var paradox2 = PlaceOnArea(game, tmpl, 1, areas[0]);
            ResolveStack(game);
            game.CardManager.AddCounter(paradox2, "时间标志", -1);
            var allyWithMarker = PlaceOnArea(game, Probe("bq042_ally_tm"), 1, areas[0]);
            game.CardManager.AddCounter(allyWithMarker, "时间标志", 2);
            Assert.IsFalse(game.EffectEngine.ActivateAbility(paradox2, act, councilAtt, -1, null, null, allyWithMarker.UID),
                "SelfOnly=true：不得移除其他角色上的时间标志代付");
        }

        // ==================== 8. BQ054 沙地特种兵 ====================

        [Scenario("SCN-BQ054-ENTER-TAP-COVERT-AND-DISCARD-TO-LOCK")]
        public void TestBQ054_进场横置本地区暗藏者与弃牌墓地触发放置锁定标志()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var gw = new PendingGateway();
            game.SetInputGateway(gw);

            // 1) 进场触发：本地区暗藏者（应中）、外地区暗藏者（不中）、本地区正面角色（不中）
            var localCovert = PlaceOnArea(game, Probe("bq054_lc"), 2, areas[0], covert: true);
            var farCovert = PlaceOnArea(game, Probe("bq054_fc"), 2, areas[1], covert: true);
            var localFaceUp = PlaceOnArea(game, Probe("bq054_lf"), 2, areas[0], covert: false);

            PlaceOnArea(game, LoadBq("BQ054_shaditezhongbing"), 1, areas[0]);
            Assert.AreEqual(1, gw.PendingCount, "进场触发应询问本地区暗藏者目标");
            var enterReq = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, enterReq.RequestKind, "应为选目标窗");
            Assert.IsTrue(enterReq.OptionUids.Contains(localCovert.UID), "本地区暗藏者应为合法目标");
            Assert.IsFalse(enterReq.OptionUids.Contains(farCovert.UID), "其他地区暗藏者不得入选");
            Assert.IsFalse(enterReq.OptionUids.Contains(localFaceUp.UID), "正面角色不得入选暗藏者目标");
            // 恰有 1 个本地区暗藏者候选
            gw.AnswerOnlyCandidate();
            ResolveStack(game);
            Assert.IsTrue(localCovert.IsTapped, "选中的本地区暗藏者应被横置");

            // 2) 手牌触发（弃牌后墓地触发）：不限致因（自己弃牌亦触发），可跨地区选角色或暗藏者
            var trooperInHand = game.CardManager.CreateCardInstance(LoadBq("BQ054_shaditezhongbing"), 1);
            game.ZoneManager.MoveToHand(trooperInHand, 1);

            game.TurnManager.DiscardCards(1, new[] { trooperInHand });
            Assert.AreEqual(CardZone.Graveyard, trooperInHand.CurrentZone, "弃牌后沙地特种兵应在墓地");
            Assert.AreEqual(1, gw.PendingCount, "手牌弃牌应触发放置锁定标志选目标");
            var discReq = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, discReq.RequestKind, "应为选目标窗");
            Assert.IsTrue(discReq.OptionUids.Contains(localFaceUp.UID), "任意地区正面角色应在候选中");
            Assert.IsTrue(discReq.OptionUids.Contains(farCovert.UID), "跨地区暗藏者也应在候选中");

            gw.AnswerAt(0, farCovert.UID);
            ResolveStack(game);
            Assert.AreEqual(1, farCovert.Counters.TryGetValue("锁定标志", out var lockCnt) ? lockCnt : 0,
                "选中的跨地区暗藏者应获得 1 个锁定标志");

            // 3) 反例：墓地里已有沙地特种兵时，弃掉别的手牌不得再次触发
            var otherHand = game.CardManager.CreateCardInstance(Probe("bq054_other"), 1);
            game.ZoneManager.MoveToHand(otherHand, 1);
            game.TurnManager.DiscardCards(1, new[] { otherHand });
            Assert.AreEqual(0, gw.PendingCount, "弃掉其他牌不得触发墓地中的沙地特种兵（EventCardMustBeSelf）");
        }

        // ==================== 9. BQ061 钻研故纸堆 ====================

        [Scenario("SCN-BQ061-RECOVER-OWN-PLAN-TASK-OR-ORDER")]
        public void TestBQ061_回收墓地计划任务或命令牌_排除普通牌与敌方墓地()
        {
            var game = NewGame();
            var tmpl = LoadBq("BQ061_zuanyanguzhidui");
            var eff = FindEffect(tmpl, "BQ061_1_ReturnPlanQuestOrOrderFromGraveyard");
            Assert.IsNotNull(eff, "应找到钻研故纸堆效果");

            var myPlan = game.CardManager.CreateCardInstance(
                Probe("bq061_plan", category: CardCategory.Attachment, subs: new[] { "策略", "计划" }), 1);
            var myOrder = game.CardManager.CreateCardInstance(
                Probe("bq061_order", category: CardCategory.Sorcery, subs: new[] { "命令" }), 1);
            var myQuest = game.CardManager.CreateCardInstance(
                Probe("bq061_quest", category: CardCategory.QuestLand, subs: new[] { "遗迹" }), 1);
            var myNormalChar = game.CardManager.CreateCardInstance(
                Probe("bq061_char", category: CardCategory.Character, subs: new[] { "人类" }), 1);
            var enemyPlan = game.CardManager.CreateCardInstance(
                Probe("bq061_enemy_plan", category: CardCategory.Attachment, subs: new[] { "计划" }), 2);

            game.ZoneManager.MoveToGraveyard(myPlan, 1);
            game.ZoneManager.MoveToGraveyard(myOrder, 1);
            game.ZoneManager.MoveToGraveyard(myQuest, 1);
            game.ZoneManager.MoveToGraveyard(myNormalChar, 1);
            game.ZoneManager.MoveToGraveyard(enemyPlan, 2);

            // 候选核对：恰含本方计划/命令/任务，排除普通角色与敌方计划
            var cands = TargetZonePool.Collect(eff.Target, 1, game.ZoneManager, game.PlayerManager);
            Assert.AreEqual(3, cands.Count, "应命中本方计划、命令、任务共 3 张");
            Assert.IsTrue(cands.Contains(myPlan), "计划牌应入选");
            Assert.IsTrue(cands.Contains(myOrder), "命令牌应入选");
            Assert.IsTrue(cands.Contains(myQuest), "任务牌（CategoryFlag.QuestLand）应经 SpecAlt 入选");
            Assert.IsFalse(cands.Contains(myNormalChar), "普通角色不得入选");
            Assert.IsFalse(cands.Contains(enemyPlan), "敌方墓地计划牌不得入选");

            // 正例：真实打出回收任务牌与命令牌
            AddAsset(game, 1, CardColor.Gray, "bq061_g1");
            AddAsset(game, 1, CardColor.Gray, "bq061_g2");

            var cast1 = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(cast1, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, cast1.UID, targetCardUid: myQuest.UID), "指定墓地任务牌打出应成功");
            ResolveStack(game);
            Assert.AreEqual(CardZone.Hand, myQuest.CurrentZone, "目标任务牌应移回 P1 手牌");

            var cast2 = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(cast2, 1);
            Assert.IsTrue(game.TurnManager.PlayCard(1, cast2.UID, targetCardUid: myOrder.UID), "指定墓地命令牌打出应成功");
            ResolveStack(game);
            Assert.AreEqual(CardZone.Hand, myOrder.CurrentZone, "目标命令牌应移回 P1 手牌");
        }

        // ==================== 10. BQ068 易洛魁遗族祭司 ====================

        [Scenario("SCN-BQ068-FRIENDLY-DEATH-INCLUDES-SELF-AND-PREDICTS")]
        public void TestBQ068_本方角色含自身死亡触发预测1_敌方死亡不触发()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var gw = new PendingGateway();
            game.SetInputGateway(gw);

            // 给 P1 牌库放 2 张牌以便预测 1
            var d1 = game.CardManager.CreateCardInstance(Probe("bq068_d1"), 1);
            var d2 = game.CardManager.CreateCardInstance(Probe("bq068_d2"), 1);
            game.DeckManager.SetDeckPlayer1(new List<CardInstance> { d1, d2 });

            var priest = PlaceOnArea(game, LoadBq("BQ068_yiluokuiyizujisi"), 1, areas[0]);
            var allyChar = PlaceOnArea(game, Probe("bq068_ally"), 1, areas[0]);
            var enemyChar = PlaceOnArea(game, Probe("bq068_enemy"), 2, areas[0]);

            // 1) 反例：敌方角色死亡不触发
            game.CardManager.DestroyInstance(enemyChar);
            ResolveStack(game);
            Assert.AreEqual(0, gw.CountOf(ChoiceRequest.Kind.Prediction), "敌方角色死亡不应触发易洛魁遗族祭司预测");

            // 2) 正例：另一本方角色死亡触发预测 1
            game.CardManager.DestroyInstance(allyChar);
            ResolveStack(game);
            Assert.AreEqual(1, gw.PendingCount, "本方其他角色死亡后应挂起预测 1 窗口");
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, gw.PendingRequestAt(0).RequestKind, "应为预测窗");
            Assert.AreEqual(1, gw.PendingRequestAt(0).Amount, "预测张数应为 1");
            gw.AnswerLast();

            // 3) 正例（未写『其他』）：易洛魁遗族祭司自身死亡同样触发预测 1
            game.CardManager.DestroyInstance(priest);
            ResolveStack(game);
            Assert.AreEqual(1, gw.PendingCount, "易洛魁遗族祭司自身死亡也应触发预测 1");
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, gw.PendingRequestAt(0).RequestKind, "自身死亡应弹出预测窗");
            gw.AnswerLast();
            Assert.AreEqual(2, gw.CountOf(ChoiceRequest.Kind.Prediction), "他人死亡与自身死亡共应触发 2 次预测");
        }

        [Scenario("SCN-BQ068-PAID-GRAVEYARD-COST-BONUS-CONSUMED-BY-FIRST-DUEL")]
        public void TestBQ068_快速行动横置墓地角色置底与下一次隐秘对抗加一()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var tmpl = LoadBq("BQ068_yiluokuiyizujisi");
            var quick = FindEffect(tmpl, "BQ068_2_QuickTapGraveToBottomDuelBonus");
            Assert.IsNotNull(quick, "应找到快速行动能力");
            Assert.AreEqual("目标", quick.CardCost.CostAction.Args[0], "牌作代价动作对象必须为『目标』，不可误写『自身』");

            var priest = PlaceOnArea(game, tmpl, 1, areas[0]);

            // 1) 反例：墓地仅有事务牌（无角色牌）⇒ 不可发动且不横置
            var gySorcery = game.CardManager.CreateCardInstance(
                Probe("bq068_gy_sorc", category: CardCategory.Sorcery), 1);
            game.ZoneManager.MoveToGraveyard(gySorcery, 1);
            Assert.IsFalse(game.EffectEngine.ActivateAbility(priest, quick, null),
                "本方墓地无角色牌时不可发动");
            Assert.IsFalse(priest.IsTapped, "发动失败不得横置祭司");

            // 2) 正例：墓地放 2 张角色牌，显式选第 2 张置于牌库底 → 横置祭司 + 结算后下一次隐秘对抗 +1
            var gyChar1 = game.CardManager.CreateCardInstance(Probe("bq068_gy_c1"), 1);
            var gyChar2 = game.CardManager.CreateCardInstance(Probe("bq068_gy_c2"), 1);
            game.ZoneManager.MoveToGraveyard(gyChar1, 1);
            game.ZoneManager.MoveToGraveyard(gyChar2, 1);

            Assert.IsTrue(game.EffectEngine.ActivateAbility(
                    priest, quick, null, -1, null, null, null, null, new List<string> { gyChar2.UID }),
                "墓地有角色牌时快速行动应发动成功");
            Assert.IsTrue(priest.IsTapped, "发动代价应横置祭司");
            Assert.AreEqual(CardZone.AreaZone, priest.CurrentZone, "祭司自身仍应在场（未被误置底）");
            Assert.AreEqual(CardZone.Deck, gyChar2.CurrentZone, "选中的墓地角色应已移回牌库底");
            var p1Deck = game.TurnManager.GetDeckOf(1);
            Assert.AreEqual(gyChar2.UID, p1Deck[p1Deck.Count - 1].UID, "该角色应位于本方牌库最底端");

            ResolveStack(game);
            for (int round = 0; round < 2; round++)
            {
                var chosen = new List<CardInstance>();
                for (int seat = 1; seat <= 2; seat++)
                {
                    foreach (var hand in game.TurnManager.GetHandOf(seat).ToArray())
                        game.ZoneManager.MoveToDeckBottom(hand, seat);
                    var template = Probe($"bq068-duel-{round}-{seat}");
                    template.SecretValue = 1;
                    var card = game.CardManager.CreateCardInstance(template, seat);
                    game.ZoneManager.MoveToHand(card, seat);
                    chosen.Add(card);
                }
                var gate = TestGateway.InstallAny(game, new PendingGateway());
                game.PlayerManager.GrantTemporaryMana(1, 2);
                game.TurnManager.PriorityPlayerId = 1;
                var gambit = BtFixture.Hand(game, "BQ002_minruidemaotouying");
                var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
                router.ActivateAbility(gambit.UID, "BQ002_2_MysticGambit2", null, 1);
                ResolveStack(game);
                Assert.AreEqual(CardZone.Graveyard, gambit.CurrentZone);
                for (int seat = 1; seat <= 2; seat++)
                {
                    Assert.AreEqual(ChoiceRequest.Kind.SelectHandCard, gate.PendingRequestAt(0)?.RequestKind);
                    Assert.AreEqual(seat, gate.PendingRequestAt(0).PlayerId);
                    gate.AnswerAt(0, chosen[seat - 1].UID);
                }
                if (round == 0)
                {
                    var reward = gate.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.ForceChoice, reward?.RequestKind);
                    Assert.AreEqual(1, reward.PlayerId);
                    gate.AnswerAt(0, SecretDuelRule.OwnSecretOption);
                }
                else
                {
                    Assert.AreEqual(0, gate.PendingCount, "第二次对抗同隐秘值平手，已消费的加成不再改变胜负");
                }
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
            }
            Assert.AreEqual(1, CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Secret));
        }

        // ==================== 11. BQ077 近海食人鱼 ====================

        [Scenario("SCN-BQ077-AUTHORITATIVE-EQUIPMENT-PLAY-REJECTS-FISH")]
        [Scenario("SCN-BQ077-WATER-AREA-GRANTS-BLACK-BLADE")]
        public void TestBQ077_不能被装备结附与水域地区黑刀双通道开关()
        {
            var game = NewGame(0);
            string plainArea = RegisterArea(game, "bq077_plain", 1, "城市");
            string waterArea = RegisterArea(game, "bq077_water", 2, "水域");

            var fish = PlaceOnArea(game, LoadBq("BQ077_jinhaishirenyu"), 1, plainArea);
            game.EffectEngine.RegisterPersistent(fish);

            Assert.IsTrue(fish.HasStaticFlag(StaticKind.CannotBeAttached), "近海食人鱼应具 CannotBeAttached 静止标记");
            var rifle = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", "BQ110_M16buqiang"), 1);
            game.ZoneManager.MoveToHand(rifle, 1);
            foreach (var requirement in rifle.PlayerTemplate.ColorLoyaltyRequirements)
                for (int i = 0; i < requirement.Amount; i++) JzWmFixture.Asset(game, 1, requirement.Color);
            game.PlayerManager.GrantTemporaryMana(1, 10);
            var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager);
            int mana = game.PlayerManager.GetAvailableMana(1);
            Assert.IsFalse(router.PlayCard(1, rifle.UID, null, fish.UID, out _));
            Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
            Assert.AreEqual(CardZone.Hand, rifle.CurrentZone);
            var legalHost = PlaceOnArea(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 1, plainArea);
            Assert.IsTrue(router.PlayCard(1, rifle.UID, null, legalHost.UID, out string reason), reason);
            ResolveStack(game);
            Assert.AreEqual(legalHost, rifle.AttachedTo);

            // 非水域地区：无黑刀
            Assert.IsFalse(fish.HasIcon("黑刀"), "非水域地区不应获得［黑刀］图标");
            Assert.AreEqual(0, fish.GetAttribute("战斗"), "非水域地区不应获得 +1 战斗");

            // 移入水域地区：获得黑刀（图标 + 战斗双通道）
            game.ZoneManager.MoveToArea(fish, waterArea, 1);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsTrue(fish.HasIcon("黑刀"), "位于水域地区应获得［黑刀］图标");
            Assert.AreEqual(1, fish.GetAttribute("战斗"), "位于水域地区应获得 +1 战斗属性");

            // 离开水域地区：失去黑刀
            game.ZoneManager.MoveToArea(fish, plainArea, 1);
            game.EffectEngine.ReevaluatePrereqs(1);
            Assert.IsFalse(fish.HasIcon("黑刀"), "离开水域后应失去［黑刀］图标");
            Assert.AreEqual(0, fish.GetAttribute("战斗"), "离开水域后战斗属性应还原");
        }

        [Scenario("SCN-BQ077-DECK-TO-GRAVEYARD-ONLY-WATER-AND-REENTRY-VERSION")]
        public void TestBQ077_牌库入墓进目标水域地区与离墓版本锁()
        {
            var game = NewGame(0);
            string plainArea = RegisterArea(game, "bq077_plain2", 1, "城市");
            string waterArea = RegisterArea(game, "bq077_water2", 2, "水域");
            var gw = new PendingGateway();
            game.SetInputGateway(gw);

            var tmpl = LoadBq("BQ077_jinhaishirenyu");
            var trig = FindEffect(tmpl, "BQ077_3_EnterWaterAreaFromDeckToGraveyard");
            Assert.IsNotNull(trig, "应找到墓地触发效果");
            Assert.AreEqual("牌库", trig.EnterGraveyardFromZones, "来源区门禁必须声明为『牌库』");
            var discardedFish = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToHand(discardedFish, 1);
            Assert.AreEqual(1, game.TurnManager.DiscardCards(1, new[] { discardedFish }, causePlayerId: 2, byEffect: true));
            Assert.AreEqual(CardZone.Graveyard, discardedFish.CurrentZone, "效果弃牌后近海食人鱼应留在墓地");
            Assert.AreEqual(0, gw.PendingCount, "从手牌入墓不得打开水域地区选择窗");
            Assert.IsTrue(game.StackManager.IsEmpty, "从手牌入墓不得加入触发");

            var destroyedFish = PlaceOnArea(game, tmpl, 1, plainArea);
            Assert.IsTrue(game.CardManager.DestroyInstance(destroyedFish, causePlayerId: 2));
            Assert.AreEqual(CardZone.Graveyard, destroyedFish.CurrentZone, "场上被消灭后近海食人鱼应留在墓地");
            Assert.AreEqual(0, gw.PendingCount, "从场上入墓不得打开水域地区选择窗");
            Assert.IsTrue(game.StackManager.IsEmpty, "从场上入墓不得加入触发");

            // 正例：从牌库进入本方墓地 → 仅水域地区可选 → 放置进场并置于水域地区
            var fish1 = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToDeckTop(fish1, 1);
            game.CardManager.MoveCardToGraveyard(fish1, GraveyardEntryCause.Effect);

            Assert.AreEqual(1, gw.PendingCount, "从牌库进入墓地应触发选水域地区");
            var req1 = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, req1.RequestKind, "应为选目标地区窗");
            Assert.IsTrue(req1.OptionUids.Contains(waterArea), "水域地区应在候选中");
            Assert.IsFalse(req1.OptionUids.Contains(plainArea), "非水域地区不得出现在候选中");
            // 场上恰有 1 个水域地区
            gw.AnswerOnlyCandidate();
            ResolveStack(game);

            Assert.AreEqual(CardZone.AreaZone, fish1.CurrentZone, "结算后近海食人鱼应放置进场");
            Assert.AreEqual(waterArea, fish1.ZoneDetailId, "应置于所选目标水域地区");

            // 反例（版本锁）：入栈后、结算前离开墓地 ⇒ 结算时不得从新区域拉回场上
            var fish2 = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToDeckTop(fish2, 1);
            game.CardManager.MoveCardToGraveyard(fish2, GraveyardEntryCause.Effect);

            Assert.AreEqual(1, gw.PendingCount, "第二条鱼从牌库进墓同样触发选水域地区");
            gw.AnswerOnlyCandidate();
            Assert.IsFalse(game.StackManager.IsEmpty, "选完目标后触发应已入栈等待结算");

            // 结算前把 fish2 移回手牌（离开墓地，刷新版本号）
            game.CardManager.MoveCardToHand(fish2);
            Assert.AreEqual(CardZone.Hand, fish2.CurrentZone, "前置：fish2 已在结算前离开墓地回到手牌");

            ResolveStack(game);
            Assert.AreEqual(CardZone.Hand, fish2.CurrentZone, "版本锁生效：离墓后不得再从手牌拉回场上");

            var fish3 = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToDeckTop(fish3, 1);
            game.CardManager.MoveCardToGraveyard(fish3, GraveyardEntryCause.Effect);
            gw.AnswerOnlyCandidate();
            Assert.IsFalse(game.StackManager.IsEmpty);
            game.CardManager.MoveCardToHand(fish3);
            game.ZoneManager.MoveToGraveyard(fish3, 1);
            ResolveStack(game);
            Assert.AreEqual(CardZone.Graveyard, fish3.CurrentZone, "同一实例返回墓地，旧触发不能拉回新版本");
        }
    }
}
