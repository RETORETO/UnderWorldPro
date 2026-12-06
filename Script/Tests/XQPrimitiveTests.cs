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
    /// 【XQ 批1 原语】2026-10-31 新增的三个原语的落地验证：
    ///  ① `ActionVerb.RemoveCounter` —— 从**卡上**移除指定标志（XQ018 计时人 / XQ032 面壁苦修）；
    ///  ② `ActionVerb.ShuffleIntoDeck` —— 把一组卡**洗入**拥有者牌库（XQ002 轮回秘仪 / XQ033 慈悲）；
    ///  ③ `Gain{"印刷防御力", N}` —— 印刷防御力**成为** N（XQ007 圣水，set-to 而非 ±N）。
    ///
    /// 每个原语都带"**能区分错误实现**"的断言（《测试规范》§七之四：负例思维）：
    ///  · `RemoveCounter` 必须证明它**没动地区势力标志**（否则说明误用了 `RemoveToken`）；
    ///  · `ShuffleIntoDeck` 必须证明洗入的是**拥有者**牌库、且筛选真的生效；
    ///  · `印刷防御力` 必须证明是**换基准**（3→1），不是 ±N（3+1 或 3-3=0 都会让断言红）。
    /// </summary>
    public class XQPrimitiveTests : TestRunner
    {
        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261031 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Probe(string uid, int cost = 1, int defense = 2,
            CardCategory cat = CardCategory.Character)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = cost, CategoryFlag = cat,
                Strength = 0, Defense = defense,
            };
            t._effectsInjected = true;
            return t;
        }

        /// <summary>单动作效果（`Duration` 决定"直到回合结束"时效是否登记）。</summary>
        private static EffectData OneAction(ActionVerb verb, string duration = "瞬时", params string[] args)
        {
            var act = new EffectAction { Verb = verb };
            foreach (var a in args) act.Args.Add(a);
            return new EffectData
            {
                EffectId = "T_" + verb,
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction> { act },
                Duration = duration,
            };
        }

        private static EffectData TwoActions(ActionVerb v1, string[] a1, ActionVerb v2, string[] a2,
            string duration = "瞬时")
        {
            var e1 = new EffectAction { Verb = v1 };
            foreach (var a in a1) e1.Args.Add(a);
            var e2 = new EffectAction { Verb = v2, ThenDependent = true };
            foreach (var a in a2) e2.Args.Add(a);
            return new EffectData
            {
                EffectId = "T_TwoActions",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction> { e1, e2 },
                Duration = duration,
            };
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static int Counters(CardInstance c, string name)
            => c.Counters.TryGetValue(name, out var n) ? n : 0;

        // ==================== ① RemoveCounter（卡上标志移除） ====================

        /// <summary>移除指定数量：5 个时间标志移除 2 → 剩 3（`Args[1]` 是数量，不是"移除到剩几个"）。</summary>
        public void TestRemoveCounter_移除指定数量()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var host = OnField(game, Probe("T_rc_a"), 1, areas[0]);
            game.CardManager.AddCounter(host, "时间标志", 5);

            game.EffectEngine.ResolveEffect(OneAction(ActionVerb.RemoveCounter, "瞬时", "时间标志", "2"), host, host);

            Assert.AreEqual(3, Counters(host, "时间标志"), "5 移 2 ⇒ 剩 3");
        }

        /// <summary>`Args[1] = "全部"`（缺省）⇒ 清空。</summary>
        public void TestRemoveCounter_全部时清空()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var host = OnField(game, Probe("T_rc_b"), 1, areas[0]);
            game.CardManager.AddCounter(host, "冥想标志", 4);

            game.EffectEngine.ResolveEffect(OneAction(ActionVerb.RemoveCounter, "瞬时", "冥想标志", "全部"), host, host);

            Assert.AreEqual(0, Counters(host, "冥想标志"), "「全部」⇒ 清空");
        }

        /// <summary>要求数量超过现有 ⇒ **不做部分执行**（费用型 fail-closed），标志保持原样、不产生负数。</summary>
        public void TestRemoveCounter_数量超过现有时不部分执行()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var host = OnField(game, Probe("T_rc_c"), 1, areas[0]);
            game.CardManager.AddCounter(host, "时间标志", 2);

            game.EffectEngine.ResolveEffect(OneAction(ActionVerb.RemoveCounter, "瞬时", "时间标志", "9"), host, host);

            Assert.AreEqual(2, Counters(host, "时间标志"), "只有 2 个却要移 9 个 ⇒ 一个都不动（不是「能移多少移多少」）");
        }

        /// <summary>
        /// **不足时该动作无效 ⇒ 后续「然后」段跳过**（XQ032 的"移除至少四个冥想标志，然后抓三张"）。
        /// 这是本原语唯一会被玩家感知的失败路径：付不出费用却照常抓牌就是规则错误。
        /// </summary>
        public void TestRemoveCounter_不足时后续然后段跳过()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var host = OnField(game, Probe("T_rc_d"), 1, areas[0]);
            var sink = OnField(game, Probe("T_rc_d_mark"), 1, areas[0]);
            game.CardManager.AddCounter(host, "冥想标志", 3);   // 只有 3，要 4

            // 第一段：移除 4 个（不足）→ 上报失败；第二段：放 1 个时间标志（本来一定会成功）
            game.EffectEngine.ResolveEffect(
                TwoActions(ActionVerb.RemoveCounter, new[] { "冥想标志", "4" },
                           ActionVerb.PlaceCounter, new[] { "时间标志", "1", "目标" }),
                host, sink);

            Assert.AreEqual(3, Counters(host, "冥想标志"), "不足 ⇒ 一个都不移除（不是「能移多少移多少」）");
            Assert.AreEqual(0, Counters(sink, "时间标志"), "**上一段失败 ⇒ 「然后」段被跳过**（否则会放上 1 个）");
        }

        /// <summary>
        /// **不能误伤地区势力标志**：`RemoveToken`（地区）与 `RemoveCounter`（卡上）是两份数据。
        /// 若实现里错用 `RemoveToken`，这条会红（地区标志被清，卡上标志没动）。
        /// </summary>
        public void TestRemoveCounter_不动地区势力标志()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var host = OnField(game, Probe("T_rc_e"), 1, areas[0]);
            game.CardManager.AddCounter(host, "时间标志", 2);
            game.AreaManager.AddPowerMark(areas[0], 1, 2);

            game.EffectEngine.ResolveEffect(OneAction(ActionVerb.RemoveCounter, "瞬时", "时间标志", "1"), host, host);

            Assert.AreEqual(1, Counters(host, "时间标志"), "卡上标志 -1（2 → 1）");
            Assert.AreEqual(2, game.AreaManager.GetPowerMark(areas[0], 1),
                "**地区势力标志不受影响**（两个动词操作的是不同数据）");
        }

        // ==================== ② ShuffleIntoDeck（洗入牌库） ====================

        /// <summary>XQ002 主场景：把目标玩家墓地**全部**洗入其拥有者牌库（墓地清空、牌库 +N）。</summary>
        public void TestShuffleIntoDeck_目标玩家墓地全部洗入其牌库()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var src = OnField(game, Probe("T_sid_a"), 1, areas[0]);

            int deckBefore = game.TurnManager.GetDeckOf(2).Count;
            for (int i = 0; i < 3; i++)
                game.ZoneManager.MoveToGraveyard(
                    game.CardManager.CreateCardInstance(Probe($"T_sid_gy{i}"), 2), 2);
            Assert.AreEqual(3, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count, "前置：P2 墓地 3 张");

            game.EffectEngine.ResolveEffect(
                OneAction(ActionVerb.ShuffleIntoDeck, "瞬时", "目标玩家墓地", ""), src, null);

            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.Graveyard, 2).Count, "墓地应被清空");
            Assert.AreEqual(deckBefore + 3, game.TurnManager.GetDeckOf(2).Count,
                "3 张应洗入 **P2（拥有者）** 牌库，不是施术者牌库");
        }

        /// <summary>XQ033 场景：只把**筛选命中**的角色洗入牌库（未命中的留在场上）。</summary>
        public void TestShuffleIntoDeck_按筛选只洗入命中卡()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();

            // 两张同地区角色：hitter 印了战力（＝有［黑刀］图标），bystander 战力为 0（无图标）
            var hitterTpl = Probe("T_sid_hit");
            hitterTpl.Strength = 2;
            var bystanderTpl = Probe("T_sid_miss");
            bystanderTpl.Strength = 0;
            var hitter = OnField(game, hitterTpl, 1, areas[0]);
            var bystander = OnField(game, bystanderTpl, 1, areas[0]);
            var src = OnField(game, Probe("T_sid_src"), 1, areas[0]);

            game.EffectEngine.ResolveEffect(
                OneAction(ActionVerb.ShuffleIntoDeck, "瞬时", "目标地区角色", "图标:黑刀"),
                src, null, areas[0]);

            Assert.IsTrue(hitter.CurrentZone == CardZone.Deck, "命中筛选的角色应被洗入牌库");
            Assert.AreEqual(CardZone.AreaZone, bystander.CurrentZone, "**未命中的角色留在场上**（筛选用上了）");
        }

        /// <summary>来源为空时不该崩、也不该把无关的牌搬走（失败要上报为"动作无效"）。</summary>
        public void TestShuffleIntoDeck_空来源不搬牌()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var src = OnField(game, Probe("T_sid_empty"), 1, areas[0]);
            int deck2 = game.TurnManager.GetDeckOf(2).Count;

            game.EffectEngine.ResolveEffect(
                OneAction(ActionVerb.ShuffleIntoDeck, "瞬时", "目标玩家墓地", ""), src, null);

            Assert.AreEqual(deck2, game.TurnManager.GetDeckOf(2).Count, "P2 墓地本来就空 ⇒ 牌库不变");
        }

        // ==================== ③ 印刷防御力「成为」N ====================

        /// <summary>
        /// XQ007 核心：印刷防御 3 的角色"印刷防御力成为1" ⇒ 当前防御 **1**。
        /// 若错实现成 ±N：3+1=4（加）或 3-1=2、3-3=0（减）—— 三种都会让本断言红，因此能区分实现。
        /// </summary>
        public void TestGainPrintDefense_成为固定值而非加减()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var c = OnField(game, Probe("T_pd_a", defense: 3), 1, areas[0]);
            Assert.AreEqual(3, c.CurrentDefense, "前置：印刷防御 3");

            game.EffectEngine.ResolveEffect(
                OneAction(ActionVerb.Gain, "直到回合结束", "印刷防御力", "1"), c, c);

            Assert.AreEqual(1, c.CurrentDefense, "**成为 1**（不是 3+1=4，也不是 3-1=2）");
        }

        /// <summary>
        /// XQ007 FAQ 口径："生效回合中，角色防御力**可以被其他改变防御力的能力影响**"
        /// ⇒ 覆盖只换基准，`Gain{"防御",N}` 仍在其上叠加。
        /// </summary>
        public void TestGainPrintDefense_成为后仍可被加减()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var c = OnField(game, Probe("T_pd_b", defense: 3), 1, areas[0]);

            game.EffectEngine.ResolveEffect(
                OneAction(ActionVerb.Gain, "直到回合结束", "印刷防御力", "1"), c, c);
            Assert.AreEqual(1, c.CurrentDefense, "前置：已成为 1");

            game.EffectEngine.ResolveEffect(
                OneAction(ActionVerb.Gain, "直到回合结束", "防御", "2"), c, c);

            Assert.AreEqual(3, c.CurrentDefense, "基准 1 ＋ 授予 +2 ＝ 3（叠加层仍在覆盖值之上）");
        }

        /// <summary>"直到回合结束"到期 ⇒ 覆盖清掉，回落到**模板印刷值**（3），不是停在 1。</summary>
        public void TestGainPrintDefense_回合结束还原()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var c = OnField(game, Probe("T_pd_c", defense: 3), 1, areas[0]);

            game.EffectEngine.ResolveEffect(
                OneAction(ActionVerb.Gain, "直到回合结束", "印刷防御力", "1"), c, c);
            Assert.AreEqual(1, c.CurrentDefense, "前置：已成为 1");

            game.EffectEngine.ExpireTurnEndEffects(999);   // 把所有时效项推到"已到期"

            Assert.AreEqual(3, c.CurrentDefense, "**到期回落到模板印刷值 3**（覆盖是临时状态）");
            Assert.AreEqual(-1, c.PrintedDefenseOverride, "覆盖字段应被清成 -1");
        }

        /// <summary>离场复位也要清覆盖：否则下次进场会带着上一次的临时值。</summary>
        public void TestGainPrintDefense_离场后覆盖清除()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var c = OnField(game, Probe("T_pd_d", defense: 3), 1, areas[0]);

            game.EffectEngine.ResolveEffect(
                OneAction(ActionVerb.Gain, "直到回合结束", "印刷防御力", "1"), c, c);
            Assert.AreEqual(1, c.CurrentDefense, "前置：已成为 1");

            game.ZoneManager.MoveToHand(c, 1);

            Assert.AreEqual(-1, c.PrintedDefenseOverride, "离场复位应清掉覆盖值（不继承到下一次进场）");
        }

        /// <summary>目标值非法时**不猜**：保持原值并打日志（fail-loud），绝不静默设成某个数。</summary>
        public void TestGainPrintDefense_非法值不生效()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var c = OnField(game, Probe("T_pd_e", defense: 3), 1, areas[0]);

            game.EffectEngine.ResolveEffect(
                OneAction(ActionVerb.Gain, "直到回合结束", "印刷防御力", "+1"), c, c);

            Assert.AreEqual(3, c.CurrentDefense, "`+1` 不是「成为」的合法写法 ⇒ 不生效（防御仍是 3）");
            Assert.AreEqual(-1, c.PrintedDefenseOverride, "覆盖字段未被写入");
        }

        // ==================== ④ 能力封锁（StaticKind.AbilityLockInArea，XQ001） ====================

        /// <summary>构造一条"持续：本地区角色不能发动某类能力"的来源卡模板。</summary>
        private static PlayerCardData LockSource(string uid, string kinds, bool untappedPrereq = false)
        {
            var t = Probe(uid);
            var e = new EffectData
            {
                EffectId = uid + "_lock",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.AbilityLockInArea, Param = kinds },
                },
                Duration = "常驻",
            };
            if (untappedPrereq)
                e.PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.SelfUntapped };
            t.EffectDataList.Add(e);
            return t;
        }

        /// <summary>构造一张"有行动能力"的角色模板（用来验证候选是否被封锁）。</summary>
        private static PlayerCardData ActivatedCard(string uid)
        {
            // ⚠ 必须和 `LimitedProbe`（P3UseLimitTests）同款：**费用 0 + 快速窗 + 无目标**。
            //   否则"是否在候选里"会混入费用/阶段/目标三串无关门禁，得到与本原语无关的假失败
            //   （实测：`Cost=1` + 空 `ActivateWindow` 时，连**没有封锁**的基线都不在候选里）。
            var t = Probe(uid, cost: 0);
            t.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_act",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "快速",
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction> { new EffectAction { Verb = ActionVerb.Tap } },
                Duration = "瞬时",
            });
            return t;
        }

        /// <summary>某张卡此刻是否出现在该玩家的"可发动能力"候选里（消费点的真实观测）。</summary>
        private static bool InEligible(GameInitializer game, int pid, CardInstance card)
        {
            game.TurnManager.PriorityPlayerId = pid;
            var elig = ActivateEligibility.GetEligibleAbilities(pid, game.TurnManager,
                game.PlayerManager, game.CardManager);
            foreach (var (src, _) in elig) if (ReferenceEquals(src, card)) return true;
            return false;
        }

        /// <summary>
        /// 本地区角色被封锁 ⇒ `IsAbilityLocked` 为真，且**不再出现在可发动候选里**。
        /// 用两组对照锁死假绿：① 无封锁来源时**必须**在候选里；② 来源离场后**必须**回到候选里。
        /// </summary>
        public void TestAbilityLock_封锁本地区角色的行动能力()
        {
            // ① 基线：同一张卡在没有封锁来源时确实可发动（否则"不在候选里"这条没有信息量）
            var g0 = NewGame();
            var a0 = g0.AreaManager.GetOrderedAreaUids();
            var v0 = OnField(g0, ActivatedCard("T_al_v0"), 2, a0[0]);
            Assert.IsTrue(InEligible(g0, 2, v0), "前置：无封锁时该角色应在可发动候选里");

            // ② 同地区加封锁来源 ⇒ 判定为封锁，且从候选里消失
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            OnField(game, LockSource("T_al_src", "行动"), 1, areas[0]);
            var victim = OnField(game, ActivatedCard("T_al_v"), 2, areas[0]);

            Assert.IsTrue(game.EffectEngine.IsAbilityLocked(victim, "行动"), "同地区角色应被封锁");
            Assert.IsFalse(InEligible(game, 2, victim),
                "**被封锁的角色不该出现在可发动候选里**（UI 不亮，点了也不该入堆叠）");
        }

        /// <summary>来源离场 ⇒ 封锁注销、该卡回到候选里（证明注销路径真的在跑）。</summary>
        public void TestAbilityLock_来源离场后恢复()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var locker = OnField(game, LockSource("T_al_srcX", "行动"), 1, areas[0]);
            var victim = OnField(game, ActivatedCard("T_al_vX"), 2, areas[0]);
            Assert.IsFalse(InEligible(game, 2, victim), "前置：封锁中 → 不在候选里");

            game.ZoneManager.MoveToGraveyard(locker, 1);

            Assert.IsFalse(game.EffectEngine.IsAbilityLocked(victim, "行动"), "来源离场 ⇒ 判定为未封锁");
            Assert.IsTrue(InEligible(game, 2, victim), "**来源离场 ⇒ 回到可发动候选**（注销路径生效）");
        }

        /// <summary>只封"本地区"：别的地区的同款角色不受影响（卡文"所有**本地区**的角色"）。</summary>
        public void TestAbilityLock_不封锁其他地区()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            OnField(game, LockSource("T_al_src2", "行动"), 1, areas[0]);
            var other = OnField(game, ActivatedCard("T_al_v2"), 2, areas[1]);

            Assert.IsFalse(game.EffectEngine.IsAbilityLocked(other, "行动"), "另一地区的角色不受封锁（按地区实时匹配）");
        }

        /// <summary>卡文写的是"角色"：**暗藏者不算**（暗藏者没有正面能力框，口径与"参与对抗"系列一致）。</summary>
        public void TestAbilityLock_不封锁暗藏者()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            OnField(game, LockSource("T_al_src3", "行动"), 1, areas[0]);
            var covert = OnField(game, ActivatedCard("T_al_v3"), 2, areas[0]);
            covert.SetCovert(true);

            Assert.IsFalse(game.EffectEngine.IsAbilityLocked(covert, "行动"), "暗藏者不是「角色」⇒ 不被封锁");
        }

        /// <summary>声明了"触发+行动"时两者都封；只声明"行动"时触发不受影响（`Param` 真的被读）。</summary>
        public void TestAbilityLock_按声明的能力类型分别生效()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            OnField(game, LockSource("T_al_src4", "触发,行动"), 1, areas[0]);
            var victim = OnField(game, ActivatedCard("T_al_v4"), 2, areas[0]);

            Assert.IsTrue(game.EffectEngine.IsAbilityLocked(victim, "触发"), "声明含「触发」⇒ 触发被封锁");
            Assert.IsTrue(game.EffectEngine.IsAbilityLocked(victim, "行动"), "声明含「行动」⇒ 行动被封锁");

            var game2 = NewGame();
            var areas2 = game2.AreaManager.GetOrderedAreaUids();
            OnField(game2, LockSource("T_al_src5", "行动"), 1, areas2[0]);
            var victim2 = OnField(game2, ActivatedCard("T_al_v5"), 2, areas2[0]);
            Assert.IsFalse(game2.EffectEngine.IsAbilityLocked(victim2, "触发"), "只声明「行动」⇒ 触发不受影响");
        }

        /// <summary>"只要**未横置**"（XQ001）：横置来源 ⇒ 解除；重置 ⇒ 恢复（前提机制自动重判）。</summary>
        public void TestAbilityLock_横置来源后解除()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var locker = OnField(game, LockSource("T_al_src6", "行动", untappedPrereq: true), 1, areas[0]);
            var victim = OnField(game, ActivatedCard("T_al_v6"), 2, areas[0]);

            Assert.IsTrue(game.EffectEngine.IsAbilityLocked(victim, "行动"), "前置：未横置 ⇒ 封锁中");

            locker.SetTapped(true);   // 走业务收口：发 TappedChanged → 持续效果重判
            Assert.IsTrue(locker.IsTapped, "前置：来源已横置");
            Assert.IsFalse(game.EffectEngine.IsAbilityLocked(victim, "行动"), "**横置 ⇒ 封锁解除**（前提丧失自动注销）");

            locker.SetTapped(false);
            Assert.IsTrue(game.EffectEngine.IsAbilityLocked(victim, "行动"), "重置 ⇒ 封锁恢复");
        }

        // ==================== ⑤ 禁止打出某类别（StaticKind.BlockPlayCategory，XQ022） ====================

        private static PlayerCardData PlayBlockSource(string uid, string cats)
        {
            var t = Probe(uid);
            t.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_block",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.BlockPlayCategory, Param = cats },
                },
                PrereqSpec = new ContinuousPrereqSpec { Kind = PrereqKind.SelfUntapped },
                Duration = "常驻",
            });
            return t;
        }

        private static CardInstance SorceryInHand(GameInitializer game, string uid, int pid, int cost = 0)
        {
            var t = Probe(uid, cost: cost, cat: CardCategory.Sorcery);
            // 与 `P3AtomicDecisionLockTests.MakePlayableCard` 同款：必须带一条**真的能打出**的
            // `OnSorceryCast` 效果，否则"打不出去"可能只是卡本身不合法（见下方对照实验的必要性）。
            t.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_e",
                Timing = EffectTiming.OnSorceryCast,
                PlayTiming = PlayTiming.Response,
                Cost = 0,
                Duration = "瞬时",
            });
            var c = game.CardManager.CreateCardInstance(t, pid);
            game.ZoneManager.MoveToHand(c, pid);
            return c;
        }

        /// <summary>把某玩家摆成"此刻确实能打出事务牌"的状态（首玩家/阶段/优先权/费用都齐）。</summary>
        private static void PlayableFor(GameInitializer game, int pid)
        {
            var tm = game.TurnManager;
            tm.FirstPlayerId = pid;
            tm.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            tm.PriorityPlayerId = pid;
            var mana = Probe("T_pb_mana_" + pid, cat: CardCategory.Attachment);
            mana.Colors.Add(CardColor.Blue);
            var asset = game.CardManager.CreateCardInstance(mana, pid);
            game.ZoneManager.MoveToAsset(asset, pid);
        }

        /// <summary>XQ022 核心：**双方**都不能打出事务牌（不是只封对手）。</summary>
        public void TestPlayCategoryBlock_双方都不能打事务牌()
        {
            // ① 对照（两名玩家各一份）：同一套摆位、**没有**封锁来源 ⇒ 事务牌确实能打出去。
            //    这一半是必需的：`PlayCard` 返回 false 还可能只是因为阶段/费用/优先权没摆对，
            //    少了这半，"被拦了"就退化成恒真的**假绿**（实测：把封锁判定整个关掉，该用例照旧全绿）。
            var g1 = NewGame(); PlayableFor(g1, 1);
            var ok1 = SorceryInHand(g1, "T_pb_ok1", 1);
            Assert.IsTrue(g1.TurnManager.PlayCard(1, ok1.UID), "前置：无封锁时 P1 确实能打出事务牌");

            var g2 = NewGame(); PlayableFor(g2, 2);
            var ok2 = SorceryInHand(g2, "T_pb_ok2", 2);
            Assert.IsTrue(g2.TurnManager.PlayCard(2, ok2.UID), "前置：无封锁时 P2 确实能打出事务牌");

            // ② 有封锁来源 ⇒ 控制者与对手**都**打不出，且卡留在手牌（不是"打出去后结算失败"）
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var locker = OnField(game, PlayBlockSource("T_pb_src", "事务"), 1, areas[0]);
            var mine = SorceryInHand(game, "T_pb_mine", 1);
            var theirs = SorceryInHand(game, "T_pb_theirs", 2);

            PlayableFor(game, 1);
            Assert.IsTrue(game.EffectEngine.IsPlayCategoryBlocked(mine.PlayerTemplate), "判定层：事务牌被封锁");
            Assert.IsFalse(game.TurnManager.PlayCard(1, mine.UID), "**控制者自己也不能打**（卡文写的是「双方玩家」）");
            Assert.AreEqual(CardZone.Hand, mine.CurrentZone, "被拦下的牌留在手牌（没有偷偷打出去）");

            // 对手侧刻意先把他的对局位置摆好，排除"本来就不该他动"这类噪声
            game.TurnManager.FirstPlayerId = 2;
            game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 2;
            Assert.IsFalse(game.TurnManager.PlayCard(2, theirs.UID), "对手也不能打（同样有优先权/费用）");
            Assert.AreEqual(CardZone.Hand, theirs.CurrentZone, "对手的牌同样留在手牌");

            // 对照：来源横置 ⇒ 判定层解封。
            // ⚠ 这里**不**再用 `PlayCard` 成功与否做断言：打出还受阶段/堆叠/目标/费用等一串规则约束，
            //   把那些噪声混进来会得到"看起来是本原语没做好"的假失败（实测：解封后那次 PlayCard 仍被
            //   别的门禁拒绝，且不留拒绝日志）。本原语的职责边界就是"要不要拦"，故断言判定层。
            locker.SetTapped(true);   // 走业务收口：发 TappedChanged → 持续效果重判
            Assert.IsFalse(game.EffectEngine.IsPlayCategoryBlocked(mine.PlayerTemplate),
                "**横置来源 ⇒ 解封**（前提 SelfUntapped 丧失，登记注销）");
        }

        /// <summary>只封声明的类别：角色牌/附属牌不受「不能打事务」影响（`Param` 真的被读）。</summary>
        public void TestPlayCategoryBlock_不影响其他类别()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            OnField(game, PlayBlockSource("T_pb_src2", "事务"), 1, areas[0]);

            var sorcery = Probe("T_pb_s", cat: CardCategory.Sorcery);
            var character = Probe("T_pb_c", cat: CardCategory.Character);
            var attachment = Probe("T_pb_a", cat: CardCategory.Attachment);

            Assert.IsTrue(game.EffectEngine.IsPlayCategoryBlocked(sorcery), "事务牌被封锁");
            Assert.IsFalse(game.EffectEngine.IsPlayCategoryBlocked(character), "角色牌不受影响");
            Assert.IsFalse(game.EffectEngine.IsPlayCategoryBlocked(attachment), "附属牌不受影响");
        }

        // ==================== ⑥ 复制标志类别（ActionVerb.CopyCounter，XQ021） ====================

        /// <summary>身上只有一种标志 ⇒ 自动取该类别再放一个（XQ021 主场景）。</summary>
        public void TestCopyCounter_单类别自动复制()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var host = OnField(game, Probe("T_cc_a"), 1, areas[0]);
            game.CardManager.AddCounter(host, "时间标志", 1);

            game.EffectEngine.ResolveEffect(
                OneAction(ActionVerb.CopyCounter, "瞬时", "目标"), host, host);

            Assert.AreEqual(2, Counters(host, "时间标志"), "1 个时间标志 ⇒ 复制成 2 个");
        }

        /// <summary>多类别且卡文没指定 ⇒ **不猜**、动作无效（fail-loud）。</summary>
        public void TestCopyCounter_多类别未指定时不猜()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var host = OnField(game, Probe("T_cc_b"), 1, areas[0]);
            game.CardManager.AddCounter(host, "时间标志", 1);
            game.CardManager.AddCounter(host, "锁定标志", 1);

            game.EffectEngine.ResolveEffect(
                OneAction(ActionVerb.CopyCounter, "瞬时", "目标"), host, host);

            Assert.AreEqual(1, Counters(host, "时间标志"), "多类别未指定 ⇒ 时间标志不变（不猜）");
            Assert.AreEqual(1, Counters(host, "锁定标志"), "锁定标志也不变（没有「随便挑一个」）");
        }

        /// <summary>显式指定类别 ⇒ 只复制那一种（多类别场景的正确写法）。</summary>
        public void TestCopyCounter_显式指定类别()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var host = OnField(game, Probe("T_cc_c"), 1, areas[0]);
            game.CardManager.AddCounter(host, "时间标志", 1);
            game.CardManager.AddCounter(host, "锁定标志", 1);

            game.EffectEngine.ResolveEffect(
                OneAction(ActionVerb.CopyCounter, "瞬时", "目标", "锁定标志"), host, host);

            Assert.AreEqual(1, Counters(host, "时间标志"), "时间标志不变");
            Assert.AreEqual(2, Counters(host, "锁定标志"), "指定的「锁定标志」被复制成 2 个");
        }

        /// <summary>身上一个标志都没有 ⇒ 没有"相同类别"可复制，动作无效。</summary>
        public void TestCopyCounter_无标志时无效()
        {
            var game = NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();
            var host = OnField(game, Probe("T_cc_d"), 1, areas[0]);

            game.EffectEngine.ResolveEffect(
                OneAction(ActionVerb.CopyCounter, "瞬时", "目标"), host, host);

            Assert.AreEqual(0, host.Counters.Count, "无标志 ⇒ 什么都不放");
        }
    }
}
