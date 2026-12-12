using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

public partial class TurnManager
{
    private string _publicHistoryMatchId = Guid.NewGuid().ToString("N");
    private readonly List<PublicHistoryEvent> _publicHistory = new();
    internal IReadOnlyList<PublicHistoryEvent> PublicHistory => _publicHistory;
    private long _publicHistorySeq;
    private StackEntry _publicHistorySettlement;
    private bool _publicHistoryInline;
    private int _historySettlementTurn = -1;
    private int _historySettlementOrder;

    private void ResetPublicHistory()
    {
        _publicHistoryMatchId = Guid.NewGuid().ToString("N");
        _publicHistory.Clear();
        _publicHistorySeq = 0;
        _publicHistorySettlement = null;
        _publicHistoryInline = false;
        _historySettlementTurn = -1;
        _historySettlementOrder = 0;
        _revealLog.Clear();
        _revealSeq = 0;
    }

    private PublicHistoryEvent AppendPublicHistory(PublicHistoryKind kind, int seat = 0,
        string publicName = null, long actionSeq = 0, int points = 0, long revealSeq = 0,
        string effectText = null, string targetText = null, PublicHistoryOutcome outcome = PublicHistoryOutcome.Unspecified,
        string actionText = null, string resultText = null, int? paidMana = null, bool faceDown = false,
        PublicHistoryKind? actionKind = null, int privateSeat = 0, string privateName = null, string costText = null)
    {
        var entry = new PublicHistoryEvent
        {
            Seq = ++_publicHistorySeq,
            Turn = TurnCount,
            Phase = (int)CurrentPhase,
            CombatArea = IsCombatPhase(CurrentPhase) ? CurrentCombatAreaNo : 0,
            Kind = kind,
            Seat = seat,
            PublicName = publicName,
            EffectText = effectText,
            TargetText = targetText,
            Outcome = outcome,
            ActionSeq = actionSeq,
            RevealSeq = revealSeq,
            Points = points,
            ActionKind = actionKind,
            ActionText = actionText,
            ResultText = resultText,
            PaidMana = paidMana,
            FaceDown = faceDown,
            PrivateSeat = privateSeat,
            PrivateName = privateName,
            CostText = costText,
        };
        if (_publicHistory.Count == PublicHistoryEvent.Capacity) _publicHistory.RemoveAt(0);
        _publicHistory.Add(entry);
        return entry;
    }

    private void RecordPublicStackEntry(StackEntry entry)
    {
        if (entry.Kind == ResolveKind.AreaWon)
        {
            entry.PublicHistoryStart = AppendPublicHistory(PublicHistoryKind.WinArea, entry.WinnerId,
                targetText: HistoryAreaName(entry.WonAreaUid));
            return;
        }
        if (!entry.IsCard && entry.Kind is not (ResolveKind.Trigger or ResolveKind.SpellCopyEffect)) return;
        var card = entry.SourceCard ?? entry.StackEffect?.Source;
        if (card == null && !string.IsNullOrEmpty(entry.SourceCardUid))
            card = _cardManager?.GetInstance(entry.SourceCardUid);
        var kind = entry.Kind is ResolveKind.AmbushReveal or ResolveKind.AmbushRevealAreaAttachment
            ? PublicHistoryKind.RevealCovert
            : entry.IsCard && SecretPlanRule.IsSecretPlan(card) ? PublicHistoryKind.PlayPlan
            : entry.IsCard ? PublicHistoryKind.Play
            : entry.FromActivation ? PublicHistoryKind.Activate : PublicHistoryKind.Trigger;
        bool isArea = card?.AreaTemplate != null && !entry.IsCard
            && ReferenceEquals(_areaManager?.GetAreaInstance(card.UID), card);
        bool visible = !entry.PlayFaceDown && !entry.FaceDown && HasPublicHistoryFace(card)
            && !Script.Manager.TriggerRegistry.KeepsCovertShieldSourceFaceHidden(entry)
            && (entry.IsCard || isArea || entry.Kind == ResolveKind.SpellCopyEffect || IsPublicHistoryZone(card));
        string name = visible ? EffectDisplayText.CardNameOf(card) : null;
        string effect = visible && (!entry.IsCard || entry.ModeIndex >= 0 || entry.ModePicks?.Count > 0)
            ? StackManager.BuildEffectCardText(entry) : null;
        string actionText = kind == PublicHistoryKind.Play && visible ? entry.Kind switch
        {
            ResolveKind.PlayToArea => "打出角色",
            ResolveKind.EventToGraveyard => "打出事务",
            ResolveKind.Attachment => "打出附属",
            ResolveKind.NewArea => "打出地区牌",
            _ => "打出",
        } : null;
        if (isArea && entry.FromActivation) actionText = "地区行动能力";
        if (entry.HistoryRevealedPlan && visible) actionText = "公开秘密计划";
        int privateSeat = kind == PublicHistoryKind.PlayPlan && entry.PlayFaceDown ? entry.ControllerId : 0;
        entry.PublicHistoryStart = AppendPublicHistory(kind, entry.ControllerId, name,
            effectText: effect, targetText: visible ? DescribePublicStackTargets(entry) : null,
            actionText: actionText, paidMana: visible ? entry.HistoryPaidMana : null, faceDown: entry.PlayFaceDown,
            privateSeat: privateSeat, privateName: privateSeat > 0 ? EffectDisplayText.CardNameOf(card) : null,
            costText: visible ? entry.HistoryCostText : null);
        if (visible && entry.PublicHistoryStart is { } published)
        {
            published.PublicTemplateUid = card?.Template?.UID;
            published.PublicEffectId = entry.EffectDataEffect?.EffectId ?? entry.StackEffect?.EffectDataRef?.EffectId;
            published.TargetPlayerId = entry.TargetPlayerId;
        }
    }

