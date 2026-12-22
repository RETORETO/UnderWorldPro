using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;

namespace Script.Net.Godot
{
    /// <summary>
    /// 上游 Bot 卡组的资源、展开、暗藏与现身偏好。仅使用本座位可见的快照。
    /// 这些分值排序的是候选动作，合法性由权威端判定。
    /// </summary>
    internal sealed class BotArchetypePolicy
    {
        internal const int Hold = -100;
        private const string Anglican = "white-anglican";
        private const string Green = "green-black-renown";
        private const string Spells = "yellow-white-spells";
        private const string Blue = "blue-dragon-feast";
        private const string Locking = "shoggoth-locking";
        private const string Monastery = "red-monastery";
        private const string Matriarch = "purple-matriarch";
        private const string Criminal = "black-purple-criminals";
        private const string Baku = "yellow-purple-baku";
        private const string Exposure = "grey-white-exposure";
        private const string Radio = "rumor-radio";

        private readonly GameSnapshot _snapshot;
        private readonly int _seat;
        private readonly string _archetype;
        private readonly ZoneCardRef[] _cards;
        private readonly ZoneCardRef[] _field;
        private readonly ZoneCardRef[] _faceUp;
        private readonly ZoneCardRef[] _foes;
        private readonly ILookup<CardZone, ZoneCardRef> _own;

        internal BotPlanOptions RelicTrials { get; init; }

        internal BotArchetypePolicy(GameSnapshot snapshot, int seat, string archetype)
        {
            _snapshot = snapshot;
            _seat = seat;
            archetype = BotTactics.BasePoolStyle(archetype);
            _archetype = BotTactics.IsRevival(archetype) ? BotTactics.RevivalStyle :
                HasPolicy(archetype) ? archetype : null;
            _cards = _archetype == null ? Array.Empty<ZoneCardRef>()
                : snapshot?.Zones?.Where(c => c != null).ToArray() ?? Array.Empty<ZoneCardRef>();
            _own = _cards.Where(c => c.ZoneOwnerId == seat || c.ZoneOwnerId <= 0 && c.ControllerId == seat)
                .ToLookup(c => c.Zone);
            _field = _cards.Where(c => c.ControllerId == seat && c.Zone is
                CardZone.AreaZone or CardZone.AttachedZone or CardZone.CouncilZone).ToArray();
            _faceUp = _field.Where(c => Known(c) && !c.IsCovert && !c.PrintedEffectsSuppressed).ToArray();
            _foes = _cards.Where(c => c.ControllerId > 0 && c.ControllerId != seat &&
                c.Zone is CardZone.AreaZone or CardZone.AttachedZone).ToArray();
        }

        internal int PlayBonus(ZoneCardRef card, string areaUid = null, string targetUid = null)
            => _archetype != null && Known(card) ? ScorePlay(_archetype, card, areaUid, targetUid) : 0;

        internal int AssetBonus(ZoneCardRef card)
            => _archetype != null && Known(card) ? ScoreAsset(_archetype, card) : 0;

        internal int ConcealBonus(ZoneCardRef card, string areaUid = null)
            => _archetype != null && Known(card) ? ScoreConceal(_archetype, card, areaUid) : 0;

        internal int RevealBonus(ZoneCardRef card, string areaUid = null)
            => _archetype != null && Known(card) ? ScoreReveal(_archetype, card, areaUid ?? card.ZoneDetailId) : 0;

        internal int AbilityBonus(string sourceUid, string effectId, string targetUid)
            => _archetype != null ? ScoreAbility(_archetype, sourceUid, effectId, targetUid) : 0;

        internal string[] Mulligan(IReadOnlyList<ZoneCardRef> hand, Func<string, int?> costOf, Func<string, int> categoryOf)
            => _archetype != null && hand != null ? ChooseMulligan(_archetype, hand, costOf, categoryOf) : null;

        internal int AcquisitionBonus(ZoneCardRef card)
        {
            int play = PlayBonus(card);
            int conceal = ConcealBonus(card);
            return Math.Max(play == Hold ? 0 : play, conceal == Hold ? 0 : conceal) / 3;
        }

        private static bool HasPolicy(string archetype) => archetype is Anglican or Green or Spells or Blue
            or Locking or Monastery or Matriarch or Criminal or Baku or Exposure or Radio or BotTactics.RadioStyle or BotTactics.RevivalStyle;

        private static bool Known(ZoneCardRef card) =>
            card != null && !card.IsHidden && !string.IsNullOrEmpty(card.TemplateUid);

        private static string Id(ZoneCardRef card)
        {
            if (!Known(card)) return "";
            int separator = card.TemplateUid.IndexOf('_');
            return separator < 0 ? card.TemplateUid : card.TemplateUid[..separator];
        }

        private static PlayerCardData Template(ZoneCardRef card) =>
            Known(card) ? CardTemplateLookup.ResolveByUid(card.TemplateUid) as PlayerCardData : null;

        private static bool HasColor(ZoneCardRef card, CardColor color) => Template(card)?.Colors.Contains(color) == true;
        private static bool HasDomain(ZoneCardRef card, MagicDomain domain) => Template(card)?.MagicDomains.Contains(domain) == true;
        private static bool HasSubtype(ZoneCardRef card, string subtype) =>
            card.SubCategories?.Contains(subtype) == true || Template(card)?.SubCategories.Contains(subtype) == true;
        private static bool HasKeyword(ZoneCardRef card, string keyword) =>
            card.GrantedKeywords?.Contains(keyword) == true || Template(card)?.HasInherentKeyword(keyword) == true;
        private static bool IsCharacter(ZoneCardRef card) => (Template(card)?.CategoryFlag & CardCategory.Character) == CardCategory.Character;
        private static int Cost(ZoneCardRef card) => Math.Max(0, Template(card)?.Cost ?? 0);

