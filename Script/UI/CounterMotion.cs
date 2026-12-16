using System.Collections.Generic;
using Godot;
using Script.Enums;

namespace Script.UI
{
    // 按卡牌身份比对两次已显示的状态。折叠区、镜像卡和预览不加入这张表。
    internal sealed class CounterMotion
    {
        private readonly record struct Id(string Owner, string Key, int Side);
        private readonly record struct Pose(int Count, Vector2 Position, Vector2 Size, Vector2 Scale,
            float Diameter, CounterGlyph Glyph, bool Shown, long Order, float Phase);
        internal enum Kind { Enter, Leave, Pulse }
        private sealed class Flight
        {
            internal Id Id;
            internal Kind Kind;
            internal Control Host;
            internal CounterGlyph Real, Copy;
            internal Vector2 Origin, Scale;
            internal float Age;
        }

        private sealed class Reveal
        {
            internal Id Id;
            internal BattleCounters Rows;
            internal CounterGlyph Glyph;
            internal float From, Target, Age;
            internal int InputRevision;
        }

        private readonly List<Reveal> _reveals = new();
        internal int RevealCount => _reveals.Count;
        private Dictionary<Id, Pose> _last = new(), _next = new();
        private readonly Dictionary<string, Control> _hosts = new();
        private readonly List<Flight> _active = new();
        private bool _ready;
        private int _seat;
        private string _match;
        internal int ActiveCount => _active.Count;

        internal void Reset()
        {
            for (int i = _active.Count - 1; i >= 0; i--) Finish(i);
            for (int i = _reveals.Count - 1; i >= 0; i--) CancelReveal(i);
            _last.Clear();
            _next.Clear();
            _hosts.Clear();
            _ready = false;
        }

        internal void Begin(string match, int seat)
        {
            if (_seat != seat || _match != match) Reset();
            _seat = seat;
            _match = match;
            _next.Clear();
            _hosts.Clear();
        }

        internal static bool OnField(CardZone zone, bool stacked) =>
            !stacked && zone is CardZone.AreaZone or CardZone.CoreZone;

        internal void Card(string uid, Control host)
        {
            _hosts[uid] = host;
            var rows = host.GetNodeOrNull<BattleCounters>("__CardCounters");
            if (rows == null) return;
            for (int i = 0; i < rows.GetChildCount(); i++)
                RestoreOrder(uid, rows.GetChild<CounterGlyph>(i));
            rows.RestoreOrder();
            for (int i = 0; i < rows.GetChildCount(); i++)
                Observe(uid, rows.GetChild<CounterGlyph>(i), rows.Position, rows.Scale);
        }

        private void RestoreOrder(string uid, CounterGlyph glyph)
        {
            if (glyph?.Key != null && _last.TryGetValue(new Id(uid, glyph.Key, glyph.Side), out var old))
            {
                glyph.Order = old.Order;
                if (old.Glyph != glyph) glyph.SetLift(0, old.Phase);
            }
        }

        internal void Area(string uid, AreaCardUI host)
        {
            _hosts[uid] = host;
            var power = host.GetNodeOrNull<CounterGlyph>("__InfluenceBadge");
            var destroy = host.GetNodeOrNull<CounterGlyph>("__DestroyBadge");
            var time = host.GetNodeOrNull<CounterGlyph>("__TimeMarkBadge");
            RestoreOrder(uid, power);
            RestoreOrder(uid, destroy);
            RestoreOrder(uid, time);
            host.RelayoutBadges();
            Observe(uid, power, Vector2.Zero, Vector2.One);
            Observe(uid, destroy, Vector2.Zero, Vector2.One);
            Observe(uid, time, Vector2.Zero, Vector2.One);
        }

        internal void Core(string uid, Control host)
        {
            _hosts[uid] = host;
            Observe(uid, host.GetNodeOrNull<CounterGlyph>("CoreRest"), Vector2.Zero, Vector2.One);
        }