    private static bool HasPublicHistoryFace(CardInstance card) =>
        card is { IsCovert: false, IsPlanFaceDown: false, IsHidden: false, IsSealedFaceDown: false };

    private string HistoryAreaName(string uid)
    {
        var name = string.IsNullOrEmpty(uid) ? null : _areaManager?.GetAreaInstance(uid)?.AreaTemplate?.CardName;
        return string.IsNullOrEmpty(name) ? null : $"〈{name}〉";
    }

    private static bool IsPublicHistoryZone(CardInstance card)
    {
        if (!HasPublicHistoryFace(card)) return false;
        if (card.CurrentZone == CardZone.AttachedZone)
            return card.AttachedTo == null || IsPublicHistoryZone(card.AttachedTo);
        return card.CurrentZone is CardZone.AreaZone or CardZone.AssetZone or CardZone.CouncilZone
            or CardZone.Graveyard or CardZone.HeadquartersZone or CardZone.ScoreZone or CardZone.CoreZone;
    }

    private string DescribePublicStackTargets(StackEntry entry)
    {
        var labels = new List<string>();
        void Add(string text)
        {
            if (!string.IsNullOrWhiteSpace(text)) labels.Add(text);
        }
        var seenCardUids = new HashSet<string>(StringComparer.Ordinal);
        var seenAreas = new HashSet<string>(StringComparer.Ordinal);
        var seenPlayers = new HashSet<(int, bool)>();
        void AddCard(string uid)
        {
            if (string.IsNullOrEmpty(uid) || !seenCardUids.Add(uid)) return;
            var target = _cardManager?.GetInstance(uid);
            if (IsPublicHistoryZone(target)) Add($"《{EffectDisplayText.CardNameOf(target)}》");
            else if (target is { IsCovert: true, CurrentZone: CardZone.AreaZone })
                Add(HistoryAreaName(target.ZoneDetailId) is string area ? $"{area}的暗藏者" : "暗藏者");
            else if (target is { IsPlanFaceDown: true, CurrentZone: CardZone.AttachedZone })
                Add("一张秘密计划");
            else if (target?.CurrentZone == CardZone.Stack)
            {
                var pending = _stackManager.Entries.FirstOrDefault(candidate => candidate.SourceCardUid == uid);
                string name = pending?.PublicHistoryStart?.PublicName;
                Add(name == null ? "堆叠上的牌" : $"堆叠上的《{name}》");
            }
            else if (target?.CurrentZone is CardZone.AreaZone or CardZone.AttachedZone or CardZone.AssetZone)
                Add("场上一张牌");
        }
        void AddArea(string uid)
        {
            if (!string.IsNullOrEmpty(uid) && seenAreas.Add(uid)) Add(HistoryAreaName(uid));
        }
        void AddPlayer(int seat, bool hand = false)
        {
            if (seat > 0 && seenPlayers.Add((seat, hand)))
                Add(hand ? $"{seat} 号玩家的手牌区" : $"{seat} 号玩家");
        }

        foreach (var target in entry.Targets)
        {
            if (target.Kind == StackTargetRef.RefKind.Card) AddCard(target.CardUid);
            else if (target.Kind == StackTargetRef.RefKind.Area) AddArea(target.AreaUid);
            else AddPlayer(target.PlayerId, target.Kind == StackTargetRef.RefKind.Hand);
        }
        foreach (var uid in EnumerateStackCardTargets(entry)) AddCard(uid);
        if (entry.IsCard || entry.FromActivation || entry.Kind == ResolveKind.SpellCopyEffect)
        {
            AddArea(entry.TargetAreaId);
            AddPlayer(entry.TargetPlayerId);
            foreach (int seat in entry.TargetPlayerIds)
                AddPlayer(seat);
        }
        if (entry.ChosenStackEntry?.PublicHistoryStart?.PublicName is string stackName)
            Add($"堆叠上的《{stackName}》");
        return labels.Count > 0 ? string.Join("、", labels.GroupBy(label => label)
            .Select(group => group.Count() == 1 ? group.Key : $"{group.Key} ×{group.Count()}")) : null;
    }

