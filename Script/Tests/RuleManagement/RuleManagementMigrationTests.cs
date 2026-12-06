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
    /// 【S11.3】迁移清单门禁。两条路各管一半：
    ///
    /// <para>① **状态机**（内存构造）：Integrated／MissingBinding／Pending 必须真的由"有没有承诺""场景有没有绑定"
    /// 派生，而不是导出时随手写死。这是防"清单全绿"的唯一办法——只读产物的用例无法区分
    /// 『确实都迁完了』与『导出器把所有节点都标 Integrated』。</para>
    ///
    /// <para>② **产物自洽**（读 `生成/migration.json`）：节点数与真实索引对得上；受管范围声明 Managed 的卡
    /// 不得还有 Pending 节点；缺绑定节点引用的场景必须都在 `规则/场景缺口.json` 里排队。
    /// 这三条任何一条红，都说明"清单是上个月的"或"范围跑在实现前面"。</para>
    ///
    /// <para>③ **不许冒充证据（N04）**：本清单只描述结构接入。产物必须自己声明证据轴在
    /// `logs/rule-contracts/coverage.json`，且节点上不得出现 passed／failed 之类结论字段——
    /// 之前把"承诺＋绑定齐备"叫作 Managed／MissingEvidence，被读成"29 个节点已验收"，是同一处语义越权。</para>
    /// </summary>
    public sealed class RuleManagementMigrationTests : TestRunner
    {
        private static string GenDir => "res://文档/进度与核查/规则契约/生成";

        private static string GenPath(string name) => ProjectSettings.GlobalizePath(GenDir + "/" + name);

        private static JsonDocument LoadOrNull(string name)
        {
            string p = GenPath(name);
            return File.Exists(p) ? JsonDocument.Parse(File.ReadAllText(p)) : null;
        }

        // ───────────────── ① 状态机：三态必须由承诺＋绑定派生 ─────────────────

        /// <summary>
        /// 同一张卡三种情况各一个节点：有承诺无绑定 ⇒ MissingBinding；有承诺且绑定 ⇒ Integrated；
        /// 无承诺 ⇒ Pending。动作节点不是覆盖单元，只进 excludedKinds。
        /// </summary>
        public void TestMigration_三态由承诺与绑定派生()
        {
            var export = new AbilityExportResult
            {
                Nodes =
                {
                    Node("JC900", "Effects/JC900_1_A", "ability", "JC900_1_A"),
                    Node("JC900", "Effects/JC900_2_B", "ability", "JC900_2_B"),
                    Node("JC900", "Effects/JC900_3_C", "ability", "JC900_3_C"),
                    Node("JC900", "Effects/JC900_1_A/Actions/0", "action", "JC900_1_A"),
                },
            };
            var expectations = new ExpectationDocument
            {
                SchemaVersion = 1,
                Expectations =
                {
                    Expect("EXP-JC900-A", "JC900", "JC900_1_A", "Effects/JC900_1_A", "SCN-STUB-A"),
                    Expect("EXP-JC900-B", "JC900", "JC900_2_B", "Effects/JC900_2_B", "SCN-STUB-B"),
                },
            };
            var scope = new ManagedScopeDocument
            {
                SchemaVersion = 1,
                Cards = { new ManagedCardEntry { CardUid = "JC900", Status = "Managed" } },
            };

            // 只有 B 的场景有绑定 ⇒ A 缺证据、B 已迁移、C 未迁移
            var bindings = new List<ScenarioBindingEntry>
            {
                new() { ScenarioId = "SCN-STUB-B", Suite = "StubTests", Method = "TestStub" },
            };
            var r = MigrationExporter.Export(export, expectations, scope, bindings);
            var card = r.Cards.Single();
            Assert.AreEqual(MigrationExporter.MissingBinding,
                card.Nodes.Single(n => n.Path == "Effects/JC900_1_A").State,
                "有承诺但场景未绑定应判 MissingBinding");
            Assert.AreEqual(MigrationExporter.Integrated,
                card.Nodes.Single(n => n.Path == "Effects/JC900_2_B").State,
                "承诺与绑定齐备应判 Integrated（只表示结构接入）");
            Assert.AreEqual(MigrationExporter.Pending,
                card.Nodes.Single(n => n.Path == "Effects/JC900_3_C").State,
                "无承诺应判 Pending");
            Assert.AreEqual(1, r.ExcludedKinds.GetValueOrDefault("action"),
                "动作节点应只进 excludedKinds，不算覆盖单元");

            // 补上 A 的绑定后必须自动变 Managed（状态不得粘住）
            bindings.Add(new ScenarioBindingEntry { ScenarioId = "SCN-STUB-A", Suite = "StubTests", Method = "TestStub" });
            var r2 = MigrationExporter.Export(export, expectations, scope, bindings);
            Assert.AreEqual(MigrationExporter.Integrated,
                r2.Cards.Single().Nodes.Single(n => n.Path == "Effects/JC900_1_A").State,
                "补齐绑定后 MissingBinding 未转 Integrated（状态粘住＝清单永远不前进）");
            Assert.AreEqual(1, r2.Cards.Single().Pending, "Pending 计数应只剩 1");
        }

        // ───────────────── ③ 不许冒充证据（N04）─────────────────

        /// <summary>
        /// 产物必须**自己声明**证据轴在别处，且节点上不得出现通过／失败结论：
        /// 结构清单一旦带结论，就会有人把 integrated 直接读成"已验收"。
        /// </summary>
        public void TestMigration_产物声明证据轴且节点不含通过结论()
        {
            using var mig = LoadOrNull("migration.json");
            Assert.IsNotNull(mig, "缺 生成/migration.json —— 先跑 export");
            var root = mig.RootElement;

            Assert.IsTrue(root.TryGetProperty("evidenceAxis", out var axis),
                "migration.json 没有 evidenceAxis —— 结构与证据两轴没有分开声明");
            string file = axis.GetProperty("file").GetString() ?? "";
            Assert.IsTrue(file.Contains("coverage.json"),
                $"evidenceAxis.file 应指向证据轴产物，实际「{file}」");
            var axisValues = axis.GetProperty("values").EnumerateArray()
                .Select(x => x.GetString() ?? "").ToHashSet(StringComparer.Ordinal);
            foreach (var need in new[] { "Passed", "Failed", "Stale", "Untrusted" })
                Assert.IsTrue(axisValues.Contains(need),
                    $"evidenceAxis.values 缺 {need}（证据轴无法表达该状态）");

            var meanings = root.GetProperty("states").EnumerateArray()
                .ToDictionary(x => x.GetProperty("name").GetString() ?? "",
                              x => x.GetProperty("meaning").GetString() ?? "", StringComparer.Ordinal);
            Assert.IsTrue(meanings.ContainsKey(MigrationExporter.Integrated), "states 缺 Integrated");
            Assert.IsTrue(meanings.ContainsKey(MigrationExporter.MissingBinding), "states 缺 MissingBinding");
            foreach (var kv in meanings)
            {
                Assert.IsFalse(kv.Value.Contains("已验收"),
                    $"{kv.Key} 的含义里出现「已验收」—— 结构状态不得声称验收");
                Assert.IsFalse(kv.Value.Contains("有证据"),
                    $"{kv.Key} 的含义里出现「有证据」—— 结构状态不得声称证据");
            }
            Assert.IsTrue(meanings[MigrationExporter.Integrated].Contains("不表示通过"),
                "Integrated 的含义必须写明「不表示通过」，否则会被读成已验收");

            // 节点级只允许结构字段：证据结论必须留在 coverage.json
            var allowed = new HashSet<string>(
                new[] { "path", "kind", "abilityKey", "state", "coveredBy", "unboundScenarios" },
                StringComparer.Ordinal);
            foreach (var c in root.GetProperty("cards").EnumerateArray())
                foreach (var n in c.GetProperty("nodes").EnumerateArray())
                    foreach (var p in n.EnumerateObject())
                        Assert.IsTrue(allowed.Contains(p.Name),
                            $"节点出现结构清单以外的字段「{p.Name}」—— 证据结论必须留在 coverage.json");
        }

        // ───────────────── ② 产物自洽 ─────────────────

        /// <summary>清单里的卡片数与节点数必须与同批导出的能力索引对得上（口径＝覆盖单元）。</summary>
        public void TestMigration_产物与真实索引节点数一致()
        {
            using var mig = LoadOrNull("migration.json");
            using var idx = LoadOrNull("card-abilities.json");
            Assert.IsNotNull(mig, "缺 生成/migration.json —— 先跑 export");
            Assert.IsNotNull(idx, "缺 生成/card-abilities.json —— 先跑 export");

            var kinds = mig.RootElement.GetProperty("nodeKinds").EnumerateArray()
                .Select(x => x.GetString() ?? "").ToHashSet(StringComparer.Ordinal);
            Assert.IsTrue(kinds.Count > 0, "清单没写 nodeKinds（排除口径不可见）");

            int expectedNodes = idx.RootElement.GetProperty("nodes").EnumerateArray()
                .Count(n => kinds.Contains(n.GetProperty("kind").GetString() ?? ""));
            int expectedCards = idx.RootElement.GetProperty("nodes").EnumerateArray()
                .Select(n => n.GetProperty("cardUid").GetString())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.Ordinal).Count();

            var counts = mig.RootElement.GetProperty("counts");
            Assert.AreEqual(expectedCards, counts.GetProperty("cards").GetInt32(),
                "清单卡数与能力索引不一致（清单过期，需重跑 export）");
            Assert.AreEqual(expectedNodes, counts.GetProperty("nodes").GetInt32(),
                "清单节点数与能力索引不一致（清单过期或排除口径变了）");

            int sumManaged = 0, sumMissing = 0, sumPending = 0, sumNodes = 0;
            foreach (var c in mig.RootElement.GetProperty("cards").EnumerateArray())
            {
                var cc = c.GetProperty("counts");
                int m = cc.GetProperty("integrated").GetInt32();
                int miss = cc.GetProperty("missingBinding").GetInt32();
                int p = cc.GetProperty("pending").GetInt32();
                int nodes = c.GetProperty("nodes").GetArrayLength();
                Assert.AreEqual(nodes, m + miss + p, $"{c.GetProperty("cardUid").GetString()} 的分类计数与节点数不符");
                sumManaged += m; sumMissing += miss; sumPending += p; sumNodes += nodes;
            }
            Assert.AreEqual(sumNodes, counts.GetProperty("nodes").GetInt32(), "各卡节点数之和与总计不符");
            Assert.AreEqual(sumManaged, counts.GetProperty("integrated").GetInt32(), "integrated 汇总不符");
            Assert.AreEqual(sumMissing, counts.GetProperty("missingBinding").GetInt32(), "missingBinding 汇总不符");
            Assert.AreEqual(sumPending, counts.GetProperty("pending").GetInt32(), "pending 汇总不符");
        }

        /// <summary>
        /// 受管范围声明 Managed 的卡，清单里**不许还有 Pending 节点**；缺绑定节点引用的场景必须都在缺口队列里。
        /// 这两条一起把"范围跑在实现前面"和"缺证据没人排队"堵住。
        /// </summary>
        public void TestMigration_受管卡无Pending且缺证据场景都在队列()
        {
            using var mig = LoadOrNull("migration.json");
            Assert.IsNotNull(mig, "缺 生成/migration.json —— 先跑 export");

            var gaps = RuleManagementStore.LoadScenarioGaps(out string gapErr);
            Assert.IsNull(gapErr, "场景缺口读取失败：" + gapErr);
            var queued = (gaps?.Entries ?? new List<ScenarioGapEntry>())
                .Where(x => x != null && !string.IsNullOrWhiteSpace(x.ScenarioId))
                .Select(x => x.ScenarioId.Trim())
                .ToHashSet(StringComparer.Ordinal);

            var pendingOurs = new List<string>();
            var orphan = new List<string>();
            foreach (var c in mig.RootElement.GetProperty("cards").EnumerateArray())
            {
                string uid = c.GetProperty("cardUid").GetString() ?? "";
                if (!string.Equals(c.GetProperty("scopeStatus").GetString(), "Managed", StringComparison.Ordinal))
                    continue;

                foreach (var n in c.GetProperty("nodes").EnumerateArray())
                {
                    string state = n.GetProperty("state").GetString() ?? "";
                    string path = n.GetProperty("path").GetString() ?? "";
                    if (state == MigrationExporter.Pending)
                        pendingOurs.Add(uid + " " + path);
                    if (state != MigrationExporter.MissingBinding) continue;

                    foreach (var s in n.GetProperty("unboundScenarios").EnumerateArray())
                    {
                        string scn = s.GetString() ?? "";
                        if (!queued.Contains(scn)) orphan.Add($"{uid} {path} → {scn}");
                    }
                }
            }

            Assert.AreEqual(0, pendingOurs.Count,
                "受管范围声明 Managed 的卡仍有未迁移节点（范围跑在实现前面）：" +
                string.Join("；", pendingOurs.Take(8)));
            Assert.AreEqual(0, orphan.Count,
                "缺绑定节点引用的场景不在 规则/场景缺口.json 里（没人认领）：" +
                string.Join("；", orphan.Take(8)));
        }

        /// <summary>首批清单必须**恰好**等于受管范围里的 Managed 卡（多写＝假迁移，少写＝范围悄悄缩水）。</summary>
        public void TestMigration_首批与受管范围一致()
        {
            using var mig = LoadOrNull("migration.json");
            Assert.IsNotNull(mig, "缺 生成/migration.json —— 先跑 export");
            var scope = RuleManagementStore.LoadManagedScope(out string err);
            Assert.IsNull(err, "受管范围读取失败：" + err);

            var expected = (scope?.Cards ?? new List<ManagedCardEntry>())
                .Where(c => c != null && c.IsManaged && !string.IsNullOrWhiteSpace(c.CardUid))
                .Select(c => c.CardUid.Trim())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            var actual = mig.RootElement.GetProperty("firstBatch").EnumerateArray()
                .Select(x => x.GetString() ?? "")
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();

            Assert.IsTrue(expected.Count > 0, "受管范围为空（SCAN.EMPTY）");
            Assert.AreEqual(string.Join(",", expected), string.Join(",", actual),
                "迁移清单首批与 规则/受管范围.json 不一致");
        }

        // ───────────────── 辅助 ─────────────────

        private static AbilityNode Node(string card, string path, string kind, string abilityKey) => new()
        {
            NodeId = card + "@" + path,
            CardUid = card,
            NodePath = path,
            Kind = kind,
            EffectId = abilityKey,
        };

        private static CardExpectationRecord Expect(string id, string card, string effect, string path, string scn) => new()
        {
            ExpectationId = id,
            CardUid = card,
            EffectId = effect,
            NodePath = path,
            ContractIds = new List<string> { "TARGET.ELIGIBILITY" },
            SemanticClaims = new List<string> { "stub" },
            SourceRefs = new List<string> { "stub" },
            RequiredScenarios = new List<string> { scn },
            DecisionStatus = "Confirmed",
        };
    }
}
