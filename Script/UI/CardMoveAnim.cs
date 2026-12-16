using Godot;
using System.Collections.Generic;

namespace Script.UI
{
    /// <summary>卡牌位移动画的判定输入（纯数据，方便 headless 单测）。</summary>
    public struct MoveAnimFlags
    {
        public bool HasFrom;         // 是否抓到了"旧屏幕位置"
        public bool VisibleInTree;   // 折叠成角标的附属/封印＝false
        public bool ProcessDisabled; // 堆叠区条目的卡＝true（`_Process` 不跑，动画不可能生效）
        public bool InStack;         // 父链含 StackEntryUI
        public bool InBadgePeek;     // 父链含 CardBadgePeek（0.55x 镜像卡）
        public bool InSubWindow;     // 位于子窗口（检视/调查/选择窗）——坐标是窗口内容区，不能跨视口混用
        public bool IsDragging;
        public bool Frozen;          // FreezeSmoothMove（窗口内临时卡）
    }

    /// <summary>
    /// 【2026-11-03·M0】单卡"快照前的姿态"：屏幕位置 **+ 朝向**。
    ///
    /// 位移和翻面共用同一个起点对象 —— 这不只是省一次遍历，而是给将来"增量渲染（R2）"预留的插口：
    /// R2 落地后节点不再销毁重建，"起点"从"快照前扫表"变成"节点自带的上次姿态"
    /// （`CardUI.LastPose`），届时**只换这张表的来源，`ApplyAll` 与全部门禁一行不用改**。
    /// 这个缝见 `总览/下一阶段优化路线（Web加载·增量渲染·客户端预测）.md` 4.5。
    /// </summary>
    public readonly struct CardPose
    {
        public readonly Vector2 Pos;
        public readonly bool FaceUp;

        /// <summary>
        /// 【2026-11-04·M5】旧姿态的**视觉缩放系数**（默认 1＝标准 140×196 卡）。
        /// 为什么记系数而不是尺寸：牌库缩略牌 100×140 与战场卡 140×196 同比（5:7），
        /// 一个标量就够；缩放在卡心 `PivotOffset` 上进行 ⇒ 视觉中心不动，
        /// 与"左上角回跳 + `GlobalPosition` 插值"能直接叠加，不需要额外的中心对齐步骤。
        /// </summary>
        public readonly float Scale;

        /// <summary>
        /// 【2026-11-06·S1】旧姿态的**旋转角**（度，NaN＝未知）。
        ///
        /// 为什么必须跟着姿态一起跨重建传递：联机每份快照都 `ClearAllUI` 重建节点，
        /// 而"横置"这个视觉变化本身就是由一份新快照带来的 —— 新节点上没有任何"旧角度"可比，
        /// 若只按节点自身的排版历史判断，横置永远会被当成"首次排版"直接瞬置，过渡一次都播不出来。
        /// 采到的是**旧节点此刻的实际角度**（过渡中就是中间角），所以连推两份也能平滑接续。
        /// </summary>
        public readonly float RotationDeg;

        /// <summary>
        /// 【转变·2026-11-27】旧姿态是否**倒置**（转变面：卡图 180°）。
        ///
        /// 与 `RotationDeg` 完全同源的需求：争夺区每份快照都 `Instantiate` 新节点
        /// （`RebuildAreaZoneCards`），所以"转变"这件事在新节点上永远表现为"首次落地"。
        /// 只有在旧姿态上记着"它原来是不是倒的"，`ApplyAll` 才能把新节点拨回旧角再插值过去
        /// ⇒ 转变那一下真的转起来，而之后的普通重建（旧新一致）不重播。
        /// </summary>
        public readonly bool Inverted;

        public CardPose(Vector2 pos, bool faceUp, float scale = 1f, float rotationDeg = float.NaN,
            bool inverted = false)
        {
            Pos = pos;
            FaceUp = faceUp;
            Scale = scale <= 0f ? 1f : scale;
            RotationDeg = rotationDeg;
            Inverted = inverted;
        }
    }

