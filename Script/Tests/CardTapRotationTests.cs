using Godot;
using System.Collections.Generic;
using Script.Manager;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-06·S1/S5】平滑移动的两处补齐：
    ///
    ///  · **S1 横置/重置的旋转过渡**：此前 `CardLayoutHelper` 里 `card.RotationDegrees = isTapped ? 90f : 0f`
    ///    是硬写 ⇒ 卡在一帧里转过去，同排其它卡却在滑动，观感是"先闪一下再让位"。
    ///    难点不在插值，而在**顺序**：`SetSmoothTarget` 读的是旋转完成后的 `GlobalPosition`
    ///    （旋转绕 pivot，90° 时 origin 多出 `pivot − R·pivot` ＝ (168,−168)），
    ///    先转一半再取位就会把目标位算错 —— 正是那个修过多次的"横置卡整体偏移"。
    ///    所以排版必须"先写目标角 → 取目标位 → 退回起点角"，三步顺序即本用例锁的契约。
    ///
    ///  · **S5 同锚点多张起飞错峰**：一次抽/弃/洗回多张时起点是同一个锚点，全部 T=0 会叠成一张，
    ///    肉眼读作"只飞了一张"。改为同锚点第 2、3 张依次推迟 (0 / 0.10 / 0.20)s。
    ///
    /// headless 无法推进引擎帧，但 `_Process` 是 public override ⇒ 手动步进即可得到真实曲线。
    /// </summary>
    public class CardTapRotationTests : TestRunner
    {
        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            return f.GetAsText();
        }

        /// <summary>
        /// 测试宿主：`TestsRunner._Ready` 期间**不能**往 `tree.Root` 加子节点
        /// （引擎报 "Parent node is busy setting up children"），只能挂到已经 ready 的 autoload。
        /// 与 `P5LayoutMathTests.AttachForTest` 同一口径。
        /// </summary>
        private static Node Host()
        {
            var gm = GameManager.Instance;
            if (gm != null && GodotObject.IsInstanceValid(gm)) return gm;
            var tree = Engine.GetMainLoop() as SceneTree;
            Assert.IsNotNull(tree, "测试必须运行在 Godot 场景树内");
            return tree.Root;
        }

        private static Control MakeRoot()
        {
            var root = new Control { Name = "TapRotationRoot", Size = new Vector2(1280, 720) };
            Host().AddChild(root);
            Assert.IsTrue(root.IsInsideTree(), "测试宿主必须让节点真正入树（否则环境门禁一律拒绝）");
            return root;
        }

        /// <summary>必须用**真实场景**实例化：`_Ready` 绑定了 13 个子节点，裸 `new` 只能测纯函数。</summary>
        private static CardUI MakeCard(Control parent)
        {
            var scene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn");
            Assert.IsNotNull(scene, "CardUI.tscn 必须可加载");
            var card = scene.Instantiate<CardUI>();
            parent.AddChild(card);
            return card;
        }

        private static void Step(CardUI card, int frames)
        {
            for (int i = 0; i < frames; i++) card._Process(1.0 / 60.0);
        }

        // ============================================================
        // S1 · 真实 CardUI
        // ============================================================

        public void TestTap_首次排版不播过渡_直接到位()
        {
            var root = MakeRoot();
            var card = MakeCard(root);
            try
            {
                // 第一次排版没有"旧角度"可比 ⇒ 必须是直接落位（否则开局每张横置卡都会凭空转半圈）
                Assert.IsFalse(card.PrepareTappedRotation(true),
                    "首次排版（无历史角度）必须直接落到目标，不得声明过渡");
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees - 90f) < 0.01f,
                    $"首次排版的角度必须是目标角（实得 {card.RotationDegrees}）");
                Assert.IsFalse(card.IsRotatingTapped, "首次排版不得进入推进态");
            }
            finally { root.Free(); }
        }

        public void TestTap_竖转横_第一帧必须仍在起点角()
        {
            var root = MakeRoot();
            var card = MakeCard(root);
            try
            {
                card.PrepareTappedRotation(false);      // 首帧：立置
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees) < 0.01f, "首帧基准必须是 0°");

                Assert.IsTrue(card.PrepareTappedRotation(true), "竖 → 横必须声明要播过渡");
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees - 90f) < 0.01f,
                    "Prepare 阶段必须先把角度写成目标值（SetSmoothTarget 要读它算 GlobalPosition）");

                card.BeginTappedRotation();
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees) < 0.01f,
                    $"Begin 之后必须退回起点角（实得 {card.RotationDegrees}）—— 否则第一帧就是结果，等于没做过渡");
                Assert.IsTrue(card.IsRotatingTapped, "必须进入推进态");

                card._Process(1.0 / 60.0);
                float a = card.RotationDegrees;
                Assert.IsTrue(a > 0.5f && a < 89.5f,
                    $"第一帧必须是中间角度（实得 {a:F2}°）—— 落在两端就等于瞬跳");

                Step(card, 300);
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees - 90f) < 0.01f,
                    $"最终必须精确落在目标角（实得 {card.RotationDegrees}）");
                Assert.IsFalse(card.IsRotatingTapped, "到位后必须退出推进态（否则每帧白算）");
            }
            finally { root.Free(); }
        }

        public void TestTap_横转竖_走反向过渡()
        {
            var root = MakeRoot();
            var card = MakeCard(root);
            try
            {
                card.PrepareTappedRotation(true);       // 首帧：横置
                Assert.IsTrue(card.PrepareTappedRotation(false), "横 → 竖同样要播过渡（重置也是视觉变化）");
                card.BeginTappedRotation();
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees - 90f) < 0.01f, "起点角必须是 90°");

                card._Process(1.0 / 60.0);
                float a = card.RotationDegrees;
                Assert.IsTrue(a > 0.5f && a < 89.5f, $"反向也必须先走中间值（实得 {a:F2}°）");

                Step(card, 300);
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees) < 0.01f, "最终必须回到 0°");
            }
            finally { root.Free(); }
        }

        public void TestTap_SnapRotation_瞬置且清掉推进()
        {
            var root = MakeRoot();
            var card = MakeCard(root);
            try
            {
                card.PrepareTappedRotation(false);
                card.PrepareTappedRotation(true);
                card.BeginTappedRotation();
                card._Process(1.0 / 60.0);
                Assert.IsTrue(card.IsRotatingTapped, "前置：必须在推进中");

                card.SnapRotation();
                Assert.IsFalse(card.IsRotatingTapped, "Snap 必须立刻终止推进（牌库/墓地/堆叠由容器硬锁位置）");
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees) < 0.01f, "Snap 必须直接写到指定角度");

                // 未推进也调到目标，不能残留中间角度
                Step(card, 30);
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees) < 0.01f,
                    $"Snap 之后 `_Process` 不得再把角度拉走（实得 {card.RotationDegrees}）");
            }
            finally { root.Free(); }
        }

        public void TestTap_跨重建接续_从旧角度转过去()
        {
            var root = MakeRoot();
            var card = MakeCard(root);
            try
            {
                // 场景：联机每份快照都重建节点 ⇒ 新节点首次排版已经把角度摆成 90°，
                // 光靠节点自己的排版历史只会判"首次"然后瞬置。角度必须由 `CardPose.RotationDeg` 带过来。
                card.PrepareTappedRotation(true);
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees - 90f) < 0.01f, "前置：新节点排版后已在目标角");

                card.BeginTappedRotationFrom(0f);     // 上一份快照采到的实际角度
                Assert.IsTrue(card.IsRotatingTapped,
                    "跨重建必须能接续 —— 否则联机下横置一律瞬置，S1 等于没做");
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees) < 0.01f, "起点必须是旧角度");

                card._Process(1.0 / 60.0);
                Assert.IsTrue(card.RotationDegrees > 0.5f && card.RotationDegrees < 89.5f,
                    $"必须走中间值（实得 {card.RotationDegrees:F2}°）");

                Step(card, 300);
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees - 90f) < 0.01f, "最终必须到目标角");
            }
            finally { root.Free(); }
        }

        public void TestTap_跨重建接续_角度没变不凭空转()
        {
            var root = MakeRoot();
            var card = MakeCard(root);
            try
            {
                card.PrepareTappedRotation(true);
                card.BeginTappedRotationFrom(90f);   // 旧角度＝目标角
                Assert.IsFalse(card.IsRotatingTapped, "角度没变不得凭空转一次（否则每份快照都在抖）");

                card.BeginTappedRotationFrom(float.NaN);
                Assert.IsFalse(card.IsRotatingTapped, "旧姿态角度未知（NaN）时不得触发，保持原有瞬置行为");
            }
            finally { root.Free(); }
        }

        // ============================================================
        // S1 · 源码契约（顺序与唯一入口）
        // ============================================================

        public void TestTap_源码契约_排版三步顺序()
        {
            string src = Read("Script/UI/CardLayoutHelper.cs");
            Assert.IsFalse(string.IsNullOrEmpty(src), "必须能读到 CardLayoutHelper.cs");

            int prepare = src.IndexOf("&& tapUi.PrepareTappedRotation(isTapped)", System.StringComparison.Ordinal);
            int smooth = src.IndexOf("SetSmoothTarget(card, container, localPos)", System.StringComparison.Ordinal);
            int begin = src.IndexOf("if (tapRotation) ((CardUI)card).BeginTappedRotation();", System.StringComparison.Ordinal);
            int apply = src.IndexOf("CardMoveAnim.Apply(card);", System.StringComparison.Ordinal);

            // 源码契约必须锚在**代码行**上：`BeginTappedRotation` 在注释里也出现过一次，
            // 用裸类名会命中注释，用例就变成"注释一改就假红"的空断言。
            Assert.IsTrue(prepare > 0, "排版必须调用 PrepareTappedRotation");
            Assert.IsTrue(smooth > prepare,
                "① 写目标角必须排在 ② SetSmoothTarget 之前 —— 后者读的是目标姿态的 GlobalPosition");
            Assert.IsTrue(begin > smooth,
                "③ 回退起点必须排在 SetSmoothTarget 之后（提前回退会让目标位偏 pivot−R·pivot）");
            Assert.IsTrue(apply > begin,
                "回退必须排在 CardMoveAnim.Apply 之前（Apply 会把位置回跳到起点，之后才读就晚了）");

            // 裸写必须只剩「非 CardUI 的兜底」这一处，且必须带守卫：
            // 对 `CardUI` 生效的裸写会把瞬转写回来，绕过整套过渡。
            int rawWrites = 0;
            int at = 0;
            while ((at = src.IndexOf("card.RotationDegrees = isTapped", at, System.StringComparison.Ordinal)) >= 0)
            {
                rawWrites++;
                at += 10;
            }
            Assert.IsTrue(rawWrites == 1, $"旋转裸写只允许保留 1 处（秘社卡兜底），实得 {rawWrites}");
            Assert.IsTrue(src.Contains("if (!(card is CardUI)) card.RotationDegrees = isTapped"),
                "剩下那一处必须是「非 CardUI 兜底」分支，不得对 CardUI 生效");
        }

        public void TestTap_源码契约_容器硬锁位置处必须Snap()
        {
            // 这四处的位置由容器硬锁（牌库/墓地/堆叠/角标面板），旋转必须瞬置并且清掉推进态；
            // 裸写 `RotationDegrees` 会留下 `_rotActive`，`_Process` 下一帧又把角度拉回中间值。
            Assert.IsTrue(Read("Script/UI/DeckZone.cs").Contains("card.SnapRotation()"),
                "牌库卡必须走 SnapRotation（强制立置 + 清推进）");
            Assert.IsTrue(Read("Script/UI/GraveyardZone.cs").Contains("card.SnapRotation()"),
                "墓地卡必须走 SnapRotation");
            Assert.IsTrue(Read("Script/UI/StackEntryUI.cs").Contains("cardUI.SnapRotation()"),
                "堆叠卡必须走 SnapRotation");
            Assert.IsTrue(Read("Script/UI/CardBadgePeek.cs").Contains("ui.SnapRotation(90f)"),
                "角标面板内的横置小卡必须走 SnapRotation");

            Assert.IsFalse(Read("Script/UI/StackEntryUI.cs").Contains("cardUI.RotationDegrees = 0"),
                "堆叠内不得再裸写旋转");
            Assert.IsFalse(Read("Script/UI/CardBadgePeek.cs").Contains("ui.RotationDegrees = 90f"),
                "角标面板不得再裸写旋转");

            string ui = Read("Script/UI/CardUI.cs");
            Assert.IsTrue(ui.Contains("StepTappedRotation((float)delta)"),
                "`_Process` 必须驱动旋转推进，否则 Begin 之后角度永远不会变");
            Assert.IsTrue(ui.Contains("_rotCenterGoal + HoverOffset() + FlipOffset()"),
                "旋转期间必须按**视觉中心**归位（直接用目标 origin 会画出约 35px 的弧线）");
        }

        public void TestTap_源码契约_角度必须跟姿态一起跨重建()
        {
            string arena = Read("Script/UI/ArenaOl.cs");
            Assert.IsTrue(arena.Contains(
                    "new CardPose(ui.GlobalPosition, ui.IsFaceUp, VisualScaleOf(ui), ui.RotationDegrees, InvertedOf(ui))"),
                "起点姿态必须带上旧角度（与倒置位）—— 否则全量重建后横置永远被当成「首次排版」⇒ 瞬置");

            string move = Read("Script/UI/CardMoveAnim.cs");
            Assert.IsTrue(move.Contains("rotUi.BeginTappedRotationFrom(old.RotationDeg)"),
                "`ApplyAll` 必须把旧角度接到新节点上");
            Assert.IsTrue(move.Contains("public readonly float RotationDeg;"),
                "`CardPose` 必须承载旋转角（否则无处可带）");
        }

        public void TestTap_联机接续_起点视觉中心不得被换角挪走()
        {
            var root = MakeRoot();
            var card = MakeCard(root);
            try
            {
                // 场景还原（联机每份快照全量重建）：新节点先被**排版在目标姿态**（横置 90°），
                // 位置由排版写好；随后 `ApplyAll` 才把它接到旧角度上并回跳起点。
                var size = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT);
                card.Size = size;
                card.PivotOffset = size / 2f;
                card.Position = new Vector2(400, 300);
                card.PrepareTappedRotation(true);
                Assert.IsTrue(Mathf.Abs(card.RotationDegrees - 90f) < 0.01f, "前置：排版后停在目标角");

                var from = new Vector2(120, 640);   // 旧节点（0°）的 GlobalPosition
                Vector2 CenterOf(CardUI c) => c.GlobalPosition
                    + c.PivotOffset.Rotated(Mathf.DegToRad((float)c.RotationDegrees));

                // 正确顺序（修复后）：先换角，再钉原点
                card.BeginTappedRotationFrom(0f);
                card.GlobalPosition = from;
                float ok = CenterOf(card).DistanceTo(from + card.PivotOffset);
                Assert.IsTrue(ok < 0.5f,
                    $"先换角再钉原点时，起点视觉中心必须＝from+pivot（实偏 {ok:F1}px）");

                // 反向敏感度：修复前的顺序（先钉原点、再换角）必须明显跑偏，
                // 否则这条用例只是"跟着代码一起绿"，挡不住回退。
                card.SnapRotation(90f);
                card.GlobalPosition = from;
                card.BeginTappedRotationFrom(0f);
                float bad = CenterOf(card).DistanceTo(from + card.PivotOffset);
                Assert.IsTrue(bad > 100f,
                    $"先钉原点再换角必须出现约 188px 偏移（实得 {bad:F1}px）—— 本用例靠它证明判据不是空的");
            }
            finally { root.Free(); }
        }

        public void TestTap_源码契约_ApplyAll必须先换角再回跳起点()
        {
            string move = Read("Script/UI/CardMoveAnim.cs");
            Assert.IsFalse(string.IsNullOrEmpty(move), "必须能读到 CardMoveAnim.cs");

            int body = move.IndexOf("public static MoveAnimResult ApplyAll", System.StringComparison.Ordinal);
            Assert.IsTrue(body > 0, "必须能定位 ApplyAll");

            int rot = move.IndexOf("rotUi.BeginTappedRotationFrom(old.RotationDeg)", body, System.StringComparison.Ordinal);
            int apply = move.IndexOf("bool moved = ApplyAt(card, old.Pos, goal, flags, delay);", body, System.StringComparison.Ordinal);
            Assert.IsTrue(rot > 0 && apply > 0, "换角与 ApplyAt 两处调用都必须能定位");

            Assert.IsTrue(rot < apply,
                "换角必须排在 ApplyAt 之前 —— 反过来会把起点视觉中心挪走约 188px（真机读作\"从别处飘过来\"）");
        }

        public void TestFlight_不换面不得播压扁拉长()
        {
            var root = new Control { Name = "FlipSquashRoot", Size = new Vector2(1280, 720) };
            Host().AddChild(root);
            var layer = new CardFlyLayer();
            root.AddChild(layer);
            var plain = new Control { Size = new Vector2(140, 196), Name = "NoFlip" };
            root.AddChild(plain);
            var flipping = new Control { Size = new Vector2(140, 196), Name = "DoFlip" };
            root.AddChild(flipping);

            try
            {
                // 不换面：打出卡进堆叠（可见性没变，界面上一张正面卡飞到面板）
                Assert.IsTrue(layer.Adopt(plain, new Vector2(200, 600), new Vector2(600, 200), true, true),
                    "不换面的飞行必须能被接管");
                // 换面：洗回牌库（正 → 背），曲线本身必须没被改坏
                Assert.IsTrue(layer.Adopt(flipping, new Vector2(300, 600), new Vector2(700, 200), true, false),
                    "换面的飞行必须能被接管");

                // 【S1c】换面相位不再是"全程中点"：正→背属于**掩饰**，换面被安排在飞行后段
                // （`CardFlyLayer.FlipPhase`：0.65~1.0 才走完曲线）⇒ 必须推进到 ≈0.50s 才落在曲线中段。
                // 早期版本推进 0.33s 就断言"宽度已压缩"，在 S1c 之后那一刻相位还是 0（正常形态）。
                for (int i = 0; i < 30; i++) layer._Process(1.0 / 60.0);   // ≈0.50s / duration 0.55 ⇒ 相位≈0.74

                Assert.IsTrue(Mathf.Abs(plain.Scale.X - 1f) < 0.01f && Mathf.Abs(plain.Scale.Y - 1f) < 0.01f,
                    $"不换面的飞行不得被压扁/拉长（实得 {plain.Scale}）—— 会读成\"打出后翻了一次面\"");
                Assert.IsTrue(flipping.Scale.X < 0.95f,
                    $"真正换面的飞行必须保留宽度压缩（实得 {flipping.Scale.X:F2}）—— 否则翻面曲线被误删");
            }
            finally { root.Free(); }
        }

        // ============================================================
        // S5 · 错峰纯函数
        // ============================================================

        public void TestStagger_同锚点依次递推_异锚点不等待()
        {
            var used = new List<Vector2>();

            Assert.IsTrue(Mathf.Abs(CardFlyLayer.StaggerDelay(used, new Vector2(100, 100))) < 1e-4f,
                "第一张不等待");
            Assert.IsTrue(Mathf.Abs(CardFlyLayer.StaggerDelay(null, new Vector2(100, 100))) < 1e-4f,
                "空表不得等待");

            used.Add(new Vector2(100, 100));
            // 牌堆里的卡背按索引有 2~4px 错位，必须仍算"同一锚点"
            Assert.IsTrue(Mathf.Abs(CardFlyLayer.StaggerDelay(used, new Vector2(102, 98)) - CardFlyLayer.StaggerStep) < 1e-4f,
                $"同锚点第二张必须等一个步长（实得 {CardFlyLayer.StaggerDelay(used, new Vector2(102, 98))}）");

            used.Add(new Vector2(102, 98));
            Assert.IsTrue(Mathf.Abs(CardFlyLayer.StaggerDelay(used, new Vector2(99, 101)) - 2f * CardFlyLayer.StaggerStep) < 1e-4f,
                "同锚点第三张必须等两个步长");

            Assert.IsTrue(Mathf.Abs(CardFlyLayer.StaggerDelay(used, new Vector2(900, 500))) < 1e-4f,
                "不同锚点（各区域各飞各的）不得平白加等待");
        }

        public void TestStagger_飞行层延迟期间不可见_到点从起点出发()
        {
            var root = new Control { Name = "StaggerRoot", Size = new Vector2(1280, 720) };
            Host().AddChild(root);
            var layer = new CardFlyLayer();
            root.AddChild(layer);
            var card = new Control { Size = new Vector2(140, 196), Name = "FlyingCard" };
            root.AddChild(card);

            var from = new Vector2(120, 640);
            var to = new Vector2(640, 200);
            try
            {
                Assert.IsTrue(layer.Adopt(card, from, to, true, false,
                    CardFlyLayer.DefaultDuration, 1f, CardFlyLayer.StaggerStep),
                    "必须接管成功");
                Assert.IsFalse(card.Visible, "延迟期间必须不可见 —— 否则三张在起点叠成一坨");

                layer._Process(0.05);
                Assert.IsFalse(card.Visible, "未到点仍不可见");
                Assert.IsTrue(card.GlobalPosition.DistanceTo(from) < 0.5f, "延迟期间位置必须钉在起点");

                layer._Process(0.05);   // 累计 0.10 秒，正好到达起跑时刻
                Assert.IsTrue(card.Visible, "到点必须现身");
                Assert.IsTrue(card.GlobalPosition.DistanceTo(from) < 0.5f, "起跑时必须位于起点");
                // 下一帧已飞 10ms，按二次缓出和抬升检查实际位置。
                layer._Process(0.01);
                float t = 0.01f / CardFlyLayer.DefaultDuration;
                var expected = from.Lerp(to, t * (2f - t)) - new Vector2(0f, CardFlipAnim.Lift(t));
                Assert.IsTrue(card.GlobalPosition.DistanceTo(expected) < 0.5f, "延迟时间不得计入飞行进度");
                Assert.IsTrue(card.GlobalPosition.DistanceTo(to) > 400f, "此时应刚起步，远未到终点");
                Assert.IsTrue(layer.ActiveCount == 1, "此时仍在飞行中");
            }
            finally { root.Free(); }
        }

        public void TestStagger_无延迟时不隐藏_不改变原有行为()
        {
            var root = new Control { Name = "NoStaggerRoot", Size = new Vector2(1280, 720) };
            Host().AddChild(root);
            var layer = new CardFlyLayer();
            root.AddChild(layer);
            var card = new Control { Size = new Vector2(140, 196), Name = "SoloCard" };
            root.AddChild(card);

            try
            {
                Assert.IsTrue(layer.Adopt(card, new Vector2(100, 600), new Vector2(600, 200), true, false),
                    "默认参数必须保持原行为（不延迟）");
                Assert.IsTrue(card.Visible, "无延迟的接管必须立刻可见 —— 单张卡不该闪一下");
            }
            finally { root.Free(); }
        }
    }
}
