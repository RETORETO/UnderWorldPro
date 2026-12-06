using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;

namespace Script.Tests
{
    /// <summary>
    /// 【S02】真实对象导出：能力节点全集、递归展开、卡级规则、失败可见、确定性重建。
    ///
    /// <para>**为什么不是"源码正则"**：正则抽 C# 字面量只能看到"某人写过这行代码"，
    /// 看不到 Modes／GrantedAbility／FormChange 的递归结构，也看不到卡级规则（它们在脚本里给 data 赋值，
    /// 只有 `EnsureEffects` 之后才存在）。执行包 §4.1 明令不得用正则当完整运行期能力索引。</para>
    ///
    /// <para>**这里不判卡的语义对错**：JC039 的目标该不该限本方，由 S03 的行为用例＋卡级承诺判。
    /// 本套件只回答"引擎里到底长着哪些能力节点"。</para>
    /// </summary>
    public sealed class RuleManagementExportTests : TestRunner
    {
        public void TestAdmission_生产注册者可归属且不依赖文件名猜测()
        {
            var r = Export();
            Assert.IsTrue(r.RegistrationOwners.TryGetValue("JC061", out var owner), "真实注册卡必须导出构建器所属类型");
            Assert.IsTrue(!string.IsNullOrWhiteSpace(owner) && owner.Contains("JC061"), "必须来自实际注册委托的所属类型");
        }
        // 全库导出在套件内只做一次（667 次 ResourceLoader.Load，重复做没有新信息）
        private static AbilityExportResult _cached;

        private static AbilityExportResult Export()
        {
            if (_cached != null) return _cached;
            _cached = AbilityNodeExporter.ExportAll();
            return _cached;
        }

        private static IEnumerable<AbilityNode> NodesOf(string uid, string kind = null)
            => Export().Nodes.Where(n => n.CardUid == uid && (kind == null || n.Kind == kind));

        // ───────────────────────── 全库发现 ─────────────────────────

        /// <summary>
        /// 全库发现：扫到的卡数与包数必须来自真实目录，且**没有任何加载失败**。
        /// 这条红了通常不是"卡坏了"，而是导出器把某个包漏了（空扫描假绿的另一面）。
        /// </summary>
        [Scenario("SCN-CONTRACT-PRODUCTION-REGISTRATION")]
        public void TestExport_全库发现覆盖所有包且无加载失败()
        {
            var r = Export();
            Assert.IsTrue(r.Packages.Count >= 6, "卡包数量异常：" + string.Join("、", r.Packages));
            foreach (var must in new[] { "JC", "XQ", "LC", "JZ", "WM" })
                Assert.IsTrue(r.Packages.Contains(must), "缺少卡包：" + must);

            Assert.AreEqual(667, r.CardsLoaded, $"加载卡数应为 667（真实资源数），实际 {r.CardsLoaded}");
            Assert.AreEqual(0, r.Failures.Count,
                "存在导出失败（不允许静默跳过）：" +
                string.Join("；", r.Failures.Select(f => f.ResourcePath + " → " + f.Reason)));
            // 节点数下限只防"递归展开整段断掉"，不是规格值；具体结构由下面各卡用例钉住。
            Assert.IsTrue(r.Nodes.Count > 800, $"能力节点过少（{r.Nodes.Count}）——递归展开可能断了");
            Assert.IsFalse(r.AlternateFormsSkipped.Any(form => form.StartsWith("ZHJZ065", StringComparison.Ordinal)));
            var jzBack = NodesOf("JZ065", "ability")
                .Where(node => node.ResourcePath.Contains("/ZHJZ065_", StringComparison.Ordinal)).ToList();
            Assert.IsTrue(jzBack.Any(node => node.EffectId == "ZHJZ065_1_DefenseEqualsSealedCount" && node.Registered));
            Assert.IsTrue(jzBack.Any(node => node.EffectId == "ZHJZ065_2_PrepareTraumaNonSpirit" && node.Registered));
        }

        /// <summary>未识别结构的卡必须进 Unknown 清单，而不是被当成"能力为零"悄悄吞掉。</summary>
        public void TestExport_未识别结构进Unknown清单()
        {
            var r = Export();
            int accounted = r.CardsLoaded - r.CardsWithoutAbility;
            Assert.IsTrue(accounted >= r.CardsLoaded - r.UnknownCards.Count,
                $"卡数与节点数对不上：已加载 {r.CardsLoaded}，无能力 {r.CardsWithoutAbility}，Unknown {r.UnknownCards.Count}");
            // JC125／XQ052 是构筑例外卡（无效果脚本但有 cardRule），必须**不**进 Unknown
            Assert.IsFalse(r.UnknownCards.Any(x => x.StartsWith("JC125", StringComparison.Ordinal)),
                "JC125 有 UnlimitedDeckCopies 卡级规则，不应进 Unknown 清单");
            Assert.IsFalse(r.UnknownCards.Any(x => x.StartsWith("XQ052", StringComparison.Ordinal)),
                "XQ052 有 UnlimitedDeckCopies 卡级规则，不应进 Unknown 清单");
        }

        // ───────────────────────── 递归展开（执行包点名的结构） ─────────────────────────

