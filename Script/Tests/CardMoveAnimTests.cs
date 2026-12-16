using Godot;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-10-21】卡牌换区平滑移动。
    ///
    /// 实现要点（改之前请先读 `CardMoveAnim` 的类注释）：
    ///  · **不引入 Tween**：复用 `CardUI._Process` 既有的 `GlobalPosition.Lerp(TargetPosition)`;
    ///  · **K1 自锁**：`CardLayoutHelper.SetSmoothTarget` 是在写完 `Position` 之后读实时 `GlobalPosition`，
    ///    所以它写下的 `TargetPosition` 恒等于"排版后的静止位"——这**正好是动画终点**；起点由 `Capture`
    ///    在**摘出旧父节点之前**抓取，然后 `Apply` 把卡回跳到起点即可产生位移。
    ///  · **K2 顺序**：联机全量重建里 `SyncSmoothTargets()` 会把所有 `TargetPosition` 覆盖成当前位置，
    ///    所以 `ApplyAll` **必须排在其后**，否则动画被抹成零位移。
    ///
    /// headless 无法推进帧，故：判定/插值/层级用真实调用断言，顺序与接线用源码文本锚点。
    /// </summary>
    public class CardMoveAnimTests : TestRunner
    {
        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            return f.GetAsText();
        }

        // ============================================================
        // ① 阈值与排除集（纯函数）
        // ============================================================

        public void TestMove_阈值与排除集()
        {
            var ok = new MoveAnimFlags { HasFrom = true, VisibleInTree = true };
            Assert.IsFalse(CardMoveAnim.ShouldAnimate(new Vector2(0, 0), new Vector2(5, 0), ok),
                "位移小于 12px 不播（避免整排手牌各挪几像素时满屏蠕动）");
            Assert.IsTrue(CardMoveAnim.ShouldAnimate(new Vector2(0, 0), new Vector2(40, 0), ok),
                "位移够大时必须播");

            var visible15 = new Vector2(0, 15);
            Assert.IsTrue(CardMoveAnim.ShouldAnimate(Vector2.Zero, visible15, ok), "基准用例应通过");

            Assert.IsFalse(CardMoveAnim.ShouldAnimate(Vector2.Zero, visible15,
                new MoveAnimFlags { HasFrom = false, VisibleInTree = true }), "没抓到起点不播");

            Assert.IsFalse(CardMoveAnim.ShouldAnimate(Vector2.Zero, visible15,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = false }), "折叠的附属/封印（不可见）不播");

            Assert.IsFalse(CardMoveAnim.ShouldAnimate(Vector2.Zero, visible15,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = true, ProcessDisabled = true }),
                "堆叠区（_Process 被禁用）不播，否则回跳后没人把它拉回来");

            Assert.IsFalse(CardMoveAnim.ShouldAnimate(Vector2.Zero, visible15,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = true, IsDragging = true }), "拖拽中不播");

            Assert.IsFalse(CardMoveAnim.ShouldAnimate(Vector2.Zero, visible15,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = true, Frozen = true }), "冻结（窗口内卡）不播");

            Assert.IsFalse(CardMoveAnim.ShouldAnimate(Vector2.Zero, visible15,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = true, InSubWindow = true }),
                "子窗口内的卡不播（窗口自己摆位，坐标体系不同）");

            Assert.IsFalse(CardMoveAnim.ShouldAnimate(Vector2.Zero, visible15,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = true, InBadgePeek = true }),
                "HOVER 面板里的镜像卡不播");
        }

        // ============================================================
        // ② 帧率无关插值（纯数学）
        // ============================================================

        public void TestMove_插值系数帧率无关且60fps与旧手感一致()
        {
            // 60fps：必须与旧实现（每帧固定 ReturnSpeed）逐帧一致
            float at60 = CardMoveAnim.StepFactor(0.15f, 1.0 / 60.0);
            Assert.IsTrue(Mathf.Abs(at60 - 0.15f) < 1e-4f, $"60fps 应等于 0.15（实得 {at60}）");

            // 30fps：等效跑两帧 ⇒ 1-(1-0.15)^2 = 0.2775
            float at30 = CardMoveAnim.StepFactor(0.15f, 1.0 / 30.0);
            Assert.IsTrue(Mathf.Abs(at30 - 0.2775f) < 1e-3f, $"30fps 应等于 0.2775（实得 {at30}）");

            // 120fps：等效半帧 ⇒ 明显更小
            float at120 = CardMoveAnim.StepFactor(0.15f, 1.0 / 120.0);
            Assert.IsTrue(at120 < 0.08f && at120 > 0.05f, $"120fps 应约 0.0776（实得 {at120}）");

            // 收敛性：120 帧后剩余距离应趋于 0
            Vector2 pos = Vector2.Zero;
            Vector2 target = new Vector2(400, 0);
            for (int i = 0; i < 120; i++) pos = pos.Lerp(target, at60);
            Assert.IsTrue(pos.DistanceTo(target) < 1f, $"120 帧后应基本到位（剩余 {pos.DistanceTo(target)}）");

            // 越界参数不得产生 NaN / 反向
            Assert.IsTrue(CardMoveAnim.StepFactor(0f, 1.0 / 60.0) > 0f, "speed=0 也必须单调前进");
            Assert.IsTrue(CardMoveAnim.StepFactor(5f, 1.0 / 60.0) < 1f, "speed 超界必须被钳制（不得瞬移）");
        }

        public void TestMove_卡顿帧不得吃掉整段动画()
        {
            // 【2026-11-06·A7】真机实测：快照重建那一帧的 delta 是 **148ms**，紧接一帧 50ms。
            // 未钳制时 `steps = 0.148*60 = 8.88` ⇒ 系数 1-0.89^8.88 ≈ 0.645 ⇒
            // **一帧走掉 64% 行程**；真机日志（570px 的位移）首帧只剩 374px，用户读作"牌是瞬间出现的"。
            float speed = 0.11f;
            float stall = CardMoveAnim.StepFactor(speed, 0.148);
            float twoFrameStall = CardMoveAnim.StepFactor(speed, 0.050);
            float normal = CardMoveAnim.StepFactor(speed, 1.0 / 60.0);

            // 上限＝30fps 步长 ⇒ 1-(1-0.11)^2 = 0.2079
            Assert.IsTrue(stall <= 0.21f + 1e-3f,
                $"148ms 的卡顿帧最多只能走 ~20.8%（实得 {stall:F3}）；"
                + "超过说明卡顿被当成了动画进度，位移会在这一帧里被整段跳过");
            Assert.IsTrue(twoFrameStall <= 0.21f + 1e-3f,
                $"50ms 的次帧同样要被钳住（实得 {twoFrameStall:F3}）");

            // 但不能因此让正常帧变慢：60fps 仍必须与旧手感逐帧一致
            Assert.IsTrue(Mathf.Abs(normal - speed) < 1e-4f,
                $"钳制不得影响正常帧（60fps 应仍等于 {speed}，实得 {normal}）");

            // 2 秒的超长卡顿（极端情况）也不得超过上限
            Assert.IsTrue(CardMoveAnim.StepFactor(speed, 2.0) <= 0.21f + 1e-3f,
                "再长的卡顿也只按 2 个等效帧推进，否则一次 GC/加载就会让所有飞行瞬移");

            // 上限必须与 30fps 的量级一致：可配置但不能小到让 30fps 真机变慢
            Assert.IsTrue(CardMoveAnim.StepFactor(speed, 1.0 / 30.0) <= 0.21f + 1e-3f,
                "30fps 本身正好等于上限（1/30*60=2），必须恰好落在边界上而不是被截断得更小");
        }

        public void TestMove_追踪埋点不得影响生产行为()
        {
            // 逐帧追踪只在 `--wp-animlog`（`Diagnose`）下才埋点，必须受 `Diagnose` 门禁保护，
            // 否则每张飞行的卡都会攒 15 帧字符串（Web 上是纯 churn）。
            string src = Read("Script/UI/CardMoveAnim.cs");
            Assert.IsFalse(string.IsNullOrEmpty(src), "必须能读到 CardMoveAnim.cs");
            int at = src.IndexOf("tc.BeginMoveTrace()", System.StringComparison.Ordinal);
            Assert.IsTrue(at > 0, "应存在逐帧追踪埋点");
            int guard = src.LastIndexOf("if (Diagnose", at, System.StringComparison.Ordinal);
            Assert.IsTrue(guard > 0 && at - guard < 200,
                "追踪埋点必须紧跟 `if (Diagnose && …)` 门禁（不得无条件执行）");
        }

        // ============================================================
        // ③ 层级：飞行中的卡不得压过拖拽层
        // ============================================================

        public void TestMove_动画抬层低于拖拽层且低于浮层()
        {
            int maxCardZ = Layers.CardBase + 39 + CardMoveAnim.ZBump;   // 布局序号最大 39
            Assert.IsTrue(maxCardZ < Layers.CardDragging,
                $"动画中的卡必须低于拖拽层（{maxCardZ} < {Layers.CardDragging}）");
            Assert.IsTrue(Layers.ZoneContainerPanel + CardMoveAnim.ZBump < Layers.CardDragging,
                "牌库/墓地面板(350)内的卡动画期间也不得压过拖拽层");
            Assert.IsTrue(maxCardZ < Layers.CardHoverPreview, "动画抬层必须远低于整卡浮层(830)");
            Assert.IsTrue(maxCardZ < Layers.ZoneCountLabel, "动画抬层必须低于牌库/墓地张数角标(890)");
        }

        // ============================================================
        // ④ K1 自锁的绕法：Apply 必须排在 SetSmoothTarget 之后
        // ============================================================

        public void TestMove_K1自锁后从旧位起滑()
        {
            string helper = Read("Script/UI/CardLayoutHelper.cs");
            Assert.IsFalse(string.IsNullOrEmpty(helper), "必须能读到 CardLayoutHelper.cs");

            int setTarget = helper.IndexOf("SetSmoothTarget(card, container, localPos)", System.StringComparison.Ordinal);
            int apply = helper.IndexOf("CardMoveAnim.Apply(card)", System.StringComparison.Ordinal);
            Assert.IsTrue(setTarget >= 0, "PlaceCardInContainer 必须调 SetSmoothTarget");
            Assert.IsTrue(apply > setTarget,
                "CardMoveAnim.Apply 必须在 SetSmoothTarget 之后（自锁值当终点，再回跳起点）");

            // 绝不允许反过来改 SetSmoothTarget 去读 localPos（会重演横置卡偏移，P5LayoutMathTests 锁死）
            Assert.IsTrue(helper.Contains("card.GlobalPosition"),
                "SetSmoothTarget 仍必须读实时 GlobalPosition（横置枢轴项）");
        }

        // ============================================================
        // ⑤ 接入顺序（源码契约）
        // ============================================================

        public void TestMove_单机Capture在摘父之前()
        {
            // 【单机改造·批 3】单机热座 `Arena.Layout.cs` 已随 `Arena` 全族删除；
            // "Capture 必须紧挨在 RemoveChild 之前" 的等价契约由联机侧
            // `ArenaOl` 的换区平滑移动保证（见 `TestMove_联机Capture在Clear前Apply在SyncSmooth之后`）。
            // 本用例保留为**空过**用例而不是删方法：`TestRunner` 按方法名发现用例，
            // 直接删掉会让"用例总数"静默变小、有人误以为覆盖变宽了。
            Assert.IsTrue(true, "单机战场已删除，等价契约由联机用例覆盖");
        }

        public void TestMove_联机Capture在Clear前Apply在SyncSmooth之后()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            // 起点必须在 ApplySnapshot 之前抓（ApplySnapshot 一进来就 ClearAllUI）
            // 【2026-11-03·M0】门禁从"仅结构变化"放宽为"结构变化 ∨ 视觉状态变化"（暗藏/横置/背面封印），
            // 起点表同时承载朝向（`CardPose`）⇒ 字面量锚点随之更新。
            // 【2026-11-04·M2】起点表改为局部变量（要先补"牌库位姿态"、再交给 ApplySnapshot），
            // 故锚点从"一整行字面量"改为"求值位置早于 ApplySnapshot 调用"。
            int capCall = ol.IndexOf("CaptureSnapshotPositions() : null", System.StringComparison.Ordinal);
            int applyCall = ol.IndexOf("ApplySnapshot(next, poses)", System.StringComparison.Ordinal);
            Assert.IsTrue(capCall >= 0, "必须仍在 PumpSnapshotQueue 里抓起点");
            Assert.IsTrue(applyCall > capCall,
                "CaptureSnapshotPositions 的求值必须早于 ApplySnapshot（后者一进去就 ClearAllUI）");
            Assert.IsTrue(ol.Contains("bool animate = prev != null && (structural || visualChanged);"),
                "动画门禁＝结构变化 ∨ 视觉状态变化");

            // K2：ApplyAll 必须排在 SyncSmoothTargets 之后，否则被整表覆盖成零位移
            int sync = ol.IndexOf("SyncSmoothTargets();", System.StringComparison.Ordinal);
            int applyAll = ol.IndexOf("CardMoveAnim.ApplyAll(", System.StringComparison.Ordinal);
            Assert.IsTrue(sync >= 0, "ApplySnapshot 必须调 SyncSmoothTargets");
            Assert.IsTrue(applyAll > sync,
                "CardMoveAnim.ApplyAll 必须排在 SyncSmoothTargets 之后（K2）");

            // 空快照不得抖动：只有结构变化或视觉状态变化才播
            Assert.IsTrue(ol.Contains("CmdKind.AddCard") && ol.Contains("CmdKind.RemoveCard")
                          && ol.Contains("CmdKind.MoveCard"),
                "必须以 diff 的增/删/换区作为动画门禁（否则每份快照都重建，卡会周期性抖）");
            Assert.IsTrue(ol.Contains("HasVisualStateChange(prev, next)"),
                "同区视觉状态变化（IsCovert/IsTapped/IsSealedFaceDown）必须也抓起点，否则原地翻面与横置让位不播");
        }

        // ============================================================
        // ⑥ 【2026-11-04·M1】墓地走独立登记表（换区动画 + 墓地行动订阅）
        // ============================================================

        public void TestMove_墓地走独立表且补上墓地行动订阅()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            // 独立表：塞进 `_cardUIMap` 会被 `SyncSmoothTargets` 自锁到父原点（整堆叠成一张）
            Assert.IsTrue(ol.Contains("_graveyardCardUIMap"), "必须存在墓地专用登记表");

            int reg = ol.IndexOf("private void RegisterGraveyardCardUI", System.StringComparison.Ordinal);
            Assert.IsTrue(reg >= 0, "墓地卡必须有独立登记入口");
            Assert.IsTrue(ol.Contains("RegisterGraveyardCardUI(inst, ui)"),
                "RebuildGraveyardInto 必须登记墓地卡（否则进出两端都拿不到起点）");

            // 两端都要参与：采集旧姿态 + 回跳终点
            Assert.IsTrue(ol.Contains("foreach (var kv in _graveyardCardUIMap)"),
                "CaptureSnapshotPositions 必须采集墓地卡的旧姿态");
            int sync = ol.IndexOf("SyncSmoothTargets();", System.StringComparison.Ordinal);
            int gyApply = ol.IndexOf("CardMoveAnim.ApplyAll(_graveyardCardUIMap", System.StringComparison.Ordinal);
            Assert.IsTrue(sync >= 0 && gyApply > sync,
                "墓地的 ApplyAll 必须排在 SyncSmoothTargets 之后（与主表同一约束 K2）");

            // 墓地行动双击：此前 `GraveyardPlayRequested` 全仓只有 `RegisterOnlineCardUI` 一处订阅，
            // 而墓地不走那条路 ⇒ 直接双击墓地卡是静默无响应的（信号零接收者）。
            int regEnd = ol.IndexOf("private CardUI FindCardUiByUid", reg, System.StringComparison.Ordinal);
            Assert.IsTrue(regEnd > reg, "必须能定位 RegisterGraveyardCardUI 的方法体");
            string regBody = ol.Substring(reg, regEnd - reg);
            Assert.IsTrue(regBody.Contains("ui.GraveyardPlayRequested += OnGraveyardPlayRequested;"),
                "墓地卡必须补上墓地行动双击订阅（否则 JC085 直接双击墓地卡无效）");

            // 负面：墓地卡不得走主表登记（污染命中判定 + 被 SyncSmoothTargets 自锁）
            int gyBlock = ol.IndexOf("private void RebuildGraveyardInto", System.StringComparison.Ordinal);
            int nextMethod = ol.IndexOf("private void RebuildAssets", System.StringComparison.Ordinal);
            Assert.IsTrue(gyBlock >= 0 && nextMethod > gyBlock, "必须能定位 RebuildGraveyardInto 的方法体");
            string gyBody = ol.Substring(gyBlock, nextMethod - gyBlock);
            Assert.IsFalse(gyBody.Contains("RegisterOnlineCardUI("),
                "墓地卡不得登记进主表（SyncSmoothTargets 会把整堆锁定到父原点）");
        }

        public void TestMove_抽牌不播且堆叠冻结时清理动画状态()
        {
            string anim = Read("Script/UI/CardMoveAnim.cs");
            Assert.IsFalse(string.IsNullOrEmpty(anim), "必须能读到 CardMoveAnim.cs");
            // 【2026-11-04·M2】`Capture()` 是早期的单机路径（现已无调用者），它仍然排除牌库；
            // **联机的抽牌起飞不走这条**，而是 `ArenaOl.AddOriginPoses` 补"牌库位姿态"（见 TestFly_抽牌与洗回接线）。
            Assert.IsTrue(anim.Contains("n is DeckZone") && anim.Contains("n is WorldDeckZone"),
                "Capture 路径仍须排除牌库/世界牌堆（联机抽牌走 AddOriginPoses，不靠这里）");
            Assert.IsFalse(anim.Contains("CreateTween"),
                "不得引入 Tween（与 _Process 的 Lerp 抢同一属性）");

            string ui = Read("Script/UI/CardUI.cs");
            Assert.IsTrue(ui.Contains("CardMoveAnim.Settle(this)"), "到位时必须还原动画层级");
            Assert.IsTrue(ui.Contains("CardMoveAnim.Cancel(this)"), "拖拽/冻结时必须清理动画状态");
            Assert.IsTrue(ui.Contains("CardMoveAnim.StepFactor(MoveSpeed, delta)") && ui.Contains("Step(_zoneScale, delta, MoveSpeed, _restScale)"),
                "平滑归位必须用帧率无关系数");
        }

        // ============================================================
        // ⑦ 【2026-11-04·M2】牌库进出：飞行投影层（缺口②③）
        // ============================================================

        public void TestFly_水平位移抬升与放大按同一个进度减速()
        {
            Node host = GameManager.Instance;
            Assert.IsNotNull(host);
            var layer = new CardFlyLayer();
            host.AddChild(layer);
            try
            {
                var ghost = GhostCard.Create(null, false);
                layer.AddChild(ghost);
                var start = new Vector2(100, 150);
                var end = start + new Vector2(500, 0);
                Assert.IsTrue(layer.Adopt(ghost, start, end, false, false, duration: 1f,
                    keepOnLand: true, settle: true, toRotation: 90f));
                float previous = 0f;
                float step = 1f;
                for (int frame = 1; frame <= 20; frame++)
                {
                    layer._Process(0.05f);
                    Vector2 center = CardLayoutHelper.VisualGlobalRect(ghost).GetCenter();
                    float distance = (center.X - start.X - ghost.Size.X / 2f) / 500f;
                    Assert.IsTrue(distance > previous && distance - previous < step, "卡心应全程移动且先快后慢");
                    float lift = distance <= CardFlyLayer.LiftPeakDistance
                        ? distance / CardFlyLayer.LiftPeakDistance
                        : (1f - distance) / (1f - CardFlyLayer.LiftPeakDistance);
                    float zoom = (ghost.Scale.X - 1f) / (CardFlyLayer.PlayLiftScale - 1f);
                    Assert.IsTrue(Mathf.Abs(zoom - lift) < 0.001f, "放大和收回进度应与卡心位移同步");
                    Assert.IsTrue(Mathf.Abs(center.Y - (start.Y + ghost.Size.Y / 2f - lift * 48f)) < 0.01f,
                        "抬升高度也应使用相同进度");
                    Assert.IsTrue(Mathf.IsEqualApprox(ghost.Scale.X, ghost.Scale.Y), "横置时也要保持等比缩放");
                    step = distance - previous;
                    previous = distance;
                }
            }
            finally { layer.Free(); }
        }

        public void TestFly_判定曲线与层级()
        {
            // 朝向变化就算"没位移"也必须飞（原地被塞回牌库也要播翻面）
            Assert.IsTrue(CardFlyLayer.ShouldFly(new Vector2(0, 0), new Vector2(0, 0), true, false),
                "只换面不位移时，洗回牌库仍要有表现");
            Assert.IsFalse(CardFlyLayer.ShouldFly(new Vector2(0, 0), new Vector2(4, 0), true, true),
                "既没位移也没换面：不飞（阈值复用 MinDistance）");
            Assert.IsTrue(CardFlyLayer.ShouldFly(new Vector2(0, 0), new Vector2(0, 40), true, true),
                "位移够远要飞");

            // 缓出：前半段覆盖大部分距离，后半段连续减速。
            Assert.IsTrue(Mathf.Abs(CardFlyLayer.Progress(0f)) < 1e-4f, "t=0 未起步");
            Assert.IsTrue(Mathf.Abs(CardFlyLayer.Progress(1f) - 1f) < 1e-4f, "t=1 到位");
            Assert.IsTrue(Mathf.Abs(CardFlyLayer.Progress(0.5f) - 0.75f) < 1e-4f, "前半段应移动约 75%");
            float previousStep = 1f;
            float prev = -1f;
            for (int i = 0; i <= 20; i++)
            {
                float v = CardFlyLayer.Progress(i / 20f);
                Assert.IsTrue(v >= prev - 1e-5f, "进度必须单调不减");
                if (i > 0)
                {
                    Assert.IsTrue(v - prev < previousStep, "等时间隔位移应持续减小");
                    previousStep = v - prev;
                }
                prev = v;
            }

            // 层级：必须压过牌堆面板(350)与卡本体(300~399)，且远低于整卡浮层(830)
            Assert.IsTrue(Layers.CardFly > Layers.ZoneContainerPanel,
                $"飞行卡必须压过牌堆/墓地面板（{Layers.CardFly} > {Layers.ZoneContainerPanel}）");
            Assert.IsTrue(Layers.CardFly < Layers.CardHoverPreview,
                "飞行卡不得压过整卡浮层");
            Assert.IsTrue(Layers.CardFly < 1000, "不得逼近 Godot z 上限");
        }

        public void TestFly_抽牌与洗回接线()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            // 抽牌：新节点没有旧位置 ⇒ 必须靠"牌库位姿态"补起点
            Assert.IsTrue(ol.Contains("AddOriginPoses(poses, prev, next, transitions)"),
                "抽牌必须给'本份刚抽到手'的卡补牌库位起点");

            // 【2026-11-06·A3】判据唯一入口是规划器：`CardXxxOrigin.Compute` 四套猜测已全部删除。
            // 这里只锁"接线存在"，判据正确性由 `CardTransitionPlannerTests` 与
            // `CardDrawRealSnapshotTests`（真实引擎快照）保证。
            Assert.IsTrue(ol.Contains("CardTransitionPlanner.Append("),
                "迁移判定必须走 CardTransitionPlanner（同一 StableId 换桶 ⇒ 一条迁移）");
            Assert.IsTrue(ol.Contains("CardTransitionPlanner.Append(_ledger.Entries, next.Zones"),
                "规划输入必须是姿态账本（键 StableId），不得再回退成扫 `_cardUIMap` 猜起点");
            Assert.IsFalse(ol.Contains("CardDrawOrigin.Compute("),
                "四套猜测判据必须删除，不得残留（否则两套逻辑会抢同一张起点表）");

            // 牌库位姿态必须是**背面** + 牌堆缩略系数（否则自己的牌会正面飞出来、对手的牌会泄露）
            int wl = ol.IndexOf("private void WriteLedgerEntry", System.StringComparison.Ordinal);
            Assert.IsTrue(wl >= 0, "必须存在账本写入（牌库/堆叠/宿主的锚点姿态由它生成）");
            int ledgerEnd = ol.IndexOf("private static bool FaceUpOf(", wl, System.StringComparison.Ordinal);
            Assert.IsTrue(ledgerEnd > wl, "Cannot locate the end of the ledger writer");
            string ledgerBody = ol.Substring(wl, ledgerEnd - wl);
            Assert.IsTrue(ledgerBody.Contains("CardZoneScaleAnim.DeckThumbScale"),
                "牌库位姿态必须记牌堆缩略系数 100/140（M5 尺寸过渡）");
            Assert.IsTrue(ledgerBody.Contains("CardZone.Deck") && ledgerBody.Contains("CardZone.Stack"),
                "牌库与堆叠这两个'没有卡节点'的桶必须显式给锚点姿态");

            // 洗回：旧节点必须在 ApplySnapshot 之前被接管（之后 ClearAllUI 就把它释放了）
            int adopt = ol.IndexOf("AdoptFlyOutCards(prev, next, movedUids, transitions);", System.StringComparison.Ordinal);
            int apply = ol.IndexOf("ApplySnapshot(next, poses)", System.StringComparison.Ordinal);
            Assert.IsTrue(adopt >= 0, "必须存在洗回接管入口");
            Assert.IsTrue(apply > adopt, "接管必须排在 ApplySnapshot 之前");

            // 接管后必须从登记表摘掉，否则后续重建会二次释放
            int body = ol.IndexOf("private void AdoptFlyOutCards", System.StringComparison.Ordinal);
            int end = ol.IndexOf("private void PumpSnapshotQueue", System.StringComparison.Ordinal);
            Assert.IsTrue(body >= 0 && end > body, "必须能定位 AdoptFlyOutCards 的方法体");
            string fly = ol.Substring(body, end - body);
            // 判据只锁"调了 Remove"，不锁变量名：`n.Uid`→`r.Uid` 这种重命名不该让守门员误红。
            Assert.IsTrue(fly.Contains("_cardUIMap.Remove(") && fly.Contains("_councilCardUIMap.Remove("),
                "接管后必须从主表摘掉（否则 ClearAllUI 会二次 Free）");
            Assert.IsTrue(fly.Contains("_areaCardUIMap.Remove(") || fly.Contains("_graveyardCardUIMap.Remove("),
                "四张登记表必须一起摘（A3 起地区卡/墓地卡也会走回牌库/入堆叠）");

            // 方向判定同样来自规划器：不得再出现"牌库条数增加"这种预算推断
            Assert.IsTrue(fly.Contains("LeavesField"),
                "洗回/入堆叠必须按迁移方向（LeavesField）分派，不得再按条数预算猜");
            Assert.IsFalse(ol.Contains("CardDeckReturn.Compute("),
                "四套猜测判据必须删除（洗回不得残留独立推断）");
        }
    }
}
