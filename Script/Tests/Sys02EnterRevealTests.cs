using System.Collections.Generic;
using System.Linq;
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
    /// 【SYS-02 · B2-1 现身与进入地区（2026-11-26）】按《旧卡新规范接入总方案》批次 2 的
    /// 「SYS-02 扫常规进场、付费现身、效果现身、跨区移动与混乱实际落点」补齐**真实进场链路**的证据。
    ///
    /// <para>**为什么另开一套**：CQ 这批卡的既有用例绝大多数是「结构锁 + 直接 `ResolveEffect`」——
    /// 它们证明了效果**写法**对，但没有一条证明「这张卡**进场那一刻**真的会被收集并结算」。
    /// 结构对而收集不到，玩家看到的就是「卡进场什么都不发生」，而所有既有用例照样全绿。
    /// 本套件因此统一走**真实入口**：`ZoneManager.MoveToArea`（进场）/ `MoveToAttachedZone`（附属进场）/
    /// `TurnManager.RevealCovert`（付费现身），再由 `ResolveStackTop` 把堆叠跑干净。</para>
    ///
    /// <para>**判据**：每条用例至少含一条「若触发没被收集就必然红」的断言（多用 `Pump` 后的产物计数、
    /// 待回包窗口数或秘社标志数），并尽量配一条**负例**（外地区目标不进候选 / 秘社非哨兵不放标志），
    /// 避免「效果写错方向也绿」。</para>
    /// </summary>
    public class Sys02EnterRevealTests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";
        private const string CouncilDir = "res://Cards/Data/CouncilCards/JC/";

        // ==================== 夹具 ====================

        /// <summary>三地区对局（两条以上用例需要「本地 / 外地区」对照，两地区不够用）。</summary>
        private static GameInitializer Game()
        {
            var g = new GameInitializer { DebugSeed = 20261126 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(3);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            return g;
        }

        private static List<string> Areas(GameInitializer g) => g.AreaManager.GetOrderedAreaUids();

        private static PlayerCardData LoadCq(string name) => JzWmFixture.Load("CQ", name);

        private static PlayerCardData Probe(string uid, int cost = 0, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = cost,
                CategoryFlag = CardCategory.Character,
                Defense = 3,
                SubCategories = new Array<string>(),
                Colors = new Array<CardColor> { CardColor.Brown },
            };
            foreach (var s in subs) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        /// <summary>「法术牌」＝事务卡且子类别含法术（与 CQ002② 的事件卡门禁同一口径）。</summary>
        private static PlayerCardData Sorcery(string uid)
        {
            var t = Probe(uid, 1);
            t.CategoryFlag = CardCategory.Sorcery;
            t.SubCategories.Add("法术");
            return t;
        }

        /// <summary>事务卡但**不是**法术牌 ⇒ 即使落在牌库顶也不得进候选。</summary>
        private static PlayerCardData NonSorceryEvent(string uid)
        {
            var t = Probe(uid, 1);
            t.CategoryFlag = CardCategory.Sorcery;
            t.SubCategories.Add("诅咒");
            return t;
        }

        /// <summary>把一串模板按给定顺序放到牌库顶（index 0 ＝ 最上面）。</summary>
        private static List<CardInstance> StackDeckTop(GameInitializer g, int pid, params PlayerCardData[] inOrder)
        {
            var made = new List<CardInstance>();
            for (int i = inOrder.Length - 1; i >= 0; i--)
            {
                var c = g.CardManager.CreateCardInstance(inOrder[i], pid);
                g.ZoneManager.MoveToDeckTop(c, pid);
                made.Insert(0, c);
            }
            return made;
        }

        /// <summary>
        /// 跑到「堆叠空」或「有待回包窗口」为止。
        /// 不能直接用 `JzWmFixture.Settle`：它要求堆叠最终为空，而目标/检索窗会把结算挂在中途。
        /// </summary>
        private static void Pump(GameInitializer g, PendingGateway gw = null, int max = 40)
        {
            for (int i = 0; i < max; i++)
            {
                if (gw != null && gw.PendingCount > 0) return;
                if (g.StackManager.IsEmpty) return;
                JzWmFixture.Invoke(g, "ResolveStackTop");
            }
        }

        private static int Markers(CardInstance c, string name)
            => c?.Counters != null && c.Counters.TryGetValue(name, out int n) ? n : 0;

        private static CardInstance MakeCouncil(GameInitializer g, int pid, string file)
        {
            // ⚠ `StartMatch` 已按卡组自带秘社放过一张 ⇒ 必须先清空：`CouncilMarks.GetCouncil` 取的是
            // **先放的那张**，不清就会把断言打在另一张实例上（P3RevealCostTests 同款坑）。
            g.ZoneManager.ClearCouncilZone(pid);
            var tmpl = Godot.ResourceLoader.Load<CouncilCardData>(CouncilDir + file + ".tres");
            Assert.IsNotNull(tmpl, "应能加载秘社 " + file);
            var inst = g.CardManager.CreateCardInstance(tmpl, pid);
            g.ZoneManager.MoveToCouncil(inst, pid);
            return inst;
        }

        /// <summary>把一张附属按真实落点放进秘社附属区（`MoveToAttachedZone` 是附属进场的唯一出口）。</summary>
        private static CardInstance AttachTo(GameInitializer g, PlayerCardData tmpl, int pid, CardInstance host,
            string areaDetail)
        {
            var inst = g.CardManager.CreateCardInstance(tmpl, pid);
            inst.IsAttached = true;
            inst.AttachedTo = host;
            host.AttachedCards.Add(inst);
            g.ZoneManager.MoveToAttachedZone(inst, areaDetail, pid);
            return inst;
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

        private static bool HasUid(IList<string> uids, string uid)
        {
            if (uids == null) return false;
            foreach (var u in uids)
                if (string.Equals(u, uid, System.StringComparison.Ordinal)) return true;
            return false;
        }

        // ==================== ① CQ002 真实进场 → 牌库顶检索 ====================

        /// <summary>
        /// CQ002「进场触发：自你牌库顶的四张牌中寻找任意数量的法术牌…」。
        ///
        /// **这条证明的是「进场那一刻真的被收集」**：既有 NP41 五条用例全部手工 `ResolveEffect`，
        /// 若进场触发根本没进堆叠，它们照样全绿。这里只看两件事——进场后必须出现
        /// `SelectDeckCard` 窗，且候选只含牌库顶 4 张里的法术。
        /// </summary>
        [Scenario("SCN-CQ002-ENTER-REAL-SEARCH")]
        public void TestCQ002_真实进场触发牌库顶检索()
        {
            var g = Game();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var areas = Areas(g);

            var top = StackDeckTop(g, 1,
                Sorcery("T_b21_s1"), NonSorceryEvent("T_b21_n1"), Sorcery("T_b21_s2"), Sorcery("T_b21_s3"),
                Sorcery("T_b21_s4"));   // index 4 ＝ 牌库顶 4 张之外

            var src = g.CardManager.CreateCardInstance(LoadCq("CQ002_benjiemingfulankelin"), 1);
            g.ZoneManager.MoveToArea(src, areas[0], 1);
            Pump(g, gw);

            Assert.IsTrue(gw.PendingCount >= 1,
                "★进场触发必须真的进堆叠并结算（否则结构再对，玩家看到的也是「进场无反应」）");
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "待回包请求不得为空");
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind, "窗类型＝从牌库选牌");
            Assert.AreEqual(0, req.SelectMin, "「任意数量」⇒ 下限 0");
            Assert.IsTrue(HasUid(req.OptionUids, top[0].UID), "牌库顶第 1 张法术在候选");
            Assert.IsFalse(HasUid(req.OptionUids, top[1].UID), "事务但非法术 ⇒ 不在候选");
            Assert.IsFalse(HasUid(req.OptionUids, top[4].UID), "牌库顶 4 张之外不是候选（未进隐秘高等级分支）");

            int handBefore = g.TurnManager.GetHandOf(1).Count;
            gw.AnswerManyAt(0, top[2].UID);
            Pump(g, gw);
            Assert.AreEqual(handBefore + 1, g.TurnManager.GetHandOf(1).Count, "选中的那张进手牌");
            Assert.AreEqual(CardZone.Hand, top[2].CurrentZone, "去向＝手中");
        }

        // ==================== ② CQ011 真实进场 → 本地区生成邪教徒 ====================

        /// <summary>
        /// CQ011「进场触发：在本地区生成一个邪教徒角色指示物」。
        ///
        /// 落点判据用**非第一个地区**：卡放在 areas[1]，指标物必须落在 areas[1] 且 areas[0] 一个都没有。
        /// 若实现把「本地区」写成固定取 `Areas[0]` 或取了上下文参数，这条立刻红（既有用例把卡放在
        /// areas[0]，两种错法都能蒙对）。
        /// </summary>
        [Scenario("SCN-CQ011-ENTER-REAL-TOKEN")]
        public void TestCQ011_真实进场在本地区生成邪教徒()
        {
            var g = Game();
            var areas = Areas(g);

            JzWmFixture.Field(g, LoadCq("CQ011_baoluanshandongzhe"), 1, 1);
            Pump(g);

            var local = g.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, areas[1])
                .FindAll(c => c != null && c.PlayerTemplate?.UID == "TK008_xiejiaotu");
            Assert.AreEqual(1, local.Count, "★进场触发必须真的生成指示物");
            Assert.AreEqual(1, local[0].ControllerId, "指示物由本方操控");
            Assert.IsTrue((local[0].EffectiveCategoryFlag & CardCategory.Character) != 0,
                "邪教徒是指示物**角色**⇒ 参与对抗");

            var other = g.ZoneManager.GetZoneCards(CardZone.AreaZone, 0, areas[0])
                .FindAll(c => c != null && c.PlayerTemplate?.UID == "TK008_xiejiaotu");
            Assert.AreEqual(0, other.Count, "★「本地区」＝进场地区，不得落到别的地区");
        }

        // ==================== ③ CQ016 真实进场 → 本地区目标放锁定标志 ====================

        /// <summary>
        /// CQ016「公开　进场触发：在本地区的目标角色上放置一个锁定标志」。
        ///
        /// 负例价值：外地区角色**不得**进候选。若 `IsLocalZone` 被漏掉，候选会横扫全场，
        /// 而「结构锁」类用例（只读 `TargetSpec`）看不出这个差别。
        /// </summary>
        [Scenario("SCN-CQ016-ENTER-REAL-LOCK")]
        public void TestCQ016_真实进场向本地区目标放锁定()
        {
            var g = Game();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var areas = Areas(g);

            var local = JzWmFixture.Field(g, Probe("T_b21_local"), 1, 0);
            var far = JzWmFixture.Field(g, Probe("T_b21_far"), 1, 2);

            JzWmFixture.Field(g, LoadCq("CQ016_qianxianshiguan"), 1, 0);
            Pump(g, gw);

            Assert.IsTrue(gw.PendingCount >= 1, "★进场触发必须真的问目标");
            var req = gw.PendingRequestAt(0);
            Assert.IsNotNull(req, "待回包请求不得为空");
            Assert.AreEqual(ChoiceRequest.Kind.SelectTarget, req.RequestKind, "窗类型＝选目标（ChoiceSpecs 按此登记）");
            Assert.IsTrue(HasUid(req.OptionUids, local.UID), "同地区角色是合法目标");
            Assert.IsFalse(HasUid(req.OptionUids, far.UID), "★外地区角色不是「本地区的目标角色」");

            gw.AnswerAt(0, local.UID);
            Pump(g, gw);
            Assert.AreEqual(1, Markers(local, "锁定标志"), "选中的角色上必须真的多一个锁定标志");
            Assert.AreEqual(0, Markers(far, "锁定标志"), "外地区角色上不得出现标志");
        }

        // ==================== ④ CQ019 真实附属进场 → 哨兵秘社放充能标志 ====================

        /// <summary>
        /// CQ019「结附于本方秘社　进场触发：若本方秘社为哨兵，在达摩克里斯之剑上放置一个充能标志」。
        ///
        /// 走 `MoveToAttachedZone`（附属进场的唯一出口）。两条用例共用一份夹具，唯一差别是秘社卡名
        /// （哨兵 / 帷幕守望）⇒ 「秘社是」谓词若比对错了字段（比如比对组织名），正例必红。
        /// </summary>
        [Scenario("SCN-CQ019-ENTER-REAL-CHARGE")]
        public void TestCQ019_哨兵秘社下真实进场放充能()
        {
            var g = Game();
            var council = MakeCouncil(g, 1, "MSJC014_shaobing");
            var sword = AttachTo(g, LoadCq("CQ019_damokelisizhijian"), 1, council, "");
            Pump(g);
            Assert.AreEqual(1, Markers(sword, "充能标志"), "★哨兵秘社 ⇒ 进场触发必须真的放一个充能标志");
        }

        [Scenario("SCN-CQ019-ENTER-REAL-CHARGE-NEG")]
        public void TestCQ019_非哨兵秘社不放充能()
        {
            var g = Game();
            var council = MakeCouncil(g, 1, "MSJC001_weimushouwang");
            var sword = AttachTo(g, LoadCq("CQ019_damokelisizhijian"), 1, council, "");
            Pump(g);
            Assert.AreEqual(0, Markers(sword, "充能标志"), "秘社不是哨兵 ⇒ 一个都不放（条件必须真判）");
        }

        // ==================== ⑤ CQ025 真实进场 → 隐秘对抗 ====================

        /// <summary>
        /// CQ025「进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的诅咒牌获得+2」。
        ///
        /// 对抗是同步结算的，判据用**牌库顶顺序翻转**（步骤①取顶张进手、展示后回底 ⇒ `[A,B] → [B,A]`），
        /// 再加「胜者秘社 +1 隐秘」——只验其中一条都可能被「对抗压根没跑」蒙过去。
        /// </summary>
        [Scenario("SCN-CQ025-ENTER-REAL-DUEL")]
        public void TestCQ025_真实进场发起隐秘对抗()
        {
            var g = Game();
            ClearHandsAndDecks(g);
            // P1 展示分 9 vs P2 展示分 1 ⇒ P1 必胜（同分是平手、不放标志，会把「对抗没跑」与「打平」混为一谈）
            // 注意 `StackDeckTop` 的第 1 个参数就是**牌库顶**（内部从后往前插）。
            var top1 = StackDeckTop(g, 1, Probe("T_b21_d1_top", 9), Probe("T_b21_d1_low", 1))[0];
            var deck1Before = g.TurnManager.GetDeckOf(1);
            Assert.IsTrue(ReferenceEquals(top1, deck1Before[0]), "前置：P1 牌库顶是高分牌");
            StackDeckTop(g, 2, Probe("T_b21_d2_top", 1), Probe("T_b21_d2_low", 1));

            JzWmFixture.Field(g, LoadCq("CQ025_changhu"), 1, 0);
            Pump(g);

            var deck1 = g.TurnManager.GetDeckOf(1);
            // 取顶张进手 → 牌库只剩 [low]；展示完回**牌库底** ⇒ [low, top]。顺序翻转即证明步骤①真的跑了。
            Assert.IsTrue(ReferenceEquals(deck1Before[1], deck1[0]) && ReferenceEquals(top1, deck1[1]),
                "★牌库顺序被翻转 ⇒ 对抗步骤①真的跑了（不是「触发没收集」）");
            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret),
                "★P1 展示分更高 ⇒ 胜者秘社放 1 个【隐秘】");
            Assert.AreEqual(0, g.EffectEngine.ConsumeNextSecretDuelBonusForTest(1, null),
                "本次展示加成不会留到下一次对抗");
        }

        // ==================== ⑥ CQ032 / CQ037：真实进场 → 隐秘对抗（同族对照） ====================

        /// <summary>
        /// CQ032「传闻　进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的梦魇牌获得+2」。
        /// 与 CQ025/CQ037 一样将加值写在本次 `SecretDuel` 动作参数里；
        /// 三条用例各自独立证明「进场真的被收集」，避免把同族卡片的证据互相顶替。
        /// </summary>
        [Scenario("SCN-CQ032-ENTER-REAL-DUEL")]
        public void TestCQ032_真实进场发起隐秘对抗()
            => AssertDuelOnRealEntry("CQ032_xunyoudeligelaituo", "T_b21_32");

        /// <summary>
        /// CQ037「【隐秘】领袖　【隐秘】传闻　进场触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的牌获得+4」。
        /// 注意它是**领袖**：进场会额外触发领袖唯一性裁决，本用例顺带证明这条规则钩子不会吞掉进场触发
        /// （`MoveToArea` 里规则裁决与触发收集同批，谁先谁后是既有约束）。
        /// </summary>
        [Scenario("SCN-CQ037-ENTER-REAL-DUEL")]
        public void TestCQ037_真实进场发起隐秘对抗()
            => AssertDuelOnRealEntry("CQ037_nigulasileimeidashi", "T_b21_37");

        // ==================== ⑦ CQ009 / CQ034：真实**付费现身** → 隐秘对抗 ====================

        /// <summary>
        /// CQ009「现身触发：进行一次隐秘对抗。本次隐秘对抗中你所展示的吸血鬼、法师或魔宠牌获得+3」。
        /// 走 `TurnManager.RevealCovert`（付费翻面的唯一入口）——`UncoverTrigger` 与 `EnterTrigger` 是
        /// 两条不同的收集通道，进场用例绿了**不能**推出现身也通。
        /// </summary>
        [Scenario("SCN-CQ009-UNCOVER-REAL-DUEL")]
        public void TestCQ009_真实现身发起隐秘对抗()
            => AssertDuelOnRealReveal("CQ009_yiliannafulangsuowa", "T_b21_09", cost: 6);

        /// <summary>CQ034「非资产　【隐秘】传闻　现身触发：…你所展示的牌获得+2」。</summary>
        [Scenario("SCN-CQ034-UNCOVER-REAL-DUEL")]
        public void TestCQ034_真实现身发起隐秘对抗()
            => AssertDuelOnRealReveal("CQ034_lingnenghaitunjisen", "T_b21_34", cost: 3);

        // ==================== 公用：真实进场 / 真实现身 → 对抗真的结算 ====================

        /// <summary>
        /// 真实进场（`MoveToArea`）后断言：对抗步骤①真的跑了（牌库顺序翻转）＋ P1 以 9:1 获胜拿到【隐秘】。
        /// 两条缺一不可：「翻转」证明对抗进入结算，「隐秘 +1」证明胜负真的落到了秘社。
        /// </summary>
        private static void AssertDuelOnRealEntry(string uid, string tag)
        {
            var g = Game();
            ClearHandsAndDecks(g);
            var top1 = StackDeckTop(g, 1, Probe(tag + "_top", 9), Probe(tag + "_low", 1))[0];
            var deck1Before = g.TurnManager.GetDeckOf(1);
            StackDeckTop(g, 2, Probe(tag + "_d2top", 1), Probe(tag + "_d2low", 1));

            JzWmFixture.Field(g, LoadCq(uid), 1, 0);
            Pump(g);

            AssertDuelOutcome(g, uid, top1, deck1Before);
        }

        /// <summary>
        /// 真实现身（`RevealCovert`）后断言同上。现身要付**印刷费用**，故先按 `cost` 给足本方资产。
        /// </summary>
        private static void AssertDuelOnRealReveal(string uid, string tag, int cost)
        {
            var g = Game();
            // 现身要**同时**过硬性忠诚与费用：CQ009 带 `Color=6 忠诚 1`，只给灰资产会卡在忠诚门禁上。
            GiveAssets(g, 1, cost + 2, (CardColor)6);
            GiveAssets(g, 1, cost + 2, CardColor.Brown);
            ClearHandsAndDecks(g);
            var top1 = StackDeckTop(g, 1, Probe(tag + "_top", 9), Probe(tag + "_low", 1))[0];
            var deck1Before = g.TurnManager.GetDeckOf(1);
            StackDeckTop(g, 2, Probe(tag + "_d2top", 1), Probe(tag + "_d2low", 1));

            var covert = g.CardManager.CreateCardInstance(LoadCq(uid), 1);
            g.ZoneManager.MoveToArea(covert, Areas(g)[0], 1);
            covert.SetCovert(true);
            g.TurnManager.PriorityPlayerId = 1;

            Assert.IsTrue(g.TurnManager.RevealCovert(1, covert.UID), "前置：付费现身应被接受");
            Assert.IsFalse(covert.IsCovert, "前置：现身即翻面朝上");
            Pump(g);

            AssertDuelOutcome(g, uid, top1, deck1Before);
        }

        private static void AssertDuelOutcome(GameInitializer g, string uid, CardInstance top1,
            List<CardInstance> deck1Before)
        {
            var deck1 = g.TurnManager.GetDeckOf(1);
            Assert.IsTrue(deck1Before.Count == 2 && deck1.Count == 2,
                uid + "：前置：牌库只剩这两张探针（否则顺序断言没有判别力）");
            Assert.IsTrue(ReferenceEquals(deck1Before[1], deck1[0]) && ReferenceEquals(top1, deck1[1]),
                uid + "：★牌库顺序被翻转 ⇒ 对抗步骤①真的跑了（触发没被收集时会原样不动）");
            Assert.AreEqual(1, CouncilMarks.CountFor(g.ZoneManager, 1, CouncilMarks.Secret),
                uid + "：★9:1 获胜 ⇒ 本方秘社必须真的拿到 1 个【隐秘】");
            Assert.AreEqual(0, g.EffectEngine.ConsumeNextSecretDuelBonusForTest(1, null),
                uid + "：本次展示加成不会留到下一次对抗");
        }

        private static void GiveAssets(GameInitializer g, int pid, int n, CardColor color)
        {
            for (int i = 0; i < n; i++)
            {
                var t = Probe($"T_b21_asset_{pid}_{i}");
                t.CategoryFlag = CardCategory.Attachment;
                t.SubCategories.Clear();
                t.Colors = new Array<CardColor> { color };
                var asset = g.CardManager.CreateCardInstance(t, pid);
                g.ZoneManager.MoveToAsset(asset, pid);
            }
        }

        // ==================== ⑧ JZ 批：同一条判据，走各自不同的真实入口 ====================

        /// <summary>
        /// JZ002 相位专家「进场触发：从你的牌库中寻找一张**空间法术**牌，将该牌封印在西姆斯教授上，然后洗牌」。
        /// 检索类进场：判据＝进场后必须挂起在「从牌库选牌」窗上，且候选只含「空间 ＋ 法术」两张子类别同时成立的牌。
        /// </summary>
        [Scenario("SCN-JZ002-ENTER-REAL-SEARCH")]
        public void TestJZ002_真实进场检索空间法术并封印自身()
        {
            var g = Game();
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var hit = Probe("T_b21_jz002_hit", 1, "空间", "法术");
            var halfSpace = Probe("T_b21_jz002_half1", 1, "空间");
            var halfSpell = Probe("T_b21_jz002_half2", 1, "法术");
            var hi = StackDeckTop(g, 1, hit, halfSpace, halfSpell);

            var src = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ002_ximusijiaoshou"), 1, 0);
            Pump(g, gw);

            Assert.IsTrue(gw.PendingCount >= 1, "★进场触发必须真的问牌（否则卡进场什么都不发生）");
            var req = gw.PendingRequestAt(0);
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, req.RequestKind, "窗类型＝从牌库选牌");
            Assert.IsTrue(HasUid(req.OptionUids, hi[0].UID), "「空间＋法术」两个子类别都成立的牌在候选");
            Assert.IsFalse(HasUid(req.OptionUids, hi[1].UID), "只有「空间」不算空间法术");
            Assert.IsFalse(HasUid(req.OptionUids, hi[2].UID), "只有「法术」不算空间法术");

            gw.AnswerAt(0, hi[0].UID);
            Pump(g, gw);
            Assert.AreEqual(CardZone.SealedZone, hi[0].CurrentZone, "找出来的牌被封印");
            Assert.IsTrue(ReferenceEquals(src, hi[0].SealedBy),
                "★封印宿主＝西姆斯教授自己（不是随便找一张）");
        }

        /// <summary>
        /// JZ024 卡迪纳追迹人「现身触发：若有敌方玩家的手牌数量少于或等于三张，则该玩家牺牲一个本地区的角色」。
        /// 判据用**真实现身**（`RevealCovert`）驱动：这条能力挂在 `UncoverTrigger`，普通进场不会收集。
        /// 两条对照只差对手手牌数（3 / 4）⇒ 条件必须真判。
        /// </summary>
        [Scenario("SCN-JZ024-UNCOVER-REAL-SACRIFICE")]
        public void TestJZ024_真实现身按对手手牌数强制牺牲()
        {
            var g = Game();
            // JZ024 带 `Color=6 忠诚 1`：只给灰资产会卡在忠诚门禁上（与 CQ009 同款）
            GiveAssets(g, 1, 6, (CardColor)6);
            GiveAssets(g, 1, 6, CardColor.Brown);
            var victim = JzWmFixture.Field(g, Probe("T_b21_jz024_victim"), 2, 0);
            TrimHandTo(g, 2, 3);
            Assert.AreEqual(3, g.CardManager.GetHandCardsByOwner(2).Count, "前置：对手手牌正好 3 张（条件成立）");

            var tracer = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ024_kadinazhuijiren"), 1, 0);
            tracer.SetCovert(true);
            g.TurnManager.PriorityPlayerId = 1;
            // 暗藏者现身要付印刷费用，但 `SetCovert` 之后本卡仍在争夺区 ⇒ 走真实现身入口
            Assert.IsTrue(g.TurnManager.RevealCovert(1, tracer.UID), "前置：付费现身应被接受");
            Pump(g);

            Assert.AreEqual(CardZone.Graveyard, victim.CurrentZone,
                "★手牌 ≤3 ⇒ 对手必须牺牲其本地区角色（触发没收集就会原样留场）");
        }

        [Scenario("SCN-JZ024-UNCOVER-REAL-SACRIFICE-NEG")]
        public void TestJZ024_对手手牌四张时不牺牲()
        {
            var g = Game();
            GiveAssets(g, 1, 6, (CardColor)6);
            GiveAssets(g, 1, 6, CardColor.Brown);
            var victim = JzWmFixture.Field(g, Probe("T_b21_jz024_victim2"), 2, 0);
            TrimHandTo(g, 2, 4);
            Assert.AreEqual(4, g.CardManager.GetHandCardsByOwner(2).Count, "前置：对手手牌 4 张（条件不成立）");

            var tracer = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ024_kadinazhuijiren"), 1, 0);
            tracer.SetCovert(true);
            g.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(g.TurnManager.RevealCovert(1, tracer.UID), "前置：付费现身应被接受");
            Pump(g);

            Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone, "手牌 4 张 ⇒ 一个都不牺牲（条件必须真判）");
        }

        [Scenario("SCN-JZ022-ENTER-RESOLUTION-HAND-THRESHOLD")]
        public void TestJZ022_进场入栈后检查原触发席对手手牌()
            => AssertHandThresholdAtSettlement(uncover: false);

        [Scenario("SCN-JZ024-UNCOVER-RESOLUTION-HAND-THRESHOLD")]
        public void TestJZ024_现身入栈后检查原触发席对手手牌()
            => AssertHandThresholdAtSettlement(uncover: true);

        private static void AssertHandThresholdAtSettlement(bool uncover)
        {
            foreach (int initialHand in new[] { 3, 4 })
            {
                var game = Game();
                TrimHandTo(game, 2, initialHand);
                Assert.AreEqual(initialHand, game.CardManager.GetHandCardsByOwner(2).Count);
                string area = Areas(game)[0];
                var victim = JzWmFixture.Field(game, Probe("hand-threshold-victim"), 2);
                var template = JzWmFixture.Load("JZ", uncover
                    ? "JZ024_kadinazhuijiren" : "JZ022_anyeyoulvezhe");
                var source = JzWmFixture.Field(game, template);
                if (uncover)
                {
                    Assert.IsTrue(game.StackManager.IsEmpty, "普通正面进场不收集该现身触发");
                    GiveAssets(game, 1, 6, (CardColor)6);
                    GiveAssets(game, 1, 6, CardColor.Brown);
                    source.SetCovert(true);
                    game.TurnManager.PriorityPlayerId = 1;
                    Assert.IsTrue(game.TurnManager.RevealCovert(1, source.UID));
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                }
                BtFixture.AssertStacked(game, source);

                if (initialHand == 3) game.TurnManager.DrawCardsForPlayer(2, 1);
                else TrimHandTo(game, 2, 3);
                bool succeeds = initialHand == 4;
                Assert.AreEqual(succeeds ? 3 : 4, game.CardManager.GetHandCardsByOwner(2).Count);
                Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone, "响应期间尚未牺牲");
                int originalMarks = game.AreaManager.GetPowerMark(area, 1);
                game.ZoneManager.MoveToArea(source, Areas(game)[1], 2);
                Assert.AreEqual(2, source.EffectiveControllerId, "来源入栈后转至对手的另一地区");
                Pump(game);

                if (uncover)
                    Assert.AreEqual(succeeds ? CardZone.Graveyard : CardZone.AreaZone, victim.CurrentZone);
                else
                    Assert.AreEqual(originalMarks + (succeeds ? 1 : 0), game.AreaManager.GetPowerMark(area, 1));
            }
        }

        /// <summary>
        /// JZ025 卡迪纳猎杀者「进场触发：目标玩家随机选择一张手牌，将该牌封印在卡迪纳猎杀者上」。
        /// 判据＝进场后先问「目标玩家」，回包后该玩家手牌 −1 且该卡上多一张封印。
        /// </summary>
        [Scenario("SCN-JZ025-ENTER-REAL-SEAL")]
        public void TestJZ025_真实进场随机封印目标玩家手牌()
        {
            var g = Game();
            // `SelectPlayer` 在 PendingGateway 里**默认自动答首个候选**（与取牌类不同）⇒ 必须显式挂起，
            // 否则「问目标玩家」这一步根本观察不到，用例也就验不到它真的问过。
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendPlayer = true });
            int hand2Before = g.CardManager.GetHandCardsByOwner(2).Count;
            Assert.IsTrue(hand2Before >= 1, "前置：对手手上至少一张");

            var src = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ025_kadinalieshazhe"), 1, 0);
            Pump(g, gw);

            Assert.IsTrue(gw.PendingCount >= 1, "★进场触发必须真的问目标玩家");
            Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, gw.PendingRequestAt(0).RequestKind,
                "窗类型＝选玩家（卡文「目标玩家」）");
            gw.AnswerPlayerAt(0, 2);
            Pump(g, gw);

            Assert.AreEqual(hand2Before - 1, g.CardManager.GetHandCardsByOwner(2).Count,
                "★被指定的玩家手牌 −1（随机那一张已离开手牌）");
            Assert.AreEqual(1, src.SealedCards?.Count ?? 0,
                "★封在该角色上（「封印在卡迪纳猎杀者上」）");
        }

        [Scenario("SCN-JZ025-ENTER-SEAL-HOST-LOST")]
        public void TestJZ025_封印宿主入栈后离场则保留目标玩家手牌()
        {
            var g = Game();
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendPlayer = true });
            var targetHand = g.CardManager.GetHandCardsByOwner(2).ToArray();
            Assert.IsTrue(targetHand.Length > 0, "前置：目标玩家至少有一张手牌");

            var src = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ025_kadinalieshazhe"), 1, 0);
            Pump(g, gw);
            Assert.IsTrue(gw.PendingCount > 0, "进场后先选目标玩家");
            Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, gw.PendingRequestAt(0).RequestKind);
            gw.AnswerPlayerAt(0, 2);
            Assert.IsFalse(g.StackManager.IsEmpty, "来源离场之前触发已入栈");

            g.ZoneManager.MoveToGraveyard(src, 1);
            Pump(g, gw);

            Assert.AreEqual(CardZone.Graveyard, src.CurrentZone);
            Assert.AreEqual(0, src.SealedCards?.Count ?? 0, "墓地中的来源不能成为这次封印的宿主");
            Assert.IsTrue(targetHand.All(card => card.CurrentZone == CardZone.Hand),
                "封印的宿主已失效，目标玩家保留全部手牌");
            Assert.IsTrue(g.StackManager.IsEmpty, "失效的能力完成清理");
        }

        /// <summary>
        /// JZ041 衰败之环「结附于目标角色　进场触发：预测2」。
        /// 附属进场的唯一出口是 `MoveToAttachedZone`；判据＝进场后必须挂起在「预测」窗上（预测 2 张）。
        /// </summary>
        [Scenario("SCN-JZ041-ENTER-REAL-PREDICT")]
        public void TestJZ041_真实结附进场触发预测二()
        {
            var g = Game();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var host = JzWmFixture.Field(g, Probe("T_b21_jz041_host", 0), 1, 0);

            AttachTo(g, JzWmFixture.Load("JZ", "JZ041_shuaibaizhihuan"), 1, host, Areas(g)[0]);
            Pump(g, gw);

            Assert.IsTrue(gw.PendingCount >= 1, "★进场触发必须真的开预测窗");
            Assert.AreEqual(ChoiceRequest.Kind.Prediction, gw.PendingRequestAt(0).RequestKind,
                "窗类型＝预测（不是检索、不是选目标）");
            Assert.AreEqual(2, gw.PendingRequestAt(0).Amount, "预测张数＝2（`Prediction` 请求把 X 放在 `Amount`）");
        }

        /// <summary>
        /// JZ043 武装市民「公开　只能打出在城市地区　进场触发：在本地区的目标角色上放置一个锁定标志。
        /// 若该角色上已有锁定标志，则改为对其造成1点伤害」。
        ///
        /// 判据＝真进场后问目标、回包后走**分支**：干净目标 +1 个锁定标志；已有标志的目标改为 +1 伤害。
        /// 这条同时钉住「分支在取目标之后求值」（收集阶段不得按目标状态过滤，否则已带标志的候选会被漏掉）。
        /// </summary>
        [Scenario("SCN-JZ043-ENTER-REAL-BRANCH")]
        public void TestJZ043_真实进场取目标后按标志分支()
        {
            var g = Game();
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            var clean = JzWmFixture.Field(g, Probe("T_b21_jz043_clean", 0), 2, 0);
            var marked = JzWmFixture.Field(g, Probe("T_b21_jz043_marked", 0), 2, 0);
            marked.AddCounter("锁定标志", 1);

            // 一次进场只问一次目标 ⇒ 两个分支各用一张真实的 JZ043 进场驱动。
            JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ043_wuzhuangshimin"), 1, 0);
            Pump(g, gw);

            Assert.IsTrue(gw.PendingCount >= 1, "★进场触发必须真的问目标");
            var req = gw.PendingRequestAt(0);
            Assert.IsTrue(HasUid(req.OptionUids, clean.UID), "干净角色是合法目标");
            Assert.IsTrue(HasUid(req.OptionUids, marked.UID),
                "★已带标志的角色**同样**在候选（分支在选完之后才判，收集阶段不得过滤）");

            gw.AnswerAt(0, clean.UID);
            Pump(g, gw);
            Assert.AreEqual(1, Markers(clean, "锁定标志"), "干净目标 ⇒ 放一个锁定标志");
            Assert.AreEqual(0, clean.Damage, "放标志分支不造成伤害");

            JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ043_wuzhuangshimin"), 1, 0);
            Pump(g, gw);
            Assert.IsTrue(gw.PendingCount >= 1, "★第二张进场同样必须问目标");
            gw.AnswerAt(0, marked.UID);
            Pump(g, gw);
            Assert.AreEqual(1, Markers(marked, "锁定标志"), "已有标志 ⇒ 不再增加");
            Assert.AreEqual(1, marked.Damage, "已有标志 ⇒ 改为造成 1 点伤害");
        }

        /// <summary>
        /// JZ049 蹒跚行尸「迟缓　进场触发：将目标玩家牌库顶的两张牌置于其墓地」。
        /// 判据＝真进场后问玩家、回包后该玩家牌库 −2、墓地 +2。
        /// </summary>
        [Scenario("SCN-JZ049-ENTER-REAL-MILL")]
        public void TestJZ049_真实进场磨目标玩家两张()
        {
            var g = Game();
            var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendPlayer = true });
            int deck2Before = g.TurnManager.GetDeckOf(2).Count;
            int grave2Before = g.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count;
            Assert.IsTrue(deck2Before >= 2, "前置：对手牌库至少两张");

            JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ049_panshanxingshi"), 1, 0);
            Pump(g, gw);

            Assert.IsTrue(gw.PendingCount >= 1, "★进场触发必须真的问目标玩家");
            Assert.AreEqual(ChoiceRequest.Kind.SelectPlayer, gw.PendingRequestAt(0).RequestKind,
                "窗类型＝选玩家");
            gw.AnswerPlayerAt(0, 2);
            Pump(g, gw);

            Assert.AreEqual(deck2Before - 2, g.TurnManager.GetDeckOf(2).Count, "★牌库顶两张被拿走");
            Assert.AreEqual(grave2Before + 2, g.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count,
                "★且落在**该玩家**的墓地（不是发动者墓地）");
        }

        /// <summary>
        /// JZ053 死灵术士「进场触发：将你墓地中的目标【死】角色牌置于你的手中」。
        /// 判据＝真进场后挂起在选牌窗、候选只含本方墓地的【死】角色，回包后该牌回手。
        /// </summary>
        [Scenario("SCN-JZ053-ENTER-REAL-RECUR")]
        public void TestJZ053_真实进场从墓地取回死角色()
        {
            var g = Game();
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            // 「【死】」是**魔法领域**死亡（`MagicDomain.Death`），不是子类别 —— 写错筛选就静默收集不到。
            var dead = Probe("T_b21_jz053_dead", 1);
            dead.MagicDomains = new Array<MagicDomain> { MagicDomain.Death };
            var alive = Probe("T_b21_jz053_alive", 1, "人类");
            var deadInst = g.CardManager.CreateCardInstance(dead, 1);
            g.ZoneManager.MoveToGraveyard(deadInst, 1);
            var aliveInst = g.CardManager.CreateCardInstance(alive, 1);
            g.ZoneManager.MoveToGraveyard(aliveInst, 1);

            JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ053_shiwushulamizi"), 1, 0);
            Pump(g, gw);

            Assert.IsTrue(gw.PendingCount >= 1, "★进场触发必须真的问墓地里哪一张");
            var req = gw.PendingRequestAt(0);
            Assert.IsTrue(HasUid(req.OptionUids, deadInst.UID), "【死】角色牌在候选");
            Assert.IsFalse(HasUid(req.OptionUids, aliveInst.UID), "非【死】角色不在候选");

            gw.AnswerAt(0, deadInst.UID);
            Pump(g, gw);
            Assert.AreEqual(CardZone.Hand, deadInst.CurrentZone, "★选中的牌回到手中");
            Assert.AreEqual(CardZone.Graveyard, aliveInst.CurrentZone, "没选的那张仍留在墓地");
        }

        /// <summary>
        /// JZ062 幻境之茧「不能移动　进场触发：从你的牌库中寻找一张印刷费用 ≤3 的非人类【紫】角色牌，
        /// 将该牌封印在幻境之茧上，然后洗牌」。
        /// 负例：费用 4 的超标、人类、非紫——三类各自都不能进候选。
        /// </summary>
        [Scenario("SCN-JZ062-ENTER-REAL-SEARCH")]
        public void TestJZ062_真实进场检索紫非人类封印自身()
        {
            var g = Game();
            var gw = TestGateway.InstallAny(g, new PendingGateway());

            var hit = Probe("T_b21_jz062_hit", 2);
            hit.Colors = new Array<CardColor> { CardColor.Purple };
            var tooCostly = Probe("T_b21_jz062_cost", 4);
            tooCostly.Colors = new Array<CardColor> { CardColor.Purple };
            var human = Probe("T_b21_jz062_human", 2, "人类");
            human.Colors = new Array<CardColor> { CardColor.Purple };
            var wrongColor = Probe("T_b21_jz062_gray", 2);
            wrongColor.Colors = new Array<CardColor> { CardColor.Gray };
            var hi = StackDeckTop(g, 1, hit, tooCostly, human, wrongColor);

            var src = JzWmFixture.Field(g, JzWmFixture.Load("JZ", "JZ062_huanjingzhijian"), 1, 0);
            Pump(g, gw);

            Assert.IsTrue(gw.PendingCount >= 1, "★进场触发必须真的问牌");
            var req = gw.PendingRequestAt(0);
            Assert.IsTrue(HasUid(req.OptionUids, hi[0].UID), "≤3 费 / 非人类 / 紫 / 角色 ⇒ 在候选");
            Assert.IsFalse(HasUid(req.OptionUids, hi[1].UID), "费用 4 超标不在候选");
            Assert.IsFalse(HasUid(req.OptionUids, hi[2].UID), "人类不在候选");
            Assert.IsFalse(HasUid(req.OptionUids, hi[3].UID), "非紫不在候选");

            gw.AnswerAt(0, hi[0].UID);
            Pump(g, gw);
            Assert.AreEqual(CardZone.SealedZone, hi[0].CurrentZone, "找出来的牌被封印");
            Assert.IsTrue(ReferenceEquals(src, hi[0].SealedBy), "★封印宿主＝幻境之茧自己");
        }

        // ==================== ⑨ XG 批 ====================

        /// <summary>
        /// XG011 阴魂术士「【隐秘】灵体　现身触发：若本方秘社上有【隐秘】，袭击1。
        /// 若有【隐秘】【隐秘】，则再袭击1。若有【隐秘】【隐秘】【隐秘】，则再袭击1」。
        ///
        /// 卡文三句是**三次独立的袭击1**（三条 `EffectData`，不是一条"袭击3"）⇒ 3 个【隐秘】时
        /// 同一个目标应累计 3 点伤害。判据用真实现身驱动：若 `UncoverTrigger` 没被收集，
        /// 目标一点伤害都不会有。
        /// </summary>
        [Scenario("SCN-XG011-UNCOVER-REAL-STRIKE")]
        [Scenario("SCN-XG011-STRIKE-LOCKS-SECRET-TIERS")]
        public void TestXG011_真实现身按隐秘数分档袭击()
        {
            foreach (int secret in new[] { 0, 1, 2, 3 })
            {
                var g = Game();
                GiveAssets(g, 1, 6, (CardColor)6);
                GiveAssets(g, 1, 6, CardColor.Brown);
                var gw = TestGateway.InstallAny(g, new PendingGateway { SuspendTriggerOrder = true });
                var probe = Probe("xg011_strike_victim");
                probe.Defense = 10;
                var victims = Enumerable.Range(0, 3).Select(_ => JzWmFixture.Field(g, probe, 2, 0)).ToArray();
                int deckBefore = g.TurnManager.GetDeckOf(1).Count;

                var caster = JzWmFixture.Field(g, JzWmFixture.Load("XG", "XG011_yinhunshushi"), 1, 0);
                caster.SetCovert(true);
                if (secret > 0) Assert.AreEqual(secret, CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, secret));
                g.TurnManager.PriorityPlayerId = 1;
                Assert.IsTrue(g.TurnManager.RevealCovert(1, caster.UID));
                Pump(g, gw);

                if (secret > 0)
                {
                    var order = gw.PendingRequestAt(0);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectTriggerOrder, order?.RequestKind);
                    Assert.AreEqual(secret, order.OptionUids.Count, "首个排序窗必须一次收齐各档袭击");
                    gw.AnswerOrderAt(0, Enumerable.Range(0, secret).Reverse().ToArray());
                    Assert.AreEqual(secret, CouncilMarks.Remove(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret),
                        "各档触发已收集，清除隐秘不应撤回袭击");
                }
                int picked = 0;
                while (gw.PendingCount > 0 && picked < secret)
                {
                    Assert.IsTrue(gw.PendingRequestAt(0).OptionUids.Contains(victims[picked].UID));
                    gw.AnswerAt(0, victims[picked++].UID);
                    Pump(g, gw);
                }
                Assert.AreEqual(secret, picked);
                Assert.AreEqual(secret > 0 ? 1 : 0, gw.CountOf(ChoiceRequest.Kind.SelectTriggerOrder));
                for (int i = 0; i < victims.Length; i++)
                    Assert.AreEqual(i < secret ? 1 : 0, victims[i].Damage, "每次袭击都独立选目标并各造成1点伤害");
                Assert.AreEqual(deckBefore, g.TurnManager.GetDeckOf(1).Count);
            }
        }

        /// <summary>
        /// XG013 狂信者「触发：每当**另一个**本方邪教徒进场时，若本方秘社上有【隐秘】，
        /// 在该角色上放置一个时间标志」。
        ///
        /// 走**旁观进场**入口（`EnterTriggerOther`）：真实放进另一个邪教徒就必须收集；
        /// 负例是不给【隐秘】——此时一条都不该收集。
        /// </summary>
        [Scenario("SCN-XG013-ENTER-REAL-TIME-MARKER")]
        [Scenario("SCN-XG013-ENTER-LOCKS-SECRET")]
        public void TestXG013_另一个本方邪教徒真实进场放时间标志()
        {
            var g = Game();
            var xg = JzWmFixture.Field(g, JzWmFixture.Load("XG", "XG013_malilindeboge"), 1, 0);
            int net = CouncilMarks.Add(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret, 1);
            Assert.AreEqual(1, net, "前置：本方秘社有 1 个【隐秘】");

            var other = JzWmFixture.Field(g, Probe("T_b21_xg013_cultist", 0, "邪教徒"), 1, 0);
            BtFixture.AssertStacked(g, xg);
            Assert.AreEqual(1, CouncilMarks.Remove(g.ZoneManager, g.CardManager, 1, CouncilMarks.Secret));
            Pump(g);

            Assert.AreEqual(1, Markers(other, "时间标志"),
                "★标志落在**进场的那个邪教徒**身上（卡文「在该角色上」指事件卡，不是狂信者自己）");
            Assert.AreEqual(0, Markers(xg, "时间标志"), "狂信者自己身上不得有标志");
        }

        [Scenario("SCN-XG013-ENTER-REAL-TIME-MARKER-NEG")]
        public void TestXG013_无隐秘时不放时间标志()
        {
            var g = Game();
            var xg = JzWmFixture.Field(g, JzWmFixture.Load("XG", "XG013_malilindeboge"), 1, 0);
            var other = JzWmFixture.Field(g, Probe("T_b21_xg013_cultist2", 0, "邪教徒"), 1, 0);
            Pump(g);
            Assert.AreEqual(0, Markers(other, "时间标志"), "秘社没有【隐秘】⇒ 条件不成立，一条都不放");
        }

        /// <summary>
        /// XG048 铁笼拳击赛场「结附于本方秘社　进场触发：进行一次隐秘对抗」。
        /// 判据＝真实附属进场后对抗真的结算（牌库顺序翻转）＋胜负落到秘社。
        /// </summary>
        [Scenario("SCN-XG048-ENTER-REAL-DUEL")]
        public void TestXG048_真实结附进场发起隐秘对抗()
        {
            var g = Game();
            var council = MakeCouncil(g, 1, "MSJC001_weimushouwang");
            ClearHandsAndDecks(g);
            var top1 = StackDeckTop(g, 1, Probe("T_b21_xg048_top", 9), Probe("T_b21_xg048_low", 1))[0];
            var deck1Before = g.TurnManager.GetDeckOf(1);
            StackDeckTop(g, 2, Probe("T_b21_xg048_d2top", 1), Probe("T_b21_xg048_d2low", 1));

            AttachTo(g, JzWmFixture.Load("XG", "XG048_tielongquanjisaichang"), 1, council, "");
            Pump(g);

            AssertDuelOutcome(g, "XG048", top1, deck1Before);
        }

        /// <summary>
        /// XG016 策划阴谋「【暴露】领袖　**时间标志1**　…」。
        /// 「时间标志1」是卡面词条（`KeywordEffects.Marker`），语义＝**强制进场触发：给自己放 1 个时间标志**。
        /// 这类词条最容易被当成"纯数据"漏验——结构上 `EffectData` 有、时机也对，但进场是否真的结算没人看。
        /// </summary>
        [Scenario("SCN-XG016-ENTER-REAL-TIME-MARKER")]
        public void TestXG016_真实进场在自己的时间标志()
        {
            var g = Game();
            var c = JzWmFixture.Field(g, JzWmFixture.Load("XG", "XG016_jishirendaisenpazuo"), 1, 0);
            Pump(g);
            Assert.AreEqual(1, Markers(c, "时间标志"),
                "★「时间标志1」必须真的在进场那一刻落到自己身上");
        }

        /// <summary>
        /// JZ069 失控的人潮「公开　非资产　进场触发：遏制X，X＝本地区人类角色数量之和」。
        /// 真实进场用例已存在（`JzWmPrimitiveBatch1Tests`），此处只补场景绑定，不重复实现。
        /// </summary>
        /// <remarks>见 `JzWmPrimitiveBatch1Tests.TestJZ069_真实进场按本地区数量遏制`。</remarks>
        private static void TrimHandTo(GameInitializer g, int pid, int keep)
        {
            var hand = new List<CardInstance>(g.CardManager.GetHandCardsByOwner(pid));
            for (int i = keep; i < hand.Count; i++) g.ZoneManager.MoveToGraveyard(hand[i], pid);
        }
    }
}
