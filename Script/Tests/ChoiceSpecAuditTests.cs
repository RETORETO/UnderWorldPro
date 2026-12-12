using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Net;

namespace Script.Tests
{
    /// <summary>
    /// 【A1/A2·2026-10-29】决策窗声明的自审计：把「每张卡该在什么时候问玩家」变成可失败的判据。
    ///
    /// 为什么需要这一层：`ChoiceSpecsJC.cs` 是人工判读的表，而人工表一定会腐坏——
    /// 有人加了新卡忘了登记、有人改了效果 `Timing` 没同步、有人把卡号拼错。
    /// 这三件事都能机械查出来，所以不该靠评审记得。
    ///
    /// 四条判据：
    ///  ① **覆盖**：卡文（去 FAQ）含决策句式 ⇒ 必须有 `ChoiceSpec`（白名单只许减不许增）；
    ///  ② **时机一致**：声明里的 `EffectId` 必须存在于卡数据，且 `Timing` 与之一致（唯一能机器证伪的期望值）；
    ///  ③ **自洽**：`ChoiceSpecTable.ValidateSelfConsistency()` 无错（无窗必须写理由、不可取消不能以取消关闭…）；
    ///  ④ **卡号有效**：表里每个 CardId 都能加载到卡资源（防拼错）。
    ///
    /// 不做的：**不验"Kind 对不对"**。Kind 只能由行为用例证明（跑该卡的场景、看实际发的是什么窗），
    /// 静态判据做不到。所以 `ChoiceSpecAuditTests` 只保证"表是自洽且覆盖完整的"，
    /// `Kind == null` 的条目由它统计出来，作为下一批要补行为用例的清单。
    /// </summary>
    public class ChoiceSpecAuditTests : TestRunner
    {
        // 批量扫描会跨用例复用Godot资源；与ChoiceSpecTextSource同样保活模板，
        // 避免包装器在后续分配时被原生finalizer并发释放。不是游戏状态缓存。
        private static readonly List<PlayerCardData> LoadedTemplates = new();
        protected override bool CollectBetweenCases => true;
        private const string Dir = "res://Cards/Data/PlayerCards/JC/";

        /// <summary>【2026-11-16 第三轮 §四.3】覆盖判据的**扫描范围**。
        ///
        /// 此前只有 JC：XQ 整包的卡即使含决策句式、一条声明都没有，判据也看不见
        /// （登记表里长期只有 S07 点名的 XQ021／XQ044）。本轮把 XQ 纳入，判据立刻暴露 6 张缺口卡，
        /// 补登记后由 `XqChoiceWindowTests` 逐张真跑证明。
        ///
        /// 2026-11-19：WM纳入本轮真实资源接入，缺ChoiceSpec保持红色，不增加豁免。
        /// 仍**未**纳入的包（JZ／LC／CQ／BH／BQ／TK／XG）在 `TestCoverageReport` 里以数字明示，
        /// 不假装已覆盖——把判据一次扩到全包会立刻产出 80+ 条缺口，那不是本轮能诚实交付的量。
        /// </summary>
        private static readonly string[] ScanDirs =
        {
            Dir, "res://Cards/Data/PlayerCards/XQ/", "res://Cards/Data/PlayerCards/WM/",
            "res://Cards/Data/PlayerCards/LC/",
        };

        /// <summary>
        /// 决策句式判据（口径见 `ChoiceSpecsJC.cs` 头注释）。
        /// 注意这是**关键词判据**，不完备：卡文写「将目标角色…」而不含这些词时不会命中，
        /// 这类卡由行为用例覆盖，不在本判据内。
        /// </summary>
        private static readonly string[] DecisionPhrases =
        {
            "选择", "指定", "由你", "分配", "任意数量", "至多", "至少",
            "是否", "其中", "改为", "挑选", "决定",
        };

        /// <summary>
        /// 已判读为「含决策句式但暂不登记」的卡。**只许减不许增**：
        /// 任何新卡都不该进这里——新卡必须当场登记（这正是 A1/A2 要建立的纪律）。
        /// </summary>
        private static readonly HashSet<string> LegacyUnspecified = new HashSet<string>();

