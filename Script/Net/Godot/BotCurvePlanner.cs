using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;

namespace Script.Net.Godot
{
    [Flags]
    internal enum BotPlanOptions : long
    {
        None = 0, PreserveDraw = 1, CombatReveal = 2, Race = 4, PlannedAmbush = 8, SweepOnly = 16,
        Spare = 32, Redraw = 64, Keep = 128, ProtectAsset = 256, ProtectStar = 512, Tempo = 1024,
        StagedReveal = 2048, SecondSpare = 4096, HostSafety = 8192, DuelBudget = 16384, OpeningOnly = 32768, DuelStakes = 65536, Recycle = 131072, Patient = 262144, OpeningReveal = 524288,
        Street = 1 << 20, Answer = 1 << 21, Boxer = 1 << 22,
        Renown = Street | Answer | Boxer,
        Angel = 1 << 23,
        AnglicanScore = 1 << 24,
        AnglicanOrder = 1 << 25,
        AngelTenure = 1 << 26, AngelShield = 1 << 27, AngelCover = 1 << 28, AngelSupport = 1 << 29,
        AnglicanBase = Angel | AnglicanScore,
        ProtectInvestigator = 1 << 30,
        Funding = 1L << 31,
        PreserveAnswers = 1L << 32, DistrictRace = 1L << 33, AnswerTiming = 1L << 34,
        SpellElder = 1L << 35, SpellPeace = 1L << 36, AnglicanPivot = 1L << 37,
        SpellYellow = 1L << 38, SpellKeepCurse = 1L << 39,
        SpellReserve = 1L << 40, SpellDivine = 1L << 41, SpellStar = 1L << 42, SpellWheel = 1L << 43,
        RelicOpening = 1L << 44, RelicSearch = 1L << 45, RelicPlay = 1L << 46, RelicDiscard = 1L << 47,
        PeaceAsset = 1L << 49, SilverBudget = 1L << 50, SilverBackup = 1L << 51,
        SilverRedirect = 1L << 54,
        DefendPower = 1L << 55, DefendAnswer = 1L << 56, DefendCover = 1L << 57,
        MajorBudget = 1L << 58, MajorMemory = 1L << 59, MajorAlternative = 1L << 60, MajorAsset = 1L << 61, MajorDenial = 1L << 62,
        ForceWindow = 1L << 63,
        SilverLane = 1L << 52, SilverEntry = 1L << 53,
        SilverBase = RelicPair | SilverBudget | SilverBackup,
        SilverDevelopment = SilverLane | SilverEntry,
        SilverTrials = PeaceAsset | SilverBudget | SilverBackup,
        RelicNeedsCurse = 1L << 48,
        RelicPair = SpellPair | SpellReserve | RelicOpening | RelicDiscard,
        RelicCombined = RelicOpening | RelicSearch | RelicPlay | RelicDiscard,
        SpellPair = SpellYellow | SpellKeepCurse,
        RenownResource = Renown | HostSafety | Funding,
        PatientEyes = HostSafety | Recycle | Patient | ProtectInvestigator,
        Access = Redraw | Keep | ProtectAsset | ProtectStar
    }

    /// <summary>Value the next affordable board plays from the current player's perspective.
    /// A projection changes scores only. After each command we wait for a new legal view.</summary>
    internal sealed partial class BotCurvePlanner
    {
        internal const string Version = "curve-v1";
        internal static SurvivalTrial SurvivalOptions(string strategy) => strategy switch
        {
            "spell-mobile" => SurvivalTrial.Maneuver,
            "spell-shield-start" => SurvivalTrial.Shield,
            "spell-mobile-shield" => SurvivalTrial.Maneuver | SurvivalTrial.Shield,
            "spell-peace-end" => SurvivalTrial.Peace,
            "spell-survival" => SurvivalTrial.Maneuver | SurvivalTrial.Shield | SurvivalTrial.Peace,
            _ => SurvivalTrial.None
        };

