using System;
using System.Collections.Generic;
using Godot;
using Script.Net;

namespace Script.UI
{
    public partial class MatchHistoryDrawer : Control
    {
        private static readonly Dictionary<(string Match, int Seat), long> ReadBySeat = new();
        private const int RetainedSeats = 32;

        private readonly SortedDictionary<long, (Control Node, int Turn, Label Heading)> _rows = new();
        private Button _entry, _latest, _close;
        private PanelContainer _panel;
        private ScrollContainer _scroll;
        private VBoxContainer _list;
        private Label _range;
        private string _match;
        private int _seat;
        private long _max, _read;
        private bool _open, _yielding, _awaitingView, _follow = true;
        private int _layoutFrames;
        private long _anchorSeq;
        private float _anchorOffset;

        public bool IsOpen => _panel?.Visible == true;
        internal const float EntryWidth = 176f;
        internal const float EntryHeight = 44f;
        internal const float EntryEdge = 16f;
        internal const float EntryTop = 76f;
        internal const float EntryGap = 8f;
        internal event System.Action Opening;

        public override void _Ready()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            ZIndex = Layers.MatchHistory;
            ZAsRelative = false;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

            _entry = MakeButton("操作历史");
            UITheme.ApplySecondaryButton(_entry, shellFeedback: true);
            AddChild(_entry);
            _entry.Pressed += () => SetOpen(!_open);

            _panel = new PanelContainer { Visible = false, MouseForcePassScrollEvents = false };
            UITheme.ApplyPanel(_panel);
            AddChild(_panel);
            var content = new VBoxContainer();
            content.AddThemeConstantOverride("separation", 12);
            _panel.AddChild(content);

            var header = new HBoxContainer();
            content.AddChild(header);
            var title = new Label { Text = "操作历史", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            UITheme.ApplyTitle(title, 24);
            header.AddChild(title);
            _close = MakeButton("收起");
            _close.Pressed += () => SetOpen(false);
            header.AddChild(_close);
            _range = new Label();
            UITheme.ApplyBody(_range);
            content.AddChild(_range);

            _scroll = new ScrollContainer
            {
                FocusMode = FocusModeEnum.All,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                SizeFlagsVertical = SizeFlags.ExpandFill,
                MouseForcePassScrollEvents = false,
            };
            content.AddChild(_scroll);
            _scroll.GetVScrollBar().ValueChanged += _ =>
            {
                if (IsOpen && _layoutFrames == 0) _follow = AtBottom();
            };
            _list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            _list.AddThemeConstantOverride("separation", 8);
            _scroll.AddChild(_list);

            _latest = MakeButton("跳到最新");
            _latest.Pressed += () => { _follow = true; _layoutFrames = 2; };
            content.AddChild(_latest);
            Resized += LayoutDrawer;
            LayoutDrawer();
            UpdateLabels();
        }

        private static Button MakeButton(string text)
        {
            var button = new Button { Text = text, MouseForcePassScrollEvents = false };
            UITheme.ApplySecondaryButton(button);
            return button;
        }

        private void LayoutDrawer()
        {
            float width = Mathf.Min(352, Size.X * 0.42f);
            _entry.Position = new Vector2(Mathf.Max(0, Size.X - EntryEdge - EntryWidth), EntryTop);
            _entry.Size = new Vector2(EntryWidth, EntryHeight);
            _panel.Position = new Vector2(Mathf.Max(0, _entry.Position.X - EntryGap - width), EntryTop);
            _panel.Size = new Vector2(width, Mathf.Max(160, Size.Y - 156));
        }

        public void AwaitView()
        {
            if (HasHistoryFocus()) GetViewport().GuiReleaseFocus();
            _awaitingView = true;
            UpdateVisibility();
        }

        public void ObserveBaseline(GameSnapshot snapshot, int seat)
        {
            var key = (snapshot.PublicHistoryMatchId, seat);
            if (string.IsNullOrEmpty(key.PublicHistoryMatchId) || ReadBySeat.ContainsKey(key)) return;
            long newest = 0;
            foreach (var ev in snapshot.PublicHistory ?? new())
                if (ev != null) newest = Math.Max(newest, ev.Seq);
            SaveRead(key, newest);
        }

