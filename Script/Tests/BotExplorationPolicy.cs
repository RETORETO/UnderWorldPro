using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.IO;
using Script.Net;
using Script.Net.Godot;
using static Script.Net.Godot.BotBrain;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Tests
{
    // Each seat receives a separate policy. No shared game, opposing hand, deck order or audit counters.
    internal sealed class BotExplorationPolicy : IExploration
    {
        private readonly string _code;
        private readonly bool _subject;
        private string _submittedSourceUid;
        internal int Opportunities { get; private set; }
        internal int Overrides { get; private set; }
        internal bool VisibleTarget { get; private set; }
        internal int Viewer { get; private set; }
        internal bool Submitted { get; private set; }
        internal string NormalKey { get; private set; }
        internal string SelectedKey { get; private set; }

        internal string Effect { get; }
        internal string Zone { get; }
        internal string Branch { get; }
        private readonly string _step;
        private readonly int? _mode;
        private readonly TargetKind _supply;
        internal int? Mode => _mode;
        internal string SubmittedUid => _submittedSourceUid;
        internal bool IsTrigger => _step == "trigger";
        internal string ForbiddenUid { get; private set; }
        internal bool ForbiddenOffered { get; private set; }
        internal PlannedAction Selected { get; private set; }
        private bool Grave => IsTrigger && Zone is "Graveyard" or "HeadquartersZone";
        private bool Ambush => Effect == "LC002_4_FreeRevealOnBigEnemyEnter";
        internal bool Special => _step == null || _step == "play" && Zone == "Hand" &&
            (_code == "WM008" && Effect == "WM008_2_TerminateStackSorcery" ||
             _code == "BH004" && Effect == "BH004_1_TerminateStackAttachmentAndPredict2" ||
             _code == "XQ033" && Effect == "XQ033_1_ShuffleBladeCharactersInTargetArea");

        internal BotExplorationPolicy(string code, bool subject, string effect = null, string zone = null, string branch = null)
        {
            _code = code;
            _subject = subject;
            Effect = effect;
            Zone = zone;
            Branch = branch;
            _step = branch?.Split(':')[0];
            if (branch?.Split(':') is [_, "mode", var m]) _mode = int.Parse(m);
            // 只按公开牌号和效果检索印刷规则，不推断对手手牌。旧试点保留原协作顺序。
            if (!subject && branch != null && code is not ("WM008" or "XQ033" or "LC002" or "BH004") &&
                CardSearchIndex.EnsureLoaded() && CardSearchIndex.Cards.FirstOrDefault(c =>
                    c.UID.StartsWith(code + "_", StringComparison.Ordinal)) is { } row &&
                CardTemplateLookup.LoadPlayerByPath(row.ResPath) is { } template)
            {
                var rules = template.EffectDataList.Where(e => e != null && e.EffectId == effect)
                    .Select(e => e.Target).OfType<ITargetDesc>().Concat(template.TargetRules.Cast<ITargetDesc>());
                _supply = rules.Where(r => r.Restrictions?.Contains(TargetRestriction.Friendly) != true)
                    .Select(r => r.Kind).FirstOrDefault(k => k is TargetKind.Character or TargetKind.Attachment or TargetKind.Covert);
            }
        }

        public string[] Mulligan(IReadOnlyList<ZoneCardRef> hand, string[] normal)
        {
            if (!_subject)
            {
                if (_code is not ("BH004" or "LC002") || Branch == null) return normal;
                return hand.Where(c => Template(c) is not { } t || (_code == "BH004"
                    ? !t.CategoryFlag.HasFlag(CardCategory.Attachment) && !t.CategoryFlag.HasFlag(CardCategory.Character)
                    : !t.CategoryFlag.HasFlag(CardCategory.Character) || Ambush && t.Cost < 5)).Select(c => c.Uid).ToArray();
            }
            // Keep the goal card, redraw the rest through the normal mulligan. Never rearrange the deck.
            return hand.Where(card => !BotTactics.IsCard(card, _code) && !(Grave && hand.Any(c => BotTactics.IsCard(c, _code)) &&
                (BotTactics.IsCard(card, "WM001") || BotTactics.IsCard(card, "WM083")))).Select(card => card.Uid).ToArray();
        }

        private bool EnemySpell(GameSnapshot snap, int seat, string uid) =>
            !string.IsNullOrEmpty(uid) && snap.Stack?.Any(e => e?.SourceUid == uid && e.IsCard && !e.PlayFaceDown && !e.FaceDown &&
                e.Kind == (int)(_code == "BH004" ? ResolveKind.Attachment : ResolveKind.EventToGraveyard) && e.ControllerId == 3 - seat &&
                !e.IntrinsicTerminationProtection && e.TerminationProtectors is not { Count: > 0 }) == true;

        private static PlayerCardData Template(ZoneCardRef card) =>
            card?.TemplateUid == null || card.IsHidden ? null : CardTemplateLookup.ResolveByUid(card.TemplateUid) as PlayerCardData;

        private static bool Blade(ZoneCardRef card)
        {
            if (card == null || card.IsHidden || card.IsCovert || card.IsPlanFaceDown ||
                card.Zone is not (CardZone.AreaZone or CardZone.AttachedZone)) return false;
            var category = card.CategoryFlagOverride != 0 ? (CardCategory)card.CategoryFlagOverride :
                Template(card)?.CategoryFlag ?? 0;
            return (category & CardCategory.Character) != 0 &&
                ((card.FinalIconCounts?.GetValueOrDefault("战斗") ?? card.CurrentStrength) > 0 ||
                 (card.FinalIconCounts?.GetValueOrDefault("先手战斗") ?? card.CurrentFirstStrikeStrength) > 0);
        }

        internal static int AreaValue(GameSnapshot snap, int seat, string area) =>
            string.IsNullOrEmpty(area) || !snap.AreaCards.Any(a => a.Uid == area) ? 0 :
            snap.Zones.Where(c => c.ZoneDetailId == area && Blade(c)).Sum(c => c.ControllerId == seat ? 1 : 3);

        // 模式、二次选目标和额外支付都由服务端按步骤下发。保留已经匹配的支付方案和有效选择，
        // 仅在竞技策略放弃了本次任务的可选分支时改用请求中的可用项。
        public ChoiceResult SelectChoice(GameSnapshot snap, int seat, ChoiceRequest request, ChoiceResult normal)
        {
            if (seat is not (1 or 2) ||
                snap?.View?.ViewerPlayerId != seat || request?.PlayerId != seat ||
                string.IsNullOrEmpty(request.RequestId) || request.RequestId != normal?.RequestId ||
                snap.PendingInput is { } pending &&
                    (pending.PlayerId != seat || pending.RequestId != request.RequestId)) return normal;
            if (Grave && _code == "CQ031" && request.RequestKind == ChoiceRequest.Kind.SelectHandCard &&
                request.SecretDuelScores is { Count: > 0 } scores && scores.Count == request.OptionUids.Count)
            {
                // Both players see only their own quoted duel values.
                int index = scores.IndexOf(_subject ? scores.Max() : scores.Min());
                return new ChoiceResult { RequestId = request.RequestId, SelectedUid = request.OptionUids[index] };
            }
            if (!_subject) return normal;
            bool OwnGoal(string uid) => snap.Zones.Any(c => c?.Uid == uid && !c.IsHidden &&
                (c.OwnerId == seat || c.ControllerId == seat) && BotTactics.IsCard(c, _code));
            if (request.RequestKind == ChoiceRequest.Kind.SelectHandCard && request.SecretDuelScores is not { Count: > 0 } &&
                (Zone == "SealedZone" && request.CardLoss == ChoiceLossKind.Seal ||
                    Zone is "Graveyard" or "HeadquartersZone" && request.CardLoss == ChoiceLossKind.Discard) &&
                request.OptionUids.FirstOrDefault(OwnGoal) is { } discard)
                return new ChoiceResult { RequestId = request.RequestId, SelectedUid = discard };
            if (IsTrigger && request.RequestKind == ChoiceRequest.Kind.SelectTriggerOrder)
            {
                for (int i = 0; i < request.OptionUids.Count; i++)
                    if (request.OptionEffectIds?.ElementAtOrDefault(i) == Effect && OwnGoal(request.OptionUids[i]))
                    {
                        _submittedSourceUid = request.OptionUids[i];
                        if (!normal.SelectedIndices.Contains(i)) normal.SelectedIndices.Add(i);
                        normal.Cancelled = false;
                    }
                return normal;
            }
            if (IsTrigger && request.SourceEffectId == Effect && OwnGoal(request.SourceUid)) _submittedSourceUid = request.SourceUid;
            if (_submittedSourceUid == null || request.SourceUid != _submittedSourceUid) return normal;
            if (request.RequestKind == ChoiceRequest.Kind.SelectActivationCost &&
                (request.ActivationSacrificeCount > 0 || request.OptionMaxAmounts is { Count: > 0 })) return normal;
            if (request.RequestKind == ChoiceRequest.Kind.SelectEffectMode)
            {
                if (Effect != null && request.SourceEffectId != null && request.SourceEffectId != Effect) return normal;
                var modes = AvailableModes(request).Where(i => request.ModeOptionIndices == null ||
                    i < request.ModeOptionIndices.Count && request.ModeOptionIndices[i] >= 0).ToArray();
                if (_mode.HasValue)
                {
                    foreach (int slot in modes)
                        if ((request.ModeOptionIndices?[slot] ?? slot) == _mode.Value)
                            return new ChoiceResult { RequestId = request.RequestId, SelectedIndices = { slot } };
                    return normal;
                }
                if (modes.Length == 0 || !normal.Cancelled && normal.SelectedIndices.Any(modes.Contains)) return normal;
                return new ChoiceResult { RequestId = request.RequestId, SelectedIndices = { modes[0] } };
            }
            if (request.RequestKind == ChoiceRequest.Kind.SelectPlayer)
            {
                if (!normal.Cancelled && normal.SelectedPlayerId > 0) return normal;
                int player = request.OptionPlayerIds?.FirstOrDefault(id => id is 1 or 2) ?? 0;
                return player == 0 ? normal : new ChoiceResult { RequestId = request.RequestId, SelectedPlayerId = player };
            }
            if (request.RequestKind is ChoiceRequest.Kind.SelectTarget or ChoiceRequest.Kind.MultiTargetSlot or
                ChoiceRequest.Kind.SelectActivationCost ||
                request.RequestKind == ChoiceRequest.Kind.SelectZoneCard && request.SelectCount == 1)
            {
                bool Visible(string uid) => !string.IsNullOrEmpty(uid) &&
                    snap.Zones.All(card => card?.Uid != uid || !card.IsHidden) &&
                    snap.Stack.All(e => e?.SourceUid != uid || !e.FaceDown && !e.PlayFaceDown) &&
                    request.OptionCardRefs?.Any(card => card?.Uid == uid && card.IsHidden) != true;
                if (!normal.Cancelled && Visible(normal.SelectedUid) && request.OptionUids.Contains(normal.SelectedUid)) return normal;
                if (request.OptionUids?.FirstOrDefault(Visible) is { } uid)
                    return new ChoiceResult { RequestId = request.RequestId, SelectedUid = uid };
            }
            return normal;
        }

        public PlannedAction Select(GameSnapshot snap, int seat, PlannedAction normal,
            IReadOnlyList<(PlannedAction Action, double Score)> offers)
        {
            if (Submitted || !CanPlanAction(snap, seat) || snap.View?.ViewerPlayerId != seat) return normal;
            var visible = snap.Zones.Concat(snap.AreaCards).Where(c => c?.Uid != null && !c.IsHidden)
                .DistinctBy(c => c.Uid).ToDictionary(c => c.Uid);
            ZoneCardRef Source(PlannedAction a) => a.Args is { Length: > 0 } ? visible.GetValueOrDefault(a.Args[0]) : null;
            // 仅任务席的目标牌可以越过收益筛选。协作席和其他牌沿用实际竞技候选，
            // 否则会过早空放光能盾等响应牌，改变摸牌和回合进程。
            var choices = offers.Where(o => double.IsFinite(o.Score) || _subject && BotTactics.IsCard(Source(o.Action), _code))
                .OrderByDescending(o => o.Score).Select(o => o.Action).ToArray();
            var pass = choices.FirstOrDefault(a => a.Kind == Kind.Pass);
            PlannedAction Pick(PlannedAction a)
            {
                if (a.Key == null) return normal;
                if (a.Key != normal.Key) Overrides++;
                return a;
            }
            if (!_subject)
            {
                // Cooperate only on public information. Supply a spell or a printed blade character,
                // then allow the goal to resolve without a second counterspell.
                if (snap.Stack?.Any(e => e != null && !e.PlayFaceDown && !e.FaceDown &&
                    e.SourceTemplateUid?.StartsWith(_code + "_", StringComparison.Ordinal) == true) == true)
                    return Pick(pass);
                if (snap.Stack is { Count: > 0 } || snap.TurnCount < 2) return normal;
                if (_code == "LC002" && Branch != null)
                {
                    // A back and its area are public. Its template and whether the other seat has the goal are not.
                    var areas = snap.Zones.Where(c => c?.IsCovert == true && c.ControllerId == 3 - seat &&
                        c.Zone == CardZone.AreaZone).Select(c => c.ZoneDetailId).ToHashSet();
                    var visitor = choices.FirstOrDefault(a => a.Kind == Kind.PlayCard && areas.Contains(a.Args.ElementAtOrDefault(1)) &&
                        Template(Source(a)) is { } card && card.CategoryFlag.HasFlag(CardCategory.Character) &&
                        (!Ambush || card.Cost >= 5));
                    if (visitor.Key != null) return Pick(visitor);
                }
                if (_code == "BH004" && snap.TurnCount <= 2)
                {
                    var setup = choices.FirstOrDefault(a => a.Kind == Kind.EstablishAsset &&
                        Template(Source(a))?.CategoryFlag.HasFlag(CardCategory.Attachment) != true);
                    if (setup.Key != null) return Pick(setup);
                }
                foreach (var move in choices)
                {
                    if (_supply == TargetKind.Covert && move.Kind == Kind.DeployCovert) return Pick(move);
                    if (move.Kind != Kind.PlayCard || Source(move)?.Zone != CardZone.Hand || Template(Source(move)) is not { } t) continue;
                    if (_code == "WM008" && (t.CategoryFlag & CardCategory.Sorcery) != 0 ||
                        (_code == "BH004" || _supply == TargetKind.Attachment) && (t.CategoryFlag & CardCategory.Attachment) != 0 ||
                        (Grave || _supply == TargetKind.Character) && (t.CategoryFlag & CardCategory.Character) != 0 ||
                        _code == "XQ033" && (t.CategoryFlag & CardCategory.Character) != 0 &&
                        (t.Strength > 0 || t.FirstStrikeStrength > 0))
                        return Pick(move);
                }
                return normal;
            }

            if (_step == "forbidden")
            {
                var hand = visible.Values.FirstOrDefault(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == seat &&
                    BotTactics.IsCard(c, _code) && snap.View.PlayTargets.Any(t => t.SourceUid == c.Uid && t.NormalPlayBlocked));
                if (hand != null)
                {
                    ForbiddenUid = hand.Uid;
                    Viewer = seat;
                    ForbiddenOffered = offers.Any(o => o.Action.Kind == Kind.PlayCard && Source(o.Action)?.Uid == hand.Uid);
                    return Pick(pass);
                }
                return normal;
            }

            bool Goal(PlannedAction a)
            {
                if (!BotTactics.IsCard(Source(a), _code)) return false;
                if (_step == null) return a.Kind is Kind.PlayCard or Kind.ActivateAbility or Kind.ActivateAreaAbility
                    or Kind.AdvancePlan or Kind.RevealCovert;
                if (Source(a)?.Zone.ToString() != Zone) return false;
                return _step switch
                {
                    "play" => a.Kind == Kind.PlayCard,
                    "activate" => a.Kind is Kind.ActivateAbility or Kind.ActivateAreaAbility &&
                        a.Args.ElementAtOrDefault(1) == Effect,
                    "establish" => a.Kind == Kind.EstablishAsset,
                    "deploy" => a.Kind == Kind.DeployCovert,
                    "reveal" => a.Kind == Kind.RevealCovert,
                    "advance" => a.Kind == Kind.AdvancePlan,
                    _ => false,
                };
            }
            int Priority(PlannedAction a) => !Special ? 1 : _code switch
            {
                "WM008" or "BH004" => a.Kind == Kind.PlayCard && Source(a)?.Zone == CardZone.Hand &&
                    EnemySpell(snap, seat, a.Args.ElementAtOrDefault(2)) &&
                    snap.View.PlayTargets.Any(p => p.SourceUid == a.Args[0] && !p.NormalPlayBlocked &&
                        !p.ChoicePending && p.TargetUids.Contains(a.Args[2])) ? 1 : 0,
                "XQ033" => AreaValue(snap, seat, a.Args.ElementAtOrDefault(1)),
                _ => 1,
            };
            var target = choices.Where(Goal)
                .Select(a => (Action: a, Value: Priority(a))).Where(o => o.Value > 0)
                .OrderByDescending(o => o.Value).FirstOrDefault();
            if (target.Value > 0)
            {
                Opportunities++;
                VisibleTarget = target.Value > 0;
                Viewer = snap.View.ViewerPlayerId;
                Submitted = true;
                Selected = target.Action;
                _submittedSourceUid = target.Action.Args[0];
                NormalKey = normal.Key;
                SelectedKey = target.Action.Key;
                return Pick(target.Action);
            }

            var preparation = choices.FirstOrDefault(a => a.Kind == Kind.TapForMana &&
                a.Args.ElementAtOrDefault(1) == PlayerIntent.AssetPlayPreparation && BotTactics.IsCard(Source(a), _code));
            if (preparation.Key != null) return Pick(preparation);
            if (Grave && visible.Values.Any(c => c.OwnerId == seat && BotTactics.IsCard(c, _code)))
            {
                bool buried = visible.Values.Any(c => c.OwnerId == seat && c.Zone.ToString() == Zone && BotTactics.IsCard(c, _code));
                bool Need(ZoneCardRef c) => buried ? _code == "CQ031" && (BotTactics.IsCard(c, "WM083") ||
                        BotTactics.IsCard(c, "BH051") || BotTactics.IsCard(c, "BQ102")) :
                    BotTactics.IsCard(c, "WM001") || BotTactics.IsCard(c, "BH006") || BotTactics.IsCard(c, "JC130");
                var setup = choices.FirstOrDefault(a => Need(Source(a)) && (a.Kind == Kind.PlayCard ||
                    a.Kind == Kind.ActivateAbility && a.Args.ElementAtOrDefault(1)?.Contains("MysticGambit") == true));
                if (setup.Key != null) return Pick(setup);
                var supply = choices.Where(a => a.Kind == Kind.EstablishAsset && !Need(Source(a)) && !BotTactics.IsCard(Source(a), _code))
                    .OrderByDescending(a => !buried && Template(Source(a))?.Colors.Contains(CardColor.Yellow) == true).FirstOrDefault();
                if (supply.Key != null) return Pick(supply);
                if (!buried && visible.Values.Any(c => c.Zone == CardZone.Hand && BotTactics.IsCard(c, _code)))
                {
                    var body = choices.FirstOrDefault(a => a.Kind == Kind.PlayCard && !BotTactics.IsCard(Source(a), _code) &&
                        Template(Source(a))?.CategoryFlag.HasFlag(CardCategory.Character) == true);
                    return Pick(body.Key == null ? pass : body);
                }
            }
            if (_step != null && !Special)
            {
                // Preparatory plays never count as reaching the requested activation or trigger.
                bool Setup(PlannedAction a)
                {
                    if (!BotTactics.IsCard(Source(a), _code)) return false;
                    if (Zone == "AssetZone") return a.Kind == Kind.EstablishAsset;
                    if (_step == "reveal" || Ambush) return a.Kind == Kind.DeployCovert;
                    if (IsTrigger && Effect == "LC002_3_TraumaStrike1") return a.Kind is Kind.DeployCovert or Kind.RevealCovert;
                    if (Zone is "AreaZone" or "AttachedZone" or "Graveyard" || _step == "trigger")
                        return a.Kind is Kind.PlayCard or Kind.RevealCovert ||
                            a.Kind == Kind.DeployCovert && Template(Source(a))?.CannotBePlayedNormally == true;
                    return false;
                }
                var setup = choices.FirstOrDefault(Setup);
                if (setup.Key != null)
                {
                    _submittedSourceUid = setup.Args[0];
                    return Pick(setup);
                }
            }
            var held = visible.Values.FirstOrDefault(c => (c.Zone is CardZone.Hand or CardZone.CoreZone ||
                (_step is "activate" or "reveal" or "advance" || Ambush) && c.Zone.ToString() == Zone) &&
                c.ZoneOwnerId == seat && BotTactics.IsCard(c, _code));
            if (held == null)
                return normal;
            var assets = choices.Where(a => a.Kind == Kind.EstablishAsset && !BotTactics.IsCard(Source(a), _code));
            if (_step != null && Template(held) is { } goal)
            {
                var field = visible.Values.Where(c => c.Zone == CardZone.AssetZone && c.ZoneOwnerId == seat)
                    .Select(Template).Where(p => p != null).ToArray();
                assets = assets.OrderByDescending(a => Template(Source(a)) is { } t ?
                    goal.ColorLoyaltyRequirements.Count(r => t.Colors.Contains(r.Color) &&
                        field.Count(f => f.Colors.Contains(r.Color)) < r.Amount) +
                    goal.DomainLoyaltyRequirements.Count(r => t.MagicDomains.Contains(r.Domain) &&
                        field.Count(f => f.MagicDomains.Contains(r.Domain)) < r.Amount) : 0);
            }
            var asset = assets.FirstOrDefault();
            if (asset.Key != null) return Pick(asset);
            if (_step != null && !Special)
            {
                // Supply a visible host when needed. Otherwise preserve the budget for the next legal window.
                if (Template(held) is { } t && (t.CategoryFlag.HasFlag(CardCategory.Attachment) ||
                    t.EffectDataList.Any(e => e.Timing == EffectTiming.OnSorceryCast &&
                        e.Target?.Kind == TargetKind.Character && e.Target.Restrictions.Contains(TargetRestriction.Friendly))))
                {
                    var host = choices.FirstOrDefault(a => a.Kind == Kind.PlayCard && !BotTactics.IsCard(Source(a), _code) &&
                        Template(Source(a))?.CategoryFlag.HasFlag(CardCategory.Character) == true);
                    if (host.Key != null) return Pick(host);
                }
                return Pick(pass);
            }
            // Reserve mana until the other seat supplies the spell. For area removal we can help create
            // a target ourselves while waiting for the fourth asset.
            if (_code is "WM008" or "BH004") return Pick(pass);
            if (_code == "XQ033" && !snap.Zones.Any(Blade))
            {
                foreach (var move in choices)
                    if (move.Kind == Kind.PlayCard && Template(Source(move)) is { } t &&
                        (t.CategoryFlag & CardCategory.Character) != 0 && (t.Strength > 0 || t.FirstStrikeStrength > 0))
                        return Pick(move);
            }
            return BotTactics.IsCard(Source(normal), _code) ? Pick(pass) : normal;
        }
    }
}
