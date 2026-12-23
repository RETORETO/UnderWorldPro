using System;
using System.Collections.Generic;
using Godot;
using Script.IO;
using Script.Net.Account;
using Script.Net.Lobby;

namespace Script.Net.Godot
{
    /// <summary>
    /// 【账号 · 2026-11-13】**登录后自动把本地卡组同步到云端**（一次性，分批）。
    ///
    /// 触发点：登录/绑定成功（`LobbyResponse.Account` 带 `HasPassword=true`）时由大厅页调用 <see cref="Begin"/>。
    ///
    /// 流程（状态机，由 <see cref="HandleResponse"/> 推进）：
    ///   1. 收集 `user://Decks` 下的全部卡组（**只上传本地**，内置卡组不传：那是随包的样例，不是玩家的东西）；
    ///   2. 每 <see cref="BatchSize"/> 份发一条 `SyncDecks`；
    ///   3. 最后一批带 `DeckSyncFinal=true`，服务端回**同步后的完整云端列表（含内容）**；
    ///   4. 用那份列表整体覆写本地镜像 `user://CloudDecks`（组卡器/房间页随后就能看到云端卡组）。
    ///
    /// 冲突处理在服务端：同名不同内容会被自动改名为 `名字 (2)`…，客户端只负责把结果写成镜像。
    /// 空队列时也会发一次（只带 final），目的是拿到云端全量 —— 换设备登录时本地什么都没有，
    /// 但云端有卡组，镜像必须被建起来。
    /// </summary>
    public static class CloudDeckSync
    {
        /// <summary>每批条数。卡组约 3–8KB，8 份 ≈ 30–60KB 一帧，WebSocket 与浏览器都轻松。</summary>
        public const int BatchSize = 8;

        private static readonly List<DeckEntryView> _queue = new List<DeckEntryView>();
        private static int _next;
        private static string _requestId;
        private static ClientSession _session;

        /// <summary>同步进行中。</summary>
        public static bool Active => _session != null;

        /// <summary>当前在途请求的 RequestId（大厅页据此判断"这条应答是同步的"）。</summary>
        public static string CurrentRequestId => _requestId;

        public static int QueuedCount => _queue.Count;
        public static int SentCount => _next;
        public static int AddedTotal { get; private set; }
        public static int RenamedTotal { get; private set; }

        /// <summary>最近一次同步是否完成（供界面显示一句结果）。</summary>
        public static bool LastRunFinished { get; private set; }
        public static string LastResultText { get; private set; } = "";

        /// <summary>
        /// 开始同步。已在进行中时直接返回（登录应答可能重复到达，不能并发跑两份）。
        /// </summary>
        public static void Begin(ClientSession session)
        {
            if (session == null || !session.IsHelloAcked) return;
            if (Active)
            {
                if (ReferenceEquals(_session, session))
                {
                    GD.Print("[CloudDeckSync] 已有同步在进行，忽略这次触发");
                    return;
                }
                // 换了会话（换服 / 重连）：上一份不会再有应答回来了，直接丢掉重新开始
                GD.Print("[CloudDeckSync] 会话已更换，丢弃上一次未完成的同步");
                Cancel();
            }

            _queue.Clear();
            _next = 0;
            _requestId = null;
            AddedTotal = RenamedTotal = 0;
            LastRunFinished = false;
            LastResultText = "";

            foreach (string path in DeckCatalog.ListLocalDeckPaths())
            {
                var deck = DeckListLoader.Load(path);
                if (deck == null) continue;
                string json;
                try { json = DeckListLoader.ToJsonText(deck); }
                catch (Exception e)
                {
                    GD.PrintErr($"[CloudDeckSync] 序列化本地卡组失败（{path}）：{e.GetType().Name}");
                    continue;
                }
                _queue.Add(new DeckEntryView { Name = DeckCatalog.DisplayName(path), Json = json });
            }

            _session = session;
            // 🔴 **自己订阅会话应答**，不依赖场景转发：
            //   同步常常从首页登录触发，玩家点完「登录 / 注册」很可能直接去组卡器（那里根本不处理大厅应答）。
            //   只靠"场景转发"会让最后一批应答永远没人接 ⇒ 镜像写不出来 ⇒ 玩家会看到"登录了但云端卡组是空的"。
            //   场景侧仍可继续调 `HandleResponse`（幂等：认领过 `_requestId` 之后第二次返回 false）。
            session.OnLobbyResponse += OnSessionResponse;
            GD.Print($"[CloudDeckSync] 开始同步：本地 {WebSafeText.Int(_queue.Count)} 份，每批 {WebSafeText.Int(BatchSize)} 份");
            SendNext();
        }

