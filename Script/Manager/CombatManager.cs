using Godot;
using Script.Game.Entities;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Manager;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Script.Net;

/// <summary>
/// CombatManager — 三种对抗（调查/战斗/势力）的计算与结算（纯逻辑层）。
///
/// 规则依据（核心需求 V3.0 + 补充）：
/// - 对抗阶段按地区编号从小到大，每个地区依次结算三种对抗（调查→战斗→势力），各自独立。
/// - 双方在本地区（己方争夺区）的【未横置】角色/附属/暗藏者对应能力分别求和。
/// - 高者胜，差值 = 获胜点数；相等(差值=0，含双方均0)为平局，本轮无效果。
/// - 横置(IsTapped)的角色/附属/暗藏者【不提供】任何能力值（含先手加成），但仍可被战斗对抗分配伤害。
/// - 暗藏者(IsCovert)：仅提供 1 点规则势力，无先手加成；横置或被压制时归零。
/// - 正面卡的先手加成：若当前先手玩家是该卡操控者(ControllerId)，加算对应先手能力。
///
/// 产出形式（正确规则）：
/// - 调查对抗：胜者打开调查对抗窗口，从牌库顶查看 diff 张分配放回顶/底并抽 1 张（交互式）。
/// - 战斗对抗：败方打开战斗对抗窗口，分配 diff 点伤害给该地区角色（交互式）。
/// - 势力对抗：胜者每获胜 1 点 → 添加 1 势力标记（即差值本身），暂代逻辑保留。
/// 调查/战斗对抗为交互式窗口，需等待玩家逐地区结算完毕才回调 onComplete（由 TurnManager 推进阶段）。
///
/// 边界约束：CombatManager 不直接持有或调用任何 UI（Arena）节点。需要打开交互窗口时，
/// 通过 OnCombatWindowRequired 事件外抛（winner, diff, areaNo, onResolved），由 Arena 订阅并负责实例化窗口。
/// </summary>
public partial class CombatManager : Node
{
    private CardManager _cardManager;
    private PlayerManager _playerManager;
    private ZoneManager _zoneManager;
    private AreaManager _areaManager;
    //【MVC 收口】触发广播封装层实例（由 Composition Root 装配注入）
    private TriggerEmitPoints _triggerEmitPoints;

    /// <summary>【MVC 收口】注入触发广播封装层（由 GameInitializer 调用）。</summary>
    public void SetTriggerEmitPoints(TriggerEmitPoints emitPoints) => _triggerEmitPoints = emitPoints;

    /// <summary>【同时伤害 2026-11-01】TurnManager 引用（由 `TurnManager.SetCombatManager` 反向注入）：
    /// 战斗伤害分配要用它的"触发收集批次"（同一次分配里多人死亡 ⇒ 死亡触发合成一窗排序）。</summary>
    public TurnManager TurnManagerRef { get; set; }
    public EffectEngine EffectEngineRef { get; set; }

    /// <summary>玩家意图服务引用（联机对抗网络化路径需要：调查取牌/放回/抽牌）。由 GameInitializer 注入。</summary>
    public PlayerActionService ActionService { get; set; }

    /// <summary>联机决策网关（服务端注入）。非空时对抗决策经网关下发/回收；单机保持 null 走事件窗口。</summary>
    public IInputGateway InputGateway { get; set; }

    /// <summary>
    /// 【统一双轨谓词·2026-10-27 批 1】有服务端权威网关通道。
    /// 决策点一律用它，不再手写 `InputGateway` 的 null 比较（见《交互通道收敛评估》§四 批 1）。
    /// 单机弹窗侧判据用 `EffectEngine.CanPrompt`（对抗窗口由 View 事件驱动，此处不需要第二份）。
    /// </summary>
    public bool HasGateway => InputGateway != null;

    // ---- 【联机·客户端 UI 对齐】待决的调查卡（决策期间由 BuildSnapshot 下发给决策者）----
    private List<CardInstance> _pendingInvestigationCards;
    private int _pendingInvestigationOwner;
    /// <summary>当前待分配的调查卡（无待决时为 null/空）。</summary>
    public List<CardInstance> PendingInvestigationCards => _pendingInvestigationCards;
    /// <summary>上述调查卡的决策者（仅该玩家可见）。</summary>
    public int PendingInvestigationOwner => _pendingInvestigationOwner;

    public void Initialize(CardManager cardManager, PlayerManager playerManager,
                           ZoneManager zoneManager, AreaManager areaManager)
    {
        _cardManager = cardManager;
        _playerManager = playerManager;
        _zoneManager = zoneManager;
        _areaManager = areaManager;
        GD.Print("✅ CombatManager 依赖注入完成");
    }

    /// <summary>需要打开对抗窗口时外抛（纯数据，不依赖 UI）。
    /// 参数：(type, winnerPlayer, diff, areaNo(1-based), onResolved)。由 Arena 订阅并实例化对应窗口。</summary>
    public event Action<CombatType, int, int, int, System.Action> OnCombatWindowRequired;

    // Result only. No card references or pre-resolution choices are exposed.
    internal event Action<CombatType, string, int, int, int> ContestObserved;

    /// <summary>需要弹出"先手破平确认窗口"时外抛（纯数据，不依赖 UI）。
    /// 参数：(type, areaNo(1-based), areaUid, onResolved)。由 Arena 订阅并实例化破平窗口；
    /// 玩家点击后回调 onResolved(true)=确认破平 / onResolved(false)=取消（平局无效果）。
    /// 无订阅方时按"不可破平"处理（平局直接继续）。</summary>
    public event System.Action<CombatType, int, string, System.Action<bool>> OnTieBreakRequired;

    /// <summary>破平消耗费用（横置资产）后触发，供 UI 刷新资产横置表现。MVC：逻辑层只发事件，不触 UI。</summary>
    public event System.Action OnAssetsChanged;

    // ============================================================
    // 对外：单地区单对抗结算入口（TurnManager 调用）
    // 规则（核心需求 4.3）：按地区编号从小到大，每个地区内依次结算 调查→战斗→势力，
    // 且每一种对抗结算完毕后都要经过一次"双方连续让过"窗口才进入下一种对抗/下一地区。
    // 因此流程控制（地区游标 + 让过窗口）由 TurnManager 持有，CombatManager 只负责
    // "结算指定地区的指定对抗"这一原子操作，完毕后回调 onComplete。
    // ============================================================
    /// <summary>当前所有地区 UID，按【真实槽位编号升序】（由 AreaManager 权威确定，与 UI 显示一致）。
    /// 供 TurnManager 建立地区游标，避免按卡牌插入顺序导致的串地区错位。</summary>
    public System.Collections.Generic.List<string> GetOrderedAreaUids()
        => _areaManager?.GetOrderedAreaUids() ?? new System.Collections.Generic.List<string>();

