using System;
using System.Collections.Generic;
using System.Linq;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal const string MeditationAbility = "XQ032_2_RemoveFourToScoreAndDrawThree";
        private bool OwnHandCard(ZoneCardRef c, string code) => c.Zone == CardZone.Hand &&
            c.ZoneOwnerId == _seat && !c.IsHidden && IsCard(c, code);
        private bool ScoringBody(ZoneCardRef c, string code) => c.Zone == CardZone.AreaZone &&
            c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, code);
        private ZoneCardRef Professor => _cards.FirstOrDefault(c => ScoringBody(c, "JC080"));
        private int MissingPoints => _player.VictoryThreshold - _player.ScoreTotal;

        // The score already includes any meditation paid onto the stack. Only count
        // other live, eligible sources. The draw is a later, interruptible effect.
        private int? _availableMeditations;
        private int AvailableMeditations => _availableMeditations ??= _cards.Count(c =>
            c.ControllerId == _seat && c.Zone == CardZone.AttachedZone && ActiveFieldCard(c) && IsCard(c, "XQ032") &&
            c.Counters?.GetValueOrDefault("冥想标志") >= 4 &&
            _snapshot.View?.ActivationAbilities?.Any(a => a.SourceUid == c.Uid &&
                a.EffectId == MeditationAbility && a.Activatable) == true);

        private int MarksToWin(string area)
        {
            int threshold = Prize(area).Threshold;
            if (threshold <= 0) return int.MaxValue;
            var (mine, enemy) = ClaimMarks(area);
            return Math.Max(0, Math.Max(threshold, enemy + 1) - mine);
        }

        // The candidate district replaces its forecast, never adds a second copy.
        // Printed points, destruction and surviving children are local to each district.
        internal bool AnglicanFinish(string area, int meditations, int newChildren = 0)
        {
            int missing = MissingPoints - meditations;
            if (missing <= 0) return true;
            foreach (var slot in _snapshot.AreaCards)
            {
                string id = slot?.Uid;
                if (id == null || Prize(id).Threshold <= 0 || id != area && ProjectedClaimant(id) != _seat) continue;
                int children = _field[id].Count(c => ScoringBody(c, "JC079") && !PendingLethalTargeting(c));
                missing -= children + (id == area ? newChildren : 0);
                if (missing <= 0) return true; // OnAreaWon scores before district cleanup.
                missing -= ScoreFromClaim(id, _seat, DestructionMarks(id));
            }
            return missing <= 0;
        }

        private int BattleRisk(string area) => Pending(area, CombatType.Strength)
            ? Math.Max(0, Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength)) : 0;

        private bool MustRace() => _snapshot.AreaCards.Any(a => a?.Uid != null &&
            ProjectedClaimant(a.Uid) == 3 - _seat && IsWinningClaim(a.Uid, 3 - _seat));

        private bool ExposedProfessor(ZoneCardRef professor) => PendingLethalTargeting(professor) ||
            !PreventsDamage(professor) && BattleRisk(professor.ZoneDetailId) >= RemainingDefense(professor);

        private int AffordableChildren(string area, int mana)
        {
            if (mana <= 0) return 0;
            int count = 0;
            foreach (var c in _cards.Where(c => OwnHandCard(c, "JC079")))
            {
                var play = _snapshot.View?.PlayTargets?.Find(row => row.SourceUid == c.Uid);
                if (play == null || play.NormalPlayBlocked || !play.AllowsArea(area) || !MeetsLoyalty(Template(c))) continue;
                int price = Template(c).Cost;
                if (mana < price) break;
                mana -= price;
                count++;
            }
            return count;
        }

        internal double? ScoringRole(ZoneCardRef card, string area, int afterCost)
        {
            if (MarksToWin(area) is 0 or int.MaxValue || _stack.Any(e => e.WonAreaUid == area)) return null;
            int books = AvailableMeditations;
            int draws = DrawBlocked(_seat) ? 0 : Math.Min(books, LibraryBudget() / 3) * 3;
            bool close = MarksToWin(area) <= draws;
            bool natural = ProjectedClaimant(area) == _seat;
            int risk = BattleRisk(area);
            var professor = Professor;
            if (IsCard(card, "JC080"))
            {
                if (professor != null) return null;
                if (close && AnglicanFinish(area, books, AffordableChildren(area, afterCost))) return 410;
                // Preserve the three eyes. Avoid paying six to leave immediately or die in battle.
                if (risk >= 2 || natural) return -155;
                if (ProjectedClaimant(area) == 3 - _seat) return -110;
                return 104 + Math.Min(2, books) * 12 +
                    (Total(area, _seat, CombatType.Investigation) <= Total(area, 3 - _seat, CombatType.Investigation) ? 18 : 0);
            }
            bool burst = professor?.ZoneDetailId == area && close;
            if (!natural && !burst) return null;
            // Count a second child only when it too has a legal place and its own mana.
            int companions = AffordableChildren(area, afterCost + Template(card).Cost);
            bool finish = AnglicanFinish(area, books, Math.Max(1, companions));
            if (risk > 0 && !burst) return null;
            if (finish) return 460;
            if (!natural || risk > 0) return null;
            return 76;
        }

        // Re-evaluate after each draw. A child may still be on the stack when we
        // activate a book. District wins are checked only after the stack clears.
        internal double MeditationValue(string uid, int handSize, bool manageResources = false)
        {
            if (MissingPoints <= 1) return 900;
            int books = AvailableMeditations;
            if (_stack.Any(e => e.EffectId == MeditationAbility && e.ControllerId == _seat))
                return BotArchetypePolicy.Hold;
            if (books >= MissingPoints) return 540;
            if (LibraryBudget() < 3 && !DrawBlocked(_seat)) return BotArchetypePolicy.Hold;
            var professor = Professor;
            if (professor != null && !DrawBlocked(_seat))
            {
                string area = professor.ZoneDetailId;
                if (MarksToWin(area) <= Math.Min(books, LibraryBudget() / 3) * 3 && AnglicanFinish(area, books))
                    return 380;
                if (ExposedProfessor(professor)) return 140;
            }
            if (PendingLethalTargeting(Find(uid)) || MustRace()) return 115;
            if (_stack.Any(e => e.ControllerId == _seat && e.SourceTemplateUid?.StartsWith("JC080_", StringComparison.Ordinal) == true))
                return BotArchetypePolicy.Hold;
            if (DrawBlocked(_seat)) return BotArchetypePolicy.Hold;
            if (handSize <= 2) return 80;
            if (manageResources && handSize == 3 && professor == null &&
                (_snapshot.TurnCount < 5 || !_cards.Any(c => OwnHandCard(c, "JC080"))) &&
                !PendingDrawEngine() && LibraryBudget() >= 6) return 88;
            if (professor != null || _cards.Any(c => OwnHandCard(c, "JC080")) || handSize >= 4)
                return BotArchetypePolicy.Hold;
            return 44;
        }

        internal bool DelayProfessorClaim(string uid, string id, int drawCount)
        {
            bool draw = id == "JC080_1_PlaceMarksOnDraw";
            if (!draw && id?.EndsWith("_RenownTrigger", StringComparison.Ordinal) != true &&
                id != "XQ031_0_Renown" && id != "Keyword_声望") return false;
            var professor = Professor;
            if (professor == null || _player == null || Find(uid)?.ZoneDetailId != professor.ZoneDetailId) return false;
            string area = professor.ZoneDetailId;
            int marks = draw ? drawCount : 1;
            int gap = MarksToWin(area);
            if (marks <= 0 || gap <= 0 || marks < gap || AnglicanFinish(area, 0) ||
                ExposedProfessor(professor) || MustRace() || LibraryBudget() < 3) return false;
            // An optional ability can be declined. The district win itself cannot.
            return ProjectedClaimant(area) != 3 - _seat;
        }

        internal double ScoringAsset(ZoneCardRef card, IReadOnlyList<ZoneCardRef> hand)
        {
            if (hand.Count <= 1) return 0;
            bool spare = hand.Any(c => c.Uid != card.Uid && c.TemplateUid == card.TemplateUid);
            if (IsCard(card, "JC080") && Professor == null && !spare) return -94;
            if (IsCard(card, "XQ032")) return -50;
            if (IsCard(card, "JC079")) return spare ? -5 : _snapshot.TurnCount < 4 ? -22 : -65;
            return 0;
        }
    }
}
