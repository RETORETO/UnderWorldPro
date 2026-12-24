using Godot;
using Script.Data.Effects;
using Script.Game.Entities;
using Script.Enums;
using Script.Manager;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// ZoneManager — 统一的卡牌区域移动管理器（逻辑层，单一真相源）。
/// 负责所有 CardInstance 在 手牌/牌库/墓地/资产区/得分区/议会区/争夺区 之间的移动与归属列表维护。
/// 牌库的"卡组数据"(抽牌顺序)仍由 DeckManager 持有，本类在移动卡到牌库时委托 DeckManager。
///
/// 移动语义（自由移动阶段）：
/// - 每个 MoveTo* 都会把卡牌的 OwnerId / ControllerId 设为目标 playerId（正常流程传入的就是卡自身 owner，故无副作用）；
///   这保证了"玩家1的牌可进入玩家2的区域"等自由移动，后续完善规则时再在调用处加限制。
/// - 从牌库移走时同步从数据层牌库(DeckManager)移除，保证牌组计数(UI CountLabel 与逻辑)一致。
///
/// 移动完成后触发 OnCardMoved 事件，供 UI 层同步卡牌节点归属（逻辑→UI 自动驱动）。
/// </summary>
public partial class ZoneManager : Node
{
    // ============================================================
    // 依赖
    // ============================================================
    private CardManager _cardManager;
    private DeckManager _deckManager;
    //【MVC 收口】触发广播封装层实例（由 Composition Root 装配注入）
    private TriggerEmitPoints _triggerEmitPoints;
    private readonly Dictionary<int, int> _lastCharacterDepartureFromGraveyard = new();

    public bool CharacterLeftGraveyardThisTurn(int playerId)
        => TurnManagerRef != null && _lastCharacterDepartureFromGraveyard.TryGetValue(playerId, out int turn)
            && turn == TurnManagerRef.TurnCount;

    internal void RestoreGraveyardCharacterDepartures(IEnumerable<Script.Net.PlayerSnapshot> players, int turn)
    {
        _lastCharacterDepartureFromGraveyard.Clear();
        if (players == null) return;
        foreach (var player in players)
            if (player?.CharacterLeftGraveyardThisTurn == true && player.PlayerId is 1 or 2)
                _lastCharacterDepartureFromGraveyard[player.PlayerId] = turn;
    }

    /// <summary>
    /// 移动级诊断日志开关（降噪）。默认 false：测试/联机/正常运行只保留必要日志，避免刷屏；
    /// 规则调试时置 true 可重新看到每次区域移动 / 版本号变更 / 夺控 的明细。不影响任何逻辑。
    /// </summary>
    public static bool VerboseMoves = false;

    /// <summary>【MVC 收口】注入触发广播封装层（由 GameInitializer 调用）。</summary>
    public void SetTriggerEmitPoints(TriggerEmitPoints emitPoints) => _triggerEmitPoints = emitPoints;

    /// <summary>
    /// 【P4·规则钩子】卡**进场**（非场地区 → 争夺区，且卡此刻仍在争夺区）后的规则性检查点。
    /// 触点位于 `MoveToArea` 的 `EnterTrigger` 广播与 `RegisterPersistent`（持续效果/关键字授予）**之后**：
    /// 此时"进场触发"已收集完毕、"领袖"关键字已授予，规则钩子据此判定（例：领袖唯一性——
    /// 同控制者场上至多 1 个领袖，超限立刻选一个牺牲且不入堆叠；见 `LeaderRule`）。
    /// 装配见 `GameInitializer`；未装配时为 null（无副作用）。
    /// </summary>
    public System.Action<CardInstance> OnCardEnteredArea { get; set; }

    /// <summary>
    /// 【SYS-01·2026-11-25·规则牺牲持锁】卡**结附落点完成**后的规则性检查点（附属区）。
    ///
    /// 为什么单独一个委托、而不是继续挂 `OnPostMove`：`MoveToAttachedZone` 的 `FireMoved`
    /// （＝`OnPostMove` 的触发点）发生在它自己的 `EnterTrigger` **之前**，与装配注释记的先后相反
    /// ⇒ 走 `OnPostMove` 会让"选择并牺牲"排在附属的进场触发**收集之前**，规则 2.6 要求的是
    /// 「① 先处理应发动的进场触发；② 再由该控制者选择并牺牲」。本委托固定在
    /// `EnterTrigger` ＋ `RegisterPersistent` **之后**调用，与 `OnCardEnteredArea`（角色侧）同款时机。
    /// 装配见 `GameInitializer`（道途唯一性 + 附属侧独有身份）；未装配时为 null（无副作用）。
    /// </summary>
    public System.Action<CardInstance> OnAttachmentLanded { get; set; }

    /// <summary>
    /// 【SYS-01·2026-11-25】是否正处在 `MoveToAttachedZone` 的落点过程中。
    ///
    /// 用途只有一个：`OnPostMove` 的规则接线据此判断"这次附属区的移动已经归 `OnAttachmentLanded` 管"，
    /// 避免同一落点被问两次（`FireMoved` 早于 `EnterTrigger`，时机也不对）。
    /// 落点之外的附属区移动（如 `ChangeController` 夺控换边，它不经过 `MoveToAttachedZone`）
    /// 仍然走 `OnPostMove`，此处为 false。
    /// </summary>
    public bool IsAttachmentLanding { get; private set; }

    /// <summary>卡牌移动完成后触发，供 UI 层同步卡牌节点归属。参数: (card, toZone, playerId, detailId)</summary>
    public event Action<CardInstance, CardZone, int, string> OnCardMoved;

    /// <summary>卡牌移动"全部后置刷新"完成后触发（ReevaluatePrereqs + 先手重算之后），
    /// 供 View 层集中刷新派生 UI（资产区领域忠诚标签、地区能力统计、分数、持续效果生效态等）。
    /// 与 OnCardMoved 同属 Model→View 单向事件总线，Model 不引用任何 UI 类型，符合 MVC 红线。</summary>
    public event Action<CardInstance, CardZone, int, string> OnPostMove;

    /// <summary>
    /// 牌库顺序被重新编排后触发（如调查对抗放回顶/底），参数为 (playerId, 编排后完整有序的牌库实例列表)。
    /// View 层据此【仅】按该有序列表重建 DeckZone 的 CardUI 顺序，不再由 View 自行计算谁去顶/底，
    /// 使牌库顺序的真相唯一归属于 ZoneManager，为 C/S 化（View 不在同进程）预留。
    /// </summary>
    public event Action<int, List<CardInstance>> OnDeckReordered;

    // ============================================================
    // 区域列表（单一真相源）
    // 手牌/墓地/资产/得分/议会 按玩家分桶；争夺区按 ZoneDetailId(地区UID) 混合双方
    // ============================================================
    private Dictionary<int, List<CardInstance>> _hand = new Dictionary<int, List<CardInstance>>();
    private Dictionary<int, List<CardInstance>> _graveyard = new Dictionary<int, List<CardInstance>>();
    private Dictionary<int, List<CardInstance>> _asset = new Dictionary<int, List<CardInstance>>();
    private Dictionary<int, List<CardInstance>> _score = new Dictionary<int, List<CardInstance>>();
    private Dictionary<int, List<CardInstance>> _council = new Dictionary<int, List<CardInstance>>();
    private Dictionary<int, List<CardInstance>> _coreZone = new Dictionary<int, List<CardInstance>>();
    private readonly Dictionary<int, CardInstance> _coreCharacters = new Dictionary<int, CardInstance>();
    private readonly HashSet<int> _projectedCoreAreaPlayers = new HashSet<int>();
    private readonly HashSet<int> _headquartersPlayers = new HashSet<int>();
    private readonly Dictionary<int, int> _coreRestMarks = new Dictionary<int, int>();
    private readonly Dictionary<int, CardInstance> _coreAreaEffectSources = new Dictionary<int, CardInstance>();
    private List<CardInstance> _area = new List<CardInstance>();   // 争夺区
    private List<CardInstance> _attached = new List<CardInstance>(); // 附属子区域（实例独立附属区，不进 _area）
    // DQ004：跨区的暗藏者共用一行。快照沿用 Zones 的全序，规则分区和宿主不变。
    private readonly Dictionary<string, (string Area, int Seat, int Version, int Rank)> _covertRanks = new();
    private List<CardInstance> _sealed = new List<CardInstance>();   // 封印子区域（实例独立封印区，不进 _area）
    private List<CardInstance> _stack = new List<CardInstance>();   // 堆叠区（快照导出/重建用；堆叠条目由 StackManager 管理）

    public void Initialize(CardManager cardManager, DeckManager deckManager)
    {
        _cardManager = cardManager;
        _deckManager = deckManager;
    }

    /// <summary>显式注入的 EffectEngine 引用（静态单例治理：核心逻辑不再依赖 EffectEngine.Instance）。</summary>
    public Script.Manager.EffectEngine EffectEngineRef { get; set; }

    /// <summary>未显式注入时回退静态 Instance（向后兼容）。</summary>
    private Script.Manager.EffectEngine EE => EffectEngineRef ?? Script.Manager.EffectEngine.Instance;

    /// <summary>显式注入的 TurnManager 引用（静态单例治理：替代 TurnManager.Instance）。</summary>
    public TurnManager TurnManagerRef { get; set; }

    /// <summary>
    /// 对局级重置（B2：单场景常驻 + 显式 Reset）。
    /// 由 GameInitializer.ResetMatch 调用：清空全部区域桶并复位离场连带模式。
    /// 字典键无需预建——后续开局 Ensure 会自动重建；List 桶直接 Clear。
    /// </summary>
    public void Reset()
    {
        _hand.Clear();
        _graveyard.Clear();
        _lastCharacterDepartureFromGraveyard.Clear();
        _asset.Clear();
        _score.Clear();
        // 【2026-11-24】秘社区**不能**直接 `Clear()`：旧实例的状态会停在 `CouncilZone`（悬空引用），
        // 而换局后 `ResetMatch → SetupCouncils` 见桶已空就直接重建、不再经过 `ClearCouncilZone`
        // ⇒ "旧秘社按移出游戏处理"这条语义在换局路径上失效（`P5FlowOptimizationTests` 实测：
        // 换局后旧实例 `CurrentZone` 仍是 `CouncilZone`）。走同一份实现即保持两条路径口径一致。
        for (int pid = 1; pid <= 2; pid++) ClearCouncilZone(pid);
        _council.Clear();
        foreach (var core in _coreZone.Values)
            foreach (var card in core) card.CurrentZone = CardZone.Exiled;
        _coreZone.Clear();
        _coreCharacters.Clear();
        _projectedCoreAreaPlayers.Clear();
        _headquartersPlayers.Clear();
        _coreRestMarks.Clear();
        _coreAreaEffectSources.Clear();
        _area.Clear();
        _covertRanks.Clear();
        _attached.Clear();
        _sealed.Clear();
        _stack.Clear();   // 【2026-10】堆叠桶同样属于对局状态：角色/附属打出后会在此留值，
                          // 不清会把上一局的实例带进新局（UID 从 1 重排 ⇒ 新旧实例撞号）
        _detachMode = DetachMode.Normal;
        _deckToGraveBatchDepth = 0;
        _deckToGraveBatchOrder.Clear();
        _deckToGraveBatchByOwner.Clear();
        GD.Print("[ZoneManager] Reset: 全部区域桶已清空（含堆叠桶）");
    }

    // ============================================================
    // 桶工具
    // ============================================================
    private List<CardInstance> Ensure(Dictionary<int, List<CardInstance>> dict, int playerId)
    {
        if (!dict.TryGetValue(playerId, out var list))
        {
            list = new List<CardInstance>();
            dict[playerId] = list;
        }
        return list;
    }

    /// <summary>离场连带模式：决定卡离开争夺区时，其结附的附属去向。
    /// - Normal：卡因其他卡效果 / 伤害系统离开场上（返回手牌、卡组、被封印）→ 附属进入【弃牌堆】。
    /// - AreaWon：仅"地区被赢取"特例 → 整地区内所有卡（角色 + 递归附属）返回各自拥有者【牌库底】。
    /// 默认 Normal；地区赢取结算时由 ResolveAreaWon 经 EnterAreaWonMode 临时切换，结算后复原。</summary>
    private enum DetachMode { Normal, AreaWon }
    private DetachMode _detachMode = DetachMode.Normal;

    /// <summary>在地区赢取结算期间，让离场连带（含递归附属）一律回牌库底而非进墓地。try/finally 保证复原。</summary>
    // 同一批归底只有印刷离场时点不变。控制者、区域和死亡状态仍逐次判定。
    internal Dictionary<Script.Data.Cards.PlayerCardData, (int First, int Count)> AreaLeaveMatches { get; private set; }

    public void EnterAreaWonMode(Action body)
    {
        var prev = _detachMode;
        var outer = AreaLeaveMatches;
        _detachMode = DetachMode.AreaWon;
        AreaLeaveMatches = new(48, System.Collections.Generic.ReferenceEqualityComparer.Instance);
        try { body(); }
        finally
        {
            AreaLeaveMatches = outer;
            _detachMode = prev;
        }
    }

    /// <summary>
    /// 【Setup 幂等】清空某玩家的秘社区（用于"开局重放秘社"：`GameInitializer.DealOpeningHands` 会在
    /// `InitializeAll` 之后再放一次秘社，以便读到**本局最终卡组**携带的秘社）。
    /// 旧秘社实例按**移出游戏**（`CardZone.Exiled`）处理并广播 `OnCardMoved` → View 摘除对应秘社 UI；
    /// 秘社不参与死亡/弃牌/地区赢取等任何规则，故**不进墓地、不触发任何时机**。
    /// 不清理的后果（2026-09 实测 Bug）：同一玩家 CouncilZone 里会累积 2 张秘社（同模板），
    /// 导致 `GetCouncilHandSize` 读到先建的旧卡（回退默认 6）等一串错乱。
    /// </summary>
    public void ClearCouncilZone(int playerId)
    {
        if (!_council.TryGetValue(playerId, out var list) || list == null || list.Count == 0) return;
        var old = new List<CardInstance>(list);
        list.Clear();
        foreach (var card in old)
        {
            if (card == null) continue;
            EE?.UnregisterPersistent(card);          // 与"离场"同款：注销持续效果登记
            card.CurrentZone = CardZone.Exiled;      // 移出游戏（不在任何区域桶中）
            card.ZoneDetailId = null;
            FireMoved(card, CardZone.Exiled, playerId, null);
            GD.Print($"[ZoneManager] 秘社重放：玩家{playerId} 旧秘社已移除（{card.CouncilTemplate?.CardName ?? card.UID}）");
        }
    }

    /// <summary>【指示物·2026-11-25】正在执行"消失"的卡（防 `MoveToExiled` 自刷版本号后重入本钩子）。</summary>
    private readonly HashSet<CardInstance> _tokenVanishInProgress = new();

    /// <summary>
    /// 【Token 生命周期·唯一发点·2026-11-24】本方法把"指示物离场"改写成"移出游戏"，并告诉调用方**放弃**原迁移。    ///
    /// 用户反馈 JZ053「生成的行尸被回手后还留在手里」；规则上所有指示物离开在场区位即从游戏中消失
    /// （角色 Token、附属 Token、纯标志 Token 同一条），不进入目的区（手牌/墓地/牌库/资产/计分/秘社）。
    ///
    /// 为什么放在 `ZoneManager` 的各 `MoveTo*` 入口而不是某个调用方：
    /// `RemoveFromAllZones` 是**所有**区域移动的唯一清理出口（13 处调用全部在本文件），
    /// 而"目标区要改写成 `Exiled`"必须在调用方写 `CurrentZone` / 插桶**之前**决定——所以判据在
    /// `TokenLifecycleRule`（一份），改写点在每个 `MoveTo*` 的**第一行**（`RemoveFromAllZones` 之前）。
    /// 逐调用方打点必然漏，且漏了不报错。
    ///
    /// 语义细节：
    ///  · 离场广播仍然发，但 `toZoneName` 记 **`Exiled`**（不是原目的区）——指示物确实没进手牌/墓地，
    ///    消费方按"去了哪里"分支时不能被骗；
    ///  · 走 `MoveToExiled` ⇒ 版本号刷新、持续/静止效果注销、附属/封印连带脱离、`ResetToBaseState`
    ///    都与既有"移出游戏"完全一致（不新造一条清理路径）；
    ///  · 场内移动（争夺区↔争夺区机动/夺控换边）、形态迁移、被封印（`MoveToSealedZone`）**不**走这里
    ///    ⇒ 未离场的状态变化逐字不变。
    /// </summary>
    /// <returns>true＝已按"消失"处理，调用方必须 `return`（不得再写 `CurrentZone`/插桶/发目的区事件）。</returns>
    private bool VanishTokenIfLeavingPlay(CardInstance card, CardZone targetZone)
    {
        if (!TokenLifecycleRule.ShouldVanishOnMove(card, targetZone)) return false;
        VanishToken(card, $"{card.CurrentZone} → {targetZone}");
        return true;
    }

    /// <summary>
    /// 【指示物·2026-11-25】**让一张指示物真的消失**（离场广播 → 移出游戏）。
    ///
    /// 两个入口共用：
    ///  · `VanishTokenIfLeavingPlay`（即将离开在场区位的迁区，由各 `MoveTo*` 首行调用）；
    ///  · `VanishTokenOnVersionChange`（版本号一变就消失：翻面 / 转变 / 被封印 / 结附 / 场内换区）；
    ///  · `TurnManager.SealCard`（封印一张指示物＝它离场，先消失、**不建立封印关系**、不发封印时机）。
    ///
    /// 重入保护（`_tokenVanishInProgress`）：`MoveToExiled` 自己也会刷版本号并再次经过钩子，
    /// 没有这道闸会自递归。
    /// </summary>
    public void VanishToken(CardInstance card, string reason, CardZone? fromZone = null)
    {
        if (card == null) return;
        if (!_tokenVanishInProgress.Add(card)) return;
        try
        {
            string name = card.PlayerTemplate?.CardName ?? card.UID;
            GD.Print($"[ZoneManager] 🫥 指示物离场即消失：{name}(UID={card.UID}) {reason} "
                   + $"⇒ 移出游戏（不进入目的区）");
            // 仅在这次变版尚未收过旧身份离场时，发指示物消失的离场事件。
            using var departure = BeginFieldDeparture(card, CardZone.Exiled.ToString(),
                fromZone: fromZone);
            MoveToExiled(card);
        }
        finally
        {
            _tokenVanishInProgress.Remove(card);
        }
    }

