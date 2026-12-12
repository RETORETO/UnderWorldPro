using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using static Script.Net.Godot.BotBrain;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Tests
{
    // Each seat receives a separate policy. No shared game, opposing hand, deck order or audit counters.
    internal sealed class BotExplorationPolicy : IExploration
    {
        private readonly string _code;
        private readonly bool _subject;
        internal int Opportunities { get; private set; }
        internal int Overrides { get; private set; }
        internal bool VisibleTarget { get; private set; }
        internal int Viewer { get; private set; }
        internal bool Submitted { get; private set; }
        internal string NormalKey { get; private set; }
        internal string SelectedKey { get; private set; }

        internal BotExplorationPolicy(string code, bool subject)
        {
            _code = code;
            _subject = subject;
        }

        public string[] Mulligan(IReadOnlyList<ZoneCardRef> hand, string[] normal)
        {
            if (!_subject) return normal;
            // Keep the goal card, redraw the rest through the normal mulligan. Never rearrange the deck.
            return hand.Where(card => !BotTactics.IsCard(card, _code)).Select(card => card.Uid).ToArray();
        }

        private static bool EnemySpell(GameSnapshot snap, int seat, string uid) =>
            !string.IsNullOrEmpty(uid) && snap.Stack?.Any(e => e?.SourceUid == uid && e.IsCard && !e.PlayFaceDown &&
                e.Kind == (int)ResolveKind.EventToGraveyard && e.ControllerId == 3 - seat &&
                !e.IntrinsicTerminationProtection && e.TerminationProtectors is not { Count: > 0 }) == true;

        // Only relax the strategic payoff threshold. The brain already checked timing, price, blacklists
        // and the server-projected target list. The server still validates the actual PlayCard intent.
        public bool IncludeCounter(GameSnapshot snap, int seat, ZoneCardRef source, string target) =>
            _subject && !Submitted && _code == "WM008" && BotTactics.IsCard(source, _code) &&
            source.Zone == CardZone.Hand && EnemySpell(snap, seat, target);

        private static PlayerCardData Template(ZoneCardRef card) =>
            card?.TemplateUid == null || card.IsHidden ? null : CardTemplateLookup.ResolveByUid(card.TemplateUid) as PlayerCardData;

        private static bool Blade(ZoneCardRef card)
        {
            if (card == null || card.IsHidden || card.IsCovert || card.IsPlanFaceDown ||
                card.Zone is not (CardZone.AreaZone or CardZone.AttachedZone)) return false;
            var category = card.CategoryFlagOverride != 0 ? (CardCategory)card.CategoryFlagOverride :
                Template(card)?.CategoryFlag ?? 0;
            return (category & CardCategory.Character) != 0 &&
                ((card.FinalIconCounts?.GetValueOrDefault("战斗") ?? card.CurrentStrength) > 0 ||
                 (card.FinalIconCounts?.GetValueOrDefault("先手战斗") ?? card.CurrentFirstStrikeStrength) > 0);
        }

        internal static int AreaValue(GameSnapshot snap, int seat, string area) =>
            string.IsNullOrEmpty(area) || !snap.AreaCards.Any(a => a.Uid == area) ? 0 :
            snap.Zones.Where(c => c.ZoneDetailId == area && Blade(c)).Sum(c => c.ControllerId == seat ? 1 : 3);

        public PlannedAction Select(GameSnapshot snap, int seat, PlannedAction normal,
            IReadOnlyList<(PlannedAction Action, double Score)> offers)
        {
            if (Submitted || !CanPlanAction(snap, seat) || snap.View?.ViewerPlayerId != seat) return normal;
            var hand = snap.Zones.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == seat && !c.IsHidden)
                .ToDictionary(c => c.Uid);
            ZoneCardRef Source(PlannedAction a) => a.Args is { Length: > 0 } ? hand.GetValueOrDefault(a.Args[0]) : null;
            var choices = offers.OrderByDescending(o => o.Score).Select(o => o.Action).ToArray();
            var pass = choices.FirstOrDefault(a => a.Kind == Kind.Pass);
            PlannedAction Pick(PlannedAction a)
            {
                if (a.Key == null) return normal;
                if (a.Key != normal.Key) Overrides++;
                return a;
            }
            if (!_subject)
            {
                // Cooperate only on public information. Supply a spell or a printed blade character,
                // then allow the goal to resolve without a second counterspell.
                if (snap.Stack?.Any(e => e?.SourceTemplateUid?.StartsWith(_code + "_", StringComparison.Ordinal) == true) == true)
                    return Pick(pass);
                if (snap.Stack is { Count: > 0 } || snap.TurnCount < 2) return normal;
                foreach (var move in choices)
                {
                    if (move.Kind != Kind.PlayCard || Template(Source(move)) is not { } t) continue;
                    if (_code == "WM008" && (t.CategoryFlag & CardCategory.Sorcery) != 0 ||
                        _code == "XQ033" && (t.CategoryFlag & CardCategory.Character) != 0 &&
                        (t.Strength > 0 || t.FirstStrikeStrength > 0))
                        return Pick(move);
                }
                return normal;
            }

            if (!hand.Values.Any(c => BotTactics.IsCard(c, _code))) return normal;
            int Priority(PlannedAction a) => _code switch
            {
                "WM008" => IncludeCounter(snap, seat, Source(a), a.Args.ElementAtOrDefault(2)) &&
                    snap.View.PlayTargets.Any(p => p.SourceUid == a.Args[0] && !p.NormalPlayBlocked &&
                        !p.ChoicePending && p.TargetUids.Contains(a.Args[2])) ? 1 : 0,
                "XQ033" => AreaValue(snap, seat, a.Args.ElementAtOrDefault(1)),
                _ => 1,
            };
            var target = choices.Where(a => a.Kind == Kind.PlayCard && BotTactics.IsCard(Source(a), _code))
                .Select(a => (Action: a, Value: Priority(a))).Where(o => o.Value > 0)
                .OrderByDescending(o => o.Value).FirstOrDefault();
            if (target.Value > 0)
            {
                Opportunities++;
                VisibleTarget = target.Value > 0;
                Viewer = snap.View.ViewerPlayerId;
                Submitted = true;
                NormalKey = normal.Key;
                SelectedKey = target.Action.Key;
                return Pick(target.Action);
            }

            var asset = choices.FirstOrDefault(a => a.Kind == Kind.EstablishAsset && !BotTactics.IsCard(Source(a), _code));
            if (asset.Key != null) return Pick(asset);
            // Reserve mana until the other seat supplies the spell. For area removal we can help create
            // a target ourselves while waiting for the fourth asset.
            if (_code == "WM008") return Pick(pass);
            if (_code == "XQ033" && !snap.Zones.Any(Blade))
            {
                foreach (var move in choices)
                    if (move.Kind == Kind.PlayCard && Template(Source(move)) is { } t &&
                        (t.CategoryFlag & CardCategory.Character) != 0 && (t.Strength > 0 || t.FirstStrikeStrength > 0))
                        return Pick(move);
            }
            return BotTactics.IsCard(Source(normal), _code) ? Pick(pass) : normal;
        }
    }
}
