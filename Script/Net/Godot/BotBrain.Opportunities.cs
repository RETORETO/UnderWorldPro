using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Kind = Script.Net.PlayerIntent.Kind;

namespace Script.Net.Godot
{
    public static partial class BotBrain
    {
        // 该字段在模式请求里是可用掩码。选项下标才是回包值，不能拿效果下标回传。
        internal static IEnumerable<int> AvailableModes(ChoiceRequest request) =>
            Enumerable.Range(0, request.OptionLabels?.Count ?? 0).Where(index =>
                request.OptionDisabled == null || index >= request.OptionDisabled.Count || request.OptionDisabled[index]);

        // 与竞技评分共用时机、来源许可和能力目标投影。只在审计或探索时保存收益过滤前的动作。
        // 这是按座位可见信息预检的尝试机会。额外支付及后续选择仍由服务端逐次发问和确认。
        private sealed class OpportunitySet
        {
            private readonly GameSnapshot _snapshot;
            private readonly ActionContext _context;
            private readonly int _mana;
            private readonly List<string> _areas;
            private readonly ICollection<string> _excluded;
            private readonly BotTactics _tactics;
            private readonly HashSet<string> _visible;
            // 一个动作键对应同一来源和目标。防止多材料组合推高审计日志体积，按键最多记录 24 套支付。
            // 激活材料沿用 ActivationPlans 的 5 套备选，先覆盖各套材料，再依次展开可变费用。
            private const int MaxPayments = 24;
            private readonly Dictionary<string, List<PlannedAction>> _actions = new(StringComparer.Ordinal);

            internal OpportunitySet(GameSnapshot snapshot, ActionContext context, int mana, List<string> areas,
                ICollection<string> excluded, BotTactics tactics)
            {
                _snapshot = snapshot;
                _context = context;
                _mana = mana;
                _areas = areas;
                _excluded = excluded;
                _tactics = tactics;
                _visible = new HashSet<string>(StringComparer.Ordinal);
                foreach (var card in snapshot.Zones.Concat(snapshot.AreaCards))
                    if (card?.Uid != null && !card.IsHidden) _visible.Add(card.Uid);
                foreach (var entry in snapshot.Stack)
                    if (entry?.SourceUid != null)
                    {
                        if (entry.FaceDown || entry.PlayFaceDown) _visible.Remove(entry.SourceUid);
                        else _visible.Add(entry.SourceUid);
                    }
            }

            internal void Record(Kind kind, string key, params string[] args) =>
                Record(new PlannedAction { Kind = kind, Key = key, Args = args });

            private void Record(PlannedAction move)
            {
                if (_excluded?.Contains(move.Key) == true ||
                    move.Args.Length > 0 && !_visible.Contains(move.Args[0])) return;
                if (!_actions.TryGetValue(move.Key, out var moves)) _actions.Add(move.Key, moves = new());
                if (moves.Count >= MaxPayments || moves.Any(old => SameAction(old, move))) return;
                moves.Add(move);
                _context.ObserveOpportunity?.Invoke(move);
            }

            private static bool SameAction(PlannedAction a, PlannedAction b) =>
                a.Kind == b.Kind && a.Args.SequenceEqual(b.Args) && a.SacrificePrice == b.SacrificePrice &&
                a.VariableMana == b.VariableMana && a.CoreRenown == b.CoreRenown &&
                a.ActivationArea == b.ActivationArea && a.ActivationPayload == b.ActivationPayload &&
                (a.SacrificeUids == b.SacrificeUids || a.SacrificeUids != null && b.SacrificeUids != null &&
                    a.SacrificeUids.SequenceEqual(b.SacrificeUids)) &&
                (a.ActivationMaterials == b.ActivationMaterials ||
                    a.ActivationMaterials != null && b.ActivationMaterials != null &&
                    a.ActivationMaterials.Count == b.ActivationMaterials.Count &&
                    a.ActivationMaterials.All(pair => b.ActivationMaterials.TryGetValue(pair.Key, out var cards) &&
                        pair.Value.SequenceEqual(cards)));

            internal bool Includes(PlannedAction action) =>
                action.Key != null && _actions.TryGetValue(action.Key, out var variants) &&
                variants.Any(candidate => SameAction(candidate, action));

