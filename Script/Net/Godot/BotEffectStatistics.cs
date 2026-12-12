using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Game.Entities;
using Script.IO;

namespace Script.Net.Godot
{
    /// <summary>
    /// 只在权威局内订阅。Triggered 是派发给触发阶段的数量，包含之后放弃的选项。
    /// Completed 只代表堆叠条目的结算结果，动作派发也不代表动作一定达到了卡文预期。
    /// </summary>
    internal sealed class BotEffectStatistics : IDisposable
    {
        internal sealed record ActionCount(string EffectId, string Verb, int Dispatched);
        internal sealed record ModeCount(string Indices, int Enqueued);
        internal sealed record EffectCount(int Seat, string TemplateUid, string EffectId, string EntryKind,
            int Triggered, int Enqueued, int Suspended, int Completed, int Skipped, int Incomplete,
            int Terminated, int Cleared, ModeCount[] Modes, ActionCount[] Actions)
        {
            public int Pending => Enqueued - Completed - Skipped - Incomplete - Terminated - Cleared;
        }

        private readonly record struct Key(int Seat, string TemplateUid, string EffectId, string EntryKind);
        private sealed class Counter
        {
            internal int Triggered, Enqueued, Suspended, Completed, Skipped, Incomplete, Terminated, Cleared;
            internal readonly Dictionary<string, int> Modes = new(StringComparer.Ordinal);
            internal readonly Dictionary<(string EffectId, ActionVerb Verb), int> Actions = new();
        }

        private readonly GameInitializer _game;
        private readonly Dictionary<Key, Counter> _counts = new();
        // 只持有未收尾条目的引用。结算挂起、多次询问以及同步续算共用一次入栈。
        private readonly Dictionary<StackEntry, Counter> _pending = new();

        internal BotEffectStatistics(GameInitializer game)
        {
            _game = game;
            game.TurnManager.OnTriggerDispatched += Trigger;
            game.StackManager.OnEntryPushed += Push;
            game.StackManager.OnEntryRemoved += Remove;
            game.StackManager.OnEntriesCleared += Clear;
            game.TurnManager.OnStackEntrySuspended += Suspend;
            game.TurnManager.OnStackEntryFinished += Finish;
            game.EffectEngine.OnActionDispatched += Dispatch;
        }

        private Counter Count(int seat, CardInstance source, string effectId, string kind)
        {
            var key = new Key(seat, source?.Template?.UID ?? source?.BaseTemplate?.UID ?? "", effectId ?? "", kind);
            if (!_counts.TryGetValue(key, out var count)) _counts.Add(key, count = new Counter());
            return count;
        }

        private void Trigger(int seat, StackEffectInstance trigger)
        {
            Count(seat, trigger.Source, trigger.EffectDataRef?.EffectId, nameof(ResolveKind.Trigger)).Triggered++;
        }

        internal static string EffectId(StackEntry entry, CardInstance source)
        {
            var id = entry.EffectDataEffect?.EffectId ?? entry.StackEffect?.EffectDataRef?.EffectId;
            if (id != null || entry.Kind is not (ResolveKind.EventToGraveyard or ResolveKind.SpellCopyEffect)
                || source?.PlayerTemplate?.EffectDataList == null) return id;
            // 事务以整张入栈。多条效果共用一次收尾，逐条动作另按实际 EffectId 记录。
            foreach (var effect in source.PlayerTemplate.EffectDataList)
            {
                if (effect?.Timing != EffectTiming.OnSorceryCast) continue;
                if (id != null) return null;
                id = effect.EffectId;
            }
            return id;
        }

