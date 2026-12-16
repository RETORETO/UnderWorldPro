using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;
using Script.Net;

namespace Script.UI
{
    public partial class ArenaOl
    {
        private sealed record TaskArrival(string AreaUid, string SourceUid, GhostCard Ghost);
        private sealed record RegionSlotShift(AreaSlot Slot, Rect2 From, Rect2 To);

        private sealed class TaskRegionShift
        {
            public List<RegionSlotShift> Slots;
            public AreaSlot Focus;
            public float ScrollFrom;
            public float ScrollTo;
            public float Age;
        }

        private readonly HashSet<int> _stackFlightDepartures = new();
        private readonly HashSet<int> _stackInFlights = new();
        private TaskRegionShift _taskRegionShift;
        private int _taskRegionFlightCount;
        private ScrollContainer _stackScroll;
        private IReadOnlyList<StackEntrySnap> _lastStackForScroll;
        private StackEntryUI _stackScrollTarget;
        private float _stackScrollAge;
        private float? _stackScrollFrom;

        private readonly record struct StackScrollKey(int Owner, bool IsCard, int Kind, int StableId, string Source,
            string Effect, int? Mode);

        private static StackScrollKey StackFollowKey(StackEntrySnap entry)
        {
            int stable = entry.SourceStableId > 0 ? entry.SourceStableId : 0;
            return new StackScrollKey(entry.OwnerId, entry.IsCard, entry.Kind, stable, stable == 0 ? entry.SourceUid : null,
                entry.IsCard ? null : entry.EffectId ?? entry.EffectText, entry.SelectedModeIndex);
        }

        internal static int FindNewestStackAddition(IReadOnlyList<StackEntrySnap> previous,
            IReadOnlyList<StackEntrySnap> next)
        {
            if (next == null || next.Count == 0 || ReferenceEquals(previous, next)) return -1;
            // 连续入栈、栈顶弹出时，公共前缀没有变化，无需构建计数字典。
            // 含结算中条目或中间替换时，仍走下方的多重集匹配。
            int common = 0;
            int oldCount = previous?.Count ?? 0;
            while (common < oldCount && common < next.Count &&
                previous[common]?.Resolving == false && next[common]?.Resolving == false &&
                StackFollowKey(previous[common]) == StackFollowKey(next[common]))
                common++;
            if (common == next.Count) return -1;
            if (common == oldCount && next[^1]?.Resolving == false)
            {
                int i = common;
                while (i < next.Count && next[i]?.Resolving == false) i++;
                if (i == next.Count) return next.Count - 1;
            }

            var counts = new Dictionary<StackScrollKey, int>();
            StackScrollKey? previousResolving = null;
            if (previous != null)
                foreach (var entry in previous)
                {
                    if (entry == null) continue;
                    var key = StackFollowKey(entry);
                    if (entry.Resolving) previousResolving = key;
                    else counts[key] = counts.GetValueOrDefault(key) + 1;
                }
            foreach (var entry in next)
            {
                if (entry?.Resolving != true) continue;
                var key = StackFollowKey(entry);
                if (key != previousResolving && counts.GetValueOrDefault(key) > 0) counts[key]--;
            }
            int newest = -1;
            for (int i = 0; i < next.Count; i++)
            {
                var entry = next[i];
                if (entry == null || entry.Resolving) continue;
                var key = StackFollowKey(entry);
                if (counts.GetValueOrDefault(key) > 0) counts[key]--;
                else newest = i;
            }
            return newest;
        }

        private void FinishStackFollow()
        {
            _stackScrollTarget = null;
            if (_stackContainer != null && IsInstanceValid(_stackContainer))
                _stackContainer.CustomMinimumSize = new Vector2(_stackContainer.CustomMinimumSize.X, 0);
        }

        private void FollowStackEntry(StackEntryUI entry)
        {
            if (_stackScroll != null)
            {
                var bar = _stackScroll.GetVScrollBar();
                _stackContainer.CustomMinimumSize = new Vector2(_stackContainer.CustomMinimumSize.X,
                    (float)(bar.Value + bar.Page));
            }
            _stackScrollTarget = entry;
            _stackScrollAge = 0f;
            _stackScrollFrom = null;
        }

