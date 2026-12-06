using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Data.Effects.Contracts;

namespace Script.Tests
{
    /// <summary>
    /// 【S11.2】架构级反例套件：把"已迁移边界"当成**可以被绕过**的东西来验。
    ///
    /// <para>四条反例（执行包 S11 原文）：① 已迁移消费者绕过公共判定 ⇒ 红；② 新增真实能力漏契约／
    /// 漏必要场景 ⇒ 红；③ 子能力被父节点任一通过掩盖 ⇒ 红；④ 空扫描／失效符号／缺消费者 ⇒ 显式报错。</para>
    ///
    /// <para>**扫描范围**：真实部分只覆盖"已迁移边界"（`规则/受管范围.json` 的 Managed 卡 ＋
    /// `EffectContractRegistry` 的 10 条契约），不把全库 667 张卡一次性判成"必须已迁移"——
    /// 那会逼人为了让套件变绿而假填承诺。其余包只在 S11.3 的迁移清单里排队计数。</para>
    ///
    /// <para>**每条反例都成对**：真数据必须干净（否则门禁没意义）＋ 构造坏数据必须报（否则门禁是摆设）。</para>
    /// </summary>
    public sealed class RuleManagementArchitectureTests : TestRunner
    {
        public void TestAdmission_漏范围与承诺必须阻断()
        {
            var unit = new IndexedNode { CardUid = "LC999", Path = "Effects/A", Kind = "ability", AbilityKey = "A" };
            var result = RuleManagementValidator.EvaluateAdmission(unit, new[] { unit },
                new ExpectationDocument(), new ManagedScopeDocument(), Array.Empty<ScenarioBindingEntry>());
            Assert.IsTrue(result.Errors.Any(x => x.Contains("ScopeMissing")), "未登记范围必须阻断");
            Assert.IsTrue(result.Errors.Any(x => x.Contains("PromiseMissing")), "未登记承诺必须阻断");
        }

        public void TestAdmission_秘社卡可以进入整卡受管范围()
        {
            var index = new RuleManagementArtifacts.RealAbilityIndex(Export());
            var scope = new ManagedScopeDocument { SchemaVersion = 1,
                Cards = { new() { CardUid = "MSJC001", Status = "Managed" } } };
            var violations = RuleManagementValidator.ValidateManagedScope(scope, index);
            Assert.AreEqual(0, violations.Count, string.Join(";", violations));
        }

        public void TestAdmission_已登记但未裁定或未绑定不能通过()
        {
            var unit = new IndexedNode { CardUid = "LC999", Path = "Effects/A", Kind = "ability", AbilityKey = "A" };
            var scope = new ManagedScopeDocument { Nodes = { new() { CardUid = "LC999", NodePath = "Effects/A" } } };
            var exp = new ExpectationDocument { Expectations = { new() {
                ExpectationId = "EXP-LC999-A", CardUid = "LC999", EffectId = "A", NodePath = "Effects/A",
                DecisionStatus = "NeedsRuling", ContractIds = { EffectContractRegistry.TargetEligibility },
                RequiredScenarios = { "SCN-ADMISSION-MISSING" } } } };
            var result = RuleManagementValidator.EvaluateAdmission(unit, new[] { unit }, exp, scope,
                Array.Empty<ScenarioBindingEntry>());
            Assert.IsTrue(result.Errors.Any(x => x.Contains("NeedsRuling")), "待裁定不能通过");
            Assert.IsTrue(result.Errors.Any(x => x.Contains("BindingMissing")), "有场景 ID 无用例不能通过");
        }

        public void TestAdmission_节点接入不要求历史兄弟能力且动作不是范围单元()
        {
            var a = new IndexedNode { CardUid = "LC999", Path = "Effects/A", Kind = "ability", AbilityKey = "A" };
            var b = new IndexedNode { CardUid = "LC999", Path = "Effects/B", Kind = "ability", AbilityKey = "B" };
            var exp = new ExpectationDocument { Expectations = { new() {
                ExpectationId = "EXP-LC999-A", CardUid = "LC999", EffectId = "A", NodePath = "Effects/A",
                DecisionStatus = "Confirmed", ContractIds = { EffectContractRegistry.TargetEligibility },
                RequiredScenarios = { "SCN-ADMISSION-A" } } } };
            var scope = new ManagedScopeDocument { Nodes = { new() { CardUid = "LC999", NodePath = "Effects/A" } } };
            var bound = new[] { new ScenarioBindingEntry { ScenarioId = "SCN-ADMISSION-A", Suite = "Fixture", Method = "TestA" } };
            var result = RuleManagementValidator.EvaluateAdmission(a, new[] { a, b }, exp, scope, bound);
            Assert.AreEqual(0, result.Errors.Count, string.Join(";", result.Errors));
            Assert.IsTrue(result.RequiredScenarios.Contains("SCN-ADMISSION-A"), "必须导出本次所需场景");
        }

