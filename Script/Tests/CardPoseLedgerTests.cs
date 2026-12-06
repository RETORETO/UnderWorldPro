using System.Collections.Generic;
using Script.Enums;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-06·A3】`CardPoseLedger` 的契约：**跨 `ClearAllUI` 存活的"上一帧姿态"表**。
    ///
    /// 它的三个不变量各自对应一次真实事故：
    ///  · 键必须是 `StableId`（不是 uid）—— uid 在"牌库→手牌"不变、在"占位→真卡"会变，
    ///    拿它当键会让起点表两端对不上（连续三轮"没有换区动画"的根因）；
    ///  · 必须剪枝 —— 卡被放逐/移出对局后条目若留着，它回到场上时会从一张早就不在的位置起飞；
    ///  · 必须能整体清空 —— 换视角/重连首帧若沿用上一局的坐标，会有一堆卡从画面任意位置飞进来。
    /// </summary>
    public class CardPoseLedgerTests : TestRunner
    {
        private static LedgerEntry Entry(int stable, float x, float y, CardZone zone = CardZone.Hand, int seat = 1)
            => new LedgerEntry
            {
                StableId = stable,
                NodeKey = $"inst_{stable}",
                Pose = new CardPose(new Godot.Vector2(x, y), true, 1f),
                HasPose = true,
                Zone = zone,
                Seat = seat,
                Pool = CardPool.Player,
            };

        /// <summary>读源码做"接线存在性"断言（headless 下走 `res://`）。</summary>
        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            if (f == null) return string.Empty;
            return f.GetAsText();
        }

        public void TestLedger_写入与读取()
        {
            var ledger = new CardPoseLedger();
            ledger.Set(Entry(5, 100f, 200f));

            Assert.IsTrue(ledger.Count == 1, $"应写入 1 条（实得 {ledger.Count}）");
            Assert.IsTrue(ledger.TryGet(5, out var e), "必须能按 StableId 取回");
            Assert.IsTrue(e.HasPose && e.Pose.Pos.X == 100f && e.Pose.Pos.Y == 200f, "姿态必须原样保留");
            Assert.IsTrue(e.NodeKey == "inst_5", "节点键必须一起记（回牌库/入堆叠要靠它找回旧节点）");
        }

        /// <summary>
        /// 【2026-11-06·C1】账本写入口的分支顺序：**cat-2 必须先按宿主位置记账**，再考虑"可见节点"。
        ///
        /// 反过来（先读可见节点）会踩一个必然的坑：折叠过渡刻意把节点留在起飞点、靠 `TargetPosition`
        /// 慢慢吸附到角标（B3 修正），而 `WriteLedger` 恰好在吸附开始之前那一刻读 `GlobalPosition`
        /// ⇒ 账本把"手牌位"记成这张卡的上一帧姿态，之后它任何一次换区/展开都从手牌起飞。
        /// 真机取证（`ArenaAttachMoveProbeTests`）：修复前 `距手牌=0.0`，修复后 `距手牌=246.8`。
        /// </summary>
        public void TestLedger_写入顺序_cat2必须先记宿主位()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            int body = ol.IndexOf("private void WriteLedgerEntry", System.StringComparison.Ordinal);
            int end = ol.IndexOf("private static bool FaceUpOf", System.StringComparison.Ordinal);
            Assert.IsTrue(body >= 0 && end > body, "必须能定位 WriteLedgerEntry 的方法体");
            string fn = ol.Substring(body, end - body);

            int cat2 = fn.IndexOf("if (!string.IsNullOrEmpty(host)", System.StringComparison.Ordinal);
            int visible = fn.IndexOf("FindUiByKey(r.Uid) is Control node", System.StringComparison.Ordinal);
            Assert.IsTrue(cat2 >= 0 && visible > cat2,
                "cat-2 的宿主位分支必须排在「有可见节点」之前：折叠过渡期间节点可见但停在起飞点，"
                + "先读它就会把「手牌位」记成这张卡的位置 ⇒ 下一次换区从手牌起飞");
        }

        public void TestLedger_身份未知不入账()
        {
            var ledger = new CardPoseLedger();
            ledger.Set(Entry(0, 1f, 1f));
            ledger.Set(Entry(-3, 1f, 1f));

            Assert.IsTrue(ledger.Count == 0, "`StableId <= 0` 是'身份未知'，不是一张卡，不得入账");
            Assert.IsTrue(!ledger.TryGet(0, out _), "取 0 必须失败（否则所有未知卡会共用同一个槽）");
        }

        public void TestLedger_同键覆盖()
        {
            var ledger = new CardPoseLedger();
            ledger.Set(Entry(7, 10f, 10f));
            ledger.Set(Entry(7, 30f, 40f));

            Assert.IsTrue(ledger.Count == 1, "同一 StableId 必须覆盖，不能堆两条");
            Assert.IsTrue(ledger.TryGet(7, out var e) && e.Pose.Pos.X == 30f, "必须是最新一次写入");
        }

        public void TestLedger_剪枝只留本份存在的卡()
        {
            var ledger = new CardPoseLedger();
            ledger.Set(Entry(1, 0f, 0f));
            ledger.Set(Entry(2, 0f, 0f));
            ledger.Set(Entry(3, 0f, 0f));

            ledger.Prune(new HashSet<int> { 1, 3 });

            Assert.IsTrue(ledger.Count == 2, $"剪枝后应剩 2 条（实得 {ledger.Count}）");
            Assert.IsTrue(!ledger.TryGet(2, out _), "本份快照里不存在的卡必须删掉（否则它会从旧位置起飞）");
            Assert.IsTrue(ledger.TryGet(1, out _) && ledger.TryGet(3, out _), "存在的卡必须保留");
        }

        public void TestLedger_空存活集即清空()
        {
            var ledger = new CardPoseLedger();
            ledger.Set(Entry(1, 0f, 0f));

            ledger.Prune(new HashSet<int>());

            Assert.IsTrue(ledger.Count == 0,
                "本份快照一张卡都没有（空快照）时必须整体清空 —— 否则残留条目会让下一份快照从旧坐标起飞");
        }

        public void TestLedger_快照是拷贝()
        {
            var ledger = new CardPoseLedger();
            ledger.Set(Entry(9, 1f, 1f));

            var snap = ledger.Snapshot();
            Assert.IsTrue(snap.Count == 1, "快照必须包含已有条目");

            // 规划器拿到的是这份拷贝，它不应该能反过来改账本（否则"边迭代边修改"）
            snap[9] = Entry(9, 999f, 999f);
            Assert.IsTrue(ledger.TryGet(9, out var e) && e.Pose.Pos.X == 1f,
                "修改快照不得影响账本本体");
        }

        public void TestLedger_可整体清空()
        {
            var ledger = new CardPoseLedger();
            ledger.Set(Entry(1, 0f, 0f));
            ledger.Set(Entry(2, 0f, 0f));

            ledger.Clear();
            Assert.IsTrue(ledger.Count == 0, "换视角/重连必须能一键清空（否则首帧会飞一堆卡进来）");
        }

        /// <summary>
        /// 接线：`ArenaOl` 里账本的三处生命周期必须都在。
        /// 少任何一处都不是"动画不好看"，而是"从错误的位置起飞 / 首帧整桌飞入"。
        /// </summary>
        public void TestLedger_ArenaOl接线()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            Assert.IsTrue(ol.Contains("private readonly CardPoseLedger _ledger"),
                "必须持有账本实例（跨 ClearAllUI 存活）");
            Assert.IsTrue(ol.Contains("WriteLedger(snap)"), "每份快照排版后必须写账本");
            Assert.IsTrue(ol.Contains("_ledger.Prune("), "每份快照结束必须剪枝");
            Assert.IsTrue(ol.Contains("_ledger.Clear()"), "换视角/重连必须清账本");

            // 写入必须排在"回跳飞行"之前：ApplyAll 会把 GlobalPosition 拉回起点，
            // 之后再写账本就记成了起点而不是终点。
            int write = ol.IndexOf("WriteLedger(snap);", System.StringComparison.Ordinal);
            int apply = ol.IndexOf("CardMoveAnim.ApplyAll(_cardUIMap, moveFrom)", System.StringComparison.Ordinal);
            Assert.IsTrue(write >= 0 && apply > write, "账本写入必须早于 ApplyAll（否则记下的是飞行起点）");
        }
    }
}