        /// <summary>
        /// JC061：同一个 builder 按参数生成两条能力（进场 / 地区间移动），必须**各自成节点**。
        /// 只登记一条会让"移动也能触发"或"进场也触发"其中一半永久失效。
        /// </summary>
        public void TestExport_JC061参数化双能力各自成节点()
        {
            var abs = NodesOf("JC061", "ability").ToList();
            Assert.IsTrue(abs.Count >= 3, "JC061 能力节点数异常（应含机动＋进场＋移动）：" + abs.Count);

            var onEnter = abs.FirstOrDefault(n => n.EffectId == "JC061_1_PayToDestroyCovertOnEnter");
            var onMove = abs.FirstOrDefault(n => n.EffectId == "JC061_2_PayToDestroyCovertOnMove");
            Assert.IsNotNull(onEnter, "缺少进场能力节点 JC061_1");
            Assert.IsNotNull(onMove, "缺少移动能力节点 JC061_2");
            Assert.AreEqual("EnterTrigger", onEnter.Timing, "进场能力时机错误");
            Assert.AreEqual("OnMove", onMove.Timing, "移动能力时机错误");
            Assert.IsFalse(string.Equals(onEnter.NodePath, onMove.NodePath, StringComparison.Ordinal),
                "两个参数化能力不得共用同一路径");
        }

        /// <summary>JC019：授予能力必须递归展开成子节点（`/GrantedAbility`），否则宿主能力等于没接线。</summary>
        public void TestExport_JC019授予能力递归展开()
        {
            var granted = NodesOf("JC019").Where(n => n.NodePath.Contains("/GrantedAbility", StringComparison.Ordinal)).ToList();
            Assert.IsTrue(granted.Count > 0, "JC019 的 GrantedAbility 未展开：" +
                string.Join("；", NodesOf("JC019").Select(n => n.NodePath)));
            Assert.IsTrue(granted.Any(n => n.EffectId == "JC019_G_HostActivatedSmite"),
                "授予的子能力 EffectId 未出现：" + string.Join("；", granted.Select(n => n.EffectId)));
            // 子节点必须挂到父节点上，而不是变成"另一条顶层能力"
            Assert.IsTrue(granted.All(n => !string.IsNullOrEmpty(n.ParentNode) && n.ParentNode.Contains("@Effects/", StringComparison.Ordinal)),
                "授予子能力缺 parentNode");
        }

        /// <summary>JC028：形态（FormChange）子能力必须递归展开（`/FormChange/Effects/<i>`）。</summary>
        public void TestExport_JC028形态子能力递归展开()
        {
            var form = NodesOf("JC028").Where(n => n.NodePath.Contains("/FormChange/Effects/", StringComparison.Ordinal)).ToList();
            Assert.IsTrue(form.Count > 0, "JC028 的 FormChange.Effects 未展开：" +
                string.Join("；", NodesOf("JC028").Select(n => n.NodePath)));
            Assert.IsTrue(form.Any(n => n.EffectId == "JC028_FormA_GrantHostDefenseAndBlade"),
                "形态子能力 EffectId 未出现：" + string.Join("；", form.Select(n => n.EffectId)));
        }

        /// <summary>JC063：模式（Modes）必须各自成节点，且模式内动作挂在模式节点下。</summary>
        public void TestExport_JC063模式子节点与模式内动作()
        {
            var modes = NodesOf("JC063").Where(n => n.NodePath.Contains("/Modes/", StringComparison.Ordinal) && n.Kind == "mode").ToList();
            Assert.IsTrue(modes.Count >= 1, "JC063 的模式未展开：" + string.Join("；", NodesOf("JC063").Select(n => n.NodePath)));
            var modeIds = modes.Select(n => n.NodeId).ToHashSet(StringComparer.Ordinal);
            var innerActions = NodesOf("JC063").Where(n => n.Kind == "action" && n.NodePath.Contains("/Modes/", StringComparison.Ordinal)).ToList();
            Assert.IsTrue(innerActions.Count > 0, "模式内动作未展开");
            Assert.IsTrue(innerActions.All(a => modeIds.Contains(a.ParentNode)),
                "模式内动作的 parentNode 必须指向所属模式节点");
        }

        // ───────────────────────── 卡级规则（无独立 EffectId） ─────────────────────────

        [Scenario("SCN-CONTRACT-COUNCIL-DECK-RESTRICTION-EXPORT")]
        public void TestExport_秘社构筑规则分别归档且关联既有契约()
        {
            foreach (var uid in new[] { "MSWM01", "MSWM02", "MSWM03", "MSWM04",
                "MSLC01", "MSLC02", "MSLC03", "MSLC04", "MSLC05", "MSLC06" })
            {
                var rules = NodesOf(uid, "cardRule").Where(node => node.NodePath == "Cards/DeckRestriction").ToList();
                Assert.AreEqual(1, rules.Count, uid + " 必须导出一个构筑规则节点");
                Assert.IsTrue(rules[0].ContractIds.Contains(EffectContractRegistry.CouncilDeckRestriction), uid);
            }

            var subtitle = Export().Nodes.Where(node => node.NodePath == "Cards/RequiredSubtitle").ToList();
            Assert.IsTrue(subtitle.Count > 0, "既有副名限制的节点路径要保留");
            foreach (var node in subtitle)
                Assert.IsFalse(NodesOf(node.CardUid, "cardRule").Any(other =>
                    other.NodePath == "Cards/DeckRestriction"),
                    "同一副名限制不得重复导出");
        }

