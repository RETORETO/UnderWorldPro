using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Script.Data.Effects.Contracts;

namespace Script.Tests
{
    /// <summary>
    /// 【S10.5】证据链自洽（C# 侧）。**只读产物，不重算 Python 的判定**。
    ///
    /// <para>语言边界（写清楚以免被误读成"覆盖了全部 10 条"）：执行包 S10 点名的 10 条证据行为里，
    /// 1–8、10 的判定实现都在 Python（`工具/规则契约.py`），由 `python 工具/规则契约.py selftest --run-id &lt;id&gt;`
    /// 用临时夹具真跑并产出 JSON；本套件不重写那些判定（两处各写一遍同一判断，迟早给出两个答案）。
    /// 本套件只做**产物自洽**：注册表 ↔ 契约图 ↔ 场景绑定 ↔ U02 队列 这几份产物必须彼此对得上——
    /// 对不上就说明导出漏了、或有人手改了生成物。</para>
    /// </summary>
    public class RuleManagementEvidenceTests : TestRunner
    {
        private static string GenDir => "res://文档/进度与核查/规则契约/生成";

        private static string GenPath(string name)
            => ProjectSettings.GlobalizePath(GenDir + "/" + name);

        private static JsonDocument LoadOrNull(string name)
        {
            string p = GenPath(name);
            if (!File.Exists(p)) return null;
            return JsonDocument.Parse(File.ReadAllText(p));
        }

        /// <summary>
        /// 契约图的契约集合必须与注册表**完全相同**（不是"包含"）：注册表加了契约而没重导出，
        /// 或产物里残留已删契约，都会让影响面算错。
        /// </summary>
        public void TestEvidence_契约图契约集合与注册表一致()
        {
            using var graph = LoadOrNull("contract-consumers.json");
            Assert.IsNotNull(graph, "缺 生成/contract-consumers.json —— 先跑 export");

            var ids = graph.RootElement.GetProperty("contracts").EnumerateArray()
                .Select(c => c.GetProperty("contractId").GetString() ?? "")
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            var registry = EffectContractRegistry.All
                .Select(c => c.ContractId)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            Assert.AreEqual(string.Join(",", registry), string.Join(",", ids),
                "契约图与注册表的契约集合不一致（注册表改了没重导出，或产物里残留已删契约）");
            Assert.IsTrue(ids.Count > 0, "契约图为空（SCAN.EMPTY）");
        }

        /// <summary>
        /// 缺口队列与绑定表**不许有交集**：一个场景要么有用例证明、要么在缺口队列里，
        /// 两边都有就是"陈旧豁免"——真缺口与已完成混在一起，比缺证据更危险。
        /// </summary>
        public void TestEvidence_场景缺口与绑定不冲突()
        {
            using var bind = LoadOrNull("scenario-bindings.json");
            using var val = LoadOrNull("validation.json");
            Assert.IsNotNull(bind, "缺 生成/scenario-bindings.json —— 先跑 export");
            Assert.IsNotNull(val, "缺 生成/validation.json —— 先跑 export");

            var bound = bind.RootElement.GetProperty("bindings").EnumerateArray()
                .Select(b => b.GetProperty("scenarioId").GetString() ?? "")
                .ToHashSet(StringComparer.Ordinal);
            Assert.IsTrue(bound.Count > 0, "绑定表为空（SCAN.EMPTY）");

            var queue = val.RootElement.GetProperty("scenarioQueue").EnumerateArray()
                .Select(q => q.GetString() ?? "")
                .ToList();

            var both = queue
                .Select(q => q.Split('（')[0].Trim())
                .Where(bound.Contains)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            Assert.AreEqual(0, both.Count,
                "以下场景既已绑定又挂在缺口队列（陈旧豁免）：" + string.Join(", ", both));
        }

        /// <summary>
        /// U02 队列必须与**真实证据**记录的费用范围一致：
        /// ① `costRange.recorded` 等于最新指纹里记的值；② 有缺口 ⟺ 记录值≠当前值。
        /// 只写不清理（或提前清理）都会让这条判据红——队列既不能造假警报，也不能漏警报。
        /// </summary>
        public void TestEvidence_U02队列与费用范围一致()
        {
            using var fp = LoadOrNull("fingerprint.json");
            using var q = LoadOrNull("u02-queue.json");
            using var idx = LoadOrNull("card-abilities.json");
            Assert.IsNotNull(fp, "缺 生成/fingerprint.json —— 先跑 export");
            Assert.IsNotNull(idx, "缺 生成/card-abilities.json —— 先跑 export");

            Assert.IsTrue(fp.RootElement.TryGetProperty("costRange", out var recorded),
                "指纹里没有 costRange —— U02 的失效判定没有依据（不能拿 0–0 当默认）");
            Assert.AreNotEqual(JsonValueKind.Null, recorded.ValueKind,
                "指纹里 costRange 为 null —— 导出时没读到卡池费用范围");

            int rMin = recorded.GetProperty("min").GetInt32();
            int rMax = recorded.GetProperty("max").GetInt32();
            int cMin = idx.RootElement.GetProperty("costMin").GetInt32();
            int cMax = idx.RootElement.GetProperty("costMax").GetInt32();

            if (q == null)
            {
                // 队列是 verify-evidence 的产物；没跑过校验时不应凭空存在，但也不能因此判绿
                Assert.IsTrue(rMin == cMin && rMax == cMax,
                    "缺 生成/u02-queue.json 且费用范围已不一致 —— U02 队列未生成，证据失效无人知");
                return;
            }

            var qRoot = q.RootElement;
            Assert.AreEqual(rMin, qRoot.GetProperty("costRange").GetProperty("recorded").GetProperty("min").GetInt32(),
                "U02 队列记录的 min 与最新指纹不一致（队列是旧证据留下的）");
            Assert.AreEqual(rMax, qRoot.GetProperty("costRange").GetProperty("recorded").GetProperty("max").GetInt32(),
                "U02 队列记录的 max 与最新指纹不一致（队列是旧证据留下的）");

            bool drift = rMin != cMin || rMax != cMax;
            int entries = qRoot.GetProperty("entries").GetArrayLength();
            if (drift)
                Assert.IsTrue(entries > 0, $"费用范围已变（记录 {rMin}–{rMax} → 当前 {cMin}–{cMax}）但队列为空");
            else
                Assert.AreEqual(0, entries, "费用范围未变，队列却仍有条目（永远清不掉的假警报）");
        }
    }
}
