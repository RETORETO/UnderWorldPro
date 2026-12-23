using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Game.Entities;
using Script.Manager;

/// <summary>
/// PlayerActionService —— 玩家意图统一通道（命令总线雏形）。
///
/// 职责：收口所有"玩家主动意图（写操作/命令）"，View 层不再直接点名具体 Manager 方法，
/// 而是经本服务表达意图。这样：
///   1) 所有玩家意图集中在一处，便于审计/重放；
///   2) 为将来 C/S 化提供单一序列化入口（只需在此层拦截意图并下发服务器）；
///   3) View 与具体 Controller 方法解耦，降低散落耦合。
///
/// 设计约束（与 MVC / C/S 预留一致）：
///   - 仅依赖 Manager 层，绝不引用任何 UI 类型（CardUI / Arena 等）；
///   - 仅承载"命令"，不承载"查询/事件订阅"（查询仍由 View 直连 Manager 只读，事件仍由 View 订阅）。
/// </summary>
public class PlayerActionService
{
    private readonly TurnManager _turnManager;
    private readonly CardManager _cardManager;
    private readonly ZoneManager _zoneManager;
    private readonly AreaManager _areaManager;
    private readonly PlayerManager _playerManager;

    public PlayerActionService(TurnManager turnManager, CardManager cardManager,
                               ZoneManager zoneManager, AreaManager areaManager,
                               PlayerManager playerManager)
    {
        _turnManager = turnManager;
        _cardManager = cardManager;
        _zoneManager = zoneManager;
        _areaManager = areaManager;
        _playerManager = playerManager;
    }

    /// <summary>显式注入的 EffectEngine 引用（静态单例治理：核心逻辑不再依赖 EffectEngine.Instance）。</summary>
    public Script.Manager.EffectEngine EffectEngineRef { get; set; }

    internal System.Action AfterInitialAreasSetup { get; set; }

    /// <summary>未显式注入时回退静态 Instance（向后兼容）。</summary>
    private Script.Manager.EffectEngine EE => EffectEngineRef ?? Script.Manager.EffectEngine.Instance;

    public bool InspectByHover(int playerId, string cardUid)
    {
        if (playerId is not (1 or 2) || string.IsNullOrEmpty(cardUid) || _playerManager.IsGameOver) return false;
        var card = _cardManager.GetInstance(cardUid);
        if (card == null || card.IsDying || card.EffectiveControllerId == playerId
            || !(CardManager.IsCovertOnFieldForPaidReveal(card) || card.IsPlanFaceDown)
            || !CovertInspectRule.CanViewerSeeCardFace(card, playerId, _cardManager)) return false;
        _turnManager.EmitPoints?.CardAction(GameEvent.OnInspected, card, playerId);
        return true;
    }

    // ---------- 回合意图 ----------
    public void Pass(int playerId) => _turnManager.Pass(playerId);

    /// <summary>【第0回合·调度】客户端上报调度选择（要换掉的手牌 UID；可空）。</summary>
    public void MulliganReport(int playerId, System.Collections.Generic.IList<string> pickedUids)
        => _turnManager.ReportMulligan(playerId,
            pickedUids == null ? null : new System.Collections.Generic.List<string>(pickedUids));

    // ---------- 出牌意图 ----------
    public bool PlayCard(int playerId, string cardUid, string targetUid = null, string targetCardUid = null,
        string extraSacrificeUid = null, System.Collections.Generic.IList<string> extraRevealUids = null)
        => _turnManager.PlayCard(playerId, cardUid, targetUid, targetCardUid,
            null, -1, extraSacrificeUid, extraRevealUids);

    /// <summary>
    /// 【2026-11-22·用户报障】**出牌前置门禁**（单一真相源＝`TurnManager.CheckPlayCardGate`）。
    ///
    /// 必须在任何"接手玩家选择"的服务端流程（额外费用 / 模式分支 / 多目标 / 目标玩家）**之前**调用：
    /// 那些流程会立刻给玩家下发选择请求，先选再拒就是用户报的"选完分支/付完费才说不能打"。
    /// 判据顺序：行动权 → 门禁 → 忠诚。
    /// </summary>
    public bool CheckPlayGate(int playerId, string cardUid, out string reason, bool fullAuthority = true)
        => _turnManager.CheckPlayCardGate(playerId, cardUid, out reason, out _, fullAuthority: fullAuthority);

    /// <summary>最近一次出牌被拒的可读原因（`PlayCard` 返回 false 后可直接展示给玩家）。</summary>
    public string LastPlayDenyReason => _turnManager.LastPlayDenyReason;
    internal string LastRevealDenyReason => _turnManager.LastRevealDenyReason;

    /// <summary>最近一次出牌被拒的分类（行动权 / 门禁 / 目标 / 费用 / 忠诚）。</summary>
    public TurnManager.PlayDenyStage LastPlayDenyStage => _turnManager.LastPlayDenyStage;

    /// <summary>
    /// 【2026-10-30·双击横置取费】把一张未横置的本方卡（资产区卡 / JC115 类附属）横置，直接获得临时费用。
    /// 成功时按当前步骤重开行动权窗口。失败时通过 <paramref name="error"/> 返回原因
    /// （联机侧经 `IntentResult.Error` 回给客户端提示）。
    /// </summary>
    public bool TryTapForTemporaryMana(int playerId, string cardUid, out string error, bool preparingAssetPlay = false)
        => _turnManager.TryTapForTemporaryMana(playerId, cardUid, out error, preparingAssetPlay);

