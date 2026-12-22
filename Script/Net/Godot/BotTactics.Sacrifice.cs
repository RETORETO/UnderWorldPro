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
        internal double MaterialLoss(ActivationPaymentSnap payment)
        {
            var card = Find(payment.Uid);
            if (card == null) return 5;
            if (payment.Verb == ActionVerb.RemoveCounter)
                return payment.Count * (card.Counters?.GetValueOrDefault(payment.Marker) == payment.Count ? 2.0 : 1.0);
            if (payment.Verb == ActionVerb.Tap)
                return card.IsTapped ? 0 : Math.Max(0, EntryContestSwing(card.ZoneDetailId, card, null)) +
                    Stat(card, CombatType.Strength) + Stat(card, CombatType.Power);
            if (card.Zone == CardZone.AssetZone) return 9 + (card.IsTapped ? 0 : 8);
            if (_archetype == "yellow-purple-baku" && card.Zone == CardZone.SealedZone)
                return -BakuCouncilTransfer(card);
            if (card.Zone == CardZone.Hand) return Math.Max(0, Template(card)?.Cost ?? 0) + 4;
            return TraumaBoardValue(card) + AttachmentImportance(card);
        }

        internal IEnumerable<(Dictionary<ActivationCostSlot, ActivationPaymentSnap[]> Materials, double Loss, int? Variable)>
            ActivationPlans(string source, string effectId, string target, IEnumerable<ActivationCostOptions> options)
        {
            var plans = new List<(Dictionary<ActivationCostSlot, ActivationPaymentSnap[]> Materials, double Loss)> { (new(), 0) };
            int? variable = null;
            foreach (var option in options)
            {
                if (option.Slot == ActivationCostSlot.VariableMana)
                {
                    // The cluster's existing card-selection strategy also determines the useful X.
                    if (effectId != "BQ059_4_RecruitByPrintedCost") yield break;
                    variable = IsRevival(_archetype) && TapToKeepDistrict(source)
                        ? 0 : ClusterRecruit(source, option.Amount, 0).Cost;
                    continue;
                }
                double PaymentLoss(ActivationPaymentSnap payment) =>
                    _archetype == RadioStyle && option.Slot == ActivationCostSlot.Cards &&
                    effectId is RadioCurb or RadioReturn && Find(payment.Uid) is { } handCard
                        ? -RadioMaterial(handCard, effectId, _player?.AvailableMana ?? 0)
                        : MaterialLoss(payment);
                var candidates = option.Candidates.Where(card => !option.ExcludesTarget || card.Uid != target)
                    .OrderBy(PaymentLoss).ToArray();
                var next = new List<(Dictionary<ActivationCostSlot, ActivationPaymentSnap[]> Materials, double Loss)>();
                foreach (var plan in plans)
                {
                    var paid = plan.Materials.Values.SelectMany(cards => cards).Select(card => card.Uid).ToHashSet();
                    var available = candidates.Where(card => !paid.Contains(card.Uid)).ToArray();
                    ActivationPaymentSnap[] Pick(string omitted)
                    {
                        var result = new List<ActivationPaymentSnap>();
                        int remaining = option.Amount;
                        foreach (var card in available.Where(card => card.Uid != omitted))
                        {
                            int used = option.Split ? Math.Min(card.Count, remaining) :
                                option.Slot == ActivationCostSlot.Markers ? remaining : 1;
                            if (used <= 0) continue;
                            result.Add(option.Split ? card with { Count = used } : card);
                            remaining -= used;
                            if (remaining == 0) return result.ToArray();
                        }
                        return null;
                    }
                    var baseline = Pick(null);
                    if (baseline == null) continue;
                    var alternatives = baseline.Select(card => Pick(card.Uid)).Where(cards => cards != null);
                    foreach (var pick in alternatives.Prepend(baseline))
                        next.Add((new(plan.Materials) { [option.Slot] = pick }, plan.Loss + pick.Sum(PaymentLoss)));
                }
                plans = next.OrderBy(plan => plan.Loss).Take(5).ToList();
            }
            foreach (var plan in plans)
                yield return (plan.Materials, plan.Loss, variable);
        }

        internal sealed record SacrificeRoute(string Area, int Price, string[] Victims, double Value);

        internal IEnumerable<SacrificeRoute> SacrificeDiscountRoutes(PlayerCardData entrant, SacrificeDiscountSnap quote, int mana)
        {
            if (quote.PerCard <= 0 || quote.BaseCost <= mana || entrant.Defense <= 0) return Array.Empty<SacrificeRoute>();
            int needed = (int)Math.Ceiling((quote.BaseCost - mana) / (double)quote.PerCard);
            int price = Math.Max(0, quote.BaseCost - needed * quote.PerCard);
            double Loss(ZoneCardRef card) => TraumaBoardValue(card) + AttachmentImportance(card) + (card.IsTapped ? -2 : 0);
            bool Engine(ZoneCardRef card) => RefillStrength(Template(card), ignoreDraws: false) > 0 ||
                Template(card)?.EffectDataList?.Any(effect => effect != null &&
                    (effect.IsAura || effect.ContinuousCostMod != null || effect.Timing is EffectTiming.OnTurnStarted or EffectTiming.OnTurnEnded ||
                     SimpleActivation(card, effect, _seat) && effect.Actions?.Any(action => action?.Verb is ActionVerb.PlaceToken or
                         ActionVerb.Destroy or ActionVerb.GrantTemporaryMana or ActionVerb.Search) == true)) == true;
            var candidates = quote.Candidates.Select(Find).Where(card => card != null && card.ControllerId == _seat &&
                    ActiveFieldCard(card) && !HasBattleImmunity(card) && !Engine(card) &&
                    !_cards.Any(other => other.AttachedToUid == card.Uid || other.SealedByUid == card.Uid))
                .DistinctBy(card => card.Uid).OrderBy(Loss).ThenBy(card => card.Uid, StringComparer.Ordinal).Take(9).ToArray();
            if (candidates.Length < needed) return Array.Empty<SacrificeRoute>();
            var best = new Dictionary<string, SacrificeRoute>(StringComparer.Ordinal);
            bool ownFirst = _snapshot.FirstPlayerId == _seat;
            bool entersTapped = entrant.HasUnconditionalInherentKeyword("迟缓");
            int Added(CombatType type) => entersTapped ? 0 : PrintedStat(entrant, type, ownFirst);
            double body = entrant.Defense + Added(CombatType.Strength) * 2 + Added(CombatType.Power) * 3 +
                Added(CombatType.Investigation);
            for (int mask = 1; mask < 1 << candidates.Length; mask++)
            {
                if (System.Numerics.BitOperations.PopCount((uint)mask) != needed) continue;
                var victims = candidates.Where((_, index) => (mask & (1 << index)) != 0).ToArray();
                double priceInCards = victims.Sum(Loss);
                if (priceInCards >= body + 7) continue;
                var removed = victims.Select(victim => victim.Uid).ToHashSet(StringComparer.Ordinal);
                foreach (var region in _snapshot.AreaCards)
                {
                    string area = region?.Uid;
                    if (string.IsNullOrEmpty(area) || _stack.Any(entry => entry.WonAreaUid == area)) continue;
                    int Lost(string uid, CombatType type) => victims.Where(card => card.ZoneDetailId == uid && !card.IsTapped)
                        .Sum(card => Stat(card, type));
                    int Gap(string uid, CombatType type) => Total(uid, _seat, type) - Total(uid, 3 - _seat, type);
                    int danger = -Gap(area, CombatType.Strength) + Lost(area, CombatType.Strength) - Added(CombatType.Strength);
                    bool spirit = entrant.HasUnconditionalInherentKeyword("灵体") &&
                        DomainBalance(area, _seat, removed) + entrant.MagicDomains.Count > 0 && EnemyTrauma(area) < entrant.Defense;
                    if (Pending(area, CombatType.Strength) && danger >= entrant.Defense && !spirit &&
                        !entrant.HasUnconditionalInherentKeyword("永恒")) continue;
                    bool ruinsContest = false;
                    foreach (string origin in victims.Select(victim => victim.ZoneDetailId).Where(uid => uid != null).Distinct())
                    {
                        int After(CombatType type) => Gap(origin, type) - Lost(origin, type) + (origin == area ? Added(type) : 0);
                        if (Pending(origin, CombatType.Strength) && Gap(origin, CombatType.Strength) > 0 && After(CombatType.Strength) <= 0 ||
                            Pending(origin, CombatType.Power) && (ClaimSwing(origin, Gap(origin, CombatType.Power), After(CombatType.Power)) < -5 ||
                                 Gap(origin, CombatType.Power) > 0 && After(CombatType.Power) <= 0))
                        {
                            ruinsContest = true;
                            break;
                        }
                    }
                    if (ruinsContest) continue;
                    double value = body - priceInCards - price +
                        Landing(area, Added(CombatType.Investigation), Added(CombatType.Strength), Added(CombatType.Power), removed: removed);
                    if (!best.TryGetValue(area, out var current) || value > current.Value)
                        best[area] = new SacrificeRoute(area, price, victims.Select(victim => victim.Uid).ToArray(), value);
                }
            }
            return best.Values;
        }
    }
}
