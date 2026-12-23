using System;
using System.Collections.Generic;
using System.Linq;
using Script.Game;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Net.Godot
{
    // 恢复点从宿主的真实状态推导，不采信存档中的权限、胜负或分支编号。
    internal readonly record struct BattlePoint(int Turn, int Phase, int First, int Priority, int Passed,
        int Stack, long History, int Mana1, int Mana2)
    {
        internal static BattlePoint Read(GameInitializer game)
        {
            var turn = game.TurnManager;
            return new(turn.TurnCount, (int)turn.CurrentPhase, turn.FirstPlayerId, turn.PriorityPlayerId,
                turn.PassedSeatsMask, game.StackManager.Entries.Count, turn.PublicHistorySequence,
                game.PlayerManager.GetAvailableMana(1), game.PlayerManager.GetAvailableMana(2));
        }
    }

    internal sealed class BattleStep
    {
        public int Seat;
        public PlayerIntent Action;
        public ChoiceResult Reply;
        internal BattlePoint? Before;
    }

    public partial class MatchHost
    {
        internal Func<int, GameInitializer> RebuildGame;
        internal Action<GameInitializer> ReleaseGame;
        internal event Action BeforeRewind;
        internal event Action AfterRewind;
        internal Action<GameInitializer, ChoiceRequest> ReplayInspection;
        private readonly List<BattleStep> _steps = new();
        private int _timeline, _undoRequestedBy, _choiceSequence;
        private bool _consented, _replaying, _historyFull;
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
        internal bool CanExport => Local && _serving && RebuildGame != null && !_historyFull && Stable;
        private int _lastCheckpoint = -1;

        private void StampTimeline(GameSnapshot snap)
        {
            snap.Timeline = _timeline;
            snap.UndoRequestedBy = _undoRequestedBy;
            snap.UndoEnabled = UndoEnabled;
            snap.CanUndo = UndoEnabled && _lastCheckpoint >= 0 && !_historyFull && !IsOver;
        }

        private BattlePoint? CaptureCheckpoint(PlayerIntent intent)
        {
            if (intent == null || !Stable) return null;
            // 普通让过、调度、检视和选目标都不是一次出牌。只有第二次让过会结算栈顶。
            if (intent.IntentKind == Kind.Pass)
            {
                var turn = Game.TurnManager;
                if (Game.StackManager.IsEmpty || turn.PassedSeatsMask != (1 << (2 - intent.PlayerId)) ||
                    turn.PriorityPlayerId != intent.PlayerId) return null;
            }
            else if (intent.IntentKind is not (Kind.PlayCard or Kind.DeployCovert or Kind.RevealCovert or
                Kind.EstablishAsset or Kind.ActivateAbility or Kind.ActivateAreaAbility or Kind.AdvancePlan))
                return null;
            return BattlePoint.Read(Game);
        }

        private void Remember(BattleStep step)
        {
            if (_historyFull) return;
            if (_steps.Count >= BattleSave.MaxSteps)
            {
                _historyFull = true;
                _steps.Clear();
                _lastCheckpoint = -1;
                return;
            }
            // 现身等异步行动会先被接收，再由玩家确认。未改变局面的取消不能多占一次撤销。
            // 仍保留请求及回答，让重放时的请求序号和随机源与原局一致。
            if (step.Before.HasValue && Stable && step.Before == BattlePoint.Read(Game))
                step.Before = null;
            if (step.Before.HasValue) _lastCheckpoint = _steps.Count;
            _steps.Add(step);
            if (step.Reply != null && _lastCheckpoint >= 0 && Stable &&
                _steps[_lastCheckpoint].Before == BattlePoint.Read(Game))
            {
                _steps[_lastCheckpoint].Before = null;
                _lastCheckpoint = _steps.FindLastIndex(s => s.Before.HasValue);
                if (!_replaying) RequestSnapshot();
            }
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
            int end = _lastCheckpoint;
            if (end < 0 || RebuildGame == null || _historyFull) return "还没有可撤销的出牌或结算。";
            GameInitializer candidate = null;
            int sequence;
            try
            {
                candidate = RebuildGame(((SeededRandomSource)Game.RandomSource).Seed);
                sequence = Replay(candidate, _steps, end, importing: false);
                if (BattlePoint.Read(candidate) != _steps[end].Before)
                    throw new InvalidOperationException("重放结果与原行动窗口不符");
            }
            catch (Exception e)
            {
                if (candidate != null) ReleaseGame(candidate);
                global::Godot.GD.PrintErr($"[Undo] {e}");
                return "无法重建本次结算，已保留当前对局。";
            }

            BeforeRewind?.Invoke();
            var old = Game;
            DetachGame();
            Game = candidate;
            _steps.RemoveRange(end, _steps.Count - end);
            _lastCheckpoint = _steps.FindLastIndex(s => s.Before.HasValue);
            _choiceSequence = sequence;
            _timeline++;
            foreach (var stream in _snapStreams.Values) stream.Reset();
            ReleaseGame(old);
            StartServing();
            AfterRewind?.Invoke();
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
                        var result = sandbox._hub.HandleIntent(null, step.Seat, IntentSerializer.SerializeIntent(action));
                        accepted = IntentSerializer.DeserializeResult(result)?.Success == true;
                    }
                    else
                    {
                        var input = sandbox._gateway;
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
            _lastCheckpoint = _steps.FindLastIndex(s => s.Before.HasValue);
        }

        internal BattleSave ExportLocalSave()
        {
            if (!CanExport)
                throw new InvalidOperationException("请在调度结束、完成所有待选项后存档。");
            return new BattleSave
            {
                Version = BattleSave.CurrentVersion,
                Seed = ((SeededRandomSource)Game.RandomSource).Seed,
                Deck1 = Game.P1DeckOverride, Deck2 = Game.P2DeckOverride,
                Steps = _steps.ToList(), State = BattleSave.Fingerprint(Game),
            };
        }
    }
}