    /// <summary>一次 `ApplyAll` 的表现计数（诊断日志用；三个数分开，便于看出"只有翻面没有位移"这类情况）。</summary>
    public struct MoveAnimResult
    {
        public int Moved;
        public int Flipped;

        /// <summary>【2026-11-04·M5】播了区域尺寸过渡（放大/缩小）的张数。</summary>
        public int Scaled;
    }

    /// <summary>
    /// 【2026-10-21】卡牌换区平滑移动。
    ///
    /// 背景：本项目**没有动画系统**（全仓 0 处 Tween / AnimationPlayer），但 `CardUI` / `CouncilCardUI`
    /// 本来就有一套"每帧 `GlobalPosition.Lerp(TargetPosition)`"的归位插值。因此**不引 Tween**，只做"位置继承"：
    ///
    /// ```
    /// Capture(旧位置) → 排版（写 Position/Size/Rotation）→ SetSmoothTarget(TargetPosition = 新静止位)
    ///                 → Apply(GlobalPosition 回跳到旧位置，抬层) → _Process 每帧插值飞向新位
    /// ```
    ///
    /// **为什么能这么绕开 K1 自锁**：`CardLayoutHelper.SetSmoothTarget` 是在写完 `Position` 之后读
    /// **实时** `GlobalPosition`（为修横置卡枢轴偏移，见该函数注释），所以它写下的 `TargetPosition`
    /// 恒等于"排版后的静止位"——这**正好就是动画终点**。起点由 `Capture` 补上，两者一配对，位移就出来了。
    /// 绝不能反过来改 `SetSmoothTarget` 去读 `localPos`（会重演横置卡偏移，且被 `P5LayoutMathTests` 锁死）。
    ///
    /// **不引 Tween 的理由**：`_Process` 每帧无条件 `Lerp`，与 Tween 争抢同一属性；每次快照重建 100+ 张卡
    /// 各建一条 Tween，在 wasm 上是纯 churn；且旧节点 `QueueFree` 后回调必丢。
    /// </summary>
    public static class CardMoveAnim
    {
        /// <summary>小于该距离不播（排版抖动，例如一排 6 张手牌各挪 3px）。</summary>
        public const float MinDistance = 12f;
        public const float ZoneTravelSpeedFactor = 0.90f;

        /// <summary>动画期间的相对抬升量（相对卡牌层 `CardBase`，不是绝对层号）。
        /// `CardBase(300) + 布局序号(≤39) + 45 ≤ 384 < CardDragging(400)` ⇒ 拖拽中的卡永远最上。</summary>
        public const int ZBump = 45;

        /// <summary>与 `CardUI._Process` 现有收敛阈值一致。</summary>
        public const float ArriveEpsilon = 0.5f;

        /// <summary>
        /// 【2026-11-06·A1】逐卡位移取证（由 `ArenaOl --wp-animlog` 打开）。
        /// 为什么用静态开关：`ApplyAll` 是纯静态工具，没有实例可挂；且这是纯诊断，不影响任何判定。
        /// 输出形如 `[动画][位移] uid=... from=(x,y) goal=(x,y) dist=.. moved=True vis=True pd=False ...`，
        /// 一眼能把"没飞"分成四种：没进这张表（没识别）、dist 太小、vis/pd 等门禁挡住、moved=True 却看不见。
        /// </summary>
        public static bool Diagnose;

        // ============================================================
        // 纯函数（可直接单测）
        // ============================================================

        /// <summary>是否值得播**位移**动画。</summary>
        public static bool ShouldAnimate(Vector2 from, Vector2 to, in MoveAnimFlags f)
            => CanAnimate(f) && from.DistanceTo(to) >= MinDistance;

