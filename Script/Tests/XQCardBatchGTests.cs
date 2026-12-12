using System.Collections.Generic;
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
    /// 【XQ 卡效果·批 G】检索 / 放置进场族（2026-11-03）。
    /// 同一组原语＝`Search`（P2 已实现），本批把它接到真实卡上，并补两处挡路的缺口：
    ///  · `DeckSearchFilter` 只有 `卡名:`（**包含**）⇒ 「名为无知路人的牌」会把名字里只是**含有**
    ///    该串的卡一起命中，新增 `名称:`（**完全相等**）；
    ///  · `Search` 只会取**一张** ⇒ 「寻找**至多**三张」写不出来，新增 `Args[6]`（数量表达）+ 联机多选
    ///    （`ChoiceRequest.SelectCount/SelectMin` → `CardPickWindow.MinPick`）。
    ///
    /// 覆盖：XQ028 冥想者（洗牌 → 展示 → 置牌库顶）、XQ048 街头演说家（至多三张 · 进场到本地区）。
    /// </summary>
    public class XQCardBatchGTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/PlayerCards/XQ/";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261108 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Load(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(Dir + uid + ".tres");
            Assert.IsNotNull(tmpl, $"{uid} 的 .tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        /// <summary>按卡名造探针卡（检索筛选读的是 `PlayerTemplate.CardName` / `SubCategories`）。</summary>
        private static PlayerCardData NamedProbe(string uid, string name,
            CardCategory cat = CardCategory.Character, string sub = "人类")
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = name, Cost = 0,
                CategoryFlag = cat,
                Defense = cat == CardCategory.Attachment ? -1 : 2,
            };
            t.SubCategories.Add(sub);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance IntoDeck(GameInitializer game, PlayerCardData tpl, int pid, bool top = false)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.TurnManager.ReturnCardToDeck(c, pid, top);
            return c;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static string Area(GameInitializer game, int index)
            => game.AreaManager.GetOrderedAreaUids()[index];

        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        private static int DeckCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Deck, pid).Count;

        private static int HandCount(GameInitializer game, int pid)
            => game.ZoneManager.GetZoneCards(CardZone.Hand, pid).Count;

        private static List<CardInstance> AreaCards(GameInitializer game, string areaUid)
            => game.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, areaUid);

        private static CardInstance TopOfDeck(GameInitializer game, int pid)
        {
            var top = game.TurnManager.PeekDeckOf(pid, 1);
            return top.Count > 0 ? top[0] : null;
        }

        /// <summary>
        /// 【桩】检索多选：按 `Take` 张回 `SelectedUids`（`Take=0` 模拟"一张都不选"；
        /// `IllegalUid` 非空则回一个**不在候选里**的 UID，验服务端权威复检）。
        /// `AutoAnswerGateway` 恒只回单值 `SelectedUid`，测不到"一次取多张"，故单开一个桩。
        /// </summary>
        private sealed class MultiDeckGateway : Script.Net.IInputGateway
        {
            public readonly List<Script.Net.ChoiceRequest> Requests = new List<Script.Net.ChoiceRequest>();
            public int Take;
            public string IllegalUid;

            public MultiDeckGateway(int take) { Take = take; }

            public Script.Net.ChoiceRequest LastOf(Script.Net.ChoiceRequest.Kind kind)
            {
                for (int i = Requests.Count - 1; i >= 0; i--)
                    if (Requests[i] != null && Requests[i].RequestKind == kind) return Requests[i];
                return null;
            }

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(
                int playerId, Script.Net.ChoiceRequest req)
            {
                Requests.Add(req);
                var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
                switch (req?.RequestKind)
                {
                    case Script.Net.ChoiceRequest.Kind.SelectDeckCard:
                        if (!string.IsNullOrEmpty(IllegalUid)) { r.SelectedUids.Add(IllegalUid); break; }
                        int n = System.Math.Min(Take, req.OptionUids?.Count ?? 0);
                        for (int i = 0; i < n; i++) r.SelectedUids.Add(req.OptionUids[i]);
                        break;
                    case Script.Net.ChoiceRequest.Kind.SelectTriggerOrder:
                        for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) r.SelectedIndices.Add(i);
                        break;
                    case Script.Net.ChoiceRequest.Kind.ConfirmTargets:
                        r.Confirmed = true;
                        break;
                    default:
                        if (req?.OptionUids != null && req.OptionUids.Count > 0)
                            r.SelectedUid = req.OptionUids[0];
                        break;
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        // ==================== ① XQ028 冥想者（进场：找修行牌 → 洗牌 → 展示 → 置牌库顶） ====================

        private sealed class ShuffleCounter(Script.Game.IRandomSource random) : Script.Game.IRandomSource
        {
            public int Count { get; private set; }
            public int Next(int maxExclusive) => random.Next(maxExclusive);
            public int Next(int minInclusive, int maxExclusive) => random.Next(minInclusive, maxExclusive);
            public void Shuffle<T>(IList<T> cards)
            {
                Count++;
                random.Shuffle(cards);
            }
        }

        private static ShuffleCounter CountShuffles(GameInitializer game)
        {
            var counter = new ShuffleCounter(game.RandomSource);
            game.DeckManager.Initialize(game.CardManager, counter);
            return counter;
        }

        /// <summary>结构：进场触发 + 强制 + 检索（筛选＝修行 / 去向＝牌库顶 / 附加＝展示）。</summary>
        public void TestXQ028_结构_进场检索修行牌并置牌库顶()
        {
            var tmpl = Load("XQ028_mingxiangzhe");
            var e = Find(tmpl, "XQ028_1_SearchPracticeToDeckTop");
            Assert.IsNotNull(e, "应有『进场触发：从你的牌库中寻找一张修行牌，将你的牌库洗牌，然后展示该牌并将其置于你的牌库顶』");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "进场触发");
            Assert.IsFalse(e.Forced, "卡文只写『进场触发：』、无『强制』⇒ 可放弃（十问 §三-3）");

            Assert.AreEqual(1, e.Actions.Count, "一条动作");
            var a = e.Actions[0];
            Assert.AreEqual(ActionVerb.Search, a.Verb, "检索");
            Assert.AreEqual("子类别:修行", a.Args[0],
                "『修行』是**附属卡的子类别**（XQ032 等），不是类别也不是关键字");
            Assert.AreEqual("牌库顶", a.Args[1],
                "去向＝牌库顶（该去向**自己先洗牌再置顶**，与卡文顺序一致）");
            Assert.AreEqual("展示", a.Args[2], "『展示该牌』＝公开揭示");
        }

        /// <summary>行为：牌库深处的修行牌被找到、洗回后置于**牌库顶**；手牌不增（检索不是抓牌）。</summary>
        [Scenario("SCN-XQ028-ADMISSION-EA2F8B24B0")]
        public void TestXQ028_找到修行牌并置于牌库顶()
        {
            var game = NewGame();
            var choiceProbe = TestGateway.InstallAny(game, new ChoiceProbe(new AutoAnswerGateway(), game.EffectEngine));
            var a0 = Area(game, 0);

            // 先放"别的牌"，再把修行牌放**底部** ⇒ 起始时它不在顶部（否则置顶断言是假绿）
            IntoDeck(game, NamedProbe("T_xqg_028_o1", "探针_凡俗甲"), 1, top: true);
            IntoDeck(game, NamedProbe("T_xqg_028_o2", "探针_凡俗乙"), 1, top: true);
            var practice = IntoDeck(game, NamedProbe("T_xqg_028_p", "探针_面壁", CardCategory.Attachment, "修行"), 1);
            Assert.IsTrue(!ReferenceEquals(TopOfDeck(game, 1), practice),
                "前置：修行牌起手不在牌库顶（否则无法证明它被『找出来再置顶』）");

            int deckBefore = DeckCount(game, 1);
            int handBefore = HandCount(game, 1);

            var shuffles = CountShuffles(game);
            OnField(game, Load("XQ028_mingxiangzhe"), 1, a0);
            ResolveStack(game);

            Assert.AreEqual(1, shuffles.Count, "命中修行牌，置顶前只洗一次");
            Assert.AreEqual(deckBefore, DeckCount(game, 1),
                "牌库张数不变（取出一张、洗完再放回顶部）");
            Assert.IsTrue(ReferenceEquals(TopOfDeck(game, 1), practice),
                "**找到的修行牌被置于牌库顶**");
            Assert.AreEqual(handBefore, HandCount(game, 1), "检索不是抓牌，手牌不增");
            foreach (var row in choiceProbe.ForSource("XQ028"))
                Godot.GD.Print($"[XQ-ADMISSION-CHOICE] XQ028 {row.Kind} {row.EffectId} {row.Timing} {row.Phase}");
            ChoiceSpecAssert.Verify(choiceProbe, "XQ028");
        }

        /// <summary>行为：牌库没有修行牌 ⇒ 什么都不移动（仍照常洗牌，卡文『将你的牌库洗牌』无条件）。</summary>
        [Scenario("SCN-XQ028-ADMISSION-9DE84B6C6B")]
        public void TestXQ028_没有修行牌时不动牌库()
        {
            var game = NewGame();
            TestGateway.Install(game, new AutoAnswerGateway());
            var a0 = Area(game, 0);

            IntoDeck(game, NamedProbe("T_xqg_028_c1", "探针_无修行甲"), 1, top: true);
            IntoDeck(game, NamedProbe("T_xqg_028_c2", "探针_无修行乙"), 1, top: true);

            int deckBefore = DeckCount(game, 1);
            int handBefore = HandCount(game, 1);

            var shuffles = CountShuffles(game);
            OnField(game, Load("XQ028_mingxiangzhe"), 1, a0);
            ResolveStack(game);

            Assert.AreEqual(1, shuffles.Count, "已检索且没有修行牌，仍须洗一次牌");
            Assert.AreEqual(deckBefore, DeckCount(game, 1), "没有匹配 ⇒ 牌库张数不变");
            Assert.AreEqual(handBefore, HandCount(game, 1), "不会因为找不到就改成「抓到手里」");
        }

        [Scenario("SCN-XQ028-BLOCKED-SEARCH-NO-SHUFFLE")]
        public void TestXQ028_禁止检索时不开选牌窗且不洗牌()
        {
            var game = NewGame();
            var gateway = new AutoAnswerGateway();
            TestGateway.Install(game, gateway);
            var area = Area(game, 0);
            var lockSource = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JZ072"), 2);
            game.ZoneManager.AttachAndRegister(lockSource, null, area);
            var practice = IntoDeck(game, NamedProbe("T_xq028_blocked", "探针_修行", CardCategory.Attachment, "修行"), 1, top: true);
            var shuffles = CountShuffles(game);

            OnField(game, Load("XQ028_mingxiangzhe"), 1, area);
            ResolveStack(game);

            Assert.AreEqual(0, gateway.CountOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard), "检索被禁止，不发选牌请求");
            Assert.AreEqual(0, shuffles.Count, "没有实际检索，不洗牌");
            Assert.AreEqual(practice, TopOfDeck(game, 1), "牌库顶保留原牌");
            Assert.IsTrue(game.StackManager.IsEmpty, "进场触发正常结束");
        }

        // ==================== ② XQ048 街头演说家（公开 声望 进场：至多三张无知路人进场到本地区） ====================

        /// <summary>结构：三条前缀（公开 / 声望关键字 / 声望规则）+ 进场检索（精确卡名 / 进场 / 至多3）。</summary>
        public void TestXQ048_结构_前缀与至多三张检索()
        {
            var tmpl = Load("XQ048_jietouyanshuojia");

            var pub = Find(tmpl, "XQ048_0_Public");
            Assert.IsNotNull(pub, "前缀『公开』必须显式装载（`HasInherentKeyword` 只读 EffectDataList）");
            var renownKw = Find(tmpl, "XQ048_0_RenownKeyword");
            Assert.IsNotNull(renownKw, "前缀『声望』的关键字部分");
            var renown = Find(tmpl, "XQ048_0_Renown");
            Assert.IsNotNull(renown, "前缀『声望』的规则本体（每次势力对抗结算后触发）");

            var e = Find(tmpl, "XQ048_1_SearchInnocentOnEnter");
            Assert.IsNotNull(e, "应有『进场触发：自你的牌库中寻找至多三张名为无知路人的牌，将他们放置进场…然后洗牌』");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "进场触发");

            Assert.AreEqual(1, e.Actions.Count, "一条动作");
            var a = e.Actions[0];
            Assert.AreEqual(ActionVerb.Search, a.Verb, "检索");
            Assert.AreEqual("名称:无知路人", a.Args[0],
                "**完整卡名相等**：`卡名:` 是包含匹配，会把只是**含有**该串的名字（如「无知路人（女）」这类后缀名）也算进来");
            Assert.AreEqual("进场", a.Args[1], "去向＝放置进场");
            Assert.AreEqual("至多3", a.Args[6], "上限 3、可少取（含一张都不取）");
        }

        /// <summary>
        /// 行为：三张「无知路人」正面进场到街头演说家所在地区；名字只是**含有**该串的后缀名（探针「无知路人（女）」）
        /// **不在候选里**。⚠ 真实卡 XQ052 的印名就是「无知路人」（2026-11-16 数据已改正）⇒ 它是合法候选，
        /// 这里刻意用**合成探针**当反例，不拿真实卡当反例。
        /// </summary>
        [Scenario("SCN-XQ048-ADMISSION-B6FA3C37F1")]
        public void TestXQ048_至多三张无知路人进场到本地区()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new MultiDeckGateway(3));
            var a0 = Area(game, 0);

            var p1 = IntoDeck(game, NamedProbe("T_xqg_048_a", "无知路人"), 1, top: true);
            var p2 = IntoDeck(game, NamedProbe("T_xqg_048_b", "无知路人"), 1, top: true);
            var p3 = IntoDeck(game, NamedProbe("T_xqg_048_c", "无知路人"), 1, top: true);
            var wrong = IntoDeck(game, NamedProbe("T_xqg_048_w", "无知路人（女）"), 1, top: true);

            int deckBefore = DeckCount(game, 1);

            OnField(game, Load("XQ048_jietouyanshuojia"), 1, a0);
            ResolveStack(game);

            var req = gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard);
            Assert.IsNotNull(req, "应下发检索取牌请求");
            Assert.AreEqual(3, req.OptionUids.Count,
                "候选恰好 3 张：名字只**含有**该串的探针不能进候选（`名称:` 是精确匹配）");
            Assert.IsTrue(!req.OptionUids.Contains(wrong.UID), "「无知路人（女）」探针不在候选里");
            Assert.AreEqual(3, req.SelectCount, "一次最多选 3 张");
            Assert.AreEqual(0, req.SelectMin, "「至多」⇒ 下限 0（可以少选/不选）");

            var landed = AreaCards(game, a0);
            foreach (var c in new[] { p1, p2, p3 })
                Assert.IsTrue(landed.Contains(c), $"{c.PlayerTemplate.CardName} 应正面进场到本地区");
            Assert.AreEqual(deckBefore - 3, DeckCount(game, 1), "牌库 −3");
            Assert.AreEqual(CardZone.Deck, wrong.CurrentZone, "「无知路人（女）」探针留在牌库");
            foreach (var c in new[] { p1, p2, p3 })
            {
                Assert.AreEqual(CardZone.AreaZone, c.CurrentZone, "进场＝争夺区");
                Assert.AreEqual(1, c.ControllerId, "由检索者操控");
            }
        }

        /// <summary>行为：牌库只有两张「无知路人」⇒ 取两张（`min(3, 候选数)`），不会凭空多放。</summary>
        [Scenario("SCN-XQ048-ADMISSION-C3B47264E5")]
        public void TestXQ048_候选不足三张时只放两张()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new MultiDeckGateway(3));
            var a0 = Area(game, 0);

            var p1 = IntoDeck(game, NamedProbe("T_xqg_048_x1", "无知路人"), 1, top: true);
            var p2 = IntoDeck(game, NamedProbe("T_xqg_048_x2", "无知路人"), 1, top: true);

            OnField(game, Load("XQ048_jietouyanshuojia"), 1, a0);
            ResolveStack(game);

            var req = gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard);
            Assert.AreEqual(2, req?.OptionUids.Count, "候选只有 2 张");
            var landed = AreaCards(game, a0);
            Assert.IsTrue(landed.Contains(p1) && landed.Contains(p2), "两张都进场");
        }

        /// <summary>行为：玩家一张都不选 ⇒ 一张都不放（「至多」不是"必须三张"），牌库张数不变。</summary>
        [Scenario("SCN-XQ048-ADMISSION-4AB8A4C9FA")]
        public void TestXQ048_一张都不选时不放牌()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new MultiDeckGateway(0));
            var a0 = Area(game, 0);

            var p1 = IntoDeck(game, NamedProbe("T_xqg_048_y1", "无知路人"), 1, top: true);
            IntoDeck(game, NamedProbe("T_xqg_048_y2", "无知路人"), 1, top: true);
            int deckBefore = DeckCount(game, 1);
            int areaBefore = AreaCards(game, a0).Count;

            OnField(game, Load("XQ048_jietouyanshuojia"), 1, a0);
            ResolveStack(game);

            Assert.IsNotNull(gw.LastOf(Script.Net.ChoiceRequest.Kind.SelectDeckCard), "检索请求照常下发");
            Assert.AreEqual(CardZone.Deck, p1.CurrentZone, "玩家没选 ⇒ 牌留在牌库");
            Assert.AreEqual(deckBefore, DeckCount(game, 1), "牌库张数不变");
            Assert.AreEqual(areaBefore + 1, AreaCards(game, a0).Count,
                "本地区只多了街头演说家自己，没有再放进角色");
        }

        /// <summary>行为：回包带**非法 UID** ⇒ 整条动作不生效（服务端权威复检 fail-closed，不猜意图）。</summary>
        [Scenario("SCN-XQ048-ADMISSION-A77E0D088A")]
        public void TestXQ048_回包非法UID时整条动作不生效()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new MultiDeckGateway(3));
            var a0 = Area(game, 0);

            var p1 = IntoDeck(game, NamedProbe("T_xqg_048_z1", "无知路人"), 1, top: true);
            var wrong = IntoDeck(game, NamedProbe("T_xqg_048_zw", "无知路人（女）"), 1, top: true);
            gw.IllegalUid = wrong.UID;      // 不在候选里
            int areaBefore = AreaCards(game, a0).Count;

            OnField(game, Load("XQ048_jietouyanshuojia"), 1, a0);
            ResolveStack(game);

            Assert.AreEqual(CardZone.Deck, p1.CurrentZone, "整条动作作废 ⇒ 合法候选也不会被放进去");
            Assert.AreEqual(areaBefore + 1, AreaCards(game, a0).Count, "本地区没有新增角色（只多了街头演说家自己）");
            Assert.AreEqual(CardZone.Deck, wrong.CurrentZone, "非法回包的那张牌原地不动");
        }
    }
}
