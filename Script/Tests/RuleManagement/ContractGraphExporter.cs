using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Script.Data.Effects.Contracts;

namespace Script.Tests
{
    /// <summary>
    /// 【S10.3】契约图导出：把"契约 → 消费者符号 / 必要场景 / 回归套件"反射成一个机器可读文件，
    /// 供 `工具/契约图.py` 派生"改动文件 → 契约 → 应跑套件"。
    ///
    /// <para>**为什么先导出再在 Python 里算**：类型→文件的映射是**文件系统事实**（扫 `Script/**/*.cs`
    /// 的 class 声明），在 Python 侧扫一次最直接；但"哪些符号属于哪个契约""哪些套件要回归"
    /// 是**契约知识**，只能来自 <see cref="EffectContractRegistry"/>。两边各自只做自己掌握事实的那半，
    /// 谁都不抄一份对方的表。</para>
    ///
    /// <para>**过滤器展开**：`RelatedSuiteFilters` 用的是与 `TestsRunner --only` **完全相同**的匹配语义
    /// （套件名或任一用例名的**大小写不敏感子串**）。展开成真实套件名后，命中 0 个即记入
    /// <see cref="ContractDump.DeadFilters"/> —— 旧硬编码表里写错一个套件名不会有人发现，现在会红。</para>
    /// </summary>
    public static class ContractGraphExporter
    {
        public sealed class ConsumerDump
        {
            public string Stage { get; set; }
            public string Symbol { get; set; }
            public bool Wired { get; set; }
            public string Note { get; set; }
        }

        public sealed class ContractDump
        {
            public string ContractId { get; set; }
            public string Implementation { get; set; }
            public List<string> RequiredScenarioIds { get; } = new();
            public List<string> RelatedSuiteFilters { get; } = new();
            public List<string> RelatedSuites { get; } = new();
            public List<string> DeadFilters { get; } = new();
            public List<ConsumerDump> Consumers { get; } = new();
        }

        public sealed class Result
        {
            public List<string> Suites { get; } = new();
            public List<ContractDump> Contracts { get; } = new();

            public int ConsumerCount => Contracts.Sum(c => c.Consumers.Count);
            public int DeadFilterCount => Contracts.Sum(c => c.DeadFilters.Count);
        }

        /// <summary>套件名 → 该套件的用例名（与 `TestsRunner` 的 `--only` 匹配同源）。</summary>
        private static Dictionary<string, string[]> SuiteCases()
        {
            var map = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var r in TestsRunner.BuildRunners())
            {
                var t = r.GetType();
                var names = t.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(m => m.Name.StartsWith("Test", StringComparison.Ordinal)
                                && m.GetParameters().Length == 0
                                && m.ReturnType == typeof(void))
                    .Select(m => m.Name)
                    .ToArray();
                map[t.Name] = names;
            }
            return map;
        }

        /// <summary>与 `TestRunOptions.Matches` 同语义：套件名或任一用例名的忽略大小写子串命中。</summary>
        private static bool FilterHits(string filter, string suite, string[] cases)
        {
            if (string.IsNullOrEmpty(filter)) return false;
            if (suite != null && suite.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            foreach (var c in cases)
                if (c.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static Result Export()
        {
            var result = new Result();
            var suiteCases = SuiteCases();
            foreach (var name in suiteCases.Keys.OrderBy(x => x, StringComparer.Ordinal))
                result.Suites.Add(name);

            foreach (var c in EffectContractRegistry.All.OrderBy(x => x.ContractId, StringComparer.Ordinal))
            {
                var dump = new ContractDump
                {
                    ContractId = c.ContractId,
                    Implementation = c.Implementation.ToString(),
                };
                dump.RequiredScenarioIds.AddRange(c.RequiredScenarioIds);
                dump.RelatedSuiteFilters.AddRange(c.RelatedSuiteFilters);

                foreach (var filter in c.RelatedSuiteFilters)
                {
                    var hit = suiteCases
                        .Where(kv => FilterHits(filter, kv.Key, kv.Value))
                        .Select(kv => kv.Key)
                        .OrderBy(x => x, StringComparer.Ordinal)
                        .ToList();
                    if (hit.Count == 0) dump.DeadFilters.Add(filter);
                    foreach (var s in hit)
                        if (!dump.RelatedSuites.Contains(s)) dump.RelatedSuites.Add(s);
                }

                foreach (var b in c.Consumers)
                {
                    dump.Consumers.Add(new ConsumerDump
                    {
                        Stage = b.Stage.ToString(),
                        Symbol = b.Symbol,
                        Wired = b.Wired,
                        Note = b.Note,
                    });
                }
                result.Contracts.Add(dump);
            }
            return result;
        }

        public static string BuildJson(Result r)
        {
            var payload = new
            {
                schemaVersion = 1,
                generatedBy = "python 工具/规则契约.py export（反射导出，禁止手改）",
                counts = new
                {
                    suites = r.Suites.Count,
                    contracts = r.Contracts.Count,
                    consumers = r.ConsumerCount,
                    deadFilters = r.DeadFilterCount,
                },
                suites = r.Suites,
                contracts = r.Contracts.Select(c => new
                {
                    contractId = c.ContractId,
                    implementation = c.Implementation,
                    requiredScenarioIds = c.RequiredScenarioIds,
                    relatedSuiteFilters = c.RelatedSuiteFilters,
                    relatedSuites = c.RelatedSuites,
                    deadFilters = c.DeadFilters,
                    consumers = c.Consumers.Select(x => new
                    {
                        stage = x.Stage,
                        symbol = x.Symbol,
                        wired = x.Wired,
                        note = x.Note,
                    }).ToList(),
                }).ToList(),
            };
            return JsonSerializer.Serialize(payload, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                // 不设 Encoder：与 ScenarioBindingExporter 同一理由（避开 System.Text.Encodings.Web 双版本 CS0433）
            }) + "\n";
        }
    }
}
