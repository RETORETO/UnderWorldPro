using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Script.Data.Effects;
using Script.Data.Effects.Contracts;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        private async Task RevealTopOptionalCharacterEntryThenLatentAsync(CardInstance source, string targetAreaId)
        {
            int playerId = EffectController(source);
            if (playerId <= 0 || TurnManagerRef == null || CM == null) return;
            var top = TurnManagerRef.PeekDeckOf(playerId, 1).FirstOrDefault();
            if (top == null) return;
            int generation = SettlementGeneration;
            int version = top.VersionId;
            string effectId = _currentEffectData?.EffectId;
            if (!HasGateway)
            {
                RevealCardPublicly(top, playerId);
                return;
            }

            bool CanEnter() => generation == SettlementGeneration && top.VersionId == version
                && ReferenceEquals(TurnManagerRef.PeekDeckOf(playerId, 1).FirstOrDefault(), top)
                && top.PlayerTemplate != null && (top.PlayerTemplate.CategoryFlag & CardCategory.Character) != 0
                && !string.IsNullOrEmpty(targetAreaId)
                && (TurnManagerRef.AreaManagerRef?.GetSlotIndex(targetAreaId) ?? 0) > 0;
            if (!await ConfirmPublicCardDisplayAsync(top, playerId, CardZone.Deck) || !CanEnter()) return;

            var choice = new ChoiceRequest
            {
                PlayerId = playerId,
                SourceUid = source?.UID,
                SourceEffectId = effectId,
                RequestKind = ChoiceRequest.Kind.ForceChoice,
                Prompt = "要将展示的角色放置进目标地区吗？",
                ForceChoice = true,
                OptionUids = new List<string> { DirectAskYesUid, DirectAskNoUid },
                OptionLabels = new List<string> { "放置进场", "不放置" },
            };
            var response = await AskAsync(playerId, choice);
            if (response?.Cancelled != false || response.SelectedUid != DirectAskYesUid || !CanEnter()) return;
            if (!CM.MoveCardToArea(top, targetAreaId, playerId)) return;
            ScheduleTurnEndLatent(top);
            TurnManagerRef.NotifyResolutionSettled();
        }

        private async Task RevealDeckTopToHandSealAndGraveAsync(CardInstance source, CardInstance target)
        {
            int playerId = EffectController(source);
            if (playerId <= 0 || TurnManagerRef == null || ZoneManagerRef == null || target == null) return;
            var cards = TurnManagerRef.PeekDeckOf(playerId, 3);
            if (cards.Count == 0) return;

            int generation = SettlementGeneration;
            var settlement = CurrentSettlement;
            string effectId = _currentEffectData?.EffectId;
            int targetVersion = target.VersionId;
            var versions = cards.Select(card => card.VersionId).ToArray();
            bool CanDistribute() => generation == SettlementGeneration && settlement?.State != SettlementState.Aborted
                && ReferenceEquals(CM?.GetInstance(target.UID), target) && target.VersionId == targetVersion
                && IsOnField(target) && !target.IsCovert && !target.IsDying
                && (target.EffectiveCategoryFlag & CardCategory.Character) != 0
                && TurnManagerRef.PeekDeckOf(playerId, cards.Count).SequenceEqual(cards)
                && cards.Select(card => card.VersionId).SequenceEqual(versions);

            if (!CanDistribute()) return;
            if (HasGateway)
            {
                if (!await ConfirmPublicCardDisplayGroupAsync(cards, playerId, CardZone.Deck) || !CanDistribute()) return;
            }
            else
            {
                foreach (var card in cards) RevealCardPublicly(card, playerId);
            }

            var remaining = new List<CardInstance>(cards);
            var toHand = await ChooseRevealedDeckCardAsync(remaining, playerId, source.UID, effectId, "选择置于手中的牌");
            if (toHand == null || !CanDistribute()) return;
            remaining.Remove(toHand);

            CardInstance toSeal = null;
            if (remaining.Count > 0)
            {
                toSeal = await ChooseRevealedDeckCardAsync(remaining, playerId, source.UID, effectId, "选择封印在目标角色上的牌");
                if (toSeal == null || !CanDistribute()) return;
                remaining.Remove(toSeal);
            }

            ZoneManagerRef.MoveToHand(toHand, playerId);
            if (toSeal != null) TurnManagerRef.SealCard(toSeal, target);
            foreach (var card in remaining)
                ZoneManagerRef.MoveToGraveyard(card, playerId, GraveyardEntryCause.Effect, byEffect: true);
            TurnManagerRef.NotifyResolutionSettled();
        }

        private async Task RevealRepeatedCategoryToHandOrGraveAsync(EffectAction action, CardInstance source)
        {
            int player = EffectController(source);
            if (player <= 0 || TurnManagerRef == null || ZoneManagerRef == null
                || !Script.IO.WebSafeText.TryParseInt(ArgAt(action, 0, "1"), out int rounds) || rounds < 1) return;

            string effectId = _currentEffectData?.EffectId;
            int generation = SettlementGeneration;
            var labels = new[] { "角色", "附属", "事务牌" };
            var categories = new[] { CardCategory.Character, CardCategory.Attachment, CardCategory.Sorcery };
            for (int round = 1; round <= rounds; round++)
            {
                if (TurnManagerRef.PeekDeckOf(player, 1).Count == 0) break;
                int index = 0;
                if (HasGateway)
                {
                    var choice = new ChoiceRequest
                    {
                        PlayerId = player,
                        SourceUid = source?.UID,
                        SourceEffectId = effectId,
                        RequestKind = ChoiceRequest.Kind.SelectEffectMode,
                        Prompt = $"第 {round} 次展示前选择牌的类别",
                        ForceChoice = true,
                        Amount = labels.Length,
                        OptionLabels = new List<string>(labels),
                    };
                    var answer = await AskAsync(player, choice);
                    if (generation != SettlementGeneration || answer?.Cancelled != false || answer.SelectedIndices?.Count != 1)
                        return;
                    index = answer.SelectedIndices[0];
                    if (index < 0 || index >= categories.Length) return;
                }
                var top = TurnManagerRef.PeekDeckOf(player, 1).FirstOrDefault();
                if (top == null) break;
                int version = top.VersionId;
                if (HasGateway)
                {
                    if (!await ConfirmPublicCardDisplayAsync(top, player, CardZone.Deck)) return;
                }
                else RevealCardPublicly(top, player);

                if (generation != SettlementGeneration || top.VersionId != version
                    || !ReferenceEquals(TurnManagerRef.PeekDeckOf(player, 1).FirstOrDefault(), top))
                    return;
                if ((top.EffectiveCategoryFlag & categories[index]) != 0)
                    ZoneManagerRef.MoveToHand(top, player);
                else
                    ZoneManagerRef.MoveToGraveyard(top, player, GraveyardEntryCause.Effect, byEffect: true);
                TurnManagerRef.NotifyResolutionSettled();
            }
        }

        private async Task<CardInstance> ChooseRevealedDeckCardAsync(List<CardInstance> cards,
            int playerId, string sourceUid, string effectId, string prompt)
        {
            if (cards.Count == 1 || !HasGateway) return cards[0];
            var request = new ChoiceRequest
            {
                RequestKind = ChoiceRequest.Kind.SelectDeckCard,
                PlayerId = playerId,
                SourceUid = sourceUid,
                SourceEffectId = effectId,
                ForceChoice = true,
                Prompt = prompt,
            };
            foreach (var card in cards)
            {
                request.OptionUids.Add(card.UID);
                request.OptionLabels.Add(card.EffectiveCardName);
                request.OptionCardRefs.Add(global::ZoneManager.ProjectCard(card, CardZone.Deck, playerId));
            }
            var answer = await AskAsync(playerId, request);
            return answer?.Cancelled == false ? cards.Find(card => card.UID == answer.SelectedUid) : null;
        }
    }
}
