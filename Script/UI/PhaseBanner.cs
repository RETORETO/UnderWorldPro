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
            var background = new StyleBoxFlat { BgColor = new Color(UITheme.Background, 0.95f) };
            background.BorderColor = UITheme.Gold;
            background.BorderWidthTop = 2;
            background.BorderWidthBottom = 2;
            _strip.AddThemeStyleboxOverride("panel", background);
            AddChild(_strip);

            _title = new Label
            {
                MouseFilter = MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            UITheme.ApplyTitle(_title, 46);
            _strip.AddChild(_title);
            _title.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }

        internal bool Observe(GameSnapshot snap)
        {
            var phase = (snap.TurnCount, snap.CurrentPhase, snap.CombatAreaNo);
            if (_lastPhase == phase) return false;
            _lastPhase = phase;
            _title.Text = TurnManager.GetPhaseDisplayName((TurnManager.TurnPhase)snap.CurrentPhase, snap.CombatAreaNo);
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
            const float travelEnd = 0.27f;
            const float exitStart = 0.69f;
            float enter = Mathf.Clamp(progress / travelEnd, 0, 1);
            float exit = Mathf.Clamp((progress - exitStart) / (1 - exitStart), 0, 1);
            float offset = -Mathf.Pow(1 - enter, 3) + exit * exit * exit;
            _strip.Size = new Vector2(Size.X, 104);
            _strip.Position = new Vector2(offset * Size.X, (Size.Y - _strip.Size.Y) * 0.5f);
            _strip.Modulate = new Color(1, 1, 1, Mathf.Min(enter * 2, 1 - exit));
        }
    }
}
