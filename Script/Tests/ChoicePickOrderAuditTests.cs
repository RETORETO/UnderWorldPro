using System;
using System.Collections.Generic;
using System.Linq;

namespace Script.Tests
{
    /// <summary>
    /// 【反"下标错位"审计（2026-10-29）】把"候选 ≥2 的取牌窗必须至少一条用例选非首个候选"
    /// 从"口头约定"变成机器可查的护栏。
    ///
    /// 为什么需要（真实缺口）：测试桩 `PendingGateway.AnswerOldest()` 恒选**第一个**候选，
    /// 于是"选中 X → 提交 Y"这类下标/语义错位在自动化里**永远绿**：
    ///  · 玩家选了第二个目标，服务端却按第一个生效；
    ///  · 数值窗看着能输入，其实恒回 `NumberDefault`（本次就把这条做成了负例，见下）。
    /// 这类 bug 不会崩、不会报错，只会让"点 A 生效 B"，人工不细看也发现不了。
    ///
    /// 三条判据（都是**只读扫描**，不改任何业务数据）：
    ///  ① **用例级**（2026-10-29 由文件级收紧）：凡涉及候选选择的**每一条**用例，必须
    ///     「显式指定候选」（`AnswerAt(`/`AnswerLast(`/`PickFromArena(`/`SelectByUid(`）或
    ///     「声明单候选」（`AnswerOnlyCandidate()`，它自身断言候选数恰为 1）。
    ///     ——文件级只能拦住"整个文件只会 AnswerOldest"，一条用例忘了选则永远看不见。
    ///  ② **路径级**：6 条高频决策路径各必须有**一条契约用例**，且该方法体内必须含"非首候选"特征
    ///     ——别人删掉某条契约时会立刻变红（契约用例最容易被后来者当"可选项"删掉）。
    ///  ③ **扫描自检**：断言确实读到了足够多的测试源码、切出了足够多的用例方法，
    ///     防止"目录扫空 ⇒ 判据永远绿"（本仓库踩过：判据自称完备、其实没命中任何对象）。
    ///
    /// 边界（别把它当万灵）：本判据证明"每条用例都指定了候选"，**不证明**每条取牌路径都被覆盖；
    /// 覆盖度看 `ChoiceWindowContractsTests`（6 条）与各卡行为用例。
    /// </summary>
    public class ChoicePickOrderAuditTests : TestRunner
    {
        private const string TestsDir = "res://Script/Tests/";

        /// <summary>契约用例清单：路径 → (用例方法名, 方法体内必须出现的"非首候选"特征)。</summary>
        private static readonly (string Path, string Method, string Evidence)[] RequiredContracts =
        {
            ("SelectTarget（场上点选）", "TestContract_SelectTarget_弹窗到回包全程", "PickFromArena("),
            ("PayOrTap（支付/横置）", "TestContract_PayOrTap_选第二个选项也必须正确回包", "buttons[1].EmitSignal"),
            ("NumberInput（数值输入）", "TestContract_NumberInput_输入值必须进入回包", "input.Text = \"4\""),
            ("InspectCards（检视）", "TestContract_InspectCards_只有确认没有取消", "buttons[0].EmitSignal"),
            ("SelectHandCard（区域选卡）", "TestContract_SelectHandCard_选第二个候选不能被吞成第一个",
                "SelectByUid(\"contract_pick_B\")"),
            ("SelectTriggerOrder（触发排序）", "TestContract_SelectTriggerOrder_提交后窗口必须留着等下一轮",
                "AllEnterButton"),
        };

        // ==================== ① 用例级 ====================

