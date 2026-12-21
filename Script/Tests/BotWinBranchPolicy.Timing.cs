using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Script.Net;
using Script.Net.Godot;
using static Script.Net.Godot.BotBrain;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Tests
{
    internal sealed partial class BotWinBranchPolicy
    {
        private static bool TimingPair(PlannedAction original, PlannedAction other)
        {
            if (original.Kind == Kind.Pass)
                return other.Kind is Kind.ActivateAbility or Kind.RevealCovert or Kind.PlayCard;
            if (other.Kind == Kind.Pass)
                return original.Kind is Kind.ActivateAbility or Kind.RevealCovert or Kind.PlayCard;
            if (original.Kind == Kind.PlayCard && other.Kind == Kind.DeployCovert)
                return original.Args.Length == 2 && original.Args.SequenceEqual(other.Args);
            return original.Kind == Kind.RevealCovert && other.Kind == Kind.PlayCard;
        }

        private static string TimingInfo(GameSnapshot s, Dictionary<string, ZoneCardRef> cards,
            BotTactics tactics, PlannedAction original, PlannedAction other)
        {
            object Info(PlannedAction move)
            {
                string uid = move.Args?.FirstOrDefault();
                if (uid == null) return null;
                var body = cards.GetValueOrDefault(uid);
                var data = Template(move, cards);
                string effect = move.Kind == Kind.ActivateAbility ? move.Args.ElementAtOrDefault(1) : null;
                var ability = effect == null ? null : data?.EffectDataList?.FirstOrDefault(e => e.EffectId == effect);
                var quote = s.View.PlayTargets?.Find(p => p.SourceUid == uid);
                string target = move.Args.ElementAtOrDefault(2);
                int? cost = move.Kind switch
                {
                    Kind.ActivateAbility => s.View.ActivationAbilities?.Find(r =>
                        r.SourceUid == uid && r.EffectId == effect)?.ManaPayment ?? ability?.Cost,
                    Kind.RevealCovert => s.View.BasicPaidRevealQuotes?.TryGetValue(uid, out int price) == true ? price : null,
                    Kind.DeployCovert => s.View.DeployCosts?.GetValueOrDefault(move.Args[1], 1) ?? 1,
                    Kind.PlayCard => target != null && quote?.TargetCosts?.TryGetValue(target, out int exact) == true
                        ? exact : quote?.MinimumPlayMana ?? data?.Cost,
                    _ => null
                };
                return new
                {
                    cost,
                    fast = move.Kind == Kind.RevealCovert || (effect != null
                        ? ability?.ActivateWindow?.StartsWith("快速") == true
                        : move.Kind == Kind.PlayCard && data?.LimitToActionPhaseOnly != true &&
                            (s.View.QuickPlayUids?.Contains(uid) == true || data?.CanPlayAsResponse() == true)),
                    last = effect != null && tactics.LastUse(body),
                    targeted = tactics.HasPendingEnemyTarget(uid),
                    area = move.Kind == Kind.DeployCovert ? move.Args[1] :
                        (target == null ? null : cards.GetValueOrDefault(target)?.ZoneDetailId)
                        ?? body?.ZoneDetailId ?? move.Args.ElementAtOrDefault(1),
                    complex = data?.ExtraCost != null || ability?.CardCost != null || ability?.SacrificeCost != null ||
                        ability?.SacrificeManyCost != null
                };
            }
            return JsonSerializer.Serialize(new { original = Info(original), other = Info(other), skips = s.SkippedAreaContests });
        }
    }
}