        private IEnumerable<ZoneCardRef> OwnIn(CardZone zone) => _own[zone];
        private IEnumerable<ZoneCardRef> Hand => OwnIn(CardZone.Hand).Where(Known);
        private IEnumerable<ZoneCardRef> Assets => OwnIn(CardZone.AssetZone);
        private IEnumerable<ZoneCardRef> Grave => OwnIn(CardZone.Graveyard).Where(Known);
        private IEnumerable<ZoneCardRef> Field => _field;
        private IEnumerable<ZoneCardRef> FaceUp => _faceUp;
        private IEnumerable<ZoneCardRef> Foes => _foes;
        private int Turn => Math.Max(1, _snapshot?.TurnCount ?? 1);
        private TurnManager.TurnPhase Phase => (TurnManager.TurnPhase)(_snapshot?.CurrentPhase ?? 0);
        private bool End => Phase is TurnManager.TurnPhase.EndCleanup or TurnManager.TurnPhase.EndRecover or TurnManager.TurnPhase.EndPassTurn;
        private bool Contest => Phase is TurnManager.TurnPhase.PreCombat or TurnManager.TurnPhase.CombatInvestigation
            or TurnManager.TurnPhase.CombatStrength or TurnManager.TurnPhase.CombatPower;
        private int Mana => _snapshot?.Players?.FirstOrDefault(p => p.PlayerId == _seat)?.AvailableMana ?? 0;
        private int DeckCount => OwnIn(CardZone.Deck).Count();
        private int CouncilSeals
        {
            get
            {
                string council = FaceUp.FirstOrDefault(c => c.Zone == CardZone.CouncilZone)?.Uid;
                return council == null ? 0 : _cards.Count(c => c.Zone == CardZone.SealedZone && c.SealedByUid == council);
            }
        }
        private int Loyalty(CardColor color) => Assets.Count(c => HasColor(c, color));
        private bool Live(string id) => FaceUp.Any(c => Id(c) == id);
        private bool Staged(string id) => Field.Any(c => Id(c) == id);
        private bool Held(string id) => Hand.Any(c => Id(c) == id);
        private bool OtherCopy(ZoneCardRef card) => Field.Concat(Hand).Any(c => c.Uid != card.Uid && Id(c) == Id(card));
        private bool FirstCopy(ZoneCardRef card) => !Staged(Id(card)) &&
            Hand.FirstOrDefault(c => Id(c) == Id(card))?.Uid == card.Uid;
        private ZoneCardRef Find(string uid) => string.IsNullOrEmpty(uid) ? null : _cards.FirstOrDefault(c => c.Uid == uid);
        private ZoneCardRef Area(string uid) => _snapshot?.AreaCards?.FirstOrDefault(c => c.Uid == uid);
        private bool IsTask(string area) => Template(Area(area))?.IsTaskArea == true;
        private static bool SpellFuel(ZoneCardRef card) => Id(card) is "BQ010" or "WM090" or "BQ009" or "JC005";
        internal bool WouldRevealSilverNow(int afterDeploy, int revealCost) =>
            _archetype == Spells && !Contest && !End && DeckCount > 1 && revealCost >= 0 &&
            afterDeploy > revealCost && Hand.Any(SpellFuel);

        private static bool BlueEngine(string id) => id is "BQ030" or "BQ036" or "BQ034" or "BQ031" or "BQ035" or "CQ007" or "BH016";
        private static bool PurpleEngine(string id) => id is "JZ062" or "JZ064" or "WM066" or "WM071" or "CQ033";
        private static bool CriminalPayload(string id) => id is "WM060" or "BQ086" or "BQ087";
        private static bool RadioEngine(string id) => id is "WM004" or "WM066";
        private bool BlueFuel => Hand.Any(c => (Template(c)?.CategoryFlag & CardCategory.Attachment) == CardCategory.Attachment)
            || FaceUp.Any(c => Id(c) == "BQ026" && !c.IsAttached) || Grave.Any(c => Template(c)?.CardName == "鲜血");
        private bool CriminalFuel => Grave.Any(c => BotTactics.SebastianTarget(c) &&
            (CriminalPayload(Id(c)) || Cost(c) >= 4));
        private bool PendingEnemyTarget(string uid) => _snapshot?.Stack?.Any(e =>
            e.ControllerId != _seat && e.Targets?.Any(t => t.CardUid == uid) == true) == true;

        private int ReadyPower(IEnumerable<ZoneCardRef> roles, string area) => roles
            .Where(c => (c.Zone == CardZone.AreaZone || SnapshotFilter.IsAreaCovert(c)) && c.ZoneDetailId == area && !c.IsTapped)
            .Sum(c => c.IsCovert ? c.CovertPowerSuppressed ? 0 : 1 : c.CurrentPower);

        private int EarlyClaimRisk(string area, ZoneCardRef card)
        {
            if (string.IsNullOrEmpty(area)) return 0;
            var location = Area(area);
            int threshold = location == null ? 0 : (CardTemplateLookup.ResolveByUid(location.TemplateUid) as AreaCardData)?.RequiredPower
                ?? Template(location)?.TaskRequiredPower ?? 0;
            if (threshold <= 0) return 0;
            var marks = _snapshot?.AreaMarks?.FirstOrDefault(a => a.AreaUid == area);
            int ourMarks = _seat == 1 ? marks?.P1 ?? 0 : marks?.P2 ?? 0;
            int theirMarks = _seat == 1 ? marks?.P2 ?? 0 : marks?.P1 ?? 0;
            int delta = ReadyPower(Field, area) + 1 - ReadyPower(Foes, area);
            int wait = Math.Max(1, Cost(card) - Assets.Count());
            return delta != 0 && Math.Abs(delta * wait + ourMarks - theirMarks) >= threshold ? 32 : 0;
        }