        private void Observe(string uid, CounterGlyph glyph, Vector2 offset, Vector2 scale)
        {
            if (glyph?.Key == null || (!glyph.Visible && glyph.GetParent() is not BattleCounters)) return;
            var id = new Id(uid, glyph.Key, glyph.Side);
            _next[id] = new Pose(glyph.Count, offset + glyph.Position * scale, glyph.Size, scale,
                glyph.Diameter, glyph, glyph.IsVisibleInTree(), glyph.Order, glyph.SweepPhase);
        }

        internal void End()
        {
            // 先归还上一帧的卡面，避免 UI 行复用后把新种类一起隐藏。
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                var f = _active[i];
                if (!_hosts.TryGetValue(f.Id.Owner, out var host) || host != f.Host ||
                    (f.Real != null && (!_next.TryGetValue(f.Id, out var p) || p.Glyph != f.Real ||
                     p.Count != f.Copy.Count || p.Position != f.Origin)) ||
                    (f.Real == null && _next.ContainsKey(f.Id))) Finish(i);
            }
            for (int i = _reveals.Count - 1; i >= 0; i--)
                if (!_next.TryGetValue(_reveals[i].Id, out var pending) || pending.Glyph != _reveals[i].Glyph)
                    CancelReveal(i);
            if (_ready)
            {
                foreach (var (id, pose) in _next)
                {
                    if (!_last.TryGetValue(id, out var old))
                    {
                        if (pose.Glyph.GetParent() is BattleCounters rows && rows.HasOverflow &&
                            rows.IsVisibleInTree() && !Mathf.IsEqualApprox(rows.Scroll, rows.RevealTarget(pose.Glyph)))
                        {
                            pose.Glyph.Modulate = Colors.Transparent;
                            _reveals.Add(new Reveal { Id = id, Rows = rows, Glyph = pose.Glyph,
                                From = rows.Scroll, Target = rows.RevealTarget(pose.Glyph), InputRevision = rows.InputRevision });
                        }
                        else if (pose.Shown) Start(id, pose, Kind.Enter);
                    }
                    else if (pose.Shown && pose.Count != old.Count && pose.Glyph.Modulate.A > 0)
                        Start(id, pose, Kind.Pulse);
                }
                foreach (var (id, old) in _last)
                    if (old.Shown && !_next.ContainsKey(id) && _hosts.ContainsKey(id.Owner))
                        Start(id, old, Kind.Leave);
            }
            (_last, _next) = (_next, _last);
            _next.Clear();
            _ready = true;
        }

        private void Start(Id id, Pose pose, Kind kind)
        {
            var host = _hosts[id.Owner];
            if (!host.IsVisibleInTree()) return;
            // 临时币直接跟随宿主，可跳出滚动裁剪框；不参加布局和命中。
            var copy = new CounterGlyph { Size = pose.Size, ZIndex = 3 };
            host.AddChild(copy);
            copy.Bind(id.Key, pose.Count, pose.Diameter, pose.Size.X, id.Side);
            copy.SetLift(0, pose.Phase);
            var f = new Flight { Id = id, Kind = kind, Host = host, Copy = copy,
                Real = kind == Kind.Leave ? null : pose.Glyph, Origin = pose.Position, Scale = pose.Scale };
            if (f.Real != null) f.Real.Modulate = Colors.Transparent;
            _active.Add(f);
            Draw(f, 0);
        }

        private void Finish(int index)
        {
            var f = _active[index];
            if (GodotObject.IsInstanceValid(f.Real)) f.Real.Modulate = Colors.White;
            if (GodotObject.IsInstanceValid(f.Copy)) { f.Copy.Hide(); f.Copy.QueueFree(); }
            _active.RemoveAt(index);
        }

        private void CancelReveal(int i)
        {
            var glyph = _reveals[i].Glyph;
            if (GodotObject.IsInstanceValid(glyph)) glyph.Modulate = Colors.White;
            _reveals.RemoveAt(i);
        }