            // 同分时保持原竞技决策的顺序，未参与评分的方案排在所有已有评分之后。
            internal IReadOnlyList<(PlannedAction Action, double Score)> Rank(List<(PlannedAction Action, double Score)> offers)
            {
                var ranked = offers.Where(o => Includes(o.Action)).ToList();
                var scored = ranked.ToLookup(o => o.Action.Key, o => o.Action);
                foreach (var move in _actions.Values.SelectMany(m => m))
                    if (!scored[move.Key].Any(existing => SameAction(existing, move)))
                        ranked.Add((move, double.NegativeInfinity));
                return ranked;
            }

            private static IEnumerable<string[]> Sacrifices(string[] cards, int needed)
            {
                // 先枚举恰好能付的最小牺牲数，同一组材料只记录一次。
                for (int count = needed; count <= cards.Length; count++)
                {
                    var indices = Enumerable.Range(0, count).ToArray();
                    while (true)
                    {
                        yield return indices.Select(index => cards[index]).ToArray();
                        int pos = count - 1;
                        while (pos >= 0 && indices[pos] == cards.Length - count + pos) pos--;
                        if (pos < 0) break;
                        indices[pos]++;
                        for (int i = pos + 1; i < count; i++) indices[i] = indices[i - 1] + 1;
                    }
                }
            }

            internal void Play(ZoneCardRef card, PlayTargetSnap quote, CardCategory category,
                PlayTargetInfo? shape, int? cost, bool core, bool mainWindow)
            {
                if (quote.NormalPlayBlocked || quote.ChoicePending ||
                    _snapshot.View.AssetPlayBlockReasons?.ContainsKey(card.Uid) == true) return;
                string uid = card.Uid;
                void TryPlay(string area = null, string target = null)
                {
                    if (area == uid || area != null && !_visible.Contains(area) || target == uid || !quote.AllowsArea(area)) return;
                    // 暗藏者的牌面不可见，但公开的地区背面可以是投影明确允许的目标。
                    // 仅使用服务端报价中的实例号，不能把该实例加入可见来源或支付材料。
                    if (target != null && !_visible.Contains(target) &&
                        !(quote.TargetUids.Contains(target) && _snapshot.Zones.Any(c =>
                            c?.Uid == target && c.IsHidden && SnapshotFilter.IsAreaCovert(c)))) return;
                    var move = new PlannedAction
                    {
                        Kind = Kind.PlayCard,
                        Key = "play:" + uid + (area == null ? "" : "@" + area) + (target == null ? "" : "@" + target),
                        Args = target != null ? new[] { uid, area, target } : area != null ? new[] { uid, area } : new[] { uid },
                    };
                    if (_excluded?.Contains(move.Key) == true) return;
                    int? price = cost;
                    if (target != null && quote.TargetCosts != null)
                    {
                        if (!quote.TargetCosts.TryGetValue(target, out int targetPrice)) return;
                        price = targetPrice;
                    }
                    if (core && quote.CorePayment is { } payment)
                    {
                        int total = payment.OrdinaryMana + payment.RestTotal;
                        int first = Math.Max(payment.MinRenown, total - _mana);
                        int last = Math.Min(payment.MaxRenown, payment.RestTotal);
                        for (int renown = first; renown <= last && renown - first < MaxPayments; renown++)
                        {
                            move.CoreRenown = renown;
                            Record(move);
                        }
                        return;
                    }
                    if (mainWindow && area != null && quote.SacrificeDiscount is { PerCard: > 0 } discount)
                    {
                        // 当前服务端只在需要降费时给报价。若显式报出可全额支付，0 张只记为普通支付一次。
                        if (discount.BaseCost <= _mana) Record(move);
                        int needed = Math.Max(1, (int)Math.Ceiling((discount.BaseCost - _mana) / (double)discount.PerCard));
                        var victims = discount.Candidates.Where(_visible.Contains).Distinct().ToArray();
                        foreach (var group in Sacrifices(victims, needed).Take(MaxPayments))
                        {
                            move.SacrificeUids = group;
                            move.SacrificePrice = Math.Max(0, discount.BaseCost - group.Length * discount.PerCard);
                            Record(move);
                        }
                        return;
                    }
                    if (price == null || price < 0 || price > _mana) return;
                    if (card.Zone == CardZone.AssetZone && !card.IsTapped)
                        Record(Kind.TapForMana, "asset-play:" + uid, uid, PlayerIntent.AssetPlayPreparation);
                    else Record(move);
                }

                if (shape?.ServerDriven == true || category == CardCategory.QuestLand)
                {
                    TryPlay();
                    return;
                }
                if (shape?.RequiresAreaAndCard == true)
                {
                    foreach (string target in quote.TargetUids.Where(uid => !_areas.Contains(uid)))
                        foreach (string area in _areas) TryPlay(area, target);
                    return;
                }
                if (shape?.AreaOnly != true && quote.TargetUids is { Count: > 0 })
                {
                    foreach (string target in quote.TargetUids) TryPlay(target: target);
                    if (shape?.AllowsArea != true) return;
                }
                if (core || shape?.AreaOnly == true || shape?.AllowsArea == true ||
                    (category & CardCategory.Character) != 0 || shape == null && (category & CardCategory.Attachment) != 0)
                {
                    foreach (string area in _areas) TryPlay(area);
                    if (quote.OptionalArea) TryPlay();
                }
                else if (shape?.RequiresTarget != true) TryPlay();
            }