    private void AppendPublicStackResult(PublicHistoryKind kind, StackEntry entry)
    {
        var start = entry?.PublicHistoryStart;
        if (start == null) return;
        string result = entry.HistoryOutcome == PublicHistoryOutcome.Succeeded && kind == PublicHistoryKind.Resolved
            ? start.Kind switch
            {
                PublicHistoryKind.RevealCovert when entry.HistoryDetails == null => "已现身",
                PublicHistoryKind.PlayPlan => "秘密计划已放置",
                _ => null,
            } : null;
        string publicDetails = JoinHistoryDetails(result, entry.HistoryDetails);
        var finish = AppendPublicHistory(kind, start.Seat, start.PublicName, start.Seq,
            effectText: start.EffectText, targetText: start.TargetText, outcome: entry.HistoryOutcome,
            actionText: start.ActionText, actionKind: start.Kind, resultText: publicDetails,
            paidMana: start.PaidMana, faceDown: start.FaceDown,
            privateSeat: start.PrivateSeat, privateName: start.PrivateName, costText: start.CostText);
        if (kind != PublicHistoryKind.Terminated)
        {
            if (_historySettlementTurn != TurnCount)
            {
                _historySettlementTurn = TurnCount;
                _historySettlementOrder = 0;
            }
            finish.SettlementOrder = ++_historySettlementOrder;
        }
        if (entry.HistoryInspections is { } inspections)
        {
            if (inspections[0].Count > 0) finish.SeatOneResult = JoinHistoryDetails(publicDetails, inspections[0]);
            if (inspections[1].Count > 0) finish.SeatTwoResult = JoinHistoryDetails(publicDetails, inspections[1]);
        }
        entry.PublicHistoryStart = null;
    }

    private void FinishPublicStackEntry()
    {
        // Gateway callbacks can finish synchronously while the rest of an entry still has to run.
        if (!_publicHistoryInline)
        {
            if (_publicHistorySettlement != null) OnStackEntryFinished?.Invoke(_publicHistorySettlement);
            AppendPublicStackResult(PublicHistoryKind.Resolved, _publicHistorySettlement);
            _publicHistorySettlement = null;
        }
        _stackManager?.MarkResolutionFinished();
    }

    private void RecordPublicTargetLost(StackEntry entry)
    {
        AppendPublicStackResult(PublicHistoryKind.TargetLost, entry);
    }

    internal void RecordPublicTermination(StackEntry entry)
    {
        AppendPublicStackResult(PublicHistoryKind.Terminated, entry);
    }

    internal void RecordPublicIncompleteEffect(bool skipped = false)
    {
        if (_publicHistorySettlement is { PublicHistoryStart: not null } entry)
            entry.HistoryOutcome = skipped && entry.HistoryOutcome != PublicHistoryOutcome.Incomplete
                ? PublicHistoryOutcome.Skipped : PublicHistoryOutcome.Incomplete;
    }

    internal void RecordPublicGameOver(int winnerSeat)
    {
        if (_publicHistory.LastOrDefault() is { Kind: PublicHistoryKind.Concede } concede && concede.Seat + winnerSeat == 3)
            return;
        AppendPublicHistory(PublicHistoryKind.GameOver, winnerSeat);
    }

    internal void RecordHistoryConcession(int loserSeat) =>
        AppendPublicHistory(PublicHistoryKind.Concede, loserSeat,
            resultText: loserSeat == 1 ? "2 号玩家获胜" : "1 号玩家获胜");

    internal void RecordHistoryInspection(int viewer, IEnumerable<CardInstance> cards)
    {
        if (_publicHistorySettlement?.PublicHistoryStart == null || viewer is not (1 or 2)) return;
        var names = cards.Where(card => card != null).Select(EffectDisplayText.CardNameOf).ToArray();
        if (names.Length == 0) return;
        RecordHistoryPrivateDetail(viewer, $"检视正面　《{string.Join("》《", names)}》");
    }

