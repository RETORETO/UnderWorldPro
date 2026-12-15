using System;
using System.Collections.Generic;
using Godot;
using Script.Net;

namespace Script.UI
{
    /// <summary>
    /// 【联机决策面板】客户端收到服务端下发的 ChoiceRequest 后，由 ArenaOl 实例化本窗口，
    /// 把"需要玩家决策"的请求翻译成按钮选项，并把玩家选择封装为 ChoiceResult 回传。
    ///
    /// 支持 ChoiceRequest.Kind 四种：
    ///  - PayOrTap：支付 N / 横置 二选一（ForceChoice 时隐藏取消）。
    ///  - SelectTarget：把 OptionUids 渲染为可点选项，点选回 SelectedUid。
    ///  - SelectTriggerOrder：显示触发条目，提供"按默认顺序全部入栈"与"放弃剩余"（非强制）。
    ///  - ForceChoice：多选一（无取消）。
    ///  - SelectHandCards【K10·JC081】：勾选任意数量手牌（可空）→ 确认 = 展示给对手；取消 = 不打出。
    ///
    /// 纪律：本类为纯 View，不写任何 Model；选项显示文字由外部注入 resolveLabel 解析，
    /// 选择结果经 onResult 回调交回 ArenaOl → NetworkMatchLauncher.SendChoiceResult 上行。
    /// </summary>
    public partial class ChoicePromptPanel : Window
    {
        private VBoxContainer _buttonBox;
        private ScrollContainer _scroll;
        private ChoiceRequest _request;
        private Func<string, string> _resolveLabel;
        private Action<ChoiceResult> _onResult;

        /// <summary>本次窗口的目标宽度（卡名搜索窗更宽）。换行测量与窗口宽度必须用同一个值。</summary>
        private int _windowWidth = ChoiceWindowLayout.DefaultWidth;

        private bool _dismissed = false;

        public override void _Ready()
        {
            Title = "请选择";
            Size = new Vector2I(ChoiceWindowLayout.DefaultWidth, ChoiceWindowLayout.MinHeight);

            // 根容器：代码构建，避免依赖 .tscn 结构
            var root = new Control();
            root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            root.MouseFilter = Control.MouseFilterEnum.Ignore;
            AddChild(root);
            UITheme.ApplyDialogShell(this);

            // 【2026-11-14·用户实测】内容区放进 ScrollContainer：窗口按内容撑大之后仍可能高于屏幕
            // （选项特别多／卡文特别长），那时末位的「确认/取消」只能靠竖滚到达——
            // **撑大是常态，滚动是兜底**，两者缺一都会让玩家"看不见确认按钮"。
            _scroll = new ScrollContainer
            {
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,   // 横向永不滚：宽度由窗口定
                VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            };
            _scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            _scroll.OffsetLeft = ChoiceWindowLayout.SideMargin;
            _scroll.OffsetRight = -ChoiceWindowLayout.SideMargin;
            _scroll.OffsetTop = ChoiceWindowLayout.TitleBar;      // 标题栏画在窗口矩形内，内容须让开
            _scroll.OffsetBottom = -ChoiceWindowLayout.BottomMargin;
            root.AddChild(_scroll);

            _buttonBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            _buttonBox.AddThemeConstantOverride("separation", 8);
            _scroll.AddChild(_buttonBox);

            // 点窗外关闭（仅在可取消模式下生效；强制选择时忽略）
            CallDeferred("ConnectFocusExited");
        }

        private void ConnectFocusExited()
        {
            FocusExited += OnFocusExited;
        }

        private void OnFocusExited()
        {
            // 联机决策窗口统一不允许"点窗外直接关闭"（避免误触）。
            // 可取消/可放弃的窗口通过显式按钮（AddCancelIfAllowed 按 ForceChoice 决定是否显示）完成。
            // 这与单机 TargetSelectionWindow/TriggerOrderWindow/StrengthWindow 点窗外不关闭的行为一致。
        }

        /// <summary>
        /// 初始化面板。request：服务端下发的请求；resolveLabel：UID → 显示文字；
        /// onResult：玩家选择/取消后的回包（本窗口在回调后自毁）。
        /// </summary>
        public void Init(ChoiceRequest request, Func<string, string> resolveLabel, Action<ChoiceResult> onResult)
        {
            _request = request;
            _resolveLabel = resolveLabel ?? (uid => uid);
            _onResult = onResult;

            // 【2026-11-14·用户实测「通缉令的卡名搜索框，界面不拉大完全看不到确认按钮」】
            // 卡名搜索要"输入框 + 候选列表 + 确认 + 放弃"四行并列，460 宽会把提示文字挤成一条，
            // 窄窗也让候选名频繁换行 ⇒ 这一支单独给宽窗。
            _windowWidth = request.RequestKind == ChoiceRequest.Kind.TextInput
                ? ChoiceWindowLayout.WideWidth
                : ChoiceWindowLayout.DefaultWidth;

            if (!string.IsNullOrEmpty(request.Prompt))
                Title = request.Prompt;

            ClearButtons();

            switch (request.RequestKind)
            {
                case ChoiceRequest.Kind.PayOrTap:
                    BuildPayOrTap(request);
                    break;
                case ChoiceRequest.Kind.SelectTarget:
                case ChoiceRequest.Kind.ForceChoice:
                    BuildOptions(request);
                    break;
                case ChoiceRequest.Kind.SelectTriggerOrder:
                    BuildTriggerOrder(request);
                    break;
                case ChoiceRequest.Kind.TieBreak:
                    BuildTieBreak(request);
                    break;
                case ChoiceRequest.Kind.CombatInvestigation:
                    BuildCombatInvestigation(request);
                    break;
                case ChoiceRequest.Kind.CombatStrength:
                    BuildCombatStrength(request);
                    break;
                case ChoiceRequest.Kind.CurbMarks:
                    BuildCurbMarks(request);
                    break;
                case ChoiceRequest.Kind.AreaAllocation:
                    // 【NP79·2026-11-21】按地区分配一个总量（CQ014②）：与遏制同一套按钮式 ±，
                    // 语义差异（至多 N / 至少 M）与文案由请求给出。
                    BuildAreaAllocation(request, curb: false);
                    break;
                case ChoiceRequest.Kind.MultiTargetSlot:
                    BuildMultiTargetSlot(request);
                    break;
                case ChoiceRequest.Kind.ConfirmTargets:
                    BuildConfirmTargets(request);
                    break;
                case ChoiceRequest.Kind.FieldMultiPick:
                    BuildFieldMultiPick(request);
                    break;
                case ChoiceRequest.Kind.SelectEffectMode:
                    BuildEffectMode(request);
                    break;
                case ChoiceRequest.Kind.NumberInput:
                    BuildNumberInput(request);
                    break;
                case ChoiceRequest.Kind.SelectCounter:
                    BuildCounterChoice(request);
                    break;
                case ChoiceRequest.Kind.TextInput:
                    BuildTextInput(request);
                    break;
                case ChoiceRequest.Kind.InspectCards:
                    BuildInspectCards(request);
                    break;
                case ChoiceRequest.Kind.SelectPlayer:
                    BuildPlayerTarget(request);
                    break;
                case ChoiceRequest.Kind.SelectHandCards:
                    BuildHandCards(request);
                    break;
                case ChoiceRequest.Kind.SelectMulligan:
                    BuildMulligan(request);
                    break;
                default:
                    BuildOptions(request);
                    break;
            }

            // 视觉统一只读控件树：主按钮已在各 Build 分支显式标记，其余按钮兜底为次按钮。
            UITheme.ApplyDialogButtons(_buttonBox);
            UITheme.ApplyDialogText(_buttonBox);

            // 【2026-11-14·用户实测】先按内容宽度给所有选项/提示套上自动换行，再按换行后的**真实高度**
            // 把窗口撑大。旧实现是 `Size = (460, clamp(90 + count * 46, …))`——纯按条目个数猜，
            // 一旦某条卡文换行或含 `ItemList`（卡名搜索），末尾的「确认」就被挤到窗外。
            ApplyTextLayout();
        }

