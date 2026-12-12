using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;
using Script.Net.Godot;

namespace Script.Tests
{
    // Authority-side witnesses. These objects are never supplied to the action policy.
    internal sealed class BotExplorationAudit : IDisposable
    {
        internal sealed record Check(string Name, bool Passed, string Detail);
        internal sealed record Report(string CardUid, string EffectId, string Branch, int Seat)
        {
            public string Status { get; set; }
            public List<Check> Checks { get; } = new();
            public string FirstDifference { get; set; }
            public string SourceUid { get; set; }
            public string TargetUid { get; set; }
            public int Turn { get; set; }
            public int? AreaSlot { get; set; }
            public string AreaTemplate { get; set; }
            public int Opportunities { get; set; }
            public int ReadyWindows { get; set; }
            public int CandidateWindows { get; set; }
            public int NeedsValidation { get; set; }
            public int Blocked { get; set; }
            public int NoTarget { get; set; }
            public int Unaffordable { get; set; }
            public string Reason { get; set; }
            public int Overrides { get; set; }
            public int SupportOverrides { get; set; }
            public string NormalKey { get; set; }
            public string SelectedKey { get; set; }
            public int? ExpectedPrice { get; set; }
            public int? Paid { get; set; }
            public string[] Eligible { get; set; }
            public string[] Excluded { get; set; }
        }

        private readonly MatchHost _host;
        private GameInitializer Game => _host.Game;
        private readonly BotExplorationPolicy _subject, _support;
        private readonly Report _r;
        private StackEntry _entry, _victim;
        private int _beforeMana;
        private bool _awaiting, _accepted, _dispatched, _removed, _victimResolved, _finished, _succeeded, _checked;
        private CardInstance[] _eligible;
        private (CardInstance Card, int Version, CardZone Zone, string Area)[] _excluded;
        private bool Counter => _r.CardUid == "WM008";
        private bool Area => _r.CardUid == "XQ033";
        internal bool Done => _checked || _r.FirstDifference != null;
        internal string Failure => _r.FirstDifference;

        internal BotExplorationAudit(MatchHost host, string code, int seat, BotExplorationPolicy subject, BotExplorationPolicy support)
        {
            _host = host;
            _subject = subject;
            _support = support;
            _r = new Report(code, code switch
            {
                "WM008" => "WM008_2_TerminateStackSorcery",
                "XQ033" => "XQ033_1_ShuffleBladeCharactersInTargetArea",
                _ => null,
            }, code switch
            {
                "WM008" => "counter-enemy-sorcery",
                "XQ033" => "shuffle-blade-characters",
                _ => "observe-play",
            }, seat);
            Game.StackManager.OnEntryPushed += Push;
            Game.StackManager.OnEntryRemoved += Remove;
            Game.TurnManager.OnStackEntryFinished += Finish;
            Game.EffectEngine.OnActionDispatched += Dispatch;
        }

        private void Verify(string name, bool passed, string detail)
        {
            _r.Checks.Add(new Check(name, passed, detail));
            if (!passed) _r.FirstDifference ??= $"{name} {detail}";
        }

