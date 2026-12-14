using Godot;

namespace Script.UI
{
    /// <summary>
    /// 堆叠条目 → 目标 的箭头。Control + _Draw() 自绘（兼容 Web 导出）。
    /// 箭头层（ArrowLayer）负责把它 AddChild 并每帧维护起点/终点，然后 QueueRedraw()。
    /// </summary>
    public partial class StackArrow : Control
    {
        private Vector2 _from;
        private Vector2 _to;
        private Color _color = Colors.White;
        private int _bendSeat;

        public void SetPoints(Vector2 from, Vector2 to)
        {
            if (_from == from && _to == to) return;
            _from = from;
            _to = to;
            QueueRedraw();
        }

        public void SetColor(Color color)
        {
            if (_color == color) return;
            _color = color;
            QueueRedraw();
        }

        public void SetBendSeat(int seat)
        {
            if (_bendSeat == seat) return;
            _bendSeat = seat;
            QueueRedraw();
        }

        internal static Vector2 EdgeToward(Rect2 bounds, Vector2 target)
        {
            var center = bounds.GetCenter();
            var delta = target - center;
            if (delta.IsZeroApprox()) return center;
            float horizontal = bounds.Size.X / (2f * Mathf.Max(0.001f, Mathf.Abs(delta.X)));
            float vertical = bounds.Size.Y / (2f * Mathf.Max(0.001f, Mathf.Abs(delta.Y)));
            return center + delta * Mathf.Min(horizontal, vertical);
        }

        internal static Vector2 CurveControl(Vector2 from, Vector2 to, int seat)
        {
            var delta = to - from;
            var normal = new Vector2(-delta.Y, delta.X).Normalized();
            float bend = Mathf.Min(delta.Length() * 0.38f, 160f);
            return from.Lerp(to, 0.5f) + normal * (seat == 2 ? -bend : bend);
        }

        private static Vector2 CurvePoint(Vector2 from, Vector2 control, Vector2 to, float t) =>
            from.Lerp(control, t).Lerp(control.Lerp(to, t), t);

        public override void _Draw()
        {
            var toLocal = GetGlobalTransform().AffineInverse();
            var from = toLocal * _from;
            var tip = toLocal * _to;
            float distance = from.DistanceTo(tip);
            if (distance < 5f) return;

            var control = CurveControl(from, tip, _bendSeat);
            float headLength = Mathf.Clamp(distance * 0.23f, 5f, 18f);
            float strokeEnd = 1f - headLength / (2f * control.DistanceTo(tip));
            int count = Mathf.Clamp(Mathf.RoundToInt((distance - headLength) / 18f), 1, 120);
            var shadow = new Color(0.05f, 0.07f, 0.10f, 0.72f);
            for (int i = 0; i < count; i++)
            {
                float progress = (i + 1f) / count;
                float start = strokeEnd * i / count;
                float end = strokeEnd * (i + Mathf.Lerp(0.48f, 0.82f, progress)) / count;
                var dashStart = CurvePoint(from, control, tip, start);
                var dashEnd = CurvePoint(from, control, tip, end);
                float width = Mathf.Lerp(2.5f, 5f, progress);
                float opacity = Mathf.Lerp(0.34f, 1f, progress);
                DrawLine(dashStart, dashEnd, new Color(shadow, shadow.A * opacity), width + 3f, true);
                DrawLine(dashStart, dashEnd, new Color(_color, _color.A * opacity), width, true);
            }

            Vector2 forward = (tip - control).Normalized();
            Vector2 flank = new Vector2(-forward.Y, forward.X) * (headLength * 0.49f);
            Vector2 back = tip - forward * headLength;
            Vector2[] head = { tip, back + flank, back + forward * (headLength * 0.25f), back - flank };
            DrawColoredPolygon(head, _color);
            DrawPolyline(new[] { head[0], head[1], head[2], head[3], head[0] }, shadow, 1.5f, true);
        }
    }
}
