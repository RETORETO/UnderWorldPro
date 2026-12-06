using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

public partial class TurnManager
{
    internal static StackEntry CaptureSpellEffect(StackEntry play, int controller)
    {
        if (play is not { IsCard: true, Kind: ResolveKind.EventToGraveyard }
            || play.SourceCard?.PlayerTemplate is not PlayerCardData template) return null;

        // 该对象仅承载事务执行器需要的来源信息，从不登记到 CardManager 或实体区位。
        var source = new CardInstance(template)
        {
            IsCopiedSpellSource = true,
            CurrentZone = CardZone.Stack,
            OwnerId = controller,
            ControllerId = controller,
            ExtraCostPaid = play.SourceCard.ExtraCostPaid,
            ExtraSacrificedCount = play.SourceCard.ExtraSacrificedCount,
        };
        return new StackEntry(controller, $"复制：{template.CardName}")
        {
            Kind = ResolveKind.SpellCopyEffect,
            ControllerId = controller,
            SourceCard = source,
            SourceCardUid = source.UID,
            HasSourceZoneSnapshot = play.HasSourceZoneSnapshot,
            SourceZoneDetailSnapshot = play.SourceZoneDetailSnapshot,
            SourceControllerSnapshot = controller,
            TargetWasLost = play.TargetWasLost,
            TargetCardUid = play.TargetCardUid,
            TargetVersionId = play.TargetVersionId,
            TargetAreaId = play.TargetAreaId,
            TargetPlayerId = play.TargetPlayerId,
            TargetCardUids = new List<string>(play.TargetCardUids),
            TargetVersionIds = new List<int>(play.TargetVersionIds),
            TargetPlayerIds = new List<int>(play.TargetPlayerIds),
            OptionalTargetSkipped = play.OptionalTargetSkipped,
            ModeIndex = play.ModeIndex,
            ModePicks = play.ModePicks.Select(pick => new StackModePick
            {
                ModeIndex = pick.ModeIndex,
                Choices = new List<TargetChoice>(pick.Choices),
                SelectedCardVersions = pick.SelectedCardVersions == null ? null : new List<int>(pick.SelectedCardVersions),
            }).ToList(),
            EventAmount = play.EventAmount,
            ExtraCostCardUid = play.ExtraCostCardUid,
            ExtraCostPrintedCost = play.ExtraCostPrintedCost,
            Targets = new List<StackTargetRef>(play.Targets), // 目标引用不会原地改写
        };
    }

    internal async Task<bool> QueueSpellEffectCopyAsync(StackEntry trigger)
    {
        var copy = trigger.CapturedSpellCopy;
        trigger.CapturedSpellCopy = null;
        if (copy == null || _stackManager == null) return false;

        var effects = EffectEngine.EffectsOf(copy.SourceCard).Where(e => e.Timing == EffectTiming.OnSorceryCast).ToList();
        var admission = effects.FirstOrDefault(e => e.HasModes || MultiTargetSlots.IsMultiTarget(e)
            || e.Target?.NeedsSelection == true || e.NeedsAreaTarget);
        if (HasGateway && admission != null)
        {
            var ask = new ChoiceRequest
            {
                PlayerId = copy.ControllerId,
                RequestKind = ChoiceRequest.Kind.ForceChoice,
                SourceUid = trigger.SourceCardUid,
                Prompt = $"是否为「{copy.SourceCard.PlayerTemplate.CardName}」的复制效果选择新目标？",
                OptionUids = new List<string> { EffectEngine.DirectAskYesUid, EffectEngine.DirectAskNoUid },
                OptionLabels = new List<string> { "选择新目标", "保留原目标" },
            };
            var answer = await AskAsync(copy.ControllerId, ask, trigger.EffectDataEffect?.EffectId);
            if (answer?.Cancelled == false && answer.SelectedUid == EffectEngine.DirectAskYesUid
                && !await RetargetSpellCopyAsync(trigger, copy, admission))
                return false;
        }

        if (!_stackManager.Push(copy)) return false;
        OpenPriorityWindow($"复制效果「{copy.SourceCard.PlayerTemplate.CardName}」入堆叠");
        return true;
    }

