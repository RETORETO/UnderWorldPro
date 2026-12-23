using System;
using System.Collections.Generic;
using Godot;

namespace Script.UI
{
    /// <summary>
    /// 【A-2 / W2 · 2026-11-08】**卡图加载唯一入口**。
    ///
    /// 背景：A-1b 之后卡图占 pck 43.5MB（pck 总计 95.2MB），而 Web 首屏必须一口气把 pck 下完。
    /// A-2 把三棵卡图子树（`PlayerCards` / `CouncilCards` / `AreaCards`）**移出 pck**，
    /// 导出时落到 `art/` 静态目录，运行时按需取：用到哪张取哪张，不用的卡永远不下载。
    ///
    /// 两种来源，按平台自动选，调用方不用关心：
    ///  · **能同步拿到**（编辑器 / 桌面版 / 无头测试）：`ResourceLoader.Exists` 为真 ⇒ 直接 `Load`。
    ///    这条路径与 A-2 之前**完全一致**，所以全部现有测试与桌面版行为不变。
    ///  · **包里没有**（Web 导出已用 `exclude_filter` 把卡图排除）：走 `HTTPRequest` 异步取
    ///    `{页面基址}/art/{res:// 相对路径}`，取回后用 `Image.LoadWebpFromBuffer` 解码成
    ///    `ImageTexture`，写进缓存再回调。
    ///
    /// 🔴 纪律：
    ///  1. **任何地方都不得再直接 `ResourceLoader.Load&lt;Texture2D&gt;` 卡图**，一律走这里
    ///     （守门 `CardArtStoreTests.TestNoDirectCardArtLoad`）。绕过去 = Web 上永远空白。
    ///  2. 取不到时**返回 null 而不是抛异常**。Web 端未捕获异常 = 整个 wasm 进程 abort，
    ///     代价不是"少一张图"而是"游戏崩了"。
    ///  3. 回调一律 try/catch 包裹：一个坏掉的 UI 回调不得拖垮整批下载。
    ///  4. 路径比较一律 `Ordinal`（Web 红线：禁全球化路径）。
    /// </summary>
    public static class CardArtStore
    {
        /// <summary>导出目录里卡图的静态子目录名（与 `res://` 相对路径一一对应）。</summary>
        public const string WebArtFolder = "art/";

        /// <summary>所有平台保留条数保护。Web 额外限制估算的 RGBA 像素量，避免大图撑满缓存。</summary>
        private const int MaxCached = 200;
        private const long WebCacheBytes = 96L * 1024 * 1024;

        /// <summary>并发下载数。浏览器对同域并发有上限（HTTP/1.1 通常 6），取 4 兼顾吞吐与队列。</summary>
        private const int HttpParallel = 4;

        private static readonly ArtCache Cache = new();

        internal sealed class ArtCache
        {
            private readonly record struct Entry(string Path, Texture2D Texture, long Bytes);
            private readonly Dictionary<string, LinkedListNode<Entry>> _entries = new(StringComparer.Ordinal);
            private readonly LinkedList<Entry> _recent = new();
            internal int Count => _entries.Count;
            internal long Bytes { get; private set; }

            internal Texture2D Get(string path)
            {
                if (!_entries.TryGetValue(path, out var node)) return null;
                if (!GodotObject.IsInstanceValid(node.Value.Texture))
                {
                    Remove(node);
                    return null;
                }
                if (node != _recent.Last)
                {
                    _recent.Remove(node);
                    _recent.AddLast(node);
                }
                return node.Value.Texture;
            }

            internal void Store(string path, Texture2D texture, long budget)
            {
                if (_entries.TryGetValue(path, out var previous)) Remove(previous);
                long bytes = 4L * texture.GetWidth() * texture.GetHeight();
                _entries[path] = _recent.AddLast(new Entry(path, texture, bytes));
                Bytes += bytes;
                // 超大单图仍保留最近一次命中，避免重复下载。显示中的 TextureRect 另持有引用。
                while (Count > MaxCached || (Count > 1 && Bytes > budget)) Remove(_recent.First);
            }

