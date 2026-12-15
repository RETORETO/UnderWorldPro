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
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private static bool NativeGraveDuelWin(EffectData effect) =>
            effect?.Scope == ZoneScope.Graveyard && effect.Timing == EffectTiming.OnSecretDuelWon &&
            effect.Condition?.Predicate == "WinnerIsSelf";

        // 墓地胜出收益既可直接进场，也可回手。只有后者还要预算再次打出的费用。
        internal static bool HasGraveDuelPayoff(PlayerCardData template) =>
            template?.EffectDataList?.Any(NativeGraveDuelWin) == true;

        private static bool ReturnsToHandOnGraveDuelWin(PlayerCardData template) =>
            template?.EffectDataList?.Any(e => NativeGraveDuelWin(e) &&
                e.Actions?.Any(action => action?.Verb == ActionVerb.MoveToZone && action.Args?.FirstOrDefault() == "自身" &&
                    action.Args.ElementAtOrDefault(1) == "手牌") == true) == true;

        internal double AssetCommitmentPenalty(ZoneCardRef source, int mana, Func<string, int?> price)
        {
            var asset = Template(source);
            if (source.PrintedEffectsSuppressed || !HasGraveDuelPayoff(asset)) return 0;
            double loyalty = 0;
            bool unlock = false;
            foreach (var held in _cards.Where(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == _seat &&
                card.Uid != source.Uid))
            {
                var card = Template(held);
                if (card == null || card.CannotBePlayedNormally || DoomBlocks(card) || card.PlayFromGraveyardOnly ||
                    !MeetsLoyalty(card, newAsset: asset)) continue;
                int cost = price?.Invoke(held.Uid) ?? card.Cost;
                if (cost < 0) continue;
                if (!MeetsLoyalty(card)) loyalty = Math.Max(loyalty, cost <= mana + 1 ? 55 : 28);
                unlock |= cost == mana + 1;
            }
            return 140 - loyalty - (unlock ? 45 : 0);
        }

        private (double Investigation, double Strength, double Power)? _opposingPrior;

        private static (double Investigation, double Strength, double Power) FactionPrior(CardColor color) => color switch
        {
            // Underworld bot-matchup-priors.mjs, 115 completed calibration matches.
            CardColor.Green => (0.7, 1.4, 0.792),
            CardColor.White => (1.2815, 0.7, 1.273),
            CardColor.Black => (0.7178, 0.7235, 1.4),
            CardColor.Yellow => (0.7044, 0.7, 1.4),
            CardColor.Blue => (0.7, 1.3671, 1.1351),
            CardColor.Gray => (0.8618, 0.9769, 1.1613),
            CardColor.Red => (0.8465, 1.1859, 0.9676),
            CardColor.Purple => (1.0676, 0.7467, 1.1857),
            _ => (1, 1, 1),
        };

        private (double Investigation, double Strength, double Power) OpposingPrior()
        {
            if (_opposingPrior.HasValue) return _opposingPrior.Value;
            var colors = _cards.Where(c => c.ZoneOwnerId == 3 - _seat && !c.IsHidden &&
                    c.Zone is CardZone.AssetZone or CardZone.CouncilZone)
                .SelectMany(c => CardTemplateLookup.ResolveByUid(c.TemplateUid) switch
                {
                    PlayerCardData player => (System.Collections.Generic.IEnumerable<CardColor>)player.Colors,
                    CouncilCardData council => council.Colors,
                    _ => Array.Empty<CardColor>(),
                }).Where(color => color != CardColor.Brown).Select(FactionPrior).ToArray();
            _opposingPrior = colors.Length == 0 ? (1, 1, 1) :
                (colors.Average(c => c.Investigation), colors.Average(c => c.Strength), colors.Average(c => c.Power));
            return _opposingPrior.Value;
        }

        internal PlayerCardData LikelyEnemyGraveArrival() => LikelyEnemyRecovery()?.Card;

        internal GraveRecovery? LikelyEnemyRecovery()
        {
            if (_snapshot.GraveyardLocked) return null;
            return Grave(3 - _seat).Where(card => Template(card)?.CategoryFlag.HasFlag(CardCategory.Character) == true)
                .Select(card => EnemyGraveRecovery(card)).OfType<GraveRecovery>()
                .OrderByDescending(route => route.Confidence * (route.EntersTapped ? 0.4 : 1) *
                    (route.Card.Strength * 2 + route.Card.Investigation + route.Card.Power * 2)).FirstOrDefault();
        }

        internal sealed record GraveRecovery(PlayerCardData Card, int TotalCost, double Confidence, bool EntersTapped);
        private readonly record struct GraveRoute(string Filter, int Cost, bool Direct, int? Limit = null,
            bool EntersTapped = false, bool NeedsDuelWin = false);
        private readonly record struct RecoverySource(string Uid, EffectData Effect, int Cost, double Confidence,
            BotKnownCard LeavingHand = null, string TargetUid = null, int? Mode = null, bool DuelOnly = false);

        private RecoverySource[] _enemyRecoverySources;
        private RecoverySource[] _nextEnemyRecoverySources;

        private GraveRecovery EnemyGraveRecovery(ZoneCardRef card, string removedSource = null, bool nextWindow = false)
        {
            if (_snapshot.GraveyardLocked || card == null || Template(card) is not { } template) return null;
            int enemy = 3 - _seat;
            int budget = nextWindow ? NextRoundMana(enemy) :
                _opponent?.Mana ?? _snapshot.Players?.Find(state => state?.PlayerId == enemy)?.AvailableMana ?? 0;
            bool standard = nextWindow || EnemyHasUpcomingAction();
            bool canCast = template.Cost >= 0 && !template.CannotBePlayedNormally && MeetsLoyalty(template, enemy) &&
                (!nextWindow || template.ExtraCost == null);
            bool canPrepareCast = standard || template.CanPlayAsResponse() &&
                (!template.LimitToActionPhaseOnly || _phase is ActionFirst or ActionSecond);
            if (canCast && canPrepareCast && template.PlayableFromGraveyard && template.Cost <= budget)
                return new GraveRecovery(template, template.Cost, 1, false);

            var view = new CardInstance(template, card.Uid) { OwnerId = enemy, ControllerId = enemy, CurrentZone = CardZone.Graveyard };
            if (card._subCategories.Existing is { } current) view.CurrentSubCategories.UnionWith(current);
            if (card._removedSubCategories.Existing is { } removed) view.CurrentSubCategories.ExceptWith(removed);
            var sources = nextWindow ? _nextEnemyRecoverySources ??= EnemyRecoverySources(true).SelectMany(RecoveryModes).ToArray()
                : _enemyRecoverySources ??= EnemyRecoverySources().SelectMany(RecoveryModes).ToArray();
            GraveRecovery best = null;
            bool CanRecast(int returnCost) => canCast && canPrepareCast && !template.PlayFromGraveyardOnly && template.Cost <= budget - returnCost;
            void Keep(GraveRecovery candidate)
            {
                if (best == null || candidate.Confidence > best.Confidence ||
                    candidate.Confidence == best.Confidence && candidate.TotalCost < best.TotalCost) best = candidate;
            }
            bool duelReturn = ReturnsToHandOnGraveDuelWin(template);
            foreach (var source in sources)
            {
                if (removedSource != null && source.Uid == removedSource || source.Cost > budget) continue;
                var duelActions = source.Effect.ActionsFor(source.Mode ?? -1);
                double confidence = source.Confidence;
                double duel = duelActions.Any(action => action?.Verb == ActionVerb.SecretDuel)
                    ? RecoveryDuelChance(duelActions, source.LeavingHand, source.DuelOnly ? -1 : 1) : 0;
                if (duelReturn && duel > 0 && CanRecast(source.Cost))
                    Keep(new GraveRecovery(template, source.Cost + template.Cost, duel * confidence, false));
                if (source.DuelOnly || source.TargetUid != null && source.TargetUid != card.Uid) continue;
                foreach (var route in GraveRoutes(source.Effect, source.Cost, source.Mode))
                {
                    if (route.Limit is int cap && template.Cost > cap || !route.Direct && !CanRecast(route.Cost) ||
                        !DeckSearchFilter.Matches(route.Filter, view)) continue;
                    double chance = confidence * (route.NeedsDuelWin ? duel : 1) * (route.Direct ? 1 : 0.75);
                    if (chance > 0) Keep(new GraveRecovery(template, route.Cost + (route.Direct ? 0 : template.Cost), chance, route.EntersTapped));
                }
            }
            return best;
        }

        private bool EnemyHasUpcomingAction() => _phase <= (_snapshot.FirstPlayerId == 3 - _seat ? ActionFirst : ActionSecond);

        private static IEnumerable<RecoverySource> RecoveryModes(RecoverySource source)
        {
            if (source.Mode == null && source.Effect.Modes?.Count > 0)
            {
                for (int i = 0; i < source.Effect.Modes.Count; i++)
                    foreach (var mode in RecoveryModes(source with { Mode = i })) yield return mode;
                yield break;
            }
            if (source.Mode is int selected && selected >= 0 && selected < source.Effect.Modes.Count &&
                source.Effect.Modes[selected]?.Effect is { } subeffect)
            {
                foreach (var mode in RecoveryModes(source with { Effect = subeffect, Mode = null })) yield return mode;
                yield break;
            }
            yield return source;
        }

        private IEnumerable<RecoverySource> EnemyRecoverySources(bool nextWindow = false)
        {
            int enemy = 3 - _seat;
            bool standard = nextWindow || EnemyHasUpcomingAction();
            foreach (var card in _cards.Where(card => card.ControllerId == enemy && !card.IsPlanFaceDown &&
                (ActiveFieldCard(card) || card.Zone == CardZone.CouncilZone && !card.PrintedEffectsSuppressed)))
            {
                if (nextWindow && !RemainsForNextAction(card)) continue;
                var effects = CardTemplateLookup.ResolveByUid(card.TemplateUid) switch
                {
                    PlayerCardData role => role.EffectDataList?.AsEnumerable(),
                    CouncilCardData council => council.ActivationOptions?.Where(option => option?.EffectDataList != null)
                        .SelectMany(option => option.EffectDataList),
                    _ => null,
                };
                if (effects == null) continue;
                foreach (var effect in effects.Where(e => SimpleActivation(card, e, enemy, afterReset: nextWindow) &&
                    (!nextWindow || !TapsSource(e) || ReadyNextAction(card)) &&
                    (standard || e.ActivateWindow?.StartsWith("快速", StringComparison.Ordinal) == true) &&
                    e.RenownCost == 0 && e.RenownAltCost == 0 && (e.Condition?.Predicate is null or "" or "Always")))
                    yield return new RecoverySource(card.Uid, effect, effect.Cost, 1);
            }

            if (_opponent != null)
                foreach (var held in _opponent.Hand.Where(c => c.Cost >= 0 && !c.BlockedByLoyalty && c.Card.ExtraCost == null &&
                    !c.Card.CannotBePlayedNormally && !c.Card.PlayFromGraveyardOnly &&
                    (standard || (c.GrantedQuickPlay || c.Card.CanPlayAsResponse()) &&
                        (!c.Card.LimitToActionPhaseOnly || _phase is ActionFirst or ActionSecond))))
                    foreach (var effect in held.Card.EffectDataList.Where(e => e?.Timing is EffectTiming.EnterTrigger or EffectTiming.OnSorceryCast))
                        yield return new RecoverySource(null, effect, nextWindow ? held.Card.Cost : held.Cost, 1, held);

            if (nextWindow) yield break;
            foreach (var entry in _stack.Where(entry => !entry.FaceDown && !entry.PlayFaceDown))
            {
                if (CardTemplateLookup.ResolveByUid(entry.SourceTemplateUid) is not PlayerCardData source) continue;
                foreach (var effect in source.EffectDataList.Where(e => e != null &&
                    (entry.IsCard ? e.Timing == EffectTiming.OnSorceryCast : e.EffectId == entry.EffectId)))
                {
                    string target = entry.Targets?.Select(t => t?.CardUid).FirstOrDefault(uid => Find(uid)?.Zone == CardZone.Graveyard);
                    yield return new RecoverySource(null, effect, 0, 1, TargetUid: target,
                        Mode: entry.SelectedModeIndex, DuelOnly: !IsEnemy(entry));
                }
            }
        }

        private double RecoveryDuelChance(IEnumerable<EffectAction> actions, BotKnownCard leavingHand, int direction)
        {
            int enemy = 3 - _seat;
            int mine = _cards.Count(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == _seat);
            int theirsBefore = Math.Max(EnemyHand, _opponent?.Hand.Count ?? 0);
            if (mine == 0 && DeckSize(_seat) == 0 || theirsBefore <= (leavingHand == null ? 0 : 1) && DeckSize(enemy) == 0)
                return 0;
            if (_opponent == null) return 0.3;

            static int Score(PlayerCardData card) => card == null ? 0 : Math.Max(0, card.Cost) + card.SecretValue;
            int ours = _cards.Where(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == _seat)
                .Select(card => Score(Template(card))).Append(Score(_opponent.OwnDeck.FirstOrDefault(card => card.Position == 0)?.Card)).Max();
            int theirs = _opponent.Hand.Where(card => !ReferenceEquals(card, leavingHand)).Select(card => Score(card.Card))
                .Append(Score(_opponent.OpponentDeck.FirstOrDefault(card => card.Position == 0)?.Card)).Max();
            int bonus = actions.Where(action => action?.Verb == ActionVerb.SecretDuel && action.Args != null).SelectMany(action => action.Args)
                .Select(arg => arg?.Split('|')).Where(parts => parts is { Length: 4 } && parts[0] == "加成" &&
                    parts[1] == "自己" && string.IsNullOrEmpty(parts[2]))
                .Sum(parts => Script.IO.WebSafeText.TryParseInt(parts[3], out int amount) ? amount : 0);
            return (theirs + direction * bonus).CompareTo(ours) switch { > 0 => 0.85, 0 => 0.35, _ => 0.08 };
        }

        private IEnumerable<GraveRoute> GraveRoutes(EffectData effect, int cost, int? selectedMode = null, int? payer = null)
        {
            var selected = selectedMode is int index && index >= 0 && index < effect.Modes.Count ? effect.Modes[index] : null;
            var actions = selected?.Actions ?? effect.Actions;
            var slots = (effect.TargetSlots?.Where(slot => slot?.Spec?.Kind == TargetKind.Graveyard).Select(slot => slot.Spec)
                    ?? Enumerable.Empty<TargetSpec>()).Append(selected?.Target ?? effect.Target).Where(spec => spec?.Kind == TargetKind.Graveyard &&
                    spec.Restrictions?.Contains(TargetRestriction.Enemy) != true).ToArray();
            bool startedDuel = false;
            foreach (var action in actions)
            {
                if (action == null) continue;
                startedDuel |= action.Verb == ActionVerb.SecretDuel;
                bool needsDuelWin = action.RequirePredicate == "WonSecretDuelInThisEffect" && startedDuel;
                if (action.ThenDependent || !needsDuelWin && !string.IsNullOrEmpty(action.RequirePredicate)) continue;
                string subject = action.Args?.ElementAtOrDefault(0) ?? "";
                string dest = action.Args?.ElementAtOrDefault(1);
                string scope = action.Args?.ElementAtOrDefault(3);
                if (action.Verb == ActionVerb.TakeAllMatchingFromGraveyard && dest != "对手")
                    yield return new GraveRoute(subject, cost, false, NeedsDuelWin: needsDuelWin);
                if (action.Verb == ActionVerb.Search && dest is "手牌" or "加入手牌" or "进场" &&
                    scope is "墓地" or "本方墓地" or "己方墓地" or "自己墓地" or "牌库或墓地" or "牌库,手牌,墓地" or "牌库、手牌和墓地")
                    yield return new GraveRoute(subject, cost, dest == "进场", NeedsDuelWin: needsDuelWin);
                if (action.Verb == ActionVerb.PutToArea && !subject.Contains("暗藏", StringComparison.Ordinal) ||
                    action.Verb == ActionVerb.MoveToZone && subject == "目标" && dest is "手牌" or "争夺区" &&
                    action.Args?.Contains("暗藏") != true)
                    foreach (var spec in slots ?? Array.Empty<TargetSpec>())
                    {
                        int? cap = null;
                        if (spec.Restrictions?.Contains(TargetRestriction.CostAtMostWithCouncilMarkBonus) == true)
                        {
                            var parameters = spec.Param?.Split(',');
                            if (parameters?.Length != 3 || !Script.IO.WebSafeText.TryParseInt(parameters[1], out int baseCap) ||
                                !Script.IO.WebSafeText.TryParseInt(parameters[2], out int bonusCap)) continue;
                            bool marked = _cards.Any(card => card.Zone == CardZone.CouncilZone && card.ControllerId == (payer ?? 3 - _seat) &&
                                card.Counters?.GetValueOrDefault(parameters[0]) > 0);
                            cap = marked ? bonusCap : baseCap;
                        }
                        else if (spec.Restrictions?.Contains(TargetRestriction.CostAtMost) == true)
                        {
                            if (!Script.IO.WebSafeText.TryParseInt(spec.Param, out int maximum)) continue;
                            cap = maximum;
                        }
                        if (spec.Restrictions?.Any(restriction => restriction is not (TargetRestriction.None or TargetRestriction.Friendly or
                            TargetRestriction.CostAtMost or TargetRestriction.CostAtMostWithCouncilMarkBonus)) == true) continue;
                        yield return new GraveRoute(spec.Filter, cost, action.Verb == ActionVerb.PutToArea || dest == "争夺区", cap,
                            action.Args?.Contains("横置进场") == true, needsDuelWin);
                    }
                if (action.Verb == ActionVerb.MoveToZone && dest is "手牌" or "争夺区" &&
                    (subject == "我方墓地" || subject.StartsWith("我方墓地:", StringComparison.Ordinal)))
                    yield return new GraveRoute(subject.Length > 5 ? subject[5..] : "", cost, dest == "争夺区", NeedsDuelWin: needsDuelWin);
            }
        }
    }
}
