using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.IO;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private readonly GameSnapshot _snapshot;
        private readonly int _seat;
        private readonly PlayerSnapshot _player;
        private readonly TurnManager.TurnPhase _phase;
        private readonly ZoneCardRef[] _cards;
        private ILookup<string, ZoneCardRef> _fieldLookup;
        private ILookup<string, ZoneCardRef> _field => _fieldLookup ??= _cards
            .Where(c => c.Zone is CardZone.AreaZone or CardZone.AttachedZone && c.ZoneDetailId != null
                && (c.IsCovert || c.CurrentDefense >= 0))
            .ToLookup(c => c.ZoneDetailId);
        private readonly StackEntrySnap[] _stack;
        private readonly string _archetype;
        private readonly BotOpponentInfo _opponent;
        private readonly IReadOnlyDictionary<string, int> _ownLibrary;
        private int? _libraryBudget;

        internal int Seat => _seat;

        internal BotTactics(GameSnapshot snapshot, int seat, string archetype = null, BotOpponentInfo opponent = null,
            IReadOnlyDictionary<string, int> ownLibrary = null)
        {
            _snapshot = snapshot;
            _seat = seat;
            _purplePlan = archetype == RadioPurple;
            _radioHandSafe = _purplePlan || archetype == RadioHandSafe;
            _reserveRadio = archetype == RadioReserve;
            _balanceRadio = _reserveRadio || archetype == RadioBalance;
            _hatch = _balanceRadio || _radioHandSafe || archetype is RadioHatch or RadioNest;
            _guardRadio = archetype is RadioGuard or RadioNest;
            _radioCocoon = _hatch || archetype == RadioCocoon;
            _rush = ExtendedRadio(archetype) || _radioCocoon || archetype is RadioRush or RadioBoth or RadioLong;
            _earlyRadio = archetype is RadioEarly or RadioBoth;
            _trialVersion = _rush || _earlyRadio ? RadioSync : archetype;
            _poolVersion = ParentStyle(archetype);
            _archetype = BasePoolStyle(archetype);
            _opponent = opponent;
            _ownLibrary = ownLibrary;
            _player = snapshot?.Players?.Find(p => p?.PlayerId == seat);
            _phase = (TurnManager.TurnPhase)(snapshot?.CurrentPhase ?? 0);
            _cards = snapshot?.Zones?.Where(c => c != null).ToArray() ?? Array.Empty<ZoneCardRef>();
            _stack = snapshot?.Stack?.Where(e => e != null && !e.Resolving).ToArray() ?? Array.Empty<StackEntrySnap>();
        }

        internal static bool IsCard(ZoneCardRef card, string id) =>
            card?.TemplateUid?.StartsWith(id + "_", StringComparison.Ordinal) == true;

        internal static IEnumerable<EffectAction> CardActions(EffectData effect)
        {
            if (effect == null) yield break;
            if (effect.Modes?.Count is > 0)
            {
                foreach (var mode in effect.Modes)
                {
                    if (mode == null) continue;
                    foreach (var action in mode.Effect == null ? mode.Actions.AsEnumerable() : CardActions(mode.Effect))
                        if (action != null) yield return action;
                }
                yield break;
            }
            foreach (var action in effect.Actions ?? new())
                if (action != null) yield return action;
        }

        private bool IsEnemy(StackEntrySnap entry) => (entry.ControllerId > 0 ? entry.ControllerId : entry.OwnerId) == 3 - _seat;
        private static bool AimsAt(StackEntrySnap entry, string uid) => entry.Targets?.Any(t => t?.CardUid == uid) == true;
        private ZoneCardRef Find(string uid)
        {
            if (uid != null)
                foreach (var card in _cards)
                    if (card.Uid == uid) return card;
            return null;
        }
        private static PlayerCardData Template(ZoneCardRef card) =>
            card == null || card.IsHidden ? null : CardTemplateLookup.ResolveByUid(card.TemplateUid) as PlayerCardData;
        private static bool Character(ZoneCardRef card) =>
            card.Zone == CardZone.AreaZone && !card.IsCovert && !card.IsHidden
            && (Template(card)?.CategoryFlag.HasFlag(CardCategory.Character) == true || card.CurrentDefense > 0);

        private bool Pending(string area, CombatType type)
        {
            if (area != null && ((_snapshot?.SkippedAreaContests?.GetValueOrDefault(area) ?? 0) & (1 << (int)type)) != 0)
                return false;
            if (_phase < CombatInvestigation) return true;
            if (_phase > CombatPower) return false;
            var areaCard = _snapshot?.AreaCards?.Find(c => c?.Uid == area);
            if (Script.IO.WebSafeText.TryParseInt(areaCard?.ZoneDetailId, out int slot) && _snapshot.CombatAreaNo > 0
                && slot != _snapshot.CombatAreaNo) return slot > _snapshot.CombatAreaNo;
            return (int)_phase < (int)CombatInvestigation + (int)type;
        }

        private int Total(string area, int seat, CombatType type)
        {
            int total = 0;
            foreach (var card in _field[area])
                if (card.ControllerId == seat && !card.IsTapped)
                    total = checked(total + Stat(card, type));
            return total;
        }

        private int Stat(ZoneCardRef card, CombatType type)
        {
            bool first = card.ControllerId == _snapshot?.FirstPlayerId;
            if (card.IsCovert) return type == CombatType.Power && !card.CovertPowerSuppressed ? 1 : 0;
            return type switch
            {
                CombatType.Investigation => card.CurrentInvestigation + (first ? card.CurrentFirstStrikeInvestigation : 0),
                CombatType.Strength => card.CurrentStrength + (first ? card.CurrentFirstStrikeStrength : 0),
                _ => card.CurrentPower,
            };
        }

        private (int Mine, int Enemy) Marks(string area)
        {
            var mark = _snapshot?.AreaMarks?.Find(m => m?.AreaUid == area);
            return _seat == 1 ? (mark?.P1 ?? 0, mark?.P2 ?? 0) : (mark?.P2 ?? 0, mark?.P1 ?? 0);
        }

        private (int Threshold, int Score) Prize(string area)
        {
            var slot = _snapshot?.AreaCards?.Find(c => c?.Uid == area);
            var template = CardTemplateLookup.ResolveByUid(slot?.TemplateUid);
            return template switch
            {
                AreaCardData region => (region.RequiredPower, region.Score),
                PlayerCardData task when task.IsTaskArea => (task.TaskRequiredPower, task.Score),
                _ => (0, 0),
            };
        }

        internal double Landing(string area, PlayerCardData card, bool covert = false, bool includeClaim = true)
        {
            if (area == null || (!covert && card == null)) return 0;
            bool first = _snapshot.FirstPlayerId == _seat;
            int eye = covert ? 0 : card.Investigation + (first ? card.FirstStrikeInvestigation : 0);
            int blade = covert ? 0 : card.Strength + (first ? card.FirstStrikeStrength : 0);
            int star = covert ? 1 : card.Power + (first ? card.FirstStrikePower : 0);
            double loss = !covert && card.Defense > 0 && Pending(area, CombatType.Strength)
                && Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength) - blade >= card.Defense
                ? Math.Min(15, 5 + Math.Max(0, card.Cost) * 2) : 0;
            return Landing(area, eye, blade, star, includeClaim) - loss +
                (includeClaim ? LibraryClaimPlacement(area, card, star) : 0);
        }

        internal double GenesisLanding(string area) => Landing(area, 1, 1, 1);

        internal double BattlefieldOpportunity(PlayerCardData card, int cost)
        {
            var action = _snapshot?.FirstPlayerId == _seat ? ActionFirst : ActionSecond;
            if (card == null || !card.CategoryFlag.HasFlag(CardCategory.Character) ||
                card.CannotBePlayedNormally || card.PlayFromGraveyardOnly || card.ExtraCost != null ||
                _phase > action || _player == null || cost < 0 ||
                cost > _player.AvailableMana || !MeetsLoyalty(card) ||
                (!string.IsNullOrEmpty(card.UniqueField) && _cards.Any(c => c.ControllerId == _seat &&
                    Character(c) && Template(c)?.UniqueField == card.UniqueField))) return 0;
            return Math.Clamp((_snapshot.AreaCards ?? new()).Where(area => area?.Uid != null &&
                    !_stack.Any(entry => entry.WonAreaUid == area.Uid))
                .Select(area => Landing(area.Uid, card) + EntryTactics(card, area.Uid))
                .DefaultIfEmpty(0).Max() * 0.25, 0, 15);
        }

        private double Landing(string area, int eye, int blade, int star, bool includeClaim = true, ISet<string> removed = null)
        {
            int LiveTotal(int seat, CombatType type) => removed == null ? Total(area, seat, type) :
                _field[area].Where(card => card.ControllerId == seat && !card.IsTapped && !removed.Contains(card.Uid))
                    .Sum(card => Stat(card, type));
            int Opposing(CombatType type) => LiveTotal(3 - _seat, type);
            double Swing(CombatType type, int gain, int weight)
            {
                if (gain <= 0 || !Pending(area, type)) return 0;
                int gap = Opposing(type) - LiveTotal(_seat, type);
                return gap < 0 ? -Math.Min(3, -gap - 1)
                    : gain > gap ? weight : gain == gap ? weight * 0.4 : gain * 0.35;
            }
            int powerGap = LiveTotal(_seat, CombatType.Power) - Opposing(CombatType.Power);
            double claim = includeClaim && Pending(area, CombatType.Power) ? ClaimSwing(area, powerGap, powerGap + star) : 0;
            var prior = OpposingPrior();
            return claim + Swing(CombatType.Investigation, eye, LibraryBudget() > 0 && !DrawBlocked(_seat) ? 8 : 0)
                * prior.Investigation + Swing(CombatType.Strength, blade, 6) * prior.Strength
                + Swing(CombatType.Power, star, 7) * prior.Power - DistrictConcession(area);
        }

        private int BattleLoss(ZoneCardRef target)
            => !Pending(target.ZoneDetailId, CombatType.Strength) ? 0
                : Math.Max(0, Total(target.ZoneDetailId, 3 - _seat, CombatType.Strength)
                    - Total(target.ZoneDetailId, _seat, CombatType.Strength));

        internal bool PreventsDamage(ZoneCardRef card, PlayerCardData template = null)
        {
            if (card == null || card.IsCovert || card.IsHidden || string.IsNullOrEmpty(card.ZoneDetailId)) return false;
            if (card.HasDamageShield) return true;
            return IsSpirit(card, template) && DomainBalance(card.ZoneDetailId, card.ControllerId) > 0;
        }

        internal double Shield(string uid)
        {
            var target = Find(uid);
            if (target == null || target.ControllerId != _seat || target.IsCovert || target.HasDamageShield) return 0;
            if (_stack.Length > 0 && ProjectedStack.Cards.TryGetValue(uid, out var after))
            {
                var withShield = ProjectStack(shieldTarget: uid);
                var shielded = withShield.Cards[uid];
                if (shielded.Departure != null) return 0;
                if (after.Departure != null) return 82;
                int prevented = ProjectedHealth(shielded, withShield) - ProjectedHealth(after, ProjectedStack);
                if (!ProjectedDamageProtection(after, ProjectedStack) &&
                    HasUnprojectedThreat(uid, ProjectedStack, StackImpact.Damage)) return 82;
                int battle = ProjectedBattleLoss(target, ProjectedStack);
                if (_archetype == "yellow-white-spells")
                    return prevented > 0 && battle >= ProjectedHealth(after, ProjectedStack) ? 76 : 0;
                if (!ProjectedDamageProtection(after, ProjectedStack) && battle > 0 &&
                    (_phase == PreCombat || battle >= ProjectedHealth(after, ProjectedStack))) return 55 + Math.Min(battle, 8);
                return prevented > 0 && prevented * 2 >= ProjectedHealth(shielded, withShield) ? 28 + Math.Min(14, prevented * 3) : 0;
            }
            if (PreventsDamage(target)) return 0;
            int health = RemainingDefense(target);
            int loss = BattleLoss(target);
            if (_archetype == "yellow-white-spells" &&
                (_stack.Length != 0 || loss < health || !BeforeLocalContest(target.ZoneDetailId, CombatType.Strength))) return 0;
            return loss > 0 && (_phase == PreCombat || loss >= health) ? 55 + Math.Min(loss, 8) : 0;
        }

        internal static bool IsCounter(PlayerCardData card) =>
            card?.EffectDataList?.Any(e => e?.Timing == EffectTiming.OnSorceryCast
                && e.Actions?.Any(a => a?.Verb is ActionVerb.TerminateStackPlay or ActionVerb.TerminateSelectedStackEntry) == true) == true;

        internal double Counter(string uid, string answerUid, PlayerCardData answer, int price, IEnumerable<ZoneCardRef> hand,
            Func<string, PlayerCardData> templateOf, Func<string, int?> playCost)
        {
            var entry = _stack.FirstOrDefault(e => e.SourceUid == uid && IsEnemy(e));
            if (entry == null || ProjectedStack.Skipped.Contains(entry) ||
                entry.IntrinsicTerminationProtection || entry.TerminationProtectors?.Count > 0) return 0;
            double threatened = 0;
            if (entry.BoardArrival != null || entry.BoardChange != null || entry.BoardSteps != null ||
                !entry.BoardForecastOpaque && entry.FixedTargetDamage.HasValue)
            {
                var without = ProjectStack(ignored: entry);
                foreach (var (cardUid, before) in ProjectedStack.Cards)
                {
                    var card = before.Card;
                    if (card.ControllerId != _seat || !Character(card)) continue;
                    if (!without.Cards.TryGetValue(cardUid, out var after) || after.Departure != null) continue;
                    if (before.Departure != null || (ProjectedHealth(before, ProjectedStack) <= ProjectedBattleLoss(card, ProjectedStack) &&
                        !ProjectedDamageProtection(before, ProjectedStack) &&
                        (ProjectedHealth(after, without) > ProjectedBattleLoss(card, without) || ProjectedDamageProtection(after, without))))
                        threatened += TraumaBoardValue(card);
                    else if (before.Tapped && !after.Tapped && !card.IsTapped && Pending(card.ZoneDetailId, CombatType.Power))
                        threatened += Math.Min(18, card.CurrentPower * 3);
                }
            }
            else
                threatened = entry.Targets?.Select(t => Find(t?.CardUid)).Where(t => t?.ControllerId == _seat)
                    .Sum(target => entry.Impact.HasFlag(StackImpact.Removal) ||
                        entry.Impact.HasFlag(StackImpact.Damage) && !PreventsDamage(target)
                        ? 8 + Math.Max(0, target.CurrentDefense) + target.CurrentStrength + target.CurrentPower : 0) ?? 0;
            threatened = Math.Max(threatened, LowestCostDestructionVictims(entry)
                .Where(card => card.ControllerId == _seat && !HasBattleImmunity(card))
                .Select(TraumaBoardValue).DefaultIfEmpty(0).Max());
            if (threatened > 0) return 70 + threatened;
            var current = Template(Find(uid)) ?? CardTemplateLookup.ResolveByUid(entry.SourceTemplateUid) as PlayerCardData;
            if (entry.IsCard && current?.CategoryFlag.HasFlag(CardCategory.Character) == true)
            {
                if (_archetype == "yellow-white-spells" && answer?.UID?.StartsWith("XQ004_", StringComparison.Ordinal) == true)
                {
                    if (current.UID?.Split('_')[0] is "XQ031" or "JC080" or "JC052" or "JC094") return 150;
                    if (!entry.Impact.HasFlag(StackImpact.Removal) && !entry.Impact.HasFlag(StackImpact.Damage) &&
                        UseAnswerTiming && CanSaveErase(current, playCost)) return 0;
                    if (MajorThreatWindow() && current.Cost <= 4 && !MustRace() &&
                        !entry.Impact.HasFlag(StackImpact.Removal) && !entry.Impact.HasFlag(StackImpact.Damage)) return 0;
                }
                if (ReserveCounterForFollowUp(entry, current, answerUid, answer, price, hand, templateOf, playCost)) return 0;
                return current.Cost >= 3 || current.Strength >= 3 ? 40 + Math.Max(0, current.Cost) : 0;
            }
            int enemy = 3 - _seat;
            int draw = DrawBlocked(enemy) ? 0 : enemy == 1 ? entry.P1PendingDraw : entry.P2PendingDraw;
            int take = enemy == 1 ? entry.P1PendingTake : entry.P2PendingTake;
            int deck = DeckSize(enemy);
            if (draw + take >= 2 && draw <= Math.Max(0, deck - take) && EnemyHand < 5)
                return 38 + Math.Min(21, (draw + take) * 5) - price * 2;
            return 0;
        }

        private bool ReserveCounterForFollowUp(StackEntrySnap entry, PlayerCardData current, string answerUid,
            PlayerCardData answer, int price,
            IEnumerable<ZoneCardRef> hand, Func<string, PlayerCardData> templateOf, Func<string, int?> playCost)
        {
            int enemy = 3 - _seat;
            if (_opponent == null || answer?.UID?.StartsWith("XQ004_", StringComparison.Ordinal) != true ||
                _phase != (_snapshot.FirstPlayerId == enemy ? ActionFirst : ActionSecond) ||
                entry.Impact.HasFlag(StackImpact.Removal) || entry.Impact.HasFlag(StackImpact.Damage) ||
                entry.Targets?.Any(t => Find(t?.CardUid)?.ControllerId == _seat) == true ||
                current.EffectDataList?.Any(e => e?.Timing == EffectTiming.EnterTrigger && e.Actions?.Any(a =>
                    a?.Verb is ActionVerb.DealDamage or ActionVerb.Destroy or ActionVerb.Discard or ActionVerb.GainControl) == true) == true)
                return false;

            string area = entry.Targets?.FirstOrDefault(t => t?.AreaUid != null)?.AreaUid;
            if (area != null)
            {
                var (_, theirMarks) = Marks(area);
                var (threshold, _) = Prize(area);
                int margin = Total(area, enemy, CombatType.Power) + current.Power - Total(area, _seat, CombatType.Power);
                if (threshold > 0 && theirMarks + Math.Max(0, margin) >= threshold) return false;
            }

            static double Commitment(PlayerCardData card) => 8 + Math.Max(0, card.Cost) * 3 + card.Strength * 2 +
                card.Investigation * 2 + card.Power * 4 + card.Defense;
            double cutoff = Commitment(current) * 1.5 + 8;
            bool stronger = _opponent.Hand.Any(c => c.Cost >= 0 && c.Cost <= _opponent.Mana &&
                c.Card.CategoryFlag.HasFlag(CardCategory.Character) && !c.Card.CannotBePlayedNormally &&
                !c.Card.PlayFromGraveyardOnly && !c.Card.RequiresCoreLoyalty &&
                c.Card.EffectDataList?.Any(e => e?.PreventStackTermination == true) != true &&
                Commitment(c.Card) >= cutoff && MeetsLoyalty(c.Card, enemy));
            if (!stronger) return false;
            int spare = (_player?.AvailableMana ?? 0) - price;
            return !hand.Any(c => c.Uid != answerUid && (templateOf?.Invoke(c.Uid) ?? Template(c)) is { } counter &&
                counter.UID?.StartsWith("XQ004_", StringComparison.Ordinal) == true &&
                !counter.CannotBePlayedNormally && MeetsLoyalty(counter) &&
                (playCost?.Invoke(c.Uid) ?? counter.Cost) is int cost && cost >= 0 && cost <= spare);
        }

        internal readonly record struct ReactionOption(string Uid, string EffectId, int Cost, double Value, string Window,
            IReadOnlyList<ActivationPaymentSnap> Materials = null, int Renown = 0);

        internal IEnumerable<ReactionOption> ReactionOptions(IEnumerable<ZoneCardRef> hand,
            Func<string, PlayerCardData> templateOf, Func<string, int?> costOf,
            Func<string, string, EffectData> abilityOf = null, Func<string, string, int?> abilityCost = null)
        {
            int mana = _player?.AvailableMana ?? 0;
            if (_phase > CombatPower) yield break;
            var endangered = _cards.Where(c => c.ControllerId == _seat && Character(c) && !PreventsDamage(c) &&
                BattleLoss(c) >= RemainingDefense(c)).OrderByDescending(TraumaBoardValue).FirstOrDefault();
            double battleRisk = endangered == null ? 0 : TraumaBoardValue(endangered);
            bool facingMana = _snapshot?.Players?.Any(p => p?.PlayerId == 3 - _seat && p.AvailableMana >= 2) == true;
            bool enemyMayRespond = facingMana && (EnemyHand > 0 || _snapshot.View?.ViewerPlayerId != _seat);

            (double Value, string Area, string Target) Removal(EffectData effect, int cost, IEnumerable<string> candidates)
            {
                double result = 0;
                string area = null;
                string picked = null;
                if (candidates == null) return (0, null, null);
                foreach (var targetUid in candidates)
                {
                    var target = Find(targetUid);
                    if (target == null || target.ControllerId != 3 - _seat || !Character(target) || HasBattleImmunity(target) ||
                        AgainstShield(targetUid, effect, cost).Counters > 0) continue;
                    var swing = RemovalSwing(targetUid, effect, cost);
                    if (effect?.Actions?.Any(action => action?.Verb is ActionVerb.Destroy or ActionVerb.Bounce &&
                        !action.Optional && string.IsNullOrEmpty(action.RequirePredicate)) == true)
                        swing += TraumaBoardValue(target);
                    if (effect?.Actions?.Any(action => action?.Verb == ActionVerb.DealDamage && !action.Optional &&
                        string.IsNullOrEmpty(action.RequirePredicate) && !PreventsDamage(target) &&
                        Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out int damage) && damage >= RemainingDefense(target)) == true)
                        swing = Math.Max(swing, TraumaBoardValue(target));
                    if (target.ZoneDetailId != null)
                        swing += Math.Max(0, EntryContestSwing(target.ZoneDetailId, target, null));
                    double value = swing - cost * 3 - 6;
                    if (value <= result) continue;
                    result = value;
                    area = target.ZoneDetailId;
                    picked = targetUid;
                }
                return (result, area, picked);
            }

            if (!SorceryLocked && templateOf != null)
                foreach (var held in hand)
                {
                    var play = _snapshot.View?.PlayTargets?.Find(row => row?.SourceUid == held.Uid);
                    if (play?.NormalPlayBlocked == true) continue;
                    var card = templateOf(held.Uid);
                    int cost = costOf?.Invoke(held.Uid) ?? card?.Cost ?? 0;
                    if (card == null || cost < 0 || cost > mana || !MeetsLoyalty(card) || !card.CanPlayAsResponse()) continue;
                    if (IsCard(held, "JC078"))
                    {
                        if (battleRisk > 0) yield return new ReactionOption(held.Uid, null, cost,
                            battleRisk * 2, "battle:" + endangered.ZoneDetailId);
                    }
                    else if (IsCounter(card))
                    {
                        if (enemyMayRespond) yield return new ReactionOption(held.Uid, null, cost, 36, "stack:counter");
                    }
                    else if (CastEffect(card) is { } effect && effect.Actions?.Any(action =>
                        action?.Verb is ActionVerb.DealDamage or ActionVerb.Destroy or ActionVerb.Bounce) == true)
                    {
                        var (value, area, _) = Removal(effect, cost, play?.TargetUids);
                        if (value > 0) yield return new ReactionOption(held.Uid, null, cost, value, "battle:" + area);
                    }
                }

            if (abilityOf == null || _snapshot.View?.AbilityTargets == null) yield break;
            foreach (var projected in _snapshot.View.AbilityTargets)
            {
                if (projected == null) continue;
                var quote = _snapshot.View.ActivationAbilities?.Find(row => row.SourceUid == projected.SourceUid &&
                    row.EffectId == projected.EffectId && row.Activatable);
                if (quote == null) continue;
                var ability = abilityOf(projected.SourceUid, projected.EffectId);
                int cost = quote.ManaPayment ?? abilityCost?.Invoke(projected.SourceUid, projected.EffectId) ?? ability?.Cost ?? 0;
                if (cost < 0 || cost > mana || ability?.ActivateWindow?.StartsWith("快速", StringComparison.Ordinal) != true ||
                    ability.Actions?.Any(a => a?.Verb is ActionVerb.DealDamage or ActionVerb.Destroy or ActionVerb.Bounce) != true) continue;
                foreach (var group in projected.TargetUids.GroupBy(uid => Find(uid)?.ZoneDetailId))
                {
                    var (value, area, target) = Removal(ability, cost, group);
                    if (value <= 0) continue;
                    if (quote.PaymentOptions is not { Count: > 0 } options)
                    {
                        double net = value - (quote.FixedPayment?.Sum(MaterialLoss) ?? 0) - quote.RenownPayment * 2;
                        if (net > 0) yield return new ReactionOption(projected.SourceUid, projected.EffectId, cost, net,
                            "battle:" + area, quote.FixedPayment, quote.RenownPayment);
                        continue;
                    }
                    foreach (var plan in ActivationPlans(projected.SourceUid, projected.EffectId, target, options))
                    {
                        double net = value - plan.Loss - quote.RenownPayment * 2;
                        if (net > 0) yield return new ReactionOption(projected.SourceUid, projected.EffectId, cost + (plan.Variable ?? 0),
                            net, "battle:" + area, plan.Materials.Values.SelectMany(cards => cards).ToArray(), quote.RenownPayment);
                    }
                }
            }
        }

        private bool PowerTieUseful(string area)
        {
            var (mine, enemy) = ClaimMarks(area);
            var (threshold, _) = Prize(area);
            return threshold <= 0 || Claimable(area, mine + 1, enemy) ||
                Claimable(area, enemy + 1, mine) || mine >= enemy;
        }

        internal int LibraryBudget() => _libraryBudget ??= CalculateLibraryBudget();

        private int CalculateLibraryBudget()
        {
            if (_snapshot?.Zones == null) return int.MaxValue;
            int deck = _cards.Count(c => c.Zone == CardZone.Deck && c.ZoneOwnerId == _seat);
            if (deck == 0 && _snapshot.View?.ViewerPlayerId != _seat) return int.MaxValue;
            return Math.Max(0, Math.Min(deck - 2, MandatoryLibraryMargin(deck) - 1) - ExpectedEmployeeDraws());
        }

        private int Progress(ZoneCardRef plan) =>
            plan?.Counters?.TryGetValue(GameMarkers.Advance, out int marks) == true ? marks : 0;

        internal int GenesisProgress(string uid) => Progress(Find(uid));

        private int GenesisValue(int progress)
        {
            if (_opponent?.ControlsOwnLibrary == true)
            {
                int slots = Math.Min(progress, _opponent.OwnDeck.Count);
                var observed = _opponent.OwnDeck.Where(c => c.Position is int position && position < slots).ToArray();
                return _opponent.OwnDeck.Where(c => (c.Position is int position && position < slots
                        || c.Position == null && observed.Length < slots)
                    && c.Card.Cost >= 0 && c.Card.Cost <= progress && c.Card.CategoryFlag.HasFlag(CardCategory.Character))
                    .Select(c => 37 + c.Card.Cost * 6).DefaultIfEmpty(0).Max();
            }
            var knownTop = _opponent?.OwnTopCharacterCosts;
            if (knownTop != null)
                return knownTop.Take(progress).Where(cost => cost >= 0 && cost <= progress)
                    .Select(cost => 37 + cost * 6).DefaultIfEmpty(0).Max();
            int remaining = _cards.Count(c => c.Zone == CardZone.Deck && c.ZoneOwnerId == _seat);
            return remaining == 0 || progress <= 1 ? 0 : Math.Min(64, 16 + Math.Min(progress, remaining) * 9);
        }

        internal double GenesisRouteValue(int progress)
        {
            if (_opponent?.OwnTopCharacterCosts == null || _opponent.OwnDeck.Count == 0 || _snapshot.AreaCards.Count == 0)
                return GenesisValue(progress);
            double Value(PlayerCardData card)
            {
                if (card.Cost < 0 || card.Cost > progress || !card.CategoryFlag.HasFlag(CardCategory.Character)) return 0;
                if (!string.IsNullOrEmpty(card.UniqueField) && _cards.Any(c => c.ControllerId == _seat && ActiveFieldCard(c) &&
                    Template(c)?.UniqueField == card.UniqueField)) return 0;
                double landing = _snapshot.AreaCards.Where(c => c?.Uid != null).Select(area =>
                {
                    int deficit = Total(area.Uid, 3 - _seat, CombatType.Strength) - Total(area.Uid, _seat, CombatType.Strength) - card.Strength;
                    if (Pending(area.Uid, CombatType.Strength) && card.Defense > 0 && deficit >= card.Defense &&
                        (!card.HasUnconditionalInherentKeyword("灵体") || DomainBalance(area.Uid, _seat) + card.MagicDomains.Count <= 0))
                        return -45;
                    return Landing(area.Uid, card) * 0.5;
                }).DefaultIfEmpty(0).Max();
                return Math.Max(0, 37 + card.Cost * 6 + landing);
            }
            return UpcomingLibraryCards(_seat, progress, Value).Select(Value).DefaultIfEmpty(0).Max();
        }

        internal double ProgressTapLoss(string uid)
        {
            var helper = Find(uid);
            if (helper?.ZoneDetailId == null || helper.IsTapped) return 0;
            return new[] { CombatType.Investigation, CombatType.Strength, CombatType.Power }
                .Where(type => Pending(helper.ZoneDetailId, type)).Sum(type => Stat(helper, type)) * 1.5;
        }

        internal int GenesisFinish(string uid, int spendable)
        {
            int progress = Progress(Find(uid));
            int current = GenesisValue(progress);
            int future = GenesisValue(progress + Math.Min(2, spendable));
            return current < 34 || future > current + 7 ? 0 : current;
        }

        internal int GenesisAdvance(string uid, int spendable = 2)
        {
            int progress = Progress(Find(uid));
            int current = GenesisValue(progress);
            if (GenesisValue(progress + 1) > current) return progress < 2 ? 54 : 72;
            // The next marker can be useful even when the first affordable payload is two steps away.
            return progress < 7 && GenesisValue(progress + Math.Clamp(spendable, 1, 4)) > current ? 39 : 0;
        }

        internal int GenesisSupport(string planUid, int amount)
        {
            var plan = Find(planUid);
            return !IsCard(plan, "BH032") || plan.ControllerId != _seat ? 0
                : GenesisValue(Progress(plan) + amount) > GenesisValue(Progress(plan)) ? 80 : 0;
        }
    }
}