            private void Remove(LinkedListNode<Entry> node)
            {
                Bytes -= node.Value.Bytes;
                _entries.Remove(node.Value.Path);
                _recent.Remove(node);
            }

            internal void Clear()
            {
                _entries.Clear();
                _recent.Clear();
                Bytes = 0;
            }
        }

        private static readonly Dictionary<string, List<Action<Texture2D>>> Waiters =
            new Dictionary<string, List<Action<Texture2D>>>(StringComparer.Ordinal);

        /// <summary>已经判过"取不到"的路径，避免每份快照都重试一次（失败重试会刷屏并拖慢重建）。</summary>
        private static readonly HashSet<string> Failed = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>已入队/在途的路径（去重，同一张卡有 6 个节点同时要也只下 1 次）。</summary>
        private static readonly HashSet<string> InFlight = new HashSet<string>(StringComparer.Ordinal);

        private static readonly List<string> Queue = new List<string>();

        // HTTP 回包可能集中在同一帧。待解码数据也占用并发额度，避免下载积压。
        private static readonly Queue<(string Path, byte[] Body)> DecodeQueue = new();
        private static SceneTree _decodeTree;
        private static readonly List<HttpRequest> Pool = new List<HttpRequest>();
        private static readonly Dictionary<HttpRequest, string> PoolPath = new Dictionary<HttpRequest, string>();

        private static string _baseUrl;

        /// <summary>
        /// 测试钩子：把"当前平台是 Web"强行置为真。
        /// 无头测试跑在桌面版引擎上，`OS.HasFeature("web")` 恒为 false ⇒ 走不到"包里没有 ⇒ 联网"这条分支，
        /// 而 2026-11-08 那次 Web 栈溢出恰恰只在这条分支上。留一个显式开关让守门能真的跑进去。
        /// </summary>
        private static bool _forceWeb;

        /// <summary>测试钩子：请求只排队不发出（模拟"图还在下载"，见 `ForceWebForTests`）。</summary>
        private static bool _holdRequests;

        /// <summary>测试钩子：假装包里没有这张卡图（Web 导出的真实情形），见 `ForceWebForTests`。</summary>
        private static bool _pretendNotInPackage;

        /// <summary>是否按 Web 处理（包里没有的卡图走网络）。生产环境只看引擎 feature。</summary>
        private static bool IsWeb => _forceWeb || OS.HasFeature("web");

        /// <summary>缓存命中数（测试与诊断用）。</summary>
        public static int CachedCount => Cache.Count;

        /// <summary>在途队列长度（测试与诊断用）。</summary>
        public static int PendingCount => InFlight.Count;

        /// <summary>是否走"包内没有、需要网络取"的 Web 分支。无头测试里恒为 false（走同步路径）。</summary>
        public static bool NeedsNetwork =>
            IsWeb && _baseUrl != null && _baseUrl.Length > 0;

        /// <summary>
        /// 测试用：模拟 Web 平台。`baseUrl` 传空串表示"Web 但基址推导也失败"（用于钉失败路径）。
        ///
        /// <paramref name="holdRequests"/> = true 时**不发车**（请求只排队不发出），
        /// 用来把「卡图还在下载」那一帧钉住 —— 2026-11-14「首次进入卡组编辑，卡组框一片空白」
        /// 就发生在这一帧里，而真实网络时序在无头测试里复现不了。配合
        /// <see cref="DeliverForTests"/> 手动"到货"，就能断言「到货后有没有补图」。
        ///
        /// <paramref name="pretendNotInPackage"/> = true 时**假装包里没有这张图**：
        /// 无头测试跑在桌面版引擎上，卡图是真实存在的资源文件，光把 `IsWeb` 置真仍会走
        /// `ResourceLoader.Exists` 那条同步路径（于是"Web 首帧没图"根本模拟不出来）。
        /// 生产代码不得调用。
        /// </summary>
        public static void ForceWebForTests(bool on, string baseUrl, bool holdRequests = false,
            bool pretendNotInPackage = false)
        {
            _forceWeb = on;
            _baseUrl = on ? (baseUrl ?? "") : null;
            _holdRequests = on && holdRequests;
            _pretendNotInPackage = on && pretendNotInPackage;
        }