        private void TickStackFollow(float delta)
        {
            if (_stackScrollTarget == null) return;
            if (!IsInstanceValid(_stackScrollTarget) || _stackScrollTarget.GetParent() != _stackContainer ||
                _stackScroll == null)
            {
                FinishStackFollow();
                return;
            }

            var bar = _stackScroll.GetVScrollBar();
            float bottom = _stackScrollTarget.Position.Y + _stackScrollTarget.Size.Y;
            _stackScrollAge += delta;
            // VBox 和 ScrollContainer 会在本帧结束前排版新条目。
            if ((!_stackScrollFrom.HasValue && _stackScrollAge <= delta) || _stackScrollTarget.Size.Y < 1f || bottom > bar.MaxValue + 1f)
            {
                if (_stackScrollAge > 0.5f) FinishStackFollow();
                return;
            }
            if (!_stackScrollFrom.HasValue)
            {
                _stackScrollFrom = (float)bar.Value;
                _stackScrollAge = 0;
            }
            float end = RevealRegionScroll(_stackScrollFrom.Value, _stackScrollTarget.Position.Y,
                _stackScrollTarget.Size.Y, (float)bar.Page);
            float contentEnd = _stackContainer.GetChildCount() == 0 ? 0 :
                _stackContainer.GetChild<Control>(-1).GetRect().End.Y;
            end = Mathf.Min(end, Mathf.Max(0, contentEnd - (float)bar.Page));
            float t = Mathf.Clamp(_stackScrollAge / 0.36f, 0f, 1f);
            _stackScroll.ScrollVertical = Mathf.RoundToInt(Mathf.Lerp(_stackScrollFrom.Value, end,
                Mathf.SmoothStep(0f, 1f, t)));
            if (t >= 1f || Mathf.IsEqualApprox(end, _stackScrollFrom.Value)) FinishStackFollow();
        }

        private void CancelStackFollowOnScrollInput(InputEvent input)
        {
            if (_stackScrollTarget == null || _stackScroll == null) return;
            if (input is InputEventMouseButton { Pressed: true } pointer &&
                (pointer.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown
                    ? _stackScroll.GetGlobalRect().HasPoint(pointer.Position)
                    : _stackScroll.GetVScrollBar().GetGlobalRect().HasPoint(pointer.Position)))
                FinishStackFollow();
            if (input is InputEventPanGesture pan && _stackScroll.GetGlobalRect().HasPoint(pan.Position))
                FinishStackFollow();
        }

        internal static IEnumerable<DeckRepositionSnap> NewDeckRepositions(GameSnapshot previous, GameSnapshot next)
        {
            if (previous == null || next.DeckRepositions == null) return Enumerable.Empty<DeckRepositionSnap>();
            long after = previous.DeckRepositions?.LastOrDefault()?.Seq ?? 0;
            return next.DeckRepositions.Where(move => move.Seq > after);
        }

        private void PlayDeckRepositions(IEnumerable<DeckRepositionSnap> moves)
        {
            var starts = new List<Vector2>();
            foreach (var move in moves)
            {
                var deck = DeckZoneOf(move.Seat);
                if (deck == null || !deck.IsVisibleInTree()) continue;
                var size = new Vector2(CardLayoutHelper.CARD_WIDTH, CardLayoutHelper.CARD_HEIGHT);
                var thumb = new Vector2(CardLayoutHelper.DECK_CARD_WIDTH, CardLayoutHelper.DECK_CARD_HEIGHT);
                var anchor = DeckAnchorFor(move.Seat, thumb);
                if (anchor == Vector2.Zero) continue;
                var center = anchor + (thumb - size) / 2f;
                var bottom = center + new Vector2(-28, 9);
                var from = move.ToTop ? bottom : center;
                var to = move.ToTop ? center : bottom;
                var layer = EnsureFlyLayer();
                var back = GhostCard.Create(null, false);
                layer.AddChild(back);
                back.Scale = Vector2.One * CardZoneScaleAnim.DeckThumbScale;
                float delay = CardFlyLayer.StaggerDelay(starts, center);
                if (layer.Adopt(back, from, to, false, false, 0.60f, CardZoneScaleAnim.DeckThumbScale,
                    delay, settle: true))
                    starts.Add(center);
                else
                    back.QueueFree();
            }
        }

