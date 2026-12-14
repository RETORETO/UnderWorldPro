using Godot;

namespace Script.UI
{
    /// <summary>任务牌横竖版共用同一张印刷图。只旋转纹理，牌框与费用角标保持正向。</summary>
    internal static class TaskCardPresentation
    {
        private const string OrientationKey = "task_landscape";
        private const string OriginalStretchKey = "task_original_stretch";
        private const string OriginalExpandKey = "task_original_expand";
        private const string CostBadgeName = "TaskPlayCost";
        private static ShaderMaterial _clockwise;
        private static ShaderMaterial _counterClockwise;

        internal static void SetOrientation(TextureRect view, bool? landscape)
        {
            if (view == null) return;
            if (landscape.HasValue)
            {
                if (!view.HasMeta(OriginalStretchKey))
                {
                    view.SetMeta(OriginalStretchKey, (int)view.StretchMode);
                    view.SetMeta(OriginalExpandKey, (int)view.ExpandMode);
                }
                view.SetMeta(OrientationKey, landscape.Value);
                view.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
                view.StretchMode = TextureRect.StretchModeEnum.Scale;
            }
            else if (view.HasMeta(OrientationKey))
            {
                view.RemoveMeta(OrientationKey);
                view.StretchMode = (TextureRect.StretchModeEnum)view.GetMeta(OriginalStretchKey).AsInt32();
                view.ExpandMode = (TextureRect.ExpandModeEnum)view.GetMeta(OriginalExpandKey).AsInt32();
                view.RemoveMeta(OriginalStretchKey);
                view.RemoveMeta(OriginalExpandKey);
                view.Material = null;
            }
            ApplyRotation(view, view.Texture);
        }

        internal static void SetTexture(TextureRect view, Texture2D texture)
        {
            view.Texture = texture;
            ApplyRotation(view, texture);
        }

        internal static int QuarterTurn(Vector2 artSize, bool landscape)
        {
            if (artSize.X <= 0 || artSize.Y <= 0 || artSize.X == artSize.Y) return 0;
            if ((artSize.X > artSize.Y) == landscape) return 0;
            return landscape ? 1 : -1;
        }

        private static void ApplyRotation(TextureRect view, Texture2D texture)
        {
            if (!view.HasMeta(OrientationKey)) return;
            int rotation = texture == null ? 0 : QuarterTurn(texture.GetSize(), view.GetMeta(OrientationKey).AsBool());
            view.Material = rotation switch
            {
                1 => _clockwise ??= RotatedMaterial("vec2(UV.y, 1.0 - UV.x)"),
                -1 => _counterClockwise ??= RotatedMaterial("vec2(1.0 - UV.y, UV.x)"),
                _ => null,
            };
        }

        private static ShaderMaterial RotatedMaterial(string sampleUv) =>
            new()
            {
                Shader = new Shader
                {
                    Code = "shader_type canvas_item; varying vec4 tint; void vertex() { tint = COLOR; } "
                        + $"void fragment() {{ COLOR = tint * texture(TEXTURE, {sampleUv}); }}",
                },
            };

        private static StyleBoxFlat _costPlate;

        internal static void SetCost(Control view, string cost, Color? color = null)
        {
            if (view == null) return;
            var badge = view.GetNodeOrNull<Label>(CostBadgeName);
            if (string.IsNullOrEmpty(cost))
            {
                if (badge != null) badge.Hide();
                return;
            }
            if (badge == null)
            {
                badge = new Label
                {
                    Name = CostBadgeName,
                    Position = new Vector2(3, 3),
                    Size = new Vector2(25, 25),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    TooltipText = "打出费用",
                };
                if (!GodotObject.IsInstanceValid(_costPlate))
                {
                    _costPlate = new StyleBoxFlat { BgColor = UITheme.Background, BorderColor = UITheme.Gold };
                    _costPlate.SetBorderWidthAll(2);
                    _costPlate.SetCornerRadiusAll(12);
                }
                badge.AddThemeStyleboxOverride("normal", _costPlate);
                badge.AddThemeFontSizeOverride("font_size", 16);
                view.AddChild(badge);
            }
            badge.Text = cost;
            badge.AddThemeColorOverride("font_color", color ?? UITheme.Gold);
            badge.Show();
        }
    }
}
