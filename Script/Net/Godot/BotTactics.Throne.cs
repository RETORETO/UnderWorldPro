using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal const string ThroneVersion = "throne-v1";
        internal const string Funds = "JC115_A_TapForTemporaryMana";
        internal const string Crest = "JC039_1_CostReduce";
        private static bool Ramp(ZoneCardRef c) => IsCard(c, "JC115") || IsCard(c, "JC039");
        private static bool BloodDomain(ZoneCardRef c) => Template(c)?.MagicDomains.Contains(MagicDomain.Blood) == true;
        private int? _blood;
        internal int BloodAssets => _blood ??= _cards.Count(c => c.ZoneOwnerId == _seat &&
            c.Zone == CardZone.AssetZone && BloodDomain(c));
        internal static bool Ambusher(ZoneCardRef c) => IsCard(c, "JC030") || IsCard(c, "JC029") || IsCard(c, "JZ024");

        internal static string[] ThroneMulligan(IReadOnlyList<ZoneCardRef> hand)
        {
            var keep = new HashSet<string>();
            void Keep(ZoneCardRef card) { if (card != null) keep.Add(card.Uid); }
            Keep(hand.FirstOrDefault(Ramp));
            Keep(hand.FirstOrDefault(c => IsCard(c, "JC030")));
            if (!hand.Any(c => IsCard(c, "JC030"))) Keep(hand.FirstOrDefault(c => IsCard(c, "JC029")));
            if (hand.Any(c => IsCard(c, "JC028")) && hand.Any(c => IsCard(c, "JC031")))
            {
                Keep(hand.First(c => IsCard(c, "JC028")));
                Keep(hand.First(c => IsCard(c, "JC031")));
            }
            // Keep two expendable Blood assets when a bat is already in hand.
            if (hand.Any(c => IsCard(c, "JC030")))
                foreach (var c in hand.Where(BloodDomain).Where(c => !keep.Contains(c.Uid))
                    .OrderByDescending(c => Template(c).Cost).Take(2)) Keep(c);
            return hand.Where(c => !keep.Contains(c.Uid)).Select(c => c.Uid).ToArray();
        }

        internal int ThroneAsset(ZoneCardRef card, IReadOnlyList<ZoneCardRef> hand)
        {
            bool high = IsCard(card, "JC036") || IsCard(card, "JZ027");
            bool spare = hand.Count(c => c.TemplateUid == card.TemplateUid) > 1;
            int value = _snapshot.TurnCount <= 3 ? 100 : 22;
            if (BloodAssets < 2 && BloodDomain(card)) value += 67;
            if (high && _snapshot.TurnCount <= 4) value += 30;
            if (BlueV2 && IsCard(card,"JC032") && !spare && _snapshot.TurnCount<=6) return value-170;
            if (spare) return value + 13;
            if (IsCard(card, "JC030")) return value - 92;
            if (Ramp(card) && _snapshot.TurnCount <= 3 && !hand.Any(c => c != card && Ramp(c))) return value - 95;
            if (IsCard(card, "JC032") || IsCard(card, "JC031") || IsCard(card, "JC028")) value -= 22;
            if (IsCard(card, "JC029")) value -= 30;
            return value;
        }

        internal int ThronePlay(ZoneCardRef c, string area)
        {
            if (Ramp(c)) return _snapshot.TurnCount <= 2 ? 108 : 9;
            if (IsCard(c, "JC033")) return -12;
            if (IsCard(c, "JC032")) return 44;
            if (area == null) return 0;
            if (IsCard(c, "JC028")) return AreaSlot(area) == 1 ? 27 : 0;
            if (IsCard(c, "JC031")) return AreaSlot(area) > 1 ? 27 : 0;
            return Ambusher(c) ? -14 : 0;
        }

        private bool ReadyRamp(string effect) => _snapshot.View?.ActivationAbilities?.Any(a =>
            a.Activatable && a.EffectId == effect) == true;
        private int ExtraRevealMana => (ReadyRamp(Funds) ? 1 : 0) + (ReadyRamp(Crest) ? 1 : 0);
        private bool BatEye(ZoneCardRef c) => IsCard(c, "JC030") && BloodAssets >= 2;
        private bool HasVictim(string area) => _field[area].Any(c => c.ControllerId == 3 - _seat &&
            Character(c) && RemainingDefense(c) <= 1 && !PreventsDamage(c));

        internal int ThroneDeploy(ZoneCardRef card, string area, int after)
        {
            if (!Ambusher(card)) return Ramp(card) || IsCard(card, "JC032") ? -85 : -25;
            var data = Template(card);
            if (data == null) return 0;
            int cost = data.Cost - _cards.Count(c => c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, "JC033"));
            bool ready = after + ExtraRevealMana >= cost && MeetsLoyalty(data);
            bool enemy = _field[area].Any(c => c.ControllerId == 3 - _seat && (Character(c) || c.IsCovert));
            int target = enemy ? 29 : 0;
            if (!IsCard(card, "JZ024") && HasVictim(area)) target += 36;
            if (!ready) return target / 3 + (enemy && cost <= after + ExtraRevealMana + 1 ? 16 : -38);
            return 86 + target + (BatEye(card) ? 42 : 0) +
                (IsCard(card, "JZ024") && EnemyHand <= 3 && enemy ? 34 : 0);
        }

        // Revisit on the affected region's investigation window. Hidden cards
        // in other regions remain unknown, including their template and cost.
        internal bool ThroneOpen(ZoneCardRef card)
        {
            if (HasPendingEnemyTarget(card.Uid)) return true;
            if (ThronePlanning && IsCard(card, "JZ024")) return OpenTracker(card);
            if (RampThreat) return true;
            string area = card.ZoneDetailId;
            var next = NextAt(area);
            if (next is not (CombatType.Investigation or CombatType.Strength)) return false;
            if (next == CombatType.Investigation && (BatEye(card) || IsCard(card, "JZ024"))) return true;
            if (!IsCard(card, "JZ024") && HasVictim(area)) return true;
            return next == CombatType.Strength && _field[area].Any(c => c.ControllerId == 3 - _seat && Character(c));
        }

        private IEnumerable<ZoneCardRef> StagedBodies() => _cards.Where(c => c.ControllerId == _seat &&
            SnapshotFilter.IsAreaCovert(c) && Ambusher(c) && _snapshot.View?.PaidRevealBlockedUids?.Contains(c.Uid) != true);

        internal int ThroneReserve()
        {
            if (_phase > CombatPower || _player == null || _snapshot.View == null) return 0;
            int extra = ExtraRevealMana;
            int available = Math.Max(0, _player.AvailableMana - _player.TemporaryMana);
            return StagedBodies().Where(c => Pending(c.ZoneDetailId, CombatType.Strength) || Pending(c.ZoneDetailId, CombatType.Investigation))
                .Select(c => (_snapshot.View.BasicPaidRevealQuotes?.GetValueOrDefault(c.Uid) ?? 0) - extra)
                .Where(cost => cost > 0 && cost <= available).DefaultIfEmpty(0).Max();
        }

        internal bool FundThronePlay(string effect, IReadOnlyList<ZoneCardRef> hand, Func<string, int?> price)
        {
            if (_player == null || _stack.Length != 0 || _phase != (_seat == _snapshot.FirstPlayerId ? ActionFirst : ActionSecond)
                || _player.EstablishAssetCount > 0 || ThroneReserve() > 0 ||
                effect == Funds && ReadyRamp(Crest)) return false;
            return hand.Any(c => (IsCard(c, "JC032") || IsCard(c, "JC031") || IsCard(c, "JZ025")) &&
                price?.Invoke(c.Uid) == _player.AvailableMana + 1 && MeetsLoyalty(Template(c)));
        }

        internal bool FundThroneReveal(string effect)
        {
            if (_player == null || _snapshot.View == null) return false;
            foreach (var c in StagedBodies().Where(ThroneOpen))
            {
                int gap = _snapshot.View.BasicPaidRevealQuotes.GetValueOrDefault(c.Uid) - _player.AvailableMana;
                if (gap > 0 && MeetsLoyalty(Template(c)) && gap <= ExtraRevealMana && (effect == Crest || !ReadyRamp(Crest))) return true;
            }
            return false;
        }
    }
}
