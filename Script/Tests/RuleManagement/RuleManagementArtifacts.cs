using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Godot;
using Script.Data.Effects.Contracts;

namespace Script.Tests
{
    /// <summary>
    /// 把 <see cref="AbilityExportResult"/> 与人工输入的校验结果写成**可重建、可比较**的生成物。
    ///
    /// <para>三条硬要求：①**不写时间戳／随机数／绝对路径**（否则两次重建永远有 diff，"是否陈旧"无法判断）；
    /// ②排序全部用序数比较；③产物头部写明"禁止手改、由哪条命令重建"。</para>
    /// </summary>
    public static class RuleManagementArtifacts
    {
        public const string GeneratedResDir = "res://文档/进度与核查/规则契约/生成";

        public sealed class ArtifactPaths
        {
            public string Json { get; init; }
            public string Markdown { get; init; }
            public string Csv { get; init; }
            public string Validation { get; init; }
            /// <summary>【S10.2】场景绑定表（[Scenario] 反射导出）。</summary>
            public string ScenarioBindings { get; init; }
            /// <summary>【S10.3】契约图（消费者符号／必要场景／回归套件，反射导出）。</summary>
            public string ContractGraph { get; init; }
            /// <summary>【S11.3】全库迁移清单（每卡每节点 Integrated／MissingBinding／Pending，只描述结构接入）。</summary>
            public string Migration { get; init; }
        }

        public static ArtifactPaths Paths(string resDir = GeneratedResDir) => new()
        {
            Json = resDir + "/card-abilities.json",
            Markdown = resDir + "/card-abilities.md",
            Csv = resDir + "/card-abilities.csv",
            Validation = resDir + "/validation.json",
            ScenarioBindings = resDir + "/scenario-bindings.json",
            ContractGraph = resDir + "/contract-consumers.json",
            Migration = resDir + "/migration.json",
        };

        /// <summary>写全部产物。返回实际写出的绝对路径（供测试断言"真的落盘了"）。</summary>
        public static Dictionary<string, string> WriteAll(
            AbilityExportResult export,
            RulingDocument rulings,
            ExpectationDocument expectations,
            string resDir = GeneratedResDir)
        {
            var written = new Dictionary<string, string>(StringComparer.Ordinal);
            var paths = Paths(resDir);
            EnsureDir(resDir);

            // 【S10.2】场景绑定先导出：校验要读它，所以必须在本轮产物里而不是上一轮残留
            var bindings = ScenarioBindingExporter.Export();
            // 【S10.3】契约图同批导出：`impact` 与架构门禁都读它，不能拿上一轮的残留当依据
            var graph = ContractGraphExporter.Export();

            written["json"] = WriteText(paths.Json, BuildJson(export));
            written["md"] = WriteText(paths.Markdown, BuildMarkdown(export));
            written["csv"] = WriteText(paths.Csv, BuildCsv(export));
            written["scenarioBindings"] = WriteText(paths.ScenarioBindings, ScenarioBindingExporter.BuildJson(bindings));
            written["contractGraph"] = WriteText(paths.ContractGraph, ContractGraphExporter.BuildJson(graph));
            // 【S11.3】迁移清单：与同一批产物一起重建，避免"清单是上个月的数字"当成现状
            var scope = RuleManagementStore.LoadManagedScope(out _);
            written["migration"] = WriteText(paths.Migration,
                MigrationExporter.BuildJson(MigrationExporter.Export(export, expectations, scope, bindings.Bindings)));
            written["validation"] = WriteText(paths.Validation,
                BuildValidationJson(export, rulings, expectations, bindings));
            return written;
        }

        // ───────────────────────── JSON ─────────────────────────

        private sealed class JsonRoot
        {
            public int schemaVersion { get; set; } = 1;
            public string generatedBy { get; set; } = "python 工具/规则契约.py export（headless 真对象导出，禁止手改）";
            public List<string> packages { get; set; }
            public Dictionary<string, int> cardsByPackage { get; set; }
            public int cardsLoaded { get; set; }
            public int cardsWithoutAbility { get; set; }
            public List<string> councilPackages { get; set; }
            public Dictionary<string, int> councilCardsByPackage { get; set; }
            public int councilCardsLoaded { get; set; }
            public int councilCardsWithoutAbility { get; set; }
            public int nodeCount { get; set; }
            public int costMin { get; set; }
            public int costMax { get; set; }
            public List<string> costOver20Queue { get; set; }
            public List<string> unknownCards { get; set; }
            public List<string> alternateFormsSkipped { get; set; }
            public List<JsonFailure> failures { get; set; }
            public List<JsonNode> nodes { get; set; }
            public Dictionary<string, string> registrationOwners { get; set; }
        }

