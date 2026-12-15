using System.Collections.Generic;
using Script.Data.Effects;
using Script.Game.Entities;
using Script.Manager;

namespace Script.Tests
{
    /// <summary>
    /// 【判据㉖–㉙ 的共享测试桩】各 JC 测试套件共用的确定性桩：
    ///  · `EnterAllTriggerView`：触发全部按默认顺序入堆栈；取目标取第一个候选；
    ///  · `RecordingTriggerView`：**记录**触发取目标的真实候选集合（用于断言候选范围/旁路同判）；
    ///  · `AutoAnswerGateway`：`IInputGateway` 桩（联机路径：模式/目标/数值/二选一自动应答并记录请求）；
    ///  · `InstantCombatWindow`：对抗窗口桩（立即"关闭窗口"，用于验证"窗口关闭后才广播"）。
    ///
    /// 说明：这些桩原先散落在 `JCBugfixBatchTests` / `P3PendingEffectTests` 等套件里各写一份，
    /// 新增检查时容易口径漂移；集中一处后，"判定 × 路径"矩阵可复用同一构造与同一答案策略。
    /// </summary>
    internal sealed class EnterAllTriggerView : Script.Interfaces.ITriggerView
    {
        public void OpenTriggerOrderForPlayer(int ownerPlayerId,
            List<StackEffectInstance> triggers,
            System.Action<List<StackEffectInstance>> onEnterStack, System.Action onDone)
        {
            onEnterStack?.Invoke(triggers);
            onDone?.Invoke();
        }

        public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
            System.Action<string> onPicked)
            => onPicked?.Invoke(validTargetUids != null && validTargetUids.Count > 0 ? validTargetUids[0] : null);