        internal static BotPlanOptions Options(string version) => version switch
        {
            "spell-yellow" => BotPlanOptions.SpellYellow,
            "spell-keep-curse" => BotPlanOptions.SpellKeepCurse,
            "spell-curse-pair" => BotPlanOptions.SpellPair,
            "spell-reserve" => BotPlanOptions.SpellPair | BotPlanOptions.SpellReserve,
            "spell-opening" => BotPlanOptions.SpellPair | BotPlanOptions.SpellReserve | BotPlanOptions.RelicOpening,
            "spell-search" => BotPlanOptions.SpellPair | BotPlanOptions.SpellReserve | BotPlanOptions.RelicSearch,
            "spell-third" => BotPlanOptions.SpellPair | BotPlanOptions.SpellReserve | BotPlanOptions.RelicPlay,
            "spell-discard" => BotPlanOptions.SpellPair | BotPlanOptions.SpellReserve | BotPlanOptions.RelicDiscard,
            "spell-silver-redirect" => BotPlanOptions.SilverBase | BotPlanOptions.SilverRedirect,
            "spell-defend-hold" => BotPlanOptions.SilverBase | BotPlanOptions.DefendPower | BotPlanOptions.DefendCover,
            "spell-defend-power" => BotPlanOptions.SilverBase | BotPlanOptions.DefendPower,
            "spell-defend-answer" => BotPlanOptions.SilverBase | BotPlanOptions.DefendAnswer,
            "spell-defend-both" => BotPlanOptions.SilverBase | BotPlanOptions.DefendPower | BotPlanOptions.DefendAnswer,
            var trial when SurvivalOptions(trial) != SurvivalTrial.None => BotPlanOptions.SilverBase | BotPlanOptions.ForceWindow,
            "spell-force-window" => BotPlanOptions.SilverBase | BotPlanOptions.ForceWindow,
            "spell-force-route" => BotPlanOptions.SilverBase | BotPlanOptions.ForceWindow |
                BotPlanOptions.MajorBudget | BotPlanOptions.MajorMemory | BotPlanOptions.MajorAlternative | BotPlanOptions.MajorDenial,
            "spell-major-denial" => BotPlanOptions.SilverBase | BotPlanOptions.MajorBudget |
                BotPlanOptions.MajorMemory | BotPlanOptions.MajorDenial,
            "spell-major-asset" => BotPlanOptions.SilverBase | BotPlanOptions.MajorBudget |
                BotPlanOptions.MajorMemory | BotPlanOptions.MajorAsset,
            "spell-major-alternative" => BotPlanOptions.SilverBase | BotPlanOptions.MajorBudget |
                BotPlanOptions.MajorMemory | BotPlanOptions.MajorAlternative,
            "spell-major-budget" => BotPlanOptions.SilverBase | BotPlanOptions.MajorBudget,
            "spell-major-memory" => BotPlanOptions.SilverBase | BotPlanOptions.MajorBudget | BotPlanOptions.MajorMemory,
            "spell-silver-base" => BotPlanOptions.SilverBase,
            "spell-silver-lane" => BotPlanOptions.SilverBase | BotPlanOptions.SilverLane,
            "spell-silver-entry" => BotPlanOptions.SilverBase | BotPlanOptions.SilverEntry,
            "spell-silver-space" => BotPlanOptions.SilverBase | BotPlanOptions.SilverDevelopment,
            "spell-asset-peace" => BotPlanOptions.RelicPair | BotPlanOptions.PeaceAsset,
            "spell-silver-budget" => BotPlanOptions.RelicPair | BotPlanOptions.SilverBudget,
            "spell-silver-backup" => BotPlanOptions.RelicPair | BotPlanOptions.SilverBackup,
            "spell-silver-all" => BotPlanOptions.RelicPair | BotPlanOptions.SilverTrials,
            "spell-relic-pair" => BotPlanOptions.RelicPair,
            "spell-relic-curse" => BotPlanOptions.RelicPair | BotPlanOptions.RelicNeedsCurse,
            "spell-combined" => BotPlanOptions.SpellPair | BotPlanOptions.SpellReserve | BotPlanOptions.RelicCombined,
            "spell-wheel" => BotPlanOptions.SpellPair | BotPlanOptions.SpellReserve | BotPlanOptions.SpellWheel,
            "spell-reserve-star" => BotPlanOptions.SpellPair | BotPlanOptions.SpellReserve | BotPlanOptions.SpellStar,
            "spell-reserve-divine" => BotPlanOptions.SpellPair | BotPlanOptions.SpellReserve | BotPlanOptions.SpellDivine,
            "spell-elder" => BotPlanOptions.SpellElder,
            "spell-peace" => BotPlanOptions.SpellPeace,
            "answer-timing-v1" => BotPlanOptions.AnswerTiming,
            "angel-v1" => BotPlanOptions.Angel,
            "angel-score" => BotPlanOptions.Angel | BotPlanOptions.AnglicanScore,
            "angel-order" => BotPlanOptions.Angel | BotPlanOptions.AnglicanScore | BotPlanOptions.AnglicanOrder,
            "angel-pivot" => BotPlanOptions.AnglicanBase | BotPlanOptions.AngelTenure | BotPlanOptions.AnglicanPivot,
            "angel-tenure" => BotPlanOptions.AnglicanBase | BotPlanOptions.AngelTenure,
            "angel-shield" => BotPlanOptions.AnglicanBase | BotPlanOptions.AngelShield,
            "angel-cover" => BotPlanOptions.AnglicanBase | BotPlanOptions.AngelCover,
            "angel-support" => BotPlanOptions.AnglicanBase | BotPlanOptions.AngelSupport,
            "renown-street" => BotPlanOptions.Street,
            "renown-answer" => BotPlanOptions.Street | BotPlanOptions.Answer,
            "renown-boxer" => BotPlanOptions.Boxer,
            "renown-v1" => BotPlanOptions.Renown,
            "renown-elite" => BotPlanOptions.Renown | BotPlanOptions.HostSafety,
            "renown-resource" => BotPlanOptions.RenownResource,
            "renown-answers" => BotPlanOptions.RenownResource | BotPlanOptions.PreserveAnswers,
            "renown-districts" => BotPlanOptions.RenownResource | BotPlanOptions.DistrictRace,
            "renown-victory" => BotPlanOptions.RenownResource | BotPlanOptions.PreserveAnswers | BotPlanOptions.DistrictRace,
            "curve-window" => BotPlanOptions.Spare | BotPlanOptions.StagedReveal,
            "curve-flex" => BotPlanOptions.Spare | BotPlanOptions.StagedReveal | BotPlanOptions.SecondSpare,
            "curve-open-eye" => BotPlanOptions.HostSafety | BotPlanOptions.OpeningOnly | BotPlanOptions.OpeningReveal,
            "curve-basic" => BotPlanOptions.HostSafety | BotPlanOptions.OpeningOnly,
            "curve-basic-patient" => BotPlanOptions.PatientEyes | BotPlanOptions.OpeningOnly,
            "curve-patient-eye" or BotTactics.KeeperEyes or BotTactics.KeeperTrial or BotTactics.KeeperSetupTrial or BotTactics.MageTrial or BotTactics.ModernBell or BotTactics.MageVersion or BotTactics.SilencerVersion => BotPlanOptions.PatientEyes,
            "curve-stakes" => BotPlanOptions.HostSafety | BotPlanOptions.DuelStakes,
            "curve-host-duel" => BotPlanOptions.HostSafety | BotPlanOptions.DuelBudget,
            "curve-patient" => BotPlanOptions.HostSafety | BotPlanOptions.Recycle | BotPlanOptions.Patient,
            "curve-recycle" => BotPlanOptions.HostSafety | BotPlanOptions.Recycle,
            "curve-host" => BotPlanOptions.HostSafety,
            "curve-v4" => BotPlanOptions.Spare | BotPlanOptions.StagedReveal | BotPlanOptions.SecondSpare | BotPlanOptions.HostSafety,
            "curve-redraw" => BotPlanOptions.Redraw,
            "curve-keep" => BotPlanOptions.Keep,
            "curve-asset" => BotPlanOptions.ProtectAsset,
            "curve-star" => BotPlanOptions.ProtectStar,
            "curve-tempo" => BotPlanOptions.Tempo,
            "curve-spare" => BotPlanOptions.Spare,
            "curve-access" => BotPlanOptions.Access,
            "curve-v3" => BotPlanOptions.Spare | BotPlanOptions.Access,
            "curve-tenure" => BotPlanOptions.PreserveDraw,
            "curve-covert" => BotPlanOptions.CombatReveal,
            "curve-both" => BotPlanOptions.PreserveDraw | BotPlanOptions.CombatReveal,
            "curve-race" => BotPlanOptions.PreserveDraw | BotPlanOptions.Race,
            "curve-ambush" => BotPlanOptions.CombatReveal | BotPlanOptions.PlannedAmbush,
            "curve-sweep" => BotPlanOptions.CombatReveal | BotPlanOptions.PlannedAmbush | BotPlanOptions.SweepOnly,
            "curve-v2" => BotPlanOptions.PreserveDraw | BotPlanOptions.CombatReveal |
                BotPlanOptions.Race | BotPlanOptions.PlannedAmbush,
            _ => BotPlanOptions.None
        };

