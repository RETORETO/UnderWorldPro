using System;
using System.Collections.Generic;
using System.Linq;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;

namespace Script.Tests
{
    internal sealed class BotEngineAudit : IDisposable
    {
        private static readonly HashSet<string> Tracked = new(StringComparer.Ordinal)
        {
            "BQ030", "JC034", "BQ039", "BQ031", "BQ036", "WM066", "JZ064", "JZ066",
            "BQ005", "BQ034", "BQ059", "BQ081", "BQ082", "BQ087", "CQ010", "JC133", "JC130", "BQ074", "WM004", "WM095", "WM063", "JC100", "XQ041", "WM058", "BH003", "BH009", "TK008", "XG001", "BH024",
        };

        internal sealed record Event(int Turn, string Phase, int Slot, string Kind, string SourceCode, string SourceUid,
            int Controller, string EffectId, string Choice, string SubjectUid, string From, string To,
            int[] DrawnToHand = null, int[] LeftHand = null, int Nightmares = 0,
            string[] TargetUids = null, int? PaidMana = null);
        internal sealed record InPlay(string Uid, string Code, string Area, bool Hidden, bool Tapped, string AttachedTo);
        internal sealed record Seat(int Player, int Deck, int Mana, int Assets, string[] Hand, InPlay[] Field, int BloodAssets, int RedAssets, int YellowAssets);
        internal sealed record Sample(int Turn, string Phase, int Slot, int Priority, Seat[] Players, string ObservedAt);
        internal sealed class SeatMetrics
        {
            public int CardsToHandFromDeck { get; set; }
            public int InvestigationWins { get; set; }
            public int ZeroManaSpells { get; set; }
            public Dictionary<int, int> SpellsByTurn { get; } = new();
            public List<int> SilverRevealTurns { get; } = new();
        }
        internal sealed record Before(int Turn, TurnManager.TurnPhase Phase, int Slot, ChoiceRequest Choice,
            StackEntry Resolving, CardInstance Source, HashSet<string>[] Hands, HashSet<string> Deck, HashSet<string> Nightmares);

        private readonly GameInitializer _game;
        private readonly HashSet<StackEntry> _observed = new();
        private readonly HashSet<StackEntry> _observedPlays = new();
        private readonly Dictionary<string, (CardZone Zone, int Version, bool Covert)> _locations = new();
        internal List<Event> Events { get; } = new();
        internal List<Sample> Samples { get; } = new();
        internal SeatMetrics[] Metrics { get; } = new SeatMetrics[] { new(), new() };

        internal BotEngineAudit(GameInitializer game)
        {
            _game = game;
            foreach (var card in _game.CardManager.GetAllInstances().Where(c => Tracked.Contains(Code(c))))
                _locations[card.UID] = (card.CurrentZone, card.VersionId, card.IsCovert);
            _game.StackManager.OnStackChanged += StackChanged;
            _game.ZoneManager.OnCardMoved += CardMoved;
            _game.TurnManager.OnPhaseChanged += PhaseEntered;
        }

        private static string Code(CardInstance card) => card?.PlayerTemplate?.UID?.Split('_', 2)[0];

        private static CardInstance Source(StackEntry entry) => entry?.SourceCard ?? entry?.StackEffect?.Source;

        private void SamplePhase(string observedAt)
        {
            var turn = _game.TurnManager;
            Samples.Add(new Sample(turn.TurnCount, turn.CurrentPhase.ToString(), turn.CurrentCombatAreaNo,
                turn.PriorityPlayerId, new[] { SampleSeat(1), SampleSeat(2) }, observedAt));
        }

        private void PhaseEntered(TurnManager.TurnPhase _) => SamplePhase("PhaseEntry");

        private void StackChanged()
        {
            var turn = _game.TurnManager;
            foreach (var entry in _game.StackManager.Entries)
            {
                var source = Source(entry);
                string code = Code(source);
                if (entry.ControllerId is 1 or 2 && source != null && _observedPlays.Add(entry))
                {
                    var metrics = Metrics[entry.ControllerId - 1];
                    if (entry.IsCard && source.PlayerTemplate?.CategoryFlag.HasFlag(CardCategory.Sorcery) == true &&
                        source.PlayerTemplate.SubCategories.Contains("法术"))
                    {
                        metrics.SpellsByTurn[turn.TurnCount] = metrics.SpellsByTurn.GetValueOrDefault(turn.TurnCount) + 1;
                        if (entry.HistoryPaidMana == 0) metrics.ZeroManaSpells++;
                    }
                    if (code == "XG001" && entry.Kind == ResolveKind.AmbushReveal)
                        metrics.SilverRevealTurns.Add(turn.TurnCount);
                }
                if (!Tracked.Contains(code) || !_observed.Add(entry)) continue;
                string kind = entry.IsCard ? "PlayEnqueued" : entry.FromActivation ? "ActivationEnqueued" : "Enqueued";
                Events.Add(new Event(turn.TurnCount, turn.CurrentPhase.ToString(), turn.CurrentCombatAreaNo, kind,
                    code, source.UID, entry.ControllerId, entry.EffectDataEffect?.EffectId ?? entry.StackEffect?.EffectDataRef?.EffectId,
                    null, entry.TargetCardUid, null, null, TargetUids: entry.TargetCardUids?.ToArray(), PaidMana: entry.HistoryPaidMana));
            }
        }