        /// <summary>
        /// 换行 → 量高 → 撑大窗口（实现见 `ChoiceWindowLayout.WrapAndFit`，三处决策窗共用同一口径）。
        /// </summary>
        private void ApplyTextLayout()
            => ChoiceWindowLayout.WrapAndFit(this, _buttonBox, _windowWidth);

        private void ClearButtons()
        {
            if (_buttonBox == null) return;
            foreach (Node child in _buttonBox.GetChildren())
                child.QueueFree();
        }

        private void BuildPayOrTap(ChoiceRequest request)
        {
            var pay = new Button { Text = $"支付 {request.PayAmount}（横置资产）" };
            UITheme.ApplyPrimaryButton(pay);
            pay.Pressed += () => Complete(new ChoiceResult { Pay = true, Cancelled = false });
            _buttonBox.AddChild(pay);

            var tap = new Button { Text = "横置" };
            tap.Pressed += () => Complete(new ChoiceResult { Pay = false, Cancelled = false });
            _buttonBox.AddChild(tap);

            AddCancelIfAllowed(request);
        }

        /// <summary>
        /// 【K24·玩家目标】`SelectPlayer`：把候选玩家号列成按钮。
        /// 显示名优先用随请求下发的 `OptionLabels`（与 `OptionPlayerIds` 同序），否则回退**红方/蓝方**
        /// （`PlayerSide.Name`：座位 1＝红方、座位 2＝蓝方，与争夺区归属色一致；不再出现"玩家1/玩家2"）。
        /// 回包 `ChoiceResult.SelectedPlayerId`；取消由 `AddCancelIfAllowed` 按 `ForceChoice` 决定是否提供。
        /// </summary>
        private void BuildPlayerTarget(ChoiceRequest request)
        {
            var ids = request.OptionPlayerIds;
            if (ids != null)
            {
                for (int i = 0; i < ids.Count; i++)
                {
                    int pid = ids[i];
                    string label = (request.OptionLabels != null && i < request.OptionLabels.Count
                                    && !string.IsNullOrEmpty(request.OptionLabels[i]))
                        ? request.OptionLabels[i]
                        : Script.UI.PlayerSide.Name(pid);
                    var btn = new Button { Text = label };
                    btn.Pressed += () => Complete(new ChoiceResult
                    {
                        SelectedPlayerId = pid,
                        SelectedUid = Script.Manager.TargetChoice.PlayerUid(pid),
                        Cancelled = false,
                    });
                    _buttonBox.AddChild(btn);
                }
            }
            AddCancelIfAllowed(request, "放弃");
        }

        private void BuildOptions(ChoiceRequest request)
        {
            if (request.OptionUids != null)
            {
                for (int i = 0; i < request.OptionUids.Count; i++)
                {
                    string uid = request.OptionUids[i];
                    if (string.IsNullOrEmpty(uid)) continue;
                    // 【P2·联机可读性】优先用**服务端下发的显示名**（`OptionLabels`）：牌库/对手手牌/墓地等
                    // 区域牌堆在客户端是**隐藏占位**（无模板、无卡面），本地 `_resolveLabel` 只能回退成原始 UID
                    // ⇒ 玩家"看不到卡名却必须选"。服务端给出名字即单一真相源，客户端不重算。
                    string label = (request.OptionLabels != null && i < request.OptionLabels.Count
                                    && !string.IsNullOrEmpty(request.OptionLabels[i]))
                        ? request.OptionLabels[i]
                        : _resolveLabel(uid);
                    string capturedUid = uid;
                    var btn = new Button { Text = label };
                    btn.Pressed += () => Complete(new ChoiceResult { SelectedUid = capturedUid, Cancelled = false });
                    _buttonBox.AddChild(btn);
                }
            }

            // SelectTarget 允许取消（放弃选择）；ForceChoice 不允许取消。
            if (request.RequestKind == ChoiceRequest.Kind.SelectTarget)
                AddCancelIfAllowed(request);
        }