        public void TestExport_构筑指纹追踪颜色豁免数量及比较方式()
        {
            var council = new CouncilCardData { CardText = "构筑限制" };
            var whitelist = new CouncilRestriction
            {
                UseWhitelist = true,
                AllowedColors = new() { CardColor.Blue, CardColor.Brown },
                ExceptionRules = new()
                {
                    new CouncilExceptionRule { FilterBySubCategories = true, TargetSubCategories = new() { "阴魂" } },
                },
            };
            var subtitle = new CouncilRestriction { RequiredSubtitle = "迅猛爪龙", RequiredCount = 15 };
            council.Restrictions.Add(whitelist);
            council.Restrictions.Add(subtitle);
            string Fingerprint(string key)
            {
                var result = new AbilityExportResult();
                AbilityNodeExporter.ExportCouncilDeckRestrictions(result, "MSWM01", "", council.Restrictions);
                Assert.AreEqual(2, result.Nodes.Count, "颜色规则和旧副名规则各导出一次");
                return result.Nodes.Single(node => node.CardRuleKey == key).Fingerprint;
            }

            const string deck = "DeckRestriction";
            string original = Fingerprint(deck);
            council.CardText = "调整显示文字";
            Assert.AreEqual(original, Fingerprint(deck));
            whitelist.AllowedColors[0] = CardColor.Yellow;
            string colorChanged = Fingerprint(deck);
            Assert.AreNotEqual(original, colorChanged, "白名单颜色必须入指纹");
            whitelist.ExceptionRules[0].TargetSubCategories[0] = "吸血鬼";
            string exemptionChanged = Fingerprint(deck);
            Assert.AreNotEqual(colorChanged, exemptionChanged, "例外子类别必须入指纹");
            whitelist.ExceptionMaxCount = 12;
            Assert.AreNotEqual(exemptionChanged, Fingerprint(deck), "白名单外张数上限必须入指纹");

            string priorSubtitle = Fingerprint("RequiredSubtitle");
            subtitle.RequiredCount = 16;
            string countChanged = Fingerprint("RequiredSubtitle");
            Assert.AreNotEqual(priorSubtitle, countChanged, "旧副名路径仍追踪规定张数");
            subtitle.Comparison = CouncilRestriction.ComparisonType.Equal;
            Assert.AreNotEqual(countChanged, Fingerprint("RequiredSubtitle"), "旧副名路径仍追踪比较方式");
        }

        /// <summary>JC081：卡级额外费用在脚本里给 data 赋值，只有 EnsureEffects 之后才存在——必须被导出。</summary>
        public void TestExport_JC081卡级额外费用()
        {
            var rule = NodesOf("JC081", "cardRule").FirstOrDefault(n => n.CardRuleKey == "ExtraCost");
            Assert.IsNotNull(rule, "JC081 的 ExtraCost 未被导出：" +
                string.Join("；", NodesOf("JC081", "cardRule").Select(n => n.CardRuleKey)));
            Assert.AreEqual("Cards/ExtraCost", rule.NodePath, "卡级规则路径约定不对");
            Assert.AreEqual("JC081", rule.CardUid, "卡级规则归属卡号不对");
        }

        /// <summary>JC085：可从墓地打出（`PlayableFromGraveyard`）属于卡级规则，不是效果节点。</summary>
        public void TestExport_JC085墓地打出()
        {
            var rule = NodesOf("JC085", "cardRule").FirstOrDefault(n => n.CardRuleKey == "PlayableFromGraveyard");
            Assert.IsNotNull(rule, "JC085 的 PlayableFromGraveyard 未被导出：" +
                string.Join("；", NodesOf("JC085", "cardRule").Select(n => n.CardRuleKey)));
        }

        /// <summary>JC125／XQ052：构筑例外（同名张数不限）——没有效果脚本不等于没有能力。</summary>
        public void TestExport_JC125与XQ052构筑例外()
        {
            foreach (var uid in new[] { "JC125", "XQ052" })
            {
                var rule = NodesOf(uid, "cardRule").FirstOrDefault(n => n.CardRuleKey == "UnlimitedDeckCopies");
                Assert.IsNotNull(rule, uid + " 的 UnlimitedDeckCopies 未被导出");
            }
        }

        // ───────────────────────── 标识与结构边界 ─────────────────────────

        /// <summary>nodeId 必须全局唯一：卡内重复 EffectId 也不能撞车。</summary>
        public void TestExport_节点ID全局唯一()
        {
            var dup = Export().Nodes.GroupBy(n => n.NodeId, StringComparer.Ordinal)
                .Where(g => g.Count() > 1).Select(g => g.Key).Take(5).ToList();
            Assert.AreEqual(0, dup.Count, "nodeId 重复（路径不足以区分能力）：" + string.Join("；", dup));
        }