        private int StoredSpells(ZoneCardRef storage) => storage == null ? 0 :
            _cards.Count(c => c.Zone == CardZone.SealedZone && c.SealedByUid == storage.Uid && c.OwnerId == _seat);

        private int SpellPlay(ZoneCardRef card, ZoneCardRef target)
        {
            bool silver = Live("XG001");
            switch (Id(card))
            {
                case "XG001":
                    // BotBrain checks immediately playable fuel and library safety separately.
                    return !silver ? 45 : DeckCount > 6 && Hand.Any(SpellFuel) ? 24 : 0;
                case "XG022": return Turn == 1 && !Live("XG022") ? 36 : 0;
                case "XQ028": return Turn == 2 ? 42 : 0;
                case "LC011": return silver || Held("XG001") || Turn <= 3 ? -75 : -12;
                case "XG006":
                    int ready = FaceUp.Count(c => Id(c) == "XG006" && !c.IsTapped);
                    if (ready == 0) return silver ? 85 : Staged("XG001") || Held("BQ010") ? 43 : 16;
                    if (ready == 2 && (RelicTrials & BotPlanOptions.RelicPlay) != 0)
                    {
                        if (silver && Held("XG003")) return 45;
                        if (silver) return 24;
                        if (Held("XG001") || Staged("XG001") || Held("XG003")) return 8;
                    }
                    return ready == 1 ? silver ? 55 : 5 : silver && Held("XG003") && ready == 2 ? 30 : -42;
                case "WM055":
                    var old = FaceUp.FirstOrDefault(c => Id(c) == "WM055");
                    if (old == null) return silver ? 68 : Turn == 1 && Held("XG022") ? 4 : 30;
                    int stored = StoredSpells(old);
                    return stored >= 2 || stored == 1 && Hand.Count() <= 3 ? 55 : -78;
                case "BQ009": case "WM090": return silver ? 30 : -65;
                case "BQ010": return silver ? 40 : Held("XG006") && !Live("XG006") ? -20 : 5;
                case "XG003" when target != null && target.ControllerId != _seat:
                    // Compare investigation and funding with the actual target in BotTactics.
                    return 0;
                default: return silver && SpellFuel(card) ? 20 : 0;
            }
        }

        private int ScorePlay(string archetype, ZoneCardRef card, string area, string targetUid)
        {
            string id = Id(card);
            var target = Find(targetUid);
            switch (archetype)
            {
                case Anglican:
                    return id switch
                    {
                        "XQ032" => Staged(id) ? 3 : 12,
                        "XQ028" => Staged(id) ? -16 : Turn <= 2 ? 65 : 12,
                        "JC081" => Turn == 3 ? 70 : Turn <= 4 ? 28 : 8,
                        "JC080" => FaceUp.Any(c => Id(c) == "XQ032" && c.Counters?.GetValueOrDefault("冥想标志") >= 4) ? 68 : 0,
                        _ => 0,
                    };
                case Green:
                    return id switch
                    {
                        "BH007" => FirstCopy(card) && Turn <= 2 ? Turn == 1 ? 100 : 40 : 0,
                        "JC014" => FirstCopy(card) && Turn <= 3 ? 65 : 0,
                        "BH009" => FaceUp.Any(c => HasKeyword(c, "威名")) ? 60 : 0,
                        "BH011" => Turn >= 4 && FirstCopy(card) ? 66 : 0,
                        _ => 0,
                    };
                case Spells:
                    return SpellPlay(card, target);
                case Blue:
                    return ScoreBluePlay(card, area, target);
                case Locking:
                    return ScoreLockingPlay(card, area);
                case Monastery:
                    return ScoreMonasteryPlay(card, area);
                case Matriarch:
                    return id switch
                    {
                        "BH046" => Hold,
                        "XQ042" => Turn <= 2 && !Staged(id) ? 36 : 8,
                        "JZ062" => Live(id) ? -10 : 30,
                        "JZ064" => Live(id) ? -12 : 18 + FaceUp.Count(c => HasKeyword(c, "灵体")) * 4,
                        "WM066" => Live(id) ? -12 : Live("JZ064") ? 45 : 14,
                        "WM067" => Foes.Count(c => c.ZoneDetailId == area && !c.IsTapped && !c.IsCovert) * 5,
                        _ => 0,
                    };
                case Criminal:
                    return id switch
                    {
                        "WM060" or "BQ086" => Held("BQ082") || Staged("BQ082") ? Hold : -32,
                        "BQ087" => -14,
                        "WM063" => Live(id) ? -12 : CriminalFuel || Held("BQ082") ? 32 : 8,
                        "BQ082" => CriminalFuel ? 38 : -18,
                        "BQ091" or "XG028" => !Live("BQ091") && !Live("XG028") ? 20 : 0,
                        "XQ036" => Grave.Count() < 7 ? 12 : -10,
                        _ => 0,
                    };
                case Baku:
                    return ScoreBakuPlay(id);
                case Exposure:
                    int assets = Assets.Count();
                    return id switch
                    {
                        "XG022" => Live(id) ? -12 : DeckCount > 1 ? 24 : 0,
                        "WM077" => Live(id) ? -12 : Live("BH032") ? 72 : assets <= 3 ? 38 : 20,
                        "BH032" => Live(id) ? -8 : assets <= 1 ? 42 : Live("WM077") ? 28 : 6,
                        "WM050" => 8 + Math.Min(24, Foes.Count(c => !c.IsCovert) * 4),
                        "WM041" => assets >= 5 || Live("BH032") ? 20 : -8,
                        "BQ059" => assets >= 6 ? 18 : Live("BH032") ? 0 : -15,
                        "WM042" => Live("WM050") ? 16 : Live("WM041") ? 8 : 0,
                        "XQ023" => assets < 3 ? 10 : 2,
                        _ => 0,
                    };
                case Radio:
                    return id switch
                    {
                        "WM004" or "WM066" => Hold,
                        "WM095" => Live(id) ? -12 : 38,
                        _ => 0,
                    };
                default:
                    return 0;
            }
        }

