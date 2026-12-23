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

        private sealed class HistoryRow
        {
            // 抽屉关闭时只维护分组和未读数，首次显示这一行时才创建控件。
            internal PublicHistoryEvent Pending;
            internal List<PublicHistoryEvent> PendingDetails;
            internal Control Node;
            internal int Turn;
            internal Label Heading;
            internal VBoxContainer Details;
            internal Label Status;
            internal long LastSeq;
            internal long GroupSeq;
        }

        private readonly SortedDictionary<long, HistoryRow> _rows = new();
        private readonly Dictionary<long, HistoryRow> _actionRows = new();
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

        internal Button EntryButton => _entry;
        public bool IsOpen => _panel?.Visible == true;
        internal const float EntryEdge = 16f;
        internal const float PanelTop = 64f;
        private const float EntryGap = 8f;
        private const float SideWidth = 112f;
        private const float HistoryWidth = 160f;

        // 保留各面板原本的焦点及命中处理，统一以右边缘定位三个入口。
        internal enum Tool { Pm, History, Settings }
        internal static void PlaceEntry(Button button, Tool tool)
        {
            float right = EntryEdge + (tool switch
            {
                Tool.Pm => SideWidth + HistoryWidth + 2 * EntryGap,
                Tool.History => SideWidth + EntryGap,
                _ => 0f
            });
            UITheme.ApplySecondaryButton(button, shellFeedback: true);
            button.AddThemeFontSizeOverride("font_size", 20);
            button.AnchorLeft = button.AnchorRight = 1;
            button.OffsetLeft = -right - (tool == Tool.History ? HistoryWidth : SideWidth);
            button.OffsetRight = -right;
            button.OffsetTop = 10;
            button.OffsetBottom = PanelTop - EntryGap;
        }
        internal event System.Action Opening;

        public override void _Ready()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            ZIndex = Layers.MatchHistory;
            ZAsRelative = false;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

            _entry = MakeButton("操作历史");
            _entry.Name = "HistoryButton";
            AddChild(_entry);
            PlaceEntry(_entry, Tool.History);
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
            float width = Mathf.Min(390, Size.X * 0.42f);
            _panel.Position = new Vector2(Mathf.Max(0, Size.X - EntryEdge - width), PanelTop);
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
                _actionRows.Clear();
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

            foreach (var seq in System.Linq.Enumerable.ToArray(_rows.Keys))
            {
                if (_rows[seq].LastSeq > _max - PublicHistoryEvent.Capacity) continue;
                _actionRows.Remove(_rows[seq].GroupSeq);
                RemoveRow(_rows[seq].Node);
                _rows.Remove(seq);
            }
            if (_rows.Count > 0 && System.Linq.Enumerable.First(_rows).Value.Heading is { } first)
                first.Visible = true;
            UpdateLabels();
        }

        private static bool IsResult(PublicHistoryKind kind) =>
            kind is PublicHistoryKind.Resolved or PublicHistoryKind.Terminated or PublicHistoryKind.TargetLost;

        private void AppendRow(PublicHistoryEvent ev)
        {
            bool isResult = IsResult(ev.Kind);
            bool belongsToAction = isResult
                || ev.Kind is PublicHistoryKind.Reveal or PublicHistoryKind.EffectDetail or PublicHistoryKind.Score;
            if (belongsToAction && ev.ActionSeq > 0 && _actionRows.TryGetValue(ev.ActionSeq, out var existing))
            {
                existing.LastSeq = ev.Seq;
                if (existing.Node != null) ApplyDetail(existing, ev);
                else (existing.PendingDetails ??= new()).Add(ev);
                return;
            }

            bool startsTurn = _rows.Count == 0 || System.Linq.Enumerable.Last(_rows).Value.Turn != ev.Turn;
            var historyRow = new HistoryRow { Pending = ev, Turn = ev.Turn, LastSeq = ev.Seq };
            var kind = RowKind(ev);
            _rows.Add(ev.Seq, historyRow);
            if (IsStackAction(kind) || kind == PublicHistoryKind.Combat)
            {
                historyRow.GroupSeq = ev.ActionSeq > 0 ? ev.ActionSeq : ev.Seq;
                _actionRows[historyRow.GroupSeq] = historyRow;
            }
            if (_open) BuildRow(historyRow, startsTurn);
        }

        private static PublicHistoryKind RowKind(PublicHistoryEvent ev) =>
            IsResult(ev.Kind) || ev.Kind == PublicHistoryKind.EffectDetail ? ev.ActionKind ?? (string.IsNullOrEmpty(ev.EffectText)
                ? PublicHistoryKind.Play : PublicHistoryKind.Activate) : ev.Kind;

        private void ApplyDetail(HistoryRow row, PublicHistoryEvent ev)
        {
            if (IsResult(ev.Kind)) ShowResult(row, ev);
            else AddDetail(row, ev.Kind == PublicHistoryKind.EffectDetail ? ev.ResultForViewer(_seat)
                : Describe(ev, _seat, includeDetails: false));
        }

        private void BuildRow(HistoryRow historyRow, bool startsTurn)
        {
            var ev = historyRow.Pending;
            var row = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            var heading = MakeText(ev.Turn == 0 ? "开局" : $"第 {ev.Turn} 回合");
            heading.Visible = startsTurn;
            UITheme.ApplyTitle(heading, 18);
            row.AddChild(heading);


            historyRow.Node = row;
            historyRow.Heading = heading;
            bool isResult = IsResult(ev.Kind);
            var kind = RowKind(ev);
            if (kind == PublicHistoryKind.Phase)
            {
                var phase = MakeText(ActionTitle(ev, kind, _seat));
                UITheme.ApplyTitle(phase, 16);
                row.AddChild(phase);
            }
            else if (kind == PublicHistoryKind.Pass)
                row.AddChild(MakeText(ActionTitle(ev, kind, _seat)));
            else
            {
                var frame = new PanelContainer { Name = "HistoryAction", MouseFilter = MouseFilterEnum.Ignore };
                UITheme.ApplyPanel(frame);
                row.AddChild(frame);
                var contents = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
                contents.AddThemeConstantOverride("separation", 6);
                frame.AddChild(contents);
                var title = MakeText(ActionTitle(ev, kind, _seat));
                UITheme.ApplyTitle(title, 18);
                contents.AddChild(title);

                if (!string.IsNullOrEmpty(ev.EffectText)) contents.AddChild(MakeText(ev.EffectText));
                if (!string.IsNullOrEmpty(ev.TargetText)) contents.AddChild(MakeText($"目标　{ev.TargetText}"));
                if (ev.PaidMana is > 0) contents.AddChild(MakeText($"代价　支付 {ev.PaidMana} 点费用"));
                if (!string.IsNullOrEmpty(ev.CostText)) contents.AddChild(MakeText($"代价　{ev.CostText}"));

                historyRow.Details = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
                contents.AddChild(historyRow.Details);
                historyRow.Status = MakeText("");
                historyRow.Status.Hide();
                contents.AddChild(historyRow.Status);
                if (isResult) ShowResult(historyRow, ev);
                else if (IsStackAction(kind)) SetStatus(historyRow, "待结算", UITheme.Text);
                else AddDetail(historyRow, ev.ResultForViewer(_seat));
            }
            _list.AddChild(row);
            historyRow.Pending = null;
            if (historyRow.PendingDetails != null)
            {
                foreach (var detail in historyRow.PendingDetails) ApplyDetail(historyRow, detail);
                historyRow.PendingDetails = null;
            }
        }

        private static Label MakeText(string text)
        {
            var label = new Label
            {
                Text = text,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            UITheme.ApplyBody(label);
            return label;
        }

        private static void AddDetail(HistoryRow row, string detail)
        {
            if (row.Details != null && !string.IsNullOrEmpty(detail))
                row.Details.AddChild(MakeText(detail));
        }

        private static void SetStatus(HistoryRow row, string status, Color color)
        {
            row.Status.Text = status;
            row.Status.AddThemeColorOverride("font_color", color);
            row.Status.Show();
        }

        private void ShowResult(HistoryRow row, PublicHistoryEvent ev)
        {
            if (row.Status == null) return;
            AddDetail(row, ev.ResultForViewer(_seat));
            if (ev.SettlementOrder > 0) AddDetail(row, $"本回合第 {ev.SettlementOrder} 项结算");
            var color = ev.Kind != PublicHistoryKind.Resolved || ev.Outcome == PublicHistoryOutcome.Skipped
                ? UITheme.Danger : ev.Outcome == PublicHistoryOutcome.Succeeded ? UITheme.Success : UITheme.Gold;
            SetStatus(row, ResultLabel(ev), color);
        }

        private static bool IsStackAction(PublicHistoryKind kind) => kind is PublicHistoryKind.Play
            or PublicHistoryKind.Activate or PublicHistoryKind.Trigger or PublicHistoryKind.PlayPlan
            or PublicHistoryKind.RevealCovert or PublicHistoryKind.WinArea;

        private static string ResultLabel(PublicHistoryEvent ev) => ev.Kind switch
        {
            PublicHistoryKind.Terminated => "被终止",
            PublicHistoryKind.TargetLost => "目标失效，跳过结算",
            _ => ev.Outcome switch
            {
                PublicHistoryOutcome.Succeeded => "结算成功",
                PublicHistoryOutcome.Skipped => "未生效",
                PublicHistoryOutcome.Incomplete => "存在未生效的动作",
                _ => "结束结算",
            },
        };

        private static string ActionTitle(PublicHistoryEvent ev, PublicHistoryKind kind, int viewingSeat)
        {
            string who = ev.Seat <= 0 ? "" : ev.Seat == viewingSeat ? "我方" : "对方";
            string visibleName = ev.NameForViewer(viewingSeat);
            string name = string.IsNullOrEmpty(visibleName) ? "" : $"《{visibleName}》";
            return kind switch
            {
                PublicHistoryKind.Phase => TurnManager.GetPhaseDisplayName((TurnManager.TurnPhase)ev.Phase, ev.CombatArea),
                PublicHistoryKind.Play => $"{who}{ev.ActionText ?? "打出"}{(name.Length == 0 ? "一张牌" : name)}",
                PublicHistoryKind.Activate when ev.ActionText == "地区行动能力" =>
                    $"{who}发动〈{ev.PublicName}〉的地区行动能力",
                PublicHistoryKind.Activate when ev.ActionText == "公开秘密计划" => $"{who}公开秘密计划{name}并发动能力",
                PublicHistoryKind.Activate => $"{who}发动{(name.Length == 0 ? "能力" : $"{name}的能力")}",
                PublicHistoryKind.Trigger when ev.ActionText == "公开秘密计划" => $"{who}公开秘密计划{name}，触发效果",
                PublicHistoryKind.Trigger => $"{who}{(name.Length == 0 ? "的效果" : $"{name}的效果")}进入堆叠",
                PublicHistoryKind.Pass => $"{who}{ev.ActionText ?? "让过响应"}",
                PublicHistoryKind.Reveal => $"{who}公开展示{(name.Length == 0 ? "一张牌" : name)}",
                PublicHistoryKind.Score => $"{who}取得〈{ev.PublicName}〉（{(ev.Points >= 0 ? "+" : "")}{ev.Points} 分）",
                PublicHistoryKind.GameOver => ev.Seat > 0 ? $"{who}获胜" : "本局平局",
                PublicHistoryKind.DeployCovert => $"{who}派遣{(name.Length == 0 ? " 1 名暗藏者" : $"暗藏者{name}")}",
                PublicHistoryKind.RevealCovert => $"{who}使暗藏者{name}现身",
                PublicHistoryKind.PlayPlan => $"{who}{(ev.FaceDown ? "背面" : "")}打出秘密计划{name}",
                PublicHistoryKind.AdvancePlan => $"{who}推进秘密计划{name}",
                PublicHistoryKind.EstablishAsset => $"{who}建立资产{name}",
                PublicHistoryKind.TapForMana => $"{who}横置{name}取费，获得 {ev.Points} 点费用",
                PublicHistoryKind.Mulligan => $"{who}完成调度",
                PublicHistoryKind.Concede => $"{who}认输",
                PublicHistoryKind.Combat => $"{who}{ev.ActionText}",
                PublicHistoryKind.WinArea => $"{who}开始赢取地区",
                _ => "",
            };
        }

        internal static string Describe(PublicHistoryEvent ev, int viewingSeat, bool includeDetails = true)
        {
            if (!IsResult(ev.Kind)) return ActionTitle(ev, ev.Kind, viewingSeat);
            string subject = ev.ActionKind is { } kind ? ActionTitle(ev, kind, viewingSeat)
                : string.IsNullOrEmpty(ev.PublicName) ? "堆叠项" : $"《{ev.PublicName}》";
            return $"{subject} · {ResultLabel(ev)}";
        }

        private void RemoveRow(Control row)
        {
            if (row == null) return;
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
            foreach (var row in _rows.Values)
                if (row.LastSeq > _read) unread++;
            _entry.Text = unread > 0 ? $"操作历史 · {unread}" : "操作历史";
            _latest.Text = unread > 0 ? $"跳到最新（新增 {unread} 条）" : "跳到最新";
            _range.Text = _rows.Count == 0 ? "暂无操作记录"
                : _max > PublicHistoryEvent.Capacity ? $"仅显示最近 {PublicHistoryEvent.Capacity} 条" : "对局记录";
        }

        private void SetOpen(bool open)
        {
            if (_yielding || _awaitingView) return;
            if (!open) CaptureAnchor();
            else Opening?.Invoke();
            _open = open;
            if (open)
            {
                int? previousTurn = null;
                foreach (var row in _rows.Values)
                {
                    if (row.Pending != null) BuildRow(row, previousTurn != row.Turn);
                    previousTurn = row.Turn;
                }
                _layoutFrames = 2;
            }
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
