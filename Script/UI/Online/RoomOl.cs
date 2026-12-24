using System.Collections.Generic;
using Godot;
using Script.IO;
using Script.Net.Godot;
using Script.Net.Lobby;

namespace Script.UI.Online
{
    /// <summary>
    /// 【大厅/房间 UI · 增量 B】**联机房间页**（在线专用；单机 `RoomOl.tscn` 保持原样不动）。
    ///
    /// 【2026-11-09 用户口径 · 三件事】
    ///   ① **布局与「单人测试模式」的房间页一致**：左右两块座位面板，各自一行卡组下拉框 + 状态文字；
    ///      但**和玩家对战不能看到对手选择的卡组**（D7 仍然成立：对手面板没有下拉框，卡组名/张数/违规原因不下发）。
    ///   ② 房间页新增「加入 BOT」（仅房主 + 有空位时可点）：房主进程里多养一条真实客户端会话
    ///      （<see cref="OnlineBotSeat"/>），BOT **在房内时房主可以看到也可以替它选卡组**；
    ///      这种对局的基本逻辑与单人测试模式一致（同一条服务端裁决 / 同一套快照），但**不能切换视角**。
    ///   ③ BOT 与玩家一样占一个位、可被房主踢出；房主退出房间时若只剩 BOT，房间解散（服务端 `HumanCount`）。
    ///
    /// 规则全部由服务端裁决（本页只发请求 + 显示）：谁是房主、谁准备好、卡组是否合规、能不能开局。
    /// 本页唯一的"代跑"是**替 BOT 发言**（选卡组/准备/踢出后的收尾），因为 BOT 没有 UI 也不会说话。
    /// </summary>
    public partial class RoomOl : Control
    {
        private Label _roomLabel, _hintLabel, _statusLabel;
        /// <summary>【增量 D】"本机已建立主机"的局域网地址提示（只在房主本机托管服务端时显示）。</summary>
        private Label _hostHintLabel;

        /// <summary>座位 1/2 的控件（下标 1、2；0 号不用）。</summary>
        private readonly Label[] _seatTitle = new Label[3];
        private readonly Label[] _seatStatus = new Label[3];
        private readonly OptionButton[] _seatOption = new OptionButton[3];
        private readonly Button[] _seatKick = new Button[3];

        private Button _readyButton, _startButton, _addBotButton, _leaveButton;
        private RoomTools _tools;

        /// <summary>下拉框「显示名 → 卡组全路径」的映射（两个座位共用同一份目录）。</summary>
        private readonly List<string> _deckPaths = new List<string>();
        private readonly SavedDeckFilters[] _deckFilters = new SavedDeckFilters[3];

        /// <summary>两个座位当前选中的卡组路径（下标 1/2；0 号不用）。</summary>
        private readonly string[] _chosenPath = new string[3];

        /// <summary>最后一个**成功提交**给服务端的下拉框下标（准备后锁定卡组时用它把 UI 选回来）。</summary>
        private readonly int[] _committedIndex = { -1, -1, -1 };

        /// <summary>
        /// 程序化改动下拉框选中项时抑制 `ItemSelected`（否则"回填/回滚"会被当成玩家又选了一次）。
        /// 用**计数**而不是 bool：`FillDropdown` 会嵌套调用（给另一座位重填真实列表），
        /// bool 会在内层提前清零，外层随后那次赋值就成了"玩家选择"，把刚回滚的卡组又提交一遍。
        /// </summary>
        private int _suppressDeckSignal;

        /// <summary>已替 BOT 提交过卡组（避免每帧重发；BOT 座位被清空时重置）。</summary>
        private bool _botDeckSubmitted;

        private ClientSession _session;
        private RoomState _room;
        private string _actionRequestId;
        private LobbyRequestKind _pendingAction;