        /// <summary>卡内重复 EffectId 必须仍能区分（路径加序号后缀），否则"这条能力"说不清是哪条。</summary>
        public void TestExport_卡内重复ID仍可区分()
        {
            var r = AbilityNodeExporter.ExportSynthetic("ZZ998", new[]
            {
                new EffectData { EffectId = "DUP_SAME" },
                new EffectData { EffectId = "DUP_SAME" },
            });
            var paths = r.Nodes.Where(n => n.Kind == "ability").Select(n => n.NodePath).ToList();
            Assert.AreEqual(2, paths.Count, "两条同 ID 能力都应成节点：" + string.Join("；", paths));
            Assert.AreEqual(2, paths.Distinct(StringComparer.Ordinal).Count(), "同 ID 能力的路径必须可区分：" + string.Join("；", paths));
        }

        /// <summary>循环引用必须可诊断且不无限递归（GrantedAbility 指回祖先）。</summary>
        public void TestExport_循环引用可诊断不无限递归()
        {
            var a = new EffectData { EffectId = "SYN_CYCLE_A" };
            var b = new EffectData { EffectId = "SYN_CYCLE_B" };
            a.GrantedAbility = b;
            b.GrantedAbility = a;   // 环

            var r = AbilityNodeExporter.ExportSynthetic("ZZ997", new[] { a });
            var cycle = r.Nodes.Where(n => n.Kind == "cycle").ToList();
            Assert.IsTrue(cycle.Count > 0, "循环引用未被诊断：" + string.Join("；", r.Nodes.Select(n => n.Kind + ":" + n.NodePath)));
            Assert.IsTrue(cycle[0].Note.Contains("循环引用"), "诊断说明缺失：" + cycle[0].Note);
            Assert.IsTrue(r.Nodes.Count < 10, "疑似未停止递归，节点数：" + r.Nodes.Count);
        }

        /// <summary>无法加载的资源必须登记为失败，不得静默跳过（空扫描/静默跳过是同一类假绿）。</summary>
        public void TestExport_无法加载的资源登记为失败()
        {
            var r = new AbilityExportResult();
            AbilityNodeExporter.ExportOneCard("JC", "JC998_buzai.tres", "res://Cards/Data/PlayerCards/JC/JC998_buzai.tres", r);
            Assert.AreEqual(1, r.Failures.Count, "不存在的资源未登记失败");
            Assert.IsTrue(r.Failures[0].Reason.Contains("不存在") || r.Failures[0].Reason.Contains("无法加载"),
                "失败原因未说明是加载失败：" + r.Failures[0].Reason);
            Assert.AreEqual(0, r.CardsLoaded, "加载失败的卡不应计入已加载");
        }

        // ───────────────────────── U02 费用范围 ─────────────────────────

        /// <summary>
        /// 真实卡池的印刷费用范围必须被导出，且当前不应有 &gt;20 的卡（U02：出现时才放宽 JC083）。
        /// 这条红了说明**卡池真的变了**，要按 U02 更新 JC083 门槛并使该卡范围证据失效。
        /// </summary>
        public void TestExport_费用范围来自真实资源且当前无超20()
        {
            var r = Export();
            Assert.IsTrue(r.CostMax >= 1 && r.CostMax <= 20,
                $"真实卡池最大印刷费用为 {r.CostMax}（U02 约定 ≤20；若有 >20 的卡必须更新 JC083 门槛）");
            Assert.AreEqual(0, r.CostOver20Queue.Count,
                "出现 >20 费资源，须按 U02 生成 JC083 门槛更新事项：" + string.Join("；", r.CostOver20Queue));
        }

        /// <summary>合成 21 费探针：>20 必须进待更新队列（不修改任何真实资源）。</summary>
        public void TestExport_超20费进入待更新队列()
        {
            var r = AbilityNodeExporter.ExportSynthetic("ZZ996", new[] { new EffectData { EffectId = "SYN_COST" } }, 21);
            Assert.AreEqual(1, r.CostOver20Queue.Count, "21 费未进待更新队列");
            Assert.IsTrue(r.CostOver20Queue[0].Contains("ZZ996"), "队列条目缺少卡号：" + r.CostOver20Queue[0]);
            Assert.AreEqual(21, r.CostMax, "最大费用未记录");
        }

        // ───────────────────────── F05：秘社卡与卡级行为 ─────────────────────────

        /// <summary>秘社卡必须进真索引：不能只导出玩家卡就宣称"全库管理"。</summary>
        public void TestExport_秘社能力进入真索引()
        {
            var r = Export();
            Assert.IsTrue(r.CouncilPackages.Count >= 5,
                "秘社卡包数量异常：" + string.Join("、", r.CouncilPackages));
            Assert.AreEqual(38, r.CouncilCardsLoaded, $"秘社卡应为 38 张，实际 {r.CouncilCardsLoaded}");
            var council = r.Nodes.Where(n => n.Source == "council").ToList();
            Assert.IsTrue(council.Count > 50, "秘社节点过少，疑似未递归：" + council.Count);
            Assert.IsTrue(council.Any(n => n.Kind == "ability"), "秘社能力节点缺失");
            Assert.IsTrue(council.Any(n => n.CardUid == "MSJC001" && n.Kind == "mode"),
                "MSJC001 的激活选项应成为模式节点");

            // 秘社节点不能因为"没有注册表"被判成未接线
            Assert.IsTrue(council.Where(n => n.Kind == "ability").All(n => n.Registered),
                "秘社能力被标成未注册（秘社效果在资源构造函数内装配，不应依赖注册表）");
        }