        internal static bool IsCurve(string version) => version == Version || Options(version) != BotPlanOptions.None;
        private sealed record Held(string Uid, PlayerCardData Card, int Price, bool Asset)
        {
            internal bool Body => (Card.CategoryFlag & CardCategory.CharacterOrAttachment) != 0 &&
                !Card.CannotBePlayedNormally && !Card.PlayFromGraveyardOnly && Card.Cost >= 0;
            internal bool Eye => Body && Card.Investigation > 0;
            internal bool Accelerator => Card.UID?.StartsWith("JC042_", StringComparison.Ordinal) == true;
            internal bool Discountable => Card.Organization == "鸣钟教派" || Card.MagicDomains.Contains(MagicDomain.Blood);
            internal bool Finisher => Body && Card.Cost >= 5 && (Card.Power >= 2 || Card.Investigation +
                Card.FirstStrikeInvestigation >= 2 || Card.Strength >= 3);
        }

        private readonly GameSnapshot _snapshot;
        private readonly Held[] _hand;
        private readonly Held[] _goals;
        private readonly PlayerCardData[] _future;
        private readonly PlayerCardData[] _assets;
        private readonly int _mana;
        private readonly bool _threat, _engine, _accelerator;
        private readonly BotPlanOptions _options;
        private readonly double _scale;
        private readonly Dictionary<string, double> _retained = new();

