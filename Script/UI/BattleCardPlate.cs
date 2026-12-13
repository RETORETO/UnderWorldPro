using Godot;
using Script.IO;

namespace Script.UI
{
    // 以各类卡的标准尺寸绘制，缩放跟随卡面，保留悬浮预览使用的原图。
    internal partial class BattleCardPlate : Control
    {
        private static readonly Color Ink = new("241e1b");
        // JC130《深入研究》文字框中央、内缘与压边采样。
        private static readonly Color Paper = new("efe6d2");
        private static readonly Color Edge = new("dccaaa");
        private static readonly Color Rim = new("b0916e");
        private readonly int[] _values = new int[3];
        private bool _task, _token, _dual, _council, _land, _wide;
        private Script.Game.Entities.CardInstance _card;
        private Texture2D _shieldArt;
        private Vector2 _design;
        private float _top, _bottom;
        private bool _printedShield, _symbol;
        private int _seat;
        internal bool HasStats { get; private set; }

        public BattleCardPlate()
        {
            Name = "BattleCardPlate";
            MouseFilter = MouseFilterEnum.Ignore;
        }

        // 墓地与堆叠区会直接改 Size，资产区只改祖先 Scale。这里只换算局部尺寸。
        internal static Vector2 LocalScale(Control host, Vector2 design)
            => host.Size.X > 0 && host.Size.Y > 0 ? host.Size / design : Vector2.One;

        private void FitHost()
        {
            if (_design != Vector2.Zero) Scale = LocalScale(GetParent<Control>(), _design);
        }

        public override void _EnterTree()
        {
            GetParent<Control>().Resized += FitHost;
            FitHost();
        }

        public override void _ExitTree() => GetParent<Control>().Resized -= FitHost;

        internal static BattleCardPlate Attach(Control host)
        {
            var plate = host.GetNodeOrNull<BattleCardPlate>("BattleCardPlate");
            if (plate == null)
            {
                plate = new BattleCardPlate();
                host.AddChild(plate);
                if (host is Label) plate.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            }
            return plate;
        }

        internal Rect2 CounterBounds
        {
            get
            {
                if (_task) return new Rect2(96, 53, 32, 112);
                float y = _top + (HasStats ? 20 : 2);
                // 多领域时在图标上方滚动。单领域可继续使用两个角标之间的空间。
                if (_card.MagicDomains.Count > 1 && !_dual)
                    return new Rect2(16, y, 108, Mathf.Max(16, Mathf.Floor((_bottom-16-y)/16)*16));
                float left = _card.HasDefense ? (_token ? 33 : 26) : 16;
                float right = _card.MagicDomains.Count > 0 ? (_token ? 101 : 110) : 124;
                return new Rect2(left, y, right-left, Mathf.Clamp(_bottom-4-y, 16, 48));
            }
        }

        private void SetDesign(Vector2 size)
        {
            Size = _design = size;
            FitHost();
            QueueRedraw();
        }

        internal void SetCouncil() { _council = true; SetDesign(new(100,140)); }
        internal void SetLand(bool task) { _land = true; _task = task; SetDesign(new(196,140)); }
        internal void SetArtWidth(int width) { _wide = width == 449; QueueRedraw(); }

        internal void SetCard(Script.Game.Entities.CardInstance card, int inv, int combat, int power)
        {
            _card = card;
            var tmpl = card.PlayerTemplate;
            SetDesign(new(140,196));
            _task = tmpl.IsTaskArea;
            _token = tmpl.UID?.StartsWith("TK", System.StringComparison.Ordinal) == true;
            _dual = !string.IsNullOrEmpty(tmpl.AlternateFormUid);
            // 指示物采用无侧边框版式，部分早期印刷的图框高度不同。
            string code = _token && tmpl.UID.Length >= 5 ? tmpl.UID[..5] : "";
            _symbol = code is "TK007" or "TK011";
            _top = code switch
            {
                "TK009" => 112,
                "TK010" => 117,
                "TK012" or "TK013" => 132,
                _ => _dual ? 148 : _token ? 131 : 126
            };
            _bottom = _token ? 179 : 182;
            _printedShield = tmpl.HasDefense;
            if (card.HasDefense && _shieldArt == null)
                CardArtStore.Request("res://Cards/Image/PlayerCards/JC/JC001_tonglingmaotouying.webp", texture =>
                {
                    if (!IsInstanceValid(this)) return;
                    _shieldArt = texture;
                    QueueRedraw();
                });
            HasStats = inv != 0 || combat != 0 || power != 0;
            _values[0] = inv;
            _values[1] = combat;
            _values[2] = power;
            QueueRedraw();
        }

