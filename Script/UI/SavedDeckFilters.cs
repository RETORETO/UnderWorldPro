using System;
using System.Collections.Generic;
using Godot;
using Script.Enums;
using Script.IO;

namespace Script.UI
{
    /// <summary>编辑器清单和房间选组共用的来源、颜色筛选。</summary>
    public sealed class SavedDeckFilters
    {
        public static readonly string[] ColorNames = { "不限", "棕", "黄", "白", "绿", "灰", "紫", "蓝", "黑", "红" };

        public HBoxContainer Bar { get; }
        public OptionButton Source { get; }
        public OptionButton Color { get; }

        public SavedDeckFilters(Action changed)
        {
            Bar = new HBoxContainer { Name = "DeckLoadFilterBar" };
            Bar.AddThemeConstantOverride("separation", 8);
            Source = AddFilter("来源", "按来源筛选卡组", 84);
            Source.AddItem("不限", int.MaxValue);
            Source.AddItem("云端", (int)DeckCatalog.DeckSource.Cloud);
            Source.AddItem("本地", (int)DeckCatalog.DeckSource.Local);
            Source.AddItem("内置", (int)DeckCatalog.DeckSource.Builtin);
            Source.Select(0);

            Color = AddFilter("颜色", "只显示含该颜色的卡组", 100);
            Color.AddItem(ColorNames[0]);
            for (int i = 1; i < ColorNames.Length; i++)
            {
                var icon = DeckFilterIcons.SizedIcon(DeckFilterIcons.ColorIcon((CardColor)(i - 1)));
                if (icon == null) Color.AddItem(ColorNames[i]);
                else Color.AddIconItem(icon, ColorNames[i]);
            }
            Color.Select(0);
            Source.ItemSelected += _ => changed();
            Color.ItemSelected += _ => changed();
        }

        private OptionButton AddFilter(string caption, string tooltip, int width)
        {
            var label = new Label { Text = caption, VerticalAlignment = VerticalAlignment.Center };
            label.AddThemeFontSizeOverride("font_size", 16);
            UITheme.ApplyBody(label);
            Bar.AddChild(label);
            var option = new OptionButton
            {
                FitToLongestItem = false,
                ClipText = true,
                CustomMinimumSize = new Vector2(width, 28),
                TooltipText = tooltip,
            };
            UITheme.ApplySelect(option);
            option.AddThemeFontSizeOverride("font_size", 16);
            Bar.AddChild(option);
            return option;
        }

        public bool MatchesSource(DeckCatalog.DeckSource source)
            => Source.Selected <= 0 || Source.GetSelectedId() == (int)source;

        public bool MatchesColor(string path)
            => Color.Selected <= 0 || (DeckCatalog.ColorMaskOf(path) & (1 << (Color.Selected - 1))) != 0;

        public void AttachAbove(OptionButton picker)
        {
            picker.FitToLongestItem = false;
            picker.ClipText = true;
            picker.GetParent().AddChild(Bar);
            Bar.Position = new Vector2(picker.Position.X, picker.Position.Y - 34);
            Bar.Size = new Vector2(picker.Size.X, 32);
            Bar.Visible = picker.Visible;
        }

        // 下拉项 ID 对应完整目录的索引。筛选不替玩家改选，当前卡组始终保留。
        public void FillPicker(OptionButton picker, IReadOnlyList<string> paths, int selected)
        {
            picker.Clear();
            for (int i = 0; i < paths.Count; i++)
            {
                bool matches = MatchesSource(DeckCatalog.SourceOf(paths[i])) && MatchesColor(paths[i]);
                if (!matches && i != selected) continue;
                string label = DeckCatalog.LabelOf(paths[i]);
                picker.AddItem(matches ? label : label + " · 当前卡组（筛选外）", i);
            }
            picker.Select(picker.GetItemIndex(selected));
        }

        public void SetLocked(bool locked)
        {
            Source.Disabled = locked;
            Color.Disabled = locked;
        }
    }
}