        // Resolve only the submitted, unordered list. No access to live deck instances or draw order.
        internal static PlayerCardData[] PrintedGoals(string deckJson) => DeckListLoader.LoadFromText(deckJson).Cards
            .Select(c => CardTemplateLookup.ResolveByUid(System.IO.Path.GetFileNameWithoutExtension(c.TemplatePath)) as PlayerCardData)
            .Where(c => c != null && new Held(null, c, c.Cost, false).Finisher)
            .DistinctBy(c => c.UID).OrderBy(c => c.Cost).ThenBy(c => c.UID, StringComparer.Ordinal).Take(6).ToArray();

        private static Held[] ReadHand(IEnumerable<ZoneCardRef> hand, BotBrain.ActionContext context) =>
            hand.Where(c => c is { IsHidden: false, Uid: not null })
                .Select(c => (c.Uid, Card: context.TemplateOf(c.Uid)))
                .Where(x => x.Card != null)
                .Select(x => new Held(x.Uid, x.Card, context.PlayCost?.Invoke(x.Uid) ?? x.Card.Cost,
                    context.CanEstablish?.Invoke(x.Uid) ?? (!x.Card.IsTaskArea &&
                        !x.Card.HasUnconditionalInherentKeyword("非资产")))).ToArray();

        private static bool AttachmentRisk(GameSnapshot snap, int seat)
        {
            // This is a prior based on a public council, never a claim about a hidden hand.
            var council = snap.Zones?.FirstOrDefault(c => c is { Zone: CardZone.CouncilZone,
                IsHidden: false, IsCovert: false, TemplateUid: not null } && c.ControllerId == 3 - seat);
            if (council == null || CardTemplateLookup.ResolveByUid(council.TemplateUid) is not CouncilCardData info)
                return false;
            var colors = info.Colors.Where(c => c != CardColor.Brown).Distinct().ToArray();
            return colors.Length == 1 || colors.Contains(CardColor.Yellow);
        }

        // Color and domain requirements may be satisfied by the same asset.
        private static int Gap(PlayerCardData goal, PlayerCardData[] owned, PlayerCardData add = null)
        {
            int colors = 0, domains = 0;
            foreach (var need in goal.ColorLoyaltyRequirements)
                if (need != null) colors += Math.Max(0, need.Amount - owned.Count(a => a.Colors.Contains(need.Color))
                    - (add?.Colors.Contains(need.Color) == true ? 1 : 0));
            foreach (var need in goal.DomainLoyaltyRequirements)
                if (need != null) domains += Math.Max(0, need.Amount - owned.Count(a => a.MagicDomains.Contains(need.Domain))
                    - (add?.MagicDomains.Contains(need.Domain) == true ? 1 : 0));
            return Math.Max(colors, domains);
        }

