using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;

public partial class TurnManager
{
    internal bool HasDrawReplacementChoice(int playerId, int count)
        => count > 0 && HasGateway && EE?.IsPlayerDrawBlocked(playerId) != true
            && EE?.DrawReplacementCards(playerId).Any() == true;

    internal async Task<int> DrawCardsForPlayerAsync(int playerId, int count, bool fromBottom = false)
    {
        if (_deckManager == null || _cardManager == null || count <= 0
            || EE?.IsPlayerDrawBlocked(playerId) == true) return 0;

        int generation = EE?.SettlementGeneration ?? -1;
        if (HasDrawReplacementChoice(playerId, count))
        {
            bool replaced = await TryReplaceDrawWithSealedCardAsync(playerId, generation);
            if (replaced || generation != (EE?.SettlementGeneration ?? -1)) return 0;
        }

        return fromBottom ? DrawFromBottomForPlayer(playerId, count) : DrawCardsForPlayer(playerId, count);
    }

    private async Task<bool> TryReplaceDrawWithSealedCardAsync(int playerId, int generation)
    {
        var choices = EE.DrawReplacementCards(playerId).ToList();
        if (choices.Count == 0) return false;

        var options = new Dictionary<string, (CardInstance Host, int HostVersion, CardInstance Card, int CardVersion)>();
        var request = new ChoiceRequest
        {
            RequestKind = ChoiceRequest.Kind.SelectZoneCard,
            PlayerId = playerId,
            SourceUid = choices[0].Host.UID,
            SourceEffectId = choices[0].EffectId,
            Prompt = "你可以将一张封印的牌置于手中，以替代本次抓牌。",
        };
        foreach (var (host, card, _) in choices)
        {
            var cardRef = global::ZoneManager.ProjectCard(card, CardZone.SealedZone, playerId);
            bool hidden = SnapshotFilter.IsHiddenFor(cardRef, playerId);
            if (hidden) cardRef = SnapshotFilter.MakeHiddenRef(cardRef, options.Count);
            if (!options.TryAdd(cardRef.Uid, (host, host.VersionId, card, card.VersionId))) continue;
            request.OptionUids.Add(cardRef.Uid);
            request.OptionLabels.Add(hidden ? "封印牌" : card.EffectiveCardName);
            request.OptionCardRefs.Add(cardRef);
        }

        ChoiceResult result;
        try
        {
            bool inEffectSettlement = EE.HasGateway && EE.CurrentSettlement?.State == SettlementState.Active;
            result = await (inEffectSettlement ? EE.AskAsync(playerId, request) : AskAsync(playerId, request));
        }
        catch (System.Exception ex)
        {
            GD.Print($"[TurnManager] 抓牌替代选择结束（{ex.GetType().Name}），继续原抓牌流程");
            return false;
        }
        if (generation != (EE?.SettlementGeneration ?? -1) || EE.IsPlayerDrawBlocked(playerId)
            || result == null || result.Cancelled || string.IsNullOrEmpty(result.SelectedUid)
            || !options.TryGetValue(result.SelectedUid, out var choice)
            || choice.Host.VersionId != choice.HostVersion || choice.Card.VersionId != choice.CardVersion
            || !EE.DrawReplacementCards(playerId).Any(c => c.Host == choice.Host && c.Card == choice.Card)) return false;

        _zoneManager.MoveToHand(choice.Card, playerId);
        NotifyResolutionSettled();
        return choice.Card.CurrentZone == CardZone.Hand;
    }
}
