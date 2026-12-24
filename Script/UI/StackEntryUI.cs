using Godot;
using Script.Game.Entities;
using Script.Data.Cards;

namespace Script.UI
{
    public partial class StackEntryUI : Control
    {
        // ---------- 子节点引用 ----------
        private CardUI _cardUI;
        private AreaCardUI _areaCardUI;
        private Panel _effectPanel;
        internal System.Action<StackEntryUI,bool> FocusSource;
        private Label _rank;
        private StackProtection _protection;
        internal void SetProtection(Script.Net.StackEntrySnap row)
        {
            var flags = CardCue.Protection(row);
            if (_protection == null && flags == 0) return;
            if (_protection == null)
            {
                _protection = new StackProtection { MouseFilter = MouseFilterEnum.Ignore, ZIndex = 7 };
                AddChild(_protection);
                _protection.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            }
            _protection.UpdateFlags(flags,row);
        }
        internal void SetSourceRank(StackEntry entry, int rank)
        {
            if (entry.IsCard || entry.FaceDown || entry.SourceCard?.IsHidden == true || string.IsNullOrEmpty(entry.SourceCardUid))
            {
                _rank?.Hide();
                return;
            }
            if (_rank == null)
            {
                _rank = new Label { MouseFilter = MouseFilterEnum.Ignore, ZIndex = 6, Position = new Vector2(6,4) };
                _rank.AddThemeStyleboxOverride("normal",new StyleBoxFlat { BgColor = new Color("101622"), ContentMarginLeft = 5, ContentMarginRight = 5 });
                AddChild(_rank);
                MouseEntered += () => FocusSource?.Invoke(this,true);
                MouseExited += () => FocusSource?.Invoke(this,false);
            }
            _rank.Show();
            bool att = entry.SourceCard?.AttachedTo != null, seal = entry.SourceCard?.SealedBy != null;
            string title = (att ? "◇附 " : seal ? "◎封 " : "✦ ") + rank;
            if (_rank.Text == title) return;
            _rank.Text = title;
            _rank.AddThemeColorOverride("font_color",att ? CardGlow.Blue : seal ? CardGlow.Pink : CardGlow.Purple);
        }
        private Label _effectBadge;
        private Label _effectText;
        private TextureRect _triggerCardArt;

        // ---------- 数据 ----------
        private StackEntry _entry;

        /// <summary>
        /// 【2026-11-11】本条目已由横版地区卡接管卡面（`AttachAreaCard` / `AttachAreaCardByPath`）。
        ///
        /// 用户报的"一大一小两个嵌套卡图"＝`TriggerCardArt`（场景里 150×206 的竖框小卡图）
        /// 与后挂的 140×100 横版 `AreaCardUI` **同时可见**；前者是根节点的直接子节点、
        /// 并不属于 `_effectPanel`，所以只关 `_effectPanel` 根本关不掉它。有了本标志就只留那张大的。
        /// 同时用来挡 `CardArtStore` 的异步到货回调 —— 回调若晚于挂卡执行，会把小卡图重新打开。
        /// </summary>
        private bool _areaCardAttached;

        /// <summary>供外部（`ArenaOl.RefreshStackUI`）判断卡面是否已被横版地区卡接管。</summary>
        public bool HasAreaCardAttached => _areaCardAttached;

        public StackEntry Entry => _entry;
        internal void UpdateProjectedEntry(StackEntry entry) => _entry = entry;

        /// <summary>
        /// 本条目当前展示的卡面（卡片型恒非空；效果型为 null）。
        /// 供调用方在 `Setup` 后补注入依赖（如统计依赖仅供自建卡面使用）。
        /// </summary>
        public CardUI ShownCard => _cardUI;

        public override void _Ready()
        {
            // 注意：tscn 不再内嵌 CardUI 子节点（改为 Setup 时动态挂入复用卡），
            // 因此此处只获取 EffectPanel 相关节点，_cardUI 由 Setup 赋值。
            // 条目尺寸变化时重新居中，滚动时由父节点带动。
            Resized += CenterChildren;
            _effectPanel = GetNode<Panel>("EffectPanel");
            _effectBadge = GetNode<Label>("EffectPanel/EffectBadge");
            _effectText = GetNode<Label>("EffectPanel/EffectText");
            _triggerCardArt = GetNodeOrNull<TextureRect>("TriggerCardArt");
        }

        // Scrolling moves the parent. Only a new child or a resized row needs layout.
        private void CenterChildren()
        {
            CenterChild(_cardUI);
            CenterChild(_areaCardUI);
        }

        private void CenterChild(Control child)
        {
            if (child != null && GodotObject.IsInstanceValid(child) && child.GetParent() == this)
                child.Position = (Size - child.Size) * 0.5f;
        }

