using System;
using System.Collections.Generic;
using Script.IO;
using Script.Net.Account;

namespace Script.Net.Lobby
{
    /// <summary>
    /// 【大厅/房间 · 批次 1】服务端会话底座：连接 = 会话（SessionId），承载协议分发与底座级校验。
    ///
    /// 职责边界（**与业务无关**，故本类不含任何房间规则）：
    ///  1. 会话表：连接建立即分配会话（会话 id 由传输层给出），断开即回收并通知业务；
    ///  2. 信封分发：`lobby_req` → 底座校验 → `ILobbyHandler`；`intent`/`choice_res` → `IMatchRouter`；其它 → 通知；
    ///  3. 底座级校验：必须先 Hello、重复 Hello 拒绝、协议版本比对（不匹配则通知并断开）、昵称合法性；
    ///  4. **幂等**：按 `RequestId` 去重（重复请求回放缓存应答，绝不重复执行）；
    ///  5. 连接数上限：超限直接通知 + 断开；
    ///  6. 下行通道：`Send` / `Respond` / `Notice` / `Disconnect`（业务实现只经这些方法回包，不直接摸传输层）。
    ///
    /// 纯托管（不依赖 Godot），headless 服务端可用；测试可用 `LoopbackTransport` 直接驱动。
    /// </summary>
    public class ServerHost
    {
        /// <summary>一个会话的底座状态（业务状态如房间/座位由 `ILobbyHandler` 自己维护）。</summary>
        public sealed class SessionInfo
        {
            public string SessionId;
            public string PlayerName;
            public bool Helloed;
            public bool SupportsHistoryDelta;
            public long ConnectedAtTick;
            public long LastMessageTick;
            /// <summary>
            /// 【幽灵连接·2026-10-20】该会话是否主动发过心跳（`LobbyRequestKind.Ping`）。
            /// **能力协商**：旧版客户端不发心跳，服务端不能拿"无上行"当"已掉线"去踢它（会误伤正常玩家）。
            /// 故"在房会话的超时回收"只对 `HeartbeatSeen` 的会话生效 —— 服务端先升级是安全的。
            /// </summary>
            public bool HeartbeatSeen;
            /// <summary>已处理过的 RequestId → 缓存应答 JSON（用于幂等回放）。</summary>
            public readonly Dictionary<string, string> RecentResponses = new Dictionary<string, string>();
            /// <summary>已受理但尚未应答的 RequestId（防并发重复执行）。</summary>
            public readonly HashSet<string> InFlightRequests = new HashSet<string>();

            /// <summary>
            /// 【账号 · 2026-11-13】本会话当前绑定的账号 id（未启用账号功能时为 null）。
            ///
            /// 这里**只存 id、不缓存账号档案**：同一账号可能在两台设备上各开一个会话，
            /// 各自缓存一份记录必然出现"我在 A 存了卡组、B 再存一次把它覆盖掉"。
            /// 因此每次读写都从存储重新加载（一个文件几 KB，规模内无所谓）。
            /// </summary>
            public string AccountId;

            /// <summary>本会话 Hello 时带来的设备密钥（登出时用它退回游客身份）。</summary>
            public string GuestKey;
        }

        private const int MaxCachedResponsesPerSession = 32;

        private readonly INetTransport _transport;
        private readonly ServerConfig _config;
        private readonly ILobbyHandler _lobby;
        private readonly IMatchRouter _matchRouter;

        private readonly Dictionary<string, SessionInfo> _sessions = new Dictionary<string, SessionInfo>();

        /// <summary>【账号】账号业务（为 null = 未启用账号功能，所有账号请求一律拒绝，旧行为完全不变）。</summary>
        private readonly AccountService _accounts;

        /// <summary>【账号】账号业务（测试/装配用；null 表示未启用）。</summary>
        public AccountService Accounts => _accounts;

        /// <summary>
        /// 【账号】查某会话当前所在房间（由 `LobbyServerHost` 注入）。默认 null = 不做房间态校验。
        /// 为什么需要它：**房间内不允许登录/绑定/登出** —— 身份一变，掉线重连的"同一个人"判据就变了，
        /// 对手会看到一个座位莫名换了人。
        /// </summary>
        public Func<string, string> RoomIdOfSession { get; set; }

