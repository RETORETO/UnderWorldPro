using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;

namespace Script.Manager
{
    /// <summary>哪条规则要求这次规则性牺牲（决定候选集合、提示文案与牺牲口径）。</summary>
    public enum RuleSacrificeKind
    {
        /// <summary>【领袖】同一控制者场上至多 1 个领袖（规则书 16.3.10）。</summary>
        Leader,
        /// <summary>【道途】同一玩家至多操控 1 个道途（JC034 印刷规则）。</summary>
        Path,
        /// <summary>【独有身份】同一控制者场上同 `UniqueField` 至多 1 张（2.6 / 17.5）。</summary>
        Unique,
    }

    /// <summary>
    /// 【SYS-01·2026-11-25·规则牺牲持锁】**领袖／道途／独有**三条规则的**唯一调度器**。
    ///
    /// 修的是什么（用户报障「领袖不开锁」）：三条规则原来各写一条异步链，只有
    /// `AskViaGatewayAsync` 的**请求与回包等待**在 `HoldDecisionAsync` 之内；回包后的
    /// **复检、牺牲、重复收敛、状态提交**都在持锁范围外（`LeaderRule.cs:105` / `PathRule.cs:88` /
    /// `UniqueRule.cs:110`）。于是：
    ///  · 回包一落地锁就松开，牺牲落地的瞬间对手已经可以出牌／让过（"不开锁"）；
    ///  · 牺牲产生的死亡触发与本次操作的触发**不同批**，排序窗可能抢在牺牲落地之前弹；
    ///  · 同一角色同时触发领袖与独有时，两条异步链**并发启动**，两个选择窗叠在一起；
    ///  · 死亡监听作用域（`CardManager.BeginDeathListenerScope`）挂在原子段上，规则牺牲跑在段外
    ///    ⇒ 一次"规则牺牲 + 它引发的连锁死亡"不是一个操作组。
    ///
    /// 现在（方案 §实施工作 1–3）：
    ///  · **原子段所有权**：在**同步段内、任何 await 之前**从 `TurnManager` 取一段
    ///    `BeginAtomicSection()`，覆盖"选择前快照 → 请求等待 → 回包复检 → 牺牲 → 重复收敛 → 状态提交"；
    ///    同一持有者在 `finally` 调 `ReleaseAtomicAndFlushTriggers()` 配对释放。外层操作仍在跑时
    ///    （分段计数 &gt; 1）继续持有，绝不在这里掀掉外层的锁。
    ///  · **统一收敛**：三条规则不再各自起异步链，`Request(...)` 只登记"该控制者需要收敛哪条规则"，
    ///    由本类**一个**循环逐轮重算全部冲突（顺序固定：领袖 → 道途 → 独有），一次只挂一个有效请求，
    ///    直到没有冲突为止。新增落点只需再调一次 `Request`，不会多出一条并发链。
    ///  · **权威复检**：每轮重算合法候选（控制者／区域／身份／规则是否仍生效都体现在成员资格里），
    ///    再叠版本与请求归属校验；旧 UID 失效 ⇒ 按既有"确定性兜底"口径落地；冲突已消失 ⇒ 停止。
    ///  · **异常出口**：关窗／取消／超时／网关异常沿用既有兜底；换局（`TurnManager.Reset`）后
    ///    迟到回包既不落地也不解锁（分段计数已随换局归零）。
    ///
    /// 明确**不用** `BeginTriggerBatch` 充当规则层持锁：那个只延迟排序，既不挡对手行动，
    /// 也不打开死亡监听作用域（旧 `LeaderRule` 就是这么写的，是"不开锁"的直接原因）。
    /// </summary>
    public sealed class RuleSacrificeScheduler
    {
        /// <summary>一个"待收敛"的请求：哪条规则、哪个控制者、触发它的那张卡。</summary>
        private sealed class Pending
        {
            public RuleSacrificeKind Kind;
            public int ControllerId;
            public CardInstance Newest;      // 触发本次检查的卡（确定性兜底优先牺牲它）
        }

        /// <summary>本轮真正要问玩家的一次冲突（候选已在**此刻**重算过）。</summary>
        private sealed class Conflict
        {
            public RuleSacrificeKind Kind;
            public int ControllerId;
            public CardInstance Newest;
            public string Identity;          // 仅 Unique 用
            public List<CardInstance> Candidates;
        }

        private readonly List<Pending> _requests = new List<Pending>();

