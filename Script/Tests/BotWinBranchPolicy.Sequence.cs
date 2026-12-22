using System;
using System.Collections.Generic;
using System.Linq;
using Script.Net;
using Script.Net.Godot;
using static CombatManager;
using static Script.Net.Godot.BotBrain;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal string SequenceArea(string id)
        {
            var (mine,enemy)=ClaimMarks(id);
            return $"{AreaSlot(id)}|{Prize(id).Score}|{Math.Sign(mine-enemy)}|{HostileBodies(id)>0}|{IsWinningClaim(id,3-_seat)}";
        }

        internal bool SequenceDue(string area, CombatType type) => BeforeLocalContest(area,type);
    }
}

namespace Script.Tests
{
    internal sealed partial class BotWinBranchPolicy
    {
        private string _sequenceUid;
        private int _sequenceTurn;
        private readonly List<string> _steps=new();

        private PlannedAction ContinueSequence(GameSnapshot s,int seat,PlannedAction normal,
            IReadOnlyList<(PlannedAction Action,double Score)> offers)
        {
            var id=_sequenceUid;
            var trial=_input.Trial;
            var body=s.Zones.FirstOrDefault(c=>c.Uid==id && !c.IsHidden && c.ControllerId==seat && c.IsCovert);
            PlannedAction Step(string reason,PlannedAction move,bool stop=false)
            {
                _steps.Add($"{s.TurnCount}/{s.CurrentPhase}/{s.CombatAreaNo}/{reason}/{move.Kind}");
                if (stop) _sequenceUid=null;
                return move;
            }
            if (s.TurnCount!=_sequenceTurn || body?.ZoneDetailId==null)
                return Step("expired",normal,true);
            if (s.PendingInput!=null || s.PriorityPlayerId!=seat || s.ActionWindowLocked) return normal;
            var tactics=new BotTactics(s,seat);
            bool flipping=normal.Kind==Kind.RevealCovert && normal.Args?.FirstOrDefault()==id;
            if (tactics.HasPendingEnemyTarget(id) || tactics.ClaimEmergency())
                return Step("danger",normal,true);
            var pass=offers.FirstOrDefault(o=>o.Action.Kind==Kind.Pass).Action;
            var reveal=offers.FirstOrDefault(o=>o.Action.Kind==Kind.RevealCovert &&
                Simple(o.Action) && o.Action.Args?.FirstOrDefault()==id).Action;
            if (pass.Key==null) return flipping ? Step("no-pass",normal,true) : normal;
            if (s.Stack.Count!=0)
            {
                if (!flipping) return normal;
                if (trial=="instant" || s.Stack.Any(e=>e.FaceDown || e.PlayFaceDown ||
                    e.WonAreaUid==body.ZoneDetailId || e.Targets?.Any(t=>t.CardUid==id ||
                    t.AreaUid==body.ZoneDetailId)==true)) return Step("response",normal,true);
                return Step("stack-wait",pass);
            }
            var stage=tactics.RevealDeadline(body);
            var area=body.ZoneDetailId;
            bool eye=tactics.SequenceDue(area,CombatType.Investigation);
            bool battle=tactics.SequenceDue(area,CombatType.Strength);
            bool power=tactics.SequenceDue(area,CombatType.Power);
            bool due=trial switch
            {
                "instant"=>true,
                "eye"=>eye,
                "battle"=>battle,
                "adapt"=>stage is "eye" or "battle" || power && flipping && stage!="hide",
                _=>false
            };
            // Never pre-empt a targeted answer, even if this consumes the reserve.
            bool response=normal.Kind==Kind.PlayCard && normal.Args is {Length:>=3};
            if (response) return Step("answer",normal);
            if (due && reveal.Key!=null && (trial=="instant" || stage!="hide"))
                return Step("reveal",reveal,true);
            if (flipping) return Step("wait",pass);
            if (trial=="hold" || s.CurrentPhase>8 || normal.Kind is Kind.Pass or Kind.EstablishAsset ||
                s.View.BasicPaidRevealQuotes?.TryGetValue(id,out int price)!=true) return normal;
            var player=s.Players.Single(x=>x.PlayerId==seat);
            var uid=normal.Args?.FirstOrDefault();
            if (uid==null) return normal;
            int? fee=normal.Kind switch
            {
                Kind.PlayCard=>s.View.PlayTargets?.Find(x=>x.SourceUid==uid)?.MinimumPlayMana,
                Kind.DeployCovert=>s.View.DeployCosts?.GetValueOrDefault(normal.Args[1],1) ?? 1,
                Kind.RevealCovert=>s.View.BasicPaidRevealQuotes?.GetValueOrDefault(uid),
                Kind.ActivateAbility=>s.View.ActivationAbilities?.Find(x=>x.SourceUid==uid &&
                    x.EffectId==normal.Args.ElementAtOrDefault(1))?.ManaPayment,
                _=>null
            };
            if (fee>0 && player.AvailableMana-Math.Max(fee.Value,player.TemporaryMana)<price &&
                player.AvailableMana>=price && (trial!="adapt" || stage!="release"))
                return Step("reserve",pass);
            return normal;
        }
    }
}