    /// <summary>
    /// 结算"指定地区的指定对抗"（原子操作）。
    /// 调查/战斗为交互式窗口，窗口关闭后回调 onComplete；势力为瞬时结算，立即回调；平局直接回调。
    /// </summary>
    /// <param name="type">对抗类型（调查/战斗/势力）</param>
    /// <param name="areaUid">地区 UID</param>
    /// <param name="areaNo">1-based 地区序号（与 Arena._areaSlots 顺序一致）</param>
    /// <param name="onComplete">本次对抗结算完毕回调（由 TurnManager 接管让过窗口）</param>
    public void ResolveAreaCombat(CombatType type, string areaUid, int areaNo, System.Action onComplete)
    {
        if (string.IsNullOrEmpty(areaUid)) { onComplete?.Invoke(); return; }

        // 先统一计算胜负（含平局），以便三种对抗都以一致格式输出"获胜方 / 获胜地区 / 获胜点数"
        var (winner, diff) = ComputeResult(areaUid, type);

        if (winner == 0)
        {
            // —— 平局分支：先手破平特权判定（2026-08-05）——
            int firstPlayer = (_playerManager != null && _playerManager.IsFirstPlayer(1)) ? 1 : 2;
            int firstValue = SumPlayerValue(areaUid, firstPlayer, type);

            // 规则：0:0 的平局不可用破平；只有 1:1 或更高平局才可破平。
            // 等价于"平局时先手方在该对抗的原始值不为 0"。
            if (firstValue == 0)
            {
                GD.Print($"  📍 地区{areaNo}({areaUid}) {TypeName(type)}：0:0 平局，不可使用先手破平");
                onComplete?.Invoke();
                return;
            }

            if (_playerManager != null && _playerManager.CanTieBreak(firstPlayer))
            {
                GD.Print($"  ⚖️ 地区{areaNo}({areaUid}) {TypeName(type)}：平局，先手玩家{firstPlayer} 可破平 → 请求确认窗口");
                if (OnTieBreakRequired == null)
                {
                    GD.Print($"  ⚠️ 无 UI 订阅破平窗口事件，按平局继续");
                    onComplete?.Invoke();
                    return;
                }
                // 暂停流程，等玩家在窗口中确认/取消
                OnTieBreakRequired?.Invoke(type, areaNo, areaUid, resolved =>
                {
                    if (resolved)
                    {
                        // 确认破平：消耗 1 费用 + 1 次数，按「先手方获胜 1 点」继续结算
                        _playerManager.ConsumeTieBreak(firstPlayer);
                        OnAssetsChanged?.Invoke();   // 资产横置变化，通知 UI 刷新
                        GD.Print($"  ⚡ 先手破平生效：玩家{firstPlayer} 以 +1 获胜");
                        ResolveWinner(type, areaUid, areaNo, firstPlayer, 1, onComplete);
                    }
                    else
                    {
                        // 取消：平局无效果，继续下一步
                        GD.Print($"  📍 地区{areaNo}({areaUid}) {TypeName(type)}：玩家取消破平，平局无效果");
                        onComplete?.Invoke();
                    }
                });
                return;
            }

            GD.Print($"  📍 地区{areaNo}({areaUid}) {TypeName(type)}：平局，先手玩家不可破平（无费用或次数耗尽），无获胜方");
            onComplete?.Invoke();
            return;
        }

        ResolveWinner(type, areaUid, areaNo, winner, diff, onComplete);
    }


    // ==================== C/S 化：联机对抗网络化结算（与单机事件路径并列） ====================
    /// <summary>
    /// 【2026-10-27】"经网关的对抗结算**已完成**"（伤害已分配 / 牌已放回）→ 服务端据此推一次快照。
    /// 订阅方：`TurnManager.SetCombatManager` → `NotifyResolutionSettled` → `MatchHost.PushSnapshot`。
    /// 正常流程（`TurnManager.ResolveCurrentAreaCombatAsync`）自己也会推，重复推一次无害（幂等快照）。
    /// </summary>
    public event System.Action OnGatewayCombatSettled;

    private async System.Threading.Tasks.Task AwaitThenBroadcastAsync(System.Threading.Tasks.Task task)
    {
        try
        {
            await task;
        }
        catch (System.Exception ex)
        {
            GD.PrintErr($"[CombatManager] ⚠ 对抗结算异常: {ex.GetType().Name}: {ex.Message}");
        }
        OnGatewayCombatSettled?.Invoke();
    }
    /// <summary>
    /// 联机服务端版单地区单对抗结算：InputGateway 注入时走本方法，把对抗窗口转为 ChoiceRequest 下发/回收。
    /// 单机保持 ResolveAreaCombat（事件外抛，行为不变）。决策语义以单机为准。
    /// </summary>
    public async Task ResolveAreaCombatAsync(CombatType type, string areaUid, int areaNo)
    {
        if (string.IsNullOrEmpty(areaUid)) return;

        var useStrength = await AskToUseStrengthIconsAsync(type, areaUid, areaNo);
        var (winner, diff) = ComputeContestResult(areaUid, type, useStrength);

        if (winner == 0)
        {
            int firstPlayer = (_playerManager != null && _playerManager.IsFirstPlayer(1)) ? 1 : 2;
            int firstValue = SumPlayerValue(areaUid, firstPlayer, type, useStrength);
            if (firstValue == 0)
            {
                ContestObserved?.Invoke(type, areaUid, areaNo, 0, 0);
                return;   // 0:0 不可破平
            }

            if (_playerManager != null && _playerManager.CanTieBreak(firstPlayer))
            {
                var req = new ChoiceRequest
                {
                    PlayerId = firstPlayer,
                    RequestKind = ChoiceRequest.Kind.TieBreak,
                    Prompt = $"地区{areaNo} {TypeName(type)}打平，是否使用先手破平特权？",
                    ForceChoice = false,
                    // 客户端复用单机 TieBreakWindow 所需上下文
                    AreaUid = areaUid,
                    AreaNo = areaNo,
                    CombatTypeValue = (int)type,
                };
                var result = await InputGateway.RequestChoice(firstPlayer, req);
                if (result != null && !result.Cancelled)
                {
                    _playerManager.ConsumeTieBreak(firstPlayer);
                    TurnManagerRef?.RecordHistoryCombat(areaUid, TypeName(type), $"玩家 {firstPlayer} 使用先手破平");
                    OnAssetsChanged?.Invoke();
                    await ResolveWinnerAsync(type, areaUid, areaNo, firstPlayer, 1);
                }
                else
                {
                    ContestObserved?.Invoke(type, areaUid, areaNo, 0, 0);
                    TurnManagerRef?.RecordHistoryCombat(areaUid, TypeName(type), "维持平局");
                }
            }
            else
            {
                ContestObserved?.Invoke(type, areaUid, areaNo, 0, 0);
            }
            return;
        }

        await ResolveWinnerAsync(type, areaUid, areaNo, winner, diff);
    }

    private async Task<IReadOnlySet<string>> AskToUseStrengthIconsAsync(CombatType type, string areaUid, int areaNo)
    {
        if (!HasGateway || EffectEngineRef == null || _zoneManager == null
            || !(type == CombatType.Investigation && TurnManagerRef?.CurrentPhase == TurnManager.TurnPhase.CombatInvestigation
                || type == CombatType.Power && TurnManagerRef?.CurrentPhase == TurnManager.TurnPhase.CombatPower))
            return null;

        int priority = TurnManagerRef.GetPriorityPlayer();
        var candidates = _zoneManager.GetAllCardsInAreaIncludingAttached(areaUid)
            .Where(EffectEngineRef.CanOfferStrengthIconsForContest)
            .OrderByDescending(card => card.ControllerId == priority)
            .ToArray();
        var selected = new List<(CardInstance Card, int Version, int Controller)>();
        string contest = type == CombatType.Investigation ? "调查" : "势力";
        foreach (var card in candidates)
        {
            if (card.ZoneDetailId != areaUid || !EffectEngineRef.CanOfferStrengthIconsForContest(card)) continue;
            int chooser = card.ControllerId;
            int version = card.VersionId;
            var request = new ChoiceRequest
            {
                PlayerId = chooser,
                RequestKind = ChoiceRequest.Kind.ForceChoice,
                SourceUid = card.UID,
                AreaUid = areaUid,
                AreaNo = areaNo,
                Prompt = $"是否使用「{card.PlayerTemplate?.CardName}」的效果，将战斗能力图标视作{contest}能力图标？",
                OptionUids = new List<string> { EffectEngine.DirectAskYesUid, EffectEngine.DirectAskNoUid },
                OptionLabels = new List<string> { "确认", "取消" },
            };
            var answer = await InputGateway.RequestChoice(chooser, request);
            if (answer?.Cancelled == false && answer.SelectedUid == EffectEngine.DirectAskYesUid)
                selected.Add((card, version, chooser));
        }
        return selected.Where(item => item.Card.VersionId == item.Version && item.Card.ControllerId == item.Controller
                && item.Card.ZoneDetailId == areaUid && EffectEngineRef.CanOfferStrengthIconsForContest(item.Card))
            .Select(item => item.Card.UID).ToHashSet();
    }