        private void AdvanceReveals(float delta)
        {
            for (int i = 0; i < _reveals.Count; i++)
            {
                var r = _reveals[i];
                if (!GodotObject.IsInstanceValid(r.Rows) || !r.Rows.IsVisibleInTree() ||
                    !GodotObject.IsInstanceValid(r.Glyph) || r.InputRevision != r.Rows.InputRevision)
                {
                    CancelReveal(i--);
                    continue;
                }
                // 同一卡上的多行依次揭示。手动翻页或拖动立即接管。
                bool waiting = false;
                for (int j = 0; j < i; j++)
                    if (_reveals[j].Rows == r.Rows && _reveals[j].Target != r.Target) { waiting = true; break; }
                if (r.Age == 0)
                {
                    foreach (var f in _active)
                        if (f.Kind == Kind.Enter && f.Id.Owner == r.Id.Owner &&
                            !Mathf.IsEqualApprox(r.Target, r.Rows.Scroll)) { waiting = true; break; }
                    r.From = r.Rows.Scroll;
                }
                if (waiting) continue;
                r.Age += delta;
                r.Rows.SlideTo(Mathf.Lerp(r.From, r.Target, Mathf.SmoothStep(0, .24f, r.Age)));
                if (r.Age < .24f) continue;
                CancelReveal(i--);
                // 刷新整行的可见状态，离场动画不应从刚滚出视口的旧位置冒出来。
                for (int j = 0; j < r.Rows.GetChildCount(); j++)
                {
                    var glyph = r.Rows.GetChild<CounterGlyph>(j);
                    var id = new Id(r.Id.Owner, glyph.Key, glyph.Side);
                    if (_last.TryGetValue(id, out var old))
                        _last[id] = old with { Position = r.Rows.Position + glyph.Position * r.Rows.Scale,
                            Shown = glyph.IsVisibleInTree() };
                }
                if (_last.TryGetValue(r.Id, out var p) && p.Shown) Start(r.Id, p, Kind.Enter);
            }
        }

        internal void Advance(float delta)
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                var f = _active[i];
                f.Age += delta;
                float duration = f.Kind == Kind.Enter ? .42f : f.Kind == Kind.Leave ? .30f : .18f;
                if (f.Age >= duration || !GodotObject.IsInstanceValid(f.Copy) || !f.Copy.IsVisibleInTree() ||
                    f.Host is CardUI { VisualFaceUp: false } or CouncilCardUI { IsFaceUp: false } or AreaCardUI { IsFaceUp: false } ||
                    (f.Real != null && (!GodotObject.IsInstanceValid(f.Real) || !f.Real.IsVisibleInTree())))
                {
                    Finish(i);
                    continue;
                }
                Draw(f, f.Age / duration);
            }
            if (_reveals.Count != 0) AdvanceReveals(delta);
        }

        private static void Draw(Flight f, float t)
        {
            float lift, scale, alpha, angle;
            if (f.Kind == Kind.Enter)
            {
                float u = t < .72f ? t / .72f : (t - .72f) / .28f;
                lift = 4 * u * (1-u) * (t < .72f ? 1 : .18f);
                scale = .65f + .35f * Mathf.SmoothStep(0, .32f, t) + .15f * lift;
                alpha = Mathf.SmoothStep(0, .22f, t);
                angle = -.25f * (1-t) + .24f * lift;
            }
            else if (f.Kind == Kind.Leave)
            {
                lift = t * (2-t);
                alpha = 1 - Mathf.SmoothStep(.18f, 1, t);
                scale = .4f + .6f * alpha;
                angle = .38f * t;
            }
            else
            {
                float wave = Mathf.Sin(Mathf.Pi * t);
                lift = .16f * wave;
                scale = 1 + .13f * wave;
                alpha = 1;
                angle = 0;
            }
            var coin = f.Copy;
            coin.Position = f.Origin + coin.PivotOffset * (f.Scale - Vector2.One) - new Vector2(0, 15 * lift * f.Scale.Y);
            coin.Scale = f.Scale * scale;
            coin.Rotation = angle;
            coin.Modulate = new Color(1, 1, 1, alpha);
            coin.SetLift(lift);
        }
    }
}
