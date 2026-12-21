using System.Collections.Generic;
using Godot;
using Script.Net;
using Script.Game.Entities;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-14·用户实测】决策窗的「长卡文自动换行 + 窗口按内容撑大」守门。
    ///
    /// 用户原话两条，各自钉死一条用例：
    ///  ① "一张有分支的卡打出的时候需要玩家选择用哪个分支的效果，但是这类效果有的时候长度过长又没有换行，
    ///     在窗口内看不见" ⇒ `Test模式分支_…`：模式分支（`Kind.SelectEffectMode`）的按钮必须自动换行，
    ///     且窗口高度必须 ≥ 换行后的真实内容高度（旧实现按 `90 + 选项数 × 46` 猜，必然算小）。
    ///  ② "输入卡名的搜索框，通缉令这张卡正在使用，但是界面不拉大完全看不到确认按钮" ⇒
    ///     `Test卡名搜索_…`：`Kind.TextInput` 必须用宽窗，且高度要装得下「输入框 + 候选列表 240 + 确认 + 放弃」。
    ///
    /// 判据为什么是"**自己量的内容高度**"而不是 `GetCombinedMinimumSize()`：容器的缓存最小尺寸在
    /// `CustomMinimumSize` 变更后要等一次延迟重算，无头/首帧读到的是旧值——那正是这条 bug 的温床。
    /// 这里刻意断言"窗口 ≥ 我们量出来的内容"，与生产同一份算法（`ChoiceWindowLayout.MeasureContentHeight`）。
    /// </summary>
    public class ChoiceWindowLayoutTests : TestRunner
    {
        /// <summary>卡文级长句（≈ 110 字）。520 窗宽下必须换到 4 行以上，正好越过旧算法的高度猜测值。</summary>
        private const string LongTextA =
            "选择一项：将你控制的一个地区中的一张角色牌横置；若该角色牌已横置，则改为抽取一张牌，然后失去 1 点势力，"
            + "并获得 1 枚【隐秘】标志；若你无法这样做，则将本卡置入你的墓地，并从牌库顶补充一张资产牌。";

        private const string LongTextB =
            "选择一项：检视你牌库顶的三张牌，将其中任意数量的牌以任意顺序放回牌库顶，其余置入墓地并各获得 1 枚【隐秘】标志；"
            + "若你以此法置入墓地的牌不少于两张，则你可以再从牌库顶抽取一张牌，然后弃置一张手牌。";

        private const string LongTextC =
            "选择一项：从你的手牌中弃置任意数量的角色牌，每弃置一张便从牌库顶补充等量的资产牌到对应地区，"
            + "并使该地区的势力标志数量增加 1；若你没有弃置任何角色牌，则改为横置你控制的一个地区。";

        /// <summary>
        /// 把窗口挂进场景树。**不能直接用 `SceneTree.Root`**：测试跑在 `TestsRunner` 的 `_Ready` 里，
        /// 此刻父节点正在装配子节点（`add_child` 会报 "Parent node is busy setting up children" 并失败，
        /// `_Ready` 不执行 ⇒ 后面全是 NRE）。与 `CardRotatedPoseTests.AttachForTest` 同款：优先挂到常驻的
        /// `GameManager`，没有才退回根视口。
        /// </summary>
        private static Node Attach(Node node)
        {
            var tree = Engine.GetMainLoop() as SceneTree;
            Node host = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                ? GameManager.Instance
                : tree?.Root;
            Assert.IsNotNull(host, "测试必须运行在 Godot 场景树内");
            try { host.AddChild(node); } catch { /* 装配期挂不上时由下面的断言报出来 */ }
            Assert.IsTrue(node.IsInsideTree(), "窗口必须进树（否则拿不到主题字体，无法测量换行高度）");
            return host;
        }

        private static void Detach(Node host, Node node)
        {
            if (node == null || !GodotObject.IsInstanceValid(node)) return;
            if (host != null && node.GetParent() == host) host.RemoveChild(node);
            node.QueueFree();
        }

        private static List<T> Descendants<T>(Node root, string type) where T : Node
        {
            var list = new List<T>();
            if (root == null || !GodotObject.IsInstanceValid(root)) return list;
            foreach (Node n in root.FindChildren("*", type, true, false))
                if (n is T typed && GodotObject.IsInstanceValid(typed)) list.Add(typed);
            return list;
        }

        /// <summary>面板里承载选项的竖排容器（唯一的 VBoxContainer 后代）。</summary>
        private static VBoxContainer OptionsBox(Window panel)
        {
            var boxes = Descendants<VBoxContainer>(panel, "VBoxContainer");
            Assert.IsTrue(boxes.Count >= 1, "决策窗必须有一个承载选项的 VBoxContainer");
            return boxes[0];
        }

        /// <summary>
        /// 窗口高度是否装得下（内容高度 + 标题栏 + 底部留白）——放宽 1px 容忍取整。
        /// 内容**超过屏幕上限**时不要求装得下（那种情况只能靠竖滚动），改为断言窗口确实顶到了上限
        /// （即"撑到最大"，而不是又算小了）。
        /// </summary>
        private static void AssertWindowFits(Window panel, string title)
        {
            float contentH = ChoiceWindowLayout.MeasureContentHeight(OptionsBox(panel));
            float maxContent = ChoiceWindowLayout.MaxContentHeight(panel);
            if (contentH > maxContent + 1f)
            {
                int expectH = (int)Mathf.Ceil(maxContent + ChoiceWindowLayout.TitleBar + ChoiceWindowLayout.BottomMargin);
                Assert.AreEqual(expectH, panel.Size.Y,
                    $"{title}：内容 {Script.IO.WebSafeText.Int((int)Mathf.Ceil(contentH))} 超过屏幕上限，"
                    + $"窗口应顶到 {expectH}（超出部分由 ScrollContainer 竖滚，末位按钮仍可达）");
                return;
            }

            int need = ChoiceWindowLayout.TitleBar + (int)Mathf.Ceil(contentH) + ChoiceWindowLayout.BottomMargin;
            Assert.IsTrue(panel.Size.Y >= need - 1,
                $"{title}：窗口高 {panel.Size.Y} 装不下内容（需 {need}＝标题栏 {ChoiceWindowLayout.TitleBar}"
                + $" + 内容 {Script.IO.WebSafeText.Int((int)Mathf.Ceil(contentH))}"
                + $" + 底留白 {ChoiceWindowLayout.BottomMargin}）");
        }

        /// <summary>
        /// 【用户报障①】模式分支：长卡文必须换行（不能一行画到窗外），窗口要按换行后的高度撑大。
        /// 反向验证：把 `ApplyWrapTree` 摘掉 ⇒ 按钮 `AutowrapMode` 回到 Off、`CustomMinimumSize.Y` 回到 0，
        /// 窗口退回旧的 `90 + 3×46 = 228`（本用例第一条断言即红）。
        /// </summary>
        public void Test模式分支_长卡文必须换行且窗口装得下()
        {
            var req = new ChoiceRequest
            {
                PlayerId = 1,
                RequestKind = ChoiceRequest.Kind.SelectEffectMode,
                Prompt = "测试卡：选择一项",
                ForceChoice = true,
                Amount = 3,
            };
            req.OptionLabels.Add(LongTextA);
            req.OptionLabels.Add(LongTextB);
            req.OptionLabels.Add(LongTextC);

            var panel = new ChoicePromptPanel();
            var host = Attach(panel);
            try
            {
                panel.Init(req, uid => uid, _ => { });

                var buttons = Descendants<Button>(panel, "Button");
                Assert.AreEqual(4, buttons.Count, "3 个模式选项 + 「取消（不打出）」（`BuildEffectMode` 恒提供取消）");

                for (int i = 0; i < 3; i++)
                {
                    var b = buttons[i];
                    Assert.AreEqual(TextServer.AutowrapMode.WordSmart, b.AutowrapMode,
                        $"模式选项「{b.Text}」必须自动换行（否则长卡文一行画到窗外，玩家看不见整段效果）");
                    Assert.IsTrue(b.CustomMinimumSize.Y >= 44f,
                        $"模式选项「{b.Text}」换行后至少两行，最小高度实测 {b.CustomMinimumSize.Y} 应 ≥ 44"
                        + "（单行按钮约 31；换到两行即 ≥ 44）");
                }

                Assert.AreEqual(ChoiceWindowLayout.DefaultWidth, panel.Size.X, "决策窗默认宽度应统一走 ChoiceWindowLayout");
                AssertWindowFits(panel, "模式分支窗");

                int oldGuess = Mathf.Clamp(90 + buttons.Count * 46, 160, 620);   // 旧实现：按条目数猜高度
                Assert.IsTrue(panel.Size.Y > oldGuess,
                    $"窗口高 {panel.Size.Y} 必须大于旧的猜测值 {oldGuess}（旧算法装不下换行后的卡文）");
            }
            finally
            {
                Detach(host, panel);
            }
        }

        /// <summary>
        /// 【用户报障②】卡名搜索（XQ026 通缉令）：窗要加宽，且「确认」必须落在窗内。
        /// 反向验证：把 `_windowWidth` 改回 `DefaultWidth` ⇒ 第一条断言红；把 `ApplyTextLayout` 摘掉 ⇒
        /// 高度退回旧的 `90 + 4×46 = 274`，而内容（31+240+31+31+间隔）≈ 357 ⇒ 第二条红。
        /// </summary>
        public void Test卡名搜索_窗口加宽且装得下确认按钮()
        {
            var req = new ChoiceRequest
            {
                PlayerId = 1,
                RequestKind = ChoiceRequest.Kind.TextInput,
                Prompt = "通缉令：说出一个角色牌名称",
                ForceChoice = false,
            };
            for (int i = 0; i < 20; i++)
                req.OptionLabels.Add($"测试角色牌·第{i + 1}号·名字很长很长用于占位");

            var panel = new ChoicePromptPanel();
            var host = Attach(panel);
            try
            {
                panel.Init(req, uid => uid, _ => { });

                Assert.AreEqual(ChoiceWindowLayout.WideWidth, panel.Size.X,
                    "卡名搜索窗必须加宽（输入框 + 候选列表 + 确认/放弃 需要更多横向空间）");

                var buttons = Descendants<Button>(panel, "Button");
                bool hasConfirm = false, hasCancel = false;
                foreach (var b in buttons)
                {
                    if (b.Text == "确认") hasConfirm = true;
                    if (b.Text == "放弃") hasCancel = true;
                }
                Assert.IsTrue(hasConfirm, "必须存在「确认」按钮（输入卡名后靠它提交）");
                Assert.IsTrue(hasCancel, "非强制请求必须提供「放弃」");

                var lists = Descendants<ItemList>(panel, "ItemList");
                Assert.AreEqual(1, lists.Count, "卡名搜索必须有候选列表");
                Assert.IsTrue(lists[0].CustomMinimumSize.Y >= 240f,
                    $"候选列表高度 {lists[0].CustomMinimumSize.Y} 应 ≥ 240（原 170 太矮，选起来要点很多次滚动）");

                AssertWindowFits(panel, "卡名搜索窗");

                int oldGuess = Mathf.Clamp(90 + 4 * 46, 160, 620);   // 旧实现：输入框/列表/确认/放弃 四个子节点
                Assert.IsTrue(panel.Size.Y > oldGuess,
                    $"窗口高 {panel.Size.Y} 必须大于旧的猜测值 {oldGuess}"
                    + "（旧算法下「确认」被挤到窗外，用户实测『不把界面拉大完全看不到』）");
            }
            finally
            {
                Detach(host, panel);
            }
        }

        /// <summary>
        /// 勾选类决策（展示手牌 JC081 / 开局调度）用的是 `CheckBox`：这里钉住"长牌名必须换行 + 窗口装得下"。
        ///
        /// 注意（如实说明）：`CheckBox` 的文字排在勾选框图标后面，**可用宽度比控件窄 30px**
        /// （`ChoiceWindowLayout.ExtraTextInset`，headless 实测 500 宽勾选框按 470 换行）。
        /// 这 30px **没有断言守门**——它在无头下无法与"Godot 自己算出的行数"对比（换行要等一帧），
        /// 本条只保证"确实换行了、窗口按换行后的高度撑开了"；摘掉那 30px 本条仍然绿。
        /// </summary>
        public void Test勾选手牌窗_长牌名换行且窗口装得下()
        {
            var req = new ChoiceRequest
            {
                PlayerId = 1,
                RequestKind = ChoiceRequest.Kind.SelectHandCards,
                Prompt = "额外费用：勾选要展示给对手的手牌（不选＝不展示，按全额费用打出）",
                ForceChoice = false,
                NumberMin = 0,
                NumberMax = 8,
            };
            for (int i = 0; i < 8; i++)
            {
                req.OptionUids.Add($"inst_{100 + i}");   // 勾选框按 UID 建，缺了 UID 就一个都不会出来
                req.OptionLabels.Add($"第{i + 1}张·" + LongTextC);
            }

            var panel = new ChoicePromptPanel();
            var host = Attach(panel);
            try
            {
                panel.Init(req, uid => uid, _ => { });

                // `CheckBox` 继承 `Button`，按 "CheckBox" 找是找不到的（`find_children` 的类型过滤按基类算）
                var boxes = Descendants<CheckBox>(panel, "Button");
                Assert.AreEqual(8, boxes.Count, "8 张候选手牌 ⇒ 8 个勾选框");
                foreach (var cb in boxes)
                {
                    Assert.AreEqual(TextServer.AutowrapMode.WordSmart, cb.AutowrapMode,
                        $"勾选项「{cb.Text}」必须自动换行");
                    Assert.IsTrue(cb.CustomMinimumSize.Y >= 44f,
                        $"勾选项「{cb.Text}」换行后应 ≥ 44，实测 {cb.CustomMinimumSize.Y}");
                }

                AssertWindowFits(panel, "勾选手牌窗");
            }
            finally
            {
                Detach(host, panel);
            }
        }

        /// <summary>
        /// 同一条路径的另一个高频窗：双击附属/秘社卡的「选择激活效果」（`OnlineActivationChoiceWindow`）。
        /// 该窗写的是同一套 `70 + 条目数 × 46`，长效果文案同样会被裁——一并钉住。
        /// </summary>
        public void Test激活效果窗_长文案同样要换行且装得下()
        {
            var items = new List<ActivationChoiceItem>
            {
                new() { Label = LongTextA },
                new() { Label = LongTextB },
                new() { Label = LongTextC },
            };

            var win = new OnlineActivationChoiceWindow();
            var host = Attach(win);
            try
            {
                win.Init(items);

                var buttons = Descendants<Button>(win, "Button");
                Assert.AreEqual(4, buttons.Count, "3 个选项 + 取消");
                foreach (var b in buttons)
                    Assert.AreEqual(TextServer.AutowrapMode.WordSmart, b.AutowrapMode,
                        $"激活选项「{b.Text}」必须自动换行");

                AssertWindowFits(win, "激活效果窗");
            }
            finally
            {
                Detach(host, win);
            }
        }

        /// <summary>
        /// 公共按钮皮肤守门：主/次/危险三类都必须具备完整鼠标与键盘状态，且 normal/hover/pressed
        /// 不是同一块底色。反向验证：删掉任一状态 override，或把三态改回同色，本用例即红。
        /// </summary>
        public void Test公共按钮_三类角色均有完整且可辨的状态()
        {
            var roles = new (string Name, System.Action<Button> Apply)[]
            {
                ("主按钮", UITheme.ApplyPrimaryButton),
                ("次按钮", UITheme.ApplySecondaryButton),
                ("危险按钮", UITheme.ApplyDangerButton),
            };
            string[] states = { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" };
            foreach (var role in roles)
            {
                var button = new Button();
                try
                {
                    role.Apply(button);
                    foreach (string state in states)
                        Assert.IsTrue(button.HasThemeStyleboxOverride(state),
                            $"{role.Name}缺少 {state} 状态（键盘焦点也不能落回 Godot 默认皮肤）");

                    var normal = button.GetThemeStylebox("normal") as StyleBoxFlat;
                    var hover = button.GetThemeStylebox("hover") as StyleBoxFlat;
                    var pressed = button.GetThemeStylebox("pressed") as StyleBoxFlat;
                    Assert.IsNotNull(normal, $"{role.Name} normal 必须是 StyleBoxFlat");
                    Assert.IsNotNull(hover, $"{role.Name} hover 必须是 StyleBoxFlat");
                    Assert.IsNotNull(pressed, $"{role.Name} pressed 必须是 StyleBoxFlat");
                    Assert.AreNotEqual(normal.BgColor, hover.BgColor, $"{role.Name}悬停必须有反馈");
                    Assert.AreNotEqual(normal.BgColor, pressed.BgColor, $"{role.Name}按下必须有反馈");
                    Assert.AreNotEqual(button.GetThemeColor("font_color"), button.GetThemeColor("font_disabled_color"),
                        $"{role.Name}禁用文字必须可辨");
                    Assert.IsTrue(button.CustomMinimumSize.Y >= 36f, $"{role.Name}最小高度应 ≥36");
                }
                finally
                {
                    button.Free();
                }
            }
        }

        /// <summary>
        /// 三类高频弹窗的运行时同源守门：选卡窗复用现有 PanelContainer，通用窗/告知窗使用最底层
        /// DialogBackground；二者最终必须得到完全相同的背景与描边，主按钮也不得被兜底换肤覆盖。
        /// </summary>
        public void Test公共弹窗_选卡决策告知窗共用外壳与主按钮()
        {
            var pick = new CardPickWindow();
            var choice = new ChoicePromptPanel();
            var notice = new OnlineNoticeWindow();
            Node host = Attach(pick);
            Attach(choice);
            Attach(notice);
            try
            {
                pick.Init(new CardPickRequest { Title = "外壳守门", AllowCancel = true });
                var req = new ChoiceRequest
                {
                    PlayerId = 1,
                    RequestKind = ChoiceRequest.Kind.ForceChoice,
                    Prompt = "外壳守门",
                    ForceChoice = true,
                };
                req.OptionUids.Add("uid_shell");
                req.OptionLabels.Add("选项");
                choice.Init(req, uid => uid, _ => { });
                notice.Init("提示正文");

                var pickShell = DialogColors(pick);
                var choiceShell = DialogColors(choice);
                var noticeShell = DialogColors(notice);
                Assert.AreEqual(pickShell.Bg, choiceShell.Bg, "选卡窗与通用决策窗背景必须同源");
                Assert.AreEqual(pickShell.Border, choiceShell.Border, "选卡窗与通用决策窗描边必须同源");
                Assert.AreEqual(pickShell.Bg, noticeShell.Bg, "选卡窗与告知窗背景必须同源");
                Assert.AreEqual(pickShell.Border, noticeShell.Border, "选卡窗与告知窗描边必须同源");

                var pickConfirm = ButtonWithText(pick, "确认");
                var noticeConfirm = ButtonWithText(notice, "确定");
                var pickBg = (StyleBoxFlat)pickConfirm.GetThemeStylebox("normal");
                var noticeBg = (StyleBoxFlat)noticeConfirm.GetThemeStylebox("normal");
                Assert.AreEqual(pickBg.BgColor, noticeBg.BgColor, "两个窗口的主确认按钮必须同款");
                Assert.AreEqual(UITheme.Text, ButtonWithText(pick, "取消").GetThemeColor("font_color"),
                    "取消按钮应保持次按钮样式，不能抢主按钮层级");
            }
            finally
            {
                Detach(host, notice);
                Detach(host, choice);
                Detach(host, pick);
            }
        }

        public void Test选卡窗_候选角标与只读展开()
        {
            foreach (int mode in new[] { 0, 1, 2, 3 })
            {
                CardInstance Make(string id) => new CardInstance(XqLcFixRig.Probe(id), id) { ControllerId = 1 };
                var a = Make("pickHost");
                var gear = Make("gear");
                gear.AttachedTo = a;
                a.AttachedCards.Add(gear);
                a.AttachedCards.Add(Make("stale"));
                var seal = Make("seal");
                seal.SealedBy = a;
                seal.IsPlanFaceDown = true;
                a.SealedCards.Add(seal);
                a.AddCounter("时间标志", 3);
                var hidden = Make("hidden");
                hidden.IsHidden = true;
                hidden.AddCounter("时间标志", 5);
                var cards = new List<CardInstance> { a, hidden };
                Window win = mode == 0 ? new CardMultiPickWindow() : new CardPickWindow();
                Node root = Attach(win);
                try
                {
                    if (win is CardMultiPickWindow multi)
                        multi.Init(new CardMultiPickRequest { Cards = cards, ChooserId = 1, MaxCount = 2 });
                    else
                        ((CardPickWindow)win).Init(new CardPickRequest
                        {
                            Cards = cards, ChooserId = 1, PickCount = mode == 1 ? 1 : 2,
                            Areas = mode == 1 ? new() { ("area", "地区") } : new(),
                            TimeMarkerLimits = mode == 3 ? new() { [a.UID] = 3 } : null
                        });
                    var views = Descendants<CardUI>(win, "Control");
                    var ui = views.Find(c => c.Instance == a);
                    Assert.IsTrue(Descendants<Label>(ui, "Label").Exists(l => l.Text == "附属区×1"));
                    Assert.IsTrue(Descendants<Label>(ui, "Label").Exists(l => l.Text == "封印区×1"));
                    Assert.IsTrue(Descendants<CounterGlyph>(ui, "Control").Exists(g => g.Caption == "×3"));
                    Assert.IsFalse(Descendants<CounterGlyph>(views.Find(c => c.Instance == hidden), "Control").Exists(g => g.IsVisibleInTree()));
                    var peek = Descendants<PickBadgePeek>(win, "Control")[0];
                    foreach (var kind in new[] { CardBadgeKind.Attach, CardBadgeKind.Seal })
                    {
                        var pill = CardBadges.GetRelationPill(ui, kind);
                        Assert.IsTrue(peek.TryOpen(ui, kind, CardLayoutHelper.VisualGlobalRect(pill).GetCenter()));
                        var members = Descendants<CardUI>(peek, "Control").FindAll(c => c.Instance != null);
                        Assert.AreEqual(1, members.Count);
                        Assert.IsTrue(members[0].Instance == (kind == CardBadgeKind.Attach ? gear : seal));
                        Assert.AreEqual(kind == CardBadgeKind.Attach, members[0].VisualFaceUp);
                    }
                    Assert.IsFalse(win is CardPickWindow pick ? pick.HasSelection : ((CardMultiPickWindow)win).PickedCount > 0);
                }
                finally { Detach(root, win); }
            }
        }

        public void Test时间标志网格_同卡可重复分配并按下限确认()
        {
            foreach (int min in new[] { 0, 1, 4 })
            {
                var a = new CardInstance(XqLcFixRig.Probe("timeA"), "timeA") { ControllerId = 1 };
                var b = new CardInstance(XqLcFixRig.Probe("timeB"), "timeB") { ControllerId = 1 };
                a.AddCounter("时间标志", 2);
                b.AddCounter("时间标志", 3);
                var win = new CardPickWindow();
                Node host = Attach(win);
                List<CardInstance> result = null;
                try
                {
                    win.Init(new CardPickRequest
                    {
                        Cards = new() { a, b }, ChooserId = 1, PickCount = 4, MinPick = min,
                        TimeMarkerLimits = new() { [a.UID] = 2, [b.UID] = 3 },
                        OnPickedMany = cards => result = cards,
                    });
                    var confirm = ButtonWithText(win, "确认");
                    Assert.AreEqual(min > 0, confirm.Disabled);
                    if (min > 0)
                    {
                        win.SelectByUid(a.UID);
                        Assert.AreEqual(min == 4, confirm.Disabled);
                    }
                    if (min == 4)
                    {
                        win.SelectByUid(a.UID);
                        win.SelectByUid(a.UID);
                        Assert.AreEqual(2, win.CopySelectedCardUids().Length, "单卡上限");
                        win.SelectByUid(b.UID);
                        Assert.IsTrue(confirm.Disabled);
                        win.SelectByUid(b.UID);
                        win.SelectByUid(b.UID);
                        Assert.AreEqual(4, win.CopySelectedCardUids().Length, "合计上限");
                        var ui = Descendants<CardUI>(win, "Control").Find(c => c.Instance == a);
                        Assert.IsNotNull(ui);
                        using var right = new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true };
                        ui.EmitSignal(Control.SignalName.GuiInput, right);
                        Assert.IsTrue(confirm.Disabled, "撤回一个后应重新锁定确认");
                        Assert.IsTrue(Descendants<Label>(ui, "Label").Exists(l => l.Text.Contains("已选 1/2")),
                            "撤回后卡面仍应显示剩余选取数");
                        Assert.IsTrue(Descendants<Label>(win, "Label").Exists(l => l.Text.Contains("已选 3/4")));
                        win.SelectByUid(b.UID);
                    }
                    Assert.IsFalse(confirm.Disabled);
                    confirm.EmitSignal(BaseButton.SignalName.Pressed);
                    Assert.IsNotNull(result);
                    Assert.AreEqual(min, result.Count);
                    if (min == 4) Assert.AreEqual(3, result.FindAll(c => c == b).Count);
                    Assert.AreEqual(2, a.Counters["时间标志"], "窗口不得提前扣除标志");
                }
                finally { Detach(host, win); }
            }
        }

        private static (Color Bg, Color Border) DialogColors(Window window)
        {
            Control shell = window.GetNodeOrNull<Panel>(UITheme.DialogBackgroundName);
            if (shell == null)
            {
                var panels = Descendants<PanelContainer>(window, "PanelContainer");
                Assert.IsTrue(panels.Count >= 1, "未找到公共弹窗背景或既有 PanelContainer 外壳");
                shell = panels[0];
            }
            Assert.IsTrue(shell.HasThemeStyleboxOverride("panel"), "弹窗外壳必须显式使用 UITheme 皮肤");
            var style = shell.GetThemeStylebox("panel") as StyleBoxFlat;
            Assert.IsNotNull(style, "公共弹窗外壳必须是 StyleBoxFlat");
            return (style.BgColor, style.BorderColor);
        }

        private static Button ButtonWithText(Window window, string text)
        {
            foreach (var button in Descendants<Button>(window, "Button"))
                if (button.Text == text) return button;
            Assert.IsTrue(false, $"窗口缺少按钮：{text}");
            return null;
        }
    }
}