        // ==================== 判据 ① 覆盖 ====================

        public void TestEveryDecisionPhraseCardHasSpec()
        {
            var missing = new List<string>();
            var covered = new List<string>();
            int scanned = 0;

            foreach (var f in AllCardFiles())
            {
                var tmpl = LoadCard(f);
                if (tmpl == null) continue;
                string id = CardIdOf(f);
                if (string.IsNullOrEmpty(id)) continue;
                scanned++;

                string text = CardTextWithoutFaq(tmpl);
                if (!ContainsDecisionPhrase(text)) continue;

                if (ChoiceSpecTable.Get(id) != null) covered.Add(id);
                else if (!LegacyUnspecified.Contains(id)) missing.Add(id);
            }

            Assert.IsTrue(missing.Count == 0,
                $"以下卡含决策句式但没有登记 ChoiceSpec：{string.Join("、", missing)}"
                + $"（共扫 {scanned} 张〔JC＋XQ＋WM＋LC〕，已登记 {covered.Count} 张）");

            Assert.IsTrue(covered.Count >= 20,
                $"覆盖率异常偏低：只命中 {covered.Count} 张含决策句式的卡（预期 ≥20）。"
                + "可能是判据词表或卡文读取坏了——先确认扫描本身没瞎");
        }

        public void TestLcCouncilChoicesAreRegistered()
        {
            var missing = new List<string>();
            const string directory = "res://Cards/Data/CouncilCards/LC/";
            int scanned = 0;
            foreach (string path in DirAccess.GetFilesAt(directory).Where(f => f.EndsWith(".tres")))
            {
                string id = CardIdOf(path);
                var council = ChoiceSpecTextSource.LoadCouncilByCardId(id);
                Assert.IsNotNull(council, id);
                scanned++;
                bool hasChoice = CouncilEffects(council).Any(e => e.NeedsAreaTarget || e.HasModes
                    || !string.IsNullOrEmpty(e.ResolveFriendlyAreaCardFilter) || e.RenownAltCost > 0
                    || e.Target?.NeedsSelection == true || e.OptionalPayCost > 0
                    || e.Actions?.Any(a => a?.Verb is ActionVerb.Predict or ActionVerb.Search) == true);
                if (hasChoice && ChoiceSpecTable.Get(id)?.HasChoiceWindow != true) missing.Add(id);
            }
            Assert.IsTrue(scanned >= 6, "洛城秘社资源必须实际参与发现");
            Assert.IsTrue(missing.Count == 0, $"缺少秘社选择登记：{string.Join("、", missing)}");
        }

        // ==================== 判据 ② 时机一致 ====================

        public void TestSpecTimingMatchesCardData()
        {
            var errors = new List<string>();
            int checkedExpectations = 0;

            foreach (var kv in ChoiceSpecTable.All)
            {
                var spec = kv.Value;
                var council = spec.CardId.StartsWith("MS", System.StringComparison.Ordinal)
                    ? ChoiceSpecTextSource.LoadCouncilByCardId(spec.CardId) : null;
                var tmpl = council == null ? LoadCardByCardId(spec.CardId) : null;
                if (tmpl == null && council == null) { errors.Add($"{spec.CardId}: 卡资源不存在（CardId 拼错？）"); continue; }
                if (!spec.HasChoiceWindow) continue;

                var byId = new Dictionary<string, EffectData>();
                void AddEffects(IEnumerable<EffectData> effects)
                {
                    if (effects == null) return;
                    foreach (var e in effects)
                        if (e != null && !string.IsNullOrEmpty(e.EffectId)) byId[e.EffectId] = e;
                }
                if (council != null) AddEffects(CouncilEffects(council));
                else AddEffects(tmpl.EffectDataList);

                foreach (var exp in spec.Expectations)
                {
                    if (string.IsNullOrEmpty(exp.EffectId)) continue;   // 打出级/阶段级：不归属任何效果
                    checkedExpectations++;
                    if (!byId.TryGetValue(exp.EffectId, out var data))
                    {
                        errors.Add($"{spec.CardId}: 卡数据里没有 EffectId={exp.EffectId}（卡改了但表没同步？）");
                        continue;
                    }
                    if (data.Timing != exp.Timing)
                        errors.Add($"{spec.CardId}/{exp.EffectId}: 声明 Timing={exp.Timing}，卡数据实际是 {data.Timing}");
                }
            }

            Assert.IsTrue(errors.Count == 0,
                $"决策窗声明的时机与卡数据不一致：{string.Join("；", errors)}"
                + $"（已核对 {checkedExpectations} 条期望）");
            Assert.IsTrue(checkedExpectations > 0,
                "一条「时机」都没核对到：说明所有期望的 EffectId 都是空的，时机判据形同虚设");
        }

