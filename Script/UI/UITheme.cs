using Godot;

namespace Script.UI
{
    /// <summary>
    /// 【UI 主题统一 · 2026-10-19】收拢卡组编辑界面（DeckBuilder）的视觉语言，作为**非对战界面**
    /// （主菜单 / 单机房间 / 联机大厅 / 联机房间）的单一配色真源。
    ///
    /// 风格（源自 `DeckBuilder.GetPoolRowStyle` 与各文字色）：**深灰蓝底 + 金色标题 + 灰蓝描边**的暗色卡牌风。
    /// 所有配色 token 与便捷方法集中在此，界面代码只调方法、不抄字面量；日后改主题只动本文件。
    ///
    /// Web 安全红线遵守：不使用 ToLower*/无参 StartsWith/EndsWith/Sort/OrdinalIgnoreCase/Char.IsDigit 等。
    /// </summary>
    public static class UITheme
    {
        // ==================== 配色 token（唯一真源） ====================
        /// <summary>全屏深色底（与联机大厅 Background 同色）。</summary>
        public static readonly Color Background = new Color("#202a35");

        /// <summary>面板背景（深灰蓝，微透明）。</summary>
        public static readonly Color Panel = new Color("#263340");

        /// <summary>面板边框（灰蓝）。</summary>
        public static readonly Color Border = new Color("#536578");

        /// <summary>金色主文字 / 标题。</summary>
        public static readonly Color Gold = new Color(1f, 0.92f, 0.72f, 1f);

        /// <summary>金色（角标 / 强调，略亮）。</summary>
        public static readonly Color GoldBright = new Color(1f, 0.96f, 0.78f, 1f);

        /// <summary>次级灰蓝文字。</summary>
        public static readonly Color Text = new Color("#d0dbe6");

        /// <summary>成功 / 就绪 / 已选。</summary>
        public static readonly Color Success = new Color(0.55f, 0.95f, 0.55f, 1f);

        /// <summary>危险 / 错误 / 未就绪。</summary>
        public static readonly Color Danger = new Color(1f, 0.5f, 0.5f, 1f);

        /// <summary>禁用态。</summary>
        public static readonly Color Disabled = new Color("#a3afbd");

        /// <summary>按钮 hover 底（略亮）。</summary>
        private static readonly Color HoverBg = new Color("#465b71");

        /// <summary>按钮 pressed 底（略暗）。</summary>
        private static readonly Color PressedBg = new Color("#253546");
        private static readonly Color ButtonSurface = new Color("#35485b");
        private static readonly Color ButtonEdge = new Color("#899fb7");
        private static readonly Color InputSurface = new Color("#435870");
        private static readonly Color InputEdge = new Color("#a8c8e4");
        private static readonly Color ReadOnlySurface = new Color("#202b36");

        /// <summary>公共弹窗的暖金细描边；只用于外壳与主操作，不铺满普通选项。</summary>
        private static readonly Color DialogBorder = new Color("#bc9d69");

        /// <summary>主按钮：比面板略暖，和次按钮形成明确主次。</summary>
        private static readonly Color PrimaryBg = new Color("#584630");
        private static readonly Color PrimaryHoverBg = new Color("#6b5538");
        private static readonly Color PrimaryPressedBg = new Color("#473626");

        /// <summary>危险按钮：保留暗底，只用红色描边与文字表达语义。</summary>
        private static readonly Color DangerBg = new Color("#4b3039");
        private static readonly Color DangerHoverBg = new Color("#623944");
        private static readonly Color DangerPressedBg = new Color("#3e2830");

        private static readonly Color DisabledBg = new Color("#2a3542");
        private static readonly Color DisabledBorder = new Color("#657487");
        public const int PanelStroke = 2;
        private const int ControlStroke = 3;

        /// <summary>公共弹窗内容留白；卡面选择窗的测高也使用同一常量。</summary>
        public const float DialogPadding = 14f;
        public const string DialogBackgroundName = "DialogBackground";

        private const string ButtonStyleMeta = "uwpro_button_style";
        private enum ButtonRole { Primary, Secondary, Danger, Featured, Selector }

