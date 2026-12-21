using System;
using System.Collections.Generic;
using System.Linq;
using Script.Net;
using Script.Net.Godot;
using static Script.Net.Godot.BotBrain;
using static CombatManager;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        // Offline only. The selected body has no on-entry choice or additional cost.
        internal string RevealDeadline(ZoneCardRef c)
        {
            string area = c.ZoneDetailId;
            if (string.IsNullOrEmpty(area) || c.IsTapped || HasPendingEnemyTarget(c.Uid)) return "release";
            int foe = 3 - _seat;
            var body = Template(c);
            bool first = _snapshot.FirstPlayerId == _seat;
            int Gap(CombatType t) => Total(area, _seat, t) - Total(area, foe, t);
            bool Swing(CombatType t)
            {
                int gap = Gap(t);
                return gap <= 0 && gap + PrintedStat(body,t,first) > 0;
            }
            bool eye = Pending(area, CombatType.Investigation) && Swing(CombatType.Investigation) &&
                !DrawBlocked(_seat) && _cards.Count(z => z.ZoneOwnerId == _seat && z.Zone == Script.Enums.CardZone.Deck)>1;
            bool blade = Pending(area, CombatType.Strength) && Swing(CombatType.Strength) &&
                _field[area].Any(z => z.ControllerId == foe && !z.IsTapped && Character(z) &&
                    !PreventsDamage(z) && !HasBattleImmunity(z));
            int change = PrintedStat(body,CombatType.Power,first) - Stat(c,CombatType.Power);
            var (mine,theirs) = ClaimMarks(area);
            int gap = Gap(CombatType.Power);
            if (Pending(area,CombatType.Power) && change<0 &&
                ((IsWinningClaim(area,_seat) && Claimable(area,mine+Math.Max(0,gap),theirs) &&
                  !Claimable(area,mine+Math.Max(0,gap+change),theirs)) ||
                 (IsWinningClaim(area,foe) && Claimable(area,theirs+Math.Max(0,-gap-change),mine) &&
                  !Claimable(area,theirs+Math.Max(0,-gap),mine)))) return "hide";
            if (eye && BeforeLocalContest(area,CombatType.Investigation)) return "eye";
            if (blade && BeforeLocalContest(area,CombatType.Strength)) return "battle";
            if (eye || blade || _snapshot.CurrentPhase <= 4 && first && _player.PlayerId == _seat &&
                (_snapshot.PassedSeatsMask & (1 << (foe-1))) == 0) return "wait";
            return "release";
        }

        internal bool ClaimEmergency() => _snapshot.AreaCards.Any(a => a?.Uid != null &&
            ProjectedClaimant(a.Uid) == 3-_seat && IsWinningClaim(a.Uid,3-_seat));
    }
}