        internal void SetArea(int seat, int inv, int combat, int power)
        {
            _seat = seat;
            _values[0] = inv;
            _values[1] = combat;
            _values[2] = power;
            QueueRedraw();
        }

        // 470×640 的四张扫描图有额外出血边，XQ 批次则已经裁得较紧。
        internal static Texture2D FitArt(Texture2D source)
        {
            if (source.GetSize() != new Vector2(470, 640)) return source;
            return new AtlasTexture { Atlas = source, Region = new Rect2(18, 20, 434, 600) };
        }

        public override void _Draw()
        {
            if (_council)
            {
                DrawColoredPolygon(new Vector2[] { new(0,61), new(100,61), new(100,123),
                    new(96,123), new(96,117), new(83,117), new(83,123), new(0,123) }, Paper);
                return;
            }
            if (_land)
            {
                // 普通地区保留右下角分数菱形，任务保留组织徽记。
                DrawColoredPolygon(_task
                    ? new Vector2[] { new(11,94),new(182,94),new(182,115),new(171,115),new(164,125),new(167,130),new(14,130),new(11,126) }
                    : new Vector2[] { new(11,94),new(182,94),new(182,129),new(164,129),new(179,112),new(162,95),new(145,112),new(160,129),new(14,129),new(11,126) },
                    Paper);
                return;
            }
            if (_seat != 0)
            {
                float width = Mathf.Min(134, Size.X);
                var rect = new Rect2((Size.X - width) / 2, 0, width, 22);
                DrawRect(rect, Paper);
                DrawRect(rect, PlayerSide.ColorOf(_seat), false, 2);
                DrawValues(rect.Grow(-2));
                return;
            }
            if (_task)
            {
                // 横版任务转竖后，原文字框在右侧。保留左下角赢取势力与右上角组织。
                DrawColoredPolygon(new Vector2[] { new(94,15), new(115,15), new(125,29),
                    new(130,29), new(130,180), new(126,185), new(94,185) }, Paper);
                if (HasStats) DrawValues(new Rect2(94, 32, 36, 19));
                return;
            }
            if (_symbol) return;
            if (_dual)
                DrawColoredPolygon(new Vector2[] { new(11,21), new(115,21), new(129,31),
                    new(129,42), new(117,47), new(11,47) }, Paper);
            float left = _token ? 0 : _wide ? 8 : 10;
            float bottom = _wide ? 184 : _bottom;
            DrawPaper(left, _top, bottom);
            if (HasStats) DrawValues(new Rect2(12,_top+1,116,19));
            DrawCorners(bottom);
        }

        // JC130 原图为 400×560，文字框范围 x=30..370、y=359..520。
        private void DrawPaper(float l, float t, float b)
        {
            float r = 140-l;
            Vector2[] edge = { new(l,t),new(r,t),new(r,b-7),new(r-1,b-4),
                new(r-4,b-2),new(105,b),new(70,b+1),new(35,b),new(l+4,b-2),
                new(l+1,b-4),new(l,b-7) };
            DrawColoredPolygon(edge, Paper);
            var center = new Vector2(70,(t+b)/2);
            for (int i=0; i<edge.Length; i++)
            {
                var a = edge[i];
                var z = edge[(i+1)%edge.Length];
                DrawPolygon(new[] { a,z,z.Lerp(center,.16f),a.Lerp(center,.16f) },
                    new[] { Rim,Rim,Paper,Paper });
            }
            DrawPolyline(edge, Edge, .65f, true);
        }