        // ==================== 判据 ③ 自洽 ====================

        public void TestSpecSelfConsistency()
        {
            var errors = ChoiceSpecTable.ValidateSelfConsistency();
            Assert.IsTrue(errors.Count == 0, $"决策窗声明自相矛盾：{string.Join("；", errors)}");
        }

        // ==================== 判据 ⑥ 客户端选目标的元数据一致性 ====================

        /// <summary>
        /// 【2026-10-29·通道拆分】声明为「客户端选目标」（`ClientTargetPick`）的条目，
        /// 卡数据必须**真的**声明了对应目标。
        ///
        /// 为什么需要这条：这类窗**不产生服务端请求**（客户端拖卡选落点，服务端只收到带 `targetUid` 的
        /// 打出意图），`ChoiceProbe` 抓不到任何记录，`ChoiceSpecAssert.Verify` 也无从比对。
        /// 若就这样放着，这 8 张卡的登记等于**没人管**——而这恰恰是最容易出错的地方：
        /// 卡的 `GetRequiresTarget()` / `GetAllowedTargets()` 一旦漏了，"选目标"就退化成"点一下就打出、目标为空"，
        /// 玩家看到的是窗没弹/目标不生效（腾讯文档里 B-JC043 一族就有这个味道）。
        ///
        /// 判据取"或"：`GetAllowedTargets()` 含声明的类别，**或** `GetRequiresTarget()` 为真。
        /// 不取"且"是因为地区目标与卡目标的声明方式不同（地区目标不进 `RequiresTarget`）；
        /// 只要有一条为真，就说明"这张卡确实要求玩家给目标"，与卡文不矛盾。
        /// </summary>
        public void TestClientTargetPickMatchesCardMetadata()
        {
            var errors = new List<string>();
            int checkedCount = 0;

            foreach (var kv in ChoiceSpecTable.All)
            {
                var spec = kv.Value;
                if (!spec.HasChoiceWindow) continue;
                var council = spec.CardId.StartsWith("MS", System.StringComparison.Ordinal)
                    ? ChoiceSpecTextSource.LoadCouncilByCardId(spec.CardId) : null;
                PlayerCardData tmpl = null;
                foreach (var e in spec.Expectations)
                {
                    if (e == null || !e.ClientTargetPick) continue;
                    checkedCount++;
                    if (tmpl == null && council == null) tmpl = LoadCardByCardId(spec.CardId);
                    if (tmpl == null && council == null) { errors.Add($"{spec.CardId}: 卡资源不存在，无法核对目标声明"); break; }

                    // EffectId=null按ChoiceExpectation契约表示打出级选择：只核对卡级目标，
                    // 不能借卡内另一条效果的目标声明放行，也不能冒挂到进场/死亡时机。
                    if (string.IsNullOrEmpty(e.EffectId))
                    {
                        if (e.Timing.HasValue || !HasPlayTargetRule(tmpl, e.ClientTarget))
                            errors.Add($"{spec.CardId}/打出级：缺少对应卡级目标规则或错误声明效果时机");
                        continue;
                    }

                    // 查的是**效果自身的目标声明**（不是卡级 `RequiresTarget`）：
                    // 卡资源的 .tres 里没有 target 字段，目标要求全部来自效果构建器（`EffectData.Target` /
                    // `TargetSlots`）。用卡级标志判断会因为"卡里有别的效果也需要目标"而漏过——
                    // 第一版正是那么写的，负例把 JC008 的目标类别改成 `Seal` 竟然全绿。
                    var data = council != null ? CouncilEffects(council).FirstOrDefault(effect => effect.EffectId == e.EffectId)
                        : FindEffect(tmpl, e.EffectId);
                    if (data == null)
                    {
                        errors.Add($"{spec.CardId}/{e.EffectId ?? "阶段级"}：卡数据里找不到这条效果，无法核对目标声明");
                        continue;
                    }

                    var single = data.Target;
                    bool singleOk = single != null && single.NeedsSelection
                                    && (single.Kind == e.ClientTarget || single.KindAlt == e.ClientTarget);
                    bool slotOk = false;
                    if (!singleOk && data.TargetSlots != null)
                        foreach (var slot in data.TargetSlots)
                            if (slot?.Spec != null
                                && (slot.Spec.Kind == e.ClientTarget || slot.Spec.KindAlt == e.ClientTarget))
                            { slotOk = true; break; }

                    // 还有第三种声明位置：**卡级「打出时选目标」**（`TargetRules`）。
                    // JC050/JC127/JC132 的"选地区"就写在这里——效果本体是 `MassMode.AllInArea`（群体消灭），
                    // 地区是"打出时选定的"从外面传进去的，效果自身不声明 Target.Kind=Area。
                    // 只看效果会把这 3 张判成错，而它们其实是正确实现。
                    bool cardRuleOk = HasPlayTargetRule(tmpl, e.ClientTarget);
                    bool effectAreaOk = e.ClientTarget == Script.Enums.TargetKind.Area
                        && data.Timing == EffectTiming.OnSorceryCast && data.NeedsAreaTarget;

                    // 第四种声明位置：**横置角色作代价**（`EffectData.TapCharacterCostFilter`）。
                    // 卡文「横置一个本方X角色」是**发动代价**，代价不由 `EffectData.Target` 表达；
                    // 消费点 `TurnManager.TryBeginActivationChoiceOnline` 会为它下发
                    // `ChoiceRequest.Kind.SelectTarget`（候选带 UID / 版本 / 卡面投影），客户端走场上点选
                    // ⇒ 客户端**确实**会开选目标交互，只是声明位置落在代价字段上。
                    // 据此认它，不认就等于把 MSWM01④／MSWM03③ 这类"代价横置"整类判成没声明。
                    // 只对 `Character` 生效：否则"选秘社"也能借这个字段蒙过去。
                    bool tapCostOk = e.ClientTarget == Script.Enums.TargetKind.Character
                                     && !string.IsNullOrEmpty(data.TapCharacterCostFilter);

                    if (!singleOk && !slotOk && !cardRuleOk && !effectAreaOk && !tapCostOk)
                        errors.Add($"{spec.CardId}/{e.EffectId}：声明要玩家选「{e.ClientTarget}」，"
                                   + $"但该效果的目标声明不是这一类"
                                   + $"（Target.Kind={single?.Kind} / KindAlt={single?.KindAlt} / "
                                   + $"TargetRules={DescribeRules(tmpl?.TargetRules)} / "
                                   + $"NeedsSelection={single?.NeedsSelection} / 槽数={data.TargetSlots?.Count ?? 0} / "
                                   + $"TapCharacterCostFilter={data.TapCharacterCostFilter}）"
                                   + " ⇒ 客户端不会为它开选目标交互，效果会拿到空目标静默跳过");
                }
            }

            Assert.IsTrue(errors.Count == 0,
                $"客户端选目标的声明与卡数据不一致：{string.Join("；", errors)}（已核对 {checkedCount} 条）");
            Assert.IsTrue(checkedCount > 0,
                "一条「客户端选目标」都没核对到：说明 `ClientTargetPick` 标记没生效，判据形同虚设");
        }

