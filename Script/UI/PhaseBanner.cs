using Godot;
using Script.Net;

namespace Script.UI
{
    internal sealed partial class PhaseBanner : Control
    {
        internal const double Duration = 0.6;
        private (int Turn, int Phase, int Area)? _lastPhase;
        private readonly Panel _strip;
        private readonly Label _title;
        private double _remaining;

        internal bool IsPlaying => _remaining > 0;
        internal string CurrentTitle => _title.Text;

        internal PhaseBanner()
        {
            Name = "PhaseBanner";
            MouseFilter = MouseFilterEnum.Ignore;
            ZIndex = Layers.PhaseBanner;
            ZAsRelative = false;
            Hide();
            _strip = new Panel { MouseFilter = MouseFilterEnum.Ignore };
            _strip.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
            _strip.Draw += DrawCrest;
            _strip.Resized += _strip.QueueRedraw;
            AddChild(_strip);

            _title = new Label
            {
                MouseFilter = MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            UITheme.ApplyTitle(_title, 52);
            _title.AddThemeColorOverride("font_color", new Color("ffedbc"));
            _title.AddThemeColorOverride("font_outline_color", new Color("342216"));
            _title.AddThemeConstantOverride("outline_size", 6);
            _title.AddThemeColorOverride("font_shadow_color", new Color("996230"));
            _title.AddThemeConstantOverride("shadow_offset_y", 3);
            _title.AddThemeFontOverride("font", new FontVariation
            {
                BaseFont = GetThemeDefaultFont(), VariationEmbolden = .45f,
                SpacingGlyph = 5
            });
            // 以局部顶点高度着色，保留字形描边和整条提示的淡入淡出。
            _title.Material = new ShaderMaterial
            {
                Shader = new Shader { Code = @"
                    shader_type canvas_item;
                    varying float height_px;
                    void vertex() { height_px = VERTEX.y; }
                    void fragment() {
                        float t = smoothstep(34.0, 83.0, height_px);
                        vec3 gold = mix(vec3(1.0, 0.98, 0.84), vec3(0.83, 0.54, 0.23), t);
                        float shine = 1.0 - smoothstep(0.0, 5.0, abs(height_px - 55.0));
                        COLOR.rgb *= gold + vec3(0.20, 0.24, 0.28) * shine;
                    }" }
            };
            _strip.AddChild(_title);
            _title.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }

        private void DrawCrest()
        {
            var c = _strip.Size/2;
            Color gold = new("e4bd78"), dark = new("14202ef2");
            foreach (int side in new[] {-1,1})
            {
                float w = c.X * side;
                _strip.DrawPolygon(new[] { c+new Vector2(0,-50), c+new Vector2(w,-38),
                    c+new Vector2(w,38), c+new Vector2(0,50) },
                    new[] { dark, new Color(dark,0), new Color(dark,0), dark });
                foreach (int sign in new[] {-1,1})
                {
                    Vector2 tip = c+new Vector2(0,sign*46);
                    _strip.DrawLine(tip,tip+new Vector2(w*.82f,0),gold,1,true);
                    _strip.DrawLine(tip+new Vector2(10*side,sign*4),tip+new Vector2(w*.45f,sign*4),gold,.7f,true);
                    _strip.DrawColoredPolygon(new[] {tip+new Vector2(-6,0),tip+new Vector2(0,-7),
                        tip+new Vector2(6,0),tip+new Vector2(0,7)},gold);
                }
                float gap = Mathf.Min(c.X*.85f, _title.GetMinimumSize().X/2+35);
                var star = c+new Vector2(side*gap,0);
                _strip.DrawLine(star, star+new Vector2(side*28,0),gold,1,true);
                _strip.DrawColoredPolygon(new[] {star+new Vector2(0,-16),star+new Vector2(5,0),
                    star+new Vector2(0,16),star+new Vector2(-5,0)},gold);
            }
        }

        internal bool Observe(GameSnapshot snap)
        {
            var phase = (snap.TurnCount, snap.CurrentPhase, snap.CombatAreaNo);
            if (_lastPhase == phase) return false;
            _lastPhase = phase;
            _title.Text = TurnManager.GetPhaseDisplayName((TurnManager.TurnPhase)snap.CurrentPhase, snap.CombatAreaNo);
            _strip.QueueRedraw();
            _remaining = Duration;
            UpdateStrip();
            return true;
        }

        internal void Advance(double delta)
        {
            if (!IsPlaying) return;
            _remaining = System.Math.Max(0, _remaining - delta);
            UpdateStrip();
        }

        private void UpdateStrip()
        {
            Visible = IsPlaying;
            if (!Visible) return;
            float progress = 1 - (float)(_remaining / Duration);
            float enter = Mathf.SmoothStep(0, .30f, progress);
            float exit = Mathf.SmoothStep(.70f, 1, progress);
            float offset = (enter - 1 + exit) * Mathf.Min(86, Size.X * .065f);
            _strip.Size = new Vector2(Mathf.Min(Size.X, 880), 116);
            _strip.Position = (Size - _strip.Size) / 2 + new Vector2(offset,0);
            _strip.Modulate = new Color(1,1,1,enter*(1-exit));
        }
    }
}
