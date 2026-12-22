using System;
using System.Linq;
using System.Collections.Generic;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal const string NightThrone = "blue-black-throne-v1";
        private static bool BlueCard(ZoneCardRef c) => Template(c)?.Colors.Contains(CardColor.Blue) == true;
        private static bool BlackCard(ZoneCardRef c) => Template(c)?.Colors.Contains(CardColor.Black) == true;
        private static bool StrikeBody(ZoneCardRef c) => IsCard(c, "JC029") || IsCard(c, "JC030");
        private static bool BlackAnswer(ZoneCardRef c) => IsCard(c, "JZ054") || IsCard(c, "JC089") ||
            IsCard(c, "JZ055") || IsCard(c, "JC091");

        internal static string[] MixedOpening(IReadOnlyList<ZoneCardRef> hand)
        {
            var swap = ThroneMulligan(hand).ToHashSet();
            var answer = hand.FirstOrDefault(c => IsCard(c, "JZ054")) ?? hand.FirstOrDefault(BlackAnswer);
            if (answer != null && hand.Any(c => c != answer && BlackCard(c))) swap.Remove(answer.Uid);
            var early = hand.FirstOrDefault(c => IsCard(c, "JC084") || IsCard(c, "JC028"));
            if (early != null && !hand.Any(StrikeBody)) swap.Remove(early.Uid);
            return hand.Where(c => swap.Contains(c.Uid)).Select(c => c.Uid).ToArray();
        }

        private int ColorAssets(Func<ZoneCardRef,bool> matches) => _cards.Count(c =>
            c.Zone == CardZone.AssetZone && c.ZoneOwnerId == _seat && matches(c));

        internal int MixedAsset(ZoneCardRef c, IReadOnlyList<ZoneCardRef> hand)
        {
            int blue = ColorAssets(BlueCard), black = ColorAssets(BlackCard);
            bool spare = hand.Any(x => x.Uid != c.Uid && x.TemplateUid == c.TemplateUid);
            bool urgent = black == 0 && hand.Any(x => x.Uid != c.Uid && BlackAnswer(x) &&
                _snapshot.View?.PlayTargets?.Any(p => p.SourceUid == x.Uid &&
                    p.TargetUids?.Any(id => Find(id)?.ControllerId == 3-_seat) == true) == true);
            bool bat = hand.Any(x => IsCard(x, "JC030")) || StagedBodies().Any(x => IsCard(x, "JC030"));
            int score = 73 + (spare ? 26 : 0);
            if (BloodAssets < 2 && BloodDomain(c)) score += bat ? 68 : 34;
            if (BlueCard(c)) score += blue < 2 ? 106 : blue < 3 && black > 0 ? 74 : 0;
            if (BlackCard(c) && black == 0)
                score += blue >= 2 || urgent || blue == 1 && hand.Any(x => IsCard(x, "JZ054") && x != c && RitualValue() > 0)
                    ? 148 : 25;
            if (IsCard(c, "JC036") || IsCard(c, "JZ027")) score += _snapshot.TurnCount <= 4 ? 40 : 0;
            if (StreetTrial && _snapshot.TurnCount == 1 && !spare && hand.Any(x => x != c && BlackCard(x)) &&
                hand.Any(x => IsCard(x, "JC084")) && _snapshot.AreaCards.Any(a => a?.Uid != null && StreetLanding(a.Uid) > 0))
            {
                if (IsCard(c, "JC084")) score -= 140;
                else if (BlackCard(c) && black == 0) score += 135;
            }
            if (spare) return score;
            if (IsCard(c, "JC034") && !OwnPath && blue >= 2) score -= 55;
            if (IsCard(c, "JC030") || IsCard(c, "JC032") || Ramp(c) && _snapshot.TurnCount <= 2) score -= 120;
            if (IsCard(c, "JC029") || IsCard(c, "JC028") && _snapshot.TurnCount == 1) score -= 42;
            if (BlackAnswer(c) && hand.Any(x => x != c && BlackCard(x)))
                score -= IsCard(c, "JZ054") && RitualValue() > 0 ? 145 : hand.Count(BlackAnswer) == 1 ? 88 : 32;
            if (IsCard(c, "JC086") && hand.Count <= 3 && OwnGraves.Any()) score -= 105;
            return score;
        }

        private bool OwnPath => _cards.Any(c => c.ControllerId == _seat && c.Zone == CardZone.AttachedZone &&
            IsCard(c, "JC034"));
        private IEnumerable<ZoneCardRef> OwnGraves => _cards.Where(c => c.Zone == CardZone.Graveyard &&
            c.ZoneOwnerId == _seat && !c.IsHidden && Template(c)?.CategoryFlag.HasFlag(CardCategory.Character) == true);
        private bool Hunger => _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat) <= 2;
        private bool Chain => Hunger && _player.AvailableMana >= 3 && ColorAssets(BlackCard) > 0;
        private bool EnemyGear(ZoneCardRef c) => c != null && c.ControllerId == 3-_seat && !c.IsHidden &&
            c.Zone == CardZone.AttachedZone && !IsCard(c, "JC089");

        internal int MixedPlay(ZoneCardRef c, string area, IReadOnlyList<ZoneCardRef> hand)
        {
            if (IsCard(c, "JC034"))
            {
                if (OwnPath || !ThronePlanning && EnemyHand == 0 || !MeetsLoyalty(Template(c))) return BotArchetypePolicy.Hold;
                bool ahead = _cards.Any(x => x.ControllerId == _seat && Character(x) && !x.IsTapped &&
                    (Template(x)?.SubCategories.Contains("吸血鬼") == true ||
                        BatEye(x)) && Pending(x.ZoneDetailId, CombatType.Strength) && FoeBlades(x.ZoneDetailId) < 0);
                if (ahead) return ThronePlanning && EnemyHand == 0 ? 28 : 95;
                if (ThronePlanning && EnemyHand == 0)
                    return Hunger && _player.AvailableMana > ThroneReserve() ? 8 : -65;
                return hand.Any(x => x != c && (StrikeBody(x) || IsCard(x, "JC032"))) ||
                    StagedBodies().Any() ? -65 : -26;
            }
            return (ThronePlanning ? LanePlay(c, area) : 0) + MixedBody(c, area, hand);
        }

        private int MixedBody(ZoneCardRef c, string area, IReadOnlyList<ZoneCardRef> hand)
        {
            if (area == null) return 0;
            if (IsCard(c, "JC084") && _poolVersion == StreetLane)
                return _snapshot.TurnCount <= 2 ? StreetLanding(area) + (_snapshot.TurnCount == 1 ? 25 : 12)
                    : -15 - Math.Min(24, (_snapshot.TurnCount - 3) * 6);
            if (IsCard(c, "JC084")) return StreetTrial && _snapshot.TurnCount <= 2
                ? StreetLanding(area) + (_snapshot.TurnCount == 1 ? 25 : -15)
                : StreetOpening(area) ? 95 : _snapshot.TurnCount == 1 ? 25 : -15;
            if (IsCard(c, "JZ022")) return EnemyHand <= 3 ? 62 : -26;
            if (IsCard(c, "JC086")) return OwnGraves.Any() ? hand.Count <= 3 ? 100 : 52 : -48;
            if (IsCard(c, "BQ081")) return OwnGraves.Any() && _cards.Any(EnemyGear) ? 69 : -42;
            return 0;
        }

        private bool StrikeReady(ZoneCardRef target, int spend) =>
            !PreventsDamage(target) && Pending(target.ZoneDetailId, CombatType.Strength) &&
            StagedBodies().Any(c => StrikeBody(c) && c.ZoneDetailId == target.ZoneDetailId &&
                MeetsLoyalty(Template(c)) && _snapshot.View.BasicPaidRevealQuotes.TryGetValue(c.Uid, out int price) &&
                price <= _player.AvailableMana - Math.Max(spend, _player.TemporaryMana) + ExtraRevealMana);

        internal int MixedRitual()
        {
            var foes = RitualTargets();
            if (foes.Length == 1 && RemainingDefense(foes[0]) == 1 && StrikeReady(foes[0], 0)) return 0;
            if (ThronePlanning && foes.Length == 1 && TrackerReady(foes[0].ZoneDetailId, 0) &&
                Pending(foes[0].ZoneDetailId, CombatType.Strength)) return 0;
            int value = RitualValue();
            return value > 0 ? 62 + value : 0;
        }

        internal int? MixedRemoval(ZoneCardRef card, ZoneCardRef target, int price)
        {
            if (!BlackAnswer(card) || IsCard(card, "JZ054")) return null;
            if (target == null || target.ControllerId != 3-_seat || !Character(target)) return 0;
            int hp = RemainingDefense(target);
            int bonus = 0;
            if (ThronePlanning)
            {
                var area = target.ZoneDetailId;
                if (!target.IsTapped) bonus = InvestigationGain(area, Stat(target, CombatType.Investigation)) +
                    FinishSwing(area, Stat(target, CombatType.Power));
                if (bonus < 100 && TrackerReady(area, 0) && LocalVictims(area).Length == 1 &&
                    Pending(area, CombatType.Investigation)) return 0;
                bonus += PrepareSacrifice(target, price);
            }
            if (hp == 1 && StrikeReady(target, 0) && bonus < 100) return 0;
            if (IsCard(card, "JC089"))
            {
                if (hp == 2 && StrikeReady(target, price)) return 105;
                return hp == 1 ? 55 + RenownAnswer(target, false) + bonus : 0;
            }
            return TimedRemoval(target, IsCard(card, "JZ055")) + bonus;
        }

        internal int GraveReturn(ZoneCardRef c)
        {
            if (IsCard(c, "JC086")) return Chain ? 160 : 60;
            if (IsCard(c, "JC030")) return BloodAssets >= 2 ? 104 : 78;
            if (IsCard(c, "JC029")) return _player.AvailableMana is 2 or 3 ? 96 : 72;
            if (IsCard(c, "JC032")) return _player.AvailableMana >= 5 ? 120 : 82;
            if (IsCard(c, "JZ024")) return EnemyHand <= 3 ? 102 : 44;
            if (IsCard(c, "JZ022")) return EnemyHand <= 3 ? 88 : 38;
            if (IsCard(c, "BQ081")) return _cards.Any(EnemyGear) ? 92 : 28;
            if (IsCard(c, "JC084")) return 10;
            return 50;
        }

        private int StrikePriority(ZoneCardRef c) =>
            (RemainingDefense(c) == 1 ? 180 : 0) + RenownAnswer(c, false) +
            (c.CurrentInvestigation > 0 ? 35 : 0);

        internal bool MixedChoice(ChoiceRequest req, ChoiceResult result)
        {
            if (req.SourceEffectId == "JZ054_1_TargetPlayerSacrificesCharacter" &&
                req.RequestKind == ChoiceRequest.Kind.SelectPlayer && req.OptionPlayerIds?.Contains(3-_seat) == true)
            {
                result.SelectedPlayerId = 3-_seat;
                return true;
            }
            if (req.OptionUids == null || req.SelectCount > 1) return false;
            var cards = req.OptionUids.Select(Find).Where(c => c != null && !c.IsHidden);
            bool scavenger = req.SourceEffectId == "BQ081_3_GraveyardCharacterThenDestroyAttachment";
            if (req.RequestKind == ChoiceRequest.Kind.SelectZoneCard &&
                (scavenger || req.SourceEffectId == "JC086_1_GraveyardToHand"))
            {
                var legal = cards.Where(c => c.Zone == CardZone.Graveyard && c.ZoneOwnerId == _seat);
                result.SelectedUid = legal.OrderByDescending(c => (scavenger ? -1 : 1) * GraveReturn(c)).FirstOrDefault()?.Uid;
            }
            else if (scavenger && req.RequestKind == ChoiceRequest.Kind.SelectTarget)
            {
                result.SelectedUid = cards.Where(EnemyGear).OrderByDescending(c =>
                    IsCard(c, "JZ040") ? 100 : Template(c)?.Cost ?? 0).FirstOrDefault()?.Uid;
                if (result.SelectedUid == null && !req.ForceChoice) { result.Cancelled = true; return true; }
            }
            else if (req.RequestKind == ChoiceRequest.Kind.SelectTarget &&
                req.SourceEffectId is "JC030_A_Strike" or "JC029_1_Strike1")
            {
                result.SelectedUid = cards.Where(c => c.ControllerId == 3-_seat && Character(c) && !PreventsDamage(c))
                    .OrderByDescending(StrikePriority).FirstOrDefault()?.Uid;
            }
            return result.SelectedUid != null;
        }
    }
}