        /// <summary>
        /// 测试用：模拟"网络到货"，把纹理交付给该路径的等待者（等价于 `OnHttpDone` 成功那条路）。
        /// 生产代码不得调用。
        /// </summary>
        public static void DeliverForTests(string resPath, Texture2D tex)
        {
            if (string.IsNullOrEmpty(resPath)) return;
            Queue.Remove(resPath);
            InFlight.Remove(resPath);
            Finish(resPath, tex);
        }

        /// <summary>
        /// 同步取卡图。命中缓存或当前平台能直接 `Load` 时立即返回；Web 上第一次必然返回 null
        /// （此时已自动排入下载队列），调用方应配合 <see cref="Request"/> 或 <see cref="Bind"/> 使用。
        /// </summary>
        public static Texture2D Get(string resPath)
        {
            if (string.IsNullOrEmpty(resPath)) return null;
            if (TryGetSync(resPath, out var tex)) return tex;   // tex 为 null 表示"已判失败"
            Enqueue(resPath);                                   // Web：包里没有 ⇒ 排队下载
            return null;
        }

        /// <summary>
        /// 异步取卡图。已经有缓存时**同步回调**（所以调用方写 `Request(path, cb)` 在桌面/编辑器下
        /// 行为与直接 `Load` 一样，不需要为两种时序各写一套）。
        /// </summary>
        public static void Request(string resPath, Action<Texture2D> onReady)
        {
            if (string.IsNullOrEmpty(resPath)) { SafeInvoke(onReady, null, resPath); return; }

            if (TryGetSync(resPath, out var tex)) { SafeInvoke(onReady, tex, resPath); return; }

            if (!Waiters.TryGetValue(resPath, out var list))
            {
                list = new List<Action<Texture2D>>();
                Waiters[resPath] = list;
            }
            if (onReady != null) list.Add(onReady);

            Enqueue(resPath);
        }

        /// <summary>
        /// 把卡图绑到 `TextureRect` 上：命中就立刻赋值，没命中就等异步到达再赋值（节点已释放则丢弃）。
        /// 这是绝大多数调用点该用的形式 —— 一行替掉原来的 `Load` + 判空。
        /// </summary>
        public static void Bind(TextureRect target, string resPath)
        {
            if (target == null || !GodotObject.IsInstanceValid(target)) return;
            var tex = Get(resPath);
            if (tex != null) { target.Texture = tex; return; }
            Request(resPath, t =>
            {
                if (t == null) return;
                if (!GodotObject.IsInstanceValid(target)) return;   // 卡已被重建/回收
                target.Texture = t;
            });
        }

        /// <summary>
        /// 由页面基址与 `res://` 路径拼出静态 URL。**纯函数**（单测直接钉 `CardArtStoreTests`）。
        /// `res://Cards/Image/PlayerCards/JC/JC001.webp` → `{base}/art/Cards/Image/PlayerCards/JC/JC001.webp`。
        /// </summary>
        public static string BuildUrl(string baseUrl, string resPath)
        {
            if (string.IsNullOrEmpty(resPath)) return null;
            string rel = resPath.StartsWith("res://", StringComparison.Ordinal)
                ? resPath.Substring("res://".Length)
                : resPath;

            string b = baseUrl ?? "";
            if (b.Length > 0 && !b.EndsWith("/", StringComparison.Ordinal)) b += "/";
            return b + WebArtFolder + rel;
        }

        /// <summary>清空全部缓存与在途状态（仅测试用；运行期不要调，会把已显示的图全丢掉重下）。</summary>
        public static void Clear()
        {
            StopDecoding();
            DecodeQueue.Clear();
            foreach (var http in Pool)
            {
                if (!GodotObject.IsInstanceValid(http)) continue;
                http.CancelRequest();
                http.QueueFree();
            }
            Pool.Clear();
            Cache.Clear();
            Waiters.Clear();
            Failed.Clear();
            InFlight.Clear();
            Queue.Clear();
            PoolPath.Clear();
            _baseUrl = null;
            _forceWeb = false;
            _holdRequests = false;
            _pretendNotInPackage = false;
        }

