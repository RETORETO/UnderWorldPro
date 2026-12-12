using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Net.Godot
{
    /// <summary>
    /// Local dual-bot audit only. Read the seat projection before scoring, then observe offers,
    /// submissions and authority replies separately. No values here are returned to the policy.
    /// </summary>
    internal sealed class BotDecisionStatistics : IDisposable
    {
        internal sealed record CardUsage(int Seat, string TemplateUid)
        {
            public int DeckCopies { get; internal set; }
            public int OpeningHand { get; internal set; }
            public int Draws { get; internal set; }
            public int HandEntries { get; internal set; }
            public int FromDeckToHand { get; internal set; }
            public int FieldEntries { get; internal set; }
            public int GraveyardEntries { get; internal set; }
            public int SealedEntries { get; internal set; }
            public int AssetEntries { get; internal set; }
        }

        internal sealed record ActionUsage(int Seat, string TemplateUid, string SourceZone, string Kind, string EffectId)
        {
            public int Opportunities { get; internal set; }
            public int NeedsValidation { get; internal set; }
            public int Blocked { get; internal set; }
            public int NoTarget { get; internal set; }
            public int Unaffordable { get; internal set; }
            public int CandidateWindows { get; internal set; }
            public int CandidateVariants { get; internal set; }
            public int OfferedOnOpportunity { get; internal set; }
            public int Selected { get; internal set; }
            public int Accepted { get; internal set; }
            public int Rejected { get; internal set; }
            public int UnofferedOpportunities => Opportunities - OfferedOnOpportunity;
            public int Unacknowledged => Selected - Accepted - Rejected;
        }

        internal sealed record ChoiceUsage(int Seat, string TemplateUid, string EffectId, string Kind, string CostSlot)
        {
            public int Replies { get; internal set; }
            public int Cancelled { get; internal set; }
            public int Confirmed { get; internal set; }
            public int Paid { get; internal set; }
            public int Accepted { get; internal set; }
            public int Rejected { get; internal set; }
        }

        private enum Readiness { Ready, Blocked, NoTarget, Unaffordable, NeedsValidation }
        private readonly record struct Source(Kind Kind, string Uid, string Effect);
        private readonly record struct ActionKey(int Seat, string Template, string Zone, Kind Kind, string Effect);
        private readonly MatchHost _host;
        private readonly GameInitializer _game;
        private readonly Dictionary<(int, string), CardUsage> _cards = new();
        private readonly Dictionary<ActionKey, ActionUsage> _actions = new();
        private readonly Dictionary<(int, string, string, string, string), ChoiceUsage> _choices = new();
        private readonly Dictionary<int, ActionUsage> _pending = new();
        private readonly Dictionary<(int Seat, string RequestId), ChoiceUsage> _answers = new();
        private readonly HashSet<Source> _ready = new();
        private readonly HashSet<Source> _generated = new();
        private readonly HashSet<string> _keys = new(StringComparer.Ordinal);
        private int _seat;

        internal BotDecisionStatistics(MatchHost host)
        {
            _host = host;
            _game = host.Game;
            for (int seat = 1; seat <= 2; seat++)
                foreach (var card in _game.ZoneManager.GetZoneCards(CardZone.Hand, seat))
                    if (card.PlayerTemplate != null) Card(seat, card.BaseTemplate.UID).OpeningHand++;
            _game.ZoneManager.OnCardMoved += Moved;
            _game.TurnManager.OnCountedDraw += Drew;
            _host.OnIntentJudged += Judged;
            _host.OnChoiceJudged += Answered;
        }

        internal void Register(int seat, PlayerCardData template, int copies)
        {
            if (template?.UID != null) Card(seat, template.UID).DeckCopies += copies;
        }

        private CardUsage Card(int seat, string template)
        {
            if (!_cards.TryGetValue((seat, template), out var row))
                _cards.Add((seat, template), row = new CardUsage(seat, template));
            return row;
        }

        private void Drew(int seat, CardInstance card)
        {
            if (card?.BaseTemplate?.UID is string id) Card(seat, id).Draws++;
        }

        private void Moved(CardInstance card, CardZone zone, int seat, string area)
        {
            if (card?.BaseTemplate is not PlayerCardData template || seat is not (1 or 2)) return;
            var row = Card(seat, template.UID);
            switch (zone)
            {
                case CardZone.Hand:
                    row.HandEntries++;
                    if (card.ZoneBeforeVersionChange == CardZone.Deck) row.FromDeckToHand++;
                    break;
                case CardZone.AreaZone:
                case CardZone.AttachedZone:
                    if (card.ZoneBeforeVersionChange is not (CardZone.AreaZone or CardZone.AttachedZone)) row.FieldEntries++;
                    break;
                case CardZone.Graveyard: row.GraveyardEntries++; break;
                case CardZone.SealedZone: row.SealedEntries++; break;
                case CardZone.AssetZone: row.AssetEntries++; break;
            }
        }

        private static Source Key(BotBrain.PlannedAction action)
        {
            string uid = action.Kind is Kind.MulliganReport or Kind.Pass ? null : action.Args?.FirstOrDefault();
            string effect = action.Kind is Kind.ActivateAbility or Kind.ActivateAreaAbility ? action.Args?.ElementAtOrDefault(1) : null;
            return new Source(action.Kind, uid, effect);
        }

        private ActionUsage Row(Source key)
        {
            var source = key.Uid == null ? null : _game.CardManager.GetInstance(key.Uid);
            var id = new ActionKey(_seat, source?.Template?.UID ?? "", source?.CurrentZone.ToString() ?? "", key.Kind, key.Effect ?? "");
            if (!_actions.TryGetValue(id, out var row))
                _actions.Add(id, row = new ActionUsage(id.Seat, id.Template, id.Zone, id.Kind.ToString(), id.Effect));
            return row;
        }

        private void Record(Kind kind, string uid, Readiness status, string effect = null)
        {
            var key = new Source(kind, uid, effect);
            var row = Row(key);
            switch (status)
            {
                case Readiness.Ready: if (_ready.Add(key)) row.Opportunities++; break;
                case Readiness.NeedsValidation: row.NeedsValidation++; break;
                case Readiness.NoTarget: row.NoTarget++; break;
                case Readiness.Unaffordable: row.Unaffordable++; break;
                case Readiness.Blocked: row.Blocked++; break;
            }
        }

        // Called only after SmartBotClient's priority, lock, and duplicate-snapshot gates.
        internal void BeginDecision(GameSnapshot snap, int seat)
        {
            _ready.Clear();
            _generated.Clear();
            _keys.Clear();
            _seat = 0;
            if (!BotBrain.CanPlanAction(snap, seat) || snap.View?.ViewerPlayerId != seat) return;
            _seat = seat;
            if ((TurnManager.TurnPhase)snap.CurrentPhase == TurnManager.TurnPhase.Mulligan)
            {
                Record(Kind.MulliganReport, null, Readiness.Ready);
                return;
            }
            Record(Kind.Pass, null, Readiness.Ready);
            var view = snap.View;
            var turn = _game.TurnManager;
            var players = _game.PlayerManager;
            int mana = players.GetAvailableMana(seat);
            bool basic = turn.CanEnterBasicActionMask(seat);
            bool establish = basic && players.HasEstablishAssetCharge(seat);
            bool deploy = basic && players.HasDeployCovertCharge(seat) && turn.CanPlayerDeployCovert(seat);
            bool area = snap.AreaCards.Any(a => !string.IsNullOrEmpty(a?.Uid));
            bool canFundDeploy = deploy && snap.AreaCards.Any(a => a?.Uid != null &&
                mana >= Math.Max(0, 1 + _game.EffectEngine.DeployCovertExtraCost(seat, a.Uid)));
            foreach (var play in view.PlayTargets)
            {
                var source = _game.CardManager.GetInstance(play.SourceUid);
                if (source?.PlayerTemplate == null) continue;
                Record(Kind.PlayCard, source.UID, PlayReadiness(play, source, mana, area));
                if (source.CurrentZone != CardZone.Hand || source.OwnerId != seat) continue;
                if (establish && EstablishAssetEligibility.IsEligible(source))
                    Record(Kind.EstablishAsset, source.UID, Readiness.Ready);
                if (deploy && turn.CanDeployCovert(source))
                    Record(Kind.DeployCovert, source.UID, !area ? Readiness.NoTarget :
                        canFundDeploy ? Readiness.Ready : Readiness.Unaffordable);
            }
            foreach (var ability in view.ActivationAbilities)
            {
                bool missingTarget = ability.NeedsSelection && !ability.PlayerTarget && ability.TargetKindValue != (int)TargetKind.Area &&
                    !view.AbilityTargets.Any(t => t.SourceUid == ability.SourceUid && t.EffectId == ability.EffectId && t.TargetUids.Count > 0);
                Record(Kind.ActivateAbility, ability.SourceUid, !ability.Activatable ? Readiness.Blocked :
                    missingTarget || ability.LegalAreaUids is { Count: 0 } ? Readiness.NoTarget : Readiness.Ready, ability.EffectId);
            }
            foreach (var ability in view.AreaAbilities)
                Record(Kind.ActivateAreaAbility, ability.AreaUid, ability.Activatable ? Readiness.Ready : Readiness.Blocked, ability.EffectId);
            foreach (var uid in view.AdvancePlanUids) Record(Kind.AdvancePlan, uid, Readiness.Ready);
            foreach (var card in snap.Zones)
            {
                if (card?.ControllerId != seat || card.Uid == null) continue;
                if (!card.IsTapped && (card.Zone == CardZone.AssetZone || card.Zone == CardZone.AttachedZone &&
                    ActivateEligibility.GetTapTemporaryManaAmount(_game.CardManager.GetInstance(card.Uid)) > 0))
                    Record(Kind.TapForMana, card.Uid, Readiness.Ready);
                if (!card.IsCovert || card.Zone is not (CardZone.AreaZone or CardZone.AttachedZone)) continue;
                Record(Kind.RevealCovert, card.Uid, !turn.CanStartPaidReveal(seat, _game.CardManager.GetInstance(card.Uid))
                    ? Readiness.Blocked : !view.BasicPaidRevealQuotes.TryGetValue(card.Uid, out int cost) || cost < 0
                    ? Readiness.NeedsValidation : cost > mana ? Readiness.Unaffordable : Readiness.Ready);
            }
        }

        private Readiness PlayReadiness(PlayTargetSnap play, CardInstance card, int mana, bool area)
        {
            if (play.NormalPlayBlocked || play.ChoicePending) return Readiness.Blocked;
            if (play.LegalAreaUids is { Count: 0 } && !play.OptionalArea) return Readiness.NoTarget;
            var template = card.PlayerTemplate;
            var shape = BotPlayProfile.Describe(template);
            var turn = _game.TurnManager;
            bool unresolved = false;
            if (shape?.ServerDriven == true)
            {
                var players = turn.GetPlayPlayerTargetCandidates(_seat, card, out _);
                if (players is { Count: 0 }) return Readiness.NoTarget;
                // Multi-slot declarations and optional modes still require the authoritative choice flow.
                unresolved = players == null;
            }
            bool character = (template.CategoryFlag & CardCategory.Character) != 0;
            bool hasArea = shape?.AllowsArea == true && (area || play.OptionalArea);
            if ((character || shape?.RequiresAreaAndCard == true) && !area ||
                shape?.RequiresTarget == true && (!hasArea || shape?.RequiresAreaAndCard == true) && play.TargetUids.Count == 0)
                return Readiness.NoTarget;
            var available = unresolved ? Readiness.NeedsValidation : Readiness.Ready;
            if (play.CorePayment != null) return available;
            if (play.SacrificeDiscount is { PerCard: > 0 } sacrifice)
                return sacrifice.BaseCost - sacrifice.PerCard * sacrifice.Candidates.Count <= mana ? available : Readiness.Unaffordable;
            if (play.TargetCosts != null)
                return play.TargetCosts.Values.Any(v => v <= mana) ? Readiness.Ready : Readiness.Unaffordable;
            bool free = SorceryFreeCastRule.IsFreeCast(_seat, template, _game.CardManager);
            int discount = 0;
            if (template.ExtraCost is { } extra && TurnManager.ExtraCostAppliesNow(extra, card))
            {
                if (extra.Kind != ExtraCostKind.RevealHandCards || extra.CounterDiscount != null)
                    return Readiness.NeedsValidation;
                var candidates = turn.GetExtraCostRevealCandidates(_seat, card);
                if (extra.Mandatory && candidates.Count == 0) return Readiness.Blocked;
                discount = candidates.Count(other => turn.IsQualifiedRevealCard(template, other));
            }
            bool Affordable(CardInstance target) => turn.QuotePlayCost(_seat, card, target, free, discount, out _) <= mana;
            if ((shape?.RequiresTarget != true || hasArea && shape?.RequiresAreaAndCard != true) && Affordable(null))
                return available;
            return play.TargetUids.Any(uid => Affordable(_game.CardManager.GetInstance(uid))) ? available : Readiness.Unaffordable;
        }

        internal void Candidate(BotBrain.PlannedAction action)
        {
            if (_seat == 0 || !_keys.Add(action.Key)) return;
            var key = Key(action);
            var row = Row(key);
            row.CandidateVariants++;
            if (!_generated.Add(key)) return;
            row.CandidateWindows++;
            if (_ready.Contains(key)) row.OfferedOnOpportunity++;
        }

        internal void Selected(BotBrain.PlannedAction action)
        {
            if (_seat == 0) return;
            var row = Row(Key(action));
            row.Selected++;
            _pending[_seat] = row;
        }

        private void Judged(int seat, PlayerIntent intent, bool accepted)
        {
            if (intent == null || !_pending.TryGetValue(seat, out var row) || row.Kind != intent.IntentKind.ToString()) return;
            _pending.Remove(seat);
            if (accepted) row.Accepted++;
            else row.Rejected++;
        }

        internal void Choice(int seat, ChoiceRequest request, ChoiceResult result)
        {
            var source = request.SourceUid;
            var card = string.IsNullOrEmpty(source) ? null : _game.CardManager.GetInstance(source);
            string template = card?.Template?.UID ?? (source?.Contains('_') == true &&
                !source.StartsWith("inst_", StringComparison.Ordinal) ? source : "");
            var key = (seat, template, request.SourceEffectId ?? "", request.RequestKind.ToString(), request.ActivationCost.ToString());
            if (!_choices.TryGetValue(key, out var row))
                _choices.Add(key, row = new ChoiceUsage(seat, template, key.Item3, key.Item4, key.Item5));
            row.Replies++;
            if (result.Cancelled) row.Cancelled++;
            if (result.Confirmed) row.Confirmed++;
            if (result.Pay) row.Paid++;
            _answers[(seat, request.RequestId)] = row;
        }

        private void Answered(int seat, ChoiceAck ack)
        {
            if (!_answers.Remove((seat, ack.RequestId), out var row)) return;
            if (ack.Ok) row.Accepted++;
            else row.Rejected++;
        }

        internal CardUsage[] Cards() => _cards.Values.OrderBy(c => c.Seat).ThenBy(c => c.TemplateUid, StringComparer.Ordinal)
            .Select(c => c with { }).ToArray();
        internal ActionUsage[] Actions() => _actions.Values.OrderBy(c => c.Seat).ThenBy(c => c.TemplateUid, StringComparer.Ordinal)
            .ThenBy(c => c.SourceZone, StringComparer.Ordinal).ThenBy(c => c.Kind, StringComparer.Ordinal)
            .ThenBy(c => c.EffectId, StringComparer.Ordinal).Select(c => c with { }).ToArray();
        internal ChoiceUsage[] Choices() => _choices.Values.OrderBy(c => c.Seat).ThenBy(c => c.TemplateUid, StringComparer.Ordinal)
            .ThenBy(c => c.EffectId, StringComparer.Ordinal).ThenBy(c => c.Kind, StringComparer.Ordinal)
            .ThenBy(c => c.CostSlot, StringComparer.Ordinal).Select(c => c with { }).ToArray();

        public void Dispose()
        {
            _host.OnIntentJudged -= Judged;
            _host.OnChoiceJudged -= Answered;
            _game.TurnManager.OnCountedDraw -= Drew;
            _game.ZoneManager.OnCardMoved -= Moved;
        }
    }
}
