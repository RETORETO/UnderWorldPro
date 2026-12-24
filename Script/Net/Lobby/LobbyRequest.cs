namespace Script.Net.Lobby
{
    /// <summary>
    /// 【大厅/房间 · 批次 1】客户端 → 服务端的大厅/房间请求（信封类型 `lobby_req`）。
    ///
    /// 纪律：
    ///  - 本类为**纯数据**（无 Godot 依赖），字段为 public（`LobbySerializer` 用 IncludeFields 序列化）；
    ///  - 一切请求都只是"请求"：服务端权威校验后才改状态，客户端不得自行判定房主/准备/开局；
    ///  - `RequestId` 由客户端生成并在应答中回显，服务端据此做相关性匹配与**幂等去重**。
    /// </summary>
    public class LobbyRequest
    {
        /// <summary>请求唯一标识（客户端生成；服务端回显 + 幂等去重键）。</summary>
        public string RequestId;

        /// <summary>请求种类。</summary>
        public LobbyRequestKind Kind;

        /// <summary>客户端协议版本（仅 `Hello` 有意义；服务端比对 `LobbyProtocol.ProtocolVersion`）。</summary>
        public int ProtocolVersion;
        public bool SupportsHistoryDelta;

        /// <summary>玩家昵称（仅 `Hello`；允许重名，房间内以 `昵称#座位` 显示）。</summary>
        public string PlayerName;

        /// <summary>目标房间（`JoinRoom` 必填；`CreateRoom` 可留空=服务端生成）。</summary>
        public string RoomId;

        /// <summary>建房时指定设置。SetSeed 修改公开种子，SetReady 回传本方已见的种子。</summary>
        public RoomSettings RoomSettings;

        /// <summary>准备状态（仅 `SetReady`）。</summary>
        public bool Ready;

        /// <summary>卡组标识（仅 `SelectDeck`：预置卡组名或路径；与 `DeckJson` 二选一）。</summary>
        public string DeckId;

        /// <summary>卡组内容 JSON（仅 `SelectDeck`；由服务端做基础校验：结构/卡牌 UID 存在/缺秘社补默认）。</summary>
        public string DeckJson;

        /// <summary>卡组显示名（可空，空则服务端用默认名）。</summary>
        public string DeckName;

        /// <summary>目标座位（仅 `Kick`；1 或 2）。</summary>
        public int TargetSeat;

        /// <summary>
        /// 【加入 BOT · 2026-11-09】本次 `JoinRoom` 是**房主代叫的电脑**（不是真人）。
        /// 服务端据此给座位打 `RoomSeat.IsBot`，从而：房主可代它选卡组、它不算"房里还有人"、
        /// 房主离开时不会把房主身份转移给它。
        ///
        /// 为什么由**加入方自己声明**而不是房主另外发一条 `AddBot`：
        /// BOT 在服务端眼里就是一条普通连接（它要真实收到决策请求并真实回包，单机模式同款链路），
        /// 服务端没有"凭空造一个会打牌的座位"的能力 —— 声明必须在建立连接的那条请求上。
        /// 冒用这个标记没有收益：`IsBot` 只是让**房主**多看见它的卡组，并不放宽任何裁决。
        /// </summary>
        public bool JoinAsBot;

        /// <summary>客户端时间戳（毫秒；仅 `Ping`，用于回显测 RTT）。</summary>
        public long ClientTimeMs;

        // ------------------------------------------------------------------
        // 【账号 · 2026-11-13】身份凭据。三个字段都是**可空**的：
        // 旧客户端一个都不发，服务端照旧按"临时游客"处理，行为与加账号之前完全一致。
        // ------------------------------------------------------------------

        /// <summary>
        /// 设备密钥（客户端首次运行时本地生成并持久化的 32 字节随机串，base64url）。
        /// 仅 `Hello` 读取：服务端据此认出"还是这台设备的那个人"，不需要注册。
        /// **它就是游客号的凭据** —— 所以客户端只在 wss 上发、服务端只存它的 SHA-256。
        /// </summary>
        public string GuestKey;
        public string ChallengeOwner;
        public System.Collections.Generic.Dictionary<string, int> ChallengeWins;

        /// <summary>
        /// 登录令牌（`AuthTokenService` 签发）。仅 `Hello` 读取，优先级高于 `GuestKey`。
        /// 客户端存本地，重启/换页面仍有效（服务端不存 token 表，重启不掉登录）。
        /// </summary>
        public string AuthToken;

        /// <summary>登录名（`Login` / `BindAccount`）。</summary>
        public string AccountName;

        /// <summary>
        /// 明文密码（`Login` / `BindAccount`）。
        /// 只在 wss 上传输，服务端立刻 PBKDF2 哈希后丢弃，绝不写日志、绝不回显。
        /// </summary>
        public string Password;

        /// <summary>
        /// 【账号 · 2026-11-13】待同步到云端的卡组（仅 `SyncDecks`；每项用 `Name` + `Json`，其余字段忽略）。
        /// 客户端按批发送（每批十几份），避免一次性几 MB 的报文。
        /// </summary>
        public System.Collections.Generic.List<Script.Net.Account.DeckEntryView> Decks;

        /// <summary>
        /// 【账号】本次 `SyncDecks` 是不是**最后一批**。为 true 时服务端会把"同步后的完整云端列表（含内容）"回下来，
        /// 客户端据此整体覆写本地镜像目录。
        /// 为什么要分批：几十份卡组一次发是几百 KB 的单帧，WebSocket 的发送缓冲与浏览器的内存都会吃力；
        /// 只有最后一批需要回全量内容，前面的批次只确认结果。
        /// </summary>
        public bool DeckSyncFinal;
        public bool TrainingConsent;
        public string TrainingId;
        public string TrainingData;
    }
}
