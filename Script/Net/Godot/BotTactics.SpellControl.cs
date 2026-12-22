using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.IO;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    // A full inspection is a point-in-time observation, not permanent visibility.
    internal sealed class BotHandInspection
    {
        private HashSet<string> _codes;
        private HashSet<string> _recent;

        // Positive evidence only. Never infer current absence, identity of a hidden
        // card or a legal target from an old inspection.
        internal IReadOnlySet<string> Recent(GameSnapshot view, int seat)
        {
            if (_recent == null) return null;
            if (seat != _seat || view?.View?.ViewerPlayerId != seat || view.PublicHistoryMatchId != _match ||
                view.TurnCount < _turn || view.TurnCount > _turn + 2 ||
                view.PublicHistory?.FirstOrDefault()?.Seq > _seq + 1)
                return _recent = null;
            foreach (var e in view.PublicHistory ?? new())
                if (e.Seq > _seq && e.Seat == 3 - seat &&
                    e.Kind is PublicHistoryKind.Play or PublicHistoryKind.EstablishAsset or PublicHistoryKind.RevealCovert &&
                    !string.IsNullOrEmpty(e.PublicTemplateUid))
                    _recent.Remove(e.PublicTemplateUid.Split('_')[0]);
            return _recent.Count > 0 ? new HashSet<string>(_recent) : null;
        }
        private string _match;
        private int _turn, _count, _shuffle, _seat;
        private long _seq;

        internal void Observe(GameSnapshot view, int seat, ChoiceRequest request)
        {
            if (view?.View?.ViewerPlayerId != seat || request?.PlayerId != seat ||
                request.RequestKind != ChoiceRequest.Kind.InspectCards || request.OptionCardRefs is not { Count: > 0 } cards ||
                cards.Any(c => c == null || c.IsHidden || c.Zone != CardZone.Hand || c.ZoneOwnerId != 3 - seat ||
                    string.IsNullOrEmpty(c.TemplateUid)) || cards.Count != view.Zones.Count(c =>
                    c.ZoneOwnerId == 3 - seat && c.Zone == CardZone.Hand)) return;
            _codes = cards.Select(c => c.TemplateUid.Split('_')[0]).ToHashSet(StringComparer.Ordinal);
            _recent = _codes.Where(c => c is "JC080" or "XQ031" or "JC052" or "JC094").ToHashSet();
            _match = view.PublicHistoryMatchId;
            _seat = seat;
            _turn = view.TurnCount;
            _count = cards.Count;
            _shuffle = view.DeckShuffleSeq;
            _seq = view.PublicHistory?.LastOrDefault()?.Seq ?? 0;
        }

        internal IReadOnlySet<string> Current(GameSnapshot view, int seat)
        {
            if (_codes == null) return null;
            if (seat != _seat || view?.View?.ViewerPlayerId != seat || view.TurnCount != _turn ||
                view.PublicHistoryMatchId != _match || view.DeckShuffleSeq != _shuffle ||
                view.Zones.Count(c => c.ZoneOwnerId == 3 - seat && c.Zone == CardZone.Hand) != _count ||
                view.PublicHistory?.Any(e => e.Seq > _seq && e.Seat == 3 - seat &&
                    e.Kind is PublicHistoryKind.Play or PublicHistoryKind.EstablishAsset or
                        PublicHistoryKind.DeployCovert or PublicHistoryKind.PlayPlan or PublicHistoryKind.Activate or
                        PublicHistoryKind.Resolved or PublicHistoryKind.Trigger) == true ||
                view.PublicHistory?.FirstOrDefault()?.Seq > _seq + 1)
                _codes = null;
            return _codes;
        }
    }

    internal sealed partial class BotTactics
    {
        private int? _silverDraws;
        internal int SilverDraws => _silverDraws ??= DrawBlocked(_seat) ? 0 :
            _cards.Count(c => c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, "XG001"));

        private bool? _closing;
        internal bool ProtectLead => _closing ??= _archetype == "yellow-white-spells" &&
            _snapshot.TurnCount >= 5 && Silver && !MustRace() &&
            _cards.Count(c => c.Zone == CardZone.AssetZone && c.ZoneOwnerId == 3 - _seat)
                <= Math.Min(4, _snapshot.TurnCount - 2);

        // Stop paying for pure cycling once the hand is already overflowing.
        // Keep interactive spells, a refill and genuinely useful inspection available.
        private int? _handSize;
        private int SpellHandSize => _handSize ??= _cards.Count(c => c.ZoneOwnerId == _seat && c.Zone == CardZone.Hand);
        internal bool FullSpellHand => _archetype == "yellow-white-spells" && SilverDraws > 0 &&
            SpellHandSize >= Math.Max(8, (_player?.HandLimit ?? 7) + 1);

        internal bool HoldSpell(ZoneCardRef source, PlayerCardData data, bool proactive, Func<string, int?> quote = null)
        {
            if (_archetype != "yellow-white-spells" || data == null) return false;
            if (IsCard(source, "XG001") && (LibraryBudget() == 0 ||
                Silver && (ProtectLead || LibraryBudget() <= 2 * SilverDraws + 2))) return true;
            if (!data.SubCategories.Contains("法术")) return false;
            int deck = DeckSize(_seat);
            if (deck == 0 && _snapshot.View?.ViewerPlayerId != _seat) return false;
            int draws = SilverDraws;
            if (IsCard(source, "XQ002")) return deck < draws;
            if (IsCard(source, "BQ010") && !DrawBlocked(_seat)) draws++;
            if (draws == 0) return false;
            // Leave enough cards for existing obligations and the next wheel's own triggers.
            // A quick response draws too. A pending region return is not a guaranteed refill.
            if (deck < draws || LibraryBudget() - draws < SilverDraws) return true;
            if (!proactive) return false;
            bool cycle = IsCard(source, "BQ009") || IsCard(source, "WM090") || IsCard(source, "BQ010");
            if (!cycle) return false;
            if (UseAnswerTiming && IsCard(source, "BQ009") && SeekLiveAnswer(quote)) return false;
            if (FullSpellHand && (IsCard(source, "BQ009") || EnemyHand == 0 ||
                _opponent?.InspectedHand != null || deck <= 2 * SilverDraws + 6)) return true;
            return ProtectLead && (SpellHandSize >= 4 || deck <= 2 * SilverDraws + 6);
        }

        internal bool MajorThreatWindow() => MajorThreatWindow(false);

        // Priors still require public mana, loyalty and an available play/reveal window.
        internal bool MajorThreatWindow(bool seenOnly, ZoneCardRef removed = null, bool forecast = false)
        {
            if (_archetype != "yellow-white-spells" || SorceryLocked) return false;
            bool white = IsCard(RivalCouncil, "MSLC04");
            if (!white && !IsCard(RivalCouncil, "MSJC004")) return false;
            int enemy = 3 - _seat;
            var rival = _snapshot.Players?.Find(p => p.PlayerId == enemy);
            if (rival == null) return false;
            bool later = _phase == ActionFirst && _snapshot.FirstPlayerId == _seat;
            bool acting = _phase == (_snapshot.FirstPlayerId == enemy ? ActionFirst : ActionSecond);
            bool hidden = _cards.Any(c => c.ControllerId == enemy && c.IsCovert && SnapshotFilter.IsAreaCovert(c));
            if (!hidden && (!(later || acting) || EnemyHand == 0)) return false;
            int build = (later || acting) && rival.EstablishAssetCount > 0 &&
                EnemyHand >= (hidden ? 1 : 2) ? 1 : 0;
            int mana = rival.AvailableMana + build;
            // AvailableMana already includes floating mana. It expires on step change.
            if (forecast && later && !hidden) mana -= rival.TemporaryMana;
            if (removed != null && !removed.IsTapped) mana--;
            bool Can(CardColor color, int loyalty, int price) => mana >= price &&
                _cards.Count(c => (removed == null || c.Uid != removed.Uid) &&
                    c.ZoneOwnerId == enemy && c.Zone == CardZone.AssetZone &&
                    !c.IsHidden && Template(c)?.Colors.Contains(color) == true) + build >= loyalty;
            bool Possible(string code) => seenOnly
                ? _opponent?.RecentThreats?.Contains(code) == true
                : hidden || _opponent?.InspectedHand == null || _opponent.InspectedHand.Contains(code);
            if (white)
                return Possible("JC080") && Can(CardColor.White, 3, 6) ||
                    Possible("XQ031") && Can(CardColor.White, 3, 5) &&
                    !_cards.Any(c => c.ControllerId == enemy && ActiveFieldCard(c) && IsCard(c, "XQ031"));
            return Possible("JC094") && Can(CardColor.Black, 3, 6) ||
                Possible("JC052") && Can(CardColor.Red, 4, 7);
        }

        internal bool CurseClosesMajorWindow(ZoneCardRef target)
        {
            if (target == null || target.Zone != CardZone.AssetZone || target.IsHidden || target.IsCovert ||
                target.ZoneOwnerId != 3 - _seat || target.ControllerId != 3 - _seat ||
                _stack.Length != 0 || MustRace()) return false;
            // A legal curse offer can replace the reserve only if every plausible
            // threat is below cost or loyalty after the opponent's remaining build.
            return MajorThreatWindow(false, forecast: true) && !MajorThreatWindow(false, target, forecast: true);
        }

        internal (int Cost, string Uid) MajorReserve(Func<string, int?> quote)
        {
            if (!MajorThreatWindow() || LibraryBudget() < SilverDraws) return default;
            var answer = _cards.FirstOrDefault(c => c.ZoneOwnerId == _seat && c.Zone == CardZone.Hand &&
                IsCard(c, "XQ004") && MeetsLoyalty(Template(c)));
            if (answer == null) return default;
            int cost = quote?.Invoke(answer.Uid) ?? Math.Max(0, 4 - StarRelics);
            return (cost >= 0 && cost <= _player.AvailableMana ? cost : 0, answer.Uid);
        }

        internal bool KeepEraseAsset(ZoneCardRef card, Func<string, bool> canBuild)
        {
            if (_archetype != "yellow-white-spells" || !OwnHandCard(card, "XQ004") ||
                !(IsCard(RivalCouncil, "MSLC04") || IsCard(RivalCouncil, "MSJC004")) ||
                _cards.Count(c => OwnHandCard(c, "XQ004")) != 1) return false;
            // The replacement must still advance yellow loyalty if it is short.
            bool needYellow = _cards.Count(c => c.ZoneOwnerId == _seat && c.Zone == CardZone.AssetZone &&
                Template(c)?.Colors.Contains(CardColor.Yellow) == true) < 3;
            return _cards.Any(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && c.Uid != card.Uid &&
                !IsCard(c, "XG006") && !IsCard(c, "XG001") && !IsCard(c, "XQ002") &&
                (!needYellow || Template(c)?.Colors.Contains(CardColor.Yellow) == true) &&
                canBuild?.Invoke(c.Uid) == true);
        }

        internal bool SaveLastErase(string target, string source, bool useAlternative, Func<string, int?> quote)
        {
            if (_archetype != "yellow-white-spells" || Find(source) is not { } erase || !IsCard(erase, "XQ004") ||
                _opponent?.RecentThreats is not { Count: > 0 } ||
                _cards.Count(c => OwnHandCard(c, "XQ004")) != 1 || MustRace()) return false;
            var entry = _stack.FirstOrDefault(e => e.SourceUid == target && IsEnemy(e));
            if (entry is not { IsCard: true, FaceDown: false }) return false;
            if (useAlternative && CanSaveErase(Template(Find(target)) ??
                CardTemplateLookup.ResolveByUid(entry.SourceTemplateUid) as PlayerCardData, quote)) return true;
            // Do not sacrifice the draw engine or an active character to save a counter.
            return (entry.Impact.HasFlag(StackImpact.Removal) || entry.BoardChange?.Verb == ActionVerb.Destroy) &&
                entry.Targets?.Count == 1 && Find(entry.Targets[0].CardUid) is { } victim &&
                victim.ControllerId == _seat && victim.IsTapped && Character(victim) && ActiveFieldCard(victim) &&
                !IsCard(victim, "XG001") && Stat(victim, CombatType.Investigation) <= 0 &&
                Stat(victim, CombatType.Strength) <= 0 && SilverPower(victim) <= 0;
        }

        internal bool WaitForPeace(string source, string target)
        {
            if (_phase is not (ActionFirst or ActionSecond) || Find(target) is not { } blade ||
                blade.ControllerId != 3 - _seat || !Character(blade) ||
                ImminentHandLoss(source) || HasPendingEnemyTarget(source)) return false;

            // A pass on a nonempty stack only resolves the top entry. Re-evaluate
            // the legal targets after resolution, including the newly arrived body.
            if (_stack.Length != 0) return true;
            bool ourStep = _phase == (_snapshot.FirstPlayerId == _seat ? ActionFirst : ActionSecond);
            if (!ourStep && !OpponentPassed) return true;
            // On our own second step passing first can close the last action-only window.
            if (_phase == ActionFirst && ourStep && _player?.TemporaryMana == 0) return true;

            var area = blade.ZoneDetailId;
            if (area == null || PeaceInvestigation(target) > 0) return false;
            var allies = _cards.Where(c => c.ControllerId == _seat && c.ZoneDetailId == area);
            return allies.Any(SnapshotFilter.IsAreaCovert) && !allies.Any(Character) &&
                !(ProjectedClaimant(area) == 3 - _seat && IsWinningClaim(area, 3 - _seat));
        }

        internal int PeaceProtection(string uid)
        {
            var blade = Find(uid);
            if (blade == null || blade.IsCovert || blade.IsHidden || blade.IsTapped ||
                blade.ControllerId != 3 - _seat || blade.Zone != CardZone.AreaZone) return 0;
            int strength = Stat(blade, CombatType.Strength);
            int risk = BattleRisk(blade.ZoneDetailId);
            return strength > 0 && _field[blade.ZoneDetailId].Any(c => c.ControllerId == _seat &&
                ActiveFieldCard(c) && IsCard(c, "XG001") && !PreventsDamage(c) &&
                risk >= RemainingDefense(c) && risk - strength < RemainingDefense(c)) ? 1 : 0;
        }

        // Only postpone a reversible timing decision when no intervening effect needs answering.
        internal bool WaitForContest(string source, string target, EffectData effect, bool actionOnly)
        {
            if (actionOnly || _phase is not (ActionFirst or ActionSecond) || _stack.Length != 0 ||
                effect?.Actions is not { Count: 1 } actions || actions[0]?.Verb != ActionVerb.Tap ||
                !SimpleSpiritAction(actions[0]) || ImminentHandLoss(source) || HasPendingEnemyTarget(source)) return false;
            var body = Find(target);
            if (body == null || body.ControllerId != 3 - _seat || body.IsHidden || body.IsCovert ||
                body.Zone != CardZone.AreaZone || body.IsTapped || !Character(body)) return false;
            // An early tap can deny an activated ability. Keep that opportunity.
            return Template(body) is { } data && data.EffectDataList?.Any(e =>
                !string.IsNullOrEmpty(e?.ActivateWindow)) != true &&
                (Pending(body.ZoneDetailId, CombatType.Investigation) || Pending(body.ZoneDetailId, CombatType.Strength));
        }
    }
}
