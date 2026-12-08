using System.Collections.Generic;
using System;
using System.Threading.Tasks;
using Script.Enums;
using Script.Game.Entities;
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
        if (!IsCorePlaySource(core, playerId) || !CheckPlayCardGate(playerId, core.UID, out _, out _)) return false;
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

    internal void OfferCoreReturnAfterDeparture(CardInstance card)
    {
        if (!HasGateway || _playerManager?.IsGameOver == true) return;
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
                if (!IsCurrentCoreDeparture(pending)) continue;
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
                if (answer?.Cancelled == false && answer.SelectedUid == ReturnCoreUid && IsCurrentCoreDeparture(pending))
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

    private bool IsCurrentCoreDeparture(CoreReturn pending)
        => _playerManager?.IsGameOver != true && _zoneManager?.GetCoreCharacter(pending.Owner) == pending.Card
            && pending.Card.VersionId == pending.Version && pending.Card.CurrentZone == pending.Zone;

    private void ResetPendingCoreReturns()
    {
        _coreReturnGeneration++;
        _pendingCoreReturns.Clear();
        _coreReturnInFlight = false;
        _resumingCoreRestPlay = null;
    }
}
