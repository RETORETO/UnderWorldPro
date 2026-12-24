using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Game.Entities;
using Script.Manager;
using Script.Net.Lobby;

namespace Script.Net.Godot
{
    /// <summary>
    /// 【对战自动机 · 路线B】**会真实决策的客户端 Bot**（升级版 `NetBotClient` 的并列实现，不改动压测那条路）。
    ///
    /// 与 `NetBotClient` 的区别：
    ///   · `NetBotClient`：进对局后**只发 Pass**、收到决策请求一律 `Cancelled=true`（纯冒烟/压测）；
    ///   · 本类：读**客户端快照**（`ClientMatchView.LastSnapshot`，含服务端算好的合法性投影 `View`），
    ///     调 <see cref="BotBrain"/> 做出真实意图（出牌 / 建立资产 / 让过）与真实决策回包。
    ///
    /// 为什么走"客户端 + 真实传输"（路线B）而不是服务端注入网关（路线A）：
    ///   复用 `LocalHostServer` / `ClientSession` / `ClientMatchView` / 意图通道 / 决策通道全部既有管线，
    ///   跑出来的对局与真实联机**同一条代码路径**（真实校验、真实快照、真实 C/S 一致性），
    ///   只需补"大脑"这一层，风险最低。批量 fuzz（数千局）再考虑路线A 的纯进程内同步驱动器。
    ///
    /// 纪律：本类只用于**开发/冒烟/自动对战验证**，不参与正式玩法；一切操作都走真实协议。
    /// </summary>
    public class SmartBotClient
    {
        private readonly ClientSession _session;
        private readonly bool _isHost;
        private readonly string _deckPath;
        /// <summary>是否由本类自己跑大厅流程。托管模式（`LocalMatchLauncher` 带 bot 座位）为 false。</summary>
        private readonly bool _autoLobby;
        /// <summary>是否由本类驱动传输层 `Poll()`。托管模式为 false（会话由启动器每帧驱动，重复 Poll 会丢包）。</summary>
        private readonly bool _autoPoll;

        // ---- 大厅流程（与 NetBotClient 同构）----
        private bool _helloed, _listed;
        private double _timer;
        private RoomState _room;
        private string _roomId;
        private string _deckSentRoom, _readySentRoom, _startSentRoom;
        private int _failCount;
        private const int MaxRetryOnFailure = 12;

        // ---- 智能对局 ----
        private ClientMatchView _subscribedView;
        private readonly HashSet<string> _blacklist = new HashSet<string>();
        private readonly Dictionary<string, string> _keyById = new Dictionary<string, string>();
        private GameSnapshot _signatureSnapshot;
        private int _signature;
#if GODOT_WEB
        internal MatchFrameBudget Budget;
        internal int WaitedFrames;
#endif
        private int? _actedSignature;
        private bool _mulliganSent;
        private BotBrain.SpareDeployment _delayedPlay;
        private string _lastPlaySource;
        private string _lastPlayIntentKey;
        private string _lastPlayRetryKey;
        private ZoneCardRef _lastPlayCard;
        private GameSnapshot _playChoiceSnapshot;
        private (int Turn, int Phase, int Area, int Priority)? _windowKey;
        // A delayed snapshot may repeat an older request after a newer one was answered.
        private readonly HashSet<string> _answeredRequests = new(StringComparer.Ordinal);
        private string _declinedTriggerContext;
        /// <summary>本回合已发动能力的次数（防"零费可无限发动"的能力把一回合烧穿）。</summary>
        private int _activationTurn = int.MinValue;
        private int _activationsThisTurn;
        private const int MaxActivationsPerTurn = 8;
        internal static int RadioLimit(string strategy) => BotTactics.ExtendedRadio(strategy) ? 128 :
            strategy == BotTactics.RadioLong ? 2 * MaxActivationsPerTurn : MaxActivationsPerTurn;

        /// <summary>已放弃（连续失败过多）。</summary>
        public bool GaveUp { get; private set; }
        /// <summary>是否打印逐条流程日志。</summary>
        public bool Verbose { get; set; }
        /// <summary>日志前缀。</summary>
        public string Tag { get; set; }
        internal string Archetype { get; set; }
        internal bool Throne { get; init; }
        internal bool PlanCurve { get; set; }
        internal BotPlanOptions PlanOptions { get; init; }
        internal SurvivalTrial Survival { get; init; }
        internal Script.Data.Cards.PlayerCardData[] CurveGoals { get; init; }
        public BotDifficulty Difficulty { get; init; }
        internal Action<GameSnapshot> ObservePlanningView { get; init; }
        internal Func<GameSnapshot, IReadOnlyDictionary<string, int>> ExplorationInventory { get; init; }
        private IReadOnlyDictionary<string, int> Inventory(GameSnapshot snap)
            => Exploration == null ? null : ExplorationInventory?.Invoke(snap);

        private BotHandInspection _inspection = new();
        internal Func<bool> PauseAnswers { get; init; }
        internal Func<BotHandInspection> RestoredInspection { get; init; }

        private BotOpponentInfo PlanningView(GameSnapshot snap)
        {
            ObservePlanningView?.Invoke(snap);
            return BotOpponentInfo.Visible(snap, MySeat, Difficulty,
                Archetype == "yellow-white-spells" ? _inspection.Current(snap, MySeat) : null,
                Archetype == "yellow-white-spells" && (PlanOptions & BotPlanOptions.MajorMemory) != 0
                    ? _inspection.Recent(snap, MySeat) : null);
        }
        internal BotBrain.OfflineRank RankOffline { get; init; }
        internal Action<GameSnapshot, BotBrain.PlannedAction, BotBrain.CandidateTrace[]> ObserveDecision { get; init; }
        internal Action<GameSnapshot, ChoiceRequest, ChoiceResult> ObserveChoice { get; init; }
        internal Func<BotDecisionStatistics> ReadStatistics { get; init; }
        internal BotBrain.IExploration Exploration { get; init; }
        internal string DeckJson { get; init; }
        private int? _submittedShields;
        private IReadOnlyDictionary<string, int> _submittedSpells;
        internal Func<GameSnapshot, int?> ReadRemainingShields { get; init; }
        internal double AssetBias { get; init; }
        internal BotParameters Parameters { get; init; }
        internal BotRelease.Selection Release { get; init; }
        internal int FrozenDecisions { get; private set; }
        internal Action<BotBrain.ScoreTrace> ObserveScore { get; init; }
        internal Action<BotBrain.PlannedAction> ObserveOpportunity { get; init; }
        internal Action<double> ObserveDecisionMs { get; set; }
        internal Action<GameSnapshot, PlayerIntent.Kind> ObserveSubmission { get; set; }
        internal bool CalibrationRules { get; init; }

