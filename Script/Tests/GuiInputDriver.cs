using Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【GUI 输入注入驱动】把「人手的点击/拖拽/双击」变成可复用的真实输入事件原语。
    ///
    /// 与直接调 `AreaSlot._GuiInput` 或 `PickFromArena(uid)` 的本质区别：本类走 **`Viewport.PushInput`
    /// 完整输入管线**（`_Input` → GUI `_GuiInput` → `AcceptEvent`），因此能复现「点不到 / 事件被吞 /
    /// mouse_filter 拦截 / 命中栈错误」这类**只有真机手测才抓得到**的交互 bug。
    ///
    /// 【为什么 `in_local_coords: true` 是铁律】默认 false 会把坐标先当成"屏幕坐标"再乘 canvas 变换的逆，
    /// 战场有缩放时事件坐标会被放大成 (450,520)→(13500,8775)，命中判定自然全落空
    /// （这也是"测试点不到"与"真机点不到"容易互相掩盖的地方）。故所有原语一律强制 local coords。
    ///
    /// 【用法范式】每条用例遵循「先断命中探针 → 再注入事件断状态」的拆两半模式：
    ///  1. 用 `HoveredControl` / 命中探针确认"事件真的会打到目标控件"（排除坐标/布局问题）；
    ///  2. 再发事件、断言行为（排除输入分发/逻辑问题）。
    /// 两半拆开，避免"测试点不到"与"真机点不到"互相掩盖。
    /// </summary>
    public static class GuiInputDriver
    {
        /// <summary>
        /// 单击：Motion 移动到目标 → 按下 → 松开。`owner` 用于取 `Viewport`。
        /// </summary>
        public static void Click(Node owner, Vector2 pos, MouseButton btn = MouseButton.Left)
        {
            var vp = owner.GetViewport();
            vp.PushInput(new InputEventMouseMotion { Position = pos, GlobalPosition = pos }, true);
            vp.PushInput(new InputEventMouseButton
            {
                Position = pos, GlobalPosition = pos, ButtonIndex = btn, Pressed = true,
            }, true);
            vp.PushInput(new InputEventMouseButton
            {
                Position = pos, GlobalPosition = pos, ButtonIndex = btn, Pressed = false,
            }, true);
        }

        /// <summary>
        /// 双击：Motion 预热 hover → **单次**带 `DoubleClick = true` 的按下 → 松开。
        ///
        /// 【为什么不是"两次完整点击"（2026-11-03 实测修正）】真机双击＝两次物理点击，由 Godot 输入层
        /// 按间隔/距离自动置 `DoubleClick`。但 headless 下 `DisplayServer` 是 dummy，
        /// `GetGlobalMousePosition()` 恒 (0,0) ⇒ `Viewport.PushInput` 的**第二次**按下会按 (0,0) 重新命中，
        /// **根本到不了目标控件**（实测：目标卡只收到 Motion/Down1/Up1，Down2 丢失）。
        /// 故这里直接构造"已带双击标志的按下"，一次送达 —— 与真机进入双击分支时生产代码看到的事件**完全等价**
        /// （生产判定只看 `mb.DoubleClick`，不看点击次数）。
        /// </summary>
        public static void DoubleClick(Node owner, Vector2 pos, MouseButton btn = MouseButton.Left)
        {
            var vp = owner.GetViewport();
            vp.PushInput(new InputEventMouseMotion { Position = pos, GlobalPosition = pos }, true);
            vp.PushInput(new InputEventMouseButton
            {
                Position = pos, GlobalPosition = pos, ButtonIndex = btn, Pressed = true, DoubleClick = true,
            }, true);
            vp.PushInput(new InputEventMouseButton
            {
                Position = pos, GlobalPosition = pos, ButtonIndex = btn, Pressed = false, DoubleClick = true,
            }, true);
        }

        /// <summary>
        /// 拖拽：Motion 到起点 → 按下 → 连续 Motion 到终点 → 松开。
        /// 途中按 `steps` 分步插 Motion，让 `_GuiInput` 的拖拽判定（拖动阈值）有机会触发。
        /// </summary>
        public static void Drag(Node owner, Vector2 from, Vector2 to, int steps = 8, MouseButton btn = MouseButton.Left)
        {
            var vp = owner.GetViewport();
            vp.PushInput(new InputEventMouseMotion { Position = from, GlobalPosition = from }, true);
            vp.PushInput(new InputEventMouseButton
            {
                Position = from, GlobalPosition = from, ButtonIndex = btn, Pressed = true,
            }, true);
            for (int i = 1; i <= steps; i++)
            {
                var p = from.Lerp(to, (float)i / steps);
                vp.PushInput(new InputEventMouseMotion { Position = p, GlobalPosition = p }, true);
            }
            vp.PushInput(new InputEventMouseButton
            {
                Position = to, GlobalPosition = to, ButtonIndex = btn, Pressed = false,
            }, true);
        }

        /// <summary>
        /// 命中探针：返回当前视口 hover 到的控件（`GuiGetHoveredControl`）。
        /// 发一个 Motion 事件后再取，比裸取更贴近真机（真机的 hover 由最近一次 motion 决定）。
        /// </summary>
        public static Control HoveredControl(Node owner, Vector2 pos)
        {
            var vp = owner.GetViewport();
            vp.PushInput(new InputEventMouseMotion { Position = pos, GlobalPosition = pos }, true);
            return vp.GuiGetHoveredControl();
        }

        /// <summary>只发 Motion（不按不松），用于预热 hover 状态。</summary>
        public static void Move(Node owner, Vector2 pos)
        {
            var vp = owner.GetViewport();
            vp.PushInput(new InputEventMouseMotion { Position = pos, GlobalPosition = pos }, true);
        }
    }
}
