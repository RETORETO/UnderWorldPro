using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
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
    /// 【2026-11-08·7-1】分区脏重建守门。
    ///
    /// 7-1 的收益是"没变的分区别重跑"，风险**只有一种**：签名里少放了一项 ⇒ 那一项变了却不重建
    /// ⇒ 显示不刷新（而且往往只在特定操作序列下复现，肉眼极难定位）。
    ///
    /// 所以本套件的核心不是"跳没跳"，而是**第 ④ 条**：
    /// 同一份快照，分别以"分区重建"和"强制全量重建"两种模式跑一遍，**UI 状态指纹必须逐项一致**。
    /// 这是签名完备性唯一**可判定**的验证手段 —— 反复真机跑不能证明，但覆盖到的差异必然被抓。
    ///
    /// 另外三条各自钉住一类具体退化：
    ///   ① 零变化快照必须整段跳过（否则 7-1 等于没做）；
    ///   ② 抽牌只重放手牌分区（收益长什么样）；
    ///   ③ 跨区往返后 `_cardUIMap` 不得残留"指向已释放节点"的登记（分区化后没有全量清空兜底了）。
    /// </summary>
    public class PartialRebuildTests : TestRunner
    {
        /// <summary>起真对局会创建内嵌服务端 + 两条会话 + 整套 UI；不排空终结会命中 Godot 终结竞态。</summary>
        protected override bool CollectBetweenCases => true;

        /// <summary>与 18950 / 18973 / 18981 / 18987 / 18991 / 18995 / 18997 错开。</summary>

        /// <summary>
        /// 分区总数：第一批玩家区 5（Hand1/Hand2/Graveyard/Asset1/Asset2）+
        /// 第二批 6（Areas/AreaZone/Council/AttachSeal/Score/WorldDeck）。
        /// 改 `ArenaOl.RebuildPart` 就必须同步改这里 —— 断言"该跳的都跳了"全靠这个数。
        /// </summary>
        private const int TotalParts = 11;

        // ==================== 装配 ====================

        private sealed class Rig : System.IDisposable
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
                // 每个用例开头的 Sync 会推一份相同快照，绕过零变化快捷路径，避免空等 15 秒。
                rig.Arena.ForceNextRebuildForTest = true;
                return rig;
            }
            catch
            {
                rig.Dispose();
                throw;
            }
        }

        // ==================== 用例 ====================

        public void TestStagedReportSurvivesDetachAndMatchesImmediateSave()
        {
            using var rig = StartRig();
            var room = rig.Launcher.Host.Lobby.GetRoom(rig.Launcher.RoomId);
            var stats = new BotMatchPlayStatistics(rig.Host, room);
            string path = null;
            try
            {
                path = stats.Save(1);
                var expected = System.IO.File.ReadAllBytes(path);
                System.IO.File.Delete(path);
                var stages = stats.SaveStages(1);
                stats.Dispose();
                stats = null;
                int pauses = 0;
                foreach (string saved in stages)
                {
                    if (saved == null)
                    {
                        pauses++;
                        Assert.IsFalse(System.IO.File.Exists(path));
                    }
                    else Assert.AreEqual(path, saved);
                }
                Assert.IsTrue(pauses >= 2);
                Assert.IsTrue(expected.SequenceEqual(System.IO.File.ReadAllBytes(path)));
            }
            finally
            {
                stats?.Dispose();
                if (path != null) System.IO.File.Delete(path);
            }
        }

        public void TestPlayerProjectionPreservesBothSeatsAndDeckPeek()
        {
            using var rig = StartRig();
            var game = rig.Host.Game;
            var deck = game.DeckManager.GetDeckPlayer1();
            Assert.IsTrue(deck.Count > 2);
            void Verify()
            {
                var full = game.BuildSnapshot();
                var source = game.BuildPlayerProjectionSource();
                full.DeckTopPeekPlayers = new List<int> { 1 };
                source.DeckTopPeekPlayers = new List<int> { 1 };
                for (int seat = 1; seat <= 2; seat++)
                {
                    var expected = Script.Net.SnapshotFilter.ForLocalPlayer(full, seat);
                    var actual = Script.Net.SnapshotFilter.ForLocalPlayer(source, seat);
                    Assert.IsTrue(Script.Net.SnapshotSerializer.Serialize(expected) ==
                        Script.Net.SnapshotSerializer.Serialize(actual), "Seat projection mismatch");
                    Assert.IsTrue(seat == 1 ? actual.DeckTopReveal?.Uid == deck[0].UID : actual.DeckTopReveal == null);
                    var back = actual.Zones.Last(x => x.Zone == CardZone.Deck && x.ZoneOwnerId == 1);
                    back.StableId = -999;
                    Assert.IsTrue(source.Zones.All(x => x.StableId != -999));
                }
            }
            Verify();
            var previous = game.BuildPlayerProjectionSource().Zones
                .Where(x => x.Zone == CardZone.Deck && x.ZoneOwnerId == 1).ToArray();
            var drawn = deck[0];
            deck.RemoveAt(0);
            try
            {
                var after = game.BuildPlayerProjectionSource().Zones
                    .Where(x => x.Zone == CardZone.Deck && x.ZoneOwnerId == 1).ToArray();
                for (int i = 1; i < after.Length; i++)
                    Assert.IsTrue(ReferenceEquals(previous[i + 1], after[i]), "抽顶后复用未变化的私有牌背");
                Verify();
            }
            finally { deck.Insert(0, drawn); }
            Verify();
            (deck[0], deck[2]) = (deck[2], deck[0]);
            try { Verify(); }
            finally { (deck[0], deck[2]) = (deck[2], deck[0]); }
            Verify();
        }

        public void TestPreparedFrameRejectsCoalescedOrReplacedSnapshot()
        {
            var queue = new Script.Net.SnapshotApplicationQueue();
            var before = new Script.Net.GameSnapshot();
            var next = new Script.Net.GameSnapshot();
            queue.MarkApplied(before);
            queue.Enqueue(next);
            var plan = new ArenaOl.PreparedFrame(before, next, new(), false);
            Assert.IsTrue(plan.Matches(queue.Applied, queue.Latest));
            queue.Enqueue(new Script.Net.GameSnapshot());
            Assert.IsFalse(plan.Matches(queue.Applied, queue.Latest));
            queue.Reset();
            queue.Enqueue(next);
            Assert.IsFalse(plan.Matches(queue.Applied, queue.Latest));
        }

        /// <summary>
        /// ① 权威状态没变、但**被迫**走一次卡片层重建 ⇒ **全部分区**（玩家区 5 + 第二批 6）跳过，
        /// 且手牌节点**实例引用不变**。
        ///
        /// 为什么用 `ForceNextRebuildForTest` 而不是"直接推一份相同快照"：A1 已经做了
        /// "零变化 ⇒ 卡片层整段跳过"（比 7-1 更激进，连遍历都不做），所以相同快照根本进不到
        /// `RebuildCardLayer`，比不出 7-1 有没有生效。钩子只绕过那一道快捷路径，分区逻辑本身照常跑。
        ///
        /// 断言用"节点引用不变"而不是"耗时为 0"：headless 的时序不可信，节点是否被替换才是一票否决。
        /// </summary>
        public void Test签名一致时玩家区整段跳过()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Sync(rig);   // 先让队列里积压的快照排空，基线才有意义

                var hand = HandUids(rig, 1);
                Assert.IsTrue(hand.Count > 0, "前置条件：座位1 应有手牌");
                var before = hand.ToDictionary(uid => uid, uid => rig.Arena.CardUIForTest(uid));
                foreach (var kv in before)
                    Assert.IsNotNull(kv.Value, $"前置条件：手牌 {kv.Key} 应已渲染（否则比不出'有没有重建'）");

                int count = rig.Arena.RebuildCountForTest;
                rig.Arena.ForceNextRebuildForTest = true;
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.RebuildCountForTest > count, 15000),
                    "强制重建后应完成一次卡片层重建（钩子没生效 ⇒ 测不到分区逻辑）");

                Assert.AreEqual("", rig.Arena.LastRebuiltPartsForTest,
                    $"签名一致 ⇒ 一个分区都不该重放（实际重放了 {rig.Arena.LastRebuiltPartsForTest}）");
                Assert.AreEqual(TotalParts, rig.Arena.LastSkippedPartsForTest,
                    $"{TotalParts} 个分区应全部跳过（实际跳过 {rig.Arena.LastSkippedPartsForTest} 个）");

                foreach (var kv in before)
                {
                    var after = rig.Arena.CardUIForTest(kv.Key);
                    Assert.IsTrue(ReferenceEquals(kv.Value, after),
                        $"手牌 {kv.Key} 的节点被替换了 ⇒ 该分区其实被重建过（跳过没生效）");
                }
            }
            finally { rig?.Dispose(); }
        }

        /// <summary>
        /// ② 抽 1 张牌 ⇒ **只**重放手牌分区（视角 P1 ⇒ `Hand1`）。
        ///
        /// 墓地/资产/对手手牌都不该动：它们的内容没变，重建它们纯属浪费。
        /// </summary>
        public void Test抽牌_只重放手牌分区()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Sync(rig);
                Assert.AreEqual(1, rig.Arena.ViewSeatForTest, "本用例前提是视角＝座位1（分区名的座位后缀才确定）");

                var p1Before = HandUids(rig, 1).ToDictionary(uid => uid, uid => rig.Arena.CardUIForTest(uid));
                // 客户端只拿到对手占位 UID，不能用服务端真实牌号查显示节点。
                var p2Hand = rig.Launcher.Seat1.MatchView.ClientZoneManager.GetZoneCards(CardZone.Hand, 2)
                    .ToDictionary(card => card.UID, card => rig.Arena.CardUIForTest(card.UID));
                Assert.IsTrue(p2Hand.Count > 0, "应能看到对手手牌占位");

                int count = rig.Arena.RebuildCountForTest;
                rig.Host.Game.TurnManager.DrawCardsForPlayer(1, 1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.RebuildCountForTest > count, 15000),
                    "抽牌后应完成一次重建");

                Assert.AreEqual("Hand1", rig.Arena.LastRebuiltPartsForTest,
                    $"抽自己的牌应只重放 Hand1（实际 {rig.Arena.LastRebuiltPartsForTest}）");
                Assert.AreEqual(TotalParts - 1, rig.Arena.LastSkippedPartsForTest,
                    $"其余 {TotalParts - 1} 个分区应跳过（实际跳过 {rig.Arena.LastSkippedPartsForTest} 个）");

                // 对手手牌节点必须原封不动 —— 它是最容易被"顺手整桌重建"波及的一区。
                foreach (var pair in p1Before)
                    Assert.IsTrue(pair.Value != null && ReferenceEquals(pair.Value, rig.Arena.CardUIForTest(pair.Key)),
                        $"抽牌不能替换原有手牌 {pair.Key}");
                foreach (var pair in p2Hand)
                    Assert.IsTrue(pair.Value != null && ReferenceEquals(pair.Value, rig.Arena.CardUIForTest(pair.Key)),
                        $"抽牌不能替换对手的手牌占位 {pair.Key}");
            }
            finally { rig?.Dispose(); }
        }

        public void Test地区换位赢取和补位_保留未离场槽位与独立分数映射()
        {
            using var rig = StartRig();
            Sync(rig);
            var game = rig.Host.Game;
            var manager = game.AreaManager;
            var areas = manager.GetOrderedAreaInstances();
            Assert.IsTrue(areas.Count >= 3, "至少需要三个地区");
            var a = areas[0];
            var b = areas[1];
            var c = areas[2];
            var first = rig.Arena.AreaSlotForTest(a.UID);
            var second = rig.Arena.AreaSlotForTest(b.UID);
            var third = rig.Arena.AreaSlotForTest(c.UID);
            var face = first.GetAreaCardUI();
            var role = FirstHandCard(rig, 1);
            game.ZoneManager.MoveToArea(role, a.UID, 1);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            var roleUi = rig.Arena.CardUIForTest(role.UID);
            Assert.IsNotNull(roleUi, "地区内应已有角色");

            manager.RegisterArea(a.UID, 2, a);
            manager.RegisterArea(b.UID, 1, b);
            Sync(rig);
            Assert.IsTrue(ReferenceEquals(first, rig.Arena.AreaSlotForTest(a.UID))
                && ReferenceEquals(second, rig.Arena.AreaSlotForTest(b.UID)), "纯换位应保留槽位");
            Assert.IsTrue(first.AreaIndex == 2 && first.GetIndex() == 1 && first.Name.ToString() == "AreaSlot_2"
                && second.AreaIndex == 1 && second.GetIndex() == 0 && second.Name.ToString() == "AreaSlot_1",
                "交换后场景顺序、名字与地区序号必须一致");
            Assert.IsTrue(ReferenceEquals(face, first.GetAreaCardUI())
                && ReferenceEquals(roleUi, rig.Arena.CardUIForTest(role.UID)), "换位保留地区卡和角色节点");

            manager.UnregisterArea(b.UID);
            manager.ShiftSlotIndicesFrom(1);
            game.ZoneManager.MoveToScore(b, 1);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            var score = rig.Arena.AnyCardUIForTest(b.UID);
            Assert.IsTrue(score is AreaCardUI && !second.IsInsideTree() && second.IsQueuedForDeletion(),
                "被赢取的地区应转入分数区，旧槽位退出");
            Assert.IsTrue(first.AreaIndex == 1 && third.AreaIndex == 2
                && ReferenceEquals(first, rig.Arena.AreaSlotForTest(a.UID)), "移除后剩余槽位原地前移");

            var next = manager.DrawNewArea();
            Assert.IsNotNull(next, "牌库应能补位");
            manager.RegisterArea(next.UID, areas.Count, next);
            Sync(rig);
            Assert.IsNotNull(rig.Arena.AreaSlotForTest(next.UID), "补位应创建新槽位");
            Assert.IsTrue(ReferenceEquals(third, rig.Arena.AreaSlotForTest(c.UID))
                && ReferenceEquals(score, rig.Arena.AnyCardUIForTest(b.UID)), "补位不得替换留场槽位或分数区卡牌");
            Assert.IsFalse(rig.Arena.LastRebuiltPartsForTest.Contains("Score", StringComparison.Ordinal),
                "仅补位无需重建分数区");
            var prize = FirstHandCard(rig, 1);
            game.ZoneManager.MoveToScore(prize, 1);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            var prizeUi = rig.Arena.CardUIForTest(prize.UID);
            Assert.IsNotNull(prizeUi);
            Assert.IsTrue(ReferenceEquals(score, rig.Arena.AnyCardUIForTest(b.UID)), "同侧追加得分应复用地区牌");
            var other = FirstHandCard(rig, 2);
            game.ZoneManager.MoveToScore(other, 2);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            Assert.IsTrue(ReferenceEquals(prizeUi, rig.Arena.CardUIForTest(prize.UID))
                && ReferenceEquals(score, rig.Arena.AnyCardUIForTest(b.UID)), "对手得分应保留本方两类牌");
            AssertNoInvalidMap(rig, "地区换位、赢取、补位");
            CompareWithFullRebuild(rig, "地区换位、赢取、补位");
        }

        public void Test离手池有上限且强制重建会回收()
        {
            using var rig = StartRig();
            Sync(rig);
            var game = rig.Host.Game;
            game.TurnManager.DrawCardsForPlayer(1, 10);
            Sync(rig);
            var cards = game.ZoneManager.GetZoneCards(CardZone.Hand, 1).Take(13).ToArray();
            Assert.AreEqual(13, cards.Length, "应有足够手牌覆盖容量边界");
            var originals = cards.Select(card => rig.Arena.CardUIForTest(card.UID)).ToArray();
            foreach (var card in cards) game.ZoneManager.MoveToGraveyard(card, 1);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            var idle = originals.Where(ui => GodotObject.IsInstanceValid(ui) && !ui.IsQueuedForDeletion()).ToArray();
            Assert.AreEqual(12, idle.Length, "同席最多缓存 12 张离手牌");
            Assert.IsTrue(idle.All(ui => !ui.IsInsideTree()), "缓存节点不应留在场景树");
            CompareWithFullRebuild(rig, "大量离手");
            Assert.IsTrue(idle.All(ui => !GodotObject.IsInstanceValid(ui)), "全量重建应释放所有缓存节点");
        }

        public void Test连续封印复用同宿主节点并正确回手()
        {
            using var rig = StartRig();
            Sync(rig);
            var game = rig.Host.Game;
            var host = FirstHandCharacter(rig, 1);
            game.ZoneManager.MoveToArea(host, game.AreaManager.GetOrderedAreaUids()[0], 1);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            var first = FirstHandCard(rig, 1);
            var original = rig.Arena.CardUIForTest(first.UID);
            original.SetTargetHighlight(true);
            original.SetSelected(true);
            Assert.IsTrue(game.TurnManager.SealCard(first, host), "第一张封印应成功");
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            var kept = rig.Arena.CardUIForTest(first.UID);
            Assert.IsNotNull(kept, "第一张封印应登记节点");
            Assert.IsTrue(!original.IsInsideTree() && !original.IsQueuedForDeletion(), "离手节点应在池中等待复用");
            Assert.IsFalse(original.IsTargetHighlighted || original.IsSelected, "入池应清除交互状态");
            var hostUi = rig.Arena.CardUIForTest(host.UID);
            int hostSetups = hostUi.SetupCountForTest;
            int firstSetups = kept.SetupCountForTest;
            int rowsBeforeSeal = rig.Arena.RowLayoutsForTest;
            var second = FirstHandCard(rig, 1);
            Assert.IsTrue(game.TurnManager.SealCard(second, host), "第二张封印应成功");
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            Assert.IsTrue(ReferenceEquals(kept, rig.Arena.CardUIForTest(first.UID)),
                "连续封印不应重建原有封印节点");
            Assert.IsTrue(!kept.Visible, "已折叠卡不应再次显示");
            Assert.AreEqual(rowsBeforeSeal, rig.Arena.RowLayoutsForTest, "A collapsed seal should not reposition the row");
            Assert.AreEqual(firstSetups, kept.SetupCountForTest, "追加封印不应重绘已折叠牌");
            Assert.IsTrue(ReferenceEquals(hostUi, rig.Arena.CardUIForTest(host.UID)));
            Assert.AreEqual(hostSetups, hostUi.SetupCountForTest, "仅封印数量变化应只更新宿主角标");
            game.ZoneManager.MoveToHand(first, 1);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            var returned = rig.Arena.CardUIForTest(first.UID);
            Assert.IsTrue(returned != null && returned.Visible && !ReferenceEquals(kept, returned),
                "回手后应清理折叠节点并显示手牌");
            Assert.IsTrue(ReferenceEquals(original, returned), "原手牌节点应在解除封印后复用");
            CompareWithFullRebuild(rig, "连续封印后回手");
        }

        public void Test争夺区横置与换区保留未移动角色()
        {
            using var rig = StartRig();
            Sync(rig);
            var game = rig.Host.Game;
            var areas = game.AreaManager.GetOrderedAreaUids();
            Assert.IsTrue(areas.Count >= 2, "需要两个地区");
            // 同排断言需要确定的入场位置。混乱会在 MoveToArea 内随机改换地区。
            bool FixedArea(Script.Game.Entities.CardInstance c)
                => !Script.Manager.ConfusionEntryRule.HasConfusion(c, game.EffectEngine);
            var first = FirstHandCharacter(rig, 1, FixedArea);
            Assert.IsNotNull(first, "需要一张可定点入场的角色卡");
            game.ZoneManager.MoveToArea(first, areas[0], 1);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            var kept = rig.Arena.CardUIForTest(first.UID);
            Assert.IsNotNull(kept, "角色应已在场");
            int initialSetups = kept.SetupCountForTest;

            var second = FirstHandCharacter(rig, 1, FixedArea);
            Assert.IsNotNull(second, "需要第二张可定点入场的角色卡");
            game.ZoneManager.MoveToArea(second, areas[0], 1);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            var moved = rig.Arena.CardUIForTest(second.UID);
            Assert.IsTrue(ReferenceEquals(kept, rig.Arena.CardUIForTest(first.UID)), "同排新增不能替换已有角色");
            Assert.IsTrue(moved != null && moved.GetParent() == kept.GetParent(), "两张卡应在同一半区");
            Assert.AreEqual(initialSetups, kept.SetupCountForTest, "同排新增不应重绘原牌");
            int rowsBeforeStats = rig.Arena.RowLayoutsForTest;
            int priorPower = first.CurrentPower;
            first.CurrentPower++;
            Sync(rig);
            Assert.AreEqual(priorPower + 1, kept.Instance.CurrentPower);
            Assert.AreEqual(initialSetups, kept.SetupCountForTest, "势力变化只应更新数值");
            Assert.AreEqual(rowsBeforeStats, rig.Arena.RowLayoutsForTest, "势力变化无需整排重新排版");
            int neighborSetups = moved.SetupCountForTest;

            first.SetTapped(true);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            Assert.IsTrue(ReferenceEquals(kept, rig.Arena.CardUIForTest(first.UID)) && kept.IsTapped,
                "横置必须原地更新");
            Assert.IsTrue(ReferenceEquals(moved, rig.Arena.CardUIForTest(second.UID)), "横置不应替换同排其他卡");
            Assert.AreEqual(neighborSetups, moved.SetupCountForTest, "横置不应重绘同排其他卡");
            int tappedSetups = kept.SetupCountForTest;
            game.ZoneManager.MoveToArea(second, areas[1], 1);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            var after = rig.Arena.CardUIForTest(second.UID);
            Assert.IsTrue(after != null && after.GetParent() != kept.GetParent(), "换区后应挂在新的地区");
            Assert.IsTrue(ReferenceEquals(kept, rig.Arena.CardUIForTest(first.UID)), "换区不能替换留在原地的卡");
            int layouts = rig.Arena.RowLayoutsForTest;
            first.SetTapped(false);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            Assert.AreEqual(layouts + 1, rig.Arena.RowLayoutsForTest, "Only the untapped card's row needs layout");
            Assert.IsTrue(ReferenceEquals(after, rig.Arena.CardUIForTest(second.UID)));
            Assert.AreEqual(tappedSetups, kept.SetupCountForTest, "换区不应重绘留在原地的卡");
            AssertNoInvalidMap(rig, "争夺区换区");
            CompareWithFullRebuild(rig, "争夺区横置与换区");
        }

        public void Test秘社横置复用双方节点并同步朝向()
        {
            using var rig = StartRig();
            Sync(rig);
            var game = rig.Host.Game;
            var own = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 1).First();
            var other = game.ZoneManager.GetZoneCards(CardZone.CouncilZone, 2).First();
            var ownUi = rig.Arena.AnyCardUIForTest(own.UID) as CouncilCardUI;
            var otherUi = rig.Arena.AnyCardUIForTest(other.UID) as CouncilCardUI;
            Assert.IsNotNull(ownUi);
            Assert.IsNotNull(otherUi);
            var initial = ownUi.TargetPosition;
            bool initialTapped = own.IsTapped;
            own.IsTapped = !own.IsTapped;
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            Assert.IsTrue(ReferenceEquals(ownUi, rig.Arena.AnyCardUIForTest(own.UID)));
            Assert.IsTrue(ReferenceEquals(otherUi, rig.Arena.AnyCardUIForTest(other.UID)));
            Assert.AreEqual(own.IsTapped, ownUi.IsTapped);
            var tappedOrigin = ownUi.TargetPosition;
            own.IsTapped = initialTapped;
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            // 模拟重置动画只走了一帧就收到下一张不改变秘社区的快照。
            ownUi.GlobalPosition = tappedOrigin;
            ownUi._Process(1.0 / 60);
            rig.Arena.SyncSmoothTargetsForTest();
            for (int frame = 0; frame < 120; frame++) ownUi._Process(1.0 / 60);
            Assert.IsTrue(ownUi.GlobalPosition.DistanceTo(initial) < 0.1f,
                $"重置后秘社必须归位，起点 {initial}，实位 {ownUi.GlobalPosition}，目标 {ownUi.TargetPosition}");
            CompareWithFullRebuild(rig, "单方秘社重置");
        }

        public void Test资产横置和墓地追加保留原节点()
        {
            using var rig = StartRig();
            Sync(rig);
            var game = rig.Host.Game;
            var asset = FirstHandCard(rig, 1);
            game.ZoneManager.MoveToAsset(asset, 1);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            var original = rig.Arena.CardUIForTest(asset.UID);
            Assert.IsNotNull(original, "资产需要已渲染");
            asset.IsTapped = true;
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            Assert.IsTrue(ReferenceEquals(original, rig.Arena.CardUIForTest(asset.UID)) && original.IsTapped,
                "横置资产要原地更新");
            game.ZoneManager.MoveToGraveyard(asset, 1);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            var grave = rig.Arena.AnyCardUIForTest(asset.UID) as CardUI;
            Assert.IsTrue(grave != null && !grave.IsTapped && !grave.CanDrag, "墓地卡立置且不可拖动");
            game.ZoneManager.MoveToGraveyard(FirstHandCard(rig, 1), 1);
            game.ZoneManager.MoveToGraveyard(FirstHandCard(rig, 2), 2);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            Assert.IsTrue(ReferenceEquals(grave, rig.Arena.AnyCardUIForTest(asset.UID)), "追加墓地卡应保留原节点");
            CompareWithFullRebuild(rig, "资产横置、双方墓地追加");
        }

        /// <summary>
        /// ③ 跨区往返（手牌 → 争夺区 → 手牌）后，`_cardUIMap` 里那张卡的登记必须指向
        /// **仍存活、且挂在正确容器里**的节点。
        ///
        /// 这条钉的是分区化引入的新风险：重建手牌时若按"上次的 uid 列表"盲摘映射，
        /// 会把争夺区那次重建刚写入的新节点摘掉 ⇒ 卡还在画面上，但 `ApplyAll` / `SyncSmoothTargets`
        /// 拿到的映射是空的 ⇒ 变成"看得见、不响应、也不跟着排版走"的幽灵卡。
        /// </summary>
        public void Test跨区往返_映射不残留幽灵卡()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Sync(rig);

                string areaUid = FirstAreaUid(rig);
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "前置条件：应至少有一个地区");
                var inst = FirstHandCard(rig, 1);
                Assert.IsNotNull(inst, "前置条件：座位1 应有手牌");

                // 手牌 → 争夺区
                rig.Host.Game.ZoneManager.MoveToArea(inst, areaUid, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                Sync(rig);
                var inArea = rig.Arena.CardUIForTest(inst.UID);
                Assert.IsNotNull(inArea, "进争夺区后应渲染出卡 UI");
                Assert.IsTrue(inArea.Instance != null && inst.UID == inArea.Instance.UID,
                    "争夺区节点必须绑在同一个 uid 上（绑错＝映射写到了别的卡）");

                // 争夺区 → 手牌（风险方向：手牌区先重建并写入映射，争夺区随后重建）
                rig.Host.Game.ZoneManager.MoveToHand(inst, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                Sync(rig);

                var back = rig.Arena.CardUIForTest(inst.UID);
                Assert.IsNotNull(back, "回手牌后映射必须仍指向一个活节点（为空＝幽灵卡）");
                Assert.IsTrue(GodotObject.IsInstanceValid(back), "映射指向的节点必须仍然有效（不得是已 QueueFree 的）");
                Assert.AreEqual(CardZone.Hand, inst.CurrentZone, "前置条件：服务端这张卡应已回手牌");
                var handCtr = back.GetParent();
                Assert.IsNotNull(handCtr, "节点必须有父容器（无父＝被摘下来但没挂回去）");
                Assert.IsTrue(handCtr.GetChildCount() > 0, "父容器不是空壳");

                // 争夺区 → 墓地：卡离开争夺区后，`_cardUIMap`（主表）里**不得**残留它的登记。
                // 墓地卡只登记在 `_graveyardCardUIMap`（见 `RegisterGraveyardCardUI` 的注释），
                // 主表残留 ＝ 映射指向了被争夺区容器清掉的旧节点 ⇒ `SyncSmoothTargets` / `ApplyAll`
                // 拿到无效节点后静默跳过（表现：这张卡永不跟着排版走、也不会飞）。
                // 最后一张角色离开后，空半区仍须清掉旧映射。
                rig.Host.Game.ZoneManager.MoveToArea(inst, areaUid, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                Sync(rig);
                rig.Host.Game.ZoneManager.MoveToGraveyard(inst, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                Sync(rig);

                Assert.AreEqual(CardZone.Graveyard, inst.CurrentZone, "前置条件：服务端这张卡应已进墓地");
                Assert.IsNull(rig.Arena.CardUIForTest(inst.UID),
                    "进墓地后主表**不得**残留该 uid（墓地卡只归 `_graveyardCardUIMap`；残留＝映射指向已释放节点）");
                var graveUi = rig.Arena.AnyCardUIForTest(inst.UID);
                Assert.IsNotNull(graveUi, "墓地必须有一个活节点");
                Assert.IsTrue(GodotObject.IsInstanceValid(graveUi), "墓地节点必须有效");
            }
            finally { rig?.Dispose(); }
        }

        /// <summary>
        /// ④ **核心**：同一份快照，"分区重建"与"强制全量重建"产出的 UI 状态指纹必须逐项一致。
        ///
        /// 做法：先正常跑一段操作（分区模式，一路增量跳过来），记指纹 A；
        /// 再临时打开 `ForceFullRebuild` 推**同样内容**的快照（等价改造前的整桌重建），记指纹 B。
        /// A ≠ B ⇒ 某个分区的"跳过"留下了脏状态（该重建没重建），或该清的映射/节点没清。
        ///
        /// 逐步比对（而不是最后比一次）：漂移越早暴露，越容易定位到是哪一步、哪个区。
        /// </summary>
        public void Test分区重建与全量重建的UI指纹一致()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Sync(rig);

                CompareWithFullRebuild(rig, "开局");
                for (int i = 0; i < 2; i++)
                {
                    rig.Host.Game.TurnManager.DrawCardsForPlayer(1, 1);
                    Sync(rig);
                    CompareWithFullRebuild(rig, $"抽牌#{i + 1}");
                }

                string areaUid = FirstAreaUid(rig);
                if (!string.IsNullOrEmpty(areaUid))
                {
                    var inst = FirstHandCard(rig, 1);
                    if (inst != null)
                    {
                        rig.Host.Game.ZoneManager.MoveToArea(inst, areaUid, 1);
                        rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                        Sync(rig);
                        CompareWithFullRebuild(rig, "手牌→争夺区");

                        rig.Host.Game.ZoneManager.MoveToHand(inst, 1);
                        rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                        Sync(rig);
                        CompareWithFullRebuild(rig, "争夺区→手牌");
                    }
                }

                // 墓地是第三个分区：进墓地会同时动"手牌"和"墓地"两区，正好验证跨区时的清理顺序。
                var dying = FirstHandCard(rig, 1);
                if (dying != null)
                {
                    rig.Host.Game.ZoneManager.MoveToGraveyard(dying, 1);
                    rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                    Sync(rig);
                    CompareWithFullRebuild(rig, "手牌→墓地");
                }
            }
            finally { rig?.Dispose(); }
        }

        /// <summary>
        /// ⑤ 跑一串真实操作序列，**每一步**之后四张 UI 映射都不得指向无效节点。
        ///
        /// 这是分区化之后最关键的一条通用守门：改造前 `ClearAllUI` 每份快照把四张表全清，
        /// 任何"销毁节点忘了摘映射"的路径都被自动掩盖；分区化后必须每处自己摘，而这类遗漏
        /// **完全不报错**（`ApplyAll` / `SyncSmoothTargets` 拿到无效节点静默跳过），
        /// 表现只是"某张卡不再跟着排版走"。静态检查覆盖不到（销毁点分散在 8 处），只能运行时断言。
        ///
        /// 🔴 必须泵过一帧再断言：`QueueFree` 是延迟释放，当帧 `IsInstanceValid` 仍为 true。
        /// </summary>
        public void Test操作序列全程_映射不得指向无效节点()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Sync(rig);
                AssertNoInvalidMap(rig, "开局");

                for (int i = 0; i < 2; i++)
                {
                    rig.Host.Game.TurnManager.DrawCardsForPlayer(1, 1);
                    Sync(rig);
                    AssertNoInvalidMap(rig, $"抽牌#{i + 1}");
                }

                string areaUid = FirstAreaUid(rig);
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "前置条件：应至少有一个地区");

                var a = FirstHandCard(rig, 1);
                Assert.IsNotNull(a, "前置条件：座位1 应有手牌");
                rig.Host.Game.ZoneManager.MoveToArea(a, areaUid, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                Sync(rig);
                AssertNoInvalidMap(rig, "手牌→争夺区");

                rig.Host.Game.ZoneManager.MoveToHand(a, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                Sync(rig);
                AssertNoInvalidMap(rig, "争夺区→手牌");

                rig.Host.Game.ZoneManager.MoveToArea(a, areaUid, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                Sync(rig);
                a.SetTapped(true);
                Sync(rig);
                AssertNoInvalidMap(rig, "争夺区横置");

                rig.Host.Game.ZoneManager.MoveToGraveyard(a, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                Sync(rig);
                AssertNoInvalidMap(rig, "争夺区→墓地");

                var b = FirstHandCard(rig, 1);
                if (b != null)
                {
                    rig.Host.Game.ZoneManager.MoveToAsset(b, 1);
                    rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                    Sync(rig);
                    AssertNoInvalidMap(rig, "手牌→资产");
                }
            }
            finally { rig?.Dispose(); }
        }

        /// <summary>
        /// ⑥ 源码契约：`ArrangeAll` / `SyncSmoothTargets` 必须排在**所有分区重放之后**（顺序不得被调换）。
        ///
        /// 分区化之后很容易被人"顺手"把排版提到某个分区重建之前以省一次遍历，
        /// 那样该分区的卡会先按旧子节点数排版、再被重建 ⇒ 位置错乱（且只在特定区变时出现）。
        ///
        /// 同时钉住第二批的两条**顺序**约束（它们是"造得出来但跑不对"的那类错）：
        ///  · `Council` 必须先于 `AttachSeal`（后者按 `_councilCardUIMap` 找秘社宿主）；
        ///  · `Areas` 必须先于 `Score`（先撤旧槽，再登记赢取的卡）。
        /// </summary>
        public void Test源码契约_排版必须在所有分区重放之后()
        {
            string body = ReadSource("Script/UI/ArenaOl.cs");
            int layer = body.IndexOf("private void RebuildCardLayer(", StringComparison.Ordinal);
            Assert.IsTrue(layer > 0, "找不到 RebuildCardLayer（改名了就更新本用例）");

            string method = body.Substring(layer, Math.Min(20000, body.Length - layer));
            int clear = method.IndexOf("ClearAllUI()", StringComparison.Ordinal);
            int firstPart = method.IndexOf("RebuildHandPart(", StringComparison.Ordinal);
            int lastPart = method.IndexOf("RebuildWorldDeck(", StringComparison.Ordinal);
            int arrange = method.IndexOf("ArrangeAll()", StringComparison.Ordinal);
            int sync = method.IndexOf("SyncSmoothTargets()", StringComparison.Ordinal);

            Assert.IsTrue(clear > 0, "牌库/玩家区之前必须有整桌清空（换局/换视角的全量路径）");
            Assert.IsTrue(firstPart > clear, "玩家区分区重放必须排在清空之后");
            Assert.IsTrue(lastPart > firstPart, "第二个分区（RebuildWorldDeck）必须排在玩家区之后");
            Assert.IsTrue(arrange > lastPart, "🔴 ArrangeAll 必须在**所有**分区重放之后（含第二批的 WorldDeck）");
            Assert.IsTrue(sync > arrange, "🔴 SyncSmoothTargets 必须在 ArrangeAll 之后");
            // 反向：不得在分区重放之前就排版（那是最容易引入的错序）
            Assert.IsTrue(firstPart < arrange, "手牌分区重放必须夹在清空与排版之间");

            int council = method.IndexOf("RebuildCouncils(", StringComparison.Ordinal);
            int attach = method.IndexOf("RebuildAttachmentsAndSeals(", StringComparison.Ordinal);
            Assert.IsTrue(council > 0 && attach > council,
                "🔴 Council 必须在 AttachSeal 之前（AttachSeal 按 `_councilCardUIMap` 找秘社宿主）");

            int areas = method.IndexOf("RebuildAreas(", StringComparison.Ordinal);
            int score = method.IndexOf("RebuildScoreZone(", StringComparison.Ordinal);
            Assert.IsTrue(areas > 0 && score > areas,
                "🔴 Areas 必须在 Score 之前（先撤旧槽，再登记赢取的卡）");
        }

        /// <summary>
        /// ⑦ 地区数值改变时，复用槽位并刷新统计。
        /// </summary>
        public void Test争夺区进出_更新地区统计且保留槽位()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Sync(rig);

                string areaUid = FirstAreaUid(rig);
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "前置条件：应至少有一个地区");
                // 必须挑**角色卡**：地区统计只算角色/附属/暗藏者（`AreaStatsCalculator.IsStatParticipant`），
                // 随便拿一张手牌进去，统计三元组可能一点不变 ⇒ 这条用例就白测了。
                // 🔴 必须挑"三项统计至少一项非 0"的角色卡：统计口径是**未横置**角色的
                // 调查+战斗+势力之和（`AreaStatsCalculator.ValueOf`），三项全 0 的纯触发型角色
                // 进争夺区后统计不变，无法验证标签刷新。
                var inst = FirstHandCharacter(rig, 1);
                Assert.IsNotNull(inst, "前置条件：座位1 手牌里应有一张角色卡（否则进争夺区不改变地区统计）");
                static int StatSum(Script.Game.Entities.CardInstance c) =>
                    c.CurrentInvestigation + c.CurrentStrength + c.CurrentPower;
                if (StatSum(inst) <= 0)
                {
                    var better = FirstHandCharacter(rig, 1, c => StatSum(c) > 0);
                    if (better != null) inst = better;
                }
                // 全零角色不能验证统计刷新，给测试实例补一点调查。
                if (StatSum(inst) <= 0)
                {
                    inst.CurrentInvestigation = 1;
                    Godot.GD.Print($"[PartialRebuild] 布景兜底：{inst.PlayerTemplate?.CardName} 三项统计全 0 ⇒ 设为调查 1");
                }
                Assert.IsTrue(StatSum(inst) > 0,
                    "前置条件：进争夺区的角色至少要有一项统计非 0（否则无法验证统计刷新）");

                var originalSlot = rig.Arena.AreaSlotForTest(areaUid);
                string slotsBefore = rig.Arena.AreaSlotsFingerprintForTest;

                rig.Host.Game.ZoneManager.MoveToArea(inst, areaUid, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                Sync(rig);

                string parts = rig.Arena.LastRebuiltPartsForTest;
                Assert.IsFalse(parts.Contains("Areas", StringComparison.Ordinal),
                    $"统计变化不应销毁槽位（实际 {parts}）");
                Assert.IsTrue(parts.Contains("AreaZone", StringComparison.Ordinal),
                    $"新进场的角色必须渲染（实际 {parts}）");
                Assert.IsTrue(parts.Contains("AttachSeal", StringComparison.Ordinal),
                    $"争夺区重建后必须更新附属（实际 {parts}）");
                Assert.IsFalse(parts.Contains("Score", StringComparison.Ordinal),
                    $"地区结构没变，无须重建分数区（实际 {parts}）");
                Assert.IsFalse(parts.Contains("Council", StringComparison.Ordinal),
                    $"秘社内容没变 ⇒ 不该重放（实际 {parts}）");

                // 槽位保持原引用，统计文案必须改变。
                Assert.IsTrue(originalSlot != null && ReferenceEquals(originalSlot, rig.Arena.AreaSlotForTest(areaUid)),
                    "数值刷新应保留原地区槽位");
                string slotsAfter = rig.Arena.AreaSlotsFingerprintForTest;
                Assert.AreNotEqual(slotsBefore, slotsAfter,
                    "卡进争夺区后地区槽位的统计文案必须变化（没变 ⇒ `RefreshStatsLabels` 没跑或被签名挡掉了）");

                CompareWithFullRebuild(rig, "手牌→争夺区（含地区统计变化）");

                // 再撤回来，统计要回落。
                rig.Host.Game.ZoneManager.MoveToHand(inst, 1);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                Sync(rig);
                Assert.AreEqual(slotsBefore, rig.Arena.AreaSlotsFingerprintForTest,
                    "卡离开争夺区后地区统计必须回到开局那份文案");
                CompareWithFullRebuild(rig, "争夺区→手牌");
            }
            finally { rig?.Dispose(); }
        }

        /// <summary>
        /// ⑧ 源码契约：第二批的**结构性依赖**必须靠 `Gen(上游)` 串签名表达，不得退化成 if 链或"再算一遍自己的签名"。
        ///
        /// 为什么必须是契约而不是行为用例：if 链也能跑对当前这几种上游，但每加一个新上游就得记得补一处，
        /// 而漏掉的表现是"上游重建了、下游继续用已销毁的节点"（静默、偶发、极难定位）。
        /// 代数把"要不要重放"变成签名的一部分，漏不掉；而"自己的签名"原则上**永远判不出**节点已被别人销毁。
        /// </summary>
        public void Test源码契约_第二批依赖必须用代数传播()
        {
            string src = StripCommentLines(ReadSource("Script/UI/ArenaOl.cs"));

            string areaZone = MethodWindow(src, "private string SigAreaZone(");
            Assert.IsTrue(areaZone.Length > 0, "找不到 SigAreaZone（改名了就更新本用例）");
            Assert.IsTrue(areaZone.Contains("Gen(RebuildPart.Areas)", StringComparison.Ordinal),
                "🔴 AreaZone 签名必须串地区代数：槽位换新会把挂在里面的争夺区卡节点一起销毁");

            string attachSeal = MethodWindow(src, "private string SigAttachSeal(");
            Assert.IsTrue(attachSeal.Length > 0, "找不到 SigAttachSeal（改名了就更新本用例）");
            foreach (var up in new[] { "Areas", "AreaZone", "Council" })
                Assert.IsTrue(attachSeal.Contains($"Gen(RebuildPart.{up})", StringComparison.Ordinal),
                    $"🔴 AttachSeal 签名必须串 {up} 的代数（上游重放会销毁它挂靠的节点、换掉它的宿主）");

            string score = MethodWindow(src, "private string SigScore(");
            Assert.IsTrue(score.Length > 0, "找不到 SigScore（改名了就更新本用例）");
            Assert.IsFalse(score.Contains("Gen(RebuildPart.Areas)", StringComparison.Ordinal),
                "分数区独立管理映射，地区换位不得触发重建");

            // 反向：地区签名**不得**串自己的代数（那会让它每份快照都重放，7-1 等于没做）
            string areas = MethodWindow(src, "private string SigAreas(");
            Assert.IsTrue(areas.Length > 0, "找不到 SigAreas（改名了就更新本用例）");
            Assert.IsFalse(areas.Contains("Gen(RebuildPart.Areas)", StringComparison.Ordinal),
                "地区签名不得串自己的代数：串了就永远判定为脏，第一批省下的时间全部还回去");
        }

        /// <summary>
        /// ⑦ 【2026-11-08·7-1b】飞行途中的卡：快照收尾**不得**把半路位置固化成平滑目标。
        ///
        /// 真机现场（用户报）：资产区的卡偶尔显示在对方手牌下方、地区内的卡也偶尔偏移，
        /// 按 F1/F2 切视角（整桌全量重建）后正常。根因是 `SyncSmoothTargets` 拿 `GlobalPosition`
        /// 当"该停在哪"——而换区飞行期间那是**半路位置**；这张卡所在分区又因为"数据没变"
        /// 被跳过重放（分区脏重建的常态）⇒ 半路位置变成终点，卡永久停在容器外。
        ///
        /// 🔴 为什么直接调 `SyncSmoothTargetsForTest` 而不是"推快照 + 泵帧"：
        /// 快照应用被 `SnapshotApplicationQueue` 延迟，期间 `CardUI._Process` 会把卡拉回静止位，
        /// 于是旧口径也读到静止位、用例**蒙对**（反向验证实测：不直调时不红）。
        /// </summary>
        public void Test飞行中的卡_快照不得把半路位置固化成目标()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Sync(rig);
                Assert.AreEqual(1, rig.Arena.ViewSeatForTest, "本用例前提是视角＝座位1");

                string uid = HandUids(rig, 1).FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(uid), "前置条件：座位1 应有手牌");
                var ui = rig.Arena.CardUIForTest(uid);
                Assert.IsNotNull(ui, "前置条件：该手牌应有节点");
                Assert.IsNotNull(ui.GetParent() as Control, "前置条件：手牌应挂在容器里");
                Assert.IsTrue(ui.RestCenterLocal.HasValue,
                    "前置条件：手牌必须走过 `PlaceCardInContainer`（否则没有排版静止位可比）");

                // 模拟"这张卡正飞在半路"：排版静止位在容器里，节点被挪到容器外。
                // 真实路径是 `CardMoveAnim.ApplyAt` 把 GlobalPosition 写成换区前的屏幕位置。
                Vector2 rest = ui.GlobalPosition;
                ui.GlobalPosition = rest + new Vector2(-400, 300);
                Assert.IsTrue(ui.GlobalPosition.DistanceTo(rest) > 100f,
                    "前置条件：位移没生效（Control.GlobalPosition 被布局改回去了？）");

                rig.Arena.SyncSmoothTargetsForTest();

                Assert.IsTrue(ui.TargetPosition.DistanceTo(rest) <= 1.5f,
                    $"🔴 平滑目标被半路位置覆盖：Target={ui.TargetPosition}，排版静止位={rest} "
                    + $"（偏差 {(ui.TargetPosition - rest).Length():F1}px）⇒ 这张卡会永久停在容器外");
            }
            finally { rig?.Dispose(); }
        }

        /// <summary>
        /// ⑧ 与 ⑦ 配对的**反向门禁**：容器本身挪了位（`ArrangeAreas` / `UpdateLayout` 在排版之后
        /// 又改了槽位），平滑目标**必须**跟着挪 —— 这是 `SyncSmoothTargets` 存在的原始理由，
        /// 修 ⑦ 时最容易把它一起丢掉（比如写成 `if (卡在动) continue;`）。
        ///
        /// 注意：本用例在旧口径下**也会通过**，所以它不能反向验证 ⑦；它的作用是防止"修得太狠"。
        /// </summary>
        public void Test容器位移后_平滑目标必须跟着走()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Sync(rig);

                string uid = HandUids(rig, 1).FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(uid), "前置条件：座位1 应有手牌");
                var ui = rig.Arena.CardUIForTest(uid);
                Assert.IsNotNull(ui, "前置条件：该手牌应有节点");
                var container = ui.GetParent() as Control;
                Assert.IsNotNull(container, "前置条件：手牌应挂在容器里");

                Vector2 rest = ui.GlobalPosition;
                container.Position += new Vector2(100, 0);   // 排版之后再挪容器

                rig.Arena.SyncSmoothTargetsForTest();

                Vector2 expect = rest + new Vector2(100, 0);
                Assert.IsTrue(ui.TargetPosition.DistanceTo(expect) <= 1.5f,
                    $"🔴 容器右移 100px 后平滑目标没跟上：Target={ui.TargetPosition}，应为 {expect} "
                    + $"（偏差 {(ui.TargetPosition - expect).Length():F1}px）⇒ 整排卡会被拉回旧位置");
            }
            finally { rig?.Dispose(); }
        }

        /// <summary>
        /// ⑨ 【2026-11-12·Web「派遣暗藏就卡死」】**对手**的卡以暗藏者身份出现在争夺区 ⇒
        /// 客户端泵帧不得抛异常，且必须画成**背面**。
        ///
        /// 为什么这条能测出 Web 的冻死：Web 的 `_Process` 外面包了一层
        /// 「吞异常 + 不再上抛」的兜底（见 `ArenaOl._Process`），而 headless 会**照常上抛** ⇒
        /// 任何"每帧都抛"的 tick 在 CI 里表现为用例直接失败（带完整栈），在浏览器里则表现为
        /// 「画面冻在旧快照上、只有倒计时还在走」。**同一条缺陷，两种表现**。
        ///
        /// 状态构造刻意不复用 `TurnManager.DeployCovert`（它前面有阶段/行动权/费用/次数六道门禁，
        /// 单测里多半直接被拒），只做它的最后两步 —— `SetCovert(true)` + `MoveToArea`。
        /// 客户端收到的快照与真机完全一致（走 `SnapshotFilter.ForPlayer`）。
        /// </summary>
        public void Test对手派遣暗藏_客户端不得抛异常()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Sync(rig);

                string areaUid = FirstAreaUid(rig);
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "前置条件：应至少有一个地区");
                var inst = FirstHandCharacter(rig, 2);
                Assert.IsNotNull(inst, "前置条件：对手手牌里应有一张角色卡");

                inst.SetCovert(true);                                        // 与 DeployCovert 第 8 步同源
                rig.Host.Game.ZoneManager.MoveToArea(inst, areaUid, 2);
                rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                Sync(rig);
                PumpArena(rig.Arena, 300);

                var ui = rig.Arena.CardUIForTest(inst.UID);
                Assert.IsNotNull(ui, "对手的暗藏卡必须渲染出来（否则玩家看不到场上有暗藏者）");
                Assert.IsFalse(ui.IsFaceUp, "暗藏卡必须背面朝上（对手视角也一样）");
                AssertNoInvalidMap(rig, "对手派遣暗藏");
            }
            finally { rig?.Dispose(); }
        }

        // ==================== 辅助 ====================
        /// <summary>四张 UI 映射都不得指向无效节点（`QueueFree` 延迟 ⇒ 先泵一帧再查）。</summary>
        private static void AssertNoInvalidMap(Rig rig, string step)
        {
            PumpArena(rig.Arena, 200);
            int bad = rig.Arena.InvalidMapEntriesForTest;
            Assert.AreEqual(0, bad,
                $"[{step}] UI 映射里有 {bad} 条指向已释放节点 —— 分区化后没有全量清空兜底，"
                + "每一条销毁卡节点的路径都必须自己摘映射（否则那张卡不再跟着排版走、也不再有动画）");
        }

        /// <summary>推一份快照并等它真正被应用（`PushSnapshot` 只是入队，还要过队列与冷却）。</summary>
        private static void Sync(Rig rig)
        {
            int count = rig.Arena.RebuildCountForTest;
            rig.Host.PushSnapshot();
            PumpUntilArena(rig.Arena, () => rig.Arena.RebuildCountForTest > count, 15000);
            PumpArena(rig.Arena, 200);   // 让本次重建的收尾（账本/自锁）也走完
        }

        /// <summary>
        /// 在**同一份权威状态**上，先记分区重建的指纹，再强制全量重建一次记指纹，两者必须相同。
        /// 比对完把 `ForceFullRebuild` 复位，后续步骤继续走分区路径。
        /// </summary>
        private static void CompareWithFullRebuild(Rig rig, string step)
        {
            string incremental = Fingerprint(rig);

            rig.Arena.ForceFullRebuild = true;
            try
            {
                int count = rig.Arena.RebuildCountForTest;
                rig.Arena.ForceNextRebuildForTest = true;   // 绕过 A1 的零变化快捷路径，确保真的重建一次
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.RebuildCountForTest > count, 15000),
                    $"[{step}] 强制全量重建应完成一次重建");
                // 🔴 `QueueFree` 是延迟释放：全量重建刚结束的**同帧**里，被替换的槽位 / 世界牌堆卡背
                // 仍留在树中且 `IsInstanceValid` 为 true ⇒ 立刻采指纹会数出"旧+新"两份（假红）。
                // 分区路径那边 `Sync` 已经泵了 200ms，这里必须对齐，否则比的是两种时序。
                PumpArena(rig.Arena, 200);
            }
            finally { rig.Arena.ForceFullRebuild = false; }

            string full = Fingerprint(rig);
            if (!string.Equals(incremental, full, StringComparison.Ordinal))
            {
                GD.PrintErr($"[7-1][{step}] 分区重建指纹：{incremental}");
                GD.PrintErr($"[7-1][{step}] 全量重建指纹：{full}");
            }
            Assert.AreEqual(full, incremental,
                $"[{step}] 分区重建与全量重建的 UI 状态必须逐项一致 —— 不一致说明某个分区"
                + "该重建没重建 / 该清的节点或映射没清（差异见 PrintErr 两行）");
        }

        /// <summary>
        /// UI 状态指纹（四段拼起来），覆盖**全部 11 个分区**的渲染结果：
        ///  ① 每张卡：身份 / 挂载点 / 可见性 / 旋转（横置视觉）/ 折叠缩放 / 蒙版；
        ///  ② **节点级**（按路径遍历）：能抓"同一个 uid 两个节点"（附件自清失效）与"挂错容器"——
        ///     这两类在按 uid 查表时**完全看不见**；
        ///  ③ 地区槽位：数量 / 顺序 / 地区 UID / 两行统计（含原地刷新）；
        ///  ④ 世界牌堆数量（20 张封顶，节点指纹看不出 25→24）。
        ///
        /// 刻意**不含坐标**：headless 下 `ArrangeAreas` 的 anchor 不跑帧，位移在两端都是常量，比了没意义。
        /// </summary>
        private static string Fingerprint(Rig rig)
        {
            // 固定等待 200ms 在慢机器上可能只推进几次动画，横置角度和翻面亮度都可能仍在变化。
            // 以动画结束为采样条件，超时仍报错，完整指纹继续逐项精确比较。
            bool CardAnimationsSettled()
            {
                foreach (var uid in AllCardUids(rig))
                    if (rig.Arena.AnyCardUIForTest(uid) is CardUI card &&
                        GodotObject.IsInstanceValid(card) && (card.IsRotatingTapped || card.IsFlipping)) return false;
                return true;
            }
            if (!CardAnimationsSettled())
                Assert.IsTrue(PumpUntilArena(rig.Arena, CardAnimationsSettled, 3000), "横置或翻面动画未结束");
            var lines = new List<string>();
            foreach (var uid in AllCardUids(rig))
            {
                var ui = rig.Arena.AnyCardUIForTest(uid);
                if (ui == null || !GodotObject.IsInstanceValid(ui)) { lines.Add($"{uid}=<none>"); continue; }
                var m = ui.Modulate;
                float collapse = ui is CardUI c ? c.CollapseScale : 0f;
                lines.Add($"{uid}|{ui.GetParent()?.Name}|{(ui.Visible ? 1 : 0)}"
                          + $"|{ui.Rotation.ToString("F2")}|{collapse.ToString("F3")}"
                          + $"|{m.R.ToString("F2")}/{m.G.ToString("F2")}/{m.B.ToString("F2")}");
            }
            lines.Sort(StringComparer.Ordinal);
            return string.Join(";", lines)
                 + "\n--nodes--\n" + rig.Arena.AllCardNodeFingerprintForTest
                 + "\n--slots--\n" + rig.Arena.AreaSlotsFingerprintForTest
                 + "\n--world--\n" + rig.Arena.WorldDeckCountForTest;
        }

        /// <summary>服务端**全部**玩家卡 uid（覆盖 11 个分区的卡层）。地区卡不在 `ZoneManager` 桶里 ⇒ 由槽位指纹覆盖。</summary>
        private static List<string> AllCardUids(Rig rig)
        {
            var uids = new List<string>();
            for (int seat = 1; seat <= 2; seat++)
                foreach (var zone in new[]
                         {
                             CardZone.Hand, CardZone.Graveyard, CardZone.AssetZone,
                             CardZone.CouncilZone, CardZone.ScoreZone,
                         })
                {
                    var list = rig.Host.Game.ZoneManager.GetZoneCards(zone, seat);
                    if (list == null) continue;
                    foreach (var c in list)
                        if (c != null && !string.IsNullOrEmpty(c.UID)) uids.Add(c.UID);
                }
            // 场上（争夺区 / 结附 / 封印）按 ownerId=0 取全集
            foreach (var zone in new[] { CardZone.AreaZone, CardZone.AttachedZone, CardZone.SealedZone })
            {
                var list = rig.Host.Game.ZoneManager.GetZoneCards(zone, 0);
                if (list == null) continue;
                foreach (var c in list)
                    if (c != null && !string.IsNullOrEmpty(c.UID)) uids.Add(c.UID);
            }
            return uids;
        }

        private static List<string> HandUids(Rig rig, int seat)
        {
            var result = new List<string>();
            var hand = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.Hand, seat);
            if (hand == null) return result;
            foreach (var c in hand)
                if (c != null && !string.IsNullOrEmpty(c.UID)) result.Add(c.UID);
            return result;
        }

        private static Script.Game.Entities.CardInstance FirstHandCard(Rig rig, int seat)
        {
            var hand = rig.Host.Game.ZoneManager.GetZoneCards(CardZone.Hand, seat);
            if (hand == null) return null;
            foreach (var c in hand)
                if (c != null && !string.IsNullOrEmpty(c.UID)) return c;
            return null;
        }

        /// <summary>随机起手没有合适角色时，从本座位牌库取一张，并先同步到手牌。</summary>
        private static Script.Game.Entities.CardInstance FirstHandCharacter(
            Rig rig, int seat, Func<Script.Game.Entities.CardInstance, bool> extra = null)
        {
            bool Matches(Script.Game.Entities.CardInstance c) =>
                c != null && !string.IsNullOrEmpty(c.UID)
                && (c.EffectiveCategoryFlag & CardCategory.Character) != 0
                && (extra == null || extra(c));
            var game = rig.Host.Game;
            var card = game.ZoneManager.GetZoneCards(CardZone.Hand, seat)?.FirstOrDefault(Matches);
            if (card != null) return card;
            card = game.ZoneManager.GetZoneCards(CardZone.Deck, seat)?.FirstOrDefault(Matches);
            if (card == null) return null;
            game.ZoneManager.MoveToHand(card, seat);
            game.TurnManager.ExitAtomicWhenIdle();
            Sync(rig);
            return card;
        }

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

        private static string ReadSource(string relPath)
        {
            using var f = FileAccess.Open(relPath, FileAccess.ModeFlags.Read);
            return f?.GetAsText() ?? "";
        }

        /// <summary>截取一个方法的源码窗口（到下一个 `private` 成员为止）。
        /// 契约断言只在这个窗口里做，避免"同名调用在别的类/别的方法里"造成假绿。</summary>
        private static string MethodWindow(string source, string signature, int maxLen = 2400)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            if (at < 0) return "";
            int end = source.IndexOf("\n        private ", at + signature.Length, StringComparison.Ordinal);
            int len = end > at ? end - at : Math.Min(maxLen, source.Length - at);
            return source.Substring(at, Math.Min(len, maxLen));
        }

        /// <summary>
        /// 剔掉整行注释（`//` / `///` / XML 注释的 `*` 行）。
        ///
        /// 🔴 不剔就是假绿：`Contains("Gen(RebuildPart.Areas)")` 会命中注释里写的同一句话，
        /// 于是把真正的代码删掉、只留注释，测试照样绿。
        /// </summary>
        private static string StripCommentLines(string src)
        {
            if (string.IsNullOrEmpty(src)) return "";
            var sb = new StringBuilder();
            foreach (var line in src.Replace("\r\n", "\n").Split('\n'))
            {
                var t = line.TrimStart();
                if (t.StartsWith("//", StringComparison.Ordinal)) continue;
                if (t.StartsWith("*", StringComparison.Ordinal)) continue;
                if (t.StartsWith("/*", StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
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
                if (arena != null && GodotObject.IsInstanceValid(arena))
                    ChoiceLifecycleTests.AdvancePresentation(arena, 0.05);
                Thread.Sleep(5);
            }
            return until == null || until();
        }

        private static void PumpArena(ArenaOl arena, int ms) => PumpUntilArena(arena, null, ms);

        /// <summary>只泵网络与启动器（不开战场）：用于"等入房 / 等卡组校验"这类与 UI 无关的等待。</summary>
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
    }
}
