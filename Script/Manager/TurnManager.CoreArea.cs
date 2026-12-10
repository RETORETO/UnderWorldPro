using System.Collections.Generic;
using System;
using System.Linq;
using System.Threading.Tasks;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

public partial class TurnManager
{
    internal const string ReturnCoreUid = "__return_core";
    private const string DeclineCoreReturnUid = "__decline_core_return";

    private readonly Queue<CoreReturn> _pendingCoreReturns = new();
    private bool _coreReturnInFlight;
    private int _coreReturnGeneration;
    private CoreRestApproval _resumingCoreRestPlay;

    private sealed record CoreReturn(CardInstance Card, int Owner, int Version, CardZone Zone);
    internal readonly record struct CoreRestQuote(int OrdinaryMana, int RestTotal, int MinRenown, int MaxRenown);
    private sealed record CoreRestApproval(CardInstance Card, int Version, CoreRestQuote Quote, int Renown);

    private bool IsCorePlaySource(CardInstance card, int playerId)
        => card?.CurrentZone == CardZone.CoreZone && card.ControllerId == playerId
            && _zoneManager?.GetCoreCharacter(playerId) == card;

    internal bool TryQuoteCorePlayForProjection(int playerId, CardInstance core, out CoreRestQuote quote)
    {
        quote = default;
        if (!IsCorePlaySource(core, playerId) || !CanOfferNormalPlayForProjection(playerId, core.UID)) return false;
        if (!TryResolveExtraCost(core.PlayerTemplate, core, playerId, null, null, null,
                out _, out _, out int extraMana, out int discount, out _)) return false;
        return TryQuoteCoreRest(playerId, QuotePlayCost(playerId, core, null, false, discount, out _) + extraMana, out quote);
    }

    private bool TryQuoteCoreRest(int playerId, int ordinaryMana, out CoreRestQuote quote)
    {
        int total = 2 * (_zoneManager?.GetCoreRestMarks(playerId) ?? 0);
        int manaAfterOrdinary = (_playerManager?.GetAvailableMana(playerId) ?? 0) - ordinaryMana;
        int min = Math.Max(0, total - Math.Max(0, manaAfterOrdinary));
        int max = Math.Min(total, EE?.GetRenown(playerId) ?? 0);
        quote = new CoreRestQuote(ordinaryMana, total, min, max);
        return manaAfterOrdinary >= 0 && min <= max;
    }

    private async Task ChooseCoreRestPaymentAsync(int playerId, CardInstance core, CoreRestQuote quote,
        CardInstance targetCard, Func<bool> resume)
    {
        int generation = _coreReturnGeneration;
        int coreVersion = core.VersionId;
        int? targetVersion = targetCard?.VersionId;
        ChoiceResult result;
        BeginAtomicSection();
        try
        {
            result = await AskAsync(playerId, new ChoiceRequest
            {
                PlayerId = playerId,
                SourceUid = core.UID,
                RequestKind = ChoiceRequest.Kind.NumberInput,
                Prompt = "支付核心角色的休整费用",
                NumberMin = quote.MinRenown,
                NumberMax = quote.MaxRenown,
                NumberDefault = quote.MinRenown,
                CoreRestTotal = quote.RestTotal,
                CoreRegularMana = quote.OrdinaryMana,
            }, "TK011_CoreRestPayment");
        }
        finally
        {
            if (generation == _coreReturnGeneration) EndAtomicSection();
        }

        if (generation != _coreReturnGeneration) return;
        try
        {
            if (result?.Cancelled != false || result.SelectedAmounts?.Count != 1
                || core.VersionId != coreVersion || targetCard?.VersionId != targetVersion || !IsCorePlaySource(core, playerId)) return;
            int renown = result.SelectedAmounts[0];
            if (renown < quote.MinRenown || renown > quote.MaxRenown) return;
            _resumingCoreRestPlay = new CoreRestApproval(core, coreVersion, quote, renown);
            resume();
        }
        finally
        {
            _resumingCoreRestPlay = null;
            FlushStagedTriggersIfIdle();
            NotifyResolutionSettled();
        }
    }

    internal void OfferCoreReturnAfterVersionChange(CardInstance card, int? faceUpFieldVersion)
    {
        if (!faceUpFieldVersion.HasValue || card.VersionId == faceUpFieldVersion.Value
            || !HasGateway || _playerManager?.IsGameOver == true) return;
        int owner = _zoneManager?.GetCoreAreaOwner(card) ?? 0;
        if (owner <= 0 || card.CurrentZone == CardZone.CoreZone) return;

        _pendingCoreReturns.Enqueue(new CoreReturn(card, owner, card.VersionId, card.CurrentZone));
        FlushStagedTriggersIfIdle();
    }

    private bool TryStartCoreReturns()
    {
        if (_pendingCoreReturns.Count == 0 || !HasGateway) return false;
        if (_coreReturnInFlight) return true;
        _ = ResolveCoreReturnsAsync();
        return true;
    }