        private static AbilityExportResult _export;

        private static AbilityExportResult Export() => _export ??= AbilityNodeExporter.ExportAll();

        private static SourceTypeIndex SourceIndex()
            => SourceTypeIndex.LoadScriptTree(ProjectSettings.GlobalizePath("res://").TrimEnd('/', '\\'));

        private static ExpectationDocument RealExpectations()
        {
            var doc = RuleManagementStore.LoadExpectations(out string err);
            Assert.IsNull(err, "承诺文件读取失败：" + err);
            Assert.IsNotNull(doc, "承诺文件为 null");
            return doc;
        }

        private static ManagedScopeDocument RealScope()
        {
            var doc = RuleManagementStore.LoadManagedScope(out string err);
            Assert.IsNull(err, "受管范围读取失败：" + err);
            Assert.IsNotNull(doc, "受管范围为 null");
            return doc;
        }

        // ───────────────────── ① 已迁移消费者绕过公共判定 ─────────────────────

        /// <summary>
        /// 真数据必须干净：10 条契约的每条 Wired 消费者都要能在源码里找到入口。
        /// 这条红了通常意味着：有人把 `Wired` 打开却没改代码，或把入口方法改名了没同步。
        /// </summary>
        public void TestArch_真实契约消费者都能落到公共入口()
        {
            var idx = SourceIndex();
            Assert.IsTrue(idx.Files.Count > 0, "源码索引为空——扫不到 Script/**.cs，架构判定无从成立");

            var v = ArchitectureRules.ValidateArchitecture(EffectContractRegistry.All, idx);
            Assert.AreEqual(0, v.Count, "真实契约存在架构违规：" + Dump(v));
        }

        /// <summary>
        /// 构造：消费者标记已接线，但它的文件里既没有入口也没有上游消费者 ⇒ 必须报"疑似仍走自己的分支"。
        /// 这是 ① 的反例——没有它，"真实数据干净"可能只是因为判据根本没生效。
        ///
        /// 【SYS-07·2026-11-24】除文案外还必须断言违规**点名所属契约**（`RecordId`＝契约 id）：
        /// 「绕过共享入口」要能被消费方直接追到"该看哪条系统契约、跑哪批共享场景"，
        /// 只报一句"某处绕过了"等于让人自己猜。
        /// </summary>
        public void TestArch_已接线消费者找不到入口被拒绝()
        {
            var src = StubSources.Build(
                ("A/Foo.cs", "public static class Foo { public static void Entry() { } }"),
                ("B/Lonely.cs", "public static class Lonely { public static void OwnWay() { } }"));

            var c = Contract("X.TEST");
            c.SharedEntrySymbols.Add("Foo.Entry");
            c.Consumers.Add(new ContractConsumerBinding(ContractStage.Resolution, "Lonely.OwnWay", true, "谎称已接线"));

            var v = ArchitectureRules.ValidateArchitecture(new[] { c }, src);
            Assert.IsTrue(v.Any(x => x.Message.Contains("疑似仍走自己的分支")),
                "标记 Wired 但源码里没有入口，未被识别为绕过：" + Dump(v));
            Assert.IsTrue(v.Any(x => x.RecordId == "X.TEST" && x.Message.Contains("疑似仍走自己的分支")),
                "违规必须点名所属契约（否则消费方无法追到共享证据）：" + Dump(v));
        }

