namespace Script.Tests
{
    using Script.UI;
    using System;

    /// <summary>
    /// 【2026-10-19】UI 收尾批次的**源码级契约**（headless 下点不了 UI，故用文本锚点）。
    ///
    /// ① 折叠口径（**同日二次修订**，以用户最新口径为准）：
    ///    · **资产区**：回退为**层叠平铺**（`LayoutStacked`，每张露 36px），**不再**叠成一摞 + 「×N」；
    ///    · **对手手牌**：回退为**常规平铺**（`LayoutCardsEvenly`），折叠整段（`ArrangeOpponentHandBacks` /
    ///      `LayoutCompactBacks` / `_opponentHandExpanded`）必须彻底消失，否则会又塌成一摞。
    /// ② 资产区 / 墓地区悬停展卡：两个视图都必须每帧轮询（`TickPilePeek`）——资产区回退成层叠后，
    ///    卡片互相压着，必须靠这个列表才能一次看全所有卡面。
    ///    理由与对手手牌同一课：面板是浮层，"从面板移到空白处"没有任何 hover 事件，
    ///    只用 `mouse_entered/exited` 会让面板永久挂住。
    /// ③ 联机选卡窗：`SelectZoneCard` / `SelectHandCard` / `SelectDeckCard` 必须转到
    ///    `OpenOnlineCardPickWindow`（真卡面 + 区域标签），且回包仍是 `ChoiceResult.SelectedUid`
    ///    ——协议零改动；隐藏占位由 `RebuildFromRef` 建 `IsHidden` 实例，窗内自动只画卡背。
    /// ④ 开局调度：必须走 `CardMultiPickWindow`（真卡面多选），不得退回勾选框列表。
    /// </summary>
    public class UiPilePickTests : TestRunner
    {
        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            return f.GetAsText();
        }

        /// <summary>① 资产区恢复层叠平铺、对手手牌恢复常规平铺（折叠整段不得残留）。</summary>
        public void TestPile_资产与对手手牌均已回退为平铺()
        {
            // 【单机改造·批 3】单机热座 `Arena.Layout.cs` 已删除，资产区平铺契约只剩联机侧。
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");
            Assert.IsFalse(ol.Contains("CardLayoutHelper.LayoutPile(container, cards)"),
                "联机资产区不得再调 LayoutPile");
            Assert.IsTrue(ol.Contains("CardLayoutHelper.LayoutStacked(container, cards)"),
                "联机资产区必须走 LayoutStacked");

            // 对手手牌：折叠相关的六个符号必须全部消失（留任何一个都可能被重新接回）
            foreach (var token in new[]
                     {
                         "ArrangeOpponentHandBacks", "AreAllHiddenBacks", "IsOpponentHandCtr",
                         "UpdateOpponentHandHover", "_opponentHandExpanded", "OpponentHandEdge",
                     })
            {
                Assert.IsFalse(ol.Contains(token),
                    $"对手手牌折叠残留：{token}（用户口径要的是「折叠UI回退」）");
            }
            Assert.IsTrue(ol.Contains("CardLayoutHelper.LayoutCardsEvenly(container, cards)"),
                "对手手牌必须回到常规均匀平铺（逐张牌背并排）");

            // 几何函数本身保留（有 P5LayoutMathTests 锁定），只是当前无调用点
            string helper = Read("Script/UI/CardLayoutHelper.cs");
            Assert.IsTrue(helper.Contains("public static void LayoutPile("),
                "LayoutPile 作为几何工具保留（将来做真·牌堆时复用）");
        }

        /// <summary>①b 牌叠错位封顶：张数越多步长越小，避免整叠斜出面板。</summary>
        public void TestPile_牌叠错位按总位移封顶()
        {
            // 3 张、基准 0.5、总位移上限 10 ⇒ 步长仍是 0.5（(3-1)*0.5=1 ≤ 10）
            float few = CardLayoutHelper.PileStep(3, 0.5f, 10f);
            Assert.IsTrue(global::Godot.Mathf.Abs(few - 0.5f) < 1e-4f,
                $"张数少时保留基准步长（实得 {few}）");

            // 40 张、基准 2、上限 10 ⇒ 步长被压到 10/39
            float many = CardLayoutHelper.PileStep(40, 2f, 10f);
            Assert.IsTrue(global::Godot.Mathf.Abs(many - 10f / 39f) < 1e-4f,
                $"张数多时步长压缩到 10/39（实得 {many}）");
            Assert.IsTrue(many * 39f <= 10f + 1e-3f, "总位移不得越过上限");

            float single = CardLayoutHelper.PileStep(1, 2f, 10f);
            Assert.IsTrue(global::Godot.Mathf.Abs(single) < 1e-4f, "单张牌堆没有错位");
        }

