using System;
using System.Collections.Generic;
using Script.Data.Effects;
using Script.Net;

namespace Script.Tests
{
    /// <summary>决策窗的关闭原因（《测试规范》§七之三 P4′）。</summary>
    public enum ChoiceCloseReason
    {
        /// <summary>玩家作答且服务端接受（正常路径）。</summary>
        Answered,
        /// <summary>玩家作答但服务端拒绝（越权 / 过期 / 非法）。**必须可见**。</summary>
        Rejected,
        /// <summary>玩家主动取消。</summary>
        CancelledByPlayer,
        /// <summary>服务端等满超时（与主动取消必须可区分）。</summary>
        TimedOut,
        /// <summary>服务端自行推进，请求作废。</summary>
        ServerConsumed,
    }

    /// <summary>
    /// 【A1】一张卡**一处**决策窗的期望值。
    /// 一条 expectation 对应"某条效果的某一步会问玩家一次"。
    /// </summary>
    /// <summary>
    /// 决策请求由**谁发起**（实现位置）。
    /// 与 `EffectTiming`（卡文时机）是两个维度：同一条"进场触发"的效果，
    /// 若需要玩家选目标，选目标窗由 `TurnManager` 在入堆栈前发起，而效果内的第二问由 `EffectEngine` 发起。
    /// 断言"正确时间弹出"看的是 `EffectTiming`，本枚举只用于区分"这个窗在哪一步"。
    /// </summary>
    public enum ChoicePhase
    {
        /// <summary>不限制（默认）。</summary>
        Any = 0,
        /// <summary>
        /// 阶段编排发起：触发排序窗、入堆栈前选目标、模式选择。请求自带**实例** UID。
        /// </summary>
        TurnManager = 1,
        /// <summary>
        /// 引擎发起：效果结算内部，**或结算挂起期间等待输入**（数值 / 0-1 确认 / 预测）。
        /// 后者不在 `ResolveEffect` 调用栈内（`Resolving == false`），但归属仍是那条效果。
        /// </summary>
        EffectEngine = 2,
    }

    public sealed class ChoiceExpectation
    {
        /// <summary>
        /// 来源效果的 `EffectId`（卡内唯一，见判据⑳）。
        /// `null` = 该窗不在任何效果结算内（打出时选目标 / 额外费用 / 激活代价），此时 `Timing` 也必须为 null。
        /// </summary>
        public string EffectId;

        /// <summary>
        /// 期望的时机：该 `EffectId` 对应的 `EffectData.Timing`。
        /// `null` = 阶段级/打出级请求（探针记录里 `Resolving == false`）。
        /// **静态校验会核对它与卡数据是否一致**——这是三个期望值里唯一能被机器证伪的一项。
        /// </summary>
        public EffectTiming? Timing;

        /// <summary>
        /// 期望的请求类型。`null` = 尚未由行为用例确认（不要猜一个填上去：
        /// 填错比留空更糟，假信息会让下一个人以为这条已经验过）。
        /// </summary>
        public ChoiceRequest.Kind? Kind;

        /// <summary>玩家能否取消（卡文写了"你可以"、或候选为空时可零选）。</summary>
        public bool Optional = true;

        /// <summary>期望的关闭原因。</summary>
        public ChoiceCloseReason CloseReason = ChoiceCloseReason.Answered;

        /// <summary>
        /// 期望的**发起方**（实现位置）。`Any` ＝不限制。
        ///
        /// 为什么要分这一维：`Timing` 回答"卡文什么时候该问"，`Phase` 回答"引擎的哪一侧在问"。
        /// 实测三种形态：JC004 选目标＝`TurnManager`（入栈前）；JC104 预测＝`EffectEngine`（结算内）；
        /// JC083 数值＝`EffectEngine`（挂起续算，`Resolving` 为 false 但归属仍是那条效果）。
        /// 用 `Resolving` 当"时机对不对"的判据会把正确的实现判成错的。
        /// </summary>
        public ChoicePhase Phase = ChoicePhase.Any;

        /// <summary>判读依据：卡文片段 / 为什么是这个时机 / Kind 待确认的原因。</summary>
        public string Note;

