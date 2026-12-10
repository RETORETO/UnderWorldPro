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
        private async Task ReturnGraveCardToBottomOrSacrificeSourceAsync(EffectAction action, CardInstance source)
        {
            int playerId = EffectController(source);
            if (source?.CurrentZone != CardZone.AreaZone || source.IsCovert || playerId <= 0
                || ZoneManagerRef == null || TurnManagerRef == null) return;

            int generation = SettlementGeneration;
            int sourceVersion = source.VersionId;
            int count = Script.IO.WebSafeText.TryParseInt(ArgAt(action, 0, "1"), out int amount) && amount > 0 ? amount : 1;
            var candidates = ZoneManagerRef.GetGraveyardCards(playerId);
            var selected = candidates.Take(count).Select(card => (Card: card, Version: card.VersionId)).ToList();
            if (HasGateway && candidates.Count >= count)
            {
                var locks = new Dictionary<string, (CardInstance Card, int Version)>();
                var request = new ChoiceRequest
                {
                    PlayerId = playerId,
                    SourceUid = source.UID,
                    SourceEffectId = _currentEffectData?.EffectId,
                    RequestKind = ChoiceRequest.Kind.SelectZoneCard,
                    SelectCount = count,
                    Prompt = count == 1 ? "可选择将你墓地中的一张牌置于牌库底，否则牺牲本角色"
                        : $"可选择将你墓地中的 {count} 张牌置于牌库底，否则牺牲本角色",
                };
                foreach (var card in candidates)
                {
                    locks[card.UID] = (card, card.VersionId);
                    request.OptionUids.Add(card.UID);
                    request.OptionLabels.Add(card.EffectiveCardName);
                    request.OptionCardRefs.Add(global::ZoneManager.ProjectCard(card, card.CurrentZone, playerId));
                }
                var result = await AskAsync(playerId, request);
                selected.Clear();
                if (result?.Cancelled == false)
                {
                    var uids = count == 1 ? new[] { result.SelectedUid }.AsEnumerable() : result.SelectedUids;
                    var picks = uids?.ToArray();
                    if (picks?.Length == count && picks.Distinct().Count() == count
                        && picks.All(uid => !string.IsNullOrEmpty(uid) && locks.ContainsKey(uid)))
                        selected.AddRange(picks.Select(uid => locks[uid]));
                }
            }

            if (generation != SettlementGeneration || source.VersionId != sourceVersion
                || source.CurrentZone != CardZone.AreaZone || source.IsCovert || source.IsDying
                || source.ControllerId != playerId) return;
            var grave = ZoneManagerRef.GetGraveyardCards(playerId);
            if (selected.Count == count && selected.All(pick => pick.Card.CurrentZone.IsGraveyardLike()
                && pick.Card.VersionId == pick.Version && grave.Contains(pick.Card)))
            {
                foreach (var pick in selected) ZoneManagerRef.MoveToDeckBottom(pick.Card, playerId);
                if (TurnManagerRef.GetDeckOf(playerId).TakeLast(count)
                    .SequenceEqual(selected.Select(pick => pick.Card))) return;
            }
            CM?.ResolveDeath(source, CardManager.DeathCause.Sacrifice);
        }
    }
}
