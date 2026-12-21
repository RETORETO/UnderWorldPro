using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal bool ReadyForAngelSearch() => _snapshot.TurnCount >= 3 && !AngelInPlay();

        private bool BlackSacrificeRisk() => _cards.Any(c => !c.IsHidden && c.ZoneOwnerId == 3 - _seat &&
            (c.Zone == CardZone.AssetZone && Template(c)?.Colors.Contains(CardColor.Black) == true ||
             c.Zone == CardZone.CouncilZone && CardTemplateLookup.ResolveByUid(c.TemplateUid) is CouncilCardData council &&
             council.Colors.Contains(CardColor.Black)));

        // Only reorder already offered actions. After the first action the server
        // supplies a fresh view, including any responses or changed reveal costs.
        internal BotBrain.PlannedAction? BeforeAngel(BotBrain.PlannedAction play, IReadOnlyList<ZoneCardRef> hand,
            List<(BotBrain.PlannedAction Action, double Score)> offers, BotBrain.ActionContext context, int mana,
            bool preserveFollowUp = false)
        {
            foreach (var (move, _) in offers)
                if (move.Kind == PlayerIntent.Kind.ActivateAbility && move.Args.Length >= 2 &&
                    move.Args[1] == "XG022_5_TapFindShield") return preserveFollowUp ? null : move;
            if (mana <= 0 || !BlackSacrificeRisk() || _cards.Any(c => c.ControllerId == _seat &&
                Character(c) && Template(c)?.Cost <= 3 && BattleRisk(c.ZoneDetailId) < RemainingDefense(c))) return null;
            var angel = Find(play.Args[0]);
            var template = Template(angel);
            if (template == null || context.QualifiesForReveal == null) return null;
            int price = context.PlayCost?.Invoke(angel.Uid) ?? template.Cost;
            int? now = AngelPrice(angel, template, price, hand, context.QualifiesForReveal);
            if (preserveFollowUp && (now == null || _cards.Any(c => c.ControllerId == _seat && Character(c)))) return null;
            foreach (var (move, score) in offers.OrderByDescending(o => o.Score))
            {
                if (move.Kind != PlayerIntent.Kind.PlayCard || move.Args.Length != 2 || score <= 0) continue;
                var body = Find(move.Args[0]);
                var data = Template(body);
                if (body?.Zone != CardZone.Hand || data == null || !data.CategoryFlag.HasFlag(CardCategory.Character) ||
                    data.Cost > 3 || IsCard(body, "JC079") || BattleRisk(move.Args[1]) >= data.Defense) continue;
                int cost = context.PlayCost?.Invoke(body.Uid) ?? data.Cost;
                int? later = AngelPrice(angel, template, price, hand.Where(c => c.Uid != body.Uid).ToArray(),
                    context.QualifiesForReveal);
                if (cost < 0 || later == null || later > mana - cost) continue;
                if (preserveFollowUp && later > now)
                {
                    // Compare the best remaining legal investigation play, or one shield response.
                    int left = mana - cost;
                    if (hand.Any(c => OwnHandCard(c, "JC078")) && left - now >= 1 && left - later < 1) continue;
                    if (offers.Any(o => o.Action.Kind == PlayerIntent.Kind.PlayCard && o.Score > 0 &&
                        o.Action.Args.Length == 2 && o.Action.Args[0] != body.Uid && o.Action.Args[0] != angel.Uid &&
                        Find(o.Action.Args[0]) is { Zone: CardZone.Hand } other &&
                        Template(other) is { Investigation: > 0 } eye && eye.CategoryFlag.HasFlag(CardCategory.Character) &&
                        (context.PlayCost?.Invoke(other.Uid) ?? eye.Cost) is int fee &&
                        fee <= left - now && fee > left - later)) continue;
                }
                return move;
            }
            return null;
        }

        internal double AngelTenure(string area, PlayerCardData angel)
        {
            if (Prize(area).Threshold <= 0 || !Pending(area, CombatType.Power) ||
                _stack.Any(e => e.WonAreaUid == area)) return 0;
            int opponent = 3 - _seat;
            var (mine, theirs) = ClaimMarks(area);
            int gap = Total(area, _seat, CombatType.Power) - Total(area, opponent, CombatType.Power);
            int after = gap + angel.Power;
            bool takes = Claimable(area, mine + Math.Max(0, after), theirs + Math.Max(0, -after));
            bool lost = Claimable(area, theirs + Math.Max(0, -after), mine + Math.Max(0, after));
            if (takes && !Claimable(area, mine + Math.Max(0, gap), theirs + Math.Max(0, -gap)) &&
                AnglicanFinish(area, 0)) return 140;
            if (!lost && ProjectedClaimant(area) == opponent && IsWinningClaim(area, opponent)) return 110;
            if (MustRace() || LibraryBudget() < 2) return 0;
            if (lost || takes) return -30;
            if (BattleRisk(area) - angel.Strength >= angel.Defense &&
                (!IncomingSpiritPreventsDamage(area, angel) || EnemyTrauma(area) >= angel.Defense)) return -28;
            // A face-down card only contributes its public presence and displayed power.
            if (!_field[area].Any(c => c.Zone == CardZone.AreaZone && c.ControllerId == opponent &&
                (c.IsCovert || Character(c)))) return 0;
            int eyes = Total(area, _seat, CombatType.Investigation) + angel.Investigation -
                       Total(area, opponent, CombatType.Investigation);
            return (after is 0 or 1 ? 23 : 12) + (eyes > 0 ? 8 : eyes == 0 ? 2 : -9);
        }

        internal bool IsOwnMatuta(string uid) => Find(uid) is { } card && ScoringBody(card, "XG022");

        internal bool HasShieldInLibrary(int? submitted, int? remaining = null)
        {
            // Visible() supplies no library inventory. Its default empty list is not a count of zero.
            if (remaining.HasValue) return remaining.Value > 0;
            if (_ownLibrary != null || _opponent?.OwnDeck.Count > 0)
                return OwnLibraryCount("JC078") > 0;
            if (_snapshot.View?.ViewerPlayerId == _seat && !_cards.Any(c => c.Zone == CardZone.Deck && c.ZoneOwnerId == _seat))
                return false;
            // A client without a scoped library count only knows the submitted list and visible copies.
            return submitted is not int copies || copies > _cards.Count(c => c.Zone != CardZone.Deck &&
                c.OwnerId == _seat && !c.IsHidden && IsCard(c, "JC078"));
        }

        internal bool ShieldSavesMatuta(string uid)
        {
            var matuta = Find(uid);
            if (matuta == null || !ScoringBody(matuta, "XG022") || matuta.CurrentDefense <= 0 ||
                PreventsDamage(matuta) || HasBattleImmunity(matuta)) return false;

            if (_stack.Length > 0 && ProjectedStack.Cards.TryGetValue(uid, out var after))
            {
                var protectedBoard = ProjectStack(shieldTarget: uid);
                var protectedMatuta = protectedBoard.Cards[uid];
                if (protectedMatuta.Departure != null) return false;
                if (after.Departure != null) return true;
                if (_phase < TurnManager.TurnPhase.PreCombat || ProjectedDamageProtection(after, ProjectedStack)) return false;
                return ProjectedBattleLoss(matuta, ProjectedStack) >= ProjectedHealth(after, ProjectedStack) &&
                    EnemyTrauma(matuta.ZoneDetailId) < ProjectedHealth(protectedMatuta, protectedBoard);
            }

            int health = RemainingDefense(matuta);
            return _phase >= TurnManager.TurnPhase.PreCombat && BattleLoss(matuta) >= health &&
                EnemyTrauma(matuta.ZoneDetailId) < health;
        }

        internal bool ShieldWouldBlockAngel(ZoneCardRef shield, int shieldCost, IReadOnlyList<ZoneCardRef> hand,
            BotBrain.ActionContext context, int mana)
        {
            var actionPhase = _snapshot.FirstPlayerId == _seat
                ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond;
            if (_phase > actionPhase || AngelInPlay()) return false;

            bool affordableNow = false;
            var afterShield = hand.Where(c => c.Uid != shield.Uid).ToArray();
            foreach (var angel in afterShield.Where(c => OwnHandCard(c, "JC081")))
            {
                var template = context.TemplateOf?.Invoke(angel.Uid) ?? Template(angel);
                if (template == null || template.CannotBePlayedNormally) continue;
                var row = _snapshot.View?.PlayTargets?.Find(play => play.SourceUid == angel.Uid);
                if (row?.LegalAreaUids is { Count: 0 }) continue;
                int price = context.PlayCost?.Invoke(angel.Uid) ?? template.Cost;
                int? now = AngelPrice(angel, template, price, hand, context.QualifiesForReveal);
                if (now is not int before || before > mana) continue;
                affordableNow = true;
                int? later = AngelPrice(angel, template, price, afterShield, context.QualifiesForReveal);
                if (later is int after && after <= mana - shieldCost) return false;
            }
            return affordableNow;
        }

        internal bool RenewableShield(string target, int? submitted, IReadOnlyList<ZoneCardRef> hand, int cost)
        {
            var matuta = Find(target);
            if (matuta == null || !ScoringBody(matuta, "XG022") || submitted is not int copies ||
                LibraryBudget() < 1 || copies <= _cards.Count(c => c.OwnerId == _seat && !c.IsHidden &&
                    c.Zone != CardZone.Deck && IsCard(c, "JC078"))) return false;
            int left = _player.AvailableMana - cost;
            if (left < 0) return false;
            if (_snapshot.TurnCount < 3 || !hand.Any(c => OwnHandCard(c, "JC081")) || AngelInPlay()) return true;
            // For this all-Sage list, shield and angel are both excluded from the reveal.
            return left >= Math.Max(0, 7 - (hand.Count - 2));
        }

        private bool PendingDrawEngine() => _snapshot.AreaCards.Any(a => a?.Uid != null &&
            Pending(a.Uid, CombatType.Investigation) &&
            Total(a.Uid, _seat, CombatType.Investigation) > Total(a.Uid, 3 - _seat, CombatType.Investigation));

        internal double AnglicanPlacement(ZoneCardRef card, string area, IReadOnlyList<ZoneCardRef> hand)
        {
            if (IsCard(card, "LC011") && Pending(area, CombatType.Investigation) && !card.PrintedEffectsSuppressed)
            {
                int enemy = Total(area, 3 - _seat, CombatType.Investigation);
                int mine = Total(area, _seat, CombatType.Investigation);
                if (enemy > 0 && mine <= enemy && mine + Template(card).Investigation > enemy)
                    return 52 + (BattleRisk(area) >= Template(card).Defense ? 13 : 0);
            }
            if (IsCard(card, "XQ031") && BattleRisk(area) < 2)
            {
                if (Professor != null) return ExposedProfessor(Professor) ? 88 : 46;
                if (hand.Any(c => OwnHandCard(c, "JC080"))) return 31;
            }
            return 0;
        }

        internal double AnglicanReserve(ZoneCardRef card, IReadOnlyList<ZoneCardRef> hand)
        {
            if (hand.Count < 2 || hand.Any(c => c.Uid != card.Uid && c.TemplateUid == card.TemplateUid)) return 0;
            if (IsCard(card, "JC080") && Professor == null && _snapshot.TurnCount >= 4 &&
                (_cards.Any(c => ScoringBody(c, "XQ031") || c.ControllerId == _seat &&
                    c.Zone == CardZone.AttachedZone && IsCard(c, "XQ032")) || hand.Any(c => IsCard(c, "XQ032"))))
                return -68;
            if (IsCard(card, "XQ031") && Professor != null && !_cards.Any(c => ScoringBody(c, "XQ031"))) return -42;
            return 0;
        }
    }
}