        public void RemoveOrderEntries(List<StackEffectInstance> pushed) { }
    }

    /// <summary>触发视图：记录"触发取目标"的**真实候选集合**，并选第一个（用于断言候选范围）。</summary>
    internal sealed class RecordingTriggerView : Script.Interfaces.ITriggerView
    {
        /// <summary>最近一次取目标请求的候选（UID）与显示名（便于失败信息可读）。</summary>
        public readonly List<string> Candidates = new List<string>();
        public readonly List<string> DisplayNames = new List<string>();
        /// <summary>当前对局（取卡名用）；由用例在驱动前赋值。</summary>
        public static GameInitializer LastGame = null;
        /// <summary>若该 UID 在候选里则**优先选它**（用于"先把目标指定给某张卡"的场景，如"先指定、后获屏障"）。</summary>
        public string PreferredUid = null;

        public void OpenTriggerOrderForPlayer(int ownerPlayerId,
            List<StackEffectInstance> triggers,
            System.Action<List<StackEffectInstance>> onEnterStack, System.Action onDone)
        {
            onEnterStack?.Invoke(triggers);
            onDone?.Invoke();
        }

        public void RequestTargetSelection(StackEffectInstance trigger, List<string> validTargetUids,
            System.Action<string> onPicked)
        {
            Candidates.Clear();
            DisplayNames.Clear();
            if (validTargetUids != null)
            {
                foreach (var uid in validTargetUids)
                {
                    Candidates.Add(uid);
                    DisplayNames.Add(LastGame?.CardManager?.GetInstance(uid)?.PlayerTemplate?.CardName ?? uid);
                }
            }
            onPicked?.Invoke(Candidates.Count > 0
                ? (PreferredUid != null && Candidates.Contains(PreferredUid) ? PreferredUid : Candidates[0])
                : null);
        }

        public void RemoveOrderEntries(List<StackEffectInstance> pushed) { }
    }



    /// <summary>
    /// 联机网关桩：按请求类型给出确定性回包并**记录全部请求**（用于联机路径断言）。
    ///  · `SelectTarget`/`SelectZoneCard`/`SelectHandCard`/`SelectDeckCard`/`ForceChoice` ⇒ 第一个 `OptionUids`
    ///    （`ForceChoice` 的"是/否"哨兵由 `ForceChoiceYes`/`ForceChoiceNo` 控制）；
    ///  · 设了 `PreferUid` 且候选里含它 ⇒ 选它（"取目标"类用例常用）；
    ///  · `SelectEffectMode` ⇒ `ModeChoice`；
    ///  · `NumberInput` ⇒ `NumberAnswer`；
    ///  · `SelectPlayer` ⇒ 第一个候选；
    ///  · `SelectTriggerOrder` ⇒ 全部条目（都入堆叠）；
    ///  · `ConfirmTargets` ⇒ 确认。
    /// </summary>
    internal sealed class AutoAnswerGateway : Script.Net.IInputGateway
    {
        public readonly List<Script.Net.ChoiceRequest> Requests = new List<Script.Net.ChoiceRequest>();
        public int ModeChoice = 0;
        public int NumberAnswer = 0;
        /// <summary>`ForceChoice` 的回包：默认选第一个（`false` ⇒ 选第二个）。</summary>
        public bool ForceChoiceFirst = true;
        /// <summary>若候选（`OptionUids`）里含此 UID ⇒ 优先选它；空＝不启用。</summary>
        public string PreferUid;
        /// <summary>取消/超时：设为 true 时所有请求都回 `Cancelled`（"关窗"用例）。</summary>
        public bool CancelAll = false;
        /// <summary>
        /// 【WP03】`SelectTriggerOrder` 的回包方式：默认"全部入堆叠"；设为 true ⇒ **放弃剩余**
        /// （`Cancelled = true`；注意空 `SelectedIndices` 不等于放弃，引擎把它读成"未指定顺序 ⇒ 全入栈"）。
        ///
        /// 这是"普通触发可放弃"的唯一真实通道：装了网关的装配根本不会走 `ITriggerView`
        /// （`TestGateway` 一旦注入，触发排序就改由网关下发 `SelectTriggerOrder`），
        /// 所以在 `EnterAllTriggerView`/`SkipAllTriggerView` 上做文章在这类装配里**完全不生效**。
        /// </summary>
        public bool DeclineTriggerOrder = false;
        /// <summary>【XQ 批M】`SelectCounter` 的应答（指示物名）；空 ⇒ 取 `OptionLabels` 第一个。</summary>
        public string MarkerAnswer;
        /// <summary>【XQ 批M】`TextInput` 的应答（卡名）；空 ⇒ 不回包（引擎按"取消"处理）。</summary>
        public string CardNameAnswer;

        /// <summary>按 Kind 计请求数。</summary>
        public int CountOf(Script.Net.ChoiceRequest.Kind kind)
        {
            int n = 0;
            foreach (var q in Requests) if (q != null && q.RequestKind == kind) n++;
            return n;
        }

        /// <summary>取最后一次指定 Kind 的请求（没有则 null）。</summary>
        public Script.Net.ChoiceRequest LastOf(Script.Net.ChoiceRequest.Kind kind)
        {
            for (int i = Requests.Count - 1; i >= 0; i--)
                if (Requests[i] != null && Requests[i].RequestKind == kind) return Requests[i];
            return null;
        }

        public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId,
            Script.Net.ChoiceRequest req)
        {
            Requests.Add(req);
            var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
            if (CancelAll) { r.Cancelled = true; return System.Threading.Tasks.Task.FromResult(r); }
            if (req?.HandCardsPurpose == Script.Net.ChoiceRequest.HandCardsPurposes.HandLimitDiscard &&
                req.RequestKind == Script.Net.ChoiceRequest.Kind.SelectHandCards && req.ForceChoice)
                return System.Threading.Tasks.Task.FromResult(Script.Net.ChoiceFallback.Build(req));
            switch (req?.RequestKind)
            {
                case Script.Net.ChoiceRequest.Kind.SelectEffectMode:
                    r.SelectedIndices.Add(ModeChoice);
                    break;
                case Script.Net.ChoiceRequest.Kind.NumberInput:
                    r.SelectedAmounts.Add(NumberAnswer);
                    break;
                case Script.Net.ChoiceRequest.Kind.SelectPlayer:
                    r.SelectedPlayerId = req.OptionPlayerIds != null && req.OptionPlayerIds.Count > 0
                        ? req.OptionPlayerIds[0] : -1;
                    break;
                case Script.Net.ChoiceRequest.Kind.SelectTriggerOrder:
                    // 放弃＝`Cancelled`（引擎口径：**空 `SelectedIndices` 是"未指定顺序 ⇒ 全入栈"**，
                    // 不是放弃；见 `TurnManager.RunTriggerPhaseAsync` 的兼容分支）。
                    if (DeclineTriggerOrder) { r.Cancelled = true; break; }
                    for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) r.SelectedIndices.Add(i);
                    break;
                case Script.Net.ChoiceRequest.Kind.ConfirmTargets:
                    r.Confirmed = true;
                    break;
                case Script.Net.ChoiceRequest.Kind.PayOrTap:
                    r.Pay = ForceChoiceFirst;
                    break;
                // 【S06·2026-12-03】遏制分配窗（`CurbMarks`）＝**多地区 × 各自上限**的形状，
                // 候选在 `OptionUids`、每项上限在 `OptionMaxAmounts`、总量在 `Amount`。
                // 不显式分支就会落到 default 只填 `SelectedUid`（单值）⇒ 引擎按"主动确认但一个都没分"
                // 拒绝落地（`CurbRule` 的 S06 门禁），表现为"遏制完全没生效"的假红。
                // 真实客户端的主窗在数量不足时按钮置灰、不可能上行空包 ⇒ 桩按"贪心填满"模拟合法回包。
                case Script.Net.ChoiceRequest.Kind.CurbMarks:
                    {
                        int need = req?.Amount ?? 0;
                        int taken = 0;
                        int n = req?.OptionUids?.Count ?? 0;
                        for (int i = 0; i < n && taken < need; i++)
                        {
                            string uid = req.OptionUids[i];
                            if (string.IsNullOrEmpty(uid)) continue;
                            int cap = req.OptionMaxAmounts != null && i < req.OptionMaxAmounts.Count
                                ? req.OptionMaxAmounts[i] : 0;
                            if (cap <= 0) continue;
                            int take = System.Math.Min(cap, need - taken);
                            r.SelectedUids.Add(uid);
                            r.SelectedAmounts.Add(take);
                            taken += take;
                        }
                        break;
                    }
                // 【XQ 批M】两个新窗：候选**不在 `OptionUids`**（指示物不是卡、卡名不是 UID），
                // 故必须显式分支，否则会落到 default 读空 UID 列表 ⇒ 永远"取消"，行为用例全假绿。
                case Script.Net.ChoiceRequest.Kind.SelectCounter:
                    r.SelectedUid = !string.IsNullOrEmpty(MarkerAnswer) ? MarkerAnswer
                        : (req?.OptionLabels != null && req.OptionLabels.Count > 0 ? req.OptionLabels[0] : null);
                    break;
                case Script.Net.ChoiceRequest.Kind.TextInput:
                    r.SelectedUid = CardNameAnswer;
                    break;
                default:
                    if (!string.IsNullOrEmpty(PreferUid) && req?.OptionUids != null
                        && req.OptionUids.Contains(PreferUid))
                    {
                        r.SelectedUid = PreferUid;
                        break;
                    }
                    if (req?.OptionUids != null && req.OptionUids.Count > 0)
                        r.SelectedUid = ForceChoiceFirst ? req.OptionUids[0] : req.OptionUids[req.OptionUids.Count - 1];
                    break;
            }
            return System.Threading.Tasks.Task.FromResult(r);
        }
    }

    /// <summary>
    /// 【2026-10-27·5-B 迁移脚手架】把"单机钩子桩"换成"网关桩"的统一入口。
    ///
    /// 为什么必须一起清 `UIHooks`：`EffectEngine.Instance` 是单例，钩子/网关会跨套件残留；
    /// 只要上一个套件装过钩子，本套件"只注入网关"仍可能被 `CanPrompt`（=有钩子）分支抢走决策。
    /// </summary>
    internal static class TestGateway
    {
        /// <summary>装上自动应答网关，并清掉单机钩子；返回同一个网关便于断言。</summary>
        public static AutoAnswerGateway Install(GameInitializer game, AutoAnswerGateway gw = null)
        {
            gw = gw ?? new AutoAnswerGateway();
            game.SetInputGateway(gw);
            return gw;
        }

        /// <summary>两条决策通道都清空（headless 服务端 / 无 UI 单机）⇒ 引擎走"确定性兜底"。</summary>
        public static void Clear(GameInitializer game)
        {
            game.SetInputGateway(null);
        }

        /// <summary>装任意网关（含 `PendingGateway` 这种手动应答的），并清掉单机钩子。</summary>
        public static T InstallAny<T>(GameInitializer game, T gw) where T : Script.Net.IInputGateway
        {
            game.SetInputGateway(gw);
            return gw;
        }
    }

    /// <summary>
    /// 【5-B 迁移用·手动应答网关】请求**不立即回包**，由用例显式 `Answer(...)` 驱动。
    ///
    /// 用途：验"严格串行 / 同一时刻只有一个待回应请求"——这类语义原先靠**异步窗桩**
    /// （`（已删除的）IGameUIHooks` 里存回调、由用例点"最早一个窗"）来测；网关侧就是"请求返回未完成的 Task"。
    ///
    /// 只把"取牌类"（`SelectHandCard`/`SelectTarget`…）挂起，其余（触发排序/模式/二选一/数值）**自动应答**，
    /// 否则每个用例都要手工答一串与自己无关的请求。
    /// </summary>
    internal sealed class PendingGateway : Script.Net.IInputGateway
    {
        private sealed class Pending
        {
            public Script.Net.ChoiceRequest Request;
            public System.Threading.Tasks.TaskCompletionSource<Script.Net.ChoiceResult> Tcs;
        }

        /// <summary>全部请求（含自动应答的），按发生顺序。</summary>
        public readonly List<Script.Net.ChoiceRequest> Requests = new List<Script.Net.ChoiceRequest>();
        private readonly List<Pending> _pending = new List<Pending>();

        /// <summary>当前待回应的请求数（串行用例断言它恒为 ≤1）。</summary>
        public int PendingCount => _pending.Count;

        /// <summary>
        /// 设为 true 时 **`NumberInput`（0/1 二选一）也挂起**等用例显式回答。
        ///
        /// 为什么需要：`AutoAnswerGateway` 一律返回**已完成**的 Task ⇒ `BeginGatewayFlow` 走
        /// `t.IsCompleted` 分支，**动作链永不真正挂起**。而"挂起 → 回包 → 续算收尾"这段路径
        /// （`ContinuePendingChain` 里的检视批次落地）只有真挂起才走得到 ⇒ 用它测不出该缺陷。
        /// </summary>
        public bool SuspendNumberInput = false;
        public bool SuspendEffectMode = false;
        public bool SuspendPlayer = false;
        public bool SuspendTriggerOrder = false;
        /// <summary>与 `AutoAnswerGateway.DeclineTriggerOrder` 同义：排序窗回包"放弃剩余"（`Cancelled`）。</summary>
        public bool DeclineTriggerOrder = false;

        public void AnswerPlayerAt(int i, int playerId)
        {
            if (i < 0 || i >= _pending.Count) return;
            var p = _pending[i]; _pending.RemoveAt(i);
            p.Tcs.TrySetResult(new Script.Net.ChoiceResult { RequestId = p.Request.RequestId, SelectedPlayerId = playerId });
        }

        public void AnswerModeAt(int i, int mode)
        {
            if (i < 0 || i >= _pending.Count) return;
            var p = _pending[i]; _pending.RemoveAt(i);
            var r = new Script.Net.ChoiceResult { RequestId = p.Request.RequestId };
            r.SelectedIndices.Add(mode); p.Tcs.TrySetResult(r);
        }

        /// <summary>
        /// 【S03·2026-12-03】以**取消**回包第 i 个待答请求（`Cancelled = true`，不带任何选择）。
        ///
        /// 与"空选择"必须区分：空 `SelectedUids` 在很多窗口里是**合法答案**（如"选 0 张"），
        /// 而取消是"玩家关掉了窗口"。取消路径要验锁与终态收尾，必须走真取消。
        /// </summary>
        public void CancelAt(int i)
        {
            if (i < 0 || i >= _pending.Count) return;
            var p = _pending[i]; _pending.RemoveAt(i);
            p.Tcs.TrySetResult(new Script.Net.ChoiceResult
            {
                RequestId = p.Request.RequestId, Cancelled = true,
            });
        }

        /// <summary>
        /// 设为 true 时 **`InspectCards`（检视/确认呈示）也挂起**等用例显式确认。
        ///
        /// 为什么需要（2026-11-01）：默认 `InspectCards` 会被自动回 `Confirmed=true`，于是
        /// "选出牌 → 给对手弹确认框 → 确认后才落地"这条链在用例里**与"根本不问对手"无法区分**
        /// ——两种情况都是同步完成、牌都落地。要断言"未确认前不落地"就必须让它真挂起。
        /// </summary>
        public bool SuspendInspect = false;

        /// <summary>按 Kind 计请求数（与 `AutoAnswerGateway` 同名同义，便于两桩互换）。</summary>
        public int CountOf(Script.Net.ChoiceRequest.Kind kind)
        {
            int n = 0;
            foreach (var q in Requests) if (q != null && q.RequestKind == kind) n++;
            return n;
        }

        /// <summary>回答第 i 个待回应请求的**数值**（`NumberInput` / 0-1 二选一：0＝否、1＝是）。</summary>
        public void AnswerAmountAt(int i, int amount)
        {
            if (i < 0 || i >= _pending.Count) return;
            var p = _pending[i];
            _pending.RemoveAt(i);
            var r = new Script.Net.ChoiceResult
            {
                RequestId = p.Request?.RequestId,
                Cancelled = false,
            };
            r.SelectedAmounts.Add(amount);
            p.Tcs.TrySetResult(r);
        }

        /// <summary>第 i 个待回应请求（没有则 null）。</summary>
        public Script.Net.ChoiceRequest PendingRequestAt(int i)
            => (i >= 0 && i < _pending.Count) ? _pending[i].Request : null;

        public System.Threading.Tasks.Task<Script.Net.ChoiceResult> RequestChoice(int playerId,
            Script.Net.ChoiceRequest req)
        {
            Requests.Add(req);
            var auto = TryAutoAnswer(req);
            if (auto != null) return System.Threading.Tasks.Task.FromResult(auto);

            var tcs = new System.Threading.Tasks.TaskCompletionSource<Script.Net.ChoiceResult>();
            _pending.Add(new Pending { Request = req, Tcs = tcs });
            return tcs.Task;
        }

        /// <summary>给第 i 个待回应请求回包（选 `uid`；空串＝取消）。**同步**完成，便于用例立即断言落地。</summary>
        public void AnswerAt(int i, string uid)
        {
            if (i < 0 || i >= _pending.Count) return;
            var p = _pending[i];
            _pending.RemoveAt(i);
            p.Tcs.TrySetResult(new Script.Net.ChoiceResult
            {
                RequestId = p.Request?.RequestId,
                SelectedUid = uid,
                Cancelled = string.IsNullOrEmpty(uid),
            });
        }

        /// <summary>
        /// 【2026-11-01·多选窗】给第 i 个待回应请求回包**多张卡**（`ChoiceRequest.SelectCount &gt; 1` 的窗）。
        /// 回包语义与客户端多选窗一致：`Confirmed=true` ＋ `SelectedUids`（有序＝点击顺序）。
        /// </summary>
        public void AnswerManyAt(int i, params string[] uids)
        {
            if (i < 0 || i >= _pending.Count) return;
            var p = _pending[i];
            _pending.RemoveAt(i);
            var r = new Script.Net.ChoiceResult
            {
                RequestId = p.Request?.RequestId,
                Confirmed = true,
                Cancelled = false,
            };
            if (uids != null) foreach (var u in uids) if (!string.IsNullOrEmpty(u)) r.SelectedUids.Add(u);
            p.Tcs.TrySetResult(r);
        }

        public void AnswerAllocationAt(int i, params (string Uid, int Amount)[] allocation)
        {
            if (i < 0 || i >= _pending.Count) return;
            var p = _pending[i]; _pending.RemoveAt(i);
            var result = new Script.Net.ChoiceResult { RequestId = p.Request.RequestId, Confirmed = true };
            foreach (var (uid, amount) in allocation)
            {
                result.SelectedUids.Add(uid);
                result.SelectedAmounts.Add(amount);
            }
            p.Tcs.TrySetResult(result);
        }

        public void AnswerFieldAt(int i, string areaUid, params string[] cardUids)
        {
            if (i < 0 || i >= _pending.Count) return;
            var pending = _pending[i];
            _pending.RemoveAt(i);
            var result = new Script.Net.ChoiceResult
            {
                RequestId = pending.Request.RequestId,
                Confirmed = true,
                SelectedUids = new List<string>(cardUids),
                SelectedAreaUids = new List<string> { areaUid },
            };
            pending.Tcs.TrySetResult(result);
        }

        /// <summary>给"最早一个"待回应请求回包（选它的第一个候选）。</summary>
        public void AnswerOldest()
        {
            var req = PendingRequestAt(0);
            string uid = (req?.OptionUids != null && req.OptionUids.Count > 0) ? req.OptionUids[0] : "";
            AnswerAt(0, uid);
        }

        /// <summary>
        /// 给**排序窗**（`Kind.SelectTriggerOrder`）回包：按给定**下标顺序**入栈。
        ///
        /// 为什么不能用 `AnswerManyAt`：那个回的是 `SelectedUids`（取牌类窗），而排序窗读的是
        /// `SelectedIndices`（下标指向本次请求的 `OptionUids`）。两者不通用。
        /// </summary>
        public void AnswerOrderAt(int i, params int[] indices)
        {
            if (i < 0 || i >= _pending.Count) return;
            var p = _pending[i];
            _pending.RemoveAt(i);
            var r = new Script.Net.ChoiceResult { RequestId = p.Request?.RequestId, Cancelled = false };
            if (indices != null) foreach (int idx in indices) r.SelectedIndices.Add(idx);
            p.Tcs.TrySetResult(r);
        }

        /// <summary>
        /// 给"最早一个"待回应请求回包，但选**最后一个**候选。
        ///
        /// 为什么要这个入口（2026-10-29）：`AnswerOldest()` 恒选首个候选 ⇒ 一旦"选中 → 提交"之间发生
        /// **下标错位**（选乙生效甲），用例全部照样绿。凡是"候选 ≥2"的取牌窗，至少要有**一条**用例
        /// 用本方法（或 `AnswerAt` 显式指定非首个 uid），否则那类 bug 在自动化里不可见。
        /// 审计见 `ChoicePickOrderAuditTests`。
        /// </summary>
        public void AnswerLast()
        {
            var req = PendingRequestAt(0);
            string uid = (req?.OptionUids != null && req.OptionUids.Count > 0)
                ? req.OptionUids[req.OptionUids.Count - 1] : "";
            AnswerAt(0, uid);
        }

        /// <summary>
        /// 【审计豁免·有代价（2026-10-29）】声明"这个窗只有**一个**候选，无从选非首个"，然后答它。
        ///
        /// 与 `AnswerOldest()` 只差一件事，但是决定性的：它**断言候选数恰为 1**，候选 &gt;1 或 0 ⇒ 立刻失败。
        /// 所以不能拿它给"其实有两个候选、但作者懒得选"的用例凑数。
        ///
        /// 用途：`ChoicePickOrderAuditTests` 的**用例级**判据要求每条取牌用例
        /// 「显式指定候选」或「声明单候选」，本方法是后者的唯一合法出口。
        /// </summary>
        public void AnswerOnlyCandidate()
        {
            var req = PendingRequestAt(0);
            int n = req?.OptionUids?.Count ?? 0;
            Assert.AreEqual(1, n,
                $"`AnswerOnlyCandidate()` 只允许用在「恰 1 个候选」的窗上（实际 {n} 个，Kind={req?.RequestKind}）"
                + "——候选多于 1 时请改用 `AnswerLast()` 或 `AnswerAt(i, uid)` 显式指定");
            AnswerAt(0, req.OptionUids[0]);
        }

        /// <summary>非"取牌类"请求的确定性应答（返回 null＝挂起等人答）。</summary>
        private Script.Net.ChoiceResult TryAutoAnswer(Script.Net.ChoiceRequest req)
        {
            var r = new Script.Net.ChoiceResult { RequestId = req?.RequestId, Cancelled = false };
            switch (req?.RequestKind)
            {
                case Script.Net.ChoiceRequest.Kind.SelectTriggerOrder:
                    if (SuspendTriggerOrder) return null;
                    if (DeclineTriggerOrder) { r.Cancelled = true; break; }
                    for (int i = 0; i < (req.OptionUids?.Count ?? 0); i++) r.SelectedIndices.Add(i);
                    break;
                case Script.Net.ChoiceRequest.Kind.SelectEffectMode:
                    if (SuspendEffectMode) return null;
                    r.SelectedIndices.Add(0);
                    break;
                case Script.Net.ChoiceRequest.Kind.NumberInput:
                    if (SuspendNumberInput) return null;      // 用例要手动答 0/1（见 SuspendNumberInput 注释）
                    r.SelectedAmounts.Add(req.NumberDefault);
                    break;
                case Script.Net.ChoiceRequest.Kind.ConfirmTargets:
                    r.Confirmed = true;
                    break;
                case Script.Net.ChoiceRequest.Kind.InspectCards:
                    if (SuspendInspect) return null;   // 用例要自己确认（见 SuspendInspect 注释）
                    r.Confirmed = true;
                    break;
                case Script.Net.ChoiceRequest.Kind.SelectPlayer:
                    if (SuspendPlayer) return null;
                    r.SelectedPlayerId = (req.OptionPlayerIds != null && req.OptionPlayerIds.Count > 0)
                        ? req.OptionPlayerIds[0] : -1;
                    break;
                case Script.Net.ChoiceRequest.Kind.PayOrTap:
                    r.Pay = true;
                    break;
                default:
                    return null;      // 取牌类：挂起，等用例显式回答
            }
            return r;
        }
    }

    /// <summary>对抗窗口桩：立即"关闭窗口"（模拟 View 处理完毕），用于验证"窗口关闭后才广播"。</summary>
    internal sealed class InstantCombatWindow
    {
        private readonly GameInitializer _game;
        public int Calls;

        public InstantCombatWindow(GameInitializer game)
        {
            _game = game;
            _game.CombatManager.OnCombatWindowRequired += OnWindow;
        }

        private void OnWindow(CombatManager.CombatType type, int winner, int diff, int areaNo,
            System.Action onResolved)
        {
            Calls++;
            onResolved?.Invoke();
        }

        public void Detach() => _game.CombatManager.OnCombatWindowRequired -= OnWindow;
    }
}