        /// <summary>本会话内"规则拒绝牺牲"（替代/防止效果）的卡，避免同一张卡被反复挑中而空转。</summary>
        private readonly HashSet<string> _blocked = new HashSet<string>();

        private bool _running;
        private int _epoch;
        private int _sessionSeq;

        /// <summary>收敛轮数上限（防呆）：正常 3 个控制者 × 3 条规则 × 每条最多 (张数-1) 轮，远小于此值。</summary>
        private const int MaxRounds = 16;

        /// <summary>是否有规则裁决正在飞（用例断言"同一时刻只有一个有效请求"的公开判据）。</summary>
        public bool IsSessionRunning => _running;

        /// <summary>
        /// 【唯一入口】某条规则在某个落点发现"可能超限"时调用。
        ///
        /// 调用方只负责"这张卡刚刚落场／翻正／换控制者，且它是该规则关心的种类"这一层筛除；
        /// **是否真的超限、候选是谁、要不要问、问完怎么收敛**全部由本类在**此刻的场面**上重算——
        /// 这正是"每轮重算合法候选"的要求（不要相信调用方传来的候选快照）。
        /// </summary>
        public static void Request(RuleSacrificeKind kind, CardManager cm, EffectEngine ee,
            int controllerId, CardInstance newest)
        {
            if (controllerId <= 0) return;
            var manager = cm ?? CardManager.Instance;
            manager?.RuleSacrifices.Enqueue(kind, manager, ee, controllerId, newest);
        }

        private void Enqueue(RuleSacrificeKind kind, CardManager manager, EffectEngine ee,
            int controllerId, CardInstance newest)
        {
            var req = _requests.Find(r => r.Kind == kind && r.ControllerId == controllerId);
            if (req == null)
            {
                req = new Pending { Kind = kind, ControllerId = controllerId };
                _requests.Add(req);
            }
            if (newest != null) req.Newest = newest;

            if (_running)
            {
                // 已有一条裁决在飞：并进同一个收敛循环（**不**另起异步链 ⇒ 不会出现两个选择窗）。
                GD.Print($"[规则牺牲] ⏳ 已有裁决在飞，{Label(kind)}/玩家{controllerId} 并入同一收敛循环");
                return;
            }

            var tm = ee?.TurnManagerRef;
            // `cm` 与 `tm` 必须属于同一局：否则（单测直接传入别的 CardManager）改走不持锁的确定性收敛，
            // 免得把另一局的锁当成本局的来持有／释放。
            if (tm == null || tm.CardManagerRef == null || !ReferenceEquals(tm.CardManagerRef, manager))
            {
                GD.Print($"[规则牺牲] ⚠ 无同局 TurnManager（{Label(kind)}/玩家{controllerId}）→ 确定性收敛，不持锁");
                ConvergeSynchronously(manager, ee);
                return;
            }

            tm.BeginAtomicSection();      // 【必须同步取得】早于任何 await：异步让出前就已经持锁
            _running = true;
            _blocked.Clear();
            int epoch = _epoch;
            int session = ++_sessionSeq;
            GD.Print($"[规则牺牲] ▶ 会话#{session} 开始（{Label(kind)}/玩家{controllerId}，原子段深度={tm.AtomicSectionDepth}）");
            _ = RunAsync(manager, ee, tm, epoch, session);
        }

        /// <summary>
        /// 【换局】`TurnManager.Reset()` 调用：作废在飞会话。
        /// 旧会话的迟到回包只做"丢弃"——既不落地到新局，也不去释放已经被换局归零的分段计数。
        /// </summary>
        internal void OnMatchReset()
        {
            _epoch++;
            _requests.Clear();
            _blocked.Clear();
            if (_running) GD.Print("[规则牺牲] ⏹ 换局：在飞会话作废（迟到回包不落地）");
            _running = false;
        }

        // ==================== 收敛循环 ====================

