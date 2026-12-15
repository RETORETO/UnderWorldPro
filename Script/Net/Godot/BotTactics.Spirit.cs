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
        private static bool IsSpirit(ZoneCardRef card, PlayerCardData template = null) =>
            card != null && !card.IsCovert && !card.IsHidden &&
            (card.SpiritActive ?? (card.GrantedKeywords?.Contains("灵体") == true || !card.PrintedEffectsSuppressed &&
                (template ?? Template(card))?.HasUnconditionalInherentKeyword("灵体") == true));

        // 只用于灵体领域比较。即使本方快照保留暗藏牌面，翻正前也不贡献领域。
        private static int SpiritDomains(ZoneCardRef card) => card.IsCovert ? 0 : card.MagicDomains?.Count ?? 0;

        private int DomainBalance(string area, int controller, ISet<string> removed = null) => _cards
            .Where(c => c.ZoneDetailId == area && c.Zone is CardZone.AreaZone or CardZone.AttachedZone && removed?.Contains(c.Uid) != true)
            .Sum(c => (c.ControllerId == controller ? 1 : -1) * SpiritDomains(c));

        internal bool IncomingSpiritPreventsDamage(string area, PlayerCardData card) => area != null &&
            card.HasUnconditionalInherentKeyword("灵体") && DomainBalance(area, _seat) + card.MagicDomains.Count > 0;

        private static bool SimpleSpiritAction(EffectAction action) => action != null && !action.Optional &&
            !action.ThenDependent && !action.PauseForConfirm && string.IsNullOrEmpty(action.RequirePredicate) &&
            string.IsNullOrEmpty(action.PerTargetValueExpr) && !action.MassInArea;

        private static bool OrdinaryDamage(EffectAction action) => SimpleSpiritAction(action) &&
            action.Verb == ActionVerb.DealDamage && action.Args?.Any(arg => arg is "创伤" or "不可防止" or
                "自身" or "结附宿主" or "目标玩家自选其角色") != true;

        internal bool DamageWastedBySpirit(string targetUid, EffectData effect)
        {
            var target = Find(targetUid);
            return effect?.Actions is { Count: > 0 } actions && actions.All(OrdinaryDamage) &&
                effect.Modes?.Count is not > 0 && IsSpirit(target) && target.ZoneDetailId != null &&
                DomainBalance(target.ZoneDetailId, target.ControllerId) > 0;
        }

        internal double SpiritPlacement(string area, PlayerCardData card, int remainingMana, string sourceUid = null,
            Func<string, int?> quote = null)
        {
            if (area == null || card?.MagicDomains?.Count is not > 0) return 0;
            var source = Find(sourceUid);
            int preexisting = source?.ZoneDetailId == area ? SpiritDomains(source) : 0;
            int gained = card.MagicDomains.Count - preexisting;
            double value = SpiritSwing(area, gained, sourceUid, null, Math.Max(0, card.Strength), remainingMana, quote);
            if (Pending(area, CombatType.Strength) && card.HasUnconditionalInherentKeyword("灵体") &&
                DomainBalance(area, _seat) + gained > 0)
            {
                int exposure = Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength) - card.Strength;
                if (exposure >= card.Defense && EnemyTrauma(area) < card.Defense) value += 12;
            }
            return value;
        }

        internal double SpiritRemoval(string sourceUid, string targetUid, EffectData effect, int remainingMana,
            Func<string, int?> quote)
        {
            if (effect?.Actions is not { Count: 1 } actions || effect.Modes?.Count is > 0 ||
                !SimpleSpiritAction(actions[0])) return 0;
            var target = Find(targetUid);
            if (target?.ZoneDetailId == null || target.IsHidden || HasBattleImmunity(target)) return 0;
            var action = actions[0];
            bool displaced = action.Verb is ActionVerb.Destroy or ActionVerb.Bounce;
            bool lethal = OrdinaryDamage(action) && !PreventsDamage(target) && Amount(action, 0) >= RemainingDefense(target);
            if (!displaced && !lethal) return 0;
            string area = target.ZoneDetailId;
            bool Leaves(ZoneCardRef card) => card == target || card.AttachedToUid == targetUid;
            int loss = _field[area].Where(Leaves).Sum(c =>
                (c.ControllerId == _seat ? -1 : 1) * SpiritDomains(c));
            int battle = target.IsTapped ? 0 : Stat(target, CombatType.Strength) * (target.ControllerId == _seat ? -1 : 1);
            return SpiritSwing(area, loss, sourceUid, Leaves, battle, remainingMana, quote);
        }

        internal double MovementSpirit(string moverUid, string destination)
        {
            var mover = Find(moverUid);
            if (mover?.ZoneDetailId is not string origin || string.IsNullOrEmpty(destination) || origin == destination) return 0;
            bool Travels(ZoneCardRef card) => card == mover || card.AttachedToUid == moverUid;
            var traveling = _field[origin].Where(Travels).ToArray();
            int Side(ZoneCardRef card) => card.ControllerId == _seat ? 1 : -1;
            int domains = traveling.Sum(card => Side(card) * SpiritDomains(card));
            int battle = traveling.Where(card => !card.IsTapped).Sum(card => Side(card) * Stat(card, CombatType.Strength));
            double value = SpiritSwing(origin, -domains, moverUid, Travels, -battle, -1, null) +
                SpiritSwing(destination, domains, moverUid, null, battle, -1, null);
            if (!IsSpirit(mover) || !Character(mover) || mover.HasDamageShield || HasBattleImmunity(mover)) return value;
            int sign = Side(mover);
            int health = RemainingDefense(mover);
            bool Doomed(string area, int addedDomains, int addedBattle)
            {
                if (!Pending(area, CombatType.Strength)) return false;
                int incoming = Total(area, 3 - mover.ControllerId, CombatType.Strength) -
                    Total(area, mover.ControllerId, CombatType.Strength) - addedBattle;
                if (incoming < health) return false;
                return DomainBalance(area, mover.ControllerId) + addedDomains <= 0 || EnemyTrauma(area, mover.ControllerId) >= health;
            }
            return value + sign * ((Doomed(origin, 0, 0) ? 1 : 0) -
                (Doomed(destination, domains * sign, battle * sign) ? 1 : 0)) * TraumaBoardValue(mover);
        }

        private double SpiritSwing(string area, int domainGain, string sourceUid, Func<ZoneCardRef, bool> leaves,
            int battleGain, int remainingMana, Func<string, int?> quote)
        {
            if (domainGain == 0) return 0;
            int current = DomainBalance(area, _seat);
            int battle = Total(area, _seat, CombatType.Strength) - Total(area, 3 - _seat, CombatType.Strength) + battleGain;
            double score = 0;
            foreach (var role in _field[area].Where(c => IsSpirit(c) && Character(c) &&
                !c.HasDamageShield && !HasBattleImmunity(c) && leaves?.Invoke(c) != true))
            {
                bool own = role.ControllerId == _seat;
                bool wasProtected = own ? current > 0 : current < 0;
                bool nowProtected = own ? current + domainGain > 0 : current + domainGain < 0;
                if (wasProtected == nowProtected) continue;
                int damage = own ? -battle : battle;
                int health = RemainingDefense(role);
                double payoff = Pending(area, CombatType.Strength) && damage > 0 &&
                    Math.Min(damage, EnemyTrauma(area, role.ControllerId)) < health
                    ? damage >= health ? TraumaBoardValue(role) : 1.5 * damage : 0;
                if (!own && !nowProtected && _stack.Length == 0 && remainingMana >= 0)
                    payoff = Math.Max(payoff, FollowupAgainstSpirit(role, sourceUid, remainingMana, quote));
                score += (own == nowProtected ? 1 : -1) * Math.Min(35, payoff);
            }
            return score;
        }

        private double FollowupAgainstSpirit(ZoneCardRef role, string usedUid, int remainingMana, Func<string, int?> quote)
        {
            if ((role.Counters?.GetValueOrDefault(GameMarkers.Shield) ?? 0) > 0) return 0;
            return _cards.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && c.Uid != usedUid)
                .Where(c => _snapshot.View?.PlayTargets?.Any(targets => targets.SourceUid == c.Uid &&
                    targets.TargetUids?.Contains(role.Uid) == true) == true)
                .Select(c =>
                {
                    var spell = Template(c);
                    int cost = quote?.Invoke(c.Uid) ?? spell?.Cost ?? -1;
                    if (spell == null || spell.ExtraCost != null || cost < 0 || cost > remainingMana || !MeetsLoyalty(spell)) return 0;
                    var effect = CastEffect(spell);
                    var actions = effect?.Actions;
                    return effect?.Modes?.Count is not > 0 && actions is { Count: 1 } && OrdinaryDamage(actions[0]) &&
                        Amount(actions[0], 0) >= RemainingDefense(role) ? Math.Max(0, TraumaBoardValue(role) * 2 - cost * 3) : 0;
                }).DefaultIfEmpty(0).Max();
        }
    }
}
