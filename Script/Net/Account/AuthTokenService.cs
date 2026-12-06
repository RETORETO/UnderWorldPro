using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Script.Net.Account
{
    /// <summary>
    /// 【账号 · A2】**登录令牌签发/校验**（无状态 HMAC，服务端不存 token 表）。
    ///
    /// 为什么无状态：这台服务器会**频繁重启**（部署、改配置、内存吃紧）。若 token 存内存，
    /// 每次重启全员掉登录；若存库，又要为"过期清理"维护一张表。HMAC 签名令牌只需要一个**密钥文件**，
    /// 重启后仍能验，且天然不需要清理（过期时间写在令牌里）。
    ///
    /// 令牌格式：`v1.<base64url(payload)>.<base64url(hmac)>`
    ///   payload = `accountId|expUnix`（accountId 本身不含 `|`，故无需转义）
    ///   hmac    = HMAC-SHA256(key, "v1." + base64url(payload))
    ///
    /// 纪律：
    ///  · 校验一律 `FixedTimeEquals`；
    ///  · 过期判断用服务端时钟，不信任客户端；
    ///  · 密钥文件（`token.key`，32 字节随机）**一旦丢失所有令牌失效** —— 表现为"玩家要重新登录一次"，
    ///    不丢数据，故可接受；但备份时应当带上（见部署脚本）。
    /// </summary>
    public sealed class AuthTokenService
    {
        /// <summary>默认有效期：180 天。“游客绑定”之后玩家很少重登，长一点少打扰。</summary>
        public const int DefaultTtlSeconds = 180 * 24 * 3600;

        public const int KeyBytes = 32;
        private const string VersionPrefix = "v1";

        private readonly byte[] _key;

        /// <summary>令牌有效期（秒）；0 或负数按 <see cref="DefaultTtlSeconds"/>。</summary>
        public int TtlSeconds { get; set; } = DefaultTtlSeconds;

        public AuthTokenService(byte[] key)
        {
            if (key == null || key.Length < 16)
                throw new ArgumentException("HMAC 密钥至少 16 字节", nameof(key));
            _key = key;
        }

        /// <summary>
        /// 从磁盘加载密钥；不存在则生成并写入（权限尽量收紧到 600）。
        /// 写失败**不抛异常**：宁可本次运行用内存密钥（重启后玩家重登），也不让服务端起不来。
        /// </summary>
        public static AuthTokenService LoadOrCreate(string keyPath)
        {
            if (string.IsNullOrEmpty(keyPath)) return new AuthTokenService(RandomNumberGenerator.GetBytes(KeyBytes));

            try
            {
                if (File.Exists(keyPath))
                {
                    byte[] existing = File.ReadAllBytes(keyPath);
                    if (existing.Length >= 16) return new AuthTokenService(existing);
                }
            }
            catch (Exception)
            {
                // 读失败（权限/损坏）走重新生成；不阻塞启动
            }

            byte[] fresh = RandomNumberGenerator.GetBytes(KeyBytes);
            try
            {
                string dir = Path.GetDirectoryName(keyPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllBytes(keyPath, fresh);
                TryRestrictPermissions(keyPath);
            }
            catch (Exception)
            {
                // 写失败：本次运行仍可用（内存密钥）
            }
            return new AuthTokenService(fresh);
        }

        /// <summary>签发令牌。</summary>
        public string Issue(string accountId, long nowUnixSeconds)
        {
            if (string.IsNullOrEmpty(accountId)) return null;
            long ttl = TtlSeconds > 0 ? TtlSeconds : DefaultTtlSeconds;
            string payload = accountId + "|" + (nowUnixSeconds + ttl);
            string body = VersionPrefix + "." + Base64Url(Encoding.UTF8.GetBytes(payload));
            return body + "." + Base64Url(Sign(body));
        }

        /// <summary>
        /// 校验令牌。成功返回 true 并给出 accountId。
        /// 任何异常（格式/签名/过期）一律 false，不抛。
        /// </summary>
        public bool TryValidate(string token, long nowUnixSeconds, out string accountId)
        {
            accountId = null;
            if (string.IsNullOrEmpty(token)) return false;

            string[] parts = token.Split('.');
            if (parts.Length != 3) return false;
            if (!string.Equals(parts[0], VersionPrefix, StringComparison.Ordinal)) return false;

            string body = parts[0] + "." + parts[1];
            byte[] givenSig = FromBase64Url(parts[2]);
            if (givenSig == null || givenSig.Length == 0) return false;

            byte[] expectedSig = Sign(body);
            if (!CryptographicOperations.FixedTimeEquals(givenSig, expectedSig)) return false;

            byte[] payloadBytes = FromBase64Url(parts[1]);
            if (payloadBytes == null) return false;
            string payload;
            try { payload = Encoding.UTF8.GetString(payloadBytes); }
            catch (Exception) { return false; }

            int bar = payload.LastIndexOf('|');
            if (bar <= 0 || bar >= payload.Length - 1) return false;
            string id = payload.Substring(0, bar);
            if (!long.TryParse(payload.Substring(bar + 1), out long exp)) return false;
            if (exp <= nowUnixSeconds) return false;   // 已过期

            accountId = id;
            return true;
        }

        private byte[] Sign(string body)
        {
            using var hmac = new HMACSHA256(_key);
            return hmac.ComputeHash(Encoding.UTF8.GetBytes(body));
        }

        private static string Base64Url(byte[] data)
            => Convert.ToBase64String(data).Replace('+', '-').Replace('/', '_').TrimEnd('=');

        private static byte[] FromBase64Url(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            string b64 = s.Replace('-', '+').Replace('_', '/');
            switch (b64.Length % 4)
            {
                case 2: b64 += "=="; break;
                case 3: b64 += "="; break;
                case 1: return null;
            }
            try { return Convert.FromBase64String(b64); }
            catch (FormatException) { return null; }
        }

        /// <summary>尽力把密钥文件权限收到 600（Windows 上该 API 会抛，忽略即可）。</summary>
        private static void TryRestrictPermissions(string path)
        {
            try
            {
                if (Environment.OSVersion.Platform == PlatformID.Win32NT) return;
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch (Exception) { /* 非致命 */ }
        }
    }
}