    /// <summary>【K10·额外费用】该卡打出前是否需要**玩家做选择**（目前＝"牺牲一个角色"，JC049）。
    /// 候选/可支付性由 Controller 单一实现；View 据此决定是否先弹选择窗。</summary>
    public bool NeedsExtraCostPlayerChoice(Script.Data.Cards.PlayerCardData tmpl)
        => _turnManager.NeedsExtraCostPlayerChoice(tmpl);

    /// <summary>【K10·额外费用】"牺牲一个角色"作**打出费用**的候选（与权威侧同一实现，
    /// 见 `EffectEngine.GetSacrificeCandidates`）。</summary>
    public System.Collections.Generic.List<Script.Game.Entities.CardInstance> GetExtraCostSacrificeCandidates(
        Script.Game.Entities.CardInstance card)
        => _turnManager.GetExtraCostSacrificeCandidates(card);

    /// <summary>【K10·额外费用】该卡是否有"**展示手牌减费**"这一类可选额外费用（JC081）：
    /// View 据此弹"手牌多选 → 确认/取消"窗（取消＝不打出、不扣任何费用）。</summary>
    public bool NeedsExtraCostRevealChoice(Script.Data.Cards.PlayerCardData tmpl,
        Script.Game.Entities.CardInstance instance = null)
        => _turnManager.NeedsExtraCostRevealChoice(tmpl, instance);

    /// <summary>【NP75·2026-11-21】弃指定颜色手牌的候选（CQ014）：选择窗与权威校验同一实现。</summary>
    public System.Collections.Generic.List<Script.Game.Entities.CardInstance> GetExtraCostDiscardCandidates(
        int playerId, Script.Game.Entities.CardInstance source, string color)
        => _turnManager.GetExtraCostDiscardCandidates(playerId, source, color);

    /// <summary>【K10·额外费用】展示手牌的候选（＝打出者当前手牌中**除本卡自身以外**的牌）。</summary>
    public System.Collections.Generic.List<Script.Game.Entities.CardInstance> GetExtraCostRevealCandidates(
        int playerId, Script.Game.Entities.CardInstance source)
        => _turnManager.GetExtraCostRevealCandidates(playerId, source);

    /// <summary>【K10·额外费用】某张手牌是否算"合格展示牌"（命中 `RevealFilter`；JC081＝组织:圣贤 或 神圣领域）。</summary>
    public bool IsQualifiedRevealCard(Script.Data.Cards.PlayerCardData tmpl, Script.Game.Entities.CardInstance handCard)
        => _turnManager.IsQualifiedRevealCard(tmpl, handCard);

    /// <summary>【K15·多目标】单机"多目标事务卡"打出意图：逐槽取目标 + 确认面板 → 确认后由 Controller 入堆叠。</summary>
    public void BeginMultiTargetPlay(int playerId, string cardUid)
        => _turnManager.BeginMultiTargetPlay(playerId, cardUid);

    /// <summary>【K16·模式分支】单机"选择一项"卡牌打出意图：先选定模式（付费前）→ 取该模式目标 → 入堆叠。</summary>
    public void BeginModeCardPlay(int playerId, string cardUid)
        => _turnManager.BeginModeCardPlay(playerId, cardUid);

    /// <summary>
    /// 【2026-09 用户口径 JC062/JC063】**正在进行"打出前选择流程"的卡**（模式/多目标/额外费用已由服务端接管，
    /// 正等玩家选择）：期间该卡**不能再被打出一次**（用户实测："打出后…还在手牌，**可以再次打出**"）。
    /// 由三个 `TryBegin*Online` 登记、异步流程结束后自动清除。
    /// </summary>
    private readonly System.Collections.Generic.HashSet<string> _pendingPlayCardUids
        = new System.Collections.Generic.HashSet<string>();

    /// <summary>该卡是否已在一次"打出前选择流程"中（服务端接管中）。</summary>
    public bool IsPlayFlowPending(string cardUid)
        => !string.IsNullOrEmpty(cardUid) && _pendingPlayCardUids.Contains(cardUid);

    /// <summary>登记"打出前选择流程"，并在流程结束（成功入堆叠或取消）后自动解除登记。</summary>
    private async System.Threading.Tasks.Task RunPendingPlayFlow(string cardUid,
        System.Threading.Tasks.Task<bool> flow)
    {
        bool ok = false;
        try { ok = await flow; }
        finally { if (!string.IsNullOrEmpty(cardUid)) _pendingPlayCardUids.Remove(cardUid); }
        // 【批4·2026-11-12 用户实测·XQ020】**中止也要推一次快照**。
        //
        // 取消 / 组合非法（"选了两个不同玩家的卡"）时服务端只是 `return false`：没有 IntentResult
        // （意图早已回执成功，玩家是在**后续选择窗**里被中止的），也没有快照 ⇒ 客户端那条"松手即播"
        // 的预测表现永远等不到权威状态：预测卡留在落点、手牌那张被 `Visible=false` 藏起来，
        // 表现就是用户报的"卡在手牌区外不回手牌"。
        // 推这一份快照后，客户端可按"卡仍在手牌 + 本座位没有未答决策"判定中止并回退（见 `ArenaOl.SyncLocalPresentations`）。
        if (!ok) _turnManager?.NotifyResolutionSettled();
    }

