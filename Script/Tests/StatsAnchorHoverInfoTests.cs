using Godot;
using Script.Data.Cards;
using Script.Manager;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-10-31】三条显示层需求的回归契约。
    ///
    ///  · 需求 1：三个争夺区里"调查/战斗/势力"合计条，**对手那一份**要跟本方对称地落在
    ///    **地区卡内部**（本方在卡内下沿、对手在卡内上沿）。这个位置只由 `AreaSlot.tscn`
    ///    的锚点决定，而 `AreaSlot.UpdateLayout()` 会按运行时尺寸重排上下半区 ⇒ 只改锚点不改层级
    ///    （用户明确要求"不改 UI 层级以及父子结点关系"）。此处直接实例化场景、按真实布局摆好，
    ///    断言两条合计条的**实际矩形**分别落在地区卡的上下沿内侧，而不是"在争夺区里"。
    ///    历史坑：对手那条改了 `grow_vertical` 却因为最小高度把矩形向上撑，文字仍留在争夺区底部
    ///    ⇒ 只看"锚点数值"的源码断言抓不到，必须断言真实矩形。
    ///
    ///  · 需求 2：按 `~`（GM 命令框）时秘社卡**只显示实例编号**，秘社名与效果全文一律不显示。
    ///
    ///  · 需求 3：`~` 打开时，鼠标悬浮的卡（玩家卡 / 秘社卡 / 地区卡）在**悬浮放大浮层**里
    ///    补一块"测试信息"（实例编号 / 类别 / 子类型（种族）/ 领域…），且为看清必须带阴影；
    ///    关闭时浮层尺寸与旧版**逐像素一致**（不加高、不加空块）。
    /// </summary>
    public class StatsAnchorHoverInfoTests : TestRunner
    {
        private const string AreaSlotScene = "res://Scenes/UI/AreaSlot.tscn";
        private const string PlayerCardTres = "res://Cards/Data/PlayerCards/BH/BH001_xunilangyouzhe.tres";

        public void TestPhaseBanner_中间短滑并淡入淡出()
        {
            var banner = new PhaseBanner { Size = new Vector2(1920,1080) };
            var host = AttachForTest(banner);
            try
            {
                banner.Observe(new Script.Net.GameSnapshot { TurnCount = 1 });
                var strip = banner.GetChild<Panel>(0);
                Assert.IsTrue(strip.GetRect().GetCenter().X > 850 && strip.GetRect().GetCenter().X < 960);
                Assert.IsTrue(strip.Modulate.A < .01f);
                banner.Advance(PhaseBanner.Duration * .5);
                Assert.IsTrue(strip.GetRect().GetCenter().IsEqualApprox(banner.Size/2));
                Assert.IsTrue(strip.Modulate.A > .99f);
                banner.Advance(PhaseBanner.Duration * .4);
                Assert.IsTrue(strip.GetRect().GetCenter().X > 960 && strip.Modulate.A < .5f);
                banner.Advance(PhaseBanner.Duration);
                Assert.IsFalse(banner.IsPlaying || banner.Visible);
            }
            finally { DetachForTest(host, banner); }
        }

        public void Test视频设置_切换时保留音量且显示悬浮大小()
        {
            var settings = new SettingsWindow { Visible = false };
            var host = AttachForTest(settings);
            try
            {
                var tabs = settings.GetNode<TabBar>("Content/Tabs");
                var volume = settings.GetNode<HSlider>("Content/Volume");
                var zoom = settings.GetNode<HSlider>("Content/PreviewScale");
                double old = volume.Value;
                tabs.CurrentTab = 1;
                Assert.IsTrue(zoom.Visible && !volume.Visible);
                Assert.AreEqual(CardHoverPreview.DefaultPercent, (int)zoom.Value);
                tabs.CurrentTab = 0;
                Assert.IsTrue(!zoom.Visible && volume.Visible);
                Assert.AreEqual(old, volume.Value);
            }
            finally { DetachForTest(host, settings); }
        }

        public void TestProjectedCardRebindUpdatesCostAndFaceTogether()
        {
            var card = GD.Load<PackedScene>("res://Scenes/UI/CardUI.tscn").Instantiate<CardUI>();
            var host = AttachForTest(card);
            try
            {
                var data = GD.Load<PlayerCardData>(PlayerCardTres);
                var inst = new Script.Game.Entities.CardInstance(data, "projection") { ControllerId = 1 };
                card.SetupProjected(inst, 1, false);
                var plate = card.GetNode<BattleCardPlate>("BattleCardPlate");
                Assert.IsFalse(card.VisualFaceUp || plate.Visible);
                card.SetFace(true);
                Assert.AreEqual("2", plate.GetNode<Label>("TaskPlayCost").Text);
                card.SetupProjected(inst, 0, true);
                Assert.IsTrue(card.VisualFaceUp && plate.Visible);
                Assert.AreEqual("3", plate.GetNode<Label>("TaskPlayCost").Text);
                card.SetupProjected(inst, 2, false);
                Assert.IsFalse(card.VisualFaceUp || plate.Visible);
            }
            finally { DetachForTest(host, card); }
        }

        public void TestBattlePlate_费用标志翻面与悬浮隔离()
        {
            var scene = GD.Load<PackedScene>("res://Scenes/UI/CardUI.tscn");
            var card = scene.Instantiate<CardUI>();
            var host = AttachForTest(card);
            var preview = scene.Instantiate<CardUI>();
            var previewHost = AttachForTest(preview);
            try
            {
                var data = GD.Load<PlayerCardData>(PlayerCardTres);
                var inst = new Script.Game.Entities.CardInstance(data, "plate_test") { ControllerId = 1 };
                inst.AddCounter("时间标志", 3);
                inst.AddCounter("锁定标志", 1);
                inst.AddCounter("休整标志", 2);
                card.Setup(inst);
                card.SetExternalCostMod(1);
                var plate = card.GetNode<BattleCardPlate>("BattleCardPlate");
                Assert.IsTrue(plate.HasStats, "能力行应显示");
                Assert.AreEqual("2", plate.GetNode<Label>("TaskPlayCost").Text, "3 费减 1");
                var rows = card.GetNode<BattleCounters>("__CardCounters");
                Assert.IsTrue(rows.ClipContents, "标志应裁剪在卡框内");
                Assert.AreEqual(3, rows.GetChildCount(), "保留全部标志");
                using var wheel = new InputEventMouseButton
                {
                    ButtonIndex = MouseButton.WheelDown, Pressed = true, Position = rows.GetRect().GetCenter()
                };
                Assert.IsTrue(rows.HandleInput(wheel), "溢出时接收滚轮");
                Assert.IsTrue(rows.GetChild<Label>(0).Position.Y < 0, "滚动只移动标志");
                wheel.ButtonIndex = MouseButton.Left;
                Assert.IsTrue(rows.HandleInput(wheel), "标志列表接管拖动");
                using var motion = new InputEventMouseMotion { Relative = new Vector2(0, 18) };
                Assert.IsTrue(rows.HandleInput(motion), "可向下拉回列表顶部");
                Assert.AreEqual(0f, rows.GetChild<Label>(0).Position.Y);
                wheel.Pressed = false;
                Assert.IsTrue(rows.HandleInput(wheel), "拖动结束不触发出牌");
                card.SetFace(false);
                Assert.IsFalse(plate.Visible || rows.Visible, "背面不可泄露费用、能力和标志");
                preview.KeepPrintedFace = true;
                preview.Setup(inst);
                Assert.IsNull(preview.GetNodeOrNull<Control>("BattleCardPlate"), "悬浮镜像沿用原图");
            }
            finally
            {
                DetachForTest(host, card);
                DetachForTest(previewHost, preview);
            }
        }

        public void TestBattlePlate_墓地和堆叠尺寸跟随卡图()
        {
            var ui = GD.Load<PackedScene>("res://Scenes/UI/CardUI.tscn").Instantiate<CardUI>();
            var host = AttachForTest(ui);
            try
            {
                var inst = new Script.Game.Entities.CardInstance(GD.Load<PlayerCardData>(PlayerCardTres), "scale_test");
                inst.AddCounter("时间标志", 2);
                ui.Setup(inst);
                var plate = ui.GetNode<BattleCardPlate>("BattleCardPlate");
                var rows = ui.GetNode<BattleCounters>("__CardCounters");
                var original = rows.Position;
                ui.CustomMinimumSize = new Vector2(100,140);
                ui.Size = ui.CustomMinimumSize;
                Assert.IsTrue((plate.Size * plate.Scale).IsEqualApprox(ui.Size), "墓地竖卡");
                Assert.IsTrue(rows.Position.IsEqualApprox(original * (100f/140)), "标志位置");
                Assert.IsTrue(rows.Scale.IsEqualApprox(plate.Scale), "标志尺寸");
                ui.Size = new Vector2(140,196);
                Assert.IsTrue(plate.Scale.IsEqualApprox(Vector2.One), "回到正常大小");
                var art = new TextureRect { Size = new Vector2(196,140) };
                ui.AddChild(art);
                var land = BattleCardPlate.Attach(art);
                land.SetLand(false);
                art.Size = new Vector2(140,100);
                Assert.IsTrue((land.Size * land.Scale).IsEqualApprox(art.Size), "堆叠横版地区");
            }
            finally { DetachForTest(host, ui); }
        }

        public void TestBattlePlate_仅领域变化也刷新()
        {
            var before = new Script.Net.GameSnapshot();
            var after = new Script.Net.GameSnapshot();
            before.Zones.Add(new Script.Net.ZoneCardRef { Uid = "a" });
            after.Zones.Add(new Script.Net.ZoneCardRef { Uid = "a" });
            after.Zones[0].MagicDomains.Add(Script.Enums.MagicDomain.Mind);
            Assert.AreEqual(1, Script.Net.SnapshotDiff.Diff(before, after).Count);
            Assert.AreEqual(1, Script.Net.SnapshotDiff.Diff(after, before).Count);
        }

        public void TestBattlePlate_防御不占能力行且标志避开多领域()
        {
            var host = new Control { Size = new Vector2(140,196) };
            try
            {
                var card = new Script.Game.Entities.CardInstance(GD.Load<PlayerCardData>(PlayerCardTres), "corners");
                var plate = BattleCardPlate.Attach(host);
                card.CurrentDefense = 12;
                plate.SetCard(card, 0, 0, 0);
                Assert.IsFalse(plate.HasStats, "防御单独绘在盾框");
                Assert.IsTrue(plate.CounterBounds.Position.X >= 26, "避开左下角");
                card.MagicDomains.Clear();
                card.MagicDomains.Add(Script.Enums.MagicDomain.Mind);
                card.MagicDomains.Add(Script.Enums.MagicDomain.Death);
                plate.SetCard(card, 1, 0, 0);
                Assert.IsTrue(plate.CounterBounds.End.Y <= 166, "多领域图标上方保留滚动空间");
            }
            finally { host.Free(); }
        }

        public void TestBattlePlate_天空的教诲只裁战场副本()
        {
            var art = GD.Load<Texture2D>("res://Cards/Image/PlayerCards/JC/JC074_tiankongdejiaohui.webp");
            var fitted = BattleCardPlate.FitArt(art);
            Assert.IsTrue(fitted is AtlasTexture atlas && atlas.Atlas == art, "裁切只引用原图");
            Assert.AreEqual(new Vector2(434, 600), fitted.GetSize());
            Assert.AreEqual(new Vector2(470, 640), art.GetSize(), "悬浮与构筑共用的原图保持不变");
        }

        private static Node AttachForTest(Node node)
        {
            if (node == null) return null;
            var tree = Engine.GetMainLoop() as SceneTree;
            var host = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                ? (Node)GameManager.Instance
                : tree?.Root;
            if (host == null) return null;
            try { host.AddChild(node); }
            catch { return null; }
            return node.IsInsideTree() ? host : null;
        }

        private static void DetachForTest(Node host, Node node)
        {
            if (node == null || !GodotObject.IsInstanceValid(node)) return;
            if (host != null && node.GetParent() == host) host.RemoveChild(node);
            node.QueueFree();
        }

        /// <summary>按 `AreaSlot.UpdateLayout()` 的同一组算式摆好槽位（480×540 / 地区卡 196×140）。</summary>
        private static void LayoutLikeProduction(AreaSlot slot)
        {
            slot.Size = new Vector2(480f, 540f);
            var p2 = slot.GetNode<Control>("Player2Area");
            var cc = slot.GetNode<Control>("CardContainer");
            var p1 = slot.GetNode<Control>("Player1Area");
            p2.Position = new Vector2(0f, 0f);
            p2.Size = new Vector2(480f, 200f);
            cc.Position = new Vector2(142f, 200f);
            cc.Size = new Vector2(AreaCardUI.CARD_WIDTH, AreaCardUI.CARD_HEIGHT);
            p1.Position = new Vector2(0f, 340f);
            p1.Size = new Vector2(480f, 200f);
        }

        // ============================================================
        // 需求 1：争夺区合计条落在地区卡内部（本方下沿 / 对手上沿）
        // ============================================================
        public void TestStats_对手属性条落在地区卡内部顶沿()
        {
            var packed = ResourceLoader.Load<PackedScene>(AreaSlotScene);
            Assert.IsNotNull(packed, "AreaSlot.tscn 必须可加载");
            var slot = packed.Instantiate<AreaSlot>();
            var host = AttachForTest(slot);
            Assert.IsNotNull(host, "测试需要把 AreaSlot 挂进场景树（否则子节点不排版）");
            try
            {
                LayoutLikeProduction(slot);

                Rect2 card = slot.GetNode<Control>("CardContainer").GetGlobalRect();
                Rect2 opp = slot.GetNode<Control>("Player2Area/StatsLabel").GetGlobalRect();
                Rect2 own = slot.GetNode<Control>("Player1Area/StatsLabel").GetGlobalRect();

                Assert.IsTrue(card.Size.Y > 100f, $"地区卡矩形必须已排版（实际 {card}）");
                // 文字只画在 Label 的**顶行**（`vertical_alignment` 默认 TOP）⇒ 取顶部 20px 作为"文字带"
                var oppBand = new Rect2(opp.Position, new Vector2(opp.Size.X, 20f));
                var ownBand = new Rect2(own.Position, new Vector2(own.Size.X, 20f));

                // 横向：合计条铺满整个槽位宽度（文案居中），地区卡只有 196 宽 ⇒ 只约束**纵向**
                Assert.IsTrue(oppBand.Position.Y >= card.Position.Y - 4f
                              && oppBand.End.Y <= card.Position.Y + 40f,
                    $"对手合计条必须落在地区卡**顶部 40px 内**（卡顶={card.Position.Y} 条={oppBand}）——" +
                    "旧实现它在对手争夺区的**底部**（地区卡之上），只有 23px 探进卡沿");
                Assert.IsTrue(ownBand.Position.Y >= card.End.Y - 40f
                              && ownBand.End.Y <= card.End.Y + 4f,
                    $"本方合计条必须落在地区卡**底部 40px 内**（卡底={card.End.Y} 条={ownBand}）");

                // 对称：两者到各自内侧卡沿的距离相差不超过 8px
                float oppInset = oppBand.Position.Y - card.Position.Y;
                float ownInset = card.End.Y - ownBand.End.Y;
                Assert.IsTrue(Mathf.Abs(oppInset - ownInset) <= 8f,
                    $"对手/本方合计条必须对称（对手内缩 {oppInset}px、本方内缩 {ownInset}px）");
            }
            finally
            {
                DetachForTest(host, slot);
            }
        }

        // ============================================================
        // 需求 1b：合计条文字按「座位」着色（座位1＝红方、座位2＝蓝方）
        // ============================================================
        /// <summary>
        /// 实调 `ApplyStats`（私有静态，走反射）确认写进 Label 的是**座位色**而不是白色。
        /// 只断言源码里出现了 `PlayerSide.ColorOf(...)` 抓不到"传错座位号"这类错（镜像时最容易错）。
        /// </summary>
        public void TestStats_文字颜色按座位红蓝()
        {
            var packed = ResourceLoader.Load<PackedScene>(AreaSlotScene);
            Assert.IsNotNull(packed, "AreaSlot.tscn 必须可加载");
            var slot = packed.Instantiate<AreaSlot>();
            var host = AttachForTest(slot);
            Assert.IsNotNull(host, "测试需要把 AreaSlot 挂进场景树");
            try
            {
                var own = slot.GetNode<Label>("Player1Area/StatsLabel");
                var opp = slot.GetNode<Label>("Player2Area/StatsLabel");

                Color red = PlayerSide.ColorOf(1);
                Color blue = PlayerSide.ColorOf(2);
                Assert.IsFalse(red.IsEqualApprox(blue), "红方与蓝方必须是两种不同颜色");
                Assert.IsTrue(red.R > red.B, $"红方色必须偏红（实际 {red}）—— 与争夺区座位1 边框同色相");
                Assert.IsTrue(blue.B > blue.R, $"蓝方色必须偏蓝（实际 {blue}）—— 与争夺区座位2 边框同色相");

                CallApplyStats(own, (3, 2, 1), 1);   // 本方半边 = 座位1
                CallApplyStats(opp, (1, 2, 3), 2);   // 对手半边 = 座位2

                Color ownColor = own.GetThemeColor("font_color");
                Color oppColor = opp.GetThemeColor("font_color");
                Assert.IsTrue(ownColor.IsEqualApprox(red),
                    $"座位1 的合计条必须是红方色（期望 {red}，实际 {ownColor}）");
                Assert.IsTrue(oppColor.IsEqualApprox(blue),
                    $"座位2 的合计条必须是蓝方色（期望 {blue}，实际 {oppColor}）");
                Assert.IsTrue(own.Text.StartsWith("调查：", System.StringComparison.Ordinal)
                              && opp.Text.StartsWith("调查：", System.StringComparison.Ordinal),
                    "统计文案本身不能变（只换颜色）");
            }
            finally
            {
                DetachForTest(host, slot);
            }
        }

        /// <summary>
        /// 【双方视角都要对】镜像视图下 `Player1Area`（下方＝本方）画的是**座位2**的卡，
        /// ⇒ 数字与颜色都必须取座位2（蓝）；切到座位1 视角则反过来。
        /// 直接反射 `<see cref="AreaSlot"/>` 无参调 `RefreshStatsLabels` 需要真 Manager，
        /// 故此处锁「映射表」本身的源码契约：每一对参数里的座位号必须跟元组变量一致。
        /// </summary>
        public void TestStats_镜像视角颜色跟座位走()
        {
            string slot = ReadSource("res://Script/UI/AreaSlot.cs");
            Assert.IsFalse(string.IsNullOrEmpty(slot), "必须能读到 AreaSlot.cs");

            // 镜像：下半边(Player1Area) ← 座位2 的数字 p2 与颜色 2；上半边 ← 座位1
            Assert.IsTrue(slot.Contains("ApplyStats(_player1StatsLabel, p2, 2)"),
                "镜像视图下 `Player1Area`（下方＝本方）的合计条必须取**座位2** 的数字与蓝色");
            Assert.IsTrue(slot.Contains("ApplyStats(_player2StatsLabel, p1, 1)"),
                "镜像视图下 `Player2Area`（上方＝对手）的合计条必须取**座位1** 的数字与红色");
            // 非镜像：默认视角
            Assert.IsTrue(slot.Contains("ApplyStats(_player1StatsLabel, p1, 1)"),
                "默认视角下 `Player1Area` 的合计条取座位1（红）");
            Assert.IsTrue(slot.Contains("ApplyStats(_player2StatsLabel, p2, 2)"),
                "默认视角下 `Player2Area` 的合计条取座位2（蓝）");

            // 颜色真源：必须走 PlayerSide（＝CardBadgeStyle.RedSide/BlueSide），不许在 AreaSlot 里另抄字面量
            Assert.IsTrue(slot.Contains("PlayerSide.ColorOf(seat)"),
                "合计条颜色必须取 `PlayerSide.ColorOf(seat)`（争夺区座位色唯一真源）");
            Assert.IsFalse(slot.Contains("new Color(1f, 0.60f, 0.55f"),
                "不许在 AreaSlot 里另抄一份红方色字面量（色值唯一真源在 CardBadgeStyle）");

            // 切视角（MirrorSeats 改写）必须重刷，否则数字换了半边、颜色还停在旧座位
            int at = slot.IndexOf("public bool MirrorSeats", System.StringComparison.Ordinal);
            Assert.IsTrue(at >= 0, "AreaSlot 必须暴露 MirrorSeats");
            string setter = slot.Substring(at, System.Math.Min(900, slot.Length - at));
            Assert.IsTrue(setter.Contains("RefreshStatsLabels();"),
                "`MirrorSeats` 的 setter 必须重算合计条（数字与颜色一起换半边），" +
                "否则玩家 2 视角下自己的数字会配上对手的颜色");
        }

        /// <summary>反射调用私有静态 `ApplyStats(Label, (int,int,int), int)`。</summary>
        private static void CallApplyStats(Label label, (int inv, int bat, int pow) stats, int seat)
        {
            var mi = typeof(AreaSlot).GetMethod("ApplyStats",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.IsNotNull(mi, "AreaSlot.ApplyStats 必须存在（争夺区合计条的唯一写入口）");
            mi.Invoke(null, new object[] { label, stats, seat });
        }

        // ============================================================
        // 需求 2：秘社卡按 `~` 只显示实例编号
        // ============================================================
        public void TestCouncil_提示文字只留实例编号()
        {
            string src = ReadSource("res://Script/UI/CouncilCardUI.cs");
            Assert.IsTrue(src.Contains("_display.Visible = false;"),
                "秘社卡的 `Display`（灰底 + 秘社名 + 子类型 + 效果全文）必须**恒隐藏**，" +
                "不能再跟着 `ShowHintText` 一起显示（用户口径：按 ~ 也不要秘社名与效果文本）");
            Assert.IsTrue(src.Contains("_nameLabel.Visible = false;"), "秘社名恒不显示");
            Assert.IsTrue(src.Contains("_textLabel.Visible = false;"), "效果全文恒不显示");
            Assert.IsTrue(src.Contains("_instanceIdLabel.Visible = hint;"),
                "实例编号仍按 `~` 开关显示（它是 PM 命令 attach/seal 的唯一定位依据）");
        }

        // ============================================================
        // 需求 3：`~` 打开时悬浮浮层补"测试信息"
        // ============================================================
        public void TestHover_开关关闭时不加测试信息块并使用视频设置()
        {
            var preview = new CardHoverPreview();
            var host = AttachForTest(preview);
            Assert.IsNotNull(host, "CardHoverPreview 需要入树才有 `_Ready` 里的子节点");
            bool prev = CardTextVisibility.ShowHintText;
            try
            {
                CardTextVisibility.Set(false);
                var data = ResourceLoader.Load<PlayerCardData>(PlayerCardTres);
                Assert.IsNotNull(data, $"卡模板必须可加载：{PlayerCardTres}");

                preview.ShowFor(data, new Rect2(100f, 100f, 140f, 196f), null, PreviewSide.Right);
                Assert.IsTrue(preview.IsShowing, "浮层应已显示");
                Assert.AreEqual("", preview.TestInfoText, "开关关闭时不得显示测试信息");
                float expected = Mathf.Min(364f * CardHoverPreview.DefaultPercent / 100f * CardHoverPreview.UserZoom,
                    preview.GetViewportRect().Size.Y * CardHoverPreview.MaxViewportFraction);
                Assert.IsTrue(Mathf.Abs(expected - preview.FrameSize.Y) < .1f, "使用设置比例并限制屏幕占比");
                using var click = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Left,
                    GlobalPosition = new Vector2(150,160) };
                preview.HandlePin(click);
                Assert.IsTrue(preview.ClickPinned && preview.TryHoldOnPointerExit(), "移开保留单卡预览");
                click.GlobalPosition = new Vector2(1,1);
                preview.HandlePin(click);
                Assert.IsFalse(preview.IsShowing, "点击外部关闭");
                preview.ShowFor(data, new Rect2(100,100,140,196), null, PreviewSide.Right);
                click.GlobalPosition = new Vector2(150,160);
                preview.HandlePin(click);
                using var drag = new InputEventMouseMotion { GlobalPosition = new Vector2(175,160),
                    ButtonMask = MouseButtonMask.Left };
                preview.HandlePin(drag);
                Assert.IsFalse(preview.ClickPinned, "拖动不固定");
            }
            finally
            {
                CardTextVisibility.Set(prev);
                DetachForTest(host, preview);
            }
        }

        public void TestHover_开关打开时显示编号类别子类型领域且面板加高()
        {
            var preview = new CardHoverPreview();
            var host = AttachForTest(preview);
            Assert.IsNotNull(host, "CardHoverPreview 需要入树才有 `_Ready` 里的子节点");
            bool prev = CardTextVisibility.ShowHintText;
            try
            {
                var data = ResourceLoader.Load<PlayerCardData>(PlayerCardTres);
                Assert.IsNotNull(data, $"卡模板必须可加载：{PlayerCardTres}");

                CardTextVisibility.Set(false);
                preview.ShowFor(data, new Rect2(100f, 100f, 140f, 196f), null, PreviewSide.Right,
                    areaHint: null, instanceUid: "inst_7");
                float baseH = preview.FrameSize.Y;

                // ① 悬停期间按 `~`：必须**原地**重排（不该要求用户移开再移回）
                CardTextVisibility.Set(true);
                string info = preview.TestInfoText;
                // 【2026-11-14·用户口径】编号＝卡片编号（模板 UID 下划线前那段，能直接敲进 PM 命令），
                // 实例＝场上那一个。两者都要有：前者回答"这是哪张牌"，后者是 attach/seal/move 的 token。
                Assert.IsTrue(info.Contains("编号：BH001"), $"测试信息要含卡片编号（实际：{info}）");
                Assert.IsTrue(info.Contains("实例：inst_7"), $"测试信息要含实例编号（实际：{info}）");
                Assert.IsFalse(info.Contains("编号：inst_7"),
                    $"实例编号不能再被标成「编号」（会让人以为能敲 `draw inst_7`，实际：{info}）");
                Assert.IsTrue(info.Contains("角色"), $"测试信息要含类别（实际：{info}）");
                Assert.IsTrue(info.Contains("子类型"), $"测试信息要含子类型/种族（实际：{info}）");
                Assert.IsTrue(info.Contains("领域"), $"测试信息要含领域（实际：{info}）");
                Assert.IsTrue(preview.FrameSize.Y > baseH + 20f,
                    $"面板必须为测试信息让出高度（原 {baseH} → 现 {preview.FrameSize.Y}）");

                // ② 关回去：块消失、高度复原（不能留一条空白带）
                CardTextVisibility.Set(false);
                Assert.AreEqual("", preview.TestInfoText, "关掉后测试信息必须消失");
                Assert.AreEqual(baseH, preview.FrameSize.Y, "关掉后浮层高度必须复原");
            }
            finally
            {
                CardTextVisibility.Set(prev);
                DetachForTest(host, preview);
            }
        }

        public void TestHover_测试信息文字带阴影()
        {
            string src = ReadSource("res://Script/UI/CardHoverPreview.cs");
            Assert.IsTrue(src.Contains("font_shadow_color"), "测试信息文字必须有阴影色（深色卡图上才读得清）");
            Assert.IsTrue(src.Contains("shadow_offset_x") && src.Contains("shadow_offset_y"),
                "阴影要有偏移量，否则只是描边");
            Assert.IsTrue(src.Contains("ApplyTextShadow(_hint"), "测试信息块必须套用阴影样式");
        }

        /// <summary>读源码（源码契约断言用；Web 安全：显式 `System.IO` + 只用 Contains）。</summary>
        private static string ReadSource(string resPath)
        {
            string abs = ProjectSettings.GlobalizePath(resPath);
            try { return System.IO.File.ReadAllText(abs); }
            catch { return ""; }
        }
    }
}
