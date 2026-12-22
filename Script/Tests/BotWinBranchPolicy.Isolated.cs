using System;
using System.Linq;
using System.Collections.Generic;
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
        internal string TrainingArea(string id)
        {
            int Gap(CombatType t) => Math.Sign(Total(id,_seat,t)-Total(id,3-_seat,t));
            return $"{Gap(CombatType.Investigation)},{Gap(CombatType.Strength)},{Gap(CombatType.Power)},{DecisiveStar(id)}";
        }
    }
}

namespace Script.Tests
{
    internal sealed partial class BotWinBranchPolicy
    {
        // Stop at the first eligible proposal even when the frozen policy abstains.
        private PlannedAction Isolated(GameSnapshot s, int seat, PlannedAction normal,
            IEnumerable<(PlannedAction Action,double Score)> offers, Dictionary<string,ZoneCardRef> cards,
            Func<PlannedAction,bool,Packet> describe, out string context, out string axis)
        {
            context = axis = null;
            bool contest = s.CombatAreaNo > 0 || s.CurrentPhase is >=5 and <=8;
            if (s.TurnCount < _input.StartTurn || (_input.ContestOnly && !contest)) return normal;
            var own = s.Players.Single(x => x.PlayerId == seat);
            var foe = s.Players.Single(x => x.PlayerId != seat);
            var tactics = new BotTactics(s,seat);
            bool Body(PlannedAction a) => a.Kind is Kind.PlayCard or Kind.DeployCovert &&
                a.Args is {Length:2} && s.AreaCards.Any(x=>x.Uid==a.Args[1]) &&
                cards.TryGetValue(a.Args[0],out var card) && card.ZoneOwnerId==seat && card.Zone==CardZone.Hand &&
                Template(a,cards) is {ExtraCost:null} && Template(a,cards).CategoryFlag.HasFlag(CardCategory.Character);
            bool body = Body(normal);
            string Compare(PlannedAction a)
            {
                if (body && Body(a))
                {
                    bool sameCard = normal.Args[0]==a.Args[0], sameArea = normal.Args[1]==a.Args[1];
                    if (a.Kind!=normal.Kind)
                    {
                        if (!sameCard || !sameArea || !MainWindow(s,seat)) return null;
                        int price = s.View.DeployCosts?.GetValueOrDefault(a.Args[1],1) ?? 1;
                        if (own.AvailableMana < price + Template(a,cards).Cost) return null;
                        return normal.Kind==Kind.PlayCard ? "hide" : "direct";
                    }
                    if (sameCard && !sameArea) return "area";
                    if (!sameCard && sameArea && Template(normal,cards).UID!=Template(a,cards).UID &&
                        Template(normal,cards).Cost==Template(a,cards).Cost) return "body";
                }
                if (_input.Rotation%5==0 && normal.Kind==Kind.EstablishAsset && a.Kind==normal.Kind &&
                    normal.Args is {Length:1} && a.Args is {Length:1} &&
                    Template(a,cards)?.UID!=Template(normal,cards)?.UID) return "asset";
                if (a.Kind!=Kind.Pass || s.Stack.Count!=0 || (!contest && !MainWindow(s,seat))) return null;
                if (normal.Kind==Kind.RevealCovert) return "waitReveal";
                if (normal.Kind==Kind.ActivateAbility && normal.Args is {Length:>=2} &&
                    cards.TryGetValue(normal.Args[0],out var src) && !tactics.LastUse(src) &&
                    Template(normal,cards)?.EffectDataList?.Any(e=>e.EffectId==normal.Args[1] &&
                    e.ActivateWindow?.StartsWith("快速")==true)==true) return "waitAbility";
                if (normal.Kind==Kind.PlayCard && !body && normal.Args is {Length:>0} &&
                    (s.View.QuickPlayUids?.Contains(normal.Args[0])==true || _input.Trial!=null &&
                    Template(normal,cards)?.CanPlayAsResponse()==true && Template(normal,cards)?.LimitToActionPhaseOnly!=true)) return "waitSpell";
                return null;
            }
            string TrialAxis(PlannedAction a)
            {
                var label=Compare(a);
                if (_input.Trial==null) return label;
                if (_input.Trial=="greenArea") return label=="area" ? "greenArea" : null;
                if (_input.Trial=="quick") return label is "waitAbility" or "waitSpell" ? label : null;
                if (label!="hide" || own.AvailableMana-Math.Max(own.TemporaryMana,
                    s.View.DeployCosts?.GetValueOrDefault(a.Args[1],1) ?? 1)<Template(normal,cards).Cost) return null;
                return _input.Trial;
            }
            var picks = offers.Select(o=>(o.Action,Axis:TrialAxis(o.Action))).Where(o=>o.Axis!=null)
                .GroupBy(o=>o.Axis).Select(g=>g.First()).OrderBy(x=>x.Axis,StringComparer.Ordinal).ToArray();
            if (picks.Length==0) return normal;
            var (pick,dimension)=picks[(_input.Rotation / 5) % picks.Length];
            axis=dimension;
            var period = contest ? "contest" : s.TurnCount<=2 ? "early" : s.TurnCount<=4 ? "middle" : "late";
            int hand=cards.Values.Count(x=>x.ZoneOwnerId==seat && x.Zone==CardZone.Hand);
            string Board(PlannedAction a) => Body(a) ? tactics.TrainingArea(a.Args[1]) : "-";
            context=$"{dimension}|{period}|{hand<=2}|{Math.Min(5,own.AvailableMana)}|{Math.Min(4,foe.AvailableMana)}|{Math.Sign(own.ScoreTotal-foe.ScoreTotal)}|{own.ScoreTotal>=5}|{foe.ScoreTotal>=5}|{Board(normal)}|{Board(pick)}|{Template(normal,cards)?.UID}>{Template(pick,cards)?.UID}";
            if (_input.Trial!=null)
            {
                context+=$"|{s.FirstPlayerId==seat}|{normal.Kind}";
                if (body) context+=$"|{tactics.SequenceArea(normal.Args[1])}|{tactics.SequenceArea(pick.Args[1])}";
            }
            _used=true;
            if (_input.Mode=="collect") { _rows.Add(describe(pick,false)); return normal; }
            if (_input.Mode=="policy")
            {
                var w=_input.Weights;
                var fields=context.Split('|');
                double score=0;
                for (int i=0;i<fields.Length;i++) score+=w.GetValueOrDefault($"{dimension}:{i}:{fields[i]}");
                if (!w.TryGetValue("cut:"+dimension,out double cut) || score<cut)
                {
                    _rows.Add(describe(pick,false));
                    return normal;
                }
            }
            var packet=describe(pick,true);
            if (_input.Target!=null && (_input.Target.Pick!=packet.Pick || _input.Target.State!=packet.State ||
                _input.Target.CandidateSet!=packet.CandidateSet || _input.Target.Context!=packet.Context)) return normal;
            if (_input.Mode!="same" && _input.Trial!=null && dimension is "instant" or "eye" or "battle" or "adapt" or "hold")
            {
                _sequenceUid=pick.Args[0];
                _sequenceTurn=s.TurnCount;
            }
            _rows.Add(packet);
            return _input.Mode=="same" ? normal : pick;
        }
    }
}
