using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;
using static CombatManager;
using static TurnManager.TurnPhase;

namespace Script.Net.Godot
{
    internal sealed partial class BotTactics
    {
        internal const string MageVersion = "bell-mages-v1";
        internal const string MageStyle = "bell-mages";
        internal const string MageTap = "XQ005_1_AllyMageEnterTapCharacter";
        internal const string MageBounce = "JC004_1_TapOrBounceLocalCharacter";
        internal const string GuardTap = "JC003_1_Tap";

        private bool HasFire => _cards.Any(c => c.ControllerId == _seat && ActiveFieldCard(c) && IsCard(c, "XQ005"));
        private bool FireReady => HasFire && !_stack.Any(e => !IsEnemy(e) && e.EffectId == MageTap) &&
            _snapshot.PublicHistory?.Any(h => h.Turn == _snapshot.TurnCount && h.Seat == _seat && h.PublicEffectId == MageTap) != true;
        private static bool Mage(ZoneCardRef card) => Template(card)?.SubCategories.Contains("法师") == true;

        internal int MageAsset(ZoneCardRef card, IReadOnlyList<ZoneCardRef> hand)
        {
            var assets = _cards.Where(c => c.Zone == CardZone.AssetZone && c.ZoneOwnerId == _seat)
                .Select(Template).Where(t => t != null).ToArray();
            int red = assets.Count(t => t.Colors.Contains(CardColor.Red));
            int yellow = assets.Count(t => t.Colors.Contains(CardColor.Yellow));
            var data = Template(card);
            if (data == null) return 0;
            CardColor next = red < 2 ? CardColor.Red : yellow < 3 ? CardColor.Yellow : CardColor.Red;
            int score = assets.Length < 5 ? 70 : 10;
            if (data.Colors.Contains(next) && (red < 4 || yellow < 3)) score += assets.Length < 5 ? 132 : 28;
            if (IsCard(card, "XQ006")) score += 54;
            if (data.MagicDomains.Any(d => (d is MagicDomain.Star or MagicDomain.Blood or MagicDomain.Mind) &&
                !assets.Any(t => t.MagicDomains.Contains(d)))) score += 13;
            if (hand.Count(c => c.TemplateUid == card.TemplateUid) > 1) return score + 20;
            if (IsCard(card, "XQ005") && !HasFire) score -= 108;
            if (IsCard(card, "JC042") && assets.Length == 0) score -= 92;
            if (IsCard(card, "JZ040") || IsCard(card, "JC045")) score -= assets.Length < 3 ? 48 : 14;
            if (IsCard(card, "JC004") || IsCard(card, "JZ005")) score -= 29;
            if (IsCard(card, "JC052") && assets.Length < 4) score += 18;
            return score;
        }

        private bool EnemyBody(ZoneCardRef c) => c != null && c.ControllerId == 3 - _seat && Character(c) && !c.HasGuard;
        private bool LocalEnemy(string area, bool tapped = false) =>
            _field[area].Any(c => EnemyBody(c) && c.IsTapped == tapped);

        private bool StageMage(ZoneCardRef c) => _trialVersion == MageTrial &&
            (IsCard(c,"JC003") || IsCard(c,"JC004") || IsCard(c,"XQ005") && !HasFire);

        // One entry tap at most. Do not count a second hit from the same once-per-turn trigger.
        internal int MageLane(ZoneCardRef card, string area, int left)
        {
            if (!StageMage(card) || area == null || Template(card) is not { } body ||
                !MeetsLoyalty(body) || left < body.Cost || !Pending(area,CombatType.Investigation)) return 0;
            bool tap = IsCard(card,"JC004") || IsCard(card,"XQ005") || FireReady;
            int eyes = PrintedStat(body,CombatType.Investigation,_snapshot.FirstPlayerId == _seat);
            int blades = PrintedStat(body,CombatType.Strength,_snapshot.FirstPlayerId == _seat);
            int score(ZoneCardRef target)
            {
                int gain = InvestigationGain(area,eyes + (target == null ? 0 : Stat(target,CombatType.Investigation)));
                int gap = FoeBlades(area) - blades - (target == null ? 0 : Stat(target,CombatType.Strength));
                return (gain >= 36 ? 120 : gain) + (target == null ? 0 : 24) -
                    (Pending(area,CombatType.Strength) && gap >= body.Defense ? 65 : 0);
            }
            return tap ? _field[area].Where(c => EnemyBody(c) && !c.IsTapped)
                .Select(score).DefaultIfEmpty(score(null)).Max() : score(null);
        }

