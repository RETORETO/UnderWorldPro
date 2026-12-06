using System;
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
    /// 【2026-11-06·D2】**可达性探测**：端到端矩阵的前置取证。
    ///
    /// ## 为什么需要它
    /// 纯函数矩阵（`OpponentAnimMatrixTests`）能穷举 90 格"判据对不对"，
    /// 但它回答不了"这一格在真实对局里**能不能被造出来**"。
    /// 端到端矩阵要一格一格造状态，而很多桶对在规则上根本不存在
    /// （例如"秘社区 → 资产区"没有生产调用者）。在写 70 条端到端用例之前，
    /// 必须先用**真实服务端**问一遍：这 8 个桶各自能不能把一张手牌放进去。
    ///
    /// ## 判据
    /// 造完读 `card.CurrentZone` 与服务端桶里是否真有它 —— 不看返回值（`MoveXxx` 大多是 void，
    /// 且被拒绝时也可能静默）。本套件只**记录**，不做"必须成功"的断言，
    /// 因为它探的就是"哪些做不到"。
    ///
    /// 结果写进 `文档/设计/UI/对手区域动画规划.md` §7 的可达性表。
    /// </summary>
    public class ArenaBucketReachProbeTests : TestRunner
    {
        protected override bool CollectBetweenCases => true;

        private const ushort BasePort = 18997;

        private sealed class Rig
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
                LocalHostServer.StopIfRunning();
                LocalMatchLauncher.AutoEnterArena = PrevAutoEnterArena;
            }
        }

        private static Rig StartRig()
        {
            var rig = new Rig { PrevAutoEnterArena = LocalMatchLauncher.AutoEnterArena };
            LocalMatchLauncher.AutoEnterArena = false;
            try
            {
                Assert.IsTrue(LocalMatchLauncher.Start(out var error, null, BasePort),
                    $"本地对局应启动成功：{error}");
                rig.Launcher = LocalMatchLauncher.Instance;
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsWaitingDecks, 30000),
                    "双方应入房并停在「选择卡组」阶段");

                string deck = DeckSelection.ResolveDefault();
                Assert.IsFalse(string.IsNullOrEmpty(deck), "应能解析出一份默认卡组");
                Assert.IsTrue(rig.Launcher.SubmitDeckForSeat(1, deck, out var e1), $"座位1 提交卡组应成功：{e1}");
                PumpUntil(() => rig.Launcher.DeckStateOfSeat(1)?.DeckValid == true, 15000);
                Assert.IsTrue(rig.Launcher.SubmitDeckForSeat(2, deck, out var e2), $"座位2 提交卡组应成功：{e2}");
                Assert.IsTrue(PumpUntil(() => rig.Launcher.BothDecksReady, 15000), "两侧卡组都通过校验");
                Assert.IsTrue(rig.Launcher.BeginMatch(deck, deck, out var beginError), $"应可开始对局：{beginError}");
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000), "应进入对局");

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

                var room = LocalHostServer.Host?.Lobby?.GetRoom(rig.Launcher.RoomId);
                Assert.IsTrue(room != null, "大厅里应能按房间号找到本局房间");
                Assert.IsTrue(room.Match is MatchHost, "房间的对局宿主应是 MatchHost");
                rig.Host = (MatchHost)room.Match;
                return rig;
            }
            catch
            {
                rig.Dispose();
                throw;
            }
        }

        /// <summary>把一张卡放进目标桶 —— 全部走生产原语，不做任何状态伪造。</summary>
        private static bool PlaceIn(Rig rig, CardInstance card, string bucket, string areaUid)
        {
            var zm = rig.Host.Game.ZoneManager;
            switch (bucket)
            {
                case "手牌":     zm.MoveToHand(card, 1); break;
                case "牌库":     zm.MoveToDeckTop(card, 1); break;
                case "墓地":     zm.MoveToGraveyard(card, 1); break;
                case "争夺区":   zm.MoveToArea(card, areaUid, 1); break;
                case "资产区":   zm.MoveToAsset(card, 1); break;
                case "分数区":   zm.MoveToScore(card, 1); break;
                case "秘社区":   zm.MoveToCouncil(card, 1); break;
                case "堆叠":     zm.MoveToStack(card, 1); break;
                default: return false;
            }
            rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
            rig.Host.PushSnapshot();
            PumpArena(rig.Arena, 500);
            return true;
        }

        /// <summary>该桶在真实快照里是否真的出现了这张卡。</summary>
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
                case "秘社区": return card.CurrentZone == CardZone.CouncilZone;
                case "堆叠":   return card.CurrentZone == CardZone.Stack;
                default: return false;
            }
        }

        /// <summary>
        /// 逐个桶试着把一张手牌放进去，打印"能不能造出来 + 有没有渲染节点"。
        ///
        /// 断言只守一条底线（至少要有一半桶可达），因为本套件的产出是**表**，不是通过/失败。
        /// </summary>
        public void TestReach_八个桶逐个试放()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                var areas = rig.Host.Game.AreaManager?.GetOrderedAreaUids();
                Assert.IsTrue(areas != null && areas.Count > 0, "前置条件：应至少有一个地区");
                string areaUid = areas[0];

                string[] buckets = { "手牌", "牌库", "墓地", "争夺区", "资产区", "分数区", "秘社区", "堆叠" };
                int reachable = 0;

                foreach (string bucket in buckets)
                {
                    var card = FirstHandCard(rig);
                    if (card == null)
                    {
                        GD.Print($"[D2][可达] {bucket}: 跳过（手牌已空）");
                        continue;
                    }

                    string uid = card.UID;
                    PlaceIn(rig, card, bucket, areaUid);

                    bool ok = ActuallyIn(rig, card, bucket);
                    bool hasUi = rig.Arena.AnyCardUIForTest(uid) != null;
                    if (ok) reachable++;

                    GD.Print($"[D2][可达] {bucket}: 造出={ok} 服务端区={card.CurrentZone} "
                        + $"ZoneDetail={card.ZoneDetailId ?? "<null>"} 有节点={hasUi} "
                        + $"→ {(ok ? "可达" : "不可达")}");
                }

                GD.Print($"[D2][可达] 合计 {reachable}/{buckets.Length} 个桶可造出");
                Assert.IsTrue(reachable >= buckets.Length / 2,
                    $"至少一半桶应能通过生产原语造出（实得 {reachable}/{buckets.Length}）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// **往返**探测：A → B → A 能不能回到原状。
        ///
        /// 只有能往返的桶对才允许进端到端矩阵 —— 否则"造出 B 桶"这一步本身会污染下一格的起点，
        /// 让整张矩阵的失败无法归因到某一格。
        /// </summary>
        public void TestReach_桶对往返可复原()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                var areas = rig.Host.Game.AreaManager?.GetOrderedAreaUids();
                string areaUid = areas[0];

                string[] targets = { "牌库", "墓地", "争夺区", "资产区" };

                foreach (string to in targets)
                {
                    var card = FirstHandCard(rig);
                    if (card == null) break;

                    PlaceIn(rig, card, to, areaUid);
                    bool outOk = ActuallyIn(rig, card, to);

                    PlaceIn(rig, card, "手牌", areaUid);
                    bool backOk = ActuallyIn(rig, card, "手牌");

                    GD.Print($"[D2][往返] 手牌→{to}→手牌: 去={outOk} 回={backOk} "
                        + $"→ {(outOk && backOk ? "可往返" : "不可往返")}");
                }
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// **布局自检**：打印视口 / 战场根 / 各区域容器的全局矩形。
        ///
        /// 端到端矩阵的"逐帧位置采样"依赖容器坐标真实可信；如果 headless 下 anchor 不解析、
        /// 所有容器都塌到同一点，那么"位移 = 0"是**环境问题**而不是动画问题，
        /// 矩阵就必须换判据。这条用例存在的唯一目的就是先把这件事问清楚。
        /// </summary>
        public void TestReach_布局矩形自检()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                var vp = rig.Arena.GetViewport();
                GD.Print($"[D2][布局] 视口 rect={vp?.GetVisibleRect()} size={vp?.GetVisibleRect().Size} "
                    + $"window={DisplayServer.WindowGetSize()}");

                foreach (string name in new[]
                {
                    "Player1Area", "Player2Area",
                    "Player1Area/HandContainer", "Player1Area/AssetContainer",
                    "Player1Area/ScoreZone/CardContainer",
                })
                {
                    var n = rig.Arena.GetNodeOrNull<Control>(name);
                    GD.Print($"[D2][布局] {name}: 存在={n != null} rect={(n == null ? "n/a" : n.GetGlobalRect().ToString())}");
                }

                var slot = rig.Arena.AreaSlotForTest(rig.Host.Game.AreaManager.GetOrderedAreaUids()[0]);
                if (slot != null)
                    GD.Print($"[D2][布局] AreaSlot: rect={slot.GetGlobalRect()} "
                        + $"P1={slot.Player1Area?.GetGlobalRect()} P2={slot.Player2Area?.GetGlobalRect()}");

                GD.Print($"[D2][布局] ArenaOl: 自身rect={rig.Arena.GetGlobalRect()} 父={rig.Arena.GetParent()?.Name}");

                // 同一张卡逐区安放，打印"节点挂在哪个父容器、落在哪" ——
                // 端到端矩阵的位移判据能不能用，取决于这行数据。
                var card = FirstHandCard(rig);
                Assert.IsNotNull(card, "前置条件：应有手牌");
                string areaUid2 = rig.Host.Game.AreaManager.GetOrderedAreaUids()[0];

                foreach (string b in new[] { "手牌", "墓地", "争夺区", "资产区", "分数区", "牌库", "堆叠" })
                {
                    PlaceIn(rig, card, b, areaUid2);
                    var ui = rig.Arena.AnyCardUIForTest(card.UID);
                    string parent = ui?.GetParent()?.Name.ToString() ?? "<无节点>";
                    Vector2 pos = ui?.GlobalPosition ?? Vector2.Zero;
                    GD.Print($"[D2][落点] {b}: 服务端区={card.CurrentZone} 节点父={parent} "
                        + $"pos=({pos.X:F0},{pos.Y:F0}) 可见={ui?.IsVisibleInTree()} "
                        + $"父rect={(ui?.GetParent() as Control)?.GetGlobalRect()}");

                    // 堆叠锚点专项：`StackAnchorFor` 要求容器 rect 的宽高 > 1，否则返回 Zero
                    // ⇒ "入堆叠"会被静默跳过（没有飞行）。这里把整条链的 rect 打出来。
                    if (b == "堆叠")
                    {
                        foreach (string path in new[]
                        {
                            "StackPanel", "StackPanel/StackScroll", "StackPanel/StackScroll/StackContainer",
                        })
                        {
                            var n = rig.Arena.GetNodeOrNull<Control>(path);
                            GD.Print($"[D2][堆叠链] {path}: 存在={n != null} "
                                + $"rect={(n == null ? "n/a" : n.GetGlobalRect().ToString())} "
                                + $"可见={n?.IsVisibleInTree()} 子数={n?.GetChildCount()}");
                        }
                    }
                }
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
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
                LocalHostServer.Host?._Process(0.05);
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                if (arena != null && GodotObject.IsInstanceValid(arena)) arena._Process(0.05);
                if (until != null && until()) return true;
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        private static bool PumpUntil(Func<bool> until, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                LocalHostServer.Host?._Process(0.05);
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
            LocalHostServer.StopIfRunning();
            LocalMatchLauncher.AutoEnterArena = true;
        }
    }
}
