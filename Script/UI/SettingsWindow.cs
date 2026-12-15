using Godot;
using Script.IO;

namespace Script.UI
{
    internal partial class SettingsWindow : Window
    {
        private HSlider _slider;
        private Label _value;
        private Label _status;
        private Timer _saveTimer;
        private bool _dirty;

        public override void _Ready()
        {
            Title = "设置";
            Size = new Vector2I(760, 408);
            Borderless = true;
            Transient = true;
            Exclusive = true;
            Unresizable = true;
            UITheme.ApplyDialogShell(this);
            CloseRequested += Dismiss;
            WindowInput += ev =>
            {
                if (ev.IsActionPressed("ui_cancel"))
                {
                    SetInputAsHandled();
                    Dismiss();
                }
            };

            var box = new VBoxContainer { Name = "Content" };
            AddChild(box);
            box.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            box.OffsetLeft = 36;
            box.OffsetTop = 26;
            box.OffsetRight = -36;
            box.OffsetBottom = -26;
            box.AddThemeConstantOverride("separation", 14);
            var title = new Label { Text = "设置" };
            UITheme.ApplyTitle(title, 32);
            box.AddChild(title);

            var tabs = new TabBar { Name = "Tabs", TabAlignment = TabBar.AlignmentMode.Center };
            tabs.AddThemeFontSizeOverride("font_size", 22);
            tabs.AddThemeColorOverride("font_selected_color", UITheme.Gold);
            tabs.AddThemeColorOverride("font_disabled_color", UITheme.Disabled);
            var active = new StyleBoxFlat { BgColor = UITheme.Panel, BorderColor = UITheme.Gold, BorderWidthBottom = 3 };
            active.SetContentMarginAll(10);
            active.ContentMarginLeft = active.ContentMarginRight = 48;
            tabs.AddThemeStyleboxOverride("tab_selected", active);
            var inactive = new StyleBoxEmpty();
            inactive.SetContentMarginAll(10);
            inactive.ContentMarginLeft = inactive.ContentMarginRight = 48;
            tabs.AddThemeStyleboxOverride("tab_disabled", inactive);
            box.AddChild(tabs);
            tabs.AddTab("音效");
            tabs.AddTab("视频");
            foreach (string tab in new[] { "操作", "游戏" })
            {
                tabs.AddTab(tab);
                tabs.SetTabDisabled(tabs.TabCount - 1, true);
                tabs.SetTabTooltip(tabs.TabCount - 1, "暂未开放");
            }

            var row = new HBoxContainer();
            box.AddChild(row);
            var label = new Label { Text = "音效音量", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            UITheme.ApplyBody(label);
            label.AddThemeFontSizeOverride("font_size", 23);
            row.AddChild(label);
            _value = new Label();
            UITheme.ApplyTitle(_value, 24);
            row.AddChild(_value);

            _slider = new HSlider
            {
                Name = "Volume", MinValue = 0, MaxValue = GameSfx.MaxVolume, Step = 1,
                Value = GameSfx.VolumePercent, CustomMinimumSize = new Vector2(0, 34),
                TickCount = 3, TicksOnBorders = true
            };
            var track = new StyleBoxFlat { BgColor = UITheme.Border, ContentMarginTop = 4, ContentMarginBottom = 4 };
            track.SetCornerRadiusAll(4);
            _slider.AddThemeStyleboxOverride("slider", track);
            var fill = (StyleBoxFlat)track.Duplicate();
            fill.BgColor = UITheme.Gold;
            _slider.AddThemeStyleboxOverride("grabber_area", fill);
            _slider.AddThemeStyleboxOverride("grabber_area_highlight", fill);
            box.AddChild(_slider);
            var zoom = new HSlider { Name = "PreviewScale", MinValue = 75, MaxValue = 175, Step = 5,
                Value = CardHoverPreview.DefaultPercent, Visible = false, CustomMinimumSize = new Vector2(0,34) };
            zoom.AddThemeStyleboxOverride("slider", track);
            zoom.AddThemeStyleboxOverride("grabber_area", fill);
            zoom.AddThemeStyleboxOverride("grabber_area_highlight", fill);
            box.AddChild(zoom);
            _status = new Label
            {
                SizeFlagsVertical = Control.SizeFlags.ExpandFill,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                ClipText = true
            };
            UITheme.ApplyBody(_status);
            _status.AddThemeFontSizeOverride("font_size", 18);
            box.AddChild(_status);
            RefreshLabel();

            var buttons = new HBoxContainer();
            buttons.AddThemeConstantOverride("separation", 14);
            box.AddChild(buttons);
            var reset = MakeButton("Reset", "恢复默认");
            reset.Pressed += () => { if (tabs.CurrentTab == 1) { zoom.Value = 115; return; } _slider.Value = GameSfx.DefaultVolume; Preview(); };
            buttons.AddChild(reset);
            buttons.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
            var preview = MakeButton("Preview", "试听");
            preview.Pressed += Preview;
            buttons.AddChild(preview);
            var done = MakeButton("Done", "完成");
            UITheme.ApplyPrimaryButton(done);
            done.Pressed += Dismiss;
            buttons.AddChild(done);

            void VideoLabel()
            {
                _value.Text = WebSafeText.Int((int)zoom.Value) + "%";
                _status.Text = "默认 115%　·　预览高度最多占屏幕的三分之二";
            }
            tabs.TabChanged += index =>
            {
                bool video = index == 1;
                zoom.Visible = video;
                _slider.Visible = preview.Visible = !video;
                label.Text = video ? "默认卡片悬浮大小" : "音效音量";
                if (video) VideoLabel(); else RefreshLabel();
            };
            zoom.ValueChanged += value =>
            {
                VideoLabel();
                if (!CardHoverPreview.SetDefaultPercent((int)value)) _status.Text = "无法保存视频设置，本次调整仅在当前游戏中生效。";
            };

            _saveTimer = new Timer { OneShot = true, WaitTime = 0.35 };
            AddChild(_saveTimer);
            _saveTimer.Timeout += Save;
            _slider.ValueChanged += value =>
            {
                GameSfx.SetVolume((int)value);
                RefreshLabel();
                _dirty = true;
                _saveTimer.Start();
            };
            _slider.DragEnded += changed => { if (changed) Preview(); };
        }

        private static Button MakeButton(string name, string text)
        {
            var button = new Button { Name = name, Text = text, CustomMinimumSize = new Vector2(136, 50) };
            button.AddThemeFontSizeOverride("font_size", 21);
            UITheme.ApplySecondaryButton(button);
            return button;
        }

        private void RefreshLabel()
        {
            _value.Text = WebSafeText.Int(GameSfx.VolumePercent) + "%";
            _status.Text = GameSfx.VolumePercent == 0 ? "已静音，向右拖动可恢复声音。" : "0% 静音　·　100% 默认　·　200% 最大";
        }

        private void Preview() => _status.Text = GameSfx.Preview();

        private void Save()
        {
            if (!_dirty) return;
            _dirty = !GameSfx.SaveVolume();
            if (_dirty) _status.Text = "无法保存设置，本次调整仅在当前游戏中生效。";
        }

        private void Dismiss()
        {
            _saveTimer.Stop();
            Save();
            PopupTransition.Close(this);
        }
    }
}
