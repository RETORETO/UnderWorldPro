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

        public VBoxContainer Bar { get; } = new() { Name = "DeckLoadFilterBar" };
        public LineEdit Search { get; } = new() { Name = "DeckSearch", PlaceholderText = "输入卡组名搜索", ClearButtonEnabled = true };
        public OptionButton Color { get; }
        public readonly Dictionary<DeckCatalog.DeckSource, Button> Sources = new();
        private readonly HBoxContainer _row = new();
        private Button _trigger;
        private PopupPanel _popup;
        private VBoxContainer _list;
        private ScrollContainer _scroll;
        private string _query = "";

        public SavedDeckFilters(Action changed)
        {
            Bar.AddThemeConstantOverride("separation", 8);
            UITheme.ApplyLineEdit(Search);
            Search.CustomMinimumSize = new Vector2(0,36);
            Bar.AddChild(Search);
            Search.TextChanged += text =>
            {
                _query = WebSafeText.ToLowerAscii(WebSafeText.TrimAscii(text));
                changed();
            };
            Bar.AddChild(_row);
            _row.AddThemeConstantOverride("separation", 8);
            void SourceButton(DeckCatalog.DeckSource source, string caption)
            {
                var button = new Button
                {
                    Text = caption, ToggleMode = true, ButtonPressed = source != DeckCatalog.DeckSource.Builtin,
                    SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(62,34)
                };
                UITheme.ApplyCompactButton(button);
                var style = new StyleBoxFlat { BgColor = new Godot.Color("624924"), BorderColor = UITheme.Gold };
                style.SetBorderWidthAll(2);
                style.SetCornerRadiusAll(6);
                button.AddThemeStyleboxOverride("pressed",style);
                button.AddThemeStyleboxOverride("hover_pressed",style);
                button.AddThemeColorOverride("font_pressed_color", UITheme.GoldBright);
                Sources.Add(source, button);
                _row.AddChild(button);
                button.Toggled += _ => changed();
            }
            SourceButton(DeckCatalog.DeckSource.Cloud, "云端");
            SourceButton(DeckCatalog.DeckSource.Local, "本地");
            SourceButton(DeckCatalog.DeckSource.Builtin, "内置");
            Color = AddFilter("颜色", "只显示含该颜色的卡组", 108);
            Color.AddItem(ColorNames[0]);
            for (int i = 1; i < ColorNames.Length; i++)
            {
                var icon = DeckFilterIcons.SizedIcon(DeckFilterIcons.ColorIcon((CardColor)(i - 1)));
                if (icon == null) Color.AddItem(ColorNames[i]);
                else Color.AddIconItem(icon, ColorNames[i]);
            }
            Color.Select(0);
            Color.ItemSelected += _ => changed();
        }

        private OptionButton AddFilter(string caption, string tooltip, int width)
        {
            var label = new Label { Text = caption, VerticalAlignment = VerticalAlignment.Center };
            label.AddThemeFontSizeOverride("font_size", 16);
            UITheme.ApplyBody(label);
            _row.AddChild(label);
            var option = new OptionButton
            {
                FitToLongestItem = false,
                ClipText = true,
                CustomMinimumSize = new Vector2(width, 28),
                TooltipText = tooltip,
            };
            UITheme.ApplySelect(option);
            option.AddThemeFontSizeOverride("font_size", 16);
            _row.AddChild(option);
            return option;
        }

        public bool MatchesSource(DeckCatalog.DeckSource source)
            => Sources.TryGetValue(source, out var button) && button.ButtonPressed;

        public bool Matches(string path)
            => (_query.Length == 0 || WebSafeText.ToLowerAscii(DeckCatalog.DisplayName(path)).Contains(_query))
                && (Color.Selected <= 0 || (DeckCatalog.ColorMaskOf(path) & (1 << (Color.Selected - 1))) != 0);

        // 保留原下拉的目录 ID 和选中信号，BOT 名称仍使用原生下拉。
        public void AttachPicker(OptionButton picker, bool visible = true)
        {
            _trigger = new Button
            {
                Name = "DeckPicker", Visible = visible, Position = picker.Position, Size = picker.Size,
                Alignment = HorizontalAlignment.Left, ClipText = true
            };
            UITheme.ApplySelect(_trigger);
            picker.GetParent().AddChild(_trigger);
            picker.Visible = false;
            _popup = new PopupPanel { Name = "DeckPickerPopup" };
            UITheme.ApplyPopup(_popup);
            _trigger.AddChild(_popup);
            var col = new VBoxContainer();
            col.AddThemeConstantOverride("separation",8);
            _popup.AddChild(col);
            col.AddChild(Bar);
            _scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            UITheme.ApplyScrollBar(_scroll.GetVScrollBar());
            col.AddChild(_scroll);
            _list = new VBoxContainer { Name = "DeckRows", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            _list.AddThemeConstantOverride("separation",5);
            _scroll.AddChild(_list);
            _trigger.Pressed += () =>
            {
                if (picker.Disabled) return;
                var rect = _trigger.GetGlobalRect();
                var view = _trigger.GetViewportRect().Size;
                int width = (int)Mathf.Min(560, view.X - 16);
                float below = view.Y - rect.End.Y - 12;
                float above = rect.Position.Y - 12;
                int height = (int)Mathf.Min(450,Mathf.Max(240,Mathf.Max(below,above)));
                int x = (int)Mathf.Clamp(rect.Position.X,8,view.X-width-8);
                int y = (int)(below >= height ? rect.End.Y+4 : Mathf.Max(8,rect.Position.Y-height-4));
                _popup.Popup(new Rect2I(x,y,width,height));
                Search.GrabFocus();
                Search.SelectAll();
            };
        }

        public void SetPickerVisible(bool visible)
        {
            _trigger.Visible = visible;
            if (!visible && _popup.Visible) _popup.Hide();
        }

        public void FillPicker(OptionButton picker, IReadOnlyList<string> paths, int selected)
        {
            picker.Clear();
            foreach (var child in _list.GetChildren())
            {
                _list.RemoveChild(child);
                child.QueueFree();
            }
            _scroll.ScrollVertical = 0;
            for (int i = 0; i < paths.Count; i++)
            {
                bool match = MatchesSource(DeckCatalog.SourceOf(paths[i])) && Matches(paths[i]);
                if (!match && i != selected) continue;
                string label = DeckCatalog.LabelOf(paths[i]);
                picker.AddItem(match ? label : label + " · 当前卡组（筛选外）", i);
                if (!match) continue;
                int id = i;
                var row = new Button { Text = label, ClipText = true, Alignment = HorizontalAlignment.Left,
                    CustomMinimumSize = new Vector2(0,36), TooltipText = label };
                UITheme.ApplyCompactButton(row);
                if (i == selected) row.AddThemeColorOverride("font_color",UITheme.Gold);
                row.Pressed += () =>
                {
                    if (picker.Disabled || !_trigger.Visible) return;
                    int index = picker.GetItemIndex(id);
                    if (index < 0) return;
                    _popup.Hide();
                    picker.Select(index);
                    picker.EmitSignal(OptionButton.SignalName.ItemSelected,(long)index);
                };
                _list.AddChild(row);
            }
            if (_list.GetChildCount() == 0)
            {
                var empty = new Label { Text = "没有匹配的卡组，请调整搜索词或筛选条件。" };
                UITheme.ApplyBody(empty);
                _list.AddChild(empty);
            }
            picker.Select(picker.GetItemIndex(selected));
            _trigger.Text = "▼  " + (selected >= 0 && selected < paths.Count ? DeckCatalog.LabelOf(paths[selected]) : "选择卡组");
        }

        public void SetLocked(bool locked, string tooltip = null)
        {
            _trigger.Disabled = locked;
            if (tooltip != null) _trigger.TooltipText = tooltip;
            if (locked && _popup.Visible) _popup.Hide();
        }
    }
}
