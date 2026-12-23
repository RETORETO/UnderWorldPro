using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;
using Script.Manager;
using Script.Net;

namespace Script.UI
{
    public partial class ArenaOl
    {
        private CardUI _pressedHand;
        private string _pressedUid;
        private int _pressedVersion;
        private Vector2 _pressPoint;
        private bool _movedHand;
        private CardUI _previewHand;
        private MaskMode _previewMask;

        private bool HandInputFree => !PhaseInputLocked && !_handPickActive && !_activationSelectionBusy
            && !_noticeWindowOpen && _awaitingAnswerSeat == 0 && _choicesAwaitingPresentation.Count == 0
            && _pmArmedKey == null && !_activationTargetActive && !_onlineCombatWindowOpen
            && !(GodotObject.IsInstanceValid(_onlinePickWindow) && _onlinePickWindow.Visible);

        private bool LocalHandCard(CardUI ui) => GodotObject.IsInstanceValid(ui) && ui.IsVisibleInTree()
            && ui.Instance is { IsHidden: false, CurrentZone: CardZone.Hand }
            && _localHandOwner == _viewSeat && ui.GetParent() == _localHand
            && _matchClient != null && IsLocalPlayer(_localHandOwner);

        private bool PressHand(CardUI ui, Vector2 point)
        {
            HealStaleLocalModalFlag();
            if (!LocalHandCard(ui) || !HandInputFree) return true;
            CancelHandPress();
            _pressedHand = ui;
            _pressedUid = ui.Instance.UID;
            _pressedVersion = ui.Instance.VersionId;
            _pressPoint = point;
            _movedHand = false;
            if (HandControls.Mode == HandPlayMode.Drag && ui.CanDrag) ui.BeginDrag();
            return true;
        }

        private void CancelHandPress()
        {
            if (GodotObject.IsInstanceValid(_pressedHand) && _pressedHand.IsDragging)
            {
                _pressedHand.CancelDrag();
                ClearHandDragTargetHighlights();
                if (_handTargetArrow != null) _handTargetArrow.Visible = false;
            }
            _pressedHand = null;
        }

        private bool ConsumeHandGesture(InputEvent ev)
        {
            var card = _pressedHand;
            if (card == null) return false;
            if (!LocalHandCard(card) || card.Instance.UID != _pressedUid || card.Instance.VersionId != _pressedVersion
                || !HandInputFree ||
                ev is InputEventScreenTouch { Pressed: true, Index: > 0 } or InputEventScreenTouch { Canceled: true }
                || ev.IsActionPressed("ui_cancel"))
            {
                CancelHandPress();
                return false;
            }
            if (ev is not InputEventMouse pointer) return false;
            bool release = ev is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false };
            if (!release && ev is not InputEventMouseMotion) return false;
            if (!_movedHand && pointer.GlobalPosition.DistanceTo(_pressPoint) > 10)
            {
                _movedHand = true;
                if (HandControls.Drag && card.CanDrag && !card.IsDragging) card.BeginDrag();
                if (card.IsDragging) _hoverPreview.HidePreview();
            }
            if (!release) return !card.IsDragging;
            _pressedHand = null;
            if (_movedHand)
            {
                if (card.IsDragging) card.EndDrag(pointer.GlobalPosition);
            }
            else
            {
                if (card.IsDragging) card.CancelDrag();
                ClearHandDragTargetHighlights();
                if (_handTargetArrow != null) _handTargetArrow.Visible = false;
                if (_previewHand == card && _hoverPreview.CurrentOwner == card)
                    CloseHandPreview();
                else ShowHandPreview(card);
            }
            return true;
        }

        private void CloseHandPreview()
        {
            _previewHand = null;
            _hoverPreview.HidePreview();
        }

        private void ShowHandPreview(CardUI card)
        {
            if (!LocalHandCard(card)) return;
            CloseHandPreview();
            _hoverPreview.ShowFor(card.Instance, card.GetVisualGlobalRect(), card, PreviewSide.Above);
            _hoverPreview.PinCurrent();
            _previewHand = card;
            _previewMask = _maskMode;
            RefreshHandAction();
        }

        private void ReturnToHandPreview(CardInstance source)
        {
            if (HandControls.Click && source?.CurrentZone == CardZone.Hand &&
                _cardUIMap.TryGetValue(source.UID, out var ui) && LocalHandCard(ui) && ui.Instance == source)
                ShowHandPreview(ui);
        }

        private bool CanClickPlay(CardUI card)
        {
            if (!HandControls.Click || !HandInputFree || !LocalHandCard(card) || _previewMask != _maskMode ||
                _matchClient.LastSnapshot is not { ActionWindowLocked: false } snap ||
                snap.PriorityPlayerId != _actingSeat || !IsDraggableUnderOnlineMask(card.Instance)) return false;
            if (_maskMode != MaskMode.None) return true;
            var inst = card.Instance;
            if (snap.View?.PlayLockedByStack == true || inst.PlayerTemplate?.CannotBePlayedNormally != false) return false;
            var quote = snap.View?.PlayTargets?.Find(p => p.SourceUid == inst.UID)?.MinimumPlayMana;
            if (quote.HasValue && _matchClient.ClientPlayerManager?.GetAvailableMana(_actingSeat) < quote.Value) return false;
            return PassLocalPlayGate(inst, out _);
        }

