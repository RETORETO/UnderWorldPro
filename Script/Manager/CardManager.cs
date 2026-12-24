using Godot;
using System.Linq;
using System;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using System.Collections.Generic;

public partial class CardManager : Node
{
    // ============================================================
    // 单例
    // ============================================================
    public static CardManager Instance { get; internal set; }
    internal RuleSacrificeScheduler RuleSacrifices { get; } = new();

    // ============================================================
    // 事件
    // ============================================================
    /// <summary>卡牌死亡事件，参数为死亡的 CardInstance</summary>
    public event Action<CardInstance> OnCardDied;

    /// <summary>
    /// 卡牌状态变更事件总线。所有影响目标有效性的状态变更（区域移动、暗藏变化、屏障变化）
    /// 统一经此发出，由 TurnManager 订阅并扫描堆叠置目标丢失标记，避免在多处散弹式通知。
    /// 参见 CardChangeKind 注释了解各变更种类的触发点与覆盖的丢失规则。
    /// 注意：事件是类内部资源，外部只能 +=/-=；发事件统一走 NotifyCardStateChanged。
    ///【MVC 收口】原为 static 事件，现改为实例事件：订阅/触发均经 CardManager 实例（Composition Root
    /// 创建的单例）进行，消除进程级全局状态，避免"再来一局"时旧 Arena 订阅残留叠加。
    /// </summary>
    public event Action<CardInstance, CardChangeKind> OnCardStateChanged;

    /// <summary>
    /// 触发 OnCardStateChanged（仅供 CardManager 及状态中枢方法调用，避免外部直接 Invoke 事件）。
    /// </summary>
    public void NotifyCardStateChanged(CardInstance card, CardChangeKind kind)
        => OnCardStateChanged?.Invoke(card, kind);

    /// <summary>
    /// 选目标高光总线（2026-08-07 收口）：进入/退出"选目标"交互时广播合法目标卡 UID 集合。
    /// 参数为合法目标 UID 列表；传 null 或空列表表示清除所有高光（用于窗口打开前清残留、关闭后统一取消）。
    /// View（Arena）订阅后读此集合重绘可选目标黄色高光，Controller 不再直接操作 CardUI 节点（遵循 MVC 红线）。
    ///【MVC 收口】原为 static 事件，现改为实例事件，订阅/触发统一经 CardManager 实例。
    /// </summary>
    public event Action<List<string>> OnTargetSelectionChanged;

    /// <summary>
    /// 触发 OnTargetSelectionChanged（仅供 Controller 协调器调用；View 只读集合重绘，不改 Model）。
    /// </summary>
    public void NotifyTargetSelectionChanged(List<string> uids)
        => OnTargetSelectionChanged?.Invoke(uids);

    // ============================================================
    // 内部数据
    // ============================================================
    private Dictionary<string, CardInstance> _allInstances = new Dictionary<string, CardInstance>();
    private int _nextUID = 1;

    // ---------- 【C/S 化 P3·模块C】UID 观察窗（意图上行收口 ⑥ 残余①）----------
    // 单机模式：本地 _nextUID++ 自增；C/S 模式：建卡经意图上行到服务端权威分配，
    // 客户端用服务端回传的 IntentResult.AssignedUids 建本地投影，避免双 Client 撞 UID。
    // _createWatch 标记"本次意图执行窗口内新建的实例"，供 IntentHub 收集回填。
    private string _lastCreatedUid;
    private bool _createWatch;

    // 区域列表统一由 ZoneManager 管理（单一真相源），本类仅保留实例注册与伤害处理
    private ZoneManager _zoneManager;
    //【MVC 收口】触发广播封装层实例（由 Composition Root 装配注入）
    private TriggerEmitPoints _triggerEmitPoints;

    public void SetZoneManager(ZoneManager zoneManager) => _zoneManager = zoneManager;

    /// <summary>本局 ZoneManager 引用（只读）。供"按区域枚举目标候选"（如 K14 墓地/手牌目标池）复用同一真相源。
    /// 未装配时为 null（调用方需判空）。</summary>
    public ZoneManager ZoneManagerRef => _zoneManager;

    /// <summary>【MVC 收口】注入触发广播封装层（由 GameInitializer 调用）。</summary>
    public void SetTriggerEmitPoints(TriggerEmitPoints emitPoints) => _triggerEmitPoints = emitPoints;
    /// <summary>【2026-10-29·JC105】堆叠管理器（用于死亡流程结束后回填"触发上下文卡版本号"）。</summary>
    public StackManager StackManagerRef { get; set; }

    /// <summary>显式注入的 EffectEngine 引用（静态单例治理：核心逻辑不再依赖 EffectEngine.Instance）。</summary>
    public Script.Manager.EffectEngine EffectEngineRef { get; set; }

    /// <summary>
    /// 【批次 2·多对局隔离】显式注入的 PlayerManager 引用（由 `GameInitializer` 装配时注入）。
    /// 用于目标精筛里的"条件式限制"（如 `AttachedToCharacterIfNoMind` 需查【心】）；
    /// 传入 `TargetValidity.CheckRestrictions`，避免依赖进程级 `TargetValidity.PlayerManagerRef`
    /// （后者在一个服务端进程跑多场对局时只会指向最后一局）。未注入时该链路退回静态兜底（旧路径/单测）。
    /// </summary>
    public PlayerManager PlayerManagerRef { get; set; }

    /// <summary>未显式注入时回退静态 Instance（向后兼容，测试/旧装配路径不因治理而破坏）。</summary>
    private Script.Manager.EffectEngine EE => EffectEngineRef ?? Script.Manager.EffectEngine.Instance;

    public override void _Ready()
    {
        Instance = this;
    }

    /// <summary>
    /// 对局级重置（B2：单场景常驻 + 显式 Reset）。
    /// 由 GameInitializer.ResetMatch 在 EffectEngine.Instance.ResetAll 之后调用（先清空静态效果注册表，
    /// 避免本表清空时旧 UID 与新卡冲突）。
    /// </summary>
    public void Reset()
    {
        _allInstances.Clear();
        _scanSnapshot = null;
        _pendingTraumaDeaths.Clear();
        _nextUID = 1;
        GD.Print("[CardManager] Reset: 卡实例注册表已清空, _nextUID=1");
    }

    // ============================================================
    // 创建
    // ============================================================
    public CardInstance CreateCardInstance(BaseCardData template, int ownerId)
    {
        // 统一入口：为玩家卡模板经 CardEffectFactory 填充效果（幂等，仅首次实际注入）。
        // 覆盖所有创建路径（对局/测试/卡组加载），保证任何实例的 PlayerTemplate.EffectDataList 已就绪。
        if (template is Script.Data.Cards.PlayerCardData p)
            Script.Data.Effects.CardEffectFactory.EnsureEffects(p);

        string customUid = $"inst_{_nextUID++}";
        var instance = new CardInstance(template, customUid);
        // 【2026-11-06·A2】不透明稳定身份：与 UID 同源同序（`_nextUID` 每局重置），
        // 但不随信息隔离被抹掉 —— 客户端靠它判"这还是不是同一张卡"。
        instance.StableId = _nextUID - 1;
        instance.OwnerId = ownerId;
        instance.ControllerId = ownerId;
        // 【XQ 批M·2026-11-04】装配"拥有者级类别改写"读侧钩子（XQ015 爱弗罗德庄园）。
        // 为什么挂在实例创建处而不是 `GameInitializer`：牌库里的实例在**开局前**就已全部建好，
        // 晚于此处的装配会让"牌库/手牌里的牌"读不到改写（正是本卡要覆盖的范围）。
        // 钩子对 `EE` 为空（纯单测/无引擎）返回 None ⇒ 行为与改造前逐字一致。
        instance.ExternalSubCategoryOverride = _categoryOverrideHook ??= (c, sub) =>
            EE?.GetOwnedSubCategoryOverride(c, sub) ?? Script.Game.Entities.SubCategoryOverride.None;
        instance.ExternalSubCategoryAdds = _categoryAddsHook ??= c => EE?.GetOwnedSubCategoryAdds(c);
        instance.ExternalKeywordDenial = _keywordDenialHook ??= (c, kw) => EE?.IsKeywordDenied(c, kw) == true;
        instance.ExternalInspectionViewer = _inspectionHook ??= c => EE?.InspectionViewerFor(c) ?? 0;
        instance.ExternalConditionalPublic = _publicHook ??= HasConditionalPublic;
        RegisterInstance(instance.UID, instance);
        _lastCreatedUid = instance.UID; // 记录最近新建 UID（供意图通道收集）

        // 【MVC 修复】订阅 Model 自身事件并转发到全局总线。
        // 原实现由 CardInstance 直接调用 CardManager.Notify*（Model→Controller 反向依赖）；
        // 现由工厂在实例创建时订阅其 OnStateChanged，转发到全局总线，解除 Model 对 Controller 的编译期耦合。
        // TurnManager/Arena 对 CardManager 总线事件的订阅保持不变，功能无影响。
        // 注（2026-08-11）：原 OnSubCategoriesChanged / OnControllerChanged 两条"目标丢失"总线已删除——
        // 控制者/子类别变化判丢失改由 D16 版本号方案统一覆盖（BumpVersion + 结算比对 TargetVersionId），
        // 不再需要目标相关事件总线。OnStateChanged 仍用于通用状态变更（含 UI 刷新）。
        instance.OnStateChanged += _stateChangedHook ??= NotifyCardStateChanged;

        // 【⑯·2026-11-11】换面中间钩子：属性重建完、`Transformed` 广播**之前**先把引擎侧三本账重注册。
        // 顺序理由见 `CardInstance.AfterTemplateSwap` 的注释（广播会引到死亡复查，新面规则没到位会被误杀）。
        instance.AfterTemplateSwap = RefreshPersistentAfterTransform;

        // 【A13·2026-11-19 用户裁定】正面→背面同样算"离场"：
        // 卡在**场上**被翻成暗藏者时，广播 `OnCardLeft`（在手牌/牌库翻面不算）。
        // 变更前收集离场；同一批次继续收集潜伏和附属死亡。
        instance.BeginFieldVersionDeparture = (c, destination, detach) =>
            _zoneManager?.BeginFieldDeparture(c, destination, detach);
        instance.CovertToFaceDownHook = (c, before) => _zoneManager?.ResolveFaceDownFlip(c, before);
        instance.FaceUpFieldVersionAdvancedHook = (c, before) => _zoneManager?.OfferCoreReturnAfterVersionChange(c, before);

        // 【指示物·2026-11-25 用户口径】"指示物角色/附属**只要改变了版本号**就消失（包括翻面）"。
        // 钩子挂在版本号自增的唯一出口（`CardInstance.AdvanceVersion`）⇒ 迁区/翻面/转变全覆盖；
        // 判据与消失动作都在 Controller 侧（Model 不持有 ZoneManager）。
        instance.VersionAdvancedHook = c => _zoneManager?.VanishTokenOnVersionChange(c);

        // 注意：不再订阅 instance.OnDeath 来驱动死亡流程。
        // 死亡判定统一由 DealDamageToInstance 在写入伤害后显式检测并调用 HandleInstanceDeath，
        // 若此处仍订阅 instance.OnDeath，会导致 HandleInstanceDeath 内部 Invoke OnDeath 时自递归。

        return instance;
    }

    // ============================================================
    // 内部：实例死亡处理（Controller 层死亡流程入口）
    // 由 DealDamageToInstance 在写入伤害后做规则判定调用，不再由 Model 自触发。
    // ============================================================
    private bool HandleInstanceDeath(CardInstance instance, bool combatDamageDeath = false,
        string lethalStrikeSourceUid = null, System.Collections.Generic.IReadOnlyList<string> simultaneousCategories = null,
        bool causedByTrauma = false)
        => ResolveDeathEvent(instance, DeathCause.Damage, CardZone.Graveyard, TriggerContext.NoPlayer,
            combatDamageDeath, ruleSacrifice: false, lethalStrikeSourceUid, simultaneousCategories, causedByTrauma) != null;

    /// <summary>
    /// 死亡原因（死亡是一个**行为**，不是一个"卡从场上进墓地"的动作）。
    /// 触发死亡触发的三种原因：伤害累积致死、被"消灭"、被"牺牲"。
    /// 回手/回牌库（Bounce/撤回/地区赢取送库底）**不是**死亡，不广播。
    /// </summary>
    public enum DeathCause
    {
        Damage,     // 伤害 ≥ 防御上限（上限已扣「创伤标志」；战斗伤害/效果伤害/创伤致死）
        Destroy,    // 被"消灭"（ActionVerb.Destroy）
        Sacrifice,  // 被"牺牲"（ActionVerb.Sacrifice / 激活代价"牺牲本角色"）
    }

    /// <summary>
    /// 【死亡语义·死亡阻止挂接点】供"不会被 A 效果消灭""不会被牺牲"类替代效果实现：
    /// 返回 true = 本次**死亡行为被阻止**（卡留在场上）→ **不广播死亡触发**。
    /// 与 `DamagePreventer` 的区别：本钩子阻止的是"死亡"本身（伤害可能已经落地/消灭已经点名），
    /// `DamagePreventer` 阻止的是"伤害落地"（伤害没发生自然没有死亡）。由具体卡包/效果注册（默认 null = 不阻止）。
    /// 语义要点：**没死就没有死亡触发** —— "A 效果成功生效但卡没死"不属于死亡。
    /// </summary>
    public System.Func<CardInstance, DeathCause, bool> DeathPreventer { get; set; }

    /// <summary>
    /// 【触发语义·死亡唯一入口】按"死亡行为"处理一张场上卡：先广播死亡（此刻卡仍在场上），再按去向离场。
    ///
    /// 关键设计（三条规则）：
    ///  1. **死亡=行为**：伤害致死 / 消灭 / 牺牲 都走本方法 → 死亡触发必然成立；回手/回牌库不走本方法。
    ///  2. **触发条件"卡在场上"在广播时天然成立**：广播发生在离场之前，故死亡触发的生效区判定不需要
    ///     任何"墓地区"声明，也不依赖卡此刻的所在区。
    ///  3. **去向与死亡无关**：`destination` 只决定卡去哪儿（默认墓地）。将来"替代效果"（如"所有卡不进入墓地、
    ///     直接返回卡组"）只需改这里的去向，**死亡触发照常成立**——绝不能用"卡在墓地"当死亡判据。
    /// </summary>
    /// <param name="destination">离场去向（默认墓地；替代效果可改为牌库底/手牌等）。</param>
    /// <returns>
    /// 【FIX03·2026-11-14】本次调用**是否真的产生了死亡**（卡在场上且未被防止）。
    ///  · `false`：实例为空 / 非场上来源（手牌·牌库·墓地·堆叠，不广播死亡）/ 被 `DeathPreventer` 阻止；
    ///  · `true`：死亡已广播，并按 `destination` 完成离场（即使去向被替代成牌库底/手牌，也算死亡成立）。
    /// 供"牺牲"等需要证明真实完成的动作使用；既有调用点忽略返回值即可，行为逐字不变。
    /// </returns>
    public bool ResolveDeath(CardInstance instance, DeathCause cause, CardZone destination = CardZone.Graveyard,
        int causePlayerId = TriggerContext.NoPlayer, bool combatDamageDeath = false)
        => ResolveDeathEvent(instance, cause, destination, causePlayerId, combatDamageDeath, ruleSacrifice: false) != null;

    internal void ResolveRuleSacrifice(CardInstance instance)
        => ResolveDeathEvent(instance, DeathCause.Sacrifice, CardZone.Graveyard,
            TriggerContext.NoPlayer, combatDamageDeath: false, ruleSacrifice: true);

