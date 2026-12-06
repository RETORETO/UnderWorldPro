using System;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【状态触发·2026-11-10】"**条件达成即触发**"（`EffectTiming.StateCondition`）。
    ///
    /// 卡文形态：MSJZ02「强制触发：当你操控四个或更多仙灵角色时，转变」、JZ065「当此卡封印着三张或更多牌时，转变」、
    /// WM 秘密计划「达成推进 N 时…」、WM049⑤「秘社有三隐秘 ⇒ 置入计分区」。
    ///
    /// 这条基础设施的两种失败都是**静默**的，所以每条断言都钉着一个具体失败模式：
    ///  · 不记账 ⇒ 条件为真 → 入堆 → 结算 → 收尾重算 → 再入堆 ⇒ **无限循环**（进程还活着，日志刷屏）；
    ///  · 记账写晚 ⇒ 同一次结算里放标志/转变会先把重算跑一遍 ⇒ **重复入堆**；
    ///  · 谓词不白名单 ⇒ `EvaluateCondition` 的 `default` 恒真 ⇒ **"名字写错"变成"永远达成"**；
    ///  · 收尾点漏挂 ⇒ 条件成立却**永远不触发**（只在"某个别的效果刚好结算"时才顺带触发，表现为"时灵时不灵"）。
    ///
    /// 用例只走 `TurnManager.TryEvaluateStateTriggers()`（生产调用点就是它），不直接调 registry ——
    /// 否则"接线漏了"这种最常见的错会被测试绕过。
    /// </summary>
    public class StateTriggerTests : TestRunner
    {
        private const string Spirit = "仙灵";

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261110 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            game.TurnManager.SetTriggerView(new EnterAllTriggerView());
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            game.TurnManager.PriorityPlayerId = 1;
            return game;
        }

        /// <summary>
        /// 状态触发探针：卡面写一条 `StateCondition` 效果（条件＝操控 ≥N 个仙灵角色）。
        /// `predicate` 可替换成未登记谓词做 fail-closed 负例。
        /// </summary>
        private static PlayerCardData StateProbe(string uid, int need = 2, string predicate = "AllySubCategoryCountAtLeast",
            string param = null)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "状态探针_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = 1,
            };
            tmpl.SubCategories.Add(Spirit);
            tmpl.EffectDataList.Add(new EffectData
            {
                EffectId = uid + "_S_State",
                Timing = EffectTiming.StateCondition,
                Scope = ZoneScope.AreaZone,
                Condition = new EffectCondition
                {
                    Predicate = predicate,
                    Param = param ?? $"{Spirit},{need}",
                },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Draw, Args = new Array<string> { "1" } },
                },
                Duration = "瞬时",
                Forced = true,
            });
            tmpl._effectsInjected = true;      // 阻止 EnsureEffects 清空手填的效果
            return tmpl;
        }

        /// <summary>无状态触发的普通仙灵角色（凑数用）。</summary>
        private static PlayerCardData SpiritFiller(string uid)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "仙灵_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Character,
                Defense = 1,
            };
            tmpl.SubCategories.Add(Spirit);
            tmpl._effectsInjected = true;
            return tmpl;
        }

        private static CardInstance PutInArea(GameInitializer game, PlayerCardData tmpl, int owner, string area)
        {
            var inst = game.CardManager.CreateCardInstance(tmpl, owner);
            game.ZoneManager.MoveToArea(inst, area, owner);
            return inst;
        }

        /// <summary>把堆叠跑到空（强制触发也要双方让过才结算）。跑不空即用例失败。</summary>
        private static void ResolveStack(GameInitializer game)
        {
            for (int i = 0; i < 8 && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
            Assert.IsTrue(game.StackManager.IsEmpty, "用例前置：堆叠应已结算干净（否则后面几条断言会被'堆叠非空不重算'挡掉，变成假绿）");
        }

        // ==================== ① 条件达成 ⇒ 入堆一次 ====================

        /// <summary>操控 2 个仙灵 ⇒ 条件达成 ⇒ 入堆；再重算一次**不得**重复入堆（已记账）。</summary>
        public void TestStateTrigger_条件达成入堆一次且不重复触发()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var probe = PutInArea(game, StateProbe("ST_A"), 1, area);
            PutInArea(game, SpiritFiller("ST_A2"), 1, area);   // 第 2 个仙灵 ⇒ 达成 ≥2

            Assert.IsTrue(game.StackManager.IsEmpty, "用例前提：开局堆叠应为空");
            Assert.IsFalse(probe.HasFiredStateTrigger("ST_A_S_State"), "用例前提：开局不应有已触发标记");

            game.TurnManager.TryEvaluateStateTriggers();
            Assert.IsFalse(game.StackManager.IsEmpty, "条件达成（本方 2 个仙灵）⇒ 状态触发必须入堆叠");
            Assert.IsTrue(probe.HasFiredStateTrigger("ST_A_S_State"),
                "入堆叠的同时必须写「已触发」标记（否则收尾重算会再次收集 ⇒ 无限循环）");

            // 🔴 先结算干净：堆叠非空时收尾点**本来**就不重算（见用例⑤），
            //    不结算干净就断言"第二次不重复"是假绿（挡它的不是记账而是"堆叠非空"）。
            ResolveStack(game);

            game.TurnManager.TryEvaluateStateTriggers();
            Assert.IsTrue(game.StackManager.IsEmpty,
                "同一条状态触发本局只入堆一次：条件仍成立但已记账 ⇒ 第二次重算不得再收集");
        }

        // ==================== ② 负例：条件不满足 ====================

        /// <summary>只操控 1 个仙灵（阈值 2）⇒ 不达标 ⇒ 不入堆、不记账。</summary>
        public void TestStateTrigger_条件不满足不触发()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var probe = PutInArea(game, StateProbe("ST_B"), 1, area);

            game.TurnManager.TryEvaluateStateTriggers();
            Assert.IsTrue(game.StackManager.IsEmpty, "本方只有 1 个仙灵（< 2）⇒ 不该触发");
            Assert.IsFalse(probe.HasFiredStateTrigger("ST_B_S_State"),
                "条件不满足时**不得**记账：否则条件后来真达成了也永远不触发（比不触发更难查）");
        }

        // ==================== ③ 负例：谓词未登记 ⇒ fail-closed ====================

        /// <summary>
        /// 谓词写着 `Always`（恒真、且**不在**状态条件白名单里）⇒ 不触发。
        /// 这一条守的是"笔误变成永远达成"：`EvaluateCondition` 对未知谓词的 `default` 是**恒真**，
        /// 状态触发若直接复用它，写错一个字母就会在开局立刻强制结算一次。
        /// </summary>
        public void TestStateTrigger_谓词未登记时failClosed()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var probe = PutInArea(game, StateProbe("ST_C", predicate: "Always", param: ""), 1, area);

            game.TurnManager.TryEvaluateStateTriggers();
            Assert.IsTrue(game.StackManager.IsEmpty,
                "`Always` 不在 `StateTriggerRule.AllowedPredicates` 里 ⇒ 必须不触发（fail-closed），不能因 default 恒真而入堆");
            Assert.IsFalse(probe.HasFiredStateTrigger("ST_C_S_State"), "被白名单拦下的谓词不得记账");
        }

        // ==================== ④ 负例：不在生效区 ====================

        /// <summary>状态触发卡在**手牌**里（未进场）⇒ 不收集（与事件触发同一生效区判据）。</summary>
        public void TestStateTrigger_不在生效区不收集()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var hand = game.CardManager.CreateCardInstance(StateProbe("ST_D"), 1);
            game.ZoneManager.MoveToHand(hand, 1);
            PutInArea(game, SpiritFiller("ST_D2"), 1, area);

            game.TurnManager.TryEvaluateStateTriggers();
            Assert.IsTrue(game.StackManager.IsEmpty, "卡在手牌里不该触发（`Scope=AreaZone`，生效区判据与事件触发同源）");
        }

        // ==================== ⑤ 收尾点门禁：堆叠非空不重算 ====================

        /// <summary>
        /// 堆叠还有条目未结算时**不做**状态触发重算 —— 否则会拿"这一批的中间态"当达成的条件。
        /// 场景：本次触发的效果还在堆叠上（尚未结算），不应再叠一条。
        /// </summary>
        public void TestStateTrigger_堆叠非空时不重算()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            PutInArea(game, StateProbe("ST_E"), 1, area);
            PutInArea(game, SpiritFiller("ST_E2"), 1, area);

            game.TurnManager.TryEvaluateStateTriggers();
            int pending = game.StackManager.Entries.Count;
            Assert.IsTrue(pending > 0, "用例前提：第一次重算已入堆");

            game.TurnManager.TryEvaluateStateTriggers();
            Assert.AreEqual(pending, game.StackManager.Entries.Count,
                "堆叠非空（还有条目没结算）⇒ 收尾点不应重算、更不应追加条目");
        }

        // ==================== ⑥ 开局清空记账 ====================

        /// <summary>
        /// 「已触发」是**整局**维度：同一局内条件再成立也不重触发（离场/换区不清），
        /// 只有开局重置（`ResetAllAbilityUsesThisGame`）才清。这一条同时是"无限循环"的行为级守卫：
        /// 记账若被写成"条件转 false 就重新武装"，条件持续成立时会反复入堆。
        /// </summary>
        public void TestStateTrigger_已触发记账只在开局清空()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var probe = PutInArea(game, StateProbe("ST_F"), 1, area);
            PutInArea(game, SpiritFiller("ST_F2"), 1, area);

            game.TurnManager.TryEvaluateStateTriggers();
            Assert.IsTrue(probe.HasFiredStateTrigger("ST_F_S_State"), "用例前提：先触发过一次");
            ResolveStack(game);

            // 条件仍成立（两个仙灵都还在场）⇒ 再重算**不得**再入堆
            game.TurnManager.TryEvaluateStateTriggers();
            Assert.IsTrue(game.StackManager.IsEmpty, "同一局内条件再成立也不重触发（已记账）");

            // 离场再进场也不复活
            game.ZoneManager.MoveToHand(probe, 1);
            game.ZoneManager.MoveToArea(probe, area, 1);
            game.TurnManager.TryEvaluateStateTriggers();
            Assert.IsTrue(game.StackManager.IsEmpty, "离场/换区**不**清「已触发」标记（清空只发生在开局）");

            // 开局重置 ⇒ 记账被清 ⇒ 下一次重算能再次触发
            game.CardManager.ResetAllAbilityUsesThisGame();
            Assert.IsFalse(probe.HasFiredStateTrigger("ST_F_S_State"),
                "开局重置（`ResetAllAbilityUsesThisGame`）必须清掉「已触发」标记，否则第二局永远不再触发");
            game.TurnManager.TryEvaluateStateTriggers();
            Assert.IsFalse(game.StackManager.IsEmpty, "记账被清且条件仍成立 ⇒ 重算应再次入堆（证明上面那条不是恒不触发）");
        }

        // ==================== ⑦ 两条新谓词 ====================

        /// <summary>
        /// `SealedAtLeast`（JZ065 封印 ≥3）与 `CouncilMarkAtLeast`（WM049⑤ 秘社三隐秘）：
        /// 都必须是**参数化**且**边界正确**（N-1 不满足、N 满足），否则状态触发会在错误的时刻达成。
        /// </summary>
        public void TestStateTrigger_封印数与秘社标志两条谓词()
        {
            var game = NewGame();
            string area = game.AreaManager.GetOrderedAreaUids()[0];
            var host = PutInArea(game, SpiritFiller("ST_G"), 1, area);
            var sealed1 = game.CardManager.CreateCardInstance(SpiritFiller("ST_G1"), 1);
            var sealed2 = game.CardManager.CreateCardInstance(SpiritFiller("ST_G2"), 1);
            game.ZoneManager.MoveToGraveyard(sealed1, 1);
            game.ZoneManager.MoveToGraveyard(sealed2, 1);
            game.TurnManager.SealCard(sealed1, host);
            game.TurnManager.SealCard(sealed2, host);

            var ee = game.EffectEngine;
            Assert.IsFalse(ee.EvaluateCondition("SealedAtLeast", host, host, host, -1, null, "3"),
                "封印 2 张 < 3 ⇒ 不满足");
            Assert.IsTrue(ee.EvaluateCondition("SealedAtLeast", host, host, host, -1, null, "2"),
                "封印 2 张 ≥ 2 ⇒ 满足（参数化生效，不是恒 false）");

            for (int i = 0; i < 2; i++)
                game.CardManager.AddCounter(CouncilMarks.GetCouncil(game.ZoneManager, 1), CouncilMarks.Secret, 1);
            Assert.IsFalse(ee.EvaluateCondition("CouncilMarkAtLeast", host, host, host, -1, null, $"{CouncilMarks.Secret},3"),
                "秘社 2 个隐秘 < 3 ⇒ 不满足");
            game.CardManager.AddCounter(CouncilMarks.GetCouncil(game.ZoneManager, 1), CouncilMarks.Secret, 1);
            Assert.IsTrue(ee.EvaluateCondition("CouncilMarkAtLeast", host, host, host, -1, null, $"{CouncilMarks.Secret},3"),
                "秘社 3 个隐秘 ≥ 3 ⇒ 满足");
            Assert.IsTrue(ee.EvaluateCondition("CouncilMarkAtLeast", host, host, host, -1, null, ""),
                "缺省参数＝隐秘 ≥ 1（卡文默认口径）");
        }

        // ==================== ⑧ 源码契约：两个收尾点都必须挂上 ====================

        /// <summary>
        /// 状态触发"永远不触发"的头号原因是**收尾点没挂**（代码全对，只是没人调）。
        /// 行为用例拦不住它：用例显式调 `TryEvaluateStateTriggers()`，接线漏了照样绿。
        /// 故用源码契约钉住两个调用点及其**相对顺序**（与 `ArenaOl` 的排版契约同款理由）。
        ///
        /// 【SYS-01·2026-11-24】**"解锁调用"有两种合法写法**，本契约必须都认：
        ///  · `ExitAtomicWhenIdle();` —— 未分段（或幂等兜底）时的空闲解锁；
        ///  · `EndAtomicSection();` —— 原子分段嵌套下的**本段收尾**（最外层归零才真解锁，见 `BeginAtomicSection`）。
        /// 锁的实现从布尔值换成嵌套计数后，`ResolveStackTop` 尾部与 `OnEngineChainSettled` 的收尾改写为
        /// `EndAtomicSection()`。要钉的**不变量**没变：重算发生在"本段释放之后、堆叠为空之时"，
        /// 而不是持锁期间。故这里只认"两条中先出现的那一条"，不锁具体名字。
        /// </summary>
        public void Test源码契约_两个结算收尾点都必须重算状态触发()
        {
            string body = ReadSource("Script/Manager/TurnManager.cs");
            Assert.IsTrue(!string.IsNullOrEmpty(body), "读不到 TurnManager.cs（路径/改名了就更新本用例）");

            int resolve = body.IndexOf("private void ResolveStackTop(", StringComparison.Ordinal);
            Assert.IsTrue(resolve > 0, "找不到 ResolveStackTop（改名了就更新本用例）");
            string resolveBody = body.Substring(resolve, Math.Min(6000, body.Length - resolve));

            int unlock1 = UnlockCallIndex(resolveBody, 0);
            int eval1 = CallIndex(resolveBody, unlock1, "TryEvaluateStateTriggers();");
            int free1 = CallIndex(resolveBody, 0, "ProcessQueuedFreePlays();");
            Assert.IsTrue(unlock1 >= 0, "ResolveStackTop 里找不到解锁调用（ExitAtomicWhenIdle() 或 EndAtomicSection()）");
            Assert.IsTrue(eval1 > unlock1, "🔴 状态触发重算必须在**本段释放之后**（结算持锁期间重算会与'拒绝让过/出牌'打架）");
            Assert.IsTrue(free1 > eval1, "🔴 必须在 ProcessQueuedFreePlays() **之前**（免费打出会让堆叠重新非空 ⇒ 之后就轮不到重算了）");

            int settled = body.IndexOf("public void OnEngineChainSettled(", StringComparison.Ordinal);
            Assert.IsTrue(settled > 0, "找不到 OnEngineChainSettled（改名了就更新本用例）");
            string settledBody = body.Substring(settled, Math.Min(6000, body.Length - settled));
            int unlock2 = UnlockCallIndex(settledBody, 0);
            int eval2 = CallIndex(settledBody, unlock2, "TryEvaluateStateTriggers();");
            Assert.IsTrue(unlock2 >= 0, "OnEngineChainSettled 里找不到解锁调用（ExitAtomicWhenIdle() 或 EndAtomicSection()）");
            Assert.IsTrue(eval2 > unlock2,
                "🔴 挂起-续算链（OnEngineChainSettled）也必须重算：这条路径不进 ResolveStackTop 的尾部，漏了就'只有某些效果结算后才触发'");
        }

        /// <summary>解锁调用＝两条合法写法里**先出现**的那一条（见用例注释：分段嵌套下改写为 `EndAtomicSection()`）。</summary>
        private static int UnlockCallIndex(string body, int from)
        {
            int a = CallIndex(body, from, "ExitAtomicWhenIdle();");
            int b = CallIndex(body, from, "EndAtomicSection();");
            if (a < 0) return b;
            if (b < 0) return a;
            return Math.Min(a, b);
        }

        private static string ReadSource(string relPath)
        {
            string abs = global::Godot.ProjectSettings.GlobalizePath("res://" + relPath);
            try { return System.IO.File.Exists(abs) ? System.IO.File.ReadAllText(abs) : null; }
            catch (System.Exception) { return null; }
        }

        /// <summary>从 <paramref name="from"/> 起找第一条"整行就是该调用"的语句（跳过注释里的同名文字），返回行首下标。</summary>
        private static int CallIndex(string body, int from, string call)
        {
            if (body == null) return -1;
            int i = Math.Max(0, from);
            while (i < body.Length)
            {
                int lineEnd = body.IndexOf('\n', i);
                if (lineEnd < 0) lineEnd = body.Length;
                string line = body.Substring(i, lineEnd - i).Trim();
                if (line == call) return i;
                i = lineEnd + 1;
            }
            return -1;
        }
    }
}
