using System;
using System.Collections.Generic;
using System.Linq;
using Script.Enums;
using Script.Net;
using Script.Net.Godot;
using static CombatManager;
using static Script.Net.Godot.BotBrain;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal bool DenyDraw(ZoneCardRef body)
        {
            var area = body.ZoneDetailId;
            if (area == null || body.IsTapped || DrawBlocked(3-_seat) ||
                !Pending(area,CombatType.Investigation)) return false;
            int gap = Total(area,3-_seat,CombatType.Investigation) - Total(area,_seat,CombatType.Investigation);
            return gap>0 && gap==PrintedStat(Template(body),CombatType.Investigation,_snapshot.FirstPlayerId==_seat);
        }

        internal bool InvestigationDue(string area) => BeforeLocalContest(area,CombatType.Investigation);
    }
}

namespace Script.Tests
{
    internal sealed partial class BotWinBranchPolicy
    {
        private int _routeTurn;
        private string _routeUid;
        private PlannedAction BellRoute(GameSnapshot s, int seat, PlannedAction normal,
            IReadOnlyList<(PlannedAction Action, double Score)> offers, Dictionary<string,ZoneCardRef> cards,
            BotTactics tactics, Func<PlannedAction,bool,Packet> describe)
        {
            if (s.PriorityPlayerId!=seat || s.PendingInput!=null || s.ActionWindowLocked ||
                s.CurrentPhase is <3 or >8) return normal;
            var player=s.Players.Single(x=>x.PlayerId==seat);
            int mana=player.AvailableMana;
            bool Body(PlannedAction a) => Template(a,cards)?.UID?.Split('_')[0] is "JC044" or "JC045";
            PlannedAction Use(PlannedAction a,string why)
            {
                if (!Same(a,normal)) _rows.Add(describe(a,true) with { Family="route-"+why });
                return a;
            }
            int? Price(PlannedAction a)
            {
                if (a.Kind is Kind.Pass or Kind.EstablishAsset) return 0;
                if (a.Args?.FirstOrDefault() is not string id) return null;
                switch (a.Kind)
                {
                    case Kind.DeployCovert: return s.View.DeployCosts?.GetValueOrDefault(a.Args[1],1) ?? 1;
                    case Kind.RevealCovert: return s.View.BasicPaidRevealQuotes?.TryGetValue(id,out int cost)==true ? cost : null;
                    case Kind.PlayCard:
                        var quote=s.View.PlayTargets?.Find(x=>x.SourceUid==id);
                        return a.Args.ElementAtOrDefault(2) is string target &&
                            quote?.TargetCosts?.TryGetValue(target,out int actual)==true
                            ? actual : quote?.MinimumPlayMana ?? Template(a,cards)?.Cost;
                    case Kind.ActivateAbility:
                        string effect=a.Args[1];
                        var fee=s.View.ActivationAbilities?.Find(x=>x.SourceUid==id && x.EffectId==effect)?.ManaPayment;
                        if (fee!=null) return fee;
                        if (cards.GetValueOrDefault(id)?.TemplateUid is string template &&
                            Script.IO.CardTemplateLookup.ResolveByUid(template) is Script.Data.Cards.CouncilCardData council)
                            return council.ActivationOptions.SelectMany(o=>o.EffectDataList)
                                .FirstOrDefault(e=>e.EffectId==effect)?.Cost;
                        return Template(a,cards)?.EffectDataList?.FirstOrDefault(e=>e.EffectId==effect)?.Cost;
                    default: return null;
                }
            }
            bool Positive((PlannedAction Action,double Score) x) =>
                double.IsFinite(x.Score) && x.Score>0 && Simple(x.Action);
            var pass=offers.FirstOrDefault(x=>x.Action.Kind==Kind.Pass).Action;
            if (pass.Key==null) return normal;
            // Covert bodies take no ordinary damage. Never expose one into our own area burn.
            if (normal.Kind==Kind.RevealCovert && cards.TryGetValue(normal.Args[0],out var victim) &&
                victim.IsCovert && victim.ControllerId==seat && s.Stack.Any(e=> !e.FaceDown && !e.PlayFaceDown &&
                (e.ControllerId>0 ? e.ControllerId : e.OwnerId)==seat &&
                (e.Impact.HasFlag(StackImpact.Damage) || e.SourceTemplateUid?.StartsWith("JC047_")==true) &&
                e.Targets?.Any(t=>t.AreaUid==victim.ZoneDetailId)==true)) return Use(pass,"burn");

            if (_routeTurn!=s.TurnCount || _routeUid!=null && (!cards.TryGetValue(_routeUid,out var old) ||
                old.ControllerId!=seat || !old.IsCovert || old.Zone!=CardZone.AreaZone)) _routeUid=null;

            if (_routeUid==null && MainWindow(s,seat) && normal.Kind is Kind.PlayCard or Kind.DeployCovert &&
                normal.Args.Length==2 && Body(normal))
            {
                var body=Template(normal,cards);
                var deploy=offers.FirstOrDefault(x=>x.Action.Kind==Kind.DeployCovert &&
                    Simple(x.Action) && x.Action.Args.SequenceEqual(normal.Args)).Action;
                if (deploy.Key==null || Price(deploy) is not int surcharge ||
                    mana-Math.Max(surcharge,player.TemporaryMana)<body.Cost) return normal;
                if (normal.Kind==Kind.PlayCard)
                {
                    if (Price(normal)!=body.Cost || tactics.ClaimEmergency()) return normal;
                    int spare=mana-body.Cost;
                    // Preserve a full second play, including a second copy of the same character.
                    foreach (var x in offers.Where(Positive))
                    {
                        var a=x.Action;
                        if (a.Kind is Kind.EstablishAsset or Kind.Pass || a.Args[0]==normal.Args[0]) continue;
                        if (Price(a) is int next && next>spare-surcharge && next<=spare) return normal;
                    }
                    if (s.FirstPlayerId!=seat || spare<surcharge+1 ||
                        player.TemporaryMana>0 || (s.PassedSeatsMask & (1<<(2-seat)))!=0) return normal;
                    if (_input.Mode=="timing-chain")
                    {
                        // Compare the extra deployment cost with real, distinct continuations.
                        // Keep the baseline planner in charge after each accepted action.
                        var assets=offers.Where(x=>x.Action.Kind==Kind.EstablishAsset &&
                                Simple(x.Action) && double.IsFinite(x.Score))
                            .Select(x=>x.Action.Args[0]).Where(id=>id!=normal.Args[0]).ToHashSet();
                        bool follow=false, secondCovert=false;
                        foreach (var x in offers)
                        {
                            var a=x.Action;
                            if (a.Kind is not (Kind.PlayCard or Kind.DeployCovert) || !Simple(a) ||
                                a.Args[0]==normal.Args[0] || Price(a) is not int cost ||
                                Template(a,cards) is not { } next ||
                                !next.CategoryFlag.HasFlag(CardCategory.Character)) continue;
                            if (a.Kind==Kind.DeployCovert)
                            {
                                // Deploying the first character also consumes this turn's covert slot.
                                if (cost<=spare && player.DeployCovertCount==1) secondCovert=true;
                                continue;
                            }
                            if (Positive(x) && cost==spare+1 && cost>spare+1-surcharge &&
                                assets.Any(id=>id!=a.Args[0] && !a.Args.Skip(1).Contains(id)))
                                follow=true;
                        }
                        // The opponent chooses which district loses a mark.
                        double curb=body.UID.StartsWith("JC044_",StringComparison.Ordinal)
                            ? s.AreaMarks.Where(m=>m!=null && (seat==1 ? m.P2 : m.P1)>0)
                                .Select(m=>tactics.CurbLoss(m.AreaUid,1,3-seat)).DefaultIfEmpty(0).Min()
                            : 0;
                        if (follow || curb>2 || curb>0 && secondCovert)
                        {
                            _rows.Add(describe(deploy,false) with
                                {Family=follow ? "chain-follow" : curb>2 ? "chain-claim" : "chain-curb"});
                            return normal;
                        }
                    }
                }
                _routeUid=normal.Args[0];
                _routeTurn=s.TurnCount;
                return Use(deploy,"deploy");
            }

            // The draw denial and burn checks also apply to previously hidden bodies.
            if (_routeUid==null && normal.Kind==Kind.Pass && s.Stack.Count==0 && s.CurrentPhase>=5)
            {
                foreach (var entry in offers)
                {
                    var a=entry.Action;
                    if (a.Kind!=Kind.RevealCovert || !Simple(a) || !Body(a) ||
                        !cards.TryGetValue(a.Args[0],out var subject) || !subject.IsCovert ||
                        subject.ControllerId!=seat || !tactics.DenyDraw(subject) ||
                        !tactics.InvestigationDue(subject.ZoneDetailId) || tactics.RevealDeadline(subject)=="hide") continue;
                    return Use(a,"deny");
                }
            }
            if (_routeUid==null) return normal;
            var c=cards[_routeUid];
            var flip=offers.FirstOrDefault(x=>x.Action.Kind==Kind.RevealCovert && Simple(x.Action) &&
                x.Action.Args.FirstOrDefault()==_routeUid).Action;
            if (flip.Key==null || Price(flip) is not int reserve || reserve>mana) return normal;
            bool revealing=Same(normal,flip);
            if (tactics.HasPendingEnemyTarget(_routeUid)) return normal;
            if (s.Stack.Count!=0)
            {
                if (normal.Kind!=Kind.RevealCovert || !cards.TryGetValue(normal.Args[0],out var proposed) ||
                    tactics.HasPendingEnemyTarget(proposed.Uid) || s.Stack.Any(e=>e.FaceDown || e.PlayFaceDown ||
                    e.WonAreaUid==proposed.ZoneDetailId || e.Targets?.Any(t=>t.CardUid==proposed.Uid ||
                        t.AreaUid==proposed.ZoneDetailId && (e.ControllerId>0 ? e.ControllerId : e.OwnerId)!=seat)==true))
                    return normal;
                if (revealing) return s.CurrentPhase<=4 ? Use(pass,"stack") : normal;
                if (Body(normal) && Price(normal) is int altCost && mana-altCost<reserve &&
                    tactics.RevealDeadline(proposed) is not ("eye" or "battle") &&
                    !(tactics.DenyDraw(proposed) && tactics.InvestigationDue(proposed.ZoneDetailId)))
                    return Use(pass,"other-stack");
                return normal;
            }
            string stage=tactics.RevealDeadline(c);
            if (stage=="hide") return revealing ? Use(pass,"finish") : normal;
            bool deny=tactics.DenyDraw(c);
            if (s.CurrentPhase>=5)
            {
                if (stage=="eye" || deny && tactics.InvestigationDue(c.ZoneDetailId))
                    return Use(flip,deny ? "deny" : "eye");
                if (stage=="battle") return Use(flip,"battle");
                if (stage=="release" && !deny) return normal;
                if (!revealing && normal.Kind==Kind.RevealCovert &&
                    cards.TryGetValue(normal.Args[0],out var rival) &&
                    (tactics.RevealDeadline(rival) is "eye" or "battle" ||
                     tactics.DenyDraw(rival) && tactics.InvestigationDue(rival.ZoneDetailId))) return normal;
            }
            if (normal.Kind is Kind.Pass or Kind.EstablishAsset || tactics.ClaimEmergency()) return normal;
            if (!revealing && normal.Kind==Kind.PlayCard && Template(normal,cards)?.UID?.Split('_')[0]
                is "JC091" or "JC089" or "JC050" or "JC047" or "JC052" or "JC094") return normal;
            bool Fits(PlannedAction a) => Price(a) is int paid && paid>=0 &&
                (paid==0 || mana-Math.Max(paid,player.TemporaryMana)>=reserve);
            if (!revealing && (Fits(normal) || Price(normal)==null)) return normal;
            // Re-rank approved scored actions only. Unknown or complex payments cannot be substitutes.
            var compatible=offers.Where(Positive).Where(x=>x.Action.Kind!=Kind.Pass &&
                x.Action.Args[0]!=_routeUid && Fits(x.Action))
                .OrderByDescending(x=>x.Score).Select(x=>x.Action).FirstOrDefault();
            if (compatible.Key!=null) return Use(compatible,compatible.Kind==Kind.EstablishAsset ? "asset" : "alternative");
            // Avoid ending a development window merely to save the price of a reveal.
            if (MainWindow(s,seat))
            {
                var asset=offers.Where(x=>x.Action.Kind==Kind.EstablishAsset &&
                    Simple(x.Action) && double.IsFinite(x.Score)).OrderByDescending(x=>x.Score).FirstOrDefault();
                if (asset.Action.Key!=null && asset.Score>=0) return Use(asset.Action,"asset");
            }
            return Use(pass,revealing ? "delay" : "hold");
        }
    }
}