        public override void _Ready()
        {
            _roomLabel = GetNodeOrNull<Label>("Panel/RoomLabel");
            _hintLabel = GetNodeOrNull<Label>("Panel/HintLabel");
            _statusLabel = GetNodeOrNull<Label>("Panel/StatusLabel");
            _hostHintLabel = GetNodeOrNull<Label>("Panel/HostHintLabel");

            for (int seat = 1; seat <= 2; seat++)
            {
                _seatTitle[seat] = GetNodeOrNull<Label>($"Panel/Seat{seat}Panel/Seat{seat}TitleLabel");
                _seatStatus[seat] = GetNodeOrNull<Label>($"Panel/Seat{seat}Panel/Seat{seat}StatusLabel");
                _seatOption[seat] = GetNodeOrNull<OptionButton>($"Panel/Seat{seat}Panel/Seat{seat}Option");
                _seatKick[seat] = GetNodeOrNull<Button>($"Panel/Seat{seat}Panel/Seat{seat}KickButton");

                int capturedSeat = seat;   // 闭包捕获：不要直接用循环变量
                if (_seatKick[seat] != null) _seatKick[seat].Pressed += () => KickSeat(capturedSeat);
            }

            _readyButton = GetNodeOrNull<Button>("Panel/ReadyButton");
            _startButton = GetNodeOrNull<Button>("Panel/StartButton");
            _addBotButton = GetNodeOrNull<Button>("Panel/AddBotButton");
            _leaveButton = GetNodeOrNull<Button>("Panel/LeaveButton");

            if (_readyButton != null) _readyButton.Pressed += ToggleReady;
            if (_startButton != null) _startButton.Pressed += StartMatch;
            if (_addBotButton != null) _addBotButton.Pressed += OnAddBotPressed;
            if (_leaveButton != null) _leaveButton.Pressed += LeaveRoom;

            _tools = new RoomTools(GetNode<Control>("Panel"), seed => SendRoomAction(new LobbyRequest
            {
                Kind = LobbyRequestKind.SetSeed, RoomSettings = new RoomSettings { Seed = seed },
            }), RefreshActionButtons, SetStatus);
            ApplyTheme();
            BuildDeckDropdowns();

            _session = OnlineClientContext.Take();
            if (_session == null)
            {
                SetStatus("没有活动连接，请先在大厅连接服务端。");
                return;
            }
            _session.OnRoomState += OnRoomState;
            _session.OnLobbyResponse += OnLobbyResponse;
            _session.OnNotice += OnNotice;
            _session.OnDisconnected += OnDisconnected;
            if (_session.CurrentRoom != null) OnRoomState(_session.CurrentRoom);

            // 【掉线重连 · 2026-11-05】重连回来时房间已在 InMatch：本页随即会被切到战场页，
            // 不要在这里多发一条 `SelectDeck`（服务端会以 PhaseMismatch 拒绝，状态栏留一条红字噪声）。
            if (_room?.Phase == RoomPhase.InMatch) return;

            // 进房即**自动提交**当前选中的卡组（上次使用 / 目录第一个）：
            // 否则玩家只"看到"下拉框选中项但服务端还不知道（且点同一个选项不会再触发 item_selected）。
            //
            // **已经有卡组就不重提**：对局结束服务端会自动复用本房间并广播 `Waiting`，本页随即重建，
            // 若此时无条件再提交一次，用的是"新页面的默认选中项"，会悄悄把玩家上一局用的卡组换掉。
            var mineNow = _room?.SeatState(_room.ViewerSeat);
            if (mineNow != null && mineNow.HasDeck) GD.Print("[RoomOl] 我方卡组已在服务端：跳过自动提交");
            else if (IsMyDeckLocked()) GD.Print("[RoomOl] 我已是「已准备」：卡组锁定，跳过自动提交");
            else SubmitMyDeck(_chosenPath[SeatOfMe()]);
        }

        // ==================== 主题 ====================

        /// <summary>
        /// 【2026-10-20 UI 美化】应用统一主题（见 `Script/UI/UITheme.cs`，真源取自卡组编辑界面）。
        /// 只动表现层：改颜色/样式，不碰任何节点名（`Panel/ReadyButton` 被 `LobbyFlowTests` 断言依赖）。
        /// </summary>
        private void ApplyTheme()
        {
            BackdropHelper.ApplyPageBackdrop(this, "res://Assets/Backdrops/scene_08.jpg", 0.24f);
            if (GetNodeOrNull<Panel>("Panel") is Panel panel) UITheme.ApplyPanel(panel);
            // 两个座位各自一块内嵌面板（与单机房间页同款深底 + 灰蓝边框）
            foreach (string path in new[] { "Panel/Seat1Panel", "Panel/Seat2Panel" })
            {
                if (GetNodeOrNull<Panel>(path) is Panel seatPanel) UITheme.ApplyPanel(seatPanel);
            }

            if (_roomLabel != null) UITheme.ApplyTitle(_roomLabel, 26);
            if (_hintLabel != null) UITheme.ApplyBody(_hintLabel);
            if (_statusLabel != null) UITheme.ApplyBody(_statusLabel);
            if (_hostHintLabel != null) UITheme.ApplyBody(_hostHintLabel);
            for (int seat = 1; seat <= 2; seat++)
            {
                if (_seatTitle[seat] != null) UITheme.ApplyBody(_seatTitle[seat]);
                if (_seatStatus[seat] != null) UITheme.ApplyBody(_seatStatus[seat]);
                UITheme.ApplySelect(_seatOption[seat]);
                UITheme.ApplySecondaryButton(_seatKick[seat], shellFeedback: true);
            }

            UITheme.ApplyPrimaryButton(_readyButton, shellFeedback: true);
            UITheme.ApplyPrimaryButton(_startButton, shellFeedback: true);
            UITheme.ApplySecondaryButton(_addBotButton, shellFeedback: true);
            UITheme.ApplyDangerButton(_leaveButton, shellFeedback: true);
        }