        /// <summary>
        /// 这些 flags 下这张卡能不能做换区动画（位移 / 翻面 / 尺寸过渡**共用**这一份门禁）。
        /// 从 `ShouldAnimate` 里拆出来，是因为"尺寸过渡"不该掺位移距离：
        /// 原地从牌堆缩略尺寸换成全尺寸，距离可能 &lt; 12px，但大小差 28%，必须播。
        /// </summary>
        public static bool CanAnimate(in MoveAnimFlags f)
        {
            if (!f.HasFrom) return false;
            if (!f.VisibleInTree) return false;   // 折叠成员：看不见，动画无意义
            if (f.ProcessDisabled) return false;  // 堆叠区：_Process 不跑，回跳了反而卡在旧位置
            if (f.InStack || f.InBadgePeek) return false;
            if (f.InSubWindow) return false;      // 窗口内坐标体系不同（窗口自己摆位）
            if (f.IsDragging) return false;       // 拖拽跟手，不能被插值抢
            if (f.Frozen) return false;
            return true;
        }

        /// <summary>
        /// 单帧最多折算多少个"60fps 等效帧"。
        ///
        /// 【2026-11-06·A7】取 2（＝30fps 的步长）是**卡顿保护**，不是手感调参：
        /// 服务端每份快照都会重建整桌卡片（`ClearAllUI` + 新建上百个节点 + 加载卡图），
        /// 那一帧实测 **148ms**（真机追踪日志）。指数收敛把 148ms 折算成「等效 8.9 帧」，
        /// 于是**一帧就走掉 64% 行程**；紧接着那一帧还有 50ms，两帧合计吃掉过半。
        ///
        /// 用户看到的是"牌突然出现在手牌"——不是没飞（日志里 `from/goal/dist=147.7` 都在飞），
        /// 而是**飞的过程被压缩进了两帧**。所有换区共用这条通道，这也解释了
        /// "连非牌库的地方也看不到移动路径"。
        ///
        /// 为什么不能取更小（如 1）：30fps 的真机每帧本来就是 2 步，钳到 1 会让动画慢一倍。
        /// 为什么不影响高刷：`delta` 小 ⇒ `steps` &lt; 1，压根碰不到上限（原注释担心的
        /// "120Hz 反而更快"是指**下限**不能用 `Max(1f, …)`，与这里无关）。
        /// </summary>
        public const float MaxStepsPerFrame = 2f;

        /// <summary>
        /// 帧率无关的插值系数：把"每帧固定 0.15"换算成"以 60fps 为基准的等效步长"。
        /// `delta = 1/60` 时返回值＝原值（逐帧与旧手感完全一致）；30fps ≈ 0.2775、120fps ≈ 0.0776。
        /// 上下限见 `MaxStepsPerFrame`（卡顿帧不得把动画整段吃掉）。
        /// </summary>
        public static float StepFactor(float speed, double delta)
        {
            float s = Mathf.Clamp(speed, 0.01f, 0.9f);
            // 以 60fps 为基准折算"等效帧数"：高刷（120/144Hz）得到**小数帧** ⇒ 每帧步长更小、总时长不变。
            // 注意下限**不能** `Max(1f, ...)`：那会把高刷钳成"每帧跑一整帧"，120Hz 下反而比旧实现快一倍。
            // 上限见 `MaxStepsPerFrame`：卡顿帧（重建整桌 148ms）折算成的等效帧数必须封顶，
            // 否则动画会在卡顿的那一帧里被整段跳过。
            float steps = Mathf.Clamp((float)delta * 60f, 0.02f, MaxStepsPerFrame);
            return 1f - Mathf.Pow(1f - s, steps);
        }

        // ============================================================
        // Capture / Apply / Settle / Cancel
        // ============================================================