        /// <summary>
        /// 【2026-10-29·通道拆分】**这个窗到底经不经过服务端**。
        ///
        /// 实测发现两类完全不同的"窗"，此前被混在同一张表里：
        ///  · `ServerRequest`（默认）——服务端下发 `ChoiceRequest`，客户端回包。探针能观测、`Verify` 能比对。
        ///    （触发排序、预测、弃牌、对手的强制选择、可选支付、数值窗…）
        ///  · `ClientTargetPick`——**客户端"拖卡到目标上"**，服务端只收到一个带 `targetUid` 的打出意图，
        ///    **全程没有请求、没有回包**。17 张 `OnSorceryCast` 的"选目标"全是这一类
        ///    （依据：`ArenaOl` 打牌入口按 `GetRequiresTarget()` 读落点，`TurnManager.PlayCard` 拿目标直接结算，
        ///    实测这些卡打出后 `ChoiceProbe` 记录为 0）。
        ///
        /// 为什么必须分开：把 ClientTargetPick 也当 ServerRequest 验，会让这些卡**永远红**
        /// （等一个永远不会来的请求），最后只能整条豁免——那等于关掉判据。
        /// 分开之后，这类窗改由 `ChoiceSpecAuditTests` 判**卡数据元数据**：
        /// 卡文说要选目标 ⇒ 卡上必须真的声明了目标要求（`GetRequiresTarget()` / `GetAllowedTargets()`）。
        /// </summary>
        public bool ClientTargetPick;

        /// <summary>`ClientTargetPick == true` 时：客户端让玩家点的**目标类别**（据此核对卡数据的目标声明）。</summary>
        public Script.Enums.TargetKind ClientTarget = Script.Enums.TargetKind.None;
    }

    /// <summary>
    /// 【A1】一张卡的决策窗声明。
    ///
    /// 存在理由（用户 2026-10-29）：前端 BUG 高发是因为"窗弹没弹、什么时候弹、什么时候关"没人写清楚。
    /// 机制层（`ChoiceLifecycleTests`）只能证明"面板只能由服务端请求驱动"，
    /// **每张卡的时机对不对必须由该卡自己的声明回答**。
    ///
    /// `HasChoiceWindow == false` 也是有效结论：卡文里可能出现"改为/指定"等词但并不弹窗
    /// （替代语义、FAQ 措辞、能力描述里的"被指定为目标"）。这种卡必须写 `NoWindowReason`，
    /// 而不是留空——留空无法区分"判过、不需要"和"没判"。
    /// </summary>
    public sealed class ChoiceSpec
    {
        /// <summary>卡号（`JC004` / `MSJC010`）。</summary>
        public string CardId;

        /// <summary>卡名（便于评审对照）。</summary>
        public string CardName;

        /// <summary>卡文原文（去掉换行）。填表时直接从 `.tres` 的 `Effects` 拷贝，评审时不用再翻卡。</summary>
        public string CardText;

        /// <summary>这张卡是否会弹决策窗。</summary>
        public bool HasChoiceWindow;

        /// <summary>`HasChoiceWindow == false` 时必须给出理由。</summary>
        public string NoWindowReason;

        /// <summary>已验证该声明的用例名（null = 尚只有静态校验，没有行为用例）。</summary>
        public string VerifiedBy;

        public List<ChoiceExpectation> Expectations = new List<ChoiceExpectation>();
    }

    /// <summary>【A1】全部卡的决策窗声明表（数据见 `ChoiceSpecs.JC.cs`）。</summary>
    public static class ChoiceSpecTable
    {
        private static readonly Dictionary<string, ChoiceSpec> _specs =
            new Dictionary<string, ChoiceSpec>(StringComparer.Ordinal);
        private static bool _loaded;

        /// <summary>加载数据表（幂等；测试与自审计共用同一份）。</summary>
        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            foreach (var spec in ChoiceSpecs.Build())
            {
                if (spec == null || string.IsNullOrEmpty(spec.CardId)) continue;
                _specs[spec.CardId] = spec;
            }
        }

        public static void Clear()
        {
            _specs.Clear();
            _loaded = false;
        }

        public static ChoiceSpec Get(string cardId)
        {
            EnsureLoaded();
            return cardId != null && _specs.TryGetValue(cardId, out var s) ? s : null;
        }

        public static IReadOnlyDictionary<string, ChoiceSpec> All
        {
            get { EnsureLoaded(); return _specs; }
        }

