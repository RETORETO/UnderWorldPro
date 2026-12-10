using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Manager;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private ZoneCardRef ShoggothCouncil => _cards.FirstOrDefault(c => c.Zone == CardZone.CouncilZone &&
            c.ZoneOwnerId == _seat && IsCard(c, "MSBQ02"));
        private ZoneCardRef CoreOnField => _cards.FirstOrDefault(c => c.ControllerId == _seat && Character(c) &&
            CoreDeckRule.IsCoreCharacter(Template(c)));
        private int Runaway => ShoggothCouncil?.Counters?.GetValueOrDefault(CouncilMarks.Runaway) ?? 0;
        private bool IsLiveOfficer => _cards.Any(c => IsCard(c, "BH027") && c.ControllerId == _seat && ActiveFieldCard(c) &&
            RemainingDefense(c) > 1);
        private int Renown => ShoggothCouncil?.Counters?.GetValueOrDefault(EffectEngine.RenownMarker) ?? 0;

        internal bool RunawayBlocks(PlayerCardData card) => card != null && Runaway >= 3 &&
            !card.SubCategories.Contains("命令") && !CoreDeckRule.IsCoreCharacter(card);

        internal double CommandPoint(string area, bool tentacle)
        {
            var task = Region(area);
            if (Template(task)?.IsTaskArea != true || tentacle && task.ControllerId != _seat) return 0;
            var (mine, enemy) = ClaimMarks(area);
            bool queued = _stack.Any(e => e.ControllerId == _seat &&
                (e.WonAreaUid == area || e.Targets?.Any(t => t.AreaUid == area) == true &&
                    (e.SourceTemplateUid?.StartsWith("BQ109_", StringComparison.Ordinal) == true ||
                     e.SourceTemplateUid?.StartsWith("BQ049_", StringComparison.Ordinal) == true)));
            if (queued || Claimable(area, mine, enemy)) return 0;
            if (!Claimable(area, mine + 1, enemy)) return task.ControllerId == _seat ? 12 : 1;
            if ((_snapshot.TaskAreaWins?.GetValueOrDefault(_seat) ?? 0) >= 2) return 210;
            double setup = _field[area].Where(c => c.ControllerId == _seat && IsCard(c, "BH029")).Count() * 13;
            return 91 - Math.Min(40, setup);
        }

        internal double CoreMoveValue(string area)
        {
            var core = CoreOnField;
            if (core == null || string.IsNullOrEmpty(area)) return 0;
            string from = core.ZoneDetailId;
            int strength = Stat(core, CombatType.Strength);
            int danger = Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength) -
                (from == area && !core.IsTapped ? 0 : strength);
            int gainedDomains = from == area ? 0 : core.MagicDomains?.Count ?? 0;
            bool protectedThere = core.HasDamageShield || IsSpirit(core) && DomainBalance(area, _seat) + gainedDomains > 0;
            if (Pending(area, CombatType.Strength) && danger >= RemainingDefense(core) &&
                (!protectedThere || EnemyTrauma(area) >= RemainingDefense(core))) return -25;
            if (from != area && Template(Region(from))?.IsTaskArea == true && !core.IsTapped &&
                Template(Region(area))?.IsTaskArea == true && !MoveCoreToTask(core.Uid, area)) return -25;
            if (from != area && Template(Region(from))?.IsTaskArea == true && Template(Region(area))?.IsTaskArea != true &&
                ProjectedClaimant(from) == _seat && !core.IsTapped) return -20;
            return (core.IsTapped ? 24 : 0) + (from == area ? 0 : Landing(area, Template(core))) +
                (Template(Region(area))?.IsTaskArea == true ? 10 : 0) + MovementSpirit(core.Uid, area);
        }

        internal double BasicCommandMode(int index)
        {
            if (index == 0) return _snapshot.AreaCards.Select(c => CoreMoveValue(c.Uid)).DefaultIfEmpty(0).Max();
            if (index == 2) return _snapshot.AreaCards.Select(c => CommandPoint(c.Uid, tentacle: false)).DefaultIfEmpty(0).Max();
            var core = CoreOnField;
            double save = core != null && _stack.Any(e => IsEnemy(e) && AimsAt(e, core.Uid) && e.Impact.HasFlag(StackImpact.Damage)) ? 12 : 0;
            return save + (LibraryBudget() > 0 && !DrawBlocked(_seat) ? 14 : -12);
        }

        internal double CommandSacrifice(ZoneCardRef card)
        {
            if (card == null) return -50;
            if (CoreDeckRule.IsCoreCharacter(Template(card))) return -100;
            if (IsCard(card, "BH029") || IsCard(card, "BH027") && Runaway >= 2) return -30;
            return -TraumaBoardValue(card) + (IsCard(card, "TK010") ? 7 : 0);
        }

        internal double SamplePlay(string uid, int manaAfter, Func<string, int?> price)
        {
            int loss = Runaway;
            int draws = DrawBlocked(_seat) ? 0 : Math.Min(3, loss + 1); // The red spell adds one before resolving.
            if (loss < 2 || draws > LibraryBudget()) return 0;
            int cards = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat);
            bool unlock = _cards.Any(c => c.Uid != uid && (c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat ||
                c.Zone == CardZone.AreaZone && c.ControllerId == _seat && c.IsCovert) && Template(c) is { } template &&
                RunawayBlocks(template) && MeetsLoyalty(template) && (price?.Invoke(c.Uid) ?? template.Cost) is int cost &&
                cost >= 0 && cost <= manaAfter);
            if (loss == 2 && (cards > 2 || IsLiveOfficer || draws == 0)) return 0;
            int overflow = Math.Max(0, cards - 1 + draws - (_player?.HandLimit ?? 7));
            if (IsLiveOfficer && overflow > 0 && !unlock) return 0;
            return (loss == 3 ? 84 : 54) + (unlock ? 50 : 0) - overflow * 12;
        }

        internal double RunawayCommitment(PlayerCardData card, string sourceUid, int manaAfter,
            Func<string, int?> price)
        {
            if (Runaway != 2 || card?.Colors.Contains(CardColor.Red) != true || IsCard(Find(sourceUid), "BQ064")) return 0;
            int blocked = _cards.Count(c => c.Uid != sourceUid && (c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat ||
                c.Zone == CardZone.AreaZone && c.ControllerId == _seat && c.IsCovert) && Template(c) is { } next &&
                !next.SubCategories.Contains("命令") && !CoreDeckRule.IsCoreCharacter(next) && MeetsLoyalty(next));
            if (blocked == 0) return 0;
            bool cure = LibraryBudget() >= 3 && _cards.Any(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat &&
                c.Uid != sourceUid && IsCard(c, "BQ064") && Template(c) is { } sample && MeetsLoyalty(sample) &&
                (price?.Invoke(c.Uid) ?? sample.Cost) <= manaAfter);
            return cure ? 4 : Math.Min(46, 12 + blocked * 8) - (IsLiveOfficer ? 8 : 0);
        }

        internal double CommandDiscount(int available, Func<string, int?> quote)
        {
            if (Renown < 1 || _stack.Length != 0 || _snapshot.PublicHistory?.Any(e => e?.Seat == _seat &&
                e.Turn == _snapshot.TurnCount && e.PublicEffectId == "MSBQ02_4_NextCommandDiscount") == true) return 0;
            return _cards.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat &&
                Template(c) is { } card && card.SubCategories.Contains("命令") && MeetsLoyalty(card) &&
                (quote?.Invoke(c.Uid) ?? card.Cost) == available + 1).Select(c =>
                    IsCard(c, "BQ064") && Runaway >= 2 ? 66 :
                    IsCard(c, "BQ109") && BasicCommandMode(2) > 50 ? 72 :
                    IsCard(c, "BQ049") && ShoggothCommandMode(2) > 60 ? 72 : 0)
                .DefaultIfEmpty(0).Max();
        }

        internal double CoreLockTarget(string uid)
        {
            var card = Find(uid);
            if (card == null || card.ControllerId != 3 - _seat || card.HasGuard ||
                card.Counters?.GetValueOrDefault(GameMarkers.Lock) > 0) return -25;
            return TraumaBoardValue(card) + (card.IsCovert ? 12 : 0) +
                (_cards.Any(c => IsCard(c, "TK010") && c.ControllerId == _seat && !c.IsTapped && Character(c)) ? 7 : 0);
        }
    }
}
