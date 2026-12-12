using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Cards.Effects;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;

namespace Script.Tests
{
    /// <summary>一个能力节点（效果／模式／动作／卡级规则／卡面印刷值）。节点标识用**真实结构路径**。</summary>
    public sealed class AbilityNode
    {
        public string NodeId { get; set; }        // `<cardUid>@<nodePath>`
        public string CardUid { get; set; }
        public string Kind { get; set; }          // ability / mode / action / cardRule / card
        /// <summary>来源：player / council / synthetic。秘社能力也必须进索引（F05）。</summary>
        public string Source { get; set; } = "player";
        public string EffectId { get; set; }
        public string CardRuleKey { get; set; }
        public string NodePath { get; set; }
        public string ParentNode { get; set; }
        public string Timing { get; set; }
        public List<string> Verbs { get; set; } = new();
        public List<string> Fields { get; set; } = new();
        public List<string> ContractIds { get; set; } = new();
        public string Fingerprint { get; set; }
        public string AnonymousPredecessorPath { get; set; }
        public string AnonymousPredecessorFingerprint { get; set; }
        public string ResourcePath { get; set; }
        public bool Registered { get; set; }
        public string Note { get; set; }
    }

    /// <summary>导出失败项。**不静默跳过**：加载不出来就是失败，必须出现在产物里。</summary>
    public sealed class AbilityExportFailure
    {
        public string ResourcePath { get; set; }
        public string Reason { get; set; }
    }

    public sealed class AbilityExportResult
    {
        public List<AbilityNode> Nodes { get; set; } = new();
        public Dictionary<string, string> RegistrationOwners { get; set; } = new(StringComparer.Ordinal);
        public List<AbilityExportFailure> Failures { get; set; } = new();
        public List<string> Packages { get; set; } = new();
        public Dictionary<string, int> CardsByPackage { get; set; } = new(StringComparer.Ordinal);
        public int CardsLoaded { get; set; }
        public int CardsWithoutAbility { get; set; }
        /// <summary>秘社卡（`Cards/Data/CouncilCards/*`）：能力在资源构造函数内装配，没有独立注册表。</summary>
        public List<string> CouncilPackages { get; set; } = new();
        public Dictionary<string, int> CouncilCardsByPackage { get; set; } = new(StringComparer.Ordinal);
        public int CouncilCardsLoaded { get; set; }
        public int CouncilCardsWithoutAbility { get; set; }
        /// <summary>未被识别结构的卡（没有效果脚本也没有卡级规则）：进入 Unknown 清单，不当作"能力为零"。</summary>
        public List<string> UnknownCards { get; set; } = new();
        /// <summary>
        /// 转变面资源（`ZHBH005_…tres` 这类 `ZH` 前缀）**不按独立卡计数**：它们与主卡同号，
        /// 只由 `CardTemplateLookup.ResolveAlternateForm` 使用，不经卡索引（与 `CardIndexBuilder` 口径一致）。
        /// 但**跳过必须可见**——静默少 4 张卡和"卡池就这么大"在外观上没有区别。
        /// </summary>
        public List<string> AlternateFormsSkipped { get; set; } = new();
        /// <summary>U02：印刷费用超过 20 的真实资源 ⇒ JC083 门槛待更新事项（并使该卡范围证据失效）。</summary>
        public List<string> CostOver20Queue { get; set; } = new();
        public int CostMin { get; set; } = int.MaxValue;
        public int CostMax { get; set; } = int.MinValue;

        public IEnumerable<AbilityNode> Abilities => Nodes.Where(n => n.Kind == "ability");
    }

    /// <summary>
    /// 【S02】真实对象导出：调用 `AllEffects.RegisterAll()` ＋ `CardEffectFactory.EnsureEffects`，
    /// 递归展开普通能力、Modes、GrantedAbility、FormChange.Effects 与卡级规则。
    ///
    /// <para>**这不是源码正则**：能力来自注册后对象。也**不是卡片语义的第二次声明**：只输出结构事实
    /// （字段名／动词／路径／指纹），卡名与卡文仍以 `.tres` 为唯一事实源，故此处不抄卡名与整段卡文。</para>
    ///
    /// <para>**确定性**：所有集合按序数排序，产物中**不写时间戳**——两次相同输入重建必须逐字节相同，
    /// 否则"生成物是否陈旧"这件事就无法判断。</para>
    /// </summary>
    public static class AbilityNodeExporter
    {
        // 历史基线用当前导出器观测。最早的启用基线还没有该描述符常量。
        private const string CouncilDeckRestrictionContractId = "DECK.COUNCIL_RESTRICTION";

        // Baseline observation also loads this exporter against older EffectData types.
        private const string FormerAnonymousOrdinalField = "FormerAnonymousOrdinal";
        private static readonly System.Reflection.PropertyInfo FormerAnonymousOrdinalProperty =
            typeof(EffectData).GetProperty(FormerAnonymousOrdinalField);
        public const string PlayerCardsRoot = "res://Cards/Data/PlayerCards";
        public const string CouncilCardsRoot = "res://Cards/Data/CouncilCards";

        private static readonly string[] PackOrderHint = { "JC", "XQ", "XG", "LC", "JZ", "WM", "BQ", "CQ", "DQ" };

        /// <summary>需要玩家选择的动词（用于 CHOICE.PROTOCOL／SETTLEMENT.LIFECYCLE 的**特征**判断，不是语义判定）。</summary>
        private static readonly HashSet<string> ChoiceVerbs = new(StringComparer.Ordinal)
        {
            "Search", "Inspect", "RevealTopAndTakeIfCostIs", "SelectCounter", "SacrificeSelfOptional",
            "LookAtTopAndChoose", "Discard", "ChooseNumber", "ReattachTarget", "DestroyLowestCostCharacter",
        };

