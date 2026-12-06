using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Script.Data.Effects.Contracts;

namespace Script.Tests
{
    /// <summary>
    /// 【S11.3】全库迁移清单（`生成/migration.json`）：每张卡**每个覆盖单元**（能力／模式／卡级规则）
    /// 处于三态之一，供"复查面到底缩了多少"有一个可观测数字。
    ///
    /// <para><b>本文件只描述结构接入，不描述证据（N04）。</b>之前把"承诺＋场景绑定齐备"叫作
    /// `Managed`／`MissingEvidence`，读起来像"已验收／缺证据"；但场景绑定只说明**有用例声明**，
    /// 用例这轮跑没跑、过没过、证据是否 Stale，都不在本文件里。改名是为了让名字不再越权：
    /// 通过／失败／过期由 `verify-evidence` 写出的 `logs/rule-contracts/coverage.json`（证据轴）承担，
    /// 两轴正交，禁止互相代替。</para>
    ///
    /// <list type="bullet">
    /// <item><b>Integrated</b>：该节点有承诺，且承诺要求的场景**都已绑定到具体用例**（结构接入完成）。</item>
    /// <item><b>MissingBinding</b>：有承诺，但至少一个必要场景还没有 `[Scenario]` 绑定（在
    /// `规则/场景缺口.json` 排队）。这一态**不算迁移完成**——有承诺没用例与没承诺，都不能让人放心改这一处。</item>
    /// <item><b>Pending</b>：没有任何承诺覆盖该节点（未迁移）。</item>
    /// </list>
    ///
    /// <para>**为什么把"卡级 scopeStatus"单列**：`受管范围.json` 写 Managed 但清单里还有 Pending 节点，
    /// 是"范围声明跑在实现前面"的证据。清单不改范围、也不判违规（违规由 `ValidateCoverage` 判），
    /// 只把这个矛盾摆出来——口径不同的两份文件互相掩护，是这类体系最典型的腐化方式。</para>
    ///
    /// <para>**计数只写事实**：`action`／`card` 节点不是覆盖单元（承诺可指向某个动作路径，覆盖判定按祖先关系），
    /// 但它们被排除这件事必须写在产物里，否则"节点总数"会被读成"只扫了 760 个节点"。</para>
    /// </summary>
    public static class MigrationExporter
    {
        public const string Integrated = "Integrated";
        public const string MissingBinding = "MissingBinding";
        public const string Pending = "Pending";

        /// <summary>覆盖单元（与 `ValidateCoverage` 同一集合：能力／模式／卡级规则）。</summary>
        private static readonly HashSet<string> CoverageKinds = new(StringComparer.Ordinal)
        {
            "ability", "mode", "cardRule",
        };

        public sealed class NodeState
        {
            public string Path { get; set; }
            public string Kind { get; set; }
            public string AbilityKey { get; set; }
            public string State { get; set; }
            public List<string> CoveredBy { get; } = new();
            public List<string> UnboundScenarios { get; } = new();
        }

        public sealed class CardState
        {
            public string CardUid { get; set; }
            public string Package { get; set; }
            /// <summary>受管范围里的状态（Managed / Pending / 未登记）。</summary>
            public string ScopeStatus { get; set; }
            public int Integrated { get; set; }
            public int MissingBinding { get; set; }
            public int Pending { get; set; }
            public List<NodeState> Nodes { get; } = new();
        }

        public sealed class Result
        {
            public List<CardState> Cards { get; } = new();
            public List<string> FirstBatch { get; } = new();
            public Dictionary<string, int> ExcludedKinds { get; } = new(StringComparer.Ordinal);
            public int IntegratedTotal => Cards.Sum(c => c.Integrated);
            public int MissingBindingTotal => Cards.Sum(c => c.MissingBinding);
            public int PendingTotal => Cards.Sum(c => c.Pending);
            public int NodeTotal => IntegratedTotal + MissingBindingTotal + PendingTotal;
        }

