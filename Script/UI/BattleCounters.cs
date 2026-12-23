using Godot;
using Script.Data.Effects;
using System.Collections.Generic;

namespace Script.UI
{
    internal partial class CounterGlyph : Control
    {
        private static readonly Dictionary<string, Texture2D> Icons = new();
        internal static string IconName(string key, int side = 0) => key switch
        {
            GameMarkers.Time or "时间标记" => "time",
            GameMarkers.Lock or "锁定标记" => "lock",
            GameMarkers.Advance => "advance",
            GameMarkers.PhilosopherStone => "philosopher_stone",
            GameMarkers.Shield => "shield",
            GameMarkers.OutOfControl => "out_of_control",
            GameMarkers.Rest => "rest",
            GameMarkers.Defense => "defense_modifier",
            GameMarkers.Trauma => "trauma",
            GameMarkers.Covert or "隐秘标志" => "covert",
            GameMarkers.Exposed or "暴露标志" => "exposed",
            GameMarkers.IconEye => "investigation",
            GameMarkers.IconBlade => "strength",
            GameMarkers.IconStar => "power",
            GameMarkers.AreaPower when side == 1 => "area_power_red",
            GameMarkers.AreaPower when side == 2 => "area_power_blue",
            GameMarkers.IconWhiteEye => "first_strike_investigation",
            GameMarkers.IconWhiteBlade => "first_strike_strength",
            GameMarkers.IconWhiteStar => "first_strike_power",
            GameMarkers.AreaDestroy => "destroy",
            "名誉点" or "名誉标志" => "reputation",
            "复苏标志" => "revival",
            _ => "generic"
        };

        internal Texture2D Icon { get; private set; }
        internal string Text { get; private set; }
        internal string Caption { get; private set; }
        private Color _ink;
        private int _fontSize;
        private float _diameter, _width, _captionWidth;
        private TextureRect _face;
        private static ShaderMaterial _metal;
        private float _phase;
        internal string Key { get; private set; }
        internal int Count { get; private set; }
        internal int Side { get; private set; }
        internal float Diameter => _diameter;
        internal float SweepPhase => _phase;
        private static long _nextOrder;
        internal long Order { get; set; }

        // 一个共享材质。顶点色 RGB 分别传递扫光相位、银色边沿和离地高度，透明度仍跟随宿主。
        internal static ShaderMaterial Metal => _metal ??= new ShaderMaterial
        {
            Shader = new Shader { Code = @"
shader_type canvas_item;
render_mode unshaded;
varying vec4 params;
void vertex() { params = COLOR; }
void fragment() {
    vec2 p = (UV - vec2(0.5)) * 3.0;
    float r = length(p);
    float aa = max(fwidth(r) * 0.55, 0.012);
    float lift = params.b;
    float shade = 1.0 - smoothstep(0.72, 1.24 + 0.1*lift,
        length(p - vec2(0.10, 0.18 + 0.16*lift)));
    float wall = 1.0 - smoothstep(1.0-aa, 1.0+aa, length(p - vec2(0.0, 0.14)));
    float face = 1.0 - smoothstep(1.0-aa, 1.0+aa, r);
    float light = clamp(0.52 - dot(p, vec2(0.30, 0.53)), 0.0, 1.0);
    vec3 base = mix(vec3(0.85,0.56,0.22), vec3(0.68,0.78,0.90), params.g);
    vec3 rim = mix(base*0.35, mix(base,vec3(1.0),0.75), light);
    rim += vec3(0.3) * (1.0-smoothstep(0.0,0.045,abs(r-0.943)));
    vec4 art = texture(TEXTURE, clamp(p*0.55+0.5, vec2(0.0), vec2(1.0)));
    vec3 top = mix(rim, art.rgb, art.a*(1.0-smoothstep(0.87-aa,0.87+aa,r)));
    float period = 4.5 + params.r;
    float t = mod(TIME + params.r * period, period) / 0.55;
    float d = abs(dot(p,vec2(0.8,0.6)) - (t*2.8-1.4));
    top += vec3(1.0,0.96,0.86) * (0.36 * (1.0-smoothstep(0.0,0.32,d))
                                      + 0.26 * (1.0-smoothstep(0.0,0.09,d)));
    vec3 edge = base * (0.32 + 0.14*light + 0.10*cos(p.x*52.0));
    vec3 rgb = mix(vec3(0.045,0.025,0.015),edge,wall);
    COLOR = vec4(mix(rgb,top,face), max(max(wall,face),shade*(0.64-0.28*lift))*params.a);
}" }
        };

        internal void SetLift(float lift, float? phase = null)
        {
            if (phase.HasValue) _phase = phase.Value;
            _face.SelfModulate = new Color(_phase, Side == 2 ? 1 : 0, lift, 1);
        }

        private void FitFace()
        {
            if (_face == null) return;
            _face.Size = Vector2.One * (_diameter * 1.5f);
            _face.Position = ((Size - new Vector2(_width, _diameter)) / 2).Floor() - Vector2.One * (_diameter * .25f);
            PivotOffset = _face.Position + _face.Size / 2;
        }

        public CounterGlyph()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            TextureFilter = TextureFilterEnum.LinearWithMipmaps;
            Resized += FitFace;
        }

