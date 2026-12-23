using System.Collections.Generic;
using Godot;
using Script.IO;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.UI.Online
{
    /// <summary>
    /// 【单机房间页 · 2026-10-29 用户口径】**进单机模式先进房间，再打**。
    ///
    /// 用户原话（2026-10-29）：
    ///   「单机模式现在的逻辑是直接点击后直接进入。需要修改为单机模式进入一个房间，
    ///     UI 上参考联机模式房间，但是要给 P1P2 都选择卡组。不需要准备按钮，
    ///     选择卡组后点开始直接进入游戏」。
    ///
    /// 与联机房间页（`RoomOl`）的**差别**（这才是本页存在的理由）：
    ///   · 只有一条连接、一个座位 → 本页有**两个卡组下拉框**（座位1=玩家甲、座位2=玩家乙）；
    ///   · 没有「准备 / 取消准备 / 踢人 / 离开房间」这些"人际协商"按钮 —— 没有对手要等，
    ///     选完两侧卡组点「开始对战」就开打；
    ///   · 不显示"本机地址"提示（内嵌服务端只在回环上，没有第二台机器要连）。
    ///
    /// **本页不 Poll 会话**：两条会话的 `Poll()` 归 `LocalMatchLauncher` 独占
    /// （同一个 WebSocket peer 一帧 poll 两次会丢包/乱序，见其类头）。本页只读状态 + 发请求。
    ///
    /// 卡组规则一条都不放宽：选完即把 JSON 发给**服务端**校验（`LobbyServer.HandleSelectDeck`），
    /// 本页显示的"校验通过/违规原因"是服务端下发的权威状态，不是本地猜的。
    /// </summary>
    public partial class LocalRoomOl : Control
    {
        private Label _roomLabel;
        private Label _seat1StatusLabel;
        private Label _seat2StatusLabel;
        private Label _hintLabel;
        private Label _statusLabel;
        private OptionButton _seat1Option;
        private OptionButton _seat2Option;
        private Button _beginButton;
        private Button _backButton;
        private Button _importButton;
        /// <summary>「座位2 由电脑操作」勾选框（程序化创建，见 <see cref="BuildBotToggle"/>）。</summary>
        private CheckBox _botCheck;      // 座位2
        private CheckBox _botCheck1;     // 座位1（双 Bot 观战）

        /// <summary>玩家卡组下拉框「下标 → 卡组全路径」映射。</summary>
        private readonly List<string> _deckPaths = new List<string>();
        private readonly SavedDeckFilters[] _deckFilters = new SavedDeckFilters[3];
        private readonly OptionButton[] _difficultyOptions = new OptionButton[3];
        private readonly float[] _pickerLeft = new float[3];

        // 分别记住每席的玩家卡组和 BOT，切换操作者时恢复对应选择。
        private readonly int[] _selectedDeck = new int[3];
        private readonly int[] _selectedBot = new int[3];

        /// <summary>程序化改动下拉框选中项时抑制 `ItemSelected`（回填默认值/回滚都会触发它）。</summary>
        private bool _suppressSignal;

        /// <summary>
        /// 待提交标记（下标 1/2）：true = 该座位的卡组还没成功发给服务端。
        ///
        /// 【为什么需要它 — 真机冒烟才暴露的时序坑】本页 `_Ready` 一定**早于**"双方入房"：
        /// 启动器是同步返回后再异步握手/建房/入房的，而 `_Ready` 里提交卡组时阶段还是 `Connecting`，
        /// 启动器会拒绝（"当前阶段不能更换卡组"）。若只在 `_Ready` 提交一次，两份卡组**永远发不出去**，
        /// 「开始对战」按钮会一直灰着 —— 而单测全绿（单测是自己手动调 `SubmitDeckForSeat` 的）。
        /// 所以改成"标记待提交 → 阶段到了就刷出去"，`_Ready` 和下拉框改动都只是置标记。
        /// </summary>
        private readonly bool[] _pendingSubmit = new bool[3];

        /// <summary>「开始对战」已点过：此后卡组锁定（服务端 `Ready` 也会拒绝更换），按钮与下拉框一并禁用。</summary>
        private bool _begun;

        /// <summary>状态刷新节流（房间状态由启动器每帧更新，没必要每帧重建字符串）。</summary>
        private double _refreshTimer;

        /// <summary>冒烟自动开始的等待时间（秒）：留一点时间让"进房 → 提交卡组"先落地。</summary>
        private double _autoBeginTimer;

        /// <summary>「两侧都已就绪」的提示只打一次（否则每帧刷新都会把状态行覆盖成同一句）。</summary>
        private bool _readyNotified;

        public override void _Ready()
        {
            WebDiagnostics.Mark("room.local.enter");
            // --wp-auto=botvsbot --wp-botprofile=rumor-radio
            if (WebPerfParams.AutoEnter == "botvsbot" && !string.IsNullOrEmpty(WebPerfParams.BotProfile))
                for (int i = 0; i < BotDeckCatalog.Profiles.Count; i++)
                    if (BotDeckCatalog.Profiles[i].Id == WebPerfParams.BotProfile)
                        _selectedBot[1] = _selectedBot[2] = i;
            _roomLabel = GetNodeOrNull<Label>("Panel/RoomLabel");
            _seat1StatusLabel = GetNodeOrNull<Label>("Panel/Seat1Panel/Seat1StatusLabel");
            _seat2StatusLabel = GetNodeOrNull<Label>("Panel/Seat2Panel/Seat2StatusLabel");
            _hintLabel = GetNodeOrNull<Label>("Panel/HintLabel");
            _statusLabel = GetNodeOrNull<Label>("Panel/StatusLabel");
            _seat1Option = GetNodeOrNull<OptionButton>("Panel/Seat1Panel/Seat1Option");
            _seat2Option = GetNodeOrNull<OptionButton>("Panel/Seat2Panel/Seat2Option");
            _beginButton = GetNodeOrNull<Button>("Panel/BeginButton");
            _backButton = GetNodeOrNull<Button>("Panel/BackButton");

            if (_beginButton != null) _beginButton.Pressed += OnBeginPressed;
            if (_backButton != null) _backButton.Pressed += OnBackPressed;
            if (GetNodeOrNull<Button>("Panel/BotStatsButton") is { } statsButton)
            {
                string folder = ProjectSettings.GlobalizePath(BotMatchPlayStatistics.ReportDirectory);
                statsButton.Visible = !OS.HasFeature("web") && DirAccess.DirExistsAbsolute(folder);
                UITheme.ApplySecondaryButton(statsButton, shellFeedback: true);
                statsButton.Pressed += () =>
                {
                    if (OS.ShellOpen(folder) != Error.Ok) SetStatus($"BOT 出牌统计保存于 {folder}");
                };
            }

            _importButton = new Button
            {
                Name = "ImportBattle", Text = "导入对战存档", Position = new Vector2(692, 438),
                Size = new Vector2(224, 36), Disabled = true,
                TooltipText = "使用文件中的双方卡组、BOT 和难度继续单人对战。读档不更新战绩及挑战进度。"
            };
            GetNode<Control>("Panel").AddChild(_importButton);
            UITheme.ApplySecondaryButton(_importButton, shellFeedback: true);
            _importButton.Pressed += () => BattleFiles.Import(this, OnImport, SetStatus);
            ApplyTheme();
            var rival = LocalMatchLauncher.Instance?.Challenge;
            if (rival != null)
            {
                for (int i = 0; i < BotDeckCatalog.Profiles.Count; i++)
                    if (BotDeckCatalog.Profiles[i].Id == rival.Id) _selectedBot[2] = i;
            }
            BuildDeckDropdowns();
            if (rival == null) BuildBotToggle();
            else
            {
                GetNode<Label>("Panel/Seat1Panel/Seat1TitleLabel").Text = "我的卡组";
                GetNode<Label>("Panel/Seat2Panel/Seat2TitleLabel").Text = rival.Name;
                GetNode<Label>("Panel/HintLabel").Text = "选择自己的卡组，击败对手即可记录通关进度。";
                _difficultyOptions[2].SetItemText(1, "普通");
            }

            if (LocalMatchLauncher.Instance == null)
            {
                SetStatus("单机对局未启动（启动器不存在），请返回主菜单重新进入。");
                if (_beginButton != null) _beginButton.Disabled = true;
                return;
            }

            // 两侧默认卡组都标为"待提交"：`_Ready` 此刻通常还没入房（阶段不对，服务端会拒），
            // 真正的提交发生在 `RefreshState` 看到 `WaitingDecks` 之后（见 `_pendingSubmit` 的说明）。
            _pendingSubmit[1] = true;
            _pendingSubmit[2] = true;
            RefreshState();
        }

        // ==================== 主题 / 下拉框 ====================

        /// <summary>与联机大厅/房间页同一套视觉语言（`UITheme` 是唯一配色真源）。</summary>
        private void ApplyTheme()
        {
            BackdropHelper.ApplyPageBackdrop(this, "res://Assets/Backdrops/scene_08.jpg", 0.24f);
            if (GetNodeOrNull<Panel>("Panel") is Panel panel) UITheme.ApplyPanel(panel);
            // 两个座位各自一块内嵌面板（与联机房间页的"我的卡组"区同款深底+灰蓝边框）
            foreach (string path in new[] { "Panel/Seat1Panel", "Panel/Seat2Panel" })
            {
                if (GetNodeOrNull<Panel>(path) is Panel seatPanel) UITheme.ApplyPanel(seatPanel);
            }

            if (_roomLabel != null) UITheme.ApplyTitle(_roomLabel, 26);
            // 【2026-11-07 修复】原路径写成 `Seat1Column`（场景里根本没有这个节点，实际叫 `Seat1Panel`）
            // ⇒ 两个座位标题一直没套上主题色，比同页其他文字更亮。这里改对路径。
            foreach (string path in new[]
                     {
                         "Panel/Seat1Panel/Seat1TitleLabel",
                         "Panel/Seat2Panel/Seat2TitleLabel",
                     })
            {
                if (GetNodeOrNull<Label>(path) is Label lb) UITheme.ApplyBody(lb);
            }
            if (_seat1StatusLabel != null) UITheme.ApplyBody(_seat1StatusLabel);
            if (_seat2StatusLabel != null) UITheme.ApplyBody(_seat2StatusLabel);
            if (_hintLabel != null) UITheme.ApplyBody(_hintLabel);
            if (_statusLabel != null) UITheme.ApplyBody(_statusLabel);

            UITheme.ApplySelect(_seat1Option);
            UITheme.ApplySelect(_seat2Option);
            UITheme.ApplyPrimaryButton(_beginButton, shellFeedback: true);
            UITheme.ApplySecondaryButton(_backButton, shellFeedback: true);
        }

        /// <summary>
        /// 玩家席使用卡组目录与上次选择，BOT 席使用内置 BOT 名单。
        /// </summary>
        private void BuildDeckDropdowns()
        {
            var paths = DeckCatalog.ListDeckPaths();
            int index = DeckSelection.ResolveDefaultIndex(paths);

            _deckPaths.Clear();
            _deckPaths.AddRange(paths);

            _selectedDeck[1] = index;
            _selectedDeck[2] = index;
            BuildDeckPicker(1, _seat1Option);
            BuildDeckPicker(2, _seat2Option);
            GD.Print($"[LocalRoomOl] 卡组下拉框已就绪：{paths.Count} 个，两侧默认「{DeckCatalog.DisplayName(paths[index])}」");
        }

        private void BuildDeckPicker(int seat, OptionButton option)
        {
            if (option == null) return;
            _pickerLeft[seat] = option.OffsetLeft;
            var difficulty = new OptionButton
            {
                Name = $"Seat{seat}Difficulty",
                OffsetLeft = option.OffsetLeft,
                OffsetTop = option.OffsetTop,
                OffsetRight = option.OffsetLeft + 122,
                OffsetBottom = option.OffsetBottom,
                TooltipText = "选择 BOT 难度",
            };
            option.GetParent().AddChild(difficulty);
            UITheme.ApplySelect(difficulty);
            difficulty.AddItem("简单", (int)BotDifficulty.Normal);
            difficulty.AddItem("中等", (int)BotDifficulty.Medium);
            difficulty.AddItem("困难", (int)BotDifficulty.Hard);
            var launcher = LocalMatchLauncher.Instance;
            // --wp-auto=botmatchhard 复测 Web 跨页面起手牌，普通玩家仍由下拉框选择难度。
            if (seat == 2 && launcher != null && LocalMatchLauncher.AutoBotSeat2 &&
                string.Equals(WebPerfParams.AutoEnter, "botmatchhard", System.StringComparison.OrdinalIgnoreCase))
                launcher.Seat2BotDifficulty = BotDifficulty.Hard;
            var current = seat == 1 ? launcher?.Seat1BotDifficulty : launcher?.Seat2BotDifficulty;
            difficulty.Select(difficulty.GetItemIndex((int)(current ?? BotDifficulty.Normal)));
            difficulty.ItemSelected += index =>
            {
                if (_begun || !IsBotSeat(seat) || LocalMatchLauncher.Instance is not { } local) return;
                var selected = (BotDifficulty)difficulty.GetItemId((int)index);
                if (seat == 1) local.Seat1BotDifficulty = selected;
                else local.Seat2BotDifficulty = selected;
            };
            _difficultyOptions[seat] = difficulty;

            _deckFilters[seat] = new SavedDeckFilters(() => FillDropdown(seat, option));
            _deckFilters[seat].AttachPicker(option);
            option.ItemSelected += index => OnSelectionChanged(seat, option.GetItemId((int)index));
            FillDropdown(seat, option);
        }

        private void FillDropdown(int seat, OptionButton option)
        {
            if (option == null) return;
            bool isBot = IsBotSeat(seat);
            _suppressSignal = true;
            option.Visible = isBot;
            _deckFilters[seat].SetPickerVisible(!isBot);
            var difficulty = _difficultyOptions[seat];
            difficulty.Visible = isBot;
            option.OffsetLeft = isBot ? difficulty.OffsetRight + 10 : _pickerLeft[seat];
            option.TooltipText = isBot ? "选择 BOT 名称" : "选择卡组";
            if (isBot)
            {
                option.Clear();
                for (int i = 0; i < BotDeckCatalog.Profiles.Count; i++)
                    option.AddItem(BotDeckCatalog.Profiles[i].Name, i);
                option.Select(_selectedBot[seat]);
            }
            else
            {
                _deckFilters[seat].FillPicker(option, _deckPaths, _selectedDeck[seat]);
            }
            _suppressSignal = false;
        }

        private static bool IsBotSeat(int seat) => LocalMatchLauncher.Instance?.IsBotSeat(seat) == true;

        private string SelectedDeckPath(int seat) => IsBotSeat(seat)
            ? BotDeckCatalog.Profiles[_selectedBot[seat]].DeckPath
            : _deckPaths[_selectedDeck[seat]];

        private bool SelectedDecksReady(LocalMatchLauncher launcher)
        {
            if (!launcher.BothDecksReady || _pendingSubmit[1] || _pendingSubmit[2]) return false;
            for (int seat = 1; seat <= 2; seat++)
            {
                if (IsBotSeat(seat) && launcher.DeckStateOfSeat(seat)?.DeckName != BotDeckCatalog.Profiles[_selectedBot[seat]].Name)
                    return false;
            }
            return true;
        }

        // ==================== 人机对战开关 ====================

        /// <summary>
        /// 「座位2 由电脑操作」/「座位1 也由电脑操作（双 Bot 观战）」两个勾选框。
        ///
        /// 【为什么程序化创建而不改 .tscn】本页布局是**绝对定位**（每个节点写死 offset），
        /// 手改场景文件容易在编辑器重存时被打回；而这块 UI 只有两个勾选框，代码里放比场景里放更稳。
        /// 位置：各自座位面板内、卡组状态文字（96~146）之下。
        ///
        /// 【两个开关各自独立】只勾座位2 ＝ 人机对战（玩家当先手）；只勾座位1 ＝ 玩家当后手；
        /// 两个都勾 ＝ **双 Bot 观战**（不需要人参与，用来验证"Bot 能不能把一局正常打下去"）。
        /// </summary>
        private void BuildBotToggle()
        {
            BuildSeatBotToggle(1);
            BuildSeatBotToggle(2);
        }

        /// <summary>给某个座位面板建「由电脑操作」勾选框。`seat` 只影响节点名/文案/回调。</summary>
        private void BuildSeatBotToggle(int seat)
        {
            var panel = GetNodeOrNull<Panel>($"Panel/Seat{seat}Panel");
            if (panel == null) return;

            bool initial = seat == 1
                ? LocalMatchLauncher.Instance?.Seat1IsBot == true
                : LocalMatchLauncher.Instance?.Seat2IsBot == true;

            var check = new CheckBox
            {
                Name = $"Seat{seat}BotCheck",
                Text = "由电脑操作（BOT）",
                TooltipText = "勾选后按 BOT 名称选择，对局自动使用其绑定卡组。",
                ButtonPressed = initial,
            };
            check.Position = new Vector2(16, 174);
            check.Size = new Vector2(406, 34);
            check.AddThemeColorOverride("font_color", UITheme.Text);
            check.AddThemeColorOverride("font_hover_color", UITheme.Text);
            check.AddThemeColorOverride("font_pressed_color", UITheme.Text);
            check.AddThemeColorOverride("font_hover_pressed_color", UITheme.Text);
            check.Toggled += on => OnSeatBotToggled(seat, on);
            panel.AddChild(check);
            if (seat == 1) _botCheck1 = check; else _botCheck = check;

            // 【冒烟】`--wp-auto=botmatch` / `botvsbot`：一次性消费，等价于玩家手点这个框
            // （设 `ButtonPressed` 会触发 Toggled → `OnSeatBotToggled`，所以该分支里不要再显式调一次）
            bool autoBot = seat == 1 ? LocalMatchLauncher.AutoBotSeat1 : LocalMatchLauncher.AutoBotSeat2;
            if (autoBot)
            {
                if (seat == 1) LocalMatchLauncher.AutoBotSeat1 = false;
                else LocalMatchLauncher.AutoBotSeat2 = false;
                GD.Print($"[LocalRoomOl][冒烟] 自动勾上「座位{seat} 由电脑操作」");
                check.ButtonPressed = true;
            }
            else if (check.ButtonPressed)
            {
                // 重新进本页（上一局已勾过）：把状态栏也恢复成对应的 Bot 模式
                OnSeatBotToggled(seat, true);
            }
        }

        /// <summary>更换座位操作者并切换选择项，重新提交当前操作者的卡组。</summary>
        private void OnSeatBotToggled(int seat, bool on)
        {
            var launcher = LocalMatchLauncher.Instance;
            if (launcher != null)
            {
                if (seat == 1) launcher.Seat1IsBot = on;
                else launcher.Seat2IsBot = on;
            }
            GD.Print($"[LocalRoomOl] 座位{seat} 由电脑操作：{(on ? "开" : "关")}");

            bool bothBots = launcher != null && launcher.BothSeatsAreBots;
            if (bothBots)
                SetStatus("两个座位都由电脑操作：整局自动进行（观战模式，F1/F2 切视角看双方）。");
            else if (on)
                SetStatus(seat == 1
                    ? "座位1 将由电脑操作：你操作座位2（F2 视角）。"
                    : "座位2 将由电脑操作：你只操作座位1（F1），Bot 自己出牌与回决策。");
            else if (launcher?.IsBotSeat(seat == 1 ? 2 : 1) != true)
                SetStatus("两个座位都由你操作（双人热座，F1/F2 切视角）。");
            ApplySelection(seat);
        }

        private void OnSelectionChanged(int seat, int index)
        {
            if (_suppressSignal) return;
            if (_begun)
            {
                FillDropdown(seat, seat == 2 ? _seat2Option : _seat1Option);
                SetStatus("已开始开局流程：卡组已锁定。");
                return;
            }
            if (IsBotSeat(seat))
            {
                if (index < 0 || index >= BotDeckCatalog.Profiles.Count) return;
                _selectedBot[seat] = index;
            }
            else
            {
                if (index < 0 || index >= _deckPaths.Count) return;
                _selectedDeck[seat] = index;
                DeckSelection.Remember(_deckPaths[index]);
            }
            ApplySelection(seat);
        }

        private void ApplySelection(int seat)
        {
            FillDropdown(seat, seat == 2 ? _seat2Option : _seat1Option);
            _pendingSubmit[seat] = true;
            if (LocalMatchLauncher.Instance?.Challenge != null) OnlineClientContext.Session?.Poll();
            FlushPendingSubmits();
            RefreshState();
        }

        /// <summary>
        /// 把两个座位"待提交"的卡组发出去。**只有**在启动器已进入 `WaitingDecks` 时才会真的发；
        /// 否则原样保留标记，等阶段到了下一帧再发（见 `_pendingSubmit` 的时序说明）。
        /// </summary>
        private void FlushPendingSubmits()
        {
            var launcher = LocalMatchLauncher.Instance;
            if (launcher == null || !launcher.IsWaitingDecksStage) return;
            for (int seat = 1; seat <= 2; seat++)
            {
                if (!_pendingSubmit[seat]) continue;
                if (SubmitSeat(seat)) _pendingSubmit[seat] = false;
            }
        }

        /// <summary>把某座位当前选中的卡组提交给服务端校验（异步结果由 <see cref="RefreshState"/> 反映）。</summary>
        private bool SubmitSeat(int seat)
        {
            var launcher = LocalMatchLauncher.Instance;
            if (launcher == null) return false;
            string path = SelectedDeckPath(seat);
            if (!launcher.SubmitDeckForSeat(seat, path, out var error))
            {
                // 阶段未到属正常（入房前），不打扰玩家；其他原因才提示
                if (error != null && error.Length > 0) GD.Print($"[LocalRoomOl] {SeatName(seat)} 暂不能提交卡组：{error}");
                return false;
            }
            WebDiagnostics.Mark("room.local.submit", "seat=" + seat);
            SetStatus($"{SeatName(seat)} 已提交卡组「{DeckCatalog.DisplayName(path)}」，等待服务端校验…");
            return true;
        }

        // ==================== 每帧：状态刷新 + 冒烟自动开始 ====================

        public override void _Process(double delta)
        {
            // 待提交的卡组：入房（`WaitingDecks`）之后立刻发出去，玩家一进房就能看到校验结果
            FlushPendingSubmits();

            _refreshTimer += delta;
            if (_refreshTimer >= 0.2)
            {
                _refreshTimer = 0;
                RefreshState();
            }

            // 【冒烟】等到"真的能开"才点（不能只等固定时间：入房/提交卡组都要几个来回，
            // 早点点空一次就再也不点了，冒烟会永远停在房间页）
            var launcher = LocalMatchLauncher.Instance;
            if (!_begun && LocalMatchLauncher.AutoBeginWithDefaultDecks
                && launcher != null && launcher.IsWaitingDecksStage && SelectedDecksReady(launcher))
            {
                _autoBeginTimer += delta;
                if (_autoBeginTimer >= 0.3)
                {
                    LocalMatchLauncher.AutoBeginWithDefaultDecks = false;
                    GD.Print("[LocalRoomOl][冒烟] 自动点「开始对战」（等价于玩家手动点击）");
                    OnBeginPressed();
                }
            }
        }

        /// <summary>
        /// 刷新页面文案 + 按钮可用性。
        /// 数据来源全部是**服务端下发的房间状态**（经启动器转发），本页不做任何规则判断。
        /// </summary>
        private void RefreshState()
        {
            var launcher = LocalMatchLauncher.Instance;
            if (launcher == null)
            {
                if (_roomLabel != null) _roomLabel.Text = "单机对战";
                if (_beginButton != null) _beginButton.Disabled = true;
                return;
            }

            if (_roomLabel != null)
            {
                _roomLabel.Text = string.IsNullOrEmpty(launcher.RoomId)
                    ? $"单机对战 · 正在建立房间…（{launcher.StageName}）"
                    : $"单机对战 · 房间 {launcher.RoomId}";
            }

            bool waiting = launcher.IsWaitingDecksStage;
            _importButton.Disabled = !waiting || _begun;
            SetSeatStatus(_seat1StatusLabel, launcher, 1);
            SetSeatStatus(_seat2StatusLabel, launcher, 2);

            if (launcher.IsInMatchStage)
            {
                SetStatus("对局已开始，正在进入战场…");
            }
            else if (launcher.IsFailed)
            {
                SetStatus($"启动失败：{launcher.LastError}");
            }
            else if (!waiting && !_begun)
            {
                SetStatus($"正在准备房间（{launcher.StageName}）…");
            }
            bool canBegin = waiting && !_begun && SelectedDecksReady(launcher);
            if (canBegin && !_readyNotified)
            {
                _readyNotified = true;
                WebDiagnostics.Mark("room.local.ready");
                SetStatus("两侧卡组均通过校验，可以开始对战。");
            }
            else if (!canBegin && !_begun)
            {
                _readyNotified = false;   // 卡组被换过/失效：下次就绪时再提示一次
            }
            if (_beginButton != null)
            {
                _beginButton.Disabled = !canBegin;
                _beginButton.Text = _begun ? "正在开始…" : "开始对战";
            }
            if (_seat1Option != null) _seat1Option.Disabled = _begun || !waiting;
            if (_seat2Option != null) _seat2Option.Disabled = _begun || !waiting;
            for (int seat = 1; seat <= 2; seat++)
                if (_difficultyOptions[seat] != null) _difficultyOptions[seat].Disabled = _begun || !waiting;
            if (launcher?.Challenge is { } rival)
            {
                _roomLabel.Text = $"单人挑战 · {rival.Name} · {SoloChallenge.Tiers[(int)launcher.Seat2BotDifficulty]}";
                _seat2Option.Disabled = true;
                _difficultyOptions[2].Disabled = true;
            }
            if (_botCheck1 != null) _botCheck1.Disabled = _begun;
            if (_botCheck != null) _botCheck.Disabled = _begun;
            _deckFilters[1]?.SetLocked(_begun || !waiting);
            _deckFilters[2]?.SetLocked(_begun || !waiting);

            if (_hintLabel != null)
            {
                _hintLabel.Text = !waiting
                    ? "正在建立本地对局（内嵌服务器 + 两个客户端）…"
                    : canBegin
                        ? "两侧卡组均已通过校验 —— 点「开始对战」直接进入游戏（无需准备）。"
                        : "两侧卡组都通过校验后才能开始（卡组规则由服务端裁决）。";
            }
        }

        private void SetSeatStatus(Label label, LocalMatchLauncher launcher, int seat)
        {
            if (label == null) return;
            var st = launcher.DeckStateOfSeat(seat);
            if (st == null)
            {
                label.Text = "未进城（等待入房…）";
                label.AddThemeColorOverride("font_color", UITheme.Disabled);
                return;
            }
            if (!st.HasDeck)
            {
                label.Text = "卡组：未提交";
                label.AddThemeColorOverride("font_color", UITheme.Text);
                return;
            }
            if (st.DeckValid)
            {
                label.Text = $"卡组：{st.DeckName}（{WebSafeText.Int(st.DeckCardCount)} 张）　校验通过";
                label.AddThemeColorOverride("font_color", UITheme.Success);
                return;
            }
            label.Text = $"卡组违规：{st.DeckError}";
            label.AddThemeColorOverride("font_color", UITheme.Danger);
        }

        // ==================== 按钮 ====================

        private void OnImport(string text)
        {
            if (_begun || LocalMatchLauncher.Instance is not { } launcher) return;
            try
            {
                launcher.ImportBattle(text, reason =>
                {
                    if (GodotObject.IsInstanceValid(this) && IsInsideTree())
                        SetStatus($"存档未载入，请返回主菜单重试。{reason}");
                });
                _begun = true;
                SetStatus("正在恢复存档，读档对局不计战绩和挑战进度。");
                RefreshState();
            }
            catch (System.Exception e) { SetStatus("导入失败：" + e.Message); }
        }

        /// <summary>「开始对战」：没有准备按钮，直接进开局流程（准备由启动器内部代劳）。</summary>
        private void OnBeginPressed()
        {
            if (_begun) return;
            var launcher = LocalMatchLauncher.Instance;
            if (launcher == null) { SetStatus("单机对局未启动，请返回主菜单重新进入。"); return; }

            if (!SelectedDecksReady(launcher))
            {
                SetStatus("两侧卡组都必须通过校验才能开始。");
                RefreshState();
                return;
            }

            _begun = true;                                   // 先锁 UI，避免连点两次发两轮 SelectDeck
            if (!launcher.BeginMatch(SelectedDeckPath(1), SelectedDeckPath(2), out var error))
            {
                _begun = false;
                SetStatus($"无法开始：{error}");
                RefreshState();
                return;
            }
            SetStatus("正在开始对局…");
            RefreshState();
        }

        /// <summary>返回主菜单：停掉本地对局（含内嵌服务端），不留半条连接。</summary>
        private void OnBackPressed()
        {
            GD.Print("[LocalRoomOl] 返回主菜单：停止本地对局");
            LocalMatchLauncher.StopIfRunning();
            // 与联机房间页同口径：按钮回调里不能同步 `ChangeSceneToFile`（"Parent node is busy"）
            GameManager.Instance?.GoToStateDeferred(GameManager.GameState.MainMenu);
        }

        private static string SeatName(int seat) => seat == 2 ? "玩家乙（座位 2）" : "玩家甲（座位 1）";

        private void SetStatus(string text)
        {
            if (_statusLabel != null) _statusLabel.Text = text;
            // 无头冒烟时页面没有"眼睛"，状态必须落日志才能判断卡在哪一步（与 `RoomOl.SetStatus` 同口径）
            GD.Print($"[LocalRoomOl] {text}");
        }
    }
}
