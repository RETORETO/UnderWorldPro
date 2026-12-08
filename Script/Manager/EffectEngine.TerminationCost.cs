using System.Linq;
using System.Threading.Tasks;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        private static bool CanSacrificeAttachmentFrom(CardInstance attachment, CardInstance host, int seat)
            => seat is 1 or 2 && attachment?.CurrentZone == CardZone.AttachedZone
               && !attachment.IsDying && !attachment.IsPlanFaceDown
               && attachment.EffectiveControllerId == seat && ReferenceEquals(attachment.AttachedTo, host);

        private async Task SacrificeTargetHostAttachmentToTerminateAsync(CardInstance source, CardInstance host)
        {
            int seat = EffectController(source);
            var stack = TurnManagerRef?.StackManagerRef;
            var cause = stack?.Resolving?.CausePlay;
            if (!CardManager.IsFaceUpAreaCharacter(host) || host.EffectiveControllerId != seat
                || cause?.IsCard != true || !stack.Entries.Contains(cause)) return;

            var candidates = host.AttachedCards.Where(card => CanSacrificeAttachmentFrom(card, host, seat))
                .ToDictionary(card => card.UID, card => (Card: card, Version: card.VersionId));
            if (candidates.Count == 0) return;
            int generation = SettlementGeneration;
            int hostVersion = host.VersionId;
            string pick = candidates.Keys.First();
            if (HasGateway)
            {
                var request = new ChoiceRequest
                {
                    PlayerId = seat,
                    SourceUid = source?.UID,
                    SourceEffectId = _currentEffectData?.EffectId,
                    RequestKind = ChoiceRequest.Kind.SelectZoneCard,
                    Prompt = "可以牺牲该角色上的一个本方附属，然后终止指定它的敌方卡牌",
                };
                foreach (var candidate in candidates.Values)
                {
                    request.OptionUids.Add(candidate.Card.UID);
                    request.OptionLabels.Add(candidate.Card.EffectiveCardName);
                    request.OptionCardRefs.Add(global::ZoneManager.ProjectCard(candidate.Card, CardZone.AttachedZone, seat));
                }
                var result = await AskAsync(seat, request);
                pick = result?.Cancelled == false ? result.SelectedUid : null;
            }
            if (generation != SettlementGeneration || !stack.Entries.Contains(cause)
                || host.VersionId != hostVersion || host.EffectiveControllerId != seat
                || string.IsNullOrEmpty(pick) || !candidates.TryGetValue(pick, out var chosen)
                || chosen.Card.VersionId != chosen.Version || !CanSacrificeAttachmentFrom(chosen.Card, host, seat)) return;

            if (CM?.ResolveDeath(chosen.Card, CardManager.DeathCause.Sacrifice) != true) return;
            TryTerminatePendingPlay(cause, ActionVerb.SacrificeTargetHostAttachmentToTerminate);
        }
    }
}
