using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal const string ManagerMana = "WM011_2_TapForTemporaryMana";
        private ZoneCardRef RivalCouncil => _cards.FirstOrDefault(c => !c.IsHidden &&
            c.ZoneOwnerId == 3 - _seat && c.Zone == CardZone.CouncilZone);
        private bool OpeningBladeRisk => _snapshot.FirstPlayerId == _seat &&
            RivalCouncil is { TemplateUid: not null } council &&
            CardTemplateLookup.ResolveByUid(council.TemplateUid) is CouncilCardData data &&
            data.Colors.Any(color => color is CardColor.Red or CardColor.Black or CardColor.Blue);

        internal string[] ResourceMulligan(IReadOnlyList<ZoneCardRef> hand)
        {
            var kept = new HashSet<string>();
            bool Has(string code) => hand.Any(c => IsCard(c, code));
            void Keep(string code)
            {
                var card = hand.FirstOrDefault(c => IsCard(c, code));
                if (card != null) kept.Add(card.Uid);
            }
            Keep("WM019");
            Keep("BH007");
            bool accelerate = !OpeningBladeRisk && Has("WM011") && Has("WM015");
            if (accelerate || !OpeningBladeRisk && !Has("BH007")) Keep("WM011");
            if (accelerate || !Has("BH007") || !Has("WM019")) Keep("WM015");
            if (Has("BH007") && !Has("WM019")) Keep("BH009");
            if (!accelerate && !Has("BH007")) Keep("JC014");
            string answer = IsCard(RivalCouncil, "MSJC004") ? "JZ054" :
                IsCard(RivalCouncil, "MSLC04") ? "JZ055" : null;
            if (answer != null) Keep(answer);
            // Retain separate payment cards. A rider cannot establish its own second green.
            void Assets(CardColor color, int count)
            {
                foreach (var c in hand.Where(c => !kept.Contains(c.Uid) && Template(c) is { } t &&
                    t.Colors.Contains(color) && !t.HasUnconditionalInherentKeyword("非资产"))
                    .OrderBy(c => IsCard(c, "BH012") || IsCard(c, "WM011") ? 0 : 1).Take(count))
                    kept.Add(c.Uid);
            }
            Assets(CardColor.Green, Has("WM019") || Has("JC014") || Has("WM015") ? 2 : 1);
            if (answer != null && Has(answer) && kept.Count < hand.Count - 1) Assets(CardColor.Black, 1);
            return hand.Where(c => !kept.Contains(c.Uid)).Select(c => c.Uid).ToArray();
        }

        // Count the opening hand before reserving this turn's asset and the manager itself.
        internal bool SaveManager(int handCount) => _snapshot.TurnCount > 1 &&
            handCount - (_player.EstablishAssetCount > 0 ? 1 : 0) <= 3;

        internal int ManagerCovert(string area, int left, Func<string, int?> cost)
        {
            if (!Pending(area, CombatType.Power) || LibraryBudget() <= 1 ||
                Total(area, _seat, CombatType.Power) < Total(area, 3 - _seat, CombatType.Power)) return 0;
            return _cards.Any(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && !c.IsHidden &&
                IsCard(c, "BH012") && MeetsLoyalty(Template(c)) && (cost?.Invoke(c.Uid) ?? 1) <= left &&
                _snapshot.View.PlayTargets.Any(p => p.SourceUid == c.Uid && !p.NormalPlayBlocked)) ? 36 : 0;
        }

        internal int ResourcePlacement(ZoneCardRef card, string area, IReadOnlyList<ZoneCardRef> hand)
        {
            int turn = _snapshot.TurnCount;
            if (IsCard(card, "WM011"))
            {
                if (SaveManager(hand.Count) || turn == 1 && OpeningBladeRisk) return -500;
                if (area == null || Total(area, 3 - _seat, CombatType.Strength) >
                    Total(area, _seat, CombatType.Strength)) return -500;
                return turn > 1 ? -42 : hand.Any(c => IsCard(c, "WM015")) ? 142 : 74;
            }
            if (IsCard(card, "WM019") && !_cards.Any(c => c.ControllerId == _seat &&
                c.Zone == CardZone.AttachedZone && IsCard(c, "WM019")))
                return _cards.Any(c => c.ControllerId == _seat && Character(c) && c.CurrentStrength > 0) ? 96 : 14;
            if (area == null || turn > 3) return 0;
            bool guard = _field[area].Any(c => c.ControllerId == _seat && Character(c) && IsCard(c, "WM011"));
            int value = IsCard(card, "WM015") ? 98 : IsCard(card, "JC016") ? 40 : 0;
            if (guard && Template(card)?.Strength > 0)
                value += Total(area, 3 - _seat, CombatType.Strength) > 0 ? 88 : 34;
            if (IsCard(card, "BH009") && _field[area].Any(c => c.ControllerId == _seat &&
                Character(c) && Template(c)?.HasUnconditionalInherentKeyword("威名") == true)) value += 60;
            return value;
        }

        internal int ResourceAsset(ZoneCardRef asset, IReadOnlyList<ZoneCardRef> hand)
        {
            var added = Template(asset);
            if (added == null) return 0;
            bool Other(string code) => hand.Any(c => c.Uid != asset.Uid && IsCard(c, code));
            bool Single(string code) => IsCard(asset, code) && !Other(code);
            bool angel = _cards.Any(c => c.ControllerId == 3 - _seat && Character(c) && IsCard(c, "JC081"));
            bool white = IsCard(RivalCouncil, "MSLC04");
            bool bell = IsCard(RivalCouncil, "MSJC004");
            int value = 0;
            if (IsCard(asset, "WM011"))
            {
                if (SaveManager(hand.Count)) value += 88;
                else if (_snapshot.TurnCount == 1 && !OpeningBladeRisk && Single("WM011")) value -= 115;
            }
            if (Single("WM019") || Single("WM015")) value -= 84;
            if (Single("BH009") && Other("BH007")) value -= 56;
            if (Single("JZ055") && (angel || white)) value -= angel ? 185 : 85;
            if (Single("JZ054") && bell) value -= 100;
            if (Single("JC091") && white) value -= 42;
            int budget = _player.AvailableMana + 1;
            bool manager = _cards.Any(c => c.ControllerId == _seat && Character(c) &&
                IsCard(c, "WM011") && !c.IsTapped);
            int route = 0;
            foreach (var c in hand)
            {
                if (c.Uid == asset.Uid || Template(c) is not { } play ||
                    play.Cost > budget + (manager ? 1 : 0) || !MeetsLoyalty(play, newAsset: added)) continue;
                int score = IsCard(c, "JZ055") && angel ? 210 :
                    IsCard(c, "JZ054") && bell && RitualTargets().Length == 1 ? 172 :
                    IsCard(c, "WM015") && manager ? 125 :
                    IsCard(c, "JC014") || IsCard(c, "WM019") || IsCard(c, "WM015") ? 52 : 0;
                route = Math.Max(route, score);
            }
            return value + route;
        }

        internal int ResourceRitual(int value, IReadOnlyList<ZoneCardRef> hand)
        {
            var targets = RitualTargets();
            if (targets.Length != 1) return value;
            var only = targets[0];
            if (IsCard(only, "JC081") && hand.Any(c => IsCard(c, "JZ055") &&
                _snapshot.View.PlayTargets.Any(p => p.SourceUid == c.Uid && !p.NormalPlayBlocked &&
                    p.TargetUids.Contains(only.Uid)))) return 0;
            if (IsCard(RivalCouncil, "MSJC004") && only.CurrentInvestigation > 0 &&
                Pending(only.ZoneDetailId, CombatType.Investigation)) return Math.Max(110, value);
            return value;
        }

        internal int TimedRemoval(ZoneCardRef enemy, bool unique)
        {
            if (enemy == null || enemy.ControllerId != 3 - _seat || !Character(enemy)) return 0;
            if (unique && IsCard(enemy, "JC081")) return 175;
            if (IsCard(enemy, "LC011")) return 135;
            int value = RenownAnswer(enemy, false);
            if (value == 0 && !FightCanRemove(enemy) && enemy.CurrentInvestigation > 0) value = 24;
            return value;
        }

        // Only public covert presence matters. Do not infer the identity or printed stats of a hidden card.
        internal bool StreetOpening(string area)
        {
            if (area == null || _snapshot.TurnCount != 1 || _phase != ActionSecond || NextFirstSeat != _seat ||
                _stack.Length != 0 || !Pending(area, CombatType.Power) || DrawBlocked(_seat) ||
                !_field[area].Any(c => c.ControllerId == 3 - _seat && c.IsCovert && !c.IsTapped &&
                    !c.CovertPowerSuppressed)) return false;
            int advance = Total(area, 3 - _seat, CombatType.Power) - Total(area, _seat, CombatType.Power);
            var (mine, enemy) = Marks(area);
            int next = enemy + advance - mine;
            if (advance <= 0 || next <= 0 || Claimable(area, next, 0)) return false;
            // Opponent goes first this turn, so a positive tied battle may be broken.
            int blades = Total(area, 3 - _seat, CombatType.Strength);
            return blades < Total(area, _seat, CombatType.Strength) + 1;
        }

        internal double StreetAsset(ZoneCardRef asset, Func<string, bool> canEstablish)
        {
            if (_snapshot.TurnCount != 1 || _phase != ActionSecond || NextFirstSeat != _seat ||
                Template(asset)?.Colors.Contains(CardColor.Black) != true) return 0;
            bool Held(ZoneCardRef c) => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && !c.IsHidden;
            if (!_cards.Any(c => Held(c) && c.Uid != asset.Uid && IsCard(c, "JC084")) ||
                !_snapshot.AreaCards.Any(a => StreetOpening(a.Uid))) return 0;
            // Opening black precludes a turn-two double green. The rider cannot also pay its own loyalty.
            bool GreenAsset(ZoneCardRef c) => Held(c) && Template(c)?.Colors.Contains(CardColor.Green) == true &&
                canEstablish?.Invoke(c.Uid) == true;
            if (_cards.Any(c => Held(c) && IsCard(c, "JC014") &&
                _cards.Count(other => other.Uid != c.Uid && GreenAsset(other)) >= 2)) return 0;
            if (_cards.Any(c => Held(c) && IsCard(c, "BH007") &&
                _cards.Any(other => other.Uid != c.Uid && GreenAsset(other)))) return 0;
            return 146;
        }

        private bool FightCanRemove(ZoneCardRef enemy)
        {
            string area = enemy.ZoneDetailId;
            if (!Pending(area, CombatType.Strength) || PreventsDamage(enemy) || HasBattleImmunity(enemy)) return false;
            int gap = Total(area, _seat, CombatType.Strength) - Total(area, 3 - _seat, CombatType.Strength);
            return gap >= RemainingDefense(enemy);
        }

        // Compare the draw before and after removal. Killing an investigator in battle cannot undo its draw.
        internal int RenownAnswer(ZoneCardRef enemy, bool sacrifice)
        {
            if (enemy == null || enemy.ControllerId != 3 - _seat || !Character(enemy) ||
                !sacrifice && HasBattleImmunity(enemy) || string.IsNullOrEmpty(enemy.ZoneDetailId)) return 0;
            string area = enemy.ZoneDetailId;
            if (_stack.Any(e => e.WonAreaUid == area || AimsAt(e, enemy.Uid) &&
                e.Impact.HasFlag(StackImpact.Removal))) return 0;
            int eyes = enemy.IsTapped ? 0 : Stat(enemy, CombatType.Investigation);
            int gain = 0;
            if (eyes > 0 && Pending(area, CombatType.Investigation))
            {
                int before = Total(area, _seat, CombatType.Investigation) - Total(area, 3 - _seat, CombatType.Investigation);
                if (before < 0 && before + eyes >= 0 && !DrawBlocked(3 - _seat)) gain += 33;
                if (before <= 0 && before + eyes > 0 && !DrawBlocked(_seat)) gain += 30;
            }
            if (FightCanRemove(enemy)) return gain;
            int power = enemy.IsTapped ? 0 : Stat(enemy, CombatType.Power);
            int blades = enemy.IsTapped ? 0 : Stat(enemy, CombatType.Strength);
            int value = Math.Min(8, Math.Max(0, Template(enemy)?.Cost ?? 0)) +
                2 * power + 2 * eyes + blades;
            if (PreventsDamage(enemy)) value += 4;
            if (Pending(area, CombatType.Power) && LostClaim(enemy) > 0) gain += 48;
            if (Pending(area, CombatType.Strength) && blades > 0)
            {
                int margin = Total(area, _seat, CombatType.Strength) - Total(area, 3 - _seat, CombatType.Strength);
                if (margin <= 0 && margin + blades > 0) gain += 18;
            }
            return gain + (value >= 7 ? Math.Min(40, value * 2) : 0);
        }

        // The opponent chooses from all their characters, including those in other districts.
        private ZoneCardRef[] RitualTargets() => _cards.Where(c => c.ControllerId == 3 - _seat && !c.IsCovert && !c.IsHidden &&
                (Character(c) || c.Zone == CardZone.AttachedZone &&
                 ((c.CategoryFlagOverride != 0 ? (CardCategory)c.CategoryFlagOverride :
                    Template(c)?.CategoryFlag ?? 0) & CardCategory.Character) != 0)).ToArray();

        internal int RitualValue() => RitualTargets().Select(c => RenownAnswer(c, sacrifice: true)).DefaultIfEmpty(0).Min();

        // Forecast for budgeting only. Never spend a ritual against the forecasted set of survivors.
        internal int RitualReserve(Func<string, int?> costOf)
        {
            if (_phase is < ActionFirst or > CombatInvestigation || _stack.Length != 0 || SorceryLocked) return 0;
            var spell = _cards.FirstOrDefault(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat &&
                !c.IsHidden && IsCard(c, "JZ054") && MeetsLoyalty(Template(c)));
            if (spell == null || _snapshot.View?.PlayTargets?.Any(p => p.SourceUid == spell.Uid && p.NormalPlayBlocked) == true)
                return 0;
            int cost = costOf?.Invoke(spell.Uid) ?? Template(spell).Cost;
            if (cost <= 0 || cost > _player.AvailableMana - _player.TemporaryMana) return 0;
            var targets = RitualTargets();
            var survivors = targets.Where(c => !FightCanRemove(c)).ToArray();
            if (survivors.Length == 0 || survivors.Length == targets.Length ||
                survivors.Any(c => RenownAnswer(c, true) < 18)) return 0;
            foreach (var group in targets.Except(survivors).GroupBy(c => c.ZoneDetailId))
                if (group.Sum(RemainingDefense) > Total(group.Key, _seat, CombatType.Strength) -
                    Total(group.Key, 3 - _seat, CombatType.Strength)) return 0;
            return cost;
        }

        // Wait for the last normal priority window before this battle. Re-evaluate after each point.
        internal bool BoxerPayment(string uid)
        {
            if (_phase != CombatInvestigation || _stack.Length != 0 || _snapshot.CombatAreaNo <= 0 ||
                Find(uid) is not { IsTapped: false, IsCovert: false, IsHidden: false } boxer ||
                boxer.ControllerId != _seat || _player.AvailableMana < 1) return false;
            string area = boxer.ZoneDetailId;
            if (AreaSlot(area) != _snapshot.CombatAreaNo || !Pending(area, CombatType.Strength)) return false;
            int margin = Total(area, _seat, CombatType.Strength) - Total(area, 3 - _seat, CombatType.Strength);
            if (margin <= 0)
                return margin + _player.AvailableMana > 0 ||
                    margin + _player.AvailableMana == 0 && _snapshot.FirstPlayerId == _seat;
            // Already winning: only spend more if the additional damage can actually kill a body.
            int left = margin;
            foreach (int hp in _field[area].Where(c => c.ControllerId == 3 - _seat && Character(c) &&
                         !PreventsDamage(c) && !HasBattleImmunity(c)).Select(RemainingDefense).OrderBy(n => n))
            {
                if (hp > left) return hp - left <= _player.AvailableMana;
                left -= hp;
            }
            return false;
        }
    }
}