    /// <summary>
    /// 网络化胜方结算：势力瞬时、战斗伤害分配、调查放回牌库 + 抽牌。
    /// 【2026-10 重构】战斗/调查两个分支已抽成 `ResolveStrengthDamageAsync` / `ResolveInvestigationPlacementAsync`
    /// （供 PM 调试命令路径复用同一份"下发窗口 → 回收 → 结算"实现，杜绝两处逻辑漂移）。行为逐字不变。
    /// </summary>
    private async Task ResolveWinnerAsync(CombatType type, string areaUid, int areaNo, int winner, int diff)
    {
        // 【P3·杀伤N】与单机路径同源：战斗对抗可分配伤害 = 获胜点数 + 获胜方参与战斗的杀伤值之和
        if (type == CombatType.Strength) diff += KillBonus(areaUid, winner);

        ContestObserved?.Invoke(type, areaUid, areaNo, winner, diff);
        GD.Print($"  🏆 地区{areaNo}({areaUid}) {TypeName(type)} 结算结果（网络化）— 获胜方: 玩家{winner}，获胜点数: {diff}");

        if (type == CombatType.Power)
        {
            _areaManager?.AddPowerMark(areaUid, winner, diff);
            await RunPowerCombatWonContinuousAsync(winner, areaUid);
            return;
        }

        if (type == CombatType.Strength)
        {
            await ResolveStrengthDamageAsync(areaUid, areaNo, winner, diff);
            return;
        }

        await ResolveInvestigationPlacementAsync(areaUid, areaNo, winner, diff);
    }

