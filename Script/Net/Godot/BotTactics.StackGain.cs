using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        // Require a directly comparable pending action. A hidden, conditional or
        // intervening effect can change the value of responding before it resolves.
        internal bool RedundantTarget(string uid, EffectData effect)
        {
            if (RedundantRemoval(uid, effect)) return true;
            if (uid == null || _stack.Length == 0 || effect?.Modes is { Count: > 0 } ||
                effect?.Actions is not [ { } action ] || !SimpleSpiritAction(action) ||
                Find(uid) is not { IsCovert: false, IsHidden: false } card ||
                card.ControllerId != 3 - _seat || card.Zone is not (CardZone.AreaZone or CardZone.AttachedZone) ||
                !Character(card) ||
                card.Counters?.GetValueOrDefault(GameMarkers.Shield) > 0) return false;

            bool tap = action.Verb == ActionVerb.Tap;
            if (!tap && !OrdinaryDamage(action)) return false;
            var top = _stack[^1];
            if (top.FaceDown || top.BoardForecastOpaque || top.BoardSteps is { Count: > 0 } ||
                (top.ControllerId > 0 ? top.ControllerId : top.OwnerId) != _seat ||
                top.BoardChange is not { AlreadyInvalid: false } change || change.CardUid != uid ||
                change.Verb != action.Verb || ProjectedStack.Skipped.Contains(top) ||
                !ProjectedStack.Cards.TryGetValue(uid, out var settled)) return false;

            // A nonlethal hit is not coverage. Keep a follow-up that finishes a target.
            int damage = 0;
            if (tap && !settled.Tapped) return false;
            if (!tap && (top.FixedTargetDamage is not > 0 || settled.Departure != ActionVerb.Destroy ||
                !Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out damage) || damage <= 0))
                return false;
            var now = ProjectStack(beforeResolution: board =>
            {
                ApplyStackStep(board, board.Cards[uid], action.Verb, damage);
                RecheckProjectedDeaths(board);
            });
            return SameOutcome(ProjectedStack, now);
        }

        private static bool SameOutcome(StackBoard waiting, StackBoard acting) =>
            waiting.Cards.Count == acting.Cards.Count &&
            waiting.Cards.All(pair => acting.Cards.TryGetValue(pair.Key, out var alternate) &&
                SameStackOutcome(pair.Value, alternate)) && waiting.Skipped.SetEquals(acting.Skipped);

        [Flags]
        private enum ResourceStep { None = 0, SacrificeAttachments = 1, CurbOpponent = 2 }

        // Only count public, unconditional instructions. A spell's EffectId can be null
        // on the native wire. Do not infer an activated ability from its source card.
        private static ResourceStep ResourceEffect(StackEntrySnap e)
        {
            if (e.BoardForecastOpaque) return ResourceStep.None;
            if (e.IsCard && e.SourceTemplateUid == "BQ108_shanhuo")
                return ResourceStep.SacrificeAttachments | ResourceStep.CurbOpponent;
            if (e.IsCard && e.SourceTemplateUid == "JZ074_yiwaishigu")
                return ResourceStep.CurbOpponent;
            return e.EffectId switch
            {
                "JC113_A_EnterEachPlayerSacrificesAttachment" => ResourceStep.SacrificeAttachments,
                TimeCurb or "JZ058_2_Curb1" => ResourceStep.CurbOpponent,
                _ => ResourceStep.None
            };
        }

        private double? _waitingResourceValue;
        private Dictionary<ResourceStep, double> _resourceGains;

        // The new action resolves FIRST. Removing an object now can change the choices
        // available to both players on an older layer. Compare the two final outcomes.
        private double AddedResourceValue(ResourceStep action)
        {
            _resourceGains ??= new();
            if (_resourceGains.TryGetValue(action, out double cached)) return cached;
            double waiting = _waitingResourceValue ??= _stack.Length == 0 ? 0 : ResourceOutcome(ResourceStep.None);
            return _resourceGains[action] = ResourceOutcome(action) - waiting;
        }

        private double ResourceOutcome(ResourceStep opener)
        {
            var spent = new Dictionary<(int Seat, string Area), int>();
            double curbValue = 0;
            void Curb(int victim)
            {
                string chosen = null;
                double least = double.PositiveInfinity;
                foreach (var mark in _snapshot.AreaMarks)
                {
                    if (mark?.AreaUid is not { } area) continue;
                    int taken = spent.GetValueOrDefault((victim, area));
                    if ((victim == 1 ? mark.P1 : mark.P2) <= taken) continue;
                    double loss = CurbLoss(area, 1, victim, taken, spent.GetValueOrDefault((3 - victim, area)));
                    if (loss >= least) continue;
                    least = loss;
                    chosen = area;
                }
                if (chosen == null) return;
                var key = (victim, chosen);
                spent[key] = spent.GetValueOrDefault(key) + 1;
                curbValue += victim == _seat ? -least : least;
            }

            void Sacrifice(StackBoard board, int player)
            {
                // The second chooser sees the first departure and any lost attachments.
                double Cost(StackCard subject)
                {
                    if (ProjectedKeyword(subject, board, "永恒")) return 0;
                    double swing = AttachmentRemovalValue(subject.Card) +
                        FollowingAttachments(new[] { subject.Card.Uid })
                            .Where(card => board.Cards.TryGetValue(card.Uid, out var child) && child.Departure == null)
                            .Sum(card => AttachmentDepartureValue(card, throughHost: true));
                    return player == _seat ? -swing : swing;
                }
                var choice = board.Cards.Values.Where(s => s.Departure == null &&
                        s.Card.ControllerId == player && MatchesStackAttachment(s.Card))
                    .OrderBy(Cost).ThenBy(s => s.Card.Uid, StringComparer.Ordinal).FirstOrDefault();
                if (choice == null || ProjectedKeyword(choice, board, "永恒")) return;
                DepartStackCard(board, choice.Card.Uid, ActionVerb.SacrificeChoice);
                RecheckProjectedDeaths(board);
            }

            void Apply(StackBoard board, ResourceStep step, int actor)
            {
                if ((step & ResourceStep.SacrificeAttachments) != 0)
                {
                    int first = _snapshot.FirstPlayerId == 2 ? 2 : 1;
                    Sacrifice(board, first);
                    Sacrifice(board, 3 - first);
                }
                if ((step & ResourceStep.CurbOpponent) != 0 && actor is 1 or 2) Curb(3 - actor);
            }

            var end = ProjectStack(
                beforeResolution: board => Apply(board, opener, _seat),
                onLiveEntry: (board, entry) => Apply(board, ResourceEffect(entry),
                    entry.ControllerId > 0 ? entry.ControllerId : entry.OwnerId));
            return curbValue + end.Cards.Values.Where(s => s.Departure != null && MatchesStackAttachment(s.Card))
                .Sum(s => AttachmentDepartureValue(s.Card, throughHost: s.Card.AttachedToUid is { } host &&
                    end.Cards.GetValueOrDefault(host)?.Departure != null));
        }
    }
}
