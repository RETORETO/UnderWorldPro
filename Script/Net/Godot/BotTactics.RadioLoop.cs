using System;
using System.Linq;
using Script.Enums;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal const string RadioStyle = "radio-loop";
        internal const string RadioVersion = "radio-v1";
        internal const string RadioCurb = "WM063_2_DiscardCharacterCurb";
        internal const string RadioReturn = "WM004_3_QuickDiscardReturnSelf";
        private const string RadioFlash = "WM004_2_QuickFlickerSelf";

        private bool RadioHand(ZoneCardRef card) => card.Zone == CardZone.Hand && card.ZoneOwnerId == _seat;
        private bool RadioAccess(string code) => RadioLive(code) || _cards.Any(c => RadioHand(c) && IsCard(c, code));

        internal int RadioKeep(ZoneCardRef c)
        {
            if (IsCard(c, "WM071") && DeckSize(_seat) <= 10) return 240;
            if (_cards.Count(other => RadioHand(other) && other.TemplateUid == c.TemplateUid) > 1) return 0;
            if (IsCard(c, "WM095") && !RadioLive("WM095") || IsCard(c, "WM063") && !RadioLive("WM063")) return 160;
            if (IsCard(c, "WM004") && !RadioLive("WM004")) return 80;
            if (IsCard(c, "JZ062") || IsCard(c, "WM066") && !RadioLive("WM066")) return 47;
            return (IsCard(c, "JC100") || IsCard(c, "XQ041")) && RadioAccess("WM095") ? 58 : 0;
        }

        internal int RadioAsset(ZoneCardRef card)
        {
            var assets = _cards.Where(c => c.Zone == CardZone.AssetZone && c.ZoneOwnerId == _seat).ToArray();
            int Count(CardColor color) => assets.Count(c => Template(c)?.Colors.Contains(color) == true);
            var next = Count(CardColor.Purple) == 0 ? CardColor.Purple :
                Count(CardColor.Black) == 0 && RadioAccess("WM063") ? CardColor.Black :
                Count(CardColor.Yellow) == 0 && RadioAccess("WM004") ? CardColor.Yellow :
                Count(CardColor.Purple) < 2 ? CardColor.Purple :
                Count(CardColor.Black) == 0 ? CardColor.Black : CardColor.Yellow;
            return (Count(next) < (next == CardColor.Purple ? 2 : 1) && Template(card)?.Colors.Contains(next) == true ? 85 : 0)
                + (IsCard(card, "WM071") && DeckSize(_seat) > 10 && LibraryBudget() > 8 ? 75 : 0) - RadioKeep(card);
        }

        internal int RadioPlay(ZoneCardRef c)
        {
            if (IsCard(c, "WM071") && DeckSize(_seat) <= 10) return -160;
            if (IsCard(c, "WM095")) return RadioLive("WM095") ? -110 : 138;
            if (IsCard(c, "WM063")) return RadioLive("WM063") ? -110 : 115;
            if (IsCard(c, "WM004") && !RadioLive("WM004")) return 66;
            if (IsCard(c, "WM066") && !RadioLive("WM066")) return 62;
            if (IsCard(c, "JZ062")) return 55;
            if (IsCard(c, "JC100") || IsCard(c, "XQ041") || IsCard(c, "WM069"))
                return RadioAccess("WM095") && (RadioAccess("WM063") || RadioAccess("WM004")) ? -110 : 0;
            return 0;
        }

        private bool RadioEnemy(ZoneCardRef c) => c != null && c.ControllerId == 3 - _seat && Character(c);
        private double FangScore(ZoneCardRef c)
        {
            if (!RadioEnemy(c)) return -200;
            int hp = RemainingDefense(c);
            if (hp <= 0) return -100;
            return (hp == 1 ? 120 : hp == 2 && _cards.Any(k => RadioHand(k) && IsCard(k, "JC100")) ? 42 : 0)
                + Math.Min(20, (Template(c)?.Investigation ?? 0) * 9 + (Template(c)?.Cost ?? 0));
        }

        internal bool RadioFangPay(ZoneCardRef fang)
        {
            var host = Find(fang?.SealedByUid);
            if (_poolVersion == NightmareVersion && RecyclableToken(host) && TokenCargo(host) > 0) return true;
            return RadioEnemy(host) && (RemainingDefense(host) == 1 ||
                RemainingDefense(host) == 2 && (_player?.AvailableMana ?? 0) >= 3 &&
                RadioLive("WM063") && _cards.Any(c => RadioHand(c) && IsCard(c, "JC100")));
        }

        internal double RadioCarrier(string uid, ZoneCardRef payload)
        {
            var host = Find(uid);
            if (host == null || !Character(host)) return -250;
            if (_poolVersion == NightmareVersion && RecyclableToken(host) && _stack.Any(e => !IsEnemy(e) && e.EffectId == RadioReturn))
            {
                int cargo = TokenCargo(host);
                if (IsCard(payload, "JC100") && cargo > 0) return 390 + cargo;
                if (!IsCard(payload, "JC100") && CanUseToken(_player?.AvailableMana ?? 0)) return 240 + cargo;
            }
            if (IsCard(payload, "JC100")) return FangScore(host);
            if (IsCard(payload, "WM069") && RadioEnemy(host)) return 80 + (Template(host)?.Cost ?? 0);
            if (host.ControllerId == _seat) return IsCard(host, "WM004") ? 165 : 50;
            return 0;
        }

        internal double RadioMaterial(ZoneCardRef card, string effect, int mana)
        {
            if (card == null || !RadioHand(card)) return -200;
            bool market = effect == RadioCurb;
            if (market && Template(card)?.CategoryFlag.HasFlag(CardCategory.Character) != true) return -200;
            // With few cards left, a discard returns the rebirth card to the library even without radio.
            if (market && IsCard(card, "WM071") && DeckSize(_seat) <= 5) return 185;
            if (RadioLive("WM095") && RumorPayload(card) && _cards.Any(Character))
            {
                if (IsCard(card, "XQ041") && DeckSize(_seat) <= 7) return -200;
                if (IsCard(card, "XQ041") && LibraryBudget() > 3 && !DrawBlocked(_seat))
                    return market && mana >= 3 ? 158 : 100;
                if (!market && _poolVersion == NightmareVersion && IsCard(card, "JC100") && mana >= 1 &&
                    _cards.Any(k => RecyclableToken(k) && TokenCargo(k) > 0)) return 175;
                if (market && IsCard(card, "JC100") && mana >= 2 && _cards.Any(c => FangScore(c) >= 120)) return 145;
                if (market && IsCard(card, "WM069") && _cards.Any(RadioEnemy)) return 68;
                if (RadioLive("WM066") && !IsCard(card, "JC100") && !IsCard(card, "WM069") &&
                    !IsCard(card, "XQ041") && RadioKeep(card) == 0) return 46;
            }
            return -RadioKeep(card) - (Template(card)?.Cost ?? 0);
        }

        internal double? RadioActivation(string uid, string effect, int mana, bool ownStep, int slots)
        {
            if (effect == RadioCurb)
            {
                if (!ownStep || _stack.Length != 0 || mana < 1) return 0;
                int marks = _snapshot.AreaMarks.Sum(m => _seat == 1 ? m.P2 : m.P1);
                double best = _cards.Where(RadioHand).Select(c => RadioMaterial(c, effect, mana)).DefaultIfEmpty(-200).Max();
                if (best >= 100) return best + (marks > 0 ? 34 : 0);
                if (marks == 0 || best < -10 || best <= 0 && marks < 2) return 0;
                return marks >= 2 ? 102 : 62;
            }
            if (effect.StartsWith("WM063_", StringComparison.Ordinal)) return 0;
            if (effect is not (RadioReturn or RadioFlash)) return null;
            if (_stack.Any(e => e.SourceUid == uid && e.EffectId == RadioFlash)) return 0;
            if (_poolVersion == NightmareVersion && TokenCycle(uid, effect, mana, ownStep, slots) is double route) return route;
            if (mana < 2) return 0;
            int pending = _stack.Count(e => e.SourceUid == uid && e.EffectId == RadioReturn);
            // Resolve each rumor and its draw before adding a new cost above the old returns.
            bool ready = slots >= 2 && _stack.Length == pending && pending < 3 && RadioLive("WM095") &&
                _cards.Any(c => RadioHand(c) && RadioMaterial(c, RadioReturn, mana) > 0);
            bool sealedHere = _cards.Any(c => c.Zone == CardZone.SealedZone && c.SealedByUid == uid && c.OwnerId == _seat);
            // After flicker the old returns are still visible until they fizzle. Do not flash twice.
            if (pending > 0 && !sealedHere) return 0;
            if (effect == RadioFlash)
            {
                if (PendingLethalTargeting(Find(uid))) return 205;
                if (pending > 0) return !ready && _stack.Length == pending ? 195 : 0;
                return sealedHere && _stack.Length == 0 && ownStep && LibraryBudget() > 4 &&
                    _cards.Any(c => c.SealedByUid == uid && c.OwnerId == _seat && IsCard(c, "XQ041")) ? 72 : 0;
            }
            if (!ready || pending == 0 && !ownStep) return 0;
            return pending > 0 ? 200 : 86;
        }
    }
}