        private void DrawCorners(float bottom)
        {
            float x = _token ? 21 : _wide ? 11 : 14;
            float y = bottom-2;
            if (_printedShield)
                DrawColoredPolygon(new Vector2[] { new(x-10,y-9),new(x,y-13),new(x+10,y-9),
                    new(x+9,y+4),new(x,y+12),new(x-9,y+4) }, Edge);
            if (_card.HasDefense) DrawShield(new Vector2(x,y));

            float gemX = _token ? 116 : _wide ? 128 : 125;
            var printed = _card.PlayerTemplate.MagicDomains;
            if (printed != null)
                foreach (var domain in printed)
                {
                    if (DeckFilterIcons.DomainName(domain) == null) continue;
                    DrawColoredPolygon(new Vector2[] { new(gemX-13,y),new(gemX,y-13),
                        new(gemX+13,y),new(gemX,y+13) }, Edge);
                    break;
                }
            int slot = 0;
            int count = _card.MagicDomains.Count;
            float side = count > 1 ? 26 : 34;
            float step = Mathf.Min(23, (gemX - x - 23) / Mathf.Max(1, count-1));
            foreach (var domain in _card.MagicDomains)
            {
                var icon = DeckFilterIcons.DomainIcon(domain);
                if (icon == null) continue;
                DrawTextureRect(icon, new Rect2(gemX-side/2-slot*step, y-side/2, side, side), false);
                slot++;
            }
        }

        // 按 JC001 原图像素裁出银盾轮廓，内层盖掉印刷数字，复用卡图缓存。
        private void DrawShield(Vector2 center)
        {
            Vector2[] source = { new(16,494),new(39,485),new(62,494),new(61,516),
                new(57,529),new(50,538),new(39,545),new(28,538),new(21,529),new(17,516) };
            var points = new Vector2[source.Length];
            var uv = new Vector2[source.Length];
            for (int i=0; i<source.Length; i++)
            {
                points[i] = center+(source[i]-new Vector2(39,515))*.45f;
                uv[i] = source[i]/new Vector2(400,560);
            }
            DrawColoredPolygon(points, _shieldArt == null ? Edge : Colors.White, uv, _shieldArt);
            for (int i=0; i<points.Length; i++) points[i] = center+(points[i]-center)*.79f;
            DrawColoredPolygon(points,new Color("413c37"));
            var font = GetThemeDefaultFont();
            var value = WebSafeText.Int(_card.CurrentDefense);
            int size = value.Length == 1 ? 15 : value.Length == 2 ? 12 : 9;
            DrawString(font,center+new Vector2(-10,(font.GetAscent(size)-font.GetDescent(size))/2-1),
                value,HorizontalAlignment.Center,20,size,Colors.White);
        }

        private void DrawValues(Rect2 rect)
        {
            var font = GetThemeDefaultFont();
            int size = 15;
            float width = 0;
            var texts = new string[3];
            for (int i = 0; i < 3; i++)
            {
                if (_seat == 0 && _values[i] == 0) continue;
                texts[i] = WebSafeText.Int(_values[i]);
                width += 21 + font.GetStringSize(texts[i], fontSize: size).X;
            }
            if (width == 0) return;
            float scale = Mathf.Min(1, rect.Size.X / width);
            DrawSetTransform(rect.GetCenter(), 0, Vector2.One * scale);
            float x = -width / 2;
            for (int i = 0; i < 3; i++)
            {
                if (texts[i] == null) continue;
                var icon = DeckFilterIcons.AttrIcon(i);
                if (icon != null) DrawTextureRect(icon, new Rect2(x, -10, 20, 20), false);
                x += 18;
                DrawString(font, new Vector2(x, (font.GetAscent(size)-font.GetDescent(size))/2),
                    texts[i], HorizontalAlignment.Left, -1, size, Ink);
                x += 3 + font.GetStringSize(texts[i], fontSize: size).X;
            }
            DrawSetTransform(Vector2.Zero);
        }
    }
}
