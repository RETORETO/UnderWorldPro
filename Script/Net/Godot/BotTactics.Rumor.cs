using System;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private bool RadioLive(string id) => _cards.Any(c => IsCard(c, id) && c.ControllerId == _seat && ActiveFieldCard(c));

        private bool RumorPayload(ZoneCardRef card) => card.GrantedKeywords?.Contains("传闻") == true ||
            Template(card) is { } data && (data.HasUnconditionalInherentKeyword("传闻") || RadioLive("WM095") &&
                data.SubCategories.Any(subtype => subtype is "梦境" or "梦魇" or "幽灵"));

        internal double RadioDiscard(string uid)
        {
            var card = Find(uid);
            if (card == null) return -50;
            if (IsCard(card, "WM066") && !RadioLive("WM066") || IsCard(card, "WM004") && !RadioLive("WM004")) return -100;
            if (!RumorPayload(card)) return -32 - Math.Max(0, Template(card)?.Cost ?? 0);
            return IsCard(card, "XQ041") ? LibraryBudget() > 1 && !DrawBlocked(_seat) ? 60 : 25
                : IsCard(card, "WM089") ? 45 : IsCard(card, "WM095") && RadioLive("WM095") ? 21
                : 25 - Math.Max(0, Template(card)?.Cost ?? 0) * 1.5;
        }

        private int NeededPower(string area)
        {
            int threshold = Prize(area).Threshold;
            if (threshold <= 0 || !Pending(area, CombatType.Power)) return 0;
            var (ours, theirs) = ClaimMarks(area);
            // CurrentPower omits white stars. Count visible first-player icons exactly once.
            int diff = _trialVersion == RadioSync ? SilverPower(area,_seat) - SilverPower(area,3-_seat)
                : Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            if (_trialVersion != RadioSync && Claimable(area, theirs + Math.Max(0, -diff), ours) && diff < -2) return 0;
            return Math.Max(0, Math.Max(threshold, theirs + 1) - ours - diff);
        }

        internal double RadioTokenLanding(string area, int tokenPower)
        {
            if (ChainPlan && RadioLive("WM066"))
            {
                if (_stack.Any(e => e.WonAreaUid == area)) return -400;
                bool first = _snapshot.FirstPlayerId == _seat;
                int hidden = _field[area].Count(c => c.ControllerId != _seat && c.IsCovert);
                int need = RadioRemainingPower(area,tokenPower);
                int surplus = _field[area].Count(c => c.ControllerId == _seat && IsCard(c,"TK005"));
                if (_rush && Pending(area,CombatType.Strength) && DomainBalance(area,_seat) <= 0 &&
                    _field[area].Any(c => c.ControllerId == _seat && IsCard(c,"WM066") && IsSpirit(c) &&
                        FoeBlades(area) >= Math.Max(1,RemainingDefense(c))) && (!first || !IsWinningClaim(area,_seat)))
                    return 260;
                if (!first || need <= 0)
                    return 28 * hidden - 20 * surplus - (_trialVersion == RadioSync && first && need == 0 ? 160 : 0);
                int seals = 1 + (RadioLive("WM004") && RadioLive("WM095") ? NightmareBudget(8) : 0);
                bool reachable = need <= seals * tokenPower;
                int close = need <= tokenPower ? 85 : 0;
                return (reachable ? 175 : 65) + (reachable && IsWinningClaim(area,_seat) ? 220 : 0)
                    + close + 15 * Prize(area).Score - 9 * need;
            }
            if (_poolVersion == NightmareVersion && _snapshot.FirstPlayerId == _seat && IsWinningClaim(area, _seat) &&
                NeededPower(area) == 1 && _stack.Any(e => !IsEnemy(e) && e.EffectId == RadioReturn)) return 180;
            if (_archetype is not ("rumor-radio" or RadioStyle) || _snapshot.FirstPlayerId != _seat || _phase < CombatInvestigation || _phase > CombatPower)
                return 0;
            int remaining = RadioRemainingPower(area, tokenPower);
            if (remaining <= 0 || remaining > tokenPower) return 0;
            return (IsWinningClaim(area, _seat) ? 70 : 28) + Prize(area).Score;
        }

        private int RadioRemainingPower(string area, int tokenPower)
        {
            int need = NeededPower(area);
            int queued = _stack.Count(entry => !IsEnemy(entry) && entry.EffectId is
                "WM066_3a_NightmareWhenOtherSealed" or "WM066_3b_NightmareWhenSelfSealed" &&
                entry.Targets?.Any(target => target.AreaUid == area) == true);
            return Math.Max(0, need - queued * tokenPower);
        }

        private WindowBudget RadioClaimPlan(int seals, bool afterReveal = false)
        {
            if (seals <= 0 || _snapshot.FirstPlayerId != _seat || !afterReveal && !RadioLive("WM066")) return default;
            return PlanWindowBudget((_snapshot.AreaCards ?? new()).Where(area => area?.Uid != null)
                .Select(area => (area.Uid, Need: RadioRemainingPower(area.Uid, 2)))
                .Where(area => area.Need > 0 && !_stack.Any(entry => entry.WonAreaUid == area.Uid))
                .Select(area => new WindowSpend(area.Uid, area.Uid, (area.Need + 1) / 2,
                    IsWinningClaim(area.Uid, _seat) ? 90 : 14 + Math.Max(0, Prize(area.Uid).Score) * 4)), seals);
        }

        internal int RadioRevealReserve(Func<string, int?> quote)
        {
            if (ChainPlan && _phase <= ActionSecond && CanCycle)
            {
                int funds = _player.AvailableMana;
                int Setup(string id)
                {
                    int staged = RadioPrice(id,quote);
                    if (staged >= 0) return staged;
                    var hand = _cards.FirstOrDefault(c => RadioHand(c) && IsCard(c,id));
                    return hand != null && Template(hand) is { } role && MeetsLoyalty(role) ? role.Cost : -1;
                }
                int a = Setup("WM004"), b = Setup("WM066");
                if (a >= 0 && b >= 0 && a + b + 2 <= funds) return a + b + 2;
                if (!RadioLive("WM066") && Staged("WM066") && HasMarketSeal && RadioPrice("WM066",quote) is int alone &&
                    alone >= 0 && alone + 1 <= funds) return alone + 1;
                if (Staged("WM004") && RadioPrice("WM004",quote) is int eye && eye >= 0 && eye <= funds) return eye;
                return 0;
            }
            if (SafeRadio && _phase <= ActionSecond && RadioLive("WM095") && HasCycleCard &&
                RadioPairPrice(quote) is int cost && cost > 0 && cost + 2 <= _player.AvailableMana)
                return cost + 2;
            if (_archetype != "rumor-radio" || _snapshot.TurnCount < 3 || _phase > ActionSecond || !RadioLive("WM095")) return 0;
            int? pair = RadioPairPrice(quote);
            if (pair is not > 0) return 0;
            int reveal = pair.Value;
            int available = Math.Max(0, ((_player?.AvailableMana ?? 0) - reveal) / 2);
            int payloads = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && RadioDiscard(c.Uid) > 0);
            return reveal + RadioClaimPlan(Math.Min(available, payloads), afterReveal: true).Cost * 2;
        }

        internal bool RadioCanStart(ZoneCardRef card, int mana, Func<string, int?> quote)
        {
            if (ChainPlan && RadioPiece(card))
            {
                if (RadioDanger || _snapshot.AreaCards.Any(a=>a?.Uid!=null && FinishSwing(a.Uid,1)!=0)) return true;
                if (MurderWindow) return false;
                if (_guardRadio && !NeedCurbNow && !BothReady(mana) &&
                    (RadioDangerLane(card.ZoneDetailId,card) ||
                     IsCard(card,"WM066") && !HasMarketSeal && !RadioLive("WM004"))) return false;
                if (_rush && CanCycle && RadioPairPrice(quote) is int amount && amount + 2 <= mana)
                {
                    // A rear-seat nightmare contributes no power this turn. Wait out combat if
                    // revealing here would expose the shepherd to an otherwise avoidable death.
                    if (IsCard(card,"WM066") && _snapshot.FirstPlayerId != _seat &&
                        Pending(card.ZoneDetailId,CombatType.Strength) && FoeBlades(card.ZoneDetailId) >=
                            Math.Max(1,Template(card)?.Defense ?? 1) && !NeedCurbNow) return false;
                    if (ContestWindow || _snapshot.FirstPlayerId == _seat && _phase == ActionFirst) return true;
                }
                // Do not expose a lone 0-blade shifter into a fight while its partner is still hidden.
                if (IsCard(card,"WM004") && Staged("WM066") && RadioLive("WM095") &&
                    mana < (RadioPairPrice(quote) ?? 6) + 2 && !LosingBoard &&
                    (FoeBlades(card.ZoneDetailId) > 0 || _snapshot.FirstPlayerId != _seat)) return false;
                if (CanCycle && RadioPairPrice(quote) is int priceNow && priceNow + 2 <= mana)
                    return ContestWindow || _phase <= ActionSecond && _snapshot.FirstPlayerId == _seat && EnemyHand == 0;
                if (IsCard(card,"WM066"))
                    return CanCycle && HasMarketSeal && _phase <= ActionSecond && mana >= 1 + (quote?.Invoke(card.Uid) ?? 2)
                        || ContestWindow && RadioLive("WM004") && CanCycle && _snapshot.FirstPlayerId == _seat && LosingBoard;
                return ContestWindow && BeforeLocalContest(card.ZoneDetailId,CombatType.Investigation);
            }
            if (IsCard(card,"WM066") && PrepareShepherd && !RadioDanger &&
                !(_phase == PreCombat && RadioLive("WM095") && RadioPairPrice(quote) is int cost &&
                  cost + 2 <= mana && HasCycleCard)) return false;
            if (SafeRadio && RadioPiece(card) && RadioLive("WM095"))
            {
                if (RadioDanger || _snapshot.AreaCards.Any(a => a?.Uid != null && FinishSwing(a.Uid, 1) != 0)) return true;
                if (MurderWindow) return false;
                if (ContestWindow && RadioPairPrice(quote) is int total && HasCycleCard &&
                    mana < total + 2 && !BeforeLocalContest(card.ZoneDetailId, CombatType.Investigation)) return false;
            }
            if (_archetype != "rumor-radio" || _phase is not (CombatInvestigation or CombatStrength or CombatPower) ||
                !IsCard(card, "WM004") && !IsCard(card, "WM066")) return true;
            int? price = RadioPairPrice(quote);
            return price.HasValue && mana - price.Value >= 2 &&
                RadioClaimPlan(1, afterReveal: true).Value > 0;
        }

        private int RadioPrice(string id, Func<string, int?> quote)
        {
                if (RadioLive(id)) return 0;
            return _cards.Where(card => card.ControllerId == _seat && card.IsCovert && !card.IsTapped &&
                    card.Zone == CardZone.AreaZone && IsCard(card, id) && Template(card) is { } role &&
                    MeetsLoyalty(role) && _snapshot.View?.PaidRevealBlockedUids?.Contains(card.Uid) != true)
                    .Select(card => quote?.Invoke(card.Uid) ?? Template(card).Cost)
                    .Where(cost => cost >= 0).DefaultIfEmpty(-1).Min();
        }

        private int? RadioPairPrice(Func<string, int?> quote)
        {
            int anchor = RadioPrice("WM004",quote), shepherd = RadioPrice("WM066",quote);
            return anchor >= 0 && shepherd >= 0 ? anchor + shepherd : null;
        }

        internal double RadioAnchorAbility(string sourceUid, string effectId, int spendable)
        {
            var anchor = Find(sourceUid);
            if (anchor == null) return 0;
            bool threatened = PendingLethalTargeting(anchor);
            bool returning = _stack.Any(e => e.SourceUid == sourceUid && e.EffectId == "WM004_3_QuickDiscardReturnSelf");
            bool flickering = _stack.Any(e => e.SourceUid == sourceUid && e.EffectId == "WM004_2_QuickFlickerSelf");
            bool sealedCards = _cards.Any(c => c.Zone == CardZone.SealedZone && c.SealedByUid == sourceUid && c.OwnerId == _seat);
            int payloads = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && RadioDiscard(c.Uid) > 0);
            bool payload = payloads > 0;
            var claimPlan = _phase is CombatInvestigation or CombatStrength or CombatPower
                ? RadioClaimPlan(Math.Min(payloads, spendable / 2)) : default;
            bool useful = claimPlan.Value > 0;
            if (effectId == "WM004_2_QuickFlickerSelf")
            {
                if (spendable < 2 || flickering) return 0;
                if (threatened || returning && sealedCards && (!payload || !useful)) return 103;
                bool end = _phase is EndCleanup or EndRecover or EndPassTurn;
                var recovery = EndHandForecast(_seat);
                if (!end || returning || !RadioLive("WM095") || !RadioLive("WM066") ||
                    recovery.Projected + 2 > recovery.Limit)
                    return 0;
                int reusable = _cards.Count(c => c.Zone == CardZone.SealedZone && c.SealedByUid == sourceUid &&
                    c.OwnerId == _seat && RumorPayload(c));
                return reusable >= 2 ? 48 + Math.Min(8, reusable * 2) : 0;
            }
            if (returning || flickering) return 0;
            if (threatened && payload && spendable < 2) return 95;
            return spendable >= 2 && useful && payload && RadioLive("WM095") && RadioLive("WM066")
                ? 80 + Math.Min(37, claimPlan.Value * 0.5) : 0;
        }

        internal double RumorHost(string uid, ZoneCardRef payload)
        {
            var host = Find(uid);
            if (host == null || !Character(host)) return -80;
            if (_archetype == "rumor-radio" && host.ControllerId == _seat && IsCard(host, "WM004")) return 85;
            double value = PurpleHost(host, payload);
            var incoming = _stack.Any(e => AimsAt(e, uid) && e.Impact.HasFlag(StackImpact.Removal));
            if (incoming && payload?.OwnerId == _seat) value += 14;
            if (_archetype == "black-purple-criminals" && IsCard(host, "CQ031") && host.ControllerId == _seat && RadioLive("WM060"))
                value += 14;
            if (_archetype == "black-purple-criminals" && payload?.OwnerId == _seat &&
                !_snapshot.GraveyardLocked && !HasBattleImmunity(host) && CriminalRevival(payload.Uid) >= 14)
            {
                bool doomed = _stack.Any(entry => LowestCostDestructionVictims(entry)
                    .Select(victim => victim.Uid).SequenceEqual(new[] { uid }));
                bool payableRemoval = _cards.Any(c => IsCard(c, "JZ055") && c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat &&
                    Template(c) is { } removal && MeetsLoyalty(removal) && removal.Cost <= (_player?.AvailableMana ?? 0) &&
                    _snapshot.View?.PlayTargets?.Any(play => play.SourceUid == c.Uid && !play.NormalPlayBlocked &&
                        play.TargetUids?.Contains(uid) == true) == true);
                if (doomed || payableRemoval) value += 21;
            }
            return value;
        }
    }
}