    /// <summary>
    /// 【K16·模式分支·联机】服务端权威路径：若该卡声明了 `Modes` 且已注入输入网关 → 由服务端驱动
    /// "选模式 → 选目标 → 入堆叠"（异步；期间持原子锁）。返回 true＝已接管本次打出。
    /// </summary>
    public bool TryBeginModeCardPlayOnline(int playerId, string cardUid, string preselectedTargetCardUid = null)
    {
        var inst = _cardManager.GetInstance(cardUid);
        var effect = Script.Manager.MultiTargetSlots.FindModeEffect(
                                 inst?.PlayerTemplate, Script.Data.Effects.EffectTiming.OnSorceryCast)
                             ?? Script.Manager.MultiTargetSlots.PlayChoiceEffect(inst?.PlayerTemplate)   // 【JC082】打出时"选择一项"
                             ?? Script.Manager.SecretPlanRule.BuildPlayChoiceEffect(inst?.PlayerTemplate);  // 【秘密计划】正面/秘密打出
        if (effect == null || !_turnManager.HasGateway) return false;
        if (IsPlayFlowPending(cardUid))
        {
            Godot.GD.Print($"[K16 模式·联机] ⛔ {inst?.PlayerTemplate?.CardName} 已在一次打出前选择流程中 → 忽略重复打出");
            return true;
        }
        Godot.GD.Print($"[K16 模式·联机] 服务端接管 {inst?.PlayerTemplate?.CardName} 的打出流程（选模式 → 选目标 → 入堆叠）");
        _pendingPlayCardUids.Add(cardUid);
        _ = RunPendingPlayFlow(cardUid, _turnManager.PlayModeCardAsync(playerId, cardUid,
            preselectedTargetCardUid: preselectedTargetCardUid));
        return true;
    }

    /// <summary>
    /// 【K15·多目标·联机】服务端权威路径：若该卡声明了多目标槽位且已注入输入网关，
    /// 则**由服务端驱动**取目标 → 入堆叠（异步；期间持原子锁）。
    /// 【2026-09 用户口径 JC062/JC021】形状为 `FieldMultiPick`（全槽＝地区槽或"场上看得见的卡槽"）
    /// ⇒ **一次性聚合下发** `Kind.FieldMultiPick`（"一个窗 + 场上高亮 + 左键选择/右键取消 + 确认/取消"，
    /// 该请求的确认即最终确认，**不再另发逐槽请求与确认面板**）；其余形状（含区域牌堆槽，如 JC092/JC133）
    /// 仍走"逐槽 `MultiTargetSlot` → `ConfirmTargets`"。
    /// 返回 true＝已接管本次打出（调用方不要再走同步 `PlayCard`）；false＝按普通卡处理。
    /// </summary>
    public bool TryBeginMultiTargetPlayOnline(int playerId, string cardUid)
    {
        var inst = _cardManager.GetInstance(cardUid);
        var effect = Script.Manager.MultiTargetSlots.FindMultiTargetEffect(
            inst?.PlayerTemplate, Script.Data.Effects.EffectTiming.OnSorceryCast);
        if (effect == null || !_turnManager.HasGateway) return false;
        bool fieldMultiPick = Script.Manager.MultiTargetSlots.ClassifyShape(effect)
                              == Script.Manager.MultiTargetSlots.MultiSlotShape.FieldMultiPick;
        if (fieldMultiPick)
        {
            if (IsPlayFlowPending(cardUid))
            {
                Godot.GD.Print($"[K15 多目标·联机] ⛔ {inst?.PlayerTemplate?.CardName} 已在一次打出前选择流程中 → 忽略重复打出");
                return true;
            }
            Godot.GD.Print($"[K15 多目标·联机] 服务端接管 {inst?.PlayerTemplate?.CardName} 的打出流程（**一个窗多选**聚合请求）");
        }
        else
        {
            Godot.GD.Print($"[K15 多目标·联机] 服务端接管 {inst?.PlayerTemplate?.CardName} 的打出流程（逐槽请求 + 确认面板）");
        }
        _pendingPlayCardUids.Add(cardUid);
        _ = RunPendingPlayFlow(cardUid, _turnManager.PlayMultiTargetCardAsync(playerId, cardUid));
        return true;
    }

    /// <summary>
    /// 【2026-11-10·E3·选目标玩家】服务端权威路径：若该**事务卡**的 `OnSorceryCast` 效果以**玩家**为目标
    /// （`TargetKind.Player`，非多目标槽）且已注入输入网关 → 由服务端下发 `Kind.SelectPlayer`
    /// 把选择回环给打出者，选定后再走正常 `PlayCard`（带上 `targetPlayerId`）。
    ///
    /// 为什么需要：玩家不是场上节点，`PlayCard` 没有"点选玩家"的能力，旧实现直接在 5.y2 里
    /// **按确定性顺序取候选第一个**——卡文写"目标玩家"（任意，含自己）时就等于替玩家做了决定
    /// （用户实测 XQ002 轮回秘仪：没有选玩家窗，永远洗对手墓地）。
    /// 返回 true＝已接管本次打出（调用方不要再走同步 `PlayCard`）；false＝按普通卡处理。
    /// </summary>
    public bool TryBeginPlayerTargetPlayOnline(int playerId, string cardUid)
    {
        var inst = _cardManager.GetInstance(cardUid);
        if (inst == null || !_turnManager.HasGateway) return false;
        var cands = _turnManager.GetPlayPlayerTargetCandidates(playerId, inst, out _);
        if (cands == null || cands.Count == 0) return false;   // 不是玩家目标卡 / 无合法候选（后者交给 PlayCard fail-closed）
        // JC065 已由拖拽指定地区，唯一的目标对手由 PlayCard 同步锁定，不能让单玩家窗口吞掉地区。
        if (cands.Count == 1 && System.Linq.Enumerable.Any(inst.PlayerTemplate.EffectDataList,
            e => e?.Timing == EffectTiming.OnSorceryCast && e.NeedsAreaTarget && PlayerTargetPool.IsPlayerSpec(e.Target)))
            return false;
        if (IsPlayFlowPending(cardUid))
        {
            Godot.GD.Print($"[K24 打出·联机] ⛔ {inst?.PlayerTemplate?.CardName} 已在一次打出前选择流程中 → 忽略重复打出");
            return true;
        }
        Godot.GD.Print($"[K24 打出·联机] 服务端接管 {inst.PlayerTemplate?.CardName} 的打出流程（选目标玩家 → 入堆叠）");
        _pendingPlayCardUids.Add(cardUid);
        _ = RunPendingPlayFlow(cardUid, _turnManager.PlayWithPlayerTargetAsync(playerId, cardUid));
        return true;
    }

