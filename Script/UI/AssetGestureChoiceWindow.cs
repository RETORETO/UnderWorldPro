using System;
using Godot;

namespace Script.UI
{
    /// <summary>
    /// 【WM086·2026-12-01 用户口径】资产区双击手势二选一：**从资产区打出** / **横置产费**。
    ///
    /// 【2026-12-03·S01】本类同时承担「计划双击」的二选一（**推进** / **发动快速行动能力**）：
    /// 那些场景要求"取消零提交"，故 `Init` 增加可选的取消项；不传时行为与原先完全一致
    /// （强制二选一、无取消按钮、点窗外不关闭）。
    ///
    /// 为什么需要独立窗（而不是复用 `OnlinePayOrTapWindow`）：那个窗的语义是「准备维护：支付 or 横置」，
    /// 由**服务端下发的决策请求**驱动；这里是纯客户端的手势歧义——服务端根本不知道玩家双击时想干什么，
    /// 两条路都是既有意图（`PlayCard` / `TapForMana`），只是同一张卡两条都合法。混用会让后来者
    /// 以为资产区双击也是一次服务端决策请求。
    ///
    /// 本类为纯 View：不引用任何 Manager、不写 Model；标题/文案/置灰全部由调用方（ArenaOl）注入。
    /// 与 `OnlineNoticeWindow` / `OnlinePayOrTapWindow` 保持同一套视觉纪律（`ChoiceWindowLayout`）。
    /// </summary>
    [GlobalClass]
    public partial class AssetGestureChoiceWindow : Window
    {
        private VBoxContainer _buttonBox;
        private Label _hintLabel;
        private Action _onPlay;
        private Action _onTap;
        private Action _onCancel;
        private bool _playDisabled;
        private bool _tapDisabled;
        private bool _dismissed;
        private Button _playButton;
        private Button _tapButton;
        private Button _cancelButton;

        /// <summary>【测试观测口】三个按钮（与玩家点击走同一条 `Pressed` 回调；未建的为 null）。</summary>
        internal Button PlayButtonForTest => _playButton;
        internal Button TapButtonForTest => _tapButton;
        internal Button CancelButtonForTest => _cancelButton;

        /// <summary>窗口被任一选项关闭时回调，供调用方清空引用。</summary>
        public Action OnClosed;

        public override void _Ready()
        {
            Title = "选择手势";
            // 可取消的窗（计划双击）允许用标题栏 × 关闭：等同"取消"，零提交。
            // 不可取消的窗（资产区）保持原纪律：× 不承担语义（调用方靠 IsInstanceValid 兜底）。
            CloseRequested += () =>
            {
                if (GuiDisableInput) return;
                if (_onCancel != null) CompleteCancel();
            };

            var root = new Control();
            root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            root.MouseFilter = Control.MouseFilterEnum.Ignore;
            AddChild(root);
            UITheme.ApplyDialogShell(this);

            var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            box.AddThemeConstantOverride("separation", 8);

            var scroll = new ScrollContainer
            {
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            };
            scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            scroll.OffsetLeft = ChoiceWindowLayout.SideMargin;
            scroll.OffsetRight = -ChoiceWindowLayout.SideMargin;
            scroll.OffsetTop = ChoiceWindowLayout.TitleBar;   // 给标题栏留空间
            scroll.OffsetBottom = -ChoiceWindowLayout.BottomMargin;
            scroll.AddChild(box);
            root.AddChild(scroll);

            _hintLabel = new Label
            {
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            _hintLabel.Visible = false;
            box.AddChild(_hintLabel);

            _buttonBox = box;
            // 不连接 FocusExited：点窗口外不关闭（强制二选一）。
            Size = new Vector2I(ChoiceWindowLayout.DefaultWidth, ChoiceWindowLayout.MinHeight);
        }

        /// <summary>
        /// 初始化（须在 <c>AddChild</c> 之后调用，确保 <c>_Ready</c> 已建好控件）。
        /// playDisabled/tapDisabled 由调用方按"此刻这条路是否可行"注入；两个都置灰时保留窗口
        /// （调用方应在两条都不可行时**根本不弹窗**，这里只做防呆）。
        /// </summary>
        public void Init(string title, string playLabel, bool playDisabled, string tapLabel,
            bool tapDisabled, Action onPlay, Action onTap, string hint = null,
            string cancelLabel = null, Action onCancel = null)
        {
            if (_buttonBox == null) return;
            if (!string.IsNullOrEmpty(title)) Title = title;
            _playDisabled = playDisabled;
            _tapDisabled = tapDisabled;
            _onPlay = onPlay;
            _onTap = onTap;
            _onCancel = onCancel;

            foreach (Node child in _buttonBox.GetChildren())
            {
                if (child == _hintLabel) continue;
                _buttonBox.RemoveChild(child);
                child.QueueFree();
            }

            if (_hintLabel != null)
            {
                _hintLabel.Text = hint ?? "";
                _hintLabel.Visible = !string.IsNullOrEmpty(hint);
            }

            var play = new Button { Text = playLabel, Disabled = playDisabled };
            UITheme.ApplyPrimaryButton(play);
            play.Pressed += () => Complete(true);
            _buttonBox.AddChild(play);
            _playButton = play;

            var tap = new Button { Text = tapLabel, Disabled = tapDisabled };
            UITheme.ApplySecondaryButton(tap);
            tap.Pressed += () => Complete(false);
            _buttonBox.AddChild(tap);
            _tapButton = tap;

            if (!string.IsNullOrEmpty(cancelLabel))
            {
                var cancel = new Button { Text = cancelLabel };
                cancel.Pressed += CompleteCancel;
                _buttonBox.AddChild(cancel);
                _cancelButton = cancel;
            }

            UITheme.ApplyDialogText(_buttonBox);
            ChoiceWindowLayout.WrapAndFit(this, _buttonBox, ChoiceWindowLayout.DefaultWidth);
        }

        /// <summary>「打出」是否置灰（供测试/外部查询）。</summary>
        public bool PlayDisabled => _playDisabled;

        /// <summary>「横置产费」是否置灰（供测试/外部查询）。</summary>
        public bool TapDisabled => _tapDisabled;

        /// <summary>取消：关闭窗口且**不执行任何一个选项**（零提交），供"可选但不必选"的歧义窗使用。</summary>
        private void CompleteCancel()
        {
            if (_dismissed) return;
            _dismissed = true;
            var cancelCb = _onCancel;
            var closed = OnClosed;
            PopupTransition.Close(this, free: true);
            closed?.Invoke();
            cancelCb?.Invoke();
        }

        private void Complete(bool play)
        {
            if (_dismissed) return;
            if (play && _playDisabled) return;   // 置灰项不可选（双重防呆）
            if (!play && _tapDisabled) return;
            _dismissed = true;
            var playCb = _onPlay;
            var tapCb = _onTap;
            var closed = OnClosed;
            // 打出可能立刻进入场上选目标。先解除当前窗口的输入占用。
            PopupTransition.Close(this, free: true);
            closed?.Invoke();
            if (play) playCb?.Invoke(); else tapCb?.Invoke();
        }
    }
}