        private async Task RunAsync(CardManager cm, EffectEngine ee, TurnManager tm, int epoch, int session)
        {
            string abortReason = null;
            int rounds = 0;
            try
            {
                while (true)
                {
                    if (_epoch != epoch) { abortReason = "已换局"; break; }
                    if (++rounds > MaxRounds) { abortReason = $"轮数超过防呆上限 {MaxRounds}"; break; }
                    var conflict = NextConflict(cm, ee);
                    if (conflict == null) break;                      // 冲突已消失／已收敛
                    if (!await ResolveOnceAsync(cm, ee, tm, conflict, epoch))
                    {
                        abortReason = $"{Label(conflict.Kind)}/玩家{conflict.ControllerId} 本轮无进展";
                        break;
                    }
                }
            }
            catch (System.Exception ex)
            {
                abortReason = $"{ex.GetType().Name}: {ex.Message}";
            }
            finally
            {
                if (_epoch == epoch)
                {
                    _running = false;
                    _requests.Clear();
                    _blocked.Clear();
                    if (abortReason != null) GD.PrintErr($"[规则牺牲] ⛔ 会话#{session} 停止收敛：{abortReason}");
                    // 【保序】最终投影必须早于首个排序请求：先推快照（让客户端看到牺牲结果与新位置），
                    // 再配对释放本层原子段 —— 释放时的 `FlushStagedTriggersIfIdle` 才会开排序窗。
                    // 即使没有任何触发需要排序，这一份快照也是"恢复正常输入"的唯一出口。
                    tm.NotifyResolutionSettled();
                    tm.ReleaseAtomicAndFlushTriggers();
                    if (abortReason == null) tm.ResumeAfterRuleSacrifice();
                    GD.Print($"[规则牺牲] ◀ 会话#{session} 结束（原子段深度={tm.AtomicSectionDepth}，锁={tm.IsAtomicLocked}）");
                }
                else
                {
                    GD.Print($"[规则牺牲] ⏹ 会话#{session} 跨局作废：迟到回包丢弃（不落地、不解锁）");
                }
            }
        }

        /// <summary>按固定顺序找出**下一个**要收敛的冲突：领袖 → 道途 → 独有（领袖先落地，再用新场况重算独有）。</summary>
        private Conflict NextConflict(CardManager cm, EffectEngine ee)
        {
            foreach (var kind in new[] { RuleSacrificeKind.Leader, RuleSacrificeKind.Path, RuleSacrificeKind.Unique })
            {
                foreach (var req in _requests)
                {
                    if (req.Kind != kind) continue;
                    var conflict = BuildConflict(cm, ee, req);
                    if (conflict != null) return conflict;
                }
            }
            return null;
        }

        /// <summary>在**当前场面**上重算某个请求对应的冲突；不超限／规则已不生效 ⇒ null。</summary>
        private static Conflict BuildConflict(CardManager cm, EffectEngine ee, Pending req)
        {
            switch (req.Kind)
            {
                case RuleSacrificeKind.Leader:
                {
                    var leaders = LeaderRule.LeadersOnField(cm, req.ControllerId);
                    return leaders.Count > 1 ? new Conflict
                    {
                        Kind = req.Kind, ControllerId = req.ControllerId,
                        Newest = req.Newest, Candidates = leaders,
                    } : null;
                }
                case RuleSacrificeKind.Path:
                {
                    var paths = PathRule.PathsOnField(cm, req.ControllerId);
                    if (paths.Count <= 1) return null;
                    // 规则只在"场上印了该规则的卡"存在时生效（未印的道途互不限制）
                    if (!PathRule.RuleDeclaredOnField(cm, ee, req.ControllerId)) return null;
                    return new Conflict
                    {
                        Kind = req.Kind, ControllerId = req.ControllerId,
                        Newest = req.Newest, Candidates = paths,
                    };
                }
                default:
                {
                    foreach (var identity in UniqueRule.IdentitiesOnField(cm, req.ControllerId))
                    {
                        var same = UniqueRule.SameIdentityOnField(cm, req.ControllerId, identity);
                        if (same.Count <= 1) continue;
                        return new Conflict
                        {
                            Kind = req.Kind, ControllerId = req.ControllerId, Identity = identity,
                            Newest = req.Newest, Candidates = same,
                        };
                    }
                    return null;
                }
            }
        }

        /// <summary>该冲突**此刻**的合法候选（回包复检与兜底都用这一份，不用请求时的快照）。</summary>
        private static List<CardInstance> CurrentCandidates(CardManager cm, EffectEngine ee, Conflict c)
        {
            switch (c.Kind)
            {
                case RuleSacrificeKind.Leader:
                    return LeaderRule.LeadersOnField(cm, c.ControllerId);
                case RuleSacrificeKind.Path:
                    return PathRule.RuleDeclaredOnField(cm, ee, c.ControllerId)
                        ? PathRule.PathsOnField(cm, c.ControllerId)
                        : new List<CardInstance>();
                default:
                    return string.IsNullOrEmpty(c.Identity)
                        ? new List<CardInstance>()
                        : UniqueRule.SameIdentityOnField(cm, c.ControllerId, c.Identity);
            }
        }

