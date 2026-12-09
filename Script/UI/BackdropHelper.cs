using Godot;

namespace Script.UI
{
    /// <summary>
    /// 【区域背景 · 2026-10-20】把 `Cards/Image` 下的素材铺成界面/区域背景的**唯一入口**。
    ///
    /// 硬口径（用户要求）：**尺寸不合适时一律裁剪，不许拉伸**。
    /// 在 Godot 里对应 `TextureRect.stretch_mode = STRETCH_KEEP_ASPECT_COVERED(6)`：
    /// 等比放大到刚好铺满目标矩形，溢出的部分裁掉——画面比例永远不变形。
    /// 本类**禁止**使用默认的 `STRETCH_SCALE(0)`，任何调用点都不要自己 new TextureRect 再设 texture。
    ///
    /// 有插画的区域可按需降低对比度。没有插画时使用页面底色或区域自身的面板样式。
    /// </summary>
    public static class BackdropHelper
    {
        /// <summary>背景节点的固定名字（便于幂等：重复挂载时先删旧的）。</summary>
        public const string BgNodeName = "__Backdrop";

        /// <summary>蒙版节点名。</summary>
        public const string ScrimNodeName = "__Scrim";

        // ==================== 素材路径（Cards/Image 下的既有素材，集中在此便于换图） ====================

        /// <summary>宽幅场景图系列（1300×370，比例 3.514）：桌面/桌面1/2/3/4/6/7/8/9。</summary>
        public static readonly string[] SceneWide =
        {
            "res://Assets/Backdrops/tabletop.jpg",
            "res://Assets/Backdrops/scene_01.jpg",
            "res://Assets/Backdrops/scene_02.jpg",
            "res://Assets/Backdrops/scene_03.jpg",
            "res://Assets/Backdrops/scene_04.jpg",
            "res://Assets/Backdrops/scene_06.jpg",
            "res://Assets/Backdrops/scene_07.jpg",
            "res://Assets/Backdrops/scene_08.jpg",
            "res://Assets/Backdrops/scene_09.jpg",
        };

        /// <summary>窄竖条插画（90×365）：堆叠1 = 持十字的兜帽人；堆叠2 = 持镰刀的死神。</summary>
        public static readonly string PileSaint = "res://Assets/Piles/pile_saint.jpg";
        public static readonly string PileReaper = "res://Assets/Piles/pile_reaper.jpg";

        /// <summary>极扁皮革噪点纹理（1350×100）：手牌区底纹。</summary>
        public static readonly string HandLeather = "res://Assets/Panels/hand_strip.jpg";

        /// <summary>竖版皮革面板（300×900，带「隐秘世界」压印 LOGO）：菜单侧栏。</summary>
        public static readonly string LeatherPanel = "res://Assets/Panels/side_panel.jpg";

        // ==================== 挂载 ====================

