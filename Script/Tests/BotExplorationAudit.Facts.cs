using System;
using System.Collections.Generic;
using System.Linq;
using Script.Enums;
using Script.Manager;
using Script.Net;

namespace Script.Tests
{
    internal sealed partial class BotExplorationAudit
    {
        // 只在裁判持有本次派发的预期顺序。快照、持久化报告和 BOT 视图均不接收牌序。
        private string[] _expectedLibrary;
        private string _selectedTop;
        private (string Area, int Seat, string Uid)[] _covert;
        private long _shuffleSequence;

        private (string Area, int Seat, string Uid)[] HiddenGroups() => Game.CardManager.GetAllInstances()
            .Where(CardManager.IsCovertOnFieldForPaidReveal)
            .Select(c => (c.ZoneDetailId, c.ControllerId, c.UID)).OrderBy(x => x.UID).ToArray();

        private void BeginObservation(ActionChanges step)
        {
            var facts = step.Facts;
            var z = Game.ZoneManager;
            int me = _r.Seat, foe = 3 - me;
            var area = _r.Resolution.Area;
            var target = string.IsNullOrEmpty(_r.TargetUid) ? null : Game.CardManager.GetInstance(_r.TargetUid);
            var all = Game.CardManager.GetAllInstances();
            switch ((_r.CardUid, step.Verb))
            {
                case ("WM081", "DealDamage"):
                    var origin = Game.CardManager.GetInstance(_r.SourceUid)?.ZoneDetailId;
                    if (!string.IsNullOrEmpty(origin))
                        facts["wellSeals"] = all.Where(c => c.CurrentZone == CardZone.AttachedZone &&
                            c.ZoneDetailId == origin && c.EffectiveControllerId == me && !c.IsDying && !c.IsCovert &&
                            c.AttachedTo == null && c.PlayerTemplate?.CardName == "枯井").Sum(c => c.SealedCards.Count);
                    break;
                case ("JZ051", "MoveToZone"):
                    facts["sealedCorpses"] = CouncilMarks.GetCouncil(z, me)?.SealedCards
                        .Count(c => c.PlayerTemplate?.CardName == "无名尸体") ?? 0;
                    break;
                case ("XG045", "PlaceCounter"):
                    facts["tappedRenown"] = all.Count(c => c.EffectiveControllerId == me &&
                        CardManager.IsFaceUpAreaCharacter(c) && c.IsTapped && c.HasActiveKeyword("声望"));
                    break;
                case ("BQ034", "SacrificeTargetHostAttachmentToTerminate"):
                    facts["friendlyHost"] = CardManager.IsFaceUpAreaCharacter(target) && target.EffectiveControllerId == me ? 1 : 0;
                    facts["attachments"] = target?.AttachedCards.Count(c => c.CurrentZone == CardZone.AttachedZone &&
                        !c.IsDying && !c.IsPlanFaceDown && c.EffectiveControllerId == me && c.AttachedTo == target) ?? 0;
                    break;
                case ("BQ041", "PayToPreventFollowup"):
                    facts["available"] = Game.PlayerManager.GetAvailableMana(foe);
                    break;
                case ("BQ044", "SacrificeChoice"):
                    facts["victims"] = all.Count(c => !c.IsDying && c.EffectiveControllerId == foe &&
                        (CardManager.IsFaceUpAreaCharacter(c) || c.CurrentZone == CardZone.AttachedZone ||
                         c.CurrentZone == CardZone.AreaZone && c.IsAttached || CardManager.IsStandaloneAreaAttachment(c)));
                    break;
                case ("BQ048", "Untap"):
                    var core = z.GetCoreCharacter(me);
                    if (core != null) facts["tapped"] = core.IsTapped ? 1 : 0;
                    break;
                case ("BQ053", "RemoveCounter"):
                    facts["runaway"] = CouncilMarks.CountFor(z, me, CouncilMarks.Runaway);
                    break;
                case ("BQ117", "PlaceToken"):
                    if (!string.IsNullOrEmpty(area))
                        facts["undead"] = all.Count(c => c.ZoneDetailId == area && c.EffectiveControllerId == me &&
                            CardManager.IsFaceUpAreaCharacter(c) && c.HasSubCategory("不死生物"));
                    break;
                case ("CQ021", "PlaceToken"):
                    if (string.IsNullOrEmpty(area)) break;
                    facts["placed"] = Game.EffectEngine.PlacementsThisWindow("声望", area, me);
                    facts["cap"] = Game.EffectEngine.GetPlacementDedupCap("声望", area);
                    break;
                case ("JC040", "Curb"):
                    facts["enemyMarks"] = CurbRule.TotalMarks(Game.AreaManager, foe);
                    break;
                case ("JZ041", "DealDamage"):
                    if (target == null) break;
                    facts["inPlay"] = CardManager.IsFaceUpAreaCharacter(target) ? 1 : 0;
                    facts["trauma"] = target.Trauma;
                    break;
                case ("WM045", "ShuffleCovert"):
                    _covert = HiddenGroups();
                    _shuffleSequence = Game.TurnManager.ToSnapshot().CovertShuffles.Select(x => (long)x.Seq).DefaultIfEmpty().Max();
                    break;
                case ("XG033", "DestroyAll"):
                    facts["wounded"] = all.Count(c => CardManager.IsFaceUpAreaCharacter(c) && c.Trauma > 0);
                    break;
            }
        }

