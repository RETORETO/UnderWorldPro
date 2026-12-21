using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.IO;
using static CombatManager;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        private static bool DrawVerb(EffectAction action) =>
            action?.Verb is ActionVerb.Draw or ActionVerb.DrawTo or ActionVerb.DrawFromBottom;

        internal static bool CountsAsDraw(EffectAction action) => DrawVerb(action) &&
            (action.Verb != ActionVerb.DrawFromBottom || action.Args?.Contains("不计抓牌") != true);

        internal bool DrawBlocked(int seat) => _snapshot?.Players?.Find(p => p?.PlayerId == seat)?.DrawEffectsBlocked == true;

        internal bool BlockedDrawOnly(EffectData effect)
        {
            if (effect == null) return false;
            if (effect.Modes?.Count is not > 0) return BlockedDrawOnly(effect.Actions, effect.Target);
            return effect.Modes.All(mode => mode != null && (mode.Effect != null ? BlockedDrawOnly(mode.Effect) :
                BlockedDrawOnly(mode.Actions, mode.Target ?? effect.Target)));
        }

        private bool BlockedDrawOnly(ICollection<EffectAction> actions, TargetSpec target) => actions is { Count: > 0 } &&
            actions.All(action =>
            {
                if (!CountsAsDraw(action)) return false;
                string side = action.Verb == ActionVerb.DrawFromBottom ? null : action.Args?.ElementAtOrDefault(1);
                return side switch
                {
                    "对手" => DrawBlocked(3 - _seat),
                    "目标玩家" when target?.Restrictions?.Contains(TargetRestriction.Friendly) == true => DrawBlocked(_seat),
                    "目标玩家" when target?.Restrictions?.Contains(TargetRestriction.Enemy) == true => DrawBlocked(3 - _seat),
                    "双方" or "每位玩家" or "目标玩家" => DrawBlocked(_seat) && DrawBlocked(3 - _seat),
                    _ => DrawBlocked(_seat),
                };
            });

        private static bool ActiveFieldCard(ZoneCardRef card) => !card.IsHidden && !card.IsCovert &&
            !card.PrintedEffectsSuppressed && card.Zone is CardZone.AreaZone or CardZone.AttachedZone;

        private static int RefillStrength(PlayerCardData card, bool ignoreDraws) =>
            Math.Min(3, card?.EffectDataList?.Where(e => e?.Timing is
                EffectTiming.CharacterActivated or EffectTiming.CouncilActivated or EffectTiming.OnAttached or
                EffectTiming.OnTurnStarted or EffectTiming.OnTurnEnded or EffectTiming.ContinuousDirect or EffectTiming.OnCardPlayed)
                .Sum(e => e.Actions?.Count(a => !ignoreDraws && CountsAsDraw(a) &&
                    (a.Verb == ActionVerb.DrawFromBottom || a.Args?.ElementAtOrDefault(1) != "对手") ||
                    a?.Verb == ActionVerb.DrawFromBottom && !CountsAsDraw(a) ||
                    a?.Verb == ActionVerb.Search && a.Args?.ElementAtOrDefault(1) is "手牌" or "加入手牌") ?? 0) ?? 0);

        internal double RefillInvestmentPenalty(PlayerCardData card)
        {
            bool blocked = DrawBlocked(_seat);
            int available = RefillStrength(card, blocked);
            if (available == 0) return 0;
            int existing = _cards.Where(c => c.ControllerId == _seat && ActiveFieldCard(c))
                .Sum(c => RefillStrength(Template(c), blocked));
            int hand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat);
            int projectedHand = Math.Max(0, hand - 1);
            foreach (var entry in _stack.Reverse())
            {
                int draws = _seat == 1 ? entry.P1PendingDraw : entry.P2PendingDraw;
                int takes = _seat == 1 ? entry.P1PendingTake : entry.P2PendingTake;
                int discards = _seat == 1 ? entry.P1PendingDiscard : entry.P2PendingDiscard;
                if (_player?.EnemyEffectDiscardBlocked == true && IsEnemy(entry)) discards = 0;
                projectedHand = Math.Max(0, projectedHand + (blocked ? 0 : draws) + takes - discards);
            }
            double stocked = Math.Clamp((projectedHand + Math.Min(2, existing) - Math.Max(3, (_player?.HandLimit ?? 7) - 2)) / 3.0, 0, 1);
            return Math.Min(24, stocked * (5 + Math.Min(2, existing) * 5) * Math.Min(1.5, available) +
                (LibraryBudget() <= 1 ? 8 : 0));
        }

        internal double Flicker(string targetUid, int cost, bool ownStep)
        {
            var target = Find(targetUid);
            if (target == null || target.ControllerId != _seat || !Character(target)) return 0;
            bool threatened = PendingLethalTargeting(target);
            if (!threatened && (!ownStep || _stack.Length != 0)) return 0;
            if (_stack.Any(e => !IsEnemy(e) && AimsAt(e, targetUid) &&
                CardTemplateLookup.ResolveByUid(e.SourceTemplateUid) is PlayerCardData pending &&
                CastEffect(pending)?.Actions?.Any(a => a?.Verb == ActionVerb.Flicker) == true)) return 0;

            double gain = Math.Max(0, target.Damage) * 3 + Math.Max(0, target.Trauma) * 4;
            var template = Template(target);
            int printed = (template?.Investigation ?? 0) + (template?.Strength ?? 0) + (template?.Power ?? 0);
            int current = target.CurrentInvestigation + target.CurrentStrength + target.CurrentPower;
            gain -= Math.Max(0, current - printed) * 3;
            gain -= (target.Counters?.GetValueOrDefault(GameMarkers.Shield) ?? 0) * 3;
            gain -= (target.Counters?.GetValueOrDefault(GameMarkers.Time) ?? 0) * 2;
            if (target.HasDamageShield) gain -= 5;
            gain += FollowingAttachments(new[] { targetUid }).Sum(card => AttachmentDepartureValue(card, throughHost: true));

            int hand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat);
            var held = _cards.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && c.TemplateUid != null)
                .GroupBy(c => c.TemplateUid).ToDictionary(c => c.Key, c => c.Count());
            int remaining = (_player?.AvailableMana ?? 0) - cost;
            foreach (var seal in _cards.Where(c => c.Zone == CardZone.SealedZone && c.SealedByUid == targetUid && c.OwnerId > 0))
            {
                if (seal.OwnerId != _seat) { gain -= 5; continue; }
                double value = hand++ < (_player?.HandLimit ?? 7) ? 5 : 1;
                if (Template(seal) is { } payload && payload.Cost >= 0 && payload.Cost <= remaining && MeetsLoyalty(payload) &&
                    !payload.CannotBePlayedNormally && !payload.PlayFromGraveyardOnly) value += 3;
                if (seal.TemplateUid != null)
                {
                    value -= held.GetValueOrDefault(seal.TemplateUid) * 2;
                    held[seal.TemplateUid] = held.GetValueOrDefault(seal.TemplateUid) + 1;
                }
                gain += Math.Max(0, value);
            }
            gain += EntryTactics(template, target.ZoneDetailId);
            if (LibraryBudget() > 1 && template?.EffectDataList?.Any(e =>
                e?.Timing is EffectTiming.EnterTrigger or EffectTiming.UncoverTrigger && e.Actions?.Any(a =>
                    !DrawBlocked(_seat) && CountsAsDraw(a) || a?.Verb == ActionVerb.Search && OwnLibraryTemplates()?.Any(payload =>
                        Script.Manager.DeckSearchFilter.Matches(a.Args?.FirstOrDefault(), new Script.Game.Entities.CardInstance(payload, ""))) != false) == true) == true)
                gain += 8;
            double net = gain - 3 - cost * 2.5;
            return threatened ? Math.Max(0, 65 + net) : net > 1 ? 30 + net * 3 : 0;
        }

        internal bool HoldSilverFlicker(string sourceUid, int spendable, Func<string, int?> quote)
        {
            if (_archetype != "yellow-white-spells" || _snapshot.FirstPlayerId != _seat ||
                _phase != TurnManager.TurnPhase.ActionFirst || EnemyHand == 0 || !Silver ||
                (_snapshot.Players?.Find(p => p?.PlayerId == 3 - _seat)?.AvailableMana ?? 0) <= 0) return false;
            return !_cards.Any(c => c.Uid != sourceUid && c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat &&
                Template(c) is { } next && (quote?.Invoke(c.Uid) ?? next.Cost) is var cost && cost >= 0 && cost <= spendable &&
                MeetsLoyalty(next) && (IsCard(c, "JZ005") || IsCard(c, "WM008") || IsCard(c, "XQ004")));
        }

        internal double PaidProtectionCycle(PlayerCardData spell, string sourceUid, string targetUid, int price,
            int spendable, Func<string, int?> quote, bool flicker = false)
        {
            var target = Find(targetUid);
            if (spell == null || target == null || price < 0 ||
                target.ControllerId != _seat || !Character(target) || PreventsDamage(target) || spendable - price < 1) return 0;
            int engines = CastDrawIncome(spell, sourceUid, _seat);
            int wheelAllowance = WheelRecoveryAllowance(spendable - price);
            if (engines == 0 || engines > Math.Max(LibraryBudget(), wheelAllowance)) return 0;
            if (flicker && (_cards.Any(c => c.AttachedToUid == targetUid || c.SealedByUid == targetUid) ||
                target.Counters?.Values.Any(v => v > 0) == true || Template(target) is { } baseCard &&
                (target.CurrentInvestigation > baseCard.Investigation || target.CurrentStrength > baseCard.Strength ||
                 target.CurrentPower > baseCard.Power))) return 0;
            int remaining = spendable - price;
            int hand = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat);
            bool usefulFollowup = _cards.Any(c => c.Uid != sourceUid && c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat &&
                Template(c) is { } next && (quote?.Invoke(c.Uid) ?? next.Cost) is int cost && cost >= 0 && cost <= remaining &&
                MeetsLoyalty(next) && (next.CategoryFlag.HasFlag(CardCategory.Character) ||
                    IsUsefulSpell(next, remaining, cost) && HasUsefulSpellTarget(c.Uid, next)));
            bool Playable(PlayerCardData next) => next.Cost >= 0 && next.Cost <= remaining &&
                !next.CannotBePlayedNormally && !next.PlayFromGraveyardOnly && MeetsLoyalty(next) &&
                (next.CategoryFlag.HasFlag(CardCategory.Character) || IsUsefulSpell(next, remaining, next.Cost));
            double access = EstimateLibrary(_seat, Enumerable.Range(0, engines), c => Playable(c) ? 1 : 0,
                Playable, canArrange: true)?.HitChance ?? 0.5;
            if (!usefulFollowup && access < 0.2 && wheelAllowance == 0) return 0;
            int space = Math.Max(0, (_player?.HandLimit ?? 7) - hand + 1);
            double gain = engines * (space > 0 ? 4 : 1) + Math.Min(3, Math.Max(0, 5 - hand)) +
                access * 4 + (usefulFollowup ? 0 : 2) + (wheelAllowance > 0 ? 6 : 0) - price * 3;
            return gain > 1 ? 26 + gain * 2 + Math.Min(4, TraumaBoardValue(target) * 0.2) + (flicker ? 0 : 4) : 0;
        }

        private bool HasSpellAttachmentTarget(string uid) =>
            _snapshot.View?.PlayTargets?.Any(play => play.SourceUid == uid && !play.NormalPlayBlocked &&
                play.TargetUids?.Count > 0) == true;

        internal int SpellControlTarget(ZoneCardRef target)
        {
            if (_archetype != "yellow-white-spells" || target == null ||
                target.ControllerId != 3 - _seat || target.IsHidden || target.IsCovert) return 0;
            if (target.Zone == CardZone.AssetZone)
            {
                // Prefer breaking a unique color source over removing a duplicate.
                var assets = _cards.Where(c => c.Zone == CardZone.AssetZone &&
                    c.ZoneOwnerId == 3 - _seat && !c.IsHidden).ToArray();
                bool lastColor = Template(target)?.Colors.Any(color =>
                    !assets.Any(c => c.Uid != target.Uid && Template(c)?.Colors.Contains(color) == true)) == true;
                return 30 + (lastColor ? 9 : 0) + (target.IsTapped ? 0 : 4);
            }
            if (target.Zone != CardZone.AreaZone) return 10;
            string area = target.ZoneDetailId;
            int eye = Stat(target, CombatType.Investigation);
            if (eye > 0 && !target.IsTapped && Pending(area, CombatType.Investigation))
            {
                int lead = Total(area, 3 - _seat, CombatType.Investigation) - Total(area, _seat, CombatType.Investigation);
                return lead >= 0 && lead <= eye ? 76 : 54;
            }
            if (!target.IsTapped && Stat(target, CombatType.Strength) > 0 &&
                _field[area].Any(c => c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, "XG001")
                    && !PreventsDamage(c) && BattleRisk(area) >= RemainingDefense(c))) return 65;
            return eye > 0 ? 26 : 10;
        }

        private bool SilverBladeRisk(ZoneCardRef body)
        {
            string area = body.ZoneDetailId;
            if (!Pending(area, CombatType.Strength) || PreventsDamage(body) || HasBattleImmunity(body)) return false;
            int risk = SeekerRisk(area);
            if (risk >= RemainingDefense(body)) return true;
            // Leave room for one more blade only when the opponent can still develop.
            int enemy = 3 - _seat;
            var rival = _snapshot.Players?.Find(p => p.PlayerId == enemy);
            return risk > 0 && risk + 1 >= RemainingDefense(body) &&
                (_field[area].Any(c => c.ControllerId == enemy && c.IsCovert) ||
                 _phase == TurnManager.TurnPhase.ActionFirst && _snapshot.FirstPlayerId == _seat &&
                 EnemyHand > 0 && (rival?.AvailableMana > 0 || rival?.EstablishAssetCount > 0));
        }

        internal int SilverAssetPenalty(ZoneCardRef card, List<ZoneCardRef> hand, int assets, Func<string, bool> canBuild)
        {
            if (_archetype != "yellow-white-spells" || !Silver || SorceryLocked || assets < 3 ||
                !(IsCard(card, "JC078") || IsCard(card, "JC006") || IsCard(card, "JZ005")) ||
                hand.Any(c => c.Uid != card.Uid && c.TemplateUid == card.TemplateUid) ||
                !MeetsLoyalty(Template(card))) return 0;
            bool alternative = hand.Any(c => c.Uid != card.Uid && !IsCard(c, "XG006") &&
                canBuild?.Invoke(c.Uid) == true);
            if (!alternative && assets < 5) return 0;
            foreach (var body in _cards.Where(c => c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, "XG001")))
            {
                if (IsCard(card, "JZ005"))
                {
                    if (EnemyHand > 0 && _cards.Any(a => a.Zone == CardZone.AssetZone && a.ZoneOwnerId == 3 - _seat &&
                        !a.IsHidden && Template(a)?.Colors.Contains(CardColor.Black) == true)) return 85;
                    continue;
                }
                if (!SilverBladeRisk(body)) continue;
                if (IsCard(card, "JC078")) return 115;
                if (body.OwnerId == _seat && !hand.Any(c => IsCard(c, "JC078") && MeetsLoyalty(Template(c)))) return 85;
            }
            return 0;
        }

        private bool ClosingSilverArea(ZoneCardRef silver)
        {
            string area = silver.ZoneDetailId;
            if (string.IsNullOrEmpty(area) || !Pending(area, CombatType.Power)) return false;
            var (mine, theirs) = ClaimMarks(area);
            int lead = SilverPower(area, _seat) - SilverPower(area, 3 - _seat);
            return lead > 0 && Claimable(area, mine + lead, theirs) && !IsWinningClaim(area, _seat);
        }

        internal int SilverSetupAsset(ZoneCardRef card, IReadOnlyList<ZoneCardRef> hand,
            Func<string, bool> canBuild, BotPlanOptions options)
        {
            bool peace = (options & BotPlanOptions.PeaceAsset) != 0 && IsCard(card, "BQ073");
            bool shield = (options & BotPlanOptions.SilverBudget) != 0 && IsCard(card, "JC078");
            bool backup = (options & BotPlanOptions.SilverBackup) != 0 && IsCard(card, "XG001");
            if ((!peace && !shield && !backup) || hand.Any(c => c.Uid != card.Uid &&
                c.TemplateUid == card.TemplateUid)) return 0;
            bool White(ZoneCardRef c) => Template(c)?.Colors.Contains(CardColor.White) == true;
            bool needWhite = (peace || shield) && !_cards.Any(c => c.Zone == CardZone.AssetZone &&
                c.ZoneOwnerId == _seat && White(c));
            if (shield && Trial(SurvivalTrial.Shield) && !needWhite && !SorceryLocked &&
                _cards.Any(c => c.ControllerId == _seat && c.IsCovert && IsCard(c, "XG001") && SeekerRisk(c.ZoneDetailId) >= 2) &&
                hand.Any(c => c.Uid != card.Uid && !IsCard(c, "XG001") && !IsCard(c, "XG006") && canBuild?.Invoke(c.Uid) == true))
                return 100;
            if (!hand.Any(c => c.Uid != card.Uid && !IsCard(c, "XG006") && !IsCard(c, "XG001") &&
                !IsCard(c, "XQ002") && (!needWhite || White(c)) && canBuild?.Invoke(c.Uid) == true)) return 0;
            if (peace)
                return !SorceryLocked && _cards.Any(c => c.ControllerId == 3 - _seat &&
                    c.Zone == CardZone.AreaZone && ActiveFieldCard(c) && !c.IsTapped &&
                    Stat(c, CombatType.Strength) > 0) ? 78 : 0;
            var keys = _cards.Where(c => c.Zone == CardZone.AreaZone && c.ControllerId == _seat &&
                IsCard(c, "XG001")).ToArray();
            if (backup) return keys.Length == 1 && ClosingSilverArea(keys[0]) ? 110 : 0;
            return !SorceryLocked && _snapshot.TurnCount >= 3 && keys.Any(c => c.IsCovert &&
                BattleRisk(c.ZoneDetailId) >= 2) ? 100 : 0;
        }

        internal int SeekerShieldCost(string uid, int remaining, Func<string, int?> quote)
        {
            var key = Find(uid);
            if (key == null || SorceryLocked || SeekerRisk(key.ZoneDetailId) < 2) return 0;
            foreach (var c in _cards.Where(c => OwnHandCard(c, "JC078")))
            {
                if (Template(c) is not { } data || !MeetsLoyalty(data)) continue;
                int price = quote?.Invoke(c.Uid) ?? data.Cost;
                if (price >= 0 && price <= remaining) return price;
            }
            return 0;
        }

        internal bool WaitForSilverCover(ZoneCardRef card, int remaining, Func<string, int?> quote)
        {
            if (!IsCard(card, "XG001") || !card.IsCovert || Silver || MustRace()) return false;
            string area = card.ZoneDetailId;
            bool end = _phase is TurnManager.TurnPhase.EndCleanup or TurnManager.TurnPhase.EndRecover
                or TurnManager.TurnPhase.EndPassTurn;
            if (end)
            {
                // Mana refreshes next turn. Avoid exposing the engine for no draw in a lethal lane.
                return Total(area, 3 - _seat, CombatType.Strength) - Total(area, _seat, CombatType.Strength) >= 2 &&
                    !_cards.Any(c => OwnHandCard(c, "JC078") && MeetsLoyalty(Template(c)));
            }
            if (SeekerRisk(area) < 2 || SeekerShieldCost(card.Uid, remaining, quote) > 0 ||
                SilverCover(area, remaining, quote)) return false;
            // The covert body already contributes power. Keep a last chance to draw in a closing area.
            return ProjectedClaimant(area) == 0;
        }

        // Isolated offline trials. Adapt to visible blades, never an opponent deck identifier.
        internal bool BladePressure() => _cards.Where(c => c.ControllerId == 3 - _seat &&
            ActiveFieldCard(c) && c.Zone == CardZone.AreaZone).Sum(c => Stat(c, CombatType.Strength)) >= 2;

        private bool ConvertsBlades(ZoneCardRef card) =>
            !card.IsTapped && ActiveFieldCard(card) && card.Zone == CardZone.AreaZone &&
            Template(card)?.EffectDataList?.Any(e => e.MayUseStrengthIconsInOtherContests) == true &&
            !_cards.Any(c => c.Zone == CardZone.CouncilZone && c.ZoneOwnerId == card.ControllerId &&
                c.Counters?.GetValueOrDefault(Script.Manager.CouncilMarks.Exposed) > 0);

        internal int ElderLanding(string area)
        {
            if (!Pending(area, CombatType.Investigation) || !BladePressure() || BattleRisk(area) <= 0) return 0;
            int gap = Total(area, _seat, CombatType.Investigation) - Total(area, 3 - _seat, CombatType.Investigation);
            gap -= _field[area].Where(c => c.ControllerId == 3 - _seat && ConvertsBlades(c))
                .Sum(c => Stat(c, CombatType.Strength));
            if (gap + 2 <= 0) return 0;
            bool silver = _field[area].Any(c => c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, "XG001"));
            return 90 + (silver ? 32 : 0) + (gap <= 0 ? 18 : 0);
        }

        internal int PeaceInvestigation(string uid)
        {
            var target = Find(uid);
            if (target == null || target.ControllerId != 3 - _seat || !ActiveFieldCard(target) || target.IsTapped ||
                !Pending(target.ZoneDetailId, CombatType.Investigation)) return 0;
            // The detective converts blades during contests. Only credit the potential here.
            if (ConvertsBlades(target) && Stat(target, CombatType.Strength) > 0) return 80;
            return Stat(target, CombatType.Investigation) > 0 ? 36 : 0;
        }

        internal int ShieldFloor(string uid, Func<string, int?> quote)
        {
            if (uid == null || !IsCard(Find(uid), "JC078")) return 0;
            var row = _snapshot.View?.PlayTargets?.Find(r => r.SourceUid == uid);
            if (row == null || row.NormalPlayBlocked || row.ChoicePending || row.TargetUids == null) return 0;
            foreach (string id in row.TargetUids)
            {
                var body = Find(id);
                if (body?.ControllerId != _seat || !IsCard(body, "XG001") || !ActiveFieldCard(body) ||
                    !SilverBladeRisk(body)) continue;
                int cost = row.TargetCosts?.TryGetValue(id, out int exact) == true ? exact : quote?.Invoke(uid) ?? 1;
                if (cost > 0 && cost <= _player.AvailableMana) return cost;
            }
            return 0;
        }

        internal (int Cost, string Shield, string Blink) SilverProtection(Func<string, int?> quote)
        {
            if (_archetype != "yellow-white-spells" || !Silver || SorceryLocked) return default;
            int enemy = 3 - _seat;
            int open = _snapshot.Players?.Find(p => p.PlayerId == enemy)?.AvailableMana ?? 0;
            bool murder = _phase is TurnManager.TurnPhase.ActionFirst or TurnManager.TurnPhase.ActionSecond &&
                EnemyHand > 0 && open >= 3 && (_opponent?.InspectedHand?.Contains("JC091") ?? true) && _cards.Any(c => c.Zone == CardZone.AssetZone &&
                    c.ZoneOwnerId == enemy && !c.IsHidden && Template(c)?.Colors.Contains(CardColor.Black) == true);
            bool damage = false, ambush = false;
            foreach (var body in _cards.Where(c => c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, "XG001")))
            {
                damage |= SilverBladeRisk(body);
                // Public presence only. Never identify the concealed card.
                ambush |= open >= 2 && _field[body.ZoneDetailId].Any(c => c.ControllerId == enemy && c.IsCovert);
            }
            if (!murder && !damage && !ambush) return default;
            (int Cost, string Uid) Ready(string code)
            {
                foreach (var c in _cards.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && IsCard(c, code)))
                {
                    if (Template(c) is not { } data || !MeetsLoyalty(data)) continue;
                    int cost = quote?.Invoke(c.Uid) ?? data.Cost;
                    if (cost >= 0 && cost <= _player.AvailableMana) return (cost, c.Uid);
                }
                return default;
            }
            var shield = damage ? Ready("JC078") : default;
            if (damage && _phase is TurnManager.TurnPhase.ActionFirst or TurnManager.TurnPhase.ActionSecond)
            {
                var peace = Ready("BQ073");
                if (peace.Uid != null && (shield.Uid == null || peace.Cost <= shield.Cost) &&
                    _snapshot.View?.PlayTargets?.Any(row => row.SourceUid == peace.Uid && !row.NormalPlayBlocked &&
                        row.TargetUids?.Any(uid => PeaceProtection(uid) > 0) == true) == true)
                    shield = peace;
            }
            var blink = murder || ambush ? Ready("JZ005") : default;
            int both = shield.Cost + blink.Cost;
            return (both <= _player.AvailableMana ? both : Math.Max(shield.Cost, blink.Cost), shield.Uid, blink.Uid);
        }

        internal int QuietPower(string area)
        {
            if (_archetype != "yellow-white-spells" || !Silver || !Pending(area, CombatType.Power)
                || _field[area].Any(c => c.ControllerId == _seat && IsCard(c, "XG001"))) return 0;
            int enemy = 3 - _seat;
            int capacity = _cards.Count(c => c.Zone == CardZone.AssetZone && c.ZoneOwnerId == enemy);
            if (_snapshot.TurnCount < 5 || capacity > _snapshot.TurnCount - 2) return 0;
            int lead = Total(area, _seat, CombatType.Power) - Total(area, enemy, CombatType.Power);
            return lead == 0 ? ProtectLead ? 44 : 9 : 0;
        }

        private bool BeforeLocalContest(string area, CombatType type)
        {
            int slot = AreaSlot(area);
            if (slot <= 0 || !Pending(area, type)) return false;
            int skips = _snapshot.SkippedAreaContests?.GetValueOrDefault(area) ?? 0;
            for (int i = (int)type - 1; i >= 0; --i)
                if ((skips & (1 << i)) == 0)
                    return _snapshot.CombatAreaNo == slot && (int)_phase == (int)TurnManager.TurnPhase.CombatInvestigation + i;
            return slot == 1 ? _phase == TurnManager.TurnPhase.PreCombat :
                _phase == TurnManager.TurnPhase.CombatPower && _snapshot.CombatAreaNo == slot - 1;
        }

        private bool SilverCover(string area, int mana, Func<string, int?> quote, string body = null, bool stack = false)
        {
            if (SorceryLocked || mana < 0) return false;
            foreach (var c in _cards.Where(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat))
            {
                bool shield = IsCard(c, "JC078");
                if (!shield && !IsCard(c, "JZ005") && !IsCard(c, "BQ073") && !IsCard(c, "XQ003") &&
                    !IsCard(c, "JC006") && !IsCard(c, "XG003")) continue;
                var row = _snapshot.View?.PlayTargets?.Find(r => r.SourceUid == c.Uid);
                if (row == null || row.NormalPlayBlocked || row.ChoicePending) continue;
                int cost = quote?.Invoke(c.Uid) ?? Template(c)?.Cost ?? -1;
                // Before arrival the seeker is not yet a projected shield target.
                if (shield && body == null && cost >= 0 && cost <= mana && MeetsLoyalty(Template(c))) return true;
                if (row.TargetUids == null) continue;
                if (shield || IsCard(c, "JZ005"))
                {
                    if (body != null && ReadyAnswer(c, body, quote, mana) &&
                        (shield ? Shield(body) > 0 : stack && Flicker(body, cost, false) > 0)) return true;
                    continue;
                }
                if (stack) continue;
                foreach (var uid in row.TargetUids)
                    if (Find(uid) is { IsCovert: false, IsHidden: false, IsTapped: false } blade &&
                        blade.ControllerId == 3 - _seat && blade.ZoneDetailId == area && ReadyAnswer(c, uid, quote, mana) &&
                        Stat(blade, CombatType.Strength) > 0 &&
                        BattleRisk(area) - Stat(blade, CombatType.Strength) < (body == null ? 2 : RemainingDefense(Find(body)))) return true;
            }
            return false;
        }

        // The public snapshot carries base power, unlike the contest total.
        // Only count printed first-player icons on visible, unsuppressed cards.
        private int SilverPower(ZoneCardRef card) => Stat(card, CombatType.Power) +
            (card.ControllerId == _snapshot.FirstPlayerId && !card.IsCovert && !card.IsHidden &&
                !card.PrintedEffectsSuppressed ? Template(card)?.FirstStrikePower ?? 0 : 0);

        private int SilverPower(string area, int seat) => _field[area]
            .Where(c => c.ControllerId == seat && !c.IsTapped).Sum(SilverPower);

        internal int SaveSilver(ZoneCardRef spell, string uid, int mana, Func<string, int?> quote)
        {
            var body = Find(uid);
            if (_archetype != "yellow-white-spells" || !IsCard(body, "XG001") || !ActiveFieldCard(body) ||
                body.ControllerId != _seat || body.OwnerId != _seat || LibraryBudget() < 3) return 0;
            string area = body.ZoneDetailId;
            if (IsCard(spell, "XQ003") || IsCard(spell, "BQ005"))
            {
                if (_stack.Length != 0 || body.IsTapped || !BeforeLocalContest(area, CombatType.Power) ||
                    Total(area, 3 - _seat, CombatType.Strength) > 0 || IsWinningClaim(area, _seat)) return 0;
                var (ours, theirs) = ClaimMarks(area);
                int lead = SilverPower(area, _seat) - SilverPower(area, 3 - _seat);
                int after = lead - SilverPower(body);
                return lead > 0 && Claimable(area, ours + lead, theirs) &&
                    !Claimable(area, ours + Math.Max(0, after), theirs) &&
                    !Claimable(area, theirs + Math.Max(0, -after), ours) ? 68 : 0;
            }
            if (!IsCard(spell, "JC006") || _cards.Count(c => c.ZoneOwnerId == _seat && c.Zone == CardZone.AssetZone) < 3)
                return 0;
            bool stack = _stack.Length != 0;
            if (stack)
            {
                if (!ProjectedStack.Cards.TryGetValue(uid, out var state) || state.Departure != ActionVerb.Destroy) return 0;
            }
            else if (!BeforeLocalContest(area, CombatType.Strength) || PreventsDamage(body) ||
                HasBattleImmunity(body) || BattleLoss(body) < RemainingDefense(body) ||
                _field[area].Any(c => c.ControllerId == _seat && c.Uid != uid && Character(c))) return 0;
            return SilverCover(area, mana, quote, uid, stack) ? 0 : 84;
        }

        // A hidden seeker contributes one power before it can flip. Allow enough
        // contests for the setup and a full turn of spell draws after revealing.
        internal int SilverPlacement(ZoneCardRef card, string area, int addedPower, bool covert,
            int remaining = 0, Func<string, int?> quote = null)
        {
            if (_archetype != "yellow-white-spells" || string.IsNullOrEmpty(area) ||
                Prize(area).Threshold <= 0 || !Pending(area, CombatType.Power)) return 0;
            bool seeker = IsCard(card, "XG001");
            bool shared = _field[area].Any(c => c.ControllerId == _seat && IsCard(c, "XG001"));
            if (!seeker && !shared || LibraryBudget() < 3) return 0;
            int enemy = 3 - _seat;
            var (mine, theirs) = ClaimMarks(area);
            int opposing = SilverPower(area, enemy);
            int gap = SilverPower(area, _seat) - opposing;
            if (!covert && _snapshot.FirstPlayerId == _seat) addedPower += Template(card)?.FirstStrikePower ?? 0;
            int lead = gap + addedPower;
            bool Claimed(int n) => Claimable(area, mine + n * Math.Max(0, lead), theirs + n * Math.Max(0, -lead))
                || Claimable(area, theirs + n * Math.Max(0, -lead), mine + n * Math.Max(0, lead));
            if (lead > 0 && Claimed(1) && IsWinningClaim(area, _seat) ||
                ProjectedClaimant(area) == enemy && IsWinningClaim(area, enemy)) return 0;
            if (!seeker) return lead > 0 && lead > gap && Claimed(2) ? -46 : 0;
            int risk = covert ? BattleRisk(area) : SeekerRisk(area);
            if (risk >= 2 && (covert || !SilverCover(area, remaining, quote))) return -64;
            int setup = covert ? Math.Max(1, 4 - _snapshot.TurnCount) : 1;
            if (Claimed(setup)) return -68;
            int contest = opposing > 0 && Math.Abs(lead) <= 1
                ? (lead == 0 ? 36 : 18) - Math.Min(2, risk) * 5 : 0;
            return (shared ? -30 : 0) + (Claimed(setup + 1) ? -18 : 22) + contest;
        }

        internal double RefillEngine(string uid, string area, int remaining, Func<string, int?> quote)
        {
            var source = Find(uid);
            bool silver = _archetype == "yellow-white-spells" && IsCard(source, "XG001");
            bool arbiter = _archetype == "blue-dragon-feast" && IsCard(source, "BQ030");
            if (!silver && !arbiter) return 0;
            int copies = _cards.Count(c => c.Uid != uid && c.ControllerId == _seat && ActiveFieldCard(c) &&
                c.TemplateUid == source.TemplateUid);
            if (copies >= 2) return -25;
            if (DrawBlocked(_seat) || LibraryBudget() <= copies) return copies > 0 ? -22 : 2;
            bool ReadyFuel(ZoneCardRef candidate)
            {
                var card = Template(candidate);
                if (card == null || card.Cost < 0 || card.CannotBePlayedNormally || card.PlayFromGraveyardOnly ||
                    !MeetsLoyalty(card)) return false;
                int cost = quote?.Invoke(candidate.Uid) ?? card.Cost;
                if (cost < 0 || cost > remaining) return false;
                if (silver) return card.SubCategories.Contains("法术") &&
                    (card.CategoryFlag.HasFlag(CardCategory.Attachment) ? HasSpellAttachmentTarget(candidate.Uid) :
                        !SorceryLocked && IsUsefulSpell(card, remaining, cost) && HasUsefulSpellTarget(candidate.Uid, card));
                if (!card.CategoryFlag.HasFlag(CardCategory.Attachment)) return false;
                return _snapshot.View?.PlayTargets?.Any(play => play.SourceUid == candidate.Uid &&
                    play.TargetUids.Any(target => Find(target) is { } host && host.ControllerId == _seat && Character(host))) == true ||
                    IsCard(candidate, "BQ026") && area != null;
            }
            bool available = remaining >= 0 && _cards.Any(c => c.Uid != uid && c.Zone == CardZone.Hand &&
                c.ZoneOwnerId == _seat && ReadyFuel(c));
            if (arbiter && !available)
                available = _cards.Any(c => c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, "BQ026") &&
                    c.Zone == CardZone.AreaZone && (c.ZoneDetailId == area || _field[c.ZoneDetailId].Any(host =>
                        host.Uid != c.Uid && host.ControllerId == _seat && Character(host) && Vampire(host))));
            if (!available && silver && SorceryLocked) return copies > 0 ? -22 : 2;
            return copies == 0 ? available ? 90 : 15 : available ? 30 : -12;
        }

        internal double SearchShield(string uid, bool preparingAngel = false, int? submitted = null,
            bool emergency = false, int? remaining = null)
        {
            var source = Find(uid);
            if (source == null || source.IsTapped || !HasShieldInLibrary(submitted, remaining)) return 0;
            if (emergency) return 215;
            if (LibraryBudget() == 0) return 0;
            if (preparingAngel)
            {
                // Keep Matuta untapped for renown when safe. On turn three replenish before playing.
                if (_snapshot.TurnCount < 3 && Pending(source.ZoneDetailId, CombatManager.CombatType.Power) &&
                    !PendingLethalTargeting(source) && !HasPendingEnemyTarget(uid)) return 0;
                return 105;
            }
            var shields = _cards.Count(c => c.Zone == CardZone.Hand && c.ZoneOwnerId == _seat && IsCard(c, "JC078"));
            double opportunity = Math.Max(0, EntryContestSwing(source.ZoneDetailId, source, null));
            return shields == 0 && opportunity < 18 ? 40 - opportunity : 0;
        }

        internal bool OpeningBlackBladeRisk()
        {
            if (_snapshot?.TurnCount != 1 || _phase != TurnManager.TurnPhase.ActionFirst || _snapshot.FirstPlayerId != _seat)
                return false;
            if (_opponent != null)
                return _opponent.Hand.Any(known => known.Cost is >= 0 and <= 1 && known.Card.Cost is >= 0 and <= 1 &&
                    known.Card.Strength > 0 && known.Card.CategoryFlag.HasFlag(CardCategory.Character) &&
                    !known.Card.CannotBePlayedNormally && !known.Card.PlayFromGraveyardOnly &&
                    !known.Card.HasUnconditionalInherentKeyword("迟缓"));
            var council = _cards.FirstOrDefault(c => c.Zone == CardZone.CouncilZone && c.ZoneOwnerId == 3 - _seat);
            if (CardTemplateLookup.ResolveByUid(council?.TemplateUid) is not CouncilCardData revealed) return true;
            return revealed.Colors.Any(color => color is CardColor.Black or CardColor.Red or CardColor.Green or CardColor.Blue);
        }

        internal bool PreferConcealMatuta(ZoneCardRef card) => IsCard(card, "XG022") &&
            _archetype is "white-anglican" or "yellow-white-spells" or "grey-white-exposure" &&
            !AlreadySecret && OwnLibraryCount("JC078") != 0 && OpeningBlackBladeRisk() &&
            !_cards.Any(other => other.Uid != card.Uid && other.ControllerId == _seat && ActiveFieldCard(other) && IsCard(other, "XG022"));
    }
}
