using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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
    /// 【2026-11-06·A1】抽牌动画的**端到端**守门员：真实内嵌服务端 → 真实 WebSocket → 真实客户端投影 →
    /// `ArenaOl` 的起点推断。这是本项目第一次把"抽牌起没起飞"放在生产链路上断言。
    ///
    /// 为什么不再加一条纯函数测试：`CardTransitionPlannerTests`（手搓数据）与 `CardDrawRealSnapshotTests`
    /// （真实快照、但绕开了网络与战场）**都曾经是绿的**，而用户真机连续三次报"抽牌还是原地刷新"。
    /// 共同缺口是"判据对不对"与"这条判据在生产链路里到不到得了"之间的那段：
    ///   · 队列配对（`prev` 到底是不是上一份）；
    ///   · 起点表是否在 `ClearAllUI` 之前抓、锚点是不是 0；
    ///   · 新节点到底进没进 `_cardUIMap`（没进就永远不会被 `ApplyAll` 看见）。
    /// 这三条只有"起一局真对局、真抽一张、看战场自己认不认"能钉住。
    ///
    /// 断言口径刻意分两层：
    ///   ① `LastDrawOriginsForTest` —— 起点**被识别且锚点非零**（数据层）。
    ///   ② 新手牌 UI 的 `GlobalPosition` 仍在飞（离目标位还有距离）—— 表现层真的回跳了。
    /// 只断言 ① 会漏掉"识别了却没接线"，只断言 ② 会漏掉"锚点为零被静默跳过"。
    /// </summary>
    public class ArenaDrawAnimTests : TestRunner
    {
        /// <summary>起真对局会创建内嵌服务端 + 两条会话 + 整套 UI；不排空终结会命中 Godot 终结竞态。</summary>
        protected override bool CollectBetweenCases => true;

        /// <summary>与 18950 / 18981（ChoiceLifecycle）/ 18991 / 18995 / 18997 错开。</summary>

        // ==================== 装配 ====================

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
        /// 【自己抽牌】真实链路下必须识别到一条"从牌库起飞"的起点，并且新手牌 UI 真的被回跳了。
        ///
        /// 这一条就是用户反复报的「从卡组抽卡还是原地刷新」。它一旦红，说明问题在
        /// 判据（`CardTransitionPlanner`）/ 锚点（`DeckAnchorFor`）/ 账本（`_ledger`）/ 队列配对 之一，
        /// 而不是"动画太快看不见"。
        /// </summary>
        public void TestDraw_自己抽牌_必须从牌堆起飞()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                var before = HandUids(rig, 1);

                // 服务端权威抽 1 张 → 推快照（真实链路：过滤 → WebSocket → 队列 → 战场）
                rig.Host.Game.TurnManager.DrawCardsForPlayer(1, 1);
                rig.Host.PushSnapshot();

                Assert.IsTrue(
                    PumpUntilArena(rig.Arena, () => rig.Arena.LastDrawOriginsForTest > 0, 15000),
                    $"抽 1 张后应识别出「从牌堆起飞」的起点（实际 {rig.Arena.LastDrawOriginsForTest} 条）");

                var after = HandUids(rig, 1);
                var drawn = after.FirstOrDefault(u => !before.Contains(u));
                Assert.IsFalse(string.IsNullOrEmpty(drawn), "抽牌后手牌应多出一张新 uid");
                Assert.AreEqual(1, rig.Arena.LastDrawOriginsForTest,
                    "抽 1 张应恰好识别 1 条起点（多报＝误判，会凭空起飞）");

                // 表现层：新节点应仍停在飞行的半路（`TargetPosition` 是手牌静止位）
                var ui = rig.Arena.CardUIForTest(drawn);
                Assert.IsNotNull(ui, "抽到的卡应已登记 `_cardUIMap`（否则 `ApplyAll` 永远看不见它）");
                float left = ui.GlobalPosition.DistanceTo(ui.TargetPosition);
                Assert.IsTrue(left > 40f,
                    $"抽牌后第一帧应仍在飞行中（离手牌位 {left:F1}px），实际已贴到目标位 ⇒ 没回跳");

                // Web 会隐藏重复底图，抽牌前半程只能依靠 Backface 自身绘制。
                var back = ui.GetNode<TextureRect>("Backface");
                Assert.IsTrue(ui.IsFlipping && !ui.VisualFaceUp && back.Visible && back.Texture != null,
                    "抽牌起飞时应先显示卡背");
                Assert.AreEqual(TextureRect.StretchModeEnum.KeepAspectCovered, back.StretchMode);
                for (int i = 0; i < 48 && ui.IsFlipping; i++) ui._Process(1.0 / 60);
                Assert.IsTrue(!ui.IsFlipping && ui.VisualFaceUp && !back.Visible,
                    "抽牌翻面完成后应显示正面");
                Assert.IsTrue(ui.GetNode<TextureRect>("CardImage").Visible);
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【对手抽牌】客户端**连真 uid 都没有**（对手手牌整条是 `hidden_` 占位），
        /// 只能按"该座位手牌净增 + 牌库减少"推断。这条钉住那条旁路：它不仅要有起点，
        /// 而且朝向必须记背面（否则会把对手的牌面翻出来）。
        /// </summary>
        public void TestDraw_对手抽牌_必须用卡背起飞()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                int deckBefore = CountServerDeck(rig, 2);

                rig.Host.Game.TurnManager.DrawCardsForPlayer(2, 2);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.LastDrawOriginsForTest >= 2, 15000),
                    $"对手抽 2 张应识别 ≥2 条起点（实际 {rig.Arena.LastDrawOriginsForTest} 条）");
                Assert.IsTrue(CountServerDeck(rig, 2) < deckBefore, "前置自检：服务端牌库确实减少了");

                // 起点必须是背面：对手的牌在新节点上是卡背 ⇒ 不该触发翻面（不泄漏牌面）
                var hidden = HiddenHandUis(rig.Arena, 2);
                Assert.IsTrue(hidden.Count > 0, "对手手牌应渲染为卡背占位 UI");
                Assert.IsTrue(hidden.All(u => !u.IsFaceUp), "对手手牌 UI 必须全部朝下（卡背）");

                // 【2026-11-06·B3】锚点完整性：账本里"既无可见节点、也无锚点"的条数必须为 0。
                // 非 0 表示那张卡的换区动画被**静默放弃**（不播、不报错）—— 对手侧最难查的一类缺失，
                // 因为对手牌库在屏幕上方，`ArrangeAll` 之后行高变化容易让锚点在同一帧拿到 0×0。
                Assert.AreEqual(0, rig.Arena.LastAnchorMissesForTest,
                    $"本份快照有 {rig.Arena.LastAnchorMissesForTest} 张卡既无节点也无锚点 ⇒ 它们的迁移会被静默放弃");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【A1 的核心契约】飞行途中到达的**零变化快照**不得销毁卡片节点，且飞行必须真的落到手牌位。
        ///
        /// 这是"抽牌原地刷新"最可能的机器成因：服务端每个意图推一份、结算收尾再推一份，
        /// 而旧实现每份快照都 `ClearAllUI` ⇒ 飞了 0.1 秒的节点被重建，肉眼就是"闪一下就到位"。
        ///
        /// 断言用**节点实例相同**（`ReferenceEquals`）来钉 —— 位置断言会因"重建后的新节点
        /// 也拿到飞行中旧位"而假绿（那条路确实也在飞，但从头再来）。
        ///
        /// 🔴 headless 下 `SceneTree` 不跑帧 ⇒ `CardUI._Process` 不会自己推进，必须手动步进
        /// （`PumpCardUi`）。这也是本套件第一版两条用例假红的原因：位置永远停在起点，
        /// 看起来像"不收敛"，实际是没人驱动插值。
        /// </summary>
        public void TestDraw_飞行途中零变化快照不得打断()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                var before = HandUids(rig, 1);
                rig.Host.Game.TurnManager.DrawCardsForPlayer(1, 1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.LastDrawOriginsForTest > 0, 15000),
                    "抽 1 张后应识别出起点");

                var drawn = HandUids(rig, 1).FirstOrDefault(u => !before.Contains(u));
                var ui = rig.Arena.CardUIForTest(drawn);
                Assert.IsNotNull(ui, "抽到的卡应已登记");
                float d0 = ui.GlobalPosition.DistanceTo(ui.TargetPosition);
                Assert.IsTrue(d0 > 40f, $"起飞第一帧应离目标位很远（实际 {d0:F1}px）");

                // 先步进两帧，确认插值链路本身是通的（位置应朝目标收敛）
                PumpCardUi(ui, 2);
                float dMid = ui.GlobalPosition.DistanceTo(ui.TargetPosition);
                Assert.IsTrue(dMid < d0, $"手动步进两帧后位置应朝目标收敛（{d0:F1} → {dMid:F1}px）");

                // 连推 3 份"内容完全相同"的快照（模拟服务端意图 ack / 结算收尾的重复推送）
                for (int i = 0; i < 3; i++)
                {
                    rig.Host.PushSnapshot();
                    PumpArena(rig.Arena, 30);
                }

                var ui2 = rig.Arena.CardUIForTest(drawn);
                Assert.IsTrue(ReferenceEquals(ui, ui2),
                    "零变化快照不得重建卡片节点（节点被换掉 ⇒ 飞行从头开始，就是用户看到的'原地刷新'）");
                float dAfterPushes = ui2.GlobalPosition.DistanceTo(ui2.TargetPosition);
                Assert.IsTrue(Mathf.Abs(dAfterPushes - dMid) <= 1.0f,
                    $"零变化快照不得移动飞行中的卡（{dMid:F1} → {dAfterPushes:F1}px）");

                // 继续步进 ⇒ 必须收敛到手牌静止位
                PumpCardUi(ui2, 40);
                float dEnd = ui2.GlobalPosition.DistanceTo(ui2.TargetPosition);
                Assert.IsTrue(dEnd <= 1f, $"飞行应收敛到静止位（实际仍差 {dEnd:F1}px）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【反例】牌库没少、手牌没多 ⇒ 一条起点都不得报。
        /// 这条挡的是"每份快照都凭空起飞"：那种情况下抽牌动画看起来"有"，但所有卡都在乱飞。
        /// </summary>
        public void TestDraw_无变化快照不得误报()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 600);
                int first = rig.Arena.LastDrawOriginsForTest;

                // 同一状态再推两份（模拟"服务端每个意图都补一份"的零变化快照）
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);

                Assert.AreEqual(0, rig.Arena.LastDrawOriginsForTest,
                    $"没有抽牌动作时不得报起点（首份 {first}，末份 {rig.Arena.LastDrawOriginsForTest}）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【2026-11-06·A7】连续两份快照不得让第一份的飞行**一帧都渲染不出来**。
        ///
        /// 这是用户第三次报"抽牌是突然出现在手牌"的真根因，真机取证（`--wp-animlog`）：
        /// ```
        /// [迁移] 本份共 2 条、起点表 19 条        ← 快照 A（抽牌）
        /// [追踪开始] uid=inst_82 起点=(890,837) 终点=(787,837) dist=103.3
        /// [追踪中断] uid=inst_82 剩余帧=60 序列=[]   ← 0 帧！就被 B 的 ClearAllUI 干掉了
        /// ```
        /// 机制：服务端一次操作连推两份快照（意图 ack + 结算收尾），**隔一帧**到达；
        /// 而 Godot 的 `_Process` 是**父先子后** ⇒ 下一帧 `ArenaOl._Process` 先用 B 重建、
        /// 销毁 A 的节点，`CardUI._Process` 一次都没轮到。队列自身的"同帧合并"挡不住
        /// （那两份不在同一帧到达）。
        ///
        /// 断言口径：冷却期内节点必须**存活且没被替换**，且**位置真的变了**。
        /// 只断言"存活"会漏掉"节点活着但 `_Process` 没跑"（真机上位置仍停在起点）。
        /// 🔴 headless 不跑子节点 `_Process` ⇒ 必须手动按"父 → 子"的顺序各步进一次，
        /// 这个顺序正是真机丢帧的原因，不能省。
        /// </summary>
        public void TestDraw_连续两份快照必须让第一份的飞行渲染出来()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                var before = HandUids(rig, 1);

                // 快照 A：自己抽 1 张（真实链路）
                rig.Host.Game.TurnManager.DrawCardsForPlayer(1, 1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.LastDrawOriginsForTest > 0, 15000),
                    "抽 1 张后应识别出「从牌堆起飞」的起点");

                var drawn = HandUids(rig, 1).FirstOrDefault(u => !before.Contains(u));
                Assert.IsFalse(string.IsNullOrEmpty(drawn), "抽牌后手牌应多出一张新 uid");
                var ui = rig.Arena.CardUIForTest(drawn);
                Assert.IsNotNull(ui, "抽到的卡应已登记 `_cardUIMap`");
                float d0 = ui.GlobalPosition.DistanceTo(ui.TargetPosition);
                Assert.IsTrue(d0 > 40f, $"起飞第一帧应离手牌位很远（实际 {d0:F1}px）");

                // 快照 B：对手抽 1 张 —— 有结构变化 ⇒ 一定会触发整层重建
                rig.Host.Game.TurnManager.DrawCardsForPlayer(2, 1);
                rig.Host.PushSnapshot();

                // 模拟真机帧序：网络送达 → 先父（ArenaOl，消费快照队列）后子（CardUI，跑插值）
                // 🔴 必须带网络泵：只 `PushSnapshot()` 服务端不会把快照送到客户端，
                //    少了这两行这条用例会**假绿**（B 根本没到，什么都没发生）。
                for (int i = 0; i < 4; i++)
                {
                    LocalMatchLauncher.Instance?.PumpOnce(0.05);
                    if (rig.Arena != null && GodotObject.IsInstanceValid(rig.Arena))
                        rig.Arena._Process(0.016);
                    if (ui != null && GodotObject.IsInstanceValid(ui) && ui.IsInsideTree())
                        ui._Process(0.016);
                }

                Assert.IsTrue(ui != null && GodotObject.IsInstanceValid(ui) && ui.IsInsideTree(),
                    "冷却期内抽到的卡节点不得被销毁 —— 否则 `CardUI._Process` 一次都跑不到，"
                    + "真机上就是「零帧」：卡直接出现在手牌（用户报的原状）");
                Assert.IsTrue(ReferenceEquals(ui, rig.Arena.CardUIForTest(drawn)),
                    "冷却期内不得重建节点（重建 ⇒ 动画从当前位置重头开始，观感是「一顿一顿」）");

                float dAfter = ui.GlobalPosition.DistanceTo(ui.TargetPosition);
                Assert.IsTrue(dAfter < d0 - 5f,
                    $"冷却期内必须真的渲染出位移（{d0:F1} → {dAfter:F1}px）；"
                    + "位置没变说明帧被 `_Process` 的父先子后顺序吃掉了");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        public void TestDraw_大量手牌连续抽牌_飞行和落位都右压左()
        {
            using var rig = StartRig();
            var arena = rig.Arena;
            void Draw(int count)
            {
                int before = HandUids(rig, 1).Count;
                rig.Host.Game.TurnManager.DrawCardsForPlayer(1, count);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(arena, () =>
                    arena.GetNode<Control>("Player1Area/HandContainer").GetChildren().OfType<CardUI>().Count()
                    == before + count, 15000), "应完整显示新手牌");
            }
            Draw(17);
            Draw(3);
            var cards = arena.GetNode<Control>("Player1Area/HandContainer").GetChildren()
                .OfType<CardUI>().OrderBy(c => c.TargetPosition.X).ToArray();
            Assert.IsTrue(cards.Length >= 20 && cards.Any(c => c.MoveZApplied), "应捕获拥挤手牌飞行中间态");
            for (int frame = 0; frame < 120; frame++)
            {
                for (int i = 1; i < cards.Length; i++)
                    Assert.IsTrue(cards[i].ZIndex > cards[i-1].ZIndex,
                        $"第 {frame} 帧右侧第 {i} 张应压住左邻");
                foreach (var card in cards) PumpCardUi(card, 1);
            }
            Assert.IsFalse(cards.Any(c => c.MoveZApplied), "到位后必须解除动画状态");

            // 对手的占位只有卡背，没有可依赖的 Instance.CurrentZone。
            int previous = HandUids(rig, 2).Count;
            rig.Host.Game.TurnManager.DrawCardsForPlayer(2, 18);
            rig.Host.PushSnapshot();
            var other = arena.GetNode<Control>("Player2Area/HandContainer");
            Assert.IsTrue(PumpUntilArena(arena, () => other.GetChildren().OfType<CardUI>().Count()
                == previous + 18, 15000), "对手应收到完整牌背");
            var backs = other.GetChildren().OfType<CardUI>().OrderBy(c => c.TargetPosition.X).ToArray();
            Assert.IsTrue(backs.All(c => !c.IsFaceUp) && backs.Any(c => c.MoveZApplied));
            for (int frame = 0; frame < 120; frame++)
            {
                for (int i = 1; i < backs.Length; i++)
                    Assert.IsTrue(backs[i].ZIndex > backs[i-1].ZIndex, "对手抽牌也应右压左");
                foreach (var card in backs) PumpCardUi(card, 1);
            }
        }

        // ==================== 辅助 ====================
        private static HashSet<string> HandUids(Rig rig, int seat)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            var hand = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.Hand, seat);
            if (hand == null) return set;
            foreach (var c in hand)
                if (c != null && !string.IsNullOrEmpty(c.UID)) set.Add(c.UID);
            return set;
        }

        private static int CountServerDeck(Rig rig, int seat)
        {
            var deck = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.Deck, seat);
            return deck?.Count ?? 0;
        }

        /// <summary>某座位手牌里"朝下的卡 UI"（对手手牌在客户端是卡背占位）。</summary>
        private static List<CardUI> HiddenHandUis(ArenaOl arena, int seat)
        {
            var list = new List<CardUI>();
            if (arena == null || !GodotObject.IsInstanceValid(arena)) return list;
            foreach (var kv in arena.CardUIsForTest)
            {
                var ui = kv.Value;
                if (ui == null || !GodotObject.IsInstanceValid(ui)) continue;
                if (!ui.IsInsideTree() || !ui.IsVisibleInTree()) continue;
                if (ui.IsFaceUp) continue;
                list.Add(ui);
            }
            return list;
        }

        // ==================== 泵（单测同步执行，引擎不会自己跑帧） ====================

        private static bool PumpUntilArena(ArenaOl arena, Func<bool> until, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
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
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                if (until != null && until()) return true;
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        /// <summary>
        /// headless 下 `SceneTree` 不跑帧 ⇒ `CardUI._Process` 不会自己推进，必须手动步进，
        /// 否则"位置不动"会被误读成"不收敛"。（本套件第一版就是这么假红的。）
        /// </summary>
        private static void PumpCardUi(CardUI ui, int frames, double delta = 0.05)
        {
            for (int i = 0; i < frames; i++)
            {
                if (ui == null || !GodotObject.IsInstanceValid(ui) || !ui.IsInsideTree()) return;
                ui._Process(delta);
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
