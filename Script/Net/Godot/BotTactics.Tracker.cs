using System;
using System.Linq;
using Script.Enums;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal const string NightThroneV2 = "blue-black-throne-v2";
        internal const string NightPressure = "blue-black-throne-pressure";
        internal const string ThroneLane = "blue-black-throne-lane";
        internal const string ThroneTiming = "blue-black-throne-timing";
        internal const string ThroneStreet = "blue-black-throne-street";
        internal const string ThroneBoth = "blue-black-throne-both";
        internal const string TimingLane = "blue-black-throne-timing-lane";
        internal const string StreetLane = "blue-black-throne-street-lane";
        internal bool ProjectLane => _poolVersion is TimingLane or StreetLane;
        internal static bool IsMixedThrone(string version) => version is NightThrone or NightThroneV2 or
            NightPressure or ThroneLane or ThroneTiming or ThroneBoth or ThroneStreet or TimingLane or StreetLane;
        internal bool ThronePlanning => _poolVersion != NightThrone && IsMixedThrone(_poolVersion);
        internal bool SeparateLane => ProjectLane || _poolVersion is ThroneLane or ThroneBoth;
        internal bool SeparateTiming => ProjectLane || _poolVersion is ThroneTiming or ThroneBoth or ThroneStreet;
        internal bool StreetTrial => _poolVersion is ThroneStreet or StreetLane;

        private ZoneCardRef[] LocalVictims(string area) => _field[area]
            .Where(x => x.ControllerId == 3-_seat && Character(x)).ToArray();

        private int RevealPrice(ZoneCardRef c) =>
            _snapshot.View?.BasicPaidRevealQuotes?.TryGetValue(c.Uid, out var price) == true
                ? price : Template(c)?.Cost ?? 99;

        private bool TrackerReady(string area, int spend) => EnemyHand <= 3 && StagedBodies().Any(c =>
            IsCard(c, "JZ024") && c.ZoneDetailId == area && MeetsLoyalty(Template(c)) &&
            RevealPrice(c) <= _player.AvailableMana - Math.Max(spend, _player.TemporaryMana) + ExtraRevealMana);

        private int VictimValue(ZoneCardRef c) => (Template(c)?.Cost ?? 0) * 5 +
            (c.IsTapped ? 0 : Stat(c, CombatType.Investigation) * 20 + Stat(c, CombatType.Power) * 9);

        internal int CovertLane(ZoneCardRef card, string area)
        {
            int score = FinishSwing(area, 1) - SpreadCost(card, area);
            if (_poolVersion == NightPressure && Template(card)?.CategoryFlag.HasFlag(CardCategory.Character) == true)
                score += CovertPressure(area);
            if (StreetTrial && score < 150)
            {
                if (IsCard(card, "JC084")) return BotArchetypePolicy.Hold;
                if ((Ambusher(card) || IsCard(card, "JZ027")) && _cards.Any(x =>
                    x.Zone == CardZone.Hand && x.ZoneOwnerId == _seat && IsCard(x, "JC084"))) score += 22;
            }
            if (!IsCard(card, "JZ024")) return score;
            var victims = LocalVictims(area);
            if (victims.Length == 0) return score;
            return score + (EnemyHand <= 3 ? Math.Min(70, victims.Min(VictimValue)) : 0);
        }

        // Rank positive, legal reveal offers only. A lone body keeps its usual play window.
        internal int RevealOrder(ZoneCardRef c)
        {
            if (c == null || HasPendingEnemyTarget(c.Uid)) return 1000;
            var body = Template(c);
            int cost = RevealPrice(c);
            if (body == null || cost > _player.AvailableMana) return int.MinValue;
            string area = c.ZoneDetailId;
            bool tracker = IsCard(c, "JZ024"), strike = StrikeBody(c);
            var foes = LocalVictims(area);
            bool sacrifice = tracker && EnemyHand <= 3 && foes.Length > 0;
            bool hit = strike && HasVictim(area);
            int power = body.Power - Stat(c, CombatType.Power);
            if (sacrifice) power += foes.Min(x => x.IsTapped ? 0 : Stat(x, CombatType.Power));
            int finish = FinishSwing(area, power, IsCard(c, "JZ022") && EnemyHand <= 3 ? 1 : 0);
            if (finish != 0) return finish > 0 ? 900 : -900;
            int eyes = PrintedStat(body, CombatType.Investigation, _snapshot.FirstPlayerId == _seat);
            if (BatEye(c) && _snapshot.FirstPlayerId == _seat) eyes = Math.Max(1, eyes);
            int board = (c.IsTapped ? 0 : InvestigationGain(area, eyes)) - CovertPointCost(c);
            if (!c.IsTapped && FoeBlades(area) >= 0 &&
                WinsWithBody(area, body, CombatType.Strength, _player.AvailableMana - cost)) board += 12;
            // Prefer a directed lethal strike over letting the opponent sacrifice a spare.
            if (hit) return 360 + board - cost;
            if (sacrifice) return 275 + board - cost;
            if (!strike && !tracker) return 90 + board - cost;
            // Against a large hand the tracker is an investigator. Keep the bat's strike in reserve.
            if (tracker && EnemyHand > 3 && Pending(area, CombatType.Investigation) && board >= 23) board += 18;
            return board - cost;
        }

        internal int RevealOutlook(ZoneCardRef c)
        {
            if (!ThronePlanning || c.IsTapped || Ambusher(c)) return 0;
            var body = Template(c);
            if (body == null) return 0;
            string area = c.ZoneDetailId;
            int marker = IsCard(c, "JZ022") && EnemyHand <= 3 ? 1 : 0;
            return FinishSwing(area, body.Power - Stat(c, CombatType.Power), marker) +
                InvestigationGain(area, PrintedStat(body, CombatType.Investigation, _snapshot.FirstPlayerId == _seat));
        }

        private bool OpenTracker(ZoneCardRef card)
        {
            string area = card.ZoneDetailId;
            var next = NextAt(area);
            if (!RampThreat && next is not (CombatType.Investigation or CombatType.Strength or CombatType.Power)) return false;
            var foes = LocalVictims(area);
            bool removes = EnemyHand <= 3 && foes.Length > 0;
            var body = Template(card);
            if (body == null) return false;
            int change = body.Power - Stat(card, CombatType.Power);
            if (removes) change += foes.Min(x => x.IsTapped ? 0 : Stat(x, CombatType.Power));
            int finish = FinishSwing(area, change);
            if (finish != 0) return finish > 0;
            if (next == CombatType.Power) return false;
            // With two bodies, a funded strike can leave only the premium sacrifice.
            return !(removes && foes.Length == 2 &&
                foes.Any(x => RemainingDefense(x) == 1 && StrikeReady(x, RevealPrice(card))) &&
                foes.Max(VictimValue) - foes.Min(VictimValue) >= 15);
        }

        private int PrepareSacrifice(ZoneCardRef target, int price)
        {
            var area = target.ZoneDetailId;
            if (!TrackerReady(area, price)) return 0;
            var foes = LocalVictims(area);
            if (foes.Length != 2) return 0;
            int delta = VictimValue(foes.First(x => x.Uid != target.Uid)) - VictimValue(target);
            return delta >= 15 ? 94 : 0;
        }

        private int FlippedEyes(ZoneCardRef c, string area)
        {
            bool first = _snapshot.FirstPlayerId == _seat;
            int printed = PrintedStat(Template(c), CombatType.Investigation, first);
            if (BatEye(c) || first && IsCard(c, "JC084") && Marks(area).Enemy > 0) return printed + 1;
            return printed;
        }

        private bool EnablesPath(ZoneCardRef c, string area)
        {
            if (!OwnPath || !Pending(area, CombatType.Strength)) return false;
            bool active = _field[area].Any(x => x.ControllerId == _seat && Character(x) &&
                !x.IsTapped && (Vampire(x) || BatEye(x)));
            if (!active && !BatEye(c) && Template(c)?.SubCategories.Contains("吸血鬼") != true) return false;
            int gap = FoeBlades(area);
            int blades = PrintedStat(Template(c), CombatType.Strength, _snapshot.FirstPlayerId == _seat);
            return (!active || gap >= 0) && gap < blades;
        }

        // Compare outcomes before adding positional preferences. The defender chooses a sacrifice.
        internal (int Finish, int Eye, int Kill, int Hit, int Battle) RevealLaneRank(ZoneCardRef c, string area, int left)
        {
            if (!ProjectLane || c == null || area == null || !Ambusher(c) || Template(c) is not { } body ||
                body.Cost > left + ExtraRevealMana || !MeetsLoyalty(body)) return default;
            var foes = LocalVictims(area);
            bool sacrifice = IsCard(c, "JZ024") && EnemyHand <= 3;
            int eyes = FlippedEyes(c, area);
            int blades = PrintedStat(body, CombatType.Strength, _snapshot.FirstPlayerId == _seat);
            // A funded district action may tap our only eye before the contest.
            bool cover = eyes > 0 && Pending(area, CombatType.Investigation) && CanDrawInCombat &&
                Total(area, _seat, CombatType.Investigation) > 0 &&
                _field[area].Count(x => x.ControllerId == _seat && Character(x) && !x.IsTapped) == 1 &&
                _snapshot.View?.AreaAbilities?.Any(a => a?.Activatable == true && a.AreaUid == area &&
                    a.TapAreaCharacterCost && AreaAbilityCost(area, a.EffectId) <= Math.Min(left, left + ExtraRevealMana - body.Cost)) == true;
            (int, int, int, int, int) Outcome(ZoneCardRef target)
            {
                bool hit = target != null && (sacrifice || !PreventsDamage(target));
                bool kill = hit && (sacrifice || RemainingDefense(target) == 1);
                int Lost(CombatType type) => kill && !target.IsTapped ? Stat(target, type) : 0;
                int margin = blades - FoeBlades(area) + Lost(CombatType.Strength);
                bool battle = margin > 0 && Pending(area, CombatType.Strength) &&
                    foes.Any(x => !(kill && x == target) && !PreventsDamage(x) && !HasBattleImmunity(x) &&
                        RemainingDefense(x) <= margin + (hit && x == target ? 1 : 0));
                int eye = InvestigationGain(area, eyes + Lost(CombatType.Investigation));
                if (cover && eye == 0 && eyes + Lost(CombatType.Investigation) > Total(area, 3-_seat, CombatType.Investigation))
                    eye = 36;
                // A mobile target can leave before the planned reveal.
                return (FinishSwing(area, 1), eye, kill ? (Mobile(target) ? 1 : 2) : 0,
                    hit ? 1 : 0, battle ? 1 : 0);
            }
            if (foes.Length == 0) return Outcome(null);
            if (sacrifice) return foes.Select(Outcome).Min();
            // Predict the target the strike chooser actually takes, not a hypothetical second kill.
            return Outcome(StrikeBody(c) ? foes.Where(x => !PreventsDamage(x))
                .OrderByDescending(StrikePriority).FirstOrDefault() : null);
        }

        internal int InvestigationLane(ZoneCardRef c, string area, int left)
        {
            if (c == null || area == null || !SeparateLane || ProjectLane) return 0;
            int pressure = CovertPressure(area);
            // A location bonus cannot create a new deploy action. Only count a funded flip.
            var body = Template(c);
            if (body == null || body.Cost > left + ExtraRevealMana || !MeetsLoyalty(body))
                return pressure / 2;
            int eye = InvestigationGain(area, FlippedEyes(c, area));
            if (eye > 0) return 55 + eye;
            if (StrikeBody(c) && HasVictim(area) || IsCard(c, "JZ024") && EnemyHand <= 3 &&
                LocalVictims(area).Length != 0) return 44;
            if (EnablesPath(c, area)) return 32;
            return pressure / 2;
        }

        internal int RevealWindowValue(ZoneCardRef c, int price)
        {
            if (!SeparateTiming || c.IsTapped || _stack.Length != 0 || RampThreat) return 0;
            string area = c.ZoneDetailId;
            var next = NextAt(area);
            bool kill = StrikeBody(c) && HasVictim(area) || IsCard(c, "JZ024") &&
                EnemyHand <= 3 && LocalVictims(area).Length > 0;
            int eye = InvestigationGain(area, FlippedEyes(c, area));
            if (next == CombatType.Investigation && eye > 0) return 70 + eye;
            if (kill) return 0;
            // A non-drawing flip in an earlier district can consume the only funded investigation.
            if (eye == 0 && price > _player.TemporaryMana && StagedBodies().Any(x => x.Uid != c.Uid &&
                !x.IsTapped && MeetsLoyalty(Template(x)) && RevealPrice(x) <= _player.AvailableMana + ExtraRevealMana &&
                RevealPrice(x) > _player.AvailableMana - price + ExtraRevealMana &&
                InvestigationGain(x.ZoneDetailId, FlippedEyes(x, x.ZoneDetailId)) > 0))
                return -175;
            bool path = EnablesPath(c, area);
            if (path && next == CombatType.Strength) return EnemyHand > 0 ? 56 : 20;
            if (eye > 0 || path || IsCard(c, "JZ022") && EnemyHand <= 3) return 0;
            if (Pending(area, CombatType.Power) && !c.CovertPowerSuppressed &&
                Template(c)?.Power == 0 && FoeBlades(area) > 0 &&
                WinsWithBody(area, Template(c), CombatType.Strength, _player.AvailableMana - price)) return 0;
            if (Pending(area, CombatType.Power) && !c.CovertPowerSuppressed && Template(c)?.Power == 0 &&
                Total(area, _seat, CombatType.Power) == Total(area, 3-_seat, CombatType.Power) + 1)
                return -18;
            return 0;
        }

        internal int StreetLanding(string area)
        {
            if (area == null) return 0;
            bool marked = Marks(area).Enemy > 0;
            bool ambush = _field[area].Any(x => x.ControllerId == 3-_seat && x.IsCovert);
            int gap = FoeBlades(area);
            bool kill = gap == 0 && Pending(area, CombatType.Strength) &&
                LocalVictims(area).Any(x => Template(x)?.Cost <= 2 && RemainingDefense(x) == 1 &&
                    !PreventsDamage(x) && !HasBattleImmunity(x));
            int value = kill ? 72 : 0;
            if (marked && _snapshot.FirstPlayerId == _seat) value += InvestigationGain(area, 1) * 2;
            if (gap <= 0 && Pending(area, CombatType.Power))
            {
                if (StreetOpening(area)) value += 95;
                else if (marked || ambush) value += marked ? 35 : 23;
            }
            if (gap >= 2 && !kill) value -= 40;
            return value;
        }

        private int LanePlay(ZoneCardRef c, string area)
        {
            var t = Template(c);
            if (area == null || t == null) return 0;
            int eye = PrintedStat(t, CombatType.Investigation, _snapshot.FirstPlayerId == _seat);
            if (BatEye(c) && _snapshot.FirstPlayerId == _seat) eye = Math.Max(1, eye);
            int marker = IsCard(c, "JZ022") && EnemyHand <= 3 ? 1 : 0;
            return InvestigationGain(area, eye) - SpreadCost(c, area) + FinishSwing(area, t.Power, marker);
        }
    }
}