        /// <summary>
        /// **每一条**涉及候选选择的用例，必须「显式指定候选」或「声明单候选」——不再允许靠同文件其它用例兜底。
        ///
        /// 口径（2026-10-29 用户裁定：由文件级收紧到用例级）：
        ///  · 涉及候选选择的信号：块内出现 `AnswerOldest(` / `AnswerAt(` / `AnswerLast(` /
        ///    `AnswerAmountAt(` / `PickFromArena(` / `SelectByUid(`；
        ///  · 满足条件（任一）：`AnswerAt(`（作者必须写出下标）/ `AnswerLast(`（选最末）/
        ///    `AnswerAmountAt(`（写出数值）/ `PickFromArena(` / `SelectByUid(` / **`AnswerOnlyCandidate(`**。
        ///
        /// 关于豁免为什么不是空操作：`AnswerOnlyCandidate()` 会**断言候选数恰为 1**（见 `JCTestStubs`）。
        /// 候选多于 1 时用它 ⇒ 当场失败，所以它不能被用来给"懒得选"的用例凑数。
        /// 这正是文件级判据做不到的：文件级只看"本文件有没有证据"，一条用例忘选也不会被发现。
        /// </summary>
        public void TestAudit_每条取牌用例必须显式指定候选或声明单候选()
        {
            var files = TestSources();
            var violations = new List<string>();
            int methods = 0, choosing = 0, satisfied = 0;

            foreach (var kv in files)
            {
                var src = StripComments(kv.Value);
                foreach (var (method, body) in TestMethods(src))
                {
                    methods++;
                    if (!ContainsAny(body, "AnswerOldest(", "AnswerAt(", "AnswerLast(",
                                           "AnswerAmountAt(", "PickFromArena(", "SelectByUid("))
                        continue;
                    choosing++;

                    if (ContainsAny(body, "AnswerAt(", "AnswerLast(", "AnswerAmountAt(",
                                          "PickFromArena(", "SelectByUid(", "AnswerOnlyCandidate("))
                    {
                        satisfied++;
                        continue;
                    }
                    violations.Add($"{kv.Key}::{method}");
                }
            }

            Assert.AreEqual(0, violations.Count,
                $"这 {violations.Count} 条用例只用了 `AnswerOldest()`（恒选首个候选）⇒ 下标错位类 bug 在它们身上不可见。\n"
                + "请改成 `AnswerLast()` / `AnswerAt(i, uid)` 显式指定；确实只有一个候选时用 "
                + "`AnswerOnlyCandidate()`（它会断言候选数恰为 1）：\n  "
                + string.Join("\n  ", violations));

            // 扫描自检（否则判据可能在"扫到 0 个用例"时永远绿）
            Assert.IsTrue(methods >= 400, $"应切出 ≥400 个用例方法（实际 {methods}）：切分逻辑失效会让本判据永远绿");
            Assert.IsTrue(choosing > 0, "应至少有一条用例涉及候选选择（否则判据已失去意义）");
            Assert.IsTrue(satisfied <= choosing, $"统计不一致：满足 {satisfied} > 涉及 {choosing}");
        }

        // ==================== ② 路径级：6 条契约必须存在且含非首候选特征 ====================

        /// <summary>
        /// 6 条高频决策路径各必须有一条契约用例，且方法体内含"非首候选"特征。
        ///
        /// 这条同时防两类退化：
        ///  · **删用例**：契约被删 ⇒ 找不到方法名（本仓库历史上确有"用例被静默删除"的先例）；
        ///  · **改用例**：把"选第二个"改回"选第一个" ⇒ 特征串消失。
        /// </summary>
        public void TestAudit_六条专用窗契约必须含非首候选断言()
        {
            var src = ReadSource(TestsDir + "ChoiceWindowContractsTests.cs");
            Assert.IsFalse(string.IsNullOrEmpty(src), "必须能读到 `ChoiceWindowContractsTests.cs`（契约用例的载体）");
            var body = StripComments(src);

            var violations = new List<string>();
            foreach (var (path, method, evidence) in RequiredContracts)
            {
                int at = body.IndexOf(method, StringComparison.Ordinal);
                if (at < 0) { violations.Add($"{path}：找不到契约用例 `{method}`（被删或改名）"); continue; }

                // 方法体＝从方法名到下一个 `public void Test` 之前（用例类里方法体不会嵌套方法）
                int end = body.IndexOf("public void Test", at + method.Length, StringComparison.Ordinal);
                string methodBody = end > at ? body.Substring(at, end - at) : body.Substring(at);
                if (!methodBody.Contains(evidence, StringComparison.Ordinal))
                    violations.Add($"{path}：`{method}` 缺少非首候选特征 `{evidence}`（可能被改回「选第一个」）");
            }

            Assert.AreEqual(0, violations.Count,
                "专用窗契约退化：\n  " + string.Join("\n  ", violations));
            Assert.AreEqual(6, RequiredContracts.Length, "契约清单应恒为 6 条（6 种高频专用窗）");
        }

        // ==================== ③ 扫描自检 ====================