        /// <summary>JC082 的打出二选一必须单独成规则节点（F05 点名的真实例证）。</summary>
        public void TestExport_JC082PlayChoice单独成规则节点()
        {
            var node = NodesOf("JC082", "cardRule").FirstOrDefault(n => n.CardRuleKey == "PlayChoice");
            Assert.IsNotNull(node, "JC082 的 PlayChoice 没有成为规则节点：" +
                string.Join("；", NodesOf("JC082").Select(n => n.Kind + ":" + n.NodePath)));
            Assert.AreEqual("Cards/PlayChoice", node.NodePath, "PlayChoice 节点路径不对");
            Assert.IsTrue(node.Fingerprint.Length == 16, "PlayChoice 节点缺指纹");

            // 反向：没有 PlayChoice 的卡不得凭空长出这个节点
            Assert.IsFalse(NodesOf("JC039", "cardRule").Any(n => n.CardRuleKey == "PlayChoice"),
                "JC039 不应有 PlayChoice 节点");
        }

        /// <summary>卡面印刷值（费用）成节点，改费用能被归因到该卡。</summary>
        public void TestExport_卡面费用成为印刷值节点()
        {
            var cost = NodesOf("JC039", "card").FirstOrDefault(n => n.CardRuleKey == "Cost");
            Assert.IsNotNull(cost, "费用未成为印刷值节点");
            Assert.IsTrue(cost.Fields.Any(f => f.StartsWith("Cost=")), "费用节点缺数值：" + string.Join("；", cost.Fields));
            Assert.AreEqual("Cards/Cost", cost.NodePath, "费用节点路径不对");
        }

        // ───────────────────────── F06：指纹必须覆盖完整声明 ─────────────────────────

        private static string Fp(AbilityExportResult r, string kind, string pathSuffix)
        {
            var n = r.Nodes.FirstOrDefault(x => x.Kind == kind && x.NodePath.EndsWith(pathSuffix, StringComparison.Ordinal));
            Assert.IsNotNull(n, $"找不到节点 {kind}:{pathSuffix}");
            return n.Fingerprint;
        }

        public void TestFingerprint_未启用的新增触发声明保留历史指纹()
        {
            var effect = new EffectData();
            var keys = new[] { "PredicateAtTriggerOnly", "FirstSecretDuelWinThisTurnOnly", "EventCardMustBePublic" };
            var inactive = AbilityNodeExporter.Declared(effect);
            foreach (var key in keys)
                Assert.IsFalse(inactive.Contains(key + "="), key);

            effect.Condition.PredicateAtTriggerOnly = true;
            effect.FirstSecretDuelWinThisTurnOnly = true;
            effect.EventCardMustBePublic = true;
            var active = AbilityNodeExporter.Declared(effect);
            foreach (var key in keys)
                Assert.IsTrue(active.Contains(key + "=true"), key);
        }

        /// <summary>
        /// 费用／目标／模式／形态／动作／条件任何一处声明变化都必须改变指纹。
        /// 旧指纹只吃"字段名＋动词＋契约 ID"，改 `Target.Filter` 或 `FormChange.Grants` 数值都看不出来。
        /// </summary>
        public void TestFingerprint_费用目标模式形态动作条件变化均可识别()
        {
            // 费用
            var c1 = AbilityNodeExporter.ExportSynthetic("ZZ901", new[] { new EffectData { EffectId = "A" } }, 1);
            var c2 = AbilityNodeExporter.ExportSynthetic("ZZ901", new[] { new EffectData { EffectId = "A" } }, 2);
            Assert.AreNotEqual(Fp(c1, "card", "Cards/Cost"), Fp(c2, "card", "Cards/Cost"), "费用 1→2 未改变指纹");

            // 目标：Filter 与 Restrictions
            var t1 = AbilityNodeExporter.ExportSynthetic("ZZ902", new[]
            {
                new EffectData
                {
                    EffectId = "A",
                    Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true, Filter = "人类" },
                },
            });
            var t2 = AbilityNodeExporter.ExportSynthetic("ZZ902", new[]
            {
                new EffectData
                {
                    EffectId = "A",
                    Target = new TargetSpec { Kind = TargetKind.Character, NeedsSelection = true, Filter = "地精" },
                },
            });
            Assert.AreNotEqual(Fp(t1, "ability", "Effects/A"), Fp(t2, "ability", "Effects/A"), "目标 Filter 变化未改变指纹");

            var t3 = AbilityNodeExporter.ExportSynthetic("ZZ902", new[]
            {
                new EffectData
                {
                    EffectId = "A",
                    Target = new TargetSpec
                    {
                        Kind = TargetKind.Character, NeedsSelection = true, Filter = "人类",
                        Restrictions = new Godot.Collections.Array<TargetRestriction> { TargetRestriction.Friendly },
                    },
                },
            });
            Assert.AreNotEqual(Fp(t1, "ability", "Effects/A"), Fp(t3, "ability", "Effects/A"), "目标 Restrictions 变化未改变指纹");

            // 模式
            var m1 = AbilityNodeExporter.ExportSynthetic("ZZ903", new[]
            {
                new EffectData { EffectId = "A", Modes = new Godot.Collections.Array<EffectMode> { new() { Label = "借阅" } } },
            });
            var m2 = AbilityNodeExporter.ExportSynthetic("ZZ903", new[]
            {
                new EffectData { EffectId = "A", Modes = new Godot.Collections.Array<EffectMode> { new() { Label = "收藏" } } },
            });
            Assert.AreNotEqual(Fp(m1, "mode", "Modes/0"), Fp(m2, "mode", "Modes/0"), "模式文案变化未改变指纹");

