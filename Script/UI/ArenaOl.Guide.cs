using Godot;
using Script.Enums;
using Script.Net.Godot;
using Phase = TurnManager.TurnPhase;

namespace Script.UI
{
    public partial class ArenaOl
    {
        // 只读本方投影。教学不会改变让过设置、选牌或发送对局指令。
        private Button _guideToggle;
        private Label _guideHint;
        private Label _guideTitle;
        private Panel _guideOutline;
        private static bool? _guideSessionPreference;
        private bool _guideExpanded;
        private double _guideDelay;

        private void CreateGuide(bool simple)
        {
            var panel = GetNode<Control>("ActionPanel");
            _guideExpanded = _guideSessionPreference ?? simple;
            _guideToggle = new Button { Name = "GuideToggle", Position = new(8, 224), Size = new(124, 40) };
            UITheme.ApplySecondaryButton(_guideToggle);
            MakeMouseOnly(_guideToggle);
            panel.AddChild(_guideToggle);
            _guideToggle.Pressed += () =>
            {
                _guideExpanded = !_guideExpanded;
                _guideSessionPreference = _guideExpanded;
                _guideDelay = 0;
            };
            _guideTitle = new Label { Name = "GuideTitle", Position = new(4, 267), Size = new(132, 32),
                HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
            _guideTitle.AddThemeFontSizeOverride("font_size", 18);
            _guideTitle.AddThemeColorOverride("font_color", new Color("ffdb82"));
            panel.AddChild(_guideTitle);
            _guideHint = new Label
            {
                Name = "GuideHint", Position = new(8, 302), Size = new(124, 130),
                AutowrapMode = TextServer.AutowrapMode.Arbitrary,
                MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center
            };
            UITheme.ApplyBody(_guideHint);
            _guideHint.AddThemeFontSizeOverride("font_size", 16);
            _guideHint.AddThemeConstantOverride("line_spacing", 2);
            panel.AddChild(_guideHint);

            var border = new StyleBoxFlat { DrawCenter = false, BorderColor = new Color("ffdb82") };
            border.SetBorderWidthAll(3);
            border.SetCornerRadiusAll(6);
            _guideOutline = new Panel { Name = "GuideOutline", MouseFilter = MouseFilterEnum.Ignore,
                Visible = false, ZIndex = Layers.ZoneContainerPanel };
            _guideOutline.AddThemeStyleboxOverride("panel", border);
            AddChild(_guideOutline);
        }

        private void TickGuide(double delta)
        {
            var local = LocalMatchLauncher.Instance;
            if (local == null || local.Seat1IsBot || !local.Seat2IsBot) return;
            if (_guideToggle == null) CreateGuide(local.Seat2BotDifficulty == BotDifficulty.Normal);
            bool visible = !local.BotsPaused && _viewSeat == 1 && _matchClient != null && !IsMatchOverForAutoPass(_matchClient);
            _guideToggle.Visible = visible;
            _guideTitle.Visible = _guideHint.Visible = visible && _guideExpanded;
            if (!_guideHint.Visible)
            {
                _guideToggle.Text = "操作引导";
                _guideOutline.Hide();
                return;
            }
            _guideToggle.Text = "收起引导";
            // 拖牌和弹窗优先，避免仍指向刚才的按钮。
            if (_maskMode != MaskMode.None || _activationSelectionBusy || PhaseInputLocked)
                _guideOutline.Hide();
            _guideDelay -= delta;
            if (_guideDelay > 0) return;
            _guideDelay = 0.12;
            var (message, target) = ReadGuide();
            int split = message.IndexOf('\n');
            _guideTitle.Text = split < 0 ? message : message[..split];
            _guideHint.Text = split < 0 ? "" : message[(split + 1)..];
            _guideOutline.Visible = target != null && target.IsVisibleInTree() && !target.Disabled;
            if (_guideOutline.Visible)
            {
                _guideOutline.GlobalPosition = target.GlobalPosition;
                _guideOutline.Size = target.Size;
            }
        }

        private (string, Button) ReadGuide()
        {
            var tm = _matchClient.ClientTurnManager;
            var pm = _matchClient.ClientPlayerManager;
            if (tm == null || pm == null || PhaseInputLocked) return ("", null);
            if (_handPickActive && _handPickIsMulligan)
                return ("保留低费牌\n点选要换的牌\n右键撤选\n想全部保留\n点「不调度」", null);
            if (_handPickActive) return ("按提示选牌\n左键选中\n右键撤选\n选够再确认", null);
            if (_activationSelectionBusy || _noticeWindowOpen || _awaitingAnswerSeat != 0 ||
                _choicesAwaitingPresentation.Count > 0 || _matchClient.LastSnapshot?.PendingInput != null)
                return ("", null);
            if (_maskMode != MaskMode.None)
                return ("想改主意？\n拖回手牌区\n或再点一次\n原按钮取消", null);
            if (tm.CurrentPhase == Phase.Mulligan || tm.PriorityPlayerId != _viewSeat)
                return ("等对手操作\n先看地区牌\n攒标志赢地区\n拿到至少 8 分\n且领先就获胜", null);
            if (AutoPassOf(_viewSeat).Any)
                return ("自动让过中\n再点已开启的\n让过按钮\n恢复手动操作", null);
            if (_matchClient.ClientStackManager?.Resolving != null) return ("正在结算", null);
            if (_matchClient.ClientStackManager?.Top != null)
                return ("看左侧堆叠\n不响应就让过\n双方连续让过\n只结算最上面\n的一项", _passButton);

            if (tm.CanEnterBasicActionMask(_viewSeat))
            {
                var hand = _matchClient.ClientZoneManager?.GetZoneCards(CardZone.Hand, _viewSeat);
                if (AutoPassRule.HasBasicActionContent(hand, _viewSeat, tm, pm,
                    pm.HasEstablishAssetChargeProjected(_viewSeat), false, true))
                    return ("先准备费用\n点击建立资产\n把绿框手牌\n拖到右下方\n绿色资产区", _establishAssetBtn);
                if (_matchClient.LastSnapshot?.View?.PlayLockedByStack != true &&
                    AutoPassRule.HandHasPlayableCandidate(hand, _viewSeat, tm, pm,
                        card => ComputeClientCostMod(_matchClient, card)))
                    return ("试试出牌\n看费用和忠诚\n普通角色直接\n拖到地区下方\n做完再让过", null);
                if (AutoPassRule.HasBasicActionContent(hand, _viewSeat, tm, pm, false,
                    pm.HasDeployCovertChargeProjected(_viewSeat), pm.IsDeployCovertBlockedProjected(_viewSeat)))
                    return ("也可暗藏\n点击派遣暗藏\n把紫框角色\n拖到己方半区\n不派可让过", _deployCovertBtn);
                return ("检查场上牌\n双击可用角色\n可发动能力\n无操作就让过", _passButton);
            }
            return (tm.CurrentPhase switch
            {
                Phase.StartPrepare or Phase.StartDraw => "还没到行动\n不响应就让过\n等自己行动时\n再建立资产",
                Phase.PreCombat => "即将对抗\n各地区依次比\n调查、战斗\n和势力\n不响应就让过",
                Phase.CombatInvestigation => "调查已结算\n赢家整理牌库\n再抓一张牌\n无操作就让过",
                Phase.CombatStrength => "战斗已结算\n赢家分配伤害\n无操作就让过",
                Phase.CombatPower => "看势力标志\n赢几点放几枚\n攒满赢取地区\n无操作就让过",
                Phase.EndCleanup or Phase.EndRecover => "回合将结束\n不响应就让过\n下回合换先手",
                _ => "不响应可让过\n双方连续让过\n且堆叠为空\n就会推进步骤"
            }, _passButton);
        }
    }
}
