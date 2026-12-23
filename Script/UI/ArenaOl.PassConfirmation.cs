using System.Collections.Generic;
using Godot;
using Script.Net;
using Phase = TurnManager.TurnPhase;

namespace Script.UI
{
    public partial class ArenaOl
    {
        private Window _passPrompt;
        private GameSnapshot _passContext;
        private string _passMessage;

        // 地区列表不保证按槽位下发。仅收集从当前步骤到下一次有效对抗之间的跳过。
        private static string PreviewContests(GameSnapshot snap, Phase phase, List<string> skipped)
        {
            if (snap.AreaCards == null) return null;
            int current = phase == Phase.PreCombat ? 0 : snap.CombatAreaNo;
            var slots = new SortedDictionary<int, string>();
            foreach (var card in snap.AreaCards)
                if (card != null && !string.IsNullOrEmpty(card.Uid) &&
                    int.TryParse(card.ZoneDetailId, out int slot) && slot > 0 && slot >= current)
                    slots[slot] = card.Uid;
            foreach (var (slot, uid) in slots)
            {
                int mask = snap.SkippedAreaContests?.GetValueOrDefault(uid) ?? 0;
                int start = slot != current ? 0 : phase == Phase.CombatInvestigation ? 1
                    : phase == Phase.CombatStrength ? 2 : 3;
                for (int step = start; step < 3; step++)
                {
                    string label = TurnManager.GetPhaseDisplayName(step switch
                    {
                        0 => Phase.CombatInvestigation,
                        1 => Phase.CombatStrength,
                        _ => Phase.CombatPower
                    }, slot);
                    if ((mask & (1 << step)) == 0) return label;
                    skipped?.Add(label);
                }
            }
            return TurnManager.GetPhaseDisplayName(Phase.EndCleanup);
        }

        internal static string PassWarning(GameSnapshot snap, int seat)
        {
            var skipped = new List<string>();
            string next = PassLabelForSeat(snap, seat, skipped);
            if (string.IsNullOrEmpty(next)) return null;
            bool opponentPassed = (snap.PassedSeatsMask & (1 << (2 - seat))) != 0;
            string destination = (opponentPassed ? "继续让过将进入" : "双方让过后将进入")
                + next + "，是否继续让过？";
            if (skipped.Count > 0)
                return string.Join("、", skipped) + "已经跳过。\n" + destination;
            bool ownStep = snap.FirstPlayerId is 1 or 2 && ((Phase)snap.CurrentPhase switch
            {
                Phase.ActionFirst => seat == snap.FirstPlayerId,
                Phase.ActionSecond => seat != snap.FirstPlayerId,
                _ => false
            });
            return ownStep ? destination : null;
        }

        private bool RequestManualPass(int seat)
        {
            if (IsBotSeat(seat) || TryPromptPass(seat, automatic: false)) return false;
            return SubmitManualPass(seat);
        }

