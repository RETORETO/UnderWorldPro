using System.Collections.Generic;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-06·A2】`StableId` 的守门员：不透明稳定身份必须"建得出来、透了快照、扛得住隐藏替换"。
    ///
    /// 它要解决的是连续三轮"换区/抽牌动画不生效"的共同根因：
    /// 表现层拿 `Uid` 当身份，而 `Uid` 在客户端会因信息隔离被换成 `hidden_...` 占位，
    /// 于是"同一张牌从手牌到争夺区"在客户端看起来是两张不同的卡（占位 uid ↔ 真 uid），
    /// 起点与终点永远对不上，只能靠条数预算猜。
    ///
    /// 本套件只钉**数据层契约**（身份是否被正确赋予/透传/保持）；"用它来做动画决策"是
    /// `CardTransitionPlanner` 的事，由那一套的用例覆盖。
    /// </summary>
    public class CardStableIdTests : TestRunner
    {
        // ==================== 赋予与透传 ====================

        /// <summary>`ZoneManager.ProjectCard` 必须把实例的 `StableId` 透到快照引用上。</summary>
        public void TestStableId_投影必须透传()
        {
            var inst = new CardInstance(null, "inst_x") { StableId = 4242, OwnerId = 1, ControllerId = 1 };
            var r = ZoneManager.ProjectCard(inst, CardZone.Hand, 1);

            Assert.IsNotNull(r, "ProjectCard 应返回引用");
            Assert.AreEqual(4242, r.StableId, "快照引用必须携带实例的 StableId（这是唯一跨隐藏区可用的身份）");
        }

        /// <summary>`CreateCardInstance` 必须分配唯一且非零的 `StableId`（0 ＝"未分配"，会被判成不可用）。</summary>
        public void TestStableId_建实例必须分配且唯一()
        {
            var cm = OwnFixture(new CardManager());
            cm.Reset();
            var a = cm.CreateCardInstance(null, 1);
            var b = cm.CreateCardInstance(null, 2);

            Assert.IsTrue(a != null && b != null, "应能创建实例");
            Assert.IsTrue(a.StableId > 0, $"StableId 必须为正（实际 {a.StableId}）；0 表示未分配");
            Assert.IsTrue(b.StableId > 0, "StableId 必须为正");
            Assert.IsTrue(a.StableId != b.StableId, "不同卡不得共用 StableId");
        }

        // ==================== 隐藏替换 ====================

        /// <summary>占位引用的 uid 必须由 `StableId` 生成，并原样携带 `StableId`。</summary>
        public void TestStableId_占位uid用StableId并携带()
        {
            var src = Ref("inst_9", CardZone.Hand, 2, hidden: false);
            src.StableId = 77;

            var hidden = SnapshotFilter.MakeHiddenRef(src, 0);

            Assert.IsTrue(hidden.IsHidden, "占位必须标记 IsHidden");
            Assert.AreEqual(77, hidden.StableId, "占位必须携带 StableId（否则跨隐藏区彻底断链）");
            Assert.IsTrue(hidden.Uid.Contains("_77"),
                $"占位 uid 必须由 StableId 生成（实际 {hidden.Uid}）—— 用序号会随桶内增删整体漂移");
        }

        /// <summary>没有 `StableId` 的来源（旧服务端 / 手搓数据）退回桶内序号，行为与改造前一致。</summary>
        public void TestStableId_无StableId时退回序号()
        {
            var src = Ref("inst_9", CardZone.Hand, 2, hidden: false);   // StableId 默认 0
            var hidden = SnapshotFilter.MakeHiddenRef(src, 5);

            Assert.IsTrue(hidden.Uid.EndsWith("_5", System.StringComparison.Ordinal),
                $"无 StableId 时应退回桶内序号 5（实际 {hidden.Uid}）");
            Assert.AreEqual(0, hidden.StableId, "未分配就保持 0，不得凭空造一个");
        }

        /// <summary>
        /// 中间删一张 ⇒ 其余占位 uid **不得整体前移**。
        ///
        /// 这是"对手手牌每份快照都被判成全新卡、整批重建"的直接根因（用户读作"手牌一直在抖"）。
        /// 用序号编号时，删掉第 0 条会让第 1..n 条的 uid 全部减一。
        /// </summary>
        public void TestStableId_中间删一张其余占位不漂移()
        {
            var before = new List<ZoneCardRef>();
            var after = new List<ZoneCardRef>();
            for (int i = 0; i < 5; i++)
            {
                var r = Ref("inst_h" + i, CardZone.Hand, 2, hidden: false);
                r.StableId = 100 + i;
                before.Add(r);
                if (i != 0) after.Add(r);   // 删掉第一张，其余原样（同一批引用对象）
            }

            var v1 = SnapshotFilter.FilterZonesForViewer(before, 1);
            var v2 = SnapshotFilter.FilterZonesForViewer(after, 1);

            var s1 = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (var r in v1) s1.Add(r.Uid);

            foreach (var r in v2)
                Assert.IsTrue(s1.Contains(r.Uid),
                    $"删掉一张后其余占位 uid 必须保持不变（{r.Uid} 在上一份里不存在 ⇒ 客户端会重建整批节点）");
        }

        // ==================== 辅助 ====================

        private static ZoneCardRef Ref(string uid, CardZone zone, int owner, bool hidden)
            => new ZoneCardRef
            {
                Uid = uid,
                Zone = zone,
                ZoneOwnerId = owner,
                OwnerId = owner,
                ControllerId = owner,
                IsHidden = hidden,
            };
    }
}