        private static bool HasPlayTargetRule(PlayerCardData tmpl, Script.Enums.TargetKind kind)
        {
            if (tmpl?.TargetRules != null)
                foreach (var rule in tmpl.TargetRules)
                    if (rule != null && rule.Kind == kind) return true;
            return false;
        }

        public void TestStageTargetPick_打出级不能借其他效果或错误类别通过()
        {
            var tmpl = LoadCardByCardId("LC015");
            Assert.IsTrue(HasPlayTargetRule(tmpl, Script.Enums.TargetKind.Council), "真实结附本方秘社的打出目标");
            Assert.IsFalse(HasPlayTargetRule(tmpl, Script.Enums.TargetKind.Character), "进场扫描角色不能冒充打出目标");
            var rules = tmpl.TargetRules;
            try
            {
                tmpl.TargetRules = new Godot.Collections.Array<TargetRule>();
                Assert.IsFalse(HasPlayTargetRule(tmpl, Script.Enums.TargetKind.Council), "删除真实卡级声明必须拒绝，不能借其他能力通过");
            }
            finally { tmpl.TargetRules = rules; }
        }

        private static string DescribeRules(Godot.Collections.Array<TargetRule> rules)
        {
            if (rules == null || rules.Count == 0) return "空";
            var parts = new List<string>();
            foreach (var r in rules) if (r != null) parts.Add(r.Kind.ToString());
            return string.Join("/", parts);
        }