        private List<TaskArrival> CaptureTaskArrivals(GameSnapshot previous, GameSnapshot next)
        {
            var arrivals = new List<TaskArrival>();
            if (previous == null || next.AreaCards == null) return arrivals;
            foreach (var area in next.AreaCards)
            {
                if (string.IsNullOrEmpty(area.BaseTemplateUid) ||
                    CardTemplateLookup.ResolveByUid(area.BaseTemplateUid) is not PlayerCardData { IsTaskArea: true } task ||
                    !_ledger.TryGet(area.StableId, out var source) || source.Pool != CardPool.Player ||
                    source.Zone is not (CardZone.Hand or CardZone.Deck or CardZone.Stack))
                    continue;

                var pending = _localPresentations.Find(play => play.StableId == area.StableId);
                var moving = _flyLayer?.TakeMovingCard(area.StableId);
                if (moving != null) FinishStackInFlight(area.StableId);
                var ghost = moving as GhostCard ?? pending?.Ghost;
                var node = moving ?? FindUiByKey(source.NodeKey) ?? FindShownStackCard(area.StableId);
                bool hasNode = node != null && IsInstanceValid(node) && node.IsVisibleInTree();
                if (ghost == null && !hasNode && !source.HasPose) continue;

                string artPath = CardArtPath.ForTemplate(task, area.Uid);
                if (ghost == null)
                {
                    bool faceUp = hasNode ? FaceUpOf(node) : source.Pose.FaceUp;
                    var texture = CardArtStore.Get(artPath);
                    ghost = GhostCard.Create(texture, faceUp, area.StableId.ToString());
                    EnsureFlyLayer().AddChild(ghost);
                    var scale = hasNode ? VisualScaleOf(node) : source.Pose.Scale;
                    ghost.Scale = Vector2.One * scale;
                    var from = hasNode ? CardLayoutHelper.VisualGlobalRect(node).GetCenter()
                        : source.Pose.Pos + ghost.Size * (source.Zone == CardZone.Deck ? scale : 1f) / 2f;
                    ghost.GlobalPosition = from - ghost.Size / 2f;
                }
                ghost.UseTaskArt(artPath);
                ghost.StopAnticipation();
                if (moving != null && moving != ghost)
                {
                    moving.Hide();
                    moving.QueueFree();
                }
                if (pending != null) ConsumeLocalPresentation(pending);
                if (source.Zone == CardZone.Stack) _stackFlightDepartures.Add(area.StableId);
                arrivals.Add(new TaskArrival(area.Uid, source.NodeKey, ghost));
            }
            return arrivals;
        }

        private Dictionary<string, Rect2> CaptureAreaRects()
        {
            var rects = new Dictionary<string, Rect2>();
            foreach (var slot in _areaSlots)
                if (slot.GetAreaCardUI() is { } card)
                    rects[card.InstanceUid] = new Rect2(slot.Position, slot.Size);
            return rects;
        }

