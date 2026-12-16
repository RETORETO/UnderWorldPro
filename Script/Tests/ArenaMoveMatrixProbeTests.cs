using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Godot;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Net.Godot;
using Script.Net.Lobby;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-06·D2】**端到端区域矩阵**：把"区域 A → 区域 B"逐格跑一遍，
    /// 断言"这张卡确实走了对应那条通道"。
    ///
    /// ## 为什么纯函数矩阵不够
    /// `OpponentAnimMatrixTests` 能穷举判据，但它证明不了"真实快照下这条通道也被走到"。
    /// 端到端这一层要抓的是**判据之外的静默断链**：
    ///  ① 规划器不认这条桶变化（D1 的夺控就是）；
    ///  ② 认了但账本没有可信姿态 ⇒ `HasFromPose=false` 被跳过；
    ///  ③ 两侧 uids 对不上 ⇒ `FindUiByKey` 拿不到旧节点 ⇒ 飞行层空转。
    ///
    /// ## 🔴 这里**不验**屏幕位移（环境天花板，别在这里加回来）
    /// headless 手动步进不会触发容器排序（`NOTIFICATION_SORT_CHILDREN`），实测同一张卡
    /// 无论挂到 `HandContainer` / `GraveyardZone` / `AssetContainer` / `CardContainer`，
    /// `GlobalPosition` **恒为 (250,837)** —— 于是"起点＝终点"，位移恒为 0。
    /// 容器本身 rect 是正确的（`HandContainer=(240,790,960,290)`、`AssetContainer=(1500,790)`…），
    /// 所以这是"卡没被排版"而不是"布局塌了"。
    /// ⇒ **屏幕上的位移必须真机验收**；本矩阵只保证"通道走到了"。
    ///
    /// ## 范围
    /// 7 个通用桶（手牌/牌库/墓地/争夺区/资产区/分数区/堆叠）。
    /// **秘社区**单列在外：普通卡进秘社区不渲染节点（可达性探测实测 `有节点=False`），
    /// 用普通卡测它只会得到一条"本来就该没有动画"的假红。
    /// 结附/封印（cat-2）同理不在本矩阵：用户口径是"只考虑区域到区域"。
    /// </summary>
    public class ArenaMoveMatrixProbeTests : TestRunner
    {
        protected override bool CollectBetweenCases => true;


        private sealed class Rig : IDisposable
        {
            public LocalMatchLauncher Launcher;
            public ArenaOl Arena;
            public MatchHost Host;
            public bool PrevAutoEnterArena;

            public void Dispose()
            {
                if (Arena != null && GodotObject.IsInstanceValid(Arena))
                {
                    Arena.DetachLauncher();
                    var parent = Arena.GetParent();
                    if (parent != null) parent.RemoveChild(Arena);
                    Arena.Free();
                }
                LocalMatchLauncher.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = PrevAutoEnterArena;
            }
        }

        private static Rig StartRig(bool finishMulligan = false)
        {
            var rig = new Rig { PrevAutoEnterArena = LocalMatchLauncher.AutoEnterArena };
            LocalMatchLauncher.AutoEnterArena = false;
            try
            {
                Assert.IsTrue(LocalMatchLauncher.Start(out var error),
                    $"本地对局应启动成功：{error}");
                rig.Launcher = LocalMatchLauncher.Instance;
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsWaitingDecks, 30000),
                    "双方应入房并停在「选择卡组」阶段");

                string deck = DeckCatalog.DefaultDeckPath;
                Assert.IsTrue(rig.Launcher.SubmitDeckForSeat(1, deck, out var e1), $"座位1 提交卡组应成功：{e1}");
                PumpUntil(() => rig.Launcher.DeckStateOfSeat(1)?.DeckValid == true, 15000);
                Assert.IsTrue(rig.Launcher.SubmitDeckForSeat(2, deck, out var e2), $"座位2 提交卡组应成功：{e2}");
                Assert.IsTrue(PumpUntil(() => rig.Launcher.BothDecksReady, 15000), "两侧卡组都通过校验");
                Assert.IsTrue(rig.Launcher.BeginMatch(deck, deck, out var beginError), $"应可开始对局：{beginError}");
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000), "应进入对局");

                var room = rig.Launcher.Host.Lobby.GetRoom(rig.Launcher.RoomId);
                Assert.IsTrue(room != null, "大厅里应能按房间号找到本局房间");
                Assert.IsTrue(room.Match is MatchHost, "房间的对局宿主应是 MatchHost");
                rig.Host = (MatchHost)room.Match;
                if (finishMulligan) ArenaAnimationTestSetup.FinishMulligan(rig.Launcher, rig.Host, PumpUntil);

                var tree = Engine.GetMainLoop() as SceneTree;
                Assert.IsTrue(tree != null, "应有 SceneTree（headless 也在）");
                var scene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/ArenaOl.tscn");
                Assert.IsTrue(scene != null, "ArenaOl.tscn 应可加载");
                rig.Arena = scene.Instantiate<ArenaOl>();
                var hostNode = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                    ? (Node)GameManager.Instance
                    : tree.Root;
                hostNode.AddChild(rig.Arena);
                rig.Arena.AttachLocalSeats(rig.Launcher.Seat1, rig.Launcher.Seat2);
                PumpArena(rig.Arena, 400);

                return rig;
            }
            catch
            {
                rig.Dispose();
                throw;
            }
        }

        // ==================== 桶 ====================

        private sealed class Bucket
        {
            public string Name;
        }

        private static readonly Bucket[] Buckets =
        {
            new Bucket { Name = "手牌" },
            new Bucket { Name = "牌库" },
            new Bucket { Name = "墓地" },
            new Bucket { Name = "争夺区" },
            new Bucket { Name = "资产区" },
            new Bucket { Name = "分数区" },
            new Bucket { Name = "堆叠" },
        };

        /// <summary>只做服务端移动 + 推快照，**不泵帧**（泵帧由调用方控制，采样时机在这里）。</summary>
        private static void Apply(Rig rig, CardInstance card, string bucket, string areaUid)
        {
            var zm = rig.Host.Game.ZoneManager;
            switch (bucket)
            {
                case "手牌":   zm.MoveToHand(card, 1); break;
                case "牌库":   zm.MoveToDeckTop(card, 1); break;
                case "墓地":   zm.MoveToGraveyard(card, 1); break;
                case "争夺区": zm.MoveToArea(card, areaUid, 1); break;
                case "资产区": zm.MoveToAsset(card, 1); break;
                case "分数区": zm.MoveToScore(card, 1); break;
                case "堆叠":   zm.MoveToStack(card, 1); break;
                default: throw new ArgumentException($"未支持的桶：{bucket}");
            }
            rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
            rig.Host.PushSnapshot();
        }

        private static bool ActuallyIn(Rig rig, CardInstance card, string bucket)
        {
            var zone = rig.Host.Game.ZoneManager;
            switch (bucket)
            {
                case "手牌":   return zone.GetZoneCards(CardZone.Hand, 1)?.Contains(card) == true;
                case "牌库":   return zone.GetZoneCards(CardZone.Deck, 1)?.Contains(card) == true;
                case "墓地":   return zone.GetZoneCards(CardZone.Graveyard, 1)?.Contains(card) == true;
                case "争夺区": return card.CurrentZone == CardZone.AreaZone;
                case "资产区": return zone.GetZoneCards(CardZone.AssetZone, 1)?.Contains(card) == true;
                case "分数区": return card.CurrentZone == CardZone.ScoreZone;
                case "堆叠":   return card.CurrentZone == CardZone.Stack;
                default: return false;
            }
        }

        // ==================== 用例 ====================

        /// <summary>
        /// 7 个通用桶的 42 个跨区方向，逐格断言对应通道被走到。
        ///
        /// 每格的期望通道直接从桶名推出（与 `CardTransitionPlanner.Classify` 独立写一遍）：
        ///  · 源是牌库 → `DeckDraw`（新节点从牌堆锚点起飞）；
        ///  · 目标是牌库 → `DeckReturn`（旧节点交给飞行层）；
        ///  · 目标是堆叠 → `StackIn`（旧节点交给飞行层）；
        ///  · 源是堆叠 → `StackOut`（新节点从堆叠锚点起飞）；
        ///  · 其余 → `ZoneChange`（补起点，由 `ApplyAll` 回跳）。
        ///
        /// 失败会**汇总**（不是第一格就停）—— 这张矩阵的价值在于"一眼看出哪几条通道断了"。
        /// </summary>
        public void TestMoveMatrix_区域到区域_对应通道必须被走到()
        {
            Rig rig = null;
            try
            {
                rig = StartRig(finishMulligan: true);

                var areas = rig.Host.Game.AreaManager?.GetOrderedAreaUids();
                Assert.IsTrue(areas != null && areas.Count > 0, "前置条件：应至少有一个地区");
                string areaUid = areas[0];

                var card = ArenaAnimationTestSetup.PrepareHandCard(rig.Host);

                var failures = new List<string>();
                var skipped = new List<string>();
                var passed = new List<string>();
                int checkedCount = 0;

                foreach (var from in Buckets)
                {
                    foreach (var to in Buckets)
                    {
                        if (ReferenceEquals(from, to)) continue;
                        string cell = $"{from.Name} → {to.Name}";

                        // 归位：先回到手牌并让上一格残留动画走完，保证每格起点干净
                        Apply(rig, card, "手牌", areaUid);
                        PumpArena(rig.Arena, 300);

                        // 造起点桶
                        Apply(rig, card, from.Name, areaUid);
                        PumpArena(rig.Arena, 300);
                        if (!ActuallyIn(rig, card, from.Name))
                        {
                            skipped.Add($"{cell}（起点桶造不出：服务端区={card.CurrentZone}）");
                            continue;
                        }

                        // 触发迁移，并等到"对应通道"的计数出现（或超时）
                        Apply(rig, card, to.Name, areaUid);
                        checkedCount++;

                        string expect = ExpectChannel(from, to);
                        bool hit = PumpUntilArena(rig.Arena, () => ChannelCount(rig.Arena, expect) > 0, 15000);
                        if (!hit)
                        {
                            failures.Add($"{cell}：期望走 `{expect}`，但 15 秒内该通道计数恒为 0"
                                         + $"（本份快照：迁移 {rig.Arena.LastTransitionsForTest} 条、"
                                         + $"换区 {rig.Arena.LastZoneChangesForTest}、抽牌 {rig.Arena.LastDrawOriginsForTest}、"
                                         + $"回牌库 {rig.Arena.LastDeckReturnsForTest}、入堆叠 {rig.Arena.LastStackInsForTest}、"
                                         + $"出堆叠 {rig.Arena.LastStackOutsForTest}）"
                                         + " ⇒ 这条通道没被走到，卡会在 UI 上凭空消失/瞬移");
                            continue;
                        }

                        passed.Add($"{cell}（{expect}）");
                    }
                }

                GD.Print($"[D2][矩阵] 有效 {checkedCount} 格：通过 {passed.Count}、失败 {failures.Count}、"
                         + $"跳过 {skipped.Count}");
                if (skipped.Count > 0)
                    GD.Print($"[D2][矩阵] 跳过：{string.Join("；", skipped)}");

                Assert.IsTrue(failures.Count == 0,
                    $"端到端区域矩阵 {checkedCount} 格有 {failures.Count} 格不达标：\n  "
                    + string.Join("\n  ", failures));
                Assert.AreEqual(42, checkedCount,
                    $"矩阵覆盖过少（实得 {checkedCount} 格）—— 多半是某个桶造不出来了，先看跳过的原因");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>该格应当走哪条通道（与 `CardTransitionPlanner.Classify` 独立写一遍）。</summary>
        private static string ExpectChannel(Bucket from, Bucket to)
        {
            if (to.Name == "堆叠") return "StackIn";
            if (from.Name == "牌库") return "DeckDraw";
            if (to.Name == "牌库") return "DeckReturn";
            if (from.Name == "堆叠") return "StackOut";
            return "ZoneChange";
        }

        private static int ChannelCount(ArenaOl arena, string channel)
        {
            switch (channel)
            {
                case "DeckDraw": return arena.LastDrawOriginsForTest;
                case "DeckReturn": return arena.LastDeckReturnsForTest;
                case "StackIn": return arena.LastStackInsForTest;
                case "StackOut": return arena.LastStackOutsForTest;
                default: return arena.LastZoneChangesForTest;
            }
        }

        public void TestStackFollow_只跟随新入栈的卡或效果()
        {
            var card = new Script.Net.StackEntrySnap { IsCard = true, SourceStableId = 10 };
            var effect = new Script.Net.StackEntrySnap { SourceStableId = 11, EffectId = "test-effect" };
            var resolving = new Script.Net.StackEntrySnap
                { SourceStableId = 11, EffectId = "test-effect", Resolving = true };
            Assert.AreEqual(0, ArenaOl.FindNewestStackAddition(null, new[] { card }));
            var alias = new Script.Net.StackEntrySnap { IsCard = true, SourceStableId = 10, SourceUid = "changed" };
            var numeric = new Script.Net.StackEntrySnap { IsCard = true, SourceUid = "10" };
            Assert.AreEqual(-1, ArenaOl.FindNewestStackAddition(new[] { card }, new[] { alias }));
            Assert.AreEqual(0, ArenaOl.FindNewestStackAddition(new[] { card }, new[] { numeric }));
            Assert.AreEqual(1, ArenaOl.FindNewestStackAddition(new[] { card }, new[] { card, effect }));
            Assert.AreEqual(-1, ArenaOl.FindNewestStackAddition(new[] { card, effect }, new[] { card, resolving }));
            Assert.AreEqual(1, ArenaOl.FindNewestStackAddition(new[] { card, effect }, new[] { card, effect, resolving }));
            Assert.AreEqual(-1, ArenaOl.FindNewestStackAddition(new[] { card, effect }, new[] { card, effect }));
            Assert.AreEqual(160f, ArenaOl.RevealRegionScroll(0f, 460f, 200f, 500f));
            Assert.AreEqual(160f, ArenaOl.RevealRegionScroll(160f, 460f, 200f, 500f));
        }

        public void TestCouncilAttachment_堆叠快照合并仍完整飞过堆叠再折叠()
        {
            using var rig = StartRig(finishMulligan: true);
            var game = rig.Host.Game;
            var card = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", "BQ023_sirenjunxieku"), 1);
            var host = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1)[0];
            Apply(rig, card, "手牌", null);
            Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(card.UID) != null, 2500));

            game.ZoneManager.MoveToStack(card, 1);
            game.StackManager.Push(new StackEntry
            {
                IsCard = true, SourceCard = card, OwnerId = 1, ControllerId = 1,
                Kind = ResolveKind.Attachment, TargetCardUid = host.UID,
            });
            rig.Host.PushSnapshot();
            // 先收完入栈，再收结算，中间刻意不给 Arena 渲染帧。
            Assert.IsTrue(PumpUntil(() => rig.Launcher.Seat1.MatchView.LastSnapshot.Stack.Count > 0, 2500));
            game.StackManager.Clear();
            game.ZoneManager.AttachAndRegister(card, host, "");
            rig.Host.PushSnapshot();
            Assert.IsTrue(PumpUntil(() => rig.Launcher.Seat1.MatchView.LastSnapshot.Zones.Exists(
                c => c.StableId == card.StableId && c.Zone == CardZone.AttachedZone), 2500));

            CardFlyLayer layer = null;
            GhostCard flying = null;
            Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
            {
                layer = rig.Arena.GetNodeOrNull<CardFlyLayer>("CardFlyLayer");
                flying = layer?.FindMovingGhost(card.StableId.ToString());
                return flying != null && rig.Arena.LastStackOutsForTest > 0;
            }, 2500), "合并的快照必须仍产生实际飞行");

            Assert.IsTrue(layer.ZIndex > Layers.BattlefieldHud && layer.ZIndex > Layers.StackPanelCard);
            layer._Process(0.50);
            Assert.IsTrue(flying.Scale.X >= 1.18f && flying.Scale.X <= 1.30f);
            Assert.IsTrue(Mathf.IsEqualApprox(flying.Scale.X, flying.Scale.Y), "抬升应均匀放大");
            layer._Process(0.21);
            var stackPosition = flying.GlobalPosition;
            layer._Process(0.50);
            Assert.IsTrue(stackPosition.DistanceTo(flying.GlobalPosition) > 30f, "出堆叠必须有第二段位移");
            layer._Process(0.21);
            Assert.IsTrue(flying.Scale.X <= 0.56f, "结附落位缩小到宿主角标");
            Assert.IsFalse(rig.Arena.CardUIForTest(card.UID).Visible, "结附后只显示宿主角标");
        }

        public void TestDeckRepositions_两端互换只广播匿名牌背动作()
        {
            using var rig = StartRig(finishMulligan: true);
            var game = rig.Host.Game;
            var deck = game.DeckManager.GetDeckPlayer1();
            var card = deck[0];
            var before = game.BuildSnapshotFor(2);

            game.ZoneManager.MoveToDeckBottom(card, 1);
            Assert.AreEqual(card, deck[^1]);
            var afterBottom = game.BuildSnapshotFor(2);
            var bottom = System.Linq.Enumerable.Single(ArenaOl.NewDeckRepositions(before, afterBottom));
            Assert.AreEqual(1, bottom.Seat);
            Assert.IsFalse(bottom.ToTop);
            rig.Host.PushSnapshot();
            Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                rig.Arena.GetNodeOrNull<CardFlyLayer>("CardFlyLayer")?.ActiveCount == 1, 2500),
                "只有牌库顺序变化时也应产生动画");
            rig.Host.PushSnapshot();
            PumpArena(rig.Arena, 50);
            Assert.AreEqual(1, rig.Arena.GetNodeOrNull<CardFlyLayer>("CardFlyLayer").ActiveCount,
                "重复快照不应重播换位动画");

            game.ZoneManager.MoveToDeckTop(card, 1);
            Assert.AreEqual(card, deck[0]);
            var afterTop = game.BuildSnapshotFor(2);
            var top = System.Linq.Enumerable.Single(ArenaOl.NewDeckRepositions(afterBottom, afterTop));
            Assert.IsTrue(top.ToTop);
            Assert.IsTrue(top.Seq > bottom.Seq);

            game.ZoneManager.MoveToDeckTop(card, 1);
            Assert.AreEqual(0, System.Linq.Enumerable.Count(
                ArenaOl.NewDeckRepositions(afterTop, game.BuildSnapshotFor(2))));
            Assert.AreEqual(0, System.Linq.Enumerable.Count(ArenaOl.NewDeckRepositions(null, afterTop)));
        }

        public void TestTaskArrival_手牌牌库堆叠接到同一地区槽并完整滚入()
        {
            using var rig = StartRig(finishMulligan: true);
            var game = rig.Host.Game;
            foreach (string from in new[] { "手牌", "牌库", "堆叠" })
            {
                var template = JzWmFixture.Load("BH", "BH059_peideluodecangshenchu");
                if (from != "堆叠")
                {
                    // 前两段只造换区，最后一段保留真实进场触发以检查窗口时序。
                    template = (Script.Data.Cards.PlayerCardData)template.Duplicate();
                }
                var task = game.CardManager.CreateCardInstance(template, 1);
                if (from != "堆叠") template.EffectDataList = new();
                Apply(rig, task, from, null);
                PumpArena(rig.Arena, 150);
                for (int i = 0; i < 24; i++)
                    ChoiceLifecycleTests.AdvancePresentation(rig.Arena, 0.05);
                CardFlyLayer layer = null;

                Assert.IsTrue(game.ZoneManager.PlaceTaskArea(task, 1), from);
                rig.Host.PushSnapshot();
                GhostCard flying = null;
                AreaCardUI landing = null;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    layer = rig.Arena.GetNodeOrNull<CardFlyLayer>("CardFlyLayer");
                    landing = rig.Arena.AnyCardUIForTest(task.UID) as AreaCardUI;
                    if (layer != null)
                        foreach (Node child in layer.GetChildren())
                            if (child is GhostCard ghost && ghost.SourceStableKey == task.StableId.ToString()) flying = ghost;
                    if (flying != null && landing != null) return true;
                    ChoiceLifecycleTests.AdvancePresentation(rig.Arena, 0.05);
                    return false;
                }, 2500), $"任务牌应从{from}接到地区槽");
                Assert.IsFalse(landing.Visible, "飞行中只显示展示用卡");
                if (from == "牌库") Assert.IsFalse(flying.IsFaceUp, "牌库起飞时应显示卡背");
                if (from == "堆叠")
                    Assert.IsTrue(rig.Arena.AwaitingChoicePresentationCountForTest > 0,
                        "真实进场触发应等待任务牌落位");
                var start = flying.GlobalPosition;
                for (int i = 0; i < 20 && !landing.Visible; i++)
                {
                    rig.Arena._Process(0.05);
                    layer._Process(0.05);
                }
                Assert.IsTrue(landing.Visible, "飞行结束时显示地区卡");
                Assert.IsTrue(start.DistanceTo(flying.GlobalPosition) > 12f, "展示卡必须发生实际位移");
                Assert.AreEqual(90f, flying.RotationDegrees);
                var actual = CardLayoutHelper.VisualGlobalRect(flying);
                var expected = CardLayoutHelper.VisualGlobalRect(landing);
                Assert.IsTrue(actual.GetCenter().DistanceTo(expected.GetCenter()) <= 1f,
                    $"{from} 横置落地时卡心应与地区槽重合：实际 {actual} 目标 {expected}");
                Assert.IsTrue(actual.Size.DistanceTo(expected.Size) <= 1f, "横置后的可见尺寸应与地区卡一致");

                var slot = landing.GetParent()?.GetParent() as AreaSlot;
                var viewport = slot?.GetParent()?.GetParent() as Control;
                Assert.IsNotNull(viewport, "地区槽应位于可滚动视口");
                var outer = viewport.GetGlobalRect();
                var inner = slot.GetGlobalRect();
                Assert.IsTrue(inner.Position.X >= outer.Position.X - 1 && inner.End.X <= outer.End.X + 1,
                    "新地区槽应完整滚入视口");
            }
        }

        // ==================== 跨座位移交（用户直接问到的场景） ====================

        /// <summary>
        /// **我方手牌 → 对方手牌**：两端都有节点，必须产出一条普通换区。
        ///
        /// 这条是用户原话"我方手牌到对方手牌类似的是否需要检验"的最小形态，
        /// 生产路径真实存在（`PMCommandManager` 里 `MoveToHand(card, destPlayer)`，把牌交给对手）。
        ///
        /// 与"同区夺控"的区别：这里 `Zone` 与归属**同时**不变/变 —— 归属真的变了（`ZoneOwnerId` 1→2），
        /// 所以 `CardZoneSeat.Of` 就能认出来，不需要 `ForLayout`。但要知道它**确实产出了**，
        /// 否则卡会从下方手牌区瞬移到上方手牌区。
        /// </summary>
        public void TestMoveMatrix_跨座位移交_我方手牌到对方手牌()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                var card = FirstHandCard(rig);
                Assert.IsNotNull(card, "前置条件：座位1 应有手牌");
                string uid = card.UID;

                var before = rig.Arena.AnyCardUIForTest(uid);
                Assert.IsNotNull(before, "前置条件：手牌里的卡应有 UI 节点");

                // 服务端权威：把这张牌交给座位 2
                rig.Host.Game.ZoneManager.MoveToHand(card, 2);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();

                Assert.IsTrue(
                    PumpUntilArena(rig.Arena, () => rig.Arena.LastZoneChangesForTest > 0, 15000),
                    "手牌(座1) → 手牌(座2) 必须产出一条普通换区迁移（为 0 ⇒ 卡从下方手牌区瞬移到上方）");

                var hand2 = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.Hand, 2);
                Assert.IsTrue(hand2 != null && hand2.Contains(card),
                    $"服务端：这张牌应已在座位2 手牌（实际区={card.CurrentZone}）");
                var hand1 = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.Hand, 1);
                Assert.IsTrue(hand1 == null || !hand1.Contains(card),
                    "服务端：不得同时留在座位1 手牌");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 入堆叠的落地朝向（S1b） ====================

        /// <summary>
        /// 【2026-11-06·S1b】**对手手牌 → 堆叠必须翻面**。
        ///
        /// 这条抓的是一类"单视角看不见"的判据错误：`AdoptFlyOutCards` 原来把**起点朝向**当成落地朝向，
        /// 于是
        ///  · 本方打出（手牌正面 → 堆叠正面）⇒ `Flips=false`，本来就不该翻 —— 正确；
        ///  · 对手打出（手牌卡背 → 堆叠正面）⇒ 也被算成"没变" ⇒ 既不换面、也不播翻转曲线，
        ///    卡背直接消失、堆叠里凭空多一条 —— 对手出牌完全硬切。
        ///
        /// 堆叠是**公开区**（`SnapshotFilter.ForPlayer` 下发的 `Stack` 保持条目结构），所以落地朝向恒为正面，
        /// 与起点朝向无关。**例外**：以「秘密打出」入栈的条目对对手牌面隐藏（`StackEntrySnap.FaceDown`，
        /// 见 `SnapshotFilter.FilterStackForViewer`），那条在对手视角是卡背；本用例用的是普通手牌卡，不受影响。
        /// </summary>
        public void TestStackFace_对手手牌打出到堆叠必须翻面()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.AreEqual(1, rig.Arena.ViewSeatForTest, "前置条件：本地对局客户端视角应为座位 1（座位 2 才是对手）");

                var card = FirstHandCard(rig);
                Assert.IsNotNull(card, "前置条件：座位 1 应有手牌");
                int stableId = card.StableId;

                // 交给座位 2 ⇒ 本方视角下这张卡变卡背（`hidden_` 占位，键换成 hidden_<zone>_<owner>_<stable>）
                rig.Host.Game.ZoneManager.MoveToHand(card, 2);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();

                // 🔴 判据必须是"旧 uid 已消失"，不能只是"新节点存在"：
                // 移交那一刻旧节点 `inst_96` 还在 `_cardUIMap` 里，任何"存在"判据都会在第一帧就命中旧状态。
                Assert.IsTrue(
                    PumpUntilArena(rig.Arena, () => rig.Arena.AnyCardUIForTest($"inst_{stableId}") == null, 15000),
                    $"移交对手后旧 uid `inst_{stableId}` 必须消失（否则客户端仍把它当本方可见卡）");

                var hand2 = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.Hand, 2);
                Assert.IsTrue(hand2 != null && hand2.Contains(card), "服务端：这张牌应已在座位 2 手牌");

                string hiddenKey = $"{Script.Net.SnapshotFilter.HiddenUidPrefix}{(int)CardZone.Hand}_2_{stableId}";
                var back = rig.Arena.AnyCardUIForTest(hiddenKey) as CardUI;
                Assert.IsNotNull(back, $"对手手牌里的卡必须是卡背占位节点（期望键 `{hiddenKey}`）");
                Assert.IsFalse(back.IsFaceUp, "前置条件：本方视角下对手手牌的卡必须是卡背");

                // 对手打出进堆叠：公开区 ⇒ 必须翻面
                rig.Host.Game.ZoneManager.MoveToStack(card, 2);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();

                Assert.IsTrue(
                    PumpUntilArena(rig.Arena, () => rig.Arena.LastStackInsForTest > 0, 15000),
                    "对手手牌 → 堆叠必须走 `StackIn` 通道（为 0 ⇒ 卡背直接消失，连位移动画都没有）");
                Assert.IsTrue(rig.Arena.LastAdoptFlipsForTest > 0,
                    "对手手牌（卡背）→ 堆叠（公开正面）必须翻面；`LastAdoptFlips=0` ⇒ 落地朝向被判成\"没变\"，"
                    + "对手打出的卡会硬切（本方打出时恰好正面→正面，所以这个错只在对侧显形）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【2026-11-07·S1d】**翻面必须翻出真卡面**（对手手牌的节点是 `Setup(null)` 的卡背占位）。
        ///
        /// 真机两次报障都指向这一条：`SetFace(true)` 只是把卡背关掉，正面 `_frontface.Texture` 是空的
        /// ⇒ 玩家看到"卡背飞过去就变成一张空白卡"。相位怎么调都救不了 —— 必须先补卡面。
        /// </summary>
        public void TestStackFace_对手打出必须翻出真实卡面()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.AreEqual(1, rig.Arena.ViewSeatForTest, "前置条件：本地对局客户端视角应为座位 1（座位 2 才是对手）");

                var card = FirstHandCard(rig);
                Assert.IsNotNull(card, "前置条件：座位 1 应有手牌");
                int stableId = card.StableId;

                rig.Host.Game.ZoneManager.MoveToHand(card, 2);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AnyCardUIForTest($"inst_{stableId}") == null, 15000),
                    $"移交对手后旧 uid `inst_{stableId}` 必须消失");

                string hiddenKey = $"{Script.Net.SnapshotFilter.HiddenUidPrefix}{(int)CardZone.Hand}_2_{stableId}";
                var back = rig.Arena.AnyCardUIForTest(hiddenKey) as CardUI;
                Assert.IsNotNull(back, $"对手手牌必须是卡背占位节点（期望键 `{hiddenKey}`）");
                Assert.IsFalse(back.HasFrontArt, "前置条件：卡背占位本来就是 `Setup(null)`，不该有正面卡图");

                rig.Host.Game.ZoneManager.MoveToStack(card, 2);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();

                // 被接管的节点已从登记表摘掉 ⇒ 只能从飞行层里找
                CardFlyLayer layer = null;
                GhostCard flying = null;
                for (int i = 0; i < 60 && flying == null; i++)
                {
                    layer = rig.Arena.GetNodeOrNull<CardFlyLayer>("CardFlyLayer");
                    if (layer != null)
                        foreach (Node child in layer.GetChildren())
                            if (child is GhostCard c && c.SourceStableKey == stableId.ToString()) flying = c;
                    if (flying == null) PumpUntilArena(rig.Arena, null, 16);
                }
                Assert.IsNotNull(flying, "对手手牌 → 堆叠必须由飞行层接管那张卡背（否则连位移动画都没有）");
                Assert.IsFalse(flying.IsFaceUp, "起飞那一刻必须还是卡背（换面在半程）");
                Assert.IsTrue(flying.HasFrontArt,
                    "翻面之前必须补上真实卡面：对手手牌是 `Setup(null)` 的卡背占位，"
                    + "直接翻只会得到一张空白卡 —— 真机读作\"卡背飞过去就没了\"，两次报障都是这一条");

                // 推进到相位过半：既要换面，也要保证换出来的是真卡面
                for (int i = 0; i < 24 && GodotObject.IsInstanceValid(flying) && !flying.IsFaceUp; i++)
                    layer._Process(1f / 60f);
                Assert.IsTrue(GodotObject.IsInstanceValid(flying) && flying.IsFaceUp,
                    "推进到飞行中段必须已经翻到正面（`FlipPhase`：揭示在起飞段完成）");
                Assert.IsTrue(flying.HasFrontArt, "翻过来必须看得见真卡面，不能是空白卡");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 座位 × 视角（0-2） ====================

        /// <summary>
        /// 【2026-11-07·0-2】**座位 × 视角 四组合**：同一张争夺区里的卡，在"谁的视角"下必须换半边。
        ///
        /// 为什么矩阵层不需要乘视角：`CardTransitionPlanner.Plan` 只吃快照里的真实座位号，
        /// 视角镜像完全在 `ArenaOl.ViewCtr / AreaHalf` 收口（`ViewMirrored => _viewSeat == 2`）。
        /// 但**控件层**必须真的镜像 —— 否则视角 2 下"对手的卡"会画到下半屏，
        /// 换区动画的终点也会跟着错半边。这条补的就是那一层。
        ///
        /// 🔴 `AreaSlot` 每份快照全量重建，切视角后**必须重新取** slot 与卡 UI（旧引用已失效）。
        /// </summary>
        public void TestView_座位与视角四组合_争夺区卡必须画在对应半边()
        {
            Rig rig = null;
            try
            {
                // 调度和进场触发会打开选项并借用视角。先结束开局，再选无自动触发的角色。
                rig = StartRig(finishMulligan: true);
                var areas = rig.Host.Game.AreaManager?.GetOrderedAreaUids();
                Assert.IsTrue(areas != null && areas.Count > 0, "前置条件：应至少有一个地区");
                string areaUid = areas[0];

                var card1 = ArenaAnimationTestSetup.PrepareHandCard(rig.Host, seat: 1);
                var card2 = ArenaAnimationTestSetup.PrepareHandCard(rig.Host, seat: 2);
                var zones = rig.Host.Game.ZoneManager;
                zones.MoveToArea(card1, areaUid, 1);
                zones.MoveToArea(card2, areaUid, 2);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();
                Assert.AreEqual(CardZone.AreaZone, card1.CurrentZone, "服务端：座位 1 的卡应在争夺区");
                Assert.AreEqual(CardZone.AreaZone, card2.CurrentZone, "服务端：座位 2 的卡应在争夺区");

                void AssertLayout(int viewSeat, CardInstance ownCard, CardInstance opponentCard)
                {
                    bool landed = PumpUntilArena(rig.Arena, () =>
                    {
                        var slot = rig.Arena.AreaSlotForTest(areaUid);
                        return rig.Arena.ViewSeatForTest == viewSeat && slot != null
                            && IsUnder(rig.Arena.CardUIForTest(ownCard.UID), slot.Player1Area)
                            && IsUnder(rig.Arena.CardUIForTest(opponentCard.UID), slot.Player2Area);
                    }, 15000);
                    Assert.IsTrue(landed,
                        $"视角 P{viewSeat} 下双方的卡应在 15s 内落到对应半边。实际视角 P{rig.Arena.ViewSeatForTest}，"
                        + $"我方（应在 Player1Area）={PathOf(rig.Arena.CardUIForTest(ownCard.UID))}，"
                        + $"对手（应在 Player2Area）={PathOf(rig.Arena.CardUIForTest(opponentCard.UID))}");
                }

                AssertLayout(1, card1, card2);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(2), "应能切到座位 2 视角");
                AssertLayout(2, card2, card1);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回座位 1 视角");
                AssertLayout(1, card1, card2);
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【2026-11-12 用户实测·切视角后全桌卡挤左上角】**切视角不得释放"悬停列表宿主"容器**。
        ///
        /// 现场（`logs/uwpro.log` 第二局，18:2x）：鼠标停在墓地区 ⇒ `TickPilePeek` 把墓地区
        /// `GraveyardZone` 记进 `_pilePeekHost`；按 F1/F2 走 `ResetViewStateForSeatSwitch`，
        /// 那里原写 `FreeNode(ref _pilePeekHost)` ⇒ **`QueueFree` 掉场景固定容器本身**。
        /// 下一帧补帧那份 `ApplySnapshot(forceAll:true)` 在 `RebuildGraveyardPart → UnmapCardsIn`
        /// 抛 `ObjectDisposedException: 'GraveyardZone'`，本帧重建在墓地那一步中断，
        /// 末尾 `ArrangeAll` / `SyncSmoothTargets` 全没跑 ⇒ **全桌卡留在默认位＝挤在界面左上角**；
        /// 下一份快照（让过）只重放脏分区、能走完排版 ⇒ 看起来"刷新正常"，
        /// 但容器已消失，于是"每按一次 F1/F2 就再错一次"。
        ///
        /// 断言口径用 `IsQueuedForDeletion()` 而不是 `IsInstanceValid`：headless 手泵帧
        /// **不执行 SceneTree 的删除队列**，`QueueFree` 过一秒仍 `IsInstanceValid == true`
        /// （同本文件开头"容器排版不触发 SORT_CHILDREN"那条环境天花板），只有"已排队释放"这一态可观测。
        /// </summary>
        public void TestView_切视角不得排队释放悬停列表的宿主容器()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                var grave = rig.Arena.GetNodeOrNull<GraveyardZone>("Player1Area/GraveyardZone");
                var asset = rig.Arena.GetNodeOrNull<Control>("Player1Area/AssetContainer");
                Assert.IsNotNull(grave, "前置条件：应有 Player1Area/GraveyardZone");
                Assert.IsNotNull(asset, "前置条件：应有 Player1Area/AssetContainer");

                // 复现"悬停列表已展开"：两个宿主都按 `TickPilePeek` 的真实写法记进去
                var hostField = typeof(ArenaOl).GetField("_pilePeekHost",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var insideField = typeof(ArenaOl).GetField("_pilePeekInside",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.IsNotNull(hostField, "契约：`_pilePeekHost` 字段必须存在（悬停列表宿主）");
                Assert.IsNotNull(insideField, "契约：`_pilePeekInside` 字段必须存在（悬停列表开合态）");
                hostField.SetValue(rig.Arena, grave);
                insideField.SetValue(rig.Arena, true);

                Assert.IsTrue(rig.Arena.SwitchViewSeat(2), "应能切到座位 2 视角（本地对局两条会话都在）");
                PumpArena(rig.Arena, 200);

                Assert.IsFalse(grave.IsQueuedForDeletion(),
                    "★切视角后墓地区容器被排队释放：后续快照重建会在 `UnmapCardsIn` 抛 ObjectDisposedException，"
                    + "整帧中断 ⇒ 全桌卡挤左上角（`_pilePeekHost` 是外部场景节点，只清引用不释放）");
                Assert.IsFalse(asset.IsQueuedForDeletion(),
                    "★资产区容器同理不得被排队释放（它也是 `_pilePeekHost` 的候选宿主）");
                Assert.IsNull(hostField.GetValue(rig.Arena), "切视角必须清空 `_pilePeekHost` 引用（与 CollapseHoverPeeks 同口径）");

                // 再切回去同样必须安全（原 BUG 每次切都炸）
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回视角 1");
                PumpArena(rig.Arena, 200);
                Assert.IsFalse(grave.IsQueuedForDeletion(), "★切回视角后墓地区容器仍不得被排队释放");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>节点是否挂在某容器之下（沿父链找，容忍中间多一层包装）。</summary>
        private static bool IsUnder(Node node, Node container)
        {
            if (node == null || container == null) return false;
            if (!GodotObject.IsInstanceValid(node) || !GodotObject.IsInstanceValid(container)) return false;
            for (var n = node.GetParent(); n != null; n = n.GetParent())
                if (n == container) return true;
            return false;
        }

        /// <summary>父链（诊断用）。</summary>
        private static string PathOf(Node node)
        {
            if (node == null || !GodotObject.IsInstanceValid(node)) return "<null>";
            var parts = new List<string>();
            for (var n = node; n != null; n = n.GetParent())
            {
                parts.Add(n.Name.ToString());
                if (parts.Count > 8) break;
            }
            parts.Reverse();
            return string.Join("/", parts);
        }

        // ==================== 辅助 ====================

        private static CardInstance FirstHandCard(Rig rig)
        {
            var hand = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.Hand, 1);
            if (hand == null) return null;
            foreach (var c in hand)
                if (c != null && !string.IsNullOrEmpty(c.UID)) return c;
            return null;
        }

        private static bool PumpUntilArena(ArenaOl arena, Func<bool> until, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                if (arena != null && GodotObject.IsInstanceValid(arena)) arena._Process(0.05);
                if (until != null && until()) return true;
                Thread.Sleep(2);
            }
            return until == null || until();
        }

        private static bool PumpUntil(Func<bool> until, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                if (until != null && until()) return true;
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        private static void PumpArena(ArenaOl arena, int ms) => PumpUntilArena(arena, null, ms);

        private static void CleanupStatic()
        {
            LocalMatchLauncher.StopIfRunning();
            LocalMatchLauncher.AutoEnterArena = true;
        }
    }
}
