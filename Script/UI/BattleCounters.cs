using Godot;
using System.Collections.Generic;

namespace Script.UI
{
    internal partial class BattleCounters : Control
    {
        private const string RootName = "__CardCounters";
        private float _scroll, _limit;
        private bool _scrolling, _dragThumb;
        private const int RowHeight = 16;
        private float ThumbHeight => Mathf.Max(6, Size.Y * Size.Y / (Size.Y + _limit));
        private Vector2 _origin;

        private void FitHost()
        {
            var host = GetParent<Control>();
            Scale = BattleCardPlate.LocalScale(host, host is CardUI ? new(140,196) : new(100,140));
            Position = _origin * Scale;
        }

        public override void _EnterTree()
        {
            GetParent<Control>().Resized += FitHost;
            FitHost();
        }

        public override void _ExitTree() => GetParent<Control>().Resized -= FitHost;

        internal static void Apply(Control host, IReadOnlyList<string> texts)
        {
            var window = host.GetNodeOrNull<BattleCounters>(RootName);
            if (texts == null || texts.Count == 0)
            {
                if (window != null)
                {
                    host.RemoveChild(window);
                    window.QueueFree();
                }
                return;
            }
            if (window == null)
            {
                window = new BattleCounters
                {
                    Name = RootName, ClipContents = true, ZIndex = 1,
                    MouseFilter = MouseFilterEnum.Ignore
                };
                host.AddChild(window);
            }
            var bounds = host is CardUI card ? card.CounterBounds : new Rect2(4,88,92,32);
            window._origin = bounds.Position;
            window.FitHost();
            window.Size = bounds.Size;
            window.Visible = host is CardUI ui ? ui.VisualFaceUp : ((CouncilCardUI)host).IsFaceUp;
            window.SetRows(texts);
        }

        private void SetRows(IReadOnlyList<string> texts)
        {
            _limit = Mathf.Max(0, texts.Count * RowHeight - Size.Y);
            _scrolling = false;
            _scroll = Mathf.Min(_scroll, _limit);
            while (GetChildCount() > texts.Count)
            {
                var last = GetChild(-1);
                RemoveChild(last);
                last.QueueFree();
            }
            for (int i = 0; i < texts.Count; i++)
            {
                if (i == GetChildCount())
                {
                    var row = new Label
                    {
                        Name = "Counter" + i, HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore,
                        ClipText = true
                    };
                    row.AddThemeColorOverride("font_color", new Color("35271d"));
                    AddChild(row);
                }
                var label = GetChild<Label>(i);
                label.Text = texts[i];
                int fontSize = 12;
                var font = label.GetThemeFont("font");
                while (fontSize > 8 && font.GetStringSize(label.Text, fontSize: fontSize).X > Size.X - 6) fontSize--;
                label.AddThemeFontSizeOverride("font_size", fontSize);
                label.Size = new Vector2(Size.X - 4, RowHeight);
            }
            PositionCounters();
        }

        private void PositionCounters()
        {
            for (int i = 0; i < GetChildCount(); i++)
                GetChild<Label>(i).Position = new Vector2(1, i * RowHeight - _scroll);
            QueueRedraw();
        }

        public override void _Draw()
        {
            if (_limit <= 0) return;
            float h = Size.Y;
            float thumb = ThumbHeight;
            DrawRect(new Rect2(Size.X-3,0,3,h), new Color("d7cbb8"));
            DrawRect(new Rect2(Size.X-3,(h-thumb)*_scroll/_limit,3,thumb), new Color("79582f"));
        }

        internal bool HandleInput(InputEvent ev)
        {
            if (_limit <= 0 || !Visible) return false;
            if (ev is InputEventMouseMotion motion && _scrolling)
            {
                float ratio = _dragThumb ? _limit / (Size.Y - ThumbHeight) : -1;
                _scroll = Mathf.Clamp(_scroll + motion.Relative.Y * ratio / Scale.Y, 0, _limit);
            }
            else if (ev is InputEventMouseButton button)
            {
                if (!button.Pressed && button.ButtonIndex == MouseButton.Left && _scrolling)
                {
                    _scrolling = false;
                    return true;
                }
                Vector2 local = GetTransform().AffineInverse() * button.Position;
                if (!button.Pressed || !new Rect2(Vector2.Zero, Size).HasPoint(local)) return false;
                if (button.ButtonIndex == MouseButton.Left)
                {
                    if (button.DoubleClick) return false;
                    _scrolling = true;
                    _dragThumb = local.X >= Size.X - 7;
                }
                else if (button.ButtonIndex == MouseButton.WheelUp) _scroll = Mathf.Max(0, _scroll - RowHeight);
                else if (button.ButtonIndex == MouseButton.WheelDown) _scroll = Mathf.Min(_limit, _scroll + RowHeight);
                else return false;
            }
            else return false;
            PositionCounters();
            return true;
        }
    }
}