        internal void SetData(string key, int count, int side = 0)
        {
            if (Key != key || Side != side || Order == 0) Order = ++_nextOrder;
            Key = key;
            Count = count;
            Side = side;
        }

        internal float Bind(string key, int count, float diameter, float available, int side = 0)
        {
            var file = IconName(key, side);
            string prefix = side == 1 ? "红方" : side == 2 ? "蓝方" : "";
            if (!Icons.TryGetValue(file, out var icon))
                Icons[file] = icon = GD.Load<Texture2D>($"res://Assets/Icons/Token/{file}.webp");
            Icon = icon;
            SetData(key, count, side);
            if (_face == null)
            {
                // 不消耗游戏的随机序列。
                _phase = ((GetInstanceId() % 997) * 613 % 997) / 997f;
                _face = new TextureRect
                {
                    Name = "Coin", Material = Metal, ShowBehindParent = true,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore
                };
                AddChild(_face);
            }
            _face.Texture = Icon;
            SetLift(0);
            Text = $"{key}×{count}";
            AccessibilityName = prefix + Text;
            Caption = count > 1 ? $"×{count}" : "";
            _ink = new Color("fff9e8");
            var font = GetThemeDefaultFont();
            // 按整行可用空间等比适配硬币和数字，避免把多位数横向挤扁。
            _diameter = diameter;
            do
            {
                _fontSize = Mathf.Max(1, Mathf.FloorToInt(_diameter));
                _captionWidth = Caption.Length == 0 ? 0 : 6 + Mathf.Ceil(font.GetStringSize(Caption, fontSize: _fontSize).X);
                if (_diameter + _captionWidth <= available || _diameter <= 8) break;
                _diameter--;
            } while (true);
            _width = _diameter + _captionWidth;
            FitFace();
            QueueRedraw();
            return _width;
        }

        public override void _Draw()
        {
            if (Icon == null) return;
            float x = Mathf.Floor((Size.X - _width) / 2);
            if (Caption.Length == 0) return;
            var font = GetThemeDefaultFont();
            var baseline = new Vector2(x + _diameter + 2,
                Mathf.Round((Size.Y + font.GetAscent(_fontSize) - font.GetDescent(_fontSize)) / 2));
            DrawSetTransform(baseline);
            DrawStringOutline(font, Vector2.Zero, Caption, HorizontalAlignment.Left, -1, _fontSize, 4, new Color("241911"));
            DrawString(font, Vector2.Zero, Caption, HorizontalAlignment.Left, -1, _fontSize, _ink);
        }
    }

    internal partial class BattleCounters : Control
    {
        private const string RootName = "__CardCounters";
        private float _scroll, _limit;
        private bool _scrolling, _dragThumb, _dragged;
        private Vector2 _travel;
        private float? _beforeAllocation;
        internal bool HasOverflow => Visible && _limit > 0 && !_beforeAllocation.HasValue;
        private float _dragOrigin;
        private bool _singlePage;
        private float _rowHeight;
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

        private static bool HasCounters(IReadOnlyDictionary<string, int> counters)
        {
            if (counters != null)
                foreach (var item in counters)
                    if (item.Value > 0 && !string.IsNullOrEmpty(item.Key)) return true;
            return false;
        }