        public static AbilityExportResult ExportAll()
        {
            // 与运行时一致：先注册全部构建器，再逐卡 EnsureEffects。顺序不能反（注册表为空时 EnsureEffects 会告警且不注入）。
            AllEffects.RegisterAll();

            var result = new AbilityExportResult();
            string[] dirs = DirAccess.GetDirectoriesAt(PlayerCardsRoot);
            var packages = (dirs ?? Array.Empty<string>())
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .OrderBy(PackOrder)
                .ThenBy(d => d, StringComparer.Ordinal)
                .ToList();
            if (packages.Count == 0)
            {
                result.Failures.Add(new AbilityExportFailure
                {
                    ResourcePath = PlayerCardsRoot,
                    Reason = "卡包目录为空——空扫描不得当作导出成功",
                });
                return result;
            }

            foreach (var pkg in packages)
            {
                result.Packages.Add(pkg);
                string dir = $"{PlayerCardsRoot}/{pkg}/";
                string[] files = DirAccess.GetFilesAt(dir);
                var tres = (files ?? Array.Empty<string>())
                    .Where(f => !string.IsNullOrEmpty(f) && f.EndsWith(".tres", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.Ordinal)
                    .ToList();
                result.CardsByPackage[pkg] = tres.Count;

                foreach (var f in tres)
                {
                    string path = dir + f;
                    ExportOneCard(pkg, f, path, result);
                }
            }

            ExportAllCouncils(result);

            result.Nodes.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.CardUid, b.CardUid);
                return c != 0 ? c : string.CompareOrdinal(a.NodeId, b.NodeId);
            });
            result.Failures.Sort((a, b) => string.CompareOrdinal(a.ResourcePath, b.ResourcePath));
            result.UnknownCards.Sort(StringComparer.Ordinal);
            result.AlternateFormsSkipped.Sort(StringComparer.Ordinal);
            result.CostOver20Queue.Sort(StringComparer.Ordinal);
            if (result.CostMin == int.MaxValue) result.CostMin = 0;
            if (result.CostMax == int.MinValue) result.CostMax = 0;
            return result;
        }

        /// <summary>导出单卡。`uid` 取文件名前缀（`JC001_xxx.tres` → `JC001`），不是能力索引。</summary>
        public static void ExportOneCard(string pkg, string file, string resourcePath, AbilityExportResult result)
        {
            bool isAlternate = file.StartsWith("ZH", StringComparison.OrdinalIgnoreCase)
                && file.Length > 6 && char.IsLetter(file[2]);

            string uid = UidOf(file);
            if (uid == null)
            {
                result.Failures.Add(new AbilityExportFailure
                {
                    ResourcePath = resourcePath,
                    Reason = $"文件名不符合 <包><三位数>_<名称>.tres，无法确定卡号：{file}",
                });
                return;
            }

            // 先判存在：资源缺失是**数据问题**，应当登记成失败并继续导出其余卡；
            // 直接 Load 不存在的路径会让引擎抛 3 条 ERROR，被 `EngineErrorGate` 记成"测试把引擎搞报错"，
            // 掩盖真正的资源缺失。内容损坏仍会走 Load 并真实报错（那时报错正是需要的信号）。
            if (!ResourceLoader.Exists(resourcePath))
            {
                result.Failures.Add(new AbilityExportFailure
                {
                    ResourcePath = resourcePath,
                    Reason = "资源不存在（ResourceLoader.Exists=false）",
                });
                return;
            }

            PlayerCardData tmpl;
            try
            {
                tmpl = ResourceLoader.Load<PlayerCardData>(resourcePath);
            }
            catch (Exception e)
            {
                result.Failures.Add(new AbilityExportFailure
                {
                    ResourcePath = resourcePath,
                    Reason = "ResourceLoader 抛异常：" + e.Message,
                });
                return;
            }
            if (tmpl == null)
            {
                // 构造不出模板＝资源真的不可用。**不静默跳过**（执行包 §6 S02 硬要求）。
                result.Failures.Add(new AbilityExportFailure
                {
                    ResourcePath = resourcePath,
                    Reason = "ResourceLoader 返回 null（资源无法加载）",
                });
                return;
            }

            // 构建器注册键＝模板自身 UID（＝文件主干 `JC061_weijichulitepaixiaozu`），**不是** 5 字符卡号。
            // 用卡号查会把"已实现"全判成未注册（曾据此误记 667 张全未注册）。
            bool registered = CardEffectFactory.IsRegistered(tmpl.UID ?? "");
            // 基线使用同一观察协议，但不覆盖旧游戏代码；旧工厂可没有归属查询 API。
            string owner = typeof(CardEffectFactory).GetMethod("RegistrationOwner")
                ?.Invoke(null, new object[] { tmpl.UID ?? "" }) as string;
            if (!isAlternate && !string.IsNullOrEmpty(owner)) result.RegistrationOwners[uid] = owner;
            if (isAlternate && !registered)
            {
                result.AlternateFormsSkipped.Add($"{file}（{resourcePath}）");
                return;
            }
            CardEffectFactory.EnsureEffects(tmpl);

            // 转变面有独立效果路径，正面仍是卡包与印刷费用统计的计数单元。
            if (isAlternate)
            {
                ExportEffects(result, uid[2..], resourcePath, tmpl, registered);
                return;
            }
            result.CardsLoaded++;

            RecordCost(result, uid, resourcePath, tmpl.Cost);

            int before = result.Nodes.Count;

            // ---- 卡级规则（无独立 EffectId，用 cardRuleKey；路径以 Cards/ 开头，不是 Effects/）----
            if (!string.IsNullOrWhiteSpace(tmpl.UniqueField))
                AddCardRule(result, uid, resourcePath, registered, "UniqueField",
                    "Cards/UniqueField", new List<string> { "UniqueField=" + tmpl.UniqueField },
                    new List<string> { "独有身份：" + tmpl.UniqueField, "同一控制者场上同独有身份至多一张（角色/附属，暗藏者不计）" });
            if (tmpl.CannotBePlayedNormally)
                AddCardRule(result, uid, resourcePath, registered, "CannotBePlayedNormally",
                    "Cards/CannotBePlayedNormally", new List<string>(), new List<string> { "禁止正面打出及付费现身" });
            // 当前观察器也用于固定旧提交；旧资源类型无此字段时视为未声明，不能覆盖基线生产代码。
            string requiredCouncilOrganization = tmpl.GetType().GetProperty("RequiredCouncilOrganization")
                ?.GetValue(tmpl) as string ?? "";
            if (!string.IsNullOrWhiteSpace(requiredCouncilOrganization))
                AddCardRule(result, uid, resourcePath, registered, "RequiredCouncilOrganization",
                    "Cards/RequiredCouncilOrganization", new List<string> { "RequiredCouncilOrganization" },
                    new List<string> { "构筑秘社组织限定：" + requiredCouncilOrganization });
            string requiredCouncilUid = ReadOptionalProperty<string>(tmpl, "RequiredCouncilUid");
            if (!string.IsNullOrWhiteSpace(requiredCouncilUid))
                AddCardRule(result, uid, resourcePath, registered, "RequiredCouncilUid",
                    "Cards/RequiredCouncilUid", new List<string> { requiredCouncilUid },
                    new List<string> { "构筑秘社身份限定：" + requiredCouncilUid });
            if (ReadOptionalProperty<bool>(tmpl, "RequiresCoreLoyalty"))
                AddCardRule(result, uid, resourcePath, registered, "RequiresCoreLoyalty",
                    "Cards/RequiresCoreLoyalty", new List<string> { "RequiresCoreLoyalty" },
                    new List<string> { "核忠诚由本方已有核心区供应" });
            int taskRequiredPower = ReadOptionalProperty<int>(tmpl, "TaskRequiredPower");
            if (taskRequiredPower > 0)
                AddCardRule(result, uid, resourcePath, registered, "TaskRequiredPower",
                    "Cards/TaskRequiredPower", new List<string> { taskRequiredPower.ToString(CultureInfo.InvariantCulture) },
                    new List<string> { "任务地区势力门槛：" + taskRequiredPower.ToString(CultureInfo.InvariantCulture) });
            if (tmpl.UnlimitedDeckCopies)
                AddCardRule(result, uid, resourcePath, registered, "UnlimitedDeckCopies",
                    "Cards/UnlimitedDeckCopies", new List<string>(), new List<string> { "构筑：同名张数不受限" });
            if (tmpl.PlayableFromGraveyard)
                AddCardRule(result, uid, resourcePath, registered, "PlayableFromGraveyard",
                    "Cards/PlayableFromGraveyard", new List<string>(), new List<string> { "可从墓地打出" });
            if (tmpl.ExtraCost != null && tmpl.ExtraCost.Kind != ExtraCostKind.None)
            {
                var extraCostNotes = new List<string> { "额外费用：" + tmpl.ExtraCost.Kind };
                if (tmpl.ExtraCost.TapIncludesAttachments)
                    extraCostNotes.Add($"本方未横置的正面{tmpl.ExtraCost.TapSubCategory}，含地区中的同子类别附属");
                AddCardRule(result, uid, resourcePath, registered, "ExtraCost",
                    "Cards/ExtraCost", new List<string> { "ExtraCost" },
                    extraCostNotes);
            }
            if (tmpl.SecretPlan)
                AddCardRule(result, uid, resourcePath, registered, "SecretPlan",
                    "Cards/SecretPlan", new List<string>(), new List<string> { "打出时可选秘密打出" });
            // 【F05】JC082 等卡的"打出二选一"是真实行为，必须成节点；否则它既不在索引、也不在影响图里。
            if (tmpl.PlayChoice)
                AddCardRule(result, uid, resourcePath, registered, "PlayChoice",
                    "Cards/PlayChoice", new List<string> { "PlayChoice" },
                    new List<string> { "打出时在正面／秘密等选项里二选一" });

            // 【F06】卡面印刷值单独成 `card` 节点：改费用这类"不在 EffectData 里"的声明也必须能归因到该卡。
            // 用 `card` 而不是 `cardRule`：它是**被承诺覆盖的对象**之外的印刷事实，不该给受管卡凭空加覆盖义务。
            var printedFields = new List<string> { "Cost=" + tmpl.Cost.ToString(CultureInfo.InvariantCulture) };
            if (tmpl.Effects != null)
            {
                foreach (string text in tmpl.Effects)
                    printedFields.AddRange(AdmissionProfiles(text).Select(profile => "PrintedProfile=" + profile));
            }
            AddCardValueNode(result, uid, resourcePath, registered, "Cost", printedFields, tmpl.Cost);

            ExportEffects(result, uid, resourcePath, tmpl, registered);

            if (result.Nodes.Count == before)
            {
                result.CardsWithoutAbility++;
                result.UnknownCards.Add($"{uid}（{resourcePath}）");
            }
        }

        // Only established, unqualified card-text patterns. A broader or different wording
        // still needs human interpretation in the existing card admission process.
        private static readonly (string Name, Regex Wording)[] AdmissionWordings =
        {
            ("TURN_INSTANCE_LIMIT", new Regex(@"该能力(?:只能在准备步骤发动且)?每回合只能(?:发动|使用|触发)一次")),
            ("DESTROYED_AREA_FAME", new Regex(@"持续[：:]若位于已毁灭的地区[^。！？；;]*获得[^。！？；;]*声望")),
            ("AREA_ARRIVAL_REVEAL", new Regex(@"(?:强制)?触发[：:]\s*(?:每)?当[^。！？；;，,]*进入"
                                              + @"(?:本|该|此|一个|另一个|任意|某个|[^。！？；;，,：:]{1,16}的)?地区时[，,]")),
            // 【JZ-A01·2026-11-24】来源区打出：`declared` 侧是数据驱动（看 `PlayPermissionZone` 字段），
            // 卡文侧仍需一条**许可**写法，否则"能力凭空多出一个来源区"就无法被发现。两种既有写法：
            //  ①「你可以从墓地/封印区/资产区中（正面）打出…」（CQ014 / JZ052 / WM086 / XG018）
            //  ②「你可以如同其在手上一样将其（正面）打出」（JZ063 噬想兽的封印区自许可）
            // 刻意要求「可以」：BH044「**只能**从墓地中打出」是印刷 `PlayableFromGraveyard` 的
            // **限制**语义（卡本身只能从墓地打出），不是给别的牌开来源区，不能算进这条档案。
            ("SOURCE_ZONE_PLAY", new Regex(@"可以[^。！？；;]{0,12}从(?:本方)?(?:墓地|封印区|资产区|牌库)中?(?:正面)?打出"
                                           + @"|如同其在(?:手|手上|手中)一样[^。！？；;]*打出")),
        };

        private static IEnumerable<string> AdmissionProfiles(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) yield break;
            foreach (var (name, wording) in AdmissionWordings)
            {
                foreach (Match _ in wording.Matches(text))
                    yield return name;
            }
        }

        private static void ExportEffects(AbilityExportResult result, string uid, string resourcePath,
            PlayerCardData tmpl, bool registered)
        {
            // ---- 效果能力 ----
            if (tmpl.EffectDataList != null)
            {
                // 卡内重复 EffectId：路径必须仍能区分（否则 nodeId 撞车，后续所有"这条能力"都指不清）
                var usedPaths = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < tmpl.EffectDataList.Count; i++)
                {
                    var e = tmpl.EffectDataList[i];
                    if (e == null) continue;
                    string id = string.IsNullOrWhiteSpace(e.EffectId) ? $"<无ID>#{i}" : e.EffectId;
                    string path = $"Effects/{id}";
                    if (!usedPaths.Add(path))
                    {
                        path = $"Effects/{id}#{i}";
                        usedPaths.Add(path);
                    }
                    WalkEffect(result, uid, e, path, null, resourcePath, registered);
                }
            }
        }

        /// <summary>记录印刷费用范围；>20 进 U02 待更新队列（不改任何卡的费用或选数默认）。</summary>
        public static void RecordCost(AbilityExportResult r, string uid, string resourcePath, int cost)
        {
            if (r == null || cost < 0) return;
            if (cost < r.CostMin) r.CostMin = cost;
            if (cost > r.CostMax) r.CostMax = cost;
            if (cost > 20)
                r.CostOver20Queue.Add($"{uid}（{resourcePath}，印刷费用 {cost}）");
        }

        /// <summary>
        /// 合成探针：**不落盘、不改真实资源**，只用来验证导出器的结构分支
        /// （循环引用、卡内重复 EffectId、费用&gt;20 的提示分支）。
        /// 它产出的节点**不得**被当作真实卡的能力证据。
        /// </summary>
        public static AbilityExportResult ExportSynthetic(string uid, IEnumerable<EffectData> effects, int cost = -1)
        {
            var r = new AbilityExportResult();
            r.Packages.Add("SYNTHETIC");
            r.CardsByPackage["SYNTHETIC"] = 1;
            r.CardsLoaded = 1;
            string res = "res://<synthetic>/" + uid;
            RecordCost(r, uid, res, cost);

            // 印刷费用也走同一条 `card` 节点（费用变化的指纹由它承担，见 F06）
            if (cost >= 0)
                AddCardValueNode(r, uid, res, true, "Cost",
                    new List<string> { "Cost=" + cost.ToString(CultureInfo.InvariantCulture) }, cost);

            var used = new HashSet<string>(StringComparer.Ordinal);
            int i = 0;
            foreach (var e in effects ?? Enumerable.Empty<EffectData>())
            {
                if (e == null) { i++; continue; }
                string id = string.IsNullOrWhiteSpace(e.EffectId) ? $"<无ID>#{i}" : e.EffectId;
                string path = $"Effects/{id}";
                if (!used.Add(path)) { path = $"Effects/{id}#{i}"; used.Add(path); }
                WalkEffect(r, uid, e, path, null, res, true);
                i++;
            }

            foreach (var n in r.Nodes) n.Source = "synthetic";
            r.Nodes.Sort((a, b) => string.CompareOrdinal(a.NodeId, b.NodeId));
            if (r.CostMin == int.MaxValue) r.CostMin = 0;
            if (r.CostMax == int.MinValue) r.CostMax = 0;
            return r;
        }

        private static void AddCardRule(AbilityExportResult r, string uid, string resourcePath, bool registered,
            string ruleKey, string path, List<string> fields, List<string> claims)
        {
            var node = new AbilityNode
            {
                CardUid = uid,
                Kind = "cardRule",
                CardRuleKey = ruleKey,
                NodePath = path,
                NodeId = uid + "@" + path,
                ResourcePath = resourcePath,
                Registered = registered,
                Fields = fields,
                ContractIds = ruleKey is "RequiredCouncilOrganization" or "RequiredCouncilUid"
                    ? new List<string> { CouncilDeckRestrictionContractId } : new List<string>(),
                Note = string.Join("；", claims),
            };
            node.Fingerprint = Fingerprint("cardRule", ruleKey, claims);
            r.Nodes.Add(node);
        }

        /// <summary>卡面印刷值节点（kind=card）：不参与覆盖义务，但指纹必须能反映数值变化（F06）。</summary>
        private static void AddCardValueNode(AbilityExportResult r, string uid, string resourcePath,
            bool registered, string key, List<string> fields, params object[] values)
        {
            var node = new AbilityNode
            {
                CardUid = uid,
                Kind = "card",
                CardRuleKey = key,
                NodePath = "Cards/" + key,
                NodeId = uid + "@Cards/" + key,
                ResourcePath = resourcePath,
                Registered = registered,
                Fields = fields,
                Note = "卡面印刷值（不是能力，不参与覆盖义务；改动会影响该卡的指纹）",
            };
            var parts = new List<object> { "card", key };
            parts.AddRange(values ?? Array.Empty<object>());
            node.Fingerprint = Fingerprint(parts.ToArray());
            r.Nodes.Add(node);
        }

        // ───────────────────────── 秘社卡 ─────────────────────────

        /// <summary>
        /// 秘社卡导出（F05）：`Cards/Data/CouncilCards/&lt;包&gt;/*.tres`。
        /// 秘社没有独立注册工厂——效果在资源脚本构造函数内装配，加载成功即"已接线"；
        /// 但**装配失败/无能力**仍要可见（进秘社 Unknown 计数，不能静默少几张）。
        /// </summary>
        public static void ExportAllCouncils(AbilityExportResult result)
        {
            string[] dirs = DirAccess.GetDirectoriesAt(CouncilCardsRoot);
            var packages = (dirs ?? Array.Empty<string>())
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .OrderBy(PackOrder)
                .ThenBy(d => d, StringComparer.Ordinal)
                .ToList();
            if (packages.Count == 0)
            {
                result.Failures.Add(new AbilityExportFailure
                {
                    ResourcePath = CouncilCardsRoot,
                    Reason = "秘社卡包目录为空——空扫描不得当作导出成功",
                });
                return;
            }

            foreach (var pkg in packages)
            {
                result.CouncilPackages.Add(pkg);
                string dir = $"{CouncilCardsRoot}/{pkg}/";
                var tres = (DirAccess.GetFilesAt(dir) ?? Array.Empty<string>())
                    .Where(f => !string.IsNullOrEmpty(f) && f.EndsWith(".tres", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.Ordinal)
                    .ToList();
                result.CouncilCardsByPackage[pkg] = tres.Count;
                foreach (var f in tres) ExportOneCouncilCard(f, dir + f, result);
            }
        }

        public static void ExportOneCouncilCard(string file, string resourcePath, AbilityExportResult result)
        {
            string uid = UidOf(file);
            if (uid == null)
            {
                result.Failures.Add(new AbilityExportFailure
                {
                    ResourcePath = resourcePath,
                    Reason = $"秘社文件名不符合 <包><数字>_<名称>.tres：{file}",
                });
                return;
            }
            if (!ResourceLoader.Exists(resourcePath))
            {
                result.Failures.Add(new AbilityExportFailure
                {
                    ResourcePath = resourcePath,
                    Reason = "资源不存在（ResourceLoader.Exists=false）",
                });
                return;
            }

            CouncilCardData tmpl;
            try
            {
                tmpl = ResourceLoader.Load<CouncilCardData>(resourcePath);
            }
            catch (Exception e)
            {
                result.Failures.Add(new AbilityExportFailure
                {
                    ResourcePath = resourcePath,
                    Reason = "ResourceLoader 抛异常：" + e.Message,
                });
                return;
            }
            if (tmpl == null)
            {
                result.Failures.Add(new AbilityExportFailure
                {
                    ResourcePath = resourcePath,
                    Reason = "ResourceLoader 返回 null（资源无法加载）",
                });
                return;
            }

            result.CouncilCardsLoaded++;
            int before = result.Nodes.Count;

            // 卡级规则：抓牌方向与起始手牌（秘社常见的两条真实行为）
            if (tmpl.DrawFromBottom)
                AddCouncilRule(result, uid, resourcePath, "DrawFromBottom", new List<string> { "DrawFromBottom" },
                    "持续：从牌库底抓牌");
            if (tmpl.StartingHandSize != 6)
                AddCouncilRule(result, uid, resourcePath, "StartingHandSize",
                    new List<string> { "StartingHandSize=" + tmpl.StartingHandSize.ToString(CultureInfo.InvariantCulture) },
                    "起始手牌数为 " + tmpl.StartingHandSize);
            if (ReadOptionalProperty<bool?>(tmpl, "CanBeInitialCouncil") == false)
                AddCouncilRule(result, uid, resourcePath, "CanBeInitialCouncil",
                    new List<string> { "CanBeInitialCouncil=false" }, "不能作为初始秘社牌");
            string allowedCategory = ReadOptionalProperty<string>(tmpl, "RequiredPlayAndUncoverSubCategory");
            if (!string.IsNullOrEmpty(allowedCategory))
                AddCouncilRule(result, uid, resourcePath, "RequiredPlayAndUncoverSubCategory",
                    new List<string> { allowedCategory }, "只允许打出及现身指定类别");
            bool preventsScoreGain = ReadOptionalProperty<bool>(tmpl, "PreventsScoreGain");
            int destroyMarksToWin = ReadOptionalProperty<int>(tmpl, "DestroyMarksToWin");
            if (preventsScoreGain || destroyMarksToWin > 0)
                AddCouncilRule(result, uid, resourcePath, "ScoreAndVictory",
                    new List<string> { $"PreventsScoreGain={preventsScoreGain}", $"DestroyMarksToWin={destroyMarksToWin}" },
                    "计分与毁灭标志胜利条件");
            var beforeOpeningHand = ReadOptionalProperty<EffectAction>(tmpl, "BeforeOpeningHandSearch");
            if (beforeOpeningHand != null)
                AddCouncilRule(result, uid, resourcePath, "BeforeOpeningHandSearch",
                    new List<string> { Declared(beforeOpeningHand) }, "发起始手牌前检索");
            ExportCouncilDeckRestrictions(result, uid, resourcePath, tmpl.Restrictions);
            var coreSubtitle = ReadOptionalProperty<string>(tmpl, "CoreCharacterSubCardName");
            if (!string.IsNullOrWhiteSpace(coreSubtitle))
                AddCouncilRule(result, uid, resourcePath, "CoreCharacterSubCardName",
                    new List<string> { coreSubtitle }, "独立核心构筑槽要求的角色副名",
                    CouncilDeckRestrictionContractId);
            int coreRunawayThreshold = ReadOptionalProperty<int>(tmpl, "CoreRunawayThreshold");
            if (coreRunawayThreshold > 0)
                AddCouncilRule(result, uid, resourcePath, "CoreRunawayThreshold",
                    new List<string> { coreRunawayThreshold.ToString(CultureInfo.InvariantCulture) },
                    "核心混乱及限制打出的失控标志门槛", "CONTINUOUS.LIFECYCLE");

            // 激活选项：每项本身是一个"模式"节点，选项内效果挂在其下
            if (tmpl.ActivationOptions != null)
            {
                for (int i = 0; i < tmpl.ActivationOptions.Count; i++)
                {
                    var opt = tmpl.ActivationOptions[i];
                    if (opt == null) continue;
                    string optPath = $"Options/{i}";
                    var mnode = new AbilityNode
                    {
                        CardUid = uid,
                        Kind = "mode",
                        CardRuleKey = "Option",
                        NodePath = optPath,
                        NodeId = uid + "@" + optPath,
                        ResourcePath = resourcePath,
                        Registered = true,
                        Note = opt.OptionName,
                    };
                    mnode.Fields.Add("OptionName=" + (opt.OptionName ?? ""));
                    if (opt.TargetRules != null && opt.TargetRules.Count > 0)
                    {
                        mnode.Fields.Add("TargetRules=" + opt.TargetRules.Count.ToString(CultureInfo.InvariantCulture));
                        mnode.ContractIds.Add(EffectContractRegistry.TargetEligibility);
                    }
                    if (opt.EffectDataList != null)
                    {
                        var used = new HashSet<string>(StringComparer.Ordinal);
                        for (int j = 0; j < opt.EffectDataList.Count; j++)
                        {
                            var e = opt.EffectDataList[j];
                            if (e == null) continue;
                            string id = string.IsNullOrWhiteSpace(e.EffectId) ? $"<无ID>#{j}" : e.EffectId;
                            string path = $"{optPath}/Effects/{id}";
                            if (!used.Add(path)) { path = $"{optPath}/Effects/{id}#{j}"; used.Add(path); }
                            WalkEffect(result, uid, e, path, mnode.NodeId, resourcePath, true);
                        }
                    }
                    mnode.Fingerprint = Fingerprint("mode", opt.OptionName, mnode.Fields, mnode.ContractIds);
                    result.Nodes.Add(mnode);
                }
            }

            AddCouncilEffectList(result, uid, resourcePath, tmpl.StaticEffectList, "Static");
            AddCouncilEffectList(result, uid, resourcePath, tmpl.OpeningEffectList, "Opening");
            AddCouncilEffectList(result, uid, resourcePath, tmpl.TurnStartEffectList, "TurnStart");

            for (int i = before; i < result.Nodes.Count; i++) result.Nodes[i].Source = "council";

            if (result.Nodes.Count == before)
            {
                result.CouncilCardsWithoutAbility++;
                result.UnknownCards.Add($"{uid}（{resourcePath}）");
            }
        }

        // 验收门禁会在历史签出的对象模型上运行当前导出器。
        private static T ReadOptionalProperty<T>(object instance, string propertyName)
            => instance?.GetType().GetProperty(propertyName)?.GetValue(instance) is T value ? value : default;

        private static void AddCouncilEffectList(AbilityExportResult r, string uid, string resourcePath,
            Godot.Collections.Array<EffectData> list, string section)
        {
            if (list == null || list.Count == 0) return;
            var used = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                if (e == null) continue;
                string id = string.IsNullOrWhiteSpace(e.EffectId) ? $"<无ID>#{i}" : e.EffectId;
                string path = $"{section}/{id}";
                if (!used.Add(path)) { path = $"{section}/{id}#{i}"; used.Add(path); }
                WalkEffect(r, uid, e, path, null, resourcePath, true);
            }
        }

        internal static void ExportCouncilDeckRestrictions(AbilityExportResult result, string uid,
            string resourcePath, IEnumerable<CouncilRestriction> restrictions)
        {
            var declared = restrictions?.Where(restriction => restriction != null).ToList();
            if (declared == null || declared.Count == 0) return;

            // 保留既有副名节点和承诺。混合构筑时，各条限制只在一个节点出现。
            bool IsSubtitleRestriction(CouncilRestriction restriction)
                => !restriction.UseWhitelist && !string.IsNullOrEmpty(ReadOptionalProperty<string>(restriction, "RequiredSubtitle"));

            var subtitle = declared.Where(IsSubtitleRestriction).ToList();
            if (subtitle.Count > 0)
                AddCouncilRule(result, uid, resourcePath, "RequiredSubtitle",
                    subtitle.Select(restriction => Declared(restriction)).ToList(), "牌组副名数量限制",
                    CouncilDeckRestrictionContractId);

            var other = declared.Where(restriction => !IsSubtitleRestriction(restriction)).ToList();
            if (other.Count > 0)
                AddCouncilRule(result, uid, resourcePath, "DeckRestriction",
                    other.Select(restriction => Declared(restriction)).ToList(), "秘社牌组构筑限制",
                    CouncilDeckRestrictionContractId);
        }

        private static void AddCouncilRule(AbilityExportResult r, string uid, string resourcePath,
            string ruleKey, List<string> fields, string claim, string contractId = null)
        {
            var node = new AbilityNode
            {
                CardUid = uid,
                Kind = "cardRule",
                CardRuleKey = ruleKey,
                NodePath = "Cards/" + ruleKey,
                NodeId = uid + "@Cards/" + ruleKey,
                ResourcePath = resourcePath,
                Registered = true,
                Fields = fields,
                ContractIds = contractId == null ? new List<string>() : new List<string> { contractId },
                Note = claim,
            };
            node.Fingerprint = Fingerprint("cardRule", ruleKey, fields);
            r.Nodes.Add(node);
        }

        /// <summary>
        /// 递归展开一条效果。`ancestry` 只用于**循环引用诊断**：共享对象可以出现多次（不同路径各自成节点），
        /// 但同一对象出现在自己的祖先链上必须停住并登记，否则导出会栈溢出——而"导出器崩了"比"漏一张卡"更难查。
        /// </summary>
        private static void WalkEffect(AbilityExportResult r, string uid, EffectData e, string path,
            string parent, string resourcePath, bool registered, List<EffectData> ancestry = null)
        {
            ancestry ??= new List<EffectData>();
            for (int i = 0; i < ancestry.Count; i++)
            {
                if (!ReferenceEquals(ancestry[i], e)) continue;
                r.Nodes.Add(new AbilityNode
                {
                    CardUid = uid,
                    Kind = "cycle",
                    EffectId = e.EffectId,
                    NodePath = path,
                    NodeId = uid + "@" + path,
                    ParentNode = parent,
                    ResourcePath = resourcePath,
                    Registered = registered,
                    Note = "循环引用：该 EffectData 已出现在祖先链上，停止递归（结构需人工核对）",
                    Fingerprint = Fingerprint("cycle", e.EffectId, ancestry.Count),
                });
                return;
            }

            var node = new AbilityNode
            {
                CardUid = uid,
                Kind = "ability",
                EffectId = e.EffectId,
                NodePath = path,
                NodeId = uid + "@" + path,
                ParentNode = parent,
                Timing = e.Timing.ToString(),
                ResourcePath = resourcePath,
                Registered = registered,
            };

            var fields = new List<string>();
            var verbs = new List<string>();
            var contracts = new HashSet<string>(StringComparer.Ordinal);

            if (e.Target != null && e.Target.Kind != TargetKind.None) { fields.Add("Target"); contracts.Add(EffectContractRegistry.TargetEligibility); }
            if (!string.IsNullOrEmpty(e.ActivateWindow)) fields.Add("ActivateWindow=" + e.ActivateWindow);
            if (!string.IsNullOrEmpty(e.ActivateCondition)) fields.Add("ActivateCondition=" + e.ActivateCondition);
            if (ReadOptionalProperty<bool>(e, "VariableManaCost"))
            {
                fields.Add("VariableManaCost");
                contracts.Add(EffectContractRegistry.ChoiceProtocol);
            }
            if (e.HasModes) { fields.Add("Modes"); contracts.Add(EffectContractRegistry.SettlementLifecycle); }
            if (e.GrantedAbility != null) fields.Add("GrantedAbility");
            if (e.FormChange != null) fields.Add("FormChange");
            if (ReadOptionalProperty<bool>(e, "CountTriggerUseOnPush")) fields.Add("CountTriggerUseOnPush");
            if (ReadOptionalProperty<bool>(e, "AuraFiltersApplyToSource")) fields.Add("AuraFiltersApplyToSource");
            if (!string.IsNullOrEmpty(e.AuraFilterKeyword))
            {
                fields.Add("AuraFilterKeyword=" + e.AuraFilterKeyword);
                contracts.Add(EffectContractRegistry.FilterCurrentKeyword);
            }
            if (e.SealedHostKind != TargetKind.None)
            {
                fields.Add("SealedHostKind=" + e.SealedHostKind);
                contracts.Add(EffectContractRegistry.EventSealedHost);
            }
            if (e.RequireSourceVersionUnchanged)
            {
                fields.Add("RequireSourceVersionUnchanged");
                contracts.Add(EffectContractRegistry.IdentitySelectedObject);
            }
            if (!string.IsNullOrEmpty(e.OnlyPhases)) fields.Add("OnlyPhases=" + e.OnlyPhases);
            if (!string.IsNullOrEmpty(e.ExcludedPhases)) fields.Add("ExcludedPhases=" + e.ExcludedPhases);

            // 时机 → 事件历史事实（死亡／离场等"已发生事件"）
            string timing = node.Timing ?? "";
            if (timing.IndexOf("Death", StringComparison.OrdinalIgnoreCase) >= 0
                || timing.IndexOf("Died", StringComparison.OrdinalIgnoreCase) >= 0
                || timing.IndexOf("LeaveGraveyard", StringComparison.OrdinalIgnoreCase) >= 0)
                contracts.Add(EffectContractRegistry.EventHistoricalFact);

            // 动作
            if (e.Actions != null)
            {
                for (int i = 0; i < e.Actions.Count; i++)
                {
                    var a = e.Actions[i];
                    if (a == null) continue;
                    verbs.Add(a.Verb.ToString());
                    WalkAction(r, uid, a, $"{path}/Actions/{i}", node.NodeId, resourcePath, registered,
                        contracts, e.EffectId);
                }
            }

            // 模式
            if (e.Modes != null)
            {
                for (int i = 0; i < e.Modes.Count; i++)
                {
                    var m = e.Modes[i];
                    if (m == null) continue;
                    string mpath = $"{path}/Modes/{i}";
                    var mnode = new AbilityNode
                    {
                        CardUid = uid,
                        Kind = "mode",
                        EffectId = e.EffectId,
                        NodePath = mpath,
                        NodeId = uid + "@" + mpath,
                        ParentNode = node.NodeId,
                        ResourcePath = resourcePath,
                        Registered = registered,
                        Note = m.Label,
                    };
                    mnode.Fields.Add("Label=" + (m.Label ?? ""));
                    if (m.Target != null && m.Target.Kind != TargetKind.None)
                    {
                        mnode.Fields.Add("Target");
                        mnode.ContractIds.Add(EffectContractRegistry.TargetEligibility);
                    }
                    if (m.Actions != null)
                    {
                        for (int j = 0; j < m.Actions.Count; j++)
                        {
                            var a = m.Actions[j];
                            if (a == null) continue;
                            WalkAction(r, uid, a, $"{mpath}/Actions/{j}", mnode.NodeId, resourcePath, registered,
                                contracts, e.EffectId);
                        }
                    }
                    mnode.Fingerprint = Fingerprint("mode", m.Label, m.Target != null ? Declared(m.Target) : null,
                        m.Actions != null ? string.Join("|", m.Actions.Where(x => x != null).Select(Declared)) : null);

                    r.Nodes.Add(mnode);
                }
            }

            // 授予能力／形态子能力
            ancestry.Add(e);
            if (e.GrantedAbility != null)
                WalkEffect(r, uid, e.GrantedAbility, $"{path}/GrantedAbility", node.NodeId, resourcePath, registered, ancestry);
            if (e.FormChange?.Effects != null)
            {
                for (int i = 0; i < e.FormChange.Effects.Count; i++)
                {
                    var sub = e.FormChange.Effects[i];
                    if (sub == null) continue;
                    WalkEffect(r, uid, sub, $"{path}/FormChange/Effects/{i}", node.NodeId, resourcePath, registered, ancestry);
                }
            }
            ancestry.RemoveAt(ancestry.Count - 1);

            fields.AddRange(AdmissionProfiles(e.CardText).Select(profile => "EffectProfile=" + profile));
            // 【JZ-A01·2026-11-24】**来源区打出**：`declared` 侧认**数据**——只要能力声明了
            // `PlayPermissionZone`（JZ052「你可以从墓地中正面打出【死】领域的角色牌」、CQ014 类），
            // 就必须在验收承诺里登记该档案对应的"真实手势 → 权威入栈"场景（`[Scenario(id, "SOURCE_ZONE_PLAY")]`）。
            // 为什么 declared 靠字段而不是卡文正则：许可的语义单位就是 `PlayPermissionZone` 本身，
            // 而卡文写法各家不同；正则只用于 `printed` 侧核对"卡面确实写了许可"（见 AdmissionWordings），
            // 两者数量必须相等，否则门禁报 `AdmissionProfileAbilityMismatch`（多出未经卡文的许可／
            // 卡文写了却没人实现，两个方向都得人工过一遍）。
            if (!string.IsNullOrWhiteSpace(e.PlayPermissionZone)
                && !fields.Contains("EffectProfile=SOURCE_ZONE_PLAY"))
                fields.Add("EffectProfile=SOURCE_ZONE_PLAY");
            if (e.MaxUsesPerTurn != 0)
                fields.Add("MaxUsesPerTurn=" + e.MaxUsesPerTurn.ToString(CultureInfo.InvariantCulture));
            if (e.PrereqSpec != null)
                fields.Add("PrereqKind=" + e.PrereqSpec.Kind);
            if (e.ContinuousGrants?.Any(g => g != null && g.Kind == "Keyword" && g.Value == "声望" && g.Amount > 0) == true)
                fields.Add("GrantsFame");
            node.Fields = fields;
            node.Verbs = verbs.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
            node.ContractIds = contracts.OrderBy(x => x, StringComparer.Ordinal).ToList();
            // 【F06】指纹吃**完整声明**（Declared 序列化）：目标限制、费用、形态授予值、条件谓词、
            // 动作的每个声明字段都进指纹。旧实现只吃 Fields 里的字段名／动词／契约 ID，
            // 于是"只改 Target.Filter 或 ExtraCost 数值"这种改动看不出任何差异。
            node.Fingerprint = Fingerprint("ability", e.EffectId, Declared(e));
            if (parent == null && !string.IsNullOrWhiteSpace(e.EffectId)
                && FormerAnonymousOrdinalProperty?.GetValue(e) is int formerOrdinal && formerOrdinal >= 0)
            {
                node.AnonymousPredecessorPath = $"Effects/<无ID>#{formerOrdinal}";
                var declared = Describe(e, 0, new HashSet<object>(ReferenceComparer.Instance), anonymousAbility: true);
                node.AnonymousPredecessorFingerprint = Fingerprint("ability", null, declared);
            }
            r.Nodes.Add(node);
        }

        private static void WalkAction(AbilityExportResult r, string uid, EffectAction a, string path,
            string parent, string resourcePath, bool registered, HashSet<string> inheritedContracts,
            string abilityKey)
        {
            string verb = a.Verb.ToString();
            var node = new AbilityNode
            {
                CardUid = uid,
                Kind = "action",
                EffectId = abilityKey,
                NodePath = path,
                NodeId = uid + "@" + path,
                ParentNode = parent,
                ResourcePath = resourcePath,
                Registered = registered,
            };
            node.Verbs.Add(verb);
            if (a.Args != null && a.Args.Count > 0)
                node.Fields.Add("Args=" + string.Join(",", a.Args));
            if (a.Optional) node.Fields.Add("Optional");
            if (a.ThenDependent)
            {
                node.Fields.Add("ThenDependent");
                node.ContractIds.Add(EffectContractRegistry.ActionCompletion);
                inheritedContracts.Add(EffectContractRegistry.ActionCompletion);
            }
            if (a.RequireSourceVersionUnchanged)
            {
                node.Fields.Add("RequireSourceVersionUnchanged");
                node.ContractIds.Add(EffectContractRegistry.IdentitySelectedObject);
                inheritedContracts.Add(EffectContractRegistry.IdentitySelectedObject);
            }
            if (a.PauseForConfirm)
            {
                node.Fields.Add("PauseForConfirm");
                node.ContractIds.Add(EffectContractRegistry.SettlementLifecycle);
                inheritedContracts.Add(EffectContractRegistry.SettlementLifecycle);
            }
            if (ChoiceVerbs.Contains(verb))
            {
                node.ContractIds.Add(EffectContractRegistry.ChoiceProtocol);
                inheritedContracts.Add(EffectContractRegistry.ChoiceProtocol);
            }
            if (string.Equals(verb, "Inspect", StringComparison.Ordinal)
                || string.Equals(verb, "RevealTopAndTakeIfCostIs", StringComparison.Ordinal))
                node.ContractIds.Add(EffectContractRegistry.VisibilityAuthorization);

            node.ContractIds = node.ContractIds.Distinct(StringComparer.Ordinal)
                .OrderBy(x => x, StringComparer.Ordinal).ToList();
            node.Fingerprint = Fingerprint("action", verb, Declared(a));
            r.Nodes.Add(node);
        }

        // ───────────────────────── 工具 ─────────────────────────

        /// <summary>
        /// 【F06】声明的**规范化完整序列化**：递归展开本仓 `Script.*` 类型的所有公开属性，
        /// 属性名按序数排序，数组**保留顺序**，枚举用名字，浮点用 InvariantCulture。
        /// 带 DefaultValue 的新增可选声明仅在偏离默认值时写入，保持未启用该声明的历史对象指纹。
        ///
        /// <para>为什么不逐字段手写：手写必然漏（旧指纹就漏了 Target 的限制、FormChange 的授予值、
        /// 动作的 RequirePredicate…），而"漏一个字段"和"这个字段没变"在产物里长得一样。
        /// 引擎类型（`Godot.*`）不展开，避免把运行时状态塞进指纹。</para>
        /// </summary>
        public static string Declared(object v) => Describe(v, 0, new HashSet<object>(ReferenceComparer.Instance));

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceComparer Instance = new();
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }

        private static string Describe(object v, int depth, HashSet<object> seen, bool anonymousAbility = false)
        {
            if (v == null) return "∅";
            if (depth > 16) return "<max-depth>";
            switch (v)
            {
                case string s: return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
                case bool b: return b ? "true" : "false";
                case Enum en: return en.GetType().Name + "." + en;
            }
            if (v is IFormattable fmt && (v.GetType().IsPrimitive || v is decimal))
                return fmt.ToString(null, CultureInfo.InvariantCulture);
            if (v is System.Collections.IEnumerable seq)
            {
                var sb = new StringBuilder("[");
                bool first = true;
                foreach (var item in seq)
                {
                    if (!first) sb.Append(',');
                    sb.Append(Describe(item, depth + 1, seen));
                    first = false;
                }
                return sb.Append(']').ToString();
            }

            var t = v.GetType();
            if (t.Namespace == null || !t.Namespace.StartsWith("Script.", StringComparison.Ordinal))
                return t.Name;   // Godot／BCL 对象：只记类型名
            if (!seen.Add(v)) return "<cycle>";

            var sb2 = new StringBuilder("{");
            bool firstProp = true;
            foreach (var p in t.GetProperties(System.Reflection.BindingFlags.Public
                                              | System.Reflection.BindingFlags.Instance)
                         .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                         .Where(p => p.DeclaringType?.Namespace != null
                                     && p.DeclaringType.Namespace.StartsWith("Script.", StringComparison.Ordinal))
                         .OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                object val;
                try
                {
                    val = anonymousAbility && p.Name == nameof(EffectData.EffectId) ? null
                        : anonymousAbility && p.Name == FormerAnonymousOrdinalField ? -1
                        : p.GetValue(v);
                }
                catch (Exception) { val = "<throw>"; }
                if (Attribute.GetCustomAttribute(p, typeof(System.ComponentModel.DefaultValueAttribute))
                    is System.ComponentModel.DefaultValueAttribute declaredDefault && Equals(val, declaredDefault.Value))
                    continue;
                if (!firstProp) sb2.Append(';');
                sb2.Append(p.Name).Append('=').Append(Describe(val, depth + 1, seen));
                firstProp = false;
            }
            seen.Remove(v);
            return sb2.Append('}').ToString();
        }

        /// <summary>`JC001_tonglingmaotouying.tres` → `JC001`；不符合返回 null。</summary>
        public static string UidOf(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return null;
            int us = fileName.IndexOf('_');
            string head = us > 0 ? fileName.Substring(0, us) : System.IO.Path.GetFileNameWithoutExtension(fileName);
            // 玩家卡：`JC001`；秘社卡：`MSJC001`／`MSJZ01`（MS ＋ 两字母 ＋ 数字）。
            // 判据＝"至少两个字母打头、其后全是数字"，长度只做上限保护。
            if (head.Length < 4 || head.Length > 8) return null;
            int i = 0;
            while (i < head.Length && char.IsLetter(head[i])) i++;
            if (i < 2 || i >= head.Length) return null;
            for (int j = i; j < head.Length; j++) if (!char.IsDigit(head[j])) return null;
            return head.ToUpperInvariant();
        }

        private static int PackOrder(string pkg)
        {
            int i = Array.IndexOf(PackOrderHint, pkg);
            return i < 0 ? 999 : i;
        }

        /// <summary>结构指纹：FNV-1a 64，只吃结构事实（不吃饭运行时序／时间）。</summary>
        public static string Fingerprint(params object[] parts)
        {
            const ulong offset = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            ulong h = offset;
            var sb = new StringBuilder();
            foreach (var p in parts)
            {
                if (p == null) { sb.Append('\u0001'); continue; }
                if (p is IEnumerable<string> list)
                {
                    // **不排序**：模式／动作数组的顺序本身就是声明的一部分（F06 要求顺序敏感）。
                    // 需要稳定顺序的调用方请在构造处自行排序（Fields／Verbs／ContractIds 都已排序）。
                    foreach (var s in list) sb.Append(s).Append('\u0002');
                }
                else sb.Append(Convert.ToString(p, CultureInfo.InvariantCulture)).Append('\u0001');
            }
            foreach (char c in sb.ToString())
            {
                h ^= c;
                h *= prime;
            }
            return h.ToString("x16", CultureInfo.InvariantCulture);
        }
    }
}
