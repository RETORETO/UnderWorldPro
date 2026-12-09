using System;
using System.Collections.Generic;
using System.Linq;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Net;

public partial class TurnManager
{
    private string _publicHistoryMatchId = Guid.NewGuid().ToString("N");
    private readonly List<PublicHistoryEvent> _publicHistory = new();
    private long _publicHistorySeq;
    private StackEntry _publicHistorySettlement;
    private bool _publicHistoryInline;

    private void ResetPublicHistory()
    {
        _publicHistoryMatchId = Guid.NewGuid().ToString("N");
        _publicHistory.Clear();
        _publicHistorySeq = 0;
        _publicHistorySettlement = null;
        _publicHistoryInline = false;
        _revealLog.Clear();
        _revealSeq = 0;
    }

    private PublicHistoryEvent AppendPublicHistory(PublicHistoryKind kind, int seat = 0,
        string publicName = null, long actionSeq = 0, int points = 0, long revealSeq = 0,
        string effectText = null, string targetText = null, PublicHistoryOutcome outcome = PublicHistoryOutcome.Unspecified)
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
        };
        if (_publicHistory.Count == PublicHistoryEvent.Capacity) _publicHistory.RemoveAt(0);
        _publicHistory.Add(entry);
        return entry;
    }

    private void RecordPublicStackEntry(StackEntry entry)
    {
        if (!entry.IsCard && entry.Kind is not (ResolveKind.Trigger or ResolveKind.SpellCopyEffect)) return;
        var kind = entry.IsCard ? PublicHistoryKind.Play
            : entry.FromActivation ? PublicHistoryKind.Activate : PublicHistoryKind.Trigger;
        var card = entry.SourceCard ?? entry.StackEffect?.Source;
        if (card == null && !string.IsNullOrEmpty(entry.SourceCardUid))
            card = _cardManager?.GetInstance(entry.SourceCardUid);
        bool visible = !entry.PlayFaceDown && !entry.FaceDown && HasPublicHistoryFace(card)
            && !Script.Manager.TriggerRegistry.KeepsCovertShieldSourceFaceHidden(entry)
            && (entry.IsCard || entry.Kind == ResolveKind.SpellCopyEffect || IsPublicHistoryZone(card));
        string name = visible ? EffectDisplayText.CardNameOf(card) : null;
        string effect = visible && !entry.IsCard ? StackManager.BuildEffectCardText(entry) : null;
        entry.PublicHistoryStart = AppendPublicHistory(kind, entry.ControllerId, name,
            effectText: effect, targetText: visible ? DescribePublicStackTargets(entry) : null);
    }

    private static bool HasPublicHistoryFace(CardInstance card) =>
        card is { IsCovert: false, IsPlanFaceDown: false, IsHidden: false };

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
            if (!string.IsNullOrWhiteSpace(text) && !labels.Contains(text)) labels.Add(text);
        }
        void AddCard(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return;
            var target = _cardManager?.GetInstance(uid);
            if (IsPublicHistoryZone(target)) Add($"《{EffectDisplayText.CardNameOf(target)}》");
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
            var name = string.IsNullOrEmpty(uid) ? null : _areaManager?.GetAreaInstance(uid)?.AreaTemplate?.CardName;
            if (!string.IsNullOrEmpty(name)) Add($"〈{name}〉");
        }

        foreach (var target in entry.Targets)
        {
            if (target.Kind == StackTargetRef.RefKind.Card) AddCard(target.CardUid);
            else if (target.Kind == StackTargetRef.RefKind.Area) AddArea(target.AreaUid);
            else if (target.PlayerId > 0)
                Add(target.Kind == StackTargetRef.RefKind.Hand ? $"{target.PlayerId} 号玩家的手牌区" : $"{target.PlayerId} 号玩家");
        }
        foreach (var uid in EnumerateStackCardTargets(entry)) AddCard(uid);
        if (entry.IsCard || entry.FromActivation || entry.Kind == ResolveKind.SpellCopyEffect)
        {
            AddArea(entry.TargetAreaId);
            if (entry.TargetPlayerId > 0) Add($"{entry.TargetPlayerId} 号玩家");
            foreach (int seat in entry.TargetPlayerIds)
                if (seat > 0) Add($"{seat} 号玩家");
        }
        if (entry.ChosenStackEntry?.PublicHistoryStart?.PublicName is string stackName)
            Add($"堆叠上的《{stackName}》");
        return labels.Count > 0 ? string.Join("、", labels) : null;
    }

    private void AppendPublicStackResult(PublicHistoryKind kind, StackEntry entry)
    {
        var start = entry?.PublicHistoryStart;
        if (start == null) return;
        AppendPublicHistory(kind, start.Seat, start.PublicName, start.Seq,
            effectText: start.EffectText, targetText: start.TargetText, outcome: entry.HistoryOutcome);
        entry.PublicHistoryStart = null;
    }

    private void FinishPublicStackEntry()
    {
        // Gateway callbacks can finish synchronously while the rest of an entry still has to run.
        if (!_publicHistoryInline)
        {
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

    internal void RecordPublicGameOver(int winnerSeat) =>
        AppendPublicHistory(PublicHistoryKind.GameOver, winnerSeat);
}
