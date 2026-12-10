using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Net;

namespace Script.Manager
{
    public partial class EffectEngine
    {
        private static List<string> CharacterSubCategories()
        {
            var cards = CardSearchIndex.EnsureLoaded() ? CardSearchIndex.Cards : Script.Tools.CardIndexBuilder.Build().Cards;
            return cards.Where(card => card != null && ((CardCategory)card.CategoryFlagValue & CardCategory.Character) != 0)
                .SelectMany(card => card.SubCategories ?? new List<string>())
                .Where(category => !string.IsNullOrEmpty(category)).Distinct(StringComparer.Ordinal)
                .OrderBy(category => category, StringComparer.Ordinal).ToList();
        }

        private async Task EachPlayerRememberCharacterSubCategoryAsync(CardInstance source)
        {
            if (!HasGateway || source?.CurrentZone != CardZone.AttachedZone) return;
            int generation = SettlementGeneration;
            int version = source.VersionId;
            var categories = CharacterSubCategories();
            if (categories.Count == 0) return;
            var picks = new List<string>();
            foreach (int player in ResolvePlayerSide(source, "每位玩家"))
            {
                var request = new ChoiceRequest
                {
                    PlayerId = player,
                    SourceUid = source.UID,
                    RequestKind = ChoiceRequest.Kind.ForceChoice,
                    ForceChoice = true,
                    Prompt = "选择一个角色类别",
                    OptionUids = categories,
                    OptionLabels = categories,
                };
                var result = await AskAsync(player, request);
                if (generation != SettlementGeneration || source.VersionId != version
                    || source.CurrentZone != CardZone.AttachedZone || !ReferenceEquals(CM?.GetInstance(source.UID), source)) return;
                string pick = categories.Contains(result?.SelectedUid) && result?.Cancelled == false
                    ? result.SelectedUid : categories[0];
                picks.Add(pick);
            }
            source.ChosenSubCategory = string.Join("|", picks.Distinct(StringComparer.Ordinal));
            TurnManagerRef?.NotifyResolutionSettled();
        }

        private async Task EntrantsOpponentMayPayToDrawAsync(EffectAction action, CardInstance source)
        {
            var turn = TurnManagerRef;
            int entrant = turn?.StackManagerRef?.Resolving?.WinnerId ?? -1;
            if (!HasGateway || entrant is not (1 or 2)) return;
            int player = 3 - entrant;
            int fee = Script.IO.WebSafeText.TryParseInt(ArgAt(action, 0, "1"), out int value) ? value : 1;
            int generation = SettlementGeneration;
            var pm = turn.PlayerManagerRef;
            if (fee <= 0 || pm == null || pm.GetAvailableMana(player) < fee) return;
            var request = new ChoiceRequest
            {
                PlayerId = player,
                SourceUid = source?.UID,
                RequestKind = ChoiceRequest.Kind.NumberInput,
                Prompt = $"支付{fee}并抓一张牌？",
                ForceChoice = true,
                NumberMin = 0,
                NumberMax = fee,
                NumberDefault = 0,
                OptionLabels = new List<string> { "支付并抓牌", "不支付" },
            };
            var result = await AskAsync(player, request);
            if (generation != SettlementGeneration || result?.Cancelled != false
                || result.SelectedAmounts?.Count != 1 || result.SelectedAmounts[0] != fee || !pm.SpendMana(player, fee)) return;
            await turn.DrawCardsForPlayerAsync(player, 1);
        }
    }
}
