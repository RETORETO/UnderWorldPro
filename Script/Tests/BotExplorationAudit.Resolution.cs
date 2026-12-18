using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net.Godot;

namespace Script.Tests
{
    // 与单一入栈对象关联。事件、入栈、执行和收尾四个时点分别记录，不把同局后续尝试算进来。
    internal sealed partial class BotExplorationAudit
    {
        internal sealed record ResolutionTrace
        {
            public string Source { get; init; }
            public string Effect { get; init; }
            // 整张事务只有一次收尾。仅在同一条目中逐条派发的效果可作为共栈命中。
            public string[] SharedCastEffects { get; set; }
            public string Timing { get; init; }
            public string EventCard { get; init; }
            public string GateEventCard { get; init; }
            public string GateEvent { get; init; }
            public string GateOrigin { get; init; }
            public string GateSourceZone { get; init; }
            public int? GateSourceVersion { get; init; }
            public bool DuelParticipant { get; init; }
            public List<EffectStepFact> Decisions { get; } = new();
            public string DeathCard { get; init; }
            public string DeathArea { get; init; }
            public string DeathZone { get; init; }
            public int? DeathVersion { get; init; }
            public ObjectState Enqueued { get; init; }
            public ObjectState Host { get; init; }
            public int? HostController { get; init; }
            public string HostCategory { get; init; }
            public bool Purple { get; init; }
            public int TargetPlayer { get; init; }
            public string Area { get; init; }
            public string[] ExistingTokens { get; set; }
            public string[] NewTokens { get; set; }
            public List<DispatchTrace> Steps { get; } = new();
            public List<ActionChanges> ActionChanges { get; } = new();
            public string[] Grave { get; set; }
            public string[] InOwnerDeck { get; set; }
            public int? MarksBefore { get; set; }
            public int? MarksAfter { get; set; }
            public string CouncilBefore { get; init; }
            public string CouncilAfter { get; set; }
            public string[] SealsBefore { get; init; }
            public string[] SealsAtDestroy { get; set; }
            public string SealedOn { get; init; }
            public ObjectState Resolved { get; set; }
            public ObjectState[] Targets { get; set; }
            public Dictionary<string, int> BeforeAction { get; set; }
            public Dictionary<string, int> AfterAction { get; set; }
            public Dictionary<string, int> Undispatched { get; set; }
            public bool AreaWinResolved { get; set; }
        }

        internal sealed record DispatchTrace(string Effect, string Verb, string SourceZone, int Version, string Target);

        private string[] Nightmares(string area) => Game.ZoneManager.GetZoneCards(CardZone.AreaZone, _r.Seat)
            .Where(c => c.ZoneDetailId == area && c.PlayerTemplate?.UID == "TK005_mengyan")
            .Select(c => c.UID).ToArray();

        private string CurrentCouncil() => CouncilMarks.GetCouncil(Game.ZoneManager, _r.Seat)?.Template?.UID;

