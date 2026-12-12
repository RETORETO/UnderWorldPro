using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Enums;
using Script.IO;
using Script.Net;

namespace Script.UI
{
    public partial class ArenaOl
    {
        private sealed record StackLanding(ZoneCardRef Destination, GhostCard Ghost, bool VisitStackFirst, bool StackFaceUp);
        private readonly Dictionary<int, ZoneCardRef> _observedStackCards = new();
        private readonly Dictionary<int, StackLanding> _stackLandings = new();

        private void ObserveStackCardVisits(GameSnapshot snapshot)
        {
            if (snapshot.Stack?.Count is not > 0 || snapshot.Zones == null) return;
            foreach (var entry in snapshot.Stack)
            {
                if (entry == null || !entry.IsCard) continue;
                var card = snapshot.Zones.Find(item => item.Zone == CardZone.Stack
                    && (entry.SourceStableId > 0 ? item.StableId == entry.SourceStableId : item.Uid == entry.SourceUid));
                if (card?.StableId > 0) _observedStackCards[card.StableId] = card;
            }
        }

        private GhostCard CreateStackFlightCard(int stableId, Control source, ZoneCardRef art)
        {
            string path = ProjectedArtPath(art);
            var ghost = GhostCard.Create(CardArtStore.Get(path), source != null && FaceUpOf(source),
                WebSafeText.Int(stableId));
            EnsureFlyLayer().AddChild(ghost);
            ghost.LoadArt(path);
            if (source == null) return ghost;
            ghost.Scale = Vector2.One * VisualScaleOf(source);
            ghost.GlobalPosition = CardLayoutHelper.VisualGlobalRect(source).GetCenter() - ghost.Size / 2f;
            ghost.RotationDegrees = source.RotationDegrees;
            return ghost;
        }

        private List<StackLanding> CaptureStackLandings(GameSnapshot previous, GameSnapshot next,
            HashSet<string> explicitMoves)
        {
            var landings = new List<StackLanding>();
            if (previous == null || _observedStackCards.Count == 0) return landings;

            foreach (var destination in next.Zones)
            {
                if (destination.Zone == CardZone.Stack ||
                    !_observedStackCards.Remove(destination.StableId, out var stackCard) ||
                    destination.Zone is CardZone.Deck or CardZone.Exiled ||
                    explicitMoves.Contains(destination.Uid)) continue;
                var source = previous.Zones.Find(card => card.StableId == destination.StableId);
                if (source == null) continue;
                var moving = _flyLayer?.FindMovingGhost(WebSafeText.Int(destination.StableId));
                var row = FindShownStackCard(destination.StableId);
                var pending = _localPresentations.Find(play => play.StableId == destination.StableId);
                var sourceNode = row ?? FindUiByKey(source.Uid);
                if (sourceNode != null && !IsInstanceValid(sourceNode)) sourceNode = null;
                bool visitStackFirst = moving == null && row == null && source.Zone != CardZone.Stack;
                var ghost = moving ?? pending?.Ghost ?? CreateStackFlightCard(destination.StableId, sourceNode,
                    visitStackFirst ? stackCard : stackCard.IsHidden ? destination : stackCard);
                if (pending != null) ConsumeLocalPresentation(pending);
                if (moving == null && pending == null && sourceNode == null)
                {
                    if (source.Zone != CardZone.Stack && _ledger.TryGet(source.StableId, out var old) && old.HasPose)
                        ghost.GlobalPosition = old.Pose.Pos;
                    else
                        ghost.GlobalPosition = StackAnchorFor(ghost.Size);
                    ghost.SetFace(!stackCard.IsHidden && source.Zone == CardZone.Stack);
                }
                _stackFlightDepartures.Add(destination.StableId);
                landings.Add(new StackLanding(destination, ghost, visitStackFirst, !stackCard.IsHidden));
            }

            // 快照里可能只剩任务地区或移出游戏等终点。后续动作不会再次借用这些牌的入栈记录。
            var inStack = next.Zones.Where(card => card.Zone == CardZone.Stack).Select(card => card.StableId).ToHashSet();
            foreach (int id in _observedStackCards.Keys.ToArray())
                if (!inStack.Contains(id)) _observedStackCards.Remove(id);
            return landings;
        }

        private void PlayStackLandings(List<StackLanding> landings)
        {
            foreach (var landing in landings)
            {
                var ghost = landing.Ghost;
                if (FindUiByKey(landing.Destination.Uid) is not CardUI target || !IsInstanceValid(target))
                {
                    ghost.QueueFree();
                    continue;
                }
                int stableId = landing.Destination.StableId;
                _stackLandings[stableId] = landing;
                target.Hide();
                var layer = EnsureFlyLayer();
                if (layer.ContinueAfterLanding(ghost, () => BeginStackLanding(landing))) continue;

                var stack = StackAnchorFor(ghost.Size);
                if (landing.VisitStackFirst && stack != Vector2.Zero &&
                    layer.Adopt(ghost, ghost.GlobalPosition, stack, ghost.IsFaceUp, landing.StackFaceUp,
                        CardFlyLayer.PlayDuration, keepOnLand: true, onLanded: () => BeginStackLanding(landing),
                        settle: true))
                    continue;
                BeginStackLanding(landing);
            }
        }

        private CardUI FindStackLandingTarget(StackLanding landing)
        {
            var target = FindUiByKey(landing.Destination.Uid) as CardUI;
            if (target == null || !IsInstanceValid(target) ||
                target.Instance?.CurrentZone != landing.Destination.Zone) return null;
            return target;
        }

        private void BeginStackLanding(StackLanding landing)
        {
            var ghost = landing.Ghost;
            var target = FindStackLandingTarget(landing);
            var hosted = CardTransitionPlanner.HostOf(landing.Destination);
            WebDiagnostics.Mark("stack.depart", $"to={landing.Destination.Zone} hosted={hosted != null}");
            int stableId = landing.Destination.StableId;
            void Finish()
            {
                _stackLandings.Remove(stableId);
                WebDiagnostics.Mark("stack.arrive");
                if (hosted == null) FindStackLandingTarget(landing)?.Show();
            }

            if (target == null || !IsInstanceValid(ghost))
            {
                Finish();
                if (IsInstanceValid(ghost)) ghost.QueueFree();
                return;
            }

            Vector2 Target()
            {
                var marker = hosted == null ? FindStackLandingTarget(landing) : FindUiByKey(hosted);
                return marker != null && IsInstanceValid(marker)
                    ? CardLayoutHelper.VisualGlobalRect(marker).GetCenter() - ghost.Size / 2f
                    : ghost.GlobalPosition;
            }

            ghost.LoadArt(ProjectedArtPath(landing.Destination));
            float scale = hosted == null ? target.RestVisualScale : 0.55f;
            if (EnsureFlyLayer().Adopt(ghost, ghost.GlobalPosition, Target(), ghost.IsFaceUp, target.IsFaceUp,
                CardFlyLayer.PlayDuration, scale, onLanded: Finish, settle: true, trackTarget: Target,
                toRotation: target.RotationDegrees, fadeOnSettle: hosted != null)) return;
            Finish();
            ghost.QueueFree();
        }

        private void HideActiveStackLandingTargets()
        {
            foreach (var landing in _stackLandings.Values)
                FindStackLandingTarget(landing)?.Hide();
        }
    }
}