        private static EffectData FindEffect(PlayerCardData tmpl, string effectId)
        {
            if (tmpl?.EffectDataList == null || string.IsNullOrEmpty(effectId)) return null;
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
            return null;
        }

        private static IEnumerable<EffectData> CouncilEffects(CouncilCardData council)
        {
            foreach (var option in council.ActivationOptions)
                if (option?.EffectDataList != null)
                    foreach (var effect in option.EffectDataList)
                        if (effect != null) yield return effect;
            foreach (var effects in new[] { council.StaticEffectList, council.OpeningEffectList, council.TurnStartEffectList })
                if (effects != null)
                    foreach (var effect in effects)
                        if (effect != null) yield return effect;
        }

        // ==================== 判据 ④ 卡号有效 + 覆盖率盘点 ====================

        /// <summary>
        /// 盘点（非门禁）：把"登记了多少 / 其中多少条 Kind 待确认 / 多少条有行为用例"打出来。
        /// 这几个数字是 A2 之后要继续推进的清单，不该靠人记。
        /// </summary>
        public void TestCoverageReport()
        {
            int withWindow = 0, withoutWindow = 0, expectations = 0;
            int kindPending = 0, verified = 0;
            var pendingKinds = new List<string>();

            foreach (var kv in ChoiceSpecTable.All)
            {
                var spec = kv.Value;
                if (!spec.HasChoiceWindow) { withoutWindow++; continue; }
                withWindow++;
                if (!string.IsNullOrEmpty(spec.VerifiedBy)) verified++;
                foreach (var e in spec.Expectations)
                {
                    expectations++;
                    if (!e.Kind.HasValue)
                    {
                        kindPending++;
                        pendingKinds.Add($"{spec.CardId}/{e.EffectId ?? "阶段级"}");
                    }
                }
            }

            GD.Print($"[ChoiceSpec] 已登记 {ChoiceSpecTable.All.Count} 张："
                + $"有窗 {withWindow} / 无窗 {withoutWindow}；期望 {expectations} 条；"
                + $"Kind 待确认 {kindPending} 条；有行为用例 {verified} 张");
            if (kindPending > 0)
                GD.Print($"[ChoiceSpec] Kind 待确认清单（下一批要补行为用例）：{string.Join("、", pendingKinds)}");

            Assert.IsTrue(ChoiceSpecTable.All.Count >= 27,
                $"登记数 {ChoiceSpecTable.All.Count} 少于 A2 分母 27（含决策句式的 JC 卡数）");
            Assert.IsTrue(withWindow > 0, "所有卡都被判成「无决策窗」——判读明显有问题");
        }

        // ==================== 判据 ⑤ 比对器本身 ====================