        internal void Before(int seat, PlayerIntent intent)
        {
            if (seat != _r.Seat || _r.SourceUid != null || !_subject.Submitted ||
                intent.IntentKind != PlayerIntent.Kind.PlayCard) return;
            var source = Game.CardManager.GetInstance(intent.Args[0]);
            if (source?.Template?.UID?.StartsWith(_r.CardUid + "_", StringComparison.Ordinal) != true) return;
            _awaiting = true;
            _r.SourceUid = source.UID;
            _r.TargetUid = intent.Args.ElementAtOrDefault(Counter ? 2 : 1);
            var turn = Game.TurnManager;
            _r.Turn = turn.TurnCount;
            _beforeMana = Game.PlayerManager.GetAvailableMana(seat);
            bool ownStep = turn.CurrentPhase == (turn.FirstPlayerId == seat ?
                TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
            Verify("priority", turn.PriorityPlayerId == seat && !turn.IsAtomicLocked && _host.Gateway.PendingCount() == 0 &&
                (!Area || ownStep && Game.StackManager.IsEmpty),
                $"P{turn.PriorityPlayerId} {turn.CurrentPhase} lock={turn.IsAtomicLocked}");
            if (!Counter && !Area) return;
            var effect = source.PlayerTemplate.EffectDataList.FirstOrDefault(e => e.EffectId == _r.EffectId);
            Verify("sorcery", source.PlayerTemplate.CategoryFlag == CardCategory.Sorcery &&
                effect?.Timing == EffectTiming.OnSorceryCast &&
                effect.PlayTiming == (Counter ? PlayTiming.Response : PlayTiming.MainPhase),
                $"{source.Template.UID} {effect?.Timing} {effect?.PlayTiming}");
            Verify("mandatory-target", effect?.Target?.NeedsSelection == true &&
                effect.Target.Kind == (Counter ? TargetKind.StackCard : TargetKind.Area) &&
                !string.IsNullOrEmpty(_r.TargetUid), $"{effect?.Target?.Kind} {_r.TargetUid}");
            Verify("seat-view", _subject.Viewer == seat && source.OwnerId == seat && source.CurrentZone == CardZone.Hand,
                $"viewer=P{_subject.Viewer} owner=P{source.OwnerId} zone={source.CurrentZone}");
            if (Counter)
            {
                _victim = Game.StackManager.Entries.FirstOrDefault(e => e.SourceCardUid == _r.TargetUid);
                Verify("visible-target", _subject.VisibleTarget && _victim?.IsCard == true && !_victim.PlayFaceDown &&
                    _victim.Kind == ResolveKind.EventToGraveyard && _victim.ControllerId == 3 - seat,
                    $"{_r.TargetUid} {_victim?.SourceCard?.Template?.UID}");
            }
            else
            {
                var area = Game.AreaManager.GetAreaInstance(_r.TargetUid);
                _r.AreaSlot = area == null ? null : Game.AreaManager.GetSlotIndex(area.UID);
                _r.AreaTemplate = area?.Template?.UID;
                Verify("visible-target", _subject.VisibleTarget && _r.AreaSlot > 0, $"{_r.AreaTemplate} slot={_r.AreaSlot}");
            }
            bool free = SorceryFreeCastRule.IsFreeCast(seat, source.PlayerTemplate, Game.CardManager);
            _r.ExpectedPrice = turn.QuotePlayCost(seat, source, _victim?.SourceCard, free, 0, out _);
        }

        internal void After(bool accepted, string reason)
        {
            if (!_awaiting) return;
            _awaiting = false;
            if (!accepted)
            {
                _r.Status = "rejected";
                Verify("accepted", false, reason ?? "missing receipt");
                return;
            }
            _accepted = true;
            if (!Counter && !Area) return;
            int spent = _beforeMana - Game.PlayerManager.GetAvailableMana(_r.Seat);
            _r.Paid = _entry?.HistoryPaidMana;
            Verify("payment", _r.Paid == _r.ExpectedPrice && spent == _r.Paid,
                $"quote={_r.ExpectedPrice} paid={_r.Paid} delta={spent}");
            Verify("stack-entry", _entry?.Kind == ResolveKind.EventToGraveyard && _entry.ControllerId == _r.Seat &&
                (Counter ? _entry.TargetCardUid : _entry.TargetAreaId) == _r.TargetUid,
                $"{_r.SourceUid} -> {_r.TargetUid}");
        }

        private void Push(StackEntry e)
        {
            if (_awaiting && e.IsCard && e.SourceCardUid == _r.SourceUid) _entry = e;
        }

        private void Remove(StackEntry e)
        {
            if (ReferenceEquals(e, _victim)) _removed = true;
            if (ReferenceEquals(e, _entry)) _checked = true;
        }

        private void Dispatch(EffectData effect, ActionVerb verb)
        {
            var entry = Game.StackManager.Resolving;
            if (entry == null) return;
            if (ReferenceEquals(entry, _victim)) _victimResolved = true;
            if (_entry != entry || effect?.EffectId != _r.EffectId ||
                verb != (Counter ? ActionVerb.TerminateStackPlay : ActionVerb.ShuffleIntoDeck)) return;
            _dispatched = true;
            if (!Area) return;
            // Read the final icon layer immediately before the actual verb. Responses can change eligibility.
            var board = Game.CardManager.GetAllInstances().Where(c => c.CurrentZone is CardZone.AreaZone or CardZone.AttachedZone)
                .ToArray();
            _eligible = board.Where(c => c.ZoneDetailId == _r.TargetUid && !c.IsCovert && !c.IsPlanFaceDown && !c.IsDying &&
                (c.EffectiveCategoryFlag & CardCategory.Character) != 0 &&
                (c.CurrentIconCount("战斗") > 0 || c.CurrentIconCount("先手战斗") > 0)).ToArray();
            // Attachments on a departing host can leave via a separate rule. Compare the other independent cards.
            _excluded = board.Except(_eligible).Where(c => c.AttachedTo == null || !_eligible.Contains(c.AttachedTo))
                .Select(c => (c, c.VersionId, c.CurrentZone, c.ZoneDetailId)).ToArray();
            _r.Eligible = _eligible.Select(c => $"{c.UID}/{c.Template?.UID}/P{c.OwnerId}").ToArray();
            _r.Excluded = _excluded.Select(x => x.Card.UID).ToArray();
        }

        private void Finish(StackEntry e)
        {
            if (e == _victim) _victimResolved = true;
            if (e != _entry) return;
            _finished = true;
            if (!Area && !Counter || e.HistoryOutcome != PublicHistoryOutcome.Succeeded) return;
            _succeeded = true;
            Verify("resolved", _dispatched, $"{_r.EffectId} {e.HistoryOutcome}");
            if (Counter && _victim != null)
            {
                Verify("terminated", _removed && !Game.StackManager.Entries.Contains(_victim), _r.TargetUid);
                var card = _victim.SourceCard;
                Verify("victim-graveyard", card?.CurrentZone == CardZone.Graveyard &&
                    Game.ZoneManager.GetGraveyardCards(card.OwnerId).Contains(card), $"{card?.UID}/{card?.CurrentZone}");
                Verify("no-victim-resolution", !_victimResolved, _r.TargetUid);
            }
            if (Area && _eligible?.Length > 0)
            {
                bool InDeck(CardInstance card) => card.CurrentZone == CardZone.Deck &&
                    (card.OwnerId == 1 ? Game.DeckManager.GetDeckPlayer1() : Game.DeckManager.GetDeckPlayer2()).Contains(card);
                var missed = _eligible.Where(c => !InDeck(c)).Select(c => c.UID).ToArray();
                Verify("eligible-to-owner-deck", missed.Length == 0, $"eligible={_eligible.Length} missed={string.Join(",", missed)}");
                if (_excluded.Length > 0)
                {
                    var moved = _excluded.Where(x => x.Card.VersionId != x.Version || x.Card.CurrentZone != x.Zone ||
                        x.Card.ZoneDetailId != x.Area).Select(x => x.Card.UID).ToArray();
                    Verify("non-targets-unchanged", moved.Length == 0, $"excluded={_excluded.Length} moved={string.Join(",", moved)}");
                }
            }
        }

        internal void Poll()
        {
            if (!_finished || _checked || Game.TurnManager.IsAtomicLocked || _host.Gateway.PendingCount() != 0 ||
                Game.StackManager.Resolving != null) return;
            _checked = true;
            Verify("unlocked", true, "atomic=false pending=0 resolving=false");
        }

        internal Report Snapshot(BotMatchPlayStatistics.CoverageReport coverage)
        {
            _r.Opportunities = _subject.Opportunities;
            _r.Overrides = _subject.Overrides;
            _r.SupportOverrides = _support.Overrides;
            _r.NormalKey = _subject.NormalKey;
            _r.SelectedKey = _subject.SelectedKey;
            var card = coverage?.Cards.FirstOrDefault(c => c.Seat == _r.Seat &&
                c.TemplateUid.StartsWith(_r.CardUid + "_", StringComparison.Ordinal));
            var play = coverage?.Actions.FirstOrDefault(a => a.Seat == _r.Seat && a.TemplateUid == card?.TemplateUid &&
                a.Kind == "PlayCard" && a.SourceZone == "Hand");
            _r.ReadyWindows = play?.Opportunities ?? 0;
            _r.CandidateWindows = play?.CandidateWindows ?? 0;
            _r.NeedsValidation = play?.NeedsValidation ?? 0;
            _r.Blocked = play?.Blocked ?? 0;
            _r.NoTarget = play?.NoTarget ?? 0;
            _r.Unaffordable = play?.Unaffordable ?? 0;
            bool verified = _accepted && _checked && _succeeded && _dispatched &&
                (Counter && _victim != null && _removed || Area && _eligible?.Length > 0 && _excluded?.Length > 0);
            _r.Status ??= Failure != null ? "failed" :
                verified ? "asserted" :
                _accepted ? _finished ? "observed" : "unresolved" :
                card?.DeckCopies is not > 0 ? "not-in-deck" : card.OpeningHand + card.HandEntries == 0 ? "not-seen" :
                _r.ReadyWindows == 0 && _r.CandidateWindows == 0 ? "no-opportunity" : "not-selected";
            _r.Reason = _r.Status switch
            {
                "not-in-deck" => "指定卡组未登记目标牌",
                "not-seen" => "探索预算内未入手",
                "no-opportunity" => $"受限 {_r.Blocked}，无目标 {_r.NoTarget}，费用不足 {_r.Unaffordable}，待验证 {_r.NeedsValidation}",
                "not-selected" => $"初筛可打 {_r.ReadyWindows}，候选 {_r.CandidateWindows}，未选到指定分支",
                "unresolved" => "已受理，目标条目未完成结算",
                "observed" => "仅观察到行动或结算，未取齐该分支需要的断言证据",
                "asserted" => "指定分支的断言全部通过",
                _ => Failure,
            };
            return _r;
        }

        public void Dispose()
        {
            Game.StackManager.OnEntryPushed -= Push;
            Game.StackManager.OnEntryRemoved -= Remove;
            Game.TurnManager.OnStackEntryFinished -= Finish;
            Game.EffectEngine.OnActionDispatched -= Dispatch;
        }
    }
}
