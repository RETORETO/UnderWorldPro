using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotCurvePlanner
    {
        private readonly BotTactics _midgame;
        private Held[] _rescueEyes;
        private Held[] RescueEyes => _rescueEyes ??= _hand.Where(c =>
        {
            if (!c.Eye || c.Price < 0 || c.Price > _mana + 1 || c.Card.ExtraCost != null ||
                !_goals.Any(g => g.Card.UID == c.Card.UID)) return false;
            var play = _snapshot.View?.PlayTargets?.Find(p => p.SourceUid == c.Uid);
            if (play == null || play.NormalPlayBlocked || play.ChoicePending) return false;
            if (!c.Card.CategoryFlag.HasFlag(CardCategory.Character) &&
                BotPlayProfile.Describe(c.Card) is not { AllowsArea: true, RequiresAreaAndCard: false }) return false;
            return _snapshot.AreaCards.Any(a => a?.Uid != null && play.AllowsArea(a.Uid) &&
                _midgame.TakesInvestigation(a.Uid, c.Card));
        }).ToArray();

        internal double MidEyeValue(string area, PlayerCardData card) =>
            _midgame != null && _midgame.NeedsDraw && _midgame.TakesInvestigation(area, card) ? 30 * _scale : 0;

        // A real alternative must leave the sole payoff in hand. Test the printed
        // cost against permanent assets, without borrowing today's discounts.
        private bool FundedCore(Held goal, bool replaceAsset)
        {
            if (goal == null || !goal.Finisher || goal.Card.ExtraCost != null || !_goals.Contains(goal) ||
                goal.Card.Cost > _assets.Length + 2 ||
                _hand.Any(c => c != goal && c.Card.UID == goal.Card.UID)) return false;
            if (!replaceAsset && _assets.Length >= goal.Card.Cost && Gap(goal.Card, _assets) == 0) return true;
            foreach (var first in _hand)
            {
                if (!first.Asset || first == goal || first.Finisher && replaceAsset) continue;
                if (_assets.Length + 1 >= goal.Card.Cost && Gap(goal.Card, _assets, first.Card) == 0) return true;
                var after = _assets.Append(first.Card).ToArray();
                if (_hand.Any(c => c.Asset && c != first && c != goal && Gap(goal.Card, after, c.Card) == 0))
                    return true;
            }
            return false;
        }

        private double MidAssetValue(Held item)
        {
            if (_midgame == null) return 0;
            if (_midgame.StableDraw) return FundedCore(item, true) ? -36 * _scale : 0;
            if (!_midgame.NeedsDraw || RescueEyes.Length == 0) return 0;

            // Do not spend the only usable eye to establish itself. When the only
            // way to restore supply uses a distant payoff, allow that trade.
            bool Funds(Held pay, Held eye) => pay != eye && pay.Asset && Gap(eye.Card, _assets, pay.Card) == 0;
            if (RescueEyes.Any(e => Funds(item, e) && (e.Price > _mana || Gap(e.Card, _assets) > 0)))
                return 34 * _scale;
            if (RescueEyes.Length == 1 && RescueEyes[0] == item && _hand.Any(c => Funds(c, item)))
                return -32 * _scale;
            return 0;
        }

        internal double MidDeployLoss(string uid, string area)
        {
            if (_midgame == null || !_midgame.StableDraw || _midgame.ContestedStar(area)) return 0;
            return FundedCore(_hand.FirstOrDefault(c => c.Uid == uid), false) ? 44 * _scale : 0;
        }
    }

    internal sealed partial class BotTactics
    {
        // The usual tactical list filters out cards without defense. A district
        // attachment can still supply stats. Keep this separate from ordinary scoring.
        internal static BotTactics ForContestForecast(GameSnapshot snap, int seat, BotBrain.ActionContext context)
        {
            var view = new BotTactics(snap, seat, context.Archetype, context.Opponent, context.OwnLibrary)
                { PlanOptions = context.PlanOptions };
            view._fieldLookup = view._cards.Where(c => c.Zone is CardZone.AreaZone or CardZone.AttachedZone &&
                !string.IsNullOrEmpty(c.ZoneDetailId) && (c.IsCovert || !c.IsHidden &&
                (c.CurrentDefense >= 0 || Template(c) is { } body &&
                    (body.CategoryFlag & CardCategory.CharacterOrAttachment) != 0)))
                .ToLookup(c => c.ZoneDetailId);
            return view;
        }

        private bool? _stableDraw;
        internal bool StableDraw => _stableDraw ??= CanDrawInCombat && _snapshot.AreaCards.Any(a =>
        {
            if (a?.Uid is not string area || !Pending(area, CombatType.Investigation) ||
                ProjectedClaimant(area) != 0) return false;
            // Count only eyes which could still be here after visible combat.
            int safe = _field[area].Where(c => c.ControllerId == _seat && !c.IsTapped && !c.IsHidden && !c.IsCovert &&
                (c.CurrentDefense < 0 || BattleLoss(c) < RemainingDefense(c) || HasBattleImmunity(c) || PreventsDamage(c)))
                .Sum(c => Stat(c, CombatType.Investigation));
            return safe > Total(area, 3 - _seat, CombatType.Investigation);
        });

        private bool CanDrawInCombat => LibraryBudget() > 0 && !DrawBlocked(_seat);
        internal bool NeedsDraw => !StableDraw && CanDrawInCombat;

        internal bool TakesInvestigation(string area, PlayerCardData card)
        {
            if (area == null || card == null || !Pending(area, CombatType.Investigation)) return false;
            int margin = Total(area, _seat, CombatType.Investigation) - Total(area, 3 - _seat, CombatType.Investigation);
            return margin <= 0 && margin + PrintedStat(card, CombatType.Investigation, _snapshot.FirstPlayerId == _seat) > 0;
        }

        internal bool ContestedStar(string area)
        {
            int other = Total(area, 3 - _seat, CombatType.Power);
            int gap = Total(area, _seat, CombatType.Power) - other;
            return gap == -1 || gap == 0 && other > 0 || ClaimSwing(area, gap, gap + 1) > 0;
        }
    }
}
