using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【LC·护卫 N·2026-11-07】战斗对抗伤害分配的「护卫」约束。
    ///
    /// 用户 2026-11-07 拍板的口径（真源＝《原语需求-LC》§二「护卫 N」行）：
    ///  · **A 保护型**：对手分配战斗伤害时须先把每个护卫目标分满各自 N 点，才能分给别人；
    ///  · **只约束伤害**：创伤可以无视护卫分配，且创伤划转出来的点数**不计入**护卫需求；
    ///  · **横置也生效**：只要在争夺区就拦（与"参与战斗＝未横置"的口径不同）；
    ///  · **不互锁**：护卫卡自己能无限收伤害，且不能承伤的护卫不进判据集合。
    ///
    /// 三层覆盖（每层都带可鉴别负例）：
    ///  ① 纯函数判据 `GuardAllocationRule`（唯一判据实现，UI 与服务端都读它）；
    ///  ② 关键词 `KeywordEffects.Guard(N)` 走属性通道；
    ///  ③ `CombatManager.GuardNeeds` 的收集口径 + 服务端整批复检（端到端）。
    /// </summary>
    public class LCGuardAllocationTests : TestRunner
    {
        // ==================== 夹具 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261107 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            return game;
        }

        private static PlayerCardData Probe(string uid, CardCategory cat = CardCategory.Character,
            int cost = 1, int defense = 3, params string[] subs)
        {
            var t = new PlayerCardData
            {
                UID = uid,
                CardName = "探针_" + uid,
                Cost = cost,
                CategoryFlag = cat,
                Strength = 0,
                Defense = defense,
            };
            foreach (var s in subs ?? System.Array.Empty<string>()) t.SubCategories.Add(s);
            t._effectsInjected = true;
            return t;
        }

        private static CardInstance OnField(GameInitializer game, PlayerCardData tpl, int pid, string area)
        {
            var c = game.CardManager.CreateCardInstance(tpl, pid);
            game.ZoneManager.MoveToArea(c, area, pid);
            return c;
        }

        private static string FirstArea(GameInitializer game)
            => game.AreaManager.GetOrderedAreaUids()[0];

        /// <summary>按 uid 读请求里的护卫需求（不依赖 OptionUids 的排列顺序）。</summary>
        private static int NeedOf(Script.Net.ChoiceRequest req, string uid)
        {
            for (int i = 0; i < req.OptionUids.Count; i++)
                if (req.OptionUids[i] == uid)
                    return i < req.GuardAmounts.Count ? req.GuardAmounts[i] : -1;
            return -999;   // 不在候选里
        }

        private static System.Collections.Generic.List<string> Uids(params string[] uids)
            => new System.Collections.Generic.List<string>(uids);

        private static System.Collections.Generic.Dictionary<string, int> Map(params (string Uid, int N)[] pairs)
        {
            var d = new System.Collections.Generic.Dictionary<string, int>();
            foreach (var (u, n) in pairs) d[u] = n;
            return d;
        }

        // ==================== ① 纯函数判据 ====================

        /// <summary>没有护卫目标 ⇒ 一切照旧（旧行为逐字不变，这是"纯加"的底线）。</summary>
        public void Test护卫_无护卫时不受限制()
        {
            var uids = Uids("a", "b");
            var needs = Map(("a", 0), ("b", 0));
            var alloc = new System.Collections.Generic.Dictionary<string, int>();

            Assert.IsTrue(GuardAllocationRule.IsSatisfied(uids, needs, alloc), "没有护卫 ⇒ 恒满足");
            Assert.IsTrue(GuardAllocationRule.CanAssignDamage(uids, needs, alloc, "a"), "任何目标都可分");
            Assert.IsTrue(GuardAllocationRule.CanAssignDamage(uids, needs, alloc, "b"), "任何目标都可分");
            Assert.AreEqual(0, GuardAllocationRule.RemainingRequired(uids, needs, alloc), "无需再填");
            Assert.IsNull(GuardAllocationRule.Validate(uids, needs, alloc), "无护卫 ⇒ 校验通过");
        }

        /// <summary>护卫未填满时：只有护卫目标能收伤害（**负例**：非护卫目标必须被拒）。</summary>
        public void Test护卫_未填满时只能分给护卫()
        {
            var uids = Uids("guard", "other");
            var needs = Map(("guard", 2), ("other", 0));

            var alloc0 = new System.Collections.Generic.Dictionary<string, int>();
            Assert.IsFalse(GuardAllocationRule.IsSatisfied(uids, needs, alloc0), "护卫 0/2 ⇒ 未满足");
            Assert.IsTrue(GuardAllocationRule.CanAssignDamage(uids, needs, alloc0, "guard"),
                "护卫自己永远可以收（这正是『不互锁』的来源）");
            Assert.IsFalse(GuardAllocationRule.CanAssignDamage(uids, needs, alloc0, "other"),
                "护卫没填满 ⇒ 非护卫目标不可分（负例：漏了这条，护卫就形同虚设）");

            var alloc1 = Map(("guard", 1));
            Assert.IsFalse(GuardAllocationRule.CanAssignDamage(uids, needs, alloc1, "other"),
                "1 < 2 仍然未满足 ⇒ 还是不能分给别人（**边界**，别写成 `have > 0` 就放行）");

            var alloc2 = Map(("guard", 2));
            Assert.IsTrue(GuardAllocationRule.CanAssignDamage(uids, needs, alloc2, "other"),
                "填满 2 点 ⇒ 解除，可以分给其他目标");
        }

        /// <summary>多个护卫：**每个都要填满各自 N 点**（不是合计 ΣN 就够）。</summary>
        public void Test护卫_多个护卫各自填满()
        {
            var uids = Uids("g2", "g1", "other");
            var needs = Map(("g2", 2), ("g1", 1), ("other", 0));

            var partial = Map(("g2", 2));      // 只填满 g2（合计 2 = ΣN 不够，还差 g1 的 1）
            Assert.IsFalse(GuardAllocationRule.IsSatisfied(uids, needs, partial),
                "只填满一个护卫 ⇒ 仍未满足（负例：把判据写成『合计 ≥ ΣN』这里会假绿）");
            Assert.AreEqual(1, GuardAllocationRule.RemainingRequired(uids, needs, partial), "还差 g1 的 1 点");
            Assert.IsFalse(GuardAllocationRule.CanAssignDamage(uids, needs, partial, "other"), "仍不能分给别人");

            var full = Map(("g2", 2), ("g1", 1));
            Assert.IsTrue(GuardAllocationRule.IsSatisfied(uids, needs, full), "两个都填满 ⇒ 满足");
            Assert.IsTrue(GuardAllocationRule.CanAssignDamage(uids, needs, full, "other"), "此时可以分给别人");
        }

        /// <summary>`RemainingRequired` 求和（UI 提示文案的数值来源）。</summary>
        public void Test护卫_剩余需求求和()
        {
            var uids = Uids("g2", "g3", "other");
            var needs = Map(("g2", 2), ("g3", 3));
            Assert.AreEqual(5, GuardAllocationRule.RemainingRequired(uids, needs,
                new System.Collections.Generic.Dictionary<string, int>()), "2 + 3 = 5");

            Assert.AreEqual(2, GuardAllocationRule.RemainingRequired(uids, needs, Map(("g2", 2), ("g3", 1))),
                "g2 已满、g3 只到 1 ⇒ 还差 2");
            Assert.AreEqual(0, GuardAllocationRule.RemainingRequired(uids, needs, Map(("g2", 9), ("g3", 3))),
                "超额分配也要按 0 截断（不能出现负数剩余）");
        }

        /// <summary>服务端复检：抓到"护卫没填满却给非护卫分了"；给护卫超额则合法（不互锁）。</summary>
        public void Test护卫_服务端复检()
        {
            var uids = Uids("guard", "other");
            var needs = Map(("guard", 2), ("other", 0));

            Assert.IsNull(GuardAllocationRule.Validate(uids, needs, Map(("guard", 2), ("other", 3))),
                "护卫已填满，其余给谁都行 ⇒ 通过");
            Assert.IsNull(GuardAllocationRule.Validate(uids, needs, Map(("guard", 5))),
                "全部给护卫、还超出了它的 N ⇒ **通过**（护卫卡自己可以无限收，否则会出现死局）");
            Assert.IsNull(GuardAllocationRule.Validate(uids, needs,
                new System.Collections.Generic.Dictionary<string, int>()), "什么都不分（少分）⇒ 通过，与创伤同一条纪律");

            var bad = GuardAllocationRule.Validate(uids, needs, Map(("guard", 1), ("other", 3)));
            Assert.IsNotNull(bad, "护卫 1/2 却给 non-guard 分了 3 点 ⇒ **必须拒绝**（负例：漏了这条就越权落地）");
        }

        // ==================== ② 关键词 ====================

        /// <summary>`KeywordEffects.Guard(N)` 是持续属性，授予 `Attribute="护卫"` 计 N。</summary>
        public void Test护卫_关键词结构()
        {
            var e = KeywordEffects.Guard(2);
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "护卫 N 是持续能力");
            Assert.AreEqual(ZoneScope.AreaZone, e.Scope, "场上生效");
            Assert.AreEqual(1, e.ContinuousGrants?.Count ?? 0, "一条授予");
            Assert.AreEqual("Attribute", e.ContinuousGrants[0].Kind, "走属性通道（随快照投影，两端同解）");
            Assert.AreEqual("护卫", e.ContinuousGrants[0].Value, "属性名＝护卫");
            Assert.AreEqual(2, e.ContinuousGrants[0].Amount, "数值＝N");

            Assert.AreEqual(1, KeywordEffects.Guard().ContinuousGrants[0].Amount, "缺省 N=1");
        }

        /// <summary>属性通道读写；护卫**不影响**防御力，也不等于「屏障」（两个不同字段）。</summary>
        public void Test护卫_属性通道读写()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var c = OnField(game, Probe("G_guard_attr"), 1, area);
            Assert.AreEqual(0, c.GetAttribute("护卫"), "前置：没有护卫词条");

            c.Grant("Attribute", "护卫", 2);
            Assert.AreEqual(2, c.GetAttribute("护卫"), "Grant 后可读到 2");
            Assert.AreEqual(3, c.CurrentDefense, "**不影响**当前防御力（护卫是分配约束，不是防御修正）");
            Assert.IsFalse(c.HasGuard, "护卫 ≠ 屏障（`HasGuard` 是屏障字段，别把两者混成一个）");

            c.Grant("Attribute", "护卫", 1);
            Assert.AreEqual(3, c.GetAttribute("护卫"), "多来源可叠加（JZ076 这类「授予宿主护卫1」要能叠）");

            c.Revoke("Attribute", "护卫", 3);
            Assert.AreEqual(0, c.GetAttribute("护卫"), "撤销后回到 0");
        }

        /// <summary>`Gain{"护卫","N"}` 必须走属性通道（落进 default 会变关键字、数值恒 0）。</summary>
        public void Test护卫_Gain走属性通道()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var mine = OnField(game, Probe("G_guard_gain_mine"), 1, area);
            var foe = OnField(game, Probe("G_guard_gain_foe"), 2, area);

            var e = new EffectData
            {
                EffectId = "LCTEST_GUARD_GAIN",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "护卫", "2", "目标" } },
                },
            };
            game.EffectEngine.ResolveEffect(e, mine, foe, area);

            Assert.AreEqual(2, foe.GetAttribute("护卫"),
                "`Gain{\"护卫\",2}` 记进属性通道（负例：落进 default 走 Keyword 时这里恒 0，与当年『杀伤』的 bug 一样）");
            var targets = game.CombatManager.CollectStrengthTargets(area, 2);   // loser=2
            Assert.AreEqual(2, game.CombatManager.GuardNeeds(targets)[0],
                "授予后开窗就能读到护卫 2（端到端一致性）");
        }

        // ==================== ③ 收集口径 ====================

        /// <summary>**横置的护卫照样生效**（用户口径"只要在争夺区就生效"）。</summary>
        public void Test护卫_横置仍生效()
        {
            var game = NewGame();
            var area = FirstArea(game);
            OnField(game, Probe("G_tap_mine"), 1, area);
            var guard = OnField(game, Probe("G_tap_guard"), 2, area);
            guard.Grant("Attribute", "护卫", 2);
            guard.SetTapped(true);

            var targets = game.CombatManager.CollectStrengthTargets(area, 2);   // loser=2
            var needs = game.CombatManager.GuardNeeds(targets);
            Assert.AreEqual(2, needs[0],
                "横置的护卫仍然算（负例：照抄 `ParticipatedInCombat` 的未横置过滤这里会是 0）");
        }

        /// <summary>只有**败方的合法承伤目标**才进集合；胜方的护卫与本次分配无关。</summary>
        public void Test护卫_只收败方承伤目标()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var mine = OnField(game, Probe("G_side_mine"), 1, area);
            mine.Grant("Attribute", "护卫", 3);                       // 胜方自己的护卫：不参与
            var foe = OnField(game, Probe("G_side_foe"), 2, area);      // 败方、无护卫

            var targets = game.CombatManager.CollectStrengthTargets(area, 2);   // loser=2
            Assert.AreEqual(1, targets.Count, "只有败方的 1 张卡是承伤目标");
            var needs = game.CombatManager.GuardNeeds(targets);
            Assert.AreEqual(0, needs[0], "胜方的护卫不进集合（负例：漏了败方过滤会读成 3）");
        }

        /// <summary>没有护卫 ⇒ 全 0（请求里 `GuardAmounts` 全 0 ⇒ 窗口无约束＝旧行为）。</summary>
        public void Test护卫_无词条时为零()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var foe = OnField(game, Probe("G_none_foe"), 2, area);
            var targets = game.CombatManager.CollectStrengthTargets(area, 2);   // loser=2
            var needs = game.CombatManager.GuardNeeds(targets);
            Assert.AreEqual(1, needs.Count, "与 targets 同长");
            Assert.AreEqual(0, needs[0], "没有护卫词条 ⇒ 0");
        }

        // ==================== ④ 端到端：服务端回收与落地 ====================

        /// <summary>只应答 `CombatStrength`、其余一律取消的网关。</summary>
        private sealed class FixedCombatGateway : Script.Net.IInputGateway
        {
            public System.Action<Script.Net.ChoiceRequest, Script.Net.ChoiceResult> Answer;
            public Script.Net.ChoiceRequest LastRequest;

            public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(
                int playerId, Script.Net.ChoiceRequest req)
            {
                LastRequest = req;
                var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
                if (req != null && req.RequestKind == Script.Net.ChoiceRequest.Kind.CombatStrength)
                    Answer?.Invoke(req, r);
                else
                    r.Cancelled = true;
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        /// <summary>护卫没填满就给非护卫分伤害 ⇒ **整批拒绝**（伤害不落地）。</summary>
        public void Test护卫_越权分配整批拒绝()
        {
            var game = NewGame();
            var area = FirstArea(game);
            OnField(game, Probe("G_e2e_bad_mine"), 1, area);
            var guard = OnField(game, Probe("G_e2e_bad_guard", defense: 6), 2, area);
            guard.Grant("Attribute", "护卫", 2);
            var other = OnField(game, Probe("G_e2e_bad_other", defense: 6), 2, area);

            var gw = new FixedCombatGateway();
            TestGateway.InstallAny(game, gw);
            game.CombatManager.InputGateway = gw;   // CombatManager 的网关是**独立字段**
            gw.Answer = (req, r) =>
            {
                Assert.AreEqual(2, req.GuardAmounts.Count, "护卫列与 OptionUids 同序等长");
                Assert.AreEqual(2, NeedOf(req, guard.UID), "护卫角色的需求随请求下发");
                Assert.AreEqual(0, NeedOf(req, other.UID), "无护卫目标的值为 0");
                // 护卫只分了 1 点就把 3 点给了别人 ⇒ 违反"先填满"
                r.SelectedUids.Add(guard.UID); r.SelectedAmounts.Add(1); r.SelectedTraumaAmounts.Add(0);
                r.SelectedUids.Add(other.UID); r.SelectedAmounts.Add(3); r.SelectedTraumaAmounts.Add(0);
            };

            game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, diff: 4).GetAwaiter().GetResult();

            Assert.AreEqual(0, guard.Damage, "整批拒绝 ⇒ 护卫身上也不落地（负例：漏了复检这里会是 1）");
            Assert.AreEqual(0, other.Damage, "越权的那 3 点更不能落地");
        }

        /// <summary>护卫填满后再分给别人 ⇒ 正常落地。</summary>
        public void Test护卫_填满后可分别人()
        {
            var game = NewGame();
            var area = FirstArea(game);
            OnField(game, Probe("G_e2e_ok_mine"), 1, area);
            var guard = OnField(game, Probe("G_e2e_ok_guard", defense: 8), 2, area);
            guard.Grant("Attribute", "护卫", 2);
            var other = OnField(game, Probe("G_e2e_ok_other", defense: 8), 2, area);

            var gw = new FixedCombatGateway();
            TestGateway.InstallAny(game, gw);
            game.CombatManager.InputGateway = gw;
            gw.Answer = (req, r) =>
            {
                r.SelectedUids.Add(guard.UID); r.SelectedAmounts.Add(2); r.SelectedTraumaAmounts.Add(0);
                r.SelectedUids.Add(other.UID); r.SelectedAmounts.Add(2); r.SelectedTraumaAmounts.Add(0);
            };

            game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, diff: 4).GetAwaiter().GetResult();

            Assert.AreEqual(2, guard.Damage, "护卫先吃满 2 点");
            Assert.AreEqual(2, other.Damage, "剩下的 2 点给其他人");
        }

        /// <summary>总伤害不足以填满护卫 ⇒ 全部落在护卫身上、不出现死局（不互锁）。</summary>
        public void Test护卫_伤害不足时全给护卫()
        {
            var game = NewGame();
            var area = FirstArea(game);
            OnField(game, Probe("G_e2e_short_mine"), 1, area);
            var guard = OnField(game, Probe("G_e2e_short_guard", defense: 8), 2, area);
            guard.Grant("Attribute", "护卫", 5);          // 需求 5 > 总伤害 2
            OnField(game, Probe("G_e2e_short_other", defense: 8), 2, area);

            var gw = new FixedCombatGateway();
            TestGateway.InstallAny(game, gw);
            game.CombatManager.InputGateway = gw;
            gw.Answer = (req, r) =>
            {
                r.SelectedUids.Add(guard.UID); r.SelectedAmounts.Add(2); r.SelectedTraumaAmounts.Add(0);
            };

            game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, diff: 2).GetAwaiter().GetResult();

            Assert.AreEqual(2, guard.Damage, "2 点全进护卫（虽然没填满 5，但分配仍被接受 —— 不会锁死）");
        }

        /// <summary>**创伤可以无视护卫**：护卫未填满时把创伤分给非护卫目标 ⇒ 不拒绝。</summary>
        public void Test护卫_创伤无视护卫()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var mine = OnField(game, Probe("G_e2e_tr_mine"), 1, area);
            mine.Grant("Attribute", "创伤", 2);            // 我方获胜方：可划转 2 点创伤
            var guard = OnField(game, Probe("G_e2e_tr_guard", defense: 8), 2, area);
            guard.Grant("Attribute", "护卫", 5);          // 护卫需求 5，特意不填满
            var other = OnField(game, Probe("G_e2e_tr_other", defense: 8), 2, area);

            var gw = new FixedCombatGateway();
            TestGateway.InstallAny(game, gw);
            game.CombatManager.InputGateway = gw;
            gw.Answer = (req, r) =>
            {
                Assert.AreEqual(5, NeedOf(req, guard.UID), "护卫需求 5 随请求下发");
                // 伤害给护卫 2 点（未满），创伤给"别人" 2 点 ⇒ 用户口径：创伤不受护卫约束
                r.SelectedUids.Add(guard.UID); r.SelectedAmounts.Add(2); r.SelectedTraumaAmounts.Add(0);
                r.SelectedUids.Add(other.UID); r.SelectedAmounts.Add(0); r.SelectedTraumaAmounts.Add(2);
            };

            game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, diff: 4).GetAwaiter().GetResult();

            Assert.AreEqual(2, guard.Damage, "护卫拿到 2 点伤害（未填满 5，但分配仍成立）");
            Assert.AreEqual(2, other.Trauma,
                "创伤 2 点照样落到非护卫目标（负例：把创伤也纳入护卫判据时这里会是 0）");
        }

        /// <summary>护卫是"实打实的伤害"才算数：1 伤害 + 1 创伤**不算**填满护卫 2。</summary>
        public void Test护卫_创伤不计入填满()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var mine = OnField(game, Probe("G_e2e_mix_mine"), 1, area);
            mine.Grant("Attribute", "创伤", 2);
            var guard = OnField(game, Probe("G_e2e_mix_guard", defense: 8), 2, area);
            guard.Grant("Attribute", "护卫", 2);
            var other = OnField(game, Probe("G_e2e_mix_other", defense: 8), 2, area);

            var gw = new FixedCombatGateway();
            TestGateway.InstallAny(game, gw);
            game.CombatManager.InputGateway = gw;
            gw.Answer = (req, r) =>
            {
                // 给护卫 1 伤害 + 1 创伤（合计 2 看似填满），然后给 non-guard 分 2 点伤害
                r.SelectedUids.Add(guard.UID); r.SelectedAmounts.Add(1); r.SelectedTraumaAmounts.Add(1);
                r.SelectedUids.Add(other.UID); r.SelectedAmounts.Add(2); r.SelectedTraumaAmounts.Add(0);
            };

            game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, diff: 4).GetAwaiter().GetResult();

            Assert.AreEqual(0, guard.Damage,
                "只算了 1 点**伤害** ⇒ 护卫 2 未填满 ⇒ 整批拒绝（负例：把创伤也算进去时这里会是 1）");
            Assert.AreEqual(0, other.Damage, "越权的那 2 点不落地");
        }
    }
}
