using System;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private static bool TapsSource(EffectData effect) =>
            effect.ActivateCondition?.Contains("横置本", StringComparison.Ordinal) == true;

        private static bool SimpleActivation(ZoneCardRef card, EffectData effect, int seat, bool allowCardCost = false,
            bool afterReset = false) => effect != null &&
            effect.Timing is EffectTiming.CharacterActivated or EffectTiming.CouncilActivated or EffectTiming.AttachmentActivated &&
            (allowCardCost || effect.CardCost == null) && effect.SacrificeCost == null && effect.SacrificeManyCost == null &&
            effect.CounterCost == null && string.IsNullOrEmpty(effect.TapCharacterCostFilter) &&
            (afterReset || !TapsSource(effect) || !card.IsTapped) &&
            (afterReset || effect.MaxUsesPerTurn <= 0 || Uses(card.UsedAbilityIds, card.UsedAbilityCounts, effect.TurnUseKey(seat)) < effect.MaxUsesPerTurn) &&
            (effect.MaxUsesPerGame <= 0 || Uses(card.UsedAbilityIdsGame, card.UsedAbilityCountsGame, effect.EffectId) < effect.MaxUsesPerGame);

        private static int Uses(System.Collections.Generic.List<string> ids, System.Collections.Generic.List<int> counts, string key)
        {
            int index = ids?.IndexOf(key) ?? -1;
            return index >= 0 ? counts?.ElementAtOrDefault(index) ?? 0 : 0;
        }

        private static int Amount(EffectAction action, int index) =>
            Script.IO.WebSafeText.TryParseInt(action.Args?.ElementAtOrDefault(index), out int amount) ? Math.Clamp(amount, 0, 20) : 1;

        private int OpponentActionBudget(string excluded)
        {
            int enemy = 3 - _seat;
            int budget = Math.Max(0, _snapshot?.Players?.Find(p => p?.PlayerId == enemy)?.TemporaryMana ?? 0)
                + _cards.Count(c => c.Uid != excluded && c.Zone == CardZone.AssetZone &&
                c.ZoneOwnerId == enemy && !c.IsTapped);
            if (_snapshot?.Players?.Find(p => p?.PlayerId == enemy)?.EstablishAssetCount != 0 &&
                (_opponent == null ? EnemyHand > 0 : _opponent.Hand.Any(c => !c.Card.HasUnconditionalInherentKeyword("非资产"))))
                budget++;
            var field = _cards.Where(c => c.ControllerId == enemy && c.Uid != excluded && ActiveFieldCard(c)).ToArray();
            var producers = field.SelectMany(c => Template(c)?.EffectDataList?.Where(e => SimpleActivation(c, e, enemy, allowCardCost: true))
                .Select(e => (Source: c, Effect: e, Gain: e.Actions?.Where(a => a?.Verb == ActionVerb.GrantTemporaryMana &&
                        !a.Optional && !a.ThenDependent && string.IsNullOrEmpty(a.RequirePredicate) && a.Args?.Contains("对手") != true)
                    .Sum(a => Amount(a, 0)) ?? 0)) ?? Enumerable.Empty<(ZoneCardRef Source, EffectData Effect, int Gain)>())
                .Where(row => row.Gain > row.Effect.Cost).OrderBy(row => row.Effect.Cost).ThenByDescending(row => row.Gain).ToArray();
            var used = new System.Collections.Generic.HashSet<string>();
            var tapped = new System.Collections.Generic.HashSet<string>();
            foreach (var producer in producers)
            {
                var source = producer.Source;
                var effect = producer.Effect;
                if (effect.Cost > budget || used.Contains(source.Uid) || TapsSource(effect) && tapped.Contains(source.Uid)) continue;
                if (effect.CardCost is { } payment)
                {
                    if (payment.FromZone != "本方正面附属" || payment.CostAction?.Verb != ActionVerb.Tap) continue;
                    var materials = field.Where(card => card.Uid != source.Uid && card.Zone == CardZone.AttachedZone &&
                            !card.IsTapped && !tapped.Contains(card.Uid) && Template(card) is { } template &&
                            DeckSearchFilter.Matches(payment.Filter, new CardInstance(template, card.Uid), frozenSubCategories: card.SubCategories))
                        .OrderBy(card => producers.Any(other => other.Source.Uid == card.Uid && !used.Contains(card.Uid)))
                        .Take(payment.Count).ToArray();
                    if (materials.Length < payment.Count) continue;
                    foreach (var material in materials) tapped.Add(material.Uid);
                }
                if (TapsSource(effect)) tapped.Add(source.Uid);
                used.Add(source.Uid);
                budget += producer.Gain - effect.Cost;
            }
            return budget;
        }

        private double ManaDenial(ZoneCardRef target, bool removesAsset = false)
        {
            int enemy = 3 - _seat;
            if (_phase > (_snapshot.FirstPlayerId == enemy ? ActionFirst : ActionSecond)) return 0;
            int before = OpponentActionBudget(null), after = OpponentActionBudget(target.Uid);
            string excludedAsset = removesAsset && target.Zone == CardZone.AssetZone ? target.Uid : null;
            if (after >= before && excludedAsset == null) return 0;
            if (_opponent == null) return Math.Min(18, Math.Max(0, before - after) * 7);
            var newAssets = _snapshot.Players?.Find(p => p?.PlayerId == enemy)?.EstablishAssetCount != 0
                ? _opponent.Hand.Where(c => !c.Card.HasUnconditionalInherentKeyword("非资产")).ToArray() : Array.Empty<BotKnownCard>();
            int added = newAssets.Length > 0 ? 1 : 0;
            bool CanFund(BotKnownCard option, int budget, string excluded) =>
                option.Cost <= budget - added && MeetsLoyalty(option.Card, enemy, excluded) ||
                option.Cost <= budget && newAssets.Any(asset => !ReferenceEquals(asset, option) && MeetsLoyalty(option.Card, enemy, excluded, asset.Card));
            var threats = _opponent.Hand.Where(c => c.Cost >= 0 && !c.Card.CannotBePlayedNormally &&
                !c.Card.PlayFromGraveyardOnly && CanFund(c, before, null)).ToArray();
            double denied = threats.Where(c => !CanFund(c, after, excludedAsset))
                .Select(c => Math.Min(46, 6 + c.Cost * 3 + c.Card.Power * 3 + c.Card.Strength * 2 +
                    RefillStrength(c.Card, DrawBlocked(enemy)) * 4)).DefaultIfEmpty(0).Max();
            return Math.Max(denied, Math.Min(10, Math.Max(0, before - after) * 4 + (threats.Length > 1 && before > after ? 2 : 0)));
        }

        private double PersistentInfluence(ZoneCardRef target, bool tapOnly)
        {
            if (target.ZoneDetailId == null || Template(target)?.EffectDataList is not { } effects) return 0;
            int enemy = 3 - _seat;
            int budget = OpponentActionBudget(null);
            return effects.Where(e => SimpleActivation(target, e, enemy) && e.Cost <= budget && (!tapOnly || TapsSource(e)))
                .SelectMany(e => e.Actions?.Where(a => a?.Verb == ActionVerb.PlaceToken &&
                        a.Args?.FirstOrDefault() == "势力标志" && !a.Args.Contains("对手"))
                    .Select(a => (Effect: e, Gain: Amount(a, 1))) ?? Enumerable.Empty<(EffectData Effect, int Gain)>())
                .Select(row =>
                {
                    var areas = row.Effect.Target?.Kind == TargetKind.Area
                        ? (_snapshot.AreaCards ?? new()).Where(a => a?.Uid != null).Select(a => a.Uid)
                        : new[] { target.ZoneDetailId };
                    return areas.Where(area => Pending(area, CombatManager.CombatType.Power)).Select(area =>
                    {
                        var (ours, theirs) = Marks(area);
                        var (threshold, points) = Prize(area);
                        if (threshold <= 0) return 0;
                        int left = threshold - theirs + ours;
                        var foe = _snapshot.Players?.Find(p => p?.PlayerId == enemy);
                        bool wins = foe != null && foe.ScoreTotal + points >= foe.VictoryThreshold &&
                            foe.ScoreTotal + points > (_player?.ScoreTotal ?? 0);
                        return left <= row.Gain ? wins ? 65 : 25 + points : Math.Min(8, row.Gain * 3);
                    }).DefaultIfEmpty(0).Max();
                }).DefaultIfEmpty(0).Max();
        }

        internal double ControlGain(string uid, EffectData effect)
        {
            if (effect?.Actions == null || Find(uid) is not { } target || target.IsHidden ||
                (target.ControllerId > 0 ? target.ControllerId : target.ZoneOwnerId) != 3 - _seat) return 0;
            bool tap = effect.Actions.Any(a => a?.Verb == ActionVerb.Tap);
            bool removal = effect.Actions.Any(a => a?.Verb is ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.GainControl);
            if (!tap && !removal || !removal && target.IsTapped) return 0;
            if (removal && HasBattleImmunity(target) && !tap) return 0;
            double denial = ManaDenial(target, removal);
            if (!ActiveFieldCard(target)) return denial;
            double recurring = PersistentInfluence(target, !removal);
            var template = Template(target);
            double engine = removal ? RefillStrength(template, DrawBlocked(3 - _seat)) * 5 : 0;
            if (removal && template?.EffectDataList?.Any(e => e?.Timing == EffectTiming.Continuous &&
                (e.IsAura || e.ContinuousCostMod != null || e.StaticEffects?.Count > 0)) == true) engine += 7;
            return Math.Min(75, Math.Max(denial, recurring) + engine);
        }
    }
}