    internal DeathEventVersion ResolveSacrificeCost(CardInstance instance)
        => ResolveDeathEvent(instance, DeathCause.Sacrifice, CardZone.Graveyard,
            TriggerContext.NoPlayer, combatDamageDeath: false, ruleSacrifice: false);

    private DeathEventVersion ResolveDeathEvent(CardInstance instance, DeathCause cause, CardZone destination,
        int causePlayerId, bool combatDamageDeath, bool ruleSacrifice, string lethalStrikeSourceUid = null,
        System.Collections.Generic.IReadOnlyList<string> simultaneousCategories = null, bool causedByTrauma = false)
    {
        if (instance == null) return null;
        int controllerAtDeath = instance.EffectiveControllerId;
        bool wasCharacterAtDeath = !instance.IsCovert && (instance.EffectiveCategoryFlag & CardCategory.Character) != 0;
        CardZone zoneAtDeath = instance.CurrentZone;
        string areaAtDeath = instance.ZoneDetailId;
        bool onField = zoneAtDeath == CardZone.AreaZone || zoneAtDeath == CardZone.AttachedZone
                       || zoneAtDeath == CardZone.SealedZone;

        // 非场上来源（手牌/牌库/墓地/堆叠）→ 不是"死亡"行为：不广播，仅按去向兜底移动。
        if (!onField)
        {
            GD.Print($"[CardManager] {instance.PlayerTemplate?.CardName} 在 {zoneAtDeath} 被{cause}：非场上卡，不产生死亡事件");
            if (destination.IsGraveyardLike() && !zoneAtDeath.IsGraveyardLike())
                MoveCardToGraveyard(instance);
            return null;
        }

        // 【死亡语义·唯一阻止点】替代/防止效果成立时：卡不死、留在场上、**不广播死亡触发**。
        // 典型：「此卡不会因为敌方效果被消灭」「不能被牺牲」；伤害类则由 `DamagePreventer` 在伤害收口处拦下
        // （伤害没落地 → 无死亡，同样不广播）。
        bool destructionPrevented = (cause == DeathCause.Destroy
            || cause == DeathCause.Damage && !causedByTrauma && instance.CurrentDefense > 0)
            && EE?.HasDestructionProtection(instance) == true;
        if (destructionPrevented
            || (!ruleSacrifice && destination.IsGraveyardLike() && EternalCardRule.IsProtectedFromGraveyard(instance))
            || DeathPreventer?.Invoke(instance, cause) == true)
        {
            GD.Print($"[CardManager] {instance.PlayerTemplate?.CardName} 本次死亡({cause})被效果阻止 → 卡留在场上、不产生死亡触发");
            return null;
        }

        if (cause == DeathCause.Destroy)
            _triggerEmitPoints?.CardAction(GameEvent.OnDestroyed, instance, causePlayerId);
        // 【2026-11-25】操作级监听资格：本组（同一原子操作）的**第一次死亡之前**抓一份全场事实。
        // 挂在"第一次死亡"而不是"开锁"上：绝大多数原子操作里没有死亡，惰性抓取零成本；
        // 且此刻该卡尚未离场，与 `BeginDeathBatch` 的"批次开始"口径一致（同批也会死的监听者按此刻算）。
        if (_deathBatchListeners == null && _deathListenerScope)
            _deathBatchListeners = CaptureDeathBatchListeners();
        GD.Print($"[CardManager] 卡牌死亡({cause}): {instance.PlayerTemplate?.CardName} (UID: {instance.UID})，死亡地={areaAtDeath}");

        // 1) 广播死亡（此刻卡仍在场上；候选收集会按 IsDying 把它排除在目标之外）
        DeathEventVersion deathVersion;
        instance.IsDying = true;
        try
        {
            // 【JC124】死亡瞬间的计数器快照（必须在广播**之前**抓）：死亡触发的结算晚于"进墓地"，
            // 而进墓地会 ResetToBaseState() 清空计数器 —— 没有快照则"具哲人石标志的角色死亡时…"类条件永不成立。
            instance.SnapshotCountersAtDeath();
            // 【2026-11-15·用户报障「敌方角色死亡也触发」】死亡瞬间的**控制者**快照：
            // `LastControllerBeforeDeath` 是进墓地时才写的（本方法返回之后），二次死亡会读到上一轮的旧值
            // ⇒ "曾在本方死亡、复活后归敌方"的卡，敌方正身死亡仍被判本方（JC090 实机复现）。
            // 与下面的计数器/关键词快照同一时点：广播之前、世界仍是"死亡那一刻"。
            instance.SnapshotControllerAtDeath();
            // 【2026-09 修复·JC030/JC031】同一原因：离场会清空**运行期授予的子类别**（如 JC030 由
            // "血领域忠诚≥2"授予的「吸血鬼」）⇒ 以子类别为条件的死亡触发在结算复检时恒不成立。
            // 故同样在广播前抓一份"死亡瞬间的当前子类别"快照，供谓词 `DiedVampireCharacter` 读取。
            instance.SnapshotSubCategoriesAtDeath(simultaneousCategories);
            // 【XQ 批B·2026-10-31】死亡地快照：卡文「在**其所在地区**上放置…」需要事后取"它原来在哪"。
            // 进墓地会 `ZoneDetailId = null`，故必须在广播/离场之前记下来（口径见 `LastDeathAreaUid` 注释）。
            instance.LastDeathAreaUid = areaAtDeath;
            // 【JZ011·2026-11-11】死亡瞬间的**结附宿主**快照：附属「牺牲本卡：受此结附的角色获得…」的代价
            // 在入堆叠前支付，结算时 `AttachedTo` 已被 D49 的"附属自身离场"清理置空 ⇒ 结算阶段解析
            // `"结附宿主"` 会落到 null（收益静默丢失）。与上面几个快照同一时点、同一理由。
            instance.SnapshotAttachHostAtDeath();
            // 【S06·2026-11-14】**死亡瞬间的当前有效关键词事实**（灵体/吸血鬼…）：死亡触发的结算在
            // "卡已进墓地"之后，`ResetToBaseState()` 会清运行期授予、光环提供方也可能已离场 ⇒
            // 结算阶段现算 `HasActiveKeyword` 会答"没有"。同一时点、同一理由，广播前抓一份。
            instance.SnapshotKeywordFactsAtDeath();
            // 【WM024·2026-11-28】「若有声望角色**因此效果**死亡」归因：必须在**同一时点**（卡仍在场、
            // 运行期授予尚未被 `ResetToBaseState` 清掉）把"死者是不是声望角色"告诉引擎。
            // 引擎只在**当前正在执行一条袭击动作**时接收（窗口见 `EffectEngine._lethalStrikeTracking`），
            // 其它死亡一律忽略 ⇒ 旧路径逐字不变。
            // 【S05·2026-12-03】同时交出**致死来源卡 UID**：引擎据此核对"这条命是不是本次袭击打的"，
            // 窗口内别的来源造成的同步死亡不能再被算到这次袭击头上。
            EE?.NoteLethalForCurrentStrike(instance, lethalStrikeSourceUid);
            deathVersion = new DeathEventVersion(instance, areaAtDeath, wasCharacterAtDeath, cause == DeathCause.Sacrifice);
            instance.LastSealReturnEvent = null;
            if (instance.SealedCards?.Count > 0)
                deathVersion.ReturnedSeals = instance.SealedCards
                    .Where(c => c != null && c.CurrentZone == CardZone.SealedZone && c.SealedBy == instance)
                    .Select(c => (c, c.VersionId)).ToArray();
            // 【XQ 批M·2026-11-04】死亡回合号（用户口径：「XQ030 可以增加时间戳记录」）。
            // 与上面两个快照同一时点、同一理由：进墓地会 ResetToBaseState，事后就取不到了。
            instance.DiedTurn = EE?.TurnManagerRef?.TurnCount ?? -1;
            instance.OnDeath?.Invoke(instance);   // Model 纯数据死亡事件（供其他订阅方）
            OnCardDied?.Invoke(instance);         // Controller 层既有 C# 事件（UI 订阅）
            // 触发总线：带上"死亡那一刻"的区域/地区（此即规则要求的"触发时所在地区"，与去向无关）
            // 【SYS-01 补项·2026-11-24】同时死亡批次：附上"离场前事实快照"，收集侧据此判定监听资格
            // （同批也会死亡的监听者保有本批原本有效的资格；结果不再取决于冲刷顺序）。
            _triggerEmitPoints?.OnCardDied(instance, instance.ControllerId, zoneAtDeath, areaAtDeath,
                lethalStrikeSourceUid, deathVersion, _deathBatchListeners);
        }
        finally
        {
            instance.IsDying = false;
        }

        var departingAttachments = instance.AttachedCards?.Count > 0
            ? instance.AttachedCards.Where(attachment => attachment != null && ReferenceEquals(attachment.AttachedTo, instance)
                    && attachment.CurrentZone == CardZone.AttachedZone)
                .Select(attachment => new LeftAttachedCardRef(attachment)).ToArray()
            : null;

        // 2) 按去向离场（死亡触发已成立，去向不参与判定）
        switch (destination)
        {
            case CardZone.Deck:
                _zoneManager?.MoveToDeckBottom(instance, instance.OwnerId, false);
                break;
            case CardZone.Hand:
                ReturnCardToHand(instance);
                break;
            case CardZone.ScoreZone:
                _zoneManager?.MoveToScore(instance, instance.OwnerId);
                break;
            default:
                MoveCardToGraveyard(instance, ruleSacrifice);
                break;
        }

        // 只完成本次事件的版本记录，同时供已入栈和还在等待排序的触发读取。
        if (departingAttachments != null)
            foreach (var attachmentRef in departingAttachments)
                if (attachmentRef.Card.AttachedTo == null && attachmentRef.Card.CurrentZone.IsGraveyardLike())
                {
                    attachmentRef.VersionId = attachmentRef.Card.VersionId;
                    attachmentRef.LandedInGraveyard = true;
                }
        deathVersion.DetachedAttachments = departingAttachments;
        if (deathVersion.ReturnedSeals != null)
        {
            deathVersion.ReturnedSeals = deathVersion.ReturnedSeals
                .Where(s => s.Card.CurrentZone == CardZone.Hand && s.Card.ReturnedFromSealHostUid == instance.UID)
                .Select(s => (s.Card, s.Card.VersionId)).ToArray();
            // 非栈调用（如直接结算）仅可读取最近一次死亡；在栈条目始终使用自己的死亡事件。
            instance.LastSealReturnEvent = deathVersion;
        }
        deathVersion.VersionId = instance.VersionId;
        instance.DeathCounterVersion = instance.VersionId;
        EE?.RecordDeathForReturns(instance, controllerAtDeath, areaAtDeath, cause, causePlayerId, combatDamageDeath, wasCharacterAtDeath);
        return deathVersion;
    }

    /// <summary>
    /// 【P1】"消灭"（`ActionVerb.Destroy`）专用入口：等价于 `ResolveDeath(..., DeathCause.Destroy)`。
    /// 保留本方法名以兼容既有调用点；语义见 <see cref="ResolveDeath"/>。
    /// </summary>
    public bool DestroyInstance(CardInstance instance, int causePlayerId = TriggerContext.NoPlayer)
        => ResolveDeath(instance, DeathCause.Destroy, causePlayerId: causePlayerId);

    // ============================================================
    // 计数器
    // ============================================================
    /// <summary>给卡上放标志。
    /// 【NP40·2026-11-17】`suppressEffectKey`（`"卡UID#EffectId"`）＝本次放置**不再收集**那一条效果。
    /// 只有"复制本次标志"（`CopyCounter`）这类由触发自己再放置的场景才需要传，其余调用点不传＝旧行为。
    /// </summary>
    /// <summary>判断标志名是否属于「锁定标志／锁定标记」（引擎双别名统一口径）。</summary>
    public static bool IsLockMarkerName(string type)
        => string.Equals(type, "锁定标志", System.StringComparison.Ordinal)
           || string.Equals(type, "锁定标记", System.StringComparison.Ordinal);

    public void AddCounter(CardInstance instance, string type, int amount = 1, string suppressEffectKey = null,
        int placementActorId = TriggerContext.NoPlayer)
    {
        if (instance == null) return;
        // 【JZ-RF06·2026-11-23】封印守卫要判**本卡是不是封印卡**（`IsSeal`，已进封印区），
        // 不是"本卡上有没有封印"（`IsSealed`＝**宿主**标记）。旧实现拦 `IsSealed` ⇒ 任何带封印的宿主
        // 都写不进卡上标志（JZ045 警用直升机在 JZ062 幻境之茧旁放锁定标志被静默吞掉，日志"+1（当前 0）"）。
        if (instance.IsSeal) return;
        if (amount > 0 && instance.CurrentZone == CardZone.CoreZone && type == GameMarkers.Shield) return;
        if (amount > 0 && instance.CurrentZone == CardZone.CouncilZone)
        {
            amount = System.Math.Min(amount, CouncilMarks.RemainingCounterCapacity(instance, type));
            if (amount == 0) return;
        }
        // 【BH 批4·BH043 蒂亚戈（BH-R08 裁定 A）】「不能被锁定」：仅拦截放置锁定标志动作（含双别名），
        // 不阻止本卡成为目标；被拦截时不写入计数器、不广播 OnMarkerPlaced。
        if (amount > 0 && IsLockMarkerName(type) && instance.HasStaticFlag(StaticKind.CannotBeLocked))
        {
            GD.Print($"[CardManager] ⊘ {instance.PlayerTemplate?.CardName}(UID={instance.UID}) 不能被锁定（CannotBeLocked），阻止放置「{type}」×{amount}");
            return;
        }
        instance.AddCounter(type, amount);
        // 【2026-11-16 创伤模型改造】「防御力标志」/「创伤标志」**直接参与** `CurrentDefense` 计算
        // （`CardInstance.RebuildAttributeFields`）⇒ 实例层的 `AddCounter` 已就地重算，这里不再重复。
        // 但**创伤会压低上限 ⇒ 可能当场致死**（"放置一个创伤标志"也是致死路径，用户口径
        // "伤害+创伤 ≥ 防御即死亡"）：必须在标志落地后立刻补一次死亡判定，否则角色会带着被打穿的
        // 上限继续站在场上，直到下一次受伤才死。
        if (string.Equals(type, CardInstance.TraumaMarkCounter, System.StringComparison.Ordinal) && amount > 0)
            RecheckDeathAfterDefenseDrop(instance, causedByTrauma: true);
        // 【P3·F】卡上标志增减 → 重判"按计数缩放的持续授予"（如 JC045 每有一个时间标志 → 一个黑星）
        ReevaluateMarkerPrerequisites(instance, type);
        // 【P3·K20】卡上标志增减 → 重算"持续失去图标"的受影响集合（JC123：具锁定标记者失去黑星/白星）
        EE?.ReapplyIconSuppressions();
        // 【CQ-F06·MSCQ02】「持续：如有地区上有四个或更多时间标志，毁灭该地区」：时间标志增加后即时检查
        if (amount > 0 && string.Equals(type, "时间标志", System.StringComparison.Ordinal))
            EE?.CheckContinuousAreaTimeMarkerDestroy();
        // 【P1·触发时机接线】卡上标志/指示物放置 → OnMarkerPlaced（此前无发点）。
        // 该时机高频，消费方需防止自指递归。
        if (amount > 0)
        {
            bool first = instance.NoteFirstMarkerThisTurn(EE?.TurnManagerRef?.TurnCount ?? 1);
            _triggerEmitPoints?.OnMarkerPlaced(type, amount, instance.ControllerId, instance.ZoneDetailId, instance, first,
                suppressEffectKey, placementActorId: placementActorId);
        }
    }