    /// <summary>
    /// 【K10·额外费用·联机】服务端权威路径：若该卡声明了**需要玩家本人选择**的额外费用
    /// （JC049「牺牲一个角色」/ JC081「展示任意数量手牌」）且已注入输入网关 → 由服务端把选择
    /// **回环给该玩家**（`Kind.SelectTarget` / `Kind.SelectHandCards`）后再续算（异步；期间持原子锁）。
    /// 返回 true＝已接管本次打出（调用方不要再走同步 `PlayCard`）；false＝按普通卡处理。
    /// </summary>
    public bool TryBeginExtraCostPlayOnline(int playerId, string cardUid, string targetUid, string targetCardUid)
    {
        var inst = _cardManager.GetInstance(cardUid);
        var tmpl = inst?.PlayerTemplate;
        if (tmpl?.ExtraCost == null || !_turnManager.HasGateway) return false;
        if (!_turnManager.NeedsExtraCostPlayChoice(tmpl, inst)) return false;
        if (IsPlayFlowPending(cardUid))
        {
            Godot.GD.Print($"[K10 额外费用·联机] ⛔ {tmpl.CardName} 已在一次打出前选择流程中 → 忽略重复打出");
            return true;
        }
        Godot.GD.Print($"[K10 额外费用·联机] 服务端接管 {tmpl.CardName} 的打出流程（额外费用选择回环给玩家{playerId}）");
        _pendingPlayCardUids.Add(cardUid);
        _ = RunPendingPlayFlow(cardUid, _turnManager.PlayWithExtraCostAsync(playerId, cardUid, targetUid, targetCardUid));
        return true;
    }

    // ---------- 暗藏 / 资产意图 ----------
    public bool DeployCovert(int playerId, string cardUid, string areaUid)
        => _turnManager.DeployCovert(playerId, cardUid, areaUid);

    // ---------- 暗藏者现身意图（快速能力）----------
    public bool RevealCovert(int playerId, string cardUid,
        string extraSacrificeUid = null, System.Collections.Generic.IList<string> extraRevealUids = null)
        => _turnManager.RevealCovert(playerId, cardUid, extraSacrificeUid, extraRevealUids);

    /// <summary>
    /// 【K10·联机】现身时的"额外费用选择"接管：该暗藏者声明了 `ExtraCost` 时，由服务端经网关收集选择
    /// （`RevealHandCards`→`SelectHandCards` 多选可取消；`SacrificeCharacter`→`SelectTarget` 单选），
    /// 收集完再调 `RevealCovert`（其内部共用同一份 `TryResolveExtraCost` 校验）。
    /// 返回 true＝已接管（调用方不要再走同步 `RevealCovert`）；false＝无额外费用或未注入网关。
    /// </summary>
    public bool TryBeginRevealCovertExtraCostOnline(int playerId, string cardUid)
    {
        if (!_turnManager.HasGateway) return false;
        var inst = _cardManager.GetInstance(cardUid);
        var tmpl = inst?.PlayerTemplate;
        if (tmpl?.ExtraCost == null || tmpl.ExtraCost.Kind == ExtraCostKind.None) return false;
        if (!_turnManager.CanStartPaidReveal(playerId, inst)) return false;
        Godot.GD.Print($"[K10 额外费用·联机] 服务端接管 {tmpl.CardName} 的**现身**流程（额外费用选择回环给玩家{playerId}）");
        _ = _turnManager.RevealCovertWithExtraCostAsync(playerId, cardUid);
        return true;
    }

    public bool EstablishAsset(int playerId, string cardUid)
        => _turnManager.EstablishAsset(playerId, cardUid);

    // ---------- 牌库意图 ----------
    public void ReturnCardToDeck(int playerId, string cardUid, bool toTop = false)
        => _turnManager.ReturnCardToDeck(playerId, cardUid, toTop);

    // ---------- 手牌退回意图（拖拽取消/回退手牌）----------
    /// <summary>把指定卡退回手牌（重置基础状态 + 移动），由 Controller(CardManager) 统一收口。</summary>
    public void ReturnCardToHand(int playerId, string cardUid)
    {
        var inst = _cardManager.GetInstance(cardUid);
        if (inst == null) return;
        _cardManager.ReturnCardToHand(inst);
    }

    // ---------- 抽牌意图（如调查对抗补抽回调）----------
    public void DrawCards(int playerId, int count)
        => _turnManager.DrawCardsForPlayer(playerId, count);

    internal System.Threading.Tasks.Task<int> DrawCardsAsync(int playerId, int count)
        => _turnManager.DrawCardsForPlayerAsync(playerId, count);

    // ---------- 伤害意图（战斗窗口）----------
    public void DealDamage(CardInstance instance, int amount, bool isTrauma = false)
        => _cardManager.DealDamageToInstance(instance, amount, isTrauma);

