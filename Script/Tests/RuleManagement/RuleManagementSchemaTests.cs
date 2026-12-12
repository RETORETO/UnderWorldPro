using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects.Contracts;

namespace Script.Tests
{
    /// <summary>
    /// 【S01】人工输入（裁定／卡级承诺）与契约登记的**结构门禁**。
    ///
    /// <para>**它不判断语义对错**：卡文读得对不对、动作真的做没做成，由卡级承诺＋真实用例承担。
    /// 这里只挡三类事故：①字段缺失／范围没写清；②引用了不存在的东西（契约、能力、裁定）；
    /// ③**空扫描伪绿**——把校验对象清空后得到 0 条违规，如果被当成"全部通过"，
    /// 那这套校验从第一天起就可以被一行 `[]` 绕开。</para>
    ///
    /// <para>每个用例都同时验"坏数据必须报"与"好数据不误报"，避免校验器自己变成噪音源。</para>
    /// </summary>
    public sealed class RuleManagementSchemaTests : TestRunner
    {
        // ───────────────────────── 真实文件（数据文件不得腐化） ─────────────────────────

        /// <summary>
        /// 真实 `规则/裁定记录.json` 必须能读、能解析，且通过结构校验。
        /// 这条红了说明**数据文件本身**坏了（手改 JSON 多一个逗号、删了必填字段），
        /// 不是校验器的问题。
        /// </summary>
        public void Test裁定记录_真实文件可读且结构合法()
        {
            var doc = RuleManagementStore.LoadRulings(out string err);
            Assert.IsNull(err, "裁定记录读取失败：" + err);
            Assert.IsNotNull(doc, "裁定记录反序列化为 null");
            var v = RuleManagementValidator.ValidateRulings(doc);
            Assert.AreEqual(0, v.Count, "真实裁定记录存在结构问题：" + Dump(v));
        }

        /// <summary>真实裁定记录必须含 R01–R04 与 U01/U02，且 R01–R04 用原 ID 不重编号。</summary>
        public void Test裁定记录_保留R01至R04与本轮U01U02()
        {
            var doc = RuleManagementStore.LoadRulings(out string err);
            Assert.IsNull(err, "裁定记录读取失败：" + err);
            var ids = doc.Rulings.Select(r => r.RulingId).ToHashSet(StringComparer.Ordinal);
            foreach (var must in new[] { "R01", "R02", "R03", "R04", "U01", "U02" })
                Assert.IsTrue(ids.Contains(must), "缺少必须保留的裁定：" + must);
            foreach (var r in doc.Rulings)
                Assert.IsTrue(r.IsConfirmed, $"{r.RulingId} 应为 Confirmed（本轮导入的都是用户已明确答复的结论）");
        }

        /// <summary>真实 `规则/卡片验收承诺.json` 必须可读、结构合法、契约引用全部已注册。</summary>
        public void Test卡片验收承诺_真实文件可读且结构合法()
        {
            var doc = RuleManagementStore.LoadExpectations(out string err);
            Assert.IsNull(err, "承诺文件读取失败：" + err);
            Assert.IsNotNull(doc, "承诺文件反序列化为 null");
            var v = RuleManagementValidator.ValidateExpectations(doc);
            Assert.AreEqual(0, v.Count, "真实承诺文件存在结构问题：" + Dump(v));
        }