    public void RemoveCounter(CardInstance instance, string type, int amount = 1)
    {
        if (instance == null) return;
        instance.RemoveCounter(type, amount);
        // 【2026-11-16 创伤模型改造】「防御力标志」/「创伤标志」被移除 ⇒ 上限回升，实例层已就地重算。
        // 上限回升不会致死（只会更安全），故这里**不**补死亡判定。
        // 【P3·F】卡上标志减少 → 同样重判"按计数缩放的持续授予"
        //（如 JC045 时间标志被移除 → 黑星数额随之减少；归零则整条授予被撤销）
        ReevaluateMarkerPrerequisites(instance, type);
        // 【P3·K20】标志移除 → 重算"持续失去图标"（JC123：标志没了就该恢复黑星/白星）
        EE?.ReapplyIconSuppressions();
    }

    private void ReevaluateMarkerPrerequisites(CardInstance instance, string type)
    {
        int playerId = instance.ControllerId;
        EE?.ReevaluatePrereqs(playerId);
        // WM078 等也依赖附属区内的地区角色或暗藏者。增减标志时同步重判对方的持续效果。
        bool affectsBothSeats = instance.CurrentZone == CardZone.AreaZone
            || (instance.CurrentZone == CardZone.AttachedZone
                && (IsFaceUpAreaCharacter(instance) || IsCovertOnFieldForPaidReveal(instance)))
            || (instance.CurrentZone == CardZone.CouncilZone && CouncilMarks.IsCouncilMark(type));
        if (affectsBothSeats && playerId is 1 or 2)
            EE?.ReevaluatePrereqs(3 - playerId);
    }

    // ============================================================
    // 【转变·2026-11-08】同一张卡换面（不移动、不触发离场/进场）
    // ============================================================
    /// <summary>
    /// 让 <paramref name="card"/> 转变成它的"另一面"（例：MSJZ02 盛夏王廷 → ZHMSJZ02 凛冬王廷）。
    ///
    /// <paramref name="form"/> 为 null 时按当前模板自带的 `AlternateFormPath` / `AlternateFormUid` 解析。
    /// **已经在转变后那一面时再调一次 ⇒ 变回印刷面**（用户口径："转变卡再次转变则变回原来的卡"）。
    /// 返回是否真的发生了换面。
    ///
    /// 语义边界（都由 `CardInstance.ApplyTransform` 保证）：
    ///  · 保留：UID / StableId / 归属与控制 / 所在区 / 结附封印关系 / 卡上标志 / 伤害创伤；
    ///  · 切换：卡名、费用、子类别、魔法领域、基础属性与防御、效果清单（旧面效果立刻失效）。
    /// </summary>
    public bool TransformCard(CardInstance card, BaseCardData form = null)
    {
        if (card == null) return false;

        // 已经在这张卡"转变后"的那一面，且没指定具体面 ⇒ 变回去（卡的第二次转变）。
        if (form == null && card.IsTransformed) return RevertTransform(card);

        form ??= Script.IO.CardTemplateLookup.ResolveAlternateForm(card.Template);
        if (form == null)
        {
            GD.PrintErr($"[CardManager] ⚠ 转变失败：{card.Template?.CardName ?? card.UID} 没有可用的" +
                        "另一面（`AlternateFormPath` / `AlternateFormUid` 都取不到模板）");
            return false;
        }
        return card.ApplyTransform(form);
    }

    /// <summary>把已转变的卡变回印刷面；本来就没转变 ⇒ false。</summary>
    public bool RevertTransform(CardInstance card)
    {
        if (card == null) return false;
        return card.RevertTransform();
    }

    /// <summary>
    /// 【⑯·2026-11-11 用户裁定"转变目前并没有经过任何测试，可以改"】**换面后的持续效果重注册**。
    ///
    /// 旧实现只换模板（`CardInstance.ApplyTransform` → `RefreshAfterTemplateChange`），
    /// **不碰** EffectEngine 的三本账 ⇒ 换面之后：
    ///  · 旧面的持续授予还挂着（如「每有一个时间标志获得一个黑星」换成不带该效果的背面后仍然给黑星）；
    ///  · 旧面的静止规则还留在 `StaticFlags` 里（如「不能被结附」换成不带的背面后仍然拦结附）；
    ///  · **新面的持续/静止效果根本没登记过**（ZHJZ065「防御力＝其上封印牌数」实测转完仍是 0 → 当场判死）。
    ///
    /// 三处按顺序做，顺序不能换：
    ///  ① 注销旧面（`UnregisterPersistent`：还原全部授予 + 清引擎侧静止登记 + 复位动态防御）；
    ///  ② 手工清 `StaticFlags`（`UnregisterPersistent` **不清**这个实例位——它只在离场 `ResetToBaseState` 清）；
    ///  ③ 按新面重新登记（`RegisterPersistent`：重新置 `StaticFlags`、登记持续授予、算动态防御首值）。
    /// 最后再走一次前提重判与属性重建，让"换面"与"其它任何一次状态变化"落在同一口径上。
    /// </summary>
    private void RefreshPersistentAfterTransform(CardInstance card)
    {
        EE?.UnregisterContinuous(card);
        card.ClearStaticFlagsForTransform();
        EE?.RegisterPersistent(card);
        EE?.ReevaluatePrereqs(card.ControllerId);
        card.RebuildAttributeFields();
    }

    // ============================================================
    // 移动（委托 ZoneManager）
    // ============================================================
    public void MoveCardToHand(CardInstance instance)
        => _zoneManager?.MoveToHand(instance, instance.OwnerId);

    /// <summary>
    /// 【开局·调度步骤】把一张牌放回其所有者的牌库底（手牌 → 牌库底）。
    /// 收口到 Controller，保证手牌列表/区域桶/牌库数据层一致（与 `MoveCardToHand` 对称）。
    /// </summary>
    public void MoveCardToDeckBottom(CardInstance instance, int playerId)
    {
        if (instance == null) return;
        EE?.UnregisterContinuous(instance);
        _zoneManager?.MoveToDeckBottom(instance, playerId, false);
    }

    /// <summary>
    /// 退回手牌（MVC 收口）：先由 Controller 重置实例基础状态，再委托 ZoneManager 移动。
    /// 原实现中 View（Arena.ReturnCardToHand）直接调用 instance.ResetToBaseState() 修改 Model，
    /// 现已收口至此，确保 Model 状态变更只经 Controller 发生。
    /// </summary>
    public void ReturnCardToHand(CardInstance instance)
    {
        if (instance == null) return;
        EE?.UnregisterContinuous(instance); // P1：离场还原持续效果
        instance.ResetToBaseState();   // 规则/状态重置归属 Controller，不暴露给 View
        _zoneManager?.MoveToHand(instance, instance.OwnerId);
    }

    /// <summary>
    /// 移动一张已在本方场上的卡到目标地区（**移动**的唯一收口：机动 / 效果移动 / 置换）。
    /// 【JZ-T01·2026-11-23】**返回是否真的发生了移动**：静止规则（"不能移动"）与戒严（禁入）会拒绝，
    /// 旧实现只打日志、`void` 返回 ⇒ 效果引擎的"然后…"从属段照样执行（JZ019 阿卡迪亚之桥的仙灵
    /// 留在原地却拿到【黑刀】）。调用方（`EffectEngine` 的 `Move`）据此决定后段是否执行。
    /// </summary>
    public bool MoveCardToArea(CardInstance instance, string areaDetailId, int entryControllerId = -1,
        bool enterTapped = false)
    {
        if (instance?.CurrentZone == CardZone.AttachedZone && instance.IsExertingEffects
            && MapInstanceToTargetKind(instance.AttachedTo) == TargetKind.Character
            && EE?.IsTextBlank(instance) != true && instance.HasStaticFlag(StaticKind.CannotMoveWhileAttached))
            return false;

        // 【P3·K4】"不能移动"静止规则（JC121 空鸣御守前缀；用户口径 A18/A19）：
        //  · 仅**未结附于角色**时生效（结附后本卡随宿主一起移动，本条不适用）；
        //  · 覆盖机动 / 效果移动 / 置换（它们全部经本方法这一个收口）。
        // 【2026-09 用户口径·通用】印刷规则**只在场上提供**：该卡必须**此刻在场**（争夺区/附属区且正面），
        // 否则不拦——例如"从墓地/手牌放置进场"（JC085 墓地行动、检索"进场"、`PutToArea`）不是"移动"，
        // 且卡不在场时其印刷规则本就不生效（此前无此门禁 ⇒ 在墓地/手牌里的 JC121 会被误拦）。
        if (instance != null
            && instance.IsExertingEffects
            && EffectEngine.Instance?.HasPrintedStaticKind(instance, Script.Data.Effects.StaticKind.CannotMoveWhileUnattached) == true
            && instance.AttachedTo == null)
        {
            GD.Print($"⛔ [CardManager] {instance.PlayerTemplate?.CardName} 未结附于角色 → 「不能移动」，拒绝移动到 {areaDetailId}");
            return false;
        }
        // 【WM096·2026-12-01】「**受此结附的角色**不能移动」（琥珀囚笼）：锁在**宿主**身上，
        // 判据与"不能参与对抗 / 行动能力不能发动"同一份（`EffectEngine.IsHostLocked`）。
        // 只拦**已经在场上**的卡：从墓地/手牌放置进场不是"移动"（与上面 JC121 的门禁同口径）。
        if (instance != null && instance.CurrentZone == CardZone.AreaZone
            && EffectEngine.Instance?.IsHostLocked(instance) == true)
        {
            GD.Print($"⛔ [CardManager] {instance.PlayerTemplate?.CardName} 受琥珀囚笼类结附 → 「不能移动」，拒绝移动到 {areaDetailId}");
            return false;
        }
        // 【P3·K21·JC064 戒严】"**所有非【国家机构】的角色牌…也不能移动进入本地区**"（用户口径 A19：
        // "移动"**涵盖机动 / 效果移动 / 置换**）——本方法是三者**唯一收口**，故在此拦：
        //  · 只拦**角色牌**（卡文"角色牌"）；
        //  · 只拦"**移动进入**"＝该卡**此刻已在场上**（争夺区）的位置变更；从墓地/手牌/牌库的**放置进场**
        //    （如"操控死尸"）按 FAQ **放行**；**秘密派遣**走 `TurnManager.DeployCovert`→`ZoneManager.MoveToArea`，
        //    不经本方法，同样放行（FAQ 原文允许）。
        if ((instance.EffectiveCategoryFlag & CardCategory.Character) != 0
            && instance.CurrentZone == CardZone.AreaZone
            && EffectEngine.Instance?.IsEntryBlockedByOrgRule(instance, areaDetailId) == true)
        {
            GD.Print($"⛔ [CardManager] {instance.PlayerTemplate?.CardName} 受『戒严』类静止规则限制，拒绝移动进入 {areaDetailId}");
            return false;
        }
        // 机动移动按控制者归属（ControllerId），维持控制者不变。
        _zoneManager?.MoveToArea(instance, areaDetailId, entryControllerId > 0 ? entryControllerId : instance.ControllerId,
            enterTapped: enterTapped);
        return instance != null && instance.CurrentZone == CardZone.AreaZone;
    }

    /// <summary>
    /// 暗藏者现身入栈：将卡从当前区移入堆叠区（不重置状态，卡已在入栈前翻面为正面）。
    /// 按控制者(ControllerId)归属堆叠区玩家，与 MoveCardToArea 的归属语义一致（D32）。
    /// 入栈期间 CurrentZone=Stack，结算时 MoveToArea 会因 fromZone!=AreaZone 自然触发 EnterTrigger。
    /// </summary>
    public void MoveCardToStack(CardInstance instance)
        => _zoneManager?.MoveToStack(instance, instance.ControllerId, duringReveal: true);

    /// <summary>
    /// 把卡本体移入堆叠区并清除离开原区时应重置的状态。
    /// 打出者操控堆叠中的牌。回墓使用拥有者，入栈和随后的进场使用打出者。
    /// </summary>
    public void MoveCardToStackForPlay(CardInstance instance, int playerId)
    {
        if (instance == null) return;
        EE?.UnregisterContinuous(instance);
        _zoneManager?.MoveToStack(instance, playerId, resetToBaseState: true);
    }

