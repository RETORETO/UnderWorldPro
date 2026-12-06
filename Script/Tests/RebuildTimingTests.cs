using Godot;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-11-07·R1】重建耗时打点的**只读契约**。
    ///
    /// R1 的唯一目的是"让 R2 有数字可依"，所以它必须满足两条：
    ///  ① **只读时间、不改变任何行为** —— 打点一旦参与判定（哪怕只是三元表达式），
    ///     后面所有测得的数字都不再代表生产路径；
    ///  ② 四段必须齐全（清空 / 排版 / 账本 / 动画）且**可分别读出**，
    ///     否则拿到一个总耗时也无法判断该拆哪里。
    ///
    /// 这条用源码扫描保证：`TimingLogEnabled` 在重建方法体内只能以 `if (TimingLogEnabled)` 出现。
    /// </summary>
    public class RebuildTimingTests : TestRunner
    {
        private static string Read(string resRelative)
        {
            using var f = global::Godot.FileAccess.Open("res://" + resRelative,
                global::Godot.FileAccess.ModeFlags.Read);
            return f == null ? string.Empty : f.GetAsText();
        }

        private static string RebuildBody(string ol)
        {
            int start = ol.IndexOf("private void RebuildCardLayer", System.StringComparison.Ordinal);
            if (start < 0) return string.Empty;
            int next = ol.IndexOf("\n        private ", start + 10, System.StringComparison.Ordinal);
            return next > start ? ol.Substring(start, next - start) : ol.Substring(start);
        }

        public void TestTiming_打点只读时间不改变行为()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");
            string body = RebuildBody(ol);
            Assert.IsFalse(string.IsNullOrEmpty(body), "必须能定位 RebuildCardLayer");

            // 允许的两种用法：`if (TimingLogEnabled) x = ...` 与 `if (TimingLogEnabled)` 单独成句
            int total = 0, allowed = 0;
            int idx = 0;
            while ((idx = body.IndexOf("TimingLogEnabled", idx, System.StringComparison.Ordinal)) >= 0)
            {
                total++;
                // 往回找本行开头，确认是 `if (TimingLogEnabled`
                int lineStart = body.LastIndexOf('\n', idx);
                string head = body.Substring(lineStart + 1, idx - (lineStart + 1)).Trim();
                if (head.EndsWith("if (", System.StringComparison.Ordinal)) allowed++;
                idx += "TimingLogEnabled".Length;
            }

            Assert.IsTrue(total >= 5, $"重建方法里应有至少 5 处打点（变量声明 4 段 + 打印 1 处），实得 {total}");
            Assert.AreEqual(total, allowed,
                "`TimingLogEnabled` 只能以 `if (TimingLogEnabled)` 的形式出现 —— "
                + "一旦用在三元表达式/条件判断里，测得的数字就不再代表生产路径");

            Assert.IsFalse(body.Contains("TimingLogEnabled ?"),
                "不得写成三元表达式（等于让打点参与判定）");
            Assert.IsFalse(body.Contains("!TimingLogEnabled"),
                "不得有 `!TimingLogEnabled` 分支（那是行为分叉，不是打点）");
        }

        public void TestTiming_四段齐全且可分别读出()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            string body = RebuildBody(ol);

            foreach (var assign in new[]
                     {
                         "t0 = Time.GetTicksUsec()",
                         "tClear = Time.GetTicksUsec()",
                         "tArrange = Time.GetTicksUsec()",
                         "tLedger = Time.GetTicksUsec()",
                         "tEnd = Time.GetTicksUsec()",
                     })
                Assert.IsTrue(body.Contains(assign), $"打点缺少 `{assign}` —— 四段必须各自取到时间戳");

            Assert.IsTrue(body.Contains("[R1][timing]"), "必须打印带 `[R1][timing]` 前缀的一行（便于 grep 汇总）");
            foreach (var label in new[] { "清空", "排版", "账本", "动画" })
                Assert.IsTrue(body.Contains(label), $"四段必须分别可读：缺「{label}」");

            Assert.IsTrue(body.Contains("节点 "), "必须同时报告重建节点数（R2 的收益判据是「节点数下降」）");
            Assert.IsTrue(body.Contains("牌库卡背"), "节点数必须含牌库卡背（每张牌一个 CardUI，是重建里最大的一坨）");
        }

        /// <summary>
        /// 【R2-1】牌库卡背是**纯装饰**（`Setup(null)`、恒背面、无 uid、`ProcessMode=Disabled`），
        /// 只有张数影响画面 ⇒ 张数没变必须整段跳过。
        ///
        /// 依据（`--wp-timing2` 实测，一次整桌重建 1774ms）：
        /// 牌库 **1330ms（75%）**、玩家区 300ms、地区 30ms、争夺区 10ms、其余 54ms、`ArrangeAll` **25ms**、清空 0ms。
        /// 也就是说"重建贵"根本不在排版，而在**每份快照把两个牌库的上百个 CardUI 重新实例化**。
        /// </summary>
        public void TestR2_牌库张数不变必须跳过重建()
        {
            string ol = Read("Script/UI/ArenaOl.cs");
            Assert.IsFalse(string.IsNullOrEmpty(ol), "必须能读到 ArenaOl.cs");

            int at = ol.IndexOf("private void RebuildDecks", System.StringComparison.Ordinal);
            Assert.IsTrue(at >= 0, "必须存在 RebuildDecks");
            int next = ol.IndexOf("\n        private ", at + 10, System.StringComparison.Ordinal);
            string body = next > at ? ol.Substring(at, next - at) : ol.Substring(at);

            Assert.IsTrue(body.Contains("_lastDeckCount1") && body.Contains("_lastDeckCount2"),
                "必须记住上一次的牌库张数，否则无从判断该不该重建");
            Assert.IsTrue(body.Contains("return;"), "张数不变必须提前返回（否则每份快照重造上百个 CardUI）");
            Assert.IsFalse(body.Contains("_p1DeckZone, c1"),
                "兜底比对必须按 `DeckZoneOf(1)`（视角归一后的目标面板），按字段 `_p1DeckZone` 比会漏建");
            Assert.IsTrue(body.Contains("DeckZoneOf(1), c1") && body.Contains("DeckZoneOf(2), c2"),
                "兜底：目标面板的卡背数必须与期望一致，否则照样重建");
        }
    }
}