    private async Task<bool> RetargetSpellCopyAsync(StackEntry trigger, StackEntry copy, EffectData effect)
    {
        if (copy.ModePicks.Count > 0)
        {
            foreach (var mode in copy.ModePicks)
            {
                var sub = effect.ModeAt(mode.ModeIndex)?.Effect;
                if (!MultiTargetSlots.IsMultiTarget(sub)) continue;
                if (!await RetargetCopySlotsAsync(trigger, copy, sub, mode)) return false;
            }
            copy.Targets.Clear();
            foreach (var mode in copy.ModePicks) AddCopyTargetRefs(copy, mode.Choices);
            return true;
        }

        if (MultiTargetSlots.IsMultiTarget(effect))
        {
            var choices = MultiTargetSlots.Reconstruct(effect, copy.TargetAreaId, copy.TargetCardUids, copy.TargetPlayerIds);
            var group = new StackModePick { Choices = choices, SelectedCardVersions = new List<int>() };
            var oldVersions = new Queue<int>(copy.TargetVersionIds);
            for (int i = 0; i < choices.Count; i++)
                group.SelectedCardVersions.Add(MultiTargetSlots.IsAreaSlot(effect.TargetSlots[i])
                    || MultiTargetSlots.IsPlayerSlot(effect.TargetSlots[i]) || oldVersions.Count == 0
                    ? -1 : oldVersions.Dequeue());
            if (!await RetargetCopySlotsAsync(trigger, copy, effect, group)) return false;
            copy.TargetAreaId = MultiTargetSlots.ChosenAreaUid(effect, group.Choices);
            copy.TargetCardUids = MultiTargetSlots.ChosenCardUids(effect, group.Choices);
            copy.TargetVersionIds = group.SelectedCardVersions.Where((_, i) =>
                !MultiTargetSlots.IsAreaSlot(effect.TargetSlots[i]) && !MultiTargetSlots.IsPlayerSlot(effect.TargetSlots[i])).ToList();
            copy.TargetPlayerIds = MultiTargetSlots.SlotAlignedPlayerIds(effect, group.Choices);
            copy.TargetCardUid = copy.TargetCardUids.FirstOrDefault();
            copy.TargetVersionId = copy.TargetVersionIds.FirstOrDefault(-1);
            copy.TargetPlayerId = copy.TargetPlayerIds.FirstOrDefault(-1);
            copy.Targets.Clear();
            AddCopyTargetRefs(copy, group.Choices);
            return true;
        }

        var spec = effect.TargetFor(copy.ModeIndex);
        if (spec?.NeedsSelection != true) return true;
        var source = copy.SourceCard;
        var candidates = new SlotCandidates { Label = "新目标" };
        if (PlayerTargetPool.IsPlayerSpec(spec))
        {
            candidates.IsPlayer = true;
            candidates.PlayerIds = PlayerTargetPool.Collect(spec, copy.ControllerId, _playerManager);
        }
        else
        {
            var areaSpec = spec.Kind == TargetKind.Area ? spec : spec.SpecAlt?.Kind == TargetKind.Area ? spec.SpecAlt : null;
            if (areaSpec != null)
                candidates.AreaUids = MultiTargetSlots.CollectAreaUids(_areaManager)
                    .Where(uid => (!effect.AreaTargetDestroyedOnly || _areaManager.IsAreaDestroyed(uid))
                        && (string.IsNullOrEmpty(effect.AreaTargetSubCategory)
                            || _areaManager.AreaHasSubCategory(uid, effect.AreaTargetSubCategory))).ToList();
            if (spec.Kind != TargetKind.Area || spec.SpecAlt != null)
                candidates.Cards = GetTargetUidsForSpec(spec, source)
                    .Select(uid => _cardManager.GetInstance(uid)).Where(card => card != null).ToList();
            candidates.IsArea = candidates.AreaUids.Count > 0 && candidates.Cards.Count == 0;
        }
        var (valid, pick) = await PickSpellCopyTargetAsync(trigger, copy, candidates, spec);
        if (!valid) return false;
        if (pick.IsEmpty) return true;
        copy.TargetCardUid = !pick.IsArea && !pick.IsPlayer ? pick.Uid : "";
        copy.TargetAreaId = pick.IsArea ? pick.Uid : "";
        copy.TargetPlayerId = pick.IsPlayer ? pick.PlayerId : -1;
        copy.TargetVersionId = _cardManager.GetInstance(copy.TargetCardUid)?.VersionId ?? -1;
        copy.TargetWasLost = false;
        copy.OptionalTargetSkipped = false;
        copy.Targets.Clear();
        AddCopyTargetRefs(copy, new[] { pick });
        return true;
    }

