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
        internal readonly record struct WindowSpend(string Source, string Window, int Cost, double Value, bool Privilege = false,
            string Payload = null, IReadOnlyList<ActivationPaymentSnap> Materials = null, int Renown = 0, string EffectId = null)
        {
            internal bool Uses(string uid) => Source == uid || Payload == uid ||
                Materials?.Any(material => material.Uid == uid) == true;
        }
        internal readonly record struct WindowBudget(int Cost, double Value);

        internal static WindowBudget PlanWindowBudget(IEnumerable<WindowSpend> candidates, int mana, int privileges = 0, int renown = 0)
        {
            var options = candidates.Where(option => option.Cost >= 0 && option.Cost <= mana && option.Value > 0 &&
                    (!option.Privilege || privileges > 0))
                .Distinct().OrderByDescending(option => option.Value).ThenBy(option => option.Cost).Take(18).ToArray();
            WindowBudget best = default;
            var sources = new HashSet<string>(StringComparer.Ordinal);
            var windows = new HashSet<string>(StringComparer.Ordinal);
            void Search(int start, int spent, int uses, int fame, int depth, double value)
            {
                if (value > best.Value || value == best.Value && spent < best.Cost)
                    best = new WindowBudget(spent, value);
                if (depth == 3) return;
                for (int i = start; i < options.Length; i++)
                {
                    var option = options[i];
                    var occupied = option.Materials?.Select(card => card.Uid).Append(option.Source).Distinct().ToArray();
                    if (option.Cost > mana - spent || option.Privilege && uses == privileges ||
                        option.Renown > renown - fame || sources.Contains(option.Source) ||
                        option.Payload != null && sources.Contains(option.Payload) ||
                        occupied?.Any(sources.Contains) == true || windows.Contains(option.Window)) continue;
                    sources.Add(option.Source);
                    if (occupied != null) sources.UnionWith(occupied);
                    if (option.Payload != null) sources.Add(option.Payload);
                    windows.Add(option.Window);
                    Search(i + 1, spent + option.Cost, uses + (option.Privilege ? 1 : 0),
                        fame + option.Renown, depth + 1, value + option.Value);
                    sources.Remove(option.Source);
                    if (occupied != null) sources.ExceptWith(occupied);
                    if (option.Payload != null) sources.Remove(option.Payload);
                    windows.Remove(option.Window);
                }
            }
            Search(0, 0, 0, 0, 0, 0);
            return best;
        }

        internal IEnumerable<WindowSpend> ResponseWindows(IEnumerable<ReactionOption> options)
        {
            foreach (var option in options)
                yield return new WindowSpend(option.Uid, option.Window, option.Cost, option.Value,
                    Materials: option.Materials, Renown: option.Renown, EffectId: option.EffectId);
        }

        // Compare the best remaining windows after this particular payment. A card used
        // for the response itself is not an alternative, but using it as fodder is a loss.
        internal double ResponseLoss(WindowSpend[] windows, BotBrain.PlannedAction move, int beforeMana,
            int afterMana, int privileges, int renown, ActivationAbilitySnap quote = null, bool consumesSource = false)
        {
            if (windows.Length == 0) return 0;
            string uid = move.Args[0];
            bool SameAction(WindowSpend w) => w.Source == uid && (move.Kind switch
            {
                PlayerIntent.Kind.PlayCard => w.EffectId == null,
                PlayerIntent.Kind.ActivateAbility => w.EffectId == move.Args[1],
                _ => false,
            });
            var alternatives = windows.Where(w => !SameAction(w)).ToArray();
            double before = PlanWindowBudget(alternatives, beforeMana, privileges, renown).Value;
            if (before <= 0) return 0;
            bool spent = consumesSource || move.Kind is PlayerIntent.Kind.PlayCard or
                PlayerIntent.Kind.DeployCovert or PlayerIntent.Kind.EstablishAsset;
            var payments = move.ActivationMaterials?.Values.SelectMany(group => group).ToArray()
                ?? quote?.FixedPayment?.ToArray();
            bool Remains(WindowSpend w)
            {
                if (spent && w.Uses(uid) || move.SacrificeUids?.Any(w.Uses) == true ||
                    move.ActivationPayload != null && w.Uses(move.ActivationPayload)) return false;
                if (payments == null) return true;
                foreach (var payment in payments)
                {
                    if (!w.Uses(payment.Uid)) continue;
                    if (payment.Verb != ActionVerb.RemoveCounter) return false;
                    int required = w.Materials?.Where(p => p.Uid == payment.Uid && p.Marker == payment.Marker &&
                        p.Verb == ActionVerb.RemoveCounter).Sum(p => p.Count) ?? 0;
                    if (required > 0 && required + payment.Count >
                        (Find(payment.Uid)?.Counters?.GetValueOrDefault(payment.Marker) ?? 0)) return false;
                }
                return true;
            }
            int left = renown - (move.CoreRenown ?? 0) - (quote?.RenownPayment ?? 0);
            double after = PlanWindowBudget(alternatives.Where(Remains), afterMana, privileges, left).Value;
            return Math.Max(0, before - after);
        }

        internal int RenownBudget => _cards.Where(card => card.Zone == CardZone.CouncilZone && card.ControllerId == _seat)
            .Sum(card => card.Counters?.GetValueOrDefault(Script.Manager.EffectEngine.RenownMarker) ?? 0);

        internal IEnumerable<WindowSpend> LaterTieWindows(string currentArea = null, CombatType? currentType = null)
        {
            if (_snapshot?.FirstPlayerId != _seat || _player?.RemainingTieBreaks is not > 0) yield break;
            foreach (var area in _snapshot.AreaCards ?? new())
            {
                string uid = area?.Uid;
                if (uid == null || _stack.Any(entry => entry.WonAreaUid == uid)) continue;
                var (mine, enemy) = ClaimMarks(uid);
                if (Claimable(uid, mine, enemy) || Claimable(uid, enemy, mine)) continue;
                foreach (var type in new[] { CombatType.Investigation, CombatType.Strength, CombatType.Power })
                {
                    if (currentArea == uid && currentType == type || !Pending(uid, type)) continue;
                    int total = Total(uid, _seat, type);
                    if (total <= 0 || total != Total(uid, 3 - _seat, type)) continue;
                    string window = type == CombatType.Strength ? "battle:" + uid : $"tie:{uid}:{type}";
                    yield return new WindowSpend($"privilege:{uid}:{type}", window, 1, TieBenefit(uid, type, _seat), true);
                }
            }
        }

        internal bool PlansCurrentTie(ChoiceRequest request, IEnumerable<ReactionOption> responses)
        {
            if (string.IsNullOrEmpty(request.AreaUid) || _player == null) return true;
            int mana = _player.AvailableMana;
            int uses = _player.RemainingTieBreaks;
            if (mana <= 0 || uses <= 0) return false;
            var type = (CombatType)request.CombatTypeValue;
            double benefit = TieBenefit(request.AreaUid, type, _seat);
            if (type == CombatType.Power && !PowerTieUseful(request.AreaUid)) return false;
            if (type == CombatType.Investigation && LibraryBudget() == 0) return false;
            if (type == CombatType.Strength && benefit == 0 && _field[request.AreaUid].Any(c =>
                c.ControllerId == _seat && !c.IsTapped && Character(c) &&
                (c.GrantedKeywords?.Contains("威名") == true || Template(c)?.HasInherentKeyword("威名") == true)))
                benefit = 8;
            if (benefit <= 0) return false;
            var later = ResponseWindows(responses).Concat(LaterTieWindows(request.AreaUid, type)).ToArray();
            int temporary = Math.Clamp(_player.TemporaryMana, 0, mana);
            int assets = mana - temporary;
            var without = PlanWindowBudget(later, assets, uses, RenownBudget);
            var with = PlanWindowBudget(later, assets - Math.Max(0, 1 - temporary), uses - 1, RenownBudget);
            return benefit + with.Value >= without.Value;
        }
    }
}
