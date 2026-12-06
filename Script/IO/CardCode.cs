using System.Text;

namespace Script.IO
{
    /// <summary>
    /// 【卡牌编号文本 · 2026-11-29 用户口径】卡号（`JC001` / `MSJC009` 这类"编号"）的**唯一**文本处理入口。
    ///
    /// 用户口径（PM 面板第 3 条）：
    ///   「卡片编号支持输入少于三个数字，解析命令的时候如果命令输入少于 3 个数字自动补 0，
    ///     例如输入 `JC1` 等效输入 `JC001`。」
    ///
    /// 为什么不做"无条件补到三位"：
    ///   秘社卡的编号是 **两位**（`MSJZ01` / `MSLC02` / `MSCQ03`），无条件补齐会把 `MSJZ02`
    ///   改写成 `MSJZ002`——那是一个不存在的编号，`attach/seal/setassetfromdeck` 会全部解析失败。
    ///   故补齐**只对玩家卡的卡包前缀生效**（`JC/XQ/LC/JZ/WM/XG/CQ/BQ/BH`），
    ///   秘社（`MS*`）与指示物（`TK*`）原样保留。
    ///
    /// 【Web 安全】只用 ASCII 判定与 `StringBuilder`，不碰 ICU。
    /// </summary>
    public static class CardCode
    {
        /// <summary>玩家卡编号里数字段的固定位数（`JC001`）。</summary>
        public const int DigitCount = 3;

        /// <summary>
        /// 九个玩家卡卡包前缀（与卡组编辑器「卡包」下拉一一对应）。
        /// **顺序即下拉顺序**（基础/序曲/洛城/间奏/帷幕/星光/传奇/霸权/霸回）。
        /// </summary>
        public static readonly string[] PackCodes = { "JC", "XQ", "LC", "JZ", "WM", "XG", "CQ", "BQ", "BH" };

        /// <summary>
        /// 编号文本规范化：**仅**当「字母前缀是玩家卡卡包」且「数字段不足 3 位」时左补 0。
        /// 其余一律原样返回（去首尾空白后），保证秘社/指示物/未知写法不被改写。
        /// </summary>
        public static string Normalize(string code)
        {
            if (string.IsNullOrEmpty(code)) return "";
            string t = WebSafeText.TrimAscii(code);
            if (t.Length == 0) return "";

            int split = PrefixLength(t);
            if (split <= 0 || split >= t.Length) return t;      // 纯数字 / 无数字尾 / 纯字母：不动
            int digits = t.Length - split;
            if (digits >= DigitCount) return t;

            string prefix = t.Substring(0, split);
            if (!IsPackPrefix(prefix)) return t;                // 秘社 MS*、指示物 TK* 等：不动

            var sb = new StringBuilder(t.Length + (DigitCount - digits));
            sb.Append(prefix);
            for (int i = digits; i < DigitCount; i++) sb.Append('0');
            sb.Append(t, split, digits);
            return sb.ToString();
        }

        /// <summary>
        /// 从 UID 取编号：`JC001_tonglingmaotouying` → `JC001`，`MSJZ02_xxx` → `MSJZ02`。
        /// 没有下划线（已经是纯编号）时与 <see cref="Normalize"/> 等价。
        /// </summary>
        public static string FromUid(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return "";
            string t = WebSafeText.TrimAscii(uid);
            if (t.Length == 0) return "";
            int us = t.IndexOf('_');
            return Normalize(us > 0 ? t.Substring(0, us) : t);
        }

        /// <summary>该编号的字母前缀是否为玩家卡卡包（序数比较，大小写不敏感）。</summary>
        public static bool IsPackPrefix(string prefix)
        {
            if (string.IsNullOrEmpty(prefix)) return false;
            for (int i = 0; i < PackCodes.Length; i++)
                if (string.Equals(prefix, PackCodes[i], System.StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>该卡包的显示名（`JC` → 基础）；未登记返回 null。</summary>
        public static string PackNameOf(string packCode)
        {
            if (string.IsNullOrEmpty(packCode)) return null;
            for (int i = 0; i < PackCodes.Length; i++)
                if (string.Equals(packCode, PackCodes[i], System.StringComparison.OrdinalIgnoreCase)) return PackNames[i];
            return null;
        }

        /// <summary>卡包显示名（与 <see cref="PackCodes"/> 同序）。</summary>
        public static readonly string[] PackNames =
        {
            "基础", "序曲", "洛城", "间奏", "帷幕", "星光", "传奇", "霸权", "霸回",
        };

        /// <summary>字母前缀长度（`JC001` → 2，`MSJC009` → 4）；首位不是字母则返回 0。</summary>
        private static int PrefixLength(string s)
        {
            int i = 0;
            while (i < s.Length && IsAsciiLetter(s[i])) i++;
            return i;
        }

        private static bool IsAsciiLetter(char c)
            => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
    }
}
