using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Script.Net.Godot
{
    // Adapt the upstream choice policy to server-supplied candidates and the BOT's filtered view.
    internal sealed class BotChoicePolicy
    {
        private readonly ChoiceRequest _request;
        private readonly GameSnapshot _snapshot;
        private readonly int _seat;
        private readonly Func<string, int?> _costOf;
        private readonly Func<string, PlayerCardData> _templateOf;
        private readonly Func<string, string, EffectData> _effectOf;
        private readonly Func<ZoneCardRef, int> _acquisitionBonus;
        private readonly BotDifficulty _difficulty;

        internal BotChoicePolicy(ChoiceRequest request, GameSnapshot snapshot, int seat, Func<string, int?> costOf,
            Func<string, PlayerCardData> templateOf, Func<string, string, EffectData> effectOf,
            Func<ZoneCardRef, int> acquisitionBonus, BotDifficulty difficulty)
        {
            _request = request;
            _snapshot = snapshot;
            _seat = seat;
            _costOf = costOf;
            _templateOf = templateOf;
            _effectOf = effectOf;
            _acquisitionBonus = acquisitionBonus;
            _difficulty = difficulty;
        }

        private EffectData Effect => string.IsNullOrEmpty(_request.SourceUid) || string.IsNullOrEmpty(_request.SourceEffectId)
            ? null : _effectOf?.Invoke(_request.SourceUid, _request.SourceEffectId);

        private PlayerSnapshot Player => _snapshot?.Players?.Find(p => p?.PlayerId == _seat);

        private ZoneCardRef Card(string uid) => _request.OptionCardRefs?.Find(c => c?.Uid == uid)
            ?? _snapshot?.Zones?.Find(c => c?.Uid == uid);

        private int? Cost(string uid)
        {
            var cost = _templateOf?.Invoke(uid)?.Cost ?? _costOf?.Invoke(uid);
            return cost is >= 0 ? cost : null;
        }

        // Preserve cheap, useful plays and cards that can build the opening resources.
        private double HandValue(string uid)
        {
            var template = _templateOf?.Invoke(uid);
            int? cost = Cost(uid);
            if (cost == null && template == null) return 2;
            int playCost = cost ?? 9;
            int mana = Player?.AvailableMana ?? 3;
            double value = 5 - Math.Max(0, playCost - Math.Max(2, mana)) * 1.5;
            if (template == null) return value;
            if (_difficulty == BotDifficulty.Hard)
            {
                if (template.CanPlayAsResponse() && playCost <= Math.Max(2, mana)) value += 3;
                if (template.CannotBePlayedNormally) value -= 4;
            }
            if ((template.CategoryFlag & CardCategory.Character) != 0) value += 2;
            value += (template.Investigation + template.Strength + template.Power) * 0.5;
            if (template.EffectDataList?.Any(effect => effect?.Actions?.Any(action => action?.Verb == ActionVerb.Draw) == true) == true)
                value += 2;
            if (!string.IsNullOrEmpty(template.UniqueField) && _snapshot?.Zones?.Any(permanent => permanent != null
                && permanent.Uid != uid && permanent.ControllerId == _seat && permanent.TemplateUid == template.UID
                && permanent.Zone == CardZone.AreaZone) == true)
                value -= 6;
            var card = Card(uid);
            if (card != null && !card.IsHidden && (card.ZoneOwnerId <= 0 || card.ZoneOwnerId == _seat))
                value += (_acquisitionBonus?.Invoke(card) ?? 0) / 2.0;
            return value;
        }

        private double BoardValue(string uid)
        {
            var card = Card(uid);
            var template = _templateOf?.Invoke(uid);
            if (card?.IsHidden == true) return 1;
            double value = Math.Max(1, Cost(uid) ?? card?.CurrentPower ?? 1);
            if (card != null)
                value += (card.CurrentPower + card.CurrentInvestigation + card.CurrentStrength) * 0.5;
            if (template != null && (template.CategoryFlag & CardCategory.Token) != 0) value *= 0.5;
            return value;
        }

        internal void Predict(ChoiceResult result)
        {
            var cards = _request.OptionUids ?? new List<string>();
            foreach (var (uid, value) in cards.Select(uid => (uid, value: HandValue(uid))).OrderByDescending(card => card.value))
            {
                if (value > 1) result.SelectedUids.Add(uid);
                else result.BottomUids.Add(uid);
            }
        }

        internal IEnumerable<string> OrderForBottom(IEnumerable<string> cards) => cards.OrderBy(BoardValue);

        internal IEnumerable<string> OrderHand(IEnumerable<string> cards, bool discard)
            => discard ? cards.OrderBy(HandValue) : cards.OrderByDescending(HandValue);

        internal void RevealForDiscount(ChoiceResult result)
        {
            int remaining = Cost(_request.SourceUid) ?? int.MaxValue;
            int max = _request.NumberMax > 0 ? _request.NumberMax : _request.OptionUids?.Count ?? 0;
            var eligible = (_request.OptionUids ?? new List<string>()).Select((uid, index) =>
                    (Uid: uid, Discount: _request.OptionCostDiscounts.ElementAtOrDefault(index)))
                .Where(card => card.Discount > 0).OrderByDescending(card => card.Discount).ThenBy(card => HandValue(card.Uid));
            foreach (var card in eligible.Take(max))
            {
                if (remaining <= 0) break;
                result.SelectedUids.Add(card.Uid);
                remaining -= card.Discount;
            }
            result.Confirmed = true;
        }

        internal IEnumerable<string> OrderTargets(IEnumerable<string> cards)
            => cards.OrderByDescending(TargetScore);

        internal int PlayerTarget()
        {
            var players = _request.OptionPlayerIds;
            if (players == null || players.Count == 0) return -1;
            var actions = Effect?.Actions;
            var side = BotPlayProfile.TargetSideForActions(actions);
            if (side == BotBrain.TargetSide.Any)
            {
                if (HasVerb(actions, ActionVerb.Discard) || HasVerb(actions, ActionVerb.BribeOrSacrifice))
                    side = BotBrain.TargetSide.Enemy;
                else if (HasVerb(actions, ActionVerb.Draw)) side = BotBrain.TargetSide.Own;
            }
            return side switch
            {
                BotBrain.TargetSide.Own when players.Contains(_seat) => _seat,
                BotBrain.TargetSide.Enemy => players.FirstOrDefault(seat => seat != _seat, players[0]),
                _ => players[0],
            };
        }

        internal IEnumerable<int> CurbOrder() => Enumerable.Range(0, _request.OptionUids?.Count ?? 0)
            .OrderBy(index => CurbLoss(_request.OptionUids[index]));

        private int CurbLoss(string uid)
        {
            var marks = _snapshot?.AreaMarks?.Find(area => area?.AreaUid == uid);
            if (marks == null) return 0;
            int ours = _seat == 1 ? marks.P1 : marks.P2;
            int theirs = _seat == 1 ? marks.P2 : marks.P1;
            int margin = ours - theirs;
            foreach (var card in _snapshot.Zones ?? new List<ZoneCardRef>())
            {
                if (card == null || card.Zone != CardZone.AreaZone || card.ZoneDetailId != uid || card.IsTapped) continue;
                int power = card.IsCovert ? (card.CovertPowerSuppressed ? 0 : 1) : card.CurrentPower;
                margin += card.ControllerId == _seat ? power : -power;
            }
            // Protect districts where friendly counters can change the next outcome.
            return margin >= -1 ? 5 + ours : ours;
        }

        private double TargetScore(string uid)
        {
            var actions = Effect?.Actions;
            var card = Card(uid);
            if (_request.PickIsSacrifice || _request.RequestKind == ChoiceRequest.Kind.SelectActivationCost)
                return -BoardValue(uid);
            if (_request.RequestKind == ChoiceRequest.Kind.SelectDeckCard)
            {
                bool enemyLibrary = card?.ZoneOwnerId > 0 && card.ZoneOwnerId != _seat;
                bool putsIntoPlay = actions?.Any(action => action?.Verb == ActionVerb.Search
                    && action.Args?.Count > 1 && action.Args[1] is "进场" or "暗藏进场" or "结附") == true;
                return enemyLibrary || putsIntoPlay ? BoardValue(uid) : HandValue(uid);
            }
            if (_request.RequestKind == ChoiceRequest.Kind.SelectHandCard)
            {
                // Remove the best opposing card, or preserve useful cards when paying with our own hand.
                if (HasVerb(actions, ActionVerb.Discard))
                    return card?.ZoneOwnerId > 0 && card.ZoneOwnerId != _seat ? HandValue(uid) : -HandValue(uid);
                if (actions?.Any(action => action?.Verb == ActionVerb.Seal && action.Args?.Count > 0 && action.Args[0] == "手牌") == true)
                    return -HandValue(uid) + ((_templateOf?.Invoke(uid)?.MagicDomains?.Contains(MagicDomain.Star) == true) ? 4 : 0);
                return HandValue(uid);
            }
            if (HasVerb(actions, ActionVerb.UnsealToArea) && card?.Zone is CardZone.SealedZone or CardZone.Graveyard or CardZone.HeadquartersZone)
                return BoardValue(uid);
            var side = BotPlayProfile.TargetSideForActions(actions);
            if (side == BotBrain.TargetSide.Any && HasVerb(actions, ActionVerb.Tap)) side = BotBrain.TargetSide.Enemy;
            if (card == null) return 0;
            int controller = card.ControllerId > 0 ? card.ControllerId : card.ZoneOwnerId;
            if (side == BotBrain.TargetSide.Any)
                return card.Zone.IsGraveyardLike() || card.Zone == CardZone.SealedZone ? HandValue(uid) : 0;
            if (controller <= 0) return 0;
            return ((controller == _seat) == (side == BotBrain.TargetSide.Own) ? 1 : -1) * BoardValue(uid);
        }

        internal int Mode()
        {
            var effect = Effect;
            return Enumerable.Range(0, _request.OptionLabels?.Count ?? 0)
                .Where(index => _request.OptionDisabled == null || index >= _request.OptionDisabled.Count
                    || _request.OptionDisabled[index])
                .OrderByDescending(index => ModeScore(effect?.ModeAt(index)?.Actions))
                .DefaultIfEmpty(-1).First();
        }

        internal int Number()
        {
            int min = _request.NumberMin;
            int max = Math.Max(min, _request.NumberMax);
            int fallback = Math.Clamp(_request.NumberDefault, min, max);
            if (_request.SourceEffectId != "XG020_2_ChoosePrintedCost" || _snapshot?.Zones == null) return fallback;

            // Use seen opposing cards and next-turn resources to pick a useful cost band for 禁令.
            int foe = _seat == 1 ? 2 : 1;
            var occupied = _snapshot.Zones.Where(card => card?.ControllerId == _seat && card.RememberedPrintedCost.HasValue
                && card.TemplateUid?.StartsWith("XG020_", StringComparison.Ordinal) == true).Select(card => card.RememberedPrintedCost.Value).ToHashSet();
            int permanentMana = _snapshot.Zones.Count(card => card?.Zone == CardZone.AssetZone && card.ZoneOwnerId == foe);
            int usable = Math.Max(permanentMana, _snapshot.Players?.Find(p => p?.PlayerId == foe)?.AvailableMana ?? 0) + 1;
            return _snapshot.Zones.Where(card => card != null && !card.IsHidden && !string.IsNullOrEmpty(card.TemplateUid)
                    && (card.ControllerId == foe || card.ZoneOwnerId == foe))
                .Select(card => (Card: card, Cost: Cost(card.Uid)))
                .Where(candidate => candidate.Cost is int cost && cost >= min && cost <= Math.Min(max, usable) && !occupied.Contains(cost))
                .GroupBy(candidate => candidate.Cost.Value)
                .OrderByDescending(group => group.Sum(candidate => BoardValue(candidate.Card.Uid)))
                .ThenBy(group => Math.Abs(group.Key - usable))
                .Select(group => group.Key).DefaultIfEmpty(Math.Clamp(usable, min, max)).First();
        }

        private double ModeScore(IEnumerable<EffectAction> actions)
        {
            if (actions == null) return 0;
            double value = 0;
            foreach (var action in actions)
            {
                value += action?.Verb switch
                {
                    ActionVerb.Destroy => 7,
                    ActionVerb.DealDamage or ActionVerb.Seal or ActionVerb.Bounce => 4,
                    ActionVerb.Draw or ActionVerb.DrawTo => LibraryBudget() > 0 ? 4 : -8,
                    ActionVerb.Gain or ActionVerb.Untap => 2,
                    _ => 0,
                };
            }
            return value;
        }

        private int LibraryBudget()
        {
            if (_snapshot?.Zones == null) return int.MaxValue;
            int deckCount = _snapshot.Zones.Count(c => c?.Zone == CardZone.Deck && c.ZoneOwnerId == _seat);
            if (deckCount == 0 && _snapshot.View?.ViewerPlayerId != _seat) return int.MaxValue;
            return Math.Max(0, deckCount - 2);
        }

        private int HandCount() => _snapshot?.Zones?.Count(c => c?.Zone == CardZone.Hand && c.ZoneOwnerId == _seat) ?? 0;

        private int DrawCount(EffectData effect)
        {
            int drawCount = 0;
            if (effect?.Actions == null) return drawCount;
            foreach (var action in effect.Actions)
            {
                if (action?.Verb is not (ActionVerb.Draw or ActionVerb.DrawTo)) continue;
                int count = 1;
                if (action.Args?.Count > 0 && int.TryParse(action.Args[0], out int number)) count = Math.Max(0, number);
                drawCount += action.Verb == ActionVerb.DrawTo ? Math.Max(0, count - HandCount()) : count;
            }
            return drawCount;
        }

        internal bool WantsOptionalPayment()
        {
            var effect = Effect;
            if (effect == null) return true;
            int draw = DrawCount(effect);
            if (draw > LibraryBudget()) return false;
            return effect.OptionalPayUsesRenown || effect.OptionalPayCost == 0 || Player == null ||
                Player.AvailableMana >= effect.OptionalPayCost + (draw > 0 && HandCount() >= 3 ? 1 : 0);
        }

        internal void OrderTriggers(ChoiceResult result)
        {
            int budget = LibraryBudget();
            var pending = Enumerable.Range(0, _request.OptionUids?.Count ?? 0).Select(index =>
            {
                string id = _request.OptionEffectIds?.ElementAtOrDefault(index);
                var effect = !string.IsNullOrEmpty(id) ? _effectOf?.Invoke(_request.OptionUids[index], id) : null;
                return (Index: index, Effect: effect, Draw: DrawCount(effect), Forced: _request.OptionForced?.ElementAtOrDefault(index) == true);
            }).ToArray();
            budget -= pending.Where(trigger => trigger.Forced).Sum(trigger => trigger.Draw);
            foreach (var trigger in pending.OrderBy(trigger => ModeScore(trigger.Effect?.Actions)))
            {
                if (!trigger.Forced && trigger.Draw > 0 && trigger.Draw > budget) continue;
                result.SelectedIndices.Add(trigger.Index);
                if (!trigger.Forced) budget -= trigger.Draw;
            }
            // An empty order means all candidates in the protocol; explicitly decline an all-optional remainder.
            result.Cancelled = pending.Length > 0 && result.SelectedIndices.Count == 0 && !_request.ForceChoice;
        }

        private sealed class DamageTarget
        {
            public string Uid;
            public int Health;
            public int Guard;
            public bool PreventsDamage;
            public bool PreventsTrauma;
            public double Priority;
            public int Damage;
            public int Trauma;
        }

        internal void AssignDamage(ChoiceResult result)
        {
            if (_request.OptionUids == null || _request.Amount <= 0) return;
            int remaining = _request.Amount;
            int convertible = Math.Max(0, _request.TraumaCapacity);
            var targets = _request.OptionUids.Select((uid, index) => (uid, index)).Where(pair => !string.IsNullOrEmpty(pair.uid))
                .DistinctBy(pair => pair.uid).Select(pair => DamageCandidate(pair.uid, pair.index))
                .OrderByDescending(target => target.Priority).ToArray();
            if (targets.Length == 0) return;

            foreach (var target in targets)
            {
                target.Damage = Math.Min(target.Guard, remaining);
                remaining -= target.Damage;
            }
            bool guardMet = targets.All(target => target.Damage >= target.Guard);
            foreach (var target in targets)
            {
                int need = Math.Max(0, target.Health - (target.PreventsDamage ? 0 : target.Damage));
                if (need == 0 || need > remaining) continue;
                if (target.PreventsDamage || (!guardMet && target.Guard == 0))
                {
                    if (target.PreventsTrauma || need > convertible) continue;
                    target.Trauma = need;
                    convertible -= need;
                }
                else target.Damage += need;
                remaining -= need;
            }

            // Put residual points on a target that can still be hurt, including durable trauma on survivors.
            foreach (var target in targets)
            {
                if (target.PreventsTrauma) continue;
                int effective = target.Trauma + (target.PreventsDamage ? 0 : target.Damage);
                if (effective >= target.Health) continue;
                int trauma = Math.Min(Math.Min(remaining, convertible), target.Health - effective);
                target.Trauma += trauma;
                convertible -= trauma;
                remaining -= trauma;
            }
            var sink = targets.FirstOrDefault(target => (guardMet || target.Guard > 0) && !target.PreventsDamage
                && target.Damage + target.Trauma < target.Health)
                ?? targets.FirstOrDefault(target => (guardMet || target.Guard > 0) && !target.PreventsDamage)
                ?? targets.First(target => guardMet || target.Guard > 0);
            sink.Damage += remaining;

            foreach (var target in targets)
            {
                if (target.Damage + target.Trauma == 0) continue;
                result.SelectedUids.Add(target.Uid);
                result.SelectedAmounts.Add(target.Damage);
                if (_request.TraumaCapacity > 0) result.SelectedTraumaAmounts.Add(target.Trauma);
            }
        }

        private DamageTarget DamageCandidate(string uid, int index)
        {
            var card = Card(uid);
            int health = Math.Max(1, (card?.CurrentDefense ?? 1) - (card?.Damage ?? 0));
            bool preventsDamage = SpiritProtection(card);
            bool preventsTrauma = _snapshot?.Zones?.Any(attachment => attachment != null && !attachment.IsHidden
                && !attachment.IsCovert && !attachment.PrintedEffectsSuppressed && attachment.AttachedToUid == uid && uid != null
                && _templateOf?.Invoke(attachment.Uid)?.EffectDataList?.Any(effect => effect?.PreventsAttachedCharacterTrauma == true) == true) == true;
            return new DamageTarget
            {
                Uid = uid,
                Health = health,
                Guard = Math.Max(0, _request.GuardAmounts?.ElementAtOrDefault(index) ?? 0),
                PreventsDamage = preventsDamage,
                PreventsTrauma = preventsTrauma,
                Priority = preventsDamage && (preventsTrauma || _request.TraumaCapacity < health) ? 0 : BoardValue(uid) / health,
            };
        }

        private bool SpiritProtection(ZoneCardRef card)
        {
            if (card == null || card.IsCovert || card.IsHidden || string.IsNullOrEmpty(card.ZoneDetailId)) return false;
            bool spirit = card.GrantedKeywords?.Contains("灵体") == true || (!card.PrintedEffectsSuppressed
                && _templateOf?.Invoke(card.Uid)?.HasUnconditionalInherentKeyword("灵体") == true);
            if (!spirit || _snapshot?.Zones == null) return false;
            int own = 0, enemy = 0;
            foreach (var candidate in _snapshot.Zones)
            {
                if (candidate == null || (candidate.Zone is not (CardZone.AreaZone or CardZone.AttachedZone))) continue;
                var host = string.IsNullOrEmpty(candidate.AttachedToUid) ? null : Card(candidate.AttachedToUid);
                if ((host?.ZoneDetailId ?? candidate.ZoneDetailId) != card.ZoneDetailId) continue;
                int count = candidate.MagicDomains?.Count ?? 0;
                if (candidate.ControllerId == card.ControllerId) own += count;
                else enemy += count;
            }
            return own > enemy;
        }

        private static bool HasVerb(IEnumerable<EffectAction> actions, ActionVerb verb)
            => actions?.Any(action => action?.Verb == verb) == true;
    }
}
