#if !UWPRO_WEB_RELEASE
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;
using Script.UI;

// Available only in desktop diagnostics and explicit WebBotCheck builds.
public partial class TurnManager
{
    internal void ResolveDiagnosticTop() => ResolveStackTop();
}

namespace Script.UI
{
    public partial class ArenaOl
    {
        internal string DiagnosticHandPool =>
            $"hit={_handPools[0].Hits + _handPools[1].Hits} miss={_handPools[0].Misses + _handPools[1].Misses} idle={_handPools[0].Count + _handPools[1].Count}";

        // 只在 radio90 诊断包中跨 JS 桥报告微秒。refresh 包含箭头同步，
        // pump 包含 refresh，分析时不能把嵌套区间相加。
        private readonly struct StackTiming : IDisposable
        {
            private readonly string _stage;
            private readonly ulong _start;
            internal StackTiming(string stage)
            {
                _stage = WebPerfParams.AutoEnter == "radio90" ? stage : null;
                _start = _stage == null ? 0 : Time.GetTicksUsec();
            }
            public void Dispose()
            {
                if (_stage != null) WebDiagnostics.Mark(_stage, WebSafeText.Int((int)(Time.GetTicksUsec() - _start)));
            }
        }

        // 每帧末采样，分配与回收次数取相邻样本差值。仅显式 WebBotCheck 开启。
        private long _lastAllocation;
        private void TraceArenaCost(ulong start)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            int bytes = _lastAllocation == 0 ? 0 : (int)(allocated - _lastAllocation);
            _lastAllocation = allocated;
            int elapsed = (int)(Time.GetTicksUsec() - start);
            WebDiagnostics.Mark("audit.frame", $"{elapsed} {bytes} {GC.CollectionCount(0)} {GC.GetTotalMemory(false) / 1024}"
                + $" {GetTree().GetNodeCount()} {(int)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)}"
                + $" {(int)Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame)} {_stackRows.Count}"
                + $" {_uiFades.Count} {RebuildCountForTest} {Engine.GetPhysicsFrames()}");
        }

        internal bool DiagnosticPending => _snapshotQueue.HasPending;
        internal int DiagnosticGraveCount => GraveZoneOf(1)?.Count ?? -1;
        internal int DiagnosticStackCount => _stackEntryUIMap.Count;
        internal bool DiagnosticStackCleared => !_snapshotQueue.HasPending && _stackRows.Count == 0
            && _stackEntryUIMap.Count == 0 && _stackArrows.Count == 0 && _uiFades.Count == 0;
    }
}

internal sealed class RadioRun
{
    private readonly ulong _started = Time.GetTicksMsec();
    private RadioStackDiagnostic _current = new();
    private int _round, _cooldown;
    private WeakReference _oldArena, _oldView;
    // 保留弱引用再追踪三局，区分回收较晚与持续持有。即使每局都异常，探针也有上限。
    private readonly System.Collections.Generic.List<(int Round, WeakReference Arena, WeakReference View)> _late = new();