    /// <summary>【指示物·2026-11-25】版本号自增钩子的 Controller 侧执行体（判据在 `TokenLifecycleRule`）。</summary>
    public void VanishTokenOnVersionChange(CardInstance card)
    {
        if (card?.CurrentZone == CardZone.Exiled || !TokenLifecycleRule.ShouldVanishOnVersionChange(card)) return;
        VanishToken(card, $"版本号变为 v{card.VersionId}", card.ZoneBeforeVersionChange);
    }

    /// <summary>从所有区域列表移除该卡（移动前的统一清理）；若来自牌库则同步从数据层牌库移除。
    /// 当卡【离开争夺区(AreaZone)】前往非争夺区时，其结附的附属（及附属的附属，递归）按当前连带模式处置：
    /// - Normal（卡因效果/伤害离场）→ 附属进入弃牌堆（用户规则）。
    /// - AreaWon（地区被赢取特例）→ 附属返回各自拥有者牌库底。
    /// 封印卡跟随逻辑由 DetachSealedCards 处理（封印系统已实装，见下方调用）。</summary>
    private int? RemoveFromAllZones(CardInstance card, CardZone targetZone)
    {
        if (!string.IsNullOrEmpty(card.UID)) _covertRanks.Remove(card.UID);
        int? faceUpFieldVersion = card.CaptureFaceUpFieldVersion();
        // 【指示物·2026-11-25】记下"变化前区域"再动任何状态：`FireMoved` 里的版本号自增钩子要据此判
        // "这张指示物原本在场上吗"（不在场＝刚进场，不得判消失）。
        card.ZoneBeforeVersionChange = card.CurrentZone;
        if (card.CurrentZone == CardZone.AttachedZone && targetZone != CardZone.AttachedZone)
            card.RememberedPrintedCost = null;
            card.RememberedMagicDomain = null;
        bool leavingArea = card.CurrentZone == CardZone.AreaZone && targetZone != CardZone.AreaZone;
        // 【需求2·判据统一】宿主连带（附属/封印）只在**版本号将变动**时脱离：
        // 仅"争夺区→争夺区"移动不刷版本号（含跨地区机动 / 夺控换边）⇒ 不脱离；
        // 其余移动（离场 / 进堆叠 / 形态迁移等）一律刷版本号 ⇒ 脱离。判据与 `FireMoved` 同源（`WillBumpVersionOnMove`）。
        bool willBumpVersion = WillBumpVersionOnMove(card.CurrentZone, targetZone);
        // 【JC119】该卡离开**手牌**（打出/弃掉/移动）→ 清除"刚由封印回手"标记（候选只认"刚回手的那批"）
        if (card.CurrentZone == CardZone.Hand && targetZone != CardZone.Hand)
            card.ReturnedFromSealHostUid = null;
        if (card.CurrentZone == CardZone.Deck)
            _deckManager?.RemoveFromDeck(card);   // 按旧 OwnerId 定位玩家牌库并移除（_deckManager 未注入时安全跳过）
        // 【⑫ 离开墓地·2026-11-11 用户裁定"可以增加广播"】墓地 → 任何区（手牌/牌库/争夺区/附属区/得分区）。
        // 选点理由：本方法是**所有区域移动的唯一出口**，在这里一处即全覆盖（进手牌、回牌库、复活回场、
        // 效果搬运…），与 `MoveToGraveyard` 之于"进入墓地"同一思路；逐入口打点必然漏且漏了不报错。
        // 时刻：此刻 `CurrentZone` 仍为 `Graveyard`（落位在调用方），所以效果里读"自身所在区"读到墓地，
        // 去向区由发点带进 `ExtraString`。放在摘牌之前——摘牌后本函数还会做一串清理，语义上"离开"已发生。
        if (card.CurrentZone.IsGraveyardLike() && !targetZone.IsGraveyardLike())
        {
            if (TurnManagerRef != null && (card.EffectiveCategoryFlag & CardCategory.Character) != 0)
            {
                foreach (var (playerId, pile) in _graveyard)
                    if (pile.Contains(card)) _lastCharacterDepartureFromGraveyard[playerId] = TurnManagerRef.TurnCount;
            }
            _triggerEmitPoints?.LeaveGraveyard(card, card.OwnerId, targetZone);
        }
        // 按 UID 移除所有匹配实例（而非 list.Remove(card) 只移一个引用）。
        // 防御跨进程下可能出现"同 UID 但不同引用/重复 entry"的残留：移动卡（如建立资产）时必须把该 UID 的所有
        // 副本从源桶清干净，否则快照手牌桶仍残留该卡，UI 会显示"建立资产的卡回到手牌"。
        static void RemoveUid(List<CardInstance> cards, string uid)
        {
            for (int i = cards.Count - 1; i >= 0; --i)
                if (cards[i].UID == uid) cards.RemoveAt(i);
        }
        static void RemoveFromBuckets(Dictionary<int, List<CardInstance>> buckets, string uid)
        {
            foreach (var list in buckets.Values) RemoveUid(list, uid);
        }
        RemoveFromBuckets(_hand, card.UID);
        RemoveFromBuckets(_graveyard, card.UID);
        RemoveFromBuckets(_asset, card.UID);
        RemoveFromBuckets(_score, card.UID);
        RemoveFromBuckets(_council, card.UID);
        RemoveFromBuckets(_coreZone, card.UID);
        RemoveUid(_area, card.UID);
        RemoveUid(_attached, card.UID);
        RemoveUid(_sealed, card.UID);
        RemoveUid(_stack, card.UID);

        // D19-⑦：离开争夺区时注销该卡自身的持久效果（清除授予与静止标记，并从注册表移除），
        // 避免残留的 _continuousRegistry 在卡再次 MOVE 回场时触发 RegisterPersistent 的防重 return，
        // 导致"不能被装备结附"/"白眼=先手调查"重新生效失败（JC001 重复进场 Bug）。
        // 附属于秘社/角色的附属卡（AttachedZone）也在 MoveToAttachedZone 注册了持续效果（JC068 封锁），
        // 其离场/被消灭时同样须注销，否则阿格斯IV离场后仍封锁对手派遣。
        bool leavingAttach = card.CurrentZone == CardZone.AttachedZone && targetZone != CardZone.AttachedZone;
        if (leavingArea || leavingAttach || (card.CurrentZone == CardZone.Hand && HasHandPersistentEffects(card)))
        {
            EE?.UnregisterPersistent(card);
        }

        // D49：附属自身离场（AttachedZone → 其他区，如 JC020 牺牲进墓地）——清结附关系。
        // 此前 leavingArea 只处理"宿主离场"（DetachAttachments*），不处理"附属自己离场"，
        // 导致 ResetToBaseState 清了 IsAttached 但 AttachedTo 残留、宿主 AttachedCards 残留已离场的附属
        // → JC020 回手牌后无法再次结附。必须在离场入口统一清（不在 BumpVersion 清，避免争夺区移动误清）。
        if (leavingAttach)
        {
            var host = card.AttachedTo;
            if (host != null)
            {
                host.AttachedCards?.Remove(card);
                card.AttachedTo = null;
            }
            // 【NP73·2026-11-21 修复】`IsAttached` 必须与 `AttachedTo` 一起清。
            // 旧实现只清 `AttachedTo`（外加宿主列表移除），`IsAttached` 残留 true ⇒
            // "已经完全不是附属的卡"仍被各处当附属看：典型是 `CollectEachPlayerPickCandidates`
            // 的 `if (c.IsAttached) continue;`（把一张正常角色排除出候选）、`CardPickChannel.IsCat1`
            // （选卡通道判成 cat-2）、以及"形态附属"的类别判定。
            // 触发路径：CQ033「把角色或附属封印在其上」——附属从附属区进封印区时正走这里。
            // 与 `ResetToBaseState` 的语义一致（离场即不再是附属），只是封印区不经过那一步。
            card.IsAttached = false;
        }

        // D49：封印卡自身离场（SealedZone → 其他区）——清封印关系（与附属对称）。
        if (card.CurrentZone == CardZone.SealedZone && targetZone != CardZone.SealedZone)
        {
            var sealedTarget = card.SealedBy;
            if (sealedTarget != null)
            {
                sealedTarget.SealedCards?.Remove(card);
                if (sealedTarget.SealedCards != null && sealedTarget.SealedCards.Count == 0)
                    sealedTarget.IsSealed = false;
                card.SealedBy = null;
            }
            card.IsSeal = false;
        }

        // 【需求2】宿主连带脱离：以"版本号是否变动"为唯一判据。
        // 旧实现（已删）为 `if (card.IsSealed && targetZone != CardZone.SealedZone) DetachSealedCards(card);`
        // ——只排除"目标=封印区"、**不判离场/版本号**，导致"争夺区↔争夺区"移动也把封印退回手牌（BUG）。
        // 现统一：附属按连带模式处置（递归）、封印卡回 OWNER 手牌，两者同一判据（用户口径"完全一致"）。
        // 例外：目标区=封印区（宿主被移入封印区）时不退自身封印。
        if (willBumpVersion)
        {
            DetachHostRelations(card, includeSeals: targetZone != CardZone.SealedZone);
        }
        return faceUpFieldVersion;
    }

    /// <summary>
    /// 宿主离开场上（地区赢取特例）时，将其结附的附属（按添加顺序，递归其附属层级）返回各自拥有者牌库底。
    /// 递归安全：附属自身 AttachedCards 为空时停止；MoveToDeckBottom 内部会再次经过本 detach 逻辑但无操作。
    /// 顺序要求（Q5）：逐个按序送入，供后续 UI 动画逐个播放。
    /// </summary>
    private void DetachAttachmentsToDeckBottom(CardInstance host)
    {
        if (host?.AttachedCards == null || host.AttachedCards.Count == 0) return;
        foreach (var att in host.AttachedCards)
        {
            att.AttachedTo = null;                       // 断开双向引用（宿主列表稍后 Clear）
            _pendingLeftBloodRefs.Remove(att.UID);       // 地区赢取送牌库底（未进墓地），不触发墓地迁回封印
            MoveToDeckBottom(att, att.OwnerId, false);   // 经统一移动：离开场上→若 att 有附属会递归（同 AreaWon 模式）
        }
        host.AttachedCards.Clear();
    }

    /// <summary>
    /// 宿主离开场上（卡因其他卡效果 / 伤害系统离场：返回手牌、卡组、被封印）时，
    /// 将其结附的附属（按添加顺序，递归其附属层级）送入各自拥有者【弃牌堆】。
    /// 递归安全：附属自身 AttachedCards 为空时停止；MoveToGraveyard 内部会再次经过本 detach 逻辑但无操作。
    /// 顺序要求：逐个按序送入，供后续 UI 动画逐个播放。
    /// </summary>
    private void DetachAttachmentsToGraveyard(CardInstance host)
    {
        if (host?.AttachedCards == null || host.AttachedCards.Count == 0) return;
        // 消灭御守会从宿主的列表摘除本体，必须快照遍历。地区赢取另走归库路径。
        foreach (var att in new List<CardInstance>(host.AttachedCards))
        {
            if (att == null || att.CurrentZone != CardZone.AttachedZone || !ReferenceEquals(att.AttachedTo, host)) continue;
            if (att.PlayerTemplate?.CharacterWhileAttached == true && !att.IsCovert)
            {
                // 先保留宿主和地区，供死亡事实、触发条件及连带附属读取。
                if (!_cardManager.DestroyInstance(att) && att.CurrentZone == CardZone.AttachedZone
                    && ReferenceEquals(att.AttachedTo, host))
                    ReleaseProtectedCharacter(att, host);
                continue;
            }
            att.AttachedTo = null;                       // 断开双向引用（宿主列表稍后 Clear）
            MoveToGraveyard(att, att.OwnerId);           // 经统一移动：离开场上→若 att 有附属会递归进墓地
        }
        host.AttachedCards.Clear();
    }

    // 宿主离场而消灭被阻止时，御守留在原地区。不进出场、不换版，也不拆掉御守自己的附属。
    private void ReleaseProtectedCharacter(CardInstance card, CardInstance host)
    {
        EE?.UnregisterPersistent(card);
        host.AttachedCards.Remove(card);
        card.AttachedTo = null;
        card.IsAttached = false;
        _attached.Remove(card);
        card.CurrentZone = CardZone.AreaZone;
        _area.Add(card);
        EE?.RegisterPersistent(card);
        FireMoved(card, CardZone.AreaZone, card.ControllerId, card.ZoneDetailId, bumpVersion: false);
    }

    /// <summary>
    /// 宿主（被封印的卡）离开场上时，将其封印的封印卡（按添加顺序）返回各自拥有者【手牌】。
    /// 规则（需求③）：被封印的卡从场上离开（入墓地/回手牌/回卡组/角色翻面）时，封印卡回 OWNER 手牌；
    /// 与附属（进墓地/回库底）去向不同，封印一律回 OWNER 手牌（无论 Normal 还是 AreaWon 模式，见需求④）。
    /// 递归安全：封印卡自身 SealedCards 通常为空（封印不嵌套）；若其带有附属，
    /// MoveToHand 内部会再次经过 RemoveFromAllZones → DetachAttachmentsToGraveyard 把附属送墓地（Q11 防御性）。
    /// </summary>
    private void DetachSealedCards(CardInstance host)
    {
        if (host?.SealedCards == null || host.SealedCards.Count == 0) return;
        foreach (var seal in host.SealedCards)
        {
            seal.SealedBy = null;                 // 断开双向引用（宿主列表稍后 Clear）
            seal.IsSeal = false;                  // 清除封印卡标记
            // 【JC119】记录"因宿主离场而刚由封印回手"（死亡触发的"展示并免费打出其中一张"据此识别）
            seal.ReturnedFromSealHostUid = host.UID;
            MoveToHand(seal, seal.OwnerId);        // 封印卡回 OWNER 手牌（不区分 AreaWon/Normal）
        }
        host.SealedCards.Clear();
        host.IsSealed = false;
        EE?.ReevaluatePrereqs(host.ControllerId);
        EE?.ReevaluateAuras(host.ControllerId);
    }

    /// <summary>【版本号变动连带·可复用】宿主关系脱离：附属按当前连带模式处置
    /// （Normal→各自拥有者墓地 / AreaWon→各自拥有者牌库底），封印卡回各自拥有者手牌。
    /// 供"不换区但版本号变动"的场合复用（翻面 / GM flip / 效果 Uncover 等），
    /// 与 `RemoveFromAllZones` 的离场连带**共用同一份规则**（避免 PM 里两份实现漂移）。
    /// <paramref name="includeSeals"/>=false 用于"目标区=封印区"的例外（宿主被移入封印区时不退自身封印）。</summary>
    public void DetachHostRelations(CardInstance host, bool includeSeals = true)
    {
        if (host == null) return;
        if (_detachMode == DetachMode.AreaWon)
            DetachAttachmentsToDeckBottom(host);
        else
            DetachAttachmentsToGraveyard(host);
        if (includeSeals)
            DetachSealedCards(host);
    }

    /// <summary>
    /// 原地夺控或归还：只改操控者，不改拥有者、版本号或区位，不收离场。
    /// 仍刷新光环、前提和界面；敌我限制由结算按实时操控关系复检。
    /// </summary>
    public void ChangeController(CardInstance card, int newControllerId)
    {
        if (card == null || newControllerId <= 0 || card.ControllerId == newControllerId) return;
        int oldController = card.ControllerId;
        card.ControllerId = newControllerId;
        if (VerboseMoves) GD.Print($"[夺控LOG] {card.PlayerTemplate?.CardName}(UID={card.UID}) {oldController}→{newControllerId} 区域={card.CurrentZone}，版本号保持 {card.VersionId}");
        // 夺控影响持续光环（D19-③）：控制权变更后必须重算光环集合，否则
        // 旧控制者一侧的"对他者授予"不会被撤销，反复夺控会叠加攻击力。
        // 复用 FireMoved 统一出口：先 ReevaluatePrereqs（改写数据），再 OnPostMove→ReevaluateAuras(old)+ReevaluateAuras(new)，
        // 真正换区由各自的移动入口提交区位和操控者，只发最终的 FireMoved。
        FireMoved(card, card.CurrentZone, newControllerId, "夺控", bumpVersion: false);
        EE?.ReevaluateAuras(oldController);
    }

    /// <summary>【判据单一来源】该次区域移动是否刷新版本号：仅"争夺区→争夺区"不刷新
    /// （含跨地区机动、夺控换边），其余一律刷新。必须与 <see cref="FireMoved"/> / <see cref="MoveToArea"/>
    /// 采用的是同一判据，避免"连带脱离 / 目标丢失 / 封印回手"与版本号分叉。</summary>
    public static bool WillBumpVersionOnMove(CardZone from, CardZone to)
        => !(from == CardZone.AreaZone && to == CardZone.AreaZone);

    /// <summary>
    /// 移动统一出口：UI 刷新 + 派生数据重算 + 目标版本号失效 + Moved 总线广播。
    /// bumpVersion=false 时【不刷新版本号】，用于"争夺区→争夺区"移动（含跨地区机动、含夺控换边）：
    /// 按规则该类移动不使以其为目标的效果丢失；离开争夺区（进堆叠/手牌/墓地等）仍照常刷新。
    /// </summary>
    private void FireMoved(CardInstance card, CardZone zone, int playerId, string detailId, bool bumpVersion = true,
        bool transformedEntry = false)
    {
        EE?.ClearControlEffectsAfterMove(card);
        OnCardMoved?.Invoke(card, zone, playerId, detailId);
        // D19-⑧：所有区域移动的"后置全局刷新"统一收口此处（MoveToArea/MoveToHand/MoveToAsset/
        // PM 命令的 MoveAreaToArea 等专用方法都经此出口，而 MoveCard 也走 MoveToX，故只需在此一处）。
        // 注意顺序：必须先 ReevaluatePrereqs（用新控制者/新忠诚重算并改写数据），再 RefreshFirstStrikeStats
        // （把最新数据刷到 UI）；反之 UI 会显示重算前的旧值，表现为"数据变了 UI 没刷"。
        EE?.ReevaluatePrereqs(playerId);
        // 【P3·B】"所在地区无敌方角色"这类前提取决于**对手**在该地区的卡：
        // 对手的卡进出该地区时，重算的是"移动者控制者"的持续效果，本方卡不会重判 → 这里再对另一方重算一次
        // （与 ReevaluateAuras 的"新旧地区都重算"同思路；ReevaluatePrereqs 内部按 playerId 过滤，重复调用无害）。
        EE?.ReevaluatePrereqs(playerId == 1 ? 2 : 1);
        TurnManagerRef?.RefreshFirstStrikeStats();
        // 【MVC 收口】所有 move 路径（MoveToX / MoveCard / PM 命令专用移动）经此唯一出口，
        // 由 View 层订阅后统一刷新派生 UI（资产区领域忠诚、地区能力统计、分数、持续效果态），
        // 调用方无需再逐处手动调 SyncDerivedUI / RefreshStatsLabels。
        OnPostMove?.Invoke(card, zone, playerId, detailId);
        // 目标有效性版本号（D16 丢失目标新方案）：区域移动使目标状态版本失效，
        // 堆叠条目结算时比对入栈时记录的 VersionId 即可判丢失，无需逐属性广播。
        // 例外（2026-08-11）：争夺区→争夺区移动（含跨地区、含夺控换边）不刷新版本号，
        // 其"本地区/本方敌方"类限制改由结算时 TargetValidity.Check 按入栈快照复检。
        int fireMovedVerBefore = card.VersionId;
        if (bumpVersion)
        {
            card.BumpVersionForTransition(preserveTransform: transformedEntry);
            if (VerboseMoves) GD.Print($"🔢 [版本号] FireMoved BumpVersion: {card.PlayerTemplate?.CardName}(UID={card.UID}) 版本号 {fireMovedVerBefore}→{card.VersionId}（区域移动触发）");
        }
        else
        {
            if (VerboseMoves) GD.Print($"🔢 [版本号] 争夺区→争夺区移动，不刷新版本号（当前={card.VersionId}）：{card.PlayerTemplate?.CardName}(UID={card.UID})");
        }
        // 目标丢失总线：区域移动(进/出墓地、手牌、封印区、换宿主、离场)统一经此发 Moved，
        // 覆盖丢失规则 ①②④⑤⑧⑨ 的"离开原区域"。订阅方 TurnManager 扫描堆叠置目标丢失标记。
        _cardManager.NotifyCardStateChanged(card, CardChangeKind.Moved);
    }