        private void PlayTaskArrivals(List<TaskArrival> arrivals, Dictionary<string, Rect2> previousRects)
        {
            if (arrivals.Count == 0) return;
            var slots = new List<RegionSlotShift>();
            AreaSlot focus = null;
            foreach (var slot in _areaSlots)
            {
                var card = slot.GetAreaCardUI();
                if (card == null) continue;
                var target = new Rect2(slot.Position, slot.Size);
                if (previousRects.TryGetValue(card.InstanceUid, out var from) && from != target)
                    slots.Add(new RegionSlotShift(slot, from, target));
                if (arrivals.Exists(arrival => arrival.AreaUid == card.InstanceUid))
                {
                    focus = slot;
                    slot.Modulate = new Color(1f, 1f, 1f, 0f);
                    StartFade(slot, UiFadeMode.FadeIn, Vector2.One, Vector2.One, 0.36f);
                }
            }
            if (focus != null)
            {
                float scroll = (float)_areaScroll.Value;
                _taskRegionShift = new TaskRegionShift
                {
                    Slots = slots,
                    Focus = focus,
                    ScrollFrom = scroll,
                    ScrollTo = RevealRegionScroll(scroll, focus.Position.X, focus.Size.X, _areasContainer.Size.X),
                };
                TickTaskRegionShift(0f);
            }

            foreach (var arrival in arrivals)
            {
                var ghost = arrival.Ghost;
                if (!_areaCardUIMap.TryGetValue(arrival.AreaUid, out var card))
                {
                    ghost.QueueFree();
                    continue;
                }
                var origin = CardLayoutHelper.VisualGlobalRect(ghost).GetCenter() - ghost.Size / 2f;
                Vector2 Target() => IsInstanceValid(card)
                    ? CardLayoutHelper.VisualGlobalRect(card).GetCenter() - ghost.Size / 2f
                    : CardLayoutHelper.VisualGlobalRect(ghost).GetCenter() - ghost.Size / 2f;
                card.Hide();
                _taskRegionFlightCount++;
                bool adopted = EnsureFlyLayer().Adopt(ghost, origin, Target(), ghost.IsFaceUp, true,
                    CardFlyLayer.PlayDuration, onLanded: () =>
                    {
                        if (IsInstanceValid(card)) card.Show();
                        _taskRegionFlightCount--;
                    }, settle: true, trackTarget: Target, toRotation: 90f);
                if (adopted) continue;
                _taskRegionFlightCount--;
                card.Show();
                ghost.QueueFree();
            }
        }

        internal static float RevealRegionScroll(float current, float slotLeft, float slotWidth, float viewportWidth)
        {
            float latest = slotLeft;
            float earliest = Mathf.Min(latest, slotLeft + slotWidth - viewportWidth);
            return Mathf.Max(0f, Mathf.Clamp(current, earliest, latest));
        }

        private CardUI FindShownStackCard(int stableId)
        {
            foreach (var pair in _stackEntryUIMap)
                if (pair.Value.IsCard && pair.Value.SourceCard?.StableId == stableId && IsInstanceValid(pair.Key))
                    return pair.Key.ShownCard;
            return null;
        }

        private void FinishStackInFlight(int stableId)
        {
            _stackInFlights.Remove(stableId);
            FindShownStackCard(stableId)?.Show();
        }

        private Vector2 StackLandingTarget(int stableId, Vector2 cardSize, Vector2 fallback)
        {
            var card = FindShownStackCard(stableId);
            if (card?.GetParent() is not StackEntryUI row || row.Size.Y < 1f) return fallback;
            return row.GetGlobalRect().GetCenter() - cardSize / 2f;
        }

        private Control MakePileFlightCard(GameSnapshot previous, CardTransition move, ZoneCardRef visibleDestination)
        {
            Control oldStackCard = null;
            if (move.FromZone == CardZone.Stack)
            {
                oldStackCard = _flyLayer?.TakeMovingCard(move.StableId);
                if (oldStackCard != null) FinishStackInFlight(move.StableId);
                else oldStackCard = FindShownStackCard(move.StableId);
                _stackFlightDepartures.Add(move.StableId);
            }
            var publicSource = move.FromZone == CardZone.Stack
                ? previous.Zones?.Find(card => card.StableId == move.StableId && !card.IsHidden)
                : null;
            string artPath = ProjectedArtPath(visibleDestination ?? publicSource);
            bool faceUp = publicSource != null && (oldStackCard == null || FaceUpOf(oldStackCard)
                || oldStackCard is GhostCard { IsFaceUp: true });
            var ghost = GhostCard.Create(CardArtStore.Get(artPath), faceUp, move.StableId.ToString());
            EnsureFlyLayer().AddChild(ghost);
            ghost.LoadArt(artPath);
            float scale = oldStackCard?.Scale.Y ?? move.FromPose.Scale;
            ghost.Scale = Vector2.One * scale;
            var center = oldStackCard?.GetGlobalRect().GetCenter()
                ?? move.FromPose.Pos + ghost.Size * (move.FromZone == CardZone.Deck ? scale : 1f) / 2f;
            ghost.GlobalPosition = center - ghost.Size / 2f;
            if (oldStackCard?.GetParent() == _flyLayer)
            {
                oldStackCard.Hide();
                oldStackCard.QueueFree();
            }
            return ghost;
        }

