using System;
using System.Collections.Generic;
using System.Linq;
using Script.Enums;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal IReadOnlyDictionary<string, int> SubmittedSpells { get; init; }

        internal MagicDomain RelicDomain(string uid, BotPlanOptions options)
        {
            if (_archetype != "yellow-white-spells" || (options & (BotPlanOptions.SpellDivine | BotPlanOptions.SpellStar)) == 0)
                return MagicDomain.Mind;
            // A tapped relic keeps its chosen domain. Ignore the incoming copy.
            int others = _cards.Count(c => c.Uid != uid && c.ControllerId == _seat && !c.IsHidden &&
                c.Zone == CardZone.AttachedZone && IsCard(c, "XG006") &&
                c.RememberedMagicDomain == MagicDomain.Mind);
            if (others < 2) return MagicDomain.Mind;
            return (options & BotPlanOptions.SpellStar) != 0 ? MagicDomain.Star : MagicDomain.Divine;
        }

        internal string SearchRelic(ChoiceRequest request, string fallback)
        {
            // Only use the server's disclosed candidates. A silver key takes precedence
            // when the draw engine is missing and the search can supply it.
            if (request.OptionCardRefs == null || MindRelics + _cards.Count(c => OwnHandCard(c, "XG006")) >= 3)
                return fallback;
            var offered = request.OptionCardRefs.Where(c => c != null && !c.IsHidden &&
                request.OptionUids.Contains(c.Uid) && (c.ZoneOwnerId <= 0 || c.ZoneOwnerId == _seat)).ToArray();
            if (!Silver && !_cards.Any(c => OwnHandCard(c, "XG001")) && offered.Any(c => IsCard(c, "XG001")))
                return fallback;
            return offered.FirstOrDefault(c => IsCard(c, "XG006"))?.Uid ?? fallback;
        }

        internal IEnumerable<string> KeepThirdRelic(IEnumerable<string> order, int discard, string wheel = null,
            bool needsCurse = false)
        {
            if (MindRelics != 2) return order;
            var ids = order.ToList();
            var relic = ids.LastOrDefault(u => IsCard(Find(u), "XG006"));
            if (relic == null || !ids.Take(discard).Contains(relic)) return ids;
            // Retain the last source of card draw before the discount.
            var silver = Silver ? null : ids.LastOrDefault(u => IsCard(Find(u), "XG001"));
            var protectedOrder = ids.OrderBy(u => u == wheel ? 3 : u == silver ? 2 : u == relic ? 1 : 0);
            // Do not displace the only curse to keep the discount that it needs.
            if (needsCurse && SpellSupply("XG003").Stored == 0 &&
                !protectedOrder.Skip(discard).Any(u => IsCard(Find(u), "XG003"))) return ids;
            return protectedOrder;
        }

        internal readonly record struct Supply(int Hand, int Stored, int Grave, int EstimatedDeck);

        // The remainder is an estimate, bounded by public deck size. Hidden cards,
        // draws in progress and unknown identities never provide template information.
        internal Supply SpellSupply(string id)
        {
            var host = CurrentStorage;
            int held = 0, stored = 0, grave = 0, seen = 0;
            foreach (var c in _cards)
            {
                if (c.Zone == CardZone.Deck || c.IsHidden || !IsCard(c, id) ||
                    !(c.OwnerId == _seat || c.OwnerId <= 0 && c.ZoneOwnerId == _seat)) continue;
                seen++;
                if (c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat) held++;
                if (c.Zone == CardZone.Graveyard && c.ZoneOwnerId == _seat) grave++;
                if (c.Zone == CardZone.SealedZone && host != null && c.SealedByUid == host.Uid) stored++;
            }
            int count = SubmittedSpells?.GetValueOrDefault(id) ?? 0;
            return new Supply(held, stored, grave, Math.Clamp(count - seen, 0, DeckSize(_seat)));
        }

        private sealed record Cycle(Supply Curse, Supply Peace, Supply Wheel, int Domains, int Blades,
            int ExclusiveDomains, int ExclusiveBlades, int CurseWeight, int PeaceWeight);
        private Cycle _cycle;
        private bool _cycleChecked;
        private Cycle SpellCycle()
        {
            if (_cycleChecked) return _cycle;
            _cycleChecked = true;
            if (SubmittedSpells == null || _archetype != "yellow-white-spells" || MindRelics < 2 ||
                _cards.Count(c => c.ControllerId == _seat && !c.IsTapped && ActiveFieldCard(c) &&
                    IsCard(c, "XG006") && c.RememberedMagicDomain is MagicDomain.Mind or MagicDomain.Divine or MagicDomain.Star) < 3)
                return null;
            int domains = 0, blades = 0, onlyDomains = 0, onlyBlades = 0;
            foreach (var c in _cards)
            {
                if (c.ControllerId != 3 - _seat || c.IsHidden || c.IsCovert ||
                    c.Zone is not (CardZone.AreaZone or CardZone.AttachedZone or CardZone.AssetZone)) continue;
                bool magic = DomainTarget(c), blade = BladeTarget(c);
                if (magic) domains++;
                if (blade) blades++;
                if (magic && !blade) onlyDomains++;
                if (blade && !magic) onlyBlades++;
            }
            // Public council is a weak prior. Both priorities can be high together.
            int magicPrior = IsCard(RivalCouncil, "MSLC04") || IsCard(RivalCouncil, "MSJC004") ? 1 : 0;
            int bladePrior = IsCard(RivalCouncil, "MSJC002") ? 1 : 0;
            return _cycle = new Cycle(SpellSupply("XG003"), SpellSupply("BQ073"), SpellSupply("XQ002"),
                domains, blades, onlyDomains, onlyBlades, Math.Min(4, domains + magicPrior),
                Math.Min(4, blades + bladePrior));
        }

        private static bool BladeTarget(ZoneCardRef c) => Character(c) &&
            (c.CurrentStrength > 0 || c.CurrentFirstStrikeStrength > 0);
        private static bool DomainTarget(ZoneCardRef c) =>
            Template(c)?.MagicDomains.Any(domain => (int)domain >= 0) == true;

        internal int CycleTarget(ZoneCardRef card, ZoneCardRef target)
        {
            bool curse = IsCard(card, "XG003");
            if ((!curse && !IsCard(card, "BQ073")) || target == null || target.IsHidden || target.IsCovert ||
                target.ControllerId != 3 - _seat || SpellCycle() is not { } plan) return 0;
            if (curse)
            {
                if (BladeTarget(target) && plan.Peace.Hand > plan.ExclusiveBlades &&
                    plan.ExclusiveDomains >= plan.Curse.Hand) return -24;
                return target.Zone == CardZone.AssetZone ? 4 * plan.CurseWeight : 0;
            }
            if (!DomainTarget(target)) return 5 * plan.PeaceWeight;
            // Free a curse for a target that Peace cannot address, unless Peace
            // is itself needed to answer a blade outside the magic domains.
            return plan.Peace.Hand > plan.ExclusiveBlades && plan.ExclusiveDomains > 0 ? 32 : 0;
        }

        internal bool SaveCycleWheel() => SpellCycle() is { } plan &&
            plan.Wheel.EstimatedDeck == 0 && plan.Wheel.Stored == 0 && plan.Wheel.Hand <= 1;

        // Bids can put a wheel on the bottom until after the next action window.
        // Only another copy in hand guarantees immediate access across both decisions.
        internal bool KeepWheelInHand()
        {
            if (_archetype != "yellow-white-spells" || SubmittedSpells == null) return false;
            int deck = DeckSize(_seat);
            int horizon = Math.Max(_player?.HandLimit <= 1 ? 12 : 8, 8 + 4 * SilverDraws);
            return deck <= horizon && deck >= SilverDraws && SpellSupply("XQ002").Hand == 1;
        }

        private int CycleWheelPriority()
        {
            if (SpellCycle() is not { } plan || Grave(_seat).Length == 0) return 0;
            int deck = DeckSize(_seat);
            if (deck <= SilverDraws * 2 + 5 || deck <= 12 && _player?.HandLimit <= 1) return 192;
            // Do not dilute live draws. Refill early only if relevant answers are
            // stranded in the grave and neither hand nor storage can supply them.
            bool Exhausted(Supply s, int demand) => demand > 0 && s.Hand + s.Stored == 0 &&
                s.EstimatedDeck == 0 && s.Grave >= 2;
            if (deck <= 15 && SilverDraws > 0 && !SorceryLocked &&
                (YellowAssets() >= 3 && Exhausted(plan.Curse, plan.Domains) ||
                 Exhausted(plan.Peace, plan.Blades))) return 108;
            return 0;
        }

        private int CycleRecovery(bool curse, bool peace, int budget)
        {
            if (SpellCycle() is not { } plan) return 0;
            int needCurse = Math.Max(0, plan.Domains - plan.Curse.Hand);
            int needPeace = Math.Max(0, plan.Blades - plan.Peace.Hand);
            int curses = curse ? Math.Min(plan.Curse.Stored, needCurse) : 0;
            int peaces = peace ? Math.Min(plan.Peace.Stored, needPeace) : 0;
            if (MindRelics == 2) curses = Math.Min(curses, Math.Max(0, budget));
            // Count overlapping targets once.
            int distinct = Math.Min(curses + peaces, plan.ExclusiveDomains + plan.Blades);
            return distinct == 0 ? 0 : Math.Min(44, 10 * distinct +
                (curses > 0 ? 2 * plan.CurseWeight : 0) + (peaces > 0 ? 2 * plan.PeaceWeight : 0));
        }
    }
}