        internal int MageReserve(int available)
        {
            if (_trialVersion != MageTrial || _phase > ActionSecond || _stack.Length != 0) return 0;
            return _cards.Where(c => c.ControllerId == _seat && SnapshotFilter.IsAreaCovert(c) && !c.IsTapped &&
                StageMage(c) && _snapshot.View?.PaidRevealBlockedUids?.Contains(c.Uid) != true &&
                MageLane(c,c.ZoneDetailId,available) > 0).Select(RevealPrice).Where(p => p <= available)
                .DefaultIfEmpty(0).Max();
        }

        internal int? MageWindow(ZoneCardRef card, bool threatened)
        {
            if (!StageMage(card) || threatened || card.IsTapped || HasPendingEnemyTarget(card.Uid)) return null;
            string area = card.ZoneDetailId;
            if (area == null || !Pending(area,CombatType.Investigation)) return null;
            if (_stack.Length != 0 || _phase < PreCombat) return 0;
            // An earlier district can need the global tap before our own investigation.
            bool global = FireReady || IsCard(card,"XQ005");
            if (NextAt(area) != CombatType.Investigation)
                return global && _cards.Any(c => EnemyBody(c) && !c.IsTapped &&
                    NextAt(c.ZoneDetailId) == CombatType.Investigation &&
                    InvestigationGain(c.ZoneDetailId,Stat(c,CombatType.Investigation)) > 0) ? 145 : 0;
            return MageLane(card,area,_player.AvailableMana) > 0 ? 180 : null;
        }

        internal int MagePlay(ZoneCardRef card, string area)
        {
            if (_poolVersion == SilencerVersion && IsCard(card, "XQ001") && _snapshot.TurnCount >= 3) return -84;
            if (IsCard(card, "JC042") && _snapshot.TurnCount == 1) return 95;
            if (IsCard(card, "XQ005")) return HasFire ? -160 : 140;
            if (IsCard(card, "XQ006")) return LocalEnemy(area, true) && !HasFire ? 0 : -220;
            if (IsCard(card, "JC052") && HasFire &&
                _field[area].Count(c => c.ControllerId == 3 - _seat && (Character(c) || c.IsCovert)) < 2) return -195;
            if (IsCard(card, "LC017")) return HasFire ? -9 : 32;
            if (!Mage(card)) return 0;
            int value = FireReady && _cards.Any(c => EnemyBody(c) && !c.IsTapped) ? 31 : 0;
            if (IsCard(card, "JC003") && AreaSlot(area) == 1) value += 27;
            if (IsCard(card, "JC004")) value += LocalEnemy(area) ? 53 : LocalEnemy(area, true) ? 26 : -43;
            return value;
        }

        // Marginal cost of tapping an allied participant before its own contests.
        // Applicable to any legal tap ability, independent of the printed effect.
        internal int TapOpportunityCost(ZoneCardRef source)
        {
            if (source == null || source.ControllerId != _seat || source.IsTapped || !Character(source)) return 0;
            int loss = 0;
            foreach (var type in new[] { CombatType.Investigation, CombatType.Strength, CombatType.Power })
            {
                int icons = Stat(source, type);
                string area = source.ZoneDetailId;
                if (icons <= 0 || !Pending(area, type)) continue;
                int lead = Total(area, _seat, type) - Total(area, 3 - _seat, type);
                if (lead < 0 || lead > icons) continue;
                loss += type == CombatType.Investigation ? 105 : type == CombatType.Strength ? 48 : 26;
            }
            return loss;
        }

        internal bool ReserveGuard()
        {
            if (_player == null || _player.AvailableMana - _player.TemporaryMana < 2 ||
                _phase is not (ActionFirst or ActionSecond) || _stack.Length != 0 ||
                _snapshot.View?.AbilityTargets == null) return false;
            foreach (var row in _snapshot.View.AbilityTargets)
            {
                if (row.EffectId != GuardTap || row.TargetUids == null ||
                    !_snapshot.View.ActivationAbilities.Any(a => a.SourceUid == row.SourceUid &&
                        a.EffectId == GuardTap && a.Activatable)) continue;
                var from = Find(row.SourceUid);
                if (from == null || from.IsTapped) continue;
                foreach (var target in row.TargetUids)
                {
                    var t = Find(target);
                    if (!EnemyBody(t) || t.IsTapped) continue;
                    string area = t.ZoneDetailId;
                    if (AreaSlot(from.ZoneDetailId) >= AreaSlot(area) && TapOpportunityCost(from) > 0) continue;
                    int eye = Stat(t, CombatType.Investigation);
                    int gap = Total(area, 3 - _seat, CombatType.Investigation) - Total(area, _seat, CombatType.Investigation);
                    if (eye > 0 && gap >= 0 && gap <= eye && Pending(area, CombatType.Investigation)) return true;
                    if (Stat(t, CombatType.Strength) > 0 && Pending(area, CombatType.Strength) &&
                        _field[area].Any(c => c.ControllerId == _seat && Character(c) &&
                            !PreventsDamage(c) && BattleRisk(area) >= RemainingDefense(c))) return true;
                }
            }
            return false;
        }