    private static string JoinHistoryDetails(string first, IEnumerable<string> details)
    {
        if (details == null) return first;
        return string.Join("\n", (first == null ? details : details.Prepend(first)));
    }

    internal void RecordHistoryEffectDetail(string detail)
    {
        if (_publicHistorySettlement is not { PublicHistoryStart: not null } entry) return;
        var details = entry.HistoryDetails ??= new List<string>();
        if (details.Count < 20) details.Add(detail);
    }

    internal void RecordHistoryPrivateDetail(int viewer, string detail)
    {
        if (_publicHistorySettlement is not { PublicHistoryStart: not null } entry || viewer is not (1 or 2)) return;
        entry.HistoryInspections ??= new[] { new List<string>(), new List<string>() };
        var details = entry.HistoryInspections[viewer - 1];
        if (details.Count < 12) details.Add(detail);
    }

    internal void RecordHistoryMovement(CardInstance card, CardZone prior, CardZone destination, int playerId)
    {
        if (prior == destination) return;
        if (destination == CardZone.Hand && prior != CardZone.Deck)
            RecordHistoryEffectDetail($"一张牌移入玩家 {playerId} 的手牌");
        else if (destination == CardZone.Deck)
            RecordHistoryEffectDetail($"一张牌回到玩家 {playerId} 的牌库");
        else if (destination == CardZone.SealedZone)
            RecordHistoryEffectDetail(HasPublicHistoryFace(card) ? $"封印《{EffectDisplayText.CardNameOf(card)}》"
                : "背面封印一张牌");
    }

    internal void RecordHistoryAreaMovement(CardInstance card, CardZone prior, string priorArea, string area)
    {
        if (_publicHistorySettlement?.PublicHistoryStart == null || prior == CardZone.Stack || priorArea == area) return;
        if (HistoryAreaName(area) is not string destination) return;
        RecordHistoryEffectDetail($"{HistoryPublicCardLabel(card)}移至{destination}");
    }

    internal void RecordHistoryMarkerRemoval(string areaUid, int playerId, int amount) =>
        RecordHistoryEffectDetail($"{HistoryAreaName(areaUid)}移除玩家 {playerId} 的 {amount} 个势力标志");

    internal void RecordHistoryEffectFlip(CardInstance card, string areaUid) =>
        RecordHistoryEffectDetail($"{HistoryAreaName(areaUid)}的暗藏者翻开为{HistoryPublicCardLabel(card)}");

    internal void RecordHistoryDamage(CardInstance card, int amount, bool trauma, bool combat, bool prevented)
    {
        if (_publicHistorySettlement?.PublicHistoryStart == null
            && (!combat || CurrentPhase != TurnPhase.CombatStrength || string.IsNullOrEmpty(CurrentCombatAreaUid))) return;
        string type = trauma ? "创伤" : "伤害";
        string detail = prevented
            ? $"{HistoryPublicCardLabel(card)}的 {amount} 点{type}被防止"
            : $"{HistoryPublicCardLabel(card)}实际承受 {amount} 点{type}";
        if (_publicHistorySettlement?.PublicHistoryStart != null) RecordHistoryEffectDetail(detail);
        else RecordHistoryCombat(CurrentCombatAreaUid, "战斗对抗", detail);
    }

    internal void RecordHistoryCombat(string areaUid, string action, string detail, int privateViewer = 0,
        string privateDetail = null)
    {
        var area = HistoryAreaName(areaUid);
        var start = _publicHistory.LastOrDefault(ev => ev.Kind == PublicHistoryKind.Combat
            && ev.Turn == TurnCount && ev.Phase == (int)CurrentPhase
            && ev.TargetText == area && ev.ActionText == action);
        var row = AppendPublicHistory(start == null ? PublicHistoryKind.Combat : PublicHistoryKind.EffectDetail,
            actionSeq: start?.Seq ?? 0, targetText: area, actionText: action, resultText: detail,
            actionKind: PublicHistoryKind.Combat);
        if (privateViewer == 1) row.SeatOneResult = JoinHistoryDetails(detail, new[] { privateDetail });
        if (privateViewer == 2) row.SeatTwoResult = JoinHistoryDetails(detail, new[] { privateDetail });
    }

    internal static string HistoryPublicCardLabel(CardInstance card) =>
        IsPublicHistoryZone(card) ? $"《{EffectDisplayText.CardNameOf(card)}》" : "一张牌";
}
