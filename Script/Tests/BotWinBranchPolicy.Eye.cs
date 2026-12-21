using System.Collections.Generic;
using System.Linq;
using Script.Net;
using Script.Net.Godot;
using static Script.Net.Godot.BotBrain;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Tests
{
    internal sealed partial class BotWinBranchPolicy
    {
        // Separate whole-policy experiment. Never mix these receipts with one-change rewards.
        private static PlannedAction EyePlan(GameSnapshot s, int seat, Dictionary<string, ZoneCardRef> cards,
            PlannedAction normal, IReadOnlyList<(PlannedAction Action, double Score)> offers,
            BotTactics tactics, string mode)
        {
            bool cover = mode != "timing-eye";
            bool stackWait = mode is "timing-stack" or "timing-safe";
            bool future = mode is "timing-future" or "timing-budget" or "timing-safe";
            bool budget = mode is "timing-budget" or "timing-safe";
            var player = s.Players.Single(p => p.PlayerId == seat);
            var pass = offers.FirstOrDefault(o => o.Action.Kind == Kind.Pass).Action;
            if (pass.Key == null) return normal;
            bool Is(ZoneCardRef c, string code) => c?.TemplateUid?.StartsWith(code + "_") == true;
            int Eye(ZoneCardRef c) => c.CurrentInvestigation +
                (c.ControllerId == s.FirstPlayerId ? c.CurrentFirstStrikeInvestigation : 0);
            bool Window(ZoneCardRef c, out bool due)
            {
                due = false;
                if (c == null || c.ControllerId != seat || c.IsCovert || c.IsTapped ||
                    c.ZoneDetailId == null || player.DrawEffectsBlocked ||
                    !int.TryParse(s.AreaCards.Find(a => a.Uid == c.ZoneDetailId)?.ZoneDetailId, out int slot)
                    || slot < 1 || ((s.SkippedAreaContests?.GetValueOrDefault(c.ZoneDetailId) ?? 0) & 1) != 0)
                    return false;
                int phase = s.CurrentPhase;
                if (phase > 8 || phase >= 6 && (s.CombatAreaNo >= slot || s.CombatAreaNo <= 0)) return false;
                due = slot == 1 ? phase == 5 : phase == 8 && s.CombatAreaNo == slot - 1;
                return true;
            }
            int Gap(ZoneCardRef c)
            {
                int gap = cards.Values.Where(z => z.Zone == Script.Enums.CardZone.AreaZone &&
                    z.ZoneDetailId == c.ZoneDetailId && !z.IsTapped && !z.IsCovert && z.ControllerId > 0)
                    .Sum(z => (z.ControllerId == seat ? 1 : -1) * Eye(z));
                return gap;
            }
            var source = normal.Args?.Length > 0 ? cards.GetValueOrDefault(normal.Args[0]) : null;
            bool shield = cover && normal.Kind == Kind.PlayCard && Is(source, "JC078") && normal.Args.Length == 3;
            bool decline = false;
            if (shield)
            {
                var target = cards.GetValueOrDefault(normal.Args[2]);
                if (target == null || target.ControllerId != seat || target.IsCovert) return normal;
                bool search = Is(target, "XG022") && tactics.HasShieldInLibrary(3);
                // A potential paid eye cannot be counted when the shield spends its last mana.
                bool potential = Is(target, "XQ029") && player.AvailableMana >= 2 && Window(target, out _)
                    && offers.Any(o => o.Action.Kind == Kind.ActivateAbility && o.Action.Args[0] == target.Uid);
                // Retain an already recommended shield for repeatable paid draw when
                // the public board is ahead. Never count a spent one-shot entry draw.
                bool renew = future && Is(target, "XQ029") && !target.PrintedEffectsSuppressed &&
                    !player.DrawEffectsBlocked && Gap(target) > 0 && s.Stack.Count == 0 &&
                    s.Zones.Any(c => c.ZoneOwnerId == seat && c.Zone == Script.Enums.CardZone.Deck);
                decline = Eye(target) <= 0 && !search && !potential && !renew;
            }
            // Restrict the trial to reviewed face-up plays with no immediate removal.
            // Never delay a contested stack, a triggered ability or a targeted threat.
            if (s.Stack.Count != 0)
            {
                var e = s.Stack[0];
                // Passing also gives up other responses to this play. Do not wait
                // through an available reveal, a pending draw or a graveyard race.
                if (mode == "timing-safe" &&
                    (offers.Any(o => o.Action.Kind == Kind.RevealCovert) ||
                     e.SourceTemplateUid?.StartsWith("LC013_") == true ||
                     normal.Args?.Length >= 3 && e.Targets?.Any(t => t.CardUid == normal.Args[2]) == true))
                    return decline ? pass : normal;
                if (!stackWait || s.Stack.Count != 1 || e.FaceDown || e.PlayFaceDown ||
                    e.EffectId != null || normal.Kind != Kind.ActivateAbility || !Is(source, "XQ029") ||
                    e.SourceTemplateUid?.Split('_')[0] is not ("LC013" or "JC079" or "XG022" or "XQ028" or
                        "XQ029" or "JZ047" or "JC076" or "LC011" or "XG036" or "JZ040" or "JZ032") ||
                    e.Targets?.Any(t => t.CardUid == source.Uid) == true)
                    return decline ? pass : normal;
            }
            if (player.AvailableMana < 1) return decline ? pass : normal;
            bool spendLast = budget && player.AvailableMana == 1 && player.TemporaryMana == 0 &&
                s.Stack.Count == 0 && (shield || normal.Kind == Kind.PlayCard && Is(source, "LC013") ||
                    normal.Kind == Kind.ActivateAbility && Is(source, "XQ029"));
            if (spendLast)
            {
                // Examine every eligible district before passing. A future tie must
                // not hide an investigation whose last useful window is now.
                bool reserve = false;
                foreach (var option in offers.OrderByDescending(o => o.Score))
                {
                    var a = option.Action;
                    if (a.Kind != Kind.ActivateAbility || !Simple(a)) continue;
                    var c = cards.GetValueOrDefault(a.Args[0]);
                    if (!Is(c, "XQ029") || !Window(c, out bool due) || Gap(c) != 0) continue;
                    if (due) return a;
                    reserve = true;
                }
                if (reserve && !tactics.LastUse(source) && !tactics.HasPendingEnemyTarget(source.Uid))
                    return pass;
            }
            if (normal.Kind == Kind.ActivateAbility && Is(source, "XQ029") &&
                player.AvailableMana > player.TemporaryMana && Window(source, out bool last)
                && !last && !tactics.LastUse(source) && !tactics.HasPendingEnemyTarget(source.Uid))
                return pass;
            if (normal.Kind == Kind.Pass || decline || shield && player.AvailableMana == 1)
            {
                foreach (var option in offers.OrderByDescending(o => o.Score))
                {
                    var a = option.Action;
                    if (a.Kind != Kind.ActivateAbility || !Simple(a)) continue;
                    var c = cards.GetValueOrDefault(a.Args[0]);
                    if (!Is(c,"XQ029") || !Window(c,out bool due) || Gap(c) != 0) continue;
                    if (due) return a;
                    if (shield && player.TemporaryMana == 0) return pass;
                }
            }
            return decline ? pass : normal;
        }
    }
}