        /// <summary>薄适配层（只转调上游消费者）不得误报：可达性要不传递就说不过去。</summary>
        public void TestArch_薄适配层经上游消费者可达()
        {
            var src = StubSources.Build(
                ("A/Foo.cs", "public static class Foo { public static void Entry() { } }"),
                ("B/Mid.cs", "public static class Mid { public static void Bridge() { Foo.Entry(); } }"),
                ("C/Leaf.cs", "public static class Leaf { public static void Adapter() { Mid.Bridge(); } }"));

            var c = Contract("X.TEST");
            c.SharedEntrySymbols.Add("Foo.Entry");
            c.Consumers.Add(new ContractConsumerBinding(ContractStage.Selection, "Mid.Bridge", true, "接入"));
            c.Consumers.Add(new ContractConsumerBinding(ContractStage.Resolution, "Leaf.Adapter", true, "薄适配"));

            var v = ArchitectureRules.ValidateArchitecture(new[] { c }, src);
            Assert.AreEqual(0, v.Count, "薄适配层被误报：" + Dump(v));
        }

        /// <summary>入口方法被改名（类型还在、标识符消失）必须报失效符号，不能因为类型解析成功就放行。</summary>
        public void TestArch_入口符号失效被拒绝()
        {
            var src = StubSources.Build(
                ("A/Foo.cs", "public static class Foo { public static void Renamed() { } }"));

            var c = Contract("X.TEST");
            c.SharedEntrySymbols.Add("Foo.Entry");
            c.Consumers.Add(new ContractConsumerBinding(ContractStage.Resolution, "Foo.Renamed", true, "接入"));

            var v = ArchitectureRules.ValidateArchitecture(new[] { c }, src);
            Assert.IsTrue(v.Any(x => x.Message.Contains("找不到标识符")),
                "入口改名后未被识别为失效符号：" + Dump(v));
        }

        // ───────────────────── ② 新增真实能力漏契约／漏场景 ─────────────────────

        /// <summary>
        /// 真实覆盖门禁：受管范围的**每个真实节点**都必须有承诺。
        /// 这是 S11.2 里唯一一条"全真"判据：索引来自注册后对象，范围来自 `受管范围.json`。
        /// </summary>
        public void TestArch_受管范围每节点都有承诺()
        {
            var exps = RealExpectations();
            var scope = RealScope();
            var idx = new RuleManagementArtifacts.RealAbilityIndex(Export());

            var v = RuleManagementValidator.ValidateCoverage(exps, idx, scope);
            Assert.AreEqual(0, v.Count, "受管范围存在未登记承诺的节点：" + Dump(v));
        }

        /// <summary>
        /// 构造：给受管卡"新增"一个真实节点，而承诺没跟上 ⇒ 必须报（② 的反例）。
        /// 用真实节点路径 + 叠加一个伪造能力，模拟"这批改了卡但没写承诺"。
        /// </summary>
        public void TestArch_新增真实能力未登记承诺被拒绝()
        {
            var exps = RealExpectations();
            var scope = new ManagedScopeDocument
            {
                SchemaVersion = 1,
                Cards = { new ManagedCardEntry { CardUid = "JC039", Status = "Managed" } },
            };
            var real = new RuleManagementArtifacts.RealAbilityIndex(Export());
            var onlyJc039 = new ExpectationDocument
            {
                SchemaVersion = 1,
                Expectations = exps.Expectations.Where(e => e.CardUid == "JC039").ToList(),
            };
            Assert.IsTrue(onlyJc039.Expectations.Count > 0, "前置：应有 JC039 的承诺");

            // 先确认真节点已经覆盖（否则下面的红无法归因到伪造节点）
            var clean = RuleManagementValidator.ValidateCoverage(onlyJc039, real, scope);
            Assert.AreEqual(0, clean.Count, "JC039 真实节点本应已覆盖：" + Dump(clean));

            var overlay = new OverlayIndex(real,
                new IndexedNode
                {
                    CardUid = "JC039", Path = "Effects/JC039_9_NewAbility", Kind = "ability",
                    AbilityKey = "JC039_9_NewAbility",
                });
            var v = RuleManagementValidator.ValidateCoverage(onlyJc039, overlay, scope);
            Assert.IsTrue(v.Any(x => x.Message.Contains("JC039_9_NewAbility")),
                "新增能力未被识别为漏承诺：" + Dump(v));
        }

        // ───────────────────── ③ 子能力被父节点／兄弟节点掩盖 ─────────────────────

