using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Script.Net;

namespace Script.UI
{
    public partial class ArenaOl
    {
        private PickCall _fieldTimeMarkers;
        private readonly List<string> _timeMarkerPicks = new();

        // 两种窗口都按一次点击一个标志记录，提交时才合并为服务端要求的逐卡数量。
        private bool OpenTimeMarkerCost(ChoiceRequest req)
        {
            var manager = _matchClient?.ClientCardManager;
            if (manager == null || req.OptionUids == null || req.OptionUids.Count == 0) return false;
            bool split = req.OptionMaxAmounts?.Count > 0;
            if (split && req.OptionMaxAmounts.Count != req.OptionUids.Count) return false;
            var limits = new Dictionary<string, int>();
            var call = new PickCall
            {
                Title = "移除时间标志",
                Hint = "左键增加 1 个，右键撤销 1 个，选好后确认",
                ChooserId = req.PlayerId > 0 ? req.PlayerId : _viewSeat,
                TimeMarkerLimits = limits,
                AllowCancel = true,
                CancelLabel = "取消",
                ChoiceRequest = req,
                OnCancelled = () => ReplyChoice(new ChoiceResult { RequestId = req.RequestId, Cancelled = true }),
            };
            for (int i = 0; i < req.OptionUids.Count; i++)
            {
                var uid = req.OptionUids[i];
                if (string.IsNullOrEmpty(uid)) return false;
                var card = manager.GetInstance(uid);
                if (card == null) return false; // 不可只呈现部分候选
                int available = split ? req.OptionMaxAmounts[i] : Math.Max(1,
                    card.Counters.GetValueOrDefault("时间标志") + card.Counters.GetValueOrDefault("时间标记"));
                if (!limits.TryAdd(uid, available)) return false;
                call.Cards.Add(card);
            }
            // 固定单卡代价只选来源。额外费用可从 0 开始，NumberMax 单独出现时仅为上限。
            call.MinCount = split ? Math.Max(req.NumberMin, req.Amount) : 1;
            call.MaxCount = !split ? 1 : req.NumberMax > 0 ? req.NumberMax : limits.Values.Sum();
            call.OnMultiConfirmed = picks =>
            {
                var result = new ChoiceResult { RequestId = req.RequestId, Cancelled = false };
                if (!split) result.SelectedUid = picks[0];
                else foreach (var group in picks.GroupBy(uid => uid))
                {
                    result.SelectedUids.Add(group.Key);
                    result.SelectedAmounts.Add(group.Count());
                }
                ReplyChoice(result);
            };
            return PresentPick(CardPickChannel.Decide(call.Cards, call.ChooserId, multiSelect: true), call);
        }

        private bool BeginFieldTimeMarkers(PickCall call)
        {
            EnsureTargetWindow();
            if (_onlineTargetWindow == null) return false;
            _fieldTimeMarkers = call;
            _timeMarkerPicks.Clear();
            _activationSelectionBusy = true;
            _activationTargetActive = false;
            _activationLegalCardUids.Clear();
            _activationLegalCardUids.UnionWith(call.TimeMarkerLimits.Keys);
            _onlineTargetWindow.OnTargetPicked = null;
            _onlineTargetWindow.OnExtra = null;
            _onlineTargetWindow.OnCancelled = () =>
            {
                ClearActivationTargetSelection();
                call.OnCancelled();
            };
            _onlineTargetWindow.OnMultiConfirmed = () =>
            {
                if (_timeMarkerPicks.Count < call.MinCount || _timeMarkerPicks.Count > call.MaxCount) return;
                var picks = new List<string>(_timeMarkerPicks);
                ClearActivationTargetSelection();
                call.OnMultiConfirmed(picks);
            };
            _onlineTargetWindow.SetBlocking(false);
            _onlineTargetWindow.OpenMultiPick(call.Hint, windowTitle: call.Title);
            RefreshFieldTimeMarkers();
            return true;
        }

        private void ChangeFieldTimeMarkers(string uid, int delta)
        {
            var call = _fieldTimeMarkers;
            if (call == null || !call.TimeMarkerLimits.TryGetValue(uid, out int cap)) return;
            if (delta > 0)
            {
                if (_timeMarkerPicks.Count >= call.MaxCount || _timeMarkerPicks.Count(id => id == uid) >= cap) return;
                _timeMarkerPicks.Add(uid);
            }
            else
            {
                int last = _timeMarkerPicks.LastIndexOf(uid);
                if (last < 0) return;
                _timeMarkerPicks.RemoveAt(last);
            }
            RefreshFieldTimeMarkers();
        }

        private Control TimeMarkerHost(string uid)
            => _cardUIMap.TryGetValue(uid, out var card) ? card : _councilCardUIMap.GetValueOrDefault(uid);

        private void RefreshFieldTimeMarkers()
        {
            var call = _fieldTimeMarkers;
            foreach (var (uid, cap) in call.TimeMarkerLimits)
            {
                var host = TimeMarkerHost(uid);
                if (!GodotObject.IsInstanceValid(host)) continue;
                int selected = _timeMarkerPicks.Count(id => id == uid);
                bool candidate = selected < cap && _timeMarkerPicks.Count < call.MaxCount;
                if (host is CardUI card)
                {
                    card.SetTargetHighlight(candidate);
                    card.SetPickedHighlight(selected > 0);
                }
                if (host is CouncilCardUI council) council.SetTimeChoice(candidate,selected > 0);
                CardBadges.ShowTimeAllocation(host, selected, cap);
            }
            int total = _timeMarkerPicks.Count;
            string range = call.MinCount == call.MaxCount ? $"须选 {call.MaxCount} 个" : $"可选 {call.MinCount}～{call.MaxCount} 个";
            _onlineTargetWindow.SetMultiPick(call.Hint, $"已选 {total} 个时间标志（{range}）",
                total >= call.MinCount && total <= call.MaxCount);
        }

        private void ClearFieldTimeMarkers()
        {
            if (_fieldTimeMarkers == null) return;
            foreach (string uid in _fieldTimeMarkers.TimeMarkerLimits.Keys)
            {
                var host = TimeMarkerHost(uid);
                if (!GodotObject.IsInstanceValid(host)) continue;
                if (host is CardUI card) card.SetPickedHighlight(false);
                if (host is CouncilCardUI council) council.SetTimeChoice(false,false);
                CardBadges.ClearTimeAllocation(host);
            }
            _fieldTimeMarkers = null;
            _timeMarkerPicks.Clear();
            if (GodotObject.IsInstanceValid(_onlineTargetWindow))
            {
                _onlineTargetWindow.OnCancelled = null;
                _onlineTargetWindow.OnMultiConfirmed = null;
            }
        }
    }
}