    /// <summary>
    ///【MVC 修复 M-05】对某地区槽位内的全部角色造成伤害/创伤（群体伤害单一意图）。
    /// 原先由 View 自行 GetAreaInstancesBySlot 取出 Model 集合再逐个循环发伤害，
    /// 属"表现层遍历 Model 执行领域操作"；现收口为一个具备完整语义的意图，
    /// 调用方只表达"打这个地区"，遍历与结算全部留在 Controller 内。
    /// </summary>
    /// <returns>实际被结算的目标数量（供调用方输出日志/刷新）。</returns>
    public int DealAreaDamage(string areaUid, int amount, bool isTrauma = false)
    {
        if (string.IsNullOrEmpty(areaUid) || amount <= 0) return 0;
        var instances = _cardManager.GetAreaInstancesBySlot(areaUid);
        foreach (var inst in instances)
            _cardManager.DealDamageToInstance(inst, amount, isTrauma);
        return instances.Count;
    }

    // ---------- 对局生命周期意图 ----------
    /// <summary>开始对局（由 View 完成场景装配后触发）。</summary>
    public void StartGame() => _turnManager.StartGame();

    /// <summary>刷新先制统计（地区槽位变更后需重算）。</summary>
    public void RefreshFirstStrikeStats() => _turnManager.RefreshFirstStrikeStats();

    // ---------- 调查对抗意图 ----------
    /// <summary>取出牌库顶 count 张进入调查临时态。</summary>
    public List<CardInstance> TakeTopForInvestigation(int playerId, int count)
        => _zoneManager.TakeTopForInvestigation(playerId, count);

    /// <summary>调查确认后按玩家选择放回牌库顶/底。</summary>
    public void ReturnAfterInvestigation(int playerId, List<CardInstance> toTop, List<CardInstance> toBottom)
        => _zoneManager.ReturnAfterInvestigation(playerId, toTop, toBottom);

    // ---------- 地区槽位意图 ----------
    /// <summary>抽取初始地区（返回地区卡实例）。</summary>
    public List<CardInstance> DrawInitialAreas(int count = 3)
        => _areaManager.DrawInitialAreas(count);

    /// <summary>从世界牌库抽出一张新地区（返回实例）。</summary>
    public CardInstance DrawNewArea() => _areaManager.DrawNewArea();

    /// <summary>登记地区槽位到逻辑注册表（实例驱动）。</summary>
    public void RegisterArea(string areaUid, int slotIndex, CardInstance instance)
        => _areaManager.RegisterArea(areaUid, slotIndex, instance);

    /// <summary>抽取并登记初始地区（DrawInitialAreas + RegisterArea 收口为单一意图），返回地区实例列表。
    /// 供单机 Arena 与联机服务端 NetMatchEntry 共用，避免两处重复"抽地区→注册槽位"逻辑。</summary>
    public List<CardInstance> SetupInitialAreas(int count = 3)
    {
        var areas = _areaManager.DrawInitialAreas(count);
        for (int i = 0; i < areas.Count; i++)
            _areaManager.RegisterArea(areas[i].UID, i + 1, areas[i]);
        if (areas.Count > 0) AfterInitialAreasSetup?.Invoke();
        return areas;
    }

    /// <summary>注销地区槽位。</summary>
    public void UnregisterArea(string areaUid) => _areaManager.UnregisterArea(areaUid);

    /// <summary>地区移除后顺移其后槽位索引。</summary>
    public void ShiftSlotIndicesFrom(int removedSlotIndex)
        => _areaManager.ShiftSlotIndicesFrom(removedSlotIndex);

    // ---------- 玩家判负 / 能力发动 / 行动次数 意图收口 ----------
    // 【MVC 修复】以下三类原由 View 直连具体 Manager 调用（绕过命令总线），
    // 现统一收口到本服务，满足 C/S 化"玩家意图 100% 经单一入口"的硬性条件。

    /// <summary>玩家投降：判 loserId 失败、对手获胜。原由 Arena 直接调用 PlayerManager.Concede。</summary>
    public void Concede(int loserId)
    {
        if (_playerManager.IsGameOver || loserId is not (1 or 2)) return;
        _turnManager.RecordHistoryConcession(loserId);
        _playerManager.Concede(loserId);
    }

    /// <summary>
    /// 发动角色/附属/秘社激活能力（作为"行动"或"快速"窗口入堆叠）。
    /// 原由 Arena / CardDragController 直接调用 EffectEngine.Instance.ActivateAbility（静态执行体）。
    /// 此处透传参数，规则门禁（原子锁/优先权/窗口校验）仍由 EffectEngine 内部负责。
    /// </summary>
    public bool ActivateAbility(CardInstance source, EffectData data, CardInstance target)
        => EE.ActivateAbility(source, data, target);