        /// <summary>
        /// 【K10·额外费用·JC081】"**展示任意数量的手牌**"（多选）：
        /// 勾选要展示给对手的手牌（可一张都不勾＝不展示、按全额费用照样打出）→ **确认** ＝给对手展示所有已勾选牌；
        /// **取消**＝不打出、卡不入堆叠、不扣任何费用（对齐单机 `Arena.BeginPlayWithRevealExtraCostChoice`）。
        /// 候选显示名由服务端随 `OptionLabels` 下发（含"（合格 -1）/（不合格）"标记）——**客户端不重算规则**。
        /// 回包：`Confirmed=true` ＋ `SelectedUids`（已勾选，可空）；取消＝`Cancelled=true`。
        /// </summary>
        private void BuildHandCards(ChoiceRequest request)
        {
            string hintText = string.IsNullOrEmpty(request.Prompt)
                ? "额外费用：勾选要展示给对手的手牌（不选＝不展示，按全额费用打出）"
                : request.Prompt;
            var hint = new Label { Text = hintText };
            hint.MouseFilter = Control.MouseFilterEnum.Ignore;
            _buttonBox.AddChild(hint);

            // 数量约束：未显式设置 NumberMax（=0）时按"不限制"处理，避免破坏既有展示/调度流程
            int minSel = request.NumberMin;
            int maxSel = request.NumberMax > 0 ? request.NumberMax : int.MaxValue;

            var checks = new List<(string uid, CheckBox box)>();
            if (request.OptionUids != null)
            {
                for (int i = 0; i < request.OptionUids.Count; i++)
                {
                    string uid = request.OptionUids[i];
                    if (string.IsNullOrEmpty(uid)) continue;
                    string label = (request.OptionLabels != null && i < request.OptionLabels.Count
                                    && !string.IsNullOrEmpty(request.OptionLabels[i]))
                        ? request.OptionLabels[i]
                        : _resolveLabel(uid);
                    var cb = new CheckBox { Text = label };
                    _buttonBox.AddChild(cb);
                    checks.Add((uid, cb));
                }
            }

            var confirm = new Button { Text = "确认" };
            // 按数量约束启用确认键：至少 minSel、至多 maxSel 张
            System.Action refreshConfirm = () =>
            {
                int n = 0;
                foreach (var (_, cb) in checks) if (cb.ButtonPressed) n++;
                confirm.Disabled = (n < minSel || n > maxSel);
            };
            foreach (var (_, cb) in checks)
            {
                cb.Toggled += (pressed) =>
                {
                    // 超过上限：自动取消本次勾选（防止多选）
                    if (pressed)
                    {
                        int n = 0;
                        foreach (var (_, b) in checks) if (b.ButtonPressed) n++;
                        if (n > maxSel) cb.ButtonPressed = false;
                    }
                    refreshConfirm();
                };
            }

            confirm.Pressed += () =>
            {
                var res = new ChoiceResult { Cancelled = false, Confirmed = true };
                foreach (var (uid, cb) in checks)
                    if (cb.ButtonPressed) res.SelectedUids.Add(uid);
                Complete(res);
            };
            UITheme.ApplyPrimaryButton(confirm);
            _buttonBox.AddChild(confirm);
            refreshConfirm();

            AddCancelIfAllowed(request, "取消");
        }

        /// <summary>
        /// 【开局·调度步骤】发完起手手牌后的调度：勾选要换掉（先从牌库顶补抽等量张，再把所选牌放回牌库底）的手牌，可一张都不勾。
        /// 点"确认"锁定选择 → 回包 `Confirmed=true` ＋ `SelectedUids`（可空）；
        /// 服务端等**双方**都确认后才统一结算（顶抽等量 → 置底 → 洗牌），再进入第一回合。
        /// 说明：本步骤为开局固定流程，**不提供取消**（未选＝空确认，等价"不调度"）。
        /// </summary>
        private void BuildMulligan(ChoiceRequest request)
        {
            var hint = new Label
            {
                Text = "调度：勾选要换掉的手牌（可一张都不勾）。双方都确认后统一结算。",
                MouseFilter = Control.MouseFilterEnum.Ignore,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
            };
            _buttonBox.AddChild(hint);

            var checks = new List<(string uid, CheckBox box)>();
            if (request.OptionUids != null)
            {
                for (int i = 0; i < request.OptionUids.Count; i++)
                {
                    string uid = request.OptionUids[i];
                    if (string.IsNullOrEmpty(uid)) continue;
                    string label = (request.OptionLabels != null && i < request.OptionLabels.Count
                                    && !string.IsNullOrEmpty(request.OptionLabels[i]))
                        ? request.OptionLabels[i]
                        : _resolveLabel(uid);
                    var cb = new CheckBox { Text = label };
                    _buttonBox.AddChild(cb);
                    checks.Add((uid, cb));
                }
            }

            var confirm = new Button { Text = "确认调度" };
            confirm.Pressed += () =>
            {
                var res = new ChoiceResult { Cancelled = false, Confirmed = true };
                foreach (var (uid, cb) in checks)
                    if (cb.ButtonPressed) res.SelectedUids.Add(uid);
                Complete(res);
            };
            UITheme.ApplyPrimaryButton(confirm);
            _buttonBox.AddChild(confirm);
        }

        private void BuildTriggerOrder(ChoiceRequest request)
        {
            // 显示待排序触发清单（只读说明）
            if (request.OptionUids != null)
            {
                foreach (var uid in request.OptionUids)
                {
                    if (string.IsNullOrEmpty(uid)) continue;
                    var label = new Label { Text = "· " + _resolveLabel(uid) };
                    label.MouseFilter = Control.MouseFilterEnum.Ignore;
                    _buttonBox.AddChild(label);
                }
            }

            // 简化协议：ChoiceResult 单 SelectedUid 无法表达逐条排序，故提供"全部按默认顺序入栈"。
            // 语义对齐单机 TriggerOrderWindow：非强制触发可"确认（放弃剩余）"，强制触发必须全部入栈。
            var confirm = new Button { Text = "按默认顺序全部入栈" };
            confirm.Pressed += () => Complete(new ChoiceResult { SelectedUid = null, Cancelled = false });
            UITheme.ApplyPrimaryButton(confirm);
            _buttonBox.AddChild(confirm);

            AddCancelIfAllowed(request, "放弃剩余触发");
        }

