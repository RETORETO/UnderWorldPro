using System;
using System.Diagnostics;
using System.Threading;
using Godot;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;
using Script.UI;

namespace Script.Tests
{
    internal static class ArenaAnimationTestSetup
    {
        internal static void FinishMulligan(LocalMatchLauncher launcher, MatchHost host, Func<Func<bool>, int, bool> pump)
        {
            launcher.Seat1.SendMatchIntent(PlayerIntent.Kind.MulliganReport);
            launcher.Seat2.SendMatchIntent(PlayerIntent.Kind.MulliganReport);
            Assert.IsTrue(pump(() => host.Game.TurnManager.TurnCount > 0
                && !host.Game.TurnManager.IsAtomicLocked && host.Gateway.PendingCount() == 0
                && launcher.Seat1.MatchView?.ClientTurnManager?.TurnCount > 0
                && launcher.Seat2.MatchView?.ClientTurnManager?.TurnCount > 0, 15000),
                "前置条件：双方不调度，服务端和两个客户端都应进入第一回合并处理完开局决策");
        }

        internal static CardInstance PrepareHandCard(MatchHost host, CardInstance except = null, int seat = 1)
        {
            var zones = host.Game.ZoneManager;
            // 用没有自动触发的角色，避免造区动作开启无关的触发排序窗口，挡住待验证的快照。
            bool CanUse(CardInstance card) =>
                card != null && card != except && (card.EffectiveCategoryFlag & CardCategory.Character) != 0
                && card.EffectiveEffects.TrueForAll(effect => effect == null
                    || effect.Timing is EffectTiming.CharacterActivated or EffectTiming.AttachmentActivated);

            var card = zones.GetZoneCards(CardZone.Hand, seat).Find(CanUse);
            if (card != null) return card;

            card = zones.GetZoneCards(CardZone.Deck, seat).Find(CanUse);
            Assert.IsNotNull(card, $"前置条件：座位 {seat} 的卡组应有无自动触发的角色");
            zones.MoveToHand(card, seat);
            return card;
        }
    }

    /// <summary>
    /// 【2026-11-06·B3】cat-2（结附/封印**于卡**）进/出宿主的端到端取证 + 守门员。
    ///
    /// ## 为什么先取证
    /// 规划文档 §5 B-5 的表述是"待验"：两端都有节点，但终点是"宿主身侧"，而且
    /// `CollapseToHostBadge` 在排版阶段就把节点摆到宿主中心并 `FreezeSmoothMove=true`。
    /// 若 `ApplyAll` 因此被 `CanAnimate` 的 `Frozen` 分支挡掉，规划器给出的起点就**没人用**
    /// —— 表现为"卡在宿主身上原地缩掉"，玩家读不出"它从哪儿贴上去的"。
    ///
    /// ## 两条用例分别锁什么
    ///  · ① 进场（手牌 → 结附到场上角色）：新节点必须**从上一帧的位置起飞**，不是宿主身上凭空出现；
    ///  · ② 出场（解除结附 → 地区内平铺）：`AttachReveal` 必须给出起点（`LastHostReveals > 0`），
    ///    否则卡直接出现在平铺行里。
    ///
    /// 与 `ArenaZoneChangeAnimTests` 同一套真实链路（内嵌服务端 → WebSocket → 客户端投影 → 战场），
    /// 不做 UI 侧伪造：cat-2 的起点来自"上一帧账本"，手搓数据会把这条依赖完全抹掉。
    /// </summary>
    public class OpponentAttachAnimTests : TestRunner
    {
        /// <summary>起真对局会创建内嵌服务端 + 两条会话 + 整套 UI；不排空终结会命中 Godot 终结竞态。</summary>
        protected override bool CollectBetweenCases => true;

        /// <summary>与 18987 / 18989 / 18991 等错开。</summary>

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
                ArenaAnimationTestSetup.FinishMulligan(rig.Launcher, rig.Host, PumpUntil);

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

        // ==================== 用例 ====================

        /// <summary>
        /// 【B-5·进场】手牌 → 结附到场上角色：新节点必须从**上一帧的位置**起飞。
        ///
        /// 判据不是"有没有播动画"（折叠淡出也算动画），而是"起点是不是卡原来的位置"：
        /// `CollapseToHostBadge` 会把节点摆到宿主中心并 `FreezeSmoothMove=true`，
        /// 而 `CanAnimate` 见到 `Frozen` 直接返回 false ⇒ 规划器给的起点被**静默丢弃**。
        /// 这条用例把"起点是否被采用"钉住，节点最终落点不看（折叠后本来就该贴宿主）。
        /// </summary>
        public void TestAttach_手牌结附到角色_起点必须是卡原来的位置()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                string areaUid = FirstAreaUid(rig);
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "前置条件：应至少有一个地区");

