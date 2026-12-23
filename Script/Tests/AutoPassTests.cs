using System;
using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-04】自动让过 / 智能让过 门禁。
    ///
    /// 覆盖两层：
    ///  · **规则层**（`AutoPassRule`，纯函数）：到达判定 / 两种模式的触发条件 / 阻塞红线 / 手牌可打判定；
    ///  · **UI 层**（真实 `ArenaOl.tscn`）：按钮栏存在与文案、下拉项（12 阶段 + 游戏结束、中文显示）、
    ///    点击切换高亮、两种模式互斥、再次点击取消。
    ///
    /// 红线用例（用户原话"需要玩家选择的各种效果还是不能跳过的"）：
    ///  · <see cref="Test_自动让过_模态阻塞时不发"/>；
    ///  · <see cref="Test_智能让过_无可操作内容才让过"/> 里的 blocked / 无投影分支。
    ///
    /// 负例说明（为什么这些断言能抓到"假绿"）：
    ///  · `ShouldAutoPass` 若被写成"只要启用了就返回 true"，`无行动权 / 已到达 / blocked / gameOver`
    ///    四条负例里至少一条会红；
    ///  · `ShouldSmartPass` 若漏掉 `hasPlayableHandCard`，**有牌可打**那条正例（期望 false）会红；
    ///  · `HandHasPlayableCandidate` 的费用用例用 0 费 / 3 费两张探针卡对照 —— 只测 0 费那张会
    ///    "费用检查被整个删掉也全绿"（0 费永远够）。
    /// </summary>
    public class AutoPassTests : TestRunner
    {
        private const string ArenaScenePath = "res://Scenes/Net/ArenaOl.tscn";

        // ==================== 规则层 · 阶段到达 ====================

        /// <summary>
        /// 步骤顺序表：一回合内 12 步各自唯一且递增；`Mulligan` 不属于任何回合 ⇒ -1。
        /// 这张表是"到达判定"的地基，顺序错了整套判定就废（例如把对抗步骤写成按枚举值比）。
        /// </summary>
        public void Test_步骤顺序表_一回合十二步唯一递增且调度不在内()
        {
            var order = new[]
            {
                TurnManager.TurnPhase.StartReset, TurnManager.TurnPhase.StartPrepare,
                TurnManager.TurnPhase.StartDraw, TurnManager.TurnPhase.ActionFirst,
                TurnManager.TurnPhase.ActionSecond, TurnManager.TurnPhase.PreCombat,
                TurnManager.TurnPhase.CombatInvestigation, TurnManager.TurnPhase.CombatStrength,
                TurnManager.TurnPhase.CombatPower, TurnManager.TurnPhase.EndCleanup,
                TurnManager.TurnPhase.EndRecover, TurnManager.TurnPhase.EndPassTurn,
            };
            for (int i = 0; i < order.Length; i++)
                Assert.AreEqual(i, AutoPassRule.StepOrder(order[i]), $"{order[i]} 的步骤序应为 {i}");
            Assert.AreEqual(-1, AutoPassRule.StepOrder(TurnManager.TurnPhase.Mulligan),
                "调度步骤（第 0 回合）不属于任何回合 ⇒ 步骤序 -1");
        }

        /// <summary>
        /// 终点定位：所选步骤还在本回合后面 ⇒ 本回合；已经过去（含就是当前步）⇒ 下一回合。
        /// 这是"直到 X"的方向感——在「先手行动」点"直到重置步骤"，指的是**下一回合**的重置。
        /// </summary>
        public void Test_终点定位_所选步已过则指向下一回合()
        {
            // 当前在 ActionFirst(3)，选 CombatInvestigation(6)：本回合后面 ⇒ 本回合
            var a = AutoPassRule.ArmTarget(4, TurnManager.TurnPhase.ActionFirst,
                (int)TurnManager.TurnPhase.CombatInvestigation);
            Assert.AreEqual(4, a.Turn, "所选步骤在本回合后面 ⇒ 终点回合＝当前回合");
            Assert.AreEqual(6, a.Order, "终点步骤序＝所选步骤");

            // 当前在 ActionFirst(3)，选 StartReset(0)：本回合已过 ⇒ 下一回合
            var b = AutoPassRule.ArmTarget(4, TurnManager.TurnPhase.ActionFirst,
                (int)TurnManager.TurnPhase.StartReset);
            Assert.AreEqual(5, b.Turn, "所选步骤本回合已过 ⇒ 终点回合＝下一回合");
            Assert.AreEqual(0, b.Order, "终点步骤序＝所选步骤");

            // 就是当前这一步 ⇒ 也算"已过"（意思是跳过本回合剩下的），指向下一回合同样一步
            var c = AutoPassRule.ArmTarget(4, TurnManager.TurnPhase.ActionSecond,
                (int)TurnManager.TurnPhase.ActionSecond);
            Assert.AreEqual(5, c.Turn, "所选＝当前步 ⇒ 终点在下一回合");
            Assert.AreEqual(4, c.Order, "终点步骤序仍是所选步骤");

            // 调度步骤（第 0 回合）里点启用 ⇒ 终点落在第 1 回合（调度本身不是回合内的步骤）
            var d = AutoPassRule.ArmTarget(0, TurnManager.TurnPhase.Mulligan,
                (int)TurnManager.TurnPhase.StartDraw);
            Assert.AreEqual(1, d.Turn, "调度步骤里启用 ⇒ 终点回合＝第 1 回合");
            Assert.AreEqual(2, d.Order, "终点步骤序＝所选步骤（抓牌）");
        }

        /// <summary>
        /// 到达判定：同一回合内 序 ≥ 终点序 即算到达（**越过也算**）；跨回合按回合号比。
        ///
        /// 为什么要"越过也算"（本用例的核心，2026-11-06 用户实测"到达步骤没有取消"）：
        /// 免让过步骤（重置/恢复/移交先手）由服务端同帧自动推进、被规则跳过的对抗步骤同理，
        /// 客户端**永远看不到**那一帧 ⇒ 只判等值会一直让到回合结束。
        /// </summary>
        public void Test_到达判定_越过终点也算到达()
        {
            // 同一回合：正好停在终点
            Assert.IsTrue(AutoPassRule.HasReachedTarget(3, TurnManager.TurnPhase.CombatInvestigation, 3, 6),
                "第 3 回合调查对抗＝终点 ⇒ 到达");

            // 同一回合：**越过**终点（恢复步骤被自动推进，客户端只看到移交先手）
            Assert.IsTrue(AutoPassRule.HasReachedTarget(3, TurnManager.TurnPhase.EndPassTurn, 3, 10),
                "终点是恢复步骤但只看到移交先手（恢复被同帧自动推进）⇒ 越过也算到达");

            // 同一回合：还没到
            Assert.IsFalse(AutoPassRule.HasReachedTarget(3, TurnManager.TurnPhase.PreCombat, 3, 6),
                "对抗前窗口在调查对抗之前 ⇒ 未到达");

            // 跨回合：终点在下一回合的同一步 ⇒ 本回合任何步都不算到达（含末步）
            Assert.IsFalse(AutoPassRule.HasReachedTarget(3, TurnManager.TurnPhase.EndPassTurn, 4, 0),
                "终点在下一回合（重置）⇒ 本回合移交先手时仍未到达");
            Assert.IsTrue(AutoPassRule.HasReachedTarget(4, TurnManager.TurnPhase.StartReset, 4, 0),
                "下一回合的重置＝终点 ⇒ 到达");
            // 回合号真的过去了（终点那一步又被跳过）也算到达
            Assert.IsTrue(AutoPassRule.HasReachedTarget(5, TurnManager.TurnPhase.StartDraw, 4, 3),
                "回合号已超过终点回合 ⇒ 越过也算到达（防「终点步被跳过就永远不停」）");

            // 未定位 / 调度步骤：一律不判到达（避免拿到 -1 就当到达而秒取消，或反过来永不停）
            Assert.IsFalse(AutoPassRule.HasReachedTarget(3, TurnManager.TurnPhase.ActionFirst, 3, -1),
                "终点未定位（序 -1）⇒ 不判到达");
            Assert.IsFalse(AutoPassRule.HasReachedTarget(0, TurnManager.TurnPhase.Mulligan, 1, 0),
                "调度步骤不参与到达判定");
        }

        /// <summary>"游戏结束"目标在任何阶段、任何回合都不算到达（只能由 gameOver 收口）。</summary>
        public void Test_游戏结束目标永不因阶段判到达()
        {
            Assert.IsTrue(AutoPassRule.IsGameEndTarget(AutoPassRule.GameEndTarget), "GameEndTarget 应被识别");
            foreach (TurnManager.TurnPhase p in Enum.GetValues(typeof(TurnManager.TurnPhase)))
            {
                // 客户端对"游戏结束"不做坐标定位（序恒为 -1）⇒ 任何阶段都不判到达
                Assert.IsFalse(AutoPassRule.HasReachedTarget(9, p, 9, -1),
                    $"阶段 {p} 不应被判定为到达「游戏结束」");
            }
        }

        // ==================== 规则层 · 自动让过 ====================

        /// <summary>自动让过：有行动权 + 未到终点 + 未被阻塞 才发；四个否定条件各自独立生效。</summary>
        public void Test_自动让过_有行动权且未到目标才发()
        {
            const int turn = 3;
            var phase = TurnManager.TurnPhase.ActionFirst;
            int targetOrder = AutoPassRule.StepOrder(TurnManager.TurnPhase.CombatInvestigation);

            Assert.IsTrue(AutoPassRule.ShouldAutoPass(turn, phase, turn, targetOrder,
                    hasPriority: true, blocked: false, gameOver: false),
                "正例：有行动权且未到目标 → 应让过");
            Assert.IsFalse(AutoPassRule.ShouldAutoPass(turn, phase, turn, targetOrder,
                    hasPriority: false, blocked: false, gameOver: false),
                "负例：没有行动权 → 不应让过");
            Assert.IsFalse(AutoPassRule.ShouldAutoPass(turn, phase, turn, targetOrder,
                    hasPriority: true, blocked: true, gameOver: false),
                "负例：本地有决策模态（需要玩家选择）→ 绝不能让过");
            Assert.IsFalse(AutoPassRule.ShouldAutoPass(turn, phase, turn, targetOrder,
                    hasPriority: true, blocked: false, gameOver: true),
                "负例：对局已结束 → 不应再上行");
            Assert.IsFalse(AutoPassRule.ShouldAutoPass(turn, TurnManager.TurnPhase.CombatInvestigation,
                    turn, targetOrder, hasPriority: true, blocked: false, gameOver: false),
                "负例：已到达目标阶段 → 应停止（而不是继续让过）");
            Assert.IsFalse(AutoPassRule.ShouldAutoPass(turn, TurnManager.TurnPhase.EndCleanup,
                    turn, targetOrder, hasPriority: true, blocked: false, gameOver: false),
                "负例：已越过目标阶段 → 同样应停止（修复「到达步骤不取消」的核心）");
        }

        /// <summary>"直到游戏结束"⇒ 任何阶段（含末尾步骤）都继续让过。</summary>
        public void Test_自动让过_游戏结束目标持续让过()
        {
            const int turn = 2;
            // 游戏结束目标不做坐标定位（序恒 -1）⇒ 任何阶段都不算到达
            Assert.IsTrue(AutoPassRule.ShouldAutoPass(turn, TurnManager.TurnPhase.EndCleanup, turn, -1,
                    hasPriority: true, blocked: false, gameOver: false),
                "「直到游戏结束」在结束步骤也应继续让过");
            Assert.IsTrue(AutoPassRule.ShouldAutoPass(turn, TurnManager.TurnPhase.StartReset, turn, -1,
                    hasPriority: true, blocked: false, gameOver: false),
                "「直到游戏结束」在重置步骤也应继续让过");
            Assert.IsTrue(AutoPassRule.ShouldAutoPass(turn + 3, TurnManager.TurnPhase.StartReset, turn, -1,
                    hasPriority: true, blocked: false, gameOver: false),
                "「直到游戏结束」跨回合也不停（没定位就永不因阶段停）");
            Assert.IsFalse(AutoPassRule.ShouldAutoPass(turn, TurnManager.TurnPhase.EndCleanup, turn, -1,
                    hasPriority: true, blocked: false, gameOver: true),
                "对局真的结束了就停（不是靠阶段判）");
        }

        /// <summary>`IsBlocked` 三个来源（终局 / 模态 / 待回包）任一为真即为真。</summary>
        public void Test_阻塞判定_三来源独立生效()
        {
            Assert.IsTrue(AutoPassRule.IsBlocked(true, false, false), "对局结束应阻塞");
            Assert.IsTrue(AutoPassRule.IsBlocked(false, true, false), "本地决策模态应阻塞");
            Assert.IsTrue(AutoPassRule.IsBlocked(false, false, true), "服务端待回包应阻塞");
            Assert.IsFalse(AutoPassRule.IsBlocked(false, false, false), "都不成立时不应阻塞");
        }

        // ==================== 规则层 · 智能让过 ====================

        /// <summary>智能让过：只有"完全没得做"才让过；有可发动能力 / 有能打的手牌 / 还有基础行动都不许让。</summary>
        public void Test_智能让过_无可操作内容才让过()
        {
            // 正例：有行动权、无模态、有投影、三块内容都没有 → 让过
            Assert.IsTrue(AutoPassRule.ShouldSmartPass(hasPriority: true, blocked: false, gameOver: false,
                    projectionAvailable: true, hasActivatableAbility: false, hasPlayableHandCard: false,
                    hasBasicAction: false),
                "正例：没有任何可操作内容 → 应让过");

            // 只要有一项可操作就不许让过（三条独立负例）
            Assert.IsFalse(AutoPassRule.ShouldSmartPass(true, false, false, true,
                    hasActivatableAbility: true, hasPlayableHandCard: false, hasBasicAction: false),
                "负例：有可发动的激活效果/快速行动 → 不许让过");
            Assert.IsFalse(AutoPassRule.ShouldSmartPass(true, false, false, true,
                    hasActivatableAbility: false, hasPlayableHandCard: true, hasBasicAction: false),
                "负例：手上有能打出的牌 → 不许让过");
            Assert.IsFalse(AutoPassRule.ShouldSmartPass(true, false, false, true,
                    hasActivatableAbility: false, hasPlayableHandCard: false, hasBasicAction: true),
                "负例：还能建立资产/派遣暗藏 → 不许让过（这是 2026-11-05 用户口径）");

            // 判定前提不成立时一律不发
            Assert.IsFalse(AutoPassRule.ShouldSmartPass(false, false, false, true, false, false, false),
                "负例：没有行动权 → 不发");
            Assert.IsFalse(AutoPassRule.ShouldSmartPass(true, true, false, true, false, false, false),
                "负例：有决策模态（需要玩家选择）→ 不发");
            Assert.IsFalse(AutoPassRule.ShouldSmartPass(true, false, true, true, false, false, false),
                "负例：对局结束 → 不发");
            Assert.IsFalse(AutoPassRule.ShouldSmartPass(true, false, false, false, false, false, false),
                "负例：服务端没下发合法性投影 → 算不准 ⇒ 保守不让过");
        }

        public void Test_智能让过_栈顶阶段与空对抗优先于可操作内容()
        {
            Assert.IsTrue(AutoPassRule.ShouldSmartPass(true, false, false, true, true, true, true,
                ownStackTop: true), "自己的牌或效果在栈顶应让过");
            Assert.IsTrue(AutoPassRule.ShouldSmartPass(true, false, false, true, true, true, true,
                phase: TurnManager.TurnPhase.StartDraw), "抓牌步骤应让过");
            Assert.IsTrue(AutoPassRule.ShouldSmartPass(true, false, false, true, true, true, true,
                phase: TurnManager.TurnPhase.CombatStrength, advancesToEmptyContest: true), "下一场对抗双方均为零应让过");
            Assert.IsFalse(AutoPassRule.ShouldSmartPass(true, true, false, true, true, true, true,
                phase: TurnManager.TurnPhase.StartDraw, ownStackTop: true), "等待选择时仍应暂停");
            Assert.IsTrue(AutoPassRule.ShouldSmartPass(true, false, false, true, false, false, false,
                phase: TurnManager.TurnPhase.PreCombat, passBeforeNextContest: false),
                "下一场对抗已有贡献，但完全没有可操作内容时应让过");
            Assert.IsFalse(AutoPassRule.ShouldSmartPass(true, false, false, true, true, false, false,
                phase: TurnManager.TurnPhase.PreCombat, passBeforeNextContest: false),
                "下一场对抗有贡献且仍有可操作内容时保留机会");
            Assert.IsFalse(AutoPassRule.ShouldSmartPass(true, true, false, true, false, false, false,
                phase: TurnManager.TurnPhase.PreCombat, passBeforeNextContest: false),
                "等待选择时不能按无可操作内容自动让过");

            foreach (var phase in new[]
            {
                TurnManager.TurnPhase.ActionFirst, TurnManager.TurnPhase.ActionSecond, TurnManager.TurnPhase.PreCombat,
                TurnManager.TurnPhase.CombatInvestigation, TurnManager.TurnPhase.CombatStrength, TurnManager.TurnPhase.CombatPower,
            })
                Assert.IsFalse(AutoPassRule.ShouldSmartPass(true, false, false, true, true, true, true, phase),
                    $"{phase} 存在可操作内容时应保留优先权");
        }

        // ==================== 规则层 · 手牌可打判定 ====================

        /// <summary>
        /// 费用门禁：0 费在可用费 0 时可打；3 费在可用费 0 时打不出；补足临时费用后又能打。
        /// **三态对照**是必需的：只测 0 费那张，把费用检查整段删掉也会全绿。
        /// </summary>
        public void Test_手牌可打判定_费用不足视为打不出()
        {
            var tm = MakeTurn(priority: 1, TurnManager.TurnPhase.ActionFirst);
            using var tmLifetime = new StandaloneNode(tm);
            var pm = new PlayerManager();   // 无 ZoneManager ⇒ 可用费＝临时费用（初始 0）
            using var pmLifetime = new StandaloneNode(pm);

            var cheap = new CardInstance(new PlayerCardData
            {
                CardName = "0费探针",
                Cost = 0,
                CategoryFlag = CardCategory.Sorcery,
            }, "ap_cheap");
            cheap.ControllerId = 1;

            var pricey = new CardInstance(new PlayerCardData
            {
                CardName = "3费探针",
                Cost = 3,
                CategoryFlag = CardCategory.Sorcery,
            }, "ap_pricey");
            pricey.ControllerId = 1;

            Assert.IsTrue(AutoPassRule.HandHasPlayableCandidate(new[] { cheap }, 1, tm, pm),
                "0 费卡在可用费 0 时应判为可打出");

            Assert.IsFalse(AutoPassRule.HandHasPlayableCandidate(new[] { pricey }, 1, tm, pm),
                "3 费卡在可用费 0 时应判为打不出（否则智能让过会在有牌可打时误让过）");

            pm.GrantTemporaryMana(1, 3);
            Assert.IsTrue(AutoPassRule.HandHasPlayableCandidate(new[] { pricey }, 1, tm, pm),
                "补足 3 点临时费用后，3 费卡应判为可打出");
        }

        /// <summary>时机门禁：不在自己的行动步骤（且堆叠为空）⇒ 手上什么都打不出。</summary>
        public void Test_手牌可打判定_非行动步骤视为打不出()
        {
            var pm = new PlayerManager();
            using var pmLifetime = new StandaloneNode(pm);
            pm.GrantTemporaryMana(1, 9);
            var card = new CardInstance(new PlayerCardData
            {
                CardName = "0费探针",
                Cost = 0,
                CategoryFlag = CardCategory.Sorcery,
            }, "ap_cheap2");
            card.ControllerId = 1;

            // 行动权在 P1，但阶段是 P2 的行动步骤 ⇒ P1 没有基础行动窗
            var tm = MakeTurn(priority: 1, TurnManager.TurnPhase.ActionSecond);
            using var tmLifetime = new StandaloneNode(tm);
            Assert.IsFalse(AutoPassRule.HandHasPlayableCandidate(new[] { card }, 1, tm, pm),
                "P1 在 ActionSecond（P1 是先手）不应有基础行动窗，0 费牌也打不出");

            // 同一张卡、同一费用，换到自己的行动步骤 ⇒ 可打（证明上面那条不是"费用/模板"导致的假阴性）
            var tm2 = MakeTurn(priority: 1, TurnManager.TurnPhase.ActionFirst);
            using var tm2Lifetime = new StandaloneNode(tm2);
            Assert.IsTrue(AutoPassRule.HandHasPlayableCandidate(new[] { card }, 1, tm2, pm),
                "换到自己的行动步骤后同一张卡应判为可打出");

            // C 档对照：含 Response 效果的事务卡在**任何持行动权时刻**都能打（`PlayCard` 只校验优先权），
            // 漏掉这条会把"堆叠空 + 非行动步骤"下的快速行动卡误判成打不出 ⇒ 智能让过误让。
            var responseTmpl = new PlayerCardData
            {
                CardName = "响应探针",
                Cost = 0,
                CategoryFlag = CardCategory.Sorcery,
            };
            responseTmpl.EffectDataList.Add(new Script.Data.Effects.EffectData
            {
                PlayTiming = Script.Data.Effects.PlayTiming.Response,
            });
            var responseCard = new CardInstance(responseTmpl, "ap_resp");
            responseCard.ControllerId = 1;
            Assert.IsTrue(AutoPassRule.HandHasPlayableCandidate(new[] { responseCard }, 1, tm, pm),
                "C 档（含 Response 效果）在非行动步骤但持行动权时应判为可打出");
            // 同一张卡，换到没有行动权的一方 ⇒ 打不出（证明上面不是"只要是响应卡就永远可打"）
            Assert.IsFalse(AutoPassRule.HandHasPlayableCandidate(new[] { responseCard }, 2, tm, pm),
                "没有行动权时 C 档卡也打不出");
        }

        /// <summary>没有权威投影（tm/pm 缺失/空手牌）时的保守口径。</summary>
        public void Test_手牌可打判定_空手牌与缺管理器()
        {
            var pm = new PlayerManager();
            using var pmLifetime = new StandaloneNode(pm);
            var card = new CardInstance(new PlayerCardData { CardName = "探针", Cost = 0, CategoryFlag = CardCategory.Sorcery }, "ap_c3");
            card.ControllerId = 1;

            Assert.IsFalse(AutoPassRule.HandHasPlayableCandidate(null, 1, null, pm), "null 手牌 ⇒ 没有可打的牌");
            Assert.IsFalse(AutoPassRule.HandHasPlayableCandidate(new CardInstance[0], 1, null, pm), "空手牌 ⇒ 没有可打的牌");
            Assert.IsTrue(AutoPassRule.HandHasPlayableCandidate(new[] { card }, 1, null, pm),
                "缺 TurnManager 时算不准时机 ⇒ 保守判为「可能可打」（不许替玩家跳过）");
        }

        // ==================== 规则层 · 基础行动（建立资产 / 派遣暗藏） ====================

        /// <summary>
        /// 【2026-11-05 用户口径】建立资产 / 派遣暗藏**算**可操作内容，但各有三道门，不是永远可做：
        /// 只能在自己的行动步骤 / 各自有次数 / 必须从手牌出；卡牌级门禁照权威实现（【非资产】、角色卡、封锁、费用）。
        ///
        /// 本用例用 **3 费卡 + 1 点费用**做探针：它打不出（隔离"手牌可打"这项），但建立资产不要费用、
        /// 暗藏只要 1 点 ⇒ 能把"基础行动"这一项单独勾出来。
        /// </summary>
        public void Test_基础行动_算可操作内容且受次数阶段手牌约束()
        {
            var tm = MakeTurn(priority: 1, TurnManager.TurnPhase.ActionFirst);
            using var tmLifetime = new StandaloneNode(tm);
            var pm = new PlayerManager();
            using var pmLifetime = new StandaloneNode(pm);
            pm.GrantTemporaryMana(1, 1);   // 1 点：够派暗藏，不够打 3 费牌

            var sorcery = new CardInstance(new PlayerCardData
            {
                CardName = "3费事务探针", Cost = 3, CategoryFlag = CardCategory.Sorcery,
            }, "ap_b1");
            sorcery.ControllerId = 1;

            var character = new CardInstance(new PlayerCardData
            {
                CardName = "3费角色探针", Cost = 3, CategoryFlag = CardCategory.Character,
            }, "ap_b2");
            character.ControllerId = 1;

            // 隔离用对照：这两张此刻都打不出 ⇒ 下面为真的只能是"基础行动"这一项
            Assert.IsFalse(AutoPassRule.HandHasPlayableCandidate(new[] { sorcery }, 1, tm, pm),
                "对照：3 费事务卡在 1 点费用下应判为打不出（否则本用例勾不出基础行动这一项）");

            // ① 建立资产：有次数 + 手上有非【非资产】的牌 ⇒ 可操作（建立资产不要费用）
            Assert.IsTrue(AutoPassRule.HasBasicActionContent(new[] { sorcery }, 1, tm, pm,
                    hasEstablishCharge: true, hasCovertCharge: false, deployCovertBlocked: false),
                "有建立资产次数且手上有牌 ⇒ 应算作可操作内容");

            // ② 次数用尽 ⇒ 不可操作（这就是用户指出的"没次数就不能做了"）
            Assert.IsFalse(AutoPassRule.HasBasicActionContent(new[] { sorcery }, 1, tm, pm,
                    hasEstablishCharge: false, hasCovertCharge: false, deployCovertBlocked: false),
                "两个基础行动次数都用尽 ⇒ 不算可操作");

            // ③ 派遣暗藏：有次数 + 手上有角色卡 + 付得起 1 点 ⇒ 可操作
            Assert.IsTrue(AutoPassRule.HasBasicActionContent(new[] { character }, 1, tm, pm,
                    hasEstablishCharge: false, hasCovertCharge: true, deployCovertBlocked: false),
                "有暗藏次数且手上有角色卡 ⇒ 应算作可操作内容");
            // 同一局面换成事务卡 ⇒ 不可（只有角色卡能暗藏）
            Assert.IsFalse(AutoPassRule.HasBasicActionContent(new[] { sorcery }, 1, tm, pm,
                    hasEstablishCharge: false, hasCovertCharge: true, deployCovertBlocked: false),
                "事务卡不能派遣暗藏 ⇒ 不算可操作");
            // 被 JC068 全局封锁 ⇒ 不可
            Assert.IsFalse(AutoPassRule.HasBasicActionContent(new[] { character }, 1, tm, pm,
                    hasEstablishCharge: false, hasCovertCharge: true, deployCovertBlocked: true),
                "被封锁秘密派遣 ⇒ 不算可操作");
            // 费用不足 ⇒ 不可（暗藏基础费用 1）
            var broke = new PlayerManager();   // 0 点可用费
            using var brokeLifetime = new StandaloneNode(broke);
            Assert.IsFalse(AutoPassRule.HasBasicActionContent(new[] { character }, 1, tm, broke,
                    hasEstablishCharge: false, hasCovertCharge: true, deployCovertBlocked: false),
                "付不起 1 点派遣费用 ⇒ 不算可操作");

            // ④ 只能在自己的行动步骤：P1 是先手，ActionSecond 里 P1 没有基础行动窗
            var tmOther = MakeTurn(priority: 1, TurnManager.TurnPhase.ActionSecond);
            using var tmOtherLifetime = new StandaloneNode(tmOther);
            Assert.IsFalse(AutoPassRule.HasBasicActionContent(new[] { sorcery }, 1, tmOther, pm,
                    hasEstablishCharge: true, hasCovertCharge: true, deployCovertBlocked: false),
                "不是自己的行动步骤 ⇒ 两个基础行动都不可用 ⇒ 不算可操作");

            // ⑤ 手牌空 ⇒ 两个基础行动都做不了
            Assert.IsFalse(AutoPassRule.HasBasicActionContent(new CardInstance[0], 1, tm, pm,
                    hasEstablishCharge: true, hasCovertCharge: true, deployCovertBlocked: false),
                "手牌为空 ⇒ 不算可操作");

            // ⑥ 建立资产的卡牌级门禁：【非资产】的卡不能拿去做资产
            var nonAssetTmpl = new PlayerCardData
            {
                CardName = "非资产探针", Cost = 0, CategoryFlag = CardCategory.Sorcery,
            };
            nonAssetTmpl.EffectDataList.Add(Script.Data.Effects.KeywordEffects.NonAsset());
            var nonAsset = new CardInstance(nonAssetTmpl, "ap_b3");
            nonAsset.ControllerId = 1;
            Assert.IsFalse(AutoPassRule.HasBasicActionContent(new[] { nonAsset }, 1, tm, pm,
                    hasEstablishCharge: true, hasCovertCharge: false, deployCovertBlocked: false),
                "带【非资产】的卡不能用于建立资产 ⇒ 只剩这张手牌时不算可操作");

            // ⑦ 缺管理器 ⇒ 算不准 ⇒ 保守判为"有内容"（不许替玩家跳过）
            Assert.IsTrue(AutoPassRule.HasBasicActionContent(new[] { sorcery }, 1, null, pm,
                    hasEstablishCharge: true, hasCovertCharge: true, deployCovertBlocked: false),
                "缺 TurnManager 时算不准 ⇒ 保守判为可操作");
        }

        /// <summary>
        /// 次数投影：**未收到快照**时按"还有次数"（保守，绝不让智能让过偷偷跳过还没用的基础行动）；
        /// 收到后按权威值走。这条守的是"客户端复现不出服务端计数"这个前提，掉了就会静默误让。
        /// </summary>
        public void Test_基础行动次数投影_未下发按有次数走快照后按权威值()
        {
            var pm = new PlayerManager();
            using var pmLifetime = new StandaloneNode(pm);
            Assert.IsTrue(pm.HasEstablishAssetChargeProjected(1), "未收到快照 ⇒ 建立资产按「还有次数」处理");
            Assert.IsTrue(pm.HasDeployCovertChargeProjected(1), "未收到快照 ⇒ 派遣暗藏按「还有次数」处理");

            // 走真实快照路径（服务端 ToSnapshot → 客户端 ApplySnapshot）
            pm.ApplySnapshot(new List<Script.Net.PlayerSnapshot>
            {
                new Script.Net.PlayerSnapshot { PlayerId = 1, DeployCovertCount = 0, EstablishAssetCount = 1 },
                new Script.Net.PlayerSnapshot { PlayerId = 2, DeployCovertCount = 1, EstablishAssetCount = 0 },
            });
            Assert.IsFalse(pm.HasDeployCovertChargeProjected(1), "快照说暗藏次数 0 ⇒ 按已用尽处理");
            Assert.IsTrue(pm.HasEstablishAssetChargeProjected(1), "快照说资产次数 1 ⇒ 按还有次数处理");
            Assert.IsTrue(pm.HasDeployCovertChargeProjected(2), "另一名玩家按自己的条目走（不是共用一份）");
            Assert.IsFalse(pm.HasEstablishAssetChargeProjected(2), "另一名玩家按自己的条目走（资产 0）");

            // 全量赋值：下一份快照把上一份的 0 刷新回 1（防止"旧次数漏到下一份/下一局"）
            pm.ApplySnapshot(new List<Script.Net.PlayerSnapshot>
            {
                new Script.Net.PlayerSnapshot { PlayerId = 1, DeployCovertCount = 1, EstablishAssetCount = 1 },
            });
            Assert.IsTrue(pm.HasDeployCovertChargeProjected(1), "新快照次数恢复为 1 ⇒ 应重新按「还有次数」处理");

            // 老服务端不下发（缺省 -1）⇒ 不写入投影 ⇒ 仍按"还有次数"（保守）
            var legacy = new PlayerManager();
            using var legacyLifetime = new StandaloneNode(legacy);
            legacy.ApplySnapshot(new List<Script.Net.PlayerSnapshot>
            {
                new Script.Net.PlayerSnapshot { PlayerId = 1 },
            });
            Assert.IsTrue(legacy.HasEstablishAssetChargeProjected(1), "快照未携带次数字段 ⇒ 保持保守（有次数）");
        }

        // ==================== 接入层 · 免让过步骤被跳过也收工 ====================

        /// <summary>
        /// 【用户实测 2026-11-06】**真装配链路**（ClientMatchView 投影 → ArenaOl.TickAutoPass）：
        /// 终点选「恢复步骤」时，服务端会把 恢复 → 移交先手 → 下一回合重置 → 准备 在同一帧里自动推进，
        /// 客户端**根本收不到"恢复步骤"那一帧**。旧实现判 `阶段 == 目标` ⇒ 永远不成立 ⇒ 一直让到回合结束。
        ///
        /// 本用例走真实快照下行，只断言"最终是否收工"，不去抠实现细节：
        ///  ① 还在结束步骤 ⇒ 保持启用；
        ///  ② 快照跳过恢复步骤（直接到下一回合准备）⇒ 必须取消。
        /// </summary>
        public void Test让过预告_复用跳过步骤且查询不消耗()
        {
            var game = new GameInitializer { DebugSeed = 131 };
            using var gameLifetime = new StandaloneNode(game);
            game.InitializeAll();
            game.PlayerActionService.SetupInitialAreas(1);
            var tm = game.TurnManager;
            var area = game.AreaManager.GetOrderedAreaUids()[0];
            game.EffectEngine.RegisterAreaCombatSkipThisTurn(area, new List<string> { "调查" });
            tm.FirstPlayerId = 1;
            tm.EnterPhase(TurnManager.TurnPhase.ActionFirst);
            Assert.AreEqual("后手行动步骤", game.BuildSnapshotFor(1).View.PassDestination);
            Assert.IsTrue(tm.PreviewPassDestination(2) == null);
            tm.EnterPhase(TurnManager.TurnPhase.ActionSecond);
            Assert.AreEqual(2, tm.PriorityPlayerId);
            Assert.AreEqual("机动轮", tm.PreviewPassDestination(2));
            var stream = new Script.Net.SnapshotStreamState();
            var wire = stream.BuildWire(game.BuildSnapshotFor(2));
            var full = Script.Net.SnapshotSerializer.Deserialize(wire.Substring(Script.Net.SnapshotSerializer.SnapPrefix.Length));
            Assert.AreEqual("机动轮", full.View.PassDestination);
            full.View.PassDestination = null;
            Assert.AreEqual("机动轮", ArenaOl.PassLabelForSeat(full, 2));
            Assert.IsNull(ArenaOl.PassLabelForSeat(full, 1));
            full.Stack.Add(new Script.Net.StackEntrySnap());
            Assert.IsNull(ArenaOl.PassLabelForSeat(full, 2));
            full.Stack.Clear();
            tm.Pass(tm.PriorityPlayerId);
            Assert.AreEqual("机动轮", game.BuildSnapshotFor(tm.PriorityPlayerId).View.PassDestination);
            tm.Pass(tm.PriorityPlayerId);
            Assert.AreEqual(TurnManager.TurnPhase.PreCombat, tm.CurrentPhase);
            var expected = tm.PreviewPassDestination(tm.PriorityPlayerId);
            var legacy = game.BuildSnapshotFor(tm.PriorityPlayerId);
            legacy.View.PassDestination = null;
            Assert.AreEqual(expected, ArenaOl.PassLabelForSeat(legacy, tm.PriorityPlayerId));
            Assert.IsTrue(expected?.Contains("战斗") == true, "先手预告也要跳过调查");
            tm.Pass(tm.PriorityPlayerId);
            int seat = tm.PriorityPlayerId;
            Assert.AreEqual(2, seat);
            var deltaWire = stream.BuildWire(game.BuildSnapshotFor(2));
            var delta = Script.Net.SnapshotSerializer.DeserializeDelta(deltaWire.Substring(Script.Net.SnapshotSerializer.DeltaPrefix.Length));
            var projected = Script.Net.SnapshotDeltaApply.Apply(full, delta);
            Assert.AreEqual(expected, ArenaOl.PassLabelForSeat(projected, 2));
            string warning = ArenaOl.PassWarning(projected, 2);
            Assert.IsTrue(warning?.Contains("调查步骤已经跳过") == true && warning.Contains(expected), warning);
            var label = game.BuildSnapshotFor(seat).View.PassDestination;
            Assert.IsTrue(label?.Contains("战斗") == true, label);
            Assert.AreEqual(label, tm.PreviewPassDestination(seat));
            Assert.AreEqual(seat, tm.PriorityPlayerId);
            Assert.AreEqual(TurnManager.TurnPhase.PreCombat, tm.CurrentPhase);
            tm.Pass(seat);
            Assert.AreEqual(label, tm.CurrentPhaseDisplayName);
        }

        public void Test让过标红_仅自身行动及机动对抗下回合()
        {
            var snap = MakeSnap(1, TurnManager.TurnPhase.ActionFirst, 1);
            Assert.IsTrue(ArenaOl.PassShouldBeRed(snap, 1, ArenaOl.PassLabelForSeat(snap, 1)));
            snap.PriorityPlayerId = 2;
            Assert.IsFalse(ArenaOl.PassShouldBeRed(snap, 2, ArenaOl.PassLabelForSeat(snap, 2)));
            snap.CurrentPhase = (int)TurnManager.TurnPhase.ActionSecond;
            Assert.IsTrue(ArenaOl.PassShouldBeRed(snap, 2, ArenaOl.PassLabelForSeat(snap, 2)));
            snap.CurrentPhase = (int)TurnManager.TurnPhase.StartDraw;
            Assert.IsFalse(ArenaOl.PassShouldBeRed(snap, 2, "先手行动步骤"));
            Assert.IsTrue(ArenaOl.PassShouldBeRed(snap, 2, "机动轮"));
            Assert.IsTrue(ArenaOl.PassShouldBeRed(snap, 2, "2地区调查步骤"));
            Assert.IsTrue(ArenaOl.PassShouldBeRed(snap, 2, "2地区势力步骤（追加）"));
            Assert.IsTrue(ArenaOl.PassShouldBeRed(snap, 2, "移交先手"));
            Assert.IsFalse(ArenaOl.PassShouldBeRed(snap, 2, "结束步骤"));
            Assert.IsTrue(ArenaOl.PassShouldBeRed(snap, 2, "恢复步骤"), "恢复及移交先手自动衔接到下回合");
            snap.Stack.Add(new StackEntrySnap());
            Assert.IsFalse(ArenaOl.PassShouldBeRed(snap, 2, ArenaOl.PassLabelForSeat(snap, 2)));
        }

        public void Test强化提示_行动归属及连续跳过()
        {
            var first = MakeSnap(1, TurnManager.TurnPhase.ActionFirst, 1);
            Assert.AreEqual("双方让过后将进入后手行动步骤，是否继续让过？", ArenaOl.PassWarning(first, 1));
            first.PassedSeatsMask = 2;
            Assert.AreEqual("继续让过将进入后手行动步骤，是否继续让过？", ArenaOl.PassWarning(first, 1));
            first.PassedSeatsMask = 0;
            first.PriorityPlayerId = 2;
            Assert.IsNull(ArenaOl.PassWarning(first, 2));
            var second = MakeSnap(1, TurnManager.TurnPhase.ActionSecond, 2);
            Assert.IsNotNull(ArenaOl.PassWarning(second, 2));
            second.Stack.Add(new StackEntrySnap());
            Assert.IsNull(ArenaOl.PassWarning(second, 2));
            var snap = MakeSnap(1, TurnManager.TurnPhase.CombatStrength, 2);
            snap.CombatAreaNo = 1;
            snap.AreaCards.Add(new ZoneCardRef { Uid = "b", ZoneDetailId = "2" });
            snap.AreaCards.Add(new ZoneCardRef { Uid = "a", ZoneDetailId = "1" });
            snap.SkippedAreaContests = new() { ["a"] = 5, ["b"] = 1 };
            var message = ArenaOl.PassWarning(snap, 2);
            Assert.IsTrue(message != null && message.Contains("1地区势力步骤、2地区调查步骤")
                && message.Contains("2地区战斗步骤") && !message.Contains("1地区调查步骤"), message);
            snap.SkippedAreaContests["b"] = 7;
            Assert.IsTrue(ArenaOl.PassWarning(snap, 2).Contains("进入结束步骤"));
            snap.CurrentPhase = (int)TurnManager.TurnPhase.CombatPower;
            snap.View = new GameViewSnap { ViewerPlayerId = 2, PassDestination = "1地区势力步骤（追加）" };
            Assert.IsNull(ArenaOl.PassWarning(snap, 2), "追加对抗优先，不能预告后面的跳过");
        }

        public void Test强化提示_手动让过取消确认及过期()
        {
            var arena = MakeArena(out var host);
            using var client = new ClientMatchView(new NetClientCardManager(), 1, ownsCardManager: true);
            var setting = typeof(GameHints).GetProperty("ConfirmPass",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            bool old = GameHints.ConfirmPass;
            int sent = 0;
            client.BindSender((kind, args) => { if (kind == PlayerIntent.Kind.Pass) sent++; return "ok"; }, null);
            Window Current()
            {
                foreach (var child in arena.GetChildren())
                    if (child is Window w && w.Visible && w.Title == "确认让过") return w;
                return null;
            }
            try
            {
                setting.SetValue(null, true);
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.ActionFirst, 1));
                arena.AttachMatchClient(client, 1);
                var pass = arena.GetNode<Button>("Player1Area/PassActionBar/PassButton");
                pass.EmitSignal(Button.SignalName.Pressed);
                var first = Current();
                Assert.IsNotNull(first);
                Assert.IsFalse(arena.PassAsPriority());
                Assert.AreEqual(0, sent);
                first.GetNode<Button>("Content/Actions/Cancel").EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual(0, sent);
                Assert.IsNull(Current());
                arena.PassAsPriority();
                var confirm = Current().GetNode<Button>("Content/Actions/Confirm");
                confirm.EmitSignal(Button.SignalName.Pressed);
                confirm.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual(1, sent);
                arena.DoPass(1);
                var stale = Current().GetNode<Button>("Content/Actions/Confirm");
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.ActionFirst, 2));
                Assert.IsNull(Current());
                stale.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual(1, sent);
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.ActionFirst, 1));
                setting.SetValue(null, false);
                arena.DoPass(1);
                Assert.AreEqual(2, sent);
                Assert.IsNull(Current());
                arena.ActivateAutoPass(AutoPassRule.GameEndTarget);
                arena.TickAutoPassForTest();
                Assert.AreEqual(3, sent);
                Assert.IsNull(Current());
            }
            finally
            {
                setting.SetValue(null, old);
                FreeArena(host, arena);
            }
        }

        public void Test强化提示_自动让过() => CheckAutoWarning(false);
        public void Test强化提示_智能让过() => CheckAutoWarning(true);

        private static void CheckAutoWarning(bool smart)
        {
            var arena = MakeArena(out var host);
            using var client = new ClientMatchView(new NetClientCardManager(), 1, ownsCardManager: true);
            var setting = typeof(GameHints).GetProperty("ConfirmPass",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            bool old = GameHints.ConfirmPass;
            int sent = 0;
            client.BindSender((kind, args) => { if (kind == PlayerIntent.Kind.Pass) sent++; return "ok"; }, null);
            Window Current()
            {
                foreach (var child in arena.GetChildren())
                    if (child is Window w && w.Visible && w.Title == "确认让过") return w;
                return null;
            }
            void Start()
            {
                if (smart) FindByName<Button>(arena, "SmartPassButton").EmitSignal(Button.SignalName.Pressed);
                else arena.ActivateAutoPass(AutoPassRule.GameEndTarget);
                arena.TickAutoPassForTest();
            }
            GameSnapshot Snap(TurnManager.TurnPhase phase)
            {
                var snap = MakeSnap(1, phase, 1);
                snap.View = new GameViewSnap { ViewerPlayerId = 1 };
                return snap;
            }
            try
            {
                setting.SetValue(null, true);
                client.ApplySnapshot(Snap(TurnManager.TurnPhase.ActionFirst));
                arena.AttachMatchClient(client, 1);
                Start();
                var first = Current();
                Assert.IsNotNull(first, "空堆叠自动操作必须先确认");
                arena.TickAutoPassForTest();
                Assert.AreEqual(first, Current());
                Assert.AreEqual(0, sent);
                first.GetNode<Button>("Content/Actions/Cancel").EmitSignal(Button.SignalName.Pressed);
                arena.TickAutoPassForTest();
                Assert.IsNull(Current());
                Assert.IsFalse(arena.AutoPassActiveForTest || arena.SmartPassActiveForTest);
                Assert.AreEqual(0, sent);
                Start();
                var confirm = Current().GetNode<Button>("Content/Actions/Confirm");
                confirm.EmitSignal(Button.SignalName.Pressed);
                confirm.EmitSignal(Button.SignalName.Pressed);
                arena.TickAutoPassForTest();
                Assert.IsNull(Current());
                Assert.AreEqual(1, sent);
                Assert.AreEqual(1, arena.AutoPassSentCountForTest);
                Assert.IsTrue(smart ? arena.SmartPassActiveForTest : arena.AutoPassActiveForTest);
                var skip = Snap(TurnManager.TurnPhase.PreCombat);
                skip.AreaCards.Add(new ZoneCardRef { Uid = "area", ZoneDetailId = "1" });
                skip.SkippedAreaContests = new() { ["area"] = 1 };
                client.ApplySnapshot(skip);
                arena.TickAutoPassForTest();
                Assert.IsNotNull(Current(), "连续模式遇到跳过也要再次确认");
                var stale = Current().GetNode<Button>("Content/Actions/Confirm");
                Assert.AreEqual(1, sent);
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.PreCombat, 2));
                stale.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual(1, sent);
                Assert.IsNull(Current());
                setting.SetValue(null, false);
                client.ApplySnapshot(skip);
                arena.TickAutoPassForTest();
                Assert.IsNull(Current());
                Assert.AreEqual(2, sent);
            }
            finally
            {
                setting.SetValue(null, old);
                FreeArena(host, arena);
            }
        }

        public void TestUi_右上角工具默认收起且连续让过和原子锁期间可用()
        {
            var arena = MakeArena(out var host);
            using var client = new ClientMatchView(new NetClientCardManager(), 1, ownsCardManager: true);
            try
            {
                GameSnapshot Snap(TurnManager.TurnPhase phase, string match = "tool-lock")
                {
                    var snap = MakeSnap(1, phase, priority: 1);
                    snap.PublicHistoryMatchId = match;
                    snap.ActionWindowLocked = true;
                    return snap;
                }
                client.ApplySnapshot(Snap(TurnManager.TurnPhase.StartDraw));
                arena.AttachMatchClient(client, 1);
                var pad = arena.GetNode<Script.UI.Pm.PmPad>("PmPad");
                var history = arena.GetNode<MatchHistoryDrawer>("MatchHistory");
                var settings = arena.GetNode<Button>("SettingsButton");
                void Click(Button button)
                {
                    Assert.IsTrue(button.IsVisibleInTree() && !button.Disabled, button.Text);
                    GuiInputDriver.Click(arena, button.GetGlobalRect().GetCenter());
                }
                Assert.IsFalse(pad.IsOpen || history.IsOpen);
                Assert.IsNull(arena.GetNodeOrNull<SettingsWindow>("SettingsWindow"));
                pad.SetCollapsed(false);
                pad.RestoreLayout();
                Assert.IsFalse(pad.IsOpen, "旧布局只能恢复位置");
                arena.ActivateAutoPass(AutoPassRule.GameEndTarget);
                arena.EnablePhaseBanner = true;
                client.ApplySnapshot(Snap(TurnManager.TurnPhase.StartDraw));
                client.ApplySnapshot(Snap(TurnManager.TurnPhase.ActionFirst));
                arena._Process(0);
                Assert.IsTrue(arena.ActivePhaseBanner.IsPlaying);
                int sent = arena.IntentSentCountForTest;
                Click(pad.EntryButton);
                Assert.IsTrue(pad.IsOpen, "PM 可展开");
                Click(history.EntryButton);
                Assert.IsTrue(history.IsOpen && !pad.IsOpen, "历史可展开");
                Click(settings);
                var dialog = arena.GetNode<SettingsWindow>("SettingsWindow");
                Assert.IsTrue(dialog.Visible && !dialog.GuiDisableInput && !history.IsOpen);
                var mode = dialog.GetNode<OptionButton>("Content/HandPlayMode");
                Assert.IsFalse(mode.GetPopup().GuiDisableInput);
                client.ApplySnapshot(Snap(TurnManager.TurnPhase.ActionSecond));
                arena._Process(0.1);
                Assert.IsTrue(dialog.Visible && !dialog.GuiDisableInput);
                Assert.IsFalse(mode.GetPopup().GuiDisableInput);
                dialog.YieldToMatch();
                Click(pad.EntryButton);
                Assert.IsTrue(pad.IsOpen);
                arena.DoPass(1);
                arena.TickAutoPassForTest();
                Assert.AreEqual(sent, arena.IntentSentCountForTest);
                Assert.IsTrue(arena.AutoPassActiveForTest);
                client.ApplySnapshot(Snap(TurnManager.TurnPhase.ActionSecond, "tool-next"));
                Assert.IsFalse(pad.IsOpen || history.IsOpen || dialog.Visible, "新对局收起全部工具");
            }
            finally { FreeArena(host, arena); }
        }

        public void TestUi_阶段横幅_锁住手动和自动让过并在最新阶段释放()
        {
            var arena = MakeArena(out var host);
            using var client = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
            var window = new Window { Visible = false };
            arena.AddChild(window);
            try
            {
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.StartDraw, priority: 1));
                arena.AttachMatchClient(client, 1);
                arena.ActivateAutoPass(AutoPassRule.GameEndTarget);
                var pass = arena.GetNode<Button>("Player1Area/PassActionBar/PassButton");
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.StartDraw, priority: 2));
                Assert.IsTrue(pass.Disabled, "优先权交给对方时让过按钮置灰");
                Assert.AreEqual("让过\n ", pass.Text);
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.StartDraw, priority: 1, stackBusy: true));
                Assert.IsFalse(pass.Disabled, "堆叠非空时拿回行动权也应恢复按钮");
                Assert.AreEqual("让过\n ", pass.Text);
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.StartDraw, priority: 2, stackBusy: true));
                Assert.IsTrue(pass.Disabled, "即使预告文案无变化也要禁用");
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.StartDraw, priority: 1));
                Assert.IsFalse(pass.Disabled);
                Assert.IsTrue(pass.Text.Contains("先手行动步骤"));
                arena.EnablePhaseBanner = true;
                var bar = arena.GetNode<HBoxContainer>("Player1Area/PassActionBar");
                var before = MakeSnap(1, TurnManager.TurnPhase.StartDraw, priority: 1);
                before.View = new Script.Net.GameViewSnap { ViewerPlayerId = 1, PassDestination = "先手行动步骤" };
                client.ApplySnapshot(before);
                Assert.IsTrue(pass.Text.Contains("双方让过后"));
                before.PassedSeatsMask = 2;
                client.ApplySnapshot(before);
                Assert.IsFalse(pass.Text.Contains("双方让过后"), "对方已经让过，移除条件说明");
                Assert.IsTrue(pass.Text.Contains("先手行动步骤") && pass.CustomMinimumSize.X >= 160 && pass.CustomMinimumSize.Y >= 52);
                var red = ((StyleBoxFlat)pass.GetThemeStylebox("normal")).BgColor;
                Assert.IsFalse(red.R > red.G * 2, "抓牌步骤推进到行动步骤仅预告，不标红");
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.StartDraw, priority: 1));
                Assert.IsTrue(pass.Text.Contains("先手行动步骤") && pass.Text.Contains("双方让过后"), "旧服快照也有预告");
                var auto = FindByName<Button>(bar, "AutoPassButton");
                var smart = bar.GetNode<Button>("SmartPassButton");
                var picker = FindByName<OptionButton>(bar, "AutoPassPhasePicker");
                // 无头用例手动驱动帧，容器的延迟排版尚未执行。
                const int sortChildren = (int)Container.NotificationSortChildren;
                bar.Notification(sortChildren);
                var group = bar.GetNode<PanelContainer>("AutoPassGroup");
                group.Notification(sortChildren);
                auto.GetParent().Notification(sortChildren);
                foreach (var button in new Button[] { picker, smart,
                    arena.GetNode<Button>("Player1Area/EstablishAssetButton"),
                    arena.GetNode<Button>("Player1Area/DeployCovertButton") })
                {
                    Assert.AreEqual(auto.Size.Y, button.Size.Y, button.Name.ToString());
                    Assert.IsTrue(Mathf.Abs(auto.GetGlobalRect().GetCenter().Y - button.GetGlobalRect().GetCenter().Y) <= 1,
                        $"底栏中心不齐 {button.Name} {button.GetGlobalRect()} {auto.GetGlobalRect()}");
                }

                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.ActionFirst, priority: 1));
                Assert.IsTrue(arena.ActivePhaseBanner.IsPlaying);
                Assert.IsFalse(arena.GetViewport().GuiDisableInput, "根视口必须留出两个设置按钮的输入");
                Assert.IsTrue(window.GuiDisableInput);
                Assert.IsTrue(pass.Disabled);
                Assert.IsTrue(picker.Disabled);
                Assert.IsFalse(auto.Disabled);
                Assert.IsFalse(smart.Disabled);
                Assert.IsFalse(arena.AllowsPhasePassInput(new InputEventKey { Keycode = Key.Space, Pressed = true }));
                Assert.IsFalse(arena.AllowsPhasePassInput(Press(pass)), "手动让过位置不放行鼠标输入");
                Assert.IsTrue(arena.AllowsPhasePassInput(Press(auto)), "自动让过位置放行鼠标输入");
                auto.EmitSignal(Button.SignalName.Pressed);
                Assert.IsFalse(arena.AutoPassActiveForTest);
                Assert.IsTrue(arena.AllowsPhasePassInput(Press(smart)), "智能让过位置放行鼠标输入");
                smart.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(arena.SmartPassActiveForTest);
                Assert.IsFalse(arena.PassAsPriority());
                int sent = arena.IntentSentCountForTest;
                arena.DoPass(1);
                arena.TickAutoPassForTest();
                Assert.AreEqual(sent, arena.IntentSentCountForTest);
                Assert.AreEqual(0, arena.AutoPassSentCountForTest);

                arena._Process(0.3);
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.ActionSecond, priority: 1));
                Assert.AreEqual(TurnManager.GetPhaseDisplayName(TurnManager.TurnPhase.ActionSecond),
                    arena.ActivePhaseBanner.CurrentTitle);
                arena._Process(0.4);
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.ActionSecond, priority: 1));
                Assert.IsTrue(arena.ActivePhaseBanner.IsPlaying);
                Assert.IsTrue(arena.AllowsPhasePassInput(Press(auto)));
                auto.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(arena.AutoPassActiveForTest);
                Assert.IsFalse(arena.SmartPassActiveForTest);
                arena.TickAutoPassForTest();
                Assert.AreEqual(0, arena.AutoPassSentCountForTest);
                arena._Process(0.25);

                Assert.IsFalse(arena.ActivePhaseBanner.IsPlaying);
                Assert.IsFalse(pass.Disabled);
                Assert.IsFalse(window.GuiDisableInput);
                Assert.AreEqual(1, arena.AutoPassSentCountForTest);

                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.PreCombat, priority: 1));
                auto.EmitSignal(Button.SignalName.Pressed);
                Assert.IsFalse(arena.AutoPassActiveForTest);
                arena._Process(PhaseBanner.Duration);
                Assert.AreEqual(1, arena.AutoPassSentCountForTest);
            }
            finally
            {
                FreeArena(host, arena);
            }

            static InputEventMouseButton Press(Button button) => new()
            {
                ButtonIndex = MouseButton.Left,
                Pressed = true,
                Position = button.GetGlobalTransformWithCanvas() * (button.Size * 0.5f),
            };
        }

        public void TestUi_弹窗关闭立即释放并只提交一次()
        {
            var arena = MakeArena(out var host);
            try
            {
                var first = new OnlineActivationChoiceWindow { Visible = false };
                var second = new OnlineNoticeWindow { Visible = false };
                arena.AddChild(first);
                arena.AddChild(second);
                int replies = 0;
                first.Init(new List<ActivationChoiceItem>
                {
                    new() { Label = "继续", OnChosen = () =>
                    {
                        Assert.IsFalse(first.Visible);
                        Assert.IsTrue(first.IsQueuedForDeletion());
                        WindowCenter.PopupCentered(second);
                        replies++;
                    } },
                });
                PopupTransition.Track(first, animateInHeadlessTest: true);
                WindowCenter.PopupCentered(first);
                var surface = first.GetNode<Panel>(UITheme.DialogBackgroundName);
                Assert.AreEqual(0f, surface.Modulate.A);
                var option = (Button)System.Linq.Enumerable.First(first.FindChildren("*", "Button", true, false),
                    node => node is Button button && button.Text == "继续");
                option.EmitSignal(Button.SignalName.Pressed);
                option.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(second.Visible);
                Assert.AreEqual(1, replies);
                Assert.AreEqual(1f, surface.Modulate.A);
            }
            finally
            {
                FreeArena(host, arena);
            }
        }

        public void TestUi_自动让过_免让过步骤被跳过也会取消()
        {
            var arena = MakeArena(out var host);
            Script.Net.Godot.ClientMatchView client = null;
            try
            {
                client = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.EndCleanup, priority: 1));
                arena.AttachMatchClient(client, 1);

                // 终点＝恢复步骤（免让过步骤，客户端可能看不到它）
                arena.ActivateAutoPass((int)TurnManager.TurnPhase.EndRecover);
                Assert.IsTrue(arena.AutoPassActiveForTest, "应启用自动让过（终点＝恢复步骤）");

                // 首个 Tick 才定位终点坐标（第 1 回合 / 序 10）；此时还在结束步骤(序 9) ⇒ 不到终点
                arena.TickAutoPassForTest();
                Assert.IsTrue(arena.AutoPassActiveForTest, "还在结束步骤 ⇒ 未到终点，应保持启用");

                // 服务端把 恢复 → 移交先手 → 第2回合重置 → 准备 一路自动推进；客户端这一帧只看到「准备步骤」
                client.ApplySnapshot(MakeSnap(2, TurnManager.TurnPhase.StartPrepare, priority: 1));
                arena.TickAutoPassForTest();
                Assert.IsFalse(arena.AutoPassActiveForTest,
                    "恢复步骤被同帧自动推进（客户端只看到后续阶段）⇒ 必须自动取消，不能一路让到回合结束");
            }
            finally
            {
                client?.Dispose();
                FreeArena(host, arena);
            }
        }

        /// <summary>同一链路的对照：终点在**本回合后面**时，走到它才取消、之前不动。</summary>
        public void TestUi_自动让过_同回合走到终点才取消()
        {
            var arena = MakeArena(out var host);
            Script.Net.Godot.ClientMatchView client = null;
            try
            {
                client = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.PreCombat, priority: 1));
                arena.AttachMatchClient(client, 1);

                arena.ActivateAutoPass((int)TurnManager.TurnPhase.CombatInvestigation);
                arena.TickAutoPassForTest();
                Assert.IsTrue(arena.AutoPassActiveForTest, "还在对抗前窗口 ⇒ 未到终点，保持启用");

                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.CombatInvestigation, priority: 1));
                arena.TickAutoPassForTest();
                Assert.IsFalse(arena.AutoPassActiveForTest, "走到调查对抗（终点）⇒ 应取消");
            }
            finally
            {
                client?.Dispose();
                FreeArena(host, arena);
            }
        }

        /// <summary>
        /// 同一回合内**越过**被跳过的对抗步骤也要取消：终点＝战斗对抗，但本地区该种对抗被规则略过
        /// （JC098「略过对抗」/ 该种对抗无内容），客户端从调查对抗直接跳到势力对抗 —— 不取消就会一路让下去。
        /// </summary>
        public void TestUi_自动让过_同回合越过被跳过的对抗步骤也取消()
        {
            var arena = MakeArena(out var host);
            Script.Net.Godot.ClientMatchView client = null;
            try
            {
                client = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.PreCombat, priority: 1));
                arena.AttachMatchClient(client, 1);

                arena.ActivateAutoPass((int)TurnManager.TurnPhase.CombatStrength);
                arena.TickAutoPassForTest();
                Assert.IsTrue(arena.AutoPassActiveForTest, "对抗前窗口 ⇒ 战斗对抗还没到，保持启用");

                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.CombatInvestigation, priority: 1));
                arena.TickAutoPassForTest();
                Assert.IsTrue(arena.AutoPassActiveForTest, "调查对抗在战斗对抗之前 ⇒ 仍保持启用");

                client.ApplySnapshot(MakeSnap(1, TurnManager.TurnPhase.CombatPower, priority: 1));
                arena.TickAutoPassForTest();
                Assert.IsFalse(arena.AutoPassActiveForTest,
                    "战斗对抗被略过、客户端直接看到势力对抗 ⇒ 越过也算到达，必须取消");
            }
            finally
            {
                client?.Dispose();
                FreeArena(host, arena);
            }
        }

        /// <summary>最小快照：只带回合 / 阶段 / 行动权 / 基础行动次数（其余投影留空即可——本用例只看阶段推进）。
        /// `gameOver` / `stackBusy` 供"蒙版守卫"用例构造终局与堆叠非空两种情形（默认不构造，老用例行为不变）。</summary>
        private static Script.Net.GameSnapshot MakeSnap(int turn, TurnManager.TurnPhase phase, int priority,
            int deployCovertCount = 0, int establishAssetCount = 0,
            bool gameOver = false, bool stackBusy = false)
        {
            var snap = new Script.Net.GameSnapshot
            {
                TurnCount = turn,
                FirstPlayerId = 1,
                PriorityPlayerId = priority,
                CurrentPhase = (int)phase,
            };
            for (int pid = 1; pid <= 2; pid++)
                snap.Players.Add(new Script.Net.PlayerSnapshot
                {
                    PlayerId = pid, AvailableMana = 0,
                    DeployCovertCount = deployCovertCount,
                    EstablishAssetCount = establishAssetCount,
                    IsGameOver = gameOver,
                });
            if (stackBusy)
                snap.Stack.Add(new Script.Net.StackEntrySnap
                {
                    OwnerId = 1, ControllerId = 1, EffectText = "守卫用例：堆叠非空", IsCard = false,
                });
            return snap;
        }

        // ==================== UI 层 · 按钮栏 ====================
        /// <summary>按钮栏存在、文案与下拉项正确（12 个阶段中文 + 游戏结束），且原 ActionPanel 让过已隐藏。</summary>
        public void TestUi_按钮栏与下拉项()
        {
            var arena = MakeArena(out var host);
            try
            {
                var bar = arena.GetNodeOrNull<HBoxContainer>("Player1Area/PassActionBar");
                Assert.IsNotNull(bar, "应创建 Player1Area/PassActionBar（原「让过」搬到这里）");

                var pass = FindByName<Button>(bar, "PassButton");
                Assert.IsNotNull(pass, "按钮栏应有「让过」");
                Assert.AreEqual("让过\n ", pass.Text, "无条件让过按钮文案");

                var picker = FindByName<OptionButton>(bar, "AutoPassPhasePicker");
                Assert.IsNotNull(picker, "应有阶段下拉框");
                // 12 个阶段 + 1 个「游戏结束」
                Assert.AreEqual(13, picker.ItemCount, "下拉项应为 12 个阶段 + 游戏结束");
                Assert.AreEqual("重置步骤", picker.GetItemText(0),
                    "第一项应是 StageReset 的中文（证明走的是 `TurnManager.GetPhaseDisplayName` 唯一口径）");
                Assert.AreEqual("游戏结束", picker.GetItemText(picker.ItemCount - 1),
                    "最后一项应是「游戏结束」");
                Assert.AreEqual(AutoPassRule.GameEndTarget, picker.GetItemId(picker.ItemCount - 1),
                    "「游戏结束」项的 id 应为 GameEndTarget");
                Assert.AreEqual((int)TurnManager.TurnPhase.EndPassTurn, picker.GetSelectedId(),
                    "自动让过默认到交移先手");
                Assert.AreEqual("交移先手", picker.GetItemText(picker.Selected), "默认目标文案");
                Assert.AreEqual("让过", FindByName<Button>(bar, "AutoPassButton").Text, "组内右侧按钮文案应为「让过」");
                Assert.AreEqual("智能让过", FindByName<Button>(bar, "SmartPassButton").Text, "智能让过按钮文案");

                // 原 ActionPanel 的让过：保留节点但隐藏（否则同屏两个「让过」）
                var legacy = arena.GetNodeOrNull<Button>("ActionPanel/PassButton");
                Assert.IsNotNull(legacy, "原 ActionPanel/PassButton 应保留（避免动 tscn 结构）");
                Assert.IsFalse(legacy.Visible, "原「让过」应隐藏（已搬到按钮栏）");
            }
            finally
            {
                FreeArena(host, arena);
            }
        }

        /// <summary>点「直到…让过」⇒ 启用 + 整组高亮 + 下拉锁住；再点一次取消并解锁。</summary>
        public void TestUi_自动让过点击切换与高亮()
        {
            var arena = MakeArena(out var host);
            try
            {
                var bar = arena.GetNodeOrNull<HBoxContainer>("Player1Area/PassActionBar");
                var autoBtn = FindByName<Button>(bar, "AutoPassButton");
                var picker = FindByName<OptionButton>(bar, "AutoPassPhasePicker");
                var group = FindByName<PanelContainer>(bar, "AutoPassGroup");
                Assert.IsNotNull(autoBtn, "应有组内「让过」");
                Assert.IsNotNull(picker, "应有阶段下拉");
                Assert.IsNotNull(group, "应有 AutoPassGroup 容器");

                // 下拉先选到「游戏结束」以外的某一阶段，验证"按所选阶段启用"
                int idx = 0;
                for (int i = 0; i < picker.ItemCount; i++)
                    if (picker.GetItemId(i) == (int)TurnManager.TurnPhase.CombatInvestigation) { idx = i; break; }
                picker.Selected = idx;

                autoBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(arena.AutoPassActiveForTest, "点击后应启用自动让过");
                Assert.AreEqual((int)TurnManager.TurnPhase.CombatInvestigation, arena.AutoPassTargetForTest,
                    "目标应取下拉所选阶段");
                Assert.AreEqual(new Color(0.7f, 1f, 0.7f), group.Modulate, "启用后整组应高亮");
                Assert.IsTrue(picker.Disabled, "启用期间下拉应锁住（避免中途换目标）");

                autoBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.IsFalse(arena.AutoPassActiveForTest, "再次点击应取消自动让过");
                Assert.AreEqual(Colors.White, group.Modulate, "取消后高亮应复位");
                Assert.IsFalse(picker.Disabled, "取消后下拉应解锁");
            }
            finally
            {
                FreeArena(host, arena);
            }
        }

        /// <summary>两种自动让过互斥：启用智能让过会关掉自动让过，反之亦然。</summary>
        public void TestUi_两种模式互斥()
        {
            var arena = MakeArena(out var host);
            try
            {
                var bar = arena.GetNodeOrNull<HBoxContainer>("Player1Area/PassActionBar");
                var autoBtn = FindByName<Button>(bar, "AutoPassButton");
                var smartBtn = FindByName<Button>(bar, "SmartPassButton");

                autoBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(arena.AutoPassActiveForTest, "先启用自动让过");

                smartBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(arena.SmartPassActiveForTest, "智能让过应启用");
                Assert.IsFalse(arena.AutoPassActiveForTest, "启用智能让过应关掉自动让过");

                autoBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(arena.AutoPassActiveForTest, "再启用自动让过");
                Assert.IsFalse(arena.SmartPassActiveForTest, "启用自动让过应关掉智能让过");

                // 第 4 次点击：智能让过又被关掉了 ⇒ 这次是「重新启用」，同时关掉自动让过
                smartBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(arena.SmartPassActiveForTest, "再点智能让过应重新启用");
                Assert.IsFalse(arena.AutoPassActiveForTest, "并关掉自动让过");

                // 第 5 次点击：已经在启用态 ⇒ 取消
                smartBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.IsFalse(arena.SmartPassActiveForTest, "再次点击应取消智能让过");
            }
            finally
            {
                FreeArena(host, arena);
            }
        }

        // ==================== UI 层 · 按座位隔离（单人热座 F1/F2） ====================

        public void TestUi_智能让过_对抗属性与实际可操作内容综合判定()
        {
            var cases = new[]
            {
                (Card: "JC001_tonglingmaotouying", Condition: true, First: 1, FaceUp: false, Tapped: false, Mana: true, Skip: false, Pass: false),
                (Card: "JC001_tonglingmaotouying", Condition: true, First: 2, FaceUp: false, Tapped: false, Mana: true, Skip: false, Pass: true),
                (Card: "JC001_tonglingmaotouying", Condition: false, First: 1, FaceUp: false, Tapped: false, Mana: true, Skip: false, Pass: true),
                (Card: "JC030_juxingbianfu", Condition: true, First: 1, FaceUp: false, Tapped: false, Mana: true, Skip: false, Pass: false),
                (Card: "JC030_juxingbianfu", Condition: true, First: 2, FaceUp: false, Tapped: false, Mana: true, Skip: false, Pass: false),
                (Card: "JC030_juxingbianfu", Condition: false, First: 1, FaceUp: false, Tapped: false, Mana: true, Skip: false, Pass: true),
                (Card: "JC030_juxingbianfu", Condition: true, First: 1, FaceUp: false, Tapped: true, Mana: true, Skip: false, Pass: true),
                (Card: "JC030_juxingbianfu", Condition: true, First: 1, FaceUp: false, Tapped: false, Mana: false, Skip: false, Pass: true),
                (Card: "JC030_juxingbianfu", Condition: true, First: 1, FaceUp: true, Tapped: false, Mana: false, Skip: false, Pass: false),
                (Card: "JC030_juxingbianfu", Condition: false, First: 1, FaceUp: false, Tapped: false, Mana: true, Skip: true, Pass: false),
            };
            foreach (var scenario in cases)
            {
                var game = new GameInitializer { DebugSeed = 131 };
                using var gameLifetime = new StandaloneNode(game);
                game.InitializeAll();
                game.PlayerActionService.SetupInitialAreas(1);
                var tm = game.TurnManager;
                tm.FirstPlayerId = scenario.First;
                game.PlayerManager.SetFirstPlayer(scenario.First);
                string area = game.AreaManager.GetOrderedAreaUids()[0];
                var assetTemplate = new PlayerCardData
                {
                    UID = "TS_contest_preview_asset", CardName = "资产探针", Cost = 0,
                    CategoryFlag = CardCategory.Sorcery, _effectsInjected = true,
                    Colors = new() { CardColor.Yellow, CardColor.Blue },
                    MagicDomains = new() { scenario.Condition ? MagicDomain.Mind : MagicDomain.Star },
                };
                if (scenario.Condition) assetTemplate.MagicDomains.Add(MagicDomain.Blood);
                Script.IO.CardTemplateLookup.RegisterTemplates(new[] { assetTemplate });
                for (int i = 0; i < 3; i++)
                {
                    var asset = game.CardManager.CreateCardInstance(assetTemplate, 1);
                    game.ZoneManager.MoveToAsset(asset, 1);
                    asset.IsTapped = !scenario.Mana;
                }
                var template = ResourceLoader.Load<PlayerCardData>($"res://Cards/Data/PlayerCards/JC/{scenario.Card}.tres");
                CardEffectFactory.EnsureEffects(template);
                var role = game.CardManager.CreateCardInstance(template, 1);
                game.ZoneManager.MoveToArea(role, area, 1);
                role.SetCovert(!scenario.FaceUp);
                role.IsTapped = scenario.Tapped;
                if (scenario.Skip)
                    game.EffectEngine.RegisterAreaCombatSkipThisTurn(area, new List<string> { "调查" });
                tm.EnterPhase(TurnManager.TurnPhase.ActionSecond);
                tm.Pass(tm.PriorityPlayerId);
                tm.Pass(tm.PriorityPlayerId);
                if (tm.PriorityPlayerId != 1) tm.Pass(tm.PriorityPlayerId);
                string label = $"{scenario}";
                int version = role.VersionId;
                var snapshot = game.BuildSnapshotFor(1);
                Assert.AreEqual(scenario.Pass, snapshot.View.PassBeforeNextContest.Value, label);
                Assert.AreEqual(!scenario.FaceUp, role.IsCovert, "预判不会翻面");
                Assert.AreEqual(version, role.VersionId, "预判不改变真实卡身份");
                Assert.IsTrue(game.StackManager.IsEmpty, "预判不入栈");
                var arena = MakeArena(out var host);
                using var client = new ClientMatchView(new NetClientCardManager(), 1, ownsCardManager: true);
                try
                {
                    int passes = 0;
                    client.BindSender((kind, args) => { if (kind == PlayerIntent.Kind.Pass) passes++; return "test"; }, null);
                    client.ApplySnapshot(SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(snapshot)));
                    arena.AttachLocalSeats(client, null, 1);
                    var bar = arena.GetNodeOrNull<HBoxContainer>("Player1Area/PassActionBar");
                    FindByName<Button>(bar, "SmartPassButton").EmitSignal(Button.SignalName.Pressed);
                    arena.TickAutoPassForTest();
                    bool shouldPass = scenario.Pass || scenario.FaceUp;
                    Assert.AreEqual(shouldPass ? 1 : 0, passes,
                        $"{label}，正面角色无其他操作时应让过，可现身并提供属性时应保留机会");
                }
                finally
                {
                    FreeArena(host, arena);
                }
            }
        }

        public void TestUi_智能让过_动态减费到零时保留打出机会()
        {
            var game = new GameInitializer { DebugSeed = 131 };
            using var gameLifetime = new StandaloneNode(game);
            game.InitializeAll();
            game.PlayerActionService.SetupInitialAreas(1);
            var tm = game.TurnManager;
            tm.EnterPhase(TurnManager.TurnPhase.ActionSecond);
            tm.Pass(tm.PriorityPlayerId);
            tm.Pass(tm.PriorityPlayerId);
            int seat = tm.PriorityPlayerId;
            var template = new PlayerCardData
            {
                UID = "TS_smart_pass_dynamic_zero", CardName = "动态减费探针", Cost = 1,
                CategoryFlag = CardCategory.Sorcery, _effectsInjected = true,
            };
            template.EffectDataList.Add(new EffectData
            {
                EffectId = "TS_smart_pass_discount", Timing = EffectTiming.Continuous, Scope = ZoneScope.HandZone,
                ContinuousPrereq = "常驻",
                ContinuousCostMod = new ContinuousCostModSpec
                {
                    AmountExpr = "计数:区域:手牌:任意:自己", CostScope = "打出", PerTurn = false,
                },
            });
            template.EffectDataList.Add(new EffectData
            {
                EffectId = "TS_smart_pass_quick", Timing = EffectTiming.OnSorceryCast, PlayTiming = PlayTiming.Response,
                Target = new TargetSpec { Kind = TargetKind.None },
            });
            Script.IO.CardTemplateLookup.RegisterTemplates(new[] { template });
            var card = game.CardManager.CreateCardInstance(template, seat);
            game.ZoneManager.MoveToHand(card, seat);
            var snapshot = game.BuildSnapshotFor(seat);
            snapshot.View.PassBeforeNextContest = null; // 本用例单独验证费用判定。
            snapshot.NextContestHasNoAttributes = false;
            Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(seat), "零可用费用");
            Assert.AreEqual(0, snapshot.CostMods.Count, "动态减费未包含在普通减费条目中");
            Assert.AreEqual(0, snapshot.View.PlayTargets.Find(play => play.SourceUid == card.UID).MinimumPlayMana.Value,
                "服务端实际报价已降到零");
            snapshot = SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(snapshot));

            var arena = MakeArena(out var host);
            using var client = new ClientMatchView(new NetClientCardManager(), seat, ownsCardManager: true);
            try
            {
                client.ApplySnapshot(snapshot);
                arena.AttachLocalSeats(seat == 1 ? client : null, seat == 2 ? client : null, seat);
                var bar = arena.GetNodeOrNull<HBoxContainer>("Player1Area/PassActionBar");
                FindByName<Button>(bar, "SmartPassButton").EmitSignal(Button.SignalName.Pressed);
                arena.TickAutoPassForTest();
                Assert.AreEqual(0, arena.AutoPassSentCountForTest, "减费到零的快速牌能打，应保留操作机会");

                template.EffectDataList.RemoveAt(0);
                snapshot = game.BuildSnapshotFor(seat);
                snapshot.View.PassBeforeNextContest = null;
                snapshot.NextContestHasNoAttributes = false;
                Assert.AreEqual(1, snapshot.View.PlayTargets.Find(play => play.SourceUid == card.UID).MinimumPlayMana.Value,
                    "减费失效后恢复一费");
                client.ApplySnapshot(snapshot);
                arena.TickAutoPassForTest();
                Assert.AreEqual(1, arena.AutoPassSentCountForTest, "费用不足且无其他操作时让过");
            }
            finally
            {
                FreeArena(host, arena);
            }
        }

        public void TestUi_智能让过_展示牺牲横置及标志减费到零()
        {
            var game = new GameInitializer { DebugSeed = 131 };
            using var gameLifetime = new StandaloneNode(game);
            game.InitializeAll();
            game.PlayerActionService.SetupInitialAreas(1);
            var tm = game.TurnManager;
            tm.EnterPhase(TurnManager.TurnPhase.ActionSecond);
            tm.Pass(tm.PriorityPlayerId);
            tm.Pass(tm.PriorityPlayerId);
            int seat = tm.PriorityPlayerId;
            var template = new PlayerCardData
            {
                UID = "TS_smart_pass_choice_discount", CardName = "选择减费探针", Cost = 1,
                CategoryFlag = CardCategory.Sorcery, _effectsInjected = true,
            };
            template.EffectDataList.Add(new EffectData
            {
                EffectId = "TS_choice_quick", Timing = EffectTiming.OnSorceryCast, PlayTiming = PlayTiming.Response,
                Target = new TargetSpec { Kind = TargetKind.None },
            });
            var helper = new PlayerCardData
            {
                UID = "TS_smart_pass_discount_helper", CardName = "减费素材", Cost = 3,
                CategoryFlag = CardCategory.Character, Investigation = 1, Defense = 3,
                Organization = "圣贤", _effectsInjected = true,
            };
            helper.SubCategories.Add("僧侣");
            Script.IO.CardTemplateLookup.RegisterTemplates(new[] { template, helper });
            var card = game.CardManager.CreateCardInstance(template, seat);
            game.ZoneManager.MoveToHand(card, seat);
            var shown = game.CardManager.CreateCardInstance(helper, seat);
            game.ZoneManager.MoveToHand(shown, seat);
            var victim = game.CardManager.CreateCardInstance(helper, seat);
            game.ZoneManager.MoveToArea(victim, game.AreaManager.GetOrderedAreaUids()[0], seat);
            game.CardManager.AddCounter(victim, "时间标志");

            var specs = new[]
            {
                new ExtraCostSpec { Kind = ExtraCostKind.RevealHandCards, RevealFilter = "组织:圣贤" },
                new ExtraCostSpec { Kind = ExtraCostKind.SacrificeMany, DiscountEqualsSacrificeCount = true },
                new ExtraCostSpec { Kind = ExtraCostKind.SacrificeMany, SacrificeCount = 1, DiscountPerSacrifice = 2 },
                new ExtraCostSpec { Kind = ExtraCostKind.TapAnySubCategory, TapSubCategory = "僧侣" },
                new ExtraCostSpec { CounterDiscount = new CounterCostSpec
                    { AmountByPlayerChoice = true, Markers = new() { "时间标志" } } },
                new ExtraCostSpec { Kind = ExtraCostKind.ConditionalDiscount,
                    ConditionKind = ExtraCostDiscountCondition.ControlsSubCategoryCharacter,
                    ConditionParam = "僧侣", DiscountAmount = 1 },
                new ExtraCostSpec { Kind = ExtraCostKind.DynamicDiscount, DiscountExpr = "计数:区域:手牌:任意:自己" },
            };
            var arena = MakeArena(out var host);
            using var client = new ClientMatchView(new NetClientCardManager(), seat, ownsCardManager: true);
            try
            {
                int passes = 0;
                client.BindSender((kind, args) => { if (kind == PlayerIntent.Kind.Pass) passes++; return "test"; }, null);
                bool attached = false;
                foreach (var spec in specs)
                {
                    template.ExtraCost = spec;
                    var snapshot = game.BuildSnapshotFor(seat);
                    snapshot.View.PassBeforeNextContest = null; // 本用例单独验证费用选择。
                    Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(seat), "没有可用费用");
                    Assert.IsFalse(snapshot.NextContestHasNoAttributes, "下一场对抗有调查属性");
                    Assert.AreEqual(0, snapshot.View.PlayTargets.Find(play => play.SourceUid == card.UID).MinimumPlayMana.Value,
                        $"{spec.Kind} 可通过合法选择减至零费");
                    client.ApplySnapshot(SnapshotSerializer.Deserialize(SnapshotSerializer.Serialize(snapshot)));
                    if (!attached)
                    {
                        arena.AttachLocalSeats(seat == 1 ? client : null, seat == 2 ? client : null, seat);
                        var bar = arena.GetNodeOrNull<HBoxContainer>("Player1Area/PassActionBar");
                        FindByName<Button>(bar, "SmartPassButton").EmitSignal(Button.SignalName.Pressed);
                        attached = true;
                    }
                    arena.TickAutoPassForTest();
                    Assert.AreEqual(0, passes, $"{spec.Kind} 减费后能打出时保留操作机会");
                    Assert.IsFalse(victim.IsTapped, "报价不会代替玩家横置角色");
                    Assert.AreEqual(1, victim.Counters["时间标志"], "报价不会移除标志");
                    Assert.AreEqual(CardZone.AreaZone, victim.CurrentZone, "报价不会牺牲角色");
                    Assert.AreEqual(CardZone.Hand, shown.CurrentZone, "报价不会消耗展示手牌");
                }

                template.ExtraCost = new ExtraCostSpec { Kind = ExtraCostKind.RevealHandCards, RevealFilter = "组织:不存在" };
                var noDiscount = game.BuildSnapshotFor(seat);
                noDiscount.View.PassBeforeNextContest = null;
                client.ApplySnapshot(noDiscount);
                arena.TickAutoPassForTest();
                Assert.AreEqual(1, passes, "缺少合格减费素材且无其他操作时让过");
            }
            finally
            {
                FreeArena(host, arena);
            }
        }

        public void TestUi_智能让过_机动轮零费只保留实际能现身的暗藏者()
        {
            var game = new GameInitializer { DebugSeed = 131 };
            using var gameLifetime = new StandaloneNode(game);
            game.InitializeAll();
            game.PlayerActionService.SetupInitialAreas(1);
            var tm = game.TurnManager;
            tm.EnterPhase(TurnManager.TurnPhase.ActionSecond);
            tm.Pass(tm.PriorityPlayerId);
            tm.Pass(tm.PriorityPlayerId);
            Assert.AreEqual(TurnManager.TurnPhase.PreCombat, tm.CurrentPhase, "已到机动轮");
            int seat = tm.PriorityPlayerId;
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var investigator = new PlayerCardData
            {
                UID = "TS_smart_pass_reveal_investigator", CardName = "调查探针", Cost = 1,
                CategoryFlag = CardCategory.Character, Investigation = 1, Defense = 2, _effectsInjected = true,
                Colors = new() { CardColor.White, CardColor.Purple },
            };
            Script.IO.CardTemplateLookup.RegisterTemplates(new[] { investigator });
            game.ZoneManager.MoveToArea(game.CardManager.CreateCardInstance(investigator, seat), area, seat);
            for (int i = 0; i < 3; i++)
            {
                var asset = game.CardManager.CreateCardInstance(investigator, seat);
                game.ZoneManager.MoveToAsset(asset, seat);
                asset.IsTapped = true;
            }
            game.SetInputGateway(new AutoInputGateway());

            CardInstance Deploy(string path)
            {
                var template = ResourceLoader.Load<PlayerCardData>(path);
                CardEffectFactory.EnsureEffects(template);
                var card = game.CardManager.CreateCardInstance(template, seat);
                game.ZoneManager.MoveToArea(card, area, seat);
                card.SetCovert(true);
                return card;
            }

            var payable = Deploy("res://Cards/Data/PlayerCards/JZ/JZ058_emengcanxiang.tres");
            var unaffordable = Deploy("res://Cards/Data/PlayerCards/JC/JC081_yaluoer.tres");
            var snapshot = game.BuildSnapshotFor(seat);
            snapshot.View.PassBeforeNextContest = null; // 本用例单独验证付费现身资格。
            Assert.IsFalse(snapshot.NextContestHasNoAttributes, "1 地区有调查属性");
            Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(seat), "只有横置资产，可用费用为零");
            Assert.AreEqual(0, game.ZoneManager.GetZoneCards(CardZone.Hand, seat).Count, "空手牌无法展示减费");
            Assert.IsFalse(snapshot.View.PayableRevealUids.Contains(unaffordable.UID), "付不起亚洛尔费用");
            Assert.IsTrue(snapshot.View.PayableRevealUids.Contains(payable.UID), "可以零费现身噩梦残像");

            var arena = MakeArena(out var host);
            using var client = new ClientMatchView(new NetClientCardManager(), seat, ownsCardManager: true);
            try
            {
                int passes = 0;
                client.BindSender((kind, args) =>
                {
                    if (kind == PlayerIntent.Kind.Pass) passes++;
                    return "test";
                }, null);
                client.ApplySnapshot(snapshot);
                arena.AttachLocalSeats(seat == 1 ? client : null, seat == 2 ? client : null, seat);
                var bar = arena.GetNodeOrNull<HBoxContainer>("Player1Area/PassActionBar");
                FindByName<Button>(bar, "SmartPassButton").EmitSignal(Button.SignalName.Pressed);
                arena.TickAutoPassForTest();
                Assert.AreEqual(0, passes, "真的能零费现身时保留操作机会");

                game.ZoneManager.MoveToGraveyard(payable, seat);
                var withoutPayable = game.BuildSnapshotFor(seat);
                withoutPayable.View.PassBeforeNextContest = null;
                client.ApplySnapshot(withoutPayable);
                arena.TickAutoPassForTest();
                Assert.AreEqual(1, passes, "只剩付不起额外费用流程的暗藏者时自动让过");

                foreach (var asset in game.ZoneManager.GetZoneCards(CardZone.AssetZone, seat))
                    asset.IsTapped = false;
                Assert.AreEqual(3, game.PlayerManager.GetAvailableMana(seat), "未横置资产仍提供可用费用");
                var withAssets = game.BuildSnapshotFor(seat);
                withAssets.View.PassBeforeNextContest = null;
                client.ApplySnapshot(withAssets);
                var smart = FindByName<Button>(bar, "SmartPassButton");
                smart.EmitSignal(Button.SignalName.Pressed);
                smart.EmitSignal(Button.SignalName.Pressed);
                arena.TickAutoPassForTest();
                Assert.AreEqual(2, passes, "单纯可以横置资产取费时仍应自动让过");
            }
            finally
            {
                FreeArena(host, arena);
            }
        }

        public void TestUi_智能让过_双方预判空对抗且响应时只看栈顶()
        {
            var arena = MakeArena(out var host);
            using var c1 = new ClientMatchView(new NetClientCardManager(), 1, ownsCardManager: true);
            using var c2 = new ClientMatchView(new NetClientCardManager(), 2, ownsCardManager: true);
            try
            {
                void Apply(GameSnapshot snap)
                {
                    snap.View = new GameViewSnap { ViewerPlayerId = 1, ActivatableUids = { "ability1" } };
                    c1.ApplySnapshot(snap);
                    var second = SnapshotFilter.ForPlayer(snap, 2,
                        new GameViewSnap { ViewerPlayerId = 2, ActivatableUids = { "ability2" } });
                    c2.ApplySnapshot(second);
                }

                var contested = MakeSnap(3, TurnManager.TurnPhase.PreCombat, priority: 1);
                Apply(contested);
                arena.AttachLocalSeats(c1, c2, viewSeat: 1);
                var bar = arena.GetNodeOrNull<HBoxContainer>("Player1Area/PassActionBar");
                var smart = FindByName<Button>(bar, "SmartPassButton");
                smart.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(arena.SwitchViewSeat(2), "切到 P2 启用智能让过");
                smart.EmitSignal(Button.SignalName.Pressed);
                arena.TickAutoPassForTest();
                Assert.AreEqual(0, arena.AutoPassSentCountForTest, "下一场对抗有属性时保留操作机会");

                foreach (int seat in new[] { 1, 2 })
                {
                    var empty = MakeSnap(3, TurnManager.TurnPhase.PreCombat, priority: seat);
                    empty.NextContestHasNoAttributes = true;
                    Apply(empty);
                    arena.TickAutoPassForTest();
                    Assert.AreEqual(seat, arena.LastAutoPassSeatForTest, "两次让过的座位都能预判下一场空对抗");
                    Assert.AreEqual(seat, arena.AutoPassSentCountForTest, "只发送持有优先权座位的让过");
                }

                var stack = MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1);
                stack.Stack.Add(new StackEntrySnap { OwnerId = 1, ControllerId = 1, EffectText = "自己的效果" });
                stack.Stack.Add(new StackEntrySnap { OwnerId = 2, ControllerId = 2, EffectText = "对手的效果" });
                Apply(stack);
                arena.TickAutoPassForTest();
                Assert.AreEqual(2, arena.AutoPassSentCountForTest, "自己的效果在下层时保留栈顶响应机会");

                stack.Stack.Add(new StackEntrySnap { OwnerId = 1, ControllerId = 1, IsCard = true, EffectText = "自己打出的牌" });
                Apply(stack);
                arena.TickAutoPassForTest();
                Assert.AreEqual(3, arena.AutoPassSentCountForTest, "自己打出的牌移到栈顶时让过");
            }
            finally
            {
                FreeArena(host, arena);
            }
        }

        /// <summary>
        /// 【用户实测 2026-11-07】单人模式下按 F1/F2 切视角后自动让过失效。
        /// 根因是状态只有一份、且切视角就作废 —— 等于"替另一个人让过"被当成了非法操作。
        /// 现在按座位分开存：切过去不丢、界面显示切过去那个人的设置。
        /// </summary>
        public void TestUi_自动让过按座位隔离_切视角保留并跟随显示()
        {
            var arena = MakeArena(out var host);
            Script.Net.Godot.ClientMatchView c1 = null, c2 = null;
            try
            {
                c1 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
                c2 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 2, ownsCardManager: true);
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1));
                c2.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1));
                arena.AttachLocalSeats(c1, c2, viewSeat: 1);

                var bar = arena.GetNodeOrNull<HBoxContainer>("Player1Area/PassActionBar");
                var autoBtn = FindByName<Button>(bar, "AutoPassButton");
                var smartBtn = FindByName<Button>(bar, "SmartPassButton");
                var picker = FindByName<OptionButton>(bar, "AutoPassPhasePicker");
                var group = FindByName<PanelContainer>(bar, "AutoPassGroup");

                // 视角 P1：开「直到游戏结束」
                int idxEnd = picker.ItemCount - 1;
                picker.Selected = idxEnd;
                autoBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(arena.AutoPassActiveForSeatForTest(1), "P1 应启用自动让过");

                // 切到 P2：P1 那份必须保留，界面显示的是 P2 那份（未启用）
                Assert.IsTrue(arena.SwitchViewSeat(2), "热座两条会话都登记了 ⇒ 应能切到 P2");
                Assert.IsTrue(arena.AutoPassActiveForSeatForTest(1),
                    "切到 P2 后 P1 的自动让过必须保留（用户实测的失效点）");
                Assert.IsFalse(arena.AutoPassActiveForTest, "按钮栏显示当前视角 P2 ⇒ 未启用");
                Assert.AreEqual(Colors.White, group.Modulate, "P2 没开 ⇒ 不高亮");
                Assert.IsFalse(picker.Disabled, "P2 没开 ⇒ 下拉可改");

                // 切回 P1：高亮 / 锁下拉 / 下拉选中项都跟随回来
                Assert.IsTrue(arena.SwitchViewSeat(1), "应能切回 P1");
                Assert.IsTrue(arena.AutoPassActiveForTest, "切回 P1 应仍然启用");
                Assert.AreEqual(AutoPassRule.GameEndTarget, arena.AutoPassTargetForTest, "P1 的目标不变");
                Assert.AreEqual(new Color(0.7f, 1f, 0.7f), group.Modulate, "P1 开着 ⇒ 高亮跟随视角");
                Assert.IsTrue(picker.Disabled, "P1 开着 ⇒ 下拉锁住");
                Assert.AreEqual(idxEnd, picker.Selected, "下拉显示回 P1 自己那一项");

                // 两个座位各管各的模式：P2 开智能让过，不带动 P1
                arena.SwitchViewSeat(2);
                smartBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.IsTrue(arena.SmartPassActiveForSeatForTest(2), "P2 智能让过应启用");
                Assert.IsFalse(arena.SmartPassActiveForSeatForTest(1), "P1 的智能让过不受影响");
                Assert.IsTrue(arena.AutoPassActiveForSeatForTest(1), "P1 的自动让过也不受影响");
                Assert.IsFalse(arena.AutoPassActiveForSeatForTest(2), "P2 自己没开自动让过");
            }
            finally
            {
                c1?.Dispose();
                c2?.Dispose();
                FreeArena(host, arena);
            }
        }

        /// <summary>
        /// 让过要**替持行动权的那个座位**发，与"正在看谁"无关：
        /// 热座下给 P1 开了、视角切到 P2 看，P1 的行动步骤仍然必须自动让过（否则对局卡在 P1 上）。
        /// 反向：行动权在 P2（它没开）时**绝不**替它让过。
        /// </summary>
        public void TestUi_自动让过_替持行动权座位让过与视角无关()
        {
            var arena = MakeArena(out var host);
            Script.Net.Godot.ClientMatchView c1 = null, c2 = null;
            try
            {
                c1 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
                c2 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 2, ownsCardManager: true);
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1));
                c2.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1));
                arena.AttachLocalSeats(c1, c2, viewSeat: 1);

                arena.ActivateAutoPass(AutoPassRule.GameEndTarget);   // 记在 P1 名下（当前视角）
                Assert.IsTrue(arena.SwitchViewSeat(2), "切到 P2 看");

                arena.TickAutoPassForTest();
                if (GameHints.ConfirmPass)
                {
                    Assert.AreEqual(0, arena.AutoPassSentCountForTest, "P1 的自动让过仍需本人确认");
                    var prompt = arena.GetNode<Window>("PassConfirmation");
                    Assert.IsTrue(prompt.Visible);
                    prompt.GetNode<Button>("Content/Actions/Confirm").EmitSignal(Button.SignalName.Pressed);
                }
                Assert.AreEqual(1, arena.LastAutoPassSeatForTest,
                    "P1 持行动权 ⇒ 即使在看 P2，也要替 P1 上行让过");
                Assert.AreEqual(1, arena.AutoPassSentCountForTest, "应上行过 1 次");

                // 行动权换到 P2（它没开自动让过）⇒ 一次都不许发
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 2));
                c2.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 2));
                arena.TickAutoPassForTest();
                Assert.AreEqual(1, arena.AutoPassSentCountForTest, "P2 没开自动让过 ⇒ 不许替它让过");
                Assert.AreEqual(1, arena.LastAutoPassSeatForTest, "最近一次仍是替 P1 发的");
            }
            finally
            {
                c1?.Dispose();
                c2?.Dispose();
                FreeArena(host, arena);
            }
        }

        /// <summary>
        /// 【用户实测 2026-11-07】建立资产 / 秘密派遣的蒙版也要**按座位隔离**（与自动让过同一套口径）：
        /// 热座下 P1 开着「建立资产」、按 F2 切到 P2，P2 必须是干净的（无蒙版 / 无高亮 / 无提示窗）；
        /// 再按 F1 切回 P1，P1 的蒙版仍在。旧实现是单字段 + 切视角直接清 `None` ⇒ 切一下就得重按。
        /// </summary>
        public void TestUi_蒙版按座位隔离_切视角保留并跟随显示()
        {
            var arena = MakeArena(out var host);
            Script.Net.Godot.ClientMatchView c1 = null, c2 = null;
            try
            {
                c1 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
                c2 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 2, ownsCardManager: true);
                // 基础行动次数给 1：蒙版进入要过权威门禁（`CanEnterBasicActionMask` + 次数投影）
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1));
                c2.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1));
                arena.AttachLocalSeats(c1, c2, viewSeat: 1);

                var estBtn = arena.GetNodeOrNull<Button>("Player1Area/EstablishAssetButton");
                var covBtn = arena.GetNodeOrNull<Button>("Player1Area/DeployCovertButton");
                Assert.IsNotNull(estBtn, "战场应有「建立资产」按钮");
                Assert.IsNotNull(covBtn, "战场应有「派遣暗藏」按钮");

                // 视角 P1：点「建立资产」
                estBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("EstablishAsset", arena.MaskModeForSeatForTest(1), "P1 应进入建立资产蒙版");

                // 切到 P2：P1 那份必须保留，P2 自己干净
                // （先给 P2 一条"轮到自己行动"的快照：基础行动有权威门禁，不代表随便哪个视角都能开蒙版）
                c2.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionSecond, priority: 2,
                    deployCovertCount: 1, establishAssetCount: 1));
                Assert.IsTrue(arena.SwitchViewSeat(2), "热座两条会话都登记了 ⇒ 应能切到 P2");
                Assert.AreEqual("EstablishAsset", arena.MaskModeForSeatForTest(1),
                    "切到 P2 后 P1 的蒙版必须保留（用户实测的失效点）");
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(2), "P2 自己没开蒙版");

                // P2 点「派遣暗藏」：只影响 P2，不带动 P1
                covBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("DeployCovert", arena.MaskModeForSeatForTest(2), "P2 应进入秘密派遣蒙版");
                Assert.AreEqual("EstablishAsset", arena.MaskModeForSeatForTest(1), "P1 的建立资产不受影响");

                // 切回 P1：两份都还在，且当前视角读到的是 P1 那一份
                Assert.IsTrue(arena.SwitchViewSeat(1), "应能切回 P1");
                Assert.AreEqual("EstablishAsset", arena.MaskModeForSeatForTest(1), "切回 P1 应仍是建立资产");
                Assert.AreEqual("DeployCovert", arena.MaskModeForSeatForTest(2), "P2 的秘密派遣也还在");

                // 再点一次 P1 的「建立资产」＝只取消 P1
                estBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1), "再点一次应取消 P1 的蒙版");
                Assert.AreEqual("DeployCovert", arena.MaskModeForSeatForTest(2), "P2 的蒙版不许被连带取消");
            }
            finally
            {
                c1?.Dispose();
                c2?.Dispose();
                FreeArena(host, arena);
            }
        }

        /// <summary>
        /// 【用户口径 2026-11-07】蒙版必须"完整退出"：任何让基础行动不再可做的变化都要自动收掉
        /// （提示窗 / 手牌蒙版 / 按钮高亮），不能留一个亮着却拖不动的假激活态。
        /// 覆盖四个入口：非自己行动步骤点不进去、行动权转交后退、次数为 0 进不去、次数被消耗后退。
        /// </summary>
        public void TestUi_蒙版守卫_步骤结束与次数用完时自动退出()
        {
            var arena = MakeArena(out var host);
            Script.Net.Godot.ClientMatchView c1 = null, c2 = null;
            try
            {
                c1 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
                c2 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 2, ownsCardManager: true);
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1));
                c2.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1));
                arena.AttachLocalSeats(c1, c2, viewSeat: 1);

                var estBtn = arena.GetNodeOrNull<Button>("Player1Area/EstablishAssetButton");
                Assert.IsNotNull(estBtn, "战场应有「建立资产」按钮");

                // ① 自己的行动步骤 + 有次数 ⇒ 点得进去
                estBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("EstablishAsset", arena.MaskModeForSeatForTest(1), "P1 应进入建立资产蒙版");

                // ② 行动权交给 P2 ⇒ 守卫必须完整退出（这是"执行别的行为后残留"的主因）
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 2,
                    deployCovertCount: 1, establishAssetCount: 1));
                arena.TickMaskGuardForTest();
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1), "行动权转交后蒙版必须自动退出");

                // ③ 不在自己的行动步骤时点按钮 ⇒ 不进入（不留假激活态）
                estBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1), "非自己行动步骤不该能进入蒙版");

                // ④ 回到自己步骤但次数为 0 ⇒ 同样进不去
                c1.ApplySnapshot(MakeSnap(4, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 0, establishAssetCount: 0));
                estBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1), "本步骤次数用完不该能进入蒙版");
                // 【2026-12-04】被拦现在会弹一张"不能建立资产：…次数已用完"的提示窗（用户口径：
                // 与卡牌拦截同款）。提示窗是本地模态，玩家不点掉它就不该继续操作 —— 测试里手动关掉，
                // 否则下一步的点击会被模态拦截（那不是本用例要验的东西）。
                var blockNotice = FindWindow<OnlineNoticeWindow>(arena);
                Assert.IsNotNull(blockNotice, "次数用完被拦时应有提示窗");
                blockNotice.DismissForTest();

                // ⑤ 次数恢复 ⇒ 能进；该次数被消耗（投影回到 0）⇒ 守卫退出
                c1.ApplySnapshot(MakeSnap(4, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1));
                estBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("EstablishAsset", arena.MaskModeForSeatForTest(1), "次数恢复后应能重新进入");

                c1.ApplySnapshot(MakeSnap(4, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 0));
                arena.TickMaskGuardForTest();
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1), "次数被消耗后蒙版必须自动退出");
            }
            finally
            {
                c1?.Dispose();
                c2?.Dispose();
                FreeArena(host, arena);
            }
        }

        /// <summary>
        /// 【用户口径 2026-11-07】蒙版必须"完整退出"——用户点名的五种情形，**任何一种发生都要收干净**：
        ///   ① 让过 / 点「结束回合」（有专门出口 `ExitOnlineMask`，见 `OnPassResult` / 结束回合按钮）；
        ///   ② 阶段推进、行动权转交、对手动作、结算；
        ///   ③ 本步骤该基础行动次数用尽；
        ///   ④ 有东西进了堆叠（响应 / 发动能力 / 出牌）；
        ///   ⑤ 对局结束。
        /// 其中 ②③ 由既有用例锁定（`TestUi_蒙版守卫_步骤结束与次数用完时自动退出`），本用例补 ②④⑤ 里
        /// 尚未被用例覆盖的三条：**阶段推进到非行动步骤** / **堆叠非空** / **终局**，并顺带锁定
        /// "终局连进都进不去"（不留假激活态）。
        ///
        /// 三条都由同一份判据 `TurnManager.CanEnterBasicActionMask` 派生（堆叠空 + 持优先权 + 自己的行动步骤
        /// + 未终局），客户端投影的 `ClientTurnManager` / `ClientPlayerManager` / `ClientStackManager`
        /// 各自随快照恢复 ⇒ 守卫无需另写判断。
        ///
        /// 负例（怎么才会红）：把 `TickMaskGuard` 里那句 `ExitOnlineMask` 注释掉 ⇒ 三条断言全红；
        /// 只删 `CanEnterBasicActionMask` 的"堆叠必须为空"那行 ⇒ 只有堆叠那条红；
        /// 只删 `IsGameOver` 那行 ⇒ 只有终局两条红。
        /// </summary>
        public void TestUi_蒙版守卫_阶段推进与堆叠与终局都退出()
        {
            var arena = MakeArena(out var host);
            Script.Net.Godot.ClientMatchView c1 = null, c2 = null;
            try
            {
                c1 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
                c2 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 2, ownsCardManager: true);
                var ok = MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1);
                c1.ApplySnapshot(ok);
                c2.ApplySnapshot(ok);
                arena.AttachLocalSeats(c1, c2, viewSeat: 1);

                var estBtn = arena.GetNodeOrNull<Button>("Player1Area/EstablishAssetButton");
                Assert.IsNotNull(estBtn, "战场应有「建立资产」按钮");

                // ① 阶段推进到非行动步骤（行动权仍在 P1）⇒ 退出
                estBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("EstablishAsset", arena.MaskModeForSeatForTest(1), "前置：应能进入蒙版");
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.CombatInvestigation, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1));
                arena.TickMaskGuardForTest();
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1),
                    "阶段推进到对抗步骤（不再是自己的行动步骤）后蒙版必须自动退出");

                // ② 有东西进了堆叠（响应 / 发动能力 / 出牌）⇒ 退出
                c1.ApplySnapshot(ok);
                estBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("EstablishAsset", arena.MaskModeForSeatForTest(1), "前置：应能重新进入蒙版");
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1, stackBusy: true));
                arena.TickMaskGuardForTest();
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1),
                    "堆叠非空（有东西在结算）时蒙版必须自动退出，不许留着假激活态");

                // ③ 对局结束 ⇒ 退出，且此后连进都进不去
                c1.ApplySnapshot(ok);
                estBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("EstablishAsset", arena.MaskModeForSeatForTest(1), "前置：应能重新进入蒙版");
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1, gameOver: true));
                arena.TickMaskGuardForTest();
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1), "对局结束后蒙版必须自动退出");

                estBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1), "对局结束后点按钮也不该能进入蒙版");
            }
            finally
            {
                c1?.Dispose();
                c2?.Dispose();
                FreeArena(host, arena);
            }
        }

        // ==================== 【2026-12-04·用户报障】蒙版按钮的焦点 / 拦截提示 / 步骤签名 ====================

        /// <summary>
        /// 【2026-12-04·用户报障】两个基础行动按钮**不许抢键盘焦点**。
        ///
        /// 根因：Godot 的 `BaseButton` 持有焦点时会把 `ui_accept`（默认含 **Space**）当成"按我"并
        /// `accept_event()` 吞掉 ⇒ 走 `_UnhandledKeyInput` 的空格让过收不到。而战场上的卡牌/地区槽位
        /// 都不可聚焦，点它们不会转移焦点 ⇒ 点过一次「建立资产」后焦点常驻，之后按空格反而又点一次按钮。
        /// 表现就是用户报的："没行动权时点按钮（没反应），等获得行动权再按空格时弹出建立资产/派遣暗藏提示"。
        ///
        /// 反向验证：把 `_Ready` 里那两处 `MakeMouseOnly(...)` 删掉 ⇒ `FocusMode` 断言红。
        /// </summary>
        public void TestUi_蒙版按钮不可聚焦_不抢空格让过()
        {
            var arena = MakeArena(out var host);
            try
            {
                var estBtn = arena.GetNodeOrNull<Button>("Player1Area/EstablishAssetButton");
                var covBtn = arena.GetNodeOrNull<Button>("Player1Area/DeployCovertButton");
                Assert.IsNotNull(estBtn, "战场应有「建立资产」按钮");
                Assert.IsNotNull(covBtn, "战场应有「派遣暗藏」按钮");

                Assert.AreEqual(Control.FocusModeEnum.None, estBtn.FocusMode,
                    "「建立资产」必须是纯鼠标按钮（FocusMode=None），否则空格让过会被它吃掉");
                Assert.AreEqual(Control.FocusModeEnum.None, covBtn.FocusMode,
                    "「派遣暗藏」必须是纯鼠标按钮（FocusMode=None）");

                estBtn.GrabFocus();
                Assert.IsFalse(estBtn.HasFocus(),
                    "FocusMode=None 时 GrabFocus 不该成立（焦点常驻＝空格让过失效的根因）");

                // 行动栏的同排按钮同理（下拉尤其明显：焦点在它上面按空格＝展开下拉，而不是让过）
                var bar = arena.GetNodeOrNull<HBoxContainer>("Player1Area/PassActionBar");
                Assert.IsNotNull(bar, "应有让过按钮栏");
                var pass = FindByName<Button>(bar, "PassButton");
                var smart = FindByName<Button>(bar, "SmartPassButton");
                Assert.AreEqual(Control.FocusModeEnum.None, pass.FocusMode, "「让过」按钮不该抢焦点");
                Assert.AreEqual(Control.FocusModeEnum.None, smart.FocusMode, "「智能让过」按钮不该抢焦点");
            }
            finally
            {
                FreeArena(host, arena);
            }
        }

        /// <summary>
        /// 【2026-12-04·用户口径】"没有行动权时点按钮 ＝ **什么都没发生**"，而且**不许事后补弹**：
        /// 点击那一刻被门禁拒绝，就永远是拒绝；等行动权回来时也不能把蒙版"补"出来。
        /// </summary>
        public void TestUi_无行动权点击不装填_获得行动权后也不补弹()
        {
            var arena = MakeArena(out var host);
            Script.Net.Godot.ClientMatchView c1 = null, c2 = null;
            try
            {
                c1 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
                c2 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 2, ownsCardManager: true);
                // 行动权在 P2 ⇒ P1 点按钮必须被拦
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 2,
                    deployCovertCount: 1, establishAssetCount: 1));
                c2.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 2,
                    deployCovertCount: 1, establishAssetCount: 1));
                arena.AttachLocalSeats(c1, c2, viewSeat: 1);

                var estBtn = arena.GetNodeOrNull<Button>("Player1Area/EstablishAssetButton");
                Assert.IsNotNull(estBtn, "战场应有「建立资产」按钮");
                var covBtn = arena.GetNodeOrNull<Button>("Player1Area/DeployCovertButton");
                Assert.IsNotNull(covBtn, "战场应有「派遣暗藏」按钮");

                estBtn.EmitSignal(Button.SignalName.Pressed);
                covBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1), "没有行动权时点按钮不该装填蒙版");
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(2), "更不该写到另一个座位那一格");

                // 行动权回到 P1（同一回合同一阶段）⇒ 旧实现会在这里"补弹"，必须仍然没有蒙版
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1));
                arena.TickMaskGuardForTest();
                arena.TickMaskGuardForTest();
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1),
                    "获得行动权后也不许补弹：点击被拒就是被拒，蒙版只能由「再点一次」建立");

                var hint = arena.GetNodeOrNull<TargetSelectionWindow>("MaskHintWindow");
                Assert.IsTrue(hint == null || !hint.Visible, "没有蒙版时不该有只读提示窗（它关不掉）");
            }
            finally
            {
                c1?.Dispose();
                c2?.Dispose();
                FreeArena(host, arena);
            }
        }

        /// <summary>
        /// 【2026-12-04·用户口径】被拦**必须给提示**，文案与卡牌拦截同款
        /// （`CheckPlayCardGate` 那套："现在没有行动权（当前行动权在玩家X）"
        /// "现在不是你的行动步骤（当前阶段：…）"），不再"只打日志、界面没反应"。
        /// </summary>
        public void TestUi_蒙版被拦给提示_文案与卡牌拦截同款()
        {
            var arena = MakeArena(out var host);
            Script.Net.Godot.ClientMatchView c1 = null, c2 = null;
            try
            {
                c1 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
                c2 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 2, ownsCardManager: true);
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 2,
                    deployCovertCount: 1, establishAssetCount: 1));
                c2.ApplySnapshot(c1.LastSnapshot);
                arena.AttachLocalSeats(c1, c2, viewSeat: 1);

                var estBtn = arena.GetNodeOrNull<Button>("Player1Area/EstablishAssetButton");
                Assert.IsNotNull(estBtn, "战场应有「建立资产」按钮");

                // ① 没有行动权
                estBtn.EmitSignal(Button.SignalName.Pressed);
                var notice = FindWindow<OnlineNoticeWindow>(arena);
                Assert.IsNotNull(notice, "被拦必须弹提示窗（不能只打一条日志）");
                Assert.IsTrue(notice.MessageForTest != null && notice.MessageForTest.Contains("建立资产"),
                    $"提示文案要点名是哪个基础行动（实际：{notice.MessageForTest}）");
                Assert.IsTrue(notice.MessageForTest.Contains("没有行动权"),
                    $"没有行动权时提示要写清楚原因（实际：{notice.MessageForTest}）");
                Assert.IsTrue(notice.MessageForTest.Contains("玩家2"),
                    $"要指出行动权在谁手上（实际：{notice.MessageForTest}）");
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1), "被拦时不许装填蒙版");
            }
            finally
            {
                c1?.Dispose();
                c2?.Dispose();
                FreeArena(host, arena);
            }
        }

        /// <summary>【2026-12-04】不在自己的行动步骤（先手的 P1 在后手步骤里）⇒ 提示写"不是你的行动步骤"。</summary>
        public void TestUi_蒙版被拦给提示_不在自己行动步骤()
        {
            var arena = MakeArena(out var host);
            Script.Net.Godot.ClientMatchView c1 = null, c2 = null;
            try
            {
                c1 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
                c2 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 2, ownsCardManager: true);
                // FirstPlayerId=1 ⇒ P1 的步骤是 ActionFirst；这里推到 ActionSecond 且行动权仍在 P1
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionSecond, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1));
                c2.ApplySnapshot(c1.LastSnapshot);
                arena.AttachLocalSeats(c1, c2, viewSeat: 1);

                var estBtn = arena.GetNodeOrNull<Button>("Player1Area/EstablishAssetButton");
                Assert.IsNotNull(estBtn, "战场应有「建立资产」按钮");
                estBtn.EmitSignal(Button.SignalName.Pressed);

                var notice = FindWindow<OnlineNoticeWindow>(arena);
                Assert.IsNotNull(notice, "被拦必须弹提示窗");
                Assert.IsTrue(notice.MessageForTest.Contains("不是你的行动步骤"),
                    $"不在自己的行动步骤时要这么写（实际：{notice.MessageForTest}）");
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1), "被拦时不许装填蒙版");
            }
            finally
            {
                c1?.Dispose();
                c2?.Dispose();
                FreeArena(host, arena);
            }
        }

        /// <summary>
        /// 【2026-12-04】退蒙版必须把"关不掉的只读提示窗"一起收掉：
        /// 它没有按钮、标题栏 X 也被忽略，一旦漏关玩家只能重开对局。
        /// 这里走守卫的"状态已 None 但仍可见"兜底分支（历史遗留/异步收尾撞车的形态）。
        /// </summary>
        public void TestUi_蒙版退出后只读提示窗必须收起()
        {
            var arena = MakeArena(out var host);
            Script.Net.Godot.ClientMatchView c1 = null, c2 = null;
            try
            {
                c1 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
                c2 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 2, ownsCardManager: true);
                var ok = MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1);
                c1.ApplySnapshot(ok);
                c2.ApplySnapshot(ok);
                arena.AttachLocalSeats(c1, c2, viewSeat: 1);

                var estBtn = arena.GetNodeOrNull<Button>("Player1Area/EstablishAssetButton");
                Assert.IsNotNull(estBtn, "战场应有「建立资产」按钮");

                estBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("EstablishAsset", arena.MaskModeForSeatForTest(1), "前置：应能进入蒙版");
                var hint = arena.GetNodeOrNull<TargetSelectionWindow>("MaskHintWindow");
                Assert.IsNotNull(hint, "进入蒙版应建只读提示窗");
                Assert.IsTrue(hint.Visible, "进入蒙版时提示窗应可见");

                // 行动权转走 ⇒ 守卫完整退出（提示窗必须一起隐藏）
                c1.ApplySnapshot(MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 2,
                    deployCovertCount: 1, establishAssetCount: 1));
                arena.TickMaskGuardForTest();
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1),
                    "行动权转交后蒙版必须退出（既有口径，本用例为兜底分支的前置）");
                Assert.IsFalse(hint.Visible, "蒙版退出后只读提示窗必须一起收掉");

                // 兜底分支本体：状态已是 None（模拟视觉残留），守卫仍要把提示窗收掉
                hint.ShowNotice("建立资产", "残留提示（模拟视觉未同步）");
                arena.TickMaskGuardForTest();
                Assert.IsFalse(hint.Visible, "状态为 None 时必须无条件收起只读提示窗（兜底分支）");
            }
            finally
            {
                c1?.Dispose();
                c2?.Dispose();
                FreeArena(host, arena);
            }
        }

        /// <summary>
        /// 【2026-12-04】蒙版的"步骤签名"：装填时记 (回合, 阶段, 先手, 行动权)，任一变化即作废。
        ///
        /// 为什么常规门禁不够：`CanDoBasicActionNow` 读客户端投影，而投影会被"表现未播完/决策窗未开"
        /// 推迟应用、队列还会合并快照 ⇒ 中间态可能整段看不到。签名让"装填时那一步已经结束"这件事
        /// 即使没有可见的中间态也能被识别 —— 这就是"稍后才弹出提示"的最后一条路径。
        ///
        /// 负例：把 `TickMaskGuard` 里 `MaskStampStillValid()` 那行注释掉 ⇒ 本用例红。
        /// </summary>
        public void TestUi_蒙版跨步骤作废_步骤签名()
        {
            var arena = MakeArena(out var host);
            Script.Net.Godot.ClientMatchView c1 = null, c2 = null;
            try
            {
                c1 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 1, ownsCardManager: true);
                c2 = new Script.Net.Godot.ClientMatchView(new Script.Net.Godot.NetClientCardManager(), 2, ownsCardManager: true);
                var ok = MakeSnap(3, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1);
                c1.ApplySnapshot(ok);
                c2.ApplySnapshot(ok);
                arena.AttachLocalSeats(c1, c2, viewSeat: 1);

                var estBtn = arena.GetNodeOrNull<Button>("Player1Area/EstablishAssetButton");
                Assert.IsNotNull(estBtn, "战场应有「建立资产」按钮");
                estBtn.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual("EstablishAsset", arena.MaskModeForSeatForTest(1), "前置：应能进入蒙版");

                // 下一回合，仍然是"自己的行动步骤 + 有行动权 + 有次数" ⇒ 常规门禁全部通过，
                // 只有步骤签名能认出"那一步已经过去了"。
                c1.ApplySnapshot(MakeSnap(4, TurnManager.TurnPhase.ActionFirst, priority: 1,
                    deployCovertCount: 1, establishAssetCount: 1));
                arena.TickMaskGuardForTest();
                Assert.AreEqual("None", arena.MaskModeForSeatForTest(1),
                    "跨回合/跨步骤的蒙版必须作废（不许活到下一步再冒出来）");
            }
            finally
            {
                c1?.Dispose();
                c2?.Dispose();
                FreeArena(host, arena);
            }
        }

        /// <summary>
        /// 【2026-12-04】建立资产的可拖起资格与服务端第 4.1 步同判据（【非资产】不可用），
        /// 避免"客户端让拖、服务端拒绝、玩家只看到一句『操作被拒绝』"。
        /// 反向验证：把 `EstablishAssetEligibility.IsEligible` 改回恒 `true` ⇒ 本条红。
        /// </summary>
        public void TestUi_建立资产资格_非资产不可拖起()
        {
            var normalTmpl = new PlayerCardData { UID = "T_asset_ok", CardName = "普通卡", CategoryFlag = CardCategory.Sorcery };
            var normalInst = new CardInstance(normalTmpl, "a1") { ControllerId = 1 };
            Assert.IsTrue(EstablishAssetEligibility.IsEligible(normalInst), "普通卡应可建立资产");

            var nonAssetTmpl = new PlayerCardData { UID = "T_nonasset", CardName = "非资产卡", CategoryFlag = CardCategory.Sorcery };
            nonAssetTmpl.EffectDataList.Add(KeywordEffects.NonAsset());
            var nonAssetInst = new CardInstance(nonAssetTmpl, "a2") { ControllerId = 1 };
            Assert.IsFalse(EstablishAssetEligibility.IsEligible(nonAssetInst),
                "带【非资产】的卡不能用于建立资产（与服务端 `EstablishAsset` 第 4.1 步同判据）");
            Assert.IsFalse(EstablishAssetEligibility.IsEligible(null), "空实例不可建立资产");

            // 源码契约：服务端门禁必须走同一份判据（别再写第二份字面量）
            using var f = Godot.FileAccess.Open("res://Script/Manager/TurnManager.cs", Godot.FileAccess.ModeFlags.Read);
            Assert.IsTrue(f != null, "应能读到 TurnManager.cs");
            string src = f.GetAsText();
            Assert.IsTrue(src.Contains("EstablishAssetEligibility.IsEligible(instance)", StringComparison.Ordinal),
                "服务端 `EstablishAsset` 必须复用 `EstablishAssetEligibility`（一份判据、两个消费点）");
        }

        // ==================== 脚手架 ====================
        private static TurnManager MakeTurn(int priority, TurnManager.TurnPhase phase)
        {
            var tm = new TurnManager();
            tm.FirstPlayerId = 1;
            tm.PriorityPlayerId = priority;
            tm.CurrentPhase = phase;
            return tm;
        }

        private static T FindByName<T>(Node root, string name) where T : Node
        {
            if (root == null || !GodotObject.IsInstanceValid(root)) return null;
            var direct = root.GetNodeOrNull<T>(name);
            if (direct != null) return direct;
            foreach (var child in root.GetChildren())
            {
                var hit = FindByName<T>(child, name);
                if (hit != null) return hit;
            }
            return null;
        }

        /// <summary>战场直属子节点里的第一个 `T`（提示窗都挂在 Arena 下；跳过已排队的旧节点）。</summary>
        private static T FindWindow<T>(ArenaOl arena) where T : Node
        {
            if (arena == null || !GodotObject.IsInstanceValid(arena)) return null;
            foreach (var child in arena.GetChildren())
                if (child is T w && GodotObject.IsInstanceValid(w) && !w.IsQueuedForDeletion())
                    return w;
            return null;
        }

        /// <summary>实例化真战场（照 `ArenaInputFocusTests` 的挂载方式：`tree.Root` 在套件执行期正忙，
        /// 故优先挂到 `GameManager`，否则 `_Ready` 不跑会导致假通过）。</summary>
        private static ArenaOl MakeArena(out Node host)
        {
            var scene = GD.Load<PackedScene>(ArenaScenePath);
            Assert.IsNotNull(scene, "ArenaOl.tscn 应可加载");
            var arena = scene.Instantiate<ArenaOl>();
            Assert.IsNotNull(arena, "ArenaOl 应可实例化");

            host = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                ? (Node)GameManager.Instance
                : (Engine.GetMainLoop() as SceneTree)?.Root;
            Assert.IsNotNull(host, "应有可用的挂载宿主");
            host.AddChild(arena);
            return arena;
        }

        private static void FreeArena(Node host, ArenaOl arena)
        {
            if (arena == null || !GodotObject.IsInstanceValid(arena)) return;
            if (host != null && GodotObject.IsInstanceValid(host) && arena.GetParent() == host)
                host.RemoveChild(arena);
            arena.QueueFree();
        }
    }
}
