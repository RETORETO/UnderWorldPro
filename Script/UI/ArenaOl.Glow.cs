using Godot;
using Script.Enums;
using Script.Net;
using Script.Game.Entities;
using System.Collections.Generic;

namespace Script.UI;

internal sealed class StackHighlights
{
    private readonly Dictionary<string,StackMark> _marks = new();
    internal StackMark For(string uid) => string.IsNullOrEmpty(uid) ? default : _marks.GetValueOrDefault(uid);
    internal int Count => _marks.Count;
    internal void Clear() => _marks.Clear();

    // Read only projected instances, newest first. A host is not itself the effect source.
    internal void Add(StackEntry entry, int rank, bool focus)
    {
        if (entry == null || entry.IsCard || entry.FaceDown || entry.SourceCard?.IsHidden == true) return;
        string uid = entry.SourceCardUid ?? entry.SourceCard?.UID;
        if (string.IsNullOrEmpty(uid)) return;
        var src = entry.SourceCard;
        var host = src?.AttachedTo ?? src?.SealedBy;
        int kind = src?.AttachedTo != null ? 1 : src?.SealedBy != null ? 2 : 0;
        var m = For(uid);
        _marks[uid] = m with { Own = m.Own == 0 || focus ? rank : m.Own, Kind = kind,
            Extra = m.Extra + (m.Own == 0 ? 0 : 1), Focus = m.Focus || focus };
        if (host == null || host.IsHidden || string.IsNullOrEmpty(host.UID)) return;
        m = For(host.UID);
        _marks[host.UID] = m with {
            Attached = kind == 1 && (m.Attached == 0 || focus) ? rank : m.Attached,
            Seal = kind == 2 && (m.Seal == 0 || focus) ? rank : m.Seal,
            FocusKind = focus ? kind : m.FocusKind, Focus = m.Focus || focus };
    }
}

public partial class ArenaOl
{
    private readonly StackHighlights _stackLights = new();
    private readonly Dictionary<Control,string> _mirrorUids = new();
    private StackEntryUI _focusRow;
    private readonly Dictionary<string,CardUI> _gridViews = new();

    private void PublishChoice(CardUI source, Rim mode)
    {
        string uid = source.Instance?.UID;
        if (string.IsNullOrEmpty(uid)) return;
        bool grid = _gridViews.TryGetValue(uid,out var view);
        if (grid && view == source)
            (FindCardUiByUid(uid) ?? _graveyardCardUIMap.GetValueOrDefault(uid))?.ShareChoice(mode);
        else if (grid) mode = view.Choice;
        foreach (var (mirror,key) in _mirrorUids)
        {
            if (key != uid || mirror == source || mirror == view) continue;
            if (mirror is CardUI card) card.ShareChoice(mode);
            if (mirror is CardHoverPreview preview) preview.ShareChoice(mode);
        }
    }

    internal void ReleaseGrid(CardUI card)
    {
        string uid = card.Instance?.UID;
        if (uid == null || !_gridViews.TryGetValue(uid,out var view) || view != card) return;
        _gridViews.Remove(uid);
        card.ChoiceChanged = null;
        var field = FindCardUiByUid(uid) ?? _graveyardCardUIMap.GetValueOrDefault(uid);
        field?.ShareChoice(Rim.None);
        PublishChoice(card,field?.Choice ?? Rim.None);
    }

    // Only temporary windows register. Field views are already indexed by the arena.
    internal static void BindMirror(Control view, string uid, bool grid = false)
    {
        for (Node n = view; n != null; n = n.GetParent())
        {
            if (n is not ArenaOl arena) continue;
            if (arena._mirrorUids.TryAdd(view,uid))
                view.TreeExiting += () =>
                {
                    if (grid && view is CardUI leaving) arena.ReleaseGrid(leaving);
                    arena._mirrorUids.Remove(view);
                };
            else arena._mirrorUids[view] = uid;
            ApplyMirror(view,arena._stackLights.For(uid));
            arena.ApplyCue(view,uid);
            if (string.IsNullOrEmpty(uid))
            {
                if (view is CardHoverPreview empty) empty.ShareChoice(Rim.None);
                return;
            }
            if (grid && view is CardUI gridCard)
            {
                arena._gridViews[uid] = gridCard;
                gridCard.ChoiceChanged = arena.PublishChoice;
                arena.PublishChoice(gridCard,gridCard.Choice);
            }
            else
            {
                var choice = arena._gridViews.GetValueOrDefault(uid)?.Choice ?? arena.FindCardUiByUid(uid)?.Choice ?? Rim.None;
                if (view is CardUI mirror) mirror.ShareChoice(choice);
                if (view is CardHoverPreview preview) preview.ShareChoice(choice);
            }
            return;
        }
    }

