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
    internal sealed partial class BotExplorationAudit : IDisposable
    {
        internal sealed record Check(string Name, bool Passed, string Detail);
        internal sealed record FormChange(string Instance, string Original, string Face, int Seat, int Turn, string Zone);
        internal sealed record ObjectState(string Uid, string Template, string Zone, int Version, int Owner,
            bool Covert, string AreaUid, string AreaTemplate, int? AreaSlot);
        internal sealed record Response(int Seat, string Kind, string SourceUid, string TargetUid, int? Paid)
        {
            public string Outcome { get; set; }
        }
        internal sealed record Reply(int Seat, string Kind, string Effect, bool Cancelled, string SelectedUid,
            string[] SelectedUids, int[] SelectedIndices, bool Confirmed, bool Pay, int? Amount, int SelectedPlayer)
        {
            public bool Accepted { get; set; }
        }
        internal sealed record Report(string CardUid, string EffectId, string Branch, int Seat)
        {
            public ResolutionTrace Resolution { get; set; }
            public string Status { get; set; }
            public List<Check> Checks { get; } = new();
            public List<FormChange> Transformations { get; } = new();
            public string FirstDifference { get; set; }
            public string IntentKind { get; set; }
            public string SourceZone { get; set; }
            public string MatchedModes { get; set; }
            public int MatchedEnqueued { get; set; }
            public int MatchedDispatched { get; set; }
            public int MatchedCompleted { get; set; }
            public string MatchedOutcome { get; set; }
            public bool Accepted { get; set; }
            public bool Submitted { get; set; }
            public bool Unlocked { get; set; }
            public ObjectState SourceBefore { get; set; }
            public ObjectState SourceAfter { get; set; }
            public ObjectState TargetBefore { get; set; }
            public ObjectState TargetAfter { get; set; }
            public ObjectState[] TargetsBefore { get; set; }
            public ObjectState[] TargetsAfter { get; set; }
            public ObjectState[] MaterialsBefore { get; set; }
            public ObjectState[] MaterialsAfter { get; set; }
            public List<string> Verbs { get; } = new();
            public List<Response> Responses { get; } = new();
            public List<Reply> Choices { get; } = new();
            public int? QuotedSacrificePrice { get; set; }
            public int? VariableMana { get; set; }
            public int? CoreRenown { get; set; }
            public string CostText { get; set; }
            public int? ManaDelta { get; set; }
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
            public Dictionary<string, int> GateReasons { get; set; }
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
        private readonly HashSet<StackEntry> _matched = new();
        private readonly Dictionary<StackEntry, Response> _responses = new();
        private Reply _reply;
        private bool _verifiedSpecial;
        private CardInstance[] _eligible;
        private (CardInstance Card, int Version, CardZone Zone, string Area)[] _excluded;
        private bool Counter => _subject.Special && _r.CardUid is "WM008" or "BH004";
        private bool Covert => _r.CardUid == "LC002" && _subject.Branch is "deploy" or "reveal";
        private bool GraveEntry => _subject.IsTrigger && _subject.Zone == "Graveyard" &&
            (_r.CardUid == "CQ031" && _r.EffectId == "CQ031_3_PutIntoPlayFromGraveOnDuelWon" ||
             _r.CardUid == "WM089" && _r.EffectId == "Keyword_传闻");
        private bool Area => _subject.Special && _r.CardUid == "XQ033";
        internal bool Done => _checked || _r.FirstDifference != null;
        internal string Failure => _r.FirstDifference;

        internal BotExplorationAudit(MatchHost host, string code, int seat, BotExplorationPolicy subject, BotExplorationPolicy support)
        {
            _host = host;
            _subject = subject;
            _support = support;
            _r = new Report(code, subject.Branch != null ? subject.Effect : code switch
            {
                "WM008" => "WM008_2_TerminateStackSorcery",
                "BH004" => "BH004_1_TerminateStackAttachmentAndPredict2",
                "XQ033" => "XQ033_1_ShuffleBladeCharactersInTargetArea",
                _ => null,
            }, !subject.Special ? subject.Branch : code switch
            {
                "WM008" => "counter-enemy-sorcery",
                "BH004" => "counter-enemy-attachment",
                "XQ033" => "shuffle-blade-characters",
                _ => "observe-play",
            }, seat);
            Game.StackManager.OnEntryPushed += Push;
            Game.StackManager.OnEntryRemoved += Remove;
            Game.TurnManager.OnStackEntryFinished += Finish;
            Game.EffectEngine.OnActionDispatched += Dispatch;
            Game.EffectEngine.OnStepObserved += Step;
            Game.CardManager.OnCardStateChanged += Changed;
        }

        private void Changed(CardInstance card, CardChangeKind kind)
        {
            if (kind != CardChangeKind.Transformed || card.TransformTemplate?.UID is not { } face) return;
            _r.Transformations.Add(new FormChange(card.UID, card.BaseTemplate.UID, face, card.ControllerId,
                Game.TurnManager.TurnCount, card.CurrentZone.ToString()));
        }

        private void Verify(string name, bool passed, string detail)
        {
            _r.Checks.Add(new Check(name, passed, detail));
            if (!passed) _r.FirstDifference ??= $"{name} {detail}";
        }

        private ObjectState State(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return null;
            var area = Game.AreaManager.GetAreaInstance(uid);
            var c = area ?? Game.CardManager.GetInstance(uid);
            if (c == null) return null;
            var id = area?.UID ?? c.SealedBy?.ZoneDetailId ?? c.AttachedTo?.ZoneDetailId ?? c.ZoneDetailId;
            if (!string.IsNullOrEmpty(id)) area = Game.AreaManager.GetAreaInstance(id);
            return new ObjectState(uid, c.Template?.UID, c.CurrentZone.ToString(), c.VersionId, c.OwnerId,
                c.IsCovert, area?.UID, area?.Template?.UID, area == null ? null : Game.AreaManager.GetSlotIndex(id));
        }

        private void CaptureAfter()
        {
            _r.SourceAfter = State(_r.SourceUid);
            _r.TargetAfter = State(_r.TargetUid);
            _r.TargetsAfter = _r.TargetsBefore?.Select(t => State(t.Uid)).ToArray();
            _r.MaterialsAfter = _r.MaterialsBefore?.Select(t => State(t.Uid)).ToArray();
            var area = _r.SourceAfter?.AreaSlot > 0 ? _r.SourceAfter : _r.TargetAfter;
            _r.AreaSlot ??= area?.AreaSlot ?? _r.SourceBefore?.AreaSlot;
            _r.AreaTemplate ??= area?.AreaTemplate ?? _r.SourceBefore?.AreaTemplate;
        }

        internal void BeforeChoice(int seat, ChoiceRequest request, ChoiceResult result)
        {
            if (request == null || result == null || _checked || request.PlayerId != seat) return;
            ObserveDecision(seat, request, result);
            if ((request.SourceUid == null || request.SourceUid != (_r.SourceUid ?? _subject.SubmittedUid)) &&
                !(seat == _r.Seat && _subject.IsTrigger && (request.SourceEffectId == _r.EffectId ||
                  request.OptionEffectIds?.Contains(_r.EffectId) == true))) return;
            if (request.SourceUid == null && request.RequestKind != ChoiceRequest.Kind.SelectTriggerOrder) return;
            _reply = new Reply(seat, request.RequestKind.ToString(), request.SourceEffectId, result.Cancelled,
                result.SelectedUid, result.SelectedUids?.ToArray(), result.SelectedIndices?.ToArray(), result.Confirmed,
                result.Pay, request.Amount, result.SelectedPlayerId);
            _r.Choices.Add(_reply);
        }

        internal void Before(int seat, PlayerIntent intent)
        {
            if (_subject.ForbiddenUid is { } blocked && seat == _r.Seat && _r.SourceUid == null)
            {
                _r.SourceUid = blocked;
                _r.SourceBefore = State(blocked);
                _r.SourceZone = _r.SourceBefore?.Zone;
                _r.Turn = Game.TurnManager.TurnCount;
                bool denied = _subject.Viewer == seat && _r.SourceZone == "Hand" && !_subject.ForbiddenOffered &&
                    Game.CardManager.GetInstance(blocked)?.PlayerTemplate?.CannotBePlayedNormally == true &&
                    !Game.TurnManager.CanOfferNormalPlayForProjection(seat, blocked) &&
                    !(intent.IntentKind == PlayerIntent.Kind.PlayCard && intent.Args.FirstOrDefault() == blocked);
                Verify("normal-play-blocked", denied, $"{blocked} offered={_subject.ForbiddenOffered}");
                _verifiedSpecial = denied;
                CaptureAfter();
                return;
            }
            if (seat != _r.Seat || _r.SourceUid != null || !_subject.Submitted ||
                intent.Args is not { Count: > 0 } || string.IsNullOrEmpty(intent.Args[0])) return;
            if (intent.IntentKind != PlayerIntent.Kind.PlayCard && (Counter || Area ||
                intent.IntentKind is not (PlayerIntent.Kind.ActivateAbility or PlayerIntent.Kind.ActivateAreaAbility or
                    PlayerIntent.Kind.RevealCovert or PlayerIntent.Kind.AdvancePlan or PlayerIntent.Kind.DeployCovert or
                    PlayerIntent.Kind.EstablishAsset))) return;
            var source = Game.CardManager.GetInstance(intent.Args[0]);
            var template = intent.IntentKind == PlayerIntent.Kind.ActivateAreaAbility
                ? Game.AreaManager.GetAreaInstance(intent.Args[0])?.Template?.UID : source?.Template?.UID;
            if (template?.StartsWith(_r.CardUid + "_", StringComparison.Ordinal) != true ||
                intent.Args[0] != _subject.SubmittedUid) return;
            _r.SourceZone = source?.CurrentZone.ToString();
            if (_subject.Zone != null)
                Verify("source-zone", _r.SourceZone == _subject.Zone, $"{_r.SourceZone} expected {_subject.Zone}");
            _awaiting = true;
            _r.IntentKind = intent.IntentKind.ToString();
            _r.Submitted = true;
            _r.SourceUid = intent.Args[0];
            _r.TargetUid = intent.Args.ElementAtOrDefault(Counter || intent.IntentKind is
                PlayerIntent.Kind.ActivateAbility or PlayerIntent.Kind.ActivateAreaAbility ? 2 : 1);
            if (intent.IntentKind == PlayerIntent.Kind.PlayCard && !string.IsNullOrEmpty(intent.Args.ElementAtOrDefault(2)))
                _r.TargetUid = intent.Args[2];
            _r.SourceBefore = State(_r.SourceUid);
            _r.TargetBefore = State(_r.TargetUid);
            var selected = _subject.Selected;
            _r.QuotedSacrificePrice = selected.SacrificeUids == null ? null : selected.SacrificePrice;
            _r.VariableMana = selected.VariableMana;
            _r.CoreRenown = selected.CoreRenown;
            _r.MaterialsBefore = (selected.SacrificeUids ?? Array.Empty<string>())
                .Concat(selected.ActivationMaterials?.Values.SelectMany(values => values.Select(v => v.Uid)) ??
                    Enumerable.Empty<string>()).Distinct().Select(State).Where(s => s != null).ToArray();
            var turn = Game.TurnManager;
            _r.Turn = turn.TurnCount;
            _beforeMana = Game.PlayerManager.GetAvailableMana(seat);
            bool ownStep = turn.CurrentPhase == (turn.FirstPlayerId == seat ?
                TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
            Verify("priority", turn.PriorityPlayerId == seat && !turn.IsAtomicLocked && _host.Gateway.PendingCount() == 0 &&
                (!(Area || _subject.Branch == "deploy") || ownStep && Game.StackManager.IsEmpty),
                $"P{turn.PriorityPlayerId} {turn.CurrentPhase} lock={turn.IsAtomicLocked}");
            if (intent.IntentKind == PlayerIntent.Kind.RevealCovert)
                _r.ExpectedPrice = turn.QuoteBasicPaidReveal(source);
            if (intent.IntentKind == PlayerIntent.Kind.DeployCovert)
                _r.ExpectedPrice = Math.Max(0, 1 + Game.EffectEngine.DeployCovertExtraCost(seat, _r.TargetUid));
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
                    !_victim.FaceDown && _victim.Kind == (_r.CardUid == "BH004" ? ResolveKind.Attachment :
                        ResolveKind.EventToGraveyard) && _victim.ControllerId == 3 - seat,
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
            if (_reply != null) { _reply.Accepted = accepted; _reply = null; }
            if (!_awaiting) return;
            _awaiting = false;
            if (!accepted)
            {
                _r.Status = "rejected";
                Verify("accepted", false, reason ?? "missing receipt");
                return;
            }
            _accepted = true;
            _r.Accepted = true;
            int spent = _beforeMana - Game.PlayerManager.GetAvailableMana(_r.Seat);
            _r.ManaDelta = spent;
            _r.Paid ??= _entry?.HistoryPaidMana ?? (_subject.Branch == "deploy" ? spent : null);
            CaptureAfter();
            if (!Counter && !Area && !Covert) return;
            Verify("payment", _r.Paid == _r.ExpectedPrice && spent == _r.Paid,
                $"quote={_r.ExpectedPrice} paid={_r.Paid} delta={spent}");
            if (Covert)
            {
                if (_subject.Branch == "deploy") CheckCovert(true);
                return;
            }
            Verify("stack-entry", _entry?.Kind == ResolveKind.EventToGraveyard && _entry.ControllerId == _r.Seat &&
                (Counter ? _entry.TargetCardUid : _entry.TargetAreaId) == _r.TargetUid,
                $"{_r.SourceUid} -> {_r.TargetUid}");
        }

        private void CheckCovert(bool deploy)
        {
            var before = _r.SourceBefore;
            var after = _r.SourceAfter;
            bool correct = before != null && after != null && after.Uid == before.Uid && after.Zone == "AreaZone" &&
                after.Covert == deploy && before.Covert != deploy && after.AreaSlot > 0 &&
                after.AreaUid == (deploy ? _r.TargetUid : before.AreaUid);
            Verify("covert-transition", correct, $"{before} -> {after}");
            _verifiedSpecial = correct;
        }

        private void Push(StackEntry e)
        {
            if (e.Kind == ResolveKind.AreaWon && _r.Resolution is { Effect: "CQ033_2_WinAreaIfSecretAndSevenSealed" } house &&
                Game.StackManager.Resolving == _entry && _matched.Contains(_entry) &&
                e.WinnerId == _r.Seat && e.WonAreaUid == house.Area)
                _houseWin = e;
            if (_matched.Count != 0 && !_checked)
            {
                var response = new Response(e.ControllerId, e.Kind.ToString(), e.SourceCardUid, e.TargetCardUid, e.HistoryPaidMana);
                _responses[e] = response;
                _r.Responses.Add(response);
            }
            if (_awaiting && e.IsCard && e.SourceCardUid == _r.SourceUid) _entry = e;
            if (_checked || _r.MatchedEnqueued != 0 || e.ControllerId != _r.Seat ||
                _subject.Branch == null && !Counter && !Area) return;
            var source = e.SourceCard ?? e.StackEffect?.Source;
            if (source == null || source.Template?.UID?.StartsWith(_r.CardUid + "_", StringComparison.Ordinal) != true) return;
            var death = e.StackEffect?.DeathVersion;
            bool ownDeath = death != null && death.CardUid == source.UID &&
                e.StackEffect.EffectDataRef?.Timing == EffectTiming.OnCardDied;
            string origin = ownDeath ? death.OriginZone.ToString() :
                e.StackEffect?.GateOrigin ?? source.CurrentZone.ToString();
            if (_subject.IsTrigger)
            {
                // 只认本次触发携带的同实例事件。旁观者的来源区不跟随死亡对象变化。
                if (origin != _subject.Zone) return;
            }
            else if (source.UID != _r.SourceUid || !_awaiting && !_accepted) return;
            string[] shared = null;
            if (_r.EffectId != null && BotEffectStatistics.EffectId(e, source) != _r.EffectId)
            {
                if (!e.IsCard || e.Kind != ResolveKind.EventToGraveyard || e.EffectDataEffect != null ||
                    source.PlayerTemplate?.EffectDataList == null || BotEffectStatistics.EffectId(e, source) != null) return;
                shared = source.PlayerTemplate.EffectDataList.Where(x => x?.Timing == EffectTiming.OnSorceryCast)
                    .Select(x => x.EffectId).ToArray();
                if (shared.Length < 2 || shared.Count(id => id == _r.EffectId) != 1) return;
            }
            if (_r.EffectId == null && !e.IsCard) return;
            string modes = BotEffectStatistics.ModeIndices(e);
            if (_subject.Mode is int mode && modes?.Split(',').Contains(mode.ToString()) != true) return;
            if (_subject.IsTrigger)
            {
                _r.SourceUid = source.UID;
                _r.SourceZone = origin;
                _r.Turn = Game.TurnManager.TurnCount;
                _r.SourceBefore = State(source.UID);
                Verify("source-zone", _r.SourceZone == _subject.Zone, $"{_r.SourceZone} expected {_subject.Zone}");
            }
            _entry ??= e;
            // 选完玩家或多目标槽才扣费的路径，第一次请求返回时还没有实际支付。
            if (_accepted && e.IsCard && e.SourceCardUid == _r.SourceUid)
                _r.ManaDelta = _beforeMana - Game.PlayerManager.GetAvailableMana(_r.Seat);
            _r.Paid ??= e.HistoryPaidMana;
            _r.CostText = e.HistoryCostText;
            if (!string.IsNullOrEmpty(e.TargetCardUid)) _r.TargetUid = e.TargetCardUid;
            else if (!string.IsNullOrEmpty(e.TargetAreaId)) _r.TargetUid = e.TargetAreaId;
            _r.TargetBefore ??= State(_r.TargetUid);
            _r.TargetsBefore = (e.TargetCardUids ?? new List<string>()).Append(_r.TargetUid)
                .Concat(e.Targets.Select(t => t.CardUid ?? t.AreaUid)).Where(uid => !string.IsNullOrEmpty(uid))
                .Distinct().Select(State).Where(s => s != null).ToArray();
            _matched.Add(e);
            _r.MatchedModes = modes;
            _r.MatchedEnqueued++;
            BeginResolution(e, source);
            _r.Resolution.SharedCastEffects = shared;
        }

        private void Remove(StackEntry e)
        {
            if (_responses.Remove(e, out var response)) response.Outcome = "Terminated";
            if (_matched.Remove(e))
            {
                _r.MatchedOutcome = "Terminated";
                _finished = true;
                CaptureAfter();
            }
            if (ReferenceEquals(e, _victim)) _removed = true;
        }

        private void Step(EffectStepFact step)
        {
            if (Game.StackManager.Resolving is { } entry && _matched.Contains(entry))
                _r.Resolution.Decisions.Add(step);
        }

        private void Dispatch(EffectData effect, ActionVerb verb)
        {
            var entry = Game.StackManager.Resolving;
            if (entry == null) return;
            if (_matched.Contains(entry))
            {
                if (_r.Resolution.SharedCastEffects == null || effect?.EffectId == _r.EffectId)
                {
                    _r.MatchedDispatched++;
                    _r.Verbs.Add(verb.ToString());
                }
                TraceDispatch(entry, effect, verb);
            }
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
            _r.TargetsBefore = _eligible.Select(c => State(c.UID)).ToArray();
        }

        private void Finish(StackEntry e)
        {
            if (_houseWin != null && ReferenceEquals(_houseWin, e))
                _r.Resolution.AreaWinResolved = e.HistoryOutcome == PublicHistoryOutcome.Succeeded;
            if (_responses.Remove(e, out var response)) response.Outcome = e.HistoryOutcome.ToString();
            if (_matched.Remove(e))
            {
                _r.MatchedOutcome = e.HistoryOutcome.ToString();
                CaptureAfter();
                EndResolution(e);
                if (e.HistoryOutcome == PublicHistoryOutcome.Succeeded &&
                    (_r.Resolution.SharedCastEffects == null || _r.Resolution.Steps.Any(s => s.Effect == _r.EffectId)))
                    _r.MatchedCompleted++;
            }
            if (e == _victim) _victimResolved = true;
            if (e != _entry) return;
            _finished = true;
            if (e.HistoryOutcome == PublicHistoryOutcome.Succeeded && Covert && _subject.Branch == "reveal")
            {
                Verify("resolved", e.Kind == ResolveKind.AmbushReveal && _r.MatchedCompleted == 1, $"{e.Kind}");
                CheckCovert(false);
            }
            if (e.HistoryOutcome == PublicHistoryOutcome.Succeeded && GraveEntry)
            {
                var source = Game.CardManager.GetInstance(_r.SourceUid);
                var after = _r.SourceAfter;
                bool revived = _r.CardUid == "CQ031";
                bool verb = _r.Verbs.Contains(revived ? "MoveToZone" : "Seal");
                Verify("resolved", verb && _r.MatchedCompleted == 1, $"{_r.EffectId} {e.HistoryOutcome}");
                // A successful entry may still skip a lost object. Keep those observations distinct from proof.
                if (after == null || after.Version == _r.SourceBefore?.Version || after.Zone == "Graveyard") return;
                if (revived)
                {
                    if (after.Zone != "AreaZone") return;
                    _verifiedSpecial = after.Uid == _r.SourceBefore.Uid && after.AreaSlot > 0 && !after.Covert;
                    Verify("grave-entry", _verifiedSpecial, $"{_r.SourceBefore} -> {after}");
                }
                else
                {
                    if (after.Zone != "SealedZone") return;
                    var host = source?.SealedBy;
                    _verifiedSpecial = host != null && host.UID == _r.TargetUid && host.SealedCards.Contains(source) &&
                        (host.EffectiveCategoryFlag & CardCategory.Character) != 0;
                    Verify("seal-host", _verifiedSpecial, $"{after} host={host?.UID}");
                }
            }
            if (!Area && !Counter || e.HistoryOutcome != PublicHistoryOutcome.Succeeded) return;
            _succeeded = true;
            Verify("resolved", _dispatched, $"{_r.EffectId} {e.HistoryOutcome}");
            if (Counter && _victim != null)
            {
                if (_r.CardUid == "BH004")
                    Verify("predict-dispatched", _r.Verbs.Contains("Predict"), string.Join(",", _r.Verbs));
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
            if (_checked || Game.TurnManager.IsAtomicLocked || _host.Gateway.PendingCount() != 0 ||
                Game.StackManager.Resolving != null) return;
            if (!_finished && !_verifiedSpecial && !(_accepted && !Counter && !Area && Game.StackManager.IsEmpty)) return;
            _checked = true;
            _r.Unlocked = true;
            if (_r.SourceAfter == null) CaptureAfter();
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
            string kind = _subject.Branch?.Split(':')[0] switch
            {
                "activate" => "ActivateAbility", "deploy" => "DeployCovert", "reveal" => "RevealCovert",
                "advance" => "AdvancePlan", "establish" => "EstablishAsset", _ => "PlayCard",
            };
            var play = coverage?.Actions.FirstOrDefault(a => a.Seat == _r.Seat && a.TemplateUid == card?.TemplateUid &&
                a.Kind == kind && a.SourceZone == (_subject.Zone ?? "Hand") &&
                (kind != "ActivateAbility" || a.EffectId == _subject.Effect));
            _r.ReadyWindows = play?.Opportunities ?? 0;
            _r.CandidateWindows = play?.CandidateWindows ?? 0;
            _r.NeedsValidation = play?.NeedsValidation ?? 0;
            _r.Blocked = play?.Blocked ?? 0;
            if (_subject.GateReasons.Count > 0) _r.GateReasons = _subject.GateReasons;
            _r.NoTarget = play?.NoTarget ?? 0;
            _r.Unaffordable = play?.Unaffordable ?? 0;
            bool verified = _checked && (_verifiedSpecial || _accepted && _succeeded && _dispatched &&
                (Counter && _victim != null && _removed || Area && _eligible?.Length > 0 && _excluded?.Length > 0));
            _r.Status ??= Failure != null ? "failed" :
                verified ? "asserted" :
                _r.MatchedCompleted > 0 ? "observed" :
                _r.MatchedEnqueued > 0 ? "unresolved" :
                _subject.IsTrigger ? "trigger-missed" :
                _subject.Effect != null && _accepted && _r.MatchedEnqueued == 0 ? "branch-missed" :
                _accepted ? _finished || (!Counter && !Area) ? "observed" : "unresolved" :
                card?.DeckCopies is not > 0 ? "not-in-deck" : card.OpeningHand + card.HandEntries == 0 ? "not-seen" :
                _r.ReadyWindows == 0 && _r.CandidateWindows == 0 ? "no-opportunity" : "not-selected";
            _r.Reason = _r.Status switch
            {
                "not-in-deck" => "指定卡组未登记目标牌",
                "trigger-missed" => "未观察到指定来源区及分支的触发结算",
                "branch-missed" => "行动已受理，未观察到指定效果或模式入栈",
                "not-seen" => "探索预算内未入手",
                "no-opportunity" => $"受限 {_r.Blocked}，无目标 {_r.NoTarget}，费用不足 {_r.Unaffordable}，待验证 {_r.NeedsValidation}",
                "not-selected" => $"初筛可打 {_r.ReadyWindows}，候选 {_r.CandidateWindows}，未选到指定分支",
                "unresolved" => $"目标已入栈，未观察到成功结算（{_r.MatchedOutcome ?? "等待收尾"}）",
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
            Game.EffectEngine.OnStepObserved -= Step;
            Game.CardManager.OnCardStateChanged -= Changed;
        }
    }
}
