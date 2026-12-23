using System.Collections.Generic;
using System.Text;
using Godot;
using Script.Data.Cards;
using Script.IO;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【A-2 / W2 · 2026-11-08】卡图外置 + 按需拉取的回归契约。
    ///
    /// 背景：A-1b 之后卡图占 `index.pck` 43.5MB（pck 共 95.2MB），Web 首屏必须一口气下完。
    /// A-2 把三棵卡图子树移出 pck，导出后落到静态目录 `art/`，运行时由 `CardArtStore`
    /// 按需 HTTP 取；编辑器 / 桌面版 / 无头测试仍走 `ResourceLoader` 同步路径（行为不变）。
    ///
    /// 本套件钉死四件事：
    ///  1. `BuildUrl` 拼接规则（纯函数：尾斜杠、`res://` 前缀、空值）；
    ///  2. 取不到图时**返回 null 不抛异常**（Web 端未捕获异常 = wasm abort，游戏直接崩）；
    ///  3. 缓存语义：同一路径两次拿到**同一个**纹理实例、`Request` 命中时同步回调；
    ///  4. 源码契约：卡图加载**不得绕过** `CardArtStore` 直接 `ResourceLoader.Load&lt;Texture2D&gt;`，
    ///     且 Web 导出预设必须把三棵卡图子树排除在 pck 之外（否则"外置"根本没发生、白忙）。
    /// </summary>
    public class CardArtStoreTests : TestRunner
    {
        private const string ArtRoot = "res://Cards/Image/";

        /// <summary>Web 导出预设必须排除的三棵子树（与 `导出Web版.ps1` 的 5.5 步对应）。</summary>
        private static readonly string[] WebExcludedArtDirs =
        {
            "Cards/Image/PlayerCards/*",
            "Cards/Image/CouncilCards/*",
            "Cards/Image/AreaCards/*",
        };

        /// <summary>
        /// 每个 UI 文件里**允许**保留的 `ResourceLoader.Load&lt;Texture2D&gt;` 次数。
        /// 卡背（`Assets/CardBacks/card_back.jpg`）与背景图仍在 pck 内、量小且不需要按需拉，保留直接加载；
        /// 除此之外**一律 0** —— 多出来的那处就是"绕过 CardArtStore 的卡图加载"，
        /// 它在 Web 上表现为"这张卡永远空白"（没有报错，最难查）。
        /// </summary>
        private static readonly Dictionary<string, int> AllowedDirectLoads = new()
        {
            ["res://Script/UI/CardUI.cs"] = 1,              // CardBack.jpg
            ["res://Script/UI/AreaCardUI.cs"] = 1,          // CardBack.jpg
            ["res://Script/UI/DeckBuilder.cs"] = 1,         // CardBack.jpg
            ["res://Script/UI/GhostCard.cs"] = 1,           // CardBack.jpg
            ["res://Script/UI/BackdropHelper.cs"] = 2,      // 战场背景图
            ["res://Script/UI/CouncilCardUI.cs"] = 0,
            ["res://Script/UI/CardHoverPreview.cs"] = 0,
            ["res://Script/UI/StackEntryUI.cs"] = 0,
            ["res://Script/UI/TriggerEntryUI.cs"] = 0,
            ["res://Script/UI/PublicRevealToast.cs"] = 0,
            ["res://Script/UI/ArenaOl.cs"] = 0,
        };

        // ---------------- 1. URL 拼接（纯函数） ----------------

        public void TestBuildUrl()
        {
            Assert.AreEqual(
                "http://127.0.0.1:8080/art/Cards/Image/PlayerCards/JC/JC001.webp",
                CardArtStore.BuildUrl("http://127.0.0.1:8080", "res://Cards/Image/PlayerCards/JC/JC001.webp"),
                "基址无尾斜杠时必须自动补一个");

            Assert.AreEqual(
                "http://127.0.0.1:8080/game/art/Cards/Image/AreaCards/DQ001.webp",
                CardArtStore.BuildUrl("http://127.0.0.1:8080/game/", "res://Cards/Image/AreaCards/DQ001.webp"),
                "基址有尾斜杠时不得拼出 //");

            Assert.AreEqual(
                "art/Cards/Image/a.webp",
                CardArtStore.BuildUrl(null, "res://Cards/Image/a.webp"),
                "基址为空时只返回相对路径（不得抛异常；实际下载前 ResolveBaseUrl 会拦下并跳过）");

            Assert.IsNull(CardArtStore.BuildUrl("http://x/", ""), "空路径返回 null");
            Assert.IsNull(CardArtStore.BuildUrl("http://x/", null), "null 路径返回 null");

            // 没有 res:// 前缀的裸路径也要能拼（快照里的 SourceArtPath 可能已被裁剪）
            Assert.AreEqual(
                "http://x/art/Cards/Image/a.webp",
                CardArtStore.BuildUrl("http://x/", "Cards/Image/a.webp"),
                "裸路径按原样拼到 art/ 之后");
        }

        // ---------------- 2. 取不到不抛 ----------------

        public void TestGetMissingReturnsNullNoThrow()
        {
            CardArtStore.Clear();
            Texture2D tex = null;
            string err = null;
            try
            {
                tex = CardArtStore.Get("res://Cards/Image/PlayerCards/ZZ/ZZ999_buCunZai.webp");
            }
            catch (System.Exception e) { err = e.Message; }

            Assert.IsNull(err, $"取不到卡图不得抛异常（Web 端未捕获异常会 abort 整个 wasm）：{err}");
            Assert.IsNull(tex, "不存在的卡图必须返回 null，让调用方显示占位");
            Assert.IsTrue(CardArtStore.CachedCount == 0, "失败路径不得写进纹理缓存");
        }

        public void Test共享下载只计一次且能单独撤销回调()
        {
            const string path = "res://Cards/Image/PlayerCards/ZZ/test.webp";
            CardArtStore.Clear();
            CardArtStore.ForceWebForTests(true, "https://example.invalid", true, true);
            try
            {
                int cancelled = 0, delivered = 0;
                System.Action<Texture2D> callback = _ => cancelled++;
                CardArtStore.Request(path, callback);
                CardArtStore.Request(path, _ => delivered++);
                Assert.AreEqual(1, CardArtStore.PendingCount);
                CardArtStore.Unsubscribe(path, callback);
                using var texture = new ImageTexture();
                CardArtStore.DeliverForTests(path, texture);
                Assert.AreEqual(0, cancelled);
                Assert.AreEqual(1, delivered);
                Assert.AreEqual(0, CardArtStore.PendingCount);
            }
            finally { CardArtStore.Clear(); }
        }

        public void TestGetNullOrEmptyIsSafe()
        {
            CardArtStore.Clear();
            Assert.IsNull(CardArtStore.Get(null), "null 路径返回 null");
            Assert.IsNull(CardArtStore.Get(""), "空路径返回 null");
        }

        // ---------------- 3. 缓存 + 同步回调 ----------------

        public void TestCacheEvictsColdArtWithoutInvalidatingDisplayedTextures()
        {
            var cache = new CardArtStore.ArtCache();
            using var a = new PlaceholderTexture2D { Size = new Vector2(4, 4) };
            using var b = new PlaceholderTexture2D { Size = new Vector2(4, 4) };
            using var c = new PlaceholderTexture2D { Size = new Vector2(4, 4) };
            cache.Store("a", a, 128);
            cache.Store("b", b, 128);
            Assert.IsTrue(ReferenceEquals(a, cache.Get("a")));
            cache.Store("c", c, 128);
            Assert.IsNull(cache.Get("b"));
            Assert.IsTrue(GodotObject.IsInstanceValid(b));
            Assert.AreEqual(128L, cache.Bytes);
            cache.Store("a", c, 32);
            Assert.AreEqual(1, cache.Count);
            Assert.AreEqual(64L, cache.Bytes);
            Assert.IsTrue(ReferenceEquals(c, cache.Get("a")));
            cache.Clear();
            Assert.AreEqual(0L, cache.Bytes);
        }

        public void TestCacheReturnsSameInstance()
        {
            CardArtStore.Clear();
            Assert.IsTrue(CardSearchIndex.EnsureLoaded(), "卡池索引必须可加载");
            Assert.IsTrue(CardSearchIndex.Count > 0, "卡池索引不得为空");

            string path = CardArtPath.ForPlayer(CardSearchIndex.Cards[0].UID);
            Assert.IsTrue(ResourceLoader.Exists(path), $"前提：该卡图必须存在（{path}）");

            var a = CardArtStore.Get(path);
            var b = CardArtStore.Get(path);
            Assert.IsNotNull(a, "存在的卡图必须能取到");
            Assert.IsTrue(ReferenceEquals(a, b),
                "同一路径两次取图必须是同一个纹理实例（不得重复解码）");
            Assert.IsTrue(CardArtStore.CachedCount >= 1, "取到的图必须进缓存");
        }

        public void TestRequestHitsCacheSynchronously()
        {            CardArtStore.Clear();
            string path = CardArtPath.ForPlayer(CardSearchIndex.Cards[0].UID);

            int calls = 0;
            Texture2D got = null;
            CardArtStore.Request(path, t => { calls++; got = t; });

            Assert.AreEqual(1, calls, "缓存/可同步加载时，回调必须在 Request 返回前就执行（调用方据此写一套代码即可）");
            Assert.IsNotNull(got, "同步回调必须带纹理");

            // 再请求一次也必须立刻回调（命中缓存）
            calls = 0;
            CardArtStore.Request(path, _ => calls++);
            Assert.AreEqual(1, calls, "第二次请求仍应同步回调");
        }

        // ---------------- 4. Web 分支：只排队、绝不互调递归 ----------------

        /// <summary>
        /// 🔴 2026-11-08 Web 真机事故的守门：`Get` 与 `Request` **互相调用** ⇒
        /// `Get → Request → Get → …` 无限递归，栈溢出直接把 wasm 打成 FATAL（进卡组编辑 /
        /// 一进对局就崩，主菜单看不出问题因为不需要卡面）。
        ///
        /// 做法：用 `ForceWebForTests` 把"Web + 包里没有"这条分支真的跑一遍，但把基址置空
        /// （`Pump` 会在建 `HTTPRequest` 节点之前就判失败）——测试不该真发网络请求，
        /// 也不该在场景装配期 `add_child`。
        /// </summary>
        public void TestWebBranchFailsWithoutRecursing()
        {
            CardArtStore.Clear();
            CardArtStore.ForceWebForTests(true, "");   // Web 但基址推导失败

            string err = null;
            Texture2D tex = null;
            try { tex = CardArtStore.Get("res://Cards/Image/PlayerCards/ZZ/ZZ999_buCunZai.webp"); }
            catch (System.Exception e) { err = e.Message; }

            Assert.IsNull(err, "Web 分支不得抛异常（旧实现这里会 Get↔Request 无限递归 → 栈溢出）：" + err);
            Assert.IsNull(tex, "Web 上第一次取图必然 null（要等异步下载）");
            Assert.AreEqual(0, CardArtStore.CachedCount, "没下载成功不得写进纹理缓存");

            int calls = 0;
            string reqErr = null;
            try { CardArtStore.Request("res://Cards/Image/PlayerCards/ZZ/ZZ998_buCunZai.webp", _ => calls++); }
            catch (System.Exception e) { reqErr = e.Message; }

            Assert.IsNull(reqErr, "Web 分支 Request 不得抛异常：" + reqErr);
            Assert.IsTrue(calls <= 1, "回调最多触发一次（下载失败时以 null 回调）");

            CardArtStore.ForceWebForTests(false, null);
            CardArtStore.Clear();
        }

        /// <summary>Web 基址推导失败（`JavaScriptBridge` 不可用）时也必须只判失败，不得递归。</summary>
        public void TestWebWithoutBaseUrlFailsSafely()
        {
            CardArtStore.Clear();
            CardArtStore.ForceWebForTests(true, "");

            string err = null;
            try { CardArtStore.Get("res://Cards/Image/PlayerCards/ZZ/ZZ998_buCunZai.webp"); }
            catch (System.Exception e) { err = e.Message; }

            Assert.IsNull(err, "基址为空时 Get 不得抛异常：" + err);

            CardArtStore.ForceWebForTests(false, null);
            CardArtStore.Clear();
        }

        /// <summary>
        /// 源码契约：`Get` 与 `Request` 两个公开入口之间不得互相调用。
        /// 这条比行为用例更早报警（行为用例要真跑进 Web 分支才红）。
        /// </summary>
        public void TestGetRequestNotMutuallyRecursive()
        {
            string src = StripCommentLines(Read("res://Script/UI/CardArtStore.cs"));
            Assert.IsTrue(src.Length > 0, "读不到 CardArtStore.cs");

            int getAt = src.IndexOf("public static Texture2D Get(", System.StringComparison.Ordinal);
            int reqAt = src.IndexOf("public static void Request(", System.StringComparison.Ordinal);
            int bindAt = src.IndexOf("public static void Bind(", System.StringComparison.Ordinal);
            Assert.IsTrue(getAt > 0 && reqAt > getAt && bindAt > reqAt,
                "CardArtStore 的方法排列变了，本用例需同步调整（要求 Get → Request → Bind 顺序）");

            string getBody = src.Substring(getAt, reqAt - getAt);
            string reqBody = src.Substring(reqAt, bindAt - reqAt);

            Assert.IsTrue(getBody.IndexOf("Request(", System.StringComparison.Ordinal) < 0,
                "Get 不得调用 Request —— Web 上两者互调会无限递归、栈溢出崩掉整个游戏");
            Assert.IsTrue(reqBody.IndexOf("Get(", System.StringComparison.Ordinal) < 0,
                "Request 不得调用 Get —— 同上；两者都必须只走 TryGetSync + Enqueue");
        }

        // ---------------- 5. 源码契约 ----------------

        public void TestNoDirectCardArtLoad()
        {
            var offenders = new List<string>();
            foreach (var kv in AllowedDirectLoads)
            {
                string src = StripCommentLines(Read(kv.Key));
                if (src.Length == 0) { offenders.Add($"{kv.Key} → 读不到源码"); continue; }
                int hits = CountOccurrences(src, "ResourceLoader.Load<Texture2D>(");
                if (hits > kv.Value)
                {
                    offenders.Add($"{kv.Key} 有 {hits} 处直接加载（允许 {kv.Value}）");
                }
            }

            Assert.AreEqual(0, offenders.Count,
                "卡图加载必须走 CardArtStore（绕过它的那处在 Web 上会永远空白）："
                + string.Join(" | ", offenders));
        }

        public void TestWebPresetPacksNoCardArt()
        {
            string cfg = Read("res://export_presets.cfg");
            Assert.IsTrue(cfg.Length > 0, "读不到 export_presets.cfg");

            int webPresetAt = cfg.IndexOf("name=\"Web\"", System.StringComparison.Ordinal);
            Assert.IsTrue(webPresetAt > 0, "找不到 Web 导出预设");

            // Web 预设的 exclude_filter 在本预设块内（下一个 [preset.N] 之前）
            int nextPreset = cfg.IndexOf("[preset.", webPresetAt, System.StringComparison.Ordinal);
            string block = nextPreset > 0 ? cfg.Substring(webPresetAt, nextPreset - webPresetAt)
                                          : cfg.Substring(webPresetAt);

            var missing = new List<string>();
            foreach (string dir in WebExcludedArtDirs)
                if (!block.Contains(dir, System.StringComparison.Ordinal)) missing.Add(dir);

            Assert.AreEqual(0, missing.Count,
                "Web 预设的 exclude_filter 必须排除卡图子树（否则卡图仍被打进 pck，A-2 等于没做）："
                + string.Join(" | ", missing));
        }

        /// <summary>
        /// 反证：卡图目录里的 `.webp` 总量必须与"外置后要复制的张数"对得上，
        /// 防止有人把卡图挪走了却忘了同步导出脚本（Web 版会缺图且无报错）。
        /// </summary>
        public void TestArtFilesExistForAllIndexedCards()
        {
            Assert.IsTrue(CardSearchIndex.EnsureLoaded(), "卡池索引必须可加载");
            // 这里只钉"存在性"，完整性由 CardArtWebpTests 负责；本用例是给 A-2 的导出步骤兜底。
            string sample = CardArtPath.ForPlayer(CardSearchIndex.Cards[CardSearchIndex.Count / 2].UID);
            Assert.IsTrue(ResourceLoader.Exists(sample), $"中位样本卡图必须存在：{sample}");
        }

        // ---------------- helpers ----------------

        private static string Read(string resRelative)
        {
            using var f = FileAccess.Open(resRelative, FileAccess.ModeFlags.Read);
            return f == null ? "" : f.GetAsText();
        }

        private static int CountOccurrences(string src, string token)
        {
            int n = 0, at = 0;
            while (true)
            {
                int hit = src.IndexOf(token, at, System.StringComparison.Ordinal);
                if (hit < 0) return n;
                n++;
                at = hit + token.Length;
            }
        }

        private static string StripCommentLines(string src)
        {
            var sb = new StringBuilder(src.Length);
            foreach (var line in src.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", System.StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }
    }
}
