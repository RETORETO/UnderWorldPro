using System;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal double CommitteeHeal(string uid)
        {
            var committee = Find(uid);
            if (committee?.ZoneDetailId == null || committee.IsTapped) return 0;
            string area = committee.ZoneDetailId;
            int removed = _field[area].Where(c => c.ControllerId == _seat && Character(c)).Sum(c => Math.Max(0, c.Trauma));
            int helpsOurs = _cards.Count(c => c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, "WM050"));
            int helpsTheirs = _cards.Count(c => c.ControllerId == 3 - _seat && ActiveFieldCard(c) && IsCard(c, "WM050"));
            int level = Secrecy(_seat);
            double exposure = level > 0 ? level == 1 ? -12 : -4 : 7 * helpsOurs - 8 * helpsTheirs;
            if (level == 0 && _cards.Any(c => c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, "WM041"))) exposure += 5;
            double loss = ProgressTapLoss(uid) * 2 + 3;
            if (Pending(area, CombatType.Power) && ProjectedClaimant(area) == _seat && IsWinningClaim(area, _seat)) loss += 40;
            double utility = removed * 8 + exposure - loss;
            return utility > 0 ? 18 + utility : 0;
        }

        internal double ClerkSwap(string sourceUid, string assetUid, int mana)
        {
            var clerk = Find(sourceUid);
            var asset = Find(assetUid);
            var data = Template(asset);
            if (clerk == null || asset?.Zone != CardZone.AssetZone || asset.ZoneOwnerId != _seat || data == null ||
                mana < 2 || _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat) >= 5) return 0;
            if (data.Colors.Any(color => !_cards.Any(c => c != asset && c.Zone == CardZone.AssetZone && c.ZoneOwnerId == _seat &&
                Template(c)?.Colors.Contains(color) == true) && Template(clerk)?.Colors.Contains(color) != true)) return 0;
            if (data.MagicDomains.Any(domain => (int)domain >= 0 && !_cards.Any(c => c != asset && c.Zone == CardZone.AssetZone &&
                 c.ZoneOwnerId == _seat && Template(c)?.MagicDomains.Contains(domain) == true) &&
                 Template(clerk)?.MagicDomains.Contains(domain) != true)) return 0;
            double gain = data.Investigation * 3 + data.Power * 4 + data.Strength * 2 + (asset.IsTapped ? 5 : -4) -
                TraumaBoardValue(clerk) - ProgressTapLoss(sourceUid) - 6;
            if (_stack.Any(e => IsEnemy(e) && AimsAt(e, sourceUid) && e.Impact.HasFlag(StackImpact.Removal))) gain += 22;
            return gain > 4 ? 21 + gain : 0;
        }

        internal double ExposureSearchValue(ZoneCardRef card)
        {
            if (card == null) return 0;
            bool planPresent = _cards.Any(c => IsCard(c, "BH032") && (c.ControllerId == _seat && ActiveFieldCard(c) ||
                c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat));
            if (IsCard(card, "BH032")) return planPresent ? -20 : 50;
            if (IsCard(card, "XG020"))
                return _cards.Any(c => IsCard(c, "XG020") && c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat) ? -5 : 27;
            return Math.Max(0, Template(card)?.Cost ?? 0);
        }

        internal double BrainSearch()
        {
            if (LibraryBudget() <= 0 || DrawBlocked(_seat) && DeckSize(_seat) < 2) return 0;
            var library = OwnLibraryTemplates();
            if (library == null)
            {
                if (_cards.Any(c => IsCard(c, "BH032") && (c.ControllerId == _seat && ActiveFieldCard(c) ||
                    c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat))) return 0;
                return 44;
            }
            double value = library.Where(c => c.SubCategories.Any(s => s is "策略" or "计划" or "阴谋"))
                .Select(c => ExposureSearchValue(new ZoneCardRef { TemplateUid = c.UID })).DefaultIfEmpty(0).Max();
            return value >= 25 ? 26 + value : 0;
        }

        internal (int Cost, double Value) ClusterRecruit(string uid, int maximum, int minimum = 0)
        {
            var source = Find(uid);
            if (source?.ZoneDetailId == null || maximum < minimum) return (minimum, 0);
            string area = source.ZoneDetailId;
            var (ours, enemy) = ClaimMarks(area);
            int margin = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            bool wait = Pending(area, CombatType.Power) && ProjectedClaimant(area) == _seat && !IsWinningClaim(area, _seat) &&
                !Claimable(area, ours + Math.Max(0, margin - source.CurrentPower), enemy) && _snapshot.TurnCount <= 5 &&
                _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat) < 6;
            if (wait && minimum == 0) return (0, 50);
            double Placement(PlayerCardData card) => 9 + card.Cost * 3 + Landing(area, card) + EntryTactics(card, area)
                - ProgressTapLoss(uid) - card.Cost * 1.5;
            var candidates = OwnLibraryTemplates() ?? new[] { "XQ023_jinshendebanshiyuan", "XG022_matutapadukeni",
                "BQ059_yierjizhandoujiqun" }.Select(id => Script.IO.CardTemplateLookup.ResolveByUid(id) as PlayerCardData);
            return candidates.Where(c => c != null && c.Cost >= minimum && c.Cost <= maximum &&
                c.CategoryFlag.HasFlag(CardCategory.Character) && c.SubCategories.Any(s => s is "士兵" or "工程师" or "机械") &&
                (string.IsNullOrEmpty(c.UniqueField) || !_cards.Any(o => o.ControllerId == _seat && ActiveFieldCard(o) &&
                    Template(o)?.UniqueField == c.UniqueField))).Select(c => (c.Cost, Value: Placement(c)))
                .OrderByDescending(option => option.Value).DefaultIfEmpty((minimum, 0)).First();
        }
    }
}