        /// <summary>抓起点。**必须在节点被摘出旧父节点之前**调用（否则 GlobalPosition 已经变了）。</summary>
        public static bool Capture(Control card)
        {
            if (card == null || !GodotObject.IsInstanceValid(card)) return false;
            if (!card.IsInsideTree()) return false;
            // 抽牌/世界牌堆：不做"来源起飞"（牌库卡是卡背、且 `ProcessMode=Disabled`），本次范围外。
            for (Node n = card.GetParent(); n != null; n = n.GetParent())
                if (n is DeckZone || n is WorldDeckZone) return false;

            Vector2 p = card.GlobalPosition;
            if (card is CardUI cui) { cui.SetMoveFrom(p); return true; }
            if (card is CouncilCardUI cci) { cci.SetMoveFrom(p); return true; }
            return false;
        }

        /// <summary>排版收尾：若本卡有捕获到起点，就回跳过去并抬层（随后由 `_Process` 飞向新位）。</summary>
        public static bool Apply(Control card)
        {
            if (card == null || !GodotObject.IsInstanceValid(card)) return false;

            Vector2 from;
            Vector2 goal;
            if (card is CardUI cui)
            {
                if (!cui.HasMoveFrom) return false;
                from = cui.MoveFrom;
                goal = cui.TargetPosition;
                cui.ClearMoveFrom();
            }
            else if (card is CouncilCardUI cci)
            {
                if (!cci.HasMoveFrom) return false;
                from = cci.MoveFrom;
                goal = cci.TargetPosition;
                cci.ClearMoveFrom();
            }
            else return false;

            return ApplyAt(card, from, goal);
        }

        /// <summary>【S5】把"错峰等待"写到目标卡的字段上（`CardUI` / `CouncilCardUI` 各一份，`_Process` 自己递减）。</summary>
        private static void SetMoveDelay(Control card, float delay)
        {
            if (card is CardUI cui) cui.MoveDelay = delay;
            else if (card is CouncilCardUI cci) cci.MoveDelay = delay;
        }

        /// <summary>联机路径：起点由"快照前的 UID → 屏幕位置"字典提供（新节点没有 Capture 机会）。</summary>
        public static bool ApplyAt(Control card, Vector2 from, Vector2 goal)
        {
            if (card == null || !GodotObject.IsInstanceValid(card) || !card.IsInsideTree()) return false;
            return ApplyAt(card, from, goal, BuildFlags(card));
        }

        /// <summary>
        /// 同上，但复用调用方已算好的 flags —— `ApplyAll` 里位移与翻面要用同一份判定，
        /// 避免"位移说该播、翻面说不该播"这种两套门禁漂移。
        /// **回跳入口仍然只有这里**（`GlobalPosition = from` 全仓只此一处，见类注释与 4.5 约束）。
        /// </summary>
        public static bool ApplyAt(Control card, Vector2 from, Vector2 goal, in MoveAnimFlags flags, float delay = 0f)
        {
            if (card == null || !GodotObject.IsInstanceValid(card) || !card.IsInsideTree()) return false;
            SetMoveDelay(card, 0f);   // 先清旧值：本张若不该动，绝不能让上一轮的等待把它冻住
            if (!ShouldAnimate(from, goal, flags)) return false;
            if (delay > 0f) SetMoveDelay(card, delay);   // 【S5】同锚点多张依次出发

            card.GlobalPosition = from;   // 回跳起点：TargetPosition 仍指向新位 ⇒ 产生位移
            BumpZ(card);

            // 【2026-11-06·A7 取证】只对"跨区级"位移埋逐帧追踪（抽牌/出牌/进墓地这类），
            // 手牌重排那种几十像素的抖动不打日志，否则淹没输出。
            if (Diagnose && card is CardUI tc && from.DistanceTo(goal) >= 100f)
            {
                tc.BeginMoveTrace();
                GD.Print($"[动画][追踪开始] uid={tc.Instance?.UID} node={tc.GetInstanceId()} "
                    + $"起点={TracePosition(from)} 终点={TracePosition(goal)} "
                    + $"dist={Script.IO.WebSafeText.Float(from.DistanceTo(goal))}");
            }
            return true;
        }

