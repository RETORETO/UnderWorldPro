using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-03·M0】卡面朝向（可见/不可见）与翻面动画。
    ///
    /// 三条用户口径：
    ///  ① 可见→可见：始终正面；② 不可见→不可见：始终背面（对手视角看"手牌派遣暗藏"就是这条）；
    ///  ③ 可见↔不可见：播翻面动画，且**翻面期间屏蔽该卡的悬浮 UI**。
    ///
    /// headless 无法推进帧，故：判定/曲线/真值表用真实调用断言，接线顺序用源码文本锚点。
    /// 改之前先读 `CardFlipAnim` 与 `CardFaceRule` 的类注释。
    /// </summary>
    public class CardFlipAnimTests : TestRunner
    {
        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            return f.GetAsText();
        }

        // ============================================================
        // ① 压缩曲线（纯数学）
        // ============================================================

        public void TestFlip_压缩曲线形状()
        {
            Assert.IsTrue(Mathf.Abs(CardFlipAnim.SquashX(0f) - 1f) < 1e-4f,
                $"起点必须全宽（实得 {CardFlipAnim.SquashX(0f)}）");
            Assert.IsTrue(Mathf.Abs(CardFlipAnim.SquashX(0.5f) - CardFlipAnim.MinWidthScale) < 1e-4f,
                $"中点必须收到最窄（实得 {CardFlipAnim.SquashX(0.5f)}，期望 {CardFlipAnim.MinWidthScale}）");
            Assert.IsTrue(Mathf.Abs(CardFlipAnim.SquashX(1f) - 1f) < 1e-4f,
                $"终点必须回到全宽（实得 {CardFlipAnim.SquashX(1f)}）");

            // 前后半段各自单调
            float prev = 1f;
            for (int i = 1; i <= 20; i++)
            {
                float v = CardFlipAnim.SquashX(i / 40f);   // 0 → 0.5
                Assert.IsTrue(v <= prev + 1e-4f, $"前半段必须单调收窄（t={i / 40f:0.000} v={v} prev={prev}）");
                prev = v;
            }
            prev = CardFlipAnim.MinWidthScale;
            for (int i = 21; i <= 40; i++)
            {
                float v = CardFlipAnim.SquashX(i / 40f);   // 0.5 → 1
                Assert.IsTrue(v >= prev - 1e-4f, $"后半段必须单调展开（t={i / 40f:0.000} v={v} prev={prev}）");
                prev = v;
            }

            // 对称：翻过去与翻回来观感一致
            for (int i = 1; i < 10; i++)
            {
                float t = i / 10f;
                Assert.IsTrue(Mathf.Abs(CardFlipAnim.SquashX(t) - CardFlipAnim.SquashX(1f - t)) < 1e-4f,
                    $"曲线应对称（t={t}）");
            }

            // 越界钳制：不得为负、不得 >1（否则 Scale 取负会把卡镜像翻过来）
            Assert.IsTrue(CardFlipAnim.SquashX(-3f) > 0f && CardFlipAnim.SquashX(-3f) <= 1f, "t<0 必须被钳制");
            Assert.IsTrue(CardFlipAnim.SquashX(9f) > 0f && CardFlipAnim.SquashX(9f) <= 1f, "t>1 必须被钳制");
        }

        // ============================================================
        // ② 该不该翻（四组合 + 排除集）
        // ============================================================

        public void TestFlip_四组合与排除集()
        {
            var ok = new MoveAnimFlags { HasFrom = true, VisibleInTree = true };

            // —— 用户口径的三层规则 ——
            Assert.IsFalse(CardFlipAnim.ShouldFlip(true, true, ok), "正→正：保持正面，不翻");
            Assert.IsFalse(CardFlipAnim.ShouldFlip(false, false, ok), "背→背：保持背面，绝不闪一下正面");
            Assert.IsTrue(CardFlipAnim.ShouldFlip(true, false, ok), "正→背：必须翻面（手牌→派遣暗藏·本方视角）");
            Assert.IsTrue(CardFlipAnim.ShouldFlip(false, true, ok), "背→正：必须翻面（现身/入墓）");

            // —— 排除集与位移共用同一份 flags，杜绝两套门禁漂移 ——
            Assert.IsFalse(CardFlipAnim.ShouldFlip(true, false,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = false }), "折叠成角标的成员不翻");
            Assert.IsFalse(CardFlipAnim.ShouldFlip(true, false,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = true, ProcessDisabled = true }),
                "牌库/堆叠卡 `_Process` 不跑，翻了没人推进");
            Assert.IsFalse(CardFlipAnim.ShouldFlip(true, false,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = true, InStack = true }), "堆叠条目不翻");
            Assert.IsFalse(CardFlipAnim.ShouldFlip(true, false,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = true, InBadgePeek = true }), "角标镜像卡不翻");
            Assert.IsFalse(CardFlipAnim.ShouldFlip(true, false,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = true, InSubWindow = true }), "子窗口内不翻");
            Assert.IsFalse(CardFlipAnim.ShouldFlip(true, false,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = true, IsDragging = true }), "拖拽中不翻（跟手优先）");
            Assert.IsFalse(CardFlipAnim.ShouldFlip(true, false,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = true, Frozen = true }), "冻结卡不翻");
        }

        // ============================================================
        // ③ 朝向真值表（`CardFaceRule.IsFaceUpCore`，逐行对齐既有硬编码）
        // ============================================================

        public void TestFace_朝向真值表()
        {
            // 常规可见区 ⇒ 正面（手牌/墓地/资产/争夺区/分数/秘社/堆叠/结附/封印正面）
            foreach (var z in new[]
            {
                CardZone.Hand, CardZone.Graveyard, CardZone.AssetZone, CardZone.AreaZone,
                CardZone.AttachedZone, CardZone.SealedZone, CardZone.CouncilZone,
                CardZone.ScoreZone, CardZone.Stack,
            })
                Assert.IsTrue(CardFaceRule.IsFaceUpCore(false, z, false, false, 1, 1),
                    $"{z} 常规卡必须正面朝上");

            // 隐藏占位（对手手牌 / 双方牌库 / 世界牌堆）⇒ 背面
            Assert.IsFalse(CardFaceRule.IsFaceUpCore(true, CardZone.Hand, false, false, 2, 1),
                "对手手牌占位必须背面");

            // 牌库对双方恒背
            Assert.IsFalse(CardFaceRule.IsFaceUpCore(false, CardZone.Deck, false, false, 1, 1),
                "牌库必须背面（本方视角也是卡背）");

            // 暗藏 ⇒ 背面
            Assert.IsFalse(CardFaceRule.IsFaceUpCore(false, CardZone.AreaZone, true, false, 1, 1),
                "暗藏者必须背面，否则等于把身份亮给对手");

            // 背面封印（JC119）：封印者本人正面、他人背面、不过滤时正面
            Assert.IsTrue(CardFaceRule.IsFaceUpCore(false, CardZone.SealedZone, false, true, 1, 1),
                "背面封印对封印者本人可见（正面）");
            Assert.IsFalse(CardFaceRule.IsFaceUpCore(false, CardZone.SealedZone, false, true, 1, 2),
                "背面封印对其他人必须背面");
            Assert.IsTrue(CardFaceRule.IsFaceUpCore(false, CardZone.SealedZone, false, true, 1, 0),
                "viewerSeat<=0 = 不过滤（服务端自省/测试）⇒ 正面");
            Assert.IsTrue(CardFaceRule.IsFaceUpCore(false, CardZone.SealedZone, false, false, 1, 2),
                "正面封印对所有人可见");
        }

        // ============================================================
        // ④ 视角分流：同一笔"手牌 → 派遣暗藏"，两个视角必须得出相反结论
        // ============================================================

        public void TestFace_视角分流_手牌派遣暗藏()
        {
            const int actor = 1, opponent = 2;

            // 本方视角：手牌是正面（自己看得见）→ 场上暗藏是背面 ⇒ 正→背 ⇒ 翻面
            bool ownHandBefore = CardFaceRule.IsFaceUpCore(false, CardZone.Hand, false, false, actor, actor);
            bool ownAreaAfter = CardFaceRule.IsFaceUpCore(false, CardZone.AreaZone, true, false, actor, actor);
            Assert.IsTrue(ownHandBefore, "本方手牌必须正面");
            Assert.IsFalse(ownAreaAfter, "派遣后暗藏必须背面");
            Assert.IsTrue(CardFlipAnim.ShouldFlip(ownHandBefore, ownAreaAfter,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = true }), "本方视角必须翻面");

            // 对手视角：手牌是隐藏占位（背面）→ 场上暗藏是背面 ⇒ 背→背 ⇒ **不翻**
            bool oppHandBefore = CardFaceRule.IsFaceUpCore(true, CardZone.Hand, false, false, actor, opponent);
            bool oppAreaAfter = CardFaceRule.IsFaceUpCore(false, CardZone.AreaZone, true, false, actor, opponent);
            Assert.IsFalse(oppHandBefore, "对手手牌在本视角是隐藏占位 ⇒ 背面");
            Assert.IsFalse(oppAreaAfter, "场上暗藏在本视角也是背面");
            Assert.IsFalse(CardFlipAnim.ShouldFlip(oppHandBefore, oppAreaAfter,
                new MoveAnimFlags { HasFrom = true, VisibleInTree = true }),
                "对手视角必须一路背面 —— 且占位实例没有正面卡图，翻了就是一整片空白");
        }

        // ============================================================
        // ⑤ 源码契约：渲染面与权威朝向分离、悬浮让位
        // ============================================================

        public void TestFlip_源码契约_渲染面与权威朝向分离且悬浮让位()
        {
            string ui = Read("Script/UI/CardUI.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ui), "必须能读到 CardUI.cs");

            // 渲染面必须能脱离 IsFaceUp 单独改（翻面前半段拨回旧面），否则新节点第一帧就是结果
            Assert.IsTrue(ui.Contains("private void ApplyFaceVisual(bool isFaceUp)"),
                "必须存在只改渲染面的 ApplyFaceVisual");
            Assert.IsTrue(ui.Contains("ApplyFaceVisual(fromFaceUp)"),
                "BeginFlip 必须把画面拨回旧面");

            // 悬浮让位：翻面期间不响应 enter（否则每帧 Scale 被抹平、还会二次位移）
            int guard = ui.IndexOf("if (_flipping) return;", System.StringComparison.Ordinal);
            int policy = ui.IndexOf("CardHoverPolicy.For(zone, IsHandContext, StackedMode)", System.StringComparison.Ordinal);
            Assert.IsTrue(guard >= 0 && policy > guard,
                "翻面判定必须排在悬浮策略之前（翻面期间屏蔽悬浮 UI）");
            Assert.IsTrue(ui.Contains("CardPreviewBus.EndHover(this);"),
                "翻面开始必须关掉整卡浮层（上面挂的是翻面前的卡面）");

            // 翻面写 Scale，必须排在 hover 之后才不会被抹平
            int hover = ui.IndexOf("UpdateHoverVisual((float)delta);", System.StringComparison.Ordinal);
            int step = ui.IndexOf("StepFlip((float)delta);", System.StringComparison.Ordinal);
            Assert.IsTrue(hover >= 0 && step > hover,
                "StepFlip 必须排在 UpdateHoverVisual 之后（两者都写 Scale，翻面要赢）");

            // 冻结/拖拽分支必须把翻面收尾，否则画面停在半张脸
            Assert.IsTrue(ui.Contains("CancelFlip();"), "拖拽/冻结必须中断翻面并落到权威面");
        }

        // ============================================================
        // ⑥ 源码契约：原地翻面也播（不看位移距离）、不引 Tween
        // ============================================================

        public void TestFlip_源码契约_原地翻面也播且不引Tween()
        {
            string anim = Read("Script/UI/CardMoveAnim.cs");
            Assert.IsFalse(string.IsNullOrEmpty(anim), "必须能读到 CardMoveAnim.cs");
            Assert.IsTrue(anim.Contains("CardFlipAnim.ShouldFlip(old.FaceUp, cui.IsFaceUp, flags)"),
                "翻面判定必须以「旧姿态的朝向 vs 新节点朝向」为输入");
            Assert.IsTrue(anim.Contains("cui.BeginFlip(old.FaceUp, cui.IsFaceUp)"),
                "翻面必须在 ApplyAll 里启动（与位移同一份起点、同一份 flags）");

            string flip = Read("Script/UI/CardFlipAnim.cs");
            Assert.IsFalse(string.IsNullOrEmpty(flip), "必须能读到 CardFlipAnim.cs");
            // 翻面不看位移距离 ⇒ "没动、只是翻过来"（效果把 IsCovert 置反）同样播
            Assert.IsFalse(flip.Contains("MinDistance"),
                "翻面判定不得掺位移阈值 —— 原地翻面也必须播");
            Assert.IsFalse(flip.Contains("MinDistance") && anim.Contains("ShouldAnimate(old.Pos"),
                "不得把翻面塞进位移门禁");
            Assert.IsFalse(flip.Contains("CreateTween("), "不得引入 Tween（与 _Process 抢同一属性）");
            Assert.IsFalse(anim.Contains("CreateTween("), "CardMoveAnim 也不得引入 Tween");

            // 门禁放宽：同区视觉状态变化也要抓起点（否则原地翻面与横置让位都不播）
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsTrue(ol.Contains("HasVisualStateChange(prev, next)"),
                "结构变化之外，暗藏/横置/背面封印变化也必须抓起点");
        }

        // ============================================================
        // ⑦ 【2026-11-04·用户反馈"翻面不明显"】光照 / 高度 / 抬升三条补充曲线
        // ============================================================

        public void TestFlip_光照与高度与抬升曲线()
        {
            // —— 亮度：受光满 → 最暗 → 受光满；与宽度同形（正面转开多少，受光就少多少）——
            Assert.IsTrue(Mathf.Abs(CardFlipAnim.Shade(0f) - 1f) < 1e-4f,
                $"起点必须满亮（实得 {CardFlipAnim.Shade(0f)}）");
            Assert.IsTrue(Mathf.Abs(CardFlipAnim.Shade(0.5f) - CardFlipAnim.ShadeFloor) < 1e-4f,
                $"中点必须最暗（实得 {CardFlipAnim.Shade(0.5f)}，期望 {CardFlipAnim.ShadeFloor}）");
            Assert.IsTrue(Mathf.Abs(CardFlipAnim.Shade(1f) - 1f) < 1e-4f,
                $"终点必须回到满亮（实得 {CardFlipAnim.Shade(1f)}）");
            Assert.IsTrue(CardFlipAnim.ShadeFloor > 0.2f,
                "最暗不得低于 20%，否则读作\"卡消失了\"而不是\"转过去了\"");

            // 亮度与宽度必须同相位：中点同时达到极值，否则"最暗"会落在还没变窄的帧上
            Assert.IsTrue(Mathf.Abs(CardFlipAnim.Shade(0.5f) - CardFlipAnim.ShadeFloor) < 1e-4f
                          && Mathf.Abs(CardFlipAnim.SquashX(0.5f) - CardFlipAnim.MinWidthScale) < 1e-4f,
                "亮度与宽度的极值必须在同一帧（t=0.5），否则明暗与侧棱错位");
            for (int i = 1; i < 10; i++)
            {
                float t = i / 10f;
                Assert.IsTrue(Mathf.Abs(CardFlipAnim.Shade(t) - CardFlipAnim.Shade(1f - t)) < 1e-4f,
                    $"亮度曲线应对称（t={t}）");
            }

            // —— 高度：1 → 1+Bulge → 1（sin 曲线，与宽度不同形，才有立体感）——
            Assert.IsTrue(Mathf.Abs(CardFlipAnim.BulgeY(0f) - 1f) < 1e-4f, "起点高度不得变");
            Assert.IsTrue(Mathf.Abs(CardFlipAnim.BulgeY(0.5f) - (1f + CardFlipAnim.BulgeAmount)) < 1e-4f,
                $"中点必须最高（实得 {CardFlipAnim.BulgeY(0.5f)}）");
            Assert.IsTrue(Mathf.Abs(CardFlipAnim.BulgeY(1f) - 1f) < 1e-4f, "终点高度必须回到 1");
            Assert.IsTrue(CardFlipAnim.BulgeAmount > 0f && CardFlipAnim.BulgeAmount < 0.3f,
                "膨胀幅度要克制（>0 才有效果，<0.3 才不会顶到相邻卡）");

            // —— 抬升：0 → LiftPx → 0，且恒非负（只会往上抬，不会往下掉）——
            Assert.IsTrue(Mathf.Abs(CardFlipAnim.Lift(0f)) < 1e-4f, "起点不得位移");
            Assert.IsTrue(Mathf.Abs(CardFlipAnim.Lift(0.5f) - CardFlipAnim.LiftPx) < 1e-4f,
                $"中点必须抬到最高（实得 {CardFlipAnim.Lift(0.5f)}）");
            Assert.IsTrue(Mathf.Abs(CardFlipAnim.Lift(1f)) < 1e-4f, "终点必须归位");
            for (int i = 0; i <= 20; i++)
                Assert.IsTrue(CardFlipAnim.Lift(i / 20f) >= -1e-4f, $"抬升量不得为负（t={i / 20f:0.00}）");

            // —— 时长：低于 0.25s 会被"同时进行的位移"淹没 ——
            Assert.IsTrue(CardFlipAnim.Duration >= 0.25f,
                $"翻面时长 {CardFlipAnim.Duration}s 太短，可读性下限约 0.25s");
        }

        // ============================================================
        // ⑧ 源码契约：三个视觉信号同帧写、复位置回"当前意图"、上浮并入目标位
        // ============================================================

        public void TestFlip_源码契约_三信号同帧且复位不吞高亮()
        {
            string ui = Read("Script/UI/CardUI.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ui), "必须能读到 CardUI.cs");

            // ① 宽度与亮度必须在同一处写（拆两处必然漂移成"先变窄后变暗"）
            int pose = ui.IndexOf("private void ApplyFlipPose(float t)", System.StringComparison.Ordinal);
            Assert.IsTrue(pose >= 0, "必须存在 ApplyFlipPose（宽度/亮度/高度三个信号的唯一落点）");
            int squash = ui.IndexOf("CardFlipAnim.SquashX(t)", System.StringComparison.Ordinal);
            int shade = ui.IndexOf("CardFlipAnim.Shade(t)", System.StringComparison.Ordinal);
            int bulge = ui.IndexOf("CardFlipAnim.BulgeY(t)", System.StringComparison.Ordinal);
            Assert.IsTrue(squash > pose && shade > pose && bulge > pose,
                "宽度/亮度/高度三者都必须在 ApplyFlipPose 内落地");
            Assert.IsTrue(ui.Contains("Modulate = new Color(b.R * shade, b.G * shade, b.B * shade, b.A);"),
                "亮度必须乘到 Modulate（只改 Scale 读作\"压扁\"，不是\"转过去\"）");

            // ② 上浮必须并入目标位，不能直写 GlobalPosition（会被 _Process 插值覆盖）
            Assert.IsTrue(ui.Contains("_targetPosition + HoverOffset() + FlipOffset()"),
                "翻面上浮必须并入平滑目标位");
            Assert.IsFalse(ui.Contains("GlobalPosition = _targetPosition + HoverOffset() + FlipOffset()"),
                "不得直写 GlobalPosition");

            // ③ 复位必须按"当前意图"，否则翻面期间被置过高亮的卡会被写回纯白
            Assert.IsTrue(ui.Contains("Modulate = _targetHighlight ? TargetHighlightColor : Colors.White;"),
                "收尾与高亮必须共用同一份颜色常量与同一份意图判断");
            Assert.IsTrue(ui.Contains("if (_flipping) return;"),
                "翻面期间 SetTargetHighlight 只记意图、不写渲染（否则每帧被压暗覆盖）");

            // ④ 中断与正常结束必须走同一个收尾（否则某条分支会漏复位 Scale/Modulate）
            int end = ui.IndexOf("private void EndFlipState()", System.StringComparison.Ordinal);
            Assert.IsTrue(end >= 0, "必须存在统一的 EndFlipState");
            int cancel = ui.IndexOf("private void CancelFlip()", System.StringComparison.Ordinal);
            Assert.IsTrue(cancel > end, "CancelFlip 必须复用 EndFlipState（不得各写一份复位）");
        }

        // ============================================================
        // ⑨ 【2026-11-22·用户报障「闪烁缺少 UI 动画表现」】
        //
        // 用户口径：「动画上需要被闪烁的卡**翻面再翻面**（现身和潜伏都已经有动画表现），
        // **不能因为卡前后状态是一致的自动省略中间态动画**」。
        //
        // 根因：`Flicker` 在一次结算内"潜伏 → 立刻现身"，净朝向不变 ⇒
        //  ① `ShouldFlip(正, 正)` 恒 false（那句判据本身正确，普通换面不该在没换面时闪一下）；
        //  ② 快照里 `IsCovert` 前后一模一样 ⇒ `SnapshotDiff` 一条指令都不发、`ArenaOl` 走零变化捷径。
        // 解法：服务端 `CardInstance.SetCovert` 累计翻面次数 `FaceFlipCount`，随快照下行；
        // 客户端按**增量**判"翻过两次" ⇒ 播两段（`CardUI.BeginFlicker`）。
        // ============================================================

        public void TestSettledCardWakesForMotionAndReuse()
        {
            var parent = new Control();
            var card = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn").Instantiate<CardUI>();
            parent.AddChild(card);
            try
            {
                Assert.IsNotNull(AttachForFlickerTest(parent));
                card.AllowMotionSleep = true;
                Assert.IsFalse(card.IsPhysicsProcessing(), "Transform notifications must not enable physics ticks");
                void Rest()
                {
                    card.GlobalPosition = card.TargetPosition;
                    card._Process(1.0 / 60);
                    Assert.IsFalse(card.IsProcessing(), "Settled card should stop processing");
                }
                Rest();
                card.TargetPosition += new Vector2(40, 0);
                Assert.IsTrue(card.IsProcessing());
                Rest();
                parent.Position += new Vector2(20, 0);
                card.ForceUpdateTransform();
                Assert.IsTrue(card.IsProcessing(), "Parent movement must wake the card");
                Rest();
                card.BeginZoneScale(.5f);
                Assert.IsTrue(card.IsProcessing());
                card.ResetVisualScale();
                Rest();
                parent.RemoveChild(card);
                parent.AddChild(card);
                Assert.IsTrue(card.IsProcessing(), "Pooled card must wake when reused");
                Rest();
                card.SetFace(true);
                card.BeginFlip(true, false);
                Assert.IsTrue(card.IsProcessing() && card.IsFlipping);
            }
            finally { parent.Free(); }
        }

        private static Node AttachForFlickerTest(Node node)
        {
            if (node == null) return null;
            // 与 `CardZoneScaleAnimTests` 同一套挂载口径：优先挂到 `GameManager`（场景树根在
            // "正在搭建子节点"时 `AddChild` 会被 Godot 拒绝 ⇒ `Node::add_child` 报 data.blocked）。
            var host = global::GameManager.Instance != null && GodotObject.IsInstanceValid(global::GameManager.Instance)
                ? (Node)global::GameManager.Instance
                : (Engine.GetMainLoop() as SceneTree)?.Root;
            if (host == null) return null;
            host.AddChild(node);
            return node.IsInsideTree() ? host : null;
        }

        /// <summary>计数语义：只在**真翻面**时 +1；同面重设不计数（否则每次投影都会多算一次）。</summary>
        public void TestFlicker_翻面计数只认真翻面()
        {
            var tmpl = new PlayerCardData
            {
                UID = "flk_probe",
                CardName = "闪烁计数探针",
                CategoryFlag = CardCategory.Character,
                Defense = 3,
            };
            var c = new CardInstance(tmpl);
            Assert.AreEqual(0, c.FaceFlipCount, "新建实例计数为 0");

            c.SetCovert(false);   // 本就是正面
            Assert.AreEqual(0, c.FaceFlipCount, "同面重设不得计数（`SetCovert` 首行早退）");

            c.SetCovert(true);
            Assert.AreEqual(1, c.FaceFlipCount, "正面→背面 +1");
            c.SetCovert(true);
            Assert.AreEqual(1, c.FaceFlipCount, "重复置背不再计数");

            c.SetCovert(false);
            Assert.AreEqual(2, c.FaceFlipCount, "背面→正面 +1");
            Assert.IsFalse(c.IsCovert);
            Assert.AreEqual(2, c.FaceFlipCount,
                "闪烁＝一次结算内 SetCovert(true) + 现身复位 ⇒ 恰好 +2，而净朝向仍为正面（这就是要靠计数才能看见的原因）");

            // 与真实入口对照：`Flicker` 走的正是这两步（`EffectEngine` 的 Flicker 分支）
            string ee = Read("Script/Manager/EffectEngine.cs");
            Assert.IsTrue(ee.Contains("ActionVerb.Flicker"),
                "EffectEngine 必须有 Flicker 分支（否则本条计数语义无从适用）");
        }

        /// <summary>增量 → 播放次数真值表（`CardFlipAnim.FlickerPlays`）。</summary>
        public void TestFlicker_增量真值表()
        {
            Assert.AreEqual(0, CardFlipAnim.FlickerPlays(0, 0), "没翻面 ⇒ 不播");
            Assert.AreEqual(0, CardFlipAnim.FlickerPlays(5, 5), "计数不变 ⇒ 不播");
            Assert.AreEqual(0, CardFlipAnim.FlickerPlays(5, 6),
                "单次换面（潜伏/现身）⇒ 交给 `ShouldFlip` 播一段，这里不得重复播");
            Assert.AreEqual(1, CardFlipAnim.FlickerPlays(5, 7), "翻两次 ⇒ 一次「翻面再翻面」");
            Assert.AreEqual(1, CardFlipAnim.FlickerPlays(5, 8),
                "闪烁 + 一次真换面 ⇒ 只取整对数（余数交给普通翻面，否则会多播一段）");
            Assert.AreEqual(2, CardFlipAnim.FlickerPlays(5, 9), "同一份快照落进两次闪烁 ⇒ 播两次");
            Assert.AreEqual(0, CardFlipAnim.FlickerPlays(9, 5),
                "计数回退（重建/重连换了实例）⇒ 不得倒着播");
            Assert.AreEqual(0, CardFlipAnim.FlickerPlays(0, 40),
                "增量大到 20 对 ⇒ 只能是重连/重建拿到的新快照，按对数播会连续翻十几秒 ⇒ 一律不播");
            Assert.AreEqual(0, CardFlipAnim.FlickerPlays(0, CardFlipAnim.MaxFlickerPlays * 2 + 2),
                "刚好越过上限也必须判成重连（边界不能靠运气）");
        }

        /// <summary>
        /// 真 `CardUI`：闪烁必须**播两段**且中间看得见背面；权威朝向全程不变。
        /// 反向验证：把 `BeginFlicker` 改成 `BeginFlip(faceUpNow, faceUpNow)`（或在
        /// `fromFaceUp == toFaceUp` 处早退）⇒ 本用例红在"中间态缺失"。
        /// </summary>
        public void TestFlicker_真控件两段翻面且中间态可见()
        {
            var scene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn");
            Assert.IsNotNull(scene, "CardUI.tscn 必须可加载");
            var card = scene.Instantiate<CardUI>();
            var host = AttachForFlickerTest(card);
            Assert.IsNotNull(host, "CardUI 需入树才有 `_Ready`");
            try
            {
                card.SetFace(true);
                Assert.IsTrue(card.VisualFaceUp, "前置：正面的卡");
                Assert.IsFalse(card.IsFlipping);

                // 普通翻面入口在"没换面"时必须拒绝（这条是既有语义，不能被闪烁顺手改坏）
                card.BeginFlip(true, true);
                Assert.IsFalse(card.IsFlipping, "净朝向不变 ⇒ `BeginFlip` 必须拒绝（普通换面不许闪一下）");

                card.BeginFlicker(true);
                Assert.IsTrue(card.IsFlipping, "闪烁必须真的起动画（用户报障就是这里什么都没发生）");

                // 第一段后半段：画面必须已经翻到**背面**（中间态不许省略）
                card._Process(CardFlipAnim.Duration * 0.6f);
                Assert.IsFalse(card.VisualFaceUp,
                    "第一段 t≈0.6 时画面必须是背面 —— 跳过中间态就是用户说的『闪烁没有动画』");
                Assert.IsTrue(card.IsFaceUp, "权威朝向（快照投影）全程不变，变的是画面");
                Assert.IsTrue(card.IsFlipping, "还没翻完，不得提前收尾");
                Assert.IsTrue(card.Modulate.R < 0.99f, "翻面必须同时压暗（只压扁读作『被挤了』）");

                // 跨过第一段末尾：立刻接第二段（不回 EndFlipState），此时仍显示背面
                card._Process(CardFlipAnim.Duration * 0.5f);
                Assert.IsTrue(card.IsFlipping, "两段之间不得收尾（收尾会复位 Scale/Modulate ⇒ 中间闪白）");
                Assert.IsFalse(card.VisualFaceUp, "第二段前半段从背面起翻");

                // 第二段后半段：翻回正面
                card._Process(CardFlipAnim.Duration * 0.6f);
                Assert.IsTrue(card.VisualFaceUp, "第二段 t≈0.6 必须回到正面");
                Assert.IsTrue(card.IsFlipping);

                // 收尾：落到权威面、动画停止
                card._Process(CardFlipAnim.Duration * 0.5f);
                Assert.IsFalse(card.IsFlipping, "两段都翻完必须停止");
                Assert.IsTrue(card.VisualFaceUp, "收尾落到权威面（正面）");
                Assert.IsTrue(Mathf.Abs(card.Scale.X - card.RestVisualScale) < 1e-3f,
                    $"收尾必须复位宽度（实得 {card.Scale.X}，期望 {card.RestVisualScale}）");
            }
            finally
            {
                if (host != null && GodotObject.IsInstanceValid(card) && card.GetParent() == host) host.RemoveChild(card);
                card?.Free();
            }
        }

        /// <summary>源码契约：计数随快照下行（含指纹/差分/整表判据），且闪烁在快照落地后按增量起播。</summary>
        public void TestFlicker_源码契约_计数下行与起播顺序()
        {
            string inst = Read("Script/Game/Entities/CardInstance.cs");
            Assert.IsFalse(string.IsNullOrEmpty(inst), "必须能读到 CardInstance.cs");
            int early = inst.IndexOf("if (IsCovert == covert) return;", System.StringComparison.Ordinal);
            int bump = inst.IndexOf("FaceFlipCount++;", System.StringComparison.Ordinal);
            Assert.IsTrue(early >= 0 && bump > early,
                "`FaceFlipCount++` 必须在『同面早退』之后（否则每次重设朝向都会多算，增量判据全废）");

            string snap = Read("Script/Net/GameSnapshot.cs");
            Assert.IsTrue(snap.Contains("public int FaceFlipCount;"),
                "`ZoneCardRef` 必须带 FaceFlipCount（不带就没有任何『翻过两次』的信息可下发）");

            string hash = Read("Script/Net/SnapshotDelta.cs");
            Assert.IsTrue(hash.Contains("MixInt(h, c.FaceFlipCount)"),
                "🔴 加字段必须同步 `ZoneCardHash`：指纹不含它 ⇒ 全表同构时服务端判『无变化』不下发");

            string diff = Read("Script/Net/SnapshotDiff.cs");
            Assert.IsTrue(diff.Contains("p.FaceFlipCount != n.FaceFlipCount"),
                "`SnapshotDiff.Changed` 必须认这一条：净朝向不变的闪烁只改计数");

            string zone = Read("Script/Manager/ZoneManager.cs");
            Assert.IsTrue(zone.Contains("FaceFlipCount = c.FaceFlipCount,"),
                "服务端投影 `ProjectCard` 必须把它写进快照");

            string ol = Read("Script/UI/ArenaOl.cs");
            int apply = ol.IndexOf("ApplySnapshot(next, poses);", System.StringComparison.Ordinal);
            int play = ol.IndexOf("PlayFlickerAnims(prev, next);", System.StringComparison.Ordinal);
            // The stack-only fast path routes its commands and returns before the rebuild.
            // Check the first routing call in the branch that actually replaces card nodes.
            Assert.IsTrue(apply >= 0, "缺少快照重建入口");
            int route = ol.IndexOf("RouteRenderCommands(cmds);", apply, System.StringComparison.Ordinal);
            int applied = ol.IndexOf("_snapshotQueue.MarkApplied(next);", apply, System.StringComparison.Ordinal);
            Assert.IsTrue(apply >= 0 && play > apply,
                "`PlayFlickerAnims` 必须在 `ApplySnapshot` **之后**（`_cardUIMap` 里才是本份快照的节点）");
            Assert.IsTrue(route > play && applied > route,
                "重建分支应先起播闪烁，再路由渲染指令，最后标记快照已应用");
            Assert.IsTrue(ol.Contains("cui.BeginFlicker(faceUpNow)"),
                "起播入口＝`CardUI.BeginFlicker`（不得复用 `BeginFlip`：净朝向不变会被它拒掉）");
        }
    }
}
