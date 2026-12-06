using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using Godot;
using Script.Enums;
using Script.IO;
using Script.Net.Godot;
using Script.Net.Lobby;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【B-1/B-2 取证】对手区域的"卡归哪半边"与"回牌库落点"必须可复现地取一次证，再动代码。
    ///
    /// 背景：`ArenaOl` 的两处争夺区归属写成 `inst.ControllerId == 1 ? 1 : 2`，
    /// 而 `CardInstance` 声明了唯一口径 `EffectiveControllerId => ControllerId > 0 ? ControllerId : OwnerId`。
    /// 若 `ControllerId == 0`（合法状态：`WorldDeckManager:125` 会清 0，`ChangeController` 只接受 >0），
    /// 这张卡会被折成"座位 2" ⇒ 画到对手半边，动画终点也跟着错。
    ///
    /// 本套件的两个用例**期望的是修复后的行为**，所以在修复前应当**红**（这就是取证结论）。
    /// 修复后转绿，即为守门员。
    ///
    /// 真实链路（内嵌服务端 → WebSocket → 客户端投影 → 战场），不做 UI 侧伪造。
    /// </summary>
    public class OpponentSeatProbeTests : TestRunner
    {
        /// <summary>起真对局会创建内嵌服务端与整套 UI；不排空终结会命中 Godot 终结竞态。</summary>
        protected override bool CollectBetweenCases => true;

        /// <summary>与其它端到端套件的端口错开。</summary>
        private const ushort BasePort = 18991;

        // ==================== 装配 ====================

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

        private static Rig StartRig(ushort port)
        {
            var rig = new Rig { PrevAutoEnterArena = LocalMatchLauncher.AutoEnterArena };
            LocalMatchLauncher.AutoEnterArena = false;
            try
            {
                Assert.IsTrue(LocalMatchLauncher.Start(out var error, null, port),
                    $"本地对局应启动成功：{error}");
                rig.Launcher = LocalMatchLauncher.Instance;
                Assert.IsTrue(rig.Launcher != null, "启动后应存在启动器实例");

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

        // ==================== 用例 ====================

        /// <summary>
        /// 【B-1 取证】争夺区的卡 `ControllerId == 0`、`OwnerId == 1` 时，必须落在**座位 1 的半边**。
        ///
        /// 现有写法 `ControllerId == 1 ? 1 : 2` 会把它折成座位 2 ⇒ 本用例会红。
        /// 判据用"父容器引用"，不用坐标（headless 下 `AreaSlot` 的 anchor 布局不跑）。
        /// </summary>
        public void TestProbe_控制者为0的争夺区卡_必须落在归属座位半边()
        {
            Rig rig = null;
            try
            {
                rig = StartRig(BasePort);

                string areaUid = FirstAreaUid(rig);
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "前置条件：应至少有一个地区");

                var inst = FirstHandCard(rig, 1);
                Assert.IsNotNull(inst, "前置条件：座位1 应有手牌");

                rig.Host.Game.ZoneManager.MoveToArea(inst, areaUid, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 1200);

                Assert.IsTrue(inst.CurrentZone == CardZone.AreaZone,
                    $"前置条件：这张卡应已进争夺区（实际 {inst.CurrentZone}）");
                Assert.AreEqual(1, rig.Arena.ViewSeatForTest,
                    "本用例的前提是视角＝座位1（非镜像）");

                var slot0 = rig.Arena.AreaSlotForTest(areaUid);
                Assert.IsNotNull(slot0, "应能按地区 UID 找到槽位");
                var ui0 = rig.Arena.CardUIForTest(inst.UID);
                Assert.IsNotNull(ui0, "进争夺区后应渲染出卡 UI");
                GD.Print($"[B1][基线] uid={inst.UID} 控制者={inst.ControllerId} 归属={inst.OwnerId} "
                    + $"有效控制者={inst.EffectiveControllerId} parent={ui0.GetParent()?.Name}");
                Assert.IsTrue(ReferenceEquals(ui0.GetParent(), slot0.Player1Area),
                    "基线：控制者=1 时应在本方（Player1Area）半边");

                // —— 取证点：把控制者清 0（合法状态），归属仍是座位 1 ——
                inst.ControllerId = 0;
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 1200);

                var slot1 = rig.Arena.AreaSlotForTest(areaUid);   // 槽位每份快照全量重建，必须重取
                Assert.IsNotNull(slot1, "控制者清 0 后仍应能按地区 UID 找到槽位");
                var ui1 = rig.Arena.CardUIForTest(inst.UID);
                Assert.IsNotNull(ui1, "控制者清 0 后卡 UI 仍必须在册（不得整张消失）");

                var parent = ui1.GetParent();
                GD.Print($"[B1][取证] uid={inst.UID} 服务端 控制者={inst.ControllerId} 归属={inst.OwnerId} "
                    + $"有效控制者={inst.EffectiveControllerId} parent={parent?.Name} "
                    + $"pos=({ui1.GlobalPosition.X:F0},{ui1.GlobalPosition.Y:F0})");

                Assert.IsTrue(ReferenceEquals(parent, slot1.Player1Area),
                    "控制者=0 且归属座位1 的卡必须留在**本方半边**（`EffectiveControllerId` 的唯一口径）；"
                    + $"实际挂在 {parent?.Name} ⇒ `ControllerId == 1 ? 1 : 2` 把它折成了座位 2");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【B-2 取证】`DeckAnchorFor(-1)` 不得回落到世界牌堆。
        ///
        /// 座位无法归属（`CardZoneSeat.Of` 返回 -1）时，落点应当是"不播"，
        /// 而不是飞到画面另一侧的世界牌堆 —— 后者会让卡"飞错地方然后消失"，且不报错。
        /// </summary>
        public void TestProbe_座位无法归属时_回牌库落点不得是世界牌堆()
        {
            Rig rig = null;
            try
            {
                rig = StartRig(BasePort);

                var size = new Vector2(CardLayoutHelper.DECK_CARD_WIDTH, CardLayoutHelper.DECK_CARD_HEIGHT);
                var anchorUnknown = InvokeDeckAnchor(rig.Arena, -1, size);
                var worldAnchor = InvokeWorldDeckAnchor(rig.Arena, size);

                GD.Print($"[B2][取证] DeckAnchorFor(-1)=({anchorUnknown.X:F0},{anchorUnknown.Y:F0}) "
                    + $"世界牌堆锚点=({worldAnchor.X:F0},{worldAnchor.Y:F0})");

                Assert.IsTrue(anchorUnknown == Vector2.Zero,
                    "座位=-1 时必须返回 Zero（放弃本张）：旧实现回落到世界牌堆，"
                    + $"实测锚点 (70,480) 与世界牌堆完全相同 ⇒ 玩家牌库的卡会横跨战场飞向地区牌堆然后消失");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 反射取证（私有方法不改签名也能取到当前行为） ====================

        private static Vector2 InvokeDeckAnchor(ArenaOl arena, int seat, Vector2 size)
        {
            var m = typeof(ArenaOl).GetMethod("DeckAnchorFor", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(m, "应有 DeckAnchorFor 私有方法（取证前提）");
            return (Vector2)m.Invoke(arena, new object[] { seat, size });
        }

        private static Vector2 InvokeWorldDeckAnchor(ArenaOl arena, Vector2 size)
        {
            var f = typeof(ArenaOl).GetField("_worldDeckZone", BindingFlags.Instance | BindingFlags.NonPublic);
            var pile = f?.GetValue(arena) as Control;
            Assert.IsNotNull(pile, "战场应有世界牌堆面板（取证前提）");
            var m = typeof(ArenaOl).GetMethod("FlyAnchorFor", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(m, "应有 FlyAnchorFor 私有静态方法（取证前提）");
            return (Vector2)m.Invoke(null, new object[] { pile, size });
        }

        // ==================== 辅助 ====================

        private static string FirstAreaUid(Rig rig)
        {
            try
            {
                var uids = rig.Host.Game.AreaManager?.GetOrderedAreaUids();
                if (uids == null || uids.Count == 0) return null;
                return uids[0];
            }
            catch { return null; }
        }

        private static Script.Game.Entities.CardInstance FirstHandCard(Rig rig, int seat)
        {
            var hand = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.Hand, seat);
            if (hand == null) return null;
            foreach (var c in hand)
                if (c != null && !string.IsNullOrEmpty(c.UID)) return c;
            return null;
        }

        // ==================== 泵（单测同步执行，引擎不会自己跑帧） ====================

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
