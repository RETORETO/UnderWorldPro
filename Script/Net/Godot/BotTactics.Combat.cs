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
        internal double ChoiceTraumaLoss(ZoneCardRef card, int amount)
        {
            if (card == null || PreventsTrauma(card)) return 0;
            int hit = Math.Max(1, amount);
            return hit >= RemainingDefense(card) && !HasBattleImmunity(card)
                ? 10 + TraumaBoardValue(card) : hit + Math.Max(0, 3 - RemainingDefense(card));
        }

        internal double ChoiceBoardLoss(ZoneCardRef card)
        {
            if (card == null) return 0;
            if (card.Zone == CardZone.AssetZone && card.ZoneOwnerId == _seat)
                return (card.IsTapped ? 0 : 4) + _cards.Count(held => held.Zone == CardZone.Hand && held.ZoneOwnerId == _seat &&
                    Template(held) is { } template && MeetsLoyalty(template) && !MeetsLoyalty(template, excludedAsset: card.Uid)) * 6;
            return FollowingAttachments(new[] { card.Uid }).Sum(AttachmentImportance);
        }
        private static bool HasBattleImmunity(ZoneCardRef card) =>
            card.GrantedKeywords?.Contains("永恒") == true || (!card.IsCovert && !card.PrintedEffectsSuppressed &&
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

        internal double DeploymentDelayValue(PlayerCardData card, string area)
        {
            if (string.IsNullOrEmpty(area) || card == null || card.Defense <= 0 ||
                !card.CategoryFlag.HasFlag(CardCategory.Character) || !Pending(area, CombatType.Strength) ||
                card.HasUnconditionalInherentKeyword("永恒") || card.HasUnconditionalInherentKeyword("迟缓") ||
                card.Cost < 0 || card.Cost > NextRoundMana(_seat)) return 0;
            bool recurring = card.EffectDataList?.Any(effect => effect?.Timing is EffectTiming.CharacterActivated or
                EffectTiming.OnTurnStarted or EffectTiming.OnTurnEnded or EffectTiming.OnCardPlayed or EffectTiming.OnDraw &&
                CardActions(effect).Any(action => action.Verb is ActionVerb.Draw or ActionVerb.Search or
                    ActionVerb.GrantTemporaryMana or ActionVerb.PlaceToken)) == true;
            if (!recurring || card.EffectDataList?.Any(effect => effect?.Timing == EffectTiming.EnterTrigger) == true)
                return 0;
            int enemy = 3 - _seat;
            int gap = Total(area, enemy, CombatType.Strength) - Total(area, _seat, CombatType.Strength) -
                PrintedStat(card, CombatType.Strength, _snapshot.FirstPlayerId == _seat);
            if (gap < card.Defense || IncomingSpiritPreventsDamage(area, card) && EnemyTrauma(area) < card.Defense)
                return 0;
            int power = Total(area, _seat, CombatType.Power) - Total(area, enemy, CombatType.Power);
            if (Pending(area, CombatType.Power) && ClaimSwing(area, power, power + card.Power) >= 25) return 0;

            int nextFirst = NextFirstSeat;
            int ReadyStrength(int seat) => _field[area].Where(role => role.ControllerId == seat && !role.IsCovert && ReadyNextAction(role))
                .Sum(role => role.CurrentStrength + (seat == nextFirst ? role.CurrentFirstStrikeStrength : 0));
            int nextGap = ReadyStrength(enemy) - ReadyStrength(_seat) - PrintedStat(card, CombatType.Strength, nextFirst == _seat);
            if (nextGap >= card.Defense) return 0;
            double deficit = _cards.Where(Character).Sum(role => TraumaBoardValue(role) * (role.ControllerId == _seat ? -1 : 1));
            return 6 + Math.Max(0, card.Cost) * 3 + Math.Min(6, gap - nextGap) -
                Math.Max(0, deficit) * 0.5 - Math.Max(0, _snapshot.TurnCount - 5) * 2;
        }

        private IEnumerable<ZoneCardRef> LowestCostDestructionVictims(StackEntrySnap entry)
        {
            if (entry.LowestCostDestructionAreaUid is not { Length: > 0 } area) return Array.Empty<ZoneCardRef>();
            var roles = _field[area].Where(card => Character(card) && !card.IsAttached).ToArray();
            if (roles.Length == 0 || roles.Any(card => Template(card) == null)) return Array.Empty<ZoneCardRef>();
            int lowest = roles.Min(card => Template(card).Cost);
            return roles.Where(card => Template(card).Cost == lowest);
        }

        private bool CanEscapeLowestCostDestruction(ZoneCardRef card) => !HasBattleImmunity(card) &&
            _stack.Any(entry => IsEnemy(entry) && LowestCostDestructionVictims(entry).Any(victim => victim.Uid == card.Uid));

        private bool PendingLethalTargeting(ZoneCardRef target)
        {
            if (target == null || _stack.Length == 0) return false;
            var board = ProjectedStack;
            return board.Cards.GetValueOrDefault(target.Uid)?.Departure != null ||
                !HasBattleImmunity(target) &&
                (HasUnprojectedThreat(target.Uid, board, StackImpact.Removal) ||
                 !PreventsDamage(target) && HasUnprojectedThreat(target.Uid, board, StackImpact.Damage));
        }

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
            int gap = Secrecy(3 - _seat) - Secrecy(_seat);
            var (win, tie, loss) = TormentDuelOdds(null);
            double sweep = (gap > 1 ? win : 0) + (gap > 0 ? tie : 0) + (gap >= 0 ? loss : 0);
            return -((1 - sweep) * WoundCost(victim, false) + sweep * WoundCost(victim, true));
        }

        private (double Win, double Tie, double Loss) TormentDuelOdds(string played)
        {
            int ours = OwnDuelForecast(played);
            int theirs = EnemyDuelForecast();
            if (ours == 0 && theirs == 0) return (0, 1, 0);
            return (ours - theirs) switch { > 0 => (0.8, 0.12, 0.08), < 0 => (0.15, 0.15, 0.7), _ => (0.25, 0.5, 0.25) };
        }

        private int OwnDuelForecast(string played = null, Func<PlayerCardData, int> bonus = null)
        {
            int hand = _cards.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && c.Uid != played)
                .Select(c =>
                {
                    var template = Template(c);
                    if (template == null) return 0;
                    int points = _opponent?.OwnHandDuelPoints?.TryGetValue(c.Uid, out int quoted) == true
                        ? quoted : BotOpponentInfo.PrintedDuelPoints(template);
                    return points + (bonus?.Invoke(template) ?? 0);
                }).DefaultIfEmpty(0).Max();
            return Math.Max(hand, _opponent == null ? 0 : BotOpponentInfo.TopDuelPoints(_opponent.OwnDeck, bonus));
        }

        private int EnemyDuelForecast(int otherwise = 5) => _opponent == null
            ? EnemyHand == 0 && DeckSize(3 - _seat) == 0 ? 0 : otherwise
            : Math.Max(_opponent.EstimatedDuelStrength, BotOpponentInfo.TopDuelPoints(_opponent.OpponentDeck));

        internal double Torment(string spellUid, int price)
        {
            var roles = _cards.Where(Character).ToArray();
            var foes = roles.Where(c => c.ControllerId == 3 - _seat).ToArray();
            int gap = Secrecy(_seat) - Secrecy(3 - _seat);
            var (winChance, tieChance, lossChance) = TormentDuelOdds(spellUid);
            double sweep = (gap >= 0 ? winChance : 0) + (gap > 0 ? tieChance : 0) + (gap > 1 ? lossChance : 0);
            double existing = roles.Where(c => c.Trauma > 0 && !HasBattleImmunity(c))
                .Sum(c => TraumaBoardValue(c) * (c.ControllerId == _seat ? -1 : 1));
            double chosen = foes.Select(c => (1 - sweep) * WoundCost(c, false) + sweep * WoundCost(c, true))
                .DefaultIfEmpty(0).Min();
            double value = 2 * (existing * sweep + chosen) + winChance * (gap <= 0 ? 8 : 3) - price * 2;
            return value > 5 ? 26 + value : 0;
        }

        private double ExpectedBattleLoss(string area, int deficit, ZoneCardRef changed = null, int hit = 0,
            ISet<string> removed = null, ZoneCardRef tapped = null)
        {
            if (deficit <= 0) return 0;
            bool Present(ZoneCardRef card) => removed?.Contains(card.Uid) != true;
            var remaining = _field[area].Where(Present).ToArray();
            int trauma = remaining.Where(c => c.ControllerId == 3 - _seat && Character(c) && !c.IsTapped && c != tapped)
                .Sum(c => Math.Max(0, c.GrantedAttributes?.GetValueOrDefault("创伤") ?? 0));
            int domains = DomainBalance(area, _seat, removed);
            var victims = remaining.Where(c => c.ControllerId == _seat && Character(c) && !HasBattleImmunity(c))
                .Select(c => (Health: Math.Max(1, RemainingDefense(c) - (c == changed ? hit : 0)), Value: TraumaBoardValue(c),
                    Shielded: c.HasDamageShield || IsSpirit(c) && domains > 0, TraumaBlocked: PreventsTrauma(c))).ToArray();
            int budget = Math.Min(deficit, victims.Sum(c => c.Health));
            int woundBudget = Math.Min(budget, trauma);
            var values = new double[budget + 1, woundBudget + 1];
            foreach (var victim in victims)
            {
                if (victim.Shielded && victim.TraumaBlocked) continue;
                int wound = victim.Shielded ? victim.Health : 0;
                for (int available = budget; available >= victim.Health; available--)
                    for (int wounds = woundBudget; wounds >= wound; wounds--)
                        values[available, wounds] = Math.Max(values[available, wounds],
                            values[available - victim.Health, wounds - wound] + victim.Value);
            }
            return values[budget, woundBudget];
        }

        // Score a legal transfer of combat icons only after the source's battle
        // and before the recipient's. Callers supply card-specific costs/benefits.
        internal int LaterBattleTransfer(string sourceUid, string targetUid, int blades)
        {
            var from = Find(sourceUid);
            var to = Find(targetUid);
            if (from == null || to == null || from.ControllerId != _seat || to.ControllerId != _seat ||
                !Character(from) || !Character(to) || to.IsTapped || blades <= 0 || _stack.Length != 0 ||
                _phase is < TurnManager.TurnPhase.CombatInvestigation or > TurnManager.TurnPhase.CombatPower)
                return 0;
            int a = AreaSlot(from.ZoneDetailId), b = AreaSlot(to.ZoneDetailId);
            if (a <= 0 || b <= a || _snapshot.CombatAreaNo < a || _snapshot.CombatAreaNo > b ||
                _snapshot.CombatAreaNo == a && _phase < TurnManager.TurnPhase.CombatStrength ||
                !Pending(to.ZoneDetailId, CombatType.Strength) ||
                (Pending(from.ZoneDetailId, CombatType.Power) && !from.IsTapped && Stat(from, CombatType.Power) > 0)) return 0;
            int lead = Total(to.ZoneDetailId, _seat, CombatType.Strength) -
                Total(to.ZoneDetailId, 3 - _seat, CombatType.Strength);
            return lead <= 0 && lead + blades > 0 ? 97 : lead < 0 && lead + blades == 0 ? 52 : 0;
        }

        internal bool ImminentHandLoss(string uid)
        {
            if (_player?.EnemyEffectDiscardBlocked == true ||
                Find(uid) is not { Zone: CardZone.Hand } card || card.ZoneOwnerId != _seat) return false;
            int hand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat);
            return _stack.Any(entry => IsEnemy(entry) && (Seat == 1 ? entry.P1PendingDiscard : entry.P2PendingDiscard) >= hand &&
                !ProjectedStack.Skipped.Contains(entry));
        }

        internal double FastRemovalTiming(string targetUid, string sourceUid, EffectData effect, bool actionPhaseOnly,
            IReadOnlyList<string> legalTargets = null)
        {
            var target = Find(targetUid);
            if (target?.ControllerId != 3 - _seat || effect?.Actions is not { Count: 1 } actions ||
                !SimpleSpiritAction(actions[0]) || actions[0].Verb is not (ActionVerb.Destroy or ActionVerb.Bounce or
                    ActionVerb.Tap or ActionVerb.Latent or ActionVerb.PutCardOnDeckTop or ActionVerb.DealDamage)) return 0;
            double timing = VisibleResponseTiming(target, effect, sourceUid, legalTargets);
            if (timing != 0) return timing;
            if (ImminentHandLoss(sourceUid)) return 22;
            if (actionPhaseOnly && _phase == ActionSecond && _stack.Length == 0 && OpponentPassed) return 18;
            return 0;
        }

        private bool OpponentPassed => (_snapshot.PassedSeatsMask & (1 << (2 - _seat))) != 0;

        internal int PaidRevealTiming(ZoneCardRef card, PlayerCardData template, bool ownStep, bool threatened)
        {
            if (threatened) return 52;
            if (_phase >= EndCleanup && _phase <= EndPassTurn) return 37;
            if (ownStep && _stack.Length == 0)
            {
                if (OpponentPassed || template?.EffectDataList?.Any(e => e?.Timing is
                    EffectTiming.UncoverTrigger or EffectTiming.OnCardPlayed || e?.ContinuousCostMod != null) == true) return 37;
                return 29;
            }
            int slot = AreaSlot(card.ZoneDetailId);
            return slot > 0 && slot == Math.Max(1, _snapshot.CombatAreaNo) && _phase is
                PreCombat or CombatInvestigation or CombatStrength or CombatPower ? 33 : 8;
        }

        // During the investigation window, two passes lead to the battle in the current region.
        internal double QuickBattleIntervention(string targetUid, EffectData effect, int cost, string sourceUid = null)
        {
            if (_phase is not (PreCombat or CombatInvestigation) || _stack.Length != 0 || effect?.Actions?.Count != 1 ||
                effect.CardCost != null || effect.SacrificeCost != null || effect.SacrificeManyCost != null ||
                !string.IsNullOrEmpty(effect.TapCharacterCostFilter)) return 0;
            var target = Find(targetUid);
            if (target == null || !Character(target) || !Pending(target.ZoneDetailId, CombatType.Strength) ||
                AreaSlot(target.ZoneDetailId) != Math.Max(1, _snapshot.CombatAreaNo) || AgainstShield(targetUid, effect, cost).Counters > 0) return 0;
            string area = target.ZoneDetailId;
            if (_phase == PreCombat && Pending(area, CombatType.Investigation) &&
                (Total(area, _seat, CombatType.Investigation) > 0 || Total(area, 3 - _seat, CombatType.Investigation) > 0)) return 0;
            var action = effect.Actions[0];
            if (!SimpleSpiritAction(action)) return 0;
            bool removes = action.Verb is ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.PutCardOnDeckTop && !HasBattleImmunity(target);
            bool taps = action?.Verb == ActionVerb.Tap;
            bool trauma = action.Args?.Contains("创伤") == true;
            int hit = action.Verb == ActionVerb.DealDamage && (trauma ? !PreventsTrauma(target) :
                action.Args?.Contains("不可防止") == true || !PreventsDamage(target)) &&
                Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out int damage) ? Math.Max(0, damage) : 0;
            removes |= hit >= RemainingDefense(target) && !HasBattleImmunity(target);
            if (!removes && !taps && hit == 0) return 0;
            int deficit = Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength);
            if (deficit <= 0) return 0;
            var source = Find(sourceUid);
            var gone = new HashSet<string>();
            if (removes) gone.Add(target.Uid);
            if (source?.ZoneDetailId == area && effect.ActivateCondition?.Contains("牺牲本", StringComparison.Ordinal) == true)
                gone.Add(source.Uid);
            gone.UnionWith(FollowingAttachments(gone).Select(card => card.Uid).ToArray());
            var tapped = taps ? target : TapsSource(effect) ? source : null;
            int after = deficit - _field[area].Where(c => !c.IsTapped && (c == tapped || c == source && TapsSource(effect) || gone.Contains(c.Uid)))
                .Sum(c => (c.ControllerId == _seat ? -1 : 1) * Stat(c, CombatType.Strength));
            double saved = ExpectedBattleLoss(area, deficit) - ExpectedBattleLoss(area, after, target, hit, gone, tapped);
            if (removes && target.ControllerId == _seat && action.Verb != ActionVerb.Bounce) saved -= TraumaBoardValue(target);
            if (removes && target.ControllerId != _seat && action.Verb == ActionVerb.Bounce) saved -= TraumaBoardValue(target) * 0.4;
            return saved > 0 ? Math.Max(0, Math.Min(55, saved * 2) - PreserveForNextContest(area, Template(source))) : 0;
        }
    }
}
