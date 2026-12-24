using Godot;
using Script.IO;

namespace Script.UI
{
    internal enum HandPlayMode { Drag, Click, Both }

    internal static class HandControls
    {
        private const string Path = "user://hand_controls.cfg";
        internal static HandPlayMode DefaultFor(bool mobile) => mobile ? HandPlayMode.Click : HandPlayMode.Drag;
        internal static HandPlayMode DeviceDefault => DefaultFor(IsPhone());
        private static bool IsPhone()
        {
            if (OS.HasFeature("mobile") || OS.HasFeature("web_android") || OS.HasFeature("web_ios")) return true;
#if GODOT_WEB
            using var mobile = JavaScriptBridge.Eval("/Mobile|Android|iPhone|iPad|iPod/i.test(navigator.userAgent)");
            return mobile.AsBool();
#else
            return false;
#endif
        }
        internal static HandPlayMode Mode { get; private set; } = Load();
        internal static bool Click => Mode != HandPlayMode.Drag;
        internal static bool Drag => Mode != HandPlayMode.Click;

        private static HandPlayMode Load()
        {
            using var config = new ConfigFile();
            if (config.Load(Path) != Error.Ok) return DeviceDefault;
            int value = config.GetValue("controls", "hand", -1).AsInt32();
            return value is >= 0 and <= 2 ? (HandPlayMode)value : DeviceDefault;
        }

        internal static bool Save(HandPlayMode mode)
        {
            Mode = mode;
            using var config = new ConfigFile();
            config.SetValue("controls", "hand", (int)mode);
            return config.Save(Path) == Error.Ok;
        }
    }

    internal static class GameHints
    {
        private const string Path = "user://game_hints.cfg";
        internal static bool ConfirmPass { get; private set; } = Load();

        private static bool Load()
        {
            using var config = new ConfigFile();
            return config.Load(Path) != Error.Ok || config.GetValue("game", "confirm_pass", true).AsBool();
        }

        internal static bool Save(bool enabled)
        {
            ConfirmPass = enabled;
            using var config = new ConfigFile();
            config.SetValue("game", "confirm_pass", enabled);
            return config.Save(Path) == Error.Ok;
        }
    }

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
            tabs.AddTab("操作");
            tabs.AddTab("游戏");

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
                Value = GameSfx.VolumePercent, CustomMinimumSize = new Vector2(0, 48),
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
                Value = CardHoverPreview.DefaultPercent, Visible = false, CustomMinimumSize = new Vector2(0,48) };
            zoom.AddThemeStyleboxOverride("slider", track);
            zoom.AddThemeStyleboxOverride("grabber_area", fill);
            zoom.AddThemeStyleboxOverride("grabber_area_highlight", fill);
            box.AddChild(zoom);
            var mode = new OptionButton { Name = "HandPlayMode", Visible = false, CustomMinimumSize = new Vector2(0, 48) };
            mode.AddItem("仅拖拽");
            mode.AddItem("仅点击发动");
            mode.AddItem("两者同时启用");
            mode.Select((int)HandControls.Mode);
            UITheme.ApplySelect(mode);
            box.AddChild(mode);
            void DescribeControls() => _status.Text = HandControls.Mode switch
            {
                HandPlayMode.Drag => "从手牌拖出箭头，松手打出。点击手牌可查看卡牌。",
                HandPlayMode.Click => "点击手牌查看，点「打出」后按提示选择目标。",
                _ => "可拖出箭头，也可点击手牌后选择「打出」。"
            };
            void ChangeControls(int index)
            {
                mode.Select(index);
                if (HandControls.Save((HandPlayMode)index)) DescribeControls();
                else _status.Text = "无法保存操作设置，本次调整仅在当前游戏中生效。";
            }
            mode.ItemSelected += index => ChangeControls((int)index);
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

            var hints = new CheckBox
            {
                Name = "ConfirmPass", Text = "强化提示", Visible = false, ButtonPressed = GameHints.ConfirmPass,
                CustomMinimumSize = new Vector2(0, 48)
            };
            UITheme.ApplyCheckBox(hints);
            var motion = new CheckBox
            {
                Name = "GlowMotion", Text = "动态高亮", Visible = false, ButtonPressed = CardGlow.Motion,
                CustomMinimumSize = hints.CustomMinimumSize
            };
            UITheme.ApplyCheckBox(motion);
            motion.Toggled += enabled => CardGlow.Motion = enabled;
            box.AddChild(motion);
            box.MoveChild(motion, _status.GetIndex());
            box.AddChild(hints);
            box.MoveChild(hints, _status.GetIndex());
            void DescribeHints() => _status.Text = "自己行动时堆叠为空，或即将跳过对抗步骤，手动、自动和智能让过均需确认。";
            hints.Toggled += enabled =>
            {
                if (GameHints.Save(enabled)) DescribeHints();
                else _status.Text = "无法保存强化提示，本次调整仅在当前游戏中生效。";
            };

            var buttons = new HBoxContainer();
            buttons.AddThemeConstantOverride("separation", 14);
            box.AddChild(buttons);
            var reset = MakeButton("Reset", "恢复默认");
            reset.Pressed += () =>
            {
                if (tabs.CurrentTab == 3) { motion.ButtonPressed = hints.ButtonPressed = true; return; }
                if (tabs.CurrentTab == 2) { ChangeControls((int)HandControls.DeviceDefault); return; }
                if (tabs.CurrentTab == 1) { zoom.Value = 115; return; }
                _slider.Value = GameSfx.DefaultVolume;
                Preview();
            };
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
                _slider.Visible = preview.Visible = index == 0;
                mode.Visible = index == 2;
                motion.Visible = hints.Visible = index == 3;
                _value.Visible = index is 0 or 1;
                if (hints.Visible) { label.Text = "让过确认"; DescribeHints(); return; }
                if (mode.Visible) { label.Text = "默认操作模式"; DescribeControls(); return; }
                label.Text = video ? "默认卡片悬浮大小" : "音效音量";
                if (video) VideoLabel(); else RefreshLabel();
            };
            zoom.ValueChanged += value =>
            {
                VideoLabel();
                if (!CardHoverPreview.SetDefaultPercent((int)value)) _status.Text = "无法保存视频设置，本次调整仅在当前游戏中生效。";
            };

            AboutToPopup += () =>
            {
                mode.Select((int)HandControls.Mode);
                zoom.SetValueNoSignal(CardHoverPreview.DefaultPercent);
                _slider.SetValueNoSignal(GameSfx.VolumePercent);
                hints.SetPressedNoSignal(GameHints.ConfirmPass);
                if (tabs.CurrentTab == 3) DescribeHints();
                else if (tabs.CurrentTab == 2) DescribeControls();
                else if (tabs.CurrentTab == 1) VideoLabel();
                else RefreshLabel();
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

        internal void YieldToMatch()
        {
            if (!Visible) return;
            CloseSettings(animate: false);
        }

        private void Dismiss() => CloseSettings(animate: true);

        private void CloseSettings(bool animate)
        {
            _saveTimer.Stop();
            Save();
            PopupTransition.Close(this, animate: animate);
        }
    }
}
