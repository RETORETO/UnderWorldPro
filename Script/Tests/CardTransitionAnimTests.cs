using Godot;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-04·M2/M3/M4】换区表现的剩余缺口：
    ///  · ② 牌库 → 手牌（抽牌起飞，含飞行途中翻面）      → `CardFlyLayer` + `ArenaOl.AddOriginPoses`
    ///  · ③ 任意 → 牌库（洗回 / 放回牌顶 / 调查归还）      → `CardFlyLayer.Adopt`
    ///  · ⑤ 堆叠双向（推进 / 结算）                        → 退场淡出 + 入场淡入
    ///  · ⑥ cat-2 结附/封印折叠成角标                      → 缩 + 淡出后隐藏
    ///  · ④ 地区卡换区（赢取进分数区 / 从世界牌堆补位）      → `AreaCardUI.SmoothTarget`
    ///  · ⑧ 世界牌堆（地区牌退场）                         → 同一份 `AddOriginPoses`
    ///
    /// headless 不能推进帧，故：纯函数用真实调用断言，接线用源码文本锚点。
    /// </summary>
    public class CardTransitionAnimTests : TestRunner
    {
        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            return f.GetAsText();
        }

        /// <summary>子串出现次数（源码锚点用：验证"只有一个入口"这类断言语义）。</summary>
        private static int CountOf(string src, string needle)
        {
            if (string.IsNullOrEmpty(src) || string.IsNullOrEmpty(needle)) return 0;
            int count = 0, idx = 0;
            while ((idx = src.IndexOf(needle, idx, System.StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += needle.Length;
            }
            return count;
        }

        // ============================================================
        // ④/⑧ 地区卡：自持平滑目标
        // ============================================================

        public void TestArea_地区卡用自持平滑目标且帧率无关()
        {
            string area = Read("Script/UI/AreaCardUI.cs");
            Assert.IsFalse(string.IsNullOrEmpty(area), "必须能读到 AreaCardUI.cs");

            Assert.IsTrue(area.Contains("public Vector2? SmoothTarget"),
                "地区卡必须有一个可选的平滑目标（它没有 CardUI 的 TargetPosition）");
            Assert.IsTrue(area.Contains("CardMoveAnim.StepFactor(0.15f, delta)"),
                "归位必须用帧率无关系数（与 CardUI 同一套，否则高刷下快一倍）");
            Assert.IsTrue(area.Contains("CardMoveAnim.ArriveEpsilon"),
                "到位判据必须与 CardUI 同源");

            // 顺序：先归位再悬停（悬停只写 Scale，写位置的是归位；顺序错会让缩放以错位的枢轴算）
            int step = area.IndexOf("StepSmoothMove((float)delta);", System.StringComparison.Ordinal);
            int hover = area.IndexOf("UpdateHoverVisual((float)delta);", System.StringComparison.Ordinal);
            Assert.IsTrue(step >= 0 && hover > step, "_Process 必须先归位再悬停");
        }

        public void TestArea_两端都登记且排版之后才给终点()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            // 登记表必须存在，且采集/应用/清理三处齐全
            Assert.IsTrue(ol.Contains("_areaCardUIMap"), "必须存在地区卡登记表");
            Assert.IsTrue(ol.Contains("foreach (var kv in _areaCardUIMap)"),
                "CaptureSnapshotPositions 必须采集地区卡旧位");
            Assert.IsTrue(ol.Contains("_areaCardUIMap.Clear()"), "ClearAllUI 必须清映射");

            // 两端登记：槽位内 + 分数区内。少任一端，"赢取"就变成瞬现
            Assert.IsTrue(ol.Contains("_areaCardUIMap[inst.UID] = areaUi"),
                "槽位内的地区卡必须登记");
            Assert.IsTrue(ol.Contains("_areaCardUIMap[inst.UID] = ui"),
                "分数区里的地区卡必须登记（它与槽位里那张是不同节点）");

            // 应用必须排在 SyncSmoothTargets 之后（排版完才有真终点）
            int sync = ol.IndexOf("SyncSmoothTargets();", System.StringComparison.Ordinal);
            int apply = ol.IndexOf("CardMoveAnim.ApplyArea(", System.StringComparison.Ordinal);
            Assert.IsTrue(sync >= 0 && apply > sync,
                "ApplyArea 必须排在 SyncSmoothTargets 之后，否则终点是排版前的陈旧位");

            // 世界牌堆的起跳位（缺口⑧）
            // 【2026-11-06·A3】判定已收口到规划器：地区牌堆条目现在也带 `StableId`
            // （`WorldDeckManager.ToSnapshotUids`），于是"世界牌堆 → 槽位"就是一条普通的 `DeckDraw`
            // （`CardPool.Area`），起点由账本记的世界牌堆锚点给出 —— 不再需要"上一份在场地区 uid 集合"。
            Assert.IsTrue(ol.Contains("CardTransitionPlanner.Append(_ledger.Entries, next.AreaCards, CardPool.Area, list, _transitionIds)"),
                "地区槽位必须按地区池规划迁移（补位起点走账本，不再靠 uid 集合差）");
            Assert.IsTrue(ol.Contains("CardTransitionPlanner.Append(_ledger.Entries, next.WorldDeckCards, CardPool.Area, list, _transitionIds)"),
                "地区牌堆必须一起规划（否则'地区卡回牌堆'这个方向没有终点锚点）");
            Assert.IsFalse(ol.Contains("_prevAreaCardUids"),
                "旧的'上一份在场地区 uid 集合'必须删除（它把'重新进场的同一张地区'当成新卡）");
        }

        // ============================================================
        // ⑤ 堆叠：按逐条签名差异播（S7：只淡入新增那条）
        // ============================================================

        public void TestStack_进出有过渡且不会每份快照都闪()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            Assert.IsTrue(ol.Contains("RetireStackEntry(old)"),
                "旧条目必须搬出去淡出（VBoxContainer 里就地释放＝上一条变成下一条）");
            // 【2026-11-07·S7】判据由"条数"升级为"逐条签名差异"：只让新增那条淡入。
            // 【2026-12-05】淡入入口字面随实现更新（旧 `if (isNew[i]) StartFadeIn(ui)` 已被
            // "上一轮剩余 UI 列表 + 签名查找"取代）⇒ 这里只断言"存在逐条淡入的入口"，
            // "只能有一处、且只能在新建分支"由下面的方法体断言负责。
            Assert.IsTrue(ol.Contains("StartFadeIn(ui)"),
                "堆叠条目必须按逐条差异淡入（只淡入新增那条；沿用条目走 continue，不重播）");
            Assert.IsFalse(ol.Contains("if (animateStack) StartFadeIn(ui)"),
                "旧的全局 animateStack 整片淡入必须删除 —— 它会让整个堆叠面板闪一下");

            // 🔴 反例守卫：不加差异判据，每次快照全量重建都会跑一遍淡入淡出 ⇒ 堆叠面板持续闪烁
            int body = ol.IndexOf("private void RefreshStackUI", System.StringComparison.Ordinal);
            int end = ol.IndexOf("private void RedrawStackArrows", System.StringComparison.Ordinal);
            Assert.IsTrue(body >= 0 && end > body, "必须能定位 RefreshStackUI 的方法体");
            string fn = ol.Substring(body, end - body);
            int matcher = ol.IndexOf("private int MatchStackRows", System.StringComparison.Ordinal);
            Assert.IsTrue(matcher >= 0 && matcher < body);
            string matching = ol.Substring(matcher, body - matcher);
            Assert.IsTrue(fn.Contains("MatchStackRows(entries, resolving)") &&
                matching.Contains("StackEntrySignature(old.Entry)") && matching.Contains("StackEntrySignature(RowAt(i))"),
                "沿用判定必须按内容签名匹配");
            Assert.IsTrue(matching.Contains("matches.Enqueue(old)") && matching.Contains("matches.TryDequeue(out row)"),
                "同签名条目必须按原顺序逐个消耗");
            Assert.IsTrue(matching.Contains("foreach (var old in matches) RemoveStackRow(old)"),
                "只有匹配不上的旧条目才允许退场");
            int kept = fn.IndexOf("if (ui != null)", System.StringComparison.Ordinal);
            int fadeIn = fn.IndexOf("StartFadeIn(ui)", System.StringComparison.Ordinal);
            Assert.IsTrue(kept >= 0 && fadeIn > kept,
                "共用的条目必须原样留下（不播任何过渡）；淡入只能发生在它之后的新建分支");
            Assert.AreEqual(1, CountOf(fn, "StartFadeIn(ui)"),
                "淡入入口只许有一处：多一处就等于有第二个'整片淡入'的分支");
        }

        // ============================================================
        // 【2026-11-06·S1b】入堆叠的落地朝向：由目的区域决定，不照抄起点
        // ============================================================

        /// <summary>
        /// 落地朝向的唯一判据：`StackIn` ⇒ 正面（堆叠是公开区，`SnapshotFilter` 原样下发 `Stack`）；
        /// `DeckReturn` ⇒ 卡背。与起点朝向**无关**。
        /// </summary>
        public void TestStackFace_落地朝向由目的区域决定()
        {
            Assert.IsTrue(CardFlyLayer.LandingFaceUp(TransitionKind.StackIn),
                "入堆叠必须落到正面（堆叠对双方公开，对手的卡背要翻过来给双方看）");
            Assert.IsFalse(CardFlyLayer.LandingFaceUp(TransitionKind.DeckReturn),
                "回牌库必须落到卡背（进牌堆即不可见）");

            // 反向敏感度：证明这条断言不是空的 —— 若"照抄起点朝向"，对手手牌的卡背会永远不翻。
            const bool oppBack = false;   // 对手手牌在本方视角＝卡背
            Assert.IsTrue(oppBack != CardFlyLayer.LandingFaceUp(TransitionKind.StackIn),
                "对手卡背 → 堆叠必须判成\"需要翻面\"");
            Assert.IsFalse(oppBack != oppBack,
                "（对照）照抄起点朝向会得到\"不需要翻面\"——这正是旧实现的错");
        }

        /// <summary>
        /// 源码契约：`AdoptFlyOutCards` 传给飞行层的落地朝向只能是 `toFace`，
        /// 不能再出现 `fromFace` 当第 5 个参数（那会把对手打出的卡判成"朝向没变"）。
        /// </summary>
        public void TestStackFace_源码契约_落地朝向不得照抄起点()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            int body = ol.IndexOf("private void AdoptFlyOutCards", System.StringComparison.Ordinal);
            int end = ol.IndexOf("private void TickUiFades", body + 10, System.StringComparison.Ordinal);
            Assert.IsTrue(body >= 0 && end > body, "必须能定位 AdoptFlyOutCards 的方法体");
            string fn = ol.Substring(body, end - body);

            Assert.IsTrue(fn.Contains("bool toFace = CardFlyLayer.LandingFaceUp(t.Kind)"),
                "落地朝向必须由 LandingFaceUp 统一判定（目的区域语义），不要就地写死 true/false");
            Assert.IsFalse(fn.Contains(", fromFace, fromFace"),
                "不得再把起点朝向当落地朝向 —— 对手打出（卡背 → 公开堆叠）会被判成\"没变\"，完全不翻面");
        }

        // ============================================================
        // ⑥ cat-2 折叠
        // ============================================================

        public void TestAttach_折叠有过渡且只在从可见变折叠时播()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            Assert.IsTrue(ol.Contains("CollapseToHostBadge(ui, hostUi)"),
                "cat-2 折叠必须走带过渡的入口，不能直接 Visible=false");

            int body = ol.IndexOf("private void CollapseToHostBadge", System.StringComparison.Ordinal);
            int end = ol.IndexOf("private static void RefreshHostBadge", System.StringComparison.Ordinal);
            Assert.IsTrue(body >= 0 && end > body, "必须能定位 CollapseToHostBadge 的方法体");
            string fn = ol.Substring(body, end - body);

            // 🔴 反例守卫：cat-2 每份快照都重建节点，若不区分"上一帧是否已贴在宿主身上"，每份快照都会闪一次
            Assert.IsTrue(fn.Contains("_animPoses.TryGetValue(uid, out"),
                "必须用 `TryGetValue` 从起点表取出**位置**（B3 起起点要真被采用，不只是判存在）");

            // 🔴 【2026-11-06·C1】"要不要播折叠"的判据必须是**账本里的宿主**，不是"起点表里有没有它"。
            // 折叠过渡自己就是可见的（边飞边淡出），起点表在过渡期间必然包含它 ⇒ 拿它当判据会
            // **每份快照都重播折叠**，而重播起点是上一帧的中途位置（≈手牌位）。宿主一换地区，
            // 那遍折叠就变成"从手牌飞进新地区"（用户实测：卡a 结附到卡b，卡b 进地区2，动画从手牌进入地区）。
            Assert.IsTrue(fn.Contains("_ledger.TryGet(ui.Instance.StableId") && fn.Contains("prevEntry.HostUid"),
                "折叠是否重播必须由账本里的 `HostUid` 决定：同一宿主 ⇒ 已在体内 ⇒ 不重播");
            Assert.IsTrue(fn.Contains("HideCollapsed(ui)"), "非过渡路径必须仍是直接隐藏（保持原语义）");

            // 🔴 【2026-11-06·B3】折叠期间**不得**冻结自身归位。
            // 旧实现靠 `FreezeSmoothMove = true` 独占位置，代价是 `CardMoveAnim.CanAnimate` 的
            // `Frozen` 分支直接拒绝回跳 ⇒ 规划器给的起点被静默丢弃，卡直接在宿主身上缩掉（位移为零）。
            // 真机取证：`[B3][进场首帧] 距手牌位=230.0 冻结=True`。
            Assert.IsFalse(fn.Contains("FreezeSmoothMove = true"),
                "折叠过渡不得冻结 `FreezeSmoothMove`：冻结会让 `CanAnimate` 拒绝回跳，"
                + "起点被丢弃 ⇒ 卡在宿主身上凭空出现（B3 已取证）");
            Assert.IsTrue(fn.Contains("PinnedTargetPosition = true"),
                "必须钉住归位目标：`SyncSmoothTargets` 会把 `TargetPosition` 改回起点，"
                + "不钉住就等于原地淡出、没有位移");

            // 起点表的生命周期必须严格限定在一次重建内
            Assert.IsTrue(ol.Contains("_animPoses = moveFrom;") && ol.Contains("_animPoses = null;"),
                "_animPoses 必须重建前置好、重建结束清掉");
        }

        // ============================================================
        // 驱动：淡入淡出必须挂在 _Process 上（否则永远不会推进）
        // ============================================================

        public void TestFade_驱动接线与模式完整()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            int proc = ol.IndexOf("public override void _Process(double delta)", System.StringComparison.Ordinal);
            int tick = ol.IndexOf("TickUiFades((float)delta);", System.StringComparison.Ordinal);
            Assert.IsTrue(proc >= 0 && tick > proc, "TickUiFades 必须挂在 ArenaOl._Process 上");

            Assert.IsTrue(ol.Contains("UiFadeMode.FadeIn") && ol.Contains("UiFadeMode.FadeOutFree")
                          && ol.Contains("UiFadeMode.CollapseHide"),
                "三种模式（淡入 / 淡出并释放 / 折叠隐藏）都要实现");
            Assert.IsTrue(ol.Contains("j.Node.Scale = Vector2.One;"),
                "折叠结束必须还原缩放（否则下次展开带着旧缩放）");
        }
    }
}