        // ==================== 单轮：提示 → 回包 → 复检 → 牺牲 ====================

        private async Task<bool> ResolveOnceAsync(CardManager cm, EffectEngine ee, TurnManager tm,
            Conflict c, int epoch)
        {
            var offered = new List<string>();
            var versions = new Dictionary<string, int>();
            foreach (var card in c.Candidates)
            {
                if (card == null) continue;
                offered.Add(card.UID);
                versions[card.UID] = card.VersionId;
            }

            var request = BuildRequest(c, offered);
            ChoiceResult result = null;
            if (ee?.HasGateway == true)
            {
                // 等待玩家回包期间持决策锁（服务端没有 View 帮忙 NotifyModalOpened）；
                // 外层已经有本类的原子段，故这里只是"请求级"持有。
                await ee.HoldDecisionAsync(async () =>
                {
                    try
                    {
                        // 【提示前公布快照】本流程由落点钩子同步调起：状态（新地区／新控制者／新结附）
                        // 已经改了，但快照还没下发 ⇒ 客户端按旧投影开窗，候选在界面上点不到、高亮也在旧位置。
                        // 先推一次快照，再下发选择请求（同连接保序）。
                        tm.NotifyResolutionSettled();
                        result = await ee.InputGateway.RequestChoice(c.ControllerId, request);
                    }
                    catch (System.Exception ex)
                    {
                        GD.PrintErr($"[规则牺牲] ⚠ {Label(c.Kind)} 决策请求异常：{ex.GetType().Name}: {ex.Message}" +
                                    "（按确定性兜底落地）");
                    }
                });
            }

            if (_epoch != epoch) return false;     // 换局：迟到回包一律不落地

            var current = CurrentCandidates(cm, ee, c);
            if (current.Count == 0) return true;   // 冲突已经消失（规则失效／卡已离场）⇒ 交给外层重算

            var picked = ValidateReply(cm, c, request, result, current, versions);
            if (picked == null)
            {
                picked = PickDeterministic(current, c.Newest);
                if (picked == null)
                {
                    GD.PrintErr($"[规则牺牲] ⛔ {Label(c.Kind)}/玩家{c.ControllerId}：候选全部拒绝被牺牲" +
                                "（替代/防止效果），停止本轮");
                    return false;
                }
            }

            return Sacrifice(cm, c.Kind, picked);
        }

        private static ChoiceRequest BuildRequest(Conflict c, List<string> offered)
        {
            string prompt;
            switch (c.Kind)
            {
                case RuleSacrificeKind.Leader:
                    prompt = "领袖：同控制者场上至多 1 个领袖，请选择一个牺牲";
                    break;
                case RuleSacrificeKind.Path:
                    prompt = "道途：同一玩家至多操控 1 个道途，请选择一个牺牲";
                    break;
                default:
                    prompt = $"独有：同一控制者场上只能有 1 张「{c.Identity ?? "同身份" }」，请选择一个牺牲";
                    break;
            }
            return new ChoiceRequest
            {
                PlayerId = c.ControllerId,
                RequestKind = ChoiceRequest.Kind.SelectTarget,
                SourceUid = c.Newest?.UID,
                OptionUids = offered,
                Prompt = prompt,
                ForceChoice = true,
            };
        }

        /// <summary>
        /// 回包权威复检：座位／请求归属／候选 UID／版本／当前控制者与区域、身份与规则是否仍生效。
        /// 后四项由"回包所选必须仍在**此刻重算**的候选集合里"承担（候选集合本身就是这些条件的产物）。
        /// 校验不过 ⇒ null（调用方走既有确定性兜底，绝不把陈旧选择落地）。
        /// </summary>
        private static CardInstance ValidateReply(CardManager cm, Conflict c, ChoiceRequest request,
            ChoiceResult result, List<CardInstance> current, Dictionary<string, int> versions)
        {
            if (result == null)
            {
                GD.Print($"[规则牺牲] ⚠ 未取得玩家{c.ControllerId} 的{Label(c.Kind)}牺牲选择" +
                         "（网关未回包：超时/已取消/无会话）→ 按确定性兜底落地");
                return null;
            }
            if (!string.IsNullOrEmpty(result.RequestId) && !string.IsNullOrEmpty(request?.RequestId)
                && result.RequestId != request.RequestId)
            {
                GD.Print($"[规则牺牲] ⚠ 回包请求号不符（{result.RequestId} ≠ {request.RequestId}）→ 丢弃并按兜底落地");
                return null;
            }
            if (string.IsNullOrEmpty(result.SelectedUid))
            {
                GD.Print($"[规则牺牲] ⚠ 玩家{c.ControllerId} 未选{Label(c.Kind)}牺牲对象" +
                         $"（{(result.Cancelled ? "取消" : "空回包")}）→ 按确定性兜底落地");
                return null;
            }

            var picked = current.Find(x => x != null && x.UID == result.SelectedUid);
            if (picked == null)
            {
                GD.Print($"[规则牺牲] ⚠ 忽略非法/过期的{Label(c.Kind)}牺牲选择 {result.SelectedUid}" +
                         "（已不在当前候选：控制者/区域/身份/规则/来源版本已变）→ 按确定性兜底落地");
                return null;
            }
            if (versions.TryGetValue(picked.UID, out int versionAtRequest) && versionAtRequest != picked.VersionId)
            {
                GD.Print($"[规则牺牲] ⚠ 回包所选 {picked.UID} 的版本已从 v{versionAtRequest} 变为 v{picked.VersionId}" +
                         "（陈旧回包）→ 按确定性兜底落地");
                return null;
            }
            return picked;
        }

