using Godot;
using System.Collections.Generic;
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
        private readonly int[] _measured = new int[3];
        private readonly float[] _widths = new float[3];
        private Font _measuredFont;
        private readonly string[] _statText = new string[3];
        private bool _task, _token, _dual, _council, _land, _wide;
        private Script.Game.Entities.CardInstance _card;
        internal const string ShieldPath = "res://Cards/Image/PlayerCards/JC/JC001_tonglingmaotouying.webp";
        private Texture2D _shieldArt;
        private string _templateId;
        private bool _defense, _printedGem;
        private int _defenseValue;
        private readonly List<Script.Enums.MagicDomain> _domains = new(3);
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
            if (_design == size) return;
            Size = _design = size;
            FitHost();
            QueueRedraw();
        }

        internal void SetCouncil() { _council = true; SetDesign(new(100,140)); }
        internal void SetLand(bool task) { _land = true; _task = task; SetDesign(new(196,140)); }
        internal void SetArtWidth(int width)
        {
            if (_wide == (width == 449)) return;
            _wide = width == 449;
            QueueRedraw();
        }

        internal void SetCard(Script.Game.Entities.CardInstance card, int inv, int combat, int power)
        {
            _card = card;
            var tmpl = card.PlayerTemplate;
            bool gem = false;
            if (tmpl.MagicDomains is { } printed)
                foreach (var domain in printed)
                    if (DeckFilterIcons.DomainName(domain) != null) { gem = true; break; }
            bool token = tmpl.UID?.StartsWith("TK", System.StringComparison.Ordinal) == true;
            bool dual = !string.IsNullOrEmpty(tmpl.AlternateFormUid);
            // The instance can be mutated in place. Compare the actual painted values.
            if (_design != Vector2.Zero && _templateId == tmpl.UID && _task == tmpl.IsTaskArea &&
                _dual == dual && _printedShield == tmpl.HasDefense && _printedGem == gem &&
                _defense == card.HasDefense && _defenseValue == card.CurrentDefense &&
                _values[0] == inv && _values[1] == combat && _values[2] == power &&
                _domains.Count == card.MagicDomains.Count && (!_defense || _shieldArt != null))
            {
                int i = 0;
                while (i < _domains.Count && _domains[i] == card.MagicDomains[i]) i++;
                if (i == _domains.Count) return;
            }
            _templateId = tmpl.UID;
            _printedGem = gem;
            _defense = card.HasDefense;
            _defenseValue = card.CurrentDefense;
            _domains.Clear();
            _domains.AddRange(card.MagicDomains);
            SetDesign(new(140,196));
            _task = tmpl.IsTaskArea;
            _token = token;
            _dual = dual;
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
                CardArtStore.Request(ShieldPath, texture =>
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
            if (_seat == seat && _values[0] == inv && _values[1] == combat && _values[2] == power) return;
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
            if (_card == null) return; // 预热节点尚未绑定实体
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
            DrawPlate(left, bottom);
        }

        // JC130 原图为 400×560，文字框范围 x=30..370、y=359..520。
        // Only the fixed printed layouts use these buffers. No cards, textures or RIDs are retained.
        private sealed class PaperGeometry
        {
            internal readonly Vector2[] Points;
            internal readonly Color[] Colors;
            internal readonly int[] Indices;

            internal PaperGeometry(float l, float t, float b, CornerGeometry corners)
            {
                float r = 140-l;
                var EdgePoints = new Vector2[] { new(l,t),new(r,t),new(r,b-7),new(r-1,b-4),
                    new(r-4,b-2),new(105,b),new(70,b+1),new(35,b),new(l+4,b-2),
                    new(l+1,b-4),new(l,b-7) };
                int n = EdgePoints.Length;
                int center = 2*n;
                int start = center + 1;
                int outline = start + (corners?.Points.Length ?? 0);
                Points = new Vector2[outline + 3*n];
                Colors = new Color[Points.Length];
                int outlineIndex = 9*n + (corners?.Indices.Length ?? 0);
                Indices = new int[outlineIndex + 12*(n-1)];
                if (corners != null)
                {
                    corners.Points.CopyTo(Points, start);
                    corners.Tints.CopyTo(Colors, start);
                    for (int i = 0; i < corners.Indices.Length; i++)
                        Indices[9*n+i] = start + corners.Indices[i];
                }
                Points[center] = new Vector2(70,(t+b)/2);
                Colors[center] = Paper;
                // Two triangles for each rim segment and one for the opaque inner fan.
                int k = 0;
                for (int i = 0; i < n; i++)
                {
                    int next = (i+1)%n;
                    Points[i] = EdgePoints[i];
                    Points[n+i] = Points[i].Lerp(Points[center], .16f);
                    Colors[i] = Rim;
                    Colors[n+i] = Paper;
                    Indices[k++] = i; Indices[k++] = next; Indices[k++] = n+next;
                    Indices[k++] = i; Indices[k++] = n+next; Indices[k++] = n+i;
                    Indices[k++] = n+i; Indices[k++] = n+next; Indices[k++] = center;
                }
                // Preserve the open left edge of the original path. A translucent
                // fringe on either side approximates the antialiased hairline.
                k = outlineIndex;
                for (int i = 0; i < n; i++)
                {
                    var before = EdgePoints[i == 0 ? 0 : i-1];
                    var after = EdgePoints[i == n-1 ? i : i+1];
                    var a = (EdgePoints[i] - before).Normalized();
                    var bDir = (after - EdgePoints[i]).Normalized();
                    var tangent = (a + bDir).Normalized();
                    var normal = new Vector2(-tangent.Y, tangent.X);
                    var offset = normal * (.95f / Mathf.Max(.5f, tangent.Dot(i == 0 ? bDir : a)));
                    int p = outline + 3*i;
                    Points[p] = EdgePoints[i] - offset;
                    Points[p+1] = EdgePoints[i];
                    Points[p+2] = EdgePoints[i] + offset;
                    Colors[p] = Colors[p+2] = new Color(Edge, 0);
                    Colors[p+1] = new Color(Edge, .68f);
                    if (i == n-1) break;
                    for (int j = p; j < p+2; j++)
                    {
                        Indices[k++] = j; Indices[k++] = j+3; Indices[k++] = j+4;
                        Indices[k++] = j; Indices[k++] = j+4; Indices[k++] = j+1;
                    }
                }
            }
        }

        private static readonly Dictionary<(float, float, float, CornerGeometry), PaperGeometry> Papers = new();

        private static PaperGeometry PaperFor(float l, float t, float b, CornerGeometry corners)
        {
            if (!Papers.TryGetValue((l,t,b,corners), out var paper))
                Papers[(l,t,b,corners)] = paper = new PaperGeometry(l,t,b,corners);
            return paper;
        }

        // Cache geometry for the finite printed layouts only. Texture ownership stays with the plate.
        private sealed class CornerGeometry
        {
            internal readonly Vector2[] Points, Ring, UV;
            internal readonly Color[] Tints;
            internal readonly int[] Indices, RingIndices;
            private static readonly Vector2[] Shield =
            {
                new(16,494),new(39,485),new(62,494),new(61,516),new(57,529),
                new(50,538),new(39,545),new(28,538),new(21,529),new(17,516)
            };

            internal CornerGeometry(Vector2 center, float gemX, bool printed, bool gem, bool defense)
            {
                float x = center.X, y = center.Y;
                var vertices = new List<Vector2>();
                var colors = new List<Color>();
                var triangles = new List<int>();
                void Add(Color tint, params Vector2[] polygon)
                {
                    int start = vertices.Count;
                    vertices.AddRange(polygon);
                    for (int i = 0; i < polygon.Length; i++) colors.Add(tint);
                    for (int i = 2; i < polygon.Length; i++)
                    {
                        triangles.Add(start);
                        triangles.Add(start+i-1);
                        triangles.Add(start+i);
                    }
                }

                if (printed) Add(Edge, new(x-10,y-9),new(x,y-13),new(x+10,y-9),
                    new(x+9,y+4),new(x,y+12),new(x-9,y+4));
                if (gem) Add(Edge, new(gemX-13,y),new(gemX,y-13),new(gemX+13,y),new(gemX,y+13));
                if (defense)
                {
                    // Keep only the silver border of JC001. The opaque center joins the corner batch.
                    int n = Shield.Length;
                    Ring = new Vector2[2*n];
                    UV = new Vector2[2*n];
                    RingIndices = new int[6*n];
                    var origin = new Vector2(39,515);
                    var size = new Vector2(400,560);
                    for (int i = 0, k = 0; i < n; i++)
                    {
                        var delta = Shield[i]-origin;
                        Ring[i] = center+delta*.45f;
                        Ring[n+i] = center+delta*(.45f*.79f);
                        UV[i] = Shield[i]/size;
                        UV[n+i] = (origin+delta*.79f)/size;
                        int next = (i+1)%n;
                        RingIndices[k++] = i; RingIndices[k++] = next; RingIndices[k++] = n+next;
                        RingIndices[k++] = i; RingIndices[k++] = n+next; RingIndices[k++] = n+i;
                    }
                    Add(new Color("413c37"), Ring[n..]);
                }
                Points = vertices.ToArray();
                Tints = colors.ToArray();
                Indices = triangles.ToArray();
            }
        }

        private static readonly Dictionary<(Vector2, float, bool, bool, bool), CornerGeometry> Corners = new();
        private static readonly Color[] PlainBorder = { Edge }, SilverBorder = { Colors.White };

        // 原始 128px 图标之间保留透明间隔。只缓存一张图集，缺图或压缩格式不支持时
        // 仍用原图逐张绘制。组卡器及预览的纹理与尺寸不变。
        private const int IconSize = 128, Pitch = IconSize + 2;
        private static ImageTexture _icons;
        private static bool _triedIcons;

        internal static Rect2I IconRegion(int index) =>
            new(index % 4 * Pitch + 1, index / 4 * Pitch + 1, IconSize, IconSize);

        internal static ImageTexture BuildIcons()
        {
            using var atlas = CreateAtlas();
            return atlas == null ? null : ImageTexture.CreateFromImage(atlas);
        }

        private static Image CreateAtlas()
        {
            var atlas = Image.CreateEmpty((int)AtlasSize.X, (int)AtlasSize.Y, false, Image.Format.Rgba8);
            atlas.Fill(new Color(0, 0, 0, 0));
            for (int i = 0; i < 8; i++)
            {
                var texture = i < 3 ? DeckFilterIcons.AttrIcon(i)
                    : DeckFilterIcons.DomainIcon((Script.Enums.MagicDomain)(i - 3));
                using var image = texture?.GetImage();
                if (image == null || image.IsCompressed() || image.GetSize() != new Vector2I(IconSize, IconSize))
                {
                    atlas.Dispose();
                    return null;
                }
                if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
                atlas.BlitRect(image, new Rect2I(Vector2I.Zero, image.GetSize()), IconRegion(i).Position);
            }
            return atlas;
        }

        private bool DrawIcon(int index, Rect2 rect)
        {
            if (!_triedIcons)
            {
                _triedIcons = true;
                _icons = BuildIcons();
            }
            if (_icons != null)
            {
                DrawTextureRectRegion(_icons, rect, IconRegion(index));
                return true;
            }
            var icon = index < 3 ? DeckFilterIcons.AttrIcon(index)
                : DeckFilterIcons.DomainIcon((Script.Enums.MagicDomain)(index - 3));
            if (icon == null) return false;
            DrawTextureRect(icon, rect, false);
            return true;
        }

        private void DrawPlate(float left, float bottom)
        {
            float x = _token ? 21 : _wide ? 11 : 14;
            float y = bottom-2;
            float gemX = _token ? 116 : _wide ? 128 : 125;
            bool gem = false;
            if (_card.PlayerTemplate.MagicDomains is { } printed)
                foreach (var domain in printed)
                    if (DeckFilterIcons.DomainName(domain) != null) { gem = true; break; }
            var center = new Vector2(x,y);
            bool defense = _card.HasDefense;
            var key = (center, gemX, _printedShield, gem, defense);
            if (!Corners.TryGetValue(key, out var corners))
                Corners[key] = corners = new CornerGeometry(center, gemX, _printedShield, gem, defense);
            // Disjoint bands can share the paper mesh and submit all icons before text.
            bool merge = _top + 22 < bottom - 22;
            var paper = PaperFor(left, _top, bottom, merge ? corners : null);
            bool combined = merge && defense && _shieldArt != null &&
                TryDrawCachedPlate(paper, corners, x, gemX, y);
            if (!combined)
                RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), paper.Indices, paper.Points, paper.Colors);
            var stats = new Rect2(12,_top+1,116,19);
            if (!merge && HasStats) DrawValues(stats);
            if (!merge && corners.Indices.Length != 0)
                RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), corners.Indices, corners.Points, corners.Tints);
            if (defense && !combined)
            {
                RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), corners.RingIndices, corners.Ring,
                    _shieldArt == null ? PlainBorder : SilverBorder, corners.UV, texture: _shieldArt?.GetRid() ?? default);
                if (!merge) DrawDefense(center);
            }
            if (!combined) DrawDomains(x, gemX, y);
            if (merge)
            {
                if (HasStats) DrawValues(stats);
                if (defense) DrawDefense(center);
            }
        }

        // A white patch tints the paper vertices. The shield and domain icons share
        // the same texture. Never read an uploaded card back from the GPU.
        private const int AtlasTop = 2 * Pitch;
        private static readonly Vector2 AtlasSize = new(4 * Pitch, AtlasTop + 84);
        private static ImageTexture _plateAtlas;
        private static readonly Dictionary<(PaperGeometry, int), PlateMesh> PlateMeshes = new();

        internal static void CaptureShield(Image source)
        {
            if (_plateAtlas != null || source.GetSize() != new Vector2I(400, 560)) return;
            using var atlas = CreateAtlas();
            if (atlas == null) return;
            CopyShield(source, atlas);
            if (_icons == null) _icons = ImageTexture.CreateFromImage(atlas);
            else _icons.Update(atlas);
            _triedIcons = true;
            _plateAtlas = _icons;
        }

        internal static void CopyShield(Image source, Image atlas)
        {
            using var patch = source.GetRegion(new Rect2I(0, 480, 80, 80));
            if (patch.GetFormat() != Image.Format.Rgba8) patch.Convert(Image.Format.Rgba8);
            atlas.BlitRect(patch, new Rect2I(0, 0, 80, 80), new Vector2I(0, AtlasTop + 2));
            atlas.FillRect(new Rect2I(86, AtlasTop + 2, 8, 8), Colors.White);
        }

        private sealed class PlateMesh
        {
            internal readonly Vector2[] Points, UV;
            internal readonly Color[] Tints;
            internal readonly int[] Indices;

            internal PlateMesh(PaperGeometry paper, CornerGeometry corners, List<Script.Enums.MagicDomain> domains,
                float x, float gemX, float y)
            {
                int p = paper.Points.Length, k = paper.Indices.Length;
                Points = new Vector2[p + corners.Ring.Length + domains.Count * 4];
                UV = new Vector2[Points.Length];
                Tints = new Color[Points.Length];
                Indices = new int[k + corners.RingIndices.Length + domains.Count * 6];
                paper.Points.CopyTo(Points, 0);
                paper.Colors.CopyTo(Tints, 0);
                paper.Indices.CopyTo(Indices, 0);
                System.Array.Fill(UV, new Vector2(90, AtlasTop + 6) / AtlasSize, 0, p);
                System.Array.Fill(Tints, Colors.White, p, Tints.Length - p);
                corners.Ring.CopyTo(Points, p);
                foreach (int index in corners.RingIndices) Indices[k++] = p + index;
                foreach (var uv in corners.UV)
                    UV[p++] = (uv * new Vector2(400, 560) + new Vector2(0, AtlasTop + 2 - 480)) / AtlasSize;
                for (int i = 0; i < domains.Count; i++)
                {
                    var box = DomainRect(x, gemX, y, domains.Count, i);
                    Rect2 icon = IconRegion(3 + (int)domains[i]);
                    foreach (int index in Quad) Indices[k++] = p + index;
                    foreach (var offset in UnitCorners)
                    {
                        Points[p] = box.Position + box.Size * offset;
                        UV[p++] = (icon.Position + icon.Size * offset) / AtlasSize;
                    }
                }
            }

            private static readonly int[] Quad = { 0, 1, 2, 0, 2, 3 };
            private static readonly Vector2[] UnitCorners = { Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down };
        }

        private bool TryDrawCachedPlate(PaperGeometry paper, CornerGeometry corners, float x, float gemX, float y)
        {
            if (_plateAtlas == null || _domains.Count > 3) return false;
            int code = 0;
            foreach (var domain in _domains)
            {
                if ((uint)domain >= 5) return false;
                code = code * 6 + 1 + (int)domain;
            }
            // Paper identity includes its printed layout and shield geometry.
            if (!PlateMeshes.TryGetValue((paper, code), out var mesh))
            {
                if (PlateMeshes.Count >= 128) return false;
                PlateMeshes[(paper, code)] = mesh = new PlateMesh(paper, corners, _domains, x, gemX, y);
            }
            RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), mesh.Indices, mesh.Points,
                mesh.Tints, mesh.UV, texture: _plateAtlas.GetRid());
            return true;
        }

        private static Rect2 DomainRect(float x, float gemX, float y, int count, int slot)
        {
            float side = count > 1 ? 26 : 34;
            float step = Mathf.Min(23, (gemX - x - 23) / Mathf.Max(1, count-1));
            return new Rect2(gemX-side/2-slot*step, y-side/2, side, side);
        }

        private void DrawDomains(float x, float gemX, float y)
        {
            int slot = 0;
            int count = _card.MagicDomains.Count;
            foreach (var domain in _card.MagicDomains)
            {
                if ((uint)domain < 5 && DrawIcon(3 + (int)domain,
                    DomainRect(x, gemX, y, count, slot))) slot++;
            }
        }

        private void DrawDefense(Vector2 center)
        {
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
            if (_measuredFont != font)
            {
                _measuredFont = font;
                System.Array.Clear(_statText);
            }
            float width = 0;
            System.Span<float> widths = stackalloc float[3];
            for (int i = 0; i < 3; i++)
            {
                if (_seat == 0 && _values[i] == 0) continue;
                if (_statText[i] == null || _measured[i] != _values[i])
                {
                    _measured[i] = _values[i];
                    _statText[i] = WebSafeText.Int(_values[i]);
                    _widths[i] = font.GetStringSize(_statText[i], fontSize: size).X;
                }
                widths[i] = _widths[i];
                width += 21 + widths[i];
            }
            if (width == 0) return;
            float scale = Mathf.Min(1, rect.Size.X / width);
            var origin = rect.GetCenter();
            float baseline = (font.GetAscent(size)-font.GetDescent(size))/2;
            float x = -width / 2;
            for (int i = 0; i < 3; i++)
            {
                if (_seat == 0 && _values[i] == 0) continue;
                DrawIcon(i, new Rect2(origin + new Vector2(x, -10) * scale, Vector2.One * (20 * scale)));
                float advance = widths[i];
                widths[i] = x + 18;
                x += 21 + advance;
            }
            // Adjacent number glyphs can share a font draw batch.
            if (scale != 1)
            {
                DrawSetTransform(origin, 0, Vector2.One * scale);
                origin = Vector2.Zero;
            }
            for (int i = 0; i < 3; i++)
            {
                if (_seat == 0 && _values[i] == 0) continue;
                DrawString(font, origin + new Vector2(widths[i], baseline),
                    _statText[i], HorizontalAlignment.Left, -1, size, Ink);
            }
            if (scale != 1) DrawSetTransform(Vector2.Zero);
        }
    }
}