        // ==================== 卡组下拉框 ====================

        /// <summary>
        /// 两个座位初始都选上次使用的卡组。已入席的卡组随后按服务端状态恢复。
        /// </summary>
        private void BuildDeckDropdowns()
        {
            var paths = DeckCatalog.ListDeckPaths();
            int selected = DeckSelection.ResolveDefaultIndex(paths);

            _deckPaths.Clear();
            _deckPaths.AddRange(paths);

            for (int seat = 1; seat <= 2; seat++)
            {
                _chosenPath[seat] = paths[selected];
                var option = _seatOption[seat];
                if (option == null) continue;
                int capturedSeat = seat;
                _deckFilters[seat] = new SavedDeckFilters(() => RestoreSelection(capturedSeat));
                _deckFilters[seat].AttachPicker(option, visible: false);
                option.ItemSelected += index => OnDeckSelected(capturedSeat, option.GetItemId((int)index));
                FillDropdown(seat, selected);
            }

            GD.Print($"[RoomOl] 卡组下拉框已就绪：{paths.Count} 个，座位1「{DeckCatalog.DisplayName(_chosenPath[1])}」"
                + $"，座位2「{DeckCatalog.DisplayName(_chosenPath[2])}」");
        }

        private void FillDropdown(int seat, int selected)
        {
            var option = _seatOption[seat];
            if (option == null) return;
            _suppressDeckSignal++;
            _deckFilters[seat].FillPicker(option, _deckPaths, selected);
            _suppressDeckSignal--;
        }

        /// <summary>下拉框选择变化：切卡组 → 立即提交给服务端校验 → 记忆为"上次使用的卡组"。</summary>
        private void OnDeckSelected(int seat, long index)
        {
            if (_suppressDeckSignal > 0) return;
            if (index < 0 || index >= _deckPaths.Count) return;
            if (_room == null) return;

            int me = _room.ViewerSeat;
            bool isMine = seat == me;
            bool isHostControlledBot = IsHostControlledBot(seat);

            if (!isMine && !isHostControlledBot)
            {
                RestoreSelection(seat);
                return;
            }
            if (isMine && IsMyDeckLocked())
            {
                RestoreSelection(seat);
                SetStatus("已准备：卡组已锁定，如需更换请先点「取消准备」。");
                return;
            }

            _chosenPath[seat] = _deckPaths[(int)index];
            GD.Print($"[RoomOl] 座位{seat} 选择卡组：{_chosenPath[seat]}");

            FillDropdown(seat, (int)index);
            bool submitted = isMine ? SubmitMyDeck(_chosenPath[seat]) : SubmitBotDeck(seat);
            if (submitted) DeckSelection.Remember(_chosenPath[seat]);
        }

        /// <summary>把某个下拉框的选中项恢复为"该座位当前已提交的卡组"（非法改动/锁定后回滚）。</summary>
        private void RestoreSelection(int seat)
        {
            var option = _seatOption[seat];
            if (option == null) return;
            int index = WebSafeText.IndexOfIgnoreCaseAscii(_deckPaths, _chosenPath[seat]);
            if (index < 0) return;
            FillDropdown(seat, index);
        }

        private bool IsMyDeckLocked()
        {
            if (_room == null) return false;
            return _room.SeatState(_room.ViewerSeat)?.Ready == true;
        }

        private int SeatOfMe() => _room?.ViewerSeat ?? 1;

        /// <summary>该座位是否"房主可代操作的 BOT"（只有房主能看见/改它的卡组，见 `RoomState.ForViewer`）。</summary>
        private bool IsHostControlledBot(int seat)
        {
            if (_room == null) return false;
            var st = _room.SeatState(seat);
            return st != null && st.IsBot && _room.HostSeat == _room.ViewerSeat;
        }

        /// <summary>找出房内 BOT 的座位（没有返回 0）。</summary>
        private static int BotSeatOf(RoomState state)
        {
            if (state == null) return 0;
            for (int s = 1; s <= 2; s++)
                if (state.SeatState(s)?.IsBot == true) return s;
            return 0;
        }

        // ==================== 提交卡组 ====================

