using Godot;
using Script.IO;
using System.Collections.Generic;

namespace Script.UI
{
    // 以 140×196 的战场牌面为坐标系。遮罩只绘制在正面子节点，绝不改写共享卡图。
    internal partial class BattleCardPlate : Control
    {
        private static readonly Color Ink = new("241e1b");
        private static readonly Color Paper = new("f2eee4");
        private readonly int[] _values = new int[4];
        private bool _task, _shield, _gem, _token, _dual, _council, _land, _wide;
        private float _top, _bottom;
        private bool _printedShield, _symbol;
        private int _seat;
        internal bool HasStats { get; private set; }

        public BattleCardPlate()
        {
            Name = "BattleCardPlate";
            MouseFilter = MouseFilterEnum.Ignore;
        }

        internal static BattleCardPlate Attach(Control host)
        {
            var plate = host.GetNodeOrNull<BattleCardPlate>("BattleCardPlate");
            if (plate == null)
            {
                plate = new BattleCardPlate();
                host.AddChild(plate);
                plate.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            }
            return plate;
        }

        internal Rect2 CounterBounds
        {
            get
            {
                if (_task) return new Rect2(96, 53, 32, 112);
                float y = _top + (HasStats ? 20 : 2);
                return new Rect2(16, y, 108, Mathf.Clamp(_bottom-4-y, 16, 48));
            }
        }

        internal void SetCouncil() { _council = true; QueueRedraw(); }
        internal void SetLand(bool task) { _land = true; _task = task; QueueRedraw(); }
        internal void SetArtWidth(int width) { _wide = width == 449; QueueRedraw(); }

        internal void SetCard(Script.Data.Cards.PlayerCardData tmpl, bool shield, bool gem, int inv, int combat, int power, int defense)
        {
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
            _shield = shield;
            _gem = _token ? code is "TK001" or "TK002" or "TK005" or "TK006" or "TK009" or "TK010" : gem;
            HasStats = inv != 0 || combat != 0 || power != 0 || shield;
            _values[0] = inv;
            _values[1] = combat;
            _values[2] = power;
            _values[3] = defense;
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
            float l = _token ? 0 : _wide ? 8 : 10, r = 140 - l;
            float top = _top;
            float bottom = _wide ? 184 : _bottom;
            var points = new List<Vector2> { new(l,top), new(r-6,top), new(r,top+3),
                new(r,bottom-9) };
            if (_gem) points.Add(new(r-6,bottom-10));
            points.Add(new(r-(_gem ? 14 : 2),bottom-2));
            points.Add(new(70,bottom+1));
            if (_printedShield && _token)
            {
                points.Add(new(36,bottom));
                points.Add(new(26,191));
                points.Add(new(11,189));
                points.Add(new(6,bottom));
            }
            else if (_printedShield)
            {
                // 覆盖旧防御盾，避免动态防御和印刷值同时出现。
                points.AddRange(new Vector2[] { new(l+12,bottom), new(l+10,186),
                    new(l+3,191), new(l-3,186), new(l-5,180), new(l-5,172), new(l,170) });
            }
            else points.Add(new(l+3,bottom-2));
            if (!_printedShield || _token) points.Add(new(l,bottom-6));
            DrawColoredPolygon(points.ToArray(), Paper);
            if (HasStats) DrawValues(new Rect2(12,top+1,116,19));
        }

        private void DrawValues(Rect2 rect)
        {
            var font = GetThemeDefaultFont();
            int size = 15;
            float width = 0;
            var texts = new string[4];
            for (int i = 0; i < 4; i++)
            {
                if (i == 3 ? !_shield : _seat == 0 && _values[i] == 0) continue;
                texts[i] = WebSafeText.Int(_values[i]);
                width += 21 + font.GetStringSize(texts[i], fontSize: size).X;
            }
            if (width == 0) return;
            float scale = Mathf.Min(1, rect.Size.X / width);
            DrawSetTransform(rect.GetCenter(), 0, Vector2.One * scale);
            float x = -width / 2;
            for (int i = 0; i < 4; i++)
            {
                if (texts[i] == null) continue;
                var icon = DeckFilterIcons.AttrIcon(i);
                if (icon != null)
                {
                    DrawTextureRect(icon, new Rect2(x, -10, 20, 20), false);
                    // 黑盾素材内印有固定的 1，数字统一使用右侧的实时值。
                    if (i == 3) DrawRect(new Rect2(x+7,-5,6,9), Ink);
                }
                x += 18;
                DrawString(font, new Vector2(x, (font.GetAscent(size)-font.GetDescent(size))/2),
                    texts[i], HorizontalAlignment.Left, -1, size, Ink);
                x += 3 + font.GetStringSize(texts[i], fontSize: size).X;
            }
            DrawSetTransform(Vector2.Zero);
        }
    }
}