        /// <summary>到位：还原层级。</summary>
        public static void Settle(Control card)
        {
            if (card == null || !GodotObject.IsInstanceValid(card)) return;
            RestoreZ(card);
        }

        /// <summary>取消（开始拖拽 / 进堆叠 / 进窗口 / 被冻结）：清起点、还原层级、落回标准尺寸。</summary>
        public static void Cancel(Control card)
        {
            if (card == null || !GodotObject.IsInstanceValid(card)) return;
            if (card is CardUI cui)
            {
                cui.ClearMoveFrom();
                // 尺寸过渡也必须收尾：拖拽起手时卡可能还停在 0.71，跟手拖会读作"拿了张小卡"。
                cui.CancelZoneScale();
            }
            else if (card is CouncilCardUI cci) cci.ClearMoveFrom();
            RestoreZ(card);
        }

        /// <summary>
        /// 联机全量重建：按 UID 把新节点拉回旧位置、并把朝向接上（**必须在 `SyncSmoothTargets()` 之后调用**）。
        ///
        /// 【2026-11-03·M0】除位移外一并处理**翻面**：
        ///  · 新节点是被 `Setup/SetFace` 直接按"新快照的朝向"建出来的 ⇒ 不干预的话换面永远是瞬变；
        ///  · 这里把 `CardPose.FaceUp`（旧姿态）与新节点当前朝向比对，不同就交给 `CardFlipAnim`
        ///    （`CardUI.BeginFlip` 会先把**渲染面**拨回旧面，中点再切到新面，`IsFaceUp` 始终是权威值）。
        ///  · **原地翻面也走这条**：`ShouldFlip` 不看位移距离，所以"没动、只是翻过来"同样播动画。
        /// </summary>
        public static MoveAnimResult ApplyAll<T>(Dictionary<string, T> map, Dictionary<string, CardPose> from)
            where T : Control
        {
            var result = new MoveAnimResult();
            if (map == null || from == null || from.Count == 0) return result;

            // 【S5】本批已起飞的起点：同锚点的第 2、3 张依次推迟，避免叠成一张
            var usedStarts = new List<Vector2>();

            foreach (var kv in map)
            {
                var card = kv.Value;
                if (card == null || !GodotObject.IsInstanceValid(card)) continue;
                if (!from.TryGetValue(kv.Key, out var old)) continue;
                if (!card.IsInsideTree()) continue;   // flags 要读父链/窗口，未入树时不可信

                Vector2 goal = card is CardUI c ? c.TargetPosition
                    : card is CouncilCardUI cc ? cc.TargetPosition
                    : card.GlobalPosition;

                // 【2026-11-06·S1 修正】旋转必须排在 `ApplyAt` **之前**。
                //
                // 真机症状（用户）：横置"明显跳跃，不像原地横置，像从别的地方飘过来"。
                // 根因是 Godot 的 `RotationDegrees` 是**保持 `position` 不变**重算变换的：
                //   · 视觉中心 ＝ `position + pivot`（与角度无关）；
                //   · 但 `GlobalPosition`（变换原点）＝ `position + pivot − R·pivot`，**随角度变**。
                // 而 `ApplyAt` 钉的是**原点**（`GlobalPosition = from`）。此刻节点还停在目标角
                // （排版刚写上去的 90°）⇒ `position = from − pivot + R90·pivot`,
                // 视觉中心 ＝ `from + R90·pivot`，比应有的 `from + pivot` 偏了 `R·pivot − pivot`
                // （140×196 约 **188px**）。之后再改角只动 origin、不动 position ⇒ 中心仍然偏 188px，
                // 全靠 `_Process` 以 `ReturnSpeed=0.11` 慢慢追回，观感就是"从别处飘过来再横置"。
                // 先换角再钉原点，`from` 就是"起点角下的原点"，视觉中心一次到位。
                // 单机路径本来就是这个顺序（`BeginTappedRotation` 排在 `CardMoveAnim.Apply` 之前）。
                //
                // 且**不受 `moved` 限制** —— 原地横置没有位移，`ApplyAt` 会因位移 < 12px 返回 false，
                // 但"转过去"这个视觉变化照样要播。
                // 秘社直接旋转，不能把绕中心旋转产生的原点变化当作跨区位移。
                if (card is CouncilCardUI council && !Mathf.IsEqualApprox(old.RotationDeg, council.RotationDegrees))
                {
                    Cancel(council);
                    council.MoveDelay = 0;
                    council.GlobalPosition = goal;
                    continue;
                }
                if (card is CardUI rotUi)
                    rotUi.BeginTappedRotationFrom(old.RotationDeg);

                // 【转变·2026-11-27】**倒置（转变面）跨重建接续**：与上面横置、下面翻面同一条范式。
                // 新节点由 `SetupCardUI` 直接建成了"新状态"（转变后＝已倒置）⇒ 不干预的话
                // 转变永远是瞬变，玩家看不到"卡牌转动"那一下（用户线上口径）。
                // 旧姿态与新状态一致 ⇒ `BeginArtInvertFrom` 内部直接落位，普通重建不会重播。
                if (card is CardUI invUi && invUi.IsInverted != old.Inverted)
                    invUi.BeginArtInvertFrom(old.Inverted ? 180f : 0f);

                // 不动、不翻面且不变尺寸的留场牌无需逐个查祖先、窗口或错峰队列。
                // 横置和倒置已在上方独立启动，保留 ApplyAt 的旧延迟清理语义。
                if (!Diagnose && old.Pos.DistanceTo(goal) < MinDistance &&
                    (card is not CardUI still || (old.FaceUp == still.IsFaceUp &&
                     !CardZoneScaleAnim.ShouldScale(old.Scale, still.RestVisualScale))))
                {
                    SetMoveDelay(card, 0f);
                    continue;
                }
                var flags = BuildFlags(card);
                float delay = CardFlyLayer.StaggerDelay(usedStarts, old.Pos);
                bool moved = ApplyAt(card, old.Pos, goal, flags, delay);
                if (moved)
                {
                    result.Moved++;
                    usedStarts.Add(old.Pos);   // 只登记"真的飞了"的起点，避免被 `ShouldAnimate` 挡掉的卡占位
                }

                if (Diagnose)
                    GD.Print($"[动画][位移] uid={kv.Key} from={TracePosition(old.Pos)} "
                        + $"goal={TracePosition(goal)} dist={Script.IO.WebSafeText.Float(old.Pos.DistanceTo(goal))} moved={moved}"
                        + $" vis={flags.VisibleInTree} pd={flags.ProcessDisabled} stack={flags.InStack}"
                        + $" peek={flags.InBadgePeek} win={flags.InSubWindow} drag={flags.IsDragging}"
                        + $" frozen={flags.Frozen} fromScale={Script.IO.WebSafeText.Float(old.Scale)}");

                if (card is CardUI cui && CardFlipAnim.ShouldFlip(old.FaceUp, cui.IsFaceUp, flags))
                {
                    cui.BeginFlip(old.FaceUp, cui.IsFaceUp);
                    result.Flipped++;
                }

                // 【2026-11-04·M5】尺寸过渡：与位移**共用同一份 flags**，但不掺位移距离
                // （牌堆缩略牌 → 战场卡是"原地变大"，距离可能不足 12px）。
                // 【2026-11-20】终点不再是写死的 1：资产区卡的静止尺寸是 0.714（与牌库/墓地同尺寸），
                // 判"要不要播"必须拿**目标区域的静止缩放**比，否则 手牌(1.0)→资产(0.714) 会被判成
                // 没差异而直接瞬变（用户口径：卡片移动要按目标区域改大小）。
                if (card is CardUI zui && CanAnimate(flags)
                    && CardZoneScaleAnim.ShouldScale(old.Scale, zui.RestVisualScale))
                {
                    zui.BeginZoneScale(old.Scale);
                    result.Scaled++;
                }
            }
            return result;
        }

