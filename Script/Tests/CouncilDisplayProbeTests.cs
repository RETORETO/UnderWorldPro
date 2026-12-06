using System;
using System.Diagnostics;
using System.Threading;
using Godot;
using Script.Enums;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【批4·第5条】**秘社区整块空白**的端到端守门。
    ///
    /// 用户原话：「当前版本秘社无法显示」→ 口径澄清后是「**对局里秘社区整块空白**」。
    ///
    /// ## 为什么必须端到端
    /// 这条链路有四跳，任何一跳断了，界面上看到的都是同一片空白，靠读代码无法区分：
    ///   ① 服务端 `SetupCouncils` 把秘社卡实例化并 `MoveToCouncil`；
    ///   ② `ZoneManager.ToSnapshot` 的 `ExportBucket(CouncilZone, pid)` 把它写进快照；
    ///   ③ 客户端 `NetClientCardManager.RebuildFromRef` 用 `TemplateUid` 解析出 `CouncilCardData`
    ///      （解析失败 ⇒ 实例直接 `null` ⇒ 桶里没有它）；
    ///   ④ `ArenaOl.RebuildCouncils` 渲染成 `CouncilCardUI` 节点
    ///      （它的两个前置闸：`_councilUIScene != null`、`inst.CouncilTemplate != null`）。
    ///
    /// 所以本套件用**真实本地对局**（真服务端 + 真快照 + 真 Arena 场景）跑一遍，
    /// 对四跳各打一条探针日志，再断言用户能看见的那一条：**双方秘社容器里必须各有 ≥1 个
    /// `CouncilCardUI` 子节点**。
    ///
    /// 反证记录（2026-11-12 首次跑）：修前 `服务端=1 张 / 有节点=False`，即 ①②成立而 ③④之间断了。
    /// </summary>
    public class CouncilDisplayProbeTests : TestRunner
    {
        protected override bool CollectBetweenCases => true;

        private const ushort BasePort = 19021;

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

        /// <summary>起一局真实本地对局并挂上 Arena 场景（与 `ArenaBucketReachProbeTests` 同一套脚手架）。</summary>
        private static Rig StartRig(string deckPath = null)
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

                string deck = string.IsNullOrEmpty(deckPath) ? DeckSelection.ResolveDefault() : deckPath;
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
                PumpArena(rig.Arena, 600);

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

        /// <summary>服务端桶里这张卡是否真有 `CouncilCardData` 模板（解析失败的话 UI 层必然 `continue`）。</summary>
        private static string DescribeServerCouncil(Rig rig, int playerId)
        {
            var list = rig.Host.Game.ZoneManager?.GetZoneCards(CardZone.CouncilZone, playerId);
            if (list == null) return "桶=null";
            int withTmpl = 0;
            foreach (var c in list) if (c != null && c.CouncilTemplate != null) withTmpl++;
            return $"张数={list.Count} 有模板={withTmpl}";
        }

        /// <summary>客户端投影里的同一条桶（第 ③ 跳：快照→实例重建）。</summary>
        private static string DescribeClientCouncil(Rig rig, int playerId)
        {
            var seat = playerId == 1 ? rig.Launcher.Seat1 : rig.Launcher.Seat2;
            var zone = ((IMatchClientView)seat)?.ClientZoneManager;
            if (zone == null) return "客户端ZoneManager=null";
            var list = zone.GetZoneCards(CardZone.CouncilZone, playerId);
            if (list == null) return "桶=null";
            int withTmpl = 0;
            foreach (var c in list) if (c != null && c.CouncilTemplate != null) withTmpl++;
            return $"张数={list.Count} 有模板={withTmpl}";
        }

        /// <summary>秘社容器里实际挂出来的 `CouncilCardUI` 节点数（第 ④ 跳：用户能看见的那一层）。</summary>
        private static int CouncilUiCount(Rig rig, int playerId)
        {
            var container = rig.Arena.GetNodeOrNull<Control>(
                playerId == 1 ? "Player1Area/CouncilContainer" : "Player2Area/CouncilContainer");
            if (container == null) return -1;
            int n = 0;
            foreach (Node child in container.GetChildren())
                if (child is CouncilCardUI ui && GodotObject.IsInstanceValid(ui)) n++;
            return n;
        }

        /// <summary>
        /// 【用户可见契约】开局后双方秘社区都必须渲染出秘社卡。
        ///
        /// 这是"整块空白"的唯一可断言形态：不看中间任何一跳的返回值，只看容器里有没有节点。
        /// 四跳探针同时打印，失败时能直接指出断在哪。
        /// </summary>
        public void TestCouncil_开局后双方秘社区都必须有渲染节点()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                var scene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CouncilCardUI.tscn");
                GD.Print($"[秘社探针] CouncilCardUI.tscn 可加载={scene != null}");

                for (int p = 1; p <= 2; p++)
                {
                    GD.Print($"[秘社探针] P{p} 服务端 {DescribeServerCouncil(rig, p)}"
                             + $" · 客户端 {DescribeClientCouncil(rig, p)}"
                             + $" · UI 节点={CouncilUiCount(rig, p)}");
                }

                int n1 = CouncilUiCount(rig, 1);
                int n2 = CouncilUiCount(rig, 2);
                Assert.IsTrue(n1 >= 1, $"本方秘社区应渲染出秘社卡（实得 {n1} 个节点）");
                Assert.IsTrue(n2 >= 1, $"对手秘社区应渲染出秘社卡（实得 {n2} 个节点）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【用户报障用例·2026-11-12】用**用户实际那份卡组**（`默认对局卡组.json`，秘社＝JC009「秘社」）
        /// 开局，断言双方秘社区都要渲染出卡。
        ///
        /// 与上一条并列而不是合并：`ResolveDefault()` 取的是"上次使用"的卡组（`user://online_client.cfg`），
        /// 机器不同结果就不同 —— 报障复现必须钉住**具体卡组文件**，否则跑绿了也不知道绿的是哪一份。
        /// </summary>
        public void TestCouncil_用户卡组JC009开局也必须渲染()
        {
            const string UserDeck = "res://Decks/默认对局卡组.json";
            Assert.IsTrue(ResourceLoader.Exists(UserDeck), $"用户卡组应存在：{UserDeck}");

            Rig rig = null;
            try
            {
                rig = StartRig(UserDeck);
                for (int p = 1; p <= 2; p++)
                    GD.Print($"[秘社探针·JC009] P{p} 服务端 {DescribeServerCouncil(rig, p)}"
                             + $" · 客户端 {DescribeClientCouncil(rig, p)}"
                             + $" · UI 节点={CouncilUiCount(rig, p)}");

                int n1 = CouncilUiCount(rig, 1);
                int n2 = CouncilUiCount(rig, 2);
                Assert.IsTrue(n1 >= 1, $"JC009 卡组：本方秘社区应渲染出秘社卡（实得 {n1} 个节点）");
                Assert.IsTrue(n2 >= 1, $"JC009 卡组：对手秘社区应渲染出秘社卡（实得 {n2} 个节点）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【几何取证】秘社卡画出来的**位置**必须在秘社容器里。
        ///
        /// 「节点存在但界面完全没东西」只有两种可能：被遮挡，或画到了看不见的地方。
        /// headless 看不见像素，但看得见几何 —— 于是这里直接断言：
        ///   · `Visible` / `Modulate.A` / `Scale` 不能是"不可见态"；
        ///   · 卡的中心点必须落在容器矩形（外扩半张卡）内。
        /// 索引/容器坐标口径混用（本地坐标当全局用）会立刻把中心点甩到屏幕外，本用例即红。
        /// </summary>
        public void TestCouncil_秘社卡的几何必须落在秘社容器内()
        {
            Rig rig = null;
            try
            {
                rig = StartRig("res://Decks/默认对局卡组.json");
                for (int p = 1; p <= 2; p++)
                {
                    var container = rig.Arena.GetNodeOrNull<Control>(
                        p == 1 ? "Player1Area/CouncilContainer" : "Player2Area/CouncilContainer");
                    Assert.IsTrue(container != null, $"P{p} 应有秘社容器节点");

                    var ui = FirstCouncilUi(rig, p);
                    Assert.IsTrue(ui != null, $"P{p} 秘社容器里应有 CouncilCardUI 节点");

                    var cRect = container.GetGlobalRect();
                    var uRect = ui.GetGlobalRect();
                    var center = uRect.Position + uRect.Size * 0.5f;
                    GD.Print($"[秘社几何] P{p} 容器={cRect} 卡={uRect} 中心={center} "
                             + $"Visible={ui.Visible} Modulate={ui.Modulate} Scale={ui.Scale}");

                    Assert.IsTrue(ui.Visible, $"P{p} 秘社卡应可见");
                    Assert.IsTrue(ui.Modulate.A > 0.01f, $"P{p} 秘社卡不透明度应大于 0（实得 {ui.Modulate.A}）");
                    Assert.IsTrue(ui.Scale.X > 0.01f && ui.Scale.Y > 0.01f,
                        $"P{p} 秘社卡缩放应为正（实得 {ui.Scale}）");

                    // 外扩半张卡：卡比容器大是正常的（容器 100×140 / 卡 140×196），只要中心还在容器内，
                    // 视觉上就必然有可见部分压在秘社区上。
                    Assert.IsTrue(cRect.HasPoint(center),
                        $"P{p} 秘社卡中心 {center} 应落在容器 {cRect} 内（画到区域外＝界面上一片空白）");
                }
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【数据层守门】`Cards/Data/CouncilCards` 下的每一张 `.tres` 都必须能作为
        /// `CouncilCardData` 被加载，且带 `CardName` 与 `UID`。
        ///
        /// 为什么单独守这一条：秘社卡是**每位玩家只有一张**的独有结构，任何一张数据不合格
        /// （脚本类型没挂上 / 缺 UID）导致 `ResourceLoader.Load<CouncilCardData>` 返回 null 时，
        /// `GameInitializer.SetupCouncils` 只会打一行 `❌ 加载秘社失败` 就 continue，
        /// 玩家的秘社区于是**一张卡都没有**——界面上就是用户报的「整块空白」。
        /// 这条链路没有任何规则侧的兜底，只能靠数据守门。
        ///
        /// 注意**不守** `CardImagePath`：卡图由 `CardArtWebpTests` 统一守（2026-11-14 起
        /// 秘社卡图已全部配齐，白名单为空），在这里重复断言只会把同一件事报两遍。
        /// </summary>
        public void TestCouncil_每张秘社数据都必须能作为CouncilCardData加载()
        {
            var paths = Script.IO.ResourceDirScan.TresRecursive("res://Cards/Data/CouncilCards");
            Assert.IsTrue(paths.Count > 0, "应能扫描到秘社卡数据（路径或递归规则有问题）");

            var bad = new System.Collections.Generic.List<string>();
            int noArt = 0;
            foreach (var p in paths)
            {
                var tmpl = ResourceLoader.Load<Script.Data.Cards.CouncilCardData>(p);
                if (tmpl == null) { bad.Add($"{p}：加载不到 CouncilCardData"); continue; }
                if (string.IsNullOrWhiteSpace(tmpl.CardName)) bad.Add($"{p}：CardName 为空");
                if (string.IsNullOrWhiteSpace(tmpl.UID)) bad.Add($"{p}：UID 为空");
                if (string.IsNullOrWhiteSpace(tmpl.CardImagePath)) noArt++;
            }

            GD.Print($"[秘社探针] 数据扫描 {paths.Count} 张，异常 {bad.Count} 张，缺卡图 {noArt} 张（应为 0）");
            foreach (var b in bad) GD.Print($"[秘社探针] ✗ {b}");

            Assert.AreEqual(0, bad.Count,
                "秘社数据必须全部可加载且带卡名/UID：" + string.Join("；", bad));
        }

        /// <summary>秘社容器里的第一张 `CouncilCardUI`（没有则 null）。</summary>
        private static CouncilCardUI FirstCouncilUi(Rig rig, int playerId)
        {
            var container = rig.Arena.GetNodeOrNull<Control>(
                playerId == 1 ? "Player1Area/CouncilContainer" : "Player2Area/CouncilContainer");
            if (container == null) return null;
            foreach (Node child in container.GetChildren())
                if (child is CouncilCardUI ui && GodotObject.IsInstanceValid(ui)) return ui;
            return null;
        }

        // ==================== 辅助（与 ArenaBucketReachProbeTests 同源） ====================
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