        /// <summary>
        /// 把一张真卡 UI 挂进本条目并归一化它的视觉/交互状态（**幂等**，已挂在本节点时只做归一化）。
        ///
        /// 之所以独立成公开方法：卡进入 `CardZone.Stack` 之后，除了 `RefreshStackUI` 这一次挂载，
        /// 还可能被**其它同步路径**把手里的 CardUI 抢挂回区域容器（实测：`ZoneManager.MoveToStack`
        /// 里 `TransferOwnership` 会以**旧区域（Hand）**先 `FireMoved` 一次，此时 `CurrentZone`
        /// 还没改成 Stack，`Arena.SyncCardUIToZone` 走手牌分支 `container.AddChild` ⇒ 刚挂进堆叠的
        /// 卡又被搬回手牌容器，堆叠区只剩空白槽）。`Arena` 侧发现"逻辑在 Stack 但 UI 不在本条目"
        /// 时调本方法自愈，不必重跑整个 `Setup`。
        /// </summary>
        public void AttachCard(CardUI cardUI)
        {
            if (cardUI == null || !GodotObject.IsInstanceValid(cardUI)) return;

            if (cardUI.GetParent() != this)
                cardUI.GetParent()?.RemoveChild(cardUI);
            if (cardUI.GetParent() != this)
                AddChild(cardUI);

            // 清理从手牌/拖拽带来的残留变换状态（对齐 Arena.PlaceCardInContainer 的复位套路）：
            // 否则残留的缩放/旋转/轴心/ZIndex 会导致卡在堆叠区内显示错乱（变形、偏移、盖在最上层）。
            cardUI.AnchorLeft = 0; cardUI.AnchorRight = 0;
            cardUI.AnchorTop = 0; cardUI.AnchorBottom = 0;
            cardUI.Scale = Vector2.One;
            cardUI.Visible = true;   // 【P3a】曾被折叠成角标的卡进堆叠时必须恢复可见
            cardUI.PivotOffset = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT) / 2f;
            cardUI.SnapRotation();             // 堆叠内一律立置；走 Snap 清掉横置过渡残留
            cardUI.ZIndex = 0;                  // 清掉拖拽/手牌排版遗留的 ZIndex（手牌基准 300+）
            cardUI.CustomMinimumSize = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT);
            cardUI.Size = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT);
            cardUI.SetFace(true);
            cardUI.CanDrag = false;        // 堆叠中的卡不参与拖拽（ArrangeHandCards 会无脑设 true，故必须复位）
            // 冻结平滑移动：卡进入 StackEntryUI 后由条目按局部坐标居中，
            // 若保留平滑逻辑会基于旧 _targetPosition（手牌/拖拽时坐标）把它拉回原地，导致乱飞。
            // 结算移出堆叠时由 SyncCardUIToZone 解冻。
            cardUI.FreezeSmoothMove = true;
            // 任务牌保留悬浮事件入口，平滑移动仍由 FreezeSmoothMove 关闭。
            cardUI.ProcessMode = cardUI.Instance?.PlayerTemplate?.IsTaskArea == true
                ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
            _cardUI = cardUI;
            CenterChild(cardUI);
        }

        /// <summary>
        /// 用数据模型初始化显示。卡片型实例化 CardUI 并显示卡面；效果型显示半透明遮罩 + 角标 + 文本。
        /// reuseCardUI：卡片型复用的真卡 UI（入堆叠时手牌里的那张），传入后挂到本节点显示。
        /// 由于 tscn 不再内嵌 CardUI 子节点，不存在同名冲突，直接 AddChild 即可。
        /// </summary>
        public void Setup(StackEntry entry, CardUI reuseCardUI = null) => SetupProjected(entry, reuseCardUI, null);

        internal void SetupProjected(StackEntry entry, CardUI reuseCardUI, string projectedArt)
        {
            _entry = entry;
            // 【2026-11-11】条目若被复用，先清掉上一轮的挂卡标志：否则陈旧标志会把
            // 新一轮 `Setup` 的 CardArtStore 回调整条吞掉，普通效果反而没了来源卡图。
            _areaCardAttached = false;
            if (entry == null) return;

            // 【2026-11-30·秘密计划堆叠脱敏】**对手视角**：这张牌以「秘密打出」入栈、尚未公开
            // ⇒ 只画通用卡背，不挂任何牌面数据（模板/卡图/卡文在快照里已被 `SnapshotFilter` 抹掉）。
            // 必须早于卡片型分支：那条路走 `CardUI.Setup(entry.SourceCard)`，而这里的来源只有占位实例
            // （`PlayerTemplate == null`），会走进 `GD.PrintErr("❌ PlayerTemplate 为 null")` 并留下半张空卡。
            if (entry.FaceDown)
            {
                _effectPanel.Visible = false;
                if (_triggerCardArt != null) _triggerCardArt.Visible = false;
                var backScene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn");
                var back = backScene.Instantiate<CardUI>();
                AddChild(back);
                back.AnchorLeft = 0; back.AnchorRight = 0;
                back.AnchorTop = 0; back.AnchorBottom = 0;
                back.CustomMinimumSize = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT);
                back.Size = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT);
                back.Setup(null);        // 无实例：不填任何牌面字段（含悬停预览的数据源）
                back.SetFace(false);     // 卡背
                back.CanDrag = false;
                back.FreezeSmoothMove = true;
                back.ProcessMode = ProcessModeEnum.Disabled;
                _cardUI = back;
                CenterChild(back);
                return;
            }

            if (entry.IsCard && entry.SourceCard != null)
            {
                _effectPanel.Visible = false;

                if (reuseCardUI != null)
                {
                    // 复用真卡：从原父移除并挂到本节点。
                    // tscn 内已无内嵌 CardUI 子节点，无需重命名，无同名冲突风险。
                    AttachCard(reuseCardUI);
                }
                else
                {
                    // 无复用卡：新建一个 CardUI 实例显示（理论上卡片型都应传入 reuseCardUI）
                    var scene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn");
                    var newCard = scene.Instantiate<CardUI>();
                    AddChild(newCard);
                    newCard.AnchorLeft = 0; newCard.AnchorRight = 0;
                    newCard.AnchorTop = 0; newCard.AnchorBottom = 0;
                    newCard.CustomMinimumSize = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT);
                    newCard.Size = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT);
                    newCard.Setup(entry.SourceCard);
                    newCard.SetFace(true);
                    newCard.CanDrag = false;
                    newCard.FreezeSmoothMove = true;
                    newCard.ProcessMode = ProcessModeEnum.Disabled;
                    _cardUI = newCard;
                    CenterChild(newCard);
                }
            }
            else
            {
                _effectPanel.Visible = true;
                _effectText.Text = ResolveEffectText(entry);

                // 触发/激活效果：显示来源卡卡图（玩家卡 **与秘社卡** 都支持）。
                // 【2026-10-20】旧实现只认 `Source.PlayerTemplate`，而秘社卡没有 PlayerTemplate
                // ⇒ 秘社发动效果时堆叠条目只剩一个空白的"效果发动"角标（用户实测）。
                string artPath = projectedArt ?? ResolveSourceArtPath(entry);
                if (_triggerCardArt != null && !string.IsNullOrEmpty(artPath))
                {
                    // 【A-2】走 CardArtStore：Web 上卡图可能还在下，到货后自己贴（不抛、不占位闪白）
                    var art = _triggerCardArt;
                    CardArtStore.Request(artPath, tex =>
                    {
                        if (tex == null) return;
                        if (!GodotObject.IsInstanceValid(art)) return;
                        // 【2026-11-11】挂了横版地区卡之后只留那张大的：Web 上卡图是异步到货的，
                        // 回调可能晚于 AttachAreaCard* 执行，不拦就会把已隐藏的小竖卡图重新打开。
                        if (_areaCardAttached) return;
                        art.Texture = tex;
                        art.Visible = true;
                    });
                    if (art.Texture == null)
                    {
                        // 非 Web：取不到就是真的没有 ⇒ 藏起来（与原行为一致）
                        // Web ：属"在途"，先占位，到货回调会把 Visible 打开
                        art.Visible = OS.HasFeature("web");
                    }
                }
                else if (_triggerCardArt != null)
                {
                    _triggerCardArt.Visible = false;
                }
            }
        }

        /// <summary>
        /// 【2026-10-20】条目文案兜底：`EffectText` 为空（服务端没给 / 旧存档）时用来源卡名拼一句，
        /// 绝不把空白面板摆给玩家看。
        /// </summary>
        public static string ResolveEffectText(StackEntry entry)
        {
            if (entry == null) return "效果发动";
            // 【2026-11·堆叠区精确卡文】服务端算好的真实卡文（分支/单条/来源卡整段）优先；
            // 空时才回退旧占位（"来源卡名·效果"），保证旧快照/未填卡文时行为不变。
            if (!string.IsNullOrEmpty(entry.EffectCardText)) return entry.EffectCardText;
            if (!string.IsNullOrEmpty(entry.EffectText)) return entry.EffectText;
            // 最后兜底与排序窗同源（`EffectDisplayText.PlaceholderText`），避免两窗在"没卡文"时文案不一致。
            return Script.Data.Effects.EffectDisplayText.PlaceholderText(entry.StackEffect?.Source ?? entry.SourceCard);
        }

        /// <summary>
        /// 【2026-10-20】来源卡卡图路径：统一走 <see cref="CardArtPath.ForInstance"/>（秘社优先取
        /// `CouncilCardData.CardImagePath`，玩家卡按"UID 前缀目录"约定拼）。
        /// 单一真源的收口原因见 `CardArtPath` 类注释（秘社卡 UID 前缀 `MSJC` 与目录 `JC` 不一致）。
        /// </summary>
        public static string ResolveSourceArtPath(StackEntry entry)
        {
            if (entry == null) return null;
            var src = entry.StackEffect?.Source ?? entry.SourceCard;
            return CardArtPath.ForInstance(src);
        }

        /// <summary>
        /// 为赢取地区（Kind=AreaWon）条目挂载一张地区卡复制 UI：
        /// 复用 AreaCardUI.tscn，Setup 对应地区数据并正面展示，作为堆叠区内可见的"卡面"。
        /// 调用前应确保本条目 Kind==AreaWon。
        /// </summary>
        public void AttachAreaCard(AreaCardData data, PackedScene areaCardScene)
        {
            if (data == null || areaCardScene == null) return;
            var ui = areaCardScene.Instantiate<AreaCardUI>();
            AddChild(ui);
            ui.AnchorLeft = 0; ui.AnchorRight = 0;
            ui.AnchorTop = 0; ui.AnchorBottom = 0;
            ui.CustomMinimumSize = new Vector2(140, 100);
            ui.Size = new Vector2(140, 100);
            ui.Setup(data);          // Setup 内部已 SetFace(true) 显示正面卡面
            // 【2026-10-21】Pass ＝ 收 hover（能悬浮看完整卡面）但不吞事件，点击仍冒泡给堆叠条目。
            ui.MouseFilter = MouseFilterEnum.Pass;
            ui.ZIndex = Layers.StackPanelCard;   // 确保地区卡复制 UI 显示在 EffectPanel 文字层之上
            ui.ZAsRelative = false;
            _effectPanel.Visible = false;   // 用卡图替代文字面板
            HideSmallArtForAreaCard();      // 只留这张大的（见方法注释）
            _areaCardUI = ui;
            CenterChild(ui);
        }

        /// <summary>
        /// 【2026-11·赢取触发卡图】用"地区卡图路径"直接挂横版地区卡面。
        ///
        /// 与 `AttachAreaCard(AreaCardData, …)` 的差别：联机客户端只有服务端下发的
        /// `StackEntrySnap.SourceArtPath`（精确路径），拿不到 `AreaCardData` 模板对象
        /// （赢取后地区卡已进计分区，场上槽位查不到）⇒ 只能按路径加载。
        /// 尺寸沿用 140×100（横卡比例），**不能**塞进 `TriggerCardArt`（150×206 竖框会严重变形）。
        /// </summary>
        public void AttachAreaCardByPath(string artPath, PackedScene areaCardScene)
        {
            if (string.IsNullOrEmpty(artPath) || areaCardScene == null) return;
            var ui = areaCardScene.Instantiate<AreaCardUI>();
            AddChild(ui);
            ui.AnchorLeft = 0; ui.AnchorRight = 0;
            ui.AnchorTop = 0; ui.AnchorBottom = 0;
            ui.CustomMinimumSize = new Vector2(140, 100);
            ui.Size = new Vector2(140, 100);
            ui.SetupImage(artPath);
            // 与 AttachAreaCard 同口径：Pass ＝ 收 hover，但不吞点击。
            ui.MouseFilter = MouseFilterEnum.Pass;
            ui.ZIndex = Layers.StackPanelCard;
            ui.ZAsRelative = false;
            _effectPanel.Visible = false;
            HideSmallArtForAreaCard();      // 只留这张大的（见方法注释）
            _areaCardUI = ui;
            CenterChild(ui);
        }

        /// <summary>
        /// 【2026-11-11】挂横版地区卡后收掉"小卡图"，只保留那张大的。
        ///
        /// `TriggerCardArt` 在 `StackEntryUI.tscn` 里是**根节点的直接子节点**（`parent="."`），
        /// 并不在 `EffectPanel` 内 ⇒ 过去只写 `_effectPanel.Visible = false` 根本关不掉它，
        /// 于是地区赢取触发在堆叠区显示成"一大一小两个嵌套卡图"（用户实测）。
        /// 同时置 `_areaCardAttached`，用来拦住 `CardArtStore` 的异步到货回调。
        /// </summary>
        private void HideSmallArtForAreaCard()
        {
            _areaCardAttached = true;
            if (_triggerCardArt != null) _triggerCardArt.Visible = false;
        }

        /// <summary>返回条目中心在全局坐标系下的点，供箭头起点使用。</summary>
        public Vector2 GetGlobalCenter()
        {
            return GlobalPosition + Size / 2f;
        }

        /// <summary>是否卡片型（供外部快速判断）。</summary>
        public bool IsCardEntry => _entry != null && _entry.IsCard;
    }
}