    /// <summary>
    /// 调试翻面后刷新区位表现。SetCovert 已推进版本号，不在这里重复变版。
    /// </summary>
    public void FireCovert(CardInstance card)
    {
        if (card == null) return;
        FireMoved(card, card.CurrentZone, card.ControllerId, card.ZoneDetailId, bumpVersion: false);
    }

    // ============================================================
    // 统一移动接口
    // ============================================================
    public void MoveCard(CardInstance card, CardZone targetZone, int playerId, string detailId = null)
    {
        if (card == null) return;
        switch (targetZone)
        {
            case CardZone.Hand: MoveToHand(card, playerId); break;
            case CardZone.Graveyard:
            case CardZone.HeadquartersZone: MoveToGraveyard(card, playerId); break;
            case CardZone.AssetZone: MoveToAsset(card, playerId); break;
            case CardZone.AreaZone: MoveToArea(card, detailId ?? "", playerId); break;
            case CardZone.AttachedZone: MoveToAttachedZone(card, detailId ?? "", playerId); break;
            case CardZone.SealedZone: MoveToSealedZone(card, detailId ?? "", playerId); break;
            case CardZone.ScoreZone: MoveToScore(card, playerId); break;
            case CardZone.CouncilZone: MoveToCouncil(card, playerId); break;
            case CardZone.Deck: MoveToDeckBottom(card, playerId, false); break;
            case CardZone.Stack: MoveToStack(card, playerId); break;
            default:
                GD.PrintErr($"【ZoneManager】不支持的目标区域: {targetZone}");
                break;
        }
        // 注意：后置全局刷新（RefreshFirstStrikeStats + ReevaluatePrereqs）已统一收口到 FireMoved，
        // 所有 MoveToX 专用方法与 MoveCard 均经此出口，无需在此重复。
    }

    // ============================================================
    // 便捷方法
    // ============================================================
    /// <summary>进入堆叠区：暗藏者现身（快速能力）入栈 / 事务卡打出时调用。
    /// 默认**不重置状态**（暗藏者已在入栈前翻面为正面）；
    /// `resetToBaseState=true` 时按"入墓"同一套副作用收尾（归属归一 + 基础状态复位），
    /// 供事务卡打出使用 —— 保证除"所在区域"外与原先"入堆叠即入墓"逐项一致。
    /// 离开争夺区按连带模式处置附属/封印（与 Normal 离场一致，满足需求③/④）。
    /// 此移动使 CurrentZone 变为 Stack，结算时 MoveToArea 的 fromZone != AreaZone
    /// 自然触发 EnterTrigger（“回地区触发进场触发是正常情况”）。</summary>
    public void MoveToStack(CardInstance card, int playerId, bool resetToBaseState = false, bool duringReveal = false)
    {
        if (card == null) return;
        using var departure = !duringReveal ? BeginFieldDeparture(card, CardZone.Stack.ToString()) : null;
        // 付费现身可能已翻正；随即入栈仍是同一次从暗藏开始的现身，不登记返核。
        RemoveFromAllZones(card, CardZone.Stack);
        if (resetToBaseState)
        {
            // 打出者是堆叠上的操控者。先落区并设置操控者，不给旧区域发一次虚假的移动。
            card.CurrentZone = CardZone.Stack;
            card.ZoneDetailId = null;
            card.ControllerId = playerId;
            card.ResetToBaseState();
        }
        card.CurrentZone = CardZone.Stack;
        card.ZoneDetailId = null;
        _stack.Add(card);   // 记入堆叠桶：供 ToSnapshot 导出 / 客户端投影重建卡实例
        if (VerboseMoves) GD.Print($"[ZoneManager] {card.PlayerTemplate?.CardName} 进入堆叠区 (玩家{playerId})");
        FireMoved(card, CardZone.Stack, playerId, null);
    }

    // 一次旧身份离场只收集一次；版本钩子内的指示物消失不能再发同一个事件。
    private readonly HashSet<CardInstance> _collectingFieldDepartures = new();

    internal System.IDisposable DeferFieldTriggers()
    {
        var turn = TurnManagerRef;
        if (turn == null) return null;
        turn.BeginTriggerBatch();
        return new FieldTriggerScope(turn.EndTriggerBatch);
    }

    private sealed class FieldTriggerScope : System.IDisposable
    {
        private System.Action _end;
        internal FieldTriggerScope(System.Action end) => _end = end;
        public void Dispose()
        {
            var end = _end;
            _end = null;
            end?.Invoke();
        }
    }

