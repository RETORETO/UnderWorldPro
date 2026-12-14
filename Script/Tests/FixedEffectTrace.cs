using System;
using System.Collections.Generic;
using Script.Data.Effects;
using Script.Game.Entities;
using Script.Manager;
using Script.Net.Godot;

namespace Script.Tests
{
    // 仅在固定套件显式开启时记录。条目按对象引用关联，不跨对局或跨入栈实例拼接动作。
    public sealed class FixedEffectTrace
    {
        internal static bool Enabled { get; set; }
        public string Template { get; init; }
        public string Source { get; init; }
        public string Effect { get; init; }
        public string Timing { get; init; }
        public string Event { get; init; }
        public string EventCard { get; init; }
        public string ContextCard { get; init; }
        public string Core { get; init; }
        public string DeathCard { get; init; }
        public string DeathZone { get; init; }
        public string DeathArea { get; init; }
        public int? DeathVersion { get; init; }
        public int? DeathAtDispatch { get; set; }
        public int? SourceAtDispatch { get; set; }
        public string ZoneAtDispatch { get; set; }
        public string Origin { get; init; }
        public int GateVersion { get; init; }
        public int EnqueuedVersion { get; init; }
        public string Zone { get; init; }
        public string Modes { get; init; }
        public string Kind { get; init; }
        public int Seat { get; init; }
        public string Outcome { get; set; }
        public List<string> Verbs { get; } = new();
        public List<EffectStepFact> Decisions { get; } = new();

        // 一些老固定用例只收集事件或直接执行效果，分别记账，绝不冒充成功入栈结算。
        internal static void Collected(StackEffectInstance entry, List<FixedEffectTrace> traces)
        {
            traces.Add(new FixedEffectTrace
            {
                Kind = "Collected", Effect = entry.EffectDataRef?.EffectId, Template = entry.Source?.Template?.UID,
                Timing = entry.EffectDataRef?.Timing.ToString(), Event = entry.GateEvent, EventCard = entry.GateEventCardUid,
                Seat = entry.ControllerId, Source = entry.Source?.UID, Zone = entry.Source?.CurrentZone.ToString(),
                Origin = entry.GateOrigin, GateVersion = entry.GateSourceVersion,
            });
        }

        private sealed class Restore : IDisposable
        {
            private readonly Action _restore;
            public Restore(Action restore) => _restore = restore;
            public void Dispose() => _restore();
        }

        internal static void Watch(GameInitializer game, List<FixedEffectTrace> traces)
        {
            var pending = new Dictionary<StackEntry, FixedEffectTrace>();
            FixedEffectTrace direct = null;
#if DEBUG
            game.EffectEngine.ObserveFixtureCall = (data, source) =>
            {
                if (game.StackManager.Resolving != null || data?.EffectId == null || source?.Template == null) return null;
                var outer = direct;
                direct = new FixedEffectTrace
                {
                    Kind = "Direct", Source = source.UID, Template = source.Template.UID, Effect = data.EffectId,
                    Seat = source.ControllerId, Zone = source.CurrentZone.ToString(), Timing = data.Timing.ToString(),
                };
                traces.Add(direct);
                return new Restore(() => direct = outer);
            };
#endif
            game.StackManager.OnEntryPushed += entry =>
            {
                var trigger = entry.StackEffect;
                var source = entry.SourceCard ?? trigger?.Source;
                if (source?.Template == null) return;
                var id = BotEffectStatistics.EffectId(entry, source);
                if (string.IsNullOrEmpty(id)) return;
                var row = new FixedEffectTrace
                {
                    Template = source.Template.UID, Source = source.UID, Effect = id, Kind = entry.Kind.ToString(),
                    Seat = entry.ControllerId, Timing = (entry.EffectDataEffect ?? trigger?.EffectDataRef)?.Timing.ToString(),
                    Event = trigger?.GateEvent, EventCard = trigger?.GateEventCardUid,
                    ContextCard = trigger?.TargetCardUid,
                    Core = entry.ControllerId is 1 or 2
                        ? game.ZoneManager.GetCoreCharacterInPlay(entry.ControllerId)?.Template?.UID : null,
                    DeathCard = trigger?.DeathVersion?.CardUid, DeathZone = trigger?.DeathVersion?.OriginZone.ToString(),
                    DeathArea = trigger?.DeathVersion?.AreaUid, DeathVersion = trigger?.DeathVersion?.VersionId,
                    Origin = trigger?.GateOrigin ?? entry.ActivationOrigin,
                    GateVersion = trigger?.GateSourceVersion ?? -1, EnqueuedVersion = source.VersionId,
                    Zone = source.CurrentZone.ToString(), Modes = BotEffectStatistics.ModeIndices(entry),
                };
                traces.Add(row);
                pending[entry] = row;
            };
            game.EffectEngine.OnStepObserved += step =>
            {
                if (game.StackManager.Resolving is { } e && pending.TryGetValue(e, out var row))
                {
                    if (row.SourceAtDispatch == null && step.Reason == "Dispatch" && step.Effect == row.Effect)
                    {
                        var source = e.SourceCard ?? e.StackEffect?.Source;
                        row.SourceAtDispatch = source?.VersionId;
                        row.ZoneAtDispatch = source?.CurrentZone.ToString();
                        row.DeathAtDispatch = e.StackEffect?.DeathVersion?.VersionId;
                    }
                    row.Decisions.Add(step);
                }
                else if (direct != null && direct.Effect == step.Effect)
                    direct.Decisions.Add(step);
            };
            game.EffectEngine.OnActionDispatched += (effect, verb) =>
            {
                if (game.StackManager.Resolving is { } e && pending.TryGetValue(e, out var row)
                    && effect?.EffectId == row.Effect) row.Verbs.Add(verb.ToString());
                else if (direct != null && direct.Effect == effect?.EffectId)
                    direct.Verbs.Add(verb.ToString());
            };
            game.TurnManager.OnStackEntryFinished += entry =>
            {
                if (pending.Remove(entry, out var row)) row.Outcome = entry.HistoryOutcome.ToString();
            };
            game.StackManager.OnEntryRemoved += entry =>
            {
                if (pending.Remove(entry, out var row)) row.Outcome = "Terminated";
            };
        }
    }
}
