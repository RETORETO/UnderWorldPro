using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Script.Data.Effects.Contracts
{
    /// <summary>
    /// `规则/裁定记录.json` 的文件级结构（schemaVersion=1）。
    /// 字段名与 JSON 一一对应；`System.Text.Json` 反序列化用 `PropertyNameCaseInsensitive`。
    /// </summary>
    public sealed class RulingDocument
    {
        public int SchemaVersion { get; set; }
        public string Note { get; set; }
        public List<RulingRecord> Rulings { get; set; } = new();
    }

    /// <summary>
    /// 一条人工裁定。**decision 保存用户答复原文**，不摘编、不改写；
    /// 可执行的规范化说法放 <see cref="DecisionNormalized"/>，但不得改变原意。
    /// </summary>
    public sealed class RulingRecord
    {
        public string RulingId { get; set; }
        public string Decision { get; set; }
        public string DecisionNormalized { get; set; }
        public RulingScope Scope { get; set; }
        public string SourceDocument { get; set; }
        public string SourceAnchor { get; set; }
        /// <summary>Confirmed / NeedsRuling。NeedsRuling 只表示问题已登记，**不得用于覆盖实现**。</summary>
        public string Status { get; set; }
        public string StatusReason { get; set; }
        public List<string> Supersedes { get; set; } = new();

        public bool IsConfirmed => string.Equals(Status, "Confirmed", StringComparison.Ordinal);
        public bool IsNeedsRuling => string.Equals(Status, "NeedsRuling", StringComparison.Ordinal);
    }

    /// <summary>
    /// 裁定作用域。`kind=Card` 要有 cardUid，`kind=Effect` 要有 effectId，
    /// `kind=Global` 必须有 affectedCards（否则等于"无范围豁免"，不允许）。
    /// </summary>
    public sealed class RulingScope
    {
        public string Kind { get; set; }
        public string CardUid { get; set; }
        public string EffectId { get; set; }
        public string Branch { get; set; }
        public List<string> AffectedCards { get; set; } = new();
        public List<string> ForbiddenChanges { get; set; } = new();

        public static readonly string[] KnownKinds = { "Card", "Effect", "Branch", "Global" };
    }

    /// <summary>
    /// 真实索引里的一个节点（能力／模式／动作／卡级规则）。
    /// **`Path` 是卡内相对路径**（`Effects/<id>/Actions/1`），与承诺的 `nodePath` 同一口径；
    /// 没有它，校验只能退化成"能力 ID 存在"，指错分支也算有承诺（F04）。
    /// </summary>
    public sealed class IndexedNode
    {
        public string CardUid { get; init; }
        public string Path { get; init; }
        /// <summary>ability / mode / action / cardRule。</summary>
        public string Kind { get; init; }
        /// <summary>该节点归属的能力标识（EffectId 或 cardRuleKey）。</summary>
        public string AbilityKey { get; init; }
        public string ParentPath { get; init; }
    }

    /// <summary>
    /// `规则/受管范围.json`：**受管迁移范围**独立于"实际填了哪些承诺"。
    /// 覆盖检查必须按这个清单走，否则删光某张卡的承诺，待覆盖范围也跟着缩小（F04）。
    /// `status=Pending` 表示"已知但尚未迁移"，只计数、不判违规——不允许为了凑绿假填 Confirmed。
    /// </summary>
    public sealed class ManagedScopeDocument
    {
        public int SchemaVersion { get; set; }
        public string Note { get; set; }
        public List<ManagedCardEntry> Cards { get; set; } = new();
        public AdmissionConfiguration Admission { get; set; }
        public List<ManagedNodeEntry> Nodes { get; set; } = new();
    }

    public sealed class AdmissionConfiguration
    {
        public string ActivationCommit { get; set; }
    }

    public sealed class ManagedNodeEntry
    {
        public string CardUid { get; set; }
        public string NodePath { get; set; }
        public string Note { get; set; }
    }

    public sealed class AdmissionUnit
    {
        public string NodeId { get; set; }
        public List<string> ExpectationIds { get; set; } = new();
        public List<string> ContractIds { get; set; } = new();
        public List<string> RequiredScenarios { get; set; } = new();
        public List<string> Errors { get; set; } = new();
    }

    public sealed class ManagedCardEntry
    {
        public string CardUid { get; set; }
        public string Status { get; set; }
        public string Note { get; set; }

        public static readonly string[] KnownStatus = { "Managed", "Pending" };
        public bool IsManaged => string.Equals(Status, "Managed", StringComparison.Ordinal);
    }

    /// <summary>`规则/卡片验收承诺.json` 的文件级结构。</summary>
    public sealed class ExpectationDocument
    {
        public int SchemaVersion { get; set; }
        public string Note { get; set; }
        public List<CardExpectationRecord> Expectations { get; set; } = new();
    }

    /// <summary>
    /// 一条卡级独立语义承诺。只写"对外承诺什么"，不复制 EffectData 字段。
    /// </summary>
    public sealed class CardExpectationRecord
    {
        public string ExpectationId { get; set; }
        public string CardUid { get; set; }
        public string EffectId { get; set; }
        /// <summary>卡级规则（构筑限制／额外费用等）无独立 EffectId 时使用。</summary>
        public string CardRuleKey { get; set; }
        public string NodePath { get; set; }
        public List<string> ContractIds { get; set; } = new();
        public List<string> SemanticClaims { get; set; } = new();
        public List<string> SourceRefs { get; set; } = new();
        public List<string> RequiredScenarios { get; set; } = new();
        /// <summary>Confirmed / NeedsRuling。</summary>
        public string DecisionStatus { get; set; }

        public bool IsConfirmed => string.Equals(DecisionStatus, "Confirmed", StringComparison.Ordinal);

        /// <summary>该承诺覆盖的能力标识：EffectId，缺省用 cardRuleKey。</summary>
        public string AbilityKey
            => !string.IsNullOrWhiteSpace(EffectId) ? EffectId : CardRuleKey;
    }

    /// <summary>
    /// 【S10.2】场景绑定条目：某个场景 ID 由哪个套件的哪条用例证明。
    /// 由 `[Scenario]` 反射导出（`生成/scenario-bindings.json`），**不是**手写登记。
    /// 放在 Contracts 里是为了让校验器不依赖 `Script.Tests`（测试层引用契约层，不能反过来）。
    /// </summary>
    public sealed class ScenarioBindingEntry
    {
        public string ScenarioId { get; set; }
        public string AdmissionProfile { get; set; }
        public string Suite { get; set; }
        public string Method { get; set; }
    }

    /// <summary>
    /// 【S10.2】场景缺口条目：**已确认但尚未被任何用例证明**的必要场景（迁移债务）。
    /// 这是"队列"，不是"豁免"：一旦该场景被 `[Scenario]` 绑定，本条必须删掉，否则校验判红
    /// （陈旧豁免比缺证据更危险——它会让已完成的工作看起来还没做，或反之掩盖真缺口）。
    /// </summary>
    public sealed class ScenarioGapEntry
    {
        public string ScenarioId { get; set; }
        public string CardUid { get; set; }
        public string Reason { get; set; }
        /// <summary>认领批次／工单（必须有，否则无从追问）</summary>
        public string Owner { get; set; }
    }

    /// <summary>`规则/场景缺口.json` 的文件级结构。</summary>
    public sealed class ScenarioGapDocument
    {
        public int SchemaVersion { get; set; }
        public string Note { get; set; }
        public List<ScenarioGapEntry> Entries { get; set; } = new();
    }

    /// <summary>
    /// 读取人工输入文件（`规则/*.json`）。只读、不做缓存副作用：校验与导出必须拿到**当次磁盘内容**，
    /// 缓存会让"改了文件但门禁仍绿"这种假绿变得可能。
    /// </summary>
    public static class RuleManagementStore
    {
        public const string RulingsResPath = "res://规则/裁定记录.json";
        public const string ExpectationsResPath = "res://规则/卡片验收承诺.json";
        public const string ManagedScopeResPath = "res://规则/受管范围.json";
        public const string ScenarioGapsResPath = "res://规则/场景缺口.json";

        private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };

        /// <summary>读原始文本；文件不存在返回 null 并给出 error。</summary>
        public static string ReadText(string resPath, out string error)
        {
            error = null;
            try
            {
                if (FileAccess.FileExists(resPath)) return FileAccess.GetFileAsString(resPath);
                string abs = ProjectSettings.GlobalizePath(resPath);
                if (System.IO.File.Exists(abs)) return System.IO.File.ReadAllText(abs);
                error = $"文件不存在：{resPath}（解析绝对路径 {abs}）";
                return null;
            }
            catch (Exception e)
            {
                error = $"读取失败：{resPath} → {e.Message}";
                return null;
            }
        }

        public static RulingDocument LoadRulings(out string error)
        {
            string text = ReadText(RulingsResPath, out error);
            if (text == null) return null;
            try
            {
                var doc = System.Text.Json.JsonSerializer.Deserialize<RulingDocument>(text, JsonOptions);
                if (doc == null) error = $"反序列化得到 null：{RulingsResPath}";
                return doc;
            }
            catch (System.Text.Json.JsonException e)
            {
                error = $"JSON 解析失败：{RulingsResPath} → {e.Message}";
                return null;
            }
        }

        public static ExpectationDocument LoadExpectations(out string error)
        {
            string text = ReadText(ExpectationsResPath, out error);
            if (text == null) return null;
            try
            {
                var doc = System.Text.Json.JsonSerializer.Deserialize<ExpectationDocument>(text, JsonOptions);
                if (doc == null) error = $"反序列化得到 null：{ExpectationsResPath}";
                return doc;
            }
            catch (System.Text.Json.JsonException e)
            {
                error = $"JSON 解析失败：{ExpectationsResPath} → {e.Message}";
                return null;
            }
        }

        /// <summary>受管迁移范围。缺失／解析失败返回 null，调用方必须判为**无法做覆盖检查**。</summary>
        public static ManagedScopeDocument LoadManagedScope(out string error)
        {
            string text = ReadText(ManagedScopeResPath, out error);
            if (text == null) return null;
            try
            {
                var doc = System.Text.Json.JsonSerializer.Deserialize<ManagedScopeDocument>(text, JsonOptions);
                if (doc == null) error = $"反序列化得到 null：{ManagedScopeResPath}";
                return doc;
            }
            catch (System.Text.Json.JsonException e)
            {
                error = $"JSON 解析失败：{ManagedScopeResPath} → {e.Message}";
                return null;
            }
        }

        /// <summary>
        /// 【S10.2】场景缺口队列（`规则/场景缺口.json`）。
        /// 文件**允许不存在**（= 没有已确认的缺口），此时返回空文档而不是 null：
        /// 与"受管范围缺失就无法做覆盖检查"不同，缺口缺失只意味着队列为空。
        /// 但文件存在却解析失败 ⇒ 返回 null 并带 error，调用方必须判红（不能把坏文件当空队列）。
        /// </summary>
        public static ScenarioGapDocument LoadScenarioGaps(out string error)
        {
            error = null;
            string text = ReadText(ScenarioGapsResPath, out string readError);
            if (text == null)
            {
                if (!string.IsNullOrEmpty(readError)) error = readError;   // 只有真错误才报，缺文件不算
                return new ScenarioGapDocument { SchemaVersion = 1, Entries = new List<ScenarioGapEntry>() };
            }
            try
            {
                var doc = System.Text.Json.JsonSerializer.Deserialize<ScenarioGapDocument>(text, JsonOptions);
                if (doc == null) error = $"反序列化得到 null：{ScenarioGapsResPath}";
                return doc;
            }
            catch (System.Text.Json.JsonException e)
            {
                error = $"JSON 解析失败：{ScenarioGapsResPath} → {e.Message}";
                return null;
            }
        }
    }

    /// <summary>
    /// 真实能力索引的抽象。S01 只做 schema／引用自洽校验，索引可注入（测试用桩）；
    /// S02 改为"注册后真对象导出"的实现，`check` 必须用真索引，不能用源码正则冒充能力全集。
    /// </summary>
    public interface ICardAbilityIndex
    {
        bool CardExists(string cardUid);
        /// <summary>该卡的全部能力标识（EffectId 或卡级 ruleKey）。</summary>
        IReadOnlyList<string> AbilityKeysOf(string cardUid);
        /// <summary>
        /// 该卡的真实节点（能力／模式／动作／卡级规则），含卡内相对路径与父子关系。
        /// **返回空集合表示"这个实现不提供路径信息"**，校验器会据此拒绝验证 `nodePath`
        /// （不允许"没有路径信息 ⇒ 跳过校验 ⇒ 通过"）。
        /// </summary>
        IReadOnlyList<IndexedNode> NodesOf(string cardUid);
        /// <summary>本批需要做"覆盖检查"的卡；空集合＝不做覆盖检查（不允许静默通过，调用方须显式）。</summary>
        IReadOnlyList<string> ScopedCards { get; }
    }

    /// <summary>
    /// 旧审计表豁免（`Dictionary&lt;string,string&gt;`，键＝`UID前缀|判据|词`，值＝理由）的**稳定引用适配**。
    ///
    /// <para>**不删除旧表**：那些表是历史例外的来源，删掉就再也说不清"为什么这张卡不算差异"。
    /// 这里只把字符串键解析成结构化引用，供新体系引用；旧表本身继续由原审计套件消费。</para>
    /// </summary>
    public sealed class LegacyExemptionRef
    {
        public string RawKey { get; init; }
        public string CardPrefix { get; init; }
        public string Criterion { get; init; }
        public string Word { get; init; }
        public string Reason { get; init; }
    }

    public static class LegacyExemptionAdapter
    {
        /// <summary>键必须是三段；解析失败返回 null（调用方据此报违规，而不是静默跳过）。</summary>
        public static LegacyExemptionRef Parse(KeyValuePair<string, string> entry)
        {
            string key = entry.Key ?? "";
            var parts = key.Split('|');
            if (parts.Length != 3) return null;
            return new LegacyExemptionRef
            {
                RawKey = key,
                CardPrefix = parts[0]?.Trim(),
                Criterion = parts[1]?.Trim(),
                Word = parts[2]?.Trim(),
                Reason = entry.Value,
            };
        }
    }
}