    private async Task ResolveCoreReturnsAsync()
    {
        int generation = _coreReturnGeneration;
        _coreReturnInFlight = true;
        BeginAtomicSection();
        try
        {
            while (generation == _coreReturnGeneration && _pendingCoreReturns.TryDequeue(out var pending))
            {
                if (!IsCurrentCoreReturnVersion(pending)) continue;
                var request = new ChoiceRequest
                {
                    PlayerId = pending.Owner,
                    RequestKind = ChoiceRequest.Kind.ForceChoice,
                    Prompt = "是否令你的核心角色返回核心区，并在核心区放置一个休整标志？",
                    OptionUids = new List<string> { ReturnCoreUid, DeclineCoreReturnUid },
                    OptionLabels = new List<string> { "返回核心区", "保留在当前区" },
                };
                var answer = await AskAsync(pending.Owner, request, "TK011_ReturnCore");
                if (generation != _coreReturnGeneration) return;
                if (answer?.Cancelled == false && answer.SelectedUid == ReturnCoreUid && IsCurrentCoreReturnVersion(pending))
                    _zoneManager.ReturnCoreCharacter(pending.Card, pending.Owner);
            }
        }
        finally
        {
            if (generation == _coreReturnGeneration)
            {
                _coreReturnInFlight = false;
                ReleaseAtomicAndFlushTriggers();
                NotifyResolutionSettled();
            }
        }
    }

    private bool IsCurrentCoreReturnVersion(CoreReturn pending)
        => _playerManager?.IsGameOver != true && _zoneManager?.GetCoreCharacter(pending.Owner) == pending.Card
            && pending.Card.VersionId == pending.Version && pending.Card.CurrentZone == pending.Zone;

    internal bool NeedsBq045CoreTargets(int playerId, IEnumerable<EffectAction> actions)
        => actions?.Any(action => action?.Verb == ActionVerb.InvokeCoreAbility) == true
            && EffectEngine.RequiresBq045Target(EffectEngine.GetPrintedCoreAbility(_zoneManager?.GetCoreCharacter(playerId)));

    internal async Task<CoreAbilityTargetDeclaration> CollectCoreTargetsAtDeclarationAsync(int playerId,
        CardInstance source, IEnumerable<EffectAction> actions)
    {
        if (!NeedsBq045CoreTargets(playerId, actions)) return null;
        var core = _zoneManager.GetCoreCharacter(playerId);
        var ability = EffectEngine.GetPrintedCoreAbility(core);
        int generation = EE.SettlementGeneration;
        var targets = new List<LockedCardRef>();
        foreach (var action in actions)
        {
            if (action?.Verb != ActionVerb.InvokeCoreAbility) continue;
            var options = GetTargetUidsForSpec(ability.Target, source);
            var locks = options.ToDictionary(uid => uid,
                uid => LockedCardRef.Lock(_cardManager.GetInstance(uid), LockPurpose.Target, ability.EffectId));
            LockedCardRef selected = null;
            if (options.Count > 0)
            {
                if (!HasGateway) selected = locks[options[0]];
                else
                {
                    var answer = await AskAsync(playerId, new ChoiceRequest
                    {
                        PlayerId = playerId,
                        RequestKind = ChoiceRequest.Kind.SelectTarget,
                        SourceUid = source.UID,
                        SourceEffectId = ability.EffectId,
                        Prompt = "选择【核心】能力的目标",
                        OptionUids = options,
                        ForceChoice = true,
                    }, ability.EffectId);
                    if (generation != EE.SettlementGeneration) return null;
                    if (answer?.Cancelled == false && !string.IsNullOrEmpty(answer.SelectedUid))
                        locks.TryGetValue(answer.SelectedUid, out selected);
                }
            }
            if (selected?.Check(_cardManager.GetInstance(selected.Uid)) != LockCheck.Match
                || !GetTargetUidsForSpec(ability.Target, source).Contains(selected.Uid)) selected = null;
            targets.Add(selected);
        }
        return new CoreAbilityTargetDeclaration(core, ability, targets);
    }

    internal async Task SelectDeclaredCoreTargetsThenActAsync(int playerId, CardInstance source,
        IEnumerable<EffectAction> actions, Func<CoreAbilityTargetDeclaration, bool> commit)
    {
        int generation = EE.SettlementGeneration;
        int version = source.VersionId;
        CoreAbilityTargetDeclaration declaration;
        BeginAtomicSection();
        try { declaration = await CollectCoreTargetsAtDeclarationAsync(playerId, source, actions); }
        finally { if (generation == EE.SettlementGeneration) EndAtomicSection(); }
        if (generation != EE.SettlementGeneration) return;
        if (source.VersionId != version || declaration == null || !commit(declaration)) FlushStagedTriggersIfIdle();
        NotifyResolutionSettled();
    }

    private void ResetPendingCoreReturns()
    {
        _coreReturnGeneration++;
        _pendingCoreReturns.Clear();
        _coreReturnInFlight = false;
        _resumingCoreRestPlay = null;
    }
}