        private static int EyeValue(Held item, bool threat) =>
            item.Card.Investigation * 10 + item.Card.Power * 2 + item.Card.Strength
            - (threat && item.Card.CategoryFlag.HasFlag(CardCategory.Attachment) ? 12 : 0);

        internal static string[] Mulligan(GameSnapshot snap, int seat, List<ZoneCardRef> hand, BotBrain.ActionContext context)
        {
            var cards = ReadHand(hand, context);
            if (cards.Length == 0 || cards.Length != hand.Count) return Array.Empty<string>();
            bool risk = AttachmentRisk(snap, seat);
            var keep = new HashSet<string>();
            var accelerator = cards.FirstOrDefault(c => c.Accelerator);
            var eyes = cards.Where(c => c.Eye && c.Price <= 4).OrderByDescending(c => EyeValue(c, risk) - c.Price).ToArray();
            // Try intact routes before keeping disconnected pieces. A payment card may
            // neither be the desired play nor the accelerator to be deployed on turn one.
            foreach (var goal in eyes)
            {
                bool speed = goal.Price > 2;
                if (speed && (accelerator == null || !goal.Discountable)) continue;
                var spare = cards.Where(c => c.Asset && c != goal && (!speed || c != accelerator))
                    .OrderBy(c => c.Eye || c.Finisher || c.Accelerator).ThenBy(c => c.Price).ToArray();
                foreach (var first in spare)
                {
                    var one = new[] { first.Card };
                    if (speed && Gap(accelerator.Card, one) != 0) continue;
                    var second = spare.FirstOrDefault(c => c != first && Gap(goal.Card, one, c.Card) == 0);
                    if (second == null) continue;
                    keep.Add(first.Uid);
                    keep.Add(second.Uid);
                    keep.Add(goal.Uid);
                    if (speed) keep.Add(accelerator.Uid);
                    // The two funding cards are already spoken for. Keep at most one
                    // later payoff only when the entire opening route is intact.
                    if ((context.PlanOptions & BotPlanOptions.Keep) != 0 && cards.Length - keep.Count >= 2)
                    {
                        var start = new[] { first.Card, second.Card };
                        var later = cards.Where(c => c.Finisher && !keep.Contains(c.Uid) &&
                                Gap(c.Card, start) <= c.Price - start.Length)
                            .OrderBy(c => c.Price).ThenBy(c => Gap(c.Card, start)).FirstOrDefault();
                        if (later != null) keep.Add(later.Uid);
                    }
                    break;
                }
                if (keep.Count > 0) break;
            }
            if (keep.Count == 0)
            {
                var fallback = eyes.OrderBy(c => c.Price).FirstOrDefault();
                if (fallback != null) keep.Add(fallback.Uid);
                if (accelerator != null) keep.Add(accelerator.Uid);
                // With no natural two-cost eye, keep the payoff and redraw one more
                // card for the missing enabler. Consult the submitted list only.
                if ((context.PlanOptions & BotPlanOptions.Redraw) != 0 && accelerator == null && fallback is { Discountable: true, Price: > 2 } &&
                    !string.IsNullOrWhiteSpace(context.SubmittedDeck) &&
                    DeckListLoader.LoadFromText(context.SubmittedDeck).Cards.Any(c =>
                        System.IO.Path.GetFileNameWithoutExtension(c.TemplatePath).StartsWith("JC042_", StringComparison.Ordinal)))
                    return cards.Where(c => !keep.Contains(c.Uid)).Select(c => c.Uid).ToArray();
                var goal = accelerator ?? fallback;
                if (goal != null)
                {
                    var first = cards.Where(c => c.Asset && !keep.Contains(c.Uid))
                        .OrderBy(c => Gap(goal.Card, Array.Empty<PlayerCardData>(), c.Card))
                        .ThenBy(c => c.Finisher || c.Eye).FirstOrDefault();
                    if (first != null) keep.Add(first.Uid);
                }
            }
            // Without a recognizable opening, retain cheap development for other decks.
            if (keep.Count == 0)
                foreach (var card in cards.Where(c => c.Body && c.Price <= 3).Take(2)) keep.Add(card.Uid);
            return cards.Where(c => !keep.Contains(c.Uid)).Select(c => c.Uid).ToArray();
        }