    private static void ApplyMirror(Control view, StackMark mark)
    {
        if (view is CardUI card) card.SetStackMark(mark);
        else if (view is AreaCardUI area) area.SetStackMark(mark);
        else if (view is CardHoverPreview preview) preview.SetStackMark(mark);
    }

    private readonly Dictionary<string,CardCue> _cues = new();
    private CardCue CueFor(string uid) => string.IsNullOrEmpty(uid) ? default : _cues.GetValueOrDefault(uid);

    private void ApplyCue(Control view,string uid)
    {
        if (!GodotObject.IsInstanceValid(view)) return;
        var cue = CueFor(uid);
        switch (view)
        {
            case CardUI card: card.SetCue(cue,ClientLegalityView?.ActionCues != null); break;
            case CouncilCardUI council: council.SetCue(cue); break;
            case AreaCardUI area: area.SetCue(cue); break;
            case CardHoverPreview preview: preview.SetCue(cue); break;
        }
    }

    private void PulseEnemyShields(int acting)
    {
        if (acting <= 0) return;
        foreach (var view in _cardUIMap.Values)
            if (GodotObject.IsInstanceValid(view)) view.PulseShield(acting);
        foreach (var view in _mirrorUids.Keys)
            if (view is CardUI card && GodotObject.IsInstanceValid(card)) card.PulseShield(acting);
    }

    private readonly HashSet<string> _graveThreats = new();
    private readonly List<CardInstance> _displayCards = new();
    private readonly Dictionary<(string Area,int Seat),(int Mine,int Theirs)> _domainCounts = new();
    private void RefreshCues()
    {
        _cues.Clear();
        var zones = _matchClient.ClientZoneManager;
        var viewState = ClientLegalityView;
        var actions = viewState?.ActionCues;
        if (actions != null)
            foreach (var (uid,bits) in actions) _cues[uid] = new(bits);

        // Only repeat public denial text when no ability of this source is available.
        void Explain(string uid,string reason)
        {
            if (string.IsNullOrEmpty(reason) || string.IsNullOrEmpty(uid) ||
                !_cues.TryGetValue(uid,out var cue) || cue.Reason != null || (cue.Actions & ActionCue.Ready) != 0) return;
            _cues[uid] = cue with { Reason = reason };
        }
        if (viewState?.PaidRevealBlockReasons != null)
            foreach (var (uid,reason) in viewState.PaidRevealBlockReasons) Explain(uid,reason);
        if (viewState?.AreaAbilities != null)
            foreach (var area in viewState.AreaAbilities)
                if (area != null) Explain(area.AreaUid,area.BlockReason);
        if (viewState?.ActivationAbilities != null)
            foreach (var ability in viewState.ActivationAbilities)
                if (ability != null && !ability.Activatable && !string.IsNullOrEmpty(ability.SourceUid) &&
                    _cues.TryGetValue(ability.SourceUid,out var offer) && offer.Actions is ActionCue.Action or ActionCue.Quick &&
                    _matchClient.ClientCardManager.GetInstance(ability.SourceUid) is { IsCovert:false, IsHidden:false })
                    Explain(ability.SourceUid,ability.BlockReason);

        void Add(string uid,Trait flags)
        {
            if (string.IsNullOrEmpty(uid) || flags == 0) return;
            var old = CueFor(uid);
            _cues[uid] = old with { Traits = old.Traits | flags };
        }
        bool assets = false;
        _domainCounts.Clear();
        zones.CopyFieldForDisplay(_displayCards);
        try
        {
            foreach (var card in _displayCards)
            {
                if (card == null || card.IsHidden || string.IsNullOrEmpty(card.UID)) continue;
                if (card.CurrentZone is CardZone.AreaZone or CardZone.AttachedZone or CardZone.AssetZone &&
                    _cardUIMap.TryGetValue(card.UID,out var ui) && GodotObject.IsInstanceValid(ui))
                {
                    ui.SetPaidRevealBlocked(IsPaidRevealBlockedForClient(card));
                    ui.SetActivatableHighlight(IsActivatableForClient(card));
                }
                var old = CueFor(card.UID);
                var cue = CardCue.Field(card,zones,_domainCounts);
                cue = cue with { Actions = old.Actions, Reason = old.Reason, Traits = old.Traits | cue.Traits };
                if (cue != default) _cues[card.UID] = cue;
                bool ready = (cue.Actions & ActionCue.Ready) != 0;
                if (card.CurrentZone == CardZone.AssetZone && ready) assets = true;
                if (card.AttachedTo is { IsHidden:false } host)
                {
                    if (ready) Add(host.UID,Trait.Attachment);
                    if (cue.Has(Trait.Shield)) Add(host.UID,Trait.ProtectedAttachment);
                }
                if (ready && card.SealedBy is { IsHidden:false } owner) Add(owner.UID,Trait.Seal);
            }
        }
        finally { _displayCards.Clear(); }
        _graveThreats.Clear();
        void Threat(StackBoardChangeSnap change)
        {
            if (change?.CardUid != null && change.Verb is Script.Data.Effects.ActionVerb.Destroy or Script.Data.Effects.ActionVerb.Sacrifice)
                _graveThreats.Add(change.CardUid);
        }
        if (_matchClient.ClientStackSnapshot is { } stack)
            foreach (var row in stack)
            {
                if (row == null || row.FaceDown) continue;
                Threat(row.BoardChange);
                if (row.BoardSteps != null)
                    foreach (var step in row.BoardSteps) Threat(step?.Change);
                var flags = CardCue.Protection(row);
                if (flags == 0) continue;
                Add(row.SourceUid,flags & (Trait.Chain | Trait.Silence));
                if (row.Targets != null)
                    foreach (var target in row.Targets)
                        Add(target?.CardUid,flags & (Trait.Trauma | Trait.Pierce));
            }
        foreach (var uid in _graveThreats)
            if (CueFor(uid).Has(Trait.Eternal)) Add(uid,Trait.GraveThreat);
        foreach (var (uid,card) in _cardUIMap) ApplyCue(card,uid);
        foreach (var (uid,card) in _councilCardUIMap) ApplyCue(card,uid);
        foreach (var (uid,card) in _graveyardCardUIMap) ApplyCue(card,uid);
        if (_areaSlots != null)
            foreach (var slot in _areaSlots)
                if (GodotObject.IsInstanceValid(slot)) ApplyCue(slot.GetAreaCardUI(),slot.AreaUID);
        foreach (var (view,uid) in _mirrorUids) ApplyCue(view,uid);
        if (AssetLabelCtr(_viewSeat) is { } container)
        {
            if (GodotObject.IsInstanceValid(_assetCue) && _assetCue.GetParent() != container)
            {
                _assetCue.QueueFree();
                _assetCue = null;
            }
            CardGlow.Apply(container,ref _assetCue,Rim.None,cue: assets ? new(Traits:Trait.Asset) : default);
        }
    }
    private CardGlow _assetCue;

