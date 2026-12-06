using System;

namespace Script.Net.Lobby
{
    /// <summary>
    /// 【掉线重连 · 2026-11-05】**昵称解析**：把「主体#后缀」（如 `player#1248`）拆成
    /// 「主体」（游戏内显示用）与「后缀」（身份标识，仅服务端用于重连匹配用）。
    ///
    /// 约定（与需求确认一致）：
    ///  · `#` 是分隔符，**以最后一个 `#` 为界**；`#` 之后的任意内容（可含中文/符号/为空）= 后缀；
    ///  · 后缀**可省略**，也**不要求是数字**（`player`、`player#1248`、`player#A-1` 都合法）；
    ///  · 昵称**不做唯一性**（允许撞名）；重连识别只看「完整昵称逐字符完全一致」（<see cref="SameIdentity"/>）；
    ///  · **游戏内只显示主体**（`#后缀` 不出现），因此展示名生成一律走 <see cref="DisplayOf"/>。
    ///
    /// 为什么把解析集中在这里：昵称会被三处消费（服务端 Hello 校验、房间状态显示名、客户端大厅/房间/战场），
    /// 任何一处各写一份 `Split('#')` 都会在"`#` 在首位 / 多个 `#` / 无后缀"这些边界上分叉。
    ///
    /// 【Web 安全】只用 `LastIndexOf(char)`（序数搜索）与 `StringComparison.Ordinal`，
    /// 不碰 ToLower / 文化敏感比较（见 `Script/IO/WebSafeText.cs` 类头）。
    /// </summary>
    public static class Nickname
    {
        /// <summary>分隔符（半角 #）。全角 `＃` **不**当分隔符：玩家输入全角时整体视为主体，避免"看起来像后缀却没生效"的困惑。</summary>
        public const char Separator = '#';

        /// <summary>
        /// 拆分完整昵称为「主体」与「后缀」。
        /// 规则：取**最后一个** `#`；若 `#` 不存在、位于下标 0、或剥离后主体为空，则整体视为主体、后缀为空。
        /// </summary>
        public static void Split(string raw, out string display, out string suffix)
        {
            display = raw ?? string.Empty;
            suffix = string.Empty;
            if (display.Length == 0) return;

            int idx = display.LastIndexOf(Separator);
            if (idx <= 0) return;                    // 无 # / # 在首位：整体视为主体

            string head = display.Substring(0, idx);
            if (head.Length == 0) return;
            // 尾部 `#`（`player#`）视为"无后缀"，且把尾巴去掉，避免显示名里挂一个孤零零的 `#`
            suffix = idx == display.Length - 1 ? string.Empty : display.Substring(idx + 1);
            display = head;
        }

        /// <summary>取游戏内显示用的主体（`#后缀` 一律不出现）。</summary>
        public static string DisplayOf(string raw)
        {
            Split(raw, out string display, out _);
            return display;
        }

        /// <summary>取后缀（无后缀返回空串；服务端重连匹配/日志用，**不下发给对手客户端**）。</summary>
        public static string SuffixOf(string raw)
        {
            Split(raw, out _, out string suffix);
            return suffix;
        }

        /// <summary>
        /// 昵称合法性：非空、首尾 ASCII 空白裁掉后长度 1..<paramref name="maxLen"/>。
        /// 长度按**完整昵称**（含后缀）计算 —— 与玩家看到的输入框长度一致。
        /// </summary>
        public static bool IsValid(string raw, int maxLen)
        {
            if (Script.IO.WebSafeText.IsNullOrWhiteSpaceAscii(raw)) return false;
            string trimmed = Script.IO.WebSafeText.TrimAscii(raw);
            if (trimmed.Length == 0) return false;
            if (maxLen > 0 && trimmed.Length > maxLen) return false;
            Split(trimmed, out string display, out _);
            return !Script.IO.WebSafeText.IsNullOrWhiteSpaceAscii(display);
        }

        /// <summary>规范化（裁掉首尾 ASCII 空白）；不改变内部字符，保证"完全一致"比较的语义稳定。</summary>
        public static string Normalize(string raw)
            => Script.IO.WebSafeText.TrimAscii(raw ?? string.Empty);

        /// <summary>
        /// 重连身份判据：**完整昵称逐字符完全一致**（含后缀、区分大小写）。
        /// 刻意不做忽略大小写/去空白：需求是"完全一致才能重连"，宽松比较会让 `Player#1248` 顶掉 `player#1248`。
        /// </summary>
        public static bool SameIdentity(string a, string b)
            => !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.Ordinal);
    }
}
