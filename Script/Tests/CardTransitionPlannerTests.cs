using System.Collections.Generic;
using Script.Enums;
using Script.Net;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-06·A3】`CardTransitionPlanner` 的契约：**同一 `StableId` 换桶 ⇒ 一条迁移**。
    ///
    /// 这一层取代了四套猜测判据（`CardDrawOrigin` / `CardDeckReturn` / `CardAttachOrigin` /
    /// `CardStackOrigin`）。所以这里要重新把**每一条动作**写成"期望的迁移类别 + 方向 + 座位"，
    /// 一个都不能少 —— 少一条的表现就是那张卡在真机上瞬移，而且没有任何日志。
    ///
    /// 判据的边界（也是本套件的结构）：
    ///  · 第一节：**正向** —— 七类迁移逐条（含对手隐藏区的两种）
    ///  · 第二节：**反例** —— 桶没变 / 新卡 / 身份未知 / 跨池，一条都不许产出
    ///  · 第三节：**地区池** —— 地区牌堆 ↔ 槽位
    ///
    /// 注：本套件只测"判据"，不测"起点坐标"（`Index()` 编出的索引没有屏幕姿态）。
    /// 坐标链路由 `CardDrawRealSnapshotTests`（真实引擎快照）与 `ArenaDrawAnimTests`（真实战场）守。
    /// </summary>
    public class CardTransitionPlannerTests : TestRunner
    {
        // ============================================================
        // 构造工具
        // ============================================================

        /// <summary>
        /// 一张卡。`hidden=true` 时 uid 用真实占位格式 `hidden_&lt;zone&gt;_&lt;owner&gt;_&lt;StableId&gt;`
        /// —— 这个格式由 A2 的 `SnapshotFilter.MakeHiddenRef` 决定，测试必须跟着它走，
        /// 否则又会出现"手搓 uid 掩盖真实形态"的假绿。
        /// </summary>
        private static ZoneCardRef Card(int stable, CardZone zone, int owner,
                                        bool hidden = false, string uid = null, string detail = null)
        {
            if (uid == null)
                uid = hidden ? $"hidden_{(int)zone}_{owner}_{stable}" : $"inst_{stable}";
            return new ZoneCardRef
            {
                Uid = uid,
                StableId = stable,
                Zone = zone,
                ZoneOwnerId = owner,
                OwnerId = owner,
                ControllerId = owner == 1 || owner == 2 ? owner : 1,
                IsHidden = hidden,
                ZoneDetailId = detail,
            };
        }

        private static List<CardTransition> Plan(
            List<ZoneCardRef> prev, List<ZoneCardRef> next, CardPool pool = CardPool.Player)
            => CardTransitionPlanner.Plan(CardTransitionPlanner.Index(prev, pool), next, pool);

        /// <summary>读源码做"接线存在性"断言（headless 下走 `res://`）。</summary>
        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            return f.GetAsText();
        }

        private static CardTransition Single(List<CardTransition> list, string what)
        {
            if (list.Count != 1)
                Assert.IsTrue(false, $"{what}：期望恰好 1 条迁移，实得 {list.Count} 条");
            return list.Count == 1 ? list[0] : default;
        }

        // ============================================================
        // ① 正向：七类迁移
        // ============================================================

        public void TestPlan_牌库到手牌_必须是抽牌()
        {
            var prev = new List<ZoneCardRef> { Card(7, CardZone.Deck, 1, true), Card(8, CardZone.Hand, 1) };
            var next = new List<ZoneCardRef> { Card(8, CardZone.Hand, 1), Card(7, CardZone.Hand, 1) };

            var t = Single(Plan(prev, next), "抽牌");
            Assert.IsTrue(t.Kind == TransitionKind.DeckDraw, $"类别必须是 DeckDraw（实得 {t.Kind}）");
            Assert.IsTrue(t.ToSeat == 1, $"座位必须是 1（实得 {t.ToSeat}）");
            Assert.IsTrue(t.ToUid == "inst_7", $"新节点键必须是本份 uid（实得 {t.ToUid}）");
            Assert.IsTrue(!t.LeavesField, "抽牌方向是'给新节点补起点'，不是接管旧节点");
        }

        public void TestPlan_对手手牌到争夺区_uid变化也必须认出()
        {
            // 这是问题②③的核心：客户端只看得到 `hidden_0_2_97`，打到争夺区后 uid 变 `inst_97`。
            // 旧实现按 uid 配对 ⇒ 恒失败 ⇒ 瞬移。按 StableId 配对 ⇒ 一条普通换区。
            var prev = new List<ZoneCardRef> { Card(97, CardZone.Hand, 2, hidden: true) };
            var next = new List<ZoneCardRef> { Card(97, CardZone.AreaZone, 2, detail: "area_a") };

            var t = Single(Plan(prev, next), "对手手牌→争夺区");
            Assert.IsTrue(t.Kind == TransitionKind.ZoneChange, $"类别必须是 ZoneChange（实得 {t.Kind}）");
            Assert.IsTrue(t.FromZone == CardZone.Hand && t.ToZone == CardZone.AreaZone, "区域必须如实记录");
            Assert.IsTrue(t.FromSeat == 2, $"起点座位必须是 2（实得 {t.FromSeat}）");
        }

        public void TestPlan_手牌到堆叠_必须交飞行层接管()
        {
            var prev = new List<ZoneCardRef> { Card(3, CardZone.Hand, 1) };
            var next = new List<ZoneCardRef> { Card(3, CardZone.Stack, 1) };

            var t = Single(Plan(prev, next), "入堆叠");
            Assert.IsTrue(t.Kind == TransitionKind.StackIn, $"类别必须是 StackIn（实得 {t.Kind}）");
            Assert.IsTrue(t.LeavesField, "入堆叠的旧节点必须由飞行层接管（堆叠条目不是卡节点）");
        }

        public void TestPlan_堆叠到墓地_必须给新节点补起点()
        {
            var prev = new List<ZoneCardRef> { Card(4, CardZone.Stack, 1) };
            var next = new List<ZoneCardRef> { Card(4, CardZone.Graveyard, 1) };

            var t = Single(Plan(prev, next), "出堆叠");
            Assert.IsTrue(t.Kind == TransitionKind.StackOut, $"类别必须是 StackOut（实得 {t.Kind}）");
            Assert.IsTrue(!t.LeavesField, "出堆叠是'新节点从面板起飞'，不该接管旧节点");
        }

        /// <summary>
        /// 【2026-11-06·B5】堆叠 → **附属区**（结算时结附到某张卡）。
        ///
        /// 规划文档曾把这条列为"缺口：两端都不是卡节点，需要投影节点"。逐条查完是误判：
        ///  · 源端（堆叠条目）确实没有卡节点 ⇒ 起点取账本里的**堆叠面板锚点**（`CardPoseLedger` 已给）；
        ///  · 目标端**有**节点：cat-2 的卡是挂在宿主容器里的 `CardUI`，只是被折叠成角标。
        /// 所以它与"堆叠 → 墓地"完全同构，不需要投影节点，只需要确认它**不会**被标成 `LeavesField`
        /// （标错就交给飞行层 → 旧条目飞走，而新卡直接出现在宿主身上，等于没有进场动画）。
        /// </summary>
        public void TestPlan_堆叠到附属区_必须给新节点补起点()
        {
            var host = Card(40, CardZone.AreaZone, 1, detail: "a1");
            var prev = new List<ZoneCardRef> { host, Card(41, CardZone.Stack, 1) };

            var att = Card(41, CardZone.AttachedZone, 1, detail: "a1");
            att.IsAttached = true;
            att.AttachedToUid = host.Uid;
            var next = new List<ZoneCardRef> { host, att };

            var t = Single(Plan(prev, next), "堆叠→附属");
            Assert.IsTrue(t.Kind == TransitionKind.StackOut,
                $"堆叠 → 附属必须仍按 StackOut 走（实得 {t.Kind}）：它决定起点取堆叠面板锚点");
            Assert.IsTrue(!t.LeavesField,
                "不得把旧节点交给飞行层：目标端（宿主角标）是有节点的 CardUI，"
                + "交给飞行层会让新卡直接出现在宿主身上");
        }

        public void TestPlan_争夺区到牌库_必须回牌堆()
        {
            var prev = new List<ZoneCardRef> { Card(5, CardZone.AreaZone, 1, detail: "a1") };
            var next = new List<ZoneCardRef> { Card(5, CardZone.Deck, 1, hidden: true) };

            var t = Single(Plan(prev, next), "洗回牌库");
            Assert.IsTrue(t.Kind == TransitionKind.DeckReturn, $"类别必须是 DeckReturn（实得 {t.Kind}）");
            Assert.IsTrue(t.LeavesField, "回牌库必须接管旧节点（牌库里的卡不是 `CardUI`）");
            Assert.IsTrue(t.ToSeat == 1, $"终点座位必须是 1（实得 {t.ToSeat}）");
        }

        public void TestPlan_解除结附_必须从宿主展开()
        {
            var host = Card(20, CardZone.AreaZone, 1, detail: "a1");
            var attPrev = Card(21, CardZone.AreaZone, 1, detail: "a1");
            attPrev.IsAttached = true;
            attPrev.AttachedToUid = host.Uid;

            var attNext = Card(21, CardZone.AreaZone, 1, detail: "a1");   // 不再结附

            var t = Single(Plan(new List<ZoneCardRef> { host, attPrev },
                                new List<ZoneCardRef> { host, attNext }), "解除结附");
            Assert.IsTrue(t.Kind == TransitionKind.AttachReveal, $"类别必须是 AttachReveal（实得 {t.Kind}）");
            Assert.IsTrue(!t.LeavesField, "展开是'新节点从宿主起飞'");
        }

        public void TestPlan_揭露封印_同样从宿主展开()
        {
            var host = Card(30, CardZone.AreaZone, 2, detail: "a2");
            var sealPrev = Card(31, CardZone.AreaZone, 2, detail: "a2");
            sealPrev.IsSeal = true;
            sealPrev.SealedByUid = host.Uid;

            var sealNext = Card(31, CardZone.AreaZone, 2, detail: "a2");
            sealNext.IsSeal = true;                 // 仍是封印卡，但已不挂在宿主上

            var t = Single(Plan(new List<ZoneCardRef> { host, sealPrev },
                                new List<ZoneCardRef> { host, sealNext }), "揭露封印");
            Assert.IsTrue(t.Kind == TransitionKind.AttachReveal, $"类别必须是 AttachReveal（实得 {t.Kind}）");
        }

        public void TestPlan_结附于地区_不算内部区域()
        {
            // cat-1：`IsAttached=true` 但 `AttachedToUid` 为空（结附于**地区**），在地区内平铺可见
            // （用户明确要求"结附/封印于地区一律不折叠"）。
            // 它离场时必须是普通换区，不能被当成"从宿主体内展开" —— 否则起点会去找一个不存在的宿主。
            var attPrev = Card(40, CardZone.AreaZone, 1, detail: "a1");
            attPrev.IsAttached = true;                 // 有结附标记，但没有宿主
            var next = new List<ZoneCardRef> { Card(40, CardZone.Graveyard, 1) };

            var t = Single(Plan(new List<ZoneCardRef> { attPrev }, next), "cat-1 离场");
            Assert.IsTrue(t.Kind == TransitionKind.ZoneChange, $"类别必须是 ZoneChange（实得 {t.Kind}）");
            Assert.IsTrue(CardTransitionPlanner.HostOf(attPrev) == null, "cat-1 的宿主必须解析为 null");
        }

        public void TestPlan_同区换地区_不算换桶()
        {
            // 争夺区里"换一个地区"只改 `ZoneDetailId`，区域/座位/宿主都没变。
            // 刻意**不**把 `ZoneDetailId` 算进桶：这种卡平铺可见，`ApplyAll` 会按 uid 抓到真旧位，
            // 规划器再产出一条只会被 `poses.ContainsKey` 挡掉（多一次无意义的分配）。
            var prev = new List<ZoneCardRef> { Card(41, CardZone.AreaZone, 1, detail: "a1") };
            var next = new List<ZoneCardRef> { Card(41, CardZone.AreaZone, 1, detail: "a2") };

            Assert.IsTrue(Plan(prev, next).Count == 0,
                "同区换地区不产生迁移（可见卡的旧位由 `CaptureSnapshotPositions` 提供，更精确）");
        }

        public void TestPlan_换座位归属_同区也必须认()
        {
            // 同一张卡从我的手里到对手手里：`Zone` 都是 Hand，只有归属变了。
            // 只看 Zone 会漏 ⇒ 卡瞬移。
            var prev = new List<ZoneCardRef> { Card(50, CardZone.Hand, 1) };
            var next = new List<ZoneCardRef> { Card(50, CardZone.Hand, 2, hidden: true) };

            var t = Single(Plan(prev, next), "换座位归属");
            Assert.IsTrue(t.Kind == TransitionKind.ZoneChange, $"类别必须是 ZoneChange（实得 {t.Kind}）");
            Assert.IsTrue(t.FromSeat == 1 && t.ToSeat == 2, "座位必须如实记录（决定终点锚点）");
        }

        // ============================================================
        // ② 反例：一条都不许产出
        // ============================================================

        public void TestPlan_桶未变不得产出()
        {
            var prev = new List<ZoneCardRef> { Card(60, CardZone.Hand, 1), Card(61, CardZone.AreaZone, 1, detail: "a1") };
            var next = new List<ZoneCardRef> { Card(60, CardZone.Hand, 1), Card(61, CardZone.AreaZone, 1, detail: "a1") };

            Assert.IsTrue(Plan(prev, next).Count == 0,
                "同区同归属同宿主 ⇒ 没有迁移（翻面/横置/同区重排由 ApplyAll 按 uid 比对处理，不能重复播）");
        }

        public void TestPlan_新出现的卡不得产出()
        {
            var prev = new List<ZoneCardRef> { Card(70, CardZone.Hand, 1) };
            var next = new List<ZoneCardRef> { Card(70, CardZone.Hand, 1), Card(71, CardZone.AreaZone, 1, detail: "a1") };

            Assert.IsTrue(Plan(prev, next).Count == 0,
                "上一帧不存在的卡（衍生物/重连首帧）没有'从哪儿来'，不得造起点");
        }

        public void TestPlan_身份未知不得猜()
        {
            var a = Card(80, CardZone.Hand, 1); a.StableId = 0;
            var b = Card(80, CardZone.AreaZone, 1, detail: "a1"); b.StableId = 0;

            Assert.IsTrue(Plan(new List<ZoneCardRef> { a }, new List<ZoneCardRef> { b }).Count == 0,
                "`StableId == 0`（旧服务端/手搓数据）必须整条跳过 —— 身份未知时宁可瞬现，也不要连错两张卡");
        }

        public void TestPlan_跨池不得串台()
        {
            // 玩家牌库与地区牌堆都用 `Zone == Deck` 表示，只能靠 Pool 区分。
            // 🔴 这里不能借 `Index()` 造"上一帧"：它会把传入的 pool 盖到条目上，
            // 于是"跨池"永远构造不出来（第一版就是这么写成假绿的）。必须手写账本。
            var prev = new Dictionary<int, LedgerEntry>
            {
                [90] = new LedgerEntry
                {
                    StableId = 90, NodeKey = "hidden_1_1_90",
                    Zone = CardZone.Deck, Seat = 1, HasPose = true,
                    Pool = CardPool.Player,
                },
            };
            var next = new List<ZoneCardRef> { Card(90, CardZone.AreaZone, 1, detail: "a1") };

            Assert.IsTrue(CardTransitionPlanner.Plan(prev, next, CardPool.Area).Count == 0,
                "上一帧这条在**玩家**池里，本份按**地区**池规划 ⇒ 不是迁移（否则两边的牌堆锚点会抢同一张卡）");
        }

        public void TestPlan_空账本不得产出()
        {
            var next = new List<ZoneCardRef> { Card(95, CardZone.Hand, 1) };
            var empty = new Dictionary<int, LedgerEntry>();
            Assert.IsTrue(CardTransitionPlanner.Plan(empty, next, CardPool.Player).Count == 0,
                "首帧没有'上一帧' ⇒ 全部瞬现（否则进入对战时整桌卡会从画面外飞进来）");
        }

        // ============================================================
        // ③ 地区池：地区牌堆 ↔ 槽位
        // ============================================================

        public void TestPlan_地区补位_从地区牌堆起飞()
        {
            var prev = new List<ZoneCardRef> { Card(200, CardZone.Deck, 0, true, "world_200") };
            var next = new List<ZoneCardRef> { Card(200, CardZone.AreaZone, 0, false, "area_200", "2") };

            var t = Single(Plan(prev, next, CardPool.Area), "地区补位");
            Assert.IsTrue(t.Kind == TransitionKind.DeckDraw, $"类别必须是 DeckDraw（实得 {t.Kind}）");
            Assert.IsTrue(t.Pool == CardPool.Area, "池标记必须是 Area（决定锚点用世界牌堆而不是玩家牌堆）");
        }

        public void TestPlan_地区回牌堆_必须交飞行层()
        {
            var prev = new List<ZoneCardRef> { Card(201, CardZone.AreaZone, 0, false, "area_201", "3") };
            var next = new List<ZoneCardRef> { Card(201, CardZone.Deck, 0, true, "world_201") };

            var t = Single(Plan(prev, next, CardPool.Area), "地区回牌堆");
            Assert.IsTrue(t.Kind == TransitionKind.DeckReturn, $"类别必须是 DeckReturn（实得 {t.Kind}）");
            Assert.IsTrue(t.LeavesField, "地区卡回牌堆要接管旧节点（`AreaCardUI` 不会随牌堆重建）");
        }

        // ============================================================
        // ④ 接线：ArenaOl 必须用规划器，且四套旧判据必须删干净
        // ============================================================

        public void TestWiring_旧判据必须全部删除()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            Assert.IsTrue(ol.Contains("CardTransitionPlanner.Append("), "必须走规划器");
            Assert.IsTrue(ol.Contains("WriteLedger(snap)"), "每份快照排版后必须写账本");
            Assert.IsTrue(ol.Contains("_ledger.Clear()"), "换视角/重连必须清账本（否则从上一局的坐标起飞）");

            foreach (var dead in new[]
                     {
                         "CardDrawOrigin.Compute(",
                         "CardDeckReturn.Compute(",
                         "CardAttachOrigin.Compute(",
                         "CardStackOrigin.Compute(",
                     })
                Assert.IsFalse(ol.Contains(dead), $"旧判据 {dead} 必须删除（两套逻辑会抢同一张起点表）");
        }
    }
}