    /// <summary>
    /// 暗藏者"现身"（Reveal，背面→正面揭示）：规范化行为封装。
    /// 不移动地区（卡仍在原争夺区），但按规则需触发进场类效果：
    ///   1) 复位为基础状态并解除暗藏（IsCovert=false，与正常打出一致）；
    ///   2) 广播 EnterTrigger   → 触发"进场触发(EnterTrigger)"；
    ///   3) 广播 UncoverTrigger → 触发"现身触发(UncoverTrigger)"；
    /// 两类时机经 TriggerRegistry 分别收集（D37+：现身复用进场触发链 + UncoverTrigger 时机）。
    /// 注：争夺区→争夺区移动（机动/夺控）不触发本行为，详见 ZoneManager.MoveToArea。
    /// </summary>
    public bool RevealCard(CardInstance instance)
    {
        if (instance == null) return false;
        if (!instance.IsCovert) return false;   // 本就正面/非暗藏，无需现身（幂等保护，避免重复触发）
        if (EE?.IsRevealBlocked(instance) == true) return false;

        if (EE?.TurnManagerRef?.PayEffectRevealTax(instance) == false) return false;

        bool wasCovertOnField = IsCovertOnFieldForPaidReveal(instance);
        // 【需求3·翻面统一清理】翻正面 = 版本号变动 ⇒ 宿主关系脱离：附属进各自拥有者墓地、
        // 封印卡回各自拥有者手牌（与 GM `flip` 命令同口径；收敛 PM 里两份私有实现）。
        _zoneManager?.DetachHostRelations(instance);
        // 【需求1①】保留横置：角色横置翻面后仍横置、重置翻面后仍重置（preserveTapped:true）；
        // 指示物 / 运行期授予 / 伤害等其余属性照常重置。
        instance.ResetToBaseState(preserveTapped: true);
        // 【K13/P3·E】`ResetToBaseState` 会**清空运行期授予**（含光环授予：如 JC038 授予的"袭击"）——
        // 复位后必须立即按当前场上重算光环，否则"现身即丢失光环授予"（且光环登记表仍以为已授予，不会自动补回）。
        EE?.ReevaluateAuras(instance.ControllerId);
        string areaId = instance.ZoneDetailId ?? "";

        // 【FIX08·2026-11-14】**现身也吃「混乱」**（用户 2026-11-07 原话：「…不论有没有选择目标地区，
        // 还是**现身触发**，还是通过别的卡置入地区，都随机进入地区（还是有概率随机进入原本的地区）」；
        // 2026-11-22 复核再次确认：从手牌打出 / 翻面现身 / `move` 命令都算"进入地区"，指定落点不作数）。
        //
        // 为什么不能靠 `ZoneManager.MoveToArea`：那里的混乱判据是 `ConfusionEntryRule.IsEntry(from, to)`
        // （`fromZone != AreaZone`），而"现身"是**原地翻正**（AreaZone → AreaZone）⇒ 整段被跳过。
        // 这里复用同一个 `ResolveLanding`（同一随机源、同一"含原地区"池、同一戒严过滤），
        // 只把"是否进入"的判据换成"现身"，随机口径完全一致（不重掷两次、不额外广播进场/离场）。
        string intendedArea = areaId;
        if (instance.CurrentZone == CardZone.AreaZone && ConfusionEntryRule.HasConfusion(instance, EE))
        {
            var allAreas = EE?.TurnManagerRef?.AreaManagerRef?.GetOrderedAreaUids();
            string landing = ConfusionEntryRule.ResolveLanding(instance, intendedArea, allAreas,
                EE?.TurnManagerRef?.RandomSource,
                a => EE?.IsEntryBlockedByOrgRule(instance, a) == true, EE);   // FAQ：不能随机进入戒严地区
            if (!string.Equals(landing, intendedArea, System.StringComparison.Ordinal))
            {
                GD.Print($"[CardManager] 🌀 混乱（现身）：{instance.PlayerTemplate?.CardName} 原地区 {intendedArea} → 随机改为 {landing}");
                // 静默改地区：不经过 `MoveToArea` ⇒ 不伪造额外离场/进场、不重复广播、不重掷随机
                instance.ZoneDetailId = landing;
                ZoneManager.SyncAttachedArea(instance, landing);
                areaId = landing;

                // 【SYS-02·2026-11-24】落点变了 ⇒ **光环必须按最终地区重算**。
                // 上面那次 `ReevaluateAuras` 发生在本卡离开原地区之前，用的是**旧落点**；
                // 「所有本地区的【死】角色获得迟缓」这类**按地区取范围**的授予若沿用旧落点，
                // 就会出现"混乱进了光环区却不横置 / 离开了光环区却被横置"（用户口径：按最终落点判）。
                EE?.ReevaluateAuras(instance.ControllerId);
            }
        }

        // 现身 = 复用进场触发链 + 广播现身触发（D39 薄封装）；地区上下文＝**最终**地区（混乱改判后的）
        // 【JZ-RF01·2026-11-23】效果现身（`RevealCard`）同样要吃「迟缓」：它不经过 `ZoneManager.MoveToArea`
        // （原地翻正，AreaZone→AreaZone），旧实现只保留旧横置、重算光环、处理混乱就直接广播两类触发
        // ⇒ 迟缓角色被效果置入/现身时**不横置**（与"进场即横置"的卡文不符，用户实测 JZ017）。
        // 位置与 `MoveToArea` 同款：必须在 `ReevaluateAuras`（光环授予的迟缓此刻才算得出来）之后、
        // 最终落点已定（"本地区【死】角色获得迟缓"按落点判）之后、**两类触发广播之前**（触发要看到已横置）。
        SlowKeywordRule.ApplyOnEntry(instance);
        if (wasCovertOnField) EE?.TurnManagerRef?.RecordHistoryEffectFlip(instance, areaId);
        if (wasCovertOnField) _triggerEmitPoints?.OnPlayedByEffectReveal(instance);
        _triggerEmitPoints?.EnterTrigger(instance, instance.ControllerId, areaId);
        _triggerEmitPoints?.UncoverTrigger(instance, instance.ControllerId, areaId);
        // 【2026-09·领袖口径】在**原地翻为正面**（非"回地区"路径，故不会经过 `OnCardEnteredArea`）时，
        // 该卡的"正面在场"状态刚成立 ⇒ 由领袖唯一性规则重新收敛：
        // "至多 1 个领袖"只统计正面领袖（`LeadersOnField` 跳过暗藏），因此此刻才需要检查是否超限。
        // 【2026-10-27·规则 13.2.1】翻正 = 从"不参与死亡判定"变成"参与" ⇒ 先补一次**进场致命状态扫描**：
        // 防御力 0 的暗藏者翻正后立刻进墓地（否则 0 防御角色能靠暗藏躲过判死）。顺序与 `OnCardEnteredArea` 一致：
        // 判死 → 领袖 → 独有（已进墓地的卡不再参与名额收敛）。
        // 【2026-11-01·道途同口径】暗藏道途不占"至多 1 个道途"名额（`PathRule.PathsOnField` 跳过 IsCovert），
        // 翻正后才计入 ⇒ 必须在这里补一次收敛（`PathRule` 的常规消费点 `OnPostMove` 不会因"原地翻面"触发）。
        if (instance.CurrentZone == CardZone.AreaZone)
        {
            if (CheckLethalOnEntry(instance)) return true;
            LeaderRule.EnforceOnEntry(instance, this, EE);
            UniqueRule.EnforceOnEntry(instance, this, EE);
            PathRule.EnforceOnEntry(instance, this, EE);
            // 【2026-11-22 用户口径】「因混乱进入仅有自身单独存在的地区 ⇒ 消灭自身」是**错误解读**，
            // 现身版本与 MoveToArea 版本一并删除（混乱只改落点，不附带消灭）。
        }
        return true;
    }

    public void MoveCardToGraveyard(CardInstance instance, GraveyardEntryCause cause = GraveyardEntryCause.Unknown,
        bool? byEffect = null, int originPlayerId = TriggerContext.NoPlayer)
        => MoveCardToGraveyard(instance, ruleSacrifice: false, cause, byEffect, originPlayerId);

    private void MoveCardToGraveyard(CardInstance instance, bool ruleSacrifice,
        GraveyardEntryCause cause = GraveyardEntryCause.Unknown, bool? byEffect = null,
        int originPlayerId = TriggerContext.NoPlayer)
    {
        if (instance == null) return;
        if (!ruleSacrifice && EternalCardRule.IsProtectedFromGraveyard(instance)) return;
        EE?.UnregisterContinuous(instance); // P1：离场还原持续效果
        _zoneManager?.MoveToGraveyard(instance, instance.OwnerId, ruleSacrifice, cause, byEffect, originPlayerId);
    }

    // ============================================================
    // 查询（委托 ZoneManager）
    // ============================================================
    public List<CardInstance> GetHandCards()
        => _zoneManager != null ? _zoneManager.GetZoneCards(CardZone.Hand, 0) : new List<CardInstance>();
    public List<CardInstance> GetAreaCards()
        => _zoneManager != null ? _zoneManager.GetZoneCards(CardZone.AreaZone, 0) : new List<CardInstance>();
    public List<CardInstance> GetGraveyardCards()
        => _zoneManager != null ? _zoneManager.GetGraveyardCards(0) : new List<CardInstance>();
    // Snapshot membership and order only. Card state stays live. Nested scans keep
    // their old membership even when a callback adds or removes an instance.
    private IReadOnlyList<CardInstance> _scanSnapshot;

    // These callbacks capture the manager, never an individual card. Resolve EE
    // at invocation time so attaching or resetting the engine remains safe.
    private Func<CardInstance, string, SubCategoryOverride> _categoryOverrideHook;
    private Func<CardInstance, IList<string>> _categoryAddsHook;
    private Func<CardInstance, string, bool> _keywordDenialHook;
    private Func<CardInstance, int> _inspectionHook;
    private Func<CardInstance, bool> _publicHook;
    private Action<CardInstance, CardChangeKind> _stateChangedHook;
    internal IReadOnlyList<CardInstance> ScanInstances()
        => _scanSnapshot ??= GetAllInstances().AsReadOnly();

    private void RegisterInstance(string uid, CardInstance card)
    {
        _allInstances[uid] = card;
        _scanSnapshot = null;
    }

    public CardInstance GetInstance(string uid) => _allInstances.GetValueOrDefault(uid);

    internal void ForgetExiledInstance(CardInstance instance)
    {
        if (instance?.CurrentZone == CardZone.Exiled && ReferenceEquals(GetInstance(instance.UID), instance))
        {
            _allInstances.Remove(instance.UID);
            _scanSnapshot = null;
        }
    }

    /// <summary>只解析公开位置的秘密计划占位，不反查隐藏手牌/牌库。</summary>
    public string ResolvePublicTargetUid(string uid)
    {
        if (string.IsNullOrEmpty(uid) || !uid.StartsWith(Script.Net.SnapshotFilter.HiddenUidPrefix, StringComparison.Ordinal)) return uid;
        foreach (var card in GetAllInstances())
            if (card.IsPlanFaceDown && card.CurrentZone == CardZone.AttachedZone
                && Script.Net.SnapshotFilter.MakeHiddenRef(global::ZoneManager.ProjectCard(card, CardZone.AttachedZone, -1), 0).Uid == uid)
                return card.UID;
        return uid;
    }

    private bool HasConditionalPublic(CardInstance card)
        => InherentKeywordRule.HasCouncilGatedPublic(card, _zoneManager);

    // ---------- 【C/S 化·第一批】快照重建：按权威态 ZoneCardRef 恢复实例运行时字段 ----------
    /// <summary>
    /// 与 ZoneManager.ApplySnapshot 配套：以 UID 为键取已存在实例，覆盖其运行时状态（不触发规则事件，
    /// 纯数据还原）。实例正常必已由牌库/卡组加载阶段建好（快照永远晚于建实例），故正常路径不新建；
    /// 极端竞态（如重连时服务端 UID 与本地自增 UID 对不齐、或快照先于卡组加载到达）走 <see cref="ResolveInstance"/> 自愈。
    /// 设计约束：对单机零影响（单机不调用本方法），复用既有实例避免 UID 漂移。
    /// 拆分 ResolveInstance 的目的：纯托管 Server 内核路线可重载该解析方法（改为从 CardTemplateData JSON 建实例），
    /// 而本方法的"运行时字段覆盖"逻辑对两条路线通用、不被推翻。
    /// </summary>
    public CardInstance RebuildFromRef(Script.Net.ZoneCardRef r)
    {
        if (r == null) return null;

        // 【Phase B 信息隔离·统一入口】隐藏占位（对手手牌/牌库、地区牌堆）不依赖模板库解析：
        // 在调用 ResolveInstance 之前统一处理，保证任何子类 override（跨进程客户端/测试替身/未来纯托管）
        // 都能正确得到占位实例，且不会因 TemplateUid 为空而走模板查找（历史上会抛 Dictionary key 为空）。
        // 占位 UID 稳定 → 跨快照复用同一实例。
        bool publicCovert = r.IsHidden && r.IsCovert && r.Zone == CardZone.AreaZone;
        if (r.IsHidden && !publicCovert)
        {
            var existed = GetInstance(r.Uid);
            var hidden = existed ?? new CardInstance(null, r.Uid);
            hidden.IsHidden = true;
            hidden.StableId = r.StableId;   // 【A2】占位也带稳定身份（跨隐藏区配对用）
            hidden.OwnerId = r.OwnerId;
            hidden.ControllerId = r.ControllerId;
            hidden.CurrentZone = r.Zone;
            hidden.ZoneDetailId = r.ZoneDetailId;
            if (r.IsPlanFaceDown && r.Zone == CardZone.AttachedZone)
            {
                hidden.IsPlanFaceDown = true; hidden.IsAttached = r.IsAttached;
                hidden.SyncVersion(r.VersionId);
            }
            if (existed == null) RegisterInstance(r.Uid, hidden);
            return hidden;
        }

        var inst = publicCovert ? ResolvePublicCovert(r) : ResolveInstance(r);
        if (inst == null)
        {
            GD.PrintErr($"[CardManager] RebuildFromRef: 无法解析实例 UID={r.Uid}（模板 {r.TemplateUid}），已跳过");
            return null;
        }
        if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("B resolved", r.Uid ?? "null");
        // 【转变·2026-11-08】换面同步：快照里的 `TemplateUid` 是**当前面**（转变后就是 ZH 那张），
        // `BaseTemplateUid` 是**印刷面**。客户端同一 UID 的实例可能停在别的面（或本身就是从 ZH 模板新建的），
        // 故一律按引用重建"双面账本"，再让 `IsTransformed` 决定 UI 是否倒置。
        // 只改账本、不发事件（本方法整体是"纯覆盖，不触发 OnStateChanged"）。
        if (!string.IsNullOrEmpty(r.TemplateUid))
        {
            var baseTmpl = Script.IO.CardTemplateLookup.ResolveByUid(r.BaseTemplateUid);
            if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("B base-tpl", r.Uid ?? "null");
            if (r.IsTransformed)
            {
                var formTmpl = string.Equals(r.TemplateUid, r.BaseTemplateUid, System.StringComparison.Ordinal)
                    ? baseTmpl
                    : Script.IO.CardTemplateLookup.ResolveByUid(r.TemplateUid);
                if (formTmpl != null)
                    inst.RestoreTemplateProjection(baseTmpl ?? inst.BaseTemplate, formTmpl);
                else
                    GD.PrintErr($"[CardManager] ⚠ 转变同步失败：{r.Uid} 的当前面模板 {r.TemplateUid} 解析不到");
            }
            else if (inst.IsTransformed || (inst.BaseTemplate != null && baseTmpl != null
                     && !ReferenceEquals(inst.BaseTemplate, baseTmpl)))
            {
                inst.RestoreTemplateProjection(baseTmpl ?? inst.BaseTemplate, null);
            }
        }

        inst.ExternalConditionalPublic = _publicHook ??= HasConditionalPublic;

        // 【CQ005·2026-11-30】复制品同步：服务端说"它现在是某张卡的复制品"时，客户端按同一个来源模板
        // （＋保留的能力 ID）重建实例私有副本。**必须先于**下面的运行时字段覆盖：副本决定基础属性/子类别/领域，
        // 随后快照里的 `Current*`/`SubCategories`/`MagicDomains` 再覆盖上去（与服务端一致）。
        if (!string.IsNullOrEmpty(r.CopySourceTemplateUid))
        {
            var copyForm = Script.IO.CardTemplateLookup.ResolveByUid(r.CopySourceTemplateUid) as PlayerCardData;
            if (copyForm == null)
            {
                GD.PrintErr($"[CardManager] ⚠ 复制品同步失败：{r.Uid} 的复制来源模板 {r.CopySourceTemplateUid} 解析不到");
            }
            else
            {
                EffectData retained = null;
                if (!string.IsNullOrEmpty(r.CopyRetainedEffectId))
                {
                    var ownForm = inst.BaseTemplate as PlayerCardData;
                    if (ownForm?.EffectDataList != null)
                        foreach (var e in ownForm.EffectDataList)
                            if (e != null && string.Equals(e.EffectId, r.CopyRetainedEffectId, System.StringComparison.Ordinal))
                            { retained = e; break; }
                }
                inst.RestoreCopyProjection(copyForm, retained);
            }
        }
        else if (inst.IsCopying)
        {
            inst.RestoreCopyProjection(null, null);   // 服务端已不是复制品（离场复位/被清除）
        }

        // 同步运行时字段（纯覆盖，不触发 OnStateChanged，避免重建过程刷 UI/误判目标丢失）
        inst.OwnerId = r.OwnerId;
        inst.ControllerId = r.ControllerId;
        // 【B-JC114-3·2026-10-30 用户实测】**所在区域**也必须随引用还原：
        // 选择窗（`CardPickWindow`/`CardMultiPickWindow`）每张候选下方用 `CardZoneLabel.Describe`
        // 读 `CurrentZone` 画"XX的手牌/牌库/墓地…"。此前只有隐藏占位分支写了区域，
        // 真卡分支不写 ⇒ 新建实例停在默认 `CardZone.Deck` ⇒ JC114 查对手手牌时，
        // 弃牌选择窗把**手牌**标成"蓝方的牌库"。
        // 引用一律由 `ZoneManager.ProjectCard(card, card.CurrentZone, …)` 现取，即权威当期区域；
        // 单进程回环复用同一实例时等价于"照抄自己"，无副作用。
        inst.CurrentZone = r.Zone;
        inst.ZoneDetailId = r.ZoneDetailId;
        inst.StableId = r.StableId;   // 【A2】跨进程客户端：稳定身份由服务端下发
        inst.IsCovert = r.IsCovert;
        inst.IsSealed = r.IsSealed;
        inst.IsAttached = r.IsAttached;
        inst.IsSeal = r.IsSeal;
        inst.IsSealedFaceDown = r.IsSealedFaceDown;   // 【P2】背面朝上封印：影响客户端可见性（非规则）
        inst.IsPlanFaceDown = r.IsPlanFaceDown;       // 【秘密计划】背面朝上的计划：影响客户端可见性（非规则）
        inst.InspectionViewerId = r.InspectionViewerId;
        inst.ChosenSubCategory = r.ChosenSubCategory ?? "";
        inst.RememberedPrintedCost = r.RememberedPrintedCost;
        inst.RememberedMagicDomain = r.RememberedMagicDomain;
        inst.ProjectedSpirit = r.SpiritActive;
        inst.ProjectedBarrier = r.BarrierActive;
        inst.HasGuard = r.HasGuard;                   // 【P3】屏障：影响客户端本地目标合法性判定
        inst.IsTapped = r.IsTapped;
        inst.MagicDomains.Clear();
        if (r._magicDomains.Existing != null) inst.MagicDomains.AddRange(r._magicDomains.Existing);
        inst.EnteredThisTurn = r.EnteredThisTurn;
        inst.AbilityUsedThisTurn = r.AbilityUsedThisTurn;
        // 【K23】每回合每能力使用次数随快照下行（客户端 `CanActivate` 与服务端同解，否则"已达上限仍高亮"）
        inst.RestoreAbilityUses(r);
        // 【P05·2026-11-13】"下一次…时"的机会态随快照下行（同款：客户端收集侧与服务端同解）
        inst.SetOpportunitiesThisTurn(r._opportunityIds.Existing);
        inst.IsHidden = r.IsHidden && !publicCovert;
        inst.SyncVersion(r.VersionId);
        if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("B fields", r.Uid ?? "null");

        // 【2026-10-20】指示物/标志计数随快照还原（客户端卡面角标要显示它）。
        // 全量覆盖：快照是权威态，不能"只加不减"，否则移除指示物后客户端角标会留在旧值。
        inst.ClearCounters();
        if (r._counters.Existing != null)
            foreach (var kv in r._counters.Existing)
                if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0) inst.AddCounter(kv.Key, kv.Value);
        // 【2026-11-16 创伤模型改造】数值字段必须**在指示物还原之后**直写，理由有两条：
        //  ① `ClearCounters` / 「防御力标志」「创伤标志」的 `AddCounter` 都会走 `RebuildAttributeFields`
        //     （防御按"印刷＋授予＋标志 − 创伤"重算），而此刻 `GrantedAttributes` 还没通过
        //     `RestoreProjectedState` 落位 ⇒ 先写会被这次重算冲掉（客户端"有 +N 防御但卡面没加上"）；
        //  ② 重算是**整组** `Current*`（调查/战斗/势力/防御一起回落到模板）⇒ 连"调查 2 / 力量 5"
        //     这类纯快照值也会被清成 0（实测 `NetP1Batch1Tests` 快照往返两条红）。
        // 快照是权威态，故 Damage/Trauma 与四个 `Current*` 一律在最后以 `r.*` 为准。
        // 【2026-11-19·R12】"失去所有［X］"失去层同理必须在**这四个数值之前**落位：
        // `RestoreIconLosses` 内部会 `RebuildAttributeFields()`（整组回落模板），放在后面写会把
        // 快照里的 "调查 2 / 力量 5" 直接冲成 0（`NetP1Batch1Tests` / `SnapshotRoundTripTests` 立红）。
        // 它只负责把**集合**搬过来，随后的重算结果照旧由 `r.*` 覆盖。
        inst.RestoreIconLosses(r.IconLossAttrs);
        inst.RestoreProjectedIconCounts(r.FinalIconCounts);
        inst.Damage = r.Damage;
        inst.Trauma = r.Trauma;          // 派生自「创伤标志」：此处与上面还原的标志数一致，幂等
        inst.CurrentInvestigation = r.CurrentInvestigation;
        inst.CurrentStrength = r.CurrentStrength;
        inst.CurrentPower = r.CurrentPower;
        inst.CurrentDefense = r.CurrentDefense;

