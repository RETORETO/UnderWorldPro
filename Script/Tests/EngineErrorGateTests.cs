using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【引擎错误门禁·自测】证明 <see cref="EngineErrorGate"/> 真的挂在引擎错误流上，而不是一个空壳。
    ///
    /// <para>
    /// **为什么要自测**：门禁这类"只在出问题时才说话"的东西最容易假绿——如果 `OS.AddLogger`
    /// 在当前 Godot 版本上根本没回调、或者字段对不上，门禁会永远返回"0 条错误"，
    /// 于是全量永远是绿的，而人以为"引擎没有报错"。所以必须**主动制造一条真错误**去撞它。
    /// </para>
    ///
    /// <para>
    /// **做法**：不用 mock、不调私有方法——直接 `GD.PushError(...)`，让引擎自己走一遍
    /// `ERR_PRINT` → Logger 的真实链路，再用一个**临时挂上的门禁实例**观察回调是否发生、字段是否正确。
    /// 错误文本带 <see cref="EngineErrorGate.SelfTestMarker"/>，全局门禁会跳过它
    /// （否则"证明门禁有效"每次都会让全量变红）。
    /// </para>
    /// </summary>
    public sealed class EngineErrorGateTests : TestRunner
    {
        /// <summary>
        /// 核心用例：真错误 ⇒ 临时门禁实例收到 ⇒ 类型/归因字段可用。
        /// 这条一旦红，说明门禁整体失效（`OS.AddLogger` 回调没接上、或签名漂移），
        /// 此时全量的"引擎错误 0"不可信。
        /// </summary>
        public void TestGate_真错误能被捕获且带归因()
        {
            var probe = new EngineErrorGate();
            string savedSuite = EngineErrorGate.CurrentSuite;
            string savedCase = EngineErrorGate.CurrentCase;

            OS.AddLogger(probe);
            try
            {
                EngineErrorGate.CurrentSuite = "EngineErrorGateTests";
                EngineErrorGate.CurrentCase = "TestGate_真错误能被捕获且带归因";
                GD.PushError(EngineErrorGate.SelfTestMarker + "：故意触发的引擎错误，用于验证门禁链路");
            }
            finally
            {
                OS.RemoveLogger(probe);
                EngineErrorGate.CurrentSuite = savedSuite;
                EngineErrorGate.CurrentCase = savedCase;
            }

            Assert.IsTrue(probe.Entries.Count > 0,
                "门禁没有收到任何引擎错误：OS.AddLogger 的回调没接上（或 Godot 版本不兼容），" +
                "此时全量里的「引擎错误 0」不可信");

            var e = probe.Entries[0];
            bool marked = (e.Code != null && e.Code.Contains(EngineErrorGate.SelfTestMarker))
                          || (e.Rationale != null && e.Rationale.Contains(EngineErrorGate.SelfTestMarker));
            Assert.IsTrue(marked, $"收到的第一条错误不是自测那条（实际：{e.Describe()}）—— 说明回调顺序/字段映射有问题");
            Assert.IsTrue(e.IsFailure, $"GD.PushError 应被归类为「算失败」，实际 ErrorType={e.ErrorType}（{e.ErrorTypeName}）");
            Assert.AreEqual("EngineErrorGateTests", e.Suite, "套件归因字段不正确，报告里会指错人");
            Assert.AreEqual("TestGate_真错误能被捕获且带归因", e.Case, "用例归因字段不正确，报告里会指错人");
        }

        /// <summary>
        /// 反向：警告（`GD.PushWarning`）不该让全量变红。
        /// 缺了这条，门禁会退化成"引擎里任何输出都算失败"，谁都不敢再碰日志。
        /// </summary>
        public void TestGate_警告不算失败()
        {
            var probe = new EngineErrorGate();
            OS.AddLogger(probe);
            try
            {
                GD.PushWarning(EngineErrorGate.SelfTestMarker + "：故意触发的引擎警告，用于验证「警告不判红」");
            }
            finally
            {
                OS.RemoveLogger(probe);
            }

            Assert.IsTrue(probe.Entries.Count > 0, "门禁没收到警告（`_LogError` 的 errorType 分支可能没接）");
            var e = probe.Entries[0];
            Assert.IsFalse(e.IsFailure, $"警告不应算失败，实际被归类为 {e.ErrorTypeName}");
        }

        /// <summary>
        /// 全局门禁必须**跳过**自测标记的错误，否则"证明门禁有效"这件事本身会让全量永远红。
        /// 这条守的是自测与门禁之间的契约，不是业务逻辑。
        /// </summary>
        public void TestGate_自测错误不污染全局门禁()
        {
            var global = EngineErrorGate.Current;
            Assert.IsNotNull(global, "全局门禁未安装（TestsRunner 应在本套件之前 EngineErrorGate.Install）");

            int before = global.Entries.Count;
            GD.PushError(EngineErrorGate.SelfTestMarker + "：这条必须被全局门禁丢弃");

            Assert.AreEqual(before, global.Entries.Count,
                "全局门禁收录了带自测标记的错误：全量会因此变红，自测与门禁的豁免契约失效");
        }

        /// <summary>
        /// 白名单结构检查：只许收缩、每条必须有具体正则和理由、正则必须能编译。
        /// 目的不是"现在有几条"，而是**拦住"以后顺手加一条 .* 把门禁关掉"**。
        /// </summary>
        public void TestGate_白名单只许收缩且每条有理有据()
        {
            var rules = EngineErrorWhitelist.Rules;
            Assert.IsTrue(rules.Length <= EngineErrorWhitelist.Baseline,
                $"白名单条目 {rules.Length} 条，超过基线 {EngineErrorWhitelist.Baseline}——" +
                "加豁免前先证明这条错误真的无害（绝大多数情况它指向一个真实缺陷）");

            for (int i = 0; i < rules.Length; i++)
            {
                var r = rules[i];
                Assert.IsFalse(string.IsNullOrWhiteSpace(r.Pattern), $"白名单第 {i} 条没有正则");
                Assert.IsFalse(string.IsNullOrWhiteSpace(r.Reason), $"白名单第 {i} 条没有写理由（{r.Pattern}）");
                Assert.IsTrue(r.Pattern != ".*" && r.Pattern != ".+" && r.Pattern != ".*?",
                    $"白名单第 {i} 条用了万能正则「{r.Pattern}」——等于关掉门禁");
                try { _ = new Regex(r.Pattern); }
                catch (ArgumentException ex) { throw new AssertFailedException($"白名单第 {i} 条正则无法编译：{ex.Message}"); }
            }
        }

        /// <summary>
        /// 白名单匹配语义检查：命中返回理由、不命中返回 null。
        /// 没有这条，白名单里写错一个字符就会静默地"永远不命中"，看起来加了豁免实际没加。
        /// </summary>
        public void TestGate_白名单匹配语义()
        {
            var any = new EngineErrorGate.Entry { File = "res://A.cs", Function = "Foo", Code = "cond", Rationale = "" };
            Assert.IsNull(EngineErrorWhitelist.Match(any),
                "当前白名单为空，任何错误都不该被豁免；实际返回了理由 ⇒ 匹配逻辑把什么都当命中了");
        }
    }
}