        /// <summary>提交我方卡组给服务端校验。</summary>
        private bool SubmitMyDeck(string path)
        {
            if (IsMyDeckLocked())
            {
                RestoreSelection(_room?.ViewerSeat ?? 1);
                SetStatus("已准备：卡组已锁定，请先取消准备再更换卡组。");
                return false;
            }
            if (_session == null || string.IsNullOrEmpty(path)) { SetStatus("未选择卡组"); return false; }

            var deck = DeckListLoader.Load(path);
            if (deck == null)
            {
                SetStatus($"卡组文件无法读取：{path}");
                return false;
            }
            _session.Send(new LobbyRequest
            {
                Kind = LobbyRequestKind.SelectDeck,
                DeckName = deck.DeckName,
                DeckJson = DeckListLoader.ToJsonText(deck),
            });
            _committedIndex[SeatOfMe()] = WebSafeText.IndexOfIgnoreCaseAscii(_deckPaths, path);
            SetStatus($"已提交卡组「{DeckCatalog.DisplayName(path)}」（{deck.TotalCardCount} 张），等待服务端校验…");
            return true;
        }

        /// <summary>替 BOT 提交卡组（走 BOT 自己那条会话，见 <see cref="OnlineBotSeat.SubmitDeck"/>）。</summary>
        private bool SubmitBotDeck(int botSeat)
        {
            var bot = OnlineBotSeat.Instance;
            if (bot == null || !bot.IsInRoom)
            {
                SetStatus("电脑还没进房间，无法为它选择卡组。");
                RestoreSelection(botSeat);
                return false;
            }
            if (!bot.SubmitDeck(_chosenPath[botSeat], out var error))
            {
                SetStatus($"电脑卡组提交失败：{error}");
                return false;
            }
            _botDeckSubmitted = true;
            SetStatus($"已为电脑提交卡组「{DeckCatalog.DisplayName(_chosenPath[botSeat])}」，等待服务端校验…");
            return true;
        }

        // ==================== 服务端状态 ====================

        public override void _Process(double delta)
        {
            _session?.Poll();

            // 冒烟模式：进房后自动"提交卡组 → 准备 →（房主）开始"，全部走与按钮相同的处理函数
            if (!OnlineClientContext.SmokeMode || _session == null || _room == null) return;
            _smokeTimer += delta;
            if (_smokeTimer < 1.5) return;
            _smokeTimer = 0;

            var mine = _room.SeatState(_room.ViewerSeat);
            if (mine == null) return;

            if (!mine.HasDeck) { GD.Print("[RoomOl][冒烟] 自动提交卡组"); SubmitMyDeck(_chosenPath[_room.ViewerSeat]); return; }
            if (!mine.Ready) { GD.Print("[RoomOl][冒烟] 自动准备"); ToggleReady(); return; }
            if (_room.HostSeat == _room.ViewerSeat && _room.Phase == RoomPhase.Ready)
            {
                GD.Print("[RoomOl][冒烟] 自动开始对局");
                StartMatch();
            }
        }
        private double _smokeTimer;