        // ==================== 便捷方法 ====================

        /// <summary>给 Panel 上深色面板 + 灰蓝边框 + 圆角。</summary>
        public static void ApplyPanel(Panel panel, float opacity = 1f)
        {
            if (panel == null) return;
            var surface = PanelBox(ContentMargin: 12f);
            surface.BgColor = new Color(Panel, opacity);
            panel.AddThemeStyleboxOverride("panel", surface);
        }

        private static StyleBoxFlat _compactPanel;

        /// <summary>给 PanelContainer 上同款面板样式（紧凑内边距）。</summary>
        public static void ApplyPanel(PanelContainer panel)
        {
            if (panel == null) return;
            if (!GodotObject.IsInstanceValid(_compactPanel)) _compactPanel = PanelBox(ContentMargin: 8f);
            panel.AddThemeStyleboxOverride("panel", _compactPanel);
        }

        public static void ApplyInset(ScrollContainer scroll, bool outlined = true, float opacity = 1f)
        {
            if (scroll == null) return;
            var surface = PanelBox(ContentMargin: 0f);
            surface.BgColor = new Color(ReadOnlySurface, opacity);
            if (!outlined) surface.SetBorderWidthAll(0);
            scroll.AddThemeStyleboxOverride("panel", surface);
            ApplyScrollBar(scroll.GetVScrollBar());
            ApplyScrollBar(scroll.GetHScrollBar());
        }

        public static void ApplyScrollBar(ScrollBar bar)
        {
            if (bar == null) return;
            bar.AddThemeStyleboxOverride("scroll", ButtonBox(ReadOnlySurface, Border, PanelStroke, 6, 6));
            bar.AddThemeStyleboxOverride("grabber", ButtonBox(ButtonSurface, ButtonEdge, PanelStroke, 6, 6));
            bar.AddThemeStyleboxOverride("grabber_highlight", ButtonBox(HoverBg, InputEdge, PanelStroke, 6, 6));
            bar.AddThemeStyleboxOverride("grabber_pressed", ButtonBox(PrimaryBg, DialogBorder, PanelStroke, 6, 6));
        }

        public static void ApplySelect(Button button)
        {
            ApplyButton(button, ButtonRole.Selector, shellFeedback: true, compact: button is OptionButton);
            if (button is not OptionButton option) return;
            option.AddThemeConstantOverride("arrow_margin", 6);
            option.AddThemeConstantOverride("modulate_arrow", 1);
            var popup = option.GetPopup();
            PopupTransition.Track(popup);
            var surface = DialogBox();
            surface.SetContentMarginAll(7f);
            popup.AddThemeStyleboxOverride("panel", surface);
            var item = ButtonBox(HoverBg, ButtonEdge, PanelStroke, 6, 3);
            popup.AddThemeStyleboxOverride("hover", item);
            popup.AddThemeColorOverride("font_color", Text);
            popup.AddThemeColorOverride("font_hover_color", Colors.White);
        }

        public static void ApplyCompactButton(Button button) =>
            ApplyButton(button, ButtonRole.Secondary, compact: true);

        public static void ApplyCheckBox(CheckBox check)
        {
            ApplyButton(check, ButtonRole.Secondary, compact: true);
            check.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        }

        public static void ApplyPopup(PopupPanel popup)
        {
            PopupTransition.Track(popup);
            popup.AddThemeStyleboxOverride("panel", DialogBox());
        }

        /// <summary>标题标签：金色 + 指定字号（默认 30）。</summary>
        public static void ApplyTitle(Label label, int fontSize = 30)
        {
            if (label == null) return;
            label.AddThemeColorOverride("font_color", Gold);
            label.AddThemeFontSizeOverride("font_size", fontSize);
        }

        /// <summary>正文 / 次级文字：灰蓝。</summary>
        public static void ApplyBody(Label label)
        {
            if (label != null) label.AddThemeColorOverride("font_color", Text);
        }