        /// <summary>
        /// 兄弟模式的承诺**不得**覆盖另一个模式（"同一能力的其它模式已登记不代表这个模式验过"）。
        /// 同时钉住既有口径：能力节点自身的承诺覆盖整条能力（这是刻意规则，不是遗漏）。
        /// </summary>
        public void TestArch_兄弟模式承诺不覆盖另一个模式()
        {
            var nodes = new List<IndexedNode>
            {
                new() { CardUid = "JC999", Path = "Effects/JC999_1_X", Kind = "ability", AbilityKey = "JC999_1_X" },
                new() { CardUid = "JC999", Path = "Effects/JC999_1_X/Modes/0", Kind = "mode", AbilityKey = "JC999_1_X" },
                new() { CardUid = "JC999", Path = "Effects/JC999_1_X/Modes/1", Kind = "mode", AbilityKey = "JC999_1_X" },
            };
            var idx = new StubAbilityIndex("JC999", nodes);
            var scope = new ManagedScopeDocument
            {
                SchemaVersion = 1,
                Cards = { new ManagedCardEntry { CardUid = "JC999", Status = "Managed" } },
            };

            var doc = new ExpectationDocument
            {
                SchemaVersion = 1,
                Expectations =
                {
                    Expect("EXP-JC999-1", "JC999", "JC999_1_X", "Effects/JC999_1_X/Modes/0"),
                },
            };
            var v = RuleManagementValidator.ValidateCoverage(doc, idx, scope);
            Assert.AreEqual(1, v.Count, "应只报未被覆盖的模式 1：" + Dump(v));
            Assert.IsTrue(v[0].Message.Contains("Modes/1"), "报错应指向 Modes/1：" + Dump(v));

            // 能力级承诺覆盖整条能力（含两个模式）——既有口径，不得为了"严格"改成必须逐模式
            doc.Expectations.Add(Expect("EXP-JC999-ALL", "JC999", "JC999_1_X", "Effects/JC999_1_X"));
            var ok = RuleManagementValidator.ValidateCoverage(doc, idx, scope);
            Assert.AreEqual(0, ok.Count, "能力级承诺应覆盖整条能力：" + Dump(ok));
        }

        // ───────────────────── ④ 空扫描／失效符号／缺消费者 ─────────────────────

        /// <summary>扫不到源码时必须报 `SCAN.EMPTY`，不能"找不到 ⇒ 没有违规 ⇒ 通过"。</summary>
        public void TestArch_空源码索引被拒绝()
        {
            var empty = SourceTypeIndex.LoadScriptTree(System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "uwpro_no_such_dir_" + Guid.NewGuid().ToString("N")));
            Assert.AreEqual(0, empty.Files.Count, "前置：临时目录不应有源码");

            var v = ArchitectureRules.ValidateArchitecture(EffectContractRegistry.All, empty);
            Assert.IsTrue(v.Any(x => x.Message.Contains("SCAN.EMPTY")),
                "空源码索引未被识别为空扫描：" + Dump(v));
        }

        /// <summary>契约一条消费者都没有 ⇒ 报违规（"没人用的契约"与"忘了接"外观相同，必须显式说明）。</summary>
        public void TestArch_无消费者契约被拒绝()
        {
            var src = StubSources.Build(("A/Foo.cs", "public static class Foo { public static void Entry() { } }"));
            var c = Contract("X.EMPTY");
            c.SharedEntrySymbols.Add("Foo.Entry");

            var v = ArchitectureRules.ValidateArchitecture(new[] { c }, src);
            Assert.IsTrue(v.Any(x => x.Message.Contains("没有任何消费者")), "空消费者契约未被拒绝：" + Dump(v));
        }

        /// <summary>消费者符号指向不存在的类型（改名/删除后残留登记）必须报，而不是被静默跳过。</summary>
        public void TestArch_消费者符号失效被拒绝()
        {
            var src = StubSources.Build(("A/Foo.cs", "public static class Foo { public static void Entry() { } }"));
            var c = Contract("X.TEST");
            c.SharedEntrySymbols.Add("Foo.Entry");
            c.Consumers.Add(new ContractConsumerBinding(ContractStage.Resolution, "Ghost.Missing", true, "登记残留"));

            var v = ArchitectureRules.ValidateArchitecture(new[] { c }, src);
            Assert.IsTrue(v.Any(x => x.Message.Contains("无法定位到源文件")), "失效消费者未被拒绝：" + Dump(v));
        }

        // ───────────────────────── 辅助 ─────────────────────────

        private static EffectContractDescriptor Contract(string id) => new()
        {
            ContractId = id,
            SemanticsSource = "stub",
            ApplicableSelector = "stub",
            Responsibility = "stub",
        };