        /// <summary>覆盖页面基址（真机/自动化联调用；正常运行时自动从 `location` 推导）。</summary>
        public static void OverrideBaseUrl(string baseUrl) => _baseUrl = baseUrl;

        // ---------------- 内部 ----------------

        /// <summary>
        /// 尝试"不联网就能拿到结论"。返回 false 只有一种含义：**必须联网**（Web 导出的外置卡图）。
        /// 返回 true 时 `tex` 可能为 null —— 那是"已经判过失败"，不是"还要再试"。
        ///
        /// 🔴 这里**绝不能**调用 `Request`（也不要让 `Request` 反过来调 `Get`）：
        /// 2026-11-08 Web 真机上 `Get → Request → Get → …` 无限互调，直接把 wasm 打成
        /// `StackOverflowException`（FATAL），进卡组编辑 / 对局（任何要卡面的界面）必崩。
        /// 现在两个入口都只走 `TryGetSync` + `Enqueue`，调用链是单向的。
        /// </summary>
        private static bool TryGetSync(string resPath, out Texture2D tex)
        {
            tex = Cache.Get(resPath);
            if (tex != null) return true;
            if (Failed.Contains(resPath)) return true;
            // Get 后紧接 Request 或多个镜像同时绑定时，不重复穿过资源加载器。
            if (InFlight.Contains(resPath)) return false;

            if (!_pretendNotInPackage && ResourceLoader.Exists(resPath))
            {
                tex = ResourceLoader.Load<Texture2D>(resPath);
                if (tex != null) { Store(resPath, tex); return true; }
                // 包里有条目却解不出来（导入损坏）：记下来，别反复试。
                MarkFailed(resPath, "ResourceLoader 解析失败");
                return true;
            }

            if (IsWeb) return false;
            MarkFailed(resPath, "卡图不存在（非 Web 平台不做网络兜底）");
            return true;
        }

        /// <summary>唯一的入队口（去重 + 立刻尝试发车）。</summary>
        private static void Enqueue(string resPath)
        {
            if (string.IsNullOrEmpty(resPath)) return;
            if (!InFlight.Add(resPath)) return;
            Queue.Add(resPath);
            Pump();
        }

        private static string ResolveBaseUrl()
        {
            if (_baseUrl != null) return _baseUrl;
            _baseUrl = "";
            if (!IsWeb) return _baseUrl;
            try
            {
                // 页面所在目录（去掉最后的 index.html）；用 IIFE 是因为 Eval 对语句支持不一致。
                var v = JavaScriptBridge.Eval(
                    "(function(){var p=location.pathname;return location.origin+p.substring(0,p.lastIndexOf('/')+1);})()",
                    true);
                string s = v.AsString();
                if (!string.IsNullOrEmpty(s)) _baseUrl = s;
                else GD.PrintErr("[CardArtStore] 页面基址为空，卡图将无法下载");
            }
            catch (Exception e)
            {
                GD.PrintErr($"[CardArtStore] 取页面基址失败：{e.Message}");
            }
            return _baseUrl;
        }

        private static void Store(string resPath, Texture2D tex)
            => Cache.Store(resPath, tex, IsWeb ? WebCacheBytes : long.MaxValue);

        private static void MarkFailed(string resPath, string why)
        {
            if (!Failed.Add(resPath)) return;
            GD.Print($"[CardArtStore] 取不到卡图：{resPath}（{why}）");
        }