                // 宿主：一张打到争夺区的角色
                var host = ArenaAnimationTestSetup.PrepareHandCard(rig.Host);
                var att = ArenaAnimationTestSetup.PrepareHandCard(rig.Host, host);
                rig.Host.Game.ZoneManager.MoveToArea(host, areaUid, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 1200);

                var hostUi = rig.Arena.CardUIForTest(host.UID);
                Assert.IsNotNull(hostUi, "前置条件：争夺区的宿主应有 UI 节点");

                // 附属：另一张手牌
                var attUiBefore = rig.Arena.CardUIForTest(att.UID);
                Assert.IsNotNull(attUiBefore, "前置条件：手牌里的附属应有 UI 节点");

                // 同步泵只调用 Arena._Process，若两张牌都来自牌库，它们可能还停在同一起点。
                // 先推进子节点到位，再验证下一次结附的真实起点。
                for (int i = 0; i < 60; i++)
                    ChoiceLifecycleTests.AdvancePresentation(rig.Arena, 1.0 / 60.0);
                Vector2 fromPos = attUiBefore.GlobalPosition;
                Assert.IsTrue(fromPos.DistanceTo(hostUi.GlobalPosition) > 40f, "手牌与宿主必须先分开");
                GD.Print($"[B3][进场前] att={att.UID}(stable={att.StableId}) 手牌位=({fromPos.X:F0},{fromPos.Y:F0}) "
                    + $"宿主={host.UID} 宿主位=({hostUi.GlobalPosition.X:F0},{hostUi.GlobalPosition.Y:F0})");

                // 服务端权威：结附（生产单点 `AttachAndRegister`）
                rig.Host.Game.ZoneManager.AttachAndRegister(att, host);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();

                // 精确等到"本份快照把这张卡识别为 `AttachHide`"，而不是靠定时器等动画播完 ——
                // 播完之后节点已经折叠隐藏，看不出起点有没有被采用。
                bool hidden = PumpUntilArena(rig.Arena,
                    () => rig.Arena.LastAttachHidesForTest > 0, 15000);

                Assert.IsTrue(att.CurrentZone == CardZone.AttachedZone,
                    $"前置条件：服务端这张卡应进入附属区（实际 {att.CurrentZone}）");
                Assert.IsTrue(hidden,
                    "结附进场必须被识别为 `AttachHide` 迁移（`LastAttachHidesForTest` 为 0 ⇒ "
                    + "规划器没认这条换桶，卡会凭空出现在宿主身上）");

                var uiNow = rig.Arena.CardUIForTest(att.UID) ?? rig.Arena.AnyCardUIForTest(att.UID) as CardUI;
                Assert.IsNotNull(uiNow, "结附后卡 UI 仍必须在册（折叠只是不可见，不能丢节点）");
                Vector2 posNow = uiNow.GlobalPosition;
                float distToHand = posNow.DistanceTo(fromPos);
                float distToHost = posNow.DistanceTo(hostUi.GlobalPosition);
                GD.Print($"[B3][进场首帧] att={att.UID} 位置=({posNow.X:F0},{posNow.Y:F0}) "
                    + $"距手牌位={distToHand:F1} 距宿主位={distToHost:F1} "
                    + $"冻结={uiNow.FreezeSmoothMove} "
                    + $"目标位=({uiNow.TargetPosition.X:F0},{uiNow.TargetPosition.Y:F0})");

                // ① 起点必须被采用：首帧节点仍应在卡原来的位置（离手牌位近、离宿主位远）。
                //    容差 20px：新旧节点挂在不同的父容器里（手牌容器 vs 宿主容器），
                //    `GlobalPosition` 赋值会带几像素的布局取整差；量级仍是"在原地"而不是"在宿主身上"。
                Assert.IsTrue(distToHand < 20f && distToHand < distToHost,
                    $"结附进场必须从卡原来的位置起步：实际节点在 ({posNow.X:F0},{posNow.Y:F0})，"
                    + $"距手牌位 {distToHand:F1}、距宿主位 {distToHost:F1}。"
                    + "直接出现在宿主身上 ⇒ 起点被 `CollapseToHostBadge` 覆盖，玩家读不出它从哪儿贴上去的");

