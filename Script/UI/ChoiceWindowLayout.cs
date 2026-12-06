using Godot;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-14·用户实测】决策窗/选择窗的「**长文本自动换行** + **窗口按内容撑大**」单一实现。
    ///
    /// 背景（用户原话）："游戏中有很多需要玩家选择的 UI 窗，例如一张有分支的卡打出的时候需要玩家选择
    /// 用哪个分支的效果，但是这类效果有的时候长度过长又没有换行，在窗口内看不见"。
    /// 根因有两条，都在这一层收敛：
    ///  ① **按钮不换行**：`Button` 默认 `AutowrapMode = Off`，卡文分支的长句子（"选择一项：…；否则…"）
    ///     被画成一行，超出窗宽的部分直接看不见（`ClipText=false` 时只是把按钮最小宽度撑大，窗口仍按旧宽度绘制）。
    ///  ② **窗口高度靠"选项个数 × 46"猜**：`Size = (460, clamp(90 + n*46, …))` 与实际内容无关，
    ///     一旦某一项换行或含 `ItemList`（卡名搜索）/长提示，末尾的「确认」就被挤到窗外——
    ///     用户实测：「通缉令的卡名搜索框，界面不拉大完全看不到确认按钮」。
    ///
    /// 纪律：
    ///  · 换行高度**自己量**（`Font.GetMultilineStringSize` + 主题样式盒内边距），不依赖"等一帧再看
    ///    `GetCombinedMinimumSize()`"——那样在无头测试/首帧里拿到的是旧值，窗口会算小；
    ///  · 内容高度**自己累加**（`MeasureContentHeight`），同理不用容器的缓存最小尺寸
    ///    （`CustomMinimumSize` 变更后的最小尺寸重算是延迟的）；
    ///  · 撑大只到窗口可视区为止（{@link MaxViewportMargin} 留边），再高就交给调用方的 `ScrollContainer` 滚动，
    ///    保证末位按钮（确认/取消）永远可达。
    /// </summary>
    public static class ChoiceWindowLayout
    {
        /// <summary>内容区左右留白（窗口边缘到控件）。</summary>
        public const int SideMargin = 14;

        /// <summary>标题栏占位：嵌入式子窗口的标题栏画在窗口矩形**内**，内容必须从这条线以下开始。</summary>
        public const int TitleBar = 30;

        /// <summary>内容区底部留白。</summary>
        public const int BottomMargin = 12;

        /// <summary>默认窗宽（原 460 太窄：长句一行只能放十几个字）。</summary>
        public const int DefaultWidth = 520;

        /// <summary>宽窗宽（卡名搜索＝输入框 + 候选列表 + 确认/放弃，需要更宽）。</summary>
        public const int WideWidth = 640;

        /// <summary>窗口最小高度（只有一行提示时也不至于挤成一条）。</summary>
        public const int MinHeight = 170;

        /// <summary>竖向滚动条出现时吃掉的宽度（内容按"最窄情形"量，避免滚动条一出现就多换一行）。</summary>
        public const int ScrollBarAllowance = 16;

        /// <summary>窗口相对可视区四周留出的边距（保证标题栏/按钮不出屏）。</summary>
        public const int MaxViewportMargin = 60;

        /// <summary>给定窗宽下，控件实际可用的文字宽度（换行按这个宽度量）。</summary>
        public static float ContentWidth(int windowWidth)
            => Mathf.Max(120f, windowWidth - 2 * SideMargin - ScrollBarAllowance);

        /// <summary>
        /// 不含滚动条占位的内容宽度（窗口装得下时用这个量——量窄了会多换一行、多留一条空白）。
        /// </summary>
        public static float ExactContentWidth(int windowWidth)
            => Mathf.Max(120f, windowWidth - 2 * SideMargin);

        /// <summary>
        /// 内容区最多能有多高（再高就得靠竖滚）。用于判定"要不要为滚动条让宽度"。
        /// </summary>
        public static float MaxContentHeight(Window win)
        {
            Vector2 vp = win?.GetTree()?.Root?.GetVisibleRect().Size ?? new Vector2(1920f, 1080f);
            if (vp.X <= 1f || vp.Y <= 1f) vp = new Vector2(1920f, 1080f);
            float maxH = Mathf.Max(240f, vp.Y - MaxViewportMargin);
            return Mathf.Max(60f, maxH - TitleBar - BottomMargin);
        }

        /// <summary>
        /// 一步到位：给内容套换行 → 量高 → 撑大窗口。
        ///
        /// 两趟量高：先按**不含滚动条**的内容宽度量（绝大多数决策窗都装得下 ⇒ 不留无谓空白行）；
        /// 只有内容高过屏幕、注定要出竖滚动条时，才按扣掉滚动条的宽度**重新换行再量**
        /// （否则滚动条一出现宽度就少十几个像素，刚量好的行数又会多一行、末行被裁）。
        /// 调用方须保证内容外层是 `ScrollContainer`（撑到屏幕上限后靠滚动保证末位按钮可达）。
        /// </summary>
        public static void WrapAndFit(Window win, Control content, int width)
        {
            ApplyWrapTree(content, ExactContentWidth(width));
            float h = MeasureContentHeight(content);
            if (h > MaxContentHeight(win))
            {
                ApplyWrapTree(content, ContentWidth(width));
                h = MeasureContentHeight(content);
            }
            FitToContent(win, h, width);
        }

        /// <summary>
        /// 给单个控件套上"自动换行 + 按内容宽度算高"。
        /// `expandFill`：控件是否横向跟随容器铺满（只有容器的**直接子节点**才该为 true；
        /// 横排行里的 `−`/`+` 小按钮必须是 false，否则行布局会被撑坏）。
        /// </summary>
        public static void ApplyWrap(Control c, float width, bool expandFill)
        {
            if (c == null || !GodotObject.IsInstanceValid(c)) return;
            if (c is Button btn)
            {
                if (expandFill) btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                if (string.IsNullOrEmpty(btn.Text)) return;
                btn.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                btn.ClipText = false;      // 允许纵向撑高（ClipText=true 只裁横向，与换行配合会丢行）
                float h = MeasureHeight(btn, btn.Text, width) + 2f;   // +2：字型上下裸露的 1px 余量
                if (h > btn.CustomMinimumSize.Y)
                    btn.CustomMinimumSize = new Vector2(btn.CustomMinimumSize.X, h);
            }
            else if (c is Label lb)
            {
                if (expandFill) lb.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                if (string.IsNullOrEmpty(lb.Text)) return;
                lb.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                float h = MeasureHeight(lb, lb.Text, width) + 2f;
                if (h > lb.CustomMinimumSize.Y)
                    lb.CustomMinimumSize = new Vector2(lb.CustomMinimumSize.X, h);
            }
        }

        /// <summary>
        /// 递归给一棵子树套换行。横排行（`HBoxContainer`）里的控件只有半个窗宽可用
        /// （另一半被 `− n +` 之类的按钮占着），按 `width * 0.5` 保守量——宁可留白，不能裁字。
        /// </summary>
        public static void ApplyWrapTree(Node parent, float width)
        {
            if (parent == null || !GodotObject.IsInstanceValid(parent)) return;
            bool expand = parent is VBoxContainer;   // 只有竖排容器的直接子节点该铺满宽度
            foreach (Node node in parent.GetChildren())
            {
                if (node is not Control c || !GodotObject.IsInstanceValid(c)) continue;
                ApplyWrap(c, width, expand);
                if (c is Container)
                    ApplyWrapTree(c, c is HBoxContainer ? Mathf.Max(140f, width * 0.5f) : width);
            }
        }

        /// <summary>某个控件（含子树）在当前换行设置下需要的高度。</summary>
        public static float MeasureContentHeight(Control c)
        {
            if (c == null || !GodotObject.IsInstanceValid(c)) return 0f;
            if (c is VBoxContainer box)
            {
                float sum = 0f;
                int n = 0;
                foreach (Node node in box.GetChildren())
                {
                    if (node is not Control cc || !GodotObject.IsInstanceValid(cc) || !cc.Visible) continue;
                    sum += MeasureContentHeight(cc);
                    n++;
                }
                if (n > 1) sum += box.GetThemeConstant("separation") * (n - 1);
                return sum;
            }
            if (c is HBoxContainer row)
            {
                float max = 0f;
                foreach (Node node in row.GetChildren())
                {
                    if (node is not Control cc || !GodotObject.IsInstanceValid(cc) || !cc.Visible) continue;
                    max = Mathf.Max(max, MeasureContentHeight(cc));
                }
                return max;
            }
            // 叶子控件：优先用我们**刚写进去**的最小高度（`CustomMinimumSize` 是即时值，
            // 而 `GetCombinedMinimumSize()` 对容器树要等一次延迟重算才是新值）。
            float own = c.CustomMinimumSize.Y;
            return own > 0f ? own : c.GetCombinedMinimumSize().Y;
        }

        /// <summary>
        /// 按内容把窗口撑大（宽高都钳制在可视区内，见 `MaxViewportMargin`）。
        /// `contentHeight`：内容区（不含标题栏/留白）需要的高度，取 `MeasureContentHeight(_buttonBox)`。
        /// </summary>
        public static void FitToContent(Window win, float contentHeight, int width)
        {
            if (win == null || !GodotObject.IsInstanceValid(win)) return;

            Vector2 vp = win.GetTree()?.Root?.GetVisibleRect().Size ?? new Vector2(1920f, 1080f);
            if (vp.X <= 1f || vp.Y <= 1f) vp = new Vector2(1920f, 1080f);   // 视口还没落定时按 1080p 兜底

            int maxW = Mathf.Max(320, (int)vp.X - MaxViewportMargin);
            int maxH = Mathf.Max(240, (int)vp.Y - MaxViewportMargin);

            int w = Mathf.Clamp(width, 320, maxW);
            int h = (int)Mathf.Ceil(TitleBar + contentHeight + BottomMargin);
            h = Mathf.Clamp(h, MinHeight, maxH);

            win.Size = new Vector2I(w, h);
        }

        /// <summary>
        /// 文字区比控件本身窄多少（除样式盒内边距之外）。
        ///
        /// `CheckBox` 的文字要排在勾选框后面：headless 实测 500 宽的勾选框，文字实际按 ~470 换行
        /// （500 − 上下内边距 8 − 勾选框图标及间距 ~22）。漏掉这 30px 就会把行数少量，
        /// 表现为勾选项最后一行文字被裁掉——勾选类决策（展示手牌 / 开局调度）正是靠它保命的。
        /// </summary>
        private static float ExtraTextInset(Control c) => c is CheckBox ? 30f : 0f;

        /// <summary>
        /// 量一个控件里 `text` 在 `width` 宽下换行后要占的高度（含主题样式盒的上下内边距）。
        ///
        /// 校准（headless 实测）：`Button` 的最小高度 == `GetMultilineStringSize(...).Y + 上下内边距`；
        /// `Label` 还要再加每行的 `line_spacing`（它不进 `GetMultilineStringSize` 的结果里）。
        /// </summary>
        private static float MeasureHeight(Control c, string text, float width)
        {
            Font font = c.GetThemeFont("font") ?? ThemeDB.FallbackFont;
            if (font == null) return 0f;
            int fontSize = c.GetThemeFontSize("font_size");
            if (fontSize <= 0) fontSize = ThemeDB.FallbackFontSize;
            if (fontSize <= 0) fontSize = 16;

            float padX = 0f, padY = 0f;
            if (c.GetThemeStylebox("normal") is StyleBox sb)
            {
                padX = Mathf.Max(0f, sb.GetContentMargin(Side.Left)) + Mathf.Max(0f, sb.GetContentMargin(Side.Right));
                padY = Mathf.Max(0f, sb.GetContentMargin(Side.Top)) + Mathf.Max(0f, sb.GetContentMargin(Side.Bottom));
            }

            float avail = Mathf.Max(24f, width - padX - ExtraTextInset(c));
            float h = font.GetMultilineStringSize(text, HorizontalAlignment.Left, avail, fontSize).Y;
            if (h <= 0f) return 0f;

            if (c is Label)
            {
                float lineH = font.GetHeight(fontSize);
                int lines = lineH > 0f ? Mathf.Max(1, Mathf.RoundToInt(h / lineH)) : 1;
                if (lines > 1) h += (lines - 1) * Mathf.Max(0, c.GetThemeConstant("line_spacing"));
            }
            return Mathf.Ceil(h + padY);
        }
    }
}