        /// <summary>
        /// 防止"目录扫空 ⇒ 判据永远绿"：必须读到足量测试源码，且能命中几个必然存在的文件。
        /// </summary>
        public void TestAudit_扫描自检_必须真的读到测试源码()
        {
            var files = TestSources();
            Assert.IsTrue(files.Count >= 100,
                $"应读到 ≥100 个测试源码文件（实际 {files.Count}）：目录路径写错会让判据①②永远绿");

            foreach (var must in new[] { "ChoiceWindowContractsTests.cs", "JCTestStubs.cs", "ChoiceLifecycleTests.cs" })
                Assert.IsTrue(files.ContainsKey(must), $"扫描结果里应包含 `{must}`（否则路径/后缀判定有误）");

            // 证据链自检：桩里必须真的有这两个 API，否则判据①在检查一个不存在的符号
            var stubs = StripComments(files["JCTestStubs.cs"]);
            Assert.IsTrue(stubs.Contains("public void AnswerOldest()", StringComparison.Ordinal),
                "`PendingGateway.AnswerOldest()` 应存在（判据①的检查对象）");
            Assert.IsTrue(stubs.Contains("public void AnswerLast()", StringComparison.Ordinal),
                "`PendingGateway.AnswerLast()` 应存在（非首候选的标准入口）");
        }

        // ==================== 扫描工具 ====================

        /// <summary>是否包含任一特征串。</summary>
        private static bool ContainsAny(string src, params string[] needles)
        {
            if (string.IsNullOrEmpty(src)) return false;
            foreach (var n in needles)
                if (src.Contains(n, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>
        /// 把源码切成「用例方法 → 方法体」。
        ///
        /// 切法：先收集所有**声明起点**（`public void ` / `private void ` / `public static ` …），
        /// 再取相邻两个起点之间的片段。这样辅助方法（`private static xxx`）不会把它的文本
        /// 混进上一条用例的判定范围——否则"辅助方法里有 `AnswerAt(`" 会让整片用例被误判为已满足。
        /// </summary>
        private static List<(string Method, string Body)> TestMethods(string src)
        {
            var starts = new List<(int At, string Name, bool IsTest)>();
            foreach (var decl in new[]
                     {
                         "public void ", "private void ", "public static ", "private static ",
                         "public bool ", "private bool ",
                     })
            {
                int from = 0;
                while (true)
                {
                    int at = src.IndexOf(decl, from, StringComparison.Ordinal);
                    if (at < 0) break;
                    int nameEnd = src.IndexOf('(', at);
                    if (nameEnd < 0) break;
                    int nameStart = at + decl.Length;
                    if (nameEnd <= nameStart) { from = nameEnd; continue; }
                    string name = src.Substring(nameStart, nameEnd - nameStart).Trim();
                    starts.Add((at, name, name.StartsWith("Test", StringComparison.Ordinal)));
                    from = nameEnd;
                }
            }
            starts.Sort((a, b) => a.At.CompareTo(b.At));

            var list = new List<(string, string)>();
            for (int i = 0; i < starts.Count; i++)
            {
                if (!starts[i].IsTest) continue;
                int end = i + 1 < starts.Count ? starts[i + 1].At : src.Length;
                list.Add((starts[i].Name, src.Substring(starts[i].At, end - starts[i].At)));
            }
            return list;
        }

        private static Dictionary<string, string> TestSources()
        {
            var map = new Dictionary<string, string>();
            foreach (var f in global::Godot.DirAccess.GetFilesAt(TestsDir))
            {
                if (string.IsNullOrEmpty(f) || !f.EndsWith(".cs", StringComparison.Ordinal)) continue;
                var src = ReadSource(TestsDir + f);
                if (!string.IsNullOrEmpty(src)) map[f] = src;
            }
            return map;
        }

        private static string ReadSource(string resPath)
        {
            var path = global::Godot.ProjectSettings.GlobalizePath(resPath);
            try
            {
                return System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// 去掉 `//` 行注释与 `/* */` 块注释（**字符串字面量里的同形符号不处理**，够用即可）。
        /// 目的：注释里写 "AnswerOldest()" 不能算作证据（否则判据可被注释"骗过"）。
        /// </summary>
        private static string StripComments(string src)
        {
            if (string.IsNullOrEmpty(src)) return "";
            var sb = new System.Text.StringBuilder(src.Length);
            bool inLine = false, inBlock = false, inStr = false;

            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                char next = i + 1 < src.Length ? src[i + 1] : '\0';

                if (inLine)
                {
                    if (c == '\n') { inLine = false; sb.Append(c); }
                    continue;
                }
                if (inBlock)
                {
                    if (c == '*' && next == '/') { inBlock = false; i++; }
                    continue;
                }
                if (inStr)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < src.Length) { sb.Append(src[i + 1]); i++; continue; }
                    if (c == '"') inStr = false;
                    continue;
                }
                if (c == '/' && next == '/') { inLine = true; i++; continue; }
                if (c == '/' && next == '*') { inBlock = true; i++; continue; }
                if (c == '"') { inStr = true; sb.Append(c); continue; }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