        // 【P1·运行时状态投影补全】静止标记 / 当前子类别 / 运行时授予 / 先手值：
        // 客户端不运行 EffectEngine，这些状态必须由快照带过来，客户端上的判定与展示才与服务端同解。
        // （单进程回环复用同一实例时等价于"照抄自己"，无副作用；真跨进程则把服务端真值搬过来。）
        List<StaticKind> staticFlags = r._staticFlags.Existing is { Count: > 0 } ? new(r._staticFlags.Existing.Count) : null;
        if (staticFlags != null)
            foreach (var f in r._staticFlags.Existing) staticFlags.Add((StaticKind)f);
        inst.RestoreProjectedState(staticFlags, r._subCategories.Existing, r._removedSubCategories.Existing, r._grantedKeywords.Existing, r._grantedIcons.Existing,
            r._grantedAttributes.Existing, r.CurrentFirstStrikeInvestigation, r.CurrentFirstStrikeStrength,
            r.CovertPowerSuppressed);   // 【B-JC123-1】暗藏者"规则势力被抑制"
        if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("B projected", r.Uid ?? "null");
        // 【P3·K4】实例级形态覆盖（JC027/JC028）：类别位/卡名/印刷效果失活 随快照还原（客户端判定同解）
        if (r.CategoryFlagOverride != 0 || !string.IsNullOrEmpty(r.CardNameOverride) || r.PrintedEffectsSuppressed)
            inst.ApplyFormOverride((CardCategory)r.CategoryFlagOverride, r.CardNameOverride,
                r.PrintedEffectsSuppressed, zeroPrintedStatistics: false, formEffects: null);