    /// <summary>
    /// 【2026-10 抽出·战斗对抗伤害分配】**经决策协议下发战斗对抗窗口 → 回收分配 → 服务端权威复检并结算伤害**。
    /// 从 `ResolveWinnerAsync` 原样搬出（正规联机路径与 PM 调试命令 `battle` 共用同一实现）。
    /// 要求 `InputGateway` 已注入（联机服务端）；单机路径走 `ResolveWinner` 的本地窗口事件。
    /// </summary>
    public async Task ResolveStrengthDamageAsync(string areaUid, int areaNo, int winner, int diff)
    {
        if (!HasGateway)
        {
            GD.PrintErr("  ❌ 战斗对抗网络化需要注入 InputGateway");
            return;
        }

        int loser = winner == 1 ? 2 : 1;
        var targets = CollectStrengthTargets(areaUid, loser);
        // 【LC·创伤 N】本次可把多少点战斗伤害**划转**成创伤（获胜方参与战斗角色的「创伤 N」之和）。
        // 0 ⇒ 窗口不出现创伤控件，与旧版行为逐字一致。
        int traumaCap = TraumaCapacity(areaUid, winner);
        // 【LC·护卫 N】败方各合法承伤目标的「护卫 N」（与 targets 同序；全 0 ＝无护卫约束＝旧行为）。
        var guardNeeds = GuardNeeds(targets);

        // 【WM014-2·2026-12-01】"你可以不造成战斗伤害，改为消灭本地区的目标暗藏者"：
        // **分配伤害之前**插一次可选替代窗（`EffectEngine.RunCombatDamageReplacementAsync`）。
        // 三条边界：
        //  · 只在本方**有合法承伤目标**时询问——无处可落的伤害没有"不造成"可言，
        //    否则等价于"凭空白杀一个暗藏者"（用户 2026-11-30 方案 "伤害分配前的可选替代窗"）；
        //  · 答"是" ⇒ **整段跳过**伤害分配窗口（本次伤害不落地、开不了创伤/护卫分配）；
        //  · 答"否"/无网关/无合法暗藏者 ⇒ 照常分配（fail-closed，绝不静默吞掉伤害）。
        if (targets.Count > 0 && EffectEngineRef != null)
        {
            bool replaced = false;
            try
            {
                replaced = await EffectEngineRef.RunCombatDamageReplacementAsync(winner, areaUid);
            }
            catch (System.Exception ex)
            {
                GD.PrintErr($"[CombatManager] ⛔ 战斗伤害替代窗异常：{ex.GetType().Name}: {ex.Message} → 照常分配伤害");
            }
            if (replaced)
            {
                GD.Print($"  🔁 地区{areaNo} 战斗伤害被替代（{diff} 点不落地）→ 改为消灭本地区目标暗藏者");
                // 收尾顺序与"伤害已分配完"完全一致：先跑持续能力直接结算，再广播获胜触发。
                await RunCombatWonContinuousAsync(winner, areaUid);
                _triggerEmitPoints?.OnCombatWon(winner, areaUid);
                return;
            }
        }

        if (targets.Count == 0)
        {
            GD.Print($"  📍 地区{areaNo} 无可分配伤害对象，{diff} 点伤害流失");
            // 【JC034·2026-10-30】战斗对抗"伤害分配完成"（此路径＝无人可分，视为瞬时完成）→ 先跑持续能力直接结算
            await RunCombatWonContinuousAsync(winner, areaUid);
            _triggerEmitPoints?.OnCombatWon(winner, areaUid);
            return;
        }

        var req = new ChoiceRequest
        {
            // 联机模式：调查/战斗窗口统一推送给对抗获胜方（winner）操作（与单机主机操作语义对齐）。
            // 合法承伤目标仍按规则取"败方在该地区的角色/附属"（loser 仅用于目标判定，不决定推送对象）。
            PlayerId = winner,
            RequestKind = ChoiceRequest.Kind.CombatStrength,
            OptionUids = targets.ConvertAll(t => t.UID),
            Amount = diff,
            // 【LC·创伤 N】把"可转换创伤上限"下发给窗口（客户端只据此渲染 +/- 与输入框，不重算规则）
            TraumaCapacity = traumaCap,
            // 【LC·护卫 N】与 OptionUids 同序的"护卫 N"（0＝无护卫），窗口据此灰掉非法目标
            GuardAmounts = guardNeeds,
            Prompt = BuildStrengthPrompt(areaNo, diff, traumaCap, guardNeeds),
            ForceChoice = true,   // 对齐单机 StrengthWindow：必须分配完才能确认
            // 客户端复用单机 StrengthWindow 所需上下文
            AreaUid = areaUid,
            AreaNo = areaNo,
            LoserPlayerId = loser,
            CombatTypeValue = (int)CombatType.Strength,
        };
        // 【K26】分配窗口打开期间（含 await 等待玩家分配）：置位，供 `PhaseGateRule` 拒绝"分配战斗伤害阶段"排除的效果
        IsDamageAssignmentOpen = true;
        ChoiceResult result = null;
        try
        {
            result = await InputGateway.RequestChoice(winner, req);
        }
        finally
        {
            IsDamageAssignmentOpen = false;
        }
        if (result == null || result.Cancelled)
        {
            GD.Print("  📍 战斗对抗未分配伤害（取消），伤害流失");
            // 【JC034·2026-10-30】取消也＝本次伤害分配结束 → 先跑持续能力直接结算
            await RunCombatWonContinuousAsync(winner, areaUid);
            _triggerEmitPoints?.OnCombatWon(winner, areaUid);
            return;
        }
        // 【服务端权威复检】客户端回传的分配必须落在服务端已计算的合法承伤目标内（防越权/防漂移）
        var legalTargets = new HashSet<string>(targets.ConvertAll(t => t.UID));
        // 【LC·创伤 N·2026-11-07】先整理成"分配计划"，再用 `TraumaAllocationRule.Validate` 做**唯一一次**守恒校验：
        // 不通过就整批拒绝（不能落地一半 —— 否则会出现"伤害进去了、创伤没进去"的半结算场面，
        // 而 `D + TR = WIN` 的守恒一旦破了，后续死亡判定与卡面显示都会错）。
        // 转换点数按**实际分出去的创伤**计：玩家在窗口里把 T 设得比 TR 大，只是把余量退回伤害，不构成违规。
        var plans = new List<(CardInstance Card, int Damage, int Trauma)>();
        int allocDmg = 0, allocTrauma = 0;
        for (int i = 0; i < result.SelectedUids.Count; i++)
        {
            string uid = result.SelectedUids[i];
            int amt = i < result.SelectedAmounts.Count ? result.SelectedAmounts[i] : 0;
            int tr = i < result.SelectedTraumaAmounts.Count ? result.SelectedTraumaAmounts[i] : 0;
            if (amt < 0) amt = 0;
            if (tr < 0) tr = 0;
            if (string.IsNullOrEmpty(uid) || (amt == 0 && tr == 0)) continue;
            if (!legalTargets.Contains(uid))
            {
                GD.PrintErr($"  ⛔ 战斗对抗分配目标非法（{uid}），已忽略该条分配");
                continue;
            }
            var tgtCard = _cardManager?.GetInstance(uid);
            if (tgtCard == null) continue;
            plans.Add((tgtCard, amt, tr));
            allocDmg += amt;
            allocTrauma += tr;
        }
        string allocErr = TraumaAllocationRule.Validate(diff, traumaCap, allocTrauma, allocDmg, allocTrauma);
        if (allocErr != null)
        {
            GD.PrintErr($"  ⛔ 战斗对抗分配被拒绝：{allocErr}（伤害 {allocDmg} / 创伤 {allocTrauma} / 总点数 {diff} / 创伤上限 {traumaCap}）");
            // 拒绝时按既有"取消"口径收尾（本次伤害流失），**不落地任何一半**
            await RunCombatWonContinuousAsync(winner, areaUid);
            _triggerEmitPoints?.OnCombatWon(winner, areaUid);
            return;
        }
        // 【LC·护卫 N·2026-11-07】服务端权威复检：只要还有护卫目标没被"**实打实的伤害**"填满，
        // 任何非护卫目标都不得拿到伤害。
        // ⚠ 三条必须守住的边界（用户 2026-11-07 口径）：
        //  · **创伤不参与**——"创伤可以无视护卫分配"⇒ 这里只汇总 `dmg`，绝不把 `tr` 加进 `dmgByUid`；
        //    否则"给护卫 1 伤害 + 1 创伤"就会被当成填满（用户明确否决过这条）。
        //  · **只认合法承伤目标**——`needMap` 由 `targets`（已过 `IsLegalStrengthTarget`）构建，
        //    不能承伤的护卫不进集合，否则会出现"要求填一个填不进去的坑"＝互锁。
        //  · **越界即整批拒绝**（与创伤同款，不能落地一半）。
        var targetUids = new List<string>(targets.Count);
        var needMap = new Dictionary<string, int>(targets.Count);
        for (int i = 0; i < targets.Count; i++)
        {
            string tu = targets[i].UID;
            targetUids.Add(tu);
            needMap[tu] = i < guardNeeds.Count ? guardNeeds[i] : 0;
        }
        var dmgByUid = new Dictionary<string, int>();
        foreach (var (card, dmg, _) in plans)
        {
            if (dmg <= 0) continue;
            dmgByUid[card.UID] = dmgByUid.GetValueOrDefault(card.UID, 0) + dmg;
        }
        string guardErr = GuardAllocationRule.Validate(targetUids, needMap, dmgByUid);
        if (guardErr != null)
        {
            GD.PrintErr($"  ⛔ 战斗对抗分配被拒绝：{guardErr}");
            // 同样按"取消"口径收尾（本次伤害流失），**不落地任何一半**
            await RunCombatWonContinuousAsync(winner, areaUid);
            _triggerEmitPoints?.OnCombatWon(winner, areaUid);
            return;
        }
        if (plans.Count > 0)
            TurnManagerRef?.RecordHistoryCombat(areaUid, TypeName(CombatType.Strength),
                "分配伤害与创伤\n" + string.Join("\n", plans.Select(plan =>
                    $"{TurnManager.HistoryPublicCardLabel(plan.Card)}　{plan.Damage} 伤害，{plan.Trauma} 创伤")));
        // 【同时伤害·方案 B 2026-11-01】战斗伤害分配**是群体伤害分配**（玩家一次把 N 点分给多张卡）：
        //  · 死亡批次：批内伤害照常落地、死亡/离场推到批末 ⇒ 灵体防止等"分配时判定"看到同一份场面
        //    （否则"先杀死带魔法领域图标的角色 → 灵体的图标比较翻面 → 灵体吃伤害死亡"）。
        //  · 触发批次：同一次分配里多人死亡 ⇒ 死亡触发**合成一窗**排序（"同时死亡"语义），
        //    否则每死一张各开一窗（异步路径下还会排队弹出多窗）。
        _cardManager?.BeginDeathBatch();
        TurnManagerRef?.BeginTriggerBatch();
        try
        {
            foreach (var (card, dmg, tr) in plans)
            {
                // 【XQ 批K·2026-11-04】标记"这是战斗伤害"：XQ006 只防止**非战斗**伤害，
                // `DamagePreventer` 需要这个维度（此前所有伤害都不带来源类型）。
                if (dmg > 0)
                    _cardManager.DealDamageToInstance(card, dmg, isTrauma: false, allowRedirect: true,
                        unpreventable: false, isCombat: true);
                // 【LC·创伤 N】创伤**不是伤害**（规则书 §13.1）：永久保留、与伤害并计死亡判定。
                //  · `allowRedirect:false` —— "改为由其它卡承受伤害"的重定向是**伤害**的替代效应，不作用于创伤；
                //  · `unpreventable:false` —— 交给 `DamagePreventer` 钩子按 `isTrauma` 放行
                //    （灵体/光能盾只防止伤害，不得拦住创伤；钩子实现已在 13.5 口径上放过创伤）。
                if (tr > 0)
                    _cardManager.DealDamageToInstance(card, tr, isTrauma: true, allowRedirect: false,
                        unpreventable: false, isCombat: true);
            }
        }
        finally
        {
            _cardManager?.EndDeathBatch();        // 先结算批内死亡（其触发并入下面这一窗）
            TurnManagerRef?.EndTriggerBatch();
        }
        // 【JC034·2026-10-30】伤害已全部落地 → 先跑"持续：当…你可以…"的直接结算（阻塞到结算完成），再广播获胜触发
        await RunCombatWonContinuousAsync(winner, areaUid);
        _triggerEmitPoints?.OnCombatWon(winner, areaUid);
    }

    /// <summary>
    /// 【2026-10 抽出】收集某地区内**败方**的合法承伤目标（战斗对抗伤害分配候选）。
    /// 与 `ResetStrengthWindow` 侧使用的判定同源（`IsLegalStrengthTarget`）。
    /// </summary>
    public List<CardInstance> CollectStrengthTargets(string areaUid, int loser)
    {
        var targets = new List<CardInstance>();
        if (_zoneManager == null || string.IsNullOrEmpty(areaUid)) return targets;
        foreach (var c in _zoneManager.GetAllCardsInAreaIncludingAttached(areaUid))
            if (IsLegalStrengthTarget(c, loser, areaUid)) targets.Add(c);
        return targets;
    }

