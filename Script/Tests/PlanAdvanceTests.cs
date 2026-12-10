using System.Collections.Generic;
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
    /// 【秘密计划·推进·2026-11-09 用户口径】推进＝**标准行动能力**（不是效果）：
    ///  · "门禁上和建立资产/秘密派遣相同" ⇒ 行动阶段 + 有行动权；
    ///  · "发动推进能力需要支付1费用" ⇒ **1 点法力**，用户澄清**不占行动次数**
    ///    （所以 `HasEstablishAssetCharge` 那类次数校验**不能**照搬）；
    ///  · "也一样不能被响应" ⇒ 直接结算、不入堆叠；
    ///  · "在卡上放置一个推进标志"；
    ///  · "推进秘密计划不需要展示卡" ⇒ **不看朝向**，背面朝上也照推。
    ///
    /// 为什么要逐条守：这张能力横跨"基础行动"与"能力发动"两套门禁，写错的方式都很安静——
    /// 少一条行动权校验 ⇒ 对手能替你推进；费用检查放到放标志之后 ⇒ 没钱也能涨进度；
    /// 用 `ZoneDetailId` 判宿主 ⇒ 结附于秘社时它是"秘社所在地区"（常为空），判定恒假、按钮永远灰。
    /// </summary>
    public class PlanAdvanceTests : TestRunner
    {
        // ==================== 装配 ====================

        private static GameInitializer NewGame()
        {
            var game = new GameInitializer { DebugSeed = 20261109 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(2);
            game.TurnManager.SetTriggerView(new AbandonTriggerView());
            // `StartMatch` 停在调度/准备阶段，而推进入口在**行动阶段**才放行
            game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
            return game;
        }

        private sealed class AbandonTriggerView : Script.Interfaces.ITriggerView
        {
            public void OpenTriggerOrderForPlayer(int ownerPlayerId,
                List<Script.Data.Effects.StackEffectInstance> triggers,
                System.Action<List<Script.Data.Effects.StackEffectInstance>> onEnterStack, System.Action onDone)
                => onDone?.Invoke();

            public void RequestTargetSelection(Script.Data.Effects.StackEffectInstance trigger, List<string> validTargetUids,
                System.Action<string> onPicked)
                => onPicked?.Invoke(null);

            public void RemoveOrderEntries(List<Script.Data.Effects.StackEffectInstance> pushed) { }
        }

        /// <summary>记录所有经总线下发的事件（纯观察 Emit 是否发生，不接触发收集）。</summary>
        private sealed class RecordingBus
        {
            public readonly List<(GameEvent evt, TriggerContext ctx)> Events = new List<(GameEvent, TriggerContext)>();
            public GameEventBus Bus { get; }
            public RecordingBus()
            {
                Bus = new GameEventBus();
                Bus.SetDispatch((e, c) => Events.Add((e, c)));
            }
            public int Count(GameEvent e)
            {
                int n = 0;
                foreach (var x in Events) if (x.evt == e) n++;
                return n;
            }
            public TriggerContext Last(GameEvent e)
            {
                for (int i = Events.Count - 1; i >= 0; i--) if (Events[i].evt == e) return Events[i].ctx;
                return null;
            }
        }

        private static PlayerCardData PlanProbe(string uid, bool canAdvance)
        {
            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = "计划_" + uid,
                Cost = 0,
                CategoryFlag = CardCategory.Attachment,
                SubCategories = new Array<string> { "计划" },
                CanAdvance = canAdvance,
            };
            tmpl._effectsInjected = true;
            return tmpl;
        }

        /// <summary>把一张计划附属结附到指定玩家的秘社上（生产同款入口 `AttachAndRegister`）。</summary>
        private static CardInstance PlanOnCouncil(GameInitializer game, string uid, bool canAdvance, int playerId)
        {
            var council = CouncilMarks.GetCouncil(game.ZoneManager, playerId);
            Assert.IsNotNull(council, $"用例前提：玩家{playerId} 必须有秘社");
            var att = game.CardManager.CreateCardInstance(PlanProbe(uid, canAdvance), playerId);
            game.ZoneManager.AttachAndRegister(att, council);
            return att;
        }

        private static int AdvanceMarks(CardInstance card)
            => card.Counters.TryGetValue("推进标志", out int n) ? n : 0;

        // ==================== ① 正常路径 ====================

        public void TestAdvance_推进完成后回到步骤优先玩家()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            // 【2026-12-03·S02】**步骤归属必须真实**：`ActionSecond` 的优先玩家是**后手**
            // （`GetPriorityPlayer()`：`FirstPlayerId == 1 ? 2 : 1`），所以"玩家2 在后手步骤推进"
            // 的前提是先手为 1。原构造写 `FirstPlayerId = 2` 等于让先手去打后手步骤——
            // 旧门禁不查步骤归属才一直绿，加了归属校验后立刻红在这里，属**用例前提写错**而非实现错。
            tm.FirstPlayerId = 1;
            tm.EnterPhase(TurnManager.TurnPhase.ActionSecond);
            var plan = PlanOnCouncil(game, "PLAN_PRIORITY", canAdvance: true, playerId: 2);
            game.PlayerManager.GrantTemporaryMana(2, 1);

            tm.Pass(1);
            Assert.AreEqual(2, tm.PriorityPlayerId);
            Assert.IsTrue(tm.AdvancePlan(2, plan.UID, out var error), error);
            Assert.AreEqual(1, AdvanceMarks(plan));
            // 「回到步骤优先玩家」：ActionSecond 的优先玩家是**后手本人**（`GetPriorityPlayer()`），
            // 推进完成后行动权仍归他（不是留给"刚建立/推进的那张卡的主人"，也不落到先手）。
            Assert.AreEqual(2, tm.PriorityPlayerId, "推进完成后行动权回到本步骤的优先玩家（后手）");
            tm.Pass(2);
            Assert.AreEqual(1, tm.PriorityPlayerId, "后手让过 ⇒ 行动权转给先手");
        }

        /// <summary>行动阶段 + 有行动权 + 秘社上的可推进计划 + 有 1 法力 ⇒ 标志 0→1，法力 -1。</summary>
        public void TestAdvance_正常推进放一个标志()
        {
            var game = NewGame();
            game.TurnManager.PriorityPlayerId = 1;
            game.PlayerManager.GrantTemporaryMana(1, 5);

            var plan = PlanOnCouncil(game, "PLAN_OK", canAdvance: true, playerId: 1);
            Assert.AreEqual(0, AdvanceMarks(plan), "用例前提：初始没有推进标志");
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            Assert.IsTrue(game.TurnManager.AdvancePlan(1, plan.UID, out string err), $"推进应成功（错误：{err}）");
            Assert.AreEqual(1, AdvanceMarks(plan), "推进一次放 **1 个**推进标志");
            Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1), "推进支付 1 点法力");
        }

        /// <summary>连续推进两次 ⇒ 2 个标志（推进没有"每回合一次"的次数限制，只要付得起）。</summary>
        public void TestAdvance_连续推进累加()
        {
            var game = NewGame();
            game.TurnManager.PriorityPlayerId = 1;
            game.PlayerManager.GrantTemporaryMana(1, 5);

            var plan = PlanOnCouncil(game, "PLAN_TWICE", canAdvance: true, playerId: 1);

            Assert.IsTrue(game.TurnManager.AdvancePlan(1, plan.UID, out _), "第一次推进");
            Assert.IsTrue(game.TurnManager.AdvancePlan(1, plan.UID, out _), "第二次推进");
            Assert.AreEqual(2, AdvanceMarks(plan), "两次推进 ⇒ 2 个标志（不是覆盖成 1 个）");
        }

        /// <summary>
        /// 【2026-11-10 BUG 修复】推进标志必须经 `CardManager.AddCounter` 广播 `OnMarkerPlaced`。
        /// 不广播 ⇒ 「达成推进 N 时」这类状态触发永远收不到"标志放下了"这件事（§十二·12.2）。
        /// 负例：把第 7 步改回 `card.AddCounter(...)`（直改字典）⇒ 本例红在"应广播 1 次"。
        /// </summary>
        public void TestAdvance_推进标志放置广播OnMarkerPlaced()
        {
            var game = NewGame();
            game.TurnManager.PriorityPlayerId = 1;
            game.PlayerManager.GrantTemporaryMana(1, 5);

            var bus = new RecordingBus();
            game.CardManager.SetTriggerEmitPoints(new TriggerEmitPoints(bus.Bus));

            var plan = PlanOnCouncil(game, "PLAN_BROADCAST", canAdvance: true, playerId: 1);
            Assert.AreEqual(0, bus.Count(GameEvent.OnMarkerPlaced), "用例前提：推进前没有标志放置事件");

            Assert.IsTrue(game.TurnManager.AdvancePlan(1, plan.UID, out string err), $"推进应成功（错误：{err}）");

            Assert.AreEqual(1, bus.Count(GameEvent.OnMarkerPlaced),
                "推进放标志必须广播 OnMarkerPlaced；直改 Counters 字典会让『达成推进N时』永远收不到");
            var ctx = bus.Last(GameEvent.OnMarkerPlaced);
            Assert.AreEqual("推进标志", ctx.ExtraString, "事件要带标志类型，触发侧才能按类型过滤");
            Assert.AreEqual(1, ctx.ExtraInt, "事件要带本次数量");
            Assert.AreEqual(1, ctx.TriggeringPlayerId, "事件要带推进者");
            Assert.IsTrue(ReferenceEquals(plan, ctx.SourceCard), "事件要带宿主卡（被推进的那张计划）");
            Assert.AreEqual(1, AdvanceMarks(plan), "广播之外标志本身仍要 +1");
        }

        // ==================== ③ 效果侧：「推进 2」≡ 放两个推进标志 ====================

        /// <summary>`OnMarkerPlaced` 里"推进标志"事件携带的数量之和（诊断/断言用）。</summary>
        private static int AdvanceMarksBroadcast(RecordingBus bus)
        {
            int sum = 0;
            foreach (var x in bus.Events)
                if (x.evt == GameEvent.OnMarkerPlaced && x.ctx.ExtraString == "推进标志") sum += x.ctx.ExtraInt;
            return sum;
        }

        /// <summary>
        /// 【用户 2026-11-28 口径】**效果侧推进**走专用动词 `ActionVerb.AdvancePlan`，
        /// 语义仍是"推进 2 ＝ 放两个推进标志"，但**必须**过卡面 `CanAdvance`。
        ///
        /// 本条**推翻** 2026-11-10 的旧口径（当时写"推进2≡放两个推进标志 ⇒ 用 `PlaceCounter` 表达、
        /// 效果推进不查 CanAdvance"）。用户 2026-11-28 三条新口径：
        ///   ① 目标**不限本方**（可推对手的计划）；② 推进**要求 `CanAdvance`**；③ 放标志**必须**触发
        ///   `OnMarkerPlaced`。`PlaceCounter{"推进标志"}` 在**原语层**仍然合法（它只是"放个标志"），
        ///   但"推进"这个动作必须走 `AdvancePlan`，否则会把不可推进的计划也推起来。
        ///
        /// 另外两条与标准行动 `TurnManager.AdvancePlan` 的区别（本动词不继承）：
        /// **不**收 1 点法力、**不**看行动阶段/行动权（行动窗口由 `EffectData.ActivateWindow` 管）。
        ///
        /// ⚠ 事件口径：**一条** `OnMarkerPlaced`、`ExtraInt=2`（不是两条各 1）。
        /// 这是 `CardManager.AddCounter` 的既有契约（`TriggerEmitPoints.OnMarkerPlaced` 注释：
        /// "ExtraInt = 本次数量"）。拆成逐条发射会改掉**已测原语**，且 `ValueExpr="事件数量"`
        /// 会从 2 变 1 ⇒ 「造成等量伤害」类卡全部算错。故断言写成"数量之和 == 2"。
        /// </summary>
        public void TestAdvanceEffect_放两个推进标志()
        {
            var game = NewGame();
            var plan = PlanOnCouncil(game, "PLAN_BY_EFFECT", canAdvance: true, playerId: 1);
            Assert.AreEqual(0, AdvanceMarks(plan), "用例前提：初始 0 个推进标志");
            Assert.IsTrue(plan.PlayerTemplate.CanAdvance, "用例前提：这张卡**可推进**（推进要求 CanAdvance）");

            var bus = new RecordingBus();
            game.CardManager.SetTriggerEmitPoints(new TriggerEmitPoints(bus.Bus));

            game.EffectEngine.ResolveEffect(new EffectData
            {
                EffectId = "TS_advance_2",
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.AdvancePlan,
                        Args = new Array<string> { "2", "目标" },
                    },
                },
            }, plan, plan);

            Assert.AreEqual(2, AdvanceMarks(plan), "「推进 2」＝放 2 个推进标志（不是只放 1 个、也不是置为 2）");
            Assert.AreEqual(2, AdvanceMarksBroadcast(bus),
                "两个推进标志必须都经 CardManager.AddCounter 广播出去；直改 Counters 字典 ⇒ 这里读 0");
            Assert.AreEqual("推进标志", bus.Last(GameEvent.OnMarkerPlaced).ExtraString, "事件必须带标志类型");
            Assert.IsTrue(ReferenceEquals(plan, bus.Last(GameEvent.OnMarkerPlaced).SourceCard),
                "事件必须带宿主卡（『达成推进N时』靠它 + 条件判定，缺了永远配不上）");
        }

        /// <summary>
        /// 【动态数量】`AdvancePlan` 的数量位可以吃 `$X`：
        /// `ValueExpr="计数:卡上标志:时间标志:目标"` ⇒ "推进数 ＝ 目标计划上已有的时间标志数"。
        /// 守的是"数量只能写死"的误判 —— 卡文里「推进 X」类必须写得出来。
        /// （`计数:卡上标志:推进标志:目标` 走的是同一条分支，这里用时间标志作**可区分**的来源，
        ///  否则"X 恰好等于放完之后的推进标志数"会让断言自我实现。）
        /// </summary>
        public void TestAdvanceEffect_数量可动态取值()
        {
            var game = NewGame();
            var plan = PlanOnCouncil(game, "PLAN_BY_X", canAdvance: true, playerId: 1);
            game.CardManager.AddCounter(plan, "时间标志", 3);

            game.EffectEngine.ResolveEffect(new EffectData
            {
                EffectId = "TS_advance_x",
                ValueExpr = "计数:卡上标志:时间标志:目标",
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.AdvancePlan,
                        Args = new Array<string> { "$X", "目标" },
                    },
                },
            }, plan, plan);

            Assert.AreEqual(3, AdvanceMarks(plan), "X 应取到目标计划上的 3 个时间标志 ⇒ 放 3 个推进标志");
        }

        // ==================== ③ 效果侧的三条门禁（用户 2026-11-28 口径） ====================

        /// <summary>
        /// 效果推进**必须**满足 `CanAdvance`（用户 2026-11-28 口径②）。
        /// 演退化方式：把 `AdvancePlan` 的 `CanAdvance` 门禁去掉 ⇒ 本例红在"不得留下推进标志"。
        /// </summary>
        public void TestAdvanceEffect_负例_不可推进不留标志()
        {
            var game = NewGame();
            var plan = PlanOnCouncil(game, "PLAN_EFFECT_NO", canAdvance: false, playerId: 1);

            var bus = new RecordingBus();
            game.CardManager.SetTriggerEmitPoints(new TriggerEmitPoints(bus.Bus));

            game.EffectEngine.ResolveEffect(new EffectData
            {
                EffectId = "TS_advance_no",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.AdvancePlan, Args = new Array<string> { "2", "目标" } },
                },
            }, plan, plan);

            Assert.AreEqual(0, AdvanceMarks(plan), "没有「可推进」⇒ 一个标志都不许放");
            Assert.AreEqual(0, bus.Count(GameEvent.OnMarkerPlaced), "被拒绝时也不该广播『标志已放置』");
        }

        /// <summary>
        /// 效果推进的目标必须是**已结附**的计划：手牌里的计划同样 `CanAdvance=true`，
        /// 但推进标志在手牌上没有意义（演退化：去掉 `AttachedZone` 门禁 ⇒ 本例红）。
        /// </summary>
        public void TestAdvanceEffect_负例_未结附不留标志()
        {
            var game = NewGame();
            var card = game.CardManager.CreateCardInstance(PlanProbe("PLAN_IN_HAND", true), 1);
            game.ZoneManager.MoveToHand(card, 1);
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "用例前提：这张计划在手牌");

            game.EffectEngine.ResolveEffect(new EffectData
            {
                EffectId = "TS_advance_hand",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.AdvancePlan, Args = new Array<string> { "2", "目标" } },
                },
            }, card, card);

            Assert.AreEqual(0, AdvanceMarks(card), "未结附的计划不能推进");
        }

        /// <summary>
        /// 【用户 2026-11-28 口径①】目标**不限本方**：效果推进可以作用于**对手**的计划
        /// （卡文写"本方"时只用来限制来源自身）。演退化：给 `AdvancePlan` 的目标加 `Friendly` ⇒ 本例红。
        /// </summary>
        public void TestAdvanceEffect_目标不限本方()
        {
            var game = NewGame();
            // 来源（玩家1）与目标（玩家2 的计划）**控制者不同**：若给推进加 `Friendly` 门禁，本例立即红。
            var src = game.CardManager.CreateCardInstance(PlanProbe("PLAN_SRC_P1", true), 1);
            var enemyPlan = PlanOnCouncil(game, "PLAN_ENEMY", canAdvance: true, playerId: 2);
            Assert.AreNotEqual(src.ControllerId, enemyPlan.ControllerId, "用例前提：来源与目标分属不同玩家");

            game.EffectEngine.ResolveEffect(new EffectData
            {
                EffectId = "TS_advance_enemy",
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.AdvancePlan, Args = new Array<string> { "2", "目标" } },
                },
            }, src, enemyPlan);

            Assert.AreEqual(2, AdvanceMarks(enemyPlan), "对手的计划同样能推进（目标不限本方）");
        }

        /// <summary>
        /// 【D18·WM077③ 真实卡】「行动，横置：目标计划推进2」——用**卡面数据**驱动，不是手搓效果：
        /// ① 目标声明是"结附于秘社的计划"且**不带** `Friendly`（不限本方）；
        /// ② 结算后对方计划 +2 推进标志，并广播一条 `OnMarkerPlaced`（数量 2）；
        /// ③ 不可推进的计划 ⇒ 一个标志都不留。
        /// </summary>
        [Scenario("SCN-WM077-ADVANCE-TARGET-PLAN")]
        public void TestWM077_横置推进目标计划()
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(
                "res://Cards/Data/PlayerCards/WM/WM077_zhinangtuan.tres");
            Assert.IsNotNull(tmpl, "WM077 的 .tres 应可加载");
            CardEffectFactory.EnsureEffects(tmpl);

            EffectData adv = null;
            foreach (var e in tmpl.EffectDataList)
                if (e?.EffectId == "WM077_3_TapAdvanceTargetPlan") adv = e;
            Assert.IsNotNull(adv, "WM077-3 推进段必须存在");
            Assert.AreEqual(EffectTiming.CharacterActivated, adv.Timing, "「行动」⇒ 激活能力");
            Assert.AreEqual("横置本角色", adv.ActivateCondition, "代价＝横置自身");
            Assert.AreEqual(TargetKind.Attachment, adv.Target?.Kind, "「目标计划」＝附属");
            Assert.IsTrue(adv.Target.Restrictions.Contains(TargetRestriction.StaticSubCategory), "限定「计划」子类别");
            Assert.IsTrue(adv.Target.Restrictions.Contains(TargetRestriction.HostIsCouncil), "必须是结附于秘社的计划");
            Assert.IsFalse(adv.Target.Restrictions.Contains(TargetRestriction.Friendly),
                "用户口径：目标**不限本方**（可推对手的计划）");
            Assert.AreEqual(ActionVerb.AdvancePlan, adv.Actions[0].Verb, "推进＝AdvancePlan（不是 PlaceCounter）");
            Assert.AreEqual("2", adv.Actions[0].Args[0], "推进 2");

            var game = NewGame();
            var source = game.CardManager.CreateCardInstance(tmpl, 1);
            game.ZoneManager.MoveToArea(source, game.AreaManager.GetOrderedAreaUids()[0], 1);

            var enemyPlan = PlanOnCouncil(game, "WM_PLAN_ENEMY", canAdvance: true, playerId: 2);
            var bus = new RecordingBus();
            game.CardManager.SetTriggerEmitPoints(new TriggerEmitPoints(bus.Bus));

            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, adv, enemyPlan));
            Assert.IsTrue(source.IsTapped, "推进结算前已横置支付");
            Assert.AreEqual(0, AdvanceMarks(enemyPlan), "响应期间尚未推进");
            JzWmFixture.Settle(game);
            Assert.AreEqual(2, AdvanceMarks(enemyPlan), "对方计划推进 2 ⇒ 两个推进标志");
            Assert.AreEqual(2, AdvanceMarksBroadcast(bus), "推进必须广播 OnMarkerPlaced（数量 2）");

            var stuck = PlanOnCouncil(game, "WM_PLAN_STUCK", canAdvance: false, playerId: 2);
            source.SetTapped(false);
            game.TurnManager.PriorityPlayerId = 1;
            Assert.IsFalse(game.PlayerActionService.ActivateAbility(source, adv, source), "角色不是计划");
            Assert.IsFalse(source.IsTapped, "非法目标不能收费");
            Assert.IsTrue(game.PlayerActionService.ActivateAbility(source, adv, stuck));
            JzWmFixture.Settle(game);
            Assert.AreEqual(0, AdvanceMarks(stuck), "不可推进的计划：一个标志都不留");
        }

        // ==================== ② 负例：四条门禁 ====================

        /// <summary>没有「可推进」的卡 ⇒ 拒绝（写错成"任何秘社附属都能推"，玩家会推别人的普通计划）。</summary>
        public void TestAdvance_负例_不可推进的卡拒绝()
        {
            var game = NewGame();
            game.TurnManager.PriorityPlayerId = 1;
            game.PlayerManager.GrantTemporaryMana(1, 5);

            var plan = PlanOnCouncil(game, "PLAN_NO", canAdvance: false, playerId: 1);

            Assert.IsFalse(game.TurnManager.AdvancePlan(1, plan.UID, out string err), "不可推进的卡必须被拒绝");
            Assert.IsFalse(string.IsNullOrEmpty(err), "拒绝时必须给出原因（UI 要显示）");
            Assert.AreEqual(0, AdvanceMarks(plan), "被拒绝时不得留下推进标志");
        }

        /// <summary>卡还在手上（没结附到秘社）⇒ 拒绝。</summary>
        public void TestAdvance_负例_未结附秘社拒绝()
        {
            var game = NewGame();
            game.TurnManager.PriorityPlayerId = 1;
            game.PlayerManager.GrantTemporaryMana(1, 5);

            var card = game.CardManager.CreateCardInstance(PlanProbe("PLAN_HAND", true), 1);
            // `CreateCardInstance` 默认把卡放进**牌库**，要显式移到手牌
            game.ZoneManager.MoveToHand(card, 1);
            Assert.AreEqual(CardZone.Hand, card.CurrentZone, "用例前提：这张卡在手牌");

            Assert.IsFalse(game.TurnManager.AdvancePlan(1, card.UID, out _), "手牌里的计划不能推进");
            Assert.AreEqual(0, AdvanceMarks(card), "手牌里的卡不该涨标志");
        }

        /// <summary>
        /// 费用不足 ⇒ 拒绝**且不落标志**。
        /// 这一条守的是"先付费后放标志"的顺序：反过来的话，没钱也能涨进度，
        /// 而 `SpendMana` 失败只返回 false、不抛异常 ⇒ 静默变成"免费推进"。
        /// </summary>
        public void TestAdvance_负例_费用不足时不放标志()
        {
            var game = NewGame();
            game.TurnManager.PriorityPlayerId = 1;
            // 清空所有可用费用（临时费用清空 + 资产区未必有可横置的牌）
            game.PlayerManager.ClearAllTemporaryMana();
            Assert.AreEqual(0, game.PlayerManager.GetAvailableMana(1), "用例前提：玩家1 没有可用费用");

            var plan = PlanOnCouncil(game, "PLAN_POOR", canAdvance: true, playerId: 1);

            Assert.IsFalse(game.TurnManager.AdvancePlan(1, plan.UID, out string err), "费用不足必须被拒绝");
            Assert.IsFalse(string.IsNullOrEmpty(err), "拒绝时必须给出原因");
            Assert.AreEqual(0, AdvanceMarks(plan), "费用不足时**不得**留下推进标志");
        }

        /// <summary>没有行动权 ⇒ 拒绝（对手不能替你推进）。</summary>
        public void TestAdvance_负例_没有行动权拒绝()
        {
            var game = NewGame();
            game.TurnManager.PriorityPlayerId = 2;   // 行动权在对手
            game.PlayerManager.GrantTemporaryMana(1, 5);

            var plan = PlanOnCouncil(game, "PLAN_WAIT", canAdvance: true, playerId: 1);

            Assert.IsFalse(game.TurnManager.AdvancePlan(1, plan.UID, out string err), "没有行动权时不能推进");
            Assert.IsFalse(string.IsNullOrEmpty(err), "拒绝时必须给出原因");
            Assert.AreEqual(0, AdvanceMarks(plan), "被拒绝时不得留下推进标志");
        }

        public void TestAdvance_响应优先权不能付费推进()
        {
            var game = NewGame();
            var turn = game.TurnManager;
            turn.FirstPlayerId = 1;
            turn.EnterPhase(TurnManager.TurnPhase.ActionFirst);
            turn.Pass(1);
            var plan = PlanOnCouncil(game, "PLAN_RESPONSE", canAdvance: true, playerId: 2);
            game.PlayerManager.GrantTemporaryMana(2, 3);

            Assert.IsFalse(game.PlayerActionService.TryAdvancePlan(2, plan.UID, out _));
            Assert.AreEqual(0, AdvanceMarks(plan));
            Assert.AreEqual(3, game.PlayerManager.GetTemporaryMana(2));
            turn.Pass(2);
            game.PlayerManager.GrantTemporaryMana(2, 3);
            Assert.IsTrue(game.PlayerActionService.TryAdvancePlan(2, plan.UID, out var reason), reason);
            Assert.AreEqual(1, AdvanceMarks(plan));
        }

        // ==================== ③ 生产入口：意图链路与座位投影（2026-11-30） ====================

        /// <summary>
        /// 【WM010·2026-11-30】**意图链路端到端**：客户端上行 `AdvancePlan` → 服务端付费 + 放标志。
        ///
        /// 这条守的是"推进可达"本身：此前 UI 与网络意图都没接到 `AdvancePlan`，玩家双击附属毫无反应
        /// （上报缺陷原文："WM010 双击附属牌无法推进"）。同时验证**拒绝必须回传原因**
        /// （`IntentResult.Error` → 客户端提示窗），否则又是"点了没反馈"。
        /// </summary>
        public void TestAdvance_意图链路端到端()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            tm.PriorityPlayerId = 1;
            game.PlayerManager.GrantTemporaryMana(1, 2);
            var plan = PlanOnCouncil(game, "PLAN_INTENT", canAdvance: true, playerId: 1);

            var router = new Script.Net.Godot.GodotIntentRouter(game.PlayerActionService, game.CardManager, null);
            var hub = new IntentHub(router);

            int stackBefore = tm.StackManagerRef?.Entries.Count ?? 0;
            int manaBefore = game.PlayerManager.GetAvailableMana(1);

            var ok = IntentSerializer.DeserializeResult(hub.HandleIntent("s1", 1,
                IntentSerializer.SerializeIntent(PlayerIntent.Create(1, PlayerIntent.Kind.AdvancePlan, plan.UID))));
            Assert.IsTrue(ok.Success, $"AdvancePlan 意图应被接受（Error={ok.Error}）");
            Assert.AreEqual(1, AdvanceMarks(plan), "推进一次 ⇒ 立即到账 1 枚推进标志（不等结算）");
            Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1), "已支付 1 点费用");
            Assert.AreEqual(stackBefore, tm.StackManagerRef?.Entries.Count ?? 0,
                "推进不入堆叠（标准行动能力，不可被响应）");

            // 反例：另一个座位代推 ⇒ 无行动权，拒绝且不得留下标志；原因必须回传
            var bad = IntentSerializer.DeserializeResult(hub.HandleIntent("s2", 2,
                IntentSerializer.SerializeIntent(PlayerIntent.Create(2, PlayerIntent.Kind.AdvancePlan, plan.UID))));
            Assert.IsFalse(bad.Success, "非行动权玩家不能推进");
            Assert.IsTrue(!string.IsNullOrEmpty(bad.Error), "失败原因必须经 IntentResult.Error 回传");
            Assert.AreEqual(1, AdvanceMarks(plan), "被拒绝时不得留下任何标志");

            // 反例：越权声明（座位 1 的会话声明 PlayerId=2）必须被 IntentHub 身份校验拦掉
            var forged = IntentSerializer.DeserializeResult(hub.HandleIntent("s1", 1,
                IntentSerializer.SerializeIntent(PlayerIntent.Create(2, PlayerIntent.Kind.AdvancePlan, plan.UID))));
            Assert.IsFalse(forged.Success, "声明他人座位必须被拒");
            Assert.AreEqual(1, AdvanceMarks(plan), "越权被拒后不得留下标志");
        }

        /// <summary>
        /// 【WM010·2026-11-30】**座位投影**：`GameViewSnap.AdvancePlanUids` 必须与
        /// `TurnManager.CanAdvancePlan` 同解（阶段/行动权/原子锁/归属秘社/费用），客户端据此点亮入口。
        /// </summary>
        public void TestAdvance_座位投影只给有资格的一方()
        {
            var game = NewGame();
            var tm = game.TurnManager;
            tm.PriorityPlayerId = 1;
            game.PlayerManager.GrantTemporaryMana(1, 1);

            var mine = PlanOnCouncil(game, "PLAN_PROJ_MINE", canAdvance: true, playerId: 1);
            var enemy = PlanOnCouncil(game, "PLAN_PROJ_ENEMY", canAdvance: true, playerId: 2);
            var noAdvance = PlanOnCouncil(game, "PLAN_PROJ_NOADV", canAdvance: false, playerId: 1);

            var v1 = game.BuildSnapshotFor(1);
            Assert.IsNotNull(v1?.View, "应有合法性投影（服务端算好）");
            Assert.IsTrue(v1.View.AdvancePlanUids.Contains(mine.UID), "本方+有行动权+有费用+可推进 ⇒ 应亮");
            Assert.IsFalse(v1.View.AdvancePlanUids.Contains(enemy.UID), "对手的计划不可推进（不得亮）");
            Assert.IsFalse(v1.View.AdvancePlanUids.Contains(noAdvance.UID), "未声明「可推进」的计划不得亮");

            // 费用耗尽 ⇒ 同一张卡不再亮（判据含费用，客户端不用自己算）
            Assert.IsTrue(game.PlayerManager.SpendMana(1, 1), "用例前提：花掉仅有的 1 点费用");
            var v1b = game.BuildSnapshotFor(1);
            Assert.IsFalse(v1b.View.AdvancePlanUids.Contains(mine.UID), "费用不足时不得亮");

            // 行动权切到对手 ⇒ 双方视角都只认"当前行动权那一方"的计划
            //
            // 【2026-12-03·S02】切行动权必须**连步骤一起切**：`ActionSecond` 属于后手，
            // 光改 `PriorityPlayerId` 会造出"优先权在后手、阶段却还在先手步骤"的不存在状态。
            // 那种组合下新门禁（步骤归属）会（正确地）拒绝推进，旧断言就红了。
            game.PlayerManager.GrantTemporaryMana(2, 1);
            tm.FirstPlayerId = 1;
            tm.EnterPhase(TurnManager.TurnPhase.ActionSecond);
            // `EnterPhase` 会清空双方临时费用（每次阶段流转都清）⇒ 费用必须在它之后补
            game.PlayerManager.GrantTemporaryMana(2, 1);
            tm.PriorityPlayerId = 2;
            var v1c = game.BuildSnapshotFor(1);
            var v2c = game.BuildSnapshotFor(2);
            Assert.IsFalse(v1c.View.AdvancePlanUids.Contains(mine.UID), "没有行动权时本方计划不得亮");
            Assert.IsTrue(v2c.View.AdvancePlanUids.Contains(enemy.UID),
                "行动权在对手 ⇒ 对手视角的自己的计划应亮（同一个判据、逐座位生成）");

            // 原子操作进行中 ⇒ 一律不亮（快照在锁内生成时玩家本就不该动）
            tm.BeginAtomicSection();
            try
            {
                var v2d = game.BuildSnapshotFor(2);
                Assert.IsFalse(v2d.View.AdvancePlanUids.Contains(enemy.UID), "原子操作进行中不得亮");
            }
            finally { tm.EndAtomicSection(); }
        }
    }
}
