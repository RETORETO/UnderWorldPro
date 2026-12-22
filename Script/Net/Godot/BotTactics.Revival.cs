using System;
using System.Linq;
using Script.Enums;
using Script.Manager;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal const string RevivalStyle = "revival";
        internal const string RevivalVersion = "revival-v1";
        internal const string Corpse = "JC133_1_ReviveGraveyardCharacterFaceUp";
        internal const string Expert = "BQ082_2_EnterDuelPlusTwoThenReviveIfWon";
        internal const string Serpent = "BQ087_3_PrepStepReviveToRandomArea";
        internal const string Fleet = "BQ059_4_RecruitByPrintedCost";

        // Offline v1 control: change only the decision to spend X=0 to forgo a claim.
        internal const string FleetControl = "revival-v1-no-tap";
        internal const string RevivalEndStyle = "revival-close";
        internal const string RevivalEndVersion = "revival-v2";
        internal const string Scavenger = "BQ081_3_GraveyardCharacterThenDestroyAttachment";
        internal const string JudgeDraw = "CQ010_2_EnterDrawDiscardRepeatPerSecret";
        internal static bool IsRevival(string style) => style is RevivalStyle or RevivalEndStyle or FleetControl;
        internal bool RevivalEndgame => _archetype == RevivalEndStyle;

        // A won district can refill the library only AFTER the investigation in that district.
        private int InvestigationLanes => _field.Count(group => group.Key != null &&
            Total(group.Key, _seat, CombatType.Investigation) > Total(group.Key, 3 - _seat, CombatType.Investigation));
        private bool NearVictory => _player != null && _player.VictoryThreshold > 0 &&
            _player.VictoryThreshold - _player.ScoreTotal <= 3;
        private int NextRoundReserve => 2 + InvestigationLanes + (NearVictory ? 2 : 0);
        // With a full hand and no opposing bodies, cash in the uncontested score.
        // Count opposing hand backs and covert occupants without inspecting their identities.
        private bool FreeClaim => _cards.Count(MyHandCard) >= 6 &&
            _cards.Count(k => k.Zone == CardZone.Hand && k.ZoneOwnerId == 3 - _seat) <= 2 &&
            !_cards.Any(k => k.ControllerId == 3 - _seat && k.Zone == CardZone.AreaZone && (k.IsCovert || Character(k)));
        private bool CloseRace => NearVictory || LibraryBudget() <= NextRoundReserve + 3;

        internal bool SkipRevivalTrigger(string id)
        {
            if (id == JudgeDraw)
            {
                int draws = 1 + SecretMarks;
                int enemyHand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == 3 - _seat);
                return LibraryBudget() - draws < NextRoundReserve ||
                    CloseRace && (enemyHand == 0 || draws > enemyHand + 1 && _cards.Count(MyHandCard) >= 4);
            }
            if (id == Scavenger)
                return _cards.Any(k => k.Zone == CardZone.AttachedZone) &&
                    !_cards.Any(k => k.Zone == CardZone.AttachedZone && k.ControllerId == 3 - _seat);
            return false;
        }

        internal double RevivalMark(string area)
        {
            var (mine, enemy) = ClaimMarks(area);
            int score = ScoreFromClaim(area, _seat, DestructionMarks(area));
            if (Claimable(area, mine + 1, enemy)) return (IsWinningClaim(area, _seat) ? 400 : 180) + score;
            int lead = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            int need = Math.Max(enemy + 1, Prize(area).Threshold) - mine;
            if (lead >= need) return 0;
            return (IsWinningClaim(area, _seat) ? 60 : 20) + 4 * score - 5 * (need - lead);
        }

        private double RevivalFinish(string area, ZoneCardRef card, string effect)
        {
            if (!RevivalEndgame || !CloseRace || area == null || effect != Corpse || Template(card) is not { } t) return 0;
            var (mine, enemy) = ClaimMarks(area);
            int lead = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            int swing = IsCard(card, "JC052") ? t.Power : lead + t.Power;
            if (Claimable(area, mine + Math.Max(0, lead), enemy)) return 0;
            return Claimable(area, mine + Math.Max(0, swing), enemy)
                ? IsWinningClaim(area, _seat) ? 200 : 55 : Math.Clamp(swing, -3, 3) * 4;
        }

        // Opt-in timing helpers. Legality and cost still come from the server projection.
        internal bool DelayUntilCombat(bool threatened, bool hasPayoff) =>
            !threatened && (_phase < PreCombat || !hasPayoff || _stack.Length != 0);

        internal bool TapToKeepDistrict(string uid)
        {
            var c = Find(uid);
            if (c == null || c.ControllerId != _seat || !Character(c) || c.IsTapped || _stack.Length != 0) return false;
            string area = c.ZoneDetailId;
            // Taking a district returns its occupants to the deck. Do not keep drawing into exhaustion.
            if (_archetype == FleetControl || LibraryBudget() <= 7 || RevivalEndgame && (CloseRace || FreeClaim)) return false;
            if (area == null || _phase != CombatStrength || Pending(area, CombatType.Strength) ||
                !Pending(area, CombatType.Power) || IsWinningClaim(area, _seat)) return false;
            int lead = Total(area, _seat, CombatType.Power) - Total(area, 3 - _seat, CombatType.Power);
            int after = lead - Stat(c, CombatType.Power);
            var (mine, theirs) = ClaimMarks(area);
            return lead > 0 && Claimable(area, mine + lead, theirs) &&
                !Claimable(area, mine + Math.Max(0, after), theirs) &&
                !Claimable(area, theirs + Math.Max(0, -after), mine);
        }

        internal static bool LargeRevival(ZoneCardRef c) => IsCard(c, "BQ059") || IsCard(c, "CQ010") ||
            IsCard(c, "BQ087") || IsCard(c, "JC052") || IsCard(c, "LC014");
        private bool MyHandCard(ZoneCardRef c) => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat;
        private bool HoldingRevival(string id) => _cards.Any(c => MyHandCard(c) && IsCard(c, id));
        private bool ExpertReady => HoldingRevival("BQ082") || _cards.Any(c => c.ControllerId == _seat &&
            c.IsCovert && c.Zone == CardZone.AreaZone && IsCard(c, "BQ082"));
        private bool InPlay(ZoneCardRef c) => _cards.Any(k => k.ControllerId == _seat && Character(k) &&
            k.TemplateUid == c.TemplateUid && !string.IsNullOrEmpty(Template(c)?.UniqueField));
        internal bool RevivalReady => !_snapshot.GraveyardLocked && Grave(_seat).Any(c => LargeRevival(c) && !InPlay(c));
        private int SecretMarks => _cards.FirstOrDefault(c => c.Zone == CardZone.CouncilZone &&
            c.ZoneOwnerId == _seat)?.Counters?.TryGetValue(CouncilMarks.Secret, out int m) == true ? m : 0;

        internal double RevivalValue(ZoneCardRef c, string area, string effect)
        {
            if (c == null || _snapshot.GraveyardLocked || InPlay(c)) return -200;
            bool expert = effect == Expert;
            if (IsCard(c, "CQ010"))
            {
                int hand = _cards.Count(k => k.Zone == CardZone.Hand && k.ZoneOwnerId == 3 - _seat);
                int repeats = 1 + SecretMarks + (expert ? 1 : 0);
                if (RevivalEndgame && (SkipRevivalTrigger(JudgeDraw) || LibraryBudget() - repeats < NextRoundReserve))
                    return 72;
                return LibraryBudget() < repeats ? -90 : 86 + 10 * Math.Min(repeats, hand) +
                    (hand > 0 && hand <= repeats ? 29 : 0) + (hand >= 4 ? 12 : 0);
            }
            if (IsCard(c, "BQ059"))
            {
                int threats = _cards.Count(k => k.ControllerId == 3 - _seat && Character(k) &&
                    (k.CurrentStrength > 0 || k.CurrentInvestigation > 0));
                return 96 + Math.Min(4, threats) * 9 + (area != null && _field[area].Any(k =>
                    k.ControllerId == 3 - _seat && !k.IsTapped) ? 7 : 0);
            }
            if (IsCard(c, "JC052"))
            {
                if (area == null || effect == Serpent) return 8;
                int swing = _field[area].Where(k => Character(k) || k.IsCovert)
                    .Sum(k => (k.ControllerId == _seat ? -1 : 1) * (k.IsCovert ? 18 : 21 + 3 * (Template(k)?.Cost ?? 0)));
                return 24 + swing + (swing > 0 && IsWinningClaim(area, 3 - _seat) ? 55 : 0);
            }
            if (IsCard(c, "BQ087")) return Grave(_seat).Any(k => k.Uid != c.Uid && LargeRevival(k)) ? 87 : 52;
            if (IsCard(c, "LC014")) return expert ? 74 : 90;
            if (IsCard(c, "BQ082")) return effect != Expert && RevivalReady ? 82 : 2;
            return Template(c)?.Cost ?? 0;
        }

        internal double RevivalLanding(string area, string effect) => Grave(_seat)
            .Where(c => Template(c)?.CategoryFlag.HasFlag(CardCategory.Character) == true &&
                (effect != Expert || Template(c)?.SubCategories.Contains("学者") != true))
            .Select(c => RevivalValue(c, area, effect) + RevivalFinish(area, c, effect) + (IsCard(c, "JC052") ? 0 :
                Math.Clamp(Landing(area, Template(c)), -15, 15))).DefaultIfEmpty(-100).Max();

        internal double RevivalDiscard(ZoneCardRef c)
        {
            if (c == null || !MyHandCard(c)) return -250;
            if (LargeRevival(c))
            {
                bool lastBid = ExpertReady && RevivalReady && _cards.Count(k => MyHandCard(k) && LargeRevival(k)) == 1;
                if (lastBid) return -85;
                if (IsCard(c, "LC014") && ExpertReady && _cards.Any(k => MyHandCard(k) && LargeRevival(k) && k != c)) return 22;
                return RevivalValue(c, null, ExpertReady ? Expert : Corpse) + (RevivalReady ? 0 : 45);
            }
            if (IsCard(c, "XQ034")) return 30;
            if (IsCard(c, "BQ082") || IsCard(c, "JC133")) return -100;
            return -(Template(c)?.Cost ?? 0);
        }

        internal int RevivalReserve(int mana)
        {
            if (_phase > ActionSecond || !RevivalReady) return 0;
            int assets = _cards.Count(k => k.Zone == CardZone.AssetZone && k.ZoneOwnerId == _seat);
            int potential = mana + (_player?.EstablishAssetCount > 0 ? 1 : 0);
            if (ExpertReady && potential >= 4 && assets >= 3)
                return potential >= 5 && HoldingRevival("BQ082") && _player?.DeployCovertCount > 0 ? 5 : 4;
            return HoldingRevival("JC133") && potential >= 5 && assets >= 4 ? 5 : 0;
        }

        internal int RevivalAsset(ZoneCardRef c)
        {
            int Count(CardColor color) => _cards.Count(k => k.Zone == CardZone.AssetZone && k.ZoneOwnerId == _seat &&
                Template(k)?.Colors.Contains(color) == true);
            int white = Count(CardColor.White), black = Count(CardColor.Black);
            var next = white == 0 ? CardColor.White : black < 2 ? CardColor.Black : CardColor.White;
            int bonus = Template(c)?.Colors.Contains(next) == true && (white < 2 || black < 2) ? 94 : 0;
            if (_cards.Count(k => MyHandCard(k) && k.TemplateUid == c.TemplateUid) > 1) return bonus + 22;
            if (IsCard(c, "BQ082") || IsCard(c, "JC133")) return -160;
            if (LargeRevival(c)) return bonus - (_cards.Count(k => MyHandCard(k) && LargeRevival(k)) <= 2 ? 94 : 18);
            if (IsCard(c, "JC130") || IsCard(c, "BQ074") || IsCard(c, "XQ028") && _snapshot.TurnCount <= 2) return bonus - 68;
            return bonus;
        }

        internal bool StopOptionalDraw => RevivalEndgame && (LibraryBudget() <= NextRoundReserve + 4 ||
            NearVictory && _cards.Count(MyHandCard) >= 4 && LibraryBudget() <= 16) || LibraryBudget() <= 7 ||
            _cards.Count(MyHandCard) >= 6 && LibraryBudget() <= 14;

        internal double RevivalPlay(ZoneCardRef c, string area)
        {
            if (RevivalEndgame && IsCard(c, "BQ081") && Grave(_seat).Any(k =>
                Template(k)?.CategoryFlag.HasFlag(CardCategory.Character) == true))
                return _cards.Any(k => k.Zone == CardZone.AttachedZone && k.ControllerId == 3 - _seat) ? 83 :
                    LibraryBudget() <= 4 ? 70 : 0;
            if (StopOptionalDraw && (IsCard(c, "JC130") || IsCard(c, "BQ074") || IsCard(c, "XQ034") ||
                IsCard(c, "LC013") || IsCard(c, "BH037"))) return -200;
            if (IsCard(c, "BQ082")) return RevivalReady && LibraryBudget() > 1 ? RevivalLanding(area, Expert) : -120;
            if (IsCard(c, "JC133")) return RevivalReady ? 165 : -105;
            if (IsCard(c, "XQ028") && _snapshot.TurnCount <= 3) return 86;
            if (IsCard(c, "JC130") || IsCard(c, "BQ074"))
                return LibraryBudget() < 3 ? -130 : !RevivalReady && _cards.Any(k => MyHandCard(k) && LargeRevival(k)) ? 103 : 45;
            if (IsCard(c, "BH037"))
            {
                int hand = _cards.Count(MyHandCard);
                if (hand < 3 || LibraryBudget() <= hand || HoldingRevival("BQ082") || HoldingRevival("JC133")) return -140;
                return _cards.Any(k => MyHandCard(k) && LargeRevival(k)) ? 72 : -44;
            }
            return 0;
        }

        internal double ExpertConceal(ZoneCardRef c, string area, int afterCost)
        {
            if (!IsCard(c, "BQ082")) return LargeRevival(c) || IsCard(c, "JC133") ? -140 : 0;
            if (!RevivalReady || LibraryBudget() <= 1 || afterCost < 4 && _snapshot.TurnCount != 3) return -120;
            if (afterCost >= 4 && !MeetsLoyalty(Template(c))) return -120;
            return RevivalLanding(area, Expert) + (afterCost >= 4 ? 105 : 40);
        }
    }
}