    /// <summary>
    /// 【2026-10 抽出·调查对抗牌序分配】**经决策协议下发调查对抗窗口 → 回收牌序 → 放回牌库 + 抽 1 张**。
    /// 从 `ResolveWinnerAsync` 原样搬出（正规联机路径与 PM 调试命令 `investigation` 共用同一实现）。
    /// </summary>
    public async Task ResolveInvestigationPlacementAsync(string areaUid, int areaNo, int winner, int diff)
    {
        if (!HasGateway)
        {
            GD.PrintErr("  ❌ 调查对抗网络化需要注入 InputGateway");
            return;
        }
        if (ActionService == null)
        {
            GD.PrintErr("  ❌ 调查对抗网络化需要注入 PlayerActionService");
            return;
        }

        var cards = ActionService.TakeTopForInvestigation(winner, diff);
        // 【联机·客户端 UI 对齐】把"待分配的调查卡"登记为待决状态，由 BuildSnapshot 下发
        // （仅下发给决策者 winner：客户端要显示这些卡面才能复刻单机 InvestigationWindow）。
        _pendingInvestigationCards = cards;
        _pendingInvestigationOwner = winner;
        var reqInv = new ChoiceRequest
        {
            PlayerId = winner,
            RequestKind = ChoiceRequest.Kind.CombatInvestigation,
            OptionUids = cards.ConvertAll(c => c.UID),
            // 【联机·UI 对齐关键】决策等待期间服务端不推快照 → 展示所需的卡实例必须随请求下发，
            // 否则客户端（ArenaOl）拿不到这些卡、只能退化成简化面板。
            OptionCardRefs = cards.ConvertAll(ToDisplayRef),
            Amount = diff,
            Prompt = $"地区{areaNo} 调查对抗：选择放回牌库顶的卡（其余放底）",
            ForceChoice = true,
            // 客户端复用单机 InvestigationWindow 所需上下文
            AreaUid = areaUid,
            AreaNo = areaNo,
            CombatTypeValue = (int)CombatType.Investigation,
        };
        var resInv = await InputGateway.RequestChoice(winner, reqInv);
        _pendingInvestigationCards = null;
        _pendingInvestigationOwner = 0;

        // SelectedUids = 放牌库顶顺序（有序）；BottomUids = 放牌库底顺序（有序）。
        // 【2026-10】底框顺序此前被丢弃（服务端一律按原牌序置底），现与顶框同等对待；
        // 未回传 BottomUids 时退化为旧行为（未选中的卡按原牌序置底），兼容旧客户端 / Bot / 兜底面板。
        var toTop = new List<CardInstance>();
        foreach (var uid in (resInv?.SelectedUids ?? new List<string>()))
        {
            var c = cards.Find(x => x.UID == uid);
            if (c != null && !toTop.Contains(c)) toTop.Add(c);
        }
        var toBottom = new List<CardInstance>();
        var inTopInst = new HashSet<CardInstance>(toTop);
        if (resInv?.BottomUids != null)
            foreach (var uid in resInv.BottomUids)
            {
                var c = cards.Find(x => x.UID == uid);
                if (c != null && !inTopInst.Contains(c) && !toBottom.Contains(c)) toBottom.Add(c);
            }
        foreach (var c in cards)   // 兜底：两列都没出现过的卡按原牌序补到末尾（绝不丢牌）
            if (!inTopInst.Contains(c) && !toBottom.Contains(c)) toBottom.Add(c);

        ActionService.ReturnAfterInvestigation(winner, toTop, toBottom);
        string OrderedNames(IEnumerable<CardInstance> ordered)
            => string.Join("、", ordered.Select(card => $"《{card.EffectiveCardName}》"));
        TurnManagerRef?.RecordHistoryCombat(areaUid, TypeName(CombatType.Investigation),
            $"玩家 {winner} 完成调查整理", winner,
            $"置顶　{OrderedNames(toTop)}\n置底　{OrderedNames(toBottom)}");
        int drawGeneration = EffectEngineRef?.SettlementGeneration ?? -1;
        await ActionService.DrawCardsAsync(winner, 1);
        if (drawGeneration != (EffectEngineRef?.SettlementGeneration ?? -1)) return;
        // 【P3·调查对抗获胜】联机路径：分配完成后广播（与单机同一条顺序：窗口内事务先完成）。
        _triggerEmitPoints?.OnInvestigationWon(winner, areaUid);
    }

    /// <summary>
    /// 【2026-10·PM 调试命令】**用显式指定的获胜方结算一次对抗**（不重新计算胜负）。
    /// · 单机（`!HasGateway`）→ 走既有 `ResolveWinner`：由 `OnCombatWindowRequired` 事件打开**本机窗口**，
    ///   与正规结算完全同一条链路（含获胜触发 `OnCombatWon` / `OnInvestigationWon`、`IsDamageAssignmentOpen` 置复位）。
    ///   —— 这同时修好了旧 PM 命令"直调窗口协调器、绕过 `ResolveWinner` ⇒ 不广播获胜触发"的缺陷。
    /// · 联机（`HasGateway`）→ 经决策协议下发真实窗口（`ResolveStrengthDamageAsync` /
    ///   `ResolveInvestigationPlacementAsync`），**不**走 `ResolveWinner`（避免与事件路径重复弹窗）。
    /// · `Power` 为瞬时结算（按势力值加势力标记），不弹窗。
    ///   【2026-09 声望改触发】声望**不在**此处结算：它改为触发效果，触发点＝`TurnManager` 在
    ///   "该地区三种对抗全部结算完毕"（含 JC067 追加的那次势力对抗之后）时广播一次
    ///   （`TriggerEmitPoints.PowerCombatEnded`）⇒ 一个地区无论打几次势力对抗都只触发一次。
    /// </summary>
    public void ResolveCombatFromDebug(CombatType type, int areaNo, int winner, int diff)
    {
        if (areaNo < 1) { GD.PrintErr($"❌ [CombatManager] 非法地区编号 area{areaNo}"); return; }
        var uids = GetOrderedAreaUids();
        if (areaNo > uids.Count)
        {
            GD.PrintErr($"❌ [CombatManager] 地区编号 {areaNo} 越界（当前 {uids.Count} 个）");
            return;
        }
        string areaUid = uids[areaNo - 1];

        // 【2026-10-30 修复·杀伤重复叠加】这里**不能**无条件加 `KillBonus`：
        //   · 单机下游走 `ResolveWinner`，它自己会加（与正式路径 `ResolveAreaCombat` 同一处）；
        //   · 联机下游走 `ResolveStrengthDamageAsync`，它**不**加（正式路径由 `ResolveWinnerAsync` 加）。
        // 原实现放在分支之前 ⇒ 单机调试命令 `battle` 会把杀伤加两遍（3 点基础 + 杀伤1 ⇒ 实得 5 而非 4）。
        if (type == CombatType.Power)
        {
            _areaManager?.AddPowerMark(areaUid, winner, diff);
            _ = RunPowerCombatWonContinuousAsync(winner, areaUid);
            return;
        }

        if (HasGateway)
        {
            if (type == CombatType.Strength) diff += KillBonus(areaUid, winner);
            // 联机服务端：经决策协议下发（异步）。**【2026-10-27 修复】落地后必须主动广播一次结算收尾**：
            // 正常路径由 `TurnManager.ResolveCurrentAreaCombatAsync` 的 await 收尾推快照，但
            // PM/GM 命令（`battle` / `investigation`）直接调用本方法 ⇒ 伤害/放回已经落地却没人推快照，
            // 客户端表现就是"对抗窗关掉了但场上伤害/牌库没变"（实测日志：回包后直到下一条命令才见到快照）。
            if (type == CombatType.Strength)
                _ = AwaitThenBroadcastAsync(ResolveStrengthDamageAsync(areaUid, areaNo, winner, diff));
            else
                _ = AwaitThenBroadcastAsync(ResolveInvestigationPlacementAsync(areaUid, areaNo, winner, diff));
            return;
        }

        // 单机：走正规结算链（本地窗口由 OnCombatWindowRequired 事件打开）
        ResolveWinner(type, areaUid, areaNo, winner, diff, null);
    }

