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
        private readonly Dictionary<int, double> _bakuSearchValues = new();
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
            bool doubled = BakuLive("BQ008");
            int seals = library.Sum(c => IsCard(c, "BQ009") && doubled ? 2 : 1);
            int contribution = IsCard(card, "BQ009") && doubled ? 2 : 1;
            double search = Math.Max(0, BakuSearchValue(seals + contribution) - BakuSearchValue(seals)) * 0.35;
            if (IsCard(card, "BQ009")) return 55 + (library.Length < 3 ? 25 : 0) + (BakuLive("BQ001") ? 16 : 0) - 5 * copies + search;
            double score = data.CategoryFlag.HasFlag(CardCategory.Character) ? copies > 0 ? 4 : BakuEntry(data) * 0.85 : 3;
            if (fromHand) score -= Math.Max(0, data.Cost) + (MeetsLoyalty(data) && data.Cost <= (_player?.AvailableMana ?? 0) ? 22 : 0);
            return score + search;
        }

        internal double BakuSearchValue()
            => BakuSearchValue(BakuSealCount());

        private double BakuSearchValue(int seals)
        {
            if (_bakuSearchValues.TryGetValue(seals, out double value)) return value;
            if (DeckSize(_seat) == 0 || LibraryBudget() == 0) return 0;
            var library = OwnLibraryTemplates();
            if (library == null)
                library = new[] { "BQ005_duozhongmengjingmigong", "BQ070_mowendewujincangshu", "BQ100_wuyingongdian" }
                    .Select(uid => Script.IO.CardTemplateLookup.ResolveByUid(uid) as PlayerCardData).Where(c => c != null);
            return _bakuSearchValues[seals] = library.Where(c => c.Cost >= 0 && c.Cost <= seals && c.CategoryFlag.HasFlag(CardCategory.Character) &&
                    c.SubCategories.Contains("梦境")).Select(BakuEntry).DefaultIfEmpty(0).Max();
        }

        internal double BakuCouncilTransfer(ZoneCardRef payload)
        {
            if (payload == null) return -80;
            var seals = BakuSeals().ToArray();
            int lost = IsCard(payload, "BQ009") && BakuLive("BQ008") ? 2 : 1;
            double loss = Math.Max(0, BakuSearchValue() - BakuSearchValue(BakuSealCount() - lost));
            if (IsCard(payload, "BQ009"))
                return -40 - loss - (seals.Count(card => IsCard(card, "BQ009")) <= 1 ? 40 : 0);
            // A transfer and its later return should not spend the only copy of the next search engine.
            bool duplicate = seals.Count(card => card.TemplateUid == payload.TemplateUid) > 1;
            return (duplicate ? 24 : 8) - BakuEntry(payload) * (duplicate ? 0.1 : 0.35) - loss;
        }

        internal (double Value, string Payload, ActivationPaymentSnap[] Payments) BakuUnsealPlan(
            ActivationAbilitySnap quote, string area)
        {
            var payment = quote?.PaymentOptions?.Find(option => option.Slot == ActivationCostSlot.Cards);
            if (payment is not { Amount: 2 } || Region(area) == null ||
                _stack.Any(entry => entry.WonAreaUid == area)) return default;
            var seals = _cards.Where(card => card.Zone == CardZone.SealedZone && card.SealedByUid == quote.SourceUid).ToArray();
            int Weight(ZoneCardRef card) => IsCard(card, "BQ009") && BakuLive("BQ008") ? 2 : 1;
            var best = (Value: 0.0, Payload: (string)null, Payments: (ActivationPaymentSnap[])null);
            var materials = payment.Candidates.Select(card => (Card: card, Loss: MaterialLoss(card)))
                .OrderBy(card => card.Loss).ToArray();
            bool maze = seals.Any(card => IsCard(card, "BQ005")) || _cards.Any(card =>
                IsCard(card, "BQ005") && card.ControllerId == _seat && ActiveFieldCard(card) && !card.IsTapped);
            double tap = maze ? _cards.Select(card => BakuTapTarget(card.Uid)).DefaultIfEmpty(0).Max() : 0;
            foreach (var payload in seals.Where(card => Template(card)?.CategoryFlag.HasFlag(CardCategory.Character) == true))
            {
                double entry = BakuEntry(payload);
                if (entry <= 20) continue;
                double placement = Landing(area, Template(payload)) * 0.25;
                var costs = materials.Where(card => card.Card.Uid != payload.Uid).ToArray();
                for (int i = 0; i < costs.Length; i++)
                    for (int j = i + 1; j < costs.Length; j++)
                    {
                        var first = costs[i];
                        var second = costs[j];
                        int remaining = seals.Where(card => card.Uid != payload.Uid &&
                            card.Uid != first.Card.Uid && card.Uid != second.Card.Uid).Sum(Weight);
                        double value = entry + placement + Math.Min(25, tap) * 0.35 -
                            (BakuSearchValue() - BakuSearchValue(remaining)) * 0.2 -
                            (first.Loss + second.Loss) * 0.5 - 2 * (quote.ManaPayment ?? 4);
                        if (value > best.Value)
                            best = (value, payload.Uid, new[] { first.Card, second.Card });
                    }
            }
            return best;
        }

        internal double BakuFlickerSequence(string uid)
        {
            var host = Find(uid);
            if (host == null || _stack.Any(entry => entry.SourceUid == uid && entry.EffectId == "BQ070_3_QuickShuffleSpiritAnchorAndFlicker"))
                return 0;
            double save = PendingLethalTargeting(host) || CanEscapeLowestCostDestruction(host) ? 75 : 0;
            var seals = BakuSeals().ToArray();
            int anchors = seals.Count(card => IsCard(card, "BQ009"));
            if (anchors == 0) return 0;
            var transferred = _cards.Where(card => card.SealedByUid == uid && card.OwnerId == _seat).ToArray();
            int eligible = seals.Count(card => !IsCard(card, "BQ009") && BakuCouncilTransfer(card) > 0);
            int tappedMazes = _cards.Count(card => IsCard(card, "BQ005") && card.ControllerId == _seat &&
                card.IsTapped && ActiveFieldCard(card));
            double unlock = Math.Min(tappedMazes, eligible) * 8;
            double recycle = transferred.Sum(card => Math.Max(0, BakuEntry(card)) * 0.25);
            double loss = Math.Max(0, BakuSearchValue() - BakuSearchValue(BakuSealCount() - (BakuLive("BQ008") ? 2 : 1)));
            if (anchors == 1 && save == 0) return 0;
            double net = save + recycle + unlock - loss * 0.4;
            return net > 18 ? 35 + net : 0;
        }

        internal double BakuTapTarget(string targetUid)
        {
            var target = Find(targetUid);
            if (target == null || target.ControllerId != 3 - _seat || target.IsTapped || target.HasGuard ||
                target.IsHidden || target.Zone is not (CardZone.AreaZone or CardZone.AttachedZone or CardZone.AssetZone) ||
                _stack.Any(e => !IsEnemy(e) && AimsAt(e, targetUid))) return 0;
            double benefit = target.Zone == CardZone.AssetZone ? ManaDenial(target) : PersistentInfluence(target, tapOnly: true);
            if (target.ZoneDetailId == null) return benefit;
            return benefit + Math.Max(0, EntryContestSwing(target.ZoneDetailId, target, null));
        }

        internal double BakuResetRevealValue()
        {
            if (!DrawBlocked(_seat) && LibraryBudget() == 0) return 0;
            double payload = _cards.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat &&
                Template(c)?.MagicDomains.Contains(MagicDomain.Star) == true)
                .Select(c => BakuSealValue(c, fromHand: true)).DefaultIfEmpty(double.NegativeInfinity).Max();
            if (double.IsNegativeInfinity(payload)) return 0;
            int mazes = _cards.Count(c => c.ControllerId == _seat && IsCard(c, "BQ005") &&
                ActiveFieldCard(c) && c.IsTapped);
            double tap = _cards.Select(c => BakuTapTarget(c.Uid)).Where(value => value > 0)
                .OrderByDescending(value => value).Take(mazes).Sum();
            double search = Math.Max(0, BakuSearchValue(BakuSealCount() + 1) - BakuSearchValue()) * 0.35;
            return tap > 0 ? 34 + Math.Min(60, tap) + Math.Clamp(payload * 0.3, -12, 16) + search
                : Math.Clamp(payload * 0.25, 0, 18) + search;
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