        internal int GuardValue(string uid, string target)
        {
            var body = Find(target);
            if (body == null || body.ControllerId != 3 - _seat || body.IsTapped || _stack.Length != 0) return 0;
            int value = SnapshotFilter.IsAreaCovert(body)
                ? (NextAt(body.ZoneDetailId) == CombatType.Power && !body.CovertPowerSuppressed ? 56 : 0)
                : ForceFieldValue(target, 2);
            return value - TapOpportunityCost(Find(uid));
        }

        internal bool DeclineMageTrigger(string effect, string source)
        {
            if (effect == MageTap) return !_cards.Any(c => EnemyBody(c) && !c.IsTapped);
            if (effect == MageBounce && Find(source) is { } field)
                return !_cards.Any(c => EnemyBody(c) && c.ZoneDetailId == field.ZoneDetailId);
            return false;
        }

        internal int MageTarget(ZoneCardRef target, bool bounce)
        {
            if (!EnemyBody(target)) return -250;
            var area = target.ZoneDetailId;
            if (target.IsTapped) return bounce ? 13 + 6 * Math.Max(0, Template(target)?.Cost ?? 0) : -150;
            int score = 10;
            if (_trialVersion == MageTrial)
            {
                int gain = InvestigationGain(area,Stat(target,CombatType.Investigation));
                score += gain >= 36 ? 145 : gain;
                if (Pending(area,CombatType.Strength) && _field[area].Any(c => c.ControllerId == _seat &&
                    Character(c) && Mage(c) && RemainingDefense(c) <= FoeBlades(area) &&
                    RemainingDefense(c) > FoeBlades(area) - Stat(target,CombatType.Strength))) score += 85;
            }
            if (Pending(area, CombatType.Investigation)) score += 46 * Stat(target, CombatType.Investigation);
            if (Pending(area, CombatType.Strength)) score += 19 * Stat(target, CombatType.Strength);
            if (Pending(area, CombatType.Power)) score += 12 * Stat(target, CombatType.Power);
            return score;
        }

        internal bool MageWait(ZoneCardRef card)
        {
            if (!Mage(card) || HasPendingEnemyTarget(card.Uid) || _phase > CombatPower) return false;
            if (!IsCard(card, "JC004") && !IsCard(card, "XQ005") && !FireReady) return false;
            if (_stack.Length != 0) return true;
            if (NextAt(card.ZoneDetailId) is CombatType.Investigation) return false;
            return !_cards.Any(c => EnemyBody(c) && (!IsCard(card, "JC004") || FireReady ||
                c.ZoneDetailId == card.ZoneDetailId) && ForceFieldValue(c.Uid, 0) > 0);
        }

        internal int MageFlicker(string uid, int price, Func<string, int?> quote)
        {
            var host = Find(uid);
            if (host == null || !Character(host) || host.ControllerId != _seat ||
                _stack.Any(e => !IsEnemy(e) && AimsAt(e, uid) &&
                    e.SourceTemplateUid?.StartsWith("JZ005_", StringComparison.Ordinal) == true)) return 0;
            if (HasPendingEnemyTarget(uid) && (PendingLethalTargeting(host) ||
                ProjectedStack.Cards.TryGetValue(uid, out var future) &&
                (future.Departure != null || future.Tapped && !host.IsTapped && TapOpportunityCost(host) > 0)))
                return 146;
            if (IsCard(host, "LC017") && CanRecoverCounter(host, price, quote)) return 165;
            if (_stack.Length != 0 || _phase < PreCombat || _phase > CombatPower) return 0;
            bool field = IsCard(host, "JC004");
            bool fire = FireReady && Mage(host);
            if (!field && !fire) return 0;
            int best = 0;
            foreach (var enemy in _cards.Where(EnemyBody))
            {
                bool local = field && enemy.ZoneDetailId == host.ZoneDetailId;
                if (!local && !fire) continue;
                int swing = ForceFieldValue(enemy.Uid, price);
                if (swing > 0) best = Math.Max(best, swing + (local ? 26 : 0));
            }
            return best;
        }
    }
}
