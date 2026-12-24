using System.Collections.Generic;

namespace Script.Net.Lobby
{
    /// <summary>房主设置的开局参数，双方可见。</summary>
    public class RoomSettings
    {
        /// <summary>初始地区数量（服务端建局时使用；默认 3，与现有 `SetupInitialAreas(3)` 一致）。</summary>
        public int InitialAreaCount = 3;
        /// <summary>仅存手动指定的种子，null 表示开局时随机生成，不把随机结果写回房间。</summary>
        public int? Seed;

        internal RoomSettings Copy() => new() { InitialAreaCount = InitialAreaCount, Seed = Seed };
    }

    /// <summary>一个座位的状态（服务端权威）。</summary>
    public class RoomSeatState
    {
        /// <summary>座位号（1 或 2；对局内即 `playerId`）。</summary>
        public int Seat;

        /// <summary>
        /// 玩家昵称 —— **只下发主体**（`#后缀` 不进入任何下行报文）。
        /// 后缀是服务端的重连身份凭据：客户端拿到它既没用，还会在界面上被玩家看到（需求：游戏内不显示）。
        /// </summary>
        public string PlayerName;

        /// <summary>房间内显示名：`昵称#座位`（D9：允许重名，靠座位号区分）。</summary>
        public string DisplayName;

        /// <summary>是否已准备（服务端校验卡组通过后才为 true）。</summary>
        public bool Ready;

        /// <summary>该座位的连接是否仍然在线（掉线后为 false）。</summary>
        public bool Connected;

        /// <summary>
        /// 【加入 BOT · 2026-11-09】该座位是**房主拉进来的电脑**。
        /// 客户端据此显示「BOT」标记、把该座位的卡组下拉框交给房主操作，并在它被踢/离开后收起。
        /// </summary>
        public bool IsBot;

        // ---- 卡组信息：按 D7，**对手座位这些字段一律不可见** ----
        /// <summary>是否已提交卡组（仅本人可见）。</summary>
        public bool HasDeck;
        /// <summary>卡组名（仅本人可见）。</summary>
        public string DeckName;
        /// <summary>卡组卡牌数（仅本人可见）。</summary>
        public int DeckCardCount;
        /// <summary>卡组校验是否通过（**对双方可见**：对手只看到"违规"这一状态，看不到原因）。</summary>
        public bool DeckValid;
        /// <summary>卡组违规原因（**仅本人可见**，可能含卡牌信息）。</summary>
        public string DeckError;


    }

    /// <summary>对局结果摘要（仅 `Finished` 阶段）。</summary>
    public class MatchSummary
    {
        /// <summary>获胜座位（1/2；0 表示无胜者，如服务端中止）。</summary>
        public int WinnerSeat;
        /// <summary>结果原因文案（如"对手掉线判负""占领地区达到阈值"）。</summary>
        public string Reason;
    }

    /// <summary>
    /// 【大厅/房间 · 批次 1】房间状态（服务端权威；信封类型 `room_state`，**全量推送**）。
    ///
    /// 为什么全量推送而不是增量事件：与"快照即真相"一致、客户端无增量一致性负担、重发天然幂等。
    ///
    /// 信息可见性（D7）：房间状态**必须按查看者裁剪**后再下发，见 <see cref="ForViewer"/>——
    /// 对手的卡组名/张数/违规原因一律不下发（不是"客户端不显示"）。
    /// </summary>
    public class RoomState
    {
        public string RoomId;
        public string RoomName;
        public RoomPhase Phase;
        /// <summary>房主座位（建房者为 seat1；房主离开则转移）。</summary>
        public int HostSeat;
        public RoomSettings Settings = new RoomSettings();
        /// <summary>两个座位（seat1、seat2；空座位也会出现，`PlayerName` 为空）。</summary>
        public List<RoomSeatState> Slots = new List<RoomSeatState>();
        /// <summary>对局结果（仅 `Finished`）。</summary>
        public MatchSummary MatchSummary;
        /// <summary>本状态是为哪个座位裁剪的（客户端据此判断"哪个是我"）。</summary>
        public int ViewerSeat;

        /// <summary>取某座位。</summary>
        public RoomSeatState SeatState(int seat)
        {
            foreach (var s in Slots) if (s != null && s.Seat == seat) return s;
            return null;
        }

        /// <summary>
        /// 按查看者裁剪（服务端下发前调用）：**对手座位的卡组信息不可见**（D7）。
        /// 保留可见的：座位号、昵称、显示名、准备状态、在线状态、是否违规（仅状态不含原因）、重开请求。
        ///
        /// 【加入 BOT · 2026-11-09】唯一例外：**房主可以看见 BOT 座位的完整卡组**——
        /// BOT 不会自己翻卡组，房主要能看到"它现在用的是哪套、校验过没过"并替它换。
        /// 这个例外只对「房主 + 该座位确实是 BOT」开，真人对手一丝卡组信息都不会多拿
        /// （所以 `s.IsBot` 不能由客户端自称：它由 `LobbyRequest.JoinAsBot` 在入座时打标）。
        /// </summary>
        public RoomState ForViewer(int viewerSeat)
        {
            var copy = new RoomState
            {
                RoomId = RoomId,
                RoomName = RoomName,
                Phase = Phase,
                HostSeat = HostSeat,
                ViewerSeat = viewerSeat,
                Settings = Settings?.Copy(),
                MatchSummary = MatchSummary == null ? null : new MatchSummary { WinnerSeat = MatchSummary.WinnerSeat, Reason = MatchSummary.Reason },
                Slots = new List<RoomSeatState>(),
            };
            foreach (var s in Slots ?? new List<RoomSeatState>())
            {
                if (s == null) continue;
                bool isSelf = s.Seat == viewerSeat;
                // 房主看 BOT 座位 ＝ 看自己的代理：卡组名/张数/违规原因全部可见
                bool isHostViewingBot = s.IsBot && HostSeat == viewerSeat;
                bool deckVisible = isSelf || isHostViewingBot;
                copy.Slots.Add(new RoomSeatState
                {
                    Seat = s.Seat,
                    PlayerName = s.PlayerName,
                    DisplayName = s.DisplayName,
                    Ready = s.Ready,
                    Connected = s.Connected,
                    IsBot = s.IsBot,
                    // 卡组：本人（或房主看 BOT）可见全部；对手只保留"是否违规"这一状态
                    HasDeck = deckVisible && s.HasDeck,
                    DeckName = deckVisible ? s.DeckName : null,
                    DeckCardCount = deckVisible ? s.DeckCardCount : 0,
                    DeckValid = s.DeckValid,
                    DeckError = deckVisible ? s.DeckError : null,
                });
            }
            return copy;
        }

        /// <summary>
        /// 构造显示名（D9）。
        /// 【掉线重连 · 2026-11-05】格式由 `昵称#座位` 改为 `昵称（座位N）`：
        /// `#` 现在被昵称后缀（`player#1248`）占用，再用 `#座位` 会让玩家把座位号误当成后缀。
        /// 昵称本身只取**主体**（后缀不进入任何显示名）。
        /// </summary>
        public static string MakeDisplayName(string playerName, int seat)
            => Script.IO.WebSafeText.IsNullOrWhiteSpaceAscii(playerName)
                ? $"空位（座位{seat}）"
                : $"{Nickname.DisplayOf(playerName)}（座位{seat}）";
    }
}