        // ============================================================
        // 【2026-11-04·M4】地区卡（AreaCardUI）换区
        // ============================================================

        /// <summary>
        /// 地区卡换区：争夺区槽位 ↔ 分数区（赢取）↔ 世界牌堆（补位）。
        ///
        /// 与玩家卡的区别只有"终点怎么给"：`CardUI` 的 `TargetPosition` 由排版写死，
        /// 地区卡没有目标位概念，只能用 `AreaCardUI.SmoothTarget`（自持）。
        /// 门禁、阈值、回跳起点全是同一套 —— 所以这里不另写判定，只复用 `ShouldAnimate`。
        /// **必须在全部排版之后调用**（此时 `GlobalPosition` 才是真正的静止位）。
        /// </summary>
        public static int ApplyArea(Dictionary<string, AreaCardUI> map, Dictionary<string, CardPose> from)
        {
            if (map == null || from == null || from.Count == 0) return 0;
            int n = 0;
            foreach (var kv in map)
            {
                var card = kv.Value;
                if (card == null || !GodotObject.IsInstanceValid(card)) continue;
                if (!card.IsInsideTree()) continue;
                if (!from.TryGetValue(kv.Key, out var old)) continue;

                Vector2 goal = card.GlobalPosition;   // 排版后的静止位
                if (!ShouldAnimate(old.Pos, goal, BuildFlags(card))) continue;

                card.GlobalPosition = old.Pos;        // 回跳到旧位（与 ApplyAt 同一语义）
                card.SmoothTarget = goal;             // 由 AreaCardUI._Process 自己飞过去
                n++;
            }
            return n;
        }