        private int ScoreBluePlay(ZoneCardRef card, string area, ZoneCardRef target)
        {
            string id = Id(card);
            int bonus = id switch
            {
                "BQ030" => !Live(id) ? BlueFuel ? 42 : 10 : BlueFuel ? 12 : -10,
                "BQ026" => Live("BQ030") ? 16 : 0,
                "BQ035" => Live(id) ? 0 : 8 + Math.Min(3, FaceUp.Count(c => Template(c)?.CardName == "鲜血")) * 5,
                "JC034" => Live(id) ? Hold : FaceUp.Any(c => HasSubtype(c, "吸血鬼")) ? 48 : 38,
                _ => 0,
            };
            if (target != null && target.ControllerId == _seat)
            {
                var attached = FaceUp.Where(c => c.AttachedToUid == target.Uid).ToArray();
                bonus += Id(target) == "BH016" && attached.Length == 0 ? 22 : -attached.Length;
                if (id == "BQ026" && BlueEngine(Id(target)) && !attached.Any(c => Id(c) == id)) bonus += 12;
            }
            if (id == "BQ026" && FaceUp.Any(c => c.ZoneDetailId == area && BlueEngine(Id(c)) && HasSubtype(c, "吸血鬼")))
                bonus += 14 + (Live("BQ030") ? 6 : 0);
            if (BlueEngine(id) && HasSubtype(card, "吸血鬼") &&
                FaceUp.Any(c => Id(c) == "BQ026" && !c.IsAttached && c.ZoneDetailId != area))
                bonus += 10;
            return bonus;
        }

        private int ScoreMonasteryPlay(ZoneCardRef card, string area)
        {
            string id = Id(card);
            var location = Area(area);
            bool destroyed = location?.Counters?.GetValueOrDefault(AreaManager.DestroyMarkName) > 0;
            var areaTemplate = location == null ? null : CardTemplateLookup.ResolveByUid(location.TemplateUid) as AreaCardData;
            bool terrain = destroyed || areaTemplate?.SubCategories.Any(x => x is "荒野" or "山脉") == true;
            int score = id switch
            {
                "JC042" => Staged(id) ? -12 : Turn <= 2 ? 58 : 20,
                "XG036" => Turn == 2 ? 56 : 16,
                "BH023" => Staged(id) ? 0 : Turn >= 3 ? 23 : 0,
                "JZ042" => Staged(id) ? -12 : 40,
                "JZ033" => Foes.Count(c => c.Zone == CardZone.AreaZone) < FaceUp.Count(IsCharacter) ? Hold : 0,
                _ => 0,
            };
            if (score <= Hold) return score;
            return score + (id == "XG036" && terrain ? 22 : destroyed ? id is "JZ032" or "WM082" ? 10 : 3 : 0);
        }

        private int ScoreLockingPlay(ZoneCardRef card, string area)
        {
            string id = Id(card);
            int loss = CoreLoss();
            bool task = IsTask(area);
            int markNeed = task ? RemainingInfluence(area) : int.MaxValue;
            if ((id is "BQ109" or "BQ049") && markNeed == 1 && _snapshot?.Stack?.Any(e =>
                e.ControllerId == _seat && e.Targets?.Any(t => t.AreaUid == area) == true &&
                e.SourceTemplateUid?.StartsWith("BQ109_", StringComparison.Ordinal) == true) != true)
                return OwnIn(CardZone.ScoreZone).Count(c => Template(c)?.IsTaskArea == true) >= 2 ? 180 : 110;
            if (id == "BQ064")
            {
                if (loss == 0 || DeckCount <= loss + 1 || loss == 1 && Hand.Count() > 2) return Hold;
                return loss >= 3 ? 110 : loss == 2 && !Live("BH027") && Hand.Count() <= 3 ? 68 : -18;
            }
            int penalty = loss == 2 && HasColor(card, CardColor.Red) && !Live("BH027") && !Held("BQ064") ? 24 : 0;
            return (id switch
            {
                "BH029" => !Staged(id) ? 55 + (task ? 14 : 0) + Math.Max(0, 12 - markNeed) : -12,
                "BH027" => Staged(id) ? -12 : loss >= 2 ? 50 : loss > 0 ? 25 : 7,
                "BQ058" => Staged(id) ? 0 : 24,
                "BQ066" => !Staged(id) ? 35 : 0,
                "CQ018" => Foes.Count(c => c.ZoneDetailId == area) * 5 + (task ? 5 : 0),
                _ => task ? 5 : 0,
            }) - penalty;
        }

        private int RemainingInfluence(string area)
        {
            int threshold = Template(Area(area))?.TaskRequiredPower ?? 0;
            var marks = _snapshot.AreaMarks?.FirstOrDefault(a => a.AreaUid == area);
            int ours = _seat == 1 ? marks?.P1 ?? 0 : marks?.P2 ?? 0;
            int theirs = _seat == 1 ? marks?.P2 ?? 0 : marks?.P1 ?? 0;
            return Math.Max(0, threshold - ours + theirs);
        }

