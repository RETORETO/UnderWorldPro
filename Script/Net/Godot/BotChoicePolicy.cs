using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Script.Net.Godot
{
    // Adapt the upstream choice policy to server-supplied candidates and the BOT's filtered view.
    internal sealed class BotChoicePolicy
    {
        private readonly ChoiceRequest _request;
        private readonly GameSnapshot _snapshot;
        private readonly int _seat;
        private readonly Func<string, int?> _costOf;
        private readonly Func<string, PlayerCardData> _templateOf;
        private readonly Func<string, string, EffectData> _effectOf;
        private readonly Func<ZoneCardRef, int> _acquisitionBonus;
        private readonly BotDifficulty _difficulty;
        private readonly BotTactics _tactics;
        private readonly BotOpponentInfo _opponent;
        private readonly string _archetype;

        internal BotChoicePolicy(ChoiceRequest request, GameSnapshot snapshot, int seat, Func<string, int?> costOf,
            Func<string, PlayerCardData> templateOf, Func<string, string, EffectData> effectOf,
            Func<ZoneCardRef, int> acquisitionBonus, BotDifficulty difficulty, BotTactics tactics, BotOpponentInfo opponent,
            string archetype)
        {
            _request = request;
            _snapshot = snapshot;
            _seat = seat;
            _costOf = costOf;
            _templateOf = templateOf;
            _effectOf = effectOf;
            _acquisitionBonus = acquisitionBonus;
            _difficulty = difficulty;
            _tactics = tactics;
            _opponent = opponent;
            _archetype = BotTactics.IsRevival(archetype) ? BotTactics.RevivalStyle : BotTactics.BasePoolStyle(archetype);
        }

        private EffectData FindEffect(string uid, string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var effect = uid == null ? null : _effectOf?.Invoke(uid, id);
            if (effect != null) return effect;
            var area = _snapshot?.AreaCards?.Find(card => card?.Uid != null && (card.Uid == uid || card.Uid == _request.AreaUid));
            var templateUid = area?.TemplateUid ?? _snapshot?.Stack?.LastOrDefault(entry => entry != null &&
                !entry.FaceDown && entry.WonAreaUid != null && (entry.SourceUid == uid || entry.EffectId == id))?.SourceTemplateUid;
            if (Script.IO.CardTemplateLookup.ResolveByUid(templateUid) is not AreaCardData region) return null;
            // 客户端按 UID 首次取地区时，可能尚未经过世界牌堆的模板初始化。
            AreaEffectFactory.EnsureEffects(region);
            return region.EffectDataList?.FirstOrDefault(entry => entry?.EffectId == id);
        }

        private EffectData Effect => FindEffect(_request.SourceUid, _request.SourceEffectId);

        private PlayerSnapshot Player => _snapshot?.Players?.Find(p => p?.PlayerId == _seat);

        private ZoneCardRef Card(string uid) => _request.OptionCardRefs?.Find(c => c?.Uid == uid)
            ?? _snapshot?.Zones?.Find(c => c?.Uid == uid);

        private int? Cost(string uid)
        {
            var cost = _templateOf?.Invoke(uid)?.Cost ?? _costOf?.Invoke(uid);
            return cost is >= 0 ? cost : null;
        }

        // Preserve cheap, useful plays and cards that can build the opening resources.
        private double HandValue(string uid)
        {
            var template = _templateOf?.Invoke(uid);
            int? cost = Cost(uid);
            if (cost == null && template == null) return 2;
            int playCost = cost ?? 9;
            int mana = Player?.AvailableMana ?? 3;
            double value = 5 - Math.Max(0, playCost - Math.Max(2, mana)) * 1.5;
            if (template == null) return value;
            // The first angel is a cheap opening play. Preserve it on prediction and hand-limit discards.
            if ((_tactics.PlanOptions & BotPlanOptions.Angel) != 0 && _snapshot?.TurnCount <= 3 &&
                template.UID?.StartsWith("JC081_", StringComparison.Ordinal) == true &&
                !_snapshot.Zones.Any(c => !c.IsHidden && c.ControllerId == _seat && c.Zone == CardZone.AreaZone &&
                    !c.IsCovert && BotTactics.IsCard(c, "JC081"))) value += 30;
            if (_difficulty == BotDifficulty.Hard)
            {
                if (template.CanPlayAsResponse() && playCost <= Math.Max(2, mana)) value += 3;
                if (template.CannotBePlayedNormally) value -= 4;
            }
            if ((template.CategoryFlag & CardCategory.Character) != 0)
                value += 2 + _tactics.BattlefieldOpportunity(template, playCost);
            value += (template.Investigation + template.Strength + template.Power) * 0.5;
            var actions = template.EffectDataList?.SelectMany(BotTactics.CardActions).ToArray() ?? Array.Empty<EffectAction>();
            if (actions.Any(action => BotTactics.CountsAsDraw(action)) && !_tactics.DrawBlocked(_seat)) value += 2;
            if (actions.Any(action => action.Verb == ActionVerb.Search || action.Verb == ActionVerb.DrawFromBottom &&
                !BotTactics.CountsAsDraw(action))) value += 1.5;
            if (!string.IsNullOrEmpty(template.UniqueField) && _snapshot?.Zones?.Any(permanent => permanent != null
                && permanent.Uid != uid && permanent.ControllerId == _seat && permanent.TemplateUid == template.UID
                && permanent.Zone == CardZone.AreaZone) == true)
                value -= 6;
            var card = Card(uid);
            if (card != null && !card.IsHidden && (card.ZoneOwnerId <= 0 || card.ZoneOwnerId == _seat))
            {
                value += (_acquisitionBonus?.Invoke(card) ?? 0) / 2.0;
                value += _tactics.NextWindowReactionValue(card, template) * 0.5;
            }
            return value;
        }

        private double BoardValue(string uid)
        {
            var card = Card(uid);
            var template = _templateOf?.Invoke(uid);
            if (card?.IsHidden == true) return 1;
            double value = Math.Max(1, Cost(uid) ?? card?.CurrentPower ?? 1);
            if (card != null)
                value += (card.CurrentPower + card.CurrentInvestigation + card.CurrentStrength) * 0.5;
            if (template != null && (template.CategoryFlag & CardCategory.Token) != 0) value *= 0.5;
            return value;
        }

        internal void Predict(ChoiceResult result)
        {
            var remaining = (_request.OptionUids ?? new List<string>()).Distinct().ToList();
            while (remaining.Count > 0)
            {
                var chosen = remaining.Select(uid => (Uid: uid, Value: HandValue(uid) - AcquisitionPenalty(uid, result.SelectedUids)))
                    .OrderByDescending(card => card.Value).First();
                if (chosen.Value > 1) result.SelectedUids.Add(chosen.Uid);
                else result.BottomUids.Add(chosen.Uid);
                remaining.Remove(chosen.Uid);
            }
        }

        private double AcquisitionPenalty(string uid, IEnumerable<string> selected = null)
        {
            var card = Card(uid);
            var template = _templateOf?.Invoke(uid) ??
                Script.IO.CardTemplateLookup.ResolveByUid(card?.TemplateUid) as PlayerCardData;
            return _snapshot == null ? 0 : _tactics.AcquisitionPenalty(card, template, selected?.Select(Card).OfType<ZoneCardRef>());
        }

        private bool SearchesToHand => Effect?.Actions?.Any(action => action?.Verb == ActionVerb.Search &&
            action.Args?.ElementAtOrDefault(1) is null or "手牌") == true;

        internal IEnumerable<string> OrderForBottom(IEnumerable<string> cards) => cards.OrderBy(BoardValue);

        internal IEnumerable<string> OrderHand(IEnumerable<string> cards, bool discard)
            => _archetype == BotTactics.RevivalStyle && (discard || _request.CardLoss == ChoiceLossKind.Discard ||
                _request.SourceEffectId is "JC130_1_DrawTwoDiscardOne" or "BQ074_2_Draw3ThenDiscard1")
                ? cards.OrderByDescending(uid => _tactics.RevivalDiscard(Card(uid)))
                : _request.CardLoss != ChoiceLossKind.None ? OrderTargets(cards)
                : discard ? cards.OrderBy(HandValue) : cards.OrderByDescending(HandValue);

        internal void RedrawRegionHand(ChoiceResult result)
        {
            if (!_tactics.DrawBlocked(_seat))
            {
                int count = Math.Min(_request.NumberMax, LibraryBudget());
                var future = _tactics.EndHandForecast(_seat);
                double threshold = future.Projected >= future.Limit ? 2.5 : 4.5;
                result.SelectedUids.AddRange((_request.OptionUids ?? new List<string>()).Distinct()
                    .Select(uid => (Uid: uid, Value: HandValue(uid))).Where(entry => entry.Value < threshold)
                    .OrderBy(entry => entry.Value).Take(Math.Max(0, count)).Select(entry => entry.Uid));
            }
            result.Confirmed = true;
        }

        internal string SecretDuelCard(bool duelBudget = false, bool duelStakes = false, bool keepWheel = false)
        {
            if (_request.OptionUids == null) return null;
            var options = _request.OptionUids.Zip(_request.SecretDuelScores, (uid, score) => (uid, score)).ToArray();
            if (_archetype == BotTactics.RevivalStyle && options.Length > 1)
                return options.OrderByDescending(c => c.score).ThenByDescending(c => BotTactics.LargeRevival(Card(c.uid)))
                    .ThenBy(c => HandValue(c.uid)).First().uid;
            if (keepWheel && options.Length > 1 && _tactics.KeepWheelInHand())
            {
                var alternatives = options.Where(c => !BotTactics.IsCard(Card(c.uid), "XQ002")).ToArray();
                if (alternatives.Length > 0) options = alternatives;
            }
            int best = options.Select(c => c.score).DefaultIfEmpty(0).Max();
            if (_archetype == BotTactics.RadioStyle && options.Length > 1)
            {
                var spare = options.Where(c => c.score >= best-1 && !_tactics.SaveRadioBid(Card(c.uid))).ToArray();
                if (spare.Length > 0 && options.Any(c => _tactics.SaveRadioBid(Card(c.uid)))) options = spare;
            }
            bool timeFlow = _request.SourceEffectId == "BH024_2_DuelTimeMarkersAndDestroyArea";
            bool Reserve(string uid, int score) => timeFlow && _tactics.PreserveDoomDuelBid(uid, score, best);
            if ((duelBudget || duelStakes) && options.Length > 1)
            {
                // 展示牌通常沉底。只用本席合法报价和公开场面，不把未知对手当成零点。
                var visible = _snapshot?.Zones?.Where(c => c != null && !c.IsHidden && !c.IsCovert).ToArray()
                    ?? Array.Empty<ZoneCardRef>();
                var field = visible.Where(c => c.Zone is CardZone.AreaZone or CardZone.AttachedZone).ToArray();
                int Presence(int seat) => field.Where(c => c.ControllerId == seat)
                    .Sum(c => Math.Max(0, c.CurrentPower) + 2 * Math.Max(0, c.CurrentInvestigation));
                bool behind = Presence(3 - _seat) >= Presence(_seat) + 3;
                bool draw = field.Any(c => c.ControllerId == _seat && c.CurrentInvestigation > 0);
                bool swing = visible.Any(c => c.Zone == CardZone.Graveyard &&
                    BotTactics.HasGraveDuelPayoff(_templateOf?.Invoke(c.Uid)));
                var bids = options.Select(c => (c.uid, c.score, card: _templateOf?.Invoke(c.uid))).ToArray();
                int budget = Math.Max(Player?.AvailableMana ?? 0, visible.Count(c =>
                    c.Zone == CardZone.AssetZone && c.ZoneOwnerId == _seat) + 1);
                // 对手能靠这次获胜取得公开收益时，打平也有价值。不能假设尚未展示的点数。
                bool needsAnswer = duelStakes && field.Any(c => c.ControllerId == 3 - _seat &&
                    (c.CurrentInvestigation >= 2 || c.CurrentPower >= 3));
                double Value(string uid, int points, PlayerCardData card)
                {
                    // 高点数仍有边际收益。只有抢回场面或阻止对手获得实际收益时才扩大投入。
                    double bid = Math.Min(points, 5) + 0.55 * Math.Max(0, points - 5);
                    double loss = Math.Clamp(HandValue(uid), 0, 16) * 0.16;
                    if (Reserve(uid, points)) loss += 3;
                    bool duplicate = card?.UID != null && bids.Any(b => b.uid != uid && b.card?.UID == card.UID);
                    if (card != null && !duplicate && !card.CannotBePlayedNormally && !card.PlayFromGraveyardOnly)
                    {
                        bool core = card.Cost >= 5 && (card.Power >= 2 || card.Strength >= 3 ||
                            card.Investigation + card.FirstStrikeInvestigation >= 2);
                        if (core) loss += duelStakes
                            ? (card.Cost <= budget ? 3.5 : 1.5) : (card.Cost <= budget ? 5 : 3);
                        if (duelStakes && card.Cost <= budget)
                        {
                            var actions = card.EffectDataList.Where(e => e != null).SelectMany(BotTactics.CardActions);
                            if (needsAnswer && actions.Any(a => a?.Verb == ActionVerb.Destroy)) loss += 3;
                            if (!draw && card.Investigation > 0 && card.Cost < 5) loss += 2;
                        }
                        if (!draw && card.Investigation > 0 && card.Cost <= budget &&
                            !bids.Any(b => b.uid != uid && b.card is { Investigation: > 0 } && b.card.Cost <= budget))
                            loss += 2;
                    }
                    double weight = swing ? (behind ? 3.5 : 2) : (behind ? 1.45 : 1);
                    if (duelStakes && behind && swing) weight += 0.5;
                    return bid * weight - loss * (duplicate ? 0.35 : 1);
                }
                return bids.OrderByDescending(c => Value(c.uid, c.score, c.card)).First().uid;
            }
            if (_opponent == null)
                return options.OrderByDescending(c => c.score - (Reserve(c.uid, c.score) ? 2 : 0))
                    .ThenBy(c => HandValue(c.uid)).Select(c => c.uid).FirstOrDefault();
            int enemy = _opponent.ChosenDuelStrength ?? _opponent.EstimatedDuelStrength;
            return options.OrderByDescending(c => c.score.CompareTo(enemy)).ThenBy(c => Reserve(c.uid, c.score))
                .ThenBy(c => HandValue(c.uid)).ThenByDescending(c => c.score).Select(c => c.uid).FirstOrDefault();
        }

        internal string SecretDuelReward(string archetype)
        {
            int Marks(int seat, string name) => _snapshot?.Zones?.FirstOrDefault(c => c?.ControllerId == seat
                && c.Zone == CardZone.CouncilZone)?.Counters?.TryGetValue(name, out int marks) == true ? marks : 0;
            int secret = Marks(_seat, Script.Manager.CouncilMarks.Secret);
            if (BotTactics.IsRevival(archetype) && (secret < 2 || _tactics.RevivalReady))
                return Script.Manager.SecretDuelRule.OwnSecretOption;
            var forecast = _tactics.EndHandForecast(_seat);
            var foe = _tactics.EndHandForecast(3 - _seat);
            double hidden = 0.6 + 6 * Math.Clamp(forecast.Projected - forecast.Limit, 0, 3);
            hidden += Marks(_seat, Script.Manager.CouncilMarks.Exposed) > 0 ? 4 : 0;
            hidden += secret > 0 ? archetype == "blue-dragon-feast" ? 3 : 0 : archetype switch
            {
                "blue-dragon-feast" => 12,
                "yellow-white-spells" or "purple-matriarch" or "yellow-purple-baku" => 9,
                "black-purple-criminals" => 8,
                "white-anglican" or "shoggoth-locking" or "red-monastery" => 7,
                _ => 0,
            };
            double exposed = 1.5 + (Marks(3 - _seat, Script.Manager.CouncilMarks.Secret) > 0 ? 5 : 0) +
                (foe.Current >= foe.Limit ? 3 : 0);
            return hidden >= exposed ? Script.Manager.SecretDuelRule.OwnSecretOption : Script.Manager.SecretDuelRule.ExposeOpponentOption;
        }

        internal void RevealForDiscount(ChoiceResult result)
        {
            int remaining = Cost(_request.SourceUid) ?? int.MaxValue;
            int max = _request.NumberMax > 0 ? _request.NumberMax : _request.OptionUids?.Count ?? 0;
            var eligible = (_request.OptionUids ?? new List<string>()).Select((uid, index) =>
                    (Uid: uid, Discount: _request.OptionCostDiscounts.ElementAtOrDefault(index)))
                .Where(card => card.Discount > 0).OrderByDescending(card => card.Discount).ThenBy(card => HandValue(card.Uid));
            foreach (var card in eligible.Take(max))
            {
                if (remaining <= 0) break;
                result.SelectedUids.Add(card.Uid);
                remaining -= card.Discount;
            }
            result.Confirmed = true;
        }

        internal IEnumerable<string> OrderTargets(IEnumerable<string> cards)
            => _request.CardLoss == ChoiceLossKind.Sacrifice
                ? cards.OrderByDescending(uid => Card(uid) is { Zone: CardZone.AssetZone, IsTapped: true } asset &&
                    asset.ControllerId == _seat).ThenByDescending(TargetScore)
                : cards.OrderByDescending(TargetScore);

        internal int PlayerTarget()
        {
            var players = _request.OptionPlayerIds;
            if (players == null || players.Count == 0) return -1;
            if (_request.SourceEffectId is "BQ010_3_InspectHandAndDraw" or
                "BQ010_4_OnSealedFriendlyCouncilInspectHand" or "WM090_2_InspectOrPredict")
                return players.Contains(3 - _seat) ? 3 - _seat : players[0];
            if (_request.SourceEffectId == "XQ002_1_ShuffleSelfAndGraveyardThenCurb")
            {
                int target = _tactics.WheelDecision(0).Seat;
                return players.Contains(target) ? target : players.Contains(_seat) ? _seat : players[0];
            }
            var effect = Effect;
            if (_tactics.HasMill(effect) && effect.Actions.Any(a => a?.Verb == ActionVerb.MillTopToGraveyard &&
                a.Args?.ElementAtOrDefault(1) == "目标玩家"))
                return players.OrderByDescending(seat => _tactics.MillValue(effect, seat)).First();
            var actions = effect?.Actions;
            var side = BotPlayProfile.TargetSideForActions(actions);
            if (side == BotBrain.TargetSide.Any)
            {
                if (HasVerb(actions, ActionVerb.Discard) || HasVerb(actions, ActionVerb.BribeOrSacrifice))
                    side = BotBrain.TargetSide.Enemy;
                else if (HasVerb(actions, ActionVerb.Draw)) side = BotBrain.TargetSide.Own;
            }
            return side switch
            {
                BotBrain.TargetSide.Own when players.Contains(_seat) => _seat,
                BotBrain.TargetSide.Enemy => players.FirstOrDefault(seat => seat != _seat, players[0]),
                _ => players[0],
            };
        }

        internal bool AssignCurb(ChoiceResult result)
        {
            var areas = _request.OptionUids;
            int total = _request.Amount;
            if (areas is not { Count: > 0 } || total is <= 0 or > 256 ||
                _request.OptionMaxAmounts?.Count != areas.Count) return false;
            var losses = new double[total + 1];
            var takes = new int[areas.Count, total + 1];
            for (int i = 1; i <= total; i++) losses[i] = double.PositiveInfinity;
            for (int area = 0; area < areas.Count; area++)
            {
                int cap = Math.Clamp(_request.OptionMaxAmounts[area], 0, total);
                var next = new double[total + 1];
                Array.Fill(next, double.PositiveInfinity);
                for (int take = 0; take <= cap; take++)
                {
                    double lost = _tactics.CurbLoss(areas[area], take);
                    for (int amount = take; amount <= total; amount++)
                    {
                        double value = losses[amount - take] + lost;
                        if (value >= next[amount]) continue;
                        next[amount] = value;
                        takes[area, amount] = take;
                    }
                }
                losses = next;
            }
            if (double.IsPositiveInfinity(losses[total])) return false;
            for (int area = areas.Count - 1; area >= 0; area--)
            {
                int take = takes[area, total];
                if (take <= 0) continue;
                result.SelectedUids.Insert(0, areas[area]);
                result.SelectedAmounts.Insert(0, take);
                total -= take;
            }
            return true;
        }

        private double TargetScore(string uid)
        {
            var actions = Effect?.Actions;
            var card = Card(uid);
            if (_archetype == BotTactics.RevivalStyle)
            {
                if (_tactics.RevivalEndgame && _request.SourceEffectId == "CQ010_3_PrepareStepTokenIfMostCardsInHand")
                    return _tactics.RevivalMark(uid);
                if (_tactics.RevivalEndgame && _request.SourceEffectId == BotTactics.Scavenger)
                {
                    if (card?.Zone == CardZone.Graveyard) return -_tactics.RevivalValue(card, null, BotTactics.Corpse);
                    if (card?.Zone == CardZone.AttachedZone) return card.ControllerId == _seat ? -200 : 40 + BoardValue(uid);
                }
                if (card?.Zone == CardZone.Graveyard && _request.SourceEffectId is BotTactics.Corpse or BotTactics.Expert or BotTactics.Serpent)
                    return _tactics.RevivalValue(card, Card(_request.SourceUid)?.ZoneDetailId, _request.SourceEffectId);
                if (card?.Zone == CardZone.Hand && card.ZoneOwnerId == _seat &&
                    (_request.CardLoss == ChoiceLossKind.Discard || _request.SourceEffectId is
                        "JC130_1_DrawTwoDiscardOne" or "BQ074_2_Draw3ThenDiscard1"))
                    return _tactics.RevivalDiscard(card);
            }
            if (_archetype == BotTactics.MageStyle && _request.RequestKind == ChoiceRequest.Kind.SelectTarget &&
                _request.SourceEffectId is BotTactics.MageTap or BotTactics.MageBounce)
                return _tactics.MageTarget(card, _request.SourceEffectId == BotTactics.MageBounce);
            if (_request.SourceEffectId == "TK008_1_SacrificeThreeDestroyArea")
                return _request.RequestKind == ChoiceRequest.Kind.SelectActivationCost
                    ? -_tactics.CultistSacrificeLoss(card) : _tactics.RuinPlacement(uid);
            if (_request.SourceEffectId == "WM001_4_EnterDrawThenDiscard" &&
                _tactics.StudentLoss(card) is int studentLoss) return -studentLoss - HandValue(uid);
            if (SequentialTargetScore(card) is double sequential) return sequential;
            if (_request.RequestKind == ChoiceRequest.Kind.SelectTarget && card?.Zone == CardZone.AssetZone &&
                _templateOf?.Invoke(_request.SourceUid) is { } storm &&
                storm.UID?.StartsWith("XQ050_", StringComparison.Ordinal) == true)
                return _tactics.StormAssetValue(card, storm, Math.Max(0, _costOf?.Invoke(_request.SourceUid) ?? storm.Cost));
            if (_request.FreePlayTarget && _snapshot?.AreaCards?.Any(area => area?.Uid == uid) == true)
            {
                var arriving = _templateOf?.Invoke(_request.SourceUid);
                return _tactics.Landing(uid, arriving) + _tactics.KeeperLanding(uid, arriving);
            }
            if (_request.SourceEffectId == "MSWM04_4_FreePlayOrUncover") return _tactics.MotherFreeValue(card);
            if (_request.SourceEffectId == "WM071_4_EndSearchDreamCharacter")
                return _request.RequestKind == ChoiceRequest.Kind.SelectDeckCard
                    ? Math.Max(_tactics.DreamSearchValue(card, seal: false), _tactics.DreamSearchValue(card, seal: true))
                    : _tactics.PurpleHost(card, _request.SearchPayload);
            if (_request.SourceEffectId == "XQ044_1_SearchDreamSealOnTarget" && _request.RequestKind == ChoiceRequest.Kind.SelectDeckCard)
                return _tactics.DreamSearchValue(card, seal: true);
            if (_request.SourceEffectId == "CQ033_1_SealEachPlayerPick")
                return -BoardValue(uid) + (BotTactics.IsCard(card, "XQ041") && LibraryBudget() > 1 ? 20 : 0) -
                    (BotTactics.IsCard(card, "WM066") || BotTactics.IsCard(card, "JZ064") || BotTactics.IsCard(card, "WM071") ? 22 : 0);
            if (_request.RequestKind == ChoiceRequest.Kind.SelectActivationCost &&
                (BotTactics.IsCard(Card(_request.SourceUid), "JZ042") || _request.SourceEffectId == "BH023_3_PayFourTimeChooseUpToTwo"))
                return _tactics.TimePaymentPriority(uid);
            if (_request.SourceEffectId == "MSJZ03_1_TimeMarker") return _tactics.TimeMarkerValue(uid);
            if (_request.SourceEffectId == "MSJZ03_2_PendulumPriest")
                return _request.RequestKind == ChoiceRequest.Kind.SelectZoneCard
                    ? -HandValue(uid) - (_templateOf?.Invoke(uid)?.SubCategories.Contains("灾难") == true ? 35 : 0)
                    : _tactics.PriestPlacement(uid);
            if (_archetype == "grey-white-exposure" && _request.SourceEffectId == "WM077_2_RemoveMarkerSearchToDeckTop" &&
                _request.RequestKind == ChoiceRequest.Kind.SelectDeckCard) return _tactics.ExposureSearchValue(card);
            if (_archetype == "black-purple-criminals")
            {
                if (_request.RequestKind == ChoiceRequest.Kind.SelectZoneCard &&
                    _request.SourceEffectId?.StartsWith("WM063_", StringComparison.Ordinal) == true)
                    return _tactics.CriminalDiscard(uid);
                if (_request.SourceEffectId is "BQ082_2_EnterDuelPlusTwoThenReviveIfWon" or
                    "BQ087_3_PrepStepReviveToRandomArea") return _tactics.CriminalRevival(uid);
            }
            if (_archetype == "yellow-purple-baku")
            {
                if (_request.SourceEffectId == "BQ001_2_UncoverSealStarAndDraw") return _tactics.BakuSealValue(card, fromHand: true);
                if (_request.SourceEffectId == "BQ011_1_SearchDeckSealOnCouncil" ||
                    _request.SourceEffectId == "BQ096_2_ActionTapSealTwoGraveDeal1" && _request.RequestKind == ChoiceRequest.Kind.SelectZoneCard)
                    return _tactics.BakuSealValue(card);
                if (_request.SourceEffectId == "BQ101_2_OnHostDeathUnsealCharacter" ||
                    _request.SourceEffectId == "BQ006_2_UncoverSearchDreamToArea" && _request.RequestKind == ChoiceRequest.Kind.SelectDeckCard)
                    return _tactics.BakuEntry(card);
                if (_request.SourceEffectId == "BQ070_2_EnterTransferFriendlyCouncilSeal")
                    return _tactics.BakuCouncilTransfer(card);
            }
            if (_request.PickIsSacrifice || _request.RequestKind == ChoiceRequest.Kind.SelectActivationCost)
                return card?.Zone == CardZone.Hand ? -HandValue(uid) : -BoardValue(uid);
            if (_request.SourceEffectId is "BQ108_1_EachSacrificeAttachmentAndCurb1" or "JC113_A_EnterEachPlayerSacrificesAttachment" &&
                _request.RequestKind == ChoiceRequest.Kind.SelectTarget) return _tactics.AttachmentRemovalValue(card);
            if (_request.SourceEffectId == "JC043_1_DestroyAttachmentOnCouncilOrArea" &&
                _request.RequestKind == ChoiceRequest.Kind.SelectTarget) return _tactics.AttachmentRemovalValue(card);
            if (_request.SourceEffectId == "XG033_1_TraumaDuelAndDestroy" &&
                _request.RequestKind == ChoiceRequest.Kind.SelectTarget) return _tactics.TormentVictim(uid);
            if (_request.SourceEffectId == "CQ026_3_DiscardThenDrawOnDeckCharToGrave" &&
                _request.RequestKind is ChoiceRequest.Kind.SelectHandCard or ChoiceRequest.Kind.SelectZoneCard)
                return -HandValue(uid) + Math.Max(0, _tactics.RadioDiscard(uid)) * 0.3;
            if (_request.SourceEffectId == "CQ028_PickTwo" && _request.SelectedModeIndex is int gateMode)
                return _tactics.GateTarget(gateMode, uid, _request.PriorModeCardUids);
            if (_request.SourceEffectId == "BH051_1_DuelSearchAndSeal" &&
                _request.RequestKind is ChoiceRequest.Kind.SelectTarget or ChoiceRequest.Kind.MultiTargetSlot)
                return _tactics.GiftHost(card);
            if (_request.SourceEffectId == "JZ066_3_SealAfterEnteringGraveyard")
                return _tactics.InvestigationSealValue(uid);
            if (_request.SourceEffectId == "JZ063_1_TapLocalEyes") return _tactics.EyeTap(card);
            if (_request.SourceEffectId is "JC066_1_SealTarget" or "WM080_2_QuickSealLocalDomainCharacter")
                return _tactics.SealingRemoval(_request.SourceUid, card);
            if (_request.SourceEffectId is "WM066_3a_NightmareWhenOtherSealed" or "WM066_3b_NightmareWhenSelfSealed" or
                "JZ060_1_DeathSpawnNightmare") return _tactics.NightmareLanding(uid);
            if (_archetype == BotTactics.RadioStyle)
            {
                if (_request.SourceEffectId is BotTactics.RadioCurb or BotTactics.RadioReturn && card?.Zone == CardZone.Hand)
                    return _tactics.RadioMaterial(card, _request.SourceEffectId, Player?.AvailableMana ?? 0);
                if (_request.SourceEffectId is "Keyword_传闻" or "JC100_2_SealSelfOnCharacter")
                    return _tactics.RadioCarrier(uid, Card(_request.SourceUid));
            }
            if (_request.SourceEffectId == "Keyword_传闻" && (_archetype is "rumor-radio" or "purple-matriarch" or "black-purple-criminals"))
                return _tactics.RumorHost(uid, Card(_request.SourceUid));
            if (_request.SourceEffectId == "BQ049_1_CoreCommandModes" &&
                _request.RequestKind is ChoiceRequest.Kind.SelectTarget or ChoiceRequest.Kind.MultiTargetSlot)
                return card == null ? _tactics.TentacleLanding(uid) : _tactics.CommandSacrifice(card);
            if (_request.SourceEffectId == "BQ109_1_CoreCommandModes" &&
                _request.RequestKind is ChoiceRequest.Kind.SelectTarget or ChoiceRequest.Kind.MultiTargetSlot)
                return _request.SelectedModeIndex == 0 ? _tactics.CoreMoveValue(uid) : _tactics.CommandPoint(uid, tentacle: false);
            if (_request.SourceEffectId == "BQ045_3_CoreLockAndCurb") return _tactics.CoreLockTarget(uid);
            if (_request.SourceEffectId == "BQ020_2_QuickMoveCovertAdjacentAndDraw" && _request.MovingCardUid != null)
                return _tactics.NightPatrolDestination(_request.MovingCardUid, uid);
            if (_request.MovingCardUid != null && _snapshot?.AreaCards?.Any(area => area?.Uid == uid) == true)
                return _tactics.MovementSpirit(_request.MovingCardUid, uid);
            if (_request.SourceEffectId == "CQ024_4_GainAttachmentControl" && _request.RequestKind == ChoiceRequest.Kind.SelectTarget)
                return _tactics.CarmenTarget(card) + BoardValue(uid) * 0.1;
            if (_request.SourceEffectId == "MSLC04_2_TapMonkThenMark" && _request.RequestKind == ChoiceRequest.Kind.SelectTarget)
                return _tactics.AnglicanMonk(uid);
            if (_archetype is "black-purple-criminals" or "rumor-radio" &&
                _request.SourceEffectId == "CQ032_3_SealGraveCardOnEnemyThenStealIfNightmare")
                return _request.RequestKind == ChoiceRequest.Kind.SelectZoneCard
                    ? _tactics.RigolettoSealValue(Card(_request.SourceUid), card) : _tactics.RigolettoHost(card);
            if (_archetype == "rumor-radio")
            {
                if (_request.SourceEffectId == "WM004_3_QuickDiscardReturnSelf" && _request.RequestKind == ChoiceRequest.Kind.SelectZoneCard)
                    return _tactics.RadioDiscard(uid);
            }
            if (_archetype == "blue-dragon-feast")
            {
                if (_request.SourceEffectId == "BQ036_2_ActionSacrificeAttachedForDuel" &&
                    _request.RequestKind == ChoiceRequest.Kind.SelectZoneCard) return -_tactics.PhoenixPayment(card);
                if (_request.SourceEffectId == "BQ026_2_Maneuver") return _tactics.BatDestination(_request.SourceUid, uid);
                if (_request.SourceEffectId == "BQ026_4_AttachToLocalVampire") return _tactics.BloodHost(uid, bladeGain: 0);
                if (_request.SourceEffectId == "BQ027_2_AfterSecretDuelDrinkBlood" &&
                    _request.RequestKind == ChoiceRequest.Kind.SelectTarget) return _tactics.BloodHost(uid);
            }
            if (_request.CardLoss != ChoiceLossKind.None)
            {
                bool ours = card == null || (card.Zone == CardZone.Hand ? card.ZoneOwnerId :
                    card.ControllerId > 0 ? card.ControllerId : card.ZoneOwnerId) == _seat;
                double loss = _request.CardLoss switch
                {
                    ChoiceLossKind.Discard => HandValue(uid),
                    ChoiceLossKind.Seal when card?.Zone == CardZone.Hand => HandValue(uid),
                    ChoiceLossKind.Trauma => _tactics.ChoiceTraumaLoss(card, _request.CardLossAmount),
                    _ => BoardValue(uid) + _tactics.ChoiceBoardLoss(card),
                };
                return ours ? -loss : loss;
            }
            if (_request.RequestKind == ChoiceRequest.Kind.SelectDeckCard)
            {
                if (_archetype == "shoggoth-locking" && _request.SourceEffectId is
                    "BQ043_1_SearchTaskToTop" or "BQ058_1_SearchRevealTaskToHand" or "BQ066_2_SearchAndDeployTask")
                    return _tactics.TaskSearch(card);
                if (IsCocoonSearch)
                {
                    if (_tactics.HatchSearch(card,_request.SourceUid) is int hatchValue) return hatchValue;
                    if (BotTactics.IsCard(card, "XQ041")) return 1000;
                    if (AvoidShepherd(uid)) return -1000;
                }
                bool enemyLibrary = card?.ZoneOwnerId > 0 && card.ZoneOwnerId != _seat;
                bool putsIntoPlay = actions?.Any(action => action?.Verb == ActionVerb.Search
                    && action.Args?.Count > 1 && action.Args[1] is "进场" or "暗藏进场" or "结附") == true;
                return enemyLibrary || putsIntoPlay ? BoardValue(uid) : HandValue(uid) - (SearchesToHand ? AcquisitionPenalty(uid) : 0);
            }
            if (_request.RequestKind == ChoiceRequest.Kind.SelectHandCard)
            {
                // Remove the best opposing card, or preserve useful cards when paying with our own hand.
                if (HasVerb(actions, ActionVerb.Discard))
                    return card?.ZoneOwnerId > 0 && card.ZoneOwnerId != _seat ? HandValue(uid) : -HandValue(uid);
                if (actions?.Any(action => action?.Verb == ActionVerb.Seal && action.Args?.Count > 0 && action.Args[0] == "手牌") == true)
                    return -HandValue(uid) + ((_templateOf?.Invoke(uid)?.MagicDomains?.Contains(MagicDomain.Star) == true) ? 4 : 0);
                return HandValue(uid);
            }
            if (HasVerb(actions, ActionVerb.UnsealToArea) && card?.Zone is CardZone.SealedZone or CardZone.Graveyard or CardZone.HeadquartersZone)
                return BoardValue(uid);
            var side = BotPlayProfile.TargetSideForActions(actions);
            if (side == BotBrain.TargetSide.Any && HasVerb(actions, ActionVerb.Tap)) side = BotBrain.TargetSide.Enemy;
            if (card == null) return 0;
            int controller = card.ControllerId > 0 ? card.ControllerId : card.ZoneOwnerId;
            if (side == BotBrain.TargetSide.Any)
                return card.Zone.IsGraveyardLike() || card.Zone == CardZone.SealedZone ? HandValue(uid) : 0;
            if (controller <= 0) return 0;
            return ((controller == _seat) == (side == BotBrain.TargetSide.Own) ? 1 : -1) * BoardValue(uid)
                + _tactics.RemovalSwing(uid, Effect) + _tactics.ControlGain(uid, Effect);
        }

        private double? SequentialTargetScore(ZoneCardRef card)
        {
            if (card == null || _request.RequestKind != ChoiceRequest.Kind.MultiTargetSlot ||
                Effect is not { SequentialSlots: true } effect || _request.SlotIndex < 0 ||
                _request.SlotIndex >= effect.TargetSlots.Count) return null;
            var actions = effect.Actions.Where(action => action?.TargetSlot == _request.SlotIndex + 1).ToArray();
            if (actions is not [ { Optional: false, ThenDependent: false, PauseForConfirm: false,
                RequireActualSacrifice: false } action ] || !string.IsNullOrEmpty(action.RequirePredicate)) return null;
            return action.Verb switch
            {
                ActionVerb.Destroy when card.IsAttached || card.Zone == CardZone.AttachedZone => _tactics.AttachmentRemovalValue(card),
                ActionVerb.Bounce => (card.ControllerId == _seat ? -1 : 1) * BoardValue(card.Uid),
                _ => null,
            };
        }

        internal bool SkipIndependentSlot(string uid) => _request.SlotOptional &&
            Effect is { ContinueWithoutLostTarget: true, MinChosenSlots: <= 0 } && SequentialTargetScore(Card(uid)) is < 0;

        private bool IsCocoonSearch => _archetype is "rumor-radio" or BotTactics.RadioStyle &&
            _request.RequestKind == ChoiceRequest.Kind.SelectDeckCard &&
            _request.SourceEffectId == "JZ062_2_EnterSearchPurpleNonHumanSealSelf";

        private bool AvoidShepherd(string uid) => BotTactics.IsCard(Card(uid), "WM066") &&
            !_tactics.HatchReturnsSoon(_request.SourceUid) &&
            _snapshot?.Zones?.Any(c => c?.ControllerId == _seat && c.Zone == CardZone.AreaZone && !c.IsCovert &&
                BotTactics.IsCard(c, "WM066")) != true;

        internal bool DeclineTarget(string uid) => !_request.ForceChoice &&
            (IsCocoonSearch && AvoidShepherd(uid) || _request.SourceEffectId == "MSWM04_4_FreePlayOrUncover" && TargetScore(uid) <= 0 ||
             _archetype == "yellow-purple-baku" && _request.SourceEffectId == "BQ070_2_EnterTransferFriendlyCouncilSeal" && TargetScore(uid) <= 0 ||
             _request.SourceEffectId == "DQ010_A_WinTriggerOptionalSearchAttachment" && LibraryBudget() == 0 ||
             _request.SourceEffectId == "CQ026_3_DiscardThenDrawOnDeckCharToGrave" &&
                 (_tactics.DrawBlocked(_seat) || LibraryBudget() < 1 || TargetScore(uid) < -4.5));

        internal IEnumerable<string> OrderMultiChoice(IEnumerable<string> offered, int count)
        {
            if (_request.SelectDistinctCardNames)
            {
                var names = _request.OptionUids.Zip(_request.OptionLabels).ToDictionary(pair => pair.First, pair => pair.Second);
                return OrderTargets(offered).DistinctBy(uid => names.GetValueOrDefault(uid) ?? uid).Take(count);
            }
            bool baku = _archetype == "yellow-purple-baku" && _request.SourceEffectId is
                "BQ011_1_SearchDeckSealOnCouncil" or "BQ096_2_ActionTapSealTwoGraveDeal1";
            bool acquire = SearchesToHand;
            if (!baku && !acquire)
                return OrderTargets(offered).Distinct().Take(count);
            var selected = new List<string>();
            var remaining = offered.Distinct().ToList();
            while (selected.Count < count && remaining.Count > 0)
            {
                string best = remaining.OrderByDescending(uid => baku
                    ? _tactics.BakuSealValue(Card(uid), selected.Select(Card))
                    : HandValue(uid) - AcquisitionPenalty(uid, selected)).First();
                selected.Add(best);
                remaining.Remove(best);
            }
            return selected;
        }

        internal void ChooseGiftPayloads(ChoiceResult result)
        {
            int count = Math.Max(1, _request.SelectCount);
            int budget = LibraryBudget() - count;
            var candidates = (_request.OptionUids ?? new List<string>()).Distinct().ToList();
            var host = Card(_request.SealHostUid);
            while (result.SelectedUids.Count < count && candidates.Count > 0)
            {
                string chosen = candidates.OrderBy(uid => Math.Max(0, _tactics.GiftDraws(Card(uid)) - budget))
                    .ThenByDescending(uid => _tactics.GiftPayload(Card(uid), host, budget) +
                        (_archetype == "yellow-purple-baku" ? _tactics.BakuSealValue(Card(uid), result.SelectedUids.Select(Card)) : 0)).First();
                candidates.Remove(chosen);
                result.SelectedUids.Add(chosen);
                budget -= _tactics.GiftDraws(Card(chosen));
            }
            result.SelectedUid = result.SelectedUids.FirstOrDefault();
            result.Cancelled = result.SelectedUids.Count < count;
            result.Confirmed = !result.Cancelled;
        }

        internal int Mode()
        {
            var effect = Effect;
            double Score(int option)
            {
                int index = _request.ModeOptionIndices?.ElementAtOrDefault(option) ?? option;
                if (index < 0) return 0.1;
                if (_request.SourceEffectId == "BH023_3_PayFourTimeChooseUpToTwo")
                    return _tactics.HugoMode(_request.SourceUid, index);
                if (_request.SourceEffectId == "CQ028_PickTwo" && _snapshot != null)
                    return _tactics.GateMode(index, _request.PriorModeIndices, _request.PriorModeCardUids);
                if (_request.SourceEffectId == "XQ022_2_TapOrUntapSelfBothSides" &&
                    Card(_request.SourceUid) is { } legislator)
                    return legislator.IsTapped == (index == 1) ? 10 : 0;
                if (_request.SourceEffectId == "BQ009_3_WhenSealedOnOwnCouncil") return _tactics.AnchorMode(index);
                if (_archetype == "shoggoth-locking" && _request.SourceEffectId == "BQ049_1_CoreCommandModes")
                    return _tactics.ShoggothCommandMode(index);
                if (_archetype == "shoggoth-locking" && _request.SourceEffectId == "BQ109_1_CoreCommandModes")
                    return _tactics.BasicCommandMode(index);
                var mode = effect?.ModeAt(index);
                var actions = mode?.Effect?.Actions ?? mode?.Actions;
                return effect?.Timing == EffectTiming.AreaWinTrigger ? _tactics.RegionReward(actions) : ModeScore(actions);
            }
            return BotBrain.AvailableModes(_request)
                .OrderByDescending(Score)
                .DefaultIfEmpty(-1).First();
        }

        internal bool ExecuteOptionalAction() => (ActionVerb?)_request.OptionalActionVerb switch
        {
            ActionVerb.Tap when _request.SourceEffectId == "WM067_3_QuickSealOntoIconCharacter" => _tactics.MutantTap(_request.SourceUid),
            ActionVerb.Draw or ActionVerb.DrawTo => !_tactics.DrawBlocked(_seat) && LibraryBudget() > 0,
            ActionVerb.Move when _request.MovingCardUid != null && _request.SourceEffectId is
                "BQ112_3_DrawAndOptionalMoveCore" or "BQ114_3_RenownAndOptionalMoveCore" =>
                _tactics.MoveCoreToTask(_request.MovingCardUid, _request.SourceUid),
            _ => true,
        };

        internal int MarkerPayment()
        {
            int max = _request.NumberMax > 0 ? _request.NumberMax : Math.Max(1, _request.Amount);
            var source = Card(_request.SourceUid);
            if (!BotTactics.IsCard(source, "JZ042")) return max;
            int cost = _costOf?.Invoke(source.Uid) ??
                (Script.IO.CardTemplateLookup.ResolveByUid(source.TemplateUid) as PlayerCardData)?.Cost ?? 0;
            return Math.Clamp(_tactics.DoomBeforeTime(cost) - (Player?.AvailableMana ?? 0), _request.NumberMin, max);
        }

        internal int Number()
        {
            int min = _request.NumberMin;
            int max = Math.Max(min, _request.NumberMax);
            int fallback = Math.Clamp(_request.NumberDefault, min, max);
            if (_request.CoreRestTotal > 0 && _archetype == "shoggoth-locking")
                return _tactics.CoreRenownPayment(_request.CoreRegularMana, _request.CoreRestTotal, min, max);
            if (_request.SourceEffectId == "BQ059_4_RecruitByPrintedCost" && _archetype == "grey-white-exposure")
                return _tactics.ClusterRecruit(_request.SourceUid, max, min).Cost;
            if (_request.SourceEffectId == "JC083_A_GuessTopDeckCost")
            {
                // The authoritative engine prepares the eligible hard BOT library before this window.
                int? printed = _opponent?.OwnDeck.FirstOrDefault()?.Card?.Cost;
                return printed >= min && printed <= max ? printed.Value : Math.Clamp(3, min, max);
            }
            if (_request.SourceEffectId != "XG020_2_ChoosePrintedCost" || _snapshot?.Zones == null) return fallback;

            // Use seen opposing cards and next-turn resources to pick a useful cost band for 禁令.
            int foe = _seat == 1 ? 2 : 1;
            var occupied = _snapshot.Zones.Where(card => card?.ControllerId == _seat && card.RememberedPrintedCost.HasValue
                && card.TemplateUid?.StartsWith("XG020_", StringComparison.Ordinal) == true).Select(card => card.RememberedPrintedCost.Value).ToHashSet();
            int permanentMana = _snapshot.Zones.Count(card => card?.Zone == CardZone.AssetZone && card.ZoneOwnerId == foe);
            var player = _snapshot.Players?.Find(p => p?.PlayerId == foe);
            int usable = Math.Max(permanentMana + 1, (player?.AvailableMana ?? 0) + (player?.EstablishAssetCount > 0 ? 1 : 0));
            var knownBand = _opponent?.Hand.Concat(_opponent.FaceDown)
                .Where(row => row.Cost >= 0 && row.Cost <= usable && row.Card.Cost >= min && row.Card.Cost <= max &&
                    !occupied.Contains(row.Card.Cost) && !row.Card.CannotBePlayedNormally && !row.Card.PlayFromGraveyardOnly)
                .GroupBy(row => row.Card.Cost).Select(group =>
                {
                    int spent = 0, count = 0;
                    double value = 0;
                    foreach (var row in group.OrderByDescending(row => BanThreat(row.Card)))
                    {
                        if (spent + row.Cost > usable || count >= 3) continue;
                        spent += row.Cost;
                        value += BanThreat(row.Card) / (1 + count++ * 2);
                    }
                    return (Cost: group.Key, Value: value);
                }).OrderByDescending(group => group.Value).ThenBy(group => group.Cost).Select(group => (int?)group.Cost).FirstOrDefault();
            if (knownBand.HasValue) return knownBand.Value;
            var upcoming = _opponent?.OpponentDeck.FirstOrDefault(card => card.Position == 0);
            if (upcoming?.Card.Cost is int upcomingCost && upcomingCost >= min
                && upcomingCost <= Math.Min(max, usable) && !occupied.Contains(upcomingCost))
                return upcomingCost;
            int nearby = Math.Clamp(usable, min, max);
            int unoccupied = fallback;
            for (int offset = 0; offset <= occupied.Count; offset++)
            {
                if ((long)nearby - offset >= min && !occupied.Contains(nearby - offset))
                {
                    unoccupied = nearby - offset;
                    break;
                }
                if ((long)nearby + offset <= max && !occupied.Contains(nearby + offset))
                {
                    unoccupied = nearby + offset;
                    break;
                }
            }
            return _snapshot.Zones.Where(card => card != null && !card.IsHidden && !string.IsNullOrEmpty(card.TemplateUid)
                    && (card.ControllerId == foe || card.ZoneOwnerId == foe))
                .Select(card => (Card: card, Cost: Cost(card.Uid)))
                .Where(candidate => candidate.Cost is int cost && cost >= min && cost <= Math.Min(max, usable) && !occupied.Contains(cost))
                .GroupBy(candidate => candidate.Cost.Value)
                .OrderByDescending(group => group.Sum(candidate => BoardValue(candidate.Card.Uid)))
                .ThenBy(group => Math.Abs(group.Key - usable))
                .Select(group => group.Key).DefaultIfEmpty(unoccupied).First();
        }

        private static double BanThreat(PlayerCardData card)
        {
            double value = 6 + Math.Max(0, card.Defense) + (card.Investigation + card.Power + card.Strength) * 2;
            return value + card.EffectDataList.Where(e => e != null).SelectMany(e => e.Actions).Count(a => a?.Verb is ActionVerb.Destroy or
                ActionVerb.Draw or ActionVerb.DrawTo or ActionVerb.Seal or ActionVerb.Search or ActionVerb.GrantTemporaryMana) * 5;
        }

        private double ModeScore(IEnumerable<EffectAction> actions)
        {
            if (actions == null) return 0;
            double value = 0;
            int ownDraw = 0;
            int foeDraw = 0;
            int takenFromDeck = 0;
            int topUsed = 0, bottomUsed = 0;
            bool shuffled = false;
            foreach (var action in actions)
            {
                if (action?.Verb is ActionVerb.Shuffle or ActionVerb.ShuffleIntoDeck) shuffled = true;
                if (_tactics.SearchToHandValue(action, ownDraw + takenFromDeck, shuffled) is double search)
                {
                    value += search;
                    if (action.Args?.ElementAtOrDefault(3)?.Contains("墓地", StringComparison.Ordinal) != true)
                    {
                        shuffled = true;
                        if (search > -3) takenFromDeck++;
                    }
                    continue;
                }
                if (DrawAction(action) && !action.Optional && !action.ThenDependent &&
                    string.IsNullOrEmpty(action.RequirePredicate))
                {
                    var (own, enemy) = DrawRecipients(action);
                    bool countsAsDraw = BotTactics.CountsAsDraw(action);
                    if (own && (!countsAsDraw || !_tactics.DrawBlocked(_seat)))
                    {
                        int count = Math.Min(20, DrawAmount(action, HandCount() + ownDraw));
                        bool bottom = action.Verb == ActionVerb.DrawFromBottom;
                        value += _tactics.DrawQuality(Enumerable.Range(bottom ? bottomUsed : topUsed, count),
                            Player?.AvailableMana ?? 0, bottom, shuffled);
                        if (bottom) bottomUsed += count;
                        else topUsed += count;
                        ownDraw += count;
                    }
                    if (enemy && (!countsAsDraw || !_tactics.DrawBlocked(3 - _seat)))
                        foeDraw += DrawAmount(action, OpponentHandCount() + foeDraw);
                    continue;
                }
                value += action?.Verb switch
                {
                    ActionVerb.Destroy => 7,
                    ActionVerb.DealDamage or ActionVerb.Seal or ActionVerb.Bounce => 4,
                    ActionVerb.Draw or ActionVerb.DrawTo or ActionVerb.DrawFromBottom => DrawUtility(action),
                    ActionVerb.Gain or ActionVerb.Untap => 2,
                    _ => 0,
                };
            }
            return value + (ownDraw + takenFromDeck > LibraryBudget() ? -12 : DrawUtility(ownDraw, foeDraw));
        }

        private int LibraryBudget() => _tactics.LibraryBudget();

        private int HandCount() => _snapshot?.Zones?.Count(c => c?.Zone == CardZone.Hand && c.ZoneOwnerId == _seat) ?? 0;

        private int OpponentHandCount() =>
            _snapshot?.Zones?.Count(c => c?.Zone == CardZone.Hand && c.ZoneOwnerId == 3 - _seat) ?? 3;

        private static bool DrawAction(EffectAction action) =>
            action?.Verb is ActionVerb.Draw or ActionVerb.DrawTo or ActionVerb.DrawFromBottom;

        private static (bool Own, bool Enemy) DrawRecipients(EffectAction action)
        {
            string side = action.Verb == ActionVerb.DrawFromBottom ? null : action.Args?.ElementAtOrDefault(1);
            return (side != "对手", side is "对手" or "双方" or "每位玩家");
        }

        private static int DrawAmount(EffectAction action, int handCount)
        {
            int count = Script.IO.WebSafeText.TryParseInt(action.Args?.FirstOrDefault(), out int number) ? Math.Max(0, number) : 1;
            return action.Verb == ActionVerb.DrawTo ? Math.Max(0, count - handCount) : count;
        }

        private int DrawCount(EffectData effect)
        {
            return effect?.Actions?.Where(action => DrawAction(action) && DrawRecipients(action).Own &&
                    (!BotTactics.CountsAsDraw(action) || !_tactics.DrawBlocked(_seat)))
                .Sum(action => DrawAmount(action, HandCount())) ?? 0;
        }

        private double DrawUtility(EffectAction action)
        {
            var (own, enemy) = DrawRecipients(action);
            if (BotTactics.CountsAsDraw(action))
            {
                own &= !_tactics.DrawBlocked(_seat);
                enemy &= !_tactics.DrawBlocked(3 - _seat);
                if (!own && !enemy) return -4;
            }
            return DrawUtility(own ? DrawAmount(action, HandCount()) : 0,
                enemy ? DrawAmount(action, OpponentHandCount()) : 0);
        }

        private double DrawUtility(int draw, int opponentDraw)
        {
            if (draw > LibraryBudget()) return -12;
            bool knownDeck = _snapshot?.View?.ViewerPlayerId == _seat;
            int foeLibrary = _snapshot?.Zones?.Count(c => c?.Zone == CardZone.Deck && c.ZoneOwnerId == 3 - _seat) ?? 0;
            if (knownDeck && opponentDraw > foeLibrary) return 20;
            static double Cards(int count, int held) => count + Math.Min(count, Math.Max(0, 2 - held)) * 3.0
                + Math.Min(count, Math.Max(0, 4 - held)) * 2.0 + Math.Min(count, Math.Max(0, 7 - held)) * 2.0;
            return Cards(draw, HandCount()) - Cards(opponentDraw, OpponentHandCount()) * 0.95;
        }

        private bool GivesOpponentMoreCards(EffectData effect) => effect?.Actions is { Count: > 0 } actions &&
            actions.All(DrawAction) && actions.Any(a => DrawRecipients(a).Enemy) && actions.Sum(DrawUtility) < 0;

        internal bool WantsOptionalPayment()
        {
            if (_archetype == BotTactics.RadioStyle && _request.SourceEffectId == "JC100_3_PayToWeakenSealingHost")
                return _tactics.RadioFangPay(Card(_request.SourceUid));
            var effect = Effect;
            if (effect == null) return true;
            if (effect.Timing == EffectTiming.AreaWinTrigger)
            {
                int cost = effect.OptionalPayUsesRenown ? 0 : effect.OptionalPayCost;
                int mana = Player?.AvailableMana ?? 0;
                if (mana < cost) return false;
                if (cost == 0) return _tactics.RegionReward(effect.Actions) > 0.5;
                var hand = (_snapshot?.Zones ?? new()).Where(card => card?.Zone == CardZone.Hand && card.ZoneOwnerId == _seat);
                var alternatives = _tactics.ResponseWindows(_tactics.ReactionOptions(hand, _templateOf, _costOf, _effectOf))
                    .Concat(_tactics.LaterTieWindows()).ToArray();
                int uses = Player?.RemainingTieBreaks ?? 0;
                double lost = BotTactics.PlanWindowBudget(alternatives, mana, uses, _tactics.RenownBudget).Value -
                    BotTactics.PlanWindowBudget(alternatives, mana - cost, uses, _tactics.RenownBudget).Value;
                return _tactics.RegionReward(effect.Actions, cost) > 0.5 + lost * 0.25;
            }
            if (_tactics.BlockedDrawOnly(effect)) return false;
            int draw = DrawCount(effect);
            if (draw > LibraryBudget() || GivesOpponentMoreCards(effect)) return false;
            if (!effect.OptionalPayUsesRenown && effect.OptionalPayCost > 0 &&
                effect.Actions is [ { Verb: ActionVerb.Search } search ] &&
                _tactics.SearchToHandValue(search) is <= 0) return false;
            return effect.OptionalPayUsesRenown || effect.OptionalPayCost == 0 || Player == null ||
                Player.AvailableMana >= effect.OptionalPayCost + (draw > 0 && HandCount() >= 3 ? 1 : 0);
        }

        internal void OrderTriggers(ChoiceResult result)
        {
            bool matriarch = _archetype == "purple-matriarch";
            int budget = matriarch ? _tactics.MotherLibraryAllowance() : LibraryBudget();
            int wheelBudget = _tactics.WheelRecoveryAllowance(Player?.AvailableMana ?? 0);
            var pending = Enumerable.Range(0, _request.OptionUids?.Count ?? 0).Select(index =>
            {
                string id = _request.OptionEffectIds?.ElementAtOrDefault(index);
                var effect = FindEffect(_request.OptionUids[index], id);
                bool decline = (_archetype is BotTactics.RadioStyle or "rumor-radio" or "purple-matriarch" or "black-purple-criminals") &&
                    id == "WM069_2_BlankSealedHost" &&
                    (_request.OptionSealedHostControllers?.ElementAtOrDefault(index) == _seat ||
                     Card(Card(_request.OptionUids[index])?.SealedByUid)?.ControllerId == _seat);
                if (_tactics.RevivalEndgame) decline |= _tactics.SkipRevivalTrigger(id);
                if (_archetype == BotTactics.MageStyle)
                    decline |= _tactics.DeclineMageTrigger(id, _request.OptionUids[index]);
                if ((_tactics.PlanOptions & BotPlanOptions.AnglicanScore) != 0)
                    decline |= _tactics.DelayProfessorClaim(_request.OptionUids[index], id,
                        _request.OptionDrawCounts?.ElementAtOrDefault(index) ?? 0);
                // 现身后独自在本区时，可选的本地单体袭击只会打中自己。
                // 这里只筛可放弃的触发，强制项仍由下面的 Forced 分支执行。
                if (effect is { IsStrike: true, Target: { Kind: TargetKind.Character, IsLocalZone: true },
                        Actions: [{ Verb: ActionVerb.DealDamage }] } &&
                    Card(_request.OptionUids[index]) is { Zone: CardZone.AreaZone, IsHidden: false } striker &&
                    striker.ControllerId == _seat && !string.IsNullOrEmpty(striker.ZoneDetailId) &&
                    _snapshot?.Zones?.Any(c => c?.Zone == CardZone.AreaZone && c.Uid != striker.Uid &&
                        c.ZoneDetailId == striker.ZoneDetailId && !c.IsCovert) == false)
                    decline = true;
                decline |= _archetype == "rumor-radio" && id == "CQ032_2_SecretDuelWithBonus2ForNightmare" && _tactics.AlreadySecret;
                if (id is "LC011_1_SkipCombatAfterInvestigationWon" or "XQ051_1_SkipCombatInAreaThisTurn")
                    decline |= _tactics.ShouldSkipBattle(_request.OptionUids[index]) == false;
                if (_archetype == "grey-white-exposure" && id == "WM040_3_EnterRemoveExposedThenCurb")
                    decline |= !_tactics.ClearExposure();
                if (id == "JZ066_3_SealAfterEnteringGraveyard")
                    decline |= !_tactics.HasInvestigationSealTarget;
                if (id == "JC052_1_DestroyAllOthersInArea")
                {
                    var source = Card(_request.OptionUids[index]);
                    decline |= source == null || _tactics.DistrictSweep(source.ZoneDetailId, source.Uid) <= 0;
                }
                if (_tactics.HasMill(effect) && effect.Actions.All(a => a?.Verb == ActionVerb.MillTopToGraveyard))
                    decline |= _tactics.BestMillValue(effect) < 0;
                if (id == "CQ026_3_DiscardThenDrawOnDeckCharToGrave")
                    decline |= budget < 1 || _tactics.DrawBlocked(_seat) || _snapshot?.Zones?.Any(card =>
                        card?.Zone == CardZone.Hand && card.ZoneOwnerId == _seat &&
                        HandValue(card.Uid) - Math.Max(0, _tactics.RadioDiscard(card.Uid)) * 0.3 <= 4.5) != true;
                if (_archetype == "black-purple-criminals" && id == "BQ082_2_EnterDuelPlusTwoThenReviveIfWon")
                    decline |= !_tactics.CriminalAcceptsRevivalDuel(_request.OptionUids[index]);
                if (_archetype == "yellow-purple-baku" && id == "BQ006_2_UncoverSearchDreamToArea")
                    decline |= _tactics.BakuSearchValue() <= 0;
                decline |= GivesOpponentMoreCards(effect);
                decline |= _tactics.BlockedDrawOnly(effect);
                if (effect?.Timing == EffectTiming.AreaWinTrigger)
                {
                    double value = effect.Modes?.Count > 0
                        ? effect.Modes.Max(mode => _tactics.RegionReward(mode?.Effect?.Actions ?? mode?.Actions))
                        : _tactics.RegionReward(effect.Actions);
                    decline = value <= 0.5;
                }
                int takesBySealing = matriarch ? effect?.Actions?.Count(action => action?.Verb == ActionVerb.Seal &&
                    action.Args?.FirstOrDefault() == "牌库顶") ?? 0 : 0;
                return (Index: index, Id: id, Effect: effect, Draw: DrawCount(effect) + takesBySealing, Decline: decline,
                    WheelDraw: id == "XG001_1_DrawOnSorcery",
                    Forced: _request.OptionForced?.ElementAtOrDefault(index) == true);
            }).ToArray();
            int forcedDraw = pending.Where(trigger => trigger.Forced).Sum(trigger => trigger.Draw);
            budget -= forcedDraw;
            wheelBudget -= forcedDraw;
            var triggerIds = pending.Select(trigger => trigger.Id).ToArray();
            foreach (var trigger in pending.OrderBy(trigger => _tactics.DeckTriggerOrder(trigger.Id,
                _request.OptionUids[trigger.Index], trigger.Effect, triggerIds))
                .ThenBy(trigger => ModeScore(trigger.Effect?.Actions)))
            {
                int available = trigger.WheelDraw ? Math.Max(budget, wheelBudget) : budget;
                if (!trigger.Forced && (trigger.Decline || trigger.Draw > 0 && trigger.Draw > available)) continue;
                result.SelectedIndices.Add(trigger.Index);
                if (!trigger.Forced)
                {
                    budget -= trigger.Draw;
                    wheelBudget -= trigger.Draw;
                }
            }
            // An empty order means all candidates in the protocol; explicitly decline an all-optional remainder.
            result.Cancelled = pending.Length > 0 && result.SelectedIndices.Count == 0 && !_request.ForceChoice;
        }

        private sealed class DamageTarget
        {
            public string Uid;
            public int Health;
            public int Guard;
            public bool PreventsDamage;
            public bool PreventsTrauma;
            public double Priority;
            public int Damage;
            public int Trauma;
        }

        internal void AssignDamage(ChoiceResult result)
        {
            if (_request.OptionUids == null || _request.Amount <= 0) return;
            int remaining = _request.Amount;
            int convertible = Math.Max(0, _request.TraumaCapacity);
            var targets = _request.OptionUids.Select((uid, index) => (uid, index)).Where(pair => !string.IsNullOrEmpty(pair.uid))
                .DistinctBy(pair => pair.uid).Select(pair => DamageCandidate(pair.uid, pair.index))
                .OrderByDescending(target => target.Priority).ToArray();
            if (targets.Length == 0) return;

            foreach (var target in targets)
            {
                target.Damage = Math.Min(target.Guard, remaining);
                remaining -= target.Damage;
            }
            bool guardMet = targets.All(target => target.Damage >= target.Guard);
            foreach (var target in targets)
            {
                int need = Math.Max(0, target.Health - (target.PreventsDamage ? 0 : target.Damage));
                if (need == 0 || need > remaining) continue;
                if (target.PreventsDamage || (!guardMet && target.Guard == 0))
                {
                    if (target.PreventsTrauma || need > convertible) continue;
                    target.Trauma = need;
                    convertible -= need;
                }
                else target.Damage += need;
                remaining -= need;
            }

            // Put residual points on a target that can still be hurt, including durable trauma on survivors.
            foreach (var target in targets)
            {
                if (target.PreventsTrauma) continue;
                int effective = target.Trauma + (target.PreventsDamage ? 0 : target.Damage);
                if (effective >= target.Health) continue;
                int trauma = Math.Min(Math.Min(remaining, convertible), target.Health - effective);
                target.Trauma += trauma;
                convertible -= trauma;
                remaining -= trauma;
            }
            var sink = targets.FirstOrDefault(target => (guardMet || target.Guard > 0) && !target.PreventsDamage
                && target.Damage + target.Trauma < target.Health)
                ?? targets.FirstOrDefault(target => (guardMet || target.Guard > 0) && !target.PreventsDamage)
                ?? targets.First(target => guardMet || target.Guard > 0);
            sink.Damage += remaining;

            foreach (var target in targets)
            {
                if (target.Damage + target.Trauma == 0) continue;
                result.SelectedUids.Add(target.Uid);
                result.SelectedAmounts.Add(target.Damage);
                if (_request.TraumaCapacity > 0) result.SelectedTraumaAmounts.Add(target.Trauma);
            }
        }

        private DamageTarget DamageCandidate(string uid, int index)
        {
            var card = Card(uid);
            int health = Math.Max(1, (card?.CurrentDefense ?? 1) - (card?.Damage ?? 0));
            bool preventsDamage = _tactics.PreventsDamage(card, _templateOf?.Invoke(uid));
            bool preventsTrauma = _tactics.PreventsTrauma(card, _templateOf);
            return new DamageTarget
            {
                Uid = uid,
                Health = health,
                Guard = Math.Max(0, _request.GuardAmounts?.ElementAtOrDefault(index) ?? 0),
                PreventsDamage = preventsDamage,
                PreventsTrauma = preventsTrauma,
                Priority = preventsDamage && (preventsTrauma || _request.TraumaCapacity < health) ? 0 : BoardValue(uid) / health,
            };
        }

        private static bool HasVerb(IEnumerable<EffectAction> actions, ActionVerb verb)
            => actions?.Any(action => action?.Verb == verb) == true;
    }
}