    internal System.IDisposable BeginFieldDeparture(CardInstance card, string destination,
        bool detach = false, CardZone? fromZone = null)
    {
        var from = fromZone ?? card.CurrentZone;
        if (!TokenLifecycleRule.IsOnField(from) || !_collectingFieldDepartures.Add(card)) return null;
        var batch = DeferFieldTriggers();
        var scope = new FieldTriggerScope(() =>
        {
            _collectingFieldDepartures.Remove(card);
            batch?.Dispose();
        });
        try
        {
            EmitCardLeftIfLeavingField(card, from, destination);
            if (detach) DetachHostRelations(card);
            return scope;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    /// <summary>【P1·触发接线】离场触发（OnCardLeft）：仅当卡"原本在场上"时广播。
    /// 必须在区域字段被改写**之前**调用（OnCardLeft 的 TargetAreaId 取离开时的 ZoneDetailId）。
    /// 【A13·2026-11-19 用户裁定】「离场」＝**任意形式**从争夺区前往非争夺区（**含死亡**，`MoveToGraveyard`
    /// 也走这里）＋ 场上正面翻面为背面（见 `ResolveFaceDownFlip`）。⇒ `OnCardLeft` 与 `OnCardDied`
    /// **不再互补**：同一张卡只能留一条 `OnCardLeft`，否则一次死亡双触发。</summary>
    private void EmitCardLeftIfLeavingField(CardInstance card, CardZone fromZone, string toZoneName)
    {
        bool wasOnField = fromZone == CardZone.AreaZone || fromZone == CardZone.AttachedZone
                          || fromZone == CardZone.SealedZone;
        if (!wasOnField) return;
        // 先收集旧身份，不能在翻背、变版清标志或修改控制者后再读来源资格。
        bool wasCovert = fromZone == CardZone.AreaZone && card.IsCovert;
        bool wasChar = fromZone == CardZone.AreaZone && !card.IsCovert
            && (card.EffectiveCategoryFlag & CardCategory.Character) != 0;
        int leftController = card.EffectiveControllerId;
        var leftCounters = new Dictionary<string, int>(System.StringComparer.Ordinal);
        if (card.Counters != null)
            foreach (var kv in card.Counters)
                if (kv.Value > 0) leftCounters[kv.Key] = kv.Value;
        if (card.IsDying)
        {
            if (card.HadCounterAtDeath("锁定标志") && !leftCounters.ContainsKey("锁定标志"))
                leftCounters["锁定标志"] = 1;
            if (card.HadCounterAtDeath("锁定标记") && !leftCounters.ContainsKey("锁定标记"))
                leftCounters["锁定标记"] = 1;
        }
        // 【MSBQ01·MS-R01 裁定 B】角色离场前捕获其上结附的名为「鲜血」的附属实例列表；
        // 紧接着拆附属进墓地并完成版本号递增后，由 `MoveToGraveyard` 回填其入墓后精确版本号。
        List<LeftAttachedCardRef> leftBloodRefs = null;
        if (wasChar && card.AttachedCards != null && card.AttachedCards.Count > 0)
        {
            foreach (var att in card.AttachedCards)
            {
                if (att == null || att.IsDying) continue;
                if (!DeckSearchFilter.Matches("名称:鲜血", att)) continue;
                var bloodRef = new LeftAttachedCardRef(att);
                leftBloodRefs ??= new List<LeftAttachedCardRef>();
                leftBloodRefs.Add(bloodRef);
                if (!_pendingLeftBloodRefs.TryGetValue(att.UID, out var pendingList))
                {
                    pendingList = new List<LeftAttachedCardRef>();
                    _pendingLeftBloodRefs[att.UID] = pendingList;
                }
                pendingList.Add(bloodRef);
            }
        }
        _triggerEmitPoints?.OnCardLeft(card, leftController, fromZone.ToString(), toZoneName,
            hasLeaveSnapshot: true, leftWasCharacter: wasChar, leftWasCovert: wasCovert,
            leftCounters: leftCounters, leftAttachedBloodRefs: leftBloodRefs);
    }

    /// <summary>
    /// 正面翻背后收集潜伏与附属死亡，和变更前的离场事件合在同一批次。
    /// </summary>
    internal void ResolveFaceDownFlip(CardInstance card, int? faceUpFieldVersion)
    {
        var turnManager = EffectEngineRef?.TurnManagerRef;
        turnManager?.BeginTriggerBatch();
        try
        {
            if (card.CurrentZone == CardZone.AreaZone) SlowKeywordRule.ApplyOnEntry(card);
            _triggerEmitPoints?.OnLatent(card, card.ControllerId, card.ZoneDetailId ?? "");
            if (card.CurrentZone is not (CardZone.AreaZone or CardZone.AttachedZone or CardZone.SealedZone)) return;

            // 离场已在正面时收集，附属此时才离场。
            AttachmentRule.EnforceOnCovertChange(card, _cardManager);
            EffectEngineRef?.ClearControlEffectsAfterFlip(card);
            OfferCoreReturnAfterVersionChange(card, faceUpFieldVersion);
        }
        finally
        {
            turnManager?.EndTriggerBatch();
        }
    }

    /// <summary>进入手牌：转移归属 + 重置临时状态，清 ZoneDetailId</summary>
    public void MoveToHand(CardInstance card, int playerId)
    {
        if (card == null) return;
        var historyFrom = card.CurrentZone;
        if (VanishTokenIfLeavingPlay(card, CardZone.Hand)) return;   // 【Token 生命周期】离场即消失
        using var departure = BeginFieldDeparture(card, CardZone.Hand.ToString());
        int? faceUpFieldVersion = RemoveFromAllZones(card, CardZone.Hand);
        card.ControllerId = playerId;
        card.ResetToBaseState();
        card.CurrentZone = CardZone.Hand;
        card.ZoneDetailId = null;
        Ensure(_hand, playerId).Add(card);
        if (HasHandPersistentEffects(card)) EE?.RegisterPersistent(card);
        if (VerboseMoves) GD.Print($"[ZoneManager] {card.PlayerTemplate?.CardName} 进入玩家{playerId}手牌");
        FireMoved(card, CardZone.Hand, playerId, null);
        TurnManagerRef?.RecordHistoryMovement(card, historyFrom, CardZone.Hand, playerId);
        OfferCoreReturnAfterVersionChange(card, faceUpFieldVersion);
    }

    private static bool HasHandPersistentEffects(CardInstance card)
        => EffectEngine.EffectsOf(card).Exists(effect => effect != null && effect.Scope == ZoneScope.HandZone
            && effect.Timing is EffectTiming.Continuous or EffectTiming.Static);

    /// <summary>进入墓地：转移归属 + 重置临时状态</summary>
    /// <param name="cause">【R06】致因事实（`Unknown` 缺省）。只有弃牌动作会传 `Discard` 或 `DiscardCost`，
    /// 触发监听据此区分真实弃牌和直接送墓。</param>
    public void MoveToGraveyard(CardInstance card, int playerId, GraveyardEntryCause cause = GraveyardEntryCause.Unknown,
        bool? byEffect = null)
        => MoveToGraveyard(card, playerId, ruleSacrifice: false, cause, byEffect);

    public bool HasHeadquarters(int playerId) => _headquartersPlayers.Contains(playerId);

    public List<int> GetHeadquartersPlayers()
    {
        var players = new List<int>(_headquartersPlayers);
        players.Sort();
        return players;
    }

    public bool OpenHeadquarters(int playerId)
    {
        if (playerId is not (1 or 2) || !_headquartersPlayers.Add(playerId)) return false;
        var migrating = Filter(_graveyard, playerId).ToArray();
        foreach (var card in migrating)
        {
            card.ZoneBeforeVersionChange = card.CurrentZone;
            card.CurrentZone = CardZone.HeadquartersZone;
        }
        foreach (var card in migrating)
            FireMoved(card, CardZone.HeadquartersZone, playerId, null);
        return true;
    }

    public bool CanAffectGraveyard(int actor, int playerId) => !HasHeadquarters(playerId) || actor == playerId;

    public List<CardInstance> GetGraveyardCards(int playerId) => Filter(_graveyard, playerId);

    public List<CardInstance> GetGraveyardCardsForEffect(int actor, int playerId)
    {
        var result = new List<CardInstance>();
        AppendGraveyardTargets(result, GetGraveyardCards(playerId), actor);
        return result;
    }

    internal static void AppendGraveyardTargets(List<CardInstance> result, List<CardInstance> graveyard, int actor)
    {
        foreach (var card in graveyard)
            if (card.CurrentZone != CardZone.HeadquartersZone || card.EffectiveControllerId == actor)
                result.Add(card);
    }

    internal void MoveToGraveyard(CardInstance card, int playerId, bool ruleSacrifice,
        GraveyardEntryCause cause = GraveyardEntryCause.Unknown, bool? byEffect = null,
        int originPlayerId = TriggerContext.NoPlayer)
    {
        if (card == null) return;
        var destination = HasHeadquarters(playerId) ? CardZone.HeadquartersZone : CardZone.Graveyard;
        // 同一个实例已在同一席同一墓地：没有发生入墓，不重置、不变版，也不广播。
        // 仍允许牌从其他区域进入，以及需要改变所属墓地桶的真实迁移。
        if (card.CurrentZone == destination && _graveyard.TryGetValue(playerId, out var currentPile)
            && currentPile.Contains(card)) return;

        // 【S04·2026-12-03】**入墓致因是二维事实**：`cause` 说明"走的哪条路"（弃牌/磨牌/搬运），
        // `byEffect` 说明"是不是效果造成的"。两者正交：效果弃牌＝(Discard, true)，手牌上限＝(Discard, false)，
        // 支付弃牌代价＝(DiscardCost, false)，效果直接送墓＝(Effect, true)，PM 搬运＝(Move, false)。
        //
        // 异步效果回包和规则动作可能经过同一个调用栈，必须由实际执行入口提供致因。
        bool isEffectEntry = byEffect ?? (cause == GraveyardEntryCause.Effect);
        if (cause == GraveyardEntryCause.Unknown && isEffectEntry) cause = GraveyardEntryCause.Effect;

        // 【Token 生命周期·2026-11-24】指示物"死亡/被消灭/被牺牲"同样**不进墓地**：离开场上即从游戏中消失。
        // 放在最前（连「永恒」替代之前）：规则上指示物根本不进墓地，"不因能力进墓地"的替代对它没有对象。
        // 死亡事件本身不受影响——`CardManager` 的死亡广播在调用本方法**之前**已发出（方案要求"角色 Token
        // 实际死亡时仍发死亡事件，目的区事件只在实际进入相应区位时发"）。
        if (VanishTokenIfLeavingPlay(card, destination)) return;

        // 【LC015 莲月合一·永恒】**替代式**：已置入场中的「永恒」卡不会因**任何能力**进墓地
        // （FAQ：「若此卡已置入场中，不会因任何能力置入墓地，但此卡在堆叠中可被抹除现实指定」）。
        // 独有复数裁决属于规则动作；永恒只替代能力造成的移墓。
        if (!ruleSacrifice && Script.Manager.EternalCardRule.IsProtectedFromGraveyard(card))
        {
            GD.Print($"[ZoneManager] ♾ 永恒：{card.PlayerTemplate?.CardName} 已置入场中，替代「置入墓地」→ 留在原处（{card.CurrentZone}）");
            return;
        }

        // 【传闻·2026-11-09】进入前所在区（供 `TriggerContext.PreviousZone`）：
        // 必须在 `RemoveFromAllZones`/改 `CurrentZone` **之前**抓，否则读到的是墓地自己。
        CardZone fromZone = card.CurrentZone;
        int fromPlayerId = originPlayerId is 1 or 2 ? originPlayerId : card.OwnerId;
        bool wasFamous = fromZone is CardZone.Hand or CardZone.Deck && FamousKeywordRule.WasFamousAtGraveyardOrigin(card);

        // 【A13·2026-11-19 用户裁定】「任意形式从争夺区前往非争夺区都算离场」⇒ **死亡也广播 `OnCardLeft`**。
        // 用户原话把"死亡"包含在"任意形式"里；此前 `OnCardLeft` 与 `OnCardDied` 互斥，
        // 于是"离场触发"在卡被打死时永远不响（CQ038 的逻辑武器随宿主死亡不回手、CQ013 死亡不清场）。
        // 必须在 `RemoveFromAllZones`/`ResetToBaseState` **之前**：消费方要读"离开前所在地区"与
        // 卡上的标志（`ResetToBaseState` 会清空 `Counters`）。
        using var departure = BeginFieldDeparture(card, destination.ToString());

        // 【XQ010】解除结附（例如初拥）也可能改变操控者，必须在摘牌之前保存真正的旧操控者。
        if (fromZone == CardZone.AreaZone || fromZone == CardZone.AttachedZone || fromZone == CardZone.SealedZone)
            card.LastControllerBeforeDeath = card.ControllerId;
        int? faceUpFieldVersion = RemoveFromAllZones(card, destination);
        card.ControllerId = playerId;
        card.ResetToBaseState();
        card.CurrentZone = destination;
        card.ZoneDetailId = null;
        Ensure(_graveyard, playerId).Add(card);
        if (VerboseMoves) GD.Print($"[ZoneManager] {card.PlayerTemplate?.CardName} 进入墓地");
        FireMoved(card, destination, playerId, null);
        // 【MSBQ01·MS-R01 裁定 B】若该卡是刚随离场角色拆下进墓地的「鲜血」附属，
        // 在 `FireMoved` 完成入墓版本号递增后立即回填精确版本号并标记已落地墓地。
        if (_pendingLeftBloodRefs.Remove(card.UID, out var landedRefs))
        {
            foreach (var r in landedRefs)
            {
                r.VersionId = card.VersionId;
                r.LandedInGraveyard = true;
            }
        }

        // 【转生·2026-11-09 用户口径】"以任意形式进入墓地/封印区触发"。
        // 这里是**进墓地的唯一出口**（消灭/牺牲/弃置/搬运/磨牌全经此），所以"任意形式"不需要逐个补。
        // 必须放在 `FireMoved` **之后**：此刻 `CurrentZone`/`ZoneDetailId` 才定稿
        // （`ZoneDetailId` 已被清空），触发条件读到的确实是"已在墓地"。
        // 上面「永恒」那条提前 return ⇒ 没真进墓地的卡不会误触发。
        // 【传闻·2026-11-09】`fromZone`＝**进入前所在区**（此刻 `card.CurrentZone` 已改成墓地，
        // 必须用开头抓好的快照）：传闻只认"从手牌或牌库进来"，靠它区分。
        _triggerEmitPoints?.EnterGraveyard(card, card.OwnerId, fromZone, cause, isEffectEntry, fromPlayerId, wasFamous);
        // 【CQ-F02·NP09】牌库入墓批次事实：单卡从牌库入墓立刻发一批，批次期内按牌库拥有者合批并在最外层结束时广播。
        if (fromZone == CardZone.Deck)
            RecordDeckToGraveyardBatch(card.OwnerId, card);
        OfferCoreReturnAfterVersionChange(card, faceUpFieldVersion);
    }

    // ==================== 【MSBQ01·MS-R01 裁定 B】宿主离场鲜血入墓版本号回填表 ====================
    private readonly Dictionary<string, List<LeftAttachedCardRef>> _pendingLeftBloodRefs = new();

    // ==================== 【CQ-F02·NP09】牌库入墓批次收集 ====================
    private int _deckToGraveBatchDepth;
    private readonly List<int> _deckToGraveBatchOrder = new();
    private readonly Dictionary<int, List<CardInstance>> _deckToGraveBatchByOwner = new();

    /// <summary>开启「同一次牌库入墓动作」批次（可嵌套；须配对 `try/finally { EndDeckToGraveyardBatch(); }`）。</summary>
    public void BeginDeckToGraveyardBatch() => _deckToGraveBatchDepth++;

    /// <summary>结束批次；最外层归零时按发生顺序向每个牌库拥有者广播一次 `OnDeckCardsEnteredGraveyard`。</summary>
    public void EndDeckToGraveyardBatch()
    {
        if (_deckToGraveBatchDepth <= 0) return;
        _deckToGraveBatchDepth--;
        if (_deckToGraveBatchDepth > 0) return;
        if (_deckToGraveBatchOrder.Count == 0) return;
        var owners = new List<int>(_deckToGraveBatchOrder);
        var byOwner = new Dictionary<int, List<CardInstance>>();
        foreach (var pid in owners)
            if (_deckToGraveBatchByOwner.TryGetValue(pid, out var list) && list.Count > 0)
                byOwner[pid] = new List<CardInstance>(list);
        _deckToGraveBatchOrder.Clear();
        _deckToGraveBatchByOwner.Clear();
        foreach (var pid in owners)
            if (byOwner.TryGetValue(pid, out var list))
                _triggerEmitPoints?.DeckCardsEnteredGraveyard(pid, list);
    }

    private void RecordDeckToGraveyardBatch(int deckOwnerId, CardInstance card)
    {
        if (card == null) return;
        if (_deckToGraveBatchDepth > 0)
        {
            if (!_deckToGraveBatchByOwner.TryGetValue(deckOwnerId, out var list))
            {
                list = new List<CardInstance>();
                _deckToGraveBatchByOwner[deckOwnerId] = list;
                _deckToGraveBatchOrder.Add(deckOwnerId);
            }
            list.Add(card);
            return;
        }
        _triggerEmitPoints?.DeckCardsEnteredGraveyard(deckOwnerId, new List<CardInstance> { card });
    }

    /// <summary>进入资产区：转移归属；保留颜色/领域信息，不重置状态</summary>
    public void MoveToAsset(CardInstance card, int playerId)
    {
        if (card == null) return;
        if (VanishTokenIfLeavingPlay(card, CardZone.AssetZone)) return;   // 【Token 生命周期】离场即消失
        // 【CQ-F10·A13】从场上（争夺区/附属区/封印区）进入资产区也属于离开场上 ⇒ 变更前广播 OnCardLeft。
        using var departure = BeginFieldDeparture(card, CardZone.AssetZone.ToString());
        int? faceUpFieldVersion = RemoveFromAllZones(card, CardZone.AssetZone);
        card.ControllerId = playerId;
        // 资产区保留状态，不调用 ResetToBaseState
        card.CurrentZone = CardZone.AssetZone;
        card.ZoneDetailId = null;
        Ensure(_asset, playerId).Add(card);
        if (VerboseMoves) GD.Print($"[ZoneManager] {card.PlayerTemplate?.CardName} 进入玩家{playerId}资产区");
        FireMoved(card, CardZone.AssetZone, playerId, null);
        OfferCoreReturnAfterVersionChange(card, faceUpFieldVersion);
    }

    /// <summary>原任务牌成为一个新地区，先注册再广播，不进入任何一侧争夺区。</summary>
    public bool PlaceTaskArea(CardInstance card, int playerId)
    {
        var areas = TurnManagerRef?.AreaManagerRef;
        if (areas == null || card?.PlayerTemplate?.GetTaskAreaView() == null || playerId is not (1 or 2)
            || areas.GetSlotIndex(card.UID) > 0 || card.IsCovert
            || card.CurrentZone is CardZone.AreaZone or CardZone.AttachedZone)
            return false;

        RemoveFromAllZones(card, CardZone.AreaZone);
        card.ControllerId = playerId;
        card.CurrentZone = CardZone.AreaZone;
        card.ZoneDetailId = card.UID;
        areas.AppendTaskArea(card);
        FireMoved(card, CardZone.AreaZone, playerId, card.UID);
        _triggerEmitPoints?.EnterTrigger(card, playerId, card.UID);
        if (card.CurrentZone == CardZone.AreaZone) EE?.RegisterPersistent(card);
        return true;
    }

    /// <summary>进入争夺区：detailId 为地区UID；保留状态(进入场上保留打出时状态)</summary>
    public void MoveToArea(CardInstance card, string areaDetailId, int playerId, bool chooseByConfusion = false,
        bool enterTapped = false)
        => MoveToAreaCore(card, areaDetailId, playerId, chooseByConfusion, enterTapped, transformedEntry: false);

    // 摘牌后到落点提交前，CurrentZone 仍是旧区；此时不得把结附清理产生的还控当成原地换边。
    internal bool IsInCommittedFieldBucket(CardInstance card)
        => card != null && (card.CurrentZone == CardZone.AreaZone && _area.Contains(card)
                            || card.CurrentZone == CardZone.AttachedZone && _attached.Contains(card));

    internal void MoveTransformedAttachmentToArea(CardInstance card, string areaDetailId)
    {
        if (card?.CurrentZone != CardZone.AttachedZone || !card.IsTransformed) return;
        MoveToAreaCore(card, areaDetailId, card.EffectiveControllerId, chooseByConfusion: false,
            enterTapped: false, transformedEntry: true);
    }

    private void MoveToAreaCore(CardInstance card, string areaDetailId, int playerId, bool chooseByConfusion,
        bool enterTapped, bool transformedEntry)
    {
        if (card == null) return;
        // 进场判定依据：进入场地区前的来源区（此时 card.CurrentZone 仍为旧区，尚未被下方赋值覆盖）。
        // 仅当"非场地区 → 争夺区"时才视为进场（触发 EnterTrigger）；
        // 争夺区→争夺区移动（机动/夺控转移）fromZone 也是 AreaZone，不触发——符合规则（D37）。
        CardZone fromZone = card.CurrentZone;
        string fromAreaDetail = card.ZoneDetailId;
        // 【WM018-3·2026-11-30】「角色或附属不能从墓地进场」——放在唯一改区入口的最前段
        // （早于混乱重定向/控制者转移/版本号策略），拒绝时**不产生任何副作用**。
        // 只管"从墓地进场"：墓地→墓地、墓地→手牌/牌库/封印区 都不受影响（那些不是"进场"）。
        if (fromZone.IsGraveyardLike() && EE?.IsGraveyardLocked(card) == true)
        {
            GD.Print($"[ZoneManager] ⛔ 墓地被封锁（WM018-3）：{card.PlayerTemplate?.CardName} 不能从墓地进场");
            return;
        }
        // 此次移动以 playerId 作落点操控者，需要保留原操控者供规则裁决。
        // 争夺区→争夺区的移动虽不算"进场"，但**夺控换边会让新控制者凭空多一个名额占用**
        // （领袖/道途/独有都是"按控制者计"），故这条差异必须记录下来供下方补偿检查用。
        int fromController = card.ControllerId;
        // 目标版本号策略（2026-08-11）：争夺区→争夺区的移动【不刷新版本号】，
        // 含跨地区机动与夺控换边；以其为目标的效果不因此丢失（"本地区"限制另由结算快照复检）。
        // 入场操控者随这次迁移一起确定，只在最终 FireMoved 变版，不在旧区域再发一次。
        bool bumpVersion = WillBumpVersionOnMove(fromZone, CardZone.AreaZone);

        // 【LC 批B4·混乱】**进场落点重定向**：放在这里（MoveToArea 唯一出口）⇒ 覆盖全部**改区式**进场
        // （从手牌打出 / `move` 命令 / 别的卡置入 / 从墓地回场 / 从堆叠结算回地区），且只对
        // `fromZone != AreaZone` 的"进场"生效（争夺区→争夺区的机动不重掷，否则会无限改道）。
        // 判据＝ConfusionEntryRule。**玩家/命令原先指定的落点一律不作数**：它只作为"无混乱时的返回值"，
        // 随机池＝当前全部地区（含原地区 ⇒ 有概率不变）。
        // 原地翻面式**现身**（AreaZone→AreaZone）不经过本方法，由 `CardManager.RevealCard` 用同一份
        // `ConfusionEntryRule.ResolveLanding` 补掷（用户 2026-11-22：现身也必须吃混乱）。
        bool confusionEntering = ConfusionEntryRule.IsEntry(fromZone, CardZone.AreaZone)
                                 && ConfusionEntryRule.HasConfusion(card, EE);
        if (chooseByConfusion && !confusionEntering) return;
        string confusionIntendedArea = areaDetailId;
        if (confusionEntering)
        {
            var allAreas = TurnManagerRef?.AreaManagerRef?.GetOrderedAreaUids();
            areaDetailId = ConfusionEntryRule.ResolveLanding(card, areaDetailId, allAreas,
                TurnManagerRef?.RandomSource,
                a => EE?.IsEntryBlockedByOrgRule(card, a) == true, EE);   // FAQ：不能随机进入戒严地区
            if (chooseByConfusion && string.IsNullOrEmpty(areaDetailId)) return;
            if (!string.Equals(areaDetailId, confusionIntendedArea, System.StringComparison.Ordinal))
                GD.Print($"[ZoneManager] 🌀 混乱：{card.PlayerTemplate?.CardName} 原定进入 {confusionIntendedArea} → 随机改为 {areaDetailId}");
        }

        // 转变附属入区已经在换面前收过旧身份，不把后续入场再算一次。
        using var departure = bumpVersion && !transformedEntry
            ? BeginFieldDeparture(card, CardZone.AreaZone.ToString()) : null;
        int? faceUpFieldVersion = RemoveFromAllZones(card, CardZone.AreaZone);
        card.ControllerId = playerId;
        card.CurrentZone = CardZone.AreaZone;
        card.ZoneDetailId = areaDetailId;
        // BUG3 修复：角色移动时同步其结附的附属（AttachedCards）的 ZoneDetailId（仅改地区，不改 control）。
        // 附属在 AttachedZone，ZoneDetailId 记宿主地区；宿主移动后若不跟随，附属"本地区(IsLocalZone)"基准
        // 与 UI 位置会停留在旧地区。这里只同步地区，附属的操控者不随宿主一起变。
        SyncAttachedArea(card, areaDetailId);
        _area.Add(card);
        TurnManagerRef?.RecordHistoryAreaMovement(card, fromZone, fromAreaDetail, areaDetailId);
        if (enterTapped && fromZone != CardZone.AreaZone) card.SetTapped(true);
        if (VerboseMoves) GD.Print($"[ZoneManager] {card.PlayerTemplate?.CardName}(UID={card.UID}) 进入地区 {areaDetailId} (玩家{playerId})，当前版本号={card.VersionId}");
        FireMoved(card, CardZone.AreaZone, playerId, areaDetailId, bumpVersion, transformedEntry);
        if (fromController != playerId) EE?.ReevaluateAuras(fromController);
        // 【批4·2026-11-12 用户实测】"两个领袖同时在场的开窗要优先于触发弹出：先选完牺牲的领袖，
        // 才能弹触发排序窗"。本段里的**规则性钩子**（`OnCardEnteredArea` → 领袖/独有唯一性）可能向玩家提问，
        // 而进场/移动触发（`EnterTrigger` / `OnMove`）也在这里收集 —— 两者都会经网关下发窗口，
        // 旧实现按调用顺序先开触发排序窗、后开领袖窗（用户看到两个窗叠在一起，或排序窗把领袖窗挡掉）。
        // 规则上"规则性裁决（领袖/独有）先落地，然后才轮到触发入堆叠排序"，
        // 故用一个**触发收集批次**把本段包住：段内收集的触发只入缓冲，
        // 批次结束（＝规则钩子问完、同步段跑完）才开排序窗。异步的领袖问答自己再持一层批次（见 `LeaderRule`）。
        TurnManagerRef?.BeginTriggerBatch();
        try
        {
        if (fromZone != CardZone.AreaZone)
        {
            // 【JZ 批C1·2026-11-10】**迟缓**（"该角色横置进场"）＝进场那一刻的规则性状态。
            // 位置必须在这里：`FireMoved` **之后**（那一步才重算光环，JZ017②那种"本地区【死】角色获得迟缓"
            // 要在本卡进场这一帧就授上）、`EnterTrigger` **之前**（进场触发看到的就得是"已横置"）。
            // 争夺区→争夺区的机动不进本分支 ⇒ 不会重新横置。
            SlowKeywordRule.ApplyOnEntry(card);

            // 规范化进场触发封装点（D39）：手牌/封印区/墓地/资产区 → 争夺区 均经 TriggerEmitPoints 统一触发 EnterTrigger。
            // 注释(后续)：JC012 等涉及"卡进入场地区"的时机可直接复用此路径。
            _triggerEmitPoints?.EnterTrigger(card, playerId, areaDetailId, card.AttachedTo);
            // D19 统一注册：通过 MOVE 命令（非结算路径）进入争夺区的卡，同样需要注册持续/静止效果
            // （如 JC001 通灵猫头鹰的"不能被装备结附"与"白眼=先手调查"）。与 TurnManager.ResolveEntry
            // 的 PlayToArea 分支保持一致，避免"MOVE 进场不生效"的漏注册。
            // 【触发语义·配套】只在卡**此刻仍在争夺区**时注册：FireMoved 期间的持续效果重算可能让卡
            // "进场即死"（已进墓地），此时注册会把死卡的持续/静止效果又挂回注册表（幽灵状态）。
            // 注意：进场触发（上一行）**不设此保护**——进场即死的卡也必须照常触发。
            if (card.CurrentZone == CardZone.AreaZone) EE?.RegisterPersistent(card);

            // 【P4·规则钩子】进场后的规则性检查（此时持续效果/关键字已授予、进场触发已收集）。
            // 当前消费方：领袖唯一性（`LeaderRule`）；卡已不在争夺区时不再检查。
            if (card.CurrentZone == CardZone.AreaZone) OnCardEnteredArea?.Invoke(card);

            // 【2026-11-22 用户口径】原先这里有一条「因混乱进入仅有自身单独存在的地区 ⇒ 消灭自身」——
            // **属于错误解读，已删除**，不要加回来。混乱只改落点，不附带任何消灭/自毁。
        }
        else
        {
            // 【领袖·2026-11-11 用户实测】争夺区→争夺区**夺控换边**后必须补一次规则钩子。
            //
            // 原实现在这里什么也不做，依据是"该卡在场期间未新增领袖"——这句话只在**控制者不变**时成立。
            // "命令"类效果把对手的领袖放进本方地区时走的是 `MoveToArea(card, 地区, 本方id)`，
            // 此次落点**控制者改为本方** ⇒ 本方场上凭空多出第二个领袖，
            // 而进场钩子被 `fromZone != AreaZone` 整段跳过 ⇒ 唯一性裁决从不触发，
            // 玩家手上两个领袖却没有任何牺牲窗口（用户报障："玩家1不能选择B牺牲"）。
            //
            // 口径仍然按规则书 16.3.10「同一**控制者**场上至多 1 个领袖」：只判控制者是否真的变了，
            // 不做"同地区只能有一个领袖"那种额外发明（双方领袖本来就可以共处一个地区）。
            if (card.CurrentZone == CardZone.AreaZone && card.ControllerId != fromController)
            {
                OnCardEnteredArea?.Invoke(card);   // 同一钩子（致命扫描 / 领袖 / 独有），均按控制者口径收敛
            }
        }
        // 【P1·触发接线】场上移动触发（OnMove）：每次位置变更都发（含争夺区→争夺区机动/夺控）。
        // 与上行 EnterTrigger 的区别：EnterTrigger 仅"非场地区→争夺区"发，故"当此角色进入一个地区时"
        // （机动也算）类效果必须挂 OnMove。同区重放（from==to）不发，避免无意义触发。
        if (fromZone != CardZone.AreaZone || !string.Equals(fromAreaDetail, areaDetailId, System.StringComparison.Ordinal))
            _triggerEmitPoints?.OnMove(card, playerId, areaDetailId, fromAreaDetail, fromZone);
        OfferCoreReturnAfterVersionChange(card, faceUpFieldVersion);
        }
        finally
        {
            TurnManagerRef?.EndTriggerBatch();
        }
    }

    /// <summary>
    /// 【2026-09·用户口径】**形态转换引起的区迁移**：附属（结附于地区）↔ 角色（争夺区）。
    /// 用途＝JC027 花园地精像「**快速行动2：花园地精像成为一个地精角色**…（它仍然是附属）」：
    ///  · 形态使其成为"角色"⇒ **迁入争夺区**：此后天然参与地区角色统计、**"对地区所有角色"的伤害**、
    ///    以及与"目标角色"相关的**全部**候选枚举（无需在取目标侧写任何补丁）；
    ///  · 回合结束形态撤销 ⇒ **迁回附属区**（`AttachedTo == null`＝结附于地区的附属，身份不变）。
    ///
    /// 与 `MoveToArea` / `MoveToAttachedZone` 的区别（**务必不要用那两个替代本方法**）：
    ///  · 卡仍在同一地区，只结束旧身份 ⇒ 收集离场，**不发** `EnterTrigger` / `OnMove`，
    ///    避免"当一个角色进入本地区时"类效果被形态转换误触发（也不触发领袖进场检查）；
    ///  · 仍然**刷新版本号**（用户 2026-09 口径）并广播 `Moved` ⇒ 以它为目标的效果按 D16 重新校验；
    ///  · 形态改变了**有效类别** ⇒ 迁移后按常规重新注册持续/静止效果（`RegisterPersistent` 内部去重）。
    /// </summary>
    public void MoveFormZone(CardInstance card, CardZone target, int playerId = 0)
    {
        if (card == null) return;
        if (target != CardZone.AreaZone && target != CardZone.AttachedZone) return;
        if (card.CurrentZone == target) return;

        using var departure = BeginFieldDeparture(card, target.ToString());
        int player = playerId > 0 ? playerId : card.ControllerId;
        string area = card.ZoneDetailId ?? "";      // 所属地区不变（结附地区 / 角色所在地区同一处）
        // 说明：`RemoveFromAllZones` 会按目标区处理"离开争夺区/离开附属区"的连带逻辑——
        // 本卡没有自己的附属（形态角色是附属本身），故这些分支对它都是空操作。
        int? faceUpFieldVersion = RemoveFromAllZones(card, target);
        card.ControllerId = player;
        card.CurrentZone = target;
        card.ZoneDetailId = area;
        // 迁入争夺区的"形态角色"**保持附属身份**（卡文『它仍然是附属』）：结附区/结附关系字段不动，
        // 只补一次 `IsAttached`（若调用方漏设），保证"本质是附属"的判定一致（见 `EffectEngine.SyncFormZone`）。
        if (target == CardZone.AreaZone && card.PlayerTemplate != null
            && (card.PlayerTemplate.CategoryFlag & CardCategory.Attachment) != 0)
            card.IsAttached = true;
        if (target == CardZone.AreaZone) _area.Add(card);
        else _attached.Add(card);

        GD.Print($"[ZoneManager] 🧬 形态迁移：{card.PlayerTemplate?.CardName}(UID={card.UID}) → {target}" +
                 $"（地区 {area}，玩家{player}，刷新版本号；不触发进场/移动触发）");
        FireMoved(card, target, player, area, bumpVersion: true);   // UI 归位 + 派生重算 + 版本号 + Moved 广播
        EE?.RegisterPersistent(card);                              // 有效类别已变 ⇒ 重新注册持续/静止效果
        OfferCoreReturnAfterVersionChange(card, faceUpFieldVersion);
    }

    /// <summary>结附于角色的角色潜伏时，解除结附并在同地区翻面。过程不产生进场或跨区事件。</summary>
    public bool LatentAttachedCharacter(CardInstance card)
    {
        if (card?.AttachedTo == null || !CardManager.IsAttachedCharacterQualified(card)
            || card.IsCovert || string.IsNullOrEmpty(card.ZoneDetailId)) return false;
        string area = card.ZoneDetailId;
        RemoveFromAllZones(card, CardZone.AreaZone);
        card.CurrentZone = CardZone.AreaZone;
        card.ZoneDetailId = area;
        _area.Add(card);
        card.SetCovert(true);
        FireMoved(card, CardZone.AreaZone, card.ControllerId, area, bumpVersion: false);
        return true;
    }

    internal int CovertDisplayRank(CardInstance card)
        => card?.IsCovert == true && card.UID != null && _covertRanks.TryGetValue(card.UID, out var pos)
           && pos.Area == card.ZoneDetailId && pos.Seat == card.ControllerId && pos.Version == card.VersionId
            ? pos.Rank : int.MaxValue;

    // 只在组内已参与洗混的槽位之间置换，其他地区、其他操控者和明牌原位不动。
    internal void ApplyCovertDisplayOrder<T>(List<T> row, Func<T, CardInstance> instance)
    {
        if (_covertRanks.Count == 0) return;
        var slots = new List<(int Index, CardInstance Card, int Rank)>();
        for (int i = 0; i < row.Count; i++)
        {
            var card = instance(row[i]);
            int rank = CovertDisplayRank(card);
            if (rank != int.MaxValue) slots.Add((i, card, rank));
        }
        foreach (var group in slots.GroupBy(s => (s.Card.ZoneDetailId, s.Card.ControllerId)))
        {
            var sorted = group.OrderBy(s => s.Rank).Select(s => row[s.Index]).ToList();
            int n = 0;
            foreach (var slot in group) row[slot.Index] = sorted[n++];
        }
    }

    /// <summary>
    /// 【地区卡批次2·2026-11·DQ004 伦敦】**洗混**某地区内某玩家的暗藏者（只改"谁是哪张"的可见次序）。
    ///
    /// 卡文："若有玩家在同一地区操控多个暗藏者，则将这些暗藏者洗混。"
    /// 争夺区和地区附属区中的暗藏者共用一个排列。每个桶保留对应子序列，跨区相对位置由展示顺序记录。
    /// 洗混不改变归属、实际区域、版本和检视许可，其他成员保留原位置。
    ///
    /// 边界：该玩家在该地区的暗藏者 &lt; 2 张 → 无可洗混，返回 0（不消耗随机数，保持可复现性）。
    /// **结果是严格均匀的随机排列**：n 张有 n! 种相对次序，每种概率都是 1/n!，**原序也在其中**
    /// （2026-11-09 用户口径；此前"排除原序"的做法会让分布有偏，已撤销）。
    /// 返回**实际参与重排的张数**。
    /// </summary>
    /// <param name="log">是否打印洗混明细。统计类测试会连续调用数千次，传 false 以免淹没日志。</param>
    public int ShuffleCovertInArea(string areaUid, int controllerId, Script.Game.IRandomSource rng, bool log = true)
    {
        if (string.IsNullOrEmpty(areaUid) || controllerId <= 0 || rng == null) return 0;
        var areaSlots = new List<int>();
        var attachedSlots = new List<int>();
        var picked = new List<CardInstance>();
        void Collect(List<CardInstance> bucket, List<int> slots)
        {
            for (int i = 0; i < bucket.Count; i++)
            {
                var card = bucket[i];
                if (!CardManager.IsCovertOnFieldForPaidReveal(card)
                    || card.ZoneDetailId != areaUid || card.ControllerId != controllerId) continue;
                slots.Add(i);
                picked.Add(card);
            }
        }
        Collect(_area, areaSlots);
        Collect(_attached, attachedSlots);
        if (picked.Count < 2) return 0;

        // 【2026-11-09·用户口径】**洗混必须是严格均匀的随机排列。**
        // n 张暗藏者有 n! 种相对次序，每种出现的概率必须完全相同（1/n!）——原序也在其中：
        // 洗出原序是"随机的一种正常结果"，而不是"没洗"。
        //
        // 2026-11-03 为让玩家"看得出变化"，曾**排除**原序（8 次重试 + 循环左移兜底）。那会让分布
        // 失去均匀性，而且是玩家可利用的信息：
        //   · n=2 时原序概率被压到 0、交换被抬到 100% ⇒ 对手能确定"洗过之后两张必定互换"；
        //   · n≥3 时兜底排列（左移一格）的概率也略高于其余排列。
        // 用户明确要求"每种情况出现的概率相同"，故一律回到纯 Fisher-Yates（`SeededRandomSource.Shuffle`
        // 自末尾向前与 [0,i] 随机位交换，天然等概率）。
        // 🔴 视觉上"看不出洗混"只能在 UI 层用洗混动效表达，**不得靠扭曲概率来假装**。
        ApplyCovertDisplayOrder(picked, card => card);
        rng.Shuffle(picked);
        int role = 0, attachment = 0;
        for (int k = 0; k < picked.Count; k++)
        {
            var card = picked[k];
            if (card.CurrentZone == CardZone.AttachedZone) _attached[attachedSlots[attachment++]] = card;
            else _area[areaSlots[role++]] = card;
            if (areaSlots.Count > 0 && attachedSlots.Count > 0)
                _covertRanks[card.UID] = (areaUid, controllerId, card.VersionId, k);
            else _covertRanks.Remove(card.UID);
        }

        if (log)
        {
            GD.Print($"[ZoneManager] 洗混：地区 {areaUid} 玩家{controllerId} 的 {picked.Count} 个暗藏者已随机重排");
        }
        return picked.Count;
    }

    /// <summary>进入附属子区域：不进 _area 桶，挂在宿主实例(AttachedTo)上，ZoneDetailId 记录所属地区。
    /// 与 MoveToArea 区分：附属卡不再被战力统计/伤害分配误当作普通地区卡（除非显式纳入）。
    /// 双向引用 AttachedTo 由调用方（ExecuteAttach）先建立。</summary>
    public void MoveToAttachedZone(CardInstance card, string areaDetailId, int playerId, bool revealing = false,
        CardInstance pendingHost = null, bool enterTapped = false)
    {
        if (card == null) return;
        // 【控制者收口 2026-10-21】附属进附属区**不得**被改成"玩家0"：
        // `playerId <= 0` 时回落到该卡的有效控制者（控制者 → 拥有者）。否则卡的 ControllerId 变成 0，
        // 后续"你的资产区/计分区"就会落进玩家0 的桶（界面看不见）或被判成别人的。
        if (playerId <= 0) playerId = card.EffectiveControllerId;
        CardZone fromZone = card.CurrentZone;
        string fromZoneAreaDetail = card.ZoneDetailId;
        // 【WM018-3·2026-11-30】「附属不能从墓地进场」——与 `MoveToArea` 同款门禁（同一份判据）。
        if (fromZone.IsGraveyardLike() && EE?.IsGraveyardLocked(card) == true)
        {
            GD.Print($"[ZoneManager] ⛔ 墓地被封锁（WM018-3）：{card.PlayerTemplate?.CardName} 不能从墓地结附进场");
            return;
        }
        using var departure = !revealing ? BeginFieldDeparture(card, CardZone.AttachedZone.ToString()) : null;
        int? faceUpFieldVersion = RemoveFromAllZones(card, CardZone.AttachedZone);
        card.ControllerId = playerId;
        card.CurrentZone = CardZone.AttachedZone;
        card.ZoneDetailId = areaDetailId;       // 记录所属地区（用于 UI 挂地区容器/统计）
        _attached.Add(card);
        // 【BH 批3·BH034】在 `RemoveFromAllZones` 之后、`FireMoved` / `EnterTrigger` 之前建立宿主双向绑定：
        //  · 避开了 `RemoveFromAllZones ↔ DetachAttachmentsToGraveyard` 递归；
        //  · 保证附属进场触发收集（`EnterTrigger` + `CaptureTriggerIdentity` 锁 `AttachHostLock` +
        //    `EndTriggerBatch` 弹模式窗）都能立即看到真实结附宿主 `AttachedTo`。
        if (pendingHost != null)
        {
            card.IsAttached = true;
            card.AttachedTo = pendingHost;
            if (pendingHost.AttachedCards == null) pendingHost.AttachedCards = new System.Collections.Generic.List<CardInstance>();
            if (!pendingHost.AttachedCards.Contains(card)) pendingHost.AttachedCards.Add(card);
        }
        // 【SYS-01·2026-11-25·规则牺牲持锁】与 `MoveToArea` 同款：本段内收集的触发只入缓冲，
        // 等结附落点的规则裁决（道途唯一性／独有身份）问完、牺牲落地之后才开排序窗。
        // 没有这一层，附属的进场触发可能在玩家还没选牺牲前就弹排序窗（两个窗叠在一起）。
        TurnManagerRef?.BeginTriggerBatch();
        IsAttachmentLanding = true;
        try
        {
            if (enterTapped) card.SetTapped(true);
            // 先提交移动身份，再广播进场；同步触发排序也必须锁定移动后的版本。
            FireMoved(card, CardZone.AttachedZone, playerId, areaDetailId);
            // JC068 阿格斯IV 结附于秘社（AttachedZone）后需注册其持续效果（未横置→封锁对手派遣）。
            // 对无持续/静止效果的普通附属是无副作用空操作；防重复由 RegisterPersistent 内部去重。
            if (fromZone != CardZone.AttachedZone)
            {
                if (revealing && card.CurrentZone == CardZone.AttachedZone) SlowKeywordRule.ApplyOnEntry(card);
                // 【触发语义】附属进场触发：即便 FireMoved 期间因持续效果立即被消灭（此刻已在墓地），
                // 进场触发也必须照常收集（Zone 覆盖由 TriggerEmitPoints 带入上下文；附属的进场区=附属区）。
                _triggerEmitPoints?.EnterTrigger(card, playerId, areaDetailId, card.AttachedTo ?? pendingHost, CardZone.AttachedZone);
                // 持续/静止效果注册同样要求"此刻确实还在附属区"（避免给已离场的卡挂幽灵注册）
                if (card.CurrentZone == CardZone.AttachedZone) EE?.RegisterPersistent(card);
            }
            // 【P1·触发接线】附属的"进入地区"同样算 OnMove（其 ZoneDetailId=宿主所在地区）
            if (fromZone != CardZone.AttachedZone || !string.Equals(fromZoneAreaDetail, areaDetailId, System.StringComparison.Ordinal))
                _triggerEmitPoints?.OnMove(card, playerId, areaDetailId, fromZoneAreaDetail);
            // 【SYS-01·2026-11-25】结附落点的规则裁决（道途唯一性／独有身份）**在进场触发之后**，
            // 且每次落点都做（含"重新结附/换宿主"，那一步会改控制者与名额占用）。
            OnAttachmentLanded?.Invoke(card);
            OfferCoreReturnAfterVersionChange(card, faceUpFieldVersion);
        }
        finally
        {
            IsAttachmentLanding = false;
            TurnManagerRef?.EndTriggerBatch();
        }
        if (VerboseMoves) GD.Print($"[ZoneManager] {card.PlayerTemplate?.CardName} 进入附属子区域(地区 {areaDetailId})");
    }

    /// <summary>
    /// 【判据㉙·结附落地单点】把附属卡落地为"已结附"并**登记持续效果**——
    /// **生产结算**（`TurnManager.ResolveEntry` 的 `ResolveKind.Attachment` 分支）与
    /// **调试命令**（`PMCommandManager.attach` / `attacharea`）必须共用本函数，
    /// 否则"授予宿主"（`GrantToHost`）类持续效果会在漏走登记的那条路径上**静默失效**
    /// （用户实测：JC073 用 PM `attach` 结附后，宿主拿不到【屏障】——`MoveToAttachedZone` 的自动登记
    /// 发生在 `AttachedTo` 尚未建立的时刻）。
    /// </summary>
    /// <param name="att">要落地的附属卡。</param>
    /// <param name="host">宿主卡；传 null ＝"结附于地区"（无宿主）。</param>
    /// <param name="zoneDetailUid">附属的 `ZoneDetailId`（所属地区）；null ⇒ 取宿主所在地区。</param>
    public void AttachAndRegister(CardInstance att, CardInstance host, string zoneDetailUid = null, bool revealing = false,
        bool enterTapped = false, int entryControllerId = -1)
    {
        if (att == null || EffectEngine.IsAttachmentBlocked(att, host)) return;
        string detail = zoneDetailUid ?? (host?.ZoneDetailId ?? "");
        // 【顺序关键】先移动进附属子区域、**再**建立双向引用与标记：
        // 若先设 `att.AttachedTo = host` 再移动，`RemoveFromAllZones` → `DetachAttachmentsToGraveyard`
        // 会把「已结附的 att」当成宿主的附属送墓地，而 att 自身 `AttachedCards` 又非空
        // ⇒ `MoveToGraveyard ↔ DetachAttachmentsToGraveyard` **无限递归**（栈溢出）。
        // 【控制者收口 2026-10-21】结附**不得**改写控制者：
        // 原写法 `att.ControllerId == 0 ? 1 : att.ControllerId` 把"控制者缺省"硬编码成**玩家1** ⇒
        // 玩家2 的附属（控制者恰好为 0 的实例，如由牌库/墓地被效果结附的牌）会被**改成玩家1的附属**，
        // 之后"你赢取本地区"类效果落地就会进入**错误一方的资产区**（用户实测 JC120）。
        // 现统一走 `EffectiveControllerId`（控制者 → 拥有者），两者都无效才退回 1。
        int attController = entryControllerId > 0 ? entryControllerId
            : att.EffectiveControllerId > 0 ? att.EffectiveControllerId : 1;
        TurnManagerRef?.BeginTriggerBatch();
        try
        {
            MoveToAttachedZone(att, detail, attController, revealing, pendingHost: host, enterTapped: enterTapped);
            if (att.CurrentZone != CardZone.AttachedZone) return; // 落地期间已离场，不能重新标记为结附。
            att.IsAttached = true;
            att.AttachedTo = host;                   // 结附地区时 host==null（地区附属不指向具体卡）
            if (host != null)
            {
                if (host.AttachedCards == null) host.AttachedCards = new System.Collections.Generic.List<CardInstance>();
                if (!host.AttachedCards.Contains(att)) host.AttachedCards.Add(att);
            }
            // 绑定建立之后**再登记一次**（幂等）：按当前宿主重建"授予宿主"类持续效果。
            // ⚠ 必须**先撤销再登记**（2026-11-26）：`MoveToAttachedZone → FireMoved → ReevaluatePrereqs`
            // 里的首次登记发生在 `AttachedTo` 建立**之前**，`GrantToHost` 那批会因"来源卡无宿主"被跳过，
            // 而同一张卡又已被 `RegisterPersistent` 的**整卡去重**（`HasAnyContinuousFor`）标记成"已登记"
            // ⇒ 下面这次补登记会被直接 return，宿主授予**永久缺失**（实测：CQ023 断钢剑的宿主拿不到
            // 黑刀/黑星/+1防御/领袖，用例 `CqSecondBatchTests.TestCq023_结附人类与宿主授予` 常红）。
            // 撤销只清本卡的登记（含已在首轮生效的屏障等），下一行立即按新宿主重建，同帧内闭合。
            if (att.CurrentZone == CardZone.AttachedZone)
            {
                EE?.UnregisterContinuous(att);
                EE?.RegisterPersistent(att);
            }
            // 【2026-11-04·用户实测】登记之后必须**立即重算一次**：授予宿主的**激活能力**（JC019 镇魔枪）
            // 依赖"结附于角色"这条前提，而 `MoveToAttachedZone → FireMoved → ReevaluatePrereqs` 发生在
            // `AttachedTo` 建立**之前**（前提不成立），且该重算在"场上没有带前提的持续卡"时会早退 ⇒
            // 授权要等下一次任意移动才出现（实测：结附后发动不了，地区里另一个非人类重新进场后才可用）。
            if (att.CurrentZone == CardZone.AttachedZone)
            {
                EE?.ReapplyAfterAttached(att);
                // 【BQ 批4A·BQ030】在宿主双向绑定、持续登记与光环重算全部就绪后广播结附落地事件；
                // 包裹在同一 BeginTriggerBatch 内，使附属自身进场触发与旁观结附触发合并开窗。
                _triggerEmitPoints?.OnAttached(att, host, attController, detail);
            }
        }
        finally
        {
            TurnManagerRef?.EndTriggerBatch();
        }
    }

    /// <summary>进入封印子区域：不进 _area 桶，挂在宿主实例(SealedBy)或地区(SealedBy==null)上。
    /// 封印卡不参与对抗（战力/伤害），仅由 UI 偏移渲染、离场回 OWNER 手牌。
    /// 双向引用 SealedBy 由调用方（ExecuteSeal）先建立；ZoneDetailId 记录封印于哪个地区。</summary>
    public void MoveToSealedZone(CardInstance card, string areaDetailId, int playerId)
        => OfferCoreReturnAfterVersionChange(card, MoveToSealedZoneForAction(card, areaDetailId, playerId));

    internal int? MoveToSealedZoneForAction(CardInstance card, string areaDetailId, int playerId)
    {
        if (card == null) return null;
        var historyFrom = card.CurrentZone;
        // 【CQ-F10·A13】从争夺区或附属区被封印进封印区属于离场（封印区改封新宿主不重复触发离场）。
        using var departure = card.CurrentZone is CardZone.AreaZone or CardZone.AttachedZone
            ? BeginFieldDeparture(card, CardZone.SealedZone.ToString()) : null;
        int? faceUpFieldVersion = RemoveFromAllZones(card, CardZone.SealedZone);
        card.ControllerId = playerId;
        // 【WM066·2026-12-08 用户裁定】"版本号更新时应清除横置、临时状态和指示物"。
        // 封印＝离场进封印区（`WillBumpVersionOnMove` 必为 true），但本入口**漏了**其它入区路径
        // （`MoveToScore` / `MoveToCouncil` / `MoveToDeck` / `MoveToGraveyard` …）都有的那一次
        // `ResetToBaseState` ⇒ 权威实例带着横置/临时授予/指示物进封印区（用户实测：封印后权威仍横置，
        // 客户端两席只是照着投影显示，不是表现层问题）。
        // 只补"接入既有清理"，**不改**清理本身与既有例外（地区内翻面/现身仍保留横置，见 `SetCovert` 链路）。
        // 封印关系与正/背面是 `SealCard` / `SealCardToArea` 在调用本方法**之前**建好的，
        // 复位会把 `IsSeal` / `IsSealedFaceDown` 抹掉 ⇒ 先存后还原（匿名占位与版本锁语义不变）。
        bool wasSeal = card.IsSeal;
        bool wasSealedFaceDown = card.IsSealedFaceDown;
        card.ResetToBaseState();
        card.IsSeal = wasSeal;
        card.IsSealedFaceDown = wasSealedFaceDown;
        card.CurrentZone = CardZone.SealedZone;
        card.ZoneDetailId = areaDetailId;
        _sealed.Add(card);
        TurnManagerRef?.RecordHistoryMovement(card, historyFrom, CardZone.SealedZone, playerId);
        if (VerboseMoves) GD.Print($"[ZoneManager] {card.PlayerTemplate?.CardName} 进入封印子区域(地区 {areaDetailId})");
        FireMoved(card, CardZone.SealedZone, playerId, areaDetailId);
        return faceUpFieldVersion;
    }

    public void MoveToScore(CardInstance card, int playerId, int carriedDestroyMarks = 0)
    {
        if (card == null) return;
        if (VanishTokenIfLeavingPlay(card, CardZone.ScoreZone)) return;   // 【Token 生命周期】离场即消失
        using var departure = BeginFieldDeparture(card, CardZone.ScoreZone.ToString());
        int? faceUpFieldVersion = RemoveFromAllZones(card, CardZone.ScoreZone);
        card.ControllerId = playerId;
        card.ResetToBaseState();
        card.CurrentZone = CardZone.ScoreZone;
        card.ZoneDetailId = null;
        card.ScoreGainPrevented = GetZoneCards(CardZone.CouncilZone, playerId)
            .Exists(c => c.CouncilTemplate?.PreventsScoreGain == true);
        if (carriedDestroyMarks > 0) card.AddCounter(AreaManager.DestroyMarkName, carriedDestroyMarks);
        Ensure(_score, playerId).Add(card);
        FireMoved(card, CardZone.ScoreZone, playerId, null);
        if (card.PlayerTemplate?.EffectDataList?.Any(effect =>
                effect?.Scope == ZoneScope.ScoreZone && effect.Timing == EffectTiming.Continuous) == true)
            EE?.RegisterPersistent(card);
        OfferCoreReturnAfterVersionChange(card, faceUpFieldVersion);
    }

    public void MoveToCouncil(CardInstance card, int playerId, bool asFirst = false)
    {
        if (card == null) return;
        if (VanishTokenIfLeavingPlay(card, CardZone.CouncilZone)) return;   // 【Token 生命周期】离场即消失
        using var departure = BeginFieldDeparture(card, CardZone.CouncilZone.ToString());
        int? faceUpFieldVersion = RemoveFromAllZones(card, CardZone.CouncilZone);
        card.ControllerId = playerId;
        card.ResetToBaseState();
        card.CurrentZone = CardZone.CouncilZone;
        card.ZoneDetailId = null;
        var councils = Ensure(_council, playerId);
        if (asFirst) councils.Insert(0, card);
        else councils.Add(card);
        FireMoved(card, CardZone.CouncilZone, playerId, null);
        OfferCoreReturnAfterVersionChange(card, faceUpFieldVersion);
    }

    public CardInstance GetCoreCharacter(int playerId)
        => _coreCharacters.TryGetValue(playerId, out var core) ? core : null;

    public bool HasCoreArea(int playerId)
        => _coreCharacters.ContainsKey(playerId) || _projectedCoreAreaPlayers.Contains(playerId);

    private bool IsCoreRunawayActive(int playerId)
    {
        var council = CouncilMarks.GetCouncil(this, playerId);
        int threshold = council?.CouncilTemplate?.CoreRunawayThreshold ?? 0;
        return threshold > 0 && CouncilMarks.CountOn(council, CouncilMarks.Runaway) >= threshold;
    }

    internal bool IsCoreRunawayPlayBlocked(CardInstance card, int playerId)
        => card != null && IsCoreRunawayActive(playerId) && GetCoreCharacter(playerId) != card && !card.HasSubCategory("命令");

    internal CardInstance GetCoreCharacterInPlay(int playerId)
    {
        var core = GetCoreCharacter(playerId);
        return CardManager.IsFaceUpAreaCharacter(core) && !core.IsDying ? core : null;
    }

    internal bool IsFriendlyCoreOrTentacle(CardInstance card, int playerId)
        => CardManager.IsFaceUpAreaCharacter(card) && !card.IsDying
            && (ReferenceEquals(GetCoreCharacter(playerId), card)
                || card.ControllerId == playerId && card.PlayerTemplate.UID == "TK010_chushou");

    internal bool IsCoreOrTentacleArea(int playerId, string areaUid)
    {
        if (playerId <= 0 || string.IsNullOrEmpty(areaUid)) return false;
        if (GetCoreCharacterInPlay(playerId)?.ZoneDetailId == areaUid) return true;
        foreach (var card in GetZoneCards(CardZone.AreaZone, playerId))
            if (card.ZoneDetailId == areaUid && IsFriendlyCoreOrTentacle(card, playerId)) return true;
        return false;
    }

    // 只用于效果排序与结算。核心区本身不进入卡牌区、卡牌索引或地区槽位。
    internal CardInstance GetCoreAreaEffectSource(int playerId)
    {
        if (!_coreCharacters.ContainsKey(playerId)) return null;
        if (_coreAreaEffectSources.TryGetValue(playerId, out var source)) return source;

        const string path = "res://Cards/Data/PlayerCards/TK/TK011_xiugesidehexinqu.tres";
        var template = Script.IO.CardTemplateLookup.LoadPlayerByPath(path);
        if (template == null) return null;
        CardEffectFactory.EnsureEffects(template);
        source = new CardInstance(template, $"core_area_{playerId}") { OwnerId = playerId, ControllerId = playerId };
        _coreAreaEffectSources.Add(playerId, source);
        return source;
    }

    internal CardInstance ResolveCoreAreaEffectSource(int playerId, CardInstance expected)
        => _coreAreaEffectSources.TryGetValue(playerId, out var actual) && ReferenceEquals(actual, expected) ? actual : null;

    internal int GetCoreAreaOwner(CardInstance card)
    {
        foreach (var (playerId, core) in _coreCharacters)
            if (ReferenceEquals(core, card)) return playerId;
        return 0;
    }

    public int GetCoreRestMarks(int playerId)
        => _coreRestMarks.TryGetValue(playerId, out int amount) ? amount : 0;

    public Dictionary<int, int> GetCoreRestMarkSnapshot() => new(_coreRestMarks);

    public int RemoveCoreRestMarks(int playerId, int amount)
    {
        int current = GetCoreRestMarks(playerId);
        int removed = Math.Min(current, Math.Max(0, amount));
        if (removed == current) _coreRestMarks.Remove(playerId);
        else if (removed > 0) _coreRestMarks[playerId] = current - removed;
        if (removed > 0) EE?.ReevaluateAuras(playerId);
        return removed;
    }

    public List<int> GetCoreAreaPlayers()
    {
        var players = new List<int>(_coreCharacters.Keys);
        players.Sort();
        return players;
    }

    public bool PlaceOpeningCoreCharacter(CardInstance card, int playerId)
    {
        if (card == null || playerId is not (1 or 2) || card.OwnerId != playerId
            || _coreCharacters.ContainsKey(playerId) || !Script.Data.Cards.CoreDeckRule.IsCoreCharacter(card.PlayerTemplate))
            return false;

        _coreCharacters.Add(playerId, card);
        card.HasRuleGrantedKeyword = keyword => keyword == ConfusionEntryRule.Keyword
            && GetCoreCharacter(playerId) == card && IsCoreRunawayActive(playerId);
        MoveCoreToItsArea(card, playerId);
        return true;
    }

    internal bool ReturnCoreCharacter(CardInstance card, int playerId)
    {
        if (card == null || GetCoreCharacter(playerId) != card || card.CurrentZone == CardZone.CoreZone) return false;
        MoveCoreToItsArea(card, playerId);
        _coreRestMarks[playerId] = GetCoreRestMarks(playerId) + 1;
        return true;
    }

    internal void OfferCoreReturnAfterVersionChange(CardInstance card, int? faceUpFieldVersion)
        => TurnManagerRef?.OfferCoreReturnAfterVersionChange(card, faceUpFieldVersion);

    internal bool ReplaceCoreCharacter(int playerId, CardInstance previous, int previousVersion,
        Script.Data.Cards.PlayerCardData replacement)
    {
        if (previous?.CurrentZone != CardZone.CoreZone || previous.VersionId != previousVersion
            || !ReferenceEquals(GetCoreCharacter(playerId), previous) || _cardManager == null
            || !Script.Data.Cards.CoreDeckRule.IsCoreCharacter(replacement)
            || previous.BaseTemplate.UID == replacement.UID)
            return false;

        var next = _cardManager.CreateCardInstance(replacement, playerId);
        _coreCharacters[playerId] = next;
        next.HasRuleGrantedKeyword = keyword => keyword == ConfusionEntryRule.Keyword
            && GetCoreCharacter(playerId) == next && IsCoreRunawayActive(playerId);
        MoveToExiled(previous);
        _cardManager.ForgetExiledInstance(previous);
        MoveCoreToItsArea(next, playerId);
        return true;
    }

    private void MoveCoreToItsArea(CardInstance card, int playerId)
    {
        using var departure = BeginFieldDeparture(card, CardZone.CoreZone.ToString());
        RemoveFromAllZones(card, CardZone.CoreZone);
        card.OwnerId = playerId;
        card.ControllerId = playerId;
        card.ResetToBaseState();
        card.CurrentZone = CardZone.CoreZone;
        card.ZoneDetailId = null;
        Ensure(_coreZone, playerId).Add(card);
        FireMoved(card, CardZone.CoreZone, playerId, null);
    }

    /// <summary>离开游戏；沿用版本变化引起的附属/封印脱离，不经过死亡或入墓广播。</summary>
    public void MoveToExiled(CardInstance card)
    {
        if (card == null) return;
        using var departure = BeginFieldDeparture(card, CardZone.Exiled.ToString());
        int owner = card.OwnerId;
        int? faceUpFieldVersion = RemoveFromAllZones(card, CardZone.Exiled);
        EE?.UnregisterPersistent(card);
        card.CurrentZone = CardZone.Exiled; card.ZoneDetailId = null;
        card.ResetToBaseState();
        FireMoved(card, CardZone.Exiled, owner, null);
        OfferCoreReturnAfterVersionChange(card, faceUpFieldVersion);
    }

    public void MoveToDeckTop(CardInstance card, int playerId, bool toTop = true)
        => MoveToDeck(card, playerId, toTop);
    public void MoveToDeckBottom(CardInstance card, int playerId, bool toTop = false)
        => MoveToDeck(card, playerId, toTop);

    /// <summary>返回牌库：从其他区域列表移除(根治手牌列表残留) + 转移归属 + 重置临时状态 + 委托 DeckManager 回牌库</summary>
    private void MoveToDeck(CardInstance card, int playerId, bool toTop)
    {
        if (card == null) return;
        var historyFrom = card.CurrentZone;
        var deck = historyFrom == CardZone.Deck && card.OwnerId == playerId
            ? (playerId == 1 ? _deckManager.GetDeckPlayer1() : _deckManager.GetDeckPlayer2())
            : null;
        bool switchesEnds = deck?.Count > 1 && ReferenceEquals(card, toTop ? deck[^1] : deck[0]);
        if (VanishTokenIfLeavingPlay(card, CardZone.Deck)) return;   // 【Token 生命周期】离场即消失
        using var departure = BeginFieldDeparture(card, CardZone.Deck.ToString());
        int? faceUpFieldVersion = RemoveFromAllZones(card, CardZone.Deck);   // 若来自牌库，同步从数据层牌库移除
        card.ControllerId = playerId;
        // 【秘社批次】牌库是**唯一必须让 OwnerId 与所在地一致**的区域（`DeckManager.RemoveFromDeck` 按 OwnerId
        // 定位牌库、抓牌/判负也按玩家自己的牌库算）。若只改 ControllerId，"把**对手拥有**的封印牌置于你的牌库底"会变成
        // "牌进玩家1 的牌库、但 OwnerId 仍是玩家2"——玩家2 少一张库、玩家1 多一张，且此后按 OwnerId 的
        // 任何操作都会错位。故此处显式把拥有者一并对齐到目标牌库的玩家。
        card.OwnerId = playerId;
        card.ResetToBaseState();
        card.CurrentZone = CardZone.Deck;
        card.ZoneDetailId = null;
        if (playerId == 1) _deckManager.ReturnToDeckPlayer1(card, toTop);
        else _deckManager.ReturnToDeckPlayer2(card, toTop);
        if (switchesEnds) TurnManagerRef?.RecordDeckReposition(playerId, toTop);
        if (VerboseMoves) GD.Print($"[ZoneManager] {card.PlayerTemplate?.CardName} 返回玩家{playerId}牌库");
        FireMoved(card, CardZone.Deck, playerId, null);
        TurnManagerRef?.RecordHistoryMovement(card, historyFrom, CardZone.Deck, playerId);
        OfferCoreReturnAfterVersionChange(card, faceUpFieldVersion);
    }

    // ============================================================
    // 查询方法
    // ============================================================
    internal int CountCouncilSealsForEffect(int playerId, string filter = null, bool includeInactive = false)
    {
        bool doubleAnchors = HasDoubleCouncilSpiritAnchors(playerId);
        bool hasFilter = !string.IsNullOrEmpty(filter);
        int count = 0;
        foreach (var council in GetZoneCards(CardZone.CouncilZone, playerId))
        {
            if (council?.SealedCards == null) continue;
            foreach (var card in council.SealedCards)
            {
                bool active = card != null && !card.IsDying;
                if ((!active && (!includeInactive || hasFilter)) || (hasFilter && !DeckSearchFilter.Matches(filter, card)))
                    continue;
                count += doubleAnchors && active && card.EffectiveCardName == "精神锚点" ? 2 : 1;
            }
        }
        return count;
    }

    // 区域落位先刷新持续前提，后登记进场持续效果，因此直接读正面在场的声明。
    internal bool HasDoubleCouncilSpiritAnchors(int playerId)
        => _area.Exists(card => card?.EffectiveControllerId == playerId && !card.TextBlanked
            && IsCouncilSpiritAnchorCountSource(card));

    internal static bool IsCouncilSpiritAnchorCountSource(CardInstance card)
        => card?.CurrentZone == CardZone.AreaZone && !card.IsCovert && !card.IsDying
            && card.EffectiveEffects.Exists(effect => effect?.Timing == EffectTiming.Continuous
                && effect.Scope == ZoneScope.AreaZone && effect.StaticEffects != null
                && System.Linq.Enumerable.Any(effect.StaticEffects, rule => rule?.Kind == StaticKind.DoubleCouncilSpiritAnchors));

    public List<CardInstance> GetZoneCards(CardZone zone, int playerId, string detailId = null)
    {
        switch (zone)
        {
            case CardZone.Hand: return Filter(_hand, playerId);
            case CardZone.Deck:
            {
                // 牌库卡存在独立 DeckManager（_deckManager）中，不在本类列表桶。
                // 补此分支使 ToSnapshot() 能导出牌库、客户端投影能还原牌库。
                if (_deckManager == null) return new List<CardInstance>();
                return playerId == 2 ? _deckManager.GetDeckPlayer2() : _deckManager.GetDeckPlayer1();
            }
            case CardZone.Graveyard:
            case CardZone.HeadquartersZone:
                return GetGraveyardCards(playerId).FindAll(card => card.CurrentZone == zone);
            case CardZone.AssetZone: return Filter(_asset, playerId);
            case CardZone.ScoreZone: return Filter(_score, playerId);
            case CardZone.CouncilZone: return Filter(_council, playerId);
            case CardZone.CoreZone: return Filter(_coreZone, playerId);
            case CardZone.AreaZone:
            {
                var result = new List<CardInstance>(_area);
                if (!string.IsNullOrEmpty(detailId)) result.RemoveAll(c => c.ZoneDetailId != detailId);
                if (playerId != 0) result.RemoveAll(c => c.ControllerId != playerId);
                return result;
            }
            case CardZone.AttachedZone:
            {
                var result = new List<CardInstance>(_attached);
                if (!string.IsNullOrEmpty(detailId)) result.RemoveAll(c => c.ZoneDetailId != detailId);
                if (playerId != 0) result.RemoveAll(c => c.ControllerId != playerId);
                return result;
            }
            case CardZone.SealedZone:
            {
                var result = new List<CardInstance>(_sealed);
                if (!string.IsNullOrEmpty(detailId)) result.RemoveAll(c => c.ZoneDetailId != detailId);
                if (playerId != 0) result.RemoveAll(c => c.ControllerId != playerId);
                return result;
            }
            case CardZone.Stack:
            {
                var result = new List<CardInstance>(_stack);
                if (playerId != 0) result.RemoveAll(c => c.ControllerId != playerId);
                return result;
            }
            default: return new List<CardInstance>();
        }
    }

    // 同一份客户端快照只复制一次。调用方复用自己的缓冲区，不能持有区域内部列表。
    internal void CopyFieldForDisplay(List<CardInstance> buffer)
    {
        buffer.Clear();
        buffer.AddRange(_area);
        buffer.AddRange(_attached);
        foreach (var list in _asset.Values) buffer.AddRange(list);
        foreach (var list in _council.Values) buffer.AddRange(list);
        buffer.AddRange(_sealed);
    }

    internal int StackProjectionCount => _stack.Count;
    internal void AppendStackForProjection(List<CardInstance> target) => target.AddRange(_stack);

    public List<CardInstance> GetAreaCardsBySlot(string slotUid)
        => GetZoneCards(CardZone.AreaZone, 0, slotUid);

    /// <summary>按附属身份取候选，含未结附的正面御守。限定宿主或物理附属区的效果仍直接查区。</summary>
    public List<CardInstance> GetFieldAttachments(int playerId)
    {
        var result = GetZoneCards(CardZone.AttachedZone, playerId);
        // 地区角色潜伏后仍存放在附属区，但只具暗藏者身份。秘密计划仍是附属。
        result.RemoveAll(card => card == null || card.IsCovert);
        result.AddRange(_area.Where(c => (playerId == 0 || c.ControllerId == playerId)
            && CardManager.IsStandaloneAreaAttachment(c)));
        return result;
    }

    /// <summary>卡文明写「角色或暗藏者」的地区集合。地区附属潜伏后仍位于附属区，不包括秘密计划。</summary>
    public List<CardInstance> GetAreaCharactersAndCovert(int playerId, string detailId = null)
    {
        var result = GetZoneCards(CardZone.AreaZone, playerId, detailId)
            .Concat(GetZoneCards(CardZone.AttachedZone, playerId, detailId))
            .Where(card => card != null && !card.IsDying
                && (CardManager.IsFaceUpAreaCharacter(card) || CardManager.IsCovertOnFieldForPaidReveal(card)))
            .ToList();
        ApplyCovertDisplayOrder(result, card => card);
        return result;
    }

    /// <summary>按当前角色资格枚举地区内的正面角色，包含保留角色资格的附属。省略地区时取全场。</summary>
    public List<CardInstance> GetFaceUpAreaCharacters(int playerId, string detailId = null)
        => GetZoneCards(CardZone.AreaZone, playerId, detailId)
            .Concat(GetZoneCards(CardZone.AttachedZone, playerId, detailId))
            .Where(card => CardManager.IsFaceUpAreaCharacter(card) && !card.IsDying)
            .ToList();

    /// <summary>地区中的正面牌，不限角色身份。例如「本方僧侣」也包含圣公会教堂。</summary>
    public List<CardInstance> GetFaceUpAreaCards(int playerId)
        => GetZoneCards(CardZone.AreaZone, playerId)
            .Concat(GetZoneCards(CardZone.AttachedZone, playerId))
            .Where(card => card != null && !card.IsDying && !card.IsCovert && !string.IsNullOrEmpty(card.ZoneDetailId)
                && TurnManagerRef?.AreaManagerRef?.GetAreaInstance(card.ZoneDetailId) != null)
            .ToList();

    /// <summary>
    /// 返回某地区的"对抗统计全集"：地区内所有角色/暗藏者 + 附属于本地区内角色的附属
    /// + 附属于本地区的地区附属（AttachedTo==null 且 ZoneDetailId==地区）。不含封印卡（封印不参与对抗）。
    /// 供 AreaStatsCalculator / CombatManager 计算战力与伤害分配，确保封印/附属改造后附属属性仍计入地区。
    /// </summary>
    public List<CardInstance> GetAllCardsInAreaIncludingAttached(string slotUid)
    {
        var result = GetZoneCards(CardZone.AreaZone, 0, slotUid);
        var seen = new HashSet<string>();
        result.RemoveAll(card => !seen.Add(card.UID));
        // 保留既有顺序，先争夺区、直接附属、地区附属，再按层补齐更深的附属。
        int roots = result.Count;
        for (int i = 0; i < roots; i++) AppendAttachedChildren(result[i], result, seen);
        foreach (var att in _attached)
            if (att.AttachedTo == null && att.ZoneDetailId == slotUid && seen.Add(att.UID))
                result.Add(att);
        for (int i = roots; i < result.Count; i++) AppendAttachedChildren(result[i], result, seen);
        return result;
    }

    internal static void SyncAttachedArea(CardInstance host, string area)
    {
        if (host.AttachedCards == null || host.AttachedCards.Count == 0) return;
        var chain = new List<CardInstance> { host };
        var seen = new HashSet<string> { host.UID };
        for (int i = 0; i < chain.Count; i++)
        {
            if (i > 0) chain[i].ZoneDetailId = area;
            AppendAttachedChildren(chain[i], chain, seen);
        }
    }

    private static void AppendAttachedChildren(CardInstance host, List<CardInstance> chain, HashSet<string> seen)
    {
        if (host.AttachedCards == null) return;
        foreach (var child in host.AttachedCards)
            if (child?.CurrentZone == CardZone.AttachedZone && ReferenceEquals(child.AttachedTo, host)
                && seen.Add(child.UID)) chain.Add(child);
    }

    /// <summary>获取当前所有存在的争夺区（地区）UID 列表（去重，按出现顺序）</summary>
    public List<string> GetAllAreaSlotUids()
    {
        var result = new List<string>();
        foreach (var c in _area)
        {
            if (!string.IsNullOrEmpty(c.ZoneDetailId) && !result.Contains(c.ZoneDetailId))
                result.Add(c.ZoneDetailId);
        }
        return result;
    }

    public bool IsCardInZone(CardInstance card, CardZone zone, int playerId = 0)
    {
        if (card == null) return false;
        if (card.CurrentZone != zone) return false;
        if (playerId != 0 && card.ControllerId != playerId) return false;
        return true;
    }

    /// <summary>清空某玩家手牌列表（供 Arena.ClearHand 使用）</summary>
    public void ClearHand(int playerId)
    {
        if (_hand.TryGetValue(playerId, out var list)) list.Clear();
    }

    private List<CardInstance> Filter(Dictionary<int, List<CardInstance>> dict, int playerId)
    {
        var result = new List<CardInstance>();
        if (playerId == 0)
        {
            foreach (var list in dict.Values) result.AddRange(list);
        }
        else if (dict.TryGetValue(playerId, out var list))
        {
            result.AddRange(list);
        }
        return result;
    }

    // ============================================================
    // 文档"思考"问题的支撑能力
    // ============================================================
    /// <summary>把指定 UID 的卡（如来自牌库）送入墓地。返回是否成功。</summary>
    public bool SendCardToGraveyardByUID(string uid)
    {
        var card = _cardManager?.GetInstance(uid);
        if (card == null) { GD.PrintErr($"【ZoneManager】未找到卡牌: {uid}"); return false; }
        MoveToGraveyard(card, card.OwnerId);
        return true;
    }

    /// <summary>把指定 UID 的卡加入指定玩家手牌。</summary>
    public bool SendCardToHandByUID(string uid, int playerId)
    {
        var card = _cardManager?.GetInstance(uid);
        if (card == null) { GD.PrintErr($"【ZoneManager】未找到卡牌: {uid}"); return false; }
        MoveToHand(card, playerId);
        return true;
    }

    /// <summary>争夺区之间移动（如地区1 -> 地区2）。</summary>
    public bool MoveAreaToArea(CardInstance card, string toAreaDetailId, int playerId)
    {
        if (card == null || card.CurrentZone != CardZone.AreaZone) return false;
        MoveToArea(card, toAreaDetailId, playerId);
        return true;
    }

    /// <summary>争夺区 -> 资产区。</summary>
    public bool MoveAreaToAsset(CardInstance card, int playerId)
    {
        if (card == null || card.CurrentZone != CardZone.AreaZone) return false;
        MoveToAsset(card, playerId);
        return true;
    }

    /// <summary>资产区 -> 争夺区。</summary>
    public bool MoveAssetToArea(CardInstance card, string toAreaDetailId, int playerId)
    {
        if (card == null || card.CurrentZone != CardZone.AssetZone) return false;
        MoveToArea(card, toAreaDetailId, playerId);
        return true;
    }

    // ============================================================
    // 调查对抗专用（封装牌库取/放，确保 CurrentZone 只由本类修改）
    // ============================================================
    /// <summary>
    /// 调查对抗：从胜者牌库顶临时取出 count 张（数据层脱离牌库列表），
    /// 状态保持 CardZone.Deck（临时态，不进入任何区域列表），供窗口展示与分配。
    /// </summary>
    public List<CardInstance> TakeTopForInvestigation(int playerId, int count)
    {
        if (playerId == 1) return _deckManager.TakeTopPlayer1(count);
        return _deckManager.TakeTopPlayer2(count);
    }

    /// <summary>
    /// 调查对抗确认：把分配好的卡放回牌库顶/底（数据层），并重新编排胜者牌库的完整有序序列。
    /// 牌库顺序的真相（谁在顶/底、精确顺序）自此唯一由本方法决定，View 不再自行计算。
    /// 完成后触发 OnDeckReordered 供 UI 按序纯重绘（牌库 UI 重建由该事件专属驱动）。
    /// </summary>
    public void ReturnAfterInvestigation(int playerId, List<CardInstance> toTop, List<CardInstance> toBottom)
    {
        // 1) 先取回目前牌库里仍留在中段/底部、未参与本次调查的卡（剩余牌库）
        //    注意：GetDeckPlayerX 返回的是内部列表引用，务必拷贝后再拼装，避免别名污染。
        var remaining = playerId == 1 ? _deckManager.GetDeckPlayer1() : _deckManager.GetDeckPlayer2();

        // 2) 组装最终有序序列。牌库约定：索引 0 = 牌库顶，末尾 = 牌库底。
        //    因此顺序必须是：[放回顶部的 toTop] + [未参与调查的剩余牌] + [放回底部的 toBottom]
        //    （toTop 必须排在 remaining 之前，否则会被压到剩余牌库下方，表现为"放顶部也回到了牌底"）
        var ordered = new List<CardInstance>();
        if (toTop != null) ordered.AddRange(toTop);
        if (remaining != null) ordered.AddRange(remaining);
        if (toBottom != null) ordered.AddRange(toBottom);

        // 3) 用新序列整体覆盖数据层牌库（顶层写入，保证 source of truth 唯一）
        if (playerId == 1)
            _deckManager.SetDeckPlayer1(ordered);
        else
            _deckManager.SetDeckPlayer2(ordered);

        // 4) 通知 UI：牌库顺序已重组，View 仅按 ordered 重建 DeckZone 的 CardUI 顺序。
        // 注意：此处【不】调用 FireMoved(Deck)——牌库 UI 由 OnDeckReordered 专属重建，
        // 若再触发 OnCardMoved 会让 SyncCardUIToZone 把卡 ReturnCardUI 回 DeckZone，与 RebuildFromOrdered 重复，
        // 导致 DeckZone 卡列表出现重复/错位。
        OnDeckReordered?.Invoke(playerId, ordered);
    }

    // ==================== C/S 化 P1-A：状态快照导出 ====================
    // 将本局"区域真相"抽取为纯数据（Script.Net.GameSnapshot），供服务端序列化下发/重连恢复。
    // 注意：本方法仅读取区域桶，不依赖 Godot；生成的 ZoneCardRef 不含任何 Godot 类型。

    /// <summary>导出整局所有区域的卡投影（手牌/牌库/墓地/资产/分数/秘社按 playerId 分桶；争夺区/附属/封印为全局桶）。</summary>
    public List<Script.Net.ZoneCardRef> ToSnapshot() => ProjectZones(false);

    // Private input to SnapshotFilter only. Never return a cached object to a seat.
    // A non-top deck card contributes only its stable identity and placeholder bucket.
    private readonly List<Script.Net.ZoneCardRef>[] _deckProjection = { new(), new() };

    internal List<Script.Net.ZoneCardRef> ProjectZones(bool forPlayers)
    {
        static int Count(Dictionary<int, List<CardInstance>> buckets) =>
            (buckets.TryGetValue(1, out var a) ? a.Count : 0) + (buckets.TryGetValue(2, out var b) ? b.Count : 0);
        var result = new List<Script.Net.ZoneCardRef>(_area.Count + _attached.Count + _sealed.Count + _stack.Count
            + (_deckManager?.GetDeckPlayer1().Count ?? 0) + (_deckManager?.GetDeckPlayer2().Count ?? 0)
            + Count(_hand) + Count(_graveyard) + Count(_asset) + Count(_score) + Count(_council) + Count(_coreZone));
        for (int pid = 1; pid <= 2; pid++)
        {
            Append(_hand, CardZone.Hand, pid);
            if (_deckManager != null)
            {
                var deck = GetZoneCards(CardZone.Deck, pid);
                var cached = _deckProjection[pid - 1];
                // Drawing from the top shifts every remaining back. Align the cache once,
                // then still verify each identity and bucket (shuffle, bottom draw, hidden top).
                int removed = cached.Count + 1 - deck.Count;
                if (forPlayers && removed > 0 && deck.Count > 1 && deck[1] != null &&
                    cached[removed]?.StableId == deck[1].StableId)
                    cached.RemoveRange(0, removed);
                bool topFound = false;
                for (int i = 0; i < deck.Count; i++)
                {
                    var card = deck[i];
                    // Keep the real top for FilterDeckTopPeek, including all dynamic fields.
                    if (!forPlayers || !topFound || card == null)
                    {
                        if (card != null && !card.IsHidden) topFound = true;
                        result.Add(ToCardRef(card, CardZone.Deck, pid));
                        continue;
                    }
                    int index = i - 1;
                    while (cached.Count <= index) cached.Add(null);
                    var back = cached[index];
                    if (back == null || back.StableId != card.StableId || back.ZoneDetailId != card.ZoneDetailId)
                        cached[index] = back = new Script.Net.ZoneCardRef
                        {
                            StableId = card.StableId, Zone = CardZone.Deck, ZoneOwnerId = pid,
                            ZoneDetailId = card.ZoneDetailId, IsHidden = true
                        };
                    result.Add(back);
                }
                int keep = System.Math.Max(0, deck.Count - 1);
                if (forPlayers && cached.Count > keep) cached.RemoveRange(keep, cached.Count - keep);
            }
            if (_graveyard.TryGetValue(pid, out var grave))
                foreach (var card in grave) result.Add(ToCardRef(card, card.CurrentZone, pid));
            Append(_asset, CardZone.AssetZone, pid);
            Append(_score, CardZone.ScoreZone, pid);
            Append(_council, CardZone.CouncilZone, pid);
            Append(_coreZone, CardZone.CoreZone, pid);
        }
        void Append(Dictionary<int, List<CardInstance>> buckets, CardZone zone, int pid)
        {
            if (buckets.TryGetValue(pid, out var cards))
                foreach (var card in cards) result.Add(ToCardRef(card, zone, pid));
        }
        // 全局桶（无 playerId 分桶）
        if (_covertRanks.Count == 0)
        {
            foreach (var c in _area) result.Add(ToCardRef(c, CardZone.AreaZone, -1));
            foreach (var c in _attached) result.Add(ToCardRef(c, CardZone.AttachedZone, -1));
        }
        else
        {
            var field = new List<CardInstance>(_area);
            field.AddRange(_attached);
            ApplyCovertDisplayOrder(field, card => card);
            foreach (var c in field) result.Add(ToCardRef(c, c.CurrentZone, -1));
        }
        foreach (var c in _sealed) result.Add(ToCardRef(c, CardZone.SealedZone, -1));
        foreach (var c in _stack) result.Add(ToCardRef(c, CardZone.Stack, -1));
        return result;
    }

    /// <summary>单卡运行时状态 → ZoneCardRef 投影（纯数据映射，字段对齐 CardInstance 运行时属性）。
    /// 【单一映射入口】`ZoneManager.ToSnapshot` 与 `GameInitializer.FillInvestigationCards` 等所有
    /// "实例→引用"的投影都必须走本方法：历史上待决调查卡的投影是另一份手写映射（只带 5 个字段），
    /// 单进程回环下会反过来把共享实例的运行时状态抹掉。新增字段只改这里一处。</summary>
    public static Script.Net.ZoneCardRef ProjectCard(CardInstance c, CardZone zone, int playerId)
    {
        if (c == null) return null;
        var r = new Script.Net.ZoneCardRef
        {
            Uid = c.UID,
            // 【2026-11-06·A2】不透明稳定身份：唯一"跨隐藏区也能对上"的字段（见 `ZoneCardRef.StableId`）
            StableId = c.StableId,
            TemplateUid = c.Template?.UID,
            // 【转变·2026-11-08】当前面 / 印刷面 / 是否已转变 三件套一起下行：
            // 客户端重建实例时只靠 `TemplateUid` 会丢掉"这张卡本来是哪张"（印刷面），
            // 于是"转回原来的卡"和"UI 倒置"都做不出来。
            BaseTemplateUid = c.BaseTemplate?.UID,
            IsTransformed = c.IsTransformed,
            // 【CQ005·2026-11-30】复制品：来源模板 UID ＋ 保留的能力 ID 两件套一起下行，
            // 否则客户端只看到"还是换生灵马克西姆"（`TemplateUid` 没变），拿不到它现在按哪张卡的模板运作。
            CopySourceTemplateUid = c.CopySourceTemplateUid,
            CopyRetainedEffectId = c.CopyRetainedEffectId,
            ControllerId = c.ControllerId,
            OwnerId = c.OwnerId,
            Zone = zone,
            ZoneOwnerId = playerId,
            IsHidden = c.IsHidden,   // Phase B：隐藏占位（信息隔离）标记随投影保留
            ZoneDetailId = c.ZoneDetailId,
            IsCovert = c.IsCovert,
            // 【闪烁·2026-11-22】累计翻面次数：让客户端看得见"净朝向没变但中间翻过面"（Flicker）
            FaceFlipCount = c.FaceFlipCount,
            IsSealed = c.IsSealed,
            IsAttached = c.IsAttached,
            IsSeal = c.IsSeal,
            IsSealedFaceDown = c.IsSealedFaceDown,   // 【P2】背面朝上封印：随快照下行供客户端做信息隔离
            IsPlanFaceDown = c.IsPlanFaceDown,       // 【秘密计划】背面朝上的计划：对对手只下发卡背
            InspectionViewerId = c.AuthorizedInspectionViewer,
            ChosenSubCategory = c.ChosenSubCategory,
            RememberedPrintedCost = c.RememberedPrintedCost,
            RememberedMagicDomain = c.RememberedMagicDomain,
            HasGuard = c.HasGuard,                   // 【P3】屏障：客户端本地目标合法性判定要读它
            AttachedToUid = c.AttachedTo?.UID,
            SealedByUid = c.SealedBy?.UID,
            IsTapped = c.IsTapped,
            Damage = c.Damage,
            Trauma = c.Trauma,
            CurrentInvestigation = c.CurrentInvestigation,
            CurrentStrength = c.CurrentStrength,
            CurrentPower = c.CurrentPower,
            // 【2026-09·JC051】卡面显示势力：与 AreaStatsCalculator 同一算式（含先手势力的叠加）
            CurrentDefense = c.CurrentDefense,

            // 目标有效性/状态版本号补全（C/S 化·第一批）：之前 ToSnapshot 漏导出的三个运行时字段，
            // 不补则重连后结算判丢失（D16 版本号）与进场时机判定会失真。
            EnteredThisTurn = c.EnteredThisTurn,
            VersionId = c.VersionId,
            AbilityUsedThisTurn = c.AbilityUsedThisTurn,
        };

        // 【2026-10-20】卡上指示物/标志计数随快照下行（客户端卡面角标显示「时间标志×2」等）。
        if (c.MagicDomains.Count > 0) r.MagicDomains.AddRange(c.MagicDomains);
        if (c.Counters != null)
            foreach (var kv in c.Counters) r.Counters[kv.Key] = kv.Value;

        // 【P1·运行时状态投影补全】静止标记 / 当前子类别 / 运行时授予 / 先手值：
        // 客户端不运行 EffectEngine，这些状态只能随快照走，否则客户端上的同一份规则函数必然算出不同结果。
        foreach (var f in c.StaticFlags) r.StaticFlags.Add((int)f);
        // 【XQ 批M】有效类别（含拥有者级改写）：客户端卡面显示的类别必须与规则判定一致。
        var effSubs = r.SubCategories;
        c.CopyEffectiveSubCategoriesTo(effSubs);
        // 【P3·K4】"被改写掉的子类别"（JC036 初拥）：必须随快照下行，否则客户端按"模板固有 ∪ 已下发集合"重建时
        // 会把服务端已失去的类别加回来（两端 `HasSubCategory` 分叉）。
        if (c.SuppressedSubCategories != null)
            foreach (var s in c.SuppressedSubCategories) r.RemovedSubCategories.Add(s);
        // 【XQ015·2026-11-12 用户实测】外部"拥有者级改写"抹掉的类别也必须进 Removed。
        // 上面只填了 `SuppressedSubCategories`（压制层），而 XQ015「人类→吸血鬼」是**外部钩子**返回的
        // `SubCategoryOverride.Removed`（`EffectEngine.GetOwnedSubCategoryOverride`），不进压制层
        // ⇒ 客户端重建时按"模板固有 ∪ 已下发"把「人类」加回来（用户："没有失去人类类别"）。
        // 判据：印刷类别里、有效集合里没有的 ⇒ 一律算 Removed（两类来源合并，客户端只需一份真相）。
        var printedSubs = c.PlayerTemplate?.SubCategories;
        if (printedSubs != null)
            foreach (var s in printedSubs)
                if (!effSubs.Contains(s) && !r.RemovedSubCategories.Contains(s))
                    r.RemovedSubCategories.Add(s);
        // 【P3·K4】实例级形态覆盖（JC027/JC028）：类别位/卡名/印刷效果失活 随快照下行（客户端判定与服务端同解）
        r.CategoryFlagOverride = (int)c.CategoryFlagOverride;
        r.CardNameOverride = c.CardNameOverride;
        r.PrintedEffectsSuppressed = c.IsPrintedEffectsSuppressed;
        if (c.GrantedKeywords != null)
            foreach (var k in c.GrantedKeywords) r.GrantedKeywords.Add(k);
        if (!c.IsCovert && !c.IsPlanFaceDown && !c.IsSealedFaceDown &&
            zone is CardZone.AreaZone or CardZone.AttachedZone or CardZone.AssetZone or CardZone.CouncilZone or CardZone.SealedZone)
        {
            r.BarrierActive = Script.Manager.TargetValidity.IsBarrierBlocking(c,3-c.ControllerId);
            if (zone == CardZone.AreaZone) r.SpiritActive = Script.Manager.DamageRules.IsSpirit(c);
        }
        if (zone is CardZone.AreaZone or CardZone.AttachedZone && c.Counters?.GetValueOrDefault(GameMarkers.Shield) > 0)
            r.ShieldTriggerBlocked = Script.Manager.EffectEngine.Instance?.IsAbilityLocked(c, "触发") == true;
        if (c.HasKeyword(ConfusionEntryRule.Keyword) && !r.GrantedKeywords.Contains(ConfusionEntryRule.Keyword))
            r.GrantedKeywords.Add(ConfusionEntryRule.Keyword);
        if (c.GrantedIcons != null)
            foreach (var i in c.GrantedIcons) r.GrantedIcons.Add(i);
        if (c.GrantedAttributes != null)
            foreach (var kv in c.GrantedAttributes) r.GrantedAttributes[kv.Key] = kv.Value;
        r.CurrentFirstStrikeInvestigation = c.CurrentFirstStrikeInvestigation;
        
        r.CurrentFirstStrikeStrength = c.CurrentFirstStrikeStrength;
        // 【B-JC123-1】暗藏者"规则势力被抑制"（JC123）随快照下行：客户端同解
        r.CovertPowerSuppressed = c.CovertPowerSuppressed;
        // 【2026-11-19·R11/R12】"失去所有［X］"失去层随快照下行（客户端不跑 EffectEngine，
        // 没有这一层它会把已被抹掉的黑白刀又算成"具有"）。空集＝不下发（`WhenWritingNull` 会省掉）。
        if (c.HasIconLoss) r.IconLossAttrs = new System.Collections.Generic.List<string>(c.IconLossAttributes);
        if (c.HasIconRewrite)
        {
            r.FinalIconCounts = new Dictionary<string, int>();
            foreach (string attr in CardInstance.IconLayerAttributes)
                r.FinalIconCounts[attr] = c.CurrentIconCount(attr);
        }
        // 【K23】每回合每能力使用次数（客户端可发动判定要读；与服务端同解）
        if (c.AbilityUsesThisTurn.Count > 0)
        {
            foreach (var kv in c.AbilityUsesThisTurn)
            {
                r.UsedAbilityIds.Add(kv.Key);
                r.UsedAbilityCounts.Add(kv.Value);
            }
        }
        // 【A57】每局游戏每能力使用次数（同款投影；客户端"每局一次"的可用性判定要读）
        if (c.AbilityUsesThisGame.Count > 0)
        {
            foreach (var kv in c.AbilityUsesThisGame)
            {
                r.UsedAbilityIdsGame.Add(kv.Key);
                r.UsedAbilityCountsGame.Add(kv.Value);
            }
        }
        // 【P05·2026-11-13】"下一次…时"的机会态（同款投影；客户端收集/高亮要读同一份真值）
        if (c.OpportunitiesThisTurn.Count > 0)
            foreach (var id in c.OpportunitiesThisTurn) r.OpportunityIds.Add(id);

        return r;
    }

    /// <summary>单卡运行时状态 → ZoneCardRef 投影（实例侧薄封装，语义见 <see cref="ProjectCard"/>）。</summary>
    private Script.Net.ZoneCardRef ToCardRef(CardInstance c, CardZone zone, int playerId)
    {
        var card = ProjectCard(c, zone, playerId);
        if (card != null && zone == CardZone.AreaZone && !card.IsCovert)
            card.HasDamageShield = EE?.HasDamageShield(c) == true;
        return card;
    }

    // ==================== C/S 化·第一批：状态快照导入（重建区域真相） ====================
    // 与 ToSnapshot() 对称：将纯数据 ZoneCardRef 列表还原为本局区域桶。
    // 设计约束（最小侵入、不破坏单机红线）：
    //  - 实例新建/注册已由 CardManager.RebuildFromRef 负责（以 UID 为键，复用牌库/卡组已加载的实例）；
    //  - 本方法只负责"按 Zone/ZoneOwnerId/ZoneDetailId 把实例归位到对应桶"，并刷新各桶；
    //  - 单机路径不会调用此方法（仅服务端权威重建 / 客户端重连恢复时调用），对单机零影响。
    public void ApplySnapshot(System.Collections.Generic.List<Script.Net.ZoneCardRef> refs, List<int> coreAreaPlayers = null,
        List<int> headquartersPlayers = null)
    {
        if (refs == null) return;
        _projectedCoreAreaPlayers.Clear();
        if (coreAreaPlayers != null) _projectedCoreAreaPlayers.UnionWith(coreAreaPlayers);
        _headquartersPlayers.Clear();
        if (headquartersPlayers != null) _headquartersPlayers.UnionWith(headquartersPlayers);

        // 1) 清空所有区域桶（Dictionary.Clear 移除全部 key/value；归位时 Ensure 会按需重建 key）
        _hand.Clear(); _graveyard.Clear(); _asset.Clear();
        _score.Clear(); _council.Clear(); _coreZone.Clear();
        _area.Clear(); _attached.Clear(); _sealed.Clear();
        _covertRanks.Clear();
        _stack.Clear();
        if (_deckManager != null)
        {
            _deckManager.GetDeckPlayer1().Clear();
            _deckManager.GetDeckPlayer2().Clear();
        }

        // 2) 逐条归位
        foreach (var r in refs)
        {
            if (r == null) continue;
            if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("Z item", (r.Uid ?? "null") + " " + (r.TemplateUid ?? "null") + " zone=" + Script.IO.WebSafeText.Int((int)r.Zone));
            var inst = _cardManager?.RebuildFromRef(r);
            if (inst == null) continue; // 实例重建失败（如模板缺失）则跳过，避免空引用
            PlaceIntoBucket(inst, r);
            if (inst.IsCovert && inst.CurrentZone is CardZone.AreaZone or CardZone.AttachedZone)
                _covertRanks[inst.UID] = (inst.ZoneDetailId, inst.ControllerId, inst.VersionId, _covertRanks.Count);
            if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("Z placed", r.Uid ?? "null");
        }

        // 3) 恢复附属/封印的双向宿主关系：快照只存宿主 UID，需等全部实例归位后再统一重建。
        //    否则结附于秘社的附属（如 JC012）客户端 AttachedTo 为 null，UI 挂载不到宿主容器而"看不见"。
        foreach (var r in refs)
        {
            if (r == null || _cardManager == null) continue;
            var inst = _cardManager.GetInstance(r.Uid);
            if (inst == null) continue;
            // 清旧关系，避免重复快照累积
            inst.AttachedTo = null;
            inst.SealedBy = null;
            inst.AttachedCards?.Clear();
            inst.SealedCards?.Clear();
        }
        foreach (var r in refs)
        {
            if (r == null || _cardManager == null) continue;
            var inst = _cardManager.GetInstance(r.Uid);
            if (inst == null) continue;

            if (!string.IsNullOrEmpty(r.AttachedToUid))
            {
                var host = _cardManager.GetInstance(r.AttachedToUid);
                inst.AttachedTo = host;
                if (host != null && !host.AttachedCards.Contains(inst)) host.AttachedCards.Add(inst);
            }
            if (!string.IsNullOrEmpty(r.SealedByUid))
            {
                var host = _cardManager.GetInstance(r.SealedByUid);
                inst.SealedBy = host;
                if (host != null && !host.SealedCards.Contains(inst)) host.SealedCards.Add(inst);
            }
        }
    }

    /// <summary>把已重建实例按快照区域信息放入对应桶（与 MoveToX 的桶分配保持一致，但不触发移动事件/规则）。</summary>
    private void PlaceIntoBucket(CardInstance inst, Script.Net.ZoneCardRef r)
    {
        if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("P enter", r.Uid ?? "null");
        inst.CurrentZone = r.Zone;
        if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("P zone");
        inst.ZoneDetailId = r.ZoneDetailId;
        if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("P detail");
        inst.OwnerId = r.OwnerId;
        inst.ControllerId = r.ControllerId;
        if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("P who");
        int pid = r.ZoneOwnerId >= 1 ? r.ZoneOwnerId : (r.ControllerId >= 1 ? r.ControllerId : 1);
        if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("P pid", Script.IO.WebSafeText.Int(pid));

        // 秘社卡兜底归位（收窄版，2026-09-05）：秘社卡 Template 为 CouncilCardData（PlayerTemplate 为 null），
        // 规则上不会出现在【手牌/牌库】。若快照把秘社卡写到这两个区（历史 BUG：秘社卡混入手牌/牌库导致
        // UI 渲染 "PlayerTemplate 为 null"），此处兜底归位秘社区。
        // 注意：其余区域一律以【快照为准】——客户端重建的第一原则是"快照即真相"，
        // 原实现"只要实例是秘社卡就强制进秘社区"会把快照明确写在墓地/争夺区等合法区域的卡搬错位置，
        // 并导致 ToSnapshot→ApplySnapshot 往返不一致（NetP1Batch1Tests 两个往返用例即因此长期失败）。
        bool isCouncil = inst.CouncilTemplate != null;
        if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("P council?", isCouncil ? "1" : "0");
        if (isCouncil && (r.Zone == CardZone.Hand || r.Zone == CardZone.Deck))
        {
            if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("P council-fallback");
            Ensure(_council, pid).Add(inst);
            if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("P council-fallback-added");
            return;
        }
        if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("P switch", Script.IO.WebSafeText.Int((int)r.Zone));

        switch (r.Zone)
        {
            case CardZone.Hand:
                Ensure(_hand, pid).Add(inst);
                break;
            case CardZone.Graveyard:
            case CardZone.HeadquartersZone: Ensure(_graveyard, pid).Add(inst); break;
            case CardZone.AssetZone: Ensure(_asset, pid).Add(inst); break;
            case CardZone.ScoreZone: Ensure(_score, pid).Add(inst); break;
            case CardZone.CoreZone: Ensure(_coreZone, pid).Add(inst); break;
            case CardZone.CouncilZone:
                if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("P to-council");
                Ensure(_council, pid).Add(inst);
                if (Script.IO.WebTrace.Enabled) Script.IO.WebTrace.Mark("P council-done");
                break;
            case CardZone.Deck:
                if (_deckManager != null)
                {
                    if (pid == 1) _deckManager.GetDeckPlayer1().Add(inst);
                    else _deckManager.GetDeckPlayer2().Add(inst);
                }
                break;
            case CardZone.AreaZone: _area.Add(inst); break;
            case CardZone.AttachedZone: _attached.Add(inst); break;
            case CardZone.SealedZone: _sealed.Add(inst); break;
            case CardZone.Stack: _stack.Add(inst); break;
            default:
                GD.PrintErr($"[ZoneManager] ApplySnapshot: 不支持重建的区域 {r.Zone}（UID={r.Uid}）");
                break;
        }
    }
}

/// <summary>
/// 入墓的动作来源。是否由效果造成由独立的 byEffect 事实表示。
/// </summary>
public enum GraveyardEntryCause
{
    /// <summary>缺省：未指定这次入墓的致因。</summary>
    Unknown = 0,
    /// <summary>玩家弃牌（`TurnManager.DiscardCards`：随机弃、自选弃、规则弃牌）。</summary>
    Discard = 1,
    /// <summary>牌库磨牌（从牌库顶置入墓地；牌库侧本来就不分致因，单列只为日志可读）。</summary>
    Mill = 2,
    /// <summary>
    /// 【S04·2026-12-03】**效果造成**：结算中的效果把牌放进墓地（效果弃牌 / 效果直接送墓 / 选库送墓 / 顶磨）。
    ///
    /// 与 <see cref="Discard"/> 的区别：后者只说明"经过弃牌出口"，不区分是**效果要求**还是**规则要求**
    /// （恢复步骤手牌上限也走同一出口）。支付弃牌代价则用 <see cref="DiscardCost"/>。
    /// 直接送墓的效果入口显式提供此致因，效果弃牌、磨牌则保留各自的路径并另设效果事实。
    /// </summary>
    Effect = 3,
    /// <summary>【S04】**规则动作**：回合结束手牌上限、规则弃牌等由规则自身要求、没有效果主体的入墓。</summary>
    Rule = 4,
    /// <summary>【S04】**普通搬运**：PM 调试命令/后台搬运（不是效果、不是规则动作）。</summary>
    Move = 5,
    /// <summary>从手中打出的法术牌正常结算后，由堆叠区置入墓地。</summary>
    ResolvedHandSorcery = 6,
    /// <summary>为卡牌打出或能力发动而支付的弃牌代价。</summary>
    DiscardCost = 7,
}
