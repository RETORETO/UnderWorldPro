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
        public static readonly Color Background = new Color(0.09f, 0.10f, 0.12f, 1f);

        /// <summary>面板背景（深灰蓝，微透明）。</summary>
        public static readonly Color Panel = new Color(0.12f, 0.13f, 0.16f, 0.95f);

        /// <summary>面板边框（灰蓝）。</summary>
        public static readonly Color Border = new Color(0.34f, 0.35f, 0.42f, 0.9f);

        /// <summary>金色主文字 / 标题。</summary>
        public static readonly Color Gold = new Color(1f, 0.92f, 0.72f, 1f);

        /// <summary>金色（角标 / 强调，略亮）。</summary>
        public static readonly Color GoldBright = new Color(1f, 0.96f, 0.78f, 1f);

        /// <summary>次级灰蓝文字。</summary>
        public static readonly Color Text = new Color(0.75f, 0.75f, 0.80f, 1f);

        /// <summary>成功 / 就绪 / 已选。</summary>
        public static readonly Color Success = new Color(0.55f, 0.95f, 0.55f, 1f);

        /// <summary>危险 / 错误 / 未就绪。</summary>
        public static readonly Color Danger = new Color(1f, 0.5f, 0.5f, 1f);

        /// <summary>禁用态。</summary>
        public static readonly Color Disabled = new Color(0.5f, 0.5f, 0.55f, 1f);

        /// <summary>按钮 hover 底（略亮）。</summary>
        private static readonly Color HoverBg = new Color(0.18f, 0.19f, 0.24f, 1f);

        /// <summary>按钮 pressed 底（略暗）。</summary>
        private static readonly Color PressedBg = new Color(0.15f, 0.16f, 0.20f, 1f);

        /// <summary>公共弹窗的暖金细描边；只用于外壳与主操作，不铺满普通选项。</summary>
        private static readonly Color DialogBorder = new Color(0.62f, 0.55f, 0.39f, 0.92f);

        /// <summary>主按钮：比面板略暖，和次按钮形成明确主次。</summary>
        private static readonly Color PrimaryBg = new Color(0.23f, 0.20f, 0.13f, 1f);
        private static readonly Color PrimaryHoverBg = new Color(0.30f, 0.26f, 0.16f, 1f);
        private static readonly Color PrimaryPressedBg = new Color(0.17f, 0.15f, 0.10f, 1f);

        /// <summary>危险按钮：保留暗底，只用红色描边与文字表达语义。</summary>
        private static readonly Color DangerBg = new Color(0.20f, 0.11f, 0.12f, 1f);
        private static readonly Color DangerHoverBg = new Color(0.28f, 0.14f, 0.15f, 1f);
        private static readonly Color DangerPressedBg = new Color(0.15f, 0.08f, 0.09f, 1f);

        private static readonly Color DisabledBg = new Color(0.12f, 0.13f, 0.16f, 0.6f);
        private static readonly Color DisabledBorder = new Color(0.25f, 0.26f, 0.32f, 0.6f);

        /// <summary>公共弹窗内容留白；卡面选择窗的测高也使用同一常量。</summary>
        public const float DialogPadding = 14f;
        public const string DialogBackgroundName = "DialogBackground";

        private const string ButtonStyleMeta = "uwpro_button_style";
        private enum ButtonRole { Primary, Secondary, Danger, Featured }

        // ==================== 便捷方法 ====================

        /// <summary>给 Panel 上深色面板 + 灰蓝边框 + 圆角。</summary>
        public static void ApplyPanel(Panel panel)
        {
            if (panel != null) panel.AddThemeStyleboxOverride("panel", PanelBox(ContentMargin: 12f));
        }

        /// <summary>给 PanelContainer 上同款面板样式（紧凑内边距）。</summary>
        public static void ApplyPanel(PanelContainer panel)
        {
            if (panel != null) panel.AddThemeStyleboxOverride("panel", PanelBox(ContentMargin: 8f));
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

        private static void ApplyButton(Button button, ButtonRole role, bool shellFeedback = false)
        {
            if (button == null) return;
            button.SetMeta(ButtonStyleMeta, (int)role);

            Color normalBg = Panel, hoverBg = HoverBg, pressedBg = PressedBg;
            Color normalBorder = Border, hoverBorder = Gold, pressedBorder = Gold;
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
                normalBorder = normalBg; hoverBorder = GoldBright; pressedBorder = pressedBg;
                normalText = hoverText = pressedText = new Color(0.10f, 0.08f, 0.07f);
            }

            button.CustomMinimumSize = new Vector2(
                button.CustomMinimumSize.X, Mathf.Max(36f, button.CustomMinimumSize.Y));
            button.AddThemeColorOverride("font_color", normalText);
            button.AddThemeColorOverride("font_hover_color", hoverText);
            button.AddThemeColorOverride("font_pressed_color", pressedText);
            button.AddThemeColorOverride("font_hover_pressed_color", shellFeedback ? pressedText : hoverText);
            button.AddThemeColorOverride("font_focus_color", hoverText);
            button.AddThemeColorOverride("font_disabled_color", shellFeedback ? Text.Darkened(0.16f) : Disabled);
            var normal = ButtonBox(normalBg, normalBorder);
            var hover = ButtonBox(hoverBg, hoverBorder);
            var pressed = ButtonBox(pressedBg, pressedBorder);
            var hoverPressed = ButtonBox(shellFeedback ? pressedBg : hoverBg, pressedBorder);
            var disabled = ButtonBox(DisabledBg, DisabledBorder);
            if (shellFeedback && button.Alignment == HorizontalAlignment.Left)
            {
                foreach (var style in new[] { normal, hover, pressed, hoverPressed, disabled })
                {
                    style.ContentMarginLeft = 20f;
                    style.ContentMarginRight = 20f;
                }
            }
            button.AddThemeStyleboxOverride("normal", normal);
            button.AddThemeStyleboxOverride("hover", hover);
            button.AddThemeStyleboxOverride("pressed", pressed);
            button.AddThemeStyleboxOverride("hover_pressed", hoverPressed);
            button.AddThemeStyleboxOverride("disabled", disabled);
            var focus = ButtonBox(Colors.Transparent, role == ButtonRole.Danger ? Danger : GoldBright, 2);
            if (shellFeedback)
            {
                button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
                focus.SetExpandMarginAll(3f);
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

        /// <summary>输入框：深底 + 灰蓝边框 + 金色文字。</summary>
        public static void ApplyLineEdit(LineEdit edit)
        {
            if (edit == null) return;
            edit.AddThemeColorOverride("font_color", Gold);
            edit.AddThemeColorOverride("font_placeholder_color", Text);
            edit.AddThemeStyleboxOverride("normal", ButtonBox(Panel, Border));
            edit.AddThemeStyleboxOverride("focus", ButtonBox(HoverBg, Gold));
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
            sb.SetBorderWidthAll(1);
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
            sb.SetBorderWidthAll(1);
            sb.SetCornerRadiusAll(8);
            sb.SetContentMarginAll(ContentMargin);
            return sb;
        }

        private static StyleBoxFlat DialogBox()
        {
            var sb = new StyleBoxFlat
            {
                BgColor = new Color(0.10f, 0.11f, 0.14f, 0.98f),
                BorderColor = DialogBorder,
                ShadowColor = new Color(0f, 0f, 0f, 0.38f),
                ShadowSize = 8,
                ShadowOffset = new Vector2(0f, 3f),
            };
            sb.SetBorderWidthAll(1);
            sb.SetCornerRadiusAll(10);
            sb.SetContentMarginAll(DialogPadding);
            return sb;
        }

        private static StyleBoxFlat ButtonBox(Color bg, Color border, int borderWidth = 1)
        {
            var sb = new StyleBoxFlat { BgColor = bg, BorderColor = border };
            sb.SetBorderWidthAll(borderWidth);
            sb.SetCornerRadiusAll(6);
            sb.SetContentMarginAll(8);
            return sb;
        }
    }
}