        public static Result Export(
            AbilityExportResult export,
            ExpectationDocument expectations,
            ManagedScopeDocument scope,
            IEnumerable<ScenarioBindingEntry> bindings)
        {
            var result = new Result();
            if (export == null) return result;

            var bound = new HashSet<string>(
                (bindings ?? Enumerable.Empty<ScenarioBindingEntry>())
                    .Where(b => b != null && !string.IsNullOrWhiteSpace(b.ScenarioId))
                    .Select(b => b.ScenarioId.Trim()),
                StringComparer.Ordinal);

            var scopeByCard = (scope?.Cards ?? new List<ManagedCardEntry>())
                .Where(c => c != null && !string.IsNullOrWhiteSpace(c.CardUid))
                .GroupBy(c => c.CardUid.Trim(), StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            var nodesByCard = export.Nodes
                .Where(n => !string.IsNullOrWhiteSpace(n.CardUid))
                .GroupBy(n => n.CardUid, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

            // 被排除的节点种类：只计数，不评价（它们不是覆盖单元）
            foreach (var g in export.Nodes
                         .Where(n => !CoverageKinds.Contains(n.Kind))
                         .GroupBy(n => n.Kind ?? "", StringComparer.Ordinal))
                result.ExcludedKinds[g.Key] = g.Count();

            var promisesByCard = (expectations?.Expectations ?? new List<CardExpectationRecord>())
                .Where(e => e != null && !string.IsNullOrWhiteSpace(e.CardUid))
                .GroupBy(e => e.CardUid.Trim(), StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

            // 卡集合取"索引里出现的卡"，不只取受管卡：未迁移卡也要有数字，否则复查面无从度量
            foreach (var uid in nodesByCard.Keys.OrderBy(x => x, StringComparer.Ordinal))
            {
                var raw = nodesByCard[uid];
                var indexed = raw.Where(n => !string.IsNullOrWhiteSpace(n.NodePath))
                                 .Select(n => new IndexedNode
                                 {
                                     CardUid = uid,
                                     Path = n.NodePath,
                                     Kind = n.Kind,
                                     AbilityKey = string.IsNullOrWhiteSpace(n.EffectId) ? n.CardRuleKey : n.EffectId,
                                 })
                                 .ToList();
                promisesByCard.TryGetValue(uid, out var promises);
                promises ??= new List<CardExpectationRecord>();

                var card = new CardState
                {
                    CardUid = uid,
                    Package = PackageOf(uid),
                    ScopeStatus = scopeByCard.TryGetValue(uid, out var sc) ? sc.Status : "未登记",
                };

                foreach (var node in indexed.Where(n => CoverageKinds.Contains(n.Kind))
                             .OrderBy(n => n.Path, StringComparer.Ordinal))
                {
                    var cover = RuleManagementValidator.CoveringExpectations(node, indexed, promises);
                    var state = new NodeState
                    {
                        Path = node.Path,
                        Kind = node.Kind,
                        AbilityKey = node.AbilityKey,
                        State = cover.Count == 0 ? Pending : Integrated,
                    };
                    foreach (var e in cover.OrderBy(x => x.ExpectationId, StringComparer.Ordinal))
                    {
                        state.CoveredBy.Add(e.ExpectationId);
                        foreach (var s in (e.RequiredScenarios ?? new List<string>())
                                     .Where(s => !string.IsNullOrWhiteSpace(s) && !bound.Contains(s.Trim()))
                                     .Select(s => s.Trim())
                                     .Distinct(StringComparer.Ordinal)
                                     .OrderBy(s => s, StringComparer.Ordinal))
                            if (!state.UnboundScenarios.Contains(s)) state.UnboundScenarios.Add(s);
                    }
                    if (state.State == Integrated && state.UnboundScenarios.Count > 0)
                        state.State = MissingBinding;

                    switch (state.State)
                    {
                        case Integrated: card.Integrated++; break;
                        case MissingBinding: card.MissingBinding++; break;
                        default: card.Pending++; break;
                    }
                    card.Nodes.Add(state);
                }

                result.Cards.Add(card);
            }

            // 首批 = 受管范围里声明 Managed 的卡（按卡号序数；不扩到全库）
            result.FirstBatch.AddRange((scope?.Cards ?? new List<ManagedCardEntry>())
                .Where(c => c != null && c.IsManaged && !string.IsNullOrWhiteSpace(c.CardUid))
                .Select(c => c.CardUid.Trim())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(x => x, StringComparer.Ordinal));
            return result;
        }

        private static string PackageOf(string uid)
        {
            int i = 0;
            while (i < uid.Length && char.IsLetter(uid[i])) i++;
            return i == 0 ? "?" : uid.Substring(0, i);
        }

        public static string BuildJson(Result r)
        {
            var byPackage = r.Cards
                .GroupBy(c => c.Package, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new
                {
                    package = g.Key,
                    cards = g.Count(),
                    integrated = g.Sum(c => c.Integrated),
                    missingBinding = g.Sum(c => c.MissingBinding),
                    pending = g.Sum(c => c.Pending),
                }).ToList();

            var payload = new
            {
                schemaVersion = 1,
                generatedBy = "python 工具/规则契约.py export（headless 真对象导出，禁止手改）",
                states = new[]
                {
                    new { name = Integrated, meaning = "有承诺且必要场景都已绑定到具体用例（**只表示结构接入**，不表示通过）" },
                    new { name = MissingBinding, meaning = "有承诺但至少一个必要场景还没有 [Scenario] 绑定（在 规则/场景缺口.json 排队）" },
                    new { name = Pending, meaning = "没有任何承诺覆盖该节点（未迁移）" },
                },
                evidenceAxis = new
                {
                    file = "logs/rule-contracts/coverage.json",
                    producedBy = "python 工具/规则契约.py verify-evidence（用真实报告派生）",
                    values = new[] { "Passed", "Failed", "NotRun", "NoBinding", "ExportOnly", "Stale", "Untrusted" },
                    note = ("证据轴与本文件的 state **正交**：state 只说有没有承诺、承诺要求的场景有没有绑定；" +
                            "跑没跑／过没过／是否过期看 coverage.json。禁止把 integrated 当已验收节点数。"),
                },
                nodeKinds = CoverageKinds.OrderBy(x => x, StringComparer.Ordinal).ToList(),
                excludedKinds = r.ExcludedKinds.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => new { kind = kv.Key, count = kv.Value }).ToList(),
                note = ("`action`／`card` 不是覆盖单元：承诺可指向某个动作路径，覆盖判定按节点祖先关系算；" +
                        "排除这件事必须可见，否则节点总数会被误读。"),
                counts = new
                {
                    cards = r.Cards.Count,
                    nodes = r.NodeTotal,
                    integrated = r.IntegratedTotal,
                    missingBinding = r.MissingBindingTotal,
                    pending = r.PendingTotal,
                    byPackage,
                },
                firstBatch = r.FirstBatch,
                cards = r.Cards.Select(c => new
                {
                    cardUid = c.CardUid,
                    package = c.Package,
                    scopeStatus = c.ScopeStatus,
                    counts = new { integrated = c.Integrated, missingBinding = c.MissingBinding, pending = c.Pending },
                    nodes = c.Nodes.Select(n => new
                    {
                        path = n.Path,
                        kind = n.Kind,
                        abilityKey = n.AbilityKey,
                        state = n.State,
                        coveredBy = n.CoveredBy,
                        unboundScenarios = n.UnboundScenarios,
                    }).ToList(),
                }).ToList(),
            };
            return JsonSerializer.Serialize(payload, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                // 不设 Encoder：与其它产物同一理由（避开 System.Text.Encodings.Web 双版本 CS0433）
            }) + "\n";
        }
    }
}
