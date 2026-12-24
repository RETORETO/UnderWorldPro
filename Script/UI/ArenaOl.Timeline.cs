using System;
using Godot;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.UI
{
    public partial class ArenaOl
    {
        private int? _seenTimeline;
        private Button _undoButton, _consentButton, _closeUndoButton, _saveButton, _continueBotButton;
        private Label _timelineStatus;
        private Button _seedButton;
        private Timer _seedFeedback;
        internal Action<string> WriteSeedClipboard { get; set; } = WriteSeed;

        private void BuildTimelineControls()
        {
            var panel = GetNodeOrNull<Control>("ActionPanel");
            if (panel == null || _undoButton != null) return;
            var column = new VBoxContainer
            {
                Name = "Timeline", Position = new Vector2(8, 106), Size = new Vector2(124, 0)
            };
            column.AddThemeConstantOverride("separation", 3);
            if (_concedeButton != null) _concedeButton.Position = new Vector2(20, 440);
            panel.AddChild(column);
            _timelineStatus = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            column.AddChild(_timelineStatus);
            UITheme.ApplyBody(_timelineStatus);
            _timelineStatus.AddThemeFontSizeOverride("font_size", 16);

            Button Add(string name, string title, Action click, string hint)
            {
                var b = new Button { Name = name, Text = title, Visible = false, TooltipText = hint,
                    CustomMinimumSize = new Vector2(0, 32) };
                column.AddChild(b);
                UITheme.ApplyCompactButton(b);
                b.AddThemeFontSizeOverride("font_size", 16);
                MakeMouseOnly(b);
                b.Pressed += click;
                return b;
            }

            _consentButton = Add("Consent", "申请撤销", () =>
            {
                var snap = _matchClient?.LastSnapshot;
                if (snap != null) _matchClient.SendIntentAs(_viewSeat,
                    snap.UndoRequestedBy == 0 ? Kind.UndoRequest : Kind.UndoAccept);
            }, "同意后双方均可撤销、使用 PM 命令和复制种子。种子可能用于推算牌序，关闭后无法收回已知信息。");
            _undoButton = Add("Undo", "撤销上一步", () =>
            {
                if (_matchClient?.LastSnapshot?.UndoLimitReached == true)
                {
                    var dialog = new ConfirmationDialog
                    {
                        Title = "已达到撤销上限", OkButtonText = "导出种子", CancelButtonText = "知道了",
                        DialogText = "已撤销 1,000 步，无法继续回退。\n若想从头再战，请先导出种子。回到房间后输入该种子，\n保持双方卡组和座位不变，即可复现开局。"
                    };
                    AddChild(dialog);
                    dialog.Confirmed += CopySeed;
                    dialog.VisibilityChanged += () => { if (!dialog.Visible) dialog.QueueFree(); };
                    dialog.PopupCentered();
                    return;
                }
                _matchClient?.SendIntentAs(_viewSeat, Kind.Undo);
            }, "撤销最近一次行动或选择，包括让过。最多回退最近 1,000 步。");
            _closeUndoButton = Add("Close", "关闭撤销", () =>
                _matchClient?.SendIntentAs(_viewSeat, Kind.UndoClose), "双方立即停用撤销和 PM 命令，再次开启需重新申请。");
            _saveButton = Add("Export", "导出存档", ExportBattle,
                "完成调度和待选项后可存档。导出后本局不计战绩和挑战进度。");
            _seedButton = Add("ExportSeed", "导出种子", CopySeed, "");
            _seedFeedback = new Timer { OneShot = true, WaitTime = 1.8 };
            _seedButton.AddChild(_seedFeedback);
            _seedFeedback.Timeout += () => _seedButton.Text = "导出种子";
            _continueBotButton = Add("ContinueBot", "继续 BOT", () =>
            {
                LocalMatchLauncher.Instance?.ContinueBots();
                RefreshTimelineControls(_matchClient?.LastSnapshot);
            }, "让电脑根据恢复后的局面重新决策。");
            _continueBotButton.AddThemeColorOverride("font_color", UITheme.Success);
            RefreshTimelineControls(_matchClient?.LastSnapshot);
        }

        private void ObserveTimeline(GameSnapshot snap)
        {
            if (_seenTimeline.HasValue && snap.Timeline != _seenTimeline)
            {
                CancelAllAutoPass();
                Array.Clear(_maskBySeat);
                _choiceSeatByRequestId.Clear();
                _unansweredChoiceBySeat.Clear();
                _choicesAwaitingPresentation.Clear();
                _pendingChoiceTargetRequest = null;
                _onlineTriggerOrderCurrentRequest = null;
                CancelHandPress();
                if (_hoverPreview != null) CloseHandPreview();
                ClearActivationTargetSelection();
                ReleasePhaseInput();
                ResetViewStateForSeatSwitch();
                ResetProjection(_viewSeat);
            }
            _seenTimeline = snap.Timeline;
            RefreshTimelineControls(snap);
        }

        private void RefreshTimelineControls(GameSnapshot snap)
        {
            if (_undoButton == null || snap == null) return;
            var local = !_viewSeatLocked ? LocalMatchLauncher.Instance : null;
            bool mine = snap.UndoRequestedBy == _viewSeat;
            bool pending = snap.UndoRequestedBy != 0;
            _undoButton.Visible = snap.UndoEnabled;
            _undoButton.Disabled = !snap.CanUndo && !snap.UndoLimitReached;
            _consentButton.Visible = local == null && !snap.UndoEnabled && !mine;
            _consentButton.Text = pending ? "同意撤销和PM" : "申请撤销和PM";
            _closeUndoButton.Visible = local == null && (pending || snap.UndoEnabled);
            _closeUndoButton.Text = snap.UndoEnabled ? "关闭撤销" : mine ? "取消申请" : "拒绝申请";
            _seedButton.Visible = true;
            _seedButton.Disabled = !snap.ExportSeed.HasValue;
            _seedButton.TooltipText = snap.ExportSeed is int seed
                ? "点击复制本局种子 " + WebSafeText.Int(seed) + "，可在房间工具中输入以复现开局。"
                : "联机随机局需双方开启撤销模式后才能复制种子。";
            if (_seedButton.Disabled) _seedButton.Text = "导出种子";
            _saveButton.Visible = local != null;
            _saveButton.Disabled = local?.CanExport != true;
            _continueBotButton.Visible = local?.BotsPaused == true;
            _timelineStatus.Text = local != null ? local.SaveLimitReached ? "记录超过一万条，无法导出" : local.BotsPaused ? "BOT 已暂停" :
                local.UsesSave ? "本局不计战绩" : "" :
                snap.UndoEnabled ? "撤销和PM已开" : !pending ? "" : mine ? "等待对手同意" : "对手申请授权";
            _timelineStatus.Visible = _timelineStatus.Text.Length != 0;
        }

        private void CopySeed()
        {
            if (_matchClient?.LastSnapshot?.ExportSeed is not int seed) return;
            WriteSeedClipboard(WebSafeText.Int(seed));
            _seedButton.Text = "种子已复制";
            _seedFeedback.Start();
        }

        private static void WriteSeed(string number)
        {
#if GODOT_WEB
            // 仅传入 WebSafeText.Int 生成的十进制整数。非安全上下文可能没有 Clipboard API。
            JavaScriptBridge.Eval("""
                (value => {
                    const manual = () => window.prompt("浏览器未允许自动复制，请手动复制种子", value);
                    if (!navigator.clipboard?.writeText) return manual();
                    navigator.clipboard.writeText(value).catch(manual);
                })
                """ + "('" + number + "')", true);
#else
            DisplayServer.ClipboardSet(number);
#endif
        }

        private void ExportBattle()
        {
            if (_viewSeatLocked || LocalMatchLauncher.Instance is not { CanExport: true } local) return;
            BattleFiles.Export(this, local, message =>
            {
                RefreshTimelineControls(_matchClient?.LastSnapshot);
                ShowNoticeWindow(message);
            });
        }
    }
}
