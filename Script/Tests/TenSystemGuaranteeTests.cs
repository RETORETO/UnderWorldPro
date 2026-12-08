using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【SYS 系统保证·2026-11-24】《卡文落地十问 · 系统保证实施方案》的共享验收。
    ///
    /// 纪律：每个用例都走**真实卡模板 + 真实生产入口**，断言的是"共享路径保证"（不是某张卡的特判）；
    /// 决策经 `ChoiceProbe`（自答）或 `PendingGateway`（手动回包），不伪造窗口。
    ///
    /// 已覆盖：
    ///  · SYS-01 原子分段嵌套：内层释放不解锁/不开窗，最外层释放才把锁期间收集的触发**整批**派出；
    ///  · SYS-01 结算会话：效果链未跑完（等回包）期间"结算中"条目与卡本体的区位都不得提前清理。
    /// </summary>
    public class TenSystemGuaranteeTests : TestRunner
    {
        private static PlayerCardData Load(string pack, string uid) => JzWmFixture.Load(pack, uid);

        private static GameInitializer NewGame(int areas, out List<string> areaUids)
        {
            var g = new GameInitializer { DebugSeed = 20261124 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(new EnterAllTriggerView());
            areaUids = g.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areaUids.Count >= areas, $"应建立 {areas} 个地区（实际 {areaUids.Count}）");
            return g;
        }

        /// <summary>自答：排序窗全收；选目标/选牌取第一个合法候选；模式取第一个；其余取消（fail-closed）。</summary>
        private static ChoiceResult AutoAnswer(ChoiceRequest req)
        {
            var res = new ChoiceResult { RequestId = req.RequestId };
            switch (req.RequestKind)
            {
                case ChoiceRequest.Kind.SelectTriggerOrder:
                    for (int i = 0; i < req.OptionUids.Count; i++) res.SelectedIndices.Add(i);
                    break;
                case ChoiceRequest.Kind.SelectEffectMode:
                    res.SelectedIndices.Add(0);
                    break;
                case ChoiceRequest.Kind.SelectTarget:
                case ChoiceRequest.Kind.SelectHandCard:
                case ChoiceRequest.Kind.SelectDeckCard:
                    if (req.OptionUids != null && req.OptionUids.Count > 0) res.SelectedUid = req.OptionUids[0];
                    break;
                default:
                    res.Cancelled = true;
                    break;
            }
            return res;
        }

        private static ChoiceProbe Attach(GameInitializer g, System.Func<ChoiceRequest, ChoiceResult> answer = null)
        {
            var probe = new ChoiceProbe(null, g.EffectEngine) { Answer = answer ?? AutoAnswer };
            g.SetInputGateway(probe);
            return probe;
        }

        // ============================================================
        // SYS-01 · 原子分段嵌套
        // ============================================================
        /// <summary>
        /// 「原子操作内收集触发，**最外层**结束后整批派发」。
        ///
        /// 旧实现里 `_atomicLock` 是布尔量，任何一层收尾只要"没有模态窗/决策持锁"就置 false ⇒
        /// 内层释放会把外层的锁一起掀掉，锁期间缓冲的触发在内层就开窗（血祭支付期逐笔死亡各开一窗的同类根因）。
        /// 现在 `BeginAtomicSection/EndAtomicSection` 计数，只有归零才解锁 + 派发。
        ///
        /// 断言的三个面：锁内只收集（0 窗）；内层释放后仍持锁且仍 0 窗；最外层释放后**一个**窗列出全部三条。
        /// </summary>
        [Scenario("SCN-SYS01-ATOMIC-NESTED-RELEASE")]
        public void TestAtomic_内层释放不开窗_最外层释放首窗给全批()
        {
            var g = NewGame(4, out var areas);
            var probe = Attach(g);
            BtFixture.Action(g);
            g.PlayerManager.GrantTemporaryMana(1, 20);
            JzWmFixture.Asset(g, 1, CardColor.Red);   // JZ034 的忠诚来源

            // 观察者：JZ034「每当另一个角色死亡时」可选触发（`OnCardDied`, Forced=false）
            var dummy = JzWmFixture.Field(g, JzWmFixture.Probe("sys01-dummy", "人类"), 1, 0);
            JzWmFixture.Field(g, Load("JZ", "JZ034_zhujiyizipapaluote"), 1, 0);
            JzWmFixture.Settle(g);                    // 吃掉主祭自己的进场触发
            g.AreaManager.AddDestroyMark(areas[0]);   // 让死亡触发有合法目标地区

            var victims = new List<CardInstance>
            {
                JzWmFixture.Field(g, JzWmFixture.Probe("sys01-a", "人类"), 1, 1),
                JzWmFixture.Field(g, JzWmFixture.Probe("sys01-b", "人类"), 1, 2),
                JzWmFixture.Field(g, JzWmFixture.Probe("sys01-c", "人类"), 1, 3),
            };
            probe.Records.Clear();

            var tm = g.TurnManager;
            Assert.AreEqual(0, tm.AtomicSectionDepth, "前置：不在任何原子分段内");

            // ① 外层分段＝"一次操作"：期间三笔死亡（真实死亡入口）只收集，不开窗
            tm.BeginAtomicSection();
            Assert.AreEqual(1, tm.AtomicSectionDepth);
            Assert.IsTrue(tm.IsAtomicLocked, "进入分段即持锁");
            foreach (var v in victims)
                g.CardManager.ResolveDeath(v, CardManager.DeathCause.Sacrifice);
            foreach (var v in victims)
                Assert.AreEqual(CardZone.Graveyard, v.CurrentZone, $"牺牲品 {v.UID} 必须真的死亡");
            Assert.AreEqual(0, OrderWindows(probe), "★锁期间只收集触发，不得开排序窗");

            // ② 内层分段＝"嵌套操作"（如外层付费段里的一次结算/取目标）：其释放不得解锁、不得开窗
            tm.BeginAtomicSection();
            Assert.AreEqual(2, tm.AtomicSectionDepth);
            tm.ReleaseAtomicAndFlushTriggers();
            Assert.AreEqual(1, tm.AtomicSectionDepth, "内层释放只递减本层计数");
            Assert.IsTrue(tm.IsAtomicLocked, "★内层释放后外层仍持锁");
            Assert.AreEqual(0, OrderWindows(probe), "★内层释放不得把锁期间收集的触发派发出去");

            // ③ 最外层释放：解锁 + 把三笔死亡收集到的触发**一次性**派出
            tm.ReleaseAtomicAndFlushTriggers();
            Assert.AreEqual(0, tm.AtomicSectionDepth);
            Assert.IsFalse(tm.IsAtomicLocked, "最外层释放后应解锁");
            var windows = probe.Records.Where(r => r.Kind == ChoiceRequest.Kind.SelectTriggerOrder).ToList();
            Assert.AreEqual(1, windows.Count,
                $"★最外层释放只开**一个**排序窗（实际 {windows.Count} 个：{probe}）");
            Assert.AreEqual(3, windows[0].OptionCount,
                $"★同一个排序窗必须一次列出全部三条触发（实际候选 {windows[0].OptionCount}）");
        }

        /// <summary>固定索引的随机源：混乱落点「随机池」恒取指定下标（可复现地验"跨入/跨出"）。</summary>
        private sealed class FixedIndexRng : Script.Game.IRandomSource
        {
            private readonly int _index;
            public FixedIndexRng(int index) { _index = index; }
            public int Next(int maxExclusive) => maxExclusive <= 0 ? 0 : System.Math.Min(_index, maxExclusive - 1);
            public int Next(int minInclusive, int maxExclusive)
                => minInclusive + (maxExclusive <= minInclusive ? 0 : System.Math.Min(_index, maxExclusive - minInclusive - 1));
            public void Shuffle<T>(IList<T> list) { }   // 本用例不依赖洗牌
        }

        /// <summary>【死】领域角色：只给领域（`Cost=0`，现身按印刷费用支付，负值会被判"模板异常"）。</summary>
        private static CardInstance DeathDomainCharacter(GameInitializer g, int pid)
        {
            var t = JzWmFixture.Probe("sys02-death", "人类");
            t.Cost = 0;
            t.MagicDomains = new Godot.Collections.Array<MagicDomain> { MagicDomain.Death };
            // 「混乱」：模板层持续授予（与 LC004 同款写法）⇒ 现身落点由混乱决定
            t.EffectDataList.Add(new EffectData
            {
                EffectId = "sys02_probe_confusion",
                CardText = "混乱",
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                Duration = "常驻",
                ContinuousGrants = new Godot.Collections.Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = ConfusionEntryRule.Keyword, Amount = 1 },
                },
            });
            var c = g.CardManager.CreateCardInstance(t, pid);
            g.ZoneManager.MoveToHand(c, pid);
            Assert.IsTrue(c.MagicDomains != null && c.MagicDomains.Contains(MagicDomain.Death),
                "前置：【死】领域角色");
            return c;
        }

        // ============================================================
        // SYS-02 · 现身按**最终**地区处理
        // ============================================================
        /// <summary>
        /// 「现身按最终落点计算入区规则」。
        ///
        /// 混乱会把现身落点改到别的地区（`ConfusionEntryRule`）。JZ017「所有本地区的【死】角色获得迟缓」
        /// 是**按地区取范围**的光环 ⇒ 迟缓必须按**改判后的落点**判定：
        ///  · 跨入光环区 ⇒ 必须横置（旧实现用旧落点算光环，不横置）；
        ///  · 跨出光环区 ⇒ 不得横置（旧实现留着旧落点的授予，仍横置）。
        /// `MoveToArea`（改区式进场）的顺序本来就是"落点→`FireMoved`重算→迟缓"，本用例锁的是
        /// **现身**这条原地翻正路径与它一致。
        /// </summary>
        [Scenario("SCN-SYS02-CONFUSION-FINAL-AREA-SLOW")]
        public void TestJZ017_混乱现身按最终地区确定迟缓()
        {
            // ① 跨入：暗藏在 areas[1]（无光环），混乱掷向 areas[0]（JZ017 所在）⇒ 必须横置
            {
                var g = NewGame(3, out var areas);
                Attach(g);
                BtFixture.Action(g);
                g.PlayerManager.GrantTemporaryMana(1, 10);
                JzWmFixture.Field(g, Load("JZ", "JZ017_yuehuadujiaoshou"), 1, 0);

                var death = DeathDomainCharacter(g, 1);
                Assert.IsTrue(g.PlayerActionService.DeployCovert(1, death.UID, areas[1]), "暗藏派遣应成功");
                Assert.AreEqual(areas[1], death.ZoneDetailId, "前置：暗藏在无光环的地区");
                Assert.IsFalse(death.IsTapped, "前置：暗藏不被光环覆盖（背面不参与持续效果）");

                g.TurnManager.SetRandomSource(new FixedIndexRng(0));   // 随机池首项＝areas[0]
                g.CardManager.RevealCard(death);
                JzWmFixture.Settle(g);

                Assert.IsFalse(death.IsCovert, "应已翻正");
                Assert.AreEqual(areas[0], death.ZoneDetailId, "混乱必须把落点改到 areas[0]");
                Assert.IsTrue(death.IsTapped,
                    "★跨入光环区：迟缓必须按**最终**地区授予（旧实现用旧落点算光环 ⇒ 不横置）");
            }

            // ② 跨出：暗藏在 areas[0]（有光环），混乱掷向 areas[1] ⇒ 不得横置
            {
                var g = NewGame(3, out var areas);
                Attach(g);
                BtFixture.Action(g);
                g.PlayerManager.GrantTemporaryMana(1, 10);
                JzWmFixture.Field(g, Load("JZ", "JZ017_yuehuadujiaoshou"), 1, 0);

                var death = DeathDomainCharacter(g, 1);
                Assert.IsTrue(g.PlayerActionService.DeployCovert(1, death.UID, areas[0]), "暗藏派遣应成功");
                Assert.AreEqual(areas[0], death.ZoneDetailId, "前置：暗藏在光环地区");

                g.TurnManager.SetRandomSource(new FixedIndexRng(1));   // 随机池第二项＝areas[1]
                g.CardManager.RevealCard(death);
                JzWmFixture.Settle(g);

                Assert.IsFalse(death.IsCovert, "应已翻正");
                Assert.AreEqual(areas[1], death.ZoneDetailId, "混乱必须把落点改到 areas[1]");
                Assert.IsFalse(death.IsTapped,
                    "★跨出光环区：最终地区不授迟缓（旧实现留着旧落点的授予 ⇒ 仍误横置）");
            }
        }

        // ============================================================
        // SYS-03a · 非手牌打出：权威资格、提交复检、撤权
        // ============================================================
        /// <summary>
        /// 「非手牌来源共用权威资格、座位投影、操作入口及提交复检」。
        ///
        /// JZ052 大维齐尔迈哈穆德：「你可以从墓地中正面打出【死】领域的角色牌」。
        ///  · 合法确认：从墓地正面打出 JZ049（真实【死】角色）⇒ 只提交一次、真扣费、真入堆栈；
        ///  · 待选不提交（面板取消/没给落点）：查询资格不改变任何状态，未提交则**不扣费、不入栈**；
        ///  · 撤权（来源许可离场）：资格立刻为假，提交被拒，且不产生任何副作用。
        /// </summary>
        [Scenario("SCN-SYS03A-GRAVE-PLAY-PERMISSION")]
        public void TestJZ052_墓地面板待选取消与撤权均不入栈()
        {
            var g = NewGame(2, out var areas);
            Attach(g);
            BtFixture.Action(g);
            g.PlayerManager.GrantTemporaryMana(1, 10);
            // JZ049 需要【黑色】忠诚 2 ⇒ 两张（忠诚只按资产区颜色计数）
            JzWmFixture.Asset(g, 1, CardColor.Black, MagicDomain.Death);
            JzWmFixture.Asset(g, 1, CardColor.Black, MagicDomain.Death);

            var vizier = JzWmFixture.Field(g, Load("JZ", "JZ052_daweiqiermaihamude"), 1, 0);
            JzWmFixture.Settle(g);

            // 两张真实【死】角色：一张用于合法确认，一张用于"未提交/撤权"反例
            var playable = g.CardManager.CreateCardInstance(Load("JZ", "JZ049_panshanxingshi"), 1);
            g.ZoneManager.MoveToGraveyard(playable, 1);
            var pending = g.CardManager.CreateCardInstance(Load("JZ", "JZ049_panshanxingshi"), 1);
            g.ZoneManager.MoveToGraveyard(pending, 1);

            // ① 合法确认：权威资格成立 ⇒ 提交成功、真扣费、卡离开墓地
            bool ok;
            string why;
            ok = g.TurnManager.CanPlayFromGraveyardNow(playable, out why);
            Assert.IsTrue(ok, $"★墓地许可应使【死】角色可从墓地打出（判据理由：{why}）");
            int manaBefore = g.PlayerManager.GetAvailableMana(1);
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, playable.UID, areas[0], null),
                "★合法确认必须打出成功");
            Assert.AreNotEqual(CardZone.Graveyard, playable.CurrentZone, "打出的牌必须离开墓地（只提交一次）");
            Assert.AreEqual(manaBefore - playable.PlayerTemplate.Cost, g.PlayerManager.GetAvailableMana(1),
                "费用只扣一次");
            JzWmFixture.Settle(g);

            // ② 待选阶段（面板打开/高亮/取消）不得产生副作用：资格查询是纯查询
            int manaMid = g.PlayerManager.GetAvailableMana(1);
            int stackMid = g.StackManager.Entries.Count;
            Assert.IsTrue(g.TurnManager.CanPlayFromGraveyardNow(pending, out why), "前置：第二张同样有资格");
            Assert.AreEqual(manaMid, g.PlayerManager.GetAvailableMana(1), "查看资格不得扣费");
            Assert.AreEqual(stackMid, g.StackManager.Entries.Count, "查看资格不得入栈");
            Assert.AreEqual(CardZone.Graveyard, pending.CurrentZone, "查看资格不得改变区位");

            // ③ 反例·其他领域：JZ012 是【星空】角色 ⇒ 同一许可不覆盖，提交被拒且无副作用
            var starChar = g.CardManager.CreateCardInstance(Load("JZ", "JZ012_tiexinlvban"), 1);
            g.ZoneManager.MoveToGraveyard(starChar, 1);
            Assert.IsFalse(g.TurnManager.CanPlayFromGraveyardNow(starChar, out why),
                "★许可只覆盖【死】领域角色（JZ012 是【星空】⇒ 无资格）");
            Assert.IsFalse(g.PlayerActionService.PlayCard(1, starChar.UID, areas[0], null),
                "★无资格来源必须被权威入口拒绝");
            Assert.AreEqual(CardZone.Graveyard, starChar.CurrentZone, "被拒后仍在墓地");
            Assert.AreEqual(manaMid, g.PlayerManager.GetAvailableMana(1), "被拒不得扣费");
            Assert.AreEqual(stackMid, g.StackManager.Entries.Count, "被拒不得入栈");

            // ④ 反例·敌方墓地：p2 墓地的【死】角色不受 p1 的许可
            var enemyDead = g.CardManager.CreateCardInstance(Load("JZ", "JZ049_panshanxingshi"), 2);
            g.ZoneManager.MoveToGraveyard(enemyDead, 2);
            Assert.IsFalse(g.TurnManager.CanPlayFromGraveyardNow(enemyDead, out why),
                "★敌方墓地的牌不在本许可范围内");

            // ⑤ 撤权：许可来源离场 ⇒ 资格立刻为假，提交被拒且无副作用
            g.CardManager.MoveCardToGraveyard(vizier);
            Assert.IsFalse(g.TurnManager.CanPlayFromGraveyardNow(pending, out why),
                "★许可来源离场后资格必须撤回");
            Assert.IsFalse(g.PlayerActionService.PlayCard(1, pending.UID, areas[0], null),
                "★撤权后提交必须被拒（不能凭旧授权打出）");
            Assert.AreEqual(CardZone.Graveyard, pending.CurrentZone, "撤权被拒后仍在墓地");
            Assert.AreEqual(manaMid, g.PlayerManager.GetAvailableMana(1), "撤权被拒不得扣费");
            Assert.AreEqual(stackMid, g.StackManager.Entries.Count, "撤权被拒不得入栈");
        }

        // ============================================================
        // SYS-04 · 已锁对象与动作实际结果
        // ============================================================
        /// <summary>
        /// 「显式对象失效时返回不执行或契约定义的结果；**保持未声明对象的既有默认值**」。
        ///
        /// `PlaceCounter` 的对象写 `"目标"` = 显式声明了对象。目标在结算时为空（丢失/未解析）⇒
        /// 本动作不执行（`NotPerformed`），**不得回落到来源自身**——旧实现 `target ?? source`
        /// 会把"目标没了"静默变成"给来源放标志"，还会让从属段以为前段成功。
        /// 未声明对象（缺省＝`自身`）的默认值保持不变，由第二条正例对照。
        /// </summary>
        [Scenario("SCN-SYS04-PLACECOUNTER-NO-FALLBACK")]
        public void TestPlaceCounter_显式目标丢失不写到来源()
        {
            var g = NewGame(2, out var areas);
            Attach(g);
            BtFixture.Action(g);

            var src = JzWmFixture.Field(g, JzWmFixture.Probe("sys04-src", "人类"), 1, 0);
            var tgt = JzWmFixture.Field(g, JzWmFixture.Probe("sys04-tgt", "人类"), 1, 1);
            var ability = new EffectData
            {
                EffectId = "sys04_place_counter_target",
                Timing = EffectTiming.CharacterActivated,
                ActivateWindow = "行动",
                Cost = 0,
                Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = false },
                Actions = new Godot.Collections.Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Godot.Collections.Array<string> { "锁定标志", "1", "目标" },
                    },
                },
            };
            src.PlayerTemplate.EffectDataList.Add(ability);

            // ① 显式目标在结算时为空 ⇒ 不执行、更不写到来源
            Assert.IsTrue(g.EffectEngine.ActivateAbility(src, ability, null, -1, null, null),
                "无卡片目标也应允许发动（本动作为『目标丢失』的取样场景）");
            JzWmFixture.Settle(g);
            Assert.AreEqual(0, Counters(src, "锁定标志"),
                "★显式目标丢失 ⇒ 不得回落到来源自身（旧实现写在这里）");
            Assert.AreEqual(0, Counters(tgt, "锁定标志"), "目标本来就没收到标志");

            // ② 正例对照：真实目标 ⇒ 只写到目标，来源仍为 0
            Assert.IsTrue(g.EffectEngine.ActivateAbility(src, ability, tgt, -1, null, null),
                "有真实目标时应能发动");
            JzWmFixture.Settle(g);
            Assert.AreEqual(1, Counters(tgt, "锁定标志"), "标志必须写在显式目标上");
            Assert.AreEqual(0, Counters(src, "锁定标志"), "来源不得被写入");
        }

        // ============================================================
        // SYS-05b · 地区状态变化触发持续效果重算
        // ============================================================
        /// <summary>
        /// 「地区状态变化触发持续效果重算」——重算挂在**共享写点**，不是某个动词的收尾。
        ///
        /// JZ032 癫狂的先知「持续：若位于**已毁灭的地区**，则获得［黑星］［黑星］和声望」。
        /// 旧实现只有 `DestroyArea` 动词自己补 `ReevaluatePrereqs` ⇒ 从别的入口放下毁灭标志时
        /// （PM 命令 / 卡侧直调 / 装配代码）会出现"标志在、属性没变"。本用例直接调
        /// `AreaManager.AddDestroyMark`（唯一写点、绕开动词）验证，并验证移出/移入都即时重算。
        /// </summary>
        [Scenario("SCN-SYS05-AREA-DESTROY-RECOMPUTE")]
        public void TestJZ032_毁灭状态变化即时重算()
        {
            var g = NewGame(3, out var areas);
            Attach(g);
            var prophet = JzWmFixture.Field(g, Load("JZ", "JZ032_diankuangdexianzhi"), 1, 0);
            JzWmFixture.Settle(g);

            Assert.IsFalse(prophet.HasIcon("黑星"), "前置：地区未毁灭 ⇒ 没有［黑星］");
            Assert.AreEqual(0, prophet.GetAttribute("势力"), "前置：势力 0");

            // ① 共享写点（**不经过** `DestroyArea` 动词）放下毁灭标志 ⇒ 持续前提必须立刻重算
            Assert.IsTrue(g.AreaManager.AddDestroyMark(areas[0]), "毁灭标志应真的被写入");
            Assert.IsTrue(prophet.HasIcon("黑星"),
                "★从共享写点放下毁灭标志后，'若位于已毁灭地区'的前提必须立刻生效（不能等某个动词来补重算）");
            Assert.AreEqual(2, prophet.GetAttribute("势力"), "两个［黑星］＝势力 +2（图标与数值两个通道）");

            // ② 离开展毁地区（场上机动）⇒ 前提失效，授予撤销
            g.ZoneManager.MoveToArea(prophet, areas[1], 1);
            JzWmFixture.Settle(g);
            Assert.AreEqual(areas[1], prophet.ZoneDetailId, "前置：已移动到另一地区");
            Assert.IsFalse(prophet.HasIcon("黑星"), "★离开已毁灭地区 ⇒ 授予必须撤销");
            Assert.AreEqual(0, prophet.GetAttribute("势力"), "势力随之归零");

            // ③ 新地区被毁灭 ⇒ 立刻重新获得
            Assert.IsTrue(g.AreaManager.AddDestroyMark(areas[1]), "第二个地区毁灭标志写入");
            Assert.IsTrue(prophet.HasIcon("黑星"), "★所在地区毁灭 ⇒ 立刻重新获得（同一共享写点）");
        }

        // ============================================================
        // SYS-06 · 检索顺序与双端展示
        // ============================================================
        /// <summary>
        /// 「检索按声明顺序执行，只向有权观察者呈现应展示的选中牌」。
        ///
        /// WM077 智囊团「…寻找一张策略、计划或阴谋牌，**将你的牌库洗牌，然后展示该牌**并将其置于你的牌库顶」：
        /// 顺序是 **先洗牌 → 再展示 → 最后置顶**。
        ///  · 展示事件发生时，逆序桩已洗牌，所选牌仍在牌库并且尚未置顶；
        ///  · 结算完成后该牌必须是**牌库顶**（`PeekDeckOf(…,1)[0]`）。
        /// 展示只对"确实被选中的那一张"发生（本条同时守住"不泄漏候选"）。
        /// </summary>
        [Scenario("SCN-SYS06-SEARCH-SHUFFLE-REVEAL-TOP")]
        public void TestWM077_先洗牌再展示最后置顶()
        {
            var g = NewGame(2, out var areas);
            Attach(g);
            BtFixture.Action(g);
            var bus = UiNotificationBus.Instance;
            Assert.IsNotNull(bus, "应有 UI 通知总线");

            var first = g.CardManager.CreateCardInstance(JzWmFixture.Probe("wm077_order_first"), 1);
            var plan = g.CardManager.CreateCardInstance(Load("BH", "BH032_jihuachuangshiji"), 1);
            var last = g.CardManager.CreateCardInstance(JzWmFixture.Probe("wm077_order_last"), 1);
            var deckBefore = new[] { first, plan, last };
            foreach (var card in deckBefore) g.ZoneManager.MoveToDeckBottom(card, 1, false);
            g.DeckManager.SetDeckPlayer1(deckBefore.ToList());
            g.DeckManager.Initialize(g.CardManager, new WmFeedbackD5Tests.FixedShuffleRng());

            var advisor = JzWmFixture.Field(g, Load("WM", "WM077_zhinangtuan"), 1, 0);
            JzWmFixture.Settle(g);
            advisor.AddCounter("时间标志", 1);   // 发动代价：移除一个时间标志

            CardZone? zoneAtReveal = null;
            List<CardInstance> deckAtReveal = null;
            var revealed = new List<string>();
            System.Action<CardInstance, int> onRevealed = (card, by) =>
            {
                if (card == null) return;
                revealed.Add(card.UID);
                if (card == plan)
                {
                    zoneAtReveal = card.CurrentZone;
                    deckAtReveal = g.TurnManager.GetDeckOf(1).ToList();
                }
            };
            bus.CardRevealed += onRevealed;
            try
            {
                var ability = BtFixture.Effect(advisor, "WM077_2_RemoveMarkerSearchToDeckTop");
                Assert.IsTrue(g.EffectEngine.ActivateAbility(advisor, ability, null, -1, null, null),
                    "WM077 的检索行动应能发动（代价＝时间标志 1 已在卡上）");
                JzWmFixture.Settle(g);
            }
            finally
            {
                bus.CardRevealed -= onRevealed;
            }

            Assert.AreEqual(CardZone.Deck, zoneAtReveal,
                $"★展示必须发生在置顶之前：展示那一刻该牌仍在牌库（实际 {zoneAtReveal?.ToString() ?? "未收到展示事件"}）");
            Assert.AreEqual(1, revealed.Count, $"★只展示被选中的那一张（实际展示 {revealed.Count} 张：{string.Join(",", revealed)}）");
            Assert.IsTrue(deckAtReveal.SequenceEqual(deckBefore.Reverse()), "WM077 必须先洗牌，再展示仍在牌库中间的牌");
            Assert.IsTrue(g.TurnManager.GetDeckOf(1).SequenceEqual(new[] { plan, last, first }),
                "WM077 展示后置顶所选牌，其余牌保持已洗好的牌序");
        }

        private static int Counters(CardInstance c, string marker)
            => c != null && c.Counters != null && c.Counters.TryGetValue(marker, out var n) ? n : 0;

        private static int OrderWindows(ChoiceProbe probe)
            => probe.Records.Count(r => r.Kind == ChoiceRequest.Kind.SelectTriggerOrder);

        // ============================================================
        // SYS-01 · 结算会话：真实完成一次才清理区位与展示
        // ============================================================
        /// <summary>
        /// 「结算会话真正完成后才清区位与展示」。
        ///
        /// XQ044 随风入梦（事务卡，结算内检索 → 等回包）：效果链挂在检索窗上时，
        /// 条目仍在"结算中"展示槽、卡本体仍在 `CardZone.Stack`；期间连续下发多份快照（时间过去、
        /// 淡出时长早已超过）都不得提前淡出或送墓；回包续算真正跑完，两者才一起收掉。
        /// </summary>
        [Scenario("SCN-SYS01-SETTLEMENT-NO-EARLY-CLEANUP")]
        public void TestSettlement_连续回包期间不提前淡出或送墓()
        {
            var g = NewGame(2, out var areas);
            var gw = TestGateway.InstallAny(g, new PendingGateway());
            BtFixture.Action(g);
            g.PlayerManager.GrantTemporaryMana(1, 10);
            // XQ044 需要【紫色】忠诚 2 ⇒ 两张紫色资产（忠诚按资产区颜色计数，不会读手牌/场上）
            JzWmFixture.Asset(g, 1, CardColor.Purple, MagicDomain.Mind);
            JzWmFixture.Asset(g, 1, CardColor.Purple, MagicDomain.Mind);

            var host = JzWmFixture.Field(g, JzWmFixture.Probe("sys01-host", "人类"), 1, 0);
            // 牌库里放一张【梦境】牌：检索窗的候选（也是"只展示已提交的选中对象"的取样点）
            var dream = g.CardManager.CreateCardInstance(Load("XQ", "XQ041_qidizhimeng"), 1);
            g.ZoneManager.MoveToDeckBottom(dream, 1, false);

            var sorcery = g.CardManager.CreateCardInstance(Load("XQ", "XQ044_suifengrumeng"), 1);
            g.ZoneManager.MoveToHand(sorcery, 1);

            // 目标在打出时预选（结算内的"选牌库"才是要等回包的那一步）
            Assert.IsTrue(g.PlayerActionService.PlayCard(1, sorcery.UID, null, host.UID),
                "XQ044 应能打出（费用 2 ＋ 紫色/心灵忠诚已备）");
            Assert.AreEqual(CardZone.Stack, sorcery.CurrentZone, "打出后卡本体应在堆叠区");

            // 结算：检索窗挂起（真实网关未回包）
            JzWmFixture.Invoke(g, "ResolveStackTop");
            Assert.IsTrue(gw.PendingCount >= 1, "检索必须真的挂起等回包（否则本用例测不到等待期）");
            Assert.AreEqual(ChoiceRequest.Kind.SelectDeckCard, gw.PendingRequestAt(0).RequestKind,
                "挂起的应是检索选牌窗");

            // ① 等待期：条目仍在"结算中"展示槽，卡本体仍在堆叠区
            Assert.IsNotNull(g.StackManager.Resolving, "★效果链未跑完 ⇒ 结算中条目必须仍展示（不得提前淡出）");
            Assert.AreEqual(CardZone.Stack, sorcery.CurrentZone, "★效果链未跑完 ⇒ 卡本体不得提前送墓");

            // ② 连续下发多份快照（"连续回包期间"的时间流逝）：状态不得变化
            for (int i = 0; i < 3; i++)
            {
                g.TurnManager.NotifyResolutionSettled();
                Assert.IsNotNull(g.StackManager.Resolving, $"第 {i + 1} 份快照后仍应展示结算中条目");
                Assert.AreEqual(CardZone.Stack, sorcery.CurrentZone, $"第 {i + 1} 份快照后卡本体仍应在堆叠区");
            }

            // ③ 回包续算：真正跑完才清理（区位 → 墓地，展示 → 摘除）
            gw.AnswerAt(0, dream.UID);
            Assert.IsNull(g.StackManager.Resolving, "会话真正完成后才摘掉结算中条目");
            Assert.AreEqual(CardZone.Graveyard, sorcery.CurrentZone, "事务卡在整条效果链结束后才送墓");
            Assert.AreEqual(CardZone.SealedZone, dream.CurrentZone, "检索到的梦境牌应封印到目标角色上（真实结算证据）");
            Assert.AreEqual(host.UID, dream.SealedBy?.UID, "封印宿主应是打出时选定的目标");
        }
    }
}