        // ============================================================
        // 内部
        // ============================================================

        private static MoveAnimFlags BuildFlags(Control card)
        {
            bool inStack = false, inPeek = false;
            for (Node n = card.GetParent(); n != null; n = n.GetParent())
            {
                if (n is StackEntryUI) inStack = true;
                else if (n is CardBadgePeek) inPeek = true;
            }
            var tree = card.GetTree();
            bool subWindow = tree?.Root != null && card.GetWindow() != null && card.GetWindow() != tree.Root;

            return new MoveAnimFlags
            {
                HasFrom = true,
                VisibleInTree = card.IsVisibleInTree(),
                ProcessDisabled = card.ProcessMode == Node.ProcessModeEnum.Disabled,
                InStack = inStack,
                InBadgePeek = inPeek,
                InSubWindow = subWindow,
                IsDragging = card is CardUI c1 && c1.IsDragging,
                Frozen = card is CardUI c2 && c2.FreezeSmoothMove,
            };
        }

        private static string TracePosition(Vector2 position)
            => "(" + Script.IO.WebSafeText.Int((int)position.X) + "," + Script.IO.WebSafeText.Int((int)position.Y) + ")";

        private static void BumpZ(Control card)
        {
            if (card is CardUI cui)
            {
                if (cui.MoveZApplied) return;
                cui.MoveSavedZ = cui.RestingZ;
                cui.MoveZApplied = true;
                if (cui.IsHandContext) return;
            }
            else if (card is CouncilCardUI cci)
            {
                if (cci.MoveZApplied) return;
                cci.MoveSavedZ = card.ZIndex;
                cci.MoveZApplied = true;
            }
            else return;
            card.ZIndex = Layers.CardBase + ZBump;
        }

        private static void RestoreZ(Control card)
        {
            if (card is CardUI cui)
            {
                if (!cui.MoveZApplied) return;
                if (cui.IsHandContext) cui.SetHandOrder(cui.MoveSavedZ);
                else card.ZIndex = cui.MoveSavedZ;
                cui.MoveZApplied = false;
            }
            else if (card is CouncilCardUI cci)
            {
                if (!cci.MoveZApplied) return;
                card.ZIndex = cci.MoveSavedZ;
                cci.MoveZApplied = false;
            }
        }
    }
}
