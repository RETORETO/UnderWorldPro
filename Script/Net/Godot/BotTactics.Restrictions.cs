using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private bool? _sorceryLocked;

        private static bool ActiveSorceryLock(ZoneCardRef card) => IsCard(card, "XQ022") &&
            !card.IsTapped && !card.IsCovert && !card.IsHidden && !card.PrintedEffectsSuppressed &&
            card.Zone == CardZone.AreaZone;

        internal bool SorceryLocked => _sorceryLocked ??= _cards.Any(ActiveSorceryLock);

        private int OwnSpellOptions(int remaining, Func<string, int?> quote)
        {
            if (remaining < 0) return 0;
            return _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat &&
                Template(c) is { } card && IsUsefulSpell(card, remaining, quote?.Invoke(c.Uid)) &&
                MeetsLoyalty(card) && HasUsefulSpellTarget(c.Uid, card));
        }

        private bool HasUsefulSpellTarget(string uid, PlayerCardData card)
        {
            var shape = BotPlayProfile.Describe(card);
            var effect = CastEffect(card);
            if (card.EffectDataList?.Where(e => e?.Timing == EffectTiming.OnSorceryCast) is { } effects &&
                effects.Any() && effects.All(BlockedDrawOnly)) return false;
            if (shape?.RequiresTarget != true || shape?.ServerDriven == true) return true;
            if (shape?.AllowsArea == true && _snapshot?.AreaCards?.Count > 0 && shape?.RequiresAreaAndCard != true) return true;
            return _snapshot?.View?.PlayTargets?.Find(p => p?.SourceUid == uid)?.TargetUids?.Any(target =>
                !DamageWastedBySpirit(target, effect) && AgainstShield(target, effect, 0).Counters == 0 &&
                (shape.Value.Side == BotBrain.TargetSide.Any || Find(target) is { } candidate &&
                    (candidate.ControllerId == _seat) == (shape.Value.Side == BotBrain.TargetSide.Own))) == true;
        }

        private static bool IsUsefulSpell(PlayerCardData card, int mana, int? price = null)
        {
            int cost = price ?? card.Cost;
            if (cost < 0 || cost > mana || card.CannotBePlayedNormally || card.PlayFromGraveyardOnly ||
                !card.CategoryFlag.HasFlag(CardCategory.Sorcery) || IsCounter(card)) return false;
            return card.EffectDataList?.Any(e => e?.Timing == EffectTiming.OnSorceryCast && CardActions(e).Any(a =>
                a?.Verb is ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.DealDamage or ActionVerb.Draw or
                    ActionVerb.Search or ActionVerb.UnsealToArea or ActionVerb.GainControl or ActionVerb.PutCardOnDeckTop)) == true;
        }

        internal double OpenSorceryWindow(string source, int payment, int mana, Func<string, int?> quote = null)
        {
            if (Find(source) is not { } blocker || !ActiveSorceryLock(blocker)) return 0;
            var locks = _cards.Where(ActiveSorceryLock).ToArray();
            if (locks.Any(c => _stack.Any(entry => !entry.IsCard && entry.SourceUid == c.Uid &&
                entry.EffectId == "XQ022_2_TapOrUntapSelfBothSides"))) return 0;
            if (locks.Any(c => c.Uid != source && _snapshot.View?.ActivationAbilities?.Any(a =>
                a?.SourceUid == c.Uid && a.Activatable && a.EffectId == "XQ022_2_TapOrUntapSelfBothSides") != true)) return 0;
            int ownOptions = OwnSpellOptions(mana - payment * locks.Length, quote);
            if (ownOptions == 0) return 0;
            int opposing = _opponent?.Hand.Count(c => !c.BlockedByLoyalty && (c.GrantedQuickPlay || c.Card.CanPlayAsResponse()) &&
                IsUsefulSpell(c.Card, _opponent.Mana, c.Cost)) ?? 0;
            return Math.Max(0, 44 + Math.Min(24, ownOptions * 9) - Math.Min(48, opposing * 16));
        }

        internal double CloseSorceryWindow(string source, int payment, int mana, Func<string, int?> quote)
        {
            if (_opponent == null || SorceryLocked || Find(source) is not { IsTapped: true } blocker ||
                !ActiveFieldCard(blocker) || mana < payment || OwnSpellOptions(mana, quote) > 0) return 0;
            int threats = _opponent.Hand.Count(c => !c.BlockedByLoyalty && IsUsefulSpell(c.Card, _opponent.Mana, c.Cost));
            return threats > 0 ? 25 + Math.Min(4, threats) * 5 : 0;
        }

        private double AttachmentImportance(ZoneCardRef attachment)
        {
            var card = Template(attachment);
            if (card?.CategoryFlag.HasFlag(CardCategory.Attachment) != true) return 0;
            double worth = Math.Max(0, card.Cost) * 1.5 + (attachment.IsTapped ? 0 :
                Math.Max(0, attachment.CurrentPower) * 2 + Math.Max(0, attachment.CurrentInvestigation) * 1.5 + Math.Max(0, attachment.CurrentStrength));
            string area = attachment.ZoneDetailId;
            var (ours, foe) = ClaimMarks(area);
            if (attachment.PrintedEffectsSuppressed || area != null &&
                (_stack.Any(entry => entry.WonAreaUid == area) || Claimable(area, ours, foe) || Claimable(area, foe, ours))) return worth;
            int controller = attachment.ControllerId;
            int hand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == controller);
            foreach (var effect in card.EffectDataList.Where(e => e != null && e.Timing is not
                (EffectTiming.OnSorceryCast or EffectTiming.EnterTrigger or EffectTiming.OnAttached)))
            {
                if (effect.Actions?.Any(a => CountsAsDraw(a)) == true && !DrawBlocked(controller)) worth += hand < 4 ? 8 : hand < 7 ? 4 : 1;
                if (effect.Actions?.Any(a => a?.Verb == ActionVerb.Discard || a?.Verb == ActionVerb.Search &&
                        a.Args?.ElementAtOrDefault(1) is "手牌" or "加入手牌" or "进场") == true) worth += 5;
                if (effect.Actions?.Any(a => a?.Verb == ActionVerb.MillTopToGraveyard) == true && DeckSize(controller) > 3)
                    worth += _snapshot.GraveyardLocked ? 0 : 2 + Math.Min(4, Grave(controller).Length / 2);
                if (effect.ContinuousCostMod != null && (!attachment.IsTapped || effect.PrereqSpec?.Kind != PrereqKind.SelfUntapped))
                    worth += Math.Min(9, hand * 2);
                if (effect.StaticEffects?.Count > 0) worth += 5;
                if (effect.ContinuousGrants?.Count > 0 || effect.PreventsAttachedCharacterTrauma ||
                    effect.GrantedAbility != null) worth += 4;
            }
            return Math.Min(36, worth);
        }

        private double SealReturn(string hostUid)
        {
            return _cards.Where(c => c.Zone == CardZone.SealedZone && c.SealedByUid == hostUid && c.OwnerId is 1 or 2)
                .Sum(c => (c.OwnerId == _seat ? 1 : -1) *
                    (_cards.Count(h => h.Zone == CardZone.Hand && h.ZoneOwnerId == c.OwnerId) < 4 ? 5 : 2));
        }

        internal double AttachmentRemovalValue(ZoneCardRef card) => AttachmentDepartureValue(card, throughHost: false);

        internal double StormAssetValue(ZoneCardRef asset, PlayerCardData storm, int price)
        {
            if (asset is not { Zone: CardZone.AssetZone } || asset.ZoneOwnerId != _seat ||
                Template(asset) is not { Cost: >= 0 } material || storm == null) return double.NegativeInfinity;
            int mana = _player?.AvailableMana ?? 0;
            if (mana < price || !MeetsLoyalty(storm))
                return double.NegativeInfinity;
            int manaLost = !asset.IsTapped && mana > price ? 1 : 0;
            var victims = _cards.Where(card => (card.Zone == CardZone.AttachedZone ||
                    card.Zone == CardZone.AreaZone && card.IsAttached) && Template(card) is { } attachment &&
                    attachment.Cost <= material.Cost && !HasBattleImmunity(card)).ToArray();
            var direct = victims.Select(card => card.Uid).ToHashSet(StringComparer.Ordinal);
            double sweep = victims.Sum(AttachmentRemovalValue) + FollowingAttachments(direct)
                .Where(card => !direct.Contains(card.Uid)).Sum(card => AttachmentDepartureValue(card, throughHost: true));
            return sweep - 7 - manaLost * 2 - price * 2;
        }

        internal double StormPlay(PlayerCardData storm, int price)
        {
            double net = _cards.Where(card => card.Zone == CardZone.AssetZone && card.ZoneOwnerId == _seat)
                .Select(card => StormAssetValue(card, storm, price)).DefaultIfEmpty(0).Max();
            return net > 2 ? 35 + Math.Min(55, net * 2) : 0;
        }

        private double AttachmentDepartureValue(ZoneCardRef card, bool throughHost)
        {
            if (card == null || !throughHost && HasBattleImmunity(card)) return 0;
            double worth = card.IsHidden ? 4 : Math.Max(2, AttachmentImportance(card));
            return (card.ControllerId == _seat ? -worth : worth) + SealReturn(card.Uid);
        }

        internal double AttachmentSacrificeSwing()
        {
            var attachments = _cards.Where(c => c.Zone == CardZone.AttachedZone || c.Zone == CardZone.AreaZone && c.IsAttached)
                .ToLookup(c => c.ControllerId);
            return attachments[_seat].Select(AttachmentRemovalValue).DefaultIfEmpty(0).Max() +
                attachments[3 - _seat].Select(AttachmentRemovalValue).DefaultIfEmpty(0).Min();
        }

        internal double AttachmentEntryRemoval(string area)
        {
            return _cards.Where(c => c.Zone == CardZone.AttachedZone && c.ControllerId == 3 - _seat && !c.IsHidden &&
                    !c.HasGuard && (c.Counters?.GetValueOrDefault(GameMarkers.Shield) ?? 0) == 0 &&
                    (Find(c.AttachedToUid)?.Zone == CardZone.CouncilZone || c.AttachedToUid == null && c.ZoneDetailId == area))
                .Select(AttachmentRemovalValue).Append(0).Max();
        }

        internal double DistrictSweep(string area, string exclude = null)
        {
            if (string.IsNullOrEmpty(area)) return 0;
            var victims = _field[area].Where(c => c.Uid != exclude && (Character(c) || c.IsCovert) && !HasBattleImmunity(c))
                .ToDictionary(c => c.Uid);
            double total = victims.Values.Sum(c => (c.ControllerId == _seat ? -1 : 1) *
                (c.IsCovert ? 6 : TraumaBoardValue(c) - (Template(c)?.EffectDataList?.Any(e => e?.Timing == EffectTiming.OnCardDied) == true ? 3 : 0))
                + SealReturn(c.Uid));
            return total + FollowingAttachments(victims.Keys).Sum(card => AttachmentDepartureValue(card, throughHost: true));
        }

        private IEnumerable<ZoneCardRef> FollowingAttachments(IEnumerable<string> hosts)
        {
            var visited = hosts.ToHashSet(StringComparer.Ordinal);
            var frontier = new Queue<string>(visited);
            var attachments = _cards.Where(c => c.Zone == CardZone.AttachedZone && c.AttachedToUid != null)
                .ToLookup(c => c.AttachedToUid);
            while (frontier.TryDequeue(out string uid))
                foreach (var card in attachments[uid])
                    if (visited.Add(card.Uid))
                    {
                        frontier.Enqueue(card.Uid);
                        yield return card;
                    }
        }

        internal double Wildfire(int price)
        {
            // The opponent may curb their least valuable eligible district.
            double curb = _snapshot.AreaMarks.Where(mark => mark != null && (_seat == 1 ? mark.P2 : mark.P1) > 0)
                .Select(mark => CurbLoss(mark.AreaUid, 1, perspective: 3 - _seat)).DefaultIfEmpty(0).Min();
            double value = AttachmentSacrificeSwing() + curb - price * 2;
            return value > 1 ? 27 + value * 2 : 0;
        }

        internal double RemovalSwing(string uid, EffectData effect, int cost = 0)
        {
            if (effect?.Actions?.Any(a => a?.Verb is ActionVerb.Destroy or ActionVerb.Bounce &&
                string.IsNullOrEmpty(a.RequirePredicate)) != true) return 0;
            var target = Find(uid);
            if (target == null || target.IsHidden || target.ControllerId <= 0) return 0;
            if (HasBattleImmunity(target)) return 0;
            int sign = target.ControllerId == _seat ? -1 : 1;
            double value = sign * AttachmentImportance(target);
            value += FollowingAttachments(new[] { uid }).Sum(card => AttachmentDepartureValue(card, throughHost: true));
            foreach (var seal in _cards.Where(c => c.Zone == CardZone.SealedZone && c.SealedByUid == uid && c.OwnerId > 0))
                value += seal.OwnerId == _seat ? 5 : -5;
            if (target.OwnerId == 3 - _seat && effect.Actions.Any(action => action?.Verb == ActionVerb.Destroy &&
                string.IsNullOrEmpty(action.RequirePredicate)))
            {
                var recovery = EnemyGraveRecovery(target, removedSource: uid);
                if (recovery != null) value -= recovery.Confidence * (recovery.EntersTapped ? 4 : 10);
                else if (EnemyGraveRecovery(target, removedSource: uid, nextWindow: true) is { } next)
                    value -= next.Confidence * (next.EntersTapped ? 2 : NextFirstSeat == 3 - _seat ? 6 : 4);
            }
            return Math.Clamp(value + OpenSorceryWindow(uid, cost, _player?.AvailableMana ?? 0), -30, 45);
        }
    }
}
