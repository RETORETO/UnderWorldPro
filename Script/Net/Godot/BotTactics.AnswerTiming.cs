using System;
using System.Linq;
using System.Collections.Generic;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal bool UseAnswerTiming { get; init; }

        // Optimistic replay price for the opponent. Count only public hand size,
        // never the identities of the cards that could be shown for the discount.
        internal int ReplayFloor(ZoneCardRef body)
        {
            if (body == null || body.IsHidden || body.IsCovert) return int.MaxValue;
            int cost = Template(body)?.Cost ?? int.MaxValue;
            return IsCard(body, "JC081") ? Math.Max(0, 7 - EnemyHand - 1) : cost;
        }

        internal int BounceValue(string uid, string source, EffectData effect, bool quick, bool actionOnly)
        {
            if (uid == null || effect?.Actions is not [ { Verb: ActionVerb.Bounce } action ] ||
                !SimpleSpiritAction(action) || Find(uid) is not { } body || !Character(body) ||
                body.ControllerId != 3 - _seat || ImminentHandLoss(source) || HasPendingEnemyTarget(source) ||
                MustRace() || _stack.Any(e => IsEnemy(e) && (e.SourceUid == uid || AimsAt(e, uid) ||
                    e.Impact.HasFlag(StackImpact.Removal) || e.Impact.HasFlag(StackImpact.Damage)))) return 0;
            bool canWait = quick && !actionOnly && _phase is ActionFirst or ActionSecond &&
                Template(body)?.EffectDataList?.Any(e => !string.IsNullOrEmpty(e?.ActivateWindow)) != true;
            bool cycle = SilverDraws > 0 && LibraryBudget() >= SilverDraws &&
                Template(Find(source))?.SubCategories.Contains("法术") == true;
            bool rivalCanReplay = _phase == ActionFirst || _snapshot.FirstPlayerId == _seat;
            if (canWait && (!cycle || rivalCanReplay && ReplayFloor(body) <= 1))
                return -150;
            if (ReplayFloor(body) > 1 || cycle || PeaceProtection(uid) > 0) return 0;
            string area = body.ZoneDetailId;
            int eye = Stat(body, CombatType.Investigation);
            int lead = Total(area, 3 - _seat, CombatType.Investigation) - Total(area, _seat, CombatType.Investigation);
            bool denies = !body.IsTapped && Pending(area, CombatType.Investigation) && eye > 0 && lead >= 0 && lead <= eye;
            return denies ? -32 : -85;
        }

        // For a card already in play, require the actual target list and price.
        private bool ReadyAnswer(ZoneCardRef card, string target, Func<string, int?> quote, int mana)
        {
            var row = _snapshot.View?.PlayTargets?.Find(r => r.SourceUid == card.Uid);
            if (row == null || row.NormalPlayBlocked || row.ChoicePending ||
                row.TargetUids?.Contains(target) != true || Template(card) is not { } data || !MeetsLoyalty(data))
                return false;
            int price = row.TargetCosts?.TryGetValue(target, out int exact) == true ? exact :
                quote?.Invoke(card.Uid) ?? data.Cost;
            return price >= 0 && price <= mana;
        }

        internal bool HasAnswerFor(string target, Func<string, int?> quote, int mana, bool permanent)
        {
            return _cards.Any(c => c.ZoneOwnerId == _seat && c.Zone == CardZone.Hand && !c.IsHidden &&
                ReadyAnswer(c, target, quote, mana) && Template(c)?.EffectDataList?.Any(e => e?.Timing == EffectTiming.OnSorceryCast &&
                    SingleRemoval(e) && (!permanent || e.Actions[0].Verb != ActionVerb.Bounce)) == true);
        }

        // The incoming character is not yet a legal board target. Only plan a
        // substitute in an action window that will still exist after resolution.
        internal bool CanSaveErase(PlayerCardData incoming, Func<string, int?> quote)
        {
            if (_phase is not (ActionFirst or ActionSecond) || SorceryLocked || MustRace() ||
                incoming?.UID?.Split('_')[0] is not ("JC081" or "LC011") ||
                _cards.Count(c => OwnHandCard(c, "XQ004")) != 1) return false;
            bool ourWindow = _phase == ActionFirst && _snapshot.FirstPlayerId != _seat ||
                _phase == (_snapshot.FirstPlayerId == _seat ? ActionFirst : ActionSecond);
            return _cards.Any(c => (OwnHandCard(c, "BQ073") && incoming.Strength > 0 ||
                ourWindow && OwnHandCard(c, "XG003") && incoming.MagicDomains.Count > 0) &&
                Template(c) is { } spell && MeetsLoyalty(spell) &&
                (quote?.Invoke(c.Uid) ?? spell.Cost) is int price && price >= 0 && price <= _player.AvailableMana);
        }

        internal bool SeekLiveAnswer(Func<string, int?> quote)
        {
            // At most one hand-size band past the normal stop. Require a real
            // pending contest and mana for a follow-up after the free cantrip.
            if (!FullSpellHand || ProtectLead || SpellHandSize >= Math.Max(8, _player.HandLimit + 1) + SilverDraws ||
                _snapshot.PublicHistory?.Any(e => e?.Kind == PublicHistoryKind.Play && e.Seat == _seat &&
                    e.Turn == _snapshot.TurnCount && e.PublicTemplateUid?.StartsWith("BQ009_", StringComparison.Ordinal) == true) == true ||
                _player.AvailableMana < 2 || DeckSize(_seat) <= 2 * SilverDraws + 10 ||
                LibraryBudget() < 2 * SilverDraws + 2) return false;
            return _cards.Any(c => c.ControllerId == 3 - _seat && Character(c) && !c.IsTapped &&
                Stat(c, CombatType.Investigation) > 0 && Pending(c.ZoneDetailId, CombatType.Investigation) &&
                Total(c.ZoneDetailId, 3 - _seat, CombatType.Investigation) >=
                    Total(c.ZoneDetailId, _seat, CombatType.Investigation) &&
                !HasAnswerFor(c.Uid, quote, _player.AvailableMana, permanent: false));
        }

        internal bool LastDispel(ZoneCardRef card) => OwnHandCard(card, "JC005") &&
            IsCard(RivalCouncil, "MSLC04") && _cards.Count(c => OwnHandCard(c, "JC005")) == 1;

        // Preserve the last copy once the threat is visible, without blocking
        // early asset development or the first draw engine for a hypothetical play.
        internal bool ReserveDispel(ZoneCardRef card) => LastDispel(card) &&
            (_cards.Any(c => c.ControllerId == 3 - _seat && ActiveFieldCard(c) && IsCard(c, "XQ032") &&
                 (c.Counters?.GetValueOrDefault("冥想标志") ?? 0) < 4) ||
             _opponent?.InspectedHand?.Contains("XQ032") == true || Silver && SpellHandSize >= 5);

        internal int DispelValue(ZoneCardRef card, ZoneCardRef target)
        {
            if (!IsCard(card, "JC005") || target == null) return 0;
            if (target.ControllerId == 3 - _seat && ActiveFieldCard(target) && IsCard(target, "XQ032"))
            {
                int marks = target.Counters?.GetValueOrDefault("冥想标志") ?? 0;
                // At four the rival can pay immediately in response. A fourth
                // marker still on the stack leaves the public count at three.
                if (marks >= 4) return -180;
                return marks == 3 ? 240 : 120 + 25 * marks;
            }
            if (!LastDispel(card) || MustRace() || ImminentHandLoss(card.Uid)) return 0;
            return ReserveDispel(card) ? -120 : -18;
        }
    }
}