        private void OnRoomState(RoomState state)
        {
            if (state == null) return;
            if (_room != null && _room.Settings?.Seed != state.Settings?.Seed && state.ViewerSeat != state.HostSeat)
                SetStatus("房主更改了种子，请确认设置后重新准备。");
            _room = state;

            // 开局：切到战场页（由 OnlineArenaEntry 负责挂 ArenaOl 并 attach 本会话）
            if (state.Phase == RoomPhase.InMatch)
            {
                GD.Print("[RoomOl] 对局开始，切换到战场页");
                GameManager.Instance?.GoToStateDeferred(GameManager.GameState.OnlineArena);
                return;
            }
            if (state.Phase == RoomPhase.Closed || state.ViewerSeat == 0)
            {
                SetStatus("房间已关闭，返回大厅");
                OnlineBotSeat.StopIfRunning();     // 房间没了，房主养的电脑也要一起收掉
                GameManager.Instance?.GoToStateDeferred(GameManager.GameState.LobbyOnline);
                return;
            }

            int me = state.ViewerSeat;
            bool isHost = state.HostSeat == me;

            // 下拉框与"服务端已提交的卡组"对齐：对局结束回本页 / 掉线重连回来时，
            // 页面是新实例（`_chosenPath` 已重置为默认），不校准就会"显示 A 卡组、实际在用 B 卡组"。
            SyncSelectionsFromServer(state);

            if (_roomLabel != null)
            {
                _roomLabel.Text = $"{state.RoomName}  ·  房间 {state.RoomId}  ·  座位 {me}{(isHost ? "（房主）" : "")}";
                _roomLabel.TooltipText = _roomLabel.Text;
                _roomLabel.ClipText = true;
                _roomLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            }

            for (int seat = 1; seat <= 2; seat++) RefreshSeat(state, seat);

            RefreshHostHint();

            var mine = state.SeatState(me);
            RefreshActionButtons();
            // 卡组锁定：已准备 → 下拉框不可打开、不能重新提交；取消准备/新一局回到未准备 → 自动解锁
            ApplyMyDeckLock(state, mine?.Ready == true);

            bool lobbyPhase = state.Phase == RoomPhase.Waiting || state.Phase == RoomPhase.Ready;
            bool hasFreeSeat = state.SeatState(1)?.PlayerName == null || state.SeatState(2)?.PlayerName == null;

            // 【加入 BOT】只有房主、房里还有空位、还没开始、且当前没有 BOT 时能点
            if (_addBotButton != null)
            {
                bool show = isHost && lobbyPhase && hasFreeSeat && BotSeatOf(state) == 0;
                _addBotButton.Visible = show;
                _addBotButton.Disabled = OnlineBotSeat.IsActive;
            }

            if (_hintLabel != null)
            {
                _hintLabel.Text = isHost
                    ? "两人都准备后点「开始对局」；对手的卡组内容不可见（电脑除外，可替它选）。"
                    : "双方准备后由房主开始对局；对手的卡组内容不可见。";
            }

            // BOT 一进房就没有卡组 → 房主这边自动给它补一套默认的（房主之后可以随时改）
            AutoDeckForBot(state, me, isHost);

            // 【兜底】服务端已经没有 BOT 座位了，但本进程还挂着那条会话（例如它被踢、或会话自己没收到通知）
            // ⇒ 立刻收掉，避免留一条"在房间里但房主看不到"的僵尸连接。
            if (BotSeatOf(state) == 0 && OnlineBotSeat.IsActive) OnlineBotSeat.StopIfRunning();
        }

        /// <summary>
        /// 把下拉框选中项对齐到"服务端已经接受的卡组"（按显示名匹配 `res://Decks/` 目录）。
        ///
        /// 为什么需要：本页每次切场景都是**新实例**（`_chosenPath` 从目录默认值重新推），
        /// 而服务端座位上的卡组是持久的（对局结束复用房间、掉线重连都会保留）。
        /// 不校准会出现"下拉框显示 A、实际在用 B"这种最容易让人误判的错位。
        /// 匹配不上（玩家自定义卡组名与文件名不同）就保持原选择，不覆盖。
        /// </summary>
        private void SyncSelectionsFromServer(RoomState state)
        {
            for (int seat = 1; seat <= 2; seat++)
            {
                var st = state.SeatState(seat);
                if (st == null || !st.HasDeck || string.IsNullOrEmpty(st.DeckName)) continue;

                int index = IndexOfDisplayName(st.DeckName);
                if (index < 0) continue;

                _chosenPath[seat] = _deckPaths[index];
                if (seat == state.ViewerSeat) _committedIndex[seat] = index;
                if (_seatOption[seat]?.GetSelectedId() != index) FillDropdown(seat, index);
            }
        }