        public string TagPrefix => string.IsNullOrEmpty(Tag) ? "SMARTBOT" : "SMARTBOT#" + Tag;
        public string RoomId => _roomId;
        public RoomState Room => _room;
        public bool InMatch => (_room != null && _room.Phase == RoomPhase.InMatch)
                               || _session?.MatchView?.LastSnapshot != null;
        public int MySeat => _session?.MySeat ?? 0;
        public string LastStage { get; private set; } = "connecting";

        /// <summary>底层会话（测试收尾时释放用）。</summary>
        public ClientSession Session => _session;
        /// <summary>最近一次收到的对局快照（诊断/测试观测用）。</summary>
        public GameSnapshot LastSnapshot => _session?.MatchView?.LastSnapshot;

        // ---- 观测计数（测试/诊断用）----
        public int ActionsSent { get; private set; }
        public int CardsPlayed { get; private set; }
        public int AssetsEstablished { get; private set; }
        public int PassesSent { get; private set; }
        public int ChoicesAnswered { get; private set; }
        public int IntentRejections { get; private set; }
        /// <summary>发动场上能力的次数（`ActivateAbility`）。</summary>
        public int AbilitiesActivated { get; private set; }

        /// <summary>进程启动以来的毫秒数（日志时间戳用）。只看相对差值，不受系统时钟调整影响。</summary>
        private static readonly long ClockOrigin = System.Environment.TickCount64;

        /// <summary>
        /// 打一条 Bot 日志。**带相对毫秒前缀**：`[SMARTBOT#J +1234ms] ...`。
        ///
        /// 为什么必须带时间：判断"Bot 半天不动"到底是"决策慢"还是"服务端不推进"，
        /// 只能靠两个动作之间的真实时间差（2026-11-06 实测 45 秒只走十步，加时间戳才定位到阻塞点）。
        /// 只在 Verbose 下打，不污染正常运行日志。
        /// </summary>
        private void Log(string msg)
        {
            if (Verbose) GD.Print($"[{TagPrefix} +{System.Environment.TickCount64 - ClockOrigin}ms] {msg}");
        }
        private void LogErr(string msg) => GD.PrintErr($"[{TagPrefix} +{System.Environment.TickCount64 - ClockOrigin}ms] {msg}");

        public SmartBotClient(ClientSession session, bool isHost, string deckPath = null,
            bool autoLobby = true, bool autoPoll = true, bool reviewOnly = false)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _isHost = isHost;
            _deckPath = string.IsNullOrEmpty(deckPath) ? "res://Decks/default_deck.json" : deckPath;
            Archetype = Script.IO.BotDeckCatalog.ProfileIdOf(_deckPath);
            _autoLobby = autoLobby;
            _autoPoll = autoPoll;

            if (reviewOnly) return; // No event subscriptions or network responses for local demonstrations.
            _session.OnLobbyResponse += OnResponse;
            _session.OnRoomState += OnRoomState;
            _session.OnRoomList += OnRoomList;
            _session.OnConnected += OnConnected;
            _session.OnNotice += n => Log($"通知：{n.Text}");
        }

        // ==================== 主循环 ====================

        public void Poll(double delta)
        {
            if (GaveUp) return;

            // 【必须先订阅再收包】对局开始那一帧，服务端会**同时**下发首帧快照与调度/先行决策请求。
            // 若先 `Poll()` 再订阅，这一帧的 `ChoiceRequest` 就没有订阅者（Bot 不答 ⇒ 只能等服务端超时）。
            EnsureSubscribed();

            if (_autoPoll) _session.Poll();
            // During the result screen MatchView still holds the last actionable snapshot.
            if (_session.LinkFailed || _room?.Phase == RoomPhase.Finished) return;

            if (InMatch)
            {
                EnsureSubscribed();
                TryAct();
                return;
            }

            // 托管模式：大厅（SelectDeck/Ready/StartMatch）由调用方代跑，本类只负责"进局之后"的决策。
            if (!_autoLobby) return;

            _timer += delta;
            if (_timer < 0.5) return;
            _timer = 0;

            if (!_helloed) return;
            if (!_listed) { ListRooms(); return; }
            if (_roomId == null) return;
            if (_deckSentRoom != _roomId) { SendDeck(); return; }
            if (_readySentRoom != _roomId && _room != null && _room.Phase != RoomPhase.InMatch) { SetReady(); return; }
            if (_isHost && _startSentRoom != _roomId && _room?.Phase == RoomPhase.Ready) { StartMatch(); return; }
        }

        /// <summary>订阅客户端对局视图事件（幂等）。</summary>
        private void EnsureSubscribed()
        {
            var mv = _session.MatchView;
            if (ReferenceEquals(mv, _subscribedView)) return;
            if (_subscribedView != null)
            {
                _subscribedView.OnClientSnapshot -= OnSnapshot;
                _subscribedView.OnClientChoiceRequest -= OnChoiceRequest;
                _subscribedView.OnClientIntentRejected -= OnIntentRejected;
            }
            _subscribedView = mv;
            _blacklist.Clear();
            _keyById.Clear();
            _windowKey = null;
            _actedSignature = null;
            _answeredRequests.Clear();
            _declinedTriggerContext = null;
            _mulliganSent = false;
            ClearPlayAttempt();
            _plannedActivation = null;
            _plannedUnseal = null;
            _activationTurn = int.MinValue;
            if (mv == null) return;
            mv.OnClientSnapshot += OnSnapshot;
            mv.OnClientChoiceRequest += OnChoiceRequest;
            mv.OnClientIntentRejected += OnIntentRejected;
            // 读档落在 BOT 的窗口时，可能先收到恢复帧，按「继续 BOT」后才第一次订阅。
            if (mv.LastSnapshot is { Timeline: > 0 } restored) OnSnapshot(restored);
            Log($"已接入对局（座位 {MySeat}），开始自动对战");
        }

        // ==================== 对局决策 ====================

