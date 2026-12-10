using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private ZoneCardRef BakuCouncil => _cards.FirstOrDefault(c => c.Zone == CardZone.CouncilZone && c.ZoneOwnerId == _seat);
        private IEnumerable<ZoneCardRef> BakuSeals()
        {
            string council = BakuCouncil?.Uid;
            return council == null ? Enumerable.Empty<ZoneCardRef>() :
                _cards.Where(c => c.Zone == CardZone.SealedZone && c.SealedByUid == council);
        }
        private bool BakuLive(string id) => _cards.Any(c => IsCard(c, id) && c.ControllerId == _seat && ActiveFieldCard(c));
        private int BakuSealCount() => BakuSeals().Sum(c => IsCard(c, "BQ009") && BakuLive("BQ008") ? 2 : 1);

        internal double BakuEntry(ZoneCardRef card)
        {
            var data = Template(card);
            if (data == null || !data.CategoryFlag.HasFlag(CardCategory.Character)) return 0;
            return BakuEntry(data);
        }

        private double BakuEntry(PlayerCardData card)
        {
            bool duplicate = !string.IsNullOrEmpty(card.UniqueField) && _cards.Any(c => c.ControllerId == _seat &&
                ActiveFieldCard(c) && Template(c)?.UniqueField == card.UniqueField);
            if (duplicate) return -25;
            string id = card.UID?.Split('_', 2)[0];
            return id switch
            {
                "BQ005" => BakuLive("BQ005") ? 52 : 105,
                "BQ096" => BakuLive("BQ005") ? 71 : 18,
                "BQ001" => (BakuLive("BQ005") ? 42 : 27) - 20,
                "BQ006" => 8,
                "CQ002" => DrawBlocked(_seat) ? 18 : 72,
                "CQ030" => BakuLive("BQ005") && _cards.Any(c => c.ControllerId == 3 - _seat && c.IsCovert) ? 80 : 23,
                "BQ008" => BakuLive("BQ005") ? 86 : 34,
                "BQ100" => BakuSealCount() >= 5 ? 45 : 15,
                "CQ036" => _cards.Any(c => c.ControllerId == 3 - _seat && Character(c) && c.HasGuard && !c.IsTapped) ? 91 : 17,
                "BQ070" => BakuSeals().Any(c => !IsCard(c, "BQ009")) ? 41 : 8,
                _ => 7 + Math.Max(0, card.Cost) * 2 + card.Power + card.Strength + card.Investigation,
            };
        }

        internal double BakuSealValue(ZoneCardRef card, IEnumerable<ZoneCardRef> selected = null, bool fromHand = false)
        {
            var data = Template(card);
            if (data == null) return 0;
            var library = BakuSeals().Concat(selected ?? Array.Empty<ZoneCardRef>()).ToArray();
            int copies = library.Count(c => c.TemplateUid == card.TemplateUid);
            if (IsCard(card, "BQ009")) return 55 + (library.Length < 3 ? 25 : 0) + (BakuLive("BQ001") ? 16 : 0) - 5 * copies;
            double score = data.CategoryFlag.HasFlag(CardCategory.Character) ? copies > 0 ? 4 : BakuEntry(data) * 0.85 : 3;
            if (fromHand) score -= Math.Max(0, data.Cost) + (MeetsLoyalty(data) && data.Cost <= (_player?.AvailableMana ?? 0) ? 22 : 0);
            return score;
        }

        internal double BakuSearchValue()
        {
            if (DeckSize(_seat) == 0 || LibraryBudget() == 0) return 0;
            var library = OwnLibraryTemplates();
            if (library == null)
                library = new[] { "BQ005_duozhongmengjingmigong", "BQ070_mowendewujincangshu", "BQ100_wuyingongdian" }
                    .Select(uid => Script.IO.CardTemplateLookup.ResolveByUid(uid) as PlayerCardData).Where(c => c != null);
            int seals = BakuSealCount();
            return library.Where(c => c.Cost >= 0 && c.Cost <= seals && c.CategoryFlag.HasFlag(CardCategory.Character) &&
                    c.SubCategories.Contains("梦境")).Select(BakuEntry).DefaultIfEmpty(0).Max();
        }

        internal double BakuTapTarget(string targetUid)
        {
            var target = Find(targetUid);
            if (target == null || target.ControllerId != 3 - _seat || target.IsTapped || target.HasGuard ||
                _stack.Any(e => !IsEnemy(e) && AimsAt(e, targetUid))) return 0;
            double benefit = target.Zone == CardZone.AssetZone ? ManaDenial(target) : PersistentInfluence(target, tapOnly: true);
            if (target.ZoneDetailId == null) return benefit;
            return benefit + Math.Max(0, EntryContestSwing(target.ZoneDetailId, target, null));
        }

        internal double BakuNymph(string sourceUid, string targetUid)
        {
            var source = Find(sourceUid);
            var target = Find(targetUid);
            if (source == null || target == null || _snapshot.GraveyardLocked || Grave(_seat).Length < 2) return 0;
            bool vulnerable = !PreventsDamage(target) && !HasBattleImmunity(target);
            bool kills = vulnerable && RemainingDefense(target) == 1;
            double damage = target.ControllerId == _seat ? kills ? -TraumaBoardValue(target) * 2 : vulnerable ? -4 : 0
                : kills ? TraumaBoardValue(target) * 2 : vulnerable ? 3 : 0;
            if (kills && target.ControllerId == _seat)
            {
                damage -= _cards.Where(c => c.AttachedToUid == targetUid).Sum(AttachmentImportance);
                if (_cards.Any(c => IsCard(c, "BQ101") && c.AttachedToUid == targetUid && ActiveFieldCard(c)))
                    damage += BakuSeals().Select(BakuEntry).DefaultIfEmpty(0).Max() * 0.6;
            }
            int mazes = _cards.Count(c => IsCard(c, "BQ005") && c.ControllerId == _seat && c.IsTapped && ActiveFieldCard(c) &&
                (!kills || c.Uid != targetUid));
            double reopens = _cards.Select(c => BakuTapTarget(c.Uid)).Where(s => s > 0).OrderByDescending(s => s).Take(mazes).Sum();
            double net = damage + reopens + (BakuSealCount() < 3 ? 15 : 0) -
                (Pending(source.ZoneDetailId, CombatType.Investigation) ? source.CurrentInvestigation * 4 : 0);
            return net > 7 ? 31 + Math.Min(60, net) : 0;
        }
    }
}
