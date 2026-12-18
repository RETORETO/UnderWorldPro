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

        // 没进入动作派发时也保留收尾时的前提。只记录数量，不能据此单独推断效果正确。
        private Dictionary<string, int> MeasureUndispatched(Script.Game.Entities.StackEntry entry, ResolutionTrace trace)
        {
            var source = Game.CardManager.GetInstance(trace.Source);
            var all = Game.CardManager.GetAllInstances();
            int me = _r.Seat;
            var z = Game.ZoneManager;
            var areas = Game.AreaManager;
            var local = source?.ZoneDetailId;
            var roles = all.Where(CardManager.IsFaceUpAreaCharacter);
            var hidden = all.Where(CardManager.IsCovertOnFieldForPaidReveal);
            var attachments = all.Where(c => !c.IsCovert && !c.IsDying &&
                (c.CurrentZone == CardZone.AttachedZone || CardManager.IsStandaloneAreaAttachment(c)));
            var f = new Dictionary<string, int>();
            switch (_r.CardUid)
            {
                case "WM084":
                    foreach (int p in new[] { 1, 2 })
                    {
                        f["roles" + p] = roles.Count(c => c.EffectiveControllerId == p);
                        f["attachments" + p] = attachments.Count(c => c.EffectiveControllerId == p);
                        f["marks" + p] = CurbRule.TotalMarks(areas, p);
                    }
                    break;
                case "BH034":
                    if (source?.AttachedTo is { } host)
                        f["locks"] = CouncilMarks.CountOn(host, "锁定标志") + CouncilMarks.CountOn(host, "锁定标记");
                    break;
                case "BH054": f["secret"] = CouncilMarks.CountFor(z, me, CouncilMarks.Secret); break;
                case "JZ076":
                    if (entry.PaidSacrifice?.AreaUid is { Length: > 0 } paid)
                        f["ownMarks"] = areas.GetPowerMark(paid, me);
                    break;
                case "JC047":
                case "JC050":
                    if (!string.IsNullOrEmpty(trace.Area))
                    {
                        f["roles"] = roles.Count(c => c.ZoneDetailId == trace.Area);
                        f["covert"] = hidden.Count(c => c.ZoneDetailId == trace.Area);
                    }
                    break;
                case "JC056": f["localCovert"] = hidden.Count(c => c.ZoneDetailId == local); break;
                case "JZ033": f["inRuins"] = roles.Count(c => !string.IsNullOrEmpty(c.ZoneDetailId) &&
                    areas.IsAreaDestroyed(c.ZoneDetailId)); break;
                case "LC015": f["sisters"] = roles.Count(c => c.EffectiveControllerId == me &&
                    c.PlayerTemplate?.CardName is "江莲" or "江月"); break;
                case "WM009": f["attachments"] = attachments.Count(); break;
                case "WM012":
                    f["exposed"] = CouncilMarks.CountFor(z, me, CouncilMarks.Exposed);
                    f["allies"] = roles.Count(c => c != source && c.EffectiveControllerId == me &&
                        (c.HasSubCategory("猎手") || c.HasSubCategory("仙灵")));
                    break;
                case "XQ024": f["cheap"] = roles.Count(c => c.ZoneDetailId == local && c.PlayerTemplate?.Cost <= 3); break;
            }
            return f.Count == 0 ? null : f;
        }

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
                case (_, "DrinkBlood"):
                    facts["bloodAvailable"] = z.GetGraveyardCards(me).Count(c => c.PlayerTemplate?.CardName == "鲜血")
                        + (CouncilMarks.GetCouncil(z, me)?.SealedCards.Count(c => c.PlayerTemplate?.CardName == "鲜血") ?? 0);
                    break;
                case ("BQ053" or "BQ064", "RemoveCounter"):
                    facts["runaway"] = CouncilMarks.CountFor(z, me, CouncilMarks.Runaway);
                    break;
                case (_, "RemoveTrauma"):
                    if (target != null) facts["trauma"] = target.Trauma;
                    break;
                case ("BH031" or "BQ067" or "BQ049" or "BQ109", "Gain" or "Move" or "Untap"):
                    facts["coreInPlay"] = z.GetCoreCharacter(me)?.CurrentZone == CardZone.AreaZone ? 1 : 0;
                    break;
                case ("JC119", "RevealSealedAndQueueFreePlay"):
                    facts["sealed"] = Game.CardManager.GetInstance(_r.SourceUid)?.SealedCards.Count ?? 0;
                    break;
                case ("BQ003", "Search"):
                    // 首次派发时尚无上一动作快照。读取当前牌库，不读取上次的 _deck。
                    facts["anchors"] = Game.TurnManager.GetDeckOf(me).Count(c => c.PlayerTemplate?.CardName == "精神锚点");
                    break;
                case ("WM016" or "WM039" or "WM040" or "WM042", "RemoveCounter"):
                    string mark = _r.CardUid == "WM016" ? CouncilMarks.Secret : CouncilMarks.Exposed;
                    facts["own"] = CouncilMarks.CountFor(z, me, mark);
                    facts["other"] = CouncilMarks.CountFor(z, foe, mark);
                    break;
                case ("WM056" or "WM058", "RemoveToken"):
                    var spot = Game.CardManager.GetInstance(_r.SourceUid)?.ZoneDetailId;
                    if (!string.IsNullOrEmpty(spot))
                    {
                        facts["localOwn"] = Game.AreaManager.GetPowerMark(spot, me);
                        facts["localOther"] = Game.AreaManager.GetPowerMark(spot, foe);
                    }
                    break;
                case ("BH030" or "BQ049" or "JC065" or "JC113" or "BQ108" or "LC004", "EachPlayerPick" or "SacrificeChoice"):
                    foreach (int p in new[] { me, foe })
                    {
                        facts["roles" + p] = all.Count(c => c.EffectiveControllerId == p && CardManager.IsFaceUpAreaCharacter(c));
                        facts["covert" + p] = all.Count(c => c.EffectiveControllerId == p &&
                            CardManager.IsCovertOnFieldForPaidReveal(c) && (string.IsNullOrEmpty(area) || area == c.ZoneDetailId));
                        facts["attachments" + p] = all.Count(c => c.EffectiveControllerId == p && !c.IsCovert &&
                            (c.CurrentZone == CardZone.AttachedZone || CardManager.IsStandaloneAreaAttachment(c)));
                    }
                    break;
                case ("BQ010", "Inspect"):
                    int inspected = _r.Resolution.TargetPlayer;
                    if (inspected is 1 or 2)
                    {
                        facts["inspectedSeat"] = inspected;
                        facts["handCount"] = Game.TurnManager.GetHandOf(inspected).Count;
                    }
                    break;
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
                case ("Search", ChoiceRequest.Kind.SelectDeckCard) when _r.CardUid is "XG009" or "BQ003" &&
                        seat == _r.Seat && !answer.Cancelled && !string.IsNullOrEmpty(answer.SelectedUid):
                    if (request.OptionUids.Contains(answer.SelectedUid) &&
                        Game.CardManager.GetInstance(answer.SelectedUid)?.PlayerTemplate?.CardName ==
                            (_r.CardUid == "BQ003" ? "精神锚点" : "余弦切"))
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
