using System.Linq;
using System.Threading.Tasks;
using Godot.Collections;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        internal bool IsNonResponsiveCoreEntry(int playerId, CardInstance card)
            => card != null && card.EffectiveControllerId == playerId
                && ReferenceEquals(ZoneManagerRef?.GetCoreCharacter(playerId), card)
                && ActiveDeclarations().Any(entry => entry.Source.EffectiveControllerId == playerId
                    && entry.Effect.FriendlyCoreEntryCannotBeRespondedTo);

        private string PickRandomLegalEntryArea(PlayerCardData template)
        {
            var areas = TurnManagerRef?.AreaManagerRef?.GetOrderedAreaUids()
                .Where(area => !string.IsNullOrEmpty(area) && !IsEntryBlockedByOrgRule(template, area)).ToList();
            if (areas == null || areas.Count == 0) return null;
            return areas[TurnManagerRef?.RandomSource?.Next(areas.Count) ?? 0];
        }

        private void MoveCoreFromCoreArea(EffectAction action, CardInstance source, string targetAreaId)
        {
            int playerId = EffectController(source);
            var core = ZoneManagerRef?.GetCoreCharacter(playerId);
            string requiredSubtitle = ArgAt(action, 1, "");
            if (core?.CurrentZone != CardZone.CoreZone
                || (!string.IsNullOrEmpty(requiredSubtitle)
                    && (core.BaseTemplate as PlayerCardData)?.SubCardName != requiredSubtitle))
            {
                MarkActionIneffective(nameof(ActionVerb.MoveCoreFromCoreArea), "本方核心角色当前不在核心区");
                return;
            }

            string destination = ArgAt(action, 0, "本地区");
            if (destination == "手牌")
            {
                CM?.ReturnCardToHand(core);
                return;
            }
            string areaUid = destination switch
            {
                "随机地区" => PickRandomLegalEntryArea(core.PlayerTemplate),
                "地区一" => TurnManagerRef?.AreaManagerRef?.GetOrderedAreaUids().FirstOrDefault(),
                "目标地区" => targetAreaId,
                _ => SourceAreaDeclaredAsLocal(source),
            };
            if (string.IsNullOrEmpty(areaUid) || TurnManagerRef?.AreaManagerRef?.GetAreaInstance(areaUid) == null
                || CM?.MoveCardToArea(core, areaUid, playerId) != true)
                MarkActionIneffective(nameof(ActionVerb.MoveCoreFromCoreArea), "没有有效的落点地区或角色无法放置");
            else RecordActionOutcome(ActionVerb.MoveCoreFromCoreArea, 1, core);
        }

        internal static EffectData GetPrintedCoreAbility(CardInstance core)
            => (core?.BaseTemplate as PlayerCardData)?.EffectDataList
                ?.FirstOrDefault(effect => effect?.Timing == EffectTiming.CoreAbility);

        internal static bool CapturesCoreAbilityAtDeclaration(EffectAction action)
            => action?.Verb == ActionVerb.InvokeCoreAbility && ArgAt(action, 0, "") == "入栈快照";

        internal static bool RequiresBq045Target(EffectData ability)
            => ability?.EffectId == "BQ045_3_CoreLockAndCurb";

        private static Array<EffectAction> BindCapturedCoreAbility(Array<EffectAction> actions, StackEntry entry,
            CoreAbilityTargetDeclaration declaration = null)
        {
            declaration ??= entry?.CoreTargetDeclaration;
            if (actions == null || (declaration == null && !actions.Any(CapturesCoreAbilityAtDeclaration))) return actions;
            var resolved = new Array<EffectAction>(actions);
            int invocationIndex = 0;
            for (int index = 0; index < actions.Count; index++)
            {
                var action = actions[index];
                if (action?.Verb != ActionVerb.InvokeCoreAbility) continue;
                if (declaration == null && !CapturesCoreAbilityAtDeclaration(action)) continue;
                resolved[index] = new EffectAction
                {
                    Verb = action.Verb, Args = new Array<string>(action.Args), ThenDependent = action.ThenDependent,
                    CapturedCoreSource = declaration?.Core ?? entry?.CoreAbilitySourceAtDeclaration,
                    CapturedCoreAbility = declaration?.Ability ?? entry?.CoreAbilityAtDeclaration,
                    CapturedCoreTarget = declaration != null && invocationIndex < declaration.Targets.Count
                        ? declaration.Targets[invocationIndex] : null,
                };
                invocationIndex++;
            }
            return resolved;
        }

        // 插入当前待执行序列，由原有选择、持锁、续算和「然后」规则处理。
        private Array<EffectAction> ExpandCoreAbilityInvocation(Array<EffectAction> actions, int index, CardInstance source)
        {
            var invocation = actions[index];
            int player = EffectController(source);
            bool captured = CapturesCoreAbilityAtDeclaration(invocation) || RequiresBq045Target(invocation.CapturedCoreAbility);
            var core = captured ? invocation.CapturedCoreSource : ZoneManagerRef?.GetCoreCharacter(player);
            var ability = captured ? invocation.CapturedCoreAbility : GetPrintedCoreAbility(core);
            if (ability?.Actions == null || ability.Actions.Count == 0
                || ability.Actions.Any(action => action?.Verb == ActionVerb.InvokeCoreAbility))
            {
                MarkActionIneffective(nameof(ActionVerb.InvokeCoreAbility), "本方没有可发动的【核心】能力");
                return null;
            }

            var expanded = new Array<EffectAction>(actions);
            expanded.RemoveAt(index);
            int insertAt = index;
            if (ability.Target?.NeedsSelection == true)
            {
                expanded.Insert(insertAt, new EffectAction
                {
                    Verb = ActionVerb.ChooseInvokedCoreTarget, CapturedCoreSource = core, CapturedCoreAbility = ability,
                    CapturedCoreTarget = invocation.CapturedCoreTarget,
                });
                return expanded;
            }
            if (HasScoredDirectEffect(ContinuousDirectKind.CoreAbilityInvoked, player))
                expanded.Insert(insertAt++, new EffectAction
                {
                    Verb = ActionVerb.AnnounceCoreAbilityInvoked, CapturedCoreSource = core,
                });
            else
                TurnManagerRef?.EmitPoints?.OnCoreAbilityInvoked(core, player);
            foreach (var action in ability.Actions) expanded.Insert(insertAt++, action);
            return expanded;
        }

        private async Task ResolveTargetedCoreAbilityAsync(EffectAction invocation, CardInstance source)
        {
            int generation = SettlementGeneration;
            var ability = invocation.CapturedCoreAbility;
            var spec = ability?.Target;
            if (RequiresBq045Target(ability))
            {
                var selected = invocation.CapturedCoreTarget;
                if (selected?.IsLocked != true)
                {
                    MarkActionIneffective(nameof(ActionVerb.ChooseInvokedCoreTarget), "BQ045 的【核心】在宣告时没有选定合法目标");
                    return;
                }
                await ResolveChosenCoreAbilityAsync(invocation, source, selected, keepIndependentActions: true);
                return;
            }
            var choices = spec == null ? null : TurnManagerRef?.GetTargetUidsForSpec(spec, source);
            if (choices == null || choices.Count == 0)
            {
                MarkActionIneffective(nameof(ActionVerb.ChooseInvokedCoreTarget), "【核心】能力没有合法目标");
                return;
            }

            var versions = choices.ToDictionary(uid => uid, uid => CM?.GetInstance(uid)?.VersionId);
            string picked = choices[0];
            if (HasGateway)
            {
                int player = EffectController(source);
                var answer = await AskAsync(player, new ChoiceRequest
                {
                    PlayerId = player,
                    RequestKind = ChoiceRequest.Kind.SelectTarget,
                    SourceUid = source.UID,
                    SourceEffectId = ability.EffectId,
                    Prompt = "选择【核心】能力的目标",
                    OptionUids = choices,
                    ForceChoice = true,
                });
                picked = answer?.Cancelled == false ? answer.SelectedUid : null;
            }
            if (generation != SettlementGeneration) return;
            var target = string.IsNullOrEmpty(picked) ? null : CM?.GetInstance(picked);
            if (target == null || !versions.TryGetValue(picked, out var version) || version != target.VersionId
                || TurnManagerRef?.GetTargetUidsForSpec(spec, source).Contains(picked) != true)
            {
                MarkActionIneffective(nameof(ActionVerb.ChooseInvokedCoreTarget), "【核心】能力目标未选定或已经失效");
                return;
            }
            await ResolveChosenCoreAbilityAsync(invocation, source, LockedCardRef.Lock(target, LockPurpose.Target,
                nameof(ResolveTargetedCoreAbilityAsync)), keepIndependentActions: false);
        }

        private async Task ResolveChosenCoreAbilityAsync(EffectAction invocation, CardInstance source, LockedCardRef selected,
            bool keepIndependentActions)
        {
            int generation = SettlementGeneration;
            var ability = invocation.CapturedCoreAbility;
            await AnnounceCoreAbilityInvokedAsync(invocation, source);
            if (generation != SettlementGeneration) return;
            var target = CM?.GetInstance(selected.Uid);
            bool lost = selected.Check(target) != LockCheck.Match
                || TurnManagerRef?.GetTargetUidsForSpec(ability.Target, source).Contains(selected.Uid) != true;
            if (lost && !keepIndependentActions)
            {
                MarkActionIneffective(nameof(ActionVerb.ChooseInvokedCoreTarget), "【核心】能力目标已失效");
                return;
            }
            if (lost) target = null;
            // 每次发动独立。已宣告但丢失目标时跳过依赖目标的放标志，独立的遏制照常结算。
            bool priorSegmentFailed = _priorSegmentFailed;
            _priorSegmentFailed = lost;
            try
            {
                await ExecuteActionsAsync(ability.Actions, source, target, ability.Duration, target?.ZoneDetailId,
                    chosenCoreTarget: target);
            }
            finally
            {
                if (generation == SettlementGeneration)
                    _priorSegmentFailed |= priorSegmentFailed;
            }
        }

        private async Task AnnounceCoreAbilityInvokedAsync(EffectAction invocation, CardInstance source)
        {
            int player = EffectController(source);
            TurnManagerRef?.EmitPoints?.OnCoreAbilityInvoked(invocation.CapturedCoreSource, player);
            await RunScoredDirectAsync(ContinuousDirectKind.CoreAbilityInvoked, player);
        }

        private bool HasScoredDirectEffect(ContinuousDirectKind kind, int player)
            => player > 0 && HasGateway && ZoneManagerRef?.GetZoneCards(CardZone.ScoreZone, player).Any(card =>
                card.EffectiveEffects.Any(effect => effect?.Timing == EffectTiming.ContinuousDirect && effect.DirectKind == kind)) == true;

        private async Task RunScoredDirectAsync(ContinuousDirectKind kind, int player)
        {
            if (!HasScoredDirectEffect(kind, player)) return;

            // 计分区能力在当前效果内直接完成。它自己的选择和动作结果不能覆盖外层动作链。
            var context = (_currentSourceControllerAtTrigger, _currentActionTargetSpec, _currentTargetPlayerId, _priorSegmentFailed);
            var value = (_curValueExpr, _curValueSource, _curValueTarget, _curValueAreaId, _curValueEventAmount,
                _curValueCrossAction, _currentValue, _hasCurrentValue);
            var result = (_lastActionCard, _lastActionCardController, _lastActionCardPrintedCost, _lastActionAmount,
                _hasLastActionAmount, _lastActionVerb, _lastOutcome);
            int generation = SettlementGeneration;
            try
            {
                _currentSourceControllerAtTrigger = player;
                await RunContinuousDirectAsync(kind, player, "");
            }
            finally
            {
                if (generation == SettlementGeneration)
                {
                    (_currentSourceControllerAtTrigger, _currentActionTargetSpec, _currentTargetPlayerId, _priorSegmentFailed) = context;
                    (_curValueExpr, _curValueSource, _curValueTarget, _curValueAreaId, _curValueEventAmount,
                        _curValueCrossAction, _currentValue, _hasCurrentValue) = value;
                    (_lastActionCard, _lastActionCardController, _lastActionCardPrintedCost, _lastActionAmount,
                        _hasLastActionAmount, _lastActionVerb, _lastOutcome) = result;
                }
            }
        }

        private async Task ReplaceCoreFromCatalogAsync(CardInstance source)
        {
            int player = EffectController(source);
            var oldCore = ZoneManagerRef?.GetCoreCharacter(player);
            if (oldCore?.CurrentZone != CardZone.CoreZone || !HasGateway) return;
            int generation = SettlementGeneration;
            int version = oldCore.VersionId;
            var candidates = CoreDeckRule.GetCoreCharacterTemplates()
                .Where(t => t.UID != oldCore.BaseTemplate.UID).ToDictionary(t => t.UID);
            if (candidates.Count == 0) return;

            var req = new ChoiceRequest
            {
                PlayerId = player,
                RequestKind = ChoiceRequest.Kind.SelectZoneCard,
                SourceUid = source.UID,
                Prompt = "从游戏外选择另一张修格斯作为核心角色",
            };
            foreach (var candidate in candidates.Values)
            {
                req.OptionUids.Add(candidate.UID);
                req.OptionLabels.Add(candidate.CardName);
                req.OptionCardRefs.Add(new ZoneCardRef { Uid = candidate.UID, TemplateUid = candidate.UID, Zone = CardZone.Exiled });
            }
            var answer = await AskAsync(player, req);
            if (generation == SettlementGeneration && answer?.Cancelled == false
                && !string.IsNullOrEmpty(answer.SelectedUid) && candidates.TryGetValue(answer.SelectedUid, out var replacement))
                ZoneManagerRef.ReplaceCoreCharacter(player, oldCore, version, replacement);
        }

        private void AffectCoreAndTentacleAreas(EffectAction action, CardInstance source)
        {
            var areas = TurnManagerRef?.AreaManagerRef?.GetOrderedAreaUids();
            if (ZoneManagerRef == null || areas == null) return;
            int player = EffectController(source);
            bool latent = ArgAt(action, 0, "") == "潜伏";
            var targets = areas.Where(uid => ZoneManagerRef.IsCoreOrTentacleArea(player, uid))
                .SelectMany(ZoneManagerRef.GetAllCardsInAreaIncludingAttached)
                .Where(card => !card.IsDying && (latent
                    ? CardManager.IsFaceUpAreaCharacter(card) || CardManager.IsAttachedCharacterQualified(card)
                    : card.CurrentZone == CardZone.AreaZone && card.IsCovert))
                .Distinct().ToList();
            foreach (var card in targets)
            {
                if (latent) PerformLatent(card, nameof(ActionVerb.AffectCoreAndTentacleAreas));
                else CM?.ReturnCardToHand(card);
            }
        }
    }
}
