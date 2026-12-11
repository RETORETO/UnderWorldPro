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
        private static bool PurpleEngineCard(ZoneCardRef card) => IsCard(card, "WM071") || IsCard(card, "WM066") ||
            IsCard(card, "JZ064") || IsCard(card, "JZ062") || IsCard(card, "CQ033");

        private bool PurpleLive(string id) => _cards.Any(c => c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, id));

        private bool EntersAsSpirit(ZoneCardRef card) =>
            Template(card)?.HasUnconditionalInherentKeyword("灵体") == true ||
            IsCard(card, "WM066") && AlreadySecret;

        internal int MotherLibraryAllowance()
        {
            int budget = LibraryBudget();
            int hand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat);
            if (hand < Math.Max(4, (_player?.HandLimit ?? 7) - 1)) return budget;
            int nextInvestigations = DrawBlocked(_seat) ? 0 : _snapshot.AreaCards.Count(area => area?.Uid != null);
            return Math.Max(0, budget - 1 - nextInvestigations);
        }

        internal double MotherPairValue(ZoneCardRef candidate, int manaAfter, Func<string, int?> quote = null)
        {
            int safeTakes = MotherLibraryAllowance();
            if (safeTakes == 0 || candidate == null) return 0;
            int liveWhales = _cards.Count(c => c.Uid != candidate.Uid && IsCard(c, "JZ064") &&
                c.ControllerId == _seat && ActiveFieldCard(c));
            double value = EntersAsSpirit(candidate) ? Math.Min(safeTakes, liveWhales) * 15 : 0;
            if (!IsCard(candidate, "JZ064") || manaAfter < 0) return value;
            bool canFollow = _cards.Any(c => c.Uid != candidate.Uid && EntersAsSpirit(c) &&
                (c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat || c.Zone == CardZone.AreaZone &&
                    c.IsCovert && c.ControllerId == _seat) &&
                Template(c) is { } spirit && spirit.CategoryFlag.HasFlag(CardCategory.Character) && MeetsLoyalty(spirit) &&
                !spirit.CannotBePlayedNormally && !spirit.PlayFromGraveyardOnly && !DoomBlocks(spirit) &&
                (quote?.Invoke(c.Uid) ?? spirit.Cost) is int price && price >= 0 && price <= manaAfter &&
                _snapshot.View?.PlayTargets?.Any(play => play.SourceUid == c.Uid && play.NormalPlayBlocked) != true);
            return value + (canFollow ? 14 : 0);
        }

        internal double MotherFreeValue(ZoneCardRef candidate)
        {
            var card = Template(candidate);
            if (card == null || card.Cost < 0 || DoomBlocks(card) || !MeetsLoyalty(card) ||
                !candidate.IsCovert && candidate.Zone != CardZone.Hand || candidate.Zone == CardZone.Hand &&
                (card.CannotBePlayedNormally || card.PlayFromGraveyardOnly)) return 0;
            if (!string.IsNullOrEmpty(card.UniqueField) && _cards.Any(other => other.Uid != candidate.Uid &&
                other.ControllerId == _seat && ActiveFieldCard(other) && Template(other)?.UniqueField == card.UniqueField)) return 0;
            if (IsCard(candidate, "XG033")) return Torment(candidate.Uid, 0);
            if (IsCard(candidate, "XQ044")) return LibraryBudget() > 1 && PurpleLive("WM068") ? 25 : 0;
            if (card.CategoryFlag.HasFlag(CardCategory.Sorcery))
            {
                var cast = CastEffect(card);
                if (cast == null || IsCounter(card) || BlockedDrawOnly(cast)) return 0;
                return _snapshot.View?.PlayTargets?.Any(play => play.SourceUid == candidate.Uid &&
                    play.TargetUids?.Any(uid => Find(uid)?.ControllerId == 3 - _seat) == true) == true &&
                    cast.Actions?.Any(a => a?.Verb is ActionVerb.Destroy or ActionVerb.Seal) == true ? 17 + card.Cost : 0;
            }
            if (!card.CategoryFlag.HasFlag(CardCategory.Character)) return 0;
            var areas = candidate.IsCovert ? new[] { candidate.ZoneDetailId } : _snapshot.AreaCards.Where(c => c?.Uid != null).Select(c => c.Uid);
            double best = areas.Where(area => area != null).Select(area =>
            {
                int deficit = Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength) - card.Strength;
                bool lethal = Pending(area, CombatType.Strength) && card.Defense > 0 && deficit >= card.Defense &&
                    !(card.HasUnconditionalInherentKeyword("灵体") && DomainBalance(area, _seat) + card.MagicDomains.Count > 0 &&
                        EnemyTrauma(area) < card.Defense);
                if (lethal) return -60;
                bool engineCanStay = PurpleEngineCard(candidate) && ProjectedClaimant(area) == 0;
                return Landing(area, card) + EntryTactics(card, area) +
                    (engineCanStay && NextRoundClaimMargin(area, Math.Max(0, card.Power)) >= 0 ? 8 : 0);
            }).DefaultIfEmpty(-60).Max();
            return Math.Max(0, 9 + card.Cost * 3 + best + (PurpleEngineCard(candidate) ? 16 : 0) -
                (candidate.IsCovert ? 3 : 0) + MotherPairValue(candidate, _player?.AvailableMana ?? 0));
        }

        internal double MotherCouncil(string sourceUid, string effect)
        {
            int recovery = Find(sourceUid)?.Counters?.GetValueOrDefault("复苏标志") ?? 0;
            var candidates = _cards.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat ||
                c.Zone == CardZone.AreaZone && c.ControllerId == _seat && c.IsCovert).ToArray();
            double Free(int cap) => candidates.Where(c => Template(c)?.Cost <= cap)
                .Select(MotherFreeValue).DefaultIfEmpty(0).Max();
            if (effect == "MSWM04_4_FreePlayOrUncover")
            {
                double value = Free(recovery);
                return value > 0 ? 20 + value : 0;
            }
            return effect switch
            {
                "MSWM04_3_PlaceRecoveryMark" => recovery >= 8 ? 0 : 16 + Free(recovery + 1) * 0.3,
                "MSWM04_5_SearchBeilandanna" => recovery >= 6 && LibraryBudget() > 1 && !PurpleLive("WM071") &&
                    !candidates.Any(c => IsCard(c, "WM071")) && OwnLibraryCount("WM071") != 0
                    ? 37 + (recovery == 8 ? 10 : 0) : 0,
                _ => 0,
            };
        }

        internal double PurpleHost(ZoneCardRef host, ZoneCardRef payload = null)
        {
            if (host == null || !Character(host)) return -40;
            bool ours = host.ControllerId == _seat;
            if (!ours)
                return IsCard(payload, "WM069") && !host.HasGuard && !host.PrintedEffectsSuppressed
                    ? 12 + TraumaBoardValue(host) : -20;
            if (IsCard(payload, "WM069")) return -35;
            double benefit = (IsCard(host, "WM068") ? 25 : 4) + NextWindowReattachValue(host);
            if (IsCard(host, "WM068") && host.ZoneDetailId != null)
            {
                var (oursMark, enemyMark) = ClaimMarks(host.ZoneDetailId);
                if (!Claimable(host.ZoneDetailId, oursMark, enemyMark) && Claimable(host.ZoneDetailId, oursMark + 1, enemyMark))
                    benefit += ClaimPrize(host.ZoneDetailId, _seat);
            }
            if (Pending(host.ZoneDetailId, CombatType.Strength) && !PreventsDamage(host) && BattleLoss(host) >= RemainingDefense(host))
                benefit -= IsCard(payload, "XQ041") ? 3 : 9;
            if (payload != null && !IsCard(payload, "XQ041") && Template(payload)?.EffectDataList?.Any(effect =>
                    effect?.Scope == ZoneScope.SealedZone && effect.Timing is EffectTiming.OnTurnStarted or EffectTiming.OnTurnEnded) == true &&
                ProjectedClaimant(host.ZoneDetailId) != 0)
                benefit -= 12;
            return benefit;
        }

        internal double DreamSearchValue(ZoneCardRef card, bool seal)
        {
            if (card == null) return 0;
            var template = Template(card);
            if (template == null) return 0;
            double engine = PurpleEngineCard(card) ? 12 : 0;
            if (engine > 0 && _cards.Any(c => c.TemplateUid == card.TemplateUid && c.ControllerId == _seat && ActiveFieldCard(c))) engine *= 0.2;
            double board = engine + Math.Max(0, template.Power) * 3 + template.Strength + template.Investigation;
            if (!seal) return board + (MeetsLoyalty(template) ? 6 : 0) - 0.5 * Math.Max(0, template.Cost - (_player?.AvailableMana ?? 0));
            return (IsCard(card, "XQ041") ? DrawBlocked(_seat) || LibraryBudget() <= 1 ? 0 : 45 : 0) +
                (IsCard(card, "JZ063") ? 25 : 0) + (IsCard(card, "WM066") && !PurpleLive("WM066") ? 22 : 0) +
                (PurpleLive("JZ064") && template.HasUnconditionalInherentKeyword("灵体") && LibraryBudget() > 1 ? 18 : 0) + board * 0.25;
        }

        internal string DreamDestination(ZoneCardRef payload, string sourceUid, IEnumerable<string> offered)
        {
            if (offered == null) return null;
            string area = Find(sourceUid)?.ZoneDetailId;
            int hand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat);
            var card = Template(payload);
            double seal = DreamSearchValue(payload, seal: true) + _cards.Where(Character).Select(c => PurpleHost(c, payload)).DefaultIfEmpty(-35).Max();
            double hidden = area == null || card?.HasUnconditionalInherentKeyword("公开") == true ? -50 :
                8 + Landing(area, null, covert: true) + (card?.Cost >= 4 ? 7 : 0);
            double take = DreamSearchValue(payload, seal: false) + (hand < (_player?.HandLimit ?? 7) ? 12 : -5);
            return offered.OrderByDescending(option => option switch { "封印" => seal, "暗藏进场" => hidden, _ => take }).FirstOrDefault();
        }

        internal bool MutantTap(string sourceUid)
        {
            var host = Find(Find(sourceUid)?.SealedByUid);
            if (host == null || host.IsTapped || string.IsNullOrEmpty(host.ZoneDetailId)) return false;
            bool draws = !DrawBlocked(_seat);
            if (draws && LibraryBudget() <= 0) return false;
            double tempo = EntryContestSwing(host.ZoneDetailId, host, null);
            if (host.ControllerId != _seat) return tempo > 0 || draws;
            if (LosesWinningClaim(host, null)) return false;
            int hand = _cards.Count(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == _seat);
            double reward = draws && hand < (_player?.HandLimit ?? 7) ? 9 : draws ? 3 : 0;
            return tempo + reward > 0;
        }

        private bool LosesWinningClaim(ZoneCardRef removed, ZoneCardRef tapped)
        {
            string area = removed.ZoneDetailId;
            if (removed.IsTapped || area == null || !Pending(area, CombatType.Power) ||
                _stack.Any(entry => entry.WonAreaUid == area) || !IsWinningClaim(area, _seat)) return false;
            var (ours, theirs) = ClaimMarks(area);
            if (Claimable(area, ours, theirs)) return false;
            int power = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            if (power <= 0 || !Claimable(area, ours + power, theirs)) return false;
            int delta = tapped?.ZoneDetailId == area && !tapped.IsTapped ? Stat(tapped, CombatType.Power) : 0;
            int after = power - Stat(removed, CombatType.Power) + (tapped?.ControllerId == 3 - _seat ? delta : -delta);
            return after <= 0 || !Claimable(area, ours + after, theirs);
        }

        internal double MutantSeal(string sourceUid, string targetUid)
        {
            var source = Find(sourceUid);
            var host = Find(targetUid);
            if (source == null || host == null || !Character(host) || source == host || HasBattleImmunity(source)) return 0;
            bool threatened = _stack.Any(e => IsEnemy(e) && AimsAt(e, sourceUid) && e.Impact.HasFlag(StackImpact.Removal));
            bool threatenedHost = _stack.Any(e => IsEnemy(e) && AimsAt(e, targetUid) && e.Impact.HasFlag(StackImpact.Removal));
            double gain = host.ControllerId == _seat ? PurpleHost(host) : 0;
            bool taps = AlreadySecret && (DrawBlocked(_seat) || LibraryBudget() > 0) && host.ControllerId != _seat &&
                !host.IsTapped && host.ZoneDetailId != null;
            if (!threatened && LosesWinningClaim(source, taps ? host : null)) return 0;
            if (taps)
                gain += Math.Max(0, EntryContestSwing(host.ZoneDetailId, host, null)) + (!DrawBlocked(_seat) ? 6 : 0);
            if (threatenedHost && !threatened) return 0;
            double net = gain - TraumaBoardValue(source) + (threatened ? 42 : 0);
            return net > 3 ? 20 + net : 0;
        }
    }
}
