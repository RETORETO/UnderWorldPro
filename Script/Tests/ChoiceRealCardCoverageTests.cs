using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【覆盖度·批5⑤】"登记了决策窗"的卡，是否真有**真实卡驱动**的用例。
    ///
    /// 为什么要单独一条：`ChoiceSpec` 是**声明**，`ChoiceSpecAssert.Verify` 才是**验证**。
    /// 现在 36 条登记里绝大多数只有静态校验（声明里的 `EffectId`/`Timing` 与卡数据一致），
    /// **没有任何一条用例真的把那张卡摆上场、让它弹一次窗**。于是「Kind 选择错」（该点场上高亮卡
    /// 却开了通用弹窗）这一类问题——腾讯文档里 B-JC043/046/062/064/108/110——仍然只能靠人报：
    /// 声明写得再漂亮，也不会发现"窗的类型根本不对"。
    ///
    /// 判据（§八 第 2 项门禁的落地）：
    ///  ① `ChoiceSpecTable` 里登记过的卡号，覆盖率不得低于基线（**只许升不许降**）；
    ///  ② 缺口清单只打印（不失败）——它是待办，不是违规。
    ///
    /// 基线为什么是"数量"而不是"卡号清单"：清单模式要求在 36 条里逐条登记审计细节，
    /// 维护成本高于收益；数量门禁已能拦住"新增登记却不配用例"的退化。
    /// 需要精确清单时看打印输出。
    /// </summary>
    public class ChoiceRealCardCoverageTests : TestRunner
    {
        /// <summary>
        /// 基线（2026-10-29 实测，抬过一次）：登记卡里有真实卡驱动用例的数量＝**21**。
        ///
        /// 第一轮基线是 4，由 `JCRealCardCoverageTests` 首次建门禁时实测得到；
        /// 同日 `JCRealCardTableTests` 把 17 张 `OnSorceryCast` 全部摆上场跑通 ⇒ **4 → 21**（缺口 35 → 18）。
        /// 抬基线的依据不是"数字变大好看"，而是这 17 条用例真的让引擎发请求/真的打出（见该套件注释）。
        ///
        /// 为什么第一轮不是 5：`JC124` 那条验的是「构筑级回场触发**不询问玩家**」（本该无窗），
        /// 它不需要 `Verify`，所以不计入"有 Verify 的覆盖"——这不是漏，是那条用例的形态不同。
        /// </summary>
        private const int BaselineCovered = 21;

        /// <summary>匹配 `ChoiceSpecAssert.Verify(probe, "JC004")` 这类**带卡号**的调用。</summary>
        private static readonly Regex VerifyWithId =
            new Regex(@"ChoiceSpecAssert\.Verify\(\s*[\w.]+\s*,\s*""([A-Za-z0-9_]+)""\s*\)", RegexOptions.Compiled);

        private static string AllTestSources(out int files)
        {
            files = 0;
            var sb = new System.Text.StringBuilder();
            var dir = DirAccess.Open("res://Script/Tests");
            Assert.IsNotNull(dir, "应能打开测试目录");
            if (dir == null) return "";
            foreach (var f in dir.GetFiles())
            {
                if (!f.EndsWith(".cs", StringComparison.Ordinal)) continue;
                var fa = FileAccess.Open("res://Script/Tests/" + f, FileAccess.ModeFlags.Read);
                if (fa == null) continue;
                sb.Append('\n').Append(fa.GetAsText());
                fa.Close();
                files++;
            }
            return sb.ToString();
        }

        /// <summary>① 覆盖率不得低于基线。</summary>
        public void TestRealCardCoverage_不得低于基线()
        {
            var all = ChoiceSpecTable.All;
            Assert.IsTrue(all.Count >= 30, $"登记表应有 ≥30 张卡（实际 {all.Count}）：读不到会让判据永远绿");

            string src = AllTestSources(out int files);
            Assert.IsTrue(files >= 100, $"应扫到 ≥100 个测试源码文件（实际 {files}）");

            var covered = new HashSet<string>();
            foreach (Match m in VerifyWithId.Matches(src))
                if (all.ContainsKey(m.Groups[1].Value)) covered.Add(m.Groups[1].Value);

            Assert.IsTrue(covered.Count >= BaselineCovered,
                $"有真实卡驱动用例的登记卡从 {BaselineCovered} 降到 {covered.Count} ⇒ "
                + "有人删了真实卡用例（静态声明校验替代不了它：声明不会发现『窗的类型根本不对』）。"
                + $"已覆盖：{string.Join("、", covered)}");

            var missing = new List<string>();
            foreach (var kv in all)
                if (!covered.Contains(kv.Key)) missing.Add(kv.Key);
            GD.Print($"[真实卡覆盖] 登记 {all.Count} 张 / 有真实卡用例 {covered.Count} 张 / 缺口 {missing.Count} 张："
                     + string.Join("、", missing));
        }

        /// <summary>② 自检：正则必须真的能从源码里抓到已知存在的那几条调用。</summary>
        public void TestRealCardCoverage_扫描自检()
        {
            var all = ChoiceSpecTable.All;
            string src = AllTestSources(out _);
            var hits = new HashSet<string>();
            foreach (Match m in VerifyWithId.Matches(src))
                if (all.ContainsKey(m.Groups[1].Value)) hits.Add(m.Groups[1].Value);

            // 这 5 张是 2026-10-29 已确认存在的真实卡用例，扫描抓不到就说明正则失效（而不是"没人写"）。
            foreach (var known in new[] { "JC004", "JC104", "JC083", "JC119" })
                Assert.IsTrue(hits.Contains(known),
                    $"扫描应能抓到 {known} 的真实卡用例调用（抓不到 ⇒ 正则有误，判据会退化成永远绿）");
        }
    }
}
