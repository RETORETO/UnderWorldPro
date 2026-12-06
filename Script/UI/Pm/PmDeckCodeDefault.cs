using System;

namespace Script.UI.Pm
{
    /// <summary>
    /// 【PM 面板 · 2026-11-29 用户口径】「找牌」卡号槽默认值的**取数口径**：
    /// 「抽卡命令的找卡输入框默认输入卡组内第一张卡的模板编号（例如 JC001）」。
    ///
    /// 为什么不在快照里取"牌库顶那张"：
    ///   牌库对**双方**都隐藏（`SnapshotFilter.IsHiddenFor`：`Zone == Deck` 恒真），客户端拿到的
    ///   牌库条目连 `TemplateUid` 都是 null ⇒ 战场上根本读不到"第一张是什么牌"。
    ///   （唯一例外是 LC001 西比尔的 `DeckTopPeek`，那种情况由 `ArenaOl` 优先用真顶牌。）
    /// 故这里退回**本场卡组文件**：取 `cards[0]` 的模板路径 → 文件名 → 编号（`JC001`）。
    /// 对调试面板而言这已经够用：填进去的编号一定在卡组里，点「执行」就能取出那张牌。
    ///
    /// 取哪个卡组：与房间页/编辑页同源（<see cref="Script.IO.DeckSelection.ResolveForUi"/>）——
    /// 用户刚选过的卡组优先，否则用"上次使用/内置默认"。
    ///
    /// 【Web 安全】只走 `FileAccess`（`DeckListLoader`）+ ASCII 文本处理，不碰 ICU。
    /// </summary>
    public static class PmDeckCodeDefault
    {
        private static bool _tried;
        private static string _path;
        private static string _code;

        /// <summary>当前卡组第一张卡的模板编号（`JC001`）；取不到返回 null。结果按卡组路径缓存。</summary>
        public static string Resolve()
        {
            string path;
            try
            {
                path = Script.IO.DeckSelection.ResolveForUi();
                if (string.IsNullOrEmpty(path)) path = Script.IO.DeckSelection.ResolveDefault();
            }
            catch (Exception)
            {
                // 偏好/目录不可读时不要让 PM 面板建不出来：这条纯属"默认值"锦上添花
                return null;
            }

            if (_tried && string.Equals(path, _path, StringComparison.Ordinal)) return _code;
            _tried = true;
            _path = path;
            _code = ReadFirstCardCode(path);
            return _code;
        }

        /// <summary>测试观测口：清掉缓存（换卡组后重新解析）。</summary>
        internal static void ResetCache()
        {
            _tried = false;
            _path = null;
            _code = null;
        }

        private static string ReadFirstCardCode(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var deck = Script.IO.DeckListLoader.Load(path);
            if (deck?.Cards == null || deck.Cards.Count == 0) return null;

            string templatePath = deck.Cards[0]?.TemplatePath;
            if (string.IsNullOrEmpty(templatePath)) return null;

            int slash = templatePath.LastIndexOf('/');
            string file = slash >= 0 ? templatePath.Substring(slash + 1) : templatePath;
            if (file.EndsWith(".tres", StringComparison.Ordinal))
                file = file.Substring(0, file.Length - 5);
            // `JC001_tonglingmaotouying` → `JC001`（`CardCode` 负责位数补齐/秘社编号不被改写）
            return Script.IO.CardCode.FromUid(file);
        }
    }
}