        private void CardMoved(CardInstance card, CardZone destination, int player, string area)
        {
            if (destination == CardZone.Hand && card.ZoneBeforeVersionChange == CardZone.Deck && player is 1 or 2)
                Metrics[player - 1].CardsToHandFromDeck++;
            string code = Code(card);
            if (code is not ("BQ030" or "JZ066")) return;
            var turn = _game.TurnManager;
            if (_locations.TryGetValue(card.UID, out var old))
            {
                if (code == "BQ030" && old.Zone == CardZone.AreaZone && !old.Covert &&
                    (destination != CardZone.AreaZone || card.IsCovert || card.VersionId != old.Version) ||
                    code == "JZ066" && destination != old.Zone)
                {
                    Events.Add(new Event(turn.TurnCount, turn.CurrentPhase.ToString(), turn.CurrentCombatAreaNo,
                        code == "JZ066" ? "ChangedZone" : "ArbiterLeft", code, card.UID, card.EffectiveControllerId,
                        null, null, card.SealedBy?.UID, old.Zone.ToString(), destination.ToString()));
                }
            }
            _locations[card.UID] = (destination, card.VersionId, card.IsCovert);
        }

        internal Before Capture(ChoiceRequest choice, bool passes)
        {
            var turn = _game.TurnManager;
            var entry = choice != null ? _game.StackManager.Resolving : passes ? _game.StackManager.Top : null;
            var source = Source(entry) ?? (choice?.SourceUid == null ? null : _game.CardManager.GetInstance(choice.SourceUid));
            if (!Tracked.Contains(Code(source))) return new Before(turn.TurnCount, turn.CurrentPhase, turn.CurrentCombatAreaNo,
                choice, entry, null, null, null, null);
            var hands = new[] { Hand(1), Hand(2) }.Select(hand => hand.Select(c => c.UID).ToHashSet()).ToArray();
            var deck = _game.ZoneManager.GetZoneCards(CardZone.Deck, 1).Concat(_game.ZoneManager.GetZoneCards(CardZone.Deck, 2))
                .Select(c => c.UID).ToHashSet();
            return new Before(turn.TurnCount, turn.CurrentPhase, turn.CurrentCombatAreaNo, choice, entry, source, hands, deck,
                Nightmares().ToHashSet());
        }

        internal void Observe(Before before)
        {
            if (before == null) return;
            if (before.Choice is { RequestKind: ChoiceRequest.Kind.CombatInvestigation, PlayerId: 1 or 2 } investigation)
                Metrics[investigation.PlayerId - 1].InvestigationWins++;
            var turn = _game.TurnManager;
            if (before.Source != null && (before.Choice != null || before.Resolving != null &&
                !_game.StackManager.Entries.Contains(before.Resolving)))
            {
                var hands = new[] { Hand(1), Hand(2) }.Select(hand => hand.Select(c => c.UID).ToHashSet()).ToArray();
                int[] draws = Enumerable.Range(0, 2).Select(i => hands[i].Count(before.Deck.Contains)).ToArray();
                int[] left = Enumerable.Range(0, 2).Select(i => before.Hands[i].Count(uid => !hands[i].Contains(uid))).ToArray();
                Events.Add(new Event(before.Turn, before.Phase.ToString(), before.Slot, before.Choice != null ? "Choice" : "LeftStack",
                    Code(before.Source), before.Source.UID, before.Resolving?.ControllerId ?? before.Source.EffectiveControllerId,
                    before.Choice?.SourceEffectId ?? before.Resolving?.EffectDataEffect?.EffectId, before.Choice?.RequestKind.ToString(),
                    before.Resolving?.TargetCardUid, null, null, draws, left, Nightmares().Count(uid => !before.Nightmares.Contains(uid))));
            }
            if (before.Turn != turn.TurnCount || before.Phase != turn.CurrentPhase || before.Slot != turn.CurrentCombatAreaNo)
                SamplePhase("AfterCommand");
        }

        private List<CardInstance> Hand(int seat) => _game.ZoneManager.GetZoneCards(CardZone.Hand, seat);

        private IEnumerable<string> Nightmares() => _game.CardManager.GetAllInstances()
            .Where(c => c.CurrentZone == CardZone.AreaZone && Code(c) == "TK005").Select(c => c.UID);

        private Seat SampleSeat(int seat)
        {
            var field = _game.CardManager.GetAllInstances().Where(c => c.EffectiveControllerId == seat &&
                    c.CurrentZone is CardZone.AreaZone or CardZone.AttachedZone)
                .Select(c => new InPlay(c.UID, Code(c), c.ZoneDetailId, c.IsCovert, c.IsTapped, c.AttachedTo?.UID)).ToArray();
            return new Seat(seat, _game.ZoneManager.GetZoneCards(CardZone.Deck, seat).Count,
                _game.PlayerManager.GetAvailableMana(seat), _game.ZoneManager.GetZoneCards(CardZone.AssetZone, seat).Count,
                Hand(seat).Select(Code).ToArray(), field, _game.PlayerManager.GetDomainLoyalty(seat).GetValueOrDefault(MagicDomain.Blood),
                _game.PlayerManager.GetColorLoyalty(seat).GetValueOrDefault(CardColor.Red),
                _game.PlayerManager.GetColorLoyalty(seat).GetValueOrDefault(CardColor.Yellow));
        }

        public void Dispose()
        {
            _game.StackManager.OnStackChanged -= StackChanged;
            _game.ZoneManager.OnCardMoved -= CardMoved;
            _game.TurnManager.OnPhaseChanged -= PhaseEntered;
        }
    }
}