        /// <summary>下行消息回调（测试可注入，用于观察发出的报文而不依赖传输实现）。null 时用传输层。</summary>
        public Action<string, string> OutboundHook { get; set; }

        /// <summary>日志钩子（默认 Console；Godot 侧可替换为 GD.Print）。</summary>
        public Action<string> LogHook { get; set; }

        public ServerConfig Config => _config;
        public int SessionCount => _sessions.Count;

        public ServerHost(INetTransport transport, ServerConfig config,
            ILobbyHandler lobby, IMatchRouter matchRouter = null, AccountService accounts = null)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _config = config ?? new ServerConfig();
            _lobby = lobby;
            _matchRouter = matchRouter ?? new NoMatchRouter();
            _accounts = accounts;

            _transport.OnSessionConnected(OnSessionConnected);
            _transport.OnSessionDisconnected(OnSessionDisconnected);
            _transport.OnSessionMessage(OnSessionMessage);
        }

        /// <summary>启动监听（由外层进程入口调用）。</summary>
        public void Start()
        {
            _transport.Start();
            Log($"[ServerHost] 服务端会话底座已启动（端口 {_config.Port}，最大连接 {_config.MaxConnections}，最大房间 {_config.MaxRooms}）");
        }

        /// <summary>每帧驱动传输轮询。</summary>
        public void Poll() => _transport.Poll();

        /// <summary>
        /// 停止监听。【H3 修复】先让业务（`ILobbyShutdown`）关闭全部房间并把 `Closed` 状态下发给在座客户端，
        /// **再**停传输——顺序反了客户端只会看到"连接无声消失"而页面卡住。
        /// </summary>
        public void Stop()
        {
            try { (_lobby as ILobbyShutdown)?.OnServerStopping("服务端已停止"); }
            catch (Exception ex) { LogErr($"[ServerHost] 服务端停止清理异常：{ex.GetType().Name}: {ex.Message}"); }
            FlushOutbound(rounds: 8, sleepMs: 20);   // 给客户端 ~160ms 的窗口收完收尾消息，再真正关闭
            _transport.Stop();
        }

        /// <summary>
        /// 把**已排入发送队列**的下行消息真正发出去。
        /// 为什么必须有它：ENet 的强制断开 / `Close()` 不会替我们发送排队中的数据，直接断开会让刚发出的
        /// "房间已关闭""该房间已满""你已被移出房间"等通知静默丢失，客户端只能看到连接消失（H3/M1/M7 的闭环都靠它）。
        /// </summary>
        public void FlushOutbound(int rounds = 3, int sleepMs = 10)
        {
            // 内存传输的下行已在客户端队列，阻塞线程无法推进客户端轮询。
            if (OutboundHook != null || _transport is LocalMatchTransport) return;
            try
            {
                for (int i = 0; i < rounds; i++)
                {
                    _transport.Poll();
                    if (sleepMs > 0) System.Threading.Thread.Sleep(sleepMs);
                }
            }
            catch (Exception ex) { LogErr($"[ServerHost] 冲刷发送队列异常：{ex.GetType().Name}: {ex.Message}"); }
        }

        /// <summary>会话查询（测试/业务用；返回 null 表示未知会话）。</summary>
        public SessionInfo GetSession(string sessionId)
            => string.IsNullOrEmpty(sessionId) ? null : (_sessions.TryGetValue(sessionId, out var s) ? s : null);

        /// <summary>当前全部会话 id（快照语义由调用方自行复制；M7 空闲回收用）。</summary>
        public IEnumerable<string> SessionIds => _sessions.Keys;

        public bool IsConnected(string sessionId) => _transport.IsSessionConnected(sessionId);

        // ==================== 连接生命周期 ====================