    private void FocusSource(StackEntryUI row, bool active)
    {
        if (!active && _focusRow != row) return;
        _focusRow = active ? row : null;
        RefreshStackLights();
    }

    private void RefreshStackLights()
    {
        bool hadLights = _stackLights.Count > 0;
        _stackLights.Clear();
        int count = _stackRows.Count;
        for (int i=count-1; i>=0; i--)
        {
            var row = _stackRows[i];
            if (row == null || !_stackEntryUIMap.TryGetValue(row,out var entry)) continue;
            _stackLights.Add(entry,count-i,row == _focusRow);
            row.SetSourceRank(entry,count-i);
        }
        if (!hadLights && _stackLights.Count == 0) return;
        foreach (var (uid,card) in _cardUIMap)
            if (GodotObject.IsInstanceValid(card)) card.SetStackMark(_stackLights.For(uid));
        foreach (var (uid,card) in _graveyardCardUIMap)
            if (GodotObject.IsInstanceValid(card)) card.SetStackMark(_stackLights.For(uid));
        foreach (var (uid,card) in _councilCardUIMap)
            if (GodotObject.IsInstanceValid(card)) card.SetStackMark(_stackLights.For(uid));
        if (_areaSlots != null)
            foreach (var slot in _areaSlots)
                if (GodotObject.IsInstanceValid(slot) && GodotObject.IsInstanceValid(slot.GetAreaCardUI()))
                    slot.GetAreaCardUI().SetStackMark(_stackLights.For(slot.AreaUID));
        foreach (var (view,uid) in _mirrorUids)
            if (GodotObject.IsInstanceValid(view)) ApplyMirror(view,_stackLights.For(uid));
    }
}
