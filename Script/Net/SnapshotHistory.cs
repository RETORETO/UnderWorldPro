using System;
using System.Collections.Generic;

namespace Script.Net
{
    public sealed record HistorySuffix(int Count, long LastSeq);

    // One filtered seat per stream. Keep independent values so edits to previously
    // published events (including private results) force a complete replacement.
    internal sealed class SnapshotHistory
    {
        private sealed record Baseline(string PublicHistoryMatchId, List<PublicHistoryEvent> PublicHistory,
            List<PublicZoneMoveSnap> PublicZoneMoves, List<CovertShuffleSnap> CovertShuffles,
            List<DeckRepositionSnap> DeckRepositions);

        private Baseline _previous;
        internal void Reset() => _previous = null;

        internal void Capture(GameSnapshot view)
        {
            _previous = new Baseline(view.PublicHistoryMatchId,
                view.PublicHistory?.ConvertAll(x => x?.CopyForLocal()),
                view.PublicZoneMoves?.ConvertAll(x => x?.CopyForLocal()),
                view.CovertShuffles?.ConvertAll(x => x?.CopyForLocal()),
                view.DeckRepositions?.ConvertAll(x => x?.CopyForLocal()));
        }

        internal void Encode(SnapshotDelta delta)
        {
            var view = delta.Snap;
            if (_previous != null && _previous.PublicHistoryMatchId == view.PublicHistoryMatchId &&
                _previous.PublicHistory != null && view.PublicHistory != null &&
                _previous.PublicZoneMoves != null && view.PublicZoneMoves != null &&
                _previous.CovertShuffles != null && view.CovertShuffles != null &&
                _previous.DeckRepositions != null && view.DeckRepositions != null)
            {
                var tail = delta.Snap = view.ShallowCopy();
                delta.History = Trim(_previous.PublicHistory, ref tail.PublicHistory, x => x.Seq, SameHistory);
                delta.Moves = Trim(_previous.PublicZoneMoves, ref tail.PublicZoneMoves, x => x.Seq,
                    (a, b) => a.CardUid == b.CardUid && a.Zone == b.Zone && a.Seat == b.Seat && a.AreaUid == b.AreaUid);
                delta.Shuffles = Trim(_previous.CovertShuffles, ref tail.CovertShuffles, x => x.Seq,
                    (a, b) => a.AreaUid == b.AreaUid && a.ControllerId == b.ControllerId && a.Count == b.Count);
                delta.Repositions = Trim(_previous.DeckRepositions, ref tail.DeckRepositions, x => x.Seq,
                    (a, b) => a.Seat == b.Seat && a.ToTop == b.ToTop);
                // Reuse our own frozen entries. Only new or corrected entries need copying.
                Advance(_previous.PublicHistory, tail.PublicHistory, delta.History, x => x.CopyForLocal());
                Advance(_previous.PublicZoneMoves, tail.PublicZoneMoves, delta.Moves, x => x.CopyForLocal());
                Advance(_previous.CovertShuffles, tail.CovertShuffles, delta.Shuffles, x => x.CopyForLocal());
                Advance(_previous.DeckRepositions, tail.DeckRepositions, delta.Repositions, x => x.CopyForLocal());
            }
            else Capture(view);
        }

        private static void Advance<T>(List<T> previous, List<T> tail, HistorySuffix keep, Func<T, T> copy)
            where T : class
        {
            previous.RemoveRange(0, previous.Count - (keep?.Count ?? 0));
            foreach (var entry in tail) previous.Add(entry == null ? null : copy(entry));
        }

        private static bool SameHistory(PublicHistoryEvent a, PublicHistoryEvent b) =>
            a.Turn == b.Turn && a.Phase == b.Phase && a.CombatArea == b.CombatArea && a.Seat == b.Seat &&
            a.Kind == b.Kind && a.PublicName == b.PublicName && a.PublicTemplateUid == b.PublicTemplateUid &&
            a.PublicEffectId == b.PublicEffectId && a.TargetPlayerId == b.TargetPlayerId &&
            a.EffectText == b.EffectText && a.TargetText == b.TargetText && a.Outcome == b.Outcome &&
            a.ActionSeq == b.ActionSeq && a.RevealSeq == b.RevealSeq && a.Points == b.Points &&
            a.ActionKind == b.ActionKind && a.ActionText == b.ActionText && a.ResultText == b.ResultText &&
            a.PaidMana == b.PaidMana && a.CostText == b.CostText && a.SettlementOrder == b.SettlementOrder &&
            a.FaceDown == b.FaceDown && a.ViewerSeat == b.ViewerSeat &&
            a.ViewerName == b.ViewerName && a.ViewerResult == b.ViewerResult;

        private static HistorySuffix Trim<T>(List<T> previous, ref List<T> next,
            Func<T, long> seq, Func<T, T, bool> same) where T : class
        {
            if (previous == null || next == null || next.Count == 0 || next[0] == null) return null;
            int start = 0;
            while (start < previous.Count && previous[start] != null && seq(previous[start]) < seq(next[0])) start++;
            int count = previous.Count - start;
            if (count == 0 || count > next.Count) return null;
            for (int i = 0; i < next.Count; i++)
            {
                var item = next[i];
                if (item == null || (i > 0 && seq(item) <= seq(next[i - 1]))) return null;
                if (i >= count) continue;
                var old = previous[start + i];
                if (old == null || seq(old) != seq(item) || !same(old, item)) return null;
            }
            next = next.GetRange(count, next.Count - count);
            return new HistorySuffix(count, seq(previous[^1]));
        }

        internal static bool Restore(GameSnapshot previous, SnapshotDelta delta)
        {
            var snap = delta.Snap;
            if (delta.History == null && delta.Moves == null && delta.Shuffles == null && delta.Repositions == null)
                return true;
            return previous.PublicHistoryMatchId == snap.PublicHistoryMatchId &&
                Join(previous.PublicHistory, ref snap.PublicHistory, delta.History, x => x.Seq) &&
                Join(previous.PublicZoneMoves, ref snap.PublicZoneMoves, delta.Moves, x => x.Seq) &&
                Join(previous.CovertShuffles, ref snap.CovertShuffles, delta.Shuffles, x => x.Seq) &&
                Join(previous.DeckRepositions, ref snap.DeckRepositions, delta.Repositions, x => x.Seq);
        }

        private static bool Join<T>(List<T> previous, ref List<T> tail, HistorySuffix keep,
            Func<T, long> seq) where T : class
        {
            if (keep == null) return true;
            if (previous == null || tail == null || keep.Count <= 0 || keep.Count > previous.Count ||
                previous[^1] == null || seq(previous[^1]) != keep.LastSeq) return false;
            long last = keep.LastSeq;
            foreach (var item in tail)
            {
                if (item == null || seq(item) <= last) return false;
                last = seq(item);
            }
            var result = previous.GetRange(previous.Count - keep.Count, keep.Count);
            result.AddRange(tail);
            tail = result;
            return true;
        }
    }
}
