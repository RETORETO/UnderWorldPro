using System.Collections.Generic;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;
using Step = TurnManager.TurnPhase;

namespace Script.UI
{
    internal sealed class MatchSounds
    {
        private readonly Dictionary<int, ZoneCardRef> _previous = new();
        private readonly Dictionary<StackEffectKey, int> _previousEffects = new();

        private readonly record struct StackEffectKey(int Owner, int Kind, int StableId, string Source,
            string Effect, int? Mode);

        private static bool IsEffectEntry(StackEntrySnap e) =>
            e is { IsCard: false, Resolving: false }
            && (ResolveKind)e.Kind is ResolveKind.Trigger or ResolveKind.SpellCopyEffect;

        private static bool IsAnyEffectEntry(StackEntrySnap e) =>
            e is { IsCard: false }
            && (ResolveKind)e.Kind is ResolveKind.Trigger or ResolveKind.SpellCopyEffect;

        private static StackEffectKey EffectKey(StackEntrySnap e)
        {
            int stable = e.SourceStableId > 0 ? e.SourceStableId : 0;
            return new StackEffectKey(e.OwnerId, e.Kind, stable, stable == 0 ? e.SourceUid : null,
                e.EffectId ?? e.EffectText, e.SelectedModeIndex);
        }

        private bool HasNewStackEffect(IReadOnlyList<StackEntrySnap> before, IReadOnlyList<StackEntrySnap> after)
        {
            if (after == null || after.Count == 0) return false;
            bool anyAfter = false;
            for (int i = 0; i < after.Count; i++)
                if (IsEffectEntry(after[i])) { anyAfter = true; break; }
            if (!anyAfter) return false;

            _previousEffects.Clear();
            if (before != null)
            {
                for (int i = 0; i < before.Count; i++)
                {
                    var e = before[i];
                    if (!IsEffectEntry(e)) continue;
                    var key = EffectKey(e);
                    _previousEffects[key] = _previousEffects.GetValueOrDefault(key) + 1;
                }
            }
            bool added = false;
            for (int i = 0; i < after.Count; i++)
            {
                var e = after[i];
                if (!IsEffectEntry(e)) continue;
                var key = EffectKey(e);
                if (_previousEffects.TryGetValue(key, out int count) && count > 0)
                    _previousEffects[key] = count - 1;
                else
                {
                    added = true;
                    break;
                }
            }
            _previousEffects.Clear();
            return added;
        }

        private bool HasResolvedStackEffect(IReadOnlyList<StackEntrySnap> before, IReadOnlyList<StackEntrySnap> after)
        {
            if (before == null || before.Count == 0) return false;
            bool anyBefore = false;
            for (int i = 0; i < before.Count; i++)
                if (IsAnyEffectEntry(before[i])) { anyBefore = true; break; }
            if (!anyBefore) return false;

            _previousEffects.Clear();
            if (after != null)
            {
                for (int i = 0; i < after.Count; i++)
                {
                    var e = after[i];
                    if (!IsAnyEffectEntry(e)) continue;
                    var key = EffectKey(e);
                    _previousEffects[key] = _previousEffects.GetValueOrDefault(key) + 1;
                }
            }
            bool resolved = false;
            for (int i = 0; i < before.Count; i++)
            {
                var e = before[i];
                if (!IsAnyEffectEntry(e)) continue;
                var key = EffectKey(e);
                if (_previousEffects.TryGetValue(key, out int count) && count > 0)
                    _previousEffects[key] = count - 1;
                else
                {
                    resolved = true;
                    break;
                }
            }
            _previousEffects.Clear();
            return resolved;
        }

        // Substeps, seat changes and individual districts share their parent phase.
        private static Step MajorPhase(int step) => (Step)step switch
        {
            Step.StartReset or Step.StartPrepare or Step.StartDraw => Step.StartReset,
            Step.ActionFirst or Step.ActionSecond => Step.ActionFirst,
            Step.PreCombat or Step.CombatInvestigation or Step.CombatStrength or Step.CombatPower => Step.PreCombat,
            Step.EndCleanup or Step.EndRecover or Step.EndPassTurn => Step.EndCleanup,
            _ => Step.Mulligan
        };

