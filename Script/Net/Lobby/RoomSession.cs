using System;
using System.Collections.Generic;
using Script.IO;

namespace Script.Net.Lobby
{
    /// <summary>房间内的一个座位（纯数据；`Connected` 由 `LobbyServer` 结合会话目录填充）。</summary>
    public class RoomSeat
    {
        public int Seat;
        public string SessionId;
        public string PlayerName;

        /// <summary>
        /// 【账号 · 2026-11-13】该座位属于哪个账号（服务端生成的 `a-xxxxxxxxxxxx`；旧客户端/无账号模式为空）。
        ///
        /// 这是**掉线重连的唯一身份判据**：`PlayerName` 只是展示名（默认等于账号名，玩家可改），
        /// 拿它当凭据会导致"改个名就能顶掉别人座位"。旧客户端（不发送账号凭据）仍回退到昵称比较。
        /// </summary>
        public string AccountId;

        /// <summary>
        /// 【掉线重连 · 2026-11-05】**座位保留中**：原玩家在对局中掉线，座位继续占用，
        /// 等待其以「完整昵称完全一致」的新会话重连。
        ///
        /// 为什么必须与 `SessionId` 分开：保留期间没有会话可发消息（`SessionId` 为空），
        /// 但座位**不能算空位** —— 否则陌生人会顶替掉原玩家的位置，原玩家回来就再也进不去了。
        /// 未开局阶段掉线**不保留**（直接清座，见 `LobbyServer.LeaveRoomInternal`）。
        /// </summary>
        public bool Reserved;

        /// <summary>进入保留状态的时刻（诊断/日志用；判定仍走对局内的行动权计时）。</summary>
        public long ReservedAtTick;

        /// <summary>是否已准备（服务端校验卡组通过后才为 true）。</summary>
        public bool Ready;

        /// <summary>
        /// 【加入 BOT · 2026-11-09】**该座位是房主拉进来的电脑**（不是真人）。
        ///
        /// 由 `LobbyRequest.JoinAsBot` 在入座那一刻打标（服务端权威，客户端只读）。
        /// 它与「另一端真有连接」并不冲突：BOT 也是房主进程里的一条真实 `ClientSession`，
        /// 走的是与真人**完全相同**的协议与裁决链路（单机模式同款：内嵌/远端服务端 + 真实客户端）。
        ///
        /// 只影响三件事，别拿它当"这条会话可以少校验"的借口：
        ///   · **房间解散**：只剩 BOT 时房间要散（<see cref="HumanCount"/> == 0）——BOT 不算"有人还在这儿"；
        ///   · **卡组可见性**：房主可以看见并替 BOT 选卡组（`RoomState.ForViewer`）；
        ///   · **房主转移**：房主走了不能把房主身份甩给 BOT（否则房间归一个没人操作的座位）。
        /// </summary>
        public bool IsBot;

        // ---- 卡组（仅本人可见，D7）----
        public DeckList Deck;
        public string DeckName;
        public int DeckCardCount;
        public bool DeckValid;
        public string DeckError;

        /// <summary>座位是否被占用（**含掉线保留**）。空位判定一律用它，不要直接看 `SessionId`。</summary>
        public bool Occupied => !string.IsNullOrEmpty(SessionId) || Reserved;

        /// <summary>该座位当前是否有在线会话。</summary>
        public bool Online => !string.IsNullOrEmpty(SessionId);
    }

    /// <summary>
    /// 【大厅/房间 · 增量 A】房间：状态机 + 数据（服务端权威）。
    ///
    /// 阶段迁移（与设计方案 §六 一致）：
    ///   Waiting ⇄ Ready（两人在座且都准备 → Ready；有人取消准备/离座 → Waiting）
    ///   Ready → Starting（房主开始，服务端复检卡组）→ InMatch → Finished
    ///   Finished →（结果展示 MatchResultDisplaySeconds 秒）→ Waiting（服务端自动复用原房间，无需玩家操作）
    ///   任意阶段 → Closed（空房/超时/踢空/服务端停止）
    ///
    /// 本类**不含协议与广播**（那是 `LobbyServer` 的职责），也不含对局规则（那是 `IRoomMatchHost`）。
    /// </summary>
    public class RoomSession
    {
        public string RoomId;
        public string RoomName;
        public RoomPhase Phase = RoomPhase.Waiting;
        public int HostSeat = 1;
        public RoomSettings Settings = new RoomSettings();

        /// <summary>两个固定座位（索引与座位号一致：Seats[1]、Seats[2]）。</summary>
        public readonly RoomSeat[] Seats = { null, new RoomSeat { Seat = 1 }, new RoomSeat { Seat = 2 } };

        /// <summary>当前对局宿主（`InMatch`/`Finished` 期间非空）。</summary>
        public IRoomMatchHost Match;

