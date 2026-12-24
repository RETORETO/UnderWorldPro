using System.Collections.Generic;

namespace Script.Net.Lobby
{
    /// <summary>
    /// 【大厅/房间 · 批次 1】协议常量与枚举（纯托管，不依赖 Godot，headless 服务端可用）。
    ///
    /// 归属说明：大厅协议与对局协议**分层但共用一条连接**——
    ///   - 大厅/房间消息用本文件的类型，经 `NetEnvelope.Types.LobbyRequest/LobbyResponse/RoomState/RoomList/ServerNotice` 信封；
    ///   - 对局消息（intent / choice_req / choice_res / SNAP:）沿用既有类型，不在此文件定义。
    /// </summary>
    public static class LobbyProtocol
    {
        /// <summary>
        /// 协议版本：`Hello` 携带、服务端比对；不匹配直接拒绝并断开（不做兼容矩阵，只做显式拒绝 + 日志）。
        /// 递增时机：大厅/房间协议出现**不兼容**变更时（纯加法字段不需要递增）。
        ///
        /// 🔴 **待办（2026-11-10 记，不是现状）**：快照线路在 B-2 之后多了 `SNAPD:` 增量前缀，
        /// 而老客户端的分发是「`SNAP:` 开头 ／ `V2:` 信封 ／ 否则**静默丢弃**」⇒
        /// 「服务端已升级、客户端还是旧包」的组合会让战场永久停在第 1 帧
        /// （用户口径：「一进对局就完全卡死」，两端日志一句错都没有）。
        /// 正解不是让老客户端懂 `SNAPD`（改不了已经发出去的包），而是**把它升到 2**：
        /// 版本不一致会在 Hello 阶段被 `VersionMismatch` 明确拒绝并提示「请更新客户端」，
        /// 把无声卡死换成一眼能看懂的拒绝。
        /// ⚠️ **为什么现在还是 1**：升版本会**同时拒绝所有旧客户端**，必须**服务端与客户端在同一个部署窗口内一起换**；
        /// 而线上服务端当前仍编译自协议 1 的代码，单方面升客户端只会让新包连不上老服务端。
        /// 下次部署服务端时：① 把本常量改成 2（连同下面这段说明里的版本号）；② 同窗口重新导出/打包客户端；
        /// ③ 把 `LobbyProtocolTests` 里对应的版本守门打开。
        /// </summary>
        public const int ProtocolVersion = 1;

        /// <summary>
        /// 【实时昵称 · 2026-11-06】昵称长度上限的**协议默认值**（含 `#后缀`，按字符计）。
        /// 服务端可用 `--name-max` 覆盖（`ServerConfig.NameMaxLen` 的默认值取自这里）；
        /// 客户端只用它做**输入时的预校验**，最终裁定权仍在服务端（超长会被 `NameInvalid` 拒绝）。
        /// </summary>
        public const int DefaultNameMaxLen = 16;
    }

    /// <summary>大厅/房间请求种类（`LobbyRequest.Kind`）。</summary>
    public enum LobbyRequestKind
    {
        /// <summary>登录大厅：携带协议版本与昵称。任何其它请求之前必须先 Hello。</summary>
        Hello,
        /// <summary>请求房间列表（进入大厅后 / 房间列表刷新）。</summary>
        ListRooms,
        /// <summary>创建房间（创建者入 seat1 并成为房主）。</summary>
        CreateRoom,
        /// <summary>加入指定房间。</summary>
        JoinRoom,
        /// <summary>离开当前房间（座位释放；房主离开则转移）。</summary>
        LeaveRoom,
        /// <summary>设置准备状态（服务端校验卡组后才生效）。</summary>
        SetReady,
        /// <summary>提交/更换卡组（服务端校验，**准备时与开局时各校验一次**；**已准备时拒绝更换** = 卡组锁定）。</summary>
        SelectDeck,
        /// <summary>开始对局（仅房主；服务端复检双方卡组）。</summary>
        StartMatch,
        /// <summary>踢出某座位玩家（仅房主）。</summary>
        Kick,

        /// <summary>心跳/延迟测量（仅回显，不做状态变更）。</summary>
        Ping,

        /// <summary>
        /// 【实时昵称 · 2026-11-06】修改昵称（携带 `PlayerName`，语义同 Hello 的昵称字段）。
        /// **只在大厅阶段允许**：进入房间后昵称锁定（改名等于改了重连身份，见 `Nickname.SameIdentity`），
        /// 服务端会回 `PhaseMismatch`。
        /// 放在枚举末尾：此前各值（含 `Ping`）的数值保持不变，旧客户端/测试字面量不受影响。
        /// </summary>
        UpdateName,

        // ------------------------------------------------------------------
        // 【账号 · 2026-11-13】以下为纯加法：旧客户端不认识这些 kind，服务端也不强求它发。
        // ------------------------------------------------------------------