        private static CardExpectationRecord Expect(string id, string card, string effect, string path) => new()
        {
            ExpectationId = id,
            CardUid = card,
            EffectId = effect,
            NodePath = path,
            ContractIds = new List<string> { "TARGET.ELIGIBILITY" },
            SemanticClaims = new List<string> { "stub" },
            SourceRefs = new List<string> { "stub" },
            RequiredScenarios = new List<string> { "SCN-STUB-ARCH" },
            DecisionStatus = "Confirmed",
        };

        private static string Dump(List<RuleViolation> v)
            => v.Count == 0 ? "（无）" : "\n  " + string.Join("\n  ", v.Select(x => x.ToString()));

        /// <summary>内存里的类型→文本索引，只给反例用；真路径必须是 <see cref="SourceTypeIndex"/>。</summary>
        private sealed class StubSources : ITypeSourceIndex
        {
            private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
            private readonly Dictionary<string, List<string>> _types = new(StringComparer.Ordinal);

            public static StubSources Build(params (string path, string text)[] files)
            {
                var s = new StubSources();
                foreach (var (path, text) in files)
                {
                    s._files[path] = text;
                    var m = System.Text.RegularExpressions.Regex.Match(
                        text, @"(?:class|interface|struct|record|enum)[ \t]+([A-Za-z_][A-Za-z0-9_]*)");
                    if (!m.Success) continue;
                    string name = m.Groups[1].Value;
                    if (!s._types.TryGetValue(name, out var list)) s._types[name] = list = new List<string>();
                    list.Add(path);
                }
                return s;
            }

            public IReadOnlyList<string> Files => _files.Keys.OrderBy(x => x, StringComparer.Ordinal).ToList();

            public IReadOnlyList<string> FilesOfType(string typeName)
                => typeName != null && _types.TryGetValue(typeName, out var list)
                    ? list
                    : (IReadOnlyList<string>)Array.Empty<string>();

            public bool TryReadFile(string relativePath, out string text)
                => _files.TryGetValue(relativePath ?? "", out text);
        }

        /// <summary>真索引 + 一个伪造节点（只用于"新增能力漏承诺"的反例）。</summary>
        private sealed class OverlayIndex : ICardAbilityIndex
        {
            private readonly ICardAbilityIndex _inner;
            private readonly IndexedNode _extra;

            public OverlayIndex(ICardAbilityIndex inner, IndexedNode extra)
            {
                _inner = inner;
                _extra = extra;
            }

            public bool CardExists(string cardUid) => _inner.CardExists(cardUid);
            public IReadOnlyList<string> AbilityKeysOf(string cardUid)
                => _inner.AbilityKeysOf(cardUid).Concat(new[] { _extra.AbilityKey })
                    .Distinct(StringComparer.Ordinal).ToList();
            public IReadOnlyList<IndexedNode> NodesOf(string cardUid)
                => string.Equals(cardUid, _extra.CardUid, StringComparison.Ordinal)
                    ? _inner.NodesOf(cardUid).Concat(new[] { _extra }).ToList()
                    : _inner.NodesOf(cardUid);
            public IReadOnlyList<string> ScopedCards => _inner.ScopedCards;
        }

        /// <summary>只声明一张卡与其节点的小索引。</summary>
        private sealed class StubAbilityIndex : ICardAbilityIndex
        {
            private readonly string _card;
            private readonly List<IndexedNode> _nodes;
            private readonly List<string> _keys;

            public StubAbilityIndex(string card, List<IndexedNode> nodes)
            {
                _card = card;
                _nodes = nodes;
                _keys = nodes.Where(n => n.Kind == "ability").Select(n => n.AbilityKey)
                    .Distinct(StringComparer.Ordinal).ToList();
            }

            public bool CardExists(string cardUid) => string.Equals(cardUid, _card, StringComparison.Ordinal);
            public IReadOnlyList<string> AbilityKeysOf(string cardUid)
                => CardExists(cardUid) ? _keys : (IReadOnlyList<string>)Array.Empty<string>();
            public IReadOnlyList<IndexedNode> NodesOf(string cardUid)
                => CardExists(cardUid) ? _nodes : (IReadOnlyList<IndexedNode>)Array.Empty<IndexedNode>();
            public IReadOnlyList<string> ScopedCards => new[] { _card };
        }
    }
}
