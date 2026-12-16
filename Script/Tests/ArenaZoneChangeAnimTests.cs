using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// 【2026-11-06·A6】"卡还在同一地区、但换到了另一半边"与"墓地 ⇄ 牌库"的端到端守门员。
    ///
    /// 用户本轮报的两条（都在真机复现过）：
    ///  ① 同一地区内夺控（`ControllerId` 1↔2）⇒ **UI 完全不刷新，角色留在原来的半边**；
    ///  ② 卡组 → 墓地有动画，**墓地 → 卡组没有**。
    ///
    /// ① 的根因不在动画层，而在 `PumpSnapshotQueue` 的门禁：
    ///    `SnapshotDiff.Moved/Changed` 都**不比 `ControllerId`**（公共契约，不动），
    ///    于是夺控产出的 `cmds` 为空；而零变化早退只判 `cmds.Count == 0` ⇒ 直接返回、整层不重建。
    ///    `CardVisualChange` 早就认这个字段，但它排在早退之后 ⇒ 永远用不上。
    ///    修复：早退条件加 `!animate`。本套件钉住"卡真的换了半边"，不钉实现细节，
    ///    这样将来把 `ControllerId` 挪进 `SnapshotDiff` 也不会误伤。
    ///
    /// ② 的是否成立必须实测：`DeckReturn` 走的是与"补起点"完全不同的通道
    ///    （旧节点整块交给 `CardFlyLayer`），任何一处早退（不可见 / 锚点为零 / 规划器不认）
    ///    都表现为"没有动画"且**没有任何报错**。
    ///
    /// 与 `ArenaDrawAnimTests` 同一套真实链路（内嵌服务端 → WebSocket → 客户端投影 → 战场），
    /// 只把动作换成"夺控"与"回牌库"。两条都是"服务端权威改状态 + 推快照"，
    /// 不做任何 UI 侧伪造 —— 手搓数据在这两个问题上会直接假绿。
    /// </summary>
    public class ArenaZoneChangeAnimTests : TestRunner
    {
        /// <summary>起真对局会创建内嵌服务端 + 两条会话 + 整套 UI；不排空终结会命中 Godot 终结竞态。</summary>
        protected override bool CollectBetweenCases => true;

        /// <summary>与 18987（ArenaDrawAnim）/ 18950 / 18981 等错开。</summary>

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
                LocalMatchLauncher.AutoEnterArena = PrevAutoEnterArena;
            }
        }

        private static Rig StartRig()
        {
            var rig = new Rig { PrevAutoEnterArena = LocalMatchLauncher.AutoEnterArena };
            LocalMatchLauncher.AutoEnterArena = false;   // 单测不能真切场景（会拆掉 TestsRunner 自己）
            try
            {
                Assert.IsTrue(LocalMatchLauncher.Start(out var error),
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

                var room = rig.Launcher.Host.Lobby.GetRoom(rig.Launcher.RoomId);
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
        /// 【问题①】同一地区内夺控：卡必须从"我方半边"搬到"对方半边"。
        ///
        /// 判据用**换父容器 + 上移**两条，不用"重建了节点"：将来若改成增量渲染，
        /// 节点可能被复用但位置仍必须换边 —— 那才是真正要保的语义。
        /// </summary>
        public void TestControl_同地区内夺控_必须换到另一半边()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                string areaUid = FirstAreaUid(rig);
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "前置条件：应至少有一个地区");

                var inst = FirstHandCard(rig, 1);
                Assert.IsNotNull(inst, "前置条件：座位1 应有手牌");

                // 服务端权威：手牌 → 争夺区（座1 控制）
                rig.Host.Game.ZoneManager.MoveToArea(inst, areaUid, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 1200);

                Assert.IsTrue(inst.CurrentZone == CardZone.AreaZone,
                    $"前置条件：服务端这张卡应已进争夺区（实际 {inst.CurrentZone} / 地区 {inst.ZoneDetailId}，目标 {areaUid}）");

                var ui = rig.Arena.CardUIForTest(inst.UID);
                Assert.IsNotNull(ui, "进争夺区后应渲染出卡 UI");

                var slot = rig.Arena.AreaSlotForTest(areaUid);
                Assert.IsNotNull(slot, "应能按地区 UID 找到槽位");
                Assert.AreEqual(1, rig.Arena.ViewSeatForTest,
                    "本用例的前提是视角＝座位1（非镜像），半边容器与座位一一对应");

                var parentBefore = ui.GetParent();
                Assert.IsTrue(ReferenceEquals(parentBefore, slot.Player1Area),
                    $"座1 控制的卡必须挂在座1 半边（实际 {parentBefore?.Name}）");
                GD.Print($"[A6][夺控前] uid={inst.UID} 服务端区={inst.CurrentZone} 控制者={inst.ControllerId} "
                    + $"parent={parentBefore.Name} pos=({ui.GlobalPosition.X:F0},{ui.GlobalPosition.Y:F0})");

                // 起点不只要"被规划出来"，还要"拿得到坐标"：`AddOriginPoses` 里 `!t.HasFromPose` 会静默跳过。
                // headless 下 `AreaSlot` 的 anchor 不跑帧 ⇒ 换半边前后的 `GlobalPosition` 相同
                // （上面两行日志都是 (250,837)），所以坐标位移**无法在这里验**；能验的是
                // "账本里有可信姿态" + "规划器产出了迁移"这两段，真机位移由你目视确认。
                Assert.IsTrue(
                    rig.Arena.TryLedgerPoseForTest(inst.StableId, out _, out _, out bool hasLedgerPose)
                    && hasLedgerPose,
                    "夺控前账本必须有这张卡的可信姿态（否则迁移虽产出，`HasFromPose=false` 会被静默跳过）");

                // 服务端权威：同地区内夺控（只改 ControllerId，卡不换区）
                rig.Host.Game.ZoneManager.ChangeController(inst, 2);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();

                // 【D1】夺控只有 `ControllerId` 变（`Zone`/`ZoneOwnerId`/`OwnerId` 全不变）。
                // 迁移规划器若按"归属座位"判桶，这里会产出 **0 条** ⇒ 卡没有起点、直接瞬移到另一半边。
                // 精确停在"本份快照已认出这条换半边"的那一刻：换半边动画 ~0.55s，
                // 固定 1200ms 的定时器会跨过它，把"有没有起点"整件事测掉。
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.LastZoneChangesForTest > 0, 15000),
                    "同区夺控必须产出一条普通换区迁移（`LastZoneChangesForTest` 为 0 ⇒ "
                    + "规划器按归属座位判桶，看不到'换了半边'，卡会瞬移而不是飞过去）");
                PumpArena(rig.Arena, 900);   // 让位移走完，下面比终点

                var ui2 = rig.Arena.CardUIForTest(inst.UID);
                Assert.IsNotNull(ui2, "夺控后卡 UI 仍必须在册（不得整张消失）");
                var parentAfter = ui2.GetParent();
                GD.Print($"[A6][夺控后] uid={inst.UID} 服务端控制者={inst.ControllerId} "
                    + $"parent={parentAfter?.Name} pos=({ui2.GlobalPosition.X:F0},{ui2.GlobalPosition.Y:F0})");

                // `RebuildAreas` 是全量重建：槽位节点会被换新，所以必须**重新取一次** slot
                // （拿旧引用比 `ReferenceEquals` 会假红 —— 本套件第一版就是这么红的）
                var slotAfter = rig.Arena.AreaSlotForTest(areaUid);
                Assert.IsNotNull(slotAfter, "夺控后仍应能按地区 UID 找到槽位");
                Assert.IsTrue(ReferenceEquals(parentAfter, slotAfter.Player2Area),
                    "夺控后卡必须换到**对方的半边容器**：`SnapshotDiff` 不比 `ControllerId` ⇒ 零变化早退若只看 "
                    + "`cmds.Count == 0`，整层不重建，卡会一直留在我方半边（用户报的原状）");
                Assert.IsTrue(!ReferenceEquals(parentBefore, parentAfter),
                    "两个半边容器必须是不同节点（同节点意味着卡根本没动）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【问题②】墓地 → 牌库必须交给飞行层（`DeckReturn` → `CardFlyLayer.Adopt`）。
        ///
        /// 这条通道与"补起点"完全不同：新快照里那张卡在牌库中只是 `hidden_` 占位、**没有卡节点**，
        /// 所以只能把**旧节点**整块飞向牌堆。任何一处早退（不可见 / 锚点为零 / 规划器不认）
        /// 的表现都是"卡直接消失、什么都不播"，且不报错。
        /// </summary>
        public void TestReturn_墓地回牌库_必须交给飞行层()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                var inst = FirstHandCard(rig, 1);
                Assert.IsNotNull(inst, "前置条件：座位1 应有手牌");

                // 手牌 → 墓地（正向对照：用户已确认这个方向有动画）
                rig.Host.Game.ZoneManager.MoveToGraveyard(inst, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 1200);
                Assert.IsTrue(inst.CurrentZone == CardZone.Graveyard,
                    $"前置条件：服务端这张卡应已进墓地（实际 {inst.CurrentZone}）");
                Assert.IsNotNull(rig.Arena.AnyCardUIForTest(inst.UID), "前置条件：墓地里的卡应有 UI 节点");
                GD.Print($"[A6][回牌库前] uid={inst.UID} 服务端区={inst.CurrentZone} "
                    + $"UI={(rig.Arena.AnyCardUIForTest(inst.UID) as Control)?.GlobalPosition}");

                // 墓地 → 牌库
                rig.Host.Game.ZoneManager.MoveToDeckTop(inst, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();

                Assert.IsTrue(
                    PumpUntilArena(rig.Arena, () => rig.Arena.LastDeckReturnsForTest > 0, 15000),
                    "墓地 → 牌库必须交给飞行层（`LastDeckReturnsForTest` 为 0 ⇒ 卡凭空消失、没有动画）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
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
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                if (arena != null && GodotObject.IsInstanceValid(arena))
                {
                    arena._Process(0.05);
                    // 同步测试循环不会推进子节点。带入场选择的卡（如冥想者）必须
                    // 等飞行和翻面完成，才能继续消费下一份夺控快照。
                    var layer = arena.GetNodeOrNull<CardFlyLayer>("CardFlyLayer");
                    if (layer?.ActiveCount > 0) layer._Process(0.05);
                    if (arena.SnapshotPendingForTest)
                        foreach (var node in arena.FindChildren("*", "Control", true, false))
                            if ((node is CardUI or CouncilCardUI) && node.IsProcessing() && node.CanProcess())
                                node._Process(0.05);
                }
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
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                if (until != null && until()) return true;
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        /// <summary>
        /// 【转变·2026-11-27 用户复报】"现在依然没有动画展示，并且卡图也没有旋转"。
        ///
        /// 前两轮都在 UI 层找"动画为什么没播"，却从没在**真实链路**上验过最基本的一件事：
        /// 场上那座 `CardUI` 的 `IsInverted` 到底有没有被置上。本用例走与夺控/回牌库同一条链路
        /// （内嵌服务端 → WebSocket → 客户端投影 → `SetupCardUI`），只把动作换成"转变"：
        ///   ① 未转变：`IsInverted=false`、卡图 0°；
        ///   ② 服务端 `TransformCard` + 推快照：`IsInverted=true`、卡图目标 180°、卡体仍 0°；
        ///   ③ 过渡：卡图角必须经过中间值（逐帧插值）；一帧到 180 就是瞬置。
        ///
        /// 判据只读 UI 自身状态，不碰服务端规则 —— 失败即"UI 没收到转变"，
        /// 通过而真机仍不转 ⇒ 问题在跑的是旧包（Web 导出未更新 / 浏览器缓存旧 pck）。
        /// </summary>
        public void TestTransform_真实对局转变后卡图必须倒置且走过渡()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                string areaUid = FirstAreaUid(rig);
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "前置条件：应至少有一个地区");

                var tpl = CardTemplateLookup.ResolveByUid("JZ065_gelitehehansaier");
                Assert.IsNotNull(tpl, "JZ065 模板应可解析");

                var inst = rig.Host.Game.CardManager.CreateCardInstance(tpl, 1);
                Assert.IsNotNull(inst, "应能造出 JZ065 实例");
                rig.Host.Game.ZoneManager.MoveToArea(inst, areaUid, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 1500);

                var uiBefore = rig.Arena.CardUIForTest(inst.UID);
                Assert.IsNotNull(uiBefore, "JZ065 进争夺区后应渲染出卡 UI");
                Assert.IsFalse(uiBefore.IsInverted,
                    "前置：未转变时 `IsInverted` 必须为 false（否则后面判不出'转变有没有生效'）");

                // 前置：先挂两张封印。JZ065 的替代面是「持续：防御力＝其上封印的牌数」，
                // 裸转变（封印 0 张）⇒ 防御 0 ⇒ 服务端立刻判死亡进墓地，测不到 UI 倒置。
                // 两张（<3）不会触发「封印三张⇒转变」，正合"手动控制转变时点"。
                for (int i = 1; i <= 2; i++)
                {
                    var fodder = rig.Host.Game.CardManager.CreateCardInstance(
                        JzWmFixture.Probe($"e2e_seal_{i}", "人类"), 1);
                    rig.Host.Game.ZoneManager.MoveToHand(fodder, 1);
                    Assert.IsTrue(rig.Host.Game.TurnManager.SealCard(fodder, inst),
                        $"第 {i} 张封印应成功（替代面防御力来自封印数，0 张会直接死亡）");
                }
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 800);
                Assert.IsFalse(inst.IsTransformed, "前置：两张封印不得触发转变（阈值是三张）");

                var form = CardTemplateLookup.ResolveAlternateForm(tpl);
                Assert.IsNotNull(form, "JZ065 应能解析出替代形态");
                Assert.IsTrue(rig.Host.Game.CardManager.TransformCard(inst, form),
                    "服务端转变应成功（替代形态模板存在）");
                Assert.IsTrue(inst.IsTransformed, "前置：服务端实例已进入转变面");
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();

                // 用 1/60 的步长逐帧泵：`StepFactor(0.11, 1/60)=0.11`（每帧 11%），
                // 约 40 帧收敛 ⇒ 中间值一定落在采样窗口里。若一帧就到 180，说明被瞬置。
                bool sawInverted = false, sawMid = false;
                float maxDeg = 0f;
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 8000)
                {
                    LocalMatchLauncher.Instance?.PumpOnce(1.0 / 60.0);
                    if (rig.Arena != null && GodotObject.IsInstanceValid(rig.Arena))
                        rig.Arena._Process(1.0 / 60.0);

                    var u = rig.Arena.CardUIForTest(inst.UID);
                    if (u != null)
                    {
                        // headless 不跑子节点 `_Process`（见 `.workbuddy/memory/ARCHIVE.md` 的"headless 天花板"），
                        // 卡图角只会在手动泵帧时才推进 —— 真机上由引擎每帧驱动，这一行就是那件事的替身。
                        u._Process(1.0 / 60.0);
                        if (u.IsInverted) sawInverted = true;
                        float degNow = u.ArtNodeRotationDeg;
                        if (degNow > maxDeg) maxDeg = degNow;
                        if (degNow > 2f && degNow < 178f) sawMid = true;
                        if (u.IsInverted && Mathf.Abs(degNow - 180f) < 0.5f) break;
                    }
                    Thread.Sleep(2);
                }

                var ui = rig.Arena.CardUIForTest(inst.UID);
                Assert.IsNotNull(ui, "转变后卡 UI 仍必须在册（不得整张消失）");
                Assert.IsTrue(sawInverted,
                    "★转变后 `CardUI.IsInverted` 必须真的被置上 —— 这是卡图倒置与转动动画的唯一开关；"
                    + "为 false 说明客户端投影的 `IsTransformed` 没传到 UI 收口 `SetupCardUI`");
                Assert.IsTrue(Mathf.Abs(ui.ArtRotationDeg - 180f) < 0.5f,
                    $"★卡图目标角必须是 180°（实得 {ui.ArtRotationDeg}）");
                Assert.IsTrue(Mathf.Abs(ui.RotationDegrees) < 0.5f,
                    $"★卡体必须仍是 0°（实得 {ui.RotationDegrees}）—— 卡上其它元素要正立可读");
                Assert.IsTrue(sawMid,
                    $"★卡图角必须经过中间值（本次最大 {maxDeg:F1}°）—— 只出现 0 或 180 说明是瞬置而不是过渡");
                Assert.IsTrue(Mathf.Abs(maxDeg - 180f) < 1f,
                    $"★过渡必须收敛到 180（本次最大 {maxDeg:F1}°）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        private static void PumpArena(ArenaOl arena, int ms) => PumpUntilArena(arena, null, ms);

        private static void CleanupStatic()
        {
            LocalMatchLauncher.StopIfRunning();
            LocalMatchLauncher.AutoEnterArena = true;
        }
    }
}
