using System;
using System.IO;
using Godot;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【横置卡坐标偏移 · 2026-11-10】锁定「旋转 Control 的静止位重算」口径。
    ///
    /// 用户口径（第 N 次报障）：「横置卡有坐标偏移，每次引擎更新 / 渲染方式更新都会出现横置卡偏左」。
    /// 反复复发的根因不是某一次改错了，而是 `pivot − R·pivot` 这个枢轴补偿项在本工程里被**手算过三处**，
    /// 谁漏一处就复发一次，而竖置卡（0°）该项恒为 0 ⇒ 表现永远只有"横置卡偏"，
    /// 很容易被误判成"横置逻辑的问题"而不是"坐标换算的问题"。
    ///
    /// 本轮把它收敛成 `CardLayoutHelper.RestGlobalOrigin` 一个公式，并用本套件守门：
    ///   ① 公式在 0/90/180/270 四个姿态下都必须与 Godot 实测的 `GlobalPosition` 完全一致；
    ///   ② 反向证明"漏掉枢轴项"的旧写法**必然**偏（否则本套件没有守门意义）；
    ///   ③ 排版入口写的静止位必须是「视觉中心」，不能退回 `Position`；
    ///   ④ 源码契约：`SyncSmoothTargets` 不得再手写 `父变换 × local`。
    /// </summary>
    public class CardRotatedPoseTests : TestRunner
    {
        private static Node AttachForTest(Node node)
        {
            if (node == null) return null;
            var tree = Engine.GetMainLoop() as SceneTree;
            var host = GameManager.Instance != null
                       && GodotObject.IsInstanceValid(GameManager.Instance)
                ? (Node)GameManager.Instance
                : tree?.Root;
            if (host == null) return null;
            try { host.AddChild(node); } catch { return null; }
            return node.IsInsideTree() ? host : null;
        }

        private static void DetachForTest(Node host, Node node)
        {
            if (node == null || !GodotObject.IsInstanceValid(node)) return;
            if (host != null && node.GetParent() == host) host.RemoveChild(node);
            node.QueueFree();
        }

        /// <summary>造一个"已排好版"的旋转卡：容器在屏幕 (500,300)，卡在容器局部 (120,50)。</summary>
        private static Control MakeCard(Control parent, float rotationDeg)
        {
            var cardSize = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT);
            var c = new Control { Size = cardSize };
            c.PivotOffset = cardSize / 2f;
            c.RotationDegrees = rotationDeg;
            c.Position = new Vector2(120, 50);
            parent.AddChild(c);
            return c;
        }

        /// <summary>
        /// 核心公式：视觉中心 → 全局 origin，四姿态都必须等于 Godot 实测 `GlobalPosition`。
        /// 只要有人在公式里少写 `− R·pivot`（或用错角度），这条立刻红。
        /// </summary>
        public void Test静止位重算在四个姿态下都必须等于实测GlobalPosition()
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            Assert.IsNotNull(tree, "测试运行于 Godot 场景树内");

            var parent = new Control { Size = new Vector2(400, 240), Position = new Vector2(500, 300) };
            var host = AttachForTest(parent);
            Assert.IsNotNull(host, "容器必须进树（否则 GlobalPosition 退化为本地坐标）");

            // 视觉中心（容器局部）＝ Position + pivot，与旋转角无关
            Vector2 centerLocal = new Vector2(120, 50)
                                  + new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT) / 2f;

            foreach (float deg in new[] { 0f, 90f, 180f, 270f })
            {
                var card = MakeCard(parent, deg);
                Vector2 expect = card.GlobalPosition;
                Vector2 got = CardLayoutHelper.RestGlobalOrigin(card, parent, centerLocal, deg);
                Assert.IsTrue(got.DistanceTo(expect) < 0.01f,
                    $"{deg}° 姿态：静止位重算 {got} 必须等于实测 GlobalPosition {expect}（差 "
                    + Script.IO.WebSafeText.Float(got.DistanceTo(expect)) + "）");
                parent.RemoveChild(card);
                card.QueueFree();
            }

            DetachForTest(host, parent);
        }

        public void Test静止位重算包含卡片的区域缩放()
        {
            var scene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn");
            Assert.IsNotNull(scene);
            var parent = new Control { Size = new Vector2(400, 240), Position = new Vector2(500, 300) };
            var host = AttachForTest(parent);
            Assert.IsNotNull(host);
            try
            {
                var card = scene.Instantiate<CardUI>();
                parent.AddChild(card);
                card.SetRestVisualScale(CardZoneScaleAnim.AssetThumbScale);
                card.Position = new Vector2(120, 50);
                Vector2 center = card.Position + card.PivotOffset;
                foreach (float degrees in new[] { 0f, 90f, 180f, 270f })
                {
                    card.RotationDegrees = degrees;
                    var target = CardLayoutHelper.RestGlobalOrigin(card, parent, center, degrees);
                    Assert.IsTrue(target.IsEqualApprox(card.GlobalPosition),
                        "缩放卡的静止目标应与 Godot 控件的全局位置一致");
                }
            }
            finally { DetachForTest(host, parent); }
        }

        /// <summary>
        /// 反向验证：把枢轴项去掉（历史 bug 的写法）必须**明显偏**。
        /// 若这条也"相等"，说明上面那条其实没在守任何东西（同错同绿的典型陷阱）。
        /// </summary>
        public void Test反向_漏掉枢轴项的旧写法必然偏且偏移量符合推导()
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            Assert.IsNotNull(tree, "测试运行于 Godot 场景树内");

            var parent = new Control { Size = new Vector2(400, 240), Position = new Vector2(500, 300) };
            var host = AttachForTest(parent);
            Assert.IsNotNull(host, "容器必须进树");

            var card = MakeCard(parent, 90f);
            Vector2 pivot = card.PivotOffset;
            Vector2 pivotTerm = pivot - new Vector2(-pivot.Y, pivot.X);   // pivot − R(90°)·pivot
            Vector2 oldWay = parent.GetGlobalTransform() * card.Position;  // 历史写法的目标

            float diff = oldWay.DistanceTo(card.GlobalPosition);
            Assert.IsTrue(diff > 1f,
                "旧写法（父变换 × Position）必须与真实 GlobalPosition 明显不同；相等说明本用例失去了守门意义");
            Assert.IsTrue(oldWay.DistanceTo(card.GlobalPosition + Vector2.Zero) > 1f,
                "同上（显式保留可读性）");
            Assert.IsTrue(pivotTerm.Length() > 1f,
                "140×196 横置的枢轴项长度应约 170px，实际 "
                + Script.IO.WebSafeText.Float(pivotTerm.Length()));
            Assert.IsTrue(oldWay.DistanceTo(card.GlobalPosition) > pivotTerm.Length() - 1f,
                "旧写法的偏移量应约等于枢轴项长度（证明病灶就是这个被漏掉的项）");

            // 竖置卡对照：0° 时旧写法**不偏** —— 这正是"只有横置卡出问题"的原因
            var upright = MakeCard(parent, 0f);
            Vector2 oldUpright = parent.GetGlobalTransform() * upright.Position;
            Assert.IsTrue(oldUpright.DistanceTo(upright.GlobalPosition) < 0.01f,
                "0° 时枢轴项为 0 ⇒ 竖置卡不受影响（解释了为何报障永远是「横置卡偏」）");

            DetachForTest(host, parent);
        }

        /// <summary>
        /// 排版入口必须写「视觉中心 + 目标角」。若退回写 `Position`（历史 bug），横置卡立刻复发，
        /// 而 0° 的用例仍会全绿 —— 所以这条必须是源码契约，不能只靠行为断言。
        /// </summary>
        public void Test契约_排版入口记录的静止位必须是视觉中心且带目标角()
        {
            string src = StripCommentLines(Read("Script/UI/CardLayoutHelper.cs"));
            Assert.IsTrue(src.Contains("RestCenterLocal = new Vector2(visCenterX, visCenterY)"),
                "`PlaceCardInContainer` 必须把**视觉中心**写进静止位");
            Assert.IsTrue(src.Contains("RestRotationDeg = restUi.TargetRotationDeg"),
                "必须同时记排版**目标角**（不能用动画中的 `RotationDegrees`）");
            Assert.IsFalse(src.Contains("RestCenterLocal = localPos"),
                "静止位不得存 `Position`：漏掉枢轴项会让横置卡恒定偏移 (168,28)");
        }

        /// <summary>
        /// 源码契约：静止位重算只能走唯一公式。历史写法 `父变换 × local` 一旦回流，本用例必须红。
        /// </summary>
        public void Test契约_静止位重算不得手写父变换乘法()
        {
            string src = StripCommentLines(Read("Script/UI/ArenaOl.cs"));
            Assert.IsTrue(src.Contains("CardLayoutHelper.RestGlobalOrigin("),
                "`SyncSmoothTargets` 必须调用唯一公式 `CardLayoutHelper.RestGlobalOrigin`");
            Assert.IsFalse(src.Contains(".GetGlobalTransform() * rest"),
                "不得手写 `父变换 × 静止位`：该写法漏 `pivot − R·pivot`（横置卡偏移的病灶）");
        }

        // ==================== 源码读取助手（与其它契约测试同口径） ====================

        private static string Read(string rel)
        {
            using var f = Godot.FileAccess.Open("res://" + rel, Godot.FileAccess.ModeFlags.Read);
            return f?.GetAsText() ?? string.Empty;
        }

        /// <summary>剔除整行注释：`Contains("Foo()")` 会命中 `// Foo();`，把代码注释掉就假绿。</summary>
        private static string StripCommentLines(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new System.Text.StringBuilder(s.Length);
            using var sr = new StringReader(s);
            string line;
            while ((line = sr.ReadLine()) != null)
            {
                string t = line.TrimStart();
                if (t.StartsWith("//", StringComparison.Ordinal)) continue;
                if (t.StartsWith("///", StringComparison.Ordinal)) continue;
                sb.AppendLine(line);
            }
            return sb.ToString();
        }
    }
}
