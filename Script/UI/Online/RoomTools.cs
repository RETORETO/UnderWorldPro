using System;
using Godot;
using Script.IO;
using Script.Net.Godot;

namespace Script.UI.Online
{
    // 两种房间共用底部工具栏。只有点击应用后才会提交种子，离开编辑区会丢弃草稿。
    internal sealed class RoomTools
    {
        private readonly Control _panel;
        private readonly Button _toggle, _setSeed, _import, _apply;
        private readonly Label _summary;
        private readonly HBoxContainer _actions, _editor;
        private readonly LineEdit _input;
        private readonly Action<int?> _submit;
        private readonly Action _refresh;
        private readonly int _top;
        private readonly bool _online;
        private bool _editable;
        internal bool Editing => _editor.Visible;
        internal int? Seed { get; private set; }

        internal RoomTools(Control panel, Action<int?> submit, Action refresh, Action<string> status,
            Action import = null)
        {
            _panel = panel;
            _submit = submit;
            _refresh = refresh;
            _online = import == null;
            _top = _online ? 480 : 438;

            _toggle = ButtonFor(panel, "ToggleTools", "展开工具", Toggle);
            _toggle.Position = new(24, _top);
            _toggle.Size = new(172, 42);
            _summary = new Label
            {
                Name = "SeedSummary", Position = new(212, _top), Size = new(704, 42),
                VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            UITheme.ApplyBody(_summary);
            _summary.AddThemeFontSizeOverride("font_size", 18);
            panel.AddChild(_summary);

            HBoxContainer Row(string name)
            {
                var row = new HBoxContainer { Name = name, Visible = false,
                    Position = new(24, _top + 52), Size = new(892, 44) };
                row.AddThemeConstantOverride("separation", 12);
                panel.AddChild(row);
                return row;
            }

            _actions = Row("RoomTools");
            if (import != null)
            {
                _import = ButtonFor(_actions, "ImportBattle", "导入对战存档", import);
                _import.TooltipText = "使用存档中的种子、卡组和 BOT 设置继续单人对战。读档不更新战绩及挑战进度。";
            }
            _setSeed = ButtonFor(_actions, "SetSeed", "输入种子", Edit);
            _setSeed.Disabled = true;
            ButtonFor(_actions, "BotStatsButton", OS.HasFeature("web") ? "下载最近出牌统计" : "查看 BOT 出牌统计",
                () => OpenStatistics(status));

            _editor = Row("SeedEditor");
            _input = new LineEdit { Name = "SeedInput", PlaceholderText = "输入整数，留空随机",
                CustomMinimumSize = new(316, 42), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            UITheme.ApplyLineEdit(_input);
            _editor.AddChild(_input);
            _apply = ButtonFor(_editor, "Apply", "应用种子", Apply);
            ButtonFor(_editor, "Random", "恢复随机", () => { _input.Text = ""; Apply(); });
            ButtonFor(_editor, "Cancel", "取消", EndEdit);
            _input.TextChanged += _ => Validate();
            _input.TextSubmitted += _ => Apply();
            if (_import != null) _import.Disabled = true;
            Layout();
        }

        private static void OpenStatistics(Action<string> status)
        {
            const string reports = BotMatchPlayStatistics.ReportDirectory;
            using var dir = DirAccess.Open(reports);
            string latest = null;
            if (dir != null)
            {
                // 项目统计文件名以固定宽度 UTC 时间开头。
                foreach (string file in dir.GetFiles())
                    if (file.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
                        string.CompareOrdinal(file, latest) > 0) latest = file;
            }
            if (latest == null)
            {
                status("暂无出牌统计。完成一场双 BOT 对战后可查看。");
                return;
            }
#if GODOT_WEB
            byte[] bytes = FileAccess.GetFileAsBytes(reports + "/" + latest);
            if (bytes.Length == 0) { status("无法读取最近的出牌统计。"); return; }
            JavaScriptBridge.DownloadBuffer(bytes, latest, "application/json");
#else
            string folder = ProjectSettings.GlobalizePath(reports);
            if (OS.ShellOpen(folder) != Error.Ok) status($"BOT 出牌统计保存于 {folder}");
#endif
        }

        private static Button ButtonFor(Control parent, string name, string title, Action click)
        {
            var button = new Button { Name = name, Text = title, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            UITheme.ApplySecondaryButton(button, shellFeedback: true);
            button.AddThemeFontSizeOverride("font_size", 19);
            parent.AddChild(button);
            button.Pressed += click;
            return button;
        }

        private void Layout()
        {
            bool open = _actions.Visible || Editing;
            _toggle.Text = open ? "收起工具" : "展开工具";
            float half = (_top + (open ? 112 : 58)) * 0.5f;
            _panel.OffsetTop = -half;
            _panel.OffsetBottom = half;
            _summary.Text = Seed is int number ? "已指定种子  " + WebSafeText.Int(number)
                : "随机开局";
            if (_online) _summary.Text += _editable ? "    修改种子后需重新准备" : "    由房主设置种子";
            _summary.AddThemeColorOverride("font_color", Seed.HasValue ? UITheme.Gold : UITheme.Text);
        }

        internal void Update(int? seed, bool available, bool isHost = true)
        {
            bool editable = available && isHost;
            if (Seed == seed && _editable == editable && _setSeed.Disabled == !editable) return;
            Seed = seed;
            _editable = editable;
            _setSeed.Disabled = !editable;
            _setSeed.TooltipText = !isHost ? "只有房主可以修改种子。" : "使用相同的卡组、座位和种子复现开局。";
            if (_import != null) _import.Disabled = !available;
            if (Editing && !editable) { _editor.Hide(); _actions.Show(); }
            Layout();
            if (Editing) Validate();
        }

        private void Toggle()
        {
            bool wasEditing = Editing;
            _actions.Visible = !(_actions.Visible || wasEditing);
            _editor.Hide();
            Layout();
            if (wasEditing) _refresh();
        }

        private void Edit()
        {
            if (!_editable) return;
            _actions.Hide();
            _input.Text = Seed is int seed ? WebSafeText.Int(seed) : "";
            _editor.Show();
            _input.GrabFocus();
            _input.SelectAll();
            Validate();
            _refresh();
        }

        internal static bool TrySeed(string text, out int? seed)
        {
            seed = null;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (!WebSafeText.TryParseInt(text.Trim(), out int value)) return false;
            seed = value;
            return true;
        }

        private void Validate()
        {
            _apply.Disabled = !TrySeed(_input.Text, out _);
            _summary.Text = _apply.Disabled ? "请输入 -2147483648 到 2147483647 之间的整数"
                : _online ? "指定种子双方可见，变更后需重新准备。" : "复现开局时，请保持双方卡组和座位顺序一致。";
            _summary.AddThemeColorOverride("font_color", _apply.Disabled ? UITheme.Danger : UITheme.Text);
        }

        private void Apply()
        {
            if (!Editing || !_editable || !TrySeed(_input.Text, out var seed)) return;
            EndEdit();
            if (Seed != seed) _submit(seed);
        }

        private void EndEdit()
        {
            _editor.Hide();
            _actions.Show();
            Layout();
            _refresh();
        }
    }
}