        /// <summary>
        /// 自洽校验（不读卡资源）：只查"声明内部有没有矛盾"。
        /// 与卡数据的一致性由 `ChoiceSpecAuditTests` 负责（那边能加载 `.tres` 与效果构建器）。
        /// </summary>
        public static List<string> ValidateSelfConsistency()
        {
            EnsureLoaded();
            var errors = new List<string>();
            foreach (var kv in _specs)
            {
                var s = kv.Value;
                if (s.CardId != kv.Key)
                    errors.Add($"{kv.Key}: CardId 与键不一致（{s.CardId}）");

                if (!s.HasChoiceWindow)
                {
                    if (string.IsNullOrEmpty(s.NoWindowReason))
                        errors.Add($"{s.CardId}: 声明无决策窗但没写 NoWindowReason（无法区分「判过」与「没判」）");
                    if (s.Expectations != null && s.Expectations.Count > 0)
                        errors.Add($"{s.CardId}: 声明无决策窗却又列了 {s.Expectations.Count} 条期望");
                    continue;
                }

                if (s.Expectations == null || s.Expectations.Count == 0)
                {
                    errors.Add($"{s.CardId}: 声明有决策窗但没有列任何期望");
                    continue;
                }

                for (int i = 0; i < s.Expectations.Count; i++)
                {
                    var e = s.Expectations[i];
                    string where = $"{s.CardId}#{i + 1}";
                    if (e == null) { errors.Add($"{where}: 空期望"); continue; }
                    if (e.EffectId == null && e.Timing != null)
                        errors.Add($"{where}: EffectId 为空时 Timing 必须为空（Timing 是效果的属性，不是阶段属性）");
                    if (e.Kind == null && string.IsNullOrEmpty(e.Note))
                        errors.Add($"{where}: Kind 未定却没写 Note（必须说明待确认什么，否则没人会回来补）");
                    if (e.ClientTargetPick)
                    {
                        if (e.Kind != null)
                            errors.Add($"{where}: 声明为客户端选目标（无服务端请求），Kind 必须为空——"
                                       + "它不是任何一种 ChoiceRequest.Kind，填上会让下一个人以为探针能验");
                        if (e.ClientTarget == Script.Enums.TargetKind.None)
                            errors.Add($"{where}: 客户端选目标必须写 ClientTarget（否则无法核对卡数据的目标声明）");
                    }
                    else if (e.ClientTarget != Script.Enums.TargetKind.None)
                    {
                        errors.Add($"{where}: 只给了 ClientTarget 却没标记 ClientTargetPick（半开状态迟早出错）");
                    }
                    if (!e.Optional && e.CloseReason == ChoiceCloseReason.CancelledByPlayer)
                        errors.Add($"{where}: 不可取消的窗不可能以「玩家取消」关闭");
                    if (e.CloseReason == ChoiceCloseReason.Rejected && e.Optional)
                        errors.Add($"{where}: Rejected 不是正常关闭路径，不要写进期望（拒绝可见性由 P4′ 用例统一守）");
                }
            }
            return errors;
        }
    }

    /// <summary>【A1】用探针记录比对声明（行为用例用；`--only` 子集也能跑）。</summary>
    public static class ChoiceSpecAssert
    {
        /// <summary>
        /// 校验"本次跑出来的窗"与声明一致：**不多、不少、时机对得上**。
        /// 顺序无关（同一卡的两个窗谁先谁后由结算决定，不写死在声明里）。
        /// </summary>
        public static void Verify(ChoiceProbe probe, string cardId)
        {
            var spec = ChoiceSpecTable.Get(cardId);
            Assert.IsTrue(spec != null, $"{cardId} 没有登记 ChoiceSpec（见 Script/Tests/ChoiceSpecs.JC.cs）");
            Verify(probe, spec);
        }

        /// <summary>显式给定声明（用于"合成场景"验证比对器本身可用，不查表）。</summary>
        public static void Verify(ChoiceProbe probe, ChoiceSpec spec)
        {
            Assert.IsTrue(spec != null, "Verify 需要一份声明");
            string cardId = spec.CardId;
            var actual = probe.ForSource(cardId);

            // 【批4④·候选集】"需要选一个"的窗，候选不得为空。
            //
            // 为什么放在通用校验里而不是逐条声明：候选数不需要"期望值"就能判——为 0 一定是错的
            // （玩家会看到一个点不动的弹窗，或者效果被静默跳过）。腾讯文档 B-JC043-2
            // 「场上没合法目标也进堆叠了」正是这一类；现有用例几乎都只断言"窗弹了没有"，
            // 从不看"窗里有没有东西"，所以它长期绿着。
            //
            // 用**白名单**（必须有候选的 Kind）而不是黑名单：新增 Kind 默认不检查，不会误报。
            var emptyWindows = new List<string>();
            foreach (var r in actual)
            {
                if (r.OptionCount != 0) continue;   // -1＝未知（手工构造），不判；只有确认为 0 才是空窗
                if (!MustHaveOptions(r.Kind)) continue;
                emptyWindows.Add($"{r.Kind}@{r.EffectId ?? "阶段级"}");
            }
            Assert.AreEqual(0, emptyWindows.Count,
                $"{cardId} 弹出了**候选为空**的决策窗：{string.Join("；", emptyWindows)}。"
                + "这等于给玩家一个点不动的窗（或效果被静默跳过）——要么该窗不该弹，要么候选枚举漏了。");

            if (!spec.HasChoiceWindow)
            {
                Assert.AreEqual(0, actual.Count,
                    $"{cardId} 声明为「无决策窗」（{spec.NoWindowReason}），但实际弹了 {actual.Count} 个：{Join(actual)}");
                return;
            }

            var pool = new List<ChoiceProbe.Record>(actual);
            var missing = new List<string>();
            int clientOnly = 0;
            foreach (var e in spec.Expectations)
            {
                // 客户端"拖卡选目标"不产生任何服务端请求（见 `ChoiceExpectation.ClientTargetPick`），
                // 拿它去等记录只会永远红。它的判据在 `ChoiceSpecAuditTests`（核对卡数据的目标声明）。
                if (e.ClientTargetPick) { clientOnly++; continue; }
                int idx = pool.FindIndex(r => Matches(r, e));
                if (idx < 0) { missing.Add(Describe(e)); continue; }
                pool.RemoveAt(idx);
            }

            Assert.AreEqual(0, missing.Count,
                $"{cardId} 缺少声明的决策窗：{string.Join("；", missing)}（实际：{Join(actual)}）");
            Assert.AreEqual(0, pool.Count,
                $"{cardId} 出现了未声明的决策窗：{Join(pool)}（声明：{spec.Expectations.Count - clientOnly} 条服务端窗）");

            if (clientOnly > 0 && clientOnly == spec.Expectations.Count)
            {
                // 全卡只有客户端选目标 ⇒ 本卡在网关侧**没有可验的窗**。
                // 明确说出来，避免被当成"已验证通过"（这正是"绿得没意义"的来源）。
                Godot.GD.Print($"[ChoiceSpec] {cardId}：声明全部为客户端选目标（无服务端请求），"
                               + "网关侧无可验窗；目标声明由 `ChoiceSpecAuditTests` 核对卡数据。");
            }
        }

        private static bool Matches(ChoiceProbe.Record r, ChoiceExpectation e)
        {
            // 时机先对齐：EffectId/Timing 是"哪条效果"，Kind 是"问什么"。
            //
            // 【2026-10-29 修正】原实现要求"声明了 Timing 就必须 `Resolving`"，即把
            // `Resolving`（在不在结算深度内）当成了"时机对不对"的判据。真实卡跑下来发现这是错的：
            // 触发类卡（JC004）的选目标在**入堆栈之前**由 `TurnManager` 发起，那时引擎不在结算内，
            // 但它确实是"进场触发"问的——归因靠探针从 `SourceUid` 反查卡数据（见 `ChoiceProbe.ResolveFromTemplate`）。
            // 现在 `Timing` 只比对时机值，发生阶段交给 `Phase` 单独声明。
            if (e.Timing == null)
            {
                if (r.Resolving) return false;                  // 声明阶段级，实际在效果内 ⇒ 不是同一条
            }
            else
            {
                if (r.Timing != e.Timing) return false;
                if (!string.IsNullOrEmpty(e.EffectId) && r.EffectId != e.EffectId) return false;
            }
            if (e.Kind.HasValue && r.Kind != e.Kind.Value) return false;
            if (e.Phase != ChoicePhase.Any && r.Phase != e.Phase) return false;
            return true;
        }

        /// <summary>
        /// 哪些 `Kind` 的窗**一定**要带候选（空候选必是 bug）。
        ///
        /// 刻意用**白名单**而不是黑名单：新增一个 Kind 时，它默认不被检查 ⇒ 不会误报，
        /// 但也意味着"新 Kind 想被这条判据保护，必须显式加进来"。这是有意的取舍
        /// （误报会让人把判据关掉，漏报只会让人少一层保护）。
        /// </summary>
        private static bool MustHaveOptions(ChoiceRequest.Kind kind)
        {
            switch (kind)
            {
                case ChoiceRequest.Kind.SelectTarget:
                case ChoiceRequest.Kind.SelectHandCard:
                case ChoiceRequest.Kind.SelectDeckCard:
                case ChoiceRequest.Kind.SelectZoneCard:
                case ChoiceRequest.Kind.SelectTriggerOrder:
                case ChoiceRequest.Kind.ForceChoice:
                case ChoiceRequest.Kind.PayOrTap:
                case ChoiceRequest.Kind.SelectEffectMode:
                case ChoiceRequest.Kind.InspectCards:
                case ChoiceRequest.Kind.CombatStrength:
                    return true;
                default:
                    return false;
            }
        }

        private static string Describe(ChoiceExpectation e)
            => $"{e.Kind?.ToString() ?? "Kind?"}@{e.EffectId ?? "阶段级"}"
               + (e.Timing.HasValue ? $":{e.Timing}" : "");

        private static string Join(IEnumerable<ChoiceProbe.Record> list)
            => string.Join(" | ", new List<ChoiceProbe.Record>(list));
    }
}
