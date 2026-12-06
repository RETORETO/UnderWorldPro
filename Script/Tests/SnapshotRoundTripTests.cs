using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Script.Enums;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 快照往返幂等性（`BuildSnapshot` / `RestoreFromSnapshot` 的工具契约）。
    ///
    /// 要证明的事只有一条：**`BuildSnapshot` → `RestoreFromSnapshot` → `BuildSnapshot` 必须逐字段相等。**
    /// 它守住的是"快照能如实往返"，即 `snapmark` / `snaprestore` 这套调试工具可信、
    /// 以及重连下发所依赖的投影字段没有漏导出。
    ///
    /// 【定位】回滚是**调试工具**，不是结算失败自动回滚（2026-10-28 决策，见
    /// `文档/设计/联机/快照与回滚.md`）。所以这里**不**断言"引擎内部临时量也还原"——
    /// 临时费用池 / 行动次数 / 持续效果注册表本就不进快照，属设计边界而非缺陷。
    ///
    /// 【为什么比较器用反射而不是手写字段表】
    /// 手写表会随 `GameSnapshot` 增字段而漏（本项目已踩过：`_isGameOver` 跨局残留、`ZoneCardRef`
    /// 三个运行时字段漏导出）。反射逐 public 字段递归比较，新增字段自动纳入，**"金标准"本身不会失准**。
    /// 列表元素若都带 `Uid`/`AreaUid`/`SourceUid` 则按键排序后比较，避免字典遍历顺序造成假差异。
    /// </summary>
    public class SnapshotRoundTripTests : TestRunner
    {
        private static GameInitializer NewGame(int seed = 13)
        {
            var game = new GameInitializer { DebugSeed = seed };
            game.InitializeAll();
            game.StartMatch();
            game.PlayerActionService.SetupInitialAreas(1);
            return game;
        }

        private static string FirstHandUid(GameInitializer g)
        {
            var hand = g.ZoneManager?.GetZoneCards(CardZone.Hand, 1);
            return (hand != null && hand.Count > 0) ? hand[0].UID : null;
        }

        // ==================== 反射逐字段 diff ====================

        /// <summary>比较两份快照，返回差异行（空列表＝逐字段相等）。行数上限避免海量输出冲掉日志。</summary>
        private static List<string> Diff(GameSnapshot a, GameSnapshot b, int maxLines = 24)
        {
            var outp = new List<string>();
            DiffValue(a, b, "snap", outp, maxLines);
            return outp;
        }

        private static void DiffValue(object a, object b, string path, List<string> outp, int max)
        {
            if (outp.Count >= max) return;
            if (a == null && b == null) return;
            if (a == null || b == null)
            {
                outp.Add($"{path}: 一侧为 null（{(a == null ? "a=null" : "b=null")}）");
                return;
            }
            var ta = a.GetType();
            if (ta != b.GetType()) { outp.Add($"{path}: 类型不同 {ta.Name} vs {b.GetType().Name}"); return; }

            if (ta.IsPrimitive || ta.IsEnum || ta == typeof(string) || ta == typeof(decimal))
            {
                if (!Equals(a, b)) outp.Add($"{path}: {a} ≠ {b}");
                return;
            }

            if (a is IEnumerable ea && b is IEnumerable eb)
            {
                var la = ToList(ea);
                var lb = ToList(eb);
                if (la.Count != lb.Count) { outp.Add($"{path}: 元素数 {la.Count} ≠ {lb.Count}"); return; }
                if (TrySortByKey(la, lb, out var sa, out var sb)) { la = sa; lb = sb; }
                for (int i = 0; i < la.Count && outp.Count < max; i++)
                    DiffValue(la[i], lb[i], $"{path}[{i}]", outp, max);
                return;
            }

            foreach (var f in ta.GetFields(BindingFlags.Public | BindingFlags.Instance))
                DiffValue(f.GetValue(a), f.GetValue(b), $"{path}.{f.Name}", outp, max);
        }

        private static List<object> ToList(IEnumerable e)
        {
            var l = new List<object>();
            foreach (var x in e) l.Add(x);
            return l;
        }

        /// <summary>元素全带非空 Uid/AreaUid/SourceUid 时按键排序（字典遍历顺序不稳定，直接比会假红）。</summary>
        private static bool TrySortByKey(List<object> la, List<object> lb, out List<object> sa, out List<object> sb)
        {
            sa = la; sb = lb;
            if (la.Count < 2) return false;
            var keysA = new List<string>();
            var keysB = new List<string>();
            foreach (var o in la) { var k = KeyOf(o); if (k == null) return false; keysA.Add(k); }
            foreach (var o in lb) { var k = KeyOf(o); if (k == null) return false; keysB.Add(k); }

            var idxA = new List<int>(); for (int i = 0; i < la.Count; i++) idxA.Add(i);
            var idxB = new List<int>(); for (int i = 0; i < lb.Count; i++) idxB.Add(i);
            idxA.Sort((x, y) => string.CompareOrdinal(keysA[x], keysA[y]));
            idxB.Sort((x, y) => string.CompareOrdinal(keysB[x], keysB[y]));
            sa = new List<object>(); foreach (var i in idxA) sa.Add(la[i]);
            sb = new List<object>(); foreach (var i in idxB) sb.Add(lb[i]);
            return true;
        }

        private static string KeyOf(object o)
        {
            if (o == null) return null;
            var t = o.GetType();
            foreach (var n in new[] { "Uid", "AreaUid", "SourceUid" })
            {
                var f = t.GetField(n, BindingFlags.Public | BindingFlags.Instance);
                if (f == null) continue;
                var v = f.GetValue(o) as string;
                if (!string.IsNullOrEmpty(v)) return v;
            }
            return null;
        }

        private static string Fmt(List<string> diffs)
            => diffs.Count == 0 ? "（无差异）" : $"{diffs.Count} 处差异：\n  " + string.Join("\n  ", diffs);

        // ==================== 用例 ====================

        public void TestRoundTrip_开局后逐字段相等()
        {
            var g = NewGame();
            var snap0 = g.BuildSnapshot();
            Assert.IsNotNull(snap0, "BuildSnapshot 不应为 null");

            Assert.IsTrue(g.RestoreFromSnapshot(snap0), "RestoreFromSnapshot 应返回 true");

            var snap1 = g.BuildSnapshot();
            var diffs = Diff(snap0, snap1);
            Assert.IsTrue(diffs.Count == 0,
                "开局后「Build→Restore→Build」应逐字段相等；实际 " + Fmt(diffs) +
                "\n  ⇒ 差异字段就是 GameSnapshot 缺的字段，需补进 ZoneCardRef/PlayerSnapshot 并双向赋值");
        }

        public void TestRoundTrip_移卡后还原真回退()
        {
            var g = NewGame();
            var uid = FirstHandUid(g);
            Assert.IsNotNull(uid, "玩家1 手牌应非空（否则本用例无验证力）");

            var snap0 = g.BuildSnapshot();

            // 造一处真实状态变化：手牌第一张进墓地（走既有 Move 通道，会正常更新区域桶与版本号）
            var card = g.CardManager.GetInstance(uid);
            g.ZoneManager.MoveToGraveyard(card, 1);

            var snap1 = g.BuildSnapshot();
            Assert.IsTrue(Diff(snap0, snap1).Count > 0,
                "移卡后快照必须发生变化，否则说明 BuildSnapshot 没反映区域变化（本用例失效）");

            Assert.IsTrue(g.RestoreFromSnapshot(snap0), "RestoreFromSnapshot(snap0) 应返回 true");

            var snap2 = g.BuildSnapshot();
            var diffs = Diff(snap0, snap2);
            Assert.IsTrue(diffs.Count == 0,
                "还原旧快照后应逐字段回到 snap0；实际 " + Fmt(diffs) +
                "\n  ⇒ 回滚不可用：这些字段没被 ApplySnapshot 覆盖或被反向抹掉");

            // 区域桶本身也要回去（快照相等不代表桶对，桶由 ZoneManager 单独维护）
            var hand = g.ZoneManager.GetZoneCards(CardZone.Hand, 1);
            Assert.IsTrue(hand.Exists(c => c.UID == uid), "还原后该卡应回到玩家1 手牌");
            var grave = g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1);
            Assert.IsFalse(grave.Exists(c => c.UID == uid), "还原后该卡不应留在墓地");
        }

        public void TestRoundTrip_连续两次还原仍相等()
        {
            var g = NewGame();
            var snap0 = g.BuildSnapshot();

            g.RestoreFromSnapshot(snap0);
            g.RestoreFromSnapshot(snap0);
            var snap2 = g.BuildSnapshot();

            var diffs = Diff(snap0, snap2);
            Assert.IsTrue(diffs.Count == 0,
                "连续两次还原应仍是 snap0（幂等）；实际 " + Fmt(diffs) +
                "\n  ⇒ 非幂等意味着「重复撤销 / 重连重放」会越还原越歪");
        }

        public void TestPM命令_快照标记与回滚可用()
        {
            var g = NewGame();
            var uid = FirstHandUid(g);
            Assert.IsNotNull(uid, "玩家1 手牌应非空");

            Assert.IsTrue(g.PMCommandManager.TryExecuteCommand("snapmark", out var e1),
                "PM 命令 snapmark 应成功（人工验收清单靠它）。错误：" + e1);

            g.ZoneManager.MoveToGraveyard(g.CardManager.GetInstance(uid), 1);
            Assert.IsTrue(g.ZoneManager.GetZoneCards(CardZone.Graveyard, 1).Exists(c => c.UID == uid),
                "前置：该卡应已进墓地");

            Assert.IsTrue(g.PMCommandManager.TryExecuteCommand("snaprestore", out var e2),
                "PM 命令 snaprestore 应成功。错误：" + e2);

            Assert.IsTrue(g.ZoneManager.GetZoneCards(CardZone.Hand, 1).Exists(c => c.UID == uid),
                "执行 snaprestore 后该卡应回到手牌（人工验收的等价操作）");
        }

    }
}