        private int ScoreBakuPlay(string id)
        {
            int mazes = FaceUp.Count(c => Id(c) == "BQ005");
            return id switch
            {
                "BQ005" => mazes == 0 ? 100 : mazes == 1 ? 58 : 25,
                "BQ096" => mazes > 0 ? 65 + Math.Min(15, Grave.Count() * 3) : 18,
                "BQ001" => mazes > 0 ? 45 : 24,
                "BQ006" => CouncilSeals >= 3 ? 55 : 0,
                "WM002" => !Staged(id) ? 45 : 8,
                "CQ030" => mazes > 0 && Foes.Any(c => c.IsCovert) ? 85 : mazes > 0 ? 32 : 5,
                "CQ002" => Math.Max(15, 75 - Hand.Count() * 7) + Hand.Count(SpellFuel) * 3,
                "BQ008" => mazes > 0 && Foes.Any(c => !c.IsCovert && IsCharacter(c)) ? 68 : CouncilSeals >= 3 ? 32 : 8,
                "CQ036" => Foes.Any(c => !c.IsCovert && c.HasGuard && !c.IsTapped) ? 80 : 5,
                "BQ070" => Live("BQ096") && CouncilSeals > 0 ? 44 : 8,
                "BQ100" => CouncilSeals >= 6 ? 50 : CouncilSeals >= 3 ? 18 : -12,
                "BQ011" => Live("BQ005") ? 45 : 24,
                _ => 0,
            };
        }

        private int ScoreAsset(string archetype, ZoneCardRef card)
        {
            string id = Id(card);
            bool first = FirstCopy(card);
            int reserve = Math.Max(0, ScorePlay(archetype, card, null, null)) / 3;
            switch (archetype)
            {
                case Anglican:
                    return -reserve - (first && id == "XG022" ? 18 : 0) - (first && id == "XQ032" ? 8 : 0);
                case Green:
                    return (HasColor(card, CardColor.Green) && Loyalty(CardColor.Green) < (Turn == 1 ? 1 : 2) ? 120 : 0)
                        + (HasColor(card, CardColor.Black) && Loyalty(CardColor.Green) >= 2 && Loyalty(CardColor.Black) == 0 ? 90 : 0)
                        - (first ? id switch { "BH007" when Turn == 1 => 180, "JC014" when Turn <= 3 => 100,
                            "BH011" when Turn <= 4 => 120, _ => reserve } : reserve);
                case Spells:
                    int white = Loyalty(CardColor.White);
                    int yellow = Loyalty(CardColor.Yellow);
                    bool whiteStart = white == 0 && (Turn == 1 || yellow > 0) &&
                        (Held("XG022") || Held("XQ028") || Held("WM055") || !Held("XG001"));
                    int spellColor = HasColor(card, CardColor.White) ? whiteStart ? 105 : yellow >= 2 ? 42 : 0
                        : HasColor(card, CardColor.Yellow) && yellow < 2 ? 80 : 0;
                    int protect = first ? id switch
                    {
                        "XG001" => 150, "XQ002" => 90, "WM055" => 65,
                        "XG022" or "XQ028" when Turn <= 2 => 52, _ => reserve
                    } : 0;
                    return spellColor + (id == "LC011" ? 55 : 0) - protect;
                case Blue:
                    return (HasDomain(card, MagicDomain.Blood) && Assets.Count(c => HasDomain(c, MagicDomain.Blood)) < 2 ? 45 : 0)
                        - (first && id is "BQ030" or "JC034" ? 75 : reserve);
                case Locking:
                    int grey = Loyalty(CardColor.Gray);
                    int color = HasColor(card, CardColor.Gray) ? grey == 0 ? 300 : grey == 1 ? 80 : 0
                        : LoyaltyBonus(card, CardColor.Red, 2, 25);
                    return color - (id switch
                    {
                        "BH029" when !OtherCopy(card) => 600,
                        "BH029" when Field.Count(c => Id(c) == id) < 2 => 130,
                        "BQ064" when CoreLoss() >= 2 && !Live("BH027") && !OtherCopy(card) => 600,
                        "BQ066" when _snapshot?.AreaCards?.Any(a => IsTask(a.Uid)) != true => 100,
                        "BQ058" when !Staged(id) => 55,
                        _ => reserve,
                    });
                case Monastery:
                    return LoyaltyBonus(card, CardColor.Red, Turn >= 4 || Held("JZ042") ? 5 : 3, Turn >= 4 ? 80 : 60)
                        - (id == "JZ042" && !OtherCopy(card) ? 260 : id == "JC042" && !Staged(id) ? 55 : reserve);
                case Matriarch:
                    return LoyaltyBonus(card, CardColor.Purple, 1, 80)
                        + DomainBonus(card, MagicDomain.Mind, 1) + DomainBonus(card, MagicDomain.Blood, 2)
                        + DomainBonus(card, MagicDomain.Star, 1)
                        - (!OtherCopy(card) && (PurpleEngine(id) || id is "BH046" or "XQ042") ? 82 : reserve);
                case Criminal:
                    int black = Loyalty(CardColor.Black);
                    return LoyaltyBonus(card, CardColor.Black, 3, black < 2 ? 60 : 30)
                        + LoyaltyBonus(card, CardColor.Purple, 1, black >= 2 ? 70 : 38)
                        - (first && (id is "WM063" or "BQ091" or "XG028" or "BQ082" || CriminalPayload(id)) ? 64 : reserve);
                case Baku:
                    return LoyaltyBonus(card, CardColor.Yellow, 2, 35) + LoyaltyBonus(card, CardColor.Purple, 1, 28)
                        - (first && id is "BQ005" or "BQ001" or "BQ011" or "WM002" ? 70 : reserve);
                case Exposure:
                    int greyNeed = Math.Max(0, 3 - Loyalty(CardColor.Gray)) * 22;
                    return LoyaltyBonus(card, CardColor.Gray, 3, greyNeed)
                        + LoyaltyBonus(card, CardColor.White, Held("JZ047") ? 2 : 1, 22)
                        - (first && id is "WM077" or "BH032" or "XG022" ? 62 : reserve);
                case Radio:
                    return LoyaltyBonus(card, CardColor.Purple, 2, 45) + LoyaltyBonus(card, CardColor.Yellow, 1, 45)
                        + LoyaltyBonus(card, CardColor.Black, 1, 45)
                        - (!OtherCopy(card) && (RadioEngine(id) || id == "WM095") ? 75 : reserve);
                default:
                    return 0;
            }
        }