    /// <summary>
    /// 【2026-11-17·R01】**激活意图的身份闭环**：把"已认证的请求者"解析成"发动者"，并校验它确有发动权。
    ///
    /// <para>修的是什么：意图链路 `IntentHub → IIntentRouter.ActivateAbility` 原来只传
    /// `sourceUid/effectId/targetUid`，**把 session 已认证的座位丢在门口**；路由层只好用
    /// `src.ControllerId`，本轮 XQ022 双向发动又进一步改成 `TurnManager.PriorityPlayerId`。
    /// 于是"谁是发动者"变成了"服务端认为谁该发动"，而不是"谁按下的"：</para>
    ///  · 无行动权的座位发一条声明 `PlayerId=自己` 的激活意图（身份校验只比 session 座位，必过），
    ///    服务端会把模式窗发给**真正的优先权玩家**，并由其付费/改变状态；
    ///  · 客户端侧的单机热座又会"把视角切到答者" ⇒ 玩家看到的是"P2 双击 XQ022，画面直接跳到 P1"
    ///    （用户 2026-11-17 实报第 1 条的后半段）。
    ///
    /// <para>判据（fail-closed，不猜）：<br/>
    ///  ① 请求者必须 &gt; 0（缺身份一律拒，不再兜底成控制者/优先权玩家）；<br/>
    ///  ② 所有请求者必须**自己**持有优先权，在选择和持锁之前检查；<br/>
    ///     **双方可发动**（`IsBothSidesActivatable`，XQ022/WM057/WM063）只解除控制者限制；<br/>
    ///  ③ 其余能力：请求者必须是来源卡的**当前控制者**。</para>
    ///
    /// <para>为什么不直接拿 `PriorityPlayerId` 顶替：那正好是本次缺陷。也不在 `CanActivate` 里判：
    /// 那是"这张卡此刻有没有人能发动"（供高亮/候选），回答不了"**这条意图**是谁发的"。</para>
    /// </summary>
    public bool ResolveActivationActivator(int requesterId, CardInstance source, EffectData ability,
        out int activatorId, out string error)
    {
        activatorId = 0;
        error = null;
        if (source == null || ability == null) { error = "发动能力参数无效"; return false; }
        if (_turnManager == null) { error = "对局未初始化"; return false; }
        if (requesterId <= 0) { error = "缺少已认证的请求者座位，激活意图被拒绝"; return false; }

        // 普通能力也要在询问前拒绝无优先权请求；等回包后由引擎拒绝已经太晚，
        // ActivateAbilityWithChoicesAsync 此时已发出决策并持有原子锁。
        if (_turnManager.PriorityPlayerId != requesterId)
        {
            error = $"当前行动权在 P{_turnManager.PriorityPlayerId}，P{requesterId} 不能发动";
            return false;
        }
        if (!ActivateEligibility.CanStartPlayerActivation(_turnManager, ability, requesterId, out error))
            return false;

        if (ActivateEligibility.IsBothSidesActivatable(ability))
        {
            activatorId = requesterId;
            return true;
        }

        if (source.ControllerId != requesterId)
        {
            error = $"越权：该能力的来源卡由 P{source.ControllerId} 控制，P{requesterId} 不能代为发动";
            return false;
        }
        activatorId = requesterId;
        return true;
    }

    /// <summary>
    /// 【P2·联机】**激活的"选择类"入参接管**（与单机那几套窗 **1:1** 对应）：
    /// 单机在 View 侧先弹窗收集"目标地区 / 牺牲角色 / 标志代价（固定数量或逐卡分配）/ 目标玩家"，
    /// 再把结果作为参数传给 `ActivateAbility`。联机侧服务端**没有 View**，故改为**服务端接管**：
    /// 由服务端用**同一批规则函数**算出候选，经 `ChoiceRequest` 下发（客户端用与单机同款的
    /// 地区高亮窗 / `OnlineActivationChoiceWindow` 按钮窗 / 玩家选择窗渲染），回包校验后再激活。
    /// 返回 true＝已接管（调用方不要再走同步 `ActivateAbility`）；false＝本能力无选择类入参或未注入网关。
    ///
    /// <para>【2026-11-17·R01】`playerId` 的语义固定为**已认证的发动者**（由调用方先用
    /// <see cref="ResolveActivationActivator"/> 解析并校验）。本方法**不再**自行改写成
    /// `PriorityPlayerId` —— 那会把"谁按下"换成"谁该按"。</para>
    /// </summary>
    public bool TryBeginActivationChoiceOnline(int playerId, string sourceUid, string effectId,
        string targetUid, int targetPlayerId)
    {
        if (!_turnManager.HasGateway) return false;
        var inst = _cardManager.GetInstance(sourceUid);
        var ability = FindActivationAbility(inst, effectId);
        if (inst == null || ability == null) return false;

        bool hasChoice = ability.NeedsAreaTarget || ability.VariableManaCost || ability.TargetPendingEntryAimingAtFriendlyCharacter
                         || ability.SacrificeCost != null
                         // 【NP48】"牺牲 N 个角色"同样是选择类入参（多选）：漏掉它 ⇒ 不接管 ⇒
                         // 同步路径拿不到 `sacrificeUids` ⇒ 走确定性兜底"取前 N 个"，玩家永远没机会选。
                         || ability.SacrificeManyCost != null
                         || ability.CounterCost != null
                         // 【2026-11-01 修复·爱弗罗德/貘组/颂亡者】`CardCost`（牌作代价）**同样是选择类入参**：
                         // 漏掉它 ⇒ 不接管 ⇒ 同步 `ActivateAbility` 拿到 `cardCostUids = null` ⇒
                         // `PayCardCost` 走"确定性兜底取前 N 张"，玩家永远没机会选（用户实测：
                         // "横置自己己方角色的时候都没有让玩家选择横置哪些角色，是自动选择的"）。
                         || ability.CardCost != null || !string.IsNullOrEmpty(ability.TapCharacterCostFilter)
                         // 【2026-11-01·批次五】**卡目标也归服务端接管**（含多目标槽）：
                         //  · 顺序：卡文的"选择目标地区，令…墓地中的目标角色牌进场"要求**先地区后卡**，
                         //    只有服务端按顺序问才能保证；
                         //  · 呈现：客户端一律按 `CardPickChannel.Decide` 分流（cat-1 场上点选 / cat-2 卡面窗），
                         //    服务端只负责"问什么"，不重复实现窗口规则。
                         || Script.Manager.MultiTargetSlots.IsMultiTarget(ability)
                         || (ability.Target?.NeedsSelection == true
                             && !Script.Manager.PlayerTargetPool.IsPlayerSpec(ability.Target)
                             && ability.Target.Kind != Script.Enums.TargetKind.Area)
                         || Script.Manager.PlayerTargetPool.IsPlayerSpec(ability.Target)
                         // 【2026-11-16·XQ022】激活类「选择一项」（`EffectData.Modes`）**同样必须由服务端问**：
                         // 漏掉它 ⇒ 不接管 ⇒ 同步 `ActivateAbility` 拿不到模式 ⇒ 入堆叠 `ModeIndex=-1`
                         // ⇒ 结算执行空动作序列（用户实测："激活后无法选择横置或重置，且卡的状态没有变化"）。
                           || ability.HasModes || _turnManager.NeedsBq045CoreTargets(playerId, ability.Actions);
        if (!hasChoice) return false;

        // 【2026-11-16·XQ022】"双方玩家都能够发动此能力"：发动者＝**当前优先权玩家**，不是来源控制者。
        // 旧实现把 `controller`（＝来源控制者）当问话对象 ⇒ 对手发动时，选择窗会发给**对手的对手**
        // （用户实测日志：`双击激活忽略：州议员贝伦·希恩斯 控制者=1 ≠ 本方=2`）。
        // 【2026-11-17·R01】发动者必须由调用方按**已认证请求者**给出（见 `ResolveActivationActivator`），
        // 这里**不再**用 `PriorityPlayerId` 顶替：那样"P2 按下"会被记成"P1 发动"，热座端还会把视角跳到 P1。
        int activatorId = playerId;

        Godot.GD.Print($"[K15/K22/K5/K24·联机] 服务端接管 {inst.PlayerTemplate?.CardName ?? inst.CouncilTemplate?.CardName} 的激活流程（{ability.EffectId}：模式/目标地区/代价/玩家目标；发动者=玩家{activatorId}）");
        _ = _turnManager.ActivateAbilityWithChoicesAsync(activatorId, sourceUid, effectId, targetUid, targetPlayerId);
        return true;
    }