    /// <summary>胜方结算分支（从 ResolveAreaCombat 抽出，供平局破平后复用）。</summary>
    private void ResolveWinner(CombatType type, string areaUid, int areaNo, int winner, int diff, System.Action onComplete)
    {
        // 【P3·杀伤N】战斗对抗：获胜方在本地区参与战斗的【杀伤N】角色，其 N 累加进"可分配伤害"。
        // 规则文本："拥有杀伤效果的角色如果参与了战斗对抗并且获胜，战斗对抗造成的可分配伤害增加 X；多个杀伤角色可累加。"
        if (type == CombatType.Strength) diff += KillBonus(areaUid, winner);

        // 统一的对抗结果输出：获胜方、获胜地区、获胜点数
        GD.Print($"  🏆 地区{areaNo}({areaUid}) {TypeName(type)} 结算结果 — 获胜方: 玩家{winner}，获胜地区: 地区{areaNo}，获胜点数: {diff}");

        // 势力对抗：瞬时结算（加势力标记）＋ 引擎级无堆叠持续能力直结（BH012 等）
        if (type == CombatType.Power)
        {
            _areaManager?.AddPowerMark(areaUid, winner, diff);
            ContinueAfterPowerWinnerAsync(winner, areaUid, onComplete);
            return;
        }

        // 调查/战斗对抗：打开交互窗口，窗口关闭后回调。
        // 战斗对抗（Strength）获胜广播（威名类触发）：必须在伤害分配窗口关闭后才广播 OnCombatWon，
        // 否则威名排序窗口会与伤害分配窗口背靠背同时弹出（两个开窗请求均非阻塞），
        // 且威名效果会提前改变场上状态，导致玩家基于错误状态分配伤害（规则顺序应为"先分配伤害 → 再结算威名"）。
        // 按 D1 约定：OnCombatWon 不填 SourceCard（由 TriggerRegistry 收集时按"在场威名卡"各自注入 source）。
        if (type == CombatType.Strength)
        {
            // 【WM014-2】"改为消灭暗藏者"的替代窗**只在网关路径**落地（`ResolveStrengthDamageAsync`）：
            // 本方法是无网关的旧事件路径（headless/测试兜底），没有可以问的人 ⇒
            // 按"不替代"处理、照常分配伤害（fail-closed）。生产（单机本地对局与联机）都走网关。
            OpenCombatWindow(type, areaUid, areaNo, winner, diff, () =>
            {
                ContinueAfterStrengthWindowAsync(winner, areaUid, onComplete);
            });
            return;
        }
        // 【P3·调查对抗获胜】调查对抗的触发同样在**调查窗口关闭之后**广播（与战斗对抗同一条顺序纪律：
        // "先处理窗口内的事务 → 再结算获胜触发"），否则触发排序窗口会与调查分配窗口背靠背同时弹出，
        // 且触发效果会提前改变场上状态、让玩家基于错误状态分配牌库顶。
        if (type == CombatType.Investigation)
        {
            OpenCombatWindow(type, areaUid, areaNo, winner, diff, () =>
            {
                _triggerEmitPoints?.OnInvestigationWon(winner, areaUid);
                onComplete?.Invoke();
            });
            return;
        }
        OpenCombatWindow(type, areaUid, areaNo, winner, diff, onComplete);
    }

    /// <summary>
    /// 【JC034·2026-10-30】**单机**：战斗对抗窗口关闭（伤害已分配并落地）之后的收尾序列。
    /// 顺序（用户口径："窗口是在战斗对抗伤害分配后立刻打开的，会阻塞进程，选择是否弃牌并且结算完弃牌后
    /// 才会继续后续进程"）：
    ///   伤害落地 → **持续能力直接结算**（问控制者是否发动 → 弃牌真正落地）→ 广播获胜触发 → 继续阶段推进。
    /// 注意：`OnCombatWon` 必须排在持续能力之后——它是触发管线（进排序窗/入堆叠），
    /// 若先广播，触发排序窗会与"是否弃牌"窗背靠背同时出现，且触发效果会提前改变场上状态。
    /// </summary>
    private async void ContinueAfterStrengthWindowAsync(int winner, string areaUid, System.Action onComplete)
    {
        await RunCombatWonContinuousAsync(winner, areaUid);
        _triggerEmitPoints?.OnCombatWon(winner, areaUid);
        onComplete?.Invoke();
    }

    /// <summary>
    /// 【JC034·2026-10-30】**持续能力的直接结算**（`EffectTiming.ContinuousDirect` + `DirectKind = CombatWon`）。
    /// 不入堆叠、不进触发排序窗、不可被响应；`await` 到"是否发动 + 目标选取 + 弃牌落地"全部结束才返回
    /// ⇒ 调用方随后的流程（获胜触发、阶段推进）天然被阻塞在这之后。
    /// 单机 / 联机共用同一条实现（决策统一走 `IInputGateway`）。
    /// </summary>
    private async Task RunCombatWonContinuousAsync(int winner, string areaUid)
    {
        var ee = EffectEngine.Instance;
        if (ee == null) return;
        try
        {
            int n = await ee.RunContinuousDirectAsync(ContinuousDirectKind.CombatWon, winner, areaUid);
            if (n > 0)
                GD.Print($"[CombatManager] 🔁 战斗对抗获胜后的持续能力已结算 {n} 条（地区 {areaUid}，获胜方 P{winner}）");
        }
        catch (System.Exception ex)
        {
            // 绝不因一条持续能力抛错而截断胜负流程（伤害已落地，后续触发/阶段推进必须继续）
            GD.PrintErr($"[CombatManager] ⛔ 持续能力直接结算异常（地区 {areaUid}，获胜方 P{winner}）：{ex}");
        }
    }

    /// <summary>【BH 批4·BH012（BH-R02 裁定）】单机势力对抗获胜收尾：势力标志落地后直结 `PowerCombatWon` 持续能力。</summary>
    private async void ContinueAfterPowerWinnerAsync(int winner, string areaUid, System.Action onComplete)
    {
        await RunPowerCombatWonContinuousAsync(winner, areaUid);
        onComplete?.Invoke();
    }

    /// <summary>
    /// 【BH 批4·BH012（BH-R02 裁定）】势力对抗获胜后的引擎级无堆叠直结（`EffectTiming.ContinuousDirect` +
    /// `DirectKind = PowerCombatWon`）。不入堆叠、不进触发排序窗、不可被响应。
    /// </summary>
    private async Task RunPowerCombatWonContinuousAsync(int winner, string areaUid)
    {
        var ee = EffectEngine.Instance;
        if (ee == null) return;
        try
        {
            int n = await ee.RunContinuousDirectAsync(ContinuousDirectKind.PowerCombatWon, winner, areaUid);
            if (n > 0)
                GD.Print($"[CombatManager] 🔁 势力对抗获胜后的持续能力已直结 {n} 条（地区 {areaUid}，获胜方 P{winner}）");
        }
        catch (System.Exception ex)
        {
            GD.PrintErr($"[CombatManager] ⛔ 势力对抗持续能力直结异常（地区 {areaUid}，获胜方 P{winner}）：{ex}");
        }
    }