                // ② 冻结会让 `CanAnimate` 的 `Frozen` 分支直接拒绝回跳（起点被静默丢弃）
                Assert.IsFalse(uiNow.FreezeSmoothMove,
                    "折叠过渡期间不得 `FreezeSmoothMove`：`CanAnimate` 见到冻结就返回 false，"
                    + "规划器给的起点没人用");

                // ③ 归位目标必须与起点不同（否则 `_Process` 没有可走的行程，等于原地淡出）。
                //    这里不拿宿主坐标比：headless 下 `AreaSlot` 的 anchor 布局不跑帧，
                //    `CollapseToHostBadge` 读到的宿主位与测试后读到的不是同一个值（真机才一致）。
                Assert.IsTrue(uiNow.TargetPosition.DistanceTo(posNow) > 20f,
                    $"折叠的归位目标必须离起点有距离：起点 ({posNow.X:F0},{posNow.Y:F0})、"
                    + $"目标 ({uiNow.TargetPosition.X:F0},{uiNow.TargetPosition.Y:F0})");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【B-5·出场】解除结附 → 回到地区平铺：`AttachReveal` 必须给出起点。
        ///
        /// 判据用 `LastHostReveals > 0`（规划器认了这条迁移 **且** 上一帧有可信姿态）。
        /// 为 0 时卡会"直接出现在平铺行里"，玩家读不出它刚从宿主身上离开。
        /// </summary>
        public void TestDetach_解除结附_必须从宿主体内展开()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();

                string areaUid = FirstAreaUid(rig);
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "前置条件：应至少有一个地区");

                var host = ArenaAnimationTestSetup.PrepareHandCard(rig.Host);
                var att = ArenaAnimationTestSetup.PrepareHandCard(rig.Host, host);
                rig.Host.Game.ZoneManager.MoveToArea(host, areaUid, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 1200);

                rig.Host.Game.ZoneManager.AttachAndRegister(att, host);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 1500);
                Assert.IsTrue(att.CurrentZone == CardZone.AttachedZone,
                    $"前置条件：应已结附（实际 {att.CurrentZone}）");

                var hostUi = rig.Arena.CardUIForTest(host.UID);
                Assert.IsNotNull(hostUi, "前置条件：宿主 UI 应仍在");

                // 服务端权威：解除结附（与 `PMCommandManager.ExecuteDetach` 同口径：只断引用，卡留在附属区）
                att.AttachedTo?.AttachedCards?.Remove(att);
                att.AttachedTo = null;
                att.IsAttached = false;
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();

                bool revealed = PumpUntilArena(rig.Arena,
                    () => rig.Arena.LastHostRevealsForTest > 0, 15000);
                GD.Print($"[B3][出场] att={att.UID}(stable={att.StableId}) 宿主展开计数={rig.Arena.LastHostRevealsForTest} "
                    + $"服务端区={att.CurrentZone} 宿主位=({hostUi.GlobalPosition.X:F0},{hostUi.GlobalPosition.Y:F0})");

                Assert.IsTrue(revealed,
                    "解除结附后必须识别为 `AttachReveal` 并给出起点（`LastHostRevealsForTest` 为 0 ⇒ "
                    + "卡直接出现在平铺行里，没有从宿主体内展开的过程）");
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

        // ==================== 泵（单测同步执行，引擎不会自己跑帧） ====================

        private static bool PumpUntilArena(ArenaOl arena, Func<bool> until, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            int frames = 0;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                if (arena != null && GodotObject.IsInstanceValid(arena)) { arena._Process(0.05); frames++; }
                if (until != null && until()) return true;
                Thread.Sleep(5);
            }
            // 【诊断·2026-12-05】超时时把"到底有没有在泵"打出来：
            // 实泵帧=0 ⇒ `arena` 已被 Free（`IsInstanceValid` 为 false），循环空转，
            //   此时断言失败是**夹具**问题（Arena 提前销毁），不是规划器没认换桶。
            if (timeoutMs >= 1000)
            {
                bool valid = arena != null && GodotObject.IsInstanceValid(arena);
                GD.Print($"[泵][超时] {timeoutMs}ms 实泵帧={frames} arena有效={valid}"
                    + (valid ? $" 待应用={arena.SnapshotPendingForTest}"
                             + $" 选择窗={arena.AwaitingChoicePresentationCountForTest}"
                             + $" AttachHide={arena.LastAttachHidesForTest}"
                             + $" 宿主展开={arena.LastHostRevealsForTest}" : ""));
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