        private sealed class JsonFailure
        {
            public string resourcePath { get; set; }
            public string reason { get; set; }
        }

        private sealed class JsonNode
        {
            public string nodeId { get; set; }
            public string cardUid { get; set; }
            public string kind { get; set; }
            public string source { get; set; }
            public string effectId { get; set; }
            public string cardRuleKey { get; set; }
            public string nodePath { get; set; }
            public string parentNode { get; set; }
            public string timing { get; set; }
            public List<string> verbs { get; set; }
            public List<string> fields { get; set; }
            public List<string> contractIds { get; set; }
            public string fingerprint { get; set; }
            [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
            public string anonymousPredecessorPath { get; set; }
            [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
            public string anonymousPredecessorFingerprint { get; set; }
            public string resourcePath { get; set; }
            public bool registered { get; set; }
            public string note { get; set; }
        }

        public static string BuildJson(AbilityExportResult e)
        {
            var root = new JsonRoot
            {
                packages = e.Packages.ToList(),
                cardsByPackage = new Dictionary<string, int>(e.CardsByPackage, StringComparer.Ordinal),
                cardsLoaded = e.CardsLoaded,
                cardsWithoutAbility = e.CardsWithoutAbility,
                councilPackages = e.CouncilPackages.ToList(),
                councilCardsByPackage = new Dictionary<string, int>(e.CouncilCardsByPackage, StringComparer.Ordinal),
                councilCardsLoaded = e.CouncilCardsLoaded,
                councilCardsWithoutAbility = e.CouncilCardsWithoutAbility,
                nodeCount = e.Nodes.Count,
                registrationOwners = new Dictionary<string, string>(e.RegistrationOwners, StringComparer.Ordinal),
                costMin = e.CostMin,
                costMax = e.CostMax,
                costOver20Queue = e.CostOver20Queue.ToList(),
                unknownCards = e.UnknownCards.ToList(),
                alternateFormsSkipped = e.AlternateFormsSkipped.ToList(),
                failures = e.Failures.Select(f => new JsonFailure { resourcePath = f.ResourcePath, reason = f.Reason }).ToList(),
                nodes = e.Nodes.Select(n => new JsonNode
                {
                    nodeId = n.NodeId,
                    cardUid = n.CardUid,
                    kind = n.Kind,
                    source = n.Source,
                    effectId = n.EffectId,
                    cardRuleKey = n.CardRuleKey,
                    nodePath = n.NodePath,
                    parentNode = n.ParentNode,
                    timing = n.Timing,
                    verbs = n.Verbs.ToList(),
                    fields = n.Fields.ToList(),
                    contractIds = n.ContractIds.ToList(),
                    fingerprint = n.Fingerprint,
                    anonymousPredecessorPath = n.AnonymousPredecessorPath,
                    anonymousPredecessorFingerprint = n.AnonymousPredecessorFingerprint,
                    resourcePath = n.ResourcePath,
                    registered = n.Registered,
                    note = n.Note,
                }).ToList(),
            };
            return System.Text.Json.JsonSerializer.Serialize(root, new System.Text.Json.JsonSerializerOptions
            {
                WriteIndented = true,
                // 不设 Encoder：默认会把中文转义成 \uXXXX。产物是机器读的索引，可读版本在 .md／.csv。
                // 这样也避免 `System.Text.Encodings.Web` 在运行时出现 9.0/10.0 双版本时编译歧义（CS0433）。

            }) + "\n";
        }

        // ───────────────────────── validation.json ─────────────────────────

        public static string BuildValidationJson(
            AbilityExportResult export, RulingDocument rulings, ExpectationDocument expectations,
            ScenarioBindingExporter.Result bindings = null)
        {
            var rulingViolations = RuleManagementValidator.ValidateRulings(rulings);
            var expIndex = new RealAbilityIndex(export);
            var expViolations = RuleManagementValidator.ValidateExpectations(expectations, expIndex);

            // 【F04】覆盖范围来自 `规则/受管范围.json`（独立于"实际填了哪些承诺"）。
            // 以前从承诺反推范围 ⇒ 删光某卡承诺，待覆盖范围一起缩小，等于自己给自己豁免。
            var scopeDoc = RuleManagementStore.LoadManagedScope(out string scopeError);
            var scopeViolations = RuleManagementValidator.ValidateManagedScope(scopeDoc, expIndex);
            if (scopeDoc == null && !string.IsNullOrWhiteSpace(scopeError))
                scopeViolations.Add(new RuleViolation
                {
                    RecordId = null, Field = "document", Location = "规则/受管范围.json", Message = scopeError,
                });
            var coverageViolations = RuleManagementValidator.ValidateCoverage(expectations, expIndex, scopeDoc);

            // 【S10.2】场景绑定：契约级必须绑定；受管卡未绑定要么已入缺口队列、要么判违规。
            // 这一层是"同套件任意一条通过就算过"的终结者——证据只认**声明了该场景的那条用例**。
            bindings ??= ScenarioBindingExporter.Export();
            var gapDoc = RuleManagementStore.LoadScenarioGaps(out string gapError);
            var scenarioViolations = RuleManagementValidator.ValidateScenarioBindings(
                expectations, EffectContractRegistry.All, scopeDoc, bindings.Bindings,
                gapDoc ?? new ScenarioGapDocument { SchemaVersion = 1, Entries = new List<ScenarioGapEntry>() },
                out List<string> scenarioQueue);
            if (gapDoc == null && !string.IsNullOrWhiteSpace(gapError))
                scenarioViolations.Add(new RuleViolation
                {
                    RecordId = null, Field = "document",
                    Location = "规则/场景缺口.json", Message = gapError,
                });

            var managedCards = (scopeDoc?.Cards ?? new List<ManagedCardEntry>())
                .Where(c => c != null && c.IsManaged && !string.IsNullOrWhiteSpace(c.CardUid))
                .Select(c => c.CardUid.Trim()).Distinct(StringComparer.Ordinal)
                .OrderBy(c => c, StringComparer.Ordinal).ToList();
            var pendingCards = (scopeDoc?.Cards ?? new List<ManagedCardEntry>())
                .Where(c => c != null && !c.IsManaged && !string.IsNullOrWhiteSpace(c.CardUid))
                .Select(c => c.CardUid.Trim()).Distinct(StringComparer.Ordinal)
                .OrderBy(c => c, StringComparer.Ordinal).ToList();
            var inScope = new HashSet<string>(managedCards.Concat(pendingCards), StringComparer.Ordinal);
            // 卡片有能力但完全不在范围内：不判违规（迁移是分批的），但必须可见
            var outsideScope = export.Nodes.Where(n => n.Kind == "ability" || n.Kind == "cardRule")
                .Select(n => n.CardUid).Distinct(StringComparer.Ordinal)
                .Where(c => !string.IsNullOrWhiteSpace(c) && !inScope.Contains(c))
                .OrderBy(c => c, StringComparer.Ordinal).ToList();
            int coverageUnits = managedCards.Sum(c => expIndex.NodesOf(c)
                .Count(n => n.Kind is "ability" or "mode" or "cardRule"));

            var payload = new
            {
                schemaVersion = 1,
                generatedBy = "python 工具/规则契约.py export（校验结果由 C# 唯一实现写入，Python 不重写语义）",
                counts = new
                {
                    rulings = rulings?.Rulings?.Count ?? 0,
                    expectations = expectations?.Expectations?.Count ?? 0,
                    abilityNodes = export.Nodes.Count,
                    cardsLoaded = export.CardsLoaded,
                    exportFailures = export.Failures.Count,
                    managedScopeCards = managedCards.Count,
                    pendingScopeCards = pendingCards.Count,
                    cardsOutsideScope = outsideScope.Count,
                    coverageScopeCards = managedCards.Count,
                    coverageUnits = coverageUnits,
                    scenarioBindings = bindings.DeclaredCount,
                    distinctScenarios = bindings.DistinctScenarios,
                    sharedScenarios = bindings.SharedScenarios.Count,
                    unboundReferencedScenarios = bindings.UnboundReferenced.Count,
                    scenarioQueue = scenarioQueue.Count,
                },
                rulingViolations = rulingViolations.Select(ToJsonViolation).ToList(),
                expectationViolations = expViolations.Select(ToJsonViolation).ToList(),
                coverageViolations = coverageViolations.Select(ToJsonViolation).ToList(),
                admissionUnits = export.Nodes
                    .Where(n => n.Kind == "ability" || n.Kind == "mode" || n.Kind == "cardRule")
                    .OrderBy(n => n.NodeId, StringComparer.Ordinal)
                    .Select(n => RuleManagementValidator.EvaluateAdmission(
                        expIndex.NodesOf(n.CardUid).First(x => x.Path == n.NodePath),
                        expIndex.NodesOf(n.CardUid), expectations, scopeDoc, bindings.Bindings))
                    .ToList(),
                admissionChoices = AdmissionChoiceExporter.Export(export),
                admissionSuiteMethods = TestsRunner.BuildRunners()
                    .OrderBy(r => r.GetType().Name, StringComparer.Ordinal)
                    .ToDictionary(r => r.GetType().Name,
                        r => r.GetType().GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                            .Where(m => m.Name.StartsWith("Test", StringComparison.Ordinal) && m.GetParameters().Length == 0 && m.ReturnType == typeof(void))
                            .Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToList()),
                managedScopeViolations = scopeViolations.Select(ToJsonViolation).ToList(),
                scenarioViolations = scenarioViolations.Select(ToJsonViolation).ToList(),
                scenarioQueue = scenarioQueue.Select(q => q).ToList(),
                unboundReferencedScenarios = bindings.UnboundReferenced.ToList(),
                sharedScenarios = bindings.SharedScenarios.ToList(),
                exportFailures = export.Failures.Select(f => new { resourcePath = f.ResourcePath, reason = f.Reason }).ToList(),
                costOver20Queue = export.CostOver20Queue.ToList(),
                unknownCards = export.UnknownCards.ToList(),
                cardsOutsideScope = outsideScope,
            };
            return System.Text.Json.JsonSerializer.Serialize(payload, new System.Text.Json.JsonSerializerOptions
            {
                WriteIndented = true,
                // 不设 Encoder：默认会把中文转义成 \uXXXX。产物是机器读的索引，可读版本在 .md／.csv。
                // 这样也避免 `System.Text.Encodings.Web` 在运行时出现 9.0/10.0 双版本时编译歧义（CS0433）。

            }) + "\n";
        }

        private static object ToJsonViolation(RuleViolation v) => new
        {
            recordId = v.RecordId,
            field = v.Field,
            location = v.Location,
            message = v.Message,
        };

        // ───────────────────────── Markdown ─────────────────────────

        public static string BuildMarkdown(AbilityExportResult e)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# 卡片能力索引（生成物，禁止手改）");
            sb.AppendLine();
            sb.AppendLine("> 由 `python 工具/规则契约.py export --run-id <id>` 从**注册后的真实对象**导出；");
            sb.AppendLine("> 卡名与卡文以 `.tres` 为唯一事实源，本文件只记结构事实（路径／字段／动词／契约／指纹）。");
            sb.AppendLine();
            sb.AppendLine($"- 玩家卡包：{string.Join("、", e.Packages)}（{e.CardsLoaded} 张；无能力 {e.CardsWithoutAbility} 张）");
            sb.AppendLine($"- 秘社卡包：{string.Join("、", e.CouncilPackages)}" +
                          $"（{e.CouncilCardsLoaded} 张；无能力 {e.CouncilCardsWithoutAbility} 张）");
            sb.AppendLine($"- 能力节点：{e.Nodes.Count} 个（ability {e.Nodes.Count(n => n.Kind == "ability")}／" +
                          $"mode {e.Nodes.Count(n => n.Kind == "mode")}／" +
                          $"action {e.Nodes.Count(n => n.Kind == "action")}／" +
                          $"cardRule {e.Nodes.Count(n => n.Kind == "cardRule")}／" +
                          $"card {e.Nodes.Count(n => n.Kind == "card")}；" +
                          $"玩家卡 {e.Nodes.Count(n => n.Source == "player")}／" +
                          $"秘社 {e.Nodes.Count(n => n.Source == "council")}）");
            sb.AppendLine($"- 印刷费用范围：{e.CostMin}–{e.CostMax}");
            sb.AppendLine($"- 导出失败：{e.Failures.Count}");
            sb.AppendLine();

            sb.AppendLine("## 包统计");
            sb.AppendLine();
            sb.AppendLine("| 包 | 资源数 | 能力节点 | 模式 | 动作 | 卡级规则 |");
            sb.AppendLine("|---|---|---|---|---|---|");
            foreach (var pkg in e.Packages)
            {
                var nodes = e.Nodes.Where(n => n.CardUid.StartsWith(pkg, StringComparison.Ordinal)).ToList();
                sb.AppendLine($"| {pkg} | {e.CardsByPackage.GetValueOrDefault(pkg)} | " +
                              $"{nodes.Count(n => n.Kind == "ability")} | {nodes.Count(n => n.Kind == "mode")} | " +
                              $"{nodes.Count(n => n.Kind == "action")} | {nodes.Count(n => n.Kind == "cardRule")} |");
            }
            sb.AppendLine();

            sb.AppendLine("## 契约覆盖（按适用特征推导，不代表已接线）");
            sb.AppendLine();
            sb.AppendLine("| 契约 | 命中能力节点 | 已接线消费者 | 实现状态 |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var c in EffectContractRegistry.All)
            {
                int hits = e.Nodes.Count(n => n.ContractIds.Contains(c.ContractId, StringComparer.Ordinal));
                int wired = c.Consumers.Count(x => x.Wired);
                sb.AppendLine($"| `{c.ContractId}` | {hits} | {wired}/{c.Consumers.Count} | {c.Implementation} |");
            }
            sb.AppendLine();

            if (e.CostOver20Queue.Count > 0)
            {
                sb.AppendLine("## ⚠ 印刷费用 > 20 的真实资源（U02：JC083 门槛待更新）");
                sb.AppendLine();
                foreach (var q in e.CostOver20Queue) sb.AppendLine("- " + q);
                sb.AppendLine();
            }

            if (e.AlternateFormsSkipped.Count > 0)
            {
                sb.AppendLine("## 转变面资源（同号另一面，不作独立卡）");
                sb.AppendLine();
                sb.AppendLine("改面走 `CardTemplateLookup.ResolveAlternateForm`，不经卡索引；这些文件**不**计入卡数与能力节点。");
                sb.AppendLine();
                foreach (var a in e.AlternateFormsSkipped) sb.AppendLine("- `" + a + "`");
                sb.AppendLine();
            }

            if (e.UnknownCards.Count > 0)
            {
                sb.AppendLine("## 未识别结构（无效果脚本且无卡级规则）");
                sb.AppendLine();
                sb.AppendLine("这些卡不是「能力为零」，而是「导出器不认识它的承载方式」，必须人工核对：");
                sb.AppendLine();
                foreach (var u in e.UnknownCards) sb.AppendLine("- " + u);
                sb.AppendLine();
            }

            if (e.Failures.Count > 0)
            {
                sb.AppendLine("## 导出失败（必须修复，不允许静默跳过）");
                sb.AppendLine();
                foreach (var f in e.Failures) sb.AppendLine($"- `{f.ResourcePath}`：{f.Reason}");
                sb.AppendLine();
            }

            return sb.ToString();
        }

        // ───────────────────────── CSV ─────────────────────────

        public static string BuildCsv(AbilityExportResult e)
        {
            var sb = new StringBuilder();
            sb.AppendLine("nodeId,cardUid,kind,source,effectId,cardRuleKey,nodePath,parentNode,timing,verbs,fields,contractIds,fingerprint,registered");
            foreach (var n in e.Nodes)
            {
                sb.AppendLine(string.Join(",",
                    Csv(n.NodeId), Csv(n.CardUid), Csv(n.Kind), Csv(n.Source), Csv(n.EffectId), Csv(n.CardRuleKey),
                    Csv(n.NodePath), Csv(n.ParentNode), Csv(n.Timing),
                    Csv(string.Join(";", n.Verbs)), Csv(string.Join(";", n.Fields)),
                    Csv(string.Join(";", n.ContractIds)), Csv(n.Fingerprint),
                    n.Registered ? "1" : "0"));
            }
            return sb.ToString();
        }

        private static string Csv(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            bool needQuote = s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0;
            if (!needQuote) return s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        // ───────────────────────── 落盘 ─────────────────────────

        private static void EnsureDir(string resDir)
        {
            string abs = ProjectSettings.GlobalizePath(resDir);
            if (!System.IO.Directory.Exists(abs)) System.IO.Directory.CreateDirectory(abs);
        }

        private static string WriteText(string resPath, string text)
        {
            string abs = ProjectSettings.GlobalizePath(resPath);
            string dir = System.IO.Path.GetDirectoryName(abs);
            if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);

            // 同目录写完再替换，避免截断仍被其它进程读取或映射的生成物。
            string temporary = $"{abs}.{Guid.NewGuid():N}.tmp";
            try
            {
                System.IO.File.WriteAllText(temporary, text.Replace("\r\n", "\n"), new UTF8Encoding(false));
                const int maxRetries = 4;
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        System.IO.File.Move(temporary, abs, overwrite: true);
                        return abs;
                    }
                    catch (System.IO.IOException ex) when (attempt < maxRetries && IsWindowsFileBusy(ex))
                    {
                        System.Threading.Thread.Sleep(25 * (attempt + 1));
                    }
                }
            }
            catch
            {
                try { System.IO.File.Delete(temporary); }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
                {
                    GD.PushWarning($"规则导出临时文件清理失败：{ex.Message}");
                }
                throw;
            }
        }