    /// <summary>
    /// 【地区行动能力·2026-11】玩家**双击地区**发动该地区卡的「行动」能力（DQ014 古城瓦莱塔 / DQ019 梦之回廊）。
    ///
    /// 同步返回"是否被接受并已交给服务端流程"，失败原因经 `error` 上抛（→ `IntentResult.Error` → 客户端提示）。
    /// 需要"横置本地区一个本方角色"作代价且有多个候选时，真正的取选择是异步的（`ChoiceRequest.Kind.SelectTarget`），
    /// 故这里只做**前置粗筛**（能立刻判定失败的先拒），选定后由 `TurnManager.ActivateAreaAbilityAsync` 落地。
    /// </summary>
    public bool TryActivateAreaAbility(int playerId, string areaUid, string effectId, out string error)
    {
        error = null;
        if (string.IsNullOrEmpty(areaUid)) { error = "缺少地区 UID"; return false; }
        var ee = _turnManager?.EffectEngineRef ?? Script.Manager.EffectEngine.Instance;
        if (ee == null) { error = "对局未初始化"; return false; }
        var ability = ee.GetAreaActivatedEffect(areaUid);
        if (ability == null) { error = "该地区没有可发动的行动能力"; return false; }
        if (!string.IsNullOrEmpty(effectId)
            && !string.Equals(ability.EffectId, effectId, System.StringComparison.Ordinal))
        { error = $"该地区没有能力 {effectId}"; return false; }
        // 前置粗筛：用候选查询的同一套门禁（不付费/不横置），失败立刻回报，避免"点了没反应"
        if (ee.GetAreaActivatableEffect(areaUid, playerId, out string reason) == null)
        { error = reason ?? "当前不能发动该地区能力"; return false; }
        _ = _turnManager.ActivateAreaAbilityAsync(playerId, areaUid, ability.EffectId);
        return true;
    }

    /// <summary>
    /// 【WM010·2026-11-30】**付费推进**（标准行动能力）的服务端入口。
    ///
    /// 与"双击激活能力"完全不同的一条路：推进**不入堆叠、不产生响应窗口**，也没有目标/模式选择窗
    /// ⇒ 直接同步落 `TurnManager.AdvancePlan`（唯一权威门禁，含阶段/行动权/原子锁/归属/费用）。
    /// 失败原因原样回传（→ `IntentResult.Error` → 客户端提示）。
    /// </summary>
    public bool TryAdvancePlan(int playerId, string cardUid, out string error)
    {
        error = null;
        if (string.IsNullOrEmpty(cardUid)) { error = "缺少卡牌 UID"; return false; }
        if (_turnManager == null) { error = "对局未初始化"; return false; }
        return _turnManager.AdvancePlan(playerId, cardUid, out error);
    }