        /// <summary>
        /// 原执行包及已授权接入工作的契约齐全；ID 不重复。
        /// 少一个 ⇒ 有承诺引用了不存在的能力边界；多一个 ⇒ 有人在没批准的情况下扩了范围。
        /// </summary>
        public void Test契约目录_已授权契约齐全且ID唯一()
        {
            var expected = new[]
            {
                "TARGET.ELIGIBILITY", "FILTER.CURRENT_KEYWORD", "ACTION.COMPLETION",
                "IDENTITY.SELECTED_OBJECT", "EVENT.HISTORICAL_FACT", "EVENT.SEALED_HOST",
                "SETTLEMENT.LIFECYCLE", "CHOICE.PROTOCOL", "VISIBILITY.AUTHORIZATION",
                "COST.SHARED_ONESHOT",
                "PRODUCTION.REGISTRATION", "CARD.INHERENT_RULES", "CONTINUOUS.LIFECYCLE",
                "DECK.COUNCIL_RESTRICTION", // LC-W08明确授权的真实卡级构筑规则
            };
            var actual = EffectContractRegistry.All.Select(c => c.ContractId).ToList();
            Assert.AreEqual(expected.Length, actual.Count, "契约数量不符：" + string.Join(", ", actual));
            foreach (var id in expected)
                Assert.IsTrue(actual.Contains(id), "缺少契约：" + id);
            var dup = actual.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.AreEqual(0, dup.Count, "契约 ID 重复：" + string.Join(", ", dup));
        }

        /// <summary>
        /// 契约描述不能是空壳：每条都要有语义来源、责任说明、适用选择器、边界与必要场景。
        /// "登记即宣称消费者已正确"是执行包明令禁止的，所以同时验实现状态由消费者派生。
        /// </summary>
        public void Test契约目录_每条都有来源责任边界与必要场景()
        {
            foreach (var c in EffectContractRegistry.All)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(c.SemanticsSource), $"{c.ContractId} 缺语义来源");
                Assert.IsFalse(string.IsNullOrWhiteSpace(c.Responsibility), $"{c.ContractId} 缺责任说明");
                Assert.IsFalse(string.IsNullOrWhiteSpace(c.ApplicableSelector), $"{c.ContractId} 缺适用选择器");
                Assert.IsTrue(c.LegacyBoundary.Count > 0, $"{c.ContractId} 缺 legacyBoundary（明确不做什么）");
                Assert.IsTrue(c.RequiredScenarioIds.Count > 0, $"{c.ContractId} 缺必要场景");

