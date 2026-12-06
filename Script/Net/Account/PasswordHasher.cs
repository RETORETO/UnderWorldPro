using System;
using System.Security.Cryptography;
using System.Text;

namespace Script.Net.Account
{
    /// <summary>
    /// 【账号 · A1】**密码哈希**（PBKDF2-HMAC-SHA256，自带 salt 与迭代数）。
    ///
    /// 存储格式：`pbkdf2$sha256${迭代数}${base64(salt)}${base64(hash)}`
    ///  —— 迭代数**必须入档**，否则以后想提高强度就得让所有人重设密码；
    ///     读到旧迭代数的记录时校验通过即可顺手上调（见 <see cref="Verify"/> 的 `needsRehash`）。
    ///
    /// 纪律：
    ///  · 绝不存明文、绝不用裸 MD5/SHA1/SHA256（加盐单轮 PBKDF2 之外的裸哈希都挡不住彩虹表与 GPU 爆破）；
    ///  · 比较一律走 <see cref="CryptographicOperations.FixedTimeEquals"/>，不用 `==`（防时序侧信道）；
    ///  · 本类是**纯托管**的：服务端算，客户端不参与（客户端只发明文密码走 https/wss）。
    ///
    /// 迭代数取 210000（OWASP 2023 对 PBKDF2-HMAC-SHA256 的建议下限）。
    /// 2 核小服上单次约 60–120ms；登录是低频动作，这个代价换的是离线爆破成本。
    /// </summary>
    public static class PasswordHasher
    {
        public const int DefaultIterations = 210000;

        /// <summary>低于这个迭代数的记录，校验通过后应当重算一遍（见 `Verify` 的返回值）。</summary>
        public const int MinAcceptableIterations = 100000;

        private const int SaltBytes = 16;
        private const int HashBytes = 32;
        private const string Prefix = "pbkdf2$sha256$";

        /// <summary>生成一条可入库的哈希字符串。空密码在此**不做**策略校验（由上层按策略拒绝）。</summary>
        public static string Hash(string password, int iterations = DefaultIterations)
        {
            if (password == null) throw new ArgumentNullException(nameof(password));
            if (iterations < 1) iterations = DefaultIterations;

            byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
            byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, HashBytes);

            return Prefix + iterations + "$" + ToBase64(salt) + "$" + ToBase64(hash);
        }

        /// <summary>
        /// 校验密码。`needsRehash` 为 true 表示“这条记录用的是旧的/偏低的迭代数”，
        /// 调用方应趁机用 <see cref="Hash"/> 重算并落盘（用户无感）。
        /// 任何格式异常一律返回 false（当作密码不对，绝不把异常抛给调用方 —— 登录接口不该因脏数据 500）。
        /// </summary>
        public static bool Verify(string password, string stored, out bool needsRehash)
        {
            needsRehash = false;
            if (password == null || string.IsNullOrEmpty(stored)) return false;
            if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return false;

            string rest = stored.Substring(Prefix.Length);
            string[] parts = rest.Split('$');
            if (parts.Length != 3) return false;

            if (!int.TryParse(parts[0], out int iterations) || iterations < 1) return false;
            byte[] salt = FromBase64(parts[1]);
            byte[] expected = FromBase64(parts[2]);
            if (salt == null || expected == null || salt.Length == 0 || expected.Length == 0) return false;

            byte[] actual;
            try
            {
                actual = Rfc2898DeriveBytes.Pbkdf2(
                    Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            }
            catch (Exception)
            {
                // 极端迭代数（脏数据写进了 20 亿）可能触发 OOM/超时：当作校验失败，不打异常栈刷屏
                return false;
            }

            bool ok = CryptographicOperations.FixedTimeEquals(actual, expected);
            if (ok) needsRehash = iterations < DefaultIterations || iterations < MinAcceptableIterations;
            return ok;
        }

        private static string ToBase64(byte[] data) => Convert.ToBase64String(data);
        private static byte[] FromBase64(string s)
        {
            try { return Convert.FromBase64String(s); }
            catch (FormatException) { return null; }
        }
    }
}
