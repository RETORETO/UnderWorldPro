using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private bool WheelAlreadyTargeted(int player) => WheelAlreadyTargeted(_snapshot?.PublicHistory,
            _snapshot?.TurnCount ?? 0, _snapshot?.CurrentPhase ?? 0, _seat, player);

        internal static bool WheelAlreadyTargeted(IEnumerable<PublicHistoryEvent> history, int turn, int phase,
            int seat, int player) => history?.Any(e => e?.Kind == PublicHistoryKind.Play && e.Seat == seat && e.Turn == turn &&
                e.Phase == phase && e.PublicTemplateUid?.StartsWith("XQ002_", StringComparison.Ordinal) == true &&
                e.TargetPlayerId == player) == true;

        private int DeckSize(int seat) => _cards.Count(c => c.Zone == CardZone.Deck && c.ZoneOwnerId == seat);

        private ZoneCardRef[] Grave(int seat) => _cards.Where(c => c.Zone == CardZone.Graveyard && c.ZoneOwnerId == seat).ToArray();

        private static bool RecoversGraveyard(PlayerCardData card) => card?.EffectDataList?.Any(effect =>
            effect?.Actions?.Any(a => a?.Verb is ActionVerb.UnsealToArea or ActionVerb.Search or ActionVerb.PutToArea &&
                a.Args?.Any(arg => arg.Contains("墓地", StringComparison.Ordinal)) == true) == true) == true;

        private int GraveyardThreat(int seat)
        {
            var grave = Grave(seat);
            if (_snapshot?.GraveyardLocked == true || grave.Length == 0 || DeckSize(seat) <= 4) return 0;
            int inGrave = grave.Select(Template).Where(c => c != null).Sum(c =>
                (c.PlayFromGraveyardOnly || c.PlayableFromGraveyard ? 12 : 0)
                + (c.EffectDataList?.Count(e => e?.Scope == ZoneScope.Graveyard) ?? 0) * 6);
            bool canRecover = _cards.Any(c => c.ControllerId == seat && ActiveFieldCard(c) &&
                RecoversGraveyard(Template(c))) || seat != _seat && _opponent?.Hand.Any(c => RecoversGraveyard(c.Card)) == true;
            if (!canRecover) return inGrave;
            int bodies = grave.Select(Template).Where(c => c?.CategoryFlag.HasFlag(CardCategory.Character) == true)
                .Sum(c => Math.Clamp(c.Cost, 1, 6));
            return inGrave + Math.Min(30, bodies * 3);
        }

        private int MindRelics => _cards.Count(c => c.ControllerId == _seat && !c.IsTapped &&
            ActiveFieldCard(c) && IsCard(c, "XG006") && c.RememberedMagicDomain == MagicDomain.Mind);

        private int StarRelics => _cards.Count(c => c.ControllerId == _seat && !c.IsTapped &&
            ActiveFieldCard(c) && IsCard(c, "XG006") && c.RememberedMagicDomain == MagicDomain.Star);

        private bool Silver => _cards.Any(c => c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, "XG001"));

        internal int WheelRecoveryAllowance(int spendable)
        {
            if (_archetype != "yellow-white-spells" || _snapshot == null || _phase != (_snapshot.FirstPlayerId == _seat
                    ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond) ||
                !WheelAlreadyTargeted(3 - _seat) || WheelAlreadyTargeted(_seat) || DrawBlocked(_seat) ||
                spendable < Math.Max(0, 3 - StarRelics) || Grave(_seat).Length == 0 ||
                _cards.Any(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && IsCard(c, "XQ002")) ||
                OwnLibraryCount("XQ002") is not > 0) return 0;
            int deck = DeckSize(_seat);
            return Math.Max(0, Math.Min(deck, MandatoryLibraryMargin(deck)));
        }

        internal (int Seat, double Score) WheelDecision(int cost)
        {
            int enemy = 3 - _seat;
            if (WheelAlreadyTargeted(_seat)) return (0, 0);
            int deck = DeckSize(_seat);
            int grave = Grave(_seat).Length;
            if (_archetype == "yellow-white-spells")
            {
                // Silver triggers resolve before the wheel, even when targeting ourselves.
                if (deck < SilverDraws) return (0, 0);
                if (deck <= SilverDraws + 2 || SilverDraws > 0 && grave > 0 && LibraryBudget() <= SilverDraws * 2 + 1)
                    return (_seat, 310);
            }
            bool afterDisruption = WheelAlreadyTargeted(enemy);
            bool needsRefill = grave >= (afterDisruption || deck <= 2 ? 1 : 3) && (afterDisruption || deck <= 10);
            if (_archetype == "yellow-white-spells" && !afterDisruption && Silver && MindRelics >= 2 &&
                GraveyardThreat(enemy) is int threat && threat >= 16 &&
                (_player?.AvailableMana ?? 0) >= cost + Math.Max(0, 3 - StarRelics))
            {
                int copies = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && IsCard(c, "XQ002"));
                int fuel = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat &&
                    Template(c) is { } card && (card.CategoryFlag.HasFlag(CardCategory.Sorcery) && !SorceryLocked ||
                        card.CategoryFlag.HasFlag(CardCategory.Attachment) && HasSpellAttachmentTarget(c.Uid) && MeetsLoyalty(card)) &&
                    card.SubCategories.Contains("法术") && card.Cost <= (card.MagicDomains.Contains(MagicDomain.Mind) ? MindRelics : 0));
                bool refillAfterDisruption = grave > 0 && (copies >= 2 ||
                    !DrawBlocked(_seat) && deck > 2 && deck <= 8 && LibraryBudget() > 0 &&
                    fuel >= 2 && OwnLibraryCount("XQ002") is > 0);
                if (refillAfterDisruption)
                    return (enemy, 142 + Math.Min(28, threat * 0.5) - cost * 2);
            }
            if (needsRefill) return (_seat, afterDisruption ? 145 : deck <= 3 ? 130 : 82);
            return (0, 0);
        }

        internal string RelicDomain() => _archetype == "yellow-white-spells" && Silver &&
            MindRelics >= 2 && StarRelics == 0 && GraveyardThreat(3 - _seat) >= 16
                ? nameof(MagicDomain.Star) : nameof(MagicDomain.Mind);

        internal double StorageRecovery(string source, bool ownWindow)
        {
            if (!ownWindow || _archetype != "yellow-white-spells") return 0;
            var cards = _cards.Where(c => c.Zone == CardZone.SealedZone && c.OwnerId == _seat && c.SealedByUid == source).ToArray();
            if (cards.Length == 0) return 0;
            int hand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat);
            bool hasWheel = _cards.Any(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && IsCard(c, "XQ002"));
            if (!hasWheel && cards.Any(c => IsCard(c, "XQ002")) && DeckSize(_seat) <= 10) return 85;
            int playable = cards.Where(c => Template(c) is { } template && template.Cost >= 0 &&
                template.Cost <= (_player?.AvailableMana ?? 0) && MeetsLoyalty(template)).Count();
            return hand <= (_player?.HandLimit ?? 7) - 2 && cards.Length >= 2 && playable > 0
                ? 35 + Math.Min(22, playable * 5) : 0;
        }

        internal double Funeral(string uid, int cost, bool ownWindow)
        {
            var target = Find(uid);
            if (target?.Zone != CardZone.Graveyard || target.OwnerId <= 0 || _snapshot?.GraveyardLocked == true) return 0;
            bool own = target.OwnerId == _seat;
            bool incoming = !own && _stack.Any(entry => IsEnemy(entry) && AimsAt(entry, uid));
            if (!ownWindow && !incoming) return 0;
            int deck = DeckSize(_seat);
            if (!own && !DrawBlocked(_seat) && deck <= 2) return 0;
            if (incoming) return 76 - cost * 2;
            if (!own && DeckSize(3 - _seat) <= 4) return 0;
            if (DrawBlocked(_seat)) return 0;
            if (own && (_stack.Any(entry => !IsEnemy(entry) && AimsAt(entry, uid)) || target.ZoneOwnerId != _seat)) return 0;
            if (own && IsCard(target, "XQ002") && deck <= 8 && !_cards.Any(c =>
                c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && IsCard(c, "XQ002"))) return 82 - cost * 2;
            var card = Template(target);
            bool recoverable = card?.PlayableFromGraveyard == true ||
                card?.EffectDataList?.Any(e => e?.Scope == ZoneScope.Graveyard && e.Timing != EffectTiming.OnSecretDuelWon) == true;
            if (own && recoverable) return 0;
            if (own && _archetype == "yellow-white-spells")
            {
                var ready = _cards.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat ||
                    c.ControllerId == _seat && ActiveFieldCard(c)).ToArray();
                int Copies(string code) => ready.Count(c => IsCard(c, code));
                bool near = deck <= Math.Max(8, Copies("XG001") * 3);
                double value = IsCard(target, "XG001") && Copies("XG001") == 0 ? near ? 62 : 25
                    : IsCard(target, "XG006") && Copies("XG006") < 2 ? (near ? 48 : 20) - Copies("XG006") * 5
                    : Silver && IsCard(target, "WM055") && Copies("WM055") == 0 ? near ? 42 : 18
                    : Silver && IsCard(target, "BH003") && Copies("BH003") == 0 ? near ? 34 : 12
                    : Silver && IsCard(target, "BH036") && Copies("BH036") == 0 ? near ? 36 : 12
                    : Silver && near && card?.SubCategories.Contains("法术") == true &&
                        ready.Count(c => c.Zone == CardZone.Hand && Template(c)?.SubCategories.Contains("法术") == true) < 2 ? 22 : 0;
                if (value > 0 && (deck > 0 || value >= 30)) return 35 + value - cost * 2;
            }
            if (!own && EnemyGraveRecovery(target) is { Confidence: >= 0.3 } recovery)
                return 38 + Math.Min(25, recovery.Confidence * (10 + Math.Max(0, recovery.Card.Cost) * 3)) - cost * 3;
            return !own && recoverable ? 48 - cost * 3 : own && deck <= 5 ? 30 - cost * 3 : 0;
        }

        internal double RotateRelic(string targetUid, int cost, int spendable, Func<string, int?> playCost = null)
        {
            if (_archetype != "yellow-white-spells" || RelicDomain() != nameof(MagicDomain.Star) ||
                MindRelics < 3 || WheelAlreadyTargeted(_seat) || DeckSize(_seat) > 10 || Grave(_seat).Length < 2 ||
                Find(targetUid) is not { IsTapped: false, RememberedMagicDomain: MagicDomain.Mind } target ||
                target.ControllerId != _seat || !IsCard(target, "XG006")) return 0;
            var hand = _cards.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat).ToArray();
            int replacement = hand.Where(c => IsCard(c, "XG006") && Template(c) is { Cost: >= 0 } card && MeetsLoyalty(card))
                .Select(c => Math.Max(0, playCost?.Invoke(c.Uid) ?? Template(c).Cost)).DefaultIfEmpty(int.MaxValue).Min();
            if (replacement == int.MaxValue || !hand.Any(c => IsCard(c, "XQ002") && MeetsLoyalty(Template(c)))) return 0;
            int wheelAfterRotation = Math.Max(0, 3 - (StarRelics + 1));
            return spendable - cost >= replacement + wheelAfterRotation ? 116 : 0;
        }

        internal double GateMode(int mode, IReadOnlyCollection<int> priorModes = null, IReadOnlyCollection<string> priorTargets = null)
        {
            int mill = (priorModes?.Count(index => index == 0) ?? 0) * 6;
            int draw = priorModes?.Count(index => index == 3) ?? 0;
            int deck = DeckSize(_seat);
            int available = Math.Max(0, LibraryBudget() - mill - draw);
            return mode switch
            {
                0 => deck - mill - draw <= 0 ? -20 : available >= 6 && !_snapshot.GraveyardLocked &&
                    _cards.Any(card => card.ControllerId == _seat && ActiveFieldCard(card) && IsCard(card, "BQ082")) ? 16 : -20,
                1 => _snapshot.GraveyardLocked || _snapshot.AreaCards.Count == 0 ? -100 : Grave(_seat)
                    .Where(card => priorTargets?.Contains(card.Uid) != true && Template(card) is { Cost: <= 2 } template &&
                        template.CategoryFlag.HasFlag(CardCategory.Character))
                    .Select(card => GateTarget(1, card.Uid, priorTargets)).DefaultIfEmpty(-100).Max(),
                2 => _cards.Where(card => card.ControllerId == 3 - _seat && Character(card))
                    .Select(card => GateTarget(2, card.Uid, priorTargets)).DefaultIfEmpty(-100).Max(),
                3 => DrawBlocked(_seat) ? 0 : available >= 1 ? 12 : deck - mill - draw >= 1 ? -6 : -1000,
                _ => 0,
            };
        }

        internal double GateTarget(int mode, string uid, IReadOnlyCollection<string> priorTargets)
        {
            var card = Find(uid);
            if (mode == 1)
            {
                if (Region(uid) != null)
                    return Grave(_seat).Where(c => priorTargets?.Contains(c.Uid) != true && Template(c) is { Cost: <= 2 } template &&
                            template.CategoryFlag.HasFlag(CardCategory.Character))
                        .Select(c => Landing(uid, Template(c))).DefaultIfEmpty(0).Max();
                if (priorTargets?.Contains(uid) == true) return -200;
                return card?.Zone == CardZone.Graveyard ? 12 + CriminalRevival(uid) : 0;
            }
            if (card?.Zone != CardZone.AreaZone || !Character(card) || card.ControllerId == _seat) return -100;
            int prior = priorTargets?.Count(target => target == uid) ?? 0;
            int remaining = RemainingDefense(card) - prior;
            if (remaining <= 0) return -20;
            if (remaining == 1) return 10 + TraumaBoardValue(card);
            return remaining == 2 ? 6 : 2;
        }

        internal double AcquisitionPenalty(ZoneCardRef candidate, PlayerCardData template,
            IEnumerable<ZoneCardRef> selected = null)
        {
            if (candidate == null || template == null || candidate.ZoneOwnerId > 0 && candidate.ZoneOwnerId != _seat) return 0;
            bool Same(ZoneCardRef card) => card.Uid != candidate.Uid && card.TemplateUid == template.UID;
            var hand = _cards.Where(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == _seat).ToArray();
            int held = hand.Count(Same) + (selected?.Count(Same) ?? 0);
            int price = Math.Max(0, template.Cost);
            if (IsCard(candidate, "XQ002")) price = Math.Max(0, price - StarRelics);
            if (IsCard(candidate, "JZ042")) price = DoomAffordablePrice(price);
            bool permanent = (template.CategoryFlag & (CardCategory.Character | CardCategory.Attachment)) != 0;
            var council = _cards.FirstOrDefault(card => card.Zone == CardZone.CouncilZone && card.ZoneOwnerId == _seat);
            int free = IsCard(council, "MSWM04") && council.UsedAbilityIds?.Contains("MSWM04_4_FreePlayOrUncover") != true &&
                (council.Counters?.GetValueOrDefault("复苏标志") ?? 0) >= price ? 1 : 0;
            bool actionAhead = _phase <= (_snapshot.FirstPlayerId == _seat
                ? TurnManager.TurnPhase.ActionFirst : TurnManager.TurnPhase.ActionSecond);
            int extra = actionAhead && _player?.EstablishAssetCount > 0 && hand.Any(card => card.Uid != candidate.Uid &&
                card.GrantedKeywords?.Contains("非资产") != true && Template(card)?.HasUnconditionalInherentKeyword("非资产") != true) ? 1 : 0;
            int budget = (_player?.AvailableMana ?? 0) + extra;
            if (!actionAhead) budget = Math.Max(budget, _cards.Count(card => card.Zone == CardZone.AssetZone && card.ZoneOwnerId == _seat) + 1);
            int congestion = Math.Max(0, Math.Max(0, held + 1 - free) * price - budget);
            double penalty = held * (permanent ? 3 : price == 0 ? 0.25 : 1);
            if (held > 0) penalty += Math.Min(16, congestion * (permanent ? 1.5 : 0.5));
            if (permanent && !string.IsNullOrEmpty(template.UniqueField))
            {
                penalty += held * 4;
                if (_cards.Any(card => card.ControllerId == _seat && ActiveFieldCard(card) &&
                    Template(card)?.UniqueField == template.UniqueField))
                    penalty += template.EffectDataList.Any(e => e?.Timing is EffectTiming.EnterTrigger or EffectTiming.UncoverTrigger) ? 4 : 8;
            }
            return penalty;
        }

        internal double GraveStudy(string uid, string area, int spendable, Func<string, int?> quote)
        {
            if (_archetype is not ("black-purple-criminals" or "green-black-renown") || area == null || LibraryBudget() <= 0)
                return 0;
            bool Affordable(ZoneCardRef card) => Template(card) is { } data && MeetsLoyalty(data) &&
                (quote?.Invoke(card.Uid) ?? data.Cost) <= spendable;
            var hand = _cards.Where(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == _seat).ToArray();
            var cleaner = hand.FirstOrDefault(card => IsCard(card, "XQ036") && Affordable(card));
            int firstCost = cleaner == null ? 0 : quote?.Invoke(cleaner.Uid) ?? Template(cleaner).Cost;
            bool poet = hand.Any(card => IsCard(card, "BH009") && Affordable(card) &&
                firstCost + (quote?.Invoke(card.Uid) ?? Template(card).Cost) <= spendable);
            int pending = _stack.Where(entry => !IsEnemy(entry)).Sum(entry => entry.EffectId switch
            {
                "XQ036_1_MillFourEachOnEnter" => 4,
                "BH009_2_EnterSearchTop4RestToGrave" => 2,
                "BQ091_1_PrepStepMill1" => 1,
                _ => 0,
            });
            int grave = Grave(_seat).Length + Math.Min(LibraryBudget(), Math.Max(pending, (cleaner == null ? 0 : 4) + (poet ? 2 : 0)));
            int copies = _cards.Count(card => card.Uid != uid && card.ControllerId == _seat && ActiveFieldCard(card) && IsCard(card, "BQ091"));
            if (copies >= 2) return -20;
            if (grave < 7) return _snapshot.TurnCount <= 3 && grave >= 4 ? 20 : 0;
            int ours = Total(area, _seat, CombatType.Investigation);
            int theirs = Total(area, 3 - _seat, CombatType.Investigation);
            double next = Pending(area, CombatType.Investigation) && ours <= theirs && ours + 1 >= theirs ? 28 : 10;
            return next + (grave == Grave(_seat).Length ? 22 : 8);
        }
    }
}