            internal void Ability(AbilityPick pick, string key, EffectData effect)
            {
                if (!_visible.Contains(pick.Uid)) return;
                var quote = _snapshot.View.ActivationAbilities.Find(row => row.SourceUid == pick.Uid && row.EffectId == pick.EffectId);
                // CollectAbilities 只从本席相同来源、相同效果的服务端目标清单产生 pick。
                // 允许按公开牌背选取地区暗藏者，不能把该 UID 放入可见牌或支付材料集合。
                if (pick.Target != null && !_visible.Contains(pick.Target) &&
                    (quote.TargetKindValue != (int)TargetKind.Covert ||
                     !_snapshot.Zones.Any(c => c?.Uid == pick.Target && c.IsHidden && SnapshotFilter.IsAreaCovert(c)))) return;
                if (_context.CanPayScoredAbilityCost?.Invoke(pick.Uid, pick.EffectId) == false) return;
                int price = quote.ManaPayment ?? _context.AbilityCost?.Invoke(pick.Uid, pick.EffectId) ?? effect?.Cost ?? 0;
                if (price > _mana || price < 0) return;
                var move = new PlannedAction
                {
                    Kind = Kind.ActivateAbility, Key = key,
                    Args = pick.Target == null ? new[] { pick.Uid, pick.EffectId } : new[] { pick.Uid, pick.EffectId, pick.Target },
                };
                void Submit(PlannedAction action)
                {
                    if (quote.LegalAreaUids == null) Record(action);
                    else
                        foreach (string area in quote.LegalAreaUids.Where(area => _areas.Contains(area) && _visible.Contains(area)))
                        {
                            action.ActivationArea = area;
                            action.ActivationMaterials ??= new Dictionary<ActivationCostSlot, ActivationPaymentSnap[]>();
                            action.Key = key + "@" + area;
                            Record(action);
                        }
                }
                if (quote.PaymentOptions is { Count: > 0 } options)
                {
                    var materials = options.Where(option => option.Slot != ActivationCostSlot.VariableMana)
                        .Select(option => option with
                        {
                            Candidates = option.Candidates.Where(c => _visible.Contains(c.Uid)).DistinctBy(c => c.Uid).ToList()
                        });
                    var plans = _tactics.ActivationPlans(pick.Uid, pick.EffectId, pick.Target, materials).ToArray();
                    var variable = options.Find(o => o.Slot == ActivationCostSlot.VariableMana);
                    int maximum = variable == null ? 0 : Math.Min(variable.Amount, _mana - price);
                    for (int x = maximum; x >= 0 && maximum - x < MaxPayments; x--)
                        foreach (var plan in plans)
                        {
                            move.ActivationMaterials = plan.Materials;
                            move.VariableMana = variable == null ? null : x;
                            Submit(move);
                        }
                }
                else Submit(move);
            }
        }
    }
}