        /// <summary>
        /// 验证 `ChoiceSpecAssert.Verify` 的比对逻辑（正例通过 / 时机不符报缺 / 多出未声明的窗报多）。
        ///
        /// 为什么要单独测一个"测试工具"：`Verify` 是卡级行为用例的入口，若它自己写错了，
        /// 以后每张卡都会得到一个假的"通过"。探针记录用构造数据，不依赖真实对局——
        /// 这里验的是**比对规则**，真实卡的场景验证是另一件事（见 `TestCoverageReport` 的「有行为用例」计数）。
        /// </summary>
        public void TestSpecAssertMatchesProbeRecords()
        {
            var spec = new ChoiceSpec
            {
                CardId = "JC121",
                HasChoiceWindow = true,
                Expectations = new List<ChoiceExpectation>
                {
                    new ChoiceExpectation
                    {
                        EffectId = "JC121_C_EnterAttachToLocalAlly",
                        Timing = EffectTiming.EnterTrigger,
                        Kind = ChoiceRequest.Kind.SelectTarget,
                        Optional = false,
                    },
                },
            };

            // 正例：时机、效果、类型全对上
            var ok = new ChoiceProbe();
            ok.Records.Add(new ChoiceProbe.Record
            {
                Kind = ChoiceRequest.Kind.SelectTarget,
                Resolving = true,
                SourceUid = "JC121_kongmingyushou",
                EffectId = "JC121_C_EnterAttachToLocalAlly",
                Timing = EffectTiming.EnterTrigger,
            });
            ChoiceSpecAssert.Verify(ok, spec);

            // 负例 1：时机不符 ⇒ 必须报"缺少声明的决策窗"（不能静默通过）
            var wrongTiming = new ChoiceProbe();
            wrongTiming.Records.Add(new ChoiceProbe.Record
            {
                Kind = ChoiceRequest.Kind.SelectTarget,
                Resolving = true,
                SourceUid = "JC121_kongmingyushou",
                EffectId = "JC121_C_EnterAttachToLocalAlly",
                Timing = EffectTiming.OnCardDied,
            });
            AssertThrows(() => ChoiceSpecAssert.Verify(wrongTiming, spec), "时机不符");

            // 负例 2：多出一个未声明的窗 ⇒ 必须报"多"
            var extra = new ChoiceProbe();
            extra.Records.Add(new ChoiceProbe.Record
            {
                Kind = ChoiceRequest.Kind.SelectTarget, Resolving = true,
                SourceUid = "JC121_kongmingyushou", EffectId = "JC121_C_EnterAttachToLocalAlly",
                Timing = EffectTiming.EnterTrigger,
            });
            extra.Records.Add(new ChoiceProbe.Record
            {
                Kind = ChoiceRequest.Kind.NumberInput, Resolving = true,
                SourceUid = "JC121_kongmingyushou", EffectId = "JC121_C_EnterAttachToLocalAlly",
                Timing = EffectTiming.EnterTrigger,
            });
            AssertThrows(() => ChoiceSpecAssert.Verify(extra, spec), "出现了未声明的决策窗");

            // 负例 3：声明"无窗"但实际弹了 ⇒ 必须报
            var noWindow = new ChoiceSpec { CardId = "JC121", HasChoiceWindow = false, NoWindowReason = "测试用" };
            AssertThrows(() => ChoiceSpecAssert.Verify(ok, noWindow), "声明为无决策窗");
        }

        private static void AssertThrows(System.Action action, string what)
        {
            bool threw = false;
            try { action(); }
            catch (AssertFailedException) { threw = true; }
            Assert.IsTrue(threw, $"期望「{what}」被判定为失败，但比对器放过了它（假通过比失败更危险）");
        }

        // ==================== 判据 ⑦ 文本来自资源生成（不再手抄） ====================

