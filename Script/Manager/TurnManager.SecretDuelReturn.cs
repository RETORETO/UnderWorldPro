using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;

public partial class TurnManager
{
    private readonly List<SecretDuelReturn> _pendingDuelCardReturns = new();

    internal void DeferDuelCardReturns(SecretDuelReturn pending) => _pendingDuelCardReturns.Add(pending);

    // 仅由触发阶段的闲置收尾调用。已结算的展示条目可能还在 UI 的 Resolving 位置，
    // 但只有仍排队或尚未结算的条目需要继续保留这两张牌。
    private bool TryCompleteDuelCardReturns()
    {
        var pending = _pendingDuelCardReturns.FirstOrDefault(duel =>
            !_stagedTriggers.Any(t => ReferenceEquals(t.DuelShownReturn, duel))
            && _stackManager?.Entries.Any(e => ReferenceEquals(e.StackEffect?.DuelShownReturn, duel)) != true);
        if (pending == null) return false;

        _pendingDuelCardReturns.Remove(pending);
        EE?.CompleteDeferredDuelCardReturns(pending);
        return true;
    }
}