    /// <summary>按 EffectId 找该实例（玩家卡或秘社卡）的激活类效果（找不到 → null）。</summary>
    private static EffectData FindActivationAbility(CardInstance inst, string effectId)
    {
        if (inst == null || string.IsNullOrEmpty(effectId)) return null;
        if (inst.PlayerTemplate?.EffectDataList != null)
        {
            foreach (var e in inst.PlayerTemplate.EffectDataList)
                if (e != null && e.EffectId == effectId
                    && (e.Timing == Script.Data.Effects.EffectTiming.CharacterActivated
                        || e.Timing == Script.Data.Effects.EffectTiming.AttachmentActivated)) return e;
        }
        if (inst.CouncilTemplate?.ActivationOptions != null)
        {
            foreach (var opt in inst.CouncilTemplate.ActivationOptions)
            {
                if (opt?.EffectDataList == null) continue;
                foreach (var e in opt.EffectDataList)
                    if (e != null && e.EffectId == effectId
                        && e.Timing == Script.Data.Effects.EffectTiming.CouncilActivated) return e;
            }
        }
        // 【2026-11-04·地区卡·DQ018】运行期**授予**的能力（如地区卡 DQ018「移动至相邻地区」）不在本卡模板里，
        // 而在 EffectEngine 的授权表（_grantedAbilities）中。不查它 ⇒ 激活时服务端不接管目标地区/代价选择，
        // 退化成同步 ActivateAbility 的确定性兜底（自动选第一个合法地区），玩家失去选择高亮地区的机会。
        // 补查授权表：命中即返回，使 TryBeginActivationChoiceOnline 能路由到 ActivateAbilityWithChoicesAsync。
        foreach (var e in Script.Manager.EffectEngine.Instance?.GetGrantedAbilities(inst)
                 ?? new System.Collections.Generic.List<Script.Data.Effects.EffectData>())
        {
            if (e != null && e.EffectId == effectId
                && (e.Timing == Script.Data.Effects.EffectTiming.CharacterActivated
                    || e.Timing == Script.Data.Effects.EffectTiming.AttachmentActivated)) return e;
        }
        return null;
    }

    /// <summary>
    /// 【K24·玩家目标】发动"以玩家为目标"的激活能力（如 JC111 混沌蝴蝶的两条快速行动）：
    /// 目标由 View 的**独立选择窗口**收集后作为 `targetPlayerId` 传入，与卡目标参数互不冲突。
    /// </summary>
    public bool ActivateAbility(CardInstance source, EffectData data, CardInstance target, int targetPlayerId)
        => EE.ActivateAbility(source, data, target, targetPlayerId);

    /// <summary>
    /// 【K22】发动带"**牺牲一个角色**"代价的激活能力：`sacrificeUid` ＝**发动者自己选择**的被牺牲角色
    /// （由 View 的选择窗口收集；空 → 引擎走确定性兜底第一个合法候选）。
    /// 代价合法性与支付（含"牺牲＝死亡 → 触发死亡时机"）仍在 Controller（`EffectEngine`）收口。
    /// </summary>
    public bool ActivateAbility(CardInstance source, EffectData data, CardInstance target, int targetPlayerId,
        string sacrificeUid)
        => EE.ActivateAbility(source, data, target, targetPlayerId, sacrificeUid, null);

    /// <summary>
    /// 【K15】发动需要"**目标地区**"的激活能力（JC117 移动到目标地区 / JC033① 置于目标地区）：
    /// 	argetAreaId 由 View 的地区选择窗收集，入堆叠时锁定。
    /// </summary>
    public bool ActivateAbility(CardInstance source, EffectData data, CardInstance target, int targetPlayerId,
        string sacrificeUid, string targetAreaId)
        => EE.ActivateAbility(source, data, target, targetPlayerId, sacrificeUid, targetAreaId);

    /// <summary>【K5·JC044②】发动带"移除**固定数量**标志"代价的激活能力：`counterCostUid` ＝发动者选定的那张卡。</summary>
    public bool ActivateAbility(CardInstance source, EffectData data, CardInstance target, int targetPlayerId,
        string sacrificeUid, string targetAreaId, string counterCostUid)
        => EE.ActivateAbility(source, data, target, targetPlayerId, sacrificeUid, targetAreaId, counterCostUid);

    /// <summary>
    /// 【K5·JC055②】发动带"**自本方卡牌上移除 X 个标志**"代价的激活能力：`allocation` ＝ 卡 UID → 移除数量
    /// （由 View 的逐卡分配窗收集，**总和 ≥ 1**）。代价合法性与支付（含"X 作为结算值下发"）在 Controller 收口。
    /// </summary>
    public bool ActivateAbility(CardInstance source, EffectData data, CardInstance target, int targetPlayerId,
        string sacrificeUid, string targetAreaId, System.Collections.Generic.Dictionary<string, int> counterAllocation)
        => EE.ActivateAbility(source, data, target, targetPlayerId, sacrificeUid, targetAreaId, null, counterAllocation);

    /// <summary>【K5·JC055②】"移除标志"代价的**可分配候选**（本方场上带该标志 ≥1 的卡）。</summary>
    public System.Collections.Generic.List<CardInstance> GetCounterCostChoiceCandidates(CardInstance source, EffectData ability)
        => ability?.CounterCost == null
            ? new System.Collections.Generic.List<CardInstance>()
            : (EE.GetCounterCostCandidates(source, ability.CounterCost) ?? new System.Collections.Generic.List<CardInstance>());

    /// <summary>【K5·JC055②】某卡上"可作代价"的标志数（View 显示"共 n 个"用；与支付实现同源）。</summary>
    public int GetMarkerCountOnCard(CardInstance card, EffectData ability)
        => EE.GetMarkerCountOnCard(card, ability?.CounterCost);

    /// <summary>回合开始重置玩家基础行动次数（派遣暗藏/建立资产/先手破平 各 1）。原由 Arena 直接调用 PlayerManager.ResetActionCharges。</summary>
    public void ResetActionCharges(int playerId) => _playerManager.ResetActionCharges(playerId);
}