        internal BotCurvePlanner(GameSnapshot snap, int seat, List<ZoneCardRef> hand, BotBrain.ActionContext context, int mana)
        {
            _snapshot = snap;
            _mana = mana;
            _options = context.PlanOptions;
            if ((_options & BotPlanOptions.Tempo) != 0 && snap.TurnCount is >= 3 and <= 5 &&
                snap.CurrentPhase == (int)(snap.FirstPlayerId == seat
                    ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond))
                _midgame = BotTactics.ForContestForecast(snap, seat, context);
            _scale = context.Difficulty switch { BotDifficulty.Normal => 0.52, BotDifficulty.Medium => 0.8, _ => 1 };
            _hand = ReadHand(hand, context);
            _threat = AttachmentRisk(snap, seat);
            var zones = snap.Zones ?? new List<ZoneCardRef>();
            _assets = zones.Where(c => c is { Zone: CardZone.AssetZone, IsHidden: false } && c.ZoneOwnerId == seat)
                .Select(c => context.TemplateOf(c.Uid)).Where(t => t != null).ToArray();
            var board = zones.Where(c => c is { IsHidden: false, IsCovert: false } && c.ControllerId == seat &&
                c.Zone is CardZone.AreaZone or CardZone.AttachedZone).ToArray();
            _engine = board.Any(c => c.CurrentInvestigation > 0);
            _accelerator = board.Any(c => BotTactics.IsCard(c, "JC042") && !c.PrintedEffectsSuppressed);
            _goals = _hand.Where(c => c.Body && (c.Eye || c.Finisher || c.Accelerator))
                .Where(c => string.IsNullOrEmpty(c.Card.UniqueField) || !board.Any(b => b.TemplateUid == c.Card.UID))
                .DistinctBy(c => c.Card.UID).ToArray();
            _future = context.CurveGoals?.Where(c => c.Cost > _assets.Length &&
                !_hand.Any(h => h.Card.UID == c.UID) && !board.Any(b => b.TemplateUid == c.UID)).ToArray()
                ?? Array.Empty<PlayerCardData>();
        }

        // Sacrifice only for a specific follow-up whose loyalty and placement already pass the server gate.
        internal double Discount()
        {
            double best = BotArchetypePolicy.Hold;
            foreach (var goal in _goals)
            {
                if (!goal.Discountable || goal.Accelerator || goal.Price <= _mana || goal.Price > _mana + 2 ||
                    goal.Card.ExtraCost != null || Gap(goal.Card, _assets) > 0) continue;
                var play = _snapshot.View.PlayTargets.Find(p => p.SourceUid == goal.Uid);
                if (play == null || play.NormalPlayBlocked || play.ChoicePending || play.LegalAreaUids is { Count: 0 }) continue;
                if (!goal.Card.CategoryFlag.HasFlag(CardCategory.Character) &&
                    !goal.Card.UID.StartsWith("JZ040_", StringComparison.Ordinal)) continue;
                best = Math.Max(best, 42 + (goal.Eye && !_engine ? 42 : 0) + (goal.Finisher ? 15 : 0));
            }
            return best;
        }

        internal double EarlySpend(int cost)
        {
            if (cost <= 0) return 0;
            foreach (var goal in _goals)
            {
                if (!goal.Finisher && (!goal.Eye || _engine)) continue;
                int need = Earliest(goal);
                if (need <= _mana - cost || need > _mana + 1) continue;
                if (need <= _mana && Gap(goal.Card, _assets) == 0 ||
                    _hand.Any(c => c != goal && c.Asset && Gap(goal.Card, _assets, c.Card) == 0))
                    return 52 * _scale;
            }
            return 0;
        }

