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
    /// 【2026-11-06·C1 取证】"卡a 从手牌结附到卡b，随后卡b 进入另一个地区"时，
    /// 用户观察到附属卡**从手牌位置飞向新地区**（而不是跟着宿主从旧地区过去）。
    ///
    /// ## 怀疑的两条链路（都要用数据区分，不许猜）
    ///  · ① **账本记了飞行起点**：`WriteLedgerEntry` 对"有可见节点"的卡直读 `GlobalPosition`，
    ///    而 cat-2 折叠过渡（B3 修正后）刻意把节点**留在起点**、靠 `TargetPosition` 慢慢归位
    ///    ⇒ 折叠那几帧里节点位置≈手牌位，账本就把"手牌位"记成了这张卡的上一帧姿态；
    ///  · ② **起点表按 uid 抓中途位置**：`CaptureSnapshotPositions` 只排除拖拽/冻结，
    ///    仍在折叠淡出中的节点会被抓成起点 ⇒ 下一份快照若宿主换区，这条中途位置就成了起飞点。
    ///
    /// 两者都会让"从宿主体内/宿主身边"变成"从手牌"。判据统一：
    /// **宿主换区之后，附属卡的节点绝不允许出现在手牌位附近。**
    /// </summary>
    public class ArenaAttachMoveProbeTests : TestRunner
    {
        protected override bool CollectBetweenCases => true;

        private const ushort BasePort = 18995;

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

                // 【2026-12-05】与 `OpponentAttachAnimTests.StartRig` 同一处修复：换牌阶段挂着的
                // 「调度手牌多选」窗会让 `TickSnapshotAndChoices` 抑制快照消费 ⇒ 结附帧不入账，
                // `LastAttachHides` 恒 0（用例的前置断言就会红）。先把换牌交掉、泵到窗口清空。
                rig.Host.Game?.PlayerActionService?.MulliganReport(1, null);
                rig.Host.Game?.PlayerActionService?.MulliganReport(2, null);
                PumpUntilArena(rig.Arena,
                    () => rig.Arena.AwaitingChoicePresentationCountForTest == 0, 8000);

                return rig;
            }
            catch
            {
                rig.Dispose();
                throw;
            }
        }

        // ==================== 用例 ====================

        /// <summary>结附后**立刻**让宿主换地区（折叠过渡还没走完）—— 用户最可能撞上的时序。</summary>
        public void TestAttachMove_结附后立刻换地区_附属不得从手牌起飞()
            => RunAttachMove(waitAfterAttachMs: 0, assertNodeIsAwayFromHand: false);

        /// <summary>结附动画走完之后再让宿主换地区 —— 用来区分"折叠中途"与"折叠已完成"两种成因。</summary>
        public void TestAttachMove_结附动画走完后换地区_附属不得从手牌起飞()
            => RunAttachMove(waitAfterAttachMs: 1800, assertNodeIsAwayFromHand: true);

        /// <param name="assertNodeIsAwayFromHand">
        /// 是否断言"节点首帧必须远离手牌位"。
        ///
        /// 🔴 **折叠中途不能这么判**：那一刻节点本来就正在从手牌飞向宿主的路上，
        /// 停在离手牌 50px 处完全正确。实测同一条用例两次运行分别得到 9px 与 54px（折叠只走了 23% 行程），
        /// 差 6px 就会红 —— 这是判据在测"折叠进度"，不是在测"起点对不对"。
        ///
        /// 折叠中途要判的是**账本**（它回答"这张卡上一帧在哪儿"，必须是宿主位）；
        /// 折叠走完之后节点应当已隐藏，若仍可见就必须远离手牌 —— 那才是有意义的节点判据。
        /// </param>
        private void RunAttachMove(int waitAfterAttachMs, bool assertNodeIsAwayFromHand)
        {
            Rig rig = null;
            try
            {
                rig = StartRig(BasePort);

                var areas = rig.Host.Game.AreaManager?.GetOrderedAreaUids();
                Assert.IsTrue(areas != null && areas.Count >= 2, "前置条件：应至少有两个地区");
                string area1 = areas[0], area2 = areas[1];

                var host = FirstHandCard(rig, 1);
                Assert.IsNotNull(host, "前置条件：座位1 应有手牌");
                rig.Host.Game.ZoneManager.MoveToArea(host, area1, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 1200);

                var hostUi = rig.Arena.CardUIForTest(host.UID);
                Assert.IsNotNull(hostUi, "前置条件：争夺区的宿主应有 UI 节点");

                var att = FirstHandCardExcept(rig, 1, host.UID);
                Assert.IsNotNull(att, "前置条件：座位1 应还有第二张手牌可作附属");
                var attUiBefore = rig.Arena.CardUIForTest(att.UID);
                Assert.IsNotNull(attUiBefore, "前置条件：手牌里的附属应有 UI 节点");

                Vector2 handPos = attUiBefore.GlobalPosition;

                rig.Host.Game.ZoneManager.AttachAndRegister(att, host);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();

                // 精确停在"本份快照已把这张卡识别为 AttachHide"，而不是靠定时器 ——
                // 折叠过渡只有 0.30s，定时器很容易跨过它，把"折叠中途"这一档完全测掉。
                bool applied = PumpUntilArena(rig.Arena, () => rig.Arena.LastAttachHidesForTest > 0, 15000);
                Assert.IsTrue(applied, "前置条件：结附必须被识别为 AttachHide 迁移");
                if (waitAfterAttachMs == 0) PumpArena(rig.Arena, 50);   // 再走一帧，停在折叠中途
                else PumpArena(rig.Arena, waitAfterAttachMs);

                Vector2 hostPos1 = hostUi.GlobalPosition;
                float attachLedgerToHand = ProbeLedger(rig, "结附后", att, handPos);

                // 判据一（核心）：账本记的是"这张卡上一帧在哪儿"，折叠起点不算。
                // 记成手牌位 ⇒ 之后任何从附属区出发的换区/展开都会从手牌起飞。
                Assert.IsTrue(attachLedgerToHand > 60f,
                    $"结附后的账本姿态不得留在手牌位：距手牌={attachLedgerToHand:F1}"
                    + $"（手牌位=({handPos.X:F0},{handPos.Y:F0})）。"
                    + "账本回答的是'它现在在哪儿'，折叠过渡的起飞点不属于这个答案");

                if (waitAfterAttachMs > 0) PumpArena(rig.Arena, waitAfterAttachMs);

                // 服务端权威：宿主换到另一个地区（附属随宿主，`MoveToArea` 内同步 `ZoneDetailId`）
                rig.Host.Game.ZoneManager.MoveToArea(host, area2, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();

                // 逐帧记录附属卡节点：位置 / 可见 / 父容器
                float minToHand = float.MaxValue;
                float firstToHand = -1f;
                float firstToHost = -1f;
                Vector2 firstPos = Vector2.Zero;
                bool sawVisible = false;
                int frames = 0;

                PumpUntilArena(rig.Arena, () =>
                {
                    frames++;
                    var ui = rig.Arena.AnyCardUIForTest(att.UID);
                    if (ui != null && GodotObject.IsInstanceValid(ui) && ui.IsVisibleInTree())
                    {
                        Vector2 p = ui.GlobalPosition;
                        float toHand = p.DistanceTo(handPos);
                        float toHost = p.DistanceTo(hostUi.GlobalPosition);
                        if (!sawVisible)
                        {
                            sawVisible = true;
                            firstPos = p;
                            firstToHand = toHand;
                            firstToHost = toHost;
                        }
                        if (toHand < minToHand) minToHand = toHand;
                        if (frames <= 40 && (frames % 4 == 1))
                            GD.Print($"[C1][帧{frames}] att={att.UID} 位=({p.X:F0},{p.Y:F0}) "
                                + $"距手牌={toHand:F1} 距宿主={toHost:F1} 可见={ui.IsVisibleInTree()} "
                                + $"父={ui.GetParent()?.Name}");
                    }
                    return frames >= 120;
                }, 4000);

                float movedLedgerToHand = ProbeLedger(rig, "宿主换区后", att, handPos);
                GD.Print($"[C1][汇总结附后等待{waitAfterAttachMs}ms] 宿主旧位=({hostPos1.X:F0},{hostPos1.Y:F0}) "
                    + $"手牌位=({handPos.X:F0},{handPos.Y:F0}) 见到可见节点={sawVisible} 帧数={frames}");
                if (sawVisible)
                    GD.Print($"[C1][首帧] 位=({firstPos.X:F0},{firstPos.Y:F0}) "
                        + $"距手牌={firstToHand:F1} 距宿主={firstToHost:F1} 全程最近手牌={minToHand:F1}");

                Assert.IsTrue(movedLedgerToHand > 60f,
                    $"宿主换区后账本姿态不得指回手牌：距手牌={movedLedgerToHand:F1}");

                // 判据：宿主换区后，附属节点若出现，必须跟着宿主走 —— 不允许出现在手牌位附近。
                // （折叠态本来就该不可见；可见时它只能是"折叠过渡中"，起点应在宿主身边。）
                // 折叠中途那一条不判节点（见 `assertNodeIsAwayFromHand` 的注释）。
                Assert.IsTrue(!assertNodeIsAwayFromHand || !sawVisible || minToHand > 60f,
                    $"宿主换区后附属卡不得从手牌起飞：首帧距手牌={firstToHand:F1}、全程最近={minToHand:F1}"
                    + $"（手牌位=({handPos.X:F0},{handPos.Y:F0})）。"
                    + "起点仍是手牌 ⇒ 账本/起点表记下了折叠过渡中途的位置，而不是宿主的当前位置");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 辅助 ====================

        private static float ProbeLedger(Rig rig, string tag, CardInstance att, Vector2 handPos)
        {
            bool found = rig.Arena.TryLedgerPoseForTest(att.StableId, out var pos, out var scale, out var hasPose);
            float toHand = pos.DistanceTo(handPos);
            GD.Print($"[C1][账本·{tag}] att={att.UID}(stable={att.StableId}) 有条目={found} "
                + $"有姿态={hasPose} 位=({pos.X:F0},{pos.Y:F0}) 距手牌={toHand:F1} scale={scale:F2} "
                + $"服务端区={att.CurrentZone} 宿主={(att.AttachedTo == null ? "<null>" : att.AttachedTo.UID)} "
                + $"结附={att.IsAttached} 封印={att.IsSeal}");
            return found && hasPose ? toHand : -1f;
        }

        private static CardInstance FirstHandCard(Rig rig, int seat) => FirstHandCardExcept(rig, seat, null);

        private static CardInstance FirstHandCardExcept(Rig rig, int seat, string exceptUid)
        {
            var hand = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.Hand, seat);
            if (hand == null) return null;
            foreach (var c in hand)
                if (c != null && !string.IsNullOrEmpty(c.UID)
                    && !string.Equals(c.UID, exceptUid, StringComparison.Ordinal)) return c;
            return null;
        }

        // ==================== 泵 ====================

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
