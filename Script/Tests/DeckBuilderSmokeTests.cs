using System.Collections.Generic;
using System.Reflection;
using Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【卡组编辑界面 · 冒烟】挂真 `DeckBuilder.tscn` 跑一遍"编辑 → 刷新 → 保存校验"链路。
    ///
    /// 起因（2026-10-31 用户报错）：
    ///   `System.ObjectDisposedException: Cannot access a disposed object. Object name: 'Godot.VBoxContainer'.`
    ///   栈：`OnSave → CollectDeckViolations → RefreshCopyLimitView`。
    /// 根因：同名限制面板 `_copyLimitBox` 当年被挂在 `_restrictionBox` 里，而 `RefreshRestrictionView`
    ///   用"除摘要外全删"的方式清空容器 ⇒ **把同级面板一起 QueueFree**，帧末真释放后一访问就炸。
    /// 修法：两个面板各带一个"动态行专属容器"（`RestrictionLines` / `CopyLimitLines`），只清自己的。
    ///
    /// 为什么必须挂真场景：这条链是**纯 UI 生命周期**问题，`DeckCopyLimit` 的纯函数用例与
    /// `GameDeckValidator` 用例都不可能发现（它们不碰节点）。亏在这里丢过一次，所以要钉住：
    ///  · 用例 1 直接断言"刷秘社面板后同名面板**没有被排进删除队列**"（旧写法下 `IsQueuedForDeletion()` 立刻为 true，
    ///    而 `IsInstanceValid()` 在同一帧仍为 true —— 只断言后者会假绿）；
    ///  · 用例 2 走用户真正崩的那条路（`OnSave` + 违规卡组 ⇒ 弹确认框、不落盘）。
    /// </summary>
    public class DeckBuilderSmokeTests : TestRunner
    {
        private const string ScenePath = "res://Scenes/DeckBuilder.tscn";
        private const string CardA = "res://Cards/Data/PlayerCards/JC/JC001_tonglingmaotouying.tres";
        private const string Doomsday = "res://Cards/Data/PlayerCards/JZ/JZ042_morizhongjianglin.tres";

        [Scenario("SCN-JZ042-DECKBUILDER-ROUNDTRIP")]
        public void TestJZ042_真实卡组编辑能搜索添加首张并保存重载()
        {
            var builder = Make(out Node host);
            string path = $"user://Decks/jz042-test-{System.Guid.NewGuid():N}.json";
            try
            {
                Invoke(builder, "LoadDeckFromFile", Script.IO.DeckCatalog.DefaultDeckPath);
                var working = WorkingCards(builder);
                Assert.IsFalse(working.ContainsKey(Doomsday));
                var search = builder.GetNode<LineEdit>("PoolPanel/SearchBox");
                search.Text = "末日钟降临";
                search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
                ((Timer)Field(builder, "_searchTimer")).EmitSignal(Timer.SignalName.Timeout);
                var row = FirstPoolRow(builder, out string match);
                Assert.AreEqual(Doomsday, match);
                Assert.AreEqual(1, ((List<string>)Field(builder, "_poolPaths")).Count);
                var add = System.Linq.Enumerable.First(
                    System.Linq.Enumerable.OfType<Button>(row.GetChild(0).GetChildren()), b => b.Text == "添加");
                add.EmitSignal(Button.SignalName.Pressed);
                Assert.AreEqual(1, working[Doomsday], "添加按钮加入首张");
                Invoke(builder, "RemoveCard", Doomsday);

                row = FirstPoolRow(builder, out _);
                using var mouse = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Left };
                row.EmitSignal(Control.SignalName.GuiInput, mouse);
                Assert.AreEqual(1, working[Doomsday], "左键点击卡行也能加入首张");

                var deck = (Script.IO.DeckList)Invoke(builder, "BuildWorkingDeck", "末日钟降临测试");
                Assert.IsTrue(Script.IO.DeckListLoader.Save(deck, path));
                working.Clear();
                Invoke(builder, "LoadDeckFromFile", path);
                Assert.AreEqual(1, working[Doomsday], "实际持久化后重载保持资源路径及份数");

                var validator = new Script.Net.Godot.GameDeckValidator();
                Assert.IsTrue(validator.Validate(Script.IO.DeckListLoader.ToJsonText(deck), null,
                    out _, out _, out _, out var error), error);
                row = FirstPoolRow(builder, out _);
                row.EmitSignal(Control.SignalName.GuiInput, mouse);
                Assert.AreEqual(2, working[Doomsday]);
                Invoke(builder, "OnSave");
                var warnLabels = ModalLabels(builder);
                Assert.IsTrue(warnLabels.Count >= 2 && warnLabels[1].Text.Contains("唯一"),
                    "违规保存应先弹自绘确认框，正文含「唯一」超限原因");
                var duplicate = (Script.IO.DeckList)Invoke(builder, "BuildWorkingDeck", "同名超限");
                Assert.IsFalse(validator.Validate(Script.IO.DeckListLoader.ToJsonText(duplicate), null,
                    out _, out _, out _, out error));
                Assert.IsTrue(error.Contains("末日钟降临"));

                deck.Councils[0].TemplatePath = "res://Cards/Data/CouncilCards/JZ/MSJZ02_shengxiawangting.tres";
                Assert.IsFalse(validator.Validate(Script.IO.DeckListLoader.ToJsonText(deck), null,
                    out _, out _, out _, out error));
                Assert.IsTrue(error.Contains("白") || error.Contains("盛夏王廷"), error);
            }
            finally
            {
                DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));
                Free(builder, host);
            }
        }

        private const string CardB = "res://Cards/Data/PlayerCards/JC/JC002_jushizhenkanhuren.tres";

        // ==================== ① 面板互不误删：本 bug 的直接回归防线 ====================

        public void Test刷新秘社面板_不得清掉同名面板()
        {
            var builder = Make(out Node host);
            try
            {
                var restrictionBox = builder.GetNodeOrNull<VBoxContainer>("DeckPanel/InfoPanel/RestrictionScroll/RestrictionBox");
                Assert.IsNotNull(restrictionBox, "应存在 RestrictionBox（信息带里的构筑限制区）");

                var copyBox = restrictionBox.GetNodeOrNull<VBoxContainer>("CopyLimitBox");
                Assert.IsNotNull(copyBox, "同名限制面板必须是 RestrictionBox 的子节点（与秘社限制同区展示）");
                var copyLines = copyBox.GetNodeOrNull<VBoxContainer>("CopyLimitLines");
                Assert.IsNotNull(copyLines, "同名限制应有独立的动态行容器 CopyLimitLines");
                var restrictionLines = restrictionBox.GetNodeOrNull<VBoxContainer>("RestrictionLines");
                Assert.IsNotNull(restrictionLines, "秘社限制应有独立的动态行容器 RestrictionLines");

                // 连续刷秘社面板（旧实现每次都会把 CopyLimitBox 塞进删除队列）
                for (int i = 0; i < 3; i++) Invoke(builder, "RefreshRestrictionView");

                Assert.IsTrue(GodotObject.IsInstanceValid(copyBox), "刷秘社限制后同名面板不能失效");
                Assert.IsFalse(copyBox.IsQueuedForDeletion(),
                    "刷秘社限制**不得**把同名限制面板排进删除队列（旧实现「除摘要外全删」正是本 bug 根因）");
                Assert.IsTrue(copyBox.GetParent() == restrictionBox, "同名面板的父节点应保持为 RestrictionBox");

                // 反向：刷同名面板也不许动到秘社限制的行容器
                Invoke(builder, "RefreshCopyLimitView");
                Invoke(builder, "RefreshCopyLimitView");
                Assert.IsFalse(restrictionLines.IsQueuedForDeletion(), "刷同名限制不得清掉秘社限制的行容器");
                Assert.IsFalse(restrictionBox.IsQueuedForDeletion(), "刷同名限制不得清掉秘社限制面板本身");
            }
            finally { Free(builder, host); }
        }

        // ==================== ② 用户崩的那条路：保存违规卡组 ====================

        public void Test保存违规卡组_弹确认框且不抛异常()
        {
            var builder = Make(out Node host);
            try
            {
                // 同一种卡 4 张 ⇒ 必然违规（默认上限 3），走「确认框」分支而**不写盘**
                var working = WorkingCards(builder);
                working.Clear();
                working[CardA] = 4;

                Invoke(builder, "OnSave");

                var labels = ModalLabels(builder);
                Assert.IsTrue(labels.Count >= 2, "违规卡组点保存应弹出『卡组违规确认』框（且全程不得抛 ObjectDisposedException）");
                Assert.AreEqual("卡组违规确认", labels[0].Text, "确认框标题应为『卡组违规确认』");
                Assert.IsTrue(labels[1].Text.Contains("同名"),
                    $"确认框正文应含同名超限原因，实际：{labels[1].Text}");
            }
            finally { Free(builder, host); }
        }

        // ==================== ③ 编辑链路：改动 ⇒ 面板实时标红 ====================

        public void Test编辑卡组_同名超限实时标红()
        {
            var builder = Make(out Node host);
            try
            {
                WorkingCards(builder).Clear();

                // 3 张：在上限内，应无违规行
                for (int i = 0; i < 3; i++) Invoke(builder, "AddCard", CardA);
                var copyBox = builder.GetNode<VBoxContainer>(
                    "DeckPanel/InfoPanel/RestrictionScroll/RestrictionBox/CopyLimitBox");
                var summary = copyBox.GetNode<Label>("CopyLimitSummary");
                Assert.IsTrue(summary.Text.Contains("已达成"),
                    $"每名 3 张应显示已达成，实际：{summary.Text}");
                Assert.AreEqual(0, copyBox.GetNode("CopyLimitLines").GetChildCount(), "无违规时不应有明细行");

                // 第 4 张：超限，必须实时出现红字行（顺带证明"编辑后仍在同一面板上刷新"，不是把面板刷没了）
                Invoke(builder, "AddCard", CardA);
                var lines = copyBox.GetNode("CopyLimitLines");
                Assert.AreEqual(1, lines.GetChildCount(), "4 张同名应出现 1 条违规明细");
                var line = lines.GetChild(0) as Label;
                Assert.IsNotNull(line, "违规明细应为 Label");
                Assert.IsTrue(line.Text.Contains("上限 3 张"), $"明细应写明上限 3 张，实际：{line.Text}");
                Assert.IsTrue(summary.Text.Contains("1 项超出"), $"摘要应显示 1 项超出，实际：{summary.Text}");

                // 换一张不同名的卡不影响上限；把超限那张减到 3 张 ⇒ 违规消失
                Invoke(builder, "AddCard", CardB);
                Invoke(builder, "RemoveCard", CardA);
                Assert.IsTrue(summary.Text.Contains("已达成"),
                    $"恢复到每名 3 张后应重新显示已达成，实际：{summary.Text}");
                Assert.AreEqual(0, copyBox.GetNode("CopyLimitLines").GetChildCount(), "违规消失后明细行应清空");
            }
            finally { Free(builder, host); }
        }

        // ==================== ④ Web 首次进入：卡图未到货 ⇒ 到货后必须自己补图 ====================

        /// <summary>
        /// 【2026-11-14 用户报障】**浏览器首次进入卡组编辑，卡组框里的卡整片空白，过多久都不显示；
        /// 鼠标悬浮却能看到整卡；退出重进立刻正常。**
        ///
        /// 根因（单点）：Web 导出的卡图是外置静态文件，进界面那一刻 `CardArtStore.Get` 只能返回 null，
        /// 而 `BuildDeckGroupNode` 把 null 贴上就结束了 —— **没有任何人到货后补图**，
        /// 卡组板也不会因为"图到了"自己重建。于是：
        ///  · 空白一直存在（不是慢，是永远）；
        ///  · 悬浮能看（悬浮走自己的请求，不影响）；
        ///  · 重进正常（此时图进了 `CardArtStore` 缓存，`Get` 直接命中）。
        ///
        /// 这条用例把「图还没到」那一帧扣住（`ForceWebForTests(holdRequests: true)`），
        /// 再手动交付一张纹理，断言卡组板上的缩略图**真的收到了** —— 去掉 `BindDeckArt` 调用即变红。
        /// 卡池行原本就有 `FillTexturesProgressive` 兜底，卡组板/秘社这几处一直是裸的。
        /// </summary>
        public void Test卡图未到货时卡组板必须自动补图()
        {
            var builder = Make(out Node host);
            try
            {
                var cards = WorkingCards(builder);
                cards.Clear();
                cards[CardA] = 2;                  // 同一张 2 份 ⇒ 一个同名组里两个缩略图

                ClearTexCache(builder);            // `_Ready` 里卡池已经装过图，先清掉才测得到"未到货"
                Script.UI.CardArtStore.Clear();
                Script.UI.CardArtStore.ForceWebForTests(true, "https://test.invalid/",
                    holdRequests: true, pretendNotInPackage: true);
                try
                {
                    Invoke(builder, "RefreshDeckView");

                    var board = builder.GetNodeOrNull<Control>("DeckPanel/DeckScroll/DeckBoard");
                    Assert.IsNotNull(board, "卡组板节点应存在");
                    Assert.IsTrue(board.GetChildCount() > 0, "应已建出同名组节点");
                    var group = board.GetChild(0) as Control;
                    Assert.IsNotNull(group, "同名组节点应为 Control");

                    int thumbs = 0;
                    foreach (var c in group.GetChildren())
                    {
                        if (!(c is TextureRect tr)) continue;
                        thumbs++;
                        Assert.IsNull(tr.Texture, "前置：卡图未到货时缩略图必须为空（否则这条用例测不到东西）");
                    }
                    Assert.AreEqual(2, thumbs, "2 份同名卡应有两个缩略图");

                    var data = Script.IO.CardTemplateLookup.LoadPlayerByPath(CardA);
                    Assert.IsNotNull(data, "应能取到卡模板");
                    string imgPath = Script.UI.CardUI.ResolveCardImagePath(data.UID);
                    Assert.IsFalse(string.IsNullOrEmpty(imgPath), "应能推出卡图路径");

                    // “网络到货”：旧写法在这里什么都收不到 ⇒ 缩略图继续空着
                    var img = Godot.Image.CreateEmpty(2, 2, false, Godot.Image.Format.Rgba8);
                    Assert.IsNotNull(img, "应能造一张占位纹理");
                    Script.UI.CardArtStore.DeliverForTests(imgPath, ImageTexture.CreateFromImage(img));

                    int filled = 0;
                    foreach (var c in group.GetChildren())
                    {
                        if (!(c is TextureRect tr)) continue;
                        if (tr.Texture != null) filled++;
                    }
                    Assert.AreEqual(2, filled, "卡图到货后组内每个缩略图都必须自动补上图（否则玩家看到的是空白卡组框）");
                }
                finally
                {
                    Script.UI.CardArtStore.Clear();   // 别把 Web 伪装留给后续用例
                }
            }
            finally { Free(builder, host); }
        }

        // ==================== ⑥ 【2026-11-22】悬浮预览 + 加入飞行动画 ====================

        /// <summary>
        /// 【用户口径】卡池搜索结果**整行**悬浮都要弹整卡图。
        ///
        /// 【2026-11-22 二修·用户报障"整行悬浮完全没有显示"】两层根因：
        ///   ① `UpdateDeckHover` 每帧在"鼠标进卡池面板"分支里一刀切 `HidePreview()`（本意是拦卡组板的卡
        ///      穿透进卡池），把卡池行自己的浮层也每帧关掉；
        ///   ② 鼠标信号只发给**最顶层**控件 —— 指针压在缩略图(`Stop`)/容器(`Pass`)/「添加」按钮上时，
        ///      行本身收不到 `MouseEntered`，而移到子控件上又会让行收到 `MouseExited`。
        /// 现在改为每帧从"鼠标下最顶层控件"上溯到登记的行（`TickRowHoverAt`），父子遮挡一律自然覆盖。
        ///
        /// 反向验证：① 把 `ShouldHideDeckHover(true, rowHoverActive)` 改回无条件 `HidePreview()`
        /// ⇒ 真值表断言红；② 把热区改回只登记缩略图/退回鼠标信号 ⇒ "从缩略图上溯命中"那条红。
        /// </summary>
        public void Test卡池行悬浮显示整卡预览()
        {
            var builder = Make(out Node host);
            try
            {
                var row = FirstPoolRow(builder, out string path);
                Assert.IsNotNull(row, "卡池应渲染出至少一行搜索结果");
                var thumb = FindFirstTextureRect(row);
                Assert.IsNotNull(thumb, "搜索结果行内应有卡图");

                var preview = (Script.UI.CardHoverPreview)Field(builder, "_hoverPreview");
                Assert.IsNotNull(preview, "本场景应有整卡悬浮浮层");

                // ① 整行（不只卡图）都登记为悬浮热区
                Assert.IsTrue(RowHoverRegistered(builder, row),
                    "悬浮热区必须登记整行（否则只有卡图那一小块能弹预览）");

                // ② 指针压在卡图上：最顶层是 TextureRect，不是行 —— 必须能上溯命中（旧信号方案失效的那条路）
                Invoke(builder, "TickRowHoverAt", thumb);
                Assert.IsTrue(preview.IsShowing, $"鼠标停在卡图上应弹出整卡图（path={path}）");

                // ③ 卡池面板的"防穿透"守卫不得把行自己的浮层关掉（每帧都会走这条）
                Assert.IsFalse(DeckBuilder.ShouldHideDeckHover(true, true),
                    "卡池行正弹着浮层时，鼠标在卡池面板内不得收掉它（否则整行悬浮看起来永远不显示）");
                Assert.IsTrue(DeckBuilder.ShouldHideDeckHover(true, false),
                    "卡池行没在弹时，鼠标进卡池面板仍要收掉卡组板的浮层（防穿透）");
                Assert.IsFalse(DeckBuilder.ShouldHideDeckHover(false, false),
                    "鼠标不在卡池面板里时不动浮层");

                // ④ 移出整行 ⇒ 收起
                Invoke(builder, "TickRowHoverAt", new object[] { null });
                Assert.IsFalse(preview.IsShowing, "鼠标移出整行后应收起浮层");

                // ⑤ 源码契约：这道守卫与帧序都不能被人改回去（改回去本套件不会红，但功能会整体失效）
                using var sf = FileAccess.Open("res://Script/UI/DeckBuilder.cs", FileAccess.ModeFlags.Read);
                Assert.IsNotNull(sf, "必须能读到 DeckBuilder.cs");
                string src = sf.GetAsText();
                Assert.IsTrue(src.Contains("ShouldHideDeckHover(true, _rowHoverActive != null)"),
                    "卡池面板的防穿透守卫必须放行卡池行自己的浮层（一刀切 HidePreview ⇒ 每帧关掉）");
                int tickAt = src.IndexOf("TickRowHover();", System.StringComparison.Ordinal);
                int deckAt = src.IndexOf("        UpdateDeckHover();", System.StringComparison.Ordinal);
                Assert.IsTrue(tickAt > 0, "每帧必须解析卡池行悬浮（TickRowHover）");
                Assert.IsTrue(deckAt > tickAt,
                    "卡池行悬浮必须先于卡组板悬浮解析（两者共用一个浮层，后者会按鼠标位置覆盖它）");
            }
            finally { Free(builder, host); }
        }

        /// <summary>
        /// 【用户口径】左键搜索结果加入卡组时，卡片 UI 从列表里的卡图平滑飞到卡组框。
        /// 判据：数据 +1、飞行层真的接管了一张卡面、起飞点＝被点卡图的全局位置。
        /// 反向验证：把 `AddCard(path, thumbCtrl)` 改回 `AddCard(path)`（不传起点）⇒ 本用例红。
        /// </summary>
        public void Test左键加入卡组_卡面从列表飞进卡组框()
        {
            var builder = Make(out Node host);
            try
            {
                var working = WorkingCards(builder);
                working.Clear();
                Invoke(builder, "RefreshDeckView");

                var row = FirstPoolRow(builder, out string path);
                Assert.IsNotNull(row, "卡池应渲染出至少一行搜索结果");
                var thumb = FindFirstTextureRect(row);
                Assert.IsNotNull(thumb, "搜索结果行内应有卡图");

                var layer = (Script.UI.CardFlyLayer)Field(builder, "_addFlyLayer");
                Assert.IsNotNull(layer, "应有加入卡组的飞行层");
                Assert.AreEqual(0, layer.ActiveCount, "前置：未点击时不应有飞行中的卡");

                row.EmitSignal(Control.SignalName.GuiInput, Click(MouseButton.Left));

                Assert.AreEqual(1, working[path], "左键应把该卡加入卡组 1 张");
                Assert.AreEqual(1, layer.ActiveCount, "加入后应有一张卡面在飞（不是硬切）");
                var fly = layer.GetChild(0) as Control;
                Assert.IsNotNull(fly, "飞行层里应有卡面节点");
                Assert.IsTrue(fly.GlobalPosition.DistanceTo(thumb.GetGlobalRect().Position) < 2f,
                    "飞行起点必须是列表里的卡图位置（不能从屏幕角落凭空出现）");

                // 推进飞行：位置必须逐帧变化（smoothstep），不是"起点直接换成终点"
                Vector2 start = fly.GlobalPosition;
                layer._Process(0.15);
                Assert.IsTrue(fly.GlobalPosition.DistanceTo(start) > 1f,
                    "飞行中卡面应随时间移动（否则就是硬切）");
                layer._Process(1.0);
                Assert.AreEqual(0, layer.ActiveCount, "落地后该飞行项应结束（卡面交给卡组板）");
            }
            finally { Free(builder, host); }
        }

        /// <summary>落点纯函数：组矩形越界 ⇒ 钳进卡组框；找不到组 ⇒ 取框中心。</summary>
        public void Test加入飞行落点钳进卡组框()
        {
            var view = new Rect2(new Vector2(100f, 100f), new Vector2(400f, 300f));
            var card = new Vector2(100f, 140f);

            var inside = DeckBuilder.ComputeAddFlyTarget(new Rect2(new Vector2(150f, 160f), card), view, card);
            Assert.AreEqual(150f, inside.X, "组在框内时 X 不变");
            Assert.AreEqual(160f, inside.Y, "组在框内时 Y 不变");

            var outside = DeckBuilder.ComputeAddFlyTarget(new Rect2(new Vector2(999f, 999f), card), view, card);
            Assert.AreEqual(400f, outside.X, "越界 X 应钳到框右沿（500−100）");
            Assert.AreEqual(260f, outside.Y, "越界 Y 应钳到框下沿（400−140）");

            var none = DeckBuilder.ComputeAddFlyTarget(new Rect2(), view, card);
            Assert.AreEqual(250f, none.X, "找不到组时取框中心 X");
            Assert.AreEqual(180f, none.Y, "找不到组时取框中心 Y");
        }

        // ==================== 【2026-12-01 用户口径】搜索排除 / TK 拦截 / 非法卡红罩 ====================

        private const string TokenPath = "res://Cards/Data/PlayerCards/TK/TK001_xingshi.tres";
        private const string BannerPath = "res://Cards/Data/PlayerCards/TK/TK007_xianshoubiaozhi.tres";
        private const string ShoggothCorePath = "res://Cards/Data/PlayerCards/TK/TK011_xiugesidehexinqu.tres";

        /// <summary>先手标志 / 修格斯核心区从搜索列表彻底排除；其余 TK 仍可检索（只拦加入）。</summary>
        public void Test纯标志卡不可搜索_其它TK仍可搜()
        {
            var builder = Make(out Node host);
            try
            {
                var all = (List<string>)Field(builder, "_allPoolPaths");
                Assert.IsFalse(all.Exists(Script.IO.CardSearchIndex.IsAlternateFace), "首屏卡池不应多出转变面");
                Assert.IsTrue(all.Contains(BannerPath) && all.Contains(ShoggothCorePath),
                    "前置：两张排除卡确实存在于卡池全量里（排除发生在过滤阶段，不是删资源）");

                var search = builder.GetNode<LineEdit>("PoolPanel/SearchBox");
                var timer = (Timer)Field(builder, "_searchTimer");
                string[] banned = { "TK007", "先手标志", "TK011", "修格斯的核心区" };
                foreach (var kw in banned)
                {
                    search.Text = kw;
                    search.EmitSignal(LineEdit.SignalName.TextChanged, kw);
                    timer.EmitSignal(Timer.SignalName.Timeout);
                    var paths = (List<string>)Field(builder, "_poolPaths");
                    Assert.IsFalse(paths.Contains(BannerPath) || paths.Contains(ShoggothCorePath),
                        $"搜索「{kw}」不得返回被排除的卡（其它卡的卡文可能也提到这些词，不能要求 0 命中）");
                }

                search.Text = "TK001";
                search.EmitSignal(LineEdit.SignalName.TextChanged, "TK001");
                timer.EmitSignal(Timer.SignalName.Timeout);
                var hits = (List<string>)Field(builder, "_poolPaths");
                Assert.IsTrue(hits.Contains(TokenPath), "其它 TK 指示物仍应能检索到（只拦加入卡组）");
            }
            finally { Free(builder, host); }
        }

        /// <summary>TK 卡能被搜到、但所有加入入口都不生效；卡池行的添加按钮应显式置灰。</summary>
        public void TestTK卡可检索但不可加入卡组()
        {
            var builder = Make(out Node host);
            try
            {
                var working = WorkingCards(builder);
                working.Clear();
                Invoke(builder, "AddCard", TokenPath);
                Assert.AreEqual(0, working.Count, "TK 卡不得通过 AddCard 加入卡组");

                var search = builder.GetNode<LineEdit>("PoolPanel/SearchBox");
                search.Text = "TK001";
                search.EmitSignal(LineEdit.SignalName.TextChanged, "TK001");
                ((Timer)Field(builder, "_searchTimer")).EmitSignal(Timer.SignalName.Timeout);
                var row = FirstPoolRow(builder, out string match);
                Assert.AreEqual(TokenPath, match, "TK 卡仍应出现在搜索结果里");

                var add = System.Linq.Enumerable.First(
                    System.Linq.Enumerable.OfType<Button>(row.GetChild(0).GetChildren()), b => b.Text == "添加");
                Assert.IsTrue(add.Disabled, "TK 行的「添加」按钮应置灰，别让用户点了没反应");
                add.EmitSignal(Button.SignalName.Pressed);
                row.EmitSignal(Control.SignalName.GuiInput, Click(MouseButton.Left));
                Assert.AreEqual(0, working.Count, "按钮与整行点击都不得把 TK 卡加进卡组");
            }
            finally { Free(builder, host); }
        }

        /// <summary>同名超限 ⇒ 该同名组（多张叠放）整组盖半透明红罩；恢复合法后红罩消失。</summary>
        public void Test非法卡整组盖红色透明罩()
        {
            var builder = Make(out Node host);
            try
            {
                var working = WorkingCards(builder);
                working.Clear();
                Invoke(builder, "ClearCouncil");
                for (int i = 0; i < 3; i++) Invoke(builder, "AddCard", CardA);
                var board = builder.GetNode("DeckPanel/DeckScroll/DeckBoard");
                var group = board.GetNodeOrNull("G_JC001_tonglingmaotouying");
                Assert.IsNotNull(group, "应生成同名组节点");
                Assert.IsNull(group.GetNodeOrNull("__IllegalWash"), "3 张同名合法，不应盖红罩");

                Invoke(builder, "AddCard", CardA);   // 第 4 张 ⇒ 同名超限
                group = board.GetNodeOrNull("G_JC001_tonglingmaotouying");
                Assert.IsNotNull(group, "重建后同名组节点应仍在");
                var wash = group.GetNodeOrNull<ColorRect>("__IllegalWash");
                Assert.IsNotNull(wash, "4 张同名超限 ⇒ 整组必须盖红罩");
                Assert.IsTrue(wash.Color.A > 0f && wash.Color.R > wash.Color.G && wash.Color.R > wash.Color.B,
                    "蒙版必须是半透明红色");
                Assert.IsTrue(wash.MouseFilter == Control.MouseFilterEnum.Ignore,
                    "蒙版不得吞掉组节点的 ±/左右键交互");
                Assert.IsTrue(wash.AnchorRight > 0.9f && wash.AnchorBottom > 0.9f,
                    "红罩必须铺满整组矩形（组内叠放的每一张都遮住）");

                Invoke(builder, "RemoveCard", CardA);   // 回到 3 张 ⇒ 撤销红罩
                group = board.GetNodeOrNull("G_JC001_tonglingmaotouying");
                Assert.IsNotNull(group, "再次重建后同名组节点应仍在");
                Assert.IsNull(group.GetNodeOrNull("__IllegalWash"), "恢复合法后红罩应消失");
            }
            finally { Free(builder, host); }
        }

        public void Test天闻山庄只标最少的非棕色并与房间校验一致()
        {
            const string council = "res://Cards/Data/CouncilCards/BQ/MSBQ04_tianwenshanzhuang.tres";
            const string neutral = "res://Cards/Data/PlayerCards/JC/JC125_wuzhiluren.tres";
            const string red = "res://Cards/Data/PlayerCards/CQ/CQ012_shenyuanjuyinggailuonie.tres";
            var builder = Make(out Node host);
            try
            {
                var working = WorkingCards(builder);
                working.Clear();
                working[neutral] = 48;
                working[CardA] = 2;
                Invoke(builder, "SetCouncil", council);
                Invoke(builder, "AddCard", red);

                var board = builder.GetNode("DeckPanel/DeckScroll/DeckBoard");
                Assert.IsNotNull(board.GetNodeOrNull("G_CQ012_shenyuanjuyinggailuonie/__IllegalWash"));
                Assert.IsNull(board.GetNodeOrNull("G_JC001_tonglingmaotouying/__IllegalWash"));
                Assert.IsNull(board.GetNodeOrNull("G_JC125_wuzhiluren/__IllegalWash"));
                Assert.IsTrue(((Label)Field(builder, "_restrictionSummary")).Text.Contains("卡组不合法"));
                foreach (var child in builder.GetNode("PoolPanel/PoolPager").GetChildren())
                    Assert.IsFalse(child is Button button && button.Text == "紧凑");

                var deck = new Script.IO.DeckList();
                deck.Councils.Add(new Script.IO.DeckList.DeckEntry { TemplatePath = council, Copies = 1 });
                foreach (var pair in working)
                    deck.Cards.Add(new Script.IO.DeckList.DeckEntry { TemplatePath = pair.Key, Copies = pair.Value });
                var validator = new Script.Net.Godot.GameDeckValidator();
                Assert.IsFalse(validator.Validate(Script.IO.DeckListLoader.ToJsonText(deck), null,
                    out _, out _, out _, out var error));
                Assert.IsTrue(error?.Contains("天闻山庄") == true);

                deck.Cards.RemoveAll(entry => entry.TemplatePath == red);
                Assert.IsTrue(validator.Validate(Script.IO.DeckListLoader.ToJsonText(deck), null,
                    out _, out _, out _, out error), error);
                Invoke(builder, "RemoveCard", red);
                Assert.IsFalse(((Label)Field(builder, "_restrictionSummary")).Text.Contains("卡组不合法"));
            }
            finally { Free(builder, host); }
        }

        public void Test修格斯从搜索加入且所有排序优先并依秘社与数量加红罩()
        {
            const string council = "res://Cards/Data/CouncilCards/BQ/MSBQ02_xiugesi.tres";
            const string core = "res://Cards/Data/PlayerCards/BQ/BQ043_fanrongzheyisenhade.tres";
            const string second = "res://Cards/Data/PlayerCards/BQ/BQ044_yimiezheebeiniya.tres";
            const string firstGroup = "G_BQ043_fanrongzheyisenhade";
            const string secondGroup = "G_BQ044_yimiezheebeiniya";
            var builder = Make(out Node host);
            try
            {
                var working = WorkingCards(builder);
                working.Clear();
                Invoke(builder, "SetCouncil", council);
                Invoke(builder, "AddCard", CardA);
                var search = builder.GetNode<LineEdit>("PoolPanel/SearchBox");
                search.Text = "BQ043";
                search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
                ((Timer)Field(builder, "_searchTimer")).EmitSignal(Timer.SignalName.Timeout);
                var row = FirstPoolRow(builder, out string path);
                Assert.AreEqual(core, path);
                row.EmitSignal(Control.SignalName.GuiInput, Click(MouseButton.Left));
                Assert.AreEqual(1, working[core]);
                var board = builder.GetNode("DeckPanel/DeckScroll/DeckBoard");
                Assert.IsNull(((Node)Field(builder, "_restrictionBox")).GetNodeOrNull("CoreCharacterSelect"));
                for (int mode = 0; mode < 3; mode++)
                {
                    Assert.AreEqual(firstGroup, board.GetChild(0).Name.ToString());
                    Invoke(builder, "OnSortModeButtonPressed");
                }
                Assert.IsNull(board.GetNodeOrNull(firstGroup + "/__IllegalWash"));
                Invoke(builder, "AddCard", second);
                Assert.IsNotNull(board.GetNodeOrNull(firstGroup + "/__IllegalWash"));
                Assert.IsNotNull(board.GetNodeOrNull(secondGroup + "/__IllegalWash"));
                Invoke(builder, "RemoveCard", second);
                Assert.IsNull(board.GetNodeOrNull(firstGroup + "/__IllegalWash"));
                Invoke(builder, "SetCouncil", "res://Cards/Data/CouncilCards/JC/MSJC009_mishe.tres");
                Assert.IsNotNull(board.GetNodeOrNull(firstGroup + "/__IllegalWash"));
            }
            finally { Free(builder, host); }
        }

        public void Test任务牌卡池缩略图为竖版并显示打出费用()
        {
            var builder = Make(out Node host);
            try
            {
                var search = builder.GetNode<LineEdit>("PoolPanel/SearchBox");
                foreach (var (id, cost) in new[] { ("BQ112", "1"), ("BH059", "4") })
                {
                    search.Text = id;
                    search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
                    ((Timer)Field(builder, "_searchTimer")).EmitSignal(Timer.SignalName.Timeout);
                    var row = FirstPoolRow(builder, out _);
                    var thumb = row.GetChild(0).GetChild<TextureRect>(0);
                    Assert.IsTrue(thumb.CustomMinimumSize.Y > thumb.CustomMinimumSize.X);
                    Assert.AreEqual(cost, thumb.GetNode<Label>("TaskPlayCost").Text);
                }
            }
            finally { Free(builder, host); }
        }

        public void Test秘社限定遮罩与白名单外张数超过额度才标红()
        {
            const string armor = "res://Cards/Data/PlayerCards/CQ/CQ036_fangbaogouzhuangtiba.tres";
            var builder = Make(out Node host);
            try
            {
                var working = WorkingCards(builder);
                working.Clear();
                var board = builder.GetNode("DeckPanel/DeckScroll/DeckBoard");
                Invoke(builder, "SetCouncil", "res://Cards/Data/CouncilCards/JC/MSJC009_mishe.tres");
                Invoke(builder, "AddCard", armor);
                Assert.IsNotNull(board.GetNodeOrNull("G_CQ036_fangbaogouzhuangtiba/__IllegalWash"));
                Assert.IsTrue(string.Join("\n", (List<string>)Invoke(builder, "CollectDeckViolations")).Contains("仅限【帷幕守望】"));
                Invoke(builder, "SetCouncil", "res://Cards/Data/CouncilCards/JC/MSJC001_weimushouwang.tres");
                Assert.IsNull(board.GetNodeOrNull("G_CQ036_fangbaogouzhuangtiba/__IllegalWash"));

                var yellow = new[] { "JC001_tonglingmaotouying", "JC003_weimuhuwei", "JC004_lichangfashi", "JC005_liejieshu" };
                foreach (string councilId in new[] { "MSJC013_jishizhe", "MSJC015_yinshi" })
                {
                    working.Clear();
                    foreach (string id in yellow) working[$"res://Cards/Data/PlayerCards/JC/{id}.tres"] = 3;
                    Invoke(builder, "SetCouncil", $"res://Cards/Data/CouncilCards/JC/{councilId}.tres");
                    foreach (string id in yellow) Assert.IsNull(board.GetNodeOrNull($"G_{id}/__IllegalWash"));

                    Invoke(builder, "AddCard", "res://Cards/Data/PlayerCards/JC/JC008_lingnengjifa.tres");
                    foreach (string id in yellow) Assert.IsNotNull(board.GetNodeOrNull($"G_{id}/__IllegalWash"));
                    Assert.IsNotNull(board.GetNodeOrNull("G_JC008_lingnengjifa/__IllegalWash"));
                }
            }
            finally { Free(builder, host); }
        }

        // ==================== 辅助 ====================

        /// <summary>
        /// 实例化真 `DeckBuilder.tscn` 并挂进场景树（触发 `_Ready` ⇒ 建面板、绑控件）。
        /// 宿主不能是 `tree.Root`：套件在 `TestsRunner._Ready` 里同步跑，此刻 Root 正在
        /// "busy setting up children"，`AddChild` 会**只报 ERROR 不抛异常**地失败 ⇒ `_Ready` 不跑 ⇒ 假绿。
        /// </summary>
        private static DeckBuilder Make(out Node host)
        {
            var scene = GD.Load<PackedScene>(ScenePath);
            Assert.IsNotNull(scene, $"卡组编辑场景应可加载：{ScenePath}");
            var builder = scene.Instantiate<DeckBuilder>();
            Assert.IsNotNull(builder, "DeckBuilder 应可实例化");

            host = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                ? (Node)GameManager.Instance
                : (Engine.GetMainLoop() as SceneTree)?.Root;
            Assert.IsNotNull(host, "应有可用的挂载宿主");
            host.AddChild(builder);
            return builder;
        }

        private static void Free(Node builder, Node host)
        {
            if (builder == null || !GodotObject.IsInstanceValid(builder)) return;
            if (host != null && GodotObject.IsInstanceValid(host) && builder.GetParent() == host)
                host.RemoveChild(builder);
            builder.QueueFree();
        }

        private static object Invoke(object target, string method, params object[] args)
        {
            var mi = target.GetType().GetMethod(method,
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            Assert.IsNotNull(mi, $"{target.GetType().Name}.{method} 必须存在");
            // 【2026-11-22】被测方法新增了可选参数（如 `AddCard(path, flyFrom = null)`）：
            // 反射 Invoke **不会**自动补可选参数，缺参会抛 TargetParameterCountException。
            // 这里显式用 `Type.Missing` 让 Binder 填默认值，既兼容"只传必填"的旧用例，
            // 也允许用例显式传第二个参数。
            var ps = mi.GetParameters();
            if (args.Length < ps.Length)
            {
                var full = new object[ps.Length];
                System.Array.Copy(args, full, args.Length);
                for (int i = args.Length; i < ps.Length; i++)
                {
                    Assert.IsTrue(ps[i].IsOptional, $"调用 {method} 时第 {i + 1} 个参数不是可选参数，必须显式传入");
                    full[i] = System.Type.Missing;
                }
                args = full;
            }
            return mi.Invoke(target, args.Length == 0 ? null : args);
        }

        private static Dictionary<string, int> WorkingCards(object builder)
        {
            var f = builder.GetType().GetField("_workingCards",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(f, "DeckBuilder._workingCards 字段应存在");
            return (Dictionary<string, int>)f.GetValue(builder);
        }

        private static object Field(object target, string name)
        {
            var f = target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(f, $"{target.GetType().Name}.{name} 字段应存在");
            return f.GetValue(target);
        }

        /// <summary>
        /// 取卡池第一行，并把首张卡图**预热**进 `_texCache` 后重建一页：
        /// 测试同步执行、渐进填图还停在 `await` 上，不预热的话行里与悬浮浮层都拿不到纹理
        /// （会被误判成"悬浮不弹"，其实是图没到）。
        /// </summary>
        private static PanelContainer FirstPoolRow(DeckBuilder builder, out string path)
        {
            var list = builder.GetNode<VBoxContainer>("PoolPanel/PoolScroll/PoolList");
            var paths = (List<string>)Field(builder, "_poolPaths");
            Assert.IsTrue(list.GetChildCount() > 0 && paths != null && paths.Count > 0,
                "卡池应渲染出至少一行搜索结果");
            path = paths[0];

            var data = Script.IO.CardTemplateLookup.LoadPlayerByPath(path);
            Assert.IsNotNull(data, $"首张卡模板应可载入：{path}");
            string img = Script.UI.CardUI.ResolveCardImagePath(data.UID);
            Assert.IsFalse(string.IsNullOrEmpty(img), "首张卡应能推出卡图路径");
            var tex = Script.UI.CardArtStore.Get(img);
            Assert.IsNotNull(tex, $"前置：首张卡图应可加载（{img}）");

            ((Dictionary<string, Texture2D>)Field(builder, "_texCache"))[img] = tex;
            Invoke(builder, "RefreshPoolView");

            list = builder.GetNode<VBoxContainer>("PoolPanel/PoolScroll/PoolList");
            Assert.IsTrue(list.GetChildCount() > 0, "重建后卡池仍应有结果");
            return list.GetChild(0) as PanelContainer;
        }

        /// <summary>该控件是否被登记为"整行悬浮热区"（`_rowHoverAreas` 的键）。</summary>
        private static bool RowHoverRegistered(object builder, Control control)
        {
            var f = builder.GetType().GetField("_rowHoverAreas",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(f, "DeckBuilder._rowHoverAreas 字段应存在");
            var dict = f.GetValue(builder) as System.Collections.IDictionary;
            Assert.IsNotNull(dict, "_rowHoverAreas 应是字典");
            return dict.Contains(control);
        }

        private static TextureRect FindFirstTextureRect(Node root)
        {            if (root is TextureRect tr) return tr;
            foreach (var c in root.GetChildren())
            {
                var hit = FindFirstTextureRect(c);
                if (hit != null) return hit;
            }
            return null;
        }

        // ==================== ⑤ 【2026-11-20·用户口径】列表里右键 ＝ 同编号 −1 ====================

        /// <summary>
        /// 卡池（列表）里的一张卡：**左键加入卡组、右键把卡组里的同编号数量 −1、减到 0 直接移出**。
        ///
        /// 判据走真控件：造一条真的卡池行（`BuildCardPanel`），往它的 `gui_input` 里塞一次鼠标按下。
        /// 行本身是 `MouseFilter=Stop` 的 `PanelContainer`，右键按下的**唯一**出口就是这里
        /// ⇒ 走的是生产同一条 `RemoveCard` 路径。
        /// </summary>
        public void Test卡池行右键减一_减到0移出卡组()
        {
            var builder = Make(out Node host);
            PanelContainer row = null;
            try
            {
                var working = WorkingCards(builder);
                working.Clear();
                working[CardA] = 2;

                row = MakePoolRow(builder, CardA);
                Assert.IsNotNull(row, "应能造出一条卡池行");

                row.EmitSignal(Control.SignalName.GuiInput, Click(MouseButton.Right));
                Assert.AreEqual(1, working[CardA], "右键列表里的卡 ⇒ 卡组里同编号 −1");

                row.EmitSignal(Control.SignalName.GuiInput, Click(MouseButton.Right));
                Assert.IsFalse(working.ContainsKey(CardA), "减到 0 必须整条移出卡组（不留 0 份的脏项）");

                // 左键原交互不得被右键分支挤掉
                row.EmitSignal(Control.SignalName.GuiInput, Click(MouseButton.Left));
                Assert.AreEqual(1, working[CardA], "左键列表里的卡 ⇒ 加入卡组 1 张");
            }
            finally
            {
                // 行是**游离节点**（不进树）：`QueueFree()` 对不在树上的节点不会被执行，
                // 里面 `Label` 的 shaped text 会在引擎退出时被报成 "RID allocations … leaked at exit"，
                // 那条 ERROR 会被日志层兜底判成整轮失败 ⇒ 这里必须 `Free()` 立即释放。
                if (row != null && GodotObject.IsInstanceValid(row)) row.Free();
                Free(builder, host);
            }
        }

        /// <summary>
        /// 行与缩略图都必须 `AcceptEvent()`：`PanelContainer` 是缩略图的父控件，
        /// 缩略图那层不吞事件时同一次点击会**冒泡到行上再执行一次**（左键 +2、右键 −2）。
        /// </summary>
        public void Test卡池行点击必须先吞事件()
        {
            using var f = FileAccess.Open("res://Script/UI/DeckBuilder.cs", FileAccess.ModeFlags.Read);
            Assert.IsNotNull(f, "必须能读到 DeckBuilder.cs");
            string src = f.GetAsText();

            Assert.IsTrue(src.Contains("panel.AcceptEvent(); AddCard(path, thumbCtrl)"),
                "行的左键必须先 AcceptEvent 再加入（否则一次点击 +2），并把卡图作为飞行动画起点");
            Assert.IsTrue(src.Contains("panel.AcceptEvent(); RemoveCard(path)"),
                "行的右键必须先 AcceptEvent 再减一（否则一次点击 −2）");
            Assert.IsTrue(src.Contains("thumbCtrl.AcceptEvent(); AddCard(path, thumbCtrl)"),
                "缩略图左键同样先吞事件、再加入");
            Assert.IsTrue(src.Contains("thumbCtrl.AcceptEvent(); RemoveCard(path)"),
                "缩略图右键也要吞事件并按同编号 −1");
        }

        private static InputEventMouseButton Click(MouseButton button)
            => new InputEventMouseButton { ButtonIndex = button, Pressed = true };

        /// <summary>借生产的 `BuildCardPanel` 造一条卡池行（反射只为拿到私有方法，行为与卡池完全一致）。</summary>
        private static PanelContainer MakePoolRow(DeckBuilder builder, string path)
        {
            var data = Script.IO.CardTemplateLookup.LoadPlayerByPath(path);
            Assert.IsNotNull(data, $"应能载入卡牌模板：{path}");
            var mi = builder.GetType().GetMethod("BuildCardPanel",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(mi, "DeckBuilder.BuildCardPanel 应存在");
            object[] args = { path, data, null, null };   // 末位是 out 缩略图
            return mi.Invoke(builder, args) as PanelContainer;
        }

        /// <summary>清布局内纹理缓存：否则 `_Ready` 里卡池已把图装进 `_texCache`，测不到"未到货"。</summary>
        private static void ClearTexCache(object builder)        {
            var f = builder.GetType().GetField("_texCache",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(f, "DeckBuilder._texCache 字段应存在");
            (f.GetValue(builder) as Dictionary<string, Texture2D>)?.Clear();
        }

        /// <summary>
        /// 【2026-11-29】提示/确认弹窗已从 `AcceptDialog / ConfirmationDialog` 改成**自绘场景内弹窗**
        /// （用户要求"点弹窗外面就能关"；Window 默认做不到）⇒ 这里按字段取面板，
        /// 再把里面所有 Label 按顺序收出来（第 1 个＝标题、第 2 个＝正文）。
        /// </summary>
        private static Control FindModal(Node builder)
        {
            var f = builder.GetType().GetField("_deckModal",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            return f?.GetValue(builder) as Control;
        }

        private static List<Label> ModalLabels(Node builder)
        {
            var labels = new List<Label>();
            var modal = FindModal(builder);
            if (modal == null) return labels;
            CollectLabels(modal, labels);
            return labels;
        }

        private static void CollectLabels(Node n, List<Label> into)
        {
            if (n is Label l) into.Add(l);
            foreach (var c in n.GetChildren()) CollectLabels(c, into);
        }
    }
}
