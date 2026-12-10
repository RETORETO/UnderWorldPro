using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private static bool HasBattleImmunity(ZoneCardRef card) =>
            card.GrantedKeywords?.Contains("永恒") == true || (!card.PrintedEffectsSuppressed &&
                Template(card)?.HasUnconditionalInherentKeyword("永恒") == true);

        internal bool? ShouldSkipBattle(string sourceUid)
        {
            string area = Find(sourceUid)?.ZoneDetailId;
            if (string.IsNullOrEmpty(area)) return null;
            int deficit = Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength);
            return deficit > 0 && Pending(area, CombatType.Strength) && _field[area].Any(c =>
                c.ControllerId == _seat && Character(c) && !HasBattleImmunity(c) &&
                (!PreventsDamage(c) || EnemyTrauma(area) > 0));
        }

        private int EnemyTrauma(string area, int defendedSeat = 0) => _field[area].Where(c =>
            c.ControllerId == 3 - (defendedSeat == 0 ? _seat : defendedSeat) &&
            Character(c) && !c.IsTapped).Sum(c => Math.Max(0, c.GrantedAttributes?.GetValueOrDefault("创伤") ?? 0));

        private static int RemainingDefense(ZoneCardRef card) => Math.Max(1, card.CurrentDefense - card.Damage);

        internal bool PreventsTrauma(ZoneCardRef card, Func<string, PlayerCardData> templateOf = null) => card != null && _cards.Any(attachment =>
            attachment.Zone == CardZone.AttachedZone && attachment.AttachedToUid == card.Uid && ActiveFieldCard(attachment) &&
            (templateOf?.Invoke(attachment.Uid) ?? Template(attachment))?.EffectDataList?.Any(e => e?.PreventsAttachedCharacterTrauma == true) == true);

        private static double TraumaBoardValue(ZoneCardRef card) => 5 + Math.Max(0, Template(card)?.Cost ?? 0) * 2 +
            Math.Max(0, card.CurrentInvestigation) + Math.Max(0, card.CurrentStrength) + Math.Max(0, card.CurrentPower) * 2;

        private double WoundCost(ZoneCardRef victim, bool sweep)
        {
            if (PreventsTrauma(victim) || HasBattleImmunity(victim)) return 0;
            double value = TraumaBoardValue(victim);
            if (RemainingDefense(victim) <= 1 || sweep && victim.Trauma == 0) return value;
            return sweep ? 0 : value / (2 * RemainingDefense(victim));
        }

        internal double TormentVictim(string uid)
        {
            var victim = Find(uid);
            if (victim == null) return double.NegativeInfinity;
            bool sweepPossible = Secrecy(3 - _seat) >= Secrecy(_seat);
            return -WoundCost(victim, sweepPossible);
        }

        internal double Torment(string spellUid, int price)
        {
            var roles = _cards.Where(Character).ToArray();
            var foes = roles.Where(c => c.ControllerId == 3 - _seat).ToArray();
            int gap = Secrecy(_seat) - Secrecy(3 - _seat);
            int theirHand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == 3 - _seat);
            int ourScore = _cards.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && c.Uid != spellUid)
                .Select(c => Template(c) is { } card ? Math.Max(0, card.Cost) + card.SecretValue : 0).DefaultIfEmpty(0).Max();
            int theirScore = _opponent?.EstimatedDuelStrength ?? (theirHand == 0 ? 0 : 5);
            bool duelCanOccur = (theirHand > 0 || DeckSize(3 - _seat) > 0) &&
                (DeckSize(_seat) > 0 || _cards.Any(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && c.Uid != spellUid));
            // A tie awards neither player a mark under the local Secret Duel rules.
            double winChance = !duelCanOccur ? 0 : ourScore > theirScore ? 0.8 : ourScore == theirScore ? 0.35 : 0.15;
            double sweep = gap > 1 || gap > 0 && !duelCanOccur ? 1 : gap == 1 ? Math.Min(1, winChance + 0.45) : gap == 0 ? winChance : 0;
            double existing = roles.Where(c => c.Trauma > 0 && !HasBattleImmunity(c))
                .Sum(c => TraumaBoardValue(c) * (c.ControllerId == _seat ? -1 : 1));
            double chosen = foes.Select(c => (1 - sweep) * WoundCost(c, false) + sweep * WoundCost(c, true))
                .DefaultIfEmpty(0).Min();
            double value = 2 * (existing * sweep + chosen) + winChance * (gap <= 0 ? 8 : 3) - price * 2;
            return value > 5 ? 26 + value : 0;
        }

        private double ExpectedBattleLoss(string area, int deficit)
        {
            if (deficit <= 0) return 0;
            int trauma = EnemyTrauma(area);
            var victims = _field[area].Where(c => c.ControllerId == _seat && Character(c) && !HasBattleImmunity(c))
                .Select(c => (Health: RemainingDefense(c), Value: 8 + Math.Max(0, Template(c)?.Cost ?? 0) * 3
                    + Math.Max(0, c.CurrentPower) * 2, Shielded: PreventsDamage(c))).ToArray();
            int budget = Math.Min(deficit, victims.Sum(c => c.Health));
            int woundBudget = Math.Min(budget, trauma);
            var values = new double[budget + 1, woundBudget + 1];
            foreach (var victim in victims)
            {
                int wound = victim.Shielded ? victim.Health : 0;
                for (int available = budget; available >= victim.Health; available--)
                    for (int wounds = woundBudget; wounds >= wound; wounds--)
                        values[available, wounds] = Math.Max(values[available, wounds],
                            values[available - victim.Health, wounds - wound] + victim.Value);
            }
            return values[budget, woundBudget];
        }

        internal bool ImminentHandLoss(string uid)
        {
            if (_player?.EnemyEffectDiscardBlocked == true ||
                Find(uid) is not { Zone: CardZone.Hand } card || card.ZoneOwnerId != _seat) return false;
            int hand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat);
            return _stack.Any(entry => IsEnemy(entry) && (Seat == 1 ? entry.P1PendingDiscard : entry.P2PendingDiscard) >= hand);
        }

        // During the investigation window, two passes lead to the battle in the current region.
        internal double QuickBattleIntervention(string targetUid, EffectData effect, int cost)
        {
            if (_phase != CombatInvestigation || _stack.Length != 0 || effect?.Actions?.Count != 1) return 0;
            var target = Find(targetUid);
            if (target == null || target.ControllerId != 3 - _seat || target.IsTapped || !Character(target) ||
                AreaSlot(target.ZoneDetailId) <= 0 || AreaSlot(target.ZoneDetailId) != _snapshot.CombatAreaNo ||
                AgainstShield(targetUid, effect, cost).Counters > 0) return 0;
            var action = effect.Actions[0];
            bool removes = action?.Verb is ActionVerb.Destroy or ActionVerb.Bounce && !HasBattleImmunity(target);
            bool taps = action?.Verb == ActionVerb.Tap;
            bool lethal = action?.Verb == ActionVerb.DealDamage && !PreventsDamage(target) && !HasBattleImmunity(target) &&
                action.Args?.Count > 0 && Script.IO.WebSafeText.TryParseInt(action.Args[0], out int damage) && damage >= RemainingDefense(target);
            if (!removes && !taps && !lethal) return 0;
            string area = target.ZoneDetailId;
            int deficit = Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength);
            double saved = ExpectedBattleLoss(area, deficit) -
                ExpectedBattleLoss(area, deficit - Math.Max(0, Stat(target, CombatType.Strength)));
            return saved > 0 ? Math.Min(55, saved * 2) : 0;
        }
    }
}
