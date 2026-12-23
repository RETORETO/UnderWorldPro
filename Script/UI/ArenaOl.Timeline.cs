using System;
using Godot;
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

        private void BuildTimelineControls()
        {
            var panel = GetNodeOrNull<Control>("ActionPanel");
            if (panel == null || _undoButton != null) return;
            var column = new VBoxContainer
            {
                Name = "Timeline", Position = new Vector2(8, 106), Size = new Vector2(124, 0)
            };
            column.AddThemeConstantOverride("separation", 5);
            if (_concedeButton != null) _concedeButton.Position = new Vector2(20, 440);
            panel.AddChild(column);
            _timelineStatus = new Label { HorizontalAlignment = HorizontalAlignment.Center };
            column.AddChild(_timelineStatus);
            UITheme.ApplyBody(_timelineStatus);
            _timelineStatus.AddThemeFontSizeOverride("font_size", 16);

            Button Add(string name, string title, Action click, string hint)
            {
                var b = new Button { Name = name, Text = title, Visible = false, TooltipText = hint,
                    CustomMinimumSize = new Vector2(0, 36) };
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
            }, "同意后双方都可多次撤销并使用 PM 命令修改局面。已看到的牌面无法收回，任一方可随时关闭。");
            _undoButton = Add("Undo", "撤销上一步", () =>
                _matchClient?.SendIntentAs(_viewSeat, Kind.Undo), "回到最近一次出牌、发动能力或堆叠结算之前。");
            _closeUndoButton = Add("Close", "关闭撤销", () =>
                _matchClient?.SendIntentAs(_viewSeat, Kind.UndoClose), "双方立即停用撤销和 PM 命令，再次开启需重新申请。");
            _saveButton = Add("Export", "导出存档", ExportBattle,
                "完成调度和待选项后可存档。导出后本局不计战绩和挑战进度。");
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
            _undoButton.Disabled = !snap.CanUndo;
            _consentButton.Visible = local == null && !snap.UndoEnabled && !mine;
            _consentButton.Text = pending ? "同意撤销和PM" : "申请撤销和PM";
            _closeUndoButton.Visible = local == null && (pending || snap.UndoEnabled);
            _closeUndoButton.Text = snap.UndoEnabled ? "关闭撤销" : mine ? "取消申请" : "拒绝申请";
            _saveButton.Visible = local != null;
            _saveButton.Disabled = local?.CanExport != true;
            _continueBotButton.Visible = local?.BotsPaused == true;
            _timelineStatus.Text = local != null ? local.BotsPaused ? "BOT 已暂停" :
                local.UsesSave ? "本局不计战绩" : "" :
                snap.UndoEnabled ? "撤销和PM已开" : !pending ? "" : mine ? "等待对手同意" : "对手申请授权";
            _timelineStatus.Visible = _timelineStatus.Text.Length != 0;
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
