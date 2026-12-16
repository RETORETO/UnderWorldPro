using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-10-21】悬浮表现的**区域策略表**与**浮层定位几何**契约。
    ///
    /// 背景（用户口径）：
    ///  ① "手牌悬浮放大的逻辑复用到其他地方" → 但**分区自定义**：手牌保持 1.18x + 上浮 28px，
    ///     场上/资产/秘社/地区改成"本体放大 + 整卡浮层并存"，牌库不响应（否则会弹出自己牌库的正面）；
    ///  ② "HOVER 区（角标/资产/墓地悬浮展开面板）里的卡也要能悬浮看完整卡面"。
    ///
    /// headless 下点不了 UI，故：
    ///  · 策略表与定位算式用**纯函数**直接断言（真实调用，不是文本匹配）；
    ///  · 接线/顺序类约束用源码文本锚点（与本仓 `UiPilePickTests` / `BadgePeekTests` 同一惯例）。
    /// </summary>
    public class CardHoverTests : TestRunner
    {
        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            return f.GetAsText();
        }

        // ============================================================
        // ① 策略表（纯函数）
        // ============================================================

        public void TestHover_区域策略表逐区域返回()
        {
            // 手牌：放大 + 上浮 + 浮层（往上弹，否则会掉出屏幕底部）
            var hand = CardHoverPolicy.For(CardZone.Hand, isHandContext: true, stackedMode: false);
            Assert.IsTrue(hand.Scale && hand.Preview, "手牌必须同时放大与弹浮层（用户口径：并存）");
            Assert.AreEqual(PreviewSide.Above, hand.Side, "手牌的浮层必须往上弹");
            Assert.IsTrue(hand.LiftPx > 0f, "手牌保留上浮");

            // 场上类：放大 + 浮层，但**不位移**（位移会压到相邻区域）
            foreach (var z in new[] { CardZone.AreaZone, CardZone.CouncilZone, CardZone.AttachedZone, CardZone.SealedZone })
            {
                var s = CardHoverPolicy.For(z, false, false);
                Assert.IsTrue(s.Scale && s.Preview, $"{z} 必须放大 + 浮层");
                Assert.AreEqual(0f, s.LiftPx, $"{z} 不得上浮（会压到相邻区域）");
                Assert.AreEqual(PreviewSide.Right, s.Side, $"{z} 浮层默认放右侧");
            }

            // 层叠类（资产 / 分数）：抬层 + 小幅放大 + 浮层
            foreach (var z in new[] { CardZone.AssetZone, CardZone.ScoreZone })
            {
                var s = CardHoverPolicy.For(z, false, true);
                Assert.IsTrue(s.Scale && s.RaiseZ && s.Preview, $"{z} 必须抬层 + 放大 + 浮层");
                Assert.IsTrue(s.ScaleMax < hand.ScaleMax, $"{z} 放大倍率应小于手牌（避免盖住邻卡）");
            }

            // 牌库：不响应（历史 bug：单机悬停牌库会弹出该牌正面，等于泄露牌序）
            var deck = CardHoverPolicy.For(CardZone.Deck, false, false);
            Assert.IsFalse(deck.Scale || deck.RaiseZ || deck.Preview, "牌库必须完全不响应");

            // 墓地 / 堆叠：只弹浮层（堆叠排布放大没有意义；堆叠区的卡 _Process 还被禁用）
            foreach (var z in new[] { CardZone.Graveyard, CardZone.Stack })
            {
                var s = CardHoverPolicy.For(z, false, false);
                Assert.IsTrue(s.Preview && !s.Scale, $"{z} 只弹浮层、不放大");
            }

            // 放逐区没有 UI，防御性不响应
            Assert.IsFalse(CardHoverPolicy.For(CardZone.Exiled, false, false).Preview, "放逐区不响应");
        }

        // ============================================================
        // ② 浮层定位（纯几何）
        // ============================================================

        public void TestHover_成员预览避开列表与父窗()
        {
            var viewport = new Vector2(1280, 720);
            var frame = new Vector2(260, 364);
            var anchor = new Rect2(1000, 218, 100, 140);
            var parent = new Rect2(620, 390, 620, 160);
            var child = new Rect2(640, 210, 620, 155);
            var placement = CardHoverPreview.PlaceOutsidePopover(anchor, frame, viewport, parent.Merge(child));
            Assert.AreEqual(frame, placement.Size, "左侧放得下时使用原尺寸");
            Assert.IsFalse(parent.Intersects(placement) || child.Intersects(placement));
            Assert.IsTrue(new Rect2(Vector2.Zero, viewport).Encloses(placement));

            var wide = new Rect2(10, 225, 1260, 265);
            var reduced = CardHoverPreview.PlaceOutsidePopover(anchor, frame, viewport, wide);
            Assert.IsTrue(reduced.HasArea() && reduced.Size.Y < frame.Y);
            Assert.IsFalse(wide.Intersects(reduced));
            Assert.IsFalse(CardHoverPreview.PlaceOutsidePopover(anchor, frame, viewport,
                new Rect2(Vector2.Zero, viewport)).HasArea());
        }

        public void Test任务牌悬浮始终横版并区分费用与赢取势力()
        {
            var template = ResourceLoader.Load<PlayerCardData>(
                "res://Cards/Data/PlayerCards/BH/BH059_peideluodecangshenchu.tres");
            Assert.IsNotNull(template);
            Assert.AreEqual(4, template.Cost);
            Assert.AreEqual(3, template.TaskRequiredPower);
            Assert.AreEqual(-1, TaskCardPresentation.QuarterTurn(new Vector2(560, 400), landscape: false));
            Assert.AreEqual(1, TaskCardPresentation.QuarterTurn(new Vector2(454, 634), landscape: true));

            var preview = new CardHoverPreview();
            var host = AttachForTest(preview);
            Assert.IsNotNull(host);
            try
            {
                var anchor = new Rect2(120, 100, 100, 140);
                var inst = new CardInstance(template, "task_hover_probe");
                preview.ShowFor(template, anchor, preview, PreviewSide.Right);
                Assert.IsTrue(preview.IsShowing && preview.FrameSize.X > preview.FrameSize.Y);
                bool hasSeparateValues = false;
                foreach (var child in preview.FindChildren("*", "Label", owned: false))
                    if (child is Label label && label.Text.Contains("打出费用 4") && label.Text.Contains("赢取势力 3"))
                        hasSeparateValues = true;
                Assert.IsTrue(hasSeparateValues);
                foreach (var zone in new[] { CardZone.Hand, CardZone.AreaZone, CardZone.ScoreZone })
                {
                    inst.CurrentZone = zone;
                    preview.ShowFor(inst, anchor, preview, PreviewSide.Right);
                    Assert.IsTrue(preview.IsShowing && preview.FrameSize.X > preview.FrameSize.Y, zone.ToString());
                }
            }
            finally
            {
                host.RemoveChild(preview);
                preview.Free();
            }
        }

        public void TestHover_浮层定位按矩形优先右侧翻左并钳制()
        {
            var vp = new Vector2(1920f, 1080f);
            var frame = new Vector2(260f, 364f);
            var card = new Rect2(new Vector2(800f, 400f), new Vector2(140f, 196f));

            // 空间充足：放右侧，x = 卡右边 + 12（旧的 `anchor.X + 110` 魔数已废）
            var right = CardHoverPreview.ComputeFramePosition(card, frame, vp, PreviewSide.Right);
            Assert.IsTrue(Mathf.IsEqualApprox(right.X, 800f + 140f + 12f), $"右侧定位 x={right.X}，期望 {800f + 140f + 12f}");
            Assert.IsFalse(Mathf.IsEqualApprox(right.X, card.Position.X + 110f), "不得再退回旧的 +110 魔数");

            // 靠右边缘：翻到左侧
            var edgeCard = new Rect2(new Vector2(1700f, 400f), new Vector2(140f, 196f));
            var flipped = CardHoverPreview.ComputeFramePosition(edgeCard, frame, vp, PreviewSide.Right);
            Assert.IsTrue(flipped.X < edgeCard.Position.X, $"右侧放不下时必须翻到左边（实得 x={flipped.X}）");

            // 上方（手牌）：底边贴卡顶 - 12，且水平与卡居中对齐
            var above = CardHoverPreview.ComputeFramePosition(card, frame, vp, PreviewSide.Above);
            Assert.IsTrue(Mathf.IsEqualApprox(above.Y + frame.Y, card.Position.Y - 12f),
                $"Above 的浮层底边应贴卡顶上方 12px（实得 {above.Y + frame.Y}）");
            Assert.IsTrue(Mathf.Abs((above.X + frame.X / 2f) - (card.Position.X + card.Size.X / 2f)) < 0.5f,
                "Above 必须与卡水平居中对齐");

            // 贴顶：钳进视口（不得出现负坐标）
            var topCard = new Rect2(new Vector2(800f, 10f), new Vector2(140f, 196f));
            var clamped = CardHoverPreview.ComputeFramePosition(topCard, frame, vp, PreviewSide.Above);
            Assert.IsTrue(clamped.Y >= 8f, $"贴顶时必须钳进视口（实得 {clamped.Y}）");
        }

        // ============================================================
        // ②b 【2026-11-20·用户口径】滚轮缩放：共享比例 + 2/3 屏高上限
        // ============================================================

        /// <summary>
        /// 缩放是**全进程共享**的一份比例（"放大任何一张卡UI，统一放大所有UI"），
        /// 且上限＝视口高度的 2/3：一直往上滚必须停在上限，不能把战场盖死。
        /// 直接打真实的 `NudgeZoom/MaxUserZoom`（不是读源码字面量）。
        /// </summary>
        public void TestHover_滚轮缩放统一且不超过三分之二屏高()
        {
            try
            {
                CardHoverPreview.ResetUserZoom();
                Assert.IsTrue(Mathf.Abs(CardHoverPreview.UserZoom - 1f) < 0.001f, "默认缩放应为 1（原尺寸）");

                float max = CardHoverPreview.MaxUserZoom(1080f);
                Assert.IsTrue(max > 1.5f && max < 2.1f,
                    $"1080 屏按 2/3 屏高折算，364 高的浮层应能放到 ≈1.98（实际 {max}）");

                for (int i = 0; i < 40; i++) CardHoverPreview.NudgeZoom(+1, 1080f);
                Assert.IsTrue(Mathf.Abs(CardHoverPreview.UserZoom - max) < 0.01f,
                    $"连续放大必须停在上限（实际 {CardHoverPreview.UserZoom}，上限 {max}）");
                Assert.IsTrue(364f * CardHoverPreview.UserZoom <= 1080f * CardHoverPreview.MaxViewportFraction + 0.5f,
                    "浮层高度不得超过视口 2/3");

                for (int i = 0; i < 80; i++) CardHoverPreview.NudgeZoom(-1, 1080f);
                Assert.IsTrue(CardHoverPreview.UserZoom >= 0.59f,
                    $"缩放下限应停在 0.6（再小看不清卡面），实际 {CardHoverPreview.UserZoom}");
                Assert.IsTrue(CardHoverPreview.UserZoom < 1f, "向下滚必须真的变小");

                // 小视口：上限不得低于 1（否则正常尺寸会被判成越界、反而缩得更小）
                Assert.IsTrue(CardHoverPreview.MaxUserZoom(300f) >= 1f - 0.001f, "小视口下上限不得低于 1");

                // 没变化时不假装消费（避免吃掉列表滚动）
                CardHoverPreview.ResetUserZoom();
                Assert.IsFalse(CardHoverPreview.NudgeZoom(0, 1080f), "0 档不应产生变化");
            }
            finally { CardHoverPreview.ResetUserZoom(); }
        }

        /// <summary>滚轮必须由视图层转发进浮层（浮层 `MouseFilter=Ignore` 自己收不到），
        /// 且 PM 面板/角标浮窗上的滚轮要让给它们自己的滚动条。</summary>
        public void TestHover_滚轮由视图转发且不抢面板滚动()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsTrue(ol.Contains("CardHoverPreview.TryHandleWheel(zoomMb.ButtonIndex, GetViewportRect().Size.Y)"),
                "战场 _Input 必须把滚轮转给浮层缩放");
            Assert.IsTrue(ol.Contains("!PmPadCoversPoint(zoomMb.GlobalPosition)"),
                "落点在 PM 面板上时不得缩放（面板要滚指令列表）");

            string deck = Read("Script/UI/DeckBuilder.cs");
            Assert.IsTrue(deck.Contains("CardHoverPreview.TryHandleWheel(wheel.ButtonIndex, GetViewportRect().Size.Y)"),
                "组卡界面的卡图悬浮也要支持滚轮缩放（同一份共享比例）");
        }

        // ============================================================
        // ②c 【2026-11-20 二修·用户报障「滚轮放大无效」】浮层自己吃滚轮
        //
        // 一修只让两个视图转发 ⇒ 检视窗/选卡窗/多选窗/调查窗/触发排序窗/角标成员浮层
        // 全都没有转发者，滚轮永远到不了缩放。现在改为浮层 `_Input` 自收（`Node._Input` 与
        // `MouseFilter` 无关，Ignore 也收得到），并加两条让位：滚动列表优先、同一 notch 只算一次。
        // ============================================================

        private static Node AttachForTest(Node node)
        {
            if (node == null) return null;
            var host = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                ? (Node)GameManager.Instance
                : (Engine.GetMainLoop() as SceneTree)?.Root;
            if (host == null) return null;
            host.AddChild(node);
            return node.IsInsideTree() ? host : null;
        }

        private static InputEventMouseButton Wheel(MouseButton b)
            => new() { ButtonIndex = b, Pressed = true, Position = new Vector2(600f, 500f), GlobalPosition = new Vector2(600f, 500f) };

        /// <summary>
        /// 【2026-11-22】滚轮缩放现在要多一道门槛：指针在同一张卡上**静止 ≥ 2s** 才接管
        /// （`WheelZoomDwellMs`）。headless 拿不到真实鼠标位置与真实时间，故直接喂
        /// （指针, 时刻）两帧：先起算，再跨过门槛。
        /// </summary>
        private static void ArmWheelZoom(CardHoverPreview preview, Vector2 pointer)
        {
            preview.TickWheelZoomDwellAt(pointer, 1000ul);
            preview.TickWheelZoomDwellAt(pointer, 1000ul + (ulong)CardHoverPreview.WheelZoomDwellMs + 50ul);
            Assert.IsTrue(preview.WheelZoomArmed,
                $"停留满 {CardHoverPreview.WheelZoomDwellMs}ms 后滚轮必须已被接管（测试前提）");
        }

        /// <summary>真事件：浮层自己收到滚轮 ⇒ 共享比例变化、浮层尺寸跟着变；同一枚事件只算一格。</summary>
        public void TestHover_浮层自己收滚轮并放大()
        {
            CardHoverPreview.ResetUserZoom();
            CardHoverPreview.ResetWheelRoutingForTest();
            var preview = new CardHoverPreview();
            var host = AttachForTest(preview);
            Assert.IsNotNull(host, "浮层要入树才有 `_Ready` 里的子节点");
            try
            {
                var data = ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/BH/BH001_xunilangyouzhe.tres");
                Assert.IsNotNull(data, "卡模板必须可加载");
                preview.ShowFor(data, new Rect2(400f, 400f, 140f, 196f), null, PreviewSide.Right);
                Assert.IsTrue(preview.IsShowing, "浮层应已显示");
                float h0 = preview.FrameSize.Y;

                ArmWheelZoom(preview, new Vector2(600f, 500f));   // 先满足"同卡静止 2s"的门槛

                var ev = Wheel(MouseButton.WheelUp);
                preview._Input(ev);
                float z1 = CardHoverPreview.UserZoom;
                Assert.IsTrue(z1 > 1f, $"浮层必须自己把滚轮变成放大（实际 {z1}）");
                Assert.IsTrue(preview.FrameSize.Y > h0, $"浮层实际高度必须跟着变大（{h0} → {preview.FrameSize.Y}）");

                // 同一枚事件被第 2 个实例（战场 + 窗口自带）再看到时不得再滚一格
                var second = new CardHoverPreview();
                var host2 = AttachForTest(second);
                try
                {
                    second.ShowFor(data, new Rect2(400f, 400f, 140f, 196f), null, PreviewSide.Right);
                    ArmWheelZoom(second, new Vector2(600f, 500f));
                    second._Input(ev);
                    Assert.IsTrue(Mathf.Abs(CardHoverPreview.UserZoom - z1) < 1e-4f,
                        $"同一 notch 只算一格（实际 {CardHoverPreview.UserZoom}，期望 {z1}）");
                }
                finally
                {
                    if (host2 != null && second.GetParent() == host2) host2.RemoveChild(second);
                    second.Free();
                }

                // 新的一枚事件 ⇒ 再滚一格
                preview._Input(Wheel(MouseButton.WheelUp));
                Assert.IsTrue(CardHoverPreview.UserZoom > z1, "下一格滚轮必须继续放大");

                // 走**真实输入管线**（`Viewport.PushInput`）也必须生效：浮层 `MouseFilter=Ignore`，
                // 这条路径证明"不靠 GUI 命中、也不靠某个视图转发"也能缩放到。
                float before = CardHoverPreview.UserZoom;
                preview.GetViewport().PushInput(Wheel(MouseButton.WheelUp), true);
                Assert.IsTrue(CardHoverPreview.UserZoom > before,
                    $"经 Viewport.PushInput 的滚轮也必须放大（{before} → {CardHoverPreview.UserZoom}）");
            }
            finally
            {
                if (host != null && preview.GetParent() == host) host.RemoveChild(preview);
                preview.Free();
                CardHoverPreview.ResetUserZoom();
            }
        }

        /// <summary>
        /// 【2026-11-22·用户报障「鼠标路过卡上就把列表滚动吃掉」】门禁本体：
        ///  ① 浮层刚弹出、指针停留不足 2s ⇒ 滚轮**一格都不许吃**（`_Input` 不缩放、`TryHandleWheel` 返回 false）；
        ///  ② 指针在卡上**移动**（漂移超容差）⇒ 计时重置，再滚还是不吃；
        ///  ③ 指针移出卡与浮层 ⇒ 计时作废，回到卡上要重新攒满 2s；
        ///  ④ 攒满 2s ⇒ 才接管。
        /// 反向验证：把 `_Input` / `TryHandleWheel` 里的门槛去掉 ⇒ ①②③ 全红。
        /// </summary>
        public void TestHover_停留不足两秒滚轮必须放行()
        {
            CardHoverPreview.ResetUserZoom();
            CardHoverPreview.ResetWheelRoutingForTest();
            var preview = new CardHoverPreview();
            var host = AttachForTest(preview);
            Assert.IsNotNull(host, "浮层要入树才有 `_Ready` 里的子节点");
            try
            {
                var data = ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/BH/BH001_xunilangyouzhe.tres");
                Assert.IsNotNull(data, "卡模板必须可加载");
                preview.ShowFor(data, new Rect2(400f, 400f, 140f, 196f), null, PreviewSide.Right);
                Assert.IsTrue(preview.IsShowing, "浮层应已显示");

                var onCard = new Vector2(470f, 470f);     // 落在被悬浮卡的矩形内

                // ① 刚弹出：连 1 秒都不到 ⇒ 未接管，滚轮原样放行
                preview.TickWheelZoomDwellAt(onCard, 1000ul);
                preview.TickWheelZoomDwellAt(onCard, 1900ul);
                Assert.IsFalse(preview.WheelZoomArmed, "停留不足 2s 不得接管滚轮");
                Assert.IsFalse(CardHoverPreview.TryHandleWheel(MouseButton.WheelUp, 1080f),
                    "指针刚落在卡上时，视图转发的滚轮必须放行给列表");
                preview._Input(Wheel(MouseButton.WheelUp));
                Assert.IsTrue(Mathf.Abs(CardHoverPreview.UserZoom - 1f) < 1e-4f,
                    $"停留不足 2s 时滚轮不得改变缩放（实际 {CardHoverPreview.UserZoom}）");

                // ② 指针在卡上移动（漂移超容差）⇒ 计时重置，仍然不接管
                preview.TickWheelZoomDwellAt(onCard + new Vector2(60f, 0f), 2000ul);
                preview.TickWheelZoomDwellAt(onCard + new Vector2(60f, 0f), 3500ul);
                Assert.IsFalse(preview.WheelZoomArmed,
                    "指针一直在动（漂移超容差）时不得接管滚轮（3500 - 2000 < 2s）");

                // ③ 指针离开卡与浮层 ⇒ 计时作废；回来要重新攒满 2s
                var outside = new Vector2(60f, 60f);
                Assert.IsFalse(preview.WheelZoomZoneContains(outside), "测试前提：该点必须在卡与浮层之外");
                preview.TickWheelZoomDwellAt(outside, 3600ul);
                Assert.IsFalse(preview.WheelZoomArmed, "指针离开后必须解除接管");
                preview.TickWheelZoomDwellAt(onCard, 3800ul);
                preview.TickWheelZoomDwellAt(onCard, 4800ul);
                Assert.IsFalse(preview.WheelZoomArmed, "回到卡上要重新攒满 2s（4800 - 3800 < 2s）");

                // ④ 攒满 2s ⇒ 接管，滚轮才归缩放
                preview.TickWheelZoomDwellAt(onCard, 5900ul);
                Assert.IsTrue(preview.WheelZoomArmed, "同卡静止满 2s 必须接管滚轮");
                Assert.IsTrue(CardHoverPreview.TryHandleWheel(MouseButton.WheelUp, 1080f),
                    "接管后视图转发的滚轮必须被消费");
                Assert.IsTrue(CardHoverPreview.UserZoom > 1f, "接管后滚轮应放大整卡");
            }
            finally
            {
                if (host != null && preview.GetParent() == host) host.RemoveChild(preview);
                preview.Free();
                CardHoverPreview.ResetUserZoom();
            }
        }

        /// <summary>指针在滚动列表里时滚轮必须让给列表（否则 PM 面板滚不了指令、角标面板滚不动横向条）。</summary>
        public void TestHover_滚轮让给滚动列表()
        {
            var scroll = new ScrollContainer();
            var inner = new Control { Name = "Inner" };
            scroll.AddChild(inner);
            var host = AttachForTest(scroll);
            Assert.IsNotNull(host, "ScrollContainer 需入树");
            try
            {
                Assert.IsTrue(CardHoverPreview.WheelBelongsToScroller(inner),
                    "滚动容器**内部**的控件上滚轮应归列表（逐级上溯父链）");
                Assert.IsTrue(CardHoverPreview.WheelBelongsToScroller(scroll), "滚动容器自己也算");
                var plain = new Control();
                try { Assert.IsFalse(CardHoverPreview.WheelBelongsToScroller(plain),
                    "普通控件不抢占滚轮（否则浮层缩放永远轮不到）"); }
                finally { plain.Free(); }
                Assert.IsFalse(CardHoverPreview.WheelBelongsToScroller(null), "空指针不得当成滚动列表");
            }
            finally
            {
                if (host != null && scroll.GetParent() == host) host.RemoveChild(scroll);
                scroll.Free();
            }
        }

        // ============================================================
        // ②d 【2026-11-20·用户报障】"鼠标离开卡片UI直接关闭悬浮区，即使鼠标在悬浮区上也关闭"
        //
        // 只修**卡片UI 的单卡悬浮窗**（`CardPreviewBus` 驱动的那一层）：
        //  ① 指针已在浮层上 ⇒ 卡的 `MouseExited` 不关浮层；
        //  ② 卡↔浮层之间有 12px 空隙（`ComputeFramePosition` 的 `Gap`）⇒ 过桥宽限；
        //  ③ 指针离开浮层且没回原卡 ⇒ 才关。
        // 封印卡/附属卡/资产区/墓地 的 HOVER 面板是 `CardBadgePeek`，成员浮层走 `ShowFor` 直连、
        // 不经过总线 ⇒ 这一层的开合语义**逐字未变**（见本段最后一条用例）。
        // ============================================================

        /// <summary>指针停在浮层上时，归属卡被移出**不得**关闭浮层；指针再离开浮层才关。</summary>
        public void TestHover_指针停在浮层上时卡离开也不关闭()
        {
            CardHoverPreview.ResetUserZoom();
            var preview = new CardHoverPreview { KeepOpenWhilePointerInside = true };
            var host = AttachForTest(preview);
            Assert.IsNotNull(host, "浮层要入树才有 `_Ready` 里的子节点");
            try
            {
                var data = ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/BH/BH001_xunilangyouzhe.tres");
                Assert.IsNotNull(data, "卡模板必须可加载");
                var anchor = new Rect2(new Vector2(400f, 300f), new Vector2(140f, 196f));
                preview.ShowFor(data, anchor, new object(), PreviewSide.Right);
                Assert.IsTrue(preview.IsShowing, "浮层应已显示");

                var frame = preview.GetFrameGlobalRect();
                Assert.IsTrue(frame.Size.X > 1f && frame.Size.Y > 1f, $"浮层矩形必须有尺寸（实得 {frame.Size}）");
                var onFrame = frame.GetCenter();
                Assert.IsTrue(preview.ContainsGlobalPoint(onFrame), "浮层中心必须算作「指针在浮层上」");

                // ① 卡被移出（正常路径＝`MouseExited` → `CardPreviewBus.EndHover`），但指针在浮层上
                Assert.IsTrue(preview.TryHoldOnPointerExitAt(onFrame, 1000ul),
                    "指针在浮层上时，卡离开必须挂起关闭（返回 true 就是「这次别关」）");
                Assert.IsTrue(preview.IsShowing, "指针在浮层上时，卡离开不得关闭浮层");

                // 每帧轮询在浮层上继续钉住（滚轮放大、细看卡面都发生在这段时间）
                preview.TickPointerHoldAt(onFrame, 1200ul);
                Assert.IsTrue(preview.IsShowing, "指针仍在浮层上：每帧轮询不得关闭");

                // ③ 指针离开浮层、也没回原卡 ⇒ 关
                var outside = frame.End + new Vector2(64f, 64f);
                Assert.IsFalse(frame.Grow(8f).HasPoint(outside), "测试前提：该点必须在浮层外");
                Assert.IsFalse(anchor.Grow(8f).HasPoint(outside), "测试前提：该点必须在原卡外");
                preview.TickPointerHoldAt(outside, 1400ul);
                Assert.IsFalse(preview.IsShowing, "指针离开浮层且不在原卡上 ⇒ 必须关闭");
            }
            finally
            {
                if (host != null && preview.GetParent() == host) host.RemoveChild(preview);
                preview.Free();
                CardHoverPreview.ResetUserZoom();
            }
        }

        /// <summary>鼠标从卡面滑向浮层要穿过 12px 空隙 ⇒ 宽限期内不许关，超时才关。</summary>
        public void TestHover_卡与浮层之间的空隙有过桥宽限()
        {
            var preview = new CardHoverPreview { KeepOpenWhilePointerInside = true };
            var host = AttachForTest(preview);
            Assert.IsNotNull(host, "浮层要入树");
            try
            {
                var data = ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/BH/BH001_xunilangyouzhe.tres");
                var anchor = new Rect2(new Vector2(400f, 300f), new Vector2(140f, 196f));
                preview.ShowFor(data, anchor, new object(), PreviewSide.Right);

                var frame = preview.GetFrameGlobalRect();
                // 卡右缘与浮层左缘之间那 12px 的空隙（右侧放不下时浮层会翻到左边，两个方向都要认）
                bool frameOnRight = frame.Position.X >= anchor.End.X - 0.5f;
                float leftEdge = frameOnRight ? anchor.End.X : frame.End.X;
                float rightEdge = frameOnRight ? frame.Position.X : anchor.Position.X;
                Assert.IsTrue(rightEdge - leftEdge > 1f,
                    $"测试前提：卡与浮层之间必须有空隙（anchor={anchor} frame={frame}）");
                var gap = new Vector2(frameOnRight ? anchor.End.X + 2f : anchor.Position.X - 2f,
                    frame.GetCenter().Y);
                Assert.IsFalse(preview.ContainsGlobalPoint(gap),
                    $"测试前提：空隙点不在浮层上（gap={gap} frame={frame}）");

                const ulong t0 = 5000ul;
                Assert.IsTrue(preview.TryHoldOnPointerExitAt(gap, t0), "空隙里必须挂起关闭（给过桥时间）");
                Assert.IsTrue(preview.IsShowing, "刚离开卡面时不得立刻关");

                preview.TickPointerHoldAt(gap, t0 + CardHoverPreview.PointerHoldGraceMs - 1);
                Assert.IsTrue(preview.IsShowing,
                    $"宽限 {CardHoverPreview.PointerHoldGraceMs}ms 内不得关（鼠标还在过桥）");

                preview.TickPointerHoldAt(gap, t0 + CardHoverPreview.PointerHoldGraceMs + 1);
                Assert.IsFalse(preview.IsShowing, "宽限超时且仍未到浮层上 ⇒ 必须关闭");
            }
            finally
            {
                if (host != null && preview.GetParent() == host) host.RemoveChild(preview);
                preview.Free();
            }
        }

        /// <summary>钉住之后指针又滑**回原卡**上：不关（`MouseEntered` 会重弹，这里先兜一层防闪）。</summary>
        public void TestHover_钉住后滑回原卡不关闭()
        {
            var preview = new CardHoverPreview { KeepOpenWhilePointerInside = true };
            var host = AttachForTest(preview);
            Assert.IsNotNull(host, "浮层要入树");
            try
            {
                var data = ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/BH/BH001_xunilangyouzhe.tres");
                var anchor = new Rect2(new Vector2(400f, 300f), new Vector2(140f, 196f));
                preview.ShowFor(data, anchor, new object(), PreviewSide.Right);

                var onFrame = preview.GetFrameGlobalRect().GetCenter();
                preview.TryHoldOnPointerExitAt(onFrame, 1000ul);
                Assert.IsTrue(preview.IsShowing, "先在浮层上钉住");

                preview.TickPointerHoldAt(anchor.GetCenter(), 1100ul);
                Assert.IsTrue(preview.IsShowing, "滑回原卡上不得关闭（否则会与 MouseEntered 重弹互相闪断）");
            }
            finally
            {
                if (host != null && preview.GetParent() == host) host.RemoveChild(preview);
                preview.Free();
            }
        }

        /// <summary>没开这个开关的浮层（`CardBadgePeek` 成员浮层、组卡界面、模板直连）行为不变：
        /// `TryHoldOnPointerExit` 直接返回 false ⇒ 调用方照旧立即关闭。</summary>
        public void TestHover_未开启保持的浮层照旧立即关闭()
        {
            var preview = new CardHoverPreview();
            var host = AttachForTest(preview);
            Assert.IsNotNull(host, "浮层要入树");
            try
            {
                Assert.IsFalse(preview.KeepOpenWhilePointerInside, "默认必须是关闭（只有总线驱动的那层才开）");
                var data = ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/BH/BH001_xunilangyouzhe.tres");
                preview.ShowFor(data, new Rect2(400f, 300f, 140f, 196f), null, PreviewSide.Right);
                Assert.IsTrue(preview.IsShowing, "浮层应已显示");

                Assert.IsFalse(preview.TryHoldOnPointerExitAt(preview.GetFrameGlobalRect().GetCenter(), 1000ul),
                    "未开启保持时不得挂起（调用方据此立即关闭）");
            }
            finally
            {
                if (host != null && preview.GetParent() == host) host.RemoveChild(preview);
                preview.Free();
            }
        }

        /// <summary>接线：总线给单卡浮层打开保持；`CardBadgePeek` 的 HOVER 面板一个字都不许改。</summary>
        public void TestHover_只有总线驱动的单卡浮层开启指针保持()
        {
            string bus = Read("Script/UI/CardPreviewBus.cs");
            Assert.IsTrue(bus.Contains("overlay.KeepOpenWhilePointerInside = true;"),
                "总线必须在两条 Request 路径上给浮层打开「指针保持」");
            int req = bus.IndexOf("overlay.KeepOpenWhilePointerInside = true;", System.StringComparison.Ordinal);
            Assert.IsTrue(req > 0, "找不到打开的接线");
            int req2 = bus.IndexOf("overlay.KeepOpenWhilePointerInside = true;",
                req + 1, System.StringComparison.Ordinal);
            Assert.IsTrue(req2 > req, "两条 Request 路径（实例 / 模板）都必须打开");
            Assert.IsTrue(bus.Contains("overlay.TryHoldOnPointerExit()"),
                "EndHover 必须先问「指针是否还在浮层上」，再决定关不关");
            Assert.IsTrue(bus.IndexOf("overlay.TryHoldOnPointerExit()", System.StringComparison.Ordinal)
                          < bus.IndexOf("overlay.HidePreview();", System.StringComparison.Ordinal),
                "顺序不得颠倒：先挂起判断、后 HidePreview");

            // 封印/附属/资产区/墓地 的 HOVER 面板：成员浮层直连 ShowFor，一个字都没改
            string peek = Read("Script/UI/CardBadgePeek.cs");
            Assert.IsFalse(peek.Contains("KeepOpenWhilePointerInside"),
                "CardBadgePeek 的成员浮层不得接入指针保持（它有自己的一套轮询＋宽限）");
            Assert.IsTrue(peek.Contains("_memberPreview.ShowFor("),
                "成员浮层仍必须走 ShowFor 直连（不经总线 ⇒ 不会被打开保持）");
        }

        /// <summary>
        /// 端到端接线：真走总线（`RequestHover` → `EndHover`）。
        /// 关键回归：指针**不在浮层附近**时必须立刻关 —— 允许"停留"不等于允许"留一张过期卡面"。
        /// （LC001 授权撤销后仍显示旧顶牌就是这条的反例，见 `GuiInputSmokeTests` 的 4B33DB9CDF。）
        /// </summary>
        public void TestHover_总线接线_指针远离浮层时立即关闭()
        {
            var preview = new CardHoverPreview { Name = "TestHoverOverlay" };
            var host = AttachForTest(preview);
            Assert.IsNotNull(host, "浮层要入树");
            var owner = new Control { Name = "FakeCardOwner" };
            host.AddChild(owner);
            CardHoverPreview.ResetUserZoom();
            try
            {
                var data = ResourceLoader.Load<PlayerCardData>("res://Cards/Data/PlayerCards/BH/BH001_xunilangyouzhe.tres");
                CardPreviewBus.Overlay = preview;
                CardPreviewBus.RequestHover(owner, data, new Rect2(400f, 300f, 140f, 196f), PreviewSide.Right);
                Assert.IsTrue(preview.IsShowing, "总线请求后浮层应已显示");
                Assert.IsTrue(preview.KeepOpenWhilePointerInside,
                    "总线驱动的单卡悬浮窗必须自动打开「指针保持」");

                // 归属卡移出（真实调用路径）。headless 的鼠标不在浮层边上 ⇒ 必须立刻收
                var frame = preview.GetFrameGlobalRect();
                Assert.IsFalse(frame.Grow(28f).HasPoint(preview.GetGlobalMousePosition()),
                    "测试前提：headless 的鼠标不在浮层边缘带里");
                CardPreviewBus.EndHover(owner);
                Assert.IsFalse(preview.IsShowing,
                    "指针不在浮层附近 ⇒ 归属卡移出必须立即关闭（不得留过期卡面）");
            }
            finally
            {
                CardPreviewBus.Detach(preview);
                if (owner.GetParent() == host) host.RemoveChild(owner);
                owner.Free();
                if (host != null && preview.GetParent() == host) host.RemoveChild(preview);
                preview.Free();
                CardHoverPreview.ResetUserZoom();
            }
        }

        // ============================================================
        // ③ 归属校验（源码契约）
        // ============================================================

        public void TestHover_归属校验忽略过期的EndHover()
        {
            string bus = Read("Script/UI/CardPreviewBus.cs");
            Assert.IsFalse(string.IsNullOrEmpty(bus), "必须能读到 CardPreviewBus.cs");
            Assert.IsTrue(bus.Contains("ReferenceEquals(overlay.CurrentOwner, owner)"),
                "EndHover 必须做归属引用比对（否则快速切卡会把新浮层关掉）");
            Assert.IsTrue(bus.Contains("public static void EndHover(object owner)"),
                "必须提供 owner 版的 EndHover");

            string preview = Read("Script/UI/CardHoverPreview.cs");
            Assert.IsTrue(preview.Contains("public object CurrentOwner"),
                "浮层必须记录归属者（模板直连路径没有实例，不能靠实例比对）");
            Assert.IsTrue(preview.Contains("CurrentOwner = owner;"), "ShowFor(owner) 必须写入归属者");
            Assert.IsTrue(preview.Contains("CurrentOwner = null;"), "HidePreview 必须清空归属者");
        }

        // ============================================================
        // ④ HOVER 面板内的成员浮层（源码契约）
        // ============================================================

        public void TestHover_面板内浮层自持且不改内层MouseFilter()
        {
            string peek = Read("Script/UI/CardBadgePeek.cs");
            Assert.IsFalse(string.IsNullOrEmpty(peek), "必须能读到 CardBadgePeek.cs");

            // 自持浮层：走总线会被自己声明的独占挡掉（自锁）
            Assert.IsTrue(peek.Contains("_memberPreview"), "面板必须自持一个 CardHoverPreview");
            Assert.IsTrue(peek.Contains("BadgeMemberPreview"),
                "成员浮层的节点名不能叫 CardHoverPreview（会被总线 ResolveOverlay 误认）");
            Assert.IsFalse(peek.Contains("CardPreviewBus.RequestHover"),
                "面板内浮层不得走总线（会被自己 ClaimExclusive 挡掉）");

            // 历史事故的红线：内层卡必须继续 Ignore，命中由 slot 收
            Assert.IsTrue(peek.Contains("slot.GuiInput += ev => HandleMemberInput"),
                "命中槽必须自己收鼠标（不能改回让 CardUI 收）");
            Assert.IsTrue(peek.Contains("ui.MouseFilter = MouseFilterEnum.Ignore"),
                "内层 CardUI 必须保持 Ignore（改回 Stop 会重演『点一下就关窗』）");

            // 几何轮询（事件驱动会因 ScrollContainer 滚动与浮层 Ignore 必然闪断）
            Assert.IsTrue(peek.Contains("public void TickMemberHover("), "必须提供每帧几何轮询入口");
            Assert.IsTrue(peek.Contains("MemberHoverGraceMs"), "必须有 slot→浮层 的过渡宽限");
        }

        public void TestHover_面板域包含成员浮层矩形()
        {
            string peek = Read("Script/UI/CardBadgePeek.cs");
            // 不把浮层矩形并进"面板域"，鼠标停在浮层上 0.25s 后面板会连浮层一起收起（闪断根因）
            Assert.IsTrue(peek.Contains("_memberPreview.GetFrameGlobalRect()"),
                "ContainsGlobalPoint 必须并上成员浮层矩形");
            Assert.IsTrue(peek.Contains("CardPreviewBus.ReleaseExclusive(ExclusiveTag)"),
                "HideNow 必须释放独占，否则面板关掉后战场悬浮永久失效");
        }

        public void TestHover_两个视图都在tick里驱动成员悬浮并且独占()
        {
            // 【单机改造·批 3】单机热座 `Arena.BadgePeek.cs` 已删除，只剩联机一份实现。
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsTrue(ol.Contains("_badgePeek.TickMemberHover(mouse)"), "联机 TickBadgePeek 必须驱动成员悬浮");
            Assert.IsTrue(ol.Contains("private void OpenExclusivePeek()"), "联机必须有 OpenExclusivePeek");
        }

        // ============================================================
        // ⑤ 分区铺开（源码契约）
        // ============================================================

        public void TestHover_CardUI按策略表执行不再三选一互斥()
        {
            string ui = Read("Script/UI/CardUI.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ui), "必须能读到 CardUI.cs");
            Assert.IsTrue(ui.Contains("CardHoverPolicy.For(zone, IsHandContext, StackedMode)"),
                "CardUI 必须查策略表（而不是三段互斥分支）");
            Assert.IsTrue(ui.Contains("if (style.Scale)") && ui.Contains("if (style.Preview"),
                "放大与浮层必须能同时成立（并存口径）");
            Assert.IsFalse(ui.Contains("手牌：上浮放大，**不**弹整卡预览"),
                "旧的三选一互斥分支（手牌不弹浮层）必须消失");
        }

        public void TestHover_分数区地区卡可悬浮且调查窗自带浮层()
        {
            // 【单机改造·批 3】单机 `Arena.Events.cs` 已删除，分数区悬浮契约只剩联机侧。
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsTrue(ol.Contains("ui.MouseFilter = MouseFilterEnum.Pass"),
                "联机分数区地区卡必须 Pass");

            string inv = Read("Script/UI/InvestigationWindow.cs");
            Assert.IsTrue(inv.Contains("CardPreviewBus.WindowOverlayName"),
                "调查/预测窗必须自带窗内浮层（否则浮层跳到主视口、坐标与层级全错）");
        }

        // ============================================================
        // ⑥ 【2026-11-07·G7】`RaiseZ` 只抬层分支：确认是真的死代码，且不会被悄悄复活
        // ============================================================

        /// <summary>
        /// `CardUI` 里原本有一段"只抬层不缩放"的分支（`if (style.RaiseZ &amp;&amp; !style.Scale)`），
        /// 但策略表里**没有任何一档**是 `RaiseZ 且不 Scale`（唯一带 RaiseZ 的 `Stacked` 同时开了 Scale）
        /// ⇒ 该分支自加入起从未执行，`_stackSavedZ/_stackZSaved` 永远停在默认值。
        ///
        /// 这条同时钉两件事：① 表内维持"RaiseZ ⇒ 必 Scale"的不变式；② 死分支不得被重新写回来。
        /// </summary>
        public void TestHover_RaiseZ只抬层分支是死代码()
        {
            var all = new (string Name, HoverStyle Style)[]
            {
                ("None", HoverStyle.None),
                ("PreviewOnly", HoverStyle.PreviewOnly),
                ("Hand", HoverStyle.Hand),
                ("Field", HoverStyle.Field),
                ("Stacked", HoverStyle.Stacked),
                ("AreaCard", HoverStyle.AreaCard),
            };

            foreach (var (name, s) in all)
                Assert.IsFalse(s.RaiseZ && !s.Scale,
                    $"{name} 是 `RaiseZ && !Scale` —— 若真需要「只抬层」，请先在 CardUI 里补回该分支，"
                    + "否则这一档的 RaiseZ 是无效配置");

            string ui = Read("Script/UI/CardUI.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ui), "必须能读到 CardUI.cs");
            Assert.IsFalse(ui.Contains("style.RaiseZ && !style.Scale"),
                "只抬层的死分支已删（G7），不得写回；抬层由 `UpdateHoverVisual` 的 `_hoverT > 0` 负责");
            Assert.IsFalse(ui.Contains("_stackZSaved"),
                "`_stackZSaved` 是本轮清掉的死字段，不得复活");
        }
    }
}
