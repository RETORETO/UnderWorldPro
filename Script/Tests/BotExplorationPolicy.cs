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
    internal sealed partial class BotExplorationPolicy : IExploration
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
        private readonly int _buildTurns;
        private readonly bool _uncover;
        private readonly EffectTiming? _timing;
        private bool DuelShown => IsTrigger && Zone == "DuelShown";
        private bool DuelWin => _timing == EffectTiming.OnSecretDuelWon;
        private bool DuelSetup => DuelShown || DuelWin;
        private static bool StartsDuel(ZoneCardRef c) => BotTactics.IsCard(c, "WM083") ||
            BotTactics.IsCard(c, "WM002") || BotTactics.IsCard(c, "BQ002");
        internal int? Mode => _mode;
        internal string SubmittedUid => _submittedSourceUid;
        internal bool IsTrigger => _step == "trigger";
        internal string ForbiddenUid { get; private set; }
        internal bool ForbiddenOffered { get; private set; }
        internal PlannedAction Selected { get; private set; }
        internal Dictionary<string, int> GateReasons { get; } = new();
        private bool Grave => Zone is "Graveyard" or "HeadquartersZone" && (IsTrigger || _step is "activate" or "play");
        private bool NeedsGraveTarget => _step == "play" && _code is "WM086" or "BQ061" or "JC092" or "XQ002";
        private bool GraveTarget(ZoneCardRef card) => Template(card) is { } t && (_code switch
        {
            "JC092" => t.CategoryFlag.HasFlag(CardCategory.Character) && !BotTactics.IsCard(card, "WM001"),
            "XQ002" => !BotTactics.IsCard(card, "WM001") && !BotTactics.IsCard(card, _code),
            "WM086" => t.CategoryFlag.HasFlag(CardCategory.Attachment) && t.SubCategories.Contains("装备"),
            _ => t.SecretPlan || t.IsTaskArea || t.SubCategories.Contains("命令"),
        });
        private bool SealProbe => _step == "play" && _code == "XQ045" || Effect == "WM066_3a_NightmareWhenOtherSealed";
        private static bool SealHelper(ZoneCardRef c) => BotTactics.IsCard(c, "XQ040") || BotTactics.IsCard(c, "WM067");
        private bool Ambush => Effect == "LC002_4_FreeRevealOnBigEnemyEnter";
        internal bool Special => _step == null || _step == "play" && Zone == "Hand" &&
            (_code == "WM008" && Effect == "WM008_2_TerminateStackSorcery" ||
             _code == "BH004" && Effect == "BH004_1_TerminateStackAttachmentAndPredict2" ||
             _code == "XQ033" && Effect == "XQ033_1_ShuffleBladeCharactersInTargetArea");

        internal BotExplorationPolicy(string code, bool subject, string effect = null, string zone = null, string branch = null,
            string[] setup = null)
        {
            _code = code;
            _subject = subject;
            _setup = new Preparation(setup, subject);
            Effect = effect;
            Zone = zone;
            Branch = branch;
            _step = branch?.Split(':')[0];
            if (branch?.Split(':') is [_, "mode", var m]) _mode = int.Parse(m);
            // 只按公开牌号和效果检索印刷规则，不推断对手手牌。旧试点保留原协作顺序。
            if (branch != null && (IsTrigger || !subject) &&
                CardSearchIndex.EnsureLoaded() && CardSearchIndex.Cards.FirstOrDefault(c =>
                    c.UID.StartsWith(code + "_", StringComparison.Ordinal)) is { } row &&
                CardTemplateLookup.LoadPlayerByPath(row.ResPath) is { } template)
            {
                _timing = IsTrigger ? template.EffectDataList.FirstOrDefault(e => e?.EffectId == effect)?.Timing : null;
                _uncover = _timing == EffectTiming.UncoverTrigger;
                if (subject || code is "WM008" or "XQ033" or "LC002" or "BH004") return;
                // 只根据公开印刷费用延后协作席的抢分。到期自动恢复，避免双方一直等待。
                if (_step == "play" && zone == "Hand" && template.Cost >= 5)
                    _buildTurns = Math.Min(21, template.Cost + 2);
                if (_step == "reveal" || _uncover || code is "XQ019" or "XQ035" or "BH044" or "LC015" or "JZ065" or "CQ029")
                    _buildTurns = 8;
                if (SealProbe || code == "JC092") _buildTurns = 7;
                if (DuelSetup || _timing is EffectTiming.OnDiscard or EffectTiming.OnCardLeft)
                    _buildTurns = 8;
                var rules = template.EffectDataList.Where(e => e != null && e.EffectId == effect)
                    .Select(e => e.Target).OfType<ITargetDesc>().Concat(template.TargetRules.Cast<ITargetDesc>());
                _supply = rules.Where(r => r.Restrictions?.Contains(TargetRestriction.Friendly) != true)
                    .Select(r => r.Kind).FirstOrDefault(k => k is TargetKind.Character or TargetKind.Attachment or TargetKind.Covert);
            }
        }

        public string[] Mulligan(IReadOnlyList<ZoneCardRef> hand, string[] normal)
        {
            if (_setup.Enabled)
                return hand.Where(c => !_setup.Keep(c) && !(_subject && BotTactics.IsCard(c, _code)) &&
                    normal.Contains(c.Uid)).Select(c => c.Uid).ToArray();
            if (!_subject)
            {
                if (_code is not ("BH004" or "LC002") || Branch == null) return normal;
                return hand.Where(c => Template(c) is not { } t || (_code == "BH004"
                    ? !t.CategoryFlag.HasFlag(CardCategory.Attachment) && !t.CategoryFlag.HasFlag(CardCategory.Character)
                    : !t.CategoryFlag.HasFlag(CardCategory.Character) || Ambush && t.Cost < 5)).Select(c => c.Uid).ToArray();
            }
            // Keep the goal card, redraw the rest through the normal mulligan. Never rearrange the deck.
            var goal = Template(hand.FirstOrDefault(c => BotTactics.IsCard(c, _code)));
            bool Support(ZoneCardRef c) => goal != null && _step != null && !Special && Template(c) is { } t &&
                (NeedsGraveTarget && ((_code != "XQ002" && GraveTarget(c)) || BotTactics.IsCard(c, "WM001") || t.Colors.Contains(CardColor.Yellow)) ||
                 SealProbe && SealHelper(c) ||
                 DuelSetup && StartsDuel(c) ||
                 Grave && t.Colors.Contains(CardColor.Yellow) ||
                 _code == "JZ065" && BotTactics.IsCard(c, "XQ040") ||
                 _code is "XQ019" or "JZ042" or "XG041" && BotTactics.IsCard(c, "BH021") ||
                 goal.ColorLoyaltyRequirements.Any(r => t.Colors.Contains(r.Color)) ||
                 goal.DomainLoyaltyRequirements.Any(r => t.MagicDomains.Contains(r.Domain)));
            return hand.Where(card => !BotTactics.IsCard(card, _code) && !Support(card) && !(Grave && hand.Any(c => BotTactics.IsCard(c, _code)) &&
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
            bool OwnGoal(string uid) => snap.Zones.Concat(snap.AreaCards).Any(c => c?.Uid == uid && !c.IsHidden &&
                (c.OwnerId == seat || c.ControllerId == seat) && BotTactics.IsCard(c, _code));
            if ((DuelSetup || _setup.WinDuel) && request.RequestKind == ChoiceRequest.Kind.SelectHandCard &&
                request.SecretDuelScores is { Count: > 0 } scores && scores.Count == request.OptionUids.Count)
            {
                if (_subject && DuelShown)
                {
                    string shown = request.OptionUids.FirstOrDefault(OwnGoal);
                    _shownUid = shown;
                    if (shown == null) return normal;
                    return new ChoiceResult { RequestId = request.RequestId, SelectedUid = shown };
                }
                // Both players see only their own quoted duel values.
                int index = scores.IndexOf(_subject ? scores.Max() : scores.Min());
                return new ChoiceResult { RequestId = request.RequestId, SelectedUid = request.OptionUids[index] };
            }
            if (_setup.Mode(snap, seat, request) is { } modeChoice) return modeChoice;
            if (_setup.Holding(snap) && _code == "BH057" && request.RequestKind == ChoiceRequest.Kind.NumberInput &&
                request.SourceEffectId == "BH057_3_OpponentMayPayToDrawWhenChosenCategoryEnters" &&
                request.NumberMin == 0 && request.NumberMax == 1 && snap.Zones.Any(c => c.Uid == request.SourceUid &&
                    c.Zone == CardZone.AttachedZone && !c.IsHidden && BotTactics.IsCard(c, _code)))
                return new ChoiceResult { RequestId = request.RequestId, SelectedAmounts = { 1 } };
            if (_setup.Holding(snap) && _code == "BH057" && request.RequestKind == ChoiceRequest.Kind.ForceChoice)
            {
                if (request.SourceEffectId == "BH057_2_EachPlayerChoosesCharacterCategory" && request.OptionUids.Contains("人类"))
                    return new ChoiceResult { RequestId = request.RequestId, SelectedUid = "人类" };
            }
            if (!_subject)
            {
                if (_setup.Holding(snap) && request.RequestKind == ChoiceRequest.Kind.SelectHandCard &&
                    _setup.Choice(snap, seat, request, _code, false) is { } gift) return gift;
                if (_setup.Enabled && request.SourceEffectId == "WM090_2_InspectOrPredict" &&
                    request.RequestKind == ChoiceRequest.Kind.SelectEffectMode &&
                    snap.Zones.Any(c => c.ControllerId == 3 - seat && (c.IsCovert || c.IsPlanFaceDown)))
                {
                    foreach (int slot in AvailableModes(request))
                        if ((request.ModeOptionIndices?.ElementAtOrDefault(slot) ?? slot) == 1)
                            return new ChoiceResult { RequestId = request.RequestId, SelectedIndices = { slot } };
                }
                return normal;
            }
            if (_setup.WinDuel && request.RequestKind == ChoiceRequest.Kind.ForceChoice &&
                request.OptionUids.Contains(Script.Manager.SecretDuelRule.OwnSecretOption))
                return new ChoiceResult { RequestId = request.RequestId, SelectedUid = Script.Manager.SecretDuelRule.OwnSecretOption };
            bool Identified(string uid) => OwnGoal(uid) || DuelShown && uid != null && uid == _shownUid;
            // JC114 展示后的可选牺牲窗携带模板号。仍须核对本席刚发动的具体实例、效果及窗口类型。
            bool sacrifice = _code == "JC114" && Submitted && request.RequestKind == ChoiceRequest.Kind.NumberInput &&
                request.SourceUid != null && snap.Zones.Any(c => c.Uid == _submittedSourceUid && !c.IsHidden &&
                    c.ControllerId == seat && c.Zone == CardZone.AreaZone && c.TemplateUid == request.SourceUid &&
                    BotTactics.IsCard(c, _code));
            bool ownEffect = Effect != null && request.SourceEffectId == Effect &&
                (Identified(request.SourceUid) || request.SourceUid != null && request.SourceUid == _submittedSourceUid || sacrifice);
            // 打出前的横置、牺牲费用窗只有来源实例，效果尚未入栈。
            bool playCost = (_code is "CQ003" or "BQ013" or "JZ036" ||
                _code == "JZ020" && request.HandCardsPurpose == ChoiceRequest.HandCardsPurposes.PlaySacrifice) &&
                Submitted && request.SourceUid == _submittedSourceUid &&
                request.SourceEffectId == null && request.RequestKind == ChoiceRequest.Kind.SelectHandCards;
            if (_setup.Choice(snap, seat, request, _code, ownEffect || playCost,
                _code == "JZ036" ? Selected.Args?.ElementAtOrDefault(2) : null) is { } prepared) return prepared;
            if (_setup.Enabled && ownEffect)
            {
                if (request.RequestKind == ChoiceRequest.Kind.ForceChoice && request.OptionUids.Contains("__optpay_yes"))
                    return new ChoiceResult { RequestId = request.RequestId, SelectedUid = "__optpay_yes" };
                if (_code == "JC114" && request.RequestKind == ChoiceRequest.Kind.NumberInput &&
                    request.NumberMin == 0 && request.NumberMax == 1)
                    return new ChoiceResult { RequestId = request.RequestId, SelectedAmounts = { 1 } };
                if (request.RequestKind == ChoiceRequest.Kind.SelectHandCard && request.CardLoss == ChoiceLossKind.Discard &&
                    request.SecretDuelScores is not { Count: > 0 } && normal.Cancelled &&
                    request.OptionUids.FirstOrDefault(uid => snap.Zones.Any(c => c.Uid == uid &&
                        c.Zone == CardZone.Hand && !c.IsHidden && c.OwnerId == seat)) is { } cost)
                    return new ChoiceResult { RequestId = request.RequestId, SelectedUid = cost };
            }
            if (Effect != null && request.SourceEffectId == Effect && Identified(request.SourceUid) &&
                request.RequestKind == ChoiceRequest.Kind.ForceChoice && request.OptionalActionVerb >= 0 &&
                request.OptionUids.Contains(Script.Manager.EffectEngine.DirectAskYesUid))
                return new ChoiceResult { RequestId = request.RequestId, SelectedUid = Script.Manager.EffectEngine.DirectAskYesUid };
            if (_code == "JZ065" && Submitted && request.RequestKind == ChoiceRequest.Kind.SelectTarget &&
                request.OptionUids?.FirstOrDefault(uid => uid == _submittedSourceUid && OwnGoal(uid)) is { } host &&
                request.SourceEffectId is "XQ040_1_DrawThenSealHandOnTarget" or "WM067_3_QuickSealOntoIconCharacter")
                return new ChoiceResult { RequestId = request.RequestId, SelectedUid = host };
            if (_code == "XQ035" && Grave && request.RequestKind == ChoiceRequest.Kind.SelectHandCard &&
                request.CardLoss == ChoiceLossKind.Discard && request.SecretDuelScores is not { Count: > 0 } &&
                snap.Zones.Any(c => c.Zone == CardZone.Graveyard && c.OwnerId == seat && OwnGoal(c.Uid)) &&
                request.OptionUids.FirstOrDefault(uid => !OwnGoal(uid) && snap.Zones.Any(c => c.Uid == uid &&
                    c.OwnerId == seat && c.Zone == CardZone.Hand &&
                    Template(c)?.CategoryFlag.HasFlag(CardCategory.Character) == true)) is { } companion)
                return new ChoiceResult { RequestId = request.RequestId, SelectedUid = companion };
            if (NeedsGraveTarget && request.RequestKind == ChoiceRequest.Kind.SelectHandCard &&
                request.CardLoss == ChoiceLossKind.Discard && request.SecretDuelScores is not { Count: > 0 } &&
                request.OptionUids.FirstOrDefault(uid => snap.Zones.Any(c => c?.Uid == uid && c.OwnerId == seat &&
                    c.Zone == CardZone.Hand && GraveTarget(c))) is { } material)
                return new ChoiceResult { RequestId = request.RequestId, SelectedUid = material };
            if (request.RequestKind == ChoiceRequest.Kind.SelectHandCard && request.SecretDuelScores is not { Count: > 0 } &&
                (Zone == "SealedZone" && request.CardLoss == ChoiceLossKind.Seal ||
                    Zone is "Graveyard" or "HeadquartersZone" && request.CardLoss == ChoiceLossKind.Discard) &&
                request.OptionUids.FirstOrDefault(OwnGoal) is { } discard)
                return new ChoiceResult { RequestId = request.RequestId, SelectedUid = discard };
            if (IsTrigger && request.RequestKind == ChoiceRequest.Kind.SelectTriggerOrder)
            {
                for (int i = 0; i < request.OptionUids.Count; i++)
                    if (request.OptionEffectIds?.ElementAtOrDefault(i) == Effect && Identified(request.OptionUids[i]))
                    {
                        _submittedSourceUid = request.OptionUids[i];
                        if (!normal.SelectedIndices.Contains(i)) normal.SelectedIndices.Add(i);
                        normal.Cancelled = false;
                    }
                return normal;
            }
            if (IsTrigger && request.SourceEffectId == Effect && Identified(request.SourceUid)) _submittedSourceUid = request.SourceUid;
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
                if (_code == "XQ002" && _step == "play" && request.OptionPlayerIds is { Count: > 0 } players)
                {
                    int who = players.FirstOrDefault(id => id is 1 or 2 && snap.Zones.Any(c =>
                        c.Zone == CardZone.Graveyard && c.ZoneOwnerId == id && !c.IsHidden));
                    if (who > 0) return new ChoiceResult { RequestId = request.RequestId, SelectedPlayerId = who };
                }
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
            if (!CanPlanAction(snap, seat) || snap.View?.ViewerPlayerId != seat) return normal;
            if (_subject && _setup.Combo && _step == "activate" && !Submitted &&
                snap.View.ActivationAbilities != null)
                foreach (var quote in snap.View.ActivationAbilities)
                    if (quote.EffectId == Effect && !quote.Activatable && !string.IsNullOrEmpty(quote.BlockReason))
                        GateReasons[quote.BlockReason] = GateReasons.GetValueOrDefault(quote.BlockReason) + 1;
            // 秘社衍生物只能通过真实秘社选项产生，不能作为主牌加入构筑。
            if (_subject && Branch != null && _code is "LC006" or "JZ042")
            {
                string effect = _code == "LC006" ? "MSLC05_1_GenerateDuskRealmToken" : "MSJZ03_2_PendulumPriest";
                var summon = offers.FirstOrDefault(o => o.Action.Kind == Kind.ActivateAbility &&
                    o.Action.Args?.ElementAtOrDefault(1) == effect).Action;
                if (summon.Key != null) return Pick(summon);
            }
            // 原牌打出后，通过同席公开可选的封印动作等待状态触发，不直接设置封印数或翻面。
            if (Submitted && _subject && _code == "JZ065" && _step == "play" && snap.TurnCount <= 12 &&
                snap.Zones.Any(c => c?.Uid == _submittedSourceUid && c.Zone == CardZone.AreaZone &&
                    c.ControllerId == seat && !c.IsHidden && !c.IsCovert && !c.IsTransformed))
            {
                bool Hypnotist(string uid) => snap.Zones.Any(c => c.Uid == uid && c.OwnerId == seat &&
                    !c.IsHidden && BotTactics.IsCard(c, "XQ040"));
                var seal = offers.FirstOrDefault(o => o.Action.Kind == Kind.ActivateAbility &&
                    o.Action.Args?.ElementAtOrDefault(1) is "XQ040_1_DrawThenSealHandOnTarget" or "WM067_3_QuickSealOntoIconCharacter" &&
                    o.Action.Args.Contains(_submittedSourceUid)).Action;
                if (seal.Key != null) return Pick(seal);
                var action = offers.FirstOrDefault(o => o.Action.Kind == Kind.PlayCard && Hypnotist(o.Action.Args[0])).Action;
                if (action.Key != null) return Pick(action);
                var resource = offers.FirstOrDefault(o => o.Action.Kind == Kind.EstablishAsset && !Hypnotist(o.Action.Args[0])).Action;
                if (resource.Key != null) return Pick(resource);
                var wait = offers.FirstOrDefault(o => o.Action.Kind == Kind.Pass).Action;
                return Pick(wait);
            }
            // 组合正例保留已声明目标；普通 BOT 和自然响应对照仍走原选择。
            if (Submitted && _subject && _setup.Combo && snap.Stack.Any(e => e.SourceUid == _submittedSourceUid))
            {
                var wait = offers.FirstOrDefault(o => o.Action.Kind == Kind.Pass).Action;
                if (wait.Key != null) return Pick(wait);
            }
            if (Submitted) return normal;
            var visible = snap.Zones.Concat(snap.AreaCards).Where(c => c?.Uid != null && !c.IsHidden)
                .DistinctBy(c => c.Uid).ToDictionary(c => c.Uid);
            ZoneCardRef Source(PlannedAction a) => a.Args is { Length: > 0 } ? visible.GetValueOrDefault(a.Args[0]) : null;
            // 仅任务席的目标牌可以越过收益筛选。协作席和其他牌沿用实际竞技候选，
            // 否则会过早空放光能盾等响应牌，改变摸牌和回合进程。
            var choices = offers.Where(o => double.IsFinite(o.Score) || _subject && BotTactics.IsCard(Source(o.Action), _code)
                    || _setup.Keep(Source(o.Action)))
                .OrderByDescending(o => o.Score).Select(o => o.Action).ToArray();
            var pass = choices.FirstOrDefault(a => a.Kind == Kind.Pass);
            PlannedAction Pick(PlannedAction a)
            {
                if (a.Key == null) return normal;
                if (a.Key != normal.Key) Overrides++;
                return a;
            }
            if (_setup.Enabled && _setup.Next(snap, seat, _code, choices, Source, pass) is { } step)
                return Pick(step);
            if (!_subject)
            {
                // Cooperate only on public information. Supply a spell or a printed blade character,
                // then allow the goal to resolve without a second counterspell.
                if (snap.Stack?.Any(e => e != null && !e.PlayFaceDown && !e.FaceDown &&
                    e.SourceTemplateUid?.StartsWith(_code + "_", StringComparison.Ordinal) == true) == true)
                    return Pick(pass);
                if (_buildTurns > 0 && snap.TurnCount <= _buildTurns && pass.Key != null &&
                    (_code == "JZ065" || !snap.Zones.Any(c => c?.ControllerId == 3 - seat && !c.IsHidden && !c.IsCovert &&
                        c.Zone is CardZone.AreaZone or CardZone.AttachedZone && BotTactics.IsCard(c, _code))))
                {
                    if (_uncover && _supply is TargetKind.Character or TargetKind.Covert)
                    {
                        // 对方卡背的所在地区是公开信息。不要读取其模板，也不冒用对方的窗口。
                        var locations = snap.Zones.Where(c => c?.Zone == CardZone.AreaZone && c.IsCovert &&
                            c.ControllerId == 3 - seat).Select(c => c.ZoneDetailId).ToHashSet();
                        var visitor = choices.FirstOrDefault(a => locations.Contains(a.Args?.ElementAtOrDefault(1)) &&
                            (_supply == TargetKind.Covert ? a.Kind == Kind.DeployCovert :
                            a.Kind == Kind.PlayCard && Template(Source(a))?.CategoryFlag.HasFlag(CardCategory.Character) == true));
                        if (visitor.Key != null) return Pick(visitor);
                    }
                    var invest = choices.FirstOrDefault(a => a.Kind == Kind.EstablishAsset);
                    if (invest.Key != null) return Pick(invest);
                    if (_supply == TargetKind.Character && !snap.Zones.Any(c => c?.ControllerId == seat &&
                        c.Zone == CardZone.AreaZone && Template(c)?.CategoryFlag.HasFlag(CardCategory.Character) == true))
                    {
                        var body = choices.FirstOrDefault(a => a.Kind == Kind.PlayCard &&
                            Template(Source(a))?.CategoryFlag.HasFlag(CardCategory.Character) == true);
                        if (body.Key != null) return Pick(body);
                    }
                    return Pick(pass);
                }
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
                if (_step == "play" && _code == "XQ002" &&
                    !visible.Values.Any(c => c.Zone == CardZone.Graveyard)) return false;
                if (_step == "play" && _code == "XQ045" && !snap.Zones.Any(c => c.Zone == CardZone.SealedZone &&
                    c.SealedByUid != null && c.SealedByUid == a.Args.ElementAtOrDefault(2))) return false;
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
            int Priority(PlannedAction a) => !Special ? 1 + _setup.Priority(a, snap, seat) : _code switch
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
            // 对抗结束的展示能力要把目标留在手中，胜利监听者则须先进入自己的生效区。
            if (DuelSetup && visible.Values.Any(c => BotTactics.IsCard(c, _code) &&
                (DuelShown ? c.Zone == CardZone.Hand && c.OwnerId == seat :
                    c.Zone.ToString() == Zone && c.ControllerId == seat && !c.IsCovert)))
            {
                bool Keep(ZoneCardRef c) => StartsDuel(c) || BotTactics.IsCard(c, _code);
                var play = choices.FirstOrDefault(a => a.Kind == Kind.PlayCard && StartsDuel(Source(a)) &&
                    !BotTactics.IsCard(Source(a), _code));
                if (play.Key != null) return Pick(play);
                var invest = choices.FirstOrDefault(a => a.Kind == Kind.EstablishAsset && !Keep(Source(a)));
                if (invest.Key != null) return Pick(invest);
                if (DuelShown && snap.TurnCount <= 8) return Pick(pass);
            }
            // 只用本席可见状态与服务端提供的候选搭建封印。先让旁观者到场，再封印另一张牌。
            if (SealProbe && visible.Values.Any(c => c.ControllerId == seat && BotTactics.IsCard(c, _code) &&
                c.Zone == (_code == "WM066" ? CardZone.AreaZone : CardZone.Hand) && !c.IsCovert))
            {
                var build = choices.FirstOrDefault(a => a.Kind == Kind.EstablishAsset && !SealHelper(Source(a)) &&
                    !BotTactics.IsCard(Source(a), _code));
                if (build.Key != null) return Pick(build);
                if (!snap.Zones.Any(c => c.Zone == CardZone.SealedZone && c.SealedByUid != null &&
                    visible.GetValueOrDefault(c.SealedByUid)?.ControllerId == seat) || IsTrigger)
                {
                    var seal = offers.FirstOrDefault(o => o.Action.Kind == Kind.ActivateAbility &&
                        o.Action.Args.ElementAtOrDefault(1) is "XQ040_1_DrawThenSealHandOnTarget" or "WM067_3_QuickSealOntoIconCharacter" &&
                        o.Action.Args.ElementAtOrDefault(2) is { } uid && visible.GetValueOrDefault(uid)?.ControllerId == seat &&
                        !snap.Stack.Any(e => e.SourceUid == o.Action.Args[0])).Action;
                    if (seal.Key != null && (_code != "XQ045" || visible.Values.Count(c =>
                        c.Zone == CardZone.Hand && c.OwnerId == seat) > 1)) return Pick(seal);
                    var setup = choices.FirstOrDefault(a => a.Kind == Kind.PlayCard && SealHelper(Source(a)));
                    if (setup.Key != null) return Pick(setup);
                }
                if (snap.TurnCount <= 10) return Pick(pass);
            }
            if (NeedsGraveTarget && visible.Values.Any(c => c.Zone == CardZone.Hand && c.OwnerId == seat &&
                BotTactics.IsCard(c, _code)) && !visible.Values.Any(c => c.Zone == CardZone.Graveyard &&
                c.ZoneOwnerId == seat && GraveTarget(c)))
            {
                var student = choices.FirstOrDefault(a => a.Kind == Kind.PlayCard && BotTactics.IsCard(Source(a), "WM001"));
                if (student.Key != null && visible.Values.Any(c => c.Zone == CardZone.Hand && c.OwnerId == seat && GraveTarget(c)))
                    return Pick(student);
                var support = choices.Where(a => a.Kind == Kind.EstablishAsset && !BotTactics.IsCard(Source(a), "WM001") &&
                    !BotTactics.IsCard(Source(a), _code) && !GraveTarget(Source(a)))
                    .OrderByDescending(a => Template(Source(a))?.Colors.Contains(CardColor.Yellow) == true).FirstOrDefault();
                if (support.Key != null) return Pick(support);
            }
            if (Grave && visible.Values.Any(c => c.OwnerId == seat && BotTactics.IsCard(c, _code)))
            {
                bool buried = visible.Values.Any(c => c.OwnerId == seat && c.Zone.ToString() == Zone && BotTactics.IsCard(c, _code));
                if (buried && _code == "XQ035" && !visible.Values.Any(c => c.Zone == CardZone.Graveyard &&
                    c.OwnerId == seat && !BotTactics.IsCard(c, _code) &&
                    Template(c)?.CategoryFlag.HasFlag(CardCategory.Character) == true))
                {
                    var drawDiscard = choices.FirstOrDefault(a => a.Kind == Kind.PlayCard && BotTactics.IsCard(Source(a), "WM001"));
                    if (drawDiscard.Key != null) return Pick(drawDiscard);
                    var wait = choices.FirstOrDefault(a => a.Kind == Kind.Pass);
                    if (wait.Key != null && snap.TurnCount <= 10) return Pick(wait);
                }
                bool Need(ZoneCardRef c) => buried ? _code == "CQ031" && (BotTactics.IsCard(c, "WM083") ||
                        BotTactics.IsCard(c, "BH051") || BotTactics.IsCard(c, "BQ102")) :
                    BotTactics.IsCard(c, "WM001") || BotTactics.IsCard(c, "BH006") || BotTactics.IsCard(c, "JC130");
                var setup = choices.FirstOrDefault(a => Need(Source(a)) && (a.Kind == Kind.PlayCard ||
                    a.Kind == Kind.ActivateAbility && a.Args.ElementAtOrDefault(1)?.Contains("MysticGambit") == true));
                if (setup.Key != null) return Pick(setup);
                var supply = choices.Where(a => a.Kind == Kind.EstablishAsset && !Need(Source(a)) && !BotTactics.IsCard(Source(a), _code))
                    .OrderByDescending(a => !buried && Template(Source(a))?.Colors.Contains(CardColor.Yellow) == true).FirstOrDefault();
                if (supply.Key != null) return Pick(supply);
                if (buried && _code == "BH044")
                {
                    var host = choices.FirstOrDefault(a => a.Kind == Kind.PlayCard &&
                        Template(Source(a))?.CategoryFlag.HasFlag(CardCategory.Character) == true);
                    if (host.Key != null) return Pick(host);
                }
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
                if (_setup.Holding(snap) && visible.Values.Any(c => c.ControllerId == seat &&
                    c.Zone is CardZone.AreaZone or CardZone.AttachedZone && !c.IsCovert && BotTactics.IsCard(c, _code)))
                {
                    var fund = choices.FirstOrDefault(a => a.Kind == Kind.EstablishAsset &&
                        !_setup.Keep(Source(a)) && !BotTactics.IsCard(Source(a), _code));
                    return Pick(fund.Key != null ? fund : pass);
                }
                bool Setup(PlannedAction a)
                {
                    if (!BotTactics.IsCard(Source(a), _code)) return false;
                    if (Zone == "AssetZone") return a.Kind == Kind.EstablishAsset;
                    if (DuelShown || Zone == "DeckRegistered") return false;
                    if (_step == "reveal" || Ambush || _uncover)
                        return a.Kind == Kind.DeployCovert && !visible.Values.Any(c => c.IsCovert &&
                            c.ControllerId == seat && BotTactics.IsCard(c, _code)) ||
                            IsTrigger && a.Kind == Kind.RevealCovert;
                    if (Zone is "AreaZone" or "AttachedZone" or "Graveyard" || _step == "trigger")
                        return a.Kind is Kind.PlayCard or Kind.RevealCovert ||
                            a.Kind == Kind.DeployCovert && Template(Source(a))?.CannotBePlayedNormally == true;
                    return false;
                }
                var setup = choices.Where(Setup).OrderByDescending(a => _setup.Priority(a, snap, seat)).ThenByDescending(a =>
                    _uncover && a.Kind == Kind.DeployCovert && visible.Values.Any(c =>
                        c.Zone == CardZone.AreaZone && c.ControllerId == 3 - seat &&
                        c.ZoneDetailId == a.Args.ElementAtOrDefault(1))).FirstOrDefault();
                if (setup.Key != null)
                {
                    _submittedSourceUid = setup.Args[0];
                    return Pick(setup);
                }
            }
            var held = visible.Values.FirstOrDefault(c => (c.Zone is CardZone.Hand or CardZone.CoreZone ||
                (_step is "activate" or "reveal" or "advance" || Ambush || _uncover) && c.Zone.ToString() == Zone) &&
                (c.ZoneOwnerId == seat || c.Zone == CardZone.AreaZone && c.ControllerId == seat) &&
                BotTactics.IsCard(c, _code));
            if (held == null)
                return normal;
            var assets = choices.Where(a => a.Kind == Kind.EstablishAsset &&
                    !_setup.Keep(Source(a)) &&
                (!BotTactics.IsCard(Source(a), _code) || _code == "CQ029" && Source(a).Uid != held.Uid) &&
                !(SealProbe && SealHelper(Source(a))) &&
                !(DuelSetup && StartsDuel(Source(a))) &&
                !(NeedsGraveTarget && BotTactics.IsCard(Source(a), "WM001")) &&
                !(_code == "JZ065" && BotTactics.IsCard(Source(a), "XQ040")) &&
                !(_code is "XQ019" or "JZ042" or "XG041" && BotTactics.IsCard(Source(a), "BH021")));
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
                // 支付、目标和来源都由本席实际报价决定，准备动作不作为目标命中。
                bool Helper(PlannedAction a)
                {
                    var source = Source(a);
                    if (source == null || BotTactics.IsCard(source, _code)) return false;
                    if (_code is "XQ009" or "BQ020") return a.Kind == Kind.DeployCovert;
                    if (a.Kind != Kind.PlayCard) return false;
                    if (_code is "XQ019" or "XG041" or "JZ042")
                        return BotTactics.IsCard(source, "BH021") || BotTactics.IsCard(source, "BH023");
                    if (Template(held)?.RequiresCoreLoyalty == true || _code is "BQ048" or "BQ049" or "BQ050" or "CQ039")
                        return source.Zone == CardZone.CoreZone;
                    return false;
                }
                var helper = choices.FirstOrDefault(Helper);
                if (helper.Key != null) return Pick(helper);
                // Supply a visible host when needed. Otherwise preserve the budget for the next legal window.
                if (Template(held) is { } t && (_code == "WM086" || t.CategoryFlag.HasFlag(CardCategory.Attachment) ||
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
