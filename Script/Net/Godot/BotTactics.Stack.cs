using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private sealed record StackCard(ZoneCardRef Card, int Health, bool Tapped, bool Shielded, int ShieldMarkers,
            ActionVerb? Departure = null, bool Entered = false, bool TextSuppressed = false,
            bool? Guard = null, bool? Spirit = null, bool? Eternal = null, int StrengthDelta = 0);

        private sealed class StackBoard
        {
            internal readonly Dictionary<string, StackCard> Cards = new(StringComparer.Ordinal);
            internal readonly HashSet<StackEntrySnap> Skipped = new();
            internal readonly HashSet<string> ChangedTargets = new(StringComparer.Ordinal);
            internal readonly HashSet<string> AllocatedAssets = new(StringComparer.Ordinal);
            internal readonly HashSet<string> ThreatenedAssets = new(StringComparer.Ordinal);
        }

        private StackBoard _projectedStack;
        private StackBoard ProjectedStack => _projectedStack ??= ProjectStack();
        private StackBoard _currentResponseBoard;

        // 独立御守具有附属目标资格。只读正面公开模板，暗藏者不按原身份参与预测。
        internal static bool MatchesStackAttachment(ZoneCardRef card)
            => card != null && !card.IsCovert && (card.Zone == CardZone.AttachedZone
                || card.Zone == CardZone.AreaZone && !card.IsHidden
                    && Template(card) is { CharacterWhileAttached: true } template
                    && template.CategoryFlag.HasFlag(CardCategory.Attachment));

        private int ProjectedBattleLoss(ZoneCardRef target, StackBoard board)
        {
            if (!Pending(target.ZoneDetailId, CombatType.Strength)) return 0;
            return Math.Max(0, board.Cards.Values.Where(state => state.Departure == null && !state.Tapped &&
                    !state.TextSuppressed && state.Card.ZoneDetailId == target.ZoneDetailId &&
                    state.Card.Zone is CardZone.AreaZone or CardZone.AttachedZone &&
                    (state.Card.IsCovert || state.Card.CurrentDefense >= 0))
                .Sum(state => (state.Card.ControllerId == _seat ? -1 : 1) *
                    Math.Max(0, Stat(state.Card, CombatType.Strength) + state.StrengthDelta +
                        ConditionalStackDelta(state, board, "战斗"))));
        }

        private bool ProjectedDamageProtection(StackCard subject, StackBoard board)
        {
            var card = subject.Card;
            return subject.Shielded || ProjectedKeyword(subject, board, "灵体") && card.ZoneDetailId != null &&
                board.Cards.Values.Where(other => other.Departure == null && other.Card.ZoneDetailId == card.ZoneDetailId &&
                    other.Card.Zone is CardZone.AreaZone or CardZone.AttachedZone)
                .Sum(other => (other.Card.ControllerId == card.ControllerId ? 1 : -1) * SpiritDomains(other.Card)) > 0;
        }

        private StackBoard ReadStackBoard(string shieldTarget = null)
        {
            var board = new StackBoard();
            foreach (var card in _cards)
            {
                if (string.IsNullOrEmpty(card.Uid) || card.Zone is not (CardZone.AreaZone or CardZone.AttachedZone or CardZone.AssetZone or CardZone.CouncilZone))
                    continue;
                board.Cards[card.Uid] = new StackCard(card, RemainingDefense(card), card.IsTapped,
                    card.HasDamageShield || card.Uid == shieldTarget, card.Counters?.GetValueOrDefault(GameMarkers.Shield) ?? 0);
            }
            return board;
        }

        private StackBoard ProjectStack(StackEntrySnap ignored = null, string shieldTarget = null,
            (string Uid, ActionVerb Verb)? first = null, Action<StackBoard> afterResolution = null,
            Action<StackBoard> beforeResolution = null)
        {
            var board = ReadStackBoard(shieldTarget);
            if (first is { } opener && board.Cards.TryGetValue(opener.Uid, out var initial))
            {
                ApplyStackStep(board, initial, opener.Verb);
                RecheckProjectedDeaths(board);
            }
            if (ignored != null) board.Skipped.Add(ignored);
            beforeResolution?.Invoke(board);
            for (int i = _stack.Length - 1; i >= 0; i--)
            {
                var entry = _stack[i];
                if (entry.FaceDown || board.Skipped.Contains(entry)) continue;
                if (entry.BoardArrival != null)
                {
                    if (!ApplyStackArrival(board, entry))
                    {
                        board.Skipped.Add(entry);
                        continue;
                    }
                    RecheckProjectedDeaths(board);
                }
                if (entry.BoardSteps is { Count: > 0 } steps)
                {
                    int group = -1;
                    bool failed = false;
                    foreach (var step in steps)
                    {
                        if (step.Group != group) { group = step.Group; failed = false; }
                        if (failed && step.DependsOnPrior) continue;
                        failed |= !ApplyProjectedChange(board, entry, i, step.Change,
                            step.Damage, step.Trauma, step.Unpreventable, step.RequiresFacingChange);
                    }
                    afterResolution?.Invoke(board);
                    continue;
                }
                var change = entry.BoardChange;
                if (change != null && IsInvalid(board, entry, change))
                {
                    board.Skipped.Add(entry);
                    continue;
                }
                if (change == null && !entry.BoardForecastOpaque && entry.Targets is [ { CardUid: not null } target ])
                {
                    ActionVerb? verb = entry.FixedTargetDamage.HasValue ? ActionVerb.DealDamage :
                        entry.Impact.HasFlag(StackImpact.Shield) ? ActionVerb.PreventDamage : null;
                    if (verb.HasValue) change = new StackBoardChangeSnap(verb.Value, target.CardUid, null, false, false);
                }
                ApplyProjectedChange(board, entry, i, change, entry.FixedTargetDamage ?? 0,
                    entry.FixedTargetTrauma, entry.FixedTargetUnpreventableDamage);
                afterResolution?.Invoke(board);
            }
            return board;
        }

        private static bool IsInvalid(StackBoard board, StackEntrySnap entry, StackBoardChangeSnap change) =>
            change.AlreadyInvalid || change.RequiresSource && entry.SourceUid != null &&
            board.Cards.GetValueOrDefault(entry.SourceUid)?.Departure != null;

        private bool ApplyProjectedChange(StackBoard board, StackEntrySnap entry, int position, StackBoardChangeSnap change,
            int normal, int trauma, int unstoppable, bool requiresFacingChange = false)
        {
            if (change == null || IsInvalid(board, entry, change)) return false;
            string uid = change.CardUid;
            int actor = entry.ControllerId > 0 ? entry.ControllerId : entry.OwnerId;
            if (change.Sweep is { } sweep)
            {
                bool MatchesKind(StackCard row, TargetKind kind) => kind switch
                {
                    TargetKind.Character => row.Card.IsCovert ? sweep.IncludeCovert && SnapshotFilter.IsAreaCovert(row.Card) :
                        Character(row.Card) && (row.Card.Zone == CardZone.AreaZone ||
                            Template(row.Card)?.CategoryFlag.HasFlag(CardCategory.Character) == true),
                    TargetKind.Attachment => MatchesStackAttachment(row.Card),
                    TargetKind.Covert => SnapshotFilter.IsAreaCovert(row.Card),
                    _ => false,
                };
                var affected = board.Cards.Values.Where(row => row.Departure == null &&
                    (!row.Card.IsHidden || SnapshotFilter.IsAreaCovert(row.Card)) &&
                    row.Card.Zone is CardZone.AreaZone or CardZone.AttachedZone &&
                    (sweep.AreaUid == null || row.Card.ZoneDetailId == sweep.AreaUid) &&
                    (sweep.IncludeSource || row.Card.Uid != entry.SourceUid) &&
                    (sweep.Side == 0 || (row.Card.ControllerId == actor ? 1 : -1) == sweep.Side) &&
                    (sweep.MinimumMarker == null || row.Card.Counters?.GetValueOrDefault(sweep.MinimumMarker) >= sweep.MinimumCount) &&
                    (sweep.Kind == TargetKind.None || MatchesKind(row, sweep.Kind) || MatchesKind(row, sweep.KindAlt)) &&
                    MatchesPublicFilter(sweep.Filter, row) &&
                    (sweep.Restrictions?.All(restriction => MatchesPublicRestriction(row, restriction, sweep.Parameter, false, actor)) ?? true)).ToArray();
                bool appliedSweep = false;
                var actions = sweep.Actions ?? new() { new(change.Verb, normal, trauma, unstoppable, false) };
                foreach (var candidate in affected)
                {
                    bool failed = false;
                    string target = candidate.Card.Uid;
                    foreach (var action in actions)
                    {
                        var current = board.Cards[target];
                        if (current.Departure != null) break;
                        if (failed && action.DependsOnPrior) continue;
                        bool appliedStep = ApplyStackStep(board, current, action.Verb, action.Damage, action.Trauma,
                            action.Unpreventable, deferDeath: true);
                        failed |= !appliedStep;
                        appliedSweep |= appliedStep;
                        if (appliedStep) board.ChangedTargets.Add(target);
                    }
                }
                RecheckProjectedDeaths(board);
                return appliedSweep;
            }
            if (change.AssetSacrificeSeats != 0)
            {
                if (change.Attribute == "末日钟" && !HasDoomCouncil(actor)) return false;
                var assets = board.Cards.Values.Where(card => card.Departure == null && !card.Card.IsHidden &&
                    card.Card.Zone == CardZone.AssetZone && card.Card.ControllerId is 1 or 2 &&
                    (change.AssetSacrificeSeats & (1 << (card.Card.ControllerId - 1))) != 0).ToArray();
                // Reserve the loss only once per asset across pending sacrifices. On the
                // next snapshot the newly tapped card already covers one payment.
                bool appliedLoss = false;
                foreach (var side in assets.GroupBy(asset => asset.Card.ControllerId))
                    foreach (var asset in side.Where(a => !board.AllocatedAssets.Contains(a.Card.Uid))
                        .OrderByDescending(a => a.Tapped).ThenBy(a => a.Card.Uid, StringComparer.Ordinal)
                        .Take(Math.Max(1, change.Amount)))
                    {
                        board.AllocatedAssets.Add(asset.Card.Uid);
                        if (!asset.Tapped) board.ThreatenedAssets.Add(asset.Card.Uid);
                        appliedLoss = true;
                    }
                return appliedLoss;
            }
            // 弥生还要在结算时选中并实际牺牲附属，不能把原卡当作必定被终止。
            if (change.Verb == ActionVerb.SacrificeTargetHostAttachmentToTerminate) return false;
            if (change.Verb == ActionVerb.SpendShieldToTerminateCause)
            {
                if (uid == null || !board.Cards.TryGetValue(uid, out var payer) ||
                    payer.Departure != null || payer.Card.IsHidden || payer.ShieldMarkers <= 0) return false;
                board.Cards[uid] = payer with { ShieldMarkers = payer.ShieldMarkers - 1 };
                if (change.CounterIndex == null) return true;
            }
            if (change.CounterIndex is int index)
            {
                if (index < 0 || index >= (_snapshot.Stack?.Count ?? 0) ||
                    _snapshot.Stack[index] is not { FaceDown: false, Resolving: false } victim) return false;
                int victimIndex = Array.IndexOf(_stack, victim);
                return victimIndex >= 0 && victimIndex < position && !ProjectedTerminationProtection(victim, board) &&
                    board.Skipped.Add(victim);
            }
            if (uid == null || !board.Cards.TryGetValue(uid, out var state) || state.Departure != null ||
                state.Card.IsHidden && !SnapshotFilter.IsAreaCovert(state.Card) ||
                requiresFacingChange && state.Tapped) return false;
            if (actor > 0 && actor != state.Card.ControllerId && AimsAt(entry, uid) &&
                ProjectedKeyword(state, board, "屏障")) return false;
            if (change.Verb == ActionVerb.GainControl && actor == state.Card.ControllerId) return false;
            if (change.Verb == ActionVerb.Seal)
            {
                if (change.HostUid == null || change.HostUid == uid || !board.Cards.TryGetValue(change.HostUid, out var host) ||
                    host.Departure != null || host.Card.IsHidden || actor > 0 && actor != host.Card.ControllerId &&
                    AimsAt(entry, host.Card.Uid) && ProjectedKeyword(host, board, "屏障")) return false;
            }
            bool applied = ApplyStackStep(board, state, change.Verb, normal, trauma, unstoppable, change.Attribute, change.Amount);
            var after = board.Cards[uid];
            if (after != state) board.ChangedTargets.Add(uid);
            if (applied && !state.Tapped && state.Card.Zone == CardZone.AssetZone && (after.Departure != null || after.Tapped))
                board.ThreatenedAssets.Add(uid);
            if (applied && change.Verb is ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.DealDamage or
                ActionVerb.Seal or ActionVerb.Gain or ActionVerb.Lose or ActionVerb.SuppressPrintedTextAndIcons) RecheckProjectedDeaths(board);
            return applied;
        }

        private bool ApplyStackStep(StackBoard board, StackCard subject, ActionVerb verb,
            int normal = 0, int trauma = 0, int unstoppable = 0, string attribute = null, int amount = 0, bool deferDeath = false)
        {
            string uid = subject.Card.Uid;
            switch (verb)
            {
                case ActionVerb.Tap:
                    board.Cards[uid] = subject with { Tapped = true };
                    break;
                case ActionVerb.Untap:
                    // A reset tax opens a new choice window.
                    if (subject.Tapped && board.Cards.Values.Any(other => other.Departure == null && ActiveFieldCard(other.Card) &&
                        other.Card.ControllerId != subject.Card.ControllerId && Template(other.Card)?.EffectDataList
                            ?.Any(effect => effect?.EnemyCharacterResetTax > 0) == true)) return false;
                    board.Cards[uid] = subject with { Tapped = false };
                    break;
                case ActionVerb.PreventDamage:
                    board.Cards[uid] = subject with { Shielded = true };
                    break;
                case ActionVerb.DealDamage when subject.Card.IsCovert:
                    return false;
                case ActionVerb.DealDamage:
                    bool traumaProtected = trauma > 0 && board.Cards.Values.Any(other =>
                        other.Departure == null && other.Card.AttachedToUid == uid && ActiveFieldCard(other.Card) &&
                        Template(other.Card)?.EffectDataList?.Any(e => e?.PreventsAttachedCharacterTrauma == true) == true);
                    int damage = (ProjectedDamageProtection(subject, board) ? 0 : normal) + unstoppable +
                        (traumaProtected ? 0 : trauma);
                    if (damage <= 0) return false;
                    board.Cards[uid] = subject with { Health = subject.Health - damage };
                    if (!deferDeath && damage >= ProjectedHealth(subject, board) && !ProjectedKeyword(subject, board, "永恒"))
                        DepartStackCard(board, uid, ActionVerb.Destroy);
                    break;
                case ActionVerb.Destroy when !ProjectedKeyword(subject, board, "永恒"):
                case ActionVerb.Bounce:
                case ActionVerb.Seal:
                    DepartStackCard(board, uid, verb);
                    break;
                case ActionVerb.PutCardOnDeckTop or ActionVerb.ShuffleIntoDeck or ActionVerb.MoveToZone or ActionVerb.GainControl
                    when subject.Card.Zone == CardZone.AssetZone:
                    DepartStackCard(board, uid, verb);
                    break;
                case ActionVerb.Gain:
                case ActionVerb.Lose:
                    board.Cards[uid] = attribute switch
                    {
                        "防御" or "防御图标" => subject with { Health = subject.Health + amount },
                        "战力" or "战力图标" => subject with { StrengthDelta = subject.StrengthDelta + amount },
                        "屏障" => subject with { Guard = amount > 0 },
                        "灵体" => subject with { Spirit = amount > 0 },
                        "永恒" => subject with { Eternal = amount > 0 },
                        _ => subject,
                    };
                    break;
                case ActionVerb.SuppressPrintedTextAndIcons when Character(subject.Card):
                    board.Cards[uid] = subject with { TextSuppressed = true };
                    break;
                default:
                    return false;
            }
            return true;
        }

        private static void DepartStackCard(StackBoard board, string uid, ActionVerb verb)
        {
            board.Cards[uid] = board.Cards[uid] with { Departure = verb };
            foreach (string child in board.Cards.Values.Where(card => card.Departure == null &&
                         card.Card.AttachedToUid == uid).Select(card => card.Card.Uid).ToArray())
                DepartStackCard(board, child, verb);
        }

        private bool HasUnprojectedThreat(string uid, StackBoard board, StackImpact impacts) =>
            _stack.Any(entry => !entry.FaceDown && !board.Skipped.Contains(entry) && IsEnemy(entry) &&
                entry.BoardChange == null && (entry.BoardForecastOpaque || entry.BoardSteps == null && !entry.FixedTargetDamage.HasValue) &&
                (entry.Impact & impacts) != 0 && AimsAt(entry, uid) && !OnlyConceals(entry));

        internal bool HasPendingEnemyTarget(string uid) => _stack.Any(entry => IsEnemy(entry) &&
            AimsAt(entry, uid) && !ProjectedStack.Skipped.Contains(entry));

        internal bool ShouldSaveAssetMana(string uid) => ProjectedStack.ThreatenedAssets.Contains(uid);

        internal double TargetTriggerCost(string targetUid, string sourceUid, bool play, int price)
        {
            if (targetUid == null || Find(targetUid) is not { } target || !Character(target) || target.IsCovert)
                return 0;
            var board = _currentResponseBoard ??= ReadStackBoard();
            if (!board.Cards.TryGetValue(targetUid, out var state)) return 0;
            return TargetTriggerCost(state, board, sourceUid, play, price);
        }

        private double TargetTriggerCost(StackCard target, StackBoard board, string sourceUid, bool play, int price)
        {
            var card = target.Card;
            var template = Template(card);
            var source = Find(sourceUid);
            bool transaction = play && Template(source)?.CategoryFlag.HasFlag(CardCategory.Sorcery) == true;
            bool enemy = card.ControllerId != _seat;
            bool vampire = template?.SubCategories.Contains("吸血鬼") == true;
            bool criminal = template?.SubCategories.Contains("罪犯") == true;
            bool mage = template?.SubCategories.Contains("法师") == true;
            double penalty = 0;
            var attachments = board.Cards.Values.Where(row => GrantSourceActive(row) &&
                row.Card.AttachedToUid == card.Uid).ToArray();
            foreach (var attachment in attachments)
            {
                if (enemy && IsCard(attachment.Card, "BH054")) penalty += 75;
                if (transaction && IsCard(attachment.Card, "CQ022") && !DrawBlocked(attachment.Card.ControllerId))
                    penalty += attachment.Card.ControllerId == _seat ? -9 : 9;
            }
            if (!enemy) return penalty;
            bool canTerminate = play && Template(source)?.EffectDataList?.Any(e => e?.PreventStackTermination == true) != true &&
                !board.Cards.Values.Any(row => GrantSourceActive(row) && row.Card.ControllerId == _seat &&
                    Template(row.Card)?.EffectDataList?.Any(e => UnconditionalStackDeclaration(e) &&
                        e.PreventFriendlyStackTermination) == true);
            var field = board.Cards.Values.Where(row => GrantSourceActive(row) && row.Card.Zone == CardZone.AreaZone &&
                row.Card.ControllerId == card.ControllerId);
            foreach (var watcher in field)
            {
                if (vampire && canTerminate && IsCard(watcher.Card, "BQ034") &&
                    attachments.Any(row => row.Card.ControllerId == card.ControllerId && !ProjectedKeyword(row, board, "永恒")))
                    penalty += 42;
                if (criminal && canTerminate && IsCard(watcher.Card, "WM058"))
                    penalty += (_player?.AvailableMana ?? 0) > price ? 12 : 65;
                if ((vampire || mage) && transaction && IsCard(watcher.Card, "CQ007") && !DrawBlocked(card.ControllerId))
                    penalty += 9;
            }
            return penalty;
        }

        private double VisibleResponseTiming(ZoneCardRef target, EffectData effect, string sourceUid, IReadOnlyList<string> alternatives)
        {
            var action = effect.Actions[0];
            if (_stack.Length == 0 || !ProjectedStack.Cards.TryGetValue(target.Uid, out var after)) return 0;
            if (!target.HasGuard && after.Departure == null && ProjectedKeyword(after, ProjectedStack, "屏障"))
                return 22;
            if (action.Verb is ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.Tap &&
                (after.Departure != null || action.Verb == ActionVerb.Tap && ProjectedStack.ChangedTargets.Contains(target.Uid)))
            {
                var actingNow = ProjectStack(first: (target.Uid, action.Verb));
                if (ProjectedStack.Cards.Count == actingNow.Cards.Count &&
                    ProjectedStack.Cards.All(pair => actingNow.Cards.TryGetValue(pair.Key, out var alternate) &&
                        SameStackOutcome(pair.Value, alternate)) &&
                    ProjectedStack.Skipped.SetEquals(actingNow.Skipped)) return -85;
                if (ProjectedStack.Cards.Values.Any(card => card.Card.ControllerId == _seat && card.Departure != null &&
                    actingNow.Cards.TryGetValue(card.Card.Uid, out var alternate) && alternate.Departure == null)) return 25;
            }
            double boundary = IntermediateResponseTiming(target, effect, sourceUid, alternatives);
            if (boundary != 0) return boundary;
            if (after.Departure is { } departure)
            {
                if (action.Verb == ActionVerb.DealDamage && departure == ActionVerb.Destroy) return -65;
                return 0;
            }
            if (action.Verb != ActionVerb.DealDamage || !OrdinaryDamage(action)) return 0;
            bool protectedNow = PreventsDamage(target);
            bool protectedAfter = ProjectedDamageProtection(after, ProjectedStack);
            if (protectedNow == protectedAfter) return 0;
            return protectedAfter ? 22 : -50;
        }

        private double IntermediateResponseTiming(ZoneCardRef target, EffectData effect, string source,
            IReadOnlyList<string> legalTargets)
        {
            var action = effect.Actions[0];
            if (_stack.Length == 0 || action.Verb is not (ActionVerb.Destroy or ActionVerb.Bounce or ActionVerb.Tap or ActionVerb.DealDamage))
                return 0;
            bool damage = action.Verb == ActionVerb.DealDamage;
            if (damage && !OrdinaryDamage(action)) return 0;
            int amount = damage && Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out int parsed) ? parsed : 0;
            double Value(StackCard state, StackBoard board)
            {
                if (state == null || state.Departure != null || state.Card.IsHidden || state.Card.IsCovert ||
                    state.Card.ControllerId != 3 - _seat || ProjectedKeyword(state, board, "屏障")) return 0;
                if (action.Verb == ActionVerb.Tap && state.Tapped || damage && ProjectedDamageProtection(state, board)) return 0;
                if (action.Verb == ActionVerb.Destroy && ProjectedKeyword(state, board, "永恒")) return 0;
                var playerCard = Find(source);
                int price = Template(playerCard)?.Cost ?? 0;
                double value = Math.Max(0, TraumaBoardValue(state.Card) + Math.Max(0, state.StrengthDelta + ConditionalStackDelta(state, board, "战斗")) -
                    TargetTriggerCost(state, board, source, effect.Timing == EffectTiming.OnSorceryCast, price) * 0.5);
                return damage && (amount < ProjectedHealth(state, board) || ProjectedKeyword(state, board, "永恒"))
                    ? Math.Min(value * 0.4, amount * 2) : value;
            }

            var choices = (legalTargets ?? Array.Empty<string>()).Where(uid => uid != null && uid != target.Uid).ToHashSet();
            double Best(StackBoard board, double same, bool future) => Math.Max(same, board.Cards.Values
                .Where(state => choices.Contains(state.Card.Uid) || future && state.Card.Uid != target.Uid &&
                    (state.Entered || state.Card.HasGuard || ProjectedStackGuardChanged(state, board)) &&
                    CanForecastTarget(effect.Target, state, board, source))
                .Select(state => Value(state, board)).DefaultIfEmpty(0).Max());
            double immediate = 0, bestNow = 0, betterLater = 0;
            bool first = true;
            bool losesValue = false;
            ProjectStack(afterResolution: board =>
            {
                if (source != null && board.Cards.GetValueOrDefault(source)?.Departure != null) return;
                double same = Value(board.Cards.GetValueOrDefault(target.Uid), board);
                if (first && immediate >= 7 && same <= 0) losesValue = true;
                first = false;
                betterLater = Math.Max(betterLater, Best(board, same, true));
            }, beforeResolution: board =>
            {
                immediate = Value(board.Cards.GetValueOrDefault(target.Uid), board);
                bestNow = Best(board, immediate, false);
            });
            if (losesValue && immediate >= bestNow) return 18;
            return betterLater > bestNow + Math.Max(4, bestNow * 0.35) ? -32 : 0;
        }

        private bool ProjectedStackGuardChanged(StackCard state, StackBoard board) =>
            !ProjectedKeyword(state, board, "屏障") && ActiveSnapshotGrants(state, "屏障").Any();

        private bool CanForecastTarget(TargetSpec rule, StackCard state, StackBoard board, string source)
        {
            if (rule == null || !rule.NeedsSelection) return false;
            return MatchesForecastTarget(rule, state, board, source) ||
                rule.SpecAlt != null && MatchesForecastTarget(rule.SpecAlt, state, board, source);
        }

        private bool MatchesForecastTarget(TargetSpec rule, StackCard state, StackBoard board, string source)
        {
            var card = state.Card;
            var origin = source == null ? null : board.Cards.GetValueOrDefault(source)?.Card;
            string area = card.ZoneDetailId;
            if (!rule.CanTargetSelf && card.Uid == source || rule.ExcludeAttachHost && origin?.AttachedToUid == card.Uid ||
                rule.AreaMustBeDestroyed && (area == null || DestructionMarks(area) == 0)) return false;
            if (rule.AdjacentToSourceArea)
            {
                int from = AreaSlot(origin?.ZoneDetailId), to = AreaSlot(area);
                if (from <= 0 || to <= 0 || Math.Abs(to - from) != 1) return false;
            }
            bool KindMatches(TargetKind kind) => kind switch
            {
                TargetKind.Character => Character(card) && card.Zone == CardZone.AreaZone,
                TargetKind.Attachment => MatchesStackAttachment(card),
                TargetKind.Asset => card.Zone == CardZone.AssetZone,
                _ => false,
            };
            if (!KindMatches(rule.Kind) && !KindMatches(rule.KindAlt)) return false;
            bool Local() => area != null && area == origin?.ZoneDetailId;
            if (rule.IsLocalZone && !Local()) return false;
            if (!string.IsNullOrEmpty(rule.MinCounters) &&
                (rule.MinCounters.Split(':', 2) is not [var marker, var amount] ||
                 !Script.IO.WebSafeText.TryParseInt(amount, out int minimum) ||
                 (card.Counters?.GetValueOrDefault(marker) ?? 0) < minimum)) return false;
            return (!rule.StructuredFilter || MatchesPublicFilter(rule.Filter, state)) &&
                rule.Restrictions.All(condition => MatchesPublicRestriction(state, condition, rule.Param, Local(), _seat));
        }

        private static bool MatchesPublicFilter(string filter, StackCard state)
        {
            if (string.IsNullOrEmpty(filter)) return true;
            var card = state.Card;
            if (card.IsCovert) return false;
            var template = Template(card);
            if (template == null) return false;
            var candidate = new Script.Game.Entities.CardInstance(template, card.Uid)
            {
                CurrentZone = card.Zone, ZoneDetailId = card.ZoneDetailId, OwnerId = card.OwnerId, ControllerId = card.ControllerId,
                IsTapped = state.Tapped,
            };
            candidate.CurrentSubCategories.UnionWith(card.SubCategories ?? new());
            candidate.CurrentSubCategories.ExceptWith(card.RemovedSubCategories ?? new());
            return Script.Manager.DeckSearchFilter.Matches(filter, candidate);
        }

        private static bool MatchesPublicRestriction(StackCard state, TargetRestriction rule, string parameter, bool local, int actor)
        {
            var card = state.Card;
            var template = card.IsCovert ? null : Template(card);
            return rule switch
            {
                TargetRestriction.None => true,
                TargetRestriction.Enemy => card.ControllerId != actor,
                TargetRestriction.Friendly => card.ControllerId == actor,
                TargetRestriction.LocalZone => local,
                TargetRestriction.Tapped => state.Tapped,
                TargetRestriction.HasMagicDomainIcon => !card.IsCovert && card.MagicDomains?.Count > 0,
                TargetRestriction.StaticSubCategory => template?.SubCategories.Contains(parameter) == true,
                TargetRestriction.CurrentSubCategory => !card.IsCovert && card.RemovedSubCategories?.Contains(parameter) != true &&
                    (card.SubCategories?.Contains(parameter) == true || template?.SubCategories.Contains(parameter) == true),
                TargetRestriction.CostAtLeast => Script.IO.WebSafeText.TryParseInt(parameter, out int minCost) && template?.Cost >= minCost,
                TargetRestriction.CostAtMost => Script.IO.WebSafeText.TryParseInt(parameter, out int maxCost) && template?.Cost <= maxCost,
                _ => false,
            };
        }

        private static bool SameStackOutcome(StackCard one, StackCard other) =>
            one.Departure != null ? one.Departure == other.Departure : one == other;
    }
}
