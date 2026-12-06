using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【LC·创伤 N·2026-11-07】战斗对抗"伤害 / 创伤"双池分配的判据与引擎接线。
    ///
    /// 三层覆盖，每条都带负例（否则"恒真/恒 0"的实现也能全绿）：
    ///  ① **纯函数判据** `TraumaAllocationRule`（守恒、`＋`/`−` 置灰、确认键、提交校验）——
    ///     这是唯一判据实现，UI 与服务端都读它，所以最需要边界负例；
    ///  ② **关键词** `KeywordEffects.Trauma(N)` 走属性通道（与「杀伤 N」同构），
    ///     且**不**会被 `GetAttribute` 的其它分支误改；
    ///  ③ **上限求和** `CombatManager.TraumaCapacity`：同地区 + 本方 + 角色 + **未横置**（参与战斗），
    ///     多个角色**数值叠加**；横置 / 敌方 / 非角色一律不计（三条负例）。
    ///
    /// 用户口径真源＝《原语需求-LC》§二（创伤 N 语义）与 §七（守恒与 +/- 置灰）。
    ///
    /// ⚠ 名词区分（2026-11-16 创伤模型改造后特别容易混）：
    ///  · **「创伤 N」词条**（本套件的主角）＝角色的持续能力，给战斗对抗提供"可把多少点伤害划成创伤"的**点数**，
    ///    走 `Attribute` 通道，**不折减防御上限**；
    ///  · **「创伤标志」**（`CardInstance.TraumaMarkCounter`）＝真正落在卡上的标志，每个让防御上限 −1，
    ///    其行为护栏在 `TraumaMarkerTests`。本套件只负责"分配阶段把点数变成标志"，不重复验折减。
    /// </summary>
    public class LCTraumaAllocationTests : TestRunner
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

        // ==================== ① 纯函数判据 ====================

        /// <summary>初始转换点数＝min(总点数, 总创伤值)（用户："默认为两者中最小的那个"）。</summary>
        public void Test创伤_默认转换点数取两者最小()
        {
            Assert.AreEqual(3, TraumaAllocationRule.DefaultConverted(5, 3), "创伤值 3 < 总点数 5 ⇒ 取 3");
            Assert.AreEqual(2, TraumaAllocationRule.DefaultConverted(2, 7), "总点数 2 < 创伤值 7 ⇒ 取 2");
            Assert.AreEqual(0, TraumaAllocationRule.DefaultConverted(4, 0), "没有创伤角色 ⇒ 0（窗口退化成纯伤害）");
            Assert.AreEqual(0, TraumaAllocationRule.DefaultConverted(0, 5), "总点数为 0 ⇒ 0");
        }

        /// <summary>「＋」：`T + D < WIN` 且 `T < CAP`；等号边界必须置灰（用户原文场景）。</summary>
        public void Test创伤_加号置灰边界()
        {
            // 用户原文：「一开始设定转换 0 点创伤，分配了 n 点伤害」⇒ T+D = WIN ⇒ ＋ 置灰
            Assert.IsFalse(TraumaAllocationRule.CanPlus(win: 4, capacity: 2, converted: 0, dmgAllocated: 4),
                "T=0、伤害分满 4（WIN=4）⇒ T+D=WIN ⇒ ＋ 置灰（**等号边界**）");
            Assert.IsTrue(TraumaAllocationRule.CanPlus(4, 2, 0, 3),
                "伤害只分了 3（WIN=4）⇒ 还有 1 点可划转 ⇒ ＋ 可用");
            Assert.IsFalse(TraumaAllocationRule.CanPlus(6, 2, 2, 0),
                "T 已达转换上限 CAP=2 ⇒ ＋ 置灰（负例：漏了 CAP 判据这条就红）");
            Assert.IsTrue(TraumaAllocationRule.CanPlus(6, 2, 1, 0), "T=1 < CAP=2 且 T+D=1 < 6 ⇒ ＋ 可用");
        }

        /// <summary>「−」：`T = TR` 时置灰（已分出去的创伤不能撤回成伤害）。</summary>
        public void Test创伤_减号置灰边界()
        {
            Assert.IsFalse(TraumaAllocationRule.CanMinus(converted: 2, traumaAllocated: 2),
                "转换 2、已分配创伤 2 ⇒ − 置灰（用户原文场景）");
            Assert.IsTrue(TraumaAllocationRule.CanMinus(3, 2),
                "转换 3、已分配创伤 2 ⇒ − 可用（回退 1 点后 T 仍 ≥ TR）");
            Assert.IsFalse(TraumaAllocationRule.CanMinus(0, 0), "T=0 ⇒ 不能再减");
        }

        /// <summary>确认键：两池都分完（`D + TR = WIN`）才可用。</summary>
        public void Test创伤_确认需两池分完()
        {
            Assert.IsTrue(TraumaAllocationRule.CanConfirm(win: 4, dmgAllocated: 2, traumaAllocated: 2),
                "伤害 2 + 创伤 2 = 4 ⇒ 可确认");
            Assert.IsFalse(TraumaAllocationRule.CanConfirm(4, 3, 0),
                "伤害 3 + 创伤 0 = 3 ≠ 4 ⇒ **不可确认**（负例：漏了守恒这条就红）");
            Assert.IsFalse(TraumaAllocationRule.CanConfirm(4, 2, 1),
                "伤害 2 + 创伤 1 = 3 ≠ 4 ⇒ 不可确认");
        }

        /// <summary>提交校验：只拦越界与超额；**少分不拦**（旧行为是剩余流失）。</summary>
        public void Test创伤_提交校验只拦越界()
        {
            Assert.IsNull(TraumaAllocationRule.Validate(4, 2, 2, 2, 2), "转换 2、伤害 2、创伤 2（WIN=4）⇒ 通过");
            Assert.IsNull(TraumaAllocationRule.Validate(4, 2, 0, 2, 0),
                "少分（伤害 2 / 创伤 0，WIN=4）⇒ **通过**（剩余按旧规则流失，不整批拒绝）");
            Assert.IsNotNull(TraumaAllocationRule.Validate(4, 2, 3, 1, 1),
                "转换 3 > 总创伤值 2 ⇒ 拒绝");
            Assert.IsNotNull(TraumaAllocationRule.Validate(4, 2, 0, 1, 1),
                "转换 0 却分配了 1 点创伤 ⇒ 拒绝（负例：漏了 TR ≤ T 这条就红）");
            Assert.IsNotNull(TraumaAllocationRule.Validate(4, 2, 2, 3, 2),
                "伤害 3 > 伤害池 2（WIN 4 − T 2）⇒ 拒绝（负例：漏了 ③ 这条就红）");
        }

        /// <summary>`MaxConverted`：上界＝min(CAP, WIN − D)。</summary>
        public void Test创伤_转换上界()
        {
            Assert.AreEqual(2, TraumaAllocationRule.MaxConverted(6, 2, 0), "CAP=2 先卡住");
            Assert.AreEqual(1, TraumaAllocationRule.MaxConverted(4, 5, 3), "WIN−D=1 先卡住（CAP=5 更大）");
            Assert.AreEqual(0, TraumaAllocationRule.MaxConverted(4, 5, 4), "伤害已分满 ⇒ 上界 0");
        }

        // ==================== ② 关键词 ====================

        /// <summary>`KeywordEffects.Trauma(N)` 是持续属性，授予 `Attribute="创伤"` 计 N（与杀伤同构）。</summary>
        public void Test创伤_关键词结构()
        {
            var e = KeywordEffects.Trauma(2);
            Assert.AreEqual(EffectTiming.Continuous, e.Timing, "创伤 N 是持续能力");
            Assert.AreEqual(1, e.ContinuousGrants?.Count ?? 0, "一条授予");
            Assert.AreEqual("Attribute", e.ContinuousGrants[0].Kind, "走属性通道（随快照投影，两端同解）");
            Assert.AreEqual("创伤", e.ContinuousGrants[0].Value, "属性名＝创伤");
            Assert.AreEqual(2, e.ContinuousGrants[0].Amount, "数值＝N");

            var e1 = KeywordEffects.Trauma();
            Assert.AreEqual(1, e1.ContinuousGrants[0].Amount, "缺省 N=1");
        }

        /// <summary>属性通道读得到，且不会被别的分支误改（「创伤」不是任何具体属性字段）。</summary>
        public void Test创伤_属性通道读写()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var c = OnField(game, Probe("T_trauma_attr"), 1, area);
            Assert.AreEqual(0, c.GetAttribute("创伤"), "前置：没有创伤词条");

            c.Grant("Attribute", "创伤", 2);
            Assert.AreEqual(2, c.GetAttribute("创伤"), "Grant 后可读到 2");
            Assert.AreEqual(3, c.CurrentDefense,
                "★「创伤 N」是**词条**（提供战斗分配点数），不是卡上的「创伤标志」⇒ **不折减防御上限**" +
                "（折减上限的是 13.1 的创伤标志，两者同名但不同物，别混）");

            c.Grant("Attribute", "创伤", 1);
            Assert.AreEqual(3, c.GetAttribute("创伤"), "多个来源可叠加（同地区多个创伤角色数值叠加的前提）");

            c.Revoke("Attribute", "创伤", 3);
            Assert.AreEqual(0, c.GetAttribute("创伤"), "撤销后回到 0");
        }

        /// <summary>`Gain{"创伤","N"}` 必须走**属性通道**（落进 default 会变成"有关键字但上限恒 0"）。</summary>
        public void Test创伤_Gain走属性通道()
        {
            var game = NewGame();
            TestGateway.Clear(game);
            var area = FirstArea(game);
            var c = OnField(game, Probe("T_trauma_gain"), 1, area);

            var e = new EffectData
            {
                EffectId = "T_TRAUMA_GAIN",
                Timing = EffectTiming.OnSorceryCast,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Gain, Args = new Array<string> { "创伤", "2", "目标" } },
                },
            };
            game.EffectEngine.ResolveEffect(e, c, c, area);

            Assert.AreEqual(2, c.GetAttribute("创伤"),
                "`Gain{\"创伤\",2}` 记进属性通道（负例：落进 default 走 Keyword 时这里恒 0，和当年『杀伤』的 bug 一样）");
            Assert.AreEqual(2, game.CombatManager.TraumaCapacity(area, 1),
                "授予后战斗对抗就能读到可转换上限 2（端到端一致性）");
        }

        // ==================== ③ 上限求和 ====================

        /// <summary>参与战斗的创伤角色求和；横置者不计（负例）。</summary>
        public void Test创伤_上限只算参战且未横置()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var a = OnField(game, Probe("T_trauma_a"), 1, area);
            var b = OnField(game, Probe("T_trauma_b"), 1, area);
            a.Grant("Attribute", "创伤", 2);
            b.Grant("Attribute", "创伤", 1);

            Assert.AreEqual(3, game.CombatManager.TraumaCapacity(area, 1),
                "两个本方角色 2 + 1 ⇒ 叠加 3（用户口径：一个地区内多个角色数值叠加）");

            b.SetTapped(true);
            Assert.AreEqual(2, game.CombatManager.TraumaCapacity(area, 1),
                "横置的角色**不提供词条**、也没参战 ⇒ 只剩 2（负例：漏了未横置判据这条就红）");
        }

        /// <summary>敌方的创伤角色不计入本方上限（负例）。</summary>
        public void Test创伤_敌方创伤不计入()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var mine = OnField(game, Probe("T_trauma_mine"), 1, area);
            var theirs = OnField(game, Probe("T_trauma_theirs"), 2, area);
            mine.Grant("Attribute", "创伤", 1);
            theirs.Grant("Attribute", "创伤", 3);

            Assert.AreEqual(1, game.CombatManager.TraumaCapacity(area, 1), "只算玩家1自己的 1 点");
            Assert.AreEqual(3, game.CombatManager.TraumaCapacity(area, 2), "反向亦然（各算各的）");
        }

        /// <summary>没有创伤词条 ⇒ 上限 0（窗口不启用创伤控件＝旧行为）。</summary>
        public void Test创伤_无词条上限为零()
        {
            var game = NewGame();
            var area = FirstArea(game);
            OnField(game, Probe("T_trauma_none"), 1, area);
            Assert.AreEqual(0, game.CombatManager.TraumaCapacity(area, 1),
                "没有创伤角色 ⇒ 0（窗口退化成纯伤害分配）");
        }

        // ==================== ④ 端到端：服务端回收与落地 ====================

        /// <summary>只应答 `CombatStrength`、其余一律取消的网关（端到端验落地用）。</summary>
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
                    r.Cancelled = true;      // 其它窗口一律取消（本用例不涉及其它决策）
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        /// <summary>
        /// 端到端：服务端把 `TraumaCapacity` 随请求下发 → 回收"伤害 + 创伤"两列 → 分别落地。
        /// 断言重点是**创伤走 `isTrauma` 通道**（`Damage` 与 `Trauma` 是两笔，不合并成 4 点伤害）。
        /// </summary>
        public void Test创伤_端到端两笔分别落地()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var mine = OnField(game, Probe("T_trauma_e2e_mine"), 1, area);
            mine.Grant("Attribute", "创伤", 2);                       // 我方参战角色：创伤2
            var foe = OnField(game, Probe("T_trauma_e2e_foe", defense: 6), 2, area);

            var gw = new FixedCombatGateway();
            TestGateway.InstallAny(game, gw);
            game.CombatManager.InputGateway = gw;   // CombatManager 的网关是**独立字段**（`SetInputGateway` 不管它）
            gw.Answer = (req, r) =>
            {
                Assert.AreEqual(2, req.TraumaCapacity,
                    "服务端算出的创伤上限必须随请求下发（客户端据此渲染 +/- 与输入框）");
                r.SelectedUids.Add(foe.UID);
                r.SelectedAmounts.Add(2);          // 伤害 2
                r.SelectedTraumaAmounts.Add(2);    // 创伤 2（WIN=4 ⇒ 2+2 守恒）
            };

            game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, diff: 4).GetAwaiter().GetResult();

            Assert.AreEqual(2, foe.Damage, "分配到 2 点**伤害**");
            Assert.AreEqual(2, foe.Trauma, "分配到 2 点**创伤**（不是 4 点伤害 —— 两笔分流）");
            // 【创伤模型改造·2026-11-16】创伤落地＝放置「创伤标志」⇒ 上限随之 −2（6 → 4），
            // 死亡判据读的是**削减后的上限**，所以 2 伤害 < 4 上限 ⇒ 存活。
            Assert.AreEqual(4, foe.CurrentDefense, "★2 个创伤标志 ⇒ 上限 6−2＝4（战斗分配路径也要连带上限削减）");
            Assert.AreEqual(CardZone.AreaZone, foe.CurrentZone, "伤害 2 < 上限 4 ⇒ 还活着");
        }

        /// <summary>创伤超过总创伤值 ⇒ 整批拒绝（不能"伤害进去了、创伤没进去"）。</summary>
        public void Test创伤_超额分配整批拒绝()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var mine = OnField(game, Probe("T_trauma_over_mine"), 1, area);
            mine.Grant("Attribute", "创伤", 2);
            var foe = OnField(game, Probe("T_trauma_over_foe", defense: 6), 2, area);

            var gw = new FixedCombatGateway();
            TestGateway.InstallAny(game, gw);
            game.CombatManager.InputGateway = gw;   // CombatManager 的网关是**独立字段**（`SetInputGateway` 不管它）
            gw.Answer = (req, r) =>
            {
                r.SelectedUids.Add(foe.UID);
                r.SelectedAmounts.Add(1);
                r.SelectedTraumaAmounts.Add(3);    // 3 > 总创伤值 2 ⇒ 越界
            };

            game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, diff: 4).GetAwaiter().GetResult();

            Assert.AreEqual(0, foe.Damage, "越界 ⇒ **整批拒绝**，伤害也不落地（负例：漏了守恒校验这里会是 1）");
            Assert.AreEqual(0, foe.Trauma, "创伤同样不落地");
        }

        /// <summary>伤害超过伤害池（`WIN − T`）⇒ 整批拒绝。</summary>
        public void Test创伤_伤害超额整批拒绝()
        {
            var game = NewGame();
            var area = FirstArea(game);
            var mine = OnField(game, Probe("T_trauma_dmg_over_mine"), 1, area);
            mine.Grant("Attribute", "创伤", 2);
            var foe = OnField(game, Probe("T_trauma_dmg_over_foe", defense: 8), 2, area);

            var gw = new FixedCombatGateway();
            TestGateway.InstallAny(game, gw);
            game.CombatManager.InputGateway = gw;   // CombatManager 的网关是**独立字段**（`SetInputGateway` 不管它）
            gw.Answer = (req, r) =>
            {
                r.SelectedUids.Add(foe.UID);
                r.SelectedAmounts.Add(4);          // 伤害池只有 WIN(4) − T(2) = 2
                r.SelectedTraumaAmounts.Add(2);
            };

            game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, diff: 4).GetAwaiter().GetResult();

            Assert.AreEqual(0, foe.Damage, "伤害超额 ⇒ 整批拒绝");
            Assert.AreEqual(0, foe.Trauma, "创伤也不落地");
        }

        /// <summary>没有创伤角色时，旧回包（只有伤害列）行为不变 —— 纯伤害分配。</summary>
        public void Test创伤_无创伤时旧回包行为不变()
        {
            var game = NewGame();
            var area = FirstArea(game);
            OnField(game, Probe("T_trauma_legacy_mine"), 1, area);    // 没有创伤词条
            var foe = OnField(game, Probe("T_trauma_legacy_foe", defense: 6), 2, area);

            var gw = new FixedCombatGateway();
            TestGateway.InstallAny(game, gw);
            game.CombatManager.InputGateway = gw;   // CombatManager 的网关是**独立字段**（`SetInputGateway` 不管它）
            gw.Answer = (req, r) =>
            {
                Assert.AreEqual(0, req.TraumaCapacity, "没有创伤角色 ⇒ 上限 0");
                r.SelectedUids.Add(foe.UID);
                r.SelectedAmounts.Add(4);
                // 旧客户端/旧 Bot 不回 SelectedTraumaAmounts ⇒ 缺省空 ⇒ 全 0，行为必须与旧版逐字一致
            };

            game.CombatManager.ResolveStrengthDamageAsync(area, 1, 1, diff: 4).GetAwaiter().GetResult();

            Assert.AreEqual(4, foe.Damage, "4 点全部是伤害（旧行为）");
            Assert.AreEqual(0, foe.Trauma, "不产生任何创伤");
        }
    }
}
