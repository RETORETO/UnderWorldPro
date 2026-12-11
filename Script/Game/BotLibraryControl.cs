using System;
using System.Collections.Generic;
using System.Linq;
using Script.Game.Entities;

namespace Script.Game
{
    internal enum BotLibraryPurpose { Draw, Investigation, Duel, Search, Placement, Seal, Graveyard }

    internal readonly record struct BotLibraryRequest(BotLibraryPurpose Purpose, CardInstance Host = null,
        int Count = 1, Func<CardInstance, int> DuelPoints = null, int OwnDuelPoints = 0, int OpposingDuelPoints = 0,
        int AdditionalCopies = 0, string AreaUid = null, bool CovertPlacement = false, int KeepBeforeMill = 0, bool FromBottom = false);

    /// <summary>Match-owned hard BOT deck policy. Cards whose positions were exposed stay in place.</summary>
    internal sealed class BotLibraryControl
    {
        private readonly Func<CardInstance, BotLibraryRequest, double>[] _score = new Func<CardInstance, BotLibraryRequest, double>[3];
        private readonly Func<bool>[] _enabled = new Func<bool>[3];
        private readonly HashSet<CardInstance>[] _known = { null, new(), new() };
        private readonly int[] _reorders = new int[3];

        internal void Configure(int seat, Func<CardInstance, BotLibraryPurpose, double> score, Func<bool> enabled = null)
            => ConfigureContext(seat, (card, request) => score(card, request.Purpose), enabled);

        internal void ConfigureContext(int seat, Func<CardInstance, BotLibraryRequest, double> score, Func<bool> enabled = null)
        {
            _score[seat] = score;
            _enabled[seat] = enabled;
        }

        internal bool CanReorder(int seat) => _score[seat] != null;
        internal int Reorders(int seat) => _reorders[seat];
        internal bool IsObserved(int seat, CardInstance card) => _known[seat].Contains(card);
        internal void Observe(int seat, CardInstance card) => _known[seat].Add(card);
        internal void Observe(int seat, IEnumerable<CardInstance> cards) => _known[seat].UnionWith(cards);
        internal void Forget(CardInstance card)
        {
            _known[1].Remove(card);
            _known[2].Remove(card);
        }
        internal void Shuffled(int seat) => _known[seat].Clear();

        internal void Prepare(int seat, List<CardInstance> deck, BotLibraryPurpose purpose, bool bottom = false,
            Func<CardInstance, bool> eligible = null)
            => Prepare(seat, deck, new BotLibraryRequest(purpose), bottom, eligible);

        internal void Prepare(int seat, List<CardInstance> deck, BotLibraryRequest request, bool bottom = false,
            Func<CardInstance, bool> eligible = null)
        {
            var score = _score[seat];
            if (score == null || _enabled[seat]?.Invoke() == false || deck.Count < 2 || request.Count <= 1 &&
                (bottom ? _known[seat].Contains(deck[^1]) : request.Purpose == BotLibraryPurpose.Draw && _known[seat].Contains(deck[0]))) return;
            var positions = Enumerable.Range(0, deck.Count).Where(i => !_known[seat].Contains(deck[i])).ToArray();
            if (positions.Length < 2) return;
            var pool = positions.Select(i => deck[i]).ToArray();
            if (!bottom && request.KeepBeforeMill > 0)
            {
                if (PrepareSearchWithGraveyardRemainder(seat, deck, request, eligible, score, positions, pool))
                    _reorders[seat]++;
                return;
            }
            var ranks = new Dictionary<CardInstance, int>();
            if (request.Count > 1 && request.Purpose is BotLibraryPurpose.Draw or BotLibraryPurpose.Investigation)
            {
                var segment = bottom ? deck.TakeLast(request.Count) : deck.Take(request.Count);
                var fixedCopies = segment.Where(card => _known[seat].Contains(card) && card.PlayerTemplate?.UID != null)
                    .ToLookup(card => card.PlayerTemplate.UID);
                foreach (var group in pool.Where(card => card.PlayerTemplate?.UID != null).GroupBy(card => card.PlayerTemplate.UID))
                {
                    int rank = fixedCopies[group.Key].Count();
                    foreach (var card in group.OrderBy(card => card.UID, StringComparer.Ordinal)) ranks.Add(card, rank++);
                }
            }
            var candidates = pool.OrderByDescending(card => eligible?.Invoke(card) ?? true)
                .ThenByDescending(card => score(card, request with { AdditionalCopies = ranks.GetValueOrDefault(card), FromBottom = bottom })).ToArray();
            bool changed = false;
            for (int i = 0; i < positions.Length; i++)
            {
                var candidate = candidates[bottom ? positions.Length - 1 - i : i];
                changed |= !ReferenceEquals(deck[positions[i]], candidate);
                deck[positions[i]] = candidate;
            }
            if (changed) _reorders[seat]++;
        }

        private bool PrepareSearchWithGraveyardRemainder(int seat, List<CardInstance> deck, BotLibraryRequest request,
            Func<CardInstance, bool> eligible, Func<CardInstance, BotLibraryRequest, double> score,
            int[] positions, CardInstance[] pool)
        {
            int available = positions.Count(index => index < request.Count);
            if (available == 0) return false;
            var pinned = deck.Take(request.Count).Where(card => _known[seat].Contains(card));
            var keep = pinned.Concat(pool).Where(card => eligible?.Invoke(card) != false)
                .OrderByDescending(card => score(card, request)).Take(Math.Min(request.KeepBeforeMill, available +
                    pinned.Count(card => eligible?.Invoke(card) != false)))
                .Where(card => !_known[seat].Contains(card)).Take(available).ToArray();
            var kept = keep.ToHashSet();
            var graveRequest = request with { Purpose = BotLibraryPurpose.Graveyard, Count = Math.Max(1, request.Count - request.KeepBeforeMill) };
            var mill = pool.Where(card => !kept.Contains(card))
                .OrderByDescending(card => score(card, graveRequest)).Take(available - keep.Length).ToArray();
            var moved = keep.Concat(mill).ToHashSet();
            var ordered = keep.Concat(mill).Concat(pool.Where(card => !moved.Contains(card))).ToArray();
            bool changed = false;
            for (int i = 0; i < positions.Length; i++)
            {
                changed |= !ReferenceEquals(deck[positions[i]], ordered[i]);
                deck[positions[i]] = ordered[i];
            }
            return changed;
        }
    }
}
