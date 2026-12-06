using Godot;

namespace Script.UI
{
    /// <summary>
    /// 【2026-11-04·M5】换区时的**尺寸过渡**（放大 / 缩小到目标区域的大小）。
    ///
    /// ---- 为什么需要它 ----
    /// 全工程的玩家卡只在 `PlaceCardInContainer` 里排版，那里把 `Scale` 一律复位成 1、
    /// `Size` 一律设成 140×196 ⇒ 手牌 / 争夺区 / 资产 / 分数 / 墓地的卡**尺寸完全相同**。
    /// 真正尺寸不同的只有"内部区域"的缩略牌：
    ///  · 牌库（`DeckZone` / `OnlineDeckZone`）= 100×140 卡背缩略牌（`ProcessMode=Disabled`、不带 uid）；
    ///  · 世界牌堆（`WorldDeckZone`）= 140×100 横置缩略牌。
    /// 于是"抽牌起飞"这一刻，新造出来的 140×196 真卡是从一个 100×140 的位子凭空以全尺寸出现的 ——
    /// 位置飞了，大小没飞。本类补的就是这一段。
    ///
    /// ---- 为什么是"一个标量"而不是"起点尺寸 + 终点尺寸" ----
    /// 100×140 与 140×196 的比例都是 5:7，世界牌堆那 140×100 只是同一张牌横置后的包围盒。
    /// 因此两边的差异可以完全用**一个等比系数** k = 旧宽 / 新宽 表达，缩放在 `PivotOffset`（卡心）上进行，
    /// 视觉中心不动 ⇒ 与既有的"左上角回跳 + `GlobalPosition` 插值"能直接叠加，不需要额外做中心对齐。
    /// （若将来出现**非等比**的跨区尺寸，再扩成 `Vector2`；现在扩会平白多一套对齐逻辑。）
    ///
    /// ---- 与翻面 / 悬停的关系 ----
    /// 三者都写 `Scale`，所以 `CardUI` 里收口成唯一出口 `ApplyVisualScale()`：
    /// 翻面给 (SquashX, BulgeY)、悬停给 (s, s)、本类给 k，最终相乘。**不要**在别处再写 `Scale`。
    /// </summary>
    public static class CardZoneScaleAnim
    {
        /// <summary>系数下限：再小就成"一粒灰"，看不出是从牌堆出来的。</summary>
        public const float MinRatio = 0.2f;

        /// <summary>系数上限：防止脏数据（旧尺寸为 0 / 误传大卡）把卡炸到满屏。</summary>
        public const float MaxRatio = 3f;

        /// <summary>小于该差异不播：缩略牌与真卡差 28%（≈0.71），排版抖动不该触发。</summary>
        public const float MinDelta = 0.04f;

        /// <summary>收敛阈值：指数插值永远到不了 1，低于该值直接落 1（否则每帧写 Scale 且永不停止）。</summary>
        public const float ArriveEpsilon = 0.004f;

        /// <summary>
        /// 旧视觉尺寸 → 等比系数（旧宽 / 新宽）。任一维无效（&lt;=1px，如未入树的节点）返回 1。
        /// 取宽度而非高度：两者同比，宽度更不易被横置旋转污染。
        /// </summary>
        public static float Ratio(Vector2 fromSize, Vector2 toSize)
        {
            if (fromSize.X <= 1f || toSize.X <= 1f) return 1f;
            return Mathf.Clamp(fromSize.X / toSize.X, MinRatio, MaxRatio);
        }

        /// <summary>直接给系数做钳制（起点系数可能来自外部，不能信）。</summary>
        public static float RatioOf(float fromScale)
        {
            if (fromScale <= 0f) return 1f;
            return Mathf.Clamp(fromScale, MinRatio, MaxRatio);
        }

        /// <summary>差异是否值得播。**不看位移距离** —— "原地换成另一个尺寸"同样要播。</summary>
        public static bool ShouldScale(float fromScale) => ShouldScale(fromScale, 1f);

        /// <summary>
        /// 【2026-11-20】同上，但显式给**终点**缩放：资产区的静止尺寸是 0.714 而不是 1，
        /// 判"要不要播"必须和终点比，否则 1.0 → 0.714 会被判成"没差异"直接瞬变。
        /// </summary>
        public static bool ShouldScale(float fromScale, float toScale)
            => Mathf.Abs(RatioOf(fromScale) - RatioOf(toScale)) >= MinDelta;

        /// <summary>
        /// 推进一帧：与位移动画**同一个**插值系数（`CardMoveAnim.StepFactor`），
        /// 保证"飞到到位的那一刻，大小也刚好到位"——两套速度不同步会读作"先落地再被拉大"。
        /// </summary>
        public static float Step(float current, double delta, float speed) => Step(current, delta, speed, 1f);

        /// <summary>同上，收敛到 <paramref name="target"/>（资产区＝0.714，其余＝1）。</summary>
        public static float Step(float current, double delta, float speed, float target)
        {
            float goal = RatioOf(target);
            float next = Mathf.Lerp(current, goal, CardMoveAnim.StepFactor(speed, delta));
            if (Mathf.Abs(next - goal) <= ArriveEpsilon) return goal;
            return next;
        }

        /// <summary>是否已到位（调用方据此停掉每帧推进）。</summary>
        public static bool Arrived(float current) => Arrived(current, 1f);

        /// <summary>同上，到位点是 <paramref name="target"/>。</summary>
        public static bool Arrived(float current, float target)
            => Mathf.Abs(current - RatioOf(target)) <= ArriveEpsilon;


        /// <summary>
        /// 牌库缩略牌相对于真卡的系数（100/140）。
        /// **唯一真源**在 `CardLayoutHelper.DECK_CARD_WIDTH`，本方法只是给调用方一个语义名字。
        /// </summary>
        public static float DeckThumbScale
            => Mathf.Clamp(CardLayoutHelper.DECK_CARD_WIDTH / CardLayoutHelper.CARD_WIDTH, MinRatio, MaxRatio);

        /// <summary>
        /// 【2026-11-06·B4】世界牌堆（地区牌堆）卡背相对于地区卡真身的系数（140/196）。
        ///
        /// 地区卡 196×140、世界牌堆卡背 140×100，两者同为 1.4:1 ⇒ **等比**，仍可用一个标量表达
        /// （与 `DeckThumbScale` 数值相同，但语义不同源，各引各的常量，禁止合并成一个）。
        /// 缺了这一段，地区卡进出牌堆就是"全尺寸飞进去 → 落地瞬间缩成卡背"的跳变。
        /// </summary>
        public static float WorldDeckThumbScale
            => Mathf.Clamp(CardLayoutHelper.WORLD_DECK_CARD_WIDTH / AreaCardUI.CARD_WIDTH, MinRatio, MaxRatio);

        /// <summary>
        /// 【2026-11-20·用户口径】资产区卡的**静止缩放**（100/140＝0.714）。
        ///
        /// 资产区与牌库/墓地同尺寸，但实现不同：牌库/墓地是**逻辑尺寸**就建 100×140（面板只有这么大），
        /// 资产区是逻辑仍 140×196、用量化缩放 0.714 → 于是"换区尺寸过渡"这条既有通道直接覆盖它：
        /// 手牌(1.0) → 资产(0.714) 播缩小，资产(0.714) → 墓地(1.0) 播放大。
        /// </summary>
        public static float AssetThumbScale
            => Mathf.Clamp(CardLayoutHelper.ASSET_CARD_WIDTH / CardLayoutHelper.CARD_WIDTH, MinRatio, MaxRatio);

    }
}
