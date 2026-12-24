using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Manager;
using Script.Interfaces;
using Script.Game.Entities;

/// <summary>
/// TurnManager - 回合流程管理器（单例）
/// 职责：管理回合流程、阶段切换、行动权分配、出牌验证
/// UI 层通过订阅事件来更新显示，不直接控制回合逻辑
/// </summary>
public partial class TurnManager : Node
{
    // ============================================================
    // 单例
    // ============================================================
    public static TurnManager Instance { get; private set; }

    /// <summary>阶段/步骤级诊断日志开关（降噪）。默认 false：测试/联机只保留必要日志；规则调试时置 true 可看阶段明细。不影响逻辑。</summary>
    public static bool VerboseSteps = false;

    // ============================================================
    // 阶段枚举
    // ============================================================
    public enum TurnPhase
    {
        StartReset,         // 重置步骤
        StartPrepare,       // 准备步骤
        StartDraw,          // 抓牌步骤
        ActionFirst,        // 先手行动
        ActionSecond,       // 后手行动
        PreCombat,          // 对抗前优先权窗口（进入调查对抗前，双方玩家让过才开始）
        CombatInvestigation,// 调查对抗
        CombatStrength,     // 战斗对抗（以战力 Strength 比对的对抗）
        CombatPower,        // 势力对抗
        EndCleanup,         // 结束步骤
        EndRecover,         // 恢复步骤
        EndPassTurn,        // 移交先手
        Mulligan            // 【第0回合】开局调度步骤：发完起手手牌后、第一回合重置步骤前（联机）
    }

    // ============================================================
    // 公开属性
    // ============================================================
    public int TurnCount { get; internal set; } = 0;
    public TurnPhase CurrentPhase { get; internal set; } = TurnPhase.StartReset;
    /// <summary>先手玩家（1/2）。**0 = 尚未产生**：第0回合（调度步骤）期间双方未分先后手。</summary>
    public int FirstPlayerId { get; internal set; } = 1;
    public int PriorityPlayerId { get; internal set; } = 0;

    /// <summary>是否已产生先手玩家（第0回合调度期间为 false）。</summary>
    public bool HasFirstPlayer => FirstPlayerId == 1 || FirstPlayerId == 2;
    /// <summary>
    /// 先手行 UI 文案（View 只读）：未产生时显示"先手：未产生"，否则"先手：红方/蓝方"。
    /// 单机/联机两处回合状态标签共用本属性，避免文案分叉。
    /// 【2026-10-20·用户口径】"行动栏依然有 P1/P2 的描述，需要改成红方蓝方" ⇒ 座位称呼统一走
    /// `Script.UI.PlayerSide`（红=座位1、蓝=座位2，与争夺区归属色一致，不随本地视角镜像）。
    /// </summary>
    public string FirstPlayerDisplayText => HasFirstPlayer ? $"先手：{SeatText(FirstPlayerId)}" : "先手：未产生";

    /// <summary>座位号 → 界面称呼（红方/蓝方）。唯一实现复用 `PlayerSide.Name`，此处只做 null 安全包装。</summary>
    internal static string SeatText(int playerId) => Script.UI.PlayerSide.Name(playerId);

    // ============================================================
    // 事件系统（供 UI 订阅）
    // ============================================================
    public event Action<TurnPhase> OnPhaseChanged;
    public event Action<int> OnPriorityChanged;
    public event Action<int> OnTurnStarted;
    public event Action<int> OnTurnEnded;
    /// <summary>当双方玩家各抽一张牌后触发，参数为 (playerId, cardInstance)</summary>
    public event Action<int, CardInstance> OnCardDrawn;
    // UI draw notifications also include transfers that the rules explicitly exclude.
    internal event Action<int, CardInstance> OnCountedDraw;
    /// <summary>出牌成功，参数为 (playerId, cardUid, targetUid)</summary>
    public event Action<int, string, string> OnCardPlayed;
    /// <summary>资产横置/解除横置后触发，供 UI 刷新横置表现</summary>
    public event Action OnAssetsChanged;
    /// <summary>先手加成重算完成后触发，供 UI 统一刷新先手角标（避免在渲染过程中反向驱动 Controller 重算）</summary>
    public event Action OnFirstStrikeRecalculated;

    /// <summary>C/S 化：网络化异步决策结算（触发排序/选目标等）全部完成后触发。
    /// 服务端 NetworkMatchLauncher 订阅后主动广播快照，客户端才能及时看到续算结果。</summary>
    // 额外费用的选择在初始意图受理后完成，拒绝原因只通知请求席位。
    internal event Action<int, string> OnAsyncRevealDenied;
    public event Action OnAsyncSettlementCompleted;
    internal event Action<int, StackEffectInstance> OnTriggerDispatched;
    internal event Action<StackEntry> OnStackEntrySuspended;
    internal event Action<StackEntry> OnStackEntryFinished;

    /// <summary>供外部（如 Arena 蒙版行动）触发资产变化刷新；封装 event 的 Invoke。</summary>
    public void NotifyAssetsChanged() => OnAssetsChanged?.Invoke();

    // ============================================================
    // Manager 引用
    // ============================================================
    private DeckManager _deckManager;
    private PlayerManager _playerManager;
    private CardManager _cardManager;
    private ZoneManager _zoneManager;
    private CombatManager _combatManager;
    private StackManager _stackManager;
    private AreaManager _areaManager;
    private ITriggerView _view;

    // ==================== C/S 化 P0-B 输入网关 ====================
    // 注入后，触发排序窗口（RunTriggerPhaseAsync）经网关向各所有者发起异步排序请求，
    // 而非依赖本地 _view 弹窗（解决 D17 联机窗口无输入隔离）。
    // 未注入（null）时所有 *Async 入口退化为同步行为，与现有逻辑完全一致。
    public Script.Net.IInputGateway InputGateway { get; set; }

    /// <summary>
    /// 【统一双轨谓词·2026-10-27 批 1】有服务端权威网关通道（`IInputGateway` 已注入）。
    /// 决策点一律用它，不再手写 `InputGateway` 的 null 比较（见《交互通道收敛评估》§四 批 1）。
    /// TurnManager 自己不持有网关以外的决策通道：`HasGateway` 由本类自行判断，行为统一经 `ChoiceRequest`。
    /// </summary>
    public bool HasGateway => InputGateway != null;

    /// <summary>
    /// 【A2 延伸·2026-10-29】阶段编排侧的决策出口：转发前**自报来源效果**（`SourceEffectId`）。
    ///
    /// 为什么必须由本类自报：入堆栈前阶段（触发选目标 / 模式选择 / 可选支付 / 激活代价）由**本类**发起，
    /// 此刻 `EffectEngine` 未必在结算（或正在结算别的效果），引擎的 `_currentEffectData` 给不出这条效果。
    /// 同卡多效果（JC065/JC114/JC117/JC119）因此长期归因不到具体哪条，只能标"Kind 待确认"。
    ///
    /// `effectId` 由各调用点给（`t.EffectDataRef?.EffectId` / `ability.EffectId`）；
    /// 传 null ＝ 该请求确实不属于任何单条效果（如触发排序窗，是**全局编排**），保持旧行为。
    /// </summary>
    private System.Threading.Tasks.Task<Script.Net.ChoiceResult> AskAsync(int playerId,
        Script.Net.ChoiceRequest req, string effectId = null)
    {
        if (req != null && string.IsNullOrEmpty(req.SourceEffectId)) req.SourceEffectId = effectId;
        return InputGateway.RequestChoice(playerId, req);
    }

    /// <summary>显式注入的 EffectEngine 引用（静态单例治理：核心逻辑不再依赖 EffectEngine.Instance）。</summary>
    public Script.Manager.EffectEngine EffectEngineRef { get; set; }

    /// <summary>未显式注入时回退静态 Instance（向后兼容）。</summary>
    private Script.Manager.EffectEngine EE => EffectEngineRef ?? Script.Manager.EffectEngine.Instance;
    //【MVC 收口】触发系统三实例（由 Composition Root 装配注入，取代原 static class）
    private TriggerRegistry _triggerRegistry;
    private TriggerEmitPoints _triggerEmitPoints;
    private GameEventBus _gameEventBus;

    // D9 激活框架：暴露给 EffectEngine 等静态入口访问 manager 引用
    public PlayerManager PlayerManagerRef => _playerManager;
    public AreaManager AreaManagerRef => _areaManager;
    public StackManager StackManagerRef => _stackManager;
    public CardManager CardManagerRef => _cardManager;

    // ============================================================
    // 规则层原子锁（核心需求 7.3）：原子操作（出牌/结算/对抗/触发排序窗口/选目标窗口）
    // 执行期间不给响应权。锁的权威在 Controller（TurnManager），由 View（Arena）在打开/关闭
    // 模态窗口时通过 EnterAtomic/ExitAtomic 通知维护；Pass/PlayCard 入口据此拒绝，确保即便
    // 经 PM 命令或程序入口也无法在原子操作期间破坏响应权（与 View 层冻结双重保险，呼应偏离 D18）。
    // ============================================================
    private bool _atomicLock;
    public bool IsAtomicLocked => _atomicLock;

    // ------------------------------------------------------------
    // 【SYS-01·2026-11-24】原子分段**嵌套计数**（唯一真源）
    //
    // 修的是什么：`_atomicLock` 原本是一个布尔量，`ExitAtomicWhenIdle()` 只要"没有模态窗/决策持锁"
    // 就置 false。真实链路里原子操作会**嵌套**（出牌段 → 结算段、额外费用段 → 打出段、
    // 多槽选目标段 → 打出段…），内层收尾会把外层的锁一起掀掉 ⇒ 外层还没跑完，
    // 锁期间收集到的触发就在**内层**被派发出去（血祭支付期逐笔死亡各开一个排序窗的同类根因）。
    //
    // 现在：`BeginAtomicSection()` 计数 +1，`EndAtomicSection()` 计数 −1；
    //  **只有计数归零（最外层）才真正解锁并一次性派发锁期间收集的触发**。
    // 内层的 `ExitAtomicWhenIdle()` 一律变成空操作（不递减、不解锁），因此既有
    // "早退分支各调一次 ExitAtomicWhenIdle 兜底"的写法仍然安全、逐字不变。
    //
    // 与 `_openModalCount` / `_decisionHoldDepth` 的关系：分段计数只决定"外层操作还没跑完"，
    // 模态窗与决策持锁仍各自独立维持锁（三个条件都归零才算真正空闲）。
    // ------------------------------------------------------------
    private int _atomicSections;
    /// <summary>当前原子分段嵌套深度（0＝不在任何原子操作段内）。</summary>
    public int AtomicSectionDepth => _atomicSections;

    /// <summary>开始一个原子分段（可嵌套；必须与 <see cref="EndAtomicSection"/> 成对）。</summary>
    public void BeginAtomicSection()
    {
        _atomicSections++;
        _atomicLock = true;
        // 【2026-11-25】最外层原子段开始 = "一笔操作"开始：这一笔里发生的所有死亡属于**同一组**，
        // 监听资格按"本组第一次死亡之前"的场面判定（快照惰性抓取，见 `CardManager._deathListenerScope`）。
        if (_atomicSections == 1) EE?.CardManagerRef?.BeginDeathListenerScope();
    }

    /// <summary>
    /// 结束一个原子分段。**只有最外层**（计数归零）才解锁；锁期间收集的触发由
    /// <see cref="ReleaseAtomicAndFlushTriggers"/> 在最外层一次性派发（本方法不解锁以外的事）。
    /// </summary>
    public void EndAtomicSection()
    {
        if (_atomicSections > 0) _atomicSections--;
        if (_atomicSections > 0) return;      // 仍有外层持有 ⇒ 内层释放不得解锁
        ExitAtomicWhenIdle();
    }

    /// <summary>仅置锁（不动分段计数）。给"由 View 声明持有"的旧入口用；配对释放走 <see cref="ExitAtomicWhenIdle"/>。</summary>
    public void EnterAtomic() => _atomicLock = true;
    public void ExitAtomic()
    {
        // 仅当没有任何原子分段/模态窗口/决策持锁仍持有才解锁
        if (_atomicSections > 0) return;
        if (_openModalCount <= 0 && _decisionHoldDepth <= 0) UnlockAtomic();
    }
    private int _openModalCount;   // 由 Arena 在 LockModal/UnlockModal 时维护

    // ------------------------------------------------------------
    // 【2026-09·原子操作期间的玩家选择】计数式"决策持锁"（用户口径）：
    //   一个原子操作期间若需要玩家选择，**在玩家选择完成之前必须阻塞进程**——
    //   此期间只有持续效果可以影响游戏，不得有新的行动/触发效果进入堆叠。
    //   该持锁可嵌套（多层窗口/多处等待），用计数而非布尔，且**绝不因某个模态窗
    //   关闭而误放**（旧实现里 `NotifyModalClosed` 会直接解锁，把外层持锁一并掀掉）。
    //   持有者：① 单机 View 的每个选择窗（Arena.LockChoiceWindow）；
    //           ② 引擎/规则类等待玩家回包的联机决策（EffectEngine.BeginGatewayFlow、
    //              领袖/道途/遏制/预测规则、JC119 免费打出取目标、恢复步骤弃牌循环）。
    // ------------------------------------------------------------
    private int _decisionHoldDepth;
    public int DecisionHoldDepth => _decisionHoldDepth;

    /// <summary>【2026-09】进入"等待玩家决策"的原子持锁段（可嵌套，必须与 <see cref="EndDecisionHold"/> 成对）。</summary>
    public void BeginDecisionHold()
    {
        _decisionHoldDepth++;
        _atomicLock = true;
    }

    /// <summary>【2026-09】退出"等待玩家决策"的原子持锁段；计数归零且无模态窗时才真正解锁。</summary>
    public void EndDecisionHold()
    {
        if (_decisionHoldDepth > 0) _decisionHoldDepth--;
        if (_atomicSections > 0) return;      // 【SYS-01】外层原子分段仍持有 ⇒ 不得解锁
        if (_decisionHoldDepth <= 0 && _openModalCount <= 0)
        {
            UnlockAtomic();
            // 【SYS-01·2026-11-24】锁**真的归零**时把持锁期间缓冲的触发一次性派发，与
            // `ReleaseAtomicAndFlushTriggers` 同口径（"锁一释放就整批出去"，不分多次）。
            //
            // 为什么必须在这里补：决策持锁是**唯一**一条"锁在我们自己手里被释放、却没有收尾调用"的路径。
            // 典型是地区赢取等归位顺序（`AreaManager.AskAwayOrderThenResolveAsync`）——结算与
            // `OnEngineChainSettled` 都在 `HoldDecisionAsync` **之内**跑，那时 `_decisionHoldDepth > 0`
            // ⇒ `OnEngineChainSettled` 的 `ExitAtomicWhenIdle()` 与 `FlushStagedTriggersIfIdle()` 都空转，
            // 缓冲的赢取触发（DQ007「赢取本地区时全场角色各 1 伤」）此后再无出口 ⇒ 伤害永不落地。
            // 全量回归实测：该缺陷在基线已存在（A/B 压平分段后同样红），属本批顺带修。
            FlushStagedTriggersIfIdle();
        }
    }

    /// <summary>
    /// 【2026-09】联机"等待玩家回包"期间的统一持锁入口：把整段异步决策包在决策持锁内
    /// （服务端没有 View 帮忙 <see cref="NotifyModalOpened"/>）。与单机窗口持锁语义一致。
    /// </summary>
    public async System.Threading.Tasks.Task<T> HoldAtomicDuringDecisionAsync<T>(System.Func<System.Threading.Tasks.Task<T>> flow)
    {
        BeginDecisionHold();
        try { return await flow(); }
        finally { EndDecisionHold(); }
    }

    public void NotifyModalOpened() { _openModalCount++; EnterAtomic(); }
    public void NotifyModalClosed()
    {
        _openModalCount = Math.Max(0, _openModalCount - 1);
        if (_atomicSections > 0) return;      // 【SYS-01】外层原子分段仍持有 ⇒ 关窗不解锁
        if (_openModalCount <= 0 && _decisionHoldDepth <= 0) UnlockAtomic();
    }

    /// <summary>
    /// 【2026-11-25】锁**真的**归零（分段/模态/决策三本账全清）的唯一出口。
    ///
    /// 除了置 `_atomicLock = false`，还要关闭"一笔操作＝一组死亡"的监听资格作用域
    /// （`CardManager.EndDeathListenerScope`）。四个解锁点（`ExitAtomic` / `EndDecisionHold` /
    /// `NotifyModalClosed` / `ExitAtomicWhenIdle`）必须全部走这里——漏一处，快照就会跨操作残留，
    /// 让"上一笔操作里已经离场的卡"在下一次死亡里仍被当成监听者。
    /// </summary>
    private void UnlockAtomic()
    {
        _atomicLock = false;
        EE?.CardManagerRef?.EndDeathListenerScope();
    }

    /// <summary>同步原子段结束时调用：若没有任何模态窗口仍打开、也没有决策持锁，则原子操作已完整结束，解除规则层锁。</summary>
    public void ExitAtomicWhenIdle()
    {
        // 【SYS-01】外层原子分段仍持有 ⇒ 内层收尾不得解锁（这一步以前会掀掉外层的锁）
        if (_atomicSections > 0) return;
        if (_openModalCount <= 0 && _decisionHoldDepth <= 0) UnlockAtomic();
    }

    // ============================================================
    // 【状态触发·2026-11-10】"条件达成即触发"的重算入口
    // ============================================================
    /// <summary>正在做状态触发重算（防自递归：重算 → 入堆 → 结算 → 收尾 → 又重算）。</summary>
    private bool _evaluatingStateTriggers;

    /// <summary>
    /// 【JZ065·2026-11-24】"有封印落地、状态触发还没评估过"的待办位。
    ///
    /// 为什么需要：`SealCard` 是封印的唯一出口，但**不是**每个调用者都在引擎结算链里
    /// （PM 调试命令 `seal` 直调；它对"封印着三张就转变"这类 `StateCondition` 效果没有任何收尾点）
    /// ⇒ 第三张封印成功后转变永远不发生（用户反馈）。这里只做"记一笔"，
    /// 真正重算仍交给 `TryEvaluateStateTriggers` 的同一套门禁（无原子段、堆叠空、未在重算）。
    /// 消费点＝`FlushStagedTriggersIfIdle`（引擎各条收尾都会经过它）与 `SealCard` 末尾的即时尝试。
    /// </summary>
    private bool _stateTriggerPending;

    /// <summary>【JZ065】标记"状态触发待评估"（封印等引擎外的局面变化调用）。</summary>
    public void MarkStateTriggersPending() => _stateTriggerPending = true;

    /// <summary>
    /// 【状态触发·2026-11-10】在**局面收尾**重算"条件达成即触发"的效果（`EffectTiming.StateCondition`）。
    ///
    /// 调用点＝两个"已落地"的收尾点：`ResolveStackTop` 尾（同步结算完一轮）与
    /// `OnEngineChainSettled`（挂起-续算链跑完）。两处都必须满足三个前提才重算：
    ///  ① **`_atomicLock` 已解除** —— 结算中途推触发会与"结算持锁"打架（拒绝让过/出牌）；
    ///  ② **堆叠为空** —— 还有条目待结算时重算，会把"这一批的中间态"当成达成的条件；
    ///  ③ 未在重算中（`_evaluatingStateTriggers`）。
    ///
    /// ⚠ 不要改成"每次移动/放标志就调"：那些是**局面变化**，不是**收尾**。同一次结算里放 3 个标志
    /// 会各调一次，而条件只该在"这批动作都做完"后判一次（否则中途半成品局面会误触发）。
    /// </summary>
    public void TryEvaluateStateTriggers(bool allowPendingStack = false)
    {
        if (_evaluatingStateTriggers) return;
        if (_triggerRegistry == null) return;
        if (_atomicLock) return;
        // 【JZ065·2026-11-25】`allowPendingStack`：只在**已确认落地的提交点**（`FlushStagedTriggersIfIdle`）
        // 放行"堆叠里还有别的条目"的情形——那正是用户口径"原子锁撤锁时所有收集的触发同一个窗口"要合并的时刻。
        // 常规调用（结算收尾）仍要求堆叠为空：那里非空代表"这一批的中间态"，提前判会误触发。
        if (_stackManager == null || (!allowPendingStack && !_stackManager.IsEmpty)) return;

        _stateTriggerPending = false;   // 【JZ065】本次真的重算了 ⇒ 待办位消费掉
        _evaluatingStateTriggers = true;
        try { _triggerRegistry.EvaluateStateTriggers(); }
        catch (System.Exception ex)
        {
            // 状态触发是"额外的"重算：任何异常都不允许打断正常的回合流程（只记日志）。
            GD.PrintErr($"[StateTrigger] ⚠ 重算异常（已吞掉，回合继续）：{ex.Message}");
        }
        finally { _evaluatingStateTriggers = false; }
    }

    /// <summary>
    /// 【A55】效果层"挂起-续算"跑完一轮后的**结算收尾**（与 `ResolveStackTop` 同步段末尾对称）：
    /// 挂起时 `ResolveStackTop` 已提前 return ⇒ 地区赢取检查 / 解原子锁 / 免费打出队列 需要在这里补做，
    /// 否则服务端会一直握着原子锁（死锁）且漏掉地区赢取与 JC119 的免费打出队列。
    /// 由 `EffectEngine.ContinuePendingChain()` 在"链上不再等待输入"时调用。
    /// </summary>
    public void OnEngineChainSettled()
    {
        // 【S07·2026-11-14】收尾闸门（唯一判据在 `SettlementSession`，这里只问一句）：
        //  · 会话已 `Aborted`（换局）⇒ 不执行；
        //  · 同一结算世代内已经收尾过 ⇒ 不重复执行（快照/免费打出都是**外部可见**的副作用，
        //    重复收尾会让客户端连收两份快照、JC119 的队列被重跑）。
        // 挂起-续算每发生一次世代就变，故"每代一次"不会挡住多次挂起的正常链路。
        if (EE != null && !EE.TryBeginSettlementTail())
        {
            GD.Print("[TurnManager] ⏭ 跳过重复的结算收尾（同一结算世代已收尾）");
            return;
        }
        // 【2026-09·检视·续算】玩家在检视窗点『确认』后，继续同一张事务卡尚未结算的剩余效果
        // （JC062「检视 → （等确认） → 抓一张牌」，用户口径："抓牌排在确认之后"）。
        EE?.ContinueDeferredSettlement();

        // 【FIX06·2026-11-14】事务卡送墓：只在**整条效果链确实结束**时冲刷一次。
        // `ContinueDeferredSettlement()` 之上可能又发起新的询问（`HasPendingSettlement` 仍真）⇒ 继续等。
        if (EE == null || !EE.HasPendingSettlement) FlushPendingSorceryCleanup();

        // 【XQ044·2026-11-16】整条效果链确实结束 ⇒ "结算中"条目退出展示。
        // 放在 `NotifyResolutionSettled()` **之前**：那条通知会立即下发快照，客户端要拿到的是
        // "它已经不在了"的最终态。仍挂起（新发起的询问）则继续保留，绝不能提前淡出。
        if (EE == null || !EE.HasPendingSettlement) FinishPublicStackEntry();

        // 结算后若堆叠清空，立即检查是否有基础地区满足赢取条件（与 ResolveStackTop 同款）
        if (_stackManager != null && _stackManager.IsEmpty && _areaManager != null)
            _areaManager.TryStartAreaWin(_stackManager);

        // 【SYS-01】本段在**进结算时**就已认领（见 `_settlementSectionClaims`），故挂起续算与
        // 同步续算（重入）走的是同一条路：谁先到这里谁关一段。没有认领的路径（无结算段的收尾调用）
        // 仍沿用"空闲时解锁"的幂等口径。
        if (_settlementSectionClaims > 0)
        {
            _settlementSectionClaims--;
            EndAtomicSection();
        }
        else
        {
            ExitAtomicWhenIdle();
        }
        // 【状态触发·2026-11-10】挂起-续算链也跑完了（同 `ResolveStackTop` 尾），同样要重算一次：
        // 这条路径的收尾不进 `ResolveStackTop`（那里 `_resolveDeferred` 提前 return），
        // 漏了这里，凡是"经玩家选择才结算完"的效果（地域归位/检视确认/分配窗口）都无法触发状态效果。
        TryEvaluateStateTriggers();

        // 【JC119】效果请求的免费打出：正常打出流程（入堆叠/优先级窗口照常）
        ProcessQueuedFreePlays();

        // 【A55·联机 UI 刷新】本次"挂起-续算"已全部落地 ⇒ 通知服务端**立即下发快照**。
        // 缺陷实测（服务器日志 18:25）：JC007 检索经网关选牌后，"逆转异界之门 加入玩家1 手牌"发生在
        // 客户端回包的**异步续算**里，而 `MatchHost` 只在"意图流程结束"时推快照 ⇒ 客户端要等到
        // 下一次上行（让过）才看得到新手牌（"卡片加入手牌，玩家让过后才能看到手牌"）。
        NotifyResolutionSettled();

        // 【批4·2026-11-12】结算期缓冲的触发在本链完全落地后才开窗。
        // 必须**在 `NotifyResolutionSettled()` 之后**：排序窗里要展示"刚被消灭/刚落地"的卡，
        // 客户端得先拿到这一份快照，否则窗先到、卡还是旧投影（用户报过"窗口要选它却点不到"）。
        FlushStagedTriggersIfIdle();

        // 【S07】收尾跑完且确实没有挂起/延后工作 ⇒ 会话记 `Completed`（终态）。
        // 放在最后一行：前面的 `ContinueDeferredSettlement()` 可能又发起新询问，
        // 那种情况下 `HasPendingSettlement` 仍真，会话保持 `AwaitingInput` 不被误标完成。
        EE?.MarkSettlementCompletedIfIdle();
        if (!_publicHistoryInline && ResumeAutomaticStepAfterStack()) NotifyResolutionSettled();
    }

    /// <summary>
    /// 【FIX06·2026-11-14】把挂起期间暂缓送墓的事务卡一次性收进墓地（只在整条效果链结束后调用）。
    ///
    /// 三条纪律：
    ///  ① **幂等**：登记表取空后再处理，重复调用不会重复移动/重复广播；
    ///  ② **尊重去向**：效果已把本卡移到牌库/封印/计分区等合法落点时，不拽回墓地（XQ002 同款）；
    ///  ③ **每张只判一次**：同一张卡被登记多次（理论上不会）也只清理一次。
    /// </summary>
    private void FlushPendingSorceryCleanup()
    {
        if (_pendingSorceryCleanup.Count == 0) return;
        var list = _pendingSorceryCleanup.ToArray();
        _pendingSorceryCleanup.Clear();
        var cleaned = new HashSet<CardInstance>();
        foreach (var (card, completedPlay) in list)
        {
            if (card != null && cleaned.Add(card)) CleanupSorcery(card, completedPlay);
        }
    }

    private void CleanupSorcery(CardInstance card, StackEntry completedPlay)
    {
        if (card.CurrentZone is not (CardZone.Stack or CardZone.Hand))
        {
            GD.Print($"[Resolve] 事务卡 {card.PlayerTemplate?.CardName} 已被效果移到 {card.CurrentZone} → 尊重该落点");
            return;
        }

        GD.Print($"[Resolve] 事务卡 {card.PlayerTemplate?.CardName} 效果结算完毕 → 置入墓地");
        if (card.CurrentZone == CardZone.Stack && completedPlay?.HandSorceryStackVersion == card.VersionId)
            _cardManager?.MoveCardToGraveyard(card, GraveyardEntryCause.ResolvedHandSorcery,
                originPlayerId: completedPlay.ControllerId);
        else
            _cardManager?.MoveCardToGraveyard(card);
    }

    /// <summary>
    /// 【A55】"一次结算（含异步续算）已落地"的公开通知口：联机由 `MatchHost` 订阅
    /// `OnAsyncSettlementCompleted` 后**立即下发快照**，保证服务端异步落地的状态变化（检索入手 /
    /// 弃牌 / 封印 / 牺牲 / 可选支付…）在客户端即时可见。
    /// 同步结算路径由 `ResolveStackTop` 末尾经 `OnAsyncSettlementCompleted` 之外的上行流程覆盖，
    /// 引擎侧挂起-续算与规则类（领袖/道途/遏制/预测）的异步流程统一调本方法。
    /// </summary>
    public void NotifyResolutionSettled() => OnAsyncSettlementCompleted?.Invoke();

    // ============================================================
    // 内部状态
    // ============================================================
    // EquivalenceProjectionRunner 也读取当前窗口的让过记录。
    private readonly HashSet<int> _passedPlayers = new();

    internal int PassedSeatsMask => (_passedPlayers.Contains(1) ? 1 : 0) | (_passedPlayers.Contains(2) ? 2 : 0);
    internal long PublicHistorySequence => _publicHistorySeq;
    private void ResetPassWindow() => _passedPlayers.Clear();

    private void ResetPriorityWindow()
    {
        ResetPassWindow();
        PriorityPlayerId = GetPriorityPlayer();
    }

    /// <summary>另一位玩家（2 人局）：1→2，2→1。让过后行动权**显式**交给另一方，不再盲目翻转。</summary>
    public static int OtherPlayerId(int playerId) => playerId == 1 ? 2 : 1;

    // ============================================================
    // 【规则简化】免让过步骤的自动推进
    // ------------------------------------------------------------
    // 重置步骤 / 恢复步骤 / 移交先手不再等待"双方连续让过"：
    //   · 重置、恢复：各自 `DoXxx` 末尾调用 `TryAutoAdvance()`——**仅当堆叠为空**时直接推进
    //     （堆叠非空＝有触发待响应，仍走既有让过窗口，保持"响应窗口隔离在阶段外"的语义）；
    //   · 移交先手：原本就直接 `NextTurn()`，不经让过。
    // 递归保护：`DoPassTurn → NextTurn → EnterPhase(StartReset) → DoReset → TryAutoAdvance` 会形成
    // "重置→准备"的自动链（重置免让过后必然继续推进），再加用户效果触发可能出现更长的连续自动推进；
    // 用 `_autoAdvanceDepth` 计数兜底，超过阈值即告警并停止自动推进（退回让过窗口），防止递归过深/死循环。
    // ============================================================
    private int _autoAdvanceDepth = 0;
    private bool _autoAdvanceWaitingForSettlement;
    private const int MaxAutoAdvanceDepth = 8;

    /// <summary>
    /// 【规则简化】免让过步骤的推进入口：**堆叠为空**时立即 `AdvancePhase()`，否则保持既有让过窗口不动。
    /// 仅在 `IsAutoAdvanceStep` 覆盖的步骤（重置 / 恢复）末尾调用。
    /// </summary>
    private void TryAutoAdvance()
    {
        if (!IsAutoAdvanceStep(CurrentPhase) || _playerManager?.IsGameOver == true) return;
        _autoAdvanceWaitingForSettlement = true;
        if (IsAtomicLocked || _stackManager?.Resolving != null) return;

        int stackCount = _stackManager?.Entries.Count ?? 0;
        if (stackCount > 0)
        {
            // 堆叠非空：有触发/效果待结算 → 仍需在优先权窗口内让过（本步骤不再自动推进）
            if (VerboseSteps)
                GD.Print($"⏭ [TurnManager] 【{CurrentPhaseDisplayName}】免让过步骤但堆叠非空（{stackCount} 项），转为等待双方让过");
            return;
        }

        // 恢复步骤：叠空即进入"手牌上限检查点"——若超上限则启动弃牌循环（门控，阻止提前离开）
        if (CurrentPhase == TurnPhase.EndRecover && !RecoverCanLeave())
        {
            RunRecoverHandLimitAsync();
            return;
        }

        if (_autoAdvanceDepth >= MaxAutoAdvanceDepth)
        {
            GD.PrintErr($"⚠ [TurnManager] 免让过自动推进深度达上限（{MaxAutoAdvanceDepth}），停止自动推进，退回让过窗口（阶段={CurrentPhase}）");
            return;
        }

        _autoAdvanceDepth++;
        try
        {
            _autoAdvanceWaitingForSettlement = false;
            GD.Print($"⏭ [TurnManager] 【{CurrentPhaseDisplayName}】免让过步骤：结算完毕且堆叠为空 → 直接推进下一阶段");
            AdvancePhase();
        }
        finally
        {
            _autoAdvanceDepth--;
        }
    }

    private bool ResumeAutomaticStepAfterStack()
    {
        if (!_autoAdvanceWaitingForSettlement || !IsAutoAdvanceStep(CurrentPhase) || IsAtomicLocked ||
            _recoverDiscardRunning || _triggerPhaseInFlight || _stackManager?.IsEmpty == false ||
            _stackManager?.Resolving != null || EE?.HasPendingSettlement == true || _playerManager?.IsGameOver == true)
            return false;
        TryAutoAdvance();
        return true;
    }

    // 重置或恢复时，规则牺牲可能异步挂起步骤，却没有堆叠条目来触发结算收尾。
    // 先派发牺牲产生的触发，再沿用原有门控处理手牌上限和阶段推进。
    internal void ResumeAfterRuleSacrifice()
    {
        if (_triggerBatchDepth == 0 && !_publicHistoryInline && ResumeAutomaticStepAfterStack())
            NotifyResolutionSettled();
    }

    /// <summary>对抗阶段的地区游标：本回合参与对抗的地区列表快照（按编号从小到大）。
    /// 进入 ActionSecond → CombatInvestigation 时建立，避免结算过程中地区增删导致索引错乱。</summary>
    private System.Collections.Generic.List<string> _combatAreaUids = new System.Collections.Generic.List<string>();
    /// <summary>当前正在结算对抗的地区索引（0-based，对应 _combatAreaUids）。</summary>
    private int _combatAreaIndex = 0;

    /// <summary>【P3·K18】本回合**已经为哪些地区追加过几次**"额外进行一次势力对抗"——
    /// 每个来源各追加一次（JC067 是角色卡 1 次；DQ016 洛杉矶是地区卡 1 次，
    /// 用户口径"和 JC067 同时存在时会有 **3 个**势力对抗"⇒ 追加次数＝来源数，必须计数而非布尔）。
    /// 重置步骤（`DoReset`）清空。</summary>
    private readonly System.Collections.Generic.Dictionary<string, int> _extraPowerDoneAreas
        = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.Ordinal);

    /// <summary>当前对抗地区 UID（无地区时为空串）。</summary>
    public string CurrentCombatAreaUid =>
        (_combatAreaIndex >= 0 && _combatAreaIndex < _combatAreaUids.Count) ? _combatAreaUids[_combatAreaIndex] : "";
    /// <summary>当前对抗地区序号（1-based，无地区时为 0），供 UI 显示"1地区调查步骤"。
    /// 取 AreaManager 注册的<b>真实槽位编号</b>（与 Arena UI 一致），避免游标序号错位。</summary>
    public int CurrentCombatAreaNo
    {
        get
        {
            // 【联机投影】客户端 TurnManager 没有权威的地区游标（_combatAreaUids / _areaManager），
            // 只能靠服务端快照下行的序号（ApplySnapshot 写入）；服务端本字段恒 0，行为不变。
            if (_projectedCombatAreaNo > 0) return _projectedCombatAreaNo;
            string uid = CurrentCombatAreaUid;
            if (uid == "") return 0;
            int realNo = _areaManager != null ? _areaManager.GetSlotIndex(uid) : 0;
            return realNo > 0 ? realNo : _combatAreaIndex + 1;
        }
    }

    /// <summary>【联机投影】快照下行的对抗地区序号（仅客户端写入；服务端恒 0）。</summary>
    private int _projectedCombatAreaNo = 0;

    // ============================================================
    // 生命周期
    // ============================================================
    public override void _Ready()
    {
        Instance = this;
        //【MVC 收口】TurnManagerRef 注入已收归 GameInitializer（effectEngine.TurnManagerRef = TurnManager），
        // 此处不再重复注入（避免依赖 EffectEngine.Instance 已创建的时序脆弱性）。
        // P2：回合结束时还原所有"直到回合结束"的时效修正（持续/修正栈）
        OnTurnEnded += (turn) => EE?.ExpireTurnEndEffects(turn);
        GD.Print("✅ TurnManager 单例初始化完成");
    }

    /// <summary>
    /// 注入依赖的 Manager 引用（在 GameInitializer 中调用）
    /// </summary>
    public void Initialize(DeckManager deckManager, PlayerManager playerManager, CardManager cardManager)
    {
        _deckManager = deckManager;
        _playerManager = playerManager;
        _cardManager = cardManager;

        // 注（2026-08-11·目标丢失总线清零）：原 CardManager.OnCardStateChanged 订阅
        // （OnCardStateChangedHandler，含翻面③与移动⑥两条即时置位分支）已删除。
        // 目标丢失判定全部下沉到【结算时】的 IsTargetLost 三段链：
        //   ① 实例不存在/离场 → ② 版本号比对（覆盖离场/翻面/子类别等一切 BumpVersion 场景）
        //   → ③ TargetValidity.Check（本地区发动地快照、Friendly/Enemy 等静态条件复检）。
        // 至此不再有任何"目标丢失"相关总线；剩余总线（OnPostMove / OnCardStateChanged）纯供 UI 刷新。

        //【MVC 收口】触发系统三实例的委托注入移至 SetTriggerSystem（由 GameInitializer 在
        // 创建 TriggerRegistry/TriggerEmitPoints 后调用），此处不再有 static 注入。
    }

    /// <summary>
    ///【MVC 收口】注入触发系统三实例（由 GameInitializer 装配后调用）。
    /// TriggerRegistry 负责收集匹配，RunTriggerPhase（既有排序窗口/入栈/让过）仍由本类驱动；
    /// TriggerEmitPoints 供本类业务点（现身/进场/回合开始/机动/回合结束）广播触发事件。
    /// 新增触发时机时，只需在 GameEvent 枚举 + TriggerRegistry.EventToTiming 增加映射，
    /// 并在对应业务点经 _triggerEmitPoints / _gameEventBus.Emit(...)。
    /// </summary>
    /// <summary>广播辅助层（只读）：供 `EffectEngine` 等业务点使用同一份 Emit 收口
    /// （如隐秘对抗的 `SecretDuelWon` / `SecretDuelEnded`）。未装配触发系统时为 null。</summary>
    public TriggerEmitPoints EmitPoints => _triggerEmitPoints;

    public void SetTriggerSystem(TriggerRegistry registry, TriggerEmitPoints emitPoints, GameEventBus bus)
    {        _triggerRegistry = registry;
        _triggerEmitPoints = emitPoints;
        _gameEventBus = bus;

        registry.GetAllInstances = () => _cardManager?.ScanInstances() ?? System.Array.Empty<CardInstance>();
        // 联机（InputGateway 注入）走网络化异步流程；单机/测试仍走原同步流程，行为不变。
        registry.RunTriggerPhase = (triggers) => RunTriggerPhaseDispatch(triggers, onAllCompleted: () =>
        {
            GD.Print($"[Trigger] 触发阶段结束，进入正常响应让过流程（总线驱动）");
        });
        // 进场/现身触发统一走 RunTriggerPhase 排序窗口（先收集→玩家排序窗口→确认→入栈）；
        // 需选目标的触发在 RunTriggerPhase→PushOrderedTriggers→EnsureTargetThenPush 中弹选（含跨争夺区候选），
        // 不再走"直接入栈"快捷路径。原 PushTriggerForCard 委托已废弃，保留字段兼容。
        // 【2026-09 修复·JC043】"**没有合法目标的效果不得加入触发排序窗口**"：
        // 收集阶段即用**与实际取目标同一套候选枚举**（`GetValidTargetUidsForTrigger` /
        // `PlayerTargetPool.Collect`）判定；空 ⇒ 不收集（于是排序窗里不会再出现"点了也没法选目标"的条目）。
        registry.HasLegalTargetsForTrigger = HasLegalTargetsForTrigger;
        // 【秘社·2026-10 用户口径·MSJC016】秘社的"首个准备步骤触发"（`TurnStartEffectList`）不在
        // `PlayerTemplate.EffectDataList` 里，实例扫描天然扫不到 ⇒ 由 `TriggerRegistry` 显式合成后并入
        // **同一个触发管线**（排序窗口 → 入堆叠 → 让过 → 结算）。这里只提供两个事实来源：
        //  ① 秘社区卡实例（Zone 真相源在 ZoneManager）；
        //  ② "这一回合算不算第一个准备步骤"（一次性门禁，判定权留在 Controller）。
        registry.CouncilZoneCards = () =>
        {
            var all = new System.Collections.Generic.List<CardInstance>();
            if (_zoneManager == null) return all;
            for (int pid = 1; pid <= 2; pid++)
            {
                var list = _zoneManager.GetZoneCards(CardZone.CouncilZone, pid);
                if (list != null) all.AddRange(list);
            }
            return all;
        };
        registry.ShouldCollectCouncilTurnStart = () => TurnCount == 1;

    }

    /// <summary>
    /// 【2026-09 修复·JC043】某触发效果此刻**是否有合法目标**（收集阶段门禁）：
    ///  · 不需要选目标（`NeedsSelection=false` / `Kind=None` / 群体动作）→ 恒 `true`（照常收集）；
    ///  · 玩家目标（K24）→ `PlayerTargetPool.Collect` 非空；
    ///  · 地区目标（机动/目标地区）→ 存在"其他争夺区"（与 `GetValidTargetUidsForTrigger` 同源）；
    ///  · 卡目标 → `GetValidTargetUidsForTrigger` 非空（含 K14 区域牌堆目标）。
    /// 复用**同一套候选枚举**，不新增第二套规则；判定为空即"没得选" ⇒ 该触发不收集。
    /// </summary>
    private bool HasLegalTargetsForTrigger(CardInstance card, Script.Data.Effects.EffectData data,
        TriggerContext ctx)
    {
        var probe = new Script.Data.Effects.StackEffectInstance
        {
            Source = card,
            ControllerId = card?.ControllerId ?? 0,
            EffectDataRef = data,
            IsAreaTarget = data?.Target?.Kind == TargetKind.Area,
            SourceAreaAtTrigger = ctx?.SourceAreaAtTrigger,
        };
        return HasLegalTargetsForTrigger(probe);
    }

    private bool HasLegalTargetsForTrigger(StackEffectInstance trigger)
    {
        var spec = trigger.EffectDataRef?.Target;
        if (spec == null || spec.Kind == TargetKind.None || !spec.NeedsSelection) return true;
        if (PlayerTargetPool.IsPlayerSpec(spec))
            return PlayerTargetPool.Collect(spec, trigger.ControllerId, _playerManager).Count > 0;
        return GetValidTargetUidsForTrigger(trigger).Count > 0;
    }

    /// <summary>
    /// 记录目标入栈快照，供结算时比对目标是否丢失。在目标锁定入栈后调用（PushTriggerToStack / PlayCard）。
    /// 记录三项：
    ///  · TargetVersionId —— 核心比对依据，结算时不一致即判丢失（覆盖离场/翻面/夺控/子类别变更等）；
    ///  · SourceZoneDetailSnapshot —— 规则⑥"本地区"的发动地基准（争夺区内移动不刷版本号，靠它兜住）；
    ///  · SourceControllerSnapshot —— Friendly/Enemy 复检的敌我基准（来源事后被夺控不改变入栈时的敌我关系）。
    /// 注（2026-08-11）：原目标侧的控制者/子类别快照已删除，其语义由版本号方案统一覆盖。
    /// </summary>
    private void CaptureTargetSnapshot(Script.Game.Entities.StackEntry entry)
    {
        if (entry == null || string.IsNullOrEmpty(entry.TargetCardUid)) return;
        var target = _cardManager?.GetInstance(entry.TargetCardUid);
        if (target == null) return;
        entry.HasTargetSnapshot = true;
        // 注（2026-08-11）：TargetVersionId 已由 StackManager.Push 统一收口登记（D16），此处不再重复赋值，
        // 避免双重登记；本方法仅保留来源快照（规则⑥本地区 / Friendly-Enemy 复检基准）。
        // 记录来源(自身)快照：来源卡可能为另一张（JC030 来源≠自身）或同卡（CanTargetSelf）。
        var src = entry.SourceCard ?? _cardManager?.GetInstance(entry.SourceCardUid);
        if (src != null)
        {
            // 【触发语义】"本地区"基准优先取**触发时所在地区**（触发来源卡的那个 StackEffectInstance 快照）：
            // 死亡触发（卡已进墓地）与"进场即死"的进场触发，此后 src.ZoneDetailId 已为 null，
            // 只有触发时地区才是规则⑥要的那个"发动地"。
            string triggerArea = entry.StackEffect?.SourceAreaAtTrigger;
            entry.SourceZoneDetailSnapshot = !string.IsNullOrEmpty(triggerArea) ? triggerArea : src.ZoneDetailId;
            entry.SourceControllerSnapshot = entry.StackEffect?.ControllerId > 0
                ? entry.StackEffect.ControllerId
                : src.ControllerId;
            entry.HasSourceZoneSnapshot = true;
        }
        // 进场触发的上下文目标要到 StackManager.Push 才登记版本。此时 -1 是合法值，
        // Web 上直接插值负数会请求运行时缺失的文化数据，导致整个 WASM 中止。
        GD.Print($"🎯 [目标锁定] 条目 {entry.SourceCardUid ?? entry.SourceCard?.UID} 取目标卡 {entry.TargetCardUid}" +
                 $"（名称={target.PlayerTemplate?.CardName}, 当前区={target.ZoneDetailId}, 控制者={target.ControllerId}），" +
                 $"记录入栈快照：版本号={Script.IO.WebSafeText.Int(entry.TargetVersionId)}，来源地区={entry.SourceZoneDetailSnapshot}，来源控制者={Script.IO.WebSafeText.Int(entry.SourceControllerSnapshot)}");
    }

    /// <summary>注入 Arena 引用（用于打开触发排序窗口 / 选目标窗口）。</summary>
    public void SetTriggerView(ITriggerView view) => _view = view;

    // ==================== 【P2】弃牌（手牌 → 墓地） ====================
    /// <summary>随机源（随机弃牌用）。由 GameInitializer 注入，禁止在流程内 new Random()。</summary>
    private Script.Game.IRandomSource _rng;
    public void SetRandomSource(Script.Game.IRandomSource rng) => _rng = rng;
    /// <summary>【LC 批B4】只读随机源：混乱进场落点等新规则复用**同一份可复现随机源**（禁止 new Random()）。</summary>
    public Script.Game.IRandomSource RandomSource => _rng;

    /// <summary>UI 侧每次弃牌一张后的事件（可选，供表现层刷新手牌）。</summary>
    public event System.Action<int, CardInstance> OnCardDiscarded;

    /// <summary>取某玩家当前手牌（副本，供"选一张弃掉"的候选构建）。</summary>
    public List<CardInstance> GetHandOf(int playerId)
        => _cardManager != null ? new List<CardInstance>(_cardManager.GetHandCardsByOwner(playerId)) : new List<CardInstance>();

    /// <summary>
    /// 【P2·弃牌唯一出口】把给定手牌弃入墓地，并广播 `OnDiscard`。
    /// 规则：手牌 → 墓地；只有"弃牌"走本方法（回手/回牌库/进墓地结算都不是弃牌）。
    ///
    /// 【OnDiscard 粒度·用户 2026-09 口径】**一次调用 = 一批，只广播一次**（与 `OnDraw` 同口径）：
    /// 本批全部弃完后广播一次，`ExtraInt` = **本次弃牌动作的总张数**
    /// （供 JC040「每当敌方玩家弃牌时，遏制X，X＝此次弃牌的数量」按批取数——不是逐张各触发一次）。
    /// </summary>
    /// <param name="discarderId">弃牌者（`OnDiscard` 的引发玩家 = 他，供"每当敌方玩家弃牌时"判定）。</param>
    /// <param name="cards">要弃的牌（非手牌/空引用自动跳过）。</param>
    /// <param name="batchSize">本次弃牌动作的总张数（`OnDiscard` 的 ExtraInt）；批内实际弃掉的张数不足时按实际张数广播。</param>
    /// <param name="causePlayerId">
    /// 【XQ010·2026-11-09】**致因玩家**＝造成这次弃牌的效果控制者（`-1`＝无对手致因，如回合结束弃牌/自己付费弃牌）。
    /// 与 <paramref name="discarderId"/>（弃牌者）**不同**：卡文「对手的卡牌或能力令你弃掉」按致因判定。
    /// 缺省 `-1` ⇒ 旧调用点行为不变（谓词 `DiscardCausedByEnemy` 判不满足）。
    /// </param>
    /// <param name="byEffect">是否为效果结算时的弃牌。</param>
    /// <param name="isCardCost">是否为打出卡牌或发动能力所支付的弃牌代价。</param>
    /// <returns>实际弃掉的张数。</returns>
    public int DiscardCards(int discarderId, System.Collections.Generic.IEnumerable<CardInstance> cards, int batchSize = 1,
        int causePlayerId = Script.Data.Effects.TriggerContext.NoPlayer, bool byEffect = false, bool isCardCost = false)
    {
        int discarded = 0;
        if (cards == null || EE.IsEnemyEffectDiscardBlocked(discarderId, causePlayerId)) return 0;
        var graveyardCause = isCardCost ? GraveyardEntryCause.DiscardCost : GraveyardEntryCause.Discard;
        var discardedCards = new List<CardInstance>();
        foreach (var card in cards)
        {
            if (card == null) continue;
            if (card.CurrentZone != CardZone.Hand)
            {
                GD.Print($"[TurnManager] 弃牌跳过 {card.PlayerTemplate?.CardName}：不在手牌（{card.CurrentZone}）");
                continue;
            }
            // 【XQ010】把致因记到卡上：结算阶段拿不到收集期的 TriggerContext，谓词回落读这个字段。
            card.LastDiscardCausePlayerId = causePlayerId;
            // 【R06·2026-11-30】带上"弃牌"致因：WM098 枯井只认「从手中**弃掉**的传闻牌」，
            // 这条是全库唯一的弃牌出口（随机弃 / 自选弃 / 支付弃牌代价都汇到这里）。
            _cardManager.MoveCardToGraveyard(card, graveyardCause, byEffect, originPlayerId: discarderId);
            if (card.CurrentZone.IsGraveyardLike())
                RecordHistoryEffectDetail($"玩家 {discarderId} 弃掉{HistoryPublicCardLabel(card)}");
            OnCardDiscarded?.Invoke(discarderId, card);
            discardedCards.Add(card);
            GD.Print($"[TurnManager] 玩家{discarderId} 弃牌：{card.PlayerTemplate?.CardName}（本次共 {batchSize} 张）"
                     + (causePlayerId >= 0 ? $"，致因=P{causePlayerId}" : ""));
            discarded++;
        }
        // 【OnDiscard 粒度】一次弃牌动作只广播一次；条件满足时该牌还在手牌 → 区域快照按"手牌"记录。
        if (discarded > 0)
            _triggerEmitPoints?.OnDiscard(discardedCards[0], discarderId,
                batchSize > 0 ? System.Math.Min(batchSize, discarded) : discarded, causePlayerId, discardedCards);
        // 【UI 刷新】弃牌是"模型已变、请刷新"的可见变更：显式广播 UI 通知总线。
        // 单机 Arena 订阅 OnVisualDirty → OnAssetsChangedHandler + ArrangeAllCards（与出牌/激活等同一收口通道），
        // 保证手牌/墓地 UI 与数据同步；不再依赖"ZoneManager.OnCardMoved→SyncCardUIToZone"这一单一路径，
        // 避免在恢复步骤等异步流程中因时序问题导致界面滞后。
        if (discarded > 0)
            Script.Manager.UiNotificationBus.Instance?.NotifyVisualDirty();
        return discarded;
    }

    /// <summary>【P2】随机弃牌（张数 = count 与手牌数的较小值），走注入的可复现随机源。</summary>
    public int DiscardRandom(int discarderId, int count, int batchSizeOverride = -1,
        int causePlayerId = Script.Data.Effects.TriggerContext.NoPlayer, bool byEffect = false)
    {
        if (EE.IsEnemyEffectDiscardBlocked(discarderId, causePlayerId)) return 0;
        var hand = GetHandOf(discarderId);
        int total = System.Math.Min(System.Math.Max(0, count), hand.Count);
        if (total <= 0) return 0;
        var picked = new List<CardInstance>();
        for (int i = 0; i < total; i++)
        {
            int idx = _rng != null ? _rng.Next(hand.Count) : 0;
            picked.Add(hand[idx]);
            hand.RemoveAt(idx);
        }
        return DiscardCards(discarderId, picked, batchSizeOverride > 0 ? batchSizeOverride : total, causePlayerId, byEffect);
    }

    // ==================== 【P2】封印（Seal） ====================
    /// <summary>
    /// 【P2·封印唯一出口】把 `sealing` 封印到 `host` 上（沿用 PM 调试命令确立的既有机制）：
    ///  ① 双向引用：`sealing.SealedBy = host`、`host.SealedCards.Add(sealing)`；
    ///  ② 标记：`sealing.IsSeal = true`（本卡是封印卡）、`host.IsSealed = true`（本卡被封印）；
    ///  ③ 区域：封印卡移入 `SealedZone`（不进争夺区桶），`ZoneDetailId` = 宿主所在地区；
    ///  ④ 触发：广播 `OnSealed`；
    ///  ⑤ 连带：宿主离场时封印卡回 OWNER 手牌（`ZoneManager.DetachSealedCards` 已实装）。
    /// </summary>
    /// <param name="faceDown">是否"背面朝上"封印（JC119：你的对手不能检视该牌）。会进入快照投影做信息隔离。</param>
    /// <returns>是否成功。</returns>
    private readonly Dictionary<int, int> _lastCouncilSealTurn = new();

    internal bool CouncilReceivedSealThisTurn(int playerId)
        => _lastCouncilSealTurn.TryGetValue(playerId, out int turn) && turn == TurnCount;

    public bool SealCard(CardInstance sealing, CardInstance host, bool faceDown = false)
    {
        if (sealing == null || host == null || sealing == host) return false;
        // 【指示物·2026-11-25 用户口径】"指示物角色/附属只要改变了版本号就消失（包括翻面）"。
        // 封印会把它移进封印区（刷版本号）⇒ 它在这一刻就离场消失。必须在建立封印关系**之前**拦下：
        // 先建关系再消失会让宿主 `SealedCards` 残留一张已消失的卡、并给一张不存在的牌发封印时机
        // （JZ064「封印时置入手牌」、JZ065「封印三张转变」都会被骗）。
        if (TokenLifecycleRule.IsToken(sealing))
        {
            _zoneManager?.VanishToken(sealing, $"作为封印牌封给 {host.PlayerTemplate?.CardName ?? host.UID}");
            return true;   // 封印动作成立：这张指示物被用掉了，只是它没有留在宿主下面
        }
        var previousZone = sealing.CurrentZone;
        bool wasSpirit = DamageRules.IsSpirit(sealing);
        // 【BQ010】待封印牌当前位于牌库时（如隐秘对抗结束后回牌库底再自封印），先从数据层牌库移除，
        // 杜绝「牌库列表 + 封印区」双持；List.Remove 幂等，与 ZoneManager.RemoveFromAllZones 兼容。
        if (previousZone == CardZone.Deck)
            RemoveCardFromDeckOf(sealing.OwnerId, sealing);
        // 【2026-11-01·批次五 用户口径】"检查一下 seal 有没有禁止一张已经被封印的卡再次封印给其他卡，
        // 不应该限制"。旧实现见到 `SealedBy != null` 直接失败并提示"…已经被…封印，先 unseal"，
        // 而 `unseal` 在生产里**根本不存在**（只有 PM 面板自造的这条提示）⇒ 玩家被提示去做一件做不到的事。
        // 封印在规则上是**状态**而不是"一次性绑定"：改封到另一个宿主＝先把旧宿主上的关联摘干净，
        // 再建新关联（旧宿主若已无封印卡，`IsSealed` 一并复位）。**不**额外发一次"解除封印"事件
        // （本方法只对"封印动作"负责，广播仍是一次 `OnSealed`）。
        if (sealing.SealedBy != null)
        {
            var oldHost = sealing.SealedBy;
            oldHost.SealedCards?.Remove(sealing);
            if (oldHost.SealedCards != null && oldHost.SealedCards.Count == 0) oldHost.IsSealed = false;
            GD.Print($"[TurnManager] 🔁 重新封印：{sealing.UID} 先解除与 {oldHost.UID} 的封印关系（用户口径：不限制）");
            sealing.SealedBy = null;
        }

        sealing.SealedBy = host;
        sealing.IsSeal = true;
        sealing.IsSealed = false;             // IsSealed 标在【宿主】上
        sealing.IsSealedFaceDown = faceDown;  // 信息隔离：背面朝上的封印牌对对手不可见
        if (host.SealedCards == null) host.SealedCards = new List<CardInstance>();
        host.SealedCards.Add(sealing);
        host.IsSealed = true;

        string areaUid = host.AreaTemplate != null ? host.UID : host.ZoneDetailId ?? "";
        int? faceUpFieldVersion = _zoneManager?.MoveToSealedZoneForAction(sealing, areaUid,
            sealing.ControllerId >= 1 ? sealing.ControllerId : 1);
        if (sealing.CurrentZone == CardZone.SealedZone && ReferenceEquals(sealing.SealedBy, host)
            && host.CurrentZone == CardZone.CouncilZone && host.CouncilTemplate != null)
            _lastCouncilSealTurn[host.EffectiveControllerId] = TurnCount;
        // 【JZ064／JZ065·2026-11-25 用户口径】"原子锁撤锁时**所有收集的堆叠一起**在同一个窗口排序"。
        // 封印这一下会同时产生两类触发：
        //  · 事件触发（`OnSealed`，如 JZ064「一张本方灵体角色牌被封印时…」）；
        //  · 状态触发（局面已变，如 JZ065「封印着三张或更多牌时转变」）。
        // 旧实现先 `OnSealed`（无锁时**当场开窗**）再评估状态触发 ⇒ 后者只能排到下一批，
        // 玩家先看到 JZ064 的窗、结算完才看到 JZ065（实测两窗）。现在两者收进**同一个收集批次**，
        // 批次结束时一次性开窗；锁内则一并留到 `ReleaseAtomicAndFlushTriggers` 的统一出口。
        BeginTriggerBatch();
        try
        {
            // 【触发语义】封印时机：条件满足时封印卡仍在原处（此处按"封印动作发生"广播，入堆叠后不再看区）
            _triggerEmitPoints?.OnSealed(sealing, host, sealing.ControllerId, areaUid, previousZone, wasSpirit);
            // 【P3·F】封印落地 → 重判"按计数缩放的持续授予"（JC109「每有一张牌被封印在其上 → 一个黑刀」）
            // 与按封印数动态缩放的光环（MSBQ03「每有一张角色牌封印在其上，圣甲虫产业附属获得［黑星］」）。
            EE?.ReevaluatePrereqs(host.ControllerId);
            EE?.ReevaluateAuras(host.ControllerId);
            // 【JZ065·2026-11-24】「当…封印着三张或更多牌时，转变」是 `StateCondition`（局面触发）：
            // 它只在结算收尾重算，而 PM 的 `seal` 命令**不经过任何结算链** ⇒ 第三张封上去也不会转变。
            // 这里只记待办并做一次即时尝试（`TryEvaluateStateTriggers` 自带原子段/堆叠门禁；
            // 在结算中则原样留待 `FlushStagedTriggersIfIdle` 的最近安全提交点消费）。
            MarkStateTriggersPending();
            TryEvaluateStateTriggers();
            OfferCoreReturnAfterVersionChange(sealing, faceUpFieldVersion);
        }
        finally
        {
            EndTriggerBatch();
        }
        GD.Print($"[TurnManager] 🔒 封印：{sealing.PlayerTemplate?.CardName} → {host.PlayerTemplate?.CardName}（地区={areaUid}，背面={faceDown}）");
        return true;
    }

    /// <summary>
    /// 【2026-11-24·JZ065】"封印于地区"的**共享出口**（`SealedBy == null` ＋ `ZoneDetailId` 记地区）。
    ///
    /// 此前只有 PM 的 `sealarea` 命令手工拼这套状态（不广播 `OnSealed`、不重判持续授予、不标状态待评估），
    /// 于是"封印于地区"这张牌对引擎完全不存在：**封印时机不触发**、JC109「每被封印一张→黑刀」
    /// 这类按计数缩放的持续授予不重算、以及"此后局面变了"的状态触发（如封印总数达到阈值的
    /// `StateCondition`）没有评估入口（用户反馈的 JZ065 第三张封印不转变，PM 路径正属此类）。
    ///
    /// 与 <see cref="SealCard"/> 的关系：**同一个封印动作的两种落点**，尾段（事件 / 持续重判 / 状态待评估）
    /// 必须逐字相同；差别只在"没有宿主卡"——`host = null` 时 `OnSealed` 的 `ExtraString` 为空、
    /// `SealedHost` 为空（消费方按"封印于地区"分支，见 `TriggerEmitPoints.OnSealed` 注释）。
    /// </summary>
    /// <param name="areaUid">封印于哪个地区（争夺区 UID）。</param>
    /// <returns>是否成功（参数缺失/无 ZoneManager 时 false）。</returns>
    public bool SealCardToArea(CardInstance sealing, string areaUid)
    {
        if (sealing == null || string.IsNullOrEmpty(areaUid)) return false;
        // 【指示物·2026-11-25】与 `SealCard` 同一口径：封印＝离场 ⇒ 指示物直接消失，不留在封印区。
        if (TokenLifecycleRule.IsToken(sealing))
        {
            _zoneManager?.VanishToken(sealing, $"作为封印牌封于地区 {areaUid}");
            return true;
        }
        var previousZone = sealing.CurrentZone;
        bool wasSpirit = DamageRules.IsSpirit(sealing);
        // 【BQ010】待封印牌当前位于牌库时（如隐秘对抗结束后回牌库底再自封印），先从数据层牌库移除，
        // 杜绝「牌库列表 + 封印区」双持；List.Remove 幂等，与 ZoneManager.RemoveFromAllZones 兼容。
        if (previousZone == CardZone.Deck)
            RemoveCardFromDeckOf(sealing.OwnerId, sealing);

        // 改封：先摘掉旧宿主的关联（与 `SealCard` 同一口径：封印是状态，不是一次性绑定）
        if (sealing.SealedBy != null)
        {
            var oldHost = sealing.SealedBy;
            oldHost.SealedCards?.Remove(sealing);
            if (oldHost.SealedCards != null && oldHost.SealedCards.Count == 0) oldHost.IsSealed = false;
            sealing.SealedBy = null;
        }

        // 封印于地区不标 `IsSealed`（那个标记用于"宿主被压制"），靠 `SealedBy == null` ＋ `ZoneDetailId` 识别
        sealing.SealedBy = null;
        sealing.IsSeal = true;
        sealing.IsSealed = false;
        int owner = sealing.ControllerId >= 1 ? sealing.ControllerId : 1;
        int? faceUpFieldVersion = _zoneManager?.MoveToSealedZoneForAction(sealing, areaUid, owner);

        // 【JZ064／JZ065·2026-11-25】与 `SealCard` 同一口径：事件触发与状态触发收进**同一个收集批次**，
        // 批次结束一次性开窗（旧实现先发事件窗、后评估状态 ⇒ 变成两个排序窗）。
        BeginTriggerBatch();
        try
        {
            // 【触发语义】封印时机：条件满足时封印卡仍在原处（与 `SealCard` 一致，入堆叠后不再看区）
            _triggerEmitPoints?.OnSealed(sealing, null, owner, areaUid, previousZone, wasSpirit);
            // 封印落地 → 重判"按计数缩放的持续授予"（宿主缺省时按封印卡自己的控制者重算）
            EE?.ReevaluatePrereqs(owner);
            // 【JZ065】局面已变（封印总数/本卡封印牌数可能跨过阈值）⇒ 记待办并做一次即时尝试，
            // 结算中则由 `FlushStagedTriggersIfIdle` 在最近安全提交点消费（与 `SealCard` 同口径）。
            MarkStateTriggersPending();
            TryEvaluateStateTriggers();
            OfferCoreReturnAfterVersionChange(sealing, faceUpFieldVersion);
        }
        finally
        {
            EndTriggerBatch();
        }
        GD.Print($"[TurnManager] 🔒 封印：{sealing.PlayerTemplate?.CardName} → 地区 {areaUid}（无宿主卡）");
        return true;
    }

    // ==================== 【P2】洗牌（Shuffle） ====================
    /// <summary>【P2】洗某玩家的牌库（走 DeckManager 注入的可复现随机源，联机双端一致 / 重连可复原）。</summary>
    public void ShuffleDeckOf(int playerId)
    {
        if (_deckManager == null) return;
        if (playerId == 1) _deckManager.ShufflePlayer1();
        else _deckManager.ShufflePlayer2();
        _deckShuffleSeq++;
        GD.Print($"[TurnManager] 🔀 玩家{playerId} 牌库已洗牌（剩余 {_deckManager.GetPlayer1DeckCount()} / {_deckManager.GetPlayer2DeckCount()}）");
    }

    /// <summary>【P2】取某玩家牌库（只读副本，供检索筛选用）。</summary>
    public List<CardInstance> GetDeckOf(int playerId)
        => _deckManager == null
            ? new List<CardInstance>()
            : (playerId == 1 ? _deckManager.GetPlayer1DeckData() : _deckManager.GetPlayer2DeckData());

    /// <summary>【P2】取牌库顶 N 张（只读，不取出；供"自牌库顶 X 张中寻找"）。</summary>
    public List<CardInstance> PeekDeckOf(int playerId, int count)
        => _deckManager == null
            ? new List<CardInstance>()
            : (playerId == 1 ? _deckManager.PeekPlayer1(count) : _deckManager.PeekPlayer2(count));

    internal void PrepareBotDeck(int playerId, Script.Game.BotLibraryPurpose purpose,
        System.Func<CardInstance, bool> eligible = null)
        => _deckManager?.PrepareBotDeck(playerId, purpose, eligible);

    internal void PrepareBotDeck(int playerId, Script.Game.BotLibraryRequest request,
        System.Func<CardInstance, bool> eligible = null)
        => _deckManager?.PrepareBotDeck(playerId, request, eligible);

    internal bool CanReorderBotDeck(int playerId) => _deckManager?.BotLibrary.CanReorder(playerId) == true;

    /// <summary>【P2】把一张牌从其所在玩家的牌库中移出（检索取牌/牌库顶封印用），随后由调用方决定去向。
    /// 说明：`DeckManager.RemoveFromDeck` 按 `OwnerId` 定位牌库列表，故此处传入的 playerId 仅用于**校验**
    /// （发现"卡不在该玩家牌库"时打警告，避免检索把别处的卡误当牌库牌移出）。</summary>
    public void RemoveCardFromDeckOf(int playerId, CardInstance card)
    {
        if (_deckManager == null || card == null) return;
        if (!GetDeckOf(playerId).Contains(card))
        {
            GD.Print($"[TurnManager] ⚠ RemoveCardFromDeckOf：{card.PlayerTemplate?.CardName} 不在玩家{playerId} 牌库中（OwnerId={card.OwnerId}），按 OwnerId 移除");
        }
        _deckManager.RemoveFromDeck(card);   // 从牌库数据层移除（不改变 CurrentZone/区域桶，交由去向方法处理）
    }

    /// <summary>注入对抗结算管理器（由 GameInitializer 调用）</summary>
    public void SetCombatManager(CombatManager combatManager)
    {
        if (_combatManager != null) _combatManager.OnGatewayCombatSettled -= NotifyResolutionSettled;
        _combatManager = combatManager;
        // 【2026-11-01】反向注入：战斗伤害分配要用"触发收集批次"（同一次分配里多人死亡 ⇒ 死亡触发合成一窗）。
        if (_combatManager != null) _combatManager.TurnManagerRef = this;
        // 【2026-10-27】经网关的对抗落地（含 PM/GM 直达路径）→ 立即下发快照，
        // 否则客户端要等下一条上行才看到伤害/放回结果（实测"对抗后 UI 没刷新"）。
        if (_combatManager != null) _combatManager.OnGatewayCombatSettled += NotifyResolutionSettled;
    }

    /// <summary>
    /// 【K26】"分配战斗伤害阶段"是否正在进行（＝战斗对抗伤害分配窗口打开期间，既有单机也有联机路径）。
    /// 由 `CombatManager.IsDamageAssignmentOpen` 提供；`PhaseGateRule` 与各门禁读此属性，
    /// 从而把"不能在该阶段使用"收窄到**窗口打开的那一小段**（用户 2026-09 口径）。
    /// </summary>
    public bool IsDamageAssignmentOpen => _combatManager != null && _combatManager.IsDamageAssignmentOpen;

    /// <summary>注入堆叠管理器（由 GameInitializer 调用），用于打出卡入栈与响应窗口结算</summary>
    public void SetStackManager(StackManager stackManager)
    {
        // 重复注入时保持订阅幂等（对局重置会复用同一 Manager 实例）
        if (_stackManager != null)
        {
            _stackManager.OnDiscardEntry -= OnStackEntryDiscarded;
            _stackManager.OnEntryPushed -= RecordPublicStackEntry;
            _stackManager.OnEntryPushed -= CollectStackTargetTriggers;
        }
        _stackManager = stackManager;
        if (_stackManager != null)
        {
            _stackManager.OnDiscardEntry += OnStackEntryDiscarded;
            _stackManager.OnEntryPushed += RecordPublicStackEntry;
            _stackManager.OnEntryPushed += CollectStackTargetTriggers;
        }
    }

    private void CollectStackTargetTriggers(StackEntry entry)
    {
        if (_triggerRegistry == null || _cardManager == null) return;
        var targets = EnumerateStackCardTargets(entry).Select(_cardManager.GetInstance)
            .Where(card => card != null).ToList();
        if (targets.Count == 0) return;
        int caster = entry.IsCard || entry.FromActivation || entry.Kind == ResolveKind.SpellCopyEffect
            ? entry.ControllerId : entry.StackEffect?.ControllerId ?? entry.ControllerId;
        // 正常打出仍由 PlayCard 提供卡牌来源。这里补已入栈能力的目标事件。
        bool isAbility = entry.Kind is ResolveKind.Trigger or ResolveKind.SpellCopyEffect;
        if (isAbility) BeginTriggerBatch();
        try
        {
            _triggerRegistry.CollectShieldTriggers(entry, caster, targets);
            if (!isAbility) return;
            if (entry.StackEffect?.EffectDataRef?.IsStrike == true && entry.StackEffect.Source is { } striker)
            {
                _gameEventBus?.Emit(GameEvent.OnStrikeStacked, new TriggerContext
                {
                    SourceCard = striker,
                    ContextCard = striker,
                    CausePlay = entry,
                    TriggeringPlayerId = caster,
                    TargetAreaId = striker.ZoneDetailId ?? "",
                    SourceAreaAtTrigger = striker.ZoneDetailId ?? "",
                });
            }
            foreach (var victim in targets)
            {
                _gameEventBus?.Emit(GameEvent.OnBecomeTarget, new TriggerContext
                {
                    SourceCard = victim,
                    ContextCard = victim,
                    CausePlay = entry,
                    TriggeringPlayerId = caster,
                    TargetAreaId = victim.ZoneDetailId ?? "",
                    SourceAreaAtTrigger = victim.ZoneDetailId ?? "",
                });
            }
        }
        finally
        {
            if (isAbility) EndTriggerBatch();
        }
    }

    private static IEnumerable<string> EnumerateStackCardTargets(StackEntry entry)
    {
        bool hasDirectTargets = entry.IsCard || entry.FromActivation || entry.Kind == ResolveKind.SpellCopyEffect;
        var trigger = entry.StackEffect;
        // 触发条目的 TargetCardUid 也用于事件上下文，只取玩家实际指定的目标。
        var targetUids = hasDirectTargets ? entry.TargetCardUids : trigger?.SelectedTargetUids;
        string single = hasDirectTargets ? entry.TargetCardUid : (trigger?.IsAreaTarget == false ? trigger.SelectedTargetUid : null);
        var modePicks = entry.ModePicks;
        var uids = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(single)) uids.Add(single);
        if (targetUids != null) uids.UnionWith(targetUids);
        if (modePicks != null)
            foreach (var pick in modePicks)
                foreach (var choice in pick.Choices)
                    if (!choice.IsArea && !choice.IsPlayer && !choice.IsEmpty)
                        uids.Add(choice.Uid);
        if (entry.CoreTargetDeclaration != null)
            foreach (var target in entry.CoreTargetDeclaration.Targets)
                if (target?.IsLocked == true) uids.Add(target.Uid);
        return uids.Where(uid => !string.IsNullOrEmpty(uid));
    }

    internal IEnumerable<StackEntry> GetEntriesTargetingFriendlyCharacter(int playerId)
        => _stackManager?.Entries.Where(entry => EnumerateStackCardTargets(entry)
                .Select(uid => _cardManager?.GetInstance(uid))
                .Any(card => CardManager.IsFaceUpAreaCharacter(card) && card.EffectiveControllerId == playerId))
            ?? Enumerable.Empty<StackEntry>();

    /// <summary>
    /// 堆叠被整体丢弃（游戏结束 / 对局重置）时，把**仍未结算的卡片型条目**里的卡送进墓地。
    ///
    /// 【为什么必须做】2026-10 起三类卡的卡本体在响应窗口期间就在 `CardZone.Stack`
    /// （`PlayCard` → `MoveCardToStackForPlay`）。若只清空条目列表，卡会永远停在 Stack：
    ///  · 界面上条目一删卡面就没了（既不在手牌也不在场上），逻辑层却仍算它"在堆叠"；
    ///  · `ToSnapshot` 仍把它导出为 Stack 区卡，联机投影会重建出"无条目的幽灵卡"；
    ///  · 对局重置复用 Manager 时 `CardManager.Reset` 把 UID 归 1 ⇒ 旧实例与新卡撞号。
    /// 语义：未结算就被丢弃 ＝ 该卡被弃置（与"游戏结束丢弃未结算堆叠"一致）。
    /// </summary>
    private void OnStackEntryDiscarded(StackEntry entry)
    {
        if (entry == null || !entry.IsCard) return;   // 效果型条目没有卡本体
        var card = entry.SourceCard ?? _cardManager?.GetInstance(entry.SourceCardUid);
        if (card == null) return;
        if (card.CurrentZone != CardZone.Stack) return;   // 已被结算/效果移走 → 不重复移动
        // 对局重置期 `CardManager.Reset` 已清实例表：此时不要用旧实例去驱动区域移动
        if (_cardManager != null && _cardManager.GetInstance(card.UID) != card) return;
        GD.Print($"[TurnManager] 堆叠丢弃：{card.PlayerTemplate?.CardName}({card.UID}) 未结算 → 置入墓地");
        _cardManager?.MoveCardToGraveyard(card);
    }

    /// <summary>注入地区管理器（由 GameInitializer 调用），用于赢取地区检查与结算</summary>
    public void SetAreaManager(AreaManager areaManager)
    {
        _areaManager = areaManager;
    }

    /// <summary>注入区域管理器（由 GameInitializer 调用），用于基础行动收口时驱动 ZoneManager 移动</summary>
    public void SetZoneManager(ZoneManager zoneManager)
    {
        _zoneManager = zoneManager;
        // 卡牌移动后先手加成可能变化，由 TurnManager 主动重算并通知 UI，消除 View 反向驱动 Controller
        _zoneManager.OnCardMoved += (_, _, _, _) => RefreshFirstStrikeStats();
        // 胜利判定收口（不经由堆叠，即时结算）：任何卡进入分数区即检测总分是否达阈值。
        // 分数区增减均经 OnPostMove 统一出口，覆盖所有移动路径（打牌/PM命令/结算/地区赢取）。
        _zoneManager.OnPostMove += OnCardMovedForVictoryCheck;
    }

    /// <summary>
    /// 【胜利判定·2026-10-27 再改】分数区变动后检查一次结束条件。
    ///
    /// 历史（勿回退）：
    ///  · 2026-10-19 之前：只在"卡进分数区"时调用，且两个"相等"分支 `return 0` ⇒ 对局结束不了；
    ///  · 2026-10-20：改成"任意移动后都调用"，并补"任一方牌库空即判负"（把牌库耗尽负救活）；
    ///  · **2026-10-27（现行）**：判负时点改回规则原文——"**需要抓牌而无法抓**"才判负，收口在抓牌动作
    ///    （`PlayerManager.NoteDrawFailure` / `ResolveDrawFailures`）。因此这里**不再**把"牌库空"当判负条件；
    ///    `IsDeckEmpty` 只作查询。
    ///    双方达标同分 ⇒ `CheckGameOver` 返回 0（继续游戏），之后任一方**再得分**（分数区再次变动）
    ///    就会重新走到这里并立刻判出胜者——这正是规则 15.6 要求的"继续游戏，直到能确定赢家"。
    /// </summary>
    private void OnCardMovedForVictoryCheck(CardInstance card, CardZone zone, int playerId, string detailId)
    {
        if (card == null) return;
        // 未开局（初始化装载 / 第 0 回合调度）不判胜：此时牌库可能还没装完。
        if (TurnCount < 1) return;
        if (_playerManager == null || _playerManager.IsGameOver) return;

        // 只有"分数区变动"是胜利检查的触发源（15.5：分数区任何变动都触发胜利检查）。
        if (zone != CardZone.ScoreZone) return;
        if (card.AreaTemplate != null)
        {
            int points = card.ScoreGainPrevented ? Math.Min(0, card.Template.Score) : card.Template.Score;
            if (card.Counters.TryGetValue(AreaManager.DestroyMarkName, out int marks) && marks > 0)
                points -= marks;
            var win = _publicHistorySettlement;
            long winAction = 0;
            if (win?.Kind == ResolveKind.AreaWon && win.WonAreaUid == card.UID && win.PublicHistoryStart != null)
            {
                winAction = win.PublicHistoryStart.Seq;
                win.HistoryOutcome = Script.Net.PublicHistoryOutcome.Succeeded;
            }
            AppendPublicHistory(Script.Net.PublicHistoryKind.Score, playerId, card.AreaTemplate.CardName,
                actionSeq: winAction, points: points);
        }
        _playerManager.CheckGameOver();
    }

    // ============================================================
    // 核心方法：Reset / StartGame / NextTurn
    // ============================================================

    /// <summary>
    /// 对局级重置（B2：单场景常驻 + 显式 Reset）。
    /// 由 GameInitializer.ResetMatch 调用：将全部对局状态复位到"未开局"初始值。
    /// 纯复位、不触发任何事件；真正开局由后续 GameInitializer.StartMatch → StartGame 完成。
    /// </summary>
    public void Reset()
    {
        ResetPendingCoreReturns();
        _lastCouncilSealTurn.Clear();
        _pendingDuelCardReturns.Clear();
        TurnCount = 0;
        CurrentPhase = TurnPhase.StartReset;
        _autoAdvanceWaitingForSettlement = false;
        FirstPlayerId = 1;
        PriorityPlayerId = 0;
        ResetPassWindow();
        _combatAreaUids.Clear();
        _combatAreaIndex = 0;
        _projectedCombatAreaNo = 0;     // 【联机投影】未开局无对抗地区
        _extraPowerDoneAreas.Clear();   // 【P3·K18】新回合：追加势力对抗的去重集合复位
        UnlockAtomic();
        _atomicSections = 0;      // 【SYS-01】分段计数随换局归零（否则上一局未收尾的分段会让新局永久持锁）
        _settlementSectionClaims = 0;
        _openModalCount = 0;
        _decisionHoldDepth = 0;   // 【2026-09】决策持锁随换局/复位一并归零（杜绝跨局泄漏）
        // 【2026-10-31】触发阶段串行化闸门随换局复位（否则上一局"在飞/未关批次"会把新局所有触发永久积压）
        _triggerPhaseInFlight = false;
        _triggerBatchDepth = 0;
        _stagedTriggers.Clear();
        _stagedCallbacks.Clear();
        // 【FIX06·2026-11-14】换局卫生：上一局挂起期间暂缓送墓的登记表必须清空，
        // 否则新局第一次 `OnEngineChainSettled` 会把上局的卡拖进墓地（跨局污染）。
        _pendingSorceryCleanup.Clear();
        ResetPublicHistory();
        _publicZoneMoves.Clear();
        _deckShuffleSeq = 0;
        _covertShuffles.Clear();
        _deckRepositions.Clear();
        _resolveDeferred = false;
        _stateTriggerPending = false;   // 【JZ065】换局：上一局的"待评估"不得带到新局
        // 【XQ044·2026-11-16】换局卫生：上一局"结算中"的展示条目一并丢弃，
        // 否则新局第一份快照会把上局那条带出来（新局的堆叠区凭空多一张卡）。
        _stackManager?.MarkResolutionFinished();
        // 【SYS-01·2026-11-25·规则牺牲持锁】作废在飞的规则牺牲会话：换局后迟到回包既不落地到新局，
        // 也不去释放这一段已经被上面的 `_atomicSections = 0` 归零的分段计数。
        _cardManager?.RuleSacrifices.OnMatchReset();
        GD.Print("[TurnManager] Reset: 回合状态已复位到未开局");
    }

    public void StartGame()
    {
        TurnCount = 1;
        // 先手兜底：正常流程里先手已在"第0回合调度完成后"随机产生（或单机 Reset 后默认为 P1），
        // 此处只在"未产生"（如跳过调度直接开局的异常路径）时补一次随机，避免把 0 带进第一回合。
        if (!HasFirstPlayer) FirstPlayerId = RollFirstPlayer();
        ResetPassWindow();
        _combatAreaUids.Clear();
        _combatAreaIndex = 0;
        _extraPowerDoneAreas.Clear();   // 【P3·K18】新回合：追加势力对抗的去重集合复位
        _playerManager?.SetFirstPlayer(FirstPlayerId);
        // 【C-S6】换先手后立刻重算双方持续前提（含 `PrereqKind.FirstPlayerMark`），
        // 避免【先手】机动/屏障等持续授予仍停留在上一回合的先手状态。
        EE?.ReevaluatePrereqs(1);
        EE?.ReevaluatePrereqs(2);
        // MVC：回合级规则（重置基础行动次数/破平特权）归属 Controller（TurnManager），
        // 在广播 OnTurnStarted 前完成，避免 View 收到事件后再反向驱动 Model。
        _playerManager?.ResetActionCharges(1);
        _playerManager?.ResetActionCharges(2);
        GD.Print($"=== 游戏开始，回合 {TurnCount}，先手玩家: {FirstPlayerId} ===");
        OnTurnStarted?.Invoke(TurnCount);
        EnterPhase(TurnPhase.StartReset);
    }

    public void NextTurn()
    {
        TurnCount++;
        FirstPlayerId = FirstPlayerId == 1 ? 2 : 1;
        ResetPassWindow();
        _combatAreaUids.Clear();
        _combatAreaIndex = 0;
        _extraPowerDoneAreas.Clear();   // 【P3·K18】新回合：追加势力对抗的去重集合复位
        _playerManager?.SetFirstPlayer(FirstPlayerId);
        // 【C-S6】换先手后立刻重算双方持续前提（含 `PrereqKind.FirstPlayerMark`），
        // 避免【先手】机动/屏障等持续授予仍停留在上一回合的先手状态。
        EE?.ReevaluatePrereqs(1);
        EE?.ReevaluatePrereqs(2);
        // MVC：回合级规则（重置基础行动次数/破平特权）归属 Controller（TurnManager），
        // 在广播 OnTurnStarted 前完成，避免 View 收到事件后再反向驱动 Model。
        _playerManager?.ResetActionCharges(1);
        _playerManager?.ResetActionCharges(2);
        GD.Print($"=== 开始回合 {TurnCount}，先手玩家: {FirstPlayerId} ===");
        OnTurnStarted?.Invoke(TurnCount);
        EnterPhase(TurnPhase.StartReset);
    }

    // ============================================================
    // 【开局·调度步骤 = 第 0 回合】（联机）
    // ------------------------------------------------------------
    // 定位（用户 2026-10 口径 · 最终版）：调度是**回合流程的一个真实步骤**——
    //   起手手牌已发 → **TurnPhase.Mulligan（第 0 回合，TurnCount=0）** → 双方上报选择 → StartGame(TurnCount=1, Reset)。
    // 【为什么不主动下发决策请求】客户端收到 `room.Phase=InMatch` 后才 `GoToStateDeferred` **延迟一帧**切到战场页，
    // 服务端若在该广播后立刻 `RequestChoice`，请求会落在"客户端尚未订阅决策请求"的空档里而被兜底取消
    // （历史现象：不弹调度框、直接跳到第一回合）。
    // 因此第 0 回合改为**客户端驱动（上行）**：客户端本地弹调度框，玩家点"确认调度"时**主动上报**选择，
    // 上报那一刻客户端必然已就绪 ⇒ 无竞态，也不需要就绪信号 / 重发 / 超时兜底。
    //   注：发起手牌本身不需要此机制——快照可随时补帧（`LastSnapshot`），故第 1 回合的启动时机原样不动。
    // 结算口径：双方都上报后，各自**先从牌库顶补抽等量张**，再把所选牌放回**牌库底**，最后洗牌。
    // 说明：仅联机（InputGateway 注入）启用；单机由 StartMatch 直接 StartGame，不走本步骤。
    // 【先手产生时机（用户 2026-10 口径）】调度期间**不产生先手玩家**：
    //   - 进入第 0 回合即把 `FirstPlayerId` 置 0（`HasFirstPlayer=false`），UI 显示"先手: 未产生"；
    //   - 双方上报齐 → 结算顶抽/置底/洗牌 → **仍在第 0 回合（TurnCount=0）**随机产生先手玩家；
    //   - 之后才离开第 0 回合并 `StartGame()`，先手结果随 `OnAsyncSettlementCompleted` 快照下发。
    // ============================================================

    /// <summary>是否处于第 0 回合（开局调度步骤）：供 UI 显示"调度步骤" / 冻结常规交互。</summary>
    /// <summary>【CQ-F03】判定当前是否处于 <paramref name="playerId"/> 自己的行动步骤。</summary>
    public bool IsPlayerOwnActionStep(int playerId)
    {
        if (playerId is not (1 or 2) || !HasFirstPlayer) return false;
        int second = FirstPlayerId == 1 ? 2 : 1;
        return (CurrentPhase == TurnPhase.ActionFirst && FirstPlayerId == playerId)
            || (CurrentPhase == TurnPhase.ActionSecond && second == playerId);
    }

    public bool IsMulliganPhase => CurrentPhase == TurnPhase.Mulligan;

    /// <summary>调度步骤完成事件（供服务端广播快照、UI 收起提示框）。</summary>
    public event Action OnMulliganCompleted;

    /// <summary>已上报调度选择的玩家（1/2）；双方齐了才统一结算。</summary>
    private readonly System.Collections.Generic.HashSet<int> _mulliganReported
        = new System.Collections.Generic.HashSet<int>();
    /// <summary>各玩家上报的"要换掉"的手牌 UID（已权威复检）。</summary>
    private readonly System.Collections.Generic.Dictionary<int, List<string>> _mulliganPicks
        = new System.Collections.Generic.Dictionary<int, List<string>>();

    /// <summary>
    /// 【先手产生】随机掷出先手玩家（1/2）。随机源沿用注入的 `_rng`（可复现，禁止 new Random()）；
    /// 未注入随机源（部分测试/裸实例）时回退 P1，保持既有确定性。
    /// </summary>
    internal int? OpeningFirstPlayerOverride { get; set; }

    private int RollFirstPlayer() => OpeningFirstPlayerOverride is 1 or 2
        ? OpeningFirstPlayerOverride.Value : _rng != null ? (_rng.Next(2) == 0 ? 1 : 2) : 1;

    /// <summary>把当前先手写入 PlayerManager 的"先手标志"（0 = 未产生，双方均无先手加成）。</summary>
    private void SyncFirstPlayerFlag() => _playerManager?.SetFirstPlayer(FirstPlayerId);

    /// <summary>
    /// 【第 0 回合·调度步骤】联机入口（客户端驱动）：先把阶段置为第 0 回合并下发一份快照，
    /// 之后**只等客户端主动上报**（见 `ReportMulligan`），双方齐了才结算并 `StartGame()` 进入第一回合。
    /// 幂等保护：重复调用（重连 / 多处触发）若已在第 0 回合则直接返回。
    /// </summary>
    public void BeginMulligan()
    {
        if (CurrentPhase == TurnPhase.Mulligan)
        {
            GD.Print("[TurnManager] 第0回合·调度步骤已在进行中，忽略重复调用");
            return;
        }
        if (!HasGateway || _cardManager == null)
        {
            GD.Print("[TurnManager] 调度步骤跳过（无 InputGateway / CardManager）：直接开始第一回合");
            StartGame();
            return;
        }

        // 进入第 0 回合：仅此一步，**不涉及优先权转换**（无人持有行动权）
        TurnCount = 0;
        CurrentPhase = TurnPhase.Mulligan;
        PriorityPlayerId = 0;
        // 【先手未产生】第 0 回合调度期间不分先后手：UI 显示"先手: 未产生"，
        // 先手玩家在双方上报完成后（仍在第 0 回合）随机产生。
        FirstPlayerId = 0;
        SyncFirstPlayerFlag();
        ResetPassWindow();
        _mulliganReported.Clear();
        _mulliganPicks.Clear();
        OnPhaseChanged?.Invoke(CurrentPhase);
        GD.Print("=== [TurnManager] 第0回合·调度步骤开始（未产生先手玩家，等待双方主动上报调度选择）===");
        OnAsyncSettlementCompleted?.Invoke();   // 服务端据此下发一份「第0回合」快照，客户端据此弹调度框
    }

    /// <summary>
    /// 【客户端驱动】接收某玩家的调度上报：`pickedUids` 为**要换掉**的手牌 UID（空 = 不调度）。
    /// 服务端按该玩家**当前真实手牌**权威复检（不在手牌里的 UID 一律丢弃）。
    /// 双方都上报后自动结算 + 进入第一回合；重复上报（重连重发）幂等忽略。
    /// 结算口径：各自**先从牌库顶补抽等量张**，再把所选牌放回**牌库底**，最后洗牌（见 `ApplyMulligan`）。
    /// </summary>
    public void ReportMulligan(int playerId, List<string> pickedUids)
    {
        if (CurrentPhase != TurnPhase.Mulligan || playerId != 1 && playerId != 2) return;
        if (!_mulliganReported.Add(playerId)) return;   // 幂等：已上报过则忽略

        var hand = GetHandOf(playerId);
        var allowed = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
        foreach (var c in hand) if (c != null) allowed.Add(c.UID);

        var picked = new List<string>();
        var seen = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
        if (pickedUids != null)
            foreach (var uid in pickedUids)
            {
                if (string.IsNullOrEmpty(uid) || !allowed.Contains(uid)) continue;   // 权威复检
                if (!seen.Add(uid)) continue;
                picked.Add(uid);
            }

        _mulliganPicks[playerId] = picked;
        GD.Print($"[TurnManager] 玩家{playerId} 调度上报 {picked.Count} 张（手牌共 {hand.Count} 张），"
            + $"已上报 {_mulliganReported.Count}/2");

        if (_mulliganReported.Count < 2) return;   // 等另一位

        // 双方齐 → 统一结算（先取出全部 UID 再动牌库，避免边遍历边改动）
        foreach (var kv in _mulliganPicks)
        {
            ApplyMulligan(kv.Key, kv.Value);
            var history = AppendPublicHistory(Script.Net.PublicHistoryKind.Mulligan, kv.Key);
            if (kv.Key == 1) history.SeatOneResult = $"换牌 {kv.Value.Count} 张";
            else history.SeatTwoResult = $"换牌 {kv.Value.Count} 张";
        }

        // 【先手产生】双方完成调度后、**依然在第 0 回合（TurnCount=0）**随机产生先手玩家。
        // 必须早于 `OnAsyncSettlementCompleted`（服务端据此下发快照），否则客户端首份快照里先手仍是"未产生"。
        FirstPlayerId = RollFirstPlayer();
        SyncFirstPlayerFlag();
        GD.Print($"🎲 [TurnManager] 第0回合：双方调度完成，随机产生先手玩家 → P{FirstPlayerId}");

        CurrentPhase = TurnPhase.StartReset;   // 离开第 0 回合（StartGame 会置 TurnCount=1 并进入重置步骤）
        GD.Print("=== [TurnManager] 调度步骤完成，开始第一回合 ===");
        OnMulliganCompleted?.Invoke();
        OnAsyncSettlementCompleted?.Invoke();
        StartGame();
    }

    /// <summary>
    /// 结算某玩家的调度：**先从牌库顶补抽等量张；再把所选的手牌放回牌库底；最后洗牌**。
    /// 逐张经 `CardManager` 收口，保证手牌列表 / CurrentZone / 区域桶一致。
    ///
    /// 【2026-11-01 用户口径】顺序必须是"先抽牌、再把牌放回卡组"（原实现相反）：
    ///  · 玩家看到的流程＝先补牌、再把换掉的牌收进牌库，而不是牌先离手、手牌空一块再补；
    ///  · 也顺带修掉"秘社『你从牌库底抓牌』时，先把换掉的牌垫底 → 补抽又直接从库底把同一批牌抓回来"
    ///    的隐患（抽取发生在放回之前，抽到的必然是原库内容）；
    ///  · 其余流程一律不变：玩家选牌、放回**牌库底**、最后洗牌都与原口径一致。
    /// </summary>
    private void ApplyMulligan(int playerId, List<string> pickedUids)
    {
        if (pickedUids == null || pickedUids.Count == 0)
        {
            GD.Print($"[TurnManager] 玩家{playerId} 未调度（0 张）");
            return;
        }

        var picked = new List<CardInstance>();
        foreach (var uid in pickedUids)
        {
            var inst = _cardManager.GetInstance(uid);
            if (inst == null) continue;
            if (inst.CurrentZone != CardZone.Hand) continue;   // 必须在手牌
            if (inst.OwnerId != playerId) continue;            // 必须是自己的手牌
            picked.Add(inst);
        }
        if (picked.Count == 0) return;

        // ① **先**从牌库顶补抽等量张（此时所选牌仍在手牌里，绝不可能把自己抽回来）
        for (int i = 0; i < picked.Count; i++)
            DrawCardsForPlayer(playerId, 1);

        // ② **再**把所选牌放回牌库底（逐张经 CardManager 收口）
        foreach (var c in picked)
            _cardManager.MoveCardToDeckBottom(c, playerId);

        // ③ 洗牌
        ShuffleDeckOf(playerId);

        GD.Print($"[TurnManager] 玩家{playerId} 调度结算完成：顶抽 {picked.Count} 张 → 置底 {picked.Count} 张 → 洗牌");
    }

    // ============================================================
    // 玩家操作：Pass / PlayCard
    // ============================================================

    /// <summary>
    /// 玩家让过。
    /// 【显式优先权状态机（用户 2026-09 口径）】
    ///  · 每个步骤存在一位**天生优先玩家** A（＝`GetPriorityPlayer()`：先手；ActionSecond 内为后手）；
    ///  · 步骤开始、行动完成或结算完成后，行动权归 A，并清除上次让过；
    ///  · A 让过 → 行动权**显式**交给另一方 B（不再盲目翻转 1/2）；
    ///  · B 让过 → 双方都已让过 → 直接推进（堆叠非空：结算栈顶；堆叠为空：推进下一步骤）。
    ///  · 第 0 回合（调度步骤）不涉及优先权转换：`PriorityPlayerId` 为 0，双方都无法让过。
    /// </summary>
    public void Pass(int playerId)
    {
        // 规则层原子锁（核心需求 7.3）：原子操作（含触发排序/选目标窗口）期间不给响应权
        if (_atomicLock)
        {
            GD.Print($"⛔ [TurnManager] 原子操作进行中（{_atomicLock}），拒绝玩家{playerId}让过");
            return;
        }

        if (playerId is not (1 or 2) || PriorityPlayerId != playerId)
        {
            GD.Print($"❌ [TurnManager] 当前行动权在玩家{PriorityPlayerId}，玩家{playerId}不能让过");
            return;
        }

        GD.Print($"🟢 [TurnManager] 玩家{playerId} 让过（阶段={CurrentPhase}）");
        if (_passedPlayers.Add(playerId))
        {
            bool responding = _stackManager?.IsEmpty == false;
            AppendPublicHistory(Script.Net.PublicHistoryKind.Pass, playerId,
                actionSeq: responding ? _stackManager.Top?.PublicHistoryStart?.Seq ?? 0 : 0,
                actionText: responding ? "让过响应" : $"让过 · {CurrentPhaseDisplayName}");
        }
        if (_passedPlayers.Count < 2)
        {
            PriorityPlayerId = OtherPlayerId(playerId);
            GD.Print($"⏳ [TurnManager] 行动权转移给玩家{PriorityPlayerId}");
            OnPriorityChanged?.Invoke(PriorityPlayerId);
            return;
        }

        ResetPassWindow();
        if (_stackManager != null && !_stackManager.IsEmpty)
        {
            ResolveStackTop();
            if (!ResumeAutomaticStepAfterStack()) OpenPriorityWindow("完成本次堆叠让过");
            return;
        }

        if (CurrentPhase == TurnPhase.EndRecover && !RecoverCanLeave())
        {
            RunRecoverHandLimitAsync();
            return;
        }
        GD.Print("⏩ [TurnManager] 双方都让过，推进阶段");
        AdvancePhase();
    }

    /// <summary>
    /// 结算堆叠顶部条目：弹出并依据结构化 ResolveKind 执行实际效果。
    /// 预留终止逻辑：若条目被"终止"（如反制），则由 OnResolve 失败分支直接送墓地（当前仅正常路径）。
    /// </summary>
    /// <summary>
    /// 【6-1·2026-11-08】本次 `ResolveEntry` 是否把**收尾权**交给了异步续算（挂起-续算）。
    /// 由 `ResolveEntry` 的挂起分支置位，`ResolveStackTop` 读后立即清零并提前 return。
    /// </summary>
    private bool _resolveDeferred;

    /// <summary>
    /// 【FIX06·2026-11-14】事务卡效果链**挂起期间**暂缓送墓的登记表。
    ///
    /// 旧实现：`ResolveEntry` 的 finally 在 `ResolveSorcery` **同步返回**后立刻送墓 ——
    /// 但引擎可能因"数值/指示物/卡名/分支询问"或"检视确认"而提前返回（`HasPendingSettlement`），
    /// 效果其实还没结算完。此时卡已进墓地 ⇒ 检索类效果会把**本卡自己**列为墓地候选，
    /// 且客户端在窗口期看到错误的堆叠／墓地区位（XQ044 用户反馈）。
    ///
    /// 现口径：挂起 ⇒ 登记在这里并置 `_resolveDeferred`（收尾权交给续算链，与地区归位同款）；
    /// 整条链结束后由 `FlushPendingSorceryCleanup()` **一次性**送墓（仍尊重"效果已把本卡移走"的去向）。
    /// </summary>
    private readonly List<(CardInstance Card, StackEntry CompletedPlay)> _pendingSorceryCleanup = new();

    private void ResolveStackTop()
    {
        if (_stackManager == null || _stackManager.IsEmpty) return;
        BeginAtomicSection();   // 【SYS-01】结算为一个**分段**：若随后触发窗口/嵌套操作打开，分段计数维持锁
        var entry = _stackManager.ResolveTop();
        if (entry == null) { ReleaseAtomicAndFlushTriggers(); return; }
        _publicHistorySettlement = entry;
        entry.HistoryOutcome = Script.Net.PublicHistoryOutcome.Skipped;

        // 优先执行可选钩子（预留接口）
        if (entry.OnResolve != null)
        {
            entry.HistoryOutcome = Script.Net.PublicHistoryOutcome.Succeeded;
            _publicHistoryInline = true;
            try { entry.OnResolve.Invoke(); }
            finally { _publicHistoryInline = false; }
            // 【XQ044】旧钩子路径不经过后面的收尾 ⇒ 这里单独把展示槽位收掉。
            FinishPublicStackEntry();
            ReleaseAtomicAndFlushTriggers();   // 【SYS-01】旧钩子路径同样要结束本段（原先直接 return 会留锁）
            return;
        }

        _resolveDeferred = false;
        // 【SYS-01】**进结算就认领本段的收尾权**：同步续算时 `OnEngineChainSettled` 会在 `ResolveEntry`
        // 内部重入，若等到返回后才认领，那一层会以为"这段不是我的"而漏关（原子锁永久持有）。
        _settlementSectionClaims++;
        _publicHistoryInline = true;
        try { ResolveEntry(entry); }
        finally { _publicHistoryInline = false; }

        // 【6-1·2026-11-08 修复】`ResolveEntry` 把收尾权交给了异步续算（赢取地区等玩家选归位顺序）：
        // 🔴 这里**必须**直接 return。`ResolveAreaWon` 还没跑 ⇒ 该地区的势力标记还没清零，
        //    继续往下 `TryStartAreaWin` 会再入一个**重复的 AreaWon 条目**、并二次广播 `OnAreaWon` 触发；
        //    而本方法已跑到底、没有第二次 `ResolveStackTop` ⇒ 那个重复条目永远躺在堆叠里，
        //    真机表现就是"双方都选完归位顺序后游戏完全不推进（进程存活、倒计时还在走）"。
        //    收尾（TryStartAreaWin / 解原子锁 / 免费打出队列）由回调里的 `OnEngineChainSettled()` 补做。
        if (_resolveDeferred || EE?.HasPendingSettlement == true)
        {
            OnStackEntrySuspended?.Invoke(entry);
            _resolveDeferred = false;
            return;   // 【SYS-01】本段由 `OnEngineChainSettled` 关闭（所有权已在上面认领）
        }

        // 结算后若堆叠清空，立即检查是否有基础地区满足赢取条件（规则：堆叠为空时触发）
        if (_stackManager != null && _stackManager.IsEmpty && _areaManager != null)
            _areaManager.TryStartAreaWin(_stackManager);

        // 同步段结束：若无模态窗口保持打开，则原子操作已完整结束，解除规则层锁
        // （【SYS-01】只结束本层分段；外层操作仍持有时不在此处开窗，末尾的 `FlushStagedTriggersIfIdle` 自带锁门禁）
        if (_settlementSectionClaims > 0)
        {
            _settlementSectionClaims--;
            EndAtomicSection();
        }
        else
        {
            // 同步续算：`OnEngineChainSettled` 已在本方法内重入并关掉本段（也跑过下面这串收尾），
            // 这里只做幂等兜底，绝不重复关段（重复关段会把外层的锁一起掀掉）。
            ExitAtomicWhenIdle();
        }

        // 【状态触发·2026-11-10】本轮结算已完全落地（堆叠空 + 锁已解）⇒ 重算"条件达成即触发"。
        // 放在 `ProcessQueuedFreePlays` **之前**：免费打出会让堆叠重新非空，
        // 若先处理它，本轮就再也走不到重算（条件成立却要等到下一次任意结算才触发）。
        TryEvaluateStateTriggers();

        // 【JC119】效果请求的**免费打出**（"视作快速、不需付费"）在**本次结算完全结束、原子锁解除之后**
        // 才走**正常打出流程**（入堆叠/优先级窗口照常）——避免在结算期内嵌套打出。
        ProcessQueuedFreePlays();

        // 【批4·2026-11-12】结算期缓冲下来的触发：本条目已完全落地 ⇒ 现在才开排序窗
        // （放在免费打出队列之后：那一步会重新让堆叠非空，先开窗只会多一个"排完队又被打断"的模态）。
        FlushStagedTriggersIfIdle();

        // 【S07】**同步**结算路径的会话收尾。原先只有 `OnEngineChainSettled`（挂起-续算路径）末尾
        // 标 `Completed`，于是纯同步结算（没有挂起/没有延后工作）的会话永远停在 `Active` ——
        // 状态机少了一个终态出口，`Aborted`/`Completed` 的区分随之失效（换局前若没有 Completed，
        // 就无法从状态判断"上一局是跑完了还是被打断"）。判据同挂起路径：还有挂起就**不**标完成。
        EE?.MarkSettlementCompletedIfIdle();

        // 【XQ044·2026-11-16】同步段已完全落地 ⇒ 结束"结算中"展示。
        // 必须在**本方法最末**：挂起分支上面已提前 return（那种收尾在 `OnEngineChainSettled` 里做），
        // 这里收掉的只是"这一条确实结算完了"，于是客户端下一份快照里它才淡出（卡此时已进墓地）。
        FinishPublicStackEntry();
    }

    /// <summary>
    /// 【JC119】免费打出队列：效果（守秘人的死亡触发"展示其上封印的牌并打出其中一张"）在结算期只能**登记**；
    /// 由 `ResolveStackTop` 在**原子锁解除后**逐条走 `PlayCard(freePlay:true, asIfQuick:true)`（＝正常打出流程）。
    /// 每次只处理一条（打出后入堆叠，其结算结束时再继续）。
    /// </summary>
    private sealed record FreePlayRequest(int PlayerId, string CardUid, int LockedVersionId,
        bool FromReturnedSeal, bool DeclareBonus);
    private readonly List<FreePlayRequest> _queuedFreePlays = new();
    // 选择模式或目标时仅为本次回手的指定牌授权，不改变异主牌在手牌中的归属。
    private FreePlayRequest _activeSealPlay;
    private bool IsSealPlay(int playerId, string uid)
        => _activeSealPlay != null && _activeSealPlay.PlayerId == playerId && _activeSealPlay.CardUid == uid;

    private int PlayTargetSeat(CardInstance card)
        => card?.CurrentZone == CardZone.Hand && _activeSealPlay?.CardUid == card.UID
            ? _activeSealPlay.PlayerId : card?.ControllerId ?? -1;

    /// <summary>【JC119】该卡是否已登记"免费打出"（防重复登记）。</summary>
    public bool HasQueuedFreePlay(string cardUid)
    {
        foreach (var play in _queuedFreePlays)
            if (string.Equals(play.CardUid, cardUid, System.StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>【JC119】登记一次"免费打出"（由效果在结算期调用；实际打出在原子锁解除后）。</summary>
    public void EnqueueFreePlay(int playerId, string cardUid, int lockedVersionId = -1,
        bool fromReturnedSeal = false, bool declareBonus = false)
    {
        if (playerId <= 0 || string.IsNullOrEmpty(cardUid)) return;
        _queuedFreePlays.Add(new FreePlayRequest(playerId, cardUid, lockedVersionId, fromReturnedSeal, declareBonus));
        GD.Print($"[TurnManager] 🆓 登记免费打出：玩家{playerId} 的 {cardUid}（原子锁解除后按正常打出流程执行）");
    }

    /// <summary>处理免费打出队列（每次处理队首一条；打出与否都会出队，避免死循环）。
    /// 由 `ResolveStackTop` 在原子锁解除后调用；**亦为测试/调试的驱动入口**（队列本身只在结算期登记，无法从外部触发）。</summary>
    public void ProcessQueuedFreePlays()
    {
        _activeSealPlay = null;
        while (_queuedFreePlays.Count > 0)
        {
            var request = _queuedFreePlays[0];
            var (pid, uid, lockedVersion, fromSeal, _) = request;
            _queuedFreePlays.RemoveAt(0);
            var inst = _cardManager?.GetInstance(uid);
            if (inst == null) { GD.Print($"[TurnManager] ⚠ 免费打出跳过：找不到卡 {uid}"); continue; }
            // 【2026-10-29·JC119 用户口径】锁定的是"封印卡**回到手牌后**的版本号"：
            // 执行免费打出时若该卡版本号已变（被弃/被移动/翻面…）⇒ 该效果丢失，不打出。
            if (lockedVersion >= 0 && inst.VersionId != lockedVersion)
            {
                GD.Print($"[TurnManager] ⚑ [D16] 免费打出丢失：{inst.PlayerTemplate?.CardName} 版本号变化" +
                         $"（回手 {lockedVersion} → 现 {inst.VersionId}）→ 不打出，留在当前区域");
                continue;
            }
            if (inst.CurrentZone != CardZone.Hand)
            {
                GD.Print($"[TurnManager] ⚠ 免费打出跳过：{inst.PlayerTemplate?.CardName} 已不在手牌（{inst.CurrentZone}）");
                continue;
            }
            // 【JC119·目标选择窗】"效果免费打出"**不是玩家拖拽发起的**，没有"拖到目标上"的交互 ⇒
            // 凡"打出前需要玩家做选择"的卡都由本方法经网关把选择回环给该玩家（与正常打出同一条链路）。
            // 【B-JC119-2·2026-10-30 用户实测】此前判据是 `GetRequiresTarget()`，它**答不了"要选地区还是选卡"**：
            //  · 行动型事务卡（"行动：选择目标地区…"，`Target.MassMode=AllInArea` + `NeedsSelection=false`）
            //    ⇒ `GetRequiresTarget()=false` ⇒ 直接裸打出，**永远不问地区**（实测："打出卡后没有给卡选择目标"）；
            //  · 角色卡（落点＝地区）同样为 false ⇒ 打出后 `ZoneDetailId=""`（卡不落在任何地区）。
            // 现改由 `FreePlayNeedsPreChoice` 按**卡的类型**判：模式/多目标 → 服务端流程；角色/行动卡 → 选地区；
            // 附属/事务 → 选卡（候选来自 `TargetRules` 或效果声明）。
            _activeSealPlay = fromSeal ? request : null;
            if (fromSeal && GetPlayPlayerTargetCandidates(pid, inst, out var effectId) is { } players
                && MultiTargetSlots.FindModeEffect(inst.PlayerTemplate, EffectTiming.OnSorceryCast) == null)
            {
                _ = FinishFreePlayFlowAsync(PlaySealWithPlayerTargetAsync(pid, inst, players, effectId), inst.PlayerTemplate.CardName);
                return;
            }
            if (FreePlayNeedsPreChoice(inst))
            {
                BeginFreePlayTargetChoice(pid, uid, inst);
                return;   // 选择是异步的（等待玩家点选/取消）；取消或选定后在回调里继续处理队列
            }
            // 【2026-10-31 修复·JC119】无需预选的免费打出同样要"入堆叠后立即下发快照"（同 `finish` 分支）。
            if (PlayCard(pid, uid, null, null, null, -1, null, null, freePlay: true, asIfQuick: true))
                NotifyResolutionSettled();
            _activeSealPlay = null;
            return;   // 单条打出即可（打出后入堆叠，其结算结束时再进入本方法继续处理）
        }
    }

    private async System.Threading.Tasks.Task<bool> PlaySealWithPlayerTargetAsync(
        int playerId, CardInstance card, List<int> players, string effectId)
    {
        if (players.Count == 0) return false;
        int target = players.Count == 1 ? players[0] : await HoldAtomicDuringDecisionAsync(
            () => PickPlayPlayerTargetAsync(playerId, card, players, effectId));
        return players.Contains(target) && PlayCard(playerId, card.UID, freePlay: true, asIfQuick: true, targetPlayerId: target);
    }

    /// <summary>
    /// 【B-JC119-2】"效果免费打出的这张牌"是否需要**打出前的玩家选择**（以及需要哪一种）。
    /// 判据按**卡的类型**，而不是 `GetRequiresTarget()`（那个只看"有没有声明需要选目标"，答不了"选地区还是选卡"）：
    ///  · **声明了"选择一项"模式**（事务卡 `Modes` / 附属 `PlayChoice`）→ 需要（走 `PlayModeCardAsync`）；
    ///  · **声明了多目标槽位**（`TargetSlots`）→ 需要（走 `PlayMultiTargetCardAsync`）；
    ///  · **需要玩家选的额外费用**（守秘人豁免，其他免费打出按各自规则）→ 需要（取完目标后走 `PlayWithExtraCostAsync`）；
    ///  · **角色卡**（含"角色＋附属"双类别）→ 需要：落点＝**目标地区**（不选就没地区，卡会落在 `ZoneDetailId=""`）；
    ///  · **卡本身声明"打出需选目标"**（`GetRequiresTarget()`）→ 需要：即使当前**一个合法候选都没有**也要走选择窗
    ///    （由它 fail-closed 告警 + 留在手牌，不能退化成裸打出）；
    ///  · **有合法卡目标**（附属按 `TargetRules`、事务按效果声明）→ 需要：选卡；
    ///  · **允许地区目标**（"行动：选择目标地区…"这类事务卡）→ 需要：选地区；
    ///  · 其余（无目标：抓牌/弃牌类）→ 不需要，直接按正常打出流程打出。
    /// </summary>
    private bool FreePlayNeedsPreChoice(CardInstance inst)
    {
        var tmpl = inst?.PlayerTemplate;
        if (tmpl == null) return false;
        if (MultiTargetSlots.FindModeEffect(tmpl, EffectTiming.OnSorceryCast) != null) return true;   // 事务卡"选择一项"
        if (MultiTargetSlots.PlayChoiceEffect(tmpl) != null) return true;                             // JC082 附属"选择一项"
        if (MultiTargetSlots.FindMultiTargetEffect(tmpl, EffectTiming.OnSorceryCast) != null) return true;
        if (_activeSealPlay == null && NeedsExtraCostPlayChoice(tmpl, inst)) return true;
        if ((tmpl.CategoryFlag & CardCategory.Character) != 0) return true;                            // 角色卡：落点地区
        // 【B-JC119-2】卡本身声明了"打出需选目标"（附属按 `TargetRules`、事务按效果声明）⇒ 必须走选择窗：
        // 即使**当前一个合法候选都没有**，也要交给 `BeginFreePlayTargetChoice` 走 fail-closed（告警 + 留在手牌），
        // 不能因为"没有候选"就退化成裸打出（附属缺目标会被误挂到空落点，P4KeeperTests 有回归锚点）。
        if (tmpl.GetRequiresTarget()) return true;
        if (GetLegalPlayTargetUids(inst).Count > 0) return true;                                       // 卡目标
        if (tmpl.GetAllowedTargets().Contains(TargetKind.Area)) return true;                            // 地区目标
        return false;
    }

    /// <summary>
    /// 【JC119·K28·目标选择窗】【B-JC119-2】为"效果免费打出、需要玩家做选择"的牌收集选择，再按正常打出流程打出。
    ///
    /// **分流（按卡的类型，2026-10-30 用户口径："行动卡选地区、附属卡按卡文选目标、事务卡按效果要求选目标"）**：
    ///  · **"选择一项"模式卡** → `PlayModeCardAsync(freePlay:true)`（服务端：选模式 → 该模式目标 → 入堆叠）；
    ///  · **多目标卡**（`TargetSlots`）→ `PlayMultiTargetCardAsync(freePlay:true)`（逐槽/一个窗多选 → 入堆叠）；
    ///  · **单目标卡** → 本方法取一个目标：
    ///     · 角色卡 ⇒ **选地区**（落点＝目标地区；不选会落在 `ZoneDetailId=""`）；
    ///     · `TargetRules` **只允许地区**（"行动：选择目标地区…"）⇒ **选地区**（`Target.MassMode` 是结算作用集合，
    ///       不是打出目标——场上恰好有角色被群攻筛中，也不能把打出目标改成"选那个角色"）；
    ///     · 否则有卡目标存在（附属按 `TargetRules`、事务按效果声明）⇒ 选卡（场上高亮 + 点击）；
    ///     · 否则若允许地区目标 ⇒ **选地区**；
    ///   取到目标后若该卡还有"需要玩家选的额外费用"（JC049 牺牲 / JC081 展示）→ `PlayWithExtraCostAsync`，
    ///   否则直接 `PlayCard(freePlay:true, asIfQuick:true)`。
    ///
    /// 决策通道：网关在场 → `Kind.SelectTarget`（客户端"场上高亮 + 点击"；地区候选同样走该窗口）；
    /// 无网关（headless 测试/纯规则内核）→ 确定性兜底取首个候选；**无任何候选** → 留在手牌并告警（fail-closed）。
    /// </summary>
    private void BeginFreePlayTargetChoice(int playerId, string cardUid, CardInstance inst)
    {
        var tmpl = inst.PlayerTemplate;
        string cardName = tmpl?.CardName ?? cardUid;

        // ① 模式卡 / 多目标卡：与正常打出**完全同一条服务端驱动链路**（此前裸 `PlayCard` 会被"缺少模式/逐槽选择"拒绝）
        if (MultiTargetSlots.FindModeEffect(tmpl, EffectTiming.OnSorceryCast) != null
            || MultiTargetSlots.PlayChoiceEffect(tmpl) != null)
        {
            GD.Print($"[TurnManager] 🆓 免费打出（模式卡）：{cardName} → 服务端驱动『选择一项 → 该模式目标 → 入堆叠』");
            _ = FinishFreePlayFlowAsync(PlayModeCardAsync(playerId, cardUid, freePlay: true), cardName);
            return;
        }
        if (MultiTargetSlots.FindMultiTargetEffect(tmpl, EffectTiming.OnSorceryCast) != null)
        {
            GD.Print($"[TurnManager] 🆓 免费打出（多目标卡）：{cardName} → 服务端驱动『逐槽取目标 → 入堆叠』");
            _ = FinishFreePlayFlowAsync(PlayMultiTargetCardAsync(playerId, cardUid, freePlay: true), cardName);
            return;
        }

        // ② 单目标：卡的类型决定"选地区"还是"选卡"
        var cardCands = GetLegalPlayTargetUids(inst);
        var allowedKinds = tmpl?.GetAllowedTargets();
        bool areaAllowed = allowedKinds != null && allowedKinds.Contains(TargetKind.Area);
        // 【B-JC119-2】`TargetRules` 只表示"**打出**目标"（`Target.MassMode` 那套是结算时的作用集合，不是打出目标）：
        // 声明"只允许地区"的卡（JC050/JC132…"行动：选择目标地区…"）即使场上恰好有角色能被群攻筛中，
        // 打出目标**仍然是地区** ⇒ `declaresOnlyArea` 无条件走地区候选，绝不退化成"选一个角色"。
        bool declaresOnlyArea = areaAllowed && allowedKinds != null && allowedKinds.Count == 1;
        bool isCharacter = tmpl != null && (tmpl.CategoryFlag & CardCategory.Character) != 0;
        // 角色卡：落点必须是一个**地区**；声明只允许地区的卡：也选地区；其余卡：有卡目标就先选卡，没有卡目标才退回地区
        bool needArea = isCharacter || declaresOnlyArea || (cardCands.Count == 0 && areaAllowed);
        var cands = needArea ? GetOrderedAreaUidsForPlay(tmpl) : cardCands;

        if (cands.Count == 0)
        {
            string what = needArea ? "目标地区" : "目标";
            GD.PrintErr($"[TurnManager] ⚠ 免费打出跳过：{cardName} 需要选{what}但**无任何合法候选** → 留在手牌");
            ProcessQueuedFreePlays();   // 继续处理队列里的下一条
            return;
        }

        bool needsExtraChoice = _activeSealPlay == null && NeedsExtraCostPlayChoice(tmpl, inst);

        // 成功打出后不再继续处理队列：新条目已入堆叠，其结算结束时（ResolveStackTop 末尾）会再次进入本方法。
        System.Action<string> finish = pickedUid =>
        {
            if (string.IsNullOrEmpty(pickedUid))
            {
                GD.Print($"[TurnManager] 免费打出：玩家{playerId} 未选择目标（取消）→ {cardName} 留在手牌");
                ProcessQueuedFreePlays();   // 继续处理队列里的下一条
                return;
            }
            string targetUid = needArea ? pickedUid : null;
            string targetCardUid = needArea ? null : pickedUid;
            if (needsExtraChoice)
            {
                // 【K10】该卡还有"需要玩家选的额外费用"（JC049 牺牲角色 / JC081 展示手牌）⇒ 由服务端回环收取，
                // 收完再 `PlayCard`（freePlay 一并透传：费用仍为 0，只有选择流程是必须的）。
                GD.Print($"[TurnManager] 🆓 免费打出：{cardName} 还有需要玩家选择的额外费用 → 交由服务端收取");
                _ = FinishFreePlayWithExtraCostAsync(playerId, cardUid, cardName, targetUid, targetCardUid);
                return;
            }
            bool played = PlayCard(playerId, cardUid, targetUid, targetCardUid, null, -1, null, null,
                freePlay: true, asIfQuick: true);
            if (!played)
            {
                GD.PrintErr($"[TurnManager] ⚠ 免费打出失败（目标已失效或被门禁拒绝）：{cardName} → 留在手牌");
                ProcessQueuedFreePlays();   // 没打成 → 继续处理队列里的下一条
                return;
            }
            // 【2026-10-31 修复·JC119 用户实测】"免费打出的牌进入堆叠，但界面没刷新"：
            // 本回调跑在**决策回包的异步续算**里（`RequestFreePlayTargetAsync` → `finish`），
            // 而服务端只在"意图流程结束 / 引擎链收尾"时下发快照（`OnAsyncSettlementCompleted`）——
            // 这条路径两者都不经过 ⇒ 卡已入堆叠，客户端却仍显示它在手牌、堆叠区空着。
            // 口径与其它异步落地完全一致：**状态变了就通知下发一份快照**（多推一份无害，客户端会合并）。
            NotifyResolutionSettled();
        };

        if (EE?.HasGateway == true)
        {
            // 【P2·联机断链修复·JC119】联机：把"免费打出的目标"**回环给该玩家**（`SelectTarget`，
            // 卡目标/地区目标同一请求类型——地区 uid 也可以作为候选下发；客户端走既有选目标窗口）。
            // 回包**权威复检**必须命中服务端下发的候选；取消/超时 → 不打（留在手牌）。
            string prompt = $"请为「{cardName}」选择{(needArea ? "目标地区" : "目标")}（由效果免费打出）";
            GD.Print($"[TurnManager] 🆓 免费打出需选目标（联机）：{cardName}（候选 {cands.Count} 个，isArea={needArea}）→ 经网关请求");
            _ = RequestFreePlayTargetAsync(playerId, cardName, needArea, cands, prompt, cardUid, finish);
            return;
        }

        // 无 UI（headless 测试 / 纯规则内核）：确定性兜底取第一个候选（与触发路径同一兜底口径）
        GD.Print($"[TurnManager] 🆓 免费打出需选目标：{cardName} → 无 UI，确定性兜底取首个候选 {cands[0]}");
        finish(cands[0]);
    }

    /// <summary>【B-JC119-2】免费打出 + "需要玩家选择的额外费用"：等服务端收取完毕，失败则继续处理队列。</summary>
    private async System.Threading.Tasks.Task FinishFreePlayWithExtraCostAsync(int playerId, string cardUid,
        string cardName, string targetUid, string targetCardUid)
        => await FinishFreePlayFlowAsync(
            PlayWithExtraCostAsync(playerId, cardUid, targetUid, targetCardUid, freePlay: true), cardName);

    /// <summary>【B-JC119-2】免费打出的异步流程收尾：没打成（取消/被拒）就继续处理队列里的下一条。</summary>
    private async System.Threading.Tasks.Task FinishFreePlayFlowAsync(System.Threading.Tasks.Task<bool> flow,
        string cardName)
    {
        bool ok = false;
        try { ok = await flow; }
        catch (System.Exception ex)
        {
            GD.PrintErr($"[TurnManager] ⚠ 免费打出流程异常：{cardName}：{ex.GetType().Name}: {ex.Message}");
        }
        if (!ok)
        {
            GD.Print($"[TurnManager] 免费打出未完成：{cardName} → 留在手牌，继续处理队列");
            ProcessQueuedFreePlays();
        }
    }

    /// <summary>
    /// 【2026-11-10·E3】**这张牌打出时是否需要玩家本人选"目标玩家"**，以及候选是谁。
    ///
    /// 为什么必须先问出来：玩家不是场上节点，拖拽/点选表达不了；`PlayCard` 只收卡目标与地区目标，
    /// 于是旧实现在 5.y2 里**按确定性顺序取 `pool[0]`**（2 人局＝对手）。卡文写"目标玩家"而没写
    /// "目标对手"时这就是**替玩家做了决定**（XQ002 轮回秘仪：想洗自己墓地却永远洗对手的）。
    ///
    /// 返回 null ＝ 本卡不需要此窗（非事务卡 / 多目标槽 / 无玩家目标）；候选为空同理（没有合法目标，
    /// 交给 `PlayCard` 的 fail-closed 拒绝并留手）。
    /// </summary>
    public System.Collections.Generic.List<int> GetPlayPlayerTargetCandidates(int playerId, CardInstance inst,
        out string effectId)
    {
        effectId = null;
        var tmpl = inst?.PlayerTemplate;
        if (tmpl?.EffectDataList == null) return null;
        foreach (var eff in tmpl.EffectDataList)
        {
            if (eff == null || eff.Timing != EffectTiming.OnSorceryCast) continue;
            if (MultiTargetSlots.IsMultiTarget(eff)) continue;              // 多目标槽由 `PlayMultiTargetCardAsync` 问
            if (!Script.Manager.PlayerTargetPool.IsPlayerSpec(eff.Target)) continue;
            effectId = eff.EffectId;
            return Script.Manager.PlayerTargetPool.Collect(eff.Target, playerId, _playerManager);
        }
        return null;
    }

    /// <summary>
    /// 【2026-11-10·E3】事务卡"打出前先选目标玩家"（联机/有网关）：
    /// 经网关下发 `ChoiceRequest.Kind.SelectPlayer`（客户端 `ChoicePromptPanel.BuildPlayerTarget` 已有该窗），
    /// 回包**权威复检**（必须命中候选）→ 带 `targetPlayerId` 走正常 `PlayCard`（费用/时机/其它目标全部照旧校验）。
    /// 取消/超时 → **不打出、留在手牌**（fail-closed，不扣费）。
    /// 返回 true ＝ 已接管（无论最终是否打出）。
    /// </summary>
    public async System.Threading.Tasks.Task<bool> PlayWithPlayerTargetAsync(int playerId, string cardUid)
    {
        var inst = _cardManager?.GetInstance(cardUid);
        var cands = GetPlayPlayerTargetCandidates(playerId, inst, out string effectId);
        if (cands == null || cands.Count == 0) return false;   // 不需要/无候选：交给同步路径（无候选会在 PlayCard 里 fail-closed）
        if (!HasGateway) return false;                          // 无 UI：保持既有确定性兜底

        int selected = await PickPlayPlayerTargetAsync(playerId, inst, cands, effectId);
        if (selected < 0) return true;
        bool ok = PlayCard(playerId, cardUid, null, null, null, -1, null, null,
            freePlay: false, asIfQuick: false, playFaceDown: false, targetPlayerId: selected);
        if (ok) NotifyResolutionSettled();   // 本回调在异步续算里，服务端不会另推快照
        else GD.PrintErr($"[K24·打出] {inst.PlayerTemplate?.CardName ?? cardUid}：选定 P{selected} 后打出被拒");
        return true;
    }

    private async System.Threading.Tasks.Task<int> PickPlayPlayerTargetAsync(int playerId, CardInstance inst,
        List<int> candidates, string effectId)
    {
        var req = new Script.Net.ChoiceRequest
        {
            PlayerId = playerId,
            RequestKind = Script.Net.ChoiceRequest.Kind.SelectPlayer,
            SourceUid = inst.UID,
            Prompt = $"请为「{inst.PlayerTemplate?.CardName ?? inst.UID}」选择目标玩家",
            ForceChoice = false,
            OptionPlayerIds = new List<int>(candidates),
        };
        foreach (int pid in candidates)
            req.OptionLabels.Add(Script.Manager.PlayerTargetPool.Describe(_playerManager, pid));

        var res = await AskAsync(playerId, req, effectId);
        return res != null && !res.Cancelled && candidates.Contains(res.SelectedPlayerId) ? res.SelectedPlayerId : -1;
    }

    private async System.Threading.Tasks.Task SelectAnnouncedHandPlacementAsync(int playerId, CardInstance source,
        string effectId, List<CardInstance> candidates, Func<LockedCardRef, bool> play)
    {
        int generation = EE.SettlementGeneration;
        var sourceIdentity = LockedCardRef.Lock(source, LockPurpose.Source, "宣告时选择手牌");
        var request = new Script.Net.ChoiceRequest
        {
            PlayerId = playerId,
            RequestKind = Script.Net.ChoiceRequest.Kind.SelectHandCard,
            SourceUid = source.UID,
            Prompt = "选择一张手牌，在结算时展示并置于目标地区",
            ForceChoice = false,
        };
        var locks = new Dictionary<string, LockedCardRef>();
        foreach (var candidate in candidates)
        {
            request.OptionUids.Add(candidate.UID);
            request.OptionLabels.Add(candidate.EffectiveCardName);
            var reference = ZoneManager.ProjectCard(candidate, CardZone.Hand, playerId);
            if (reference != null) request.OptionCardRefs.Add(reference);
            locks.Add(candidate.UID, LockedCardRef.Lock(candidate, LockPurpose.Target, "宣告时选择手牌"));
        }

        Script.Net.ChoiceResult reply;
        BeginAtomicSection();
        try { reply = await AskAsync(playerId, request, effectId); }
        catch (OperationCanceledException) { reply = null; }
        finally
        {
            if (EE.SettlementGeneration == generation) EndAtomicSection();
        }
        if (EE.SettlementGeneration != generation) return;

        // 同一回包同步调用打出入口。成功时由打出的原子段结束后派发缓冲触发。
        if (reply == null || reply.Cancelled || string.IsNullOrEmpty(reply.SelectedUid)
            || !locks.TryGetValue(reply.SelectedUid, out var choice)
            || sourceIdentity.Check(_cardManager.GetInstance(source.UID)) != LockCheck.Match || !play(choice))
            FlushStagedTriggersIfIdle();
        NotifyResolutionSettled();
    }

    private bool IsCurrentHandPlacementChoice(int playerId, LockedCardRef choice)
    {
        var card = _cardManager?.GetInstance(choice.Uid);
        return choice.Check(card) == LockCheck.Match && card.CurrentZone == CardZone.Hand && GetHandOf(playerId).Contains(card);
    }

    /// <summary>
    /// 【P2·联机】激活的"选择类"入参**由服务端驱动收集**（与单机 View 侧那几套窗 **1:1**）：
    /// 顺序与单机 `Arena.BeginActivate` 完全一致 —— **目标地区 → 牺牲代价 → 标志代价 → 目标玩家**，
    /// 每步候选都由**服务端**用与权威侧同源的规则函数算出（`EffectEngine.GetLegalAreaTargets` /
    /// `GetSacrificeCandidates` / `GetCounterCostCandidates` / `PlayerTargetPool.Collect`），随
    /// `ChoiceRequest` 下发；回包一律**权威复检**（必须命中候选），取消/超时/非法 → **整次激活不发动**
    /// （不付任何代价）。收集完毕后在**释放原子锁之后**调 `EE.ActivateAbility`（其自身会 EnterAtomic）。
    /// </summary>
    public async System.Threading.Tasks.Task<bool> ActivateAbilityWithChoicesAsync(int playerId, string sourceUid,
        string effectId, string targetUid, int targetPlayerId)
    {
        if (!HasGateway || EE == null || _cardManager == null) return false;
        var source = _cardManager.GetInstance(sourceUid);
        var ability = FindActivationAbilityFor(source, effectId);
        if (source == null || ability == null) return false;
        if (!ActivateEligibility.CanStartPlayerActivation(this, ability, playerId, out _)) return false;
        if (EE.IsHostLocked(source)) return false;
        if (ability.Scope == ZoneScope.AssetZone
            && !ActivateEligibility.CanActivateEffect(source, ability, this, PlayerManagerRef, _cardManager, playerId)) return false;
        if (ability.TargetPendingEntryAimingAtFriendlyCharacter
            && !ActivateEligibility.CanActivateEffect(source, ability, this, PlayerManagerRef, _cardManager, playerId)) return false;
        int sourceVersionAtSelection = source.VersionId;
        var target = string.IsNullOrEmpty(targetUid) ? null : _cardManager.GetInstance(targetUid);
        // 【2026-11-27 用户口径·JC036】目标版本号在**取目标这一刻**钉下来（与打出路径同一条规则）：
        // 后面还有"牺牲代价"等支付步骤，代价可以合法地把目标带走（牺牲宿主 ⇒ 结附其上的附属离场，D49），
        // 若等到入堆叠才登记，记下的是"已经变过"的版本 ⇒ 结算比对必然相等 ⇒ 丢失目标判不出来。
        int targetVersionAtSelection = target?.VersionId ?? -1;

        string sacrificeUid = null;
        Dictionary<string, int> sacrificeVersions = null;
        // 【NP48】"牺牲 **N** 个角色"（一次性选满 N 张；与单选窗分开：单选窗点一张即回包，凑不出 N 个）
        System.Collections.Generic.List<string> sacrificeUids = null;
        string targetAreaId = null;
        string counterCostUid = null;
        System.Collections.Generic.Dictionary<string, int> allocation = null;
        System.Collections.Generic.List<string> cardCostUids = null;   // 【2026-11-01】牌作代价的选定候选
        string tapCostUid = null;
        int tapCostVersion = -1;
        System.Collections.Generic.List<string> slotCardUids = null;  // 【批次五】多目标槽的逐槽选定结果（与 TargetSlots 同序）
        int modeIndex = -1;                                          // 【2026-11-16·XQ022】「选择一项」所选模式
        List<EffectMode> orderedModes = null;
        bool optionalTargetSkipped = false;                           // 【XQ029】可选目标被明确跳过（合法空选择）
        int? variableMana = null;
        int stackCountBefore = _stackManager?.Entries?.Count ?? -1;   // 用于判定"本次激活是否真的入堆叠"
        bool selectionsCompleted = false;   // 【S03】选择类入参是否全部收齐（false ⇒ 早退，需补终态通知）
        bool? payWithRenown = null;
        StackEntry chosenStackEntry = null;
        CoreAbilityTargetDeclaration coreTargets = null;

        BeginAtomicSection();
        try
        {
            if (ability.TargetPendingEntryAimingAtFriendlyCharacter)
            {
                var options = GetEntriesTargetingFriendlyCharacter(playerId).Reverse().ToArray();
                if (options.Length == 0) return false;
                var request = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    SourceUid = source.UID,
                    RequestKind = Script.Net.ChoiceRequest.Kind.ForceChoice,
                    Prompt = "选择一个以本方角色为目标的堆叠条目",
                };
                for (int i = 0; i < options.Length; i++)
                {
                    var entry = options[i];
                    request.OptionUids.Add($"stack-{i}");
                    string name = entry.PlayFaceDown && entry.ControllerId != playerId ? "秘密计划" : entry.EffectText;
                    request.OptionLabels.Add($"{i + 1}. {(entry.IsCard ? "卡牌" : "能力")} · {name}");
                }
                var answer = await AskAsync(playerId, request, ability.EffectId);
                int selected = request.OptionUids.IndexOf(answer?.SelectedUid);
                if (answer?.Cancelled != false || selected < 0 || !_stackManager.Entries.Contains(options[selected]))
                    return false;
                chosenStackEntry = options[selected];
            }
            if (ability.VariableManaCost)
            {
                int maximum = (PlayerManagerRef?.GetAvailableMana(playerId) ?? 0) - ability.Cost;
                if (maximum < 0) return false;
                int version = source.VersionId;
                var selected = await AskAsync(playerId, new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId, SourceUid = source.UID, RequestKind = Script.Net.ChoiceRequest.Kind.NumberInput,
                    ActivationCost = Script.Net.ActivationCostSlot.VariableMana,
                    Prompt = "选择要支付的费用 X", NumberMin = 0, NumberMax = maximum, NumberDefault = 0,
                }, ability.EffectId);
                if (source.VersionId != version || selected == null || selected.Cancelled || selected.SelectedAmounts.Count != 1)
                    return false;
                int amount = selected.SelectedAmounts[0];
                if (amount < 0 || amount > maximum) return false;
                variableMana = amount;
            }

            // ---------- ⓪ 模式分支（卡文"横置**或**重置"这类，`EffectData.Modes`）----------
            // 【2026-11-16·XQ022 用户反馈】"激活效果的时候给发动效果的人弹出选择是横置还是重置"。
            // 在此之前激活路径**从不询问模式** ⇒ 入堆叠 `ModeIndex=-1` ⇒ 结算 `ActionsFor(-1)` 落到
            // 空的 `Actions` ⇒ "发动成功但卡的状态没有任何变化"（用户反馈的第 3、4 条同一根因）。
            // 位置：与打出路径同口径——**付费/代价之前**选定，入堆叠后不可更改。
            if (ability.ActivationModePickLimit > 0)
            {
                orderedModes = await SelectUntargetedActivationModesAsync(playerId, source, ability);
                if (orderedModes == null) return false;
            }
            else if (ability.HasModes)
            {
                var modeReq = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectEffectMode,
                    SourceUid = source.UID,
                    Prompt = $"{source.PlayerTemplate?.CardName ?? source.CouncilTemplate?.CardName ?? "效果"}：选择一项",
                    ForceChoice = true,
                    Amount = ability.Modes.Count,
                };
                for (int i = 0; i < ability.Modes.Count; i++)
                    modeReq.OptionLabels.Add(ability.ModeAt(i)?.Label ?? $"选项{i + 1}");
                var modeRes = await AskAsync(playerId, modeReq, ability.EffectId);
                if (modeRes == null || modeRes.Cancelled
                    || modeRes.SelectedIndices == null || modeRes.SelectedIndices.Count == 0
                    || ability.ModeAt(modeRes.SelectedIndices[0]) == null)
                {
                    GD.Print($"[K16·激活·联机] {ability.EffectId} 未选定/非法模式 → 不发动（fail-closed）");
                    return false;
                }
                modeIndex = modeRes.SelectedIndices[0];
                GD.Print($"[K16·激活·联机] 玩家{playerId} 选定模式 {modeIndex + 1}/{ability.Modes.Count}：" +
                         $"{ability.ModeAt(modeIndex)?.Label}");
            }

            // ---------- ① 目标地区（单机 `Arena.BeginActivateAreaSelection`）----------
            if (ability.NeedsAreaTarget)
            {
                var areas = EE.GetLegalAreaTargets(source, ability, target);
                if (areas.Count == 0)
                {
                    GD.PrintErr($"[K15·联机] {ability.EffectId} 无合法目标地区 → 不发动");
                    return false;
                }
                var req = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectTarget,
                    SourceUid = source.UID,
                    Prompt = $"请为「{source.PlayerTemplate?.CardName ?? "激活效果"}」选择目标地区",
                    ForceChoice = ability.Scope != ZoneScope.AssetZone,
                    OptionUids = areas,
                };
                var res = await AskAsync(playerId, req, ability.EffectId);
                if (res == null || res.Cancelled || string.IsNullOrEmpty(res.SelectedUid) || !areas.Contains(res.SelectedUid))
                {
                    GD.Print($"[K15·联机] {ability.EffectId} 未选定/非法目标地区 → 不发动（fail-closed）");
                    return false;
                }
                targetAreaId = res.SelectedUid;
            }

            if (ability.RenownAltCost > 0)
            {
                bool canRenown = EE.HasRenown(playerId, ability.RenownCost + ability.RenownAltCost);
                bool canMana = PlayerManagerRef.GetAvailableMana(playerId) >= ability.Cost;
                if (!canRenown && !canMana) return false;
                payWithRenown = canRenown;
                if (canRenown && canMana)
                {
                    var payment = new Script.Net.ChoiceRequest
                    {
                        PlayerId = playerId, SourceUid = source.UID,
                        RequestKind = Script.Net.ChoiceRequest.Kind.ForceChoice,
                        Prompt = "请选择本次行动的支付方式",
                        OptionUids = { "pay-renown", "pay-mana", "cancel" },
                        OptionLabels = { $"支付{ability.RenownAltCost}名誉点", $"支付{ability.Cost}费用", "取消发动" },
                    };
                    var choice = await AskAsync(playerId, payment, ability.EffectId);
                    if (choice?.Cancelled != false || choice.SelectedUid is not ("pay-renown" or "pay-mana")) return false;
                    payWithRenown = choice.SelectedUid == "pay-renown";
                }
                if (source.VersionId != sourceVersionAtSelection || source.ControllerId != playerId) return false;
            }

            // ---------- ①-b 卡目标（服务端接管，顺序在"目标地区"之后）----------
            // 【2026-11-01·批次五】卡文的"选择目标地区，令你墓地中的目标…角色牌正面进场"是**先地区后卡**；
            // 旧实现由客户端在本地先选卡（`BeginActivationTargetSelection`），顺序相反，而且呈现不分
            // cat-1/cat-2（墓地候选被塞进"点场上高亮的卡"的提示窗）。现在统一由服务端逐项问：
            // 客户端收 `SelectTarget` 后按 `CardPickChannel.Decide` 分流——全 cat-1 走场上高亮点选，
            // 含 cat-2（墓地/资产/结附于卡的附属）走卡面网格选择窗。
            var selectedTarget = ability.TargetFor(modeIndex);
            var cardTarget = selectedTarget?.StructuredFilter == true ? selectedTarget : ability.Target;
            if (target == null && cardTarget?.NeedsSelection == true
                && !PlayerTargetPool.IsPlayerSpec(cardTarget) && cardTarget.Kind != TargetKind.Area)
            {
                var cands = GetTargetUidsForSpec(cardTarget, source, source.ZoneDetailId, sorceryCaster: -1);
                if (cardTarget.SpecAlt?.Kind == TargetKind.Area && _areaManager != null)
                    cands.AddRange(_areaManager.GetOrderedAreaUids());
                // 【XQ029·2026-11-19 用户口径】卡文「然后**你可以**…」＝目标**可选**：
                //  · 没有候选 ⇒ **不是**"无合法目标、不可发动"，而是"这一可选段什么都不做" ⇒ 照常发动；
                //  · 有候选 ⇒ 问一次，但允许取消/不选；玩家明确跳过时记 `optionalTargetSkipped`
                //    （结算端据此只跳过无目标的后段，前面的自身动作照常兑现）。
                // 必选目标（`Optional == false`）逐字保持旧口径：无候选/取消 ⇒ 不发动（fail-closed）。
                if (cands.Count == 0)
                {
                    if (cardTarget.Optional)
                    {
                        optionalTargetSkipped = true;
                        GD.Print($"[K15·联机] {ability.EffectId} 可选目标无候选 → 按『没有选择目标』继续发动（自身动作照常结算）");
                    }
                    else
                    {
                        GD.PrintErr($"[K15·联机] {ability.EffectId} 无合法卡目标 → 不发动");
                        return false;
                    }
                }
                else
                {
                    var reqT = new Script.Net.ChoiceRequest
                    {
                        PlayerId = playerId,
                        RequestKind = Script.Net.ChoiceRequest.Kind.SelectTarget,
                        SourceUid = source.UID,
                        Prompt = $"请为「{source.PlayerTemplate?.CardName ?? source.CouncilTemplate?.CardName ?? "激活效果"}」选择目标"
                                 + (cardTarget.Optional ? "（可取消：不选则只结算无需目标的部分）" : ""),
                        // 这是付费前的发动选择。必选目标取消时退出发动，可选目标取消时跳过该段。
                        ForceChoice = false,
                        OptionUids = cands,
                    };
                    var resT = await AskAsync(playerId, reqT, ability.EffectId);
                    bool picked = resT != null && !resT.Cancelled && !string.IsNullOrEmpty(resT.SelectedUid)
                                  && cands.Contains(resT.SelectedUid);
                    if (!picked)
                    {
                        if (cardTarget.Optional)
                        {
                            optionalTargetSkipped = true;
                            GD.Print($"[K15·联机] {ability.EffectId} 玩家跳过可选卡目标 → 按『没有选择目标』继续发动");
                        }
                        else
                        {
                            GD.Print($"[K15·联机] {ability.EffectId} 未选定/非法卡目标 → 不发动（fail-closed）");
                            return false;
                        }
                    }
                    else
                    {
                        target = cardTarget.SpecAlt?.Kind == TargetKind.Area
                            ? _areaManager?.GetAreaInstance(resT.SelectedUid) ?? _cardManager.GetInstance(resT.SelectedUid)
                            : _cardManager.GetInstance(resT.SelectedUid);
                        if (target == null) return false;
                        GD.Print($"[K15·联机] {ability.EffectId} 卡目标＝{target.UID}（候选 {cands.Count} 张）");
                    }
                }
            }

            // ---------- ①-c 多目标槽（`TargetSlots`）：逐槽由服务端询问，**入堆叠前全部锁定** ----------
            // 【2026-11-01·批次五 用户口径·哨兵②】"效果**进入堆叠的时候**就需要取目标暗藏者"。
            // 两个槽都是争夺区角色/暗藏者（cat-1）⇒ 客户端 `Decide` 会给"场上高亮 + 点选"，
            // 不是卡面选择窗；每槽一次请求（先问哪个由卡文顺序决定）。
            // 槽①的卡同时作为动作里的 `"目标"`；其余槽（如"目的地参照的锁定者"）供目的地写法使用。
            System.Collections.Generic.List<string> slotPicksBuffer = null;
            if (Script.Manager.MultiTargetSlots.IsMultiTarget(ability))
            {
                slotPicksBuffer = new System.Collections.Generic.List<string>();
                for (int si = 0; si < ability.TargetSlots.Count; si++)
                {
                    var slot = ability.TargetSlots[si];
                    if (slot?.Spec == null) { slotPicksBuffer.Add(""); continue; }
                    if (Script.Manager.MultiTargetSlots.IsAreaSlot(slot)
                        || Script.Manager.MultiTargetSlots.IsPlayerSlot(slot))
                    {
                        slotPicksBuffer.Add("");    // 地区/玩家槽由各自分支处理，这里只记占位保序
                        continue;
                    }
                    var candsSlot = ActivationSlotCandidates(ability, si, source, playerId);
                    // 入口有一组解，不代表任一个前缀都有解。哨兵的第一槽不能占用后槽唯一锁定者。
                    var remaining = RequiredActivationSlots(ability, source, playerId, si + 1);
                    candsSlot.RemoveAll(u => slotPicksBuffer.Contains(u) ||
                        !CanAssignActivationSlots(remaining, slotPicksBuffer, u));
                    if (candsSlot.Count == 0)
                    {
                        if (slot.Optional || slot.Spec.MayOmitTargetWhenEmpty) { slotPicksBuffer.Add(""); continue; }
                        GD.PrintErr($"[K15·联机] {ability.EffectId} 槽{si}（{slot.Label}）无合法目标 → 不发动");
                        return false;
                    }
                    string slotLabel = string.IsNullOrEmpty(slot.Label) ? "目标" : slot.Label;
                    var reqSlot = new Script.Net.ChoiceRequest
                    {
                        PlayerId = playerId,
                        RequestKind = slot.SealedOnSource ? Script.Net.ChoiceRequest.Kind.SelectZoneCard
                            : Script.Net.ChoiceRequest.Kind.SelectTarget,
                        SourceUid = source.UID,
                        Prompt = $"请选择{slotLabel}",
                        ForceChoice = !slot.Optional,
                        OptionUids = candsSlot,
                        SlotHint = slot.Hint,
                        SlotOptional = slot.Optional,
                    };
                    if (slot.SealedOnSource)
                    {
                        foreach (var uid in candsSlot)
                        {
                            var candidate = _cardManager.GetInstance(uid);
                            var projection = ZoneManager.ProjectCard(candidate, CardZone.SealedZone, playerId);
                            if (projection != null) reqSlot.OptionCardRefs.Add(projection);
                        }
                    }
                    var resSlot = await AskAsync(playerId, reqSlot, ability.EffectId);
                    if (resSlot == null || resSlot.Cancelled || string.IsNullOrEmpty(resSlot.SelectedUid)
                        || !candsSlot.Contains(resSlot.SelectedUid))
                    {
                        if (slot.Optional) { slotPicksBuffer.Add(""); continue; }
                        GD.Print($"[K15·联机] {ability.EffectId} 槽{si}未选定/非法 → 不发动（fail-closed）");
                        return false;
                    }
                    slotPicksBuffer.Add(resSlot.SelectedUid);
                    var picked = _cardManager.GetInstance(resSlot.SelectedUid);
                    if (si == 0) target = picked;                 // 槽①＝动作的"目标"（被移动者）
                    GD.Print($"[K15·联机] {ability.EffectId} 槽{si}（{slotLabel}）＝{resSlot.SelectedUid}");
                }
                // 【2026-11-01·哨兵② 用户口径】不再把"目的地参照槽"的所在地区**静态解算**成 `targetAreaId`：
                // 目的地由 `Move{"目标","目标2所在地区"}` 在**结算时**读槽②卡（`ReferenceOnly` 槽）**当前**地区动态解析，
                // 槽②卡版本号变动 ⇒ 结算前 `PruneLostMultiTargets` 剔除 ⇒ 目的地为空 ⇒ 移动不发生（效果丢失）。
                // （旧实现"入堆叠即解算地区"＝以地区为目标，暗藏者翻面后地区快照仍是旧的、不会丢失 —— 与用户口径相反。）
                if (target == null && slotPicksBuffer.Count > 0 && !string.IsNullOrEmpty(slotPicksBuffer[0]))
                    target = _cardManager.GetInstance(slotPicksBuffer[0]);
                GD.Print($"[K15·联机] {ability.EffectId} 多槽选定：{string.Join(" | ", slotPicksBuffer)}，" +
                         $"目标地区＝{targetAreaId ?? "无"}");
                slotCardUids = slotPicksBuffer;   // 交给入堆叠（`StackEntry.TargetCardUids`，与槽序对齐）
            }

            // ---------- ② 牺牲代价（从合法候选选择一张牌）----------
            if (ability.SacrificeCost != null)
            {
                var cands = EE.GetSacrificeCandidates(source, ability.SacrificeCost)
                            ?? new System.Collections.Generic.List<CardInstance>();
                if (cands.Count == 0)
                {
                    GD.PrintErr($"[K22·联机] {ability.EffectId} 牺牲代价无候选 → 不发动");
                    return false;
                }
                var req = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectActivationCost,
                    SourceUid = source.UID,
                    ActivationCost = Script.Net.ActivationCostSlot.Sacrifice,
                    Prompt = ability.SacrificeCost.RequireAsset ? "选择要牺牲的资产" : "选择要牺牲的角色",
                    ForceChoice = true,
                    Amount = 1,   // 语义：从候选里选 1 张（**单张模式**；逐卡分配模式以 `OptionMaxAmounts` 非空区分）
                    PickIsSacrifice = true,   // 统一按候选所在区分流，资产区走 CAT2。
                };
                sacrificeVersions = new Dictionary<string, int>();
                foreach (var c in cands)
                {
                    if (c == null) continue;
                    sacrificeVersions[c.UID] = c.VersionId;
                    req.OptionUids.Add(c.UID);
                    req.OptionLabels.Add($"牺牲 {c.PlayerTemplate?.CardName ?? c.UID}");
                    if (ability.SacrificeCost.RequireAsset)
                        req.OptionCardRefs.Add(ZoneManager.ProjectCard(c, CardZone.AssetZone, playerId));
                }
                var res = await AskAsync(playerId, req, ability.EffectId);
                if (res == null || res.Cancelled || string.IsNullOrEmpty(res.SelectedUid)
                    || !req.OptionUids.Contains(res.SelectedUid))
                {
                    GD.Print($"[K22·联机] {ability.EffectId} 未选定/非法牺牲候选 → 不发动（fail-closed）");
                    return false;
                }
                sacrificeUid = res.SelectedUid;
            }

            // ---------- ②b【NP48】牺牲 **N** 个角色（多选，恰好 N 张）----------
            // 为什么不把 ② 改成"看 Count"：单牺牲窗点一张即回包（`SelectedUid`），多选要"攒够 N 张才确认"
            // （`SelectedUids`），两种回包形状不同；挤进同一分支就得让客户端靠某个字段猜模式
            // —— `OptionMaxAmounts` 那次"分配模式被判成单选"的坑就是这么来的。
            if (ability.SacrificeManyCost != null)
            {
                int need = ability.SacrificeManyCost.Count > 1 ? ability.SacrificeManyCost.Count : 1;
                var manyCands = EE.GetSacrificeCandidates(source, ability.SacrificeManyCost.Detail ?? new SacrificeCostSpec())
                                ?? new System.Collections.Generic.List<CardInstance>();
                if (manyCands.Count < need)
                {
                    GD.PrintErr($"[NP48·联机] {ability.EffectId} 牺牲代价候选不足（需 {need}，仅 {manyCands.Count}）→ 不发动");
                    return false;
                }
                var manyReq = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectActivationCost,
                    SourceUid = source.UID,
                    Prompt = $"选择要牺牲的 {need} 个角色",
                    ActivationCost = Script.Net.ActivationCostSlot.SacrificeMany,
                    ForceChoice = true,
                    ActivationSacrificeCount = need,
                    // `Amount > 1` ＝多选模式的唯一信号（客户端 `OpenOnlineActivationCostWindow`：
                    // 单选＝`Amount <= 1` 且 `OptionMaxAmounts` 为空；逐卡分配＝`OptionMaxAmounts` 非空）。
                    Amount = need,
                };
                sacrificeVersions ??= new Dictionary<string, int>();
                foreach (var c in manyCands)
                {
                    if (c == null) continue;
                    sacrificeVersions.TryAdd(c.UID, c.VersionId);
                    manyReq.OptionUids.Add(c.UID);
                    manyReq.OptionLabels.Add($"牺牲 {c.PlayerTemplate?.CardName ?? c.UID}");
                }
                var manyRes = await AskAsync(playerId, manyReq, ability.EffectId);
                var pickedMany = new System.Collections.Generic.List<string>();
                if (manyRes != null && !manyRes.Cancelled)
                {
                    if (manyRes.SelectedUids != null) pickedMany.AddRange(manyRes.SelectedUids);
                    // 兼容只回单张的旧端/测试桩（N==1 时形状与单选一致）
                    if (pickedMany.Count == 0 && !string.IsNullOrEmpty(manyRes.SelectedUid))
                        pickedMany.Add(manyRes.SelectedUid);
                }
                if (pickedMany.Count != need)
                {
                    GD.Print($"[NP48·联机] {ability.EffectId} 未选够 {need} 个牺牲（回包 {pickedMany.Count} 个）→ 不发动（fail-closed）");
                    return false;
                }
                var seenMany = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
                foreach (var uid in pickedMany)
                {
                    if (string.IsNullOrEmpty(uid) || !manyReq.OptionUids.Contains(uid))
                    {
                        GD.PrintErr($"[NP48·联机] {ability.EffectId} 回包牺牲候选 {uid} 不在合法候选内 → 不发动");
                        return false;
                    }
                    if (!seenMany.Add(uid))
                    {
                        GD.PrintErr($"[NP48·联机] {ability.EffectId} 回包牺牲候选 {uid} 重复 → 不发动");
                        return false;
                    }
                }
                sacrificeUids = new System.Collections.Generic.List<string>(seenMany);
            }

            // ---------- ③ 标志代价（单机 `BeginActivateWithCounterCostChoice` / `...Allocation`）----------
            if (ability.CounterCost != null)
            {
                var cands = EE.GetCounterCostCandidates(source, ability.CounterCost)
                            ?? new System.Collections.Generic.List<CardInstance>();
                if (cands.Count == 0)
                {
                    GD.PrintErr($"[K5·联机] {ability.EffectId} 标志代价无候选 → 不发动");
                    return false;
                }
                bool byChoice = ability.CounterCost.RequiresAllocation;
                int exact = ability.CounterCost.SplitAmountAcrossCards ? ability.CounterCost.Amount : 0;
                var versions = exact > 0 ? cands.ToDictionary(card => card.UID, card => card.VersionId) : null;
                var req = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectActivationCost,
                    SourceUid = source.UID,
                    Prompt = exact > 0 ? $"从本方卡牌上移除恰好 {exact} 个标志"
                        : byChoice ? "选择要移除标志的卡（每张可多次点击累加，至少 1 个）" : "选择要移除标志的卡",
                    ForceChoice = true,
                    ActivationCost = Script.Net.ActivationCostSlot.Markers,
                    IsTimeMarkerCost = ability.CounterCost.Markers.Contains(GameMarkers.Time),
                    Amount = exact > 0 ? exact : byChoice ? 1 : ability.CounterCost.Amount,
                    NumberMax = exact,
                };
                foreach (var c in cands)
                {
                    if (c == null) continue;
                    int have = EE.GetMarkerCountOnCard(c, ability.CounterCost);
                    req.OptionUids.Add(c.UID);
                    // 【2026-09 修复·JC044 联机】`OptionMaxAmounts` 是客户端区分**两种窗口模式**的**唯一信号**
                    // （`ArenaOl.OpenOnlineActivationCostWindow`：`allocationMode = OptionMaxAmounts.Count > 0`）。
                    // 原先**两种模式都填** ⇒ 固定数量代价（JC044「移除 1 个时间标志」）在客户端被误判成"逐卡分配"：
                    // 窗口样式与单机不一致，且回包发的是 `SelectedUids/SelectedAmounts`（分配式），
                    // 而服务端固定模式只读 `SelectedUid` ⇒ 收不到选择 → **无法发动**（用户实测）。
                    // 故**只在"X 由玩家选择"的逐卡分配模式下**下发每张卡的现有标志数上限。
                    if (byChoice) req.OptionMaxAmounts.Add(have);
                    req.OptionLabels.Add(exact > 0 ? c.EffectiveCardName : byChoice
                        ? $"{c.PlayerTemplate?.CardName ?? c.UID}：移除 1 个（共 {have}）"
                        : $"从 {c.PlayerTemplate?.CardName ?? c.UID} 上移除 {ability.CounterCost.Amount} 个标志");
                }
                var res = await AskAsync(playerId, req, ability.EffectId);
                if (res == null || res.Cancelled)
                {
                    GD.Print($"[K5·联机] {ability.EffectId} 未选定标志代价 → 不发动");
                    return false;
                }
                if (byChoice)
                {
                    var alloc = new System.Collections.Generic.Dictionary<string, int>();
                    int total = 0;
                    if (res.SelectedUids != null && res.SelectedAmounts != null)
                    {
                        for (int i = 0; i < res.SelectedUids.Count && i < res.SelectedAmounts.Count; i++)
                        {
                            string uid = res.SelectedUids[i];
                            int amt = res.SelectedAmounts[i];
                            if (string.IsNullOrEmpty(uid) || amt <= 0) continue;
                            if (!req.OptionUids.Contains(uid)) { GD.PrintErr($"[K5·联机] 回包卡 {uid} 不在候选内，忽略该项"); continue; }
                            var card = _cardManager.GetInstance(uid);
                            if (versions != null && (card == null || card.VersionId != versions[uid])) return false;
                            int have = card == null ? 0 : EE.GetMarkerCountOnCard(card, ability.CounterCost);
                            if (exact > 0 && amt > have) return false;
                            amt = System.Math.Min(amt, have);            // 权威钳制：不得超过该卡现有标志数
                            if (amt <= 0) continue;
                            alloc[uid] = amt;
                            total += amt;
                        }
                    }
                    if (total <= 0)
                    {
                        GD.Print($"[K5·联机] {ability.EffectId} 分配为空（至少需 1 个标志）→ 不发动");
                        return false;
                    }
                    if (exact > 0 && total != exact) return false;
                    allocation = alloc;
                }
                else
                {
                    if (string.IsNullOrEmpty(res.SelectedUid) || !req.OptionUids.Contains(res.SelectedUid))
                    {
                        GD.Print($"[K5·联机] {ability.EffectId} 未选定/非法标志候选 → 不发动（fail-closed）");
                        return false;
                    }
                    counterCostUid = res.SelectedUid;
                }
            }

            // ---------- ④ 目标玩家（单机 `Arena.BeginActivateWithPlayerTarget`）----------
            if (Script.Manager.PlayerTargetPool.IsPlayerSpec(ability.Target))
            {
                var cands = Script.Manager.PlayerTargetPool.Collect(ability.Target, source.ControllerId, PlayerManagerRef);
                if (cands.Count == 0)
                {
                    GD.PrintErr($"[K24·联机] {ability.EffectId} 玩家目标无候选 → 不发动");
                    return false;
                }
                var req = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectPlayer,
                    SourceUid = source.UID,
                    Prompt = $"请为 {ability.EffectId} 选择目标玩家",
                    ForceChoice = true,
                    OptionPlayerIds = new System.Collections.Generic.List<int>(cands),
                };
                foreach (int pid in cands)
                    req.OptionLabels.Add(Script.Manager.PlayerTargetPool.Describe(PlayerManagerRef, pid));
                var res = await AskAsync(playerId, req, ability.EffectId);
                if (res == null || res.Cancelled || !cands.Contains(res.SelectedPlayerId))
                {
                    GD.Print($"[K24·联机] {ability.EffectId} 未选定/非法目标玩家 → 不发动（fail-closed）");
                    return false;
                }
                targetPlayerId = res.SelectedPlayerId;
            }

            if (!string.IsNullOrEmpty(ability.TapCharacterCostFilter))
            {
                int payer = ActivateEligibility.IsBothSidesActivatable(ability) ? playerId : source.ControllerId;
                var candidates = EE.GetTapCharacterCostCandidates(source, ability, payer);
                if (candidates.Count == 0) return false;
                var request = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectTarget,
                    SourceUid = source.UID,
                    Prompt = "选择一个本方角色横置作为发动代价",
                    ActivationCost = Script.Net.ActivationCostSlot.TapCharacter,
                    ForceChoice = true,
                };
                var versions = new System.Collections.Generic.Dictionary<string, int>();
                foreach (var card in candidates)
                {
                    versions[card.UID] = card.VersionId;
                    request.OptionUids.Add(card.UID);
                    request.OptionLabels.Add(card.PlayerTemplate?.CardName ?? card.UID);
                    request.OptionCardRefs.Add(global::ZoneManager.ProjectCard(card, card.CurrentZone, playerId));
                }
                var result = await AskAsync(playerId, request, ability.EffectId);
                if (result == null || result.Cancelled) return false;
                tapCostUid = result.SelectedUid;
                if (string.IsNullOrEmpty(tapCostUid) || !versions.TryGetValue(tapCostUid, out tapCostVersion)) return false;
            }

            // ---------- ⑤ 牌作代价（`CardCostSpec`：爱弗罗德① 「横置三个本方奴仆」／貘组②③／颂亡者②）----------
            // 【2026-11-01 修复·用户实测】"横置自己己方角色的时候都没有让玩家选择横置哪些角色，是自动选择的"。
            // 根因：本方法（唯一的联机/单机"选择类入参"接管口）根本没有处理 `CardCost`，
            // `TryBeginActivationChoiceOnline` 也不把它算作"需要选择"，于是直接走同步激活、
            // `cardCostUids = null` ⇒ `PayCardCost` 走"确定性兜底取前 N 张"。
            //
            // 交互口径（用户："选择多目标上参考狭路相逢"）：
            //  · 代价来自**场上争夺区**（爱弗罗德①②）⇒ 与 JC021 狭路相逢同款：**一个窗 + 场上高亮 + 左键选/右键取消 + 确认**；
            //  · 代价来自**非场上区域**（封印区/墓地：貘组②③、颂亡者②）⇒ 这些牌没有场上节点，
            //    用 `SelectZoneCard`（真卡面 + 区域标签的卡面窗）**逐张**询问（N 张就弹 N 次），
            //    这与用户对貘组③"需要多次弹出多次选择窗"的期望一致。
            // 两种模式都在**入堆叠之前**完成选择并支付（`PayCardCost` 在 `ActivateAbility` 内、入栈前执行），
            // 满足用户"横置是费用的一部分，选完的卡加入堆叠时立刻就要横置"。
            if (ability.CardCost != null)
            {
                if (target != null && ability.Target?.NeedsSelection == true
                    && !ActivateEligibility.IsLegalActivateTarget(source, ability, target, _cardManager))
                    return false;
                int need = ability.CardCost.Count > 0 ? ability.CardCost.Count : 1;
                // 【2026-11-01·颂亡者②】`ExcludeTargetCard` 时把卡目标 `target` 排除出代价候选
                //（"要进场的死域角色"不能被同时选作封印代价 ⇒ 至少墓地 8 张＝7 封印 + 1 目标）。
                int costPlayer = ActivateEligibility.IsBothSidesActivatable(ability) ? playerId : source.ControllerId;
                var cands = EE.GetCardCostCandidates(source, ability.CardCost,
                        ability.CardCost.ExcludeTargetCard ? target : null, costPlayer)
                    ?? new System.Collections.Generic.List<CardInstance>();
                cands.RemoveAll(c => c == null);
                if (cands.Count < need)
                {
                    GD.PrintErr($"[CardCost·联机] {ability.EffectId} 牌作代价候选不足（需 {need}，仅 {cands.Count}" +
                                (ability.CardCost.ExcludeTargetCard ? "，已排除目标卡" : "") + "）→ 不发动");
                    return false;
                }
                var cardCostVersions = cands.ToDictionary(c => c.UID, c => c.VersionId);
                bool fromArea = ability.CardCost.FromZone?.Trim() is "场上争夺区" or "本方正面角色";
                var chosen = new System.Collections.Generic.List<string>();
                if (fromArea)
                {
                    // —— 一个窗整选（狭路相逢同款）——
                    var reqMul = new Script.Net.ChoiceRequest
                    {
                        PlayerId = playerId,
                        RequestKind = Script.Net.ChoiceRequest.Kind.FieldMultiPick,
                        SourceUid = source.UID,
                        Prompt = $"选择 {need} 张牌作为发动代价",
                        ForceChoice = true,
                        ActivationCost = Script.Net.ActivationCostSlot.Cards,
                        MultiCardLabel = $"代价候选（需恰好 {need} 张）",
                        MultiMaxCards = need,
                        MultiMinCards = need,
                        MultiAreaRequired = false,
                    };
                    foreach (var c in cands)
                    {
                        if (c == null) continue;
                        reqMul.OptionUids.Add(c.UID);
                        reqMul.OptionLabels.Add(c.PlayerTemplate?.CardName ?? c.CouncilTemplate?.CardName ?? c.UID);
                        reqMul.OptionCardRefs.Add(global::ZoneManager.ProjectCard(c, c.CurrentZone, c.OwnerId));
                    }
                    var resMul = await AskAsync(playerId, reqMul, ability.EffectId);
                    if (resMul == null || resMul.Cancelled || resMul.SelectedUids == null
                        || resMul.SelectedUids.Count != need)
                    {
                        GD.Print($"[CardCost·联机] {ability.EffectId} 未选够 {need} 张代价 → 不发动（fail-closed）");
                        return false;
                    }
                    foreach (var uid in resMul.SelectedUids)
                    {
                        if (string.IsNullOrEmpty(uid) || !reqMul.OptionUids.Contains(uid) || chosen.Contains(uid))
                        {
                            GD.PrintErr($"[CardCost·联机] {ability.EffectId} 回包代价卡 {uid} 非法/重复 → 不发动");
                            return false;
                        }
                        chosen.Add(uid);
                    }
                }
                else
                {
                    // —— 一个窗整选 N 张（2026-11-01 用户口径）——
                    // 旧实现是"逐张询问"（N 张弹 N 次），用户实测："弹出了两次窗口，有点复杂" ⇒
                    // 改为**一个窗内选满 N 张才能确认**（`SelectCount` 参数，缺省 1 适配所有旧窗）。
                    var req = new Script.Net.ChoiceRequest
                    {
                        PlayerId = playerId,
                        RequestKind = Script.Net.ChoiceRequest.Kind.SelectZoneCard,
                        SourceUid = source.UID,
                        Prompt = $"选择 {need} 张牌作为发动代价（{ability.CardCost.FromZone}，需选满 {need} 张）",
                        ForceChoice = true,
                        ActivationCost = Script.Net.ActivationCostSlot.Cards,
                        SelectCount = need,
                    };
                    foreach (var c in cands)
                    {
                        req.OptionUids.Add(c.UID);
                        req.OptionLabels.Add(c.PlayerTemplate?.CardName ?? c.CouncilTemplate?.CardName ?? c.UID);
                        req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(c, c.CurrentZone, c.OwnerId));
                    }
                    var res = await AskAsync(playerId, req, ability.EffectId);
                    var pickedUids = new System.Collections.Generic.List<string>();
                    if (res != null && !res.Cancelled)
                    {
                        if (res.SelectedUids != null) pickedUids.AddRange(res.SelectedUids);
                        // 兼容：旧客户端/测试桩在多选窗里只回 SelectedUid（单张时合法）
                        if (pickedUids.Count == 0 && !string.IsNullOrEmpty(res.SelectedUid))
                            pickedUids.Add(res.SelectedUid);
                    }
                    if (pickedUids.Count != need)
                    {
                        GD.Print($"[CardCost·联机] {ability.EffectId} 未选够 {need} 张代价（回包 {pickedUids.Count} 张）→ 不发动（fail-closed）");
                        return false;
                    }
                    foreach (var uid in pickedUids)
                    {
                        if (string.IsNullOrEmpty(uid) || !req.OptionUids.Contains(uid) || chosen.Contains(uid))
                        {
                            GD.PrintErr($"[CardCost·联机] {ability.EffectId} 回包代价卡 {uid} 非法/重复 → 不发动");
                            return false;
                        }
                        chosen.Add(uid);
                    }
                }
                if (source.VersionId != sourceVersionAtSelection || chosen.Any(uid =>
                        !cardCostVersions.TryGetValue(uid, out int version)
                        || _cardManager.GetInstance(uid)?.VersionId != version))
                {
                    GD.Print($"[CardCost·联机] {ability.EffectId} 的来源或选定代价牌已换版 → 不发动");
                    return false;
                }
                cardCostUids = chosen;
            }
            if (NeedsBq045CoreTargets(playerId, ability.ActionsFor(modeIndex)))
            {
                if (!EE.HasRenown(playerId, ability.RenownCost)) return false;
                coreTargets = await CollectCoreTargetsAtDeclarationAsync(playerId, source, ability.ActionsFor(modeIndex));
                if (coreTargets == null || source.VersionId != sourceVersionAtSelection) return false;
            }
            // 选牺牲后还可能选择标志或其他费用。所有窗口结束再核对来源和实际选中的祭品，
            // 不能用离场后回到原区的同 UID 新版本支付，也不能因未选候选变化而取消发动。
            if (sacrificeVersions != null)
            {
                bool Stale(string uid) => !sacrificeVersions.TryGetValue(uid, out int version) ||
                    _cardManager.GetInstance(uid)?.VersionId != version;
                if (source.VersionId != sourceVersionAtSelection ||
                    sacrificeUid != null && Stale(sacrificeUid) || sacrificeUids?.Any(Stale) == true)
                    return false;
            }
            // 【S03·2026-12-03】走到这里＝所有选择类入参都收齐（即将交给引擎）。
            // 任何**早退**（取消 / 回包非法 / 目标失效 …）都不会执行到本行 ⇒ `finally` 据它补终态通知。
            selectionsCompleted = true;
        }
        finally
        {
            // 与 K15/K16 同款：选择期间持原子锁，但**必须在 ActivateAbility 之前释放**（其自身会 EnterAtomic）
            EndAtomicSection();
            // 【S03·2026-12-03 用户反馈"取消后卡死"】**取消/失败早退也必须下发一份终态快照**。
            //
            // 取消本身不改规则状态（没扣费、没入堆叠），但**客户端**在等这份快照解除"决策中"的本地状态
            // （弹窗关闭、行动权/合法性投影恢复、下一次合法意图可点）。旧实现只有成功路径在末尾发通知，
            // 取消走 `return false` 直接跳出 ⇒ 「服务端已收下取消、网关已 Ack，客户端却一直停在等待态」，
            // 玩家看到的就是"点了取消没反应、界面卡住"。
            // 锁本身不受影响：原子段是计数式，`EndAtomicSection` 只释放本层（有外层锁时不会越权解锁）。
            if (!selectionsCompleted)
            {
                GD.Print("[TurnManager] ↩ 激活选择未走完（取消/非法回包）⇒ 补一份终态快照，释放客户端「决策中」状态");
                OnAsyncSettlementCompleted?.Invoke();
            }
        }

        // 【2026-11-01】改用引擎的**返回码**判"是否真的入堆叠"：旧实现靠"堆叠条目数变多"反推，
        // 而门禁失败只打日志、不回报，玩家会看到"点了没反应"。返回 false ⇒ 由调用方回填失败原因。
        bool activated = EE.ActivateAbility(source, ability, target, targetPlayerId, sacrificeUid, targetAreaId,
            counterCostUid, allocation, cardCostUids, slotCardUids, modeIndex, sacrificeUids, optionalTargetSkipped, variableMana,
            targetVersionAtSelection, tapCostUid, tapCostVersion, chosenStackEntry, orderedModes, coreTargets, payWithRenown);
        // 成功＝确实入堆叠（`ActivateAbility` 的门禁/代价校验失败时不入栈）——据此如实回传是否发动，
        // 避免"服务端已拒绝但调用方以为成功"。
        bool pushed = activated && _stackManager != null && !_stackManager.IsEmpty && stackCountBefore >= 0
                      && _stackManager.Entries.Count > stackCountBefore;
        GD.Print($"[联机激活] {ability.EffectId} 选择类入参已收集：模式={(modeIndex >= 0 ? (modeIndex + 1).ToString() : "无")} " +
                 $"目标地区={targetAreaId ?? "无"} 可选目标跳过={optionalTargetSkipped} 牺牲={sacrificeUid ?? "无"}" +
                 $"{(sacrificeUids != null ? $"（多选 {sacrificeUids.Count} 个：{string.Join(",", sacrificeUids)}）" : "")} " +
                 $"标志卡={counterCostUid ?? (allocation != null ? $"分配 {allocation.Count} 张" : "无")} " +
                 $"牌作代价={(cardCostUids != null ? string.Join(",", cardCostUids) : "无")} 目标玩家={Script.IO.WebSafeText.Int(targetPlayerId)} → 入堆叠={pushed}");
        OnAsyncSettlementCompleted?.Invoke();
        return pushed;
    }

    /// <summary>
    /// 【地区行动能力·2026-11】**服务端接管**：玩家双击地区发动该地区卡的「行动」能力
    /// （`EffectTiming.AreaActivated`，DQ014 古城瓦莱塔 / DQ019 梦之回廊）。
    ///
    /// 与 `ActivateAbilityWithChoicesAsync` 并行存在（不复用）：地区实例不在任何 Zone 里、控制者是赢取者
    /// 而非发动者，那条路径的三条前提全不成立。本方法只做**取选择**这一件事：需要横置本方角色时先问清
    /// "横置哪一个"，其余门禁/付费/入堆叠全部交 `EffectEngine.ActivateAreaAbility`（唯一权威实现）。
    /// 返回 false ⇒ 未发动（调用方据此回填失败原因，避免"点了没反应"）。
    /// </summary>
    public async System.Threading.Tasks.Task<bool> ActivateAreaAbilityAsync(int playerId, string areaUid, string effectId)
    {
        if (EE == null || string.IsNullOrEmpty(areaUid)) return false;
        var ability = EE.GetAreaActivatableEffect(areaUid, playerId, out _);
        if (ability == null)
        {
            GD.PrintErr($"[地区行动能力] 地区 {areaUid} 没有 AreaActivated 能力 → 不发动");
            return false;
        }
        if (!string.IsNullOrEmpty(effectId)
            && !string.Equals(ability.EffectId, effectId, System.StringComparison.Ordinal))
        {
            GD.PrintErr($"[地区行动能力] 地区 {areaUid} 没有能力 {effectId}（实际 {ability.EffectId}）→ 不发动");
            return false;
        }

        string tapUid = null;
        if (ability.TapAreaCharacterCost)
        {
            var cands = EE.GetAreaTapCostCandidates(areaUid, playerId);
            if (cands.Count == 0)
            {
                GD.Print($"[地区行动能力] 玩家{playerId} 在地区 {areaUid} 没有可横置的角色 → 不发动");
                return false;
            }
            if (cands.Count == 1 || !HasGateway)
            {
                // 单候选直接定；无网关（headless/测试）确定性兜底第一个
                tapUid = cands[0].UID;
            }
            else
            {
                var req = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectTarget,
                    SourceUid = areaUid,
                    Prompt = $"「{EE.GetAreaActivatedEffect(areaUid)?.FaqNote ?? "地区能力"}」：选择要横置作为代价的角色",
                    ForceChoice = true,
                };
                foreach (var c in cands) req.OptionUids.Add(c.UID);
                Script.Net.ChoiceResult res;
                int generation = EE.SettlementGeneration;
                BeginAtomicSection();
                try
                {
                    res = await AskAsync(playerId, req, ability.EffectId);
                }
                finally
                {
                    if (EE.SettlementGeneration == generation) EndAtomicSection();
                }
                if (EE.SettlementGeneration != generation) return false;
                if (res == null || res.Cancelled || string.IsNullOrEmpty(res.SelectedUid)
                    || !req.OptionUids.Contains(res.SelectedUid))
                {
                    GD.Print($"[地区行动能力] 玩家{playerId} 未选定被横置角色 → 不发动（fail-closed）");
                    OnAsyncSettlementCompleted?.Invoke();
                    return false;
                }
                tapUid = res.SelectedUid;
            }
        }

        bool ok = EE.ActivateAreaAbility(playerId, areaUid, ability.EffectId, tapUid, out string err);
        if (!ok)
            GD.PrintErr($"[地区行动能力] 发动被拒：{err}");
        OnAsyncSettlementCompleted?.Invoke();
        return ok;
    }

    /// <summary>按 EffectId 在实例的印刷效果表里找激活类效果（角色/附属/秘社；找不到 → null）。</summary>
    private static Script.Data.Effects.EffectData FindActivationAbilityFor(CardInstance inst, string effectId)
    {
        if (inst == null || string.IsNullOrEmpty(effectId)) return null;
        if (inst.PlayerTemplate?.EffectDataList != null)
        {
            foreach (var e in inst.PlayerTemplate.EffectDataList)
                if (e != null && e.EffectId == effectId
                    && (e.Timing == EffectTiming.CharacterActivated || e.Timing == EffectTiming.AttachmentActivated))
                    return e;
        }
        if (inst.CouncilTemplate?.ActivationOptions != null)
        {
            foreach (var opt in inst.CouncilTemplate.ActivationOptions)
            {
                if (opt?.EffectDataList == null) continue;
                foreach (var e in opt.EffectDataList)
                    if (e != null && e.EffectId == effectId && e.Timing == EffectTiming.CouncilActivated) return e;
            }
        }
        // 【2026-11-04·地区卡·DQ018】运行期授予的能力不在本卡模板，而在 EffectEngine 授权表（_grantedAbilities）。
        // 本方法与 PlayerActionService.FindActivationAbility 同源，必须同样补查授权表——否则 TryBeginActivationChoiceOnline
        // 已路由到本方法后，这里仍找不到 ⇒ 直接 return false，整次激活不发动。
        foreach (var e in Script.Manager.EffectEngine.Instance?.GetGrantedAbilities(inst)
                 ?? new System.Collections.Generic.List<Script.Data.Effects.EffectData>())
        {
            if (e != null && e.EffectId == effectId
                && (e.Timing == EffectTiming.CharacterActivated || e.Timing == EffectTiming.AttachmentActivated))
                return e;
        }
        return null;
    }

    /// <summary>
    /// 【P2·联机】JC119 免费打出的**目标请求回环**：向该玩家下发 `SelectTarget`（候选＝服务端权威枚举的
    /// 卡目标或地区目标），回包命中候选才继续（否则按取消处理）；随后调 `finish` 完成"按正常打出流程打出"。
    /// </summary>
    private async System.Threading.Tasks.Task RequestFreePlayTargetAsync(int playerId, string cardName, bool isArea,
        List<string> candidates, string prompt, string cardUid, System.Action<string> finish)
    {
        var gateway = EE?.InputGateway;
        if (gateway == null) { finish(null); return; }

        var req = new Script.Net.ChoiceRequest
        {
            PlayerId = playerId,
            RequestKind = Script.Net.ChoiceRequest.Kind.SelectTarget,
            SourceUid = cardUid,
            Prompt = prompt,
            ForceChoice = true,
            OptionUids = new List<string>(candidates),
            FreePlayTarget = true,
        };
        if (!isArea)
        {
            foreach (var uid in candidates)
            {
                var inst = _cardManager?.GetInstance(uid);
                if (inst == null) continue;
                req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(inst, inst.CurrentZone, inst.OwnerId));
                req.OptionLabels.Add(inst.PlayerTemplate?.CardName ?? uid);
            }
        }

        // 【2026-09·原子操作期间的玩家选择】等待玩家选目标回包期间持原子锁（服务端无 View）
        var res = await HoldAtomicDuringDecisionAsync(() => gateway.RequestChoice(playerId, req));
        if (res == null || res.Cancelled || string.IsNullOrEmpty(res.SelectedUid))
        {
            GD.Print($"[TurnManager] 免费打出（联机）：玩家{playerId} 未选目标/超时 → {cardName} 留在手牌");
            finish(null);
            return;
        }
        if (!candidates.Contains(res.SelectedUid))
        {
            GD.PrintErr($"[TurnManager] ⛔ 免费打出目标回包 {res.SelectedUid} 不在候选内 → 拒绝（fail-closed）");
            finish(null);
            return;
        }
        finish(res.SelectedUid);
    }

    /// <summary>
    /// 【JC119】"效果免费打出的牌"的**合法卡目标**枚举——候选池与判定函数**复用** `LegalityProjection`
    /// 的口径（争夺区 + 附属区 + 秘社 + 双方资产区 + 双方墓地；判定＝`CardManager.IsLegalPlayTarget`），
    /// 只多一条"排除来源自身"（来源正在被打出，不能以自己为目标）。
    /// </summary>
    public List<string> GetLegalPlayTargetUids(CardInstance handCard)
    {
        var result = new List<string>();
        if (handCard == null || _cardManager == null || _zoneManager == null) return result;
        var pool = new List<CardInstance>();
        pool.AddRange(_cardManager.GetAreaCards() ?? new List<CardInstance>());
        pool.AddRange(_zoneManager.GetZoneCards(CardZone.AttachedZone, 0));
        pool.AddRange(_zoneManager.GetZoneCards(CardZone.CouncilZone, 0));
        pool.AddRange(_zoneManager.GetZoneCards(CardZone.AssetZone, 1));
        pool.AddRange(_zoneManager.GetZoneCards(CardZone.AssetZone, 2));
        pool.AddRange(_zoneManager.GetGraveyardCards(1));
        pool.AddRange(_zoneManager.GetGraveyardCards(2));
        // 【XQ004·2026-11-11】堆叠区同样是合法卡目标来源（"终止目标堆叠中的卡牌"）。
        // 与 `LegalityProjection` 同一口径：`playerId = 0` ⇒ 双方堆叠卡都在候选里。
        pool.AddRange(_zoneManager.GetZoneCards(CardZone.Stack, 0));
        foreach (var t in pool)
        {
            if (t == null || t == handCard || t.IsDying) continue;
            if (_cardManager.IsLegalPlayTarget(handCard, t, PlayTargetSeat(handCard))) result.Add(t.UID);
        }
        return result;
    }

    /// <summary>【JC119】免费打出"地区目标"的候选＝全部地区 UID（打出的地区目标权威校验＝地区存在，同一口径）。</summary>
    private List<string> GetOrderedAreaUidsForPlay(PlayerCardData tmpl = null)
    {
        var all = _areaManager?.GetOrderedAreaUids() ?? new List<string>();
        if (tmpl == null) return all;   // 未指定卡 ⇒ 全量（老路径逐字不变）
        var res = new List<string>();
        foreach (var a in all)
            if (EE?.IsLegalPlayAreaTarget(a, tmpl) ?? true) res.Add(a);
        return res;
    }

    /// <summary>
    /// 原子操作后检查并运行触发效果收集流程（D4 触发规则接驳点）。
    /// 若当前无可触发效果则直接返回；否则按"先手排序窗口 → 后手排序窗口 → 优先玩家得权"推进。
    /// 注：此处统一采用先手优先排序（后手步骤内反转规则后续再调，预留 GetPriorityPlayer 扩展）。
    /// <summary>
    /// 新效果系统：扫描场上所有卡实例的 EffectDataList，收集指定"反应触发"时机（如 OnCardPlayed）
    /// 的效果，条件满足则直接入堆叠（与进场/激活触发同套结算规则，由响应窗口让过结算）。
    /// contextCard = 触发上下文（如本次打出的卡），用于条件判定（如 PlayedSorcery）。
    /// </summary>
    /// <summary>
    /// 触发效果排序流程：按触发所有者分组，每个所有者各自打开一个排序窗口处理自己拥有的触发；
    /// 全部所有者的窗口处理完毕后，优先权归优先玩家。
    /// 窗口内点击"全部/第一张进入堆叠"会立即把对应触发入栈；点击"确认"关闭窗口并进入下一个所有者的窗口。
    /// 这样避免同一批触发被所有玩家重复处理（例如银钥探求者只应被其控制者处理一次）。
    /// </summary>
    /// <summary>
    /// 触发决策的公共分组规则（单机同步窗口与联机异步网关共用，单一真相源）：
    /// 按 ControllerId 分组，再按"先手优先"排定各所有者的处理顺序（D32 修正：窗口归属以控制者为准）。
    /// </summary>
    private (System.Collections.Generic.Dictionary<int, List<Script.Data.Effects.StackEffectInstance>> byOwner, List<int> owners)
        BuildTriggerOwnerGroups(List<Script.Data.Effects.StackEffectInstance> allTriggers)
    {
        var byOwner = new System.Collections.Generic.Dictionary<int, List<Script.Data.Effects.StackEffectInstance>>();
        if (allTriggers != null)
        {
            foreach (var t in allTriggers)
            {
                int owner = t.ControllerId;
                if (!byOwner.ContainsKey(owner)) byOwner[owner] = new List<Script.Data.Effects.StackEffectInstance>();
                byOwner[owner].Add(t);
            }
        }

        var owners = new List<int>(byOwner.Keys);
        int firstPlayer = FirstPlayerId;
        owners.Sort((a, b) =>
        {
            if (a == firstPlayer) return -1;
            if (b == firstPlayer) return 1;
            return a.CompareTo(b);
        });
        return (byOwner, owners);
    }

    private void RunTriggerPhase(List<Script.Data.Effects.StackEffectInstance> allTriggers, System.Action onAllCompleted = null)
    {
        // 1~2. 按控制者分组 + 先手优先排序：与联机异步流程共用同一份分组/排序规则（单一真相源）。
        var (byOwner, owners) = BuildTriggerOwnerGroups(allTriggers);

        // 3. 顺序逐个打开各所有者的窗口；当前窗口 确认(onDone) 后处理下一个。
        System.Action processNext = null;
        int cursor = 0;
        processNext = () =>
        {
            if (cursor >= owners.Count)
            {
                OpenPriorityWindow("触发阶段结束");
                onAllCompleted?.Invoke();   // 全部所有者窗口结束后回调（如对抗前触发需立即结算）
                return;
            }
            int owner = owners[cursor];
            cursor++;
            // 【健壮性】未注入触发排序视图（headless/测试/异常装配）时**不再 NRE**：
            // 按收集顺序直接入栈（＝"不排序"的确定性降级），并照常推进到下一所有者窗口。
            // 此前这里会抛 NullReferenceException，把整个结算流程打断（本轮实测踩到）。
            if (_view == null)
            {
                GD.PrintErr($"[Trigger] ⚠ 未注入触发排序视图 → 玩家{owner} 的 {byOwner[owner].Count} 条触发按收集顺序直接入栈（降级）");
                PushOrderedTriggers(byOwner[owner], 0, _ => processNext());
                return;
            }
            // 【2026-10·触发窗口改造】「全部入堆叠」：整份顺序 → 先按序**预选目标**（任一取消则整体中止、一条都不入堆叠），
            // 全部成功后再按原顺序统一入堆叠。仅当视图实现了可选的 ITriggerBatchView 能力时注入；
            // 未实现者（测试桩/headless）不注入 ⇒ 窗口上该按钮自动置灰，既有行为完全不变。
            if (_view is Script.Interfaces.ITriggerBatchView batchView)
            {
                batchView.SetBatchEnterHandler((ordered, onFinished) =>
                    PreSelectTargetsThenPushAll(ordered,
                        consumed => { _view.RemoveOrderEntries(consumed); onFinished?.Invoke(true); },
                        () => onFinished?.Invoke(false)));
            }
            GD.Print($"[Trigger] 打开玩家{owner} 的触发排序窗口（触发数={byOwner[owner].Count}）");
            _view.OpenTriggerOrderForPlayer(owner, byOwner[owner],
                // 触发实际入栈（含选目标完成）后，从列表移除**已了结**的条目（被取消的取目标条目保留在窗口内）
                onEnterStack: ordered => PushOrderedTriggers(ordered, 0, consumed => _view.RemoveOrderEntries(consumed)),
                onDone: processNext);
        };
        processNext();
    }

    /// <summary>
    /// 【触发窗口改造】「全部入堆叠」的两段式执行：
    /// **第一段**：按窗口顺序为"需要取目标且尚未选定"的效果**逐个预选目标**（复用既有选目标窗，带「取消」出口）；
    ///   · 任一取消 ⇒ `onAborted`（**整体中止，一条都不入堆叠**，窗口保留全部待处理效果）；
    ///   · 只预选"卡目标 / 地区目标"：玩家目标、区域牌堆目标仍沿用各自窗口在入堆叠阶段当场询问（既有口径）。
    /// **第二段**：全部预选成功后调用既有 `PushOrderedTriggers`（目标已选定 ⇒ 自动跳过取目标），按原顺序统一入堆叠。
    /// 纪律：不新增任何入堆叠/目标合法性规则，只是把**既有的取目标**提前到入堆叠之前完成。
    /// </summary>
    private void PreSelectTargetsThenPushAll(List<Script.Data.Effects.StackEffectInstance> list,
        System.Action<List<Script.Data.Effects.StackEffectInstance>> onPushed, System.Action onAborted)
    {
        if (list == null || list.Count == 0) { onPushed?.Invoke(new List<Script.Data.Effects.StackEffectInstance>()); return; }
        int cursor = 0;
        // 本轮批量中**已预选成功**的触发：整体中止时回滚它们的目标（"整体回滚"口径——
        // 否则中止后再点「全部入堆叠」会跳过这些条目、双击它们也会不再问目标，玩家无从改选）。
        var preSelected = new List<Script.Data.Effects.StackEffectInstance>();
        void Step()
        {
            while (cursor < list.Count)
            {
                var t = list[cursor++];
                if (!NeedSelectAnyTarget(t) || !string.IsNullOrEmpty(t.SelectedTargetUid)) continue;
                var spec = t.EffectDataRef?.Target;
                if (PlayerTargetPool.IsPlayerSpec(spec)) continue;
                if (TargetZonePool.IsZonePileSpec(spec) && !TargetZonePool.IsFieldVisibleSpec(spec)) continue;
                var valid = GetValidTargetUidsForTrigger(t);
                if (valid.Count == 0) continue;      // 与 EnsureTargetThenPush 同口径：无合法目标 ⇒ 该条不入堆叠
                if (_view == null) continue;
                _view.RequestTargetSelection(t, valid, uid =>
                {
                    if (string.IsNullOrEmpty(uid))
                    {
                        GD.Print($"[Trigger] 玩家取消预选目标 → 整体中止「全部入堆叠」（回滚 {preSelected.Count} 条已选目标，全部效果均不入堆叠）");
                        foreach (var done in preSelected) CaptureSelectedTriggerTarget(done, null);
                        onAborted?.Invoke();
                        return;
                    }
                    CaptureSelectedTriggerTarget(t, uid);
                    preSelected.Add(t);
                    Step();
                });
                return;   // 等玩家选完这一条再继续下一条
            }
            PushOrderedTriggers(list, 0, onPushed);
        }
        Step();
    }

    // ==================== C/S 化 P0-B：触发排序窗口异步版 ====================
    /// <summary>
    /// 可挂起续算版 RunTriggerPhase。语义与同步版一致：按 ControllerId 分组→先手优先排序→逐所有者窗口。
    /// 区别：当 InputGateway 已注入时，每个所有者的"排序窗口"改为经网关向该玩家发起
    /// SelectTriggerOrder 请求并 await 回包，而非本地 _view 弹窗；其余（入栈/选目标/让过）逻辑复用同步路径。
    /// 未注入网关时直接委托同步版，行为完全不变（向后兼容现有单机/测试）。
    /// 这样既修复了 D17 多玩家编排的"窗口无输入隔离"问题（联机时由网关确保仅 owner 可操作），
    /// 又无需改动现有 _view 弹窗链路。
    /// </summary>
    /// <summary>
    /// 触发流程统一入口：单机（未注入 InputGateway）走原同步排序窗口；
    /// 联机（已注入 InputGateway）走网络化异步流程。由 SetTriggerSystem 绑定到 TriggerRegistry.RunTriggerPhase。
    ///
    /// 【2026-10-31 修复·触发阶段串行化 / 同批合并】用户实测两例：
    ///  ① "JC105 在场时多个灵体同时被 JC050 消灭，只收集了一个 JC105 的触发"——群体消灭是**一次结算内
    ///     连续多次死亡**，每次死亡都会立刻派发一个触发阶段；异步路径 `RunTriggerPhaseAsync` 是
    ///     fire-and-forget（`_ = ...`），于是**第一个阶段还在等玩家排序/取目标/支付时，第二个阶段又开了**：
    ///     两个排序窗并发下发，客户端只处理得了一个 ⇒ 另一条触发被吞（`StackManager` 里根本没有它）。
    ///  ② 同一动作内的多条触发本应**一窗排序**（`EffectEngine` 群体注释写的就是"多条触发后续由玩家排序"）。
    /// 口径（本方法从此遵守）：
    ///  · **`_triggerPhaseInFlight`**（**仅异步/网关路径**）：同一时刻只允许一个触发阶段在飞。在飞期间的收集
    ///    一律并入缓冲区，等当前阶段 `onAllCompleted` 之后再作为**下一个阶段**开窗（不丢、不并发、不静默覆盖窗口）；
    ///  · **`BeginTriggerBatch/EndTriggerBatch`**：一次"同时发生"的群体动作（群体消灭/群体封印…）内收集的
    ///    触发**合成同一批**，动作结束后只开一个排序窗（玩家能在同一个窗里排序这两条）。
    /// 这两个闸门都只改变"何时开窗"，不改变收集判定、不改入堆叠/让过/结算的任何规则。
    /// </summary>
    private void RunTriggerPhaseDispatch(List<Script.Data.Effects.StackEffectInstance> allTriggers, System.Action onAllCompleted = null)
    {
        if (_playerManager?.IsGameOver == true) return;
        // 恢复步骤·双方都超上限：延迟收集弃牌触发，双方都弃完后再统一开窗（决策：defer）
        if (_deferRecoverTriggers)
        {
            _deferredRecoverTriggers.AddRange(allTriggers);
            return;
        }
        // 【2026-10-31】批次未关 / 已有阶段在飞 ⇒ 只入缓冲区（不并发开第二个窗）。
        // 【批4·2026-11-12】+ **效果结算进行中**（用户实测 XQ008→XQ012）：结算期的死亡/触发必须先缓冲。
        // 旧实现只在"批次未关 / 阶段在飞"时缓冲，而"一次结算内部收集到的触发"两者都不满足
        // ⇒ 触发排序窗与本次结算自己的选择窗**并发下发**（客户端两个模态窗叠在一起，
        // 用户看到"弹出是否放置标志的窗口同时弹出了触发排序窗"）。
        // 规则上触发应在**当前效果结算完毕之后**才入堆叠排序，故口径就是"结算期一律缓冲"。
        // 【2026-11-23·原子锁＝收集批次】用户口径（JZ-RF02 血祭）：**一次原子操作内收集到的触发必须一次性
        // 全部推送，不能分多次**。原子锁（`_atomicLock`）覆盖"出牌付费→入堆叠"、"结算一条→落地"这整段，
        // 旧实现只挡"批次/在飞/结算中"，而**支付阶段的死亡**（如 `ExtraCostKind.SacrificeMany` 逐张
        // `ResolveDeath`）三条都不满足 ⇒ 第一次死亡就开窗、第二条死亡只能进下一个待派批次 ⇒ 玩家看到
        // "同一笔支付的触发被拆成多个排序窗"。现在锁内一律入缓冲，锁一释放（见 `ReleaseAtomicAndFlushTriggers`）
        // 合并成**一个**阶段推送。只改开窗时机：收集判定/次数门禁/入堆叠/结算规则全部照旧。
        if (_triggerBatchDepth > 0 || _triggerPhaseInFlight || IsEffectResolutionInProgress || _atomicLock)
        {
            _stagedTriggers.AddRange(allTriggers);
            if (onAllCompleted != null) _stagedCallbacks.Add(onAllCompleted);
            GD.Print($"[Trigger] ⏸ 触发阶段串行化：{allTriggers.Count} 条并入缓冲区" +
                     $"（批次深度={_triggerBatchDepth}，在飞={_triggerPhaseInFlight}，" +
                     $"结算中={IsEffectResolutionInProgress}，原子锁={_atomicLock}，" +
                     $"缓冲区累计={_stagedTriggers.Count}）");
            return;
        }
        // 【防饥饿】缓冲区里已有更早收集的触发（上一段原子操作/批次遗留）：必须先与本次合并成**同一阶段**
        // 再开窗，否则新触发会抢在旧触发之前开窗，旧触发要等到下一次任意冲刷才出（甚至被永远压在缓冲里）。
        if (_stagedTriggers.Count > 0)
        {
            _stagedTriggers.AddRange(allTriggers);
            if (onAllCompleted != null) _stagedCallbacks.Add(onAllCompleted);
            GD.Print($"[Trigger] ↪ 缓冲区已有积压，本次 {allTriggers.Count} 条并入后统一开窗" +
                     $"（累计={_stagedTriggers.Count}）");
            FlushStagedTriggers();
            return;
        }
        DispatchTriggerPhaseNow(allTriggers, onAllCompleted);
    }

    /// <summary>
    /// 【批4·2026-11-12】**效果结算进行中**（新收集的触发必须缓冲，不得另开排序窗）。
    ///
    /// 两个来源缺一不可：
    ///  · `EE.IsResolvingEffect`（`_resolveDepth &gt; 0`）——同步动作之间（消灭 → 下一个动作）；
    ///  · `EE.HasPendingInput`（`_pendingChain != null`）——动作链挂在等玩家回包的那一段。
    ///
    /// ⚠ 只在**有网关**时生效：单机（本地 View 驱动）的同步排序窗由 `Arena` 的模态窗口自行串行，
    /// 且既有单机流程/测试用例依赖"结算中途开窗"的时序，这里不动它（行为零变化）。
    /// </summary>
    public bool IsEffectResolutionInProgress
        => HasGateway && EE != null && (EE.IsResolvingEffect || EE.HasPendingInput);

    /// <summary>
    /// 【批4·2026-11-12】把结算期缓冲下来的触发在**结算收尾**时开出去（幂等，可多处调用）。
    /// 调用点：`EffectEngine` 两条结算入口的最外层收尾、`ResolveStackTop` 末尾、`OnEngineChainSettled`。
    /// 任一前置不满足（仍在结算 / 还有批次 / 已有阶段在飞 / **原子锁未解**）就原样留着，等下一次收尾。
    /// </summary>
    public void FlushStagedTriggersIfIdle()
    {
        if (_triggerBatchDepth > 0 || _triggerPhaseInFlight) return;
        if (IsEffectResolutionInProgress) return;
        if (_atomicLock) return;   // 【2026-11-23】锁内不许开窗：等持锁者收尾（`ReleaseAtomicAndFlushTriggers`）
        // 【JZ065·2026-11-24】引擎链路之外的封印（PM 命令等）也要在**最近的安全提交点**补一次状态触发重算：
        // 本方法就是各条收尾共用的空闲出口，且 `TryEvaluateStateTriggers` 自带原子段/堆叠/重入三道门禁。
        // 【2026-11-25】放行"堆叠非空"：本方法本身就是提交点，此刻收集到的状态触发必须**并入同一批**
        // 与已在缓冲区的触发一起开窗（否则 JZ064 的事件窗先出、JZ065 的状态窗要等整条堆叠结算完 ⇒ 两窗）。
        if (_stateTriggerPending) TryEvaluateStateTriggers(allowPendingStack: true);
        FlushStagedTriggers();
    }

    /// <summary>
    /// 【2026-11-23·原子锁＝收集批次】【SYS-01·2026-11-24 收紧】原子操作收尾的统一出口：
    /// 结束**当前层**原子分段，并在锁真正归零时把握锁期间收集到的触发一次性合并成一个排序阶段推送
    /// （用户口径：不分多次推送）。
    ///
    /// 嵌套语义：内层调用只递减分段计数、**不解锁也不派发**（`FlushStagedTriggersIfIdle` 自身带
    /// `_atomicLock` 门禁），触发继续留在缓冲区，直到最外层调用才一起出去。
    ///
    /// 使用范围：凡"原子段末尾会收集到触发"的入口（出牌付费/牺牲 → 入堆叠、现身、能力发动、
    /// 群体选目标、对抗）在本段唯一的收尾点调用本方法；`ResolveStackTop`/`OnEngineChainSettled`
    /// 沿既有 `FlushStagedTriggersIfIdle` 即可（它们已解锁在前）。
    /// </summary>
    public void ReleaseAtomicAndFlushTriggers()
    {
        EndAtomicSection();                  // 【SYS-01】只结束**本层**分段；外层仍持有则解锁与派发都不会发生
        FlushStagedTriggersIfIdle();
    }

    /// <summary>
    /// 【SYS-01】"结算收尾负责关闭的那些段"的**认领计数**（每个 `ResolveStackTop` 认领一段）。
    ///
    /// <para>为什么用**进结算就认领**而不是"挂起后才置位"：`ResolveStackTop` 结束结算的方式有两条——
    /// ①**真挂起**（等玩家回包，稍后 `OnEngineChainSettled` 收尾）；②**同步续算**（网关立即回包，
    /// `OnEngineChainSettled` 会在 `ResolveEntry` **内部重入**）。旧写法在 `ResolveEntry` 返回后才置位，
    /// 于是 ② 的重入早于置位：`OnEngineChainSettled` 走 `ExitAtomicWhenIdle()`，被分段计数拦下，
    /// 而 `ResolveStackTop` 又以为"这段归续算管"直接返回 ⇒ **该段永远没人关闭，原子锁永久持有**
    /// （全量回归实测：地区赢取后整局卡死 `DeckBottomOrderTests`、DQ007 赢取触发被缓在锁里不派发）。</para>
    ///
    /// <para>用计数而不是布尔：嵌套结算（结算里又结算）时每段各认领一次，谁先收尾谁关一段，不会互相吃掉。</para>
    /// </summary>
    private int _settlementSectionClaims;

    /// <summary>【2026-10-31】真正开一个触发阶段（调用方已保证此刻没有别的阶段在飞）。</summary>
    private void DispatchTriggerPhaseNow(List<Script.Data.Effects.StackEffectInstance> allTriggers,
        System.Action onAllCompleted)
    {
        allTriggers = allTriggers?.Where(t => !t.CheckTargetsBeforeTriggerOrder || HasLegalTargetsForTrigger(t)).ToList();
        if (allTriggers == null || allTriggers.Count == 0) { onAllCompleted?.Invoke(); return; }
        // 记录真正派发的批次，包含随后放弃或未付费而未入栈的触发。
        if (OnTriggerDispatched != null)
            foreach (var trigger in allTriggers) OnTriggerDispatched?.Invoke(TriggerChooserSeat(trigger), trigger);
        // 恢复步骤内触发的效应：标记挂起，阻止在窗口结束前提前离开恢复步骤
        bool hold = (CurrentPhase == TurnPhase.EndRecover);
        if (hold) _recoverTriggerHold = true;
        // 【只在异步（网关）路径上"占位"】同步路径的 `RunTriggerPhase` 由 View 窗口驱动，
        // 其 `onDone` 是否回调取决于 View 实现（测试桩里有"只入栈不回调"的），一旦没回调就会把闸门永久卡住
        // ⇒ 同步路径**不设**在飞标记（它本来也不会并发：窗口关闭后才会有下一次收集）。
        bool asyncPhase = HasGateway;
        if (asyncPhase) _triggerPhaseInFlight = true;
        System.Action completed = () =>
        {
            if (hold) _recoverTriggerHold = false;
            onAllCompleted?.Invoke();
            // 【恢复步骤·再驱动】触发窗口结束后，若仍在恢复步骤且手牌未清（弃牌循环先前因"窗口挂起"跳出）：
            // 重新驱动手牌上限循环，避免"触发结算完却没人再推进恢复步骤"的死角（先手/后手弃牌触发的效应）。
            if (hold && CurrentPhase == TurnPhase.EndRecover && !RecoverCanLeave()
                && (_stackManager?.Entries.Count ?? 0) == 0)
            {
                RunRecoverHandLimitAsync();
            }
            // 本阶段已结束 ⇒ 释放串行闸门，并把期间积压的触发作为**下一阶段**开出来
            if (asyncPhase) _triggerPhaseInFlight = false;
            FlushStagedTriggers();
        };
        if (asyncPhase)
        {
            _ = RunTriggerPhaseAsync(allTriggers, completed);
            return;
        }
        RunTriggerPhase(allTriggers, completed);
    }

    /// <summary>【2026-10-31】缓冲区/在飞闸门的状态。</summary>
    private bool _triggerPhaseInFlight;
    private int _triggerBatchDepth;
    private readonly List<Script.Data.Effects.StackEffectInstance> _stagedTriggers
        = new List<Script.Data.Effects.StackEffectInstance>();
    private readonly List<System.Action> _stagedCallbacks = new List<System.Action>();

    /// <summary>
    /// 【2026-10-31】"同一动作内同时发生"的触发收集批次：由 `EffectEngine` 在群体/多目标动作体前后成对调用。
    /// 批次内收集的触发**不开窗**，动作结束后（`EndTriggerBatch`）一次性开一个排序窗。
    /// 语义边界：只影响**开窗时机**——条件判定、生效区、次数门禁、取目标、可选支付、入堆叠全部照旧。
    /// 嵌套安全：深度计数，内层 `End` 不会提前冲刷。
    /// </summary>
    public void BeginTriggerBatch()
    {
        _triggerBatchDepth++;
        GD.Print($"[Trigger] ▶ 触发收集批次开始（深度={_triggerBatchDepth}）");
    }

    /// <summary>见 <see cref="BeginTriggerBatch"/>：批次结束（深度归零时统一开窗/或并入在飞阶段之后）。</summary>
    public void EndTriggerBatch()
    {
        if (_triggerBatchDepth <= 0) return;
        _triggerBatchDepth--;
        GD.Print($"[Trigger] ◀ 触发收集批次结束（深度={_triggerBatchDepth}，缓冲区={_stagedTriggers.Count}）");
        if (_triggerBatchDepth == 0) FlushStagedTriggers();
    }

    /// <summary>把缓冲区里积压的触发**合并成一个阶段**派发；仍受"在飞/原子锁"闸门约束（未满足 ⇒ 留在缓冲区）。</summary>
    private void FlushStagedTriggers()
    {
        if (_playerManager?.IsGameOver == true)
        {
            _stagedTriggers.Clear();
            _stagedCallbacks.Clear();
            return;
        }
        if (_triggerBatchDepth > 0 || _triggerPhaseInFlight) return;
        // 【批4·2026-11-12】结算进行中也留在缓冲区：`EndTriggerBatch` 可能在结算体内被调用
        //（如动作里再触发一次收集），此时开窗仍会与结算自身的选择窗叠在一起。
        if (IsEffectResolutionInProgress) return;
        // 【2026-11-23】原子锁未解 ⇒ 本次原子操作还没跑完（付费窗口/选择窗/结算段仍在进行），
        // 现在开窗会与操作自身的模态窗叠加；锁内收集的触发由 `ReleaseAtomicAndFlushTriggers` 统一出。
        if (_atomicLock) return;
        if (TryCompleteDuelCardReturns()) return;
        if (TryStartCoreReturns()) return;
        if (_stagedTriggers.Count == 0) return;

        var triggers = new List<Script.Data.Effects.StackEffectInstance>(_stagedTriggers);
        var callbacks = new List<System.Action>(_stagedCallbacks);
        _stagedTriggers.Clear();
        _stagedCallbacks.Clear();
        GD.Print($"[Trigger] ▶ 缓冲区合并开窗：{triggers.Count} 条触发（来自 {callbacks.Count} 次收集）");
        DispatchTriggerPhaseNow(triggers, () =>
        {
            foreach (var cb in callbacks) cb?.Invoke();
        });
    }

    /// <summary>联机触发排序窗口的上下文序号（用于生成 OrderContextId，客户端据此复用同一排序窗口）。</summary>
    private int _triggerOrderContextSeq;

    private async System.Threading.Tasks.Task RunTriggerPhaseAsync(List<Script.Data.Effects.StackEffectInstance> allTriggers, System.Action onAllCompleted = null)
    {
        if (!HasGateway)
        {
            RunTriggerPhase(allTriggers, onAllCompleted);
            return;
        }
        // 联机触发排序/选目标为原子操作：期间拒绝让过/出牌，与单机模态窗口 EnterAtomic 语义一致。
        BeginAtomicSection();
        try
        {
            var (byOwner, owners) = BuildTriggerOwnerGroups(allTriggers);

            for (int i = 0; i < owners.Count; i++)
            {
                int owner = owners[i];   // owner = 触发效果来源卡的 ControllerId（BuildTriggerOwnerGroups 已按 ControllerId 分组）
                // 排序窗口上下文 id：同一 owner 的整个排序过程（含"逐次入堆叠"的多轮请求）共用一个 id，
                // 客户端据此复用同一窗口、不反复关闭重开（对齐单机排序窗口保持打开的手感）。
                string contextId = $"trig_{owner}_{TurnCount}_{++_triggerOrderContextSeq}";
                var remaining = new List<Script.Data.Effects.StackEffectInstance>(byOwner[owner]);
                GD.Print($"[Trigger] 向玩家{owner}（controller）发起触发排序请求（Async，触发数={remaining.Count}，ctx={contextId}）");

                int guard = 0;
                while (remaining.Count > 0)
                {
                    remaining.RemoveAll(TriggerTurnLimitReachedOnPush);
                    if (remaining.Count == 0) break;
                    // 防呆：客户端若持续回"不可推进"的结果（如一直取消但仍有强制触发），最多重问 32 轮，
                    // 之后按默认顺序全部入栈，避免死循环卡住整局。
                    if (++guard > 32)
                    {
                        GD.PrintErr($"[Trigger] 玩家{owner} 排序请求重试超过上限，剩余 {remaining.Count} 个按默认顺序入栈");
                        foreach (var t in remaining) await EnsureTargetThenPushAsync(t);
                        break;
                    }
                    // 任一触发为强制（EffectData.Forced）时，该窗口不可整体放弃（等价单机 Done 按钮禁用）。
                    bool force = remaining.Exists(t => t.EffectDataRef != null && t.EffectDataRef.Forced);
                    var req = new Script.Net.ChoiceRequest
                    {
                        PlayerId = owner,
                        RequestKind = Script.Net.ChoiceRequest.Kind.SelectTriggerOrder,
                        OptionUids = remaining.ConvertAll(t => t.Source?.UID ?? t.DisplayName),
                        OptionForced = remaining.ConvertAll(t => t.EffectDataRef != null && t.EffectDataRef.Forced),
                        OptionEffectIds = remaining.ConvertAll(t => t.EffectDataRef?.EffectId),
                        OptionDrawCounts = remaining.Exists(t => t.EffectDataRef?.EffectId == "JC080_1_PlaceMarksOnDraw")
                            ? remaining.ConvertAll(t => t.EffectDataRef?.EffectId == "JC080_1_PlaceMarksOnDraw"
                                ? Math.Max(0, t.EventAmount) : 0) : null,
                        OptionSealedHostControllers = remaining.ConvertAll(t =>
                            t.EffectDataRef?.EffectId == "WM069_2_BlankSealedHost" &&
                            t.SealedHostLock is { IsLocked: true } host
                                ? _cardManager?.GetInstance(host.Uid)?.EffectiveControllerId ?? 0 : 0),
                        OptionLabels = remaining.ConvertAll(t => t.DisplayName ?? ""),
                        OptionTexts = remaining.ConvertAll(t => t.DisplayText ?? ""),
                        Prompt = $"玩家{owner} 排序触发（{remaining.Count} 个）",
                        ForceChoice = force,
                        OrderContextId = contextId,
                    };

                    var result = await InputGateway.RequestChoice(owner, req);

                    // 放弃剩余：仅当剩余中没有强制触发时才生效（有强制触发 → 重新请求，对齐单机按钮禁用语义）。
                    if (result != null && result.Cancelled)
                    {
                        if (force)
                        {
                            GD.Print($"[Trigger] 玩家{owner} 请求放弃但仍有强制触发，重新请求排序");
                            continue;
                        }
                        GD.Print($"[Trigger] 玩家{owner} 放弃剩余触发（{remaining.Count} 个），跳过入栈");
                        break;
                    }

                    // 本次要入堆叠的条目：按 SelectedIndices 的顺序（下标指向本次请求的 OptionUids）。
                    // 兼容：未回下标（旧客户端）或空列表 → 全部按默认顺序入栈（与旧行为一致，不会卡死）。
                    var ordered = new List<Script.Data.Effects.StackEffectInstance>();
                    var indices = result?.SelectedIndices;
                    if (indices == null || indices.Count == 0)
                    {
                        GD.Print($"[Trigger] 玩家{owner} 未指定顺序，剩余 {remaining.Count} 个按默认顺序入栈");
                        ordered.AddRange(remaining);
                    }
                    else
                    {
                        var seen = new HashSet<int>();
                        foreach (var idx in indices)
                        {
                            if (idx < 0 || idx >= remaining.Count)
                            {
                                GD.PrintErr($"[Trigger] 忽略越界下标 {idx}（剩余 {remaining.Count} 个）");
                                continue;
                            }
                            if (!seen.Add(idx))
                            {
                                GD.PrintErr($"[Trigger] 忽略重复下标 {idx}");
                                continue;
                            }
                            ordered.Add(remaining[idx]);
                        }
                        if (ordered.Count == 0)
                        {
                            // 全是非法下标：不推进（下一轮 guard 保护），避免空转死循环。
                            GD.PrintErr($"[Trigger] 玩家{owner} 回包下标全部非法，本轮不推进");
                            continue;
                        }
                    }

                    // 按玩家指定顺序逐个入堆叠（需选目标的先经网关选目标），随后从剩余中移除。
                    foreach (var t in ordered)
                        await EnsureTargetThenPushAsync(t);
                    foreach (var t in ordered)
                        remaining.Remove(t);
                }
            }

            OpenPriorityWindow("触发阶段结束");
            onAllCompleted?.Invoke();
        }
        catch (System.Exception ex)
        {
            GD.PrintErr($"[Trigger] 网络化触发流程异常: {ex.GetType().Name}: {ex.Message}");
            onAllCompleted?.Invoke();
        }
        finally
        {
            // 【2026-11-23】异步触发阶段收尾：`completed()`（onAllCompleted）在本 finally **之前**已把
            // `_triggerPhaseInFlight` 复位并尝试冲刷，但此刻原子锁仍在本段持有 ⇒ 冲刷被 `_atomicLock` 门禁挡回。
            // 这里解锁并立刻冲刷，把"本阶段期间新收集的触发"作为**下一阶段**开出（与旧语义一致，不丢缓冲）。
            ReleaseAtomicAndFlushTriggers();
            // 排序窗口的回包不会另发快照。发布此刻的合法性，不能把已释放的排序锁投影到客户端。
            ResumeAutomaticStepAfterStack();
            NotifyResolutionSettled();
        }
    }

    /// <summary>
    /// 【K16·模式分支·触发版·联机】触发类"选择一项"的**入堆叠前**模式选择（经 `InputGateway` 下发
    /// `ChoiceRequest.Kind.SelectEffectMode`，复用卡牌模式分支的同一请求类型与客户端面板）。
    /// 与单机口径一致：**入堆叠时选定、入堆叠后不可更改**（§7.4b A5）；取消/超时/非法序号 → 该触发**不入堆叠**。
    /// 返回 false 表示"本触发被放弃"。
    /// </summary>
    private async System.Threading.Tasks.Task<bool> EnsureTriggerModeAsync(Script.Data.Effects.StackEffectInstance t)
    {
        var data = t?.EffectDataRef;
        if (data?.Modes == null || data.Modes.Count == 0 || t.ModeIndex >= 0) return true;
        if (!HasGateway)
        {
            t.ModeIndex = 0;
            GD.PrintErr($"[Trigger] ⚠ 无网关 → {t.DisplayName} 的『选择一项』按确定性兜底取模式 1/{data.Modes.Count}：{data.Modes[0]?.Label}");
            return true;
        }
        int chooser = TriggerChooserSeat(t);
        var req = new Script.Net.ChoiceRequest
        {
            PlayerId = chooser,
            RequestKind = Script.Net.ChoiceRequest.Kind.SelectEffectMode,
            SourceUid = t.Source?.UID,
            Prompt = $"{t.DisplayName}：选择一项",
            ForceChoice = true,
            Amount = data.Modes.Count,
        };
        for (int i = 0; i < data.Modes.Count; i++)
            req.OptionLabels.Add(data.ModeAt(i)?.Label ?? $"选项{i + 1}");
        var res = await AskAsync(chooser, req, t?.EffectDataRef?.EffectId);
        if (res == null || res.Cancelled)
        {
            GD.Print($"[Trigger] 【K16·触发版·联机】玩家{chooser} 取消/超时未选模式 → 该触发不入堆叠（{t.DisplayName}）");
            return false;
        }
        int chosen = (res.SelectedIndices != null && res.SelectedIndices.Count > 0) ? res.SelectedIndices[0] : -1;
        if (data.ModeAt(chosen) == null)
        {
            GD.PrintErr($"[Trigger] 【K16·触发版·联机】回包模式序号非法（{chosen}）→ 该触发不入堆叠");
            return false;
        }
        t.ModeIndex = chosen;
        GD.Print($"[Trigger] 【K16·触发版·联机】玩家{chooser} 选定模式 {chosen + 1}/{data.Modes.Count}：{data.ModeAt(chosen)?.Label}");
        return true;
    }

    /// <summary>
    /// 【DQ029 华盛顿 D．C．·2026-11-04 用户口径】**入堆叠之前**完成的"每位玩家从手中免费放置"取目标流程。
    ///
    /// 为什么必须在入堆叠前：这是**取目标效果**——目标锁定后才入堆叠，对手才能看到并响应；
    /// 结算期再询问等于"先结算再选目标"，且选中途被打断时无法判"目标丢失"。
    ///
    /// 流程（按 `EffectEngine.EachPlayerOrder` 的顺序，地区卡来源＝**赢取者先**，与结算期执行顺序同源）：
    ///  ① 是否放置（"可以" ⇒ 0/1 二选一；选否＝该玩家不选任何目标）；
    ///  ② 选**一张手牌**（角色/附属；无合法落点的牌不进候选）；
    ///  ③ 按该手牌的合法目标选目标（角色 ⇒ 地区；附属 ⇒ 卡或地区）；
    ///  ④ 把 `{手牌, 目标地区/宿主卡}` 连同**当时的 `VersionId`** 记进 `StackEffectInstance.FreePlaceChoices`，
    ///     由 `PushTriggerToStack` 抄进堆叠条目 ⇒ 结算时按 D16 判据比对"编号是否已变"。
    ///
    /// 无网关（headless / 无 UI）：无法替玩家决定 ⇒ 一条都不记（结算即"没人放置"，fail-closed）。
    /// </summary>
    private async System.Threading.Tasks.Task CollectFreePlaceChoicesAsync(
        Script.Data.Effects.StackEffectInstance t)
    {
        if (t == null) return;
        t.FreePlaceChoices.Clear();
        if (!HasFreePlaceAction(t.EffectDataRef, t.ModeIndex)) return;
        if (!HasGateway) return;
        var ee = EE;
        if (ee == null) return;

        var players = ee.EachPlayerOrder(t.Source, t.WinnerId);
        if (players == null || players.Count == 0)
        {
            GD.Print("[Trigger] DQ029：没有可询问的玩家 → 该触发按『没人放置』入堆叠");
            return;
        }

        foreach (int playerId in players)
        {
            var hand = ee.CollectFreePlaceableHandCards(playerId);
            if (hand.Count == 0)
            {
                GD.Print($"[Trigger] DQ029：玩家{playerId} 手牌中没有可放置的角色/附属 → 跳过");
                continue;
            }

            // ① 是否放置
            var ask = new Script.Net.ChoiceRequest
            {
                PlayerId = playerId,
                RequestKind = Script.Net.ChoiceRequest.Kind.ForceChoice,
                SourceUid = t.Source?.UID,
                Prompt = "是否将一个角色或附属牌从你的手中放置进场？（不支付费用、不检查忠诚）",
                ForceChoice = true,
            };
            ask.OptionUids.Add("__place_yes");
            ask.OptionLabels.Add("放置");
            ask.OptionUids.Add("__place_no");
            ask.OptionLabels.Add("不放置");

            Script.Net.ChoiceResult yn = null;
            try { yn = await AskAsync(playerId, ask, t.EffectDataRef?.EffectId); }
            catch (System.Exception ex)
            {
                GD.PrintErr($"[Trigger] ⚠ DQ029 是否放置询问异常：{ex.GetType().Name}: {ex.Message}（按不放置）");
            }
            if (yn == null || yn.Cancelled
                || !string.Equals(yn.SelectedUid, "__place_yes", System.StringComparison.Ordinal))
            {
                GD.Print($"[Trigger] DQ029：玩家{playerId} 选择『不放置』→ 不选目标");
                continue;
            }

            // ② 选一张手牌（多选通道固定 1 张：客户端用卡面展示 + 确认；用途＝Unspecified ⇒ 走通用 CAT1，不当弃牌）
            var pick = new Script.Net.ChoiceRequest
            {
                PlayerId = playerId,
                RequestKind = Script.Net.ChoiceRequest.Kind.SelectHandCards,
                SourceUid = t.Source?.UID,
                Prompt = "请选择要放置进场的一张角色或附属牌",
                ForceChoice = true,
                NumberMin = 1,
                NumberMax = 1,
            };
            foreach (var c in hand)
            {
                pick.OptionUids.Add(c.UID);
                var refr = global::ZoneManager.ProjectCard(c, c.CurrentZone, playerId);
                if (refr != null) pick.OptionCardRefs.Add(refr);
                pick.OptionLabels.Add(c.PlayerTemplate?.CardName ?? c.UID);
            }

            Script.Net.ChoiceResult pres = null;
            try { pres = await AskAsync(playerId, pick, t.EffectDataRef?.EffectId); }
            catch (System.Exception ex)
            {
                GD.PrintErr($"[Trigger] ⚠ DQ029 选手牌异常：{ex.GetType().Name}: {ex.Message}（该玩家跳过）");
            }
            CardInstance chosen = null;
            if (pres != null && !pres.Cancelled)
            {
                string uid = (pres.SelectedUids != null && pres.SelectedUids.Count > 0)
                    ? pres.SelectedUids[0] : pres.SelectedUid;
                if (!string.IsNullOrEmpty(uid))
                    chosen = hand.Find(c => string.Equals(c.UID, uid, System.StringComparison.Ordinal));
            }
            if (chosen == null)
            {
                GD.Print($"[Trigger] DQ029：玩家{playerId} 未选出手牌（取消/非法）→ 跳过");
                continue;
            }
            // 接受手牌选择即锁定；后面还要等落点，不能让新身份覆盖原始版本。
            int chosenVersion = chosen.VersionId;

            // ③ 按该牌的合法目标选目标（角色→地区；附属→卡/地区）
            var options = ee.CollectFreePlaceTargets(chosen, out bool isCharacter);
            if (options.Count == 0)
            {
                GD.Print($"[Trigger] DQ029：{chosen.PlayerTemplate?.CardName} 无合法落点 → 该玩家跳过");
                continue;
            }
            var askTarget = new Script.Net.ChoiceRequest
            {
                PlayerId = playerId,
                RequestKind = Script.Net.ChoiceRequest.Kind.SelectTarget,
                SourceUid = t.Source?.UID,
                Prompt = isCharacter
                    ? $"请为「{chosen.PlayerTemplate?.CardName}」选择放置的地区"
                    : $"请为「{chosen.PlayerTemplate?.CardName}」选择结附目标（卡或地区）",
                ForceChoice = true,
                OptionUids = options,
            };
            foreach (var uid in options)
            {
                if (ee.IsLiveAreaUid(uid))
                {
                    askTarget.OptionLabels.Add($"地区 {_areaManager?.GetSlotIndex(uid) ?? 0}");
                    continue;
                }
                var c = _cardManager?.GetInstance(uid);
                if (c != null)
                {
                    var refr = global::ZoneManager.ProjectCard(c, c.CurrentZone, c.OwnerId);
                    if (refr != null) askTarget.OptionCardRefs.Add(refr);
                    askTarget.OptionLabels.Add(c.PlayerTemplate?.CardName ?? uid);
                }
                else askTarget.OptionLabels.Add(uid);
            }

            Script.Net.ChoiceResult tres = null;
            try { tres = await AskAsync(playerId, askTarget, t.EffectDataRef?.EffectId); }
            catch (System.Exception ex)
            {
                GD.PrintErr($"[Trigger] ⚠ DQ029 选目标异常：{ex.Message}（该玩家跳过）");
            }
            string picked = tres != null && !tres.Cancelled ? tres.SelectedUid : null;
            if (string.IsNullOrEmpty(picked) || !options.Contains(picked))
            {
                GD.Print($"[Trigger] DQ029：玩家{playerId} 未选定合法目标 → 该玩家跳过");
                continue;
            }

            // ④ 保存选手牌时的版本；落点窗口期间变版也由结算门禁逐条跳过。
            var rec = new Script.Game.Entities.StackFreePlace
            {
                PlayerId = playerId,
                HandCardUid = chosen.UID,
                HandCardVersionId = chosenVersion,
            };
            if (isCharacter || ee.IsLiveAreaUid(picked))
            {
                // 角色放置 / 附属结附**地区**：留地区 UID（地区实例也是 CardInstance，
                // 故用 `IsLiveAreaUid` 而不是 `GetInstance != null` 区分"卡 / 地区"）。
                rec.AreaUid = picked;
            }
            else
            {
                var host = _cardManager?.GetInstance(picked);
                rec.HostCardUid = picked;
                rec.HostVersionId = host?.VersionId ?? -1;
            }
            t.FreePlaceChoices.Add(rec);
            GD.Print($"[Trigger] DQ029：玩家{playerId} 锁定放置 {chosen.PlayerTemplate?.CardName}" +
                     $"（手牌编号={rec.HandCardVersionId}）→ " +
                     (string.IsNullOrEmpty(rec.AreaUid)
                        ? $"结附于卡 {rec.HostCardUid}（编号={rec.HostVersionId}）"
                        : $"目标地区 {rec.AreaUid}"));
        }
        GD.Print($"[Trigger] DQ029：入堆叠前共 {t.FreePlaceChoices.Count} 位玩家锁定放置目标");
    }

    /// <summary>【DQ029】该效果（按选定模式）是否含"每位玩家从手中免费放置"动作。</summary>
    private static bool HasFreePlaceAction(Script.Data.Effects.EffectData data, int modeIndex)
    {
        if (data == null) return false;
        var actions = data.ActionsFor(modeIndex);
        if (actions == null) return false;
        foreach (var a in actions)
            if (a != null && a.Verb == Script.Data.Effects.ActionVerb.EachPlayerFreePlaceFromHand) return true;
        return false;
    }

    /// <summary>网络化触发入栈：逐个 await 选模式/选目标（若需），随后入栈。</summary>
    private async System.Threading.Tasks.Task EnsureTargetThenPushAsync(Script.Data.Effects.StackEffectInstance t)
    {
        if (TriggerTurnLimitReachedOnPush(t)) return;
        // 【K16·触发版】模式选择先于目标选择（模式可能决定目标声明）；放弃 → 不入堆叠。
        if (!await EnsureTriggerModeAsync(t)) return;
        // 【2026-10-29·JC105 用户口径·"付不起就不问"】**先**判定可选费用是否付得起，再问目标：
        // 否则玩家会先被弹"选择目标"窗、选完才发现该触发被静默丢弃（实测 JC105：选完目标后无任何下文）。
        {
            int payCostEarly = QuoteOptionalTriggerCost(t);
            if (payCostEarly > 0)
            {
                int payerEarly = TriggerChooserSeat(t);
                if (!CanPayOptionalTriggerCost(payerEarly, payCostEarly, t)) return;
            }
        }
        // 【DQ029·2026-11-04 用户口径】**取目标效果**：目标必须在**入堆叠之前**选定（对手据此响应），
        // 结算只负责落地。原先在结算期弹窗选牌/选目标 ⇒ 违反"目标入堆叠时锁定"的通用口径。
        var coreActions = t.EffectDataRef?.ActionsFor(t.ModeIndex);
        int chooserSeat = TriggerChooserSeat(t);
        if (NeedsBq045CoreTargets(chooserSeat, coreActions))
        {
            t.CoreTargetDeclaration = await CollectCoreTargetsAtDeclarationAsync(chooserSeat, t.Source, coreActions);
            if (t.CoreTargetDeclaration == null) return;
        }
        await CollectFreePlaceChoicesAsync(t);
        // 【BH019·触发多目标槽】声明 `TargetSlots` 的触发效果（如「至多两个目标本方吸血鬼角色饮血1」）：
        // 在入堆叠前经 `FieldMultiPick` 一次选定各槽并锁定各自版本号；允许 0 目标时空选择合法入栈。
        if (Script.Manager.MultiTargetSlots.IsMultiTarget(t.EffectDataRef) && t.SelectedTargetUids == null)
        {
            var multiEff = t.EffectDataRef;
            int chooser = TriggerChooserSeat(t);
            if (HasPileAndFieldTriggerTargets(multiEff))
            {
                if (await CollectTriggeredCardSlotsAsync(t, chooser)) await EnsureOptionalPayThenPushAsync(t);
                return;
            }
            var plan = Script.Manager.MultiTargetSlots.FieldPickPlan.Build(multiEff, t.Source, chooser,
                _zoneManager, _cardManager, _playerManager, _areaManager);
            int minCards = multiEff.MinChosenSlots;
            int maxCards = plan?.MaxCards ?? multiEff.TargetSlots.Count;
            var allCardCands = CollectTriggerMultiSlotCards(multiEff, t.Source, chooser);
            if (allCardCands.Count < minCards)
            {
                GD.Print($"[Trigger] {t.DisplayName} 多目标槽合法候选不足（{allCardCands.Count} < {minCards}），跳过入栈");
                return;
            }
            var chosenUids = new List<string>();
            var chosenVersions = new List<int>();
            if (allCardCands.Count > 0 && maxCards > 0)
            {
                var multiReq = new Script.Net.ChoiceRequest
                {
                    PlayerId = chooser,
                    RequestKind = Script.Net.ChoiceRequest.Kind.FieldMultiPick,
                    SourceUid = t.Source?.UID,
                    Prompt = $"请为 {t.DisplayName} 选择目标（至多 {System.Math.Min(maxCards, allCardCands.Count)} 个）",
                    MultiCardLabel = plan?.CardLabel ?? "目标",
                    MultiMaxCards = System.Math.Min(maxCards, allCardCands.Count),
                    MultiMinCards = minCards,
                    MultiMaxAreas = 0,
                    MultiAreaRequired = false,
                    ForceChoice = minCards > 0,
                };
                var candMap = new Dictionary<string, CardInstance>(System.StringComparer.Ordinal);
                foreach (var c in allCardCands)
                {
                    if (c == null || candMap.ContainsKey(c.UID)) continue;
                    candMap[c.UID] = c;
                    multiReq.OptionUids.Add(c.UID);
                    var refr = global::ZoneManager.ProjectCard(c, c.CurrentZone, chooser);
                    if (refr != null) multiReq.OptionCardRefs.Add(refr);
                    multiReq.OptionLabels.Add(c.PlayerTemplate?.CardName ?? c.UID);
                }
                var multiRes = await AskAsync(chooser, multiReq, multiEff.EffectId);
                if (multiRes == null || multiRes.Cancelled)
                {
                    if (minCards > 0)
                    {
                        GD.Print($"[Trigger] {t.DisplayName} 玩家取消多目标选择，跳过入栈");
                        return;
                    }
                }
                else
                {
                    var rawPicked = multiRes.SelectedUids ?? new List<string>();
                    if (rawPicked.Count == 0 && !string.IsNullOrEmpty(multiRes.SelectedUid))
                        rawPicked = new List<string> { multiRes.SelectedUid };
                    var seenUid = new HashSet<string>(System.StringComparer.Ordinal);
                    foreach (var uid in rawPicked)
                    {
                        if (chosenUids.Count >= multiReq.MultiMaxCards) break;
                        if (string.IsNullOrEmpty(uid) || !seenUid.Add(uid)) continue;
                        if (!candMap.TryGetValue(uid, out var inst)) continue;
                        chosenUids.Add(uid);
                        chosenVersions.Add(inst.VersionId);
                    }
                    if (chosenUids.Count < minCards)
                    {
                        GD.Print($"[Trigger] {t.DisplayName} 多目标回包数量不足（{chosenUids.Count} < {minCards}），跳过入栈");
                        return;
                    }
                }
            }
            t.SelectedTargetUids = chosenUids;
            t.SelectedTargetVersions = chosenVersions;
            await EnsureOptionalPayThenPushAsync(t);
            return;
        }
        if (NeedSelectAnyTarget(t) && string.IsNullOrEmpty(t.SelectedTargetUid))
        {
            // 【K24·玩家目标】触发路径的玩家目标：经网关下发独立选择请求（`Kind.SelectPlayer`）。
            var pSpec = t.EffectiveTarget;   // 【XQ 批I】模式分支取模式内目标
            if (PlayerTargetPool.IsPlayerSpec(pSpec))
            {
                int chooser = TriggerChooserSeat(t);
                var pCandidates = PlayerTargetPool.Collect(pSpec, chooser, PlayerManagerRef);
                if (pCandidates.Count == 0)
                {
                    GD.Print($"[Trigger] {t.DisplayName} 无合法目标玩家，跳过入栈");
                    return;
                }
                var pReq = new Script.Net.ChoiceRequest
                {
                    PlayerId = chooser,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectPlayer,
                    SourceUid = t.Source?.UID,
                    Prompt = $"请为 {t.DisplayName} 选择目标玩家",
                    OptionPlayerIds = new List<int>(pCandidates),
                    ForceChoice = true,   // 对齐卡目标：选目标不可取消，必须选一个
                };
                var pRes = await AskAsync(chooser, pReq, t.EffectDataRef?.EffectId);
                if (pRes == null || pRes.Cancelled || pRes.SelectedPlayerId <= 0)
                {
                    GD.Print($"[Trigger] {t.DisplayName} 玩家取消/未选目标玩家，跳过入栈");
                    return;
                }
                t.SelectedPlayerId = pRes.SelectedPlayerId;
                await EnsureOptionalPayThenPushAsync(t);
                return;
            }

            var valid = GetValidTargetUidsForTrigger(t);
            if (valid.Count == 0)
            {
                // 【D10 WM057·2026-11-28】与单机孪生同口径：`TargetSpec.Optional` 的空候选＝合法局面
                if ((t.EffectiveTarget ?? t.EffectDataRef?.Target)?.AllowsEmptyTarget == true)
                {
                    t.OptionalTargetSkipped = true;
                    GD.Print($"[Trigger] {t.DisplayName} 可选目标无候选 → 按『没有选择目标』照常入栈（只跳过无目标的后段）");
                    await EnsureOptionalPayThenPushAsync(t);
                    return;
                }
                GD.Print($"[Trigger] {t.DisplayName} 无合法目标，跳过入栈");
                return;
            }

            // 推送目标：本次触发"由谁做选择"——与堆叠箭头着色同源（`TriggerChooserSeat`）。
            int controller = TriggerChooserSeat(t);
            // 【K14】墓地/手牌目标：这些卡没有场上 CardUI，"场上点选"窗口点不到 →
            // 改用 `SelectZoneCard`（客户端走通用决策面板的按钮式选卡；候选随 OptionCardRefs 下发以便渲染卡名）。
            // 【2026-09 修复·JC043②】附属/封印/秘社**有场上卡 UI**（`_cardUIMap` 里能命中、可高亮）
            // ⇒ 走 `SelectTarget`（客户端 `OpenOnlineTargetSelectionWindow`：场上高亮 + 点击），不再走列表窗。
            var spec = t.EffectiveTarget;   // 【XQ 批I】模式分支取模式内目标
            bool zonePile = TargetZonePool.IsZonePileSpec(spec) && !TargetZonePool.IsFieldVisibleSpec(spec);
            var req = new Script.Net.ChoiceRequest
            {
                PlayerId = controller,
                RequestKind = zonePile
                    ? Script.Net.ChoiceRequest.Kind.SelectZoneCard
                    : Script.Net.ChoiceRequest.Kind.SelectTarget,
                SourceUid = t.Source?.UID,
                OptionUids = valid,
                SourceEffectId = t.EffectDataRef?.EffectId,
                Prompt = zonePile
                    ? $"请选择{TargetZonePool.DescribeZone(spec.Kind)}中的目标牌"
                    : $"请为 {t.DisplayName} 选择目标",
                ForceChoice = true,   // 对齐单机 TargetSelectionWindow：选目标不可取消/点窗外关闭，必须选一个
            };
            if (zonePile)
            {
                foreach (var uid in valid)
                {
                    var inst = _cardManager?.GetInstance(uid);
                    if (inst != null)
                        req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(inst, inst.CurrentZone, inst.OwnerId));
                    // 【P2·联机可读性】显示名随请求下发（墓地/手牌等区域牌堆在客户端是隐藏占位）
                    req.OptionLabels.Add(inst?.PlayerTemplate?.CardName ?? uid);
                }
            }
            if (!zonePile)
            {
                // 秘密计划在对手快照里只有稳定的卡背占位。
                req.OptionUids = valid.ConvertAll(uid =>
                {
                    var card = _cardManager?.GetInstance(uid);
                    if (card?.IsPlanFaceDown != true) return uid;
                    var reference = ZoneManager.ProjectCard(card, CardZone.AttachedZone, -1);
                    return Script.Net.SnapshotFilter.IsHiddenFor(reference, controller)
                        ? Script.Net.SnapshotFilter.MakeHiddenRef(reference, 0).Uid : uid;
                });
            }
            var result = await AskAsync(controller, req, t.EffectDataRef?.EffectId);
            if (result == null || result.Cancelled || string.IsNullOrEmpty(result.SelectedUid))
            {
                // 【D10 WM057·2026-11-28】可选目标被取消＝跳过该段，触发本体照常入栈
                if ((t.EffectiveTarget ?? t.EffectDataRef?.Target)?.Optional == true)
                {
                    t.OptionalTargetSkipped = true;
                    GD.Print($"[Trigger] {t.DisplayName} 玩家跳过可选目标 → 照常入栈（只跳过无目标的后段）");
                    await EnsureOptionalPayThenPushAsync(t);
                    return;
                }
                GD.Print($"[Trigger] {t.DisplayName} 玩家取消/未选目标，跳过入栈");
                return;
            }
            // 【P2·联机权威复检】回包必须是"服务端本次下发的候选之一"（`valid` 由 `GetValidTargetUidsForTrigger`
            // 权威计算）。原先直接采信回包 UID ⇒ 客户端可指定任意卡作为触发目标（越权）。
            int picked = req.OptionUids.IndexOf(result.SelectedUid);
            if (picked < 0)
            {
                GD.Print($"[Trigger] {t.DisplayName} 的目标回包不在候选内，跳过入栈");
                return;
            }
            string selectedUid = valid[picked];
            if (!GetValidTargetUidsForTrigger(t).Contains(selectedUid)) return;
            CaptureSelectedTriggerTarget(t, selectedUid);
            await EnsureOptionalPayThenPushAsync(t);
            return;
        }

        await EnsureOptionalPayThenPushAsync(t);
    }

    /// <summary>计算"需要选目标"触发的合法候选 UID（同步/异步选目标共用，单一真相源）。</summary>
    private List<string> GetValidTargetUidsForTrigger(Script.Data.Effects.StackEffectInstance t)
    {
        if (t == null) return new List<string>();
        if (t.IsAreaTarget && t.Source != null)
        {
            if (t.EffectDataRef?.Actions.Any(action => action?.Verb == ActionVerb.TransformAttachmentIntoArea) == true)
                return _areaManager?.GetOrderedAreaUids().Where(uid => EE?.CanEnterAreaAsAlternateForm(t.Source, uid) == true)
                    .ToList() ?? new List<string>();
            if (t.EffectDataRef is { } data
                && (data.AreaTargetDestroyedOnly || data.AreaTargetAdjacentOnly
                    || data.AreaTargetExcludesCardArea
                    || !string.IsNullOrWhiteSpace(data.AreaTargetSubCategory)
                    || !string.IsNullOrWhiteSpace(data.PlayAreaSubCategory)))
            {
                // 地区选择的上下文事件卡可以只是触发条件。只有明确处理事件卡的效果才以它的地区为准。
                CardInstance excludeRef = t.Source;
                if (data.AreaTargetExcludesCardArea && data.TargetIsEventCard && !string.IsNullOrEmpty(t.TargetCardUid))
                    excludeRef = _cardManager?.GetInstance(t.TargetCardUid) ?? t.Source;
                return EE?.GetLegalAreaTargets(t.Source, t.EffectDataRef, excludeRef) ?? new List<string>();
            }
            // 【地区卡批次2·2026-11·DQ009 死者之城】地区目标的候选以 **AreaManager 当前注册的地区**为准：
            // 赢取触发是流程第5步，被赢取槽位已经换成了**新地区实例（新 UID）**，而 `_combatAreaUids`
            // 是开局写入的旧 UID 快照 ⇒ 拿旧 UID 去比对会"排除不掉、也匹配不上"。
            // 普通地区目标允许选来源所在地区。机动仍排除来源所在地区，显式排除走上面的共享筛选。
            bool excludeOwnArea = t.EffectDataRef?.Timing == Script.Data.Effects.EffectTiming.ManeuverTrigger;
            var live = _areaManager?.GetOrderedAreaUids();
            if (live != null && live.Count > 0)
            {
                var res = new List<string>();
                string own = excludeOwnArea ? (t.Source.ZoneDetailId ?? "") : "";
                foreach (var a in live)
                    if (!string.IsNullOrEmpty(a) && (!excludeOwnArea || a != own)) res.Add(a);
                if (res.Count > 0) return res;
            }
            return GetOtherCombatAreaUids(excludeOwnArea ? t.Source.ZoneDetailId : null);
        }
        if (t.Source != null)
            return GetLocalZoneTargets(t);
        return new List<string>();
    }

    /// <summary>按列表顺序逐个触发：需目标且未选的先弹选目标窗口，选完再入栈；处理完所有后调用 onAllDone(consumed)。
    /// consumed ＝ 本轮**已了结**的触发（已入堆叠 / 无合法目标而跳过 / 模式或支付被否定而放弃）；
    /// **玩家在取目标时取消的触发不在其中**（＝不入堆叠，但保留在触发排序窗口，玩家可重新处理）。
    /// 调用方据此只从排序窗口移除已了结的条目（见 ITriggerView.RemoveOrderEntries）。</summary>
    private void PushOrderedTriggers(List<Script.Data.Effects.StackEffectInstance> list, int index,
        System.Action<List<Script.Data.Effects.StackEffectInstance>> onAllDone)
    {
        var consumed = new List<Script.Data.Effects.StackEffectInstance>();
        void Step(int i)
        {
            if (list == null || i >= list.Count)
            {
                onAllDone?.Invoke(consumed);
                return;
            }
            var t = list[i];
            // 模式选择（若有）先于目标选择；**否定 → 该触发不入堆叠（已了结）**，流程继续到下一个触发。
            if (TriggerTurnLimitReachedOnPush(t))
            {
                consumed.Add(t);
                Step(i + 1);
                return;
            }
            EnsureTriggerModeThenPush(t,
                onReady: () => EnsureTargetThenPush(t,
                    onPushed: () => { consumed.Add(t); Step(i + 1); },
                    onCancelled: () => Step(i + 1)),          // 取目标取消：不入堆叠、留在排序窗口
                onSkip: () => { consumed.Add(t); Step(i + 1); });
        }
        Step(index);
    }

    /// <summary>
    /// 【K16·模式分支·触发版】触发类"选择一项"（`EffectData.Modes`）的**入堆叠前**模式选择（单机）。
    /// 口径（用户 2026-09，§7.4b A5）：**入堆叠时选定**（与 K16 卡牌模式"打出时选定、入堆叠不可更改"、
    /// K15 激活"目标地区入堆叠时锁定"同一口径），**不是结算时**才问。
    /// · 效果未声明 `Modes` / 已选定（`ModeIndex >= 0`）→ 直接续算，行为完全不变；
    /// · 网关在场 → 见 `EnsureTriggerModeAsync`（`Kind.SelectEffectMode`，回包写入 `t.ModeIndex`）；
    /// · **无 UI（headless/测试/异常装配）→ 确定性兜底第一个模式**（与"卡目标缺省取第一个候选"同口径），
    ///   并打警告日志（不静默：日志可追溯）。
    /// </summary>
    /// <param name="onReady">模式已选定（或本效果无模式）→ 续算（进入取目标/入堆叠）。</param>
    /// <param name="onSkip">玩家取消选择 → **不入堆叠**，但整体流程继续（调 onSkip 推进下一个触发）。</param>
    private void EnsureTriggerModeThenPush(Script.Data.Effects.StackEffectInstance t,
        System.Action onReady, System.Action onSkip)
    {
        var data = t?.EffectDataRef;
        if (data?.Modes == null || data.Modes.Count == 0 || t.ModeIndex >= 0)
        {
            onReady?.Invoke();
            return;
        }
        t.ModeIndex = 0;
        GD.PrintErr($"[Trigger] ⚠ 无网关 → {t.DisplayName}（玩家{TriggerChooserSeat(t)}）的『选择一项』按确定性兜底取模式 1/{data.Modes.Count}：{data.Modes[0]?.Label}");
        onReady?.Invoke();
    }

    /// <summary>
    /// 【K24·玩家目标】触发路径的玩家目标选择（单机）：候选＝`PlayerTargetPool.Collect`
    /// （"任意/本方/对手"限制），经网关 `Kind.SelectPlayer` 独立下发。
    /// **无 UI 时确定性兜底**取第一个候选（与卡目标既有口径一致，供测试/headless）；
    /// 取消 / 无候选 → 该触发**不入堆叠**（绝不静默代选）。
    /// </summary>
    private void EnsurePlayerTargetThenPush(Script.Data.Effects.StackEffectInstance t, System.Action onPushed,
        System.Action onCancelled = null)
    {
        var spec = t.EffectDataRef?.Target;
        int chooser = TriggerChooserSeat(t);
        var candidates = PlayerTargetPool.Collect(spec, chooser, PlayerManagerRef);
        if (candidates.Count == 0)
        {
            GD.Print($"[Trigger] {t.DisplayName} 无合法目标玩家，跳过入栈");
            onPushed?.Invoke();
            return;
        }
        GD.Print($"[Trigger] {t.DisplayName} 需选目标玩家但无网关 → 取第一个候选（确定性兜底：玩家{candidates[0]}）");
        t.SelectedPlayerId = candidates[0];
        EnsureOptionalPayThenPush(t, onPushed);
    }

    /// <summary>确保触发已选定目标后压入堆叠。需目标且未选时，先通过 Arena 弹选目标窗口收集目标。
    /// 【2026-10·触发窗口改造】`onCancelled`：玩家在取目标环节主动取消 ⇒ **该触发不入堆叠**，
    /// 但保留在触发排序窗口（由调用方决定是否收录进 consumed）；未传时退化为"onPushed 继续"的行为不变。</summary>
    private void EnsureTargetThenPush(Script.Data.Effects.StackEffectInstance t, System.Action onPushed,
        System.Action onCancelled = null)
    {
        // 【2026-10-29·JC105】"付不起就不问"：可选费用付不起 ⇒ 先返回（不弹选目标窗），按"不支付"处理。
        {
            int payCostEarly = QuoteOptionalTriggerCost(t);
            if (payCostEarly > 0)
            {
                int payerEarly = TriggerChooserSeat(t);
                if (!CanPayOptionalTriggerCost(payerEarly, payCostEarly, t)) { onPushed?.Invoke(); return; }
            }
        }
        if (!HasGateway && t != null)
            t.CoreTargetDeclaration = CollectCoreTargetsAtDeclarationAsync(TriggerChooserSeat(t), t.Source,
                t.EffectDataRef?.ActionsFor(t.ModeIndex)).GetAwaiter().GetResult();
        if (Script.Manager.MultiTargetSlots.IsMultiTarget(t?.EffectDataRef) && t.SelectedTargetUids == null)
        {
            var multiEff = t.EffectDataRef;
            int chooser = TriggerChooserSeat(t);
            if (HasPileAndFieldTriggerTargets(multiEff))
            {
                if (CollectTriggeredCardSlotsAsync(t, chooser, askPlayer: false).GetAwaiter().GetResult())
                    EnsureOptionalPayThenPush(t, onPushed);
                else onPushed?.Invoke();
                return;
            }
            var plan = Script.Manager.MultiTargetSlots.FieldPickPlan.Build(multiEff, t.Source, chooser,
                _zoneManager, _cardManager, _playerManager, _areaManager);
            var allCardCands = CollectTriggerMultiSlotCards(multiEff, t.Source, chooser);
            int minCards = multiEff.MinChosenSlots;
            int maxCards = plan?.MaxCards ?? multiEff.TargetSlots.Count;
            if (allCardCands.Count < minCards)
            {
                GD.Print($"[Trigger] {t.DisplayName} 多目标槽合法候选不足（{allCardCands.Count} < {minCards}），跳过入栈");
                onPushed?.Invoke();
                return;
            }
            var chosenUids = new List<string>();
            var chosenVersions = new List<int>();
            int take = System.Math.Min(maxCards, allCardCands.Count);
            for (int i = 0; i < take; i++)
            {
                var c = allCardCands[i];
                if (c == null || chosenUids.Contains(c.UID)) continue;
                chosenUids.Add(c.UID);
                chosenVersions.Add(c.VersionId);
            }
            t.SelectedTargetUids = chosenUids;
            t.SelectedTargetVersions = chosenVersions;
            EnsureOptionalPayThenPush(t, onPushed);
            return;
        }
        if (NeedSelectAnyTarget(t) && string.IsNullOrEmpty(t.SelectedTargetUid))
        {
            // 【K24·玩家目标】以**玩家**为目标的触发：候选不是卡 UID，必须在入堆叠前经"独立选择窗口"
            // 就地选定（目标与卡目标同口径＝入堆叠时锁定）。此处**先于**卡目标流程判定。
            var pSpec = t.EffectiveTarget;   // 【XQ 批I】模式分支取模式内目标
            if (PlayerTargetPool.IsPlayerSpec(pSpec))
            {
                EnsurePlayerTargetThenPush(t, onPushed, onCancelled);
                return;
            }

            List<string> valid = GetValidTargetUidsForTrigger(t);
            if (valid.Count == 0)
            {
                // 【D10 WM057·2026-11-28】`TargetSpec.Optional`（卡文「然后你**可以**检视目标…」）：
                // 一个候选都没有 ⇒ **不是**"这条触发不成立"，而是"可选段什么都不做" ⇒ 照常入栈，
                // 前面不依赖目标的动作（WM057 的「遏制1」）必须照常兑现。
                // 旧实现无条件 `onPushed`（＝整条不入栈）⇒ 空池时连遏制也一起丢了（复核 D10）。
                if ((t.EffectiveTarget ?? t.EffectDataRef?.Target)?.AllowsEmptyTarget == true)
                {
                    t.OptionalTargetSkipped = true;
                    GD.Print($"[Trigger] {t.DisplayName} 可选目标无候选 → 按『没有选择目标』照常入栈（只跳过无目标的后段）");
                    EnsureOptionalPayThenPush(t, onPushed);
                    return;
                }
                GD.Print($"[Trigger] {t.DisplayName} 无合法目标，跳过入栈");
                onPushed?.Invoke();
                return;
            }

            // 【K14】墓地/手牌目标：这些卡**没有场上的 CardUI**，"点选场上卡"的窗口点不到，
            // 故联机侧走 `Kind.SelectZoneCard`（按钮式列出候选卡名，任何区域的卡都能选）。
            // 【2026-09 修复·JC043② 用户口径】**附属/封印/秘社有场上卡 UI**（渲染在宿主/秘社群旁）⇒
            // 这几类不再走列表窗，改走"场上高亮 + 点击"（用户实测："选目标弹出了选择窗 UI，
            // 应该是选择**场上的高亮卡**"）；只有墓地/手牌/资产区这类真正没有场上 UI 的才用列表窗。
            var spec = t.EffectDataRef?.Target;
            if (TargetZonePool.IsZonePileSpec(spec) && !TargetZonePool.IsFieldVisibleSpec(spec))
            {
                GD.Print($"[Trigger] {t.DisplayName} 区域牌堆目标（{spec.Kind}）但无网关 → 取第一个候选（确定性兜底）");
                CaptureSelectedTriggerTarget(t, valid[0]);
                EnsureOptionalPayThenPush(t, onPushed);
                return;
            }

            if (_view != null)
            {
                // 新系统地区目标（机动 ManeuverTrigger）：直接取"所有其他争夺区"作为候选。
                // 旧 TriggerEffectCollector 已随旧系统迁移删除，普通反应触发（如 XG01 抽牌）不进此分支
                // （其 RequiresTarget 为 false，见 StackEffectInstance）。
                // 候选计算与异步选目标共用 GetValidTargetUidsForTrigger（单一真相源）。
                _view.RequestTargetSelection(t, valid, (uid) =>
                {
                    // 【2026-10·触发窗口改造】空 UID ＝ 玩家在选目标窗点了「取消」⇒ 不入堆叠、留在排序窗口。
                    // 【D10 WM057·2026-11-28】例外：`TargetSpec.Optional` 的**就是**"可以放弃这一段"，
                    // 取消＝跳过该可选段，触发本体照常入栈。
                    if (string.IsNullOrEmpty(uid))
                    {
                        if ((t.EffectiveTarget ?? t.EffectDataRef?.Target)?.Optional == true)
                        {
                            t.OptionalTargetSkipped = true;
                            GD.Print($"[Trigger] {t.DisplayName} 玩家跳过可选目标 → 照常入栈（只跳过无目标的后段）");
                            EnsureOptionalPayThenPush(t, onPushed);
                            return;
                        }
                        onCancelled?.Invoke();
                        return;
                    }
                    CaptureSelectedTriggerTarget(t, uid);
                    EnsureOptionalPayThenPush(t, onPushed);
                });
                return;
            }

            // 无视图：确定性兜底取第一个候选
            GD.Print($"[Trigger] {t.DisplayName} 需选目标但无视图 → 取第一个候选（确定性兜底）");
            CaptureSelectedTriggerTarget(t, valid[0]);
            EnsureOptionalPayThenPush(t, onPushed);
        }
        else
        {
            EnsureOptionalPayThenPush(t, onPushed);
        }
    }

    /// <summary>联机"是否支付 N"两按钮的哨兵候选 UID（`Kind.ForceChoice` 的 `OptionUids` ↔ 回包 `SelectedUid`）。</summary>
    private const string OptionalPayYesUid = "__optpay_yes";
    private const string OptionalPayNoUid = "__optpay_no";

    /// <summary>
    /// 【K11·触发版·2026-09 用户口径 JC061】触发**入堆叠前**的**可选固定费用**（`EffectData.OptionalPayCost`），
    /// **单机**路径。语义：
    ///  · 未声明（≤0）→ 直接入堆叠（既有行为完全不变）；
    ///  · 已声明但**费用不足** → **不弹窗**，直接按"不支付"处理（该触发不入堆叠；绝不替玩家花钱）；
    ///  · 网关在场 → `Kind.ForceChoice` 哨兵哨兵二选一（**只有"支付N / 不支付"两个按钮**，不出现数值输入框）；
    ///  · **无 UI（headless/测试/异常装配）→ 确定性兜底＝不支付**（与 K11 `PayOptional` 既有兜底同口径）。
    ///
    /// 位置纪律：本门禁**紧邻 `PushTriggerToStack`**（＝"**先选完目标、再问支付**"）：选目标阶段取消时
    /// **不会白扣费**；这与"发动代价在入堆叠之前付清、不在堆叠里结算、不可被响应"的既有口径一致
    /// （对比 `EffectData.SacrificeCost` / `CounterCost` / `CardCost`）。
    /// </summary>
    private void EnsureOptionalPayThenPush(Script.Data.Effects.StackEffectInstance t, System.Action onPushed)
    {
        int amount = QuoteOptionalTriggerCost(t);
        string confirm = t?.EffectDataRef?.ConfirmPrompt ?? "";
        if (amount <= 0 && string.IsNullOrEmpty(confirm)) { PushTriggerToStack(t); onPushed?.Invoke(); return; }

        int payer = TriggerChooserSeat(t);
        if (amount > 0 && !CanPayOptionalTriggerCost(payer, amount, t)) { onPushed?.Invoke(); return; }

        GD.Print(amount > 0
                ? $"[Trigger] 💰 {t.DisplayName} 声明了可选费用 {amount} 但无网关 → 按『不支付』处理（不入堆叠）"
                : $"[Trigger] ❔ {t.DisplayName} 声明了是/否确认但无网关 → 按『否』处理（不入堆叠）");
        onPushed?.Invoke();
    }

    /// <summary>
    /// （联机孪生）见 <see cref="EnsureOptionalPayThenPush"/>：经网关下发"**是否支付 N**"两按钮列表。
    /// 复用 `ChoiceRequest.Kind.ForceChoice`（`BuildOptions`：每个候选一个按钮，且**对 ForceChoice 不追加
    /// "取消"按钮** ⇒ 严格只有两个选项；放弃整条效果由更上层的**触发排序窗**负责，不做第三个按钮）。
    /// 回包非哨兵/取消/超时/异常 → 一律按"**不支付**"处理（fail-closed，绝不替玩家花钱）。
    /// </summary>
    private async System.Threading.Tasks.Task EnsureOptionalPayThenPushAsync(Script.Data.Effects.StackEffectInstance t)
    {
        int amount = QuoteOptionalTriggerCost(t);
        string confirm = t?.EffectDataRef?.ConfirmPrompt ?? "";
        if (amount <= 0 && string.IsNullOrEmpty(confirm)) { PushTriggerToStack(t); return; }

        int payer = TriggerChooserSeat(t);
        if (amount > 0 && !CanPayOptionalTriggerCost(payer, amount, t)) return;
        if (!HasGateway)
        {
            GD.Print(amount > 0
                    ? $"[Trigger] 💰 {t.DisplayName} 声明了可选费用 {amount} 但无网关 → 按『不支付』处理（不入堆叠）"
                    : $"[Trigger] ❔ {t.DisplayName} 声明了是/否确认但无网关 → 按『否』处理（不入堆叠）");
            return;
        }

        bool pay = false;
        string currency = t.EffectDataRef.OptionalPayUsesRenown ? " 名誉点" : "";
        try
        {
            var req = new Script.Net.ChoiceRequest
            {
                PlayerId = payer,
                RequestKind = Script.Net.ChoiceRequest.Kind.ForceChoice,
                SourceUid = t.Source?.UID,
                Prompt = amount > 0 ? $"{t.DisplayName}：是否支付 {amount}{currency}？" : confirm,
                ForceChoice = true,   // ForceChoice 面板不提供"取消"按钮 ⇒ 严格只有两个选项
            };
            req.OptionUids.Add(OptionalPayYesUid);
            req.OptionLabels.Add(amount > 0 ? $"支付 {amount}{currency}" : "是");
            req.OptionUids.Add(OptionalPayNoUid);
            req.OptionLabels.Add(amount > 0 ? "不支付" : "否");
            var res = await AskAsync(payer, req, t?.EffectDataRef?.EffectId);
            if (res != null && !res.Cancelled
                && res.SelectedUid != OptionalPayYesUid && res.SelectedUid != OptionalPayNoUid)
            {
                // 【A49·权威复检】回包必须是本次下发的候选项之一
                GD.PrintErr($"[Trigger] ⛔ {t.DisplayName} 可选费用回包 {res.SelectedUid} 不在本次候选中 → 按『不支付』处理（fail-closed）");
                pay = false;
            }
            else
            {
                pay = res != null && !res.Cancelled && res.SelectedUid == OptionalPayYesUid;
            }
        }
        catch (System.Exception ex)
        {
            GD.PrintErr($"[Trigger] ⚠ {t.DisplayName} 可选费用询问异常：{ex.GetType().Name}: {ex.Message} → 按『不支付』处理");
            pay = false;
        }

        if (!pay)
            {
                GD.Print(amount > 0
                    ? $"[Trigger] 💰 {t.DisplayName} 选择不支付 {amount} → 该触发不入堆叠（整条效果不结算）"
                    : $"[Trigger] ❔ {t.DisplayName} 选择『否』→ 该触发不入堆叠（效果不结算）");
                return;
            }
        if (amount != QuoteOptionalTriggerCost(t) || amount > 0 && !SpendOptionalTriggerCost(payer, amount, t)) return;
        PushTriggerToStack(t);
    }

    private int QuoteOptionalTriggerCost(StackEffectInstance trigger)
    {
        var effect = trigger?.EffectDataRef;
        if (effect == null || effect.OptionalPayCost <= 0) return 0;
        string marker = effect.OptionalPayCostCouncilMarker;
        int discount = string.IsNullOrWhiteSpace(marker) ? 0 : CouncilMarks.CountFor(_zoneManager, TriggerChooserSeat(trigger), marker);
        return Math.Max(0, effect.OptionalPayCost - discount);
    }

    /// <summary>
    /// 可选触发费用：玩家**当前付得起**吗？付不起 ⇒ 打日志并返回 false
    /// （调用方**不弹窗**、直接按"不支付"处理——2026-09 用户口径：付不起就不问）。
    /// </summary>
    private bool CanPayOptionalTriggerCost(int payer, int amount, Script.Data.Effects.StackEffectInstance t)
    {
        int avail = t?.EffectDataRef?.OptionalPayUsesRenown == true ? EE?.GetRenown(payer) ?? 0 : GetAvailableMana(payer);
        if (avail >= amount) return true;
        GD.Print($"[Trigger] 💰 {t?.DisplayName} 声明可选费用 {amount}，但玩家{payer} 当前可用 {avail} "
                 + "→ 不弹窗，按『不支付』处理（该触发不入堆叠）");
        return false;
    }

    /// <summary>扣可选触发费用（`PlayerManager.SpendMana`：临时费用优先，再横置资产区牌）。</summary>
    private bool SpendOptionalTriggerCost(int payer, int amount, Script.Data.Effects.StackEffectInstance t)
    {
        if (t?.EffectDataRef?.OptionalPayUsesRenown == true) return EE?.SpendRenown(payer, amount) == true;
        if (_playerManager == null) return true;   // 无玩家管理器（纯逻辑测试）→ 费用账本不在场
        if (_playerManager.SpendMana(payer, amount)) return true;
        GD.PrintErr($"[Trigger] ⛔ {t?.DisplayName} 可选费用 {amount} 扣除失败（玩家{payer} 费用不足）→ 该触发不入堆叠");
        return false;
    }

    /// <summary>
    /// 该效果是否以**封印宿主**为作用主体（卡文里的"该角色"＝本卡被封印到的那个角色，如 JC100/JC110）。
    /// 只有这类触发在「被封印时」时机下，箭头才该指向宿主；"每当一张卡被封印时抽一张"之类
    /// 与宿主无关的触发不受影响（保持既有的上下文卡箭头）。
    /// </summary>
    private static bool EffectTouchesSealHost(Script.Data.Effects.EffectData e)
    {
        if (e == null) return false;
        if (ActionsTouchSealHost(e.Actions)) return true;
        if (e.Modes != null)
            foreach (var m in e.Modes)
                if (m != null && ActionsTouchSealHost(m.Actions)) return true;
        return false;
    }

    private const string SealHostArg = "封印宿主";
    private const string EventSealHostArg = "事件封印宿主";

    private static bool ActionsTouchSealHost(Godot.Collections.Array<Script.Data.Effects.EffectAction> actions)
    {
        if (actions == null) return false;
        foreach (var a in actions)
        {
            if (a?.Args == null) continue;
            foreach (var arg in a.Args)
                if (string.Equals(arg, SealHostArg, System.StringComparison.Ordinal)
                    || string.Equals(arg, EventSealHostArg, System.StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>
    /// 【2026-11-03】**本次触发由谁做决定**——唯一推导。
    ///
    /// 为什么必须是唯一推导：它同时决定两件事，两处各推一次就会打架：
    ///  ① 选模式 / 选目标窗推给谁（`ChoiceRequest.PlayerId`）；
    ///  ② 入堆叠后的 `StackEntry.ControllerId` ⇒ 客户端 `StackArrowColor` 据此给箭头着色。
    ///
    /// 旧实现有**两套回退**：选目标处回退到 `StackEffectInstance.ControllerId`，箭头处却回退到
    /// `OwnerPlayerId`。来源卡为空时（地区效果：赢取触发 / 行动能力，
    /// 地区卡不是任何玩家"打出"的）二者会取到不同的座位 ⇒ 出现"窗推给了蓝方、箭头却是红方颜色"。
    /// 用户口径：**由哪个玩家做出选择，箭头就是哪一方的颜色** ⇒ 二者必须同源。
    ///
    /// 优先级：`StackEffectInstance.ControllerId`（**收集时快照**，D32 口径：窗口归属以控制者为准）
    /// → 来源卡控制者（含"死亡后回落到死前控制者"，见 `EffectEngine.AttributionController`）
    /// → `OwnerPlayerId`（仅作元数据，最后兜底）。
    ///
    /// 🔴 【批4·2026-11-12 用户实测】**顺序不能反过来**：原实现先读 **活的** `t.Source.ControllerId`，
    /// 而死亡触发是"卡已进墓地之后"才问玩家 —— 进墓地会把控制者 `TransferOwnership` 重置成**拥有者**
    /// ⇒ 我方夺控的敌方 XQ012 死亡时，"由谁选择目标玩家"被算回敌方（用户原话：
    /// "我方把 XQ012 效果加入堆叠，变成了由对手选择哪个玩家弃牌"）。
    /// `ControllerId` 是收集那一刻写下的快照（`TriggerRegistry` 全量填 `EffectiveControllerId`），
    /// 与 `BuildTriggerOwnerGroups` 的分组口径完全同源，故它才是第一判据。
    /// </summary>
    private static int TriggerChooserSeat(Script.Data.Effects.StackEffectInstance t)
    {
        if (t == null) return 0;
        if (t.ControllerId > 0) return t.ControllerId;
        int srcCtl = t.Source != null ? EffectEngine.AttributionController(t.Source) : 0;
        if (srcCtl > 0) return srcCtl;
        return t.OwnerPlayerId;
    }

    /// <summary>将单个触发效果作为 Trigger 类堆叠条目压入堆叠。</summary>
    private void CaptureSelectedTriggerTarget(StackEffectInstance trigger, string uid)
    {
        trigger.SelectedTargetUid = uid;
        trigger.SelectedTargetVersion = string.IsNullOrEmpty(uid) || trigger.IsAreaTarget
            ? -1
            : _cardManager?.GetInstance(uid)?.VersionId ?? -1;
    }

    private bool TriggerTurnLimitReachedOnPush(Script.Data.Effects.StackEffectInstance trigger)
        => trigger?.EffectDataRef is { CountTriggerUseOnPush: true } effect
            && (trigger.Source?.IsAbilityLimitReached(effect.EffectId, effect.MaxUsesPerTurn) == true
                || effect.SameNameOncePerTurn
                    && EE?.HasSameNameUseThisTurn(effect, trigger.Source, TriggerChooserSeat(trigger)) == true);

    private void PushTriggerToStack(Script.Data.Effects.StackEffectInstance t)
    {
        if (_stackManager == null || TriggerTurnLimitReachedOnPush(t)) return;
        bool revealedPlan = t.EffectDataRef?.RevealSecretPlanOnTrigger == true && SecretPlanRule.IsFaceDown(t.Source);
        if (revealedPlan)
            SecretPlanRule.RevealIfFaceDown(t.Source, "宣告计划触发");
        var entry = new StackEntry(t.OwnerPlayerId, t.DisplayText)
        {
            HistoryRevealedPlan = revealedPlan,
            CausePlay = t.CausePlay,
            CapturedSpellCopy = t.CapturedSpellCopy,
            Kind = ResolveKind.Trigger,
            // 【2026-11-03·箭头配色】`ControllerId` ＝ **"由谁做选择"**，客户端据此给箭头着色
            // （`StackArrowColor`）。必须与选目标窗的推送对象同源（`TriggerChooserSeat`），
            // 否则地区效果会出现"窗推给了这一方、箭头却是另一方颜色"。
            ControllerId = TriggerChooserSeat(t),
            SourceCardUid = t.Source?.UID ?? "",
            TargetCardUid = t.TargetCardUid ?? "",   // 反应触发上下文（刚打出的卡），结算时用于条件判定
            WinnerId = t.WinnerId,                   // "X对抗获胜"类触发：对抗获胜方玩家 ID，供 ResolveEffect→WinnerIsSelf 判定
            // 【K1】本次事件携带的数量（如"本次弃牌的总张数"）：供动态值表达式 `事件数量` 求值
            EventAmount = t.EventAmount,
            // 【NP40】本次事件携带的标志名（只有 OnMarkerPlaced 会填）：供 `CopyCounter` 的 `"$本次标志"` 读取
            EventMarker = t.EventMarker,
            TargetAreaId = t.TargetAreaId,           // "X对抗获胜"类触发：对抗获胜地区 UID，供 ResolveEffect→WinnerInSameArea 判定（Y 方案）
            ModeIndex = t.ModeIndex,                 // 【K16·触发版】"选择一项"所选模式（入堆叠时已选定，-1＝无模式）
            // 【D10 WM057·2026-11-28】可选目标未选（空候选／玩家跳过）：结算只跳过后段，不整条作废
            OptionalTargetSkipped = t.OptionalTargetSkipped,
            LeftAttachedRefs = t.LeftAttachedRefs,
            StackEffect = t,
        };

        // 【BH019·触发多目标槽】写入入堆叠时锁定的逐目标 UID、版本号及箭头目标（结算前经 `PruneLostMultiTargets` 复检）
        if (t.SelectedTargetUids != null && t.SelectedTargetUids.Count > 0)
        {
            for (int mi = 0; mi < t.SelectedTargetUids.Count; mi++)
            {
                string mUid = t.SelectedTargetUids[mi];
                if (string.IsNullOrEmpty(mUid)) continue;
                entry.TargetCardUids.Add(mUid);
                int mVer = (t.SelectedTargetVersions != null && mi < t.SelectedTargetVersions.Count)
                    ? t.SelectedTargetVersions[mi]
                    : (_cardManager?.GetInstance(mUid)?.VersionId ?? -1);
                entry.TargetVersionIds.Add(mVer);
                entry.Targets.Add(new Script.Game.Entities.StackTargetRef
                {
                    Kind = Script.Game.Entities.StackTargetRef.RefKind.Card,
                    CardUid = mUid,
                    Seat = entry.ControllerId,
                });
            }
        }

        // 【K24·玩家目标】触发的目标玩家写入结算负载（-1＝无），并登记指向玩家头像的箭头引用。
        if (t.SelectedPlayerId > 0)
        {
            entry.TargetPlayerId = t.SelectedPlayerId;
            entry.Targets.Add(new Script.Game.Entities.StackTargetRef
            {
                Kind = Script.Game.Entities.StackTargetRef.RefKind.Player,
                PlayerId = t.SelectedPlayerId,
            });
            GD.Print($"[Trigger] 入栈: {t.DisplayName}, 目标玩家=玩家{t.SelectedPlayerId}，已登记箭头目标");
        }

        // 新系统（EffectEngine）触发：若承载的是 EffectData，写入 EffectDataEffect，
        // 由 ResolveStackTop 的 Trigger 分支优先走新系统结算（EffectEngine.Instance.ResolveEffect）。
        if (t.EffectDataRef != null)
        {
            entry.EffectDataEffect = t.EffectDataRef;
            if (string.IsNullOrEmpty(entry.SourceCardUid) && t.Source != null)
                entry.SourceCardUid = t.Source.UID;
            // 结算前校验来源卡版本号未变（RequireSourceVersionUnchanged）：入栈时记录来源卡 VersionId，
            // 结算时比对，来源卡离场/翻面/进手牌/进墓地等触发 BumpVersion 则跳过结算。
            // 【2026-09·JC052】**无条件记录**来源版本号（原先只在 `RequireSourceVersionUnchanged` 时才记）：
            // 群体集合的"版本号不同的**自己**"判定（`TargetSpec.VersionSkipsSelf`）同样需要它——
            // 否则 `entry.SourceVersionId` 恒为 -1，集合只好保守排除自身 ⇒ 老触发永远消灭不掉翻面后的自己。
            entry.SourceVersionId = t.SourceVersionAtCollection >= 0
                ? t.SourceVersionAtCollection
                : t.Source?.VersionId ?? -1;
            // 【S06·2026-11-14】封印宿主的事件事实锁（`OnSealed` 播出时锁好）：跨入栈/挂起/续算携带，
            // 结算前由 `EffectEngine` 复核 UID 与版本。空 ⇒ 旧条目，结算仍读实时 `SealedBy`。
            if (t.SealedHostLock != null && t.SealedHostLock.IsLocked)
            {
                entry.SealedHostLock = t.SealedHostLock.Clone();
                GD.Print($"[Trigger] 入栈: {t.DisplayName} 携带封印宿主锁 {entry.SealedHostLock}");
            }
            // 【S06 推广·2026-11-16】**结附宿主的事实锁**：入堆叠时把 `Source.AttachedTo` 定住。
            // 动作主体 `"结附宿主"`（"受此结附的角色"）结算时只认它 —— 入堆叠后该附属若被重新结附到
            // 别的角色（XQ047 类效果），旧条目不得把收益落到新宿主；也不得静默回落到 target。
            // 入堆叠时已无宿主（未结附／"牺牲本卡"代价先付）⇒ 不锁定，结算仍走实时＋死亡快照的旧路径。
            if (t.AttachHostLock?.IsLocked == true)
            {
                entry.AttachHostLock = t.AttachHostLock.Clone();
            }
            else if (t.SourceVersionAtCollection < 0 && t.Source?.AttachedTo != null)
            {
                entry.AttachHostLock = Script.Data.Effects.Contracts.LockedCardRef.Lock(
                    t.Source.AttachedTo, Script.Data.Effects.Contracts.LockPurpose.AttachHost, "PushTriggerToStack");
                GD.Print($"[Trigger] 入栈: {t.DisplayName} 携带结附宿主锁 {entry.AttachHostLock}");
            }
            // 死亡事件已带自己的版本记录。其它触发的上下文保留入栈版本。
            if (t.DeathVersion == null && !string.IsNullOrEmpty(t.TargetCardUid))
            {
                var ctxCard = _cardManager?.GetInstance(t.TargetCardUid);
                if (ctxCard != null)
                {
                    entry.ContextCardVersionId = t.ContextVersionAtCollection >= 0
                        ? t.ContextVersionAtCollection
                        : ctxCard.VersionId;
                    GD.Print($"[Trigger] 入栈: {t.DisplayName} 记录触发上下文卡 {t.TargetCardUid} 版本号={entry.ContextCardVersionId}");
                }
            }
            if (t.EffectDataRef.RequireSourceVersionUnchanged && t.Source != null)
                GD.Print($"[Trigger] 入栈: {t.EffectDataRef.EffectId} 记录来源版本号={entry.SourceVersionId}（来源={t.Source.PlayerTemplate?.CardName}）");
            GD.Print($"[Trigger] 入栈(新系统 EffectData): {t.EffectDataRef.EffectId}, 来源={t.Source?.PlayerTemplate?.CardName}");
        }

        // 取目标效果：把选定目标写入 entry.Targets，堆叠区据此绘制"箭尾从堆叠条目→目标"的箭头；
        // 同时按目标类型写回 entry 的结算字段（TargetCardUid / TargetAreaId）。
        //  - 机动（JC014）等取地区目标（IsAreaTarget==true）：SelectedTargetUid 为地区槽位，
        //    箭尾指向目标地区 UI，并写 entry.TargetAreaId 供 Move 动词取落点；
        //  - 进场触发选卡目标（如 JC002，IsAreaTarget==false 但 NeedsSelection==true）：SelectedTargetUid
        //    为"目标卡 UID"，必须写回 entry.TargetCardUid，否则 ResolveEffect 取到 null 目标（选目标失效）。
        // 【2026-10-29·JC100/JC110 用户口径】「被封印时」自触发：箭头必须指向**封印对象**，不能指本卡自己。
        //
        // 收集侧把 `TargetCardUid` 填成 `ctx.ContextCard`，而 `OnSealed` 广播时 ContextCard＝**封印卡自身**
        // （`TriggerEmitPoints.OnSealed`）——那是"触发条件上下文"语义（供 TriggerBySelf 等判定用），
        // 不是"这条效果作用谁"。JC100/JC110 的作用对象是卡文里的"该角色"＝`Source.SealedBy`（封印宿主）。
        // 旧实现直接拿 `TargetCardUid` 当箭头目标 ⇒ 箭头指回封印卡自己；封印卡此时已被折叠成角标
        // （卡面 Visible=false、没有最终定位），箭头就落在原地，玩家看到的就是"箭头指向这张卡自己"。
        // 封印于**地区**（cat-1）时没有宿主卡 ⇒ 改指地区槽位。
        string sealHostUid = "";
        string sealHostAreaUid = "";
        if (t.EffectDataRef != null
            && (t.EffectDataRef.Timing == Script.Data.Effects.EffectTiming.OnSealed
                || t.EffectDataRef.Timing == Script.Data.Effects.EffectTiming.OnSealedOther)
            && t.Source != null && EffectTouchesSealHost(t.EffectDataRef))
        {
            if (t.EffectDataRef.Timing == Script.Data.Effects.EffectTiming.OnSealedOther
                && t.SealedHostLock != null && t.SealedHostLock.IsLocked)
                sealHostUid = t.SealedHostLock.Uid ?? "";
            else if (t.Source.SealedBy != null) sealHostUid = t.Source.SealedBy.UID ?? "";
            else if (!string.IsNullOrEmpty(t.Source.ZoneDetailId)) sealHostAreaUid = t.Source.ZoneDetailId;
            else if (!string.IsNullOrEmpty(t.SourceAreaAtTrigger)) sealHostAreaUid = t.SourceAreaAtTrigger;
        }

        if (!string.IsNullOrEmpty(t.SelectedTargetUid))
        {
            if (t.IsAreaTarget)
            {
                entry.Targets.Add(new Script.Game.Entities.StackTargetRef
                {
                    Kind = Script.Game.Entities.StackTargetRef.RefKind.Area,
                    AreaUid = t.SelectedTargetUid,
                    AreaSlotId = ParseAreaSlotId(t.SelectedTargetUid),
                });
                GD.Print($"[Trigger] 入栈: {t.DisplayName}, 目标地区={t.SelectedTargetUid}，已登记箭头目标");
            }
            else
            {
                // 卡目标（JC002 类进场触发）：写回 TargetCardUid 供结算，并登记卡箭头
                entry.TargetCardUid = t.SelectedTargetUid;
                entry.TargetVersionId = t.SelectedTargetVersion;
                entry.Targets.Add(new Script.Game.Entities.StackTargetRef
                {
                    Kind = Script.Game.Entities.StackTargetRef.RefKind.Card,
                    CardUid = t.SelectedTargetUid,
                });
                GD.Print($"[Trigger] 入栈: {t.DisplayName}, 目标卡={t.SelectedTargetUid}，已登记箭头目标（进场触发选卡）");
                GD.Print($"🎯 [取目标] 触发 {t.DisplayName} 取目标卡 {t.SelectedTargetUid}");
            }
        }
        else if (!string.IsNullOrEmpty(sealHostUid))
        {
            // 被封印时触发 → 箭头指向**封印宿主**（"该角色"），而非封印卡自己
            entry.Targets.Add(new Script.Game.Entities.StackTargetRef
            {
                Kind = Script.Game.Entities.StackTargetRef.RefKind.Card,
                CardUid = sealHostUid,
            });
            GD.Print($"[Trigger] 入栈: {t.DisplayName}, 目标卡={sealHostUid}（被封印时触发 → 箭头指向封印宿主）");
        }
        else if (!string.IsNullOrEmpty(sealHostAreaUid))
        {
            // 封印于地区（cat-1）：没有宿主卡，箭头指向该地区槽位
            entry.Targets.Add(new Script.Game.Entities.StackTargetRef
            {
                Kind = Script.Game.Entities.StackTargetRef.RefKind.Area,
                AreaUid = sealHostAreaUid,
                AreaSlotId = ParseAreaSlotId(sealHostAreaUid),
            });
            GD.Print($"[Trigger] 入栈: {t.DisplayName}, 目标地区={sealHostAreaUid}（封印于地区 → 箭头指向该地区）");
        }
        else if (!string.IsNullOrEmpty(t.TargetCardUid))
        {
            entry.Targets.Add(new Script.Game.Entities.StackTargetRef
            {
                Kind = Script.Game.Entities.StackTargetRef.RefKind.Card,
                CardUid = t.TargetCardUid,
            });
            GD.Print($"[Trigger] 入栈: {t.DisplayName}, 目标卡={t.TargetCardUid}，已登记箭头目标（反应触发上下文）");
        }

        // 新系统机动（ManeuverTrigger）：选定的目标地区同时写入 entry.TargetAreaId，
        // 供 ResolveStackTop 的 Trigger 分支走 EffectEngine.Instance.ResolveEffect(data, src, tgt, targetAreaId) 时
        // 把落脚地区传给 Move 动词（否则 targetAreaId 为空，机动无目的地）。
        // 仅当该触发为取地区目标时写入（旧系统 TargetType==AreaSlot 或新系统 IsAreaTarget）。
        if (t.NeedsAreaTarget && !string.IsNullOrEmpty(t.SelectedTargetUid))
        {
            entry.TargetAreaId = t.SelectedTargetUid;
            GD.Print($"[Trigger] 入栈: 写入 TargetAreaId={t.SelectedTargetUid}（机动落点）");
        }
        else
        {
            GD.Print($"[Trigger] 入栈: {t.DisplayName}（无目标箭头）");
        }

        // 【触发时所在地区】把"触发时所在地区"（死亡＝死亡时所处地区 / 进场＝进入的地区 / 赢取＝被赢取地区）
        // 写入条目：结算时作为 `ResolveEffect(targetAreaId)` 下发 —— 供 `MoveToZone{…,"争夺区"}`（JC124
        // "从墓地移回**场上**（它死亡时所在地区）"）与"本地区"判定使用，避免拿已离场来源的 null ZoneDetailId 当基准。
        // 仅在条目尚无目标地区时补写（机动等显式地区目标不受影响）。
        if (string.IsNullOrEmpty(entry.TargetAreaId) && !string.IsNullOrEmpty(t.SourceAreaAtTrigger))
        {
            entry.TargetAreaId = t.SourceAreaAtTrigger;
            GD.Print($"[Trigger] 入栈: 写入**触发时所在地区**={t.SourceAreaAtTrigger}（供结算取『本地区』/回场落点）");
        }

        // 【DQ029·2026-11-04】把**入堆叠阶段**锁定的"每位玩家从手中免费放置"选择带进条目（含箭头目标）。
        // 结算只按它落地；"目标丢失"由 D16 判据在结算时逐条复检（本类不再另造机制）。
        //
        // 【2026-11-05·箭头口径】每位玩家有**两个**目标：①他**手牌区**（牌此刻还在他手里）
        // ②他将放进的**地区**（或结附的卡）⇒ 两位玩家共 4 支箭头。每条都带 `Seat`＝**做出这次选择的那位玩家**，
        // 客户端据此逐条着色（口径原话："由哪个玩家做出选择，箭头就绘制成哪一方的颜色"）——
        // 只按条目 `ControllerId`（＝赢取者）着色会把另一位玩家那次也画成赢取者的颜色。
        if (t.FreePlaceChoices != null && t.FreePlaceChoices.Count > 0)
        {
            foreach (var c in t.FreePlaceChoices)
                if (c != null) entry.FreePlaceChoices.Add(c);
            foreach (var c in entry.FreePlaceChoices)
            {
                // ① 手牌区：牌还在手里（对对手是隐藏信息，只指"那片手牌"，不指具体某张）
                entry.Targets.Add(new Script.Game.Entities.StackTargetRef
                {
                    Kind = Script.Game.Entities.StackTargetRef.RefKind.Hand,
                    PlayerId = c.PlayerId,
                    Seat = c.PlayerId,
                });
                // ② 落点：地区（角色放置 / 附属结附地区）或结附宿主卡
                if (!string.IsNullOrEmpty(c.AreaUid))
                {
                    entry.Targets.Add(new Script.Game.Entities.StackTargetRef
                    {
                        Kind = Script.Game.Entities.StackTargetRef.RefKind.Area,
                        AreaUid = c.AreaUid,
                        AreaSlotId = ParseAreaSlotId(c.AreaUid),
                        Seat = c.PlayerId,
                    });
                }
                else if (!string.IsNullOrEmpty(c.HostCardUid))
                {
                    entry.Targets.Add(new Script.Game.Entities.StackTargetRef
                    {
                        Kind = Script.Game.Entities.StackTargetRef.RefKind.Card,
                        CardUid = c.HostCardUid,
                        Seat = c.PlayerId,
                    });
                }
            }
            GD.Print($"[Trigger] 入栈: {t.DisplayName} 携带 {entry.FreePlaceChoices.Count} 组入堆叠时锁定的放置目标" +
                     $"（箭头 {entry.Targets.Count} 支：手牌＋落点各一）");
        }

        // 记录目标入栈快照（控制者+子类别），供"结算前变化"类丢失判定比对待入栈时状态（过程记忆）
        WebDiagnostics.Mark("trigger.push", $"source={entry.SourceCardUid} target={entry.TargetCardUid} version={Script.IO.WebSafeText.Int(entry.TargetVersionId)}");
        CaptureTargetSnapshot(entry);

        entry.ApplyCoreTargetDeclaration(t.CoreTargetDeclaration);
        if (_stackManager.Push(entry) && t.EffectDataRef is { CountTriggerUseOnPush: true } effect)
        {
            if (effect.MaxUsesPerTurn > 0)
                t.Source?.MarkAbilityUsedThisTurn(effect.EffectId);
            if (effect.SameNameOncePerTurn)
                EE?.TryClaimSameNameOnce(effect, t.Source, entry.ControllerId);
        }
        WebDiagnostics.Mark("trigger.pushed", $"source={entry.SourceCardUid} version={Script.IO.WebSafeText.Int(entry.TargetVersionId)}");
    }

    /// <summary>
    /// 判断触发效果是否需要"弹窗选目标"。
    ///  - 机动（JC014）：IsAreaTarget==true && EffectData.Target.NeedsSelection==true（取地区目标）。
    ///  - 进场/现身触发选卡目标（JC002）：IsAreaTarget==false 但 EffectData.Target.NeedsSelection==true。
    /// 不能用 StackEffectInstance.RequiresTarget 判断卡目标（其受 IsAreaTarget 约束恒 false）。
    /// </summary>
    private static bool HasPileAndFieldTriggerTargets(EffectData effect)
    {
        if (effect?.TargetSlots == null || effect.TargetSlots.Count == 0) return false;
        return effect.TargetSlots.All(slot => slot?.Spec != null && !slot.Optional && slot.Spec.Kind != TargetKind.None
                && !MultiTargetSlots.IsAreaSlot(slot) && !MultiTargetSlots.IsPlayerSlot(slot))
            && effect.TargetSlots.Any(slot => TargetZonePool.IsZonePileSpec(slot.Spec)
                && !TargetZonePool.IsFieldVisibleSpec(slot.Spec));
    }

    private async System.Threading.Tasks.Task<bool> CollectTriggeredCardSlotsAsync(StackEffectInstance trigger,
        int chooser, bool askPlayer = true)
    {
        var effect = trigger.EffectDataRef;
        int generation = EE.SettlementGeneration;
        var choices = new List<TargetChoice>();
        var versions = new List<int>();
        for (int i = 0; i < effect.TargetSlots.Count; i++)
        {
            var candidates = MultiTargetSlots.CollectSlot(effect, i, chooser, choices,
                _zoneManager, _cardManager, _playerManager, trigger.Source, _areaManager);
            if (candidates.Cards.Count == 0) return false;
            var candidateVersions = candidates.Cards.ToDictionary(card => card.UID, card => card.VersionId);
            string uid = candidates.Cards[0].UID;
            if (askPlayer)
            {
                var request = new Script.Net.ChoiceRequest
                {
                    PlayerId = chooser,
                    RequestKind = candidates.FieldVisible ? Script.Net.ChoiceRequest.Kind.SelectTarget
                        : Script.Net.ChoiceRequest.Kind.SelectZoneCard,
                    SourceUid = trigger.Source?.UID,
                    Prompt = $"请选择{candidates.Label}",
                    ForceChoice = true,
                    SlotIndex = i + 1,
                    SlotCount = effect.TargetSlots.Count,
                };
                foreach (var card in candidates.Cards)
                {
                    request.OptionUids.Add(card.UID);
                    request.OptionLabels.Add(card.EffectiveCardName);
                    request.OptionCardRefs.Add(ZoneManager.ProjectCard(card, card.CurrentZone, chooser));
                }
                var result = await AskAsync(chooser, request, effect.EffectId);
                if (EE.SettlementGeneration != generation || result == null || result.Cancelled) return false;
                uid = result.SelectedUid;
            }
            if (string.IsNullOrEmpty(uid) || !candidateVersions.TryGetValue(uid, out int version)
                || _cardManager.GetInstance(uid)?.VersionId != version)
                return false;
            choices.Add(TargetChoice.Card(uid));
            versions.Add(version);
        }
        if (MultiTargetSlots.Validate(effect, choices, chooser, _zoneManager, _cardManager, _playerManager,
                trigger.Source, _areaManager) != null) return false;
        var uids = MultiTargetSlots.ChosenCardUids(effect, choices);
        if (uids.Where((uid, i) => !string.IsNullOrEmpty(uid) && _cardManager.GetInstance(uid)?.VersionId != versions[i]).Any())
            return false;
        trigger.SelectedTargetUids = uids;
        trigger.SelectedTargetVersions = versions;
        return true;
    }

    private List<CardInstance> CollectTriggerMultiSlotCards(Script.Data.Effects.EffectData data,
        CardInstance source, int chooser)
    {
        var result = new List<CardInstance>();
        if (data?.TargetSlots == null || data.TargetSlots.Count == 0) return result;
        var seen = new HashSet<string>(System.StringComparer.Ordinal);
        var emptyChoices = new List<Script.Manager.TargetChoice>();
        for (int i = 0; i < data.TargetSlots.Count; i++) emptyChoices.Add(Script.Manager.TargetChoice.Empty);
        for (int si = 0; si < data.TargetSlots.Count; si++)
        {
            var slot = data.TargetSlots[si];
            if (Script.Manager.MultiTargetSlots.IsAreaSlot(slot) || Script.Manager.MultiTargetSlots.IsPlayerSlot(slot))
                continue;
            var cand = Script.Manager.MultiTargetSlots.CollectSlot(data, si, chooser, emptyChoices,
                _zoneManager, _cardManager, _playerManager, source, _areaManager);
            if (cand?.Cards == null) continue;
            foreach (var c in cand.Cards)
                if (c != null && !string.IsNullOrEmpty(c.UID) && seen.Add(c.UID))
                    result.Add(c);
        }
        return result;
    }

    private static bool NeedSelectAnyTarget(Script.Data.Effects.StackEffectInstance t)
    {
        if (t == null) return false;
        if (t.IsAreaTarget) return t.RequiresTarget; // 地区目标：沿用原判定
        // 【XQ 批I】模式分支时取**模式内**的目标声明（`EffectiveTarget`），否则回落卡级——既有无模式卡逐字不变
        var spec = t.EffectiveTarget;
        return spec?.NeedsSelection == true && (spec.Kind != TargetKind.None || spec.KindAlt != TargetKind.None);
    }

    /// <summary>
    /// 取"本地区（同一 AREASLOT 内的全部争夺区，含来源所在区与另一争夺区）"内、
    /// 满足触发目标 Kind 的合法候选卡 UID 列表。
    /// 用于 JC002 类进场/现身触发选"本地区目标角色"——可跨同一 AREASLOT 的两个争夺区选目标。
    /// 候选 = 来源卡所在 SLOT 下所有争夺区的实例，按 EffectData.Target.Kind 过滤，排除来源自身。
    /// </summary>
    private List<string> GetLocalZoneTargets(Script.Data.Effects.StackEffectInstance t)
    {
        var spec = t.EffectiveTarget;   // 【XQ 批I】模式分支取模式内目标
        string srcArea = !string.IsNullOrEmpty(t.SourceAreaAtTrigger) ? t.SourceAreaAtTrigger : (t.Source?.ZoneDetailId ?? "");
        return GetTargetUidsForSpec(spec, t.Source, srcArea, sorceryCaster: -1);
    }

    /// <summary>
    /// 【K16】按目标声明取合法候选（**触发取目标**与**模式分支打出取目标**共用，单一实现）：
    ///  · 非争夺区目标（墓地/手牌/资产/附属/秘社/封印）→ `TargetZonePool` 按 spec 枚举；
    ///  · 其余 → 来源卡所在 SLOT 下所有争夺区实例，按 `spec.Kind` 过滤，排除来源自身（除非 `CanTargetSelf`）。
    /// </summary>
    internal List<string> GetTargetUidsForSpec(TargetSpec spec, CardInstance source, string sourceAreaOverride = null,
        int? sorceryCaster = null)
    {
        var result = new List<string>();
        if (source == null || _cardManager == null || _areaManager == null) return result;
        var kind = spec?.Kind ?? TargetKind.None;
        if (kind == TargetKind.Area)
        {
            string origin = sourceAreaOverride ?? source.ZoneDetailId;
            bool local = spec.IsLocalZone || spec.Restrictions?.Contains(TargetRestriction.LocalZone) == true;
            foreach (var areaUid in _areaManager.GetOrderedAreaUids())
            {
                if (local && areaUid != origin) continue;
                if (spec.AdjacentToSourceArea && !TargetValidity.IsAdjacentToArea(areaUid, origin, _areaManager)) continue;
                var area = _areaManager.GetAreaInstance(areaUid);
                if (area != null && PassesAreaTargetRestrictions(spec, area, source)) result.Add(areaUid);
            }
            return result;
        }
        bool isSorceryPlay = source.CurrentZone is (CardZone.Hand or CardZone.AssetZone or CardZone.Stack)
            && (source.EffectiveCategoryFlag & CardCategory.Sorcery) != 0;
        void RemoveProtectedTargets(List<string> targets)
        {
            if ((isSorceryPlay || sorceryCaster is 1 or 2) && EE != null)
                targets.RemoveAll(uid => EE.IsSorceryTargetBlocked(_cardManager.GetInstance(uid),
                    sorceryCaster ?? (source.CurrentZone == CardZone.Hand ? PlayTargetSeat(source) : source.EffectiveControllerId)));
        }
        // 【K14】非争夺区目标（墓地/手牌/资产/附属/秘社/封印）：不走"本地区争夺区"枚举，
        // 改由 `TargetZonePool` 按 TargetSpec 枚举（含 Friendly/Enemy、Filter 文本筛选，以及 `KindAlt` 的 OR；
        // `IsLocalZone` 时按事件地区过滤附属等有地区归属的卡）。丢失判定复用既有版本号逻辑。
        if (TargetZonePool.IsZonePileSpec(spec))
        {
            int srcCtrl0 = PlayTargetSeat(source);
            string srcArea0 = !string.IsNullOrEmpty(sourceAreaOverride) ? sourceAreaOverride : (source.ZoneDetailId ?? "");
            result = TargetZonePool.CollectUids(spec, srcCtrl0, _zoneManager, _cardManager.PlayerManagerRef, srcArea0);
            // 【2026-09 修复·JC055】**混合声明**的坑：卡文"在目标**角色或附属**上放置一个时间标志"
            // （`Kind=Character` + `KindAlt=Attachment`）。`TargetZonePool` 只覆盖**非争夺区**
            // （附属/秘社/封印/墓地/手牌/资产），**争夺区角色它不枚举** ⇒ 整条 spec 走本分支时
            // "角色"那一半**永远取不到**（用户实测："JC055 只能给附属放置标记，需要能给角色放置标记"）。
            // 故把 spec 里声明的**争夺区大类**（角色/暗藏者）另行并入（与主分支同一口径）。
            int beforeCount = result.Count;
            foreach (var areaKind in AreaKindsOf(spec))
                AppendAreaZoneCandidates(spec, areaKind, source, srcArea0, result);
            GD.Print($"[取目标] K14 非争夺区目标（{spec.Kind}/{spec.KindAlt}）：来源控制者=P{srcCtrl0} → " +
                     $"非争夺区候选 {beforeCount} 张，并入争夺区候选后共 {result.Count} 张");
            RemoveProtectedTargets(result);
            return result;
        }
        // 2) 收集争夺区候选：
        //   · 触发路径（默认）：来源卡所在 SLOT 下的所有争夺区（"本地区"语义，含同一 SLOT 的另一争夺区）；
        //   · 【K16】打出路径：来源卡在**手牌**（无地区），且该模式目标未声明 `IsLocalZone` → 取**全场**争夺区
        //     （如 JC063「将目标角色潜伏」没有"本地区"限制）。
        string sourceArea = !string.IsNullOrEmpty(sourceAreaOverride)
            ? sourceAreaOverride
            : (source.ZoneDetailId ?? "");
        // 【2026-10-29 用户口径·默认不限制地区】只有卡文写了"本地区／该地区／此地区／同一地区"这类
        // 地区限定，数据里才声明 `IsLocalZone`（或 `Restrictions` 含 `LocalZone`）；**未声明 ⇒ 取全场候选**。
        // 旧实现是"未声明＝来源所在 AREASLOT"——把卡文没写的限制强加给效果（玩家少掉一大半合法目标），
        // 已按用户口径纠正；"仅在可发动性检查时放开"的那个分支参数也随之删除（默认已放开）。
        // 地区枚举本体在 `AppendAreaZoneCandidates` 内（与本处同一口径，2026-11-28 起不再各写一份）。
        // `AllAreas` 仅为历史兼容（旧口径"未声明＝本地区"时用它显式开全场）：现在**未声明即全场**，它不再参与判定。
        // 两者同时为 true 时以**本地区**为准（卡文写了地区限定就是限定），并打日志提示数据自相矛盾。
        bool localZoneDeclared = (spec?.IsLocalZone ?? false)
            || (spec?.Restrictions != null && spec.Restrictions.Contains(TargetRestriction.LocalZone));
        if (localZoneDeclared && (spec?.AllAreas ?? false))
            GD.PrintErr("[取目标] ⚠ 目标声明同时写了 IsLocalZone 与 AllAreas ⇒ 按本地区处理（AllAreas 已冗余，建议清理）");
        // 3) 合并各争夺区实例，按 Kind 过滤；默认排除来源自身，除非该效果显式允许以自身为目标（如袭击可打自己）
        // 注：形态角色（JC027）经 `ZoneManager.MoveFormZone` **迁入争夺区**，本身就在 `_area` 里 ⇒ 无需额外并入。
        //
        // 【2026-11-28·JZ073 第二轮实测】本分支原先自己抄了一遍"扫争夺区 + 大类 + 限制"的循环，
        // 于是**只有**它没有附属区补充枚举：`Kind=Character` 的纯争夺区声明不经过
        // `TargetZonePool.IsZonePileSpec`（角色不是 pile 大类）⇒ 走不到 K14 分支，
        // 也就从不调用 `AppendAreaZoneCandidates` ⇒ 结附于本地区的双类别卡（JZ072/JZ073）永远不进候选
        // （服务端 `OptionUids` 少一张，客户端不高亮、点击无反馈 —— 用户实测症状）。
        // 现改为复用同一份枚举，把"争夺区 + 附属区双类别角色 + 限制条件 + 自身排除"收成一处，
        // 顺带补上本分支原本缺的 `ExcludeAttachHost`（与结算复检 `TargetValidity.EvaluateOne` 同口径）。
        AppendAreaZoneCandidates(spec, kind, source, sourceArea, result);
        if ((spec?.KindAlt is TargetKind.Character or TargetKind.Covert) && spec.KindAlt != kind)
            AppendAreaZoneCandidates(spec, spec.KindAlt, source, sourceArea, result);
        RemoveProtectedTargets(result);
        return result;
    }

    /// <summary>
    /// 【NP02-E·2026-11-21】多模式条目的**逐项**结算（卡文"选择两项，你可以重复选择同一项"）。
    ///
    /// 口径（用户 2026-11-21 Q6）：按选择顺序逐项执行，**其中一项丢目标不影响另一项**。
    /// 实现要点：
    ///  · 每项交给 `mode.Effect`（子效果）结算，且 `modeIndex=-1` —— 子效果没有 `Modes`，
    ///    `TargetFor/ActionsFor` 直接读它自己的 `TargetSlots`/`Actions`，绕开"单下标"模型；
    ///  · 子效果声明 `SequentialSlots=true` ⇒ 走 `ValidateCountsOnly`（只判必选槽/最少数量，
    ///    **不重判 IsLegal**），目标丢失留到动作层（`TargetSlot` 读不到该槽 ⇒ 该动作跳过）——
    ///    这正是 Q6 要的"丢一个不影响另一个"；若忘写 `SequentialSlots`，`MultiTargetSlots.Validate`
    ///    会把"结算期已不合法的目标"升级成"整项不结算"（比 Q6 更保守，构建期必须写成 true）。
    ///  · 逐项之间**不共享**动作上下文（每项一次独立 `ResolveEffect`，`$X`/上一条动作结果各自重置）。
    /// </summary>
    private void ResolveMultiModePicks(StackEntry entry, CardInstance src)
    {
        // 事务卡条目**不写** `EffectDataEffect`（`ResolveSorcery` 自己从卡模板找），
        // 激活类条目才写 ⇒ 这里必须回退到"按时机找带 Modes 的那个效果"。
        var eff = entry.EffectDataEffect
                  ?? MultiTargetSlots.FindModeEffect(src?.PlayerTemplate, EffectTiming.OnSorceryCast);
        if (eff == null || src == null)
        {
            GD.PrintErr($"[NP02-E] 多模式条目缺少效果或来源（{entry.SourceCardUid}）→ 不结算");
            RecordPublicIncompleteEffect(skipped: true);
            return;
        }
        int idx = 0;
        foreach (var pick in entry.ModePicks)
        {
            idx++;
            if (pick == null) { RecordPublicIncompleteEffect(); GD.Print($"[NP02-E] 第{idx}项为空 → 跳过该项"); continue; }
            var mode = eff.ModeAt(pick.ModeIndex);
            if (mode == null)
            {
                RecordPublicIncompleteEffect();
                GD.PrintErr($"[NP02-E] 第{idx}项模式下标 {pick.ModeIndex} 非法 → 跳过该项");
                continue;
            }
            var sub = mode.Effect;
            if (sub == null)
            {
                RecordPublicIncompleteEffect();
                GD.PrintErr($"[NP02-E] {eff.EffectId} 第{idx}项『{mode.Label}』缺少子效果（EffectMode.Effect）→ 跳过该项");
                continue;
            }
            bool multi = MultiTargetSlots.IsMultiTarget(sub);
            // 槽级丢失处理：已失效的槽**置空**（其余槽照常）—— 既保证"丢一项不影响另一项"，
            // 也防"目标已离场却把效果作用到墓地里的那张实例上"。
            var choices = multi ? PruneIllegalSlotChoices(sub, pick, src, idx) : null;
            string areaId = multi ? MultiTargetSlots.ChosenAreaUid(sub, choices) : "";
            var target = multi ? FirstChosenCard(choices) : null;
            GD.Print($"[NP02-E] 逐项结算 {idx}/{entry.ModePicks.Count}：模式{pick.ModeIndex + 1}『{mode.Label}』"
                     + $"（子效果 {sub.EffectId}，地区={(string.IsNullOrEmpty(areaId) ? "∅" : areaId)}，"
                     + $"卡={target?.UID ?? "∅"}）");
            EE.ResolveEffect(sub, src, target, areaId ?? "", entry.WinnerId, -1, entry.EventAmount,
                choices, -1, entry.TargetPlayerId, entry.SourceVersionId, entry.ContextCardVersionId,
                entry.SealedHostLock, entry.AttachHostLock, entry.OptionalTargetSkipped,
                entry.FromActivation ? entry.SourceZoneDetailSnapshot : entry.StackEffect?.SourceAreaAtTrigger,
                        entry.FromActivation ? entry.ControllerId : TriggerChooserSeat(entry.StackEffect), entry.StackEffect?.DeathVersion, entry.PaidSacrifice, entry.CardPayment);
        }
    }

    /// <summary>
    /// 【NP02-E·2026-11-21】多模式某一项的**槽级**丢失处理：逐槽复判，已不合法的槽**置空**
    /// （其余槽不动），返回新的按槽列表。
    ///
    /// 为什么不像多目标那样整条 `Validate`：用户 Q6 只要求"一项丢目标不影响**另一项**"，
    /// 而一项内部的槽也不该互相拖累（CQ028② 的"地区还在、墓地那张牌被搬走"应只让卡槽作废）。
    /// 置空的必选槽由 `SequentialSlots` 的 `ValidateCountsOnly` 检出 ⇒ 该项跳过；
    /// 同时这也是"目标已离场、不得把效果作用到墓地里的那张实例上"的护栏。
    /// </summary>
    private System.Collections.Generic.List<TargetChoice> PruneIllegalSlotChoices(
        EffectData sub, StackModePick pick, CardInstance source, int itemIndex)
    {
        var list = new System.Collections.Generic.List<TargetChoice>();
        if (sub?.TargetSlots == null) return list;
        IList<TargetChoice> snapshot = pick.Choices ?? (IList<TargetChoice>)System.Array.Empty<TargetChoice>();
        for (int i = 0; i < sub.TargetSlots.Count; i++)
        {
            var ch = i < snapshot.Count ? snapshot[i] : TargetChoice.Empty;
            bool wasChosen = !ch.IsEmpty;
            if (i < (pick.SelectedCardVersions?.Count ?? 0) && pick.SelectedCardVersions[i] >= 0
                && _cardManager?.GetInstance(ch.Uid)?.VersionId != pick.SelectedCardVersions[i])
                ch = TargetChoice.Empty;
            if (!ch.IsEmpty && !MultiTargetSlots.IsLegal(sub, i, ch, source?.ControllerId ?? -1, snapshot,
                    _zoneManager, _cardManager, _playerManager, source, _areaManager, out string reason))
            {
                GD.Print($"[NP02-E] 第{itemIndex}项槽{i + 1} 目标已失效（{reason}）→ 该槽置空，其余槽照常");
                ch = TargetChoice.Empty;
            }
            ch.InvalidatedAtResolve = wasChosen && ch.IsEmpty;
            list.Add(ch);
        }
        return list;
    }

    /// <summary>【NP02-E】该项选择里**第一个非空卡槽**的卡实例（无则 null）。
    /// 多槽子效果的动作靠自己的 `TargetSlot` 取槽，这个 target 只是给"目标"字面量的动作兜底。</summary>
    private CardInstance FirstChosenCard(System.Collections.Generic.IList<TargetChoice> choices)
    {
        if (choices == null) return null;
        foreach (var c in choices)
        {
            if (!c.IsEmpty && !c.IsArea && !c.IsPlayer)
                return _cardManager?.GetInstance(c.Uid);
        }
        return null;
    }

    /// <summary>
    /// 【JZ003·2026-11-22】**触发条目的"卡目标"到底是什么**——`entry.TargetCardUid` 的双重身份收口。
    ///
    /// 背景（实测缺陷）：触发条目的 `TargetCardUid` 有两个来源，语义完全不同：
    ///  · **触发上下文卡**（`TriggerContext.ContextCard`，收集期写入）——"引发这次事件的那张卡"，
    ///    例：死亡触发＝刚死的角色、反应触发＝刚被打出的卡、**`OnMove`＝刚移动的那张卡**；
    ///  · **玩家选定的目标**（`SelectedTargetUid`，`PushTriggerToStack` 覆盖写入）。
    ///
    /// 旧实现把 `TargetCardUid` 无条件当结算目标下发（`ResolveEffect(..., tgt, ...)`），于是"**不取任何目标**"
    /// 的效果（`Target.Kind == None`）也拿到了上下文卡 —— 任何**缺省取目标**的动词
    /// （`Flicker` 的 `target ?? source`、`Uncover`/`Latent`/`Bounce` 的 `target ?? source`）都会打到**事件卡**，
    /// 而不是效果来源自身。
    ///
    /// 实测形态：敌方非人类角色**移入** JZ003 雪鸮信使所在地区 ⇒ 走 `OnMove` 收集（该时机的
    /// `ContextCard` 是移动的那张卡）⇒ 卡文写"令**雪鸮信使**闪烁"，实际却把**移入的敌方角色**潜伏＋现身了：
    ///  · 雪鸮一动不动（`VersionId` 不变）；
    ///  · 移入角色被"潜伏→现身"，`RevealCard` **重新广播 `EnterTrigger`/`UncoverTrigger`**
    ///    ⇒ 它在**纯移动**的情况下把自己的**进场触发**又跑了一遍（用户报的"移动进入却触发了进场触发"）。
    ///
    /// 判据与既有 `ResolveEntryTargetIsLost` 的 `Trigger` 分支同源（那里早就写明"不是卡目标就不做卡目标
    /// 丢失判定"）：**只有效果自己声明了卡目标，`TargetCardUid` 才当目标**。放行的三种情形：
    ///  · `TargetIsEventCard`（显式声明"作用对象就是事件卡"，XQ026/LC009/JZ041 等）；
    ///  · `TargetFor(modeIndex).Kind != None`（角色/暗藏者/附属/地区等真目标）；
    ///  · `KindAlt != None`（"角色或地区"这类二选一大类）。
    /// 其余一律返回 null ⇒ 缺省目标动词回落到"来源自身"，卡文怎么写就怎么落。
    /// </summary>
    private CardInstance ResolveTriggerTargetCard(StackEntry entry)
    {
        if (entry == null || string.IsNullOrEmpty(entry.TargetCardUid)) return null;
        var ctxCard = _cardManager?.GetInstance(entry.TargetCardUid);
        var data = entry.EffectDataEffect;
        // 无效果数据（旧系统兜底条目）⇒ 维持既有行为，不做改判。
        if (data == null) return ctxCard;
        // 显式"作用对象＝事件卡"：本条效果就是冲着引发事件的卡去的。
        if (data.TargetIsEventCard) return ctxCard;
        var spec = data.TargetFor(entry.ModeIndex);
        if (spec == null) return null;
        bool takesCardTarget = spec.Kind != TargetKind.None || spec.KindAlt != TargetKind.None;
        if (takesCardTarget) return ctxCard;
        GD.Print($"[Resolve] ⏭ {data.EffectId} 不取卡目标 ⇒ 不把触发上下文卡「{ctxCard?.PlayerTemplate?.CardName}」"
               + $"当结算目标下发（缺省目标动词将作用于来源卡自身）");
        return null;
    }

    /// <summary>
    /// 结算前目标校验（D16 目标丢失规则接驳点，A+B 统一收口）：
    /// 若卡/效果需要指定目标，但结算时目标已丢失（不存在 / 地区被移除），则"不结算、卡直接进墓地"。
    /// 按堆叠条目类别判定所需目标：
    ///  - PlayToArea（角色卡）：必须校验落点地区仍存在，否则进场失败进墓地（覆盖"地区丢失导致角色进场失败"）。
    ///  - EventToGraveyard（事务卡）：若声明取目标，则目标卡/目标地区必须仍存在。
    ///  - Attachment（附属）：结附目标必须仍存在（结附于卡则目标卡存在；结附地区则地区存在）。
    /// 返回 true 表示"目标已丢失，已送墓地，调用方应直接 return 跳过结算"。
    /// 该埋点即为后续"丢失目标反击"规则的唯一挂接处，三类卡天然兼容。
    /// </summary>
    private bool ResolveEntryTargetIsLost(StackEntry entry)
    {
        if (entry == null) return false;
        // 丢失判定前 LOG：打印条目类型、目标卡/地区、入栈目标版本号、目标当前版本号、过程早判标记，便于对照后续是否真丢失
        var _preTarget = (!string.IsNullOrEmpty(entry.TargetCardUid)) ? _cardManager?.GetInstance(entry.TargetCardUid) : null;
        GD.Print($"🔍 [丢失判定-前] 条目类型={entry.Kind}，来源={entry.SourceCardUid ?? entry.SourceCard?.UID}，" +
                 $"目标卡={entry.TargetCardUid ?? "∅"}，目标地区={entry.TargetAreaId ?? "∅"}，" +
                 $"入栈版本号={Script.IO.WebSafeText.Int(entry.TargetVersionId)}，" +
                 $"目标当前版本号={Script.IO.WebSafeText.Int(_preTarget?.VersionId ?? -1)}，" +
                 $"过程早判TargetWasLost={entry.TargetWasLost}");
        switch (entry.Kind)
        {
            case ResolveKind.PlayToArea:
            {
                // 角色卡：落点地区丢失 → 进场失败
                string area = entry.TargetAreaId ?? "";
                if (!string.IsNullOrEmpty(area) && (_areaManager == null || _areaManager.GetSlotIndex(area) == 0))
                {
                    GD.Print($"⚑ [D16] 角色卡落点地区 {area} 已丢失，进场失败 → 卡进墓地");
                    var c = entry.SourceCard ?? _cardManager?.GetInstance(entry.SourceCardUid);
                    if (c != null) _cardManager?.MoveCardToGraveyard(c);
                    return true;
                }
                return false;
            }
            case ResolveKind.SpellCopyEffect:
            case ResolveKind.EventToGraveyard:
            {
                // 【K15·多目标】逐目标版本号比对（与 `TargetCardUids` 同序）：
                // **只跳过"丢失的那一个目标"，其余照常结算**（用户 2026-09 口径）——
                // 因此这里不返回"整条不结算"，而是把已丢失的目标从条目里剔除（保留顺序与版本号对齐）后继续。
                bool isMultiTarget = entry.TargetCardUids != null && entry.TargetCardUids.Count > 0;
                if (isMultiTarget) PruneLostMultiTargets(entry);
                // 事务卡：声明取目标且目标卡丢失 → 不结算进墓地。
                // 【2026-09·用户口径】**多目标（卡文"和/或"）不走这条整条丢弃**：各目标互相独立——
                // 已丢失者由上一行逐目标剔除；已不合法者（如结算前获得屏障）由
                // `EffectEngine.PruneIllegalMultiChoices` 逐目标跳过；其余目标必须照常执行。
                // （此前多目标条目也记了 `TargetCardUid`＝第一个卡目标 ⇒ 任一目标状态变化即整条不结算，
                //   正是用户实测"JC021 仅一个目标不合法，剩下的也没执行"的根因。）
                if (!isMultiTarget && !string.IsNullOrEmpty(entry.TargetCardUid))
                {
                    if (entry.TargetWasLost || IsTargetLost(entry, entry.TargetCardUid))
                    {
                        var c = entry.SourceCard ?? _cardManager?.GetInstance(entry.SourceCardUid);
                        if (!EffectEngine.EffectsOf(c).Any(e =>
                                e.Timing == EffectTiming.OnSorceryCast && e.ContinueWithoutLostTarget))
                        {
                            GD.Print($"⚑ [D16] 事务卡目标 {entry.TargetCardUid} 已丢失，不结算 → 卡进墓地");
                            if (c != null && entry.Kind != ResolveKind.SpellCopyEffect) _cardManager?.MoveCardToGraveyard(c);
                            return true;
                        }
                        entry.TargetWasLost = true;
                    }
                }
                // 事务卡指向地区但地区丢失 → 不结算进墓地
                if (!string.IsNullOrEmpty(entry.TargetAreaId) && (_areaManager == null || _areaManager.GetSlotIndex(entry.TargetAreaId) == 0))
                {
                    var c = entry.SourceCard ?? _cardManager?.GetInstance(entry.SourceCardUid);
                    if (EffectEngine.EffectsOf(c).Any(e => e.Timing == EffectTiming.OnSorceryCast && e.ContinueWithoutLostAreaTarget))
                    {
                        GD.Print($"⚑ [D16] 事务卡目标地区 {entry.TargetAreaId} 已丢失，继续独立动作");
                        entry.TargetAreaId = "";
                        return false;
                    }
                    GD.Print($"⚑ [D16] 事务卡目标地区 {entry.TargetAreaId} 已丢失，不结算 → 卡进墓地");
                    if (c != null && entry.Kind != ResolveKind.SpellCopyEffect) _cardManager?.MoveCardToGraveyard(c);
                    return true;
                }
                return false;
            }
            case ResolveKind.Attachment:
            {
                // 附属：结附于卡则目标卡须存在；结附地区则地区须存在
                if (!string.IsNullOrEmpty(entry.TargetCardUid))
                {
                    if (entry.TargetWasLost || IsTargetLost(entry, entry.TargetCardUid))
                    {
                        GD.Print($"⚑ [D16] 附属结附目标卡 {entry.TargetCardUid} 已丢失，不结算 → 卡进墓地");
                        var c = entry.SourceCard ?? _cardManager?.GetInstance(entry.SourceCardUid);
                        if (c != null) _cardManager?.MoveCardToGraveyard(c);
                        return true;
                    }
                }
                else if (!string.IsNullOrEmpty(entry.TargetAreaId) && (_areaManager == null || _areaManager.GetSlotIndex(entry.TargetAreaId) == 0))
                {
                    GD.Print($"⚑ [D16] 附属结附目标地区 {entry.TargetAreaId} 已丢失，不结算 → 卡进墓地");
                    var c = entry.SourceCard ?? _cardManager?.GetInstance(entry.SourceCardUid);
                    if (c != null) _cardManager?.MoveCardToGraveyard(c);
                    return true;
                }
                return false;
            }
            case ResolveKind.Trigger:
            {
                // 反应触发/激活（效果型，IsCard=false）：声明取卡目标则目标卡丢失 → 仅不结算，
                // 效果来源卡【不进墓地】（规则：效果丢失目标只跳过结算，卡本身留在场上）。
                //
                // 【修复·2026-09】本判定**只在"该效果确实需要指定目标"时成立**（`Target.NeedsSelection == true`）。
                // 依据：`EffectEngine.ValidateTargetAtResolve` 对 `Kind=None || NeedsSelection==false` 的效果
                // 直接返回 `NoTarget`（跳过校验）——同一个"是否需要目标"的判据必须两处一致。
                // 此前只看"条目是否带 TargetCardUid"，而触发条目的 TargetCardUid 是**触发上下文卡**
                // （死亡触发=刚死亡的卡、反应触发=刚被使用的卡），这些卡本身会因区域移动而 BumpVersion，
                // 于是**死亡触发等"带上下文卡"的触发在结算时被整条丢弃**（`OnCardDied` 类效果永不结算）。
                var triggerSpec = entry.EffectDataEffect?.TargetFor(entry.ModeIndex);
                bool triggerNeedsTarget = triggerSpec?.NeedsSelection == true
                    && (triggerSpec.Kind != TargetKind.None || triggerSpec.KindAlt != TargetKind.None);
                if (entry.EffectDataEffect?.ContinueWithoutLostTarget == true)
                {
                    // 保留完整丢失复检（含不刷版本的迁区/属性变化），只改变本条的终止策略。
                    if (!string.IsNullOrEmpty(entry.TargetCardUid)
                        && (entry.TargetWasLost || IsTargetLost(entry, entry.TargetCardUid)))
                        entry.TargetWasLost = true;
                    return false;
                }
                // 【K24】玩家目标：目标不是卡实例（`TargetCardUid` 只是触发上下文卡），无"卡目标丢失"语义。
                if (PlayerTargetPool.IsPlayerSpec(triggerSpec)) return false;
                // 【③·2026-11-11 用户裁定"可以扩写"】**地区目标同样没有"卡目标丢失"语义**。
                // `NeedsSelection` 只说明"要选点什么"，不说明"选的是卡"：声明 `Target.Kind == Area`
                // （或 `KindAlt == Area`）的效果选的是**地区**，而 `TargetCardUid` 里躺的只是
                // **触发上下文卡**（死掉的那张／离开墓地的那张）——这些卡本身必然因死亡/离场 BumpVersion，
                // 于是整条触发在结算前被误判"目标丢失"而跳过（实测 JZ034②/JZ053②：
                // 收集成功、入栈成功、`⚑ [D16] 目标 inst_148 版本号变化 → 判丢失`，效果一枚标志都没放）。
                // 与上面 `PlayerTargetPool.IsPlayerSpec` 的例外同一思路：**不是卡目标就不做卡目标丢失判定**。
                // 地区本身是否还在由结算侧的各动作自行 fail-closed（`GetSlotIndex` 取不到就不落位）。
                bool areaTargetKind = triggerSpec?.Kind == TargetKind.Area || triggerSpec?.KindAlt == TargetKind.Area;
                bool triggerNeedsCardTarget = triggerNeedsTarget && !areaTargetKind;
                if (triggerNeedsCardTarget && !string.IsNullOrEmpty(entry.TargetCardUid))
                {
                    if (entry.TargetWasLost || IsTargetLost(entry, entry.TargetCardUid))
                    {
                        GD.Print($"⚑ [D16] 反应触发目标卡 {entry.TargetCardUid} 已丢失，仅跳过结算（效果不进墓地）");
                        return true;
                    }
                }
                return false;
            }
            default:
                GD.Print($"🔍 [丢失判定-后] 条目类型={entry.Kind}，目标卡={entry.TargetCardUid ?? "∅"}：未丢失，正常结算");
                return false;   // 其余类型（赢取地区等）无"指定目标丢失"语义
        }
    }

    /// <summary>
    /// 【K15·多目标】结算前**剔除已丢失的目标**（用户 2026-09 口径：**只跳过丢失的那一个，其余照常结算**）。
    /// 逐项按 `TargetVersionIds` 同序比对版本号（实例不存在或版本号变化＝丢失），
    /// 就地移除该项（`TargetCardUids` / `TargetVersionIds` 同步）并打日志；
    /// 全部丢失时列表清空 → 效果仍结算但无卡目标（`Move` 等动作自然跳过）。
    /// 注：**地区槽丢失**（地区不存在）仍按既有单目标 D16 口径处理（整条不结算、卡进墓地）。
    /// </summary>
    private void PruneLostMultiTargets(StackEntry entry)
    {
        for (int i = entry.TargetCardUids.Count - 1; i >= 0; i--)
        {
            string uid = entry.TargetCardUids[i];
            if (string.IsNullOrEmpty(uid)) continue;
            var card = _cardManager?.GetInstance(uid);
            int ver = (entry.TargetVersionIds != null && i < entry.TargetVersionIds.Count) ? entry.TargetVersionIds[i] : -1;
            bool lost = card == null || (ver >= 0 && card.VersionId != ver);
            if (!lost) continue;
            RecordPublicIncompleteEffect();
            GD.Print($"⚑ [D16] 多目标第 {i + 1} 个（{uid}）已丢失（{(card == null ? "实例不存在" : $"版本 {ver}→{card.VersionId}")}）→ **只跳过该目标**，其余照常结算");
            if (entry.EffectDataEffect is { SequentialSlots: true, ContinueWithoutLostTarget: true })
            {
                entry.TargetCardUids[i] = "";
                continue;
            }
            entry.TargetCardUids.RemoveAt(i);
            if (entry.TargetVersionIds != null && i < entry.TargetVersionIds.Count) entry.TargetVersionIds.RemoveAt(i);
        }
    }

    /// <summary>
    /// 【K15·多目标】逐目标丢失判定（供需要"是否仍有目标可用"的场景复用）：`TargetCardUids` 的每一项都要实例存在，
    /// 且（若登记了）版本号与 `TargetVersionIds` 同序一致。**任一目标丢失即返回 true**。
    /// 注意：结算路径已改为"只跳过丢失目标"（见 `PruneLostMultiTargets`），本方法只作查询用。
    /// </summary>
    private bool IsMultiTargetLost(StackEntry entry)
    {
        if (entry.TargetCardUids == null || entry.TargetCardUids.Count == 0) return false;
        for (int i = 0; i < entry.TargetCardUids.Count; i++)
        {
            string uid = entry.TargetCardUids[i];
            if (string.IsNullOrEmpty(uid)) continue;
            var card = _cardManager?.GetInstance(uid);
            if (card == null)
            {
                GD.Print($"⚑ [D16] 多目标第 {i + 1} 个（{uid}）实例已不存在 → 判丢失");
                entry.TargetWasLost = true;
                return true;
            }
            int ver = (entry.TargetVersionIds != null && i < entry.TargetVersionIds.Count) ? entry.TargetVersionIds[i] : -1;
            if (ver >= 0 && card.VersionId != ver)
            {
                GD.Print($"⚑ [D16] 多目标第 {i + 1} 个（{uid}）版本号变化（入栈 {ver} → 现 {card.VersionId}）→ 判丢失");
                entry.TargetWasLost = true;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 目标丢失判定（结算时唯一判定点，2026-08-11 定稿）。目标丢失相关总线已全部移除，
    /// 所有判定在此按【三段链】完成，判定为丢失时顺手置 entry.TargetWasLost 供 UI 箭头读取：
    ///  ① 实例不存在 → 丢失（兜底）。
    ///  ② 版本号比对：入栈后目标经历离场/翻面/夺控（跨区）/子类别变更等都会 BumpVersion，不一致即丢失。
    ///     例外：争夺区→争夺区移动（含跨地区、含夺控换边）【不刷版本号】，故不因此判丢，
    ///     其"本地区/敌我"语义交由第③段按入栈快照复检。
    ///  ③ TargetValidity.Check：大类区域+朝向、规则⑥本地区（发动地快照）、Friendly/Enemy 等
    ///     Restrictions 静态复检（与取目标阶段共用 CheckRestrictions，单一真相源）。
    ///  ④ RecheckTargetProperties：属性复检扩展点（保留）。
    /// </summary>
    private bool IsTargetLost(StackEntry entry, string targetUid)
    {
        if (string.IsNullOrEmpty(targetUid)) return true;
        var target = _cardManager?.GetInstance(targetUid);
        if (target == null) return true; // 实例已不存在，直接判丢失（兜底）

        // ② 状态版本号比对（D16 核心）：入栈后目标经历任何离场/翻面/子类别变更都会 BumpVersion，
        // 版本号不一致即判"目标已不是入栈时那张合法目标" → 丢失。只比是否相等，不关心变化具体内容。
        if (entry.TargetVersionId >= 0 && target.VersionId != entry.TargetVersionId)
        {
            GD.Print($"⚑ [D16] 目标 {targetUid} 状态版本号变化（入栈 {entry.TargetVersionId} → 现 {target.VersionId}），判丢失");
            entry.TargetWasLost = true;
            return true;
        }

        // ③ 结算复检（总线移除后的主判定）：版本号一致，但仍需按入栈快照复核那些"不刷版本号"的条件——
        // 规则⑥本地区（争夺区内移动不刷版本号）与 Friendly/Enemy（夺控换边不刷版本号）等。
            var structuredSource = entry.SourceCard ?? _cardManager?.GetInstance(entry.SourceCardUid);
            if (entry.Kind is (ResolveKind.EventToGraveyard or ResolveKind.SpellCopyEffect) && structuredSource?.PlayerTemplate != null)
            {
                var explicitSpecs = structuredSource.PlayerTemplate.EffectDataList
                    .Where(e => e?.Timing == EffectTiming.OnSorceryCast && e.Target?.StructuredFilter == true).ToList();
                if (explicitSpecs.Count > 0 && !explicitSpecs.Any(e => TargetValidity.MatchesPileFilter(e.Target, target)
                    || (e.Target.SpecAlt != null && TargetValidity.MatchesPileFilter(e.Target.SpecAlt, target))))
                { entry.TargetWasLost = true; return true; }
            }
            var desc = GetPrimaryTargetDesc(entry);
            if (desc != null)
            {
                var source = entry.SourceCard ?? _cardManager?.GetInstance(entry.SourceCardUid);
                var snapshot = entry.HasSourceZoneSnapshot
                    ? new Script.Manager.TargetValidity.TargetSnapshot(
                        entry.SourceZoneDetailSnapshot, entry.SourceControllerSnapshot)
                    : (Script.Manager.TargetValidity.TargetSnapshot?)null;
                var (valid, reason) = TargetValidity.Check(source, target, desc, snapshot, _playerManager);
                // 【BUG 修复·JC082 索亚之书】"选择一项"类卡把**两个目标类别**都声明在卡上
                // （角色 / 本方秘社），而"主目标描述"只取**首条** TargetRule ⇒ 结附秘社时会被
                // "角色"那条判为不合法 ⇒ 误判目标丢失 ⇒ **卡直接进弃牌堆**（用户实测）。
                // 修法与 `CardManager.IsLegalPlayTarget` 完全同源：**任一**声明命中即合法（OR 语义）。
                if (!valid && !PassesAnyDeclaredTargetDesc(entry, source, target, snapshot))
            {
                GD.Print($"⚑ [D16] 目标 {targetUid} 结算复检不合法（{reason}）：发动地快照={entry.SourceZoneDetailSnapshot}，" +
                         $"目标当前地区={target.ZoneDetailId}，来源控制者快照={entry.SourceControllerSnapshot}，目标控制者={target.ControllerId} → 判丢失");
                entry.TargetWasLost = true;
                return true;
            }
        }

        // ④ 属性二次复检（D16 需求点 3）：版本号一致（卡未被移动/翻面），但效果声明的目标属性已不满足 → 判丢失。
        TargetLossReason propReason = RecheckTargetProperties(entry, target);
        if (propReason != TargetLossReason.None)
        {
            GD.Print($"⚑ [D16] 目标 {targetUid} 属性条件不满足（{propReason}），按丢失处理");
            entry.TargetWasLost = true;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 属性二次复检（D16 需求点 3）：结算时再次确认目标满足效果声明的属性条件。
    /// 条件声明在 EffectData 上（如 RequireSubCategory / RequireMinStrength 等），由效果设计在 cs/tres 配置。
    /// 当前 EffectData 尚未内置属性条件字段，此处保留扩展点：待结构落地后读取 entry 上各 EffectData
    /// 的目标属性条件并比对 target，不满足返回对应 TargetLossReason（按丢失处理）；满足或未声明返回 None。
    /// 示例：
    ///   foreach (var ed in entryEffectDataList)
    ///       if (ed.RequireSubCategory != null && !target.CurrentSubCategories.Contains(ed.RequireSubCategory))
    ///           return TargetLossReason.Illegal;
    /// </summary>
    private TargetLossReason RecheckTargetProperties(StackEntry entry, CardInstance target)
    {
        return TargetLossReason.None;
    }

    /// <summary>
    /// 【BUG 修复·JC082】"目标的**任一**声明命中即合法"（与 `CardManager.IsLegalPlayTarget` 同款 OR 语义）。
    /// 用于 D16 结算复检：`GetPrimaryTargetDesc` 只返回**首条**声明，而"选择一项"类卡（JC082）把
    /// 角色 / 本方秘社两条声明并列在卡上 ⇒ 只按首条复检会把合法目标误判成丢失（卡进弃牌堆）。
    /// 覆盖玩家卡 `TargetRules` ∪ 事务卡 `EffectData.Target`（同样支持 `KindAlt` 的 OR）。
    /// </summary>
    private bool PassesAnyDeclaredTargetDesc(StackEntry entry, CardInstance source, CardInstance target,
        TargetValidity.TargetSnapshot? snapshot)
    {
        if (entry == null || target == null) return false;
        var src = source ?? entry.SourceCard ?? _cardManager?.GetInstance(entry.SourceCardUid);
        if (src?.PlayerTemplate is not PlayerCardData pcd) return false;
        // 【JZ072/073·2026-11-27】大类比较走 `AcceptsTargetKind`（双类别地区附属两边都算），
        // 与取目标/发动三处同解；否则结算复检会把合法目标误判丢失。
        bool Accepts(TargetKind k, bool includeCovert) => CardManager.AcceptsTargetKind(target, k, includeCovert);

        if (pcd.TargetRules != null)
        {
            foreach (var r in pcd.TargetRules)
            {
                if (r == null || r.Kind == TargetKind.None) continue;
                if (!Accepts(r.Kind, r.IncludeCovert)) continue;
                if (TargetValidity.Check(src, target, r, snapshot, _playerManager).Item1) return true;
            }
        }
        if (entry.Kind is (ResolveKind.EventToGraveyard or ResolveKind.SpellCopyEffect) && pcd.EffectDataList != null)
        {
            foreach (var e in pcd.EffectDataList)
            {
                var spec = e?.Target;
                if (spec == null || spec.Kind == TargetKind.None) continue;
                if (!Accepts(spec.Kind, spec.IncludeCovert)
                    && (spec.KindAlt == TargetKind.None || !Accepts(spec.KindAlt, spec.IncludeCovert))) continue;
                if (TargetValidity.Check(src, target, spec, snapshot, _playerManager).Item1) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 取得堆叠条目的主目标描述（ITargetDesc）。
    /// 玩家卡：首条非空 TargetRule（实现 ITargetDesc）。
    /// 事务卡：EffectDataList 中首个 Kind != None 的 Target（实现 ITargetDesc）。
    /// 取不到返回 null（调用方回退旧逻辑）。
    /// </summary>
    private ITargetDesc GetPrimaryTargetDesc(StackEntry entry)
    {
        // 【K16·模式分支】入堆叠时选定了模式 → 用**该模式**的目标声明做 D16 复检（另一模式不参与）
        if (entry.ModeIndex >= 0)
        {
            var modeTarget = entry.EffectDataEffect?.TargetFor(entry.ModeIndex);
            if (modeTarget != null && modeTarget.Kind != TargetKind.None) return modeTarget;
            var srcForMode = entry.SourceCard ?? _cardManager?.GetInstance(entry.SourceCardUid);
            if (srcForMode?.PlayerTemplate is PlayerCardData modeTmpl)
            {
                var modeEffect = MultiTargetSlots.FindModeEffect(modeTmpl, EffectTiming.OnSorceryCast);
                var mt = modeEffect?.TargetFor(entry.ModeIndex);
                if (mt != null && mt.Kind != TargetKind.None) return mt;
            }
        }

        // 反应触发（Trigger）承载的是 EffectData，目标描述直接取 entry.EffectDataEffect.Target
        // （优先于从 PlayerCardData 列表推断，因为合击/进场触发等的 Target 写在 EffectData 上）。
        if (entry.EffectDataEffect?.Target != null && entry.EffectDataEffect.Target.Kind != TargetKind.None)
            return entry.EffectDataEffect.Target;

        var src = entry.SourceCard ?? _cardManager?.GetInstance(entry.SourceCardUid);
        if (src?.PlayerTemplate is PlayerCardData pcd)
        {
            // 事务卡（EventToGraveyard）：走效果系统 Target
            if (entry.Kind is (ResolveKind.EventToGraveyard or ResolveKind.SpellCopyEffect) && pcd.EffectDataList != null)
            {
                foreach (var e in pcd.EffectDataList)
                    if (e?.Target != null && e.Target.Kind != TargetKind.None)
                        return e.Target;
            }
            // 玩家卡（角色/附属）：首条 TargetRule
            if (pcd.TargetRules != null)
            {
                foreach (var r in pcd.TargetRules)
                    if (r != null && r.Kind != TargetKind.None)
                        return r;
            }
        }
        return null;
    }

    /// <summary>事务卡的「目标玩家」随结算透传（单值补成一元素列表）。
    ///
    /// 【XQ 批F·2026-11-03】`ResolveSorcery` 只吃**按槽对齐**的玩家列表（`TargetPlayerIds`），
    /// 而普通（非多目标）事务卡的玩家目标记在**单值** `TargetPlayerId` 上 ⇒ 列表为空 ⇒ 结算端
    /// `_currentTargetPlayerId = -1` ⇒ 动作里写 `"目标玩家"` 的解析成空集、**静默什么都不做**
    /// （XQ002 轮回秘仪实测：解析失败后回落到"对手"，选了自己也照样洗对手的墓地）。
    /// 多槽效果仍以列表为准（非空时原样返回）。
    /// </summary>
    private static List<int> ResolveSorceryPlayerTargets(StackEntry entry)
    {
        if (entry == null) return null;
        if (entry.TargetPlayerIds != null && entry.TargetPlayerIds.Count > 0) return entry.TargetPlayerIds;
        if (entry.TargetPlayerId > 0) return new List<int> { entry.TargetPlayerId };
        return entry.TargetPlayerIds;   // null/空：无玩家目标，行为同改造前
    }

    /// <summary>
    /// 按结构化结算数据执行堆叠条目。当前实现：PlayToArea（角色卡放地区）。
    /// 其余类型（EventToGraveyard / Attachment / NewArea / Trigger / AmbushReveal）预留分支。
    /// </summary>
    private void ResolveEntry(StackEntry entry)
    {
        // A+B 统一收口：结算前先做目标丢失校验（D16）。目标丢失则此处已送墓地并 return。
        if (ResolveEntryTargetIsLost(entry))
        {
            RecordPublicTargetLost(entry);
            return;
        }

        // P2：同步当前回合号，供时效修正栈登记到期回合
        EE.CurrentTurn = TurnCount;

        // 【K3·死亡类·A10】触发上下文卡默认清空：只有 `ResolveKind.Trigger` 分支会按条目写入
        // （激活条目写入 null）；事务/附属/进场等结算路径一律视为"无触发上下文"，
        // 避免动作主体 `"触发卡"` 与条件判定读到上一次触发的残留上下文。
        EE.TriggerContextCard = null;
        // 【NP40】同上：标志名也默认清空，只有 `ResolveKind.Trigger` 分支按条目写入。
        EE.TriggerContextMarker = "";

        switch (entry.Kind)
        {
            case ResolveKind.PlayToArea:
            {
                var card = entry.SourceCard ?? (_cardManager?.GetInstance(entry.SourceCardUid));
                if (card == null) { GD.PrintErr($"❌ [Resolve] 找不到源卡 {entry.SourceCardUid}"); return; }
                string area = entry.TargetAreaId ?? "";
                GD.Print($"[Resolve] 角色卡 {card.PlayerTemplate?.CardName} 结算 → 放置地区 {area}");
                if (_cardManager?.MoveCardToArea(card, area) == true)
                    entry.HistoryOutcome = Script.Net.PublicHistoryOutcome.Succeeded;
                // 进场触发已下沉至 ZoneManager.MoveToArea（D37）：非场地区→争夺区自动 Emit EnterTrigger，
                // 此处不再重复广播。
                // 新效果系统桥接：注册持续效果
                EE.RegisterContinuous(card);
                break;
            }
            case ResolveKind.SpellCopyEffect:
            case ResolveKind.EventToGraveyard:
            {
                var card = entry.SourceCard ?? (_cardManager?.GetInstance(entry.SourceCardUid));
                if (card == null) return;
                // 【2026-10 用户口径·顺序】**先结算效果，再把事务卡从堆叠区置入墓地**。
                // 旧顺序是"先入墓、再结算"：效果执行时本卡已在墓地 ⇒
                // 任何"从墓地取牌"类效果（`TargetKind.Graveyard` / 候选过滤 `"墓地"`）都会
                // 把**本卡自己**列为合法候选（例：一张"将墓地一张牌加入手牌"的事务卡，能把自己拿回手牌）。
                // 现改为结算期间卡仍在堆叠区（响应窗口期本就在 Stack），结算完再落墓地 ⇒ 不会自指。
                // 语义对齐：事务卡"在堆叠上结算"——效果生效时它还没进墓地，正是规则期望的时点。
                //
                // 保证：**不论效果是否命中目标、是否抛异常，最后一定进墓地**（try/finally）；
                // 幂等：效果内部若已把本卡移走（如 D16 目标丢失分支 `EffectEngine.ResolveSorceryFrom`
                // 直接 `MoveCardToGraveyard`），下面的守卫会跳过，避免重复移动/重复广播/版本号多 bump。
                bool resolved = false;
                try
                {
                    // 新效果系统桥接（P0）：执行事务卡 F 组 EffectData（打出即结算）
                    // 【K2】把"打出时选定的目标地区"一并透传：群体动作（MassMode.AllInArea）据此确定作用地区
                    // 【K15】把"逐槽选定的卡目标（有序）"一并透传：多目标效果据此逐目标执行动作
                    // 【XQ 批F·2026-11-03】单值 `TargetPlayerId` 也要透传：此前只传多槽列表（普通事务卡该列表为空）
                    //   ⇒ 事务卡的「目标玩家」在结算时恒为 -1，"目标玩家墓地/手牌"类动作静默什么都不做。
                    //   多槽效果仍以 `TargetPlayerIds` 为准（列表非空时优先）。
                    // 【XQ 批H5·2026-11-03】结算前一刻播种"代价产出的卡"：XQ050 的 X 取自**牺牲掉的那个资产**。
                    //   不在 `PlayCard` 里登记，是因为牺牲角色会广播死亡触发，中介若有别的跨动作取值效果先结算，
                    //   会把这份"代价产出"提前消费掉（串值）；此处紧贴本次结算，中间不插任何其它效果。
                    if (!string.IsNullOrEmpty(entry.ExtraCostCardUid))
                    {
                        var costProduct = _cardManager?.GetInstance(entry.ExtraCostCardUid);
                        if (costProduct != null || entry.ExtraCostPrintedCost.HasValue)
                        {
                            EE.NoteCostProduct(costProduct, entry.ExtraCostPrintedCost);
                            GD.Print($"[TurnManager] ↻ 【代价产出】{card.PlayerTemplate?.CardName} 的额外费用牺牲了 " +
                                     $"{entry.ExtraCostCardUid}（印刷费用 {entry.ExtraCostPrintedCost ?? costProduct?.PlayerTemplate?.Cost}）→ 播种给本次结算");
                        }
                        else
                        {
                            GD.PrintErr($"⚠ [TurnManager] 代价卡 {entry.ExtraCostCardUid} 已取不到实例 → 本次 X 取不到（fail-closed）");
                        }
                    }
                    // 【NP02-E·2026-11-21】"选择两项，你可以重复选择同一项"：**逐项独立**结算。
                    // 为什么必须在 `ResolveSorcery` 之前分流：`ResolveSorcery` 只认单个 `modeIndex`
                    // （多模式下它是 -1 ⇒ 会退化成"卡级 Target/Actions"，整条效果一次都不跑）。
                    var placement = entry.HandPlacementChoice;
                    if (placement != null && !IsCurrentHandPlacementChoice(entry.ControllerId, placement))
                    {
                        GD.Print($"[Resolve] {card.EffectiveCardName} 宣告选中的手牌已失效");
                        return;
                    }
                    if (entry.HistoryOutcome != Script.Net.PublicHistoryOutcome.Incomplete)
                        entry.HistoryOutcome = Script.Net.PublicHistoryOutcome.Succeeded;
                    if (entry.ModePicks != null && entry.ModePicks.Count > 0)
                        ResolveMultiModePicks(entry, card);
                    else
                        EE.ResolveSorcery(card, placement?.Uid ?? (entry.TargetWasLost ? null : entry.TargetCardUid),
                            placement?.Version ?? entry.TargetVersionId, entry.TargetAreaId ?? "",
                            entry.TargetCardUids, entry.ModeIndex, ResolveSorceryPlayerTargets(entry), entry);
                    resolved = true;
                }
                finally
                {
                    // 【FIX06·2026-11-14】送墓必须在**整条效果链完成之后**：
                    // `ResolveSorcery` 是同步签名，挂起时它只是"提前返回"，并不代表结算结束。
                    // 挂起 ⇒ 登记待清理 + 把收尾权交给续算链（`_resolveDeferred`，与地区归位同款）；
                    // 链真正跑完时由 `OnEngineChainSettled` → `FlushPendingSorceryCleanup()` 一次性送墓。
                    if (entry.Kind == ResolveKind.SpellCopyEffect)
                    {
                        _resolveDeferred = EE?.HasPendingSettlement == true;
                    }
                    else if (EE != null && EE.HasPendingSettlement)
                    {
                        GD.Print($"[Resolve] 事务卡 {card.PlayerTemplate?.CardName} 效果链挂起（等待选择/确认）"
                                 + $"→ 暂不送墓，收尾权交给续算链（当前 {card.CurrentZone}）");
                        _pendingSorceryCleanup.Add((card, resolved ? entry : null));
                        _resolveDeferred = true;
                    }
                    else
                    {
                        CleanupSorcery(card, resolved ? entry : null);
                    }
                }
                break;
            }
            case ResolveKind.Attachment:
            {
                var card = entry.SourceCard ?? (_cardManager?.GetInstance(entry.SourceCardUid));
                if (card == null) { GD.PrintErr($"❌ [Resolve] 找不到附属源卡 {entry.SourceCardUid}"); return; }

                // 【秘密计划·2026-11-09 用户口径】打出时选了「秘密打出」⇒ 落位后立刻翻为背面朝上。
                // 只改**可见性**（对手只画卡背），规则状态一律不动：效果照常生效、照常参与计数与目标筛选。
                // 必须在这里（结算落位时）而不是入堆叠时设：堆叠期间双方都要看得见这张牌是什么，
                // 否则响应窗口里会出现"一张不知名的卡在堆叠上"。
                if (entry.PlayFaceDown && SecretPlanRule.IsSecretPlan(card))
                    SecretPlanRule.SetFaceDown(card, true, "秘密打出");

                string targetCardUid = entry.TargetCardUid;
                string targetAreaId = entry.TargetAreaId;

                if (!string.IsNullOrEmpty(targetCardUid))
                {
                    // 结附于场上某张卡：建立双向结附关系，附属随目标所在地区
                    var target = _cardManager?.GetInstance(targetCardUid);
                    if (target == null) { GD.PrintErr($"❌ [Resolve] 附属目标卡不存在 {targetCardUid}，附属进墓地"); _cardManager?.MoveCardToGraveyard(card); return; }

                    if (EffectEngine.IsAttachmentBlocked(card, target))
                    {
                        GD.Print($"[Resolve] {target.PlayerTemplate?.CardName} 禁止此附属结附，{card.PlayerTemplate?.CardName} 进墓地");
                        _cardManager?.MoveCardToGraveyard(card);
                        return;
                    }

                    // 结附于秘社（CouncilZone 实例）：与"结附于卡"同属双向绑定模式，
                    // 但秘社实例无 ZoneDetailId（不在争夺区），不能走 MoveCardToArea（会落入空地区 UID 而脱离管理）。
                    // 改为进 AttachedZone 并保留 AttachedTo 绑定：
                    // 既让 UI 经 ArrangeAllAttachments 挂在秘社实例上排布，也让秘社离场时
                    // 由 DetachAttachmentsToGraveyard / ClearAttachments 自动连带附属进墓地（绑定到秘社实例语义）。
                    // 【判据㉙】统一走 `ZoneManager.AttachAndRegister`（移动 → 绑定 → **登记持续效果**）：
                    // 本分支历史上直接 `break` 跳过了登记 ⇒ 结附秘社的附属持续/激活效果全部失效（JC082 收藏实测）。
                    if (target.CurrentZone == CardZone.CouncilZone)
                    {
                        _zoneManager?.AttachAndRegister(card, target, "");
                        if (card.CurrentZone == CardZone.AttachedZone)
                            entry.HistoryOutcome = Script.Net.PublicHistoryOutcome.Succeeded;
                        GD.Print($"[Resolve] 附属 {card.PlayerTemplate?.CardName} 结附于秘社 {target.CouncilTemplate?.CardName ?? target.UID}（玩家{card.ControllerId} 秘社区）");
                        break;
                    }

                    // 【JC081】"除装备与祝福外不受附属"（结算兜底，与打出阶段共用同一判定实现）
                    {
                        string whitelist = EffectEngine.GetAttachSubCategoryWhitelist(target);
                        if (whitelist != null && !EffectEngine.PassesAttachWhitelist(card, whitelist))
                        {
                            GD.Print($"❌ [Resolve] 目标 {target.PlayerTemplate?.CardName} 只受『{whitelist}』类附属结附，"
                                   + $"{card.PlayerTemplate?.CardName} 进墓地");
                            _cardManager?.MoveCardToGraveyard(card);
                            return;
                        }
                    }
                    // 【判据㉙】统一走 `ZoneManager.AttachAndRegister`（移动 → 绑定 → 登记持续效果）。
                    // 注：内部保持"先移动、后绑定"的历史顺序（避免 DetachAttachmentsToGraveyard 递归）。
                    _zoneManager?.AttachAndRegister(card, target);
                    GD.Print($"[Resolve] 附属 {card.PlayerTemplate?.CardName} 结附于 {target.PlayerTemplate?.CardName}（地区 {target.ZoneDetailId}）");
                }
                else if (!string.IsNullOrEmpty(targetAreaId))
                {
                    // 结附于地区：作为该地区独立卡处理（UI 与角色一致排在 PlayerXArea）。
                    // 必须走 AttachedZone（CurrentZone=AttachedZone），而非 MoveCardToArea（CurrentZone=AreaZone）。
                    // 原因：结附地区的附属无宿主(AttachedTo==null)，赢取地区时无法由宿主 MoveToDeckBottom 连带，
                    // 而 ResolveAreaWon 第2步专门遍历 AttachedZone 且 AttachedTo==null 的卡回库底。
                    // 若误入 AreaZone，则会被"IsAttached 跳过"且 AttachedZone 查不到 → 卡脱离区域管理而消失。
                    // 【判据㉙】同样收口到单点（host=null，ZoneDetailId=目标地区）。
                    _zoneManager?.AttachAndRegister(card, null, targetAreaId);
                    GD.Print($"[Resolve] 附属 {card.PlayerTemplate?.CardName} 结附于地区 {targetAreaId}");
                }
                else
                {
                    GD.PrintErr($"❌ [Resolve] 附属 {card.PlayerTemplate?.CardName} 无合法目标，进墓地");
                    _cardManager?.MoveCardToGraveyard(card);
                }
                if (card.CurrentZone == CardZone.AttachedZone)
                    entry.HistoryOutcome = Script.Net.PublicHistoryOutcome.Succeeded;
                break;
            }
            case ResolveKind.NewArea:
            {
                var card = entry.SourceCard ?? _cardManager?.GetInstance(entry.SourceCardUid);
                if (card?.CurrentZone != CardZone.Stack) break;
                if (_zoneManager?.PlaceTaskArea(card, entry.OwnerId) != true)
                    _cardManager?.MoveCardToGraveyard(card);
                else
                    entry.HistoryOutcome = Script.Net.PublicHistoryOutcome.Succeeded;
                break;
            }
            case ResolveKind.Trigger:
            {
                // 新效果系统触发（EffectData）：优先按其执行（实现"效果入堆叠"后由本分支结算）
                if (entry.EffectDataEffect != null)
                {
                    var src = string.IsNullOrEmpty(entry.SourceCardUid) ? null : _cardManager?.GetInstance(entry.SourceCardUid);
                    src ??= _zoneManager?.ResolveCoreAreaEffectSource(entry.OwnerId, entry.StackEffect?.Source);
                    var tgt = ResolveTriggerTargetCard(entry);
                    if (entry.FromActivation && entry.EffectDataEffect.Target?.SpecAlt?.Kind == TargetKind.Area
                        && !string.IsNullOrEmpty(entry.TargetAreaId))
                        tgt = _areaManager?.GetAreaInstance(entry.TargetAreaId);
                    if (entry.TargetWasLost && entry.EffectDataEffect.ContinueWithoutLostTarget) tgt = null;
                    // 结算前校验来源卡版本号未变（RequireSourceVersionUnchanged）：来源卡版本号已变（离场/翻面/进手牌/进墓地等）
                    // 则跳过结算。争夺区→争夺区移动不 BumpVersion，故不影响。
                    if (entry.EffectDataEffect.RequireSourceVersionUnchanged && entry.SourceVersionId >= 0
                        && (src == null || src.VersionId != entry.SourceVersionId))
                    {
                        GD.Print($"[Resolve] 跳过结算（来源卡版本号已变）: {entry.EffectDataEffect.EffectId}, "
                            + $"入栈版本号={Script.IO.WebSafeText.Int(entry.SourceVersionId)}, "
                            + $"来源当前版本号={Script.IO.WebSafeText.Int(src?.VersionId ?? -1)}, "
                            + $"src是否为null={(src == null)}, 来源当前区域={src?.CurrentZone.ToString() ?? "∅"}（版本变动⇒效果丢失）");
                        break;
                    }
                    GD.Print($"[Resolve] 触发/激活效果（EffectData）结算: {entry.EffectDataEffect.EffectId}, 来源={src?.PlayerTemplate?.CardName}, 来源UID={entry.SourceCardUid}, src是否为null={(src == null)}, src.OwnerId={src?.OwnerId}, 目标={tgt?.PlayerTemplate?.CardName}");
                    // 【K23】触发类能力的次数上限（每张卡·每回合·每能力）：在**结算前**检查并登记，
                    // 使"同一批次收集到多条同源触发（如同时死亡）"也最多只结算到上限。
                    //
                    // ⚠【K23/A57·双重计数修复】**激活类条目（entry.FromActivation）必须跳过这一段**：
                    // 激活能力的计数已在"发动被接受"那一刻由 `EffectEngine.ActivateAbility` 登记
                    // （语义＝发动被接受即计数，与结算成功与否无关）。若这里再查一次，
                    // `MaxUsesPerTurn/MaxUsesPerGame = 1` 的能力**首次结算就会被自己刚登记的 1 次判成"已达上限"而整条跳过**
                    // （实测：MSJC001 行动4 首发动即被跳过；JC031/JC032/JC069/JC093 同样受影响）。
                    if (!entry.FromActivation)
                    {
                        if (!entry.EffectDataEffect.CountTriggerUseOnPush && src != null
                            && src.IsAbilityLimitReached(entry.EffectDataEffect.EffectId, entry.EffectDataEffect.MaxUsesPerTurn))
                        {
                            GD.Print($"[Resolve] ⏹ 次数上限：{entry.EffectDataEffect.EffectId} 本回合已发动 " +
                                     $"{src.GetAbilityUsesThisTurn(entry.EffectDataEffect.EffectId)} 次（上限 {entry.EffectDataEffect.MaxUsesPerTurn}）→ 跳过本次结算");
                            break;
                        }
                        // 【A57】每局游戏次数上限（如 MSJC001 行动4"每局游戏只能发动一次"）：与每回合上限**同点先检查**
                        // （必须在登记之前，否则"已达上限"仍会把本回合计数 +1）
                        if (src != null && src.IsGameAbilityLimitReached(entry.EffectDataEffect.EffectId, entry.EffectDataEffect.MaxUsesPerGame))
                        {
                            GD.Print($"[Resolve] ⏹ 每局次数上限：{entry.EffectDataEffect.EffectId} 本局已发动 " +
                                     $"{src.GetAbilityUsesThisGame(entry.EffectDataEffect.EffectId)} 次（上限 {entry.EffectDataEffect.MaxUsesPerGame}）→ 跳过本次结算");
                            break;
                        }
                        if (!entry.EffectDataEffect.CountTriggerUseOnPush)
                            src?.MarkAbilityUsedThisTurn(entry.EffectDataEffect.EffectId);
                        if (src != null) src.MarkAbilityUsedThisGame(entry.EffectDataEffect.EffectId);
                    }
                    // entry.WinnerId：对抗获胜方玩家 ID（威名等"X对抗获胜"触发由 TriggerRegistry 收集时经
                    // StackEffectInstance.WinnerId → PushTriggerToStack 写入），透传给 ResolveEffect 供 WinnerIsSelf 判定。
                    // 【K24】entry.TargetPlayerId：入堆叠时锁定的目标玩家号（激活类玩家目标效果用）。
                    // 【K3·死亡类·A10】把"引发本次触发的卡"（＝`TriggerContext.ContextCard`，如刚死亡的角色）
                    // 下发给引擎：动作主体 `"触发卡"` / `"死亡角色"` 据此解析（JC105 把死亡角色封印到目标角色上）。
                    // 来源：`StackEffectInstance.TargetCardUid`（收集时写入 ContextCard.UID）。注意
                    // `entry.TargetCardUid` 在有玩家选定目标时会被覆盖为目标卡，故必须从 `StackEffect` 取。
                    EE.TriggerContextCard = string.IsNullOrEmpty(entry.StackEffect?.TargetCardUid)
                        ? null
                        : _cardManager?.GetInstance(entry.StackEffect.TargetCardUid);
                    // 【NP40·2026-11-17】把"本次事件携带的标志名"下发给引擎（供 `CopyCounter` 的 `"$本次标志"`）。
                    // 与 `TriggerContextCard` 同一位置、同一生命周期；非触发条目/非标志事件 ⇒ 置空。
                    EE.TriggerContextMarker = entry.EventMarker ?? "";
                    // 【2026-11-01·批次五·多目标槽】**堆叠结算阶段必须把入栈时锁定的逐槽选择还原出来**：
                    // 旧实现在这里传 `choices: null` ⇒ 多槽能力结算时 `MultiTargetSlots.Validate` 一律报
                    // "『…』是必选目标，必须先选择" ⇒ **整条效果不结算**（哨兵②入栈成功、解栈后角色纹丝不动）。
                    // 玩家卡的"逐槽多目标"走 `ResolveSorcery`（事件卡路径）本来就传了 `TargetCardUids`，
                    // 只有"激活类条目"这条 Trigger 路径漏了 —— 秘社多槽能力正是走这里。
                    //
                    // 【2026-11-01·哨兵② 用户口径】"移动角色**以暗藏者为目标**…会因为这个暗藏者版本号变动
                    // 效果丢失"——多槽条目结算前必须**逐目标比对版本号**（与事务卡 `EventToGraveyard` 路径同款），
                    // 把"版本号已变动（翻面/离场）"的槽从 `TargetCardUids` 剔除 ⇒ 重建出的 `choices` 里该槽留空 ⇒
                    // `Move{"目标","目标2所在地区"}` 读不到槽②卡（目的地为空）⇒ 移动不发生＝效果丢失。
                    if (Script.Manager.MultiTargetSlots.IsMultiTarget(entry.EffectDataEffect)
                        && entry.TargetCardUids != null && entry.TargetCardUids.Count > 0)
                    {
                        PruneLostMultiTargets(entry);
                    }
                    var slotChoices = Script.Manager.MultiTargetSlots.IsMultiTarget(entry.EffectDataEffect)
                        ? Script.Manager.MultiTargetSlots.Reconstruct(entry.EffectDataEffect,
                            entry.TargetAreaId, entry.TargetCardUids, entry.TargetPlayerIds)
                        : null;
                    if (entry.HistoryOutcome != Script.Net.PublicHistoryOutcome.Incomplete)
                        entry.HistoryOutcome = Script.Net.PublicHistoryOutcome.Succeeded;
                    // 【DQ029·2026-11-04】把**入堆叠时锁定**的逐位玩家"从手中免费放置"选择交给引擎结算
                    // （无该动作时传空 ⇒ 顺带清空，避免上一条目的选择串到本条）。
                    // 【NP02-E·2026-11-21】"选择两项，你可以重复选择同一项"：**逐项独立**结算。
                    // 必须挡在下面单模式结算之前：`entry.ModeIndex` 此时是 -1（多模式不写单下标），
                    // 直接走 `ResolveEffect(..., -1)` 会拿到卡级 Target/Actions（＝整条效果一次都不跑）。
                    if (entry.ModePicks != null && entry.ModePicks.Count > 0)
                    {
                        ResolveMultiModePicks(entry, src);
                        break;
                    }
                    EE.SetPendingFreePlaceChoices(entry.FreePlaceChoices);
                    // 【JZ016·2026-11-27】把**触发时来源地区快照**一并下发：准备步骤这类触发在收集后
                    // 来源可能已被牺牲/移动，结算时的 `source.ZoneDetailId` 不再是"触发那一刻"的地区，
                    // 「本地区」类动作（GenerateToken/DestroyArea 等）必须按快照走。
                    var resolvingEffect = EffectEngine.CompileOrderedActivationModeActions(entry.EffectDataEffect, entry.OrderedActivationModes);
                    EE.ResolveEffect(resolvingEffect, src, tgt, entry.TargetAreaId ?? "", entry.WinnerId, entry.TargetVersionId, entry.EventAmount, slotChoices, entry.ModeIndex, entry.TargetPlayerId, entry.SourceVersionId, entry.ContextCardVersionId, entry.SealedHostLock, entry.AttachHostLock, entry.OptionalTargetSkipped, entry.FromActivation ? entry.SourceZoneDetailSnapshot : entry.StackEffect?.SourceAreaAtTrigger,
                        entry.FromActivation ? entry.ControllerId : TriggerChooserSeat(entry.StackEffect), entry.StackEffect?.DeathVersion, entry.PaidSacrifice, entry.CardPayment, entry.LeftAttachedRefs,
                        coreAbilityDeclaration: entry);
                    break;
                }

                var trig = entry.StackEffect;
                GD.Print($"[Resolve] 触发效果结算分支（兜底）: {entry.EffectText}, Source={trig?.Source?.PlayerTemplate?.CardName}");
                // 旧系统 ICardTriggerBehavior.Resolve 路径已随旧系统迁移删除；
                // 所有触发现由 EffectDataEffect 分支经 EffectEngine.Instance.ResolveEffect 结算（见上文）。
                // 此处仅作兜底日志，不再有脚本结算分支。
                break;
            }
            case ResolveKind.AmbushReveal:
            case ResolveKind.AmbushRevealAreaAttachment:
            {
                var card = entry.SourceCard ?? (_cardManager?.GetInstance(entry.SourceCardUid));
                if (card == null) { GD.PrintErr($"❌ [Resolve] 找不到现身源卡 {entry.SourceCardUid}"); return; }
                string areaId = entry.TargetAreaId ?? card.ZoneDetailId ?? "";
                // 【需求1②】回地区同样保留横置：跨堆叠现身全程保留横置状态（显式捕获/还原双保险）。
                bool revealWasTapped = card.IsTapped;
                // 回地区：fromZone=Stack != AreaZone → ZoneManager.MoveToArea 自动触发 EnterTrigger（D37，回地区进场为正常情况）
                bool asAreaAttachment = entry.Kind == ResolveKind.AmbushRevealAreaAttachment;
                bool placed;
                if (asAreaAttachment)
                {
                    areaId = ConfusionEntryRule.ResolveLanding(card, areaId, _areaManager?.GetOrderedAreaUids(),
                        RandomSource, area => EE?.IsEntryBlockedByOrgRule(card, area) == true, EE);
                    if (string.IsNullOrEmpty(areaId) || _areaManager?.GetAreaInstance(areaId) == null)
                    {
                        _cardManager?.MoveCardToGraveyard(card);
                        break;
                    }
                    _zoneManager?.AttachAndRegister(card, null, areaId, revealing: true);
                    placed = card.CurrentZone == CardZone.AttachedZone;
                    _cardManager?.CheckLethalOnEntry(card);
                }
                else
                    placed = _cardManager?.MoveCardToArea(card, areaId) == true;
                // 【JZ-RF01·2026-11-23】只补"原本就横置"的情形，**绝不反向覆写**：
                // `MoveToArea` 已按迟缓（`SlowKeywordRule.ApplyOnEntry`）把角色横置，旧写法
                // `SetTapped(revealWasTapped)` 会把迟缓刚落下的横置再改回未横置
                //（用户实测：JZ017 月华独角兽付费现身不横置）。还原的语义是"横置别丢"，不是"横置按旧值"。
                if (revealWasTapped) card.SetTapped(true);
                // 【FIX08·2026-11-14】**现身触发的地区上下文必须取最终落点**：卡带「混乱」时
                // `ZoneManager.MoveToArea` 会把落点随机改判（`areaId` 只是原始落点），若这里仍拿
                // 原地区广播，本地区限定类现身触发会按"错的地区"结算（用户口径：现身也随机进入地区）。
                string settledAreaId = card.CurrentZone is CardZone.AreaZone or CardZone.AttachedZone
                                       ? (card.ZoneDetailId ?? areaId)
                                       : (card.LastDeathAreaUid ?? areaId);
                if (placed)
                {
                    entry.HistoryOutcome = Script.Net.PublicHistoryOutcome.Succeeded;
                    RecordHistoryEffectDetail(HistoryAreaName(settledAreaId) is string area
                        ? $"现身落入{area}" : "现身落位");
                }
                // 额外广播现身触发信号（UncoverTrigger），满足核心需求 6.3「视作角色/附属」的现身时机
                _triggerEmitPoints?.UncoverTrigger(card, card.ControllerId, settledAreaId,
                    asAreaAttachment ? CardZone.AttachedZone : CardZone.AreaZone);
                GD.Print($"[Resolve] 暗藏者 {card.PlayerTemplate?.CardName} 现身结算 → 回地区 {settledAreaId}（EnterTrigger + UncoverTrigger）");

                break;
            }
            case ResolveKind.AreaWon:
            {
                if (_areaManager == null)
                {
                    GD.PrintErr("❌ [Resolve] AreaWon 但 AreaManager 未注入");
                    break;
                }

                // 【6-1·2026-11-08】步骤3「区内卡回各自牌库底」的顺序由**拥有者**决定（规则书第 3 步原文）
                // ⇒ 结算前要问双方。返回 true ＝ 已挂起（请求已下发，回包后走回调续算）：
                //   · 本方法必须**立刻 return**，否则会在"顺序还没回来"的情况下把卡按默认序归底；
                //   · `ResolveStackTop` 也会因本方法 return 而跳过收尾（TryStartAreaWin / 解原子锁 /
                //     免费打出队列）⇒ 由回调里的 `OnEngineChainSettled()` 统一补做（该方法的注释写明
                //     就是为"挂起时 ResolveStackTop 已提前 return"而存在）。
                //   · 等待期间原子锁保持（AreaManager 用 `HoldDecisionAsync` 持锁），对手不能出牌/让过。
                if (_areaManager.TryDeferResolveAreaWonForOrdering(entry.WonAreaUid, entry.WinnerId, () =>
                    {
                        // 🔴 收尾必须在 `finally`：`CollectAndDispatchAreaWinTriggers` 里会走触发管线
                        //    （可能抛异常，例如赢取触发的目标已失效）。一旦它抛而没进 finally，
                        //    `OnEngineChainSettled()` 就不会执行 ⇒ 原子锁永不释放、免费打出队列不跑、
                        //    快照不推 ⇒ 整局卡死（玩家视角："顺序都选完了，什么都不动"）。
                        try
                        {
                            CollectAndDispatchAreaWinTriggers(entry);
                        }
                        catch (System.Exception ex)
                        {
                            GD.PrintErr($"[6-1] ⚠ 赢取触发派发异常：{ex.GetType().Name}: {ex.Message}"
                                + "（跳过步骤5，但收尾照常执行，绝不能让整局卡死）");
                        }
                        finally
                        {
                            OnEngineChainSettled();
                        }
                    }, EE))
                {
                    // 🔴 通知 `ResolveStackTop` 跳过同步收尾（否则它会立刻再入一个重复的 AreaWon 条目 ⇒ 卡死）。
                    _resolveDeferred = true;
                    GD.Print($"[6-1] 地区 {entry.WonAreaUid} 赢取结算挂起：等待双方归位顺序");
                    return;
                }

                _areaManager.ResolveAreaWon(entry.WonAreaUid, entry.WinnerId);
                CollectAndDispatchAreaWinTriggers(entry);
                break;
            }
            default:
                GD.Print($"[Resolve] 未处理的结算类型 {entry.Kind}");
                break;
        }
    }

    /// <summary>
    /// 【赢取地区触发·步骤5·2026-11-08 抽成独立方法】被赢走地区若带"赢取触发"效果：收集为
    /// `StackEffectInstance` 触发，交标准触发管线 `RunTriggerPhase`（与 `OnAreaWon` 等所有触发效果同一通道）处理：
    ///   · 触发排序/选序弹窗中把效果"加入堆叠"＝玩家选择发动；玩家"拒绝加入堆叠"（网关 Cancel）＝不发动。
    ///     不做额外"是否发动"确认弹窗——加入堆叠本身即＝选择"是"，与其他触发效果口径完全一致。
    ///   · 强制触发（`EffectData.Forced`＝true）在联机网关路径 `ForceChoice=true`，不可放弃。
    ///   · 入栈后由 `ResolveEffect` 直接结算（不二次询问）。
    ///
    /// **为什么抽出来（6-1）**：步骤3 归位顺序要等玩家回包 ⇒ `AreaWon` 结算可能挂起，
    /// 步骤5 必须能在**回包之后的回调里**补跑（同步路径与挂起路径共用同一份实现，避免两条路径漂移）。
    /// 调用时机的前提：步骤2~4（计分/卡归位/换新地区）已结算完，本地区实例已在赢取者计分区。
    /// </summary>
    private void CollectAndDispatchAreaWinTriggers(StackEntry entry)
    {
        var wonInst = _cardManager?.GetInstance(entry.WonAreaUid);
        var effects = wonInst?.PlayerTemplate?.IsTaskArea == true
            ? wonInst.PlayerTemplate.EffectDataList : wonInst?.AreaTemplate?.EffectDataList;
        if (effects == null || effects.Count == 0) return;

        var collected = new List<Script.Data.Effects.StackEffectInstance>();
        foreach (var e in effects)
        {
            if (e == null || e.Timing != EffectTiming.AreaWinTrigger) continue;
            collected.Add(new Script.Data.Effects.StackEffectInstance
            {
                UID = Script.Data.Effects.StackEffectInstance.NewTriggerUid(),
                Source = wonInst,
                OwnerPlayerId = entry.WinnerId,
                ControllerId = entry.WinnerId,
                EffectDataRef = e,
                WinnerId = entry.WinnerId,
                GateEvent = nameof(EffectTiming.AreaWinTrigger),
                GateSourceZone = wonInst.CurrentZone,
                GateSourceVersion = wonInst.VersionId,
                GateEventCardUid = wonInst.UID,
                TargetAreaId = entry.WonAreaUid,
                SourceAreaAtTrigger = entry.WonAreaUid,
                // 【地区卡批次2·2026-11·DQ009】声明 `Target{Kind=Area}` 的赢取触发要在入堆叠前
                // 让玩家**选一个地区**（`GetValidTargetUidsForTrigger` 的地区分支靠这个标记分流）。
                // 此前这条收集路径没有赋该标记 ⇒ 地区目标会被当成"卡目标"走 `GetLocalZoneTargets`，
                // 表现为"选不出地区 / 选到卡"。
                IsAreaTarget = e.Target != null && e.Target.Kind == TargetKind.Area,
            });
        }
        if (collected.Count == 0) return;

        GD.Print($"⚑ [AreaWin] 地区 {entry.WonAreaUid} 带 {collected.Count} 条赢取触发效果，交标准触发管线（赢取者 P{entry.WinnerId}）");
        RunTriggerPhaseDispatch(collected);
    }

    /// <summary>
    /// 玩家打出卡牌。完整流程：阶段检查→行动权校验→能量校验→扣费→移动卡牌到目标区域
    /// 返回 true 表示出牌成功，UI 层据此决定是否移动 UI 元素。
    /// targetUid：目标地区 UID（角色落点 / 附属结附地区 / 事务指向地区时使用）。
    /// targetCardUid：目标卡 UID（附属结附于卡 / 事务指向场上卡时使用，可为空）。
    ///
    /// 【K15·多目标】`multiChoices`：声明了 `EffectData.TargetSlots` 的卡（如 JC021「选择目标本方角色和/或目标敌方角色，
    /// 移动到目标地区」）逐槽选择的结果。非空时以它为准（`targetUid`/`targetCardUid` 由它派生），
    /// 并在**付费之前**完成合法性校验（必选槽 / 至少 `MinChosenSlots` 个 / 禁止原地移动…）——不合法则整次打出失败。
    /// </summary>
    /// <summary>
    /// 【P3】卡是否具有某关键字（**当前有效**）：运行期授予（`HasKeyword`）∪ 卡面固有声明（`HasInherentKeyword`）。
    /// 【2026-09 用户口径·通用】背面朝上的卡（暗藏者）不提供其效果 ⇒ 卡面词条休眠，故走 `HasActiveKeyword`；
    /// 手牌/牌库等跨区语义（本方法两处消费点都在**手牌期**）不受影响（非暗藏 → 仍读卡面）。
    /// 消费点：隐匿（打出门禁）、非资产（建立资产门禁）。
    /// </summary>
    private static bool HasCardKeyword(CardInstance card, PlayerCardData tmpl, string keyword)
        => card != null && card.HasActiveKeyword(keyword);

    /// <summary>
    /// 【K15·多目标·联机】服务端驱动的多目标打出流程（用户 2026-09 口径）：
    /// **逐槽下发 `MultiTargetSlot` 请求 → 最后下发 `ConfirmTargets` 确认 → 确认后才 `PlayCard` 入堆叠**。
    ///  · 每槽候选由服务端（`MultiTargetSlots.CollectSlot`）权威计算后随请求下发（含展示引用）；
    ///  · 回包 `SelectedUid` 为空串＝该槽留空（可留空的槽）；`Cancelled=true`＝取消整次打出；
    ///  · 组合不合法（必选槽未选 / 少于 `MinChosenSlots` / 禁止原地移动…）→ 整次打出失败（不扣费）；
    ///  · 确认面板被取消/超时 → 整次打出失败（不扣费、卡留手牌）；
    ///  · 期间持有原子锁（与单机模态窗口语义一致），并在完成后触发
    ///    `OnAsyncSettlementCompleted`（联机由 `MatchHost` 据此下发最新快照）。
    /// 返回 true 表示"已完成一次多目标打出"（成功入堆叠）；false＝被玩家取消或校验失败。
    /// </summary>
    public async System.Threading.Tasks.Task<bool> PlayMultiTargetCardAsync(int playerId, string cardUid,
        bool freePlay = false)
    {
        var instance = _cardManager?.GetInstance(cardUid);
        var tmpl = instance?.PlayerTemplate;
        var effect = MultiTargetSlots.FindMultiTargetEffect(tmpl, EffectTiming.OnSorceryCast);
        if (effect == null || !HasGateway)
            return PlayCard(playerId, cardUid, null, null, null, -1, null, null, freePlay, freePlay);   // 非多目标卡 / 无网关：退回既有路径

        var choices = new System.Collections.Generic.List<TargetChoice>();
        for (int i = 0; i < effect.TargetSlots.Count; i++) choices.Add(TargetChoice.Empty);
        string contextId = $"mt_{playerId}_{TurnCount}_{++_multiTargetContextSeq}";

        // 【2026-09 用户口径 JC062/JC021】**"一个窗多选"形状**（`ClassifyShape == FieldMultiPick`：
        // 全槽＝地区槽或"场上看得见的卡槽"，且至少一个卡槽）⇒ 服务端**一次性聚合下发全部候选**
        // （`Kind.FieldMultiPick`），客户端用与单机 `Arena.TryPromptFieldMultiPick` **同款**的
        // "一个窗 + 场上高亮 + 左键选择/右键取消 + 确认/取消"回答；该请求的**确认就是最终确认**
        // ⇒ 不再另发逐槽请求、也不再另发确认面板（用户口径："JC062 只需要一个提示框"）。
        // 其余形状（含区域牌堆槽，如 JC092/JC133 的墓地角色牌）仍走下面的逐槽 + 确认面板流程。
        {
            var plan = MultiTargetSlots.FieldPickPlan.Build(effect, instance, playerId, _zoneManager,
                _cardManager, _playerManager, _areaManager);
            if (plan != null)
                return await PlayFieldMultiPickAsync(playerId, instance, effect, plan, contextId, freePlay);
        }

        BeginAtomicSection();
        try
        {
            for (int i = 0; i < effect.TargetSlots.Count; i++)
            {
                var cand = MultiTargetSlots.CollectSlot(effect, i, playerId, choices, _zoneManager,
                    _cardManager, _playerManager, instance, _areaManager);
                var req = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = Script.Net.ChoiceRequest.Kind.MultiTargetSlot,
                    SourceUid = instance?.UID,
                    SlotIndex = i,
                    SlotCount = effect.TargetSlots.Count,
                    SlotOptional = cand.Optional,
                    SlotLabel = cand.Label,
                    Prompt = $"请选择{cand.Label}（第 {i + 1}/{effect.TargetSlots.Count} 个目标槽）",
                    ForceChoice = !cand.Optional,   // 必选槽：客户端不提供"留空"（但仍可整次取消）
                    OrderContextId = contextId,
                    // 【2026-09·A86】"该槽候选在场上看得见"由服务端用**同一份判定**算好下发：
                    // 场上看得见 ⇒ 客户端走"高亮 + 点击"（与单机同款），否则退回候选按钮列表。
                    SlotFieldVisible = MultiTargetSlots.ShouldPickOnField(cand),
                    // 【2026-10·JC092】该槽的**动作提示**随请求下发（数据来源＝`TargetSlot.Hint`）：
                    // 客户端据此显示"（将你墓地中的角色牌以暗藏者状态置于该地区）"之类的**卡文口径**文案，
                    // 不再用硬编码的"将移动至该地区"（那是移动类效果的说法）。
                    SlotHint = cand.Hint,
                    OptionUids = cand.IsArea ? cand.AreaUids : UidList(cand.Cards),
                    OptionLabels = cand.IsArea ? AreaLabels(cand.AreaUids) : CardLabels(cand.Cards),
                };
                if (!cand.IsArea)
                    foreach (var c in cand.Cards)
                        if (c != null) req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(c, c.CurrentZone, c.OwnerId));

                var res = await AskAsync(playerId, req, effect.EffectId);
                if (res == null || res.Cancelled)
                {
                    GD.Print($"[K15 多目标·联机] 玩家{playerId} 取消/超时（槽 {i}），整次打出中止：{tmpl?.CardName}");
                    return false;
                }
                if (string.IsNullOrEmpty(res.SelectedUid))
                {
                    if (!cand.Optional)
                    {
                        GD.Print($"[K15 多目标·联机] 『{cand.Label}』是必选槽但回包为空 → 中止");
                        return false;
                    }
                    choices[i] = TargetChoice.Empty;
                    continue;
                }
                choices[i] = cand.IsArea
                    ? TargetChoice.Area(res.SelectedUid)
                    : TargetChoice.Card(res.SelectedUid);
            }

            string bad = MultiTargetSlots.Validate(effect, choices, playerId, _zoneManager, _cardManager,
                _playerManager, instance, _areaManager);
            if (bad != null)
            {
                GD.Print($"[K15 多目标·联机] 组合不合法：{bad} → 整次打出中止");
                return false;
            }

            // 确认面板：把逐槽结果下发，玩家确认后才真的入堆叠
            var confirm = new Script.Net.ChoiceRequest
            {
                PlayerId = playerId,
                RequestKind = Script.Net.ChoiceRequest.Kind.ConfirmTargets,
                SourceUid = instance?.UID,
                Prompt = "确认目标后加入堆叠",
                ForceChoice = true,
                OrderContextId = contextId,
                OptionLabels = SlotSummary(effect, choices),
                OptionUids = MultiTargetSlots.ChosenCardUids(effect, choices),
            };
            foreach (var uid in confirm.OptionUids)
            {
                var c = _cardManager?.GetInstance(uid);
                if (c != null) confirm.OptionCardRefs.Add(global::ZoneManager.ProjectCard(c, c.CurrentZone, c.OwnerId));
            }
            var cres = await AskAsync(playerId, confirm, effect.EffectId);
            if (cres == null || cres.Cancelled || !cres.Confirmed)
            {
                GD.Print($"[K15 多目标·联机] 玩家{playerId} 未确认（取消/超时）→ 不打出 {tmpl?.CardName}");
                return false;
            }
        }
        finally
        {
            // 【要点】选目标期间持原子锁（对齐单机模态窗口语义），但**必须在调用 `PlayCard` 之前释放**：
            // `PlayCard` 自己会 `EnterAtomic`，且开头就拒"原子操作进行中"的调用。
            EndAtomicSection();
        }

        if (_activeSealPlay == null && NeedsExtraCostPlayChoice(tmpl, instance))
            return await PlayAfterTargetSelectionAsync(playerId, cardUid, null, null, freePlay, choices);
        bool ok = PlayCard(playerId, cardUid, null, null, choices, -1, null, null, freePlay, freePlay);
        GD.Print($"[K15 多目标·联机] 确认通过 → PlayCard={ok}（{MultiTargetSlots.Describe(effect, choices, _cardManager)}）");
        // 联机：本流程异步于意图处理返回，完成后主动通知服务端下发最新快照
        OnAsyncSettlementCompleted?.Invoke();
        return ok;
    }

    /// <summary>【K15】多目标选择上下文序号（客户端据此复用同一面板）。</summary>
    private int _multiTargetContextSeq;

    /// <summary>
    /// 【2026-09 用户口径 JC062/JC021·联机】**"一个窗多选"**（`ChoiceRequest.Kind.FieldMultiPick`）：
    /// 一次性下发各组候选与上限/下限（`MultiTargetSlots.FieldPickPlan`，与单机**同一份**计划），
    /// 等玩家回包"已选卡 + 已选地区"，再由**同一份**计划折算成逐槽 `TargetChoice`，
    /// 经 `MultiTargetSlots.Validate` 权威复检后入堆叠。
    ///  · 回包 `Cancelled=true`/超时 → 整次打出失败（不扣费、卡留手牌）；
    ///  · 该请求的"确认"＝最终确认（不再发 `ConfirmTargets`）；
    ///  · 期间持原子锁（与单机模态窗口语义一致）。
    /// </summary>
    private async System.Threading.Tasks.Task<bool> PlayFieldMultiPickAsync(int playerId, CardInstance instance,
        EffectData effect, MultiTargetSlots.FieldPickPlan plan, string contextId, bool freePlay = false)
    {
        var emptyCards = new System.Collections.Generic.List<string>();
        var emptyAreas = new System.Collections.Generic.List<string>();
        var cardUids = plan.OpenCardCandidates(emptyCards, emptyAreas);
        var areaUids = plan.OpenAreaCandidates(emptyCards, emptyAreas);

        var req = new Script.Net.ChoiceRequest
        {
            PlayerId = playerId,
            RequestKind = Script.Net.ChoiceRequest.Kind.FieldMultiPick,
            SourceUid = instance?.UID,
            Prompt = plan.Title(emptyCards, emptyAreas),
            ForceChoice = true,          // 只能"确认/取消"（没有"留空退出"入口；JC062 允许 0 张 ⇒ 直接确认）
            OrderContextId = contextId,
            MultiCardLabel = plan.CardLabel,
            MultiAreaLabel = plan.AreaLabel,
            MultiMaxCards = plan.MaxCards,
            MultiMaxAreas = plan.MaxAreas,
            MultiMinCards = plan.MinCards,
            MultiAreaRequired = plan.AreaRequired,
            MultiSameControllerOnce = plan.SameControllerOnce,
            OptionUids = cardUids,
            OptionAreaUids = areaUids,
        };
        foreach (var uid in cardUids)
        {
            var c = _cardManager?.GetInstance(uid);
            if (c == null) continue;
            req.OptionLabels.Add(c.PlayerTemplate?.CardName ?? uid);
            req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(c, c.CurrentZone, c.OwnerId));
        }
        GD.Print($"[K15 多目标·联机] 【一个窗多选】{instance?.PlayerTemplate?.CardName}：卡候选 {cardUids.Count}、" +
                 $"地区候选 {areaUids.Count}（至多卡 {plan.MaxCards}/至少 {plan.MinCards}、地区 {(plan.AreaRequired ? "必选" : "无")}）");

        System.Collections.Generic.List<TargetChoice> choices = null;
        BeginAtomicSection();
        try
        {
            var res = await AskAsync(playerId, req, effect.EffectId);
            if (res == null || res.Cancelled)
            {
                GD.Print($"[K15 多目标·联机] 玩家{playerId} 取消/超时（一个窗多选）→ 不打出 {instance?.PlayerTemplate?.CardName}");
                return false;
            }
            choices = plan.MapPicks(res.SelectedUids, res.SelectedAreaUids);
            string bad = MultiTargetSlots.Validate(effect, choices, playerId, _zoneManager, _cardManager,
                _playerManager, instance, _areaManager);
            if (bad != null)
            {
                GD.Print($"[K15 多目标·联机] 一个窗多选组合不合法：{bad} → 整次打出中止");
                return false;
            }
        }
        finally
        {
            // 与逐槽流程同款：选目标期间持原子锁，但**必须在 `PlayCard` 之前释放**（PlayCard 自己会 EnterAtomic）。
            EndAtomicSection();
        }

        if (_activeSealPlay == null && NeedsExtraCostPlayChoice(instance.PlayerTemplate, instance))
            return await PlayAfterTargetSelectionAsync(playerId, instance.UID, null, null, freePlay, choices);
        bool ok = PlayCard(playerId, instance.UID, null, null, choices, -1, null, null, freePlay, freePlay);
        GD.Print($"[K15 多目标·联机] 一个窗多选确认 → PlayCard={ok}（{MultiTargetSlots.Describe(effect, choices, _cardManager)}）");
        OnAsyncSettlementCompleted?.Invoke();
        return ok;
    }

    /// <summary>
    /// 【K10·额外费用·联机】服务端驱动的"带额外费用选择"的打出流程（用户口径 **A23/A33**）：
    /// 两类需要**玩家本人选择**的额外费用在联机侧原先无路可走（客户端只发裸 `PlayCard` 意图，
    /// 额外费用参数无处携带），本方法把选择**回环给该玩家**后再续算：
    ///  · **JC049「额外费用：牺牲一个角色」**：候选由服务端权威枚举（`GetExtraCostSacrificeCandidates`）→
    ///    下发 **`ChoiceRequest.Kind.SelectTarget`**（A33 指定**复用**该请求类型，非新窗口类型；场上卡高亮点选）→
    ///    回包 `SelectedUid` 必须命中候选（服务端**权威复检**，不在候选内 → 整次中止）；
    ///  · **JC081「额外费用：展示任意数量的手牌」**：候选＝打出者当前手牌 → 下发
    ///    **`Kind.SelectHandCards`**（**多选**，`SelectedUids` 有序、**可空**＝不展示）→
    ///    `Confirmed=true` 才继续；`Cancelled=true` ＝取消整次打出（A23：取消＝不打出、卡不入堆叠、不扣费）。
    ///
    /// 期间持原子锁（与单机模态窗口语义一致），**必须在 `PlayCard` 之前释放**（`PlayCard` 自己会 `EnterAtomic`）。
    /// 无合法牺牲对象 ⇒ **该卡不能打出**（A21）；完成后触发 `OnAsyncSettlementCompleted`（联机据此下发快照）。
    /// 返回 true＝已完成一次打出（成功入堆叠）；false＝被取消/校验失败/无合法候选。
    /// </summary>
    public System.Threading.Tasks.Task<bool> PlayWithExtraCostAsync(int playerId, string cardUid,
        string targetUid, string targetCardUid, bool freePlay = false)
    {
        // CQ003 等卡同时有目标组合与额外费用。沿用原有多目标确认，随后选择费用，
        // 由同一次 PlayCard 在扣费前复核目标、费用与行动权。
        var tmpl = _cardManager?.GetInstance(cardUid)?.PlayerTemplate;
        if (HasGateway && MultiTargetSlots.FindMultiTargetEffect(tmpl, EffectTiming.OnSorceryCast) != null)
            return PlayMultiTargetCardAsync(playerId, cardUid, freePlay);
        return PlayAfterTargetSelectionAsync(playerId, cardUid, targetUid, targetCardUid, freePlay, null);
    }

    private async System.Threading.Tasks.Task<bool> PlayAfterTargetSelectionAsync(int playerId, string cardUid,
        string targetUid, string targetCardUid, bool freePlay, System.Collections.Generic.List<TargetChoice> multiChoices)
    {
        var instance = _cardManager?.GetInstance(cardUid);
        var tmpl = instance?.PlayerTemplate;
        if (tmpl == null || tmpl.ExtraCost == null || !HasGateway)
            return PlayCard(playerId, cardUid, targetUid, targetCardUid, multiChoices, -1, null, null, freePlay, freePlay);

        string extraSacrificeUid = null;
        var extraRevealUids = new System.Collections.Generic.List<string>();
        System.Collections.Generic.Dictionary<string, int> extraCounterAllocation = null;
        bool cancelled = false;
        int settlementGeneration = EE.SettlementGeneration;

        BeginAtomicSection();
        try
        {
            if (tmpl.ExtraCost.Kind == ExtraCostKind.PayOneCard && ExtraCostAppliesNow(tmpl.ExtraCost, instance))
            {
                string paidCardUid = await AskMandatoryPlayCardPaymentAsync(playerId, instance, tmpl.ExtraCost.CardPayment);
                if (string.IsNullOrEmpty(paidCardUid)) return false;
                extraRevealUids.Add(paidCardUid);
            }
            if (!freePlay && tmpl.ExtraCost.Kind == ExtraCostKind.PayFixedMana
                && ExtraCostAppliesNow(tmpl.ExtraCost, instance))
            {
                var pay = await AskFixedManaExtraCostAsync(playerId, instance, targetCardUid);
                cancelled = !pay.HasValue;
                if (pay == true) extraRevealUids.Add(instance.UID);
            }

            // ---------- ① JC049：牺牲一个角色（必须支付；无合法对象 ⇒ 不能打出）----------
            if (NeedsExtraCostPlayerChoice(tmpl))
            {
                var cands = GetExtraCostSacrificeCandidates(instance);
                if (cands.Count == 0)
                {
                    GD.Print($"❌ [K10 额外费用·联机] {tmpl.CardName} 无合法牺牲对象 → 不能打出（A21）");
                    return false;
                }
                var req = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectTarget,
                    SourceUid = instance.UID,
                    Prompt = $"额外费用：请选择要为「{tmpl.CardName}」牺牲的角色",
                    ForceChoice = true,   // 必须支付：客户端不提供"跳过"（仍可整次取消）
                    OptionUids = UidList(cands),
                    OptionLabels = CardLabels(cands),
                };
                foreach (var c in cands)
                    if (c != null) req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(c, c.CurrentZone, c.OwnerId));

                var res = await InputGateway.RequestChoice(playerId, req);
                if (res == null || res.Cancelled)
                {
                    GD.Print($"[K10 额外费用·联机] 玩家{playerId} 取消/超时（选择牺牲对象）→ 不打出 {tmpl.CardName}");
                    cancelled = true;
                }
                else if (string.IsNullOrEmpty(res.SelectedUid) || cands.Find(c => c != null && c.UID == res.SelectedUid) == null)
                {
                    // 服务端权威复检：回包必须命中服务端给出的候选（防越权/失效选择）
                    GD.PrintErr($"[K10 额外费用·联机] 回包 {res.SelectedUid} 不在合法候选内 → 整次打出中止（fail-closed）");
                    cancelled = true;
                }
                else
                {
                    extraSacrificeUid = res.SelectedUid;
                    GD.Print($"[K10 额外费用·联机] 玩家{playerId} 选择牺牲 {extraSacrificeUid}");
                }
            }

            // ---------- ② JC081：展示任意数量的手牌（可不展示＝全额支付；取消＝不打出）----------
            if (!cancelled && NeedsExtraCostRevealChoice(tmpl, instance) && tmpl.ExtraCost.CounterDiscount == null)
            {
                // 【LC008】新 Kind 的候选是**场上本方未横置僧侣**（不是手牌）；
                // 窗口仍是同一个 `SelectHandCards` 多选窗（用户拍板「弹窗多选」），只是候选与文案换一套。
                bool tapKind = tmpl.ExtraCost.Kind == ExtraCostKind.TapAnySubCategory;
                // 【CQ003·2026-11-18】「横置**一个**本方法师角色」：候选与 LC008 同源，但**上限 1、不减费**。
                bool tapOneKind = tmpl.ExtraCost.Kind == ExtraCostKind.TapOneSubCategory;
                bool manyKind = tmpl.ExtraCost.Kind == ExtraCostKind.SacrificeMany;
                // 【NP75·2026-11-21·CQ014】「弃一张【红】牌」：候选＝手牌中该颜色的牌，**必须且只能选 1 张**
                // （弃牌本身是费用，不是"可选减费"）⇒ `ForceChoice=true`、`NumberMin=NumberMax=1`。
                bool discardKind = tmpl.ExtraCost.Kind == ExtraCostKind.DiscardColored;
                var cands = manyKind ? EE.GetSacrificeCandidates(instance, tmpl.ExtraCost.Sacrifice ?? new SacrificeCostSpec())
                    : tapKind || tapOneKind ? GetExtraCostTapCandidates(playerId, tmpl.ExtraCost.TapSubCategory, tmpl.ExtraCost.TapIncludesAttachments)
                    : discardKind ? GetExtraCostDiscardCandidates(playerId, instance, tmpl.ExtraCost.DiscardColor)
                    : GetExtraCostRevealCandidates(playerId, instance);
                int required = manyKind ? tmpl.ExtraCost.SacrificeCount : 0;
                if (manyKind && (required < 0 || cands.Count < required)) return false;
                // 弃牌是**必须支付**的费用：一张合法候选都没有 ⇒ 这张牌这次打不出来（fail-closed，
                // 与"牺牲一个角色"同一条纪律；绝不放行一次没付额外费用的打出）。
                if (discardKind && cands.Count == 0)
                {
                    GD.PrintErr($"[K10 额外费用·联机] {tmpl.CardName} 手牌中没有【{tmpl.ExtraCost.DiscardColor}】牌 → 额外费用付不出 → 不能打出");
                    return false;
                }
                if (cands.Count > 0)
                {
                    int manyPerDiscount = tmpl.ExtraCost.DiscountPerSacrifice > 0
                        ? tmpl.ExtraCost.DiscountPerSacrifice
                        : (tmpl.ExtraCost.DiscountEqualsSacrificeCount ? 1 : 0);
                    string manyNoun = tmpl.ExtraCost.Sacrifice?.RequireAttachment == true
                        ? (string.IsNullOrWhiteSpace(tmpl.ExtraCost.Sacrifice.CardName) ? "附属" : $"名为「{tmpl.ExtraCost.Sacrifice.CardName}」的附属")
                        : "角色";
                    var req = new Script.Net.ChoiceRequest
                    {
                        PlayerId = playerId,
                        RequestKind = Script.Net.ChoiceRequest.Kind.SelectHandCards,
                        SourceUid = instance.UID,
                        Prompt = manyKind
                            ? $"额外费用：选择要牺牲的{manyNoun}（{(required > 0 ? required.ToString() : "任意数量 X")}{(manyPerDiscount > 0 ? $"，每牺牲一个费用 -{manyPerDiscount}" : "")}）"
                            : tapOneKind
                            ? $"额外费用：你可以横置一个本方『{tmpl.ExtraCost.TapSubCategory}』角色（不横置也能打出）"
                            : tapKind
                            ? $"额外费用：选择任意数量要横置的本方『{tmpl.ExtraCost.TapSubCategory}』，每个使「{tmpl.CardName}」费用 -1"
                            : discardKind
                            ? $"额外费用：选择要弃掉的【{tmpl.ExtraCost.DiscardColor}】手牌（必须弃 1 张，弃掉后进墓地）"
                            : $"额外费用：选择要为「{tmpl.CardName}」展示给对手的手牌",
                        ForceChoice = discardKind,   // 弃牌是费用：不提供"跳过"（仍可整次取消＝不打出）
                        NumberMin = discardKind ? 1 : required,
                        HandCardsPurpose = manyKind ? Script.Net.ChoiceRequest.HandCardsPurposes.PlaySacrifice : 0,
                        NumberMax = discardKind ? 1 : (tapOneKind ? 1 : (required > 0 ? required : cands.Count)),
                        OptionUids = UidList(cands),
                    };
                    foreach (var c in cands)
                    {
                        if (c == null) continue;
                        req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(c, c.CurrentZone, c.OwnerId));
                        // 显示名带"合格 -1 / 不合格"标记（**判定由服务端给出**，客户端不重算规则）
                        bool qualified = !manyKind && !tapOneKind && !tapKind && !discardKind && IsQualifiedRevealCard(tmpl, c);
                        if (!manyKind && !tapOneKind && !tapKind && !discardKind)
                            req.OptionCostDiscounts.Add(qualified ? 1 : 0);
                        req.OptionLabels.Add(manyKind
                            ? (c.PlayerTemplate?.CardName ?? c.UID) + (manyPerDiscount > 0 ? $"（牺牲 -{manyPerDiscount} 费）" : "（牺牲）")
                            : tapOneKind
                            ? (c.PlayerTemplate?.CardName ?? c.UID) + "（横置）"
                            : tapKind
                            ? (c.PlayerTemplate?.CardName ?? c.UID) + "（横置 -1 费）"
                            : discardKind
                            ? (c.PlayerTemplate?.CardName ?? c.UID) + "（弃置）"
                            : (c.PlayerTemplate?.CardName ?? c.UID)
                              + (qualified ? "（合格 -1）" : "（不合格）"));
                    }

                    // 版本锁：横置、弃牌及多重牺牲均要求选中的每张牌自下发候选以来未变版。
                    // （被别的效果移出/改变状态后再拿旧选择去付费＝付了不存在的费用）。
                    var selectedVersions = (tapKind || tapOneKind || discardKind || manyKind)
                        ? cands.ToDictionary(c => c.UID, c => c.VersionId) : null;
                    var res = await InputGateway.RequestChoice(playerId, req);
                    if (selectedVersions != null && res != null && !res.Cancelled)
                    {
                        var current = manyKind
                            ? EE.GetSacrificeCandidates(instance, tmpl.ExtraCost.Sacrifice ?? new SacrificeCostSpec())
                            : discardKind
                            ? GetExtraCostDiscardCandidates(playerId, instance, tmpl.ExtraCost.DiscardColor)
                            : GetExtraCostTapCandidates(playerId, tmpl.ExtraCost.TapSubCategory, tmpl.ExtraCost.TapIncludesAttachments);
                        var currentVersions = current.ToDictionary(c => c.UID, c => c.VersionId);
                        var chosen = res.SelectedUids ?? new System.Collections.Generic.List<string>();
                        if (chosen.Distinct().Count() != chosen.Count || chosen.Any(uid =>
                            !selectedVersions.TryGetValue(uid, out int version)
                            || !currentVersions.TryGetValue(uid, out int now) || version != now))
                            cancelled = true;
                    }
                    if (cancelled || res == null || res.Cancelled)
                    {
                        GD.Print($"[K10 额外费用·联机] 玩家{playerId} 取消/超时（{(discardKind ? "弃牌" : "展示手牌")}）→ 不打出 {tmpl.CardName}");
                        cancelled = true;
                    }
                    else
                    {
                        // 弃牌必须恰好 1 张：0 张（跳过）或 2 张以上都不合卡文 ⇒ 整次中止。
                        if (discardKind && (res.SelectedUids == null || res.SelectedUids.Count != 1))
                        {
                            GD.PrintErr($"[K10 额外费用·联机] 弃牌回包张数={res.SelectedUids?.Count ?? 0}（必须恰好 1 张）→ 整次打出中止");
                            cancelled = true;
                        }
                    }
                    if (!cancelled)
                    {
                        // 服务端权威复检：只接受候选内、且不重复的 UID（不合法项直接丢弃，不因此中止整次打出）
                        var legal = new System.Collections.Generic.HashSet<string>(UidList(cands));
                        if (manyKind && res.SelectedUids != null && (res.SelectedUids.Any(uid => !legal.Contains(uid))
                            || res.SelectedUids.Distinct().Count() != res.SelectedUids.Count)) return false;
                        if (res.SelectedUids != null)
                            foreach (var uid in res.SelectedUids)
                            {
                                if (string.IsNullOrEmpty(uid) || !legal.Contains(uid) || extraRevealUids.Contains(uid)) continue;
                                extraRevealUids.Add(uid);
                            }
                        GD.Print(discardKind
                            ? $"[K10 额外费用·联机] 玩家{playerId} 选定要弃的【{tmpl.ExtraCost.DiscardColor}】牌 {string.Join(",", extraRevealUids)}（候选 {cands.Count} 张）"
                            : $"[K10 额外费用·联机] 玩家{playerId} 展示 {extraRevealUids.Count} 张（候选 {cands.Count} 张）");
                    }
                }
                else
                {
                    GD.Print($"[K10 额外费用·联机] {tmpl.CardName} 无手牌可展示 → 按不展示处理（全额支付）");
                }
            }
        }
        finally
        {
            if (settlementGeneration == EE.SettlementGeneration) ReleaseAtomicAndFlushTriggers();
        }

        if (!cancelled && tmpl.ExtraCost?.CounterDiscount is { } spec)
        {
            var candidates = EE.GetCounterCostCandidates(instance, spec);
            bool optional = tmpl.ExtraCost.CounterDiscountOptional;
            if (candidates.Count == 0)
            {
                cancelled = !optional;
            }
            else
            {
                BeginAtomicSection();
                try
                {
                    var versions = candidates.ToDictionary(c => c.UID, c => c.VersionId);
                    var req = new Script.Net.ChoiceRequest
                    {
                        PlayerId = playerId,
                        SourceUid = instance.UID,
                        RequestKind = Script.Net.ChoiceRequest.Kind.SelectActivationCost,
                        ForceChoice = true,
                        Prompt = tmpl.ExtraCost.CounterCostIsPaymentOnly ? "额外费用：分配移除的时间标志"
                            : "额外费用：分配移除的时间标志（每个减少1费用）",
                        IsTimeMarkerCost = spec.Markers.Contains(GameMarkers.Time),
                        NumberMin = optional ? 0 : 1,
                        NumberMax = EE.GetCounterCostAvailableTotal(instance, spec),
                    };
                    foreach (var c in candidates)
                    {
                        req.OptionUids.Add(c.UID);
                        req.OptionLabels.Add(c.PlayerTemplate?.CardName ?? c.UID);
                        req.OptionMaxAmounts.Add(EE.GetMarkerCountOnCard(c, spec));
                    }
                    var result = await InputGateway.RequestChoice(playerId, req);
                    cancelled = result == null || result.Cancelled || result.SelectedUids == null
                        || result.SelectedAmounts == null || result.SelectedUids.Count != result.SelectedAmounts.Count;
                    if (!cancelled)
                    {
                        extraCounterAllocation = new Dictionary<string, int>();
                        for (int i = 0; i < result.SelectedUids.Count; i++)
                        {
                            string uid = result.SelectedUids[i];
                            if (string.IsNullOrEmpty(uid) || result.SelectedAmounts[i] <= 0
                                || !versions.TryGetValue(uid, out int version)
                                || _cardManager?.GetInstance(uid)?.VersionId != version
                                || !extraCounterAllocation.TryAdd(uid, result.SelectedAmounts[i]))
                            {
                                cancelled = true;
                                break;
                            }
                        }
                    }
                }
                finally { ReleaseAtomicAndFlushTriggers(); }
            }
        }
        if (cancelled)
        {
            OnAsyncSettlementCompleted?.Invoke();   // 联机：取消也要下发一次最新快照（恢复 UI 可操作状态）
            return false;
        }

        bool ok = PlayCard(playerId, cardUid, targetUid, targetCardUid, multiChoices, -1,
            extraSacrificeUid, extraRevealUids.Count > 0 ? extraRevealUids : null, freePlay, freePlay, extraCounterAllocation: extraCounterAllocation);
        GD.Print($"[K10 额外费用·联机] 选择完成 → PlayCard={ok}（牺牲={extraSacrificeUid ?? "无"}，展示={extraRevealUids.Count} 张）");
        OnAsyncSettlementCompleted?.Invoke();
        return ok;
    }

    /// <summary>【K15】卡候选 → UID 列表。</summary>
    private static System.Collections.Generic.List<string> UidList(System.Collections.Generic.List<CardInstance> cards)
    {
        var list = new System.Collections.Generic.List<string>();
        if (cards != null) foreach (var c in cards) if (c != null) list.Add(c.UID);
        return list;
    }

    /// <summary>【K15】卡候选 → 显示名（与 UID 同序）。</summary>
    private static System.Collections.Generic.List<string> CardLabels(System.Collections.Generic.List<CardInstance> cards)
    {
        var list = new System.Collections.Generic.List<string>();
        if (cards != null) foreach (var c in cards) list.Add(c?.PlayerTemplate?.CardName ?? c?.UID ?? "?");
        return list;
    }

    /// <summary>【K15】地区候选 → 显示名（与 UID 同序）："地区N"。</summary>
    private System.Collections.Generic.List<string> AreaLabels(System.Collections.Generic.List<string> areaUids)
    {
        var list = new System.Collections.Generic.List<string>();
        if (areaUids != null)
            foreach (var uid in areaUids)
                list.Add($"地区{_areaManager?.GetSlotIndex(uid) ?? 0}");
        return list;
    }

    /// <summary>【K15】逐槽摘要（确认面板显示用，与槽序一致）。</summary>
    private System.Collections.Generic.List<string> SlotSummary(EffectData data, System.Collections.Generic.List<TargetChoice> choices)
        => new System.Collections.Generic.List<string> { MultiTargetSlots.Describe(data, choices, _cardManager) };

    /// <summary>
    /// 【2026-09 用户口径·声望（第二轮）】**广播"一次势力对抗结束"触发点**（声望的触发时机）：
    /// **每次**势力对抗结算完毕都会调用（含平局/败方；JC067「本地区额外进行一次势力对抗」
    /// 追加的那一次也各触发一次）⇒ 用户口径："还是改成**每个势力对抗后都触发声望**"。
    /// 同一势力对抗内"多个声望角色都触发也只加 1 个势力标志"由 `TriggerEmitPoints.PowerCombatEnded`
    /// 开头的 `BeginPlacementDedupWindow(PlacementDedupTags.Renown)` + `PlaceToken` 的【声望】桶查重负责
    /// （与威名各自分桶、互不干扰）。
    /// 独立成方法：让"触发点"成为 Controller 的显式 API（结算路径与测试走同一入口）。
    /// </summary>
    public void EmitPowerCombatEnded(string areaUid)
    {
        if (string.IsNullOrEmpty(areaUid)) return;
        _triggerEmitPoints?.PowerCombatEnded(areaUid);
    }

    /// <summary>
    /// 仅在"势力对抗"类型时广播声望触发点（其它对抗类型与声望无关）。
    ///
    /// 【2026-11 用户口径·声望改"每地区最后一次"】用户原文："声望改为**每个地区的最后一个势力对抗后**触发，
    /// 如果效果让地区多次进行势力对抗也**只有该地区最后一个势力对抗能触发**声望"。
    /// 故必须在这里先判"本次是不是本地区本回合的最后一次势力对抗"：
    ///  · 追加次数真源＝`EffectEngine.AreaExtraPowerContestCount`（JC067 角色 +1、DQ016 地区 +1，可叠加）；
    ///  · 已追加次数＝`_extraPowerDoneAreas`（`AdvancePhase` 在**本次对抗结算之后**才 +1 并重入 CombatPower）；
    ///  ⇒ `已追加 &gt;= 应追加` 时，本次即**最后一次**（普通地区 0&gt;=0 恒成立，与旧行为一致）。
    /// DQ016「声望能力额外触发一次」的复制逻辑（`TriggerRegistry` 收集后复制一条）不受影响：
    /// 它只会在**这唯一一次**广播上复制 ⇒ 仍落 2 枚，符合"额外触发一次"。
    /// </summary>
    public void EmitPowerCombatEndedIfPower(CombatManager.CombatType type, string areaUid)
    {
        if (type != CombatManager.CombatType.Power) return;
        if (!IsLastPowerContestOfArea(areaUid))
        {
            GD.Print($"[TurnManager] ⏭ 声望不触发：地区 {areaUid} 之后还会再有一次势力对抗（本次不是该地区最后一次）");
            return;
        }
        EmitPowerCombatEnded(areaUid);
    }

    /// <summary>
    /// 【2026-11·声望】`areaUid` 当前这一次势力对抗是否为本回合该地区的**最后一次**（声望触发门禁）。
    /// 判据见 <see cref="EmitPowerCombatEndedIfPower"/>：已追加次数 &gt;= 应追加次数。
    /// 测试与生产走同一入口（不要另写一套"最后一次"判断）。
    /// </summary>
    public bool IsLastPowerContestOfArea(string areaUid)
    {
        if (string.IsNullOrEmpty(areaUid)) return false;
        int extraTotal = EE?.AreaExtraPowerContestCount(areaUid) ?? 0;
        int extraDone = _extraPowerDoneAreas.TryGetValue(areaUid, out var d) ? d : 0;
        return extraDone >= extraTotal;
    }

    /// <summary>
    /// 【2026-11·K18/声望】登记"本地区**已追加**一次势力对抗"（由 `AdvancePhase` 在重入 `CombatPower`
    /// 之前调用）。抽成显式 API 的原因：`IsLastPowerContestOfArea` 的判据依赖这张表，
    /// 测试必须能与生产走**同一入口**地推进"已追加次数"，而不是复制一份私有字典语义。
    /// </summary>
    public void MarkExtraPowerContestLaunched(string areaUid)
    {
        if (string.IsNullOrEmpty(areaUid)) return;
        _extraPowerDoneAreas[areaUid] = (_extraPowerDoneAreas.TryGetValue(areaUid, out var d) ? d : 0) + 1;
    }

    /// <summary>
    /// 【2026-09 用户口径 JC063】各模式**当前是否有合法目标**（与真正取目标时**同一份**枚举实现
    /// `GetTargetUidsForSpec`）：用户口径"JC063 两个效果如果场上完全没有合法目标，置灰
    /// （注意两个效果要求的合法目标不一致）"。
    /// 返回与 `modeEffect.Modes` 同序的布尔表（true ＝ 可用）；无目标的模式恒可用。
    /// </summary>
    public System.Collections.Generic.List<bool> GetModeAvailability(EffectData modeEffect, CardInstance instance)
    {
        var list = new System.Collections.Generic.List<bool>();
        if (modeEffect?.Modes == null) return list;
        for (int i = 0; i < modeEffect.Modes.Count; i++)
        {
            var spec = modeEffect.TargetFor(i);
            bool needTarget = spec != null && spec.Kind != TargetKind.None && spec.NeedsSelection;
            if (!needTarget) { list.Add(true); continue; }
            list.Add(spec.Optional || (PlayerTargetPool.IsPlayerSpec(spec)
                ? PlayerTargetPool.Collect(spec, PlayTargetSeat(instance), _playerManager).Count > 0
                : GetTargetUidsForSpec(spec, instance, null).Count > 0));
        }
        return list;
    }

    internal bool HasAvailableProjectedPlayMode(CardInstance instance)
    {
        var template = instance?.PlayerTemplate;
        if (template == null) return false;
        var effect = MultiTargetSlots.FindModeEffect(template, EffectTiming.OnSorceryCast)
            ?? MultiTargetSlots.PlayChoiceEffect(template);
        return effect == null || effect.HasMultiModePick || GetModeAvailability(effect, instance).Any(available => available);
    }

    /// <summary>
    /// 【K16·模式分支·单机】"选择一项"类卡牌的打出入口：**先让玩家选定模式（付费之前）** → 选该模式的目标
    /// → 再走入 `PlayCard(..., modeIndex)`。
    /// 口径（用户 2026-09，与 JC063 的 FAQ 一致）：模式在**打出并付费时**选定，入堆叠后**不可更改**。
    /// 无 UI（测试/headless）时确定性兜底：不选模式直接尝试打出 → 会被 `PlayCard` 的模式校验拒绝（绝不静默代选）。
    /// 【2026-09】各模式"有无合法目标"随窗下发（`GetModeAvailability` ⇒ `PromptEffectModeWithAvailability`），
    /// 供 View 把"完全没有合法目标"的选项**置灰**（用户实测 JC063 口径）。
    /// </summary>
    /// <summary>
    /// 【JC082·"选择一项"的打出】把卡上的 `TargetRules`（各类别各一项）**合成为一份模式声明**，
    /// 供 `BeginModeCardPlay` / `PlayCard` 走与 JC063 完全相同的"先选一项 → 再选该项目的目标"流程。
    /// 未声明 `PlayerCardData.PlayChoice` → 返回 null（其余卡路径不变）。
    /// </summary>
    private static EffectData PlayChoiceEffect(PlayerCardData tmpl)
    {
        if (tmpl?.PlayChoice != true || tmpl.TargetRules == null) return null;
        var effect = new EffectData
        {
            EffectId = (tmpl.UID ?? "") + "_playchoice",
            Timing = EffectTiming.OnSorceryCast,   // 仅作"打出时模式"的占位时机（不入效果结算）
            Duration = "瞬时",
        };
        foreach (var rule in tmpl.TargetRules)
        {
            if (rule == null || rule.Kind == TargetKind.None) continue;
            effect.Modes.Add(new EffectMode
            {
                Label = DescribePlayChoice(rule),
                Target = new TargetSpec
                {
                    Kind = rule.Kind,
                    Restrictions = rule.Restrictions,
                    Param = rule.Param,
                    NeedsSelection = true,
                },
            });
        }
        return effect.Modes.Count > 0 ? effect : null;
    }

    /// <summary>把一条打出目标规则转成"选择一项"的选项标签（JC082：目标角色／本方秘社）。</summary>
    private static string DescribePlayChoice(TargetRule rule)
    {
        string what = rule.Kind switch
        {
            TargetKind.Character => "目标角色",
            TargetKind.Covert => "目标暗藏者",
            TargetKind.Area => "目标地区",
            TargetKind.Attachment => "目标附属",
            TargetKind.Asset => "目标资产",
            TargetKind.Council => "本方秘社",
            TargetKind.Player => "目标玩家",
            _ => rule.Kind.ToString(),
        };
        return $"结附于{what}";
    }

    public void BeginModeCardPlay(int playerId, string cardUid)
    {
        var instance = _cardManager?.GetInstance(cardUid);
        var tmpl = instance?.PlayerTemplate;
        var effect = MultiTargetSlots.FindModeEffect(tmpl, EffectTiming.OnSorceryCast) ?? PlayChoiceEffect(tmpl)
                     ?? SecretPlanRule.BuildPlayChoiceEffect(tmpl);   // 【秘密计划】正面打出 / 秘密打出
        if (effect == null)
        {
            PlayCard(playerId, cardUid);   // 非模式卡：原路径
            return;
        }
        // 【5-A】模式选择只有网关一条通道（单机同步弹窗分支已删除）⇒ 直接走服务端入口；
        // 无网关（headless/测试）时 `PlayModeCardAsync` 自己会退回 `PlayCard`。
        _ = PlayModeCardAsync(playerId, cardUid);
        return;

    }

    /// <summary>
    /// 【K16·模式分支·联机】服务端驱动：① 下发 `Kind.SelectEffectMode` 让玩家选定模式 →
    /// ② 若该模式需要目标，复用秘密计划的拖拽秘社，或按目标声明下发选择 →
    /// ③ `PlayCard(..., modeIndex)`（付费/入堆叠都在选定之后）。
    /// 取消/超时 → 整次打出中止（不扣费、卡留手牌）；完成后经 `OnAsyncSettlementCompleted` 让服务端下发快照。
    /// </summary>
    public async System.Threading.Tasks.Task<bool> PlayModeCardAsync(int playerId, string cardUid, bool freePlay = false,
        string preselectedTargetCardUid = null)
    {
        var instance = _cardManager?.GetInstance(cardUid);
        var tmpl = instance?.PlayerTemplate;
        // 【秘密计划·2026-11-09】第三顺位：不是效果内部的"选择一项"，也不是 JC082 的"按结附目标选一项"，
        // 而是**计划卡自己的"正面打出 / 秘密打出"**（两个模式目标相同，差别只在落位时的朝向）。
        var secretPlanEffect = SecretPlanRule.BuildPlayChoiceEffect(tmpl);
        var effect = MultiTargetSlots.FindModeEffect(tmpl, EffectTiming.OnSorceryCast)
                         ?? MultiTargetSlots.PlayChoiceEffect(tmpl)   // 【JC082】打出时"选择一项"
                         ?? secretPlanEffect;
        bool isSecretPlanChoice = secretPlanEffect != null && ReferenceEquals(effect, secretPlanEffect);
        if (effect == null || !HasGateway)
            return PlayCard(playerId, cardUid, null, null, null, -1, null, null, freePlay, freePlay);   // 非模式卡/无网关：退回既有路径

        // 【NP02-E·2026-11-21】"选择两项，你可以重复选择同一项"（CQ028）⇒ 走**多模式**路径：
        // 逐项问模式 ＋ 逐项取该项目标，结果落 `StackEntry.ModePicks`。
        // 无网关时不进入（`PlayCard` 会因缺少按项选择而拒绝，绝不静默代选）。
        if (effect.HasMultiModePick)
            return await PlayMultiModeCardAsync(playerId, cardUid, instance, tmpl, effect, freePlay);

        int chosen = -1;
        string targetUid = isSecretPlanChoice ? preselectedTargetCardUid : null;
        CoreAbilityTargetDeclaration coreTargets = null;
        int modeSourceVersion = instance.VersionId;
        int councilVersion = -1;
        if (!string.IsNullOrEmpty(targetUid))
        {
            var council = _cardManager?.GetInstance(targetUid);
            if (council?.CurrentZone != CardZone.CouncilZone || !_cardManager.IsLegalPlayTarget(instance, council, playerId))
                return false;
            councilVersion = council.VersionId;
        }
        int targetPlayerId = -1;
        BeginAtomicSection();
        try
        {
            var modeReq = new Script.Net.ChoiceRequest
            {
                PlayerId = playerId,
                RequestKind = Script.Net.ChoiceRequest.Kind.SelectEffectMode,
                SourceUid = instance?.UID,
                Prompt = $"{tmpl?.CardName}：选择一项",
                ForceChoice = true,
                Amount = effect.Modes.Count,
            };
            for (int i = 0; i < effect.Modes.Count; i++)
                modeReq.OptionLabels.Add(effect.ModeAt(i)?.Label ?? $"选项{i + 1}");
            // 【2026-09 用户口径 JC063】各模式可用性随请求下发（"场上完全没有合法目标"的模式客户端置灰）；
            // 与真正取目标**同一份枚举**（`GetModeAvailability`）。服务端仍会复检（选中无目标模式 → 不打出）。
            // 【秘密计划】"秘密打出"的可用性还要过【隐秘】标志门禁（不够格 ⇒ 置灰，不是报错）。
            modeReq.OptionDisabled = isSecretPlanChoice
                ? SecretPlanRule.BuildPlayChoiceAvailability(_zoneManager, instance, GetModeAvailability(effect, instance))
                : GetModeAvailability(effect, instance);
            // 【秘密计划】两个选项的"可用性"与"是否有合法目标"是两回事（秘社恒在），
            // 不能套下面那句"（场上没有合法目标）"的后缀，否则"秘密打出"会是"没法打却写着没目标"。
            if (!isSecretPlanChoice)
                for (int i = 0; i < modeReq.OptionDisabled.Count; i++)
                    if (!modeReq.OptionDisabled[i])
                        modeReq.OptionLabels[i] = modeReq.OptionLabels[i] + "（场上没有合法目标）";
            var mres = await AskAsync(playerId, modeReq, effect.EffectId);
            if (mres == null || mres.Cancelled)
            {
                GD.Print($"[K16 模式·联机] 玩家{playerId} 取消/超时未选模式 → 不打出 {tmpl?.CardName}");
                return false;
            }
            chosen = (mres.SelectedIndices != null && mres.SelectedIndices.Count > 0) ? mres.SelectedIndices[0] : -1;
            if (effect.ModeAt(chosen) == null)
            {
                GD.Print($"[K16 模式·联机] 回包模式序号非法（{chosen}）→ 不打出");
                return false;
            }
            GD.Print($"[K16 模式·联机] 玩家{playerId} 选定模式 {chosen + 1}：{effect.ModeAt(chosen).Label}");

            var spec = effect.TargetFor(chosen);
            if (PlayerTargetPool.IsPlayerSpec(spec) && spec.NeedsSelection)
            {
                var candidates = PlayerTargetPool.Collect(spec, playerId, _playerManager);
                if (candidates.Count == 0) return false;
                targetPlayerId = await PickPlayPlayerTargetAsync(playerId, instance, candidates, effect.EffectId);
                if (targetPlayerId < 0) return false;
            }
            else if (string.IsNullOrEmpty(targetUid) && spec != null && spec.Kind != TargetKind.None && spec.NeedsSelection)
            {
                var valid = GetTargetUidsForSpec(spec, instance, null);
                if (valid.Count == 0 && !spec.Optional)
                {
                    GD.Print($"[K16 模式·联机] 模式 {chosen + 1} 无合法目标 → 不打出");
                    return false;
                }
                if (valid.Count > 0)
                {
                    // 【2026-09 修复·JC043②】同触发路径：附属/封印/秘社有场上卡 UI ⇒ 用 `SelectTarget`（场上高亮）。
                    bool zonePile = TargetZonePool.IsZonePileSpec(spec) && !TargetZonePool.IsFieldVisibleSpec(spec);
                    var treq = new Script.Net.ChoiceRequest
                    {
                        PlayerId = playerId,
                        RequestKind = zonePile
                            ? Script.Net.ChoiceRequest.Kind.SelectZoneCard
                            : Script.Net.ChoiceRequest.Kind.SelectTarget,
                        SourceUid = instance?.UID,
                        OptionUids = valid,
                        SelectedModeIndex = chosen,
                        Prompt = zonePile
                            ? $"请选择{TargetZonePool.DescribeZone(spec.Kind)}中的目标牌"
                            : $"请为 {tmpl?.CardName} 选择目标",
                        ForceChoice = !spec.Optional,
                    };
                    if (zonePile)
                    {
                        foreach (var uid in valid)
                        {
                            var inst = _cardManager?.GetInstance(uid);
                            if (inst != null) treq.OptionCardRefs.Add(global::ZoneManager.ProjectCard(inst, inst.CurrentZone, inst.OwnerId));
                        }
                    }
                    var tres = await AskAsync(playerId, treq, effect.EffectId);
                    if (tres != null && !tres.Cancelled && !string.IsNullOrEmpty(tres.SelectedUid))
                        targetUid = tres.SelectedUid;
                    else if (!spec.Optional)
                    {
                        GD.Print($"[K16 模式·联机] 未选目标（取消/超时）→ 不打出 {tmpl?.CardName}");
                        return false;
                    }
                }
            }
            if (NeedsBq045CoreTargets(playerId, effect.ActionsFor(chosen)))
            {
                coreTargets = await CollectCoreTargetsAtDeclarationAsync(playerId, instance, effect.ActionsFor(chosen));
                if (coreTargets == null || instance.VersionId != modeSourceVersion) return false;
            }
        }
        finally
        {
            // 与多目标一致：选目标期间持原子锁，**调 PlayCard 前必须释放**（PlayCard 自身会 EnterAtomic）
            EndAtomicSection();
        }

        bool isArea = effect.TargetFor(chosen)?.Kind == TargetKind.Area
            || string.IsNullOrEmpty(targetUid) || _cardManager?.GetInstance(targetUid) == null;
        // 【秘密计划】模式序号只用来定朝向，**不**当成 `EffectData.Modes` 传下去（那会让 PlayCard 走模式校验）；
        // 服务端在这里再复检一次资格（客户端置灰只是提示，权威判定在服务端）。
        bool playFaceDown = false;
        int playModeIndex = chosen;
        if (isSecretPlanChoice)
        {
            // 模式窗挂起期间若秘社换版，原拖拽目标失效。出牌入口会再次核对当前目标资格。
            if (councilVersion >= 0 && _cardManager?.GetInstance(targetUid)?.VersionId != councilVersion)
                return false;
            playFaceDown = chosen == SecretPlanRule.FaceDownModeIndex;
            playModeIndex = -1;
            if (playFaceDown && !SecretPlanRule.CanPlayFaceDown(_zoneManager, instance))
            {
                GD.Print($"[秘密计划] {tmpl?.CardName} 不满足『【隐秘】秘密计划』门禁 → 拒绝秘密打出");
                OnAsyncSettlementCompleted?.Invoke();
                return false;
            }
        }
        bool ok = isArea
            ? PlayCard(playerId, cardUid, targetUid, null, null, playModeIndex, null, null, freePlay, freePlay, playFaceDown,
                targetPlayerId: targetPlayerId, coreTargets: coreTargets)
            : PlayCard(playerId, cardUid, null, targetUid, null, playModeIndex, null, null, freePlay, freePlay, playFaceDown,
                coreTargets: coreTargets);
        GD.Print($"[K16 模式·联机] 选定模式 {chosen + 1} 后 PlayCard={ok}" + (playFaceDown ? "（秘密打出：背面朝上）" : ""));
        OnAsyncSettlementCompleted?.Invoke();
        return ok;
    }

    /// <summary>
    /// 【NP02-E·2026-11-21】多模式打出："选择两项，你可以重复选择同一项"（CQ028 咒欲之门）。
    ///
    /// 用户 2026-11-21 Q6 口径：
    ///  · **一次选两个**（不是逐个结算），但**取目标串行** —— 选第一个 → 若该项要目标就先取目标 →
    ///    再选第二个 → 取目标；
    ///  · 结算按顺序执行，**其中一项丢目标不影响另一项**（结算侧见 `ResolveMultiModePicks`，
    ///    每项复用 `SequentialSlots` 的"逐动作跳过"语义）；
    ///  · 可重复：两次可以选同一条模式（第二项的目标重新取，与前一项互不牵连）。
    /// 取消/超时/任一项必选目标无候选 ⇒ 整次打出中止（不扣费、卡留手牌），绝不静默代选。
    /// </summary>
    private bool ShouldPlayAllSharedAreaModes(EffectData effect, int playerId)
        => effect.ModePickAllAtOpponentExposure > 0
            && CouncilMarks.CountFor(_zoneManager, SecretDuelRule.OpponentOf(playerId), CouncilMarks.Exposed)
                >= effect.ModePickAllAtOpponentExposure;

    private bool CheckSharedAreaModePicks(EffectData effect, CardInstance source, int playerId, IList<StackModePick> picks)
    {
        int need = ShouldPlayAllSharedAreaModes(effect, playerId) ? effect.Modes.Count : 1;
        if (picks?.Count != need) return false;
        var modes = new HashSet<int>();
        string sharedArea = null;
        foreach (var pick in picks)
        {
            if (pick == null || !modes.Add(pick.ModeIndex)) return false;
            var sub = effect.ModeAt(pick.ModeIndex)?.Effect;
            var choices = pick.Choices;
            if (sub == null || choices == null || choices.Count == 0 || !choices[0].IsArea) return false;
            sharedArea ??= choices[0].Uid;
            if (choices[0].Uid != sharedArea || (pick.SelectedCardVersions?.Count ?? 0) != choices.Count) return false;
            for (int i = 0; i < choices.Count; i++)
                if (!choices[i].IsEmpty && !choices[i].IsArea && !choices[i].IsPlayer
                    && _cardManager.GetInstance(choices[i].Uid)?.VersionId != pick.SelectedCardVersions[i]) return false;
            if (MultiTargetSlots.Validate(sub, choices, playerId, _zoneManager, _cardManager, _playerManager, source, _areaManager) != null)
                return false;
        }
        return true;
    }

    // 直接提交定额多选时可以只提供目标。选择窗已锁定的版本必须复检，不能用当前版本覆盖。
    // 在支付前复制每一项，避免调用方复用列表改变已入栈的选择。
    private bool TryLockModePicks(EffectData effect, CardInstance source, int playerId, IList<StackModePick> picks,
        out List<StackModePick> locked)
    {
        locked = new List<StackModePick>();
        bool bounded = effect.ModePickMinimum > 0;
        int minimum = bounded ? effect.ModePickMinimum : effect.ModePickCount;
        if (picks == null || picks.Count < minimum || picks.Count > effect.ModePickCount)
            return false;
        var indices = new HashSet<int>();
        foreach (var pick in picks)
        {
            if (pick == null || (!effect.ModePickRepeatable && !indices.Add(pick.ModeIndex))) return false;
            var sub = effect.ModeAt(pick.ModeIndex)?.Effect;
            var choices = pick.Choices;
            if (sub == null || choices == null || choices.Count != (sub.TargetSlots?.Count ?? 0)
                || ((bounded || pick.SelectedCardVersions != null) && pick.SelectedCardVersions?.Count != choices.Count))
                return false;
            if (MultiTargetSlots.Validate(sub, choices, playerId, _zoneManager, _cardManager, _playerManager, source, _areaManager) != null)
                return false;
            var versions = new List<int>(choices.Count);
            for (int i = 0; i < choices.Count; i++)
            {
                var choice = choices[i];
                int version = -1;
                if (!choice.IsEmpty && !choice.IsArea && !choice.IsPlayer)
                {
                    if (_cardManager.GetInstance(choice.Uid) is not { } target) return false;
                    version = target.VersionId;
                    if (pick.SelectedCardVersions != null && pick.SelectedCardVersions[i] != version) return false;
                }
                versions.Add(version);
            }
            locked.Add(new StackModePick { ModeIndex = pick.ModeIndex, Choices = new List<TargetChoice>(choices),
                SelectedCardVersions = versions });
        }
        if (bounded) locked.Sort((a, b) => a.ModeIndex.CompareTo(b.ModeIndex));
        return true;
    }

    private async System.Threading.Tasks.Task<bool> PlayMultiModeCardAsync(int playerId, string cardUid,
        CardInstance instance, PlayerCardData tmpl, EffectData effect, bool freePlay)
    {
        int need = System.Math.Max(1, effect.ModePickCount);
        var picks = new System.Collections.Generic.List<StackModePick>();
        string sharedArea = null;
        bool bounded = effect.ModePickMinimum > 0;
        int sourceVersion = instance.VersionId;
        int generation = EE.SettlementGeneration;
        BeginAtomicSection();
        try
        {
            bool selectAll = false;
            if (effect.ModePickSharedArea)
            {
                var areas = _areaManager?.GetOrderedAreaUids();
                if (areas == null || areas.Count == 0) return false;
                var areaRequest = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId, SourceUid = cardUid, ForceChoice = true,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectTarget,
                    Prompt = "请选择所有选项共用的目标地区", OptionUids = areas,
                };
                var areaReply = await AskAsync(playerId, areaRequest, effect.EffectId);
                if (areaReply?.Cancelled != false || !areas.Contains(areaReply.SelectedUid)) return false;
                sharedArea = areaReply.SelectedUid;
                selectAll = ShouldPlayAllSharedAreaModes(effect, playerId);
                if (selectAll) need = effect.Modes.Count;
            }
            for (int k = 0; k < need; k++)
            {
                int chosen = k;
                if (!selectAll)
                {
                    var modeReq = new Script.Net.ChoiceRequest
                    {
                        PlayerId = playerId,
                        RequestKind = Script.Net.ChoiceRequest.Kind.SelectEffectMode,
                        SourceUid = instance?.UID,
                        Prompt = $"{tmpl?.CardName}：选择第 {k + 1}/{need} 项",
                        ForceChoice = true,
                        Amount = effect.Modes.Count,
                        PriorModeIndices = picks.Select(pick => pick.ModeIndex).ToList(),
                        PriorModeCardUids = PriorModeCardTargets(picks),
                    };
                    for (int i = 0; i < effect.Modes.Count; i++)
                    {
                        modeReq.OptionLabels.Add(effect.ModeAt(i)?.Label ?? $"选项{i + 1}");
                        modeReq.OptionTexts.Add(effect.ModeAt(i)?.CardText ?? "");
                    }
                    modeReq.OptionDisabled = GetModeAvailability(effect, instance);
                    int finishIndex = -1;
                    if (bounded)
                    {
                        if (!effect.ModePickRepeatable)
                            foreach (var previous in picks)
                                modeReq.OptionDisabled[previous.ModeIndex] = false;
                        if (picks.Count >= effect.ModePickMinimum)
                        {
                            finishIndex = modeReq.OptionLabels.Count;
                            modeReq.OptionLabels.Add("完成选择");
                            modeReq.OptionTexts.Add("");
                            modeReq.OptionDisabled.Add(true);
                            modeReq.ModeOptionIndices = Enumerable.Range(0, effect.Modes.Count).Append(-1).ToList();
                            modeReq.Amount++;
                        }
                        modeReq.Prompt = $"{tmpl.CardName}：选择{effect.ModePickMinimum}至{need}项（已选{k}项）";
                        if (!modeReq.OptionDisabled.Any(enabled => enabled)) return false;
                    }
                    var mres = await AskAsync(playerId, modeReq, effect.EffectId);
                    if (mres == null || mres.Cancelled)
                    {
                        GD.Print($"[NP02-E] 玩家{playerId} 取消/超时未选第 {k + 1} 项 → 不打出 {tmpl?.CardName}");
                        return false;
                    }
                    chosen = (mres.SelectedIndices != null && mres.SelectedIndices.Count > 0)
                        ? mres.SelectedIndices[0] : -1;
                    if (bounded)
                    {
                        if (mres.SelectedIndices?.Count != 1 || chosen < 0 || chosen >= modeReq.Amount
                            || !modeReq.OptionDisabled[chosen]) return false;
                        if (chosen == finishIndex) break;
                    }
                }
                var mode = effect.ModeAt(chosen);
                if (mode == null)
                {
                    GD.Print($"[NP02-E] 第 {k + 1} 项模式序号非法（{chosen}）→ 不打出");
                    return false;
                }
                if (!effect.ModePickRepeatable)
                {
                    foreach (var prev in picks)
                        if (prev.ModeIndex == chosen)
                        {
                            GD.Print($"[NP02-E] 本卡不可重复选择（『{mode.Label}』已选过）→ 不打出");
                            return false;
                        }
                }
                // 可重复选项也要锁定选牌时的版本。第一次复活后即使再次进墓，
                // 新的墓地实例也不是第二个选项声明时的目标。
                var versions = new List<int>();
                var choices = await PickModeTargetsAsync(playerId, instance, tmpl, mode, effect.EffectId,
                    chosen, picks, sharedArea, versions);
                if (choices == null) return false;
                picks.Add(new StackModePick { ModeIndex = chosen, Choices = choices, SelectedCardVersions = versions });
                GD.Print($"[NP02-E] 玩家{playerId} 第 {k + 1}/{need} 项 ＝ 模式{chosen + 1}『{mode.Label}』"
                         + $"（目标槽 {choices.Count} 个）");
            }
        }
        finally
        {
            ReleaseAtomicAndFlushTriggers();
        }

        var names = new System.Collections.Generic.List<string>();
        foreach (var p in picks) names.Add(effect.ModeAt(p.ModeIndex)?.Label ?? "?");
        if (bounded && (EE.SettlementGeneration != generation || instance.VersionId != sourceVersion
            || !ReferenceEquals(_cardManager.GetInstance(cardUid), instance)))
            return false;
        bool ok = PlayCard(playerId, cardUid, null, null, null, -1, null, null, freePlay, freePlay,
            false, -1, null, picks);
        GD.Print($"[NP02-E] {tmpl?.CardName} 选定〔{string.Join(" ＋ ", names)}〕→ PlayCard={ok}");
        OnAsyncSettlementCompleted?.Invoke();
        return ok;
    }

    /// <summary>
    /// 【NP02-E·2026-11-21】为"多模式"的**一项**取目标，返回**按槽对齐**的 `TargetChoice` 列表
    /// （该项无目标 ⇒ 空列表）；返回 null ＝ 取消 / 超时 / 必选槽无候选（整次打不出去）。
    ///
    /// 为什么按槽走：一个选项自己就可能要**两个锁定目标**（CQ028②「目标地区 ＋ 你墓地中的目标角色牌」），
    /// 这正是 `EffectMode.Effect` 存在的原因（`EffectMode.Target` 只有一格）。
    /// 旧式"单 `Target`"的选项统一折成**一槽**，使结算侧只有一条路径。
    ///
    /// 边界：暂不支持**玩家槽**（多模式卡目前无此需求）——遇到即拒绝并留日志，不静默选错。
    /// </summary>
    private static List<string> PriorModeCardTargets(IEnumerable<StackModePick> picks) => picks
        .SelectMany(pick => pick.Choices).Where(choice => !choice.IsArea && !choice.IsPlayer && !choice.IsEmpty)
        .Select(choice => choice.Uid).ToList();

    private async System.Threading.Tasks.Task<System.Collections.Generic.List<TargetChoice>> PickModeTargetsAsync(
        int playerId, CardInstance instance, PlayerCardData tmpl, EffectMode mode, string effectId,
        int modeIndex, List<StackModePick> prior, string sharedArea = null, List<int> versions = null)
    {
        var picked = new System.Collections.Generic.List<TargetChoice>();
        var sub = mode?.Effect;
        if (sub != null && MultiTargetSlots.IsMultiTarget(sub))
        {
            for (int i = 0; i < sub.TargetSlots.Count; i++)
            {
                var slot = sub.TargetSlots[i];
                if (i == 0 && sharedArea != null && MultiTargetSlots.IsAreaSlot(slot))
                {
                    picked.Add(TargetChoice.Area(sharedArea));
                    versions?.Add(-1);
                    continue;
                }
                if (slot?.Spec == null || slot.Spec.Kind == TargetKind.None)
                {
                    picked.Add(TargetChoice.Empty);
                    versions?.Add(-1);
                    continue;
                }
                var cand = MultiTargetSlots.CollectSlot(sub, i, playerId, picked,
                    _zoneManager, _cardManager, _playerManager, instance, _areaManager);
                if (cand.IsPlayer)
                {
                    GD.PrintErr($"[NP02-E] {tmpl?.CardName} 第{i + 1}槽是玩家目标 —— 多模式暂不支持玩家槽");
                    return null;
                }
                if (cand.Count == 0)
                {
                    if (!cand.Optional)
                    {
                        GD.Print($"[NP02-E] {tmpl?.CardName}『{cand.Label}』没有合法目标 → 不打出");
                        return null;
                    }
                    picked.Add(TargetChoice.Empty);
                    versions?.Add(-1);
                    continue;
                }
                bool zonePile = !cand.IsArea && TargetZonePool.IsZonePileSpec(slot.Spec)
                                && !TargetZonePool.IsFieldVisibleSpec(slot.Spec);
                var req = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = zonePile
                        ? Script.Net.ChoiceRequest.Kind.SelectZoneCard
                        : Script.Net.ChoiceRequest.Kind.SelectTarget,
                    SourceUid = instance?.UID,
                    Prompt = $"请选择{cand.Label}",
                    ForceChoice = !cand.Optional,
                    SlotIndex = i + 1,
                    SelectedModeIndex = modeIndex,
                    PriorModeIndices = prior.Select(pick => pick.ModeIndex).ToList(),
                    PriorModeCardUids = PriorModeCardTargets(prior),
                };
                if (cand.IsArea) req.OptionUids.AddRange(cand.AreaUids);
                else if (zonePile)
                {
                    foreach (var c in cand.Cards)
                    {
                        req.OptionUids.Add(c.UID);
                        req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(c, c.CurrentZone, c.OwnerId));
                    }
                }
                else foreach (var c in cand.Cards) req.OptionUids.Add(c.UID);

                var candidateVersions = versions != null && !cand.IsArea
                    ? cand.Cards.ToDictionary(card => card.UID, card => card.VersionId)
                    : null;
                var res = await AskAsync(playerId, req, effectId);
                if (res == null || res.Cancelled) return null;
                string uid = res.SelectedUid;
                if (string.IsNullOrEmpty(uid))
                {
                    if (!cand.Optional) return null;
                    picked.Add(TargetChoice.Empty);
                    versions?.Add(-1);
                    continue;
                }
                int selectedVersion = -1;
                if (candidateVersions != null
                    && (!candidateVersions.TryGetValue(uid, out selectedVersion)
                        || _cardManager.GetInstance(uid)?.VersionId != selectedVersion))
                    return null;
                if (versions != null && cand.IsArea && !cand.AreaUids.Contains(uid))
                    return null;
                picked.Add(cand.IsArea ? TargetChoice.Area(uid) : TargetChoice.Card(uid));
                versions?.Add(selectedVersion);
            }
            return picked;
        }

        // 旧式"单 Target"选项：折成一槽，结算侧同一条路径。
        var spec = mode?.Target;
        if (spec == null || spec.Kind == TargetKind.None || !spec.NeedsSelection) return picked;
        var valid = GetTargetUidsForSpec(spec, instance, null);
        if (valid.Count == 0)
        {
            GD.Print($"[NP02-E] {tmpl?.CardName}『{mode?.Label}』没有合法目标 → 不打出");
            return null;
        }
        bool pile = TargetZonePool.IsZonePileSpec(spec) && !TargetZonePool.IsFieldVisibleSpec(spec);
        var tq = new Script.Net.ChoiceRequest
        {
            PlayerId = playerId,
            RequestKind = pile
                ? Script.Net.ChoiceRequest.Kind.SelectZoneCard
                : Script.Net.ChoiceRequest.Kind.SelectTarget,
            SourceUid = instance?.UID,
            Prompt = $"请为 {tmpl?.CardName}『{mode?.Label}』选择目标",
            ForceChoice = true,
            SelectedModeIndex = modeIndex,
            PriorModeIndices = prior.Select(pick => pick.ModeIndex).ToList(),
            PriorModeCardUids = PriorModeCardTargets(prior),
        };
        tq.OptionUids.AddRange(valid);
        if (pile)
        {
            foreach (var uid in valid)
            {
                var inst = _cardManager?.GetInstance(uid);
                if (inst != null)
                    tq.OptionCardRefs.Add(global::ZoneManager.ProjectCard(inst, inst.CurrentZone, inst.OwnerId));
            }
        }

        var tr = await AskAsync(playerId, tq, effectId);
        if (tr == null || tr.Cancelled || string.IsNullOrEmpty(tr.SelectedUid)) return null;
        picked.Add(spec.Kind == TargetKind.Area
            ? TargetChoice.Area(tr.SelectedUid)
            : TargetChoice.Card(tr.SelectedUid));
        return picked;
    }

    /// <summary>
    /// 【K15·多目标】单机"多目标事务卡"打出入口：逐槽取目标 → **确认面板** → 确认后才走入 `PlayCard`
    /// （用户 2026-09 口径：选完目标要在 UI 面板确认，确认后才把效果加入堆叠）。
    /// 非多目标卡直接走原 `PlayCard` 路径，行为不变。
    /// 无 UI（测试/headless）时确定性兜底：不带选择直接尝试打出——会被 `PlayCard` 的多目标校验拒绝（绝不静默跳目标）。
    /// </summary>
    public void BeginMultiTargetPlay(int playerId, string cardUid)
    {
        var instance = _cardManager?.GetInstance(cardUid);
        var tmpl = instance?.PlayerTemplate;
        var effect = MultiTargetSlots.FindMultiTargetEffect(tmpl, EffectTiming.OnSorceryCast);
        if (effect == null)
        {
            PlayCard(playerId, cardUid);   // 非多目标卡：原路径（目标由 View 点选后另行传入）
            return;
        }
        // 【5-A】逐槽取目标只剩网关通道（`Kind.MultiTargetSlot`）；无网关（headless/测试）⇒
        // 确定性兜底直接尝试打出（会被 `PlayCard` 的多目标校验拒绝，绝不静默跳目标）。
        GD.Print($"[TurnManager] ⚠ 多目标卡 {tmpl?.CardName} 无网关：确定性兜底直接尝试打出（缺少逐槽选择将被拒绝）");
        PlayCard(playerId, cardUid, null, null, null);
    }

    /// <summary>
    /// 【K10·额外费用】该卡打出前需要**玩家做选择**（目前只有"牺牲一个角色"这一类，JC049）：
    /// View 据此决定"先弹选择窗、再把选择交给 `PlayCard`"。其余额外费用（JC135 的 X 由目标费用决定、
    /// JC081 的可选展示）不需要这个前置选择。
    /// </summary>
    public bool NeedsExtraCostPlayerChoice(PlayerCardData tmpl)
        => tmpl?.ExtraCost != null
           && (tmpl.ExtraCost.Kind == ExtraCostKind.SacrificeCharacter
               || tmpl.ExtraCost.Kind == ExtraCostKind.SacrificeAsset);

    public bool NeedsExtraCostPlayChoice(PlayerCardData tmpl, CardInstance instance)
        => NeedsExtraCostPlayerChoice(tmpl) || NeedsExtraCostRevealChoice(tmpl, instance)
            || (tmpl?.ExtraCost?.Kind is ExtraCostKind.PayFixedMana or ExtraCostKind.PayOneCard
                && ExtraCostAppliesNow(tmpl.ExtraCost, instance));

    private async System.Threading.Tasks.Task<bool?> AskFixedManaExtraCostAsync(int playerId, CardInstance source, string targetUid = null)
    {
        var spec = source.PlayerTemplate.ExtraCost;
        if (source.ControllerId != playerId || PriorityPlayerId != playerId) return null;
        int version = source.VersionId;
        var request = new Script.Net.ChoiceRequest
        {
            PlayerId = playerId,
            SourceUid = source.UID,
            RequestKind = Script.Net.ChoiceRequest.Kind.ForceChoice,
            ForceChoice = spec.Mandatory,
            Amount = QuotePlayCost(playerId, source, targetUid == null ? null : _cardManager?.GetInstance(targetUid),
                freePlay: false, extraDiscount: 0, out _) + spec.FixedAmount,
            Prompt = $"是否为「{source.PlayerTemplate.CardName}」额外支付 {spec.FixedAmount} 点费用？",
        };
        request.OptionUids.Add("pay");
        request.OptionLabels.Add($"额外支付 {spec.FixedAmount}");
        if (!spec.Mandatory)
        {
            request.OptionUids.Add("skip");
            request.OptionLabels.Add("不支付，继续");
        }
        var result = await InputGateway.RequestChoice(playerId, request);
        if (source.VersionId != version || result == null || result.Cancelled
            || !request.OptionUids.Contains(result.SelectedUid)) return null;
        return result.SelectedUid == "pay";
    }

    /// <summary>
    /// 【K10·额外费用】该卡是否有"**展示手牌减费**"这一类可选额外费用（JC081）：
    /// View 据此弹"手牌多选 → 确认/取消"窗（取消＝不打出、不扣任何费用）。
    /// </summary>
    /// <para>【NP75·2026-11-21】新增 `DiscardColored`（CQ014 弃一张【红】牌，**必须支付**、没有不弃分支）。</para>
    /// <para>【NP75·2026-11-21】参数 `instance` 参与 `OnlyWhenSourceZone` 判定：CQ014 从手牌正常打出时
    /// 不该弹这个窗；不传 `instance` 的旧调用点行为不变（照旧弹，权威侧仍按来源区放行/拦截）。</para>
    public bool NeedsExtraCostRevealChoice(PlayerCardData tmpl, CardInstance instance = null)
        => tmpl?.ExtraCost != null
           && (tmpl.ExtraCost.Kind == ExtraCostKind.RevealHandCards
               || tmpl.ExtraCost.Kind == ExtraCostKind.TapAnySubCategory
               || tmpl.ExtraCost.Kind == ExtraCostKind.TapOneSubCategory
               || tmpl.ExtraCost.Kind == ExtraCostKind.SacrificeMany
               || tmpl.ExtraCost.Kind == ExtraCostKind.DiscardColored
               || (tmpl.ExtraCost.CounterDiscount != null
                   && (!tmpl.ExtraCost.CounterDiscountOptional || instance == null
                       || EE?.GetCounterCostCandidates(instance, tmpl.ExtraCost.CounterDiscount).Count > 0)))
           && (instance == null || ExtraCostAppliesNow(tmpl.ExtraCost, instance));

    /// <summary>【NP75·2026-11-21】区域的中文名（额外费用 `OnlyWhenSourceZone` 与日志共用同一套写法）。</summary>
    public static string ZoneNameOf(CardZone? zone) => zone switch
    {
        CardZone.Graveyard => "墓地",
        CardZone.HeadquartersZone => "集团总部",
        CardZone.SealedZone => "封印区",
        CardZone.AssetZone => "资产区",
        CardZone.Hand => "手牌",
        CardZone.Deck => "牌库",
        CardZone.AreaZone => "争夺区",
        CardZone.AttachedZone => "附属区",
        CardZone.CouncilZone => "秘社区",
        _ => "",
    };

    /// <summary>
    /// 【NP75·2026-11-21】`ExtraCostSpec.OnlyWhenSourceZone` 的**唯一判据**：此刻是否要支付这条额外费用。
    ///
    /// 供两处共用（避免选择窗与权威校验各判一遍而分叉）：
    ///  · `TryResolveExtraCost`（权威：要不要真的收费/失败）；
    ///  · `NeedsExtraCostRevealChoice`（UI：要不要弹选择窗）。
    ///
    /// `instance == null`（只有模板、没有实例的模板级 API）⇒ 判不了来源区，按要付处理
    /// （到这里只是多弹一个窗；真正的拒绝由权威侧按实例判定）。
    /// </summary>
    public static bool ExtraCostAppliesNow(ExtraCostSpec spec, CardInstance instance)
    {
        // XG041 只有标志支付，没有其他额外费用种类。仍须走宣告时的分配窗口。
        if (spec == null || (spec.Kind == ExtraCostKind.None && spec.CounterDiscount == null)) return false;
        if (string.IsNullOrEmpty(spec.OnlyWhenSourceZone)) return true;
        if (instance == null) return true;
        return string.Equals(ZoneNameOf(instance.CurrentZone), spec.OnlyWhenSourceZone,
            System.StringComparison.Ordinal);
    }

    /// <summary>
    /// 【NP75·2026-11-21】`DiscardColored`（CQ014 弃一张【红】牌）的**唯一候选判据**：打出者手牌中
    /// 颜色命中的那些牌，排除正在打出的本卡（它此刻还在手牌区，不能自己给自己付费用）。
    ///
    /// 选择窗与权威校验都调这里（与 `GetExtraCostTapCandidates` 同一纪律：候选只写一份）。
    /// </summary>
    public System.Collections.Generic.List<CardInstance> GetExtraCostDiscardCandidates(int playerId,
        CardInstance source, string color)
    {
        var result = new System.Collections.Generic.List<CardInstance>();
        var all = _zoneManager?.GetZoneCards(CardZone.Hand, playerId)
                  ?? new System.Collections.Generic.List<CardInstance>();
        foreach (var c in all)
        {
            if (c == null || c.CurrentZone != CardZone.Hand) continue;
            if (c.ControllerId != playerId) continue;
            if (source != null && ReferenceEquals(c, source)) continue;   // 正在打出的本卡不算
            bool colorOk = string.IsNullOrEmpty(color)
                || CardColorNames.MatchesAny(c.PlayerTemplate?.Colors, color, out _);
            if (colorOk) result.Add(c);
        }
        return result;
    }

    /// <summary>
    /// 按额外费用声明枚举未横置的本方角色，或地区中包括附属在内的本方正面牌，
    /// 具有 `TapSubCategory` 子类别。选择窗与权威复检都调这里（避免两处各判一遍）。
    /// </summary>
    public System.Collections.Generic.List<CardInstance> GetExtraCostTapCandidates(int playerId, string subCategory,
        bool includeAttachments = false)
    {
        var result = new System.Collections.Generic.List<CardInstance>();
        if (includeAttachments)
            return _zoneManager?.GetFaceUpAreaCards(playerId).FindAll(c => !c.IsTapped && c.HasSubCategory(subCategory))
                ?? result;
        var all = _zoneManager?.GetFaceUpAreaCharacters(playerId)
                  ?? new System.Collections.Generic.List<CardInstance>();
        foreach (var c in all)
        {
            if (c.IsTapped) continue;
            if (!string.IsNullOrWhiteSpace(subCategory) && !c.HasSubCategory(subCategory.Trim())) continue;
            result.Add(c);
        }
        return result;
    }

    /// <summary>【K10·额外费用】展示手牌的候选（＝打出者当前手牌，按手牌顺序）。
    /// **排除 `source`（正在打出的这张牌本身）**：卡文"展示任意数量的**手牌**"指手牌中**其它**的牌——
    /// 正在打出的牌此刻虽然还在手牌区（付费发生在入堆叠之前），但它已经"被展示/被打出"，
    /// 不能拿自己给自己减费（否则每打一张 JC081 都白减 1：JC081 自身组织就是【圣贤】）。</summary>
    public System.Collections.Generic.List<CardInstance> GetExtraCostRevealCandidates(int playerId,
        CardInstance source = null)
    {
        var all = _zoneManager?.GetZoneCards(CardZone.Hand, playerId)
                  ?? new System.Collections.Generic.List<CardInstance>();
        if (source == null) return all;
        var list = new System.Collections.Generic.List<CardInstance>();
        foreach (var c in all)
            if (c != null && !ReferenceEquals(c, source)) list.Add(c);
        return list;
    }

    /// <summary>【K10·额外费用】某张手牌是否算"合格展示牌"（命中 `RevealFilter`，如 JC081 的
    /// `组织:圣贤|域:神圣`）——与付费阶段**同一实现** `CostModFilter.Matches`，View 展示减免数用它。</summary>
    public bool IsQualifiedRevealCard(PlayerCardData tmpl, CardInstance handCard)
    {
        if (tmpl?.ExtraCost == null || handCard == null) return false;
        return CostModFilter.Matches(tmpl.ExtraCost.RevealFilter, handCard,
            handCard.PlayerTemplate?.CardName, handCard.PlayerTemplate?.Organization);
    }

    /// <summary>
    /// 【K10·额外费用】"牺牲一个角色"作**打出费用**的候选（＝本方场上正面角色；口径与 P3·K22 牺牲代价
    /// **同一实现** `EffectEngine.GetSacrificeCandidates`，不会分叉）。空集 ⇒ 该卡**不能打出**（A21）。
    /// 【XQ 批H5】`SacrificeAsset` 走 <see cref="GetExtraCostSacrificeAssetCandidates"/>（候选集合不同）。
    /// </summary>
    public System.Collections.Generic.List<CardInstance> GetExtraCostSacrificeCandidates(CardInstance card)
    {
        var empty = new System.Collections.Generic.List<CardInstance>();
        var tmpl = card?.PlayerTemplate;
        if (!NeedsExtraCostPlayerChoice(tmpl) || EE == null) return empty;
        if (tmpl.ExtraCost.Kind == ExtraCostKind.SacrificeAsset)
            return GetExtraCostSacrificeAssetCandidates(card);
        var spec = tmpl.ExtraCost.Sacrifice ?? new SacrificeCostSpec();
        return EE.GetSacrificeCandidates(card, spec) ?? empty;
    }

    /// <summary>
    /// 【XQ 批H5·2026-11-03】"牺牲一个**资产**"作打出费用的候选＝**打出者本方资产区**的全部卡
    /// （`CardZone.AssetZone`，与 `EffectEngine.CollectSacrificeChoiceCandidates` 的「资产」口径同源：
    /// 只按区域判定，不筛子类别/朝向/横置）。
    /// 空集 ⇒ 该卡**不能打出**（`ExtraCostSpec.Mandatory` 的必须支付类语义，fail-closed）。
    /// </summary>
    public System.Collections.Generic.List<CardInstance> GetExtraCostSacrificeAssetCandidates(CardInstance card)
    {
        var empty = new System.Collections.Generic.List<CardInstance>();
        if (card == null || _zoneManager == null) return empty;
        var all = _zoneManager.GetZoneCards(CardZone.AssetZone, card.ControllerId)
                  ?? new System.Collections.Generic.List<CardInstance>();
        var result = new System.Collections.Generic.List<CardInstance>();
        foreach (var c in all)
            if (c != null && !c.IsDying) result.Add(c);
        return result;
    }

    /// <summary>
    /// 【K10·额外费用·统一实现】**打出**与**暗藏者现身**共用的额外费用解析：
    /// 把卡声明的 `PlayerCardData.ExtraCost` 解析成四个量（牺牲对象 / 展示的手牌 / 额外费用 / 一次性减免），
    /// 并在解析期做完整校验（fail-closed）：
    ///  · `SacrificeCharacter`（JC049，**必须支付**）：候选＝本方场上正面角色；指定 UID 必须命中候选，
    ///    未指定 → 确定性兜底取第一个（与"牺牲代价"同款纪律）；**无候选 → 失败**；
    ///  · `PayTargetCost`（JC135，**必须支付**）：X＝目标印刷费用；**无目标 → 失败**（故"现身"路径下
    ///    该形态无法满足 ⇒ 拒绝现身，绝不放行未付额外费用的现身）；
    ///  · `RevealHandCards`（JC081，**可选**）：展示的牌必须在**该玩家手牌**内且**不含本卡自身**（防自我减费）；
    ///    命中 `RevealFilter` 的张数＝一次性减免；未提供且 `Mandatory` → 失败。
    /// 返回 false 时 `failReason` 给出原因（调用方自行打日志/拒绝本次动作）。
    /// </summary>
    private bool TryResolveExtraCost(PlayerCardData tmpl, CardInstance instance, int playerId, string targetCardUid,
        string extraSacrificeUid, System.Collections.Generic.IList<string> extraRevealUids,
        out CardInstance extraSacrifice, out System.Collections.Generic.List<CardInstance> extraRevealCards,
        out int extraMana, out int extraDiscount, out string failReason, bool log = true)
    {
        extraSacrifice = null;
        extraRevealCards = new System.Collections.Generic.List<CardInstance>();
        extraMana = 0;
        extraDiscount = 0;
        failReason = null;
        var extraSpec = tmpl?.ExtraCost;
        if (extraSpec == null || extraSpec.Kind == ExtraCostKind.None) return true;

        // 【NP75·2026-11-21】`OnlyWhenSourceZone`：本额外费用只在从指定来源区打出时要求支付。
        // CQ014「可以从**墓地**中打出…但需要弃一张【红】牌」——从手牌正常打出时**不弃**。
        // 判定读此刻实例所在区（本方法在 `MoveCardToStackForPlay` 之前调用，来源区尚未被改写）。
        // 🔴 判据只有 `ExtraCostAppliesNow` 一份：选择窗（`NeedsExtraCostRevealChoice`）也调它，
        //    两处各写一遍必然分叉（窗口按"要付"弹、权威按"不付"放行，或反之）。
        if (!ExtraCostAppliesNow(extraSpec, instance))
        {
            if (log) GD.Print($"[TurnManager] 【K10 额外费用】{tmpl.CardName}：来源区＝{ZoneNameOf(instance?.CurrentZone)}" +
                     $"（需为「{extraSpec.OnlyWhenSourceZone}」）→ 本次不支付额外费用");
            return true;
        }

        switch (extraSpec.Kind)
        {
            case ExtraCostKind.PayOneCard:
            {
                var legal = EE.GetCardCostCandidates(instance, extraSpec.CardPayment, null, playerId);
                var paidCard = extraRevealUids?.Count > 0
                    ? extraRevealUids.Count == 1 ? legal.Find(card => card.UID == extraRevealUids[0]) : null
                    : legal.FirstOrDefault();
                if (extraSpec.CardPayment?.CostAction == null || paidCard == null)
                {
                    failReason = "没有合法的一张牌可支付额外费用";
                    return false;
                }
                extraRevealCards.Add(paidCard);
                return true;
            }
            case ExtraCostKind.DynamicDiscount:
            {
                // 【NP60·2026-11-17】旧口径：现身（翻面）不是"正面打出" ⇒ 不减费（JZ033 卡文只写"正面打出"）。
                // 卡文明确写"打出**或翻面**"的（XG031）用 `AppliesOnCovert=true` 打开这条通道；
                // 缺省 false ⇒ 旧卡逐字不变。
                if (instance.IsCovert && !extraSpec.AppliesOnCovert) return true; // 现身不是正面打出。
                var ctx = new EffectValueResolver.ValueContext { Source = instance, Target = string.IsNullOrEmpty(targetCardUid) ? null : _cardManager.GetInstance(targetCardUid),
                    SourceControllerAtTrigger = playerId, CardManager = _cardManager, ZoneManager = _zoneManager,
                    PlayerManager = _playerManager, AreaManager = _areaManager };
                if (EffectValueResolver.Evaluate(extraSpec.DiscountExpr, in ctx, out extraDiscount, out failReason) != EffectValueResolver.ValueEvalResult.Ok)
                    return false;
                if (extraDiscount < 0) { failReason = "动态减费不能为负"; return false; }
                return true;
            }
            case ExtraCostKind.SacrificeMany:
            {
                int required = extraSpec.SacrificeCount;
                var legal = EE.GetSacrificeCandidates(instance, extraSpec.Sacrifice ?? new SacrificeCostSpec());
                var ids = extraRevealUids ?? new System.Collections.Generic.List<string>();
                if (required < 0 || required > 0 && ids.Count != required)
                { failReason = "牺牲数量不符合额外费用"; return false; }
                foreach (var uid in ids)
                {
                    var c = legal.Find(x => x.UID == uid);
                    if (c == null || extraRevealCards.Contains(c))
                    { failReason = "牺牲候选非法或重复"; return false; }
                    extraRevealCards.Add(c);
                }
                // 【CQ012·2026-11-19】「牺牲X个角色。打出或付费现身…费用减少X」——
                // X 就是**这一次选中的张数**（`required==0` 时由玩家自由定），故减费量＝已校验通过的 `extraRevealCards.Count`。
                // 必须在候选校验**之后**取数：校验前 `extraRevealCards` 里可能已有非法项被丢弃的口径不存在
                // （本分支只在全部 uid 命中 legal 且不重复时才走到这里，失败已提前 return）。
                // 缺省 `DiscountEqualsSacrificeCount=false` ⇒ WM085 等旧卡减费量仍为 0（逐字不变）。
                int discountPer = extraSpec.DiscountPerSacrifice > 0
                    ? extraSpec.DiscountPerSacrifice
                    : (extraSpec.DiscountEqualsSacrificeCount ? 1 : 0);
                if (discountPer > 0) extraDiscount = extraRevealCards.Count * discountPer;
                return true;
            }
            case ExtraCostKind.SacrificeCharacter:
            {
                var sacSpec = extraSpec.Sacrifice ?? new SacrificeCostSpec();
                var candidates = EE.GetSacrificeCandidates(instance, sacSpec);
                if (candidates.Count == 0)
                {
                    failReason = "无合法牺牲对象（该额外费用必须支付）";
                    return false;
                }
                if (!string.IsNullOrEmpty(extraSacrificeUid))
                {
                    extraSacrifice = candidates.Find(c => string.Equals(c.UID, extraSacrificeUid, System.StringComparison.Ordinal));
                    if (extraSacrifice == null)
                    {
                        failReason = $"指定的牺牲候选 {extraSacrificeUid} 不合法";
                        return false;
                    }
                }
                else
                {
                    extraSacrifice = candidates[0];
                    if (log) GD.Print($"[TurnManager] ⚠ 【K10 额外费用】未指定牺牲候选 → 确定性兜底取第一个合法候选（{extraSacrifice.PlayerTemplate?.CardName}）");
                }
                return true;
            }
            // 【XQ 批H5·2026-11-03】XQ050「额外费用：牺牲一个资产」——候选＝本方资产区（`SacrificeAsset`）。
            // 与上一分支**同一纪律**（必须支付 / 指定必命中 / 未指定走确定性兜底），只有候选集合不同；
            // 按新规 D「已测原语只加不改」，本分支**独立成块**，不改动 `SacrificeCharacter` 的既有实现。
            case ExtraCostKind.SacrificeAsset:
            {
                var assetCandidates = GetExtraCostSacrificeAssetCandidates(instance);
                if (assetCandidates.Count == 0)
                {
                    failReason = "无合法牺牲对象（本方资产区为空，该额外费用必须支付）";
                    return false;
                }
                if (!string.IsNullOrEmpty(extraSacrificeUid))
                {
                    extraSacrifice = assetCandidates.Find(c => string.Equals(c.UID, extraSacrificeUid, System.StringComparison.Ordinal));
                    if (extraSacrifice == null)
                    {
                        failReason = $"指定的牺牲候选 {extraSacrificeUid} 不是本方资产";
                        return false;
                    }
                }
                else
                {
                    extraSacrifice = assetCandidates[0];
                    if (log) GD.Print($"[TurnManager] ⚠ 【K10 额外费用】未指定牺牲资产 → 确定性兜底取第一个合法候选（{extraSacrifice.PlayerTemplate?.CardName}）");
                }
                return true;
            }
            case ExtraCostKind.PayTargetCost:
            {
                var payTarget = string.IsNullOrEmpty(targetCardUid) ? null : _cardManager?.GetInstance(targetCardUid);
                if (payTarget == null)
                {
                    failReason = "需先选定目标（X＝目标印刷费用），当前无目标";
                    return false;
                }
                extraMana = Math.Max(0, payTarget.PlayerTemplate?.Cost ?? 0);
                if (log) GD.Print($"[TurnManager] 【K10 额外费用】{tmpl.CardName}：X＝目标 {payTarget.PlayerTemplate?.CardName} 的印刷费用 {extraMana}");
                return true;
            }
            case ExtraCostKind.RevealHandCards:
            {
                if (extraRevealUids != null && extraRevealUids.Count > 0)
                {
                    int qualified = 0;
                    foreach (var uid in extraRevealUids)
                    {
                        var c = _cardManager?.GetInstance(uid);
                        if (c == null || c.CurrentZone != CardZone.Hand || c.ControllerId != playerId)
                        {
                            failReason = $"展示候选 {uid} 不在你的手牌";
                            return false;
                        }
                        // 正在打出的本卡自身不计入"展示的手牌"（防自我减费，与候选枚举同一口径）
                        if (ReferenceEquals(c, instance)) continue;
                        extraRevealCards.Add(c);
                        if (CostModFilter.Matches(extraSpec.RevealFilter, c, c.PlayerTemplate?.CardName, c.PlayerTemplate?.Organization))
                            qualified++;
                    }
                    extraDiscount = qualified;
                    if (log) GD.Print($"[TurnManager] 【K10 额外费用】{tmpl.CardName}：展示 {extraRevealCards.Count} 张，其中合格 {qualified} 张 → 减免 {extraDiscount}");
                    return true;
                }
                if (extraSpec.Mandatory)
                {
                    failReason = "需展示任意数量手牌（未提供）";
                    return false;
                }
                return true;   // 可选：不展示＝全额支付
            }
            // 【NP75·2026-11-21】CQ014 盖罗涅的召令「需要**弃一张【红】牌**作为额外费用」。
            // 口径（用户 2026-11-21 裁定 Q2）：**手牌 · 按颜色 · 不展示**——"弃掉的自然是红的"，
            // 不给对手看牌面、也不产生任何减费。落地（真正进墓地 + 广播 OnDiscard）由调用方在付费之后统一执行。
            case ExtraCostKind.DiscardColored:
            {
                string wantColor = extraSpec.DiscardColor ?? "";
                // 候选只写一份：与选择窗同一个实现（`GetExtraCostDiscardCandidates`）。
                var legalDiscard = GetExtraCostDiscardCandidates(playerId, instance, wantColor);
                if (legalDiscard.Count == 0)
                {
                    // 卡文是"需要弃…作为额外费用"（必须支付）⇒ 没有合法红牌就不能从墓地打出。
                    if (extraSpec.Mandatory) { failReason = $"无合法候选（手牌中没有【{wantColor}】牌，该额外费用必须支付）"; return false; }
                    return true;
                }
                if (extraRevealUids != null && extraRevealUids.Count > 0)
                {
                    if (extraRevealUids.Count != 1)
                    { failReason = "弃牌额外费用只需且必须指定 1 张"; return false; }
                    var picked = legalDiscard.Find(c => string.Equals(c.UID, extraRevealUids[0], System.StringComparison.Ordinal));
                    if (picked == null)
                    { failReason = $"指定的弃牌候选 {extraRevealUids[0]} 不是手牌中的【{wantColor}】牌"; return false; }
                    extraRevealCards.Add(picked);
                    if (log) GD.Print($"[TurnManager] 🗑 【K10 额外费用】{tmpl.CardName}：弃一张【{wantColor}】牌" +
                             $"（{picked.PlayerTemplate?.CardName}，不展示）");
                    return true;
                }
                if (extraSpec.Mandatory)
                {
                    // 未指定时**不替玩家挑**：弃哪张是玩家的选择（挑错等于替玩家做决策）。
                    failReason = $"弃牌额外费用未指定（手牌中有 {legalDiscard.Count} 张【{wantColor}】牌可选）";
                    return false;
                }
                return true;
            }
            // 【LC 批B4·2026-11-07】LC009 辟邪十字架「额外费用：若**结附的目标**是僧侣角色，则费用减少 2」。
            // 判定对象＝**打出时已经选定的目标**（用户 2026-11-07 口径：直接用它，不做延后绑定的特殊处理）。
            // 语义是「若…则减 N」⇒ 不满足就减 0、**照样能打出**（fail-open，与上面几种"必须支付"相反）。
            case ExtraCostKind.ConditionalDiscount:
            {
                // 【NP06-B·2026-11-15·方案 A】条件种类扩展：缺省 `None` ＝旧语义（看**打出目标**的子类别，LC009）。
                // 新增两类"看控制者场上"的条件（CQ020「若你操控名为阿瓦隆隐士的角色，费用 -2」）：
                // 条件只看**支付时点**的局面，不满足 ⇒ 减 0、**照样按全价打出**（本项永不阻塞）。
                if (extraSpec.ConditionKind is ExtraCostDiscountCondition.ControlsNamedCharacter
                    or ExtraCostDiscountCondition.ControlsSubCategoryCharacter or ExtraCostDiscountCondition.ControlsOwnCore)
                {
                    string param = extraSpec.ConditionParam ?? "";
                    bool condHit = extraSpec.ConditionKind switch
                    {
                        ExtraCostDiscountCondition.ControlsNamedCharacter => EE.ControlsNamedCharacter(playerId, param),
                        ExtraCostDiscountCondition.ControlsOwnCore => _zoneManager?.GetCoreCharacterInPlay(playerId)?.EffectiveControllerId == playerId,
                        _ => EE.ControlsSubCategoryCharacter(playerId, param, 1),
                    };
                    extraDiscount = condHit ? Math.Max(0, extraSpec.DiscountAmount) : 0;
                    if (log) GD.Print($"[TurnManager] 【K10 额外费用·NP06-B】{tmpl.CardName}：条件（{param}）" +
                             $"{(condHit ? "满足" : "不满足")} → 减费 {extraDiscount}");
                    return true;
                }
                var condTarget = string.IsNullOrEmpty(targetCardUid) ? null : _cardManager?.GetInstance(targetCardUid);
                if (condTarget == null)
                {
                    if (log) GD.Print($"[TurnManager] 【K10 额外费用】{tmpl.CardName}：条件减费未命中（无目标）→ 全额支付");
                    return true;
                }
                string wantSub = extraSpec.ConditionSubCategory ?? "";
                bool hit = string.IsNullOrEmpty(wantSub) || condTarget.HasSubCategory(wantSub);
                extraDiscount = hit ? Math.Max(0, extraSpec.DiscountAmount) : 0;
                if (log) GD.Print($"[TurnManager] 【K10 额外费用】{tmpl.CardName}：目标「{condTarget.PlayerTemplate?.CardName}」" +
                         $"{(hit ? "满足" : "不满足")}条件（子类别 '{wantSub}'）→ 减费 {extraDiscount}");
                return true;
            }
            // 【LC 批B4·LC008】「横置任意数量的本方僧侣，每横置一个减 1」。
            // 选中的卡放进 `extraRevealCards`（此时它表示「额外费用多选命中的卡」），由支付阶段
            // 按本 Kind **横置**（而不是像 JC081 那样展示）。候选唯一判据＝GetExtraCostTapCandidates。
            case ExtraCostKind.TapAnySubCategory:
            {
                if (extraRevealUids == null || extraRevealUids.Count == 0)
                    return true;   // 可选：一个都不横置＝全额支付，照样能打出
                var legal = GetExtraCostTapCandidates(playerId, extraSpec.TapSubCategory, extraSpec.TapIncludesAttachments);
                foreach (var uid in extraRevealUids)
                {
                    var c = legal.Find(x => string.Equals(x.UID, uid, System.StringComparison.Ordinal));
                    if (c == null)
                    {
                        failReason = $"横置候选 {uid} 不合法（须是本方未横置的『{extraSpec.TapSubCategory}』）";
                        return false;
                    }
                    if (extraRevealCards.Contains(c))
                    {
                        failReason = $"横置候选 {uid} 重复（同一张卡不能减费两次）";
                        return false;
                    }
                    extraRevealCards.Add(c);
                }
                extraDiscount = extraRevealCards.Count;   // 「每横置一个 … 减少 1」
                if (log) GD.Print($"[TurnManager] 【K10 额外费用】{tmpl.CardName}：横置 {extraDiscount} 个" +
                         $"『{extraSpec.TapSubCategory}』→ 减免 {extraDiscount}");
                return true;
            }
            // 【CQ003·2026-11-18】「额外费用：**你可以横置一个本方法师角色**」——可选、恰好一个、**不减费**。
            // 与上一分支同源复用候选判据（`GetExtraCostTapCandidates`），差别只有三点：
            //  ① 数量上限 1（多传 ⇒ 拒绝，不静默丢弃——玩家会以为付了 2 个）；
            //  ② `extraDiscount` 恒 0（卡文没有"减少"二字，减费是 LC008 那条的语义）；
            //  ③ 支付凭据写到实例（`ExtraCostPaid`），由效果侧条件 `已支付额外费用` 读取。
            case ExtraCostKind.TapOneSubCategory:
            {
                if (extraRevealUids == null || extraRevealUids.Count == 0)
                    return true;   // 「你可以」⇒ 不横置＝全额支付，照样能打出
                if (extraRevealUids.Count > 1)
                {
                    failReason = "额外费用只需横置一个角色，不接受多个";
                    return false;
                }
                var tapLegal = GetExtraCostTapCandidates(playerId, extraSpec.TapSubCategory);
                string tapUid = extraRevealUids[0];
                var tapCard = tapLegal.Find(x => string.Equals(x.UID, tapUid, System.StringComparison.Ordinal));
                if (tapCard == null)
                {
                    failReason = $"横置候选 {tapUid} 不合法（须是本方未横置的『{extraSpec.TapSubCategory}』角色）";
                    return false;
                }
                extraRevealCards.Add(tapCard);
                extraDiscount = 0;   // 本形态**不减费**（卡文只写"横置一个"，没有"减少"）
                GD.Print($"[TurnManager] 【K10 额外费用·CQ003】{tmpl.CardName}：横置一个" +
                         $"『{extraSpec.TapSubCategory}』（不减费，作为后续效果的前提）");
                return true;
            }
            case ExtraCostKind.PayFixedMana:
            {
                // 【CQ024·2026-11-19】「额外费用：你可以支付 3」——固定金额，与目标无关。
                // `extraRevealUids` 为空 ⇒ 玩家选择不付（`Mandatory=false`）：照常打出，只是不解锁后续。
                if (extraSpec.Mandatory && (extraRevealUids == null || extraRevealUids.Count == 0))
                {
                    failReason = $"额外费用必须支付 {extraSpec.FixedAmount} 点";
                    return false;
                }
                if (extraRevealUids == null || extraRevealUids.Count == 0)
                {
                    if (log) GD.Print($"[TurnManager] 【K10 额外费用·CQ024】{tmpl.CardName}：玩家选择不支付 {extraSpec.FixedAmount} 点");
                    return true;
                }
                extraMana += extraSpec.FixedAmount;   // 额外**支付**（不是减费）
                if (log) GD.Print($"[TurnManager] 【K10 额外费用·CQ024】{tmpl.CardName}：支付 {extraSpec.FixedAmount} 点（额外费用）");
                return true;
            }
            default:
                failReason = $"未登记的额外费用种类「{extraSpec.Kind}」";
                return false;
        }
    }
    /// <summary>
    /// 【LC028·2026-11-11 用户裁定】「**不能被响应**」的权威判定（单一真相源）。
    ///
    /// 语义（用户原文）：*"这个效果在堆叠内还没有结算前，不能把行动/快速行动/事务卡打出加入堆叠，
    /// 但是可以触发效果"*；追加裁定：*"也拦**激活效果（行动效果）**，只有**触发效果**不拦"*。即：
    ///   · 堆叠里还有一张「卡文声明不能被响应」的卡**尚未结算** ⇒ **禁止任何新的卡打出**（全部档位）；
    ///   · **激活效果同样禁止**（消费点：`ActivateEligibility.CheckActivateCore`、
    ///     `EffectEngine.ActivateAbility`——两处都调本方法，跑不了）；
    ///   · **只有触发效果不拦**：触发走 `TriggerRegistry` → `RunTriggerPhase`，从不经过上面两个门禁，
    ///     所以这里**不需要**给触发开白名单（多写一个白名单反而会漏）。
    ///
    /// 判据＝`EffectData.PlayTiming == PlayTiming.NonResponsive`（卡面自己声明），不新增数据字段：
    /// 将来 BH053 晨光熹微 / BQ015 "愿景" / JZ042 末日钟降临 / JZ055 传奇落幕 等同款卡制作时自动生效。
    ///
    /// 为什么不用 `StaticKind`：静止标志以"来源卡在生效区"为前提，而这里要判的恰恰是
    /// "**卡还在堆叠里、尚未落到任何区域**"的状态——静止通道到那时根本看不到它。
    ///
    /// 只看**卡片型条目**（`StackEntry.IsCard`）：行动/触发产生的效果型条目没有卡本体，不存在"不能被响应"。
    ///
    /// 【R02·2026-11-30】上面这条"只看卡片型条目"被实测否掉了两半：
    ///  · **漏**：WM094 的「该能力不能被响应」写在 **附属激活能力**（`AttachmentActivated`）上，
    ///    发动后入栈的是**效果型**条目（`IsCard=false`、`FromActivation=true`），旧实现直接 `continue` ⇒ 不锁，
    ///    玩家可以拿快速行动去响应一条卡面明说"不能被响应"的能力。
    ///  · **误伤**：反过来，卡片型条目旧实现扫**整张卡的全部效果**，只要有一条带 `CannotBeRespondedTo` 就锁。
    ///    WM094 本体打出时，它的 EffectDataList 里那条**激活能力**（`AttachmentActivated` + `CannotBeRespondedTo`）
    ///    会被读到 ⇒ 连带把"打出 WM094 本体"也判成不可响应。
    ///
    /// 现在的口径＝**按栈条类型读它实际承载的那一条声明**：
    ///  · 卡片型（`IsCard=true`）＝打出这张卡 ⇒ 只认**出牌级**声明：跳过激活类时机
    ///    （`CharacterActivated/AttachmentActivated/CouncilActivated`——那些是"发动才用"，不是"打出"），
    ///    其余（`OnSorceryCast` 如 JZ042/JZ055、事务卡等）照旧；
    ///  · 效果型（`IsCard=false`）＝读条目自带的那一条效果（`EffectDataEffect`，旧条目回落 `StackEffect.EffectDataRef`），
    ///    不再一律跳过。
    /// 触发效果从不经过本门禁（`RunTriggerPhase` 不走 `PlayCard`/`ActivateAbility`），所以这里放宽不会让触发被拦。
    /// </summary>
    public bool IsStackLockedByNonResponsivePlay()
    {
        var sm = StackManagerRef;
        if (sm == null || sm.IsEmpty) return false;
        foreach (var e in sm.Entries)
            if (IsNonResponsiveEntry(e)) return true;
        return false;
    }

    internal static bool IsNonResponsiveEntry(Script.Game.Entities.StackEntry e)
    {
        if (e == null) return false;
        if (e.NonResponsiveCoreEntry) return true;

        if (e.IsCard)
        {
            // 卡片型＝"打出这张卡"。只读出牌级声明，激活能力上的「不能被响应」不在此列（R02 误伤）。
            var list = e.SourceCard?.PlayerTemplate?.EffectDataList;
            if (list == null) return false;
            foreach (var eff in list)
            {
                if (eff == null || IsActivationOnlyTiming(eff.Timing)) continue;
                if (eff.PlayTiming == Script.Data.Effects.PlayTiming.NonResponsive || eff.CannotBeRespondedTo)
                    return true;
            }
            return false;
        }

        // 效果型＝"某条能力/效果在堆叠上"。读它自己那一条（R02 漏判：WM094 的激活能力条）。
        var own = e.EffectDataEffect ?? e.StackEffect?.EffectDataRef;
        return own != null && (own.PlayTiming == Script.Data.Effects.PlayTiming.NonResponsive || own.CannotBeRespondedTo);
    }

    /// <summary>
    /// 【R02】"只有在发动时才会用到"的时机（激活类）：不是出牌，故不参与"打出这张卡不能被响应"的判定。
    /// 判据只认枚举值，不给卡牌留白名单口子。
    /// </summary>
    private static bool IsActivationOnlyTiming(Script.Data.Effects.EffectTiming timing)
        => timing is Script.Data.Effects.EffectTiming.CharacterActivated
                or Script.Data.Effects.EffectTiming.AttachmentActivated
                or Script.Data.Effects.EffectTiming.CouncilActivated;

    // ============================================================
    // 【2026-11-22·用户报障】"出牌被拒只弹一句总话术"＋"先让玩家选分支/付费用/选目标，选完才告知不能打"
    //
    // 两个问题同一根因：入站门禁散落在 `PlayCard` 内部、且拒绝时只打日志不回原因；而
    // `GodotIntentRouter` 在拿到出牌意图后**先**把意图交给「额外费用 / 模式分支 / 多目标 / 目标玩家」
    // 四条服务端接管流程（它们会立刻给玩家下发选择请求），选完才走 `PlayCard` ⇒ 玩家先选、后被告知不能打。
    //
    // 收口方式：
    //   · `CheckPlayCardGate` ＝ 与目标无关的**入站门禁单一真相源**，顺序即用户裁定：
    //     **行动权 → 门禁 → 忠诚**；供 `PlayCard` 自身与「接管流程之前」的前置检查共用（不写第二份）。
    //   · `PlayCard` 的每一处拒绝都经 `PlayDeny` 落下可读原因（`LastPlayDenyReason`），
    //     由 `PlayerActionService` → `IntentResult.Error` 原样回给客户端提示窗。
    // ============================================================
    public enum PlayDenyStage
    {
        None = 0,
        ActionRight = 1,   // 没有行动权（第一优先）
        Gate = 2,          // 门禁（阶段/堆叠/来源区/封锁/时机…）
        Target = 3,        // 目标不合法
        Cost = 4,          // 费用不足
        Loyalty = 5,       // 忠诚不足（第三优先）
    }

    /// <summary>最近一次出牌被拒的**分类**（供 UI/测试区分"行动权 / 门禁 / 忠诚"）。</summary>
    public PlayDenyStage LastPlayDenyStage { get; private set; }

    /// <summary>最近一次出牌被拒的**可读原因**（中文，可直接展示给玩家）。</summary>
    public string LastPlayDenyReason { get; private set; }

    /// <summary>统一拒绝出口：写原因 + 留痕，返回 false（供 `return PlayDeny(...)` 使用）。</summary>
    private bool PlayDeny(PlayDenyStage stage, string reason)
    {
        LastPlayDenyStage = stage;
        LastPlayDenyReason = reason;
        GD.Print($"❌ [TurnManager] 出牌被拒（{stage}）：{reason}");
        return false;
    }

    /// <summary>阶段中文名（唯一出口＝<see cref="GetPhaseDisplayName"/>，此处只做无地区序号的简写）。</summary>
    private static string PhaseName(TurnPhase phase) => GetPhaseDisplayName(phase);

    /// <summary>本玩家当前是否处于「自己的行动步骤」（只判步骤归属，优先权/堆叠另判）。</summary>
    private bool IsInOwnActionStep(int playerId)
        => FirstPlayerId == playerId
            ? CurrentPhase == TurnPhase.ActionFirst
            : CurrentPhase == TurnPhase.ActionSecond;

    /// <summary>
    /// 【忠诚不足】生成"缺哪个颜色/领域、差多少"的可读说明（与 `CanPayLoyalty` 同一份数据源）。
    /// 精确匹配已经失败（本方法只在失败后调用），因此这里只列差额；替代许可不在本方法内判定。
    /// </summary>
    private string DescribeLoyaltyShortfall(int playerId, PlayerCardData tmpl, string action = "打出")
    {
        var colors = _playerManager?.GetColorLoyalty(playerId) ?? new Dictionary<CardColor, int>();
        var domains = _playerManager?.GetDomainLoyalty(playerId) ?? new Dictionary<MagicDomain, int>();
        var parts = new List<string>();
        if (tmpl != null)
        {
            if (tmpl.RequiresCoreLoyalty && _playerManager?.HasCoreLoyalty(playerId) != true)
                parts.Add("需要【核】忠诚");
            foreach (var req in tmpl.ColorLoyaltyRequirements)
            {
                int have = colors.TryGetValue(req.Color, out int c) ? c : 0;
                // 中文名走唯一映射（`CouncilRestriction.ColorName`），不在本类另写一份
                if (have < req.Amount)
                    parts.Add($"【{Script.Data.Cards.CouncilRestriction.ColorName(req.Color)}】需要 {req.Amount}，当前 {have}");
            }
            foreach (var req in tmpl.DomainLoyaltyRequirements)
            {
                int have = domains.TryGetValue(req.Domain, out int d) ? d : 0;
                if (have < req.Amount)
                    parts.Add($"【{Script.Data.Cards.CouncilRestriction.DomainName(req.Domain)}领域】需要 {req.Amount}，当前 {have}");
            }
        }
        string detail = parts.Count == 0 ? "" : "（" + string.Join("；", parts) + "）";
        return $"忠诚不足，无法{action}「{tmpl?.CardName}」{detail}";
    }

    /// <summary>
    /// 【2026-11-22】出牌前置门禁（单一真相源）。**顺序即用户裁定**：行动权 → 门禁 → 忠诚。
    ///
    /// 只判「与目标无关」的条件——目标类（地区子类别 / 戒严落点 / 多目标逐槽 / 卡级目标合法性）
    /// 必须在玩家选定目标之后才可能判，仍留在 `PlayCard` 里，并且同样带可读原因。
    ///
    /// <param name="fullAuthority">
    /// `true`（服务端）：判全部条件。
    /// `false`（客户端投影预检）：**只判绝不会因客户端数据不全而误判的三类**——
    ///   对局结束 / 行动权 / 时机门禁（堆叠空、行动步骤、`CannotBePlayedNormally`、费用可打出、隐匿）。
    /// 刻意跳过：原子锁（客户端锁状态可能残留）、来源区与持续效果封锁（客户端无 `EffectEngine`）、
    /// 忠诚（客户端拿不到忠诚替代许可 ⇒ 判了会误拦"有替代"的卡；此项由服务端的入口检查兜住）。
    /// </param>
    /// </summary>
    public bool CheckPlayCardGate(int playerId, string cardUid, out string reason, out PlayDenyStage stage,
        bool freePlay = false, bool asIfQuick = false, bool fullAuthority = true)
    {
        LastPlayDenyStage = PlayDenyStage.None;
        LastPlayDenyReason = null;
        return EvaluatePlayCardGate(playerId, cardUid, out reason, out stage, freePlay, asIfQuick, fullAuthority);
    }

    private List<string> ActivationSlotCandidates(EffectData ability, int index, CardInstance source, int playerId)
    {
        var slot = ability.TargetSlots[index];
        return slot.SealedOnSource || slot.Spec.MayOmitTargetWhenEmpty
            ? MultiTargetSlots.CollectCards(ability, index, playerId, null, _zoneManager, _cardManager,
                _playerManager, source, _areaManager).Select(card => card.UID).ToList()
            : GetTargetUidsForSpec(slot.Spec, source, source.ZoneDetailId, sorceryCaster: -1);
    }

    // 与发动选择窗口共用候选。所有必选卡槽都必须能分到不同的目标。
    internal bool CanFillActivationCardSlots(EffectData ability, CardInstance source, int playerId)
    {
        if (!MultiTargetSlots.IsMultiTarget(ability)) return true;
        return CanAssignActivationSlots(RequiredActivationSlots(ability, source, playerId, 0));
    }

    private List<List<string>> RequiredActivationSlots(EffectData ability, CardInstance source, int playerId, int start)
    {
        var slots = new List<List<string>>();
        for (int i = start; i < ability.TargetSlots.Count; i++)
        {
            var slot = ability.TargetSlots[i];
            if (slot?.Spec == null || slot.Optional || slot.Spec.MayOmitTargetWhenEmpty ||
                MultiTargetSlots.IsAreaSlot(slot) || MultiTargetSlots.IsPlayerSlot(slot)) continue;
            slots.Add(ActivationSlotCandidates(ability, i, source, playerId));
        }
        return slots;
    }

    private static bool CanAssignActivationSlots(List<List<string>> slots, List<string> picked = null, string proposed = null)
    {
        if (slots.Count == 0) return true;
        var owners = new Dictionary<string, int>();
        bool Assign(int index, HashSet<string> seen)
        {
            foreach (var uid in slots[index])
            {
                if (uid == proposed || picked?.Contains(uid) == true || !seen.Add(uid)) continue;
                if (owners.TryGetValue(uid, out int previous) && !Assign(previous, seen)) continue;
                owners[uid] = index;
                return true;
            }
            return false;
        }
        for (int i = 0; i < slots.Count; i++)
            if (!Assign(i, new HashSet<string>())) return false;
        return true;
    }

    internal sealed class ProjectedPlayFacts
    {
        internal readonly bool StackLocked;
        internal readonly PlayerManager.LoyaltyAssets Loyalty = new();
        internal bool? FreeCastSource;
        internal ProjectedPlayFacts(bool stackLocked) => StackLocked = stackLocked;
    }

    internal bool CanOfferNormalPlayForProjection(int playerId, string cardUid,
        ProjectedPlayFacts facts = null, bool? quick = null) =>
        EvaluatePlayCardGate(playerId, cardUid, out _, out _, false, false, true, facts, quick);

    // null 表示没有宣告时选择手牌的要求，空列表则表示当前不能打出。投影只使用是否为空。
    internal List<CardInstance> AnnouncedHandPlacementCandidates(int playerId, CardInstance source,
        out EffectData placement)
    {
        placement = source?.PlayerTemplate?.EffectDataList?.FirstOrDefault(effect =>
            effect?.Timing == EffectTiming.OnSorceryCast &&
            effect.Actions?.Any(EffectEngine.IsAnnouncedHandPlacement) == true);
        if (placement == null) return null;
        var action = placement.Actions.First(EffectEngine.IsAnnouncedHandPlacement);
        var candidates = EffectEngine.CollectPlaceHandCandidates(action, source, GetHandOf(playerId));
        candidates.Remove(source);
        return candidates;
    }

    private bool EvaluatePlayCardGate(int playerId, string cardUid, out string reason, out PlayDenyStage stage,
        bool freePlay, bool asIfQuick, bool fullAuthority, ProjectedPlayFacts facts = null, bool? quick = null)
    {
        reason = null;
        stage = PlayDenyStage.None;

        // ① 对局状态
        if (_playerManager != null && _playerManager.IsGameOver)
        {
            reason = "对局已经结束，不能再出牌";
            stage = PlayDenyStage.Gate;
            return false;
        }
        // 行动权的拒绝优先于锁和忠诚。
        if (PriorityPlayerId != playerId && !(freePlay && asIfQuick && IsSealPlay(playerId, cardUid)))
        {
            reason = $"现在没有行动权（当前行动权在玩家{PriorityPlayerId}）";
            stage = PlayDenyStage.ActionRight;
            return false;
        }
        if (fullAuthority && _atomicLock && !(freePlay && asIfQuick))
        {
            reason = "正在结算其它操作（响应窗口或触发窗口尚未关闭），请稍候再出牌";
            stage = PlayDenyStage.Gate;
            return false;
        }

        // ③ 卡牌本体
        var instance = _cardManager?.GetInstance(cardUid);
        if (instance == null)
        {
            reason = "找不到这张牌（可能已经不在手牌）";
            stage = PlayDenyStage.Gate;
            return false;
        }
        var tmpl = instance.PlayerTemplate;
        if (tmpl == null)
        {
            reason = "这张牌缺少卡牌数据，无法打出";
            stage = PlayDenyStage.Gate;
            return false;
        }

        // ③.1 来源区（服务端权威：手牌 / 声明了墓地行动的墓地 / 效果授予的来源许可）
        if (fullAuthority && tmpl.PlayFromGraveyardOnly && !instance.CurrentZone.IsGraveyardLike())
        {
            reason = $"「{tmpl.CardName}」只能从墓地打出";
            stage = PlayDenyStage.Gate;
            return false;
        }
        if (fullAuthority && instance.CurrentZone != CardZone.Hand)
        {
            bool graveyardPlay = (instance.CurrentZone.IsGraveyardLike() && tmpl.PlayableFromGraveyard)
                                 || EE?.HasPlaySourcePermission(instance, playerId) == true
                                 || IsCorePlaySource(instance, playerId);
            if (!graveyardPlay)
            {
                reason = $"「{tmpl.CardName}」只能从手牌打出（当前区域：{instance.CurrentZone}）";
                stage = PlayDenyStage.Gate;
                return false;
            }
        }

        // ③.2 持续效果类封锁（服务端权威）
        if (fullAuthority)
        {
            if (EE?.IsPlayBlockedByRememberedCost(instance, playerId) == true)
            {
                reason = $"「{tmpl.CardName}」的印刷费用受到禁令限制";
                stage = PlayDenyStage.Gate;
                return false;
            }
            if (EE?.IsPlayCategoryBlocked(tmpl) == true)
            {
                reason = $"「{tmpl.CardName}」被『不能打出该类别』的持续效果封锁";
                stage = PlayDenyStage.Gate;
                return false;
            }
            if (EE?.IsCouncilPlayOrUncoverBlocked(instance, playerId) == true)
            {
                reason = "秘社牌被『不能打出／不能现身秘社牌』的持续效果封锁";
                stage = PlayDenyStage.Gate;
                return false;
            }
            if (_zoneManager?.IsCoreRunawayPlayBlocked(instance, playerId) == true)
            {
                reason = "修格斯失控时只能打出本方核心角色和命令牌";
                stage = PlayDenyStage.Gate;
                return false;
            }
            if (EE?.IsOwnHandCharacterPlayBlocked(instance, playerId) == true)
            {
                reason = "手牌角色被『不能从手牌打出角色』的持续效果封锁";
                stage = PlayDenyStage.Gate;
                return false;
            }
        }

        // ③.3 卡文声明「不能正面打出」（模板级，客户端同样可判）
        if (tmpl.CannotBePlayedNormally)
        {
            reason = $"「{tmpl.CardName}」卡文声明『不能正面打出』（只能由效果放置进场）";
            stage = PlayDenyStage.Gate;
            return false;
        }

        // ③.4 「不能被响应」的堆叠封锁
        if (!freePlay && !asIfQuick && (facts?.StackLocked ?? IsStackLockedByNonResponsivePlay()))
        {
            reason = "堆叠里有『不能被响应』的牌尚未结算，此时不能把牌打出加入堆叠";
            stage = PlayDenyStage.Gate;
            return false;
        }

        // ④ 时机门禁（A/B/C 档划分与 `PlayCard` 原实现逐条等价）
        if (!asIfQuick)
        {
            bool isSorceryCard = (tmpl.CategoryFlag & CardCategory.Sorcery) != 0;
            bool cTier = (isSorceryCard && tmpl.CanPlayAsResponse()) || (quick ?? HasQuickPlayPermission(instance));
            bool bTier = isSorceryCard && !cTier && tmpl.LimitToActionPhaseOnly;   // B 档：限行动阶段
            if (!cTier && !bTier)
            {
                // 角色/附属＝A 档；事务卡默认＝A 档：堆叠必须为空 + 自己的行动步骤
                if (_stackManager != null && !_stackManager.IsEmpty)
                {
                    reason = "堆叠里还有未结算的牌（响应窗口尚未关闭），此时不能打出这张牌";
                    stage = PlayDenyStage.Gate;
                    return false;
                }
                if (!IsInOwnActionStep(playerId))
                {
                    reason = $"现在不是你的行动步骤（当前阶段：{PhaseName(CurrentPhase)}）";
                    stage = PlayDenyStage.Gate;
                    return false;
                }
            }
            else if (bTier)
            {
                if (CurrentPhase != TurnPhase.ActionFirst && CurrentPhase != TurnPhase.ActionSecond)
                {
                    reason = $"这张牌只能在行动阶段打出（当前阶段：{PhaseName(CurrentPhase)}）";
                    stage = PlayDenyStage.Gate;
                    return false;
                }
            }
        }

        // ④.1 卡级阶段排除（JC008 等）
        if (PhaseGateRule.IsCardPlayExcluded(tmpl, this))
        {
            reason = $"「{tmpl.CardName}」不能在「{PhaseGateRule.DescribeCardExclusion(tmpl, this)}」打出";
            stage = PlayDenyStage.Gate;
            return false;
        }

        // ④.2 无正常打出费用（只能特殊进场）
        if (tmpl.Cost < 0)
        {
            reason = $"「{tmpl.CardName}」没有正常打出费用（只能由特殊方式进场）";
            stage = PlayDenyStage.Gate;
            return false;
        }

        if (tmpl.IsTaskArea && tmpl.TaskRequiredPower <= 0)
        {
            reason = $"「{tmpl.CardName}」尚未录入任务地区的赢取势力";
            stage = PlayDenyStage.Gate;
            return false;
        }

        // ④.3 【隐匿】不能从手牌付费正面打出到争夺区
        if ((tmpl.CategoryFlag & CardCategory.Character) != 0 && HasCardKeyword(instance, tmpl, "隐匿"))
        {
            reason = $"「{tmpl.CardName}」具有【隐匿】，不能从手牌付费正面打出（只能秘密派遣或以其它方式进场）";
            stage = PlayDenyStage.Gate;
            return false;
        }

        // ⑤ 忠诚（第三优先：用户口径"再次忠诚不满足"）
        if (fullAuthority && !CanPayNormalPlayLoyalty(playerId, tmpl, facts))
        {
            if (facts == null) reason = DescribeLoyaltyShortfall(playerId, tmpl);
            stage = PlayDenyStage.Loyalty;
            return false;
        }

        return true;
    }

    internal bool CanPayNormalPlayLoyalty(int playerId, PlayerCardData template, ProjectedPlayFacts facts = null)
    {
        if (facts == null)
            return SorceryFreeCastRule.IsFreeCast(playerId, template, _cardManager) ||
                _playerManager?.CanPayLoyalty(playerId, template) != false;
        if (SorceryFreeCastRule.IsBeneficiary(template) &&
            (facts.FreeCastSource ??= SorceryFreeCastRule.HasJiangLianSealed(playerId, _cardManager))) return true;
        return _playerManager?.CanPayLoyaltyCore(playerId, template, "打出", facts.Loyalty) != false;
    }

    /// <param name="targetPlayerId">
    /// 【2026-11-10·E3】"以**玩家**为目标"的事务卡在打出时锁定的目标玩家号（`-1`＝未指定）。
    /// 玩家不是场上节点、拖拽/点选表达不了 ⇒ 旧实现恒 -1，随后在 5.y2 里**按确定性顺序自动取首个**，
    /// 玩家根本没有选择机会（用户实测 XQ002「轮回秘仪」：不弹选玩家窗）。现在由
    /// `PlayWithPlayerTargetAsync` 先经网关问玩家，选定后从这里传进来；未传（无 UI / 单候选）才走兜底。
    /// </param>
    public bool PlayCard(int playerId, string cardUid, string targetUid = null, string targetCardUid = null,
        System.Collections.Generic.IList<TargetChoice> multiChoices = null, int modeIndex = -1,
        string extraSacrificeUid = null, System.Collections.Generic.IList<string> extraRevealUids = null,
        bool freePlay = false, bool asIfQuick = false, bool playFaceDown = false, int targetPlayerId = -1,
        System.Collections.Generic.Dictionary<string, int> extraCounterAllocation = null,
        System.Collections.Generic.IList<StackModePick> modePicks = null, LockedCardRef handPlacementChoice = null,
        CoreAbilityTargetDeclaration coreTargets = null)
    {
        // 【2026-11-22】入站门禁统一由 `CheckPlayCardGate` 判定（顺序：行动权 → 门禁 → 忠诚）。
        // 与"接管流程之前的前置检查"（`PlayerActionService.CheckPlayGate`）共用同一份判据，不写第二份。
        if (!CheckPlayCardGate(playerId, cardUid, out string gateReason, out PlayDenyStage gateStage,
                freePlay, asIfQuick))
            return PlayDeny(gateStage, gateReason);

        // 3. 查找卡牌实例（门禁已保证存在，仍保留 null 兜底：gate 与这里之间可能被快照重建换掉引用）
        var instance = _cardManager?.GetInstance(cardUid);
        if (instance == null)
            return PlayDeny(PlayDenyStage.Gate, "找不到这张牌（可能已经不在手牌）");

        var tmpl = instance.PlayerTemplate;

        // 档位判定用的类别位（`isSorceryCard` 供后面 5.x 模式选择 / 5.y 多目标复用）
        var sealPlayPermission = instance.CurrentZone == CardZone.SealedZone
            ? EE.FindPlaySourcePermission(instance, playerId) : default;
        bool returnedSeal = freePlay && asIfQuick && IsSealPlay(playerId, cardUid);
        if (returnedSeal && (instance.CurrentZone != CardZone.Hand || instance.VersionId != _activeSealPlay.LockedVersionId
            || _playerManager?.CanPayLoyalty(playerId, tmpl) != true))
            return PlayDeny(PlayDenyStage.Gate, "守秘人回手牌版本或忠诚已变化");
        bool bonusDeclared = returnedSeal && _activeSealPlay.DeclareBonus;
        int sourceTargetActor = sealPlayPermission.Effect != null || returnedSeal ? playerId : -1;
        bool isSorceryCard = (tmpl.CategoryFlag & CardCategory.Sorcery) != 0;
        bool playFromCoreArea = IsCorePlaySource(instance, playerId);
        if (playFromCoreArea && (string.IsNullOrEmpty(targetUid) || (_areaManager?.GetSlotIndex(targetUid) ?? 0) <= 0))
            return PlayDeny(PlayDenyStage.Target, "从核心区打出角色需要指定有效的争夺地区");
        if (playFromCoreArea && playFaceDown)
            return PlayDeny(PlayDenyStage.Gate, "不能把核心角色作为秘密计划打出");
        if (playFaceDown && !SecretPlanRule.CanPlayFaceDown(_zoneManager, instance))
            return PlayDeny(PlayDenyStage.Gate, "此牌当前不能作为秘密计划打出");
        // 【K28·JC119】`asIfQuick`＝效果授予的"视作快速"打出（跳过行动阶段门禁）；`freePlay`＝费用置 0 但仍校验忠诚。
        if (asIfQuick)
            GD.Print($"[TurnManager] ⚡ 视作【快速】打出：{tmpl.CardName}（由效果授予，跳过行动阶段门禁）");

        // 【C2·2026-11-27 用户口径】"打出时只要**能付费/能选目标**，效果就能进堆叠；后续失效由目标系统兜底"。
        //
        // 缺陷（第二次复现）：入堆叠前会再跑一次 `IsLegalPlayTarget`，且豁免只**枚举了两条代价通道**
        // （`extraSacrifice`／`extraRevealCards`）。其它通道（`SacrificeCost`、`ActivationCondition="牺牲本卡"`、
        // 规则性牺牲如领袖/道途、以及"牺牲宿主带走附属"这种**间接受累**）都不在枚举里 ⇒
        // 目标在支付代价期间离场就被判"目标不合法"，整张牌打不出（用户报的 JC036：牺牲宿主 A，
        // 结附其上的目标 B 一并离场）。
        //
        // 修法：判据从"枚举哪条通道杀了它"改成"**支付任何代价之前**它是否合法"——
        // 这是规则的真正口径（目标在**选择时**合法即成立），也不必随新代价通道增加而漏改。
        // 代价之后目标失效 ⇒ 结算端 `IsTargetLost` 判丢失 ⇒ 本条不结算（事务卡照常送墓＝"无任何效果"），
        // 与 `XQ021`"目标和牺牲的是同一张"那条旧特判完全同源，故一并收口到这里。
        if (isSorceryCard && tmpl.CastTargetsAreaOnlyForMass() &&
            (!string.IsNullOrEmpty(targetCardUid) || string.IsNullOrEmpty(targetUid)
                || (_areaManager?.GetSlotIndex(targetUid) ?? 0) <= 0))
            return PlayDeny(PlayDenyStage.Target, $"「{tmpl.CardName}」只接受一个有效的目标地区");
        bool targetLegalBeforeCost = string.IsNullOrEmpty(targetCardUid)
            || (_cardManager != null && _cardManager.IsLegalPlayTarget(instance,
                _cardManager.GetInstance(targetCardUid), sourceTargetActor));

        // 【2026-11-27 用户口径·JC036】"选目标的时候就要生成目标的**版本号快照**"。
        // 上面这一行是"取目标"的最后一个可用点（此后立刻进入代价支付），所以版本号也在这里钉下来：
        // 代价可以**合法地**改变目标（牺牲宿主 ⇒ 结附其上的附属一并离场，D49），而**入堆叠在代价之后**
        // ⇒ 若等到 `StackManager.Push` 才登记，记下的是"已经变过"的版本，结算比对必然相等，
        // 丢失目标永远判不出来（用户实测：JC036 目标附属随宿主进墓地，效果照常生效）。
        int targetVersionAtSelection = string.IsNullOrEmpty(targetCardUid)
            ? -1
            : (_cardManager?.GetInstance(targetCardUid)?.VersionId ?? -1);

        // 3.1 目标形态复检（依赖 targetUid／targetCardUid，只能放在门禁之后：玩家已经选定目标才可判）
        if (!isSorceryCard && (tmpl.CategoryFlag & CardCategory.Attachment) != 0
            && tmpl.TargetRules?.Any(rule => rule != null) == true)
        {
            var attachmentTargets = tmpl.GetAllowedTargets();
            if (string.IsNullOrEmpty(targetCardUid) && !string.IsNullOrEmpty(targetUid)
                && !attachmentTargets.Contains(TargetKind.Area))
                return PlayDeny(PlayDenyStage.Target, $"「{tmpl.CardName}」不能结附于地区");
            if (attachmentTargets.Count == 1 && attachmentTargets.Contains(TargetKind.Area)
                && (!string.IsNullOrEmpty(targetCardUid) || string.IsNullOrEmpty(targetUid)
                    || (_areaManager?.GetSlotIndex(targetUid) ?? 0) <= 0))
                return PlayDeny(PlayDenyStage.Target, $"「{tmpl.CardName}」需要指定有效的结附地区");
        }

        if (tmpl?.EffectDataList?.Any(e => e?.Timing == EffectTiming.OnSorceryCast && e.Target?.SpecAlt?.Kind == TargetKind.Area) == true)
        {
            bool hasArea = !string.IsNullOrEmpty(targetUid);
            bool hasCard = !string.IsNullOrEmpty(targetCardUid);
            if (hasArea == hasCard)
                return PlayDeny(PlayDenyStage.Target,
                    $"「{tmpl.CardName}」必须以『卡或地区』中的恰好一种为目标（当前卡目标={(hasCard ? "有" : "无")}、地区目标={(hasArea ? "有" : "无")}）");
            if (hasArea && (_areaManager?.GetSlotIndex(targetUid) ?? 0) <= 0)
                return PlayDeny(PlayDenyStage.Target, $"目标地区不存在或已离场（{targetUid}）");
            if (hasCard && !_cardManager.IsLegalPlayTarget(instance, _cardManager.GetInstance(targetCardUid), sourceTargetActor))
                return PlayDeny(PlayDenyStage.Target,
                    $"目标卡不合法：{_cardManager.GetInstance(targetCardUid)?.PlayerTemplate?.CardName ?? targetCardUid}");
        }

        // 【WM052/072·2026-12-08 用户反馈】`NeedsAreaTarget` 的事务＝"打出时让玩家选一个目标地区"，
        // 地区是**必选**，且必须在扣费/移牌/入栈**之前**拒绝（否则空地区一路走到结算动作才静默退出：
        // 牌已进堆叠、费用已付、`PlaceHandCardToArea` 取不到地区 → 整条效果白丢）。
        // 判据与客户端同一份声明（`PlayerCardData.GetRequiresTarget` / `GetAllowedTargets` 也读它）。
        // 多目标槽位的地区在下方 `MultiTargetSlots.Validate` 里按槽校验，这里跳过以免误判。
        if (tmpl?.EffectDataList?.Any(e => e?.Timing == EffectTiming.OnSorceryCast
                && e.NeedsAreaTarget && !MultiTargetSlots.IsMultiTarget(e)) == true)
        {
            if (string.IsNullOrEmpty(targetUid) || (_areaManager?.GetSlotIndex(targetUid) ?? 0) <= 0)
                return PlayDeny(PlayDenyStage.Target,
                    $"「{tmpl.CardName}」需要指定一个有效的目标地区（当前{(string.IsNullOrEmpty(targetUid) ? "未指定" : targetUid)}）");
        }

        // 显式结构化场上目标在任何支付之前复检；旧未声明卡仍沿用原路径。
        if (tmpl?.EffectDataList?.Any(e => e?.Timing == EffectTiming.OnSorceryCast
                && e.Target?.StructuredFilter == true) == true
            && (string.IsNullOrEmpty(targetCardUid)
                || !_cardManager.IsLegalPlayTarget(instance, _cardManager.GetInstance(targetCardUid), sourceTargetActor)))
            return PlayDeny(PlayDenyStage.Target,
                string.IsNullOrEmpty(targetCardUid)
                    ? $"「{tmpl.CardName}」需要指定一个合法目标"
                    : $"目标卡不合法：{_cardManager.GetInstance(targetCardUid)?.PlayerTemplate?.CardName ?? targetCardUid}");

        if (instance.CurrentZone == CardZone.SealedZone && (tmpl.CategoryFlag & CardCategory.Character) != 0
            && (_areaManager?.GetSlotIndex(targetUid) ?? 0) <= 0)
            return PlayDeny(PlayDenyStage.Target, $"「{tmpl.CardName}」需要指定有效的进场地区");

        // 3.5)【K27·来源门禁】已前移到 `CheckPlayCardGate`（服务端权威，含墓地行动与效果授予的来源许可）。
        if (instance.CurrentZone != CardZone.Hand)
            GD.Print($"[TurnManager] {tmpl?.CardName} 从 {instance.CurrentZone} 正面打出（正常校验费用、忠诚与时机）");


        // 3.6 ~ 4.1（类别封锁 / 不能正面打出 / 不能被响应 / A-B-C 档时机 / 阶段排除 /
        //         无正常费用 / 隐匿）**全部前移到 `CheckPlayCardGate`**：
        // 这些条件都与目标无关，必须能和"接管流程之前"的前置检查共用同一份判据，
        // 否则前置检查放行、PlayCard 再拒，就是用户报的"选完分支/付完费才说不能打"。

        // 4.2【P3·K21·JC064 戒严】"**所有非【国家机构】的角色牌不可正面打出在本地区**"：
        // 只限制"**正面付费打出到该地区**"这一种进场方式（FAQ：秘密派遣与"其他方式放置进场"不受限——
        // 这两条路径不经本方法）。落点地区＝本次打出的目标地区（`targetUid`）。
        if ((tmpl.CategoryFlag & CardCategory.Character) != 0 && !string.IsNullOrEmpty(targetUid)
            && EE?.IsEntryBlockedByOrgRule(instance, targetUid) == true)
            return PlayDeny(PlayDenyStage.Gate,
                $"「{tmpl.CardName}」不能正面打出在该地区（该地区处于『戒严』，只允许指定组织的角色进场）");

        // 4.3【LC 批B4】「目标**黄昏**地区」：打出时锁定的目标地区必须真具有卡上声明的子类别。
        // 判据与免费打出的候选枚举共用 `EffectEngine.IsLegalPlayAreaTarget`（唯一真相源）。
        // 未声明子类别的卡 ⇒ 恒 true ⇒ 老路径逐字不变。
        if (!string.IsNullOrEmpty(targetUid) && EE?.IsLegalPlayAreaTarget(targetUid, tmpl) == false)
            return PlayDeny(PlayDenyStage.Target,
                $"目标地区不满足「{tmpl.CardName}」要求的地区类别（{_areaManager?.GetAreaInstance(targetUid)?.AreaTemplate?.CardName ?? targetUid}）");

        var placementCandidates = AnnouncedHandPlacementCandidates(playerId, instance, out var handPlacement);
        if (handPlacement != null)
        {
            var candidates = placementCandidates;
            if (candidates.Count == 0)
                return PlayDeny(PlayDenyStage.Target, $"「{tmpl.CardName}」需要选择一张符合条件的手牌");
            if (handPlacementChoice == null && HasGateway)
            {
                _ = SelectAnnouncedHandPlacementAsync(playerId, instance, handPlacement.EffectId, candidates,
                    selected => PlayCard(playerId, cardUid, targetUid, targetCardUid, multiChoices, modeIndex,
                        extraSacrificeUid, extraRevealUids, freePlay, asIfQuick, playFaceDown, targetPlayerId,
                        extraCounterAllocation, modePicks, selected));
                return true;
            }
            handPlacementChoice ??= LockedCardRef.Lock(candidates[0], LockPurpose.Target, "宣告时选择手牌");
            if (!IsCurrentHandPlacementChoice(playerId, handPlacementChoice) || !candidates.Any(c => c.UID == handPlacementChoice.Uid))
                return PlayDeny(PlayDenyStage.Target, $"「{tmpl.CardName}」选中的手牌已失效");
        }
        else handPlacementChoice = null;

        Action afterPlaySection = null;
        // 【2026-09·原子操作期间的玩家选择】"**打出卡牌**"整段都是原子操作（核心需求 7.1/7.3）：
        // 从原子序的**第一步（确认忠诚）**起持锁，覆盖 选目标/额外费用/付费/入堆叠，
        // 确保打出过程中（含任何"要玩家选择"的前置窗）都不给响应权、也不会有新的行动/触发效果入堆叠。
        // 注意：**入站门禁**（游戏结束/原子锁拒绝/优先权/来源区/时机/阶段/费用可打出/隐匿/戒严）
        // 必须留在 EnterAtomic **之前**——否则会被自己的锁拒绝（自锁）。
        // 用 try/finally 收口，保证本段内所有早退分支都释放锁。
        BeginAtomicSection();
        try
        {

        // 【LC015 莲月合一·持续】「若**江莲**封印在其上，你所打出的**法术牌和阴牌**不需要支付费用，
        // 也不需符合**忠诚需求**」——两项**同时**免除（与 LC002④「免付费但仍需忠诚」正好相反）。
        // 实现复用 `freePlay` 通道（费用置 0）＋一个只作用于本判定的 `skipLoyalty` 位；
        // 判据单一真相源＝`SorceryFreeCastRule`（静态纯函数，客户端投影/服务端同解）。
        // 无卡声明该授权 ⇒ 恒 false ⇒ 老路径逐字不变。
        bool freeByLianYue = tmpl != null
            && Script.Manager.SorceryFreeCastRule.IsFreeCast(playerId, tmpl, _cardManager);
        if (freeByLianYue)
        {
            freePlay = true;
            GD.Print($"[TurnManager] 🆓 莲月合一：{tmpl.CardName} 免付费且免忠诚（其上封印有『江莲』）");
        }

        // 5. 忠诚校验（6.1）：已前移到 `CheckPlayCardGate`（第三优先，并带"缺多少"的可读说明），
        // 此处只保留"莲月合一"的免付费通道（它同时改 `freePlay`，必须在本段生效）。

        // 5.x【K16·模式分支】声明了 `Modes` 的卡（卡文"选择一项"）：**必须在付费之前选定模式**，
        // 且所选模式的序号必须合法（用户 2026-09 口径：模式在打出时选定，入堆叠后不可更改）。
        EffectMode chosenMode = null;
        TargetSpec selectedModeSpec = null;
        {
            // 【2026-10 修复·JC110①"依然无法付费正面打出"】——**模式查找必须限定到"打出时机"**：
            // `FindModeEffect(tmpl, null)` 的语义是"任意时机的第一个带 Modes 的效果"，于是**角色/附属卡上
            // 的"激活类"模式效果会被误当成"打出的选择一项"** ⇒ 普通打出时直接以
            // "需要先选择一项模式（modeIndex=-1 非法）"被拒，玩家表现为"卡打不出去"。
            //
            // 【FIX01·2026-11-14】上一版把角色/附属的候选时机写成 `CharacterActivated` /
            // `AttachmentActivated`，那是**反向错**：这两个时机在本项目里就是**激活能力的模式**
            // （发动时才选，由 `EnsureTriggerModeThenPush` / 激活链路负责），永远不会在"打出时"选。
            // 实证：XQ022 州议员贝伦·希恩斯（角色，`CharacterActivated` + 两个 Modes：横置／重置自身）
            // 从手牌正常打出时被这条拦下 → 日志 `❌ 州议员贝伦·希恩斯 需要先选择一项模式
            // （modeIndex=-1 非法），拒绝打出`，与用户反馈「XQ022 无法正常打出角色牌」完全吻合。
            //
            // 打出路径**能**选模式的只有两类，且客户端（`ArenaOl`）也只对这两类下发模式窗：
            //   ① 事务卡：`OnSorceryCast` 的 `Modes`；
            //   ② `PlayChoice` 卡（JC082，选项＝结附目标类别，由 `PlayChoiceEffect` 合成）。
            // 角色/附属卡一律**不查**模式（激活能力的模式不参与打出），故这里只对事务卡给时机。
            var modeEffect = (isSorceryCard
                                 ? MultiTargetSlots.FindModeEffect(tmpl, EffectTiming.OnSorceryCast)
                                 : null)
                             ?? PlayChoiceEffect(tmpl);   // 【JC082】选择一项的打出（选项＝结附目标类别）
            // 【NP02-E·2026-11-21】多模式条目（`modePicks` 非空）**不查** `modeIndex`：
            // 它的两项落点各在 `StackEntry.ModePicks` 里（可重复 ⇒ 单下标表达不了）。
            bool hasModePicks = modePicks != null && modePicks.Count > 0;
            if (modeEffect?.ModePickSharedArea == true && !CheckSharedAreaModePicks(modeEffect, instance, playerId, modePicks))
                return PlayDeny(PlayDenyStage.Target, $"「{tmpl.CardName}」的共用地区或模式目标无效");
            if (modeEffect is { ModePickSharedArea: false, HasMultiModePick: true })
            {
                if (!TryLockModePicks(modeEffect, instance, playerId, modePicks, out var lockedPicks))
                    return PlayDeny(PlayDenyStage.Target, $"「{tmpl.CardName}」所选模式或其目标已失效");
                modePicks = lockedPicks;
            }
            if (modeEffect != null && !hasModePicks)
            {
                chosenMode = modeEffect.ModeAt(modeIndex);
                // 【JC082】`PlayChoice` 卡的"一项"＝**结附目标类别**：若本次直接给了目标卡而未给模式序号
                // （如拖到目标卡上打出的快捷路径），按目标类别**反推**所选项 —— 语义与"选择一项"一致，
                // 不静默代选（推不出来仍然拒绝）。
                if (chosenMode == null && tmpl.PlayChoice && !string.IsNullOrEmpty(targetCardUid))
                {
                    var kindNow = CardManager.MapInstanceToTargetKind(_cardManager?.GetInstance(targetCardUid));
                    for (int i = 0; i < modeEffect.Modes.Count; i++)
                    {
                        if (modeEffect.ModeAt(i)?.Target?.Kind == kindNow) { modeIndex = i; chosenMode = modeEffect.ModeAt(i); break; }
                    }
                    if (chosenMode != null)
                        GD.Print($"[TurnManager] 【JC082 选择一项】按结附目标类别（{kindNow}）反推所选项 {modeIndex + 1}：{chosenMode.Label}");
                }
                if (chosenMode == null)
                    return PlayDeny(PlayDenyStage.Gate,
                        $"「{tmpl.CardName}」需要先选择一项（模式），当前没有选定（modeIndex={Script.IO.WebSafeText.Int(modeIndex)}）");
                if (isSorceryCard) selectedModeSpec = modeEffect.TargetFor(modeIndex);
                GD.Print($"[TurnManager] 【K16 模式分支】{tmpl.CardName} 选定模式 {modeIndex + 1}/{modeEffect.Modes.Count}：{chosenMode.Label}");
            }
        }

        // 5.y【K15·多目标】声明了多目标槽位的卡：先校验逐槽选择是否合法，再进入付费。
        // 口径（用户 2026-09）：至多 2 个目标（本方角色 / 敌方角色，各自可留空），**至少选 1 个**；
        // 目标地区由玩家选，**已经在该目的地的角色不出现在候选里**（禁止原地移动）。
        // 校验失败 → 整次打出失败（不扣费、不进堆叠），把"非法组合"挡在付费之前。
        EffectData multiEffect = null;
        System.Collections.Generic.List<string> multiCardUids = null;
        if (isSorceryCard)
        {
            multiEffect = MultiTargetSlots.FindMultiTargetEffect(tmpl, EffectTiming.OnSorceryCast);
            if (multiEffect != null)
            {
                if (multiChoices == null)
                    return PlayDeny(PlayDenyStage.Target, $"「{tmpl.CardName}」需要先选定目标的组合，当前没有选定");
                string reason = MultiTargetSlots.Validate(multiEffect, multiChoices, playerId,
                    _zoneManager, _cardManager, _playerManager, instance, _areaManager);
                if (reason != null)
                    return PlayDeny(PlayDenyStage.Target, $"「{tmpl.CardName}」目标组合不合法：{reason}");
                multiCardUids = MultiTargetSlots.ChosenCardUids(multiEffect, multiChoices);
                targetUid = MultiTargetSlots.ChosenAreaUid(multiEffect, multiChoices);
                targetCardUid = (multiCardUids.Count > 0) ? multiCardUids[0] : null;
                GD.Print($"[TurnManager] 【K15 多目标】{tmpl.CardName}：{MultiTargetSlots.Describe(multiEffect, multiChoices, _cardManager)}");
            }
        }

        bool usesModeCardTarget = selectedModeSpec != null && selectedModeSpec.NeedsSelection
            && selectedModeSpec.Kind != TargetKind.Area && selectedModeSpec.Kind != TargetKind.None
            && !PlayerTargetPool.IsPlayerSpec(selectedModeSpec);
        if (selectedModeSpec?.Kind == TargetKind.Area && selectedModeSpec.NeedsSelection
            && !(string.IsNullOrEmpty(targetUid) ? selectedModeSpec.Optional : GetTargetUidsForSpec(selectedModeSpec, instance).Contains(targetUid)))
            return PlayDeny(PlayDenyStage.Target, $"「{tmpl.CardName}」所选模式需要合法的地区目标");
        if (usesModeCardTarget)
        {
            bool hasCardTarget = !string.IsNullOrEmpty(targetCardUid);
            targetLegalBeforeCost = hasCardTarget
                ? GetTargetUidsForSpec(selectedModeSpec, instance).Contains(targetCardUid)
                : selectedModeSpec.Optional;
            if (!targetLegalBeforeCost)
                return PlayDeny(PlayDenyStage.Target, $"「{tmpl.CardName}」所选模式需要合法的卡牌目标");
        }

        if (multiEffect == null && !targetLegalBeforeCost)
        {
            var invalidTarget = _cardManager?.GetInstance(targetCardUid);
            return PlayDeny(PlayDenyStage.Target,
                $"目标不合法：{invalidTarget?.PlayerTemplate?.CardName ?? targetCardUid} 不能作为「{tmpl.CardName}」的目标");
        }

        // 5.y2【2026-11-01 修复·JC128】"选择目标**玩家**"类打出效果：打出时**锁定**目标玩家。
        // 玩家不是场上节点、`PlayCard` 没有玩家目标参数 ⇒ 原先 `entry.TargetPlayerId` 恒 -1，效果结算时判
        // "无合法目标"整条失效（用户实测）。口径与"触发取目标"完全一致（`PlayerTargetPool` 同一份候选池）：
        //  · 2 人局合法目标玩家唯一（敌方）⇒ 直接锁定；
        //  · 多人局（未来）按确定性顺序取首个并显式记录（与 `EffectEngine` 持续能力同款，绝不静默乱选）；
        //  · **候选为空 ⇒ 整张不能打出**（fail-closed，且发生在付费之前，不会白扣费）。
        // 🔴【2026-11-10·E3】`targetPlayerId` 形参＝**玩家自己选的**（`PlayWithPlayerTargetAsync` 问出来的）。
        //   传入时按同一份候选池权威复检（必须是候选之一）；只有没传（无 UI / 单候选 / 内部调用）才走
        //   "确定性取首个"的兜底 —— 否则 XQ002 这类"目标玩家"卡永远不给玩家选择机会。
        string playPlayerTargetEffectId = null;
        int playerTargetId = -1;
        foreach (var eff in tmpl?.EffectDataList ?? new Godot.Collections.Array<Script.Data.Effects.EffectData>())
        {
            if (eff == null || eff.Timing != EffectTiming.OnSorceryCast) continue;
            if (MultiTargetSlots.IsMultiTarget(eff)) continue;
            var playerSpec = eff.TargetFor(modeIndex);
            if (!Script.Manager.PlayerTargetPool.IsPlayerSpec(playerSpec)) continue;
            var pool = Script.Manager.PlayerTargetPool.Collect(playerSpec, playerId, _playerManager);
            if (pool.Count == 0)
                return PlayDeny(PlayDenyStage.Target, $"「{tmpl.CardName}」以玩家为目标，但目前没有合法目标玩家");
            if (targetPlayerId > 0)
            {
                if (!pool.Contains(targetPlayerId))
                    return PlayDeny(PlayDenyStage.Target,
                        $"指定的目标玩家 P{targetPlayerId} 不是合法候选（可选：{string.Join("、", pool.Select(p => "P" + p))}）");
                playerTargetId = targetPlayerId;
                playPlayerTargetEffectId = eff.EffectId;
                GD.Print($"[TurnManager] 【K24】{tmpl.CardName}：采用玩家选定的目标玩家 P{playerTargetId}");
                break;
            }
            playerTargetId = pool[0];
            playPlayerTargetEffectId = eff.EffectId;
            if (pool.Count > 1)
                GD.Print($"[TurnManager] ⚠ {tmpl.CardName}：合法目标玩家 {pool.Count} 个，按确定性顺序取 P{playerTargetId}");
            break;
        }

        if (coreTargets == null && NeedsBq045CoreTargets(playerId, chosenMode?.Actions))
        {
            if (HasGateway)
            {
                _ = SelectDeclaredCoreTargetsThenActAsync(playerId, instance, chosenMode.Actions,
                    selection => PlayCard(playerId, cardUid, targetUid, targetCardUid, multiChoices, modeIndex,
                        extraSacrificeUid, extraRevealUids, freePlay, asIfQuick, playFaceDown, targetPlayerId,
                        extraCounterAllocation, modePicks, handPlacementChoice, selection));
                return true;
            }
            coreTargets = CollectCoreTargetsAtDeclarationAsync(playerId, instance, chosenMode.Actions).GetAwaiter().GetResult();
        }

        // 5.z【K10·额外费用】"**这张牌打出费用的一部分**"（用户 2026-09 口径 A21–A24）：
        //   · 时机：**付费阶段**支付、**卡入堆叠之前**付清；**不在堆叠里结算、不可被响应**（类比万智牌的额外费用）；
        //   · 三种形态：① `SacrificeCharacter`（JC049：**必须支付**，**无合法牺牲对象则整张不能打出**，
        //     牺牲者由**打出者自己选择**）；② `PayTargetCost`（JC135：X＝**先选定的目标**的印刷费用，
        //     0 费目标 → **不支付**；合法目标费用均大于可用费用 → 不能打出）；
        //     ③ `RevealHandCards`（JC081：**可选**、一次性减免，不展示＝全额支付）。
        //   · 选择输入：单机由 Arena 预选后随参数传入（`extraSacrificeUid`/`extraRevealUids`）；
        //     未指定时牺牲走**确定性兜底**（第一个合法候选，与既有"牺牲代价"同款纪律）、展示视为"不展示"。
        CardInstance extraSacrifice = null;
        var extraRevealCards = new System.Collections.Generic.List<CardInstance>();
        int extraMana = 0;         // JC135：额外支付的无色费用（＝目标印刷费用）
        int extraDiscount = 0;     // JC081：因展示而减掉的费用（一次性，只作用于本张）
        // 【K10·统一实现】额外费用解析抽成 TryResolveExtraCost：**打出**（PlayCard）与**暗藏者现身**
        // （RevealCovert）共用同一份校验/兜底/减免口径（用户口径：现身无特殊说明时同样需校验额外费用）。
        if (!returnedSeal && !TryResolveExtraCost(tmpl, instance, playerId, targetCardUid, extraSacrificeUid, extraRevealUids,
                out extraSacrifice, out extraRevealCards, out extraMana, out extraDiscount, out string extraFail))
            return PlayDeny(PlayDenyStage.Cost, $"「{tmpl.CardName}」的额外费用无法满足：{extraFail}");


    // 6. 费用支付（6.2）：横置资产区卡牌产生无色费用
        // 【2026-09】原子锁已在"确认忠诚"之前置位（见上方 try 段），此处不再重复 EnterAtomic；
        // 原有的"从实际开始改变游戏状态起加锁"口径已被用户口径取代：**打出卡的原子操作包含
        // 确认忠诚 / 选目标 / 额外费用 / 付费 全部前置步骤**。
        // P2：先减玩家级时效费用修正（如 JC012 的"下一张帷幕守望牌费用-1"）
        // 【P1】改传实例：使"子类别:/域:/有域图标"类过滤串（如 JC042/JC112）能正确命中。
        EE.CurrentTurn = TurnCount;
        // 【K10】额外费用并入本次费用：总费用 ＝（基础费用 − 时效减免 − 展示减免）+ 额外支付的 X
        // 【K28·JC119】免费打出：费用与额外费用一律为 0（**忠诚已在上方校验、照常生效**）
        var costTarget = string.IsNullOrEmpty(targetCardUid) ? null : _cardManager?.GetInstance(targetCardUid);
        int cost = QuotePlayCost(playerId, instance, costTarget, freePlay, extraDiscount, out int costModApplied);
        int totalCost = freePlay ? 0 : cost + extraMana;
        if (freePlay) GD.Print($"[TurnManager] 🆓 免费打出：{tmpl.CardName}（不需支付费用，忠诚已校验）");

        var counterDiscountData = returnedSeal || tmpl?.ExtraCost?.CounterDiscount == null ? null
            : new EffectData { CounterCost = tmpl.ExtraCost.CounterDiscount };
        if (tmpl?.ExtraCost?.CounterDiscountOptional == true && (extraCounterAllocation?.Count ?? 0) == 0)
            counterDiscountData = null;
        if (counterDiscountData != null)
        {
            if (extraCounterAllocation?.Any(x => x.Value < 0) == true)
            {
                ExitAtomicWhenIdle();
                return PlayDeny(PlayDenyStage.Cost, "标志费用的分配数量不能为负");
            }
            if (!EE.PayCounterCostAllocation(instance, counterDiscountData, extraCounterAllocation, out int counterDiscount, commit: false))
            {
                ExitAtomicWhenIdle();
                return PlayDeny(PlayDenyStage.Cost, $"「{tmpl.CardName}」的标志分配不合法或标志不足");
            }
            if (!tmpl.ExtraCost.CounterCostIsPaymentOnly)
                cost = System.Math.Max(0, cost - counterDiscount);
            totalCost = freePlay ? 0 : cost + extraMana;
        }

        int coreRestRenown = 0;
        if (playFromCoreArea && !freePlay && !asIfQuick)
        {
            if (!TryQuoteCoreRest(playerId, totalCost, out var coreQuote))
                return PlayDeny(PlayDenyStage.Cost, $"费用或名誉点不足，无法支付核心角色的常规费用和 {coreQuote.RestTotal} 点休整费用");

            if (_resumingCoreRestPlay is CoreRestApproval approved)
            {
                if (!ReferenceEquals(approved.Card, instance) || approved.Version != instance.VersionId || approved.Quote != coreQuote)
                    return PlayDeny(PlayDenyStage.Cost, "休整费用报价已变化，请重新打出核心角色");
                coreRestRenown = approved.Renown;
            }
            else if (coreQuote.MinRenown != coreQuote.MaxRenown)
            {
                if (!HasGateway) return PlayDeny(PlayDenyStage.Cost, "当前无法选择休整费用的支付分配");
                afterPlaySection = () => _ = ChooseCoreRestPaymentAsync(playerId, instance, coreQuote, costTarget,
                    () => PlayCard(playerId, cardUid, targetUid, targetCardUid, multiChoices, modeIndex, extraSacrificeUid,
                        extraRevealUids, freePlay, asIfQuick, playFaceDown, targetPlayerId, extraCounterAllocation, modePicks,
                        handPlacementChoice));
                return true;
            }
            else coreRestRenown = coreQuote.MinRenown;

            totalCost += coreQuote.RestTotal - coreRestRenown;
        }

        // 【K10】额外费用①（牺牲）：**牺牲＝死亡**（照常广播死亡时机），在**入堆叠之前**、原子锁内支付。
        // 先做"费用是否够"的预检：确保"费用不足"这类失败**不会白牺牲**（真正的支付在下方，早于牺牲发生）。
        if (totalCost > 0 && _playerManager.GetAvailableMana(playerId) < totalCost)
        {
            int avail = _playerManager.GetAvailableMana(playerId);
            ExitAtomicWhenIdle();   // 修复：解锁，避免原子锁卡死
            return PlayDeny(PlayDenyStage.Cost,
                $"费用不足，无法打出「{tmpl.CardName}」：需要 {totalCost} 点{(extraMana > 0 ? $"（含额外费用 {extraMana}）" : "")}，当前可用 {avail} 点");
        }
        // 【K10】额外费用②（展示手牌）：给**对手**公开展示（`UiNotificationBus.CardRevealed`），
        // 一次性减免已在 totalCost 里扣掉；展示不改变任何规则状态。
        foreach (var rev in extraRevealCards)
        {
            if (tmpl?.ExtraCost?.Kind == ExtraCostKind.SacrificeMany) continue;
            if (tmpl?.ExtraCost?.Kind == ExtraCostKind.PayOneCard) continue;
            // 【NP75】弃色牌＝代价不是展示：既不给对手看牌面、也不减费（用户 Q2 裁定）。
            // 真正弃掉在**付费之后**执行（见下方 `DiscardColored` 段），与"先付费、再牺牲"同一纪律。
            if (tmpl?.ExtraCost?.Kind == ExtraCostKind.DiscardColored) continue;
            if (tmpl?.ExtraCost?.Kind == ExtraCostKind.TapAnySubCategory
                || tmpl?.ExtraCost?.Kind == ExtraCostKind.TapOneSubCategory)
            {
                // 【LC008】被选中的僧侣**真的横置**（这是代价，不是展示）；展示只属于 JC081 那种形态。
                // 【CQ003】同一个横置动作，只是本形态不减费、且要在入栈后留一张支付凭据（见下方 `ExtraCostPaid`）。
                rev.SetTapped(true);
                GD.Print($"[TurnManager] 🔄 【K10 额外费用】玩家{playerId} 横置 {rev.PlayerTemplate?.CardName}" +
                         $"{(tmpl?.ExtraCost?.Kind == ExtraCostKind.TapOneSubCategory ? "（CQ003 前提，不减费）" : "（费用 -1）")}");
                continue;
            }
            GD.Print($"[TurnManager] 🔎 【K10 额外费用】玩家{playerId} 展示 {rev.PlayerTemplate?.CardName}");
            Script.Manager.UiNotificationBus.Instance?.NotifyCardRevealed(rev, playerId);
        }
        if (extraSacrifice != null)
        {
            GD.Print($"[TurnManager] ✝ 【K10 额外费用】{tmpl.CardName}：牺牲 {extraSacrifice.PlayerTemplate?.CardName}（打出者选择，不可被响应）");
        }

        // 【2026-10 修复·JC049「支付了额外费用却不进堆叠」】**先付费、再牺牲**：
        // 旧顺序是"先 `ResolveDeath` 牺牲 → 再 `SpendMana`"，一旦付费失败（可用费用在死亡触发里被改变、
        // 或横置资产被同时横置等）就会 `return false` ⇒ **额外费用已经付掉（角色已死）但卡没进堆叠**，
        // 界面上表现为"点了牺牲，效果没进堆叠"。费用校验/支付都属付费阶段，与牺牲的先后不影响规则，
        // 但把可失败的步骤提前即可保证"牺牲 ⇒ 一定入堆叠"。
        // 注：`TryResolveExtraCost` 已保证 `extraSacrifice` 是合法候选、`totalCost` 可支付（预检在死亡之前）。
        if (totalCost > 0)
        {
            if (!_playerManager.SpendMana(playerId, totalCost))
            {
                ExitAtomicWhenIdle();
                return PlayDeny(PlayDenyStage.Cost,
                    $"费用支付失败：「{tmpl.CardName}」需要 {totalCost} 点，当前可用 {_playerManager.GetAvailableMana(playerId)} 点");
            }
            GD.Print($"[TurnManager] 玩家{playerId} 支付 {totalCost} 费用（含额外费用 {extraMana}），剩余可用 {_playerManager.GetAvailableMana(playerId)}");
        }
        int paidCounterAmount = 0;
        if (counterDiscountData != null && !EE.PayCounterCostAllocation(instance, counterDiscountData, extraCounterAllocation, out paidCounterAmount))
        {
            ExitAtomicWhenIdle();
            return PlayDeny(PlayDenyStage.Cost, $"「{tmpl?.CardName}」的标志支付失败");
        }
        if (coreRestRenown > 0) EE.SpendRenown(playerId, coreRestRenown);
        if (tmpl.ExtraCost?.Kind == ExtraCostKind.PayOneCard && extraRevealCards.Count == 1)
            EE.PayValidatedPlayCardCost(instance, tmpl.ExtraCost.CardPayment, extraRevealCards[0]);

        // 【NP75·2026-11-21】费用付清后才真正弃掉"额外费用"那张手牌（手牌→墓地 + 广播 OnDiscard，
        // 走唯一弃牌出口 `DiscardCards`）。放在付费之后与牺牲同一位置：可失败的步骤（付费）在前，
        // 一旦付费失败就 return，此时牌还没被弃掉，不会出现"牌弃了却没打出"。
        if (tmpl?.ExtraCost?.Kind == ExtraCostKind.DiscardColored && extraRevealCards.Count > 0)
        {
            DiscardCards(playerId, extraRevealCards, extraRevealCards.Count, playerId, isCardCost: true);
            GD.Print($"[TurnManager] 🗑 【K10 额外费用】{tmpl.CardName}：已弃 {extraRevealCards.Count} 张手牌（不计展示、不减费）");
        }

        // 费用付清后才真正支付"牺牲"这一额外费用（牺牲＝死亡，照常广播死亡时机）。
        int? extraSacrificePrintedCost = extraSacrifice?.PlayerTemplate?.Cost;
        if (extraSacrifice != null)
        {
            _cardManager?.ResolveDeath(extraSacrifice, CardManager.DeathCause.Sacrifice);
        }

        if (tmpl?.ExtraCost?.Kind == ExtraCostKind.SacrificeMany)
            foreach (var victim in extraRevealCards)
                _cardManager?.ResolveDeath(victim, CardManager.DeathCause.Sacrifice);

        // 【2026-10 用户口径·JC103】一次性费用修正（"下一张"语义）的消费**与"是否真的扣了费"解耦**：
        // 减免可能把费用降到 0（如 1 费【梦境行者】被 −1）⇒ 原先消费写在 `totalCost > 0` 分支里就**不消费**：
        // 修正残留 ⇒ ① 下一张继续被减（多减一次）；② `CostModChanged` 不广播 ⇒ **手牌减费提示不刷新**
        // （用户实测："JC103 降低费用的效果在打出下一张卡后检查一下UI刷新逻辑"）。
        // 判据＝本张**确实用到了时效减免**（`costModApplied > 0`；免费打出 `freePlay` 时 costModApplied=0，不受影响）。
        EE.ConsumeCostModification(playerId, instance, tmpl.Organization, discountApplied: costModApplied > 0);

        // 资产横置状态已变化，通知 UI 刷新
        OnAssetsChanged?.Invoke();

        // 7. 入堆叠（费用/执行分离）：按卡类别构造结构化结算数据，等待响应窗口结算
        StackEntry playedEntry = null;
        if (_stackManager != null)
        {
            // 【JC119】成功打出即清除"刚由封印回手"标记（该标记只用于识别"本卡死亡时刚回手的那批封印牌"）
            instance.ReturnedFromSealHostUid = null;
            if (returnedSeal) _activeSealPlay = null;
            var entry = new StackEntry(playerId, instance)
            {
                HandPlacementChoice = handPlacementChoice?.Clone(),
                HistoryPaidMana = totalCost,
                HistoryCostText = extraSacrifice != null ? $"牺牲{HistoryPublicCardLabel(extraSacrifice)}"
                    : tmpl.ExtraCost?.Kind == ExtraCostKind.SacrificeMany && extraRevealCards.Count > 0
                        ? $"牺牲 {extraRevealCards.Count} 张牌" : null,
            };
            entry.NonResponsiveCoreEntry = EE?.IsNonResponsiveCoreEntry(playerId, instance) == true;
            // 【XQ 批H5】把"牌作额外费用"牺牲掉的那张带进条目（XQ050「牺牲一个资产 … X＝其印刷费用」）。
            // 结算前一刻才播种（见 `StackEntry.ExtraCostCardUid` 的说明），此处只记 UID。
            if (extraSacrifice != null)
            {
                entry.ExtraCostCardUid = extraSacrifice.UID;
                entry.ExtraCostPrintedCost = extraSacrificePrintedCost;
            }
            if (tmpl?.ExtraCost?.Kind == ExtraCostKind.SacrificeMany)
            { entry.EventAmount = extraRevealCards.Count; instance.ExtraSacrificedCount = extraRevealCards.Count; }
            if (tmpl?.ExtraCost?.CounterCostIsPaymentOnly == true)
                entry.EventAmount = paidCounterAmount;
            entry.TargetAreaId = targetUid ?? "";
            entry.TargetCardUid = targetCardUid ?? "";
            // 【2026-11-27】把"取目标时"的版本号带进条目（`StackManager.Push` 见已登记就不再覆盖）⇒
            // 代价期间目标变版（离场/翻面/被带走）在结算时由 `IsTargetLost` 判丢失 ⇒ 本条不结算
            //（事务卡照常送墓＝"没有任何效果"，用户口径）。
            if (targetVersionAtSelection >= 0) entry.TargetVersionId = targetVersionAtSelection;
            // 【2026-11-01 修复·JC128】"选择目标**玩家**"类打出效果（`Target.Kind = Player`，如 JC128 替罪羊
            // 「选择目标敌方玩家」）：玩家不是场上节点、`PlayCard` 也没有玩家目标参数 ⇒ 此前 `TargetPlayerId`
            // 恒为 -1，效果结算时判"无合法目标"而整条失效（用户实测："以玩家为目标的效果判定了无合法目标无法使用"）。
            // 口径：**服务端在打出时按同一份候选池锁定**（`PlayerTargetPool`：2 人局敌方唯一；多人局按确定性顺序
            // 取首个并显式记录，绝不静默乱选），写进条目随结算透传。
            if (!string.IsNullOrEmpty(playPlayerTargetEffectId))
            {
                entry.TargetPlayerId = playerTargetId;
                GD.Print($"[TurnManager] 🎯 打出玩家目标：{tmpl.CardName}（{playPlayerTargetEffectId}）→ 锁定玩家{playerTargetId}");
            }
            entry.Targets.Clear();
            // 【K16·模式分支】把"打出时选定的模式"写入条目：入堆叠后不可更改，结算只执行该模式
            if (chosenMode != null) entry.ModeIndex = modeIndex;
            if (chosenMode?.Actions?.Any(EffectEngine.CapturesCoreAbilityAtDeclaration) == true)
            {
                entry.CoreAbilitySourceAtDeclaration = coreTargets?.Core ?? _zoneManager?.GetCoreCharacter(playerId);
                entry.CoreAbilityAtDeclaration = EffectEngine.GetPrintedCoreAbility(entry.CoreAbilitySourceAtDeclaration);
            }
            // 【NP02-E·2026-11-21】"选择两项，你可以重复"：按项落点（下标＋按项目标）。
            // 不复用 `ModeIndex`（两项可相同、每项各有自己的目标组）；`TargetCardUid`/`TargetAreaId`
            // 保持为空 ⇒ D16 的"整条目标丢失就送墓地"不适用，丢失由**逐项**动作层跳过（见 ResolveMultiModePicks）。
            if (modePicks != null && modePicks.Count > 0)
            {
                entry.ModePicks = new System.Collections.Generic.List<StackModePick>(modePicks);
                entry.ModeIndex = -1;
                var pickedEffect = MultiTargetSlots.FindModeEffect(tmpl, EffectTiming.OnSorceryCast);
                if (pickedEffect?.ModePickSharedArea == true || pickedEffect?.ModePickMinimum > 0)
                {
                    foreach (var choice in modePicks.SelectMany(pick => pick.Choices).Where(choice => !choice.IsEmpty).Distinct())
                    {
                        entry.Targets.Add(choice.IsArea
                            ? new StackTargetRef { Kind = StackTargetRef.RefKind.Area, AreaSlotId = ParseAreaSlotId(choice.Uid), AreaUid = choice.Uid }
                            : new StackTargetRef { Kind = StackTargetRef.RefKind.Card, CardUid = choice.Uid });
                    }
                }
            }
            // 【秘密计划·2026-11-09】"秘密打出"同样在打出时锁定，结算落位时才真正翻为背面
            if (playFaceDown)
            {
                if (!SecretPlanRule.IsSecretPlan(tmpl))
                {
                    ExitAtomicWhenIdle();
                    return PlayDeny(PlayDenyStage.Gate, $"「{tmpl.CardName}」不是秘密计划卡，不接受『秘密打出』");
                }
                entry.PlayFaceDown = true;
            }
            // 【K15·多目标】把逐槽选择写进条目（**按卡槽对齐**，留空槽保留空串，逐目标版本号由 StackManager.Push 登记）
            if (multiEffect != null)
            {
                entry.TargetCardUids = MultiTargetSlots.SlotAlignedCardUids(multiEffect, multiChoices);
                // 【K24·玩家目标槽】与卡槽同款：按玩家槽对齐写入（留空槽 -1）。此前漏写，导致
                // 多目标效果里含玩家槽时，结算端 `Reconstruct(..., entry.TargetPlayerIds)` 拿到空列表
                // ⇒ 玩家槽被还原成 `TargetChoice.Empty` ⇒ 已选目标玩家在结算时静默丢失。
                entry.TargetPlayerIds = MultiTargetSlots.SlotAlignedPlayerIds(multiEffect, multiChoices);
                if (multiCardUids.Count > 0) entry.TargetCardUid = multiCardUids[0];
            }
            if (!string.IsNullOrEmpty(targetCardUid))
                GD.Print($"🎯 [取目标] 出牌 {instance.PlayerTemplate?.CardName}({cardUid}) 取目标卡 {targetCardUid}");
            else if (!string.IsNullOrEmpty(targetUid))
                GD.Print($"🎯 [取目标] 出牌 {instance.PlayerTemplate?.CardName}({cardUid}) 取目标地区 {targetUid}");

            // 双类别中，明确声明结附地区的 JZ072/073 按附属入栈。
            // JC121 未声明地区结附，仍先作为角色进场，再触发结附。
            bool isAttachment = (tmpl.CategoryFlag & CardCategory.Attachment) != 0
                                && ((tmpl.CategoryFlag & CardCategory.Character) == 0
                                    || tmpl.TargetRules?.Any(rule => rule?.Kind == TargetKind.Area) == true);
            bool isSorcery = (tmpl.CategoryFlag & CardCategory.Sorcery) != 0;

            // A+B：打出阶段接入通用目标拦截系统（统一收口，三类卡都走）。
            // 事务/附属的"卡目标"选择交由此系统裁决（IsLegalPlayTarget 按 AllowedTargets 粗筛），
            // 不再由效果系统自行实现。角色卡落点地区也应校验地区合法存在（提前拦截"地区丢失"）。
            // 【K15】多目标卡不走这里：其逐槽合法性已在**付费之前**由 `MultiTargetSlots.Validate` 完成
            // （比卡级 AllowedTargets 粗筛更严，且含"至少 N 个槽/禁止原地移动"等跨槽约束）。
            if (multiEffect != null)
            {
                GD.Print($"[TurnManager] 【K15 多目标】{tmpl.CardName} 目标已按槽校验通过，跳过卡级目标粗筛");
            }
            else if (!string.IsNullOrEmpty(targetCardUid))
            {
                // 指向场上某张卡：目标合法性已在支付代价之前校验。
                //  · 旧实现（XQ021·2026-11-16）用"枚举哪条代价通道杀了它"做豁免：`extraSacrifice`／
                //    `extraRevealCards` 两条之外的通道（`SacrificeCost`、"牺牲本卡"、规则性牺牲、
                //    "牺牲宿主带走附属"）都会漏 ⇒ 目标在付费期间离场就整张牌打不出（JC036 复现）。
                //  · 结算侧不需要任何特判：入堆时锁定的目标已离场/变版 ⇒ `IsTargetLost` 判丢失 ⇒ 本条不结算，
                //    事务卡照常由 `ResolveEntry` 的 finally 送墓（＝"无任何效果"，用户口径原文）。
                var tgtInst = _cardManager.GetInstance(targetCardUid);
                // 付费前合法、此刻已不合法 ⇒ 照常入堆叠，仅留痕便于排查。
                if (tgtInst == null || tgtInst.CurrentZone.IsGraveyardLike()
                    || (usesModeCardTarget
                        ? !GetTargetUidsForSpec(selectedModeSpec, instance).Contains(targetCardUid)
                        : !_cardManager.IsLegalPlayTarget(instance, tgtInst, sourceTargetActor)))
                {
                    GD.Print($"[TurnManager] ↻ 【目标失效】{tmpl.CardName} 的目标在支付代价期间失效 → " +
                             "照常入堆叠（结算时按目标丢失处理，无任何效果）");
                }
            }
            else if (!string.IsNullOrEmpty(targetUid))
            {
                // 仅指向地区（角色落点 / 附属结附地区 / 事务指向地区）：校验地区仍存在
                if (_areaManager == null || _areaManager.GetSlotIndex(targetUid) == 0)
                {
                    ExitAtomicWhenIdle();
                    return PlayDeny(PlayDenyStage.Target, $"目标地区不存在或已离场（{targetUid}）");
                }
            }

            entry.ApplyCoreTargetDeclaration(coreTargets);
            if (tmpl.IsTaskArea)
            {
                entry.Kind = ResolveKind.NewArea;
            }
            else if (isAttachment)
            {
                // 附属：结算时结附于目标（地区或卡）。targetCardUid 优先（结附于卡），
                // 否则 targetUid 视为结附地区。
                entry.Kind = ResolveKind.Attachment;
                if (!string.IsNullOrEmpty(entry.TargetCardUid))
                    entry.Targets.Add(new StackTargetRef { Kind = StackTargetRef.RefKind.Card, CardUid = entry.TargetCardUid });
                else if (!string.IsNullOrEmpty(entry.TargetAreaId))
                    entry.Targets.Add(new StackTargetRef { Kind = StackTargetRef.RefKind.Area, AreaSlotId = ParseAreaSlotId(entry.TargetAreaId), AreaUid = entry.TargetAreaId });
                GD.Print($"[TurnManager] 附属 {tmpl.CardName} 进入堆叠（结附目标={(entry.TargetCardUid ?? entry.TargetAreaId)}），等待结算");
            }
            else if (isSorcery)
            {
                // 事务：结算后置入墓地。若含目标则记录（初期仅占位，不执行效果）。
                entry.Kind = ResolveKind.EventToGraveyard;
                if (multiEffect != null)
                {
                    // 【K15 多目标】箭头引用：地区槽 + 每个卡目标各一条
                    if (!string.IsNullOrEmpty(entry.TargetAreaId))
                        entry.Targets.Add(new StackTargetRef { Kind = StackTargetRef.RefKind.Area, AreaSlotId = ParseAreaSlotId(entry.TargetAreaId), AreaUid = entry.TargetAreaId });
                    foreach (var uid in entry.TargetCardUids)
                        if (!string.IsNullOrEmpty(uid))
                            entry.Targets.Add(new StackTargetRef { Kind = StackTargetRef.RefKind.Card, CardUid = uid });
                }
                else if (!string.IsNullOrEmpty(entry.TargetCardUid))
                    entry.Targets.Add(new StackTargetRef { Kind = StackTargetRef.RefKind.Card, CardUid = entry.TargetCardUid });
                else if (!string.IsNullOrEmpty(entry.TargetAreaId))
                    entry.Targets.Add(new StackTargetRef { Kind = StackTargetRef.RefKind.Area, AreaSlotId = ParseAreaSlotId(entry.TargetAreaId), AreaUid = entry.TargetAreaId });
                if (multiEffect == null && entry.TargetPlayerId > 0 && !string.IsNullOrEmpty(entry.TargetAreaId))
                    entry.Targets.Add(new StackTargetRef { Kind = StackTargetRef.RefKind.Player, PlayerId = entry.TargetPlayerId });
                GD.Print($"[TurnManager] 事务 {tmpl.CardName} 进入堆叠（{(entry.Targets.Count > 0 ? "带目标" : "无目标")}），等待结算");
            }
            else
            {
                // 默认/角色：结算时放置目标地区己方争夺区
                entry.Kind = ResolveKind.PlayToArea;
                if (!string.IsNullOrEmpty(entry.TargetAreaId))
                    entry.Targets.Add(new StackTargetRef { Kind = StackTargetRef.RefKind.Area, AreaSlotId = ParseAreaSlotId(entry.TargetAreaId), AreaUid = entry.TargetAreaId });
                GD.Print($"[TurnManager] 卡牌 {tmpl.CardName} 进入堆叠，等待响应窗口结算");
            }

            // 记录目标入栈快照（控制者+子类别），供"结算前变化"类丢失判定比对待入栈时状态（过程记忆）
            CaptureTargetSnapshot(entry);

            if (_stackManager.Push(entry))
            {
                playedEntry = entry;
                if (!playFaceDown) EE.RecordFaceUpEquipmentPlay(playerId, instance);
                if (sealPlayPermission.Effect?.PlayPermissionUsesPerTurn > 0)
                    sealPlayPermission.Source.MarkAbilityUsedThisTurn(sealPlayPermission.Effect.TurnUseKey(playerId));
            }

            // 【2026-11-28·NP65】**成为目标**广播：逐**卡目标**各一次（多目标打出会对每个目标各一次；
            // 同一张牌对同一目标只有一次入栈 ⇒ 天然不重复）。放在 `Push` 之后：
            // 触发收集要能读到"这张牌已经在堆叠上"的确定性状态（`TerminateStackPlay` 等依赖它）。
            // 事件主体＝被指定的卡，事件卡＝本次打出的牌（`CauseCard`，供 EventCardFilter/Relation 筛
            // "敌方事务牌"），两者分开——见 `TriggerContext.CauseCard` 注释。
            if (entry.Targets != null)
            {
                foreach (var tref in entry.Targets)
                {
                    if (tref == null || tref.Kind != Script.Game.Entities.StackTargetRef.RefKind.Card) continue;
                    var victim = _cardManager?.GetInstance(tref.CardUid);
                    if (victim == null) continue;
                    GD.Print($"[TurnManager] 🎯 成为目标：{victim.PlayerTemplate?.CardName} ← 「{tmpl?.CardName}」" +
                             $"（打出者=玩家{playerId}）");
                    _gameEventBus?.Emit(Script.Data.Effects.GameEvent.OnBecomeTarget,
                        new Script.Data.Effects.TriggerContext
                        {
                            SourceCard = victim,
                            ContextCard = victim,
                            CauseCard = instance,
                            CausePlay = entry,
                            TriggeringPlayerId = playerId,
                            TargetAreaId = victim.ZoneDetailId ?? "",
                            SourceAreaAtTrigger = victim.ZoneDetailId ?? "",
                        });
                }
            }

            // 【2026-10 用户口径】三类卡的卡本体**都真正进入堆叠区**（不再只有"复制的效果 UI"进栈）。
            // 语义对齐：角色/附属/事务打出后，在响应窗口期间"这张卡本身就在堆叠上"，
            // 结算时才按 Kind 落位——PlayToArea → 争夺区、Attachment → 结附、EventToGraveyard → 墓地。
            // 旧行为只有事务卡调本方法（角色/附属的卡本体一直留在手牌，堆叠里只有效果条目 + 复用卡面），
            // 与"卡在堆叠上等待结算"的规则语义不符（用户口径）。
            // 入栈以打出者为控制者，并清理卡离开原区应失去的状态。
            // 防重复打出仍成立：`PlayCard` 来源门禁只放行手牌（或墓地行动），卡在 Stack 时天然打不出。
            // 幂等：已在 Stack（暗藏者现身等）不重复移动，避免重复 BumpVersion / 重复广播。
            if (instance.CurrentZone != CardZone.Stack)
            {
                bool isHandSorcery = instance.CurrentZone == CardZone.Hand
                    && entry.Kind == ResolveKind.EventToGraveyard && instance.HasSubCategory("法术");
                _cardManager?.MoveCardToStackForPlay(instance, playerId);
                if (playedEntry == entry && isHandSorcery && instance.CurrentZone == CardZone.Stack)
                    entry.HandSorceryStackVersion = instance.VersionId;
                if (tmpl?.ExtraCost?.Kind == ExtraCostKind.SacrificeMany)
                    instance.ExtraSacrificedCount = entry.EventAmount;
                // 【CQ003·2026-11-18】额外费用的**支付凭据**必须写在 `MoveCardToStackForPlay` **之后**：
                // 那条路径在 `MoveToStack(resetToBaseState: true)` 里调 `ResetToBaseState`，
                // 而它会把 `ExtraCostPaid` 清成 false（"回手牌/牌库即重置"的同一行）。
                // 写在支付阶段 ⇒ 入栈时被清掉 ⇒ 效果侧恒判"未支付"，后半句"横置该角色"永远不执行。
                if (bonusDeclared || (tmpl?.ExtraCost?.Kind == ExtraCostKind.TapOneSubCategory && extraRevealCards.Count > 0)
                    || (tmpl?.ExtraCost?.Kind == ExtraCostKind.PayFixedMana && !freePlay && extraMana > 0))
                {
                    instance.ExtraCostPaid = true;
                    GD.Print($"[TurnManager] 🏷️ {tmpl.CardName}：额外费用已支付");
                }
                GD.Print($"[TurnManager] {tmpl.CardName} 入堆叠 → 卡本体置入堆叠区（Kind={entry.Kind}，响应窗口期间留栈）");
            }
        }
        else
        {
            // 兜底（StackManager 未注入）：直接移动，避免卡死
            GD.PrintErr("[TurnManager] StackManager 未注入，回退为直接移动");
            if (tmpl.IsTaskArea) _zoneManager?.PlaceTaskArea(instance, playerId);
            else _cardManager?.MoveCardToArea(instance, targetUid ?? "");
        }

        // 打出后重新开启响应窗口
        OpenPriorityWindow($"玩家{playerId} 出牌入堆叠");

        GD.Print($"[TurnManager] ✅ 玩家{playerId} 成功打出卡牌 UID={cardUid}, 目标={(targetUid ?? "无")}");
        OnCardPlayed?.Invoke(playerId, cardUid, targetUid);

        // 打出卡牌后：通过监听总线广播"卡被打出"事件，由 TriggerRegistry 统一收集反应触发（如 XG01 打出事务牌时抓牌）
        // 走新效果系统（EffectEngine）入堆叠，与进场/激活触发同套结算规则
        // 反应事件：被打出的卡既是引发者(SourceCard)也是被检查对象(ContextCard)；TriggeringPlayerId 供敌我向条件判定
        _gameEventBus?.Emit(Script.Data.Effects.GameEvent.OnCardPlayed,
            new Script.Data.Effects.TriggerContext
            {
                ContextCard = instance,
                SourceCard = instance,
                CausePlay = playedEntry,
                TriggeringPlayerId = playerId,
            });

        // 同步段结束：若无模态窗口（触发排序/选目标）保持打开，则原子操作已完整结束，解除规则层锁。
        // 【SYS-01】分段收尾统一放到 `finally`（本段内早退分支的 `ExitAtomicWhenIdle` 已是空操作，
        // 不再产生"内层释放掀掉外层锁"的问题），只有最外层分段结束时才派发锁期间收集的触发。
        return true;
        }
        finally
        {
            // 【2026-09】"打出卡牌"原子段结束（触发排序/选目标窗仍打开时由模态计数维持锁）。
            // 【2026-11-23】出牌付费期（尤其 `SacrificeMany` 逐张牺牲）收集到的死亡触发一直留在缓冲区，
            // **到这一段结束才合并成一个排序阶段推送**——此时卡本体已在堆叠上，触发效果才会排在它之上结算。
            if (afterPlaySection == null) ReleaseAtomicAndFlushTriggers();
            else
            {
                EndAtomicSection();
                afterPlaySection();
            }
        }
    }

    // ============================================================
    // 暗藏者现身（快速能力，AmbushReveal）
    // ============================================================
    /// <summary>
    /// 暗藏者现身（Reveal）：玩家有行动权时双击己方争夺区内背面朝上的暗藏者发动。
    /// 规则要点（核心需求 6.3 / 你确认的设计）：
    ///   1) 视为"打出卡牌"行为，需满足该卡正常打出的所有条件（忠诚需求 + 原始费用）；
    ///      **额外费用同样校验**（用户 2026-09 口径：无特殊说明时现身也要校验，JC 卡包内全部需要）——
    ///      与 `PlayCard` 共用 `TryResolveExtraCost`：`RevealHandCards`（JC081）展示手牌可**减免本次现身费用**；
    ///      必须支付类若在现身路径无法满足（如 `PayTargetCost` 需要目标）则**拒绝现身**（fail-closed）。
    ///      选择输入由 View 预选后经 `extraSacrificeUid`/`extraRevealUids` 传入（联机经网关回环）。
    ///   2) 不改变所在地区：现身地区默认 = 原本暗藏的地区（不弹地区选择）。
    ///   3) 进堆叠：与打出卡牌走相同入栈路径（响应窗口让过结算），箭头指向原地区。
    ///      进堆叠时即翻面（IsCovert=false），堆叠区内保持正面，结算回地区仍是正面。
    ///   4) 回地区触发进场触发（EnterTrigger）是正常情况；同时额外广播现身触发（UncoverTrigger）。
    ///   5) 门禁 = 仅"有行动权(PriorityPlayerId==playerId)"，不要求行动阶段、不要求堆叠空（快速能力）。
    ///   6) 费用/忠诚/付费均按控制者(ControllerId)归属（与激活/机动一致，D28~D36）；
    ///      并校验发动者即控制者，防止第三方误触发。
    ///   7) 直接尝试发动，不满足则提示失败（不弹确认）。
    /// </summary>
    internal bool CheckRevealTax(CardInstance card, int baseCost, out int tax)
    {
        tax = EE?.RevealTaxFor(card) ?? 0;
        if (tax == 0) return true;
        int mana = _playerManager.GetAvailableMana(card.EffectiveControllerId);
        if (mana < baseCost || mana - baseCost >= tax) return true;
        _cardManager.MoveCardToGraveyard(card);
        return false;
    }

    internal bool PayEffectRevealTax(CardInstance card)
    {
        if (!CheckRevealTax(card, 0, out int tax)) return false;
        if (tax == 0) return true;
        if (!_playerManager.SpendMana(card.EffectiveControllerId, tax)) return false;
        OnAssetsChanged?.Invoke();
        return true;
    }

    internal string LastRevealDenyReason { get; private set; }

    private bool DenyReveal(string reason)
    {
        LastRevealDenyReason = "暗藏者无法现身：" + reason;
        return false;
    }

    internal bool CanStartPaidReveal(int playerId, CardInstance instance)
        => CanEnterPaidRevealWindow(playerId, instance) && PaidRevealBlockReason(instance) == null;

    private bool CanEnterPaidRevealWindow(int playerId, CardInstance instance)
        => _playerManager?.IsGameOver != true
            && !IsAtomicLocked && PriorityPlayerId == playerId && instance?.ControllerId == playerId
            && CardManager.IsCovertOnFieldForPaidReveal(instance);

    internal string PaidRevealBlockReason(CardInstance instance)
    {
        var template = instance?.PlayerTemplate;
        if (template == null || template.Cost < 0 || template.CannotBePlayedNormally)
            return "卡文或模板不允许付费现身";
        int seat = instance.EffectiveControllerId;
        if (EE?.IsPlayBlockedByRememberedCost(instance, seat) == true)
            return $"印刷费用为 {template.Cost} 的牌受到禁令限制";
        if (EE?.PaidRevealRestriction(instance, seat) is string restriction) return restriction;
        return _playerManager?.CanPayLoyalty(seat, template, "现身") == true
            ? null : DescribeLoyaltyShortfall(seat, template, "现身");
    }

    internal int? QuoteBasicPaidReveal(CardInstance instance)
    {
        var template = instance?.PlayerTemplate;
        if (template == null || template.ExtraCost != null || PaidRevealBlockReason(instance) != null ||
            !CardManager.IsCovertOnFieldForPaidReveal(instance)) return null;
        int seat = instance.EffectiveControllerId;
        return Math.Max(0, RevealBasePrice(seat, instance, template)) + (EE?.RevealTaxFor(instance) ?? 0);
    }

    private int RevealBasePrice(int controller, CardInstance instance, PlayerCardData template) =>
        template.Cost - (EE?.GetCostModification(controller, instance, template.CardName, template.Organization, "现身") ?? 0);

    /// <summary>只读检查当前现身流程是否有一组付得起的选择。</summary>
    internal bool CanAffordPaidReveal(int playerId, CardInstance card)
    {
        if (!CanStartPaidReveal(playerId, card)) return false;

        var template = card.PlayerTemplate;
        var spec = template.ExtraCost;
        if (HasGateway && spec?.Kind == ExtraCostKind.PayTargetCost) return false;

        List<string> choices = null;
        if (HasGateway && ExtraCostAppliesNow(spec, card))
        {
            switch (spec.Kind)
            {
                case ExtraCostKind.RevealHandCards:
                    var hand = GetExtraCostRevealCandidates(playerId, card)
                        .Where(candidate => candidate.ControllerId == playerId).ToList();
                    choices = hand.Where(candidate => IsQualifiedRevealCard(template, candidate))
                        .Select(candidate => candidate.UID).ToList();
                    if (spec.Mandatory && choices.Count == 0 && hand.Count > 0)
                        choices.Add(hand[0].UID);
                    break;
                case ExtraCostKind.SacrificeMany:
                    var candidates = EE.GetSacrificeCandidates(card, spec.Sacrifice ?? new SacrificeCostSpec());
                    choices = (spec.SacrificeCount > 0 ? candidates.Take(spec.SacrificeCount) : candidates)
                        .Select(candidate => candidate.UID).ToList();
                    break;
                case ExtraCostKind.PayFixedMana when spec.Mandatory:
                    choices = new List<string> { card.UID };
                    break;
            }
        }

        if (!TryResolveExtraCost(template, card, playerId, null, null, choices,
            out var sacrifice, out _, out int extraMana, out int discount, out _, log: false))
            return false;

        int mana = _playerManager.GetAvailableMana(playerId);
        if (sacrifice is { CurrentZone: CardZone.AssetZone, IsTapped: false }) mana--;
        int cost = Math.Max(0, RevealBasePrice(playerId, card, template) - discount) + extraMana;
        return mana >= cost + (EE?.RevealTaxFor(card) ?? 0);
    }

    public bool RevealCovert(int playerId, string cardUid,
        string extraSacrificeUid = null, System.Collections.Generic.IList<string> extraRevealUids = null)
    {
        LastRevealDenyReason = null;
        var instance = _cardManager?.GetInstance(cardUid);
        // 现身是快速能力，允许持有优先权的玩家在对手行动步骤或堆叠非空时使用。
        if (!CanEnterPaidRevealWindow(playerId, instance))
        {
            GD.Print($"❌ [TurnManager] 玩家{playerId} 不具备现身资格（阶段 {CurrentPhase}，优先权 {PriorityPlayerId}，原子锁 {IsAtomicLocked}）");
            return DenyReveal(_playerManager?.IsGameOver == true ? "对局已结束" :
                IsAtomicLocked ? "请等待当前选择或结算完成" :
                PriorityPlayerId != playerId ? "当前没有行动权" : "这张牌不是你控制的场上暗藏者");
        }

        int controller = instance.ControllerId;

        var tmpl = instance.PlayerTemplate;
        if (PaidRevealBlockReason(instance) is { } reason)
        {
            GD.Print($"❌ [TurnManager] 玩家{controller} {tmpl?.CardName} 无法付费现身：{reason}");
            return DenyReveal(reason);
        }

        // 进入原子操作：从费用支付起加锁
        BeginAtomicSection();

        // 【K10·额外费用】现身**同样要校验额外费用**（用户口径：无特殊说明时都需要校验；JC 卡包内全部需要）。
        // 与 `PlayCard` 共用 `TryResolveExtraCost`（同一份校验/兜底/减免口径，不会分叉）。
        //  · JC081（RevealHandCards，可选）：展示的手牌可减免**本次现身费用**（一次性）；
        //  · 其它形态（如 JC049/JC135 的必须支付类）若在现身路径无法满足（无目标等）→ **拒绝现身**（fail-closed）。
        if (!TryResolveExtraCost(tmpl, instance, controller, targetCardUid: null,
                extraSacrificeUid, extraRevealUids,
                out CardInstance extraSacrifice, out var extraRevealCards,
                out int extraMana, out int extraDiscount, out string extraFail))
        {
            GD.PrintErr($"❌ [TurnManager] 【K10 额外费用】{tmpl.CardName} 现身：{extraFail} → 拒绝现身（fail-closed）");
            ReleaseAtomicAndFlushTriggers();
            return DenyReveal(extraFail ?? "无法支付额外费用");
        }

        // 费用校验与支付（按控制者，原始 Cost − 时效减免 − 展示减免 + 额外支付的 X）
        // 【R03·2026-11-30】计算提前到"支付代价（展示/牺牲）"之前：锁定费预检要在代价付出**之前**定生死，
        // 否则会出现"人已牺牲、钱没扣、卡又没现身"的半支付（旧顺序里 `ResolveDeath(extraSacrifice)` 在费用校验之上）。
        EE.CurrentTurn = TurnCount;
        // 【P3】现身费用：用**实例重载**（子类别类过滤可用）并走**"现身"付费通道**
        // （JC033「所有本方暗藏者，付费翻面时其所需费用减少1」）。
        int priceBeforeExtraCost = RevealBasePrice(controller, instance, tmpl);
        int costModApplied = tmpl.Cost - priceBeforeExtraCost;
        int cost = Math.Max(0, priceBeforeExtraCost - extraDiscount);
        int baseCost = cost + extraMana;      // "现身本身的费用"（不含锁定税），用于区分两种付不起
        // 【WM094-2/3·2026-11-30】"每当一个暗藏者现身时，除非其操控者为每个在其上的锁定标志支付 1，
        // 否则终止之" ⇒ 现身**替换式费用**：税直接并进总费用，与减费/额外费用同一条支付链
        // （否则会出现"税没扣"或"扣了但没校验"）。
        if (!CheckRevealTax(instance, baseCost, out int revealTax))
        {
            ReleaseAtomicAndFlushTriggers();
            return DenyReveal($"无法支付额外的 {revealTax} 点现身费用，已按规则移入墓地");
        }
        int totalCost = baseCost + revealTax;

        // 【K10】先"展示手牌"（给对手公开；不改变规则状态）→ 再"牺牲"（＝死亡，照常广播死亡时机）
        // → 最后付费；与 `PlayCard` 的先后口径一致（都发生在**入堆叠之前**、原子锁内）。
        //
        // 【CQ012·2026-11-19】`SacrificeMany` 的受害者**不是**"展示的牌"而是"要死的角色"——
        // 原先把它们一并丢进这个循环 ⇒ 对手会收到"这些角色被你展示了"的通知，而角色**根本没死**
        // （致敬 `PlayCard` 同名判断：那里早就有 `continue`，现身路径漏了）。
        bool manySacrifice = tmpl?.ExtraCost?.Kind == ExtraCostKind.SacrificeMany;
        foreach (var rev in extraRevealCards)
        {
            if (manySacrifice) continue;   // 牺牲候选不是"展示"，见上
            if (tmpl.ExtraCost?.Kind == ExtraCostKind.PayOneCard) continue;
            GD.Print($"[TurnManager] 🔎 【K10 额外费用】玩家{controller} 现身时展示 {rev.PlayerTemplate?.CardName}");
            Script.Manager.UiNotificationBus.Instance?.NotifyCardRevealed(rev, controller);
            RecordPublicReveal(rev, controller);
        }
        if (extraSacrifice != null)
        {
            GD.Print($"[TurnManager] ✝ 【K10 额外费用】{tmpl.CardName} 现身：牺牲 {extraSacrifice.PlayerTemplate?.CardName}（控制者选择，不可被响应）");
            _cardManager?.ResolveDeath(extraSacrifice, CardManager.DeathCause.Sacrifice);
        }
        if (totalCost > 0)
        {
            if (_playerManager.GetAvailableMana(controller) < totalCost)
            {
                GD.Print($"❌ [TurnManager] 暗藏者现身费用不足！需要 {totalCost}（含额外费用 {extraMana}），当前 {_playerManager.GetAvailableMana(controller)}");
                ReleaseAtomicAndFlushTriggers();
                return DenyReveal($"费用不足，需要 {totalCost} 点，当前可用 {_playerManager.GetAvailableMana(controller)} 点");
            }
            if (!_playerManager.SpendMana(controller, totalCost))
            {
                GD.Print($"❌ [TurnManager] 暗藏者现身费用支付失败");
                ReleaseAtomicAndFlushTriggers();
                return DenyReveal("现身费用支付失败");
            }
            GD.Print($"[TurnManager] 玩家{controller} 支付暗藏者现身费用 {totalCost}（含额外费用 {extraMana}），剩余可用 {_playerManager.GetAvailableMana(controller)}");
            // 资产卡因付费被横置，经事件总线通知 UI 刷新横置表现（与打牌/派遣暗藏一致，MVC：逻辑层只发事件）。
            // 注：OnPostMove→SyncDerivedUI 只刷标签不刷横置旋转，横置视觉仅由 OnAssetsChangedHandler 驱动。
            OnAssetsChanged?.Invoke();
        }
        if (tmpl.ExtraCost?.Kind == ExtraCostKind.PayOneCard && extraRevealCards.Count == 1)
            EE.PayValidatedPlayCardCost(instance, tmpl.ExtraCost.CardPayment, extraRevealCards[0]);
        // 【CQ012·2026-11-19】`SacrificeMany` 在**现身**路径也要真牺牲（原先只有打出路径做了）。
        // 位置与 `PlayCard` 一致：**付费之后**才让角色死 —— 若费用不足上面已 `return false`，
        // 不会出现"人死了、卡没翻"的不可逆损失。
        // ⚠ 单牺牲 `extraSacrifice` 仍留在上方原位置（那是已测行为，本次**不动**）；本块只补多牺牲这一条通道。
        if (manySacrifice)
        {
            foreach (var victim in extraRevealCards)
            {
                GD.Print($"[TurnManager] ✝ 【K10 额外费用】{tmpl.CardName} 现身：牺牲 {victim.PlayerTemplate?.CardName}（控制者选择，不可被响应）");
                _cardManager?.ResolveDeath(victim, CardManager.DeathCause.Sacrifice);
            }
            instance.ExtraSacrificedCount = extraRevealCards.Count;
        }
        // 【2026-10 用户口径·JC103】现身的"一次性费用修正"消费同样**与是否扣费解耦**（费用被减到 0 也要消费；
        // 否则修正残留 ⇒ 下一张继续被减、手牌减费提示不刷新）。判据＝本张确实用到了减免。
        EE.ConsumeCostModification(controller, instance, tmpl.Organization, "现身", discountApplied: costModApplied > 0);

        // 进堆叠即翻面（Model 层同步移入堆叠区，结算回地区时 fromZone=Stack≠AreaZone 才会触发 EnterTrigger）
        string originArea = instance.ZoneDetailId ?? "";
        bool revealAsAreaAttachment = CardManager.IsDualCategoryAreaAttachment(instance);
        // 【需求1②】付费现身要跨"离开场上 → 进堆叠区 → 回地区"整段保留横置状态：
        // 本链路不调 `ResetToBaseState`（故天然保留横置），此处再显式捕获/还原一次作双保险
        // （`SetTapped` 同值短路，正常路径为 no-op）。
        bool revealWasTapped = instance.IsTapped;
        if (!revealAsAreaAttachment) instance.SetCovert(false);
        // D-修复：必须将卡真正移入堆叠区（CurrentZone=Stack），否则结算 MoveCardToArea 时
        // fromZone==AreaZone 会跳过进场触发（EnterTrigger）。先前漏调 MoveCardToStack 导致暗藏者现身不触发进场触发。
        _cardManager?.MoveCardToStack(instance);
        // 地区附属先离场再翻正，避免在原区短暂恢复附属效果和防御判死。
        if (revealAsAreaAttachment) instance.SetCovert(false);
        if (tmpl?.ExtraCost?.Kind == ExtraCostKind.PayFixedMana)
            instance.ExtraCostPaid = extraMana > 0;
        instance.SetTapped(revealWasTapped);   // 显式还原横置（需求1②，正常路径 no-op）

        // 入堆叠：构造 AmbushReveal 结算条目，箭头指向原本暗藏地区
        StackEntry revealEntry = null;
        if (_stackManager != null)
        {
            var entry = new StackEntry(playerId, instance);
            entry.HistoryPaidMana = totalCost;
            entry.HistoryCostText = extraSacrifice != null ? $"牺牲{HistoryPublicCardLabel(extraSacrifice)}"
                : manySacrifice && extraRevealCards.Count > 0 ? $"牺牲 {extraRevealCards.Count} 张牌" : null;
            entry.ControllerId = controller;                 // 箭头按控制者着色（D31）
            entry.NonResponsiveCoreEntry = EE?.IsNonResponsiveCoreEntry(controller, instance) == true;
            entry.Kind = revealAsAreaAttachment ? ResolveKind.AmbushRevealAreaAttachment : ResolveKind.AmbushReveal;
            entry.TargetAreaId = originArea;                 // 结算回地区落点
            // 【CQ012·2026-11-19】与 `PlayCard` 同口径：本次额外费用牺牲了几张 ⇒ 条目上带数量
            // （`ValueExpr="本次事件数量"` 之类按事件取数的消费方读它）。
            if (manySacrifice) entry.EventAmount = extraRevealCards.Count;
            entry.Targets.Clear();
            if (!string.IsNullOrEmpty(originArea))
                entry.Targets.Add(new StackTargetRef
                {
                    Kind = StackTargetRef.RefKind.Area,
                    AreaSlotId = ParseAreaSlotId(originArea),
                    AreaUid = originArea
                });
            GD.Print($"[TurnManager] 暗藏者 {tmpl.CardName} 现身进入堆叠（指向地区 {originArea}），等待响应窗口结算");
            _stackManager.Push(entry);
            revealEntry = entry;
        }
        else
        {
            // 兜底（StackManager 未注入）：直接翻面回地区，避免卡死
            GD.PrintErr("[TurnManager] StackManager 未注入，暗藏者现身回退为直接翻面");
            var zoneAtReveal = revealAsAreaAttachment ? CardZone.AttachedZone : CardZone.AreaZone;
            _triggerEmitPoints?.EnterTrigger(instance, controller, originArea, instance.AttachedTo, zoneAtReveal);
            _triggerEmitPoints?.UncoverTrigger(instance, controller, originArea, zoneAtReveal);
        }

        // 复位让过窗口 + 优先权分配（与打出卡牌同一口径）
        OpenPriorityWindow($"玩家{playerId} 暗藏者现身入堆叠");

        // 【WM041·2026-12-08 用户反馈】"付费现身视为打出卡牌"（规则书 07 §96、17.1.2）
        // ⇒ 与 `PlayCard` 广播**同一条反应事件**，让 `OnCardPlayed` 的旁听者
        // （WM041「当你打出一张公开角色牌时」、XG018「当你打出一张声望角色牌时」…）在付费现身时也能收到。
        // 效果驱动的现身由 CardManager.RevealCard 另发事件，供声明接收该通道的旁听效果使用。
        //  · 事件卡＝**翻面之后**的实例：`SetCovert(false)` 已执行 ⇒ `EventCardMustBePublic` 读到的是
        //    "现身后"的公开资格（暗藏期间 `HasPublicKeyword` 恒 false，会把本条永远漏收）。
        //  · `CausePlay` 传本次入栈条目，与打出同构（"终止该卡"类消费者按条目定位）。
        //  · 广播点与 `PlayCard` 对齐：`OpenPriorityWindow` 之后、`ReleaseAtomicAndFlushTriggers` 之前
        //    ⇒ 触发收集进本次原子段，由段末统一派发（十问 §10.2）。
        OnCardPlayed?.Invoke(playerId, cardUid, null);
        _gameEventBus?.Emit(Script.Data.Effects.GameEvent.OnCardPlayed,
            new Script.Data.Effects.TriggerContext
            {
                ContextCard = instance,
                SourceCard = instance,
                CausePlay = revealEntry,
                TriggeringPlayerId = playerId,
            });

        GD.Print($"[TurnManager] ✅ 玩家{playerId} 成功发动暗藏者现身 UID={cardUid}, 地区={originArea}");

        // 同步段结束：若无模态窗口保持打开，解除规则层锁。
        // 【2026-11-23】现身付费期（额外费用牺牲/展示）收集到的触发同样留到本段末尾**一次性**推送。
        ReleaseAtomicAndFlushTriggers();
        return true;
    }

    /// <summary>把地区槽位 id（如 "AreaSlot_1" 或 "1"）解析为槽位编号，供箭头定位使用。</summary>
    private int ParseAreaSlotId(string areaDetailId)
    {
        if (string.IsNullOrEmpty(areaDetailId)) return 0;
        // 兼容 "AreaSlot_3" 与纯数字 "3"
        var parts = areaDetailId.Split('_');
        string num = parts.Length > 1 ? parts[^1] : areaDetailId;
        return Script.IO.WebSafeText.TryParseInt(num, out var id) ? id : 0;
    }

    /// <summary>
    /// 【K10·联机】**现身**时的额外费用选择由服务端驱动收集（与 `PlayWithExtraCostAsync` 同款机制）：
    ///  · `RevealHandCards`（JC081，可选）→ 下发 `SelectHandCards`（候选＝控制者手牌**除本卡自身**，
    ///    `ForceChoice=false` ⇒ 允许"一张都不展示"＝全额支付）；
    ///  · `SacrificeCharacter`（必须支付）→ 下发 `SelectTarget`（候选＝`GetSacrificeCandidates`）；
    ///  · `SacrificeMany`（CQ012·2026-11-19）→ 下发 `SelectHandCards` 多选（候选同上，`NumberMin=SacrificeCount`、
    ///    `NumberMax=候选数`；`SacrificeCount=0` ⇒ 0..全部＝"牺牲任意数量 X"，每个减 1 费）；
    ///  · `PayTargetCost` → 现身路径无目标交互 ⇒ **直接拒绝现身**（fail-closed，绝不放行未付额外费用的现身）。
    /// 收集完毕后在**释放原子锁之后**调 `RevealCovert(...)`（其内部再走同一份 `TryResolveExtraCost` 校验）。
    /// </summary>
    public async System.Threading.Tasks.Task<bool> RevealCovertWithExtraCostAsync(int playerId, string cardUid)
    {
        var inst = _cardManager?.GetInstance(cardUid);
        var tmpl = inst?.PlayerTemplate;
        var spec = tmpl?.ExtraCost;
        if (inst == null || spec == null || spec.Kind == ExtraCostKind.None || !HasGateway)
            return RevealCovert(playerId, cardUid);
        if (!CanStartPaidReveal(playerId, inst)) return false;

        bool RejectExtraCost(string reason)
        {
            OnAsyncRevealDenied?.Invoke(playerId, "暗藏者无法现身：" + reason);
            return false;
        }
        if (spec.Kind == ExtraCostKind.PayTargetCost)
        {
            GD.PrintErr($"[K10 额外费用·联机] {tmpl.CardName} 的额外费用需先选定目标，**现身路径无目标交互** → 拒绝现身（fail-closed）");
            return RejectExtraCost("额外费用需要指定目标，付费现身不能指定目标");
        }

        string sacrificeUid = null;
        var revealUids = new System.Collections.Generic.List<string>();
        int settlementGeneration = EE.SettlementGeneration;
        bool chosen = false;

        BeginAtomicSection();
        try
        {
            if (spec.Kind == ExtraCostKind.PayOneCard && ExtraCostAppliesNow(spec, inst))
            {
                string paidCardUid = await AskMandatoryPlayCardPaymentAsync(playerId, inst, spec.CardPayment);
                if (string.IsNullOrEmpty(paidCardUid)) return RejectExtraCost("没有选定符合额外费用要求的牌");
                revealUids.Add(paidCardUid);
            }
            else if (spec.Kind == ExtraCostKind.PayFixedMana && ExtraCostAppliesNow(spec, inst))
            {
                var pay = await AskFixedManaExtraCostAsync(playerId, inst);
                if (!pay.HasValue) return false;
                if (pay == true) revealUids.Add(inst.UID);
            }
            else if (spec.Kind == ExtraCostKind.SacrificeCharacter)
            {
                var cands = EE.GetSacrificeCandidates(inst, spec.Sacrifice ?? new SacrificeCostSpec())
                            ?? new System.Collections.Generic.List<CardInstance>();
                if (cands.Count == 0)
                {
                    GD.PrintErr($"[K10 额外费用·联机] {tmpl.CardName} 现身：无合法牺牲对象 → 拒绝现身");
                    return RejectExtraCost("没有符合额外费用要求的可牺牲角色");
                }
                var req = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectTarget,
                    SourceUid = inst.UID,
                    Prompt = $"额外费用：请选择要为「{tmpl.CardName}」现身而牺牲的角色",
                    ForceChoice = true,
                };
                foreach (var c in cands)
                {
                    if (c == null) continue;
                    req.OptionUids.Add(c.UID);
                    req.OptionLabels.Add($"牺牲 {c.PlayerTemplate?.CardName ?? c.UID}");
                }
                var res = await InputGateway.RequestChoice(playerId, req);
                if (res == null || res.Cancelled || string.IsNullOrEmpty(res.SelectedUid)
                    || !req.OptionUids.Contains(res.SelectedUid))
                {
                    GD.Print($"[K10 额外费用·联机] {tmpl.CardName} 现身：未选定/非法牺牲候选 → 拒绝现身");
                    return false;
                }
                sacrificeUid = res.SelectedUid;
            }
            else if (spec.Kind == ExtraCostKind.SacrificeMany)
            {
                // 【CQ012·2026-11-19】「牺牲X个角色」——X 由玩家**这一次**选定（`SacrificeCount=0` ⇒ 0..全部）。
                // 候选与门禁同源（`EE.GetSacrificeCandidates`，与 `PlayWithExtraCostAsync` 的 manyKind 分支同一判据），
                // 窗口也用同一个多选窗 `SelectHandCards`（与打出路径一致，用户 2026-11-07 拍板的"弹窗多选"形态）。
                int need = spec.SacrificeCount;
                var cands = EE.GetSacrificeCandidates(inst, spec.Sacrifice ?? new SacrificeCostSpec())
                            ?? new System.Collections.Generic.List<CardInstance>();
                if (need < 0 || (need > 0 && cands.Count < need))
                {
                    GD.PrintErr($"[K10 额外费用·联机] {tmpl.CardName} 现身：可牺牲的角色不足（需 {need}，仅 {cands.Count}）→ 拒绝现身");
                    return RejectExtraCost($"可牺牲角色不足，需要 {need} 个，当前有 {cands.Count} 个");
                }
                if (cands.Count > 0)
                {
                    int revealDiscountPer = spec.DiscountPerSacrifice > 0
                        ? spec.DiscountPerSacrifice
                        : (spec.DiscountEqualsSacrificeCount ? 1 : 0);
                    string revealNoun = spec.Sacrifice?.RequireAttachment == true
                        ? (string.IsNullOrWhiteSpace(spec.Sacrifice.CardName) ? "附属" : $"名为「{spec.Sacrifice.CardName}」的附属")
                        : "角色";
                    var req = new Script.Net.ChoiceRequest
                    {
                        PlayerId = playerId,
                        RequestKind = Script.Net.ChoiceRequest.Kind.SelectHandCards,
                        SourceUid = inst.UID,
                        Prompt = $"额外费用：选择要为「{tmpl.CardName}」现身而牺牲的{revealNoun}（{(need > 0 ? need.ToString() : "任意数量 X")}{(revealDiscountPer > 0 ? $"，每牺牲一个费用 -{revealDiscountPer}" : "")}）",
                        ForceChoice = false,                       // 一个都不选＝不减费，照样能现身
                        NumberMin = need,
                        NumberMax = need > 0 ? need : cands.Count,
                        OptionUids = UidList(cands),
                    };
                    foreach (var c in cands)
                    {
                        if (c == null) continue;
                        req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(c, c.CurrentZone, c.OwnerId));
                        req.OptionLabels.Add((c.PlayerTemplate?.CardName ?? c.UID) + (revealDiscountPer > 0 ? $"（牺牲 -{revealDiscountPer} 费）" : "（牺牲）"));
                    }
                    var res = await InputGateway.RequestChoice(playerId, req);
                    if (res == null || res.Cancelled)
                    {
                        GD.Print($"[K10 额外费用·联机] {tmpl.CardName} 现身：取消选择牺牲 → 拒绝现身");
                        return false;
                    }
                    // 服务端权威复检：只接受候选内、且不重复的 UID（与打出路径同款，非法项整次拒绝）
                    var legal = new System.Collections.Generic.HashSet<string>(UidList(cands));
                    if (res.SelectedUids != null
                        && (res.SelectedUids.Any(uid => !legal.Contains(uid))
                            || res.SelectedUids.Distinct().Count() != res.SelectedUids.Count))
                    {
                        GD.PrintErr($"[K10 额外费用·联机] {tmpl.CardName} 现身：回包含非法/重复牺牲候选 → 拒绝现身（fail-closed）");
                        return RejectExtraCost("所选牺牲角色重复或已不符合条件");
                    }
                    if (res.SelectedUids != null)
                        foreach (var uid in res.SelectedUids)
                            if (!string.IsNullOrEmpty(uid) && legal.Contains(uid) && !revealUids.Contains(uid))
                                revealUids.Add(uid);
                    GD.Print($"[K10 额外费用·联机] {tmpl.CardName} 现身：选择牺牲 {revealUids.Count} 个角色");
                }
            }
            else if (spec.Kind == ExtraCostKind.RevealHandCards)
            {
                var req = new Script.Net.ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = Script.Net.ChoiceRequest.Kind.SelectHandCards,
                    SourceUid = inst.UID,
                    Prompt = $"额外费用：选择要为「{tmpl.CardName}」现身而展示给对手的手牌",
                    ForceChoice = false,   // 可不展示（＝全额支付）
                };
                foreach (var c in GetHandOf(playerId))
                {
                    if (c == null || ReferenceEquals(c, inst)) continue;   // 候选不含本卡自身（防自我减费）
                    req.OptionUids.Add(c.UID);
                    var refr = global::ZoneManager.ProjectCard(c, CardZone.Hand, playerId);
                    if (refr != null) req.OptionCardRefs.Add(refr);
                    bool qualified = IsQualifiedRevealCard(tmpl, c);
                    req.OptionCostDiscounts.Add(qualified ? 1 : 0);
                    req.OptionLabels.Add((c.PlayerTemplate?.CardName ?? c.UID)
                        + (qualified ? "（合格 -1）" : "（不合格）"));
                }
                if (req.OptionUids.Count > 0)
                {
                    var res = await InputGateway.RequestChoice(playerId, req);
                    if (res == null || res.Cancelled)
                    {
                        GD.Print($"[K10 额外费用·联机] {tmpl.CardName} 现身：取消展示手牌 → 拒绝现身");
                        return false;
                    }
                    if (res.SelectedUids != null)
                        foreach (var uid in res.SelectedUids)
                            if (req.OptionUids.Contains(uid) && !revealUids.Contains(uid)) revealUids.Add(uid);
                }
            }
            chosen = true;
        }
        finally
        {
            if (settlementGeneration == EE.SettlementGeneration)
            {
                ReleaseAtomicAndFlushTriggers();
                if (!chosen) OnAsyncSettlementCompleted?.Invoke();
            }
        }

        if (settlementGeneration != EE.SettlementGeneration) return false;
        bool ok = RevealCovert(playerId, cardUid, sacrificeUid, revealUids.Count > 0 ? revealUids : null);
        if (!ok && LastRevealDenyReason != null) OnAsyncRevealDenied?.Invoke(playerId, LastRevealDenyReason);
        OnAsyncSettlementCompleted?.Invoke();
        return ok;
    }

    /// <summary>
    /// 抽牌（数据层唯一收口）：经 DeckManager 抽卡 → CardManager 移动入手牌列表 → 触发 OnCardDrawn 通知 UI。
    /// UI 层不应直接调用 DeckManager.Draw；初始发牌、PM 命令 draw 均经此方法进行。
    /// **OnDraw 粒度（2026-09 用户口径）**：一次调用＝**一批**，本批抓完后只广播一次 `OnDraw` 并带本批张数。
    /// </summary>
    /// <summary>
    /// 给玩家抓牌（牌库顶；秘社声明"从牌库底抓"时自动改向）。
    /// 返回**实际抓到的张数**（【S05】此前是 void，效果类抓牌因此无法回报"抓了几张"，
    /// `Draw` 动作在"抓牌被禁止／牌库空"时静默 0 张却被当成做成了）。返回 0 不等于是失败——
    /// 例：`count=0`，或本次抓牌被规则拦下（调用方通过 `IsPlayerDrawBlocked` 区分禁抓与空库）。
    /// </summary>
    public int DrawCardsForPlayer(int playerId, int count)
    {
        if (_deckManager == null || _cardManager == null || count <= 0) return 0;
        if (EE?.IsPlayerDrawBlocked(playerId) == true) return 0;
        if (EE?.ConsumeNextDrawSkip() == true) return 0;

        // 【秘社批次·MSJC017 梦魇族群】"持续：你从牌库底抓牌，而非牌库顶"——
        // 本秘社在场时该玩家的**所有抓牌**统一改向。这是**唯一收口**处的重定向（初始发牌、阶段抓牌、
        // 效果抓牌都经本方法），故不需要在每张卡的抓牌动作里各写一遍。
        if (CouncilDrawsFromBottom(playerId))
        {
            GD.Print($"[TurnManager] 🔻 玩家{playerId} 秘社为梦魇族群 ⇒ 本次抓牌改从**牌库底**取（{count} 张）");
            return DrawFromBottomForPlayer(playerId, count);
        }

        _deckManager.PrepareBotDraw(playerId, count);
        CardInstance firstDrawn = null;
        int drawn = 0;
        for (int i = 0; i < count; i++)
        {
            CardInstance card = playerId == 1 ? _deckManager.DrawPlayer1(prepare: false) : _deckManager.DrawPlayer2(prepare: false);
            if (card == null)
            {
                // 【2026-10-27·规则 15.6】牌库耗尽：抽牌者（playerId）**需要抓牌却抓不到** ⇒ 该玩家立即失败。
                //  · 判断的是"**谁无法抓牌**"：即使这次抓牌是对方效果引起的，也只看抓牌者本人；
                //  · **部分抓牌失败同样判负**：牌库只剩 2 张却要抓 3 张 ⇒ 拿到 2 张、第 3 张抓不到 ⇒ 该玩家负
                //    （已抓到的牌照常入手，不回收）；
                //  · 判定统一走 `PlayerManager.NoteDrawFailure`（批次内只登记，批次结束统一判——双方同时抓牌
                //    时要比分数/判平局，见 `PlayerManager.ResolveDrawFailures`）；
                //  · 开局发牌（`TurnCount < 1`，牌库可能还在装载）不判负，与胜负检查的"已开局"守卫同口径。
                if (TurnCount >= 1) _playerManager?.NoteDrawFailure(playerId);
                break;    // 立即结束抽牌，不再继续（已抓到的牌仍算一批，照常广播）
            }
            _cardManager.MoveCardToHand(card);   // 委托 ZoneManager 设置 CurrentZone=Hand 并维护列表
            OnCardDrawn?.Invoke(playerId, card); // UI 层据此把对应 CardUI 从牌库取出
            OnCountedDraw?.Invoke(playerId, card);
            firstDrawn ??= card;
            drawn++;
        }
        // 【OnDraw 粒度·用户 2026-09 口径】一次调用＝一批：本批全部抓完后**只广播一次** `OnDraw`，
        // 并把本批张数作为 `ExtraInt` 带下去（供 JC080「X＝此次抓牌的数量」按批取数）。
        if (drawn > 0) _triggerEmitPoints?.OnDraw(firstDrawn, playerId, drawn, CurrentPhase == TurnPhase.StartDraw);
        return drawn;
    }

    /// <summary>
    /// 【秘社批次·MSJC017】该玩家的秘社是否声明了"从牌库底抓牌"（`CouncilCardData.DrawFromBottom`）。
    /// 读秘社区实例的模板；秘社缺失/未声明 ⇒ false（保持既有牌库顶口径）。
    /// </summary>
    public bool CouncilDrawsFromBottom(int playerId)
    {
        if (_zoneManager == null || playerId < 1) return false;
        var councils = _zoneManager.GetZoneCards(CardZone.CouncilZone, playerId);
        if (councils == null) return false;
        foreach (var c in councils)
            if (c?.CouncilTemplate != null && c.CouncilTemplate.DrawFromBottom) return true;
        return false;
    }

    /// <summary>
    /// 从牌库底抽牌（秘社激活效果用）。空库时抽牌者判负，与 DrawCardsForPlayer 同规则。
    /// </summary>
    /// <param name="countAsDraw">是否**算作"抓牌"**（缺省 true＝既有口径）。    /// 【P3·K3 附：非抓牌式取牌】`false` 用于卡文/FAQ 明写"**并不算抓牌**"的效果（JC049 深渊细语
    /// "将你牌库底的两张牌置于手中"）：
    ///  · **不广播 `OnDraw`**（抓牌时机不触发，"每当你抓牌时…"类效果不响应）；
    ///  · **空库不判负**——判负规则绑定"抓牌"这一行为，本路径只是把牌拿走，取到多少算多少；
    ///  · `OnCardDrawn` **照常通知**（那是 View 把 CardUI 从牌库移出的**界面**通知，与触发时机无关）。</param>
    public int DrawFromBottomForPlayer(int playerId, int count, bool countAsDraw = true)
    {
        if (_deckManager == null || _cardManager == null || count <= 0) return 0;
        if (countAsDraw && EE?.IsPlayerDrawBlocked(playerId) == true) return 0;
        if (countAsDraw && EE?.ConsumeNextDrawSkip() == true) return 0;
        _deckManager.PrepareBotDraw(playerId, count, bottom: true);
        CardInstance firstDrawn = null;
        int drawn = 0;
        for (int i = 0; i < count; i++)
        {
            CardInstance card = playerId == 1 ? _deckManager.DrawFromBottomPlayer1(prepare: false) : _deckManager.DrawFromBottomPlayer2(prepare: false);
            if (card == null)
            {
                // 非抓牌式取牌：取到多少算多少，不因空库判负（见 countAsDraw 说明）。
                // 【2026-10-27·规则 15.6】算作抓牌时：判负统一走 `NoteDrawFailure`（部分取不到也算失败），
                // 开局发牌（TurnCount<1）不判负，与 `DrawCardsForPlayer` 同口径。
                if (countAsDraw && TurnCount >= 1) _playerManager?.NoteDrawFailure(playerId);
                break;
            }
            _cardManager.MoveCardToHand(card);
            OnCardDrawn?.Invoke(playerId, card);   // 界面通知：把 CardUI 从牌库取出（与触发时机无关）
            if (countAsDraw) OnCountedDraw?.Invoke(playerId, card);
            firstDrawn ??= card;
            drawn++;
        }
        // 【OnDraw 粒度】与 DrawCardsForPlayer 一致：一次调用＝一批，只广播一次并带本批张数
        // （从牌库底抽牌同样属于"抓牌"，JC049 等经 DrawFromBottom）；
        // 【非抓牌式取牌】`countAsDraw=false` → **不广播**（卡文/FAQ 明写"并不算抓牌"）。
        if (drawn > 0 && countAsDraw) _triggerEmitPoints?.OnDraw(firstDrawn, playerId, drawn, CurrentPhase == TurnPhase.StartDraw);
        return drawn;   // 【S05】实际取到的张数（0＝被禁／空库，两者由调用方另行区分）
    }

    /// <summary>
    /// 获取玩家当前可用无色费用（未横置资产卡数量）
    /// </summary>
    public int GetAvailableMana(int playerId)
    {
        return _playerManager?.GetAvailableMana(playerId) ?? 0;
    }

    // ============================================================
    // 基础行动收口（原散落在 Arena 的规则判定/费用扣费/区域移动统一上收）
    // 规则 5.1 派遣暗藏者：仅角色卡、费用 1、落己方争夺区、背面进场、消耗 1 次
    // 规则 5.2 建立资产：落资产区（或地区，容错）、消耗 1 次、不耗费用
    // 返回 true 表示行动成功；UI 层据此决定是否刷新翻面/退出蒙版，失败则退回手牌
    // ============================================================

    /// <summary>
    ///【MVC 修复 M-04】派遣暗藏的「卡牌资格」规则查询（单一真相源）。
    /// 仅判定与卡牌自身相关的资格：必须是角色卡，且不得具有【公开】关键字。
    /// 不含阶段/行动权/次数等情境校验——那些仍由 <see cref="DeployCovert"/> 在执行时把关。
    ///
    /// 存在意义：UI 需要在「拖拽起手」这一刻就知道某张牌能不能拖，属于规则的前置查询。
    /// 若让 View 自行用 CategoryFlag/HasPublicKeyword 推导，同一条规则就会有两份实现并各自漂移。
    /// 因此这里暴露查询、View 只调不问，规则改动只需改本方法与 DeployCovert 共用的判据。
    /// </summary>
    /// <summary>玩家当前是否被"未横置阿格斯IV"封锁而禁止秘密派遣（JC068）。</summary>
    public bool CanPlayerDeployCovert(int playerId)
    {
        // 阿格斯IV全局封锁：未横置的阿格斯IV封锁其控制者的对手
        return !(EE?.IsDeployCovertBlocked(playerId) ?? false);
    }

    public bool CanDeployCovert(CardInstance instance)
    {
        // 判定体抽取到 DeployCovertEligibility（单一真相源），联机客户端（快照投影、无 TurnManager 实例）
        // 复用同一静态函数做"拖起资格"预检；此处保持原签名与语义不变（单机行为零变化）。
        // 【P1·同一判定含封锁】全局封锁（JC068）不再是"只在服务端动作里判"的旁路：由本方法把
        // 本局权威封锁态作为入参喂给同一函数，客户端则喂快照投影态（PlayerManager.IsDeployCovertBlockedProjected），
        // 两端从此共用一份判定。
        return DeployCovertEligibility.IsEligible(instance, !CanPlayerDeployCovert(instance?.ControllerId ?? -1));
    }

    /// <summary>
    /// 【2026-10 用户口径·JC085】**墓地行动**的门禁查询（单一实现，供 UI 高亮与双击入口）：
    /// "此刻能否从墓地正面打出这张卡"——必要条件判据：
    ///  · 卡在**墓地** ∧ 模板声明 `PlayerCardData.PlayableFromGraveyard`；
    ///  · 对局未结束、控制者**拥有行动权**、非规则层原子锁期间、行动步骤允许（`CanEnterBasicActionMask`）。
    /// **不含费用/忠诚/隐藏关键词等**——那些由 `PlayCard` 权威校验并给出失败原因（本方法只做 UI 前置判断、无副作用）。
    /// 联机客户端用**同一方法**（喂快照投影态）求值 ⇒ 两端同解。
    /// </summary>
    public bool CanPlayFromGraveyardNow(CardInstance inst, out string reason, bool sourcePermissionFromView = false)
    {
        reason = null;
        if (inst?.PlayerTemplate == null) { reason = "卡实例/模板为空"; return false; }
        if (!inst.CurrentZone.IsGraveyardLike()) { reason = "来源不在墓地"; return false; }
        // 【JZ-F03·2026-11-24】第三个入口＝**服务端投影**（`GameViewSnap.GraveyardPlayUids`）。
        // 客户端没有 `EffectEngine`（拿不到运行期授予的 `PlayPermissionZone`），只能读服务端算好的结论；
        // 服务端自己调用时保持默认 false ⇒ 仍然只认权威函数 `HasPlaySourcePermission`。
        if (!inst.PlayerTemplate.PlayableFromGraveyard
            && !sourcePermissionFromView
            && EE?.HasPlaySourcePermission(inst, inst.ControllerId) != true)
        { reason = "未声明『墓地行动』或获得打出许可"; return false; }
        if (_playerManager != null && _playerManager.IsGameOver) { reason = "对局已结束"; return false; }
        if (inst.ControllerId != PriorityPlayerId) { reason = $"没有行动权（行动权在 P{PriorityPlayerId}）"; return false; }
        if (IsAtomicLocked) { reason = "原子操作进行中"; return false; }
        if (!CanEnterBasicActionMask(inst.ControllerId)) { reason = "当前不是可打出的行动步骤"; return false; }
        return true;
    }

    /// <summary>
    /// 派遣暗藏者（基础行动）。完整流程：阶段/行动权校验 → 类别校验 → 费用校验/扣费 →
    /// 标记 IsCovert → 经 ZoneManager 移动至己方争夺区 → 扣减次数。
    /// areaUid 为目标地区 UID（必须是该玩家的己方争夺区）。
    /// 注意：移动后 ZoneManager.FireMoved 会触发 UI 翻为正面，暗藏者背面表现由 UI 层在返回 true 后自行 SetFace(false)。
    /// </summary>
    public bool DeployCovert(int playerId, string cardUid, string areaUid)
    {
        // 响应期间可以在对手的行动步骤拿到优先权，但不能在此时发起基础行动。
        if (!CanEnterBasicActionMask(playerId, out var reason))
        {
            GD.Print($"❌ [TurnManager] 玩家{playerId} 派遣暗藏被拒（回合 {TurnCount}，阶段 {CurrentPhase}，先手 {FirstPlayerId}，优先权 {PriorityPlayerId}）：{reason}");
            return false;
        }
        // 2.3 全局封锁校验：玩家被"未横置阿格斯IV"封锁时禁止秘密派遣（JC068）
        if (EE.IsDeployCovertBlocked(playerId))
        {
            GD.Print($"❌ [TurnManager] 玩家{playerId} 派遣暗藏被拒：对方未横置阿格斯IV封锁秘密派遣行动");
            return false;
        }
        // 2.5 规则校验：具有【公开】关键字的卡不可用于派遣暗藏行动
        var instance = _cardManager?.GetInstance(cardUid);
        if (instance == null)
        {
            GD.Print($"❌ [TurnManager] 派遣暗藏失败：找不到卡牌 {cardUid}");
            return false;
        }
        if (instance.HasPublicKeyword)
        {
            GD.Print($"❌ [TurnManager] 玩家{playerId} 派遣暗藏被拒：{instance.PlayerTemplate?.CardName} 具有【公开】关键字，不可进行暗藏行动");
            return false;
        }
        // 3. 次数校验
        if (!_playerManager.HasDeployCovertCharge(playerId))
        {
            GD.Print($"❌ [TurnManager] 玩家{playerId} 派遣暗藏次数已用尽");
            return false;
        }
        // 5. 类别校验：仅角色卡可派遣
        bool isChar = (instance.PlayerTemplate?.CategoryFlag & CardCategory.Character) != 0;
        if (!isChar)
        {
            GD.Print($"❌ [TurnManager] 派遣暗藏：仅角色卡可派遣（{instance.PlayerTemplate?.CardName}）");
            return false;
        }
        // 6. 落点校验：必须指定己方争夺区
        if (string.IsNullOrEmpty(areaUid))
        {
            GD.Print("❌ [TurnManager] 派遣暗藏：需指定己方争夺区");
            return false;
        }
        // 7. 费用校验（规则3：费用不足不消耗次数，保留蒙版重试）
        // 【XQ 批L·2026-11-04】基础 1 ＋ 持续规则加价（XQ025 监控探头「向其**所结附的地区**秘密派遣费用额外增加1」）。
        // 唯一口径＝`EffectEngine.DeployCovertExtraCost`（UI 侧 `DeployCovertEligibility` 共用同一方法，
        // 两处各算一份会造出"界面说能派、点下去说钱不够"）。
        int cost = System.Math.Max(0, 1 + (EE?.DeployCovertExtraCost(playerId, areaUid) ?? 0));
        if (_playerManager.GetAvailableMana(playerId) < cost)
        {
            GD.Print($"❌ [TurnManager] 派遣暗藏失败：费用不足（需 {cost}），卡牌退回手牌");
            return false;
        }
        if (!_playerManager.SpendMana(playerId, cost))
        {
            GD.Print("❌ [TurnManager] 派遣暗藏失败：费用支付失败，卡牌退回手牌");
            return false;
        }

        // 8. 以暗藏者（背面朝上）形式放入己方争夺区
        instance.SetCovert(true);   // 经状态中枢发 CovertChanged，供目标丢失总线捕获(规则③)
        _zoneManager.MoveToArea(instance, areaUid, playerId);

        // 9. 资产横置状态变化，通知 UI 刷新
        OnAssetsChanged?.Invoke();

        // 10. 扣减次数
        _playerManager.ConsumeDeployCovert(playerId);
        AppendPublicHistory(Script.Net.PublicHistoryKind.DeployCovert, playerId,
            targetText: HistoryAreaName(areaUid), resultText: "已派遣", paidMana: cost, faceDown: true,
            privateSeat: playerId, privateName: EffectDisplayText.CardNameOf(instance));

        GD.Print($"[TurnManager] ✅ 玩家{playerId} 派遣暗藏成功：{instance.PlayerTemplate?.CardName} → 地区 {areaUid}（回合 {TurnCount}，阶段 {CurrentPhase}，先手 {FirstPlayerId}，优先权 {PriorityPlayerId}）");
        OpenPriorityWindow($"玩家{playerId} 派遣暗藏完成");
        return true;
    }

    internal int QuotePlayCost(int playerId, CardInstance card, CardInstance target, bool freePlay,
        int extraDiscount, out int costModApplied)
    {
        var template = card.PlayerTemplate;
        costModApplied = freePlay ? 0 : EE.GetCostModification(playerId, card, template.CardName,
            template.Organization, attachmentHost: target);
        return freePlay ? 0 : System.Math.Max(0, template.Cost - costModApplied - extraDiscount);
    }

    internal int? QuoteTargetPayment(int playerId, CardInstance card, CardInstance target)
    {
        var template = card?.PlayerTemplate;
        if (template?.ExtraCost?.CounterDiscount != null || template?.ExtraCost?.Kind is not
            (ExtraCostKind.PayTargetCost or ExtraCostKind.ConditionalDiscount)) return null;
        if (!TryResolveExtraCost(template, card, playerId, target?.UID, null, null,
                out _, out _, out int added, out int reduction, out _, log: false)) return null;
        bool free = Script.Manager.SorceryFreeCastRule.IsFreeCast(playerId, template, _cardManager);
        return free ? 0 : QuotePlayCost(playerId, card, target, false, reduction, out _) + added;
    }

    internal int? QuoteMinimumPlayMana(int playerId, CardInstance card, CardInstance target = null)
    {
        var template = card.PlayerTemplate;
        var extra = template.ExtraCost;
        List<string> choices = null;
        if (ExtraCostAppliesNow(extra, card))
        {
            switch (extra.Kind)
            {
                case ExtraCostKind.RevealHandCards:
                    var hand = GetExtraCostRevealCandidates(playerId, card)
                        .Where(candidate => candidate.ControllerId == playerId).ToList();
                    choices = hand.Where(candidate => IsQualifiedRevealCard(template, candidate))
                        .Select(candidate => candidate.UID).ToList();
                    if (extra.Mandatory && choices.Count == 0 && hand.Count > 0) choices.Add(hand[0].UID);
                    break;
                case ExtraCostKind.SacrificeMany:
                    var victims = EE.GetSacrificeCandidates(card, extra.Sacrifice ?? new SacrificeCostSpec());
                    choices = (extra.SacrificeCount > 0 ? victims.Take(extra.SacrificeCount) : victims)
                        .Select(candidate => candidate.UID).ToList();
                    break;
                case ExtraCostKind.TapAnySubCategory:
                    choices = GetExtraCostTapCandidates(playerId, extra.TapSubCategory, extra.TapIncludesAttachments)
                        .Select(candidate => candidate.UID).ToList();
                    break;
                case ExtraCostKind.PayFixedMana when extra.Mandatory:
                    choices = new List<string> { card.UID };
                    break;
                case ExtraCostKind.DiscardColored when extra.Mandatory:
                    choices = GetExtraCostDiscardCandidates(playerId, card, extra.DiscardColor)
                        .Take(1).Select(candidate => candidate.UID).ToList();
                    break;
            }
        }
        if (!TryResolveExtraCost(template, card, playerId, target?.UID, null, choices,
                out _, out _, out int added, out int reduction, out _, log: false))
            return null;
        bool free = Script.Manager.SorceryFreeCastRule.IsFreeCast(playerId, template, _cardManager);
        int cost = QuotePlayCost(playerId, card, target, free, reduction, out _);
        if (extra?.CounterDiscount is { } counters)
        {
            int remaining = counters.SplitAmountAcrossCards ? counters.Amount : int.MaxValue;
            var allocation = new Dictionary<string, int>();
            foreach (var candidate in EE.GetCounterCostCandidates(card, counters))
            {
                int count = Math.Min(remaining, EE.GetMarkerCountOnCard(candidate, counters));
                if (count <= 0) continue;
                allocation[candidate.UID] = count;
                remaining -= count;
            }
            if (allocation.Count == 0 && !extra.CounterDiscountOptional) return null;
            if (allocation.Count > 0)
            {
                if (!EE.PayCounterCostAllocation(card, new EffectData { CounterCost = counters }, allocation,
                    out int counterDiscount, commit: false)) return null;
                if (!extra.CounterCostIsPaymentOnly) cost = Math.Max(0, cost - counterDiscount);
            }
        }
        return free ? 0 : cost + added;
    }

    internal Script.Net.SacrificeDiscountSnap QuoteSacrificeDiscount(int playerId, CardInstance card)
    {
        var template = card?.PlayerTemplate;
        if (card?.CurrentZone != CardZone.Hand || template?.CategoryFlag != CardCategory.Character ||
            template.ExtraCost is not { Kind: ExtraCostKind.SacrificeMany, SacrificeCount: 0, CounterDiscount: null } spec ||
            !ExtraCostAppliesNow(spec, card)) return null;
        int discount = spec.DiscountPerSacrifice > 0 ? spec.DiscountPerSacrifice : spec.DiscountEqualsSacrificeCount ? 1 : 0;
        if (discount <= 0) return null;
        int price = QuotePlayCost(playerId, card, null, false, 0, out _);
        if (price <= _playerManager.GetAvailableMana(playerId)) return null;
        var candidates = EE.GetSacrificeCandidates(card, spec.Sacrifice ?? new SacrificeCostSpec())
            .Where(victim => victim.ControllerId == playerId &&
                (CardManager.IsFaceUpAreaCharacter(victim) || victim.CurrentZone == CardZone.AttachedZone && !victim.IsCovert))
            .Select(victim => victim.UID).ToList();
        return candidates.Count == 0 ? null : new Script.Net.SacrificeDiscountSnap(price, discount, candidates);
    }

    /// <summary>资产区打出预检。未横置资产已计入可用费用，预先横置只把它的 1 点移到临时池。</summary>
    internal bool CheckAssetPlayPreparation(int playerId, CardInstance card, out string reason)
    {
        if (card?.CurrentZone != CardZone.AssetZone || card.ControllerId != playerId)
        {
            reason = "这张牌不在本方资产区";
            return false;
        }
        if (!CheckPlayCardGate(playerId, card.UID, out reason, out _)) return false;

        var template = card.PlayerTemplate;
        var kinds = template.GetAllowedTargets();
        bool requiresCard = kinds.Count > 0
            && kinds.All(kind => kind is not (TargetKind.None or TargetKind.Area or TargetKind.Player))
            && MultiTargetSlots.FindMultiTargetEffect(template, EffectTiming.OnSorceryCast) == null
            && MultiTargetSlots.FindModeEffect(template, EffectTiming.OnSorceryCast) == null;
        var targets = requiresCard
            ? _cardManager.GetAllInstances().Where(target => target != card && !target.IsDying
                && _cardManager.IsLegalPlayTarget(card, target)).ToArray()
            : new CardInstance[] { null };
        if (targets.Length == 0)
        {
            reason = "没有合法目标";
            return false;
        }

        // 需要玩家先填额外费用的卡继续走正式打出选择流程。
        // 这里处理能直接报价的打出，以及无需决策的动态折扣或按目标付费。
        var extra = template.ExtraCost;
        if (extra?.CounterDiscount != null || (ExtraCostAppliesNow(extra, card)
            && extra.Kind is not (ExtraCostKind.None or ExtraCostKind.DynamicDiscount or ExtraCostKind.PayTargetCost)))
            return true;

        bool freePlay = Script.Manager.SorceryFreeCastRule.IsFreeCast(playerId, template, _cardManager);
        int available = _playerManager.GetAvailableMana(playerId);
        foreach (var target in targets)
        {
            if (!TryResolveExtraCost(template, card, playerId, target?.UID, null, null,
                    out _, out _, out int extraMana, out int extraDiscount, out reason)) continue;
            int cost = QuotePlayCost(playerId, card, target, freePlay, extraDiscount, out _);
            if (freePlay || cost + extraMana <= available)
            {
                reason = null;
                return true;
            }
        }
        reason ??= $"费用不足（可用 {available} 点）";
        return false;
    }

    // ============================================================
    // 【2026-10-30 用户口径·双击横置取费（临时费用）】
    // 玩家**持有行动权**时可双击「资产 HOVER 面板」里的未横置卡（以及 JC115 这类"横置：你获得N"的附属），
    // 横置立即产费。费用到账后重新分配行动权，堆叠内容保持原样。
    // 与 `SpendMana` 的分工：`SpendMana` 是"支付时按需横置"，本方法是"先把费用攒进池，可跨动作用到步骤结束"。
    // ============================================================
    /// <summary>
    /// 双击横置取费：成功返回 true（已横置并产费）；失败返回 false 并写 <paramref name="error"/>。
    /// 门禁顺序＝对局未结束 → 卡存在 → 控制者是该玩家 → **持有行动权** → 未横置 → 该卡可"横置取费"。
    /// 可横置取费的卡：① 资产区的卡（规则 3.3，每张 1 点）；② "横置后只产出临时费用"的附属（JC115，产费数＝卡文数值）。
    /// </summary>
    public bool TryTapForTemporaryMana(int playerId, string cardUid, out string error, bool preparingAssetPlay = false)
    {
        error = null;
        if (_playerManager != null && _playerManager.IsGameOver) { error = "对局已结束"; return false; }
        if (IsAtomicLocked) { error = "正在等待结算或选择，不能横置取费"; return false; }

        var inst = _cardManager?.GetInstance(cardUid);
        if (inst == null) { error = $"卡不存在：{cardUid}"; return false; }
        if (inst.ControllerId != playerId) { error = "只能横置自己控制的卡"; return false; }
        if (PriorityPlayerId != playerId)
        {
            error = $"没有行动权（行动权在玩家{PriorityPlayerId}）";
            return false;
        }
        if (inst.IsTapped) { error = "该卡已横置，不能重复产费"; return false; }
        if (preparingAssetPlay && !CheckAssetPlayPreparation(playerId, inst, out error)) return false;

        int amount;
        if (inst.CurrentZone == CardZone.AssetZone) amount = 1;              // ① 资产：横置任一未横置资产 +1（规则 3.3）
        else amount = ActivateEligibility.GetTapTemporaryManaAmount(inst);   // ② JC115 一类附属：产费数＝卡文
        if (amount <= 0) { error = "该卡不能横置取费（横置产出的是其它效果）"; return false; }

        if (!_playerManager.TapCardForTemporaryMana(playerId, inst, amount))
        {
            error = "横置失败（控制者不符或已横置）";
            return false;
        }
        if (!preparingAssetPlay)
            AppendPublicHistory(Script.Net.PublicHistoryKind.TapForMana, playerId,
                IsPublicHistoryZone(inst) ? EffectDisplayText.CardNameOf(inst) : null, points: amount);
        // 资产横置状态变化 → 通知表现层刷新（联机侧另有快照下行；单机/本地联机靠本事件）
        NotifyAssetsChanged();
        GD.Print($"[TurnManager] ✅ 玩家{playerId} 双击横置取费：{inst.PlayerTemplate?.CardName ?? inst.UID} " +
                 $"+{amount} 临时费用");
        OpenPriorityWindow($"玩家{playerId} 横置取费完成");
        return true;
    }

    /// <summary>
    /// 【秘密计划·推进·2026-11-09 用户口径】推进＝**标准行动能力**。
    ///
    /// 用户口径逐条：
    ///  · "门禁上和建立资产/秘密派遣相同" ⇒ 行动阶段 + 有行动权（本方法前两条）；
    ///  · "发动推进能力需要支付1费用" ⇒ 支付 **1 点法力**（用户后续澄清：只付法力，**不占行动次数**）；
    ///  · "也一样不能被响应" ⇒ 推进**直接结算、不入堆叠**，对手没有响应窗口；
    ///  · "在卡上放置一个推进标志"；
    ///  · "推进秘密计划不需要展示卡" ⇒ 背面朝上也能推进，本方法**不看**朝向。
    ///
    /// 目标必须是「**本方秘社上的、卡面声明可推进的**计划附属」。
    /// 判"结附于秘社"用 `AttachedTo.CurrentZone == CouncilZone`——不能用 `ZoneDetailId`：
    /// 结附于秘社时 `ZoneDetailId` 是秘社所在地区（可能为空），推不出宿主是谁。
    /// </summary>
    /// <summary>
    /// 【2026-11-30·WM010 生产入口】「推进」的**唯一资格判定**。
    ///
    /// 为什么要抽出来：推进原先只有服务端方法（`AdvancePlan`）可调，UI/网络意图都无法到达；
    /// 补入口时必须保证"双击/行动列表亮不亮"与"服务端接不接受"是**同一份判据**，
    /// 否则就是用户报过的"点了没反应"。故 `AdvancePlan` 与 `LegalityProjection`（座位投影）都走本方法。
    ///
    /// 判据逐条（顺序即用户口径的门禁顺序）：阶段 → 行动权 → 原子操作 → 实例 → 操控者 → 已结附本方秘社
    /// → 卡面「可推进」→ 费用。**本方法只读、不打印**（投影会逐卡调用，打印会刷屏）。
    /// </summary>
    public bool CanAdvancePlan(int playerId, string cardUid, out string error)
    {
        error = null;
        if (!IsActionPhase()) { error = "只能在行动阶段推进计划"; return false; }
        // 【2026-12-03·S02】**步骤归属**：只查 `IsActionPhase()` 是不够的——它对 ActionFirst/ActionSecond
        // 都返回真，于是"对手的步骤里优先权恰好回到自己"（快速行动窗口期的真实组合）会被放行。
        // 推进是**标准行动能力**，只能在自己的行动步骤使用。
        if (!IsInOwnActionStep(playerId)) { error = $"当前不是玩家{playerId}的行动步骤"; return false; }
        if (PriorityPlayerId != playerId) { error = $"当前行动权在玩家{PriorityPlayerId}"; return false; }
        if (IsAtomicLocked) { error = "原子操作进行中（等当前结算/选择窗口结束后再推进）"; return false; }
        // 【2026-12-03·S02】**堆叠为空**：推进直接结算、不入堆叠、不可被响应 ⇒ 有任何待结算条目时
        // 都还没轮到"新的一次行动"。缺这条会表现为"结算中间还能推进计划"。
        if (_stackManager != null && !_stackManager.IsEmpty)
        { error = "堆叠未清空（等当前结算结束后再推进）"; return false; }
        var card = _cardManager?.GetInstance(cardUid);
        if (card == null) { error = $"未找到卡牌实例: {cardUid}"; return false; }
        return CanAdvancePlanOnCard(playerId, card, out error);
    }

    /// <summary>
    /// 【2026-11-30】只判"**这张实例**此刻能否由 playerId 推进"（＝ <see cref="CanAdvancePlan"/> 去掉
    /// 阶段/行动权/原子锁/实例查找这几条全局前提）。投影侧遍历自己的计划时复用同一串谓词。
    /// </summary>
    public bool CanAdvancePlanOnCard(int playerId, CardInstance card, out string error)
    {
        error = null;
        if (card == null) { error = "卡实例为空"; return false; }
        if (card.ControllerId != playerId) { error = "只能推进你自己控制的计划"; return false; }
        if (!(card.PlayerTemplate?.CanAdvance ?? false))
        { error = $"{card.PlayerTemplate?.CardName} 没有「可推进」"; return false; }
        if (!CardManager.IsFaceUpAreaCharacter(card))
        {
            var host = card.AttachedTo;
            if (card.CurrentZone != CardZone.AttachedZone || host?.CurrentZone != CardZone.CouncilZone
                || host.ControllerId != playerId)
            { error = "目标必须是本方正面角色或结附于本方秘社的计划"; return false; }
        }
        if (_playerManager == null || _playerManager.GetAvailableMana(playerId) < 1)
        { error = "费用不足（推进需支付 1 点费用）"; return false; }
        return true;
    }

    public bool AdvancePlan(int playerId, string cardUid, out string error)
    {
        if (!CanAdvancePlan(playerId, cardUid, out error))
        {
            GD.Print($"❌ [TurnManager] 玩家{playerId} 推进计划被拒：{error}");
            return false;
        }
        var card = _cardManager.GetInstance(cardUid);
        if (card == null) { error = $"未找到卡牌实例: {cardUid}"; return false; }   // 门禁与取实例之间可能被换掉
        // 6. 付费（用户口径：1 点法力，不占行动次数）。**先付费后放标志**：
        //    顺序反了会出现"费用不足但标志已放下"（花不出去的钱换来永久进度）。
        if (!_playerManager.SpendMana(playerId, 1))
        {
            error = "费用不足（推进需支付 1 点费用）";
            GD.Print($"❌ [TurnManager] 玩家{playerId} 推进计划费用不足");
            return false;
        }
        // 7. 放一个推进标志。**必须走 CardManager 收口**：
        //    `CardInstance.AddCounter` 只是直改 Counters 字典，**不广播 `OnMarkerPlaced`**；
        //    「达成推进 N 时」这类"标志变化即触发"的效果全靠这条事件，直改会让它们永远收不到。
        //    2026-11-10 用户裁定为 BUG（见 原语需求-WM.md §十二·12.2 / §十四·14.2）。
        card.Counters.TryGetValue("推进标志", out int prev);
        bool visible = IsPublicHistoryZone(card);
        _cardManager.AddCounter(card, "推进标志", 1, placementActorId: playerId);
        AppendPublicHistory(Script.Net.PublicHistoryKind.AdvancePlan, playerId,
            visible ? EffectDisplayText.CardNameOf(card) : null,
            resultText: visible ? $"推进标志 {prev} → {prev + 1}" : "已推进", paidMana: 1,
            faceDown: !visible, privateSeat: visible ? 0 : playerId,
            privateName: visible ? null : EffectDisplayText.CardNameOf(card));
        GD.Print($"[TurnManager] ✅ 玩家{playerId} 推进「{card.PlayerTemplate?.CardName}」→ 推进标志 {prev} → {prev + 1}");

        // 8. 推进标志数变化 → 重判持续/条件效果（如 BH005「每有一个推进标志就获得额外［白眼］」、
        //    以及"达成推进N时"这类状态触发）。与建立资产第 7 步同口径。
        EE?.ReevaluatePrereqs(playerId);
        OpenPriorityWindow($"玩家{playerId} 推进计划完成");
        return true;
    }

    /// <summary>
    /// 建立资产（基础行动）。完整流程：阶段/行动权校验 → 次数校验 →
    /// 经 ZoneManager 移动至资产区 → 扣减次数。（不耗费用）
    /// </summary>
    public bool EstablishAsset(int playerId, string cardUid)
    {
        if (!CanEnterBasicActionMask(playerId, out var reason))
        {
            GD.Print($"❌ [TurnManager] 玩家{playerId} 建立资产被拒（回合 {TurnCount}，阶段 {CurrentPhase}，先手 {FirstPlayerId}，优先权 {PriorityPlayerId}）：{reason}");
            return false;
        }
        // 3. 次数校验
        if (!_playerManager.HasEstablishAssetCharge(playerId))
        {
            GD.Print($"❌ [TurnManager] 玩家{playerId} 建立资产次数已用尽");
            return false;
        }
        // 4. 查找卡牌实例
        var instance = _cardManager?.GetInstance(cardUid);
        if (instance == null)
        {
            GD.Print($"❌ [TurnManager] 未找到卡牌实例: {cardUid}");
            return false;
        }

        // 4.1 【P3·非资产】规则文本："拥有非资产效果的卡不能被用于【建立资产】基础行动"。
        // 例外：可以通过其他效果变为资产（形态转换路径不经过本门禁）。
        // 【2026-12-04】判据收口到 `EstablishAssetEligibility`（客户端拖起资格用同一份，
        // 否则客户端"能拖、服务端拒"，玩家只看到一句"操作被拒绝"）。
        if (!EstablishAssetEligibility.IsEligible(instance))
        {
            GD.Print($"❌ [TurnManager] {instance.PlayerTemplate?.CardName} 具有【非资产】，不能用于建立资产基础行动");
            return false;
        }

        // 5. 进入资产区
        _zoneManager.MoveToAsset(instance, playerId);

        // 6. 扣减次数
        _playerManager.ConsumeEstablishAsset(playerId);
        AppendPublicHistory(Script.Net.PublicHistoryKind.EstablishAsset, playerId,
            IsPublicHistoryZone(instance) ? EffectDisplayText.CardNameOf(instance) : null, resultText: "已建立");

        // 7. 资产区忠诚变动 → 重判监听中的条件持续效果（D19-②，如 JC001「心心」→白眼）
        EE?.ReevaluatePrereqs(playerId);

        GD.Print($"[TurnManager] ✅ 玩家{playerId} 建立资产成功：{instance.PlayerTemplate?.CardName}");
        OpenPriorityWindow($"玩家{playerId} 建立资产完成");
        return true;
    }

    /// <summary>
    /// 【秘社批次】把**一张已有的卡实例**送回指定玩家的牌库（顶/底）。
    /// 与下方按 UID 的调试入口并存：效果动词（`MoveToZone{牌库底}` / `PutCardOnDeckTop`）手里已经有实例，
    /// 再经 `GetInstance(uid)` 绕一圈是**多余且脆弱**的（实例未必在 `CardManager` 的索引里，
    /// 查不到就会静默什么都不做——实测：MSJC010②③"把封印牌置于牌库底"变成"卡留在封印区、日志卡名为空"）。
    /// 故此处提供"以实例为准"的正式入口，`CardManager.GetInstance` 查不到时**不再阻断**。
    /// </summary>
    public void ReturnCardToDeck(CardInstance card, int playerId, bool toTop = false)
    {
        if (card == null) { GD.PrintErr("[TurnManager] ❌ ReturnCardToDeck: 卡实例为空"); return; }
        _zoneManager?.MoveToDeckBottom(card, playerId, toTop);
        GD.Print($"[TurnManager] ↩ {card.PlayerTemplate?.CardName}（{card.UID}）→ 玩家{playerId} 牌库{(toTop ? "顶" : "底")}");
    }

    /// <summary>
    /// 调试/测试辅助：将指定手牌卡退回牌库（不消耗行动权、不校验阶段）。
    /// 经 ZoneManager 统一移动，避免 UI 越权直调 ZoneManager.MoveToDeckBottom。
    /// 正常玩法不应调用；仅 PM 调试命令 / 测试场景使用。
    /// </summary>
    public void ReturnCardToDeck(int playerId, string cardUid, bool toTop = false)
    {
        var instance = _cardManager?.GetInstance(cardUid);
        if (instance == null)
        {
            GD.Print($"❌ [TurnManager] ReturnCardToDeck: 未找到卡牌实例 {cardUid}");
            return;
        }
        _zoneManager?.MoveToDeckBottom(instance, playerId, toTop);
        GD.Print($"[TurnManager] 调试：玩家{playerId} 卡牌 {instance.PlayerTemplate?.CardName} 退回牌库 (toTop={toTop})");
    }

    /// <summary>
    /// 判断给定阶段是否为行动阶段
    /// </summary>
    public bool IsActionPhase()
    {
        return CurrentPhase == TurnPhase.ActionFirst || CurrentPhase == TurnPhase.ActionSecond;
    }

    /// <summary>
    /// 计算"优先获得行动权的玩家"（永远存在一个优先玩家）：
    /// - 先手玩家(FirstPlayerId)在除后手行动步骤(ActionSecond)外的所有步骤优先；
    /// - 后手行动步骤(ActionSecond)内，优先玩家让位给后手玩家。
    /// 即：P1 先手时 ActionSecond → P2 优先，其余 → P1 优先；
    ///     P1 后手时 ActionSecond → P1 优先，其余 → P2 优先。
    /// 优先权分配（出牌入堆叠 / 结算后）均归此玩家，与谁打出无关。
    /// </summary>
    public int GetPriorityPlayer()
    {
        // 【第0回合】调度步骤不涉及优先权转换：无人持有行动权（PriorityPlayerId = 0）
        if (CurrentPhase == TurnPhase.Mulligan) return 0;
        // ActionSecond 内优先玩家为"后手"（即非先手方）
        if (CurrentPhase == TurnPhase.ActionSecond)
            return FirstPlayerId == 1 ? 2 : 1;
        // 其余所有步骤（含 StartPrepare/StartDraw/ActionFirst/Combat*/End* 等）均先手玩家优先
        return FirstPlayerId;
    }

    /// <summary>
    /// 【MVC 收口】按当前先后手刷新【争夺区 + 手牌区】所有卡牌的显示用能力值（含先手加成）。
    /// 原逻辑散落在 Arena.ApplyFirstStrike / Arena.RefreshAllHandStats（View 直接写 Model 的
    /// CurrentXxx 字段，违反 MVC），现上收至 Controller：规则只属于 Controller，
    /// View 只读取 CardInstance.CurrentXxx 并刷新自身。
    /// 调用时机：先后手切换（OnPriorityChanged/OnTurnStarted）、卡移动、手牌变化时。
    /// </summary>
    public void RefreshFirstStrikeStats()
    {
        if (_zoneManager == null) return;
        foreach (var inst in _zoneManager.GetZoneCards(CardZone.AreaZone, 0))
        {
            bool isFirst = FirstPlayerId == inst.ControllerId;
            inst.ResetToBaseValues(isFirstPlayer: isFirst);
        }
        // 【P1】附属区一并重算：附属同样参与地区能力统计（AreaStatsCalculator.IsStatParticipant 含附属），
        // 原实现只刷争夺区/手牌 → 附属的印刷先手值（如 JC035 FSI=1、JC120 FSP=1、JC121 FSS=2）从未生效，
        // 且 AreaStatsCalculator 改读实例 Current*（P1）后必须保证附属的 Current* 也被正确重算。
        foreach (var inst in _zoneManager.GetZoneCards(CardZone.AttachedZone, 0))
        {
            bool isFirst = FirstPlayerId == inst.ControllerId;
            inst.ResetToBaseValues(isFirstPlayer: isFirst);
        }
        // 手牌区同样受先手加成影响（先手玩家手牌能力值更高），一并重算，消除 View 写 Model
        for (int p = 1; p <= 2; p++)
        {
            bool isFirst = FirstPlayerId == p;
            foreach (var inst in _zoneManager.GetZoneCards(CardZone.Hand, p))
                inst.ResetToBaseValues(isFirstPlayer: isFirst);
        }
        // 通知 UI 先手加成已重算，由其统一刷新先手角标（View 不再在渲染时反向驱动 Controller）
        OnFirstStrikeRecalculated?.Invoke();
    }

    /// <summary>返回当前所有在场卡实例（争夺区 + 手牌 + 分数区），供 UI 统一刷新先手角标等展示。</summary>
    public IEnumerable<CardInstance> GetAllCardsInPlay()
    {
        if (_zoneManager == null) yield break;
        foreach (var z in new[] { CardZone.AreaZone, CardZone.Hand, CardZone.ScoreZone })
        {
            for (int p = 1; p <= 2; p++)
            {
                foreach (var inst in _zoneManager.GetZoneCards(z, p))
                    if (inst != null) yield return inst;
            }
        }
    }

    /// <summary>
    /// 【MVC 收口】基础行动蒙版准入的规则门禁（原 Arena.CanEnterActionMask 在 View 中重复判断）。
    /// 规则：①堆叠必须为空（基础行动不可在响应窗口/堆叠有内容时进行）；
    ///       ②当前步骤优先获得行动权的玩家必须是该 playerId；
    ///       ③仅限"自己的行动步骤"（先手→ActionFirst，后手→ActionSecond）。
    /// UI 只调用本方法决定"是否显示蒙版按钮"，不再自行判规则。
    /// 注：此门禁针对"基础行动（暗藏/资产）"，与 PlayCard（允许堆叠非空时入栈）语义不同，二者不可混用。
    /// </summary>
    public bool CanEnterBasicActionMask(int playerId) => CanEnterBasicActionMask(playerId, out _);

    /// <summary>
    /// 同上，但把"为什么不能"写成**可直接展示给玩家**的中文原因（`reason` 为 null ⇒ 可以通过）。
    ///
    /// 【2026-12-04·用户口径】建立资产 / 派遣暗藏这两个按钮被拦时必须给提示，且文案与
    /// **卡牌拦截**（`CheckPlayCardGate` → `LastPlayDenyReason`）同一套说法：
    /// 「现在没有行动权（当前行动权在玩家X）」「现在不是你的行动步骤（当前阶段：先手行动步骤）」。
    /// 所以原因文本**只写在这一处**，客户端按钮与卡牌拦截共用同一批字符串，不再各写一份。
    /// </summary>
    public bool CanEnterBasicActionMask(int playerId, out string reason)
    {
        reason = null;
        // 游戏已结束：拒绝一切基础行动（暗藏/资产）
        if (_playerManager != null && _playerManager.IsGameOver)
        {
            reason = "对局已经结束，不能再进行基础行动";
            return false;
        }
        if (IsAtomicLocked)
        {
            reason = "正在等待结算或选择，不能进行基础行动";
            return false;
        }

        // ① 堆叠必须为空
        if (_stackManager != null && !_stackManager.IsEmpty)
        {
            reason = "正在结算其它操作（堆叠非空），请稍候";
            return false;
        }
        // ② 当前实际持有优先权者必须是该玩家（用 PriorityPlayerId，与 PlayCard/RevealCovert 统一；
        //    步骤归属判断见 ③，仍由 GetPriorityPlayer() 派生 FirstPlayerId，二者分工不同不可混用）
        if (PriorityPlayerId != playerId)
        {
            reason = $"现在没有行动权（当前行动权在玩家{PriorityPlayerId}）";
            return false;
        }
        // ③ 仅限自己的行动步骤
        bool inMyActionStep = IsInOwnActionStep(playerId);
        if (!inMyActionStep) reason = $"现在不是你的行动步骤（当前阶段：{PhaseName(CurrentPhase)}）";
        return inMyActionStep;
    }

    // ============================================================
    // 阶段流转（自动推进）
    // ============================================================

    /// <summary>
    /// 进入指定阶段（内部阶段流转统一入口；亦供测试/联机快照恢复直接设置阶段）。
    /// </summary>
    public void EnterPhase(TurnPhase phase)
    {
        // 【P3·K19】临时费用（JC115）：**任意步骤结束时消失**——实现上＝每次阶段流转（＝上一步骤结束）时清空双方临时费用。
        // 口径见 §7.4b A26（六个步骤：先手/后手/预对抗/调查对抗/战斗对抗/势力对抗）。
        PlayerManagerRef?.ClearAllTemporaryMana();

        _autoAdvanceWaitingForSettlement = false;
        CurrentPhase = phase;
        if (phase is TurnPhase.ActionFirst or TurnPhase.ActionSecond or TurnPhase.PreCombat
            or TurnPhase.CombatInvestigation or TurnPhase.CombatStrength or TurnPhase.CombatPower
            or TurnPhase.EndCleanup)
            AppendPublicHistory(Script.Net.PublicHistoryKind.Phase);
        if (VerboseSteps) GD.Print($"--- [TurnManager] 进入阶段: {phase} ---");
        OnPhaseChanged?.Invoke(phase);

        switch (phase)
        {
            case TurnPhase.StartReset:  DoReset(); break;
            case TurnPhase.StartPrepare: DoPrepare(); break;
            case TurnPhase.StartDraw:   DoDraw(); break;
            case TurnPhase.ActionFirst: DoActionFirst(); break;
            case TurnPhase.ActionSecond: DoActionSecond(); break;
            case TurnPhase.PreCombat: DoPreCombat(); break;
            case TurnPhase.CombatInvestigation: DoCombatInvestigation(); break;
            case TurnPhase.CombatStrength: DoCombatStrength(); break;
            case TurnPhase.CombatPower: DoCombatPower(); break;
            case TurnPhase.EndCleanup:  DoCleanup(); break;
            case TurnPhase.EndRecover:  DoRecover(); break;
            case TurnPhase.EndPassTurn: DoPassTurn(); break;
        }
    }

    /// <summary>
    /// 【PM 调试·`jumpto`】直接跳转到指定步骤：**不结算中间经过的步骤**——不逐个 `EnterPhase`，
    /// 因此中间步骤的触发/效果**一律不结算**；只进入目标步骤并执行它**正常的步骤进入逻辑**
    /// （目标步骤照常结算、后续流程照常推进，与自然流程一致）。
    ///
    /// 细节：
    ///  · 对抗类步骤（调查/战斗/势力）：先确保"地区游标快照"已建立（`BeginCombatPhase`），
    ///    并把游标指向 `areaNo`（1-based，缺省 1）；无任何地区 → 拒绝（返回 false）。
    ///  · `PreCombat`（对抗前优先权窗口）：同样确保地区游标已建立（机动触发需要"当前对抗地区"）。
    ///  · 免让过步骤（重置/恢复）：进入后由既有的 `TryAutoAdvance` 正常推进（例如恢复步骤照常做手牌上限结算）。
    ///  · 拒绝的情形：游戏已结束 / 原子操作进行中（结算未完，跳转会把状态机撕开）/ 调度步骤（需正常开局流程）/
    ///    堆叠非空（仅告警，不阻塞——留在堆叠上的条目会按正常让过流程结算）。
    /// </summary>
    public bool JumpToPhase(TurnPhase phase, int areaNo, out string error)
    {
        error = null;
        if (_playerManager != null && _playerManager.IsGameOver) { error = "游戏已结束"; return false; }
        if (IsAtomicLocked) { error = "原子操作进行中（请等当前结算/选择窗口结束后再跳转）"; return false; }
        if (phase == TurnPhase.Mulligan) { error = "调度步骤请用正常开局流程（BeginMulligan）"; return false; }

        // 对抗类（含"对抗前优先权窗口"）：确保地区游标快照存在，并按需定位到 areaNo。
        if (phase is TurnPhase.PreCombat or TurnPhase.CombatInvestigation or TurnPhase.CombatStrength or TurnPhase.CombatPower)
        {
            if (_combatAreaUids == null || _combatAreaUids.Count == 0) BeginCombatPhase();
            if (_combatAreaUids.Count == 0) { error = "当前没有任何地区，无法跳到对抗步骤"; return false; }
            if (phase != TurnPhase.PreCombat)
            {
                int want = areaNo <= 0 ? 1 : areaNo;
                if (want > _combatAreaUids.Count)
                {
                    error = $"地区{areaNo} 不存在（当前共 {_combatAreaUids.Count} 个地区）";
                    return false;
                }
                _combatAreaIndex = want - 1;
                GD.Print($"🪄 [PM jumpto] 对抗地区游标 → 地区{want}（UID={_combatAreaUids[_combatAreaIndex]}）");
            }
            else
            {
                _combatAreaIndex = 0;
            }
        }

        int stackCount = _stackManager?.Entries.Count ?? 0;
        if (stackCount > 0)
            GD.Print($"⚠️ [PM jumpto] 堆叠非空（{stackCount} 项）：跳转不结算中间步骤，堆叠上的条目仍按正常让过流程结算");

        GD.Print($"🪄 [PM jumpto] {CurrentPhase} → {phase}（中间步骤一律不结算，直接进入目标步骤）");
        ResetPassWindow();     // 目标步骤从"双方均未让过"的干净节拍开始
        EnterPhase(phase);     // 执行目标步骤的正常进入逻辑（该步骤照常可结算）
        return true;
    }

    internal string PreviewPassDestination(int seat)
    {
        if (seat != PriorityPlayerId || seat is not (1 or 2) || IsAtomicLocked ||
            _passedPlayers.Contains(seat) ||
            _stackManager?.IsEmpty == false || _playerManager?.IsGameOver == true) return null;

        if (CurrentPhase == TurnPhase.PreCombat || IsCombatPhase(CurrentPhase))
        {
            var next = FindNextContest();
            if (next.StepIndex < 0) return GetPhaseDisplayName(next.Phase);
            int number = _areaManager?.GetSlotIndex(_combatAreaUids[next.AreaIndex]) ?? 0;
            return GetPhaseDisplayName(next.Phase, number > 0 ? number : next.AreaIndex + 1)
                + (next.RepeatsPower ? "（追加）" : "");
        }
        // 不能调用 BeginCombatPhase，它会修改地区游标。
        TurnPhase? phase = CurrentPhase switch
        {
            TurnPhase.StartReset => TurnPhase.StartPrepare,
            TurnPhase.StartPrepare => TurnPhase.StartDraw,
            TurnPhase.StartDraw => TurnPhase.ActionFirst,
            TurnPhase.ActionFirst => TurnPhase.ActionSecond,
            TurnPhase.ActionSecond => _combatManager?.GetOrderedAreaUids()?.Count > 0
                ? TurnPhase.PreCombat : TurnPhase.EndCleanup,
            TurnPhase.EndCleanup => TurnPhase.EndRecover,
            TurnPhase.EndRecover when RecoverCanLeave() => TurnPhase.EndPassTurn,
            _ => null
        };
        return phase.HasValue ? GetPhaseDisplayName(phase.Value) : null;
    }

    private void AdvancePhase()
    {
        TurnPhase nextPhase;
        switch (CurrentPhase)
        {
            // 第0回合（调度）→ 第1回合重置步骤（兜底：正常路径由 BeginMulliganAsync 直接 StartGame）
            case TurnPhase.Mulligan:     nextPhase = TurnPhase.StartReset; break;
            case TurnPhase.StartReset:   nextPhase = TurnPhase.StartPrepare; break;
            case TurnPhase.StartPrepare: nextPhase = TurnPhase.StartDraw; break;
            case TurnPhase.StartDraw:    nextPhase = TurnPhase.ActionFirst; break;
            case TurnPhase.ActionFirst:  nextPhase = TurnPhase.ActionSecond; break;

            // 进入对抗阶段：建立地区游标快照，先进入"对抗前优先权窗口"等待双方让过，再开始地区1的调查对抗；无地区则整个对抗阶段跳过
            case TurnPhase.ActionSecond:
                BeginCombatPhase();
                nextPhase = _combatAreaUids.Count > 0 ? TurnPhase.PreCombat : TurnPhase.EndCleanup;
                break;

            case TurnPhase.PreCombat:
            case TurnPhase.CombatInvestigation:
            case TurnPhase.CombatStrength:
            case TurnPhase.CombatPower:
                var nextContest = FindNextContest(logSkippedSteps: true);
                if (nextContest.RepeatsPower)
                {
                    MarkExtraPowerContestLaunched(CurrentCombatAreaUid);
                    if (VerboseSteps)
                        GD.Print($"🔰 [TurnManager] 地区{CurrentCombatAreaNo} 触发『额外进行一次势力对抗』");
                }
                _combatAreaIndex = nextContest.AreaIndex;
                nextPhase = nextContest.Phase;
                break;

            case TurnPhase.EndCleanup: nextPhase = TurnPhase.EndRecover; break;
            case TurnPhase.EndRecover: nextPhase = TurnPhase.EndPassTurn; break;
            default: nextPhase = CurrentPhase; break;
        }

        GD.Print($"⏩ [TurnManager] 阶段推进: {CurrentPhase} -> {nextPhase}");
        EnterPhase(nextPhase);
    }

    /// <summary>
    /// 进入对抗阶段前建立地区游标快照（按地区编号从小到大）。
    /// 结算过程中地区可能被赢取移除，用快照保证"本回合参与对抗的地区集合"稳定。
    /// </summary>
    private void BeginCombatPhase()
    {
        _combatAreaUids = _combatManager?.GetOrderedAreaUids() ?? new System.Collections.Generic.List<string>();
        _combatAreaIndex = 0;
        GD.Print($"🔰 [TurnManager] 对抗阶段开始，共 {_combatAreaUids.Count} 个地区，依次结算 调查→战斗→势力");
    }

    // ============================================================
    // 各阶段具体逻辑
    // ============================================================

    /// <summary>
    /// 清除旧的让过记录，并通知本步骤的优先玩家取得行动权。
    /// </summary>
    internal void OpenPriorityWindow(string reason)
    {
        ResetPriorityWindow();
        GD.Print($"⏳ [TurnManager] {reason}，优先权归玩家{PriorityPlayerId}");
        OnPriorityChanged?.Invoke(PriorityPlayerId);
    }

    /// <summary>新步骤总是从新的让过窗口开始。</summary>
    private void BeginStepPriority(string stepName)
    {
        ResetPriorityWindow();
        if (VerboseSteps) GD.Print($"【{stepName}】行动权: 玩家{PriorityPlayerId}");
        OnPriorityChanged?.Invoke(PriorityPlayerId);
    }

    internal async System.Threading.Tasks.Task<bool> ResolveEffectBattleAsync(string areaUid)
    {
        int slot = _areaManager?.GetSlotIndex(areaUid) ?? 0;
        if (slot <= 0 || _combatManager?.InputGateway == null) return false;
        await _combatManager.ResolveAreaCombatAsync(CombatManager.CombatType.Strength, areaUid, slot);
        return true;
    }

    private void DoReset()
        => _ = RunResetAsync();

    private async System.Threading.Tasks.Task RunResetAsync()
    {
        if (VerboseSteps) GD.Print("【重置步骤】先恢复资产，再重置其他区域的卡牌");
        BeginAtomicSection();
        try
        {
            if (_cardManager != null) await _cardManager.UntapAll();
            _cardManager?.ResetAllAbilityUsesThisTurn();
            AreaManagerRef?.ResetPowerMarkRemovedThisTurn();
            OnAssetsChanged?.Invoke();
        }
        finally
        {
            ReleaseAtomicAndFlushTriggers();
        }
        // 步骤开始：当前优先玩家获得优先权（免让过：若堆叠为空则立即推进，不等让过）
        BeginStepPriority("重置步骤");
        TryAutoAdvance();
    }

    private void DoPrepare()
    {
        if (VerboseSteps) GD.Print("【准备步骤】广播 OnTurnStarted（双方准备阶段触发点）");
        // 准备阶段为双方共有步骤：不归属单一回合玩家（-1），由每张卡的 EffectData 按各自控制者判定"对手"。
        // 【2026-10 用户口径·MSJC016 修正】秘社的"触发：在第一个回合的准备步骤开始时磨三张"
        // （`CouncilTemplate.TurnStartEffectList`）**不再在此直接结算**——用户原文："MSJC016 触发效果是
        // 第一个准备步骤触发，**需要入堆叠**，现在没有入堆叠直接结算了"。
        // 现改为：`OnTurnStarted` 广播时由 `TriggerRegistry.CollectCouncilTurnStartTriggers` 把秘社触发
        // **合成 `StackEffectInstance` 并入同一批收集结果** ⇒ 与普通触发走完全相同的管线
        // （触发排序窗口 → 玩家确认 → 入堆叠 → 双方让过 → `ResolveStackTop` 结算），
        // 于是玩家得到响应窗口，而不是"事件发生即静默磨牌"。
        // 一次性（"在**第一个**回合"）由 `registry.ShouldCollectCouncilTurnStart`（＝`TurnCount == 1`）把关；
        // 时机必须发生在**发完起手之后**（否则磨掉的是未发完的牌库顶，与正式局不一致），
        // 故仍放在这里而不是 `GameInitializer.ApplyCouncilOpeningEffects`。
        // 【2026-11·JC024】准备步骤**最开始**先兑现"下个准备步骤直接现身"的登记：
        // 用户口径"在下回合准备阶段开始时直接将 JC024 现身，**不进入堆叠**"——
        // 故这里是**直接执行**（`CardManager.RevealCard`），不是"兑现成一条触发"。
        // 放在 `OnTurnStarted` 广播**之前**：此刻卡已正面，随后同一准备步骤内的
        // "准备步骤触发"看到的就是它应该呈现的状态（与"回合结束效果失效"类时点同为自动清理）。
        EE?.ProcessNextTurnReveals(TurnCount);
        _triggerEmitPoints?.OnTurnStarted();
        // 步骤开始：当前优先玩家获得优先权，等待双方连续让过推进
        // 修复 A：OnTurnStarted 可能让 JC035 等触发同步入栈，若堆叠非空则保留堆叠结算流程设定的行动权，
        // 不再无条件覆盖（否则触发链搅乱 PriorityPlayerId，后续让过全部报错）。
        BeginStepPriority("准备步骤");
    }

    private void DoDraw() => _ = RunDrawStepAsync();

    private async System.Threading.Tasks.Task RunDrawStepAsync()
    {
        int generation = EE?.SettlementGeneration ?? -1;
        bool CurrentMatch() => generation == (EE?.SettlementGeneration ?? -1);
        if (VerboseSteps) GD.Print("【抓牌步骤】双方各抽1张");
        // 复用 DrawCardsForPlayer，确保抽牌经 CardManager.MoveCardToHand → ZoneManager 维护手牌列表与 CurrentZone，
        // 避免直接调 DeckManager.DrawPlayerX 导致手牌数据列表与实际不一致。
        // 【2026-10-27·规则 15.6】**双方各抓 1 张是一个判定单元**：包成一个抓牌批次，
        // 让"双方同时抓不到牌"能按总分比（分数高者胜、同分平局），而不是先抓的一方一失败就收场。
        bool atomic = HasDrawReplacementChoice(1, 1) || HasDrawReplacementChoice(2, 1);
        if (atomic) BeginAtomicSection();
        try
        {
            _playerManager?.BeginDrawBatch();
            await DrawCardsForPlayerAsync(1, 1);
            if (CurrentMatch()) await DrawCardsForPlayerAsync(2, 1);
        }
        catch (System.Exception ex)
        {
            GD.PrintErr($"【抓牌步骤】抽牌过程异常: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (CurrentMatch())
            {
                _playerManager?.EndDrawBatch();   // 同批抓牌失败统一判定
                if (atomic && CurrentMatch()) ReleaseAtomicAndFlushTriggers();
            }
        }
        if (!CurrentMatch()) return;
        // 已因抓牌失败结束对局 ⇒ 不再推进步骤（15.7：动作一律被拒）
        if (_playerManager != null && _playerManager.IsGameOver) return;
        // 步骤开始：当前优先玩家获得优先权，等待双方连续让过推进
        BeginStepPriority("抓牌步骤");
    }

    private void DoActionFirst()
    {
        BeginStepPriority("先手行动");   // ActionFirst 内先手玩家优先
    }

    private void DoActionSecond()
    {
        BeginStepPriority("后手行动");   // ActionSecond 内后手玩家优先
    }

    /// <summary>
    /// 对抗前优先权窗口（规则对接待补 D14 的"对抗前让过"）：整个回合仅在 ActionSecond 之后进行一次，
    /// 当前优先玩家获得行动权，双方玩家连续让过后经 AdvancePhase 推进到 CombatInvestigation
    /// 才真正开始地区1的调查对抗。后续地区（地区2、地区3...）不再重复 PreCombat（BUG 修复：原每地区一次共三次）。
    /// 机动触发（ManeuverTrigger，如 JC014）仅在此次 PreCombat 内收集一次，由 GetOtherCombatAreaUids 提供全部地区作为候选目标。
    /// </summary>
    private void DoPreCombat()
    {
        if (VerboseSteps) GD.Print("【对抗前优先权窗口】进入对抗阶段前（整回合仅一次）：优先玩家获得行动权，双方让过才开始首个地区调查对抗");
        BeginStepPriority("对抗前优先权窗口");

        // 对抗前触发窗口（标准触发流程）：通过 CollectManeuverTriggers 走
        // 新系统 EffectDataList(ManeuverTrigger) 收集 -> RunTriggerPhase -> 选目标地区 -> PushTriggerToStack，
        // 再回到优先权窗口等待结算。JC014/JC015 公路骑士/驱魔人等"机动触发"在此以 ManeuverTrigger 挂入堆叠。
        if (VerboseSteps) GD.Print("【对抗前优先权窗口】广播 ManeuverTrigger 事件，由 TriggerRegistry 收集机动触发（ManeuverTrigger）并入堆叠，等待结算");
        // 窗口类系统事件：无单一引发玩家（TriggeringPlayerId 保持 NoPlayer=-1）；
        // TargetAreaId 带上当前对抗地区，供机动触发推导"其他可移动地区"
        _gameEventBus?.Emit(Script.Data.Effects.GameEvent.ManeuverTrigger,
            new Script.Data.Effects.TriggerContext { TargetAreaId = CurrentCombatAreaUid });
    }

    /// <summary>
    /// <summary>
    /// 供触发收集器/机动目标选择调用：返回与 currentAreaUid 不同的**所有**对抗地区列表（"其他可移动地区"）。
    /// 机动是取目标效果，玩家需从其中选择一处。仅剩一个地区时返回空列表（无可移动目标，触发应被过滤）。
    /// 取"全部已注册地区"（_combatAreaUids），而非仅"当前有卡在场的地区"，否则空地区无法作为移动目标。
    /// </summary>
    public List<string> GetOtherCombatAreaUids(string currentAreaUid)
    {
        var areas = (_combatAreaUids != null && _combatAreaUids.Count > 0)
            ? _combatAreaUids
            : (_zoneManager != null ? _zoneManager.GetAllAreaSlotUids() : null);
        var result = new List<string>();
        if (areas == null) return result;
        foreach (var a in areas)
        {
            if (!string.IsNullOrEmpty(a) && a != currentAreaUid) result.Add(a);
        }
        return result;
    }

    private void DoCombatInvestigation()
        => ResolveCurrentAreaCombat(CombatManager.CombatType.Investigation, "调查步骤");

    private void DoCombatStrength()
        => ResolveCurrentAreaCombat(CombatManager.CombatType.Strength, "战斗步骤");

    private void DoCombatPower()
        => ResolveCurrentAreaCombat(CombatManager.CombatType.Power, "势力步骤");

    /// <summary>【P3·K18】指定地区在指定对抗上是否被"略过对抗"静止规则跳过（JC098「本地区略过调查对抗步骤」）。
    /// 对抗名映射：Investigation→"调查" / Strength→"战斗" / Power→"势力"（与 `StaticEffect.Param` 同一套写法）。
    /// 单一判定入口：结算路径（`ResolveCurrentAreaCombat`）与 UI/候选侧共用，避免两处口径漂移。</summary>
    public bool IsAreaCombatSkipped(CombatManager.CombatType type, string areaUid)
        => EE?.AreaSkipsCombat(areaUid, CombatRuleName(type)) == true;

    /// <summary>对抗类型 → 卡文/静止规则里的对抗名（"调查"/"战斗"/"势力"）。</summary>
    public static string CombatRuleName(CombatManager.CombatType type) => type switch
    {
        CombatManager.CombatType.Investigation => "调查",
        CombatManager.CombatType.Strength => "战斗",
        CombatManager.CombatType.Power => "势力",
        _ => "",
    };

    /// <summary>对抗步骤序号（0=调查 / 1=战斗 / 2=势力）→ （对抗类型, 阶段, 卡文对抗名）。</summary>
    private static (CombatManager.CombatType Type, TurnPhase Phase, string Name) CombatStepAt(int index) => index switch
    {
        0 => (CombatManager.CombatType.Investigation, TurnPhase.CombatInvestigation, "调查"),
        1 => (CombatManager.CombatType.Strength, TurnPhase.CombatStrength, "战斗"),
        _ => (CombatManager.CombatType.Power, TurnPhase.CombatPower, "势力"),
    };

    /// <summary>
    /// 【2026-10 用户口径·JC098"跳过的步骤在流程里直接不存在"】从 `fromStep`（0=调查 1=战斗 2=势力）
    /// 起，取**当前地区第一个未被『略过对抗』规则跳过的对抗步骤**；该地区剩余步骤全被跳过 ⇒
    /// 推进地区游标继续找；所有地区都没有可结算的对抗步骤 ⇒ `EndCleanup`。
    ///
    /// 与旧口径（"进入步骤但不结算对抗、仍给让过窗口"）的区别（用户原文）："**需要跳过调查对抗步骤，
    /// 不是调查对抗这件事，相当于流程里直接没有这个步骤**"——例：JC098 在 1 地区 ⇒ 机动轮后**直接进入**
    /// 1 地区战斗步骤；JC098 在 2 地区 ⇒ 1 地区势力步骤后**直接进入** 2 地区战斗步骤。
    /// 因此被跳过的步骤**不 `EnterPhase`**：不分配行动权、不开让过窗口、UI 直接显示下一步骤。
    ///
    /// 判定入口＝`IsAreaCombatSkipped`（`EffectEngine.AreaSkipsCombat`，按卡**当前**所在地实时匹配，
    /// 静态 `StaticKind.SkipAreaCombat` 与"本回合略过"（JC118）共用同一份判定）。
    /// </summary>
    private (int AreaIndex, int StepIndex, TurnPhase Phase, bool RepeatsPower) FindNextContest(bool logSkippedSteps = false)
    {
        int areaIndex = _combatAreaIndex;
        int fromStep = CurrentPhase switch
        {
            TurnPhase.PreCombat => 0,
            TurnPhase.CombatInvestigation => 1,
            TurnPhase.CombatStrength => 2,
            TurnPhase.CombatPower => 0,
            _ => -1,
        };
        if (fromStep < 0) return (areaIndex, -1, TurnPhase.EndCleanup, false);

        if (CurrentPhase == TurnPhase.CombatPower)
        {
            // 每个追加来源各提供一次势力对抗，追加用完后才推进地区。
            string areaUid = CurrentCombatAreaUid;
            if (!string.IsNullOrEmpty(areaUid)
                && (EE?.AreaExtraPowerContestCount(areaUid) ?? 0) > _extraPowerDoneAreas.GetValueOrDefault(areaUid))
                return (areaIndex, 2, TurnPhase.CombatPower, true);
            areaIndex++;
        }

        for (; areaIndex >= 0 && areaIndex < _combatAreaUids.Count; areaIndex++, fromStep = 0)
        {
            string areaUid = _combatAreaUids[areaIndex];
            if (string.IsNullOrEmpty(areaUid)) break;
            for (int i = fromStep; i < 3; i++)
            {
                var step = CombatStepAt(i);
                if (!IsAreaCombatSkipped(step.Type, areaUid)) return (areaIndex, i, step.Phase, false);
                if (logSkippedSteps)
                    GD.Print($"⏭ [TurnManager] 地区{_areaManager?.GetSlotIndex(areaUid) ?? areaIndex + 1} 的{step.Name}步骤被『略过对抗』跳过");
            }
        }
        return (areaIndex, -1, TurnPhase.EndCleanup, false);
    }

    /// <summary>堆叠为空时，双方连续让过所进入的对抗是否双方属性均为零。</summary>
    private bool NextContestHasNoAttributes()
    {
        if (_stackManager?.IsEmpty == false || _zoneManager == null
            || (CurrentPhase != TurnPhase.PreCombat && !IsCombatPhase(CurrentPhase)))
            return false;

        var next = FindNextContest();
        if (next.StepIndex < 0) return false;

        string areaUid = _combatAreaUids[next.AreaIndex];
        var type = CombatStepAt(next.StepIndex).Type;
        return AreaStatsCalculator.SumPlayerValue(_zoneManager, PlayerManagerRef, areaUid, 1, type) == 0
            && AreaStatsCalculator.SumPlayerValue(_zoneManager, PlayerManagerRef, areaUid, 2, type) == 0;
    }

    /// <summary>当前座位是否可让过下一场对抗，包含己方可付费现身后的潜在贡献。</summary>
    internal bool? ShouldPassBeforeNextContest(int seat)
    {
        if (_stackManager?.IsEmpty == false || _zoneManager == null
            || (CurrentPhase != TurnPhase.PreCombat && !IsCombatPhase(CurrentPhase))) return null;
        var next = FindNextContest();
        if (next.StepIndex < 0) return null;
        string areaUid = _combatAreaUids[next.AreaIndex];
        var type = CombatStepAt(next.StepIndex).Type;
        if (AreaStatsCalculator.SumPlayerValue(_zoneManager, PlayerManagerRef, areaUid, seat, type) > 0)
            return false;
        foreach (var card in _zoneManager.GetAllCardsInAreaIncludingAttached(areaUid))
            if (card.ControllerId == seat && CanAffordPaidReveal(seat, card)
                && EE?.PreviewRevealedContestValue(card, type) > 0)
                return false;
        return true;
    }

    /// <summary>
    /// 阶段/步骤 → 中文显示名（单机 Arena 与联机 ArenaOl **共用唯一口径**，避免两处 switch 漂移）。
    /// 12 个步骤全部中文；对抗三步骤带"{N}地区"前缀（如"1地区调查步骤"，areaNo &lt;= 0 时不带前缀）。
    /// </summary>
    public static string GetPhaseDisplayName(TurnPhase phase, int areaNo = 0)
        => phase switch
        {
            TurnPhase.StartReset           => "重置步骤",
            TurnPhase.StartPrepare         => "准备步骤",
            TurnPhase.StartDraw            => "抓牌步骤",
            TurnPhase.ActionFirst          => "先手行动步骤",
            TurnPhase.ActionSecond         => "后手行动步骤",
            TurnPhase.PreCombat            => "机动轮",
            TurnPhase.CombatInvestigation  => areaNo > 0 ? $"{areaNo}地区调查步骤" : "调查对抗步骤",
            TurnPhase.CombatStrength       => areaNo > 0 ? $"{areaNo}地区战斗步骤" : "战斗对抗步骤",
            TurnPhase.CombatPower          => areaNo > 0 ? $"{areaNo}地区势力步骤" : "势力对抗步骤",
            TurnPhase.EndCleanup           => "结束步骤",
            TurnPhase.EndRecover           => "恢复步骤",
            TurnPhase.EndPassTurn          => "移交先手",
            TurnPhase.Mulligan             => "调度步骤",
            _                              => phase.ToString()
        };

    /// <summary>
    /// 【规则简化】免让过步骤：这些步骤结算完自身效果后**直接推进**到下一步骤，
    /// 不等待双方连续让过（重置步骤 / 恢复步骤 / 移交先手）。
    /// 移交先手（EndPassTurn）本就直接 NextTurn，无需让过；重置/恢复由 `DoReset`/`DoRecover` 末尾自动推进。
    /// </summary>
    public static bool IsAutoAdvanceStep(TurnPhase phase)
        => phase == TurnPhase.StartReset
        || phase == TurnPhase.EndRecover
        || phase == TurnPhase.EndPassTurn;

    /// <summary>供 UI 直接取"当前步骤中文名"（内部带上当前对抗地区序号）。</summary>
    public string CurrentPhaseDisplayName =>
        GetPhaseDisplayName(CurrentPhase, IsCombatPhase(CurrentPhase) ? CurrentCombatAreaNo : 0);

    /// <summary>
    /// 回合状态标签四行文案（单机 Arena 与联机 ArenaOl **共用唯一口径**）：
    /// ① 第n回合　② 先手：红方/蓝方（未产生时"先手：未产生"）　③ 步骤中文名（含对抗地区）
    /// ④ 行动权：红方/蓝方（无人持有时"行动权：无"）。View 只做 `Label.Text = turn.TurnStatusText`。
    /// 【2026-10-20·用户口径】原为 P1/P2，统一改成红方/蓝方（与争夺区配色一致）。
    /// </summary>
    public string TurnStatusText =>
        $"第{TurnCount}回合\n{FirstPlayerDisplayText}\n{CurrentPhaseDisplayName}\n"
        + (PriorityPlayerId > 0 ? $"行动权：{SeatText(PriorityPlayerId)}" : "行动权：无");

    /// <summary>是否为按地区逐个结算的对抗步骤（需要带地区序号显示）。</summary>
    public static bool IsCombatPhase(TurnPhase phase)
        => phase == TurnPhase.CombatInvestigation
        || phase == TurnPhase.CombatStrength
        || phase == TurnPhase.CombatPower;

    /// <summary>
    /// 结算"当前地区游标所指地区"的指定对抗，结算完毕后分配优先权、重置让过计数，
    /// 等待双方连续让过才由 AdvancePhase 推进到本地区的下一种对抗（或下一地区 / 结束阶段）。
    /// 若结算过程中有条目入栈（如地区赢取），同样在该优先权窗口内让过结算。
    /// </summary>
    private void ResolveCurrentAreaCombat(CombatManager.CombatType type, string stepName)
    {
        string areaUid = CurrentCombatAreaUid;
        // 地区编号以 AreaManager 注册的"真实槽位编号"为准（与 Arena UI 一致），而非游标索引，
        // 避免地区被替换/前移后游标序号与显示编号错位导致串地区结算。
        int areaNo = _areaManager != null ? _areaManager.GetSlotIndex(areaUid) : (_combatAreaIndex + 1);

        if (_combatManager == null || string.IsNullOrEmpty(areaUid))
        {
            // 无对抗管理器 / 无地区：仍然给出让过窗口，保持"每步骤都有优先权"的一致性
            GrantPriorityAfterCombatStep(stepName, areaNo);
            return;
        }

        if (VerboseSteps) GD.Print($"【{stepName}】结算地区{areaNo}（{areaUid}）的{stepName.Replace("步骤", "对抗")}");

        // 【P3·K18】地区级"略过对抗"（JC098 陷入疯狂的人群「本地区略过调查对抗步骤」）：
        // 正常流程里该步骤**根本不会进入**（`AdvancePhase` 经 `FindNextContest` 直接跳到下一个可结算步骤）；
        // 本分支是**直接 `EnterPhase` / PM `jumpto`** 等旁路入口的兜底：不结算对抗（不产生胜负、不加势力标志、
        // 不开分配窗口），仅给让过窗口，保证状态机不被撕开。
        if (IsAreaCombatSkipped(type, areaUid))
        {
            GD.Print($"【{stepName}】地区{areaNo}（{areaUid}）被『略过对抗』规则跳过：不结算对抗，仅给优先权窗口");
            GrantPriorityAfterCombatStep(stepName, areaNo);
            return;
        }

        // 联机服务端：对抗决策经 CombatManager 网络化异步结算（与单机事件窗口路径并列）。
        if (HasGateway && _combatManager.HasGateway)
        {
            _ = ResolveCurrentAreaCombatAsync(type, stepName, areaUid, areaNo);
            return;
        }

        _combatManager.ResolveAreaCombat(type, areaUid, areaNo, () =>
        {
            // 【2026-09 用户口径·声望】每次势力对抗结算完毕 → 广播声望触发点
            // （触发效果：走正常收集 → 入堆叠 → 排序/放弃窗口 → `PlaceToken{势力标志,1,声望}`）
            EmitPowerCombatEndedIfPower(type, areaUid);
            GrantPriorityAfterCombatStep(stepName, areaNo);
        });
    }

    /// <summary>联机服务端对抗异步结算：await 网关回收决策后，再走统一的让过收尾。</summary>
    private async System.Threading.Tasks.Task ResolveCurrentAreaCombatAsync(
        CombatManager.CombatType type, string stepName, string areaUid, int areaNo)
    {
        int generation = EE?.SettlementGeneration ?? -1;
        // 对抗窗口为原子操作：期间拒绝让过/出牌，与单机对抗窗口 EnterAtomic 语义一致。
        BeginAtomicSection();
        try
        {
            await _combatManager.ResolveAreaCombatAsync(type, areaUid, areaNo);
        }
        catch (System.Exception ex)
        {
            GD.PrintErr($"[TurnManager] 联机对抗结算异常: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (generation == (EE?.SettlementGeneration ?? -1)) ReleaseAtomicAndFlushTriggers();
        }
        if (generation != (EE?.SettlementGeneration ?? -1)) return;
        // 【2026-09 用户口径·声望】联机异步路径：每次势力对抗结算完毕 → 广播声望触发点（与单机同源）
        EmitPowerCombatEndedIfPower(type, areaUid);
        GrantPriorityAfterCombatStep(stepName, areaNo);
        OnAsyncSettlementCompleted?.Invoke();
    }

    /// <summary>
    /// 单次对抗（某地区的调查/战斗/势力）结算完毕后的收尾：分配优先权并等待双方连续让过。
    /// </summary>
    private void GrantPriorityAfterCombatStep(string stepName, int areaNo)
    {
        ResetPriorityWindow();
        int stackCount = _stackManager?.Entries.Count ?? 0;
        if (VerboseSteps) GD.Print($"【{stepName}】地区{areaNo} 对抗结算完毕（堆叠 {stackCount} 项），行动权: 玩家{PriorityPlayerId}，等待双方连续让过");

        // 三种对抗（调查/战斗/势力）共用收尾点：与 ResolveStackTop 收尾点对称，
        // 同步结算堆叠清空后统一检查"是否有地区满足赢取条件"。
        // 修复：原先仅 ResolveStackTop（入栈路径，如 JC035 准备阶段）会触发 TryStartAreaWin，
        // 而正常势力对抗在 CombatPower 阶段内同步结算、不入栈，导致赢取地区永远不被触发。
        if (stackCount == 0 && _areaManager != null && _stackManager != null)
        {
            _areaManager.TryStartAreaWin(_stackManager);
        }

        OnPriorityChanged?.Invoke(PriorityPlayerId);
    }

    private void DoCleanup()
    {
        if (VerboseSteps) GD.Print("【结束步骤】广播 OnTurnEnded 事件，收集回合结束触发（OnTurnEnded）并入堆叠");

        // 【XQ009·2026-11-12 用户实测第 1 条】"本回合结束时…潜伏"必须在**结束步骤**兑现，
        // 而不是原来的 `DoPassTurn`（＝移交先手，排在恢复步骤之后）。
        // 阶段顺序是 EndCleanup(结束) → EndRecover(恢复，手牌上限弃牌) → EndPassTurn(移交)，
        // 所以旧实现让翻面发生在**弃牌之后**，玩家看到"恢复步骤里才翻面"，与卡文时序不符。
        // 放在本方法**最开头**（早于 `OnTurnEnded` 广播）满足两点：
        //  ① 先翻面，再到恢复步骤的弃牌；② "仍在场"的判定时点仍在时效清理/换回合之前（原注释的约束不变）。
        EE?.ApplyTurnEndLatents();

        // 在结束步骤（而非 DoPassTurn）广播：此处后续还有优先权窗口可供双方响应、堆叠可正常结算；
        // DoPassTurn 紧接着 NextTurn()，此时入栈的触发将没有结算机会。
        // 系统级回合事件：无单一引发玩家（NoPlayer=-1）；ExtraInt 带回合号供条件判定使用。
        EE.CurrentTurn = TurnCount;
        _gameEventBus?.Emit(Script.Data.Effects.GameEvent.OnTurnEnded,
            new Script.Data.Effects.TriggerContext { ExtraInt = TurnCount });

        // 步骤开始：当前优先玩家获得优先权，等待双方连续让过推进
        BeginStepPriority("结束步骤");
    }

    // ============================================================
    // 恢复步骤：手牌上限检查点 + 弃牌循环
    // ============================================================
    /// <summary>**基础**手牌上限（可配置常量，默认 7）。
    /// ⚠ 判定"某玩家超没超上限"一律用 <see cref="GetHandLimit"/>（会叠加秘社隐秘/暴露修正），
    /// **不要**直接拿本字段和某玩家手牌数比较——那会漏掉隐秘/暴露（规则书 5.5.1 / 12.3）。</summary>
    public int HandLimit = 7;

    /// <summary>
    /// 某玩家的**实际手牌上限**＝基础值 + 本方秘社隐秘标志数 − 本方秘社暴露标志数，**下限 0**
    /// （用户 2026-10-31 口径 + 规则书 12.3：每个【隐秘】+1、每个【暴露】−1，最低为 0）。
    /// 来源唯一收口＝`CouncilMarks.HandLimitDelta`。
    /// </summary>
    public int GetHandLimit(int playerId)
    {
        int delta = CouncilMarks.HandLimitDelta(_zoneManager, playerId);
        return System.Math.Max(0, HandLimit + delta);
    }

    // 恢复步骤内运行态
    private bool _recoverTriggerHold;    // 恢复步骤内触发窗口挂起：阻止提前离开恢复步骤
    private bool _recoverDiscardRunning; // 防止异步重入
    private bool _deferRecoverTriggers;  // 双方都超上限时：延迟收集弃牌触发，双方都弃完再统一开窗
    private System.Collections.Generic.List<Script.Data.Effects.StackEffectInstance> _deferredRecoverTriggers
        = new System.Collections.Generic.List<Script.Data.Effects.StackEffectInstance>();

    /// <summary>
    /// 恢复步骤能否离开（推进到下一阶段）？
    /// 仅当处于恢复步骤、双方手牌都 ≤ 手牌上限、且没有任何挂起的触发窗口时才允许离开。
    /// </summary>
    private bool RecoverCanLeave()
    {
        if (CurrentPhase != TurnPhase.EndRecover) return true;
        if (_recoverTriggerHold) return false;
        int h1 = GetHandOf(1).Count;
        int h2 = GetHandOf(2).Count;
        return h1 <= GetHandLimit(1) && h2 <= GetHandLimit(2);
    }

    private void BeginDeferRecoverTriggers()
    {
        _deferRecoverTriggers = true;
        _deferredRecoverTriggers.Clear();
    }

    private void EndDeferRecoverTriggersAndFlush()
    {
        _deferRecoverTriggers = false;
        if (_deferredRecoverTriggers.Count == 0) return;
        var batch = _deferredRecoverTriggers;
        _deferredRecoverTriggers = new System.Collections.Generic.List<Script.Data.Effects.StackEffectInstance>();
        RunTriggerPhaseDispatch(batch);
    }

    /// <summary>
    /// 恢复步骤手牌上限循环（核心循环）：
    /// 每当堆叠清空（或恢复步骤首次进入）检查双方手牌；任一玩家超过上限则弃掉多余张数，
    /// 弃牌触发的效应进入堆叠，结算后再次检查，直到双方都 ≤ 上限且堆叠为空。
    /// 仅作用于恢复步骤内部（决策：scope＝仅恢复步骤内）。
    /// </summary>
    private async void RunRecoverHandLimitAsync()
    {
        if (_recoverDiscardRunning) return;
        _recoverDiscardRunning = true;
        try
        {
            while (!RecoverCanLeave() && _playerManager?.IsGameOver != true)
            {
                // 有触发待结算或触发窗口挂起：交给既有让过/结算流程驱动，不在此重入
                if ((_stackManager?.Entries.Count ?? 0) > 0 || _recoverTriggerHold)
                    break;

                int fp = FirstPlayerId;
                int sp = (fp == 1) ? 2 : 1;
                int overFp = System.Math.Max(0, GetHandOf(fp).Count - GetHandLimit(fp));
                int overSp = System.Math.Max(0, GetHandOf(sp).Count - GetHandLimit(sp));
                bool both = overFp > 0 && overSp > 0;

                if (both) BeginDeferRecoverTriggers();
                try
                {
                    if (overFp > 0) await DiscardToHandLimitAsync(fp);
                    if (overSp > 0) await DiscardToHandLimitAsync(sp);
                }
                catch (System.Exception ex)
                {
                    // 防御：单次弃牌流程内任何异常都不允许中断"恢复步骤推进"（否则弃牌完成却不离开恢复步骤）。
                    GD.PrintErr($"⚠ [TurnManager] 恢复步骤弃牌流程异常（继续尝试推进）：{ex.Message}");
                }
                finally { if (both) EndDeferRecoverTriggersAndFlush(); }

                // 弃牌后若又有触发入堆叠/窗口挂起：跳出，交由既有流程驱动；否则回到循环顶部重新检查手牌
            }

            // 【推进判定】正常情况下双方都 ≤ 上限且堆叠为空 → 推进。
            // 兜底：若因"堆叠非空/触发窗口挂起"跳出循环，则由既有让过/结算流程（Pass / RunTriggerPhase 完成回调）
            // 再次驱动本循环或推进；此处仅在确实可离开时才调用 AdvancePhase。
            if (_playerManager?.IsGameOver != true && RecoverCanLeave() && (_stackManager?.Entries.Count ?? 0) == 0 && !_recoverTriggerHold)
            {
                AdvancePhase();
                // 【联机·立即下发快照】恢复步骤推进（EndRecover→EndPassTurn→下一回合）后主动通知服务端下发快照，
                // 否则客户端阶段标签/战场会停留在"恢复步骤"（联机 UI 完全由快照驱动）。
                NotifyResolutionSettled();
            }
        }
        finally
        {
            _recoverDiscardRunning = false;
        }
    }

    // 恢复步骤的弃牌是一次强制多选。整批通过后才执行，重选期间不移交行动权。
    private async System.Threading.Tasks.Task DiscardToHandLimitAsync(int discarderId)
    {
        BeginDecisionHold();
        try
        {
            while (CurrentPhase == TurnPhase.EndRecover && _playerManager?.IsGameOver != true)
            {
                var hand = GetHandOf(discarderId);
                int required = hand.Count - GetHandLimit(discarderId);
                if (required <= 0) return;
                List<CardInstance> picked;
                if (!HasGateway)
                {
                    // 无网关的规则测试沿用确定性选择。有网关时不得代替玩家弃牌。
                    picked = hand.GetRange(0, required);
                }
                else
                {
                    var req = new Script.Net.ChoiceRequest
                    {
                        PlayerId = discarderId,
                        RequestKind = Script.Net.ChoiceRequest.Kind.SelectHandCards,
                        Prompt = $"恢复步骤·手牌上限：你必须恰好弃掉 {required} 张手牌",
                        ForceChoice = true,
                        NumberMin = required,
                        NumberMax = required,
                        HandCardsPurpose = Script.Net.ChoiceRequest.HandCardsPurposes.HandLimitDiscard,
                    };
                    var versions = new Dictionary<string, int>();
                    foreach (var c in hand)
                    {
                        versions[c.UID] = c.VersionId;
                        req.OptionUids.Add(c.UID);
                        req.OptionLabels.Add(c.PlayerTemplate?.CardName ?? c.UID);
                        req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(c, CardZone.Hand, discarderId));
                    }
                    var answer = InputGateway.RequestChoice(discarderId, req);
                    bool synchronous = answer.IsCompleted;
                    var result = await answer;
                    if (_playerManager?.IsGameOver == true || CurrentPhase != TurnPhase.EndRecover) return;
                    var live = GetHandOf(discarderId);
                    var selected = result?.SelectedUids;
                    picked = live.FindAll(c => selected?.Contains(c.UID) == true &&
                        versions.TryGetValue(c.UID, out var version) && version == c.VersionId);
                    if (result == null || result.Cancelled || selected?.Count != required ||
                        picked.Count != required || live.Count - GetHandLimit(discarderId) != required)
                    {
                        // 同步返回无效答案时也要让出主循环，不能在同一帧里无限重发。
                        if (synchronous) await System.Threading.Tasks.Task.Yield();
                        continue;
                    }
                }
                DiscardCards(discarderId, picked, required);
                NotifyResolutionSettled();
                await WaitUIRefreshAsync();
                return;
            }
        }
        finally
        {
            EndDecisionHold();
        }
    }

    /// <summary>
    /// 等 UI 完成一次刷新（View 的帧同步点）。无 UI（headless/测试）时为已完成任务，不引入等待。
    /// 收口所有"改完 Model 需让表现层追上一帧"的调用，避免散落各处直接摸 UI。
    /// </summary>
    private System.Threading.Tasks.Task WaitUIRefreshAsync()
        => System.Threading.Tasks.Task.CompletedTask;   // 【5-A】View 通道已退场：无 UI 可等

    private void DoRecover()
    {
        if (VerboseSteps) GD.Print("【恢复步骤】");
        _cardManager?.ResetAllDamage();                          // 1) 移除所有角色上的伤害
        EffectEngine.Instance?.ExpireTurnEndEffects(TurnCount);  // 2) 所有注明"直到回合结束"的效果在此时结束
        BeginStepPriority("恢复步骤");
        TryAutoAdvance();                                        // 3) 上限检查点（首次）经门控接入弃牌循环
    }

    private void DoPassTurn()
    {
        GD.Print($"=== [TurnManager] 回合 {TurnCount} 结束 ===");
        // 【XQ009·2026-11-12】"回合结束潜伏"的兑现已移到 `DoCleanup`（结束步骤）——
        // 这里太晚：`EndRecover`（手牌上限弃牌）已经跑完，翻面会落在弃牌之后，与卡文时序相反。
        OnTurnEnded?.Invoke(TurnCount);
        NextTurn();
    }

    // ==================== 【2026-11-03·DQ011】公开展示事件流（跨进程呈现） ====================
    /// <summary>
    /// "公开展示"的滚动事件流（最近 <see cref="RevealLogCapacity"/> 条）。
    ///
    /// 存在的理由：`EffectEngine.RevealCardPublicly` 原本只 `UiNotificationBus.NotifyCardRevealed`
    /// —— 那是**进程内**事件，联机下由服务端触发、而服务端没有战场 UI（零订阅者），
    /// 客户端只有快照 ⇒ 双方屏幕上**完全看不到"展示"这一步**。
    /// 用户实测 DQ011 拉斯维加斯「每位玩家各展示其牌库顶牌」= "牌库顶没动、也没有任何提示"
    /// ⇒ 判定为"赢取效果没有生效"（实际上资产区/洗回牌库都做了，只是不可见）。
    ///
    /// 口径：展示是**公开信息**（双方都该看到），故 `SnapshotFilter` 原样保留、不做任何隐藏替换；
    /// 用自增 `Seq` 做水位，客户端只呈现"比上次更新的条目"，既不会重复弹、断线重连也能补台词。
    /// </summary>
    private readonly System.Collections.Generic.List<Script.Net.RevealEventSnap> _revealLog
        = new System.Collections.Generic.List<Script.Net.RevealEventSnap>();
    private long _revealSeq;
    private readonly List<Script.Net.PublicZoneMoveSnap> _publicZoneMoves = new();
    private long _publicZoneMoveSeq;
    private readonly List<Script.Net.CovertShuffleSnap> _covertShuffles = new();
    private int _deckShuffleSeq;
    private long _covertShuffleSeq;
    private readonly List<Script.Net.DeckRepositionSnap> _deckRepositions = new();
    private long _deckRepositionSeq;

    internal void RecordDeckReposition(int seat, bool toTop)
    {
        _deckRepositions.Add(new Script.Net.DeckRepositionSnap
        {
            Seq = ++_deckRepositionSeq, Seat = seat, ToTop = toTop,
        });
        if (_deckRepositions.Count > 32) _deckRepositions.RemoveAt(0);
    }

    internal void RecordCovertShuffle(string areaUid, int controllerId, int count)
    {
        if (count < 2) return;
        _covertShuffles.Add(new Script.Net.CovertShuffleSnap
        {
            Seq = ++_covertShuffleSeq, AreaUid = areaUid, ControllerId = controllerId, Count = count,
        });
        if (_covertShuffles.Count > 32) _covertShuffles.RemoveAt(0);
    }

    internal void RecordPublicZoneMove(CardInstance card, CardZone zone, int seat, string areaUid)
    {
        if (card.PlayerTemplate == null || card.IsCovert
            || (zone != CardZone.AreaZone && !zone.IsGraveyardLike())) return;
        _publicZoneMoves.Add(new Script.Net.PublicZoneMoveSnap
        {
            Seq = ++_publicZoneMoveSeq,
            CardUid = card.UID,
            Zone = zone,
            Seat = seat,
            AreaUid = areaUid,
        });
        const int capacity = 128;
        if (_publicZoneMoves.Count > capacity) _publicZoneMoves.RemoveAt(0);
    }
    private const int RevealLogCapacity = 12;

    /// <summary>登记一次"公开展示"（供快照下行）。`note` 是可选的补充说明（如"来自牌库顶"）。</summary>
    public void RecordPublicReveal(CardInstance card, int byPlayerId, string note = null)
    {
        if (card == null) return;
        if (card.CurrentZone == CardZone.Deck && card.OwnerId is 1 or 2)
            _deckManager?.BotLibrary.Observe(card.OwnerId, card);
        var refr = _zoneManager != null
            ? global::ZoneManager.ProjectCard(card, card.CurrentZone, byPlayerId)
            : null;
        if (refr == null) return;
        _revealLog.Add(new Script.Net.RevealEventSnap
        {
            Seq = ++_revealSeq,
            PlayerId = byPlayerId,
            Card = refr,
            Note = note,
        });
        AppendPublicHistory(Script.Net.PublicHistoryKind.Reveal, byPlayerId, card.Template?.CardName,
            actionSeq: _publicHistorySettlement?.PublicHistoryStart?.Seq ?? 0, revealSeq: _revealSeq);
        while (_revealLog.Count > RevealLogCapacity) _revealLog.RemoveAt(0);
        GD.Print($"[TurnManager] 📢 公开展示 #{_revealSeq}：玩家{byPlayerId}「{card.PlayerTemplate?.CardName ?? card.UID}」" +
                 (string.IsNullOrEmpty(note) ? "" : $"（{note}）"));
    }

    // ==================== C/S 化 P1-A：回合状态快照导出 ====================
    /// <summary>导出整局状态快照（聚合 ZoneManager + StackManager + 本类回合字段）。</summary>
    public Script.Net.GameSnapshot ToSnapshot() => ProjectTurn(false);

    internal Script.Net.GameSnapshot ProjectTurn(bool forPlayers)
    {
        // 同一次同步投影的区域、堆叠与双方玩家读取同一份持续规则。返回前释放。
        using var projection = forPlayers ? EE?.JoinReadOnlyProjection() : EE?.BeginLegalityProjection();
        var snap = new Script.Net.GameSnapshot
        {
            TurnCount = TurnCount,
            FirstPlayerId = FirstPlayerId,
            PriorityPlayerId = PriorityPlayerId,
            PassedSeatsMask = this.PassedSeatsMask,
            CurrentPhase = (int)CurrentPhase,
            // 【联机】对抗步骤的地区序号随快照下行（客户端没有权威地区游标，否则联机只显示"调查对抗步骤"）。
            CombatAreaNo = IsCombatPhase(CurrentPhase) ? CurrentCombatAreaNo : 0,
            NextContestHasNoAttributes = NextContestHasNoAttributes(),
            GraveyardLocked = EE?.IsGraveyardLocked() == true,
            OwnDeckSearchBlocked = EE?.IsOwnDeckSearchBlocked() == true,
            ActionWindowLocked = IsAtomicLocked,
            Zones = _zoneManager?.ProjectZones(forPlayers) ?? new System.Collections.Generic.List<Script.Net.ZoneCardRef>(),
            Stack = StackManagerRef?.ToSnapshot() ?? new System.Collections.Generic.List<Script.Net.StackEntrySnap>(),
            // 【2026-11-03·DQ011】公开展示的滚动事件流（公开信息，按玩家过滤时原样保留）
            RevealLog = new System.Collections.Generic.List<Script.Net.RevealEventSnap>(_revealLog),
            PublicHistoryMatchId = _publicHistoryMatchId,
            PublicHistory = new List<Script.Net.PublicHistoryEvent>(_publicHistory),
            PublicZoneMoves = new List<Script.Net.PublicZoneMoveSnap>(_publicZoneMoves),
            DeckShuffleSeq = _deckShuffleSeq,
            CovertShuffles = new List<Script.Net.CovertShuffleSnap>(_covertShuffles),
            DeckRepositions = new List<Script.Net.DeckRepositionSnap>(_deckRepositions),
        };
        // 玩家快照（可用法力等运行时状态）
        var pm = PlayerManagerRef;
        if (pm != null)
        {
            for (int pid = 1; pid <= 2; pid++)
            {
                snap.Players.Add(new Script.Net.PlayerSnapshot
                {
                    PlayerId = pid,
                    AvailableMana = pm.GetAvailableMana(pid),
                    DrawEffectsBlocked = EE?.IsPlayerDrawBlocked(pid) == true,
                    HandLimit = GetHandLimit(pid),
                    EnemyEffectDiscardBlocked = EffectEngine.Instance?.IsEnemyEffectDiscardBlocked(pid, 3 - pid) == true,
                    VictoryThreshold = pm.GetVictoryThreshold(pid),
                    RemainingTieBreaks = pm.GetPlayer(pid)?.FirstPrivilegeCount ?? 0,
                    // 【2026-10-30】临时费用池单列下发（`AvailableMana` 已含它；本字段仅供费用池标签分账显示）
                    TemporaryMana = pm.GetTemporaryMana(pid),
                    IsGameOver = pm.IsGameOver,
                    ScoreTotal = pm.GetScoreTotal(pid),
                    CharacterLeftGraveyardThisTurn = _zoneManager?.CharacterLeftGraveyardThisTurn(pid) == true,
                    // 【P1】全局封锁秘密派遣（JC068-B）：权威在 EffectEngine 的封锁表，客户端没有该引擎，
                    // 必须随快照下行，否则客户端派遣门禁与服务端不一致。
                    DeployCovertBlocked = EE?.IsDeployCovertBlocked(pid) ?? false,
                    // 【2026-11-05】基础行动剩余次数：客户端靠它判断"手上还有没有基础行动可做"
                    // （智能让过的可操作内容之一）。服务端权威计数，客户端复现不出，只能随快照下发。
                    DeployCovertCount = pm.GetDeployCovertCount(pid),
                    EstablishAssetCount = pm.GetEstablishAssetCount(pid),
                });
            }
        }
        return snap;
    }

    // ==================== C/S 化·第二批：客户端投影回合状态恢复 ====================
    /// <summary>
    /// 从服务端整局快照恢复客户端投影的回合运行时状态（仅联网投影/重连调用，对单机零影响）。
    /// 恢复：回合计数 / 阶段 / 先手玩家 / 优先权玩家。
    /// 客户端投影的 TurnManager 只做状态投影，不驱动规则；堆叠由 StackManager.ApplySnapshot 单独恢复。
    /// </summary>
    public void ApplySnapshot(Script.Net.GameSnapshot snap)
    {
        if (snap == null) return;
        TurnCount = snap.TurnCount;
        CurrentPhase = (TurnPhase)snap.CurrentPhase;
        FirstPlayerId = snap.FirstPlayerId;
        PriorityPlayerId = snap.PriorityPlayerId;
        _projectedQuickPlayUids = snap.View?.QuickPlayUids == null
            ? new HashSet<string>() : new HashSet<string>(snap.View.QuickPlayUids);
        _projectedCombatAreaNo = snap.CombatAreaNo;   // 对抗地区序号（联机显示"1地区调查步骤"用）
    }

    private HashSet<string> _projectedQuickPlayUids;

    internal bool HasQuickPlayPermission(CardInstance card)
        => card != null && (_projectedQuickPlayUids?.Contains(card.UID) ?? (EE?.HasQuickPlayPermission(card) == true));

    /// <summary>
    /// 【2026-09 修复·JC066】争夺区实例是否命中某"争夺区大类"候选：映射大类相等，**或** `IncludeCovert`
    /// 放宽（`Kind=Character` 同时接受暗藏者）。
    ///
    /// 为什么需要这一条：`IncludeCovert`（卡文"目标角色**或暗藏者**"）此前只在**三处**实现
    /// （`TargetZonePool` / `MassTargetPool` / `EffectEngine.IsLegalActivateTarget`），
    /// 而**触发取目标的主枚举**（`GetTargetUidsForSpec` / `AppendAreaZoneCandidates`）漏了它
    /// ⇒ JC066 进场触发"角色或暗藏者"只能枚举到**正面角色**，暗藏者既不高亮也点不到，
    /// 且"无合法目标"门禁还会把整条触发直接过滤掉（用户实测："JC066 现在不能以暗藏者为目标"）。
    /// 本方法把这条放宽**单一化**，两处枚举共用，避免再次分叉。
    /// </summary>
    private static bool MatchesAreaKind(CardInstance inst, TargetSpec spec, TargetKind kind)
    {
        // 【JZ072/073·2026-11-27】大类比较走 `AcceptsTargetKind`：双类别地区附属同时算角色与附属，
        // 否则"目标角色"的取目标永远枚举不到它（单值映射只给一个答案）。
        return CardManager.AcceptsTargetKind(inst, kind, spec?.IncludeCovert == true);
    }

    /// <summary>
    /// 【2026-09·JC055】spec（含 `KindAlt` 与复合 `SpecAlt`）里声明的**争夺区大类**（角色/暗藏者）。
    /// 用于"混合声明"（角色 **或** 附属）时把争夺区那一半也并入候选池——见 `GetTargetUidsForSpec`。
    /// </summary>
    private static List<TargetKind> AreaKindsOf(TargetSpec spec)
    {
        var kinds = new List<TargetKind>();
        void Collect(TargetSpec s)
        {
            if (s == null) return;
            if ((s.Kind == TargetKind.Character || s.Kind == TargetKind.Covert) && !kinds.Contains(s.Kind))
                kinds.Add(s.Kind);
            if ((s.KindAlt == TargetKind.Character || s.KindAlt == TargetKind.Covert) && !kinds.Contains(s.KindAlt))
                kinds.Add(s.KindAlt);
            Collect(s.SpecAlt);
        }
        Collect(spec);
        return kinds;
    }

    /// <summary>
    /// 【BUG 修复·用户实测：JC073 授予宿主的【屏障】拦不住『袭击』的目标选择】
    /// 争夺区候选的**限制条件判定**（与打出/激活/结算复检**同一真相源** `TargetValidity.CheckRestrictions`）。
    /// 原实现只按"大类映射"（`MatchesAreaKind`）过滤 ⇒ 取目标阶段**漏检** `Restrictions` 与【屏障】
    /// （屏障判定就写在 `CheckRestrictions` 开头）⇒ 被授予屏障的角色仍会出现在袭击/触发/模式卡的候选里。
    /// 本方法把该判定收口，供本类所有"争夺区候选枚举"共用。
    /// </summary>
    private bool PassesAreaTargetRestrictions(TargetSpec spec, CardInstance inst, CardInstance source)
        => (spec?.StructuredFilter != true || TargetValidity.MatchesPileFilter(spec, inst))
        && TargetValidity.CheckRestrictions(
            spec?.Restrictions, spec?.Param, inst, PlayTargetSeat(source),
            _cardManager?.PlayerManagerRef);

    /// <summary>【2026-09·JC055】按某"争夺区大类"枚举候选（与主分支同口径：来源 SLOT 内争夺区、
    /// 按大类映射过滤、`CanTargetSelf=false` 时排除来源自身、正在死亡者排除、去重）。</summary>
    private void AppendAreaZoneCandidates(TargetSpec spec, TargetKind kind, CardInstance source, string sourceArea,
        List<string> result)
    {
        if (source == null || _cardManager == null || result == null) return;
        bool canTargetSelf = spec?.CanTargetSelf ?? false;
        // 与 `GetTargetUidsForSpec` 同一口径（默认不限制地区，见该处注释；`AllAreas` 不再参与判定）
        bool localZone = (spec?.IsLocalZone ?? false)
            || (spec?.Restrictions != null && spec.Restrictions.Contains(TargetRestriction.LocalZone));
        bool allAreas = !localZone;
        var areaUids = new List<string>();
        if (_zoneManager != null && _areaManager != null)
        {
            if (spec?.AdjacentToSourceArea == true) sourceArea = TargetValidity.CurrentAbilityOriginArea(source);
            foreach (var uid in _areaManager.GetOrderedAreaUids())
                if (spec?.AdjacentToSourceArea == true
                    ? TargetValidity.IsAdjacentToArea(uid, sourceArea, _areaManager)
                    : allAreas || _areaManager.GetSlotIndex(uid) == _areaManager.GetSlotIndex(sourceArea))
                    areaUids.Add(uid);
        }
        else if (!string.IsNullOrEmpty(sourceArea))
        {
            areaUids.Add(sourceArea);
        }
        foreach (var uid in areaUids)
        {
            void Consider(CardInstance inst)
            {
                if (inst == null || inst.IsDying) return;
                if (inst == source && !canTargetSelf) return;
                // 【XQ 批C·2026-10-31】「结附在**另一个**目标角色上」：排除本卡当前的结附宿主
                if ((spec?.ExcludeAttachHost ?? false) && source.AttachedTo != null && inst == source.AttachedTo)
                {
                    GD.Print($"[取目标] 跳过当前结附宿主 {inst.PlayerTemplate?.CardName}（卡文要求『另一个』）");
                    return;
                }
                if (!MatchesAreaKind(inst, spec, kind)) return;
                if (!PassesAreaTargetRestrictions(spec, inst, source)) return;   // 【BUG 修复】含【屏障】
                if (!result.Contains(inst.UID)) result.Add(inst.UID);
            }
            foreach (var inst in _cardManager.GetAreaInstancesBySlot(uid)) Consider(inst);
            // 【JC121·2026-11-27】「角色」候选还要包含**结附于角色、但保留角色资格**的卡（空鸣御守）：
            // 它住在附属区（宿主卡旁），`GetAreaInstancesBySlot` 扫不到；大类映射已由
            // `CardManager.MapInstanceToTargetKind`（读同一份 `IsAttachedCharacterQualified`）放成角色，
            // 地区附属潜伏后改按暗藏者枚举，保持实体分区。
            if (kind is TargetKind.Character or TargetKind.Covert && _zoneManager != null)
            {
                var attached = _zoneManager.GetZoneCards(CardZone.AttachedZone, 0, uid);
                if (attached != null)
                    foreach (var inst in attached)
                        if (CardManager.IsAttachedCharacterQualified(inst)) Consider(inst);
            }
        }
        _zoneManager?.ApplyCovertDisplayOrder(result, uid => _cardManager.GetInstance(uid));
    }
}