        /// <summary>先手破平确认：确认=回 Cancelled=false；取消=回 Cancelled=true（平局无效果）。</summary>
        private void BuildTieBreak(ChoiceRequest request)
        {
            var confirm = new Button { Text = "确认破平" };
            confirm.Pressed += () => Complete(new ChoiceResult { Cancelled = false });
            UITheme.ApplyPrimaryButton(confirm);
            _buttonBox.AddChild(confirm);

            AddCancelIfAllowed(request, "取消破平");
        }

        /// <summary>调查对抗：勾选要放回牌库顶的卡（未勾选放牌库底），结果回 SelectedUids（勾选顺序）。</summary>
        private void BuildCombatInvestigation(ChoiceRequest request)
        {
            var hint = new Label { Text = $"调查对抗：勾选放回牌库顶的卡（其余放牌库底），共 {request.Amount} 张" };
            hint.MouseFilter = Control.MouseFilterEnum.Ignore;
            _buttonBox.AddChild(hint);

            var checks = new List<(string uid, CheckBox box)>();
            if (request.OptionUids != null)
            {
                foreach (var uid in request.OptionUids)
                {
                    if (string.IsNullOrEmpty(uid)) continue;
                    var cb = new CheckBox { Text = _resolveLabel(uid) };
                    _buttonBox.AddChild(cb);
                    checks.Add((uid, cb));
                }
            }

            var confirm = new Button { Text = "确认放回" };
            confirm.Pressed += () =>
            {
                var res = new ChoiceResult { Cancelled = false };
                foreach (var (uid, cb) in checks)
                    if (cb.ButtonPressed) res.SelectedUids.Add(uid);
                Complete(res);
            };
            UITheme.ApplyPrimaryButton(confirm);
            _buttonBox.AddChild(confirm);

            AddCancelIfAllowed(request);
        }

        /// <summary>
        /// 战斗对抗：为每个合法承伤目标分配 `Amount` 点伤害，结果回 SelectedUids/SelectedAmounts。
        ///
        /// 【2026-10-27】去掉 `SpinBox`（Web 红线）：改成与 `OnlineStrengthWindow` **同语义**的 ± 逐次分配
        /// （正式路径仍是那个联机专用窗；本面板只是它不可用时的兜底）：
        /// · `−` / `+` 每次 1 点，合计**不能超过** `Amount`；
        /// · "剩余可分配"归零才能确认（`ForceChoice=true` 的语义，与单机/联机均一致）；
        /// · 提供"清空分配"。
        /// 服务端仍权威复检（只接受合法承伤目标，非法条目忽略）。
        /// </summary>
        private void BuildCombatStrength(ChoiceRequest request)
        {
            var order = new List<string>();
            if (request.OptionUids != null)
                foreach (var uid in request.OptionUids)
                    if (!string.IsNullOrEmpty(uid) && !order.Contains(uid)) order.Add(uid);

            var assigned = new Dictionary<string, int>();
            foreach (var uid in order) assigned[uid] = 0;
            int remaining = request.Amount;

            var hint = new Label { Text = $"战斗对抗：分配 {request.Amount} 点伤害" };
            hint.MouseFilter = Control.MouseFilterEnum.Ignore;
            _buttonBox.AddChild(hint);

            var remainingLabel = new Label();
            remainingLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
            _buttonBox.AddChild(remainingLabel);

            var confirm = new Button { Text = "确认分配" };
            var countLabels = new Dictionary<string, Label>();
            System.Action refresh = null;

            foreach (var uid in order)
            {
                string captured = uid;
                var row = new HBoxContainer();
                var name = new Label { Text = _resolveLabel(uid) };
                name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                var minus = new Button { Text = "−" };
                var count = new Label { Text = "0", HorizontalAlignment = HorizontalAlignment.Center };
                count.CustomMinimumSize = new Vector2(36, 0);
                var plus = new Button { Text = "+" };
                row.AddChild(name);
                row.AddChild(minus);
                row.AddChild(count);
                row.AddChild(plus);
                _buttonBox.AddChild(row);
                countLabels[uid] = count;

                minus.Pressed += () =>
                {
                    if (assigned[captured] <= 0) return;
                    assigned[captured]--;
                    remaining++;
                    refresh?.Invoke();
                };
                plus.Pressed += () =>
                {
                    if (remaining <= 0) return;      // 合计不能超过 Amount
                    assigned[captured]++;
                    remaining--;
                    refresh?.Invoke();
                };
            }

            var clear = new Button { Text = "清空分配" };
            clear.Pressed += () =>
            {
                foreach (var uid in order) assigned[uid] = 0;
                remaining = request.Amount;
                refresh?.Invoke();
            };
            _buttonBox.AddChild(clear);

            refresh = () =>
            {
                foreach (var uid in order)
                    if (countLabels.TryGetValue(uid, out var lb)) lb.Text = assigned[uid].ToString();
                remainingLabel.Text = $"剩余可分配：{remaining} 点";
                confirm.Disabled = remaining != 0;
            };

            confirm.Pressed += () =>
            {
                var res = new ChoiceResult { Cancelled = false };
                foreach (var uid in order)          // 与请求 OptionUids 同序，便于服务端对照
                {
                    int v = assigned[uid];
                    if (v <= 0) continue;
                    res.SelectedUids.Add(uid);
                    res.SelectedAmounts.Add(v);
                }
                Complete(res);
            };
            UITheme.ApplyPrimaryButton(confirm);
            _buttonBox.AddChild(confirm);

            refresh();

            AddCancelIfAllowed(request);
        }

        /// <summary>
        /// 【P4】遏制X：被遏制者按地区分配要移除的势力标志（每地区上限服务端下发），结果回 SelectedUids/SelectedAmounts。
        ///
        /// 【2026-10-27 用户口径】**去掉 `SpinBox`**（Web 红线：滚轮/触摸手感差）：
        /// 本面板是**兜底**（正常路径由 `ArenaOl.OpenOnlineCurbMarksWindow` 做"场上高亮地区点选"），
        /// 兜底也改成纯按钮 `−` / `+`（与场上点选同一套"逐次 +1/−1"语义，逐地区钳制、合计不超过 X）。
        /// 服务端仍会权威复检（`CurbRule.ResolveViaGatewayAsync` 逐地区按上限钳制 + 按 X 补齐）。
        /// </summary>
        private void BuildCurbMarks(ChoiceRequest request) => BuildAreaAllocation(request, curb: true);