        /// <summary>② 悬停展卡必须每帧矩形轮询（两个视图都要）。</summary>
        public void TestPile_资产与墓地悬停展卡走每帧轮询()
        {
            // 【单机改造·批 3】单机 `Arena.BadgePeek.cs` 已删除，只需校验联机一份实现。
            foreach (var path in new[] { "Script/UI/ArenaOl.cs" })
            {
                string src = Read(path);
                Assert.IsFalse(string.IsNullOrEmpty(src), $"必须能读到 {path}");
                Assert.IsTrue(src.Contains("TickPilePeek"),
                    $"{path}：资产/墓地悬停必须有每帧轮询入口");
                Assert.IsTrue(src.Contains("TryAssetPile") && src.Contains("TryGravePile"),
                    $"{path}：必须同时覆盖资产区与墓地区");
                Assert.IsTrue(src.Contains("GetGlobalRect().HasPoint(mouse)"),
                    $"{path}：命中判定必须按矩形（不能用 mouse_entered/exited —— 面板浮层不受事件驱动约束）");
            }
        }

        /// <summary>②b 资产/墓地列表的**双击出口**必须分派到正确链路（JC085 墓地行动 / 其它激活）。</summary>
        public void TestPile_资产与墓地列表双击分派到墓地行动与激活链路()
        {
            // 【单机改造·批 3】单机 `Arena.BadgePeek.cs` 已删除（热座战场整体移除），
            // 双击出口契约只剩联机侧一份实现（下方）。

            // 联机：分派到 OnGraveyardPlayRequested（上行打出意图）或 OnAttachmentDoubleClicked（上行激活意图）
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");
            Assert.IsTrue(ol.Contains("ShowNear(host, title, members, OnPileMemberPicked, OnPileMemberActivated)"),
                "联机：资产/墓地列表的双击出口必须是 OnPileMemberActivated（不得是空实现 `_ => { }`）");
            Assert.IsTrue(ol.Contains("OnGraveyardPlayRequested(ui)"),
                "联机：墓地行动卡双击必须走 OnGraveyardPlayRequested（服务端校验打出）");
            Assert.IsTrue(ol.Contains("OnAttachmentDoubleClicked(ui)"),
                "联机：非墓地行动卡双击必须走 OnAttachmentDoubleClicked（上行激活意图）");
        }

        /// <summary>②c 墓地错位必须与牌库同源（`PileStep(count, 0.25f, 10f)`），不得写死 5px。</summary>
        public void TestPile_墓地错位与牌库同源()
        {
            string grave = Read("Script/UI/GraveyardZone.cs");
            Assert.IsFalse(string.IsNullOrEmpty(grave), "必须能读到 GraveyardZone.cs");
            Assert.IsTrue(grave.Contains("CardLayoutHelper.PileStep(_graveyardCards.Count, 0.25f, 10f)"),
                "墓地错位必须与牌库一致（基准 0.25px/张 + 总位移封顶 10px），不得写死 5px 导致斜出面板");
        }