        // The deployment fee is separate. A future flip may rely on the next asset
        // in hand, never on an assumed topdeck, a face-up discount or temporary mana.
        internal int RevealHorizon(string uid, int deployCost)
        {
            var source = _hand.FirstOrDefault(c => c.Uid == uid);
            if (source == null || !source.Body || !source.Card.CategoryFlag.HasFlag(CardCategory.Character)
                || source.Card.ExtraCost != null || source.Price < source.Card.Cost || deployCost > _mana) return -1;
            var role = source.Card;
            if (role.Cost + deployCost <= _mana && Gap(role, _assets) == 0) return 0;
            if (role.Cost <= _mana && Gap(role, _assets) == 0) return -1;
            if (!source.Finisher || role.Cost > _assets.Length + 2) return -1;
            var usable = _hand.Where(c => c.Asset && c != source).ToArray();
            foreach (var first in usable)
            {
                if (_assets.Length + 1 >= role.Cost && Gap(role, _assets, first.Card) == 0) return 1;
                if (usable.Length < 2) continue;
                var withFirst = _assets.Append(first.Card).ToArray();
                if (usable.Any(c => c != first && Gap(role, withFirst, c.Card) == 0)) return 2;
            }
            return -1;
        }

        // The first two actual cards we could establish, excluding the deployed source.
        // A fit in one slot always beats a fit in two. Do not count temporary mana next turn.
        internal int AmbushHorizon(PlayerCardData body, int quote, string exclude, int deploy = 0,
            string firstAsset = null)
        {
            if (deploy > _mana || quote < 0 || body == null) return -1;
            bool loyal = Gap(body, _assets) == 0;
            if (loyal && quote <= _mana - deploy) return 0;
            if (loyal && quote <= _assets.Length) return 1;
            if (quote > _assets.Length + 2) return -1;
            var usable = _hand.Where(c => c.Asset && c.Uid != exclude).ToArray();
            int horizon = -1;
            foreach (var first in usable)
            {
                if (firstAsset != null && firstAsset != first.Uid) continue;
                if (quote <= _assets.Length + 1 && Gap(body, _assets, first.Card) == 0) return 1;
                if (horizon == 2 || usable.Length < 2) continue;
                var added = _assets.Append(first.Card).ToArray();
                if (usable.Any(next => next != first && Gap(body, added, next.Card) == 0)) horizon = 2;
            }
            return horizon;
        }

        internal int MissingLoyalty(PlayerCardData body) => Gap(body, _assets);

        internal bool CanCastNow(string uid, int spendable)
        {
            var c = _hand.FirstOrDefault(item => item.Uid == uid);
            if (c == null || Gap(c.Card, _assets) > 0 || Earliest(c) > spendable) return false;
            var view = _snapshot.View?.PlayTargets?.Find(p => p.SourceUid == uid);
            return view is not { NormalPlayBlocked: true } and not { ChoicePending: true } &&
                view?.LegalAreaUids is not { Count: 0 };
        }

        private int Earliest(Held goal) => Math.Max(0, goal.Price -
            (_accelerator && goal.Discountable && !goal.Accelerator ? 2 : 0));

        // A legal deployment can preserve an early eye when next turn's assets cover its reveal.
        internal double DeploymentLoss(string uid)
        {
            double loss = Commitment(uid);
            if (loss <= 0 || (_options & BotPlanOptions.OpeningReveal) == 0 || _engine) return loss;
            var goal = _goals.FirstOrDefault(c => c.Uid == uid);
            if (goal == null || !goal.Eye || goal.Card.ExtraCost != null ||
                !goal.Card.CategoryFlag.HasFlag(CardCategory.Character) ||
                goal.Card.Cost <= _mana || goal.Card.Cost > _assets.Length + 1) return loss;
            if (_assets.Length >= goal.Card.Cost && Gap(goal.Card, _assets) == 0) return 0;
            return _hand.Any(c => c.Asset && c.Uid != uid && Gap(goal.Card, _assets, c.Card) == 0) ? 0 : loss;
        }

        internal double Commitment(string uid)
        {
            if (_retained.TryGetValue(uid, out var result)) return result;
            var goal = _goals.FirstOrDefault(g => g.Uid == uid);
            if (goal == null || _hand.Any(c => c.Uid != uid && c.Card.UID == goal.Card.UID)) return 0;
            int wait = Math.Max(0, Earliest(goal) - _assets.Length);
            double value = goal.Finisher ? Math.Max(10, 38 - wait * 5) : 0;
            if (goal.Eye && !_engine)
                value = Math.Max(value, Math.Max(12, 42 - wait * 7) + EyeValue(goal, _threat) / 2);
            if (goal.Accelerator && !_accelerator && _goals.Any(g => g.Eye && g.Discountable && g.Price > _mana))
                value = Math.Max(value, 42);
            return _retained[uid] = _scale * value;
        }

