using System;
using Script.IO;
using Script.Net.Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【W-2 · 2026-11-13】Web 端连接地址推导（`GodotWebSocketTransport.BuildUrl`）的回归契约。
    ///
    /// 背景：站点要跑在 `https://{域名}:8443/`（Caddy 终止 TLS，再明文反代到 28950）。
    /// https 页面里连 `ws://120.76.248.92:28950` 会被浏览器按**混合内容**直接拦掉
    /// （控制台报 `Mixed Content: ... insecure WebSocket endpoint`，服务端连一条请求都看不到，
    /// 表现是「大厅一直转圈、服务端日志空白」）；而 `wss://120.76.248.92:28950` 又没 TLS 没证书。
    /// 唯一可行解是**同源** `wss://{当前页面 host}/ws`，让前置代理终止 TLS。
    ///
    /// 本套件钉死四条分支，重点是「https 页面下绝不允许再返回 `ws://`」：
    ///  1. 非 Web / http 页面 → 历史行为 `ws://host:port` 完全不变（桌面与本地自测照旧）；
    ///  2. https 页面 + 默认公共服（<see cref="OnlineDefaults"/> 那对）→ 同源 `wss://{页面 host}/ws`；
    ///  3. https 页面 + 与页面同主机的地址（只端口不同）→ 同源；
    ///  4. https 页面 + 玩家手填的**外部**服务器 → `wss://host:port`（直连，不是 ws://，也不劫持到同源）。
    ///
    /// 反向验证（已手工确认）：把 `BuildUrl` 里 `origin.StartsWith("https://")` 那段整段删掉 ⇒
    /// 用例 2/3/4 全部变红（结果是 `ws://120.76.248.92:28950`），即本契约确实咬住了修复。
    /// </summary>
    public class WebSocketUrlTests : TestRunner
    {
        private const ushort DefaultPort = OnlineDefaults.Port;

        /// <summary>把「页面跑在 origin 上」这件事装进全局钩子，跑完无条件复原（断言失败也不留脏状态）。</summary>
        private static void WithPage(string origin, Action body)
        {
            GodotWebSocketTransport.ForceWebForTests(!string.IsNullOrEmpty(origin), origin);
            try { body(); }
            finally { GodotWebSocketTransport.ForceWebForTests(false, null); }
        }

        // ---------------- 1. 非 Web / http：历史行为不得变 ----------------

        public void Test桌面与无头保持ws直连()
        {
            WithPage(null, () =>
            {
                Assert.AreEqual("ws://127.0.0.1:18950", GodotWebSocketTransport.BuildUrl("127.0.0.1", 18950),
                    "非 Web 平台必须仍是 ws://（桌面直连服务端，不经 TLS）");
                Assert.AreEqual("ws://" + OnlineDefaults.Host + ":" + DefaultPort,
                    GodotWebSocketTransport.BuildUrl(OnlineDefaults.Host, DefaultPort),
                    "非 Web 平台连公共服也必须原样，不得被改写成同源 wss");
            });
        }

        public void Testhttp页面保持ws直连()
        {
            // http 页面不是安全上下文（SAB 本来就用不了），但地址推导也不该被 https 分支污染。
            WithPage("http://120.76.248.92", () =>
            {
                Assert.AreEqual("ws://" + OnlineDefaults.Host + ":" + DefaultPort,
                    GodotWebSocketTransport.BuildUrl(OnlineDefaults.Host, DefaultPort),
                    "http 页面只改 scheme 的判定条件时不得顺带改写 http 场景");
            });
        }

        // ---------------- 2. https + 默认公共服 → 同源 ----------------

        public void Testhttps页面连默认服必须走同源wss()
        {
            WithPage("https://play.example.com:8443", () =>
            {
                Assert.AreEqual("wss://play.example.com:8443/ws",
                    GodotWebSocketTransport.BuildUrl(OnlineDefaults.Host, DefaultPort),
                    "https 页面 + 默认公共服（host 与页面不同）也必须同源，否则玩家不改输入框就连不上");
            });
        }

        public void Testhttps页面无端口时同源不带端口()
        {
            WithPage("https://play.example.com", () =>
            {
                Assert.AreEqual("wss://play.example.com/ws",
                    GodotWebSocketTransport.BuildUrl(OnlineDefaults.Host, DefaultPort),
                    "页面在 443 时同源地址不得画蛇添足补 :0 或 :28950");
            });
        }

        // ---------------- 3. https + 与页面同主机（只换端口）→ 同源 ----------------

        public void Testhttps页面同主机不同端口也算同源()
        {
            WithPage("https://play.example.com:8443", () =>
            {
                Assert.AreEqual("wss://play.example.com:8443/ws",
                    GodotWebSocketTransport.BuildUrl("play.example.com", 28950),
                    "主机名相同即视为同一台（端口不同只是入口不同），必须收敛到页面同源");
            });
        }

        // ---------------- 4. https + 外部服务器 → wss 直连，不得劫持 ----------------

        public void Testhttps页面手填外部服务器走wss直连()
        {
            WithPage("https://play.example.com:8443", () =>
            {
                Assert.AreEqual("wss://other.example.net:28950",
                    GodotWebSocketTransport.BuildUrl("other.example.net", 28950),
                    "玩家手填另一台服务器时不得被改到页面同源（否则等于忽略了他的输入）");
            });
        }

        public void Testhttps页面任何分支都不得返回ws()
        {
            WithPage("https://play.example.com:8443", () =>
            {
                // https 页面里 ws:// 必被浏览器拦，返回它就是"必然连不上"的死路。
                string[] targets = { OnlineDefaults.Host, "play.example.com", "other.example.net", "127.0.0.1" };
                foreach (string t in targets)
                {
                    string url = GodotWebSocketTransport.BuildUrl(t, 28950);
                    Assert.IsTrue(url.StartsWith("wss://", StringComparison.Ordinal),
                        "https 页面下任何目标都只能用 wss://，实际得到：" + url);
                }
            });
        }

        // ---------------- 4b. 旧偏好里的「手填 wss URL」也要收敛（换域名证书后 IP 不在证书范围内） ----------------

        public void Test旧手填IP版wssURL必须收敛同源()
        {
            WithPage("https://play.example.com:8443", () =>
            {
                Assert.AreEqual("wss://play.example.com:8443/ws",
                    GodotWebSocketTransport.BuildUrl("wss://" + OnlineDefaults.Host + ":8443/ws", 8443),
                    "旧 README 让玩家手填的 IP 版 wss 存在本地偏好里；换成域名证书后 IP 不在覆盖范围 ⇒ 必须自动收敛，否则只会「一直转圈」");
            });
        }

        public void Test手填页面域名版wssURL同样收敛()
        {
            WithPage("https://play.example.com:8443", () =>
            {
                Assert.AreEqual("wss://play.example.com:8443/ws",
                    GodotWebSocketTransport.BuildUrl("wss://play.example.com:8443/ws", 8443),
                    "指向本服务器（页面域名）的显式 URL 也收敛到同源，避免路径/端口写法不一致导致的隐性失败");
            });
        }

        // ---------------- 5. 显式 URL 与空值 ----------------

        public void Test显式URL原样返回()
        {
            WithPage("https://play.example.com:8443", () =>
            {
                Assert.AreEqual("wss://x.example.com/custom", GodotWebSocketTransport.BuildUrl("wss://x.example.com/custom", 1),
                    "显式 wss:// URL 必须原样返回（尊重手填，不再拼接）");
                Assert.AreEqual("ws://x.example.com:99", GodotWebSocketTransport.BuildUrl("ws://x.example.com:99", 1),
                    "显式 ws:// URL 同样原样返回（由玩家自担混合内容风险）");
            });
        }

        public void Test空host回退环回地址()
        {
            WithPage(null, () =>
            {
                Assert.AreEqual("ws://127.0.0.1:18950", GodotWebSocketTransport.BuildUrl(null, 18950),
                    "host 为空时退回 127.0.0.1（不得拼出 ws://:18950）");
                Assert.AreEqual("ws://127.0.0.1:18950", GodotWebSocketTransport.BuildUrl("", 18950),
                    "空串同样退回 127.0.0.1");
            });
        }

        /// <summary>
        /// 钩子自身必须可复原：本套件跑完后 `IsWeb` 要回到真实平台判定，
        /// 否则后续套件（`LobbyFlowTests` 等）会被拖进"Web 分支"里、行为全变。
        /// </summary>
        public void Test钩子跑完必须复原()
        {
            WithPage("https://play.example.com:8443", () => { });
            Assert.IsFalse(GodotWebSocketTransport.IsWeb, "钩子复原后 IsWeb 必须回到 false（无头平台）");
            Assert.AreEqual("", GodotWebSocketTransport.PageOrigin, "钩子复原后页面地址必须清空");
        }
    }
}
