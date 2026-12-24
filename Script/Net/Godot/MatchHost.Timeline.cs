using System;
using System.Collections.Generic;
using System.Linq;
using Script.Game;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Net.Godot
{
    // 恢复点从宿主的真实状态推导，不采信存档中的权限、胜负或分支编号。
    internal readonly record struct BattlePoint(int Turn, int Phase, int First, int Priority, int Passed,
        int Stack, long History, int Mana1, int Mana2, int Board)
    {
        internal static BattlePoint Read(GameInitializer game, NetworkInputGateway pending = null)
        {
            var turn = game.TurnManager;
            // This signature lives only in memory. Recompute it on import, never trust a file.
            var hash = new HashCode();
            for (int seat = 1; seat <= 2; seat++)
            {
                var player = game.PlayerManager.GetPlayer(seat);
                hash.Add((player.DeployCovertCount, player.EstablishAssetCount));
            }
            foreach (var card in game.CardManager.GetAllInstances())
            {
                hash.Add((card.UID, card.CurrentZone, card.ZoneDetailId, card.ControllerId));
                hash.Add((card.IsTapped, card.IsCovert, card.Damage, card.Trauma));
                foreach (var counter in card.Counters) hash.Add(counter);
            }
            foreach (var card in game.DeckManager.GetDeckPlayer1()) hash.Add(card.UID);
            hash.Add(game.DeckManager.GetPlayer1DeckCount());
            foreach (var card in game.DeckManager.GetDeckPlayer2()) hash.Add(card.UID);
            foreach (var uid in game.AreaManager.GetOrderedAreaUids())
                hash.Add((uid, game.AreaManager.GetMarks(uid)));
            foreach (var item in game.StackManager.Entries)
                hash.Add((item.SourceCardUid, item.ControllerId, item.EffectDataEffect?.EffectId));
            (pending ?? turn.InputGateway as NetworkInputGateway)?.AddPendingState(ref hash);
            return new(turn.TurnCount, (int)turn.CurrentPhase, turn.FirstPlayerId, turn.PriorityPlayerId,
                turn.PassedSeatsMask, game.StackManager.Entries.Count, turn.PublicHistorySequence,
                game.PlayerManager.GetAvailableMana(1), game.PlayerManager.GetAvailableMana(2), hash.ToHashCode());
        }
    }

    internal sealed class BattleStep
    {
        public int Seat;
        public PlayerIntent Action;
        public ChoiceResult Reply;
        internal BattlePoint? Before;
    }

    // Raw replay offsets and player decisions are different units. Popping a decision
    // never brings an evicted one back, even on a new branch or after a save round trip.
    internal sealed class UndoWindow
    {
        internal const int Capacity = 1000;
        private readonly List<int> _points = new(Capacity + 1);
        internal int Floor { get; private set; }
        internal int Last => _points.Count == 0 ? -1 : _points[^1];
        internal bool AtLimit => Last < 0 && Floor > 0;

        internal void Reset(int floor = 0)
        {
            Floor = floor;
            _points.Clear();
        }

        internal void Add(int offset)
        {
            if (offset < Floor) return;
            _points.Add(offset);
            if (_points.Count <= Capacity) return;
            Floor = _points[0] + 1;
            _points.RemoveAt(0);
        }

        internal void Pop() => _points.RemoveAt(_points.Count - 1);
    }

    public partial class MatchHost
    {
        internal bool PublicSeed { get; init; }
        internal Func<int, GameInitializer> RebuildGame;
        internal Action<GameInitializer> ReleaseGame;
        internal event Action BeforeRewind;
        internal event Action AfterRewind;
        internal Action<GameInitializer, ChoiceRequest> ReplayInspection;
        private readonly List<BattleStep> _steps = new();
        private int _timeline, _undoRequestedBy, _choiceSequence;
        private bool _consented, _replaying;
        private NetworkInputGateway _resumeGateway;
        internal bool SaveLimitReached => _steps.Count > BattleSave.MaxSteps;
        private readonly UndoWindow _window = new();
        private bool Local => _transport is LocalMatchTransport;
        private bool UndoEnabled => Local || _consented;

        // 权限归房间宿主。大厅里旧的直接抽牌、造成伤害等测试指令也不能绕过 PM 授权。
        private bool BlockedPm(PlayerIntent intent)
        {
            if (intent == null || UndoEnabled) return false;
            if (intent.IntentKind == Kind.DebugCommand) return true;
            return RebuildGame != null && intent.IntentKind is Kind.ReturnCardToDeck or Kind.ReturnCardToHand
                or Kind.DrawCards or Kind.DealDamage or Kind.DealAreaDamage or Kind.ResetActionCharges;
        }
        private bool Stable => Game.TurnManager.TurnCount > 0 && !Game.TurnManager.IsMulliganPhase &&
            !Game.TurnManager.IsAtomicLocked && !Game.EffectEngine.HasPendingSettlement &&
            Game.StackManager.Resolving == null && _gateway.PendingCount() == 0 && !IsOver;
        internal bool CanExport => Local && _serving && RebuildGame != null && !SaveLimitReached && Stable;


        private void StampTimeline(GameSnapshot snap)
        {
            snap.ExportSeed = (PublicSeed || UndoEnabled) && Game.RandomSource is SeededRandomSource source
                ? source.Seed : null;
            snap.Timeline = _timeline;
            snap.UndoRequestedBy = _undoRequestedBy;
            snap.UndoEnabled = UndoEnabled;
            snap.CanUndo = UndoEnabled && _window.Last >= 0 && !IsOver;
            snap.UndoLimitReached = UndoEnabled && _window.AtLimit && !IsOver;
        }

        private BattlePoint? CaptureCheckpoint(PlayerIntent intent)
        {
            if ((!_replaying && RebuildGame == null) || intent == null || Game.TurnManager.IsMulliganPhase || Game.TurnManager.TurnCount <= 0 ||
                intent.IntentKind is Kind.MulliganReport or Kind.InspectByHover or Kind.Concede)
                return null;
            return BattlePoint.Read(Game);
        }

        private BattlePoint? ChoicePoint(ChoiceRequest request) =>
            (_replaying || RebuildGame != null) && request != null && request.RequestKind != ChoiceRequest.Kind.InspectCards &&
            Game.TurnManager.TurnCount > 0 && !Game.TurnManager.IsMulliganPhase
                ? BattlePoint.Read(Game) : null;

        private static bool CompareState(PlayerIntent action) =>
            action?.IntentKind is Kind.DebugCommand or Kind.DealDamage or Kind.DealAreaDamage
                or Kind.ReturnCardToDeck or Kind.ReturnCardToHand or Kind.DrawCards or Kind.ResetActionCharges;

        private void Remember(BattleStep step)
        {
            if (step.Before.HasValue) _window.Add(_steps.Count);
            _steps.Add(step);
        }

        private bool HandleTimelineIntent(string sessionId, int seat, PlayerIntent intent)
        {
            if (intent == null) return false;
            var kind = intent.IntentKind;
            bool control = kind is Kind.UndoRequest or Kind.UndoAccept or Kind.UndoClose or Kind.Undo;
            if (!control && intent.Timeline == _timeline) return false;
            string error = null;
            if (seat != intent.PlayerId) error = "操作座位不匹配。";
            else if (kind != Kind.UndoClose && intent.Timeline != _timeline)
                error = "对局已回退，旧操作未执行。";
            else if (kind == Kind.Undo)
                error = !UndoEnabled ? "尚未获得双方的撤销许可。" : Rewind();
            else if (Local) error = "单人模式始终允许撤销。";
            else if (kind == Kind.UndoClose)
            {
                _consented = false;
                _undoRequestedBy = 0;
            }
            else if (kind == Kind.UndoRequest && !_consented && _undoRequestedBy == 0)
                _undoRequestedBy = seat;
            else if (kind == Kind.UndoAccept && _undoRequestedBy == 3 - seat)
            {
                _consented = true;
                _undoRequestedBy = 0;
            }
            else error = "撤销申请已变化，请查看最新状态。";

            var result = new IntentResult { IntentId = intent.IntentId, Success = error == null, Error = error };
            _transport.SendToSession(sessionId, NetEnvelope.Wrap(NetEnvelope.Types.IntentResult,
                IntentSerializer.SerializeResult(result)));
            // 协商不改变行动时限。成功回退时 StartServing 已推送全量。
            if (control && kind != Kind.Undo && error == null) PushSnapshot();
            return true;
        }

        private string Rewind()
        {
            int end = _window.Last;
            if (end < 0 || RebuildGame == null) return _window.AtLimit ? "已达到撤销上限。" : "没有更早的操作。";
            GameInitializer candidate = null;
            int sequence;
            try
            {
                candidate = RebuildGame(((SeededRandomSource)Game.RandomSource).Seed);
                sequence = Replay(candidate, _steps, end, importing: false);
                if (BattlePoint.Read(candidate, _resumeGateway) != _steps[end].Before)
                    throw new InvalidOperationException("重放结果与原行动窗口不符");
            }
            catch (Exception e)
            {
                _resumeGateway?.Close();
                _resumeGateway = null;
                if (candidate != null) ReleaseGame(candidate);
                global::Godot.GD.PrintErr($"[Undo] {e}");
                return "无法重建本次结算，已保留当前对局。";
            }

            Training?.Cancel("rewind");
            BeforeRewind?.Invoke();
            var old = Game;
            DetachGame();
            Game = candidate;
            _steps.RemoveRange(end, _steps.Count - end);
            _window.Pop();
            _choiceSequence = sequence;
            _timeline++;
            foreach (var stream in _snapStreams.Values) stream.Reset();
            ReleaseGame(old);
            StartServing();
            AfterRewind?.Invoke();
            for (int seat = 1; seat <= 2; seat++) ResendPendingChoices(seat);
            return null;
        }

        // 独立装配一套规则引擎。重放只走规则入口，既不触发原房间的结算/战绩回调，也不重新询问 BOT。
        private int Replay(GameInitializer game, List<BattleStep> steps, int count, bool importing)
        {
            var sandbox = new MatchHost(MatchId, game, _transport) { _replaying = true };
            try
            {
                sandbox.StartServing();
                sandbox.StartMulligan();
                for (int i = 0; i < count; ++i)
                {
                    var step = steps[i];
                    bool accepted;
                    if (step.Action is { } action)
                    {
                        if (importing) step.Before = sandbox.CaptureCheckpoint(action);
                        var prior = importing && CompareState(action) ? step.Before : null;
                        var result = sandbox._hub.HandleIntent(null, step.Seat, IntentSerializer.SerializeIntent(action));
                        accepted = IntentSerializer.DeserializeResult(result)?.Success == true;
                        if (prior.HasValue && prior == BattlePoint.Read(game)) step.Before = null;
                    }
                    else
                    {
                        var input = sandbox._gateway;
                        if (importing) step.Before = sandbox.ChoicePoint(input.FindPending(step.Reply.RequestId, step.Seat));
                        if (ReplayInspection != null && input.PeekPendingRequest(step.Seat) is
                            { RequestKind: ChoiceRequest.Kind.InspectCards } req && req.RequestId == step.Reply.RequestId)
                            ReplayInspection(game, req);
                        accepted = input.TryHandleResult(ChoiceSerializer.SerializeResult(step.Reply), step.Seat)
                            && input.LastAck?.Ok == true;
                    }
                    if (!accepted || sandbox.IsOver)
                        throw new InvalidOperationException($"第 {i + 1} 步无法重放，卡组或规则可能已变更。");
                    if (importing) sandbox.Remember(step);
                }
                if (!importing && sandbox._gateway.PendingCount() > 0)
                {
                    _resumeGateway = sandbox._gateway;
                    sandbox._gateway = null;
                    return _resumeGateway.Sequence;
                }
                if (!sandbox.Stable) throw new InvalidOperationException("存档未停在可继续的行动窗口。");
                return sandbox._gateway.Sequence;
            }
            finally { sandbox.DetachGame(); }
        }

        internal void LoadLocalSave(BattleSave save)
        {
            if (!Local || _serving) throw new InvalidOperationException("存档只能用于新建单人对局。");
            _choiceSequence = Replay(Game, save.Steps, save.Steps.Count, importing: true);
            if (BattleSave.Fingerprint(Game) != save.State)
                throw new InvalidOperationException("存档局面校验失败，请确认卡池及游戏版本一致。");
            _timeline = 1;
            _startingMulligan = true;
            _steps.AddRange(save.Steps);
            _window.Reset(save.UndoFloor);
            for (int i = save.UndoFloor; i < _steps.Count; i++)
                if (_steps[i].Before.HasValue) _window.Add(i);
        }

        internal BattleSave ExportLocalSave()
        {
            if (SaveLimitReached) throw new InvalidOperationException("对局记录超过 10,000 条，无法导出存档。仍可继续对战和撤销。");
            if (!CanExport)
                throw new InvalidOperationException("请在调度结束、完成所有待选项后存档。");
            return new BattleSave
            {
                Version = BattleSave.CurrentVersion,
                Seed = ((SeededRandomSource)Game.RandomSource).Seed,
                Deck1 = Game.P1DeckOverride, Deck2 = Game.P2DeckOverride,
                UndoFloor = _window.Floor, Steps = _steps.ToList(), State = BattleSave.Fingerprint(Game),
            };
        }
    }
}