        return inst;
    }

    private static PlayerCardData _publicCovertTemplate;

    private CardInstance ResolvePublicCovert(Script.Net.ZoneCardRef r)
    {
        _publicCovertTemplate ??= new PlayerCardData
        {
            UID = "__public_covert",
            CardName = "暗藏者",
            CategoryFlag = CardCategory.Character,
            _effectsInjected = true,
        };
        var card = GetInstance(r.Uid);
        if (card == null)
        {
            card = new CardInstance(_publicCovertTemplate, r.Uid);
            RegisterInstance(r.Uid, card);
        }
        else if (!ReferenceEquals(card.BaseTemplate, _publicCovertTemplate))
        {
            card.RestoreTemplateProjection(_publicCovertTemplate, null);
            card.ClearFormOverride();
        }
        return card;
    }

    /// <summary>
    /// 【C/S 化·第一批·兜底自愈】把快照 ZoneCardRef 解析成本局 CardInstance。
    /// 解析策略（Godot 侧，按"尽量复用已建实例"原则，避免引入模板库依赖死链）：
    ///  1) 首选：_allInstances 中直接命中 r.Uid（正常路径，快照晚于加载）；
    ///  2) 兜底：遍历 _allInstances，找一个"同 TemplateUid 且仍处于 Deck 区域（尚未被本轮快照归位）"的空闲实例，
    ///     复用其身份并把 UID 重置为权威态 r.Uid（覆盖本地自增错位），使其后续被 ApplySnapshot 正确归位。
    ///  3) 仍失败：返回 null，由调用方跳过该卡（纯托管路线可重载本方法从 JSON 模板补建）。
    /// 注意：本方法不写运行时字段（那是 RebuildFromRef 的职责），只负责"拿到正确的实例对象"。
    /// </summary>
    protected virtual CardInstance ResolveInstance(Script.Net.ZoneCardRef r)
    {
        // 1) 直接命中
        var hit = GetInstance(r.Uid);
        if (hit != null) return hit;

        // 注：隐藏占位（r.IsHidden）已在 RebuildFromRef 中统一处理，不会进入本方法，
        // 故此处无需再判 IsHidden（避免多处重复实现，也不要求子类 override 自行处理）。

        // 2) 同模板空闲实例复用（覆盖重连 UID 错位竞态）
        foreach (var cand in _allInstances.Values)
        {
            if (cand == null) continue;
            if (cand.Template?.UID != r.TemplateUid) continue;
            // 仅复用仍躺在牌库、且 UID 尚未被本轮快照认领的卡（避免复用已归位的卡造成双归位）
            if (cand.CurrentZone == Script.Enums.CardZone.Deck && GetInstance(r.Uid) == null)
            {
                cand.SetUid(r.Uid);
                RegisterInstance(r.Uid, cand); // 以权威 UID 重新登记（旧自增 UID 键可忽略，重连后整表将被 ApplySnapshot 重置）
                GD.Print($"[CardManager] ResolveInstance: 自愈复用同模板空闲实例（模板 {r.TemplateUid} → 权威UID {r.Uid}）");
                return cand;
            }
        }

        // 3) 仍失败
        return null;
    }

    /// <summary>
    /// 【C/S 化·跨进程】供子类（如客户端独立 CardManager）在 ResolveInstance 从模板新建实例后调用：
    /// 把实例的 UID 重置为服务端权威 UID，并按权威 UID 登记到注册表，保证 GetInstance 能按快照 UID 命中。
    /// </summary>
    protected void AdoptInstanceWithUid(CardInstance inst, string uid)
    {
        if (inst == null) return;
        if (!string.IsNullOrEmpty(uid))
        {
            inst.SetUid(uid);
            RegisterInstance(uid, inst);
        }
    }

    // ---------- 【C/S 化 P3·模块C】意图通道辅助：UID 观察窗 + 效果查找 ----------
    /// <summary>标记"建卡观察窗"开始：其后第一次 CreateCardInstance 产生的 UID 会被 ConsumeCreatedUid 收集。</summary>
    public void MarkCreateWatch() => _createWatch = true;

    /// <summary>取出观察窗内新建的实例 UID（仅一次），并复位窗口。无新建则返回 null。</summary>
    public string ConsumeCreatedUid()
    {
        _createWatch = false;
        return _lastCreatedUid;
    }

    /// <summary>按卡 UID + 效果 Id 从其实例模板上查找对应 EffectData（供 ActivateAbility 意图路由）。
    /// 兼容玩家卡（PlayerTemplate.EffectDataList）与秘社卡（CouncilTemplate.ActivationOptions 的各 EffectDataList）。</summary>
    public EffectData GetEffectData(string cardUid, string effectId)
    {
        var inst = GetInstance(cardUid);
        if (inst == null) return null;

        if (inst.PlayerTemplate is PlayerCardData tmpl && tmpl.EffectDataList != null)
        {
            foreach (var e in tmpl.EffectDataList)
                if (e != null && e.EffectId == effectId) return e;
        }

        if (inst.CouncilTemplate is CouncilCardData councilTmpl && councilTmpl.ActivationOptions != null)
        {
            foreach (var opt in councilTmpl.ActivationOptions)
            {
                if (opt?.EffectDataList == null) continue;
                foreach (var e in opt.EffectDataList)
                    if (e != null && e.EffectId == effectId) return e;
            }
        }

        // 【2026-09 修复·用户实测"JC019 结附后宿主发动能力被服务端拒绝：发动能力参数无效"】
        // **运行期授予的激活能力**（`EffectData.GrantedAbility`，如 JC019 给宿主的"快速行动，横置：造成 1 点伤害"）
        // 不在宿主模板的 `EffectDataList` 里 ⇒ 联机权威路径 `GodotIntentRouter.ActivateAbility` 经本方法取数得到 null
        // ⇒ 直接抛"发动能力参数无效"（客户端弹了窗口、点了能力，却被服务端拒绝）。
        // 现补一条：按运行期授予项查找（与候选枚举/门禁同一入口 `ActivateEligibility.GetAllActivateAbilities`）。
        foreach (var e in ActivateEligibility.GetAllActivateAbilities(inst))
            if (e != null && e.EffectId == effectId) return e;

        return null;
    }

    /// <summary>返回所有已注册的卡实例（场上/手牌/墓地/牌库/资产/秘社等）。用于触发效果收集器扫描静态触发。</summary>
    public List<CardInstance> GetAllInstances()
        => new List<CardInstance>(_allInstances.Values);

    /// <summary>按所有者查询手牌</summary>
    public List<CardInstance> GetHandCardsByOwner(int ownerId)
        => _zoneManager != null ? _zoneManager.GetZoneCards(CardZone.Hand, ownerId) : new List<CardInstance>();

    /// <summary>按所有者查询场上卡牌</summary>
    public List<CardInstance> GetAreaCardsByOwner(int ownerId)
        => _zoneManager != null ? _zoneManager.GetZoneCards(CardZone.AreaZone, ownerId) : new List<CardInstance>();

    /// <summary>按所有者查询墓地</summary>
    public List<CardInstance> GetGraveyardCardsByOwner(int ownerId)
        => _zoneManager != null ? _zoneManager.GetGraveyardCards(ownerId) : new List<CardInstance>();

    public List<CardInstance> GetAreaInstancesBySlot(string slotUid)
        => _zoneManager != null ? _zoneManager.GetAreaCardsBySlot(slotUid) : new List<CardInstance>();

    // ============================================================
    // 伤害管理
    // ============================================================
    /// <summary>
    /// 【死亡语义·伤害防止挂接点】供"灵体（JC 包=防止伤害）""防止伤害""护盾"等实现：
    /// 返回 true = 本次伤害被**全部防止** → 不写伤害 → 不判死 → **不产生死亡触发**。
    /// 由具体卡包/效果注册（默认 null = 无防止，行为不变）。
    /// 语义要点：死亡触发的成立前提是"死亡真的发生了"；伤害被防止就没有死亡，故绝不能广播死亡触发。
    ///
    /// 【2026-10-27·规则 13.5 / 16.3.12】**第三个参数 `isTrauma`**：本次落地的是**创伤**而非普通伤害。
    /// 创伤**不是伤害**（13.1）⇒ 所有"防止伤害"的规则（灵体、光能盾 JC078）都**不得**防止创伤；
    /// 注册方必须在 `isTrauma == true` 时自行返回 false（装配见 `GameInitializer`）。
    /// 签名由 `(卡, 点数)` 扩为 `(卡, 点数, 是否创伤)`——不区分时创伤会被灵体一起吃掉（旧实现偏离）。
    /// </summary>
    public System.Func<CardInstance, int, bool, bool> DamagePreventer { get; set; }

    /// <summary>
    /// 【XQ 批K·2026-11-04】"**当前正在落地的这次伤害**是否来自战斗伤害分配"。
    /// `DamagePreventer` 的签名是 `(卡, 点数, 是否创伤)`，没有伤害来源维度，而 XQ006 要按
    /// "战斗/非战斗"分流 ⇒ 在调用钩子前把本次的类型置位，钩子实现（`GameInitializer` 装配）
    /// 通过 `EffectEngine.IsNonCombatDamagePrevented(target, CurrentDamageIsCombat)` 读取。
    /// 单线程同步调用，嵌套（重定向递归）时外层值被覆盖也无害：每次落地前都会重新置位。
    /// </summary>
    public bool CurrentDamageIsCombat { get; internal set; }
    public CardInstance CurrentDamageSource { get; private set; }

    public void DealDamageFrom(CardInstance source, CardInstance target, int amount, bool isTrauma = false,
        bool unpreventable = false, bool fromStrike = false)
    {
        var previous = CurrentDamageSource;
        CurrentDamageSource = source;
        try { ApplyDamage(target, amount, isTrauma, allowRedirect: true, unpreventable, isCombat: false,
            lethalStrikeSourceUid: fromStrike ? source?.UID : null); }
        finally { CurrentDamageSource = previous; }
    }

    public void DealDamageToInstance(CardInstance instance, int amount, bool isTrauma = false)
        => DealDamageToInstance(instance, amount, isTrauma, allowRedirect: true, unpreventable: false);

    /// <summary>
    /// 【P3·K13】`unpreventable`：本次伤害**不能被防止**（JC019 镇魔枪授予的"该伤害不能被防止"）——
    /// 跳过 `DamagePreventer`（灵体 + 伤害护盾），直接落地；**重定向**不受影响（那是"改由谁承受"而非"防止"）。
    /// </summary>
    public void DealDamageToInstance(CardInstance instance, int amount, bool isTrauma, bool allowRedirect)
        => DealDamageToInstance(instance, amount, isTrauma, allowRedirect, unpreventable: false);

    /// <summary>
    /// 【P3·K3】`allowRedirect`：是否允许把本次伤害**改由其它卡承受**（JC077 庇佑圣灵 / JC121 空鸣御守）。
    /// 重定向后递归调用时传 false —— **一次伤害只重定向一次**（防"你来我往"乒乓），
    /// 但承受方自身的"防止"（灵体/护盾）仍在其落地时照常判定。
    /// 【XQ 批K·2026-11-04】新增 `isCombat`：本次伤害是否来自**战斗伤害分配**（唯一来源＝`CombatManager`）。
    /// 用于区分"战斗伤害/非战斗伤害"（XQ006 只防止非战斗伤害）。缺省 `false` ＝ 旧行为（旧调用方全是效果伤害）。
    /// ⚠ 不在签名上的副作用：判定期间同时把 `CurrentDamageIsCombat` 置位，供 `DamagePreventer` 钩子读取
    /// （钩子签名 `(卡,点数,是否创伤)` 有三处装配与审计文本断言，不为单个新规则改签名）。
    /// </summary>
    public void DealDamageToInstance(CardInstance instance, int amount, bool isTrauma, bool allowRedirect,
        bool unpreventable)
        => DealDamageToInstance(instance, amount, isTrauma, allowRedirect, unpreventable, isCombat: false);

    /// <summary>
    /// 【XQ 批K】带"伤害来源类型"的最终收口（6 参，唯一的真实实现）。
    /// </summary>
    public void DealDamageToInstance(CardInstance instance, int amount, bool isTrauma, bool allowRedirect,
        bool unpreventable, bool isCombat)
        => ApplyDamage(instance, amount, isTrauma, allowRedirect, unpreventable, isCombat);

    private void ApplyDamage(CardInstance instance, int amount, bool isTrauma, bool allowRedirect,
        bool unpreventable, bool isCombat, string lethalStrikeSourceUid = null)
    {
        if (instance == null || !instance.HasDefense) return;
        // 暗藏者(IsCovert)潜伏状态，免疫一切伤害（含后续效果系统造成的伤害）：
        // 统一在此收口，避免任何伤害来源绕过战斗窗口的承伤判定伤到暗藏者。
        if (instance.IsCovert) return;
        // 【P3·K3】持续型"伤害改由某卡承受"（不是触发、也不是防止）：先于"防止"判定，改判承伤对象。
        if (allowRedirect && amount > 0)
        {
            var bearer = EE?.ResolveDamageRedirect(instance);
            if (bearer != null && !ReferenceEquals(bearer, instance))
            {
                GD.Print($"[CardManager] ⇄ {instance.PlayerTemplate?.CardName} 本次 {amount} 点伤害改为由 " +
                         $"{bearer.PlayerTemplate?.CardName} 承受（持续重定向）");
                ApplyDamage(bearer, amount, isTrauma, allowRedirect: false, unpreventable,
                    isCombat, lethalStrikeSourceUid);
                return;
            }
        }
        // 【死亡语义】伤害防止（灵体/防止伤害类）：防止成功 → 不写伤害 → 不判死 → 不触发死亡
        // 【P3·K13】"不能被防止"的伤害跳过本分支（JC019 授予的能力）
        // 【2026-10-27·13.5 / 16.3.12】把 `isTrauma` 一并交给钩子：创伤不是伤害，灵体/光能盾不得防止它
        // （钩子实现方负责在 isTrauma 时放行；见 `GameInitializer` 的装配）。
        CurrentDamageIsCombat = isCombat;   // 【XQ 批K】钩子只能看到 (卡,点数,是否创伤)，用它区分战斗/非战斗
        if (amount > 0 && !unpreventable && DamagePreventer?.Invoke(instance, amount, isTrauma) == true)
        {
            EE?.TurnManagerRef?.RecordHistoryDamage(instance, amount, isTrauma, isCombat, prevented: true);
            GD.Print($"[CardManager] {instance.PlayerTemplate?.CardName} 本次 {amount} 点{(isTrauma ? "创伤" : "伤害")}被防止 → 不写标记、不产生死亡");
            return;
        }
        if (amount > 0 && unpreventable)
            GD.Print($"[CardManager] ⚠ {instance.PlayerTemplate?.CardName} 本次 {amount} 点伤害**不能被防止** → 直接落地");
        // 【LC 批B5·2026-11-08】触发时场景快照：受伤卡可能同帧致死离场，实时 ZoneDetailId 会变空，
        // "本地区的另一个目标角色"要按**受伤那一刻**的地区取候选（与死亡触发同款语义）。
        var zoneAtHit = instance.CurrentZone;
        var areaAtHit = instance.ZoneDetailId ?? "";
        if (isTrauma)
            instance.TakeTrauma(amount);
        else
            instance.TakeDamage(amount);
        // 【LC 批B5】**单个目标伤害落地后立刻**广播（不等整批跑完补发）；
        // 群体分配已由 BeginTriggerBatch 合并开窗 ⇒ 这里只收集，不会在循环中途弹窗。
        // 纯加：amount<=0（治疗/空笔）/ 被防止 / 重定向前那笔都不广播，旧路径逐字不变。
        if (amount > 0)
        {
            EE?.TurnManagerRef?.RecordHistoryDamage(instance, amount, isTrauma, isCombat, prevented: false);
            _triggerEmitPoints?.OnDamagedOrTrauma(instance, amount, isTrauma, instance.ControllerId, zoneAtHit, areaAtHit);
        }
        // 死亡判定上移至 Controller：写入伤害后统一检查，避免 Model 内嵌流程逻辑
        if (instance.IsDead())
        {
            // 被保护时伤害照常落下。不要登记成批内待死亡，后续创伤仍可按原判据致死。
            if (!isTrauma && instance.CurrentDefense > 0 && EE?.HasDestructionProtection(instance) == true) return;
            // 【同时伤害·死亡批次 2026-11-01】一次"群体伤害"（战斗伤害分配 / 群体效果）是**同时**发生的：
            // 批内**只标记"已死待离场"**（`IsDying = true`），真正的死亡结算统一推到 `EndDeathBatch`。
            // 为什么必须这样：灵体防止（`DamageRules.IsSpiritPrevention`）读的是**此刻**地区的魔法领域图标数，
            // 若某张带图标的卡先被这批伤害打死并立刻离场，后结算的灵体就会看到"半截场面"，
            // 由"防止"翻成"不防止"而吃伤害（用户实测场景：B、C 先死 ⇒ 灵体 A 反而死亡）。
            // 标记 `IsDying` 的副作用是正向的：`MassTargetPool` 会跳过它（不会被同批二次命中），
            // 而 `ZoneManager.GetAllCardsInAreaIncludingAttached` 只按区域取卡 ⇒ 它仍留在地区参与图标计数。
            if (_deathBatchDepth > 0)
            {
                if (!instance.IsDying)
                {
                    instance.IsDying = true;
                    GD.Print($"[CardManager] ⏳ {instance.PlayerTemplate?.CardName} 本批伤害已致死 → 标记待离场（死亡结算推迟到批次结束，保证同批判定看到同一份场面）");
                }
                if (!_pendingDeaths.Contains(instance))
                {
                    _pendingDeaths.Add(instance);
                    if (isCombat && !isTrauma) _pendingCombatDeaths.Add(instance.UID);
                    if (isTrauma) _pendingTraumaDeaths.Add(instance.UID);
                    if (amount > 0 && lethalStrikeSourceUid != null)
                        _pendingLethalStrikes[instance.UID] = lethalStrikeSourceUid;
                }
            }
            else
            {
                HandleInstanceDeath(instance, isCombat && !isTrauma, amount > 0 ? lethalStrikeSourceUid : null,
                    causedByTrauma: isTrauma);
            }
        }
        else if (isTrauma && amount > 0)
        {
            ReevaluateMarkerPrerequisites(instance, CardInstance.TraumaMarkCounter);
        }
    }

    // ==================== 【同时伤害·死亡批次】 ====================
    /// <summary>
    /// 【2026-11-01·方案 B】"同一次群体伤害"作用的所有目标必须在**同一份场面**上判定：
    /// 批内伤害**照常立刻落地**（伤害标记本身不改变地区的领域图标/在场集合），但**死亡与离场推迟到批末**。
    /// 这样批内任何"分配时判定"（灵体防止、伤害重定向、候选/在场集合…）看到的都是批开始时的场面。
    ///
    /// 纪律（用户已确认）：
    ///  · **批边界＝"写伤害的循环"**，不得跨"挂起等玩家输入"（`EffectEngine.SuspendChainForInput` 会先冲刷）；
    ///  · 嵌套安全：深度计数，内层 `End` 不提前冲刷；
    ///  · 冲刷顺序＝致死的先后（确定性）；冲刷前**复核** `IsDead()`（批内被救回则不结算死亡）；
    ///  · 死亡触发的收集仍发生在**真正的死亡结算**处（`ResolveDeath`），批末冲刷时若外层仍开着
    ///    `TurnManager.BeginTriggerBatch`，这些触发会合并进同一个排序窗（"同时死亡"⇒一窗排序）。
    /// 调用方：`EffectEngine`（群体 / 顺序群体 / 多目标）、`CombatManager`（战斗对抗伤害分配）。
    /// </summary>
    private int _deathBatchDepth;
    private readonly HashSet<string> _pendingCombatDeaths = new();
    private readonly HashSet<string> _pendingTraumaDeaths = new();
    private readonly Dictionary<string, string> _pendingLethalStrikes = new();
    private readonly System.Collections.Generic.List<CardInstance> _pendingDeaths
        = new System.Collections.Generic.List<CardInstance>();

    /// <summary>
    /// 【SYS-01 补项·2026-11-24】本批"同时死亡"的**离场前事实快照**（最外层开批时抓，最外层关批时丢）。
    ///
    /// 存在的理由与消费者见 <see cref="Script.Data.Effects.DeathBatchSnapshot"/>：批内逐张离场会让
    /// 后续死亡事件的收集看不到已经离场的监听者（结果取决于顺序）。快照只用于**收集侧判监听资格**，
    /// 不改变任何离场时机——`FlushDeathBatch` 仍逐张广播、逐张离场（牺牲后立刻读墓地的原语照旧）。
    /// </summary>
    private Script.Data.Effects.DeathBatchSnapshot _deathBatchListeners;

    private Script.Data.Effects.DeathBatchSnapshot CaptureDeathBatchListeners()
        => Script.Data.Effects.DeathBatchSnapshot.Capture(GetAllInstances(), EE?.CaptureExtraDeathTriggerProviders(),
            EE == null ? null : EE.GetGrantedDeathTriggers);

    /// <summary>
    /// 【2026-11-25·用户反馈「JZ034 和其他卡一起死亡有可能不触发」】监听资格快照的**操作级作用域**。
    ///
    /// 缺陷：SYS-01 补项只在 `BeginDeathBatch/EndDeathBatch`（群体伤害 / 群体动作 / 战斗）里维护快照。
    /// 生产里还存在"**同一个原子操作内连续死亡、但不走死亡批次**"的路径——一次效果里的两个
    /// `Destroy`、多重牺牲代价（`SacrificeManyCost` 逐张 `ResolveDeath`）等 ⇒ 监听者先死时，
    /// 后一条死亡事件用**实时区域**判资格（它已在墓地）⇒ 触发丢失，结果取决于结算顺序（实测 0 条）。
    ///
    /// 口径：**一个原子操作内发生的死亡属于同一组**（用户口径「原子锁撤锁时所有收集的触发一起推送」
    /// 天然把"一笔操作"当边界）。因此作用域由 `TurnManager` 在最外层 `BeginAtomicSection` 打开、
    /// 锁真正归零时关闭；快照仍**惰性**抓取（本组第一次死亡之前那一刻），不进死亡批次也无需额外开销。
    /// </summary>
    private bool _deathListenerScope;

    /// <summary>当前是否处于"同时伤害"批次内（批内致死只做标记）。</summary>
    public bool IsDeathBatchOpen => _deathBatchDepth > 0;

    /// <summary>【2026-11-25】打开"一个原子操作＝一组死亡"的监听资格作用域（可重入，最外层语义）。</summary>
    public void BeginDeathListenerScope()
    {
        if (_deathListenerScope) return;
        _deathListenerScope = true;
        _deathBatchListeners = null;
    }

    /// <summary>【2026-11-25】关闭该作用域（原子锁归零时由 `TurnManager` 调用），丢弃快照避免跨操作污染。</summary>
    public void EndDeathListenerScope()
    {
        if (!_deathListenerScope) return;
        _deathListenerScope = false;
        if (_deathBatchDepth == 0) _deathBatchListeners = null;
    }

    /// <summary>本批的离场前事实快照（死亡批次或操作级作用域内 ⇒ 非 null）。</summary>
    public Script.Data.Effects.DeathBatchSnapshot CurrentDeathBatchListeners
        => (_deathBatchDepth > 0 || _deathListenerScope) ? _deathBatchListeners : null;

    /// <summary>开一批"同时伤害"。必须与 `EndDeathBatch` 成对（`try/finally`）。</summary>
    public void BeginDeathBatch()
    {
        _deathBatchDepth++;
        // 【SYS-01 补项】最外层开批 = "这批死亡发生之前"：抓一份全场事实，供批内每条死亡事件
        // 判定监听资格（同批也会死亡的监听者，资格按此刻算）。
        // 【2026-11-25】作用域里可能已经有更早的快照（本批之前的死亡）——**保留更早那份**、只补新卡：
        // 同一笔操作内的"离场前状态"必须只有一份，不能被内层批次刷新成"更晚的场面"。
        if (_deathBatchDepth == 1)
        {
            if (_deathBatchListeners == null)
                _deathBatchListeners = CaptureDeathBatchListeners();
            else
                _deathBatchListeners.AddMissing(GetAllInstances());
        }
        GD.Print($"[CardManager] ▶ 同时伤害批次开始（深度={_deathBatchDepth}）");
    }

    /// <summary>关闭一批"同时伤害"；最外层关闭时统一结算批内积累的死亡。</summary>
    public void EndDeathBatch()
    {
        if (_deathBatchDepth <= 0) return;
        _deathBatchDepth--;
        GD.Print($"[CardManager] ◀ 同时伤害批次结束（深度={_deathBatchDepth}，待离场={_pendingDeaths.Count}）");
        if (_deathBatchDepth == 0)
        {
            FlushDeathBatch();
            // 冲刷期间快照仍在（那正是它的用途）；整批结束后才丢弃，避免跨批污染下一组同时死亡。
            // 【2026-11-25】只在**没有操作级作用域**时丢弃：一次原子操作里的多组死亡共用"操作开始前"那一份。
            if (!_deathListenerScope) _deathBatchListeners = null;
        }
    }

    /// <summary>
    /// 立刻结算缓冲中的死亡（批次结束，或**即将挂起等玩家输入**时由 `EffectEngine` 调用——
    /// "已死未离场"的卡不得跨越任何玩家可见窗口存在）。
    /// </summary>
    public void FlushDeathBatch()
    {
        if (_pendingDeaths.Count == 0) return;
        var pending = new System.Collections.Generic.List<CardInstance>(_pendingDeaths);
        _pendingDeaths.Clear();
        // 同时伤害的死者在任何离场前各自记录类别。操作级快照仍只负责监听资格。
        var simultaneousCategories = new Dictionary<CardInstance, System.Collections.Generic.IReadOnlyList<string>>();
        foreach (var c in pending)
            if (c != null) simultaneousCategories[c] = c.EffectiveSubCategories;
        foreach (var c in pending)
        {
            if (c == null) continue;
            c.IsDying = false;   // 由 `ResolveDeath` 自己置位（这里先清掉"待离场"标记）
            bool fromCombat = _pendingCombatDeaths.Remove(c.UID);
            bool fromTrauma = _pendingTraumaDeaths.Remove(c.UID);
            _pendingLethalStrikes.Remove(c.UID, out string strikeSourceUid);
            if (!c.IsDead())
            {
                GD.Print($"[CardManager] ↩ {c.PlayerTemplate?.CardName} 批内已被救回（不再满足死亡判据）→ 不结算死亡");
                continue;
            }
            HandleInstanceDeath(c, fromCombat, strikeSourceUid, simultaneousCategories[c], causedByTrauma: fromTrauma);
        }
    }

    public void ResetAllDamage()
    {
        foreach (var instance in GetAreaCards())
            instance.ResetDamage();
        GD.Print("✅ 所有角色伤害标记已重置 (逻辑层)");
    }

    /// <summary>
    /// 【2026-09·用户口径 JC059】**防御力下降后的补死亡判定**。
    ///
    /// 死亡判据是"**伤害 ≥ 当前防御上限**"（`CardInstance.IsDead()`；上限＝印刷＋授予＋防御力标志
    /// −「创伤标志」个数，见 `CardInstance.RebuildAttributeFields`），因此除了"受伤"，
    /// 任何让**当前防御力变低**的路径（光环撤销、时效到期、形态还原、-N 防御效果、**放置创伤标志**…）
    /// 都必须和伤害一样跑一次死亡检查 —— 否则角色会在上限掉下去之后**赖着不死**。
    /// 用户实测报障原文："JC059 移动地区后，原有地区的角色防御总值下降，如果已经受伤可能会导致死亡，
    /// 现在没有因为这个原因死亡，需要修正"。
    /// 【2026-10 用户口径·JC089 追加】"**最大防御只有 1 的宿主被 -1 防御后应死亡**"⇒ 判据放宽：
    /// 防御被降到 0（`CurrentDefense == 0`）**即使毫发无伤也死亡**；`CurrentDefense < 0`（无防御哨兵）不判死。
    ///
    /// 由 Controller（光环重算 / 时效还原 / 创伤标志落地等"减防"路径尾部）调用；**只在真的满足死亡判据时**
    /// 才走既有死亡流程 `HandleInstanceDeath`（含死亡时机广播与墓地处理），与伤害入口同口径地排除暗藏者。
    /// </summary>
    /// <returns>true ＝ 本次判定导致该卡死亡。</returns>
    public bool RecheckDeathAfterDefenseDrop(CardInstance instance, bool causedByTrauma = false)
    {
        // 已判死待离场的角色由当前同时伤害批次完成，保留该笔类别与伤害来源。
        if (instance == null || instance.IsDying) return false;
        // 只有在场卡参与死亡判定（争夺区/附属区；手牌/牌库/墓地等不在此列）
        if (instance.CurrentZone != CardZone.AreaZone && instance.CurrentZone != CardZone.AttachedZone) return false;
        if (instance.IsCovert) return false;          // 暗藏者免疫伤害/不参与死亡判定（与 `DealDamageToInstance` 同口径）
        // 【2026-10 用户口径·JC089】判据＝"**当前有防御力**（`CurrentDefense >= 0`）且 伤害 ≥ 当前防御上限"：
        //  · `CurrentDefense < 0`（＝-1 哨兵"当前无防御"，如附属/形态过渡态）⇒ 不判死
        //    （原"必须已经受伤"的写法会漏掉防御被降到 0 的卡）；
        //  · 防御被降到 **0**（如 1 防御的角色吃到 -1 防御 / 被放满创伤标志）⇒ **即使毫发无伤也应死亡**；
        //  · 已受伤的角色因减防而 `伤害 ≥ 上限`（如 3 防御受 2 伤 → -1 防御后 2 ≥ 2）⇒ 死亡。
        if (instance.CurrentDefense < 0) return false;
        if (!instance.IsDead()) return false;
        GD.Print($"[CardManager] 💀 {instance.PlayerTemplate?.CardName} **防御力下降**后满足死亡判据" +
                 $"（伤害{instance.Damage} ≥ 上限{instance.CurrentDefense}" +
                 $"[印刷/授予后 {(instance.Trauma > 0 ? $"已扣创伤{instance.Trauma}" : "无创伤")}]）→ 死亡");
        return HandleInstanceDeath(instance, causedByTrauma: causedByTrauma);
    }

    /// <summary>
    /// 【2026-10-27·规则 13.2.1】**卡"进入场上"时的致命状态扫描**（防御力 = 0 进场即死）。
    ///
    /// 规则原文：当前防御力 **= 0 ⇒ 立刻死亡**——不需要任何伤害/创伤；进场即为致命状态，
    /// 须在进场后立即做一次死亡判定。`0` 与 `-1` 是两个完全不同的意思：`-1` 是"无防御"哨兵
    /// （不可被分配伤害、不参与本判定），`0` 是"有防御力但阈值是 0"⇒ 一上场就该进墓地。
    ///
    /// 为什么需要独立入口：`RecheckDeathAfterDefenseDrop` 只覆盖"防御力下降"那条路径（光环撤销 / 时效到期 /
    /// -N 防御），而**模板防御本身就是 0** 的卡进场时防御值从未变动过，没有任何路径会跑死亡判定
    /// ⇒ 卡池里 `XQ046 无名尸体`（0/0/0、防御 0）进场后一直赖在场上。
    ///
    /// 消费点（全部"场上成立"的入口）：
    ///  · `ZoneManager.MoveToArea` 的进场钩子（非场地区 → 争夺区），装配见 `GameInitializer`；
    ///  · `RevealCard`（暗藏者翻为正面：此前因 `IsCovert` 被排除在死亡判定之外，翻正后须补判一次）。
    ///
    /// 与暗藏者的关系：暗藏者（背面）不参与死亡判定（与 `DealDamageToInstance` / `RecheckDeathAfterDefenseDrop`
    /// 同口径）——背面不提供任何效果，防御力同样不成立；翻正时由 `RevealCard` 补判。
    /// </summary>
    /// <returns>true ＝ 本次检查导致该卡死亡。</returns>
    public bool CheckLethalOnEntry(CardInstance instance)
    {
        if (instance == null) return false;
        // 只判"在场"：争夺区 / 附属区（附属的印刷防御是 -1 哨兵，天然不命中本分支）
        if (instance.CurrentZone != CardZone.AreaZone && instance.CurrentZone != CardZone.AttachedZone) return false;
        if (instance.IsCovert) return false;      // 暗藏者不参与死亡判定（翻正时由 RevealCard 补判）
        if (instance.CurrentDefense < 0) return false;   // -1 哨兵＝无防御，不参与承伤
        if (!instance.IsDead()) return false;            // 上限 0 ⇒ 0 ≥ 0 恒真
        GD.Print($"[CardManager] 💀 {instance.PlayerTemplate?.CardName} **进场即为致命状态**" +
                 $"（伤害{instance.Damage} ≥ 上限{instance.CurrentDefense}" +
                 $"[印刷/授予后 {(instance.Trauma > 0 ? $"已扣创伤{instance.Trauma}" : "无创伤")}]，上限 0 直接判死）→ 进入墓地");
        HandleInstanceDeath(instance);
        return true;
    }

    /// <summary>重置步骤：解除所有区域（争夺区/手牌/资产/结附卡/**秘社**）卡牌的横置。
    /// 结附卡（AttachedZone，含结附于角色与结附于秘社的附属、封印卡）此前漏重置，
    /// 现统一纳入，使已横置的附属卡（如 JC012 帷幕守望徽记）在回合开始随其他卡一起还原。
    /// 【2026-09 修复·用户实测】**秘社区（CouncilZone）此前也漏了** ⇒ 秘社卡发动能力时自己横置后，
    /// 回合开始的重置步骤不会竖置它（表现为"秘社能力用不了第二次 / 秘社一直处于横置状态"）；
    /// 现补 `CardZone.CouncilZone`（`GetZoneCards(zone, 0)` 取双方）。</summary>
    public async System.Threading.Tasks.Task UntapAll()
    {
        if (_zoneManager == null) return;
        int count = 0, blocked = 0;
        foreach (var zone in new[] { CardZone.AssetZone, CardZone.AreaZone, CardZone.Hand, CardZone.AttachedZone, CardZone.CouncilZone })
            foreach (var c in _zoneManager.GetZoneCards(zone, 0).ToArray())
            {
                if (!c.IsTapped) continue;
                // 【P3·K29】静止规则：其上有牌封印的**敌方角色**在重置步骤中不能被重置（JC108 织梦人）。
                // 判定入口＝`EffectEngine.IsUntapBlocked`（单一实现；来源在场期间全局生效，卡文无"本地区"限定）。
                if (EE?.IsUntapBlocked(c) == true)
                {
                    blocked++;
                    GD.Print($"[CardManager] 🔒 {c.PlayerTemplate?.CardName} 跳过本次重置");
                    continue;
                }
                if (EE == null) { c.SetTapped(false); count++; }
                else if (await EE.TryResetCardAsync(c)) count++;
                else blocked++;
            }
        GD.Print($"🔓 重置步骤：解除 {count} 张卡牌横置（含资产、结附卡、秘社，费用恢复）" +
                 (blocked > 0 ? $"；{blocked} 张按效果略过重置" : ""));
    }

    /// <summary>
    /// 【K23】重置步骤：清空**所有卡**的本回合"每能力"使用次数（"该能力每回合只能发动一次/两次"）。
    /// 计数粒度＝每张卡·每回合·每能力（`CardInstance.GetAbilityUsesThisTurn`）。
    /// 另：按用户口径，卡版本号变动时该卡的计数也会单独清空（`CardInstance.BumpVersion`）。
    /// </summary>
    public void ResetAllAbilityUsesThisTurn()
    {
        int n = 0;
        foreach (var c in GetAllInstances())
        {
            if (c == null) continue;
            if (c.AbilityUsesThisTurn.Count == 0) continue;
            c.ResetAbilityUsesThisTurn();
            n++;
        }
        GD.Print($"♻️ 重置步骤：清空 {n} 张卡的『每回合每能力』使用次数");
        // 【地区行动能力·2026-11】地区实例由 AreaManager 自持、**不在 `GetAllInstances()` 的扫描范围之外**
        // （它确实在实例表里，但计数按"地区UID#EffectId#玩家号"分桶、不是 `CardInstance` 的每卡计数）
        // ⇒ 需要独立清一次，否则"每回合只能发动一次"的 DQ014/DQ019 从第二回合起就发不动。
        EE?.ResetAreaAbilityUsesThisTurn();
    }

    /// <summary>
    /// 【A57】**重开一局**时清空所有卡的"每局游戏"能力使用次数（`EffectData.MaxUsesPerGame`）。
    /// 与 `ResetAllAbilityUsesThisTurn` 的区别：**只在开局/重开**调用，**不参与回合重置**——
    /// "每局一次"是整局维度的承诺（离场/换区/回手/版本号变动都不清）。
    /// 说明：实例本身按局重建，故本方法主要是"重开一局复用实例"时的兜底与显式口径。
    /// </summary>
    public void ResetAllAbilityUsesThisGame()
    {
        int n = 0;
        foreach (var c in GetAllInstances())
        {
            if (c == null) continue;
            // 【状态触发·2026-11-10】"已触发"记账与"每局次数"同口径（都是整局维度），一并在开局清空。
            // ⚠ 必须放在"每局次数为空就 continue"**之前**：两者是独立账本，
            // 一张卡完全可能只有状态触发（没有 MaxUsesPerGame）⇒ 提前 continue 会漏清。
            c.ResetFiredStateTriggers();
            if (c.AbilityUsesThisGame.Count == 0) continue;
            c.ResetAbilityUsesThisGame();
            n++;
        }
        GD.Print($"♻️ 开局：清空 {n} 张卡的『每局每能力』使用次数");
    }

    // ============================================================
    // 打出目标合法性（MVC 收口-P3）：原在 View(Arena) 内嵌的规则粗筛，上移至 Controller
    // ============================================================

    /// <summary>把场上卡实例映射为打出/激活目标种类（粗筛）。public 供激活框架复用。
    /// 【K14】墓地/手牌/**资产**目标**按所在区域优先映射**（与卡的类别无关：墓地里的角色牌是"墓地目标"、
    /// 资产区里的附属牌是"资产目标"）——用户 2026-09 口径：允许指定对手的手牌/墓地/资产，
    /// 结算时按版本号判丢失（**除"争夺区→争夺区"外的一切区域切换都刷新版本号**，见 `ZoneManager.FireMoved`）。</summary>
    public static TargetKind MapInstanceToTargetKind(CardInstance inst)
    {
        if (inst == null) return TargetKind.None;
        if (inst.CurrentZone.IsGraveyardLike()) return TargetKind.Graveyard;   // 墓地或作己方墓地使用的总部
        if (inst.CurrentZone == CardZone.Hand) return TargetKind.Hand;             // 【K14】手牌目标
        if (inst.CurrentZone == CardZone.AssetZone) return TargetKind.Asset;       // 【K14】资产目标
        // 【XQ 批M】堆叠里的卡（正在被打出/等待结算）——`TargetKind.StackCard`（XQ004 抹除现实的唯一目标形态）。
        // 必须排在 `IsCovert`/`IsAttached`/类别推断之前：此刻它已经不在场，按"角色/附属"归类会让
        // `Kind=StackCard` 的目标复检永远不等（候选恒 0 / 结算时被判目标丢失）。
        if (inst.CurrentZone == CardZone.Stack) return TargetKind.StackCard;
        if (inst.IsCovert) return TargetKind.Covert;          // 暗藏者
        // 【P3·K4】实例级形态（JC027"成为一个地精角色"）优先于"附属区映射"：
        // 类别覆盖里含角色 → 按**角色**参与目标合法性（用户口径：参与"目标角色"类判定）。
        if ((inst.CategoryFlagOverride & CardCategory.Character) != 0) return TargetKind.Character;
        // 【JC121·2026-11-27】「角色／附属」双类别卡**结附时仍按角色**参与目标合法性：
        //  · 结附于角色（JC121，卡面声明 `CharacterWhileAttached`）／结附于地区（JZ072/JZ073，按卡面类别）；
        //  · 普通附属卡的互斥映射逐字不变（见 `IsAttachedCharacterQualified`）。
        //  · 这类卡**同时**保留附属资格（单值映射表达不了）⇒ 大类比较一律走 `AcceptsTargetKind`。
        if (inst.IsAttached)
            return IsAttachedCharacterQualified(inst) ? TargetKind.Character : TargetKind.Attachment;     // 附属
        // 秘社（CouncilCardData，承载于 CouncilZone）：即便 PlayerTemplate 为 null 也要识别
        if (inst.CurrentZone == CardZone.CouncilZone || inst.CouncilTemplate != null) return TargetKind.Council;
        if ((inst.EffectiveCategoryFlag & CardCategory.Character) != 0) return TargetKind.Character;
        if ((inst.EffectiveCategoryFlag & CardCategory.Attachment) != 0) return TargetKind.Attachment;
        // 资产/秘社等在场上以其他区域呈现，这里仅覆盖争夺区常见种类
        return TargetKind.None;
    }

    /// <summary>
    /// 【JC121·2026-11-27】"以**附属**形式结附于**角色**，但按卡面声明仍保留「角色」资格"的实例。
    ///
    /// 判据（前三条缺一不可，第④条看是否真有宿主）：
    ///  ① 真的在附属区；
    ///  ② 本身类别含**角色**（防止把"任意附属"都变成角色）；
    ///  ③ 结附于**地区**（`AttachedTo == null`）⇒ 直接保留角色资格（见下方 2026-11-27 JZ072/073 口径）；
    ///  ④ 结附于**卡**时要求卡面声明了 `CharacterWhileAttached`（目前只有 JC121 开）
    ///     且宿主本身是**角色**（结附于秘社卡的仍按附属处理——本卡的位置由宿主决定）。
    ///
    /// 【JZ072/073·2026-11-27 用户裁定】「结附于目标地区」的**双类别**卡（稻荷神社童子／道祖神，
    /// `CategoryFlag = 角色|附属`）在场上既是附属也是角色：用户口径"可以同时被影响角色的效果和
    /// 影响附属的效果影响/作为目标"。这类卡没有结附宿主，无法按"宿主是否角色"判定，
    /// 故直接以**卡面类别**为准（区域附属不要求 `CharacterWhileAttached`）。
    ///
    /// 用途＝**共享资格判定**：目标大类映射（`MapInstanceToTargetKind`）、牺牲代价候选与复检、
    /// 效果内选择牺牲、争夺区/群体候选枚举都读这一条，不各自另写一份。
    /// **不涉及**防御、参战、持续计数、附属脱落等其它消费者（它们按各自规则，不因本声明改口径）。
    /// </summary>
    public static bool IsAttachedCharacterQualified(CardInstance inst)
    {
        if (inst == null || !inst.IsAttached) return false;
        if (inst.CurrentZone != CardZone.AttachedZone) return false;
        var tmpl = inst.PlayerTemplate;
        if (tmpl == null) return false;
        if ((tmpl.CategoryFlag & CardCategory.Character) == 0) return false;
        var host = inst.AttachedTo;
        if (host == null) return true;                      // 结附于地区 ⇒ 按卡面类别（JZ072/JZ073）
        if (!tmpl.CharacterWhileAttached) return false;     // 结附于卡 ⇒ 需卡面声明（JC121）
        return MapInstanceToTargetKind(host) == TargetKind.Character;
    }

    /// <summary>
    /// 【JZ072/073·2026-11-27】「角色／附属」双类别、且**结附于地区**（无宿主）的卡。
    ///
    /// 为什么需要单独一条：`MapInstanceToTargetKind` 是**单值**映射（这类卡映射为角色），
    /// 而用户裁定它两个大类都算 —— 单值表达不了"角色 且 附属"。凡"按大类比较"的判据
    /// （打出目标 / 触发取目标 / 群体集合 / 结算复检）都必须改读 <see cref="AcceptsTargetKind"/>，
    /// 否则另一侧会静默失效（附属类效果选不到它）。
    /// </summary>
    public static bool IsDualCategoryAreaAttachment(CardInstance inst)
    {
        if (inst == null || !inst.IsAttached) return false;
        if (inst.CurrentZone != CardZone.AttachedZone) return false;
        if (inst.AttachedTo != null) return false;          // 结附于"卡"的走 `CharacterWhileAttached` 口径
        var tmpl = inst.PlayerTemplate;
        if (tmpl == null) return false;
        var both = CardCategory.Character | CardCategory.Attachment;
        return (tmpl.CategoryFlag & both) == both;
    }

    // 争夺区的正面纯附属，以及没有结附目标时仍兼具附属资格的空鸣御守。
    // 只按现有身份判断，不建立结附关系，不影响移动门禁。
    public static bool IsStandaloneAreaAttachment(CardInstance card)
        => card?.CurrentZone == CardZone.AreaZone && !card.IsCovert
           && ((!card.IsAttached && MapInstanceToTargetKind(card) == TargetKind.Attachment)
               || (card.PlayerTemplate?.CharacterWhileAttached == true
                   && (card.EffectiveCategoryFlag & CardCategory.Attachment) != 0));

    public static bool IsCovertOnFieldForPaidReveal(CardInstance card)
        => card != null && card.IsCovert
           && (card.CurrentZone == CardZone.AreaZone
               || (IsDualCategoryAreaAttachment(card) && !string.IsNullOrEmpty(card.ZoneDetailId)
                   && card.PlayerTemplate.TargetRules?.Any(rule => rule?.Kind == TargetKind.Area) == true));

    /// <summary>
    /// 【JZ072/073·2026-11-27】实例是否具备目标大类 <paramref name="kind"/> 的资格：
    /// **互斥映射命中** 或 **双类别地区附属的双资格放宽**（角色／附属两边都接受）。
    ///
    /// 所有"按大类比较"的判据都走这里（打出目标 `MatchesRule`/`MatchesSpec`、触发取目标
    /// `TurnManager.MatchesAreaKind`、群体集合 `MassTargetPool`、结算复检
    /// `TurnManager.PassesAnyDeclaredTargetDesc`），保证取目标/复检同解。
    /// </summary>
    public static bool AcceptsTargetKind(CardInstance inst, TargetKind kind, bool includeCovert = false)
    {
        if (inst == null || kind == TargetKind.None) return false;
        var actual = MapInstanceToTargetKind(inst);
        if (actual == kind) return true;
        // DQ004：潜伏时不能凭「角色」「附属」的高亮识别地区附属。明写「或暗藏者」仍可选。
        if (actual == TargetKind.Covert) return includeCovert && kind == TargetKind.Character;
        if (kind == TargetKind.Attachment && IsStandaloneAreaAttachment(inst)) return true;
        // 【JC121·2026-11-28】角色／附属**两条资格并存**的两类形态都要认：
        //  · 结附于**地区**的双类别卡（JZ072/JZ073）；
        //  · 结附于**角色**但卡面声明保留角色资格的卡（JC121，`CharacterWhileAttached`）。
        // 旧实现只放宽了前者 ⇒ 「消灭目标附属」点不到已结附的空鸣御守（它物理上就在附属区）。
        return (kind == TargetKind.Character || kind == TargetKind.Attachment)
               && (IsDualCategoryAreaAttachment(inst) || IsAttachedCharacterQualified(inst));
    }

    public static bool IsFaceUpAreaCharacter(CardInstance card)
        => card != null && !card.IsCovert && !string.IsNullOrEmpty(card.ZoneDetailId)
           && (card.CurrentZone == CardZone.AreaZone || card.CurrentZone == CardZone.AttachedZone)
           && AcceptsTargetKind(card, TargetKind.Character);

    /// <summary>判断 dragging 这张手牌是否能以 target 这张场上卡为合法目标（数据驱动 TargetRules 裁决）。</summary>
    public bool IsLegalPlayTarget(CardInstance dragging, CardInstance target, int actingPlayerId = -1)
    {
        if (dragging == null || target == null || dragging == target) return false;
        var tmpl = dragging.PlayerTemplate;
        if (!RequiresCardTarget(tmpl)) return false;
        return IsLegalRequiredPlayTarget(dragging, target, actingPlayerId);
    }

    // 批量投影先对来源牌做一次 GetRequiresTarget 及空值、自身检查。
    internal static bool RequiresCardTarget(PlayerCardData template) =>
        template != null && template.GetRequiresTarget() && !template.CastTargetsAreaOnlyForMass();

    private bool IsLegalRequiredPlayTarget(CardInstance dragging, CardInstance target, int actingPlayerId)
    {
        ProjectedTarget facts = default;
        return IsLegalRequiredPlayTarget(dragging, target, actingPlayerId, ref facts);
    }

    // One slot per fixed candidate during a single viewer's read-only pass.
    internal struct ProjectedTarget
    {
        internal bool Ready;
        internal string Scope, Whitelist;
        internal PlayerCardData Template;
        internal int Controller;
        internal bool Matches;
    }

    internal bool IsLegalRequiredPlayTarget(CardInstance dragging, CardInstance target, int actingPlayerId,
        ref ProjectedTarget facts)
    {
        var tmpl = dragging.PlayerTemplate;
        if (!facts.Ready)
        {
            facts.Scope = EffectEngine.GetCannotBeAttachedScope(target);
            facts.Whitelist = EffectEngine.GetAttachSubCategoryWhitelist(target);
            facts.Ready = true;
        }
        if (EffectEngine.IsAttachmentBlocked(dragging, target, facts.Scope))
            return false;
        if (EE?.IsTargetBlockedBySourceDomain(dragging, target) == true) return false;

        // 【JC081】"**除装备与祝福外不受附属**"（与上条同类实现，把"一律禁止"放宽成"白名单允许"）：
        // 目标声明了子类别白名单（`OnlyAttachWithSubCategories.Param`，本卡＝`装备,祝福`）→
        // **打出阶段即拦截**：结附它的附属必须命中白名单之一，否则不能以它为目标。
        // 判定用静态 helper（读卡面印刷规则，客户端/服务端同解，不依赖 EffectEngine 实例）。
        {
            string whitelist = facts.Whitelist;
            if (whitelist != null && !EffectEngine.PassesAttachWhitelist(dragging, whitelist))
            {
                GD.Print($"⛔ [目标拦截] {tmpl.CardName}（子类别 {string.Join("/", dragging.EffectiveSubCategories)}）"
                       + $" 不能以 {target.PlayerTemplate?.CardName} 为目标（只受『{whitelist}』类附属结附）");
                return false;
            }
        }

        int sourceController = actingPlayerId is 1 or 2 ? actingPlayerId : dragging.ControllerId;
        // Only the template test is independent of the source instance. Ancestors, domains
        // and effective subcategories above must still be checked for each copy.
        if (!ReferenceEquals(facts.Template, tmpl) || facts.Controller != sourceController)
        {
            facts.Matches = MatchesTemplateTargets(tmpl, target, sourceController);
            facts.Template = tmpl;
            facts.Controller = sourceController;
        }
        if (facts.Matches) return true;

        // 【2026-11-27 更正·用户裁定】这里**不做**"附属代理宿主"：用户报的"以角色上的附属为目标"
        // 是 **JZ036 血祭**（`TargetRules` 本来就含 `Attachment`），不是 JC036 初拥（卡文＝目标**角色**）。
        // 曾经按误报加过一层"结附于卡的附属 ⇒ 拿宿主参与判定"的代理，等于让所有"目标角色"的卡
        // 都能指定"角色身上的附属"，与卡文相反 ⇒ 已回退。粗筛映射 `MapInstanceToTargetKind` 本来就对。
        return false;
    }

    /// <summary>
    /// 按卡模板声明判定"这张场上卡能否作为目标"（`IsLegalPlayTarget` 的唯一判据本体）。
    ///
    /// 次序（与历史行为逐字一致）：
    ///  ① 显式结构化场上目标（`StructuredFilter`）是**完整声明** ⇒ 命中/不命中都到此为止，
    ///    不能被卡级粗分类的 OR 分支提前放行；
    ///  ② 卡级 `TargetRules`，满足**任一**即合法；
    ///  ③ 事务卡额外聚合 `EffectData.OnSorceryCast` 的 `Target`（目标真相源＝效果系统），任一命中即合法。
    /// </summary>
    private bool MatchesTemplateTargets(PlayerCardData tmpl, CardInstance target, int sourceController)
    {
        if (tmpl == null || target == null) return false;
        if ((tmpl.CategoryFlag & CardCategory.Sorcery) != 0 && EE?.IsSorceryTargetBlocked(target, sourceController) == true)
            return false;

        bool hasStructured = false;
        if (tmpl.EffectDataList != null)
            foreach (var e in tmpl.EffectDataList)
            {
                if (e?.Timing != EffectTiming.OnSorceryCast || e.Target?.StructuredFilter != true) continue;
                hasStructured = true;
                if (MatchesSpec(e.Target, target, sourceController, PlayerManagerRef)
                    || (e.Target.SpecAlt != null && MatchesSpec(e.Target.SpecAlt, target, sourceController, PlayerManagerRef)))
                    return true;
            }
        if (hasStructured) return false;

        if (tmpl.TargetRules != null)
        {
            foreach (var rule in tmpl.TargetRules)
                if (rule != null && MatchesRule(rule, target, sourceController, PlayerManagerRef))
                    return true;
        }

        // 事务卡：额外聚合 EffectData（OnSorceryCast）的 Target 规则裁决（目标真相源=效果系统）。
        // 满足【任一】效果的目标规则即合法（OR）。条件式限制（如 AttachedToCharacterIfNoMind）在
        // 取目标阶段由 CheckRestrictions 实时评估【心】，实现"有【心】选任意附属/无【心】仅选结附角色"。
        if ((tmpl.CategoryFlag & CardCategory.Sorcery) != 0 && tmpl.EffectDataList != null)
        {
            foreach (var e in tmpl.EffectDataList)
            {
                if (e == null || e.Timing != EffectTiming.OnSorceryCast) continue;
                var spec = e.Target;
                if (spec == null || spec.Kind == TargetKind.None) continue;
                if (MatchesSpec(spec, target, sourceController, PlayerManagerRef))
                    return true;
            }
        }
        return false;
    }

    /// <summary>单条 TargetSpec（效果系统目标）匹配：先粗筛大类，再要求所有 Restrictions 满足（AND）。
    /// 与 MatchesRule 对称，供事务卡打出时按 EffectData.Target 裁决候选（目标真相源=效果系统）。</summary>
    private static bool MatchesSpec(Script.Data.Effects.TargetSpec spec, CardInstance t, int sourceController,
        PlayerManager pm = null)
    {
        if (spec == null || t == null) return false;
        // 粗筛大类（`AcceptsTargetKind`：互斥映射 + 双类别地区附属的双资格）；【K14】`KindAlt` 非 None 时与 `Kind` 构成 OR
        if (!AcceptsTargetKind(t, spec.Kind, spec.IncludeCovert)
            && (spec.KindAlt == TargetKind.None || !AcceptsTargetKind(t, spec.KindAlt, spec.IncludeCovert))) return false;
        if (!TargetValidity.MatchesPileFilter(spec, t)) return false;
        // 精筛条件（全部满足）——与结算复检共用 CheckRestrictions（单一真相源）
        return Script.Manager.TargetValidity.CheckRestrictions(
            spec.Restrictions, spec.Param, t, sourceController, pm);
    }

    /// <summary>
    /// 单条 TargetRule 匹配：先粗筛大类(Kind)，再要求所有 Restrictions 满足(AND)。
    /// sourceController = 打出者/激活者控制者，用于 Friendly/Enemy 判定。
    /// 注意：秘社(Council)实例的 PlayerTemplate 为 null，需用 CouncilTemplate / CurrentZone 判断。
    ///
    /// 【方案 B·单一真相源，2026-08-11】精筛条件已下沉到 TargetValidity.CheckRestrictions，
    /// 与结算复检（TargetValidity.Check）共用同一份实现：能选中的目标与结算时仍合法的目标判定一致，
    /// 新增限制只需改 CheckRestrictions 一处。本方法只保留"取目标阶段"特有的大类粗筛。
    /// 注：LocalZone 由 CheckRestrictions 跳过；取目标阶段的本地区筛选目前由
    /// TurnManager.GetLocalZoneTargets 按地区槽位遍历实现，不经本方法（tres 未配置 LocalZone）。
    /// </summary>
    /// <param name="pm">本对局的 PlayerManager（多对局隔离）；null 时该链路退回进程级静态兜底。</param>
    public static bool MatchesRule(Script.Data.Effects.TargetRule rule, CardInstance t, int sourceController,
        PlayerManager pm = null)
    {
        if (rule == null || t == null) return false;
        // 1. 粗筛大类（取目标阶段专用；`AcceptsTargetKind` = 互斥映射 + 双类别地区附属的双资格）
        if (!AcceptsTargetKind(t, rule.Kind, rule.IncludeCovert)) return false;
        // 2. 精筛条件（全部满足）——与结算复检共用
        return Script.Manager.TargetValidity.CheckRestrictions(rule.Restrictions, rule.Param, t, sourceController, pm);
    }
}
