using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【WM 对局反馈·S02】标准付费推进的**时机门禁**。
    ///
    /// 用户反馈的形态是"计划能推进，但推进发生在不该推进的时候"（对手的步骤、或堆叠里还有待结算的效果）。
    /// 权威判据只有一处：`TurnManager.CanAdvancePlan`，它同时被
    ///   · 生产入口 `TurnManager.AdvancePlan`（服务端执行一次推进）、
    ///   · 座位投影 `LegalityProjection`（决定客户端亮不亮 / 双击是否提交）
    /// 复用。因此**门禁缺一条**，客户端亮灯与服务端放行会同时错，且不会互相发现。
    ///
    /// 缺的两条（2026-12-03 核查）：
    ///  · **步骤归属**：推进是"标准行动能力"，只能在自己的行动步骤使用。旧判据只查"是否处于行动阶段"
    ///    （`IsActionPhase()` 对 ActionFirst/ActionSecond 都返回真）＋"优先权在自己"，于是
    ///    **对手的步骤里只要优先权回到自己就仍能推进**（快速行动窗口期的真实组合）；
    ///  · **堆叠为空**：推进直接结算、不入堆叠、不可被响应 ⇒ 有任何待结算条目时都还没轮到"新的一次行动"。
    ///
    /// 不动的东西（本用例一并守住，防止"顺手加严"）：效果引擎里的推进
    /// （`EffectEngine` 的 `AdvancePlan` 动作，如 WM077 横置推进）走的是效果结算，**不受本门禁约束**；
    /// 费用不足、未结附秘社、非本方控制等既有拒绝理由保持原样。
    /// </summary>
    public class WmPlanAdvanceTimingTests : TestRunner
    {
        private const string PlanUid = "WM092_jihuashenmixueyanjiu";

        private static GameInitializer NewGame(int firstPlayer, TurnManager.TurnPhase phase, int priority)
        {
            var game = JzWmFixture.Game();
            game.TurnManager.FirstPlayerId = firstPlayer;
            game.TurnManager.CurrentPhase = phase;
            game.TurnManager.PriorityPlayerId = priority;
            game.PlayerManager.GrantTemporaryMana(1, 5);
            game.PlayerManager.GrantTemporaryMana(2, 5);
            return game;
        }

        /// <summary>把真实 WM092 结附到指定玩家的秘社上（生产同款入口 `AttachAndRegister`）。</summary>
        private static CardInstance PlanOnCouncil(GameInitializer game, int playerId)
        {
            var council = CouncilMarks.GetCouncil(game.ZoneManager, playerId);
            Assert.IsNotNull(council, $"用例前提：玩家{playerId} 必须有秘社");
            var tmpl = JzWmFixture.Load("WM", PlanUid);
            Assert.IsTrue(tmpl.CanAdvance, "用例前提：WM092 卡面声明「可推进」");
            var card = game.CardManager.CreateCardInstance(tmpl, playerId);
            game.ZoneManager.AttachAndRegister(card, council);
            Assert.AreEqual(CardZone.AttachedZone, card.CurrentZone);
            return card;
        }

        private static int AdvanceMarks(CardInstance card)
            => card.Counters.TryGetValue("推进标志", out int n) ? n : 0;

        /// <summary>
        /// 【S02·主判据】本人步骤＋空栈才可推进；对手步骤、堆叠非空、以及二者在**投影**里同步被拒。
        /// </summary>
        [Scenario("SCN-WM-S02-OWN-STEP-EMPTY-STACK")]
        public void TestS02_推进只在本人步骤且堆叠为空时可用()
        {
            // ① 正例：本人的行动步骤（先手 ActionFirst）＋空栈 ⇒ 可推进，真扣费、真放标志
            {
                var game = NewGame(firstPlayer: 1, TurnManager.TurnPhase.ActionFirst, priority: 1);
                Assert.IsTrue(game.StackManager.IsEmpty, "用例前提：堆叠为空");
                var plan = PlanOnCouncil(game, 1);
                int manaBefore = game.PlayerManager.GetAvailableMana(1);

                Assert.IsTrue(game.TurnManager.CanAdvancePlan(1, plan.UID, out string why),
                    $"★本人的行动步骤＋空栈必须可推进（实际被拒：{why}）");
                Assert.IsTrue(game.TurnManager.AdvancePlan(1, plan.UID, out string err), err);
                Assert.AreEqual(1, AdvanceMarks(plan), "推进一次放 1 枚标志");
                Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1), "推进付 1 点费用");
            }

            // ② 堆叠非空 ⇒ 拒绝：无扣费、无标志（推进不可被响应，也不能插在结算中间）
            {
                var game = NewGame(firstPlayer: 1, TurnManager.TurnPhase.ActionFirst, priority: 1);
                var plan = PlanOnCouncil(game, 1);
                Assert.IsTrue(game.StackManager.Push(new StackEntry(2, "先前待结算效果")), "用例前提：造一条待结算条目");
                int manaBefore = game.PlayerManager.GetAvailableMana(1);

                Assert.IsFalse(game.TurnManager.CanAdvancePlan(1, plan.UID, out string why),
                    "★堆叠非空时不得推进（尚未轮到新的一次行动）");
                Assert.IsTrue((why ?? "").Contains("堆叠"), $"★拒绝理由应指明堆叠（实际：{why}）");
                Assert.IsFalse(game.TurnManager.AdvancePlan(1, plan.UID, out _), "权威入口同样拒绝");
                Assert.AreEqual(0, AdvanceMarks(plan), "被拒绝时不得放标志");
                Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "被拒绝时不得扣费");
            }

            // ③ 对手的步骤（阶段＝ActionSecond，属后手）但优先权此刻在自己 ⇒ 仍拒绝
            //    旧判据只查 IsActionPhase()＋PriorityPlayerId ⇒ 这里会被放行，是本条的核心红点。
            {
                var game = NewGame(firstPlayer: 1, TurnManager.TurnPhase.ActionSecond, priority: 1);
                var plan = PlanOnCouncil(game, 1);
                int manaBefore = game.PlayerManager.GetAvailableMana(1);

                Assert.IsFalse(game.TurnManager.CanAdvancePlan(1, plan.UID, out string why),
                    "★对手的行动步骤里即使优先权在自己也不得推进");
                Assert.IsTrue((why ?? "").Contains("步骤"), $"★拒绝理由应指明步骤归属（实际：{why}）");
                Assert.IsFalse(game.TurnManager.AdvancePlan(1, plan.UID, out _), "权威入口同样拒绝");
                Assert.AreEqual(0, AdvanceMarks(plan), "被拒绝时不得放标志");
                Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "被拒绝时不得扣费");
            }

            // ④ 投影同解：座位投影就是客户端双击的判据，不能与权威入口分叉
            {
                var game = NewGame(firstPlayer: 1, TurnManager.TurnPhase.ActionFirst, priority: 1);
                var plan = PlanOnCouncil(game, 1);
                Assert.IsTrue(game.BuildSnapshotFor(1).View.AdvancePlanUids.Contains(plan.UID),
                    "★本人步骤＋空栈 ⇒ 投影应亮");

                Assert.IsTrue(game.StackManager.Push(new StackEntry(2, "先前待结算效果")));
                Assert.IsFalse(game.BuildSnapshotFor(1).View.AdvancePlanUids.Contains(plan.UID),
                    "★堆叠非空 ⇒ 投影必须熄灭（否则玩家双击提交后被服务端拒，表现为「点了没反应」）");

                var game2 = NewGame(firstPlayer: 1, TurnManager.TurnPhase.ActionSecond, priority: 1);
                var plan2 = PlanOnCouncil(game2, 1);
                Assert.IsFalse(game2.BuildSnapshotFor(1).View.AdvancePlanUids.Contains(plan2.UID),
                    "★对手步骤 ⇒ 投影必须熄灭");
            }
        }

        /// <summary>
        /// 【S02·回归边界】效果引擎自己执行的推进不被标准门禁挡住。
        ///
        /// WM077「横置：推进目标计划」是**效果动作**（`EffectEngine` 的推进分支），它的合法性由效果前置
        /// （横置自己、目标合法）决定，不该被"阶段/优先权/堆叠"这些标准行动门禁二次拦截。
        /// 若把两条新判据错放进 `CanAdvancePlanOnCard`（投影逐卡复用的那层），这条会红。
        /// </summary>
        [Scenario("SCN-WM-S02-EFFECT-ADVANCE-NOT-GATED")]
        public void TestS02_效果推进不受标准行动门禁限制()
        {
            var game = NewGame(firstPlayer: 1, TurnManager.TurnPhase.ActionSecond, priority: 1);
            var plan = PlanOnCouncil(game, 1);
            Assert.IsFalse(game.TurnManager.CanAdvancePlan(1, plan.UID, out _),
                "用例前提：标准门禁此刻拒绝（对手步骤）");

            // 效果侧的唯一判据是 CanAdvancePlanOnCard（不含阶段/优先权/原子锁）
            Assert.IsTrue(game.TurnManager.CanAdvancePlanOnCard(1, plan, out string why),
                $"★效果推进只判「这张卡此刻能否被推进」，不得受标准行动时机影响（实际：{why}）");
        }
    }
}