        /// <summary>会话应答的自有订阅（见 <see cref="Begin"/> 里的说明）。</summary>
        private static void OnSessionResponse(LobbyResponse res)
        {
            if (res == null || !Active) return;
            try { HandleResponse(res); }
            catch (Exception e)
            {
                GD.PrintErr("[CloudDeckSync] 处理同步应答异常（已忽略）：" + e.GetType().Name + " " + e.Message);
            }
        }

        /// <summary>
        /// 处理一条应答。返回 true 表示这条是本同步流程的（调用方不要再当普通应答处理）。
        /// </summary>
        public static bool HandleResponse(LobbyResponse res)
        {
            if (res == null || !Active) return false;
            if (string.IsNullOrEmpty(_requestId) || res.RequestId != _requestId) return false;

            _requestId = null;

            if (!res.Ok)
            {
                GD.PrintErr($"[CloudDeckSync] 同步被拒（{res.ErrorCode}）：{res.ErrorText}");
                LastResultText = "卡组同步失败：" + (res.ErrorText ?? "服务端拒绝");
                Finish();
                return true;
            }

            AddedTotal += res.DeckSyncAdded;
            RenamedTotal += res.DeckSyncRenamed;

            // 最后一批会带回完整列表（含内容）⇒ 覆写镜像
            if (res.Decks != null)
            {
                int written = CloudDeckCache.ReplaceAll(res.Decks);
                LastResultText = RenamedTotal > 0
                    ? $"已同步 {WebSafeText.Int(AddedTotal)} 份卡组（其中 {WebSafeText.Int(RenamedTotal)} 份因重名自动改名）"
                    : $"已同步 {WebSafeText.Int(AddedTotal)} 份卡组（云端共 {WebSafeText.Int(written)} 份）";
                LastRunFinished = true;
                GD.Print("[CloudDeckSync] " + LastResultText);
            }

            if (_next < _queue.Count) SendNext();
            else Finish();

            return true;
        }

        /// <summary>中断同步（断线/退出大厅时调用）。镜像保持上次的样子，不清空。</summary>
        public static void Cancel()
        {
            if (!Active) return;
            GD.Print("[CloudDeckSync] 同步中断");
            Finish();
        }

        private static void SendNext()
        {
            if (_session == null) { _next = _queue.Count; return; }

            int count = Math.Min(BatchSize, _queue.Count - _next);
            bool final = _next + count >= _queue.Count;

            var batch = new List<DeckEntryView>(count);
            for (int i = 0; i < count; i++) batch.Add(_queue[_next + i]);
            _next += count;

            _requestId = _session.Send(new LobbyRequest
            {
                Kind = LobbyRequestKind.SyncDecks,
                Decks = batch,
                DeckSyncFinal = final,
            });

            if (string.IsNullOrEmpty(_requestId))
            {
                // 连接断了发不出去：不要停在"同步中"，否则界面永远转圈
                GD.PrintErr("[CloudDeckSync] 请求发送失败（会话已断开），同步终止");
                LastResultText = "卡组同步中断（连接已断开）";
                Finish();
                return;
            }

            GD.Print($"[CloudDeckSync] 已发第 {WebSafeText.Int((_next + BatchSize - 1) / BatchSize)} 批："
                + $"{WebSafeText.Int(count)} 份{(final ? "（最后一批）" : "")}");
        }

        /// <summary>
        /// 只认本次保存的回执。断线或超时无法判断服务端是否落盘，传回 null。
        /// </summary>
        internal static void SendSave(ClientSession session, string name, string json,
            SceneTreeTimer timer, Action<LobbyResponse> completed)
        {
            var request = new LobbyRequest
            {
                // Web 导出的 Guid 可能重复，由 ClientSession.Send 在发包前分配会话内序号。
                Kind = LobbyRequestKind.SaveDeck, DeckName = name, DeckJson = json
            };
            bool finished = false;
            void Complete(LobbyResponse result)
            {
                if (finished) return;
                finished = true;
                session.OnLobbyResponse -= OnReply;
                session.OnDisconnected -= Unconfirmed;
                timer.Timeout -= Unconfirmed;
                GD.Print($"[CloudDeckSync] SaveDeck session={session.MySessionId} id={request.RequestId} ok={result?.Ok} error={result?.ErrorCode} connected={session.IsConnected}");
                completed(result);
            }
            void OnReply(LobbyResponse reply)
            {
                if (!string.IsNullOrEmpty(request.RequestId) && reply?.RequestId == request.RequestId) Complete(reply);
            }
            void Unconfirmed() => Complete(null);

            session.OnLobbyResponse += OnReply;
            session.OnDisconnected += Unconfirmed;
            timer.Timeout += Unconfirmed;
            if (string.IsNullOrEmpty(session.Send(request))) Unconfirmed();
        }

        private static void Finish()
        {
            if (_session != null) _session.OnLobbyResponse -= OnSessionResponse;
            _session = null;
            _requestId = null;
            _queue.Clear();
            _next = 0;
        }
    }
}