        private int LoyaltyBonus(ZoneCardRef card, CardColor color, int needed, int bonus) =>
            HasColor(card, color) && Loyalty(color) < needed ? bonus : 0;

        private int DomainBonus(ZoneCardRef card, MagicDomain domain, int needed) =>
            HasDomain(card, domain) && Assets.Count(c => HasDomain(c, domain)) < needed ? 20 : 0;

        private int ScoreConceal(string archetype, ZoneCardRef card, string area)
        {
            string id = Id(card);
            switch (archetype)
            {
                case Green:
                    return id == "LC002" ? 20 : 0;
                case Spells:
                    if (id == "LC011") return -38;
                    if (id != "XG001") return 0;
                    if (Staged(id)) return Hold;
                    int limit = (CardTemplateLookup.ResolveByUid(Area(area)?.TemplateUid ?? "") as AreaCardData)?.RequiredPower ?? 0;
                    return (Turn <= 2 ? 44 : -12) + (limit >= 4 ? 18 : 0) - EarlyClaimRisk(area, card);
                case Blue:
                    if (id is "BQ030" or "BQ036" or "BQ035")
                    {
                        if (Field.Any(c => c.IsCovert && Id(c) == id) || id == "BQ036" && Assets.Count() < 3) return Hold;
                        return (id == "BQ030" && BlueFuel ? 55 : 22) - EarlyClaimRisk(area, card);
                    }
                    return 0;
                case Locking:
                    return id == "BH029" ? 28 + (IsTask(area) ? 14 : 0) : 0;
                case Monastery:
                    return id == "BH023" ? 32 + (IsTask(area) ? 8 : 0) : id == "WM082" && Turn < 3 ? 20 : 0;
                case Matriarch:
                    if (id == "BH046") return 68;
                    if (id is "JZ064" or "WM071" or "LC017" or "CQ033")
                        return Field.Any(c => c.IsCovert && Id(c) == id) ? Hold : 30 - EarlyClaimRisk(area, card);
                    return 0;
                case Criminal:
                    if (CriminalPayload(id) && (Held("BQ082") || Staged("BQ082"))) return Hold;
                    if (id is "WM060" or "BQ082" or "CQ032")
                        return Field.Any(c => c.IsCovert && Id(c) == id) ? Hold : 40 - EarlyClaimRisk(area, card);
                    return CriminalPayload(id) && Cost(card) > Mana ? Hold : 0;
                case Baku:
                    return id switch
                    {
                        "BQ006" => CouncilSeals >= 2 ? 45 - EarlyClaimRisk(area, card) : 8,
                        "BQ001" => Live("BQ005") ? 36 : 14,
                        _ => 0,
                    };
                case Radio:
                    if (!RadioEngine(id)) return 0;
                    if (Staged(id)) return Hold;
                    int slot = _snapshot?.AreaCards?.FindIndex(c => c.Uid == area) ?? -1;
                    return 45 + (slot == 0 ? 28 : slot == 1 ? 10 : 0) - ReadyPower(Foes, area) * 12;
                default:
                    return 0;
            }
        }

        private int ScoreReveal(string archetype, ZoneCardRef card, string area)
        {
            string id = Id(card);
            switch (archetype)
            {
                case Green:
                    return 0;
                case Spells when id == "XG001":
                    if (PendingEnemyTarget(card.Uid)) return 70;
                    if (DeckCount <= 1) return Hold;
                    if (End) return 80;
                    return WouldRevealSilverNow(Mana, Cost(card)) ? 62 : Hold;
                case Spells when id == "XG022" && Turn <= 2:
                    return End || PendingEnemyTarget(card.Uid) ? 60 : Hold;
                case Blue:
                    return id switch
                    {
                        "BQ030" => BlueFuel && DeckCount > 2 && !Live(id) && (End || Mana > Cost(card)) ? 62 : Hold,
                        "BQ036" => !Live(id) && DeckCount > 2 ? End || Contest ? 63 : 15 : Hold,
                        _ => 0,
                    };
                case Locking:
                    return id switch
                    {
                        "BH029" => IsTask(area) ? 60 : 32,
                        "BH027" => CoreLoss() >= 2 ? 52 : 0,
                        "BQ058" => Live(id) ? 0 : 45,
                        _ => 0,
                    };
                case Monastery:
                    return id == "BH023" && (End || Contest) ? 36 : 0;
                case Matriarch:
                    return id == "BH046" && (End || Contest) ? 35 + (Live("WM066") ? 12 : 0) + (Live("JZ064") ? 12 : 0)
                        : PurpleEngine(id) && (End || Contest) ? 48 + ScorePlay(archetype, card, area, null) / 3 : 0;
                case Criminal:
                    return id switch
                    {
                        "BQ082" => CriminalFuel && (End || Contest || PendingEnemyTarget(card.Uid)) ? 70 : Hold,
                        "CQ032" => Grave.Any(c => Id(c) == "CQ031" || HasSubtype(c, "梦境")) ? 58 : Hold,
                        "WM060" => End || Contest || Hand.Any(c => HasSubtype(c, "罪犯") && Cost(c) <= Mana - Cost(card)) ? 51 : Hold,
                        "BQ086" or "BQ087" => 36,
                        _ => 0,
                    };
                case Baku:
                    return id switch
                    {
                        "BQ006" => CouncilSeals >= 3 ? 82 : End && CouncilSeals >= 2 ? 25 : Hold,
                        "BQ001" => End ? 9 : Hold,
                        _ => 0,
                    };
                case Radio when RadioEngine(id):
                    string other = id == "WM004" ? "WM066" : "WM004";
                    if (!Live("WM095")) return Hold;
                    if (End && _snapshot?.FirstPlayerId != _seat && (Held(other) || Staged(other)))
                        return id == "WM004" ? 74 : 55;
                    return Contest && Staged(other) && Hand.Any(c => HasKeyword(c, "传闻")) ? 65 : Hold;
                default:
                    return 0;
            }
        }

