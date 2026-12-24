using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【NP40·2026-11-17】"读出**本次放置的标志名**"＋"复制出的那个标志不再触发它自己"。
    ///
    /// 消费者：`CQ023 断钢剑` ④「强制触发：每当在受此结附的角色上放置一个指示物标志时，
    /// 额外放置一个**相同类别**的指示物标志。」FAQ 另有「不会被其自身的强制触发能力触发」。
    ///
    /// 立项原因是**语义**而不是"功能没写"：`CopyCounter` 的旧写法（`Args[1]` 留空）
    /// 取的是"宿主身上**现存**的唯一类别" —— 单类别时看着完全正确，宿主一旦同时有
    /// 「时间标志 + 锁定标志」就判多类别、整条 **fail-loud 不执行**（静默失效）。
    /// 卡文要的是**事件里那一个**，两者不能互相顶替。
    ///
    /// 链路：`TriggerEmitPoints.OnMarkerPlaced`（`ExtraString` 装标志名、`SuppressEffectKey` 装自触发屏蔽键）
    /// → `TriggerRegistry.HandleEvent` 收口处统一盖章成 `StackEffectInstance.EventMarker` ＋ 按键剔除
    /// → `TurnManager.PushTriggerToStack` 写 `StackEntry.EventMarker`
    /// → `ResolveStackTop` 下发 `EffectEngine.TriggerContextMarker`
    /// → `CopyCounter` 的 `"$本次标志"` 读取。
    /// </summary>
    public class Np40MarkerCopyTests : TestRunner
    {
        private const string CqDir = "res://Cards/Data/PlayerCards/CQ/";

        private static PlayerCardData Load(string uid)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = Godot.ResourceLoader.Load<PlayerCardData>(CqDir + uid + ".tres");
            if (tmpl != null) CardEffectFactory.EnsureEffects(tmpl);
            return tmpl;
        }

        private static EffectData Find(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static GameInitializer NewGame(int areas = 2)
        {
            var game = new GameInitializer { DebugSeed = 20261117 };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(areas);
            return game;
        }

        private static PlayerCardData Probe(string uid, int defense = 5)
        {
            var t = new PlayerCardData
            {
                UID = uid, CardName = "探针_" + uid, Cost = 1,
                CategoryFlag = CardCategory.Character, Defense = defense, Strength = 0,
            };
            t._effectsInjected = true;
            return t;
        }

        private static int Count(CardInstance card, string marker)
            => card.Counters.TryGetValue(marker, out var v) ? v : 0;

        /// <summary>宿主＋断钢剑：**先把「时间标志」放好再结附**，否则放置会先撞上 ④ 把用例的初始态搞乱。</summary>
        private static (CardInstance Host, CardInstance Sword) SetupHostWithSword(GameInitializer game)
        {
            var host = game.CardManager.CreateCardInstance(Probe("T_np40_host"), 1);
            game.ZoneManager.MoveToArea(host, game.AreaManager.GetOrderedAreaUids()[0], 1);
            game.CardManager.AddCounter(host, "时间标志", 1);        // 宿主先有**另一种**标志

            var sword = game.CardManager.CreateCardInstance(Load("CQ023_duangangjian"), 1);
            game.ZoneManager.MoveToAttachedZone(sword, host.ZoneDetailId ?? "", 1);
            sword.AttachedTo = host;                                  // 结附关系（`结附宿主` 判据）
            Assert.AreEqual(CardZone.AttachedZone, sword.CurrentZone, "断钢剑应停在附属区");
            Assert.AreEqual(1, Count(host, "时间标志"), "前置：宿主身上已有 1 个时间标志（**不是**本次那个）");
            return (host, sword);
        }

        // ==================== ① 形态 ====================

        /// <summary>CQ023④ 的触发形态：`OnMarkerPlaced` ＋ `EventCardIsAttachHost` ＋ 强制 ＋
        /// `CopyCounter{结附宿主, $本次标志, $X}`，数量取自放置事件。</summary>
        [Scenario("SCN-CQ023-COPY-MARKER")]
        public void TestNp40_CQ023触发形态()
        {
            var tmpl = Load("CQ023_duangangjian");
            var e = Find(tmpl, "CQ023_3_CopyMarkerOnHost");
            Assert.IsNotNull(e, "CQ023 应有『额外放置一个相同类别的指示物标志』");

            Assert.AreEqual(EffectTiming.OnMarkerPlaced, e.Timing, "时机＝标志放置");
            Assert.IsTrue(e.Forced, "卡文「强制触发」，无『你可以』⇒ 必须 Forced");
            Assert.IsTrue(e.EventCardIsAttachHost, "★限定『在**受此结附的角色**上』——事件宾语必须是本卡的结附宿主");
            Assert.AreEqual(ZoneScope.AttachTarget, e.Scope, "本卡是结附在角色上的附属");
            Assert.AreEqual(TargetKind.None, e.Target?.Kind, "不需要玩家选目标（宿主就是结附宿主）");

            Assert.AreEqual(1, e.Actions.Count, "一条动作");
            var a = e.Actions[0];
            Assert.AreEqual(ActionVerb.CopyCounter, a.Verb, "动作＝复制标志");
            Assert.AreEqual(3, a.Args.Count, "三个参数位");
            Assert.AreEqual("结附宿主", a.Args[0], "★对象＝结附的角色（写『目标』会在 target 为空时落到附属自己身上）");
            Assert.AreEqual("$本次标志", a.Args[1], "★类别取自**事件**，不是宿主现存的那一种");
            Assert.AreEqual("事件数量", e.ValueExpr, "本次数量是事件记录的实际放置数量");
            Assert.AreEqual("$X", a.Args[2], "同批每枚各额外放置一枚");
        }

        // ==================== ② 行为：按事件里的类别复制 ====================

        /// <summary>判别力：宿主身上已有「时间标志 1」，本次事件放的是「锁定标志」⇒ 复制出来的必须是
        /// **锁定标志**（1→2），时间标志保持 1。
        /// 若改回"空串＝取现存唯一类别"：宿主有两种标志 ⇒ 判多类别、整条不执行（两个数都不变）；
        /// 若取错了类别（复制时间标志）⇒ 时间标志变 2。两条断言分别钉住这两种错法。</summary>
        public void TestNp40_按事件标志名复制()
        {
            var game = NewGame();
            var (host, sword) = SetupHostWithSword(game);
            game.CardManager.AddCounter(host, "锁定标志", 1);
            Assert.AreEqual(1, Count(host, "锁定标志"), "前置：本次放的是锁定标志");

            // 换掉事件的出口：既能观察"复制时到底往事件里塞了什么屏蔽键"，
            // 也顺手断开真注册表（否则复制出的标志会在本用例里再触发一次，结果依赖网关行为）。
            var bus = new RecordingBus();
            game.CardManager.SetTriggerEmitPoints(new TriggerEmitPoints(bus.Bus));

            // 模拟"由标志放置触发进入结算"：TurnManager 在解栈前会把它从 StackEntry.EventMarker 下发
            game.EffectEngine.TriggerContextMarker = "锁定标志";
            game.EffectEngine.ResolveEffect(Find(sword.PlayerTemplate, "CQ023_3_CopyMarkerOnHost"),
                sword, null, "", -1, -1, eventAmount: 1);

            Assert.AreEqual(2, Count(host, "锁定标志"), "★额外放置的是**锁定标志**（1→2）");
            Assert.AreEqual(1, Count(host, "时间标志"), "★时间标志不受影响（证明类别来自事件，不是「现存唯一类别」）");

            var ctx = bus.Last(GameEvent.OnMarkerPlaced);
            Assert.IsNotNull(ctx, "复制动作应真的放了一个标志（否则上面两条断言是别的原因造成的）");
            Assert.AreEqual("锁定标志", ctx.ExtraString, "复制出来的仍是锁定标志");
            Assert.AreEqual($"{sword.UID}#CQ023_3_CopyMarkerOnHost", ctx.SuppressEffectKey,
                "★复制时必须带上「卡#效果」屏蔽键 —— 否则复制出的标志会再把这一条触发起来（FAQ 明写不可以）");
        }

        // ==================== ③ 反例：取不到就走 fail-closed ====================

        /// <summary>`$本次标志` 取不到（非标志事件触发的结算）⇒ **动作无效**，且**绝不**回落到
        /// "宿主现存的唯一类别"——回落会把「时间标志」复制成 2，看着"有反应"其实错得最隐蔽。</summary>
        public void TestNp40_取不到本次标志则不动作()
        {
            var game = NewGame();
            var (host, sword) = SetupHostWithSword(game);
            game.CardManager.AddCounter(host, "锁定标志", 1);

            game.EffectEngine.TriggerContextMarker = "";   // 非标志事件 ⇒ 空
            game.EffectEngine.ResolveEffect(Find(sword.PlayerTemplate, "CQ023_3_CopyMarkerOnHost"),
                sword, null, "", -1, -1, eventAmount: 1);

            Assert.AreEqual(1, Count(host, "锁定标志"), "取不到本次标志 ⇒ 不放置");
            Assert.AreEqual(1, Count(host, "时间标志"), "★也不许回落到「时间标志」再放一个");
        }

        [Scenario("SCN-CQ023-COPY-EACH-MARKER-IN-BATCH")]
        public void TestCQ023_批放两枚时额外放置两枚()
        {
            var game = NewGame();
            var (host, sword) = SetupHostWithSword(game);
            var gateway = TestGateway.Install(game);

            game.CardManager.AddCounter(host, "锁定标志", 2);
            Assert.AreEqual(2, Count(host, "锁定标志"));
            Assert.AreEqual(1, game.StackManager.Entries.Count, "同批放置触发一次");
            Assert.AreEqual(sword.UID, game.StackManager.Top?.SourceCardUid);
            Assert.AreEqual(2, game.StackManager.Top?.EventAmount);
            JzWmFixture.Settle(game);

            Assert.AreEqual(4, Count(host, "锁定标志"), "同一次放两枚时，断钢剑补两枚");
            Assert.AreEqual(1, Count(host, "时间标志"), "额外放置的标志与本次事件类别相同");
            Assert.AreEqual(1, gateway.CountOf(Script.Net.ChoiceRequest.Kind.SelectTriggerOrder),
                "断钢剑自己额外放下的两枚不会再次触发它");
        }

        // ==================== ④ 自触发屏蔽键必须真的下发 ====================

        private sealed class RecordingBus
        {
            public readonly List<(GameEvent Evt, TriggerContext Ctx)> Events = new List<(GameEvent, TriggerContext)>();
            public GameEventBus Bus { get; }
            public RecordingBus()
            {
                Bus = new GameEventBus();
                Bus.SetDispatch((e, c) => Events.Add((e, c)));
            }
            public TriggerContext Last(GameEvent e)
            {
                for (int i = Events.Count - 1; i >= 0; i--) if (Events[i].Evt == e) return Events[i].Ctx;
                return null;
            }
        }

        /// <summary>`CardManager.AddCounter` 的可选第 4 参必须**原样**带到 `TriggerContext.SuppressEffectKey`；
        /// 不传时为 null（＝旧行为逐字不变）。这是"复制出的标志不再触发它自己"的唯一入口。</summary>
        public void TestNp40_屏蔽键透传到事件上下文()
        {
            var bus = new RecordingBus();
            var emit = new TriggerEmitPoints(bus.Bus);
            var cm = OwnFixture(new CardManager());
            cm._Ready();
            cm.SetTriggerEmitPoints(emit);

            var host = cm.CreateCardInstance(Probe("T_np40_emit"), 1);

            cm.AddCounter(host, "锁定标志", 1);
            Assert.IsNull(bus.Last(GameEvent.OnMarkerPlaced)?.SuppressEffectKey,
                "不传屏蔽键 ⇒ null（既有调用点行为不变）");

            cm.AddCounter(host, "锁定标志", 1, "CARD1#EFF1");
            Assert.AreEqual("CARD1#EFF1", bus.Last(GameEvent.OnMarkerPlaced)?.SuppressEffectKey,
                "★传了就必须原样带进事件上下文（否则 `TriggerRegistry` 无从剔除自触发）");
        }
        // ==================== ⑤ 收集侧：盖章标志名 ＋ 剔除自触发 ====================

        /// <summary>★本用例是"防自指"的**唯一有效覆盖**。
        ///
        /// 只靠 `ResolveEffect` 直调是测不出防自指的：那条路径根本不走收集器（不会自己再触发一次），
        /// 所以把 `suppressKey` 摘掉也不会有任何用例转红（已实测确认）。要真的验到，必须让
        /// `TriggerRegistry.HandleEvent` 跑一遍收集：给它一个只含断钢剑的实例表 ＋ 一个只记账的
        /// `RunTriggerPhase`，然后看收集出几条。
        ///
        /// 三件事一起钉：
        ///  ① 标志名被盖章到 `StackEffectInstance.EventMarker`（下一环 `CopyCounter` 才有得读）；
        ///  ② `SuppressEffectKey` 命中"这一条"时收集结果为空（FAQ：不被自身触发）；
        ///  ③ 键里**卡或效果任一不符**时照常收集（证明屏蔽是精确的，没有顺手把别人一起挡掉）。
        /// </summary>
        public void TestNp40_收集侧盖章并按屏蔽键剔除()
        {
            var game = NewGame();
            var (host, sword) = SetupHostWithSword(game);

            var bus = new RecordingBus();
            var reg = new TriggerRegistry(bus.Bus)
            {
                EffectEngineRef = game.EffectEngine,
                GetAllInstances = () => new List<CardInstance> { sword },
            };

            var collected = new List<StackEffectInstance>();
            reg.RunTriggerPhase = list => { if (list != null) collected.AddRange(list); };

            TriggerContext Ctx(string suppress) => new TriggerContext
            {
                SourceCard = host,
                ContextCard = host,
                TargetAreaId = host.ZoneDetailId ?? "",
                TriggeringPlayerId = 1,
                ExtraString = "锁定标志",
                ExtraInt = 1,
                SuppressEffectKey = suppress,
            };

            // ① 不屏蔽 ⇒ 收得到，且标志名已盖章
            reg.HandleEvent(GameEvent.OnMarkerPlaced, Ctx(null));
            Assert.AreEqual(1, collected.Count, "不屏蔽时应收集到 1 条（断钢剑④）");
            Assert.AreEqual("锁定标志", collected[0].EventMarker,
                "★标志名必须盖章到条目上（否则 `$本次标志` 取不到，CQ023 在多标志宿主上会静默失效）");

            // ② 屏蔽**这一条** ⇒ 收不到
            collected.Clear();
            reg.HandleEvent(GameEvent.OnMarkerPlaced, Ctx($"{sword.UID}#CQ023_3_CopyMarkerOnHost"));
            Assert.AreEqual(0, collected.Count, "★FAQ：本条不被**自己复制出的那个标志**再次触发");

            // ③ 键只差在效果名 ⇒ 照常收集（屏蔽必须精确，不能顺手挡掉别的）
            collected.Clear();
            reg.HandleEvent(GameEvent.OnMarkerPlaced, Ctx($"{sword.UID}#别的效果"));
            Assert.AreEqual(1, collected.Count, "★屏蔽键必须精确到「卡#效果」，写错效果名不应误伤");
        }
    }
}