        private void OnSessionConnected(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId)) return;
            if (_sessions.ContainsKey(sessionId)) return;

            if (_sessions.Count >= _config.MaxConnections)
            {
                Log($"[ServerHost] 拒绝会话 {sessionId}：连接数已达上限 {_config.MaxConnections}");
                Notice(sessionId, LobbyErrorCode.ServerFull, "服务器已满，请稍后再试。");
                Disconnect(sessionId, "server full");
                return;
            }

            _sessions[sessionId] = new SessionInfo
            {
                SessionId = sessionId,
                ConnectedAtTick = Environment.TickCount64,
                LastMessageTick = Environment.TickCount64,
            };
            Log($"[ServerHost] 会话建立 {sessionId}（当前会话数 {_sessions.Count}）");
        }

        private void OnSessionDisconnected(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId)) return;
            if (!_sessions.Remove(sessionId)) return;
            Log($"[ServerHost] 会话断开 {sessionId}（当前会话数 {_sessions.Count}）");
            try { _lobby?.OnSessionLeft(sessionId); }
            catch (Exception ex) { LogErr($"[ServerHost] OnSessionLeft 异常：{ex.GetType().Name}: {ex.Message}"); }
        }

        // ==================== 上行分发 ====================

        private void OnSessionMessage(string sessionId, string message)
        {
            var session = GetSession(sessionId);
            if (session == null) return;   // 未知会话（可能刚被断开）：静默丢弃
            session.LastMessageTick = Environment.TickCount64;

            if (!NetEnvelope.TryUnwrap(message, out var type, out var payload))
            {
                // 非信封（旧格式）：底座不猜测形状，直接提示（对局通道由批次 5 的匹配器接管信封外消息的情况不存在）
                Notice(sessionId, LobbyErrorCode.UnknownRequest, "无法识别的消息格式（缺少信封类型）。");
                return;
            }

            switch (type)
            {
                case NetEnvelope.Types.LobbyRequest:
                    HandleLobbyRequest(session, payload);
                    break;

                case NetEnvelope.Types.Intent:
                case NetEnvelope.Types.ChoiceResult:
                    if (!(_matchRouter?.TryRoute(sessionId, type, payload) ?? false))
                        Notice(sessionId, LobbyErrorCode.NotInMatch, "当前不在对局中，操作被忽略。");
                    break;

                default:
                    Notice(sessionId, LobbyErrorCode.UnknownRequest, $"无法识别的消息类型：{type}");
                    break;
            }
        }

        /// <summary>大厅/房间请求：底座校验（Hello / 版本 / 幂等）后交业务处理。</summary>
        private void HandleLobbyRequest(SessionInfo session, string payload)
        {
            LobbyRequest req;
            try { req = LobbySerializer.DeserializeRequest(payload); }
            catch (Exception ex)
            {
                LogErr($"[ServerHost] LobbyRequest 解析失败：{ex.Message}");
                Notice(session.SessionId, LobbyErrorCode.UnknownRequest, "请求内容无法解析。");
                return;
            }
            if (req == null)
            {
                Notice(session.SessionId, LobbyErrorCode.UnknownRequest, "空请求。");
                return;
            }

            // 【幽灵连接·2026-10-20】收到心跳 ⇒ 对端进程仍在运行。只做标记，不进幂等流程、不改任何业务状态。
            if (req.Kind == LobbyRequestKind.Ping) session.HeartbeatSeen = true;

            // ---- 幂等：重复 RequestId 一律不重复执行 ----
            if (!string.IsNullOrEmpty(req.RequestId))
            {
                if (session.RecentResponses.TryGetValue(req.RequestId, out var cached))
                {
                    Log($"[ServerHost] 幂等：会话 {session.SessionId} 重复请求 {req.RequestId}，回放缓存应答");
                    // 缓存只保存应答正文，回放也要附带与首次发送相同的消息类型。
                    if (!string.IsNullOrEmpty(cached)) Send(session.SessionId, NetEnvelope.Types.LobbyResponse, cached);
                    return;
                }
                if (!session.InFlightRequests.Add(req.RequestId))
                {
                    Log($"[ServerHost] 幂等：会话 {session.SessionId} 的请求 {req.RequestId} 正在处理中，忽略重复");
                    return;
                }
            }

            // ---- Hello 门禁 ----
            if (req.Kind == LobbyRequestKind.Hello)
            {
                if (session.Helloed)
                {
                    RespondFail(session, req, LobbyErrorCode.AlreadyHelloed);
                    return;
                }
                if (req.ProtocolVersion != _config.ProtocolVersion)
                {
                    LogErr($"[ServerHost] 会话 {session.SessionId} 协议版本不匹配：客户端 {req.ProtocolVersion} ≠ 服务端 {_config.ProtocolVersion}");
                    Notice(session.SessionId, LobbyErrorCode.VersionMismatch,
                        $"客户端协议版本 {req.ProtocolVersion} 与服务端 {_config.ProtocolVersion} 不一致，请更新客户端。");
                    RespondFail(session, req, LobbyErrorCode.VersionMismatch);
                    Disconnect(session.SessionId, "protocol version mismatch");
                    return;
                }
                // 【掉线重连 · 2026-11-05】昵称支持 `主体#后缀`（后缀可省略、不要求数字、不做唯一性）。
                //
                // 【账号 · 2026-11-13】**昵称与账号的关系**（口径）：
                //   大厅玩家名**默认与账号名一致**，玩家也可以手动改成不一致（`UpdateName`）。
                //   所以"昵称非法/为空"不再直接拒绝 —— 先解析身份，再用账号名兜底；
                //   连账号也没有（旧客户端 + 没填昵称）才回 `NameInvalid`。
                //   注意：重连判据已经改用**账号**（`RoomSeat.AccountId`），昵称只是展示名，
                //   所以"玩家把名字改得和别人一样"不会再造成座位认错人。
                string name = Nickname.Normalize(req.PlayerName);
                bool nameOk = Nickname.IsValid(name, _config.NameMaxLen);

                var res = LobbyResponse.Success(req.RequestId);
                res.SessionId = session.SessionId;

                // 【账号】身份解析：有效令牌 ＞ 设备密钥 ＞ 临时游客。
                // 未启用账号功能（没配数据目录）时 `_accounts` 为 null，整块跳过，行为与之前逐字一致。
                if (_accounts != null)
                {
                    session.GuestKey = req.GuestKey;
                    var rec = _accounts.ResolveOnHello(req.AuthToken, req.GuestKey, nameOk ? name : null, NowUnix(),
                        out string issuedToken, out bool persisted);

                    // 昵称没给（或非法）时，用账号名兜底 —— 这就是"默认与账号一致"
                    if (!nameOk)
                    {
                        string fallback = rec?.LoginName;
                        if (string.IsNullOrEmpty(fallback)) fallback = rec?.NickName;
                        if (!string.IsNullOrEmpty(fallback))
                        {
                            string normalized = Nickname.Normalize(fallback);
                            if (Nickname.IsValid(normalized, _config.NameMaxLen)) { name = normalized; nameOk = true; }
                        }
                    }

                    session.AccountId = rec?.AccountId;
                    res.AuthToken = issuedToken;
                    res.Account = AccountView.From(rec);
                    // 顺带把云端卡组**元数据**下发（名字/时间/大小，几十字节一份），省掉一次 ListDecks 往返；
                    // 内容不在这里给 —— 多数玩家进游戏根本不会开组卡器，没必要每次都拉几十 KB。
                    res.Decks = DeckEntryView.FromAll(_accounts.ListDecks(rec), withJson: false);
                    Log($"[ServerHost] 会话 {session.SessionId} 账号身份：{rec?.AccountId}"
                        + $"（{(persisted ? "已落盘" : "临时")}，{(rec != null && rec.HasPassword ? "已绑定" : "游客")}）");
                }

                if (!nameOk)
                {
                    RespondFail(session, req, LobbyErrorCode.NameInvalid,
                        $"昵称不合法：长度需在 1–{WebSafeText.Int(_config.NameMaxLen)} 字符之间（可写成「昵称#后缀」）。");
                    return;
                }

                session.PlayerName = name;
                session.Helloed = true;
                session.SupportsHistoryDelta = req.SupportsHistoryDelta;

                Log($"[ServerHost] 会话 {session.SessionId} 登录大厅：{name}");
                Respond(session, res);
                return;
            }

            if (!session.Helloed)
            {
                RespondFail(session, req, LobbyErrorCode.NotHelloed);
                return;
            }

            // 【账号 · 2026-11-13】这几类请求属于"会话身份"层，与房间规则无关（登录/绑定/云端卡组），
            // 放在底座处理而不是塞进 `LobbyServer`：它们改的是 `SessionInfo.AccountId`，
            // 而业务层只能看到 sessionId，改不了身份。
            if (IsAccountRequest(req.Kind))
            {
                HandleAccountRequest(session, req);
                return;
            }

            // ---- 交业务（批次 3 的 LobbyServer）----
            if (_lobby == null)
            {
                RespondFail(session, req, LobbyErrorCode.Internal, "服务端未装配大厅业务。");
                return;
            }
            try { _lobby.Handle(session.SessionId, req); }
            catch (Exception ex)
            {
                LogErr($"[ServerHost] LobbyHandler.Handle 异常：{ex.GetType().Name}: {ex.Message}");
                RespondFail(session, req, LobbyErrorCode.Internal);
            }
        }

        // ==================== 账号 ====================

        /// <summary>哪些请求属于账号层（由底座直接处理，不进房间业务）。</summary>
        public static bool IsAccountRequest(LobbyRequestKind kind) => kind switch
        {
            LobbyRequestKind.BindAccount => true,
            LobbyRequestKind.Login => true,
            LobbyRequestKind.Logout => true,
            LobbyRequestKind.ListDecks => true,
            LobbyRequestKind.LoadDeck => true,
            LobbyRequestKind.SaveDeck => true,
            LobbyRequestKind.DeleteDeck => true,
            LobbyRequestKind.SyncDecks => true,
            LobbyRequestKind.SyncChallenge => true,
            LobbyRequestKind.UploadTrainingRecord => true,
            _ => false,
        };

        /// <summary>
        /// 处理账号类请求。
        ///
        /// 三条共同纪律：
        ///  ① **房间里一律拒绝**（`PhaseMismatch`）：换身份等于换了"重连时的同一个人"，对手会看到座位换人；
        ///  ② 账号档案**每次从存储重新加载**，不在会话里缓存副本（多设备同账号才不会互相覆盖）；
        ///  ③ 写失败必须回 `StorageUnavailable` —— 绝不能给玩家"保存成功"的假象（这正是 W-3 的教训）。
        /// </summary>
        private void HandleAccountRequest(SessionInfo session, LobbyRequest req)
        {
            if (_accounts == null)
            {
                RespondFail(session, req, LobbyErrorCode.StorageUnavailable,
                    "服务端未启用账号功能（启动时没配数据目录）。");
                return;
            }

            // ① 房间内禁止切换身份 / 改云端卡组（对局中的卡组已锁定在服务端，改云端只会让人困惑）
            string roomId = RoomIdOfSession?.Invoke(session.SessionId);
            bool inRoom = !string.IsNullOrEmpty(roomId);
            if (inRoom && req.Kind != LobbyRequestKind.ListDecks && req.Kind != LobbyRequestKind.LoadDeck)
            {
                // 【2026-11-14】必须留痕：玩家在首页点「退出登录」时，如果服务端仍认为他在房间
                // （建房后直接返回首页就会这样），这里会静默拒绝 —— 表现正是"点了退不出去"。
                Log($"[Account] 拒绝 {req.Kind}：会话 {session.SessionId} 仍在房间 {roomId} 内");
                RespondFail(session, req, LobbyErrorCode.PhaseMismatch, "请先退出房间再操作账号或云端卡组。");
                return;
            }

            switch (req.Kind)
            {
                case LobbyRequestKind.BindAccount:
                {
                    var cur = LoadAccount(session);
                    if (cur == null) { RespondFail(session, req, LobbyErrorCode.NotLoggedIn); return; }

                    var r = _accounts.Bind(cur, req.AccountName, req.Password, NowUnix());
                    if (!r.Ok) { RespondFail(session, req, r.Code, r.Text); return; }

                    session.AccountId = r.Record.AccountId;
                    // 口径：大厅玩家名默认与账号一致（玩家之后可用 UpdateName 改成别的）
                    session.PlayerName = r.Record.NickName ?? session.PlayerName;
                    RespondAccount(session, req, r.Record, r.Token);
                    return;
                }

                case LobbyRequestKind.Login:
                {
                    // 【口径 · 2026-11-13】登录即注册：名字不存在时服务端直接建号。
                    // 传入当前档案（可能是本设备的游客号），成功时它的卡组/战绩会并进正式账号。
                    var cur = LoadAccount(session);
                    var r = _accounts.Login(req.AccountName, req.Password, NowUnix(), cur);
                    if (!r.Ok) { RespondFail(session, req, r.Code, r.Text); return; }

                    session.AccountId = r.Record.AccountId;
                    session.PlayerName = r.Record.NickName ?? session.PlayerName;
                    RespondAccount(session, req, r.Record, r.Token);
                    return;
                }

                case LobbyRequestKind.Logout:
                {
                    // 【账号 · 2026-11-13 修正】退号必须**先摘掉本设备的免登录凭据**再解析身份。
                    // 只写 `ResolveOnHello(null, guestKey, …)` 会查回那个刚退出的账号（原地升级时
                    // `GuestKeyHash` 留在档案上），表现是"退了还是登录态"（线上报障）。
                    // 细节与边界见 `AccountService.Logout`。
                    var cur = LoadAccount(session);
                    string key = string.IsNullOrEmpty(req.GuestKey) ? session.GuestKey : req.GuestKey;
                    // 【2026-11-14】现场诊断：退号是"最容易静默失败"的一条链（清了/没清、退了/退成同一个人
                    // 都没报错），所以把入参和结论都打出来 —— 线上出问题时能一眼看出是哪一段。
                    Log($"[Account] 收到 Logout：会话 {session.SessionId}，当前账号 {cur?.AccountId ?? "(无)"}"
                        + $"，已绑定={(cur != null && cur.HasPassword ? "是" : "否")}"
                        + $"，设备密钥长度 {WebSafeText.Int(key?.Length ?? 0)}");
                    var guest = _accounts.Logout(cur, key, session.PlayerName, NowUnix(),
                        out string token, out _, out var code, out string text);
                    if (guest == null)
                    {
                        Log($"[Account] Logout 失败：{code} {text}");
                        RespondFail(session, req, code, text);
                        return;
                    }
                    Log($"[Account] Logout 完成：会话 {session.SessionId} 现在身份 {guest.AccountId}"
                        + $"（已绑定={(guest.HasPassword ? "是" : "否")}）");
                    session.AccountId = guest.AccountId;
                    RespondAccount(session, req, guest, token);
                    return;
                }

                case LobbyRequestKind.SyncChallenge:
                {
                    var cur = LoadAccount(session);
                    if (cur == null || cur.AccountId != req.ChallengeOwner)
                    {
                        RespondFail(session, req, LobbyErrorCode.NotLoggedIn);
                        return;
                    }
                    if (Script.IO.SoloChallenge.Merge(ref cur.ChallengeWins, req.ChallengeWins)
                        && !_accounts.Store.Save(cur))
                    {
                        RespondFail(session, req, LobbyErrorCode.StorageUnavailable);
                        return;
                    }
                    var result = LobbyResponse.Success(req.RequestId);
                    result.Account = AccountView.From(cur);
                    Respond(session, result);
                    return;
                }

                case LobbyRequestKind.UploadTrainingRecord:
                {
                    var cur = LoadAccount(session);
                    if (cur == null || !cur.HasPassword)
                    { RespondFail(session, req, LobbyErrorCode.NotLoggedIn); return; }
                    byte[] bytes = null;
                    try
                    {
                        if (req.TrainingData != null && req.TrainingData.Length <= ((TrainingRecordStore.MaxCompressed + 2) / 3) * 4)
                            bytes = Convert.FromBase64String(req.TrainingData);
                    }
                    catch { }
                    if (!TrainingRecordStore.Validate(req.TrainingId,bytes,"client"))
                    { RespondFail(session,req,LobbyErrorCode.InvalidTrainingRecord,"训练记录格式无效。"); return; }
                    if (!TrainingRecordStore.Save(_config.DataDir,cur.AccountId,req.TrainingId,bytes,"client",validated:true))
                    { RespondFail(session,req,LobbyErrorCode.StorageUnavailable,"训练记录存储不可用或限额已满。"); return; }
                    Respond(session, LobbyResponse.Success(req.RequestId));
                    return;
                }

                case LobbyRequestKind.ListDecks:
                {
                    var cur = LoadAccount(session);
                    if (cur == null) { RespondFail(session, req, LobbyErrorCode.NotLoggedIn); return; }
                    var res = LobbyResponse.Success(req.RequestId);
                    res.Account = AccountView.From(cur);
                    res.Decks = DeckEntryView.FromAll(_accounts.ListDecks(cur), withJson: false);
                    Respond(session, res);
                    return;
                }

                case LobbyRequestKind.LoadDeck:
                {
                    var cur = LoadAccount(session);
                    if (cur == null) { RespondFail(session, req, LobbyErrorCode.NotLoggedIn); return; }
                    var deck = _accounts.GetDeck(cur, req.DeckName);
                    if (deck == null) { RespondFail(session, req, LobbyErrorCode.DeckNotFound); return; }
                    var res = LobbyResponse.Success(req.RequestId);
                    res.Deck = DeckEntryView.From(deck, withJson: true);
                    Respond(session, res);
                    return;
                }

                case LobbyRequestKind.SaveDeck:
                {
                    var cur = LoadAccount(session);
                    if (cur == null) { RespondFail(session, req, LobbyErrorCode.NotLoggedIn); return; }

                    if (!_accounts.UpsertDeck(cur, req.DeckName, req.DeckJson, NowUnix(),
                            out LobbyErrorCode code, out string text))
                    {
                        RespondFail(session, req, code, text);
                        return;
                    }

                    // 回"已存的那一份"（名字是归一化后的）—— 客户端据此把输入框回填成实际名字，
                    // 下次同名保存才能真的覆盖（与本地卡组同一条规则）。
                    var saved = _accounts.GetDeck(cur, req.DeckName);
                    var res = LobbyResponse.Success(req.RequestId);
                    res.Deck = DeckEntryView.From(saved, withJson: false);
                    res.Decks = DeckEntryView.FromAll(_accounts.ListDecks(cur), withJson: false);
                    Respond(session, res);
                    Log($"[ServerHost] 会话 {session.SessionId} 云端卡组已保存：{saved?.Name}（{saved?.SizeBytes} 字节）");
                    return;
                }

                case LobbyRequestKind.DeleteDeck:
                {
                    var cur = LoadAccount(session);
                    if (cur == null) { RespondFail(session, req, LobbyErrorCode.NotLoggedIn); return; }
                    if (!_accounts.DeleteDeck(cur, req.DeckName, NowUnix(), out var code))
                    {
                        RespondFail(session, req, code, code == LobbyErrorCode.StorageUnavailable
                            ? "服务端存储暂时不可用，请稍后再试。"
                            : null);
                        return;
                    }
                    var res = LobbyResponse.Success(req.RequestId);
                    res.Decks = DeckEntryView.FromAll(_accounts.ListDecks(cur), withJson: false);
                    Respond(session, res);
                    return;
                }

                case LobbyRequestKind.SyncDecks:
                {
                    var cur = LoadAccount(session);
                    if (cur == null) { RespondFail(session, req, LobbyErrorCode.NotLoggedIn); return; }

                    var incoming = new List<StoredDeck>();
                    if (req.Decks != null)
                    {
                        foreach (var v in req.Decks)
                        {
                            if (v == null) continue;
                            incoming.Add(new StoredDeck { Name = v.Name, Json = v.Json });
                        }
                    }

                    if (!_accounts.SyncDecks(cur, incoming, NowUnix(),
                            out var final, out int added, out int renamed,
                            out LobbyErrorCode code, out string text))
                    {
                        RespondFail(session, req, code, text);
                        return;
                    }

                    var res = LobbyResponse.Success(req.RequestId);
                    res.DeckSyncAdded = added;
                    res.DeckSyncRenamed = renamed;
                    // 只有最后一批才回内容（客户端据此覆写镜像）；前面批次只确认结果，省流量
                    res.Decks = DeckEntryView.FromAll(final, withJson: req.DeckSyncFinal);
                    Respond(session, res);
                    return;
                }

                default:
                    RespondFail(session, req, LobbyErrorCode.UnknownRequest);
                    return;
            }
        }

        /// <summary>账号变更后的统一应答（带新令牌 + 账号视图 + 云端卡组元数据）。</summary>
        private void RespondAccount(SessionInfo session, LobbyRequest req, AccountRecord rec, string token)
        {
            var res = LobbyResponse.Success(req.RequestId);
            res.AuthToken = token;
            res.Account = AccountView.From(rec);
            res.Decks = DeckEntryView.FromAll(_accounts.ListDecks(rec), withJson: false);
            Respond(session, res);
        }

        /// <summary>
        /// 取本会话当前的账号档案（**每次都从存储读**）。返回 null = 没有身份（未启用账号功能/账号已不存在）。
        /// </summary>
        private AccountRecord LoadAccount(SessionInfo session)
        {
            if (_accounts == null || session == null || string.IsNullOrEmpty(session.AccountId)) return null;
            return _accounts.Store.Load(session.AccountId);
        }

        /// <summary>服务端当前时间（秒）。统一走这里，测试要伪造时间只改一处。</summary>
        public static long NowUnix() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // ==================== 下行 ====================

        /// <summary>向会话发送一条已带信封的原始报文。</summary>
        public void SendRaw(string sessionId, string envelopedMessage)
        {
            if (string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(envelopedMessage)) return;
            // 测试注入的下行钩子必须排在在线判断**之前**：它可能替换掉传输层（回环/替身），
            // 用真实传输的在线状态去过滤会误杀测试消息。
            if (OutboundHook != null) { OutboundHook(sessionId, envelopedMessage); return; }
            // 【纵深防御 · 2026-10-17】所有大厅/房间下行都经过这里。传输层已按 ready_state 预检，
            // 这里再挡一道，任何绕过 LobbyServer 的直发也不会打到已关闭对端。
            if (!_transport.IsSessionConnected(sessionId)) return;
            _transport.SendToSession(sessionId, envelopedMessage);
        }

        /// <summary>按类型向会话下发一条消息（自动打信封）。</summary>
        public void Send(string sessionId, string envelopeType, string payloadJson)
            => SendRaw(sessionId, NetEnvelope.Wrap(envelopeType, payloadJson));

        /// <summary>下发房间状态（**按查看者裁剪后**再发；裁剪是服务端职责，见 `RoomState.ForViewer`）。</summary>
        public void SendRoomState(string sessionId, int viewerSeat, RoomState state)
            => Send(sessionId, NetEnvelope.Types.RoomState, LobbySerializer.Serialize(state?.ForViewer(viewerSeat)));

        /// <summary>下发房间列表。</summary>
        public void SendRoomList(string sessionId, RoomListSnapshot list)
            => Send(sessionId, NetEnvelope.Types.RoomList, LobbySerializer.Serialize(list));

        /// <summary>下发一条服务端通知（非应答类）。</summary>
        public void Notice(string sessionId, LobbyErrorCode code, string text = null, string roomId = null)
            => Send(sessionId, NetEnvelope.Types.ServerNotice, LobbySerializer.Serialize(ServerNotice.Of(code, text, roomId)));

        /// <summary>应答一个请求（业务实现调用；自动打信封并写入幂等缓存）。</summary>
        public void Respond(SessionInfo session, LobbyResponse response)
        {
            if (session == null) return;
            string json = LobbySerializer.Serialize(response);
            if (!string.IsNullOrEmpty(response?.RequestId)) CacheResponse(session, response.RequestId, json);
            Send(session.SessionId, NetEnvelope.Types.LobbyResponse, json);
        }

        /// <summary>按会话 id 应答（业务实现通常只持有 sessionId）。</summary>
        public void Respond(string sessionId, LobbyResponse response) => Respond(GetSession(sessionId), response);

        /// <summary>失败应答的便捷写法。</summary>
        public void RespondFail(SessionInfo session, LobbyRequest req, LobbyErrorCode code, string text = null)
            => Respond(session, LobbyResponse.Fail(req?.RequestId, code, text));

        /// <summary>主动断开某会话（踢人 / 服务器满 / 协议不匹配 / 空闲回收）。</summary>
        public void Disconnect(string sessionId, string reason)
        {
            Log($"[ServerHost] 断开会话 {sessionId}（{reason}）");
            FlushOutbound();   // 先让刚下发的通知真正发出去（强制断开不会替我们发排队中的数据）
            _transport.DisconnectSession(sessionId, reason);
            // 回环/测试传输可能不会回调断开事件，这里兜底回收，保证业务一定能收到 OnSessionLeft
            if (_sessions.ContainsKey(sessionId)) OnSessionDisconnected(sessionId);
        }

        // ==================== 私有工具 ====================

        private void CacheResponse(SessionInfo session, string requestId, string json)
        {
            session.InFlightRequests.Remove(requestId);
            if (session.RecentResponses.Count >= MaxCachedResponsesPerSession)
            {
                // 简易 LRU：清掉最早写入的一批（数量上限很小，直接清空一半即可，避免引入链表）
                var keys = new List<string>(session.RecentResponses.Keys);
                for (int i = 0; i < keys.Count / 2; i++) session.RecentResponses.Remove(keys[i]);
            }
            session.RecentResponses[requestId] = json;
        }

        private void Log(string msg) { if (LogHook != null) LogHook(msg); else Console.WriteLine(msg); }
        private void LogErr(string msg) { if (LogHook != null) LogHook(msg); else Console.Error.WriteLine(msg); }
    }
}