    internal bool Tick(Node parent)
    {
        if (_cooldown > 0)
        {
            if (--_cooldown > 0) return false;
            WebDiagnostics.Mark("radio.cleanup", $"{_round} {parent.GetTree().GetNodeCount()} {(int)Performance.GetMonitor(Performance.Monitor.ObjectCount)} {GC.GetTotalMemory(false)/1024} {GC.CollectionCount(0)}");
            int nodes = (int)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
            int resources = (int)Performance.GetMonitor(Performance.Monitor.ObjectResourceCount);
            int orphans = (int)Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount);
            WebDiagnostics.Mark("radio.objects", $"{_round} {nodes} {resources} {orphans}");
            GD.Print($"[radio90] round={_round} nodes={nodes} resources={resources} orphans={orphans} total={Performance.GetMonitor(Performance.Monitor.ObjectCount)} heap={GC.GetTotalMemory(false)/1024}");
            if (WebPerfParams.EnduranceRounds > 0
                ? _round >= WebPerfParams.EnduranceRounds
                : Time.GetTicksMsec() - _started >= 600_000)
            {
                WebDiagnostics.Mark("radio.done", $"rounds={_round}");
                return true;
            }
            _current = new RadioStackDiagnostic();
        }
        if (!_current.Tick(parent)) return false;
        if (!WebPerfParams.Endurance || !_current.Completed) return true;
        // 等下一整局结束再检查，不为探针强制 GC，也不延长被测对象寿命。
        for (int i = _late.Count - 1; i >= 0; --i)
        {
            var entry = _late[i];
            bool arena = entry.Arena.IsAlive, view = entry.View.IsAlive;
            int age = _round + 1 - entry.Round;
            WebDiagnostics.Mark("radio.recheck", $"{entry.Round} age={age} arena={arena} client={view}");
            if ((!arena && !view) || age >= 4) _late.RemoveAt(i);
        }
        if (_oldArena != null)
        {
            bool arena = _oldArena.IsAlive, view = _oldView.IsAlive;
            WebDiagnostics.Mark("radio.retained", $"{_round} arena={arena} client={view}");
            if (arena || view) _late.Add((_round, _oldArena, _oldView));
        }
        (_oldArena, _oldView) = _current.ObserveLifetime();
        _current = null;
        _round++;
        _cooldown = 5;
        return false;
    }
}

internal sealed class RadioStackDiagnostic : IInputGateway
{
    private GameInitializer _game;
    private ArenaOl _arena;
    private int _uiPeak, _clearFrames, _peakWait;
    private CardInstance _phase, _shepherd;
    private CardInstance[] _dreams;
    private ClientMatchView[] _clients;
    private string _preferred;
    private int _step, _wait, _peak;
    private readonly GameSnapshot[] _delivery = new GameSnapshot[2];

    private void Deliver()
    {
        for (int i = 0; i < 2; i++)
        {
            var snapshot = _delivery[i];
            _clients[i].ApplySnapshot(snapshot);
            Require(_clients[i].LastSnapshot.Stack.Count == snapshot.Stack.Count, "projection");
            _delivery[i] = null;
        }
    }
    private bool _draining;