        private void Push(StackEntry entry)
        {
            var uid = entry.SourceCardUid ?? entry.WonAreaUid;
            var source = entry.SourceCard ?? entry.StackEffect?.Source
                ?? (string.IsNullOrEmpty(uid) ? null : _game.CardManager.GetInstance(uid));
            int seat = entry.Kind == ResolveKind.AreaWon ? entry.WinnerId : entry.ControllerId;
            var count = Count(seat, source, EffectId(entry, source), entry.FromActivation ? "Activation" : entry.Kind.ToString());
            _pending[entry] = count;
            count.Enqueued++;
            var modes = ModeIndices(entry);
            if (modes != null) count.Modes[modes] = count.Modes.GetValueOrDefault(modes) + 1;
        }

        internal static string ModeIndices(StackEntry entry)
        {
            string modes = null;
            if (entry.ModePicks is { Count: > 0 })
                modes = string.Join(",", entry.ModePicks.Select(pick => WebSafeText.Int(pick?.ModeIndex ?? -1)));
            else if (entry.OrderedActivationModes is { Count: > 0 } && entry.EffectDataEffect?.Modes is { } choices)
                modes = string.Join(",", entry.OrderedActivationModes.Select(mode => WebSafeText.Int(choices.IndexOf(mode))));
            else if (entry.ModeIndex >= 0) modes = WebSafeText.Int(entry.ModeIndex);
            return modes;
        }

        private void Dispatch(EffectData effect, ActionVerb verb)
        {
            if (_game.StackManager.Resolving is not { } entry || !_pending.TryGetValue(entry, out var count)) return;
            var key = (effect?.EffectId ?? "", verb);
            count.Actions[key] = count.Actions.GetValueOrDefault(key) + 1;
        }

        private void Suspend(StackEntry entry)
        {
            if (_pending.TryGetValue(entry, out var count)) count.Suspended++;
        }

        private void Finish(StackEntry entry)
        {
            if (!_pending.Remove(entry, out var count)) return;
            switch (entry.HistoryOutcome)
            {
                case PublicHistoryOutcome.Succeeded: count.Completed++; break;
                case PublicHistoryOutcome.Skipped: count.Skipped++; break;
                default: count.Incomplete++; break;
            }
        }

        private void Remove(StackEntry entry)
        {
            if (_pending.Remove(entry, out var count)) count.Terminated++;
        }

        private void Clear()
        {
            foreach (var count in _pending.Values) count.Cleared++;
            _pending.Clear();
        }

        internal EffectCount[] Snapshot() => _counts.OrderBy(pair => pair.Key.Seat)
            .ThenBy(pair => pair.Key.TemplateUid, StringComparer.Ordinal)
            .ThenBy(pair => pair.Key.EffectId, StringComparer.Ordinal)
            .ThenBy(pair => pair.Key.EntryKind, StringComparer.Ordinal)
            .Select(pair =>
            {
                var (key, c) = pair;
                return new EffectCount(key.Seat, key.TemplateUid, key.EffectId, key.EntryKind, c.Triggered,
                    c.Enqueued, c.Suspended, c.Completed, c.Skipped, c.Incomplete, c.Terminated, c.Cleared,
                    c.Modes.OrderBy(m => m.Key, StringComparer.Ordinal).Select(m => new ModeCount(m.Key, m.Value)).ToArray(),
                    c.Actions.OrderBy(a => a.Key.EffectId, StringComparer.Ordinal).ThenBy(a => a.Key.Verb)
                        .Select(a => new ActionCount(a.Key.EffectId, a.Key.Verb.ToString(), a.Value)).ToArray());
            }).ToArray();

        public void Dispose()
        {
            _game.TurnManager.OnTriggerDispatched -= Trigger;
            _game.StackManager.OnEntryPushed -= Push;
            _game.StackManager.OnEntryRemoved -= Remove;
            _game.StackManager.OnEntriesCleared -= Clear;
            _game.TurnManager.OnStackEntrySuspended -= Suspend;
            _game.TurnManager.OnStackEntryFinished -= Finish;
            _game.EffectEngine.OnActionDispatched -= Dispatch;
            _pending.Clear();
        }
    }
}