        /// <summary>确定性兜底：优先"本次落点的那张"，否则取候选里最后一张；跳过规则拒绝牺牲者。</summary>
        private CardInstance PickDeterministic(List<CardInstance> candidates, CardInstance newest)
        {
            if (newest != null && candidates.Contains(newest) && !_blocked.Contains(newest.UID)) return newest;
            for (int i = candidates.Count - 1; i >= 0; i--)
            {
                var c = candidates[i];
                if (c == null || _blocked.Contains(c.UID)) continue;
                return c;
            }
            return null;
        }

        /// <summary>
        /// 落地"牺牲"：走**共享死亡入口**（`DeathCause.Sacrifice`）——照常广播死亡触发；
        /// 独有身份继续用既有的 `ResolveRuleSacrifice`（该例外保留，见方案 §源码核查）。
        ///
        /// 返回"本轮是否真的有进展"：以**是否离开场上**判定，而不是只看返回值——`ResolveDeath`
        /// 对"被替代/防止效果挡住"的卡返回 false 且卡仍在场，那时再循环也只会挑到同一张。
        /// </summary>
        private bool Sacrifice(CardManager cm, RuleSacrificeKind kind, CardInstance card)
        {
            if (card == null) return false;
            GD.Print($"[规则牺牲] {Label(kind)}牺牲：{card.PlayerTemplate?.CardName}" +
                     $"（玩家{card.ControllerId}，区域={card.CurrentZone}）");
            if (kind == RuleSacrificeKind.Unique) cm.ResolveRuleSacrifice(card);
            else cm.ResolveDeath(card, CardManager.DeathCause.Sacrifice);

            bool leftField = card.CurrentZone != CardZone.AreaZone && card.CurrentZone != CardZone.AttachedZone;
            if (!leftField)
            {
                _blocked.Add(card.UID);
                GD.PrintErr($"[规则牺牲] ⚠ {card.PlayerTemplate?.CardName} 未被牺牲（仍在 {card.CurrentZone}）" +
                            "——规则阻止动作，按既有裁定继续，本会话不再挑它");
            }
            return leftField;
        }

        // ==================== 无同局 TurnManager 时的确定性收敛 ====================

        /// <summary>
        /// 没有同局 `TurnManager`（单测直接传别的 `CardManager`/`EffectEngine.Instance`）时的收敛：
        /// 语义与持锁路径一致，只是不持锁、不发请求（无网关可问）。
        /// </summary>
        private void ConvergeSynchronously(CardManager cm, EffectEngine ee)
        {
            for (int guard = 0; guard < MaxRounds; guard++)
            {
                var conflict = NextConflict(cm, ee);
                if (conflict == null) break;
                var picked = PickDeterministic(conflict.Candidates, conflict.Newest);
                if (picked == null || !Sacrifice(cm, conflict.Kind, picked))
                {
                    GD.PrintErr($"[规则牺牲] ⛔ 确定性收敛停止（{Label(conflict.Kind)}/玩家{conflict.ControllerId}）");
                    break;
                }
            }
            _requests.Clear();
            _blocked.Clear();
        }

        private static string Label(RuleSacrificeKind kind)
            => kind == RuleSacrificeKind.Leader ? "领袖"
                : kind == RuleSacrificeKind.Path ? "道途" : "独有";
    }
}