        /// <summary>
        /// ②h 【2026-11-29·用户口径】PM 拾取墓地＝**墓地最上面那张**（最近进墓地、盖在最上层的那张）。
        ///
        /// 桶序＝加入顺序（`GraveyardZone.ArrangeCards` 逐张错位并 `ZIndex = i`）⇒ 桶**尾**在最上面；
        /// 改前取的是桶首（最早进墓地、被压在**最底下**的那张），与玩家直觉相反。
        /// 反向验证：改回 `InstUidOf(cards[0])` ⇒ 本用例立刻红。
        /// </summary>
        public void TestPile_PM点墓地取最上面一张()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            string body = MethodBody(ol, "private string PickPmGraveTopUidAt(");
            Assert.IsFalse(string.IsNullOrEmpty(body),
                "应有 PickPmGraveTopUidAt（PM 拾取墓地：取最上面那张）");
            Assert.IsTrue(body.Contains("InstUidOf(cards[cards.Count - 1])", System.StringComparison.Ordinal),
                "点墓地必须取桶尾（`cards[cards.Count - 1]`）＝UI 最上方 / 墓地顶");
            Assert.IsFalse(body.Contains("InstUidOf(cards[0])", System.StringComparison.Ordinal),
                "不得再取桶首（`cards[0]`＝最早进墓地、被压在下面那张）");
        }

        /// <summary>
        /// ②g 【2026-11-11·用户实测缺陷 2】PM 面板可见区优先：悬浮列表不得在面板下面抢点击。
        ///
        /// 真实根因（与 `_Input` 里那条"放行面板内落点"的分支**不是同一条路**）：
        ///  ① 资产区/墓地区的卡列表、角标展开面板，打开时机＝`_Process` 里的**纯几何轮询**
        ///     （`TickPilePeek` / `TickBadgeHover`），不经过 `_Input` ⇒ `MouseFilter=Stop` 与 `_Input` 放行都拦不住；
        ///  ② 弹出后 `ZIndex = Layers.CardHoverPreview(830)` < `Layers.PmPad(910)`，**画在面板下面**；
        ///     但 Godot 4 的 GUI 鼠标命中按**场景树子节点逆序**递归，`z_index` 只影响绘制、不影响命中；
        ///     `_badgePeek` 是运行时 `AddChild`（树序晚于 `_pmPad`）⇒ 先吃掉点击。
        ///
        /// 断言一律用**方法体切片 + 调用顺序**，不用全文件 `Contains`：判据方法自身与注释里都含
        /// `PmPadCoversPoint`，全文件匹配在把三处调用点全删之后仍然会绿 ⇒ 典型假绿。
        /// </summary>
        public void TestPile_PM面板可见区优先_不弹悬浮列表()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            // 判据本体：必须真的问面板"这个点在不在你的可见矩形里"（展开态 _body / 收起与拾取态 _strip）
            string guard = MethodBody(ol, "private bool PmPadCoversPoint(");
            Assert.IsFalse(string.IsNullOrEmpty(guard), "必须有 PmPadCoversPoint 判据（三处轮询共用）");
            Assert.IsTrue(guard.Contains("_pmPad.ContainsGlobalPoint(globalPos)"),
                "判据必须委托 PmPad.ContainsGlobalPoint（它内部已区分展开态 _body 与收起/拾取态 _strip）");

            // ① 资产区 / 墓地区列表
            string pile = MethodBody(ol, "private void TickPilePeek(");
            Assert.IsFalse(string.IsNullOrEmpty(pile), "必须能定位 TickPilePeek 方法体");
            int pileGuard = pile.IndexOf("PmPadCoversPoint(mouse)", StringComparison.Ordinal);
            int pileHit = pile.IndexOf("TryAssetPile(", StringComparison.Ordinal);
            Assert.IsTrue(pileGuard >= 0, "TickPilePeek 必须有 PmPadCoversPoint 门禁（否则面板展开时列表照样弹）");
            Assert.IsTrue(pileHit > pileGuard,
                "门禁必须排在 TryAssetPile 之前（排在后面＝已经判定命中并弹过面板，门禁失效）");
            Assert.IsTrue(pile.Contains("CollapseHoverPeeks()"),
                "门禁分支必须调 CollapseHoverPeeks（只 return 不收起，展开面板仍在，继续挡点击）");

            // ② 角标展开面板的收起
            string peek = MethodBody(ol, "private void TickBadgePeek(");
            Assert.IsFalse(string.IsNullOrEmpty(peek), "必须能定位 TickBadgePeek 方法体");
            int peekGuard = peek.IndexOf("PmPadCoversPoint(mouse)", StringComparison.Ordinal);
            int peekMember = peek.IndexOf("_badgePeek.TickMemberHover(mouse)", StringComparison.Ordinal);
            Assert.IsTrue(peekGuard >= 0, "TickBadgePeek 必须有 PmPadCoversPoint 门禁");
            Assert.IsTrue(peekGuard < peekMember,
                "门禁必须排在 TickMemberHover 之前（否则先按面板下的槽位/浮层矩形判成『在里面』就不会收起）");
            Assert.IsTrue(peek.Contains("CollapseHoverPeeks()"), "角标面板被面板遮住时必须走统一收尾（立即收起）");

            // ③ 角标胶囊 hover（否则类目面板会在面板底下被重新打开）
            string badgeHover = MethodBody(ol, "private void TickBadgeHover(");
            Assert.IsFalse(string.IsNullOrEmpty(badgeHover), "必须能定位 TickBadgeHover 方法体");
            int hoverGuard = badgeHover.IndexOf("PmPadCoversPoint(", StringComparison.Ordinal);
            int hoverTick = badgeHover.IndexOf("CardBadges.TickHover(", StringComparison.Ordinal);
            Assert.IsTrue(hoverGuard >= 0, "TickBadgeHover 必须有 PmPadCoversPoint 门禁（面板底下不许判胶囊悬停）");
            Assert.IsTrue(hoverTick > hoverGuard, "门禁必须排在 CardBadges.TickHover 之前");
            Assert.IsTrue(badgeHover.Contains("CollapseHoverPeeks()"),
                "门禁分支必须走统一收尾（EndHover + 收起），否则胶囊 hover 残留在面板底下、鼠标一移开又弹回来");

            // ④ 统一收尾本体：必须同时结束胶囊 hover 与收起展开面板（各做一半会出现"关了又弹/弹了不关"）
            string collapse = MethodBody(ol, "private void CollapseHoverPeeks(");
            Assert.IsFalse(string.IsNullOrEmpty(collapse), "必须有 CollapseHoverPeeks 统一收尾");
            Assert.IsTrue(collapse.Contains("CardBadges.EndHover()"), "收尾必须 EndHover 胶囊");
            Assert.IsTrue(collapse.Contains("_badgePeek.HideNow()"), "收尾必须收起展开面板（否则仍挡点击）");
            Assert.IsTrue(collapse.Contains("_pilePeekInside = false") && collapse.Contains("_pilePeekHost = null"),
                "收尾必须清掉资产/墓地的存活标记（否则 IsMouseInsidePileHost 会把面板永久保活）");

            // ⑤ 树序（1 帧竞态兜底）：展开面板必须被钉到 `_pmPad` 之前
            //    引擎 `process_events()` 先于 `_Process`，鼠标刚移进面板那一帧点下去时门禁还没跑。
            string ensure = MethodBody(ol, "private void EnsureBadgePeek(");
            Assert.IsFalse(string.IsNullOrEmpty(ensure), "必须有 EnsureBadgePeek 收口（取/建 + 钉树序）");
            Assert.IsTrue(ensure.Contains("PinBadgePeekBelowPad()"), "EnsureBadgePeek 必须钉树序");
            Assert.IsTrue(ensure.Contains("ActivatableProbe = IsCardActivatableForUi"),
                "探针注入不能在收口时丢掉（面板只画不判，与场上绿框同源）");

            string pin = MethodBody(ol, "private void PinBadgePeekBelowPad(");
            Assert.IsFalse(string.IsNullOrEmpty(pin), "必须有 PinBadgePeekBelowPad");
            // 🔴 【2026-11-12·Web 秘社 hover 卡死】`MoveChild` 的接收者**必须是父节点**（ArenaOl 自己），
            // 不能写成 `_badgePeek.MoveChild(_badgePeek, padIndex)`：那是在让面板移动"它自己"，
            // 引擎恒报 `ERROR: Child is not a child of this node`，树序永远钉不住 ⇒
            // 面板留在树序末尾先吃点击 + 独占期间整卡预览全丢 ⇒ 真机表现就是"hover 一下界面卡死"。
            // 这条契约以前逐字锁住了**错误写法**，本轮一并改正。
            Assert.IsFalse(pin.Contains("_badgePeek.MoveChild("),
                "不得把 _badgePeek 自己当 MoveChild 的接收者（它不是自己的子节点 ⇒ 引擎报错且树序钉不住）");
            Assert.IsTrue(pin.Contains("MoveChild(_badgePeek, padIndex)"),
                "必须由父节点调用 MoveChild 把展开面板插到 _pmPad 原位（树序＝GUI 命中优先级）");
            Assert.IsTrue(pin.Contains("_badgePeek.GetIndex() < padIndex"),
                "已在面板之前时必须早退，否则每帧 MoveChild 会抖");

            // 两个打开入口都必须**无条件**调 EnsureBadgePeek（旧的 `if (null)` 守卫会把修树序整个跳过）
            Assert.IsTrue(pile.Contains("OpenPilePeek(host, title, members)"), "资产区命中后必须进入统一打开流程");
            string pileOpen = MethodBody(ol, "private void OpenPilePeek(");
            int ensureIndex = pileOpen.IndexOf("EnsureBadgePeek()", StringComparison.Ordinal);
            Assert.IsTrue(ensureIndex >= 0 && pileOpen.IndexOf("_badgePeek.ShowNear(", StringComparison.Ordinal) > ensureIndex,
                "资产区入口必须先调 EnsureBadgePeek 再显示面板");
            string badgeEntry = MethodBody(ol, "private void ShowBadgePeek(Control host, CardBadgeKind kind)");
            Assert.IsTrue(badgeEntry.Contains("ShowBadgePeekAt(host, kind, GetGlobalMousePosition())"),
                "角标入口须将实时鼠标位置传给面板打开流程");
            string badgeOpen = MethodBody(ol, "private void ShowBadgePeekAt(");
            Assert.IsFalse(string.IsNullOrEmpty(badgeOpen), "必须能定位 ShowBadgePeekAt 方法体");
            Assert.IsTrue(badgeOpen.Contains("EnsureBadgePeek()"), "角标入口必须调 EnsureBadgePeek");
        }

        /// <summary>
        /// 取某成员的**方法体**文本：从签名处切到下一个 8 空格缩进的成员声明行。
        /// 顺序断言必须只看方法体内的调用——全文件 `Contains` 会被判据定义、注释、别处的调用点喂饱。
        /// </summary>
        private static string MethodBody(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            if (start < 0) return string.Empty;
            int end = src.Length;
            foreach (string marker in new[] { "\n        private ", "\n        public ", "\n        internal ", "\n        protected " })
            {
                int hit = src.IndexOf(marker, start + signature.Length, StringComparison.Ordinal);
                if (hit >= 0 && hit < end) end = hit;
            }
            return src.Substring(start, end - start);
        }

        /// <summary>
        /// ②d 【JC085 修复】联机"墓地行动"第二级选地区必须取 `ClientAreaManager.GetOrderedAreaUids()`，
        /// 不得用 `ClientZoneManager.GetZoneCards(AreaZone, 0)`——联机快照里地区卡注册在 `AreaManager._areas`，
        /// 不在 ZoneManager 的 `_area` 桶，后者拿不到 ⇒ areas.Count==0 ⇒ 选地区窗永远弹不出来。
        /// </summary>
        public void TestPile_联机墓地行动选地区走AreaManager()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");
            Assert.IsTrue(ol.Contains("ClientAreaManager?.GetOrderedAreaUids()"),
                "联机墓地行动选地区必须取 ClientAreaManager.GetOrderedAreaUids()（与单机 OpenGraveyardAreaChoice 同源）");
            Assert.IsFalse(ol.Contains("clientZone?.GetZoneCards(CardZone.AreaZone"),
                "联机墓地行动禁止用 ClientZoneManager.GetZoneCards(AreaZone) 拿地区（快照里地区卡注册在 AreaManager，不在该桶）");
        }

        /// <summary>
        /// ②e 【JC107 修复】选卡窗"**点窗外 ≠ 取消**"：去掉 `FocusExited` 订阅，取消只走显式"取消"按钮/关闭按钮。
        /// 用户口径："点击 HOVER 区域内卡片 UI 等效窗口内选择了同一张卡"——点 hover 面板卡走
        /// `OnPileMemberPicked → SelectByUid`（选中窗口内同一张卡），而不是触发 `FocusExited` 把选卡窗取消掉。
        /// </summary>
        public void TestPick_选卡窗点窗外不取消()
        {
            string win = Read("Script/UI/CardPickWindow.cs");
            Assert.IsFalse(string.IsNullOrEmpty(win), "必须能读到 CardPickWindow.cs");
            Assert.IsFalse(win.Contains("FocusExited += OnFocusExited"),
                "选卡窗禁止订阅 FocusExited（点窗外会触发取消，把『点 hover 面板卡』变成『取消发动』）");
            Assert.IsFalse(win.Contains("private void OnFocusExited()"),
                "选卡窗不得再有 OnFocusExited 取消处理（取消只走显式按钮）");
            Assert.IsTrue(win.Contains("public void SelectByUid(string uid)"),
                "选卡窗必须保留 SelectByUid（hover 面板点选等效窗口内选中同一张卡）");
        }

        /// <summary>
        /// ②f 【JC085 修复】联机"墓地行动"第二级选地区必须走**场上高亮地区 + 点击**（对齐单机
        /// `RequestActivateTargetSelection(isArea: true)`），不再弹「地区1/地区2/地区3」文字按钮窗。
        /// </summary>
        public void TestPile_联机墓地行动选地区走场上高亮()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");
            Assert.IsTrue(ol.Contains("_pendingGraveyardPlayUid = inst.UID"),
                "联机墓地行动选地区必须记录待打出的墓地卡 UID（地区点击后据此上行 PlayCard）");
            Assert.IsTrue(ol.Contains("请点击场上高亮的地区完成打出"),
                "联机墓地行动选地区必须走『场上高亮地区 + 点击』（用户口径），提示窗文案应引导点地区而非列文字按钮");
            Assert.IsTrue(ol.Contains("OnAreaTargetPicked"),
                "地区点击必须走统一入口 OnAreaTargetPicked（据上下文分发：服务端回 ChoiceResult / 墓地行动上行 PlayCard）");
            Assert.IsTrue(ol.Contains("_onlineTargetWindow.OnTargetPicked = OnAreaTargetPicked"),
                "提示窗 OnTargetPicked 必须接到 OnAreaTargetPicked：_Input 的场上点选分支先于 AreaSlot._GuiInput，"
                + "点地区走 PickFromArena→OnTargetPicked，置 null 会空投递（用户实测：选择地区后无法点确认）");
        }

        /// <summary>
        /// ②g 【JC005 修复】选卡窗打开期间，点场上的**候选卡**（cat-1，如结附于地区的附属）⇒
        /// 等效窗口内选中同一张卡（`SelectByUid`），而不是走默认点击（拖拽/双击激活）导致"点场上卡无反馈"。
        /// </summary>
        public void TestPick_选卡窗打开时点场上候选卡等效选中()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");
            Assert.IsTrue(ol.Contains("_onlinePickWindow.HasCard(hitCard.Instance.UID)"),
                "联机：选卡窗打开期间点场上候选卡必须走 SelectByUid（JC005 点结附于地区的附属）");
        }

        /// <summary>
        /// ②h 【2026-10-27·规则书 15.6 重写】胜负判定的三条硬口径：
        ///  ① 双方达标且同分 ⇒ **继续游戏**（不得再有"先手胜"出口；旧实现 `BreakTieByFirst` 已删）；
        ///  ② 判负时点＝"**需要抓牌而牌库为空**"（`PlayerManager.NoteDrawFailure` / `ResolveDrawFailures`），
        ///     不得回退成"牌库一空即判负"；
        ///  ③ 双方同时抓牌失败且同分 ⇒ 平局（`TriggerGameOver(0)`）。
        /// 【历史】2026-10-20 曾为"对局结束不了"补过先手胜出口；现行方案改用抓牌失败收场，
        /// 因此这些出口必须删除，否则会盖住规则要求的"继续游戏"。
        /// </summary>
        public void TestGameOver_胜负口径()
        {
            string pm = Read("Script/Manager/PlayerManager.cs");
            Assert.IsFalse(string.IsNullOrEmpty(pm), "必须能读到 PlayerManager.cs");
            Assert.IsTrue(pm.Contains("ResolveDrawFailures"),
                "抓牌失败必须有唯一收口（批次结束统一判：单方负 / 双方向比分 / 平局）");
            Assert.IsFalse(pm.Contains("BreakTieByFirst"),
                "禁止恢复『同分 → 先手胜』出口：规则 15.6 要求双方同分时继续游戏");
            Assert.IsFalse(pm.Contains("if (deck1Empty && !deck2Empty)"),
                "禁止恢复『牌库一空即判负』：判负时点是『需要抓牌而无法抓』");

            string tm = Read("Script/Manager/TurnManager.cs");
            Assert.IsFalse(string.IsNullOrEmpty(tm), "必须能读到 TurnManager.cs");
            Assert.IsTrue(tm.Contains("NoteDrawFailure"),
                "抓牌收口（DrawCardsForPlayer / DrawFromBottomForPlayer）必须登记抓牌失败");
            Assert.IsFalse(tm.Contains("_playerManager.IsDeckEmpty(1) || _playerManager.IsDeckEmpty(2)"),
                "禁止恢复『任意移动后牌库空即判负』：牌库空本身不判负");
            Assert.IsTrue(tm.Contains("if (TurnCount < 1) return;"),
                "胜负判定必须有『已开局』守卫：TurnCount<1（初始化装载/第0回合调度）时牌库可能未装完，会误判负");
        }

        /// <summary>③ 联机选卡窗：三种"从区域选一张"都走 CardPickWindow，回包仍是 SelectedUid。</summary>
        public void TestPick_联机选卡窗走真卡面且协议不变()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            Assert.IsTrue(ol.Contains("Kind.SelectZoneCard") && ol.Contains("Kind.SelectHandCard")
                          && ol.Contains("Kind.SelectDeckCard") && ol.Contains("OpenOnlineCardPickWindow(req)"),
                "墓地/手牌/牌库三种选一张必须转到联机选卡窗");

            Assert.IsTrue(ol.Contains("mgr.RebuildFromRef(r)"),
                "候选卡面必须由 OptionCardRefs 重建（隐藏占位 ⇒ IsHidden ⇒ 窗内只画卡背）");
            Assert.IsTrue(ol.Contains("SelectedUid = inst?.UID"),
                "回包必须仍是 ChoiceResult.SelectedUid（协议零改动）");
            Assert.IsTrue(ol.Contains("Cancelled = true"),
                "取消出口必须回 Cancelled（否则服务端要等超时）");
            Assert.IsTrue(ol.Contains("AllowCancel = allowCancel"),
                "是否可取消必须跟 ForceChoice 走，不能一律给取消按钮");
        }

        /// <summary>④ 开局调度：候选＝自己手牌（全 cat-1）⇒ 场上手牌多选，**不弹卡面网格窗**。</summary>
        public void TestMulligan_调度按cat1走场上手牌多选()
        {
            string win = Read("Script/UI/CardMultiPickWindow.cs");
            Assert.IsFalse(string.IsNullOrEmpty(win),
                "CardMultiPickWindow 仍保留（分类异常 / 选目标窗不可用时的兜底）");
            Assert.IsTrue(win.Contains("public void Init(CardMultiPickRequest req)"),
                "多选窗必须走 `AddChild` 之后再 `Init`（CardUI._Ready 会 SetFace(false) 盖掉正面）");

            string ol = Read("Script/UI/ArenaOl.cs");
            // 【2026-10-29·收敛执行器】原来的断言是 `Contains("CardPickChannel.Classify(cards, localSeat)")`——
            // 只证明"调用过分类器"，调了却把结果丢掉照样全绿。现在改判**统一判定 + 唯一呈现出口**。
            Assert.IsTrue(ol.Contains("CardPickChannel.Decide(cards, localSeat, multiSelect: true)"),
                "调度必须先按统一判定算出形态（自己手牌＝全 cat-1＋多选 ⇒ FieldMultiConfirm，不弹卡面窗）");
            Assert.IsTrue(ol.Contains("if (kind != PickPresentation.FieldMultiConfirm) return false;"),
                "判成非手牌多选时必须交回调用方兜底——绝不能开卡面网格窗（那正是「调度也弹选择框」的老问题）");
            Assert.IsTrue(ol.Contains("BeginMulliganFieldPick"),
                "cat-1 调度必须走『场上手牌高亮 + 左键切换 + 提示窗确认』");
            // 【2026-10-20 重构】提示窗确认不再直接绑 `SubmitMulliganPick`：手牌多选统一收口到
            // `BeginHandPick`（开局调度 / 恢复步骤手牌上限弃牌共用），确认一律走 `SubmitHandPick`
            // 再回调用方给的回调 ⇒ 这里锁"确认 → 统一提交"这条链，调度→上报由 `BeginMulliganFieldPick` 的回调保证。
            Assert.IsTrue(ol.Contains("_onlineTargetWindow.OnMultiConfirmed = SubmitHandPick;"),
                "提示窗的确认必须落到手牌多选的统一提交（BeginHandPick 内唯一接线）");
            Assert.IsTrue(ol.Contains("PlayerIntent.Kind.MulliganReport"),
                "回包仍是 MulliganReport 意图（协议零改动）");
            Assert.IsTrue(ol.Contains("new CardMultiPickWindow()"),
                "CardMultiPickWindow 只作兜底，不能删");
        }

        /// <summary>
        /// ④ 【2026-10-20 区域背景】素材尺寸与目标区域不一致时**只许裁剪、不许拉伸**。
        ///
        /// 历史上 `AreaSlot.tscn` 把 90×365 的竖条素材用默认拉伸铺到 480×200 的横条上（横向放大 5.3 倍），
        /// 人物被拉成一张饼。本契约锁死：背景一律经 `BackdropHelper`，且必须是等比铺满裁切的填充模式。
        /// </summary>
        public void TestBackdrop_区域背景只裁切不拉伸()
        {
            string helper = Read("Script/UI/BackdropHelper.cs");
            Assert.IsFalse(string.IsNullOrEmpty(helper), "必须能读到 BackdropHelper.cs");
            Assert.IsTrue(helper.Contains("KeepAspectCovered"),
                "背景必须用「等比铺满 + 溢出裁掉」的填充模式（stretch_mode = 6）");
            Assert.IsFalse(helper.Contains("StretchModeEnum.Scale"),
                "BackdropHelper 内不得出现按矩形强行拉伸的填充模式");

            foreach (string p in new[] { "Script/UI/ArenaBackdrop.cs", "Script/UI/ArenaOl.cs" })
            {
                string s = Read(p);
                Assert.IsFalse(string.IsNullOrEmpty(s), $"必须能读到 {p}");
                Assert.IsFalse(s.Contains("StretchModeEnum.Scale"),
                    $"{p}：背景不得用强行拉伸的填充模式（裁剪优先）");
            }

            // 地区槽：一个地区一张场景图，上下半区各取不同裁切窗口（否则上下两半一模一样，分不清本方/对方）
            string slot = Read("Script/UI/AreaSlot.cs");
            Assert.IsTrue(slot.Contains("ArenaBackdrop.AreaImage(_areaIndex)"),
                "地区槽必须按槽位序号取对应的场景图（四个地区视觉可区分）");
            Assert.IsTrue(slot.Contains("ArenaBackdrop.TopWindow") && slot.Contains("ArenaBackdrop.BottomWindow"),
                "上下半区必须用不同的取景窗口（否则本方/对方半边画面相同）");

            // 场景文件层也不许留着拉伸：AreaSlot.tscn 的 TextureRect 必须是 stretch_mode = 6
            string tscn = Read("Scenes/UI/AreaSlot.tscn");
            Assert.IsTrue(tscn.Contains("stretch_mode = 6"),
                "AreaSlot.tscn 的区域背景必须是 stretch_mode = 6（等比铺满裁切）");

            string bg = Read("Script/UI/ArenaBackdrop.cs");
            Assert.IsTrue(bg.Contains("\"Player1Area\"") && bg.Contains("\"Player2Area\""),
                "区域背景必须双方玩家区都铺（单机/联机同款）");

            // 【2026-10-20 用户口径】整块玩家区只铺**一张**底图，手牌/资产/秘社等 `Control` 类区域
            // 改用「黑色半透明遮罩」区分，而不是各铺各的图（每块图取景/亮度不同，拼起来像补丁）。
            Assert.IsTrue(bg.Contains("PlayerZoneImage"),
                "玩家区必须有整块底图（整块玩家区一张背景）");
            Assert.IsTrue(bg.Contains("EnsureZoneMask"),
                "手牌区/资产区/秘社区必须用黑色半透明遮罩分区");
            Assert.IsTrue(bg.Contains("HandContainer") && bg.Contains("AssetContainer") && bg.Contains("CouncilContainer"),
                "三个 Control 类区域都必须挂遮罩");
            // 手牌区不再单独铺极扁的 `手牌.jpg`（放大 2.9 倍后只剩一片糊，用户实测"几乎看不见背景"）
            Assert.IsFalse(bg.Contains("HandLeather"),
                "手牌区不得再单独铺 HandLeather（改由整块玩家区底图承担）");

            // 堆叠区（StackPanel，表头「堆叠区（后进先出）」）必须用「牌手信息」皮革面板做底
            Assert.IsTrue(bg.Contains("ApplyStackPanel") && bg.Contains("LeatherPanel"),
                "堆叠区背景必须用「牌手信息」（LeatherPanel）");

            // 层序红线：区域遮罩必须挂在区域**最底层**（卡片 UI 在它上面），且遮罩不拦截鼠标
            string bh = Read("Script/UI/BackdropHelper.cs");
            Assert.IsTrue(bh.Contains("EnsureZoneMask"),
                "BackdropHelper 必须提供区域遮罩入口");
            Assert.IsTrue(bh.Contains("host.MoveChild(mask, 0)"),
                "区域遮罩必须移到 index 0（区域色在卡片 UI 之下）");
            // 【Godot 4.7 坑】custom_maximum_size 设 (0,0) 会把控件尺寸钳成 0×0，
            // 背景整块不渲染（"争夺区背景完全没生效"的真凶）。必须是 (-1,-1) = 无上限。
            Assert.IsFalse(bh.Contains("CustomMaximumSize = Vector2.Zero"),
                "背景控件不得把 custom_maximum_size 设为 (0,0)（会钳成 0 尺寸，背景不可见）");
            Assert.IsTrue(bh.Contains("new Vector2(-1f, -1f)"),
                "清上限必须用 (-1,-1)（Godot 4.7 的 (0,0) 会钳成 0 尺寸）");

            // 争夺区（地区槽上下半区）：红/蓝必须按**座位**着色，不能按节点名写死——
            // 联机镜像视图下 Player1Area 恒为本方半边，玩家 2 视角下红蓝必须互换。
            Assert.IsTrue(slot.Contains("MirrorSeats ? 2 : 1") && slot.Contains("MirrorSeats ? 1 : 2"),
                "争夺区红/蓝必须按座位着色（镜像视角下互换）");
            Assert.IsTrue(slot.Contains("__SeatFrame"),
                "争夺区必须有可见的座位色边框（突出范围）");
            Assert.IsTrue(slot.Contains("__SeatFill"),
                "没有可用场景图时必须能退回接近纯色的座位底色");
        }
    }
}