            // 形态
            var f1 = AbilityNodeExporter.ExportSynthetic("ZZ904", new[]
            {
                new EffectData
                {
                    EffectId = "A",
                    FormChange = new FormChangeSpec
                    {
                        Category = FormCategory.Character,
                        Grants = new Godot.Collections.Array<EffectGrant>
                        {
                            new() { Kind = "Attribute", Value = "防御", Amount = 1 },
                        },
                    },
                },
            });
            var f2 = AbilityNodeExporter.ExportSynthetic("ZZ904", new[]
            {
                new EffectData
                {
                    EffectId = "A",
                    FormChange = new FormChangeSpec
                    {
                        Category = FormCategory.Character,
                        Grants = new Godot.Collections.Array<EffectGrant>
                        {
                            new() { Kind = "Attribute", Value = "防御", Amount = 2 },
                        },
                    },
                },
            });
            Assert.AreNotEqual(Fp(f1, "ability", "Effects/A"), Fp(f2, "ability", "Effects/A"), "形态授予数值变化未改变指纹");

            // 动作参数
            var a1 = AbilityNodeExporter.ExportSynthetic("ZZ905", new[]
            {
                new EffectData
                {
                    EffectId = "A",
                    Actions = new Godot.Collections.Array<EffectAction>
                    {
                        new() { Verb = ActionVerb.Draw, Args = new Godot.Collections.Array<string> { "1" } },
                    },
                },
            });
            var a2 = AbilityNodeExporter.ExportSynthetic("ZZ905", new[]
            {
                new EffectData
                {
                    EffectId = "A",
                    Actions = new Godot.Collections.Array<EffectAction>
                    {
                        new() { Verb = ActionVerb.Draw, Args = new Godot.Collections.Array<string> { "2" } },
                    },
                },
            });
            Assert.AreNotEqual(Fp(a1, "action", "Actions/0"), Fp(a2, "action", "Actions/0"), "动作参数变化未改变指纹");

            // 条件
            var q1 = AbilityNodeExporter.ExportSynthetic("ZZ906", new[]
            {
                new EffectData { EffectId = "A", Condition = new EffectCondition { Predicate = "本方角色数≥1" } },
            });
            var q2 = AbilityNodeExporter.ExportSynthetic("ZZ906", new[]
            {
                new EffectData { EffectId = "A", Condition = new EffectCondition { Predicate = "本方角色数≥2" } },
            });
            Assert.AreNotEqual(Fp(q1, "ability", "Effects/A"), Fp(q2, "ability", "Effects/A"), "条件谓词变化未改变指纹");
        }

        /// <summary>同语义稳定输出；子动作**顺序**变化必须改变指纹（数组顺序是声明的一部分）。</summary>
        public void TestFingerprint_同语义稳定且子动作顺序敏感()
        {
            EffectData Build(bool reversed)
            {
                var acts = new Godot.Collections.Array<EffectAction>
                {
                    new() { Verb = ActionVerb.Draw, Args = new Godot.Collections.Array<string> { "1" } },
                    new() { Verb = ActionVerb.Discard, Args = new Godot.Collections.Array<string> { "1" } },
                };
                if (reversed)
                {
                    var tmp = acts[0];
                    acts[0] = acts[1];
                    acts[1] = tmp;
                }
                return new EffectData { EffectId = "A", Actions = acts };
            }

            var a = Fp(AbilityNodeExporter.ExportSynthetic("ZZ907", new[] { Build(false) }), "ability", "Effects/A");
            var b = Fp(AbilityNodeExporter.ExportSynthetic("ZZ907", new[] { Build(false) }), "ability", "Effects/A");
            var c = Fp(AbilityNodeExporter.ExportSynthetic("ZZ907", new[] { Build(true) }), "ability", "Effects/A");
            Assert.AreEqual(a, b, "相同声明两次导出指纹不稳定（产物无法比较）");
            Assert.AreNotEqual(a, c, "子动作顺序调换未改变指纹（顺序是声明的一部分）");
        }

        /// <summary>
        /// 真实输入必须**零违规**：四个类别（裁定／承诺／覆盖／受管范围）都不许有积压。
        /// 没有这条，"校验器写了但没人看结果"就会变成新的假绿——coverage 违规只写进 JSON 而已。
        /// </summary>
        public void TestValidation_真实输入零违规()
        {
            var r = Export();
            var rulings = RuleManagementStore.LoadRulings(out string e1);
            var exps = RuleManagementStore.LoadExpectations(out string e2);
            Assert.IsNull(e1, "裁定记录读取失败：" + e1);
            Assert.IsNull(e2, "承诺文件读取失败：" + e2);

            var json = RuleManagementArtifacts.BuildValidationJson(r, rulings, exps);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            foreach (var key in new[] { "rulingViolations", "expectationViolations",
                                        "coverageViolations", "managedScopeViolations" })
            {
                var arr = root.GetProperty(key);
                string detail = arr.GetRawText();
                if (detail.Length > 600) detail = detail.Substring(0, 600) + "…";
                Assert.AreEqual(0, arr.GetArrayLength(), $"{key} 非空（真实输入不该带违规）：{detail}");
            }
        }

