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
        private bool WonSecretDuelInThisEffect(CardInstance source)
            => CurrentSettlement?.WonSecretDuelForEffect(source?.UID, _currentEffectData?.EffectId,
                EffectCauseController(source)) == true;

        private async Task SearchDeckTopSealToTargetAsync(EffectAction action, CardInstance source, CardInstance target)
        {
            if (source == null || target == null || TurnManagerRef == null || IsDeckOnlySearchBlocked(action)) return;
            int playerId = EffectController(source);
            if (playerId <= 0) return;
            int generation = SettlementGeneration;
            int version = _lockedTargetVersionId >= 0 ? _lockedTargetVersionId : target.VersionId;
            bool CanSeal() => generation == SettlementGeneration && ReferenceEquals(CM?.GetInstance(target.UID), target)
                && target.VersionId == version && !target.IsDying && !target.IsCovert
                && (IsOnField(target) || target.CurrentZone == CardZone.CouncilZone && target.ControllerId == playerId);
            if (!CanSeal()) return;

            if (!Script.IO.WebSafeText.TryParseInt(ArgAt(action, 0, "7"), out int range) || range <= 0
                || !Script.IO.WebSafeText.TryParseInt(ArgAt(action, 1, "1"), out int count) || count <= 0) return;
            if (WonSecretDuelInThisEffect(source) && Script.IO.WebSafeText.TryParseInt(ArgAt(action, 2, "0"), out int bonus))
                count += System.Math.Clamp(bonus, 0, range);
            var pool = TurnManagerRef.PeekDeckOf(playerId, range);
            int required = System.Math.Min(count, pool.Count);
            if (required <= 0) return;

            var versions = pool.ToDictionary(card => card.UID, card => card.VersionId);
            var picks = new List<CardInstance>();
            if (HasGateway && required < pool.Count)
            {
                var request = new ChoiceRequest
                {
                    PlayerId = playerId,
                    RequestKind = ChoiceRequest.Kind.SelectDeckCard,
                    SourceUid = source.UID,
                    SealHostUid = target.UID,
                    Prompt = $"从牌库顶 {range} 张牌中寻找 {required} 张牌封印",
                    ForceChoice = true,
                    SelectMin = required,
                    SelectCount = required,
                };
                foreach (var card in pool)
                {
                    request.OptionUids.Add(card.UID);
                    request.OptionLabels.Add(card.EffectiveCardName);
                    request.OptionCardRefs.Add(global::ZoneManager.ProjectCard(card, CardZone.Deck, playerId));
                }
                var reply = await AskAsync(playerId, request);
                if (!CanSeal() || !TurnManagerRef.PeekDeckOf(playerId, range).SequenceEqual(pool)
                    || pool.Any(card => card.VersionId != versions[card.UID])) return;
                if (reply?.Cancelled == false)
                {
                    var selected = reply.SelectedUids?.Count > 0 ? reply.SelectedUids : new List<string> { reply.SelectedUid };
                    foreach (var uid in selected)
                    {
                        var picked = pool.Find(card => card.UID == uid);
                        if (picked != null && !picks.Contains(picked)) picks.Add(picked);
                        if (picks.Count >= required) break;
                    }
                }
            }

            // 强制检索，缺失的回包选择按既有确定性兜底补齐。
            picks.AddRange(pool.Where(card => !picks.Contains(card)).Take(required - picks.Count).ToList());
            foreach (var card in picks) TurnManagerRef.SealCard(card, target);
            var rest = pool.Where(card => !picks.Contains(card)).ToList();
            TurnManagerRef.RandomSource?.Shuffle(rest);
            foreach (var card in rest) TurnManagerRef.ReturnCardToDeck(playerId, card.UID, toTop: false);
            TurnManagerRef.NotifyResolutionSettled();
        }
    }
}