        /// <summary>
        /// 【NP79】"按地区分配一个总量"的**通用**按钮式实现（兜底面板；正常路径是
        /// `ArenaOl.OpenOnlineAreaAllocationWindow` 的场上点选）。
        ///  · `curb == true`（`Kind.CurbMarks`）＝**恰好** X 个、遏制文案（逐字沿用旧实现）；
        ///  · `curb == false`（`Kind.AreaAllocation`）＝**至多** `Amount`、至少 `AmountMin`，
        ///    窗标题/动作词/对象/确认键取请求字段（服务端给，客户端不猜规则）。
        /// </summary>
        private void BuildAreaAllocation(ChoiceRequest request, bool curb)
        {
            bool atMost = !curb && request.AmountIsMax;
            int minNeed = atMost ? System.Math.Max(0, request.AmountMin) : 0;
            string verb = curb ? "移除" : (string.IsNullOrEmpty(request.AmountVerb) ? "分配" : request.AmountVerb);
            string obj = curb ? "势力标志" : (request.AmountObject ?? "");
            string confirmLabel = (curb || string.IsNullOrEmpty(request.ConfirmLabel)) ? "确认分配" : request.ConfirmLabel;

            var order = new List<string>();
            var caps = new Dictionary<string, int>();
            var labels = new Dictionary<string, string>();
            var assigned = new Dictionary<string, int>();
            if (request.OptionUids != null)
            {
                for (int i = 0; i < request.OptionUids.Count; i++)
                {
                    string uid = request.OptionUids[i];
                    if (string.IsNullOrEmpty(uid) || order.Contains(uid)) continue;
                    // 每地区上限：随请求下发（`OptionMaxAmounts`，与 OptionUids 同序）；缺失（旧服务端）退化为 X。
                    int cap = (request.OptionMaxAmounts != null && i < request.OptionMaxAmounts.Count)
                        ? request.OptionMaxAmounts[i]
                        : request.Amount;
                    if (cap <= 0) continue;
                    order.Add(uid);
                    caps[uid] = cap;
                    assigned[uid] = 0;
                    labels[uid] = (request.OptionLabels != null && i < request.OptionLabels.Count
                                   && !string.IsNullOrEmpty(request.OptionLabels[i]))
                        ? request.OptionLabels[i]
                        : _resolveLabel(uid);
                }
            }

            int capTotal = 0;
            foreach (var uid in order) capTotal += caps[uid];
            int need = atMost ? System.Math.Min(minNeed, capTotal) : System.Math.Min(request.Amount, capTotal);

            var hint = new Label
            {
                Text = curb
                    ? $"遏制{request.Amount}：按地区分配要移除的势力标志（每地区上限＝该地区标记数）"
                    : $"至多{request.Amount}、至少{minNeed}：按地区分配要{verb}的{obj}",
            };
            hint.MouseFilter = Control.MouseFilterEnum.Ignore;
            _buttonBox.AddChild(hint);

            var totalLabel = new Label();
            totalLabel.MouseFilter = Control.MouseFilterEnum.Ignore;
            _buttonBox.AddChild(totalLabel);

            var confirm = new Button { Text = confirmLabel };

            System.Action refresh = null;
            var countLabels = new Dictionary<string, Label>();
            foreach (var uid in order)
            {
                string captured = uid;
                var row = new HBoxContainer();
                var name = new Label { Text = $"{labels[uid]}（{verb}上限 {caps[uid]}）" };
                name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                var minus = new Button { Text = "−" };
                var count = new Label { Text = "0", HorizontalAlignment = HorizontalAlignment.Center };
                count.CustomMinimumSize = new Vector2(36, 0);
                var plus = new Button { Text = "+" };
                row.AddChild(name);
                row.AddChild(minus);
                row.AddChild(count);
                row.AddChild(plus);
                _buttonBox.AddChild(row);
                countLabels[uid] = count;

                minus.Pressed += () =>
                {
                    if (assigned[captured] > 0) assigned[captured]--;
                    refresh?.Invoke();
                };
                plus.Pressed += () =>
                {
                    int total = 0;
                    foreach (var u in order) total += assigned[u];
                    // 上限：遏制＝必须恰好 X（加满即停）；至多语义＝可以一直加到 Amount
                    int limit = atMost ? request.Amount : need;
                    if (total >= limit) return;
                    if (assigned[captured] >= caps[captured]) return;             // 已达该地区上限
                    assigned[captured]++;
                    refresh?.Invoke();
                };
            }

            refresh = () =>
            {
                int total = 0;
                foreach (var u in order)
                {
                    total += assigned[u];
                    if (countLabels.TryGetValue(u, out var lb)) lb.Text = assigned[u].ToString();
                }
                totalLabel.Text = atMost ? $"已分配 {total}/{need}（至多 {request.Amount}）" : $"已分配 {total}/{need}";
                // 至多语义：达到下限即可确认（上限由"+"按钮钳制，服务端还会再判一次）
                confirm.Disabled = total < need;
            };

            confirm.Pressed += () =>
            {
                var res = new ChoiceResult { Cancelled = false };
                foreach (var uid in order)          // 与请求 OptionUids 同序，便于服务端对照
                {
                    int v = assigned[uid];
                    if (v <= 0) continue;
                    res.SelectedUids.Add(uid);
                    res.SelectedAmounts.Add(v);
                }
                Complete(res);
            };
            UITheme.ApplyPrimaryButton(confirm);
            _buttonBox.AddChild(confirm);

            refresh();

            AddCancelIfAllowed(request);
        }