        // ───────────────────────── 生成物确定性 ─────────────────────────

        /// <summary>相同输入重建必须逐字节相同（产物里不得有时间戳／随机／绝对路径）。</summary>
        public void TestExport_两次重建产物逐字节相同()
        {
            var r = Export();
            string a = RuleManagementArtifacts.BuildJson(r);
            string b = RuleManagementArtifacts.BuildJson(r);
            Assert.IsTrue(string.Equals(a, b, StringComparison.Ordinal), "同一结果两次序列化不同（存在不确定性来源）");
            Assert.IsFalse(a.Contains("2026-", StringComparison.Ordinal) || a.Contains(DateTime.Now.Year + "-", StringComparison.Ordinal),
                "生成物里出现日期，重建会产生无意义 diff");
        }

        /// <summary>产物必须真的落盘，且节点按 nodeId 序数升序（便于 diff 与人工核对）。</summary>
        public void TestExport_产物落盘且排序稳定()
        {
            var r = Export();
            var rulings = RuleManagementStore.LoadRulings(out _);
            var exps = RuleManagementStore.LoadExpectations(out _);
            var written = RuleManagementArtifacts.WriteAll(r, rulings, exps);

            // 【S10.2】第 5 个产物＝场景绑定表（[Scenario] 反射导出）
            Assert.AreEqual(7, written.Count,
                "应写出 7 个产物（含 scenario-bindings.json、contract-consumers.json 与 migration.json）");
            foreach (var kv in written)
                Assert.IsTrue(System.IO.File.Exists(kv.Value), $"{kv.Key} 未落盘：{kv.Value}");

            string bindJson = System.IO.File.ReadAllText(written["scenarioBindings"]);
            Assert.IsTrue(bindJson.Contains("\"bindings\"", StringComparison.Ordinal),
                "场景绑定产物缺少 bindings");
            Assert.IsTrue(bindJson.Contains("SCN-CONTRACT-COST-ONCE", StringComparison.Ordinal),
                "场景绑定产物里没有契约必要场景，说明反射没扫到带 [Scenario] 的用例");

            // 【S10.3】第 6 个产物＝契约图（消费者符号 + 回归套件）
            string graphJson = System.IO.File.ReadAllText(written["contractGraph"]);
            Assert.IsTrue(graphJson.Contains("\"contractId\"", StringComparison.Ordinal),
                "契约图产物里没有 contractId，说明没导出契约");
            Assert.IsTrue(graphJson.Contains("\"relatedSuites\"", StringComparison.Ordinal),
                "契约图产物里没有 relatedSuites，过滤器没有展开");

            var ids = r.Nodes.Select(n => n.NodeId).ToList();
            for (int i = 1; i < ids.Count; i++)
                Assert.IsTrue(string.CompareOrdinal(ids[i - 1], ids[i]) <= 0,
                    $"节点顺序不稳定：{ids[i - 1]} 排在 {ids[i]} 之前");

            string json = System.IO.File.ReadAllText(written["json"]);
            Assert.IsTrue(json.Contains("\"nodeCount\"", StringComparison.Ordinal), "产物缺少 nodeCount");
            Assert.IsTrue(json.Contains("JC061_1_PayToDestroyCovertOnEnter", StringComparison.Ordinal),
                "产物里没有 JC061 的进场能力，导出内容与结果对象不一致");
        }

        /// <summary>
        /// 【S10.2】场景绑定必须真的成立，且**不允许静默缺口**：
        /// 契约必要场景必须绑定；承诺里的每个场景必须「已绑定」或「在缺口队列里被逐条列出」。
        /// 这条红了通常意味着：某条用例被删/改名（绑定消失）或新加了场景没人写用例。
        /// </summary>
        public void TestExport_场景绑定无违规且缺口逐条可见()
        {
            var r = Export();
            var rulings = RuleManagementStore.LoadRulings(out _);
            var exps = RuleManagementStore.LoadExpectations(out _);
            var written = RuleManagementArtifacts.WriteAll(r, rulings, exps);

            using var doc = System.Text.Json.JsonDocument.Parse(
                System.IO.File.ReadAllText(written["validation"]));
            var root = doc.RootElement;

            var scenarioViolations = root.GetProperty("scenarioViolations");
            var messages = scenarioViolations.EnumerateArray()
                .Select(v => v.GetProperty("message").GetString()).ToList();
            Assert.AreEqual(0, messages.Count,
                "场景绑定存在违规：" + string.Join("；", messages.Take(5)));

            int declared = root.GetProperty("counts").GetProperty("scenarioBindings").GetInt32();
            Assert.IsTrue(declared > 0, "场景绑定为 0（SCAN.EMPTY）");

            // 契约必要场景必须都在绑定表里
            using var bind = System.Text.Json.JsonDocument.Parse(
                System.IO.File.ReadAllText(written["scenarioBindings"]));
            var boundIds = bind.RootElement.GetProperty("bindings").EnumerateArray()
                .Select(b => b.GetProperty("scenarioId").GetString())
                .ToHashSet(StringComparer.Ordinal);
            foreach (var c in EffectContractRegistry.All)
                foreach (var s in c.RequiredScenarioIds)
                    Assert.IsTrue(boundIds.Contains(s),
                        $"契约 {c.ContractId} 的必要场景 {s} 没有绑定到任何用例");

            // 承诺里每个场景：已绑定，或出现在 scenarioQueue（缺口要逐条可见，不能静默）
            var queued = root.GetProperty("scenarioQueue").EnumerateArray()
                .Select(q => q.GetString() ?? "").ToList();
            foreach (var e in exps.Expectations)
                foreach (var s in e.RequiredScenarios)
                    Assert.IsTrue(boundIds.Contains(s) || queued.Any(q => q.StartsWith(s, StringComparison.Ordinal)),
                        $"{e.ExpectationId} 的场景 {s} 既没绑定也没进缺口队列（静默缺口）");
        }