        /// <summary>
        /// 【第三轮 §四.3「ChoiceSpec 生成视图」】卡名／卡文必须能从 `.tres` **生成**出来，
        /// 且声明表里若还抄着文本，必须与资源**逐字一致**。
        ///
        /// 为什么单独立一条：声明表里 60 余条手抄文本此前**没有任何判据看它**——
        /// `EffectId`／`Timing` 一致不代表"这条声明是为那句话登记的"。卡文改了、表没跟上，
        /// 所有现有判据照样全绿，而登记表已经变成误导。
        /// </summary>
        public void TestSpec文本由资源生成且手抄不许漂移()
        {
            // 范围：**XQ 包**（本轮新增登记的所在包）。JC／JZ／WM 等 60 余条的手抄缓存退役不在本轮，
            // 但它们的"不许漂移"仍由同一条判据的机制保证——只是本用例先只喂 XQ，避免
            // 一次性加载 69 个模板触发 mono 的 GC 终结崩溃（Godot 对象在 finalizer 里被回收，
            // `Condition "gchandle.is_released()" is true`，已实测复现两次）。
            var xqSpecs = new List<ChoiceSpec>();
            foreach (var kv in ChoiceSpecTable.All)
                if (kv.Key.StartsWith("XQ", System.StringComparison.Ordinal)) xqSpecs.Add(kv.Value);
            Assert.IsTrue(xqSpecs.Count >= 8, $"XQ 应至少登记 8 张（实际 {xqSpecs.Count}）");

            var res = ChoiceSpecTextSource.Build(xqSpecs, ChoiceSpecTextSource.LoadByCardId);

            Assert.AreEqual(0, res.Missing.Count,
                "以下 CardId 在卡资源里找不到（拼错或卡被删）：" + string.Join("、", res.Missing));
            Assert.AreEqual(0, res.Drift.Count,
                "声明表里手抄的卡名／卡文与资源不一致：" + string.Join("；", res.Drift));
            Assert.AreEqual(xqSpecs.Count, res.Views.Count,
                "每一条声明都应该生成出一条文本视图（数量不等说明有声明被漏掉）");

            foreach (var v in res.Views)
                Assert.IsFalse(string.IsNullOrEmpty(v.CardText), $"{v.CardId}: 生成视图的卡文不得为空");

            // 迁移口径：**新登记的一律不抄**（文本只由本视图提供）。这 6 张是本轮新增的 XQ 覆盖，
            // 它们必须证明"不抄也能拿到文本"这条路径真的通了。
            foreach (var id in new[] { "XQ013", "XQ015", "XQ032", "XQ033", "XQ045", "XQ048" })
            {
                var v = res.Views.Find(x => x.CardId == id);
                Assert.IsNotNull(v, $"{id}: 应有文本视图");
                Assert.IsFalse(v.TableCopiedText, $"{id}: 新登记条目**不得**再手抄卡文（应由资源生成）");
                Assert.IsFalse(string.IsNullOrEmpty(v.CardTextWithoutFaq), $"{id}: 资源正文不得为空");
            }
        }

        /// <summary>
        /// 【判据⑦的负例】故意把一条声明的卡文写错 ⇒ 漂移判定必须报出来。
        /// 没有这条，"实现成永远返回空漂移"也能让上一条全绿。
        /// </summary>
        public void Test生成视图漂移判定能变红()
        {
            var bogus = new ChoiceSpec
            {
                CardId = "XQ048",
                CardName = "街头演说家",
                CardText = "这段卡文是编的：进场触发抽七张牌。",
                HasChoiceWindow = false,
                NoWindowReason = "负例用（不参与登记表）",
            };

            var res = ChoiceSpecTextSource.Build(new[] { bogus }, ChoiceSpecTextSource.LoadByCardId);
            Assert.AreEqual(0, res.Missing.Count, "前置：XQ048 资源存在");
            Assert.AreEqual(1, res.Drift.Count, "★写错的卡文必须被判为漂移（否则判据形同虚设）");
            Assert.IsTrue(res.Drift[0].Contains("XQ048"), "漂移信息应点名卡号，便于定位");
        }

        // ==================== 工具（与 JCEffectSelfAuditTests 同一口径） ====================

        private static List<string> AllCardFiles()
        {
            var files = new List<string>();
            foreach (var dir in ScanDirs)
                foreach (var f in DirAccess.GetFilesAt(dir))
                    if (!string.IsNullOrEmpty(f) && f.EndsWith(".tres")) files.Add(dir + f);
            files.Sort();
            return files;
        }