        /// <summary>
        /// 公共弹窗外壳：只增加/设置背景皮肤，不改子节点路径、输入路由或窗口测高。
        /// 卡面窗传入现有 PanelContainer；其它代码构建窗留空，在本窗最底层补一个鼠标穿透的 Panel。
        /// </summary>
        public static void ApplyDialogShell(Window window, Control existingPanel = null)
        {
            if (window == null) return;
            PopupTransition.Track(window);
            if (existingPanel != null)
            {
                existingPanel.AddThemeStyleboxOverride("panel", DialogBox());
                return;
            }

            var old = window.GetNodeOrNull<Panel>(DialogBackgroundName);
            if (old != null)
            {
                old.AddThemeStyleboxOverride("panel", DialogBox());
                return;
            }

            var background = new Panel
            {
                Name = DialogBackgroundName,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            background.AddThemeStyleboxOverride("panel", DialogBox());
            window.AddChild(background);
            window.MoveChild(background, 0);   // 背景必须压在所有既有内容下面
        }

        /// <summary>主按钮：暖金描边 + 金色文字（确认 / 开始 / 连接 等）。</summary>
        public static void ApplyPrimaryButton(Button button) => ApplyButton(button, ButtonRole.Primary);

        public static void ApplyPrimaryButton(Button button, bool shellFeedback) =>
            ApplyButton(button, ButtonRole.Primary, shellFeedback);

        /// <summary>次按钮：灰蓝文字 + 灰蓝边框（普通选项 / 返回 / 取消 等）。</summary>
        public static void ApplySecondaryButton(Button button) => ApplyButton(button, ButtonRole.Secondary);

        public static void ApplySecondaryButton(Button button, bool shellFeedback) =>
            ApplyButton(button, ButtonRole.Secondary, shellFeedback);

        /// <summary>首页首要入口使用浅金底和深色文字。</summary>
        public static void ApplyFeaturedButton(Button button) => ApplyButton(button, ButtonRole.Featured, shellFeedback: true);

        /// <summary>危险按钮：暗红底 + 红色描边（投降 / 删除 等）；本批仅提供公共样式。</summary>
        public static void ApplyDangerButton(Button button) => ApplyButton(button, ButtonRole.Danger);

        public static void ApplyDangerButton(Button button, bool shellFeedback) =>
            ApplyButton(button, ButtonRole.Danger, shellFeedback);

        /// <summary>
        /// 给决策窗内尚未显式指定角色的按钮补次按钮皮肤；CheckBox 保持自身图标与状态样式。
        /// 已调用 ApplyPrimaryButton / ApplyDangerButton 的按钮不会被兜底遍历覆盖。
        /// </summary>
        public static void ApplyDialogButtons(Node root)
        {
            if (root == null) return;
            foreach (Node node in root.FindChildren("*", "Button", true, false))
            {
                if (node is not Button button || button is CheckBox || button.HasMeta(ButtonStyleMeta)) continue;
                ApplySecondaryButton(button);
            }
        }

        /// <summary>弹窗正文统一为灰蓝文字；不改自动换行、对齐和尺寸。</summary>
        public static void ApplyDialogText(Node root)
        {
            if (root == null) return;
            foreach (Node node in root.FindChildren("*", "Label", true, false))
                if (node is Label label) ApplyBody(label);
        }

        private static void ApplyButton(Button button, ButtonRole role, bool shellFeedback = false, bool compact = false)
        {
            if (button == null) return;
            button.SetMeta(ButtonStyleMeta, (int)role);

            Color normalBg = ButtonSurface, hoverBg = HoverBg, pressedBg = PressedBg;
            Color normalBorder = ButtonEdge, hoverBorder = InputEdge, pressedBorder = Gold;
            Color normalText = Text, hoverText = Gold, pressedText = Gold;
            if (role == ButtonRole.Primary)
            {
                normalBg = PrimaryBg; hoverBg = PrimaryHoverBg; pressedBg = PrimaryPressedBg;
                normalBorder = DialogBorder; hoverBorder = GoldBright; pressedBorder = GoldBright;
                normalText = Gold; hoverText = GoldBright; pressedText = GoldBright;
            }
            else if (role == ButtonRole.Danger)
            {
                normalBg = DangerBg; hoverBg = DangerHoverBg; pressedBg = DangerPressedBg;
                normalBorder = Danger; hoverBorder = Danger; pressedBorder = Danger;
                normalText = Danger; hoverText = GoldBright; pressedText = GoldBright;
            }
            else if (role == ButtonRole.Featured)
            {
                normalBg = new Color(0.83f, 0.69f, 0.48f);
                hoverBg = new Color(0.93f, 0.80f, 0.59f);
                pressedBg = new Color(0.68f, 0.54f, 0.35f);
                normalBorder = DialogBorder; hoverBorder = GoldBright; pressedBorder = DialogBorder;
                normalText = hoverText = pressedText = new Color(0.10f, 0.08f, 0.07f);
            }
            else if (role == ButtonRole.Selector)
            {
                normalBg = new Color("#3a4055");
                hoverBg = new Color("#484f68");
                pressedBg = new Color("#33384c");
                normalBorder = new Color("#9eaac9");
            }

            if (button.ToggleMode)
            {
                pressedBg = PrimaryBg;
                pressedText = GoldBright;
            }

            if (!compact)
                button.CustomMinimumSize = new Vector2(
                    button.CustomMinimumSize.X, Mathf.Max(36f, button.CustomMinimumSize.Y));
            button.AddThemeColorOverride("font_color", normalText);
            button.AddThemeColorOverride("font_hover_color", hoverText);
            button.AddThemeColorOverride("font_pressed_color", pressedText);
            button.AddThemeColorOverride("font_hover_pressed_color", pressedText);
            button.AddThemeColorOverride("font_focus_color", hoverText);
            button.AddThemeColorOverride("font_disabled_color", Disabled);
            int stroke = shellFeedback || compact ? ControlStroke : PanelStroke;
            float horizontal = compact ? 4f : shellFeedback && button.Alignment == HorizontalAlignment.Left ? 20f : 8f;
            float vertical = compact ? 2f : 8f;
            if (button is CheckBox) horizontal = vertical = 4f;
            // 悬浮动画会直接写入底色，只有这两个状态需要控件独占。
            var normal = ButtonBox(normalBg, normalBorder, stroke, horizontal, vertical, animated: shellFeedback);
            var hover = ButtonBox(hoverBg, hoverBorder, stroke, horizontal, vertical, animated: shellFeedback);
            var pressed = ButtonBox(pressedBg, pressedBorder, stroke, horizontal, vertical);
            var disabled = ButtonBox(DisabledBg, DisabledBorder, stroke, horizontal, vertical);
            button.AddThemeStyleboxOverride("normal", normal);
            button.AddThemeStyleboxOverride("hover", hover);
            button.AddThemeStyleboxOverride("pressed", pressed);
            button.AddThemeStyleboxOverride("hover_pressed", pressed);
            button.AddThemeStyleboxOverride("disabled", disabled);
            var focus = ButtonBox(Colors.Transparent, role == ButtonRole.Danger ? Danger : GoldBright, stroke, expand: shellFeedback);
            if (shellFeedback)
            {
                button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
                AnimateShellHover(button, normal, hover, normalBg, hoverBg);
            }
            button.AddThemeStyleboxOverride("focus", focus);
        }

        private static void AnimateShellHover(Button button, StyleBoxFlat normal, StyleBoxFlat hover,
            Color normalColor, Color hoverColor)
        {
            Tween transition = null;
            button.MouseEntered += () =>
            {
                if (button.Disabled) return;
                transition?.Kill();
                hover.BgColor = normal.BgColor;
                normal.BgColor = normalColor;
                transition = button.CreateTween();
                transition.TweenProperty(hover, "bg_color", hoverColor, 0.10);
            };
            button.MouseExited += () =>
            {
                transition?.Kill();
                if (button.Disabled)
                {
                    normal.BgColor = normalColor;
                    return;
                }
                normal.BgColor = hover.BgColor;
                transition = button.CreateTween();
                transition.TweenProperty(normal, "bg_color", normalColor, 0.12);
            };
        }

        /// <summary>可编辑字段用蓝灰底、浅蓝边框；只读字段退回面板色。</summary>
        public static void ApplyLineEdit(LineEdit edit, bool compact = false)
        {
            if (edit == null) return;
            edit.AddThemeColorOverride("font_color", Colors.White);
            edit.AddThemeColorOverride("font_placeholder_color", Text);
            edit.AddThemeColorOverride("font_uneditable_color", Disabled);
            edit.AddThemeColorOverride("caret_color", GoldBright);
            float margin = compact ? 4f : 8f;
            edit.AddThemeStyleboxOverride("normal", ButtonBox(InputSurface, InputEdge, ControlStroke, margin, 4));
            edit.AddThemeStyleboxOverride("focus", ButtonBox(Colors.Transparent, GoldBright, ControlStroke, margin, 4));
            edit.AddThemeStyleboxOverride("read_only", ButtonBox(ReadOnlySurface, Border, PanelStroke, margin, 4));
        }

        /// <summary>
        /// 【2026-10-20 对战界面】给战场区域面板上「深色半透明 + 细描边 + 圆角」，替换 Godot 默认的浅灰 Panel。
        /// 与菜单面板同源，但透明度更低（要让底下的区域背景透出来）、圆角更大。
        /// </summary>
        public static void ApplyZonePanel(Panel panel, Color? bg = null, Color? border = null, int cornerRadius = 10)
        {
            if (panel == null) return;
            var sb = new StyleBoxFlat
            {
                BgColor = bg ?? new Color(0.06f, 0.07f, 0.09f, 0.62f),
                BorderColor = border ?? new Color(0.30f, 0.32f, 0.40f, 0.55f),
            };
            sb.SetBorderWidthAll(PanelStroke);
            sb.SetCornerRadiusAll(cornerRadius);
            sb.SetContentMarginAll(0f);
            panel.AddThemeStyleboxOverride("panel", sb);
        }

        /// <summary>全屏深色背景（供各界面根节点第一层摆放）。</summary>
        public static ColorRect BackgroundRect()
        {
            var rect = new ColorRect
            {
                Color = Background,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            rect.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            return rect;
        }

        // ==================== 内部 StyleBox 工厂 ====================

        private static StyleBoxFlat PanelBox(float ContentMargin)
        {
            var sb = new StyleBoxFlat { BgColor = Panel, BorderColor = Border };
            sb.SetBorderWidthAll(PanelStroke);
            sb.SetCornerRadiusAll(8);
            sb.SetContentMarginAll(ContentMargin);
            return sb;
        }

        private static StyleBoxFlat DialogBox()
        {
            var sb = new StyleBoxFlat
            {
                BgColor = new Color("#2d3a4a"),
                BorderColor = DialogBorder,
                ShadowColor = new Color(0f, 0f, 0f, 0.38f),
                ShadowSize = 8,
                ShadowOffset = new Vector2(0f, 3f),
            };
            sb.SetBorderWidthAll(PanelStroke);
            sb.SetCornerRadiusAll(10);
            sb.SetContentMarginAll(DialogPadding);
            return sb;
        }

        // 仅接收本类固定调色板和有限布局，不缓存调用方的自定义颜色。
        private static readonly System.Collections.Generic.Dictionary<
            (Color, Color, int, float, float, bool), StyleBoxFlat> ButtonStyles = new();

        private static StyleBoxFlat ButtonBox(Color bg, Color border, int borderWidth,
            float horizontal = 8f, float vertical = 8f, bool animated = false, bool expand = false)
        {
            var key = (bg, border, borderWidth, horizontal, vertical, expand);
            if (!animated && ButtonStyles.TryGetValue(key, out var cached) && GodotObject.IsInstanceValid(cached))
                return cached;
            var sb = new StyleBoxFlat { BgColor = bg, BorderColor = border };
            sb.SetBorderWidthAll(borderWidth);
            sb.SetCornerRadiusAll(6);
            sb.ContentMarginLeft = sb.ContentMarginRight = horizontal;
            sb.ContentMarginTop = sb.ContentMarginBottom = vertical;
            if (expand) sb.SetExpandMarginAll(2f);
            if (!animated) ButtonStyles[key] = sb;
            return sb;
        }
    }
}
