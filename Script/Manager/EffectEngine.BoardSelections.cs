using System;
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
        private async Task EachPlayerSacrificeAssetBatchAsync(EffectAction action, CardInstance source)
        {
            if (CM == null || ZoneManagerRef == null) return;
            int maximum = Script.IO.WebSafeText.TryParseInt(ArgAt(action, 0, "1"), out int amount) ? Math.Max(0, amount) : 0;
            int first = TurnManagerRef?.FirstPlayerId == 2 ? 2 : 1;
            foreach (int player in new[] { first, 3 - first })
            {
                var assets = ZoneManagerRef.GetZoneCards(CardZone.AssetZone, player)
                    .Where(card => card.EffectiveControllerId == player && !card.IsDying).ToList();
                int count = Math.Min(maximum, assets.Count);
                if (count == 0) continue;
                var selected = await SelectVisibleBoardCardsAsync(source, player, assets, count,
                    $"选择要同时牺牲的 {count} 个资产", ChoiceLossKind.Sacrifice);
                if (selected == null) return;
                TurnManagerRef?.BeginTriggerBatch();
                CM.BeginDeathBatch();
                try
                {
                    foreach (var card in selected) CM.ResolveDeath(card, CardManager.DeathCause.Sacrifice);
                }
                finally
                {
                    CM.EndDeathBatch();
                    TurnManagerRef?.EndTriggerBatch();
                }
                TurnManagerRef?.NotifyResolutionSettled();
            }
        }

        private async Task TapFriendlyAttachmentsForCountAsync(EffectAction action, CardInstance source, string area)
        {
            int player = EffectController(source);
            string subCategory = ArgAt(action, 0, "");
            if (!HasGateway || player <= 0 || string.IsNullOrEmpty(subCategory)
                || TurnManagerRef?.AreaManagerRef?.GetAreaInstance(area) == null)
            {
                MarkActionIneffective(nameof(ActionVerb.TapFriendlyAttachmentsForCount), "没有有效的地区或选择入口");
                return;
            }
            bool IsCandidate(CardInstance card) => card.CurrentZone == CardZone.AttachedZone
                && card.EffectiveControllerId == player && !card.IsDying && !card.IsTapped && !card.IsCovert
                && !card.IsPlanFaceDown && (card.EffectiveCategoryFlag & CardCategory.Attachment) != 0
                && card.HasSubCategory(subCategory);
            var candidates = ZoneManagerRef.GetZoneCards(CardZone.AttachedZone, player).Where(IsCandidate).ToList();
            var selected = candidates.Count == 0 ? null : await SelectVisibleBoardCardsAsync(source, player,
                candidates, 0, $"选择要横置的本方{subCategory}附属（可以选零张）");
            if (selected == null || selected.Count == 0 || !selected.All(IsCandidate)
                || TurnManagerRef?.AreaManagerRef?.GetAreaInstance(area) == null)
            {
                MarkActionIneffective(nameof(ActionVerb.TapFriendlyAttachmentsForCount), "未选有效的附属");
                return;
            }
            foreach (var card in selected) card.SetTapped(true);
            RecordActionOutcome(ActionVerb.TapFriendlyAttachmentsForCount, selected.Count, selected[0]);
        }

        // 选项在同一窗锁实例/版本。强制选固定数量，未作答则在原候选中取确定顺序。
        private async Task<List<CardInstance>> SelectVisibleBoardCardsAsync(CardInstance source, int player,
            List<CardInstance> cards, int exact, string prompt, ChoiceLossKind loss = ChoiceLossKind.None)
        {
            var versions = cards.ToDictionary(card => card.UID, card => card.VersionId);
            int generation = SettlementGeneration;
            var req = new ChoiceRequest
            {
                PlayerId = player,
                SourceUid = source?.UID,
                SourceEffectId = _currentEffectData?.EffectId,
                RequestKind = ChoiceRequest.Kind.SelectHandCards,
                Prompt = prompt,
                ForceChoice = exact > 0,
                NumberMin = exact,
                NumberMax = exact > 0 ? exact : cards.Count,
                CardLoss = loss,
            };
            foreach (var card in cards)
            {
                req.OptionUids.Add(card.UID);
                req.OptionCardRefs.Add(global::ZoneManager.ProjectCard(card, card.CurrentZone, player));
                req.OptionLabels.Add(card.PlayerTemplate?.CardName ?? card.UID);
            }
            var answer = HasGateway ? await AskAsync(player, req) : null;
            if (generation != SettlementGeneration) return null;
            var candidates = cards.Where(card => card.VersionId == versions[card.UID]
                && ReferenceEquals(CM?.GetInstance(card.UID), card)).ToDictionary(card => card.UID);
            var ids = answer?.Cancelled == false ? answer.SelectedUids : null;
            if (ids != null && ids.Count >= exact && ids.Count <= req.NumberMax
                && ids.Count == ids.Distinct().Count()
                && ids.All(uid => !string.IsNullOrEmpty(uid) && candidates.ContainsKey(uid)))
                return ids.Select(uid => candidates[uid]).ToList();
            return exact > 0 && candidates.Count >= exact
                ? cards.Where(card => candidates.ContainsKey(card.UID)).Take(exact).ToList()
                : null;
        }
    }
}
