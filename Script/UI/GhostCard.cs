using Godot;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-07·P2a】预测表现用的**轻量飞行卡**：只画"正面卡图 / 卡背"两张贴图。
    ///
    /// ## 为什么不直接复制一个 `CardUI`
    /// 副本会重跑 `_Ready`：重复订阅 `MouseEntered/MouseExited`、重复注册 `CardPreviewBus`、
    /// 重复挂 `_Process`。飞行结束销毁后留下**悬空订阅**，下一次快照重建就可能对已释放节点回调。
    /// 而预测卡根本不需要数值、角标、悬浮、拖拽 —— 它只需要一张图。
    ///
    /// ## 与 `CardFlyLayer` 的关系
    /// 它就是个普通 `Control`，可以直接交给 `CardFlyLayer.Adopt` 接管（飞行层只要求 Control + 在树内）。
    /// 翻面曲线由飞行层统一写 `Scale`，本类只需在 `SetFace` 里切换贴图可见性。
    ///
    /// ## 不接收鼠标
    /// `MouseFilter = Ignore`：预测卡浮在战场上方，绝不能挡住拖拽/点选/双击。
    /// </summary>
    public partial class GhostCard : Control
    {
        public const string CardBackPath = "res://Assets/CardBacks/card_back.jpg";

        private static Texture2D _cachedBack;

        private TextureRect _front;
        private TextureRect _back;
        private float _anticipationTime;
        private Vector2 _anticipationOrigin;
        private Label _waitLabel;

        /// <summary>当前朝上的是否正面。</summary>
        public bool IsFaceUp { get; private set; } = true;
        internal bool HasFrontArt => _front?.Texture != null;

        /// <summary>预测卡对应的稳定身份（用于"这张卡的预测该撤了"的匹配）。</summary>
        public string SourceStableKey { get; set; }
#if GODOT_WEB
        internal bool ReturnOnly { get; private set; }

        internal void BindReturn(Texture2D art, string key)
        {
            ReturnOnly = true;
            SourceStableKey = key;
            _front.Texture = art;
            SetFace(art != null);
            Modulate = Colors.White;
            Visible = art != null;
        }
#endif

        /// <summary>
        /// 造一张预测卡。`faceTexture` 为空时只显示卡背（调用方拿不到卡图时的兜底）。
        /// 尺寸取 `CardLayoutHelper` 的单一真源，与真卡完全一致 —— 否则落地瞬间会有一次可见的缩放跳变。
        /// </summary>
        public static GhostCard Create(Texture2D faceTexture, bool faceUp, string sourceStableKey = null)
        {
            var ghost = new GhostCard
            {
                Name = "GhostCard",
                Size = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT),
                CustomMinimumSize = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT),
                MouseFilter = MouseFilterEnum.Ignore,
                SourceStableKey = sourceStableKey,
            };

            ghost.PivotOffset = ghost.Size / 2f;
            ghost._front = MakeLayer("Frontface", faceTexture);
            ghost._back = MakeLayer("Backface", LoadBackTexture());
            ghost.AddChild(ghost._front);
            ghost.AddChild(ghost._back);
            ghost.SetFace(faceUp);
            return ghost;
        }

        public void AnticipatePlay()
        {
            _anticipationOrigin = Position;
            _anticipationTime = 0.15f;
            SetProcess(true);
        }

        public override void _Process(double delta)
        {
            if (_anticipationTime <= 0f)
            {
                SetProcess(false);
                return;
            }
            const float duration = 0.15f;
            _anticipationTime = Mathf.Max(0f, _anticipationTime - (float)delta);
            float lift = CardFlyLayer.Progress(1f - _anticipationTime / duration);
            // Web 模板的按名 TweenProperty 会把脚本控件的 Vector2 属性读成 Nil。
            Position = _anticipationOrigin - new Vector2(0f, 22f * lift);
            Scale = Vector2.One * Mathf.Lerp(1f, 1.15f, lift);
        }

        public void StopAnticipation()
        {
            _anticipationTime = 0f;
            SetProcess(false);
            _waitLabel?.Hide();
        }

        public void SetWaitingForPlayConfirmation(bool waiting)
        {
            if (_waitLabel == null && waiting)
            {
                _waitLabel = new Label
                {
                    Text = Tr("等待服务器确认…"),
                    Position = new Vector2(-30f, -28f),
                    Size = new Vector2(Size.X + 60f, 26f),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    MouseFilter = MouseFilterEnum.Ignore,
                };
                UITheme.ApplyBody(_waitLabel);
                _waitLabel.AddThemeColorOverride("font_outline_color", Colors.Black);
                _waitLabel.AddThemeConstantOverride("outline_size", 5);
                AddChild(_waitLabel);
            }
            if (_waitLabel != null) _waitLabel.Visible = waiting;
        }

        public void UseTaskArt(string artPath)
        {
            TaskCardPresentation.SetOrientation(_front, false);
            LoadArt(artPath);
        }

        public void LoadArt(string artPath)
        {
            if (string.IsNullOrEmpty(artPath)) return;
            CardArtStore.Request(artPath, texture =>
            {
                if (texture == null || !IsInstanceValid(this)) return;
                TaskCardPresentation.SetTexture(_front, texture);
                SetFace(IsFaceUp);
            });
        }

        /// <summary>切面（只切可见性，不做动画；动画由 `CardFlyLayer` 的 `Flips` 驱动 `Scale`）。</summary>
        public void SetFace(bool faceUp)
        {
            IsFaceUp = faceUp;
            if (_front != null) _front.Visible = faceUp && _front.Texture != null;
            if (_back != null) _back.Visible = !faceUp || _front?.Texture == null;
        }

        private static TextureRect MakeLayer(string name, Texture2D tex)
        {
            return new TextureRect
            {
                Name = name,
                Texture = tex,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = MouseFilterEnum.Ignore,
                // 铺满整张预测卡（与 `CardUI.Frontface/Backface` 同款布局）
                AnchorRight = 1f,
                AnchorBottom = 1f,
                OffsetRight = 0f,
                OffsetBottom = 0f,
            };
        }

        private static Texture2D LoadBackTexture()
        {
            if (_cachedBack == null) _cachedBack = ResourceLoader.Load<Texture2D>(CardBackPath);
            return _cachedBack;
        }
    }
}
