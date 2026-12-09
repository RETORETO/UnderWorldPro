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

        private const ushort BasePort = 18999;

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

        private static Rig StartRig(bool finishMulligan = false)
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

                string deck = DeckCatalog.DefaultDeckPath;
                Assert.IsTrue(rig.Launcher.SubmitDeckForSeat(1, deck, out var e1), $"座位1 提交卡组应成功：{e1}");
                PumpUntil(() => rig.Launcher.DeckStateOfSeat(1)?.DeckValid == true, 15000);
                Assert.IsTrue(rig.Launcher.SubmitDeckForSeat(2, deck, out var e2), $"座位2 提交卡组应成功：{e2}");
                Assert.IsTrue(PumpUntil(() => rig.Launcher.BothDecksReady, 15000), "两侧卡组都通过校验");
                Assert.IsTrue(rig.Launcher.BeginMatch(deck, deck, out var beginError), $"应可开始对局：{beginError}");
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000), "应进入对局");

                var room = LocalHostServer.Host?.Lobby?.GetRoom(rig.Launcher.RoomId);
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
            public bool NoNode;      // 目标端没有这张卡的节点 ⇒ 只能看飞行层
        }

        private static readonly Bucket[] Buckets =
        {
            new Bucket { Name = "手牌" },
            new Bucket { Name = "牌库",   NoNode = true },
            new Bucket { Name = "墓地" },
            new Bucket { Name = "争夺区" },
            new Bucket { Name = "资产区" },
            new Bucket { Name = "分数区" },
            new Bucket { Name = "堆叠",   NoNode = true },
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
        /// 7 个通用桶 × 7（同桶跳过、无→无不判）= 47 格，逐格断言"对应那条通道被走到"。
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

                        // 无 → 无：两端都没有这张卡的节点，看不到任何主体 ⇒ 设计上就不播。
                        if (from.NoNode && to.NoNode)
                        {
                            skipped.Add($"{cell}（无→无，设计上不播）");
                            continue;
                        }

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
                Assert.IsTrue(checkedCount >= 40,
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
            if (from.Name == "牌库") return "DeckDraw";
            if (to.Name == "牌库") return "DeckReturn";
            if (to.Name == "堆叠") return "StackIn";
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
                CardUI flying = null;
                for (int i = 0; i < 60 && flying == null; i++)
                {
                    layer = rig.Arena.GetNodeOrNull<CardFlyLayer>("CardFlyLayer");
                    if (layer != null)
                        foreach (Node child in layer.GetChildren())
                            if (child is CardUI c && GodotObject.IsInstanceValid(c)) flying = c;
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
                rig = StartRig();
                var areas = rig.Host.Game.AreaManager?.GetOrderedAreaUids();
                Assert.IsTrue(areas != null && areas.Count > 0, "前置条件：应至少有一个地区");
                string areaUid = areas[0];

                var card = FirstHandCard(rig);
                Assert.IsNotNull(card, "前置条件：座位 1 应有手牌");
                string uid = card.UID;

                // 归位：与矩阵用例同一套起手（先回手牌并让开局残留的原子动作退出）
                Apply(rig, card, "手牌", areaUid);
                PumpArena(rig.Arena, 300);

                // 卡进座位 1 的争夺区
                Apply(rig, card, "争夺区", areaUid);
                // 【2026-11-08 修复·墙钟预算假红】原为"固定泵 400ms"，满负载全量跑时新快照尚未应用完
                // ⇒ `CardUIForTest` 读到**旧的 Player1Area 手牌节点**（同 ④ 的坑）。按测试硬规则改成
                // **目标驱动 ＋ 卡死判定**：泵到"新节点确实挂在该半边"，超时才判失败（真错仍然是错）。
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    var s0 = rig.Arena.AreaSlotForTest(areaUid);
                    var n0 = rig.Arena.CardUIForTest(uid);
                    return s0 != null && n0 != null && IsUnder(n0, s0.Player1Area);
                }, 15000), "★座位1的卡在 15s 内仍未落到 Player1Area（目标驱动超时 ⇒ 卡死判定）");
                Assert.AreEqual(CardZone.AreaZone, card.CurrentZone,
                    $"服务端：这张卡应已在争夺区（实际 {card.CurrentZone}）—— 否则后面测的是手牌布局");

                // 组合①：座位 1 ∈ 视角 1 ⇒ 我方 ⇒ Player1Area（下半）
                var slot1 = rig.Arena.AreaSlotForTest(areaUid);
                Assert.IsNotNull(slot1, "应能取到地区槽位");
                var ui1 = rig.Arena.CardUIForTest(uid);
                Assert.IsNotNull(ui1, "争夺区的卡必须有节点");
                Assert.IsTrue(IsUnder(ui1, slot1.Player1Area),
                    $"组合①（座位1·视角1）：我方卡必须画在 Player1Area（下半）；实际父链＝{PathOf(ui1)}，"
                    + $"P1Area={PathOf(slot1.Player1Area)}、P2Area={PathOf(slot1.Player2Area)}");

                // 组合②：座位 1 ∈ 视角 2 ⇒ 对手 ⇒ Player2Area（上半）
                Assert.IsTrue(rig.Arena.SwitchViewSeat(2), "应能切到座位 2 视角（本地对局两条会话都在）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.ViewSeatForTest == 2, 15000),
                    "视角座位应变为 2");

                // 【2026-11-08】切视角后的重建同样要"目标驱动"，不能切完立刻读节点
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    var sA = rig.Arena.AreaSlotForTest(areaUid);
                    var nA = rig.Arena.CardUIForTest(uid);
                    return sA != null && nA != null && IsUnder(nA, sA.Player2Area);
                }, 15000), "★视角2下这张卡在 15s 内仍未落到 Player2Area（目标驱动超时 ⇒ 卡死判定）");

                var slot2 = rig.Arena.AreaSlotForTest(areaUid);
                Assert.IsNotNull(slot2, "切视角后仍应取到地区槽位");
                var ui2 = rig.Arena.CardUIForTest(uid);
                Assert.IsNotNull(ui2, "切视角后这张卡仍必须有节点");
                Assert.IsTrue(IsUnder(ui2, slot2.Player2Area),
                    "组合②（座位1·视角2）：对手卡必须画到 Player2Area（上半）"
                    + " —— 否则视角 2 下换区动画会飞错半边");

                // 组合③：切回视角 1，必须回到 Player1Area（防"只镜像一次"）
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回视角 1");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.ViewSeatForTest == 1, 15000),
                    "视角座位应回到 1");

                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    var sB = rig.Arena.AreaSlotForTest(areaUid);
                    var nB = rig.Arena.CardUIForTest(uid);
                    return sB != null && nB != null && IsUnder(nB, sB.Player1Area);
                }, 15000), "★切回视角1后这张卡在 15s 内仍未回到 Player1Area（目标驱动超时 ⇒ 卡死判定）");

                var slot3 = rig.Arena.AreaSlotForTest(areaUid);
                Assert.IsNotNull(slot3, "切回后仍应取到地区槽位");
                var ui3 = rig.Arena.CardUIForTest(uid);
                Assert.IsNotNull(ui3, "切回后这张卡仍必须有节点");
                Assert.IsTrue(IsUnder(ui3, slot3.Player1Area),
                    "组合③（座位1·视角1·复归）：必须回到 Player1Area（下半）");

                // 组合④：座位 2 的卡在视角 1 下位于上半 —— 与组合②互为镜像
                var card2 = FirstHandCard(rig);
                if (card2 != null && card2.UID != uid)
                {
                    // 先回视角 2 造"座位 2 的争夺区卡"不方便，直接在视角 1 下把座位 2 的卡放进争夺区：
                    // 断言它落在 Player2Area（上半）—— 即"对手永远在上半"。
                    rig.Host.Game.ZoneManager.MoveToArea(card2, areaUid, 2);
                    rig.Host.Game.TurnManager?.ExitAtomicWhenIdle();
                    rig.Host.PushSnapshot();
                    // 🔴 不能等"节点存在"：旧节点还在 `_cardUIMap` 里，第一帧就命中（同 `inst_x`→`hidden_x` 那个坑）。
                    // 【2026-11-08 修复·墙钟预算假红】原为"固定泵 600ms"，满负载全量跑时新快照没应用完
                    // ⇒ 读到**旧的 Player1Area 手牌节点**，在 272 套房的全量里稳定假红（单独跑却绿）。
                    // 按测试硬规则改成**目标驱动 ＋ 卡死判定**：泵到"新节点挂到 Player2Area"，超时才判失败。
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    {
                        var sC = rig.Arena.AreaSlotForTest(areaUid);
                        var nC = rig.Arena.CardUIForTest(card2.UID);
                        return sC != null && nC != null && IsUnder(nC, sC.Player2Area);
                    }, 15000), "★座位2的卡在 15s 内仍未落到 Player2Area（目标驱动超时 ⇒ 卡死判定）");
                    Assert.AreEqual(CardZone.AreaZone, card2.CurrentZone,
                        $"服务端：座位 2 的卡应已在争夺区（实际 {card2.CurrentZone}）");

                    var slot4 = rig.Arena.AreaSlotForTest(areaUid);
                    var ui4 = rig.Arena.CardUIForTest(card2.UID);
                    Assert.IsTrue(IsUnder(ui4, slot4.Player2Area),
                        $"组合④（座位2·视角1）：对手卡必须画在 Player2Area（上半）；实际父链＝{PathOf(ui4)}，"
                        + $"P1Area={PathOf(slot4.Player1Area)}、P2Area={PathOf(slot4.Player2Area)}");
                }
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
                LocalHostServer.Host?._Process(0.05);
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