        private void BeginResolution(StackEntry entry, CardInstance source)
        {
            var trigger = entry.StackEffect;
            var death = trigger?.DeathVersion;
            var host = trigger?.SealedHostLock?.Uid;
            var sealedOn = string.IsNullOrEmpty(host) ? null : Game.CardManager.GetInstance(host);
            string area = death?.AreaUid ?? entry.TargetAreaId ?? entry.Targets.FirstOrDefault(t =>
                !string.IsNullOrEmpty(t.AreaUid))?.AreaUid;
            var target = string.IsNullOrEmpty(entry.TargetCardUid) ? null : Game.CardManager.GetInstance(entry.TargetCardUid);
            _r.Resolution = new ResolutionTrace
            {
                Source = source.UID, Effect = BotEffectStatistics.EffectId(entry, source),
                Timing = (entry.EffectDataEffect ?? trigger?.EffectDataRef)?.Timing.ToString(),
                EventCard = trigger?.TargetCardUid, GateEventCard = trigger?.GateEventCardUid, DeathCard = death?.CardUid,
                GateEvent = trigger?.GateEvent, GateOrigin = trigger?.GateOrigin, GateSourceZone = trigger?.GateSourceZone?.ToString(),
                GateSourceVersion = trigger?.GateSourceVersion, DuelParticipant = trigger?.GateDuelParticipant == true,
                SealedOn = string.IsNullOrEmpty(trigger?.TargetCardUid) ? null :
                    Game.CardManager.GetInstance(trigger.TargetCardUid)?.SealedBy?.UID,
                DeathZone = death?.OriginZone.ToString(), DeathArea = death?.AreaUid, DeathVersion = death?.VersionId,
                Enqueued = State(source.UID), Area = area, Host = State(host),
                HostController = sealedOn?.ControllerId, HostCategory = sealedOn?.EffectiveCategoryFlag.ToString(),
                Purple = _r.CardUid == "WM066" && Game.ZoneManager.GetZoneCards(CardZone.AssetZone, _r.Seat)
                    .Any(c => c.PlayerTemplate?.Colors.Contains(CardColor.Purple) == true),
                TargetPlayer = entry.TargetPlayerId, CouncilBefore = CurrentCouncil(),
                ExistingTokens = _r.CardUid is "JZ060" or "WM066" ? Nightmares(area) : null,
                SealsBefore = target?.SealedCards.Select(c => c.UID).ToArray(),
            };
        }

        private void TraceDispatch(StackEntry entry, EffectData effect, ActionVerb verb)
        {
            var trace = _r.Resolution;
            if (trace.Steps.Count == 0) trace.BeforeAction = Measure(entry, trace);
            ObserveChanges(effect?.EffectId, verb.ToString());
            var card = entry.SourceCard ?? entry.StackEffect?.Source;
            trace.Steps.Add(new DispatchTrace(effect?.EffectId, verb.ToString(), card?.CurrentZone.ToString(),
                card?.VersionId ?? -1, entry.TargetCardUid));
            if (verb == ActionVerb.GenerateToken && trace.ExistingTokens != null)
                trace.ExistingTokens = Nightmares(trace.Area);
            if (verb == ActionVerb.Destroy && _r.CardUid == "XQ045" && !string.IsNullOrEmpty(entry.TargetCardUid))
                trace.SealsAtDestroy = Game.CardManager.GetInstance(entry.TargetCardUid)?.SealedCards.Select(c => c.UID).ToArray();
            if (_r.CardUid != "XQ002") return;
            if (trace.Grave == null && trace.TargetPlayer is 1 or 2)
                trace.Grave = Game.ZoneManager.GetGraveyardCardsForEffect(_r.Seat, trace.TargetPlayer).Select(c => c.UID).ToArray();
            if (verb == ActionVerb.Curb)
                trace.MarksBefore = CurbRule.TotalMarks(Game.AreaManager, 3 - _r.Seat);
        }

        private void EndResolution(StackEntry entry)
        {
            var trace = _r.Resolution;
            ObserveChanges();
            if (trace.Steps.Count == 0) trace.Undispatched = MeasureUndispatched(entry, trace);
            if (trace.BeforeAction != null) trace.AfterAction = Measure(entry, trace);
            trace.Resolved = State(trace.Source);
            trace.Targets = _r.TargetsAfter;
            trace.CouncilAfter = CurrentCouncil();
            if (trace.ExistingTokens != null)
                trace.NewTokens = Nightmares(trace.Area).Except(trace.ExistingTokens).ToArray();
            if (_r.CardUid == "XQ002")
            {
                trace.MarksAfter = CurbRule.TotalMarks(Game.AreaManager, 3 - _r.Seat);
                trace.InOwnerDeck = (trace.Grave ?? System.Array.Empty<string>()).Append(trace.Source)
                    .Where(id => Game.CardManager.GetInstance(id) is { CurrentZone: CardZone.Deck } c &&
                        (c.OwnerId == 1 ? Game.DeckManager.GetDeckPlayer1() : Game.DeckManager.GetDeckPlayer2()).Contains(c)).ToArray();
            }
        }
    }
}
