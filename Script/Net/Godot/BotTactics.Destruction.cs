using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.IO;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private ZoneCardRef Region(string uid) => _snapshot?.AreaCards?.Find(area => area?.Uid == uid);
        private int DestructionMarks(string uid) => Region(uid)?.Counters?.GetValueOrDefault(AreaManager.DestroyMarkName) ?? 0;
        private int CapturedDestruction(int seat) => _cards.Where(c => c.Zone == CardZone.ScoreZone && c.ZoneOwnerId == seat)
            .Sum(c => c.Counters?.GetValueOrDefault(AreaManager.DestroyMarkName) ?? 0);
        private bool HasDoomCouncil(int seat) => _cards.Any(c => c.Zone == CardZone.CouncilZone && c.ZoneOwnerId == seat && IsCard(c, "MSJZ03"));

        internal bool DoomBlocks(PlayerCardData card) => card != null && HasDoomCouncil(_seat) &&
            !card.SubCategories.Contains("灾难");

        private int ProjectedClaimant(string area)
        {
            var (mine, enemy) = ClaimMarks(area);
            var queued = _stack.FirstOrDefault(e => e.WonAreaUid == area);
            if (queued?.OwnerId is 1 or 2) return queued.OwnerId;
            int delta = Pending(area, CombatType.Power) ? Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power) : 0;
            int one = mine + Math.Max(0, delta), two = enemy + Math.Max(0, -delta);
            return Claimable(area, one, two) ? _seat : Claimable(area, two, one) ? 3 - _seat : 0;
        }

        internal double RuinPlacement(string area)
        {
            if (Region(area) == null || DestructionMarks(area) != 0) return 0;
            int claimant = ProjectedClaimant(area);
            if (claimant == 3 - _seat && IsWinningClaim(area, claimant, destruction: 0) &&
                !IsWinningClaim(area, claimant, destruction: 1)) return 110;
            if (claimant == _seat && HasDoomCouncil(_seat) && CapturedDestruction(_seat) == 2) return 140;
            if (claimant == _seat && IsWinningClaim(area, claimant, destruction: 0) &&
                !IsWinningClaim(area, claimant, destruction: 1)) return -70;
            bool discountsDoom = _cards.Any(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && IsCard(c, "JZ042"));
            double value = claimant == 3 - _seat ? 4 : 11;
            if (discountsDoom && claimant == 0) value += 18;
            if (claimant == _seat && HasDoomCouncil(_seat)) value += 32;
            return value;
        }

        private IEnumerable<ZoneCardRef> SpendableTimeCards() => _cards.Where(c => c.ControllerId == _seat &&
            c.Zone is CardZone.AreaZone or CardZone.AttachedZone or CardZone.CouncilZone &&
            c.Counters?.GetValueOrDefault(GameMarkers.Time) > 0);

        internal int DoomBeforeTime(int quotedPrice) => Math.Max(0, quotedPrice -
            4 * (_snapshot?.AreaCards?.Count(area => area != null && DestructionMarks(area.Uid) > 0) ?? 0));

        internal int DoomAffordablePrice(int quotedPrice) => Math.Max(0, DoomBeforeTime(quotedPrice) -
            SpendableTimeCards().Sum(c => c.Counters.GetValueOrDefault(GameMarkers.Time)));

        internal double DoomSwitchValue(int payable, int mana)
        {
            if (HasDoomCouncil(_seat)) return 0;
            int captured = CapturedDestruction(_seat);
            if (captured >= 3 || captured == 2 && _snapshot.AreaCards.Any(area => area?.Uid != null &&
                DestructionMarks(area.Uid) > 0 && ProjectedClaimant(area.Uid) == _seat)) return 150;
            int retained = _snapshot.AreaCards.Count(area => area?.Uid != null &&
                DestructionMarks(area.Uid) > 0 && ProjectedClaimant(area.Uid) == 0);
            int locked = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat &&
                Template(c) is { } card && card.CategoryFlag.HasFlag(CardCategory.Character) && !card.SubCategories.Contains("灾难"));
            return retained + captured >= 2 || payable <= 3 && mana - payable >= 2
                ? Math.Max(30, 76 + 10 * captured - locked * 8 - payable * 3) : 0;
        }

        internal double TimeMarkerValue(string targetUid)
        {
            var target = Find(targetUid);
            string area = Region(targetUid)?.Uid ?? target?.ZoneDetailId;
            if (string.IsNullOrEmpty(area)) return 0;
            int mark = Region(area)?.Counters?.GetValueOrDefault(GameMarkers.Time) ?? 0;
            int stored = mark + _field[area].Sum(c => c.Counters?.GetValueOrDefault(GameMarkers.Time) ?? 0);
            double value = DestructionMarks(area) > 0 ? 0 : stored >= 3 ? RuinPlacement(area) + 24 : 10 + stored * 4;
            if (target != null && target.ControllerId == _seat && !target.IsTapped &&
                (IsCard(target, "JC045") || IsCard(target, "TK009")))
            {
                var (ours, theirs) = ClaimMarks(area);
                int margin = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
                bool claims = Pending(area, CombatType.Power) && !Claimable(area, ours + Math.Max(0, margin), theirs) &&
                    Claimable(area, ours + Math.Max(0, margin + 1), theirs);
                value += claims ? 25 + ClaimPrize(area, _seat) : 12;
            }
            return value;
        }

        internal double PriestPlacement(string area)
        {
            if (CardTemplateLookup.ResolveByUid("TK009_zhongbaijisi") is not PlayerCardData priest || string.IsNullOrEmpty(area)) return 0;
            int deficit = Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength) - priest.Strength;
            if (Pending(area, CombatType.Strength) && deficit >= priest.Defense) return 0;
            int fuel = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat &&
                Template(c) is { Organization: "鸣钟教派" } card && !card.SubCategories.Contains("灾难"));
            if (fuel == 0 || LibraryBudget() == 0 && priest.Investigation > 0 && Pending(area, CombatType.Investigation)) return 0;
            return 35 + Landing(area, priest) + (_field[area].Count(c => c.ControllerId == _seat && Character(c)) == 0 ? 10 : 0);
        }

        internal double DestroyedAreaDamage(string placement, PlayerCardData entrant)
        {
            double damage = _cards.Where(c => Character(c) && DestructionMarks(c.ZoneDetailId) > 0 &&
                !PreventsDamage(c) && !HasBattleImmunity(c)).Sum(c => (c.ControllerId == _seat ? -1 : 1) *
                (RemainingDefense(c) <= 1 ? TraumaBoardValue(c) : 1));
            return damage - (DestructionMarks(placement) > 0 && entrant.Defense == 1 ? 6 : 0);
        }

        internal double TimePaymentPriority(string uid)
        {
            var card = Find(uid);
            if (card == null) return 0;
            if (IsCard(card, "JC045") || IsCard(card, "TK009")) return -30;
            if (IsCard(card, "BH023") || IsCard(card, "JC048")) return -12;
            return card.Zone == CardZone.CouncilZone ? 8 : 0;
        }

        internal double HugoMode(string uid, int mode)
        {
            var source = Find(uid);
            if (source == null || source.Zone != CardZone.AreaZone || string.IsNullOrEmpty(source.ZoneDetailId)) return 0;
            string area = source.ZoneDetailId;
            if (mode == 0)
            {
                bool threatened = _stack.Any(entry => IsEnemy(entry) && AimsAt(entry, uid) &&
                    (entry.Impact.HasFlag(StackImpact.Removal) || entry.FixedTargetDamage is int damage &&
                        !PreventsDamage(source) && damage >= RemainingDefense(source)));
                return threatened || RemainingDefense(source) <= BattleLoss(source) ? TraumaBoardValue(source) : -12;
            }
            if (mode == 1)
                return _field[area].Where(card => Character(card) && !PreventsDamage(card))
                    .Sum(card => (card.ControllerId == _seat ? -1 : 1) *
                        (RemainingDefense(card) <= 1 ? TraumaBoardValue(card) : 1));
            if (mode == 2)
            {
                double CheapestAsset(int seat)
                {
                    var assets = _cards.Where(card => card.Zone == CardZone.AssetZone && card.ZoneOwnerId == seat &&
                        card.GrantedKeywords?.Contains("永恒") != true).ToArray();
                    return assets.Select(card => 2 + (card.IsTapped ? 0 : 2) + 7.0 / assets.Length).DefaultIfEmpty(0).Min();
                }
                return CheapestAsset(3 - _seat) - CheapestAsset(_seat);
            }
            if (mode == 3) return RuinPlacement(area) - 6;
            return 0;
        }

        internal double HugoActivation(string uid)
        {
            if (_stack.Any(entry => entry.SourceUid == uid && entry.EffectId == "BH023_3_PayFourTimeChooseUpToTwo")) return 0;
            double gain = Enumerable.Range(0, 4).Select(mode => HugoMode(uid, mode)).Where(value => value > 0)
                .OrderByDescending(value => value).Take(2).Sum();
            double alternative = SpendableTimeCards().Where(card => IsCard(card, "TK009") || IsCard(card, "JC045"))
                .Sum(card => card.Counters.GetValueOrDefault(GameMarkers.Time));
            return gain >= 12 + Math.Min(6, alternative) ? 36 + gain : 0;
        }

        internal double HugoSpell(string uid, string area, string timeRecipient, int price)
        {
            var target = Find(timeRecipient);
            if (target == null) return 0;
            int own = _cards.Where(c => c.Uid != uid && c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat)
                .Select(c => Template(c) is { } card ? Math.Max(0, card.Cost) + card.SecretValue +
                    (card.Colors.Contains(CardColor.Red) ? 3 : 0) : 0).DefaultIfEmpty(0).Max();
            int enemy = _opponent?.EstimatedDuelStrength ?? (EnemyHand == 0 ? 0 : 5);
            double ruin = own > enemy ? RuinPlacement(area) : 0;
            double markers = target.ControllerId == _seat ? TimeMarkerValue(timeRecipient) : -10;
            return ruin + markers > price * 3 + 6 ? 35 + ruin + markers - price * 3 : 0;
        }
    }
}