        private HandPlayMode _appliedMode = HandControls.Mode;

        private void RefreshHandAction()
        {
            // 模式切换不会产生对局快照，已有手牌也要按当前蒙版重新计算拖拽权限。
            if (_appliedMode != HandControls.Mode)
            {
                _appliedMode = HandControls.Mode;
                CancelHandPress();
                ApplyOnlineMaskDragGate();
            }
            if (_pressedHand != null && (!HandInputFree || !LocalHandCard(_pressedHand) || _hoverPreview.Pinching))
                CancelHandPress();
            if (_previewHand != null && (!_hoverPreview.ClickPinned || _hoverPreview.CurrentOwner != _previewHand ||
                !LocalHandCard(_previewHand) || _hoverPreview.Current != _previewHand.Instance || _previewMask != _maskMode))
            {
                if (_hoverPreview.CurrentOwner == _previewHand) _hoverPreview.HidePreview();
                _previewHand = null;
            }
            RefreshPreviewActions(_hoverPreview);
            for (var peek = _badgePeek; GodotObject.IsInstanceValid(peek) && peek.Visible; peek = peek.NestedPeek)
                if (!peek.BrowseOnly) RefreshPreviewActions(peek.MemberPreview);
        }

        private bool PreviewActionHit(Vector2 point)
        {
            if (_hoverPreview?.ActionHit(point) == true) return true;
            for (var peek = _badgePeek; GodotObject.IsInstanceValid(peek) && peek.Visible; peek = peek.NestedPeek)
                if (peek.MemberPreview?.ActionHit(point) == true) return true;
            return false;
        }

        private bool PreviewReady(CardHoverPreview preview, GameSnapshot snap) =>
            preview.ClickPinned && preview.IsShowing && HandInputFree && _actingSeat == _viewSeat &&
            snap is { ActionWindowLocked: false } && snap.PriorityPlayerId == _actingSeat &&
            (snap.View == null || snap.View.ViewerPlayerId == _viewSeat);

        private void RefreshPreviewActions(CardHoverPreview preview)
        {
            if (!GodotObject.IsInstanceValid(preview)) return;
            var snap = _matchClient?.LastSnapshot;
            if (!PreviewReady(preview, snap) || string.IsNullOrEmpty(preview.SourceUid) ||
                preview.Current?.IsHidden == true || _badgePeek?.AwaitingTap(preview.SourceUid) == true ||
                (_maskMode != MaskMode.None && _previewHand == null))
            {
                if (preview.ActionSnapshot != null) preview.ClearActions();
                return;
            }
            string uid = preview.SourceUid;
            if (preview.ActionSnapshot != snap || preview.ActionSource != uid)
            {
                preview.ClearActions();
                preview.ActionSnapshot = snap;
                preview.ActionSource = uid;
                BuildPreviewActions(preview, snap, uid);
            }
            if (preview.ActionCount > 0) preview.LayoutActionFooter(_pmPad?.OpenBodyBounds ?? default);
        }

