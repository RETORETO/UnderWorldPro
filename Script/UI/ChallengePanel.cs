using System;
using Godot;
using Script.IO;

namespace Script.UI
{
    internal partial class ChallengePanel : Control
    {
        private const int PageSize = 8;
        private int _page;
        private Control _content;
        internal event Action<SoloChallenge.Rival, int> Selected;

        public override void _Ready()
        {
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            ZIndex = 60;
            BackdropHelper.ApplyPageBackdrop(this, "res://Assets/Backdrops/scene_08.jpg", 0.7f);
            SoloChallenge.Changed += Refresh;
            Refresh();
        }

        public override void _ExitTree() => SoloChallenge.Changed -= Refresh;

        private void Refresh()
        {
            if (_content != null)
            {
                _content.Hide();
                _content.QueueFree();
            }
            _content = new Control { MouseFilter = MouseFilterEnum.Ignore };
            AddChild(_content);
            _content.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            Title("单人挑战", 0, 28, 1920, 38);
            Title("选择难度进入备战。击败对手后，解锁该对手的下一难度。", 0, 91, 1920, 21);
            ActionButton(_content, "返回主菜单", 118, 46, 180, QueueFree);

            int first = _page * PageSize;
            int count = Math.Min(PageSize, SoloChallenge.Rivals.Length - first);
            for (int i = 0; i < count; i++)
            {
                var rival = SoloChallenge.Rivals[first + i];
                int x = 118 + i % 4 * 426;
                int y = count <= 4 ? 212 : 151 + i / 4 * 402;
                int height = count <= 4 ? 620 : 380;
                var frame = new Panel { Position = new(x, y), Size = new(404, height) };
                UITheme.ApplyPanel(frame, 0.94f);
                _content.AddChild(frame);
                var cover = new TextureRect
                {
                    Position = new(12, 12), Size = new(380, height - 150),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    MouseFilter = MouseFilterEnum.Ignore
                };
                frame.AddChild(cover);
                CardArtStore.Bind(cover, $"res://Cards/Image/PlayerCards/{rival.Art}.webp");
                Title(rival.Name, x, y + height - 128, 404, 27);
                for (int level = 0; level < 3; level++)
                {
                    int tier = level;
                    bool cleared = tier < rival.Cleared;
                    var button = ActionButton(frame, SoloChallenge.Tiers[tier] + (cleared ? " · 胜" : ""),
                        13 + tier * 128, height - 74, 122, () => Selected?.Invoke(rival, tier));
                    button.Disabled = !rival.CanPlay(tier);
                    if (button.Disabled) button.TooltipText = $"先击败该 BOT 的{SoloChallenge.Tiers[tier - 1]}难度";
                    else if (!cleared) UITheme.ApplyPrimaryButton(button);
                    button.AddThemeFontSizeOverride("font_size", 19);
                }
            }

            int pages = (SoloChallenge.Rivals.Length + PageSize - 1) / PageSize;
            Title($"{_page + 1}   /   {pages}", 870, 974, 180, 23);
            ActionButton(_content, "上一页", 701, 963, 155, () => { _page--; Refresh(); }).Disabled = _page == 0;
            ActionButton(_content, "下一页", 1064, 963, 155, () => { _page++; Refresh(); }).Disabled = _page + 1 >= pages;
        }

        private void Title(string text, int x, int y, int width, int font)
        {
            var label = new Label { Text = text, Position = new(x, y), Size = new(width, 0),
                HorizontalAlignment = HorizontalAlignment.Center };
            UITheme.ApplyTitle(label, font);
            _content.AddChild(label);
        }

        private static Button ActionButton(Control parent, string text, int x, int y, int width, Action action)
        {
            var button = new Button { Text = text, Position = new(x, y), Size = new(width, 55) };
            UITheme.ApplySecondaryButton(button, shellFeedback: true);
            button.Pressed += action;
            parent.AddChild(button);
            return button;
        }
    }
}