        public void ApplySnapshot(GameSnapshot snapshot, int seat)
        {
            string match = snapshot.PublicHistoryMatchId;
            if (string.IsNullOrEmpty(match)) return; // Older authority.
            bool changedMatch = !string.Equals(_match, match, StringComparison.Ordinal);
            if (changedMatch || _seat != seat)
            {
                _open = !changedMatch && _open;
                _match = match;
                _seat = seat;
                _max = 0;
                _follow = true;
                _anchorSeq = 0;
                foreach (var row in _rows.Values) RemoveRow(row.Node);
                _rows.Clear();
                ObserveBaseline(snapshot, seat);
                _read = ReadBySeat[(match, seat)];
                UpdateLabels();
            }

            _awaitingView = false;
            UpdateVisibility();
            long firstNew = 0;
            foreach (var ev in snapshot.PublicHistory ?? new())
            {
                if (ev == null || ev.Seq <= _max) continue;
                if (firstNew == 0)
                {
                    firstNew = ev.Seq;
                    CaptureAnchor();
                    _layoutFrames = 2;
                }
                _max = ev.Seq;
                AppendRow(ev);
            }
            if (firstNew == 0) return;

            while (_rows.Count > 0)
            {
                var first = System.Linq.Enumerable.First(_rows);
                if (first.Key > _max - PublicHistoryEvent.Capacity) break;
                RemoveRow(first.Value.Node);
                _rows.Remove(first.Key);
            }
            var oldest = System.Linq.Enumerable.First(_rows);
            oldest.Value.Heading.Visible = true; // The first retained row may be mid-turn.
            UpdateLabels();
        }

