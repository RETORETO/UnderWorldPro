using System;
using System.Linq;
using System.Collections.Generic;
using Script.Net;
using Script.Net.Godot;
using Script.Enums;
using static Script.Net.Godot.BotBrain;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Tests
{
    internal sealed partial class BotWinBranchPolicy
    {
        private const string MarkAbility = "MSLC04_2_TapMonkThenMark";
        private int? _deferredIndex;
        private static bool IsMark(PlannedAction a) => a.Kind == Kind.ActivateAbility &&
            a.Args is { Length: 2 } && a.Args[1] == MarkAbility && Simple(a);
        private static bool MainWindow(GameSnapshot s, int seat) =>
            s.PendingInput == null && !s.ActionWindowLocked && s.PriorityPlayerId == seat &&
            s.Stack.Count == 0 && s.CurrentPhase == (int)(s.FirstPlayerId == seat
                ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
        private static string MarkContext(GameSnapshot s, int seat, PlannedAction normal,
            IReadOnlyList<(PlannedAction Action, double Score)> offers, bool guard)
        {
            if (!MainWindow(s, seat) || IsMark(normal)) return null;
            var me = s.Players.Single(x => x.PlayerId == seat);
            var they = s.Players.Single(x => x.PlayerId != seat);
            double mark = new BotTactics(s, seat, "white-anglican").BestAnglicanMonk();
            if (guard)
            {
                if (normal.Kind is not (Kind.EstablishAsset or Kind.Pass) || mark <= 0 || me.AvailableMana < 3)
                    return null;
                // Keep a legal Angel plan and its cost reductions intact; no hidden deck information.
                if (s.Zones.Any(c => !c.IsHidden && c.ControllerId == seat && c.TemplateUid != null &&
                    BotTactics.IsCard(c,"JC081") && c.Zone is CardZone.Hand or CardZone.AreaZone &&
                    (c.Zone == CardZone.Hand || c.IsCovert))) return null;
                // A shield in hand plus a legal scored response is not displaced for first-mark exploration.
                if (me.AvailableMana < 4 && offers.Any(o => o.Action.Kind == Kind.PlayCard && o.Score > 0 &&
                    o.Action.Args is { Length: > 0 } && s.Zones.Any(c => c.Uid == o.Action.Args[0] &&
                    c.Zone == CardZone.Hand && BotTactics.IsCard(c, "JC078")))) return null;
            }
            return $"{normal.Kind}|{(mark >= 36 ? "high" : "low")}|{(me.AvailableMana >= 6 ? "spare" : "tight")}|{(s.TurnCount <= 3 ? "early" : "late")}|{(they.ScoreTotal >= they.VictoryThreshold - 2 ? "race" : "normal")}";
        }

        private PlannedAction MarkSelect(GameSnapshot s, int seat, PlannedAction normal,
            IReadOnlyList<(PlannedAction Action, double Score)> offers, Func<PlannedAction, bool, Packet> describe)
        {
            var mode = _input.Mode;
            var target = _input.Target;
            if (!MainWindow(s, seat) || _used) return normal;
            if (_deferredIndex != null && (s.TurnCount != target.Turn || s.CurrentPhase != target.Phase))
            {
                _used = true;
                return normal;
            }
            var candidates = offers.Select(o => o.Action).Where(IsMark).ToArray();
            if (candidates.Length == 0) return normal;
            var candidate = candidates[0];
            if (_deferredIndex != null)
            {
                if (_index() <= _deferredIndex) return normal;
                // Diagnostic: compare any still-legal delayed mark, even when the baseline is pessimistic.
                _rows.Add(describe(candidate, true) with { Family = "marker", Context = "delayed" });
                _used = true;
                return candidate;
            }
            if (IsMark(normal)) return normal;
            var context = MarkContext(s, seat, normal, offers, guard: target == null);
            if (context == null) return normal;
            if (target != null && _index() != target.Index) return normal;
            if (mode == "mark-policy" &&
                _input.Weights.GetValueOrDefault(context, _input.Weights.GetValueOrDefault(context.Split('|')[0])) <= 0)
                return normal;
            var packet = describe(candidate, false) with { Family = "marker", Context = context };
            if (target != null)
            {
                if (packet.State != target.State || packet.CandidateSet != target.CandidateSet ||
                    packet.Original != target.Original || packet.Pick != target.Pick ||
                    packet.Turn != target.Turn || packet.Phase != target.Phase) return normal;
                if (mode == "mark-late")
                {
                    if (normal.Kind != Kind.EstablishAsset) return normal;
                    _rows.Add(packet with { Context = "waited" });
                    _deferredIndex = _index();
                    return normal;
                }
            }
            if (mode == "mark-collect")
            {
                _rows.Add(packet);
                return normal;
            }
            _used = true;
            _rows.Add(packet with { Selected = true });
            return mode == "mark-same" ? normal : candidate;
        }
    }
}
