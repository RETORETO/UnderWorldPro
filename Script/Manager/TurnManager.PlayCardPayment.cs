using System.Linq;
using System.Threading.Tasks;
using Script.Data.Effects;
using Script.Game.Entities;
using Script.Net;

public partial class TurnManager
{
    private async Task<string> AskMandatoryPlayCardPaymentAsync(int playerId, CardInstance source, CardCostSpec payment)
    {
        if (payment?.CostAction == null || source.EffectiveControllerId != playerId || PriorityPlayerId != playerId)
            return null;
        int generation = EE.SettlementGeneration;
        int sourceVersion = source.VersionId;
        var offered = EE.GetCardCostCandidates(source, payment, null, playerId)
            .Select(card => (Card: card, Version: card.VersionId)).ToArray();
        if (offered.Length == 0) return null;

        var request = new ChoiceRequest
        {
            PlayerId = playerId,
            RequestKind = ChoiceRequest.Kind.SelectActivationCost,
            SourceUid = source.UID,
            Prompt = $"为「{source.EffectiveCardName}」支付额外费用：选择一张封印牌洗入其拥有者的牌库",
            ForceChoice = true,
        };
        foreach (var item in offered)
        {
            var card = item.Card;
            var reference = ZoneManager.ProjectCard(card, card.CurrentZone, card.OwnerId);
            bool hidden = SnapshotFilter.IsHiddenFor(reference, playerId);
            var view = hidden ? SnapshotFilter.MakeHiddenRef(reference, request.OptionUids.Count) : reference;
            request.OptionUids.Add(view.Uid);
            request.OptionCardRefs.Add(view);
            request.OptionLabels.Add(hidden ? "封印牌" : card.EffectiveCardName);
        }
        var result = await InputGateway.RequestChoice(playerId, request);
        if (generation != EE.SettlementGeneration || source.VersionId != sourceVersion
            || result?.Cancelled != false || result.SelectedUids?.Count > 1) return null;
        string selected = result.SelectedUid;
        if (string.IsNullOrEmpty(selected) && result.SelectedUids?.Count == 1)
            selected = result.SelectedUids[0];
        int index = request.OptionUids.IndexOf(selected);
        if (index < 0) return null;
        var candidate = offered[index];
        if (candidate.Card.VersionId != candidate.Version
            || !EE.GetCardCostCandidates(source, payment, null, playerId).Contains(candidate.Card)) return null;
        return candidate.Card.UID;
    }
}