        private static string ProjectedArtPath(ZoneCardRef card)
        {
            if (card == null || card.IsHidden || string.IsNullOrEmpty(card.TemplateUid)) return null;
            return CardArtPath.ForTemplate(CardTemplateLookup.ResolveByUid(card.TemplateUid), card.Uid);
        }

        private void PlayRemovedCards(GameSnapshot previous, GameSnapshot next)
        {
            var alive = (next.Zones ?? Enumerable.Empty<ZoneCardRef>())
                .Concat(next.AreaCards ?? Enumerable.Empty<ZoneCardRef>())
                .Concat(next.WorldDeckCards ?? Enumerable.Empty<ZoneCardRef>())
                .Select(card => card.StableId).ToHashSet();
            foreach (var card in (previous.Zones ?? Enumerable.Empty<ZoneCardRef>())
                .Concat(previous.AreaCards ?? Enumerable.Empty<ZoneCardRef>()))
            {
                if (card.StableId <= 0 || alive.Contains(card.StableId) || card.Zone == CardZone.Deck) continue;
                var node = FindUiByKey(card.Uid);
                if (node == null || !IsInstanceValid(node) || !node.IsVisibleInTree()) continue;
                string artPath = FaceUpOf(node) ? ProjectedArtPath(card) : null;
                var ghost = GhostCard.Create(CardArtStore.Get(artPath), !string.IsNullOrEmpty(artPath));
                EnsureFlyLayer().AddChild(ghost);
                ghost.Scale = Vector2.One * VisualScaleOf(node);
                ghost.GlobalPosition = CardLayoutHelper.VisualGlobalRect(node).GetCenter() - ghost.Size / 2f;
                ghost.RotationDegrees = node.RotationDegrees + (node is AreaCardUI ? 90f : 0f);
                StartFade(ghost, UiFadeMode.FadeOutFree, Vector2.One, Vector2.One, 0.27f);
            }
        }

        private void TickTaskRegionShift(float delta)
        {
            if (_taskRegionShift is not { } shift) return;
            shift.Age += delta;
            float progress = Mathf.Clamp(shift.Age / 0.42f, 0f, 1f);
            float t = Mathf.SmoothStep(0f, 1f, progress);
            foreach (var entry in shift.Slots)
            {
                var slot = entry.Slot;
                if (!IsInstanceValid(slot)) continue;
                var before = slot.GlobalPosition;
                slot.Position = entry.From.Position.Lerp(entry.To.Position, t);
                slot.Size = entry.From.Size.Lerp(entry.To.Size, t);
                slot.UpdateLayout();
                var offset = slot.GlobalPosition - before;
                foreach (var node in _cardUIMap.Values)
                    if (IsInstanceValid(node) && slot.IsAncestorOf(node)) node.TargetPosition += offset;
            }
            if (IsInstanceValid(shift.Focus) && _areaScroll.Visible && shift.ScrollFrom != shift.ScrollTo)
            {
                _areaScroll.SetValueNoSignal(Mathf.Lerp(shift.ScrollFrom, shift.ScrollTo, t));
                ApplyAreaScroll((float)_areaScroll.Value);
            }
            if (progress >= 1f) _taskRegionShift = null;
        }

        private void ClearMovementPlayback()
        {
            _taskRegionShift = null;
            _taskRegionFlightCount = 0;
            _stackFlightDepartures.Clear();
            _stackInFlights.Clear();
            _observedStackCards.Clear();
            _stackLandings.Clear();
            _lastStackForScroll = null;
            FinishStackFollow();
            _flyLayer?.Clear();
        }

        private void TickLocalPlayWait(float delta)
        {
            foreach (var play in _localPresentations)
            {
                if (!play.PlayWait.HasValue || !IsInstanceValid(play.Ghost)) continue;
                play.PlayWait += delta;
                play.Ghost.SetWaitingForPlayConfirmation(play.PlayWait.Value >= 0.85f
                    && !HasOpenLocalDecisionForSeat(_viewSeat));
            }
        }
    }
}
