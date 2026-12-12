using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Script.Data.Effects.Contracts
{
    /// <summary>
    /// 一条校验违规。**必须带记录 ID、字段名和来源位置**——只报"校验失败"等于逼下一个人
    /// 重新把整个文件读一遍，这类校验最后一定会被人绕开。
    /// </summary>
    public sealed class RuleViolation
    {
        public string RecordId { get; init; }
        public string Field { get; init; }
        public string Location { get; init; }
        public string Message { get; init; }

        public override string ToString()
            => $"[{RecordId ?? "<无 ID>"}] {Field} @ {Location}：{Message}";
    }

    /// <summary>
    /// 人工输入（裁定／承诺）的 schema 与引用完整性校验。
    ///
    /// <para>**空扫描一律算失败**：`expectations: []` 或 `rulings: []` 得到 0 条违规时，
    /// 若直接当成"全部通过"，就等于允许"把校验对象清空"这种最廉价的假绿。所以空集合本身
    /// 就是一条违规（`SCAN.EMPTY`）。</para>
    ///
    /// <para>**这里不判断语义对错**：只判字段齐不齐、引用存不存在、范围说没说清。
    /// 语义是否正确由卡级承诺＋真实用例承担，两者不能互相替代。</para>
    /// </summary>
    public static partial class RuleManagementValidator
    {
        private static readonly Regex CardUidPattern = new("^(?:[A-Z]{2}[0-9]{3}|(?:ZH)?MS[A-Z]{2}[0-9]{2,3})$", RegexOptions.Compiled);
        private static readonly Regex RulingIdPattern = new("^[A-Z][A-Z0-9_-]*$", RegexOptions.Compiled);
        private static readonly Regex ExpectationIdPattern = new("^EXP-[A-Z0-9]+-[A-Za-z0-9_-]+$", RegexOptions.Compiled);
        private static readonly Regex ScenarioIdPattern = new("^SCN-", RegexOptions.Compiled);

        /// <summary>校验裁定记录。`sourceLabel` 只用于报错定位（例：`规则/裁定记录.json`）。</summary>
        public static List<RuleViolation> ValidateRulings(RulingDocument doc, string sourceLabel = "规则/裁定记录.json")
        {
            var v = new List<RuleViolation>();
            if (doc == null)
            {
                v.Add(Make(null, "document", sourceLabel, "裁定记录无法读取或解析为 null"));
                return v;
            }
            if (doc.SchemaVersion != 1)
                v.Add(Make(null, "schemaVersion", sourceLabel, $"必须为 1，实际 {doc.SchemaVersion}"));

            var list = doc.Rulings ?? new List<RulingRecord>();
            if (list.Count == 0)
            {
                v.Add(Make(null, "rulings", sourceLabel,
                    "裁定记录为空集合（SCAN.EMPTY）——空扫描不得当作校验通过"));
                return v;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                string loc = $"{sourceLabel}#rulings[{i}]";
                string id = r?.RulingId;
                if (r == null)
                {
                    v.Add(Make(null, "*", loc, "空记录"));
                    continue;
                }

                if (string.IsNullOrWhiteSpace(id))
                    v.Add(Make(null, "rulingId", loc, "rulingId 必填"));
                else
                {
                    if (!RulingIdPattern.IsMatch(id))
                        v.Add(Make(id, "rulingId", loc, "rulingId 只允许大写字母／数字／下划线／连字符"));
                    if (!seen.Add(id))
                        v.Add(Make(id, "rulingId", loc, $"rulingId 重复：{id}"));
                }

                if (string.IsNullOrWhiteSpace(r.Decision) || r.Decision.Trim().Length < 4)
                    v.Add(Make(id, "decision", loc, "decision 必须保存用户答复原文（≥4 字）"));

                // scope
                var s = r.Scope;
                if (s == null)
                    v.Add(Make(id, "scope", loc, "scope 必填：必须说明精确作用范围"));
                else
                {
                    if (string.IsNullOrWhiteSpace(s.Kind) || Array.IndexOf(RulingScope.KnownKinds, s.Kind) < 0)
                        v.Add(Make(id, "scope.kind", loc,
                            $"scope.kind 必须是 {string.Join("/", RulingScope.KnownKinds)}，实际「{s.Kind}」"));
                    else if (s.Kind == "Card" && string.IsNullOrWhiteSpace(s.CardUid))
                        v.Add(Make(id, "scope.cardUid", loc, "scope.kind=Card 时 cardUid 必填"));
                    else if (s.Kind == "Card" && !CardUidPattern.IsMatch(s.CardUid.Trim()))
                        v.Add(Make(id, "scope.cardUid", loc, $"cardUid 格式非法：{s.CardUid}"));
                    else if (s.Kind == "Effect" && string.IsNullOrWhiteSpace(s.EffectId))
                        v.Add(Make(id, "scope.effectId", loc, "scope.kind=Effect 时 effectId 必填"));
                    else if (s.Kind == "Global" && (s.AffectedCards == null || s.AffectedCards.Count == 0))
                        v.Add(Make(id, "scope.affectedCards", loc,
                            "scope.kind=Global 必须列出 affectedCards——『无范围的全局豁免』不允许"));
                }

                if (string.IsNullOrWhiteSpace(r.SourceDocument))
                    v.Add(Make(id, "sourceDocument", loc, "sourceDocument 必填（裁定所在文档路径）"));
                if (string.IsNullOrWhiteSpace(r.SourceAnchor))
                    v.Add(Make(id, "sourceAnchor", loc, "sourceAnchor 必填（章节／表格行；行号漂移不算错误）"));

                if (!r.IsConfirmed && !r.IsNeedsRuling)
                    v.Add(Make(id, "status", loc, $"status 必须是 Confirmed／NeedsRuling，实际「{r.Status}」"));

                foreach (var sup in r.Supersedes ?? new List<string>())
                {
                    if (string.IsNullOrWhiteSpace(sup)) continue;
                    if (string.Equals(sup, id, StringComparison.Ordinal))
                        v.Add(Make(id, "supersedes", loc, "supersedes 不得指向自己"));
                }
            }

            // supersedes 指向不存在的裁定（第二轮，此时 seen 已完整）
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (r?.Supersedes == null) continue;
                foreach (var sup in r.Supersedes)
                {
                    if (string.IsNullOrWhiteSpace(sup)) continue;
                    if (!seen.Contains(sup))
                        v.Add(Make(r.RulingId, "supersedes", $"{sourceLabel}#rulings[{i}]",
                            $"supersedes 指向不存在的 rulingId：{sup}"));
                }
            }

            return v;
        }

        /// <summary>
        /// 校验卡级承诺。`index` 提供真实能力存在性（S01 可注入桩，S02 起必须用真对象索引）；
        /// 为 null 时只做格式与内部引用校验，不声称能力存在性已验证。
        /// </summary>
        public static List<RuleViolation> ValidateExpectations(
            ExpectationDocument doc, ICardAbilityIndex index = null, string sourceLabel = "规则/卡片验收承诺.json")
        {
            var v = new List<RuleViolation>();
            if (doc == null)
            {
                v.Add(Make(null, "document", sourceLabel, "承诺文件无法读取或解析为 null"));
                return v;
            }
            if (doc.SchemaVersion != 1)
                v.Add(Make(null, "schemaVersion", sourceLabel, $"必须为 1，实际 {doc.SchemaVersion}"));

            var list = doc.Expectations ?? new List<CardExpectationRecord>();
            if (list.Count == 0)
            {
                v.Add(Make(null, "expectations", sourceLabel,
                    "承诺集合为空（SCAN.EMPTY）——空扫描不得当作校验通过"));
                return v;
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                string loc = $"{sourceLabel}#expectations[{i}]";
                if (e == null)
                {
                    v.Add(Make(null, "*", loc, "空记录"));
                    continue;
                }
                string id = e.ExpectationId;

                if (string.IsNullOrWhiteSpace(id))
                    v.Add(Make(null, "expectationId", loc, "expectationId 必填"));
                else
                {
                    if (!ExpectationIdPattern.IsMatch(id))
                        v.Add(Make(id, "expectationId", loc, "expectationId 必须形如 EXP-<卡号>-<能力>"));
                    if (!seenIds.Add(id))
                        v.Add(Make(id, "expectationId", loc, $"expectationId 重复：{id}"));
                }

                if (string.IsNullOrWhiteSpace(e.CardUid))
                    v.Add(Make(id, "cardUid", loc, "cardUid 必填"));
                else if (!CardUidPattern.IsMatch(e.CardUid.Trim()))
                    v.Add(Make(id, "cardUid", loc, $"cardUid 格式非法：{e.CardUid}"));

                if (string.IsNullOrWhiteSpace(e.EffectId) && string.IsNullOrWhiteSpace(e.CardRuleKey))
                    v.Add(Make(id, "effectId", loc, "effectId 与 cardRuleKey 必须至少有一个"));

                // 秘社节点由真实导出器生成于 Options/、Opening/、Static/、TurnStart/。
                // 此处仅放行这些格式；下方F04仍检查真实节点存在及AbilityKey归属，不借前缀免检。
                bool council = e.CardUid?.StartsWith("MS", StringComparison.Ordinal) == true
                    || e.CardUid?.StartsWith("ZHMS", StringComparison.Ordinal) == true;
                bool councilOption = council && e.CardRuleKey == "Option"
                    && Regex.IsMatch(e.NodePath ?? "", @"^Options/[0-9]+$");
                bool councilEffect = council && string.IsNullOrWhiteSpace(e.CardRuleKey)
                    && Regex.IsMatch(e.NodePath ?? "", @"^(?:Options/[0-9]+/Effects/|Opening/|Static/|TurnStart/)[^/]+(?:/.*)?$");
                if (string.IsNullOrWhiteSpace(e.NodePath))
                    v.Add(Make(id, "nodePath", loc, "nodePath 必填（真实结构路径）"));
                else if (!string.IsNullOrWhiteSpace(e.CardRuleKey))
                {
                    // 卡级规则（构筑限制／额外费用等）没有 Effects 前缀，真实路径是 Cards/…
                    if (!e.NodePath.StartsWith("Cards/", StringComparison.Ordinal) && !councilOption)
                        v.Add(Make(id, "nodePath", loc,
                            $"卡级规则的 nodePath 必须以 Cards/ 开头，实际「{e.NodePath}」"));
                }
                else if (!e.NodePath.StartsWith("Effects/", StringComparison.Ordinal) && !councilEffect)
                    v.Add(Make(id, "nodePath", loc, $"nodePath 必须以 Effects/ 开头，实际「{e.NodePath}」"));

                // 契约引用
                var cids = e.ContractIds ?? new List<string>();
                if (cids.Count == 0)
                    v.Add(Make(id, "contractIds", loc, "至少绑定一个契约"));
                foreach (var unknown in EffectContractRegistry.Unknown(cids))
                    v.Add(Make(id, "contractIds", loc, $"未注册的 contractId：{unknown}"));

                // 独立承诺
                var claims = e.SemanticClaims ?? new List<string>();
                if (claims.Count == 0)
                    v.Add(Make(id, "semanticClaims", loc, "至少一条独立承诺"));
                else if (claims.Any(c => string.IsNullOrWhiteSpace(c) || c.Trim().Length < 4))
                    v.Add(Make(id, "semanticClaims", loc, "承诺条目不得为空或过短"));

                if ((e.SourceRefs ?? new List<string>()).Count == 0)
                    v.Add(Make(id, "sourceRefs", loc, "至少一条来源引用（卡文要点／清单索引／裁定编号）"));

                // 必要场景
                var scns = e.RequiredScenarios ?? new List<string>();
                if (scns.Count == 0)
                    v.Add(Make(id, "requiredScenarios", loc, "至少一个必要场景——没有场景就无法判 Passed"));
                else
                {
                    foreach (var scn in scns.Where(s => string.IsNullOrWhiteSpace(s) || !ScenarioIdPattern.IsMatch(s)))
                        v.Add(Make(id, "requiredScenarios", loc, $"场景 id 必须以 SCN- 开头，实际「{scn}」"));
                    var dupScn = scns.Where(s => !string.IsNullOrWhiteSpace(s))
                                     .GroupBy(s => s, StringComparer.Ordinal)
                                     .Where(g => g.Count() > 1).Select(g => g.Key).ToList();
                    if (dupScn.Count > 0)
                        v.Add(Make(id, "requiredScenarios", loc, "场景 id 重复：" + string.Join(", ", dupScn)));
                }

                if (!e.IsConfirmed && !string.Equals(e.DecisionStatus, "NeedsRuling", StringComparison.Ordinal))
                    v.Add(Make(id, "decisionStatus", loc,
                        $"decisionStatus 必须是 Confirmed／NeedsRuling，实际「{e.DecisionStatus}」"));

                // 真实能力存在性（仅在给了索引时）
                if (index != null && !string.IsNullOrWhiteSpace(e.CardUid))
                {
                    if (!index.CardExists(e.CardUid.Trim()))
                        v.Add(Make(id, "cardUid", loc, $"索引中不存在该卡：{e.CardUid}"));
                    else if (!string.IsNullOrWhiteSpace(e.EffectId))
                    {
                        var keys = index.AbilityKeysOf(e.CardUid.Trim()) ?? Array.Empty<string>();
                        if (!keys.Contains(e.EffectId, StringComparer.Ordinal))
                            v.Add(Make(id, "effectId", loc,
                                $"该卡不存在此能力：{e.EffectId}（索引有 {keys.Count} 项：" +
                                string.Join(", ", keys.Take(6)) + (keys.Count > 6 ? "…" : "") + "）"));
                    }

                    // 【F04】nodePath 必须**真的是该卡的一个节点**，且归属声明的能力。
                    // 只验前缀等于允许"指向不存在的分支"——那正是"同一能力只登记一条就能代表整条"的缺口。
                    if (!string.IsNullOrWhiteSpace(e.NodePath))
                    {
                        var nodes = index.NodesOf(e.CardUid.Trim()) ?? Array.Empty<IndexedNode>();
                        string want = e.NodePath.Trim();
                        var hit = nodes.FirstOrDefault(n => string.Equals(n.Path, want, StringComparison.Ordinal));
                        if (nodes.Count == 0)
                        {
                            v.Add(Make(id, "nodePath", loc,
                                "索引未提供节点路径信息 —— 无法验证 nodePath，不能当作已验证"));
                        }
                        else if (hit == null)
                        {
                            v.Add(Make(id, "nodePath", loc,
                                $"该卡不存在此节点路径：{want}（索引有 {nodes.Count} 个节点）"));
                        }
                        else
                        {
                            string declared = e.AbilityKey;
                            if (!string.IsNullOrWhiteSpace(declared)
                                && !string.Equals(hit.AbilityKey, declared, StringComparison.Ordinal))
                                v.Add(Make(id, "nodePath", loc,
                                    $"节点 {want} 属于能力 {hit.AbilityKey}，与声明的 {declared} 不一致"));
                        }
                    }
                }
            }

            return v;
        }

        /// <summary>
        /// 覆盖检查：按**受管范围**的每张卡、每个真实节点核对"有没有承诺"。
        ///
        /// <para>三条硬约束（F04）：①范围来自 `受管范围.json`，**不从承诺反推**——否则删光某卡的承诺，
        /// 待覆盖范围会跟着缩小；②核对单位是**节点路径**而不是能力 ID——同一能力的两个模式必须各自有承诺，
        /// 或者由能力级承诺（指向能力节点本身）覆盖整条；③索引不给路径信息就判违规，
        /// 不允许"没信息 ⇒ 跳过 ⇒ 通过"。</para>
        /// </summary>
        public static List<RuleViolation> ValidateCoverage(
            ExpectationDocument doc, ICardAbilityIndex index, ManagedScopeDocument scope,
            string sourceLabel = "规则/卡片验收承诺.json")
        {
            var v = new List<RuleViolation>();
            if (index == null)
            {
                v.Add(Make(null, "index", sourceLabel, "覆盖检查必须提供真实能力索引（不允许无索引静默通过）"));
                return v;
            }
            if (scope == null)
            {
                v.Add(Make(null, "scope", sourceLabel,
                    "覆盖检查必须提供受管范围（`规则/受管范围.json`）——不能用『实际填了哪些承诺』反推范围"));
                return v;
            }

            var managed = (scope.Cards ?? new List<ManagedCardEntry>())
                .Where(c => c != null && !string.IsNullOrWhiteSpace(c.CardUid) && c.IsManaged)
                .Select(c => c.CardUid.Trim())
                .Concat((scope.Nodes ?? new()).Where(n => n != null).Select(n => n.CardUid))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(c => c, StringComparer.Ordinal)
                .ToList();
            if (managed.Count == 0)
            {
                v.Add(Make(null, "scope.cards", sourceLabel,
                    "受管范围为空（SCAN.EMPTY）——空扫描不得当作覆盖通过"));
                return v;
            }

            // 每张卡的承诺：节点路径 → 该路径属于哪个能力（用于报错定位）
            var promises = (doc?.Expectations ?? new List<CardExpectationRecord>())
                .Where(e => e != null && !string.IsNullOrWhiteSpace(e.CardUid) && !string.IsNullOrWhiteSpace(e.NodePath))
                .GroupBy(e => e.CardUid.Trim(), StringComparer.Ordinal)
                .ToDictionary(g => g.Key,
                    g => g.Select(x => new PromiseRef { Path = x.NodePath.Trim(), AbilityKey = x.AbilityKey }).ToList(),
                    StringComparer.Ordinal);

            foreach (var card in managed)
            {
                if (!index.CardExists(card))
                {
                    v.Add(Make(card, "cardUid", $"{sourceLabel}#coverage",
                        $"受管范围内的卡不存在于真实索引：{card}"));
                    continue;
                }
                var nodes = index.NodesOf(card) ?? Array.Empty<IndexedNode>();
                if (nodes.Count == 0)
                {
                    v.Add(Make(card, "index.nodes", $"{sourceLabel}#coverage",
                        $"索引未提供 {card} 的节点路径 —— 无法逐节点核对覆盖，不能当作已覆盖"));
                    continue;
                }
                promises.TryGetValue(card, out var got);
                foreach (var unit in nodes
                             .Where(n => n != null && !string.IsNullOrWhiteSpace(n.Path)
                                         && (n.Kind == "ability" || n.Kind == "mode" || n.Kind == "cardRule"))
                             .OrderBy(n => n.Path, StringComparer.Ordinal))
                {
                    if (!IsInManagedScope(unit, nodes, scope)) continue;
                    if (IsCovered(unit, nodes, got)) continue;
                    v.Add(Make(card, "expectations", $"{sourceLabel}#coverage",
                        $"节点 {unit.Path}（{unit.Kind}，能力 {unit.AbilityKey}）没有任何承诺覆盖" +
                        (unit.Kind == "mode" ? "；同一能力的其它模式已登记不代表这个模式验过" : "")));
                }
            }
            return v;
        }

        /// <summary>
        /// 旧签名：范围取索引自带的 `ScopedCards`。**只供测试桩使用**；生产路径必须传受管范围，
        /// 否则等于允许"范围随承诺缩水"。
        /// </summary>
        public static List<RuleViolation> ValidateCoverage(
            ExpectationDocument doc, ICardAbilityIndex index, string sourceLabel = "规则/卡片验收承诺.json")
        {
            if (index == null)
                return new List<RuleViolation> { Make(null, "index", sourceLabel, "覆盖检查必须提供真实能力索引") };
            var legacyScope = new ManagedScopeDocument
            {
                SchemaVersion = 1,
                Note = "（由索引 ScopedCards 反推，仅测试桩用）",
                Cards = (index.ScopedCards ?? Array.Empty<string>())
                    .Select(c => new ManagedCardEntry { CardUid = c, Status = "Managed", Note = "legacy" })
                    .ToList(),
            };
            return ValidateCoverage(doc, index, legacyScope, sourceLabel);
        }

        private sealed class PromiseRef
        {
            public string Path { get; init; }
            public string AbilityKey { get; init; }
        }

        /// <summary>
        /// 【S11.3】某承诺的 `nodePath` 是否覆盖给定节点。三条匹配规则（与覆盖检查同一口径，
        /// 抽出来是为了让迁移清单不必再抄一份）：
        /// ① 精确命名该节点；② 承诺落在该节点的子节点上；③ 承诺落在祖先**能力**节点上（覆盖整条能力）。
        /// </summary>
        public static bool PromiseCovers(string promisePath, IndexedNode unit, IReadOnlyList<IndexedNode> all)
        {
            if (unit == null || string.IsNullOrWhiteSpace(promisePath) || string.IsNullOrWhiteSpace(unit.Path))
                return false;
            string path = promisePath.Trim();
            if (string.Equals(path, unit.Path, StringComparison.Ordinal)) return true;
            if (path.StartsWith(unit.Path + "/", StringComparison.Ordinal)) return true;
            return unit.Path.StartsWith(path + "/", StringComparison.Ordinal)
                   && (all ?? Array.Empty<IndexedNode>())
                       .Any(n => string.Equals(n.Path, path, StringComparison.Ordinal) && n.Kind == "ability");
        }

        /// <summary>覆盖该节点的全部承诺（空集合＝没有任何承诺，迁移清单据此判 Pending）。</summary>
        public static List<CardExpectationRecord> CoveringExpectations(
            IndexedNode unit, IReadOnlyList<IndexedNode> all, IEnumerable<CardExpectationRecord> promises)
        {
            var hit = new List<CardExpectationRecord>();
            foreach (var p in promises ?? Enumerable.Empty<CardExpectationRecord>())
            {
                if (p == null || string.IsNullOrWhiteSpace(p.NodePath)) continue;
                if (PromiseCovers(p.NodePath, unit, all)) hit.Add(p);
            }
            return hit;
        }

        private static bool IsCovered(IndexedNode unit, IReadOnlyList<IndexedNode> all,
            List<PromiseRef> promises)
        {
            if (promises == null) return false;
            foreach (var p in promises)
                if (PromiseCovers(p.Path, unit, all)) return true;
            return false;
        }

        /// <summary>
        /// 受管范围自身校验：非空、状态合法、卡号格式、不重复、卡在索引里存在。
        /// 范围文件是覆盖检查的唯一范围来源，它错了整套覆盖就白算。
        /// </summary>
        public static List<RuleViolation> ValidateManagedScope(
            ManagedScopeDocument doc, ICardAbilityIndex index, string sourceLabel = "规则/受管范围.json")
        {
            var v = new List<RuleViolation>();
            if (doc == null)
            {
                v.Add(Make(null, "document", sourceLabel, "受管范围无法读取或解析为 null"));
                return v;
            }
            if (doc.SchemaVersion != 1)
                v.Add(Make(null, "schemaVersion", sourceLabel, $"必须为 1，实际 {doc.SchemaVersion}"));

            var list = doc.Cards ?? new List<ManagedCardEntry>();
            if (list.Count == 0 && (doc.Nodes?.Count ?? 0) == 0)
            {
                v.Add(Make(null, "cards", sourceLabel,
                    "受管范围为空集合（SCAN.EMPTY）——空扫描不得当作覆盖通过"));
                return v;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                string loc = $"{sourceLabel}#cards[{i}]";
                if (c == null) { v.Add(Make(null, "*", loc, "空记录")); continue; }
                string uid = c.CardUid?.Trim();
                if (string.IsNullOrWhiteSpace(uid))
                {
                    v.Add(Make(null, "cardUid", loc, "cardUid 必填"));
                    continue;
                }
                if (!CardUidPattern.IsMatch(uid))
                    v.Add(Make(uid, "cardUid", loc, $"cardUid 格式非法：{uid}"));
                if (!seen.Add(uid))
                    v.Add(Make(uid, "cardUid", loc, $"cardUid 重复：{uid}"));
                if (string.IsNullOrWhiteSpace(c.Status)
                    || Array.IndexOf(ManagedCardEntry.KnownStatus, c.Status) < 0)
                    v.Add(Make(uid, "status", loc,
                        $"status 必须是 {string.Join("/", ManagedCardEntry.KnownStatus)}，实际「{c.Status}」"));
                if (index != null && !index.CardExists(uid))
                    v.Add(Make(uid, "cardUid", loc, $"索引中不存在该卡：{uid}"));
            }
            var nodeSeen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in doc.Nodes ?? new())
            {
                string key = n?.CardUid + "@" + n?.NodePath;
                if (n == null || string.IsNullOrWhiteSpace(n.CardUid) || string.IsNullOrWhiteSpace(n.NodePath)
                    || !nodeSeen.Add(key))
                    v.Add(Make(key, "nodes", sourceLabel, "节点范围缺身份或重复"));
                else if (index != null && !(index.NodesOf(n.CardUid) ?? Array.Empty<IndexedNode>())
                             .Any(x => x.Path == n.NodePath && IsCoverageUnit(x)))
                    v.Add(Make(key, "nodePath", sourceLabel, "节点范围必须指向真实 ability/mode/cardRule，不能指向 action"));
            }
            return v;
        }

        /// <summary>
        /// 裁定使用检查：`NeedsRuling` 的记录**不能**被当作规则覆盖使用。
        /// `usedAsOverride` 是"本次被引用为规则依据"的 rulingId 集合。
        /// </summary>
        public static List<RuleViolation> ValidateRulingUsage(
            RulingDocument doc, IEnumerable<string> usedAsOverride, string sourceLabel = "规则/裁定记录.json")
        {
            var v = new List<RuleViolation>();
            var map = (doc?.Rulings ?? new List<RulingRecord>())
                .Where(r => r != null && !string.IsNullOrWhiteSpace(r.RulingId))
                .GroupBy(r => r.RulingId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            var used = (usedAsOverride ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            if (used.Count == 0)
            {
                v.Add(Make(null, "usedAsOverride", sourceLabel,
                    "引用集合为空（SCAN.EMPTY）——空扫描不得当作『没有未裁定覆盖』的证据"));
                return v;
            }

            foreach (var id in used)
            {
                if (!map.TryGetValue(id, out var r))
                {
                    v.Add(Make(id, "rulingId", sourceLabel, "引用了不存在的裁定"));
                    continue;
                }
                if (!r.IsConfirmed)
                    v.Add(Make(id, "status", sourceLabel,
                        $"裁定状态为「{r.Status}」，不得作为规则覆盖使用（先取得用户裁定）"));
            }
            return v;
        }

        /// <summary>
        /// 旧审计豁免表适配检查：键必须能解析成 `UID前缀|判据|词`，且理由不得为空。
        /// 不删除旧表，只保证它不是"无范围豁免"。
        /// </summary>
        public static List<RuleViolation> ValidateLegacyExemptions(
            IEnumerable<KeyValuePair<string, string>> table, string tableLabel)
        {
            var v = new List<RuleViolation>();
            var entries = (table ?? Enumerable.Empty<KeyValuePair<string, string>>()).ToList();
            if (entries.Count == 0)
            {
                // 空豁免表本身是合法的（多数审计套件没有例外），不报违规；
                // 但"声明有豁免却解析不出范围"必须报，见下。
                return v;
            }
            foreach (var kv in entries)
            {
                var parsed = LegacyExemptionAdapter.Parse(kv);
                string loc = $"{tableLabel}#{kv.Key}";
                if (parsed == null)
                {
                    v.Add(Make(kv.Key, "key", loc, "豁免键必须是 `UID前缀|判据|词` 三段"));
                    continue;
                }
                if (string.IsNullOrWhiteSpace(parsed.CardPrefix))
                    v.Add(Make(kv.Key, "cardPrefix", loc, "豁免键卡号段为空 —— 无范围豁免不允许"));
                if (string.IsNullOrWhiteSpace(parsed.Criterion))
                    v.Add(Make(kv.Key, "criterion", loc, "豁免键判据段为空"));
                if (string.IsNullOrWhiteSpace(parsed.Reason))
                    v.Add(Make(kv.Key, "reason", loc, "豁免理由为空 —— 例外必须可审计"));
            }
            return v;
        }

        /// <summary>
        /// 【S10.2】场景绑定校验：**每个必要场景都要有真实用例背书，不能靠同套件别的用例补齐**。
        ///
        /// <para>判据分三层，强度递减（这是刻意的，不是遗漏）：</para>
        /// <list type="number">
        /// <item><b>契约级</b>（`EffectContract.RequiredScenarioIds`）——**必须绑定，不许进缺口队列**。
        /// 契约是共享语义，一旦允许豁免，所有卡都会沾光。</item>
        /// <item><b>受管卡的承诺场景**——要么绑定，要么进 `规则/场景缺口.json`（带 reason＋owner），
        /// 进队列的进 <paramref name="queue"/> 供交付时逐条列。</item>
        /// <item><b>非受管卡**——不进违规（迁移是分批的），但仍计入 queue 以便排期。</item>
        /// </list>
        ///
        /// <para>反向判据（防"永久豁免"）：缺口条目所指的场景**一旦已被绑定就必须删掉**，
        /// 否则报违规；缺口里指向不存在场景的孤立条目也报违规。</para>
        /// </summary>
        public static List<RuleViolation> ValidateScenarioBindings(
            ExpectationDocument expectations,
            IEnumerable<EffectContractDescriptor> contracts,
            ManagedScopeDocument scope,
            IEnumerable<ScenarioBindingEntry> bindings,
            ScenarioGapDocument gaps,
            out List<string> queue)
        {
            var v = new List<RuleViolation>();
            queue = new List<string>();

            var bound = new HashSet<string>(StringComparer.Ordinal);
            var bindingCount = 0;
            foreach (var b in bindings ?? Enumerable.Empty<ScenarioBindingEntry>())
            {
                if (string.IsNullOrWhiteSpace(b?.ScenarioId)) continue;
                bound.Add(b.ScenarioId.Trim());
                bindingCount++;
                if (string.IsNullOrWhiteSpace(b.Suite) || string.IsNullOrWhiteSpace(b.Method))
                    v.Add(Make(b.ScenarioId, "binding", "生成/scenario-bindings.json",
                        "绑定条目缺套件名或用例名"));
            }
            if (bindingCount == 0)
            {
                // 空扫描：没有绑定不等于"没有场景需要证据"
                v.Add(Make(null, "bindings", "生成/scenario-bindings.json",
                    "场景绑定为空（SCAN.EMPTY）——没有任何用例声明 [Scenario]，证据无从成立"));
                return v;
            }

            var gapById = new Dictionary<string, ScenarioGapEntry>(StringComparer.Ordinal);
            foreach (var g in gaps?.Entries ?? new List<ScenarioGapEntry>())
            {
                if (string.IsNullOrWhiteSpace(g?.ScenarioId))
                {
                    v.Add(Make(null, "entries", RuleManagementStore.ScenarioGapsResPath, "缺口条目缺 scenarioId"));
                    continue;
                }
                string id = g.ScenarioId.Trim();
                if (gapById.ContainsKey(id))
                {
                    v.Add(Make(id, "entries", RuleManagementStore.ScenarioGapsResPath, "缺口条目重复"));
                    continue;
                }
                gapById[id] = g;
                if (bound.Contains(id))
                    v.Add(Make(id, "entries", RuleManagementStore.ScenarioGapsResPath,
                        "该场景已有用例绑定，缺口条目必须删除（陈旧豁免会让真缺口与已完成混在一起）"));
                if (string.IsNullOrWhiteSpace(g.Reason))
                    v.Add(Make(id, "reason", RuleManagementStore.ScenarioGapsResPath, "缺口条目必须写原因"));
                if (string.IsNullOrWhiteSpace(g.Owner))
                    v.Add(Make(id, "owner", RuleManagementStore.ScenarioGapsResPath, "缺口条目必须写认领批次／工单"));
            }

            var referenced = new HashSet<string>(StringComparer.Ordinal);

            // ① 契约级：必须绑定
            foreach (var c in contracts ?? Enumerable.Empty<EffectContractDescriptor>())
            {
                foreach (var s in c.RequiredScenarioIds ?? new List<string>())
                {
                    if (string.IsNullOrWhiteSpace(s)) continue;
                    referenced.Add(s);
                    if (!bound.Contains(s))
                        v.Add(Make(c.ContractId, "requiredScenarioIds", "EffectContractRegistry",
                            $"契约必要场景 {s} 没有被任何用例声明（[Scenario]）——契约不许进缺口队列"));
                }
            }

            // ② 卡级承诺：受管卡要么绑定、要么入队列
            var managed = new HashSet<string>(
                (scope?.Cards ?? new List<ManagedCardEntry>())
                    .Where(c => c != null && c.IsManaged && !string.IsNullOrWhiteSpace(c.CardUid))
                    .Select(c => c.CardUid.Trim()),
                StringComparer.Ordinal);

            foreach (var e in expectations?.Expectations ?? new List<CardExpectationRecord>())
            {
                string card = e?.CardUid?.Trim();
                foreach (var s in e?.RequiredScenarios ?? new List<string>())
                {
                    if (string.IsNullOrWhiteSpace(s)) continue;
                    referenced.Add(s);
                    if (bound.Contains(s)) continue;

                    if (gapById.ContainsKey(s))
                    {
                        queue.Add($"{s}（{card}，已入缺口队列：{gapById[s].Owner}）");
                        continue;
                    }
                    if (managed.Contains(card))
                        v.Add(Make(e.ExpectationId, "requiredScenarios", "规则/卡片验收承诺.json",
                            $"受管卡的场景 {s} 既没有用例绑定、也不在场景缺口队列里"));
                    else
                        queue.Add($"{s}（{card}，未迁移卡，未绑定）");
                }
            }

            // ③ 孤立缺口（指向没人引用的场景）——多半是改名后忘了清
            foreach (var kv in gapById)
            {
                if (!referenced.Contains(kv.Key))
                    v.Add(Make(kv.Key, "entries", RuleManagementStore.ScenarioGapsResPath,
                        "缺口条目指向的场景没有被任何契约或承诺引用（孤立豁免）"));
            }
            return v;
        }

        private static RuleViolation Make(string id, string field, string loc, string msg)
            => new() { RecordId = id, Field = field, Location = loc, Message = msg };
    }
}