        private static bool IsWindowsFileBusy(System.IO.IOException ex)
            => OperatingSystem.IsWindows() && ex.HResult is
                unchecked((int)0x80070020) or  // ERROR_SHARING_VIOLATION
                unchecked((int)0x80070021) or  // ERROR_LOCK_VIOLATION
                unchecked((int)0x800704C8);    // ERROR_USER_MAPPED_FILE

        /// <summary>
        /// 真索引：能力全集来自注册后对象。S01 的 `StubIndex` 只用于校验器单测，
        /// **生产路径（check／覆盖检查）只能用这个**。
        /// </summary>
        public sealed class RealAbilityIndex : ICardAbilityIndex
        {
            private readonly Dictionary<string, List<string>> _map = new(StringComparer.Ordinal);
            private readonly Dictionary<string, List<IndexedNode>> _nodes = new(StringComparer.Ordinal);
            private readonly List<string> _scoped = new();

            public RealAbilityIndex(AbilityExportResult export, IReadOnlyList<string> scopedCards = null)
            {
                foreach (var g in export.Nodes.Where(n => n.Kind == "ability" || n.Kind == "mode" || n.Kind == "cardRule")
                                              .GroupBy(n => n.CardUid, StringComparer.Ordinal))
                {
                    var keys = g.Select(n => string.IsNullOrWhiteSpace(n.EffectId) ? n.CardRuleKey : n.EffectId)
                                .Where(k => !string.IsNullOrWhiteSpace(k))
                                .Distinct(StringComparer.Ordinal)
                                .OrderBy(k => k, StringComparer.Ordinal)
                                .ToList();
                    _map[g.Key] = keys;
                }
                // 节点路径：**全种类**（能力／模式／动作／卡级规则）。覆盖检查按节点核对，
                // 只留 ability/cardRule 会把"同一能力两个模式"合并成一个单位（F04）。
                foreach (var g in export.Nodes.Where(n => !string.IsNullOrWhiteSpace(n.NodePath))
                                              .GroupBy(n => n.CardUid, StringComparer.Ordinal))
                {
                    string uid = g.Key;
                    _nodes[uid] = g.Select(n => new IndexedNode
                                  {
                                      CardUid = uid,
                                      Path = n.NodePath,
                                      Kind = n.Kind,
                                      AbilityKey = string.IsNullOrWhiteSpace(n.EffectId) ? n.CardRuleKey : n.EffectId,
                                      ParentPath = StripCardPrefix(n.ParentNode, uid),
                                  })
                                  .OrderBy(x => x.Path, StringComparer.Ordinal)
                                  .ToList();
                }
                // 加载到但没有能力的卡也要能被"存在性"查到（它们应进 Unknown 清单，而不是被当成不存在）
                foreach (var line in export.UnknownCards)
                {
                    int p = line.IndexOf('（');
                    string uid = p > 0 ? line.Substring(0, p) : line;
                    if (!_map.ContainsKey(uid)) _map[uid] = new List<string>();
                }
                if (scopedCards != null) _scoped.AddRange(scopedCards.Where(x => !string.IsNullOrWhiteSpace(x)));
            }

            private static string StripCardPrefix(string parentNodeId, string uid)
            {
                if (string.IsNullOrWhiteSpace(parentNodeId)) return null;
                string prefix = uid + "@";
                return parentNodeId.StartsWith(prefix, StringComparison.Ordinal)
                    ? parentNodeId.Substring(prefix.Length)
                    : parentNodeId;
            }

            public bool CardExists(string cardUid) => _map.ContainsKey(cardUid ?? "");
            public IReadOnlyList<string> AbilityKeysOf(string cardUid)
                => _map.TryGetValue(cardUid ?? "", out var l) ? l : (IReadOnlyList<string>)Array.Empty<string>();
            public IReadOnlyList<IndexedNode> NodesOf(string cardUid)
                => _nodes.TryGetValue(cardUid ?? "", out var l) ? l : (IReadOnlyList<IndexedNode>)Array.Empty<IndexedNode>();
            public IReadOnlyList<string> ScopedCards => _scoped;
        }
    }
}
