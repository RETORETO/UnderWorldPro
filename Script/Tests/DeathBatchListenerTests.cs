using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【SYS-01 补项·角色死亡批次与监听资格·2026-11-24】
    ///
    /// 契约（《卡文落地十问》§10.2 末段 ＋ 系统保证实施方案「角色死亡批次与监听资格」）：
    ///  · **同批同时死亡**以**同一份离场前状态**判定监听资格与事件条件；
    ///  · 同批也会死亡的来源**保有该批原本有效的监听资格**；
    ///  · **收集结果不得依赖逐个离场的先后**（变换分配/遍历顺序，首个排序批次必须给出同一组触发）；
    ///  · 死亡未成立（批内被救回 / 被"死亡阻止"拦下）⇒ **不发死亡事件**；同一实际死亡只记录一次；
    ///  · **依次发生的死亡**按各自发生时的事实收集，独立操作不串批。
    ///
    /// 修的是什么（本批红→绿）：`CardManager.FlushDeathBatch` 旧实现是
    /// `foreach (pending) ResolveDeath(...)` —— **结算一张、离场一张、再结算下一张**。
    /// 死亡发点（`TriggerEmitPoints.OnCardDied`）按**实时场上状态**扫描监听者 ⇒ 先离场的监听者
    /// 在后续死亡广播时已经不在生效区（角色默认生效区＝争夺区，此刻它在墓地），
    /// 整条触发被 `IsEffectActiveInZone` 静默丢掉 ⇒ "同一批同时死亡"的收集结果取决于冲刷顺序。
    ///
    /// 纪律：真实卡模板（JZ034／JC031／JC045）＋ 真实生产入口
    /// （`BeginDeathBatch` → `DealDamageToInstance` → `EndDeathBatch`，与 `CombatManager`／
    /// `EffectEngine` 群体动作同一对公开入口）；决策经 `ChoiceProbe` 自答，不伪造窗口。
    /// </summary>
    public class DeathBatchListenerTests : TestRunner
    {
        public void Test规则扫描复用成员快照且增删不影响在途扫描()
        {
            var cm = NewGame(1, out _).CardManager;
            var before = cm.ScanInstances();
            Assert.IsTrue(ReferenceEquals(before, cm.ScanInstances()));
            var card = cm.CreateCardInstance(Glass("scan_member"), 1);
            var during = cm.ScanInstances();
            Assert.IsFalse(before.Contains(card));
            Assert.IsTrue(during.Contains(card));
            card.CurrentZone = Script.Enums.CardZone.Exiled;
            cm.ForgetExiledInstance(card);
            Assert.IsTrue(during.Contains(card));
            Assert.IsTrue(before.SequenceEqual(cm.ScanInstances()));
            cm.GetAllInstances().Clear();
            Assert.IsTrue(before.SequenceEqual(cm.ScanInstances()));
        }

        private static PlayerCardData Load(string pack, string uid) => JzWmFixture.Load(pack, uid);

        private static GameInitializer NewGame(int areas, out List<string> areaUids)
        {
            var g = new GameInitializer { DebugSeed = 20261124 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(null);      // 排序窗走网关（可观测"首个排序批次的候选全集"）
            areaUids = g.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areaUids.Count >= areas, $"应建立 {areas} 个地区（实际 {areaUids.Count}）");
            return g;
        }

        /// <summary>
        /// 排序窗全选（默认顺序）；需要目标时取第一个合法候选（地区/卡）；其余一律"取消"
        /// （fail-closed，与超时口径一致）。
        /// </summary>
        private static ChoiceProbe Attach(GameInitializer g, bool answerTargets = false)
        {
            var probe = new ChoiceProbe(null, g.EffectEngine) { Answer = req => Answer(req, answerTargets) };
            g.SetInputGateway(probe);
            return probe;
        }

        private static ChoiceResult Answer(ChoiceRequest req, bool answerTargets)
        {
            var res = new ChoiceResult { RequestId = req.RequestId };
            switch (req.RequestKind)
            {
                case ChoiceRequest.Kind.SelectTriggerOrder:
                    for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) res.SelectedIndices.Add(i);
                    break;
                case ChoiceRequest.Kind.SelectTarget:
                    if (answerTargets && req.OptionUids != null && req.OptionUids.Count > 0)
                        res.SelectedUid = req.OptionUids[0];
                    else res.Cancelled = true;
                    break;
                default:
                    res.Cancelled = true;
                    break;
            }
            return res;
        }

        private static List<ChoiceProbe.Record> OrderWindows(ChoiceProbe probe)
            => probe.Records.Where(r => r.Kind == ChoiceRequest.Kind.SelectTriggerOrder).ToList();

        /// <summary>1 防御的探针角色（一句 1 点伤害即可致死；不带任何关键词，排除灵体/防止干扰）。</summary>
        private static PlayerCardData Glass(string id)
        {
            var t = JzWmFixture.Probe(id);
            t.Defense = 1;
            return t;
        }

        /// <summary>
        /// 一批同时落下多笔致命伤害。与 `CombatManager`／`EffectEngine` 群体动作**同一对入口**：
        /// `BeginDeathBatch`（同时死亡：批内致死只标记）＋ `BeginTriggerBatch`（同批死亡触发合成一窗）。
        /// </summary>
        private static void LethalBatch(GameInitializer g, params CardInstance[] victims)
        {
            g.CardManager.BeginDeathBatch();
            g.TurnManager.BeginTriggerBatch();
            try
            {
                foreach (var v in victims)
                    g.CardManager.DealDamageToInstance(v, 5, isTrauma: false, allowRedirect: false,
                        unpreventable: true, isCombat: true);
            }
            finally
            {
                g.CardManager.EndDeathBatch();      // 先结算批内死亡（其触发并入下面这一窗）
                g.TurnManager.EndTriggerBatch();
            }
        }

        /// <summary>JZ034②「每当另一个角色死亡时，在目标已毁灭地区上放置一个本方势力标志」。</summary>
        private const string Jz034DeathEffect = "JZ034_2_PlaceMarkOnDestroyedAreaOnOtherDeath";

        /// <summary>
        /// 摆"JZ034 ＋ N 个 1 防御玻璃角色（跨地区）"，跑**一批**同时致命伤害，
        /// 返回本批的排序窗数量／首窗候选数／本效果入栈数。
        /// </summary>
        private static (int windows, int firstOptions, int pushed, CardInstance listener)
            RunSameBatch(int others, bool listenerFirst, bool answerTargets = false)
        {
            var g = NewGame(3, out var areas);
            var probe = Attach(g, answerTargets);
            var listener = JzWmFixture.Field(g, Load("JZ", "JZ034_zhujiyizipapaluote"), 1, 0);
            var dead = new List<CardInstance>();
            for (int i = 0; i < others; i++)
                dead.Add(JzWmFixture.Field(g, Glass($"db_v{i}"), i % 2 == 0 ? 2 : 1, i % areas.Count));
            foreach (var a in areas) g.AreaManager.AddDestroyMark(a);   // 触发目标候选＝已毁灭地区

            // 摆场时 JZ034 进场会触发它自己的「牺牲另一个角色」（`JZ034_1`）——那是布置噪声，
            // 不是本用例的对象：进批之前把记录清零，只看**本批死亡**产生的排序窗。
            probe.Records.Clear();

            var seq = new List<CardInstance>();
            if (listenerFirst) seq.Add(listener);
            seq.AddRange(dead);
            if (!listenerFirst) seq.Add(listener);
            LethalBatch(g, seq.ToArray());

            var windows = OrderWindows(probe);
            int pushed = g.StackManager.Entries.Count(e => e.EffectDataEffect?.EffectId == Jz034DeathEffect);
            return (windows.Count, windows.Count > 0 ? windows[0].OptionCount : -1, pushed, listener);
        }

        // ==================== ① JZ034：同批死亡时监听者自己也死，仍要收齐 ====================

        /// <summary>
        /// 【方案「角色死亡批次与监听资格」·必需红例】
        /// `TestJZ034_与两名角色同批死亡_任一处理顺序均收集两条`。
        ///
        /// 旧实现（红）：JZ034 在批内**先**被结算时它先离场，之后两条死亡广播时它已不在争夺区 ⇒
        /// 只收到 1 条（`logs/death-batch-red-1.json`：listenerFirst=True 实际 1）；
        /// 把它排在批末才收得到 2 条 ⇒ **收集结果取决于冲刷顺序**。
        /// 正确行为：两条其他死亡各产生一条触发，与顺序无关，且都能分别选定合法已毁灭地区入栈。
        /// </summary>
        [Scenario("SCN-SYS01B-JZ034-SAME-BATCH")]
        public void TestJZ034_与两名角色同批死亡_任一处理顺序均收集两条()
        {
            foreach (bool listenerFirst in new[] { true, false })
            {
                var r = RunSameBatch(2, listenerFirst, answerTargets: true);

                Assert.AreEqual(CardZone.Graveyard, r.listener.CurrentZone,
                    $"前置：JZ034 本批已死亡并离场（listenerFirst={listenerFirst}）");
                Assert.AreEqual(1, r.windows,
                    $"同批死亡只应产生 1 个排序窗（listenerFirst={listenerFirst}，实际 {r.windows}）");
                Assert.AreEqual(2, r.firstOptions,
                    $"首个排序批次应含**两条**其他死亡触发（listenerFirst={listenerFirst}，" +
                    $"实际 {r.firstOptions}）——监听者自己在同批死亡也必须保有本批的监听资格");
                Assert.AreEqual(2, r.pushed,
                    $"两条触发都应能分别选定合法已毁灭地区并入栈（listenerFirst={listenerFirst}，" +
                    $"实际入栈 {r.pushed}）");
            }
        }

        /// <summary>
        /// 条数一一对应：**每个实际成立的"另一个角色死亡"恰好一条**——自身死亡 0 条（`EventCardExcludeSelf`）、
        /// 一条 1 条、三条 3 条（既排除"某一条被重复收集"，也排除"某一条整个丢掉"）。
        /// </summary>
        [Scenario("SCN-SYS01B-DEATH-COUNT-MAPPING")]
        public void TestJZ034_收集条数与实际死亡数一一对应()
        {
            var none = RunSameBatch(0, listenerFirst: false);
            Assert.AreEqual(0, none.windows, "只有监听者自己死亡 ⇒ 不产生任何触发（『另一个』排除自身）");

            var one = RunSameBatch(1, listenerFirst: true);
            Assert.AreEqual(1, one.firstOptions, "一条其他死亡 ⇒ 首窗 1 条");

            var three = RunSameBatch(3, listenerFirst: true);
            Assert.AreEqual(3, three.firstOptions, "三条其他死亡 ⇒ 首窗 3 条（无重复、无遗漏）");
        }

        // ==================== ①-b 同一笔原子操作内的连续死亡（不经死亡批次） ====================

        /// <summary>
        /// 【2026-11-25 用户反馈「JZ034 和其他卡一起死亡有可能不会触发」】
        ///
        /// 生产里除"群体动作/战斗"（走 `BeginDeathBatch`）之外，还有**同一笔原子操作内连续死亡**的路径：
        /// 一次效果里的两个消灭动作、多重牺牲代价（`SacrificeManyCost` 逐张 `ResolveDeath`）等，
        /// 它们**不开**死亡批次 ⇒ 旧实现里快照不存在，监听者先死时后两条死亡事件按实时区域判资格
        /// （它已在墓地）⇒ 触发整条丢失，且结果取决于结算顺序（实测：监听者先死 0 条 / 后死 2 条）。
        ///
        /// 现口径：**一个原子操作＝一组死亡**。快照在本组第一次死亡之前惰性抓取
        /// （`CardManager.BeginDeathListenerScope` ← `TurnManager.BeginAtomicSection`），
        /// 锁真正归零时丢弃（`UnlockAtomic`）——所以"这一笔里所有死亡"看到的是同一份离场前状态，
        /// 且只开**一个**排序窗（与用户口径「原子锁撤锁时所有收集的触发一起推送」一致）。
        /// </summary>
        [Scenario("SCN-SYS01C-ATOMIC-DEATH-GROUP")]
        public void TestJZ034_同一笔操作内连续死亡_与顺序无关且只开一窗()
        {
            foreach (bool listenerFirst in new[] { true, false })
            {
                var g = NewGame(3, out var areas);
                var probe = Attach(g, answerTargets: true);
                var listener = JzWmFixture.Field(g, Load("JZ", "JZ034_zhujiyizipapaluote"), 1, 0);
                var dead = new List<CardInstance>
                {
                    JzWmFixture.Field(g, Glass("atomic_v0"), 2, 0),
                    JzWmFixture.Field(g, Glass("atomic_v1"), 2, 1),
                };
                foreach (var a in areas) g.AreaManager.AddDestroyMark(a);
                probe.Records.Clear();

                g.TurnManager.BeginAtomicSection();
                try
                {
                    if (listenerFirst) g.CardManager.DestroyInstance(listener);
                    foreach (var d in dead) g.CardManager.DestroyInstance(d);
                    if (!listenerFirst) g.CardManager.DestroyInstance(listener);
                }
                finally { g.TurnManager.ReleaseAtomicAndFlushTriggers(); }

                var windows = OrderWindows(probe);
                Assert.AreEqual(1, windows.Count,
                    $"同一笔操作内的死亡只应开 1 个排序窗（listenerFirst={listenerFirst}，实际 {windows.Count}）");
                Assert.AreEqual(2, windows[0].OptionCount,
                    $"★两条『另一个角色死亡』都要收到（listenerFirst={listenerFirst}，实际 {windows[0].OptionCount}）——" +
                    "监听者自己在同一笔操作里先离场，也必须保有本组的监听资格");
                int pushed = g.StackManager.Entries.Count(e => e.EffectDataEffect?.EffectId == Jz034DeathEffect);
                Assert.AreEqual(2, pushed, $"★两条触发都能选定合法已毁灭地区并入栈（listenerFirst={listenerFirst}，实际 {pushed}）");
            }
        }

        // ==================== ②a CQ025：来源离场前事实（地区／控制者） ====================

        /// <summary>CQ025③「每当**本地区的一个敌方角色**死亡时」（`DiedEnemyCharacterInSourceArea`）。</summary>
        private const string Cq025DeathEffect = "CQ025_3_SealChangguiOnEnemyDeathInArea";

        /// <summary>
        /// 摆 CQ025 ＋ 一个 1 防御玻璃角色，按给定顺序跑**一批**致命伤害，
        /// 返回首窗候选数（＝本批收集到的触发条数，本布置里只有 CQ025 会收）。
        /// </summary>
        private static (int collected, int windows) RunCq025SameBatch(
            bool listenerFirst, int listenerOwner = 1, bool hijackListener = false, int victimController = 2)
        {
            var g = NewGame(3, out _);
            var probe = Attach(g);
            var listener = JzWmFixture.Field(g, Load("CQ", "CQ025_changhu"), listenerOwner, 0);
            if (hijackListener) g.ZoneManager.ChangeController(listener, 1);
            var victim = JzWmFixture.Field(g, Glass("db_cq025_v"), victimController, 0);
            probe.Records.Clear();      // 布置噪声（进场对抗等）不算本用例对象

            LethalBatch(g, listenerFirst ? new[] { listener, victim } : new[] { victim, listener });

            var windows = OrderWindows(probe);
            return (windows.Count > 0 ? windows[0].OptionCount : 0, windows.Count);
        }

        /// <summary>
        /// 【死亡专项·交接批次 1·必需红例】
        /// `TestCQ025_同批先离场仍按离场前地区收集`。
        ///
        /// 旧实现（红）：`DiedEnemyCharacterInSourceArea` 的来源地区读**实时** `source.CurrentZone/ZoneDetailId`。
        /// CQ025 在批内**先**被结算时它已进墓地 ⇒ 来源地区变空串 ⇒ 判"不在本地区" ⇒ 敌方角色死亡收不到；
        /// 把它排在批末才收得到 ⇒ **收集结果取决于冲刷顺序**。正确行为：两种顺序都恰好收 1 条。
        /// </summary>
        [Scenario("SCN-SYS01B-CQ025-LISTENER-AREA-FACT")]
        public void TestCQ025_同批先离场仍按离场前地区收集()
        {
            var first = RunCq025SameBatch(listenerFirst: true);
            var last = RunCq025SameBatch(listenerFirst: false);
            Assert.AreEqual(1, last.collected, "监听者排在批末时本就该收 1 条（基线）");
            Assert.AreEqual(1, first.collected,
                "监听者同批先离场也要按**离场前地区**收 1 条——收集结果不得取决于冲刷顺序");
            Assert.AreEqual(1, first.windows, $"同批死亡应只开 1 个排序窗（实际 {first.windows}）");

            // 反例：敌方角色死在**另一个地区** ⇒ 一条都不收（"本地区"没有被放宽成"任意地区"）
            var g = NewGame(3, out var areas);
            var probe = Attach(g);
            var listener = JzWmFixture.Field(g, Load("CQ", "CQ025_changhu"), 1, 0);
            var far = JzWmFixture.Field(g, Glass("db_cq025_far"), 2, 1);
            probe.Records.Clear();
            LethalBatch(g, listener, far);
            Assert.AreEqual(0, OrderWindows(probe).Count, "敌方角色死在别的地区 ⇒ 不收集（本地区限定）");
        }

        /// <summary>
        /// 【死亡专项·交接批次 1·必需红例】
        /// `TestCQ025_夺控后同批离场仍按离场前控制者判敌我`。
        ///
        /// 敌我判定必须用**离场前控制者**：CQ025 由 P2 拥有、被 P1 夺控，同批里它与一个 **P2** 角色一起死。
        ///  · 正确：批次开始时 CQ025 由 P1 控制 ⇒ P2 角色是敌方 ⇒ 收 1 条；
        ///  · 旧实现（红）：它先离场后 `ControllerId` 被重置成拥有者 P2 ⇒ P2 角色变"本方" ⇒ 收 0 条
        ///    （实时读取把敌我判反了，与"地区读实时"是两个独立的断点）。
        /// 对照：同布置把死者换成 P1 角色（＝离场前控制者的本方）⇒ 一条都不收。
        /// </summary>
        [Scenario("SCN-SYS01B-CQ025-LISTENER-CONTROLLER-FACT")]
        public void TestCQ025_夺控后同批离场仍按离场前控制者判敌我()
        {
            var enemyOfController = RunCq025SameBatch(listenerFirst: true,
                listenerOwner: 2, hijackListener: true, victimController: 2);
            Assert.AreEqual(1, enemyOfController.collected,
                "夺控后先离场：敌我按**离场前控制者 P1** 判定 ⇒ P2 角色死亡收 1 条");

            var allyOfController = RunCq025SameBatch(listenerFirst: true,
                listenerOwner: 2, hijackListener: true, victimController: 1);
            Assert.AreEqual(0, allyOfController.collected,
                "同一布置下 P1 角色死亡是离场前控制者的本方 ⇒ 不收集（敌我限定没有被放宽）");
        }

        [Scenario("SCN-WM035-DEATH-LISTENER-CONTROLLER")]
        public void TestWM035_同批死亡按夺控时的操控者判断本方宿主()
        {
            foreach (bool listenerFirst in new[] { true, false })
            {
                var g = NewGame(2, out _);
                var probe = Attach(g);
                var listener = JzWmFixture.Field(g, Load("WM", "WM035_andongnibuluoke"), 2);
                g.ZoneManager.ChangeController(listener, 1);
                var allyTemplate = Glass("wm035_printed_ally_host");
                allyTemplate.SubCategories.Add("宿主");
                var enemyTemplate = Glass("wm035_printed_enemy_host");
                enemyTemplate.SubCategories.Add("宿主");
                var ally = JzWmFixture.Field(g, allyTemplate, 1);
                var enemy = JzWmFixture.Field(g, enemyTemplate, 2);
                var nonHost = JzWmFixture.Field(g, Glass("wm035_ally_nonhost"), 1);
                probe.Records.Clear();

                LethalBatch(g, listenerFirst ? new[] { listener, ally, enemy, nonHost }
                    : new[] { ally, enemy, nonHost, listener });

                var windows = OrderWindows(probe);
                Assert.AreEqual(1, windows.Count, $"先离场={listenerFirst}");
                Assert.AreEqual(2, windows[0].OptionCount, "本卡与本方宿主各一条，不收敌方宿主");
                var entries = g.StackManager.Entries
                    .Where(e => e.EffectDataEffect?.EffectId == "WM035_3_AllyHostDiedDraw").ToList();
                Assert.AreEqual(2, entries.Count);
                Assert.IsTrue(entries.All(e => e.ControllerId == 1), "两条均归离场前操控者");
                Assert.IsTrue(entries.Any(e => e.StackEffect?.TargetCardUid == ally.UID), "本方宿主必须被收集");
                Assert.IsFalse(entries.Any(e => e.StackEffect?.TargetCardUid == enemy.UID), "敌方宿主不能被收集");
                Assert.IsFalse(entries.Any(e => e.StackEffect?.TargetCardUid == nonHost.UID), "本方非宿主不能被收集");
            }
        }

        /// <summary>
        /// 【D04·2026-12-01·待证边界②】`WM035_3_AllyHostDiedDraw` ＋ **光环授予的宿主类别**。
        ///
        /// 与上一条的分工：上一条用的是探针模板**印着**「宿主」的假卡（`Glass(...).SubCategories.Add("宿主")`），
        /// 只验"敌我按离场前控制者判"。本条要验的是**类别从哪来**：卡面没有「宿主」的真实人类角色
        /// （WM001 促进学生＝人类·法师·学生），它的「宿主」完全由 WM035 自己的光环
        /// `WM035_2_AllFriendlyHumansGainHost`（`ContinuousGrants{SubCategory:宿主}`）授予。
        ///
        /// 同批一起死、且 **WM035 先离场**时，光环已经被撤 —— 若事件卡门禁（`EventCardFilter="子类别:宿主"`）
        /// 读**实时**类别，这一条就静默消失（收集结果取决于冲刷顺序，正是 §10.2 禁止的那种）。
        /// 判据：两种顺序都必须给出同一组触发（本卡自己 1 条 ＋ 被授予宿主的那个 1 条）。
        ///
        /// 反例同布置：把受益者换成 **P2** 的人类角色 ⇒ 光环不覆盖它（本方限定）⇒ 只剩 WM035 自己那 1 条。
        /// </summary>
        [Scenario("SCN-WM035-AURA-GRANTED-HOST")]
        public void TestWM035_光环授予的宿主与来源同批死亡仍收集()
        {
            foreach (bool listenerFirst in new[] { true, false })
            {
                var g = NewGame(2, out _);
                var probe = Attach(g);
                var listener = JzWmFixture.Field(g, Load("WM", "WM035_andongnibuluoke"), 1);
                // 真实牌：人类·法师·学生，**卡面没有「宿主」**
                var granted = JzWmFixture.Field(g, Load("WM", "WM001_cuxinxuesheng"), 1);
                Assert.IsFalse(granted.PlayerTemplate.SubCategories.Contains("宿主"),
                    "前置：WM001 卡面没有「宿主」类别（否则测到的不是光环授予）");
                Assert.IsTrue(granted.HasSubCategory("宿主"),
                    "前置：WM035 的光环应让本方人类角色额外具有宿主类别");
                probe.Records.Clear();     // 布置期的进场噪声不算本用例对象

                LethalBatch(g, listenerFirst ? new[] { listener, granted } : new[] { granted, listener });

                var entries = g.StackManager.Entries
                    .Where(e => e.EffectDataEffect?.EffectId == "WM035_3_AllyHostDiedDraw").ToList();
                Assert.AreEqual(2, entries.Count,
                    $"先离场={listenerFirst}：本卡自己 ＋ 被光环授予宿主的本方人类各 1 条（收集不得依赖冲刷顺序）");
                Assert.IsTrue(entries.Any(e => e.StackEffect?.TargetCardUid == granted.UID),
                    "「宿主」来自光环也必须算数——门禁读实时类别会在光源先离场时把这条吞掉");
                Assert.IsTrue(entries.Any(e => e.StackEffect?.TargetCardUid == listener.UID),
                    "本卡自己（印刷宿主）死亡同样收集");
            }

            // 反例：受益者属对手 ⇒ 光环不覆盖（本方限定），也不能靠"死亡的卡有宿主"混进来
            var g2 = NewGame(2, out _);
            var probe2 = Attach(g2);
            JzWmFixture.Field(g2, Load("WM", "WM035_andongnibuluoke"), 1);
            var enemyHuman = JzWmFixture.Field(g2, Load("WM", "WM001_cuxinxuesheng"), 2);
            Assert.IsFalse(enemyHuman.HasSubCategory("宿主"), "前置：光环只覆盖本方 ⇒ 对手的人类角色仍不是宿主");
            probe2.Records.Clear();
            LethalBatch(g2, enemyHuman);
            Assert.AreEqual(0, g2.StackManager.Entries.Count(e => e.EffectDataEffect?.EffectId == "WM035_3_AllyHostDiedDraw"),
                "对手的非宿主人类角色死亡 ⇒ 一条都不收");
        }

        [Scenario("SCN-WM035-SEQUENTIAL-DEATH-USES-EVENT-CATEGORY")]
        public void TestWM035_同一原子操作逐笔读取实际死亡类别()
        {
            foreach (bool gainsHost in new[] { false, true })
            {
                var game = NewGame(2, out _);
                Attach(game);
                var listener = JzWmFixture.Field(game, Load("WM", "WM035_andongnibuluoke"), 1);
                var later = JzWmFixture.Field(game, Load("WM", "WM001_cuxinxuesheng"), 1);
                JzWmFixture.Settle(game);
                game.TurnManager.BeginAtomicSection();
                try
                {
                    Assert.IsTrue(game.CardManager.ResolveDeath(listener, CardManager.DeathCause.Sacrifice));
                    Assert.IsFalse(later.HasSubCategory("宿主"), "光环随来源离场");
                    if (gainsHost) later.Grant("SubCategory", "宿主", 1);
                    Assert.IsTrue(game.CardManager.ResolveDeath(later, CardManager.DeathCause.Sacrifice));
                    Assert.IsTrue(game.StackManager.IsEmpty, "撤锁前统一收集");
                }
                finally { game.TurnManager.ReleaseAtomicAndFlushTriggers(); }

                Assert.AreEqual(gainsHost ? 2 : 1, game.StackManager.Entries
                    .Count(e => e.EffectDataEffect?.EffectId == "WM035_3_AllyHostDiedDraw"));
            }
        }

        // ==================== ② JC031：本方限定（敌方死亡不算，自身死亡不算） ====================

        /// <summary>
        /// `JC031_1_DiscardOnAllyDeath`（`DiedAllyCharacter`：另一个**本方**角色死亡）。
        /// 同批里监听者自己也死、同时还有一个敌方角色死亡 ⇒ 首窗**只有本方那条**：
        /// 既证明"同批先离场仍保有监听资格"，也证明本方限定没有被放宽成"任何角色死亡"。
        /// </summary>
        [Scenario("SCN-SYS01B-JC031-ALLY-ONLY")]
        public void TestJC031_同批死亡只收本方且不含自身()
        {
            var g = NewGame(2, out _);
            var probe = Attach(g);
            var priest = JzWmFixture.Field(g, Load("JC", "JC031_huanlingshi"), 1, 0);
            var ally = JzWmFixture.Field(g, Glass("jc031_ally"), 1, 0);
            var enemy = JzWmFixture.Field(g, Glass("jc031_enemy"), 2, 0);
            probe.Records.Clear();      // 布置期 JC031 没有进场触发，这里为口径统一仍清零

            LethalBatch(g, priest, ally, enemy);

            var windows = OrderWindows(probe);
            Assert.AreEqual(1, windows.Count, $"同批死亡只应开 1 个排序窗（实际 {windows.Count}）");
            Assert.AreEqual(1, windows[0].OptionCount,
                "只应有『另一个**本方**角色死亡』那一条：敌方角色死亡不满足本方限定、自身死亡被排除");

            // 反例：本批只有一个敌方角色死亡 ⇒ 一条都不收（本方限定不是"任何角色死亡"）
            var g2 = NewGame(2, out _);
            var probe2 = Attach(g2);
            JzWmFixture.Field(g2, Load("JC", "JC031_huanlingshi"), 1, 0);
            var onlyEnemy = JzWmFixture.Field(g2, Glass("jc031_only_enemy"), 2, 0);
            probe2.Records.Clear();
            LethalBatch(g2, onlyEnemy);
            Assert.AreEqual(0, OrderWindows(probe2).Count, "只有敌方角色死亡 ⇒ JC031 不收集（本方限定）");
        }

        // ==================== ③ JC045：收集资格成立，但已离场就不落标志 ====================

        /// <summary>
        /// `JC045_1_DeathPlaceTimeMarker`（`DiedAnyCharacter`，含敌方、不含自身；动作带
        /// `RequireSourceVersionUnchanged` 身份锁）。
        ///
        /// 两件事**分别**断言（方案原文：「收集时的监听资格与结算时的标志落点合法性分别断言」）：
        ///  · 收集：同批先离场的祭司仍要收到"另一个角色死亡"那一条（否则就是本批要修的缺陷）；
        ///  · 结算：它已经离场（版本变了）⇒ 身份锁不成立 ⇒ **不落时间标志**。
        /// </summary>
        [Scenario("SCN-SYS01B-JC045-DEPARTED-PRIEST")]
        public void TestJC045_同批死亡后离场的钟摆祭司不落时间标志()
        {
            var g = NewGame(2, out _);
            var probe = Attach(g);
            var priest = JzWmFixture.Field(g, Load("JC", "JC045_zhongbaijisi"), 1, 0);
            var other = JzWmFixture.Field(g, Glass("jc045_other"), 1, 0);
            probe.Records.Clear();

            LethalBatch(g, priest, other);

            var windows = OrderWindows(probe);
            Assert.AreEqual(1, windows.Count, $"同批死亡只应开 1 个排序窗（实际 {windows.Count}）");
            Assert.AreEqual(1, windows[0].OptionCount,
                "收集资格：同批先离场也必须收到『另一个角色死亡』那一条");

            JzWmFixture.Settle(g);      // 真实结算这条触发
            Assert.AreEqual(CardZone.Graveyard, priest.CurrentZone, "钟摆祭司本批已死亡并离场");
            int markers = priest.Counters != null && priest.Counters.TryGetValue("时间标志", out int n) ? n : 0;
            Assert.AreEqual(0, markers, "身份锁（离场即版本变化）不成立 ⇒ 已离场的钟摆祭司不获得时间标志");
            Assert.IsFalse(g.CardManager.GetAllInstances().Any(c => c != null
                    && c.Counters != null && c.Counters.TryGetValue("时间标志", out int k) && k > 0),
                "也不得把标志落到别的卡上（落点仍是『自身』）");
        }

        // ==================== ④ 反例：死亡未成立 / 死亡被阻止 ⇒ 不发死亡事件 ====================

        /// <summary>批内被救回（`ResetDamage` 后不再满足死亡判据）⇒ 该卡**不产生死亡事件**，监听者一条都收不到。</summary>
        [Scenario("SCN-SYS01B-REVIVED-NO-EVENT")]
        public void TestDeathBatch_批内被救回不发死亡事件()
        {
            var g = NewGame(2, out _);
            var probe = Attach(g);
            var listener = JzWmFixture.Field(g, Load("JZ", "JZ034_zhujiyizipapaluote"), 1, 0);
            var victim = JzWmFixture.Field(g, Glass("rv_victim"), 2, 0);
            probe.Records.Clear();

            g.CardManager.BeginDeathBatch();
            g.TurnManager.BeginTriggerBatch();
            try
            {
                g.CardManager.DealDamageToInstance(victim, 5, false, false, true, true);
                Assert.IsTrue(victim.IsDead(), "前置：伤害已致死");
                victim.ResetDamage();      // 批内被救回：批末复核时不再满足死亡判据
            }
            finally
            {
                g.CardManager.EndDeathBatch();
                g.TurnManager.EndTriggerBatch();
            }

            Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone, "被救回的卡不离场");
            Assert.AreEqual(0, OrderWindows(probe).Count, "死亡未成立 ⇒ 不广播死亡事件 ⇒ 监听者一条都不收");
            Assert.AreEqual(CardZone.AreaZone, listener.CurrentZone, "监听者仍在场");
        }

        /// <summary>`DeathPreventer` 拦下死亡 ⇒ 不广播、不离场；同批其他死亡照常收集。</summary>
        [Scenario("SCN-SYS01B-DEATH-PREVENTED")]
        public void TestDeathBatch_死亡被阻止不发事件()
        {
            var g = NewGame(2, out var areas);
            var probe = Attach(g);
            JzWmFixture.Field(g, Load("JZ", "JZ034_zhujiyizipapaluote"), 1, 0);
            foreach (var a in areas) g.AreaManager.AddDestroyMark(a);   // 触发目标候选＝已毁灭地区
            var saved = JzWmFixture.Field(g, Glass("dp_saved"), 2, 0);
            var doomed = JzWmFixture.Field(g, Glass("dp_doomed"), 2, 0);
            g.CardManager.DeathPreventer = (card, _) => ReferenceEquals(card, saved);
            probe.Records.Clear();

            LethalBatch(g, saved, doomed);

            Assert.AreEqual(CardZone.AreaZone, saved.CurrentZone, "死亡被阻止 ⇒ 卡留在场上");
            Assert.AreEqual(CardZone.Graveyard, doomed.CurrentZone, "未阻止的那张照常死亡");
            var windows = OrderWindows(probe);
            Assert.AreEqual(1, windows.Count, $"同批只应开 1 个排序窗（实际 {windows.Count}）");
            Assert.AreEqual(1, windows[0].OptionCount, "只有真正成立的那一次死亡产生触发");
        }

        // ==================== ⑤ 独立操作不串批 / 多个控制者各开各窗 ====================

        /// <summary>两次**独立**操作（各自一对 `Begin/EndDeathBatch`）⇒ 各自成批、各自开窗，不并成一窗。</summary>
        [Scenario("SCN-SYS01B-INDEPENDENT-BATCHES")]
        public void TestDeathBatch_独立操作各自成批()
        {
            var g = NewGame(2, out var areas);
            var probe = Attach(g);
            JzWmFixture.Field(g, Load("JZ", "JZ034_zhujiyizipapaluote"), 1, 0);
            foreach (var a in areas) g.AreaManager.AddDestroyMark(a);
            var v1 = JzWmFixture.Field(g, Glass("ib_v1"), 2, 0);
            var v2 = JzWmFixture.Field(g, Glass("ib_v2"), 2, 1);
            probe.Records.Clear();

            LethalBatch(g, v1);
            LethalBatch(g, v2);

            var windows = OrderWindows(probe);
            Assert.AreEqual(2, windows.Count, $"两次独立死亡应各开一窗（实际 {windows.Count}）");
            Assert.AreEqual(1, windows[0].OptionCount, "第一窗只有第一次死亡那一条");
            Assert.AreEqual(1, windows[1].OptionCount, "第二窗只有第二次死亡那一条（独立操作不串批）");
        }

        /// <summary>
        /// 两个监听者分属不同控制者、同批另一个角色死亡 ⇒ **保留控制者分窗规则**：
        /// 每位控制者各得一窗、各一条（且快照不会把别家的监听者并进同一窗）。
        /// </summary>
        [Scenario("SCN-SYS01B-TWO-CONTROLLERS")]
        public void TestDeathBatch_多个控制者各自成窗()
        {
            var g = NewGame(2, out var areas);
            var probe = Attach(g);
            JzWmFixture.Field(g, Load("JZ", "JZ034_zhujiyizipapaluote"), 1, 0);
            JzWmFixture.Field(g, Load("JZ", "JZ034_zhujiyizipapaluote"), 2, 1);
            foreach (var a in areas) g.AreaManager.AddDestroyMark(a);
            var victim = JzWmFixture.Field(g, Glass("tc_victim"), 1, 0);
            probe.Records.Clear();

            LethalBatch(g, victim);

            var windows = OrderWindows(probe);
            Assert.AreEqual(2, windows.Count, $"两个控制者各自成窗（实际 {windows.Count}）");
            Assert.IsTrue(windows.All(w => w.OptionCount == 1), "每位控制者首窗只有自己那一条");
            Assert.IsFalse(windows[0].OptionUids.SequenceEqual(windows[1].OptionUids),
                "两窗是两条不同触发（不是同一条重复开窗）");
        }
    }
}
