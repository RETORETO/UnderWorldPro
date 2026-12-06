using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Script.Data.Effects.Contracts;

namespace Script.Tests
{
    /// <summary>
    /// 【S10.2】场景绑定导出：把 `[Scenario]` 声明反射成机器可读的绑定表。
    ///
    /// <para>**为什么反射而不是手写 JSON**：手写表等于"再抄一份真源"，改一次用例名就会悄悄失配；
    /// 反射只看得见**真实存在且已注册**的套件方法 —— 方法被删/改名，绑定自然消失，校验当场红，
    /// 不会出现"表上写着有人验、实际那条用例早没了"。</para>
    ///
    /// <para>**只扫已注册套件**（`TestsRunner.BuildRunners()`）：写在不被注册的类上的 `[Scenario]`
    /// 永远不会执行，若当成证据就是假绿。</para>
    /// </summary>
    public static class ScenarioBindingExporter
    {
        public sealed class Result
        {
            /// <summary>绑定条目（直接用契约层的 DTO，避免两套同形结构互转时漏字段）。</summary>
            public List<ScenarioBindingEntry> Bindings { get; } = new();
            /// <summary>声明了 [Scenario] 但同一场景被多处声明的那些（不算错，但要可见）。</summary>
            public List<string> SharedScenarios { get; } = new();
            /// <summary>已注册套件上的 [Scenario] 总数（绑定条目数应与之相等）。</summary>
            public int DeclaredCount { get; set; }
            public int SuiteCount { get; set; }
            public int MethodCount { get; set; }
            /// <summary>没有任何场景背书的场景 ID（契约/承诺里被引用却无人声明）。</summary>
            public List<string> UnboundReferenced { get; } = new();

            public int DistinctScenarios => Bindings.Select(b => b.ScenarioId)
                .Distinct(StringComparer.Ordinal).Count();
        }

        /// <summary>扫已注册套件收集绑定（不执行任何用例）。</summary>
        public static Result Export()
        {
            var result = new Result();
            var runners = TestsRunner.BuildRunners();
            result.SuiteCount = runners.Count;

            var seen = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var distinctMethods = new HashSet<string>(StringComparer.Ordinal);

            foreach (var runner in runners)
            {
                var type = runner.GetType();
                var suite = type.Name;
                foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!m.Name.StartsWith("Test", StringComparison.Ordinal)) continue;
                    if (m.GetParameters().Length != 0) continue;
                    if (m.ReturnType != typeof(void)) continue;

                    distinctMethods.Add($"{suite}.{m.Name}");
                    result.MethodCount++;

                    foreach (var attribute in m.GetCustomAttributes<ScenarioAttribute>())
                    {
                        if (string.IsNullOrWhiteSpace(attribute.ScenarioId)) continue;
                        string scn = attribute.ScenarioId.Trim();
                        result.DeclaredCount++;
                        result.Bindings.Add(new ScenarioBindingEntry
                        {
                            ScenarioId = scn, Suite = suite, Method = m.Name,
                            AdmissionProfile = attribute.AdmissionProfile,
                        });
                        if (!seen.TryGetValue(scn, out var targets))
                        {
                            targets = new List<string>();
                            seen[scn] = targets;
                        }
                        var target = $"{suite}.{m.Name}";
                        if (!targets.Contains(target)) targets.Add(target);
                    }
                }
            }

            foreach (var kv in seen.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                if (kv.Value.Count > 1) result.SharedScenarios.Add($"{kv.Key} → {string.Join(" / ", kv.Value)}");
            }

            // 契约与承诺里被引用、但没有任何方法声明的场景：不阻断导出（导出只记录事实），
            // 由校验器决定"阻断"还是"进队列"。
            var referenced = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in EffectContractRegistry.All)
                foreach (var s in c.RequiredScenarioIds) referenced.Add(s);
            var expDoc = RuleManagementStore.LoadExpectations(out _);
            if (expDoc != null)
            {
                foreach (var e in expDoc.Expectations)
                    foreach (var s in e.RequiredScenarios) referenced.Add(s);
            }

            foreach (var s in referenced.OrderBy(x => x, StringComparer.Ordinal))
                if (!seen.ContainsKey(s)) result.UnboundReferenced.Add(s);

            result.Bindings.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.ScenarioId, b.ScenarioId);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Suite, b.Suite);
                return c != 0 ? c : string.CompareOrdinal(a.Method, b.Method);
            });
            return result;
        }

        /// <summary>生成 `scenario-bindings.json` 的文本（稳定排序，便于 diff 与指纹）。</summary>
        public static string BuildJson(Result r)
        {
            var payload = new
            {
                schemaVersion = 1,
                generatedBy = "python 工具/规则契约.py export（反射导出，禁止手改）",
                counts = new
                {
                    suites = r.SuiteCount,
                    methods = r.MethodCount,
                    declared = r.DeclaredCount,
                    distinctScenarios = r.DistinctScenarios,
                    sharedScenarios = r.SharedScenarios.Count,
                    unboundReferenced = r.UnboundReferenced.Count,
                },
                bindings = r.Bindings.Select(b => b.AdmissionProfile == null
                    ? (object)new { scenarioId = b.ScenarioId, suite = b.Suite, method = b.Method }
                    : new { scenarioId = b.ScenarioId, suite = b.Suite, method = b.Method,
                        admissionProfile = b.AdmissionProfile }).ToList(),
                sharedScenarios = r.SharedScenarios,
                unboundReferenced = r.UnboundReferenced,
                contracts = EffectContractRegistry.All.Select(c => new
                {
                    contractId = c.ContractId,
                    implementation = c.Implementation.ToString(),
                    requiredScenarioIds = c.RequiredScenarioIds.ToList(),
                }).ToList(),
            };
            return JsonSerializer.Serialize(payload, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                // 不设 Encoder：默认会把中文转义成 \uXXXX，且 `System.Text.Encodings.Web` 9.0/10.0
                // 双版本并存时显式引用它会让 csc 报 CS0433（与 RuleManagementArtifacts 同一坑）。
            }) + "\n";
        }
    }
}