        private static PlayerCardData LoadCard(string path)
        {
            Cards.Effects.AllEffects.RegisterAll();
            var tmpl = ResourceLoader.Load<PlayerCardData>(path);
            if (tmpl != null)
            {
                LoadedTemplates.Add(tmpl);
                CardEffectFactory.EnsureEffects(tmpl);
            }
            return tmpl;
        }

        private static PlayerCardData LoadCardByCardId(string cardId)
        {
            if (string.IsNullOrEmpty(cardId)) return null;
            // 登记表已包含 JZ；按卡号定位所属包，不能继续只在 JC 目录找。
            string pack = cardId.StartsWith("ZH", System.StringComparison.Ordinal)
                ? cardId.Substring(2, 2) : cardId.Substring(0, 2);
            string dir = "res://Cards/Data/PlayerCards/" + pack + "/";
            Cards.Effects.AllEffects.RegisterAll();
            foreach (var f in DirAccess.GetFilesAt(dir))
                if (f.StartsWith(cardId + "_", System.StringComparison.Ordinal))
                {
                    return LoadCard(dir + f);
                }
            return null;
        }

        private static string CardIdOf(string path)
        {
            string file = path.GetFile();          // 扫描范围扩到多目录后，卡号只能从**文件名**取
            int i = file.IndexOf('_');
            return i > 0 ? file.Substring(0, i) : null;
        }

        /// <summary>卡文（**去掉 FAQ 段**）：FAQ 是解释性文字，常提到别的词条，会造成误报。</summary>
        internal static string CardTextWithoutFaq(PlayerCardData tmpl)
        {
            var sb = new System.Text.StringBuilder();
            if (tmpl?.Effects != null)
                foreach (var line in tmpl.Effects)
                    if (!string.IsNullOrEmpty(line)) sb.Append(line).Append(' ');
            string s = sb.ToString();
            int faq = s.IndexOf("FAQ：", System.StringComparison.Ordinal);
            return faq >= 0 ? s.Substring(0, faq) : s;
        }

        /// <summary>
        /// 【批4④】空候选窗判据**自身**的负例：候选为 0 的"取目标窗"必须被 `Verify` 拒绝。
        ///
        /// 为什么要单独立一条：这条判据是**通用**的（不依赖任何卡的声明），一旦它失效，
        /// 所有走 `Verify` 的卡会一起失去"窗里到底有没有东西"的保护，而其它用例仍然全绿。
        /// 构造数据里 `OptionCount = 0` 就是探针实际观察到的"候选为空"。
        /// </summary>
        public void TestEmptyOptionWindowMustBeRejected()
        {
            var spec = new ChoiceSpec
            {
                CardId = "AUDIT_EMPTY",
                HasChoiceWindow = true,
                Expectations = new List<ChoiceExpectation>
                {
                    new ChoiceExpectation { EffectId = "AUDIT_EMPTY_1", Kind = ChoiceRequest.Kind.SelectTarget },
                },
            };

            var empty = new ChoiceProbe();
            empty.Records.Add(new ChoiceProbe.Record
            {
                Kind = ChoiceRequest.Kind.SelectTarget,
                SourceUid = "AUDIT_EMPTY",
                EffectId = "AUDIT_EMPTY_1",
                OptionCount = 0,
                // 声明里没写 Timing ⇒ 视为阶段级，故 Resolving 必须为 false（见 ChoiceSpecAssert.Matches）
                Resolving = false,
            });
            AssertThrows(() => ChoiceSpecAssert.Verify(empty, spec), "候选为空");

            var one = new ChoiceProbe();
            one.Records.Add(new ChoiceProbe.Record
            {
                Kind = ChoiceRequest.Kind.SelectTarget,
                SourceUid = "AUDIT_EMPTY",
                EffectId = "AUDIT_EMPTY_1",
                OptionCount = 1,
                Resolving = false,
            });
            ChoiceSpecAssert.Verify(one, spec);   // 有候选 ⇒ 正常通过（证明判据不是"一律报错"）
        }

        internal static bool ContainsDecisionPhrase(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var p in DecisionPhrases)
                if (text.Contains(p)) return true;
            return false;
        }
    }
}
