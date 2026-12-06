using Godot;
using Script.UI;
using System.Collections.Generic;

namespace Script.Tests
{
    /// <summary>开发验收场景：加载真实战斗窗口，便于核对护卫、创伤与缩放显示。</summary>
    public partial class LcLayoutPreview : Node
    {
        public override void _Ready()
        {
            var window = ResourceLoader.Load<PackedScene>("res://Scenes/Net/OnlineStrengthWindow.tscn")
                .Instantiate<OnlineStrengthWindow>();
            AddChild(window);
            window.Configure(1, 3, "lc-layout-preview", 1, 2);
            window.SetGuardNeeds(new List<string> { "guard-preview" }, new List<int> { 1 });
            window.CloseRequested += () => GetTree().Quit();
            window.PopupCentered();
        }
    }
}
