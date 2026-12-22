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
            const int width = 336, height = 360, gap = 24;
            const int left = (1920 - 4 * width - 3 * gap) / 2;
            int first = _page * PageSize;
            int count = Math.Min(PageSize, SoloChallenge.Rivals.Length - first);
            int top = count <= 4 ? 338 : 162;
            Title("单人挑战", 0, top - 128, 1920, 34);
            Title("击败对手，解锁该对手的下一难度。", 0, top - 70, 1920, 20);
            ActionButton(_content, "返回主菜单", left, 48, 152, QueueFree);

            for (int i = 0; i < count; i++)
            {
                var rival = SoloChallenge.Rivals[first + i];
                int x = left + (4 - Math.Min(4, count - i / 4 * 4)) * (width + gap) / 2 + i % 4 * (width + gap);
                int y = top + i / 4 * (height + gap);
                var frame = new Panel { Position = new(x, y), Size = new(width, height) };
                UITheme.ApplyPanel(frame, 0.94f);
                _content.AddChild(frame);
                var cover = new TextureRect
                {
                    Position = new(12, 12), Size = new(width - 24, 234),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    MouseFilter = MouseFilterEnum.Ignore
                };
                frame.AddChild(cover);
                BindIllustration(cover, rival.Art);
                Title(rival.Name, x, y + 254, width, 24);
                for (int level = 0; level < 3; level++)
                {
                    int tier = level;
                    bool cleared = tier < rival.Cleared;
                    var button = ActionButton(frame, SoloChallenge.Tiers[tier] + (cleared ? " · 胜" : ""),
                        12 + tier * 106, height - 58, 100, () => Selected?.Invoke(rival, tier));
                    button.Disabled = !rival.CanPlay(tier);
                    if (button.Disabled) button.TooltipText = $"先击败该 BOT 的{SoloChallenge.Tiers[tier - 1]}难度";
                    else if (!cleared) UITheme.ApplyPrimaryButton(button);
                    button.AddThemeFontSizeOverride("font_size", 17);
                }
            }

            int pages = (SoloChallenge.Rivals.Length + PageSize - 1) / PageSize;
            int footer = top + height + (count > 4 ? height + gap : 0) + 48;
            Title($"{_page + 1}   /   {pages}", 890, footer + 8, 140, 21);
            ActionButton(_content, "上一页", 762, footer, 128, () => { _page--; Refresh(); }).Disabled = _page == 0;
            ActionButton(_content, "下一页", 1030, footer, 128, () => { _page++; Refresh(); }).Disabled = _page + 1 >= pages;
        }

        // 在原卡坐标中取 4:3 插画，避开费用、组织徽章、侧边标记及副标题。
        private static void BindIllustration(TextureRect cover, string art)
        {
            CardArtStore.Request($"res://Cards/Image/PlayerCards/{art}.webp", texture =>
            {
                if (texture == null || !IsInstanceValid(cover)) return;
                var (region, sourceWidth) = art switch
                {
                    "JC/JC045_zhongbaijisi" => (new Rect2(57, 76, 272, 204), 400f),
                    "XQ/XQ031_molandazhujiao" => (new Rect2(66, 95, 308, 231), 454f),
                    "XG/XG001_yinyaotanqiuzhe" => (new Rect2(56, 72, 272, 204), 400f),
                    "BH/BH007_quanjishou" => (new Rect2(82, 72, 288, 216), 454f),
                    "XQ/XQ005_tianhuodejieliewa" => (new Rect2(65, 92, 308, 231), 449f),
                    "WM/WM095_wuyediantai" => (new Rect2(70, 92, 308, 231), 458f),
                    _ => (new Rect2(60, 76, 272, 204), 400f)
                };
                float scale = texture.GetWidth() / sourceWidth;
                cover.Texture = new AtlasTexture
                {
                    Atlas = texture,
                    Region = new Rect2(region.Position * scale, region.Size * scale),
                    FilterClip = true
                };
            });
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
            var button = new Button { Text = text, Position = new(x, y), Size = new(width, 46) };
            UITheme.ApplySecondaryButton(button, shellFeedback: true);
            button.Pressed += action;
            parent.AddChild(button);
            return button;
        }
    }
}