        /// <summary>
        /// 【S10.3】契约图与注册表自洽：消费者条数、套件清单、过滤器全部对得上。
        ///
        /// <para>这里**不**重算"符号能否定位到文件"——那是 `工具/契约图.py` 的判据（它扫源码树）。
        /// 两处各写一遍同一判断，迟早会给出两个答案（一个绿一个红）。本用例只钉"导出的东西和注册表一致"，
        /// 定位判据交给 `python 工具/规则契约.py graph`。</para>
        /// </summary>
        public void TestExport_契约图与注册表自洽且无死过滤器()
        {
            var r = Export();
            var rulings = RuleManagementStore.LoadRulings(out _);
            var exps = RuleManagementStore.LoadExpectations(out _);
            var written = RuleManagementArtifacts.WriteAll(r, rulings, exps);

            using var graph = System.Text.Json.JsonDocument.Parse(
                System.IO.File.ReadAllText(written["contractGraph"]));
            using var bind = System.Text.Json.JsonDocument.Parse(
                System.IO.File.ReadAllText(written["scenarioBindings"]));
            var root = graph.RootElement;

            int consumers = root.GetProperty("counts").GetProperty("consumers").GetInt32();
            Assert.IsTrue(consumers > 0, "契约图消费者为 0（SCAN.EMPTY）——空图不得当作没有影响");
            int registryConsumers = EffectContractRegistry.All.Sum(c => c.Consumers.Count);
            Assert.AreEqual(registryConsumers, consumers,
                "契约图消费者条数与注册表不一致（导出漏了或注册表改了没重导出）");

            var suites = root.GetProperty("suites").EnumerateArray()
                .Select(x => x.GetString()).ToHashSet(StringComparer.Ordinal);
            Assert.AreEqual(TestsRunner.BuildRunners().Count, suites.Count,
                "契约图的套件清单与测试注册表不一致（过滤器会因此命中不到真实套件）");
            Assert.AreEqual(0, root.GetProperty("counts").GetProperty("deadFilters").GetInt32(),
                "有回归过滤器命中 0 个套件 —— 旧硬编码表就是靠这种静默不命中悄悄缩水的");

            // 场景证据套件（来自绑定表）：契约要么有它，要么有回归套件
            var boundSuites = bind.RootElement.GetProperty("bindings").EnumerateArray()
                .GroupBy(b => b.GetProperty("scenarioId").GetString() ?? "", StringComparer.Ordinal)
                .ToDictionary(g => g.Key,
                    g => g.Select(b => b.GetProperty("suite").GetString() ?? "").ToList(),
                    StringComparer.Ordinal);

            foreach (var c in root.GetProperty("contracts").EnumerateArray())
            {
                string id = c.GetProperty("contractId").GetString() ?? "";
                Assert.IsTrue(c.GetProperty("consumers").GetArrayLength() > 0,
                    $"契约 {id} 没有任何消费者 —— 改它的代码时算不出影响面");
                Assert.AreEqual(0, c.GetProperty("deadFilters").GetArrayLength(),
                    $"契约 {id} 有命中不到套件的回归过滤器");

                var primary = c.GetProperty("requiredScenarioIds").EnumerateArray()
                    .Select(x => x.GetString() ?? "")
                    .Where(boundSuites.ContainsKey)
                    .SelectMany(s => boundSuites[s])
                    .ToHashSet(StringComparer.Ordinal);
                int related = c.GetProperty("relatedSuites").GetArrayLength();
                Assert.IsTrue(primary.Count + related > 0,
                    $"契约 {id} 既无场景证据套件、也无回归套件 —— 改了它没有任何测试会跑");
            }
        }

        /// <summary>
        /// 真索引（供 check／覆盖检查）必须来自导出结果：不存在的卡查不到、存在的卡能列出能力。
        /// </summary>
        public void TestExport_真索引按导出结果回答能力存在性()
        {
            var idx = new RuleManagementArtifacts.RealAbilityIndex(Export());
            Assert.IsTrue(idx.CardExists("JC039"), "真索引查不到 JC039");
            Assert.IsFalse(idx.CardExists("ZZ995"), "真索引查到了不存在的卡");
            var keys = idx.AbilityKeysOf("JC039");
            Assert.IsTrue(keys.Contains("JC039_1_CostReduce"), "JC039 能力缺失：" + string.Join(",", keys));
            Assert.IsTrue(keys.Contains("JC039_2_LatentAlly"), "JC039 能力缺失：" + string.Join(",", keys));
        }
    }
}