        /// <summary>对局结果（仅 `Finished`）。</summary>
        public MatchSummary Summary;

        public long CreatedAtTick;
        public long LastActiveTick;
        public long FinishedAtTick;
        /// <summary>进入 `Starting` 的时刻（H1 兜底：`LobbyServer.Tick` 用它检测"卡在 Starting"的房间并回退）。</summary>
        public long StartingAtTick;

        public RoomSeat Seat(int seat) => (seat == 1 || seat == 2) ? Seats[seat] : null;

        /// <summary>取某会话所在座位（不在本房返回 null）。</summary>
        public RoomSeat SeatOfSession(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId)) return null;
            for (int s = 1; s <= 2; s++)
                if (Seats[s].SessionId == sessionId) return Seats[s];
            return null;
        }

        /// <summary>
        /// 在座人数（含掉线但未清理的座位、含 BOT）。
        /// **判断"能不能开局/是不是满员"用它**；判断"房间该不该解散"要用 <see cref="HumanCount"/>。
        /// </summary>
        public int OccupiedCount
        {
            get
            {
                int n = 0;
                for (int s = 1; s <= 2; s++) if (Seats[s].Occupied) n++;
                return n;
            }
        }

        /// <summary>
        /// 【加入 BOT】在座**真人**数（排除 <see cref="RoomSeat.IsBot"/>）。
        ///
        /// 房间的存在意义是"有真人在等/在打"，BOT 只是房主叫来凑数的 ⇒ **只剩 BOT 的房间必须解散**：
        /// 否则房主退出后房间会以"1 人（BOT）/ Waiting"的形态长期挂在大厅列表里，
        /// 陌生人点「加入」会坐到一个没人操作的座位上，永远等不到开局。
        /// </summary>
        public int HumanCount
        {
            get
            {
                int n = 0;
                for (int s = 1; s <= 2; s++)
                {
                    var seat = Seats[s];
                    if (seat.Occupied && !seat.IsBot) n++;
                }
                return n;
            }
        }

        /// <summary>是否两人都在座且都准备（→ 阶段应为 Ready）。</summary>
        public bool BothReady => Seats[1].Occupied && Seats[2].Occupied && Seats[1].Ready && Seats[2].Ready;

        /// <summary>是否处于"可自由改座位/准备/卡组"的阶段。</summary>
        public bool IsLobbyPhase => Phase == RoomPhase.Waiting || Phase == RoomPhase.Ready;

        /// <summary>取一个空座位号（无空位返回 0）。</summary>
        public int FreeSeat()
        {
            for (int s = 1; s <= 2; s++) if (!Seats[s].Occupied) return s;
            return 0;
        }

        /// <summary>按当前座位/准备情况刷新 `Waiting`/`Ready`（仅在这两个阶段间切换）。</summary>
        public void RefreshLobbyPhase()
        {
            if (!IsLobbyPhase) return;
            Phase = BothReady ? RoomPhase.Ready : RoomPhase.Waiting;
        }

        /// <summary>清空某座位（离座/被踢/未开局掉线）。**对局中的掉线不走这里**（走 `ReserveSeat`）。</summary>
        public void ClearSeat(int seat)
        {
            var s = Seat(seat);
            if (s == null) return;
            s.SessionId = null;
            s.PlayerName = null;
            s.Reserved = false;
            s.ReservedAtTick = 0;
            s.Ready = false;
            s.IsBot = false;          // 座位一空，BOT 标记必须跟着清（否则空位会被当成"房主的电脑"）
            s.Deck = null;
            s.DeckName = null;
            s.DeckCardCount = 0;
            s.DeckValid = false;
            s.DeckError = null;
        }

        /// <summary>
        /// 【掉线重连 · 2026-11-05】把座位转为「保留」：解绑会话、保留昵称与卡组，等原玩家重连。
        /// 只用于**对局中**掉线（未开局掉线直接 `ClearSeat`，因为那时重连没有意义、还会把房间卡死）。
        /// 保留期间 `Ready` 置 false（人不在，谈不上准备），卡组保留（重连后不必重选）。
        /// </summary>
        public void ReserveSeat(int seat, long nowTick)
        {
            var s = Seat(seat);
            if (s == null) return;
            s.SessionId = null;
            s.Reserved = true;
            s.ReservedAtTick = nowTick;
            s.Ready = false;
        }

        /// <summary>【掉线重连】按「完整昵称完全一致」找**已保留**的座位（未找到返回 null）。</summary>
        public RoomSeat FindReservedSeatByName(string playerName)
        {
            if (string.IsNullOrEmpty(playerName)) return null;
            for (int s = 1; s <= 2; s++)
            {
                var seat = Seats[s];
                if (seat.Reserved && Nickname.SameIdentity(seat.PlayerName, playerName)) return seat;
            }
            return null;
        }

        /// <summary>【掉线重连】按「完整昵称完全一致」找**任意**座位（含在线；用于"该昵称已在房间里"的判定）。</summary>
        public RoomSeat FindSeatByName(string playerName)
        {
            if (string.IsNullOrEmpty(playerName)) return null;
            for (int s = 1; s <= 2; s++)
            {
                var seat = Seats[s];
                if (seat.Occupied && Nickname.SameIdentity(seat.PlayerName, playerName)) return seat;
            }
            return null;
        }

        /// <summary>
        /// 【账号 · 2026-11-13】按**账号**找座位（含保留中的）。
        ///
        /// 为什么重连判据从"昵称"换成"账号"：昵称现在是玩家**可以随手改的展示名**
        /// （默认等于账号名，也可以改成别的），拿它当身份凭据等于"改个名就能顶掉别人的座位"，
        /// 而且重名时根本无法区分。账号 id 由服务端生成、玩家改不了，才是真正的身份。
        ///
        /// 只匹配 `AccountId` 非空的座位：没账号的旧客户端走回 `FindReservedSeatByName`。
        /// </summary>
        public RoomSeat FindSeatByAccount(string accountId)
        {
            if (string.IsNullOrEmpty(accountId)) return null;
            for (int s = 1; s <= 2; s++)
            {
                var seat = Seats[s];
                if (seat.Occupied && string.Equals(seat.AccountId, accountId, System.StringComparison.Ordinal))
                    return seat;
            }
            return null;
        }

        /// <summary>【账号】按账号找**保留中**的座位（重连的第一判据）。</summary>
        public RoomSeat FindReservedSeatByAccount(string accountId)
        {
            if (string.IsNullOrEmpty(accountId)) return null;
            for (int s = 1; s <= 2; s++)
            {
                var seat = Seats[s];
                if (seat.Reserved && string.Equals(seat.AccountId, accountId, System.StringComparison.Ordinal))
                    return seat;
            }
            return null;
        }

        /// <summary>
        /// 房主转移：把房主给另一个在座座位（无人在座返回 false）。
        /// 【加入 BOT】**只转给真人**：房主离开时若把房主甩给 BOT，房间就归一个没人操作的座位，
        /// 「开始对局」永远点不了（BOT 不会点），房间只能等超时销毁。
        /// </summary>
        public bool TransferHostIfNeeded()
        {
            if (Seat(HostSeat)?.Occupied == true) return false;
            for (int s = 1; s <= 2; s++)
                if (Seats[s].Occupied && !Seats[s].IsBot) { HostSeat = s; return true; }
            return false;
        }

        /// <summary>构造发给某查看者的房间状态（服务端权威 → 由 `ServerHost.SendRoomState` 再裁剪）。</summary>
        public RoomState ToState(Func<string, bool> isConnected)
        {
            var state = new RoomState
            {
                RoomId = RoomId,
                RoomName = RoomName,
                Phase = Phase,
                HostSeat = HostSeat,
                Settings = new RoomSettings { InitialAreaCount = Settings.InitialAreaCount },
                MatchSummary = Summary == null ? null : new MatchSummary { WinnerSeat = Summary.WinnerSeat, Reason = Summary.Reason },
                Slots = new List<RoomSeatState>(),
            };
            for (int s = 1; s <= 2; s++)
            {
                var seat = Seats[s];
                state.Slots.Add(new RoomSeatState
                {
                    Seat = s,
                    // 下发给客户端的一律是**主体**（`#后缀` 不下行，玩家在游戏内看不到它）。
                    // 空座位必须保持 null（而不是空串）——客户端多处用 `PlayerName == null` 判"空位"。
                    PlayerName = string.IsNullOrEmpty(seat.PlayerName) ? null : Nickname.DisplayOf(seat.PlayerName),
                    DisplayName = RoomState.MakeDisplayName(seat.PlayerName, s),
                    // 保留座位（掉线等待重连）同样算"在座"，但 Connected=false → 房间页显示「已离线」
                    Connected = seat.Online && (isConnected == null || isConnected(seat.SessionId)),
                    Ready = seat.Ready,
                    IsBot = seat.IsBot,
                    HasDeck = seat.Deck != null,
                    DeckName = seat.DeckName,
                    DeckCardCount = seat.DeckCardCount,
                    DeckValid = seat.DeckValid,
                    DeckError = seat.DeckError,
                });
            }
            return state;
        }

        /// <summary>大厅列表摘要。</summary>
        public RoomBrief ToBrief()
        {
            var host = Seat(HostSeat);
            return new RoomBrief
            {
                RoomId = RoomId,
                RoomName = RoomName,
                Phase = Phase,
                PlayerCount = OccupiedCount,
                MaxPlayers = 2,
                HostDisplayName = RoomState.MakeDisplayName(host?.PlayerName, HostSeat),
            };
        }
    }
}