        // 自动模式先按原规则判定是否要让过，再和手动操作共用确认。只有实际提交才计入节流。
        private bool TryPromptPass(int seat, bool automatic)
        {
            if (!GameHints.ConfirmPass || IsBotSeat(seat)) return false;
            if (_passPrompt != null) return true;
            var snap = SeatClient(seat)?.LastSnapshot;
            string message = PassWarning(snap, seat);
            if (message == null) return false;
            if (_matchSettings?.Visible == true) return true;
            var state = AutoPassOf(seat);
            int target = state.Target;
            bool smart = state.Smart;

            _passContext = snap;
            _passMessage = message;
            var dialog = new Window
            {
                Name = "PassConfirmation", Title = "确认让过", Visible = false,
                Exclusive = true, Transient = true, Borderless = true, Unresizable = true,
                Size = new Vector2I(610, 270)
            };
            _passPrompt = dialog;
            AddChild(dialog);
            UITheme.ApplyDialogShell(dialog);
            var box = new VBoxContainer { Name = "Content" };
            dialog.AddChild(box);
            box.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            box.OffsetLeft = 30;
            box.OffsetRight = -30;
            box.OffsetTop = 22;
            box.OffsetBottom = -22;
            box.AddThemeConstantOverride("separation", 12);
            var title = new Label { Text = "确认让过" };
            if (automatic)
            {
                title.Text = smart ? "确认智能让过" : "确认自动让过";
                if (seat != _viewSeat) title.Text += $"（玩家 {seat}）";
            }
            UITheme.ApplyTitle(title, 28);
            box.AddChild(title);
            var scroll = new ScrollContainer
            {
                SizeFlagsVertical = SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
            };
            box.AddChild(scroll);
            var text = new Label
            {
                Name = "Message", Text = message, AutowrapMode = TextServer.AutowrapMode.WordSmart,
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };
            UITheme.ApplyBody(text);
            scroll.AddChild(text);
            var row = new HBoxContainer { Name = "Actions", Alignment = BoxContainer.AlignmentMode.End };
            row.AddThemeConstantOverride("separation", 14);
            box.AddChild(row);
            string cancelText = smart ? "取消智能让过" : target >= 0 ? "取消自动让过" : "取消";
            var cancel = new Button { Name = "Cancel", Text = cancelText, CustomMinimumSize = new Vector2(170, 48) };
            var proceed = new Button { Name = "Confirm", Text = "继续让过", CustomMinimumSize = new Vector2(150, 48) };
            UITheme.ApplySecondaryButton(cancel);
            UITheme.ApplyDangerButton(proceed);
            row.AddChild(cancel);
            row.AddChild(proceed);
            void Cancel()
            {
                if (_passPrompt != dialog) return;
                CancelPassPrompt();
                // 玩家明确取消时停止该座位的连续让过，避免下一帧再次弹出。
                if (state.Smart) CancelSmartPassForSeat(seat);
                else if (state.Target >= 0) CancelAutoPassForSeat(seat);
            }
            cancel.Pressed += Cancel;
            dialog.CloseRequested += Cancel;
            dialog.WindowInput += ev =>
            {
                if (!ev.IsActionPressed("ui_cancel")) return;
                dialog.SetInputAsHandled();
                Cancel();
            };
            proceed.Pressed += () =>
            {
                if (_passPrompt != dialog) return;
                bool valid = SamePassWindow(SeatClient(seat)?.LastSnapshot);
                CancelPassPrompt();
                if (!valid || IsBotSeat(seat) || PassBlockedByLocalModal("确认让过")) return;
                if (!automatic) SubmitManualPass(seat);
                else if (state.Any && state.Target == target && state.Smart == smart &&
                    _seatClients.TryGetValue(seat, out var client) && client != null)
                    TickAutoPassForSeat(seat, client, state, AutoPassBlocked(), confirmed: true);
            };
            WindowCenter.PopupCentered(dialog);
            cancel.GrabFocus();
            return true;
        }

        private bool SamePassWindow(GameSnapshot snap) =>
            snap != null && _passContext != null && snap.PublicHistoryMatchId == _passContext.PublicHistoryMatchId &&
            snap.Timeline == _passContext.Timeline && snap.TurnCount == _passContext.TurnCount &&
            snap.CurrentPhase == _passContext.CurrentPhase && snap.CombatAreaNo == _passContext.CombatAreaNo &&
            snap.PassedSeatsMask == _passContext.PassedSeatsMask && snap.PriorityPlayerId == _passContext.PriorityPlayerId &&
            PassWarning(snap, snap.PriorityPlayerId) == _passMessage;

        private void CancelPassPrompt()
        {
            var dialog = _passPrompt;
            _passPrompt = null;
            _passContext = null;
            _passMessage = null;
            if (GodotObject.IsInstanceValid(dialog)) PopupTransition.Close(dialog, free: true);
        }

        private bool SubmitManualPass(int seat)
        {
            bool ok = SendIntentWithSeat(seat, PlayerIntent.Kind.Pass);
            if (ok && seat == _viewSeat) ExitOnlineMask("让过");
            return ok;
        }
    }
}
