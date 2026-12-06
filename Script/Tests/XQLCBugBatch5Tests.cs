using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【批5·2026-11-12 用户实测 22:49—23:07 那局】第 1 条：
    ///
    /// 用户原话：「xq012 发动者问题修复后问题又回到了前一个问题，玩家 B 的 XQ012 控制权被玩家 A 夺取，
    /// 由玩家 A 触发死亡触发丢掉 XQ010 可以触发 XQ010 的效果，这是不合理的……我希望这两个问题同时满足，
    /// 不要修复后又变成对手选择弃牌的玩家」。
    ///
    /// 一局里同时存在的两半（必须同时满足，修一半就会退回另一半）：
    ///   ① **谁指定目标玩家** ＝ 控制者 A（批4 已修，`TriggerChooserSeat` 取收集时刻快照）；
    ///   ② **这次弃牌的致因是谁** ＝ 同样是 A（批5 修，`AttributionController` 取发动时刻快照）。
    /// 两半同一个根：死亡触发在**卡已进墓地之后**才结算，而进墓地会把 `ControllerId` 重置成拥有者 B
    /// （`ZoneManager.MoveToGraveyard → TransferOwnership`）⇒ 任何"实时读 ControllerId"的地方都会算回 B。
    ///
    /// 真机日志（`uwpro2026-11-12T23.08.30.log` L6698—L6745）实证：
    ///   `XQ012_1 结算 src.OwnerId=2` → `[决策座位] 弃牌选择推给 P1`（① 已对）
    ///   → `玩家1 弃牌：邪物克星 致因=P2`（② 错）
    ///   → `条件「DiscardCausedByEnemy」：致因=P2 来源控制者=P1 → 满足`（于是 P1 自己的 XQ010 被错误触发）
    /// </summary>
    public class DiscardCauseAttributionTests : TestRunner
    {
        private static bool WaitUntil(Func<bool> cond, int timeoutMs = 3000)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (cond()) return true;
                Thread.Sleep(5);
            }
            return cond();
        }

        public void Test夺控卡死亡触发_弃牌致因必须是控制者()
        {
            var game = XqLcFixRig.NewGame();
            var areas = game.AreaManager.GetOrderedAreaUids();

            // P2 的暴躁血仆（死亡触发：目标玩家弃一张手牌）被 P1 夺控
            var blood = XqLcFixRig.OnField(game, XqLcFixRig.Load("XQ012_baozaoxuepu"), 2, areas[1]);
            Assert.AreEqual(2, blood.OwnerId, "前置：XQ012 的拥有者是 P2");
            game.ZoneManager.MoveToArea(blood, areas[0], 1);
            Assert.AreEqual(1, blood.ControllerId, "前置：夺控后控制者是 P1");

            // P1 手上放一张真实的邪物克星（XQ010：被「对手的卡牌或能力」令你弃掉时可放置进场）
            var xq010 = game.CardManager.CreateCardInstance(XqLcFixRig.Load("XQ010_xiewukexing"), 1);
            game.ZoneManager.MoveToHand(xq010, 1);
            Assert.AreEqual(CardZone.Hand, xq010.CurrentZone, "前置：邪物克星应在 P1 手牌");

            var gw = new RecordingGateway();
            // 🔴 排序窗必须**挂起**：真机上它等网络回包，而死亡流程（含进墓地时的控制者重置）
            // 在回包之前就走完了。同步答复会把整条流程挤进 `ResolveDeath` 的广播调用栈，
            // 那一刻 `ControllerId` 还是 P1 ⇒ 有 bug 的实现也能绿（批4 第 4 条踩过这个坑）。
            gw.DeferKinds.Add(ChoiceRequest.Kind.SelectTriggerOrder);
            gw.Answer = req =>
            {
                if (req.RequestKind == ChoiceRequest.Kind.SelectPlayer)
                    return new ChoiceResult { SelectedPlayerId = req.PlayerId };   // 选自己 ⇒ P1 弃牌
                if (req.RequestKind == ChoiceRequest.Kind.SelectHandCard)
                {
                    // 指定弃掉那张邪物克星（手牌里还有开局抓的其它牌，按候选首位会选错）
                    string pickUid = req.OptionUids.Contains(xq010.UID) ? xq010.UID
                        : (req.OptionUids.Count > 0 ? req.OptionUids[0] : null);
                    return new ChoiceResult { SelectedUid = pickUid };
                }
                return new ChoiceResult();
            };
            game.TurnManager.InputGateway = gw;
            game.EffectEngine.InputGateway = gw;

            game.CardManager.ResolveDeath(blood, CardManager.DeathCause.Destroy);

            Assert.IsTrue(gw.IsPending(ChoiceRequest.Kind.SelectTriggerOrder),
                $"前置：死亡触发应开出排序窗并挂起（实际：{gw.Describe()}）");
            Assert.AreEqual(CardZone.Graveyard, blood.CurrentZone, "前置：死亡流程已走完（卡已在墓地）");
            Assert.AreEqual(2, blood.ControllerId,
                "前置：进墓地会把控制者重置成拥有者 P2 —— 这正是错误致因的来源");

            // ===== ① 谁选（批4 已守）：必须推给控制者 P1 =====
            gw.Release(ChoiceRequest.Kind.SelectTriggerOrder);
            WaitUntil(() => gw.Has(ChoiceRequest.Kind.SelectPlayer));
            var pick = gw.First(ChoiceRequest.Kind.SelectPlayer);
            Assert.IsNotNull(pick, $"死亡触发『目标玩家弃一张手牌』应问目标玩家（实际：{gw.Describe()}）");
            Assert.AreEqual(1, pick.PlayerId, "① 选择权必须归控制者 P1，不能退回拥有者 P2");

            // ===== 结算：让过到堆叠结算完 ⇒ 真的弃掉那张邪物克星 =====
            // （触发只入栈，结算由"双方让过"驱动；不推这一下就只停在"入栈"这一步）
            XqLcFixRig.Drain(game);
            game.TurnManager?.ExitAtomicWhenIdle();
            WaitUntil(() => xq010.CurrentZone == CardZone.Graveyard);

            // ===== ② 致因是谁（批5 守）：必须也是 P1 =====
            Assert.AreEqual(CardZone.Graveyard, xq010.CurrentZone,
                $"前置：邪物克星应已被弃掉（实际：{gw.Describe()}）");
            Assert.AreEqual(1, xq010.LastDiscardCausePlayerId,
                "② 弃牌致因必须是**发动这条效果的控制者 P1**（实得 P" + xq010.LastDiscardCausePlayerId + "）。\n"
                + "若算回拥有者 P2，P1 弃自己手牌就会被判定成『对手的能力令你弃牌』⇒ 错误触发 XQ010。");

            // 语义层再判一次：这条弃牌对 P1 而言不是"对手造成"的（XQ010 的触发条件必须不满足）
            bool causedByEnemy = game.EffectEngine.EvaluateCondition(
                "DiscardCausedByEnemy", xq010, null, xq010,
                triggeringPlayerId: 1, triggeringAreaId: null, param: null,
                causePlayerId: xq010.LastDiscardCausePlayerId);
            Assert.IsFalse(causedByEnemy,
                "夺控卡自己（P1 的能力）令 P1 弃牌 ⇒ 不满足「对手的卡牌或能力令你弃掉」⇒ 不得触发 XQ010");
        }
    }

    /// <summary>
    /// 【批5·2026-11-12 用户实测】第 2 条：「XQ015 打出后 UI 依然没有立刻刷新，按下 `~` 显示的
    /// 卡面上显示还是人类，直到玩家下一次出牌才显示变为了吸血鬼」。
    ///
    /// 为什么是 `~`：卡面的「子类型：人类/…」属**提示性文字**，默认 `Visible=false`，
    /// 只有打开 GM 命令框（`~`）才显示（`CardTextVisibility`，2026-10-20 用户口径）。
    /// 而它的 `Text` **只在建节点 / `RefreshStats` 时写**，分区重建一被签名跳过就永久停在旧值。
    ///
    /// 根因：`SigHand` / `AppendCardSig`（争夺区、结附封印、分数区）/ 资产 / 墓地 的**分区签名里没有子类别**。
    /// XQ015「爱弗罗德庄园」结算只改"有效子类别"（人类→吸血鬼），其它进签名的字段（横置/费用/朝向/角标）全没变
    /// ⇒ 分区被判"没变"直接跳过 ⇒ 卡面不重画。下一次出牌顺带改了横置/费用 ⇒ 签名变 ⇒ 才刷成吸血鬼。
    ///
    /// 这条守门只能靠**标签文字**：节点几何、可见性、`Modulate` 全都正常，headless 下唯一可观测的就是 `Text`。
    /// </summary>
    public class SubCategoryRefreshTests : TestRunner
    {
        protected override bool CollectBetweenCases => true;
        private const ushort BasePort = 19031;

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
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsWaitingDecks, 30000),
                    "双方应入房并停在「选择卡组」阶段");

                // 🔴 卡组必须**钉死**成出厂默认，不能走 `DeckSelection.ResolveDefault()`：
                // 那条口径读 `user://` 的「上次使用卡组」（本机指向 `洛城全量测试.json`），
                // 而这批卡组里存在**首个子类别就是「吸血鬼」**的卡（卡库共 37 张）。
                // 一旦开局手牌随机抽到其中之一，"抹掉吸血鬼 / 加上吸血鬼" 就是同一个词 ⇒
                // 末条"被改写掉的不许再显示"恒假 —— 用例随洗牌随机红（2026-11-20 分片踩到）。
                string deck = DeckCatalog.DefaultDeckPath;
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

        /// <summary>把"拥有者级类别改写"挂到一张真人卡实例上（XQ015 走的是同一条钩子通道）。</summary>
        private static void ApplyOwnedRewrite(CardInstance inst, string removed, string added)
        {
            inst.ExternalSubCategoryOverride = (c, s) =>
                string.Equals(s, removed, StringComparison.Ordinal) ? SubCategoryOverride.Removed : SubCategoryOverride.None;
            inst.ExternalSubCategoryAdds = _ => new List<string> { added };
        }

        /// <summary>
        /// 只改子类别（横置/费用/朝向/角标全不变）⇒ 卡面「子类型」标签必须当份快照就刷新。
        /// </summary>
        public void Test只改子类别_卡面子类型标签必须立刻刷新()
        {
            Rig rig = null;
            try
            {
                rig = StartRig(BasePort);

                // 先过开局调度：`SelectMulligan` 是"本座位未答决策"，会让快照队列按
                // `SnapshotMaxDeferSeconds`(1.5s) 延后 ⇒ 只泵几百毫秒根本消费不到本份快照，
                // 断言会在"视图还没应用快照"上假红（真机上玩家点了调度就是结清状态）。
                var tm0 = rig.Host.Game.TurnManager;
                if (tm0 != null && tm0.IsMulliganPhase)
                {
                    tm0.ReportMulligan(1, new List<string>());
                    tm0.ReportMulligan(2, new List<string>());
                    rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => !rig.Host.Game.TurnManager.IsMulliganPhase, 15000),
                        "双方上报调度后应进入第一回合");
                }
                // 把队列里积压的快照全部消化掉，保证"改写前"的视图与权威态一致
                PumpUntilArena(rig.Arena, () => !rig.Arena.SnapshotPendingForTest, 15000);

                // 选一张**模板自带子类别**的 P1 手牌（XQ015 改的正是"你拥有的角色牌"的类别，手牌同样受影响）
                // 🔴 必须跳过"印刷类别就等于要改写成的那个词"的卡：卡库里 37 张卡的首个子类别正是
                // 「吸血鬼」，抹掉它再加回来是恒等变换 ⇒ 末条"被改写掉的不许再显示"永远不可能成立。
                const string added = "吸血鬼";
                string uid = null;
                string printed = null;
                var hand = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.Hand, 1);
                foreach (var c in hand)
                {
                    if (c?.PlayerTemplate?.SubCategories == null) continue;
                    if (c.PlayerTemplate.SubCategories.Count == 0) continue;
                    if (string.Equals(c.PlayerTemplate.SubCategories[0], added, StringComparison.Ordinal)) continue;
                    if (rig.Arena.CardUIForTest(c.UID) == null) continue;
                    uid = c.UID;
                    printed = c.PlayerTemplate.SubCategories[0];
                    break;
                }
                Assert.IsFalse(string.IsNullOrEmpty(uid), "前置：P1 手牌里应有一张模板带子类别、且已渲染出卡面的卡");
                Assert.IsFalse(string.Equals(printed, added, StringComparison.Ordinal),
                    "前置：抹掉的词与加上去的词必须不同，否则本用例退化成恒等变换");
                var inst = rig.Host.Game.CardManager.GetInstance(uid);
                Assert.IsNotNull(inst, "前置：服务端应能按 UID 取到实例");

                string before = rig.Arena.CardUIForTest(uid).SubCategoryTextForTest;
                GD.Print($"[子类别刷新] 卡={inst.PlayerTemplate.CardName} 改写前标签=『{before}』（抹掉「{printed}」，改为「{added}」）");
                Assert.IsTrue(before.Contains(printed, StringComparison.Ordinal),
                    $"前置：卡面标签应已含印刷类别「{printed}」（实得『{before}』）");

                ApplyOwnedRewrite(inst, printed, added);
                GD.Print($"[子类别刷新] 服务端有效类别={string.Join("/", inst.EffectiveSubCategories)}");
                rig.Host.PushSnapshot();
                // 🔴 必须泵到"本份快照真的被应用"为止，不能只固定泵几百毫秒：
                // 队列在本地决策/冷却期间会延后到 `SnapshotMaxDeferSeconds` 上限，
                // 固定时长一旦短于它，断言就变成"视图还没吃到快照"的假红（本用例踩过一次）。
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !rig.Arena.SnapshotPendingForTest, 15000),
                    "改写后的快照应被客户端应用");
                PumpArena(rig.Arena, 150);

                var ui = rig.Arena.CardUIForTest(uid);
                Assert.IsNotNull(ui, "刷新后该卡仍应有卡面节点");
                string after = ui.SubCategoryTextForTest;
                GD.Print($"[子类别刷新] 改写后标签=『{after}』");
                Assert.IsTrue(after.Contains("吸血鬼", StringComparison.Ordinal),
                    $"XQ015 式的类别改写必须当份快照就刷新卡面（实得『{after}』）。\n"
                    + "两道闸缺一不可：① `CardVisualChange` 判子类别（否则零变化早退，整层重建被跳过）；"
                    + "② 该分区的签名含子类别（否则分区被判『没变』跳过重建）。");
                Assert.IsFalse(after.Contains(printed, StringComparison.Ordinal),
                    $"被改写掉的「{printed}」不得继续显示（实得『{after}』）");
            }
            finally
            {
                if (rig != null) rig.Dispose();
            }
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
    }

    /// <summary>
    /// 【批5·2026-11-12 用户实测】第 3 条：「XQ020 打出失败还是会卡在手牌区外面，切换视角后正常」。
    ///
    /// 真机日志（同一局 L585—L625）给出的完整时序：
    ///   ① 松手即播 ⇒ `BeginLocalPresentation` 立刻把手牌那张藏起来、落点放一张预测卡；
    ///   ② 服务端取目标窗回包后 `PlayCard=False`（`❌ 忠诚不足，无法打出 灵魂通道`）；
    ///   ③ 服务端推快照，但**增=0 变=0**（卡没进堆栈、没进墓地、费用也没扣）⇒ `SnapshotDiff.Diff` 为空；
    ///   ④ `PumpSnapshotQueue` 命中"内容零变化 ⇒ 卡片节点不动"的快捷路径，**直接 return**，
    ///      `SyncLocalPresentations()` 一次都没跑 ⇒ 手牌那张永远藏着、预测卡永远停在落点。
    ///   ⑤ 切视角走 `forceAll` 全量重建 + `ClearLocalPresentations()` ⇒ 立刻正常（用户观察到的现象）。
    ///
    /// 所以本条守门的判据是**零变化快照之后必须对账**：预测条数归零、手牌卡面恢复可见。
    /// </summary>
    public class ZeroDiffSnapshotPresentationTests : TestRunner
    {
        protected override bool CollectBetweenCases => true;
        private const ushort BasePort = 19033;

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

        public void Test零变化快照_必须对账并回退本地预测()
        {
            Rig rig = null;
            try
            {
                rig = StartRig(BasePort);

                // 先把开局调度答掉：否则服务端那条 `SelectMulligan` 请求会一直算"该座位未答"，
                // `HasOpenLocalDecisionForSeat` 恒为真 ⇒ 回退永远被"流程还在进行中"挡住。
                // （真机上玩家点了调度就是彻底结清的状态；这里只是用服务端口径替双方上报"不调度"。）
                var tm = rig.Host.Game.TurnManager;
                if (tm != null && tm.IsMulliganPhase)
                {
                    tm.ReportMulligan(1, new List<string>());
                    tm.ReportMulligan(2, new List<string>());
                    rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => !rig.Host.Game.TurnManager.IsMulliganPhase, 15000),
                        "双方上报调度后应进入第一回合");
                }

                string uid = null;
                var hand = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.Hand, 1);
                foreach (var c in hand)
                {
                    if (c == null || string.IsNullOrEmpty(c.UID)) continue;
                    if (rig.Arena.CardUIForTest(c.UID) == null) continue;
                    uid = c.UID;
                    break;
                }
                Assert.IsFalse(string.IsNullOrEmpty(uid), "前置：P1 手牌里应有已渲染出卡面的卡");

                var ui = rig.Arena.CardUIForTest(uid);
                Assert.IsTrue(ui.Visible, "前置：手牌卡面应可见");

                // 先把客户端追平：让"上一份已应用快照"等于当前权威状态。
                // 不追平的话，下面那份"零变化"快照实际会带上开局阶段的差异（阶段/费用），
                // 走的是**正常重建**路径而不是"零变化捷径" ⇒ 守不住这条缺陷。
                for (int i = 0; i < 3; i++)
                {
                    rig.Host.PushSnapshot();
                    PumpUntilArena(rig.Arena, () => !rig.Arena.SnapshotPendingForTest, 8000);
                    PumpArena(rig.Arena, 120);
                }
                Assert.IsFalse(rig.Arena.SnapshotPendingForTest, "前置：客户端应已追平服务端快照");

                // ① 等价于玩家松手那一刻：手牌藏起来 + 落点一张预测卡
                Assert.IsTrue(rig.Arena.BeginLocalPresentationForTest(uid, "intent_test_零变化"),
                    "前置：应能起一条本地预测表现");
                Assert.AreEqual(1, rig.Arena.PendingLocalPresentationCountForTest, "前置：应有 1 条待对账的预测");
                Assert.IsFalse(rig.Arena.CardUIForTest(uid).Visible, "前置：预测期间手牌那张应被藏起来");

                // ② 服务端"什么都没接受"：状态一字未变地再推一份 ⇒ `SnapshotDiff.Diff` 为空
                //（等价于真机那次 `PlayCard=False` 之后的快照：增=0 变=0）
                rig.Host.PushSnapshot();
                PumpUntilArena(rig.Arena, () => !rig.Arena.SnapshotPendingForTest, 8000);
                PumpArena(rig.Arena, 300);

                GD.Print($"[预测对账] 泵完：待应用={rig.Arena.SnapshotPendingForTest}"
                         + $" 延后={rig.Arena.SnapshotDeferredForTest}"
                         + $" 预测条数={rig.Arena.PendingLocalPresentationCountForTest}");

                // ③ 零变化也必须对账：卡仍在手牌且本座位无未答决策 ⇒ 判定打出中止 ⇒ 回退表现
                Assert.AreEqual(0, rig.Arena.PendingLocalPresentationCountForTest,
                    "零变化快照之后预测必须被对账掉（否则预测卡永远停落点、手牌永远藏着 —— 用户报的"
                    + "『卡在手牌区外面不回手牌』）");
                var back = rig.Arena.CardUIForTest(uid);
                Assert.IsNotNull(back, "回退后手牌卡面节点应仍在");
                Assert.IsTrue(back.Visible, "回退后手牌卡面必须恢复可见");
            }
            finally
            {
                if (rig != null) rig.Dispose();
            }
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
    }
}