        /// <summary>
        /// 【K15·多目标】逐槽选择：把该槽的候选列成按钮（地区槽＝"地区N"；卡槽＝卡名，优先用 `OptionLabels` 下发名）；
        /// 可留空的槽额外给"留空"按钮（回包空 `SelectedUid`＋`Cancelled=false`）；任何时候都能"取消（不打出）"。
        /// </summary>
        private void BuildMultiTargetSlot(ChoiceRequest request)
        {
            var uids = request.OptionUids ?? new System.Collections.Generic.List<string>();
            for (int i = 0; i < uids.Count; i++)
            {
                string uid = uids[i];
                if (string.IsNullOrEmpty(uid)) continue;
                string label = (request.OptionLabels != null && i < request.OptionLabels.Count
                    && !string.IsNullOrEmpty(request.OptionLabels[i]))
                    ? request.OptionLabels[i]
                    : _resolveLabel(uid);
                string capturedUid = uid;
                var btn = new Button { Text = label };
                btn.Pressed += () => Complete(new ChoiceResult { SelectedUid = capturedUid, Cancelled = false });
                _buttonBox.AddChild(btn);
            }

            if (request.SlotOptional)
            {
                var skip = new Button { Text = "不选（留空该槽）" };
                skip.Pressed += () => Complete(new ChoiceResult { SelectedUid = "", Cancelled = false });
                _buttonBox.AddChild(skip);
            }

            // 无论是否必选槽，都允许"取消整次打出"（回包 Cancelled=true → 服务端不扣费、不入堆叠）
            var cancel = new Button { Text = "取消（不打出）" };
            cancel.Pressed += () => Complete(new ChoiceResult { Cancelled = true });
            _buttonBox.AddChild(cancel);
        }

        /// <summary>
        /// 【K15·多目标】确认面板：列出逐槽摘要（`OptionLabels`）与已选卡目标，玩家点"确认"才入堆叠。
        /// 回包语义：`Confirmed=true`＝确认；`false`＋`Cancelled=true`＝取消（服务端不扣费、不入堆叠）。
        /// </summary>
        private void BuildConfirmTargets(ChoiceRequest request)
        {
            if (request.OptionLabels != null)
            {
                foreach (var line in request.OptionLabels)
                {
                    if (string.IsNullOrEmpty(line)) continue;
                    var label = new Label { Text = "· " + line };
                    label.MouseFilter = Control.MouseFilterEnum.Ignore;
                    label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    _buttonBox.AddChild(label);
                }
            }

            var confirm = new Button { Text = "确认（加入堆叠）" };
            confirm.Pressed += () => Complete(new ChoiceResult { Confirmed = true, Cancelled = false });
            UITheme.ApplyPrimaryButton(confirm);
            _buttonBox.AddChild(confirm);

            var cancel = new Button { Text = "取消（不打出）" };
            cancel.Pressed += () => Complete(new ChoiceResult { Confirmed = false, Cancelled = true });
            _buttonBox.AddChild(cancel);
        }

        /// <summary>
        /// 【2026-09 用户口径 JC062/JC021·联机】整窗多选的**按钮式兜底**（通用决策面板用）：
        /// 卡候选与地区候选各列一组**可切换**按钮（再点一次取消该选择），并有"确认/取消"。
        /// 图形客户端由 `ArenaOl.OpenOnlineFieldMultiPickWindow` 走"场上高亮 + 左键/右键"的同款窗；
        /// 本分支只保证"没有场上 UI 的客户端（含机器人/无头端）也能回答"，避免请求无人应答而超时。
        /// </summary>
        private void BuildFieldMultiPick(ChoiceRequest request)
        {
            var pickedCards = new System.Collections.Generic.List<string>();
            var pickedAreas = new System.Collections.Generic.List<string>();
            var cardBtns = new System.Collections.Generic.List<(Button Btn, string Uid)>();
            var areaBtns = new System.Collections.Generic.List<(Button Btn, string Uid)>();

            System.Action refresh = null;
            bool CanConfirm()
                => pickedCards.Count >= request.MultiMinCards && pickedCards.Count <= request.MultiMaxCards
                   && pickedAreas.Count <= System.Math.Max(0, request.MultiMaxAreas)
                   && (!request.MultiAreaRequired || pickedAreas.Count >= 1);

            System.Action<(Button Btn, string Uid), System.Collections.Generic.List<string>> toggle =
                (entry, list) =>
                {
                    if (list.Contains(entry.Uid)) list.Remove(entry.Uid);
                    else if (list.Count < (list == pickedAreas ? System.Math.Max(0, request.MultiMaxAreas) : request.MultiMaxCards))
                    {
                        if (list == pickedAreas && request.MultiMaxAreas <= 1) list.Clear();   // 至多 1 个 ⇒ 换选
                        list.Add(entry.Uid);
                    }
                    refresh?.Invoke();
                };

            var cardUids = request.OptionUids ?? new System.Collections.Generic.List<string>();
            for (int i = 0; i < cardUids.Count; i++)
            {
                string uid = cardUids[i];
                if (string.IsNullOrEmpty(uid)) continue;
                string label = (request.OptionLabels != null && i < request.OptionLabels.Count
                    && !string.IsNullOrEmpty(request.OptionLabels[i])) ? request.OptionLabels[i] : _resolveLabel(uid);
                var btn = new Button { Text = label };
                var entry = (btn, uid);
                btn.Pressed += () => toggle(entry, pickedCards);
                cardBtns.Add(entry);
                _buttonBox.AddChild(btn);
            }
            foreach (var uid in request.OptionAreaUids ?? new System.Collections.Generic.List<string>())
            {
                if (string.IsNullOrEmpty(uid)) continue;
                var btn = new Button { Text = _resolveLabel(uid) };
                var entry = (btn, uid);
                btn.Pressed += () => toggle(entry, pickedAreas);
                areaBtns.Add(entry);
                _buttonBox.AddChild(btn);
            }

            var hint = new Label { Text = request.Prompt ?? "请选择目标" };
            hint.MouseFilter = Control.MouseFilterEnum.Ignore;
            _buttonBox.AddChild(hint);

            Button confirm = null;
            refresh = () =>
            {
                foreach (var (btn, uid) in cardBtns)
                    btn.Text = (pickedCards.Contains(uid) ? "✔ " : "") + _resolveLabel(uid);
                foreach (var (btn, uid) in areaBtns)
                    btn.Text = (pickedAreas.Contains(uid) ? "✔ " : "") + _resolveLabel(uid);
                if (confirm != null) confirm.Disabled = !CanConfirm();
            };

            confirm = new Button { Text = "确认" };
            confirm.Pressed += () =>
            {
                if (!CanConfirm()) return;
                var res = new ChoiceResult { Confirmed = true, Cancelled = false };
                res.SelectedUids.AddRange(pickedCards);
                res.SelectedAreaUids.AddRange(pickedAreas);
                Complete(res);
            };
            UITheme.ApplyPrimaryButton(confirm);
            _buttonBox.AddChild(confirm);

            var cancel = new Button { Text = "取消" };
            cancel.Pressed += () => Complete(new ChoiceResult { Cancelled = true });
            _buttonBox.AddChild(cancel);
            refresh();
        }

