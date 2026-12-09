using Godot;
using System;
using System.Collections.Generic;
using Script.Game.Entities;

namespace Script.UI
{
    /// <summary>
    /// 【6-1·2026-11-08】赢取地区后的「归位顺序」窗（**单区横向排序**）。
    ///
    /// 规则依据：`文档/需求与规则/赢取地区流程.txt` 第 3 步原文——
    /// "将所有原本位于该地区的角色和附属牌置于其所属玩家的牌库底（**这些牌的顺序由其拥有者决定**）"。
    /// 此前实现是"按场上顺序"的简化版（`AreaManager` 里的 `TODO UI`），6-1 补齐。
    ///
    /// 🔴 **本窗是新建的，不复用、也不修改** `InvestigationWindow`（双区"顶/底"分配窗）与
    /// `TriggerOrderRoot` / `TriggerEntryUI`（触发条目，绑着 `CurrentZone` / `IsMandatory` / 双击入堆叠语义）：
    /// 用户 2026-11-08 明确"不要修改以前的排序窗，如果无法复用就做个新的"。
    /// 归位只有**一个区**、语义是"从左到右依次放底"，与上两者都不同——硬套会把两套语义搅在一起。
    ///
    /// 交互：
    ///  · 按住卡面拖动 → 松手按插入点重排（**同区内重排，不支持拖出**）；
    ///  · 「确认」＝把当前左→右顺序回包；「按原顺序」＝放弃排序（服务端按场上原序归底）。
    ///
    /// 🔴 顺序口径（与 `AreaManager.SendAreaCardsAway` 对齐）：**左 → 右 ＝ 库底组内从顶到底**。
    /// 因为逐张 `MoveToDeckBottom` 是 `Add` 到牌库列表末尾 ⇒ 先处理的更靠近牌库顶。
    /// 所以**最左边那张是这一组里最快被摸到的**，文案必须写清，否则玩家会排反。
    /// </summary>
    public partial class DeckBottomOrderWindow : Window
    {
        /// <summary>卡面容器（手动排布，父节点不参与自动布局）。</summary>
        [Export] public Control CardZone;
        [Export] public Label TitleLabel;
        [Export] public Label HintLabel;
        [Export] public Button ConfirmButton;
        [Export] public Button CancelButton;

        /// <summary>确认排序：参数＝有序 UID（左→右）。</summary>
        public Action<List<string>> OnConfirmed;
        /// <summary>放弃排序（＝按场上原序归底）。</summary>
        public Action OnCancelled;

        // 卡面尺寸取单一真源（CardLayoutHelper），不在这里另写一套数字。
        private const float Cw = CardLayoutHelper.CARD_WIDTH;
        private const float Ch = CardLayoutHelper.CARD_HEIGHT;
        private const float Gap = 16f;
        private const float NameH = 22f;      // 卡名条（在卡面下方）
        private const float SlotH = Ch + NameH;

        private sealed class Entry
        {
            public string Uid;
            public Control Root;
            public Label IndexLabel;
        }

        private readonly List<Entry> _entries = new();
        private Entry _drag;
        private Vector2 _dragOffset;
        private bool _submitted;

        public override void _Ready()
        {
            if (ConfirmButton != null) ConfirmButton.Pressed += Submit;
            if (CancelButton != null) CancelButton.Pressed += CancelAndClose;
            // 点窗口右上角 X 也算"按原顺序"：否则服务端会一直等到 60s 超时（玩家以为已经关了）。
            CloseRequested += () => { if (!GuiDisableInput) CancelAndClose(); };
        }

        /// <summary>注入待排序的卡（**只含本玩家自己的卡**：服务端按座位下发，对手的卡一张都不会到）。</summary>
        public void Setup(List<CardInstance> cards, string title, string hint)
        {
            foreach (var e in _entries) e.Root?.QueueFree();
            _entries.Clear();
            _submitted = false;

            if (TitleLabel != null)
                TitleLabel.Text = string.IsNullOrEmpty(title) ? "归位顺序" : title;

            if (cards != null)
            {
                foreach (var card in cards)
                {
                    if (card == null) continue;
                    var root = BuildCardVisual(card);
                    CardZone?.AddChild(root);
                    _entries.Add(new Entry
                    {
                        Uid = card.UID,
                        Root = root,
                        IndexLabel = root.GetNodeOrNull<Label>("Index"),
                    });
                }
            }

            if (HintLabel != null)
                HintLabel.Text = string.IsNullOrEmpty(hint)
                    ? $"拖动排列。左 → 右 ＝ 放回牌库底的先后（越靠左越接近牌库顶，越早摸到）"
                    : hint;

            ResizeToFit();
            Arrange();
        }

        /// <summary>按张数调整窗口宽度（3 张以下仍给一个不显局促的最小宽度）。</summary>
        private void ResizeToFit()
        {
            int n = Mathf.Max(1, _entries.Count);
            float contentW = n * Cw + (n - 1) * Gap;
            int w = Mathf.Clamp(Mathf.CeilToInt(contentW + 96f), 520, 1180);
            Size = new Vector2I(w, 360);

            if (CardZone != null)
            {
                CardZone.Position = new Vector2(48, 92);
                CardZone.Size = new Vector2(w - 96, SlotH);
            }
            if (ConfirmButton != null)
            {
                ConfirmButton.Position = new Vector2(w / 2f - 220f, 92 + SlotH + 20f);
                ConfirmButton.Size = new Vector2(200, 44);
            }
            if (CancelButton != null)
            {
                CancelButton.Position = new Vector2(w / 2f + 20f, 92 + SlotH + 20f);
                CancelButton.Size = new Vector2(200, 44);
            }
        }