        private void AppendRow(PublicHistoryEvent ev)
        {
            bool startsTurn = _rows.Count == 0 || System.Linq.Enumerable.Last(_rows).Value.Turn != ev.Turn;
            var row = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            var heading = new Label
            {
                Text = ev.Turn == 0 ? "开局" : $"第 {ev.Turn} 回合",
                Visible = startsTurn,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            UITheme.ApplyTitle(heading, 18);
            row.AddChild(heading);
            var body = new Label
            {
                Text = Describe(ev, _seat),
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            UITheme.ApplyBody(body);
            row.AddChild(body);
            _list.AddChild(row);
            _rows.Add(ev.Seq, (row, ev.Turn, heading));
        }

        internal static string Describe(PublicHistoryEvent ev, int viewingSeat, bool includeDetails = true)
        {
            string who = ev.Seat <= 0 ? "" : ev.Seat == viewingSeat ? "我方" : "对方";
            string name = string.IsNullOrEmpty(ev.PublicName) ? "" : $"《{ev.PublicName}》";
            string ability = name.Length == 0 ? $"{who}的能力" : $"{name}的能力";
            string subject = string.IsNullOrEmpty(ev.EffectText)
                ? (name.Length == 0 ? $"{who}的堆叠项" : name) : ability;
            string details = !includeDetails ? "" : (string.IsNullOrEmpty(ev.TargetText) ? "" : $"\n目标　{ev.TargetText}")
                + (string.IsNullOrEmpty(ev.EffectText) ? "" : $"\n{ev.EffectText}");
            long action = ev.ActionSeq > 0 ? ev.ActionSeq : ev.Seq;
            string link = includeDetails && action > 0 ? $"  ·  #{action}" : "";
            string outcome = ev.Outcome switch
            {
                PublicHistoryOutcome.Succeeded => "结算成功",
                PublicHistoryOutcome.Skipped => "未生效",
                PublicHistoryOutcome.Incomplete => "结算结束，存在未生效的动作",
                _ => "结束结算",
            };
            return ev.Kind switch
            {
                PublicHistoryKind.Phase => TurnManager.GetPhaseDisplayName((TurnManager.TurnPhase)ev.Phase, ev.CombatArea),
                PublicHistoryKind.Play => $"{who}打出{(name.Length == 0 ? "一张牌" : name)}{link}{details}",
                PublicHistoryKind.Activate => $"{who}发动{(name.Length == 0 ? "能力" : ability)}{link}{details}",
                PublicHistoryKind.Trigger => $"{(name.Length == 0 ? ability : $"{who}{ability}")}进入堆叠{link}{details}",
                PublicHistoryKind.Pass => $"{who}让过响应",
                PublicHistoryKind.Resolved => $"{subject}{outcome}{link}{details}",
                PublicHistoryKind.Terminated => $"{subject}被终止{link}{details}",
                PublicHistoryKind.TargetLost => $"{subject}的目标已失效，跳过结算{link}{details}",
                PublicHistoryKind.Reveal => $"{who}公开展示{(name.Length == 0 ? "一张牌" : name)}",
                PublicHistoryKind.Score => $"{who}取得〈{ev.PublicName}〉（{(ev.Points >= 0 ? "+" : "")}{ev.Points} 分）",
                PublicHistoryKind.GameOver => ev.Seat > 0 ? $"{who}获胜" : "本局平局",
                _ => "",
            };
        }

        private void RemoveRow(Control row)
        {
            _list.RemoveChild(row);
            row.QueueFree();
        }

        private bool AtBottom()
        {
            var bar = _scroll.GetVScrollBar();
            return bar.MaxValue - bar.Page - bar.Value <= 6;
        }

        private void CaptureAnchor()
        {
            if (!IsOpen || _follow || _layoutFrames > 0) return;
            foreach (var (seq, row) in _rows)
            {
                if (row.Node.Position.Y + row.Node.Size.Y <= _scroll.ScrollVertical) continue;
                _anchorSeq = seq;
                _anchorOffset = row.Node.Position.Y - _scroll.ScrollVertical;
                break;
            }
        }

        public override void _Process(double delta)
        {
            if (!IsOpen || !GetWindow().HasFocus()) return;
            if (_layoutFrames > 0)
            {
                if (_layoutFrames > 1) { _layoutFrames--; return; }
                if (_follow) _scroll.ScrollVertical = (int)_scroll.GetVScrollBar().MaxValue;
                else if (_rows.TryGetValue(_anchorSeq, out var row))
                    _scroll.ScrollVertical = (int)(row.Node.Position.Y - _anchorOffset);
                else _scroll.ScrollVertical = 0;
                _layoutFrames = 0;
            }
            if (!AtBottom() || _read >= _max) return;
            _read = _max;
            SaveRead((_match, _seat), _read);
            UpdateLabels();
        }

        private static void SaveRead((string Match, int Seat) key, long seq)
        {
            if (ReadBySeat.Count >= RetainedSeats && !ReadBySeat.ContainsKey(key))
                ReadBySeat.Remove(System.Linq.Enumerable.First(ReadBySeat.Keys));
            ReadBySeat[key] = seq;
        }

        private void UpdateLabels()
        {
            int unread = 0;
            foreach (var seq in _rows.Keys)
                if (seq > _read) unread++;
            _entry.Text = unread > 0 ? $"操作历史 · {unread}" : "操作历史";
            _latest.Text = unread > 0 ? $"跳到最新（新增 {unread} 条）" : "跳到最新";
            _range.Text = _rows.Count == 0 ? "暂无公开记录"
                : _max > PublicHistoryEvent.Capacity ? $"仅显示最近 {PublicHistoryEvent.Capacity} 条" : "公开记录";
        }

        private void SetOpen(bool open)
        {
            if (_yielding || _awaitingView) return;
            if (!open) CaptureAnchor();
            else Opening?.Invoke();
            _open = open;
            if (open) _layoutFrames = 2;
            UpdateVisibility();
            if (open) _close.GrabFocus();
            else _entry.GrabFocus();
        }

        internal void Close()
        {
            if (!_open) return;
            CaptureAnchor();
            if (HasHistoryFocus()) GetViewport().GuiReleaseFocus();
            _open = false;
            UpdateVisibility();
        }

        public void SetYielding(bool yielding)
        {
            if (_yielding == yielding) return;
            if (yielding)
            {
                CaptureAnchor();
                if (HasHistoryFocus()) GetViewport().GuiReleaseFocus();
            }
            _yielding = yielding;
            if (!yielding && _open) _layoutFrames = 2;
            UpdateVisibility();
        }

        private void UpdateVisibility()
        {
            if (_panel == null) return;
            _panel.Visible = _open && !_yielding && !_awaitingView;
            _entry.Visible = !_awaitingView;
            _entry.Disabled = _yielding;
            _entry.MouseFilter = _yielding ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
        }

        public bool CapturesPointer(Vector2 position) =>
            (_entry.Visible && !_entry.Disabled && _entry.GetGlobalRect().HasPoint(position))
            || (IsOpen && _panel.GetGlobalRect().HasPoint(position));

        public bool HasHistoryFocus()
        {
            var focus = GetViewport().GuiGetFocusOwner();
            return focus != null && IsAncestorOf(focus);
        }

        public void CloseFromKeyboard()
        {
            if (IsOpen) SetOpen(false);
            else _entry.ReleaseFocus();
        }
    }
}