        /// <summary>基于最新快照做一次决策并上行（同一"局面签名"只做一次，避免重复发）。</summary>
        private void TryAct()
        {
            var mv = _session.MatchView;
            var snap = mv?.LastSnapshot;
            if (snap == null || snap.View?.ViewerPlayerId > 0 && snap.View.ViewerPlayerId != MySeat) return;

            // 【快照兜底回答】`GameSnapshot.PendingInput` 就是完整的 `ChoiceRequest`。
            // 事件可能因为"订阅晚了一帧"或"断线重连"而漏掉，但快照每帧都在——靠它把待决问题补答掉，
            // 对局才不会卡在"等某个座位回答"上（ArenaOl 的调度窗也是同一思路：快照驱动、可再生）。
            var pending = snap.PendingInput;
            if (pending != null)
            {
                Answer(pending, snap);
                return;
            }

            if (_playChoiceSnapshot != null)
            {
                if (ReferenceEquals(snap, _playChoiceSnapshot) || pending != null || snap.ActionWindowLocked ||
                    snap.View?.PlayTargets?.Exists(play => play?.SourceUid == _lastPlaySource && play.ChoicePending) == true)
                    return;
                var current = snap.Zones?.Find(c => c?.Uid == _lastPlaySource);
                // 出牌或现身的初始回执可先于额外费用结算。来源未变时，同一窗口内换招。
                if (snap.PriorityPlayerId == MySeat && current != null && _lastPlayCard != null &&
                    current.Zone == _lastPlayCard.Zone && current.VersionId == _lastPlayCard.VersionId && current.IsCovert == _lastPlayCard.IsCovert)
                {
                    _blacklist.Add(_lastPlayRetryKey);
                    _actedSignature = null;
                }
                ClearPlayAttempt();
            }

            if ((TurnManager.TurnPhase)snap.CurrentPhase == TurnManager.TurnPhase.Mulligan && _mulliganSent) return;
            if (!BotBrain.CanPlanAction(snap, MySeat)) return;
            if (!ReferenceEquals(snap, _signatureSnapshot))
            {
                _signatureSnapshot = snap;
                _signature = Signature(snap);
            }
            int sig = _signature;
            if (sig == _actedSignature) return;   // 这一帧局面没变，别重复发
#if GODOT_WEB
            // Recheck the current snapshot on retry. Never mark an unplanned action sent.
            if (Budget != null && !Budget.AdmitPlan(Time.GetTicksUsec(), ref WaitedFrames)) return;
#endif
            _actedSignature = sig;
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            bool audit = WebPerfParams.FrameAudit;
            ulong auditStart = audit ? Time.GetTicksUsec() : 0;
            long auditBytes = audit ? GC.GetAllocatedBytesForCurrentThread() : 0;
#endif

            long start = ObserveDecisionMs == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
            var stats = ReadStatistics?.Invoke();
            stats?.BeginDecision(snap, MySeat);
            if (Release != null && ReferenceEquals(Release.Parameters, Parameters)) FrozenDecisions++;
            var action = PlanAction(snap, stats);
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            if (audit)
            {
                long bytes = GC.GetAllocatedBytesForCurrentThread() - auditBytes;
                ulong micros = Time.GetTicksUsec() - auditStart;
                WebDiagnostics.Mark("audit.action", $"{bytes} {micros} {(action.HasValue ? (int)action.Value.Kind : -1)} {(int)Difficulty}");
            }
#endif
            if (action == null) return;
            ObserveDecisionMs?.Invoke(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            stats?.Selected(action.Value);
            ObserveSubmission?.Invoke(snap, action.Value.Kind);
            if (Verbose && action.Value.Kind != PlayerIntent.Kind.Pass) Log(Diagnose(snap));
            SendAction(action.Value);
        }

        internal BotBrain.PlannedAction? PlanAction(GameSnapshot snap, BotDecisionStatistics stats = null)
        {
            if (snap.TurnCount != _activationTurn) { _activationTurn = snap.TurnCount; _activationsThisTurn = 0; }
            // 能力盲发有次数闸门：本回合已发够就一律不发（防"零费无限发动"型能力把一回合烧穿）。
            // 只在本次同步决策内共用；下一份快照可能改变费用、可见性和模板。
            Dictionary<(string, string), EffectData> effects = null;
            Dictionary<string, int?> costs = null;
            EffectData Ability(string uid, string id)
            {
                effects ??= new();
                if (!effects.TryGetValue((uid, id), out var value))
                    effects[(uid, id)] = value = FindAbility(uid, id);
                return value;
            }
            int? PlayCost(string uid)
            {
                if (uid == null) return null;
                costs ??= new();
                if (!costs.TryGetValue(uid, out var value))
                    costs[uid] = value = EffectivePlayCost(uid);
                return value;
            }

            // Only the shifter's discard and flash may consume the additional slots.
            int limit = RadioLimit(Archetype);
            bool WithinBudget(string effect) => _activationsThisTurn < MaxActivationsPerTurn ||
                _activationsThisTurn < limit && effect is BotTactics.RadioReturn or "WM004_2_QuickFlickerSelf";
            Func<string, string, bool> safeFilter = (u,e) => WithinBudget(e) &&
                Ability(u, e) is { } data && HasNoCardCost(data);

            return BotBrain.DecideAction(snap, MySeat, CostOf, _blacklist, CategoryOf, safeFilter, PowerOf,
                PlayTargetOf, new BotBrain.ActionContext
                {
                    Archetype = Archetype,
                    Throne = Throne,
                    PlanCurve = PlanCurve,
                    PlanOptions = PlanOptions,
                    Survival = Survival,
                    DelayedPlay = _delayedPlay,
                    SubmittedDeck = DeckJson,
                    SubmittedShields = _submittedShields,
                    RemainingShields = ReadRemainingShields?.Invoke(snap),
                    CurveGoals = CurveGoals,
                    AssetBias = AssetBias,
                    Parameters = Parameters,
                    ObserveScore = ObserveScore,
                    Difficulty = Difficulty,
                    CalibrationRules = CalibrationRules,
                    Exploration = Exploration,
                    ObserveOpportunity = ObserveOpportunity,
                    RankOffline = RankOffline,
                    CanTapForMana = uid => ActivateEligibility.GetTapTemporaryManaAmount(InstanceOf(uid)) > 0,
                    ObserveCandidate = stats == null ? null : stats.Candidate,
                    Trace = ObserveDecision == null ? null : (decision, candidates) => ObserveDecision(snap, decision, candidates),
                    Opponent = PlanningView(snap),
                    OwnLibrary = Inventory(snap),
                    SubmittedSpells = _submittedSpells,
                    TemplateOf = PlayerTemplateOf,
                    CanDeploy = uid => DeployCovertEligibility.IsEligible(InstanceOf(uid)),
                    IsRevealSource = uid => CardManager.IsCovertOnFieldForPaidReveal(InstanceOf(uid)),
                    CanEstablish = uid => EstablishAssetEligibility.IsEligible(InstanceOf(uid)),
                    AbilitySide = (uid, effect) => BotPlayProfile.TargetSideForActions(Ability(uid, effect)?.Actions),
                    AbilityCost = (uid, effect) => Ability(uid, effect)?.Cost,
                    AbilityOf = Ability,
                    ActivationSlots = limit - _activationsThisTurn,
                    CanPayScoredAbilityCost = (uid, effect) => WithinBudget(effect) &&
                        Ability(uid, effect) != null,
                    PlayCost = PlayCost,
                    QualifiesForReveal = (uid, filter) => InstanceOf(uid) is { PlayerTemplate: { } card } instance &&
                        CostModFilter.Matches(filter, instance, card.CardName, card.Organization),
                    RevealCost = uid => snap.View?.BasicPaidRevealQuotes?.TryGetValue(uid, out int quote) == true ? quote : null,
                });
        }

        private int _timeline;
        private void OnSnapshot(GameSnapshot snap)
        {
            if (snap == null) return;
            if (_timeline != snap.Timeline)
            {
                _timeline = snap.Timeline;
                _windowKey = null;
                _delayedPlay = null;
                _declinedTriggerContext = null;
                _answeredRequests.Clear();
                _inspection = RestoredInspection?.Invoke() ?? new();
                _plannedActivation = _plannedUnseal = null;
                _activationTurn = snap.TurnCount;
                _activationsThisTurn = snap.PublicHistory?.Count(e => e.Seat == MySeat &&
                    e.Turn == snap.TurnCount && e.Kind == PublicHistoryKind.Activate) ?? 0;
                _signatureSnapshot = null;
                _timer = 0;
                ClearPlayAttempt();
            }
            if ((TurnManager.TurnPhase)snap.CurrentPhase != TurnManager.TurnPhase.Mulligan) _mulliganSent = false;
            if (_delayedPlay != null && (snap.TurnCount != _delayedPlay.Turn ||
                (TurnManager.TurnPhase)snap.CurrentPhase == TurnManager.TurnPhase.Mulligan)) _delayedPlay = null;

            // 窗口变化（回合/阶段/优先权）→ 清空本轮黑名单（新窗口重新尝试）。
            // A choice can lock and unlock the same opportunity after an unsuccessful play.
            var win = (snap.TurnCount, snap.CurrentPhase, snap.CombatAreaNo, snap.PriorityPlayerId);
            if (win != _windowKey)
            {
                _windowKey = win;
                _blacklist.Clear();
                _keyById.Clear();
                _actedSignature = null;
                if (Verbose) Log($"新窗口 {win}（手牌 {CountMyHand(snap)}，堆叠 {snap.Stack?.Count ?? 0}）");
            }

        }

        private void OnChoiceRequest(ChoiceRequest req)
        {
            Answer(req, _session.MatchView?.LastSnapshot);
        }

        internal static bool ClaimChoice(ChoiceRequest req, int seat, HashSet<string> answered) =>
            seat is 1 or 2 && req?.PlayerId == seat && !string.IsNullOrEmpty(req.RequestId) && answered.Add(req.RequestId);

        /// <summary>回一个决策（统一入口：事件驱动与快照补答都走这里，避免同一请求答两次）。</summary>
        internal ChoiceResult PlanChoice(ChoiceRequest req, GameSnapshot snap)
        {
            if (Archetype == "yellow-white-spells" && req.RequestKind == ChoiceRequest.Kind.InspectCards)
                _inspection.Observe(snap, MySeat, req);
            if (_lastPlaySource != null && req.SourceUid == _lastPlaySource && snap != null)
                _playChoiceSnapshot = snap;
            PlayerCardData ChoiceTemplate(string uid)
            {
                var card = req.OptionCardRefs?.Find(option => option?.Uid == uid);
                // Searches and predictions carry private card references addressed to this seat.
                if (card == null) return PlayerTemplateOf(uid);
                return card.IsHidden ? null : Script.IO.CardTemplateLookup.ResolveByUid(card.TemplateUid) as PlayerCardData;
            }
            var archetype = new BotArchetypePolicy(snap, MySeat, Archetype);
            var opponent = PlanningView(snap);
            int? ChoiceCost(string uid) => uid == req.SourceUid && req.RequestKind == ChoiceRequest.Kind.SelectTarget &&
                PlayerTemplateOf(uid)?.UID?.StartsWith("XQ050_", StringComparison.Ordinal) == true
                    ? EffectivePlayCost(uid) : CostOf(uid);
            var result = req is { RequestKind: ChoiceRequest.Kind.NumberInput, CoreRestTotal: > 0 } &&
                req.SourceUid == _lastPlaySource && _plannedCoreRenown is int renown &&
                renown >= req.NumberMin && renown <= req.NumberMax
                ? new ChoiceResult { RequestId = req.RequestId, SelectedAmounts = { renown } }
                : PlannedActivationAnswer(req, _plannedUnseal) ??
                PlannedActivationAnswer(req, _plannedActivation) ??
                PlannedSacrificeAnswer(req, _lastPlaySource, _plannedSacrifice) ??
                BotBrain.DecideChoice(req, snap, MySeat, ChoiceCost, ChoiceTemplate, FindAbility,
                    archetype.AcquisitionBonus, Difficulty, Archetype, opponent, Inventory(snap),
                    (PlanOptions & BotPlanOptions.DuelBudget) != 0, (PlanOptions & BotPlanOptions.DuelStakes) != 0,
                    PlanOptions, _submittedSpells);
            if (Exploration != null) result = Exploration.SelectChoice(snap, MySeat, req, result);
            if (req.RequestKind == ChoiceRequest.Kind.SelectTriggerOrder)
            {
                if (!req.ForceChoice && _declinedTriggerContext != null && req.OrderContextId == _declinedTriggerContext)
                {
                    // The server offers the previously omitted optional triggers again after enqueuing our picks.
                    result = new ChoiceResult { RequestId = req.RequestId, Cancelled = true };
                    _declinedTriggerContext = null;
                }
                else
                {
                    _declinedTriggerContext = result.SelectedIndices.Count > 0 && result.SelectedIndices.Count < req.OptionUids.Count
                        ? req.OrderContextId : null;
                }
            }
            return result;
        }

        private void Answer(ChoiceRequest req, GameSnapshot snap)
        {
            if (PauseAnswers?.Invoke() == true || _room?.Phase == RoomPhase.Finished || snap?.View?.ViewerPlayerId > 0 && snap.View.ViewerPlayerId != MySeat ||
                !ClaimChoice(req, MySeat, _answeredRequests)) return;
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            bool audit = WebPerfParams.FrameAudit;
            ulong auditStart = audit ? Time.GetTicksUsec() : 0;
            long auditBytes = audit ? GC.GetAllocatedBytesForCurrentThread() : 0;
#endif
            long start = ObserveDecisionMs == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
            var result = PlanChoice(req, snap);
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            if (audit)
            {
                long bytes = GC.GetAllocatedBytesForCurrentThread() - auditBytes;
                ulong micros = Time.GetTicksUsec() - auditStart;
                WebDiagnostics.Mark("audit.choice", $"{bytes} {micros} {((int)req.RequestKind)} {(int)Difficulty}");
            }
#endif
            ObserveDecisionMs?.Invoke(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            ObserveChoice?.Invoke(snap, req, result);
            ReadStatistics?.Invoke()?.Choice(MySeat, req, result);
            _session.SendChoiceResult(result);
            ChoicesAnswered++;
            Log($"决策 {req.RequestKind} → {DescribeChoice(result)}");
        }

        private void OnIntentRejected(IntentResult res)
        {
            IntentRejections++;
            string rejectedKey = "-";
            if (res?.IntentId != null && _keyById.TryGetValue(res.IntentId, out var key))
            {
                rejectedKey = key;
                _blacklist.Add(key);
                _keyById.Remove(res.IntentId);
                if (key == _lastPlayIntentKey) ClearPlayAttempt();
                if (key == _plannedUnseal?.Key) _plannedUnseal = null;
                if (key == "mulligan") _mulliganSent = false;
            }
            // 允许在同一局面上重试（用更新后的黑名单挑下一条）。
            _actedSignature = null;
            if (_delayedPlay is { } plan && rejectedKey == $"deploy:{plan.Uid}@{plan.Area}") _delayedPlay = null;
            LogErr($"意图被拒（{res?.Error}），拉黑 {rejectedKey}，改试下一条");
        }

        private void SendAction(BotBrain.PlannedAction a)
        {
            _plannedActivation = a.Kind == PlayerIntent.Kind.ActivateAbility && a.ActivationMaterials != null ? a : null;
            if (a.ActivationPayload != null) _plannedUnseal = a;
            else if (_plannedUnseal is { } unseal && LastSnapshot?.Stack?.Any(entry => entry != null &&
                entry.SourceUid == unseal.Args[0] && entry.EffectId == unseal.Args[1]) != true) _plannedUnseal = null;
            string id = _session.SendMatchIntent(a.Kind, a.Args);
            if (string.IsNullOrEmpty(id)) return;
            _keyById[id] = a.Key;
            if (a.Kind == PlayerIntent.Kind.DeployCovert) _delayedPlay = a.DelayedPlay;
            if (a.Kind is PlayerIntent.Kind.PlayCard or PlayerIntent.Kind.RevealCovert)
            {
                _lastPlaySource = a.Args[0];
                _plannedSacrifice = a.SacrificeUids;
                _plannedCoreRenown = a.CoreRenown;
                _lastPlayIntentKey = a.Key;
                _lastPlayRetryKey = a.Kind == PlayerIntent.Kind.PlayCard ? "play:" + _lastPlaySource : a.Key;
                _playChoiceSnapshot = LastSnapshot;
                _lastPlayCard = _playChoiceSnapshot?.Zones?.Find(c => c?.Uid == _lastPlaySource);
            }

            ActionsSent++;
            switch (a.Kind)
            {
                case PlayerIntent.Kind.PlayCard: CardsPlayed++; break;
                case PlayerIntent.Kind.EstablishAsset: AssetsEstablished++; break;
                case PlayerIntent.Kind.ActivateAbility: AbilitiesActivated++; _activationsThisTurn++; break;
                case PlayerIntent.Kind.Pass: PassesSent++; break;
                case PlayerIntent.Kind.MulliganReport: _mulliganSent = true; break;
            }
            LastStage = $"{a.Kind}";
            Log($"上行 {a.Kind}（{a.Key}）");
        }

        private void ClearPlayAttempt()
        {
            _playChoiceSnapshot = null;
            _lastPlaySource = null;
            _lastPlayIntentKey = null;
            _lastPlayRetryKey = null;
            _lastPlayCard = null;
            _plannedSacrifice = null;
            _plannedCoreRenown = null;
        }

        private string[] _plannedSacrifice;
        private BotBrain.PlannedAction? _plannedActivation;
        private BotBrain.PlannedAction? _plannedUnseal;
        private int? _plannedCoreRenown;

        internal static ChoiceResult PlannedActivationAnswer(ChoiceRequest request, BotBrain.PlannedAction? plan)
        {
            if (plan is not { } action || action.Args.Length < 2 || request.SourceUid != action.Args[0] ||
                request.SourceEffectId != action.Args[1]) return null;
            if (request.ActivationCost == ActivationCostSlot.None)
            {
                string uid = request.RequestKind switch
                {
                    ChoiceRequest.Kind.SelectTarget => action.ActivationArea,
                    ChoiceRequest.Kind.SelectZoneCard => action.ActivationPayload,
                    _ => null,
                };
                return uid != null && request.OptionUids?.Contains(uid) == true
                    ? new ChoiceResult { RequestId = request.RequestId, SelectedUid = uid } : null;
            }
            var answer = new ChoiceResult { RequestId = request.RequestId };
            if (request.ActivationCost == ActivationCostSlot.VariableMana)
            {
                if (action.VariableMana is not int mana || mana < request.NumberMin || mana > request.NumberMax)
                    return null;
                answer.SelectedAmounts.Add(mana);
                return answer;
            }
            if (action.ActivationMaterials == null || !action.ActivationMaterials.TryGetValue(request.ActivationCost, out var materials) ||
                materials.Any(card => request.OptionUids?.Contains(card.Uid) != true)) return null;
            if (request.OptionMaxAmounts?.Count > 0)
            {
                if (materials.Sum(card => card.Count) != request.NumberMax || materials.Any(card =>
                    card.Count > request.OptionMaxAmounts[request.OptionUids.IndexOf(card.Uid)])) return null;
                answer.SelectedAmounts.AddRange(materials.Select(card => card.Count));
            }
            answer.SelectedUids.AddRange(materials.Select(card => card.Uid));
            if (materials.Length == 1) answer.SelectedUid = materials[0].Uid;
            return answer;
        }

        internal static ChoiceResult PlannedSacrificeAnswer(ChoiceRequest request, string source, string[] victims)
        {
            if (victims == null || request.SourceUid != source || request.RequestKind != ChoiceRequest.Kind.SelectHandCards ||
                request.HandCardsPurpose != ChoiceRequest.HandCardsPurposes.PlaySacrifice) return null;
            bool valid = victims.Length >= request.NumberMin && victims.Length <= request.NumberMax &&
                victims.Distinct(StringComparer.Ordinal).Count() == victims.Length &&
                victims.All(uid => request.OptionUids?.Contains(uid) == true);
            return new ChoiceResult { RequestId = request.RequestId, Cancelled = !valid,
                SelectedUids = valid ? victims.ToList() : new List<string>() };
        }

        /// <summary>
        /// 决策依据快照（仅 Verbose）：**为什么要打牌/建立资产/让过**必须能从日志读出来，
        /// 否则"Bot 只会建立资产"这类现象只能靠猜。打印：优先权/阶段/费用/手牌逐张（费用 + 投影目标数）。
        /// </summary>
        private string Diagnose(GameSnapshot snap)
        {
            var sb = new System.Text.StringBuilder();
            int seat = MySeat;
            int mana = 0;
            int est = -1;
            if (snap?.Players != null)
                foreach (var p in snap.Players)
                    if (p != null && p.PlayerId == seat) { mana = p.AvailableMana; est = p.EstablishAssetCount; }

            sb.Append($"依据 [座位{seat} 优先={snap.PriorityPlayerId} 阶段={snap.CurrentPhase} 费用={mana} 资产次数={Script.IO.WebSafeText.Int(est)} 黑名单={_blacklist.Count}] 手牌：");
            int affordable = 0, withTargets = 0;
            var map = new Dictionary<string, int>();
            if (snap.View?.PlayTargets != null)
                foreach (var pt in snap.View.PlayTargets)
                    if (pt?.SourceUid != null) map[pt.SourceUid] = pt.TargetUids?.Count ?? 0;

            if (snap.Zones != null)
                foreach (var z in snap.Zones)
                {
                    if (z == null || z.Zone != Script.Enums.CardZone.Hand || z.ZoneOwnerId != seat || z.IsHidden) continue;
                    int? c = CostOf(z.Uid);
                    bool ok = c == null || c < 0 || mana >= c.Value;
                    if (ok) affordable++;
                    map.TryGetValue(z.Uid, out int tn);
                    if (tn > 0) withTargets++;
                    var inst = _session.MatchView?.ClientCardManager?.GetInstance(z.Uid);
                    string nm = inst?.PlayerTemplate?.CardName ?? "?";
                    sb.Append($"{nm}({(c.HasValue ? Script.IO.WebSafeText.Int(c.Value) : "?")}费/目标{tn}) ");
                }
            sb.Append($" ⇒ 可支付 {affordable} 张，投影有卡目标 {withTargets} 张；投影条目 {map.Count} 条");
            sb.Append($"，地区 {snap.AreaCards?.Count ?? 0} 个");

            int abTotal = snap.View?.ActivationAbilities?.Count ?? 0, abReady = 0, abSafe = 0;
            if (snap.View?.ActivationAbilities != null)
                foreach (var ab in snap.View.ActivationAbilities)
                {
                    if (ab == null || !ab.Activatable) continue;
                    abReady++;
                    if (AbilityIsSafe(ab.SourceUid, ab.EffectId)) abSafe++;
                }
            sb.Append($"，能力 可发 {abReady}/{abTotal}（可盲发 {abSafe}，本回合已发 {_activationsThisTurn}）");
            return sb.ToString();
        }

        /// <summary>手牌 UID → 印刷费用（未知返回 -1，Bot 视为"付得起"）。</summary>
        private int? CostOf(string uid) => PlayerTemplateOf(uid)?.Cost;

        private CardInstance InstanceOf(string uid) => _session.MatchView?.ClientCardManager?.GetInstance(uid);

        private PlayerCardData PlayerTemplateOf(string uid) => InstanceOf(uid)?.PlayerTemplate;

        private int? EffectivePlayCost(string uid)
        {
            var instance = InstanceOf(uid);
            var template = instance?.PlayerTemplate;
            if (template == null || template.Cost < 0) return template?.Cost;
            int discount = 0;
            foreach (var mod in LastSnapshot?.CostMods ?? new List<CostModSnap>())
            {
                if (mod == null || mod.PlayerId != MySeat || !string.IsNullOrEmpty(mod.AttachmentHostFilter)) continue;
                if (!string.IsNullOrEmpty(mod.AffectedCardUid) && mod.AffectedCardUid != uid) continue;
                if (CostModFilter.Matches(mod.FilterText, instance, template.CardName, template.Organization))
                    discount += mod.Amount;
            }
            return Math.Max(0, template.Cost - discount);
        }

        /// <summary>手牌 UID → `CardCategory` 位掩码（决定打出时该填"地区"还是"卡目标"）。未知返回 0。</summary>
        private int CategoryOf(string uid)
        {
            var inst = _session.MatchView?.ClientCardManager?.GetInstance(uid);
            return inst?.PlayerTemplate != null ? (int)inst.PlayerTemplate.CategoryFlag : 0;
        }

        /// <summary>
        /// 手牌 UID → 该卡"打出时目标"的形态（见 `BotBrain.PlayTargetInfo`）。
        ///
        /// 这里只做"取模板"这一步（需要会话里的 `ClientCardManager`），判定全部交给
        /// <see cref="BotPlayProfile.Describe"/>：那是纯函数，可以用真 `.tres` 直接断言。
        /// </summary>
        private BotBrain.PlayTargetInfo? PlayTargetOf(string uid)
        {
            var inst = _session.MatchView?.ClientCardManager?.GetInstance(uid);
            return BotPlayProfile.Describe(inst?.PlayerTemplate);   // 拿不到模板 ⇒ null ⇒ 不筛（交服务端裁决）
        }

        /// <summary>
        /// 这条能力能不能**盲发**（不回问人类、不当场评估）。
        ///
        /// 为什么需要这道筛：服务端投影里的 `Activatable` 只保证**合法**（费用够、次数没超、代价候选存在），
        /// 不保证**划算**——「牺牲一个角色：……」/「从手牌弃一张牌：……」这类能力照样是合法的。
        /// 盲发等于拿场上的角色或手里的牌去换，而 Bot 现在没有能力评估收益（UWM 那边靠
        /// `actionEffectForecast` + `fastRemovalDue` 之类的预测函数，UWPro 没有对应物）。
        /// ⇒ 判据取最保守的一条：**带任何"以卡为代价"的能力一律不发**（牺牲 / 牌作代价 / 移除标志）。
        /// 费用型（`Cost`）不用管：费用已被服务端门禁校验过。
        ///
        /// 模板里查不到 ⇒ 视为"运行期授予的能力"⇒ 同样不发（宁可不发动，也不乱付代价）。
        /// </summary>
        private bool AbilityIsSafe(string uid, string effectId) => FindAbility(uid, effectId) is { } e && HasNoCardCost(e);

        private EffectData FindAbility(string uid, string effectId)
        {
            var inst = InstanceOf(uid);
            if (inst == null || inst.IsHidden) return null;

            var player = inst.PlayerTemplate;
            if (player?.EffectDataList != null)
            {
                foreach (var e in player.EffectDataList)
                    if (e != null && e.EffectId == effectId) return e;
            }
            var council = inst.CouncilTemplate;
            if (council?.ActivationOptions != null)
            {
                foreach (var opt in council.ActivationOptions)
                {
                    if (opt?.EffectDataList == null) continue;
                    foreach (var e in opt.EffectDataList)
                        if (e != null && e.EffectId == effectId) return e;
                }
            }
            return null;
        }

        /// <summary>该效果是否**不**以卡/标志为代价（牺牲角色、牌作代价、移除标志 一律算"有代价"）。</summary>
        private static bool HasNoCardCost(Script.Data.Effects.EffectData e)
            => e.SacrificeCost == null && e.SacrificeManyCost == null && e.CardCost == null &&
                e.ActivateCondition?.Contains("牺牲本", StringComparison.Ordinal) != true &&
                string.IsNullOrEmpty(e.TapCharacterCostFilter) && e.CounterCost == null;

        /// <summary>
        /// 手牌 UID → 该卡的**势力值**（`Power` ＋ 先手时的 `FirstStrikePower`）。
        /// 只用于"角色该落在哪个地区"的打分；拿不到模板时返回 1（＝退化成"不区分卡"）。
        /// </summary>
        private int PowerOf(string uid)
        {
            var inst = _session.MatchView?.ClientCardManager?.GetInstance(uid);
            var t = inst?.PlayerTemplate;
            if (t == null) return 1;
            bool isFirst = _session.MatchView?.LastSnapshot?.FirstPlayerId == MySeat;
            return Math.Max(1, t.GetTotalPower(isFirst));
        }

        private static void HashBoardChange(ref HashCode hash, StackBoardChangeSnap change)
        {
            if (change?.Sweep is not { } sweep)
            {
                hash.Add(change);
                return;
            }
            hash.Add(change with { Sweep = null });
            hash.Add(sweep with { Restrictions = null, Actions = null });
            if (sweep.Restrictions != null)
                foreach (var restriction in sweep.Restrictions) hash.Add(restriction);
            if (sweep.Actions != null)
                foreach (var action in sweep.Actions) hash.Add(action);
        }

        private static int CountMyHand(GameSnapshot snap)
        {
            int n = 0;
            if (snap?.Zones == null) return 0;
            // 手牌数：这里只用于日志/签名，任意负数都不影响主逻辑
            foreach (var z in snap.Zones) if (z != null && z.Zone == Script.Enums.CardZone.Hand) n++;
            return n;
        }

        internal static int Signature(GameSnapshot snap)
        {
            var hash = new HashCode();
            hash.Add((snap.TurnCount, snap.CurrentPhase, snap.PriorityPlayerId, snap.CombatAreaNo, snap.PendingInput?.RequestId));
            hash.Add(snap.PassedSeatsMask);
            // A cancelled trigger can return priority to the same board in the same contest.
            // Public history advances on the authoritative actions that produced the new window.
            hash.Add(snap.PublicHistory is { Count: > 0 } history ? history[^1]?.Seq : null);
            hash.Add((snap.GraveyardLocked, snap.OwnDeckSearchBlocked, snap.ActionWindowLocked));
            if (snap.Players != null)
                foreach (var p in snap.Players)
                    if (p != null)
                    {
                        hash.Add((p.AvailableMana, p.EstablishAssetCount, p.DeployCovertCount, p.ScoreTotal, p.IsGameOver));
                        hash.Add((p.DrawEffectsBlocked, p.HandLimit, p.RemainingTieBreaks, p.VictoryThreshold));
                        hash.Add(p.EnemyEffectDiscardBlocked);
                    }
            if (snap.Zones != null)
                foreach (var z in snap.Zones)
                    hash.Add(ZoneCardHash.Of(z));
            if (snap.Stack != null)
                foreach (var entry in snap.Stack)
                {
                    if (entry == null) continue;
                    hash.Add((entry.SourceUid, entry.Kind, entry.OwnerId, entry.ControllerId, entry.Impact, entry.Resolving));
                    hash.Add(entry.EffectId);
                    hash.Add((entry.BoardForecastOpaque, entry.BoardArrival, entry.IntrinsicTerminationProtection));
                    HashBoardChange(ref hash, entry.BoardChange);
                    if (entry.TerminationProtectors != null)
                        foreach (var protector in entry.TerminationProtectors) hash.Add(protector);
                    if (entry.BoardSteps != null)
                        foreach (var step in entry.BoardSteps)
                        {
                            hash.Add((step.Group, step.DependsOnPrior, step.Damage, step.Trauma, step.Unpreventable,
                                step.RequiresFacingChange));
                            HashBoardChange(ref hash, step.Change);
                        }
                    hash.Add((entry.FixedTargetDamage, entry.FixedTargetTrauma, entry.FixedTargetUnpreventableDamage));
                    hash.Add(entry.LowestCostDestructionAreaUid);
                    hash.Add(entry.SelectedModeIndex);
                    hash.Add((entry.P1PendingDiscard, entry.P2PendingDiscard));
                    hash.Add((entry.WonAreaUid, entry.P1PendingDraw, entry.P2PendingDraw, entry.P1PendingTake, entry.P2PendingTake));
                    if (entry.OrderedLibraryAccess != null)
                        foreach (var access in entry.OrderedLibraryAccess) hash.Add(access);
                    if (entry.Targets != null)
                        foreach (var target in entry.Targets)
                            if (target != null) hash.Add((target.Kind, target.CardUid, target.AreaUid, target.PlayerId));
                }
            if (snap.View?.StackAuraGrants != null)
                foreach (var grant in snap.View.StackAuraGrants) hash.Add(grant);
            if (snap.AreaMarks != null)
                foreach (var area in snap.AreaMarks)
                    if (area != null) hash.Add((area.AreaUid, area.P1, area.P2, area.P1ForClaim, area.P2ForClaim));
            if (snap.SkippedAreaContests != null)
                foreach (var skipped in snap.SkippedAreaContests) hash.Add((skipped.Key, skipped.Value));
            if (snap.View?.ActivationAbilities != null)
                foreach (var ability in snap.View.ActivationAbilities)
                {
                    if (ability == null) continue;
                    hash.Add((ability.SourceUid, ability.EffectId, ability.Activatable));
                    if (ability.FixedPayment != null)
                        foreach (var payment in ability.FixedPayment) hash.Add(payment);
                    hash.Add(ability.ManaPayment);
                    hash.Add(ability.RenownPayment);
                    if (ability.LegalAreaUids != null)
                        foreach (var uid in ability.LegalAreaUids) hash.Add(uid);
                    if (ability.PaymentOptions != null)
                        foreach (var group in ability.PaymentOptions)
                        {
                            hash.Add(group.Slot);
                            hash.Add(group.Amount);
                            if (group.Candidates != null)
                                foreach (var option in group.Candidates) hash.Add(option);
                        }
                }
            hash.Add(snap.View?.PlayLockedByStack);
            if (snap.View?.PaidRevealBlockedUids != null)
                foreach (var uid in snap.View.PaidRevealBlockedUids) hash.Add(uid);
            if (snap.View?.OpponentQuickResponses != null)
                foreach (var response in snap.View.OpponentQuickResponses)
                {
                    hash.Add((response.SourceUid, response.EffectId, response.Cost, response.LocalArea, response.TapSourceUid,
                        response.ExpendsEffect, response.TargetKind, response.Verb));
                    hash.Add((response.Damage, response.Unpreventable, response.Trauma, response.Uncounterable,
                        response.Filter, response.Parameter));
                    foreach (int rule in response.Restrictions ?? Array.Empty<int>()) hash.Add(rule);
                }
            if (snap.View?.PlayTargets != null)
                foreach (var play in snap.View.PlayTargets)
                {
                    if (play?.NormalPlayBlocked == true) hash.Add(play.SourceUid);
                    if (play?.LegalAreaUids != null)
                    {
                        hash.Add((play.SourceUid, play.OptionalArea, play.LegalAreaUids.Count));
                        foreach (var areaUid in play.LegalAreaUids) hash.Add(areaUid);
                    }
                    if (play?.CorePayment != null) hash.Add((play.SourceUid, play.CorePayment));
                    if (play?.TargetCosts != null)
                        foreach (var (target, price) in play.TargetCosts) hash.Add((play.SourceUid, target, price));
                    if (play?.SacrificeDiscount is { } discount)
                    {
                        hash.Add((play.SourceUid, discount.BaseCost, discount.PerCard));
                        foreach (var victim in discount.Candidates) hash.Add(victim);
                    }
                }
            if (snap.View?.BasicPaidRevealQuotes != null)
                foreach (var quote in snap.View.BasicPaidRevealQuotes) hash.Add((quote.Key, quote.Value));
            if (snap.View?.DeployCosts != null)
                foreach (var quote in snap.View.DeployCosts) hash.Add((quote.Key, quote.Value));
            if (snap.View?.AreaAbilities != null)
                foreach (var ability in snap.View.AreaAbilities)
                    if (ability != null) hash.Add((ability.AreaUid, ability.Activatable, ability.UsesThisTurn));
            return hash.ToHashCode();
        }

        private static string DescribeChoice(ChoiceResult r)
        {
            if (r == null) return "null";
            if (r.Cancelled) return "取消";
            if (r.Confirmed) return $"确认(uids={r.SelectedUids?.Count ?? 0})";
            if (!string.IsNullOrEmpty(r.SelectedUid)) return $"选 {r.SelectedUid}";
            if (r.SelectedPlayerId > 0) return $"选玩家 {r.SelectedPlayerId}";
            if (r.SelectedUids != null && r.SelectedUids.Count > 0) return $"多选 {r.SelectedUids.Count}";
            if (r.Pay) return "支付";
            return "默认";
        }

        // ==================== 大厅流程（与 NetBotClient 同构）====================

        private void OnConnected()
        {
            _helloed = true;
            LastStage = "hello-sent";
            Log("已连接，等待大厅应答…");
        }

        private void ListRooms()
        {
            _listed = true;
            LastStage = "list-rooms";
            _session.Send(new LobbyRequest { Kind = LobbyRequestKind.ListRooms });
        }

        private void SendDeck()
        {
            _deckSentRoom = _roomId;
            LastStage = "select-deck";
            var deck = DeckJson == null ? Script.IO.DeckListLoader.Load(_deckPath) :
                Script.IO.DeckListLoader.LoadFromText(DeckJson, "experiment");
            if (deck == null)
            {
                LogErr($"卡组加载失败：{_deckPath}，提交空 JSON（预期被服务端判违规）");
                _session.Send(new LobbyRequest { Kind = LobbyRequestKind.SelectDeck, DeckJson = "{}" });
                return;
            }
            // Count the submitted list only. Never ask the match host for the remaining deck.
            if (Archetype == "yellow-white-spells" && Exploration == null &&
                (PlanOptions & BotPlanOptions.SpellReserve) != 0)
                _submittedSpells = deck.Cards.GroupBy(c => System.IO.Path.GetFileNameWithoutExtension(c.TemplatePath).Split('_')[0])
                    .ToDictionary(group => group.Key, group => group.Sum(c => c.Copies));
            if ((PlanOptions & BotPlanOptions.Angel) != 0)
                _submittedShields = deck.Cards.Where(c => System.IO.Path.GetFileNameWithoutExtension(c.TemplatePath)
                    .StartsWith("JC078_", StringComparison.Ordinal)).Sum(c => c.Copies);
            _session.Send(new LobbyRequest
            {
                Kind = LobbyRequestKind.SelectDeck,
                DeckName = deck.DeckName,
                DeckJson = Script.IO.DeckListLoader.ToJsonText(deck),
            });
        }

        private void SetReady()
        {
            _readySentRoom = _roomId;
            LastStage = "ready";
            _session.Send(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = true });
        }

        private void StartMatch()
        {
            _startSentRoom = _roomId;
            LastStage = "start-match";
            _session.Send(new LobbyRequest { Kind = LobbyRequestKind.StartMatch });
        }

        private void OnResponse(LobbyResponse res)
        {
            if (res == null) return;
            if (!res.Ok)
            {
                _failCount++;
                LogErr($"请求失败 {res.ErrorCode}：{res.ErrorText}（连续第 {_failCount} 次）");
                if (_failCount > MaxRetryOnFailure)
                {
                    GaveUp = true;
                    LogErr($"连续失败超过 {MaxRetryOnFailure} 次，放弃重试");
                    return;
                }
                _roomId = null;
                _room = null;
                _listed = false;
                return;
            }

            _failCount = 0;
            if (res.RoomList != null) { HandleRoomList(res.RoomList); return; }
            if (res.RoomState != null)
            {
                _roomId = res.RoomState.RoomId;
                _room = res.RoomState;
            }
        }

        private void OnRoomState(RoomState state)
        {
            if (state == null) return;
            _room = state;
            _roomId = state.RoomId;
            LastStage = $"room-{state.Phase}";
            Log($"房间 {state.RoomId} 阶段={state.Phase}");
        }

        private void OnRoomList(RoomListSnapshot list) => HandleRoomList(list);

        private void HandleRoomList(RoomListSnapshot list)
        {
            if (list == null) return;
            Log($"房间列表：{list.Rooms.Count} 间");

            if (_isHost)
            {
                _session.Send(new LobbyRequest
                {
                    Kind = LobbyRequestKind.CreateRoom,
                    RoomSettings = new RoomSettings { InitialAreaCount = 3 },
                });
                return;
            }

            RoomBrief target = null;
            for (int i = 0; i < list.Rooms.Count; i++)
            {
                var r = list.Rooms[i];
                if (r == null || string.IsNullOrEmpty(r.RoomId)) continue;
                if (r.Phase != RoomPhase.Waiting) continue;
                if (r.PlayerCount >= r.MaxPlayers) continue;
                target = r;
                break;
            }
            if (target == null) { _listed = false; return; }   // 房主还没建好，稍后重试
            _session.Send(new LobbyRequest { Kind = LobbyRequestKind.JoinRoom, RoomId = target.RoomId });
        }
    }
}
