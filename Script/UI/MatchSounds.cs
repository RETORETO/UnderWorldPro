using System;
using System.Collections.Generic;
using Script.Enums;
using Script.Net;

namespace Script.UI
{
    // Operate only on the viewer's projected state. The queue supplies the last displayed
    // snapshot, so switching seats and reconnecting both establish a silent baseline.
    internal sealed class MatchSounds
    {
        private readonly Dictionary<int, ZoneCardRef> _previous = new();

        internal void Apply(GameSnapshot before, GameSnapshot after, int seat, Action<string> play)
        {
            if (before == null || after == null || before.PublicHistoryMatchId != after.PublicHistoryMatchId
                || after.Players.Exists(p => p.IsGameOver)) return;

            long last = before.PublicHistory is { Count: > 0 } h ? h[^1].Seq : 0;
            string action = null, result = null;
            bool resolved = false, shuffled = false;
            if (after.PublicHistory != null)
            foreach (var e in after.PublicHistory)
            {
                if (e.Seq <= last) continue;
                switch (e.Kind)
                {
                    case PublicHistoryKind.Mulligan: shuffled = true; break;
                    case PublicHistoryKind.Play: action = "card_play"; break;
                    case PublicHistoryKind.PlayPlan: action = "plan_play"; break;
                    case PublicHistoryKind.DeployCovert: action = "covert_set"; break;
                    case PublicHistoryKind.AdvancePlan: action = "plan_advance"; break;
                    case PublicHistoryKind.EstablishAsset: action = "asset_build"; break;
                    case PublicHistoryKind.TapForMana: action = "asset_tap"; break;
                    case PublicHistoryKind.Activate:
                    case PublicHistoryKind.Trigger: action ??= "stack_add"; break;
                    case PublicHistoryKind.Terminated: result = "stack_stop"; break;
                    case PublicHistoryKind.Score:
                        result = e.Seat == seat ? "area_score" : "area_score_opponent";
                        break;
                    case PublicHistoryKind.Resolved:
                        resolved |= e.Outcome == PublicHistoryOutcome.Succeeded;
                        break;
                }
            }

            if (after.TurnCount > before.TurnCount) play("turn_start");
            if (shuffled) play("card_shuffle");
            if (action != null) play(action);

            // StableId survives hidden zone transitions. Never infer a face from a hidden UID.
            _previous.Clear();
            foreach (var c in before.Zones)
                if (c.StableId > 0) _previous[c.StableId] = c;
            bool draw = false, discard = false, damage = false, death = false, reveal = false;
            bool attach = false, seal = false;
            foreach (var c in after.Zones)
            {
                if (!_previous.TryGetValue(c.StableId, out var old)) continue;
                draw |= old.Zone == CardZone.Deck && c.Zone == CardZone.Hand;
                discard |= old.Zone == CardZone.Hand && c.Zone == CardZone.Graveyard;
                death |= old.Zone is CardZone.AreaZone or CardZone.AttachedZone && c.Zone == CardZone.Graveyard;
                reveal |= old.IsCovert && !c.IsCovert && c.Zone == CardZone.AreaZone;
                damage |= !c.IsHidden && c.Damage > old.Damage;
                attach |= !old.IsAttached && c.IsAttached && !c.IsPlanFaceDown;
                seal |= !old.IsSeal && c.IsSeal;
            }
            _previous.Clear();
            bool gain = false;
            foreach (var mark in after.AreaMarks)
            {
                var prior = before.AreaMarks.Find(m => m.AreaUid == mark.AreaUid);
                if (mark.P1 > (prior?.P1 ?? 0) || mark.P2 > (prior?.P2 ?? 0)) gain = true;
            }
            bool replaced = before.AreaCards.Count > 0 &&
                after.AreaCards.Exists(c => !before.AreaCards.Exists(old => old.Uid == c.Uid));

            // One outcome per batch, prioritising the actual effect over a generic stack pop.
            result ??= reveal ? "covert_reveal" : death ? "card_death" : damage ? "damage_apply"
                : gain ? "influence_gain" : seal ? "card_seal" : attach ? "card_attach"
                : discard ? "card_discard" : draw && !shuffled ? "card_draw"
                : resolved && action == null && !replaced ? "stack_resolve" : null;
            if (result != null) play(result);
            if (replaced) play("area_replace");
        }
    }
}
