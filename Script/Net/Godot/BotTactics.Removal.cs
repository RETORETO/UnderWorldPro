using System.Collections.Generic;
using Script.Data.Effects;
using static TurnManager.TurnPhase;
using Script.Enums;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private static bool SingleRemoval(EffectData effect) =>
            effect?.Modes is not { Count: > 0 } && effect?.Actions is [ { } action ] && SimpleSpiritAction(action) &&
            (action.Verb is ActionVerb.Bounce or ActionVerb.Destroy or ActionVerb.ShuffleIntoDeck or
                ActionVerb.PutCardOnDeckTop || action.Verb == ActionVerb.MoveToZone && action.Args?.Contains("牌库底") == true);

        // There is one shared PreCombat window. Wait for that legal view rather
        // than storing a target through the opponent's remaining action step.
        internal bool DelayGate(ZoneCardRef source, string uid)
        {
            if (!IsCard(source, "JC006") || _phase is not (StartReset or StartPrepare or StartDraw or
                ActionFirst or ActionSecond) || Find(uid) is not { } target ||
                target.ControllerId != 3 - _seat || !Character(target)) return false;

            // Only break timing for a real refill. Include the spell itself
            // in current hand size and reserve the next wheel's trigger draws.
            int draws = SilverDraws;
            return draws == 0 || SpellHandSize > 4 || LibraryBudget() < 2 * draws ||
                SpellHandSize - 1 + draws > (_player?.HandLimit ?? 7);
        }

        // For a board forecast respect invalid targets and intervening counters.
        // Character shuffle / deck-bottom spells have no BoardChange in the view.
        internal bool RedundantRemoval(string uid, EffectData effect)
        {
            if (uid == null || _stack.Length == 0 || !SingleRemoval(effect) ||
                Find(uid) is not { IsHidden: false, IsCovert: false } body || body.ControllerId != 3 - _seat)
                return false;
            var board = ProjectedStack;
            foreach (var e in _stack)
            {
                if (e.FaceDown || (e.ControllerId > 0 ? e.ControllerId : e.OwnerId) != _seat ||
                    board.Skipped.Contains(e)) continue;
                var change = e.BoardSteps is [ { } step ] ? step.Change : e.BoardChange;
                if (change != null)
                {
                    if (!change.AlreadyInvalid && change.CardUid == uid &&
                        board.Cards.GetValueOrDefault(uid)?.Departure != null &&
                        change.Verb is ActionVerb.Bounce or ActionVerb.Destroy or ActionVerb.ShuffleIntoDeck or
                            ActionVerb.MoveToZone or ActionVerb.PutCardOnDeckTop) return true;
                    continue;
                }
                if (e.IsCard && AimsAt(e, uid) && e.SourceTemplateUid?.Split('_')[0] is "BQ073" or "XG003")
                    return true;
            }
            return false;
        }
    }
}
