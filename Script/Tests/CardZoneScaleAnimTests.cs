using Godot;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-04·M5】换区**尺寸过渡**（放大 / 缩小到目标区域大小）。
    ///
    /// 为什么只做"牌库 ↔ 场上"这一条：全工程玩家卡只在 `PlaceCardInContainer` 排版，
    /// 那里把 `Scale` 复位成 1、`Size` 设成 140×196 ⇒ 手牌 / 争夺区 / 资产 / 分数 / 墓地
    /// 的卡**尺寸完全相同**，没有可过渡的差异。真正不同的只有内部区域的缩略牌
    /// （牌库 100×140、世界牌堆 140×100），而玩家卡只在牌库这条路上跨区。
    ///
    /// headless 无帧推进，故：曲线与判定用真实调用断言，接线与"唯一写入口"用源码锚点。
    /// </summary>
    public class CardZoneScaleAnimTests : TestRunner
    {
        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            return f.GetAsText();
        }

        // ============================================================
        // ① 比例与门禁（纯函数）
        // ============================================================

        public void TestScale_比例取自旧宽除以新宽()
        {
            var deck = new Vector2(CardLayoutHelper.DECK_CARD_WIDTH, CardLayoutHelper.DECK_CARD_HEIGHT);
            var field = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT);

            float k = CardZoneScaleAnim.Ratio(deck, field);
            Assert.IsTrue(Mathf.Abs(k - 100f / 140f) < 1e-4f,
                $"牌库缩略牌 → 战场卡必须是 100/140（实得 {k}）");

            // 反向：战场卡缩回牌库
            Assert.IsTrue(Mathf.Abs(CardZoneScaleAnim.Ratio(field, deck) - 1.4f) < 1e-4f,
                "战场卡 → 牌库缩略尺寸必须是 1.4（放大方向同一公式）");

            Assert.IsTrue(Mathf.Abs(CardZoneScaleAnim.Ratio(field, field) - 1f) < 1e-4f,
                "同尺寸必须是 1（否则每次换区都会无端缩一下）");

            // 无效尺寸（未入树的节点 Size=0）不得算出 0 / NaN
            Assert.IsTrue(Mathf.Abs(CardZoneScaleAnim.Ratio(Vector2.Zero, field) - 1f) < 1e-4f,
                "旧尺寸无效时必须退化为 1，不能被 0 除");
            Assert.IsTrue(Mathf.Abs(CardZoneScaleAnim.Ratio(field, Vector2.Zero) - 1f) < 1e-4f,
                "新尺寸无效时必须退化为 1");

            // 钳制：脏数据不能把卡炸成灰或撑满屏
            Assert.IsTrue(Mathf.Abs(CardZoneScaleAnim.Ratio(new Vector2(10f, 14f), field)
                                    - CardZoneScaleAnim.MinRatio) < 1e-4f,
                "10/140 ≈ 0.07 必须钳到下限（否则缩成一条缝）");
            Assert.IsTrue(Mathf.Abs(CardZoneScaleAnim.Ratio(new Vector2(9999f, 9999f), field)
                                    - CardZoneScaleAnim.MaxRatio) < 1e-4f, "极大比例必须钳到上限");
        }

        public void TestScale_差异阈值()
        {
            Assert.IsTrue(CardZoneScaleAnim.ShouldScale(0.714f),
                "缩略牌 ↔ 真卡差 28%，必须播");
            Assert.IsTrue(CardZoneScaleAnim.ShouldScale(1.4f), "放大方向同样必须播");
            Assert.IsFalse(CardZoneScaleAnim.ShouldScale(1f), "同尺寸不播");
            Assert.IsFalse(CardZoneScaleAnim.ShouldScale(1.01f), "1% 差是排版噪声，不该播");
            Assert.IsFalse(CardZoneScaleAnim.ShouldScale(0.99f), "同上（负向）");

            // 系数 0 / 负数来自脏数据 ⇒ 视为"不播"，别把卡缩成不存在
            Assert.IsFalse(CardZoneScaleAnim.ShouldScale(0f), "系数 0 不得触发（否则卡消失）");
            Assert.IsFalse(CardZoneScaleAnim.ShouldScale(-1f), "负系数不得触发");
        }

        public void TestScale_与位移同速收敛()
        {
            float k = 0.714f;
            float prev = k;
            int frames = 0;
            double dt = 1.0 / 60.0;

            // 逐帧推进：必须单调逼近 1，且有限帧内到位（不能永远卡在 0.99）
            while (!CardZoneScaleAnim.Arrived(k) && frames < 600)
            {
                k = CardZoneScaleAnim.Step(k, dt, 0.11f);
                Assert.IsTrue(k >= prev - 1e-6f, $"必须是单调放大（第 {frames} 帧从 {prev} 退到 {k}）");
                prev = k;
                frames++;
            }

            Assert.IsTrue(CardZoneScaleAnim.Arrived(k),
                $"必须在有限帧内收敛到 1（实得 {k}，{frames} 帧）");
            Assert.IsTrue(frames > 20 && frames < 200,
                $"收敛节奏应跟位移同量级（实得 {frames} 帧，约 {frames / 60f:0.0}s；过快读作瞬变、过慢读作卡住）");

            // 到位后继续推进必须恒为 1（防止越过 1 反向抖动）
            for (int i = 0; i < 10; i++) k = CardZoneScaleAnim.Step(k, dt, 0.11f);
            Assert.IsTrue(Mathf.Abs(k - 1f) < 1e-6f, "到位后不得继续变化");
        }

        public void TestScale_牌库缩略比例唯一真源()
        {
            Assert.IsTrue(Mathf.Abs(CardZoneScaleAnim.DeckThumbScale
                                    - CardLayoutHelper.DECK_CARD_WIDTH / CardLayoutHelper.CARD_WIDTH) < 1e-4f,
                "牌堆缩略比例必须由 CardLayoutHelper 的常量算，禁止另写 0.714");
            Assert.IsTrue(CardLayoutHelper.DECK_CARD_WIDTH < CardLayoutHelper.CARD_WIDTH,
                "牌库缩略牌必须小于战场卡（否则这条过渡根本不存在）");
        }

        /// <summary>
        /// 【2026-11-06·B4】世界牌堆（地区牌堆）的缩略系数与等比前提。
        ///
        /// 这条锁三件事，任何一件漂了都会让"地区卡进出牌堆"露出跳变：
        ///  ① 卡背尺寸 140×100 与地区卡真身 196×140 **同比**（同为 1.4:1）⇒ 可以用一个标量表达；
        ///  ② 系数 = 140/196 = 0.714，与牌库那条数值相同但**语义不同源**；
        ///  ③ `WorldDeckZone` 渲染卡背时必须引用同一组常量（禁止再写 140/100 字面量）。
        /// </summary>
        public void TestScale_世界牌堆缩略比例与等比前提()
        {
            float k = CardZoneScaleAnim.WorldDeckThumbScale;
            Assert.IsTrue(Mathf.Abs(k - CardLayoutHelper.WORLD_DECK_CARD_WIDTH / AreaCardUI.CARD_WIDTH) < 1e-4f,
                $"世界牌堆缩略系数必须由 CardLayoutHelper 常量算（实得 {k}）");
            Assert.IsTrue(Mathf.Abs(k - 5f / 7f) < 1e-4f,
                $"地区卡真身 196×140 → 卡背 140×100 必是 5/7 ≈ 0.714（实得 {k}）");

            // 等比前提：宽高比相同 ⇒ 标量系数不会把卡片拉变形（这是"不做 Footprint"的唯一依据）
            float ratioReal = AreaCardUI.CARD_WIDTH / AreaCardUI.CARD_HEIGHT;
            float ratioThumb = CardLayoutHelper.WORLD_DECK_CARD_WIDTH / CardLayoutHelper.WORLD_DECK_CARD_HEIGHT;
            Assert.IsTrue(Mathf.Abs(ratioReal - ratioThumb) < 1e-4f,
                $"地区卡真身与牌堆卡背必须同比（{ratioReal:F4} vs {ratioThumb:F4}），否则标量系数会把卡拉变形");
        }

        /// <summary>
        /// 【2026-11-06·B4】源码契约：世界牌堆的锚点尺寸不得再用地区卡真身 196×140。
        ///
        /// 这是本批取证到的真实偏差：`FlyAnchorFor` 是"面板矩形中心 − cardSize/2"，
        /// 传 196×140 而实际卡背只有 140×100 ⇒ 落点左上角恒偏 (-28,-20)，飞行终点与牌堆中心错位。
        /// </summary>
        public void TestScale_源码契约_世界牌堆锚点按卡背尺寸算()
        {
            string src = Read("Script/UI/ArenaOl.cs");
            Assert.IsTrue(src.Contains("CardLayoutHelper.WORLD_DECK_CARD_WIDTH"),
                "ArenaOl 的牌堆锚点必须引用世界牌堆卡背尺寸常量");
            Assert.IsFalse(src.Contains("FlyAnchorFor(_worldDeckZone, new Vector2(AreaCardUI.CARD_WIDTH"),
                "牌堆锚点不得再按地区卡真身尺寸算（会偏 -28,-20）");

            string zone = Read("Script/UI/WorldDeckZone.cs");
            Assert.IsTrue(zone.Contains("CardLayoutHelper.WORLD_DECK_CARD_WIDTH")
                          && zone.Contains("CardLayoutHelper.WORLD_DECK_CARD_HEIGHT"),
                "WorldDeckZone 的卡背尺寸必须与锚点同源（否则两边尺寸再次漂开）");
        }

        // ============================================================
        // ② 真实 CardUI：起手 / 中断
        // ============================================================

        public void TestScale_CardUI起手与中断()
        {
            var card = new CardUI();
            try
            {
                Assert.IsTrue(Mathf.Abs(card.ZoneScale - 1f) < 1e-4f, "新建卡必须是标准尺寸");
                Assert.IsFalse(card.IsZoneScaling, "新建卡不该在推进");

                card.BeginZoneScale(0.5f);
                Assert.IsTrue(card.IsZoneScaling, "开始后必须处于推进态");
                Assert.IsTrue(Mathf.Abs(card.ZoneScale - 0.5f) < 1e-4f,
                    $"起手必须立刻落到起点系数（实得 {card.ZoneScale}），否则第一帧会闪一下全尺寸");
                Assert.IsTrue(Mathf.Abs(card.Scale.X - 0.5f) < 1e-4f,
                    $"Scale 必须同帧生效（实得 {card.Scale.X}）");

                card.CancelZoneScale();
                Assert.IsFalse(card.IsZoneScaling, "中断后必须停止推进");
                Assert.IsTrue(Mathf.Abs(card.ZoneScale - 1f) < 1e-4f, "中断必须直接落回标准尺寸");
                Assert.IsTrue(Mathf.Abs(card.Scale.X - 1f) < 1e-4f, "Scale 必须同步复位");

                // 差异不足阈值：不得进入推进态（否则每份快照都会无端闪缩）
                card.BeginZoneScale(1.01f);
                Assert.IsFalse(card.IsZoneScaling, "差异 < 4% 不得起动画");
            }
            finally
            {
                card.Free();
            }
        }

        // ============================================================
        // ③ 源码契约：Scale 唯一写入口、接线、不掺位移距离
        // ============================================================

        public void TestScale_源码契约_Scale唯一写入口()
        {
            string ui = Read("Script/UI/CardUI.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ui), "必须能读到 CardUI.cs");

            // 唯一出口：除 ApplyVisualScale 内部外不得再写 Scale（悬停/翻面都只更新字段）
            int count = 0;
            int at = 0;
            while ((at = ui.IndexOf("Scale = new Vector2(", at, System.StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += 10;
            }
            Assert.IsTrue(count == 0,
                $"任何函数都不得直接 `Scale = new Vector2(...)`（只允许 ApplyVisualScale 末尾写 `Scale = want;`），实得 {count} 处");
            Assert.IsTrue(ui.Contains("Scale = want;"),
                "唯一写入必须是 ApplyVisualScale 末尾的 `Scale = want;`");

            Assert.IsTrue(ui.Contains("private void ApplyVisualScale()"), "必须存在 ApplyVisualScale");
            Assert.IsTrue(ui.Contains("_flipSX * _zoneScale"), "尺寸系数必须与翻面压缩**相乘**（覆盖会丢信号）");
            Assert.IsTrue(ui.Contains("s * _zoneScale"), "尺寸系数必须与悬停放大相乘");

            // 翻面收尾只复位自己那一份：不能把区域尺寸直接写成 One
            int end = ui.IndexOf("private void EndFlipState()", System.StringComparison.Ordinal);
            int cancel = ui.IndexOf("private void CancelFlip()", System.StringComparison.Ordinal);
            Assert.IsTrue(end >= 0 && cancel > end, "必须能定位 EndFlipState");
            string endBody = ui.Substring(end, cancel - end);
            Assert.IsTrue(endBody.Contains("ApplyVisualScale()"),
                "翻面收尾必须走 ApplyVisualScale（否则会抹掉仍在进行的尺寸过渡）");
            Assert.IsFalse(endBody.Contains("Scale = Vector2.One"),
                "翻面收尾不得直接写 One（抽牌是边飞边翻边变大）");
        }

        public void TestScale_源码契约_门禁与接线()
        {
            string anim = Read("Script/UI/CardMoveAnim.cs");
            Assert.IsFalse(string.IsNullOrEmpty(anim), "必须能读到 CardMoveAnim.cs");

            // 【2026-11-20】门禁的终点不再是写死的 1：资产区卡静止尺寸是 0.714，
            // 1.0 → 0.714 必须被判成"要播"（否则手牌→资产是瞬变）。
            Assert.IsTrue(anim.Contains("CardZoneScaleAnim.ShouldScale(old.Scale, zui.RestVisualScale)"),
                "是否播尺寸过渡必须由 StartPose 的系数与**目标区域静止缩放**共同判定");
            Assert.IsTrue(anim.Contains("zui.BeginZoneScale(old.Scale)"),
                "必须由 ApplyAll 启动（与位移同一份起点）");
            Assert.IsTrue(anim.Contains("CanAnimate(flags)"),
                "尺寸过渡必须复用同一份 flags 门禁，但**不掺位移距离**");
            Assert.IsTrue(anim.Contains("public static bool CanAnimate(in MoveAnimFlags f)"),
                "门禁必须拆出 CanAnimate 供尺寸过渡使用");
            Assert.IsTrue(anim.Contains("cui.CancelZoneScale()"),
                "拖拽/冻结取消时必须落回标准尺寸");

            string ol = Read("Script/UI/ArenaOl.cs");
            // 【2026-11-06·A1】起点姿态的缩放系数改由**区域**决定（`VisualScaleOf`），
            // 不再直读实时 `Scale.X`：那个属性被三方共用（悬停 1.18 / 翻面压缩 / 尺寸过渡），
            // 直读会让"刚悬停过的卡"一换区就凭空多播一次缩放。
            Assert.IsTrue(ol.Contains("VisualScaleOf(ui)"),
                "起点采集必须记下旧视觉缩放（否则无法知道上一帧是小卡还是大卡）");
            Assert.IsFalse(ol.Contains("new CardPose(ui.GlobalPosition, ui.IsFaceUp, ui.Scale.X)"),
                "不得再直读实时 Scale：悬停 1.18 / 翻面压缩会污染起点系数");
            Assert.IsTrue(ol.Contains("new CardPose(p, false, CardZoneScaleAnim.DeckThumbScale)"),
                "抽牌起点必须记牌堆缩略系数（从 100×140 起飞）");
            Assert.IsTrue(ol.Contains("CardZoneScaleAnim.DeckThumbScale)"),
                "洗回必须把缩略系数交给飞行层");

            string fly = Read("Script/UI/CardFlyLayer.cs");
            Assert.IsTrue(fly.Contains("Mathf.Lerp(f.FromScale, f.ToScale, Progress(t))"),
                "飞行途中必须按进度从**起飞尺寸**收放到落地尺寸（资产区 0.714 起飞时不得被撑回 1.0）");
            Assert.IsTrue(fly.Contains("FromScale = "), "起飞尺寸必须显式采集并随飞行记录");
        }

        public void TestScale_源码契约_不引Tween()
        {
            foreach (var f in new[] { "Script/UI/CardZoneScaleAnim.cs", "Script/UI/CardFlyLayer.cs" })
            {
                string src = Read(f);
                Assert.IsFalse(src.Contains("CreateTween("),
                    $"{f} 不得引入 Tween（与 _Process 抢同一属性，且旧节点 QueueFree 后回调必丢）");
            }
        }

        // ============================================================
        // ⑦ 【2026-11-20·用户口径】资产区卡与牌库/墓地同尺寸（100×140）
        //
        // 实现选「逻辑仍 140×196 + 静止缩放 0.714」而不是改逻辑尺寸：
        //  · 卡内文字排版 / 角落角标 / 命中 / 横置 / 翻面曲线全都不动；
        //  · 换区尺寸过渡直接复用既有通道（`CardPose.Scale → BeginZoneScale`），
        //    只需把"收敛终点"从写死的 1 改成"本区域静止缩放"。
        // ============================================================

        private static Node AttachForTest(Node node)
        {
            var host = global::GameManager.Instance != null && GodotObject.IsInstanceValid(global::GameManager.Instance)
                ? (Node)global::GameManager.Instance
                : (Engine.GetMainLoop() as SceneTree)?.Root;
            if (host == null || node == null) return null;
            host.AddChild(node);
            return node.IsInsideTree() ? host : null;
        }

        private static void DetachForTest(Node host, Node node)
        {
            if (node == null || !GodotObject.IsInstanceValid(node)) return;
            if (host != null && node.GetParent() == host) host.RemoveChild(node);
            node.Free();
        }

        /// <summary>资产区的静止缩放＝100/140，且"要不要播尺寸过渡"必须和**终点**比（不是和 1 比）。</summary>
        public void TestScale_资产区静止缩放与牌库同尺寸()
        {
            float k = CardZoneScaleAnim.AssetThumbScale;
            Assert.IsTrue(Mathf.Abs(k - CardLayoutHelper.ASSET_CARD_WIDTH / CardLayoutHelper.CARD_WIDTH) < 1e-4f,
                $"资产区静止缩放必须是 100/140（实得 {k}）");
            Assert.IsTrue(Mathf.Abs(k - CardLayoutHelper.DECK_CARD_WIDTH / CardLayoutHelper.CARD_WIDTH) < 1e-4f,
                "资产区要与牌库/墓地同尺寸（用户口径），数值必须一致");
            Assert.IsTrue(Mathf.Abs(CardLayoutHelper.ASSET_CARD_WIDTH - CardLayoutHelper.DECK_CARD_WIDTH) < 0.01f
                          && Mathf.Abs(CardLayoutHelper.ASSET_CARD_HEIGHT - CardLayoutHelper.DECK_CARD_HEIGHT) < 0.01f,
                "100×140 与牌库缩略牌同尺寸");

            // 1.0 → 0.714 是一段真实差异（旧实现只和 1 比，会把资产区过渡判成"没差异"直接瞬变）
            Assert.IsTrue(CardZoneScaleAnim.ShouldScale(1f, k), "手牌(1.0) → 资产(0.714) 必须播尺寸过渡");
            Assert.IsTrue(CardZoneScaleAnim.ShouldScale(k, 1f), "资产(0.714) → 墓地(1.0) 必须播尺寸过渡");
            Assert.IsFalse(CardZoneScaleAnim.ShouldScale(k, k), "同为资产区不播（否则每次快照都缩一下）");

            // 收敛终点＝0.714（不是 1）
            float v = 1f;
            for (int i = 0; i < 200; i++) v = CardZoneScaleAnim.Step(v, 0.016, 0.11f, k);
            Assert.IsTrue(Mathf.Abs(v - k) < 1e-3f, $"必须收敛到资产区尺寸 0.714（实得 {v}）");
            Assert.IsTrue(CardZoneScaleAnim.Arrived(v, k), "收敛后应判到位");
            Assert.IsFalse(CardZoneScaleAnim.Arrived(v), "按默认终点 1 判就不该算到位（证明终点参数真的生效）");
        }

        /// <summary>真 `CardUI`：设了静止缩放就立刻是小卡；换区过渡从旧尺寸收到静止尺寸、中断也落回静止尺寸。</summary>
        public void TestScale_资产卡真控件按静止缩放收敛()
        {
            var scene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn");
            Assert.IsNotNull(scene, "CardUI.tscn 必须可加载");
            var card = scene.Instantiate<CardUI>();
            var host = AttachForTest(card);
            Assert.IsNotNull(host, "CardUI 需入树才有 `_Ready`");
            try
            {
                float k = CardZoneScaleAnim.AssetThumbScale;
                Assert.IsTrue(Mathf.Abs(card.RestVisualScale - 1f) < 1e-4f, "默认静止缩放＝1（战场/手牌/墓地）");

                card.SetRestVisualScale(k);
                Assert.IsTrue(Mathf.Abs(card.RestVisualScale - k) < 1e-4f, "静止缩放应被记住");
                Assert.IsTrue(Mathf.Abs(card.Scale.X - k) < 1e-3f,
                    $"设完立刻就是资产区尺寸（实际 {card.Scale.X}，期望 {k}）");

                // 手牌(1.0) → 资产：过渡起点是 1.0，随后收敛到 0.714
                card.BeginZoneScale(1f);
                Assert.IsTrue(card.IsZoneScaling, "1.0 → 0.714 必须真的进入过渡");
                Assert.IsTrue(Mathf.Abs(card.ZoneScale - 1f) < 1e-3f, $"过渡起点应为旧尺寸 1.0（实际 {card.ZoneScale}）");
                for (int i = 0; i < 200; i++) card._Process(0.016);
                Assert.IsFalse(card.IsZoneScaling, "收敛后必须停掉每帧推进（否则每帧写 Scale）");
                Assert.IsTrue(Mathf.Abs(card.ZoneScale - k) < 1e-3f, $"必须落在资产区尺寸（实际 {card.ZoneScale}）");
                Assert.IsTrue(Mathf.Abs(card.Scale.X - k) < 1e-3f, $"Scale 也要落在资产区尺寸（实际 {card.Scale.X}）");

                // 中断（拖拽/冻结/进窗口）也必须落回静止尺寸，不能弹回 1
                card.BeginZoneScale(1f);
                card.CancelZoneScale();
                Assert.IsTrue(Mathf.Abs(card.Scale.X - k) < 1e-3f, $"中断应落回资产区尺寸（实际 {card.Scale.X}）");

                // 排版复位不得把资产卡撑回全尺寸
                card.ResetVisualScale();
                Assert.IsTrue(Mathf.Abs(card.Scale.X - k) < 1e-3f, $"排版复位后仍应是资产区尺寸（实际 {card.Scale.X}）");
            }
            finally { DetachForTest(host, card); }
        }

        /// <summary>接线：资产区新建卡必须就地设静止缩放，且账本读的是"区域静止值"而不是实时 `Scale`。</summary>
        public void TestScale_资产区接线在重建处设定()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsTrue(ol.Contains("ui.SetRestVisualScale(CardZoneScaleAnim.AssetThumbScale);"),
                "`RebuildAssetsInto` 建资产卡时必须设静止缩放（否则资产区仍是全尺寸）");
            int setAt = ol.IndexOf("ui.SetRestVisualScale(CardZoneScaleAnim.AssetThumbScale);", System.StringComparison.Ordinal);
            int layoutAt = ol.IndexOf("CardLayoutHelper.LayoutStacked(container, cards);", System.StringComparison.Ordinal);
            Assert.IsTrue(setAt > 0 && layoutAt > setAt,
                "设静止缩放必须排在 `LayoutStacked` **之前**（排版按视觉尺寸算间距）");
            Assert.IsTrue(ol.Contains("return ui is CardUI c ? c.RestVisualScale : 1f;"),
                "起点账本必须记\"该区域的静止缩放\"（资产 0.714），不得读实时 Scale");
        }

        /// <summary>排版按**视觉**尺寸算：资产卡 100 宽，露边仍是 36px，且整排不溢出容器。</summary>
        public void TestScale_资产卡层叠排版按视觉尺寸算()
        {
            var scene = ResourceLoader.Load<PackedScene>("res://Scenes/UI/CardUI.tscn");
            Assert.IsNotNull(scene, "CardUI.tscn 必须可加载");
            var container = new Control { Size = new Vector2(400f, 210f) };
            var host = AttachForTest(container);
            Assert.IsNotNull(host, "容器需入树");

            var cards = new System.Collections.Generic.List<Control>();
            for (int i = 0; i < 3; i++)
            {
                var c = scene.Instantiate<CardUI>();
                container.AddChild(c);
                c.SetRestVisualScale(CardZoneScaleAnim.AssetThumbScale);
                cards.Add(c);
            }
            try
            {
                var visual = CardLayoutHelper.VisualSizeOf(cards[0]);
                Assert.IsTrue(Mathf.Abs(visual.X - CardLayoutHelper.ASSET_CARD_WIDTH) < 0.01f
                              && Mathf.Abs(visual.Y - CardLayoutHelper.ASSET_CARD_HEIGHT) < 0.01f,
                    $"视觉尺寸必须是 100×140（实际 {visual}）");
                Assert.IsTrue(Mathf.Abs(cards[0].Size.X - CardLayoutHelper.CARD_WIDTH) < 0.01f,
                    "逻辑尺寸仍是 140（卡内排版不受影响）");

                CardLayoutHelper.LayoutStacked(container, cards, 36f);
                float step = cards[1].Position.X - cards[0].Position.X;
                Assert.IsTrue(Mathf.Abs(step - 36f) < 0.5f, $"露边仍应是 36px（实际 {step}）");

                // 视觉右缘 = 视觉中心 + 半宽；三者都必须留在容器内
                var last = cards[2];
                float rightEdge = last.Position.X + last.PivotOffset.X + CardLayoutHelper.ASSET_CARD_WIDTH / 2f;
                Assert.IsTrue(rightEdge <= container.Size.X + 0.5f,
                    $"最右资产卡视觉右缘 {rightEdge} 不得超出容器宽 {container.Size.X}");
                Assert.IsTrue(last.Position.X + last.PivotOffset.X - CardLayoutHelper.ASSET_CARD_WIDTH / 2f >= -0.5f,
                    "最左资产卡视觉左缘不得为负（整排要留在容器内）");
            }
            finally
            {
                foreach (var c in cards) { if (GodotObject.IsInstanceValid(c)) container.RemoveChild(c); c?.Free(); }
                DetachForTest(host, container);
            }
        }

    }
}