    public Task<ChoiceResult> RequestChoice(int playerId, ChoiceRequest request)
    {
        var result = new ChoiceResult { RequestId = request.RequestId, Confirmed = true, Pay = true };
        if (_bottomLoop && request.RequestKind == ChoiceRequest.Kind.DeckBottomOrder)
        {
            Require(request.OptionUids.Count == 6 && _bottomAnswers[playerId] == null, "bottom options");
            result.SelectedUids.AddRange(request.OptionUids.AsEnumerable().Reverse());
            _bottomAnswers[playerId] = result.SelectedUids.ToArray();
        }
        else if (_graveLoop && request.RequestKind == ChoiceRequest.Kind.SelectActivationCost &&
            request.ActivationCost == ActivationCostSlot.SacrificeMany)
        {
            foreach (var card in new[] { _root, _pile, _body })
            {
                Require(request.OptionUids.Contains(card.UID), "missing sacrifice");
                result.SelectedUids.Add(card.UID);
            }
        }
        else if (_graveLoop && request.SourceEffectId == "BQ085_2_ReturnGhoulOnFriendlyDeath" &&
                 request.RequestKind == ChoiceRequest.Kind.SelectZoneCard)
            result.SelectedUid = _pile.UID;
        else if (request.RequestKind == ChoiceRequest.Kind.SelectTriggerOrder)
            for (int i = 0; i < request.OptionUids.Count; i++) result.SelectedIndices.Add(i);
        else if (request.OptionUids is { Count: > 0 } options)
            result.SelectedUid = options.Contains(_preferred) ? _preferred :
                options.Contains(_phase?.UID) ? _phase.UID : options[0];
        return Task.FromResult(result);
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    private static void TraceObjects(string stage)
    {
        if (!WebPerfParams.Endurance) return;
        WebDiagnostics.Mark("radio.live", $"{stage} {(int)Performance.GetMonitor(Performance.Monitor.ObjectCount)} {(int)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount)} {(int)Performance.GetMonitor(Performance.Monitor.ObjectResourceCount)}");
    }

    private void Setup(Node parent)
    {
        TraceObjects("start");
        var path = BotDeckCatalog.Profiles.Single(x => x.Id == "rumor-radio").DeckPath;
        var deck = DeckListLoader.Load(path);
        Require(deck != null, "deck");
        _game = new GameInitializer { DebugSeed = 20261214, P1DeckOverride = deck, P2DeckOverride = deck };
        _game.InitializeAll();
        _game.SetInputGateway(this);
        _game.StartMatch();
        _game.PlayerActionService.SetupInitialAreas(2);
        var turn = _game.TurnManager;
        turn.FirstPlayerId = turn.PriorityPlayerId = 1;
        turn.CurrentPhase = TurnManager.TurnPhase.ActionFirst;
        var cards = _game.CardManager.GetAllInstances().Where(c => c.OwnerId == 1 &&
            c.CurrentZone is CardZone.Deck or CardZone.Hand).ToList();
        CardInstance Pick(string id) => cards.First(c => c.PlayerTemplate?.UID == id);
        var zone = _game.ZoneManager;
        var area = _game.AreaManager.GetOrderedAreaUids()[0];
        _game.PlayerManager.GrantTemporaryMana(1, 40);
        if (_bottomLoop) SetupBottom(area);
        else if (_graveLoop) SetupGrave(area);
        else
        {
            _phase = Pick("WM004_xiangweizhuanhuashi");
            _shepherd = Pick("WM066_yuanchumuzhebeilasikesi");
            _dreams = cards.Where(c => c.PlayerTemplate?.UID == "XQ041_qidizhimeng").ToArray();
            Require(_dreams.Length == 3, "dreams");
            var radio = Pick("WM095_wuyediantai");
            foreach (var card in cards.Where(c => c.PlayerTemplate?.UID == _shepherd.PlayerTemplate.UID && c != _shepherd))
                zone.MoveToAsset(card, 1);
            foreach (var dream in _dreams) zone.MoveToHand(dream, 1);
            zone.MoveToHand(radio, 1);
            Require(turn.PlayCard(1, radio.UID, targetCardUid: CouncilMarks.GetCouncil(zone, 1).UID), "radio");
            turn.ResolveDiagnosticTop();
            Require(radio.CurrentZone == CardZone.AttachedZone, "attach");
            zone.MoveToArea(_phase, area, 1);
            zone.MoveToArea(_shepherd, area, 1);
            turn.PriorityPlayerId = 1;
        }
        _clients = new[] { new ClientMatchView(new NetClientCardManager(), 1, true),
            new ClientMatchView(new NetClientCardManager(), 2, true) };
        TraceObjects("clients");
        var arena = GD.Load<PackedScene>("res://Scenes/Net/ArenaOl.tscn").Instantiate<ArenaOl>();
        _arena = arena;
        parent.AddChild(arena);
        arena.AttachMatchClient(_clients[0], 1);
        TraceObjects("arena");
        arena.TreeExited += () =>
        {
            foreach (var client in _clients) client.Dispose();
            _game.Free();
        };
    }

    // 双方各六张普通角色，同一批按回包反序归底。保留实际地区替换和所有飞行动画。
    private readonly bool _bottomLoop = WebPerfParams.AutoEnter == "bottom12";
    private readonly string[][] _bottomAnswers = new string[3][];
    private readonly CardInstance[] _bottomCards = new CardInstance[12];

    private void SetupBottom(string area)
    {
        _preferred = area;
        var data = GD.Load<Script.Data.Cards.BaseCardData>("res://Cards/Data/PlayerCards/JC/JC125_wuzhiluren.tres");
        for (int i = 0; i < _bottomCards.Length; i++)
        {
            int seat = i % 2 + 1;
            var card = _bottomCards[i] ??= _game.CardManager.CreateCardInstance(data, seat);
            _game.ZoneManager.MoveToArea(card, area, seat);
        }
        _wait = 45;
    }

    private void AdvanceBottom()
    {
        if (++_step % 2 == 0)
        {
            SetupBottom(_game.AreaManager.GetOrderedAreaUids()[0]);
            return;
        }
        _bottomAnswers[1] = _bottomAnswers[2] = null;
        WebDiagnostics.Mark("bottom.start", $"{_cycles + 1}");
        Require(_game.AreaManager.TryDeferResolveAreaWonForOrdering(_preferred, _cycles % 2 + 1, null), "order");
        WebDiagnostics.Mark("bottom.resolved");
        for (int seat = 1; seat <= 2; seat++)
        {
            var deck = _game.ZoneManager.GetZoneCards(CardZone.Deck, seat);
            Require(_bottomAnswers[seat] != null && deck.TakeLast(6).Select(c => c.UID)
                .SequenceEqual(_bottomAnswers[seat]), "bottom sequence");
        }
        Require(_bottomCards.All(c => c.CurrentZone == CardZone.Deck), "area not empty");
        WebDiagnostics.Mark("bottom.verified", $"{++_cycles}");
        _wait = 55;
        _draining = _cycles == 4;
    }

    // 同 BotComboLoopTests.GraveCycle，逐次让过并向两个座位投递真实投影。
    private readonly bool _graveLoop = WebPerfParams.AutoEnter == "grave32";
    private CardInstance _root, _pile, _body, _grave, _dancer;
    private int _cycles, _passes;
    private bool _paid;

    private void SetupGrave(string area)
    {
        _preferred = area;
        CardInstance Field(string id)
        {
            var data = GD.Load<Script.Data.Cards.BaseCardData>($"res://Cards/Data/PlayerCards/{id[..2]}/{id}.tres");
            var card = _game.CardManager.CreateCardInstance(data, 1);
            _game.ZoneManager.MoveToArea(card, area, 1);
            return card;
        }
        _dancer = Field("JZ053_shiwushulamizi");
        _pile = Field("BQ085_sanhaohaidui");
        _root = Field("CQ027_gugenlingzhu");
        _body = Field("JC125_wuzhiluren");
        _grave = _game.CardManager.CreateCardInstance(_root.PlayerTemplate, 1);
        _game.ZoneManager.MoveToGraveyard(_grave, 1);
        Require(_game.StackManager.IsEmpty, "initial stack");
    }

    private void AdvanceGrave()
    {
        var turn = _game.TurnManager;
        var stack = _game.StackManager;
        _step++;
        if (!_paid)
        {
            WebDiagnostics.Mark("grave.pay");
            Require(turn.ActivateAbilityWithChoicesAsync(1, _grave.UID,
                "CQ027_5_GraveyardActionSacrificeThree", null, -1).GetAwaiter().GetResult(), "activation");
            Require(_root.CurrentZone == CardZone.Graveyard && _pile.CurrentZone == CardZone.Graveyard &&
                stack.Entries.Any(e => e.SourceCardUid == _pile.UID && e.TargetCardUid == _pile.UID), "self target");
            _paid = true;
            _passes = 0;
            return;
        }
        Require(++_passes <= 32, "pass limit");
        WebDiagnostics.Mark("grave.pass", $"{stack.Entries.Count}");
        turn.Pass(turn.PriorityPlayerId);
        WebDiagnostics.Mark("grave.passed");
        if (!stack.IsEmpty) return;

        var field = _game.ZoneManager.GetZoneCards(CardZone.AreaZone, 1);
        var zombies = field.Where(c => c.PlayerTemplate?.UID == "TK001_xingshi").ToList();
        _cycles++;
        Require(_pile.CurrentZone == CardZone.AreaZone && _pile.IsTapped && _grave.CurrentZone == CardZone.AreaZone &&
            _root.CurrentZone == CardZone.Graveyard && _dancer.CurrentZone == CardZone.AreaZone &&
            !field.Contains(_body) && field.Count == 4 + _cycles && zombies.Count == _cycles + 1, "loop result");
        WebDiagnostics.Mark("grave.cycle", $"{_cycles} {field.Count} {zombies.Count} {_passes}");
        (_root, _grave) = (_grave, _root);
        _body = zombies[0];
        _paid = false;
        _draining = _cycles == 32;
    }

    private void Activate(string effect)
    {
        var action = _game.TurnManager.ActivateAbilityWithChoicesAsync(1, _phase.UID, effect, null, -1);
        Require(action.IsCompletedSuccessfully && action.Result, effect);
    }

    private void Advance()
    {
        var stack = _game.StackManager;
        var turn = _game.TurnManager;
        if (_draining)
        {
            turn.ResolveDiagnosticTop();
            return;
        }
        int index = _step % 8;
        if (index < 6)
        {
            var dream = _dreams[index / 2];
            if (index % 2 == 0)
            {
                _preferred = dream.UID;
                Activate("WM004_3_QuickDiscardReturnSelf");
                Require(stack.Top.SourceCardUid == dream.UID, "rumor");
            }
            else
            {
                _preferred = _phase.UID;
                turn.ResolveDiagnosticTop();
                var first = stack.Entries[^2].SourceCardUid;
                var second = stack.Top.SourceCardUid;
                Require(dream.CurrentZone == CardZone.SealedZone &&
                    ((first == _shepherd.UID && second == dream.UID) ||
                     (second == _shepherd.UID && first == dream.UID)), "seal");
            }
        }
        else if (index == 6) Activate("WM004_2_QuickFlickerSelf");
        else
        {
            turn.ResolveDiagnosticTop();
            Require(_dreams.All(c => c.CurrentZone == CardZone.Hand), "flicker");
            Require(stack.Entries.Count == 9 * (_step / 8 + 1), "depth");
            if (_step == 79) { _draining = true; _wait = 45; }
        }
        _step++;
    }

    // 同一个静止局面交替开关渲染和战场处理，隔离提交与节点遍历成本。
    private int _auditStep = -1, _auditFrame;
    private bool _savedRender;
    private int _savedTicks;
    private Node.ProcessModeEnum _savedMode;

    // Optional WebGL probe. Suppress draw submissions without changing layout.
    private readonly System.Collections.Generic.List<(CanvasItem Item, Color Original)> _muted = new();
    private static readonly string[] DrawGroups =
        { "stack", "cards", "plate", "front", "image", "background", "label", "area", "texture", "arena" };

    private void RestoreDrawGroup()
    {
        foreach (var (item, original) in _muted)
            if (GodotObject.IsInstanceValid(item)) item.Modulate = original;
        _muted.Clear();
    }

    private void MuteDrawGroup(string group, int phase)
    {
        RestoreDrawGroup();
        foreach (var node in _arena.FindChildren("*", "CanvasItem", owned: false))
        {
            if (node is not CanvasItem item || !item.IsVisibleInTree()) continue;
            bool mute = group switch
            {
                "stack" => item is StackEntryUI or StackArrow,
                "cards" => item is CardUI,
                "plate" => item is BattleCardPlate,
                "label" => item is Label or RichTextLabel,
                "area" => item is AreaSlot,
                "texture" => item is TextureRect,
                "arena" => item.GetParent() == _arena,
                _ => item is TextureRect && item.GetParent() is CardUI &&
                    item.Name.ToString() == (group == "front" ? "Frontface" : group == "image" ? "CardImage" : "Background")
            };
            if (!mute) continue;
            _muted.Add((item, item.Modulate));
            item.Modulate = Colors.Transparent;
        }
        WebDiagnostics.Mark("audit.window", $"{phase} hide-{group} {_muted.Count}");
    }

    private void RestoreAudit()
    {
        if (_auditFrame == 0) return;
        RestoreDrawGroup();
        Engine.MaxPhysicsStepsPerFrame = _savedTicks;
        RenderingServer.RenderLoopEnabled = _savedRender;
        if (GodotObject.IsInstanceValid(_arena)) _arena.ProcessMode = _savedMode;
        _auditFrame = 0;
    }

    private bool AuditPause()
    {
        if (_arena == null || !WebPerfParams.FrameAudit) return false;
        int phase = _game.StackManager.IsEmpty && _draining ? 2 : _step == 79 ? 1 : _step == 0 ? 0 : -1;
        if (phase < 0 || (_auditStep == phase && _auditFrame == 0)) return false;
        if (_auditFrame == 0)
        {
            _auditStep = phase;
            _savedTicks = Engine.MaxPhysicsStepsPerFrame;
            _savedMode = _arena.ProcessMode;
            _savedRender = RenderingServer.RenderLoopEnabled;
            _arena.TreeExiting += RestoreAudit;
        }
        ++_auditFrame;
        if (WebPerfParams.DrawGroups && _auditFrame >= 221)
        {
            int offset = _auditFrame - 221;
            if (offset < DrawGroups.Length * 8)
            {
                if (offset % 8 == 0) MuteDrawGroup(DrawGroups[offset / 8], phase);
                return true;
            }
            _auditFrame = 221;
        }
        switch (_auditFrame)
        {
            case 1:
                WebDiagnostics.Mark("audit.window", $"{phase} warm");
                int process = 0, physics = 0, internalPhysics = 0;
                foreach (var node in _arena.FindChildren("*", owned: false))
                {
                    if (node.IsProcessing()) process++;
                    if (node.IsPhysicsProcessing()) physics++;
                    if (node.IsPhysicsProcessingInternal()) internalPhysics++;
                }
                WebDiagnostics.Mark("audit.nodes", $"{Engine.PhysicsTicksPerSecond} {process} {physics} {internalPhysics}");
                break;
            case 21:
            case 60:
                int idle = 0, active = 0;
                foreach (var node in _arena.FindChildren("*", owned: false))
                    if (node is CardUI card && card.AllowMotionSleep)
                    {
                        if (card.IsProcessing()) active++;
                        else idle++;
                    }
                WebDiagnostics.Mark("radio.motion", $"{phase} {_auditFrame} {idle} {active}");
                if (_auditFrame == 21) WebDiagnostics.Mark("audit.window", $"{phase} normal");
                break;
            case 61:
                RenderingServer.RenderLoopEnabled = false;
                WebDiagnostics.Mark("audit.window", $"{phase} nodraw");
                break;
            case 101:
                Engine.MaxPhysicsStepsPerFrame = 1;
                WebDiagnostics.Mark("audit.window", $"{phase} single");
                break;
            case 141:
                Engine.MaxPhysicsStepsPerFrame = _savedTicks;
                _arena.ProcessMode = Node.ProcessModeEnum.Disabled;
                WebDiagnostics.Mark("audit.window", $"{phase} paused");
                break;
            case 181:
                _arena.ProcessMode = _savedMode;
                RenderingServer.RenderLoopEnabled = _savedRender;
                WebDiagnostics.Mark("audit.window", $"{phase} restored");
                break;
            case 221:
                _arena.TreeExiting -= RestoreAudit;
                RestoreAudit();
                WebDiagnostics.Mark("audit.window", "play");
                return false;
        }
        return true;
    }

    internal (WeakReference, WeakReference) ObserveLifetime() =>
        (new WeakReference(_arena), new WeakReference(_clients[0]));

    internal bool Completed { get; private set; }

    internal bool Tick(Node parent)
    {
        if (_arena != null && _arena.DiagnosticStackCount > _uiPeak)
        {
            _uiPeak = _arena.DiagnosticStackCount;
            WebDiagnostics.Mark("radio.ui", $"depth={_uiPeak}");
        }
        try
        {
            if (_delivery[0] != null) Deliver();
            if (_wait-- > 0) return false;
            ulong start = Time.GetTicksUsec();
            // Counted runs keep rendering enabled throughout, without the three
            // artificial 220-frame comparison windows. Wait for the actual peak.
            if (_graveLoop || _bottomLoop)
            {
                if (_arena != null && _arena.DiagnosticPending)
                {
                    Require(++_peakWait < 300, "pending UI");
                    return false;
                }
                _peakWait = 0;
                if (_arena != null)
                    Require(_arena.DiagnosticGraveCount == _game.ZoneManager.GetGraveyardCards(1)
                        .Count(c => c.PlayerTemplate != null && !c.IsHidden), "grave UI");
            }
            else if (WebPerfParams.EnduranceRounds > 0)
            {
                if (_step == 79 && _uiPeak < _peak)
                {
                    Require(++_peakWait < 300, "stack UI peak not displayed");
                    return false;
                }
            }
            else if (AuditPause()) return false;
            if (_game == null) Setup(parent);
            else if (_draining && _game.StackManager.IsEmpty)
            {
                if (!_arena.DiagnosticStackCleared)
                {
                    Require(++_clearFrames < 300, "stack UI not cleared");
                    return false;
                }
                if (!_graveLoop && !_bottomLoop) Require(_peak >= 90 && _uiPeak >= 80, "stack depth");
                WebDiagnostics.Mark("radio.pool", _arena.DiagnosticHandPool);
                WebDiagnostics.Mark(WebPerfParams.Endurance ? "radio.cycle" : "radio.done", $"peak={_peak} ui={_uiPeak}");
                if (WebPerfParams.Endurance) _arena.QueueFree();
                Completed = true;
                GD.Print($"[radio90] done peak={_peak} ui={_uiPeak}");
                return true;
            }
            else
            {
                WebDiagnostics.Mark("radio.advance");
                if (_bottomLoop) AdvanceBottom();
                else if (_graveLoop) AdvanceGrave();
                else Advance();
            }
            WebDiagnostics.Mark("radio.snapshot");
            int depth;
            using (_game.EffectEngine.BeginLegalityProjection())
            {
                var full = _game.BuildPlayerProjectionSource();
                depth = full.Stack.Count;
                if (depth == 0 || depth >= 90 || depth == 45) TraceObjects(_draining ? "drain" : "build");
                _peak = Math.Max(_peak, depth);
                WebDiagnostics.Mark("radio.build", $"depth={depth} step={_step}");
                for (int seat = 1; seat <= 2; seat++)
                {
                    var legality = LegalityProjection.Build(_game.CardManager, _game.PlayerManager,
                        _game.TurnManager, _game.ZoneManager, seat, _game.PlayerActionService);
                    WebDiagnostics.Mark("radio.legal", $"seat={seat}");
                    _delivery[seat - 1] = SnapshotFilter.ForFreshLocalSeat(full, seat, legality);
                    if (seat == 1) WebDiagnostics.Mark("radio.second");
                }
            }
            if (Time.GetTicksUsec() - start < MatchFrameBudget.SliceUsec) Deliver();
            else WebDiagnostics.Mark("radio.defer");
            GD.Print($"[radio90] step={_step} depth={depth}");
            if (_wait < 0) _wait = 1;
            return false;
        }
        catch (Exception ex)
        {
            RestoreAudit();
            WebDiagnostics.Mark("radio.fail", $"step={_step} type={ex.GetType().Name}");
            GD.PrintErr($"[radio90] failed step={_step} {ex}");
            return true;
        }
    }
}
#endif