    /// <summary>
    /// 【BH 批4·BH012】判断一张暗藏者是否参与了指定地区指定控制者的势力对抗：
    /// 争夺区同地区 + 暗藏态 + 本方控制 + 未横置 + 未被锁定（琥珀囚笼）+ 未被地区规则排除势力对抗（JC023）。
    /// </summary>
    public static bool ParticipatedInPowerCombatAsCovert(CardInstance c, int seat, string areaUid)
    {
        if (c == null || c.IsDying) return false;
        if (!c.IsCovert) return false;
        if (c.EffectiveControllerId != seat) return false;
        if (c.CurrentZone != Script.Enums.CardZone.AreaZone) return false;
        if (!string.Equals(c.ZoneDetailId ?? "", areaUid ?? "", System.StringComparison.Ordinal)) return false;
        if (c.IsTapped) return false;
        if (EffectEngine.Instance?.IsHostLocked(c) == true) return false;
        if (EffectEngine.Instance?.ExcludesCovertPower(areaUid, c.EffectiveControllerId) == true) return false;
        return true;
    }

    /// <summary>对抗类型：Investigation=调查对抗、Strength=战斗对抗（以"战力 Strength"比对的对抗）、Power=势力对抗。</summary>
    public enum CombatType { Investigation, Strength, Power }

    /// <summary>
    /// 【2026-10-30·用户口径】**"这张卡是否参与了这次战斗对抗"的唯一判定**。
    ///
    /// 判据四条，缺一不可：
    ///  ① 在场上争夺区（`CardZone.AreaZone`，`ZoneDetailId == areaUid`）；
    ///  ② 属于 `seat`（本方）；
    ///  ③ 是**角色**（附属/暗藏者不参与战力计算）；
    ///  ④ **未横置**——横置的角色不提供任何能力值（见本文件抬头规则），因此它**没有参与**这次对抗。
    ///
    /// 为什么必须单独抽出来：JC034「若有本方**吸血鬼角色参与**了这次战斗对抗」原先用的是近似口径
    /// "战斗地区内存在本方吸血鬼角色"，于是**已经横置、根本没参战**的吸血鬼也让条件成立（用户实测报障）。
    /// 将来凡卡文写「XXX 参与对抗」的效果**一律走这里**，不要各自复制"地区内存在某子类别角色"的近似。
    /// </summary>
    public static bool ParticipatedInCombat(CardInstance c, int seat, string areaUid)
    {
        if (c == null || c.IsDying) return false;
        // 控制者收口：与 `WinnerIsSelfInSameArea` 同办，用**有效控制者**（控制者 → 拥有者）。
        // 角色卡一般 `ControllerId > 0`，但形态转换 / 附属类路径出现过 `ControllerId == 0`，
        // 直接比 `ControllerId` 会把"本方参战"判成不成立。
        if (c.EffectiveControllerId != seat) return false;
        if (c.CurrentZone != Script.Enums.CardZone.AreaZone) return false;
        if (!string.Equals(c.ZoneDetailId ?? "", areaUid ?? "", System.StringComparison.Ordinal)) return false;
        if ((c.PlayerTemplate?.CategoryFlag & Script.Enums.CardCategory.Character) == 0) return false;
        if (c.IsTapped) return false;          // 横置＝不提供能力值 ⇒ 没有参与这次对抗
        // 【WM096·2026-12-01】「受此结附的角色不能参与调查、战斗和势力对抗」（琥珀囚笼）：
        // 与数值求和同一个判据 ⇒ 杀伤/创伤/「参与对抗」类条件也一律不成立（不能只让图标归零却照吃加成）。
        if (EffectEngine.Instance?.IsHostLocked(c) == true) return false;
        return true;
    }

    /// <summary>
    /// 【P3·杀伤N】求和：该地区内、由 <paramref name="winner"/> 控制、且**参与了这次战斗对抗**的角色的"杀伤"属性值。
    /// 规则文本：拥有杀伤的角色参与战斗对抗并获胜 → 该次可分配伤害 +N；多个杀伤角色累加。
    ///
    /// 【2026-10-30·与 JC034 同一次口径收紧】"参与"一律走 `ParticipatedInCombat`
    /// （争夺区 + 本方 + 角色 + **未横置**）。原实现只判"同控制者 + 是角色"，
    /// 于是**已横置、根本没出战力**的杀伤角色照样把 N 加进可分配伤害（用户要求检查同类条件效果时发现）。
    /// </summary>
    private int KillBonus(string areaUid, int winner)
    {
        if (_zoneManager == null) return 0;
        int sum = 0;
        foreach (var c in _zoneManager.GetAllCardsInAreaIncludingAttached(areaUid))
        {
            if (!ParticipatedInCombat(c, winner, areaUid)) continue;
            int k = c.GetAttribute("杀伤");
            if (k > 0) { sum += k; GD.Print($"  💥 杀伤加成：{c.PlayerTemplate?.CardName} +{k}"); }
        }
        if (sum > 0) GD.Print($"  💥 地区{areaUid} 玩家{winner} 杀伤总加成 = {sum}");
        return sum;
    }

    /// <summary>
    /// 【LC·创伤 N·2026-11-07】求和：该地区内、由 <paramref name="winner"/> 控制、且**参与了这次战斗对抗**的
    /// 角色的"创伤"属性值 —— 即本次可把多少点战斗伤害**划转**成创伤。
    ///
    /// 规则文本：拥有创伤的角色参与战斗对抗并获胜 → 可把最多 N 点战斗伤害改为创伤；**多个创伤角色数值叠加**（用户口径）。
    /// "参与"一律走 `ParticipatedInCombat`（争夺区 + 本方 + 角色 + **未横置**），与 `KillBonus` 同一条判据：
    /// 横置的角色不提供词条，也就没参战。
    ///
    /// 与 `KillBonus` 的关键差别：杀伤把 N **加进**可分配总点数；创伤是从**已有**总点数里**划转**
    /// ⇒ 本值只当"转换上限"下发给窗口，**绝不加进 diff**（加上去就变成"创伤角色额外多打 N 点"，是错的）。
    /// </summary>
    public int TraumaCapacity(string areaUid, int winner)
    {
        if (_zoneManager == null) return 0;
        int sum = 0;
        foreach (var c in _zoneManager.GetAllCardsInAreaIncludingAttached(areaUid))
        {
            if (!ParticipatedInCombat(c, winner, areaUid)) continue;
            int t = c.GetAttribute("创伤");
            if (t > 0) { sum += t; GD.Print($"  🩸 创伤转换：{c.PlayerTemplate?.CardName} +{t}"); }
        }
        if (sum > 0) GD.Print($"  🩸 地区{areaUid} 玩家{winner} 创伤转换上限 = {sum}");
        return sum;
    }

    /// <summary>
    /// 【LC·护卫 N】战斗对抗窗口提示文案。**无护卫时与旧版逐字一致**（纯加纪律：不改默认文案）。
    /// </summary>
    private static string BuildStrengthPrompt(int areaNo, int diff, int traumaCap, List<int> guardNeeds)
    {
        string baseText = traumaCap > 0
            ? $"地区{areaNo} 战斗对抗：分配 {diff} 点（最多可把 {traumaCap} 点转为创伤）"
            : $"地区{areaNo} 战斗对抗：分配 {diff} 点伤害";
        int guardTotal = 0, guardCount = 0;
        if (guardNeeds != null)
        {
            foreach (var g in guardNeeds)
                if (g > 0) { guardTotal += g; guardCount++; }
        }
        if (guardCount == 0) return baseText;
        return baseText + $"；护卫{guardCount}个，须先共分满 {guardTotal} 点伤害";
    }

