using System.Collections.Generic;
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
        private async Task RemoveTimeOrRevealFacilityAsync(CardInstance source)
        {
            var turn = TurnManagerRef;
            int player = EffectController(source);
            if (turn == null || ZoneManagerRef == null || CM == null || player is not (1 or 2)) return;

            int generation = SettlementGeneration;
            int sourceVersion = source?.VersionId ?? -1;
            bool IsLiveSource() => source?.CurrentZone == CardZone.AttachedZone && source.VersionId == sourceVersion
                && source.EffectiveControllerId == player && ReferenceEquals(CM.GetInstance(source.UID), source);
            if (IsLiveSource() && source.Counters.TryGetValue(GameMarkers.Time, out int time) && time > 0)
            {
                CM.RemoveCounter(source, GameMarkers.Time);
                return;
            }

            var revealed = CollectDeckPrefixThrough(turn, player, "类别:附属;子类别:设施", out var facility);
            if (revealed.Count == 0) return;
            var versions = revealed.Select(card => card.VersionId).ToArray();
            bool IsCurrentReveal() => generation == SettlementGeneration
                && IsCurrentDeckPrefix(turn, player, revealed, versions);

            if (HasGateway)
            {
                if (!await ConfirmPublicCardDisplayGroupAsync(revealed, player, CardZone.Deck) || !IsCurrentReveal()) return;
            }
            else
            {
                foreach (var card in revealed) RevealCardPublicly(card, player);
            }

            bool placed = facility != null && await PlaceRevealedFacilityAsync(source, facility, player, IsCurrentReveal);
            if (generation != SettlementGeneration || !placed && !IsCurrentReveal()) return;
            if (placed) revealed.Remove(facility);
            turn.RandomSource?.Shuffle(revealed);
            foreach (var card in revealed) turn.ReturnCardToDeck(player, card.UID, toTop: false);
            if (placed && IsLiveSource())
                CM.AddCounter(source, GameMarkers.Time, 2, placementActorId: player);
            turn.NotifyResolutionSettled();
        }

        private static List<CardInstance> CollectDeckPrefixThrough(TurnManager turn, int player,
            string filter, out CardInstance firstMatch)
        {
            var revealed = new List<CardInstance>();
            firstMatch = null;
            foreach (var card in turn.PeekDeckOf(player, turn.GetDeckOf(player).Count))
            {
                revealed.Add(card);
                if (!DeckSearchFilter.Matches(filter, card)) continue;
                firstMatch = card;
                break;
            }
            return revealed;
        }

        private static bool IsCurrentDeckPrefix(TurnManager turn, int player,
            List<CardInstance> revealed, int[] versions)
            => turn.PeekDeckOf(player, revealed.Count).SequenceEqual(revealed)
                && revealed.Select(card => card.VersionId).SequenceEqual(versions);

        private async Task<bool> PlaceRevealedFacilityAsync(CardInstance source, CardInstance facility, int player,
            System.Func<bool> isCurrentReveal)
        {
            var areas = TurnManagerRef.AreaManagerRef;
            var hosts = CollectOwnRuleHosts(facility, out bool allowsArea);
            var candidates = hosts.Where(host => !host.IsDying && CM.IsLegalPlayTarget(facility, host))
                .ToDictionary(host => host.UID, host => (Host: host, Version: host.VersionId));
            if (allowsArea && areas != null)
            {
                foreach (var area in areas.GetOrderedAreaUids())
                    if (IsLegalPlayAreaTarget(area, facility.PlayerTemplate)) candidates.Add(area, (null, -1));
            }
            if (candidates.Count == 0) return false;

            string selected = candidates.Keys.First();
            if (HasGateway && candidates.Count > 1)
            {
                var request = new ChoiceRequest
                {
                    PlayerId = player,
                    RequestKind = ChoiceRequest.Kind.SelectTarget,
                    SourceUid = source?.UID ?? "",
                    Prompt = $"为「{facility.EffectiveCardName}」选择结附目标",
                    ForceChoice = true,
                    OptionUids = candidates.Keys.ToList(),
                };
                var result = await AskAsync(player, request);
                if (result?.Cancelled == false && !string.IsNullOrEmpty(result.SelectedUid)) selected = result.SelectedUid;
            }
            if (!isCurrentReveal() || !candidates.TryGetValue(selected, out var destination)) return false;
            var host = destination.Host;
            if (host == null)
            {
                if (areas?.GetSlotIndex(selected) is null or 0 || !IsLegalPlayAreaTarget(selected, facility.PlayerTemplate))
                    return false;
            }
            else if (host.IsDying || host.VersionId != destination.Version || !CM.IsLegalPlayTarget(facility, host))
            {
                return false;
            }

            ZoneManagerRef.AttachAndRegister(facility, host, host == null ? selected : null);
            return facility.CurrentZone == CardZone.AttachedZone && facility.IsAttached;
        }
    }
}
