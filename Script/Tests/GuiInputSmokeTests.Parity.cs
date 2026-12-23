using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using Script.UI;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Tests
{
    public partial class GuiInputSmokeTests
    {
        private static void Press(Rig rig, CardHoverPreview preview, string name)
        {
            var button = preview.GetNodeOrNull<Button>(name);
            Assert.IsTrue(button?.IsVisibleInTree() == true && !button.Disabled, $"按钮不可用 {name}，来源 {preview.SourceUid} pinned={preview.ClickPinned} showing={preview.IsShowing}");
            bool pressed = false;
            button.Pressed += () => pressed = true;
            var center = button.GetGlobalRect().GetCenter();
            MoveMouseTo(rig.Arena, center);
            var hovered = rig.Arena.GetViewport().GuiGetHoveredControl();
            string trace = $" {center} hovered={hovered?.GetPath()} pinned={preview.ClickPinned} visible={button.IsVisibleInTree()}";
            GuiInputDriver.Click(rig.Arena, center);
            Assert.IsTrue(pressed, "按钮未收到点击 " + name + trace);
        }

        // 每条路径重建双席对局，核对服务端实际收到的参数，不比较本局随机分配的实例编号。
        public sealed class InputParityTests : TestRunner
        {
            private enum Input { Drag, Click, BothDrag, BothClick }
            private static bool Clicks(Input route) => route is Input.Click or Input.BothClick;
            private static Rig Open(Input route)
            {
                var deck = Script.IO.DeckCatalog.DefaultDeckPath;
                var rig = StartRig(deck, deck, route switch
                {
                    Input.Drag => HandPlayMode.Drag, Input.Click => HandPlayMode.Click, _ => HandPlayMode.Both
                });
                try
                {
                    AdvanceToFirstTurn(rig);
                    Assert.IsTrue(rig.Arena.SwitchViewSeat(1));
                    BtFixture.Action(rig.Host.Game);
                    rig.Host.Game.PlayerManager.GrantTemporaryMana(1, 20);
                    return rig;
                }
                catch { rig.Dispose(); throw; }
            }

            private static string Plant(Rig rig, string name)
            {
                var game = rig.Host.Game;
                Cards.Effects.AreaEffects.RegisterAll();
                var data = GD.Load<AreaCardData>("res://Cards/Data/AreaCards/" + name + ".tres");
                AreaEffectFactory.EnsureEffects(data);
                game.AreaManager.UnregisterArea(game.AreaManager.GetOrderedAreaUids()[0]);
                var area = game.CardManager.CreateCardInstance(data, 1);
                game.AreaManager.RegisterArea(area.UID, 1, area);
                return area.UID;
            }

            private static void Sync(Rig rig, string uid)
            {
                rig.Host.PushSnapshot();
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.CardUIForTest(uid)?.Instance != null, 12000), "未收到新卡");
                PumpArena(rig.Arena, 500);
                Assert.IsTrue(DismissPendingTriggerOrder(rig));
            }

            private sealed class Probe
            {
                private readonly Rig _rig;
                private readonly List<(int Seat, PlayerIntent Intent, bool Ok)> _sent = new();
                internal Probe(Rig rig)
                {
                    _rig = rig;
                    rig.Host.OnIntentJudged += (seat, intent, ok) =>
                    {
                        if (intent != null && intent.IntentKind is not (Kind.InspectByHover or Kind.ClockSync))
                            _sent.Add((seat, intent, ok));
                    };
                }
                internal void None() => Assert.AreEqual(0, _sent.Count, "查看、取消不能提交操作");
                internal void Expect(Input route, Kind kind, params string[] args)
                {
                    PumpArena(_rig.Arena, 300);
                    Assert.AreEqual(1, _sent.Count, $"{route} {kind} 应仅提交一次");
                    var sent = _sent[0];
                    string actual = $"{route} {sent.Intent.IntentKind}({string.Join(",", sent.Intent.Args)})";
                    Assert.AreEqual(1, sent.Seat, actual);
                    Assert.AreEqual(kind, sent.Intent.IntentKind, actual);
                    Assert.IsTrue(sent.Intent.Args.SequenceEqual(args), actual + " 预期 " + string.Join(",", args));
                    Assert.IsTrue(sent.Ok, actual + " 被拒绝");
                }
            }

            private static void Drag(Rig rig, CardUI ui, Vector2 to, bool field = false)
            {
                var vp = ui.GetViewport();
                var from = ui.GetVisualGlobalRect().GetCenter();
                MoveMouseTo(rig.Arena, from);
                vp.PushInput(new InputEventMouseButton { Position = from, GlobalPosition = from,
                    ButtonIndex = MouseButton.Left, Pressed = true }, true);
                vp.PushInput(new InputEventMouseMotion { Position = to, GlobalPosition = to,
                    Relative = to - from, ButtonMask = MouseButtonMask.Left }, true);
                Assert.IsTrue(field ? rig.Arena.ActivateDragActiveForTest : ui.IsDragging, "移动后必须起拖");
                vp.PushInput(new InputEventMouseButton { Position = to, GlobalPosition = to,
                    ButtonIndex = MouseButton.Left, Pressed = false }, true);
                Assert.IsFalse(field ? rig.Arena.ActivateDragActiveForTest : ui.IsDragging);
            }

            private static void DoubleClick(Control ui, Vector2 center)
            {
                using var e = new InputEventMouseButton { Position = center, GlobalPosition = center,
                    ButtonIndex = MouseButton.Left, Pressed = true, DoubleClick = true };
                ui.EmitSignal(Control.SignalName.GuiInput, e);
            }

            public void Test手牌行动拖拽() => HandAction(Input.Drag);
            public void Test手牌行动点击() => HandAction(Input.Click);
            public void Test手牌行动混合拖拽() => HandAction(Input.BothDrag);
            public void Test手牌行动混合点击() => HandAction(Input.BothClick);

            private static void HandAction(Input route)
            {
                using var rig = Open(route);
                var game = rig.Host.Game;
                var target = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC014_gongluqishi"));
                var source = BtFixture.Hand(game, "JC110_xianrendelvdi");
                Sync(rig, source.UID);
                var ui = rig.Arena.CardUIForTest(source.UID);
                var hit = rig.Arena.CardUIForTest(target.UID).GetVisualGlobalRect().GetCenter();
                int mana = game.PlayerManager.GetAvailableMana(1);
                var wire = new Probe(rig);
                if (Clicks(route))
                {
                    GuiInputDriver.Click(rig.Arena, ui.GetVisualGlobalRect().GetCenter());
                    wire.None();
                    Press(rig, HoverOverlayOf(rig.Arena), "ActivateAbility");
                }
                else Drag(rig, ui, hit);
                wire.Expect(route, Kind.ActivateAbility, source.UID, "JC110_1_HandActionSealSelfOnCharacter", "");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.ActivationTargetSelectionActiveForTest, 4000), "应进入角色选择");
                Assert.IsTrue(rig.Host.Gateway.PeekPendingRequest(1).OptionUids.Contains(target.UID));
                GuiInputDriver.Click(rig.Arena, hit);
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => !game.StackManager.IsEmpty, 4000), "目标确认后应入栈");
                Assert.AreEqual(mana - 4, game.PlayerManager.GetAvailableMana(1));
                Assert.IsFalse(game.StackManager.IsEmpty);
                JzWmFixture.Invoke(game, "ResolveStackTop");
                Assert.IsTrue(PumpUntilArena(rig.Arena, () => source.SealedBy == target, 4000), "应封印在所选角色上");
            }

            public void Test禁婆暗藏者专属行动()
            {
                foreach (var route in new[] { Input.Drag, Input.Click, Input.BothClick })
                {
                    using var rig = Open(route);
                    var game = rig.Host.Game;
                    Plant(rig, "DQ001_chenmodefeixu");
                    var source = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC041_jinpo"));
                    source.SetCovert(true);
                    Sync(rig, source.UID);
                    var owner = (IMatchClientView)rig.Launcher.Seat1;
                    var other = (IMatchClientView)rig.Launcher.Seat2;
                    Assert.IsTrue(owner.LastSnapshot.View.ActivatableUids.Contains(source.UID), "水域应允许禁婆行动");
                    Assert.IsFalse(other.LastSnapshot.View.ActivationAbilities.Any(a => a.SourceUid == source.UID));
                    var wire = new Probe(rig);
                    int mana = game.PlayerManager.GetAvailableMana(1);
                    var ui = rig.Arena.CardUIForTest(source.UID);
                    void OpenChoice()
                    {
                        if (Clicks(route)) GuiInputDriver.Click(rig.Arena, ui.GetVisualGlobalRect().GetCenter());
                        else DoubleClick(ui, ui.GetVisualGlobalRect().GetCenter());
                    }
                    OpenChoice();
                    var window = FindWindow<OnlineActivationChoiceWindow>(rig.Arena);
                    Assert.IsNotNull(window, $"{route} 禁婆必须能选择专属行动");
                    wire.None();
                    ButtonsOf(window).Single(b => b.Text == "取消").EmitSignal(Button.SignalName.Pressed);
                    wire.None();
                    Assert.IsTrue(source.IsCovert);
                    OpenChoice();
                    window = FindWindow<OnlineActivationChoiceWindow>(rig.Arena);
                    ButtonsOf(window).Single(b => b.Text.Contains("暗藏者行动")).EmitSignal(Button.SignalName.Pressed);
                    wire.Expect(route, Kind.ActivateAbility, source.UID, "JC041_A_RevealSelfFromCovertInWater", "");
                    Assert.AreEqual(mana - 2, game.PlayerManager.GetAvailableMana(1));
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => !source.IsCovert, 4000));
                }
            }

            private static readonly Input[] Modes = { Input.Drag, Input.Click, Input.BothClick };

            public void Test地区卡行动()
            {
                foreach (var route in Modes)
                {
                    using var rig = Open(route);
                    var game = rig.Host.Game;
                    string area = Plant(rig, "DQ014_guchengwalaita");
                    var mine = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC014_gongluqishi"));
                    Sync(rig, mine.UID);
                    var ui = rig.Arena.AreaSlotForTest(area).GetAreaCardUI();
                    var wire = new Probe(rig);
                    var mana = game.PlayerManager.GetAvailableMana(1);
                    var point = ui.GetVisualGlobalRect().GetCenter();
                    if (Clicks(route))
                    {
                        CardPreviewBus.RequestHover(ui);
                        var preview = HoverOverlayOf(rig.Arena);
                        preview.PinCurrent();
                        rig.Arena._Process(0);
                        Press(rig, preview, "ActivateArea");
                    }
                    else
                    {
                        rig.Arena.GetViewport().PushInput(new InputEventMouseButton
                        { Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left, DoubleClick = true, Pressed = true }, true);
                        rig.Arena.GetViewport().PushInput(new InputEventMouseButton
                        { Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left, Pressed = false }, true);
                    }
                    wire.Expect(route, Kind.ActivateAreaAbility, area, "DQ014_A_AreaActionSecretDuel");
                    if (rig.Host.Gateway.PeekPendingRequest(1) is { } pending)
                    {
                        Assert.IsTrue(pending.OptionUids.Contains(mine.UID), "横置来源必须是本地区的己方角色");
                        FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(mine.UID);
                    }
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => mine.IsTapped && !game.StackManager.IsEmpty, 5000), "横置并入栈");
                    Assert.AreEqual(mana - 1, game.PlayerManager.GetAvailableMana(1));
                    Assert.AreEqual(1, game.EffectEngine.AreaAbilityUsesThisTurn(area, "DQ014_A_AreaActionSecretDuel", 1));
                }
            }

            public void Test资产行动不误取费()
            {
                foreach (var route in Modes)
                {
                    using var rig = Open(route);
                    var game = rig.Host.Game;
                    var source = BtFixture.Hand(game, "BQ057_pitegangsaleisi");
                    game.ZoneManager.MoveToAsset(source, 1);
                    game.CardManager.AddCounter(CouncilMarks.GetCouncil(game.ZoneManager, 1), EffectEngine.RenownMarker, 3);
                    Sync(rig, source.UID);
                    Assert.IsTrue(rig.Arena.CardUIForTest(source.UID).CanActivate, "资产行动应显示描边");
                    var rimPreview = PinMember(rig, source.UID);
                    var rimPeek = rig.Arena.GetNode<CardBadgePeek>("CardBadgePeek");
                    Assert.IsTrue(rimPeek.FindChildren("*", "Control", true, false).OfType<CardUI>()
                        .Single(c => c.Instance?.UID == source.UID).CanActivate, "资产悬浮区也显示描边");
                    rimPeek.HideNow();
                    var wire = new Probe(rig);
                    var mana = game.PlayerManager.GetTemporaryMana(1);
                    if (Clicks(route)) Press(rig, PinMember(rig, source.UID), "ActivateAbility");
                    else
                    {
                        rig.Arena.SimulatePileMemberActivatedForTest(source.UID);
                        var chooser = FindWindow<AssetGestureChoiceWindow>(rig.Arena);
                        Assert.IsNotNull(chooser, "资产双击应出现取费与行动选择");
                        chooser.PlayButtonForTest.EmitSignal(Button.SignalName.Pressed);
                    }
                    wire.Expect(route, Kind.ActivateAbility, source.UID, "BQ057_4_AssetEntry", "");
                    string area = JzWmFixture.Area(game);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.AreaSlotForTest(area).IsTargetSelectable, 5000));
                    GuiInputDriver.Click(rig.Arena, rig.Arena.AreaSlotForTest(area).GetGlobalRect().GetCenter());
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => game.StackManager.Top?.SourceCardUid == source.UID, 5000));
                    Assert.AreEqual(0, game.EffectEngine.GetRenown(1));
                    Assert.AreEqual(mana, game.PlayerManager.GetTemporaryMana(1));
                    JzWmFixture.Settle(game);
                    Assert.AreEqual(area, source.ZoneDetailId);
                }
            }

            public void Test附属行动与弃牌支付()
            {
                foreach (var route in Modes)
                {
                    using var rig = Open(route);
                    var game = rig.Host.Game;
                    var club = BtFixture.Hand(game, "XG046_xingguangjulebu");
                    game.ZoneManager.AttachAndRegister(club, null, JzWmFixture.Area(game));
                    var payment = BtFixture.Hand(game, "XG039_zhuchanggeshou");
                    Sync(rig, club.UID);
                    var wire = new Probe(rig);
                    if (Clicks(route)) Press(rig, PinMember(rig, club.UID), "ActivateAbility");
                    else rig.Arena.SimulateBadgeMemberActivatedForTest(club.UID);
                    wire.Expect(route, Kind.ActivateAbility, club.UID, "XG046_2_DiscardToPlaceOwnPower", "");
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => rig.Arena.ActivationTargetSelectionActiveForTest, 5000));
                    Assert.IsTrue(rig.Host.Gateway.PeekPendingRequest(1).OptionUids.Contains(payment.UID));
                    FindWindow<TargetSelectionWindow>(rig.Arena).PickFromArena(payment.UID);
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => !game.StackManager.IsEmpty, 5000));
                    Assert.AreEqual(Script.Enums.CardZone.Graveyard, payment.CurrentZone);
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => club.Counters.GetValueOrDefault(AreaManager.AttachedPowerMarkName(1)) > 0, 5000));
                }
            }
            public void Test手牌可发动时仍能正常打出()
            {
                foreach (var route in Enum.GetValues<Input>())
                {
                    using var rig = Open(route);
                    var game = rig.Host.Game;
                    var area = JzWmFixture.Area(game);
                    JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC014_gongluqishi"));
                    game.ZoneManager.MoveToAsset(BtFixture.Hand(game, "JC110_xianrendelvdi"), 1);
                    var source = BtFixture.Hand(game, "JC110_xianrendelvdi");
                    Sync(rig, source.UID);
                    var ui = rig.Arena.CardUIForTest(source.UID);
                    var point = rig.Arena.AreaSlotForTest(area).GetGlobalRect().GetCenter();
                    int mana = game.PlayerManager.GetAvailableMana(1);
                    var wire = new Probe(rig);
                    if (Clicks(route))
                    {
                        GuiInputDriver.Click(rig.Arena, ui.GetVisualGlobalRect().GetCenter());
                        var preview = HoverOverlayOf(rig.Arena);
                        Assert.IsNotNull(preview.GetNodeOrNull<Button>("ActivateAbility"));
                        Press(rig, preview, "PlayFromHand");
                        wire.None();
                        GuiInputDriver.Click(rig.Arena, point);
                    }
                    else Drag(rig, ui, point);
                    wire.Expect(route, Kind.PlayCard, source.UID, area, "");
                    Assert.AreEqual(mana - 3, game.PlayerManager.GetAvailableMana(1));
                    Assert.IsFalse(game.StackManager.IsEmpty);
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => source.ZoneDetailId == area, 4000));
                }
            }
            public void Test地区角色先选目标再牺牲并结附()
            {
                foreach (var route in Enum.GetValues<Input>())
                {
                    using var rig = Open(route);
                    var game = rig.Host.Game;
                    var target = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC032_xuezuzhanglao"));
                    var source = JzWmFixture.Field(game, JzWmFixture.Load("JC", "JC028_xianxuenupu"));
                    Sync(rig, source.UID);
                    var ui = rig.Arena.CardUIForTest(source.UID);
                    var center = ui.GetVisualGlobalRect().GetCenter();
                    var wire = new Probe(rig);
                    var hit = rig.Arena.CardUIForTest(target.UID).GetVisualGlobalRect().GetCenter();
                    if (Clicks(route))
                    {
                        GuiInputDriver.Click(rig.Arena, center);
                        rig.Arena._Process(0);
                        Press(rig, HoverOverlayOf(rig.Arena), "ActivateAbility");
                        Assert.IsTrue(rig.Arena.ActivationTargetSelectionActiveForTest, route.ToString());
                        wire.None();
                        Assert.AreEqual(Script.Enums.CardZone.AreaZone, source.CurrentZone);
                        GuiInputDriver.Click(rig.Arena, hit);
                    }
                    else Drag(rig, ui, hit, field: true);
                    wire.Expect(route, Kind.ActivateAbility, source.UID, "JC028_A_ReturnAsBloodAttachment", target.UID);
                    Assert.IsFalse(game.StackManager.IsEmpty);
                    JzWmFixture.Invoke(game, "ResolveStackTop");
                    Assert.IsTrue(PumpUntilArena(rig.Arena, () => source.AttachedTo == target, 4000), route.ToString());
                }
            }
            public void Test资产取费双击和按钮只横置一次()
            {
                foreach (var route in new[] { Input.Drag, Input.Click, Input.BothDrag, Input.BothClick })
                {
                    using var rig = Open(route);
                    var game = rig.Host.Game;
                    var source = BtFixture.Hand(game, "JC014_gongluqishi");
                    game.ZoneManager.MoveToAsset(source, 1);
                    Sync(rig, source.UID);
                    var mana = game.PlayerManager.GetTemporaryMana(1);
                    var wire = new Probe(rig);
                    var preview = PinMember(rig, source.UID);
                    var peek = rig.Arena.GetNode<CardBadgePeek>("CardBadgePeek");
                    var mirror = peek.FindChildren("*", "Control", true, false).OfType<CardUI>()
                        .Single(c => c.Instance?.UID == source.UID);
                    bool Tapped() => mirror.IsTapped && Mathf.Abs(mirror.RotationDegrees - 90) < .01f;
                    bool immediate = false;
                    if (Clicks(route))
                    {
                        var button = preview.GetNodeOrNull<Button>("TapForMana");
                        Assert.IsNotNull(button);
                        button.Pressed += () => immediate = Tapped();
                        Press(rig, preview, "TapForMana");
                    }
                    else
                    {
                        rig.Arena.SimulatePileMemberActivatedForTest(source.UID);
                        immediate = Tapped();
                    }
                    Assert.IsTrue(immediate, route + " 取费当帧悬浮区同步横置");
                    rig.Arena.SimulatePileMemberActivatedForTest(source.UID);
                    wire.Expect(route, Kind.TapForMana, source.UID);
                    Assert.IsTrue(source.IsTapped && rig.Arena.CardUIForTest(source.UID).Instance.IsTapped);
                    Assert.AreEqual(mana + 1, game.PlayerManager.GetTemporaryMana(1));
                    Assert.IsTrue(game.StackManager.IsEmpty);
                    if (Clicks(route))
                        Assert.IsNull(PinMember(rig, source.UID).GetNodeOrNull<Button>("TapForMana"));
                }
            }
        }
    }
}