        internal static void Apply(Control host, IReadOnlyDictionary<string, int> counters)
        {
            var window = host.GetNodeOrNull<BattleCounters>(RootName);
            if (!HasCounters(counters))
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
            window._singlePage = host is CardUI { Instance: { } instance }
                && (instance.EffectiveCategoryFlag & Script.Enums.CardCategory.Character) != 0;
            window.SetRows(counters);
        }

        internal void SetRows(IReadOnlyDictionary<string, int> counters)
        {
            // 复用仍存在的币，移除后重新出现的种类排到最右。字典插槽的复用不改变顺序。
            for (int i = GetChildCount() - 1; i >= 0; i--)
            {
                var old = GetChild<CounterGlyph>(i);
                if (counters.TryGetValue(old.Key, out int count) && count > 0) continue;
                RemoveChild(old);
                old.QueueFree();
            }
            foreach (var entry in counters)
            {
                if (string.IsNullOrEmpty(entry.Key) || entry.Value <= 0) continue;
                CounterGlyph glyph = null;
                for (int i = 0; i < GetChildCount(); i++)
                    if (GetChild<CounterGlyph>(i).Key == entry.Key) { glyph = GetChild<CounterGlyph>(i); break; }
                if (glyph == null)
                {
                    glyph = new CounterGlyph();
                    AddChild(glyph);
                }
                glyph.SetData(entry.Key, entry.Value);
            }
            LayoutRows();
        }

        internal void RestoreOrder()
        {
            bool moved = false;
            for (int i = 1; i < GetChildCount(); i++)
            {
                var glyph = GetChild<CounterGlyph>(i);
                int j = i;
                while (j > 0 && GetChild<CounterGlyph>(j - 1).Order > glyph.Order) j--;
                if (j == i) continue;
                MoveChild(glyph, j);
                moved = true;
            }
            if (moved) LayoutRows();
        }

        private void LayoutRows()
        {
            float available = Size.X - 4;
            int lines = _singlePage ? 1 : Mathf.Max(1, Mathf.FloorToInt(Size.Y / 30));
            _rowHeight = Size.Y / lines;
            bool pair = !_singlePage && GetChildCount() > 1 && available >= 64;
            float cell = Mathf.Floor((available - 4) / 2);
            float diameter = Mathf.Min(_rowHeight, pair ? Mathf.Clamp(cell - 12, 18, 28) : 32);
            float x = 0, y = 0;
            for (int i = 0; i < GetChildCount(); i++)
            {
                var glyph = GetChild<CounterGlyph>(i);
                float width = glyph.Bind(glyph.Key, glyph.Count, diameter, pair && glyph.Count < 10 ? cell : available);
                // 同一行两列位置固定，数量从一枚变为多枚时右侧的币不跟着移动。
                float span = pair ? Mathf.Max(width, cell) : width;
                if (x > 0 && (_singlePage || x + span > available))
                {
                    x = 0;
                    y += _rowHeight;
                }
                glyph.Size = new Vector2(width, _rowHeight);
                glyph.Position = new Vector2(x, y);
                x += span + 4;
            }
            _limit = Mathf.Max(0, Mathf.Round(y + _rowHeight - Size.Y));
            ClipContents = _limit > 0;
            if (_limit == 0) _scrolling = false;
            _scroll = Mathf.Min(_scroll, _limit);
            if (_singlePage) _scroll = Mathf.Round(_scroll / _rowHeight) * _rowHeight;
            PositionCounters(_scroll);
            if (_beforeAllocation.HasValue) FocusTime();
        }

        // 分配时点击硬币也应交给选卡处理。重排、快照刷新不能覆盖首次保存的位置。
        internal void FocusTime()
        {
            if (!_beforeAllocation.HasValue)
            {
                _beforeAllocation = _scroll;
                _scrolling = false;
                InputRevision++; // 终止已排队的 CounterMotion 自动滚动
            }
            for (int i = 0; i < GetChildCount(); i++)
            {
                var glyph = GetChild<CounterGlyph>(i);
                if (glyph.Key is not (GameMarkers.Time or "时间标记")) continue;
                float target = RevealTarget(glyph);
                if (target != _scroll) SlideTo(target);
                return;
            }
        }

        internal void ReleaseTime()
        {
            if (_beforeAllocation is not float saved) return;
            _beforeAllocation = null;
            SlideTo(saved);
        }

        internal float Scroll => _scroll;
        internal int InputRevision { get; private set; }

