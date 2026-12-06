using Godot;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-03·M0】卡牌翻面动画（正面 ↔ 背面）。
    ///
    /// 用户口径：可见区→可见区恒正面（已满足）；不可见区→不可见区恒背面（例：手牌派遣暗藏，在对手视角
    /// 必须**一路背面**）；可见 ↔ 不可见必须播翻面动画；**动画期间屏蔽该卡的悬浮 UI**。
    ///
    /// 与 `CardMoveAnim` 同族设计：
    ///  · **不引 Tween**（全仓 0 处 `CreateTween`，`CardMoveAnimTests` 有断言锁着）——
    ///    翻面挂 `CardUI._Process`，与位移**同一帧**推进，所以"边飞边翻"天然成立；
    ///  · 判定与曲线全是**纯函数**，可 headless 单测；
    ///  · 排除集**复用 `MoveAnimFlags`**，避免两套门禁漂移。
    ///
    /// ---- 为什么用 `Scale.X`（2026-11-04 复评）----
    /// 翻面的物理语义是"绕竖轴旋转"，`Scale.X` 缩到 0 再展开正是它在**正交投影**下的样子。
    /// 但只用宽度一个信号时，人眼读作"卡片被压扁"而不是"转过去"——第一版 0.18s + 纯 `Scale.X`
    /// 实测"效果不明显"，原因有三：
    ///   ① **太快**：0.18s 短于位移收敛时间，注意力还在移动上，翻完了都未必看见；
    ///   ② **缺光照**：不暗化就没有"正面转开、受光减少"的物理直觉，大脑不认这是翻转；
    ///   ③ **压缩产生脏线**：`Scale.X` 到 5.6px 时文字/角标挤成一坨竖线，反而破坏"侧棱"的错觉。
    ///
    /// 现在四个信号叠加（**全部是纯 2D 变换，不进 shader、不动渲染管线，Web 端等价**）：
    ///   · `SquashX` 宽度 = |cos θ| —— 旋转的投影；
    ///   · `Shade`   亮度 = 环境光 + |cos θ| —— **同时解决 ② 和 ③**：中点压到 35% 后，
    ///               脏线跟着暗下去融入背景，读作"侧棱对着你"；
    ///   · `BulgeY`  高度 = 1 + 12%·sin θ —— 透视补偿（近大远小 ⇒ 转起来看着略高一点）；
    ///   · `Lift`    上浮 = 8px·sin θ —— "把卡拿起来翻"的手感。
    ///
    /// **为什么不是真透视（梯形）**：绕**竖直**轴旋转时透视确实会让远端竖边更短（等腰梯形），
    /// 但那需要顶点级变形。`CardUI` 是复合节点树（卡图/边框/文字/角标各自独立绘制），
    /// 给根节点挂 shader 不会传播乘性变换，给每个子节点挂则会各自以自己的局部原点变形而**撕开**；
    /// 唯一正解是整卡渲染进 `SubViewport` 再贴到四边形上——成本与 Web 端风险都不成比例。
    /// 主流 2D 卡牌（含 Hearthstone）同样是"宽度 + 明暗"的伪 3D，观感足够。
    ///
    /// **代价**：`Scale` 与悬浮放大抢同一个属性（`UpdateHoverVisual` 每帧写 `Scale = (s,s)`）——
    /// 这正是"翻面期间必须屏蔽悬浮"的**技术原因**，不只是观感取舍。`Modulate` 同理（与取目标高亮抢）。
    /// </summary>
    public static class CardFlipAnim
    {
        /// <summary>
        /// 翻面总时长（单程）。
        /// 【2026-11-04】0.18 → 0.32：翻转的可读性下限约 0.25s；再短就会被"同时进行的位移"淹没。
        /// 位移通常 0.2~0.3s 收敛，0.32s 意味着**卡停下来之后还在翻**，这才是能看见的关键。
        /// </summary>
        public const float Duration = 0.32f;

        /// <summary>
        /// 最窄处保留的横向比例。取 0 会让卡片在若干帧内完全消失（矩阵退化、贴图采样闪烁）。
        /// 【2026-11-04】0.04 → 0.02：更薄才有"侧棱"感；脏线问题由 `Shade` 压暗解决，不靠保留宽度。
        /// </summary>
        public const float MinWidthScale = 0.02f;

        /// <summary>中点高度膨胀比例（透视补偿）。0.12 = 高出 12%，再多就会顶到相邻卡。</summary>
        public const float BulgeAmount = 0.12f;

        /// <summary>中点亮度下限（环境光）。0.35 = 最暗压到 35%，足以盖掉压缩产生的脏线。</summary>
        public const float ShadeFloor = 0.35f;

        /// <summary>中点最大上浮（像素）。数值小、只在 0.32s 内出现，不会顶到上层卡。</summary>
        public const float LiftPx = 8f;

        /// <summary>未钳制的 |cos(πt)|（`Shade` 需要真过零，不能用 clamp 过的那条）。</summary>
        private static float CosAbs(float t)
            => Mathf.Abs(Mathf.Cos(Mathf.Pi * Mathf.Clamp(t, 0f, 1f)));

        /// <summary>
        /// 横向压缩曲线：`t=0 → 1`（正面朝观者）、`t=0.5 → MinWidthScale`（侧棱）、`t=1 → 1`。
        /// 用 `|cos(πt)|` 是因为它在中点自然过零且两端导数为零 —— 起止都不突兀。
        /// </summary>
        public static float SquashX(float t)
            => Mathf.Clamp(CosAbs(t), MinWidthScale, 1f);

        /// <summary>
        /// 亮度系数（乘到 `Modulate`）：`t=0/1 → 1`（受光满）、`t=0.5 → ShadeFloor`（侧棱最暗）。
        /// 与 `SquashX` 同形（都基于 |cos|）—— 物理上就是一回事：正面转开多少，受光就少多少。
        /// </summary>
        public static float Shade(float t)
            => ShadeFloor + (1f - ShadeFloor) * CosAbs(t);

        /// <summary>
        /// 纵向膨胀：`1` → `1 + BulgeAmount` → `1`，用 `sin(πt)`（与宽度不同形，
        /// 所以"变窄"和"变高"错开，叠起来才有立体感）。
        /// </summary>
        public static float BulgeY(float t)
            => 1f + BulgeAmount * Mathf.Sin(Mathf.Pi * Mathf.Clamp(t, 0f, 1f));

        /// <summary>上浮像素（**正值**，由调用方取负加到 `GlobalPosition`）：`0 → LiftPx → 0`。</summary>
        public static float Lift(float t)
            => LiftPx * Mathf.Sin(Mathf.Pi * Mathf.Clamp(t, 0f, 1f));

        /// <summary>是否值得播翻面（纯判定，不含节点状态）。</summary>
        /// <param name="fromFaceUp">换面**之前**这一面朝上（来自快照前的姿态，见 `CardPose.FaceUp`）。</param>
        /// <param name="toFaceUp">换面**之后**这一面朝上（来自新快照投影出的权威朝向）。</param>
        /// <param name="f">与位移共用的排除集。</param>
        public static bool ShouldFlip(bool fromFaceUp, bool toFaceUp, in MoveAnimFlags f)
        {
            if (fromFaceUp == toFaceUp) return false;   // 背→背 / 正→正：保持原面，绝不闪一下
            if (!f.VisibleInTree) return false;         // 折叠成角标的成员：看不见
            if (f.ProcessDisabled) return false;        // `_Process` 不跑 ⇒ 翻了没人推进（牌库/堆叠）
            if (f.InStack || f.InBadgePeek) return false;
            if (f.InSubWindow) return false;            // 窗口内卡是另一套坐标与缩放（0.55x 镜像）
            if (f.IsDragging) return false;             // 拖拽跟手，不能被翻面抢
            if (f.Frozen) return false;                 // FreezeSmoothMove（窗口内临时卡）
            return true;
        }

        /// <summary>
        /// 【闪烁·2026-11-22】**按"翻面计数"的增量算出要播几次「翻面再翻面」**（纯函数）。
        ///
        /// 为什么不能复用 `ShouldFlip`：闪烁（`ActionVerb.Flicker`）是"潜伏 → 立刻现身"，
        /// 一次结算内翻**两次**面，**净朝向与翻面前完全相同** ⇒ `ShouldFlip(正, 正)` 恒为 false
        /// （那句判据本身是对的：普通换面绝不该在"没换面"时闪一下）。
        /// 于是表现层改看服务端 `CardInstance.FaceFlipCount` 的**增量**：
        ///  · 增量 0/1 ⇒ 0 次（1 次是普通换面，由 `ApplyAll` 的 `ShouldFlip` 负责）；
        ///  · 增量 2 ⇒ 1 次闪烁（正面→背面→正面，两段都播）；
        ///  · 增量 3 ⇒ 1 次闪烁 + 1 次真换面（余数交给普通翻面，这里只取整对数）；
        ///  · 增量 4 ⇒ 2 次闪烁（两个独立的闪烁结算落进同一份快照）；
        ///  · 增量 > `MaxFlickerPlays`×2 ⇒ 判为重连/重建（不是真的一瞬间闪了那么多次），不播。
        /// 用户口径：「不能因为卡前后状态是一致的自动省略中间态动画」。
        /// </summary>
        public static int FlickerPlays(int prevFlipCount, int nextFlipCount)
        {
            int delta = nextFlipCount - prevFlipCount;
            if (delta < 2) return 0;
            int pairs = delta / 2;
            // 【重连/重建护栏】一次结算里能发生的闪烁就那么一两次；增量大到这个量级只能是
            // "上一份快照是很久以前的"（座位重绑、断线重连、测试强制重建）——
            // 按对数播会让那张卡连着翻十几秒。这种情况下宁可不播（状态本来就是对的）。
            return pairs > MaxFlickerPlays ? 0 : pairs;
        }

        /// <summary>
        /// 【闪烁·2026-11-22】同一份快照里最多认几次「翻面再翻面」。
        /// 超过即判为**重连/重建**（计数从旧值跳到新值），一律不播——见 `FlickerPlays`。
        /// </summary>
        public const int MaxFlickerPlays = 2;
    }
}