        /// <summary>
        /// 【K16·模式分支】"选择一项"：把各模式列成按钮，点选即回包 `SelectedIndices[0]＝模式下标`；
        /// "取消（不打出）"回 `Cancelled=true`（服务端不扣费、不入堆叠）。
        /// 【2026-09 用户口径 JC063】`OptionDisabled[i] == true` ⇒ 该模式**当前没有合法目标** ⇒ 按钮**置灰**
        /// （点击无效；服务端仍会复检）。
        /// </summary>
        private void BuildEffectMode(ChoiceRequest request)
        {
            var labels = request.OptionLabels ?? new System.Collections.Generic.List<string>();
            for (int i = 0; i < labels.Count; i++)
            {
                int captured = i;
                bool disabled = request.OptionDisabled != null && captured < request.OptionDisabled.Count
                                && !request.OptionDisabled[captured];
                var btn = new Button { Text = labels[i] ?? $"选项{captured + 1}", Disabled = disabled };
                btn.Pressed += () =>
                {
                    if (disabled) return;   // 置灰项：点击不产生选择
                    var r = new ChoiceResult { Cancelled = false };
                    r.SelectedIndices.Add(captured);
                    Complete(r);
                };
                _buttonBox.AddChild(btn);
            }

            var cancel = new Button { Text = "取消（不打出）" };
            cancel.Pressed += () => Complete(new ChoiceResult { Cancelled = true });
            _buttonBox.AddChild(cancel);
        }

        /// <summary>
        /// 【K11·可选支付 / 数值输入】把"输入框 + 确认 / 取消"渲染到面板：
        /// 输入框初值＝`NumberDefault`（钳制到 [`NumberMin`,`NumberMax`]）；确认回 `SelectedAmounts[0]＝N`，
        /// 取消回 `Cancelled=true`（支付场景＝"不支付"）。
        /// </summary>
        /// <summary>
        /// 【2026-09 用户实测·JC064】该数值请求是否其实是"**是/否二选一**"（值域恒为 {0,1} 且带两个按钮文案）：
        /// 是 ⇒ 客户端应渲染**两个按钮**而不是输入框（用户口径："JC064 支付费用的触发弹窗不需要输入框，
        /// 参考 JC061"）。单一判定入口（`BuildNumberInput` 消费）。
        /// </summary>
        public static bool IsYesNoChoice(ChoiceRequest request)
            => request != null && request.NumberMin == 0 && request.NumberMax == 1
               && request.OptionLabels != null && request.OptionLabels.Count >= 2
               && !string.IsNullOrEmpty(request.OptionLabels[0]) && !string.IsNullOrEmpty(request.OptionLabels[1]);

        private void BuildNumberInput(ChoiceRequest request)
        {
            int min = request.NumberMin;
            int max = System.Math.Max(min, request.NumberMax);
            int def = System.Math.Clamp(request.NumberDefault, min, max);

            // 【2026-09 用户实测·JC064】"0/1 二选一"（如 `PayOrSacrificeSelf`＝"支付 N"/"牺牲"）**不要输入框**：
            // 直接给两个按钮（标签取 `OptionLabels[0]/[1]`）——用户口径："JC064 支付费用的触发弹窗不需要输入框，
            // 参考 JC061"。`ChoicePromptPanel.IsYesNoChoice` 为单一判定（单机 `NumberInputWindow` 之外的兜底面）。
            if (IsYesNoChoice(request))
            {
                var yes = new Button { Text = request.OptionLabels[0] };
                UITheme.ApplyPrimaryButton(yes);
                yes.Pressed += () =>
                {
                    var r = new ChoiceResult { Cancelled = false };
                    r.SelectedAmounts.Add(1);
                    Complete(r);
                };
                _buttonBox.AddChild(yes);

                var no = new Button { Text = request.OptionLabels[1] };
                no.Pressed += () =>
                {
                    var r = new ChoiceResult { Cancelled = false };
                    r.SelectedAmounts.Add(0);   // 显式回 0＝"否"（与 `AskZeroOrOneViaGatewayAsync` 的 `chosen > 0` 判定一致）
                    Complete(r);
                };
                _buttonBox.AddChild(no);
                return;
            }

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            if (request.CoreRestTotal > 0) row.AddChild(new Label { Text = "名誉点" });
            var input = new LineEdit
            {
                Text = Script.IO.WebSafeText.Int(def),
                Alignment = HorizontalAlignment.Center,
                CustomMinimumSize = new Vector2(90, 0),
            };
            row.AddChild(input);
            _buttonBox.AddChild(row);

            int CurrentAmount()
                => Script.IO.WebSafeText.TryParseInt(input.Text?.Trim(), out var parsed) ? System.Math.Clamp(parsed, min, max) : def;

            if (request.CoreRestTotal > 0)
            {
                var preview = new Label();
                void RefreshCoreRestPreview()
                {
                    int fame = CurrentAmount();
                    int restMana = request.CoreRestTotal - fame;
                    preview.Text = $"常规费用 {request.CoreRegularMana} + 休整费用 {restMana}，另支付 {fame} 名誉点";
                }
                input.TextChanged += _ => RefreshCoreRestPreview();
                RefreshCoreRestPreview();
                _buttonBox.AddChild(preview);
            }

            var confirm = new Button
            {
                Text = (request.OptionLabels != null && request.OptionLabels.Count > 0 && !string.IsNullOrEmpty(request.OptionLabels[0]))
                    ? request.OptionLabels[0] : "确认",
            };
            confirm.Pressed += () =>
            {
                var r = new ChoiceResult { Cancelled = false };
                r.SelectedAmounts.Add(CurrentAmount());
                Complete(r);
            };
            UITheme.ApplyPrimaryButton(confirm);
            _buttonBox.AddChild(confirm);

            var cancel = new Button
            {
                Text = (request.OptionLabels != null && request.OptionLabels.Count > 1 && !string.IsNullOrEmpty(request.OptionLabels[1]))
                    ? request.OptionLabels[1] : "取消",
            };
            cancel.Pressed += () => Complete(new ChoiceResult { Cancelled = true });
            _buttonBox.AddChild(cancel);
        }