        internal float RevealTarget(CounterGlyph glyph)
        {
            var rect = glyph.GetRect();
            float delta = rect.Position.Y < 0 ? rect.Position.Y : Mathf.Max(0, rect.End.Y - Size.Y);
            return Mathf.Clamp(_scroll + delta, 0, _limit);
        }

        internal void SlideTo(float value)
        {
            float old = _scroll;
            _scroll = Mathf.Clamp(value, 0, _limit);
            if (_singlePage) _scroll = Mathf.Round(_scroll / _rowHeight) * _rowHeight;
            PositionCounters(_scroll - old);
        }

        private void PositionCounters(float delta)
        {
            for (int i = 0; i < GetChildCount(); i++)
            {
                var glyph = GetChild<CounterGlyph>(i);
                glyph.Position -= new Vector2(0, delta);
                glyph.Visible = glyph.Position.Y < Size.Y && glyph.Position.Y + glyph.Size.Y > 0;
            }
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

        internal static bool HitOverflow(Control hovered, Vector2 point)
        {
            for (Node n = hovered; n is Control; n = n.GetParent())
            {
                if (n is CardUI or CouncilCardUI)
                    return n.GetNodeOrNull<BattleCounters>(RootName) is { HasOverflow: true } rows &&
                           new Rect2(Vector2.Zero, rows.Size).HasPoint(rows.GetGlobalTransform().AffineInverse() * point);
                if (n is CardBadgePeek peek) return peek.HitOverflow(point);
            }
            return false;
        }

        internal bool ScrollWheel(MouseButton button, Vector2 hostPoint)
        {
            if (!HasOverflow ||
                !new Rect2(Vector2.Zero, Size).HasPoint(GetTransform().AffineInverse() * hostPoint)) return false;
            float previous = _scroll;
            InputRevision++;
            _scroll = Mathf.Clamp(_scroll + (button == MouseButton.WheelUp ? -_rowHeight : _rowHeight), 0, _limit);
            PositionCounters(_scroll - previous);
            return true;
        }

        internal bool HandleInput(InputEvent ev)
        {
            if (!HasOverflow) return false;
            float previous = _scroll;
            if (ev is InputEventMouseMotion motion && _scrolling)
            {
                _travel += motion.Relative;
                if (!_dragged && _travel.LengthSquared() < 36) return true;
                _dragged = true;
                if (_singlePage)
                {
                    float distance = _dragThumb ? _travel.Y : -_travel.Y;
                    SlideTo(_dragOrigin + Mathf.Round(distance / Scale.Y / Size.Y) * Size.Y);
                    return true;
                }
                float ratio = _dragThumb ? _limit / (Size.Y - ThumbHeight) : -1;
                _scroll = Mathf.Clamp(_scroll + motion.Relative.Y * ratio / Scale.Y, 0, _limit);
            }
            else if (ev is InputEventMouseButton button)
            {
                if (!button.Pressed && button.ButtonIndex == MouseButton.Left && _scrolling)
                {
                    _scrolling = false;
                    if (_singlePage && _dragged)
                    {
                        if (_scroll == _dragOrigin && Mathf.Abs(_travel.Y) > 6)
                            SlideTo(_scroll + ((_travel.Y < 0) != _dragThumb ? Size.Y : -Size.Y));
                        return true;
                    }
                    if (!_dragged && new Rect2(Vector2.Zero, Size).HasPoint(GetTransform().AffineInverse() * button.Position))
                    {
                        // 轻点向后翻一屏，最后一屏再点回到开头。
                        _scroll = _scroll >= _limit ? 0 : Mathf.Min(_limit, _scroll + Size.Y);
                        PositionCounters(_scroll - previous);
                    }
                    return true;
                }
                Vector2 local = GetTransform().AffineInverse() * button.Position;
                if (!button.Pressed || !new Rect2(Vector2.Zero, Size).HasPoint(local)) return false;
                if (button.ButtonIndex == MouseButton.Left)
                {
                    InputRevision++;
                    _dragOrigin = _scroll;
                    _travel = Vector2.Zero;
                    _dragged = false;
                    _scrolling = true;
                    _dragThumb = local.X >= Size.X - 7;
                }
                else if (button.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
                    return ScrollWheel(button.ButtonIndex, button.Position);
                else return false;
            }
            else return false;
            PositionCounters(_scroll - previous);
            return true;
        }
    }
}