        private void BuildPreviewActions(CardHoverPreview preview, GameSnapshot snap, string uid)
        {
            var inst = preview.Current;
            var view = snap.View;
            void Add(string name, string text, System.Action submit, string hint = "")
            {
                preview.AddAction(name, text, () =>
                {
                    if (_matchClient?.LastSnapshot != snap || !PreviewReady(preview, snap) ||
                        preview.SourceUid != uid || preview.Current != inst || inst?.IsHidden == true ||
                        _badgePeek?.AwaitingTap(uid) == true) return;
                    preview.HidePreview();
                    if (name != "TapForMana") _badgePeek?.HideNow();
                    submit();
                }, hint);
            }
            if (preview == _hoverPreview && _previewHand != null && CanClickPlay(_previewHand))
                preview.AddAction("PlayFromHand", _maskMode switch
                {
                    MaskMode.DeployCovert => "派遣暗藏",
                    MaskMode.EstablishAsset => "建立资产",
                    _ => "打出"
                }, PlayPreviewCard);
            if (_maskMode != MaskMode.None || view == null) return;
            if (view.AreaAbilities?.Exists(a => a.AreaUid == uid && a.Activatable) == true)
            {
                Add("ActivateArea", "激活行动", () => OnOnlineAreaDoubleClicked(uid));
                return;
            }
            if (inst == null) return;
            if (inst.CurrentZone == CardZone.AssetZone && CanPlayFromAssetNow(inst, out _))
                Add("PlayAsset", "打出", () => TryPlayFromAsset(inst));
            if (inst.CurrentZone == CardZone.SealedZone && view.SealedPlayUids?.Contains(uid) == true)
                Add("PlaySealed", "打出", () => {
                    if ((inst.EffectiveCategoryFlag & CardCategory.Character) != 0) BeginOnlinePlayAreaSelection(inst);
                    else BeginOnlinePlayCardTargetSelection(inst);
                });
            if (inst.CurrentZone.IsGraveyardLike() && inst.ControllerId == _viewSeat && IsGraveyardPlaySource(inst)
                && _matchClient.ClientTurnManager?.CanPlayFromGraveyardNow(inst, out _, true) == true)
                Add("PlayGraveyard", "打出", () => OpenOnlineGraveyardAreaChoice(inst));
            if (view.ActivatableUids?.Contains(uid) == true)
            {
                if (preview.CurrentOwner is CouncilCardUI council)
                    Add("ActivateCouncil", "激活行动", () => OnCouncilDoubleClicked(council));
                else
                {
                    var effects = CollectOnlineActivateAbilities(inst);
                    effects.RemoveAll(e => IsActivationEffectDisabled(inst, e));
                    if (effects.Count > 4)
                        Add("ActivateAbility", "激活行动…", () => ShowOnlineEffectChoice(inst, effects));
                    else for (int i = 0; i < effects.Count; i++)
                    {
                        var effect = effects[i];
                        Add(i == 0 ? "ActivateAbility" : "ActivateAbility" + (i + 1),
                            effects.Count == 1 ? "激活行动" : "行动 " + (i + 1),
                            () => ChooseActivationAbility(inst, effect), GetActivationAbilityLabel(effect));
                    }
                }
            }
            if (view.AdvancePlanUids?.Contains(uid) == true)
                Add("AdvancePlan", "推进", () => SubmitAdvancePlan(inst, "悬浮卡"));
            if (inst.ControllerId == _viewSeat && inst.CurrentZone is CardZone.AssetZone or CardZone.AttachedZone
                && GetTapForManaState(inst, out _, out _) == TapForManaState.Ready)
                Add("TapForMana", "横置取费", () => TryTapForTemporaryMana(inst, "悬浮卡"));
        }

        private void PlayPreviewCard()
        {
            var card = _previewHand;
            if (!CanClickPlay(card) || _hoverPreview.Pinching || _hoverPreview.Current != card.Instance
                || !_hoverPreview.ClickPinned) return;
            CloseHandPreview();
            ResolveHandPlay(card, GetViewportRect().GetCenter(), pickTargets: true);
        }

        private CardUI _choosingHandArea;
        private void ChooseHandArea(CardUI card)
        {
            EnsureTargetWindow();
            if (_onlineTargetWindow == null) return;
            _activationLegalAreaUids.Clear();
            foreach (var slot in _areaSlots)
                if (GodotObject.IsInstanceValid(slot) && !string.IsNullOrEmpty(slot.AreaUID))
                    _activationLegalAreaUids.Add(slot.AreaUID);
            if (_activationLegalAreaUids.Count == 0) { ShowHandPreview(card); return; }
            _choosingHandArea = card;
            _activationTargetSource = card.Instance;
            _activationTargetActive = _activationSelectionBusy = true;
            ApplyOnlineAreaHighlights();
            _onlineTargetWindow.OnTargetPicked = FinishHandArea;
            _onlineTargetWindow.OnCancelled = () =>
            {
                var source = _activationTargetSource;
                ClearActivationTargetSelection();
                ReturnToHandPreview(source);
            };
            _onlineTargetWindow.OnExtra = null;
            _onlineTargetWindow.SetBlocking(false);
            _onlineTargetWindow.Open(card.Instance.PlayerTemplate.CardName, "请选择高亮地区或地区卡。", allowCancel: true, cancelLabel: "取消");
        }

        private void FinishHandArea(string uid)
        {
            var card = _choosingHandArea;
            if (!GodotObject.IsInstanceValid(card) || !_activationLegalAreaUids.Contains(uid)) return;
            foreach (var slot in _areaSlots)
            {
                if (slot?.AreaUID != uid) continue;
                var half = AreaHalf(slot, _viewSeat);
                if (!GodotObject.IsInstanceValid(half)) continue;
                var drop = half.GetGlobalRect();
                if (GodotObject.IsInstanceValid(_areaScroll) && _areaScroll.Visible)
                    drop = drop.Intersection(_areaScroll.GetGlobalRect());
                if (!drop.HasArea()) return;
                ClearActivationTargetSelection();
                if (LocalHandCard(card) && _matchClient.LastSnapshot?.PriorityPlayerId == _actingSeat && _maskMode == _previewMask)
                    ResolveHandPlay(card, drop.GetCenter(), pickTargets: true, selectedArea: uid);
                return;
            }
        }
    }
}