        private int ScoreAbility(string archetype, string sourceUid, string effectId, string targetUid)
        {
            var source = Find(sourceUid);
            var target = Find(targetUid);
            string id = Id(source);
            switch (archetype)
            {
                case Anglican:
                    if (id == "XQ032" && effectId == "XQ032_2_RemoveFourToScoreAndDrawThree")
                        return DeckCount <= 3 ? Hold : Live("JC080") || PendingEnemyTarget(sourceUid) || End
                            ? 72 : Held("JC080") && Mana >= 6 ? Hold : 45;
                    if (id == "XG022") return DeckCount > 2 && (End || Hand.Count() <= 3) ? 42 : -20;
                    if (id == "XQ029" && target != null && target.ControllerId != _seat)
                        return PendingEnemyTarget(targetUid) || CriminalPayload(Id(target)) ? 54 : 15;
                    return 0;
                case Green:
                    return id == "BH012" && DeckCount > 2 ? 40 : 0;
                case Spells:
                    if (id == "XG006" && Live("XG001")) return 38;
                    if (id == "WM055") return _cards.Any(c => c.Zone == CardZone.SealedZone && c.SealedByUid == sourceUid) ? 36 : -20;
                    return 0;
                case Blue:
                    if (id == "BQ026" && target != null && target.ControllerId == _seat) return ScoreBluePlay(source, target.ZoneDetailId, target);
                    if (id == "BQ027") return Grave.Any(c => Template(c)?.CardName == "鲜血") ? 45 : -20;
                    return 0;
                case Locking:
                    if (id == "BH029" && CoreLoss() >= 2) return 48;
                    if (target?.ControllerId > 0 && target.ControllerId != _seat)
                        return (target.IsTapped ? 0 : 12) + target.CurrentPower * 5;
                    return 0;
                case Monastery:
                    return id == "JZ042" && Turn >= 3 ? 45 : 0;
                case Matriarch:
                    return id == "WM066" && Live("JZ064") ? 45 : 0;
                case Criminal:
                    if (id is "WM063" or "BQ091" or "XG028") return DeckCount <= 3 ? Hold : !CriminalFuel ? 42 : 18;
                    return 0;
                case Baku when id == "BQ005":
                    if (target == null) return 0;
                    if (target.ControllerId == _seat || target.IsTapped) return Hold;
                    return 25 + target.CurrentPower * 6 + target.CurrentInvestigation * 4 + target.CurrentStrength * 3;
                case Exposure when id == "XG022":
                    return DeckCount > 2 ? 37 : Hold;
                case Radio when RadioEngine(id):
                    return Live("WM095") && Hand.Any(c => HasKeyword(c, "传闻")) ? 38 : -20;
                default:
                    return 0;
            }
        }

