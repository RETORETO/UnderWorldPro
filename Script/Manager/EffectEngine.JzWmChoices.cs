using System;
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
        internal System.Collections.Generic.IEnumerable<(int ControllerId, string Filter)> CaptureExtraDeathTriggerProviders()
            => ActiveDeclarations().Where(x => !string.IsNullOrWhiteSpace(x.Effect.ExtraDeathTriggerFilter))
                .Select(x => (x.Source.EffectiveControllerId, x.Effect.ExtraDeathTriggerFilter));

        public int ExtraDeathTriggerCount(CardInstance dead, DeathBatchSnapshot batch = null)
        {
            if (dead == null) return 0;
            // 提供方按首次死亡前的场况判定，被监听的角色仍按本笔死亡时的身份判定。
            var providers = batch?.ExtraDeathTriggerProviders ?? CaptureExtraDeathTriggerProviders();
            return providers.Count(x => x.ControllerId == dead.EffectiveControllerId
                && DeckSearchFilter.Matches(x.Filter, dead));
        }

        private void UnregisterExtendedAuras(CardInstance card)
        {
            if (card == null) return;
            foreach (var key in _auraGrants.Keys.Where(k => k.StartsWith(card.UID + "::", StringComparison.Ordinal)).ToArray())
            {
                foreach (var pair in _auraGrants[key])
                {
                    var recipient = CM?.GetInstance(pair.Key);
                    if (recipient == null) continue;
                    foreach (var grant in pair.Value) recipient.Revoke(grant.Kind, grant.Value, grant.Amount);
                }
                _auraGrants.Remove(key);
            }
        }

        private async Task ResolveRememberSubCategoryAsync(EffectAction action, CardInstance source)
        {
            if (source == null) return;
            var names = ArgAt(action, 0, "").Split(',').Select(n => n.Trim()).Where(n => n.Length > 0).Distinct().ToList();
            if (names.Count == 0) { MarkActionIneffective("RememberSubCategory", "缺可选类别"); return; }
            int serial = source.StateResetSerial;
            int version = _currentSourceVersionId >= 0 ? _currentSourceVersionId : source.VersionId;
            int chooser = EffectController(source);
            if (chooser <= 0) return;
            var req = new ChoiceRequest { PlayerId = chooser, SourceUid = source.UID,
                RequestKind = ChoiceRequest.Kind.ForceChoice, ForceChoice = true, Prompt = "选择一个类别" };
            req.OptionUids.AddRange(names); req.OptionLabels.AddRange(names);
            var result = await AskAsync(chooser, req);
            if (source.VersionId != version || source.StateResetSerial != serial
                || !names.Contains(result?.SelectedUid)) return;
            source.ChosenSubCategory = result.SelectedUid;
            UnregisterPersistent(source); RegisterPersistent(source);
            ReevaluatePrereqs(1); ReevaluatePrereqs(2);
        }

        private void ResolveBounceAreaAndClearMarkers(CardInstance source, string area)
        {
            var verb = ActionVerb.BounceAreaAndClearMarkers;
            if (string.IsNullOrEmpty(area) || ZoneManagerRef == null || CM == null)
            {
                MarkActionIneffective(verb.ToString(), "缺地区或迁区入口");
                return;
            }
            var areaCard = TurnManagerRef?.AreaManagerRef?.GetAreaInstance(area);
            if (areaCard == null)
            {
                MarkActionIneffective(verb.ToString(), "地区已失效");
                return;
            }
            // 先处理具有角色资格的结附牌，避免宿主回手时的脱落规则抢先将其送墓。
            var residents = ZoneManagerRef.GetAllCardsInAreaIncludingAttached(area)
                .Where(card => card != null && !card.IsDying && (CardManager.IsFaceUpAreaCharacter(card)
                    || (card.IsCovert && (card.CurrentZone == CardZone.AreaZone
                        || CardManager.IsAttachedCharacterQualified(card)))))
                .OrderBy(card => card.CurrentZone != CardZone.AttachedZone).ToArray();
            int returned = 0;
            foreach (var card in residents)
            {
                if (card.IsDying || card.ZoneDetailId != area
                    || card.CurrentZone is not (CardZone.AreaZone or CardZone.AttachedZone)) continue;
                bool token = TokenLifecycleRule.IsToken(card);
                CM.ReturnCardToHand(card);
                if ((card.CurrentZone == CardZone.Hand && card.ControllerId == card.OwnerId)
                    || (token && card.CurrentZone == CardZone.Exiled))
                    returned++;
            }
            RecordActionOutcome(verb, returned, null, expected: residents.Length);
            // 合法空集也处理完毕。指示物在回手出口依离场规则消失，计作完成。
            if (returned < residents.Length) return;
            // 势力标志存于 AreaManager 的独立账本；只移除地区卡上的其他指示物标志。
            foreach (var pair in areaCard.Counters.ToArray())
                if (pair.Key != "势力标志" && pair.Value > 0) CM.RemoveCounter(areaCard, pair.Key, pair.Value);
            ReevaluatePrereqs(1); ReevaluatePrereqs(2);
        }
    }
}
