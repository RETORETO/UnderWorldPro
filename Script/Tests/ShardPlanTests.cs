using System.Collections.Generic;
using System.Linq;

namespace Script.Tests
{
    /// <summary>
    /// 【分片·自测】证明 `--shard=i/N` 是**真划分**（不缺、不重、均衡），而不是"少跑一点也算过"。
    ///
    /// <para>
    /// **为什么必须有这一组**：分片最危险的失效方式不是报错，而是**静默漏跑**——
    /// 如果分片算法对某个套件返回了空、或两片都含它，全量被拆成 4 次跑完之后，
    /// 人会以为"四片全绿 = 全量绿"，实际有套件一次都没跑过。这与"套件数不符"那条防线的精神一致，
    /// 只是防线从"跑了几个"下沉到"跑了哪几个"。
    /// </para>
    ///
    /// <para>
    /// 用**假名单**（`Suite0..SuiteN`）而不是真实注册表：这样权重表里有没有、套件数变没变都不影响本组结论，
    /// 本组只验算法性质。真实注册表的覆盖由 `--list --shard=i/N` 的并集核对（见测试规范 §十）。
    /// </para>
    /// </summary>
    public sealed class ShardPlanTests : TestRunner
    {
        private static List<string> FakeSuites(int n)
        {
            var list = new List<string>();
            for (int i = 0; i < n; i++) list.Add("Suite" + i);
            return list;
        }

        private static List<string> PickNames(List<string> all, int index, int count)
            => ShardPlanner.Pick(all, index, count, s => s, s => int.Parse(s.Substring("Suite".Length)))
                            .ToList();

        /// <summary>
        /// 核心：对 2~8 片，各片**互斥**且**并集等于全集**。
        /// 这条红了就说明"分四次跑完"不再等于"跑全量"，任何分片结论都不可信。
        /// </summary>
        public void TestShard_各片互斥且并集等于全集()
        {
            var all = FakeSuites(97);   // 97 是质数：故意选一个除不尽的数，逼出"最后一片多/少一个"的边界
            for (int count = 2; count <= 8; count++)
            {
                var seen = new List<string>();
                for (int i = 1; i <= count; i++)
                {
                    var part = PickNames(all, i, count);
                    Assert.IsTrue(part.Count > 0, $"{count} 片时第 {i} 片为空");
                    foreach (var n in part)
                    {
                        Assert.IsFalse(seen.Contains(n), $"套件 {n} 在 {count} 片方案里出现了两次（第 {i} 片重复）");
                        seen.Add(n);
                    }
                }
                Assert.AreEqual(all.Count, seen.Count, $"{count} 片合计应覆盖 {all.Count} 个套件");
                foreach (var n in all)
                    Assert.IsTrue(seen.Contains(n), $"套件 {n} 在 {count} 片方案里一次都没被跑到（漏跑）");
            }
        }

        /// <summary>
        /// 稳定性：同一输入重复切、或换个顺序问，结果必须一致。
        /// 分片要能跨机比对（CI 上四个 runner 各取一片），结果不稳定就会出现"重跑/漏跑"的漂移。
        /// </summary>
        public void TestShard_切分结果确定且与询问顺序无关()
        {
            var all = FakeSuites(83);
            for (int i = 1; i <= 4; i++)
            {
                var a = PickNames(all, i, 4);
                var b = PickNames(all, i, 4);
                Assert.AreEqual(a.Count, b.Count, $"第 {i} 片两次切分数量不同");
                for (int k = 0; k < a.Count; k++)
                    Assert.AreEqual(a[k], b[k], $"第 {i} 片第 {k} 个套件不同（切分不稳定）");
            }
            // 片内保持注册序（与全量跑的相对顺序一致，避免"分片绿、全量红"的隔离假象）
            var p1 = PickNames(all, 1, 4);
            for (int k = 1; k < p1.Count; k++)
                Assert.IsTrue(int.Parse(p1[k - 1].Substring(5)) < int.Parse(p1[k].Substring(5)),
                    "片内应按注册序排列");
        }

        /// <summary>
        /// 均衡：用**真实权重表里的超重套件**做输入，验 LPT 的已知上界
        /// （`最重片 ≤ 理想值 + 单个最重套件`）。不追求更紧 —— 追求紧就得按机器实时耗时切，
        /// 那样跨机就不确定了，而"确定性"比分得漂亮更重要。
        /// </summary>
        public void TestShard_按耗时均衡_不按个数()
        {
            // 名单里放一个真实存在的超重套件（GuiInputSmokeTests 实测 105s/11 例）。
            // 这不是"硬编码期望值"：断言只用到**由权重表算出来的**总耗时，权重表换了断言仍成立。
            var all = new List<string> { "GuiInputSmokeTests" };
            for (int i = 0; i < 39; i++) all.Add("Fake" + i);

            int total = all.Sum(ShardPlanner.WeightOf);
            int heaviest = all.Max(ShardPlanner.WeightOf);
            int ideal = total / 4;

            for (int i = 1; i <= 4; i++)
            {
                var part = ShardPlanner.Pick(all, i, 4, s => s, s => all.IndexOf(s));
                int load = part.Sum(ShardPlanner.WeightOf);
                Assert.IsTrue(load <= ideal + heaviest + 1,
                    $"第 {i} 片 {load}ms 超过 LPT 上界（理想 {ideal}ms + 最重套件 {heaviest}ms）");
            }
        }

        /// <summary>
        /// 参数闸：`--shard` 的非法写法必须报错，不能"静默当成第 1 片"。
        /// 静默纠正的后果是两片跑同一批、另一批没人跑 —— 正是本组要防的漏跑。
        /// </summary>
        public void TestShard_非法参数报错且合法参数通过()
        {
            foreach (var bad in new[] { null, "", "1", "0/4", "5/4", "1/0", "1/99", "a/b", "1/4/2" })
            {
                Assert.IsFalse(TestRunOptions.TryParseShard(bad, out _, out _, out string err),
                    $"「{bad}」应被判非法");
                Assert.IsTrue(!string.IsNullOrEmpty(err), $"「{bad}」被判非法但没有给出原因");
            }

            Assert.IsTrue(TestRunOptions.TryParseShard("3/4", out int idx, out int cnt, out _), "3/4 应合法");
            Assert.AreEqual(3, idx);
            Assert.AreEqual(4, cnt);
            Assert.IsTrue(TestRunOptions.TryParseShard(" 1 / 2 ", out idx, out cnt, out _), "带空格应合法");
            Assert.AreEqual(1, idx);
            Assert.AreEqual(2, cnt);
        }

        /// <summary>
        /// 分片与 `--only` 的组合：先过滤再切分 ⇒ `--only` 命中的套件仍会全部出现在某个片里。
        /// （切分发生在过滤之后，否则配 `--only` 时会切出空片。）
        /// </summary>
        public void TestShard_与过滤组合_命中项仍全部覆盖()
        {
            var filtered = FakeSuites(9);          // 假设 --only 之后剩这 9 个
            var seen = new List<string>();
            for (int i = 1; i <= 3; i++)
                foreach (var n in PickNames(filtered, i, 3)) seen.Add(n);
            Assert.AreEqual(9, seen.Count, "过滤后 9 个套件必须在 3 片里各出现一次");
            Assert.AreEqual(9, seen.Distinct().Count(), "不得重复");
        }
    }
}