    private async Task<bool> RetargetCopySlotsAsync(StackEntry trigger, StackEntry copy, EffectData effect,
        StackModePick group)
    {
        var choices = group.Choices;
        group.SelectedCardVersions ??= choices.Select(c => c.IsArea || c.IsPlayer ? -1
            : _cardManager.GetInstance(c.Uid)?.VersionId ?? -1).ToList();
        bool changed = false;
        for (int i = 0; i < choices.Count; i++)
        {
            var candidates = MultiTargetSlots.CollectSlot(effect, i, copy.ControllerId, choices, _zoneManager,
                _cardManager, _playerManager, copy.SourceCard, _areaManager);
            candidates.Cards.RemoveAll(EE.IsSorceryTargetBlocked);
            var (valid, selected) = await PickSpellCopyTargetAsync(trigger, copy, candidates, effect.TargetSlots[i].Spec);
            if (!valid) return false;
            if (selected.IsEmpty) continue;
            changed = true;
            choices[i] = selected;
            group.SelectedCardVersions[i] = selected.IsArea || selected.IsPlayer ? -1
                : _cardManager.GetInstance(selected.Uid)?.VersionId ?? -1;
        }
        return !changed || MultiTargetSlots.Validate(effect, choices, copy.ControllerId, _zoneManager,
            _cardManager, _playerManager, copy.SourceCard, _areaManager) == null;
    }

    private async Task<(bool Valid, TargetChoice Choice)> PickSpellCopyTargetAsync(StackEntry trigger,
        StackEntry copy, SlotCandidates candidates, TargetSpec spec)
    {
        if (candidates.Cards.Count + candidates.AreaUids.Count + candidates.PlayerIds.Count == 0)
            return (true, TargetChoice.Empty);

        bool pile = !candidates.IsArea && !candidates.IsPlayer && TargetZonePool.IsZonePileSpec(spec)
            && !TargetZonePool.IsFieldVisibleSpec(spec);
        var req = new ChoiceRequest
        {
            PlayerId = copy.ControllerId,
            RequestKind = candidates.IsPlayer ? ChoiceRequest.Kind.SelectPlayer
                : pile ? ChoiceRequest.Kind.SelectZoneCard : ChoiceRequest.Kind.SelectTarget,
            SourceUid = trigger.SourceCardUid,
            Prompt = $"请选择{candidates.Label}，或取消以保留原目标",
            OptionPlayerIds = candidates.PlayerIds,
            OptionUids = candidates.AreaUids.Concat(candidates.Cards.Select(card => card.UID)).ToList(),
        };
        if (pile)
            foreach (var card in candidates.Cards) req.OptionCardRefs.Add(ZoneManager.ProjectCard(card, card.CurrentZone, card.OwnerId));
        var reply = await AskAsync(copy.ControllerId, req, trigger.EffectDataEffect?.EffectId);
        if (reply?.Cancelled != false) return (true, TargetChoice.Empty);
        if (candidates.IsPlayer)
        {
            if (reply.SelectedPlayerId <= 0) return (true, TargetChoice.Empty);
            return (candidates.PlayerIds.Contains(reply.SelectedPlayerId), TargetChoice.Player(reply.SelectedPlayerId));
        }
        if (string.IsNullOrEmpty(reply.SelectedUid)) return (true, TargetChoice.Empty);
        if (candidates.AreaUids.Contains(reply.SelectedUid)) return (true, TargetChoice.Area(reply.SelectedUid));
        return (candidates.Cards.Any(card => card.UID == reply.SelectedUid), TargetChoice.Card(reply.SelectedUid));
    }

    private void AddCopyTargetRefs(StackEntry copy, IEnumerable<TargetChoice> choices)
    {
        foreach (var target in choices.Where(c => !c.IsEmpty))
        {
            copy.Targets.Add(target.IsArea
                ? new StackTargetRef { Kind = StackTargetRef.RefKind.Area, AreaUid = target.Uid, AreaSlotId = ParseAreaSlotId(target.Uid) }
                : target.IsPlayer
                    ? new StackTargetRef { Kind = StackTargetRef.RefKind.Player, PlayerId = target.PlayerId }
                    : new StackTargetRef { Kind = StackTargetRef.RefKind.Card, CardUid = target.Uid });
        }
    }
}