        private string[] ChooseMulligan(string archetype, IReadOnlyList<ZoneCardRef> hand,
            Func<string, int?> costOf, Func<string, int> categoryOf)
        {
            var candidates = hand.Where(c => c != null && !string.IsNullOrEmpty(c.Uid)).ToArray();
            var keep = new HashSet<string>(StringComparer.Ordinal);
            int CostOf(ZoneCardRef c) => costOf?.Invoke(c.Uid) ?? Cost(c);
            bool Character(ZoneCardRef c) => categoryOf == null ? IsCharacter(c)
                : ((CardCategory)categoryOf(c.Uid) & CardCategory.Character) != 0;
            bool Asset(ZoneCardRef c) => !HasKeyword(c, "非资产") && Template(c)?.IsTaskArea != true;
            bool Contains(string id) => candidates.Any(c => Id(c) == id);
            int Value(ZoneCardRef c) => CostOf(c) + (Template(c)?.Investigation ?? 0) * 2
                + (Template(c)?.Strength ?? 0) + (Template(c)?.Power ?? 0) * 2;
            void Keep(IEnumerable<ZoneCardRef> cards)
            {
                foreach (var c in cards) keep.Add(c.Uid);
            }
            void KeepCode(string id, int max = 1) => Keep(candidates.Where(c => Id(c) == id).Take(max));
            void KeepAssets(CardColor color, int max = 1) => Keep(candidates.Where(c =>
                !keep.Contains(c.Uid) && Asset(c) && HasColor(c, color)).OrderBy(Value).Take(max));

            switch (archetype)
            {
                case Anglican:
                    KeepCode("XG022");
                    Keep(candidates.Where(c => Character(c) && CostOf(c) <= 3 && (Template(c)?.Investigation ?? 0) > 0)
                        .OrderByDescending(Value).Take(2));
                    if (keep.Count > 0) KeepCode("XQ032");
                    if (Contains("XG022") && candidates.Count(c => Id(c) != "JC081" &&
                        (HasDomain(c, MagicDomain.Divine) || Template(c)?.Organization == "圣贤")) >= 4) KeepCode("JC081");
                    Keep(candidates.Where(c => !keep.Contains(c.Uid) && Asset(c) && Id(c) != "BQ108").OrderBy(Value).Take(2));
                    break;
                case Green:
                    KeepCode("BH007");
                    KeepCode("JC014");
                    if (keep.Count > 0) KeepCode("BH009");
                    if (Contains("BH012"))
                    {
                        var host = candidates.Where(c => Character(c) && CostOf(c) <= 3 && !HasKeyword(c, "公开"))
                            .OrderByDescending(c => Id(c) == "LC002").ThenBy(c => keep.Contains(c.Uid)).ThenBy(Value).FirstOrDefault();
                        if (host != null)
                        {
                            keep.Add(host.Uid);
                            KeepCode("BH012");
                        }
                    }
                    KeepAssets(CardColor.Green);
                    KeepAssets(CardColor.Black);
                    break;
                case Spells:
                    // Mulligan for the engine. Do not lock generic assets before finding it.
                    foreach (var code in new[] { "XG001", "XG006", "XG022", "XQ028", "WM055" })
                        KeepCode(code);
                    if ((RelicTrials & BotPlanOptions.RelicOpening) != 0) KeepCode("XG006", 2);
                    if (Contains("XG001") && Contains("XG006") && keep.Count < 5)
                        Keep(candidates.Where(c => Id(c) is "BQ010" or "BQ009" or "WM090")
                            .OrderByDescending(c => Id(c) == "BQ010").Take(1));
                    break;
                case Blue:
                    KeepCode("BQ030");
                    KeepCode("JC034");
                    Keep(candidates.Where(c => !keep.Contains(c.Uid) && Asset(c) && HasDomain(c, MagicDomain.Blood)).OrderBy(Value).Take(2));
                    var cheap = candidates.Where(c => Character(c) && CostOf(c) <= 2).ToArray();
                    Keep(cheap.Where(c => !keep.Contains(c.Uid)).OrderByDescending(Value)
                        .Take(Math.Max(0, 2 - cheap.Count(c => keep.Contains(c.Uid)))));
                    break;
                case Locking:
                    KeepCode("BQ066");
                    KeepCode("BQ058");
                    KeepCode("BH029", 2);
                    KeepCode("BH027");
                    if (!Contains("BQ066") && !Contains("BQ058"))
                    {
                        KeepCode("BQ112", candidates.Length);
                        KeepCode("BQ114", candidates.Length);
                    }
                    KeepAssets(CardColor.Gray, 2);
                    KeepAssets(CardColor.Red);
                    break;
                case Monastery:
                    Keep(candidates.Where(c => Id(c) != "JC042" && Asset(c) && HasColor(c, CardColor.Red)).OrderBy(Value).Take(1));
                    KeepCode("JC042");
                    KeepCode("XG036");
                    if (keep.Count < 4 && (Contains("JC042") || Contains("XG036"))) KeepCode("BH024");
                    if (keep.Count < 4)
                    {
                        var followups = Contains("JC042") ? new[] { "JC045", "WM033", "BH023", "XG014" }
                            : new[] { "WM033", "BH023", "XG014", "JC045" };
                        Keep(followups.SelectMany(id => candidates.Where(c => Id(c) == id && !keep.Contains(c.Uid))).Take(1));
                    }
                    break;
                case Matriarch:
                    KeepCode("BH046");
                    KeepCode("XQ042");
                    if (keep.Count > 0)
                    {
                        Keep(candidates.Where(c => Id(c) is "XQ044" or "WM067" or "WM066" or "WM068" or "JZ062" or "JZ063")
                            .OrderByDescending(c => Id(c) is "XQ044" ? 7 : Id(c) is "WM067" ? 6 : 5 - CostOf(c)).Take(1));
                    }
                    else
                        KeepCode(Contains("JZ062") ? "JZ062" : "WM067");
                    break;
                case Criminal:
                    KeepCode("WM063");
                    KeepCode("BQ091");
                    KeepCode("XQ036");
                    if (!Contains("BQ091") && !Contains("XQ036")) KeepCode("XG028");
                    KeepAssets(CardColor.Black);
                    KeepAssets(CardColor.Purple);
                    if (candidates.Any(c => BotTactics.SebastianTarget(c) && CostOf(c) >= 4)) KeepCode("BQ082");
                    break;
                case Baku:
                    KeepCode("BQ005");
                    KeepCode("WM002");
                    KeepCode("BQ001");
                    KeepCode("BQ011");
                    if (keep.Count < 3) Keep(candidates.Where(c => Id(c) is "BH051" or "BQ006").Take(1));
                    KeepAssets(CardColor.Yellow);
                    KeepAssets(CardColor.Purple);
                    break;
                case Exposure:
                    KeepCode("BH032");
                    KeepCode("WM077");
                    KeepCode("XG022");
                    if (keep.Count < 2) KeepCode("XQ023");
                    KeepAssets(CardColor.White);
                    KeepAssets(CardColor.Gray);
                    break;
                case BotTactics.RevivalStyle:
                    KeepCode("XQ028");
                    KeepCode("BQ082");
                    if (!Contains("BQ082")) KeepCode("JC133");
                    if (Contains("JC130")) KeepCode("JC130");
                    else if (Contains("BQ074")) KeepCode("BQ074");
                    else if (!Contains("BQ082") && !Contains("JC133")) KeepCode("BH037");
                    Keep(candidates.Where(BotTactics.LargeRevival)
                        .OrderByDescending(c => Id(c) is "BQ059" or "CQ010")
                        .Take(Contains("BQ082") && (Contains("JC130") || Contains("BQ074")) ? 2 : 1));
                    break;
                case BotTactics.RadioStyle:
                    KeepCode("WM095");
                    KeepCode("WM063");
                    KeepCode("WM004");
                    KeepCode("JZ062");
                    if (Contains("WM095") && (Contains("WM063") || Contains("WM004")))
                    {
                        KeepCode("XQ041");
                        KeepCode("JC100");
                    }
                    break;
                case Radio:
                    KeepCode("WM004");
                    KeepCode("WM066");
                    KeepCode("WM095");
                    KeepAssets(CardColor.Purple);
                    KeepAssets(CardColor.Yellow);
                    KeepAssets(CardColor.Black);
                    break;
            }
            return candidates.Where(c => !keep.Contains(c.Uid)).Select(c => c.Uid).ToArray();
        }

        private int CoreLoss() => FaceUp.FirstOrDefault(c => c.Zone == CardZone.CouncilZone && Id(c) == "MSBQ02")
            ?.Counters?.GetValueOrDefault(Script.Data.Effects.GameMarkers.OutOfControl) ?? 0;
    }
}
