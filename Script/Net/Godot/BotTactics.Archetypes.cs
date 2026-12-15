using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Manager;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal readonly record struct ShieldPressure(int Counters, bool Removal, int Expense, double Worth)
        {
            internal double Limit(double score) => Counters == 0 ? score
                : Math.Min(score, Math.Min(16, Worth * 0.5) - Expense - 2 * Counters);
        }

        internal static EffectData CastEffect(PlayerCardData card)
        {
            CardEffectFactory.EnsureEffects(card);
            return card?.EffectDataList?.Any(e => e?.PreventStackTermination == true) == true ? null
                : card?.EffectDataList?.FirstOrDefault(e => e?.Timing == EffectTiming.OnSorceryCast && e.Target?.NeedsSelection == true);
        }

        internal ShieldPressure AgainstShield(string uid, EffectData effect, int cost)
        {
            var target = Find(uid);
            int shields = target?.Counters?.GetValueOrDefault(GameMarkers.Shield) ?? 0;
            if (shields <= 0 || target.ShieldTriggerBlocked || target.ControllerId != 3 - _seat || target.IsPlanFaceDown ||
                target.Zone is not (CardZone.AreaZone or CardZone.AttachedZone) ||
                effect?.Actions is not { Count: 1 } actions || effect.PreventStackTermination || effect.NeedsAreaTarget ||
                effect.Modes?.Count > 0 || MultiTargetSlots.IsMultiTarget(effect) ||
                effect.SacrificeCost != null || effect.SacrificeManyCost != null || effect.CardCost != null ||
                effect.CounterCost != null || !string.IsNullOrEmpty(effect.TapCharacterCostFilter) ||
                effect.RenownCost > 0 || effect.RenownAltCost > 0 ||
                effect.ActivateCondition is not (null or "" or "横置本角色" or "横置本附属") ||
                actions[0]?.RequireActualSacrifice == true || !SimpleSpiritAction(actions[0])) return default;
            var action = actions[0];
            bool removal = action.Verb is ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.GainControl or ActionVerb.PutCardOnDeckTop;
            bool damage = action.Verb == ActionVerb.DealDamage;
            bool pressure = removal || damage || action.Verb == ActionVerb.Tap;
            if (!pressure) return default;
            if (damage)
            {
                if (action.Args?.Any(arg => arg is "自身" or "结附宿主" or "目标玩家自选其角色") == true) return default;
                bool trauma = action.Args?.Contains("创伤") == true;
                bool protectedFromHit = trauma ? PreventsTrauma(target)
                    : action.Args?.Contains("不可防止") != true && PreventsDamage(target);
                removal = !protectedFromHit && WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out int amount) &&
                    amount >= RemainingDefense(target);
            }
            removal &= !HasBattleImmunity(target);
            double worth = 12 + Math.Max(0, Template(target)?.Cost ?? 0) * 3
                + Math.Max(0, target.CurrentPower) * 4 + Math.Max(0, target.CurrentStrength) * 2;
            return new ShieldPressure(shields, removal, Math.Max(0, cost) + (removal ? 5 : 0), worth);
        }

        private bool IncomingAmbush(string area) => _stack.Any(e => IsEnemy(e) && e.IsCard &&
            e.Kind == (int)ResolveKind.PlayToArea && e.Targets?.Any(t => t?.AreaUid == area) == true &&
            CardTemplateLookup.ResolveByUid(e.SourceTemplateUid) is PlayerCardData entrant &&
            entrant.CategoryFlag.HasFlag(CardCategory.Character) && entrant.Cost >= 5);

        internal bool WaitForAmbush(ZoneCardRef card) => _archetype == "green-black-renown" &&
            IsCard(card, "LC002") && IncomingAmbush(card.ZoneDetailId) && MeetsLoyalty(Template(card));

        private bool ReadyEmployee(ZoneCardRef card) => card.ControllerId == _seat &&
            card.Zone == CardZone.AttachedZone && !card.PrintedEffectsSuppressed && IsCard(card, "BH012");

        private bool WinningCovert(ZoneCardRef host) => host?.ControllerId == _seat && host.IsCovert &&
            !host.IsTapped && !host.CovertPowerSuppressed && !string.IsNullOrEmpty(host.ZoneDetailId) &&
            Pending(host.ZoneDetailId, CombatType.Power) &&
            Total(host.ZoneDetailId, _seat, CombatType.Power) > Total(host.ZoneDetailId, 3 - _seat, CombatType.Power);

        private int ExpectedEmployeeDraws() => _cards.Count(c => ReadyEmployee(c) && WinningCovert(Find(c.AttachedToUid)));

        internal double GreenEmployeePlay(string hostUid)
        {
            var host = Find(hostUid);
            if (!WinningCovert(host) || LibraryBudget() <= 1 ||
                _cards.Any(c => ReadyEmployee(c) && c.AttachedToUid == hostUid)) return BotArchetypePolicy.Hold;
            int margin = Total(host.ZoneDetailId, _seat, CombatType.Power) - Total(host.ZoneDetailId, 3 - _seat, CombatType.Power);
            bool nightPatrol = _cards.Any(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && IsCard(c, "BQ020"));
            return ((_snapshot?.TurnCount ?? 1) <= 3 ? 74 : 34) + Math.Min(8, margin * 2) + (nightPatrol ? 9 : 0);
        }

        internal double GreenEmployeeSetup(ZoneCardRef card, string area, int spendable, Func<string, int?> quote)
        {
            if (_archetype != "green-black-renown" || (_snapshot?.TurnCount ?? 1) > 3 ||
                Template(card)?.HasUnconditionalInherentKeyword("公开") == true ||
                _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat) < 4 ||
                _cards.Any(c => c.ControllerId == _seat && SnapshotFilter.IsAreaCovert(c)) ||
                !Pending(area, CombatType.Power) || LibraryBudget() <= 2 ||
                Total(area, _seat, CombatType.Power) < Total(area, 3 - _seat, CombatType.Power)) return 0;
            bool canAttach = _cards.Any(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && IsCard(c, "BH012") &&
                Template(c) is { } employee && MeetsLoyalty(employee) &&
                (quote?.Invoke(c.Uid) ?? employee.Cost) < spendable);
            return canAttach ? 46 + (IsCard(card, "LC002") ? 6 : 0) : 0;
        }

        internal bool WaitForEmployee(ZoneCardRef host, PlayerCardData revealed)
        {
            if (_archetype != "green-black-renown" || !WinningCovert(host) || LibraryBudget() <= 0 ||
                !_cards.Any(c => ReadyEmployee(c) && c.AttachedToUid == host.Uid) ||
                _stack.Any(e => IsEnemy(e) && AimsAt(e, host.Uid))) return false;
            string area = host.ZoneDetailId;
            if (revealed == null || !Pending(area, CombatType.Strength)) return true;
            int before = Total(area, _seat, CombatType.Strength) - Total(area, 3 - _seat, CombatType.Strength);
            int after = before + revealed.Strength + (_snapshot.FirstPlayerId == _seat ? revealed.FirstStrikeStrength : 0);
            return !(before < 0 && after >= 0 || after > before && _field[area].Any(c =>
                c.ControllerId == 3 - _seat && Character(c) && !HasBattleImmunity(c) && !PreventsDamage(c) &&
                before < RemainingDefense(c) && after >= RemainingDefense(c)));
        }

        private bool MeetsLoyalty(PlayerCardData card, int seat = 0, string excludedAsset = null, PlayerCardData newAsset = null)
        {
            if (card == null) return false;
            if (seat == 0) seat = _seat;
            bool ignorePurple = _cards.Any(c => c.Zone == CardZone.CouncilZone && c.ZoneOwnerId == seat && IsCard(c, "MSWM04"));
            var assets = _cards.Where(c => c.Zone == CardZone.AssetZone && c.ZoneOwnerId == seat && c.Uid != excludedAsset)
                .Select(Template).Where(c => c != null).ToArray();
            return card.ColorLoyaltyRequirements?.All(need => need == null
                       || need.Color == CardColor.Purple && ignorePurple
                       || assets.Count(a => a.Colors.Contains(need.Color)) + (newAsset?.Colors.Contains(need.Color) == true ? 1 : 0) >= need.Amount) != false
                && card.DomainLoyaltyRequirements?.All(need => need == null
                       || assets.Count(a => a.MagicDomains.Contains(need.Domain)) + (newAsset?.MagicDomains.Contains(need.Domain) == true ? 1 : 0) >= need.Amount) != false;
        }

        internal double NightPatrol(string moverUid)
        {
            if (_archetype != "green-black-renown" || LibraryBudget() < 1) return 0;
            return (_snapshot?.AreaCards ?? new()).Where(a => a != null)
                .Select(a => NightPatrolDestination(moverUid, a.Uid)).DefaultIfEmpty(0).Max();
        }

        private int AreaSlot(string uid) =>
            Script.IO.WebSafeText.TryParseInt(_snapshot?.AreaCards?.Find(a => a?.Uid == uid)?.ZoneDetailId, out int slot) ? slot : 0;

        internal double NightPatrolDestination(string moverUid, string area)
        {
            var mover = Find(moverUid);
            if (!SnapshotFilter.IsAreaCovert(mover) || mover.ControllerId != _seat) return 0;
            string origin = mover.ZoneDetailId;
            int from = AreaSlot(origin), to = AreaSlot(area);
            if (from <= 0 || to <= 0 || Math.Abs(from - to) != 1) return 0;
            if (IsCard(mover, "LC002") && IncomingAmbush(area) && !IncomingAmbush(origin) &&
                MeetsLoyalty(Template(mover))) return 88;

            bool claiming = _stack.Any(e => e.WonAreaUid == origin);
            if (!Pending(area, CombatType.Power) || mover.IsTapped || mover.CovertPowerSuppressed) return 0;
            double claim = MovementClaimSwing(mover, area);
            if (!claiming && Pending(origin, CombatType.Power)) return claim >= 25 ? 20 + claim : 0;
            return 37 + (claiming ? 12 : 0) + Math.Max(claim, Landing(area, 0, 0, 1));
        }

        private int Secrecy(int seat)
        {
            var counters = _cards.FirstOrDefault(c => c.Zone == CardZone.CouncilZone && c.ZoneOwnerId == seat)?.Counters;
            return (counters?.GetValueOrDefault(CouncilMarks.Secret) ?? 0)
                - (counters?.GetValueOrDefault(CouncilMarks.Exposed) ?? 0);
        }

        internal bool AlreadySecret => Secrecy(_seat) > 0;

        internal double CarmenTarget(ZoneCardRef target)
        {
            if (target == null || target.ControllerId != 3 - _seat || target.Zone != CardZone.AttachedZone ||
                target.HasGuard || Template(target) is not { } card || card.Cost is < 0 or > 3 ||
                !card.CategoryFlag.HasFlag(CardCategory.Attachment)) return 0;
            return 12 + card.Cost * 4 + (target.AttachedToUid != null ? 5 : 0);
        }

        internal bool PayOptionalPlayCost(string uid, int required)
        {
            // 正面打出、付费现身给出的是含额外费用的整笔报价。免费打出的声明窗金额为 0。
            if (required == 0) return true;
            if (required < 0 || _player == null || _player.AvailableMana < required) return false;
            var source = Find(uid);
            if (IsCard(source, "CQ024"))
                return Secrecy(_seat) <= Secrecy(3 - _seat) && _cards.Any(c => CarmenTarget(c) > 0);
            if (IsCard(source, "BQ029")) return !AlreadySecret && HasBloodSource();
            return true;
        }

        internal double CarmenPlay(int mana, int cost)
        {
            int extra = Secrecy(_seat) > Secrecy(3 - _seat) ? 0 : 3;
            if (cost + extra > mana) return 0;
            var value = _cards.Select(CarmenTarget).DefaultIfEmpty(0).Max();
            return value > 0 ? value - extra * 3 : 0;
        }

        private static bool Vampire(ZoneCardRef c) => Character(c) &&
            (c.ChosenSubCategory == "吸血鬼" || Template(c)?.SubCategories?.Contains("吸血鬼") == true);

        private int EnemyHand => _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == 3 - _seat);

        private int BattleDiscards(string area, string extraHost, string leaving)
        {
            var active = _field[area].Where(c => c.Uid != leaving && Character(c) && c.ControllerId == _seat &&
                !c.IsTapped && (Stat(c, CombatType.Strength) > 0 || c.Uid == extraHost)).ToArray();
            int path = active.Any(Vampire) && _cards.Any(c => c.ControllerId == _seat && !c.IsCovert &&
                c.Zone is CardZone.AreaZone or CardZone.AttachedZone && IsCard(c, "JC034")) ? 1 : 0;
            int attachments = _cards.Count(c => c.ControllerId == _seat && c.Zone == CardZone.AttachedZone &&
                IsCard(c, "BQ039") && active.Any(host => host.Uid == c.AttachedToUid));
            return Math.Min(EnemyHand, path + attachments);
        }

        internal double BloodHost(string uid, string sourceToRemove = null, int bladeGain = 1)
        {
            var target = Find(uid);
            if (target == null || !Vampire(target) || target.ControllerId != _seat) return BotArchetypePolicy.Hold;
            string area = target.ZoneDetailId;
            double score = Math.Max(0, Template(target)?.Cost ?? 0) + target.CurrentPower * 2;
            if (!Pending(area, CombatType.Strength)) return score;
            var source = Find(sourceToRemove);
            int removed = source != null && !source.IsTapped && source.ZoneDetailId == area
                ? Stat(source, CombatType.Strength) : 0;
            int gap = Total(area, _seat, CombatType.Strength) - Total(area, 3 - _seat, CombatType.Strength);
            int projected = gap - removed + (target.IsTapped || target.Uid == sourceToRemove ? 0 : bladeGain);
            int defense = Math.Max(1, target.CurrentDefense - target.Damage);
            if (gap <= -defense && projected > -defense - 1) score += 22;
            if (gap <= 0 && projected > 0) score += 18;
            if (gap > 0 && projected <= 0) score -= 22;
            int before = gap > 0 ? BattleDiscards(area, null, null) : 0;
            int after = projected > 0 ? BattleDiscards(area, bladeGain > 0 ? uid : null, sourceToRemove) : 0;
            return score + (after - before) * 14 + (target.IsTapped || uid == sourceToRemove ? -12 : 10);
        }

        private bool HasBloodSource() => _cards.Any(c => !c.IsHidden &&
            (IsCard(c, "BQ040") || IsCard(c, "XQ014")) &&
            (c.Zone.IsGraveyardLike() && c.ZoneOwnerId == _seat || c.Zone == CardZone.SealedZone &&
                Find(c.SealedByUid) is { Zone: CardZone.CouncilZone } council && council.ZoneOwnerId == _seat));

        internal double BloodAbility(string source, string host, bool search)
        {
            if (search && !_cards.Any(c => c.Zone == CardZone.Deck && c.ZoneOwnerId == _seat)) return BotArchetypePolicy.Hold;
            if (!search && !HasBloodSource())
                return BotArchetypePolicy.Hold;
            double target = BloodHost(host, source);
            return target >= 0 ? (search ? 37 : 35) + target : BotArchetypePolicy.Hold;
        }

        internal double BatDestination(string source, string area) => _field[area]
            .Where(c => c.Uid != source && c.ControllerId == _seat && Vampire(c))
            .Select(c => 20 + BloodHost(c.Uid, bladeGain: 0)).DefaultIfEmpty(0).Max();

        internal double BlueConcealResponse(string sourceUid)
        {
            var source = Find(sourceUid);
            if (source == null || !Character(source) || HasBattleImmunity(source) ||
                !_cards.Any(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && IsCard(c, "BQ040")) ||
                _stack.Any(e => !IsEnemy(e) && e.SourceUid == sourceUid)) return 0;
            bool targeted = PendingLethalTargeting(source);
            if (!targeted && !_stack.Where(entry => IsEnemy(entry) && !ProjectedStack.Skipped.Contains(entry))
                .Select(LowestCostDestructionVictims).Any(victims => victims.Any(card => card.Uid == sourceUid) &&
                    !victims.Any(card => card.Uid != sourceUid && card.ControllerId == _seat &&
                        TraumaBoardValue(card) >= TraumaBoardValue(source) - 3))) return 0;
            double losses = -FollowingAttachments(new[] { sourceUid }).Sum(card => AttachmentDepartureValue(card, throughHost: true));
            losses += 4 + (Pending(source.ZoneDetailId, CombatType.Power) && source.CurrentPower > 1 ? 2 : 0);
            double saved = TraumaBoardValue(source) + 3 - losses + SealReturn(sourceUid);
            return saved > 0 ? 59 + saved : 0;
        }

        private static bool OnlyConceals(StackEntrySnap entry)
        {
            if (CardTemplateLookup.ResolveByUid(entry.SourceTemplateUid) is not PlayerCardData card) return false;
            var effects = card.EffectDataList.Where(e => e != null && (entry.IsCard ? e.Timing == EffectTiming.OnSorceryCast
                : entry.EffectId != null ? e.EffectId == entry.EffectId : e.CardText == entry.EffectCardText))
                .SelectMany(e => e.ActionsFor(entry.SelectedModeIndex ?? -1)).ToArray();
            return effects.Length > 0 && effects.All(a => a?.Verb == ActionVerb.Latent);
        }

        internal bool HoldMeditation(string sourceUid, int mana, Func<string, int?> quote)
        {
            if (_archetype != "white-anglican" || _player == null || DrawBlocked(_seat) ||
                _player.ScoreTotal + 1 >= _player.VictoryThreshold || PendingLethalTargeting(Find(sourceUid)) ||
                _cards.Any(card => card.ControllerId == _seat && ActiveFieldCard(card) && IsCard(card, "JC080"))) return false;
            if (_stack.Any(entry => !IsEnemy(entry) && entry.IsCard && entry.SourceTemplateUid?.StartsWith("JC080_", StringComparison.Ordinal) == true))
                return true;
            if (_phase > (_snapshot.FirstPlayerId == _seat ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond))
                return false;
            return _cards.Any(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == _seat && IsCard(card, "JC080") &&
                Template(card) is { } professor && MeetsLoyalty(professor) &&
                (quote?.Invoke(card.Uid) ?? professor.Cost) is var cost && cost >= 0 && cost <= mana &&
                (_snapshot.AreaCards ?? new()).Any(area => area?.Uid != null &&
                    (!Pending(area.Uid, CombatType.Strength) || Total(area.Uid, 3 - _seat, CombatType.Strength)
                        - Total(area.Uid, _seat, CombatType.Strength) - PrintedStat(professor, CombatType.Strength,
                            _snapshot.FirstPlayerId == _seat) < professor.Defense)));
        }

        internal double BlueAttachment(ZoneCardRef source, string uid)
        {
            if (_archetype != "blue-dragon-feast" || Find(uid) is not { } host ||
                host.ControllerId != _seat || !Character(host)) return 0;
            if (IsCard(source, "BQ040") && Vampire(host)) return BloodHost(uid);
            if (!IsCard(source, "BQ039")) return 0;
            string area = host.ZoneDetailId;
            return !host.IsTapped && Stat(host, CombatType.Strength) > 0 && Pending(area, CombatType.Strength) &&
                Total(area, _seat, CombatType.Strength) > Total(area, 3 - _seat, CombatType.Strength) &&
                EnemyHand > BattleDiscards(area, null, null) ? 30 : -30;
        }

        internal double BestAnglicanMonk() =>
            _cards.Where(card => card.ControllerId == _seat && card.SubCategories?.Contains("僧侣") == true)
                .Select(card => AnglicanMonk(card.Uid)).DefaultIfEmpty(0).Max();

        internal double AnglicanMonk(string uid)
        {
            var monk = Find(uid);
            if (monk == null || monk.ControllerId != _seat || monk.IsCovert || monk.IsHidden ||
                monk.Zone is not (CardZone.AreaZone or CardZone.AttachedZone) ||
                string.IsNullOrEmpty(monk.ZoneDetailId)) return 0;
            string area = monk.ZoneDetailId;
            var (mine, enemy) = Marks(area);
            var (threshold, points) = Prize(area);
            if (mine + enemy != 0 || threshold <= 0) return 0;
            int margin = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            int Lost(CombatType kind) => monk.IsTapped ? 0 : Stat(monk, kind);
            int afterTap = margin - Lost(CombatType.Power);
            int beforeClaim = Math.Max(0, margin);
            int afterClaim = 1 + Math.Max(0, afterTap);
            if (afterClaim < beforeClaim || afterTap < 0 && margin >= 0 ||
                beforeClaim >= threshold && afterClaim >= threshold) return 0;
            int deficit = Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength);
            if (ExpectedBattleLoss(area, deficit + Lost(CombatType.Strength)) > ExpectedBattleLoss(area, deficit)) return 0;
            double investigation = Total(area, _seat, CombatType.Investigation) - Total(area, 3 - _seat, CombatType.Investigation);
            double tapLoss = investigation > 0 && investigation - Lost(CombatType.Investigation) <= 0 ? 12 : 0;
            return 12 + points * 2 + (afterClaim >= threshold ? 24 : 0) - tapLoss;
        }

        internal double PhoenixPayment(ZoneCardRef attachment)
        {
            if (attachment == null) return double.PositiveInfinity;
            var host = Find(attachment.AttachedToUid);
            var template = Template(attachment);
            double cost = Math.Max(0, template?.Cost ?? 0) * 3 + Math.Max(0, attachment.CurrentStrength) +
                Math.Max(0, attachment.CurrentPower) * 2;
            if (IsCard(attachment, "BQ039") && host != null && !host.IsTapped && EnemyHand > 0)
                cost += 16;
            if (IsCard(attachment, "BQ040") && host != null)
            {
                int loss = BattleLoss(host);
                if (loss > 0 && loss == RemainingDefense(host) - 1 && !PreventsDamage(host)) return cost + 24;
                cost -= 5;
            }
            return cost;
        }

        private bool CanFundAttachmentProtection(ZoneCardRef host)
        {
            var stack = _snapshot.Stack;
            for (int i = (stack?.Count ?? 0) - 1; i >= 0; i--)
            {
                var trigger = stack[i];
                if (trigger == null || trigger.Resolving || trigger.ControllerId != _seat || trigger.FaceDown ||
                    trigger.BoardChange is not { Verb: ActionVerb.SacrificeTargetHostAttachmentToTerminate,
                        AlreadyInvalid: false, CounterIndex: int index } protection ||
                    protection.CardUid != host.Uid || index < 0 || index >= i) continue;
                var cause = stack[index];
                if (cause is not { IsCard: true, FaceDown: false, PlayFaceDown: false, Resolving: false } ||
                    !IsEnemy(cause) || cause.IntrinsicTerminationProtection || cause.TerminationProtectors?.Count > 0 ||
                    cause.BoardArrival?.AlreadyInvalid == true) continue;
                return !_cards.Any(c => c.ControllerId == _seat && c.Zone == CardZone.AttachedZone &&
                    c.AttachedToUid == host.Uid && !c.IsPlanFaceDown && !c.IsHidden && !HasBattleImmunity(c));
            }
            return false;
        }

        internal double BloodServantReturn(string uid, string targetUid, bool ownOpenAction)
        {
            var source = Find(uid);
            var host = Find(targetUid);
            if (source == null || host == null || host.Uid == uid || host.ControllerId != _seat ||
                HasBattleImmunity(source) || host.IsHidden || host.IsCovert) return 0;
            int income = DrawBlocked(_seat) ? 0 : _cards.Count(card => card.ControllerId == _seat &&
                card.Uid != uid && ActiveFieldCard(card) && IsCard(card, "BQ030"));
            // 候选已由快速行动的目标报价限定为吸血鬼，保护只补给触发时锁定的那一个。
            if (CanFundAttachmentProtection(host)) return 110 + TraumaBoardValue(host) + income * 5;
            if (!Character(host) || !ActiveFieldCard(host)) return 0;
            string area = source.ZoneDetailId;
            bool emergency = PendingLethalTargeting(source) || CanEscapeLowestCostDestruction(source) ||
                Pending(area, CombatType.Strength) && BattleLoss(source) >= RemainingDefense(source);
            int discarders = _cards.Count(card => card.ControllerId == _seat && ActiveFieldCard(card) &&
                IsCard(card, "BQ039") && Find(card.AttachedToUid) is { IsTapped: false } bearer &&
                Pending(bearer.ZoneDetailId, CombatType.Strength));
            bool deny = discarders > 0 && EnemyHand > 0 && _stack.Length == 0 &&
                (_phase == TurnManager.TurnPhase.StartDraw || ownOpenAction);
            bool refill = income > 0 && LibraryBudget() >= income && discarders == 0 &&
                (ownOpenAction || _phase >= TurnManager.TurnPhase.EndRecover) &&
                _cards.Count(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == _seat) < (_player?.HandLimit ?? 7);
            if (!emergency && !deny && !refill) return 0;
            if (!emergency && !source.IsTapped &&
                (Pending(area, CombatType.Power) && source.CurrentPower > 0 ||
                 Pending(area, CombatType.Strength) && Total(area, _seat, CombatType.Strength) -
                     Total(area, 3 - _seat, CombatType.Strength) is var lead && lead > 0 &&
                     lead <= source.CurrentStrength - (host.ZoneDetailId == area && !host.IsTapped ? 1 : 0))) return 0;
            return (emergency || deny ? 65 : 36) + Math.Min(15, TraumaBoardValue(host)) + income * 4;
        }

        internal double PhoenixDuel()
        {
            int strength = OwnDuelForecast(bonus: _ => 2);
            if (strength < Math.Max(6, EnemyDuelForecast()) || LibraryBudget() == 0) return 0;
            double payment = _cards.Where(c => c.Zone == CardZone.AttachedZone && c.ControllerId == _seat &&
                    Find(c.AttachedToUid) is { } host && host.ControllerId == _seat && Character(host) &&
                    Template(c)?.CategoryFlag.HasFlag(CardCategory.Attachment) == true)
                .Select(PhoenixPayment).DefaultIfEmpty(double.PositiveInfinity).Min();
            bool discard = EnemyHand > 0 && _field.Any(a =>
                Pending(a.Key, CombatType.Strength) && BattleDiscards(a.Key, null, null) > 0);
            bool attachmentEngine = _cards.Any(c => c.ControllerId == _seat && IsCard(c, "BQ030") &&
                Character(c) && !c.PrintedEffectsSuppressed);
            if (AlreadySecret && (!discard && !attachmentEngine || payment > 8) || payment > 18) return 0;
            return Math.Max(35, 43 + (discard ? 10 : 0) + (attachmentEngine ? 7 : 0) - payment);
        }

        internal bool ClearExposure()
        {
            int ours = Math.Max(0, -Secrecy(_seat)), theirs = Math.Max(0, -Secrecy(3 - _seat));
            int curb = ours + theirs;
            if (curb == 0 || _snapshot?.AreaCards == null) return false;
            var regions = _snapshot.AreaCards.Where(area => area?.Uid != null).Select(area =>
            {
                var (_, enemy) = Marks(area.Uid);
                var (claimMine, claimEnemy) = ClaimMarks(area.Uid);
                var (threshold, _) = Prize(area.Uid);
                int margin = Total(area.Uid, 3 - _seat, CombatType.Power) - Total(area.Uid, _seat, CombatType.Power);
                bool pending = Pending(area.Uid, CombatType.Power);
                return (Uid: area.Uid, Enemy: enemy, Threshold: threshold,
                    Projected: claimEnemy + (pending ? Math.Max(0, margin) : 0),
                    ProjectedOwn: claimMine + (pending ? Math.Max(0, -margin) : 0));
            }).ToArray();
            // The opposing player chooses where to lose markers. Count what they can move out of each threatened region.
            int enemyMarks = regions.Sum(a => a.Enemy);
            bool preventsClaim = regions.Any(a => Claimable(a.Uid, a.Projected, a.ProjectedOwn) &&
                !Claimable(a.Uid, a.Projected - Math.Min(a.Enemy, Math.Max(0, curb - (enemyMarks - a.Enemy))), a.ProjectedOwn));
            if (preventsClaim) return true;
            bool exposureEngine = _cards.Any(c => c.ControllerId == _seat && Character(c) && !c.PrintedEffectsSuppressed &&
                (IsCard(c, "WM050") || IsCard(c, "WM041")));
            return enemyMarks > 0 && ours == 0 && theirs > 0 ||
                !exposureEngine && ours >= 2 && regions.Any(a =>
                    a.Threshold > 0 && a.Enemy > 0 && a.Projected >= a.Threshold - 1);
        }
    }
}
