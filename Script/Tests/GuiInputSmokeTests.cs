using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Godot;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using Script.Net.Lobby;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【GUI 注入冒烟·2026-11-03】让制作期测试逼近真机手测的**样板套件**。
    ///
    /// 与既有套件的本质区别：这里**每一个用例都走 `Viewport.PushInput` 真实鼠标事件**，
    /// 而不是直接调 `PickFromArena(uid)` / `BumpCurbFromFieldForTest` 这类"绕过命中与 GUI"的落点函数。
    /// 目标是复现用户手测时"点场上卡 / 点地区 / 双击"那类交互 bug（命中被吞、事件穿透、弹窗类型、回包一致）。
    ///
    /// 三条铁律（见 `GuiInputDriver` 头注释）：
    ///   1. `in_local_coords: true` —— 否则坐标被当屏幕坐标再乘 canvas 逆变换，命中全落空；
    ///   2. 「先断命中探针 → 再注入事件断状态」拆两半 —— 避免"测试点不到"与"真机点不到"互相掩盖；
    ///   3. 双击的第二击手动置 `DoubleClick = true` —— `PushInput` 不做双击检测。
    ///
    /// 本套件覆盖：遏制分配真实点击、选目标（地区/争夺区卡）真实点击回包、争夺区卡几何命中、
    /// 选目标状态机进出复位、资产双击横置取费、手牌拖拽出牌、争夺区角色双击激活。
    /// 核心路线：`rig.Host.PushSnapshot()` 把服务端 `MoveToArea/MoveToAsset` 同步到客户端投影
    /// （`CurrentZone` 翻正、卡 UI 挂进地区槽），再走真实鼠标事件。
    ///
    /// 【headless 的硬边界（实测，别再试）】`DisplayServer` 是 dummy ⇒ `GetGlobalMousePosition()`
    /// **恒为 (0,0)**（`PushInput` 四种坐标组合 + `WarpMouse` + `ParseInputEvent` 全部无效）。
    /// 因此：
    ///  · 依赖实时鼠标位置的悬浮区和核心区跟手需要半注入。手牌瞄准从输入事件读取坐标，
    ///    注释里逐条写明"绕过了什么、其余走哪些真实链路"；
    ///  · 依赖"GUI 命中分发"的（`_GuiInput` 的点击/双击）**完全可用** ⇒ 一律走 `GuiInputDriver` 真事件。
    ///
    /// 【为什么必须手动 pump 两个东西】(1) `CardUI._Process`：换区动画的 `Lerp` 在 headless 不自动跑，
    /// 卡会停在起点（手牌位）；(2) 开局调度要用 `AdvanceToFirstTurn` 显式推进（否则 `Priority=0`）。
    /// </summary>
    public partial class GuiInputSmokeTests : TestRunner
    {
        /// <summary>与既有套件错开的端口段（ChoiceWindowContractsTests=18986、ChoiceLifecycleTests=18981~18985）。</summary>

        /// <summary>每个用例起"内嵌服务端 + 双 WebSocket 会话 + 整套战场 UI"，用例间需排空终结。</summary>
        protected override bool CollectBetweenCases => true;

        // ==================== 装配（精简自 ChoiceWindowContractsTests，自包含避免改动已绿文件） ====================

        private sealed class Rig : IDisposable
        {
            public LocalMatchLauncher Launcher;
            public ArenaOl Arena;
            public MatchHost Host;
            // 旧拖拽用例要求按下即起拖，隔离本机保存的点击/混合设置，只修改测试进程内的模式。
            private readonly HandPlayMode _previousMode = HandControls.Mode;
            private static readonly System.Reflection.PropertyInfo Mode = typeof(HandControls).GetProperty(
                "Mode", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            public Rig(HandPlayMode mode) => SetMode(mode);
            internal void SetMode(HandPlayMode mode) => Mode.SetValue(null, mode);
            public bool PrevAutoEnterArena;

            public void Dispose()
            {
                Mode.SetValue(null, _previousMode);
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

        private static Rig StartRig(string firstSeatDeck = null, string secondSeatDeck = null, HandPlayMode mode = HandPlayMode.Drag)
        {
            var rig = new Rig(mode) { PrevAutoEnterArena = LocalMatchLauncher.AutoEnterArena };
            LocalMatchLauncher.AutoEnterArena = false;
            try
            {
                Assert.IsTrue(LocalMatchLauncher.Start(out var error), $"本地对局应启动成功：{error}");
                rig.Launcher = LocalMatchLauncher.Instance;

                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsWaitingDecks, 30000),
                    $"双方应入房并停在「选择卡组」阶段（当前：{DescribeStage(rig.Launcher)}）");

                string deck = secondSeatDeck ?? Script.IO.DeckSelection.ResolveDefault();
                Assert.IsFalse(string.IsNullOrEmpty(deck), "应能解析出一份默认卡组");
                firstSeatDeck ??= deck;
                Assert.IsTrue(rig.Launcher.SubmitDeckForSeat(1, firstSeatDeck, out var e1), $"座位1 提交卡组应成功：{e1}");
                PumpUntil(() => rig.Launcher.DeckStateOfSeat(1)?.DeckValid == true, 15000);
                Assert.IsTrue(rig.Launcher.SubmitDeckForSeat(2, deck, out var e2), $"座位2 提交卡组应成功：{e2}");
                Assert.IsTrue(PumpUntil(() => rig.Launcher.BothDecksReady, 15000), "两侧卡组都通过校验后 BothDecksReady 应为 true");

                Assert.IsTrue(rig.Launcher.BeginMatch(firstSeatDeck, deck, out var beginError), $"应可开始对局：{beginError}");
                Assert.IsTrue(PumpUntil(() => LocalMatchLauncher.IsInLocalMatch, 30000),
                    $"应进入对局（当前：{DescribeStage(rig.Launcher)}）");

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
                PumpArena(rig.Arena, 300);

                var room = rig.Launcher.Host.Lobby.GetRoom(rig.Launcher.RoomId);
                Assert.IsTrue(room != null, "大厅里应能按房间号找到本局房间");
                Assert.IsTrue(room.Match is MatchHost, "房间的对局宿主应是 MatchHost");
                rig.Host = (MatchHost)room.Match;
                SettleStartupChoices(rig);
                return rig;
            }
            catch
            {
                rig.Dispose();
                throw;
            }
        }

        [Scenario("SCN-TK011-CORE-NET-DRAG-AND-PAYMENT-WINDOW")]
        public void TestNetTK011_CoreDragSendsRealPlayAndDisplaysSplit()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"tk011-drag-{Guid.NewGuid():N}.json");
            System.IO.File.WriteAllText(path, Script.IO.DeckListLoader.ToJsonText(BqCoreAreaTests.ShoggothDeck()));
            try
            {
                using var rig = StartRig(path);
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                var core = game.ZoneManager.GetCoreCharacter(1);
                Assert.IsNotNull(core);
                string area = JzWmFixture.Area(game);
                var client = (IMatchClientView)rig.Launcher.Seat1;
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                Assert.IsTrue(game.CardManager.MoveCardToArea(core, area));
                Assert.IsTrue(game.CardManager.DestroyInstance(core, 2));
                var offer = rig.Host.Gateway.PeekPendingRequest(1);
                Assert.IsNotNull(offer);
                client.SendChoiceResult(new ChoiceResult { RequestId = offer.RequestId, SelectedUid = global::TurnManager.ReturnCoreUid });
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => core.CurrentZone == Script.Enums.CardZone.CoreZone
                    && !game.TurnManager.IsAtomicLocked, 15000));

                BtFixture.Action(game);
                JzWmFixture.Asset(game, 1, core.PlayerTemplate.ColorLoyaltyRequirements[0].Color);
                game.PlayerManager.GrantTemporaryMana(1, 6);
                game.CardManager.AddCounter(CouncilMarks.GetCouncil(game.ZoneManager, 1), EffectEngine.RenownMarker, 2);
                int mana = game.PlayerManager.GetAvailableMana(1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => client.LastSnapshot?.View.CorePlayUids.Contains(core.UID) == true
                    && rig.Arena.CardUIForTest(core.UID)?.CanDrag == true, 15000));
                var ui = rig.Arena.CardUIForTest(core.UID);
                Assert.AreEqual(Script.Enums.CardZone.CoreZone, ui.Instance.CurrentZone);
                PumpCardToTarget(ui);
                var drop = rig.Arena.OwnAreaHalfCenterForTest(area) + ui.GlobalPosition - ui.GetVisualGlobalRect().GetCenter();
                Assert.IsTrue(TryDragHandCardOnce(rig, core.UID, area, dropAt: drop));
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindChoicePanel(rig.Arena, "确认") is { Visible: true }, 15000));
                var panel = FindChoicePanel(rig.Arena, "确认");
                var input = panel.FindChildren("*", "LineEdit", owned: false).OfType<LineEdit>().Single();
                var preview = panel.FindChildren("*", "Label", owned: false).OfType<Label>()
                    .Single(label => label.Text.StartsWith("常规费用"));
                Assert.AreEqual("常规费用 3 + 休整费用 2，另支付 0 名誉点", preview.Text);
                Assert.AreEqual(Script.Enums.CardZone.CoreZone, core.CurrentZone);
                Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
                input.Text = "1";
                input.EmitSignal(LineEdit.SignalName.TextChanged, input.Text);
                Assert.AreEqual("常规费用 3 + 休整费用 1，另支付 1 名誉点", preview.Text);
                ButtonsOf(panel).Single(button => button.Text == "确认").EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => core.CurrentZone == Script.Enums.CardZone.Stack, 15000));
                Assert.AreEqual(mana - 4, game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(1, game.EffectEngine.GetRenown(1));
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        public sealed class CoreAreaLayoutGuiTests : TestRunner
        {
            public void TestNetTK011_CoreDisplaySizePassAndHover()
            {
                string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"tk011-layout-{Guid.NewGuid():N}.json");
                System.IO.File.WriteAllText(path, Script.IO.DeckListLoader.ToJsonText(BqCoreAreaTests.ShoggothDeck()));
                try
                {
                    using var rig = StartRig(path, Script.IO.DeckCatalog.DefaultDeckPath);
                    AdvanceToFirstTurn(rig);
                    Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                    var game = rig.Host.Game;
                    var core = game.ZoneManager.GetCoreCharacter(1);
                    Assert.IsNotNull(core);
                    Assert.AreEqual(Script.Enums.CardZone.CoreZone, core.CurrentZone);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => !game.TurnManager.IsAtomicLocked
                        && rig.Host.Gateway.PendingCount() == 0, 15000));
                    BtFixture.Action(game);
                    JzWmFixture.Asset(game, 1, core.PlayerTemplate.ColorLoyaltyRequirements[0].Color);
                    game.PlayerManager.GrantTemporaryMana(1, 6);
                    rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => rig.Arena.CardUIForTest(core.UID)?.CanDrag == true, 15000));

                    var ui = rig.Arena.CardUIForTest(core.UID);
                    var slot = (Control)ui.GetParent();
                    var strip = (Control)slot.GetParent();
                    var region = strip.GetChildren().OfType<TextureRect>().Single();
                    var council = strip.GetParent().GetChildren().OfType<CouncilCardUI>().Single();
                    PumpCardToTarget(ui);
                    var councilSize = CardLayoutHelper.VisualGlobalRect(council).Size;
                    var before = ui.GetVisualGlobalRect();
                    Assert.IsTrue(CardLayoutHelper.VisualGlobalRect(region).Size.IsEqualApprox(councilSize),
                        "核心区卡图与秘社尺寸相同");
                    Assert.IsTrue(before.Size.IsEqualApprox(councilSize), "修格斯在核心区与秘社尺寸相同");
                    Assert.IsTrue(before.GetCenter().IsEqualApprox(CardLayoutHelper.VisualGlobalRect(slot).GetCenter()),
                        "修格斯静止在自己的槽位中心");

                    var client = (IMatchClientView)rig.Launcher.Seat1;
                    rig.Launcher.Seat1.SendMatchIntent(PlayerIntent.Kind.Pass);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => client.LastSnapshot?.PriorityPlayerId == 2
                        && rig.Arena.CardUIForTest(core.UID)?.CanDrag == false, 15000),
                        "让过后在不移动核心卡的情况下撤销拖拽许可");
                    var after = rig.Arena.CardUIForTest(core.UID);
                    Assert.IsTrue(ReferenceEquals(ui, after), "优先权变化应保留同一个卡控件");
                    PumpCardToTarget(after);
                    var afterRect = after.GetVisualGlobalRect();
                    Assert.IsTrue(before.Position.IsEqualApprox(afterRect.Position)
                        && before.Size.IsEqualApprox(afterRect.Size), "让过前后的修格斯位置、尺寸均相同");

                    MoveMouseTo(rig.Arena, new Vector2(2, 2));
                    PumpArena(rig.Arena, 60);
                    MoveMouseTo(rig.Arena, after.GetVisualGlobalRect().GetCenter());
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => HoverOverlayOf(rig.Arena)?.IsShowing == true, 3000),
                        "没有行动权时也应能悬浮预览修格斯");
                    Assert.AreEqual(core.UID, HoverOverlayOf(rig.Arena).CurrentInstanceForTest?.UID);

                    MoveMouseTo(rig.Arena, region.GetGlobalRect().GetCenter());
                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => ReferenceEquals(HoverOverlayOf(rig.Arena)?.CurrentOwner, region), 3000),
                        "同一套悬浮预览也应能查看核心区规则卡");
                    Assert.IsTrue(HoverOverlayOf(rig.Arena).IsShowing);
                }
                finally
                {
                    System.IO.File.Delete(path);
                }
            }
        }

        public sealed class TimeMarkerGuiTests : TestRunner
        {
            public void Test固定四个时间标志_场上和混合候选均按来源回包()
            {
                using var rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                var game = rig.Host.Game;
                var area = game.AreaManager.GetOrderedAreaUids().First();
                var host = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("JC071"), 1);
                game.ZoneManager.MoveToArea(host, area, 1);
                game.CardManager.AddCounter(host, "时间标志", 5);
                var device = game.CardManager.CreateCardInstance(ChoiceSpecTextSource.LoadByCardId("BH026"), 1);
                var council = game.ZoneManager.GetZoneCards(Script.Enums.CardZone.CouncilZone, 1).First();
                device.IsAttached = true;
                device.AttachedTo = council;
                council.AttachedCards.Add(device);
                game.ZoneManager.MoveToAttachedZone(device, "", 1, pendingHost: council);
                game.CardManager.AddCounter(device, "时间标志", 2);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(host.UID) != null, 15000));
                foreach (bool mixed in new[] { false, true })
                {
                    var req = new ChoiceRequest
                    {
                        RequestKind = ChoiceRequest.Kind.SelectActivationCost, ForceChoice = true,
                        IsTimeMarkerCost = true, ActivationCost = ActivationCostSlot.Markers,
                        Amount = 4, NumberMax = 4, OptionUids = new() { host.UID }, OptionMaxAmounts = new() { 5 },
                    };
                    if (mixed) { req.OptionUids.Add(device.UID); req.OptionMaxAmounts.Add(2); }
                    var task = rig.Host.Gateway.RequestChoice(1, req);
                    Button confirm;
                    if (mixed)
                    {
                        Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena)?.Visible == true, 10000));
                        var grid = FindWindow<CardPickWindow>(rig.Arena);
                        confirm = ButtonsOf(grid).Single(b => b.Text == "确认");
                        grid.SelectByUid(host.UID);
                        grid.SelectByUid(host.UID);
                        grid.SelectByUid(device.UID);
                        Assert.IsTrue(confirm.Disabled);
                        grid.SelectByUid(device.UID);
                    }
                    else
                    {
                        var card = WaitForHighlightedFieldCard(rig.Arena, area, host.UID);
                        confirm = FindWindow<TargetSelectionWindow>(rig.Arena).ConfirmButton;
                        for (int i = 0; i < 4; i++)
                        {
                            Assert.IsTrue(confirm.Disabled);
                            GuiInputDriver.Click(rig.Arena, card.GetVisualGlobalRect().GetCenter(), MouseButton.Left);
                        }
                    }
                    Assert.IsFalse(confirm.Disabled);
                    confirm.EmitSignal(BaseButton.SignalName.Pressed);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 10000));
                    Assert.IsTrue(task.Result.SelectedUids.SequenceEqual(mixed ? new[] { host.UID, device.UID } : new[] { host.UID }));
                    Assert.IsTrue(task.Result.SelectedAmounts.SequenceEqual(mixed ? new[] { 2, 2 } : new[] { 4 }));
                }
            }
        }

        public sealed class SecretPlanDropGuiTests : TestRunner
        {
            public void TestWM010_拖向秘社后直接秘密打出()
                => VerifyCouncilDrop(faceDown: true);

            public void TestWM010_拖向秘社后直接正面打出且允许取消()
                => VerifyCouncilDrop(faceDown: false);

            private static void VerifyCouncilDrop(bool faceDown)
            {
                string deck = Script.IO.DeckCatalog.DefaultDeckPath;
                using var rig = StartRig(deck, deck);
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => !game.TurnManager.IsAtomicLocked && rig.Host.Gateway.PendingCount() == 0, 15000));
                BtFixture.Action(game);
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var plan = BtFixture.Hand(game, "WM010_jihuasaergongzhidi");
                JzWmFixture.Asset(game, 1, plan.PlayerTemplate.ColorLoyaltyRequirements[0].Color);
                game.PlayerManager.GrantTemporaryMana(1, 5);
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(plan.UID)?.CanDrag == true, 15000));
                int manaBefore = game.PlayerManager.GetAvailableMana(1);

                Button DragAndFindButton(string label)
                {
                    Assert.IsTrue(rig.Arena.TryGetAnyCardUiRectForTest(council.UID, out var bounds));
                    Assert.IsTrue(TryDragHandCardOnce(rig, plan.UID, null, pumpAfter: false, dropAt: bounds.GetCenter()),
                        "用鼠标从手牌拖向本方秘社");
                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => rig.Host.Gateway.PeekPendingRequest(1)?.RequestKind == ChoiceRequest.Kind.SelectEffectMode
                            && FindChoicePanel(rig.Arena, label) is { Visible: true }, 4000),
                        "秘社落点后只需选择打出方式");
                    var button = ButtonsOf(FindChoicePanel(rig.Arena, label)).Single(b => b.Text == label);
                    Assert.IsFalse(button.Disabled);
                    return button;
                }

                void AssertReturnedToHand()
                {
                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => rig.Host.Gateway.PendingCount() == 0 && !game.TurnManager.IsAtomicLocked
                            && rig.Arena.CardUIForTest(plan.UID)?.Visible == true
                            && FindChoicePanel(rig.Arena, "正面打出") == null, 4000));
                    Assert.AreEqual(Script.Enums.CardZone.Hand, plan.CurrentZone);
                    Assert.IsTrue(game.StackManager.IsEmpty);
                    Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1));
                }

                if (!faceDown)
                {
                    DragAndFindButton("取消（不打出）").EmitSignal(BaseButton.SignalName.Pressed);
                    AssertReturnedToHand();

                    var acceptStaleTarget = DragAndFindButton("正面打出");
                    council.SyncVersion(council.VersionId + 1);
                    acceptStaleTarget.EmitSignal(BaseButton.SignalName.Pressed);
                    AssertReturnedToHand();
                }

                string mode = faceDown ? "秘密打出（背面朝上）" : "正面打出";
                DragAndFindButton(mode).EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Entries.Any(e => e.SourceCardUid == plan.UID), 3000),
                    "模式回包后应直接入栈，不再发出选秘社请求");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount());
                var entry = game.StackManager.Entries.Single(e => e.SourceCardUid == plan.UID);
                Assert.AreEqual(council.UID, entry.TargetCardUid);
                Assert.AreEqual(council.VersionId, entry.TargetVersionId);
                Assert.AreEqual(faceDown, entry.PlayFaceDown);
                Assert.AreEqual(faceDown, game.BuildSnapshotFor(2).Stack.Single().FaceDown);
                Assert.AreEqual(manaBefore - plan.PlayerTemplate.Cost, game.PlayerManager.GetAvailableMana(1));

                JzWmFixture.Settle(game);
                Assert.AreEqual(council, plan.AttachedTo);
                Assert.AreEqual(faceDown, plan.IsPlanFaceDown);
            }
        }

        private static void SettleStartupChoices(Rig rig)
        {
            ulong deadline = Time.GetTicksMsec() + 10000;
            while (Time.GetTicksMsec() < deadline)
            {
                int pending = rig.Host.Gateway.PendingCount(1) + rig.Host.Gateway.PendingCount(2);
                var win = FindWindow<TargetSelectionWindow>(rig.Arena);
                bool visible = win != null && win.Visible;
                if (pending == 0 && !visible) return;

                if (visible)
                {
                    if (win.ConfirmButton != null && !win.ConfirmButton.Disabled)
                        win.ConfirmButton.EmitSignal(BaseButton.SignalName.Pressed);
                    else
                    {
                        var cancel = ButtonsOf(win).FirstOrDefault(b => !b.Disabled && b != win.ConfirmButton);
                        cancel?.EmitSignal(BaseButton.SignalName.Pressed);
                    }
                }
                PumpArena(rig.Arena, 200);
            }
            Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1) + rig.Host.Gateway.PendingCount(2),
                "开局调度请求应已全部答完（否则后续用例会被残留窗干扰）");
        }

        // ==================== 观测/推帧辅助 ====================

        private static T FindWindow<T>(ArenaOl arena) where T : Node
        {
            if (arena == null || !GodotObject.IsInstanceValid(arena)) return null;
            foreach (var child in arena.GetChildren())
                if (child is T w && GodotObject.IsInstanceValid(w) && !w.IsQueuedForDeletion())
                    return w;
            return null;
        }

        private static List<Button> ButtonsOf(Node root)
        {
            var list = new List<Button>();
            if (root == null || !GodotObject.IsInstanceValid(root)) return list;
            foreach (var n in root.FindChildren("*", "Button", true, false))
                if (n is Button b && GodotObject.IsInstanceValid(b)) list.Add(b);
            return list;
        }

        private static ChoiceAck AckOf(MatchHost host, ChoiceRequest req)
        {
            var ack = host?.Gateway?.LastAck;
            return ack != null && ack.RequestId == req?.RequestId ? ack : null;
        }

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

        /// <summary>
        /// 泵到「槽位矩形排版稳定 **且** 卡中心落在槽位矩形内」为止（目标驱动 + 卡死判定）。
        ///
        /// 为什么不能"泵完卡就直接读槽位"：卡位移由 `CardUI._Process` 的 Lerp 收敛，而槽位矩形由
        /// `AreasContainer` 的排版决定，**两者不同帧完成**。全量跑（负载高、快照排队）时实测读到
        /// 顶边仍为 0 的槽位矩形 `(210,0)-(480,540)`，而稳定值是 `(210,250)-(480,540)` ——
        /// 卡中心 (450,691) 正好被这条边界切成"假红"。
        /// 本方法每轮同时推进服务端 / 启动器 / 竞技场 / 卡 UI，直到判定成立或超时（超时由调用方断言）。
        /// </summary>
        private static bool PumpUntilCardInsideSlot(ArenaOl arena, string areaUid, string uid, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                LocalMatchLauncher.Instance?.PumpOnce(0.05);
                if (arena != null && GodotObject.IsInstanceValid(arena)) arena._Process(0.05);

                var u = arena?.CardUIForTest(uid);
                if (u != null && GodotObject.IsInstanceValid(u)) u._Process(1.0 / 60.0);
                var s = arena?.AreaSlotForTest(areaUid);
                if (u != null && GodotObject.IsInstanceValid(u) && s != null
                    && GodotObject.IsInstanceValid(s)
                    && s.GetGlobalRect().HasPoint(u.GetVisualGlobalRect().GetCenter()))
                    return true;

                Thread.Sleep(5);
            }
            return false;
        }

        /// <summary>
        /// 手动推进指定卡 UI 的 `_Process`，让 `GlobalPosition.Lerp(TargetPosition)` 平滑移动收敛到位。
        /// headless 下 `TestsRunner._Ready()` 里 `SceneTree` 不迭代 ⇒ 子节点 `_Process` 不自动跑，
        /// 换区动画（`CardMoveAnim` 从旧位置平滑到新位置）会永远停在起点。拖拽/换区用例必须先 pump 它。
        /// </summary>
        /// <summary>
        /// 把卡的平滑位移泵到**收敛**（`CardUI._Process` 里的 `Lerp` 在 headless 下不会自动跑）。
        ///
        /// 【为什么不写死帧数】原实现固定 60 帧，全量跑时偶发红：卡中心停在 `(480,935)`——
        /// 正好是槽位矩形 `(210,250)-(480,540)` 的右边界之外，说明还没插值到位。
        /// 单套件跑同样代码是绿的 ⇒ 差别在上层帧 delta / 机器负载，不是逻辑。
        /// 改成"泵到 `GlobalPosition` 与 `TargetPosition` 的差 ≤ 1px 为止，最多 240 帧"。
        /// </summary>
        private static int PumpCardToTarget(CardUI ui, int maxFrames = 240)
        {
            if (ui == null || !GodotObject.IsInstanceValid(ui)) return -1;
            for (int i = 0; i < maxFrames; i++)
            {
                ui._Process(1.0 / 60.0);
                if (!GodotObject.IsInstanceValid(ui)) return -1;
                if (ui.GlobalPosition.DistanceTo(ui.TargetPosition) <= 1.0f) return i;
            }
            return maxFrames;
        }

        /// <summary>
        /// 推进出开局调度阶段（`TurnPhase.Mulligan` → 第一回合 `StartReset`）。
        ///
        /// 为什么必须显式推：本 rig 只挂了一个 `ArenaOl`（P1 视角），P2 会话没有 UI 接管 ⇒
        /// P2 的调度请求不会弹窗、也不进 `Gateway.PendingCount` ⇒ `SettleStartupChoices` 显示
        /// "已答完"但服务端仍停在 `Mulligan`（实测 `PriorityPlayerId=0`、费用 0）。
        /// 直接以服务端口径上报双方"不调度"，确定性推进（装配手段，不是被测对象）。
        /// </summary>
        private static void AdvanceToFirstTurn(Rig rig)
        {
            var tm = rig.Host.Game.TurnManager;
            if (tm != null && tm.IsMulliganPhase)
            {
                tm.ReportMulligan(1, new List<string>());
                tm.ReportMulligan(2, new List<string>());
            }
            rig.Host.PushSnapshot();
            Assert.IsTrue(PumpUntilArena(rig.Arena, () => !rig.Host.Game.TurnManager.IsMulliganPhase, 15000),
                "双方上报调度后应进入第一回合（否则行动权恒 0，一切需要行动权的交互都测不了）");
        }

        /// <summary>手牌里挑一张**角色卡**（开局手牌由卡组随机洗切，不能依赖"第一张恰好是角色"）。</summary>
        /// <summary>
        /// 手牌里挑一张**角色卡**（真模板）。开局手牌是随机洗切的，**可能一张角色都没有**——
        /// 全量跑时实测偶发红（"前置：开局手牌里应有角色卡"）。缺卡时从牌库顶补一张角色到手上并推快照，
        /// 让"几何命中 / 拖拽"类用例的前置稳定（只补一张测试用卡，不触碰玩法规则）。
        /// </summary>
        private static Script.Game.Entities.CardInstance PickHandCharacter(Rig rig)
        {
            var inHand = rig.Host.Game.ZoneManager.GetZoneCards(Script.Enums.CardZone.Hand, 1)
                .FirstOrDefault(c => c?.PlayerTemplate != null
                    && (c.PlayerTemplate.CategoryFlag & Script.Enums.CardCategory.Character) != 0);
            if (inHand != null) return inHand;

            var inDeck = rig.Host.Game.ZoneManager.GetZoneCards(Script.Enums.CardZone.Deck, 1)
                .FirstOrDefault(c => c?.PlayerTemplate != null
                    && (c.PlayerTemplate.CategoryFlag & Script.Enums.CardCategory.Character) != 0);
            if (inDeck == null) return null;
            rig.Host.Game.ZoneManager.MoveToHand(inDeck, 1);
            rig.Host.PushSnapshot();     // 客户端靠快照才知道手上多了这张卡
            return inDeck;
        }

        /// <summary>手牌里挑任意一张有玩家模板的卡（`PlayerTemplate != null` 才能被客户端渲染）。</summary>
        private static Script.Game.Entities.CardInstance PickHandCard(Rig rig)
            => rig.Host.Game.ZoneManager.GetZoneCards(Script.Enums.CardZone.Hand, 1)
                .FirstOrDefault(c => c?.PlayerTemplate != null);

        // 场上点选与角标用例需要真实角色。随机起手的 JC007 等会在进场时另开触发排序窗。
        private static Script.Game.Entities.CardInstance FieldTargetInHand(Rig rig)
        {
            var card = BtFixture.Hand(rig.Host.Game, "JC071_awalongyinshi");
            Assert.AreEqual(Script.Enums.CardCategory.Character, card.PlayerTemplate.CategoryFlag);
            rig.Host.PushSnapshot();
            Assert.IsTrue(PumpUntilArena(rig.Arena,
                () => rig.Arena.CardUIForTest(card.UID)?.Instance?.CurrentZone == Script.Enums.CardZone.Hand, 15000),
                "布场前应有可渲染的真实手牌角色");
            return card;
        }

        private static void CleanupStatic()
        {
            LocalMatchLauncher.StopIfRunning();
            LocalMatchLauncher.AutoEnterArena = true;
        }

        private static string DescribeStage(LocalMatchLauncher launcher)
        {
            if (launcher == null) return "启动器已退出（可能已失败）";
            if (!string.IsNullOrEmpty(launcher.LastError)) return launcher.LastError;
            return $"阶段「{launcher.StageName}」";
        }

        // ==================== 用例①：遏制分配·真实点击命中链路（基线样板） ====================

        /// <summary>
        /// 【GUI 注入基线】遏制分配场景下，用**真实鼠标事件**点场上地区 ⇒ 分配 +1。
        ///
        /// 这是"逼近手测"的最小闭环样板：不调 `BumpCurbFromFieldForTest`（绕过命中），
        /// 而是 `GuiInputDriver.Click` 走 `Viewport.PushInput` 完整输入管线，让
        /// `ArenaOl._Input` 的遏制分支自己命中地区。断言「先命中探针、再事件驱动状态」两半拆开。
        ///
        /// 这条用例与 `ChoiceWindowContractsTests.TestContract_CurbMarks_…` 覆盖同一场景，
        /// 但后者当时只能直接调分配函数；本套件验证的是**升级后的 `GuiInputDriver` 底座**。
        /// </summary>
        public void TestCurbMarks_真实点击地区分配()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                PumpArena(rig.Arena, 200);

                var areas = rig.Host.Game.AreaManager.GetOrderedAreaUids();
                Assert.IsTrue(areas != null && areas.Count >= 2, "前置：本局至少要有 2 个地区");
                string areaA = areas[0];
                string areaB = areas[1];

                // 构造遏制分配请求（复用 ChoiceWindowContractsTests 的下发方式，答者=P2）
                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.CurbMarks,
                    Amount = 2,
                    ForceChoice = true,
                    Prompt = "遏制2：请按地区分配要移除的势力标志",
                };
                req.OptionUids.Add(areaA); req.OptionUids.Add(areaB);
                req.OptionMaxAmounts.Add(2); req.OptionMaxAmounts.Add(1);
                req.OptionLabels.Add("地区1"); req.OptionLabels.Add("地区2");
                var task = rig.Host.Gateway.RequestChoice(2, req);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<TargetSelectionWindow>(rig.Arena) is { Visible: true }
                    && rig.Arena.AreaSlotForTest(areaA)?.IsTargetSelectable == true, 15000),
                    "遏制分配应弹出选目标窗");
                var win = FindWindow<TargetSelectionWindow>(rig.Arena);

                var slotA = rig.Arena.AreaSlotForTest(areaA);
                Assert.IsTrue(slotA != null, $"地区 {areaA} 应有槽位节点");
                Assert.IsTrue(slotA.IsTargetSelectable, $"候选地区 {areaA} 必须置为可点");

                // ---- 第一半：命中探针（排除"点不到"的坐标/布局问题） ----
                var center = slotA.GetGlobalRect().GetCenter();
                Assert.AreEqual(areaA, rig.Arena.CurbHitProbeForTest(center),
                    "槽位中心必须命中该地区（`_Input` 遏制分支用的就是这条命中链路）");

                // ---- 第二半：真实鼠标事件驱动状态（排除"输入分发"问题） ----
                GuiInputDriver.Click(rig.Arena, center, MouseButton.Left);
                PumpArena(rig.Arena, 100);
                Assert.AreEqual(1, rig.Arena.CurbAssignedOfForTest(areaA),
                    "真实左键点地区1 ⇒ 必须 +1（这是 `B-JC044-4` 的回归锚点：点了毫无反馈）");

                // 右键撤销
                GuiInputDriver.Click(rig.Arena, center, MouseButton.Right);
                PumpArena(rig.Arena, 100);
                Assert.AreEqual(0, rig.Arena.CurbAssignedOfForTest(areaA), "右键点地区1 ⇒ −1");

                GuiInputDriver.Click(rig.Arena, center, MouseButton.Left);
                GuiInputDriver.Click(rig.Arena, center, MouseButton.Left);
                Assert.IsFalse(win.ConfirmButton.Disabled);
                win.ConfirmButton.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000), "满量确认后应回包");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 用例②：选目标·真实点击回包（几何命中升级） ====================

        /// <summary>
        /// 【GUI 注入·几何命中】选目标（SelectTarget）场景，用**真实鼠标点击**命中地区并回包，
        /// 服务端收到的 `SelectedUid` 必须就是点中的那个地区。
        ///
        /// 这是把 `ChoiceWindowContractsTests.TestContract_SelectTarget` 里的
        /// `win.PickFromArena(uid)`（绕过几何命中）升级成**真实事件驱动**的关键一步：
        /// 验证 `_Input` 的 `_activationTargetActive` 分支 → `PickLegalActivationAreaAt` → `PickFromArena`
        /// 整条链路在 headless 下可被真实鼠标事件触达。
        /// </summary>
        public void TestSelectTarget_真实点击地区回包()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);

                var areaUid = rig.Host.Game.AreaManager.GetOrderedAreaUids().FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "服务端应至少有一个地区");

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.SelectTarget,
                    Prompt = "请选择一个高亮的地区",
                    ForceChoice = true,
                };
                req.OptionUids.Add(areaUid);
                var task = rig.Host.Gateway.RequestChoice(1, req);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<TargetSelectionWindow>(rig.Arena) is { Visible: true }, 15000),
                    "SelectTarget 应弹出 TargetSelectionWindow");
                var win = FindWindow<TargetSelectionWindow>(rig.Arena);
                Assert.IsTrue(win.Visible, "选目标窗应可见");

                // 候选地区必须已高亮（几何命中的前提）
                var slotA = rig.Arena.AreaSlotForTest(areaUid);
                Assert.IsTrue(slotA != null && slotA.IsTargetSelectable,
                    $"候选地区 {areaUid} 必须被标记为可选目标（否则玩家在场上点不中）");

                // ---- 第一半：命中探针（几何层） ----
                var center = slotA.GetGlobalRect().GetCenter();
                Assert.AreEqual(areaUid, rig.Arena.CurbHitProbeForTest(center),
                    "槽位中心必须命中该地区（`PickLegalActivationAreaAt`）");

                // ---- 第二半：真实点击 → 回包（输入分发层） ----
                GuiInputDriver.Click(rig.Arena, center, MouseButton.Left);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000),
                    "真实点击地区后应回包并完成服务端的挂起请求");
                Assert.AreEqual(areaUid, task.Result.SelectedUid,
                    "服务端收到的目标应就是玩家真实点中的那个地区（不是绕过命中的直调结果）");

                Assert.IsFalse(win.Visible, "选目标窗完成后应隐藏");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => AckOf(rig.Host, req) != null, 15000),
                    "点击后应收到 choice_ack");
                Assert.IsTrue(AckOf(rig.Host, req).Ok, "回执应为已接受");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 用例③：争夺区卡几何命中（PushSnapshot 路线修正） ====================

        /// <summary>
        /// 【GUI 注入·几何命中】造一张卡进争夺区，验证它被客户端投影**同步**（`CurrentZone==AreaZone`、
        /// UI 真在争夺区位置）后，`FieldCardHitProbeForTest` 能按坐标命中它。
        ///
        /// 【2026-11-03 修正】旧版错误结论"headless 下 MoveToArea 不驱动投影同步"是错的：
        /// 真正原因是漏了 `rig.Host.PushSnapshot()`。补上后客户端 `RebuildFromRef` 会把
        /// `CurrentZone` 从 Hand 翻成 AreaZone、`RebuildAreaZoneCards` 会把卡 UI 挂进地区槽。
        /// 这是「点场上卡选目标」用例的地基 —— 先证明卡级几何命中链可走通。
        /// </summary>
        public void TestHitProbe_争夺区卡几何命中()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                PumpArena(rig.Arena, 200);

                var areaUid = rig.Host.Game.AreaManager.GetOrderedAreaUids().FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "服务端应至少有一个地区");

                var handCard = FieldTargetInHand(rig);
                Assert.IsNotNull(handCard, "前置：应有一张可移入争夺区的真实角色");
                string uid = handCard.UID;

                // 服务端挪进争夺区 + 推快照（缺 PushSnapshot 客户端投影 CurrentZone 会停在 Hand）
                rig.Host.Game.ZoneManager.MoveToArea(handCard, areaUid, 1);
                rig.Host.PushSnapshot();

                // 等客户端卡 UI 出现且投影 zone 已同步
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => rig.Arena.CardUIForTest(uid)?.Instance?.CurrentZone == Script.Enums.CardZone.AreaZone, 15000),
                    "推快照后客户端投影应把卡同步成争夺区（CurrentZone==AreaZone）");

                var slot = rig.Arena.AreaSlotForTest(areaUid);
                Assert.IsTrue(slot != null, "地区应有槽位节点");

                // 【判据改成"容器归属"】投影 `CurrentZone` 只证明**数据**对；UI 到底挂在哪个容器里，
                // 才是"卡在不在争夺区位置"的直接原因。原来只靠坐标间接推断 ⇒ 全量跑时偶发红
                // （卡中心 (480,935) 落在槽位右边界外），分不清是"挂错容器"还是"插值没到位"。
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    {
                        var u = rig.Arena.CardUIForTest(uid);
                        var s = rig.Arena.AreaSlotForTest(areaUid);
                        return u != null && GodotObject.IsInstanceValid(u) && s != null && s.IsAncestorOf(u);
                    }, 15000),
                    "推快照后卡 UI 必须挂到地区槽位容器下"
                    + $"（实际父节点：{rig.Arena.CardUIForTest(uid)?.GetParent()?.Name}）"
                    + "——挂错容器时坐标永远是手牌区，坐标断言就只剩偶发红");

                var ui = rig.Arena.CardUIForTest(uid);
                Assert.IsTrue(ui != null && GodotObject.IsInstanceValid(ui), "卡 UI 节点应有效");
                Assert.AreEqual(areaUid, ui.Instance.ZoneDetailId, "卡的落点地区应就是移入的那个地区");

                // 换区动画（CardMoveAnim）让卡从手牌位平滑移到地区槽：headless 下子节点 _Process 不自动跑，
                // 必须手动 pump 卡 UI 的 _Process，否则位置停在起点（手牌位）。
                int pumped = PumpCardToTarget(ui);

                var rect = ui.GetVisualGlobalRect();
                Assert.IsTrue(rect.Size.X > 0 && rect.Size.Y > 0,
                    $"卡应有有效视觉包围盒（实际 {rect}）——否则几何命中永远落空");

                // 地区槽位矩形必须包含卡中心（证明 UI 真在争夺区位置，不是停手牌位）。
                // 【2026-11-09 改「目标驱动」】原来"泵完卡就立即读 `slot.GetGlobalRect()`"会假红：
                // 全量跑时读到的是**还没排版完**的槽位矩形 `(210,0)-(480,540)`（顶边还是 0），
                // 而排好版后是 `(210,250)-(480,540)`，卡中心 (450,691) 落在两者判定的分界上 ⇒
                // 卡其实已经收敛到静止位 (380,592)、只是槽位节点还在归位，却报"UI 停在手牌位"。
                // 与《测试规范》"墙钟预算型用例必须改目标驱动 + 卡死判定"同一条：等**两件事同时成立**。
                var center = ui.GetVisualGlobalRect().GetCenter();
                Assert.IsTrue(PumpUntilCardInsideSlot(rig.Arena, areaUid, uid, 15000),
                    $"卡中心 {center} 应落在地区槽位矩形内（槽位 {slot.GetGlobalRect()}，"
                    + $"卡目标位 {ui.TargetPosition}、当前位 {ui.GlobalPosition}、已泵 {pumped} 帧）"
                    + "——否则 UI 没在争夺区位置，几何命中无意义");

                // 几何命中成功：卡视觉包围盒中心必须命中该卡自身（`PickFieldCardAt`）
                Assert.AreEqual(uid, rig.Arena.FieldCardHitProbeForTest(ui.GetVisualGlobalRect().GetCenter()),
                    "卡视觉包围盒中心必须命中该卡自身");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 用例④：点场上卡选目标·真实点击回包 ====================

        /// <summary>
        /// 【GUI 注入·卡级几何命中】SelectTarget 的目标是**争夺区角色**（JC046 形态）时，
        /// 用真实鼠标点击卡中心，服务端回包 `SelectedUid` 必须就是点中的那张卡。
        ///
        /// 与 `ChoiceWindowContractsTests.TestPresentation_全cat1候选…` 的区别：后者到
        /// "点亮"为止，回包走 `win.PickFromArena(uid)`（绕过几何命中）；这里把最后一跳换成
        /// 真实 `GuiInputDriver.Click`，让 `_Input` 的 `_activationTargetActive` 分支 →
        /// `PickLegalActivationTargetAt` → 命中卡 → 回包 整条链真实走通。
        /// </summary>
        public void TestSelectTarget_真实点击争夺区角色回包()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                PumpArena(rig.Arena, 200);

                var areaUid = rig.Host.Game.AreaManager.GetOrderedAreaUids().FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "服务端应至少有一个地区");

                var handCard = rig.Host.Game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC071_awalongyinshi"), 1);
                Assert.IsNotNull(handCard, "前置：应有一张可移入争夺区的真实角色");
                string fieldUid = handCard.UID;

                rig.Host.Game.ZoneManager.MoveToArea(handCard, areaUid, 1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => rig.Arena.CardUIForTest(fieldUid)?.Instance?.CurrentZone == Script.Enums.CardZone.AreaZone, 15000),
                    "推快照后客户端投影应把卡同步成争夺区");
                SettleStartupChoices(rig);
                var ui = rig.Arena.CardUIForTest(fieldUid);
                Assert.IsTrue(ui != null && GodotObject.IsInstanceValid(ui), "卡 UI 节点应有效");
                PumpCardToTarget(ui);   // 换区动画收敛到地区槽（否则命中探针拿到的是手牌起点坐标）

                // 下发 SelectTarget，目标是这张卡
                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.SelectTarget,
                    Prompt = "请选择一个高亮的目标",
                    ForceChoice = true,
                };
                req.OptionUids.Add(fieldUid);
                var task = rig.Host.Gateway.RequestChoice(1, req);

                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 15000),
                    "SelectTarget（卡目标）应弹出 TargetSelectionWindow");
                var win = FindWindow<TargetSelectionWindow>(rig.Arena);

                // 卡必须被点亮（几何命中的前提：合法目标在 `_activationLegalCardUids` 里）
                ui = WaitForHighlightedFieldCard(rig.Arena, areaUid, fieldUid);
                Assert.IsTrue(ui.IsTargetHighlighted,
                    $"争夺区卡「{handCard.PlayerTemplate?.CardName}」应被点亮为可选目标");

                // ---- 第一半：命中探针（几何层） ----
                var center = ui.GetVisualGlobalRect().GetCenter();
                Assert.AreEqual(fieldUid, rig.Arena.LegalActivationTargetHitProbeForTest(center),
                    "卡视觉包围盒中心必须命中该卡自身（`PickLegalActivationTargetAt` 只认合法目标集）");

                // ---- 第二半：真实点击 → 回包（输入分发层） ----
                GuiInputDriver.Click(rig.Arena, center, MouseButton.Left);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000),
                    "真实点击争夺区角色后应回包并完成服务端挂起请求");
                Assert.AreEqual(fieldUid, task.Result.SelectedUid,
                    "服务端收到的目标应就是玩家真实点中的那张争夺区卡（不是绕过命中的直调结果）");

                Assert.IsFalse(win.Visible, "选目标窗完成后应隐藏");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // 请求下发前后可能重建节点。只在当前登记的卡已挂到地区槽、点亮并移动到位后读取点击坐标。
        private static CardUI WaitForHighlightedFieldCard(ArenaOl arena, string areaUid, string fieldUid)
        {
            Assert.IsTrue(PumpUntilArena(arena, () =>
            {
                var live = arena.CardUIForTest(fieldUid);
                var slot = arena.AreaSlotForTest(areaUid);
                if (live == null || !GodotObject.IsInstanceValid(live) || slot == null
                    || live.Instance?.CurrentZone != Script.Enums.CardZone.AreaZone
                    || !slot.IsAncestorOf(live) || !live.IsTargetHighlighted) return false;
                PumpCardToTarget(live);
                return slot.GetGlobalRect().HasPoint(live.GetVisualGlobalRect().GetCenter());
            }, 15000), $"当前目标 {fieldUid} 应在地区槽内点亮");
            return arena.CardUIForTest(fieldUid);
        }

        // ==================== 用例⑤：取消目标·观测口状态断言 ====================

        /// <summary>
        /// 【GUI 注入·状态机生命周期】进入「场上点选目标」态后，只读观测口应为 true、合法目标集非空；
        /// 真实点击选中后，观测口应复位、高亮全清。
        ///
        /// 这条锁的是阶段二新增只读观测口 + 目标状态机的进出：真实点击选目标会**进入**该态，
        /// 回包后**退出**（防"残留高亮/残留状态机"——正是用户手测偶发"点了没反应"的根因之一）。
        /// </summary>
        public void TestCancel_选目标状态机进出与复位()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                PumpArena(rig.Arena, 200);

                var areaUid = rig.Host.Game.AreaManager.GetOrderedAreaUids().FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "服务端应至少有一个地区");

                var handCard = rig.Host.Game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC071_awalongyinshi"), 1);
                Assert.IsNotNull(handCard, "前置：应有一张可移入争夺区的真实角色");
                string fieldUid = handCard.UID;
                rig.Host.Game.ZoneManager.MoveToArea(handCard, areaUid, 1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => rig.Arena.CardUIForTest(fieldUid)?.Instance?.CurrentZone == Script.Enums.CardZone.AreaZone, 15000),
                    "推快照后客户端投影应把卡同步成争夺区");
                SettleStartupChoices(rig);
                var ui = rig.Arena.CardUIForTest(fieldUid);
                PumpCardToTarget(ui);   // 换区动画收敛到地区槽

                // 进入前：状态机应是关闭的
                Assert.IsFalse(rig.Arena.ActivationTargetActiveForTest, "尚未下发选目标请求时状态机应关闭");
                Assert.AreEqual(0, rig.Arena.ActivationLegalCardCountForTest, "合法目标集应为空");

                var req = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.SelectTarget,
                    Prompt = "请选择一个目标",
                    ForceChoice = true,
                };
                req.OptionUids.Add(fieldUid);
                var task = rig.Host.Gateway.RequestChoice(1, req);

                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 15000),
                    "SelectTarget 应弹出 TargetSelectionWindow");
                var win = FindWindow<TargetSelectionWindow>(rig.Arena);

                // 进入后：状态机激活 + 合法目标集非空（观测口断言，不用间接推断）
                ui = WaitForHighlightedFieldCard(rig.Arena, areaUid, fieldUid);
                Assert.IsTrue(rig.Arena.ActivationTargetActiveForTest, "下发选目标后状态机应激活");
                Assert.AreEqual(1, rig.Arena.ActivationLegalCardCountForTest, "合法目标集应恰含这张卡");
                Assert.IsTrue(ui.IsTargetHighlighted, "目标卡应被点亮");

                // 真实点击选中 → 状态机复位 + 高亮全清
                GuiInputDriver.Click(rig.Arena, ui.GetVisualGlobalRect().GetCenter(), MouseButton.Left);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => task.IsCompleted, 15000),
                    "点击后应回包并完成服务端挂起请求");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => !rig.Arena.ActivationTargetActiveForTest, 15000),
                    "选中回包后选目标状态机应复位");
                Assert.AreEqual(0, rig.Arena.ActivationLegalCardCountForTest, "复位后合法目标集应清空");
                ui = rig.Arena.CardUIForTest(fieldUid);
                Assert.IsNotNull(ui, "复位后目标卡仍应在场上");
                Assert.IsFalse(ui.IsTargetHighlighted, "复位后目标卡高亮应清除");
                Assert.IsFalse(win.Visible, "选目标窗完成后应隐藏");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 用例⑤：双击资产取费（半注入，headless 限制已记录） ====================

        /// <summary>
        /// 【GUI 注入·双击取费】资产区的未横置卡，双击 ⇒ 横置产 1 点临时费用，
        /// 产费立即到账，随后优先权归本步骤的优先玩家。
        ///
        /// 【为什么是半注入】headless 下 `DisplayServer` 是 dummy，`GetGlobalMousePosition()`
        /// **恒为 (0,0)**（实测 `PushInput` 四种坐标组合、`WarpMouse`、`ParseInputEvent` 全部无效）
        /// ⇒ `TickPilePeek` 的悬停判定永不成立、资产浮层面板开不出来，而双击取费的唯一入口就是该面板
        /// （`CardUI` 对资产区卡 `CanDrag=false` 且不 emit 双击）。
        /// 故本用例绕过"悬停开面板"这一跳，其余全部真实：
        /// `OnPileMemberActivated` → `TryTapForTemporaryManaByDoubleClick`（横置产费判定 / 行动权门禁）
        /// → 上行 `TapForMana` → 服务端权威横置入池。
        /// </summary>
        public void TestTapForMana_资产双击横置取费()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                AdvanceToFirstTurn(rig);

                var game = rig.Host.Game;
                var pm = game.PlayerManager;

                // 造一张资产：取手牌一张 MoveToAsset（走真实区域移动 + 快照同步）。
                // 行动权归属随机（第一回合先手由服务端决定）⇒ 资产卡必须给**当前持行动权**的那一方，
                // 否则 `TryTapForTemporaryManaByDoubleClick` 的行动权门禁会直接忽略（用户口径：忽略而非报错）。
                int owner = game.TurnManager.PriorityPlayerId;
                Assert.IsTrue(owner == 1 || owner == 2, $"前置：行动权应已确立（实际 {owner}）");

                var card = PickHandCard(rig);
                Assert.IsTrue(card != null, "前置：开局手牌应至少有一张卡");
                game.ZoneManager.MoveToAsset(card, owner);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => rig.Arena.CardUIForTest(card.UID)?.Instance?.CurrentZone == Script.Enums.CardZone.AssetZone, 15000),
                    "推快照后客户端投影应把卡同步成资产区");

                Assert.IsFalse(card.IsTapped, "前置：资产卡应未横置");

                int tempBefore = pm.GetTemporaryMana(owner);
                int stackBefore = game.StackManager.Entries.Count;
                int stepPriority = game.TurnManager.GetPriorityPlayer();

                var field = rig.Arena.CardUIForTest(card.UID);
                var container = (Control)field.GetParent();
                var open = typeof(ArenaOl).GetMethod("OpenPilePeek", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                open.Invoke(rig.Arena, new object[] { container, "资产", new List<Script.Game.Entities.CardInstance> { field.Instance } });
                var peek = rig.Arena.GetNode<CardBadgePeek>("CardBadgePeek");
                var mirror = peek.FindChildren("*", "Control", true, false).OfType<CardUI>().Single(c => c.Instance == field.Instance);
                peek.PreviewAssetTap(card.UID, "rejected");
                Assert.IsTrue(mirror.IsTapped && !field.Instance.IsTapped, "预览不能改写权威横置状态");
                peek.ReconcileAssetTaps("rejected");
                Assert.IsFalse(mirror.IsTapped, "拒绝后恢复竖向");
                rig.Arena.SimulatePileMemberActivatedForTest(card.UID);
                Assert.IsTrue(mirror.IsTapped && Mathf.Abs(mirror.RotationDegrees - 90) < .01f,
                    "取费上行当帧，悬浮窗中的卡应立即横置");
                Assert.IsTrue(mirror.GetParent<Control>().CustomMinimumSize.X > mirror.GetParent<Control>().CustomMinimumSize.Y);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => pm.GetTemporaryMana(owner) == tempBefore + 1, 15000),
                    $"资产卡双击取费 ⇒ 临时费用应 +1（玩家{owner}：{tempBefore} → {tempBefore + 1}）");
                Assert.IsTrue(card.IsTapped, "取费后该资产卡应被横置");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count,
                    "横置取费**不入堆叠**（它是费用动作，不是效应）");
                Assert.AreEqual(stepPriority, game.TurnManager.PriorityPlayerId,
                    "横置取费完成后，行动权归本步骤优先玩家");

                // 反例：已横置的资产再双击 ⇒ 不产费（`TryTapForTemporaryManaByDoubleClick` 的 `IsTapped` 早退）
                int tempAfterFirst = pm.GetTemporaryMana(owner);
                rig.Arena.SimulatePileMemberActivatedForTest(card.UID);
                PumpArena(rig.Arena, 300);
                Assert.AreEqual(tempAfterFirst, pm.GetTemporaryMana(owner),
                    "已横置的资产再次双击不得重复产费");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        private static CardHoverPreview PinMember(Rig rig, string uid)
        {
            var field = rig.Arena.CardUIForTest(uid);
            typeof(ArenaOl).GetMethod("EnsureBadgePeek", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(rig.Arena, null);
            var peek = rig.Arena.GetNode<CardBadgePeek>("CardBadgePeek");
            peek.ShowNear(rig.Arena, "行动测试", new[] { field.Instance }, null, null);
            var preview = peek.MemberPreview;
            preview.ShowFor(field.Instance, peek.GetGlobalRect(), peek, PreviewSide.Right);
            preview.PinCurrent();
            rig.Arena._Process(0);
            Assert.IsTrue(preview.ClickPinned, "成员预览应维持固定");
            return preview;
        }

        public sealed class BqAssetActionGuiTests : TestRunner
        {
            [Scenario("SCN-BQ057-ASSET-GESTURE-AND-AREA-CANCEL", "WINDOW_CHAIN")]
            public void TestBQ057_资产面板区分取费与发动_地区取消零支付()
            {
                using var rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                var game = rig.Host.Game;
                var tm = game.TurnManager;
                Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionFirst, 1, out _));
                if (tm.PriorityPlayerId != 1)
                    Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionSecond, 1, out _));
                Assert.AreEqual(1, tm.PriorityPlayerId);
                var senator = game.CardManager.CreateCardInstance(JzWmFixture.Load("BQ", "BQ057_pitegangsaleisi"), 1);
                game.ZoneManager.MoveToAsset(senator, 1);
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                game.CardManager.AddCounter(council, EffectEngine.RenownMarker, 2);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AnyCardUIForTest(senator.UID) != null, 15000));
                Assert.IsTrue(DismissPendingTriggerOrder(rig));

                var cue = rig.Arena.AnyCardUIForTest(senator.UID).GetNode<Script.UI.CardGlow>("__Glow").Cue;
                Assert.IsTrue(cue.Actions != 0 && (cue.Actions & Script.Net.ActionCue.Ready) == 0,
                    "两点名誉可取费但不能发动，行动标记应为灰色");
                rig.Arena.SimulatePileMemberActivatedForTest(senator.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<AssetGestureChoiceWindow>(rig.Arena) is { Visible: true, PlayDisabled: true }, 15000),
                    "只有两点名誉时，资产行动置灰、取费仍可用");
                var gesture = FindWindow<AssetGestureChoiceWindow>(rig.Arena);
                Assert.IsFalse(gesture.TapDisabled);
                gesture.CancelButtonForTest.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.AreEqual(2, game.EffectEngine.GetRenown(1));
                Assert.IsFalse(senator.IsTapped);

                game.CardManager.AddCounter(council, EffectEngine.RenownMarker, 1);
                rig.Host.PushSnapshot();
                var client = (IMatchClientView)rig.Launcher.Seat1;
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => client.LastSnapshot?.View?.ActivatableUids.Contains(senator.UID) == true, 15000));
                var member = PinMember(rig, senator.UID);
                var lit = rig.Arena.AnyCardUIForTest(senator.UID).GetNode<Script.UI.CardGlow>("__Glow").Cue;
                Assert.IsTrue((lit.Actions & Script.Net.ActionCue.Ready) != 0,"三点名誉时行动可用");
                Assert.AreEqual(lit,((Script.UI.CardGlow)member.FindChild("__Glow",true,false)).Cue);
                var activate = member.GetNodeOrNull<Button>("ActivateAbility");
                var tap = member.GetNodeOrNull<Button>("TapForMana");
                Assert.IsNotNull(activate, "可激活的资产应显示行动");
                Assert.IsNotNull(tap, "可横置的资产应同时显示取费");
                Assert.AreEqual(activate.GlobalPosition.Y, tap.GlobalPosition.Y);
                Assert.IsTrue(activate.GetGlobalRect().End.X < tap.GlobalPosition.X);
                rig.Arena.GetNode<CardBadgePeek>("CardBadgePeek").HideNow();
                rig.Arena.SimulatePileMemberActivatedForTest(senator.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<AssetGestureChoiceWindow>(rig.Arena) is { Visible: true, PlayDisabled: false }, 15000));
                gesture = FindWindow<AssetGestureChoiceWindow>(rig.Arena);
                gesture.PlayButtonForTest.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<TargetSelectionWindow>(rig.Arena) is { Visible: true }, 15000));
                var target = FindWindow<TargetSelectionWindow>(rig.Arena);
                ButtonsOf(target).Single(button => button.Visible && button.Text.Contains("取消"))
                    .EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !tm.IsAtomicLocked, 15000));
                Assert.AreEqual(3, game.EffectEngine.GetRenown(1));
                Assert.AreEqual(Script.Enums.CardZone.AssetZone, senator.CurrentZone);
                Assert.IsFalse(senator.IsTapped);

                int mana = game.PlayerManager.GetTemporaryMana(1);
                rig.Arena.SimulatePileMemberActivatedForTest(senator.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<AssetGestureChoiceWindow>(rig.Arena) is { Visible: true }, 15000));
                gesture = FindWindow<AssetGestureChoiceWindow>(rig.Arena);
                gesture.TapButtonForTest.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => senator.IsTapped
                    && rig.Arena.AnyCardUIForTest(senator.UID) is CardUI assetUi && assetUi.Instance?.IsTapped == true, 15000));
                Assert.AreEqual(mana + 1, game.PlayerManager.GetTemporaryMana(1));
                Assert.AreEqual(3, game.EffectEngine.GetRenown(1));

                string area = JzWmFixture.Area(game);
                rig.Arena.SimulatePileMemberActivatedForTest(senator.UID);
                bool AreaHitReady()
                {
                    var slot = rig.Arena.AreaSlotForTest(area);
                    if (slot?.IsTargetSelectable != true || !rig.Arena.ActivationTargetSelectionActiveForTest) return false;
                    var point = slot.GetGlobalRect().GetCenter();
                    return rig.Arena.GetViewport().GetVisibleRect().HasPoint(point)
                        && rig.Arena.CurbHitProbeForTest(point) == area;
                }
                Assert.IsTrue(PumpUntilArena(rig.Arena, AreaHitReady, 15000), "目标地区在当前视口内并可命中");
                GuiInputDriver.Click(rig.Arena, rig.Arena.AreaSlotForTest(area).GetGlobalRect().GetCenter(), MouseButton.Left);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Top?.SourceCardUid == senator.UID, 15000),
                    "真实左键目标地区后，服务器收到选择并把资产行动入栈");
                Assert.AreEqual(0, game.EffectEngine.GetRenown(1));
                Assert.AreEqual(mana + 1, game.PlayerManager.GetTemporaryMana(1));
                JzWmFixture.Settle(game);
                Assert.AreEqual(Script.Enums.CardZone.AreaZone, senator.CurrentZone);
                Assert.AreEqual(area, senator.ZoneDetailId);
            }
        }

        public sealed class CqPaidRevealGuiTests : TestRunner
        {
            [Scenario("SCN-CQ030-CLIENT-PAID-REVEAL-BLOCK")]
            public void TestCQ030_联机座位投影置灰并拦住暗藏双击_进入行动步骤恢复()
            {
                using var rig = StartRig();
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                JzWmFixture.Field(game, JzWmFixture.Load("CQ", "CQ030_fengkuangzhiyingshaqila"), 1, 0);
                var covert = JzWmFixture.Field(game, JzWmFixture.Load("CQ", "CQ005_huanshenglingmakeximu"), 2, 1);
                covert.SetCovert(true);
                var asset = game.CardManager.CreateCardInstance(covert.PlayerTemplate, 2);
                game.ZoneManager.MoveToAsset(asset, 2);
                game.PlayerManager.GrantTemporaryMana(2, 8);
                game.TurnManager.FirstPlayerId = 1;
                game.TurnManager.PriorityPlayerId = 2;
                game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
                Assert.IsTrue(rig.Arena.SwitchViewSeat(2));
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(covert.UID)?.Instance?.IsCovert == true,
                    15000), "控制者客户端重建实际的暗藏牌背");
                var owner = (IMatchClientView)rig.Launcher.Seat2;
                var opponent = (IMatchClientView)rig.Launcher.Seat1;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => opponent.LastSnapshot?.Zones.Any(card =>
                    card.StableId == covert.StableId && card.IsCovert) == true, 15000), "对手也收到场上暗藏状态");
                Assert.IsTrue(owner.LastSnapshot.View.PaidRevealBlockedUids.Contains(covert.UID));
                Assert.IsFalse(opponent.LastSnapshot.View.PaidRevealBlockedUids.Contains(covert.UID));

                var ui = rig.Arena.CardUIForTest(covert.UID);
                Assert.IsTrue(ui.GetNode<TextureRect>("Backface").Modulate.R < 1f, "受到 CQ030 限制的暗藏者牌背置灰");
                int notifications = 0;
                ui.CovertRevealRequested += _ => notifications++;
                PressDoubleClick(ui);
                Assert.AreEqual(0, notifications, "受限控件不发出现身请求");
                var notice = FindWindow<OnlineNoticeWindow>(rig.Arena);
                Assert.IsTrue(notice?.MessageForTest?.Contains("你的行动步骤") == true, "双击置灰的暗藏者应解释现身限制");
                Assert.IsFalse(opponent.LastSnapshot.View.PaidRevealBlockReasons?.ContainsKey(covert.UID) == true);
                notice.DismissForTest();
                int mana = game.PlayerManager.GetAvailableMana(2);
                Assert.IsTrue(covert.IsCovert);

                game.TurnManager.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => owner.LastSnapshot?.CurrentPhase == (int)TurnManager.TurnPhase.ActionSecond,
                    15000), "实时投影收到敌方自己的行动步骤");
                ui = rig.Arena.CardUIForTest(covert.UID);
                Assert.AreEqual(Colors.White, ui.GetNode<TextureRect>("Backface").Modulate, "付费现身放行后解除置灰");
                PressDoubleClick(ui);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !covert.IsCovert, 15000), "双击实际驱动网络服务端付费现身");
                Assert.AreEqual(mana - covert.PlayerTemplate.Cost, game.PlayerManager.GetAvailableMana(2));

                static void PressDoubleClick(CardUI card)
                {
                    var center = card.GetVisualGlobalRect().GetCenter();
                    using var click = new InputEventMouseButton
                    {
                        Position = center, GlobalPosition = center,
                        ButtonIndex = MouseButton.Left, Pressed = true, DoubleClick = true,
                    };
                    card.EmitSignal(Control.SignalName.GuiInput, click);
                }
            }
        }

        // ==================== 用例⑤c：双击「可推进」计划（WM010 生产入口） ====================

        /// <summary>
        /// 【WM010·2026-11-30·GUI 注入·双击推进】计划结附于本方秘社 + 持行动权 + 有费用 ⇒ 双击直接推进。
        ///
        /// 上报缺陷是"双击附属牌无法推进"：旧链路只接到"横置取费 / 发动能力"两个出口，
        /// 而推进是**标准行动能力**（不入堆叠、不可响应、不是发动效果）⇒ 计划卡双击后一路走到
        /// "无可激活能力，忽略双击"，玩家看到的就是毫无反应。
        ///
        /// 【半注入】headless 下 `GetGlobalMousePosition()` 恒 (0,0)，悬停开浮层面板不可注入 ⇒
        /// 直调浮层双击出口（`SimulatePileMemberActivatedForTest`），其余全真实：
        /// 服务端座位投影（`AdvancePlanUids`）→ 上行 `AdvancePlan` 意图 → 服务端付费 + 放标志 → 快照回传。
        ///
        /// 断言四个方向（文档验收口径）：① 第一次推进立即到账；② 入堆叠为空（不可响应）；
        /// ③ 费用恰好 -1；④ 无资格时（费用耗尽）双击不产生任何副作用。
        /// </summary>
        public void TestAdvancePlan_计划双击付费推进()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                var tm = game.TurnManager;
                // 推进只在行动阶段开放（与建立资产同门禁）
                tm.CurrentPhase = TurnManager.TurnPhase.ActionSecond;
                int owner = tm.PriorityPlayerId;
                Assert.IsTrue(owner == 1 || owner == 2, $"前置：行动权应已确立（实际 {owner}）");
                // 【S02·2026-12-03】`ActionSecond` 的步骤归属是**后手**（`GetPriorityPlayer()` 返回
                // `FirstPlayerId == 1 ? 2 : 1`）。推进新门禁会校验"这一步是不是你的"⇒ 必须把先手设成
                // 当前持权者的对手，否则这条用例造的是"先手来打后手步骤"的不存在状态。
                tm.FirstPlayerId = 3 - owner;

                var council = CouncilMarks.GetCouncil(game.ZoneManager, owner);
                Assert.IsNotNull(council, "前置：该玩家应有秘社");

                // 用**真实卡** WM010（计划：萨尔贡之笛）：`CanAdvance` / `SecretPlan` 由卡效果构建器注入，
                // 客户端模板库里同一张也在（`NetClientCardManager` 扫 res://Cards/Data 建库），
                // 故按 TemplateUid 能重建出带「可推进」的实例。用测试自造模板会因客户端模板库没有该 UID
                // 而重建失败（实测日志：`无法解析模板：PLAN_GUI_ADV`）。
                var tmpl = Script.IO.CardTemplateLookup.ResolveByUid("WM010_jihuasaergongzhidi")
                           as Script.Data.Cards.PlayerCardData;
                if (tmpl == null)
                    tmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                        "res://Cards/Data/PlayerCards/WM/WM010_jihuasaergongzhidi.tres");
                Assert.IsNotNull(tmpl, "应能解析 WM010（计划：萨尔贡之笛）模板");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);
                Assert.IsTrue(tmpl.CanAdvance, "前置：WM010 卡数据应声明「可推进」");

                var plan = game.CardManager.CreateCardInstance(tmpl, owner);
                game.ZoneManager.AttachAndRegister(plan, council);
                game.PlayerManager.ClearTemporaryMana(owner);
                foreach (var asset in game.ZoneManager.GetZoneCards(Script.Enums.CardZone.AssetZone, owner))
                    asset.SetTapped(true);
                game.PlayerManager.GrantTemporaryMana(owner, 1);
                // 投影是**逐座位**生成的（`GameViewSnap.ViewerPlayerId`）：客户端只拿"当前视角座位"的那份，
                // 而计划属于持行动权的一方 ⇒ 必须把视角切到那一侧，否则永远读到"别人的计划不可推进（空表）"。
                Assert.IsTrue(rig.Arena.SwitchViewSeat(owner), $"应能切到座位{owner}的视角");
                PumpArena(rig.Arena, 200);
                // 投影只在"服务端没持原子锁"时才算得出资格（锁内 = 玩家本就不该动）
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !tm.IsAtomicLocked, 15000), "前置：原子锁应已释放");
                rig.Host.PushSnapshot();

                var serverView = game.BuildSnapshotFor(owner)?.View;
                Assert.IsNotNull(serverView, "服务端应能生成合法性投影");
                Assert.IsTrue(serverView.AdvancePlanUids.Contains(plan.UID),
                    "服务端投影应含该计划（诊断："
                    + $"阶段={tm.CurrentPhase} 优先权={tm.PriorityPlayerId} 归属={plan.ControllerId}"
                    + $" 宿主={plan.AttachedTo?.UID}/{plan.AttachedTo?.CurrentZone}"
                    + $" 费={game.PlayerManager.GetAvailableMana(owner)} 锁={tm.IsAtomicLocked}）");

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(plan.UID) != null, 15000),
                    "客户端应已渲染这张附属卡（否则双击无处可发）");
                // 客户端投影可能被"随后自动推送的锁内快照"覆盖 ⇒ 在锁外反复重推，直到客户端看到资格为止
                bool eligible = false;
                for (int i = 0; i < 120 && !eligible; i++)
                {
                    if (!tm.IsAtomicLocked) rig.Host.PushSnapshot();
                    PumpArena(rig.Arena, 50);
                    eligible = rig.Arena.AdvancePlanEligibleForTest(plan.UID);
                }
                Assert.IsTrue(eligible,
                    "客户端投影应把这张计划标为可推进（判据＝服务端 CanAdvancePlan）"
                    + $"（诊断：客户端可推进条数={rig.Arena.AdvancePlanEligibilityCountForTest}"
                    + $" 服务端含={game.BuildSnapshotFor(owner)?.View?.AdvancePlanUids?.Contains(plan.UID)}"
                    + $" 锁={tm.IsAtomicLocked} 优先权={tm.PriorityPlayerId} 阶段={tm.CurrentPhase}）");

                int intentBefore = rig.Arena.IntentSentCountForTest;
                int manaBefore = game.PlayerManager.GetAvailableMana(owner);
                Assert.AreEqual(1, manaBefore, "只保留一次推进所需的费用");
                int stackBefore = tm.StackManagerRef?.Entries.Count ?? 0;

                rig.Arena.SimulatePileMemberActivatedForTest(plan.UID);

                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => (plan.Counters.TryGetValue("推进标志", out int n) ? n : 0) == 1, 15000),
                    "双击推进 ⇒ 服务端应立即放 1 枚推进标志");
                Assert.AreEqual(PlayerIntent.Kind.AdvancePlan, rig.Arena.LastIntentKindForTest,
                    "上行的应是 AdvancePlan 意图（不是激活/横置）");
                Assert.IsTrue(rig.Arena.IntentSentCountForTest > intentBefore, "应确有一条意图上行");
                Assert.AreEqual(stackBefore, tm.StackManagerRef?.Entries.Count ?? 0,
                    "推进不入堆叠（标准行动能力，不能被响应）");
                Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(owner),
                    "推进付 1 点费用");

                // 反例：费用耗尽 ⇒ 投影不再亮，双击不得再涨标志（服务端也不会被叫到）
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !rig.Arena.AdvancePlanEligibleForTest(plan.UID), 15000),
                    "费用耗尽后投影应撤掉「可推进」");
                rig.Arena.SimulatePileMemberActivatedForTest(plan.UID);
                PumpArena(rig.Arena, 400);
                Assert.AreEqual(1, plan.Counters.TryGetValue("推进标志", out int still) ? still : 0,
                    "无费用时双击不得产生任何推进标志");
                Assert.AreEqual(Script.Enums.CardZone.AttachedZone, plan.CurrentZone, "计划仍结附在秘社上（无副作用）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 用例⑤d：WM017 两窗取目标（第二窗同区本方角色可点） ====================

        /// <summary>
        /// 从该玩家的手牌/牌库取一张**真角色卡**放进指定地区（客户端只有真模板才画得出卡面）。
        /// `accept`：调用方的挑选条件（例如"要有刀图标""防御力 &gt; 本次伤害""不能是灵体"）。
        /// <para>
        /// 【2026-12-01·全量红例二】`MoveToArea` 走的是真实落点钩子 ⇒ 会触发
        /// <see cref="LeaderRule.EnforceOnEntry"/>：「同一控制者场上至多 1 个领袖」／「同身份（独有）至多 1 张」
        /// 的**规则牺牲**收敛。它向该控制者下发 `SelectTarget`（客户端 `PresentFieldSingle`，与选目标窗
        /// **是同一个** `TargetSelectionWindow`），并在等待回包期间**持原子锁**（`RuleSacrificeScheduler`）。
        /// 布景不答复它的后果实测正是两种红法：
        /// <list type="bullet">
        /// <item>全量那轮：牺牲窗还开着 ⇒「候选=2」的断言**假通过**，随后两张卡的
        ///       `IsTargetHighlighted` 永远对不上 → 红在「第 1 窗：本方两个角色都亮」；</item>
        /// <item>本机单跑：两窗答完、`EndAtomicSection` 只降到深度 1 ⇒ `PlayCard` 被
        ///       「正在结算其它操作（响应窗口或触发窗口尚未关闭）」拒 → 红在「确认通过 ⇒ 入堆叠」。</item>
        /// </list>
        /// 所以这里移进场后**立刻按玩家动作答复**：牺牲刚进来的这张（调度器确定性兜底同样挑"最新进场"），
        /// 让棋盘回到进这张之前的合法状态，再由本方法换下一张候选。
        /// </para>
        /// </summary>
        private static Script.Game.Entities.CardInstance PlaceRealCharacter(Rig rig, int owner, string areaUid,
            Func<Script.Game.Entities.CardInstance, bool> accept = null, int maxTries = 12)
        {
            var game = rig.Host.Game;
            var zm = game.ZoneManager;
            int tries = 0;
            foreach (var zone in new[] { Script.Enums.CardZone.Hand, Script.Enums.CardZone.Deck })
            {
                foreach (var c in zm.GetZoneCards(zone, owner).ToList())   // 快照：下面会移走它
                {
                    if (c?.PlayerTemplate == null) continue;
                    if ((c.PlayerTemplate.CategoryFlag & Script.Enums.CardCategory.Character) == 0) continue;
                    if (accept != null && !accept(c)) continue;
                    if (tries++ >= maxTries) return null;
                    zm.MoveToArea(c, areaUid, owner);
                    if (AnswerRuleSacrificeOnEntry(rig, c)) return c;
                    // 被规则牺牲 ⇒ 已回墓地，换下一张候选（它会自然从手牌/牌库里消失，不必另加排除表）
                }
            }
            return null;
        }

        /// <summary>
        /// 答复"进场瞬间"可能弹出的**规则牺牲**窗（领袖／独有／道途）。返回该卡是否**留在场上**。
        ///
        /// 判定窗的依据是文案里的「牺牲」：三种规则共用同一个调度器与同一个窗口类型，
        /// 标题分别是「领袖：同控制者场上至多 1 个领袖，请选择一个牺牲」「独有：…」「道途：…」。
        /// 点哪张：**刚进场的这张**——它与调度器的确定性兜底（`PickDeterministic` 取 `c.Newest`）一致，
        /// 牺牲掉它等于把棋盘还原成"进这张之前"的状态。
        /// </summary>
        private static bool AnswerRuleSacrificeOnEntry(Rig rig, Script.Game.Entities.CardInstance card,
            int timeoutMs = 15000)
        {
            var arena = rig.Arena;
            if (!rig.Host.Game.CardManager.RuleSacrifices.IsSessionRunning)
                return card.CurrentZone == Script.Enums.CardZone.AreaZone;
            TargetSelectionWindow window = null;
            Assert.IsTrue(PumpUntilArena(arena, () =>
            {
                window = FindWindow<TargetSelectionWindow>(arena);
                return window is { Visible: true }
                    && (window.TitleLabel?.Text?.Contains("牺牲") == true
                        || window.HintLabel?.Text?.Contains("牺牲") == true)
                    && arena.CardUIForTest(card.UID)?.IsTargetHighlighted == true;
            }, timeoutMs), "规则牺牲会话在飞，快照及表现完成后必须打开正确窗口");
            var ui = arena.CardUIForTest(card.UID);
            Assert.IsTrue(ClickFieldCardOutsideWindow(arena, ui, new Rect2(window.Position, window.Size)),
                $"布景：规则牺牲窗应能点到刚进场的「{card.PlayerTemplate?.CardName}」");
            Assert.IsTrue(PumpUntilArena(arena, () => !rig.Host.Game.CardManager.RuleSacrifices.IsSessionRunning,
                timeoutMs), "回包后必须完成规则牺牲");
            return card.CurrentZone == Script.Enums.CardZone.AreaZone;
        }

        /// <summary>
        /// 在**不被弹窗遮住**的位置真实点击某张场上卡（headless 的真实约束：`TargetSelectionWindow` 是
        /// 居中的 Control，卡心落在它下面时点击会被窗口吞掉；而 `LegalActivationTargetHitProbeForTest`
        /// 只探"场上卡几何"，不探遮挡 ⇒ 只按卡心点会偶发"探针命中但点击没反应"）。
        /// 依次试卡心与四角内缩 8px 的点，取第一个"探针命中该卡 且 不在窗内"的点。
        /// </summary>
        private static bool ClickFieldCardOutsideWindow(ArenaOl arena, CardUI ui, Rect2 windowRect)
        {
            if (arena == null || ui == null || !GodotObject.IsInstanceValid(ui)) return false;
            string uid = ui.Instance?.UID;
            var r = ui.GetVisualGlobalRect();
            var pts = new List<Vector2> { r.GetCenter() };
            // 3×4 网格采样（内缩 6px）：地区里的卡会互相压住，卡心可能正好落在别的卡/地区槽之下，
            // 只有"未被遮挡的那一小块"才是玩家真能点中的地方。
            for (int iy = 0; iy < 4; iy++)
                for (int ix = 0; ix < 3; ix++)
                    pts.Add(new Vector2(
                        r.Position.X + 6 + (r.Size.X - 12) * (ix + 0.5f) / 3f,
                        r.Position.Y + 6 + (r.Size.Y - 12) * (iy + 0.5f) / 4f));
            foreach (var p in pts)
            {
                if (windowRect.HasPoint(p)) continue;
                // 两条探针都要认这个点：合法集几何 + **真实命中链路**（`PickFieldCardAt` 取最上层卡）
                if (arena.LegalActivationTargetHitProbeForTest(p) != uid) continue;
                if (arena.FieldCardHitProbeForTest(p) != uid) continue;
                GuiInputDriver.Click(arena, p, MouseButton.Left);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 收掉"布景动作"顺带开出来的**触发排序窗**。返回是否已收干净。
        ///
        /// 为什么必须有这一步：`PlaceRealCharacter` 是把真角色卡 `MoveToArea` 进地区，这会走真实发点
        /// ⇒ 带「进场触发」的卡（实测 `力场法师` JC004）会收集一条触发，服务端随即向 P1 下发
        /// `SelectTriggerOrder`。该窗是**模态**的：场上的点击会被它吞掉（实测第 2 窗那张敌方角色
        /// "探针命中但点了没反应"，服务端等到 `MultiTargetSlot` 超时按取消继续 ⇒ 用例红在
        /// 「两窗之后应弹确认面板」）。真实玩家此刻也只能先答复排序窗，所以这里按玩家会做的动作
        /// **「放弃剩余效果」** 收掉它，再开始打出。
        ///
        /// 只收可选触发：若条目里有强制触发，`DoneButton` 会被置灰（`OnlineTriggerOrderWindow.AnyMandatory`），
        /// 那是本用例布景不该制造的局面 ⇒ 直接断言失败并报出窗口标题，不静默跳过。
        /// </summary>
        private static bool DismissPendingTriggerOrder(Rig rig, int timeoutMs = 8000)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                var window = FindWindow<OnlineTriggerOrderWindow>(rig.Arena);
                bool waiting = rig.Host.Gateway.PeekPendingRequest(1)?.RequestKind == ChoiceRequest.Kind.SelectTriggerOrder
                    || rig.Host.Gateway.PeekPendingRequest(2)?.RequestKind == ChoiceRequest.Kind.SelectTriggerOrder;
                if (window?.Visible != true)
                {
                    if (!waiting && !rig.Host.Game.TurnManager.IsAtomicLocked) return true;
                    PumpArena(rig.Arena, 60);
                    continue;
                }
                var done = window.DoneButton;
                Assert.IsTrue(done != null && !done.Disabled,
                    $"布景触发排序窗应可放弃剩余效果：{window.TitleLabel?.Text}");
                done.EmitSignal(BaseButton.SignalName.Pressed);
                PumpArena(rig.Arena, 60);
            }
            return false;
        }

        /// <summary>
        /// 【WM017·2026-11-30 人工反馈 #5】真实客户端两窗取目标：「第二个角色无法点击」的验收。
        ///
        /// 旧链路的两个叠加缺陷：① 该卡走「一个窗多选」形状 ⇒ 第 2 槽候选必须开窗前一次性枚举，
        /// 而它依赖第 1 槽选中的角色所在地区（开窗时算不出来）；② `SameControllerOnce` 误加 ⇒
        /// 选定本方角色后**本方的第二个合法角色在客户端就被拦掉**。
        ///
        /// 断言（文档验收口径）：第 1 窗只亮本方角色；回包后第 2 窗里**同地区的本方与敌方角色都亮**，
        /// 第 1 窗那张自己与异地区角色都不亮（命中探针也不认）；两窗之后走确认面板并真的结算伤害。
        ///
        /// 【2026-12-01·NW06】**起手改成正式手牌打出意图**：旧版本直调 `PlayMultiTargetCardAsync`，
        /// 服务端一行就位，客户端"打出手牌"那一跳（拖拽 → 落点判定 → 上行 PlayCard）从未被跑过。
        /// 现在先验「排序锁占用期拖牌不得发窗/不得上行」，再按玩家动作清锁，然后真实拖牌上行。
        /// 两个取目标窗、高亮、真实鼠标点击、确认按钮仍全走生产链路。
        /// </summary>
        public void TestWM017_两窗取目标_第二窗同区本方与敌方都能点()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切到 P1 视角");
                PumpArena(rig.Arena, 200);

                var game = rig.Host.Game;
                var tm = game.TurnManager;
                Assert.IsTrue(tm.JumpToPhase(TurnManager.TurnPhase.ActionFirst, 1, out string phaseErr),
                    $"应能推进到行动步骤：{phaseErr}");
                if (tm.PriorityPlayerId != 1)
                    Assert.IsTrue(tm.JumpToPhase(TurnManager.TurnPhase.ActionSecond, 1, out _),
                        "先手若是 P2，则推进到后手行动步骤（P1 持权）");
                Assert.AreEqual(1, tm.PriorityPlayerId, "前置：P1 持行动权");

                var areas = game.AreaManager.GetOrderedAreaUids();
                Assert.IsTrue(areas.Count >= 2, "至少要有两个地区（一个同区、一个异区）");
                // DQ022 会给本区所有角色授予灵体，不能作为验证普通伤害的落点。
                int localIndex = areas.FindIndex(uid => WorldDeckManager.AreaNumberOf(
                    game.AreaManager.GetAreaInstance(uid)?.AreaTemplate?.UID) != "DQ022");
                Assert.IsTrue(localIndex >= 0, "需要一个不授予灵体的地区");
                int otherIndex = localIndex == 0 ? 1 : 0;
                string a0 = areas[localIndex];

                // 固定实卡，避免随机卡组的领袖、同名独有或灵体让测试误测规则牺牲。
                var actor = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM030_kuangrexinzhong"), 1, localIndex);
                var mate = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM039_PSCjingshenfenxishi"), 1, localIndex);
                var foe = JzWmFixture.Field(game, JzWmFixture.Load("LC", "LC001_xibier"), 2, localIndex);
                var far = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM011_yataiqutouzibuzhuguan"), 2, otherIndex);
                int expected = JzWmFixture.Count(game, actor, "计数:图标:黑刀,白刀:自身");
                Assert.IsTrue(expected > 0, "出手角色须有刀图标");
                Assert.IsTrue(foe.CurrentDefense > expected && !Script.Manager.DamageRules.IsSpirit(foe));

                // 【砰！】绿色忠诚 1、费用 1
                Cards.Effects.AllEffects.RegisterAll();   // 客户端也要能解析这张卡的模板与效果
                game.PlayerManager.GrantTemporaryMana(1, 3);
                JzWmFixture.Asset(game, 1, Script.Enums.CardColor.Green);
                JzWmFixture.Asset(game, 1, Script.Enums.CardColor.Green);
                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM017_peng"), 1);
                Assert.IsTrue(spell != null && !string.IsNullOrEmpty(spell.UID), "前置：【砰！】实例应创建成功");
                Assert.IsTrue(spell.PlayerTemplate != null && spell.PlayerTemplate.UID == "WM017_peng",
                    $"前置：【砰！】模板必须解析到（实际：{spell.PlayerTemplate?.UID ?? "null"}）");
                game.ZoneManager.MoveToHand(spell, 1);
                rig.Host.PushSnapshot();
                int manaBefore = game.PlayerManager.GetAvailableMana(1);
                Assert.IsTrue(manaBefore >= 1, "前置：应有足够费用");
                Assert.IsTrue(game.ZoneManager.GetZoneCards(Script.Enums.CardZone.Hand, 1).Any(c => c?.UID == spell.UID),
                    "前置：【砰！】应真的在 P1 手牌里（否则客户端无从拖起）");

                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        rig.Arena.CardUIForTest(actor.UID) != null && rig.Arena.CardUIForTest(mate.UID) != null
                        && rig.Arena.CardUIForTest(foe.UID) != null && rig.Arena.CardUIForTest(far.UID) != null, 20000),
                    "四张角色卡都应在客户端渲染出来（否则点击无处可发）");
                PumpCardToTarget(rig.Arena.CardUIForTest(actor.UID));
                PumpCardToTarget(rig.Arena.CardUIForTest(mate.UID));
                PumpCardToTarget(rig.Arena.CardUIForTest(foe.UID));
                PumpCardToTarget(rig.Arena.CardUIForTest(far.UID));

                // 注意：不要在这里缓存 `CardUI` 引用 —— 快照重建会换节点，点击/高亮一律按 UID 现取。

                // 手牌 UI 是"快照重建"的产物：`PushSnapshot` 若被判成无变化（增量），重建就不会跑，
                // 新加入手牌的那张就永远没有 `CardUI`。这里显式再推几次，直到它出现为止
                // （比单次 PushSnapshot + 干等稳，也不掩盖"真没渲染"——十轮还不出现就红）。
                for (int i = 0; i < 10 && rig.Arena.CardUIForTest(spell.UID) == null; i++)
                {
                    rig.Host.PushSnapshot();
                    PumpArena(rig.Arena, 300);
                }
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(spell.UID) != null, 20000),
                    $"手牌里的【砰！】应渲染出来（正式打出要拖这张）；"
                    + $"服务端区={spell.CurrentZone}，客户端视角手牌="
                    + $"{string.Join(",", ((IMatchClientView)rig.Launcher.Seat1)?.ClientZoneManager?.GetZoneCards(Script.Enums.CardZone.Hand, 1)?.Select(c => c?.UID) ?? new List<string>())}");

                // ---- ① 排序锁占用期：拖出手牌**不得**发目标窗、不得上行 ----
                // 自己造一轮真实排序请求（`SelectTriggerOrder`）而不是指望布景"碰巧"带出触发排序：
                // 布景角色有没有进场触发取决于随机发到什么牌（本局发到州议员贝伦·希恩斯，收集=0），
                // 靠天吃饭的断言迟早会在别的输入上漂。造请求则**必**开窗、**必**置本地模态。
                // 这一格锁的是「锁没清之前不许开始一个新的打出流程」：客户端模态先吞
                // （`OnLocalHandCardDragEnded` 首行），服务端 `CheckPlayCardGate` 兜底。
                // 造锁之前必须先确认场上没有别人持锁：否则"答完排序仍锁着"到底是造锁的副作用
                // 还是布景遗留，就分不清了（两者要修的地方完全不同）。
                // 用 PumpUntil 而不是即时值：布景答复之后服务端还要跑一步收尾才解锁。
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !game.TurnManager.IsAtomicLocked, 20000),
                    "前置：布景清完后原子锁应已释放（否则下面测到的就不是我造的这次排序锁）");
                var orderReq = new ChoiceRequest
                {
                    RequestKind = ChoiceRequest.Kind.SelectTriggerOrder,
                    PlayerId = 1,
                    OrderContextId = "gui_wm017_lock",
                    Prompt = "触发排序：请选择进入堆叠的顺序",
                };
                orderReq.OptionUids.Add(actor.UID);
                orderReq.OptionLabels.Add("（WM017 布景）测试触发");
                orderReq.OptionTexts.Add("只为制造排序锁占用，不参与任何断言");
                var orderTask = rig.Host.Gateway.RequestChoice(1, orderReq);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<OnlineTriggerOrderWindow>(rig.Arena) is { Visible: true }, 20000),
                    "排序窗应打开（这一格要验的正是它占着锁的时候）");

                int intentsBeforeLocked = rig.Arena.PlayCardSentCountForTest;
                int stackBeforeLocked = game.StackManager.Entries.Count;
                TryDragHandCardOnce(rig, spell.UID, a0);
                Assert.AreEqual(intentsBeforeLocked, rig.Arena.PlayCardSentCountForTest,
                    "★排序锁占用期间拖出手牌不得上行 PlayCard（锁没清就不该开始新的打出）");
                Assert.IsFalse(FindWindow<TargetSelectionWindow>(rig.Arena) is { Visible: true },
                    "★排序锁占用期间不得弹选目标窗（它会与排序窗互相顶替，玩家点哪边都是错的）");
                Assert.AreEqual(stackBeforeLocked, game.StackManager.Entries.Count, "★排序锁占用期间不得入堆叠");
                Assert.AreEqual(Script.Enums.CardZone.Hand, spell.CurrentZone, "牌仍应留在手牌（没有任何东西被消耗）");

                // ---- ② 按玩家动作清锁 ----
                // 被吞掉的那次拖拽不会自己开窗，所以这里仍应能正常答复排序窗。
                Assert.IsTrue(DismissPendingTriggerOrder(rig), "排序窗应能被答复（放弃剩余）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => orderTask.IsCompleted, 20000),
                    "排序回包应送达（锁已释放）");
                // 锁释放是**服务端**的事：回包送达后还要跑一次收尾才会真正解锁。
                // 断言它而不是靠固定 pump，是因为"答完排序却仍锁着"本身就是缺陷（后续任何打出都会被拒）。
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !game.TurnManager.IsAtomicLocked, 20000),
                    "★排序答复之后原子锁必须释放（否则玩家答完排序就再也打不出牌）");
                Assert.IsNull(FindWindow<OnlineTriggerOrderWindow>(rig.Arena),
                    "答复之后不应再挂着一个排序窗（否则下面的场上点击会继续被它吞掉）");
                Assert.IsFalse(FindWindow<TargetSelectionWindow>(rig.Arena) is { Visible: true },
                    "布景清完不该还挂着选目标窗（规则牺牲窗与它同类型，会顶替第 1 窗的断言）");

                // ---- ③ 正式手牌打出意图（不再直调服务端）----
                // 旧版本这里是 `tm.PlayMultiTargetCardAsync(1, spell.UID)`：服务端一行就位，
                // 客户端"打出手牌"这一跳（拖拽 → 落点判定 → 上行 PlayCard）从来没被跑过。
                // 现在改成真实拖拽，服务端由 `PlayCard` 意图自己进多目标取目标流程。
                int intentsBeforePlay = rig.Arena.PlayCardSentCountForTest;
                Assert.IsTrue(TryDragHandCardOnce(rig, spell.UID, a0),
                    "清锁之后手牌应能起拖（本地模态已退出）");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => rig.Arena.PlayCardSentCountForTest > intentsBeforePlay, 20000),
                    "★清锁后拖出手牌必须上行 PlayCard（正式手牌打出意图）");
                Assert.AreEqual(spell.UID, rig.Arena.LastPlayCardUidForTest, "上行的必须是这张【砰！】");
                Assert.AreEqual("", rig.Arena.LastPlayCardAreaUidForTest ?? "",
                    "多目标卡＝裸意图：目标由服务端逐槽下发，客户端不预选地区");

                // ---- 第 1 窗：只列本方角色 ----
                // 高亮一律**每轮重新取 UI 节点**：快照重建会换掉 `CardUI` 实例，抓住旧引用会永远读不到高亮
                // （全量负载下重建更频繁）。这也是 2026-12-01 全量那轮"候选=2 但两张都不亮"的第二个来源。
                Func<string, bool> lit = uid => rig.Arena.CardUIForTest(uid)?.IsTargetHighlighted == true;
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true
                              && rig.Arena.ActivationLegalCardCountForTest == 2, 20000),
                    "第 1 窗应出现，候选恰为本方两个角色");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => lit(actor.UID) && lit(mate.UID), 15000),
                    "第 1 窗：本方两个角色都亮");
                Assert.IsFalse(lit(foe.UID) || lit(far.UID),
                    "第 1 窗：敌方角色不亮（卡文写「本方角色」）");

                // ---- 真实点击第 1 窗 ----
                var win1 = FindWindow<TargetSelectionWindow>(rig.Arena);
                Assert.IsTrue(win1 != null && win1.Visible, "第 1 窗应可见");
                Assert.IsTrue(ClickFieldCardOutsideWindow(rig.Arena, rig.Arena.CardUIForTest(actor.UID),
                        new Rect2(win1.Position, win1.Size)),
                    "第 1 窗：应在不被窗挡住的位置点到本方角色");

                // ---- 第 2 窗：按第 1 窗选中的角色重算候选 ----
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => lit(foe.UID), 20000),
                    "★第 2 窗应把**同地区的敌方角色**点亮（旧实现开窗时算不出候选）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => lit(mate.UID), 10000),
                    "★同地区的**本方**另一个角色也必须能点（人工反馈的正是这一格点不到）");
                Assert.IsFalse(lit(actor.UID), "第 1 窗那张自己不能再占第 2 槽（卡文写「另一个」）");
                Assert.IsFalse(lit(far.UID), "异地区角色不亮（「本地区」以第 1 窗角色为锚）");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true
                              && rig.Arena.ActivationTargetActiveForTest, 15000),
                    "第 2 窗应是**已打开**的选目标态（不是只有高亮、窗还没开）");
                PumpArena(rig.Arena, 200);   // 等窗口排版稳定（headless 下不自动跑帧）
                Assert.AreEqual(foe.UID,
                    rig.Arena.LegalActivationTargetHitProbeForTest(
                        rig.Arena.CardUIForTest(foe.UID).GetVisualGlobalRect().GetCenter()),
                    "同区敌方角色命中探针应命中它自己（几何层承认可点）");
                Assert.AreNotEqual(far.UID,
                    rig.Arena.LegalActivationTargetHitProbeForTest(
                        rig.Arena.CardUIForTest(far.UID).GetVisualGlobalRect().GetCenter()) ?? string.Empty,
                    "异区角色命中探针不得命中（不是合法目标）");

                // ---- 真实点击第 2 窗（选敌方受害方） ----
                var win2 = FindWindow<TargetSelectionWindow>(rig.Arena);
                Assert.IsTrue(win2 != null && win2.Visible, "第 2 窗应可见");
                Assert.IsTrue(ClickFieldCardOutsideWindow(rig.Arena, rig.Arena.CardUIForTest(foe.UID),
                        new Rect2(win2.Position, win2.Size)),
                    "第 2 窗：应在不被窗挡住的位置点到同地区敌方角色");

                // ---- 确认面板（生产窗面：通用决策面板的 ConfirmTargets 分支） ----
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<ChoicePromptPanel>(rig.Arena) != null, 20000),
                    "两窗之后应弹确认面板");
                var panel = FindWindow<ChoicePromptPanel>(rig.Arena);
                var confirm = ButtonsOf(panel).FirstOrDefault(b => b.Text != null && b.Text.StartsWith("确认"));
                Assert.IsTrue(confirm != null,
                    $"确认面板应有「确认」按钮（实际：{string.Join(" | ", ButtonsOf(panel).Select(b => b.Text))}）");
                confirm.EmitSignal(BaseButton.SignalName.Pressed);

                // 没有 task 可等了（打出由意图驱动）：判据改成"服务端真的收下这张牌"——
                // 弃牌堆/堆叠/费用三处同时到位，才算打出成功。
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Entries.Count >= 1, 20000),
                    "确认后应完成打出（效果入堆叠）");
                Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1), "【砰！】费用 1");

                Assert.AreEqual(1, game.StackManager.Entries.Count, "确认后应恰好一条效果入堆叠");
                // 结算时序不属本用例观测面（见 `P3MultiTargetTests`）；这里只把堆叠推完以验伤害落点
                JzWmFixture.Settle(game);
                Assert.AreEqual(expected, foe.Damage, "受害方受到的伤害等于第 1 窗角色的黑刀和白刀总数");
                Assert.AreEqual(Script.Enums.CardZone.AreaZone, foe.CurrentZone, "防御力足够，结算后仍在场上");
                Assert.AreEqual(0, mate.Damage, "本方的另一个角色只作候选，不挨打");
                Assert.AreEqual(0, actor.Damage, "参照槽（伤害来源）自己不挨打");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 用例⑤c：布景的规则牺牲窗（WM017 红的真根因，专证） ====================

        /// <summary>
        /// 【2026-12-01·全量红例二·专证】把"第二个同身份角色"放进同一控制者的地区时，
        /// `LeaderRule.EnforceOnEntry` → `RuleSacrificeScheduler` 会下发**规则牺牲**窗（独有）。
        ///
        /// 它为什么能把别的用例拖红：窗是模态的、且**持原子锁**，而它与多目标的选目标窗**同类型**
        /// （都是 `TargetSelectionWindow`）—— 布景不收掉它就会出现两种截然不同的失败：
        /// 「候选=2」假通过、高亮对不上（全量那轮），或两窗答完后 `PlayCard` 被
        /// 「正在结算其它操作（响应窗口或触发窗口尚未关闭）」拒（本机单跑那轮）。
        ///
        /// 本用例用**同模板克隆**造同一身份（`UniqueRule.IdentitiesOnField` 只认身份，
        /// 不依赖随机发到什么牌），断言三件事：
        /// ① 第二张真的被规则牺牲（进墓地，不入堆叠）；② 窗已关；③ **原子锁已释放**。
        /// </summary>
        public void TestWM017c_布景放进同身份角色时规则牺牲窗被答复且原子锁释放()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切到 P1 视角");
                PumpArena(rig.Arena, 200);

                var game = rig.Host.Game;
                var tm = game.TurnManager;
                Assert.IsTrue(tm.JumpToPhase(TurnManager.TurnPhase.ActionFirst, 1, out string phaseErr),
                    $"应能推进到行动步骤：{phaseErr}");

                var areas = game.AreaManager.GetOrderedAreaUids();
                Assert.IsTrue(areas.Count >= 1, "至少一个地区");
                string a0 = areas[0];

                var seed = game.CardManager.CreateCardInstance(JzWmFixture.Load("LC", "LC030_Jluobocihaidiao"), 1);
                game.ZoneManager.MoveToHand(seed, 1);
                Assert.IsFalse(string.IsNullOrEmpty(seed.PlayerTemplate.UniqueField), "采用固定的非领袖独有角色");

                var first = PlaceRealCharacter(rig, 1, a0, c => c.UID == seed.UID);
                Assert.IsTrue(first != null, "前置：第一张同身份角色应能留场（不触发规则牺牲）");
                string identity = first.PlayerTemplate?.UniqueField;

                // 同模板克隆：`UniqueField` 相同 ⇒ 独有冲突（与卡名、随机发牌无关）
                var clone = game.CardManager.CreateCardInstance(first.PlayerTemplate, 1);
                game.ZoneManager.MoveToHand(clone, 1);
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 200);

                var placed = PlaceRealCharacter(rig, 1, a0, c => c.UID == clone.UID);
                Assert.IsNull(placed, "★第二张同身份角色进场 ⇒ 应被规则牺牲（独有），不得留场");
                Assert.AreEqual(Script.Enums.CardZone.Graveyard, clone.CurrentZone,
                    "被规则牺牲者应进墓地");
                Assert.IsTrue(LeaderRule.LeadersOnField(game.CardManager, 1).Count <= 1,
                    "场上的独有/领袖收敛后，同控制者至多 1 个领袖");

                DismissPendingTriggerOrder(rig);   // 牺牲会带出死亡触发，先按玩家动作收掉
                Assert.IsFalse(FindWindow<TargetSelectionWindow>(rig.Arena) is { Visible: true },
                    "★规则牺牲窗必须已关闭（否则它会顶替后续用例的选目标窗断言）");
                Assert.IsFalse(tm.IsAtomicLocked,
                    "★答复之后原子锁必须释放（否则后续出牌会被「正在结算其它操作」拒）");
                Assert.IsTrue(first.CurrentZone == Script.Enums.CardZone.AreaZone,
                    $"先留场的那张应仍在场上（身份＝{identity}）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 用例⑤e：WM085 额外费用 → 结算期检索（真实窗序） ====================

        /// <summary>
        /// 【WM085·D03 多窗口窗序】「隐秘：+3／**额外费用：牺牲四个角色**／行动：选择目标地区，
        /// 从你的牌库中寻找一张异界角色牌，将它放置进场并置于该地区，然后洗牌」。
        ///
        /// 服务端规则已由 `JzWmCardWiringTests` / `JzWmPaymentAndCounterTests` 覆盖（少选不误付、
        /// 四张先牺牲再入栈、检索落点）。D03 缺的是**客户端连续应答**这一段，本用例专补：
        ///  ① 额外费用多选窗：四张候选全亮、恰好四张才能提交（少选时「确认」不可用）；
        ///  ② 提交后才入堆叠；**结算期检索窗等待期间堆叠条目仍在**（事务还没结算完，不是"先清栈再问"），
        ///     且**真的推进过退场时长**（`ArenaOl.StackRetireDuration`）后条目仍未淡出；
        ///  ③ 检索窗选到异界角色并确认 ⇒ 正面进场到**打出时选的地区**、事务进墓地、锁与视图各清理一次；
        ///  ④ 取消检索（合法终止）同样只收尾一次：事务进墓地、堆叠清空、锁释放、牌库不动。
        ///
        /// 【WN05·2026-12-02】起牌改为**真实手牌拖拽**（`DragCardToOwnArea` → `OnLocalHandCardDragEnded`
        /// → 上行 `PlayCard(地区)`），不再直调 `tm.PlayWithExtraCostAsync`：原写法把"打出时选的地区"
        /// 当成测试参数，验不到客户端是否真的把它带上行。现在落点选在**与费用角色不同的地区**，
        /// 检索落点必须跟着走 ⇒ 地区这一维才有判别力。
        /// </summary>
        [Scenario("SCN-WM085-WINDOW-CHAIN", "WINDOW_CHAIN")]
        public void TestWM085_额外费用四选与结算期检索窗连续应答()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切到 P1 视角");
                PumpArena(rig.Arena, 200);

                var game = rig.Host.Game;
                var tm = game.TurnManager;
                Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionFirst, 1, out string phaseErr),
                    $"应能推进到行动步骤：{phaseErr}");
                if (tm.PriorityPlayerId != 1)
                    Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionSecond, 1, out _),
                        "先手若是 P2，则推进到后手行动步骤（P1 持权）");
                Assert.AreEqual(1, tm.PriorityPlayerId, "前置：P1 持行动权");

                var areas = game.AreaManager.GetOrderedAreaUids();
                Assert.IsTrue(areas.Count >= 2, "至少两个地区（费用角色一处、目标地区另一处）");
                string a0 = areas[0];    // 四张费用角色所在
                string a1 = areas[1];    // ★ 打出时选的目标地区（必须与 a0 不同，否则地区维度没有判别力）

                // ---- 布景：四张本方角色（**固定实卡**，不经随机卡组）----
                // 【2026-12-02·WN05】原来用 `PlaceRealCharacter(rig, 1, a0)` 从随机卡组里顺次取 4 张，
                // 实测第 4 张抽到「青手费南迪尔」（卡面自带领袖，且同名独有）⇒ 进场瞬间要弹**两个**
                // 规则牺牲裁决（日志：「已有裁决在飞，领袖/玩家1 并入同一收敛循环」「独有/玩家1 …」），
                // 在合并裁决下客户端点不中刚进场的这张 ⇒ 红在布景（与本用例要验的窗序毫无关系）。
                // 与同文件 `TestWM017_两窗取目标`、「砰！」两处同一个处理办法：改用**无领袖 / 无独有 /
                // 无灵体 / 无进场触发**的固定实卡，让布景零裁决、可复现。
                // ⚠ 印刷防御力必须 > 0：`XQ046_wumingshiti`（无名尸体，Defense=0）进场即被判"防御力=0 即死"
                //    送进墓地（实测日志「防御力下降后满足死亡判据（伤害0 ≥ 上限0）→ 死亡」）。
                var fodder = new List<Script.Game.Entities.CardInstance>();
                foreach (var (pack, id) in new[]
                         {
                             ("JC", "JC084_jietouhunhun"),      // 1 费 人类/罪犯：两条「持续」加图标，不涉及选择
                             ("JC", "JC125_wuzhiluren"),        // 0 费 人类：持续只影响构筑
                             ("XQ", "XQ052_wuzhilurennv"),      // 0 费 人类：同上
                             ("LC", "LC021_chenzhidebaobiao"),  // 1 费 人类/保镖：公开＋护卫1（不涉及选择）
                         })
                {
                    var seed = game.CardManager.CreateCardInstance(JzWmFixture.Load(pack, id), 1);
                    game.ZoneManager.MoveToHand(seed, 1);
                    var c = PlaceRealCharacter(rig, 1, a0, x => x.UID == seed.UID);
                    Assert.IsTrue(c != null && c.UID == seed.UID,
                        $"布景：「{seed.PlayerTemplate?.CardName}」应能进场留场（固定实卡，不会触发规则牺牲）");
                    fodder.Add(c);
                }
                Assert.AreEqual(4, fodder.Select(c => c.UID).Distinct().Count(), "四张费用角色应是四个不同实例");
                Assert.IsTrue(fodder.All(c => c.CurrentZone == Script.Enums.CardZone.AreaZone), "四张都应在场上");

                // ---- 牌库顶放一张【异界】**角色**（检索候选）----
                // ⚠ 必须是 `CategoryFlag == 角色`：BQ113 之类 `CategoryFlag=24`（附属/其他）虽然也带
                // 「异界」子类别，但 `类别:角色;子类别:异界` 是两个段都要过 ⇒ 候选恒 0，
                // 服务端会走"未找到仍洗牌"分支**不下发检索窗**（本次首跑就红在这里，不是窗没实现）。
                // 候选要能在进场后留在目标地区，避免额外的强制触发占用结算锁。
                var outsider = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ026_mutianshiliruier"), 1);
                Assert.IsFalse(string.IsNullOrEmpty(outsider?.UID), "异界角色模板应可加载");
                Assert.IsTrue((outsider.PlayerTemplate.CategoryFlag & Script.Enums.CardCategory.Character) != 0,
                    "布景前提：检索候选必须是角色（否则检索必然 0 候选、不会开窗）");
                game.ZoneManager.MoveToDeckTop(outsider, 1, true);

                // ---- 手牌：WM085（费用 2、无颜色/领域忠诚需求）----
                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM085_maoshidezhaohuan"), 1);
                game.ZoneManager.MoveToHand(spell, 1);
                game.PlayerManager.GrantTemporaryMana(1, 6);
                rig.Host.PushSnapshot();

                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => fodder.All(c => rig.Arena.CardUIForTest(c.UID) != null), 20000),
                    "四张费用角色都应在客户端渲染出来（否则多选窗无处可点）");
                foreach (var c in fodder) PumpCardToTarget(rig.Arena.CardUIForTest(c.UID));
                Assert.IsTrue(DismissPendingTriggerOrder(rig), "布景的触发排序窗应能被答复");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<TargetSelectionWindow>(rig.Arena) is not { Visible: true }, 8000),
                    "布景清完不该还挂着选目标窗（规则牺牲窗与它同类型，会顶替第 1 窗的断言）");

                // 【WP03】洗牌计数：`DeckManager.Initialize` 只写字段、不清牌 ⇒ 可以就地换掉随机源，
                // 之后每次 `ShufflePlayerN()` 都被计到。用它把「有／无命中都恰好洗一次」变成可断言的事实
                // （此前只能从日志里肉眼看「🔀 玩家1 牌库已洗牌」出现几次）。
                var rng = new CountingRandomSource(game.RandomSource);
                game.DeckManager.Initialize(game.CardManager, rng);

                int manaBefore = game.PlayerManager.GetAvailableMana(1);
                int stackBefore = game.StackManager.Entries.Count;

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(spell.UID) != null, 15000),
                    "手牌里的 WM085 应有 UI");
                var spellUi = rig.Arena.CardUIForTest(spell.UID);
                PumpCardToTarget(spellUi);

                // ---- ⓪ 取消分支（**先做**：取消不消耗布景，四张费用角色原样留场，供后面确认链复用）----
                // 【WN05·2026-12-02】WM085 的检索窗是**强制**的（卡文没有"可以寻找"⇒ `ForceChoice=true`
                // ⇒ `CardPickWindow.AllowCancel=false`，客户端连取消按钮都不画）。真正可取消的出口是
                // **额外费用多选窗**（`manyKind` 分支 `ForceChoice=false`，服务端注释"仍可整次取消"），
                // 所以"取消后锁和视图各清理一次"必须在这一窗上验，不能去等检索窗的取消按钮。
                int sentBeforeCancel = rig.Arena.PlayCardSentCountForTest;
                Assert.IsTrue(TryDragHandCardOnce(rig, spell.UID, a1),
                    "★按下手牌 WM085 应进入拖拽态（拖不动就没有后面的窗链）");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => rig.Arena.PlayCardSentCountForTest > sentBeforeCancel, 15000),
                    "★松手后必须真的上行 PlayCard（不得静默无反应）");
                Assert.AreEqual(spell.UID, rig.Arena.LastPlayCardUidForTest,
                    "★上行 PlayCard 的首参必须是被拖的 WM085");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 20000),
                    "★取消分支前置：额外费用多选窗应弹出");

                var feeWin = FindWindow<TargetSelectionWindow>(rig.Arena);
                var cancelBtn = ButtonsOf(feeWin)
                    .FirstOrDefault(b => b.Text == "取消" && b != feeWin.ConfirmButton && !b.Disabled);
                Assert.IsTrue(cancelBtn != null,
                    "★费用窗必须给「取消」出口（`ForceChoice=false` ⇒ 玩家可以整次不打出）");
                cancelBtn.EmitSignal(BaseButton.SignalName.Pressed);

                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<TargetSelectionWindow>(rig.Arena) is not { Visible: true }, 15000),
                    "★取消后费用窗应关闭（不得留一个点不动的窗挡住后续操作）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !tm.IsAtomicLocked, 15000),
                    "★取消后原子锁应释放（不放锁 ＝ 之后再也打不出任何牌）");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count, "★取消 ⇒ 不入堆叠");
                Assert.AreEqual(Script.Enums.CardZone.Hand, spell.CurrentZone, "★取消 ⇒ 事务留在手牌");
                Assert.IsTrue(fodder.All(c => c.CurrentZone == Script.Enums.CardZone.AreaZone),
                    "★取消 ⇒ 一张费用角色都不该被牺牲（费用与打出同生共死）");
                Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "★取消 ⇒ 不得扣费");
                Assert.IsTrue(FindWindow<CardPickWindow>(rig.Arena) is not { Visible: true },
                    "★取消 ⇒ 不得继续走到检索窗");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1), "★取消后不得残留未答请求");

                // ---- ⓪′ 真实手牌拖拽（确认链）：把 WM085 拖到 **a1**（目标地区）松手 ⇒ 上行 PlayCard(地区=a1) ----
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(spell.UID) != null, 15000),
                    "取消后 WM085 应仍在手牌区（有 UI 才能再拖一次）");
                PumpCardToTarget(rig.Arena.CardUIForTest(spell.UID));
                int sentBefore = rig.Arena.PlayCardSentCountForTest;
                Assert.IsTrue(TryDragHandCardOnce(rig, spell.UID, a1),
                    "★按下手牌 WM085 应进入拖拽态（拖不动就没有后面的窗链）");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => rig.Arena.PlayCardSentCountForTest > sentBefore, 15000),
                    "★松手后必须真的上行 PlayCard（不得静默无反应）");
                Assert.AreEqual(spell.UID, rig.Arena.LastPlayCardUidForTest,
                    "★上行 PlayCard 的首参必须是被拖的 WM085");

                // ---- ① 额外费用多选窗：四张候选全亮 ----
                Func<string, bool> lit = uid => rig.Arena.CardUIForTest(uid)?.IsTargetHighlighted == true;
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 20000),
                    "★打出前必须弹「额外费用：选择要牺牲的角色」多选窗（服务端 SelectHandCards + 场上候选）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => fodder.All(c => lit(c.UID)), 15000),
                    "★四张候选都必须点亮（费用是「牺牲四个角色」，不是随选几张）");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count, "费用还没付完，此时不得入堆叠");
                Assert.AreEqual(Script.Enums.CardZone.Hand, spell.CurrentZone, "多选窗待答期间事务卡仍在手上");

                var win = FindWindow<TargetSelectionWindow>(rig.Arena);
                Assert.IsTrue(win?.ConfirmButton != null && win.ConfirmButton.Disabled,
                    "★一张都没选时「确认」应不可用（必须恰好四张）");

                // ---- 真实点击前三张：仍不可确认 ----
                foreach (var c in fodder.Take(3))
                {
                    Assert.IsTrue(ClickFieldCardOutsideWindow(rig.Arena, rig.Arena.CardUIForTest(c.UID),
                            new Rect2(win.Position, win.Size)),
                        $"应在不被窗挡住的位置点到「{c.PlayerTemplate?.CardName}」");
                    PumpArena(rig.Arena, 120);
                }
                Assert.IsTrue(win.ConfirmButton.Disabled, "★只选了三张时「确认」仍应不可用（不误付）");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count, "少选期间同样不入堆叠");

                // ---- 点第四张 ⇒ 可确认 ----
                Assert.IsTrue(ClickFieldCardOutsideWindow(rig.Arena,
                        rig.Arena.CardUIForTest(fodder[3].UID), new Rect2(win.Position, win.Size)),
                    "应能点到第四张费用角色");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => win.ConfirmButton != null && !win.ConfirmButton.Disabled, 8000),
                    "★选满四张后「确认」应可用");
                win.ConfirmButton.EmitSignal(BaseButton.SignalName.Pressed);

                // ---- ② 提交 ⇒ 费用先付、再入堆叠 ----
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Entries.Count > stackBefore, 15000),
                    "★确认后应入堆叠");
                Assert.IsTrue(fodder.All(c => c.CurrentZone == Script.Enums.CardZone.Graveyard),
                    "★四张费用角色应已牺牲（进墓地），且在入栈之前完成");
                Assert.AreEqual(manaBefore - spell.PlayerTemplate.Cost, game.PlayerManager.GetAvailableMana(1),
                    "★按印刷费用 2 实扣（额外费用是牺牲，不是加钱）");

                // ---- ③ 双方让过 ⇒ 堆叠开始结算；结算期的检索窗才是本用例的第二个观测面 ----
                // 事务打出后进入响应窗口（`⏳ 出牌入堆叠，优先权归玩家1`），不答复就**永远不结算** ——
                // 这正是"检索窗等 20 秒都不出现"的第一个原因（不是检索没实现）。
                int passer = tm.PriorityPlayerId;
                Assert.IsTrue(passer is 1 or 2, $"前置：响应窗口里应有优先权（实际 {passer}）");
                tm.Pass(passer);
                PumpArena(rig.Arena, 200);
                tm.Pass(passer == 1 ? 2 : 1);
                PumpArena(rig.Arena, 400);

                // ---- ④ 结算期检索窗：待答期间事务仍"挂在堆叠区"，且**推进过退场时长后也不淡出** ----
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena) != null, 20000),
                    "★结算期应弹牌库检索窗（SelectDeckCard → CardPickWindow），不能是「点了没反应」");
                // 【口径】结算一开始 `StackManager.Entries` 就**弹出**了条目（`[Stack] 结算顶部`），
                // 但卡本体按 `EventToGraveyard` 留在堆叠展示区、`_resolveDeferred` 把收尾权交给续算链
                // ⇒ 玩家看到的"堆叠里还压着这张事务"体现为**快照 `Stack`**，不是服务端 `Entries`。
                // 断言必须落在客户端投影上，否则测的是内部实现而不是验收口径（首跑就红在这一条）。
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count,
                    "结算已开始 ⇒ 服务端 `Entries` 已弹出该条目（挂起靠续算链，不回填 Entries）");
                var clientView = (IMatchClientView)rig.Launcher.Seat1;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        clientView?.LastSnapshot?.Stack?.Any(e => e?.SourceUid == spell.UID) == true, 15000),
                    "★检索窗待答期间事务仍应显示在堆叠区（挂起＝不清栈；清栈后玩家看不到「这条还在算」）");

                // ★ 真的推进过退场时长再断言。`RefreshStackUI` 每帧会把"已不在快照里的条目"按
                //   `ArenaOl.StackRetireDuration` 淡出；这里推进约 8s 模拟时间（每轮 `_Process(0.05)`），
                //   远超 0.28s 退场时长 ⇒ 若还看得见且不透明，才证明"挂起≠开始退场"，而不是"淡出还没播完"。
                PumpArena(rig.Arena, 800);
                var live = LiveStackEntriesOf(rig.Arena, spell.UID);
                Assert.AreEqual(1, live.Count,
                    $"★推进约 8s（远大于退场时长 {ArenaOl.StackRetireDuration:0.00}s）后，堆叠里应仍有该事务的唯一条目");
                Assert.IsTrue(live[0].IsVisibleInTree() && live[0].Modulate.A > 0.95f,
                    "★挂起期间条目必须保持可见且不透明（不得开始退场淡出）");
                Assert.IsTrue(game.EffectEngine.HasPendingSettlement && tm.IsAtomicLocked,
                    "★检索窗待答期间结算应挂起、原子锁在（挂起期不得放行别的意图）");
                var session = game.EffectEngine.CurrentSettlement;
                Assert.IsTrue(session != null, "检索窗应由一个真实结算会话持有（收尾次数才有观测面）");
                Assert.AreEqual(Script.Enums.CardZone.Deck, outsider.CurrentZone, "检索确认之前角色还在牌库");

                var pick = FindWindow<CardPickWindow>(rig.Arena);
                // 卡面格：窗口内每张候选都是真 `CardUI`，按 UID 找到它再投递"玩家左键单击"。
                var targetUi = FindCardUIIn(pick, outsider.UID);
                Assert.IsTrue(targetUi != null, "检索窗应把【异界】角色列为候选（牌库顶那张）");
                var center = targetUi.GetGlobalRect().GetCenter();
                var click = new InputEventMouseButton
                {
                    Position = center, GlobalPosition = center,
                    ButtonIndex = MouseButton.Left, Pressed = true,
                };
                targetUi.EmitSignal(Control.SignalName.GuiInput, click);
                PumpArena(rig.Arena, 300);

                var confirm = ButtonsOf(pick).FirstOrDefault(b => b.Text == "确认" && !b.Disabled);
                Assert.IsTrue(confirm != null, "选中检索候选后「确认」应可用");
                confirm.EmitSignal(BaseButton.SignalName.Pressed);

                // ---- ⑤ 收尾：正面进场到 a1、事务进墓地、锁与视图各清理**一次** ----
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => !game.EffectEngine.HasPendingSettlement && !tm.IsAtomicLocked, 20000),
                    "★检索确认后整条链应结算完毕并释放结算锁");
                Assert.AreEqual(Script.Enums.CardZone.AreaZone, outsider.CurrentZone,
                    "★检索到的异界角色应真实进场");
                Assert.AreEqual(a1, outsider.ZoneDetailId,
                    "★进场地区＝打出时选的地区（a1），不是费用角色所在的 a0");
                Assert.IsFalse(outsider.IsCovert, "★正面进场（不是暗藏）");
                Assert.AreEqual(Script.Enums.CardZone.Graveyard, spell.CurrentZone, "事务结算完毕进墓地");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count, "结算完毕后堆叠应回到原状");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => LiveStackEntriesOf(rig.Arena, spell.UID).Count == 0, 15000),
                    "★收尾后堆叠区应清掉该事务的条目（视图只清理一次，不留残影）");
                Assert.IsTrue(FindWindow<CardPickWindow>(rig.Arena) is not { Visible: true }, "检索窗应已关闭");
                Assert.AreEqual(Script.Data.Effects.Contracts.SettlementState.Completed, session.State,
                    "结算会话应正常完成（不是异常中止）");
                Assert.AreEqual(1, session.TailRuns, "★收尾恰好一次（续算链重复收尾会加倍触发后续效果）");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1),
                    "★收尾后不得残留未答请求（回包只执行一次）");
                Assert.AreEqual(1, rng.Shuffles,
                    "★有命中：检索取到牌后**恰好洗一次**牌库（不洗＝牌序被探明；洗两次＝白洗且可能打乱展示顺序）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【WP03】WM085 的**零命中**分支：牌库里一张「角色·异界」都没有时，
        /// 卡文的「然后洗牌」**照样成立**（`ResolveSearch` 的口径：没找到也洗），但**不得下发检索窗**。
        ///
        /// 与命中用例配成一对，锁两件事：
        ///  · 无命中 ⇒ 不弹窗（旧实现若"无候选也开一个空窗"，玩家会看到一个点不了任何东西的窗）；
        ///  · 无命中 ⇒ 仍恰好洗一次牌（少洗＝牌序信息泄漏；多洗＝与命中用例口径不一致）。
        /// 收尾与命中用例同一套判据：事务进墓地、堆叠清空、不留未答请求、无残留窗口。
        ///
        /// 布景注意：**必须先把牌库里的「角色·异界」全部清出去**——开局牌库是随机洗切的，
        /// 留着就可能偶发"其实有命中"，那这条零命中用例会时绿时红。
        /// </summary>
        [Scenario("SCN-WM085-ZERO-HIT-SHUFFLES-ONCE", "WINDOW_CHAIN")]
        public void TestWM085_零命中时不下发检索窗且仍恰好洗一次()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切到 P1 视角");
                PumpArena(rig.Arena, 200);

                var game = rig.Host.Game;
                var tm = game.TurnManager;
                Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionFirst, 1, out string phaseErr),
                    $"应能推进到行动步骤：{phaseErr}");
                if (tm.PriorityPlayerId != 1)
                    Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionSecond, 1, out _),
                        "先手若是 P2，则推进到后手行动步骤（P1 持权）");
                Assert.AreEqual(1, tm.PriorityPlayerId, "前置：P1 持行动权");

                var areas = game.AreaManager.GetOrderedAreaUids();
                Assert.IsTrue(areas.Count >= 2, "至少两个地区（费用角色一处、目标地区另一处）");
                string a0 = areas[0];
                string a1 = areas[1];

                // ---- 四张费用角色（与命中用例同一组固定实卡：零领袖 / 零独有 / 零进场触发）----
                var fodder = new List<Script.Game.Entities.CardInstance>();
                foreach (var (pack, id) in new[]
                         {
                             ("JC", "JC084_jietouhunhun"),
                             ("JC", "JC125_wuzhiluren"),
                             ("XQ", "XQ052_wuzhilurennv"),
                             ("LC", "LC021_chenzhidebaobiao"),
                         })
                {
                    var seed = game.CardManager.CreateCardInstance(JzWmFixture.Load(pack, id), 1);
                    game.ZoneManager.MoveToHand(seed, 1);
                    var c = PlaceRealCharacter(rig, 1, a0, x => x.UID == seed.UID);
                    Assert.IsTrue(c != null && c.UID == seed.UID, $"布景：「{seed.PlayerTemplate?.CardName}」应能进场留场");
                    fodder.Add(c);
                }
                Assert.AreEqual(4, fodder.Select(c => c.UID).Distinct().Count(), "四张费用角色应是四个不同实例");

                // ---- 清空牌库里的「角色·异界」⇒ 检索必然零命中 ----
                int cleared = 0;
                foreach (var c in game.ZoneManager.GetZoneCards(Script.Enums.CardZone.Deck, 1).ToList())
                {
                    var t = c?.PlayerTemplate;
                    if (t == null) continue;
                    if ((t.CategoryFlag & Script.Enums.CardCategory.Character) == 0) continue;
                    if (!t.SubCategories.Contains("异界")) continue;
                    game.ZoneManager.MoveToGraveyard(c, 1);
                    cleared++;
                }
                Assert.IsTrue(cleared >= 0, "（计数仅用于诊断）");
                var rest = game.ZoneManager.GetZoneCards(Script.Enums.CardZone.Deck, 1)
                    .Count(c => c?.PlayerTemplate != null
                        && (c.PlayerTemplate.CategoryFlag & Script.Enums.CardCategory.Character) != 0
                        && c.PlayerTemplate.SubCategories.Contains("异界"));
                Assert.AreEqual(0, rest, $"前置：牌库里不得再有「角色·异界」（已清 {cleared} 张）");

                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM085_maoshidezhaohuan"), 1);
                game.ZoneManager.MoveToHand(spell, 1);
                game.PlayerManager.GrantTemporaryMana(1, 6);
                rig.Host.PushSnapshot();

                var rng = new CountingRandomSource(game.RandomSource);
                game.DeckManager.Initialize(game.CardManager, rng);
                int stackBefore = game.StackManager.Entries.Count;

                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => fodder.All(c => rig.Arena.CardUIForTest(c.UID) != null)
                              && rig.Arena.CardUIForTest(spell.UID) != null, 20000),
                    "四张费用角色与手牌 WM085 都应渲染出来");
                foreach (var c in fodder) PumpCardToTarget(rig.Arena.CardUIForTest(c.UID));
                Assert.IsTrue(DismissPendingTriggerOrder(rig), "布景的触发排序窗应能被答复");

                Assert.IsTrue(TryDragHandCardOnce(rig, spell.UID, a1),
                    "★按下手牌 WM085 应进入拖拽态");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<TargetSelectionWindow>(rig.Arena) is { Visible: true }, 20000),
                    "★打出前必须弹「额外费用：选择要牺牲的角色」多选窗");
                var feeWin = FindWindow<TargetSelectionWindow>(rig.Arena);
                foreach (var c in fodder)
                {
                    var ui = rig.Arena.CardUIForTest(c.UID);
                    Assert.IsTrue(ClickFieldCardOutsideWindow(rig.Arena, ui, new Rect2(feeWin.Position, feeWin.Size)),
                        $"应能点到费用角色「{c.PlayerTemplate?.CardName}」");
                    PumpArena(rig.Arena, 120);
                    feeWin = FindWindow<TargetSelectionWindow>(rig.Arena);
                }
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => feeWin?.ConfirmButton != null && !feeWin.ConfirmButton.Disabled, 8000),
                    "★选满四张后「确认」应可用");
                feeWin.ConfirmButton.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Entries.Count > stackBefore, 15000),
                    "确认后应入堆叠");
                Assert.IsTrue(fodder.All(c => c.CurrentZone == Script.Enums.CardZone.Graveyard),
                    "★四张费用角色应已牺牲（进墓地）");

                var seat1 = (IMatchClientView)rig.Launcher.Seat1;
                var seat2 = (IMatchClientView)rig.Launcher.Seat2;
                int searchRequests = 0;
                void RecordSearch(ChoiceRequest req)
                {
                    if (req.RequestKind == ChoiceRequest.Kind.SelectDeckCard) searchRequests++;
                }
                seat1.OnClientChoiceRequest += RecordSearch;
                seat2.OnClientChoiceRequest += RecordSearch;

                // 双方让过 ⇒ 结算
                int passer = tm.PriorityPlayerId;
                Assert.IsTrue(passer is 1 or 2, $"前置：响应窗口里应有优先权（实际 {passer}）");
                tm.Pass(passer); PumpArena(rig.Arena, 200);
                tm.Pass(passer == 1 ? 2 : 1); PumpArena(rig.Arena, 600);

                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => !game.EffectEngine.HasPendingSettlement && !tm.IsAtomicLocked, 20000),
                    "★零命中也要把整条链走完（不弹窗＝不能卡在等回包上）");
                Assert.IsTrue(FindWindow<CardPickWindow>(rig.Arena) is not { Visible: true },
                    "★零命中不得下发检索窗（空窗会让玩家以为卡住了）");
                seat1.OnClientChoiceRequest -= RecordSearch;
                seat2.OnClientChoiceRequest -= RecordSearch;
                Assert.AreEqual(0, searchRequests, "零命中不应下发检索协议请求");
                Assert.AreEqual(1, rng.Shuffles,
                    "★零命中仍**恰好洗一次**牌（卡文「然后洗牌」对『没找到』同样成立；不洗会泄漏牌序）");
                Assert.AreEqual(Script.Enums.CardZone.Graveyard, spell.CurrentZone, "事务结算完毕进墓地");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count, "结算完毕后堆叠应回到原状");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1) + rig.Host.Gateway.PendingCount(2), "★收尾后不得残留未答请求");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 洗牌计数器：包住真实随机源，只数 `Shuffle` 被调了几次（`Next` 原样转发，随机性不变）。
        /// `DeckManager.Initialize` 只写字段，所以中途换上它就能把"检索后洗了几次"变成可断言的数字。
        /// </summary>
        private sealed class CountingRandomSource : Script.Game.IRandomSource
        {
            private readonly Script.Game.IRandomSource _inner;
            public int Shuffles;

            public CountingRandomSource(Script.Game.IRandomSource inner) => _inner = inner;

            public int Next(int maxExclusive) => _inner.Next(maxExclusive);
            public int Next(int minInclusive, int maxExclusive) => _inner.Next(minInclusive, maxExclusive);

            public void Shuffle<T>(IList<T> list)
            {
                Shuffles++;
                _inner.Shuffle(list);
            }
        }

        /// <summary>当前竞技场里"确实可见"的堆叠条目（按源卡 UID 过滤）。
        ///
        /// 用途：验证**挂起期间不清栈**。`ArenaOl.RefreshStackUI` 会把"已不在快照 `Stack` 里的条目"
        /// 按 `ArenaOl.StackRetireDuration` 淡出，所以只断言"节点还在"会被淡出残影骗过 ——
        /// 调用方必须再断言 `Modulate.A > 0.95f`，才是"真的还在、且没开始退场"。</summary>
        private static List<StackEntryUI> LiveStackEntriesOf(ArenaOl arena, string sourceUid)
        {
            var list = new List<StackEntryUI>();
            if (arena == null || !GodotObject.IsInstanceValid(arena) || string.IsNullOrEmpty(sourceUid)) return list;
            foreach (var n in arena.FindChildren("*", "", true, false))
                if (n is StackEntryUI u && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion()
                    && u.Entry?.SourceCardUid == sourceUid && u.IsVisibleInTree())
                    list.Add(u);
            return list;
        }

        /// <summary>在某个窗里按 UID 找候选卡面（`CardPickWindow` 的卡面格是临时 `CardUI`，
        /// 不登记进 `ArenaOl` 的卡表，只能按窗口子树找）。</summary>
        private static CardUI FindCardUIIn(Node root, string uid)
        {
            if (root == null || !GodotObject.IsInstanceValid(root) || string.IsNullOrEmpty(uid)) return null;
            foreach (var n in root.FindChildren("*", "", true, false))
                if (n is CardUI ui && GodotObject.IsInstanceValid(ui) && ui.Instance?.UID == uid) return ui;
            return null;
        }

        // ==================== 用例⑤f：WM086 资产区双击打出（来源许可 + 结算期结附宿主） ====================

        /// <summary>
        /// 【WM086·D03 多窗口窗序 + SOURCE_ZONE_PLAY】「持续：若你操控超能力者，你可以从本方资产区中
        /// 打出隔空御物（支付费用、满足忠诚，结算后进墓地）／行动：将你墓地中的目标装备附属牌移回场上，
        /// 并结附于合法目标」。
        ///
        /// 这条例子的前身是一个**真缺口**（不是缺测试）：许可表只在服务端，投影里没有资产区通道，
        /// 客户端资产面板双击无条件先"横置取费"再对资产区卡硬 return（旧注释还写着"资产区卡的能力
        /// 一律不生效"，而 WM086 的 `Scope = AssetZone` 正是反例）⇒ 玩家想打出，结果是**卡被横置、
        /// 1 点费用进了池子、牌还在资产区**。
        ///
        /// 【2026-12-01 用户口径定稿】双击**不能替玩家猜**：这张牌同时满足"可直接打出"与"可横置产费"
        /// ⇒ 必须弹二选一窗；选「打出」时，未横置的先**自动横置产 1 点临时费用**，再进目标选择。
        ///
        /// 断言两个方向（同一张牌、同一个手势）：
        ///  · 有超能力者 ⇒ 双击弹二选一窗（两个选项都不置灰）→ 选「打出」→ 自动横置 +1 费用 →
        ///    选卡窗选墓地装备 → 确认后入栈 → 让过结算 → 弹结附宿主窗 → 选定后装备结附、事务进墓地；
        ///  · 超能力者离场 ⇒ 投影撤权，双击**直接退回横置取费**（不弹窗、卡被横置、堆叠不变）——
        ///    锁住既有取费手势，也锁住"只有一条路时不弹窗"。
        /// 【headless 限制】悬停开浮层面板不可注入（`GetGlobalMousePosition` 恒 0,0），
        /// 故用 `SimulatePileMemberActivatedForTest` 只绕过"悬停开面板"这一跳，其余全真实。
        /// </summary>
        [Scenario("SCN-WM086-ASSET-ZONE-GESTURE", "WINDOW_CHAIN")]
        public void TestWM086_资产区双击打出_从墓地选装备并结附宿主()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切到 P1 视角");
                PumpArena(rig.Arena, 200);

                var game = rig.Host.Game;
                var tm = game.TurnManager;
                Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionFirst, 1, out string phaseErr),
                    $"应能推进到行动步骤：{phaseErr}");
                if (tm.PriorityPlayerId != 1)
                    Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionSecond, 1, out _),
                        "先手若是 P2，则推进到后手行动步骤（P1 持权）");
                Assert.AreEqual(1, tm.PriorityPlayerId, "前置：P1 持行动权");

                var areas = game.AreaManager.GetOrderedAreaUids();
                string a0 = areas[0];

                // ---- 布景：两个本方角色（超能力者＝许可来源；另一个＝第二宿主，让结附窗真的弹出来）----
                // `ChooseAttachmentDestinationAsync` 只在 **宿主候选 > 1** 时才问（候选唯一直接取第一个），
                // 所以"结算期选择"这条验收必须有第二个合法宿主，否则测到的是自动结附。
                // ⚠ 默认卡组里不一定有【超能力者】角色 ⇒ 显式造一张真卡塞进手牌，再交给 `PlaceRealCharacter`
                //（它负责"进场瞬间规则牺牲"的答复；那条窗和选目标窗同类型，不答复会一直持原子锁）。
                var psychicSeed = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ018_renqiuyu"), 1);
                Assert.IsTrue((psychicSeed.PlayerTemplate.CategoryFlag & Script.Enums.CardCategory.Character) != 0,
                    "布景前提：超能力者种子必须是角色卡");
                game.ZoneManager.MoveToHand(psychicSeed, 1);
                var psychic = PlaceRealCharacter(rig, 1, a0, c => c.UID == psychicSeed.UID);
                Assert.IsTrue(psychic != null, "前置：应能把【超能力者】角色放进地区（许可来源）");
                var otherSeed = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM001_cuxinxuesheng"), 1);
                game.ZoneManager.MoveToHand(otherSeed, 1);
                var otherHost = PlaceRealCharacter(rig, 1, a0, c => c.UID == otherSeed.UID);
                Assert.IsTrue(otherHost != null, "前置：第二张本方角色（结附窗需要多个宿主）");

                // ---- 资产区：WM086 本体 + 一张补忠诚的【心灵】资产 ----
                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM086_gekongyuwu"), 1);
                game.ZoneManager.MoveToAsset(spell, 1);
                var otherAssets = new[] { "CQ018_renqiuyu", "CQ018_renqiuyu" }.Select(id =>
                {
                    var asset = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", id), 1);
                    game.ZoneManager.MoveToAsset(asset, 1);
                    return asset;
                }).ToArray();
                Assert.AreEqual(3, game.ZoneManager.GetZoneCards(Script.Enums.CardZone.AssetZone, 1).Count);
                Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1));

                // ---- 墓地：一张【装备】附属（打出的目标）----
                // ⚠ 必须挑**有 `TargetRules` 的**装备（CQ015 圆盾双剑：`TargetRule.Make(Character)`＝任意角色）。
                // BQ 包的装备（如 BQ022 合金指虎）没有效果脚本 ⇒ `TargetRules` 为空 ⇒ 结算时
                // `CollectOwnRuleHosts` 返回 0 个宿主，日志是「未声明 TargetRules → 视为无合法宿主」，
                // 装备不会结附（首跑就红在这条，不是结附逻辑坏）。
                var gear = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ015_yuantuabishuangjian"), 1);
                Assert.IsTrue((gear.PlayerTemplate.CategoryFlag & Script.Enums.CardCategory.Attachment) != 0,
                    "布景前提：墓地那张必须是附属");
                Assert.IsTrue(gear.PlayerTemplate.TargetRules != null && gear.PlayerTemplate.TargetRules.Count > 0,
                    "布景前提：装备必须声明结附目标规则（否则结算时无合法宿主、不会弹窗）");
                Assert.IsTrue(game.CardManager.IsLegalPlayTarget(gear, psychic)
                    && game.CardManager.IsLegalPlayTarget(gear, otherHost));
                game.ZoneManager.MoveToGraveyard(gear, 1);

                // 【布景收尾·必做】两次 `MoveToArea` 都是真实落点 ⇒ 带进场触发的角色会收集触发，
                // 服务端随即下发 `SelectTriggerOrder`（模态 + 持原子锁）。不答复它，后面上行 PlayCard 会被
                // 「正在结算其它操作」拒掉——实测首跑就红在这里，而不是资产区来源没被承认。
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        rig.Arena.CardUIForTest(psychic.UID) != null
                        && rig.Arena.CardUIForTest(otherHost.UID) != null, 20000),
                    "两张布景角色都应在客户端渲染");
                PumpCardToTarget(rig.Arena.CardUIForTest(psychic.UID));
                PumpCardToTarget(rig.Arena.CardUIForTest(otherHost.UID));
                Assert.IsTrue(DismissPendingTriggerOrder(rig), "布景的触发排序窗应能被答复（放弃剩余）");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<TargetSelectionWindow>(rig.Arena) is not { Visible: true }, 8000),
                    "布景清完不该还挂着选目标窗（规则牺牲窗与它同类型，会顶替后面的断言）");

                rig.Host.PushSnapshot();
                var clientView = (IMatchClientView)rig.Launcher.Seat1;
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => clientView?.LastSnapshot?.View?.AssetPlayUids?.Contains(spell.UID) == true, 15000),
                    "★投影必须承认资产区的隔空御物可打出（`AssetPlayUids`，判据来自服务端许可表）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AnyCardUIForTest(spell.UID) != null, 15000),
                    "资产区的卡应有 UI 节点（否则双击无处可发）");

                // ---- ① 双击资产区的卡 ⇒ 先弹「打出 / 横置产费」二选一窗（用户口径）----
                int stackBefore = game.StackManager.Entries.Count;
                int tempBefore = game.PlayerManager.GetTemporaryMana(1);
                rig.Arena.SimulatePileMemberActivatedForTest(spell.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<AssetGestureChoiceWindow>(rig.Arena) is { Visible: true }, 20000),
                    "★双击「可打出且未横置」的资产卡必须先问玩家：打出还是横置产费（不能替玩家猜）");
                var gesture = FindWindow<AssetGestureChoiceWindow>(rig.Arena);
                Assert.IsFalse(gesture.PlayDisabled, "「从资产区打出」此刻可行，不得置灰");
                Assert.IsFalse(gesture.TapDisabled, "「横置产费」此刻可行，不得置灰");
                Assert.IsFalse(spell.IsTapped, "★选之前不得有任何副作用（既没横置，也没打出）");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count, "未选之前不入栈");

                // ---- ①b 选「打出」⇒ 先自动横置产 1 点临时费用，再进选目标窗 ----
                var playBtn = ButtonsOf(gesture).FirstOrDefault(b => b.Text != null && b.Text.StartsWith("从资产区打出"));
                Assert.IsTrue(playBtn != null && !playBtn.Disabled, "二选一窗应有可用的「从资产区打出」按钮");
                playBtn.EmitSignal(BaseButton.SignalName.Pressed);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => spell.IsTapped, 15000),
                    "★选择打出后必须先自动横置 WM086（用户口径：打出前先产 1 点临时费用）");
                Assert.AreEqual(tempBefore + 1, game.PlayerManager.GetTemporaryMana(1),
                    "★自动横置必须真的产 1 点临时费用（WM086 的 3 费里这 1 点就来自它自己）");

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena) != null, 20000),
                    "★横置取费之后必须继续进入「选择目标」链路的卡面选卡窗（不是到账就结束）");

                var pick = FindWindow<CardPickWindow>(rig.Arena);
                var gearUi = FindCardUIIn(pick, gear.UID);
                Assert.IsTrue(gearUi != null, "★选卡窗的候选应是墓地那张装备附属（来自服务端 `PlayTargets`）");
                var center = gearUi.GetGlobalRect().GetCenter();
                gearUi.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton
                {
                    Position = center, GlobalPosition = center,
                    ButtonIndex = MouseButton.Left, Pressed = true,
                });
                PumpArena(rig.Arena, 300);
                var confirm = ButtonsOf(pick).FirstOrDefault(b => b.Text == "确认" && !b.Disabled);
                Assert.IsTrue(confirm != null, "选中墓地装备后「确认」应可用");
                confirm.EmitSignal(BaseButton.SignalName.Pressed);

                // ---- ② 上行打出 ⇒ 事务离开资产区、入栈（来源区不再计费）----
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Entries.Count > stackBefore, 20000),
                    "★确认后应上行 PlayCard 并入堆叠（资产区来源被服务端承认）");
                Assert.AreNotEqual(Script.Enums.CardZone.AssetZone, spell.CurrentZone,
                    "★打出后事务应离开资产区（`EventToGraveyard`：响应窗口期间在堆叠区）");
                Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1));
                Assert.IsTrue(otherAssets.All(c => c.IsTapped), "只剩两张其他资产，必须同本卡产的 1 费合计支付");

                // ---- ③ 双方让过 ⇒ 结算 ⇒ 弹结附宿主窗（结算期的选择）----
                int passer = tm.PriorityPlayerId;
                Assert.IsTrue(passer is 1 or 2, $"前置：响应窗口里应有优先权（实际 {passer}）");
                tm.Pass(passer);
                PumpArena(rig.Arena, 200);
                tm.Pass(passer == 1 ? 2 : 1);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        FindWindow<TargetSelectionWindow>(rig.Arena) is { Visible: true } w
                        && ((w.TitleLabel?.Text?.Contains("结附") ?? false)
                            || (w.HintLabel?.Text?.Contains("结附") ?? false)), 20000),
                    "★结算期应弹「为装备选择结附目标」窗（候选>1 时才问，这正是 D03 的结算期选择）");

                // ---- ④ 点宿主（优先点那个"非超能力者"的角色，避免和许可来源混淆）----
                var hostWin = FindWindow<TargetSelectionWindow>(rig.Arena);
                Assert.IsTrue(ClickFieldCardOutsideWindow(rig.Arena,
                        rig.Arena.CardUIForTest(otherHost.UID), new Rect2(hostWin.Position, hostWin.Size)),
                    "应在不被窗挡住的位置点到宿主角色");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => gear.IsAttached, 20000),
                    "★选定宿主后装备应真的结附（`IsAttached`）");
                Assert.IsTrue(gear.AttachedTo == otherHost,
                    $"★结附宿主＝玩家点的那张（实际 {gear.AttachedTo?.PlayerTemplate?.CardName ?? "无"}）");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => spell.CurrentZone == Script.Enums.CardZone.Graveyard, 15000),
                    "★事务结算完毕后进墓地（卡文「结算后将其置入墓地」）");

                // ---- ⑤ 反例：许可来源离场 ⇒ 投影撤权，双击退回横置取费 ----
                game.CardManager.MoveCardToGraveyard(psychic);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => clientView?.LastSnapshot?.View?.AssetPlayUids?.Contains(spell.UID) != true, 15000),
                    "★超能力者离场 ⇒ 投影立即撤权（资产区那张牌不再「可打出」）");

                // 换一张同样的隔空御物放回资产区（前一张已经结算进墓地）：撤权后它只应被横置取费。
                var spell2 = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM086_gekongyuwu"), 1);
                game.ZoneManager.MoveToAsset(spell2, 1);
                game.PlayerManager.GrantTemporaryMana(1, 8);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AnyCardUIForTest(spell2.UID) != null, 15000),
                    "第二张资产区卡应有 UI 节点");
                Assert.IsFalse(clientView?.LastSnapshot?.View?.AssetPlayUids?.Contains(spell2.UID) == true,
                    "前置：撤权后投影不得再承认它可打出");

                int stackAfter = game.StackManager.Entries.Count;
                rig.Arena.SimulatePileMemberActivatedForTest(spell2.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => spell2.IsTapped, 15000),
                    "★撤权后双击必须退回**横置取费**（既有手势不能被新分支吃掉）");
                Assert.IsNull(FindWindow<CardPickWindow>(rig.Arena), "撤权后不得再弹选卡窗");
                Assert.IsNull(FindWindow<AssetGestureChoiceWindow>(rig.Arena),
                    "只剩「横置产费」一条路时**不该弹二选一窗**（单选项窗＝纯噪音）");
                Assert.AreEqual(stackAfter, game.StackManager.Entries.Count, "撤权后双击不得上行打出");
                Assert.AreEqual(Script.Enums.CardZone.AssetZone, spell2.CurrentZone, "牌仍在资产区（只是横置了）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 用例⑤f2：WM086 只有一名合法宿主 ⇒ 直接结附，不弹窗 ====================

        /// <summary>
        /// 【NW06】WM086 结附宿主**唯一**时的反例：`ChooseAttachmentDestinationAsync` 只在候选 &gt; 1 时才问，
        /// 唯一候选直接取第一个。上面那条主用例验的是"多宿主 ⇒ 弹结算期选择窗"，这里锁住另一半，
        /// 否则把判据改成"永远弹窗"（或永远不弹）都不会被发现。
        ///
        /// 布景刻意只留**一个**通过 `IsLegalPlayTarget` 的宿主（超能力者本身），
        /// 并断言：结算后**没有**「结附」窗、装备直接结附到它、事务进墓地。
        /// </summary>
        [Scenario("SCN-WM086-SINGLE-HOST-AUTO-ATTACH", "WINDOW_CHAIN")]
        public void TestWM086_仅一名合法宿主时直接结附不弹窗()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切到 P1 视角");
                PumpArena(rig.Arena, 200);

                var game = rig.Host.Game;
                var tm = game.TurnManager;
                Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionFirst, 1, out string phaseErr),
                    $"应能推进到行动步骤：{phaseErr}");
                if (tm.PriorityPlayerId != 1)
                    Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionSecond, 1, out _),
                        "先手若是 P2，则推进到后手行动步骤（P1 持权）");
                Assert.AreEqual(1, tm.PriorityPlayerId, "前置：P1 持行动权");

                string a0 = game.AreaManager.GetOrderedAreaUids()[0];

                // 唯一角色＝超能力者（许可来源，同时是唯一合法宿主）
                var psychicSeed = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ018_renqiuyu"), 1);
                game.ZoneManager.MoveToHand(psychicSeed, 1);
                var psychic = PlaceRealCharacter(rig, 1, a0, c => c.UID == psychicSeed.UID);
                Assert.IsTrue(psychic != null, "前置：应能把【超能力者】放进地区");

                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM086_gekongyuwu"), 1);
                game.ZoneManager.MoveToAsset(spell, 1);
                for (int i = 0; i < 2; i++)
                    game.ZoneManager.MoveToAsset(
                        game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ018_renqiuyu"), 1), 1);

                var gear = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ015_yuantuabishuangjian"), 1);
                Assert.IsTrue(gear.PlayerTemplate.TargetRules != null && gear.PlayerTemplate.TargetRules.Count > 0,
                    "布景前提：装备必须声明结附目标规则");
                Assert.IsTrue(game.CardManager.IsLegalPlayTarget(gear, psychic), "布景前提：超能力者是合法宿主");
                game.ZoneManager.MoveToGraveyard(gear, 1);

                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(psychic.UID) != null, 20000),
                    "布景角色应在客户端渲染");
                PumpCardToTarget(rig.Arena.CardUIForTest(psychic.UID));
                Assert.IsTrue(DismissPendingTriggerOrder(rig), "布景的触发排序窗应能被答复");
                rig.Host.PushSnapshot();

                var clientView = (IMatchClientView)rig.Launcher.Seat1;
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => clientView?.LastSnapshot?.View?.AssetPlayUids?.Contains(spell.UID) == true, 15000),
                    "投影必须承认可打出");

                rig.Arena.SimulatePileMemberActivatedForTest(spell.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<AssetGestureChoiceWindow>(rig.Arena) is { Visible: true }, 20000),
                    "可打出且未横置 ⇒ 仍要先问打出还是横置产费");
                var gesture = FindWindow<AssetGestureChoiceWindow>(rig.Arena);
                var playBtn = ButtonsOf(gesture).FirstOrDefault(b => b.Text != null && b.Text.StartsWith("从资产区打出"));
                Assert.IsTrue(playBtn != null && !playBtn.Disabled, "「从资产区打出」应可用");
                playBtn.EmitSignal(BaseButton.SignalName.Pressed);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => spell.IsTapped, 15000), "选打出后先自动横置产 1 费");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena) != null, 20000),
                    "随后进墓地选卡窗");
                var pick = FindWindow<CardPickWindow>(rig.Arena);
                var gearUi = FindCardUIIn(pick, gear.UID);
                Assert.IsTrue(gearUi != null, "选卡窗候选应是墓地那张装备");
                var center = gearUi.GetGlobalRect().GetCenter();
                gearUi.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton
                {
                    Position = center, GlobalPosition = center,
                    ButtonIndex = MouseButton.Left, Pressed = true,
                });
                PumpArena(rig.Arena, 300);
                var confirm = ButtonsOf(pick).FirstOrDefault(b => b.Text == "确认" && !b.Disabled);
                Assert.IsTrue(confirm != null, "选中后「确认」应可用");
                confirm.EmitSignal(BaseButton.SignalName.Pressed);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Entries.Count > 0, 20000),
                    "确认后入堆叠");

                int passer = tm.PriorityPlayerId;
                tm.Pass(passer);
                PumpArena(rig.Arena, 200);
                tm.Pass(passer == 1 ? 2 : 1);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => gear.IsAttached, 20000),
                    "★唯一候选 ⇒ 直接结附（不需要玩家选）");
                Assert.AreEqual(psychic.UID, gear.AttachedTo?.UID, "★结附到唯一合法宿主");
                // 注意：窗对象是复用后隐藏的，`FindWindow` 拿到的可能是"存在但不可见"的那个
                // ⇒ 判据必须看 `Visible`（别处同类断言也这么写），否则会把已关闭的窗当成还开着。
                var hostWin = FindWindow<TargetSelectionWindow>(rig.Arena);
                Assert.IsFalse(hostWin is { Visible: true }
                               && ((hostWin.TitleLabel?.Text?.Contains("结附") ?? false)
                                   || (hostWin.HintLabel?.Text?.Contains("结附") ?? false)),
                    "★候选唯一时不得弹结附窗（弹了就是判据写反：多候选才需要问）");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => spell.CurrentZone == Script.Enums.CardZone.Graveyard, 15000),
                    "事务结算完毕后进墓地");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 用例⑤f3：WM086 资源不够 ⇒ 打出置灰、只剩横置取费 ====================

        /// <summary>
        /// 【WN05·WM086 反例·2026-12-02】「许可成立」≠「打得出」：资产区来源被承认之后，还要过**费用**与**忠诚**。
        /// 主用例验的是"三张资产、忠诚够 ⇒ 两条路都可选"；这里补两个反例（都在同一张牌、同一个手势上）：
        ///
        ///  · **总共只有两张资产**（自己＋一张【心灵】）⇒ 可用费用 2 &lt; 印刷 3 ⇒ 「从资产区打出」必须**置灰**；
        ///  · 把【心灵】那张换成**异域**（【神圣】）⇒ 忠诚 0 &lt; 1 ⇒ 同样置灰，原因换成忠诚不足。
        ///
        /// 为什么必须落到"置灰 + 带原因"而不是"点了被拒"：客户端
        /// `CheckPlayCardGate(..., fullAuthority: false)` **刻意不判忠诚/费用替代**（它拿不到替代许可，
        /// 判了会误拦），能不能打出与"为什么不能"全靠服务端投影 `View.AssetPlayBlockReasons`。
        /// 少了这条投影，玩家看到的就是一个能点、点下去才被拒的按钮 —— 正是 D03 要消灭的"点了没反应"。
        ///
        /// 两条反例另外都断言：`横置产费` 仍可用（唯一合法的路）、点下去只产费不入栈、
        /// 事务**不得**上行 `PlayCard`（堆叠数不变、牌留在资产区、不弹选卡窗）。
        /// </summary>
        [Scenario("SCN-WM086-ASSET-RESOURCE-SHORT", "WINDOW_CHAIN")]
        public void TestWM086_资产或忠诚不足时打出置灰只可横置取费()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切到 P1 视角");
                PumpArena(rig.Arena, 200);

                var game = rig.Host.Game;
                var tm = game.TurnManager;
                Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionFirst, 1, out string phaseErr),
                    $"应能推进到行动步骤：{phaseErr}");
                if (tm.PriorityPlayerId != 1)
                    Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionSecond, 1, out _),
                        "先手若是 P2，则推进到后手行动步骤（P1 持权）");
                Assert.AreEqual(1, tm.PriorityPlayerId, "前置：P1 持行动权");

                string a0 = game.AreaManager.GetOrderedAreaUids()[0];

                // ---- 布景：超能力者（许可来源）+ 资产区 WM086 + 一张【心灵】资产 + 墓地一张装备 ----
                // ⚠ 墓地那张装备是**必需的**：`CheckAssetPlayPreparation` 先枚举"卡目标"，没有合法目标时
                //    拒绝理由会是「没有合法目标」，反例就测不到费用/忠诚（首跑坑）。
                var psychicSeed = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ018_renqiuyu"), 1);
                game.ZoneManager.MoveToHand(psychicSeed, 1);
                var psychic = PlaceRealCharacter(rig, 1, a0, c => c.UID == psychicSeed.UID);
                Assert.IsTrue(psychic != null, "前置：应能把【超能力者】放进地区（许可来源）");

                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM086_gekongyuwu"), 1);
                game.ZoneManager.MoveToAsset(spell, 1);
                var mindAsset = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ018_renqiuyu"), 1);
                Assert.IsTrue(mindAsset.PlayerTemplate.MagicDomains.Contains(Script.Enums.MagicDomain.Mind),
                    "布景前提：补忠诚的资产必须带【心灵】领域");
                game.ZoneManager.MoveToAsset(mindAsset, 1);

                var gear = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ015_yuantuabishuangjian"), 1);
                Assert.IsTrue(gear.PlayerTemplate.TargetRules != null && gear.PlayerTemplate.TargetRules.Count > 0,
                    "布景前提：墓地那张装备必须声明结附目标规则（否则拒绝理由是「没有合法目标」）");
                game.ZoneManager.MoveToGraveyard(gear, 1);

                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(psychic.UID) != null, 20000),
                    "布景角色应在客户端渲染");
                PumpCardToTarget(rig.Arena.CardUIForTest(psychic.UID));
                Assert.IsTrue(DismissPendingTriggerOrder(rig), "布景的触发排序窗应能被答复");
                rig.Host.PushSnapshot();

                var clientView = (IMatchClientView)rig.Launcher.Seat1;
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => clientView?.LastSnapshot?.View?.AssetPlayUids?.Contains(spell.UID) == true, 15000),
                    "前置：许可**成立**（投影承认它可从资产区打出）——反例要考的是资源，不是许可");

                int stackBefore = game.StackManager.Entries.Count;
                Assert.AreEqual(2, game.ZoneManager.GetZoneCards(Script.Enums.CardZone.AssetZone, 1).Count,
                    "前置：总共只有两张资产");
                Assert.AreEqual(2, game.PlayerManager.GetAvailableMana(1),
                    "前置：可用费用＝两张未横置资产＝2（< 印刷费用 3）");
                Assert.AreEqual(0, game.PlayerManager.GetTemporaryMana(1), "前置：临时费用池为空");

                // ---- ① 反例一：两张资产 ⇒ 费用不足 ⇒ 打出置灰 ----
                Assert.IsFalse(tm.CheckAssetPlayPreparation(1, spell, out string shortfall),
                    "★两张资产不该通过资产打出预检（可用 2 < 印刷 3）");
                Assert.IsTrue((shortfall ?? "").Contains("费用"), $"★拒绝理由应是费用不足，实际：{shortfall}");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        clientView?.LastSnapshot?.View?.AssetPlayBlockReasons?.TryGetValue(spell.UID, out var r) == true
                        && !string.IsNullOrEmpty(r), 15000),
                    "★服务端必须把「为什么不能打出」投影给客户端（`AssetPlayBlockReasons`）");

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AnyCardUIForTest(spell.UID) != null, 15000),
                    "资产区的卡应有 UI 节点（否则双击无处可发）");
                rig.Arena.SimulatePileMemberActivatedForTest(spell.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<AssetGestureChoiceWindow>(rig.Arena) is { Visible: true }, 20000),
                    "★仍要看得到「打出 / 横置产费」二选一窗（让玩家看见原因，而不是双击毫无反应）");
                var win1 = FindWindow<AssetGestureChoiceWindow>(rig.Arena);
                Assert.IsTrue(win1.PlayDisabled, "★费用不足 ⇒ 「从资产区打出」必须置灰");
                Assert.IsFalse(win1.TapDisabled, "★「横置产费」仍应可用（这是此刻唯一合法的路）");
                var playBtn1 = ButtonsOf(win1).FirstOrDefault(b => b.Text != null && b.Text.StartsWith("从资产区打出"));
                Assert.IsTrue(playBtn1 != null && playBtn1.Disabled, "置灰的按钮不得可点");
                Assert.IsTrue((playBtn1.Text ?? "").Contains("费用"),
                    $"★置灰项文案要带上服务端给的原因（实际：{playBtn1.Text}）");
                Assert.IsFalse(spell.IsTapped, "选之前不得有任何副作用");

                var tapBtn1 = ButtonsOf(win1).FirstOrDefault(b => b.Text != null && b.Text.StartsWith("横置"));
                Assert.IsTrue(tapBtn1 != null && !tapBtn1.Disabled, "二选一窗应有可用的「横置」按钮");
                tapBtn1.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => spell.IsTapped, 15000),
                    "★点「横置产费」应真的横置这张资产");
                Assert.AreEqual(1, game.PlayerManager.GetTemporaryMana(1), "★横置产出 1 点临时费用");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count, "★置灰路线下不得上行 PlayCard（堆叠不变）");
                Assert.AreEqual(Script.Enums.CardZone.AssetZone, spell.CurrentZone, "牌仍在资产区");
                Assert.IsNull(FindWindow<CardPickWindow>(rig.Arena), "不得进入墓地选卡窗");

                // ---- ② 反例二：把【心灵】那张换成【神圣】⇒ 忠诚不足 ⇒ 打出同样置灰 ----
                // 换成异域资产后：可用费用＝临时 1 + 两张未横置 = 3（够），**忠诚**才是不满足的那一项
                // ⇒ 这条反例才真的隔离出"忠诚"这一维（否则又变成费用不足，两次测的是同一件事）。
                game.ZoneManager.MoveToGraveyard(mindAsset, 1);
                var divineAsset = game.CardManager.CreateCardInstance(JzWmFixture.Load("LC", "LC001_xibier"), 1);
                Assert.IsFalse(divineAsset.PlayerTemplate.MagicDomains.Contains(Script.Enums.MagicDomain.Mind),
                    "布景前提：第二张资产不得再提供【心灵】领域");
                game.ZoneManager.MoveToAsset(divineAsset, 1);
                var spell2 = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM086_gekongyuwu"), 1);
                game.ZoneManager.MoveToAsset(spell2, 1);
                rig.Host.PushSnapshot();

                Assert.AreEqual(3, game.PlayerManager.GetAvailableMana(1),
                    "前置：费用这一维已经够（临时 1 + 两张未横置），剩下的缺口只可能是忠诚");
                Assert.IsFalse(tm.CheckAssetPlayPreparation(1, spell2, out string loyaltyShortfall),
                    "★忠诚不足同样不该通过资产打出预检");
                Assert.IsTrue((loyaltyShortfall ?? "").Contains("忠诚"),
                    $"★拒绝理由应是忠诚不足，实际：{loyaltyShortfall}");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AnyCardUIForTest(spell2.UID) != null, 15000),
                    "第二张资产区卡应有 UI 节点");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        clientView?.LastSnapshot?.View?.AssetPlayBlockReasons?.TryGetValue(spell2.UID, out var r) == true
                        && (r ?? "").Contains("忠诚"), 15000),
                    "★投影里的拒绝理由应随资源变化更新为忠诚不足");

                int tempBefore = game.PlayerManager.GetTemporaryMana(1);
                rig.Arena.SimulatePileMemberActivatedForTest(spell2.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        FindWindow<AssetGestureChoiceWindow>(rig.Arena) is { Visible: true } w2 && w2.PlayDisabled, 20000),
                    "★忠诚不足时同样弹窗，但「从资产区打出」置灰");
                var win2 = FindWindow<AssetGestureChoiceWindow>(rig.Arena);
                var playBtn2 = ButtonsOf(win2).FirstOrDefault(b => b.Text != null && b.Text.StartsWith("从资产区打出"));
                Assert.IsTrue((playBtn2?.Text ?? "").Contains("忠诚"),
                    $"★置灰项文案要写明忠诚不足（实际：{playBtn2?.Text}）");
                var tapBtn2 = ButtonsOf(win2).FirstOrDefault(b => b.Text != null && b.Text.StartsWith("横置"));
                Assert.IsTrue(tapBtn2 != null && !tapBtn2.Disabled, "「横置产费」仍应可用");
                tapBtn2.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => spell2.IsTapped, 15000), "应真的横置第二张");
                Assert.AreEqual(tempBefore + 1, game.PlayerManager.GetTemporaryMana(1), "横置产出 1 点临时费用");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count,
                    "★两条反例都不得上行 PlayCard（堆叠始终为空）");
                Assert.AreEqual(Script.Enums.CardZone.AssetZone, spell2.CurrentZone, "牌仍在资产区（只是横置了）");
                Assert.IsNull(FindWindow<CardPickWindow>(rig.Arena), "仍然不得进入墓地选卡窗");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 用例⑤g：资产双选手势——选「横置产费」那一支 ====================
        /// <summary>
        /// 【WM086·2026-12-01 用户口径】双选手势的另一半：玩家在二选一窗里选**横置产费**时，
        /// 必须**只横置、不打出**——旧的"可打出优先"实现根本给不了这个选择，只想取费的玩家会被
        /// 硬推进打出流程（还得再取消一次）。
        ///
        /// 断言两条（同一张牌）：
        ///  · 选「横置产费」⇒ 临时费用 +1、卡横置、**不入栈、不开选卡窗**、牌仍在资产区；
        ///  · 已横置后再双击 ⇒ 只剩"打出"一条路，**不弹二选一窗**，直接进选目标窗
        ///    （单选项窗是纯噪音；这条同时证明"横置过的卡仍可打出"——横置不影响来源许可）。
        /// </summary>
        [Scenario("SCN-WM086-ASSET-TAP-BRANCH", "WINDOW_CHAIN")]
        public void TestWM086_资产双击二选一_选横置产费不打出()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切到 P1 视角");
                PumpArena(rig.Arena, 200);

                var game = rig.Host.Game;
                var tm = game.TurnManager;
                Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionFirst, 1, out string phaseErr),
                    $"应能推进到行动步骤：{phaseErr}");
                if (tm.PriorityPlayerId != 1)
                    Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionSecond, 1, out _),
                        "先手若是 P2，则推进到后手行动步骤（P1 持权）");
                Assert.AreEqual(1, tm.PriorityPlayerId, "前置：P1 持行动权");

                string a0 = game.AreaManager.GetOrderedAreaUids()[0];

                // ---- 布景：超能力者（许可来源）+ 资产区 WM086 + 墓地一张带 TargetRules 的装备 ----
                var psychicSeed = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ018_renqiuyu"), 1);
                game.ZoneManager.MoveToHand(psychicSeed, 1);
                var psychic = PlaceRealCharacter(rig, 1, a0, c => c.UID == psychicSeed.UID);
                Assert.IsTrue(psychic != null, "前置：应能放进【超能力者】角色（打出许可的来源）");

                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM086_gekongyuwu"), 1);
                game.ZoneManager.MoveToAsset(spell, 1);
                JzWmFixture.Asset(game, 1, Script.Enums.CardColor.Green, Script.Enums.MagicDomain.Mind);
                game.PlayerManager.GrantTemporaryMana(1, 8);

                var gear = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ015_yuantuabishuangjian"), 1);
                game.ZoneManager.MoveToGraveyard(gear, 1);

                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(psychic.UID) != null, 20000),
                    "布景角色应在客户端渲染");
                PumpCardToTarget(rig.Arena.CardUIForTest(psychic.UID));
                Assert.IsTrue(DismissPendingTriggerOrder(rig), "布景的触发排序窗应能被答复");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<TargetSelectionWindow>(rig.Arena) is not { Visible: true }, 8000),
                    "布景清完不该还挂着选目标窗（规则牺牲窗会顶替后面的断言）");

                rig.Host.PushSnapshot();
                var clientView = (IMatchClientView)rig.Launcher.Seat1;
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => clientView?.LastSnapshot?.View?.AssetPlayUids?.Contains(spell.UID) == true, 15000),
                    "★投影必须承认资产区的隔空御物可打出（否则测不到双选分支）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AnyCardUIForTest(spell.UID) != null, 15000),
                    "资产区的卡应有 UI 节点");

                // ---- ① 双击 ⇒ 二选一窗；选「横置产费」----
                int stackBefore = game.StackManager.Entries.Count;
                int tempBefore = game.PlayerManager.GetTemporaryMana(1);
                rig.Arena.SimulatePileMemberActivatedForTest(spell.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<AssetGestureChoiceWindow>(rig.Arena) is { Visible: true }, 20000),
                    "★两条路都成立时必须弹二选一窗");

                var gesture = FindWindow<AssetGestureChoiceWindow>(rig.Arena);
                var tapBtn = ButtonsOf(gesture).FirstOrDefault(b => b.Text != null && b.Text.StartsWith("横置"));
                Assert.IsTrue(tapBtn != null && !tapBtn.Disabled, "二选一窗应有可用的「横置产费」按钮");
                tapBtn.EmitSignal(BaseButton.SignalName.Pressed);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => spell.IsTapped, 15000),
                    "★选「横置产费」⇒ 卡应被横置");
                Assert.AreEqual(tempBefore + 1, game.PlayerManager.GetTemporaryMana(1),
                    "★选「横置产费」⇒ 临时费用应 +1");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count,
                    "★选「横置产费」**不得打出**（不上行 PlayCard、不入栈）");
                Assert.IsNull(FindWindow<CardPickWindow>(rig.Arena), "★选「横置产费」不得弹选目标窗");
                Assert.AreEqual(Script.Enums.CardZone.AssetZone, spell.CurrentZone, "牌仍在资产区");

                // ---- ② 已横置后双击 ⇒ 只剩「打出」一条路：不弹二选一窗，直接进选目标窗 ----
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 300);
                rig.Arena.SimulatePileMemberActivatedForTest(spell.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena) != null, 20000),
                    "★已横置 ⇒ 只能打出，双击应直接进入选目标窗");
                Assert.IsNull(FindWindow<AssetGestureChoiceWindow>(rig.Arena),
                    "★只剩一条路时不得再弹二选一窗（单选项窗＝纯噪音）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        [Scenario("SCN-WM086-ASSET-PREFLIGHT-RECHECK", "WINDOW_CHAIN")]
        public void TestWM086_资产选择窗打开后目标离墓不先横置()
        {
            var rig = StartRig();
            try
            {
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                PumpArena(rig.Arena, 200);
                var game = rig.Host.Game;
                var tm = game.TurnManager;
                Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionFirst, 1, out _));
                if (tm.PriorityPlayerId != 1)
                    Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionSecond, 1, out _));
                var psychic = JzWmFixture.Field(game, JzWmFixture.Load("CQ", "CQ018_renqiuyu"), 1);
                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM086_gekongyuwu"), 1);
                game.ZoneManager.MoveToAsset(spell, 1);
                JzWmFixture.Asset(game, 1, Script.Enums.CardColor.White, Script.Enums.MagicDomain.Mind);
                JzWmFixture.Asset(game, 1, Script.Enums.CardColor.White, Script.Enums.MagicDomain.Mind);
                var gear = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ015_yuantuabishuangjian"), 1);
                game.ZoneManager.MoveToGraveyard(gear, 1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AnyCardUIForTest(spell.UID) != null
                    && rig.Arena.CardUIForTest(psychic.UID) != null, 15000));
                Assert.IsTrue(DismissPendingTriggerOrder(rig));
                Assert.IsTrue(tm.CheckAssetPlayPreparation(1, spell, out var preparationError), preparationError);
                rig.Host.PushSnapshot();
                var client = (IMatchClientView)rig.Launcher.Seat1;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => client.LastSnapshot?.View?.AssetPlayUids.Contains(spell.UID) == true
                    && client.LastSnapshot.View.AssetPlayBlockReasons?.ContainsKey(spell.UID) != true, 15000));
                rig.Arena.SimulatePileMemberActivatedForTest(spell.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<AssetGestureChoiceWindow>(rig.Arena) is { Visible: true }, 15000));
                var window = FindWindow<AssetGestureChoiceWindow>(rig.Arena);
                Assert.IsFalse(window.PlayDisabled);
                game.ZoneManager.MoveToHand(gear, 1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => client.LastSnapshot?.Zones.Any(card => card.Uid == gear.UID
                    && card.Zone == Script.Enums.CardZone.Hand) == true
                    && client.LastSnapshot.View?.PlayTargets?.Any(record => record.SourceUid == spell.UID
                        && record.TargetUids.Contains(gear.UID)) != true, 15000), "目标离墓的新投影不能保留旧装备候选");
                int before = game.PlayerManager.GetTemporaryMana(1);
                ButtonsOf(window).First(b => b.Text.StartsWith("从资产区打出")).EmitSignal(BaseButton.SignalName.Pressed);
                PumpArena(rig.Arena, 700);
                Assert.IsFalse(spell.IsTapped, "目标消失后选择旧窗的打出按钮不得横置");
                Assert.AreEqual(before, game.PlayerManager.GetTemporaryMana(1));
                Assert.AreEqual(Script.Enums.CardZone.AssetZone, spell.CurrentZone);

                rig.Arena.SimulatePileMemberActivatedForTest(spell.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => FindWindow<AssetGestureChoiceWindow>(rig.Arena) is { Visible: true, PlayDisabled: true }, 15000),
                    "一开始没有合法装备时，应禁用打出选项，仍可主动选择取费");
                Assert.IsFalse(spell.IsTapped, "打开选择窗本身不得横置");
            }
            finally { rig.Dispose(); }
        }

        // ==================== 用例·WM086 旧窗失效（唯一宿主离场） ====================

        /// <summary>
        /// 【WP03】WM086「持续：若你操控**超能力者**，你可以从本方资产区中打出隔空御物」——
        /// **选择手势窗打开之后**唯一那个超能力者离场，玩家还按着那个旧窗点「打出」。
        ///
        /// 与既有 `SCN-WM086-ASSET-PREFLIGHT-RECHECK` 是**两个不同的失效源**，不能互相代替：
        ///  · 那条动的是「墓地里的**目标**装备」（目标没了 ⇒ 没有合法目标）；
        ///  · 这条动的是「许可**来源**超能力者」（宿主没了 ⇒ 这张牌根本不该再从资产区打）。
        /// 旧窗里按钮是"当时"算出来的，玩家完全可能先开窗、再在场外做别的事（对手效果让它离场）。
        /// 此刻若不重新预检，就会先白横一张卡（＋1 临时费），再收到一条服务端拒绝 —— 这就是本条要钉住的副作用。
        ///
        /// 断言：无横置、无新增临时费、牌仍在资产区、堆叠不变、没有开任何取目标窗、没有上行残留。
        /// </summary>
        [Scenario("SCN-WM086-STALE-WINDOW-HOST-LEFT", "WINDOW_CHAIN")]
        public void TestWM086_选择窗开着时唯一超能力者离场则旧窗打出无副作用()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切到 P1 视角");
                PumpArena(rig.Arena, 200);
                var game = rig.Host.Game;
                var tm = game.TurnManager;
                Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionFirst, 1, out string phaseErr),
                    $"应能推进到行动步骤：{phaseErr}");
                if (tm.PriorityPlayerId != 1)
                    Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionSecond, 1, out _),
                        "先手若是 P2，则推进到后手行动步骤（P1 持权）");
                Assert.AreEqual(1, tm.PriorityPlayerId, "前置：P1 持行动权");

                // ---- 布景：唯一超能力者（许可来源）+ 资产区 WM086 + 两张补忠诚的资产 + 墓地一张装备 ----
                var psychic = JzWmFixture.Field(game, JzWmFixture.Load("CQ", "CQ018_renqiuyu"), 1);
                Assert.IsTrue(psychic.PlayerTemplate.SubCategories.Contains("超能力者"),
                    "布景前提：许可来源必须是【超能力者】");
                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM086_gekongyuwu"), 1);
                game.ZoneManager.MoveToAsset(spell, 1);
                JzWmFixture.Asset(game, 1, Script.Enums.CardColor.White, Script.Enums.MagicDomain.Mind);
                JzWmFixture.Asset(game, 1, Script.Enums.CardColor.White, Script.Enums.MagicDomain.Mind);
                var gear = game.CardManager.CreateCardInstance(JzWmFixture.Load("CQ", "CQ015_yuantuabishuangjian"), 1);
                Assert.IsTrue(gear.PlayerTemplate.TargetRules != null && gear.PlayerTemplate.TargetRules.Count > 0,
                    "布景前提：墓地那张装备必须声明结附目标规则（否则拒绝理由是「没有合法目标」，与本条无关）");
                game.ZoneManager.MoveToGraveyard(gear, 1);

                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AnyCardUIForTest(spell.UID) != null
                    && rig.Arena.CardUIForTest(psychic.UID) != null, 15000),
                    "资产区那张与超能力者都应有 UI");
                Assert.IsTrue(DismissPendingTriggerOrder(rig), "布景的触发排序窗应能被答复");

                Assert.IsTrue(tm.CheckAssetPlayPreparation(1, spell, out var preparationError), preparationError);
                rig.Host.PushSnapshot();
                var client = (IMatchClientView)rig.Launcher.Seat1;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => client.LastSnapshot?.View?.AssetPlayUids?.Contains(spell.UID) == true
                    && client.LastSnapshot.View.AssetPlayBlockReasons?.ContainsKey(spell.UID) != true, 15000),
                    "前置：许可成立（投影承认可从资产区打出）");

                // ---- ① 打开二选一窗：此刻「打出」可用 ----
                rig.Arena.SimulatePileMemberActivatedForTest(spell.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<AssetGestureChoiceWindow>(rig.Arena) is { Visible: true }, 20000),
                    "资产区双击应弹「打出 / 横置产费」二选一窗");
                var window = FindWindow<AssetGestureChoiceWindow>(rig.Arena);
                Assert.IsFalse(window.PlayDisabled, "前置：打开时许可还在，打出项不得置灰");

                int stackBefore = game.StackManager.Entries.Count;
                int tempBefore = game.PlayerManager.GetTemporaryMana(1);
                int manaBefore = game.PlayerManager.GetAvailableMana(1);

                // ---- ② 窗还开着的时候，唯一超能力者离场（真实迁区 + 推快照 ⇒ 许可被撤）----
                game.ZoneManager.MoveToGraveyard(psychic, 1);
                Assert.AreEqual(Script.Enums.CardZone.Graveyard, psychic.CurrentZone, "前置：超能力者已真实离场");
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        client.LastSnapshot?.View?.AssetPlayUids?.Contains(spell.UID) != true
                        || client.LastSnapshot.View.AssetPlayBlockReasons?.ContainsKey(spell.UID) == true, 15000),
                    "★宿主离场后投影必须撤权（否则客户端一直以为还能打）");

                // ---- ③ 按旧窗的「打出」：必须什么都不做 ----
                ButtonsOf(window).First(b => (b.Text ?? "").StartsWith("从资产区打出"))
                    .EmitSignal(BaseButton.SignalName.Pressed);
                PumpArena(rig.Arena, 700);

                Assert.IsFalse(spell.IsTapped, "★宿主离场后旧窗打出不得横置这张卡（横了就是白送 1 点费用给对手看）");
                Assert.AreEqual(tempBefore, game.PlayerManager.GetTemporaryMana(1), "★不得新增临时费用");
                Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "★可用费用也不得变化");
                Assert.AreEqual(Script.Enums.CardZone.AssetZone, spell.CurrentZone, "★牌必须仍在资产区");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count, "★不得入堆叠");
                Assert.IsTrue(FindWindow<CardPickWindow>(rig.Arena) is not { Visible: true },
                    "★不得进入取目标流程（许可都没了，还让玩家选目标就是假入口）");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1), "★不得留下未答请求");
            }
            finally { rig.Dispose(); }
        }

        // ==================== 用例·WM051 手势候选与取消 ====================

        /// <summary>
        /// 【WP03】WM051-2「行动：将印刷费用小于或等于 X 的目标角色或附属封印在**其拥有者**的秘社上，
        /// X＝本方秘社上【隐秘】的数量＋1」——**客户端候选 + 反悔副作用**这一面。
        ///
        /// 上一轮（WN06）只调 `PlayCard(1, uid, targetCardUid: ...)`（服务端直传目标），所以有两块从没被走过：
        ///  ① 客户端拿到的**候选集合**对不对（`PlayTargets` 是客户端高亮/弹窗的唯一数据源；
        ///     候选错 ⇒ 玩家要么点不到合法目标，要么能点到一个必被拒的目标）；
        ///  ② 玩家在取目标这一步**反悔**之后，费用/手牌/堆叠是不是真的一点没动
        ///     （"半支付"这类缺陷只可能出现在真实手势链里，直传目标的写法根本碰不到）。
        ///
        /// 本条用**真拖拽**，分三拍：
        ///  ① 拖到**超上限那张角色**上（费用 4 ＞ X=3）：非法落点不得直接打出（不得上行带该目标的 PlayCard），
        ///     只能落到客户端取目标窗，窗里的候选必须是「费用 3 的角色 + 费用 2 的真附属」两张，
        ///     **不含**费用 4 那张（若误读对手 5 个【隐秘】⇒ X=6 ⇒ 它会混进来）；
        ///  ② 在窗里点「取消（不打出）」⇒ 逐项比对费用余额、手牌张数、堆叠条数三处全不变；
        ///  ③ 再拖到角色上直接打出 ⇒ 候选真的可点，结算后封印在**拥有者（玩家2）**秘社。
        /// </summary>
        [Scenario("SCN-WM004-FLICKER-BOTH-VIEWS")]
        public void TestWM004_真实闪烁经快照在两端呈现反面后复原()
        {
            var rig = StartRig();
            ArenaOl observer = null;
            try
            {
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM004_xiangweizhuanhuashi"));
                var area = source.ZoneDetailId;
                BtFixture.Action(game);
                game.PlayerManager.GrantTemporaryMana(1, 2);

                var scene = ResourceLoader.Load<PackedScene>("res://Scenes/Net/ArenaOl.tscn");
                observer = scene.Instantiate<ArenaOl>();
                rig.Arena.GetParent().AddChild(observer);
                observer.AttachMatchClient(rig.Launcher.Seat2, 2);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    observer._Process(0.05);
                    return rig.Arena.CardUIForTest(source.UID)?.VisualFaceUp == true
                        && observer.CardUIForTest(source.UID)?.VisualFaceUp == true;
                }, 15000), "开局权威正面到达双端");
                foreach (var ui in new[] { rig.Arena.CardUIForTest(source.UID), observer.CardUIForTest(source.UID) })
                {
                    PumpCardToTarget(ui);
                    Assert.IsFalse(ui.IsFlipping);
                }

                int flips = source.FaceFlipCount;
                Assert.IsTrue(game.PlayerActionService.ActivateAbility(source,
                    BtFixture.Effect(source, "WM004_2_QuickFlickerSelf"), null));
                JzWmFixture.Settle(game);
                Assert.AreEqual(flips + 2, source.FaceFlipCount);
                Assert.AreEqual(area, source.ZoneDetailId);
                Assert.IsFalse(source.IsCovert);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    observer._Process(0.05);
                    return rig.Arena.CardUIForTest(source.UID)?.IsFlipping == true
                        && observer.CardUIForTest(source.UID)?.IsFlipping == true;
                }, 15000), "两端实际启动翻面动画");

                foreach (var ui in new[] { rig.Arena.CardUIForTest(source.UID), observer.CardUIForTest(source.UID) })
                {
                    ui._Process(CardFlipAnim.Duration * 0.6f);
                    Assert.IsFalse(ui.VisualFaceUp, "第一段实际显示背面");
                    Assert.IsTrue(ui.IsFaceUp, "权威朝向仍为正面");
                    ui._Process(CardFlipAnim.Duration * 0.5f);
                    Assert.IsTrue(ui.IsFlipping);
                    ui._Process(CardFlipAnim.Duration * 0.6f);
                    Assert.IsTrue(ui.VisualFaceUp, "第二段回到正面");
                    ui._Process(CardFlipAnim.Duration * 0.5f);
                    Assert.IsFalse(ui.IsFlipping);
                }
            }
            finally
            {
                if (observer != null && GodotObject.IsInstanceValid(observer))
                {
                    observer.DetachLauncher();
                    observer.GetParent()?.RemoveChild(observer);
                    observer.Free();
                }
                rig.Dispose();
            }
        }

        [Scenario("SCN-WM051-CANDIDATE-GESTURE-AND-CANCEL", "WINDOW_CHAIN")]
        public void TestWM051_手势候选只含费用在限内且取消不扣费不入栈()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切到 P1 视角");
                PumpArena(rig.Arena, 200);

                var game = rig.Host.Game;
                var tm = game.TurnManager;
                Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionFirst, 1, out string phaseErr),
                    $"应能推进到行动步骤：{phaseErr}");
                if (tm.PriorityPlayerId != 1)
                    Assert.IsTrue(tm.JumpToPhase(global::TurnManager.TurnPhase.ActionSecond, 1, out _),
                        "先手若是 P2，则推进到后手行动步骤（P1 持权）");
                Assert.AreEqual(1, tm.PriorityPlayerId, "前置：P1 持行动权");

                var areas = game.AreaManager.GetOrderedAreaUids();
                Assert.IsTrue(areas.Count > 1, "至少两个地区（布景一处、无目标落点另一处）");
                string a0 = areas[0];
                string a1 = areas[1];

                // ---- 布景：**必须是真卡**（自造探针没有 `.tres`，客户端渲染不出 `CardUI`，
                //      而本条要验的正是"客户端候选/窗口"，探针装配在这里必然红在"卡没渲染"）----
                // 两张都挑「无效果脚本 ⇒ 无进场触发 / 无选择」的卡，布景零裁决：
                //  · BQ032 宴会司仪：印刷费用 3（＝X）⇒ 合法上限；
                //  · BH011 窥秘灵能者：印刷费用 4（＞X）⇒ 不得成为候选。
                var roleTmpl = JzWmFixture.Load("BQ", "BQ032_yanhuisiyi");
                Assert.AreEqual(3, roleTmpl.Cost, "布景前提：合法目标的印刷费用必须正好等于 X=3");
                var role = JzWmFixture.Field(game, roleTmpl, 2, 0);
                var overTmpl = JzWmFixture.Load("BH", "BH011_kuimilingnengzhe");
                Assert.AreEqual(4, overTmpl.Cost, "布景前提：超上限目标的印刷费用必须大于 X=3");
                var over = JzWmFixture.Field(game, overTmpl, 2, 0);
                var gear = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC020_yinbidefeidao"), 2);
                Assert.AreEqual(2, gear.PlayerTemplate.Cost, "布景前提：JC020 印刷费用 2（≤ X）");
                Assert.IsTrue(gear.PlayerTemplate.TargetRules != null && gear.PlayerTemplate.TargetRules.Count > 0,
                    "布景前提：JC020 必须声明结附目标规则（否则结附不上角色）");
                game.ZoneManager.AttachAndRegister(gear, role);
                Assert.AreEqual(Script.Enums.CardZone.AttachedZone, gear.CurrentZone, "前置：真附属已结附在角色上");

                // 本方【隐秘】2 ⇒ X＝3；对手 5 个（若误读对手 ⇒ X=6 ⇒ 费用 4 那张会混进候选）
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 1, CouncilMarks.Secret, 2);
                CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Secret, 5);
                JzWmFixture.Asset(game, 1, Script.Enums.CardColor.White);   // 忠诚【白】1
                game.PlayerManager.GrantTemporaryMana(1, 6);

                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("WM", "WM051_menghuanpaoying"), 1);
                game.ZoneManager.MoveToHand(spell, 1);
                rig.Host.PushSnapshot();

                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        rig.Arena.CardUIForTest(spell.UID) != null
                        && rig.Arena.CardUIForTest(role.UID) != null
                        && rig.Arena.CardUIForTest(over.UID) != null, 20000),
                    "手牌与场上两张角色都应渲染出来（否则拖拽/落点无处可发）");

                // ---- 投影：候选集合 = 角色 + 附属，不含超上限那张 ----
                var clientView = (IMatchClientView)rig.Launcher.Seat1;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => TargetsOf(clientView, spell.UID) != null, 15000),
                    "★服务端必须把 WM051 的可选目标投影给客户端（`PlayTargets`）");
                var targets = TargetsOf(clientView, spell.UID);
                Assert.IsTrue(targets.Contains(role.UID), $"★费用 3 ＝ X 的角色必须在候选里（实际：{string.Join(",", targets)}）");
                Assert.IsTrue(targets.Contains(gear.UID), $"★真附属也在候选里（卡文写「角色**或附属**」；实际：{string.Join(",", targets)}）");
                Assert.IsFalse(targets.Contains(over.UID),
                    "★费用 4 ＞ X=3 不得成为候选（只读本方秘社的【隐秘】）");

                int sentBefore = rig.Arena.PlayCardSentCountForTest;
                int stackBefore = game.StackManager.Entries.Count;
                int manaBefore = game.PlayerManager.GetAvailableMana(1);
                int tempBefore = game.PlayerManager.GetTemporaryMana(1);
                int handBefore = game.ZoneManager.GetZoneCards(Script.Enums.CardZone.Hand, 1).Count;

                // ---- ① 拖到**超上限角色**上：非法落点 ⇒ 不得上行带该目标的 PlayCard ----
                // ⚠ 落点坐标必须**先把手牌动画 pump 收敛再取**：`TryDragHandCardOnce` 内部会先
                // `PumpCardToTarget(handUi)`，手牌扇形一挪，场上卡的位置也跟着变 —— 拿旧坐标当落点
                // 会落在空白处（窗口照样弹，"非法目标"这一格就成了假通过）。
                var overUi = rig.Arena.CardUIForTest(over.UID);
                Assert.IsTrue(overUi != null, "前置：超上限角色应有卡面");
                PumpCardToTarget(rig.Arena.CardUIForTest(spell.UID));
                PumpArena(rig.Arena, 200);
                overUi = rig.Arena.CardUIForTest(over.UID);
                var overDrop = overUi.GetVisualGlobalRect().GetCenter();
                Assert.IsTrue(TryDragHandCardOnce(rig, spell.UID, a0, dropAt: overDrop, expectedFieldHit: over.UID),
                    "★按下手牌 WM051 应进入拖拽态（拖不动就没有后面的候选窗）");
                Assert.AreEqual(sentBefore, rig.Arena.PlayCardSentCountForTest,
                    "★落在非法目标上不得上行 PlayCard（否则服务端只能拒绝，玩家白跑一趟）");

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena) is { Visible: true }, 20000),
                    "★非法落点后必须弹取目标窗（客户端把合法候选摆给玩家），不能静默无反应");
                var picker = FindWindow<CardPickWindow>(rig.Arena);
                var offered = UidsIn(picker);
                Assert.IsTrue(offered.Contains(role.UID), $"★窗里必须有费用 3 的角色（实际：{string.Join(",", offered)}）");
                Assert.IsTrue(offered.Contains(gear.UID), $"★窗里必须有真附属（附属被折叠成角标，只能走网格窗；实际：{string.Join(",", offered)}）");
                Assert.IsFalse(offered.Contains(over.UID), "★窗里不得出现超上限那张");

                // ---- ② 反悔：点「取消（不打出）」⇒ 三处账都不许动 ----
                var cancelBtn = ButtonsOf(picker).FirstOrDefault(b => (b.Text ?? "").StartsWith("取消"));
                Assert.IsTrue(cancelBtn != null,
                    $"取目标窗必须给「取消（不打出）」出口（实际按钮：{string.Join(" | ", ButtonsOf(picker).Select(b => b.Text))}）");
                cancelBtn.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena) is not { Visible: true }, 15000),
                    "★取消后取目标窗应关闭");

                Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "★取消 ⇒ 不得扣费");
                Assert.AreEqual(tempBefore, game.PlayerManager.GetTemporaryMana(1), "★取消 ⇒ 临时费池也不得变化");
                Assert.AreEqual(handBefore, game.ZoneManager.GetZoneCards(Script.Enums.CardZone.Hand, 1).Count,
                    "★取消 ⇒ 手牌张数不变（事务不能被吞掉）");
                Assert.AreEqual(Script.Enums.CardZone.Hand, spell.CurrentZone, "★取消 ⇒ 事务仍在手上");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count, "★取消 ⇒ 不得入堆叠");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !tm.IsAtomicLocked, 15000),
                    "★取消后原子锁应释放（不放锁 ＝ 之后再也打不出任何牌）");
                Assert.AreEqual(sentBefore, rig.Arena.PlayCardSentCountForTest, "★取消 ⇒ 一次 PlayCard 都不该上行");
                Assert.AreEqual(Script.Enums.CardZone.AreaZone, over.CurrentZone, "超上限那张原样留在场上");

                // 再开窗并选附属，验证候选可操作及真实封印去向。
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(spell.UID) != null, 15000),
                    "取消后 WM051 应仍在手牌区（有 UI 才能再拖一次）");
                Assert.IsTrue(TryDragHandCardOnce(rig, spell.UID, a1),
                    "★取消后应能再拖一次（落在无目标地区 ⇒ 只会开取目标窗，不会直接打出）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<CardPickWindow>(rig.Arena) is { Visible: true }, 20000),
                    "★第二次也应正常开窗");
                var picker2 = FindWindow<CardPickWindow>(rig.Arena);
                var gearEntry = CardUiIn(picker2, gear.UID);
                Assert.IsTrue(gearEntry != null, "窗里应有附属的卡面控件");
                gearEntry.EmitSignal(Control.SignalName.GuiInput,
                    new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true });
                var confirmBtn = ButtonsOf(picker2).FirstOrDefault(b => b.Text == "确认");
                Assert.IsTrue(confirmBtn != null && !confirmBtn.Disabled,
                    "★选中附属后「确认」应可用（否则候选只是画着好看）");
                confirmBtn.EmitSignal(BaseButton.SignalName.Pressed);

                // 判据用**服务端真的收下这张牌**，而不是客户端那个"拖拽上行"计数器：
                // `PlayCardSentCountForTest` 只记拖拽那一条出口，窗内确认走的是另一条（都不算缺陷），
                // 拿它当"确认生效"的证据会把两条出口混为一谈。
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Entries.Count > stackBefore, 20000),
                    "★窗内确认后必须真的入堆叠（＝服务端收下了这次打出，目标就是窗里点的那张）");
                Assert.AreEqual(Script.Enums.CardZone.Stack, spell.CurrentZone,
                    "事务打出后本体离开手牌、进堆叠区（响应窗口期间留栈，结算后才送墓）");
                int passer = tm.PriorityPlayerId;
                Assert.IsTrue(passer is 1 or 2, $"前置：响应窗口里应有优先权（实际 {passer}）");
                tm.Pass(passer); PumpArena(rig.Arena, 200);
                tm.Pass(passer == 1 ? 2 : 1); PumpArena(rig.Arena, 700);

                Assert.AreEqual(Script.Enums.CardZone.SealedZone, gear.CurrentZone, "选中的附属被封印");
                Assert.AreEqual(Script.Enums.CardZone.AreaZone, role.CurrentZone, "宿主仍在场");
                var enemyCouncil = CouncilMarks.GetCouncil(game.ZoneManager, 2);
                Assert.IsTrue(ReferenceEquals(gear.SealedBy, enemyCouncil),
                    "★封印在**其拥有者**（玩家2）的秘社上，不是施放者那边");
                Assert.AreEqual(manaBefore - spell.PlayerTemplate.Cost, game.PlayerManager.GetAvailableMana(1),
                    "★真实打出才扣印刷费用 1");
            }
            finally { rig.Dispose(); }
        }

        /// <summary>投影里某张牌的合法打出目标（没有该源 ⇒ null）。</summary>
        private static List<string> TargetsOf(IMatchClientView view, string sourceUid)
            => view?.LastSnapshot?.View?.PlayTargets?.Find(x => x != null && x.SourceUid == sourceUid)?.TargetUids;

        /// <summary>某个窗里指定 UID 的卡面控件（卡面网格窗的候选就是这些 `CardUI`）。</summary>
        private static CardUI CardUiIn(Node root, string uid)
        {
            if (root == null || !GodotObject.IsInstanceValid(root)) return null;
            foreach (var n in root.FindChildren("*", "", true, false))
                if (n is CardUI ui && ui.Instance != null && ui.Instance.UID == uid) return ui;
            return null;
        }

        /// <summary>某个窗里渲染出来的卡实例 UID（卡面网格窗的候选就是这些 `CardUI`）。</summary>
        private static List<string> UidsIn(Node root)
        {
            var list = new List<string>();
            if (root == null || !GodotObject.IsInstanceValid(root)) return list;
            foreach (var n in root.FindChildren("*", "", true, false))
                if (n is CardUI ui && ui.Instance != null) list.Add(ui.Instance.UID);
            return list;
        }

        // ==================== 用例⑤b：墓地双击（投影资格） ====================

        /// <summary>
        /// 【GUI 注入·JZ052 墓地行动】JZ052 大维齐尔迈哈穆德「你可以从墓地中正面打出【死】领域的角色牌」。
        ///
        /// 这条例子的价值全在"**来源资格不在卡数据里**"：印刷标志 `PlayableFromGraveyard` 客户端看得见，
        /// 效果授予的许可只在服务端 `EffectEngine`。旧实现的面板判据只读印刷标志 ⇒ 玩家点了墓地里的
        /// 【死】角色**毫无反应**（用户报障）。现在面板判据读服务端投影 `GameViewSnap.GraveyardPlayUids`。
        ///
        /// 断言两个方向（同一张牌、同一个手势）：
        ///  · JZ052 在场 ⇒ 双击必须进入"墓地行动"选择窗（＝面板承认这是合法来源）；
        ///  · JZ052 离场、快照刷新后 ⇒ 双击不得再开窗，堆叠也不得变化（撤权即失效）。
        /// 【headless 限制】悬停开浮层面板不可注入（`GetGlobalMousePosition` 恒 0,0），
        /// 故用 `SimulatePileMemberActivatedForTest` 只绕过"悬停开面板"这一跳，其余全真实。
        /// </summary>
        [Scenario("SCN-JZ052-SOURCE-ZONE-GESTURE", "SOURCE_ZONE_PLAY")]
        public void TestGuiJZ052_墓地双击按投影资格进入选择窗()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                AdvanceToFirstTurn(rig);

                var tm0 = rig.Host.Game.TurnManager;
                Assert.IsTrue(tm0.JumpToPhase(global::TurnManager.TurnPhase.ActionFirst, 1, out string phaseErr),
                    $"应能把回合推进到行动步骤：{phaseErr}");
                if (tm0.PriorityPlayerId != 1)
                    Assert.IsTrue(tm0.JumpToPhase(global::TurnManager.TurnPhase.ActionSecond, 1, out _),
                        "先手若是 P2，则推进到后手行动步骤（P1 持权）");
                Assert.AreEqual(1, tm0.PriorityPlayerId, "前置：P1 持行动权");
                var actionStep = tm0.CurrentPhase;

                var game = rig.Host.Game;
                game.PlayerManager.GrantTemporaryMana(1, 20);
                // JZ049 的【黑色】忠诚 2（忠诚只按资产区颜色计数）
                JzWmFixture.Asset(game, 1, Script.Enums.CardColor.Black, Script.Enums.MagicDomain.Death);
                JzWmFixture.Asset(game, 1, Script.Enums.CardColor.Black, Script.Enums.MagicDomain.Death);

                var areaUid = game.AreaManager.GetOrderedAreaUids().FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "服务端应至少有一个地区");
                var vizier = game.CardManager.CreateCardInstance(
                    JzWmFixture.Load("JZ", "JZ052_daweiqiermaihamude"), 1);
                game.ZoneManager.MoveToArea(vizier, areaUid, 1);

                var death = game.CardManager.CreateCardInstance(
                    JzWmFixture.Load("JZ", "JZ049_panshanxingshi"), 1);
                game.ZoneManager.MoveToGraveyard(death, 1);

                rig.Host.PushSnapshot();
                var clientView = (IMatchClientView)rig.Launcher.Seat1;
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => clientView?.ClientTurnManager != null
                              && clientView.ClientTurnManager.CurrentPhase == actionStep,
                        15000),
                    "客户端投影应收到行动步骤（面板门禁读的是客户端投影）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AnyCardUIForTest(death.UID) != null, 15000),
                    "墓地卡应有 UI 节点（墓地桶登记）");
                var view = clientView?.LastSnapshot?.View;
                Assert.IsNotNull(view, "客户端应收到合法性投影");
                Assert.IsTrue(view.GraveyardPlayUids != null && view.GraveyardPlayUids.Contains(death.UID),
                    "★投影必须承认这张【死】角色可从我方墓地打出（JZ052 的许可）");

                int stackBefore = game.StackManager.Entries.Count;

                // ① 正例：双击 ⇒ 必须进入"墓地行动"选择窗（旧实现这里什么都不发生）
                rig.Arena.SimulatePileMemberActivatedForTest(death.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<OnlineActivationChoiceWindow>(rig.Arena) != null, 15000),
                    "★JZ052 在场时，墓地卡双击必须进入『墓地行动』选择窗（面板判据读投影，不是印刷标志）");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count,
                    "仅打开选择窗**不入栈**（要玩家确认落点后才提交）");
                Assert.AreEqual(Script.Enums.CardZone.Graveyard, death.CurrentZone, "未确认前牌仍留在墓地");

                // ② 反例：撤权（JZ052 离场）⇒ 投影撤权、双击不再开窗
                var win = FindWindow<OnlineActivationChoiceWindow>(rig.Arena);
                if (win != null) { win.Hide(); win.QueueFree(); }
                PumpArena(rig.Arena, 300);
                game.CardManager.MoveCardToGraveyard(vizier);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        clientView?.LastSnapshot?.View?.GraveyardPlayUids?.Contains(death.UID) != true, 15000),
                    "★许可来源离场 ⇒ 投影立即撤权");

                rig.Arena.SimulatePileMemberActivatedForTest(death.UID);
                PumpArena(rig.Arena, 800);
                Assert.IsTrue(FindWindow<OnlineActivationChoiceWindow>(rig.Arena) == null,
                    "★撤权后双击不得再开『墓地行动』选择窗");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count, "撤权后同样不入栈");
                Assert.AreEqual(Script.Enums.CardZone.Graveyard, death.CurrentZone, "牌仍留在墓地");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 用例⑥：拖拽出牌 ====================

        /// <summary>
        /// 【GUI 注入·拖拽出牌】手牌角色卡拖到己方争夺区松手 ⇒ 必须产生**明确结果**
        /// （打出进争夺区，或服务端明确拒绝并提示）——不得静默无反应。
        ///
        /// 【为什么这样断】"拖到场上没反应"正是用户手测报的典型 bug。本用例锁的契约是
        /// 「拖拽链路被触达且必有裁决」，而不是"一定打出成功"：真实打出还受费用/忠诚门槛
        /// （开局资产区为空 ⇒ 忠诚 0），那属于规则层，`PlayCard` 系列用例已覆盖。
        ///
        /// 使用视口鼠标事件模拟按下、拖动和松手，并检查原卡位置及子节点顺序。
        /// </summary>
        public void TestTaskArea_地区溢出可滚到最后且计分任务牌为横版()
        {
            using var rig = StartRig();
            AdvanceToFirstTurn(rig);
            var game = rig.Host.Game;
            const string uid = "BQ112_bingfenggulingqin";
            var template = JzWmFixture.Load("BQ", uid);
            var score = game.CardManager.CreateCardInstance(template, 1);
            game.ZoneManager.MoveToScore(score, 1);
            var last = game.CardManager.CreateCardInstance(template, 1);
            foreach (var task in new[] { game.CardManager.CreateCardInstance(template, 1),
                         game.CardManager.CreateCardInstance(template, 1), last })
            {
                task.CurrentZone = Script.Enums.CardZone.AreaZone;
                game.AreaManager.AppendTaskArea(task);
            }
            rig.Host.PushSnapshot();
            Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AreaSlotForTest(last.UID) != null, 8000));
            var rail = rig.Arena.GetNode<HScrollBar>("CenterArea/RegionScrollbar");
            var viewport = rig.Arena.GetNode<Control>("CenterArea/AreasContainer");
            var stack = rig.Arena.GetNode<Control>("StackPanel");
            var phase = rig.Arena.GetNode<Control>("ActionPanel");
            Assert.IsTrue(rail.Visible && rail.MaxValue > rail.Page);
            Assert.IsTrue(viewport.GetGlobalRect().Position.X >= stack.GetGlobalRect().End.X);
            Assert.IsTrue(viewport.GetGlobalRect().End.X <= phase.GetGlobalRect().Position.X);
            var lastView = rig.Arena.AreaSlotForTest(last.UID);
            var areaCard = lastView.GetAreaCardUI();
            Assert.IsFalse(viewport.GetGlobalRect().HasPoint(areaCard.GetGlobalRect().GetCenter()));
            rail.Value = rail.MaxValue - rail.Page;
            Assert.IsTrue(viewport.GetGlobalRect().HasPoint(areaCard.GetGlobalRect().GetCenter()));
            Assert.IsTrue(stack.ZIndex > lastView.ZIndex && phase.ZIndex > lastView.ZIndex);
            Assert.IsTrue(areaCard.Size.X > areaCard.Size.Y);

            Assert.IsTrue(rig.Arena.TryGetAnyCardUiRectForTest(score.UID, out var scoreRect));
            Assert.IsTrue(scoreRect.Size.X > scoreRect.Size.Y);
        }

        public sealed class HandControlsGuiTests : TestRunner
        {
            public void Test点选手牌_查看后打出_地区卡只提交一次() => VerifyClick(HandPlayMode.Click);
            public void Test双模式_轻点与拖动互斥() => VerifyClick(HandPlayMode.Both);

            public void Test对局设置_右上角入口与已有手牌即时切换()
            {
                using var rig = StartRig(mode: HandPlayMode.Click);
                var arena = rig.Arena;
                arena.SwitchViewSeat(1);
                AdvanceToFirstTurn(rig);
                BtFixture.Action(rig.Host.Game);
                var source = BtFixture.Hand(rig.Host.Game, "JC110_xianrendelvdi");
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(arena, () => arena.CardUIForTest(source.UID) != null, 10000));
                PumpArena(arena, 500);
                var ui = arena.CardUIForTest(source.UID);
                Assert.IsFalse(ui.CanDrag);
                var pm = arena.GetNode<Button>("PmPad/Strip");
                var history = arena.GetNode<Button>("MatchHistory/HistoryButton");
                var settings = arena.GetNode<Button>("SettingsButton");
                var asset = arena.GetNode<Control>("Player2Area/AssetContainer").GetGlobalRect();
                float end = 0;
                foreach (var button in new[] { pm, history, settings })
                {
                    var rect = button.GetGlobalRect();
                    Assert.IsTrue(button.IsVisibleInTree() && !button.Disabled, button.Text);
                    Assert.AreEqual(pm.GlobalPosition.Y, rect.Position.Y);
                    Assert.AreEqual(pm.Size.Y, rect.Size.Y);
                    Assert.IsTrue(rect.Position.X > end && !rect.Intersects(asset), $"{button.Text} {rect} / {asset}");
                    MoveMouseTo(arena, rect.GetCenter());
                    Assert.AreEqual(button, arena.GetViewport().GuiGetHoveredControl(), button.Text);
                    end = rect.End.X;
                }
                Assert.IsTrue(Mathf.Abs(end - arena.GetGlobalRect().End.X + MatchHistoryDrawer.EntryEdge) < 1);
                var bar = arena.GetNode<HBoxContainer>("Player1Area/PassActionBar");
                bar.Notification((int)Container.NotificationSortChildren);
                var bottom = new Control[] {
                    arena.GetNode<Button>("Player1Area/EstablishAssetButton"),
                    arena.GetNode<Button>("Player1Area/DeployCovertButton"),
                    bar.GetNode<Button>("PassButton"), bar.GetNode<PanelContainer>("AutoPassGroup"),
                    bar.GetNode<Button>("SmartPassButton")
                };
                for (int i = 1; i < bottom.Length; ++i)
                    Assert.IsTrue(Mathf.Abs(bottom[i].GetGlobalRect().Position.X -
                        bottom[i-1].GetGlobalRect().End.X - 8) < 1, "底栏各组间距应统一为8");
                foreach (string player in new[] { "Player1Area", "Player2Area" })
                {
                    var score = arena.GetNode<Control>(player + "/ScoreZone").GetGlobalRect();
                    foreach (string pile in new[] { "DeckZone", "GraveyardZone" })
                        Assert.IsFalse(score.Intersects(arena.GetNode<Control>(player + "/" + pile).GetGlobalRect()),
                            player + " 分数区不能与" + pile + "重叠");
                }
                GuiInputDriver.Click(arena, settings.GetGlobalRect().GetCenter());
                var dialog = arena.GetNodeOrNull<SettingsWindow>("SettingsWindow");
                Assert.IsTrue(dialog?.Visible == true, "点击设置打开与首页共用的窗口");
                var tabs = dialog.GetNode<TabBar>("Content/Tabs");
                tabs.CurrentTab = 2;
                var selector = dialog.GetNode<OptionButton>("Content/HandPlayMode");
                Assert.AreEqual((int)HandPlayMode.Click, selector.Selected);
                int before = arena.IntentSentCountForTest;
                foreach (var mode in new[] { HandPlayMode.Both, HandPlayMode.Click, HandPlayMode.Drag })
                {
                    rig.SetMode(mode); // 只修改设置的内存值，避免覆盖用户配置文件。
                    arena._Process(0);
                    Assert.AreEqual(mode != HandPlayMode.Click, ui.CanDrag);
                }
                dialog.YieldToMatch();
                Assert.IsFalse(dialog.Visible);
                GuiInputDriver.Click(arena, settings.GetGlobalRect().GetCenter());
                Assert.IsTrue(dialog.Visible);
                Assert.AreEqual((int)HandPlayMode.Drag, selector.Selected);
                Assert.AreEqual(before, arena.IntentSentCountForTest);
                dialog.YieldToMatch();
            }

            private static void VerifyClick(HandPlayMode selected)
            {
                using var rig = StartRig(mode: selected);
                var arena = rig.Arena;
                arena.SwitchViewSeat(1);
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                var tm = game.TurnManager;
                tm.JumpToPhase(TurnManager.TurnPhase.ActionFirst, 1, out _);
                if (tm.PriorityPlayerId != 1) tm.JumpToPhase(TurnManager.TurnPhase.ActionSecond, 1, out _);
                game.PlayerManager.GrantTemporaryMana(1, 20);
                var role = PickHandCharacter(rig);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(arena, () => arena.CardUIForTest(role.UID) != null &&
                    ((IMatchClientView)rig.Launcher.Seat1).ClientTurnManager?.CurrentPhase == tm.CurrentPhase, 15000));
                PumpArena(arena, 400);
                var ui = arena.CardUIForTest(role.UID);
                PumpCardToTarget(ui);
                Assert.AreEqual(selected == HandPlayMode.Both, ui.CanDrag);
                var vp = ui.GetViewport();
                void Tap(Vector2 pos)
                {
                    vp.PushInput(new InputEventMouseMotion { Position = pos, GlobalPosition = pos }, true);
                    foreach (bool pressed in new[] { true, false })
                        vp.PushInput(new InputEventMouseButton { Position = pos, GlobalPosition = pos,
                            ButtonIndex = MouseButton.Left, Pressed = pressed }, true);
                }
                int count = arena.PlayCardSentCountForTest;
                var origin = ui.GetVisualGlobalRect().GetCenter();
                vp.PushInput(new InputEventMouseMotion { Position = origin, GlobalPosition = origin }, true);
                vp.PushInput(new InputEventMouseButton { Position = origin, GlobalPosition = origin, ButtonIndex = MouseButton.Left, Pressed = true }, true);
                Assert.IsFalse(ui.IsDragging, "按下时还不能判定拖拽");
                var displaced = origin + new Vector2(24, 0);
                vp.PushInput(new InputEventMouseMotion { Position = displaced, GlobalPosition = displaced, ButtonMask = MouseButtonMask.Left }, true);
                Assert.AreEqual(selected == HandPlayMode.Both, ui.IsDragging);
                vp.PushInput(new InputEventMouseButton { Position = displaced, GlobalPosition = displaced, ButtonIndex = MouseButton.Left, Pressed = false }, true);
                Assert.AreEqual(count, arena.PlayCardSentCountForTest);
                if (selected == HandPlayMode.Both)
                {
                    var view = ((IMatchClientView)rig.Launcher.Seat1).LastSnapshot.View;
                    view.ActivatableUids.Add(role.UID);
                    view.ActivationAbilities.Add(new Script.Net.ActivationAbilitySnap
                        { SourceUid = role.UID, EffectId = "ui_test", Activatable = true });
                }
                Tap(ui.GetVisualGlobalRect().GetCenter());
                var preview = arena.GetNode<CardHoverPreview>("CardHoverPreview");
                Assert.AreEqual(role.UID, preview.Current?.UID, "点击只查看");
                Assert.IsTrue(preview.ClickPinned);
                var play = preview.GetNode<Button>("PlayFromHand");
                Assert.IsTrue(play.IsVisibleInTree(), "应出现打出按钮");
                var backdrop = preview.GetNode<Panel>("HandPreviewBackdrop").GetGlobalRect();
                var face = preview.GetFrameGlobalRect();
                var button = play.GetGlobalRect();
                if (selected == HandPlayMode.Both)
                {
                    var action = preview.GetNode<Button>("ActivateAbility").GetGlobalRect();
                    Assert.AreEqual(action.Position.Y, button.Position.Y);
                    Assert.IsTrue(action.Position.X > button.End.X && backdrop.Encloses(action));
                    button = button.Merge(action);
                }
                Assert.IsTrue(button.Position.Y >= face.End.Y && Mathf.Abs(button.GetCenter().X - face.GetCenter().X) < 1,
                    "打出按钮位于卡图正下方");
                Assert.IsTrue(backdrop.Encloses(face) && backdrop.Encloses(button) && vp.GetVisibleRect().Grow(1).Encloses(backdrop),
                    "黑底应同时包住卡图、按钮并留在视口内");
                Tap(play.GetGlobalRect().GetCenter());
                Assert.AreEqual(count, arena.PlayCardSentCountForTest);
                var area = game.AreaManager.GetOrderedAreaUids().First();
                var slot = arena.AreaSlotForTest(area);
                Assert.IsTrue(slot.IsTargetSelectable, "打出后可选地区");
                if (selected == HandPlayMode.Both)
                {
                    var window = arena.GetChildren().OfType<TargetSelectionWindow>().First(w => w.Visible);
                    window.OnCancelled.Invoke();
                    Assert.IsTrue(preview.ClickPinned && !slot.IsTargetSelectable);
                    Assert.AreEqual(count, arena.PlayCardSentCountForTest);
                    Tap(play.GetGlobalRect().GetCenter());
                }
                Tap(slot.GetAreaCardUI().GetVisualGlobalRect().GetCenter());
                Assert.AreEqual(count + 1, arena.PlayCardSentCountForTest, "点地区只提交一次");
            }
        }

        public void TestDragToPlay_手牌角色拖到地区卡面()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                AdvanceToFirstTurn(rig);

                // 【2026-11-24·门禁对齐】`CheckPlayCardGate`（2026-11-22 落地的**本地出牌前置门禁**）要求
                // A 档卡（角色/附属/事务）必须"在自己**持有行动权**的行动步骤"才能打出，否则第一步就弹提示、
                // **不上行 PlayCard**（实测日志两连红：`现在不是你的行动步骤（当前阶段：准备步骤）`、
                // `现在没有行动权（当前行动权在玩家2）`——本用例视角固定 P1，而先手玩家由开局随机决定）。
                // 本用例要验的是"拖拽 → 落点判定 → 上行 PlayCard"这条**输入链**，故先把回合推进到
                // "P1 的行动步骤"；走 PM 同款 `JumpToPhase`（中间步骤不结算）——装配手段，不是被测对象。
                var tm0 = rig.Host.Game.TurnManager;
                Assert.IsTrue(tm0.JumpToPhase(global::TurnManager.TurnPhase.ActionFirst, 1, out string phaseErr),
                    $"应能把回合推进到行动步骤（否则拖拽必被本地门禁拦下）：{phaseErr}");
                if (tm0.PriorityPlayerId != 1)   // 先手随机是 P2 时，P1 的行动步骤是 ActionSecond
                    Assert.IsTrue(tm0.JumpToPhase(global::TurnManager.TurnPhase.ActionSecond, 1, out string phaseErr2),
                        $"应能把回合推进到后手行动步骤（P1 持权）：{phaseErr2}");
                Assert.AreEqual(1, tm0.PriorityPlayerId, "本用例以 P1 视角操作，P1 必须持有行动权");
                var actionStep = tm0.CurrentPhase;

                rig.Host.PushSnapshot();
                var clientView = (IMatchClientView)rig.Launcher.Seat1;
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => clientView?.ClientTurnManager != null
                              && clientView.ClientTurnManager.CurrentPhase == actionStep,
                        15000),
                    "客户端投影应收到『行动步骤』（本地出牌门禁读的是客户端投影，不是服务端状态）");

                var game = rig.Host.Game;
                game.PlayerManager.GrantTemporaryMana(1, 20);   // 尽量满足费用门槛（忠诚仍由真实规则判）
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 300);

                var areaUid = game.AreaManager.GetOrderedAreaUids().FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "服务端应至少有一个地区");

                var handChar = PickHandCharacter(rig);
                Assert.IsTrue(handChar != null, "前置：开局手牌里应有角色卡（随机洗切 ⇒ 按类别挑，不取第一张）");
                string uid = handChar.UID;

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(uid) != null, 15000),
                    "手牌角色卡应有 UI");
                var ui = rig.Arena.CardUIForTest(uid);
                PumpCardToTarget(ui);
                Assert.IsTrue(ui.CanDrag, "手牌角色卡应可拖拽");

                var slot = rig.Arena.AreaSlotForTest(areaUid);
                Assert.IsTrue(slot != null, "地区应有槽位节点");
                var from = ui.GetVisualGlobalRect().GetCenter();
                var originalPosition = ui.GlobalPosition;
                int originalIndex = ui.GetIndex();
                var areaCard = slot.GetAreaCardUI();
                Assert.IsNotNull(areaCard, "地区应有真实卡面");
                var to = areaCard.GetVisualGlobalRect().GetCenter();
                Assert.IsFalse(slot.Player1Area.GetGlobalRect().HasPoint(to)
                    || slot.Player2Area.GetGlobalRect().HasPoint(to), "测试应命中卡面中央");

                // 起拖（真实按下事件 ⇒ CardUI._GuiInput → BeginDrag）
                var vp = ui.GetViewport();
                var hand = (Control)ui.GetParent();
                var handPoint = hand.GetGlobalRect().GetCenter();
                int sentBefore = rig.Arena.PlayCardSentCountForTest;
                vp.PushInput(new InputEventMouseMotion { Position = from, GlobalPosition = from }, true);
                vp.PushInput(new InputEventMouseButton
                {
                    Position = from, GlobalPosition = from, ButtonIndex = MouseButton.Left, Pressed = true,
                }, true);
                Assert.IsTrue(ui.IsDragging);
                vp.PushInput(new InputEventMouseButton
                {
                    Position = handPoint, GlobalPosition = handPoint, ButtonIndex = MouseButton.Left, Pressed = false,
                }, true);
                Assert.IsFalse(ui.IsDragging);
                Assert.AreEqual(sentBefore, rig.Arena.PlayCardSentCountForTest);
                Assert.AreEqual(originalIndex, ui.GetIndex(), "拖回手牌区不会重新排序");
                Assert.AreEqual(originalPosition, ui.GlobalPosition);

                vp.PushInput(new InputEventMouseMotion { Position = from, GlobalPosition = from }, true);
                vp.PushInput(new InputEventMouseButton
                {
                    Position = from, GlobalPosition = from, ButtonIndex = MouseButton.Left, Pressed = true,
                }, true);
                Assert.IsTrue(ui.IsDragging, "按下手牌角色卡后应进入拖拽态");

                vp.PushInput(new InputEventMouseMotion
                {
                    Position = to, GlobalPosition = to, ButtonMask = MouseButtonMask.Left,
                }, true);
                ui._Process(1d / 60d);
                var arrow = rig.Arena.GetNode<StackArrow>("ArrowLayer/HandTargetArrow");
                Assert.IsTrue(arrow.Visible, "指向地区卡时应显示箭头");
                Assert.AreEqual(originalPosition, ui.GlobalPosition, "指向目标时手牌保持原位");
                Assert.AreEqual(originalIndex, ui.GetIndex(), "指向目标时手牌保持原顺序");

                vp.PushInput(new InputEventMouseButton
                {
                    Position = to, GlobalPosition = to, ButtonIndex = MouseButton.Left, Pressed = false,
                }, true);
                Assert.IsFalse(ui.IsDragging, "松手后应结束拖拽态");
                Assert.IsFalse(arrow.Visible, "松手后应收起拖拽箭头");

                // 必有裁决：打出进争夺区，或服务端明确拒绝（提示窗）
                bool played = PumpUntilArena(rig.Arena,
                    () => game.ZoneManager.GetZoneCards(Script.Enums.CardZone.AreaZone, 1).Any(c => c?.UID == uid),
                    15000);
                bool rejected = FindWindow<OnlineNoticeWindow>(rig.Arena) != null;
                string zoneNow = handChar.CurrentZone.ToString();
                Godot.GD.Print($"[GUI 拖拽] played={played} rejected={rejected} 卡当前zone={zoneNow} "
                    + $"PlayCard上行={rig.Arena.PlayCardSentCountForTest} "
                    + $"卡={rig.Arena.LastPlayCardUidForTest} 地区={rig.Arena.LastPlayCardAreaUidForTest} "
                    + $"堆叠={game.StackManager.Entries.Count}");

                // 【硬判据·输入链路】松手后必须确实上行了 PlayCard，且参数是这张卡 + 目标地区。
                // 这条锁的是"拖拽 → 落点判定 → 上行"整条 GUI 输入链（本套件的职责）；
                // 服务端规则裁决（费用/忠诚/步骤）属规则层，由 PlayCard 系列用例覆盖。
                Assert.IsTrue(rig.Arena.PlayCardSentCountForTest > 0,
                    "拖到地区卡面松手后必须上行 PlayCard");
                Assert.AreEqual(uid, rig.Arena.LastPlayCardUidForTest,
                    "上行 PlayCard 的首参应是被拖的那张卡");
                Assert.AreEqual(areaUid, rig.Arena.LastPlayCardAreaUidForTest,
                    "上行 PlayCard 的目标地区应是松手落点所在地区");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 用例⑦：双击争夺区角色激活 ====================

        /// <summary>
        /// 【GUI 注入·双击激活】争夺区正面角色双击 ⇒ `CardUI._GuiInput` 双击分支 emit
        /// `AttachmentDoubleClicked` → `OnAttachmentDoubleClicked` ⇒ 必有明确结果
        /// （入堆叠 / 弹能力面板 / 服务端拒绝提示）。
        ///
        /// 用 JC010「青手费南迪尔」：`CharacterActivated` + `ActivateWindow="快速"` +
        /// `ActivateCondition="横置本角色"` + `Cost=0`，无需暗藏/水域，是最容易满足前置的激活卡。
        /// 断的是「双击这条链路能被触达并产生裁决」，而非"该能力此刻一定可发动"
        /// （`快速` 窗口是否在重置步骤开放由服务端权威判定，属规则层）。
        ///
        /// 【两半拆开】第一半用 `HoveredControl` 证明 GUI **命中**到该卡；第二半向该卡的 `GuiInput`
        /// 信号投递 `DoubleClick=true` 的事件（半注入）。为什么不直接 `PushInput`：headless 下
        /// 带双击标志的 Button 会被输入管线丢弃、两次点击的第二击也因鼠标位置恒 (0,0) 而命中失败
        /// （详见用例内注释）。生产判定只看 `mb.DoubleClick` 标志 ⇒ 投递这一个事件与真机进分支完全等价。
        /// </summary>
        public void TestDoubleClick_争夺区角色激活()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                AdvanceToFirstTurn(rig);
                PumpArena(rig.Arena, 200);

                var game = rig.Host.Game;
                var areaUid = game.AreaManager.GetOrderedAreaUids().FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "服务端应至少有一个地区");

                var tmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/JC/JC010_qingshoufeinandier.tres");
                Assert.IsNotNull(tmpl, "JC010 模板应可加载");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);

                var card = game.CardManager.CreateCardInstance(tmpl, 1);
                Assert.IsNotNull(card, "应能创建 JC010 实例");
                game.ZoneManager.MoveToArea(card, areaUid, 1);
                rig.Host.PushSnapshot();

                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => rig.Arena.CardUIForTest(card.UID)?.Instance?.CurrentZone == Script.Enums.CardZone.AreaZone, 15000),
                    "推快照后 JC010 应进入争夺区");
                var ui = rig.Arena.CardUIForTest(card.UID);
                PumpCardToTarget(ui);
                Assert.IsTrue(ui.IsFaceUp, "争夺区正面角色应显示正面（双击激活分支要求 !IsCovert）");

                // 必须先确认卡真的落在地区槽内：否则双击坐标还停在手牌位，打中的是别的控件
                // （用例③踩过：`CardUI` 已挂进地区容器，但换区动画未收敛时 GlobalPosition 仍是手牌位）。
                var slot = rig.Arena.AreaSlotForTest(areaUid);
                Assert.IsTrue(slot != null, "地区应有槽位节点");
                var center = ui.GetVisualGlobalRect().GetCenter();
                Assert.IsTrue(slot.GetGlobalRect().HasPoint(center),
                    $"卡中心 {center} 应落在地区槽位矩形内（否则双击打到别处，测出来的『没反应』是坐标问题）");

                int stackBefore = game.StackManager.Entries.Count;
                int pendingBefore = rig.Host.Gateway.PendingCount(1) + rig.Host.Gateway.PendingCount(2);
                int dblBefore = rig.Arena.AttachDoubleClickCountForTest;
                int intentBefore = rig.Arena.IntentSentCountForTest;

                // 【第一半·命中】GUI 命中必须落到这张卡（排除"坐标打偏/被遮挡"）
                var hovered = GuiInputDriver.HoveredControl(rig.Arena, center);
                Assert.IsTrue(ReferenceEquals(hovered, ui),
                    $"双击坐标必须命中目标卡（实际 hovered={(hovered as CardUI)?.Instance?.UID ?? hovered?.GetType().Name}，"
                    + $"目标={card.UID}）——否则测出来的『没反应』是坐标问题");

                // 双击激活：**半注入**——直接向该卡的 `GuiInput` 信号投递"真机双击时生产代码看到的那一个事件"。
                //
                // 为什么不能走 `Viewport.PushInput`（2026-11-03 实测）：headless 的 `DisplayServer` 是 dummy，
                // 带 `DoubleClick=true` 的 Button 事件会被输入管线**直接丢弃**（实测：目标卡只收到 Motion；
                // 发"两次完整点击"时第二击也到不了，因为第二次按下按恒 (0,0) 的鼠标位置重新命中失败）。
                // 而生产判定只看 `mb.DoubleClick` 标志、不看点击次数 ⇒ 投递这一个事件与真机进分支时**完全等价**。
                // GUI 命中本身已由上面 `HoveredControl(center) == ui` 单独证明，绕过的只有"分发"这一跳。
                var dblEvt = new InputEventMouseButton
                {
                    Position = center, GlobalPosition = center,
                    ButtonIndex = MouseButton.Left, Pressed = true, DoubleClick = true,
                };
                ui.EmitSignal(Control.SignalName.GuiInput, dblEvt);
                PumpArena(rig.Arena, 500);

                bool stacked = game.StackManager.Entries.Count > stackBefore;
                // 面板包含激活能力选择窗：能力此刻不可发动（`ActivateWindow`/代价/目标由服务端权威判定）时，
                // 生产按 JC053 口径**开面板置灰展示**而不是静默忽略 ⇒ `ActivationChoiceWindow` 出现即正确行为。
                bool panel = FindWindow<CardPickWindow>(rig.Arena) != null
                             || FindWindow<ChoicePromptPanel>(rig.Arena) != null
                             || FindWindow<OnlineActivationChoiceWindow>(rig.Arena) != null;
                bool rejected = FindWindow<OnlineNoticeWindow>(rig.Arena) != null;
                int pendingAfter = rig.Host.Gateway.PendingCount(1) + rig.Host.Gateway.PendingCount(2);
                Godot.GD.Print($"[GUI 双击激活] stacked={stacked} panel={panel} rejected={rejected} "
                    + $"pending={pendingBefore}→{pendingAfter} 堆叠={stackBefore}→{game.StackManager.Entries.Count} "
                    + $"双击计数={dblBefore}→{rig.Arena.AttachDoubleClickCountForTest} "
                    + $"上行={intentBefore}→{rig.Arena.IntentSentCountForTest}({rig.Arena.LastIntentKindForTest})");

                // 【硬判据·输入链路】双击必须真的把事件送进 `CardUI._GuiInput` 的激活分支
                // （emit `AttachmentDoubleClicked` → `OnAttachmentDoubleClicked` 被调用）。
                // 这是本套件的职责：证明"双击争夺区角色"这条 GUI 链路能被真实输入触达。
                Assert.IsTrue(rig.Arena.AttachDoubleClickCountForTest > dblBefore,
                    "双击争夺区正面角色后 `OnAttachmentDoubleClicked` 必须被调用"
                    + "（未调用＝`CardUI._GuiInput` 的激活分支没进去，正是『双击没反应』的输入层断链）");

                // 【软判据·服务端裁决】有结果则记录（入堆叠 / 面板 / 拒绝 / 挂起决策）。
                // 不断言"一定有"，因为该能力此刻是否可发动由服务端 `ActivateWindow`/代价/目标权威判定。
                Assert.IsTrue(stacked || panel || rejected || pendingAfter > pendingBefore
                              || rig.Arena.IntentSentCountForTest > intentBefore,
                    "双击链路被触达后应至少有一条后续动作（入堆叠 / 面板 / 拒绝 / 挂起 / 上行意图）"
                    + "——若此处红，说明 `OnAttachmentDoubleClicked` 进来了但所有分支都静默返回，值得排查");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        [Scenario("SCN-JZ-AREA-ATTACHMENT-PAID-REVEAL-UI")]
        public void TestGuiJZ072_双击地区暗藏附属后发起付费现身()
            => RevealAreaAttachment("JZ072_daoheshenshetongzi");

        public void TestGuiJZ073_双击地区暗藏附属后发起付费现身()
            => RevealAreaAttachment("JZ073_daozushen");

        private void RevealAreaAttachment(string id)
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                string area = game.AreaManager.GetOrderedAreaUids().First();
                var template = JzWmFixture.Load("JZ", id);
                if (id == "JZ073_daozushen")
                    game.AreaManager.AddPowerMark(area, 1, 2); // 正面防御按本方势力计算
                var card = game.CardManager.CreateCardInstance(template, 1);
                game.ZoneManager.AttachAndRegister(card, null, area);
                card.SetCovert(true);
                foreach (var requirement in template.ColorLoyaltyRequirements)
                    for (int i = 0; i < requirement.Amount; i++)
                        JzWmFixture.Asset(game, 1, requirement.Color);
                game.PlayerManager.GrantTemporaryMana(1, 10);
                BtFixture.Action(game);
                rig.Host.PushSnapshot();

                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    rig.Arena.CardUIForTest(card.UID)?.Instance?.IsCovert == true, 10000));
                var ui = rig.Arena.CardUIForTest(card.UID);
                PumpCardToTarget(ui);
                var center = ui.GetVisualGlobalRect().GetCenter();
                Assert.IsTrue(ReferenceEquals(GuiInputDriver.HoveredControl(rig.Arena, center), ui), "卡背应能被点到");
                using var doubleClick = new InputEventMouseButton
                {
                    Position = center, GlobalPosition = center,
                    ButtonIndex = MouseButton.Left, Pressed = true, DoubleClick = true,
                };
                ui.EmitSignal(Control.SignalName.GuiInput, doubleClick);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    card.CurrentZone == Script.Enums.CardZone.Stack, 10000), "客户端双击应经服务端进入堆叠");
            }
            finally
            {
                rig?.Dispose();
            }
        }
        /// <summary>
        /// 【2026-11-03 回归锁·"JC024 双击还是无法激活"的真根因】        ///
        /// 地区槽位矩形（480×540）把站在其中的卡**整个包住**，而 `ArenaOl._Input` 里"双击地区"
        /// 分支排在卡牌之前 ⇒ 双击任何争夺区角色都被判成"双击地区"并 `AcceptEvent()` **吞掉事件**，
        /// `CardUI._GuiInput` 永远收不到双击 —— 拖拽侧怎么修都没用（这正是上一轮的漏点）。
        /// 本用例锁四件事：
        ///  ① 命中**卡**的双击不判地区（放行给卡 UI）；
        ///  ② 没压到卡、只落在地区上的双击**仍判地区**（地区行动能力不许被本次修复弄坏）；
        ///  ③ 真过一遍 `ArenaOl._Input`：不产生地区行动意图，且随后卡 UI 仍能收到双击；
        ///  ④ **拖拽不失效**：需选目标的能力仍解析为"可拖拽"，无目标能力（JC024）仍为"不可拖拽"。
        /// </summary>
        public void TestDoubleClick_卡优先于地区且拖拽不失效()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                AdvanceToFirstTurn(rig);
                PumpArena(rig.Arena, 200);

                var game = rig.Host.Game;
                var areaUid = game.AreaManager.GetOrderedAreaUids().FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "服务端应至少有一个地区");

                var tmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/JC/JC010_qingshoufeinandier.tres");
                Assert.IsNotNull(tmpl, "JC010 模板应可加载");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);
                var card = game.CardManager.CreateCardInstance(tmpl, 1);
                game.ZoneManager.MoveToArea(card, areaUid, 1);
                rig.Host.PushSnapshot();

                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => rig.Arena.CardUIForTest(card.UID)?.Instance?.CurrentZone == Script.Enums.CardZone.AreaZone, 15000),
                    "推快照后 JC010 应进入争夺区");
                var ui = rig.Arena.CardUIForTest(card.UID);
                PumpCardToTarget(ui);
                var slot = rig.Arena.AreaSlotForTest(areaUid);
                Assert.IsTrue(slot != null, "地区应有槽位节点");

                var center = ui.GetVisualGlobalRect().GetCenter();
                var slotRect = slot.GetGlobalRect();
                // 前提：卡中心**确实**落在地区槽位矩形内 —— 否则"旧实现会误判成双击地区"这个断言前提不成立，
                // 测出来的绿是坐标问题。
                Assert.IsTrue(slotRect.HasPoint(center),
                    $"卡中心 {center} 应落在地区槽位矩形内（槽位 {slotRect}）——旧实现正是在这一步吞掉双击");

                // ① 命中卡 ⇒ 不判地区
                Assert.IsTrue(rig.Arena.HasFieldCardAtForTest(center), "卡中心应命中场上卡（命中口径）");
                Assert.IsFalse(rig.Arena.ShouldDoubleClickTargetAreaForTest(center),
                    "双击落在争夺区角色上**不得**被判成『双击地区』（否则事件被吞，卡 UI 收不到双击）");

                // ② 槽位里没压到卡的空位 ⇒ 仍判地区（地区行动能力可双击发动）
                Vector2 empty = default;
                bool foundEmpty = false;
                for (float dx = 12; dx < slotRect.Size.X && !foundEmpty; dx += 24)
                    for (float dy = 12; dy < slotRect.Size.Y && !foundEmpty; dy += 24)
                    {
                        var p = slotRect.Position + new Vector2(dx, dy);
                        if (rig.Arena.HasFieldCardAtForTest(p)) continue;
                        empty = p; foundEmpty = true;
                    }
                Assert.IsTrue(foundEmpty, "地区槽位内应存在『没压到卡』的空位（否则无法验证地区双击仍可用）");
                Assert.IsTrue(rig.Arena.ShouldDoubleClickTargetAreaForTest(empty),
                    "空位双击应仍判为『双击地区』——地区行动能力不许因本次修复失效");

                // ③ 真过一遍 `_Input`：双击卡不得产生地区行动意图，随后卡 UI 仍能收到双击
                int intentBefore = rig.Arena.IntentSentCountForTest;
                var dblEvt = new InputEventMouseButton
                {
                    Position = center, GlobalPosition = center,
                    ButtonIndex = MouseButton.Left, Pressed = true, DoubleClick = true,
                };
                rig.Arena._Input(dblEvt);
                PumpArena(rig.Arena, 200);
                Assert.AreEqual(intentBefore, rig.Arena.IntentSentCountForTest,
                    "双击卡不得被当成『双击地区』向上行发地区行动意图");

                int dblBefore = rig.Arena.AttachDoubleClickCountForTest;
                ui.EmitSignal(Control.SignalName.GuiInput, dblEvt);
                PumpArena(rig.Arena, 400);
                Assert.IsTrue(rig.Arena.AttachDoubleClickCountForTest > dblBefore,
                    "`_Input` 放行后，卡 UI 必须仍能收到双击并触达 `OnAttachmentDoubleClicked`");

                // ④ 拖拽不许失效：需选目标的能力仍解析为"可拖拽"；无目标能力（JC024）仍为"不可拖拽"
                Assert.IsNotNull(ActivateEligibility.ResolveProjectedDragAbility(card, null),
                    "『消灭目标已横置的角色』这类**需选卡目标**的能力必须仍判为可拖拽（拖拽通道不许被修坏）");

                var tmpl024 = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/JC/JC024_SPTdongshiju.tres");
                Assert.IsNotNull(tmpl024, "JC024 模板应可加载");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl024);
                var c024 = game.CardManager.CreateCardInstance(tmpl024, 1);
                Assert.IsNull(ActivateEligibility.ResolveProjectedDragAbility(c024, null),
                    "JC024『将自身潜伏』无目标 ⇒ 不得走拖拽（走双击）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【2026-11-04 回归锁·JC019 结附宿主后"效果需要目标"】
        ///
        /// 用户实测三条：
        ///  ① JC019 结附于 JC024 后，双击命中处几乎必然被**附属卡 UI** 收走 ⇒ 附属自身没有可发动能力
        ///     ⇒ 旧实现判"无可激活能力"静默忽略，读作"JC024 的效果完全用不了"；
        ///  ② 从效果列表里选 JC019 那条 ⇒ 直接提示"效果需要目标"并被拒——因为列表项走的是
        ///     `SendActivation`（`targetUid` 为空），而服务端对"需选卡目标"的能力会直接抛错；
        ///  ③ 结附落地后授予的激活能力**不是立即生效**，要等下一次任意移动。
        ///
        /// 本用例端到端锁：结附（生产单点 `AttachAndRegister`）→ 双击宿主 → 列表出现 →
        /// 选"非人类"那条 → **进 CAT1 取目标**（不是报错）→ 点场上目标 → 上行带目标的意图 → 服务端接受（宿主横置代价）。
        /// </summary>
        public void TestDoubleClick_结附后宿主能力可取目标()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                AdvanceToFirstTurn(rig);
                PumpArena(rig.Arena, 200);

                var game = rig.Host.Game;
                var areaUid = game.AreaManager.GetOrderedAreaUids().FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "服务端应至少有一个地区");

                Script.Data.Cards.PlayerCardData Load7(string path)
                {
                    var t = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(path);
                    Assert.IsNotNull(t, "模板应可加载：" + path);
                    Script.Data.Effects.CardEffectFactory.EnsureEffects(t);
                    return t;
                }

                // B＝宿主（JC010 青手费南迪尔：人类、非领袖、**没有进场触发**——避免进场触发窗抢走点击）；
                // A＝本地区**已在场的非人类**（JC041 禁婆，不死生物）。
                var host = game.CardManager.CreateCardInstance(
                    Load7("res://Cards/Data/PlayerCards/JC/JC010_qingshoufeinandier.tres"), 1);
                game.ZoneManager.MoveToArea(host, areaUid, 1);
                var target = game.CardManager.CreateCardInstance(
                    Load7("res://Cards/Data/PlayerCards/JC/JC041_jinpo.tres"), 2);
                game.ZoneManager.MoveToArea(target, areaUid, 2);

                // JC019 结附于宿主：**只走生产单点**，之后不做任何额外移动（同时验证「结附即生效」）
                var spear = game.CardManager.CreateCardInstance(
                    Load7("res://Cards/Data/PlayerCards/JC/JC019_mierdundezhenmoqiang.tres"), 1);
                game.ZoneManager.AttachAndRegister(spear, host);
                // 先把开局/结附引起的原子段走完（`IsAtomicLocked` 期间一切激活都被判"结算未闭合"），
                // 再给本方优先权：`快速` 窗口的门禁就是"该卡控制者持有优先权"。
                rig.Host.PushSnapshot();
                PumpUntilArena(rig.Arena, () => !game.TurnManager.IsAtomicLocked, 15000);
                game.TurnManager.PriorityPlayerId = 1;
                // 开局落下的原子锁（无待答决策、无堆叠）在这里收尾——装配手段，避免"结算未闭合"挡住门禁判定。
                game.TurnManager.ExitAtomicWhenIdle();
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 200);

                // 前置①：授予的激活能力结附后**立即**存在（不等下一次移动）
                var abilities = ActivateEligibility.GetAllActivateAbilities(host);
                Script.Data.Effects.EffectData smite = null;
                foreach (var e in abilities)
                    if (e?.EffectId == "JC019_G_HostActivatedSmite") smite = e;
                Assert.IsNotNull(smite, "结附落地后宿主应**立即**拿到『对本地区非人类造成1点伤害』");
                Assert.IsTrue(ActivateEligibility.CheckActivateEffect(host, smite,
                        game.TurnManager, game.PlayerManager, game.CardManager, out string why),
                    $"前置：服务端应判定该能力此刻可发动（实际原因：{why}）");

                // 前置②：客户端把宿主卡面挂到争夺区
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => rig.Arena.CardUIForTest(host.UID)?.Instance?.CurrentZone == Script.Enums.CardZone.AreaZone, 15000),
                    "推快照后宿主应进入争夺区");
                var hostUi = rig.Arena.CardUIForTest(host.UID);
                PumpCardToTarget(hostUi);

                // 双击宿主 → 效果选择列表（2 条：潜伏自身 / 镇魔枪）
                var center = hostUi.GetVisualGlobalRect().GetCenter();
                var dblEvt = new InputEventMouseButton
                {
                    Position = center, GlobalPosition = center,
                    ButtonIndex = MouseButton.Left, Pressed = true, DoubleClick = true,
                };
                hostUi.EmitSignal(Control.SignalName.GuiInput, dblEvt);
                PumpArena(rig.Arena, 500);

                var choiceWin = FindWindow<OnlineActivationChoiceWindow>(rig.Arena);
                Assert.IsTrue(choiceWin != null && choiceWin.Visible,
                    "双击带附属的宿主应弹出效果选择列表（旧实现命中附属后判『无可激活能力』静默忽略）");
                var buttons = ButtonsOf(choiceWin);
                Button smiteBtn = null;
                foreach (var b in buttons)
                    if (b.Text != null && b.Text.Contains("非人类")) smiteBtn = b;
                Assert.IsNotNull(smiteBtn, "列表里应有 JC019 授予的『对非人类造成1点伤害』那一项");
                Assert.IsFalse(smiteBtn.Disabled, "该项此刻应可选（服务端判定可发动）");

                // 选中它 → 必须进 CAT1 取目标，而不是弹"效果需要目标"的拒绝提示
                smiteBtn.EmitSignal(BaseButton.SignalName.Pressed);
                PumpArena(rig.Arena, 500);

                Assert.IsNull(FindWindow<OnlineNoticeWindow>(rig.Arena),
                    "选『需选目标』的能力不得再弹拒绝提示（旧实现空 target 被服务端判『需要指定目标』）");
                Assert.IsTrue(rig.Arena.ActivationTargetSelectionActiveForTest,
                    "应进入 CAT1 取目标态（场上高亮 + 提示窗）");
                Assert.IsTrue(rig.Arena.ActivationLegalTargetCountForTest > 0,
                    "合法目标应包含本地区的非人类角色");

                // 点场上那个非人类 → 上行带目标的激活意图 → 服务端接受（宿主被横置为代价）
                var targetUi = rig.Arena.CardUIForTest(target.UID);
                Assert.IsTrue(targetUi != null && GodotObject.IsInstanceValid(targetUi), "目标卡 UI 应存在");
                PumpCardToTarget(targetUi);
                GuiInputDriver.Click(rig.Arena, targetUi.GetVisualGlobalRect().GetCenter(), MouseButton.Left);

                // 上行只用"服务端收到的那条入栈条目"做判据：`OnActivationTargetPicked` 直连
                // `SendIntentAs`（不走 `_intentSentCountForTest`），计数口在这里不作为证据。
                Script.Game.Entities.StackEntry smiteEntry = null;
                PumpUntilArena(rig.Arena, () =>
                {
                    foreach (var e in game.StackManager.Entries)
                        if (e?.EffectDataEffect?.EffectId == "JC019_G_HostActivatedSmite") { smiteEntry = e; return true; }
                    return false;
                }, 15000);
                Assert.IsNotNull(smiteEntry, "点中目标后应上行带目标的激活意图并被服务端接受入堆叠");
                Assert.AreEqual(target.UID, smiteEntry.TargetCardUid,
                    "入栈目标必须就是玩家点中的那张非人类（不是空目标、也不是别的卡）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => host.IsTapped, 15000),
                    "服务端接受后宿主应已横置（该能力的代价＝横置受结附的角色）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【2026-11-05·DQ029】堆叠箭头落点解析必须覆盖**全部卡表**。
        ///
        /// 用户报障：「DQ029 附属结附于秘社没有绘制箭头」。根因＝`ResolveStackTargetCenter` 的
        /// `RefKind.Card` 分支只查 `_cardUIMap`，而秘社卡 UI 在 `_councilCardUIMap`
        /// （墓地卡再一张 `_graveyardCardUIMap`）⇒ 解析为 null ⇒ 该支箭头被静默丢弃。
        ///
        /// 本用例同时钉住「结附角色（场上卡）/ 结附地区 / 手牌区」三个分支——同一支箭头只画一条，
        /// 少一条用户就理解为"效果没有目标"。前置断言还顺手证明"秘社确实不在 `_cardUIMap`"，
        /// 否则这条用例会退化成"只证明 Card 分支能用"。
        /// </summary>
        public void TestStackArrowTargets_秘社角色地区落点均可解析()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                PumpArena(rig.Arena, 300);

                var view = (IMatchClientView)rig.Launcher.Seat1;
                var zone = view.ClientZoneManager;
                Assert.IsTrue(zone != null, "客户端应有投影 ZoneManager");

                // ---------- ① 秘社（CouncilCardUI，从不进 `_cardUIMap`）----------
                Script.Game.Entities.CardInstance council = null;
                PumpUntilArena(rig.Arena, () =>
                {
                    var list = zone.GetZoneCards(Script.Enums.CardZone.CouncilZone, 1);
                    council = list == null ? null : list.FirstOrDefault(c => c != null && c.CouncilTemplate != null);
                    return council != null;
                }, 15000);
                Assert.IsTrue(council != null, "座位1 应有秘社卡（规则要求卡组必选秘社）");
                Assert.IsFalse(rig.Arena.CardUIsForTest.ContainsKey(council.UID),
                    "前置：秘社卡 UI 确实不在 `_cardUIMap`（在 `_councilCardUIMap`）—— 这正是漏表的根因");

                Assert.IsTrue(rig.Arena.TryGetAnyCardUiRectForTest(council.UID, out var councilRect),
                    "统一查找必须命中秘社卡（只查 `_cardUIMap` 会返 false ⇒ 结附秘社一条箭头都没有）");
                Assert.IsTrue(councilRect.Size.X > 1f && councilRect.Size.Y > 1f,
                    "秘社卡矩形必须有实际尺寸（否则落点会退化到屏幕原点）");

                var councilHit = rig.Arena.ResolveStackTargetCenterForTest(
                    new Script.Game.Entities.StackTargetRef
                    {
                        Kind = Script.Game.Entities.StackTargetRef.RefKind.Card,
                        CardUid = council.UID,
                    });
                Assert.IsTrue(councilHit != null, "结附秘社：堆叠箭头必须有落点");

                // ---------- ② 场上卡（角色/附属，走 `_cardUIMap`）----------
                CardUI fieldUi = null;
                foreach (var kv in rig.Arena.CardUIsForTest)
                {
                    var ui = kv.Value;
                    if (ui == null || ui.Instance == null) continue;
                    if (ui.Instance.CurrentZone == Script.Enums.CardZone.AreaZone) { fieldUi = ui; break; }
                    if (fieldUi == null) fieldUi = ui;   // 场上暂时没卡时退到任意一张（同一张表的同一段逻辑）
                }
                Assert.IsTrue(fieldUi != null, "开局后应至少有一张卡带 UI（手牌也算）");
                var roleHit = rig.Arena.ResolveStackTargetCenterForTest(
                    new Script.Game.Entities.StackTargetRef
                    {
                        Kind = Script.Game.Entities.StackTargetRef.RefKind.Card,
                        CardUid = fieldUi.Instance.UID,
                    });
                Assert.IsTrue(roleHit != null,
                    $"结附角色/卡（区域={fieldUi.Instance.CurrentZone}）：堆叠箭头必须有落点");

                // ---------- ③ 地区（结附地区用 AreaUid，不走卡表）----------
                var areas = view.ClientAreaManager.GetOrderedAreaUids();
                Assert.IsTrue(areas != null && areas.Count > 0, "场上应有地区");
                foreach (var uid in areas)
                {
                    var areaHit = rig.Arena.ResolveStackTargetCenterForTest(
                        new Script.Game.Entities.StackTargetRef
                        {
                            Kind = Script.Game.Entities.StackTargetRef.RefKind.Area,
                            AreaUid = uid,
                        });
                    Assert.IsTrue(areaHit != null, $"结附地区 {uid}：堆叠箭头必须有落点");
                }

                // ---------- ④ 手牌区（DQ029 每组选择的第一条箭头）----------
                var handHit = rig.Arena.ResolveStackTargetCenterForTest(
                    new Script.Game.Entities.StackTargetRef
                    {
                        Kind = Script.Game.Entities.StackTargetRef.RefKind.Hand,
                        PlayerId = 1,
                    });
                Assert.IsTrue(handHit != null, "手牌区落点必须有解（否则 DQ029 每组少一半箭头）");

                // ---------- ⑤ 负向：不存在的 UID 必须失败 ----------
                Assert.IsFalse(rig.Arena.TryGetAnyCardUiRectForTest("inst_不存在的卡", out _),
                    "不存在的 UID 必须解析失败（防止统一查找退化成恒真）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【2026-11-13 用户实测·回归锁】JC032「血族长老」/ JC028「鲜血奴仆」双击报
        /// 「无可激活能力，忽略双击」——这两张卡是**已经过测试的**（P3/P4 套件绿）。
        ///
        /// 本用例顺着真机链路取证：服务端建实例 → 推快照 → 客户端投影实例 → 双击。
        /// 要证明的是「客户端投影实例的模板效果与本地可激活候选都不为空」，
        /// 因为 `OnAttachmentDoubleClicked` 判空后就是静默 return（生产日志的那一行）。
        /// </summary>
        public void TestDoubleClick_JC032与JC028必有可激活能力()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                AdvanceToFirstTurn(rig);
                PumpArena(rig.Arena, 200);

                var game = rig.Host.Game;
                var areaUid = game.AreaManager.GetOrderedAreaUids().FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "服务端应至少有一个地区");

                foreach (var (path, id, expectTiming) in new[]
                {
                    ("res://Cards/Data/PlayerCards/JC/JC010_qingshoufeinandier.tres", "JC010", Script.Data.Effects.EffectTiming.CharacterActivated),
                    ("res://Cards/Data/PlayerCards/JC/JC032_xuezuzhanglao.tres", "JC032", Script.Data.Effects.EffectTiming.CharacterActivated),
                    ("res://Cards/Data/PlayerCards/JC/JC028_xianxuenupu.tres", "JC028", Script.Data.Effects.EffectTiming.CharacterActivated),
                })
                {
                    var tmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(path);
                    Assert.IsNotNull(tmpl, $"{id} 模板应可加载");
                    var beforeInjected = tmpl._effectsInjected;
                    var beforeCount = tmpl.EffectDataList?.Count ?? -1;
                    Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);
                    Godot.GD.Print($"[DIAG {id}] 注入前 injected={beforeInjected} 效果={beforeCount} → 注入后 效果={tmpl.EffectDataList?.Count} "
                        + $"明细=[{string.Join(",", tmpl.EffectDataList?.Select(e => $"{e?.EffectId}:{e?.Timing}") ?? new string[0])}]");

                    var card = game.CardManager.CreateCardInstance(tmpl, 1);
                    game.ZoneManager.MoveToArea(card, areaUid, 1);
                    rig.Host.PushSnapshot();

                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => rig.Arena.CardUIForTest(card.UID)?.Instance?.CurrentZone == Script.Enums.CardZone.AreaZone, 15000),
                        $"{id} 推快照后应进入争夺区");
                    var ui = rig.Arena.CardUIForTest(card.UID);
                    PumpCardToTarget(ui);

                    var clientInst = ui.Instance;
                    var clientTmpl = clientInst.PlayerTemplate as Script.Data.Cards.PlayerCardData;
                    int localCount = ActivateEligibility.GetAllActivateAbilities(clientInst).Count;
                    int clientEffects = clientTmpl?.EffectDataList?.Count ?? -1;
                    bool sameTmpl = ReferenceEquals(tmpl, clientTmpl);
                    Godot.GD.Print($"[DIAG {id}] 服务端模板效果={tmpl.EffectDataList?.Count} 客户端模板效果={clientEffects} "
                        + $"同实例={sameTmpl} 客户端可激活={localCount} 模板注入标记={clientTmpl?._effectsInjected}");

                    Assert.IsTrue(clientEffects > 0,
                        $"{id} 客户端投影实例的模板效果不得为空（空 ⇒ 双击必走『无可激活能力』）");
                    Assert.IsTrue(localCount > 0,
                        $"{id} 客户端可激活候选不得为空（`GetAllActivateAbilities`）");
                    Assert.IsTrue(ActivateEligibility.GetAllActivateAbilities(clientInst)
                            .Any(e => e != null && e.Timing == expectTiming),
                        $"{id} 应有 Timing={expectTiming} 的激活能力");

                    // 双击：必须进入激活分支（不出「无可激活能力」那条日志）
                    int dblBefore = rig.Arena.AttachDoubleClickCountForTest;
                    var center = ui.GetVisualGlobalRect().GetCenter();
                    var dblEvt = new InputEventMouseButton
                    {
                        Position = center, GlobalPosition = center,
                        ButtonIndex = MouseButton.Left, Pressed = true, DoubleClick = true,
                    };
                    ui.EmitSignal(Control.SignalName.GuiInput, dblEvt);
                    PumpArena(rig.Arena, 500);
                    Assert.IsTrue(rig.Arena.AttachDoubleClickCountForTest > dblBefore,
                        $"{id} 双击应进入 `OnAttachmentDoubleClicked`");

                    bool panel = FindWindow<OnlineActivationChoiceWindow>(rig.Arena) != null
                                 || FindWindow<CardPickWindow>(rig.Arena) != null
                                 || FindWindow<ChoicePromptPanel>(rig.Arena) != null;
                    bool rejected = FindWindow<OnlineNoticeWindow>(rig.Arena) != null;
                    Godot.GD.Print($"[DIAG {id}] 双击后：panel={panel} rejected={rejected} "
                        + $"上行={rig.Arena.LastIntentKindForTest}");

                    // 收尾：把这张卡移走，避免两张卡互相干扰（JC028 需要吸血鬼目标，JC032 是吸血鬼）
                    game.ZoneManager.MoveToGraveyard(card, 1);
                    rig.Host.PushSnapshot();
                    PumpArena(rig.Arena, 200);
                }
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        // ==================== 用例⑬：XQ022 在场时的角色打出 / 事务封锁（FIX01） ====================

        /// <summary>
        /// 【GUI 注入·FIX01】真实 XQ022（未横置）在 P1 争夺区：
        ///  ① 手牌里的**角色牌**拖到己方争夺区半区 ⇒ 必须上行 PlayCard 且**服务端接受并落地**；
        ///  ② 手牌里的**事务牌**同样拖出 ⇒ 服务端按合法禁令拒绝，卡**留在手牌**（不得静默打出）。
        ///
        /// 这一条锁的是"玩家可操作性"：工单明确要求不能只断言 `IsPlayCategoryBlocked` 返回值。
        /// 用真实 XQ022 而不是探针：它的 `CharacterActivated` 模式效果曾被 `PlayCard` 的
        /// "选择一项"门禁误当成**打出时**的模式选择（`modeIndex=-1 非法`）⇒ 表现为"角色牌打不出去"。
        /// </summary>
        public void TestGuiXQ022_角色打出与事务限制一致()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                AdvanceToFirstTurn(rig);

                var game = rig.Host.Game;
                var areaUid = game.AreaManager.GetOrderedAreaUids().FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "服务端应至少有一个地区");

                // 真实 XQ022 进 P1 争夺区（未横置 ⇒ 封锁生效）
                Cards.Effects.AllEffects.RegisterAll();
                var bossTmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/XQ/XQ022_zhouyiyuanbeilunxiensi.tres");
                Assert.IsNotNull(bossTmpl, "XQ022 资源应可加载");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(bossTmpl);
                // XQ022 刻意放**另一个**地区：它的卡 UI 若正好盖在"己方争夺区半区"中心，
                // 松手会落在卡上而不是空地区（拖拽落点命中被打断，实测 sent=0）。
                // 卡文封锁是"双方玩家"全局生效，与它在哪个地区无关。
                string bossAreaUid = game.AreaManager.GetOrderedAreaUids().LastOrDefault() ?? areaUid;
                var boss = game.CardManager.CreateCardInstance(bossTmpl, 1);
                game.ZoneManager.MoveToArea(boss, bossAreaUid, 1);
                Assert.IsFalse(boss.IsTapped, "前置：XQ022 未横置（封锁生效）");

                game.PlayerManager.GrantTemporaryMana(1, 20);
                // 忠诚需求是真规则（联机默认卡组的资产不一定覆盖该卡颜色）⇒ 铺全色域/全领域资产，
                // 否则这一条会以"忠诚不足"被拒，测不到封锁/模式那条链。
                for (int i = 0; i < 8; i++)
                {
                    var assetTpl = new Script.Data.Cards.PlayerCardData
                    {
                        UID = $"TS_gui022_asset_{i}", CardName = "探针资产", Cost = 0,
                        CategoryFlag = Script.Enums.CardCategory.Attachment, Defense = -1, _effectsInjected = true,
                    };
                    foreach (Script.Enums.CardColor c in System.Enum.GetValues<Script.Enums.CardColor>())
                        assetTpl.Colors.Add(c);
                    foreach (Script.Enums.MagicDomain dm in System.Enum.GetValues<Script.Enums.MagicDomain>())
                        assetTpl.MagicDomains.Add(dm);
                    game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(assetTpl, 1), 1);
                }
                // 先手是玩家2（开局随机）⇒ 直接以服务端口径把行动权交给 P1，
                // 否则拖拽虽上行也会被"不在你的行动步骤"拒绝（本用例要验的是封锁/模式，不是先后手）。
                game.TurnManager.FirstPlayerId = 1;
                game.TurnManager.PriorityPlayerId = 1;
                game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
                // 使用固定的非红色角色，避免随机手牌打出红牌时唤起修格斯的触发排序。
                var characterTemplate = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/JC/JC001_tonglingmaotouying.tres");
                var handChar = game.CardManager.CreateCardInstance(characterTemplate, 1);
                game.ZoneManager.MoveToHand(handChar, 1);
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);

                // ① 角色牌：拖到己方争夺区半区 ⇒ 上行 + 服务端接受 + 落地
                string charUid = handChar.UID;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(charUid) != null, 15000),
                    "手牌角色卡应有 UI");
                var charUi = rig.Arena.CardUIForTest(charUid);
                PumpCardToTarget(charUi);
                int sentBefore = rig.Arena.PlayCardSentCountForTest;
                DragCardToOwnArea(rig, charUi, areaUid);

                // 出牌要经响应窗口：本 rig 只挂 P1 的 UI，P2 不会自己让过 ⇒ 以服务端口径推空堆叠
                // （装配手段，不是被测对象；被测的是"能不能打出去"）。
                PumpArena(rig.Arena, 200);
                for (int i = 0; i < 12 && !game.StackManager.IsEmpty; i++)
                {
                    game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
                    PumpArena(rig.Arena, 100);
                }
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 200);

                bool charLanded = PumpUntilArena(rig.Arena,
                    () => game.ZoneManager.GetZoneCards(Script.Enums.CardZone.AreaZone, 1)
                        .Any(c => c?.UID == charUid), 15000);
                Godot.GD.Print($"[GUI FIX01] 角色牌：sent={rig.Arena.PlayCardSentCountForTest - sentBefore} "
                    + $"lastUid={rig.Arena.LastPlayCardUidForTest} 落地={charLanded} "
                    + $"zone={handChar.CurrentZone}");
                Assert.AreEqual(charUid, rig.Arena.LastPlayCardUidForTest,
                    "★上行 PlayCard 的首参必须是被拖的角色牌");
                Assert.IsTrue(charLanded,
                    "★XQ022 未横置时角色牌必须能经界面打出并落地（这是用户反馈的直接可操作性）");

                // ② 事务牌：同样拖出 ⇒ 服务端拒绝，卡留在手牌
                var sorceryTmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/XQ/XQ034_linggan.tres");
                Assert.IsNotNull(sorceryTmpl, "XQ034 资源应可加载");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(sorceryTmpl);
                var sorcery = game.CardManager.CreateCardInstance(sorceryTmpl, 1);
                game.ZoneManager.MoveToHand(sorcery, 1);
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 300);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(sorcery.UID) != null, 15000),
                    "手牌事务卡应有 UI");
                var sorceryUi = rig.Arena.CardUIForTest(sorcery.UID);
                PumpCardToTarget(sorceryUi);
                DragCardToOwnArea(rig, sorceryUi, areaUid);

                PumpArena(rig.Arena, 600);
                Godot.GD.Print($"[GUI FIX01] 事务牌：zone={sorcery.CurrentZone} "
                    + $"拒绝提示={FindWindow<OnlineNoticeWindow>(rig.Arena) != null}");
                Assert.AreEqual(Script.Enums.CardZone.Hand, sorcery.CurrentZone,
                    "★事务牌必须被合法禁令拦住（不能因为修 FIX01 就把封锁一起解除）");
                Assert.IsFalse(game.ZoneManager.GetZoneCards(Script.Enums.CardZone.Stack, 1)
                        .Any(c => c?.UID == sorcery.UID),
                    "事务牌不得进入堆叠");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【FIX02】"选完指示物类别后 UI 没刷新"的**实际界面**证据。
        ///
        /// 全链路都是真的：服务端真实 XQ021 效果 ⇒ `NetworkInputGateway` 下发 `SelectCounter` ⇒
        /// 客户端 `ChoicePromptPanel.BuildCounterChoice` 真弹窗 ⇒ 测试点按钮回包 ⇒ 服务端续算 + 结算收尾
        /// ⇒ `MatchHost.PushSnapshot` ⇒ 客户端 `ClientMatchView.ApplySnapshot` ⇒ `ArenaOl` 消费快照 ⇒
        /// 卡面右下角 `__CardCounters` 控件文字。
        ///
        /// 断言三件事（工单口径："确认前不增加、确认后窗口退出且显示更新"）：
        ///  ① 弹窗期间角标仍是 **×1 / ×1**（确认前不得增加）；
        ///  ② 服务器确实挂起（`PendingCount==1`，不是客户端自问自答）；
        ///  ③ 点「锁定标志」后：窗口消失、角标变 **锁定标志×2 / 时间标志×1**，
        ///     且在**没有**任何后续出牌/让过的情况下就更新（旧实现要等下一次出牌才补）。
        /// </summary>
        [Scenario("SCN-XQ021-PLAYER-VISIBLE-FINAL")]
        public void TestGuiXQ021_选择后立即显示新增指示物()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                AdvanceToFirstTurn(rig);

                var game = rig.Host.Game;
                var areaUid = game.AreaManager.GetOrderedAreaUids().FirstOrDefault();
                Assert.IsFalse(string.IsNullOrEmpty(areaUid), "服务端应至少有一个地区");

                // 放到争夺区并给两类指示物。
                var target = FieldTargetInHand(rig);
                Assert.IsNotNull(target, "前置：应有一张可移入争夺区的真实角色");
                game.ZoneManager.MoveToArea(target, areaUid, 1);
                game.CardManager.AddCounter(target, "时间标志", 1);
                game.CardManager.AddCounter(target, "锁定标志", 1);
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);

                Assert.IsTrue(PumpUntilArena(rig.Arena, () => BadgeTexts(rig.Arena, target.UID).Count >= 2, 15000),
                    "前置：目标卡的指示物角标应已渲染（两类各 1）");
                var before = BadgeTexts(rig.Arena, target.UID);
                Assert.IsTrue(before.Contains("时间标志×1") && before.Contains("锁定标志×1"),
                    $"前置角标应为 时间标志×1 / 锁定标志×1（实际：{string.Join("、", before)}）");

                // 真实 XQ021（事务卡），由服务端引擎结算 ⇒ 经真网关向客户端发 SelectCounter
                Cards.Effects.AllEffects.RegisterAll();
                var spellTmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/XQ/XQ021_chenfuyumingyun.tres");
                Assert.IsNotNull(spellTmpl, "XQ021 资源应可加载");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(spellTmpl);
                Script.Data.Effects.EffectData spellEffect = null;
                foreach (var e in spellTmpl.EffectDataList)
                    if (e != null && e.EffectId == "XQ021_A_CopySameKindCounter") spellEffect = e;
                Assert.IsNotNull(spellEffect, "XQ021 应有『复制一个相同类别的指示物』效果");

                var spell = game.CardManager.CreateCardInstance(spellTmpl, 1);
                game.ZoneManager.MoveToHand(spell, 1);
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 200);

                // 本 rig 里 P2 没有 UI，个别快照会留下与本用例无关的挂起请求（弃牌/排序等）
                // ⇒ 只断言"我们这条请求"带来的增量，不假设全局恒为 1。
                int pendingBefore = rig.Host.Gateway.PendingCount(1);
                game.EffectEngine.ResolveEffect(spellEffect, spell, target, areaUid);

                // ① 真挂起 + 客户端真弹窗（按按钮文案认领"这是指示物选择窗"，不认第一个面板）
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindChoicePanel(rig.Arena, "锁定标志") != null, 15000),
                    "客户端应弹出指示物选择窗（`BuildCounterChoice`）");
                Assert.AreEqual(pendingBefore + 1, rig.Host.Gateway.PendingCount(1),
                    "服务端应真的挂起等 P1 回包（不是客户端替玩家答）");
                var panel = FindChoicePanel(rig.Arena, "锁定标志");
                var labels = new List<string>();
                foreach (var b in ButtonsOf(panel)) labels.Add(b.Text);
                Assert.IsTrue(labels.Contains("时间标志") && labels.Contains("锁定标志"),
                    $"窗里应列举全部可选指示物（实际按钮：{string.Join("、", labels)}）");

                PumpArena(rig.Arena, 300);
                var during = BadgeTexts(rig.Arena, target.UID);
                Assert.IsTrue(during.Contains("时间标志×1") && during.Contains("锁定标志×1"),
                    $"确认前角标不得增加（实际：{string.Join("、", during)}）");

                // ② 点「锁定标志」⇒ 回包
                Button pick = null;
                foreach (var b in ButtonsOf(panel)) if (b.Text == "锁定标志") pick = b;
                Assert.IsTrue(pick != null, "应找到「锁定标志」按钮");
                pick.EmitSignal(BaseButton.SignalName.Pressed);

                // ③ 窗口退出 + 角标立刻更新（不依赖后续出牌/让过）
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindChoicePanel(rig.Arena, "锁定标志") == null, 15000),
                    "回包后指示物选择窗必须退出");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => BadgeTexts(rig.Arena, target.UID).Contains("锁定标志×2"), 15000),
                    "★点完就应看到「锁定标志×2」——这是用户反馈的直接现象（旧实现要等下一次出牌才刷新）");
                var after = BadgeTexts(rig.Arena, target.UID);
                Assert.IsTrue(after.Contains("时间标志×1"),
                    $"未选中的类别不得变（实际：{string.Join("、", after)}）");
                Assert.AreEqual(pendingBefore, rig.Host.Gateway.PendingCount(1),
                    "回包后服务端不应残留**本条**挂起");
                Godot.GD.Print($"[GUI FIX02] 角标 前=[{string.Join("、", before)}] "
                    + $"中=[{string.Join("、", during)}] 后=[{string.Join("、", after)}]");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>按按钮文案找当前打开的选择面板（只承认"窗里有我要点的那个按钮"，不认"第一个面板"）。
        /// 本 rig 里 P2 没有 UI，个别快照会留下与本用例无关的 `ChoicePromptPanel`。</summary>
        private static ChoicePromptPanel FindChoicePanel(ArenaOl arena, string buttonText)
        {
            if (arena == null || !GodotObject.IsInstanceValid(arena)) return null;
            foreach (var child in arena.GetChildren())
                if (child is ChoicePromptPanel p && GodotObject.IsInstanceValid(p) && !p.IsQueuedForDeletion())
                    foreach (var b in ButtonsOf(p))
                        if (b != null && b.Text == buttonText) return p;
            return null;
        }

        /// <summary>逐页点读角色标志，确认每页只显示一种并循环回到原页。</summary>
        private static List<string> BadgeTexts(ArenaOl arena, string uid)
        {
            var list = new List<string>();
            var ui = arena?.CardUIForTest(uid);
            if (ui == null || !GodotObject.IsInstanceValid(ui)) return list;
            var root = ui.GetNodeOrNull<BattleCounters>("__CardCounters");
            if (root == null || !root.IsVisibleInTree()) return list;
            using var tap = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = root.GetRect().GetCenter() };
            int pages = root.GetChildCount();
            for (int i = 0; i < pages; i++)
            {
                var glyph = root.GetChildren().OfType<CounterGlyph>().SingleOrDefault(x => x.Visible);
                if (glyph?.Icon == null) break;
                list.Add(glyph.Text);
                if (!root.HasOverflow) break;
                tap.Pressed = true;
                Assert.IsTrue(root.HandleInput(tap));
                tap.Pressed = false;
                Assert.IsTrue(root.HandleInput(tap));
            }
            return list;
        }

        // ==================== 【FIX07·2026-11-14】LC001 悬浮牌库看顶牌 ====================

        /// <summary>把鼠标真的移到某点（走视口的 gui 命中链，不用 `EmitSignal` 假触发）。</summary>
        private static void MoveMouseTo(ArenaOl arena, Vector2 globalPos)
        {
            var vp = arena?.GetViewport();
            if (vp == null) return;
            vp.PushInput(new InputEventMouseMotion { Position = globalPos, GlobalPosition = globalPos }, true);
        }

        /// <summary>本页的悬浮整卡浮层（`ArenaOl` 建的唯一一个，名字即契约）。</summary>
        private static CardHoverPreview HoverOverlayOf(ArenaOl arena)
            => arena?.GetNodeOrNull<CardHoverPreview>("CardHoverPreview");

        /// <summary>"鼠标移出 → 移到牌库面板中心"并泵若干帧；返回浮层当前展示的卡 UID（null＝没弹）。</summary>
        private static string HoverDeckZone(Rig rig, int seat, int pumpMs = 400)
        {
            var zone = rig.Arena.DeckZoneForTest(seat);
            if (zone == null || !GodotObject.IsInstanceValid(zone)) return null;
            MoveMouseTo(rig.Arena, new Vector2(2, 2));          // 先离开，保证这次是"重新进入"
            PumpArena(rig.Arena, 60);
            var c = zone.GetGlobalRect().GetCenter();
            MoveMouseTo(rig.Arena, c);
            PumpArena(rig.Arena, pumpMs);
            var vp = rig.Arena.GetViewport();
            var over = vp?.GuiGetHoveredControl();
            Godot.GD.Print($"[GUI FIX07-DIAG] 座位{seat} 牌库面板 rect={zone.GetGlobalRect()} 目标点={c} "
                + $"视口={vp?.GetVisibleRect()} 命中控件={(over == null ? "null" : over.Name.ToString())} "
                + $"({over?.GetType().Name}) filter={zone.MouseFilter}");
            var overlay = HoverOverlayOf(rig.Arena);
            if (overlay == null || !GodotObject.IsInstanceValid(overlay) || !overlay.IsShowing) return null;
            return overlay.CurrentInstanceForTest?.UID;
        }

        /// <summary>
        /// 【FIX07】真实 LC001 正面在场 ⇒ 悬浮**本方**牌库面板弹出**当前顶牌**整卡图。
        ///
        /// 全链路都是真的：服务端 `DeckTopInspectRule` 判定 → `FillDeckTopPeekPlayers` →
        /// `SnapshotFilter.FilterDeckTopPeek` 只给授权者填 `DeckTopReveal` → 网络快照 →
        /// `ArenaOl.UpdateDeckTopPeek` 注入 `OnlineDeckZone.TopPeekProvider` → 鼠标进入 `MouseEntered`
        /// → `CardPreviewBus.RequestHover`（可见性判定＋独占仲裁）→ `CardHoverPreview.ShowFor`。
        /// 断言的是**浮层里那张卡**是不是牌库顶（不只是"弹了没弹"）。
        /// </summary>
        [Scenario("SCN-LC001-ADMISSION-2BBD63CFB0") ]
        public void TestGuiLC001_悬浮本方牌库显示当前顶牌()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                AdvanceToFirstTurn(rig);

                var game = rig.Host.Game;
                var areaUid = game.AreaManager.GetOrderedAreaUids().FirstOrDefault();

                // 真实 LC001（西比尔）正面进争夺区
                Cards.Effects.AllEffects.RegisterAll();
                var sybilTmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/LC/LC001_xibier.tres");
                Assert.IsNotNull(sybilTmpl, "LC001 资源应可加载");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(sybilTmpl);
                var sybil = game.CardManager.CreateCardInstance(sybilTmpl, 1);
                game.ZoneManager.MoveToArea(sybil, areaUid, 1);
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);

                // 授权与"顶那一张"都以服务端按座位算出的投影为准（不自造口径）
                var view1 = game.BuildSnapshotFor(1);
                Assert.IsNotNull(view1?.DeckTopReveal, "服务端应给 P1 下发『自己牌库顶』引用");
                string expectedTop = view1.DeckTopReveal.Uid;

                var zone = rig.Arena.DeckZoneForTest(1);
                Assert.IsTrue(zone != null && GodotObject.IsInstanceValid(zone), "本方牌库面板应存在");
                Assert.IsTrue(zone.TopPeekProvider != null, "★授权已下达 ⇒ 牌库面板必须挂上取卡委托");

                string shown = HoverDeckZone(rig, 1);
                Godot.GD.Print($"[GUI FIX07] 本方牌库悬浮：期望顶牌={expectedTop} 实际浮层={shown ?? "（无）"}");
                Assert.AreEqual(expectedTop, shown,
                    "★悬浮本方牌库必须弹出**当前顶牌**的整卡图（旧实现什么都不弹）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【FIX07】没有授权时**一律不弹**：无 LC001 / 对手的同款卡不给自己授权 / 对手牌库 /
        /// 普通牌库卡背不做单卡预览（`CardHoverPolicy` 的 `Deck ⇒ None` 不得被这次修复放开）。
        /// </summary>
        [Scenario("SCN-LC001-ADMISSION-46F35C3D86") ]
        public void TestGuiLC001_无授权对手及非顶牌均不可见()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;

                // ① 谁都没有 LC001 ⇒ 本方牌库不弹
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);
                Assert.IsNull(rig.Arena.DeckZoneForTest(1)?.TopPeekProvider,
                    "无授权时不应挂取卡委托（挂了就等于无条件泄露牌序）");
                Assert.IsNull(HoverDeckZone(rig, 1), "无授权 ⇒ 悬浮本方牌库什么都不弹");

                // ② LC001 只属于对手（P2）⇒ P1 两侧牌库都不弹
                Cards.Effects.AllEffects.RegisterAll();
                var sybilTmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/LC/LC001_xibier.tres");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(sybilTmpl);
                var enemySybil = game.CardManager.CreateCardInstance(sybilTmpl, 2);
                game.ZoneManager.MoveToArea(enemySybil, game.AreaManager.GetOrderedAreaUids().FirstOrDefault(), 2);
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);

                Assert.IsNull(rig.Arena.DeckZoneForTest(1)?.TopPeekProvider,
                    "对手的 LC001 不给本方授权（判定按控制者）");
                Assert.IsNull(HoverDeckZone(rig, 1), "本方牌库仍不弹");
                Assert.IsNull(HoverDeckZone(rig, 2), "对手牌库对本方永不弹（信息隔离）");

                // ③ 普通牌库卡背不做单卡预览（策略表口径，防止把全局策略改成"允许所有牌库"）
                var deckStyle = CardHoverPolicy.For(Script.Enums.CardZone.Deck, isHandContext: false, stackedMode: false);
                Assert.IsFalse(deckStyle.Preview, "★牌库卡背的悬浮策略必须是『不预览』（本次修复不得放开全局策略）");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【FIX07】顶牌变更 / 来源失效都要**立即**跟上：
        ///  ① 顶牌被抽走 ⇒ 下次悬浮看到的是**新**顶牌（不是上一张）；
        ///  ② LC001 变暗藏 / 离场 ⇒ 授权立即撤销，悬浮不弹；
        ///  ③ 恢复正面 ⇒ 授权回来。
        /// </summary>
        [Scenario("SCN-LC001-ADMISSION-4B33DB9CDF") ]
        public void TestGuiLC001_顶牌变更与来源失效立即更新()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                var areaUid = game.AreaManager.GetOrderedAreaUids().FirstOrDefault();

                Cards.Effects.AllEffects.RegisterAll();
                var sybilTmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/LC/LC001_xibier.tres");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(sybilTmpl);
                var sybil = game.CardManager.CreateCardInstance(sybilTmpl, 1);
                game.ZoneManager.MoveToArea(sybil, areaUid, 1);
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);

                string topA = game.BuildSnapshotFor(1)?.DeckTopReveal?.Uid;
                Assert.IsFalse(string.IsNullOrEmpty(topA), "前置：应有顶牌 A");
                Assert.AreEqual(topA, HoverDeckZone(rig, 1), "前置：悬浮看到顶牌 A");

                // ① 抽走顶牌 ⇒ 顶牌换人
                var topCard = game.CardManager.GetInstance(topA);
                Assert.IsNotNull(topCard, "顶牌实例应可取");
                game.ZoneManager.MoveToHand(topCard, 1);
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);
                string topB = game.BuildSnapshotFor(1)?.DeckTopReveal?.Uid;
                Assert.IsFalse(string.IsNullOrEmpty(topB), "抽走顶牌后仍应有新顶牌");
                Assert.IsFalse(string.Equals(topA, topB, System.StringComparison.Ordinal), "前置：顶牌确实换了");
                string shownB = HoverDeckZone(rig, 1);
                Godot.GD.Print($"[GUI FIX07] 换顶后：期望={topB} 实际={shownB ?? "（无）"}");
                Assert.AreEqual(topB, shownB, "★顶牌变更后悬停必须展示**新**顶牌（不是缓存的上一张）");

                // ② 来源变暗藏 ⇒ 授权撤销
                sybil.SetCovert(true);
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);
                Assert.IsNull(rig.Arena.DeckZoneForTest(1)?.TopPeekProvider,
                    "★LC001 变暗藏 ⇒ 委托必须立即清空（背面不提供持续规则）");
                Assert.IsNull(HoverDeckZone(rig, 1), "★授权撤销后悬浮不得再弹");

                // ③ 恢复正面 ⇒ 授权回来
                sybil.SetCovert(false);
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);
                Assert.AreEqual(game.BuildSnapshotFor(1)?.DeckTopReveal?.Uid, HoverDeckZone(rig, 1),
                    "★恢复正面后授权应立即回来");

                // ④ 来源离场 ⇒ 授权撤销
                game.ZoneManager.MoveToGraveyard(sybil, 1);
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);
                Assert.IsNull(rig.Arena.DeckZoneForTest(1)?.TopPeekProvider, "★离场后委托应清空");
                Assert.IsNull(HoverDeckZone(rig, 1), "★离场后悬浮不得再弹");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        public sealed class WmFeedbackFollowupGuiTests : TestRunner
        {
            [Scenario("SCN-WM033-NETWORK-CANCEL-RECOVERS-ACTION")]
            public void TestGuiWM033_取消墓地目标后恢复双席快照和行动()
            {
                using var rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                BtFixture.Action(game);
                var source = JzWmFixture.Field(game, JzWmFixture.Load("WM", "WM033_zhonglouguaike"));
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    var order = FindWindow<OnlineTriggerOrderWindow>(rig.Arena);
                    if (order?.Visible == true) order.AllEnterButton?.EmitSignal(BaseButton.SignalName.Pressed);
                    return game.StackManager.Top?.SourceCardUid == source.UID && !game.TurnManager.IsAtomicLocked;
                }, 15000), "先收集钟楼怪客真实进场的时间标志");
                JzWmFixture.Settle(game);
                Assert.IsTrue(source.Counters.TryGetValue("时间标志", out int markers) && markers > 0);
                BtFixture.Action(game);
                var spell = BtFixture.Grave(game, JzWmFixture.Load("WM", "WM007_tianguozhihuo"));
                var asset = BtFixture.Hand(game, "JC125_wuzhiluren");
                rig.Host.PushSnapshot();
                IMatchClientView seat1 = rig.Launcher.Seat1;
                IMatchClientView seat2 = rig.Launcher.Seat2;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    seat1.LastSnapshot?.View?.ActivatableUids.Contains(source.UID) == true, 15000),
                    "墓地有合法牌且有时间标志，客户端应显示可发动");

                var play = game.TurnManager.ActivateAbilityWithChoicesAsync(
                    1, source.UID, "WM033_3_RemoveTimeToRecoverSpell", null, 1);
                Button cancel = null;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    if (rig.Host.Gateway.PeekPendingRequest(1)?.RequestKind != ChoiceRequest.Kind.SelectTarget) return false;
                    var window = (Node)FindWindow<CardPickWindow>(rig.Arena)
                        ?? (Node)FindWindow<TargetSelectionWindow>(rig.Arena)
                        ?? FindWindow<ChoicePromptPanel>(rig.Arena);
                    cancel = ButtonsOf(window).FirstOrDefault(b => b.IsVisibleInTree() && !b.Disabled && b.Text.StartsWith("取消"));
                    return cancel != null;
                }, 15000), "墓地目标的真实窗口应允许取消");
                var pendingSnapshot = seat2.LastSnapshot;
                cancel.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => play.IsCompleted
                    && seat1.LastSnapshot?.View?.ActivatableUids.Contains(source.UID) == true
                    && !ReferenceEquals(pendingSnapshot, seat2.LastSnapshot)
                    && seat2.LastSnapshot.PendingInput == null, 15000), "取消后两席应接收终态，本席恢复可发动");
                Assert.IsFalse(play.Result);
                Assert.IsFalse(game.TurnManager.IsAtomicLocked);
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1));
                Assert.AreEqual(markers, source.Counters["时间标志"]);
                Assert.AreEqual(Script.Enums.CardZone.Graveyard, spell.CurrentZone);

                var payCost = game.TurnManager.ActivateAbilityWithChoicesAsync(
                    1, source.UID, "WM033_3_RemoveTimeToRecoverSpell", spell.UID, 1);
                Button cancelCost = null;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    var request = rig.Host.Gateway.PeekPendingRequest(1);
                    var window = FindWindow<TargetSelectionWindow>(rig.Arena);
                    if (request?.RequestKind != ChoiceRequest.Kind.SelectActivationCost || !request.IsTimeMarkerCost
                        || window is not { Visible: true, Title: "移除时间标志" }) return false;
                    cancelCost = ButtonsOf(window).SingleOrDefault(b => b.IsVisibleInTree() && !b.Disabled && b.Text == "取消");
                    return cancelCost != null;
                }, 15000), "目标已选定后，应能在场上的「移除时间标志」窗口取消发动");
                var costSnapshot1 = seat1.LastSnapshot;
                var costSnapshot2 = seat2.LastSnapshot;
                cancelCost.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => payCost.IsCompleted && !game.TurnManager.IsAtomicLocked
                    && !ReferenceEquals(costSnapshot1, seat1.LastSnapshot)
                    && !ReferenceEquals(costSnapshot2, seat2.LastSnapshot)
                    && seat1.LastSnapshot.PendingInput == null && seat2.LastSnapshot.PendingInput == null
                    && seat1.LastSnapshot.View?.ActivatableUids.Contains(source.UID) == true, 15000),
                    "取消时间标志代价后应恢复两席快照及本席行动");
                Assert.IsFalse(payCost.Result);
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1));
                Assert.AreEqual(markers, source.Counters["时间标志"]);
                Assert.AreEqual(Script.Enums.CardZone.Graveyard, spell.CurrentZone);
                Assert.IsTrue(game.TurnManager.EstablishAsset(1, asset.UID), "取消后可继续合法行动");
            }

            [Scenario("SCN-WM045-NETWORK-SHUFFLE-PRESENTATION")]
            public void TestGuiWM045_原序和变序都聚拢并分散匿名卡背()
            {
                // 【2026-12-08·WM045】两条前置分支都要覆盖（工单："覆盖原序与换序、原已暗藏的牌"）：
                //  · preCovert=false ⇒ 两张**正面**实卡，本卡效果把它们翻成暗藏者后洗混（用户实测的形态）；
                //  · preCovert=true  ⇒ 两张**本来就暗藏**，洗混不改朝向（旧用例唯一覆盖的那条）。
                foreach (int viewer in new[] { 1, 2 })
                foreach (bool preCovert in new[] { false, true })
                {
                    using var rig = StartRig();
                    Assert.IsTrue(rig.Arena.SwitchViewSeat(viewer));
                    AdvanceToFirstTurn(rig);
                    var game = rig.Host.Game;
                    BtFixture.Action(game);
                    var character = JzWmFixture.Load("JC", "JC125_wuzhiluren");
                    var first = JzWmFixture.Field(game, character);
                    var second = JzWmFixture.Field(game, character);
                    var other = JzWmFixture.Field(game, character, 2);
                    other.SetCovert(true);                       // 对手的单张：永远不参与本组
                    if (preCovert) { first.SetCovert(true); second.SetCovert(true); }
                    var plan = BtFixture.Hand(game, "WM045_jihuaxinzhixu");
                    foreach (var requirement in plan.PlayerTemplate.ColorLoyaltyRequirements)
                        for (int n = 0; n < requirement.Amount; n++) JzWmFixture.Asset(game, 1, requirement.Color);
                    game.PlayerManager.GrantTemporaryMana(1, 20);
                    var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                    CouncilMarks.Add(council, game.CardManager, CouncilMarks.Secret);
                    Assert.IsTrue(game.TurnManager.PlayCard(1, plan.UID, targetCardUid: council.UID, playFaceDown: true));
                    JzWmFixture.Settle(game);
                    BtFixture.Action(game);
                    rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(first.UID) != null
                        && rig.Arena.CardUIForTest(second.UID) != null && rig.Arena.CardUIForTest(other.UID) != null, 15000));
                    game.EffectEngine.CovertShuffleRng = new WmFeedbackD5Tests.FixedShuffleRng { Identity = viewer == 1 };
                    for (int step = 1; step <= 3; step++)
                        Assert.IsTrue(game.TurnManager.AdvancePlan(1, plan.UID, out var error), error);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    {
                        var order = FindWindow<OnlineTriggerOrderWindow>(rig.Arena);
                        if (order?.Visible == true) order.AllEnterButton?.EmitSignal(BaseButton.SignalName.Pressed);
                        return game.StackManager.Top?.SourceCardUid == plan.UID && !game.TurnManager.IsAtomicLocked;
                    }, 15000));
                    if (rig.Arena.ViewSeatForTest != viewer) Assert.IsTrue(rig.Arena.SwitchViewSeat(viewer));
                    PumpArena(rig.Arena, 100);
                    float previousOrder = rig.Arena.CardUIForTest(first.UID).GlobalPosition.X
                        - rig.Arena.CardUIForTest(second.UID).GlobalPosition.X;
                    Assert.AreNotEqual(0f, previousOrder);
                    JzWmFixture.Invoke(game, "ResolveStackTop");

                    GhostCard[] Ghosts() => rig.Arena.FindChildren("*", "", true, false).OfType<GhostCard>()
                        .Where(g => !g.IsQueuedForDeletion()).ToArray();
                    // 【WM045·用户报障】"客户端探针在匿名牌背聚拢前已观测到洗后的排列"。
                    // 判据取在**同一帧内**（快照已应用、匿名动画尚未起播），不靠逐帧采样时机：
                    //  ① 洗混前的旧槽位已按公布张数抓齐（0 ＝没抓 ⇒ 动画会从洗后的新排列起播）；
                    //  ② 此刻本组两张原节点必须**不可见** —— 否则玩家先看到"牌自己滑到新槽位"，
                    //     再看到匿名卡背聚拢，等于把洗后的映射直接公开（正是报障的形态）；
                    //  ③ 其它控制者的暗藏者不参与本组，不得被顺手藏掉。
                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => rig.Arena.CovertShuffleAppliedVisibleForTest != null, 15000),
                        "洗混快照应已应用，并留下「应用后／起播前」这一帧的观测值");
                    Assert.AreEqual(2, rig.Arena.FrozenCovertShuffleSlotsForTest(first.ZoneDetailId, 1),
                        "洗混前必须按公布张数抓齐旧视觉槽位");
                    var appliedVisible = rig.Arena.CovertShuffleAppliedVisibleForTest;
                    Assert.IsTrue(appliedVisible.ContainsKey(first.UID) && appliedVisible.ContainsKey(second.UID),
                        "本组两张都应落在观测范围内");
                    Assert.IsFalse(appliedVisible[first.UID],
                        "匿名聚拢起播前，原节点不得提前显示在洗后的新槽位");
                    Assert.IsFalse(appliedVisible[second.UID],
                        "匿名聚拢起播前，原节点不得提前显示在洗后的新槽位");
                    Assert.IsFalse(appliedVisible.ContainsKey(other.UID), "其他控制者的暗藏者不参与本组");

                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => Ghosts().Length == 2, 15000));
                    var ghosts = Ghosts();
                    Assert.IsTrue(ghosts.All(g => !g.IsFaceUp && g.SourceStableKey == null));
                    Assert.IsTrue(rig.Arena.CardUIForTest(other.UID).IsVisibleInTree(), "其他控制者的单卡不参与");
                    float startDistance = ghosts[0].GlobalPosition.DistanceTo(ghosts[1].GlobalPosition);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        ghosts[0].GlobalPosition.DistanceTo(ghosts[1].GlobalPosition) < startDistance / 2, 5000),
                        "同组先聚拢");
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => Ghosts().Length == 0, 5000), "散开结束后清理匿名卡背");
                    rig.Host.PushSnapshot();
                    PumpArena(rig.Arena, 100);
                    Assert.AreEqual(0, Ghosts().Length, "同一快照事件不得重复播");
                    var areaOrder = game.ZoneManager.GetZoneCards(Script.Enums.CardZone.AreaZone, 1, first.ZoneDetailId);
                    Assert.AreEqual(viewer == 1, areaOrder.IndexOf(first) < areaOrder.IndexOf(second));
                    var firstUi = rig.Arena.CardUIForTest(first.UID);
                    var secondUi = rig.Arena.CardUIForTest(second.UID);
                    Assert.IsTrue(firstUi.IsVisibleInTree() && secondUi.IsVisibleInTree());
                    Assert.AreEqual(viewer == 1, previousOrder * (firstUi.GlobalPosition.X - secondUi.GlobalPosition.X) > 0,
                        "匿名卡背散开后，客户端卡牌顺序应与本次权威排列一致");
                }
            }
        }

        // 复用联机 GUI 夹具，XG 卡级验收可独立运行。
        public sealed class XgRoundTwoGuiTests : TestRunner
        {
            [Scenario("SCN-XG003-NETWORK-HOST-BARRIER-ONLY")]
            public void TestNetJC073_两席只在当前宿主投影屏障()
            {
                using var rig = StartRig();
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                BtFixture.Action(game);
                var character = JzWmFixture.Load("JC", "JC125_wuzhiluren");
                var first = JzWmFixture.Field(game, character);
                var next = JzWmFixture.Field(game, character, 1, 1);
                var attachment = BtFixture.Hand(game, "JC073_suzubumengwang");
                foreach (var requirement in attachment.PlayerTemplate.ColorLoyaltyRequirements)
                    for (int n = 0; n < requirement.Amount; n++)
                        JzWmFixture.Asset(game, 1, requirement.Color);
                Assert.IsTrue(game.TurnManager.PlayCard(1, attachment.UID, targetCardUid: first.UID, freePlay: true));
                JzWmFixture.Settle(game);
                ExpectBarrierOn(first.UID, next.UID);

                game.ZoneManager.AttachAndRegister(attachment, next);
                Assert.AreEqual(next.UID, attachment.AttachedTo?.UID);
                ExpectBarrierOn(next.UID, first.UID);

                void ExpectBarrierOn(string hostUid, string otherUid)
                {
                    rig.Host.PushSnapshot();
                    foreach (IMatchClientView seat in new IMatchClientView[] { rig.Launcher.Seat1, rig.Launcher.Seat2 })
                        Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        {
                            var cards = seat.ClientCardManager;
                            var projectedAttachment = cards?.GetInstance(attachment.UID);
                            return projectedAttachment?.AttachedTo?.UID == hostUid
                                && cards.GetInstance(hostUid)?.HasActiveKeyword("屏障") == true
                                && cards.GetInstance(otherUid)?.HasActiveKeyword("屏障") == false
                                && !projectedAttachment.HasActiveKeyword("屏障");
                        }, 15000), "两席的屏障都随宿主转移，捕梦网本体始终没有屏障");
                }
            }

            [Scenario("SCN-XG002-NETWORK-COPY-EFFECT-ONLY")]
            public void TestNetXG002_两席收到复制效果且不能以其为实体牌目标()
            {
                using var rig = StartRig();
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                IMatchClientView seat1 = rig.Launcher.Seat1;
                IMatchClientView seat2 = rig.Launcher.Seat2;
                BtFixture.Action(game);
                JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG002_wuxiadesuofeiya"));
                var first = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC032_xuezuzhanglao"), 2);
                var next = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC038_lieenaifuluode"), 2);
                int originalStrength = first.CurrentStrength;
                int newTargetStrength = next.CurrentStrength;
                int newTargetStars = next.CurrentPower;
                Assert.IsTrue(newTargetStars > 0, "前置：重选目标带印刷黑星");
                var ritual = BtFixture.Hand(game, "JC106_jiushenmiyi");
                var counterTemplate = JzWmFixture.Load("XQ", "XQ004_mochuxianshi");
                var counter = game.CardManager.CreateCardInstance(counterTemplate, 2);
                game.ZoneManager.MoveToHand(counter, 2);
                game.PlayerManager.GrantTemporaryMana(2, 10);
                foreach (var card in new[] { ritual, counter })
                {
                    foreach (var requirement in card.PlayerTemplate.ColorLoyaltyRequirements)
                        for (int n = 0; n < requirement.Amount; n++)
                            JzWmFixture.Asset(game, card.OwnerId, requirement.Color);
                    foreach (var requirement in card.PlayerTemplate.DomainLoyaltyRequirements)
                        for (int n = 0; n < requirement.Amount; n++)
                            JzWmFixture.Asset(game, card.OwnerId, Script.Enums.CardColor.Gray, requirement.Domain);
                }
                Assert.IsTrue(game.TurnManager.PlayCard(1, ritual.UID, targetCardUid: first.UID, freePlay: true));
                Answer(ChoiceRequest.Kind.SelectTriggerOrder, null);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !game.TurnManager.IsAtomicLocked
                    && game.StackManager.Top?.EffectDataEffect?.EffectId == "XG002_2_CopyPlayedSpell", 15000),
                    "索菲娅的触发排序答复后应入栈并释放原子锁");
                game.TurnManager.PriorityPlayerId = 2;
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => seat2.LastSnapshot?.View?.PlayTargets.Any(t =>
                    t.SourceUid == counter.UID && t.TargetUids.Contains(ritual.UID)) == true, 15000),
                    "原法术是抹除现实的合法目标");
                Assert.IsTrue(game.TurnManager.PlayCard(2, counter.UID, targetCardUid: ritual.UID, freePlay: true),
                    $"抹除现实应能响应原法术：{game.TurnManager.LastPlayDenyReason}");
                JzWmFixture.Invoke(game, "ResolveStackTop");
                Assert.AreEqual(Script.Enums.CardZone.Graveyard, ritual.CurrentZone);

                JzWmFixture.Invoke(game, "ResolveStackTop");
                Answer(Script.Net.ChoiceRequest.Kind.ForceChoice, EffectEngine.DirectAskYesUid);
                Answer(Script.Net.ChoiceRequest.Kind.SelectTarget, next.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Top?.TargetCardUid == next.UID, 15000),
                    "重选完成后应产生指向新目标的复制效果");
                var copy = game.StackManager.Top;
                Assert.IsFalse(copy.IsCard);
                var secondCounter = game.CardManager.CreateCardInstance(counterTemplate, 2);
                game.ZoneManager.MoveToHand(secondCounter, 2);
                game.TurnManager.PriorityPlayerId = 2;
                rig.Host.PushSnapshot();
                foreach (var seat in new[] { seat1, seat2 })
                {
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        seat.ClientStackManager?.Entries.Any(e => !e.IsCard && e.Targets.Any(t => t.CardUid == next.UID)) == true, 15000),
                        "原法术已被终止，两席仍可见指向重选目标的复制效果");
                    Assert.IsFalse(seat.LastSnapshot.Zones.Any(z => z.Zone == Script.Enums.CardZone.Stack),
                        "复制效果没有实体堆叠卡");
                }
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => seat2.LastSnapshot?.Zones.Any(z => z.Uid == secondCounter.UID
                    && z.Zone == Script.Enums.CardZone.Hand) == true, 15000), "取目标投影必须与第二张抹除现实同一快照");
                Assert.IsFalse(seat2.LastSnapshot.View.PlayTargets.Any(t => t.SourceUid == secondCounter.UID
                    && t.TargetUids.Contains(copy.SourceCardUid)), "复制效果没有进入抹除现实的候选");
                Assert.IsFalse(game.TurnManager.PlayCard(2, secondCounter.UID, targetCardUid: copy.SourceCardUid, freePlay: true));
                JzWmFixture.Settle(game);
                Assert.AreEqual(originalStrength, first.CurrentStrength, "被终止的原法术不改变原目标");
                Assert.AreEqual(newTargetStrength + newTargetStars, next.CurrentStrength, "复制效果把重选目标原有的黑星换算为黑刀");
                Assert.AreEqual(0, next.CurrentPower, "被换算的黑星不能同时保留");

                void Answer(Script.Net.ChoiceRequest.Kind kind, string uid)
                {
                    ChoiceRequest request = null;
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    {
                        request = rig.Host.Gateway.PeekPendingRequest(1);
                        return request?.RequestKind == kind;
                    }, 15000), $"玩家1应收到 {kind} 请求");
                    Assert.IsNull(rig.Host.Gateway.PeekPendingRequest(2));
                    var answer = new ChoiceResult { RequestId = request.RequestId, SelectedUid = uid };
                    if (kind == ChoiceRequest.Kind.SelectTriggerOrder) answer.SelectedIndices.Add(0);
                    seat1.SendChoiceResult(answer);
                }
            }

            [Scenario("SCN-XG044-NETWORK-GUARD-DAMAGE")]
            public void TestNetXG044_攻击席分配护卫伤害且两席同步街垒离场()
            {
                using var rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(2));
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                BtFixture.Action(game);
                string area = JzWmFixture.Area(game, 1);
                var barricade = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", "XG044_jielei"), 1);
                game.ZoneManager.MoveToHand(barricade, 1);
                Assert.IsTrue(game.TurnManager.PlayCard(1, barricade.UID, area, freePlay: true));
                JzWmFixture.Settle(game);
                JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC014_gongluqishi"), 2, 1);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(barricade.UID) != null, 15000));

                var battle = game.TurnManager.ResolveEffectBattleAsync(area);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindWindow<OnlineStrengthWindow>(rig.Arena)?.Visible == true, 15000));
                var request = rig.Host.Gateway.PeekPendingRequest(2);
                Assert.AreEqual(ChoiceRequest.Kind.CombatStrength, request?.RequestKind);
                Assert.IsNull(rig.Host.Gateway.PeekPendingRequest(1), "分配窗口仅发给胜方");
                Assert.AreEqual(2, request.Amount);
                int index = request.OptionUids.IndexOf(barricade.UID);
                Assert.IsTrue(index >= 0);
                Assert.AreEqual(2, request.GuardAmounts[index]);
                var window = FindWindow<OnlineStrengthWindow>(rig.Arena);
                var cardUI = rig.Arena.CardUIForTest(barricade.UID);
                // 从真实窗口的卡面分配处理器开始，确认与结果均经联机链路。
                Assert.IsTrue(window.TryAllocate(cardUI, 1));
                Assert.IsTrue(window.TryAllocate(cardUI, 1));
                var confirm = ButtonsOf(window).Single(b => b.Text.Contains("确认"));
                Assert.IsFalse(confirm.Disabled);
                confirm.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => battle.IsCompleted, 15000));
                Assert.IsTrue(battle.Result);
                Assert.AreEqual(Script.Enums.CardZone.Graveyard, barricade.CurrentZone);
                rig.Host.PushSnapshot();
                foreach (IMatchClientView seat in new IMatchClientView[] { rig.Launcher.Seat1, rig.Launcher.Seat2 })
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => seat.LastSnapshot?.Zones.Any(z =>
                        z.Uid == barricade.UID && z.Zone == Script.Enums.CardZone.Graveyard) == true, 15000),
                        "双方客户端都收到街垒因伤害进入墓地");
            }

            [Scenario("SCN-XG019-NETWORK-AREA-AND-TWO-COVERT-TARGETS")]
            public void TestGuiXG019_联机实点共用地区和两张暗藏者并在两席生成箭头引用()
            {
                var rig = StartRig();
                try
                {
                    Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                    AdvanceToFirstTurn(rig);
                    var game = rig.Host.Game;
                    BtFixture.Action(game);
                    string area = game.AreaManager.GetOrderedAreaUids().First();
                    var template = JzWmFixture.Load("JC", "JC125_wuzhiluren");
                    var first = game.CardManager.CreateCardInstance(template, 1);
                    var second = game.CardManager.CreateCardInstance(template, 2);
                    foreach (var card in new[] { first, second })
                    {
                        game.ZoneManager.MoveToArea(card, area, card.OwnerId);
                        card.SetCovert(true);
                    }
                    CouncilMarks.Add(game.ZoneManager, game.CardManager, 2, CouncilMarks.Exposed, 2);
                    var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", "XG019_qianghuotanpan"), 1);
                    game.ZoneManager.MoveToHand(spell, 1);
                    var grayAsset = JzWmFixture.Load("JC", "JC057_jiankongyuan");
                    for (int i = 0; i < 2; i++)
                        game.ZoneManager.MoveToAsset(game.CardManager.CreateCardInstance(grayAsset, 1), 1);
                    Assert.IsTrue(game.PlayerManager.CanPayLoyalty(1, spell.PlayerTemplate), "前置：枪火谈判的灰色忠诚已满足");
                    rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(first.UID) != null
                        && rig.Arena.CardUIForTest(second.UID) != null, 15000));

                    var play = game.TurnManager.PlayModeCardAsync(1, spell.UID, freePlay: true);
                    var areaSlot = rig.Arena.AreaSlotForTest(area);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => areaSlot.IsTargetSelectable, 15000));
                    GuiInputDriver.Click(rig.Arena, areaSlot.GetGlobalRect().GetCenter(), MouseButton.Left);

                    foreach (var card in new[] { first, second })
                    {
                        var ui = rig.Arena.CardUIForTest(card.UID);
                        Assert.IsTrue(PumpUntilArena(rig.Arena, () => ui.IsTargetHighlighted, 15000));
                        var window = FindWindow<TargetSelectionWindow>(rig.Arena);
                        Assert.IsNotNull(window);
                        PumpCardToTarget(ui);
                        Assert.IsTrue(ClickFieldCardOutsideWindow(rig.Arena, ui, new Rect2(window.Position, window.Size)));
                    }

                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => play.IsCompleted, 15000));
                    Assert.IsTrue(play.Result, "两次选择成功回包后枪火谈判应正式入栈");
                    rig.Host.PushSnapshot();
                    for (int seat = 1; seat <= 2; seat++)
                    {
                        IMatchClientView view = seat == 1 ? rig.Launcher.Seat1 : rig.Launcher.Seat2;
                        Script.Game.Entities.StackEntry entry = null;
                        Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        {
                            entry = view.ClientStackManager?.Entries.SingleOrDefault(e => e.SourceCardUid == spell.UID);
                            return entry != null;
                        }, 15000));
                        Assert.IsTrue(entry.Targets.Any(t => t.AreaUid == area));
                        Assert.IsTrue(entry.Targets.Where(t => !string.IsNullOrEmpty(t.CardUid)).Select(t => t.CardUid)
                            .ToHashSet().SetEquals(new[] { first.UID, second.UID }));
                        Assert.IsTrue(rig.Arena.SwitchViewSeat(seat));
                        Assert.IsTrue(PumpUntilArena(rig.Arena,
                            () => entry.Targets.All(t => rig.Arena.ResolveStackTargetCenterForTest(t).HasValue), 15000),
                            $"座位 {seat} 的堆叠箭头必须能在共用地区和两张暗藏者上找到落点");
                    }
                }
                finally
                {
                    rig.Dispose();
                }
            }

            [Scenario("SCN-XG041-NETWORK-ALLOCATION-CANCEL-WITHOUT-COST")]
            public void TestGuiXG041_真实联机费用分配窗点取消并释放锁()
            {
                var rig = StartRig();
                try
                {
                    Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                    AdvanceToFirstTurn(rig);
                    var game = rig.Host.Game;
                    BtFixture.Action(game);
                    string area = game.AreaManager.GetOrderedAreaUids().First();
                    var contributor = game.CardManager.CreateCardInstance(JzWmFixture.Load("JC", "JC125_wuzhiluren"), 1);
                    game.ZoneManager.MoveToArea(contributor, area, 1);
                    game.CardManager.AddCounter(contributor, "时间标志", 2);
                    var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", "XG041_yushiqingling"), 1);
                    game.ZoneManager.MoveToHand(spell, 1);
                    game.PlayerManager.GrantTemporaryMana(1, 10);
                    int mana = game.PlayerManager.GetAvailableMana(1);
                    int stackBefore = game.StackManager.Entries.Count;
                    rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(contributor.UID) != null, 15000));

                    var play = game.TurnManager.PlayWithExtraCostAsync(1, spell.UID, null, null);
                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => FindWindow<TargetSelectionWindow>(rig.Arena)?.Visible == true, 15000));
                    var request = rig.Host.Gateway.PeekPendingRequest(1);
                    Assert.AreEqual(ChoiceRequest.Kind.SelectActivationCost, request?.RequestKind);
                    Assert.IsTrue(request.IsTimeMarkerCost);
                    Assert.AreEqual(spell.UID, request.SourceUid);
                    Assert.IsNull(rig.Host.Gateway.PeekPendingRequest(2), "费用只交给发动席");
                    var panel = FindWindow<TargetSelectionWindow>(rig.Arena);
                    Assert.IsTrue(panel.ConfirmButton.Disabled, "XG041 至少移除一个");
                    var ui = WaitForHighlightedFieldCard(rig.Arena, area, contributor.UID);
                    var center = ui.GetVisualGlobalRect().GetCenter();
                    Assert.AreEqual(contributor.UID, rig.Arena.FieldCardHitProbeForTest(center));
                    GuiInputDriver.Click(rig.Arena, center, MouseButton.Left);
                    Assert.IsFalse(panel.ConfirmButton.Disabled, "选择一个后可确认");
                    GuiInputDriver.Click(rig.Arena, center, MouseButton.Right);
                    Assert.IsTrue(panel.ConfirmButton.Disabled, "撤回后不可确认");
                    GuiInputDriver.Click(rig.Arena, center, MouseButton.Left);
                    ButtonsOf(panel).Single(b => b.Visible && b.Text.Contains("取消")).EmitSignal(BaseButton.SignalName.Pressed);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => play.IsCompleted, 15000));
                    Assert.IsFalse(play.Result);
                    Assert.AreEqual(0, rig.Host.Gateway.PendingCount(1));
                    Assert.IsFalse(game.TurnManager.IsAtomicLocked);
                    Assert.AreEqual(stackBefore, game.StackManager.Entries.Count);
                    Assert.AreEqual(mana, game.PlayerManager.GetAvailableMana(1));
                    Assert.AreEqual(2, contributor.Counters["时间标志"]);
                    Assert.AreEqual(Script.Enums.CardZone.Hand, spell.CurrentZone);
                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => !panel.Visible, 15000));
                }
                finally
                {
                    rig.Dispose();
                }
            }

        }

        /// <summary>把一张手牌 UI 用真实鼠标事件拖到「己方争夺区半区」并松手（与 `TestDragToPlay` 同款）。</summary>
        private static void DragCardToOwnArea(Rig rig, CardUI ui, string areaUid)
        {
            var slot = rig.Arena.AreaSlotForTest(areaUid);
            Assert.IsTrue(slot != null, "地区应有槽位节点");
            // 角色卡必须落在**己方争夺区半区**（`FindOwnAreaUidAt` 只认它），不能落在槽中心。
            Assert.IsTrue(TryDragHandCardOnce(rig, ui.Instance.UID, areaUid, pumpAfter: false,
                    dropAt: rig.Arena.OwnAreaHalfCenterForTest(areaUid)),
                "按下手牌后应进入拖拽态");
            Assert.IsFalse(ui.IsDragging, "松手后应结束拖拽态");
        }

        /// <summary>
        /// 按 UID 取手牌、按下并拖到指定坐标松手。返回是否进入拖拽态。
        ///
        /// 与 `DragCardToOwnArea` 的区别：那个是"必须拖得动"的布景前提，拖不动就红；
        /// 这个用于**锁占用期**——本地模态会先把拖拽吞掉，`IsDragging` 压根起不来，
        /// 而"起不来"正是被测行为本身，不能用 `Assert.IsTrue` 把它变成红。
        /// 出口处清理仍处于拖拽中的手牌。
        /// </summary>
        private static bool TryDragHandCardOnce(Rig rig, string uid, string areaUid, bool pumpAfter = true,
            Vector2? dropAt = null, string expectedFieldHit = null)
        {
            var ui = rig.Arena.CardUIForTest(uid);
            Assert.IsTrue(ui != null, $"手牌 {uid} 应有 UI 才能拖");
            // 手牌是扇形叠放的：重排动画没收敛时，卡面中心可能还压在邻卡下面，
            // 按下事件会按位置路由到**最上层**那张（不是我们要拖的这张）。
            PumpCardToTarget(ui);
            // 默认落在该地区槽的中心（不是己方半区）：`TryDragHandCardOnce` 也服务于
            // "目标在结算期才选"的事务卡，它们对落点没有要求，只需要**别落在手牌区**
            // （`OnLocalHandCardDragEnded` 第一段看到落点在手牌区就按"取消出牌"收尾）。
            var to = dropAt ?? rig.Arena.AreaSlotForTest(areaUid)?.GetGlobalRect().GetCenter() ?? Vector2.Zero;
            Assert.IsFalse(to == Vector2.Zero, "拖拽落点应有效");

            var from = ui.GetVisualGlobalRect().GetCenter();
            var originalPosition = ui.GlobalPosition;
            int originalIndex = ui.GetIndex();
            var vp = ui.GetViewport();
            vp.PushInput(new InputEventMouseMotion { Position = from, GlobalPosition = from }, true);
            vp.PushInput(new InputEventMouseButton
            {
                Position = from, GlobalPosition = from, ButtonIndex = MouseButton.Left, Pressed = true,
            }, true);
            bool started = ui.IsDragging;
            if (started)
            {
                vp.PushInput(new InputEventMouseMotion
                {
                    Position = to, GlobalPosition = to, ButtonMask = MouseButtonMask.Left,
                }, true);
                if (ui.UsesHandTargetArrow)
                {
                    ui._Process(1d / 60d);
                    Assert.AreEqual(originalPosition, ui.GlobalPosition, "瞄准期间手牌留在原位");
                    Assert.AreEqual(originalIndex, ui.GetIndex(), "瞄准期间手牌叠放顺序保持不变");
                }
                else
                {
                    // 核心区卡仍跟随实时鼠标，headless 用视觉位置模拟这一帧。
                    ui.GlobalPosition = to;
                }
                if (expectedFieldHit != null)
                {
                    Assert.AreEqual(expectedFieldHit, rig.Arena.FieldCardHitProbeForTest(to),
                        "松手前按生产命中判定核对箭头指向的位置");
                }
                vp.PushInput(new InputEventMouseButton
                {
                    Position = to, GlobalPosition = to, ButtonIndex = MouseButton.Left, Pressed = false,
                }, true);
            }
            if (ui.IsDragging) ui.CancelDrag();
            Godot.GD.Print($"[GUI 拖拽诊断] {uid} 起拖={started} 落点={to} "
                + $"卡实际中心={(GodotObject.IsInstanceValid(ui) ? ui.GetVisualGlobalRect().GetCenter().ToString() : "已释放")}");
            if (pumpAfter) PumpArena(rig.Arena, 200);
            return started;
        }

        // ==================== 用例㉕：F1/F2 切视角后 XQ022 高亮跟随行动权 ====================

        /// <summary>
        /// 【2026-11-17 用户实报第 1 条】"单人模式下 F1/F2 切换视角后不会更新 XQ022 的高亮显示"。
        ///
        /// <para>高亮来源是服务端投影 `GameViewSnap.ActivatableUids`（`ArenaOl.IsActivatableForClient`），
        /// 而投影是**逐座位**生成的。修前可发动判定恒按 `PriorityPlayerId` 算 ⇒ 优先权在 P1 时，
        /// P2 那份投影也含 P1 的 XQ022 ⇒ 切到 P2 视角仍然绿框（看上去"切视角没更新"），
        /// 但 P2 按下去根本不能发动。本用例读 `CardUI.CanActivate`（`SetActivatableHighlight` 的落点）
        /// 逐视角断言，并让行动权翻转一次作对照。</para>
        /// </summary>
        public void TestGuiXQ022_切视角后高亮跟随行动权()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切到 P1 视角");
                AdvanceToFirstTurn(rig);

                var game = rig.Host.Game;
                var areas = game.AreaManager.GetOrderedAreaUids();
                Assert.IsTrue(areas.Count > 0, "服务端应至少有一个地区");

                Cards.Effects.AllEffects.RegisterAll();
                var tmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/XQ/XQ022_zhouyiyuanbeilunxiensi.tres");
                Assert.IsNotNull(tmpl, "XQ022 资源应可加载");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);
                var boss = game.CardManager.CreateCardInstance(tmpl, 1);
                game.ZoneManager.MoveToArea(boss, areas[0], 1);
                Assert.IsFalse(boss.IsTapped, "前置：XQ022 未横置");

                // 双方都够付『行动②』：只有费用不足时"不可发动"才会由费用而非行动权解释
                game.PlayerManager.GrantTemporaryMana(1, 6);
                game.PlayerManager.GrantTemporaryMana(2, 6);
                game.TurnManager.FirstPlayerId = 1;
                game.TurnManager.PriorityPlayerId = 1;
                game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);

                var p1Ui = rig.Arena.CardUIForTest(boss.UID);
                Assert.IsNotNull(p1Ui, "P1 视角应能取到 XQ022 的卡面");
                Assert.IsTrue(p1Ui.CanActivate, "★行动权在 P1 ⇒ P1 视角必须高亮");

                Assert.IsTrue(rig.Arena.SwitchViewSeat(2), "应能切到 P2 视角");
                PumpArena(rig.Arena, 400);
                var p2Ui = rig.Arena.CardUIForTest(boss.UID);
                Assert.IsNotNull(p2Ui, "P2 视角也应看到这张卡（场上公开）");
                Assert.IsFalse(p2Ui.CanActivate,
                    "★行动权在 P1 ⇒ P2 视角**不得**高亮（他此刻不能发动；修前两边都亮 ⇒ 被读成『切视角没更新』）");

                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切回 P1 视角");
                PumpArena(rig.Arena, 400);
                Assert.IsTrue(rig.Arena.CardUIForTest(boss.UID).CanActivate, "切回 P1 仍应高亮");

                // 行动权翻转 ⇒ 两个视角一起翻（证明高亮跟的是"谁有行动权"，不是"谁在看"）
                game.TurnManager.PriorityPlayerId = 2;
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);
                Assert.IsFalse(rig.Arena.CardUIForTest(boss.UID).CanActivate,
                    "行动权转给 P2 ⇒ P1 视角不再高亮");
                Assert.IsTrue(rig.Arena.SwitchViewSeat(2), "应能切到 P2 视角");
                PumpArena(rig.Arena, 400);
                Assert.IsTrue(rig.Arena.CardUIForTest(boss.UID).CanActivate,
                    "★行动权在 P2 ⇒ P2 视角必须高亮（『双方玩家都能够发动』此时才成立）");
            }
            finally
            {
                rig?.Dispose();
            }
        }

        // ==================== 用例㉖：P2 无行动权时双击 XQ022 不得把视角跳到 P1 ====================

        /// <summary>
        /// 【2026-11-17 用户实报第 1 条后半段】"P2 没有行动权的时候可以从 P2 视角双击
        /// 直接切换到 P1 视角"。
        ///
        /// <para>修前链路：P2 双击 → 客户端放行（`HasBothSidesActivateAbility`）→ 上行激活意图 →
        /// 服务端把"发动者"取成 `PriorityPlayerId`(P1) → 模式窗发给 P1 →
        /// 单机热座的"答者≠视角 ⇒ 自动切到答者"把画面切到 P1（`ArenaOl.OnClientChoiceRequest`）。</para>
        ///
        /// <para>修后：服务端在路由层按**已认证请求者**判权（P2 无行动权 ⇒ 拒，不发任何决策窗），
        /// 客户端收不到请求 ⇒ 视角留在 P2；卡状态、双方费用、堆叠都不变。</para>
        /// </summary>
        public void TestGuiXQ022_P2无行动权双击不跳视角也不代发动()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切到 P1 视角");
                AdvanceToFirstTurn(rig);

                var game = rig.Host.Game;
                var areas = game.AreaManager.GetOrderedAreaUids();
                Cards.Effects.AllEffects.RegisterAll();
                var tmpl = ResourceLoader.Load<Script.Data.Cards.PlayerCardData>(
                    "res://Cards/Data/PlayerCards/XQ/XQ022_zhouyiyuanbeilunxiensi.tres");
                Assert.IsNotNull(tmpl, "XQ022 资源应可加载");
                Script.Data.Effects.CardEffectFactory.EnsureEffects(tmpl);
                var boss = game.CardManager.CreateCardInstance(tmpl, 1);   // 归 P1 控制
                game.ZoneManager.MoveToArea(boss, areas[0], 1);
                game.PlayerManager.GrantTemporaryMana(1, 6);
                game.PlayerManager.GrantTemporaryMana(2, 6);
                game.TurnManager.FirstPlayerId = 1;
                game.TurnManager.PriorityPlayerId = 1;                   // ★行动权在 P1（P2 没有）
                game.TurnManager.CurrentPhase = global::TurnManager.TurnPhase.ActionFirst;
                rig.Host.PushSnapshot();
                PumpArena(rig.Arena, 400);

                Assert.IsTrue(rig.Arena.SwitchViewSeat(2), "应能切到 P2 视角（热座：双方两条会话都在）");
                PumpArena(rig.Arena, 400);
                Assert.AreEqual(2, rig.Arena.ViewSeatForTest, "前置：当前视角＝P2");

                var ui = rig.Arena.CardUIForTest(boss.UID);
                Assert.IsNotNull(ui, "P2 视角应能看到 P1 的 XQ022（场上公开）");
                PumpCardToTarget(ui);
                Assert.IsTrue(ui.IsFaceUp, "争夺区正面角色应显示正面");
                var center = ui.GetVisualGlobalRect().GetCenter();
                var hovered = GuiInputDriver.HoveredControl(rig.Arena, center);
                Assert.IsTrue(ReferenceEquals(hovered, ui),
                    "双击坐标必须命中该卡（否则测出来的『没反应』是坐标问题）");

                int manaP2Before = game.PlayerManager.GetAvailableMana(2);
                int stackBefore = game.StackManager.Entries.Count;
                int dblBefore = rig.Arena.AttachDoubleClickCountForTest;
                int pendingBefore = rig.Host.Gateway.PendingCount(1) + rig.Host.Gateway.PendingCount(2);

                var dblEvt = new InputEventMouseButton
                {
                    Position = center, GlobalPosition = center,
                    ButtonIndex = MouseButton.Left, Pressed = true, DoubleClick = true,
                };
                ui.EmitSignal(Control.SignalName.GuiInput, dblEvt);
                PumpArena(rig.Arena, 600);

                Assert.IsTrue(rig.Arena.AttachDoubleClickCountForTest > dblBefore,
                    "前置：双击事件必须真的进了 `CardUI._GuiInput` 的激活分支");

                // ★ 第一判据＝用户看到的现象本身：视角不许动。
                //   修前链路已在 logs/neg-gui5.txt 逐行留痕：
                //     双击 → 上行 ActivateAbility → 服务端接管（发动者=玩家1，而请求者是 P2）
                //     → 「决策请求答者 P1 ≠ 当前视角 P2 → 自动切到 P1」→「视角切换 → P1」。
                Assert.AreEqual(2, rig.Arena.ViewSeatForTest,
                    "★视角必须留在 P2（修前：服务端把模式窗发给 P1 ⇒ 热座自动切视角 ⇒ 画面跳到 P1）");
                Assert.AreEqual(pendingBefore, rig.Host.Gateway.PendingCount(1) + rig.Host.Gateway.PendingCount(2),
                    "★不得给任何人下发决策窗（尤其不得把模式窗发给 P1）");
                Assert.AreEqual(stackBefore, game.StackManager.Entries.Count, "不得入堆叠");
                Assert.AreEqual(manaP2Before, game.PlayerManager.GetAvailableMana(2), "P2 不得被扣费");
                Assert.IsFalse(boss.IsTapped, "卡状态不得改变（P2 没有行动权，不能替 P1 横置这张卡）");

                // 修后客户端走的是"置灰面板"分支（不直接上行意图）；修前走的是"单能力直接上行"，
                // 此时根本没有面板。所以面板只作为**附加**判据，不作为不变式。
                var win = FindWindow<OnlineActivationChoiceWindow>(rig.Arena);
                if (win != null)
                {
                    Button abilityBtn = null;
                    foreach (var b in ButtonsOf(win))
                        if (b.Text != null && b.Text.Contains("横置")) abilityBtn = b;
                    Assert.IsNotNull(abilityBtn, "面板里应有『横置州议员贝伦·希恩斯』这一项");
                    Assert.IsTrue(abilityBtn.Disabled, "★P2 没有行动权 ⇒ 该项必须置灰");

                    abilityBtn.EmitSignal(BaseButton.SignalName.Pressed);   // 硬按（模拟玩家点击）
                    PumpArena(rig.Arena, 600);
                    Assert.AreEqual(2, rig.Arena.ViewSeatForTest, "★硬按置灰项后视角仍须留在 P2");
                    Assert.AreEqual(pendingBefore,
                        rig.Host.Gateway.PendingCount(1) + rig.Host.Gateway.PendingCount(2),
                        "★硬按置灰项不得下发任何决策窗");
                    Assert.AreEqual(stackBefore, game.StackManager.Entries.Count, "硬按置灰项不得入堆叠");
                    Assert.AreEqual(manaP2Before, game.PlayerManager.GetAvailableMana(2), "硬按置灰项不得扣费");
                    Assert.IsFalse(boss.IsTapped, "硬按置灰项不得改变卡状态");
                }
            }
            finally
            {
                rig?.Dispose();
            }
        }

    // ==================== 【WM 对局反馈·S01】计划双击：推进 vs 快速行动 ====================

    /// <summary>
    /// 【S01·2026-12-03】真实 WM092「计划：神秘学研究」在同一个双击入口有**两条都合法**的手势：
    ///  · 标准行动能力「推进」（付 1 费、放 1 枚推进标志、不入堆叠、不可响应）；
    ///  · 卡面声明的「快速行动，牺牲计划：神秘学研究：…」（`AttachmentActivated`）。
    ///
    /// 旧实现只要"可推进"就立刻提交推进并 `return true`，**快速行动那条永远没有入口**——
    /// 玩家反馈的"快速行动点了没反应"就是这个。核查结论（文档 S01）要求：两项均合法时列出两条，
    /// 取消零提交；只有一项合法时验证另一项不可执行。
    ///
    /// 本套件用半注入（headless 下鼠标恒 (0,0)，悬停浮层不可注入 ⇒ 直调浮层双击出口），
    /// 其余全真实：服务端座位投影 → 客户端分派 → 二选一窗 → 真实按钮 `Pressed` → 上行意图 → 服务端结算。
    /// </summary>
    public sealed class WmPlanGestureGuiTests : TestRunner
    {
        [Scenario("SCN-WM-S01-PLAN-GESTURE-CHOICE")]
        public void TestGuiS01_推进与快速行动并列时二选一且取消零提交()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                var tm = game.TurnManager;

                // 步骤归属必须真实（S02 门禁）：先手 P1 的步骤是 ActionFirst，ActionSecond 归后手。
                tm.FirstPlayerId = 1;
                tm.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
                tm.PriorityPlayerId = 1;

                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                Assert.IsNotNull(council, "前置：玩家1 应有秘社");
                var tmpl = JzWmFixture.Load("WM", "WM092_jihuashenmixueyanjiu");
                Assert.IsTrue(tmpl.CanAdvance, "前置：WM092 卡面声明「可推进」");
                var plan = game.CardManager.CreateCardInstance(tmpl, 1);
                game.ZoneManager.AttachAndRegister(plan, council);
                game.PlayerManager.GrantTemporaryMana(1, 3);

                Assert.IsTrue(rig.Arena.SwitchViewSeat(1), "应能切到玩家1 的视角");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !tm.IsAtomicLocked, 15000),
                    "前置：原子锁应已释放（锁内不生成资格投影）");

                // 客户端投影可能被随后的锁内快照覆盖 ⇒ 反复重推直到读到资格
                bool ready = false;
                for (int i = 0; i < 120 && !ready; i++)
                {
                    if (!tm.IsAtomicLocked) rig.Host.PushSnapshot();
                    PumpArena(rig.Arena, 50);
                    ready = rig.Arena.AdvancePlanEligibleForTest(plan.UID)
                            && rig.Arena.CardUIForTest(plan.UID) != null;
                }
                Assert.IsTrue(ready, "前置：客户端应同时看到「可推进」与这张计划的卡面");
                Assert.IsTrue(rig.Arena.ActivatableAbilityCountForTest(plan.UID) >= 1,
                    "前置：WM092 的「快速行动」此刻应可发动（服务端投影结论，"
                    + $"实际条数={rig.Arena.ActivatableAbilityCountForTest(plan.UID)}）");

                var cue = rig.Arena.CardUIForTest(plan.UID).GetNode<Script.UI.CardGlow>("__Glow").Cue;
                Assert.AreEqual(Script.Net.ActionCue.Ready,cue.Actions & Script.Net.ActionCue.Ready);
                int Marks() => plan.Counters.TryGetValue("推进标志", out int n) ? n : 0;

                // ---------- ① 两项都合法 ⇒ 弹二选一窗，且**不提交任何东西** ----------
                int intentBefore = rig.Arena.IntentSentCountForTest;
                int manaBefore = game.PlayerManager.GetAvailableMana(1);
                rig.Arena.SimulatePileMemberActivatedForTest(plan.UID);
                PumpArena(rig.Arena, 300);

                var win = rig.Arena.PlanGestureWindowForTest;
                Assert.IsNotNull(win, "★两项都合法 ⇒ 双击必须弹二选一窗（旧实现直接提交推进）");
                Assert.IsNotNull(win.PlayButtonForTest, "窗口应有「推进」项");
                Assert.IsNotNull(win.TapButtonForTest, "窗口应有「发动能力」项");
                Assert.IsNotNull(win.CancelButtonForTest, "窗口应允许取消（零提交）");
                Assert.IsTrue(win.PlayButtonForTest.Text.Contains("推进"), "第一项文案应写明推进");
                Assert.IsTrue(win.TapButtonForTest.Text.Contains("发动"), "第二项文案应写明发动能力");
                Assert.AreEqual(intentBefore, rig.Arena.IntentSentCountForTest, "★弹窗阶段不得上行任何意图");
                Assert.AreEqual(0, Marks(), "★弹窗阶段不得放推进标志");
                Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "★弹窗阶段不得扣费");

                // ---------- ② 取消 ⇒ 零提交 ----------
                win.CancelButtonForTest.EmitSignal(BaseButton.SignalName.Pressed);
                PumpArena(rig.Arena, 300);
                Assert.IsNull(rig.Arena.PlanGestureWindowForTest, "取消后窗口应关闭并清空引用");
                Assert.AreEqual(intentBefore, rig.Arena.IntentSentCountForTest, "★取消不得上行意图");
                Assert.AreEqual(0, Marks(), "★取消不得放标志");
                Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "★取消不得扣费");
                Assert.AreEqual(Script.Enums.CardZone.AttachedZone, plan.CurrentZone, "★取消后计划仍在秘社上（没有被牺牲）");

                // ---------- ③ 重新双击 → 选「推进」⇒ 走标准行动 ----------
                rig.Arena.SimulatePileMemberActivatedForTest(plan.UID);
                PumpArena(rig.Arena, 300);
                var win2 = rig.Arena.PlanGestureWindowForTest;
                Assert.IsNotNull(win2, "重新双击应再次弹窗");
                win2.PlayButtonForTest.EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => Marks() == 1, 15000),
                    "★选「推进」⇒ 服务端应放 1 枚推进标志");
                Assert.AreEqual(PlayerIntent.Kind.AdvancePlan, rig.Arena.LastIntentKindForTest,
                    "选「推进」上行的应是 AdvancePlan 意图");
                Assert.AreEqual(manaBefore - 1, game.PlayerManager.GetAvailableMana(1), "推进付 1 点费用");
                Assert.AreEqual(Script.Enums.CardZone.AttachedZone, plan.CurrentZone, "推进不牺牲计划");

                // ---------- ④ 再双击 → 选「发动能力」⇒ 快速行动真的能走 ----------
                // 服务端要重算投影（推进后优先权/费用都变了）⇒ 先等资格回来
                bool ready2 = false;
                for (int i = 0; i < 120 && !ready2; i++)
                {
                    if (!tm.IsAtomicLocked) rig.Host.PushSnapshot();
                    PumpArena(rig.Arena, 50);
                    ready2 = rig.Arena.ActivatableAbilityCountForTest(plan.UID) >= 1;
                }
                Assert.IsTrue(ready2, "前置：推进后快速行动仍应可发动");

                rig.Arena.SimulatePileMemberActivatedForTest(plan.UID);
                PumpArena(rig.Arena, 300);
                var win3 = rig.Arena.PlanGestureWindowForTest;
                if (win3 == null)
                {
                    // 只有一条合法（推进可能因费用/窗口不可用）⇒ 不应再弹窗；这属于"仅一项合法"分支，
                    // 由本用例末尾的独立断言覆盖。此处只要求：没有弹窗时**不能静默什么都不发生**。
                    Assert.IsTrue(rig.Arena.IntentSentCountForTest > intentBefore,
                        "若只剩一条合法，双击应直接走那一条，而不是毫无反应");
                }
                else
                {
                    win3.TapButtonForTest.EmitSignal(BaseButton.SignalName.Pressed);
                    // 断言走**结果面**而不是"意图计数"：`ActivateAbility` 由 `_matchClient` 的激活通道上行，
                    // 不计入 `IntentSentCountForTest`（那条只数 `SendIntentWithSeat`）。真正的证据是
                    // 「牺牲本卡」代价真的执行了 ＋ WM092_4 真的进了堆叠。
                    Assert.IsTrue(PumpUntilArena(rig.Arena,
                            () => plan.CurrentZone == Script.Enums.CardZone.Graveyard, 15000),
                        "★选「发动能力」⇒「牺牲计划：神秘学研究」代价必须真的执行（计划进墓地）");
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Entries.Any(
                            e => e.SourceCard?.UID == plan.UID || e.StackEffect?.EffectDataRef?.EffectId == "WM092_4_NextDuelBonus"), 15000),
                        "★快速行动「WM092_4_NextDuelBonus」必须真的入堆叠（旧实现这条路没有入口）");
                    // 不在这里断言推进标志数：卡已牺牲离场，标志会随"死亡标志快照"迁移
                    //（WM092_4 的 X 正是读 `计数:死亡标志:推进标志:自身`），此时读实例 Counters 已无意义。
                    // 推进那次手势的写入已由第 ③ 段证明。
                }
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }

        /// <summary>
        /// 【S01·分支覆盖】"只有一项合法"时**不许弹窗**：弹了就等于给玩家一个必失败的选项。
        ///
        /// ① 只有推进（WM010 卡面没有任何 `AttachmentActivated/CharacterActivated` 能力）⇒ 直接推进；
        /// ② 只有能力（WM092 ＋ 堆叠非空 ⇒ 标准推进被 S02 门禁挡住，快速行动不受堆叠约束）⇒ 直接发动；
        /// ③ 两项都不合法（无费用 + 无行动权）⇒ 双击吞掉、零提交、不弹窗（保持"至少有日志"的既有语义）。
        ///
        /// 另外验 ④ 秘密计划（`SecretPlan` 背面朝上）仍可推进——卡文与 WM010 旧 FAQ 都明确
        /// "推进不需要展示卡"。
        /// </summary>
        [Scenario("SCN-WM-S01-ONLY-ONE-GESTURE")]
        public void TestGuiS01_只有一项合法时直接走那一条()
        {
            Rig rig = null;
            try
            {
                rig = StartRig();
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                var tm = game.TurnManager;
                tm.FirstPlayerId = 1;
                tm.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
                tm.PriorityPlayerId = 1;
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                game.PlayerManager.GrantTemporaryMana(1, 6);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !tm.IsAtomicLocked, 15000), "前置：原子锁已释放");

                int Marks(Script.Game.Entities.CardInstance c) => c.Counters.TryGetValue("推进标志", out int n) ? n : 0;
                bool Refresh(Script.Game.Entities.CardInstance c, Func<bool> until)
                {
                    for (int i = 0; i < 120; i++)
                    {
                        if (!tm.IsAtomicLocked) rig.Host.PushSnapshot();
                        PumpArena(rig.Arena, 50);
                        if (until()) return true;
                    }
                    return false;
                }

                // ---------- ① 只有推进：WM010（无激活类能力）⇒ 双击直推，不弹窗 ----------
                var onlyAdvance = game.CardManager.CreateCardInstance(
                    JzWmFixture.Load("WM", "WM010_jihuasaergongzhidi"), 1);
                game.ZoneManager.AttachAndRegister(onlyAdvance, council);
                Assert.IsTrue(Refresh(onlyAdvance,
                        () => rig.Arena.AdvancePlanEligibleForTest(onlyAdvance.UID)
                              && rig.Arena.CardUIForTest(onlyAdvance.UID) != null),
                    "前置：客户端应看到 WM010 可推进");
                Assert.AreEqual(0, rig.Arena.ActivatableAbilityCountForTest(onlyAdvance.UID),
                    "前置：WM010 卡面没有可发动的激活类能力");

                rig.Arena.SimulatePileMemberActivatedForTest(onlyAdvance.UID);
                PumpArena(rig.Arena, 300);
                Assert.IsNull(rig.Arena.PlanGestureWindowForTest, "★只有推进合法 ⇒ 不得弹二选一窗");
                Assert.AreEqual(PlayerIntent.Kind.AdvancePlan, rig.Arena.LastIntentKindForTest,
                    "★只有推进合法 ⇒ 直接提交推进（保留既有可达性）");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => Marks(onlyAdvance) == 1, 15000),
                    "★只有推进合法 ⇒ 推进应真的生效");

                // ---------- ④ 秘密计划（背面朝上）仍可推进 ----------
                // 用**新的一张**，不要复用上一张再 SetCovert：翻面会走 `CardInstance` 版本变化路径
                // ⇒「版本号变化 ⇒ 清空指示物」，已有推进标志会被清掉（本例只关心"推进不看朝向"）。
                var secretPlan = game.CardManager.CreateCardInstance(
                    JzWmFixture.Load("WM", "WM010_jihuasaergongzhidi"), 1);
                game.ZoneManager.AttachAndRegister(secretPlan, council);
                secretPlan.SetCovert(true);
                Assert.IsTrue(secretPlan.IsCovert, "用例前提：该计划已暗藏（背面朝上）");
                Assert.IsTrue(Refresh(secretPlan, () => rig.Arena.AdvancePlanEligibleForTest(secretPlan.UID)
                                                        && rig.Arena.CardUIForTest(secretPlan.UID) != null),
                    "★暗藏（背面朝上）的计划也必须可推进（推进不看朝向）");
                rig.Arena.SimulatePileMemberActivatedForTest(secretPlan.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => Marks(secretPlan) == 1, 15000),
                    "★秘密计划双击推进 ⇒ 放 1 枚推进标志");

                // ---------- ② 只有能力：堆叠非空挡住推进，快速行动不受影响 ----------
                var onlyAbility = game.CardManager.CreateCardInstance(
                    JzWmFixture.Load("WM", "WM092_jihuashenmixueyanjiu"), 1);
                game.ZoneManager.AttachAndRegister(onlyAbility, council);
                Assert.IsTrue(game.StackManager.Push(new Script.Game.Entities.StackEntry(1, "占位：待结算")),
                    "用例前提：造一条待结算条目");
                Assert.IsTrue(Refresh(onlyAbility, () => rig.Arena.ActivatableAbilityCountForTest(onlyAbility.UID) >= 1
                                                        && rig.Arena.CardUIForTest(onlyAbility.UID) != null),
                    "前置：WM092 的快速行动在堆叠非空时仍可发动");
                Assert.IsFalse(rig.Arena.AdvancePlanEligibleForTest(onlyAbility.UID),
                    "前置：堆叠非空 ⇒ 推进不可用（S02 门禁）");

                rig.Arena.SimulatePileMemberActivatedForTest(onlyAbility.UID);
                PumpArena(rig.Arena, 300);
                Assert.IsNull(rig.Arena.PlanGestureWindowForTest, "★只有能力合法 ⇒ 不得弹二选一窗");
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                        () => onlyAbility.CurrentZone == Script.Enums.CardZone.Graveyard, 15000),
                    "★只有能力合法 ⇒ 直接走快速行动（牺牲本卡代价执行）");

                // ---------- ③ 两项都不合法 ⇒ 零提交、不弹窗 ----------
                game.StackManager.ClearAll();
                var neither = game.CardManager.CreateCardInstance(
                    JzWmFixture.Load("WM", "WM092_jihuashenmixueyanjiu"), 1);
                game.ZoneManager.AttachAndRegister(neither, council);
                tm.PriorityPlayerId = 2;          // 没有行动权 ⇒ 推进与快速行动都不可用
                Assert.IsTrue(Refresh(neither, () => rig.Arena.CardUIForTest(neither.UID) != null),
                    "前置：客户端应看到这张计划");
                int intentsBefore = rig.Arena.IntentSentCountForTest;
                int manaBefore = game.PlayerManager.GetAvailableMana(1);

                rig.Arena.SimulatePileMemberActivatedForTest(neither.UID);
                PumpArena(rig.Arena, 300);
                Assert.IsNull(rig.Arena.PlanGestureWindowForTest, "★两项都不合法 ⇒ 不弹窗");
                Assert.AreEqual(intentsBefore, rig.Arena.IntentSentCountForTest, "★两项都不合法 ⇒ 零提交");
                Assert.AreEqual(manaBefore, game.PlayerManager.GetAvailableMana(1), "★不扣费");
                Assert.AreEqual(Script.Enums.CardZone.AttachedZone, neither.CurrentZone, "★计划留在秘社上");
            }
            finally
            {
                if (rig != null) rig.Dispose(); else CleanupStatic();
            }
        }
    }

        // ============================================================
        // 【XG 第三轮·DS4.1F】D7b／D8 的两席用例（真实联机链路）
        // ============================================================

        public sealed class XgRoundThreeGuiTests : TestRunner
        {
            [Scenario("SCN-XG021-NETWORK-PLAY-AND-ADVANCE-FOREIGN-OWNER")]
            public void TestNetXG021_对手拥有的计划从己方手牌打出后可推进()
            {
                string deck = Script.IO.DeckCatalog.DefaultDeckPath;
                using var rig = StartRig(deck, deck);
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                Assert.IsTrue(PumpUntilArena(rig.Arena,
                    () => !game.TurnManager.IsAtomicLocked && rig.Host.Gateway.PendingCount() == 0, 15000));
                BtFixture.Action(game);
                var plan = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", "XG021_jihuahuanyingyingxiong"), 2);
                game.ZoneManager.MoveToHand(plan, 1);
                foreach (var requirement in plan.PlayerTemplate.ColorLoyaltyRequirements)
                    for (int i = 0; i < requirement.Amount; i++) JzWmFixture.Asset(game, 1, requirement.Color);
                game.PlayerManager.GrantTemporaryMana(1, 8);
                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                var client = (IMatchClientView)rig.Launcher.Seat1;
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(plan.UID)?.CanDrag == true, 15000));
                Assert.IsTrue(rig.Arena.TryGetAnyCardUiRectForTest(council.UID, out var bounds));
                Assert.IsTrue(TryDragHandCardOnce(rig, plan.UID, null, dropAt: bounds.GetCenter()));
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Host.Gateway.PeekPendingRequest(1) != null, 15000),
                    "从当前手牌拖出应打开计划的打出模式");
                var choice = rig.Host.Gateway.PeekPendingRequest(1);
                Assert.AreEqual(ChoiceRequest.Kind.SelectEffectMode, choice.RequestKind);
                client.SendChoiceResult(new ChoiceResult
                {
                    RequestId = choice.RequestId,
                    SelectedIndices = new System.Collections.Generic.List<int> { 0 },
                });
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Top?.SourceCardUid == plan.UID, 15000),
                    "打出模式确认后应使用拖拽选定的秘社直接入栈");
                Assert.AreEqual(0, rig.Host.Gateway.PendingCount());
                Assert.AreEqual(council.UID, game.StackManager.Top.TargetCardUid);
                JzWmFixture.Invoke(game, "ResolveStackTop");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => plan.AttachedTo == council && !game.TurnManager.IsAtomicLocked, 15000));
                Assert.AreEqual(2, plan.OwnerId);
                Assert.AreEqual(1, plan.ControllerId);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AdvancePlanEligibleForTest(plan.UID), 15000),
                    "推进投影应发给当前操控者");
                int before = game.PlayerManager.GetAvailableMana(1);
                rig.Arena.SimulateBadgeMemberActivatedForTest(plan.UID);
                if (rig.Arena.PlanGestureWindowForTest is { Visible: true } gesture)
                    ButtonsOf(gesture).Single(b => b.Text.StartsWith("推进计划")).EmitSignal(BaseButton.SignalName.Pressed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => plan.Counters.TryGetValue("推进标志", out int n) && n == 1, 15000));
                Assert.AreEqual(before - 1, game.PlayerManager.GetAvailableMana(1));
                Assert.AreEqual(PlayerIntent.Kind.AdvancePlan, rig.Arena.LastIntentKindForTest);
                Assert.IsTrue(game.StackManager.IsEmpty);
                int secondBefore = game.PlayerManager.GetAvailableMana(2);
                Assert.IsFalse(game.TurnManager.CanAdvancePlanOnCard(2, plan, out _));
                Assert.AreEqual(secondBefore, game.PlayerManager.GetAvailableMana(2));
            }

            [Scenario("SCN-XG018-NETWORK-ASSET-CHARACTER-PLAY")]
            public void TestNetXG018_资产区选择打出后可以点地区() => VerifyXG018(HandPlayMode.Drag);
            public void TestXG018_资产打出点击() => VerifyXG018(HandPlayMode.Click);
            public void TestXG018_资产打出混合() => VerifyXG018(HandPlayMode.Both);

            public void TestXG018_主动取费后打出() => VerifyXG018(HandPlayMode.Click, true);
            public void TestXG018_混合主动取费后打出() => VerifyXG018(HandPlayMode.Both, true);

            private static void VerifyXG018(HandPlayMode mode, bool tapFirst = false)
            {
                using var rig = StartRig(mode: mode);
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                BtFixture.Action(game);
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                JzWmFixture.Field(game, JzWmFixture.Load("XG", "XG018_oumigaxiaojie"));
                var monk = BtFixture.Hand(game, "JC076_wudaosengren");
                game.ZoneManager.MoveToAsset(monk, 1);
                foreach (var requirement in monk.PlayerTemplate.ColorLoyaltyRequirements)
                    for (int i = 0; i < requirement.Amount; i++) JzWmFixture.Asset(game, 1, requirement.Color);
                game.PlayerManager.GrantTemporaryMana(1, 8);
                var client = (IMatchClientView)rig.Launcher.Seat1;
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => client.LastSnapshot?.View?.AssetPlayUids?.Contains(monk.UID) == true
                    && rig.Arena.AnyCardUIForTest(monk.UID) != null, 15000));
                AssetGestureChoiceWindow gesture = null;
                if (mode == HandPlayMode.Drag)
                {
                    rig.Arena.SimulatePileMemberActivatedForTest(monk.UID);
                    gesture = FindWindow<AssetGestureChoiceWindow>(rig.Arena);
                    Assert.IsTrue(gesture is { Visible: true });
                    ButtonsOf(gesture).Single(b => b.Text.StartsWith("从资产区打出")).EmitSignal(BaseButton.SignalName.Pressed);
                }
                else
                {
                    var preview = PinMember(rig, monk.UID);
                    Assert.IsNotNull(preview.GetNodeOrNull<Button>("PlayAsset"));
                    Assert.IsNotNull(preview.GetNodeOrNull<Button>("TapForMana"));
                    if (tapFirst)
                    {
                        Press(rig, preview, "TapForMana");
                        Assert.IsTrue(PumpUntilArena(rig.Arena, () => monk.IsTapped &&
                            rig.Arena.CardUIForTest(monk.UID)?.Instance?.IsTapped == true, 4000));
                        Assert.AreEqual(9, game.PlayerManager.GetTemporaryMana(1));
                        preview = PinMember(rig, monk.UID);
                    }
                    Press(rig, preview, "PlayAsset");
                }
                bool tapped = mode == HandPlayMode.Drag || tapFirst;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => monk.IsTapped == tapped
                    && (!GodotObject.IsInstanceValid(gesture) || !gesture.Visible)
                    && FindWindow<TargetSelectionWindow>(rig.Arena) is { Visible: true }, 15000));
                Assert.IsTrue(rig.Arena.ActivationTargetSelectionActiveForTest, "资产角色打出后应进入选地区");
                var area = JzWmFixture.Area(game);
                var slot = rig.Arena.AreaSlotForTest(area);
                Assert.IsTrue(slot is { IsTargetSelectable: true });
                var point = slot.GetGlobalRect().GetCenter();
                Assert.AreEqual(area, rig.Arena.CurbHitProbeForTest(point));
                GuiInputDriver.Click(rig.Arena, point, MouseButton.Left);
                int exposed1 = CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed);
                int exposed2 = CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !game.StackManager.IsEmpty, 15000),
                    "点击地区应通过客户端上行并使角色入栈");
                Assert.AreEqual(tapped ? 6 : 5, game.PlayerManager.GetTemporaryMana(1), "原有8 + 横置所得 - 实付3");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    var pending = rig.Host.Gateway.PeekPendingRequest(1);
                    if (pending?.RequestKind == ChoiceRequest.Kind.SelectTriggerOrder)
                        client.SendChoiceResult(new ChoiceResult { RequestId = pending.RequestId, SelectedIndices = new System.Collections.Generic.List<int> { 0 } });
                    else if (!game.StackManager.IsEmpty && pending == null)
                        JzWmFixture.Invoke(game, "ResolveStackTop");
                    return monk.ZoneDetailId == area
                        && CouncilMarks.CountFor(game.ZoneManager, 1, CouncilMarks.Exposed) == exposed1 + 1
                        && CouncilMarks.CountFor(game.ZoneManager, 2, CouncilMarks.Exposed) == exposed2 + 1;
                }, 15000), "角色实际落位且双方各得一枚暴露");
            }

            [Scenario("SCN-XG046-NETWORK-BOTH-ACTIVATORS")]
            public void TestNetXG046_双方从附属入口发动且各自刷新次数()
            {
                using var rig = StartRig();
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                var tm = game.TurnManager;
                BtFixture.Action(game);
                var club = BtFixture.Hand(game, "XG046_xingguangjulebu");
                game.ZoneManager.AttachAndRegister(club, null, JzWmFixture.Area(game));
                var payment = new[] { BtFixture.Hand(game, "XG039_zhuchanggeshou", 1),
                    BtFixture.Hand(game, "XG039_zhuchanggeshou", 2) };
                var clients = new IMatchClientView[] { rig.Launcher.Seat1, rig.Launcher.Seat2 };
                bool CanUse(IMatchClientView client) => client.LastSnapshot?.View?.ActivationAbilities?.Any(a =>
                    a.SourceUid == club.UID && a.EffectId == "XG046_2_DiscardToPlaceOwnPower" && a.Activatable) == true;
                void ActionFor(int seat)
                {
                    tm.CurrentPhase = seat == tm.FirstPlayerId ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond;
                    tm.PriorityPlayerId = seat;
                }

                for (int seat = 1; seat <= 2; seat++)
                {
                    var client = clients[seat - 1];
                    var pay = payment[seat - 1];
                    ActionFor(seat);
                    Assert.IsTrue(rig.Arena.SwitchViewSeat(seat));
                    rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => CanUse(client) && rig.Arena.CardUIForTest(club.UID) != null, 15000));
                    if (seat == 1) rig.Arena.SimulateBadgeMemberActivatedForTest(club.UID);
                    else PinMember(rig, club.UID).GetNode<Button>("ActivateAbility").EmitSignal(Button.SignalName.Pressed);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        !game.StackManager.IsEmpty || rig.Host.Gateway.PeekPendingRequest(seat) != null, 15000));
                    if (game.StackManager.IsEmpty)
                    {
                        var request = rig.Host.Gateway.PeekPendingRequest(seat);
                        Assert.IsTrue(request.OptionUids.Contains(pay.UID), "只能用发动方自己的牌支付");
                        Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.ActivationTargetSelectionActiveForTest, 8000), "支付选手牌窗");
                        FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(pay.UID);
                    }
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => !game.StackManager.IsEmpty, 15000));
                    Assert.AreEqual(Script.Enums.CardZone.Graveyard, pay.CurrentZone);
                    if (seat == 1) Assert.AreEqual(Script.Enums.CardZone.Hand, payment[1].CurrentZone);
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.IsEmpty && !tm.IsAtomicLocked, 15000));
                    BtFixture.Hand(game, "XG039_zhuchanggeshou", seat);
                    ActionFor(seat);
                    rig.Host.PushSnapshot();
                    string mark = AreaManager.AttachedPowerMarkName(1);
                    bool ShowsMark(IMatchClientView view) => view.LastSnapshot?.Zones.Any(z =>
                        z.Uid == club.UID && z.Counters != null && z.Counters.TryGetValue(mark, out int n) && n > 0) == true;
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                        !CanUse(client) && clients.All(c => ShowsMark(c) == (seat == 1)), 15000));
                }
                tm.NextTurn();
                ActionFor(2);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => CanUse(clients[1]), 15000), "下一回合恢复非操控者的发动次数");
            }

            /// <summary>
            /// 卡文：「行动1：将**相邻地区**的目标**敌方**角色移动到本地区。该能力每回合只能发动一次。
            ///        若伥鬼**被封印在角色上**，该能力也可发动。」
            ///
            /// 两席口径：
            ///  · 拥有方从**角色封印徽章**双击能发动（面板成员→双击出口→取目标态→上行 `ActivateAbility`）；
            ///  · **秘社封印**不行（`HasCharacterSealScopedActivation` 只认"宿主是正面在场角色"）；
            ///  · 候选只含**相邻地区**的**敌方**角色（同地区、本方、非相邻都不入）。
            /// </summary>
            [Scenario("SCN-XG025-NETWORK-SEALED-BADGE-ACTIVATION")]
            public void TestNetXG025_角色封印徽章可发动而秘社封印不可() => VerifyXG025(HandPlayMode.Drag);
            public void TestXG025_角色封印点击() => VerifyXG025(HandPlayMode.Click);
            public void TestXG025_角色封印混合() => VerifyXG025(HandPlayMode.Both);

            private static void VerifyXG025(HandPlayMode mode)
            {
                using var rig = StartRig(mode: mode);
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                BtFixture.Action(game);

                var areas = game.AreaManager.GetOrderedAreaUids();
                string home = areas[0], adjacent = areas[1];
                var host = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC125_wuzhiluren"), 1, 0);
                Assert.AreEqual(home, host.ZoneDetailId);

                var ghost = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", "XG025_changgui"), 1);
                game.ZoneManager.MoveToHand(ghost, 1);
                Assert.IsTrue(game.TurnManager.SealCard(ghost, host), "封印在角色上");
                Assert.AreEqual(Script.Enums.CardZone.SealedZone, ghost.CurrentZone);
                Assert.AreEqual(host, ghost.SealedBy);

                var council = CouncilMarks.GetCouncil(game.ZoneManager, 1);
                Assert.IsNotNull(council, "前置：本方秘社已就位");
                var councilSealed = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", "XG025_changgui"), 1);
                game.ZoneManager.MoveToHand(councilSealed, 1);
                Assert.IsTrue(game.TurnManager.SealCard(councilSealed, council), "封印在秘社上");

                var nearby = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC014_gongluqishi"), 2, 1);
                var sameArea = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC014_gongluqishi"), 2, 0);
                var friendly = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC014_gongluqishi"), 1, 1);
                game.PlayerManager.GrantTemporaryMana(1, 6);
                rig.Host.PushSnapshot();

                IMatchClientView seat1 = rig.Launcher.Seat1;
                IMatchClientView seat2 = rig.Launcher.Seat2;
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                {
                    var view = seat1.LastSnapshot?.View;
                    return view != null && view.ActivationAbilities.Any(a =>
                        a.SourceUid == ghost.UID && a.Activatable);
                }, 15000), "★拥有方投影里，封印在角色上的伥鬼可发动");
                var ownerView = seat1.LastSnapshot.View;
                Assert.IsFalse(ownerView.ActivationAbilities.Any(a => a.SourceUid == councilSealed.UID),
                    "★封印在**秘社**上不产生激活能力（只有「封印在角色上」才可发动）");
                var abilityTargets = ownerView.AbilityTargets
                    .Where(t => t.SourceUid == ghost.UID).SelectMany(t => t.TargetUids).ToList();
                Assert.IsTrue(abilityTargets.Contains(nearby.UID), "相邻地区的敌方角色是合法候选");
                Assert.IsFalse(abilityTargets.Contains(sameArea.UID), "同地区角色不是「相邻地区」");
                Assert.IsFalse(abilityTargets.Contains(friendly.UID), "本方角色不是「敌方角色」");
                Assert.IsFalse(seat2.LastSnapshot.View.ActivationAbilities.Any(a =>
                        a.SourceUid == ghost.UID && a.Activatable),
                    "对手那一席不得到「可发动」结论（不是双方可发动能力）");

                // 从**角色封印徽章**双击发动（面板成员 → 双击出口 → 取目标态）
                var ghostPreview = PinMember(rig, ghost.UID);
                Assert.IsNotNull(ghostPreview.GetNodeOrNull<Button>("ActivateAbility"), "角色封印可激活");
                if (mode == HandPlayMode.Drag)
                {
                    rig.Arena.GetNode<CardBadgePeek>("CardBadgePeek").HideNow();
                    rig.Arena.SimulateBadgeMemberActivatedForTest(ghost.UID);
                }
                else Press(rig, ghostPreview, "ActivateAbility");
                Assert.IsTrue(rig.Arena.ActivationTargetSelectionActiveForTest,
                    "★徽章双击后进入「场上点选激活目标」态");
                Assert.AreEqual(1, rig.Arena.ActivationLegalTargetCountForTest,
                    "★场上合法目标只有那一个相邻敌方角色（同地区/本方都不亮）");
                rig.Arena.SimulateActivationTargetPickedForTest(nearby.UID);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !game.StackManager.IsEmpty, 15000),
                    "★上行意图被服务端接受 ⇒ 能力入堆叠");
                // 两席都是真客户端，没人主动让过优先权 ⇒ 由服务端结算链推进（与 DS 套件同一入口）
                JzWmFixture.Invoke(game, "ResolveStackTop");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => nearby.ZoneDetailId == home, 15000),
                    "★服务端接受上行意图 ⇒ 目标被移动到发动时所在地区");
                Assert.AreEqual(Script.Enums.CardZone.SealedZone, ghost.CurrentZone, "来源仍在封印区（能力不要求离场）");
            }

            /// <summary>
            /// 卡文：「行动：目标玩家弃两张手牌。」
            ///
            /// 两席口径：弃牌窗**只发给目标玩家本人**（另一席既收不到请求、也看不到对方手牌的实名），
            /// 弃牌真的走该玩家的手牌 → 墓地。
            /// </summary>
            [Scenario("SCN-XG043-NETWORK-DISCARD-SEAT-SECRECY")]
            public void TestNetXG043_弃牌窗只发给目标玩家且对手看不到实名()
            {
                using var rig = StartRig();
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                BtFixture.Action(game);
                IMatchClientView seat1 = rig.Launcher.Seat1;
                IMatchClientView seat2 = rig.Launcher.Seat2;

                var spell = game.CardManager.CreateCardInstance(JzWmFixture.Load("XG", "XG043_anyemimou"), 1);
                game.ZoneManager.MoveToHand(spell, 1);
                var enemyHand = new System.Collections.Generic.List<Script.Game.Entities.CardInstance>();
                for (int i = 0; i < 4; i++)
                {
                    var card = game.CardManager.CreateCardInstance(
                        JzWmFixture.Probe($"xg043_net_hand_{i}", "人类"), 2);
                    game.ZoneManager.MoveToHand(card, 2);
                    enemyHand.Add(card);
                }
                foreach (var requirement in spell.PlayerTemplate.ColorLoyaltyRequirements)
                    for (int n = 0; n < requirement.Amount; n++)
                        JzWmFixture.Asset(game, 1, requirement.Color);
                game.PlayerManager.GrantTemporaryMana(1, 10);
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    seat2.LastSnapshot?.Zones.Count(z => z.Zone == Script.Enums.CardZone.Hand) > 0, 15000));

                Assert.IsTrue(game.TurnManager.PlayCard(1, spell.UID, targetPlayerId: 2),
                    "真实打出：目标玩家 P2");
                // 基线要在打出之后取（真实对局 P2 手里还有发牌的那几张，不能假设"正好 4 张"）
                int enemyHandBefore = game.ZoneManager.GetZoneCards(Script.Enums.CardZone.Hand, 2).Count;
                // 弃牌窗在**结算链**里下发（`PlayCard` 返回时只是入堆叠）；两席都是真客户端，
                // 没人让过优先权 ⇒ 由服务端结算链推进到窗。
                for (int i = 0; i < 40 && rig.Host.Gateway.PeekPendingRequest(2) == null
                        && !game.StackManager.IsEmpty; i++)
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    rig.Host.Gateway.PeekPendingRequest(2) != null, 15000),
                    "★弃牌窗必须发给目标玩家 P2");
                Assert.IsNull(rig.Host.Gateway.PeekPendingRequest(1),
                    "★打出方 P1 不得收到弃牌窗（不是他选）");

                // 保密：P1 那一席的快照里，P2 的手牌一律是隐藏占位（没有实名 UID）
                var exposedUids = new System.Collections.Generic.HashSet<string>(
                    enemyHand.Select(c => c.UID));
                Assert.IsFalse(seat1.LastSnapshot.Zones.Any(z => exposedUids.Contains(z.Uid)),
                    "★对手手牌在 P1 席上是占位，不得下发实名");

                for (int pick = 0; pick < 2; pick++)
                {
                    var request = rig.Host.Gateway.PeekPendingRequest(2);
                    Assert.IsNotNull(request, $"第 {pick + 1} 张弃牌窗");
                    Assert.AreEqual(2, request.PlayerId, "两张都由 P2 自己选");
                    seat2.SendChoiceResult(new ChoiceResult
                    {
                        RequestId = request.RequestId,
                        SelectedUid = request.OptionUids[0],
                    });
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => true, 200));
                }
                Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                    game.ZoneManager.GetZoneCards(Script.Enums.CardZone.Hand, 2).Count == enemyHandBefore - 2, 15000),
                    $"★P2 恰好弃两张（{enemyHandBefore} → {enemyHandBefore - 2}）");
                Assert.AreEqual(Script.Enums.CardZone.Graveyard, spell.CurrentZone, "事务牌结算完毕入墓");
            }

            [Scenario("SCN-XG043-NETWORK-HAND-PLAYER-CHOICE")]
            public void TestNetXG043_从手牌选择自己对手或取消()
            {
                using var rig = StartRig();
                AdvanceToFirstTurn(rig);
                var game = rig.Host.Game;
                Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                for (int picked = 0; picked <= 2; picked++)
                {
                    BtFixture.Action(game);
                    var spell = BtFixture.Hand(game, "XG043_anyemimou");
                    foreach (var req in spell.PlayerTemplate.ColorLoyaltyRequirements)
                        for (int n = 0; n < req.Amount; n++) JzWmFixture.Asset(game, 1, req.Color);
                    game.PlayerManager.GrantTemporaryMana(1, 8);
                    int before = game.PlayerManager.GetAvailableMana(1);
                    rig.Host.PushSnapshot();
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(spell.UID)?.CanDrag == true, 15000), "XG043 第" + picked + "轮可拖动");
                    // 连续弃牌后等整手牌移位及上一张选牌窗退场，避免用正在重叠的牌心作触点。
                    PumpArena(rig.Arena, 450);
                    Assert.IsTrue(TryDragHandCardOnce(rig, spell.UID, JzWmFixture.Area(game)), "XG043 第" + picked + "轮开始拖动");
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Host.Gateway.PeekPendingRequest(1)?.RequestKind
                        == ChoiceRequest.Kind.SelectPlayer, 15000), "XG043 第" + picked + "轮出现选玩家请求");
                    var request = rig.Host.Gateway.PeekPendingRequest(1);
                    Assert.IsTrue(request.OptionPlayerIds.ToHashSet().SetEquals(new[] { 1, 2 }), "XG043 第" + picked + "轮选项包括双方");
                    Assert.AreEqual(before, game.PlayerManager.GetAvailableMana(1));
                    Assert.IsTrue(game.StackManager.IsEmpty, "XG043 第" + picked + "轮选人前空堆叠");
                    string label = picked == 0 ? "放弃" : request.OptionLabels[request.OptionPlayerIds.IndexOf(picked)];
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => FindChoicePanel(rig.Arena, label) != null, 15000), "XG043 第" + picked + "轮选人弹窗");
                    var panel = FindChoicePanel(rig.Arena, label);
                    ButtonsOf(panel).Single(b => b.Text == label).EmitSignal(BaseButton.SignalName.Pressed);
                    if (picked == 0)
                    {
                        Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Host.Gateway.PeekPendingRequest(1) == null
                            && !game.TurnManager.IsAtomicLocked, 15000), "XG043 第" + picked + "轮取消后解锁");
                        Assert.AreEqual(before, game.PlayerManager.GetAvailableMana(1));
                        Assert.AreEqual(Script.Enums.CardZone.Hand, spell.CurrentZone);
                        Assert.IsTrue(game.StackManager.IsEmpty, "XG043 第" + picked + "轮取消后空堆叠");
                        continue;
                    }
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Top?.SourceCardUid == spell.UID, 15000), "XG043 第" + picked + "轮法术入栈");
                    Assert.AreEqual(picked, game.StackManager.Top.TargetPlayerId);
                    Assert.AreEqual(before - 3, game.PlayerManager.GetAvailableMana(1));
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Host.Gateway.PeekPendingRequest(picked)?.RequestKind
                        == ChoiceRequest.Kind.SelectHandCard, 15000), "XG043 第" + picked + "轮弃牌窗口");
                    Assert.IsNull(rig.Host.Gateway.PeekPendingRequest(3 - picked));
                    for (int i = 0; i < 2; i++)
                    {
                        var discard = rig.Host.Gateway.PeekPendingRequest(picked);
                        Assert.IsNotNull(discard);
                        Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.ActivationTargetSelectionActiveForTest, 8000), "弃牌选手牌窗");
                        FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(discard.OptionUids[0]);
                        Assert.IsTrue(PumpUntilArena(rig.Arena, () =>
                            rig.Host.Gateway.PeekPendingRequest(picked)?.RequestId != discard.RequestId, 15000), "XG043 第" + picked + "轮弃牌响应");
                    }
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => spell.CurrentZone == Script.Enums.CardZone.Graveyard
                        && !game.TurnManager.IsAtomicLocked, 15000), "XG043 第" + picked + "轮结算完毕");
                }
            }
        }
    }
}