                // 实现状态必须由消费者派生，不能手写
                var anyWired = c.Consumers.Any(x => x.Wired);
                var expected = anyWired ? ContractImplementation.Wired : ContractImplementation.Declared;
                Assert.AreEqual(expected, c.Implementation,
                    $"{c.ContractId} 实现状态与消费者绑定的 Wired 标记不一致");
            }
        }

        // ───────────────────────── 坏数据必须报 ─────────────────────────

        /// <summary>重复 rulingId 必须报——否则「引用 R01」到底指哪一条就说不清了。</summary>
        public void Test裁定记录_重复ID被拒绝()
        {
            var doc = RuleManagementStore.LoadRulings(out _);
            var copy = Clone(doc, out var first);
            var dup = CloneRuling(first);
            copy.Rulings.Add(dup);

            var v = RuleManagementValidator.ValidateRulings(copy);
            Assert.IsTrue(v.Any(x => x.Message.Contains("重复")), "重复 rulingId 未被拒绝：" + Dump(v));
        }

        /// <summary>supersedes 指向不存在的裁定必须报（否则新旧关系是假的）。</summary>
        public void Test裁定记录_不存在的裁定引用被拒绝()
        {
            var doc = RuleManagementStore.LoadRulings(out _);
            var copy = Clone(doc, out var first);
            copy.Rulings[0].Supersedes = new List<string> { "R99_NOT_EXIST" };

            var v = RuleManagementValidator.ValidateRulings(copy);
            Assert.IsTrue(v.Any(x => x.Message.Contains("不存在的 rulingId")), "悬空 supersedes 未被拒绝：" + Dump(v));
        }

        /// <summary>全局裁定必须列出受影响卡：`kind=Global` 但 affectedCards 为空＝无范围豁免。</summary>
        public void Test裁定记录_全局裁定缺范围被拒绝()
        {
            var doc = RuleManagementStore.LoadRulings(out _);
            var copy = Clone(doc, out _);
            var global = copy.Rulings.First(r => r.Scope != null && r.Scope.Kind == "Global");
            global.Scope.AffectedCards = new List<string>();

            var v = RuleManagementValidator.ValidateRulings(copy);
            Assert.IsTrue(v.Any(x => x.Field == "scope.affectedCards"), "无范围的全局裁定未被拒绝：" + Dump(v));
        }

        /// <summary>NeedsRuling 的裁定不得被当作规则覆盖使用。</summary>
        public void Test裁定记录_未裁定记录被用作覆盖被拒绝()
        {
            var doc = RuleManagementStore.LoadRulings(out _);
            var copy = Clone(doc, out var first);
            copy.Rulings[0].Status = "NeedsRuling";

            var v = RuleManagementValidator.ValidateRulingUsage(copy, new[] { copy.Rulings[0].RulingId });
            Assert.IsTrue(v.Any(x => x.Message.Contains("不得作为规则覆盖")),
                "NeedsRuling 被当作覆盖时未拒绝：" + Dump(v));

            // 同一集合标记为 Confirmed 时不得误报
            copy.Rulings[0].Status = "Confirmed";
            var ok = RuleManagementValidator.ValidateRulingUsage(copy, new[] { copy.Rulings[0].RulingId });
            Assert.AreEqual(0, ok.Count, "Confirmed 裁定不应被拒绝：" + Dump(ok));
        }

        /// <summary>引用集合为空不能当作「没有未裁定覆盖」的证据（空扫描伪绿）。</summary>
        public void Test裁定记录_空引用集合不算通过()
        {
            var doc = RuleManagementStore.LoadRulings(out _);
            var v = RuleManagementValidator.ValidateRulingUsage(doc, Array.Empty<string>());
            Assert.IsTrue(v.Any(x => x.Message.Contains("SCAN.EMPTY")), "空引用集合未被识别为空扫描：" + Dump(v));
        }

        /// <summary>承诺引用了未注册的 contractId 必须报。</summary>
        public void Test卡片验收承诺_未注册契约被拒绝()
        {
            var doc = RuleManagementStore.LoadExpectations(out _);
            var copy = Clone(doc);
            copy.Expectations[0].ContractIds = new List<string> { "TARGET.NOT_A_CONTRACT" };

            var v = RuleManagementValidator.ValidateExpectations(copy);
            Assert.IsTrue(v.Any(x => x.Message.Contains("未注册的 contractId")), "未知契约未被拒绝：" + Dump(v));
        }

        /// <summary>承诺指向该卡不存在的能力必须报（能力存在性来自索引，不来自写法）。</summary>
        public void Test卡片验收承诺_不存在的能力被拒绝()
        {
            var doc = RuleManagementStore.LoadExpectations(out _);
            var copy = Clone(doc);
            var target = copy.Expectations.First(e => e.CardUid == "JC039");
            target.EffectId = "JC039_9_NOT_EXIST";

            var index = new StubIndex();
            index.Cards["JC039"] = new List<string> { "JC039_1_CostReduce", "JC039_2_LatentAlly" };

            var v = RuleManagementValidator.ValidateExpectations(copy, index);
            Assert.IsTrue(v.Any(x => x.Message.Contains("该卡不存在此能力")), "伪造 EffectId 未被拒绝：" + Dump(v));
        }

        /// <summary>空扫描（expectations 为空）必须报，不能因为"没有坏数据"就绿。</summary>
        public void Test卡片验收承诺_空扫描不算通过()
        {
            var empty = new ExpectationDocument { SchemaVersion = 1, Expectations = new List<CardExpectationRecord>() };
            var v = RuleManagementValidator.ValidateExpectations(empty);
            Assert.IsTrue(v.Any(x => x.Message.Contains("SCAN.EMPTY")), "空承诺集合未被识别为空扫描：" + Dump(v));

            var emptyRulings = new RulingDocument { SchemaVersion = 1, Rulings = new List<RulingRecord>() };
            var v2 = RuleManagementValidator.ValidateRulings(emptyRulings);
            Assert.IsTrue(v2.Any(x => x.Message.Contains("SCAN.EMPTY")), "空裁定集合未被识别为空扫描：" + Dump(v2));

            var v3 = RuleManagementValidator.ValidateCoverage(empty, new StubIndex());
            Assert.IsTrue(v3.Any(x => x.Message.Contains("SCAN.EMPTY")), "空覆盖范围未被识别为空扫描：" + Dump(v3));
        }

        /// <summary>
        /// 多能力只有一条被登记必须报：整卡不能靠"其中一项有承诺"就代表验过。
        /// JC039 两个能力，只登记第二个 ⇒ 第一个必须被点出来。
        /// </summary>
        public void Test卡片验收承诺_多能力只登记一条被拒绝()
        {
            var doc = RuleManagementStore.LoadExpectations(out _);
            // 只保留 JC039 的第二能力承诺（真实数据里两条都登记了，这里人工取一条构造"只登记一条"）
            var onlyOne = new ExpectationDocument
            {
                SchemaVersion = 1,
                Expectations = doc.Expectations
                    .Where(e => e.CardUid == "JC039" && e.EffectId == "JC039_2_LatentAlly").ToList(),
            };
            Assert.AreEqual(1, onlyOne.Expectations.Count, "前置：应能取到 JC039 第二能力的唯一一条承诺");

            var index = new StubIndex();
            index.Cards["JC039"] = new List<string> { "JC039_1_CostReduce", "JC039_2_LatentAlly" };
            index.Scoped.Add("JC039");

            var v = RuleManagementValidator.ValidateCoverage(onlyOne, index);
            Assert.IsTrue(v.Any(x => x.Message.Contains("JC039_1_CostReduce") && x.Message.Contains("没有任何承诺")),
                "未登记的能力未被点出：" + Dump(v));

            // 覆盖齐了不误报
            onlyOne.Expectations.Add(new CardExpectationRecord
            {
                ExpectationId = "EXP-JC039-1",
                CardUid = "JC039",
                EffectId = "JC039_1_CostReduce",
                NodePath = "Effects/JC039_1_CostReduce",
                ContractIds = new List<string> { "COST.SHARED_ONESHOT" },
                SemanticClaims = new List<string> { "占位：覆盖检查用" },
                SourceRefs = new List<string> { "占位" },
                RequiredScenarios = new List<string> { "SCN-STUB-COVERAGE" },
                DecisionStatus = "Confirmed",
            });
            var ok = RuleManagementValidator.ValidateCoverage(onlyOne, index);
            Assert.AreEqual(0, ok.Count, "能力覆盖齐了不应报：" + Dump(ok));
        }

        /// <summary>旧豁免表：键必须是三段、卡号段与理由不得为空（旧表保留，但例外必须可审计）。</summary>
        public void Test旧豁免表_空范围或无理由被拒绝()
        {
            var bad = new Dictionary<string, string>
            {
                { "JC039||", "" },              // 判据段与理由都空
                { "|判据|词", "理由" },          // 卡号段空
                { "格式不对", "理由" },          // 不是三段
            };
            var v = RuleManagementValidator.ValidateLegacyExemptions(bad, "StubAuditTests.Exemptions");
            Assert.IsTrue(v.Any(x => x.Field == "criterion"), "空判据段未报：" + Dump(v));
            Assert.IsTrue(v.Any(x => x.Field == "reason"), "空理由未报：" + Dump(v));
            Assert.IsTrue(v.Any(x => x.Field == "cardPrefix"), "空卡号段未报：" + Dump(v));
            Assert.IsTrue(v.Any(x => x.Field == "key"), "非三段键未报：" + Dump(v));

            // 合规的旧表不误报
            var good = new Dictionary<string, string> { { "JC039|组织|王座会", "卡文限定本方王座会" } };
            var ok = RuleManagementValidator.ValidateLegacyExemptions(good, "Stub");
            Assert.AreEqual(0, ok.Count, "合规旧豁免不应报：" + Dump(ok));
        }

        /// <summary>校验失败必须给出记录 ID＋字段＋来源位置，而不是一句"校验失败"。</summary>
        public void Test违规报告_带记录ID字段与来源位置()
        {
            var doc = RuleManagementStore.LoadExpectations(out _);
            var copy = Clone(doc);
            copy.Expectations[0].ContractIds = new List<string> { "NOPE.NADA" };

            var v = RuleManagementValidator.ValidateExpectations(copy);
            var one = v.FirstOrDefault(x => x.Message.Contains("未注册的 contractId"));
            Assert.IsNotNull(one, "应报未注册契约：" + Dump(v));
            Assert.IsFalse(string.IsNullOrWhiteSpace(one.RecordId), "违规缺记录 ID");
            Assert.AreEqual("contractIds", one.Field, "违规字段名不对");
            Assert.IsTrue(one.Location.Contains("卡片验收承诺.json"), "违规缺来源位置：" + one.Location);
        }

        // ───────────── F04：节点路径与覆盖范围不能退化成"能力 ID 存在" ─────────────

        public void Test卡片验收承诺_秘社回合开始路径仅接受真实归属()
        {
            const string file = "MSJC016_songwangzhe.tres";
            const string effect = "MSJC016_T_FirstUpkeepMillThree";
            var export = new AbilityExportResult();
            AbilityNodeExporter.ExportOneCouncilCard(file, AbilityNodeExporter.CouncilCardsRoot + "/JC/" + file, export);
            var index = new RuleManagementArtifacts.RealAbilityIndex(export);
            var all = RuleManagementStore.LoadExpectations(out _);
            var row = CloneExpectation(all.Expectations.Single(x => x.CardUid == "MSJC016"
                && x.EffectId == effect && x.NodePath == "TurnStart/" + effect));
            var doc = new ExpectationDocument { SchemaVersion = 1, Expectations = new List<CardExpectationRecord> { row } };
            var valid = RuleManagementValidator.ValidateExpectations(doc, index);
            Assert.AreEqual(0, valid.Count, "秘社准备步骤触发应与真实导出路径一致：" + Dump(valid));

            row.NodePath += "/Actions/999";
            Assert.IsTrue(RuleManagementValidator.ValidateExpectations(doc, index).Any(x => x.Field == "nodePath"),
                "合法根路径下不存在的动作仍不得通过");
            row.NodePath = "TurnStart/" + effect;
            row.EffectId = "MSJC016_1_MillTopOne";
            Assert.IsTrue(RuleManagementValidator.ValidateExpectations(doc, index).Any(x => x.Field == "nodePath"),
                "同卡另一真实能力不能冒用回合开始节点");
            row.EffectId = effect;
            row.CardRuleKey = "Option";
            Assert.IsTrue(RuleManagementValidator.ValidateExpectations(doc).Any(x => x.Field == "nodePath"),
                "秘社选项不能使用回合开始路径");
            row.CardRuleKey = null;
            row.CardUid = "JC016";
            Assert.IsTrue(RuleManagementValidator.ValidateExpectations(doc).Any(x => x.Field == "nodePath"),
                "玩家卡不能使用秘社回合开始路径");
        }

        /// <summary>nodePath 指向不存在的分支必须拒绝（此前只验 `Effects/` 前缀）。</summary>
        public void Test卡片验收承诺_不存在的节点路径被拒绝()
        {
            var src = RuleManagementStore.LoadExpectations(out _);
            // 只留 JC039：桩索引只声明一张卡，其余卡会报"索引中不存在"而掩盖本用例要验的结论
            var copy = new ExpectationDocument
            {
                SchemaVersion = 1,
                Expectations = src.Expectations.Where(x => x.CardUid == "JC039").Select(CloneExpectation).ToList(),
            };
            Assert.IsTrue(copy.Expectations.Count > 0, "前置：应存在 JC039 的承诺");
            var e = copy.Expectations[0];
            e.NodePath = "Effects/NOT_AN_EXISTING_NODE/Actions/987";

            var index = new StubIndex();
            index.Cards["JC039"] = new List<string> { "JC039_1_CostReduce", "JC039_2_LatentAlly" };
            index.WithNode("JC039", "Effects/JC039_1_CostReduce", "ability", "JC039_1_CostReduce");
            index.WithNode("JC039", "Effects/JC039_2_LatentAlly", "ability", "JC039_2_LatentAlly");
            index.WithNode("JC039", "Effects/JC039_2_LatentAlly/Actions/0", "action",
                "JC039_2_LatentAlly", "Effects/JC039_2_LatentAlly");
            index.WithNode("JC039", "Cards/UniqueField", "cardRule", "UniqueField");

            var v = RuleManagementValidator.ValidateExpectations(copy, index);
            Assert.IsTrue(v.Any(x => x.Field == "nodePath" && x.Message.Contains("不存在此节点路径")),
                "指到不存在的节点路径未被拒绝：" + Dump(v));

            // 换回真实路径后该条不再报（证明不是"凡有路径必报"）
            e.NodePath = "Effects/JC039_2_LatentAlly/Actions/0";
            var ok = RuleManagementValidator.ValidateExpectations(copy, index);
            Assert.IsFalse(ok.Any(x => x.Field == "nodePath"), "真实路径被误报：" + Dump(ok));
        }

        /// <summary>删光某张受管卡的全部承诺，覆盖缺口仍必须被点出（范围不随承诺缩水）。</summary>
        public void Test覆盖_删掉整张受管卡承诺仍报缺口()
        {
            var src = RuleManagementStore.LoadExpectations(out _);
            var doc = Clone(src);
            doc.Expectations.RemoveAll(x => x.CardUid == "JC039");
            Assert.IsFalse(doc.Expectations.Any(x => x.CardUid == "JC039"), "前置：JC039 的承诺已删空");

            var index = new StubIndex();
            index.Cards["JC039"] = new List<string> { "JC039_1_CostReduce", "JC039_2_LatentAlly" };
            var scope = new ManagedScopeDocument
            {
                SchemaVersion = 1,
                Cards = new List<ManagedCardEntry>
                {
                    new() { CardUid = "JC039", Status = "Managed" },
                },
            };

            var v = RuleManagementValidator.ValidateCoverage(doc, index, scope);
            Assert.AreEqual(2, v.Count(x => x.RecordId == "JC039"),
                "删空承诺后应报出 JC039 的两个节点缺口：" + Dump(v));

            // 没有受管范围时不得静默通过（不允许从承诺反推范围）
            var noScope = RuleManagementValidator.ValidateCoverage(doc, index, (ManagedScopeDocument)null);
            Assert.IsTrue(noScope.Any(x => x.Message.Contains("受管范围")),
                "缺受管范围未被拒绝：" + Dump(noScope));
        }

        /// <summary>同一能力的不同模式必须各自覆盖；能力级承诺覆盖整条能力。</summary>
        public void Test覆盖_同一能力不同模式分别覆盖()
        {
            var doc = new ExpectationDocument
            {
                SchemaVersion = 1,
                Expectations = new List<CardExpectationRecord>
                {
                    new()
                    {
                        ExpectationId = "EXP-JC063-MODE0", CardUid = "JC063",
                        EffectId = "JC063_1_Choose", NodePath = "Effects/JC063_1_Choose/Modes/0",
                        ContractIds = new List<string> { "SETTLEMENT.LIFECYCLE" },
                        SemanticClaims = new List<string> { "模式一：借阅" },
                        SourceRefs = new List<string> { "stub" },
                        RequiredScenarios = new List<string> { "SCN-STUB-MODE0" },
                        DecisionStatus = "Confirmed",
                    },
                },
            };
            var index = new StubIndex();
            index.Cards["JC063"] = new List<string> { "JC063_1_Choose" };
            index.WithNode("JC063", "Effects/JC063_1_Choose", "ability", "JC063_1_Choose");
            index.WithNode("JC063", "Effects/JC063_1_Choose/Modes/0", "mode", "JC063_1_Choose",
                "Effects/JC063_1_Choose");
            index.WithNode("JC063", "Effects/JC063_1_Choose/Modes/1", "mode", "JC063_1_Choose",
                "Effects/JC063_1_Choose");
            var scope = new ManagedScopeDocument
            {
                SchemaVersion = 1,
                Cards = new List<ManagedCardEntry> { new() { CardUid = "JC063", Status = "Managed" } },
            };

            var v = RuleManagementValidator.ValidateCoverage(doc, index, scope);
            Assert.AreEqual(1, v.Count, "应只报未覆盖的模式一：" + Dump(v));
            Assert.IsTrue(v[0].Message.Contains("Modes/1"), "报错应指向未覆盖的模式：" + Dump(v));

            // 能力级承诺（指向能力节点本身）覆盖整条能力，含两个模式
            doc.Expectations.Add(new CardExpectationRecord
            {
                ExpectationId = "EXP-JC063-ALL", CardUid = "JC063", EffectId = "JC063_1_Choose",
                NodePath = "Effects/JC063_1_Choose",
                ContractIds = new List<string> { "SETTLEMENT.LIFECYCLE" },
                SemanticClaims = new List<string> { "整条能力" },
                SourceRefs = new List<string> { "stub" },
                RequiredScenarios = new List<string> { "SCN-STUB-ALL" },
                DecisionStatus = "Confirmed",
            });
            var ok = RuleManagementValidator.ValidateCoverage(doc, index, scope);
            Assert.AreEqual(0, ok.Count, "能力级承诺应覆盖整条能力：" + Dump(ok));
        }

        /// <summary>受管范围自身：空集合、状态非法、卡不存在都必须报。</summary>
        public void Test受管范围_空范围与非法状态被拒绝()
        {
            var index = new StubIndex();
            index.Cards["JC039"] = new List<string> { "JC039_1_CostReduce" };

            var empty = new ManagedScopeDocument { SchemaVersion = 1, Cards = new List<ManagedCardEntry>() };
            var v1 = RuleManagementValidator.ValidateManagedScope(empty, index);
            Assert.IsTrue(v1.Any(x => x.Message.Contains("SCAN.EMPTY")), "空范围未报：" + Dump(v1));

            var bad = new ManagedScopeDocument
            {
                SchemaVersion = 1,
                Cards = new List<ManagedCardEntry>
                {
                    new() { CardUid = "JC999", Status = "Managed" },
                    new() { CardUid = "JC039", Status = "Done" },
                    new() { CardUid = "JC039", Status = "Managed" },
                },
            };
            var v2 = RuleManagementValidator.ValidateManagedScope(bad, index);
            Assert.IsTrue(v2.Any(x => x.Message.Contains("索引中不存在该卡")), "不存在的卡未报：" + Dump(v2));
            Assert.IsTrue(v2.Any(x => x.Field == "status"), "非法状态未报：" + Dump(v2));
            Assert.IsTrue(v2.Any(x => x.Message.Contains("重复")), "重复卡号未报：" + Dump(v2));

            // 真实文件本身必须合法
            var real = RuleManagementStore.LoadManagedScope(out string err);
            Assert.IsNull(err, "受管范围读取失败：" + err);
            Assert.IsNotNull(real, "受管范围不应为 null");
            Assert.IsTrue((real?.Cards?.Count ?? 0) >= 20, "受管范围卡数异常：" + (real?.Cards?.Count ?? 0));
        }

        // ───────────────────────── 辅助 ─────────────────────────

        /// <summary>测试用能力索引：只声明本用例关心的卡，不冒充全库真索引。</summary>
        private sealed class StubIndex : ICardAbilityIndex
        {
            public Dictionary<string, List<string>> Cards { get; } = new(StringComparer.Ordinal);
            public List<string> Scoped { get; } = new();
            /// <summary>显式节点（能力／模式／动作／卡级规则）；未显式给出时按 `Cards` 派生能力节点。</summary>
            public Dictionary<string, List<IndexedNode>> Nodes { get; } = new(StringComparer.Ordinal);

            public bool CardExists(string cardUid) => Cards.ContainsKey(cardUid);
            public IReadOnlyList<string> AbilityKeysOf(string cardUid)
                => Cards.TryGetValue(cardUid, out var l) ? l : (IReadOnlyList<string>)Array.Empty<string>();

            public IReadOnlyList<IndexedNode> NodesOf(string cardUid)
            {
                if (Nodes.TryGetValue(cardUid, out var n)) return n;
                return AbilityKeysOf(cardUid)
                    .Select(k => new IndexedNode
                    {
                        CardUid = cardUid, Path = "Effects/" + k, Kind = "ability", AbilityKey = k,
                    })
                    .ToList();
            }

            public IReadOnlyList<string> ScopedCards => Scoped;

            public StubIndex WithNode(string cardUid, string path, string kind, string abilityKey, string parent = null)
            {
                if (!Nodes.TryGetValue(cardUid, out var list)) Nodes[cardUid] = list = new List<IndexedNode>();
                list.Add(new IndexedNode
                {
                    CardUid = cardUid, Path = path, Kind = kind, AbilityKey = abilityKey, ParentPath = parent,
                });
                return this;
            }
        }

        private static string Dump(List<RuleViolation> v)
            => v.Count == 0 ? "（无）" : string.Join("\n  ", v.Select(x => x.ToString()));

        private static ExpectationDocument Clone(ExpectationDocument src)
        {
            var doc = new ExpectationDocument { SchemaVersion = src.SchemaVersion, Note = src.Note };
            foreach (var e in src.Expectations) doc.Expectations.Add(CloneExpectation(e));
            return doc;
        }

        private static CardExpectationRecord CloneExpectation(CardExpectationRecord e) => new()
        {
            ExpectationId = e.ExpectationId,
            CardUid = e.CardUid,
            EffectId = e.EffectId,
            CardRuleKey = e.CardRuleKey,
            NodePath = e.NodePath,
            ContractIds = new List<string>(e.ContractIds),
            SemanticClaims = new List<string>(e.SemanticClaims),
            SourceRefs = new List<string>(e.SourceRefs),
            RequiredScenarios = new List<string>(e.RequiredScenarios),
            DecisionStatus = e.DecisionStatus,
        };

        private static RulingDocument Clone(RulingDocument src, out RulingRecord first)
        {
            var doc = new RulingDocument { SchemaVersion = src.SchemaVersion, Note = src.Note };
            foreach (var r in src.Rulings) doc.Rulings.Add(CloneRuling(r));
            first = doc.Rulings[0];
            return doc;
        }

        private static RulingRecord CloneRuling(RulingRecord r) => new()
        {
            RulingId = r.RulingId,
            Decision = r.Decision,
            DecisionNormalized = r.DecisionNormalized,
            Scope = r.Scope == null ? null : new RulingScope
            {
                Kind = r.Scope.Kind,
                CardUid = r.Scope.CardUid,
                EffectId = r.Scope.EffectId,
                Branch = r.Scope.Branch,
                AffectedCards = new List<string>(r.Scope.AffectedCards),
                ForbiddenChanges = new List<string>(r.Scope.ForbiddenChanges),
            },
            SourceDocument = r.SourceDocument,
            SourceAnchor = r.SourceAnchor,
            Status = r.Status,
            StatusReason = r.StatusReason,
            Supersedes = new List<string>(r.Supersedes),
        };
    }
}