        private int IndexOfDisplayName(string deckName)
        {
            for (int i = 0; i < _deckPaths.Count; i++)
            {
                if (_deckPaths[i] == null) continue;
                if (string.Equals(DeckCatalog.DisplayName(_deckPaths[i]), deckName, System.StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        /// <summary>刷新单个座位面板：标题、卡组下拉框的可见/可用、状态文字、踢人按钮。</summary>
        private void RefreshSeat(RoomState state, int seat)
        {
            var st = state.SeatState(seat);
            int me = state.ViewerSeat;
            bool isMine = seat == me;
            bool isBot = st?.IsBot == true;
            bool hostControlledBot = isBot && state.HostSeat == me;
            bool occupied = st != null && !string.IsNullOrEmpty(st.PlayerName);

            if (_seatTitle[seat] != null)
            {
                string who = !occupied ? "空位" : st.DisplayName;
                if (occupied && isMine) who += "（我）";
                else if (occupied && isBot) who += "（电脑）";
                else if (occupied && seat == state.HostSeat) who += "（房主）";
                _seatTitle[seat].Text = $"座位 {seat}：{who}";
                _seatTitle[seat].AddThemeColorOverride("font_color", isMine ? UITheme.Gold : UITheme.Text);
            }

            // 卡组下拉框：只有"我能改的座位"才显示 —— 我自己的座位、以及房主眼里的 BOT 座位。
            // 对手（真人）**没有下拉框**，这正是"和玩家对战不能看到对手选择的卡组"的落地处；
            // 它的状态文字会顶到下拉框的位置（否则面板中间空一大块，和单机房间页并排看很怪）。
            bool canEditDeck = occupied && (isMine || hostControlledBot);
            if (_seatOption[seat] != null)
            {
                _deckFilters[seat].SetPickerVisible(canEditDeck);
                bool locked = st?.Ready == true || (state.Phase != RoomPhase.Waiting && state.Phase != RoomPhase.Ready);
                _seatOption[seat].Disabled = locked;
                _deckFilters[seat].SetLocked(locked, locked
                    ? "已准备：卡组已锁定，取消准备后可更换"
                    : (hostControlledBot ? "为电脑选择卡组（选中即提交）" : "选择要使用的卡组（选中即提交给服务端校验）"));
            }
            if (_seatStatus[seat] != null)
                _seatStatus[seat].Position = new Vector2(16, canEditDeck ? 128 : 56);

            if (_seatStatus[seat] != null)
            {
                _seatStatus[seat].Text = SeatStatusText(state, st, isMine, hostControlledBot);
                Color col = UITheme.Text;
                if (!occupied) col = UITheme.Disabled;
                else if (st != null && !st.DeckValid && (isMine || hostControlledBot)) col = UITheme.Danger;
                _seatStatus[seat].AddThemeColorOverride("font_color", col);
            }

            if (_seatKick[seat] != null)
            {
                _seatKick[seat].Visible = state.HostSeat == me && !isMine && occupied
                                          && state.Phase != RoomPhase.InMatch;
            }
        }

        /// <summary>
        /// 座位状态文字。**可见性完全跟随服务端下发的字段**（`RoomState.ForViewer` 已经裁过）：
        ///   · 我方 / 房主眼里的 BOT：看得到卡组名、张数、校验结论；
        ///   · 真人对手：只有 `DeckValid`（"违规/已就绪"这一状态），卡组名永远是 null。
        /// </summary>
        private static string SeatStatusText(RoomState state, RoomSeatState st, bool isMine, bool hostControlledBot)
        {
            if (st == null || string.IsNullOrEmpty(st.PlayerName)) return "空位";
            if (!st.Connected && !st.IsBot) return "已离线（等待重连）";

            string ready = st.Ready ? "已准备" : "未准备";
            if (st.IsBot && hostControlledBot)
            {
                // 房主看 BOT：卡组名/张数/违规原因都在（ForViewer 对房主放开）
                if (!st.HasDeck) return $"电脑 · {ready}　卡组：未提交";
                string text = st.DeckValid
                    ? $"电脑 · {ready}　卡组：{st.DeckName}（{st.DeckCardCount} 张）校验通过"
                    : $"电脑 · {ready}　卡组违规：{st.DeckError}";
                return text;
            }
            if (isMine)
            {
                if (!st.HasDeck) return $"{ready}　我的卡组：未提交";
                string text = st.DeckValid
                    ? $"{ready}　我的卡组：{st.DeckName}（{st.DeckCardCount} 张）校验通过"
                    : $"{ready}　我的卡组违规：{st.DeckError}";
                if (st.Ready) text += "　🔒 已锁定";
                return text;
            }
            // 真人对手：卡组内容一律不可见（D7），只说"就绪了没有"
            return st.DeckValid
                ? $"{ready}　对手卡组已就绪（内容不可见）"
                : $"{ready}　对手卡组未就绪";
        }

        /// <summary>按服务端状态同步**我方**卡组下拉框的锁定态（准备 → 禁用且不可展开；取消准备 → 恢复可换）。</summary>
        private void ApplyMyDeckLock(RoomState state, bool locked)
        {
            int me = state.ViewerSeat;
            if (_seatOption[me] == null) return;
            _seatOption[me].Disabled = locked;
            _deckFilters[me].SetLocked(locked);
            if (locked && _committedIndex[me] >= 0 && _committedIndex[me] < _deckPaths.Count)
            {
                if (_seatOption[me].GetSelectedId() != _committedIndex[me])
                    FillDropdown(me, _committedIndex[me]);
                _chosenPath[me] = _deckPaths[_committedIndex[me]];
            }
        }

        /// <summary>BOT 座位空着卡组时，房主自动补一套（用下拉框当前选的那份）。</summary>
        private void AutoDeckForBot(RoomState state, int me, bool isHost)
        {
            int botSeat = BotSeatOf(state);
            if (botSeat == 0)
            {
                _botDeckSubmitted = false;   // BOT 走了：下次再进来允许重新补卡组
                return;
            }
            if (!isHost) return;

            var st = state.SeatState(botSeat);
            if (st != null && st.HasDeck) return;
            if (_botDeckSubmitted) return;
            if (OnlineBotSeat.Instance == null || !OnlineBotSeat.Instance.IsInRoom) return;
            if (state.Phase != RoomPhase.Waiting && state.Phase != RoomPhase.Ready) return;

            // 下拉框选中项跟着 BOT 座位当前的选择走（玩家可能已经换过）
            int index = WebSafeText.IndexOfIgnoreCaseAscii(_deckPaths, _chosenPath[botSeat]);
            if (index >= 0 && _seatOption[botSeat]?.GetSelectedId() != index) FillDropdown(botSeat, index);
            SubmitBotDeck(botSeat);
        }

        /// <summary>
        /// 【建立主机·增量 D】刷新"本机地址"提示：只有**本进程托管了内嵌服务端**时才显示，
        /// 并把对手要填的「局域网 IPv4:端口」与防火墙提醒写清楚。
        /// 纯只读展示，不参与任何规则判定（红线：表现层只读）。
        /// </summary>
        private void RefreshHostHint()
        {
            if (_hostHintLabel == null) return;
            if (!LocalHostServer.IsRunning)
            {
                _hostHintLabel.Visible = false;
                return;
            }
            ushort port = LocalHostServer.Port;
            _hostHintLabel.Visible = true;
            _hostHintLabel.Text = $"本机已建立主机：请让对手在「联机对战」里连接 {LocalHostServer.AddressHint(port)}\n"
                + $"（若对手连不上：本机 Windows 防火墙需放行 TCP {port} 入站）";
        }

        private void OnLobbyResponse(LobbyResponse res)
        {
            if (res == null) return;
            if (_actionRequestId != null && res.RequestId == _actionRequestId)
            {
                _actionRequestId = null;
                if (res.Ok && res.RoomState != null) OnRoomState(res.RoomState);
                else RefreshActionButtons();
                if (res.Ok && _pendingAction == LobbyRequestKind.StartMatch)
                    SetStatus("正在装配对局…");
                else if (res.Ok && _pendingAction == LobbyRequestKind.SetSeed)
                    SetStatus("种子设置已更新，请确认后重新准备。");
                else if (res.Ok)
                    SetStatus(_room?.SeatState(_room.ViewerSeat)?.Ready == true ? "已准备" : "已取消准备");
                else SetStatus($"请求失败（{res.ErrorCode}）：{res.ErrorText}");
                return;
            }
            if (_actionRequestId != null) return;
            SetStatus(res.Ok ? "请求已受理" : $"请求失败（{res.ErrorCode}）：{res.ErrorText}");
        }

        // ==================== 按钮 ====================

        /// <summary>服务端主动通知（被踢、房间关闭等）。</summary>
        private void OnNotice(ServerNotice notice)
        {
            SetStatus($"服务端通知：{notice?.Text}");
            if (notice != null && notice.Code == LobbyErrorCode.Disconnected)
            {
                OnlineBotSeat.StopIfRunning();
                GameManager.Instance?.GoToStateDeferred(GameManager.GameState.LobbyOnline);
            }
        }

        /// <summary>【H3】与服务端断开：释放会话并回大厅（大厅页会提示"请点连接重连"）。</summary>
        private void OnDisconnected()
        {
            GD.PrintErr("[RoomOl] 与服务端断开连接，返回大厅");
            OnlineBotSeat.StopIfRunning();        // 主机都没了，本机的电脑没有留着的意义
            OnlineClientContext.Disconnect();
            GameManager.Instance?.GoToStateDeferred(GameManager.GameState.LobbyOnline);
        }

        private void ToggleReady()
        {
            if (_room == null || _readyButton?.Disabled == true) return;
            bool now = _room.SeatState(_room.ViewerSeat)?.Ready == true;
            SendRoomAction(new LobbyRequest { Kind = LobbyRequestKind.SetReady, Ready = !now });
        }

        private void StartMatch()
        {
            if (_room == null || _room.HostSeat != _room.ViewerSeat || _room.Phase != RoomPhase.Ready || _tools.Editing) return;
            SendRoomAction(new LobbyRequest { Kind = LobbyRequestKind.StartMatch });
        }

        private void SendRoomAction(LobbyRequest request)
        {
            if (_session?.IsConnected != true || _actionRequestId != null) return;
            _pendingAction = request.Kind;
            _actionRequestId = _session.Send(request);
            RefreshActionButtons();
        }

        private void RefreshActionButtons()
        {
            if (_room == null) return;
            bool busy = _actionRequestId != null;
            _tools.Update(_room.Settings?.Seed, !busy && (_room.Phase is RoomPhase.Waiting or RoomPhase.Ready),
                _room.ViewerSeat == _room.HostSeat);
            bool starting = _room.Phase == RoomPhase.Starting;
            bool ready = _room.SeatState(_room.ViewerSeat)?.Ready == true;
            if (_readyButton != null)
            {
                _readyButton.Disabled = busy || starting || _tools.Editing;
                _readyButton.Text = busy && _pendingAction == LobbyRequestKind.SetReady
                    ? "提交中…" : ready ? "取消准备" : "准备";
            }
            if (_startButton != null)
            {
                _startButton.Visible = _room.HostSeat == _room.ViewerSeat;
                _startButton.Disabled = busy || _tools.Editing || _room.Phase != RoomPhase.Ready;
                _startButton.Text = starting || (busy && _pendingAction == LobbyRequestKind.StartMatch)
                    ? "开局中…" : "开始对局";
            }
        }

        /// <summary>
        /// 踢出某座位（房主）。
        ///
        /// **不在这里提前收 BOT 会话**：服务端 `HandleKick` 会先给被踢会话发 `Disconnected` 通知，
        /// `OnlineBotSeat.OnNotice` 收到后自己释放。若这里先 Dispose，服务端再处理 `Kick` 时
        /// 目标座位已经空了，会回一条 `InvalidSeat` 的失败应答（状态栏白闪一条红字）。
        /// 万一通知没到（理论上不会），`OnRoomState` 里"BOT 座位没了但本机还挂着 BOT"的兜底会补上。
        /// </summary>
        private void KickSeat(int seat)
        {
            if (_session == null || _room == null) return;
            if (_room.HostSeat != _room.ViewerSeat) return;
            _session.Send(new LobbyRequest { Kind = LobbyRequestKind.Kick, TargetSeat = seat });
            SetStatus($"已请求踢出座位 {seat}");
        }

        /// <summary>
        /// 「加入 BOT」：房主进程里多养一条真实客户端会话，让它以 `JoinAsBot` 加入本房。
        ///
        /// 连的地址就是**房主自己连的地址**（`OnlineClientContext.LastHost/LastPort`）——
        /// 房主可能是连远程服务器，也可能是连本机「建立主机」开出来的服务端，两种都成立。
        /// </summary>
        private void OnAddBotPressed()
        {
            if (_room == null) return;
            if (_room.HostSeat != _room.ViewerSeat) { SetStatus("只有房主可以加入电脑。"); return; }
            if (OnlineBotSeat.IsActive) { SetStatus("房间里已经有一台电脑了。"); return; }

            string host = OnlineClientContext.LastHost;
            ushort port = OnlineClientContext.LastPort;
            if (!OnlineBotSeat.Start(host, port, _room.RoomId, null, OnBotFailed, out var error))
            {
                SetStatus($"无法加入电脑：{error}");
                return;
            }
            _botDeckSubmitted = false;
            SetStatus("正在把电脑加进房间…");
        }

        /// <summary>BOT 异步失败（连不上 / 房间已满）：只提示，不改房主自己的房间状态。</summary>
        private void OnBotFailed(string reason)
        {
            _botDeckSubmitted = false;
            SetStatus($"电脑加入失败：{reason}");
            if (GodotObject.IsInstanceValid(this) && _room != null) OnRoomState(_room);   // 让「加入 BOT」重新亮起来
        }

        private void LeaveRoom()
        {
            if (_session == null) return;
            // 顺序：先收掉本机的电脑（服务端清它的座位），再自己离开。
            // 反过来的话房主先走 ⇒ 服务端会把房主身份转给…不，`TransferHostIfNeeded` 跳过 BOT，
            // 于是房间当场解散、BOT 那条会话变成孤儿连接。
            OnlineBotSeat.StopIfRunning();
            _session.Send(new LobbyRequest { Kind = LobbyRequestKind.LeaveRoom });
            GameManager.Instance?.GoToStateDeferred(GameManager.GameState.LobbyOnline);
        }

        public override void _ExitTree()
        {
            if (_session != null)
            {
                _session.OnRoomState -= OnRoomState;
                _session.OnLobbyResponse -= OnLobbyResponse;
                // M6：`OnNotice` 原先只订阅不反订阅 —— 房间页切走后回调仍指向已释放节点
                // （访问已释放 Label 报错），且其内部的"回大厅"逻辑会把当前页（可能是战场页）强行切走。
                _session.OnNotice -= OnNotice;
                _session.OnDisconnected -= OnDisconnected;
            }
            // 注意：**不要**在这里停 BOT —— 开局会切到战场页，此刻房间页离树而 BOT 必须继续打。
            // BOT 的释放点只有三个：离开房间 / 房间关闭 / 与服务器断开。
            base._ExitTree();
        }

        private void SetStatus(string text)
        {
            if (_statusLabel != null) _statusLabel.Text = text;
            GD.Print($"[RoomOl] {text}");
        }
    }
}