    /// <summary>
    /// 【LC·护卫 N·2026-11-07】收集**败方各合法承伤目标**的「护卫 N」（与 <paramref name="targets"/> 同序，
    /// 0 ＝无护卫）。`targets` 由 <see cref="CollectStrengthTargets"/> 给出，已保证"败方 + 本地区 + 可承伤"。
    ///
    /// 三条取舍（都与用户 2026-11-07 口径对齐，别照抄 `KillBonus` 的判据）：
    ///  · **不要求未横置**——用户原话"只要在争夺区就生效"；`ParticipatedInCombat` 里的 `IsTapped` 过滤
    ///    是"是否提供能力值"的口径，护卫是纯约束、与被分配方是否横置无关。
    ///  · **必须在 `IsLegalStrengthTarget` 之内**——这是"不互锁"的前提：不能承伤的护卫（无防御值的
    ///    地区附属、暗藏者、非本地区）根本不进集合，不然玩家会被要求去填一个填不进去的坑。
    ///  · **只收败方**——护卫保护的是"被分配伤害的一方"，胜方自己的护卫与本次分配无关。
    /// </summary>
    public List<int> GuardNeeds(List<CardInstance> targets)
    {
        var result = new List<int>();
        if (targets == null) return result;
        foreach (var c in targets)
        {
            int g = c == null ? 0 : c.GetAttribute("护卫");
            if (g < 0) g = 0;
            result.Add(g);
            if (g > 0)
                GD.Print($"  🛡 护卫：{c.PlayerTemplate?.CardName} 护卫{g}（须先分满 {g} 点伤害）");
        }
        return result;
    }

    /// <summary>计算某地区该对抗类型的胜负与差值。纯计算语义：平局返回 (0, 0)，不含破平决策。
    /// 破平（先手破平特权）由 ResolveAreaCombat 在平局分支中依据规则异步处理。</summary>
    private (int winner, int diff) ComputeResult(string areaUid, CombatType type)
        => ComputeContestResult(areaUid, type, null);

    private (int winner, int diff) ComputeContestResult(string areaUid, CombatType type, IReadOnlySet<string> useStrength)
    {
        int p1 = SumPlayerValue(areaUid, 1, type, useStrength);
        int p2 = SumPlayerValue(areaUid, 2, type, useStrength);
        if (p1 == p2) return (0, 0);
        if (type == CombatType.Investigation && EffectEngineRef?.IsInvestigationInverted(areaUid) == true)
            return (p1 < p2 ? 1 : 2, Math.Min(p1, p2));
        int winner = p1 > p2 ? 1 : 2;
        return (winner, Math.Abs(p1 - p2));
    }

    /// <summary>
    /// 【K26】"分配战斗伤害阶段"是否正在进行＝**战斗对抗的伤害分配窗口处于打开状态**（用户 2026-09 口径：
    /// 只指"窗口打开的那一小段"，而非整个 `TurnPhase.CombatStrength`）。
    /// 触点在两条对抗路径上都置位/复位：单机 `OpenCombatWindow`（窗口关闭回调复位）、联机 `ResolveWinnerAsync`（await 前后）。
    /// 消费点：`PhaseGateRule`（效果声明 `ExcludedPhases="分配战斗伤害阶段"` → 该窗口期间不可发动/打出），
    /// 权威链＝`TurnManager.IsDamageAssignmentOpen` → `ActivateEligibility`/`EffectEngine.ActivateAbility`/`TurnManager.PlayCard`。
    /// </summary>
    public bool IsDamageAssignmentOpen { get; internal set; }

    /// <summary>通过事件外抛"打开对抗窗口"请求（不直接调用 UI）。无订阅方时按平局跳过。</summary>
    private void OpenCombatWindow(CombatType type, string areaUid, int areaNo, int winner, int diff, System.Action onResolved)
    {
        if (OnCombatWindowRequired == null)
        {
            GD.PrintErr($"❌ [CombatManager] 无 UI 订阅对抗窗口事件，无法打开{TypeName(type)}窗口，按平局跳过");
            onResolved?.Invoke();
            return;
        }

        GD.Print($"  🔲 地区{areaNo}({areaUid}) {TypeName(type)}：请求打开对抗窗口(areaNo={areaNo})");
        // 【K26】"分配战斗伤害阶段"＝**分配窗口打开的那一小段**（用户 2026-09 口径）：
        // 战斗对抗窗口期间置位，窗口关闭（onResolved）后复位；`PhaseGateRule` 据此拒绝声明了该阶段排除的效果。
        bool isStrength = type == CombatType.Strength;
        if (isStrength) IsDamageAssignmentOpen = true;
        // 事件参数：(type, winnerPlayer, diff, areaNo, onResolved) —— 由 Arena 订阅并实例化对应窗口
        OnCombatWindowRequired?.Invoke(type, winner, diff, areaNo, () =>
        {
            if (isStrength) IsDamageAssignmentOpen = false;
            onResolved?.Invoke();
        });
    }

    // ============================================================
    // 能力求和：委托 AreaStatsCalculator（规则单一收口，与 UI 显示共用同一份逻辑）
    // ============================================================
    private int SumPlayerValue(string areaUid, int playerId, CombatType type, IReadOnlySet<string> useStrength = null)
        => AreaStatsCalculator.SumPlayerValue(_zoneManager, _playerManager, areaUid, playerId, type, useStrength);

    private static string TypeName(CombatType type) => type switch
    {
        CombatType.Investigation => "调查对抗",
        CombatType.Strength => "战斗对抗",
        _ => "势力对抗"
    };

    // ============================================================
    // 战斗对抗合法承伤目标判定（规则层，原内嵌于 StrengthWindow.TryAllocate）
    // 规则（核心需求 6.4-b）：仅"败方在指定地区(AreaZone)内、且拥有防御值"的角色卡可被分配伤害。
    // ============================================================
    /// <summary>校验某卡是否为合法承伤目标（供 View 转发判定，规则本身由 Controller 持有）。</summary>
    public bool IsLegalStrengthTarget(CardInstance inst, int loserPlayer, string areaUid)
    {
        if (inst == null) return false;
        if (inst.ControllerId != loserPlayer) return false;
        // 仅场上角色与附属可承伤；封印卡(SealedZone)不参战（Q4）。附属卡(AttachedZone)可承伤但受 HasDefense 约束（Q5）
        if (inst.CurrentZone != Script.Enums.CardZone.AreaZone
            && inst.CurrentZone != Script.Enums.CardZone.AttachedZone) return false;
        if (inst.ZoneDetailId != areaUid) return false;
        if (!inst.HasDefense) return false;
        // 暗藏者(IsCovert)潜伏状态，不受战斗对抗伤害影响：不可作为承伤目标
        if (inst.IsCovert) return false;
        return true;
    }

    /// <summary>获取某地区内败方所有合法承伤目标（供 UI 预检是否有可分配对象）。</summary>
    public int CountLegalStrengthTargets(int winnerPlayer, string areaUid)
    {
        int loser = winnerPlayer == 1 ? 2 : 1;
        if (_zoneManager == null) return 0;
        int count = 0;
        foreach (var c in _zoneManager.GetAllCardsInAreaIncludingAttached(areaUid))
            if (IsLegalStrengthTarget(c, loser, areaUid)) count++;
        return count;
    }

    /// <summary>
    /// 把卡实例投影为"展示用引用"（随 ChoiceRequest 下发给客户端，供其在决策等待期间重建卡面）。
    /// 只带展示所需字段，不含规则状态；真实结算仍以服务端为准。
    /// </summary>
    private static Script.Net.ZoneCardRef ToDisplayRef(CardInstance c)
    {
        if (c == null) return null;
        return new Script.Net.ZoneCardRef
        {
            Uid = c.UID,
            TemplateUid = c.Template?.UID,
            OwnerId = c.OwnerId,
            ControllerId = c.ControllerId,
            Zone = c.CurrentZone,
            ZoneOwnerId = c.OwnerId,
            Damage = c.Damage,
            IsTapped = c.IsTapped,
        };
    }
}
