using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-07·S7】堆叠面板条目**差异**淡入。
    ///
    /// 旧实现（2026-11-04·M3）：
    ///   · 条数一变 ⇒ **所有**旧条目搬出去淡出 + **所有**新条目淡入 ⇒ 一次推进整个面板闪一下；
    ///   · 条数不变但内容被替换 ⇒ `animateStack=false` ⇒ **完全不播**，读作"上一条悄悄变成下一条"。
    ///
    /// 新实现：按**签名多重集**逐条比对（`ArenaOl.StackEntrySignature`）——
    ///   沿用条目连 `Modulate` 都不动；只有新增那条淡入、只有消失那条淡出。
    ///
    /// 列表内淡入只改透明度，退场搬到飞行层后才允许效果条目放大。
    /// 【S7b】退场单独一档（`StackRetire`，0.28s + 18px 上浮）：0.14s 的纯透明度真机读作"条目忽然没了"。
    /// </summary>
    public class StackEntryDiffTests : TestRunner
    {
        public void Test堆叠卡居中跟随条目尺寸且不拉回已移出的卡()
        {
            var row = GD.Load<PackedScene>("res://Scenes/UI/StackEntryUI.tscn").Instantiate<StackEntryUI>();
            var host = new Control();
            try
            {
                GameManager.Instance.AddChild(host);
                host.AddChild(row);
                var card = GD.Load<PackedScene>("res://Scenes/UI/CardUI.tscn").Instantiate<CardUI>();
                row.AttachCard(card);
                row.Size += new Vector2(40, 20);
                row.Position += new Vector2(10, 15);
                Assert.IsTrue((card.GlobalPosition + card.Size / 2).IsEqualApprox(row.GetGlobalCenter()));
                card.Reparent(host);
                card.Position = new Vector2(20, 10);
                row.Size += new Vector2(40, 20);
                Assert.IsTrue(card.Position == new Vector2(20, 10));
            }
            finally { host.Free(); }
        }

        public void Test客户端堆叠仅复用显示与目标一致的条目()
        {
            using var stub = new StackStub();
            var stack = stub.Stack;
            var a = new StackEntrySnap { OwnerId = 1, EffectText = "先入栈" };
            var b = new StackEntrySnap { OwnerId = 2, Targets = { new StackTargetSnap { CardUid = "t" } } };
            var list = new List<StackEntrySnap> { a, b };
            stack.ApplyClientSnapshot(list);
            var first = stack.Entries[0];
            var second = stack.Entries[1];
            stack.ApplyClientSnapshot(list);
            Assert.IsTrue(ReferenceEquals(first, stack.Entries[0]) && ReferenceEquals(second, stack.Entries[1]));
            b.Targets[0].CardUid = "changed";
            stack.ApplyClientSnapshot(list);
            Assert.IsTrue(ReferenceEquals(first, stack.Entries[0]) && !ReferenceEquals(second, stack.Entries[1]));
            Assert.AreEqual("t", second.Targets[0].CardUid);
            Assert.AreEqual("changed", stack.Entries[1].Targets[0].CardUid);
            b.Resolving = true;
            stack.ApplyClientSnapshot(list);
            var resolving = stack.Resolving;
            stack.ApplyClientSnapshot(list);
            Assert.AreEqual(1, stack.Entries.Count);
            Assert.IsTrue(resolving != null && ReferenceEquals(resolving, stack.Resolving));
            stack.ApplySnapshot(list);
            Assert.IsFalse(ReferenceEquals(first, stack.Entries[0]) || ReferenceEquals(resolving, stack.Resolving));
            stack.ApplyClientSnapshot(null);
            Assert.IsTrue(stack.Entries.Count == 0 && stack.Resolving == null);
        }

        private const string ArenaScenePath = "res://Scenes/Net/ArenaOl.tscn";

        /// <summary>只供给堆叠投影的桩客户端：其余投影一律 null（本套件不碰它们）。</summary>
        private sealed class StackStub : IMatchClientView, IDisposable
        {
            public readonly global::StackManager Stack = new global::StackManager();
            public List<StackEntrySnap> Snaps = new List<StackEntrySnap>();

            public int LocalSeat => 1;
            public global::ZoneManager ClientZoneManager => null;
            public global::CardManager ClientCardManager => null;
            public global::PlayerManager ClientPlayerManager => null;
            public global::TurnManager ClientTurnManager => null;
            public global::StackManager ClientStackManager => Stack;
            public global::WorldDeckManager ClientWorldDeckManager => null;
            public global::AreaManager ClientAreaManager => null;
            public global::DeckManager ClientDeckManager => null;

            public IReadOnlyList<CostModSnap> ClientCostMods => Array.Empty<CostModSnap>();
            public IReadOnlyList<StackEntrySnap> ClientStackSnapshot => Snaps;
            public IReadOnlyList<Script.Game.Entities.CardInstance> ClientInvestigationCards
                => Array.Empty<Script.Game.Entities.CardInstance>();
            public GameSnapshot LastSnapshot => null;

            public event Action<GameSnapshot> OnClientSnapshot { add { } remove { } }
            public event Action<ChoiceRequest> OnClientChoiceRequest { add { } remove { } }
            public event Action<ChoiceAck> OnClientChoiceAck { add { } remove { } }
            public event Action<IntentResult> OnClientIntentRejected { add { } remove { } }

            public string SendIntentAs(int seat, PlayerIntent.Kind kind, params string[] args) => null;
            public void SendChoiceResult(ChoiceResult result) { }
            public void ReplayHeldChoiceRequest() { }
            public void Dispose() => Stack.Free();
        }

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

        /// <summary>直接注入客户端视图：走 `AttachMatchClient` 会连带切视角、补帧，干扰本套件判据。</summary>
        private static void InjectClient(ArenaOl arena, StackStub stub)
        {
            var f = typeof(ArenaOl).GetField("_matchClient",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(f, "ArenaOl 必须有 _matchClient（快照/堆叠投影的来源）");
            f.SetValue(arena, stub);
        }

        private static void CallRefreshStack(ArenaOl arena)
        {
            var mi = typeof(ArenaOl).GetMethod("RefreshStackUI",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(mi, "ArenaOl 必须有 RefreshStackUI");
            mi.Invoke(arena, null);
        }

        private static Control Container(ArenaOl arena)
        {
            var c = arena.GetNodeOrNull<Control>("StackPanel/StackScroll/StackContainer");
            Assert.IsNotNull(c, "战场必须有 StackContainer");
            return c;
        }

        private static List<StackEntryUI> Entries(Control container)
        {
            var list = new List<StackEntryUI>();
            foreach (Node child in container.GetChildren())
                if (child is StackEntryUI e) list.Add(e);
            return list;
        }

        /// <summary>过渡台账（`_uiFades`）：比"看透明度"更直接 —— 能分别数出"播了几条"。</summary>
        private static System.Collections.IList Fades(ArenaOl arena)
        {
            var f = typeof(ArenaOl).GetField("_uiFades",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(f, "必须能取到 _uiFades（观测过渡条数的唯一入口）");
            return (System.Collections.IList)f.GetValue(arena);
        }

        private static void Feed(StackStub stub, params string[] effectTexts)
        {
            var snaps = new List<StackEntrySnap>();
            foreach (var text in effectTexts)
                snaps.Add(new StackEntrySnap
                {
                    OwnerId = 1,
                    ControllerId = 1,
                    EffectText = text,
                    IsCard = false,
                    Kind = 0,
                });
            stub.Snaps = snaps;
            stub.Stack.ApplySnapshot(snaps);
        }

        private static void AssertNear(float expect, float actual, string msg)
            => Assert.IsTrue(Mathf.Abs(expect - actual) < 1e-3f,
                $"{msg}（期望 {expect}，实际 {actual}）");

        public void TestWeb空帧回调清理保留真实动画和原生节点()
        {
            var filter = new WebNodeProcessing();
            var arrow = new StackArrow();
            var row = new StackEntryUI();
            var animated = new CouncilCardUI();
            var native = new Control();
            try
            {
                foreach (var node in new Control[] { arrow, row, animated, native })
                {
                    node.SetProcess(true);
                    node.SetPhysicsProcess(true);
                    filter.Apply(node);
                }
                Assert.IsFalse(arrow.IsProcessing() || arrow.IsPhysicsProcessing(), "绘制节点没有帧回调");
                Assert.IsFalse(row.IsProcessing() || row.IsPhysicsProcessing(), "条目由尺寸变化驱动");
                Assert.IsTrue(animated.IsProcessing() && !animated.IsPhysicsProcessing(), "保留卡牌动画 _Process");
                Assert.IsTrue(native.IsProcessing() && native.IsPhysicsProcessing(), "不变更引擎原生节点");
                row.SetProcess(false);
                filter.Apply(row);
                Assert.IsFalse(row.IsProcessing(), "不重新启用已禁用的触发条目");
            }
            finally
            {
                // 这些节点没有挂入场景树，释放原生节点才能同时释放 CanvasItem。
                arrow.Free();
                row.Free();
                animated.Free();
                native.Free();
            }
        }

        public void TestStackDuplicateReorderRetainsNodesAndRebindsArrows()
        {
            var arena = MakeArena(out var host);
            using var stub = new StackStub();
            try
            {
                InjectClient(arena, stub);
                var container = Container(arena);
                var arrows = (Dictionary<StackEntryUI, List<StackArrow>>)typeof(ArenaOl)
                    .GetField("_stackArrows", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(arena);
                var update = typeof(ArenaOl).GetMethod("UpdateStackArrowEndpoints",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                void Show(int seat, params string[] texts)
                {
                    Feed(stub, texts);
                    foreach (var snap in stub.Snaps)
                        snap.Targets.Add(new StackTargetSnap
                        {
                            Kind = (int)Script.Game.Entities.StackTargetRef.RefKind.Hand, PlayerId = seat, Seat = seat
                        });
                    stub.Stack.ApplySnapshot(stub.Snaps);
                    CallRefreshStack(arena);
                    update.Invoke(arena, null);
                }

                Show(1, "A", "B", "A");
                var first = Entries(container);
                Assert.IsFalse(first[0].IsProcessing(), "纯触发条目不需要逐帧定位");
                var a = arrows[first[0]][0];
                var b = arrows[first[1]][0];
                var other = arrows[first[2]][0];
                Show(2, "B", "A", "A", "A");
                var next = Entries(container);
                Assert.IsTrue(ReferenceEquals(next[0], first[1]) && ReferenceEquals(next[1], first[0])
                    && ReferenceEquals(next[2], first[2]), "同名触发按原顺序保留");
                Assert.IsTrue(ReferenceEquals(arrows[next[0]][0], b) && ReferenceEquals(arrows[next[1]][0], a)
                    && ReferenceEquals(arrows[next[2]][0], other), "只更换目标时沿用箭头");
                Assert.AreEqual(2, (int)typeof(StackArrow).GetField("_bendSeat",
                    BindingFlags.NonPublic | BindingFlags.Instance).GetValue(a));
                Assert.AreEqual(2, next[1].Entry.Targets[0].PlayerId);
                stub.Snaps[1].Targets.Add(stub.Snaps[1].Targets[0]);
                stub.Snaps[0].Targets.Clear();
                stub.Stack.ApplySnapshot(stub.Snaps);
                CallRefreshStack(arena);
                update.Invoke(arena, null);
                Assert.IsTrue(!arrows.ContainsKey(next[0]) && b.IsQueuedForDeletion() && !b.Visible);
                Assert.AreEqual(2, arrows[next[1]].Count);
                Assert.IsTrue(ReferenceEquals(arrows[next[1]][0], a));
                Show(1, "A");
                Assert.AreEqual(1, arrows.Count);
                Assert.IsTrue(ReferenceEquals(arrows[first[0]][0], a));
                Assert.IsTrue(other.IsQueuedForDeletion());

                // 手动布局模拟滚出、露出一部分、重新滚入。节点与目标必须保持绑定。
                var scroll = container.GetParent<ScrollContainer>();
                Assert.IsTrue(scroll.ClipContents && scroll.GetGlobalRect().HasArea());
                var row = first[0];
                row.Size = new Vector2(90, 100);
                row.GlobalPosition = scroll.GlobalPosition - new Vector2(0, row.Size.Y + 10);
                update.Invoke(arena, null);
                Assert.IsFalse(a.Visible, "来源已完全滚出视口，不应继续向战场画箭头");
                row.GlobalPosition += new Vector2(0, 24);
                update.Invoke(arena, null);
                Assert.IsTrue(a.Visible, "条目部分可见时必须恢复目标箭头");
                row.GlobalPosition = scroll.GlobalPosition;
                update.Invoke(arena, null);
                Assert.IsTrue(a.Visible && ReferenceEquals(a, arrows[row][0]), "滚回后沿用原箭头");
                Show(1);
                Assert.AreEqual(0, arrows.Count);
                Assert.IsTrue(a.IsQueuedForDeletion());
            }
            finally { FreeArena(host, arena); }
        }

        public void TestStackOnlyChangeRequiresStableCardLayer()
        {
            var prev = new GameSnapshot { Zones = { new ZoneCardRef { Uid = "unit" } } };
            var next = prev.CopyForLocal();
            next.Stack.Add(new StackEntrySnap { EffectText = "trigger" });
            var cmds = SnapshotDiff.Diff(prev, next);
            Assert.IsTrue(ArenaOl.StackOnlyChange(prev, next, cmds));
            next.Zones[0].ControllerId = 2;
            Assert.IsFalse(ArenaOl.StackOnlyChange(prev, next, cmds));
            next.Zones[0].ControllerId = 0;
            next.AreaCards.Add(new ZoneCardRef { Uid = "area" });
            Assert.IsFalse(ArenaOl.StackOnlyChange(prev, next, cmds));
            next.AreaCards.Clear();
            next.Zones[0].Counters["counter"] = 1;
            Assert.IsFalse(ArenaOl.StackOnlyChange(prev, next, SnapshotDiff.Diff(prev, next)));
        }

        public void TestLongStackCooldownKeepsOneChildFrameAndBoundsDelay()
        {
            int frames = 8;
            double age = 0;
            Assert.IsTrue(ArenaOl.WaitForSnapshotFlight(ref frames, ref age, 0.2, 90));
            Assert.IsFalse(ArenaOl.WaitForSnapshotFlight(ref frames, ref age, 0.2, 90));
            Assert.AreEqual(0, frames);
            frames = 8;
            for (int i = 0; i < 8; i++)
                Assert.IsTrue(ArenaOl.WaitForSnapshotFlight(ref frames, ref age, 1.0 / 60, 90));
            Assert.IsFalse(ArenaOl.WaitForSnapshotFlight(ref frames, ref age, 1.0 / 60, 90));
        }

        // ============================================================
        // ① 内容没变：一份过渡都不许播（否则每份快照都闪一次）
        // ============================================================

        public void TestStackDiff_内容不变不播任何过渡()
        {
            var arena = MakeArena(out var host);
            using var stub = new StackStub();
            try
            {
                InjectClient(arena, stub);
                Feed(stub, "A", "B");
                CallRefreshStack(arena);
                var container = Container(arena);
                Assert.AreEqual(2, Entries(container).Count, "首次应当建出 2 条");
                // 先把首轮的淡入跑完（真机上后续快照到达时这些条目早就全不透明了）。
                // 不跑这一步的话，下面读到的 A=0 是**首轮淡入还没播**，不是"被重播淡入"——
                // 判据就测不出真正要防的东西。
                TickFades(arena, 0.2f);
                Fades(arena).Clear();          // 丢掉首次的淡入台账
                CallRefreshStack(arena);

                Assert.AreEqual(0, Fades(arena).Count,
                    "内容完全一致时不得再播任何过渡（否则每份快照都闪一次）");
                foreach (var e in Entries(container))
                    AssertNear(1f, e.Modulate.A, "沿用条目必须保持完全不透明");
            }
            finally { FreeArena(host, arena); }
        }

        // ============================================================
        // ② 推进一条：只有新增那条淡入，其余不动
        // ============================================================

        public void TestStackDiff_推进一条只淡入新增那条()
        {
            var arena = MakeArena(out var host);
            using var stub = new StackStub();
            try
            {
                InjectClient(arena, stub);
                Feed(stub, "A", "B");
                CallRefreshStack(arena);
                var container = Container(arena);
                TickFades(arena, 0.2f);        // 首轮淡入播完，再验"沿用条目不得被重播"
                Fades(arena).Clear();

                Feed(stub, "A", "B", "C");
                CallRefreshStack(arena);

                Assert.AreEqual(1, Fades(arena).Count,
                    "只应给新增的那一条播淡入；整片淡入会让面板闪一下");
                var items = Entries(container);
                Assert.AreEqual(3, items.Count, "推进后应有 3 条");
                AssertNear(1f, items[0].Modulate.A, "第 1 条是沿用的，不得被重播淡入");
                AssertNear(1f, items[1].Modulate.A, "第 2 条是沿用的，不得被重播淡入");
                AssertNear(0f, items[2].Modulate.A, "第 3 条是新增的，必须从全透明淡入");
            }
            finally { FreeArena(host, arena); }
        }

        // ============================================================
        // ③ 条数不变、内容替换：旧条退场 + 新条淡入（旧实现完全不播）
        // ============================================================

        public void TestStackDiff_条数不变但内容替换也要播()
        {
            var arena = MakeArena(out var host);
            using var stub = new StackStub();
            try
            {
                InjectClient(arena, stub);
                Feed(stub, "A");
                CallRefreshStack(arena);
                var container = Container(arena);
                var before = Entries(container)[0];
                Fades(arena).Clear();

                Feed(stub, "A2");   // 条数同为 1，但卡文变了
                CallRefreshStack(arena);

                Assert.AreEqual(2, Fades(arena).Count,
                    "条数不变但内容替换：旧条要淡出、新条要淡入（旧实现在这里完全不播）");
                var after = Entries(container);
                Assert.AreEqual(1, after.Count, "容器里只应剩新条目");
                Assert.IsFalse(after[0] == before, "内容变了必须建新节点（不能复用旧条目显示新文本）");
                Assert.IsTrue(before.GetParent() is CardFlyLayer,
                    "消失的旧条目必须搬到飞行层淡出（就地释放＝新条目顶它的位，读作'上一条变成下一条'）");
                AssertNear(0f, after[0].Modulate.A, "替换后的新条目必须淡入");
            }
            finally { FreeArena(host, arena); }
        }

        // ============================================================
        // ④ 列表内的淡入与脱离列表后的退场都不改变布局尺寸
        // ============================================================

        public void TestStackDiff_淡入只改透明度不改尺寸()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            int start = ol.IndexOf("private void StartFadeIn", StringComparison.Ordinal);
            Assert.IsTrue(start >= 0, "必须存在 StartFadeIn");
            int stop = ol.IndexOf("\n        /// <summary>", start, StringComparison.Ordinal);
            string body = StripCommentLines(stop > start ? ol.Substring(start, stop - start) : ol.Substring(start));
            Assert.IsFalse(body.Contains("Size"), "淡入不得改 Size（VBox 里改高度会让滚动位跳）");
            Assert.IsFalse(body.Contains("Scale"), "淡入不得改 Scale（尺寸变化会读作'条目变矮'）");

            // 逐个分支切开验：`CollapseHide`（cat-2 折叠）**本来就要改缩放**，不能一起判。
            int fin = ol.IndexOf("case UiFadeMode.FadeIn:", StringComparison.Ordinal);
            int fout = ol.IndexOf("case UiFadeMode.FadeOutFree:", fin, StringComparison.Ordinal);
            int retire = ol.IndexOf("case UiFadeMode.StackRetire:", fout, StringComparison.Ordinal);
            int dflt = ol.IndexOf("default:", retire, StringComparison.Ordinal);
            Assert.IsTrue(fin >= 0 && fout > fin && retire > fout && dflt > retire,
                "必须能定位 FadeIn / FadeOutFree / StackRetire 三个分支（退场单独一档，见 S7b）");

            string fadeIn = StripCommentLines(ol.Substring(fin, fout - fin));
            Assert.IsFalse(fadeIn.Contains("Size") || fadeIn.Contains("Scale"), "列表内的淡入不能改变大小");
            string ret = StripCommentLines(ol.Substring(retire, dflt - retire));
            Assert.IsFalse(ret.Contains(".Size ="), "退场只改视觉缩放，不能重排条目");
            Assert.IsTrue(ret.Contains("StackRetireDrift") && ret.Contains("PosFrom"),
                "退场必须有位移（只淡透明度在真机上读作\"条目忽然没了\"，用户报过没效果）");
            Assert.IsTrue(ret.Contains("AlphaFrom"),
                "退场必须从条目**当前**透明度起淡（接续被打断的淡入），不能写死 1");
        }

        // ============================================================
        // ⑤ 结算退场：必须真的看得见（0.28s + 上浮），而不是"啪一下没了"
        // ============================================================

        public void TestStackDiff_效果刚入栈立即结算也能看清且只有一个退场动画()
        {
            var arena = MakeArena(out var host);
            using var stub = new StackStub();
            try
            {
                InjectClient(arena, stub);
                Feed(stub, "A");
                CallRefreshStack(arena);
                var entry = Entries(Container(arena))[0];
                Feed(stub);
                CallRefreshStack(arena);
                Assert.AreEqual(1, Fades(arena).Count, "未完成的淡入不能覆盖退场");
                TickFades(arena, 0.07f);
                float early = entry.Modulate.A;
                Assert.IsTrue(early > 0.5f && entry.Scale.X > 1f, "快速结算也要看得到放大");
                TickFades(arena, 0.14f);
                Assert.IsTrue(entry.Modulate.A < early && entry.Scale.X > 1.08f, "放大时应继续变淡");
                TickFades(arena, 0.08f);
                Assert.IsTrue(entry.IsQueuedForDeletion());
            }
            finally { FreeArena(host, arena); }
        }

        public void TestStackDiff_结算退场必须看得见()
        {
            var arena = MakeArena(out var host);
            using var stub = new StackStub();
            try
            {
                InjectClient(arena, stub);
                Feed(stub, "A", "B");
                CallRefreshStack(arena);
                TickFades(arena, 0.2f);          // 先把首轮的淡入跑完（真机上结算时条目早就全不透明了）
                var container = Container(arena);
                var retired = Entries(container)[0];
                Fades(arena).Clear();

                Feed(stub, "B");                 // 顶层那条结算完、离开堆叠
                CallRefreshStack(arena);

                Assert.AreEqual(1, Fades(arena).Count, "只有真正消失的那一条该播退场");
                Assert.IsTrue(retired.GetParent() is CardFlyLayer, "退场条目必须搬到飞行层（就地释放会读作'上一条变成下一条'）");
                AssertNear(1f, retired.Modulate.A, "退场起点必须接续条目当前透明度，不能先跳回不透明");
                var startRect = CardLayoutHelper.VisualGlobalRect(retired);
                var retained = Entries(container)[0];
                var retainedSize = retained.Size;

                TickFades(arena, 0.14f);         // 旧时长到这里就该结束了
                Assert.IsTrue(GodotObject.IsInstanceValid(retired) && !retired.IsQueuedForDeletion(),
                    "0.14s 时不该释放：真机上 8 帧的淡出读作\"没有效果\"（用户实测报过）");
                Assert.IsTrue(retired.Modulate.A < 0.7f, "0.14s 时应当已经明显变淡（否则看不出在退场）");
                var midRect = CardLayoutHelper.VisualGlobalRect(retired);
                AssertNear(startRect.GetCenter().X, midRect.GetCenter().X, "效果应以自身中心放大");
                AssertNear(retired.Scale.X, retired.Scale.Y, "效果退场应等比放大");
                Assert.IsTrue(retired.Scale.X > 1.05f && retired.Scale.X < 1.15f, "效果淡出中应略微放大");
                Assert.AreEqual(retainedSize, retained.Size, "仍在堆叠内的条目不能被挤压");
                Assert.AreEqual(Vector2.One, retained.Scale, "保留条目不跟随放大");
                Assert.IsTrue(startRect.GetCenter().Y - midRect.GetCenter().Y > 6f,
                    "退场必须带一点上浮位移（眼睛要能跟住\"是哪一条走了\"）");

                TickFades(arena, 0.20f);         // 累计 0.34s > 0.28s
                Assert.IsTrue(retired.IsQueuedForDeletion() || !retired.IsInsideTree(),
                    "退场结束后必须释放节点（否则飞行层越积越多）");
                Assert.AreEqual(0, Fades(arena).Count, "过渡台账必须清空");
            }
            finally { FreeArena(host, arena); }
        }

        private static void TickFades(ArenaOl arena, float delta)
        {
            var mi = typeof(ArenaOl).GetMethod("TickUiFades",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(mi, "ArenaOl 必须有 TickUiFades（淡入淡出的唯一驱动）");
            mi.Invoke(arena, new object[] { delta });
        }

        private static string StripCommentLines(string src)
        {
            var sb = new System.Text.StringBuilder(src.Length);
            foreach (var line in src.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            return f.GetAsText();
        }

        /// <summary>
        /// 【2026-11-11·用户实测】地区赢取触发进堆叠：挂横版地区卡后只能剩**一张**卡图。
        /// 行为级负例：删掉 `AttachAreaCardByPath` 里的 `HideSmallArtForAreaCard()` ⇒ 本用例必红。
        /// </summary>
        public void TestAreaCardHidesSmallTriggerArt()
        {
            var uiScene = GD.Load<PackedScene>("res://Scenes/UI/StackEntryUI.tscn");
            var areaScene = GD.Load<PackedScene>("res://Scenes/UI/AreaCardUI.tscn");
            Assert.IsNotNull(uiScene, "StackEntryUI.tscn 应可加载");
            Assert.IsNotNull(areaScene, "AreaCardUI.tscn 应可加载");
            // headless 测试 runner 执行用例时主循环节点的 children 被锁（add_child/remove_child 会报
            // "Parent node is busy setting up children" 并记引擎错误）⇒ 这里**不入树**，
            // 手动触发 _Ready 取子节点引用；孤立节点仍可 AddChild 自己的子节点。
            var entry = uiScene.Instantiate<StackEntryUI>();
            entry._Ready();
            try
            {
                var small = entry.GetNodeOrNull<TextureRect>("TriggerCardArt");
                Assert.IsNotNull(small, "场景里必须有 TriggerCardArt 小卡图节点");
                small.Visible = true;   // 模拟 Setup 已把它打开（历史缺陷＝两张卡图同时可见）

                entry.AttachAreaCardByPath(
                    "res://Cards/Image/AreaCards/DQ001_chenmodefeixu.webp", areaScene);

                Assert.IsTrue(entry.HasAreaCardAttached, "挂了横版地区卡必须置标志");
                Assert.IsFalse(small.Visible,
                    "挂横版地区卡后 TriggerCardArt 必须隐藏（否则一大一小两个嵌套卡图）");
                int areaCards = 0;
                foreach (Node child in entry.GetChildren())
                    if (child is AreaCardUI) areaCards++;
                Assert.AreEqual(1, areaCards, "只应挂一张横版地区卡");
            }
            finally
            {
                entry.Free();   // 孤立节点：直接释放，避免主循环节点被锁时 remove_child 报引擎错误
            }
        }
    }
}