namespace Script.Tests
{
    internal sealed partial class BotWinBranchPolicy
    {
        private string _reserved;
        private bool _postponedFlip;
        private PlannedAction ContinueReserve(GameSnapshot s, int seat, PlannedAction normal,
            IReadOnlyList<(PlannedAction Action, double Score)> offers,
            Dictionary<string,ZoneCardRef> cards, BotTactics tactics, Func<PlannedAction,bool,Packet> describe)
        {
            if (s.TurnCount != _input.Target.Turn || s.CurrentPhase > 8 ||
                !cards.TryGetValue(_reserved,out var c) || !c.IsCovert || c.ControllerId!=seat)
            {
                _used = true;
                return normal;
            }
            bool lastCard = _input.Mode == "timing-last-card";
            if (s.PendingInput!=null || s.PriorityPlayerId!=seat || s.ActionWindowLocked) return normal;
            // Timing ablation. Both lines have already paid for the same covert.
            // Change only its reveal, with no veto on intervening spending or responses.
            if (_input.Mode=="timing-flip-only")
            {
                bool early = s.CurrentPhase is 3 or 4;
                bool selected = normal.Kind==Kind.RevealCovert && normal.Args?.FirstOrDefault()==_reserved;
                if (early && !selected || !early && (!_postponedFlip || s.CurrentPhase!=5 ||
                    normal.Kind!=Kind.Pass || s.Stack.Count!=0)) return normal;
                var replacement = offers.FirstOrDefault(o => Simple(o.Action) && (early
                    ? o.Action.Kind==Kind.Pass
                    : o.Action.Kind==Kind.RevealCovert && o.Action.Args?.FirstOrDefault()==_reserved)).Action;
                if (replacement.Key==null) return normal;
                _postponedFlip = early;
                _rows.Add(describe(replacement,true) with {Family=early ? "reserve-wait" : "reserve-flip"});
                return replacement;
            }
            // Only suppress a premature flip. Retain other response choices and
            // never infer an unknown stack entry or defer past a direct threat.
            if (s.Stack.Count!=0 && (!lastCard || s.CurrentPhase>4 || normal.Kind!=Kind.RevealCovert ||
                normal.Args?.FirstOrDefault()!=_reserved || tactics.HasPendingEnemyTarget(_reserved) ||
                s.Stack.Any(e => e.FaceDown || e.PlayFaceDown || e.WonAreaUid==c.ZoneDetailId ||
                    e.Targets?.Any(t=>t.CardUid==_reserved || t.AreaUid==c.ZoneDetailId)==true))) return normal;
            var reveal = offers.FirstOrDefault(x => x.Action.Kind==Kind.RevealCovert &&
                x.Action.Args?.FirstOrDefault()==_reserved && Simple(x.Action)).Action;
            if (reveal.Key==null || s.View.BasicPaidRevealQuotes?.TryGetValue(_reserved,out int price)!=true)
                return normal;
            var pass = offers.FirstOrDefault(x => x.Action.Kind==Kind.Pass).Action;
            if (pass.Key==null) return normal;
            PlannedAction Pick(PlannedAction a,string reason)
            {
                if (!Same(normal,a)) _rows.Add(describe(a,true) with {Family="reserve-"+reason});
                return a;
            }
            // In the last-card cohort keep the reveal option through deployment.
            // Do not interrupt responses to enemy spells or an imminent opposing win.
            if (lastCard && s.CurrentPhase<=4 && !tactics.ClaimEmergency())
            {
                if (Same(normal,reveal)) return Pick(pass,"last-delay");
                if (normal.Kind==Kind.ActivateAbility && normal.Args is { Length: >= 2 } args &&
                    cards.TryGetValue(args[0],out var source) && source.TemplateUid != null &&
                    Script.IO.CardTemplateLookup.ResolveByUid(source.TemplateUid) is Script.Data.Cards.CouncilCardData council)
                {
                    var effect = council.ActivationOptions.SelectMany(o=>o.EffectDataList)
                        .FirstOrDefault(e=>e.EffectId==args[1]);
                    var fee = s.View.ActivationAbilities?.Find(a=>a.SourceUid==args[0] &&
                        a.EffectId==args[1])?.ManaPayment ?? effect?.Cost;
                    if (fee>0 && s.Players.Single(x=>x.PlayerId==seat).AvailableMana-price<fee)
                        return Pick(pass,"last-council");
                }
            }
            var stage = tactics.RevealDeadline(c);
            if (stage=="release") return normal;
            if (stage=="hide") return Same(normal,reveal) ? Pick(pass,"hide") : normal;
            if (stage is "eye" or "battle") return Pick(reveal,stage);
            if (Same(normal,reveal)) return Pick(pass,"delay");
            if (normal.Kind is Kind.Pass or Kind.EstablishAsset || tactics.ClaimEmergency()) return normal;
            var id = normal.Args?.FirstOrDefault();
            if (id==null) return normal;
            // Keep tactical removal and stack responses available even if they break the plan.
            if (normal.Kind==Kind.PlayCard && Template(normal,cards)?.UID?.Split('_')[0]
                is "JC091" or "JC089" or "JC050" or "JC047" or "JC052" or "JC094") return normal;
            int? cost = normal.Kind switch
            {
                Kind.PlayCard => s.View.PlayTargets?.Find(q=>q.SourceUid==id)?.MinimumPlayMana ?? Template(normal,cards)?.Cost,
                Kind.ActivateAbility => s.View.ActivationAbilities?.Find(q=>q.SourceUid==id &&
                    q.EffectId==normal.Args.ElementAtOrDefault(1))?.ManaPayment,
                Kind.RevealCovert => s.View.BasicPaidRevealQuotes?.GetValueOrDefault(id),
                Kind.DeployCovert => s.View.DeployCosts?.GetValueOrDefault(normal.Args[1],1) ?? 1,
                _ => null
            };
            var player=s.Players.Single(x=>x.PlayerId==seat);
            return cost>0 && player.AvailableMana-Math.Max(player.TemporaryMana,cost.Value)<price
                ? Pick(pass,"fund") : normal;
        }
    }
}
