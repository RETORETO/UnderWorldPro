using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;

namespace Script.UI
{
    /// <summary>弹窗立即获得或释放输入。退场以独立的窗口画面播放。</summary>
    internal sealed partial class PopupTransition : Node
    {
        internal const double Duration = 0.35;
        private const string TransitionName = "PopupTransition";
        private static readonly ConditionalWeakTable<Control, Tween> PanelTweens = new();

        private readonly List<(CanvasItem Item, Color Color)> _openingItems = new();
        private Window _window;
        private Tween _opening;
        private TextureRect _outgoing;
        private bool _explicitClose;
        private ulong _openedFrame;

        internal static void Track(Window window, bool animateInHeadlessTest = false)
        {
            if ((!animateInHeadlessTest && DisplayServer.GetName() == "headless") || Find(window) != null) return;
            var transition = new PopupTransition { Name = TransitionName, _window = window };
            window.AddChild(transition, @internal: InternalMode.Back);
            window.TransparentBg = true;
            window.AboutToPopup += transition.BeginOpening;
            window.VisibilityChanged += transition.OnVisibilityChanged;
        }

        internal static void Close(Window window, bool free = false, bool animate = true)
        {
            if (!GodotObject.IsInstanceValid(window) || window.IsQueuedForDeletion()) return;
            var transition = Find(window);
            if (transition != null && window.Visible)
            {
                transition._explicitClose = true;
                if (animate) transition.CreateOutgoing();
            }
            window.Hide();
            if (free) window.QueueFree();
        }

        internal static void ShowPanel(Control panel)
        {
            StopPanelTween(panel);
            panel.MouseBehaviorRecursive = Control.MouseBehaviorRecursiveEnum.Inherited;
            panel.FocusBehaviorRecursive = Control.FocusBehaviorRecursiveEnum.Inherited;
            if (!panel.Visible) panel.Modulate = new Color(Colors.White, 0);
            panel.Show();
            FadePanel(panel, 1);
        }

        internal static void ClosePanel(Control panel, bool free = false)
        {
            StopPanelTween(panel);
            panel.MouseBehaviorRecursive = Control.MouseBehaviorRecursiveEnum.Disabled;
            panel.FocusBehaviorRecursive = Control.FocusBehaviorRecursiveEnum.Disabled;
            var tween = FadePanel(panel, 0);
            if (tween == null)
            {
                panel.Hide();
                if (free) panel.QueueFree();
                return;
            }
            tween.TweenCallback(Callable.From(() =>
            {
                panel.Hide();
                if (free) panel.QueueFree();
            }));
        }

        private static Tween FadePanel(Control panel, float opacity)
        {
            if (DisplayServer.GetName() == "headless")
            {
                panel.Modulate = new Color(Colors.White, opacity);
                return null;
            }
            var tween = panel.CreateTween().SetTrans(Tween.TransitionType.Sine);
            PanelTweens.Add(panel, tween);
            tween.TweenProperty(panel, "modulate:a", opacity, Duration);
            tween.Finished += () => PanelTweens.Remove(panel);
            return tween;
        }

        private static void StopPanelTween(Control panel)
        {
            if (!PanelTweens.TryGetValue(panel, out var tween)) return;
            tween.Kill();
            PanelTweens.Remove(panel);
        }

        private static PopupTransition Find(Window window) => window.GetNodeOrNull<PopupTransition>(TransitionName);

        private void OnVisibilityChanged()
        {
            if (!_window.Visible)
            {
                if (!_explicitClose) CreateOutgoing();
                _explicitClose = false;
                FinishOpening();
                return;
            }
            BeginOpening();
        }

        private void BeginOpening()
        {
            ulong frame = Engine.GetProcessFrames();
            if (_opening != null && _openedFrame == frame) return;
            _openedFrame = frame;
            if (IsInstanceValid(_outgoing)) _outgoing.Hide();
            FinishOpening();
            CollectCanvasItems(_window);
            ApplyOpacity(0);
            _opening = CreateTween().SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
            _opening.TweenMethod(Callable.From<float>(ApplyOpacity), 0f, 1f, Duration);
            _opening.Finished += FinishOpening;
        }

        private void CollectCanvasItems(Node parent)
        {
            foreach (var child in parent.GetChildren(includeInternal: true))
            {
                if (child is CanvasItem item) _openingItems.Add((item, item.Modulate));
                else if (child is not Viewport) CollectCanvasItems(child);
            }
        }

        private void ApplyOpacity(float opacity)
        {
            foreach (var (item, color) in _openingItems)
                if (IsInstanceValid(item)) item.Modulate = new Color(color, color.A * opacity);
        }

        private void FinishOpening()
        {
            _opening?.Kill();
            _opening = null;
            ApplyOpacity(1);
            _openingItems.Clear();
        }

        private void CreateOutgoing()
        {
            // Web 下拉菜单自行关闭后，视口纹理已失效。显式 Close 仍在 Hide 前取图。
            if (OS.HasFeature("web") && IsInstanceValid(_window) && !_window.Visible) return;
            if (DisplayServer.GetName() == "headless" || Engine.GetProcessFrames() <= _openedFrame ||
                !IsInsideTree() || !IsInstanceValid(_window)) return;
            if (_window.ForceNative || _window.GetParent()?.GetViewport() is not Viewport embedder ||
                !embedder.GuiEmbedSubwindows) return;
            var host = GetTree().CurrentScene;
            if (host == null || !host.IsInsideTree() || host.IsQueuedForDeletion()) return;

            // Read once, before hiding when possible. The texture must survive closing or reopening the source window.
            using var image = _window.GetTexture()?.GetImage();
            if (image == null || image.IsEmpty()) return;
            if (IsInstanceValid(_outgoing)) _outgoing.QueueFree();
            var ghost = new TextureRect
            {
                Name = "PopupFadeOut",
                Texture = ImageTexture.CreateFromImage(image),
                MouseFilter = Control.MouseFilterEnum.Ignore,
                FocusMode = Control.FocusModeEnum.None,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                ZIndex = Layers.PopupFade,
                ZAsRelative = false,
            };
            _outgoing = ghost;
            host.AddChild(ghost);
            if (host is CanvasItem canvas)
                ghost.GlobalPosition = canvas.GetCanvasTransform().AffineInverse() * (Vector2)_window.Position;
            else
                ghost.Position = _window.Position;
            ghost.Size = _window.Size;
            var tween = ghost.CreateTween().SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.In);
            tween.TweenProperty(ghost, "modulate:a", 0f, Duration);
            tween.TweenCallback(Callable.From(ghost.QueueFree));
        }

        public override void _ExitTree()
        {
            _window.AboutToPopup -= BeginOpening;
            _window.VisibilityChanged -= OnVisibilityChanged;
        }
    }
}
