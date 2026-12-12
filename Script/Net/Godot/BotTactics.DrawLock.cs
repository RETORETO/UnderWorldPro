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
        private readonly Dictionary<(PlayerCardData Card, string Source, int Cost), double> _drawLockValues = new();

        private static bool ImposesDrawLock(PlayerCardData card) => card?.EffectDataList?.Any(effect =>
            effect?.StaticEffects?.Any(rule => rule?.Kind == StaticKind.BlockDrawOutsideDrawStep) == true) == true;

        private static bool DrawsForController(EffectAction action) => CountsAsDraw(action) &&
            (action.Verb == ActionVerb.DrawFromBottom || action.Args?.ElementAtOrDefault(1) is not ("对手" or "目标玩家"));

        private static int DrawCount(IEnumerable<EffectAction> actions, int hand) => actions?.Where(DrawsForController)
            .Sum(action => action.Verb == ActionVerb.DrawTo ? Math.Max(0, Amount(action, 0) - hand) : Amount(action, 0)) ?? 0;

        private static int DrawCount(EffectData effect, int hand, bool unavoidable = false)
        {
            if (effect?.Modes?.Count is not > 0) return DrawCount(effect?.Actions, hand);
            var counts = effect.Modes.Where(mode => mode != null).Select(mode => mode.Effect == null
                ? DrawCount(mode.Actions, hand) : DrawCount(mode.Effect, hand, unavoidable)).DefaultIfEmpty(0);
            return unavoidable ? counts.Min() : counts.Max();
        }

        private static bool RecurringRefill(EffectData effect) => effect?.Timing is EffectTiming.CharacterActivated or
            EffectTiming.AttachmentActivated or EffectTiming.CouncilActivated or EffectTiming.OnTurnStarted or
            EffectTiming.OnTurnEnded or EffectTiming.ContinuousDirect or EffectTiming.OnCardPlayed;

        internal int BlockedDrawInvestment(PlayerCardData card, bool revealing = false)
        {
            if (!DrawBlocked(_seat) || card?.EffectDataList == null) return 0;
            int hand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat);
            return Math.Min(48, card.EffectDataList.Sum(effect =>
            {
                int draws = DrawCount(effect, Math.Max(0, hand - (revealing ? 0 : 1)), unavoidable: true);
                if (RecurringRefill(effect)) return draws * 24;
                bool immediate = effect?.Timing is EffectTiming.OnSorceryCast or EffectTiming.OnAttached ||
                    effect?.Timing == (revealing ? EffectTiming.UncoverTrigger : EffectTiming.EnterTrigger);
                return immediate ? draws * 10 : 0;
            }));
        }

        internal double DrawLockDeployment(PlayerCardData card, string source = null, int cost = 0,
            Func<string, int?> playCost = null)
        {
            if (!ImposesDrawLock(card) || DrawBlocked(_seat) && DrawBlocked(3 - _seat) ||
                _cards.Any(c => c.Zone == CardZone.AreaZone && ActiveFieldCard(c) && ImposesDrawLock(Template(c)))) return 0;
            var key = (card, source, cost);
            if (_drawLockValues.TryGetValue(key, out double value)) return value;
            int ours = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && c.Uid != source);
            value = (DrawLockPressure(3 - _seat, null, 0, null) - DrawLockPressure(_seat, source, cost, playCost)) * 6;
            if (ours >= (_player?.HandLimit ?? 7) - 1 && EnemyHand <= 3) value += 15;
            if (value > 0)
                value *= 1 + (card.HasUnconditionalInherentKeyword("屏障") ? 0.25 : 0) + (card.Defense >= 4 ? 0.15 : 0);
            return _drawLockValues[key] = Math.Clamp(value, -38, 48);
        }

        private double DrawLockPressure(int player, string source, int cost, Func<string, int?> playCost)
        {
            if (DrawBlocked(player)) return 0;
            var state = _snapshot.Players?.Find(row => row?.PlayerId == player);
            int mana = Math.Max(0, (state?.AvailableMana ?? 0) - cost);
            int limit = state?.HandLimit ?? 7;
            var held = _cards.Where(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == player && card.Uid != source).ToArray();
            int handSize = held.Length;
            var hand = player == _seat ? held.Select(card => (Ref: card, Card: Template(card)))
                .Where(item => item.Card != null).Select(item => (item.Card, Cost: playCost?.Invoke(item.Ref.Uid) ?? item.Card.Cost,
                    Eligible: item.Card.CategoryFlag.HasFlag(CardCategory.Attachment) ? HasSpellAttachmentTarget(item.Ref.Uid) :
                        _snapshot.View?.PlayTargets?.Find(play => play?.SourceUid == item.Ref.Uid)?.NormalPlayBlocked != true))
                : _opponent?.Hand.Select(item => (item.Card, item.Cost, Eligible: !item.BlockedByLoyalty));
            var playable = (hand ?? Enumerable.Empty<(PlayerCardData Card, int Cost, bool Eligible)>())
                .Where(item => item.Eligible && item.Cost >= 0 && item.Cost <= mana && CanForecastPlay(item.Card)).ToArray();
            var field = _cards.Where(c => c.ControllerId == player && !c.IsPlanFaceDown && ActiveFieldCard(c))
                .Select(c => (Ref: c, Template: Template(c))).Where(c => c.Template?.EffectDataList != null).ToArray();
            var refills = field.SelectMany(c => c.Template.EffectDataList.Where(RecurringRefill)
                .Where(e => e.Cost <= mana && !(c.Ref.IsTapped && e.ActivateCondition?.Contains("横置本", StringComparison.Ordinal) == true))).ToArray();
            int recurring = refills.Sum(e => DrawCount(e, handSize));
            // XG001 监听所有法术；仍限定事务的监听不能从法术附属获得额外抓牌。
            int spellDraws = 0;
            foreach (var watches in refills.Where(IsRepeatableSpellDraw)
                .GroupBy(e => e.EventCardFilter == "子类别:法术" && e.Condition?.Predicate != "PlayedSorcery"))
            {
                int perSpell = watches.Sum(e => DrawCount(e, handSize));
                if (perSpell > 0)
                    spellDraws += Math.Max(0, SpellRefillWindow(player, mana, playable, perSpell, watches.Key) - 1) * perSpell;
            }
            int investigation = InvestigationDraws(player, Math.Max(0, (state?.AvailableMana ?? 0) -
                Math.Max(cost, state?.TemporaryMana ?? 0)), state?.RemainingTieBreaks ?? 0);
            double heldDraws = playable.Where(item => item.Card.CategoryFlag.HasFlag(CardCategory.Sorcery))
                .Sum(spell => DrawCount(CastEffect(spell.Card), Math.Max(0, handSize - 1))) * 0.5;
            bool takesFromLibrary = field.Any(c => c.Template.EffectDataList.Any(e => RecurringRefill(e) &&
                e.Actions?.Any(action => action?.Verb == ActionVerb.DrawFromBottom && !CountsAsDraw(action) ||
                    action?.Verb == ActionVerb.Search && action.Args?.ElementAtOrDefault(1) is "手牌" or "加入手牌") == true));
            double need = handSize <= 2 ? 1.5 : handSize < limit - 1 ? 1 : 0.25;
            return Math.Min(6, recurring + spellDraws + investigation + heldDraws) * need *
                (player == _seat && takesFromLibrary ? 0.5 : 1);
        }

        private static bool CanForecastPlay(PlayerCardData card) => card != null &&
            !card.CannotBePlayedNormally && !card.PlayFromGraveyardOnly && card.ExtraCost == null;

        private static bool IsRepeatableSpellDraw(EffectData effect) => effect.Timing == EffectTiming.OnCardPlayed &&
            effect.EventCardRelation == "本方" && (effect.EventCardFilter is "子类别:法术" or "类别:事务;子类别:法术" ||
                effect.Condition?.Predicate == "PlayedSorcery") && effect.MaxUsesPerTurn <= 0 && effect.MaxUsesPerGame <= 0 &&
            effect.Cost == 0 && string.IsNullOrEmpty(effect.ActivateCondition);

        private int SpellRefillWindow(int player, int mana, (PlayerCardData Card, int Cost, bool Eligible)[] spells,
            int drawsPerCast, bool anyCategory)
        {
            bool IsSpell(PlayerCardData card) => CanForecastPlay(card) && card.SubCategories.Contains("法术") &&
                (card.CategoryFlag.HasFlag(CardCategory.Sorcery) ? !SorceryLocked : anyCategory);
            var ready = spells.Where(spell => IsSpell(spell.Card)).Select(spell => spell.Cost).OrderBy(price => price).ToList();
            bool Castable(PlayerCardData next) => IsSpell(next) && next.Cost >= 0 && MeetsLoyalty(next, player);
            var known = player == _seat ? _opponent?.OwnDeck : _opponent?.OpponentDeck;
            var library = known?.Select(card => card.Card) ?? (player == _seat ? OwnLibraryTemplates() : null);
            int assets = _cards.Count(c => c.Zone == CardZone.AssetZone && c.ZoneOwnerId == player);
            int nextTurn = library?.Any(card => Castable(card) && card.Cost <= assets) == true ? 2 : 1;
            // Known positions bound the line. Unordered own inventory only informs future affordability.
            var nextCards = ForecastSpellDraws(player, known, 4 * drawsPerCast, Castable, mana);
            int casts = 0, examined = 0;
            while (casts < 4 && ready.Count > 0 && ready[0] <= mana)
            {
                mana -= ready[0];
                ready.RemoveAt(0);
                casts++;
                for (int i = 0; i < drawsPerCast && examined < nextCards.Length; i++, examined++)
                    if (Castable(nextCards[examined])) ready.Add(nextCards[examined].Cost);
                ready.Sort();
            }
            return Math.Min(6, Math.Max(1, casts) + nextTurn);
        }

        private PlayerCardData[] ForecastSpellDraws(int player, IReadOnlyList<BotKnownCard> known, int count,
            Func<PlayerCardData, bool> castable, int mana)
        {
            var draws = new PlayerCardData[Math.Min(known?.Count ?? 0, count)];
            if (draws.Length == 0) return draws;
            bool canArrange = player == _seat ? _opponent.ControlsOwnLibrary : known.Any(card => !card.Position.HasValue);
            foreach (var card in known)
                if (card.Position is int position && position >= 0 && position < draws.Length) draws[position] = card.Card;
            if (canArrange)
            {
                using var options = known.Where(card => !card.Position.HasValue && castable(card.Card) && card.Card.Cost <= mana)
                    .OrderBy(card => card.Card.Cost).GetEnumerator();
                for (int i = 0; i < draws.Length; i++)
                    if (draws[i] == null && options.MoveNext()) draws[i] = options.Current.Card;
            }
            return draws;
        }

        private int InvestigationDraws(int player, int untapped, int privilege)
        {
            int wins = 0, ties = 0;
            foreach (var area in _snapshot.AreaCards)
            {
                if (area?.Uid == null || !Pending(area.Uid, CombatType.Investigation) ||
                    _stack.Any(entry => entry.WonAreaUid == area.Uid)) continue;
                int mine = Total(area.Uid, player, CombatType.Investigation);
                int theirs = Total(area.Uid, 3 - player, CombatType.Investigation);
                if (mine > theirs) wins++;
                else if (mine > 0 && mine == theirs && _snapshot.FirstPlayerId == player) ties++;
            }
            return wins + Math.Min(ties, Math.Min(untapped, privilege));
        }
    }
}