        /// <summary>给当前游客补上登录名+密码（= 注册）。成功后该账号可跨设备登录。</summary>
        BindAccount,
        /// <summary>用登录名+密码登录，把当前会话切换到该账号。</summary>
        Login,
        /// <summary>退出登录，退回游客身份（当前设备密钥对应的游客号）。</summary>
        Logout,
        /// <summary>列出云端卡组（只回元数据，不回内容）。</summary>
        ListDecks,
        /// <summary>取一份云端卡组的完整内容（对局/组卡器真正要用时才拉）。</summary>
        LoadDeck,
        /// <summary>保存/覆盖一份云端卡组（同名覆盖）。</summary>
        SaveDeck,
        /// <summary>删除一份云端卡组。</summary>
        DeleteDeck,
        /// <summary>
        /// 批量把本地卡组并进云端（登录后客户端自动发一次）：
        /// 完全一致的跳过，同名不同内容的由服务端自动改名为 `名字 (2)`…。
        /// </summary>
        SyncDecks,
        SyncChallenge,
        /// <summary>房主在准备阶段设置或清除下一局的公开种子。</summary>
        SetSeed,
        UploadTrainingRecord,
    }

    /// <summary>大厅/房间请求的错误码（`LobbyResponse.ErrorCode` 与 `ServerNotice.Code` 共用）。</summary>
    public enum LobbyErrorCode
    {
        None = 0,
        /// <summary>协议版本不匹配（服务端会断开连接）。</summary>
        VersionMismatch,
        /// <summary>尚未 Hello 就发送了其它请求。</summary>
        NotHelloed,
        /// <summary>重复 Hello。</summary>
        AlreadyHelloed,
        /// <summary>昵称非法（空/超长/含非法字符）。</summary>
        NameInvalid,
        /// <summary>请求种类无法识别。</summary>
        UnknownRequest,
        /// <summary>房间不存在（或已销毁）。</summary>
        RoomNotFound,
        /// <summary>房间已满（两个座位都被占）。</summary>
        RoomFull,
        /// <summary>该会话已在某个房间中。</summary>
        AlreadyInRoom,
        /// <summary>该会话不在任何房间中。</summary>
        NotInRoom,
        /// <summary>不是房主，无权限执行该操作。</summary>
        NotHost,
        /// <summary>当前房间阶段不允许该操作。</summary>
        PhaseMismatch,
        /// <summary>卡组违规（卡牌不存在/结构非法等基础校验失败）。</summary>
        InvalidDeck,
        /// <summary>已准备：卡组已锁定（需先取消准备才能更换卡组）。</summary>
        DeckLocked,
        /// <summary>目标座位为空或非本房间座位。</summary>
        InvalidSeat,
        /// <summary>当前不处于对局中（对局通道消息被拒）。</summary>
        NotInMatch,
        /// <summary>被服务端断开（如被踢、服务器已满、协议不匹配）。</summary>
        Disconnected,
        /// <summary>服务端连接数已满。</summary>
        ServerFull,
        /// <summary>服务端内部错误。</summary>
        Internal,

        /// <summary>
        /// 【掉线重连 · 2026-11-05】对局已开始，而该昵称在房间内**没有可重连的掉线座位**：
        /// 说明来的是陌生人（或该玩家还在线/座位已被释放）。对局已开始的房间不接受新人。
        /// </summary>
        ReconnectNameMismatch,

        /// <summary>【掉线重连】房间内两名玩家都在线 —— 既没有空位也没有可重连的掉线座位。</summary>
        TwoPlayersOnline,

        // ------------------------------------------------------------------
        // 【账号 · 2026-11-13】纯加法（旧客户端不会收到这些码；数值接在末尾不破坏既有字面量）。
        // ------------------------------------------------------------------

        /// <summary>登录名或密码不正确（**故意不区分**"账号不存在"与"密码错"，防止枚举已注册账号）。</summary>
        AuthFailed,
        /// <summary>登录名格式非法（长度/字符集）。</summary>
        LoginNameInvalid,
        /// <summary>登录名已被占用。</summary>
        LoginNameTaken,
        /// <summary>密码不符合策略（太短/太长）。</summary>
        PasswordInvalid,
        /// <summary>当前账号已经绑定过登录名了（要换号请走登录）。</summary>
        AlreadyBound,
        /// <summary>登录尝试过于频繁，已被临时锁定。</summary>
        TooManyAttempts,
        /// <summary>卡组名非法（空/超长/含非法字符）。</summary>
        DeckNameInvalid,
        /// <summary>卡组内容超过单份上限。</summary>
        DeckTooLarge,
        /// <summary>云端卡组份数已达上限。</summary>
        DeckQuotaExceeded,
        /// <summary>服务端存储不可用（写盘失败）。**必须让玩家看到**，不能假装保存成功。</summary>
        StorageUnavailable,
        /// <summary>该会话还没有账号身份（服务端未启用账号功能时也会回这个）。</summary>
        NotLoggedIn,
        /// <summary>云端不存在该名字的卡组。</summary>
        DeckNotFound,
        InvalidTrainingRecord,
    }

    /// <summary>房间阶段（服务端权威；客户端只读）。</summary>
    public enum RoomPhase
    {
        /// <summary>等待玩家 / 可自由准备。</summary>
        Waiting = 0,
        /// <summary>两名玩家都在座且都已准备（房主可开始）。</summary>
        Ready,
        /// <summary>正在建局/发初始快照（拒绝一切操作，避免开局竞态）。</summary>
        Starting,
        /// <summary>对局进行中（除 Ping 外，房间操作一律拒绝）。</summary>
        InMatch,
        /// <summary>本局已结束（战场页展示结果中；服务端到点后自动复用房间回到等待阶段，也可离开）。</summary>
        Finished,
        /// <summary>房间已关闭（收到通知后客户端回大厅）。</summary>
        Closed,
    }
}