        /// <summary>
        /// 【P3·H】检视（**私密**）：把被检视卡的面呈现给**检视者本人**（该请求只下发给检视者座位），
        /// 点"确认"回包 `Cancelled=false`；超时/关闭按"已查看"处理（检视不改变状态）。
        /// </summary>
        private void BuildInspectCards(ChoiceRequest request)
        {
            if (request.OptionUids != null)
            {
                foreach (var uid in request.OptionUids)
                {
                    if (string.IsNullOrEmpty(uid)) continue;
                    var label = new Label
                    {
                        Text = "· " + _resolveLabel(uid),
                        MouseFilter = Control.MouseFilterEnum.Ignore,
                        AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    };
                    _buttonBox.AddChild(label);
                }
            }

            var ok = new Button { Text = "确认（已查看）" };
            UITheme.ApplyPrimaryButton(ok);
            ok.Pressed += () => Complete(new ChoiceResult { Cancelled = false });
            _buttonBox.AddChild(ok);
        }

        /// <summary>
        /// 【XQ 批M·2026-11-04】`SelectCounter`：选择要复制的**指示物类别**（XQ021 臣服于命运）。
        ///
        /// 候选来自 `OptionLabels`（**不是** `OptionUids`——指示物没有卡 UID，不许拿名字冒充 UID）。
        /// 每个候选一个按钮，回包 `SelectedUid` ＝ 该指示物名的**原文**（服务端按同一份名单复检）。
        /// 用户 2026-11-04 口径："指示物需要的新玩家选择窗 ui 上列举所有可选指示物即可"。
        /// </summary>
        private void BuildCounterChoice(ChoiceRequest request)
        {
            if (request.OptionLabels != null)
            {
                foreach (var name in request.OptionLabels)
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    string marker = name;
                    var btn = new Button { Text = marker };
                    btn.Pressed += () => Complete(new ChoiceResult { SelectedUid = marker, Cancelled = false });
                    _buttonBox.AddChild(btn);
                }
            }
            AddCancelIfAllowed(request, "放弃");
        }

        /// <summary>
        /// 【XQ 批M·2026-11-04】`TextInput`：**卡名输入窗**（XQ026 通缉令「说出一个角色牌名称」）。
        ///
        /// 用户 2026-11-04 口径："输入卡名在下拉窗模糊匹配卡名，点击自动填入卡名，
        /// 点击输入框内确认按钮完成卡名选择"。实现＝
        ///  · `LineEdit` 输入即过滤（子串、忽略大小写）；
        ///  · `ItemList` 列出匹配项，**点一下就自动填入**输入框（不直接提交，玩家还能再改）；
        ///  · "确认"按钮提交 `SelectedUid`＝输入框里的卡名原文（服务端按候选表**权威复检**，
        ///    不在候选里的名字会被判为非法 ⇒ 整条效果不发动）。
        /// 候选来自 `OptionLabels`（服务端按公开卡池提供的角色牌名，不取本局实例）。
        /// </summary>
        private void BuildTextInput(ChoiceRequest request)
        {
            var all = request.OptionLabels ?? new System.Collections.Generic.List<string>();
            var input = new LineEdit
            {
                PlaceholderText = "输入卡名（可模糊匹配）",
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            };
            _buttonBox.AddChild(input);

            // 【2026-11-14·用户实测】候选列表给足高度（原 170 高＋固定 460 宽的窗，末尾「确认」被挤到窗外，
            // 只能把界面拉大才点得到）。宽度交给 `WideWidth`，高度由 `ApplyTextLayout` 按真实内容重算。
            var list = new ItemList
            {
                CustomMinimumSize = new Vector2(ChoiceWindowLayout.ContentWidth(_windowWidth), 240),
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            };
            _buttonBox.AddChild(list);

            bool suppress = false;
            void Refresh(string text)
            {
                if (suppress) return;
                string q = Script.IO.WebSafeText.ToLowerAscii((text ?? "").Trim());
                list.Clear();
                foreach (var name in all)
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (q.Length > 0 && !Script.IO.WebSafeText.ToLowerAscii(name).Contains(q, System.StringComparison.Ordinal)) continue;
                    list.AddItem(name);
                }
            }

            input.TextChanged += Refresh;
            // 点击候选 == 自动填入（不提交）：玩家可以再改，也可以直接按确认
            list.ItemSelected += idx =>
            {
                int i = (int)idx;
                if (i < 0 || i >= list.ItemCount) return;
                suppress = true;
                input.Text = list.GetItemText(i);
                input.CaretColumn = input.Text.Length;
                suppress = false;
            };
            Refresh("");   // 初始列出全部候选（可滚动翻阅）

            var confirm = new Button { Text = "确认" };
            confirm.Pressed += () =>
            {
                string name = (input.Text ?? "").Trim();
                if (name.Length == 0) return;   // 空着不提交（等于还没说）
                Complete(new ChoiceResult { SelectedUid = name, Cancelled = false });
            };
            UITheme.ApplyPrimaryButton(confirm);
            _buttonBox.AddChild(confirm);
            AddCancelIfAllowed(request, "放弃");
        }

        private void AddCancelIfAllowed(ChoiceRequest request, string cancelLabel = "取消")        {
            if (request.ForceChoice) return;
            var cancel = new Button { Text = cancelLabel };
            cancel.Pressed += () => Complete(new ChoiceResult { Cancelled = true });
            _buttonBox.AddChild(cancel);
        }

        private void Complete(ChoiceResult result)
        {
            if (_dismissed) return;
            _dismissed = true;
            result.RequestId = _request?.RequestId;
            _onResult?.Invoke(result);
            PopupTransition.Close(this, free: true);
        }
    }
}
