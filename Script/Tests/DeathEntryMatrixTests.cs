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
    /// 【SYS-01 补项·执行侧入口矩阵·2026-11-25】B1-3。
    ///
    /// 方案（`旧卡死亡触发与多死亡入口接入方案` §盘点范围末段 ＋ 交接批次 3）要求：
    /// 从 `ResolveDeath` / 伤害致死复核 / 规则牺牲**反向追踪**生产调用，按四类执行路径逐行落表，
    /// 每行记录「原语/费用、生产方法、外层原子段负责人、死亡事实来源、代表卡、测试场景」；
    /// 并用**真实卡或真实战斗分配**驱动，至少覆盖群体伤害、消灭、牺牲代价和一个间接助手入口。
    ///
    /// 本套件补的是**真实生产入口**证据（既有 `DeathBatchListenerTests` 多数是管理器直调）：
    ///  ① `CombatManager.ResolveStrengthDamageAsync`——真实战斗对抗伤害分配；
    ///  ② `TurnManager.ActivateAbilityWithChoicesAsync` → `EffectEngine.PaySacrificeManyCost`
    ///     ——真实卡 CQ027 的「墓地行动，牺牲三个角色」发动前代价；
    ///  ③ `EffectEngine.DestroyLowestCostCharacterAsync`——真实卡 CQ031 的间接助手入口
    ///     （进场触发「消灭本地区最低印刷费用角色，并列时由你选」）。
    ///
    /// 判据共性（与 §10.2 契约一致）：
    ///  · **监听资格**在一笔原子操作内只有一份——监听者同批先离场，后续死亡仍要收齐；
    ///  · 收集结果**不依赖**逐个离场的先后（布置顺序交换后候选数相同）；
    ///  · 解锁前不开排序窗，整笔操作**只开一个**排序窗；
    ///  · **实际死亡**才记事件：未致死 / 无候选时不发死亡、不开窗。
    /// </summary>
    public class DeathEntryMatrixTests : TestRunner
    {
        private const string Jz034 = "JZ034_zhujiyizipapaluote";
        private const string Jz034DeathEffect = "JZ034_2_PlaceMarkOnDestroyedAreaOnOtherDeath";

        private static PlayerCardData Load(string pack, string uid) => JzWmFixture.Load(pack, uid);

        private static GameInitializer NewGame(int areas, out List<string> areaUids)
        {
            var g = new GameInitializer { DebugSeed = 20261125 };
            g.InitializeAll();
            g.StartMatch();
            g.PlayerActionService.SetupInitialAreas(areas);
            g.TurnManager.SetTriggerView(null);      // 排序窗走网关，才能观察"首个排序批次的候选全集"
            areaUids = g.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areaUids.Count >= areas, $"应建立 {areas} 个地区（实际 {areaUids.Count}）");
            return g;
        }

        private static ChoiceProbe Attach(GameInitializer g)
        {
            var probe = new ChoiceProbe(null, g.EffectEngine) { Answer = DefaultAnswer };
            g.SetInputGateway(probe);
            return probe;
        }

        /// <summary>排序窗全选；目标窗取第一个合法候选；其余一律取消（fail-closed）。</summary>
        private static ChoiceResult DefaultAnswer(ChoiceRequest req)
        {
            var res = new ChoiceResult { RequestId = req.RequestId };
            switch (req.RequestKind)
            {
                case ChoiceRequest.Kind.SelectTriggerOrder:
                    for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) res.SelectedIndices.Add(i);
                    break;
                case ChoiceRequest.Kind.SelectTarget:
                    if (req.OptionUids != null && req.OptionUids.Count > 0)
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

        private static PlayerCardData Glass(string id, int defense = 1, params string[] subs)
        {
            var t = JzWmFixture.Probe(id, subs);
            t.Defense = defense;
            t.Cost = 1;      // 非 0：避免混进「印刷费用最低」候选时与真卡（4/6 费）比较失真
            return t;
        }

        /// <summary>
        /// 把行动权交给指定座位：`CanEnterBasicActionMask` 要求「堆叠空 ＋ `PriorityPlayerId` 是本人 ＋ 本人行动步骤」。
        /// 与 `ActivationRequesterChainTests.Priority` 同款（联机激活入口的唯一门禁）。
        /// </summary>
        private static void Priority(GameInitializer g, int pid)
        {
            g.TurnManager.FirstPlayerId = pid;
            g.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            g.TurnManager.PriorityPlayerId = pid;
        }

        private static CardInstance Field(GameInitializer g, PlayerCardData t, int pid, int area)
            => JzWmFixture.Field(g, t, pid, area);

        /// <summary>
        /// 「每当另一个角色死亡」的监听探针（空动作，只验收集与排序）。
        ///
        /// 为什么不用 JZ034 真实卡：它有**进场触发**（`JZ034_1` 牺牲另一个角色）＋「选一个已毁灭地区」的
        /// 目标窗，会把堆叠与 `SelectTarget` 记录都污染掉——那属于另一个能力的证据，会掩盖本用例要看的数字。
        /// 探针是真实卡实例、真实离场，`EventCardMustBeSelf` 留 false ⇒ 监听**任意**角色死亡。
        /// </summary>
        private static PlayerCardData DeathListener(string uid)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = uid, Cost = 0, Defense = 5, CategoryFlag = CardCategory.Character,
            };
            t.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_onDeath",
                Timing = EffectTiming.OnCardDied,
                // 「另一个角色」＝排除本卡自己（与 JZ034 同款写法）；否则监听者作为代价被牺牲时
                // 会把自己的死亡也记一条，条数无法区分"收齐他人的死亡"与"听见自己死"。
                EventCardExcludeSelf = true,
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Godot.Collections.Array<EffectAction>(),
            });
            t._effectsInjected = true;
            return t;
        }

        /// <summary>战斗对抗伤害分配窗（`CombatManager.InputGateway` 是独立字段，`SetInputGateway` 管不到）。</summary>
        private sealed class CombatGateway : IInputGateway
        {
            /// <summary>目标 UID → 伤害点数；未列出的目标不分伤害。</summary>
            public System.Func<ChoiceRequest, int> AmountFor;

            public ChoiceRequest LastRequest;

            public System.Threading.Tasks.Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest req)
            {
                LastRequest = req;
                var r = new ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
                if (req == null || req.RequestKind != ChoiceRequest.Kind.CombatStrength)
                {
                    r.Cancelled = true;      // 本套件不涉及其它窗口
                    return System.Threading.Tasks.Task.FromResult(r);
                }
                foreach (string uid in req.OptionUids ?? new List<string>())
                {
                    r.SelectedUids.Add(uid);
                    r.SelectedAmounts.Add(AmountFor != null ? AmountFor(req) : 0);
                }
                return System.Threading.Tasks.Task.FromResult(r);
            }
        }

        // ==================== ① 战斗伤害：真实对抗分配 ====================

        /// <summary>
        /// 【B1-3 · 战斗伤害／群体伤害】
        ///
        /// 生产入口：`CombatManager.ResolveStrengthDamageAsync`（`BeginDeathBatch` ＋ `BeginTriggerBatch` 包裹整段分配；
        /// 外层原子段由战斗结算流程持有）。
        /// 断言要点：
        ///  · 败方三张（JZ034 监听者 ＋ 两张 1 防御角色）在同一批里全部致死；
        ///  · JZ034 自己也在这批里死——**监听资格仍按批开始前**算，另两张死亡各收 1 条；
        ///  · 布置顺序交换（监听者排第一 / 排最后）结果相同 ⇒ 收集与冲刷顺序无关；
        ///  · 整批只开**一个**排序窗。
        /// </summary>
        [Scenario("SCN-SYS01C-ENTRY-COMBAT-DAMAGE")]
        public void TestDeathEntry_战斗伤害_监听者同批先死仍收齐()
        {
            foreach (bool listenerFirst in new[] { true, false })
            {
                var g = NewGame(2, out var areas);
                var probe = Attach(g);

                CardInstance listener, d0, d1;
                if (listenerFirst)
                {
                    listener = Field(g, Load("JZ", Jz034), 1, 0);
                    d0 = Field(g, Glass("entry_combat_a"), 1, 0);
                    d1 = Field(g, Glass("entry_combat_b"), 1, 0);
                }
                else
                {
                    d0 = Field(g, Glass("entry_combat_a"), 1, 0);
                    d1 = Field(g, Glass("entry_combat_b"), 1, 0);
                    listener = Field(g, Load("JZ", Jz034), 1, 0);
                }
                // 胜方参战角色（不倒，只为让对抗有对手）
                Field(g, Glass("entry_combat_winner", defense: 30), 2, 0);
                foreach (var a in areas) g.AreaManager.AddDestroyMark(a);   // 触发目标候选＝已毁灭地区

                var gw = new CombatGateway();
                // 只换**战斗窗自己的**网关：`SetInputGateway` 管不到 `CombatManager.InputGateway`，
                // 而全局网关必须留给 `ChoiceProbe`——否则排序窗会被 `CombatGateway` 一律取消。
                g.CombatManager.InputGateway = gw;
                gw.AmountFor = _ => 3;                                    // 每张 3 点：JZ034(防御2) 与玻璃(防御1) 全致死
                probe.Records.Clear();                                     // 布置噪声（进场触发等）不算本用例

                g.CombatManager.ResolveStrengthDamageAsync(areas[0], 1, 2, 9).GetAwaiter().GetResult();

                Assert.AreEqual(CardZone.Graveyard, listener.CurrentZone,
                    $"监听者自己也应在本批死亡（listenerFirst={listenerFirst}）");
                Assert.AreEqual(CardZone.Graveyard, d0.CurrentZone, "败方角色1 应死亡");
                Assert.AreEqual(CardZone.Graveyard, d1.CurrentZone, "败方角色2 应死亡");

                var windows = OrderWindows(probe);
                Assert.AreEqual(1, windows.Count,
                    $"一笔战斗分配只应开 1 个排序窗（listenerFirst={listenerFirst}，实际 {windows.Count}）");
                Assert.AreEqual(2, windows[0].OptionCount,
                    $"★另两张角色的死亡都要收到（listenerFirst={listenerFirst}，实际 {windows[0].OptionCount}）" +
                    "——监听者在同一批里先离场也必须保有本批的监听资格");
            }
        }

        // ==================== ② 多重牺牲代价：真实卡 CQ027 ====================

        private const string Cq027 = "CQ027_gugenlingzhu";
        private const string Cq027ManyCost = "CQ027_5_GraveyardActionSacrificeThree";

        /// <summary>
        /// 【B1-3 · 多重牺牲及发动前代价】
        ///
        /// 生产入口：`TurnManager.ActivateAbilityWithChoicesAsync`（**原子段负责人**）→
        /// `EffectEngine.PaySacrificeManyCost`（逐张 `ResolveDeath(Sacrifice)`，**不开死亡批次**）。
        /// 这条路径正是"同一原子操作内连续死亡、但不走死亡批次"的典型：监听资格靠
        /// `CardManager.BeginDeathListenerScope`（原子段开时）在**本组第一次死亡之前**惰性抓取。
        ///
        /// 断言要点：
        ///  · 三张代价全部进墓地（逐张依次离场的语义不变）；
        ///  · 监听者**第一个**被牺牲时，另两张的死亡仍各收 1 条（收齐 2 条）；
        ///  · 整次发动只开 1 个排序窗；
        ///  · 牺牲是**代价**：卡在入堆叠前就死透，堆叠里只有本体那一条。
        /// </summary>
        [Scenario("SCN-SYS01C-ENTRY-SACRIFICE-MANY")]
        public void TestDeathEntry_多重牺牲代价_监听者先牺牲仍收齐后续死亡()
        {
            var g = NewGame(2, out var areas);
            var probe = Attach(g);

            // CQ027 在**墓地**（墓地行动），场上三张代价候选：监听探针 + 两张玻璃
            var cq027 = g.CardManager.CreateCardInstance(Load("CQ", Cq027), 1);
            g.ZoneManager.MoveToGraveyard(cq027, 1);
            var listener = Field(g, DeathListener("entry_many_listener"), 1, 0);
            var p0 = Field(g, Glass("entry_many_a"), 1, 0);
            var p1 = Field(g, Glass("entry_many_b"), 1, 1);
            foreach (var a in areas) g.AreaManager.AddDestroyMark(a);

            // 牺牲多选窗：把监听者排第一（先离场），其余按候选顺序补齐
            probe.Answer = req =>
            {
                var res = DefaultAnswer(req);
                if (req.RequestKind == ChoiceRequest.Kind.SelectActivationCost)
                {
                    res.Cancelled = false;
                    res.SelectedUids.Clear();
                    res.SelectedUids.Add(listener.UID);
                    foreach (string uid in req.OptionUids ?? new List<string>())
                    {
                        if (res.SelectedUids.Count >= req.Amount) break;
                        if (uid != listener.UID) res.SelectedUids.Add(uid);
                    }
                }
                return res;
            };
            probe.Records.Clear();
            Priority(g, 1);      // 墓地「行动」能力：行动权必须在本人才过 `CanEnterBasicActionMask`

            bool activated = g.TurnManager
                .ActivateAbilityWithChoicesAsync(1, cq027.UID, Cq027ManyCost, null, -1)
                .GetAwaiter().GetResult();

            Assert.IsTrue(activated, "★墓地行动应能发动（三个牺牲代价齐备、目标地区合法）");
            Assert.AreEqual(CardZone.Graveyard, listener.CurrentZone, "★监听者作为代价之一必须已进墓地");
            Assert.AreEqual(CardZone.Graveyard, p0.CurrentZone, "代价角色1 必须已进墓地");
            Assert.AreEqual(CardZone.Graveyard, p1.CurrentZone, "代价角色2 必须已进墓地");

            var windows = OrderWindows(probe);
            Assert.AreEqual(1, windows.Count,
                $"整次发动只应开 1 个排序窗（实际 {windows.Count}）——代价窗与结算窗不得各开一个");
            Assert.AreEqual(2, windows[0].OptionCount,
                $"★监听者先被牺牲，仍要收到另两张的死亡（实际 {windows[0].OptionCount}）" +
                "——多重牺牲不开死亡批次，监听资格只由原子操作级作用域保证");
        }

        // 宿主的离场链属于同一笔结算。普通附属送墓，御守则额外产生一笔角色死亡。
        [Scenario("SCN-JC-DEC12-C12")]
        public void TestDeathEntry_宿主先死仍听见御守死亡且共用一次排序()
        {
            foreach (bool ward in new[] { true, false })
            {
                var g = BtFixture.Game();
                var template = DeathListener("jc121_host");
                template.SubCategories.Add("人类");
                var host = Field(g, template, 1, 0);
                var attachment = BtFixture.Hand(g, ward ? "JC121_kongmingyushou" : "JC093_yuanlingzhouren");
                g.ZoneManager.AttachAndRegister(attachment, host);
                JzWmFixture.Settle(g);
                Assert.AreEqual(host, attachment.AttachedTo);
                Field(g, DeathListener("jc121_witness"), 1, 1);
                var spell = BtFixture.Hand(g, "JC091_mousha");
                g.TurnManager.SetTriggerView(null);
                var probe = Attach(g);
                Priority(g, 1);
                Assert.IsTrue(g.TurnManager.PlayCard(1, spell.UID, targetCardUid: host.UID),
                    g.TurnManager.LastPlayDenyReason);
                JzWmFixture.Settle(g);
                Assert.AreEqual(CardZone.Graveyard, host.CurrentZone);
                Assert.AreEqual(CardZone.Graveyard, attachment.CurrentZone);
                var windows = OrderWindows(probe);
                Assert.AreEqual(1, windows.Count, "宿主离场与御守消灭应在原结算结束时统一排序");
                Assert.AreEqual(ward ? 3 : 1, windows[0].OptionCount,
                    "旁观者听见全部死亡，先死的宿主仍听见御守死亡。普通附属连带送墓不产生死亡");
                Assert.IsFalse(g.TurnManager.IsAtomicLocked || g.CardManager.IsDeathBatchOpen);
                Assert.IsNull(g.CardManager.CurrentDeathBatchListeners);
            }
        }

        // ==================== ③ 间接助手入口：真实卡 CQ031 ====================

        private const string Cq031 = "CQ031_shishaguaike";
        private const string Cq031Lowest = "CQ031_2_DestroyLowestCost";

        /// <summary>
        /// 【B1-3 · 自定义动作／间接助手入口】`EffectEngine.DestroyLowestCostCharacterAsync`
        ///
        /// 真实卡 CQ031 的进场触发「消灭本地区印刷费用最低的角色；并列最低时由你选择其中一个」。
        /// 断言要点：
        ///  · 并列最低（两张同费用）⇒ 弹出目标窗，只消灭回包选中的那一张；
        ///  · 监听者收到 1 条死亡触发（只死一张就只记一次）；
        ///  · 负例：只有**唯一**最低时不出选择窗（直接消灭），且此时仍只死一张。
        /// </summary>
        [Scenario("SCN-SYS01C-ENTRY-LOWEST-COST-DESTROY")]
        public void TestDeathEntry_间接助手_最底费用消灭_并列选一且只记一次()
        {
            // ---- ① 并列最低 ⇒ 问一次、只死一张 ----
            {
                var g = NewGame(2, out var areas);
                var probe = Attach(g);
                var listener = Field(g, DeathListener("entry_low_listener"), 1, 0);   // 监听探针（无进场触发）
                // 【混乱】CQ031 的进场落点由 `ConfusionEntryRule` 随机决定 ⇒ 两个地区各摆一组同费角色，
                // 保证它落在哪一区都有"并列最低"的两张候选（否则只剩它自己 4 费 → 会消灭自己）。
                var a0 = Field(g, Glass("entry_low_a0", defense: 5), 2, 0);
                var a1 = Field(g, Glass("entry_low_a1", defense: 5), 2, 0);
                var b0 = Field(g, Glass("entry_low_b0", defense: 5), 2, 1);
                var b1 = Field(g, Glass("entry_low_b1", defense: 5), 2, 1);
                var highs = new List<CardInstance>
                {
                    Field(g, Glass("entry_high_a", defense: 5), 2, 0),
                    Field(g, Glass("entry_high_b", defense: 5), 2, 1),
                };
                foreach (var h in highs) h.PlayerTemplate.Cost = 5;        // 排除出最低候选
                foreach (var a in areas) g.AreaManager.AddDestroyMark(a);

                probe.Records.Clear();
                var cq031 = Field(g, Load("CQ", Cq031), 1, 0);             // 进场触发 → 消灭本区最低费用
                JzWmFixture.Settle(g);

                var picks = probe.Records
                    .Where(r => r.Kind == ChoiceRequest.Kind.SelectTarget && (r.Prompt ?? "").Contains("并列最低"))
                    .ToList();
                Assert.AreEqual(1, picks.Count, "★并列最低费用时必须问一次（由发动者选其中一个）");
                Assert.AreEqual(2, picks[0].OptionCount, "候选只含同区两张并列最低，高费用与 4/6 费卡不在内");

                var lows = new[] { a0, a1, b0, b1 };
                int deadCount = lows.Count(c => c.CurrentZone == CardZone.Graveyard);
                Assert.AreEqual(1, deadCount, $"★只应消灭一张（实际 {deadCount}）");
                Assert.AreEqual(CardZone.AreaZone, cq031.CurrentZone,
                    "嗜杀怪客自身（4 费）高于最低，不应被自己消灭");

                var windows = OrderWindows(probe);
                // 本布置必然有两个窗：① CQ031 **自己的进场触发**（就是这条消灭能力）；② 消灭后的死亡收集窗。
                // 若实现回归成"每个死者各开一窗"，这里会变成 3（进场 + 2 个死亡窗）⇒ 本条会红。
                Assert.AreEqual(2, windows.Count,
                    $"应为『进场触发窗 + 死亡收集窗』共 2 个（实际 {windows.Count}）");
                Assert.AreEqual(1, windows[windows.Count - 1].OptionCount,
                    $"★死亡收集窗只应 1 条（实际 {windows[windows.Count - 1].OptionCount}）——只死一张就只记一次");
            }

            // ---- ② 唯一最低 ⇒ 不问选择窗 ----
            {
                var g = NewGame(2, out var areas);
                var probe = Attach(g);
                Field(g, DeathListener("entry_only_listener"), 1, 0);
                var a0 = Field(g, Glass("entry_only_a0", defense: 5), 2, 0);
                var a1 = Field(g, Glass("entry_only_a1", defense: 5), 2, 0);
                a1.PlayerTemplate.Cost = 5;
                var b0 = Field(g, Glass("entry_only_b0", defense: 5), 2, 1);
                var b1 = Field(g, Glass("entry_only_b1", defense: 5), 2, 1);
                b1.PlayerTemplate.Cost = 5;
                foreach (var a in areas) g.AreaManager.AddDestroyMark(a);

                probe.Records.Clear();
                Field(g, Load("CQ", Cq031), 1, 0);
                JzWmFixture.Settle(g);

                var picks = probe.Records
                    .Where(r => r.Kind == ChoiceRequest.Kind.SelectTarget && (r.Prompt ?? "").Contains("并列最低"))
                    .ToList();
                Assert.AreEqual(0, picks.Count, "唯一最低费用时**不该**弹选择窗（无歧义）");
                int deadCount = new[] { a0, a1, b0, b1 }.Count(c => c.CurrentZone == CardZone.Graveyard);
                Assert.AreEqual(1, deadCount, $"唯一最低角色必须被消灭，且只死这一张（实际 {deadCount}）");
            }
        }

        // ==================== ④ 牺牲回场组：真实卡 JZ035 ====================

        private const string Jz035 = "JZ035_siweiyanmie";
        private const string Jz035Effect = "JZ035_1_SacrificeAndReturnHosts";

        /// <summary>
        /// 【B1-3 · 自定义群体动作／规则死亡】`EffectEngine.ResolveSacrificeAndReturnGroup`
        ///
        /// 真实卡 JZ035「牺牲所有『子类别:宿主』角色，然后逐个回场」。这条路径**不开死亡批次**
        /// （它要求"先完成整批牺牲，再逐个回场"，逐张顺序离场），监听资格同样靠原子操作级作用域。
        ///
        /// 断言要点：
        ///  · 三张宿主角色全部牺牲（进墓地）后各自回场（争夺区），且**不是**留在墓地；
        ///  · 非宿主角色（监听者）不参与牺牲，收到全部 3 条死亡触发；
        ///  · 整次结算只开 1 个排序窗。
        /// </summary>
        [Scenario("SCN-SYS01C-ENTRY-SACRIFICE-RETURN")]
        public void TestDeathEntry_牺牲回场组_整批牺牲后逐个回场且收齐()
        {
            var g = NewGame(2, out var areas);
            var probe = Attach(g);

            var listener = Field(g, DeathListener("entry_host_listener"), 1, 1);   // 非宿主 ⇒ 不被牺牲
            var hosts = new List<CardInstance>
            {
                Field(g, Glass("entry_host_a", defense: 5, "宿主"), 1, 0),
                Field(g, Glass("entry_host_b", defense: 5, "宿主"), 1, 0),
                Field(g, Glass("entry_host_c", defense: 5, "宿主"), 1, 1),
            };
            foreach (var a in areas) g.AreaManager.AddDestroyMark(a);

            // JZ035「思维湮灭」是事务卡（`OnSorceryCast`）⇒ 走真实打出路径，不能用 `ActivateAbility`。
            // 它是红色忠诚 1 的卡，`freePlay` 只免费用不免忠诚 ⇒ 先摆一个红色资产满足忠诚。
            JzWmFixture.Asset(g, 1, CardColor.Red);
            var jz035 = g.CardManager.CreateCardInstance(Load("JZ", Jz035), 1);
            g.ZoneManager.MoveToHand(jz035, 1);
            Priority(g, 1);

            probe.Records.Clear();
            JzWmFixture.Settle(g);   // 打出要求堆叠空（布置期的任何残留触发先结算掉）
            bool played = g.TurnManager.PlayCard(1, jz035.UID, freePlay: true);
            Assert.IsTrue(played, "JZ035 应能打出（0 费，目标无）");
            JzWmFixture.Settle(g);

            foreach (var h in hosts)
                Assert.AreEqual(CardZone.AreaZone, h.CurrentZone,
                    $"★宿主角色 {h.PlayerTemplate?.CardName} 牺牲后应回场（实际 {h.CurrentZone}）");
            Assert.AreEqual(CardZone.AreaZone, listener.CurrentZone, "非宿主角色不得被牺牲");

            var windows = OrderWindows(probe);
            Assert.AreEqual(1, windows.Count, $"整次结算只应开 1 个排序窗（实际 {windows.Count}）");
            Assert.AreEqual(3, windows[0].OptionCount,
                $"★三张宿主的死亡各记一条（实际 {windows[0].OptionCount}）——先进批牺牲再逐个回场，不得漏记");
        }

        private static EffectData FindEffect(PlayerCardData t, string effectId)
            => t.EffectDataList.FirstOrDefault(e => e.EffectId == effectId);
    }
}
