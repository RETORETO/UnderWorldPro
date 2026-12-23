using Godot;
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
            Seal = kind == 2 && (m.Seal == 0 || focus) ? rank : m.Seal, Focus = m.Focus || focus };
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