        /// <summary>
        /// 在 <paramref name="host"/> 最底层铺一张**等比铺满裁切**的背景图。
        /// 返回新建的 `TextureRect`；素材不可用时返回 null（视为无背景，不影响功能）。
        /// </summary>
        /// <param name="scrimAlpha">压暗蒙版不透明度 0~1（0 = 不压暗）。文字密集处建议 0.45~0.65。</param>
        /// <param name="siblingIndex">
        /// 挂进 <paramref name="host"/> 的兄弟顺序。
        /// **默认 0（最底层）对"宿主里已经先塞了一张纯色底"的场景是错的**：
        /// `UITheme.BackgroundRect()` 的纯色 ColorRect 是不透明的，把背景图搬到 index 0
        /// 就等于把它塞到纯色块**下面**——整张图一个像素都看不到（实测：首页/房间页只剩深色底，
        /// 用户报"首页背景没换成桌面4"）。这类宿主必须传 `1`（压在纯色底之上、其它内容之下）。
        /// </param>
        public static TextureRect AttachCover(Control host, string resPath, float scrimAlpha = 0f,
                                             TextureRect.StretchModeEnum mode = TextureRect.StretchModeEnum.KeepAspectCovered,
                                             int siblingIndex = 0)
        {
            if (host == null || !GodotObject.IsInstanceValid(host)) return null;

            // 幂等：同宿主重复调用时先清掉上一张，避免叠多层背景把画面越压越黑。
            var old = host.GetNodeOrNull<TextureRect>(BgNodeName);
            if (old != null && GodotObject.IsInstanceValid(old))
            {
                host.RemoveChild(old);
                old.QueueFree();
            }

            if (string.IsNullOrEmpty(resPath) || !ResourceLoader.Exists(resPath)) return null;
            var tex = ResourceLoader.Load<Texture2D>(resPath);
            if (tex == null)
            {
                GD.PushWarning($"[Backdrop] 背景图加载失败（跳过，不拉伸兜底）：{resPath}");
                return null;
            }

            var rect = new TextureRect
            {
                Name = BgNodeName,
                Texture = tex,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = mode,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            rect.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            host.AddChild(rect);
            // 最底层（默认）：压在卡牌/文字之下。宿主里已有纯色底时必须传 siblingIndex=1，
            // 否则会被那张不透明纯色块盖死（见参数注释）。
            int idx = siblingIndex < 0 ? 0 : siblingIndex;
            if (idx > host.GetChildCount() - 1) idx = host.GetChildCount() - 1;
            host.MoveChild(rect, idx);

            if (scrimAlpha > 0f) AddScrim(rect, scrimAlpha);
            return rect;
        }

        /// <summary>铺一层纯色底 + 可选背景图（菜单类界面用：先底色，再图，再压暗）。</summary>
        public static TextureRect AttachCoverOver(Control host, Color baseColor, string resPath, float scrimAlpha = 0f)
        {
            var baseRect = UITheme.BackgroundRect();
            baseRect.Name = BaseFillNodeName;
            baseRect.Color = baseColor;
            host.AddChild(baseRect);
            host.MoveChild(baseRect, 0);
            // 必须压在刚加的纯色底**之上**（index 1），否则不透明底色会把整张图盖掉。
            return AttachCover(host, resPath, scrimAlpha, TextureRect.StretchModeEnum.KeepAspectCovered, siblingIndex: 1);
        }

        /// <summary>工作页使用浅一些的蓝灰渐变。插画可选，在布局边缘保留画面细节。</summary>
        public static void ApplyPageBackdrop(Control host, string resPath = null, float scrimAlpha = 0f)
        {
            var baseFill = host.GetNodeOrNull<ColorRect>("Background");
            if (baseFill != null)
            {
                baseFill.Color = UITheme.Background;
                baseFill.MouseFilter = Control.MouseFilterEnum.Ignore;
            }
            var gradient = new Gradient
            {
                Colors = new[] { new Color("#4b5b68"), new Color("#344352"), UITheme.Background },
                Offsets = new[] { 0f, 0.55f, 1f },
            };
            var background = new TextureRect
            {
                Name = "PageBackdrop",
                MouseFilter = Control.MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                Texture = new GradientTexture2D
                {
                    Gradient = gradient,
                    Width = 128,
                    Height = 128,
                    FillTo = new Vector2(0.7f, 1f),
                },
            };
            background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            host.AddChild(background);
            host.MoveChild(background, baseFill == null ? 0 : baseFill.GetIndex() + 1);
            if (!string.IsNullOrEmpty(resPath))
                AttachCover(host, resPath, scrimAlpha, siblingIndex: background.GetIndex() + 1);
        }

        /// <summary>纯色兜底底图层的固定节点名（`AttachCoverOver` 给底色块用的名字，便于排查层序问题）。</summary>
        public const string BaseFillNodeName = "__BaseFill";

        /// <summary>压暗蒙版：叠在背景图之上的半透明黑（不拦截鼠标）。</summary>
        public static ColorRect AddScrim(Control parent, float alpha, Color? color = null)
        {
            if (parent == null || !GodotObject.IsInstanceValid(parent)) return null;
            var scrim = new ColorRect
            {
                Name = ScrimNodeName,
                Color = color ?? new Color(0f, 0f, 0f, alpha),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            if (color == null) scrim.Color = new Color(0f, 0f, 0f, alpha);
            scrim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            parent.AddChild(scrim);
            return scrim;
        }

        /// <summary>
        /// 给「已经是 TextureRect 的场景节点」套上等比裁切（例如 MainMenu 里预留的 Background 节点）。
        /// 会顺手清掉历史上误设的 `custom_maximum_size`——那个会把全屏背景压成 250×250。
        /// </summary>
        public static void MakeCover(TextureRect rect, string resPath, float scrimAlpha = 0f)
        {
            if (rect == null || !GodotObject.IsInstanceValid(rect)) return;
            ApplyCoverWindow(rect, resPath, new Rect2(), scrimAlpha);
        }

        /// <summary>
        /// 【2026-10-20 核心】给已存在的 `TextureRect` 套「图内裁切窗口 + 等比铺满裁切」。
        ///
        /// 只给一张 1300×370 的横版场景图，却要铺到 480×200 的横条上，且**同一张图要让上下两个半区
        /// 看起来是"不同的取景"**（否则上下两半一模一样，玩家分不清本方/对方）。
        /// 做法：用 `AtlasTexture.Region` 从原图上取两个 888×370 的窗口（288/370 = 2.4 = 480/200），
        /// 再由 `KeepAspectCovered` 铺满——全程零拉伸，纯裁切。
        /// </summary>
        /// <param name="region">原图上的取景窗口；传 `new Rect2()` 表示用整张图。</param>
        /// <returns>是否成功挂上背景图（false = 素材不可用，调用方应自行用纯色兜底）。</returns>
        public static bool ApplyCoverWindow(TextureRect rect, string resPath, Rect2 region, float scrimAlpha = 0f)
        {
            if (rect == null || !GodotObject.IsInstanceValid(rect)) return false;

            var tex = string.IsNullOrEmpty(resPath) || !ResourceLoader.Exists(resPath)
                ? null : ResourceLoader.Load<Texture2D>(resPath);
            if (tex == null) return false;   // 不清空原 texture，避免闪白；由调用方决定纯色兜底

            bool whole = region.Size.X <= 0f || region.Size.Y <= 0f;   // 空窗口 = 用整张图
            rect.Texture = whole
                ? tex
                : new AtlasTexture { Atlas = tex, Region = region };
            rect.CustomMinimumSize = Vector2.Zero;
            // 【2026-10-20 致命 bug 修复】这里原来把 custom_maximum_size 显式设成了 (0, 0)，
            // 但 Godot 4.7 里 (0,0) 不是"无上限"，而是**把尺寸钳成 0×0**
            // （实测：父 480×200、锚点 FullRect 的 TextureRect，设 (0,0) 后 size 恒为 0）。
            // 后果是凡走本方法的背景（争夺区半区、手牌区底纹）**一个像素都不渲染**，
            // 表现为"争夺区背景完全没生效"。用 (-1,-1) 才是"无上限"，同时仍能清掉历史上
            // MainMenu 那种误设的 250×250 上限。
            rect.CustomMaximumSize = new Vector2(-1f, -1f);
            rect.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
            rect.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;   // 等比铺满、溢出裁掉
            rect.MouseFilter = Control.MouseFilterEnum.Ignore;
            rect.Visible = true;

            var old = rect.GetNodeOrNull<ColorRect>(ScrimNodeName);
            if (old != null && GodotObject.IsInstanceValid(old))
            {
                old.Visible = scrimAlpha > 0f;
                old.Color = new Color(0f, 0f, 0f, scrimAlpha);
            }
            else if (scrimAlpha > 0f)
                AddScrim(rect, scrimAlpha);
            return true;
        }

        /// <summary>给「纯色底」的区域补一层半透明色块（不拦截鼠标）；重复调用只更新颜色。</summary>
        public static ColorRect EnsureFill(Control host, Color color, string nodeName = "__Fill")
        {
            if (host == null || !GodotObject.IsInstanceValid(host)) return null;
            var old = host.GetNodeOrNull<ColorRect>(nodeName);
            if (old != null && GodotObject.IsInstanceValid(old))
            {
                old.Color = color;
                return old;
            }
            var rect = new ColorRect { Name = nodeName, Color = color, MouseFilter = Control.MouseFilterEnum.Ignore };
            rect.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            host.AddChild(rect);
            host.MoveChild(rect, 0);
            return rect;
        }

        /// <summary>区域遮罩节点的固定名字（幂等）。</summary>
        public const string ZoneMaskNodeName = "__ZoneMask";

        /// <summary>
        /// 【2026-10-20 用户口径】整块玩家区铺**一张**背景图，各功能区域用「黑色半透明块」区分，
        /// 而不是每个区域各铺一张图（那样每块图的取景、亮度都不一样，拼起来像补丁）。
        ///
        /// 本方法给 `Control` 类区域（`HandContainer`/`AssetContainer`/`CouncilContainer`）挂遮罩：
        /// **黑色半透明 + 1px 极淡描边**，挂在区域**最底层**（index 0），
        /// 于是天然满足「区域色在卡片 UI 之下、在背景图之上」的层序要求。
        ///
        /// `Panel` 类区域（`DeckZone`/`GraveyardZone`/`ScoreZone`）不用本方法——
        /// 它们的底就是自己的 stylebox，再叠一层会把 stylebox 的边框盖掉，改走 `UITheme.ApplyZonePanel`。
        /// </summary>
        public static Panel EnsureZoneMask(Control host, Color color, Color border)
        {
            if (host == null || !GodotObject.IsInstanceValid(host)) return null;

            var mask = host.GetNodeOrNull<Panel>(ZoneMaskNodeName);
            if (mask != null && GodotObject.IsInstanceValid(mask))
            {
                mask.Visible = true;
                UITheme.ApplyZonePanel(mask, color, border, 8);
                return mask;
            }

            mask = new Panel { Name = ZoneMaskNodeName, MouseFilter = Control.MouseFilterEnum.Ignore };
            mask.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            UITheme.ApplyZonePanel(mask, color, border, 8);
            host.AddChild(mask);
            host.MoveChild(mask, 0);   // 区域最底层：卡片、标签一律压在它上面
            return mask;
        }

    }
}
