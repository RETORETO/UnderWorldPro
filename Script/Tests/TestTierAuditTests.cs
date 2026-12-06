using System.Collections.Generic;
using System.Linq;

namespace Script.Tests
{
    /// <summary>
    /// 【分层·自测】保证 `--tier=fast` 这张"每次改完都跑"的名单**不腐化**。
    ///
    /// <para>
    /// 分层最典型的死法不是算错，是**名单和注册表脱节**：
    /// 套件改名/删除后名单里留着旧名 ⇒ `--only`/`--tier` 匹配不到 ⇒ 那一层**静默少跑一个门禁**，
    /// 而输出仍然是"全绿"。其次是"有人往里加了个 90 秒的重套件" ⇒ 5 秒预算失效 ⇒
    /// 没人再跑这一层。这两件事都必须由用例挡住，而不是靠人记得。
    /// </para>
    /// </summary>
    public sealed class TestTierAuditTests : TestRunner
    {
        /// <summary>
        /// 名单里的每个名字都必须**恰好**对应注册表里的一个套件。
        /// 改名/删除会在这里红，而不是在某个"全绿"的 fast 跑里悄悄少一条门禁。
        /// </summary>
        public void TestTier_fast名单每一项都能对应到注册套件()
        {
            var registered = TestsRunner.BuildRunners().Select(r => r.GetType().Name).ToList();
            var missing = TestTiers.Fast.Where(n => !registered.Contains(n)).ToList();
            Assert.AreEqual(0, missing.Count,
                "fast 层里有套件名在注册表中不存在（改名/删除后忘了同步？）：" + string.Join(", ", missing));
        }

        /// <summary>
        /// 不许有重复项（重复只会造成"以为加了双重保护"，实际同一个套件跑两遍的错觉不存在，
        /// 因为选择是按名匹配的 —— 但重复说明有人在盲抄清单）。
        /// </summary>
        public void TestTier_fast名单无重复()
        {
            var dup = TestTiers.Fast.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.AreEqual(0, dup.Count, "fast 名单有重复项：" + string.Join(", ", dup));
        }

        /// <summary>
        /// 耗时预算：整层估算耗时的**占比**不得超过 <see cref="TestTiers.FastBudgetRatio"/>。
        /// 超了说明清单里混进了行为套件（那些属于分片/全量的活）。
        /// <para>
        /// 权重取自全量报告实测（<see cref="ShardPlanner.WeightOf"/>），且权重文件收录所有
        /// 实测 &gt;0ms 的套件。若新增 fast 套件后未刷新权重，它会按
        /// <see cref="ShardPlanner.DefaultWeightMs"/> 估算 —— 所以加套件后要跑一次全量刷新，
        /// 否则这里的数字只是估算而非实测。2026-11-28 修掉过一次反向耦合：
        /// 权重文件曾省略 &lt;120ms 的套件，缺省 400ms 把 14 个短套件虚增近 5 秒顶红门禁。
        /// </para>
        /// <para>
        /// 【2026-12-01·全量红例】判据从绝对毫秒改成占比：权重是按跑全量那台机器的实测刷新的，
        /// 换台慢 1.4 倍的机器，同一份名单从 10691ms 涨到 16121ms、占比却只从 0.75% 到 0.83%。
        /// 旧的 `total &lt;= 15000ms` 于是把"机器慢"报成"塞了行为套件"。判据本意是**结构**问题
        /// （fast 只收静态门禁），与机器快慢无关 ⇒ 改比占比；权重文件没有 `totalMs` 时才退回
        /// <see cref="TestTiers.FastBudgetMs"/> 兜底。
        /// </para>
        /// </summary>
        public void TestTier_fast层耗时在预算内()
        {
            int total = TestTiers.Fast.Sum(ShardPlanner.WeightOf);
            int full = ShardPlanner.TotalWeightMs;
            if (full <= 0)
            {
                Assert.IsTrue(total <= TestTiers.FastBudgetMs,
                    $"fast 层估算 {total}ms 超过兜底预算 {TestTiers.FastBudgetMs}ms"
                    + "（权重文件没有 totalMs，只能按绝对毫秒判）—— 是不是把行为套件塞进来了？");
                return;
            }
            double ratio = (double)total / full;
            Assert.IsTrue(ratio <= TestTiers.FastBudgetRatio,
                $"fast 层估算 {total}ms ＝ 全量 {full}ms 的 {ratio:P2}，超过占比预算 {TestTiers.FastBudgetRatio:P0}"
                + " —— 是不是把行为套件塞进来了？");
        }

        /// <summary>
        /// 未知层名必须被拒绝：`--tier=fsat` 静默不生效会让"我跑了 fast 门禁"变成一句假话。
        /// </summary>
        public void TestTier_未知层名被拒绝()
        {
            Assert.IsTrue(TestTiers.IsKnown("fast"), "fast 应为已知层");
            Assert.IsTrue(TestTiers.IsKnown("FAST"), "层名应大小写不敏感");
            foreach (var bad in new[] { null, "", "fsat", "all", "full", "fast " })
                Assert.IsFalse(TestTiers.IsKnown(bad), $"「{bad}」不应被当作已知层");
        }

        /// <summary>
        /// `--tier=fast` 与 `--only` 组合时是**交集**语义：tier 划定范围，only 在其内再筛。
        /// 这条保证"用 --only 临时缩小"不会把 fast 变成"跑一切"。
        /// </summary>
        public void TestTier_与only组合是交集()
        {
            var all = TestsRunner.BuildRunners();
            var fastSet = TestTiers.SetOf("fast");
            var opts = TestRunOptions.Parse(new[] { "--tier=fast", "--only=DeckCopyLimit" });
            Assert.IsTrue(string.IsNullOrEmpty(opts.Error), "参数应合法：" + opts.Error);

            var picked = new List<string>();
            foreach (var r in all)
            {
                string name = r.GetType().Name;
                if (fastSet.Contains(name) && opts.Matches(name, CaseNamesOf(r))) picked.Add(name);
            }
            Assert.AreEqual(1, picked.Count, "应只剩 DeckCopyLimitTests");
            Assert.AreEqual("DeckCopyLimitTests", picked[0]);
        }

        /// <summary>把用例名数组取出来的小工具（只读反射，不执行用例）。</summary>
        private static string[] CaseNamesOf(TestRunner r)
        {
            var t = r.GetType();
            return t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                    .Where(m => m.Name.StartsWith("Test") && m.GetParameters().Length == 0)
                    .Select(m => m.Name).ToArray();
        }
    }
}
