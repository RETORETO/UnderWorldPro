using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Script.Enums;
using Script.Net;
using Script.Net.Godot;
using static Script.Net.Godot.BotBrain;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Tests
{
    internal sealed partial class BotExplorationPolicy
    {
        private string _shownUid;
        private readonly Preparation _setup;

        internal static bool ValidSetup(string[] steps) => steps.Length is > 0 and <= 30 &&
            steps.All(s => s != null && Regex.IsMatch(s,
                @"\A(?:(?:before|after|rival|respond):(?:body|core|covert|enemy|facedown|fund[1-9]|[A-Z]{2,4}\d{2,4}(?:_\w{1,80})?)|before:hide|after:advance|(?:asset|discard|aim|search):[A-Z]{2,4}\d{2,4}|local:(?:ally|enemy|covert|other|task)|duel:win)\z"));

        // 两个探索席各自维护进度。只挑选自己的候选动作，不修改手牌、费用或结算状态。
        private sealed class Preparation
        {
            private readonly bool _subject;
            private readonly string[] _before, _after, _assets, _discard, _aim, _search;
            private readonly bool _hide;
            internal bool WinDuel { get; }
            private readonly string _local;
            private int _early, _late;
            internal bool Enabled { get; }

            internal Preparation(string[] steps, bool subject)
            {
                _subject = subject;
                string[] Read(string prefix) => steps?.Where(s => s.StartsWith(prefix + ":", StringComparison.Ordinal))
                    .Select(s => s[(prefix.Length + 1)..]).ToArray() ?? Array.Empty<string>();
                _before = Read(subject ? "before" : "rival");
                _after = Read(subject ? "after" : "respond");
                _assets = Read("asset");
                _discard = Read("discard");
                _aim = Read("aim");
                _search = Read("search");
                _hide = _before.Contains("hide");
                WinDuel = Read("duel").Contains("win");
                _local = Read("local").FirstOrDefault();
                Enabled = subject ? steps?.Length > 0 : _before.Length + _after.Length > 0;
            }

            internal bool Keep(ZoneCardRef card) => Enabled && card is { IsHidden: false } &&
                (_before.Skip(_early).Concat(_after.Skip(_late)).Any(c => BotTactics.IsCard(card, c)) ||
                 _subject && (_discard.Any(c => BotTactics.IsCard(card, c)) || _assets.Any(c => BotTactics.IsCard(card, c))));

            internal ChoiceResult Choice(GameSnapshot snap, int seat, ChoiceRequest request, string code, bool ownEffect)
            {
                if (!Enabled || request.OptionUids == null || request.SecretDuelScores is { Count: > 0 }) return null;
                if (request.RequestKind == ChoiceRequest.Kind.SelectDeckCard && request.SelectCount <= 1)
                {
                    // 只读这次检索展示的选项，牌库中的其他牌仍然不可见。
                    var pick = request.OptionCardRefs?.FirstOrDefault(c => c is { IsHidden: false } &&
                        request.OptionUids.Contains(c.Uid) && _search.Any(id => BotTactics.IsCard(c, id)));
                    if (pick != null) return new ChoiceResult { RequestId = request.RequestId, SelectedUid = pick.Uid };
                }
                if (ownEffect && request.RequestKind == ChoiceRequest.Kind.SelectHandCards &&
                    code is "BQ117" or "JZ036" or "JZ020" or "CQ003" or "BQ013" && request.NumberMax > 0)
                {
                    var visible = snap.Zones.Concat(request.OptionCardRefs ?? new());
                    var picks = request.OptionUids.Where(uid => visible.Any(c => c.Uid == uid &&
                        !c.IsHidden && c.ControllerId == seat && c.Zone is CardZone.AreaZone or CardZone.AttachedZone))
                        .Distinct().Take(request.NumberMax).ToList();
                    if (picks.Count >= Math.Max(1, request.NumberMin))
                        return new ChoiceResult { RequestId = request.RequestId, SelectedUid = picks[0],
                            SelectedUids = picks, Confirmed = true };
                }
                bool discard = request.RequestKind == ChoiceRequest.Kind.SelectHandCard &&
                    request.CardLoss == ChoiceLossKind.Discard;
                if (!discard && (request.RequestKind != ChoiceRequest.Kind.SelectTarget ||
                    !snap.Zones.Any(c => c.Uid == request.SourceUid && !c.IsHidden && c.ControllerId == seat))) return null;
                foreach (string desired in discard ? _discard : _aim)
                foreach (var uid in request.OptionUids)
                    if (snap.Zones.Any(c => !c.IsHidden && c.Uid == uid && BotTactics.IsCard(c, desired) &&
                        (!discard || c.Zone == CardZone.Hand && c.OwnerId == seat)))
                        return new ChoiceResult { RequestId = request.RequestId, SelectedUid = uid };
                return null;
            }

            internal int Priority(PlannedAction a, GameSnapshot snap, int seat)
            {
                if (!Enabled || a.Args is not { Length: > 1 }) return 0;
                int score = _subject && _aim.Any(id => snap.Zones.Any(c => !c.IsHidden &&
                    c.Uid == a.Args.ElementAtOrDefault(2) && BotTactics.IsCard(c, id))) ? 4 : 0;
                if (_local == null) return score;
                if (_local == "task") return score + (snap.AreaCards.Any(c => c.Uid == a.Args[1] &&
                    c.ControllerId == seat && Template(c)?.IsTaskArea == true) ? 2 : 0);
                bool present = snap.Zones.Any(c => c.Zone == CardZone.AreaZone && c.ZoneDetailId == a.Args[1] &&
                    (_local == "covert" ? c.IsCovert && c.ControllerId != seat :
                     !c.IsHidden && !c.IsCovert && c.ControllerId == (_local == "enemy" ? 3 - seat : seat) &&
                     Template(c)?.CategoryFlag.HasFlag(CardCategory.Character) == true));
                return score + (present != (_local == "other") ? 2 : 0);
            }

            internal PlannedAction? Next(GameSnapshot snap, int seat, string code, PlannedAction[] choices,
                Func<PlannedAction, ZoneCardRef> source, PlannedAction pass)
            {
                if (snap.TurnCount > 14) return null;
                bool Body(ZoneCardRef c) => Template(c)?.CategoryFlag.HasFlag(CardCategory.Character) == true;
                bool Interest(ZoneCardRef c) => !c.IsHidden && BotTactics.IsCard(c, code);
                bool onBoard = snap.Zones.Concat(snap.AreaCards).Any(c => c.ControllerId == (_subject ? seat : 3 - seat) &&
                    c.Zone is CardZone.AreaZone or CardZone.AttachedZone && !c.IsCovert && Interest(c));
                bool Reserve(ZoneCardRef c) => Keep(c) || _subject && Interest(c);
                PlannedAction Invest()
                {
                    var available = choices.Where(a => a.Kind == Kind.EstablishAsset && source(a) != null);
                    if (_subject)
                        foreach (string asset in _assets)
                        {
                            var offer = available.FirstOrDefault(a => BotTactics.IsCard(source(a), asset));
                            if (offer.Key != null) return offer;
                        }
                    var investment = available.FirstOrDefault(a => !Reserve(source(a)));
                    return investment.Key != null ? investment : pass;
                }
                if (snap.Stack is { Count: > 0 }) return pass;
                if (_hide && snap.Zones.Any(c => c.ControllerId == seat && c.IsCovert && Interest(c)))
                    return Invest();
                while (true)
                {
                    bool early = _early < _before.Length;
                    if (!early && (!onBoard || _late >= _after.Length))
                    {
                        if (!_subject && (!onBoard || _after.Length > 0 || snap.TurnCount <= 8)) return Invest();
                        if (_subject && !onBoard && _assets.Length > 0 &&
                            choices.Any(a => a.Kind == Kind.EstablishAsset && _assets.Any(id => BotTactics.IsCard(source(a), id))))
                            return Invest();
                        return null;
                    }
                    string step = early ? _before[_early] : _after[_late];
                    void Advance() { if (early) _early++; else _late++; }
                    if (step is "enemy" or "facedown" || step.StartsWith("fund", StringComparison.Ordinal))
                    {
                        bool ready = step is "enemy" or "facedown" ?
                            snap.Zones.Any(c => c.Zone == CardZone.AreaZone && c.ControllerId == 3 - seat &&
                                (step == "facedown" ? c.IsCovert : !c.IsCovert && Body(c))) :
                            snap.Zones.Count(c => c.Zone == CardZone.AssetZone && c.ZoneOwnerId == seat) >= step[4] - '0';
                        if (!ready) return Invest();
                        Advance();
                        continue;
                    }
                    bool Match(PlannedAction a)
                    {
                        if (source(a) is not { } card) return false;
                        if (step.Contains('_')) return a.Kind == Kind.ActivateAbility && a.Args.ElementAtOrDefault(1) == step;
                        if (step == "advance") return a.Kind == Kind.AdvancePlan && Interest(card);
                        if (step == "hide") return a.Kind == Kind.DeployCovert && Interest(card);
                        if (step == "covert") return a.Kind == Kind.DeployCovert && !Reserve(card);
                        if (a.Kind != Kind.PlayCard) return false;
                        return step switch
                        {
                            "core" => card.Zone == CardZone.CoreZone,
                            "body" => !Reserve(card) && Body(card),
                            _ => BotTactics.IsCard(card, step),
                        };
                    }
                    var action = choices.Where(Match).OrderByDescending(a => Priority(a, snap, seat)).FirstOrDefault();
                    if (action.Key == null) return Invest();
                    Advance();
                    return action;
                }
            }
        }
    }
}