        // One cue per displayed batch. Never replay the baseline on reconnect or seat change.
        internal string Choose(GameSnapshot before, GameSnapshot after, bool bannerOnly = false, bool includePhase = true)
        {
            if (before == null || after == null || before.PublicHistoryMatchId != after.PublicHistoryMatchId
                || after.Players.Exists(p => p.IsGameOver)) return null;

            // 横幅在快照入队前触发，子阶段和地区切换也会各自显示一次。
            // 洗牌等音效由出队路径独立处理。
            if (bannerOnly)
                return (before.TurnCount, before.CurrentPhase, before.CombatAreaNo)
                    != (after.TurnCount, after.CurrentPhase, after.CombatAreaNo) ? GameSfx.Phase : null;

            if (after.DeckShuffleSeq > before.DeckShuffleSeq ||
                (after.CovertShuffles is { Count: > 0 } shuffles &&
                 shuffles[^1].Seq > (before.CovertShuffles is { Count: > 0 } old ? old[^1].Seq : 0)))
                return GameSfx.Shuffle;

            // Clients can also join an older server that only announces opening mulligans.
            long last = before.PublicHistory is { Count: > 0 } h ? h[^1].Seq : 0;
            bool effectAdded = false;
            bool effectResolved = false;
            bool effectCanceled = false;
            if (after.PublicHistory is { Count: > 0 } events && events[^1].Seq > last)
            {
                for (int i = events.Count - 1; i >= 0 && events[i].Seq > last; i--)
                {
                    var ev = events[i];
                    if (ev.Kind == PublicHistoryKind.Mulligan) return GameSfx.Shuffle;
                    if (ev.Kind is PublicHistoryKind.Trigger or PublicHistoryKind.Activate)
                        effectAdded = true;
                    else if (ev.Kind == PublicHistoryKind.Resolved
                        && ev.ActionKind is PublicHistoryKind.Trigger or PublicHistoryKind.Activate)
                        effectResolved = true;
                    else if (ev.Kind is PublicHistoryKind.Terminated or PublicHistoryKind.TargetLost)
                        effectCanceled = true;
                }
            }

            if (includePhase)
            {
                var phase = MajorPhase(after.CurrentPhase);
                if (phase != Step.Mulligan && (after.TurnCount > before.TurnCount || phase != MajorPhase(before.CurrentPhase)))
                    return GameSfx.Phase;
            }

            if (effectAdded || HasNewStackEffect(before.Stack, after.Stack))
                return GameSfx.StackAdd;

            if (effectResolved || (!effectCanceled && HasResolvedStackEffect(before.Stack, after.Stack)))
                return GameSfx.StackResolve;

            // StableId survives face-down transitions. Ignore layout changes and stack cleanup.
            _previous.Clear();
            foreach (var c in before.Zones)
                if (c.StableId > 0) _previous[c.StableId] = c;
            bool moved = false;
            bool drew = false;
            foreach (var c in after.Zones)
            {
                if (!_previous.TryGetValue(c.StableId, out var from)) continue;
                if (from.Zone == CardZone.Deck && c.Zone == CardZone.Hand)
                {
                    drew = true;
                    continue;
                }
                if ((from.Zone != c.Zone && from.Zone != CardZone.Stack)
                    || (from.Zone == CardZone.AreaZone && c.Zone == CardZone.AreaZone &&
                        (from.ZoneDetailId != c.ZoneDetailId || from.IsCovert != c.IsCovert)))
                {
                    moved = true;
                    break;
                }
            }
            _previous.Clear();
            if (!moved && before.AreaCards.Count > 0)
                moved = after.AreaCards.Exists(c => !before.AreaCards.Exists(oldArea => oldArea.Uid == c.Uid));
            return moved ? GameSfx.Move : drew ? GameSfx.Draw : null;
        }
    }
}
