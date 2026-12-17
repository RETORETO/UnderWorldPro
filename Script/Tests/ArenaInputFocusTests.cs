using System;
using Godot;
using Script.Manager;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-10-27 用户报障】「打开 PM 命令输入框时 F1/F2 失效、空格失效；焦点不在输入框时需要这些都能正常生效」。
    ///
    /// 根因（与修复前的真机表现一致）：
    ///   `ToggleCommandInput()` 打开命令框时会 `GrabFocus()`，而战场上的卡牌、堆叠面板、争夺区槽位
    ///   **都不是 focusable 的 `Control`**，点它们不会让焦点转移 ⇒ `GetViewport().GuiGetFocusOwner()`
    ///   永远停在那个 `TextEdit` ⇒ `_UnhandledKeyInput` 里"正在文本框输入就不拦截"的守卫
    ///   把空格 / F1 / F2 全部放掉。玩家看到的就是"命令框一开，视角切不动、也让不过"。
    ///
    /// 修复：左键按在命令框**之外**时主动 `ReleaseFocus()`（见 `ArenaOl.ReleaseCommandInputFocusOnClickOutside`），
    /// 只摘焦点、不吞事件。    ///
    /// 本套件钉住三条不变式：
    ///   ① 命令框有焦点 + 点框外 ⇒ 焦点被摘掉（键盘快捷键恢复）；
    ///   ② 命令框有焦点 + 点框内 ⇒ 焦点保留（继续编辑，不能一碰就掉）；
    ///   ③ 源码契约：`_UnhandledKeyInput` 的守卫仍只对 LineEdit/TextEdit 让行，三个键位仍在。
    /// </summary>
    public class ArenaInputFocusTests : TestRunner
    {
        private const string ArenaScenePath = "res://Scenes/Net/ArenaOl.tscn";

        public void TestTouch_双击仅补标同一目标的连续轻触()
        {
            var taps = new ArenaOl.TouchDoubleTap();
            bool Tap(ulong time, string uid, float x = 100, int device = (int)InputEvent.DeviceIdEmulation,
                bool drag = false, bool native = false)
            {
                using var mb = new InputEventMouseButton
                {
                    ButtonIndex = MouseButton.Left, Device = device, GlobalPosition = new Vector2(x, 100),
                    Pressed = true, DoubleClick = native
                };
                taps.Update(mb, time, uid);
                bool result = mb.DoubleClick;
                if (drag)
                {
                    using var move = new InputEventMouseMotion { Device = device, GlobalPosition = new Vector2(x + 80, 100) };
                    taps.Update(move, time + 20);
                }
                mb.Pressed = false;
                mb.DoubleClick = false;
                taps.Update(mb, time + 40);
                return result;
            }

            Assert.IsTrue(!Tap(0, "A") && Tap(240, "A", 110) && !Tap(340, "A"), "轻微偏移可双击，三连点只触发一次");
            Assert.IsTrue(!Tap(450, "B") && !Tap(950, "B") && !Tap(1100, "B", 180), "换卡、超时、距离过远不触发");
            Assert.IsTrue(!Tap(1700, "A", drag: true) && !Tap(1900, "A"), "拖出再返回不算轻触");
            Assert.IsTrue(!Tap(2000, "A", device: 0) && Tap(2100, "A", device: 0, native: true), "保留鼠标原生判定");
        }

        /// <summary>
        /// 实例化一个真战场并挂进场景树（触发 `_Ready` ⇒ 绑定 `CommandInput` 等节点）。
        ///
        /// 【为什么挂 `GameManager` 而不是 `tree.Root`】套件在 `TestsRunner._Ready` 里同步执行，
        /// 此刻 `tree.Root` 正在 "Parent node is busy setting up children"，`AddChild` 会
        /// **只报 ERROR 不抛异常**地失败 ⇒ `_Ready` 不跑 ⇒ `_commandInput` 为 null 的假通过。
        /// </summary>
        private static ArenaOl MakeArena(out Node host)
        {
            var scene = GD.Load<PackedScene>(ArenaScenePath);
            Assert.IsNotNull(scene, "ArenaOl.tscn 应可加载");
            var arena = scene.Instantiate<ArenaOl>();
            Assert.IsNotNull(arena, "ArenaOl 应可实例化");

            host = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                ? (Node)GameManager.Instance
                : (Engine.GetMainLoop() as SceneTree)?.Root;
            Assert.IsNotNull(host, "应有可用的挂载宿主");
            host.AddChild(arena);
            return arena;
        }

        private static void FreeArena(Node host, ArenaOl arena)
        {
            if (arena == null || !GodotObject.IsInstanceValid(arena)) return;
            if (host != null && GodotObject.IsInstanceValid(host) && arena.GetParent() == host)
                host.RemoveChild(arena);
            arena.QueueFree();
        }

        /// <summary>取命令框并让它持有焦点（模拟"玩家按 ` 打开命令框"后的状态）。</summary>
        private static TextEdit FocusCommandInput(ArenaOl arena)
        {
            var input = arena.GetNodeOrNull<TextEdit>("CommandInput");
            Assert.IsNotNull(input, "战场应存在 CommandInput 节点（tscn 里 z_index=900 的那个 TextEdit）");
            input.Visible = true;          // 与 ToggleCommandInput 打开后的可见性一致
            input.GrabFocus();
            Assert.IsTrue(input.HasFocus(), "GrabFocus 后命令框应持有焦点（headless 下也应成立）");
            return input;
        }

        private static InputEventMouseButton LeftPress(Vector2 globalPos)
            => new() { ButtonIndex = MouseButton.Left, Pressed = true, GlobalPosition = globalPos };

        // ==================== 用例 ====================

        /// <summary>① 点框外 ⇒ 摘焦点（这就是"空格/F1/F2 失效"的修复点）。</summary>
        public void TestFocus_点击命令框外后失焦()
        {
            var arena = MakeArena(out var host);
            try
            {
                var input = FocusCommandInput(arena);
                var rect = input.GetGlobalRect();
                // 右下方向远处：既不在框内，也避开场上任何卡（防止顺带触发别的分支）
                var outside = new Vector2(rect.End.X + 600f, rect.End.Y + 600f);

                arena._Input(LeftPress(outside));

                Assert.IsFalse(input.HasFocus(),
                    "点击命令框外后必须失焦，否则 _UnhandledKeyInput 会一直把空格/F1/F2 当成「正在输入」放掉");
                Assert.IsFalse(arena.GetViewport()?.GuiGetFocusOwner() == input,
                    "全局焦点也不能还留在命令框上");
            }
            finally
            {
                FreeArena(host, arena);
            }
        }

        /// <summary>② 点框内 ⇒ 保留焦点（不能"一碰框外内容就掉"反过来误伤编辑）。</summary>
        public void TestFocus_点击命令框内保持焦点()
        {
            var arena = MakeArena(out var host);
            try
            {
                var input = FocusCommandInput(arena);
                var rect = input.GetGlobalRect();
                Assert.IsTrue(rect.Size.X > 1f && rect.Size.Y > 1f, $"命令框应有实际尺寸（实际 {rect.Size}）");

                arena._Input(LeftPress(rect.Position + rect.Size / 2f));

                Assert.IsTrue(input.HasFocus(), "点击命令框内部应保留焦点，继续编辑");
            }
            finally
            {
                FreeArena(host, arena);
            }
        }

        /// <summary>
        /// ③ 源码契约：`_UnhandledKeyInput` 必须
        ///   · 仍对 `LineEdit` / `TextEdit` 让行（否则在命令框里打空格会让过）；
        ///   · 仍处理 `Space` / `F1` / `F2`；
        ///   · 且在 `_Input` 里先做"点框外摘焦点"。
        /// 为什么用源码契约：这三个键位要真按下去得靠真实输入队列，headless 无法合成
        /// `_UnhandledKeyInput` 的完整投递链；锚住代码入口能防止有人把守卫/键位改回去。
        /// </summary>
        public void TestFocus_键盘守卫源码契约()
        {
            string src = ReadArenaSource();

            Assert.IsTrue(src.Contains("public override void _UnhandledKeyInput", StringComparison.Ordinal),
                "ArenaOl 应实现 _UnhandledKeyInput（空格/F1/F2 的唯一入口）");
            Assert.IsTrue(src.Contains("focus is LineEdit || focus is TextEdit", StringComparison.Ordinal),
                "守卫必须仍只对文本框让行");
            Assert.IsTrue(src.Contains("case Key.Space:", StringComparison.Ordinal), "空格让过仍未丢");
            Assert.IsTrue(src.Contains("case Key.F1:", StringComparison.Ordinal), "F1 切视角仍未丢");
            Assert.IsTrue(src.Contains("case Key.F2:", StringComparison.Ordinal), "F2 切视角仍未丢");

            Assert.IsTrue(src.Contains("ReleaseCommandInputFocusOnClickOutside", StringComparison.Ordinal),
                "必须有「点框外摘焦点」的入口（本套件 ①② 的修复点）");
            Assert.IsTrue(src.Contains("_commandInput.ReleaseFocus()", StringComparison.Ordinal),
                "摘焦点必须真的调用 ReleaseFocus");

            // 顺序契约：`_Input` 里"摘焦点"必须出现在"`~` 开关键"之前，否则打开的那一次点击无意义。
            // 注意不能用 `IndexOf("ToggleCommandInput();")` —— `OnCommandInputGuiInput` 里也有一处同名调用，
            // 那个位置在 `_Input` 之前，会让断言误判（这就是本条用例第一次跑挂的原因）。
            // 这里改用 `_Input` 独有按键分支的签名定位（`OnCommandInputGuiInput` 里没有 `@event is … && key.Echo` 前缀）。
            int iRelease = src.IndexOf("ReleaseCommandInputFocusOnClickOutside(focusMb.GlobalPosition)", StringComparison.Ordinal);
            int iToggleInInput = src.IndexOf("@event is InputEventKey key && key.Pressed && !key.Echo && IsCommandToggleKey", StringComparison.Ordinal);
            Assert.IsTrue(iRelease > 0, "`_Input` 应在左键按下时调用摘焦点");
            Assert.IsTrue(iToggleInInput > 0, "`_Input` 应保留 `~` 开关键");
            Assert.IsTrue(iRelease < iToggleInInput, "摘焦点必须排在开关键之前（同一次点击内先摘焦点）");
        }

        /// <summary>读 `ArenaOl.cs` 源码（用于源码契约断言）。</summary>
        private static string ReadArenaSource()
        {
            using var f = Godot.FileAccess.Open("res://Script/UI/ArenaOl.cs", Godot.FileAccess.ModeFlags.Read);
            Assert.IsTrue(f != null, "应能读到 ArenaOl.cs（export 的 include_filter 需含 Script/**/*.cs）");
            return f.GetAsText();
        }
    }
}