        private void ObserveDecision(int seat, ChoiceRequest request, ChoiceResult answer)
        {
            // 预测可能由公共原语发起，不带来源 UID。按实际正在结算的条目和动作圈定窗口。
            if (_state == null || Game.StackManager.Resolving is not { } entry || !_matched.Contains(entry)) return;
            var step = _r.Resolution.ActionChanges[^1];
            var facts = step.Facts;
            switch (step.Verb, request.RequestKind)
            {
                case ("Predict", ChoiceRequest.Kind.Prediction) when seat == _r.Seat && !answer.Cancelled:
                    var pile = _deck[seat - 1];
                    var options = request.OptionUids;
                    var top = (answer.SelectedUids ?? new()).ToArray();
                    var bottom = (answer.BottomUids ?? new()).ToArray();
                    facts["count"] = options.Count;
                    facts["top"] = top.Length;
                    facts["requests"] = facts.GetValueOrDefault("requests") + 1;
                    if (options.Count == 0 || options.Count != request.Amount ||
                        !options.SequenceEqual(pile.Take(options.Count)) ||
                        top.Concat(bottom).Distinct().Count() != top.Length + bottom.Length ||
                        top.Concat(bottom).Except(options).Any()) break;
                    _expectedLibrary = top.Concat(pile.Skip(options.Count)).Concat(bottom)
                        .Concat(options.Except(top).Except(bottom)).ToArray();
                    break;
                case ("Search", ChoiceRequest.Kind.SelectDeckCard) when _r.CardUid == "XG009" &&
                        seat == _r.Seat && !answer.Cancelled && !string.IsNullOrEmpty(answer.SelectedUid):
                    if (request.OptionUids.Contains(answer.SelectedUid) &&
                        Game.CardManager.GetInstance(answer.SelectedUid)?.PlayerTemplate?.CardName == "余弦切")
                        _selectedTop = answer.SelectedUid;
                    break;
                case ("Inspect", ChoiceRequest.Kind.InspectCards) when _r.CardUid == "WM044":
                    facts["requests"] = facts.GetValueOrDefault("requests") + 1;
                    facts["privateTarget"] = seat == _r.Seat && !answer.Cancelled &&
                        request.OptionUids.Count == 1 && request.OptionUids[0] == _r.TargetUid &&
                        request.OptionCardRefs.Count == 1 && request.OptionCardRefs[0].Uid == _r.TargetUid ? 1 : 0;
                    break;
            }
        }

        private void FinishObservation(ActionChanges step, string[][] decks)
        {
            var facts = step.Facts;
            if (_r.CardUid == "JZ073" && step.Verb == "DenyKeywordUntilTurnEnd")
            {
                var source = Game.CardManager.GetInstance(_r.SourceUid);
                var local = Game.CardManager.GetAllInstances().Where(c => CardManager.IsFaceUpAreaCharacter(c)
                    && c.ZoneDetailId == source?.ZoneDetailId).ToArray();
                facts["localRoles"] = local.Length;
                facts["barrierDenied"] = local.Count(c => c.IsKeywordSuppressed("屏障"));
            }
            var pile = decks[_r.Seat - 1];
            if (_expectedLibrary != null)
            {
                facts["orderMatched"] = _expectedLibrary.SequenceEqual(pile) ? 1 : 0;
                _expectedLibrary = null;
            }
            if (_selectedTop != null)
            {
                facts["selectedOnTop"] = pile.FirstOrDefault() == _selectedTop ? 1 : 0;
                _selectedTop = null;
            }
            if (_covert != null)
            {
                var groups = _covert.GroupBy(x => (x.Area, x.Seat)).Where(g => g.Count() >= 2).ToList();
                var observed = Game.TurnManager.ToSnapshot().CovertShuffles.Where(x => x.Seq > _shuffleSequence).ToList();
                facts["groups"] = groups.Count;
                facts["sameMembers"] = _covert.SequenceEqual(HiddenGroups()) ? 1 : 0;
                facts["groupEvents"] = groups.Count == observed.Count && groups.All(g =>
                    observed.Count(x => x.AreaUid == g.Key.Area && x.ControllerId == g.Key.Seat && x.Count == g.Count()) == 1) ? 1 : 0;
                _covert = null;
            }
            if (facts.ContainsKey("trauma"))
                facts["afterTrauma"] = Game.CardManager.GetInstance(_r.TargetUid)?.Trauma ?? -1;
        }
    }
}
