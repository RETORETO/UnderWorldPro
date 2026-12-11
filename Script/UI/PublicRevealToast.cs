using Godot;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-03·用户报障 DQ011】**"公开展示"的统一呈现层**（战场右上角的浮动提示条）。
    ///
    /// 为什么需要它：`EffectEngine.RevealCardPublicly` 原来只发 `UiNotificationBus.CardRevealed`
    /// —— 那是**进程内**事件。联机下由服务端 `EffectEngine` 触发，而服务端**没有战场 UI**
    /// （`ArenaOl` 只在客户端），客户端又没有该事件 ⇒ "展示"这一步在双方屏幕上**完全没有呈现**。
    /// 用户实测 DQ011 拉斯维加斯「每位玩家各展示其牌库顶牌…」时看到的是"牌库顶没动、也没有任何提示"
    /// ⇒ 判定为"赢取效果没有生效"（实际资产区/洗回牌库都执行了，只是不可见）。
    ///
    /// ArenaOl 按公开历史序号选择短提示。亮牌通过关联号从 RevealLog 取卡图，
    /// 得分、目标失效和终止使用文字。重连和换座只更新时间线基线。
    ///
    /// 交互约束：`MouseFilter = Ignore`（绝不吃点击），自动淡出，不阻塞任何操作。
    /// 展示只是**告知**，规则结果仍以服务端快照为准（本类不写任何 Model）。
    /// </summary>
    public partial class PublicRevealToast : Control
    {
        /// <summary>每条的存活秒数（含淡出）。展示是瞬时信息，停留太久会挡住战场。</summary>
        private const float LifetimeSeconds = 2.8f;
        private const float FadeSeconds = 0.35f;
        /// <summary>同屏最多几条（更多时最旧的先被顶掉）。</summary>
        private const int MaxRows = 2;

        private const float RowWidth = 300f;
        private const float ArtWidth = 78f;
        private const float ArtHeight = 110f;

        private VBoxContainer _box;
        private readonly System.Collections.Generic.List<Row> _rows
            = new System.Collections.Generic.List<Row>();

        private sealed class Row
        {
            public Control Root;
            public float Age;
        }

        public override void _Ready()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            // 【UI 层级唯一真相源】浮层带（800–899）：取 `Layers.PublicRevealToast`，
            // 高于卡面悬浮预览以下的所有内容、低于命令框。
            ZIndex = Layers.PublicRevealToast;
            ZAsRelative = false;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

            // 右上角竖排：`VBoxContainer` 本身也只吃布局、不吃鼠标。
            _box = new VBoxContainer
            {
                Name = "Rows",
                MouseFilter = MouseFilterEnum.Ignore,
                Alignment = BoxContainer.AlignmentMode.Begin,
            };
            _box.AddThemeConstantOverride("separation", 6);
            _box.SetAnchorsPreset(LayoutPreset.TopRight);
            _box.AnchorLeft = 1f;
            _box.AnchorRight = 1f;
            _box.AnchorTop = 0f;
            _box.AnchorBottom = 0f;
            _box.OffsetLeft = -RowWidth - 18f;
            _box.OffsetRight = -18f;
            _box.OffsetTop = 128f;
            _box.OffsetBottom = 136f;
            AddChild(_box);
        }

        public void SetHistoryOpen(bool open)
        {
            float right = open ? Mathf.Min(352, Size.X * 0.42f) + 76f : 18f;
            _box.OffsetLeft = -RowWidth - right;
            _box.OffsetRight = -right;
        }

        public void Clear()
        {
            foreach (var row in _rows) RemoveRow(row);
            _rows.Clear();
        }

        private void RemoveRow(Row row)
        {
            _box.RemoveChild(row.Root);
            row.Root.QueueFree();
        }

        public void PushText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            AddRow(MakeLabel(text, UITheme.Text, 18, false));
        }

        public override void _Process(double delta)
        {
            if (_rows.Count == 0) return;
            float dt = (float)delta;
            for (int i = _rows.Count - 1; i >= 0; i--)
            {
                var row = _rows[i];
                if (row.Root == null || !GodotObject.IsInstanceValid(row.Root))
                {
                    _rows.RemoveAt(i);
                    continue;
                }
                row.Age += dt;
                float left = LifetimeSeconds - row.Age;
                if (left <= 0f)
                {
                    RemoveRow(row);
                    _rows.RemoveAt(i);
                    continue;
                }
                if (left < FadeSeconds)
                {
                    float a = left / FadeSeconds;
                    row.Root.Modulate = new Color(1f, 1f, 1f, a);
                }
            }
        }

        /// <summary>
        /// 呈现一条"公开展示"。`clientCardManager` 用于把快照里的卡引用重建成实例（取卡图）；
        /// 传 null 时只显示文字（卡图缺失不得影响告知）。
        /// </summary>
        public void Push(RevealEventSnap ev, CardManager clientCardManager)
        {
            if (ev == null) return;

            CardInstance inst = null;
            try
            {
                if (clientCardManager != null && ev.Card != null)
                    inst = clientCardManager.RebuildFromRef(ev.Card);
            }
            catch (System.Exception ex)
            {
                GD.Print($"[PublicRevealToast] 卡面重建失败（只显示文字）：{ex.GetType().Name}");
            }

            string cardName = inst?.Template?.CardName ?? "未知卡牌";
            string who = ev.PlayerId > 0 ? $"玩家{ev.PlayerId}" : "有人";

            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 8);

            string artPath = inst != null ? CardArtPath.ForInstance(inst) : null;
            if (!string.IsNullOrEmpty(artPath))
            {
                // 【A-2】先建控件再绑定：Web 上卡图可能还没下到，到货后由 CardArtStore 补贴。
                var art = new TextureRect
                {
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    CustomMinimumSize = new Vector2(ArtWidth, ArtHeight),
                    MouseFilter = MouseFilterEnum.Ignore,
                };
                CardArtStore.Bind(art, artPath);
                row.AddChild(art);
            }

            var texts = new VBoxContainer
            {
                MouseFilter = MouseFilterEnum.Ignore,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = BoxContainer.AlignmentMode.Center,
            };
            texts.AddThemeConstantOverride("separation", 2);
            texts.AddChild(MakeLabel($"{who} 展示了", UITheme.Text, 12, false));
            texts.AddChild(MakeLabel($"「{cardName}」", UITheme.GoldBright, 14, true));
            if (!string.IsNullOrEmpty(ev.Note))
                texts.AddChild(MakeLabel(ev.Note, UITheme.Text, 11, false));
            row.AddChild(texts);
            AddRow(row);

            GD.Print($"[PublicRevealToast] 展示 #{ev.Seq}：{who}「{cardName}」{(string.IsNullOrEmpty(ev.Note) ? "" : "（" + ev.Note + "）")}");
        }

        private void AddRow(Control content)
        {
            var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
            var style = new StyleBoxFlat
            {
                BgColor = new Color(UITheme.Panel.R, UITheme.Panel.G, UITheme.Panel.B, 0.94f),
                BorderColor = UITheme.Gold,
                ContentMarginLeft = 8, ContentMarginRight = 8,
                ContentMarginTop = 6, ContentMarginBottom = 6,
            };
            style.SetBorderWidthAll(1);
            style.SetCornerRadiusAll(6);
            panel.AddThemeStyleboxOverride("panel", style);
            panel.AddChild(content);
            _box.AddChild(panel);

            _rows.Add(new Row { Root = panel, Age = 0f });
            // 超量时先顶掉最旧的一条（避免堆积遮挡战场）
            while (_rows.Count > MaxRows)
            {
                var oldest = _rows[0];
                _rows.RemoveAt(0);
                RemoveRow(oldest);
            }
        }

        private static Label MakeLabel(string text, Color color, int size, bool bold)
        {
            var lab = new Label
            {
                Text = text,
                MouseFilter = MouseFilterEnum.Ignore,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
            };
            lab.AddThemeColorOverride("font_color", color);
            lab.AddThemeFontSizeOverride("font_size", size);
            if (bold) lab.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));
            return lab;
        }

        /// <summary>【测试/诊断】当前在屏条数。</summary>
        public int VisibleRowCount => _rows.Count;
    }
}