        private static void Pump()
        {
            if (_holdRequests) return;   // 【测试】扣住不发车：模拟"还在下载"
            if (Queue.Count == 0) return;
            while (Queue.Count > 0 && InFlightLessThanParallel())
            {
                string resPath = Queue[0];
                Queue.RemoveAt(0);

                string baseUrl = ResolveBaseUrl();
                if (string.IsNullOrEmpty(baseUrl))
                {
                    Finish(resPath, null);
                    continue;
                }

                var http = TakeHttp();
                if (http == null) { Queue.Insert(0, resPath); return; }  // 池满，等下次
                PoolPath[http] = resPath;
                var err = http.Request(BuildUrl(baseUrl, resPath));
                if (err != Error.Ok)
                {
                    PoolPath.Remove(http);
                    Finish(resPath, null);
                }
            }
        }

        private static bool InFlightLessThanParallel() => PoolPath.Count + DecodeQueue.Count < HttpParallel;

        private static HttpRequest TakeHttp()
        {
            Pool.RemoveAll(static h => !GodotObject.IsInstanceValid(h));
            foreach (var h in Pool)
                if (!PoolPath.ContainsKey(h)) return h;
            if (Pool.Count >= HttpParallel) return null;

            var scene = Engine.GetMainLoop() as SceneTree;
            if (scene?.Root == null) return null;

            var node = new HttpRequest
            {
                Timeout = 8.0,
                // 卡图是静态文件，走默认 XHR 即可；不设 UseThreads（Web 端线程开销大于收益）。
            };
            node.RequestCompleted += (result, code, headers, body) => OnHttpDone(node, result, code, body);
            scene.Root.AddChild(node);
            Pool.Add(node);
            return node;
        }

        private static void OnHttpDone(HttpRequest node, long result, long code, byte[] body)
        {
            string resPath = null;
            if (node != null && PoolPath.TryGetValue(node, out var p))
            {
                resPath = p;
                PoolPath.Remove(node);
            }
            if (resPath == null) return;
            if (result != (long)HttpRequest.Result.Success || code != 200 || body == null || body.Length == 0)
            {
                Finish(resPath, null);
                Pump();
                return;
            }
            DecodeQueue.Enqueue((resPath, body));
            if (_decodeTree == null)
            {
                _decodeTree = node.GetTree();
                _decodeTree.ProcessFrame += DecodeNext;
            }
        }

        private static void StopDecoding()
        {
            if (GodotObject.IsInstanceValid(_decodeTree)) _decodeTree.ProcessFrame -= DecodeNext;
            _decodeTree = null;
        }

        private static void DecodeNext()
        {
            if (!DecodeQueue.TryDequeue(out var item)) { StopDecoding(); return; }
            var (resPath, body) = item;
            if (DecodeQueue.Count == 0) StopDecoding();
#if GODOT_WEB && !UWPRO_WEB_RELEASE
            using var artAudit = new FrameAuditSpan("audit.art");
#endif
            Texture2D tex = null;
            try
            {
                using var img = new Image();
                if (img.LoadWebpFromBuffer(body) == Error.Ok && img.GetWidth() > 0)
                {
                    tex = ImageTexture.CreateFromImage(img);
                    if (resPath == BattleCardPlate.ShieldPath) BattleCardPlate.CaptureShield(img);
                }
            }
            catch (Exception e)
            {
                GD.PrintErr($"[CardArtStore] 解码失败 {resPath}：{e.Message}");
            }
            Finish(resPath, tex);
            Pump();
        }

        internal static void Unsubscribe(string path, Action<Texture2D> callback)
        {
            if (path != null && Waiters.TryGetValue(path, out var list))
            {
                list.Remove(callback);
                if (list.Count == 0) Waiters.Remove(path);
            }
        }

        private static void Finish(string resPath, Texture2D tex)
        {
            InFlight.Remove(resPath);
            if (tex != null) Store(resPath, tex);
            else MarkFailed(resPath, "下载/解码失败");

            if (!Waiters.TryGetValue(resPath, out var list)) return;
            Waiters.Remove(resPath);
            foreach (var cb in list) SafeInvoke(cb, tex, resPath);
        }

        private static void SafeInvoke(Action<Texture2D> cb, Texture2D tex, string resPath)
        {
            if (cb == null) return;
            try { cb(tex); }
            catch (Exception e) { GD.PrintErr($"[CardArtStore] 回调异常 {resPath}：{e.Message}"); }
        }
    }
}
