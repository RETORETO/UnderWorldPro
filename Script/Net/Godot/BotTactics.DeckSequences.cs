using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        // The result is the push order. A higher rank resolves earlier in the LIFO stack.
        internal int DeckTriggerOrder(string id, string sourceUid, EffectData effect, IReadOnlyList<string> batch)
        {
            if (id == null || batch.Count < 2) return 0;
            bool Includes(string key) => batch.Contains(key);
            if (_archetype == MageStyle && id == MageTap && Includes(MageBounce)) return 3;
            bool Action(ActionVerb verb) => effect?.Actions?.Any(a => a?.Verb == verb) == true;
            if (_archetype is "black-purple-criminals" or "rumor-radio" or RadioStyle)
            {
                const string murder = "CQ031_2_DestroyLowestCost";
                const string revive = "CQ031_3_PutIntoPlayFromGraveOnDuelWon";
                const string cache = "CQ032_3_SealGraveCardOnEnemyThenStealIfNightmare";
                if (id == cache && (Includes(murder) || Includes(revive)))
                {
                    var pair = RigolettoPair();
                    return pair.Payload != null && !IsCard(pair.Payload, "CQ031") ? 3 : Includes(revive) ? -2 : 0;
                }
                if (Includes(murder))
                {
                    if (id == murder) return -3;
                    if (Action(ActionVerb.Discard) || id == "CQ026_3_DiscardThenDrawOnDeckCharToGrave") return 2;
                }
                if (Includes(cache) && id == revive) return 1;
                if (_archetype is "rumor-radio" or RadioStyle && id is "WM066_3a_NightmareWhenOtherSealed" or "WM066_3b_NightmareWhenSelfSealed")
                    return 2;
            }

            return _archetype switch
            {
                "white-anglican" when Action(ActionVerb.PlaceToken) &&
                    ProjectedClaimant(Find(sourceUid)?.ZoneDetailId) == 0 => 1,
                "green-black-renown" when Action(ActionVerb.Move) && Action(ActionVerb.Untap) => 2,
                "yellow-white-spells" when id == "XG001_1_DrawOnSorcery" &&
                    batch.Any(other => other?.StartsWith("XQ002_", StringComparison.Ordinal) == true) => -2,
                "blue-dragon-feast" when Action(ActionVerb.DrinkBlood) && batch.Contains("CQ031_2_DestroyLowestCost") => 2,
                "shoggoth-locking" when id == "TK011_4_WinAreaGainRenown" => 2,
                "red-monastery" when Action(ActionVerb.DestroyArea) => 2,
                "purple-matriarch" when id == "WM069_2_BlankSealedHost" &&
                    batch.Any(other => other?.StartsWith("WM066_3", StringComparison.Ordinal) == true) => 2,
                "yellow-purple-baku" when id == "BQ005_2_UntapOnFriendlyCouncilSealed" => 2,
                "grey-white-exposure" when id == "WM040_3_EnterRemoveExposedThenCurb" => 2,
                _ => 0,
            };
        }

        private (ZoneCardRef Payload, double Score) RigolettoPair(ZoneCardRef host = null)
        {
            if (_snapshot.GraveyardLocked) return default;
            var hosts = host != null ? new[] { host } : _cards.Where(card => Character(card) &&
                card.ControllerId != _seat && !card.HasGuard).ToArray();
            return hosts.SelectMany(candidate => Grave(_seat).Select(payload =>
                (Payload: payload, Score: RigolettoSealValue(candidate, payload))))
                .Where(pair => pair.Score > 0).OrderByDescending(pair => pair.Score).FirstOrDefault();
        }

        internal double RigolettoHost(ZoneCardRef host) => RigolettoPair(host).Score;

        internal double RigolettoSealValue(ZoneCardRef host, ZoneCardRef payload)
        {
            if (host == null || payload == null || host.ControllerId != 3 - _seat || host.HasGuard ||
                Template(payload) is not { } template) return -100;
            bool nightmare = template.SubCategories.Contains("梦魇");
            double swing = nightmare ? TraumaBoardValue(host) + Math.Max(0, EntryContestSwing(host.ZoneDetailId, host, null)) : 0;
            bool recovering = ProjectedStack.Cards.GetValueOrDefault(host.Uid)?.Departure != null ||
                _stack.Any(entry => LowestCostDestructionVictims(entry).Select(card => card.Uid).SequenceEqual(new[] { host.Uid }));
            double reserve = IsCard(payload, "CQ031") ? 18 + (Grave(_seat).Count(card => IsCard(card, "CQ031")) == 1 ? 9 : 0)
                : Math.Max(0, CriminalRevival(payload.Uid)) * 0.3;
            double cache = recovering && !IsCard(payload, "CQ031") ? Math.Max(0, template.Cost) + 6 : 0;
            return swing + cache - reserve;
        }

        internal int CoreRenownPayment(int ordinary, int rest, int minimum, int maximum)
        {
            int mana = _player?.AvailableMana ?? 0;
            int defaultPayment = minimum;
            double best = double.NegativeInfinity;
            int enemy = 3 - _seat;
            var hand = _cards.Where(card => card.Zone == CardZone.Hand && card.ZoneOwnerId == _seat).ToArray();
            var options = ResponseWindows(ReactionOptions(hand, uid => Template(Find(uid)), null))
                .Concat(LaterTieWindows()).ToList();
            foreach (var held in hand)
            {
                if (Template(held) is not { } card || !card.SubCategories.Contains("命令") ||
                    card.Cost <= 0 || !MeetsLoyalty(card)) continue;
                double score = IsCard(held, "BQ109") && (_snapshot.AreaCards ?? new()).Any(area =>
                    area?.Uid != null && CommandPoint(area.Uid, tentacle: false) > 50) ? 32 :
                    IsCard(held, "BQ049") && _cards.Any(role => Character(role) && role.ControllerId == enemy &&
                        !role.HasGuard && role.Counters?.GetValueOrDefault(GameMarkers.Lock) > 0) ? 18 :
                    IsCard(held, "BQ064") && Runaway >= 2 ? 25 : 0;
                if (score > 0) options.Add(new WindowSpend(held.Uid, "own:command", card.Cost, score));
            }
            for (int renown = minimum; renown <= maximum; renown++)
            {
                int left = mana - ordinary - rest + renown;
                if (left < 0) continue;
                double value = PlanWindowBudget(options, left, _player?.RemainingTieBreaks ?? 0).Value -
                    renown * 2 - (Renown > 0 && Renown == renown ? 4 : 0);
                if (value <= best) continue;
                best = value;
                defaultPayment = renown;
            }
            return defaultPayment;
        }

        internal double CultistRuinAbility()
        {
            var candidates = _cards.Where(card => card.ControllerId == _seat && Character(card) &&
                (Template(card)?.SubCategories.Contains("邪教徒") == true || card.SubCategories?.Contains("邪教徒") == true))
                .Select(CultistSacrificeLoss).OrderBy(loss => loss).Take(3).ToArray();
            if (candidates.Length < 3) return 0;
            double best = (_snapshot.AreaCards ?? new()).Where(area => area?.Uid != null && DestructionMarks(area.Uid) == 0)
                .Select(area => RuinPlacement(area.Uid) + (ProjectedClaimant(area.Uid) == 0
                    ? DoomDiscountFollowUp(null, _player?.AvailableMana ?? 0) : 0)).DefaultIfEmpty(0).Max();
            double gain = best - candidates.Sum();
            return gain > 3 ? 35 + gain : 0;
        }
    }
}
