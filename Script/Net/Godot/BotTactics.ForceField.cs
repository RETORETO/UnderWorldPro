using System;
using System.Linq;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        // Only a visible, pending destruction of a live Mind discount can close
        // the payment window. A third relic may absorb one loss for free.
        private bool LosingFieldDiscount(int price)
        {
            if (_stack.Length == 0 || price < 0 || price > _player.AvailableMana) return false;
            int lost = _cards.Count(c => c.ControllerId == _seat && ActiveFieldCard(c) &&
                IsCard(c, "XG006") && !c.IsTapped && c.RememberedMagicDomain == MagicDomain.Mind &&
                _stack.Any(e => IsEnemy(e) && !e.FaceDown &&
                    e.EffectId == "JC043_1_DestroyAttachmentOnCouncilOrArea" &&
                    e.Targets?.Any(t => t.CardUid == c.Uid) == true && !ProjectedStack.Skipped.Contains(e)));
            if (lost == 0) return false;
            int increase = Math.Max(0, 2 - MindRelics + lost) - Math.Max(0, 2 - MindRelics);
            return increase > 0 && price + increase > _player.AvailableMana - _player.TemporaryMana;
        }

        internal int ForceFieldValue(string uid, int price)
        {
            var role = Find(uid);
            if (role == null || role.ControllerId != 3 - _seat || role.IsTapped ||
                role.IsCovert || role.IsHidden || !Character(role) || role.ZoneDetailId == null) return 0;
            string area = role.ZoneDetailId;
            bool expiring = LosingFieldDiscount(price);
            if (_stack.Length != 0 && (!expiring || _stack.Any(e => e.WonAreaUid == area) ||
                ProjectedStack.Cards.TryGetValue(uid, out var pending) && (pending.Tapped || pending.Departure != null)))
                return 0;

            // A later district's investigation starts after the previous district's
            // power contest. BeforeLocalContest also handles skipped contests.
            bool Window(CombatType type) => expiring ? Pending(area, type) : BeforeLocalContest(area, type);
            int foe = 3 - _seat;
            int score = 0;
            if (Window(CombatType.Investigation))
            {
                int eye = Stat(role, CombatType.Investigation);
                int gap = Total(area, foe, CombatType.Investigation) - Total(area, _seat, CombatType.Investigation);
                if (eye > 0 && gap >= 0 && gap <= eye) score = gap == 0 ? 98 : 82;
            }
            if (Window(CombatType.Strength))
            {
                int knife = Stat(role, CombatType.Strength);
                int gap = Total(area, foe, CombatType.Strength) - Total(area, _seat, CombatType.Strength);
                bool protect = _field[area].Any(c => c.ControllerId == _seat && Character(c) && !PreventsDamage(c));
                if (knife > 0 && gap >= 0 && (protect && gap > 0 || gap < knife))
                    score = Math.Max(score, protect && gap > 0 ? 106 : 66);
            }
            if (Window(CombatType.Power))
            {
                int power = PowerWithInitiative(role, _snapshot.FirstPlayerId);
                if (power > 0)
                {
                    int lead = SilverPower(area, _seat) - SilverPower(area, foe);
                    double swing = ClaimSwing(area, lead, lead + power);
                    score = Math.Max(score, 40 + Math.Min(10, power * 4) + (int)Math.Max(0, swing));
                }
            }
            return score;
        }
    }
}