        // Do not turn the only copy of a reachable payoff into a generic star.
        // An alternate asset is useful only if it does not break a nearer deadline.
        internal double RouteLoss(string uid, bool asset)
        {
            if ((_options & (asset ? BotPlanOptions.ProtectAsset : BotPlanOptions.ProtectStar)) == 0) return 0;
            var goal = _goals.FirstOrDefault(g => g.Uid == uid && g.Finisher && g.Card.ExtraCost == null);
            if (goal == null || _hand.Any(h => h != goal && h.Card.UID == goal.Card.UID)) return 0;
            int slots = Math.Max(1, goal.Price - _assets.Length);
            if (Gap(goal.Card, _assets) > slots) return 0;
            if (!asset) return _scale * (slots <= 2 ? 58 : 36);
            bool substitute = _hand.Any(c => c != goal && c.Asset && !c.Finisher &&
                (_engine || !c.Eye) && (_accelerator || !c.Accelerator) &&
                Gap(goal.Card, _assets, c.Card) < slots &&
                !_goals.Any(g => g != goal && g != c && Earliest(g) <= _mana + 1 &&
                    Gap(g.Card, _assets, goal.Card) == 0 && Gap(g.Card, _assets, c.Card) > 0));
            return substitute ? _scale * 44 : 0;
        }

        internal double Asset(string uid)
        {
            var item = _hand.FirstOrDefault(c => c.Uid == uid);
            if (item == null) return 0;
            double best = 0, future = 0;
            foreach (var goal in _goals)
            {
                if (goal == item) continue;
                int before = Gap(goal.Card, _assets);
                int after = Gap(goal.Card, _assets, item.Card);
                int price = Earliest(goal);
                bool unlock = after == 0 && price <= _mana + 1 && (before > 0 || price > _mana);
                if (unlock)
                {
                    double payoff = goal.Finisher ? 116
                        : goal.Accelerator && !_accelerator && _goals.Any(g => g.Eye && g.Discountable) ? 56
                        : goal.Eye && !_engine ? 48 : 15;
                    best = Math.Max(best, payoff);
                }
                // Each goal owns its own deadline. If the number of missing loyalty
                // points equals the remaining slots, off-color establishment delays it.
                int slots = Math.Max(1, price - _assets.Length);
                if (before == 0 || goal.Accelerator && _accelerator) continue;
                if (before >= slots)
                    future += after < before ? 25 : -18;
                else if (after < before) future += 12.0 / (slots - before);
            }
            // Unseen finishers only break close choices. Do not reserve specific draws.
            double prior = 0;
            foreach (var goal in _future)
            {
                int before = Gap(goal, _assets);
                if (before > 0 && Gap(goal, _assets, item.Card) < before)
                    prior += before >= goal.Cost - _assets.Length ? 16 : 5;
            }
            future += Math.Min(prior, 18);
            return _scale * (best + Math.Clamp(future, -26, 35) + (_assets.Length < 7 ? 10 : 0))
                - Commitment(uid) * (_hand.Length <= 1 ? 0.55 : 1) - RouteLoss(uid, asset: true) + MidAssetValue(item);
        }

        internal double Play(ZoneCardRef source, PlayerCardData card, int price)
        {
            if (card == null || source.Zone != CardZone.Hand) return 0;
            var item = _hand.FirstOrDefault(c => c.Uid == source.Uid);
            if (item == null || !item.Body) return 0;
            double value = 0;
            if (item.Eye)
                value += (_engine ? 6 : 32) + EyeValue(item, _threat);
            if (item.Accelerator && !_accelerator &&
                _goals.Any(g => g.Eye && g.Discountable && g.Price > _mana && g.Price <= _assets.Length + 3))
                value += 36;
            if (item.Finisher && _goals.Contains(item))
                value += 54;
            if (price < card.Cost && item.Discountable && (item.Finisher || item.Eye))
                value += 35;
            return _scale * value;
        }
    }
}