        private void Arrange()
        {
            if (CardZone == null) return;
            int n = _entries.Count;
            if (n == 0) return;

            float containerW = CardZone.Size.X;
            float totalW = n * Cw + (n - 1) * Gap;
            float startX = Mathf.Max(0f, (containerW - totalW) / 2f);

            for (int i = 0; i < n; i++)
            {
                var e = _entries[i];
                e.Root.Position = new Vector2(startX + i * (Cw + Gap), 0);
                e.Root.Size = new Vector2(Cw, SlotH);
                if (e.IndexLabel != null) e.IndexLabel.Text = (i + 1).ToString();
            }
        }

        // ---------------- 拖拽（Window 级全局输入，与既有排序窗同一姿势） ----------------

        public override void _Input(InputEvent @event)
        {
            if (!Visible || _submitted || _entries.Count < 2 || CardZone == null) return;
            var mouse = GetViewport().GetMousePosition();

            if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed)
                {
                    if (BeginDrag(mouse)) GetViewport().SetInputAsHandled();
                }
                else if (_drag != null)
                {
                    EndDrag(mouse);
                    GetViewport().SetInputAsHandled();
                }
            }
            else if (@event is InputEventMouseMotion && _drag != null)
            {
                _drag.Root.Position = mouse - CardZone.GlobalPosition - _dragOffset;
                GetViewport().SetInputAsHandled();
            }
        }

        private bool BeginDrag(Vector2 globalMouse)
        {
            var hit = PickAt(globalMouse);
            if (hit == null) return false;
            _drag = hit;
            _dragOffset = globalMouse - (CardZone.GlobalPosition + hit.Root.Position);
            hit.Root.ZIndex = 10;
            return true;
        }

        private Entry PickAt(Vector2 globalMouse)
        {
            // 后遍历的在上层（拖拽中 ZIndex=10 的那个优先）
            Entry best = null;
            int bestZ = int.MinValue;
            foreach (var e in _entries)
            {
                var rect = new Rect2(CardZone.GlobalPosition + e.Root.Position, e.Root.Size);
                if (!rect.HasPoint(globalMouse)) continue;
                if (e.Root.ZIndex >= bestZ) { best = e; bestZ = e.Root.ZIndex; }
            }
            return best;
        }

        private void EndDrag(Vector2 globalMouse)
        {
            var e = _drag;
            _drag = null;
            if (e == null) return;
            e.Root.ZIndex = 0;

            int oldIndex = _entries.IndexOf(e);
            int insert = ComputeInsertIndex(globalMouse);
            if (oldIndex < 0) { Arrange(); return; }

            _entries.RemoveAt(oldIndex);
            if (oldIndex < insert) insert--;             // 移除自己后索引整体前移
            insert = Mathf.Clamp(insert, 0, _entries.Count);
            _entries.Insert(insert, e);
            Arrange();
        }

        private int ComputeInsertIndex(Vector2 globalMouse)
        {
            float localX = globalMouse.X - CardZone.GlobalPosition.X;
            // 以"卡片中线"为界判断插在左还是右，比纯 floor 更符合手感
            int idx = Mathf.FloorToInt((localX + (Cw + Gap) / 2f) / (Cw + Gap));
            return Mathf.Clamp(idx, 0, _entries.Count);
        }

        // ---------------- 回包 ----------------

        private void Submit()
        {
            if (_submitted) return;
            _submitted = true;

            var ordered = new List<string>();
            foreach (var e in _entries) if (!string.IsNullOrEmpty(e.Uid)) ordered.Add(e.Uid);

            var cb = OnConfirmed;
            OnConfirmed = null;
            OnCancelled = null;
            PopupTransition.Close(this);
            cb?.Invoke(ordered);
            PopupTransition.Close(this, free: true);
        }

        private void CancelAndClose()
        {
            if (_submitted) return;
            _submitted = true;

            var cb = OnCancelled;
            OnConfirmed = null;
            OnCancelled = null;
            PopupTransition.Close(this);
            cb?.Invoke();
            PopupTransition.Close(this, free: true);
        }

        // ---------------- 视觉 ----------------

        private Control BuildCardVisual(CardInstance card)
        {
            var root = new Control
            {
                CustomMinimumSize = new Vector2(Cw, SlotH),
                MouseFilter = Control.MouseFilterEnum.Pass,
            };

            var frame = new Panel
            {
                Position = Vector2.Zero,
                Size = new Vector2(Cw, Ch),
                MouseFilter = Control.MouseFilterEnum.Pass,
            };
            root.AddChild(frame);

            var art = new TextureRect
            {
                Position = new Vector2(3, 3),
                Size = new Vector2(Cw - 6, Ch - 6),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = Control.MouseFilterEnum.Pass,
            };
            root.AddChild(art);
            // 卡图统一走 CardArtStore（Web 端外置按需拉取；取不到留空，绝不抛）
            try { CardArtStore.Bind(art, CardArtPath.ForInstance(card)); }
            catch (Exception ex) { GD.PrintErr($"[6-1] 卡面绑定失败：{ex.Message}"); }

            var index = new Label
            {
                Name = "Index",
                Position = new Vector2(6, 4),
                Size = new Vector2(28, 24),
                Text = "1",
                HorizontalAlignment = HorizontalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            root.AddChild(index);

            var name = new Label
            {
                Position = new Vector2(0, Ch),
                Size = new Vector2(Cw, NameH),
                Text = card.PlayerTemplate?.CardName ?? card.UID,
                HorizontalAlignment = HorizontalAlignment.Center,
                ClipText = true,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            root.AddChild(name);

            return root;
        }
    }
}
