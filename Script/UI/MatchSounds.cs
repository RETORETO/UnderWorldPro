using System.Collections.Generic;
using Script.Enums;
using Script.Net;
using Step = TurnManager.TurnPhase;

namespace Script.UI
{
    internal sealed class MatchSounds
    {
        private readonly Dictionary<int, ZoneCardRef> _previous = new();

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
        internal string Choose(GameSnapshot before, GameSnapshot after, bool bannerOnly = false)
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
            if (after.PublicHistory is { Count: > 0 } events && events[^1].Seq > last)
                for (int i = events.Count - 1; i >= 0 && events[i].Seq > last; i--)
                    if (events[i].Kind == PublicHistoryKind.Mulligan) return GameSfx.Shuffle;

            var phase = MajorPhase(after.CurrentPhase);
            if (phase != Step.Mulligan && (after.TurnCount > before.TurnCount || phase != MajorPhase(before.CurrentPhase)))
                return GameSfx.Phase;

            // StableId survives face-down transitions. Ignore layout changes and stack cleanup.
            _previous.Clear();
            foreach (var c in before.Zones)
                if (c.StableId > 0) _previous[c.StableId] = c;
            bool moved = false;
            foreach (var c in after.Zones)
            {
                if (!_previous.TryGetValue(c.StableId, out var from)) continue;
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
            return moved ? GameSfx.Move : null;
        }
    }
}
