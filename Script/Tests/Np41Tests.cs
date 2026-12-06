using System.Collections.Generic;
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
    /// 【NP41·2026-11-18】牌库顶 N 张的受限检索（含"任意数量、可 0"与**动态 N**）。
    ///
    /// 立案时以为四处都缺，实测只缺两处（其余早在 XQ 批G 就落地了，本文件把这三处一起锁住）：
    ///  · ✅ 范围 `牌库顶:N`  —— 已有（JC032 牌库顶 6 张），但**只认常量**；
    ///  · ✅ 「至多 N 张」多选 —— 已有（`Args[6]="至多3"` → `SelectCount/SelectMin`，XQ048）；
    ///  · ❌ **N 随条件变化** —— 新增 `牌库顶:N|M:条件谓词`（条件成立取 M，否则取 N）；
    ///  · ❌ **「任意数量」** —— 新增 `Args[6]="任意数量"`（上限＝候选张数、下限 0）；
    ///  · ✅ 展示 / 其余洗回 —— 已有（`Args[2]="展示"` 公开揭示；检索收尾必洗牌）。
    ///
    /// 消费者：CQ002 本杰明·富兰克林「进场触发：自你牌库顶的四张牌中寻找**任意数量**的法术牌…
    /// 若你的隐秘等级高于敌方玩家，则改为从牌库顶的**八张**牌中寻找」。
    ///
    /// 反向验证（逐条实测转红后恢复，见工单回执）：
    ///  ① 把"先切 N 张再筛"改成"先筛再截断" ⇒ 「第 6 张法术不在候选」红；
    ///  ② `牌库顶:4|8:条件` 忽略条件（恒取前一个数）⇒ 八张那条红；
    ///  ③ 「任意数量」按 1 张处理 ⇒ `SelectMin`/`SelectCount` 断言红；
    ///  ④ 条件求值改读 `target` 而不是 `source` ⇒ 八张那条红（target 恒为 null）。
    /// </summary>
    public class Np41Tests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string EffectId = "CQ002_1_EnterSearchTopDeckSorcery";

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261118 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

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

        private static PlayerCardData Probe(string uid, CardCategory cat, string sub = null)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 1, CategoryFlag = cat,
                Colors = new Array<CardColor> { CardColor.Brown },
                SubCategories = new Array<string>(),
            };
            if (sub != null) t.SubCategories.Add(sub);
            t._effectsInjected = true;
            return t;
        }

        /// <summary>「法术牌」＝事务卡且子类别含法术（与 CQ002② 的事件卡门禁同一口径）。</summary>
        private static PlayerCardData Sorcery(string uid) => Probe(uid, CardCategory.Sorcery, "法术");

        /// <summary>事务卡但**不是**法术牌 ⇒ 即使落在牌库顶也不得进候选。</summary>
        private static PlayerCardData NonSorceryEvent(string uid) => Probe(uid, CardCategory.Sorcery, "诅咒");

        private static CardInstance OnField(GameInitializer game, PlayerCardData tmpl, int playerId, string area)
        {
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.MoveToArea(card, area, playerId);
            EffectEngine.Instance.RegisterPersistent(card);
            return card;
        }

        /// <summary>
        /// 把一串模板按**给定顺序**放到牌库顶（index 0 ＝ 最上面）。
        /// `MoveToDeckTop` 每次都插到 index 0 ⇒ 从后往前放；它内部先 `RemoveFromAllZones`，不会留双份。
        /// </summary>
        private static List<CardInstance> StackDeckTop(GameInitializer game, int playerId,
            params PlayerCardData[] inOrder)
        {
            var made = new List<CardInstance>();
            for (int i = inOrder.Length - 1; i >= 0; i--)
            {
                var c = game.CardManager.CreateCardInstance(inOrder[i], playerId);
                game.ZoneManager.MoveToDeckTop(c, playerId);
                made.Insert(0, c);
            }
            return made;
        }

        private static bool HasUid(List<string> uids, string uid)
        {
            if (uids == null) return false;
            foreach (var u in uids)
                if (string.Equals(u, uid, System.StringComparison.Ordinal)) return true;
            return false;
        }

        private static int HandCount(GameInitializer game, int pid) => game.TurnManager.GetHandOf(pid).Count;

        private static void GiveSecret(GameInitializer game, int pid, int n)
        {
            int net = CouncilMarks.Add(game.ZoneManager, game.CardManager, pid, CouncilMarks.Secret, n);
            Assert.AreEqual(n, net, $"前置：玩家{pid} 应拿到 {n} 个隐秘标志（秘社需已就位）");
        }

        // ==================== ① 形态锁 ====================

        /// <summary>
        /// CQ002① 必须写成「进场触发（可选）＋ 牌库顶 4|8 条件式上限 ＋ 任意数量 ＋ 展示 ＋ 入手」。
        /// 任一处写错这套就红：范围漏掉条件式 ⇒ 恒 4 张；数量漏掉"任意数量" ⇒ 只能拿 1 张；
        /// 附加漏掉"展示" ⇒ 卡文「展示后置于手中」没落地。
        /// </summary>
        public void TestNp41_Cq002进场检索形态()
        {
            var tmpl = LoadCq("CQ002_benjiemingfulankelin");
            Assert.IsNotNull(tmpl, "应能加载 CQ002 模板");
            var e = Find(tmpl, EffectId);
            Assert.IsNotNull(e, "CQ002① 必须已落地（NP41）");
            Assert.AreEqual(EffectTiming.EnterTrigger, e.Timing, "时机＝进场触发");
            Assert.IsFalse(e.Forced, "卡文无「强制触发」⇒ 可选（规则书 §8.3.3 起头四字判据）");
            Assert.AreEqual(1, e.Actions.Count, "只有一条检索动作（洗回由检索收尾承担）");

            var a = e.Actions[0];
            Assert.AreEqual(ActionVerb.Search, a.Verb, "动词＝检索");
            Assert.AreEqual("类别:事务;子类别:法术", a.Args[0], "「法术牌」＝事务卡且子类别含法术");
            Assert.AreEqual("手牌", a.Args[1], "去向＝手中");
            Assert.AreEqual("展示", a.Args[2], "卡文「将这些牌展示后置于你的手中」");
            Assert.AreEqual("牌库顶:4|8:隐秘等级高于敌方玩家", a.Args[3], "条件式上限：不成立 4、成立 8");
            Assert.AreEqual("任意数量", a.Args[6], "「任意数量」＝上限为候选数、下限 0");
        }

        // ==================== ② 条件不成立：只看牌库顶四张 ====================

        /// <summary>
        /// 不满足「隐秘等级高于敌方玩家」⇒ 上限 4。同时锁住**先切后筛**：
        /// 牌库顶 4 张故意排成「法术 / 事务但非法术 / 法术 / 法术」，第 5 张（index 4）也是法术、第 6 张（index 5）同样。
        ///
        /// 夹具为什么长这样（第一版排成"4 张法术连排＋第 6 张法术"时，负例①「先筛全库再截断」**测不出来**）：
        /// 那种排列下"先切后筛"与"先筛后截断 4 张"的候选集合恰好相同（都是前 4 张法术）。
        /// 必须在牌库顶 4 张里留一个**不匹配**的空位，两种实现的候选数才会分叉：
        ///  · 先切后筛   ⇒ 候选 3 张（第 5、6 张在牌库顶 4 张之外）；
        ///  · 先筛后截断 ⇒ 候选 4 张且含第 5 张（全库筛完再截断，空位被后面那张顶上来）。
        /// </summary>
        public void TestNp41_条件不满足时只看牌库顶四张()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var tmpl = LoadCq("CQ002_benjiemingfulankelin");
            var src = OnField(game, tmpl, 1, area);
            int handBefore = HandCount(game, 1);

            var top = StackDeckTop(game, 1,
                Sorcery("T41_s1"), NonSorceryEvent("T41_plain"), Sorcery("T41_s2"), Sorcery("T41_s3"),
                Sorcery("T41_s4"), Sorcery("T41_s5"));       // index 4 / 5 ＝ 牌库顶 4 张之外
            int deckBefore = game.DeckManager.GetPlayer1DeckCount();
            Assert.IsTrue(deckBefore > 6, "前置：牌库里除探针外还有开局牌");

            EffectEngine.Instance.ResolveEffect(Find(tmpl, EffectId), src, null);

            Assert.IsTrue(gw.PendingCount >= 1, "★牌库顺序只有服务端知道 ⇒ 必须真的发问（不是自动拿）");
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "待回包请求不得为空");
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind, "窗类型＝从牌库选牌");
            Assert.AreEqual(0, req.SelectMin, "★「任意数量」⇒ 下限 0（可以一张都不拿）");
            Assert.AreEqual(req.OptionUids.Count, req.SelectCount, "★上限＝候选张数（不是写死的 8 或 int.MaxValue）");
            Assert.AreEqual(3, req.OptionUids.Count,
                "★条件不成立 ⇒ 候选＝牌库顶 4 张里筛出的 3 张法术（先筛后截断会变成 4 张）");
            Assert.IsTrue(HasUid(req.OptionUids, top[0].UID), "★牌库顶第 1 张在候选里");
            Assert.IsTrue(HasUid(req.OptionUids, top[2].UID), "★牌库顶第 3 张在候选里");
            Assert.IsTrue(HasUid(req.OptionUids, top[3].UID), "★牌库顶第 4 张在候选里");
            Assert.IsFalse(HasUid(req.OptionUids, top[1].UID), "★事务但非法术 ⇒ 不在候选");
            Assert.IsFalse(HasUid(req.OptionUids, top[4].UID),
                "★先切后筛：第 5 张法术超出牌库顶 4 张 ⇒ 不得进候选（先筛后截断会把它顶上来）");
            Assert.IsFalse(HasUid(req.OptionUids, top[5].UID),
                "★同上，第 6 张更不该进候选");

            gw.AnswerManyAt(0, top[2].UID);

            Assert.AreEqual(handBefore + 1, HandCount(game, 1), "选了 1 张 ⇒ 手牌 +1");
            Assert.AreEqual(CardZone.Hand, top[2].CurrentZone, "选中的那张应进手牌");
            Assert.IsTrue(game.TurnManager.GetHandOf(1).Contains(top[2]), "手牌里就是它");
            Assert.AreEqual(deckBefore - 1, game.DeckManager.GetPlayer1DeckCount(), "牌库 −1 张");
            Assert.AreEqual(CardZone.Deck, top[0].CurrentZone, "没选中的仍留在牌库（洗过但没被拿走）");
            Assert.AreEqual(CardZone.Deck, top[3].CurrentZone, "同上");
        }

        // ==================== ③ 条件成立：上限改为八张 ====================

        /// <summary>
        /// 满足「隐秘等级高于敌方玩家」⇒ 上限 8，第 6 张那张法术（index 5）就落进候选了。
        /// 与 ② 互为对照：同一条牌库、同一个用例夹具，只有隐秘等级不同 ⇒ 候选集合必须变。
        /// 若条件求值读错了对象（比如读 `target`，这里恒为 null）或干脆忽略条件，这条必红。
        /// </summary>
        public void TestNp41_条件满足时上限改为八张()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var tmpl = LoadCq("CQ002_benjiemingfulankelin");
            var src = OnField(game, tmpl, 1, area);
            GiveSecret(game, 1, 1);           // 本方 1 隐秘、对手 0 ⇒ 等级 1 > 0
            Assert.IsTrue(CouncilMarks.SecretLevelHigher(game.ZoneManager, 1), "前置：隐秘等级确实更高");

            var top = StackDeckTop(game, 1,
                Sorcery("T41_b1"), Sorcery("T41_b2"), Sorcery("T41_b3"), Sorcery("T41_b4"),
                NonSorceryEvent("T41_bplain"), Sorcery("T41_b5"));

            EffectEngine.Instance.ResolveEffect(Find(tmpl, EffectId), src, null);

            Assert.IsTrue(gw.PendingCount >= 1, "★仍需发问");
            var req = gw.PendingRequestAt(0);
            Assert.IsTrue(HasUid(req.OptionUids, top[5].UID),
                "★上限 8 ⇒ 第 6 张法术进候选（上限仍是 4 的话它进不来）");
            Assert.IsFalse(HasUid(req.OptionUids, top[4].UID), "事务但非法术，8 张里也筛不出来");
            Assert.AreEqual(0, req.SelectMin, "下限仍是 0");
        }

        // ==================== ④ 边界：牌库顶没有法术牌 ====================

        /// <summary>
        /// 牌库顶 4 张里一张法术都没有 ⇒ 候选为空 ⇒ **不发问**、不拿牌，但卡文「然后将其余的牌洗回牌库」
        /// 仍然成立（牌库张数不变）。负例价值：若"没候选"被当成"随便拿一张"或"跳过洗牌"都会红。
        /// </summary>
        public void TestNp41_牌库顶没有法术牌则不拿牌()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var tmpl = LoadCq("CQ002_benjiemingfulankelin");
            var src = OnField(game, tmpl, 1, area);
            int handBefore = HandCount(game, 1);

            StackDeckTop(game, 1,
                NonSorceryEvent("T41_c1"), NonSorceryEvent("T41_c2"),
                NonSorceryEvent("T41_c3"), NonSorceryEvent("T41_c4"),
                Sorcery("T41_c5"));                       // 法术在第 5 张，超界
            int deckBefore = game.DeckManager.GetPlayer1DeckCount();

            EffectEngine.Instance.ResolveEffect(Find(tmpl, EffectId), src, null);

            Assert.AreEqual(0, gw.PendingCount, "★没有候选 ⇒ 不该弹窗");
            Assert.AreEqual(handBefore, HandCount(game, 1), "手牌不得变化");
            Assert.AreEqual(deckBefore, game.DeckManager.GetPlayer1DeckCount(), "牌库张数不得变化（只是洗过）");
        }

        // ==================== ⑤ 边界：选 0 张 ====================

        /// <summary>
        /// 「任意数量」含 **0 张**：玩家在多选窗里空确认 ⇒ 一张都不拿，但牌库照常洗（卡文"其余洗回"）。
        /// 负例价值：若把「任意数量」按"至多 N 张但至少 1 张"实现，这条会红。
        /// </summary>
        public void TestNp41_选零张时不拿牌但仍洗牌()
        {
            var game = NewGame();
            var gw = TestGateway.InstallAny(game, new PendingGateway());
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            var tmpl = LoadCq("CQ002_benjiemingfulankelin");
            var src = OnField(game, tmpl, 1, area);
            int handBefore = HandCount(game, 1);

            var top = StackDeckTop(game, 1,
                Sorcery("T41_d1"), Sorcery("T41_d2"), Sorcery("T41_d3"), Sorcery("T41_d4"));
            int deckBefore = game.DeckManager.GetPlayer1DeckCount();

            EffectEngine.Instance.ResolveEffect(Find(tmpl, EffectId), src, null);
            Assert.IsTrue(gw.PendingCount >= 1, "前置：确实发问");
            gw.AnswerManyAt(0);          // 空确认＝一张都不选

            Assert.AreEqual(handBefore, HandCount(game, 1), "★零选 ⇒ 手牌不得变化");
            Assert.AreEqual(deckBefore, game.DeckManager.GetPlayer1DeckCount(), "牌库张数不变（洗过但没少牌）");
            foreach (var c in top)
                Assert.AreEqual(CardZone.Deck, c.CurrentZone, "四张法术都还在牌库里");
        }
    }
}
