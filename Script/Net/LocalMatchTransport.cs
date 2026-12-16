using System;
using System.Collections.Generic;

namespace Script.Net
{
    /// <summary>Same-thread transport for a local match. Each endpoint receives messages only during its own poll.</summary>
    internal sealed class LocalMatchTransport : INetTransport
    {
        private readonly Dictionary<string, ClientEndpoint> _clients = new();
        private readonly Queue<Action> _inbox = new();
        private Action<string, string> _onMessage;
        private Action<string> _onConnected;
        private Action<string> _onDisconnected;
        private int _nextSessionId;
        private bool _running;
        private bool _polling;
        // A local Web host may yield between complete inbound messages. Both
        // seats are always published by the same synchronous callback.
        internal bool YieldAfterPublication { get; set; }
        private bool _published;
        private bool _choiceProcessed;
        // 同时选择可能只在第二位玩家答复后发布快照。两次结算分帧，但不改变发布状态。
        internal void OnChoiceProcessed()
        {
            if (_polling && YieldAfterPublication) _choiceProcessed = true;
        }
        internal bool HasPublishedInPoll => YieldAfterPublication && _polling && _published;
        private Action _trailingPublication;
        internal bool HasTrailingPublication => _trailingPublication != null;

        // A choice can force an immediate two-seat projection midway through an
        // intent. Only the enclosing batch's final publication may yield.
        internal bool DeferTrailingPublication(Action publish, bool ruleBudgetSpent = false)
        {
            if (!YieldAfterPublication || !_polling || HasTrailingPublication) return false;
            if (!_published && !ruleBudgetSpent) return false;
            _trailingPublication = publish;
            return true;
        }

        internal void FlushTrailingPublication()
        {
            var publish = _trailingPublication;
            _trailingPublication = null;
            publish?.Invoke();
        }

        public ClientEndpoint CreateClient() => new(this, $"local{++_nextSessionId}");

        public void Start() => _running = true;

        public void Stop()
        {
            _running = false;
            _trailingPublication = null;
            foreach (var client in _clients.Values) client.Close();
            _clients.Clear();
            _inbox.Clear();
        }

        public void Poll()
        {
            if (_polling) return;
            _polling = true;
            try
            {
                int count = _inbox.Count;
                _published = false;
                _choiceProcessed = false;
                if (HasTrailingPublication)
                {
                    FlushTrailingPublication();
                    return;
                }
                for (int i = 0; i < count && _inbox.TryDequeue(out var deliver); i++)
                {
                    deliver();
                    if (YieldAfterPublication && (_published || _choiceProcessed || HasTrailingPublication)) break;
                }
            }
            finally
            {
                _polling = false;
            }
        }

        public void SendToSession(string sessionId, string message)
        {
            if (_clients.TryGetValue(sessionId, out var client)) client.Receive(message);
        }

        // Only typed local clients opt in. Legacy listeners keep receiving the wire protocol.
        internal bool TrySendSnapshot(string sessionId, GameSnapshot filtered)
        {
            if (!_clients.TryGetValue(sessionId, out var client) || !client.ReceiveSnapshot(filtered)) return false;
            _published = true;
            return true;
        }

        internal bool TrySendPlayerSnapshot(string id, GameSnapshot full, int seat, GameViewSnap legality, bool fresh = false)
        {
            if (!_clients.TryGetValue(id, out var client) || client.OnSnapshot == null) return false;
            client.EnqueueOwned(fresh ? SnapshotFilter.ForFreshLocalSeat(full, seat, legality)
                : SnapshotFilter.ForLocalPlayer(full, seat, legality));
            _published = true;
            return true;
        }

        public bool IsSessionConnected(string sessionId) => _clients.ContainsKey(sessionId);
        public int ConnectedSessionCount => _clients.Count;
        public void DisconnectSession(string sessionId, string reason)
        {
            if (!_clients.Remove(sessionId, out var client)) return;
            client.Close();
            _inbox.Enqueue(() => _onDisconnected?.Invoke(sessionId));
        }

        public void OnSessionMessage(Action<string, string> handler) => _onMessage = handler;
        public void OnSessionConnected(Action<string> handler) => _onConnected = handler;
        public void OnSessionDisconnected(Action<string> handler) => _onDisconnected = handler;
        public void SendToServer(string message) { }

        internal sealed class ClientEndpoint : INetTransport
        {
            private readonly LocalMatchTransport _server;
            private readonly string _id;
            private readonly Queue<(string Message, GameSnapshot Snapshot)> _inbox = new();
            internal Action<GameSnapshot> OnSnapshot;
            private Action<string, string> _onMessage;
            private bool _polling;

            public bool IsConnected { get; private set; }

            public ClientEndpoint(LocalMatchTransport server, string id)
            {
                _server = server;
                _id = id;
            }

            public void Start()
            {
                if (IsConnected) return;
                if (!_server._running) throw new InvalidOperationException("本地对局宿主尚未启动。");
                _server._clients.Add(_id, this);
                IsConnected = true;
                _server._inbox.Enqueue(() =>
                {
                    if (IsConnected) _server._onConnected?.Invoke(_id);
                });
            }

            public void Stop() => _server.DisconnectSession(_id, null);

            internal void Close()
            {
                IsConnected = false;
                _inbox.Clear();
            }

            internal void Receive(string message) => _inbox.Enqueue((message, null));

            internal void EnqueueOwned(GameSnapshot snapshot) => _inbox.Enqueue((null, snapshot));

            internal bool ReceiveSnapshot(GameSnapshot filtered)
            {
                if (OnSnapshot == null) return false;
                // Filtering can retain references to authority-owned cards and history.
                EnqueueOwned(filtered.CopyForLocal());
                return true;
            }

            public void Poll()
            {
                if (_polling) return;
                _polling = true;
                try
                {
                    int count = _inbox.Count;
                    for (int i = 0; i < count && _inbox.TryDequeue(out var message); i++)
                    {
                        if (message.Snapshot != null) OnSnapshot?.Invoke(message.Snapshot);
                        else _onMessage?.Invoke(_id, message.Message);
                    }
                }
                finally
                {
                    _polling = false;
                }
            }

            public void SendToServer(string message)
            {
                if (!IsConnected) return;
                _server._inbox.Enqueue(() =>
                {
                    if (IsConnected) _server._onMessage?.Invoke(_id, message);
                });
            }

            public void OnSessionMessage(Action<string, string> handler) => _onMessage = handler;
            public void OnSessionConnected(Action<string> handler) { }
            public void OnSessionDisconnected(Action<string> handler) { }
            public void SendToSession(string sessionId, string message) { }
            public bool IsSessionConnected(string sessionId) => IsConnected && sessionId == _id;
            public int ConnectedSessionCount => IsConnected ? 1 : 0;
        }
    }
}
