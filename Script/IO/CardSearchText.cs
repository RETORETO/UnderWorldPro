using System.Text;

namespace Script.IO
{
    /// <summary>
    /// 【卡池检索文本 · 2026-11-29 用户口径】顶部搜索框的"全字段全文"拼装器。
    ///
    /// 用户口径（卡组编辑器第 1 条）：
    ///   「顶部搜索框不再只搜卡名——卡号、副卡名、类别、领域、颜色、组织、子类别、效果文、编号，
    ///     只要有匹配的文字都算命中；空格隔开多个条件，多个条件之间是与关系。」
    ///
    /// 实现：把每张卡的这些字段**折成一段小写文本**（构建索引时做一次），
    /// 搜索时每个词只要 `blob.Contains(词)` 即命中某条，多个词之间 AND。
    /// 这样"任意字段包含任意词"天然成立，不必为 9 个字段各写一条匹配分支。
    ///
    /// 字段来源与口径：
    ///   · 卡号 / 编号 —— `FileStem`（含编号与拼音，如 `jc001_tonglingmaotouying`）；
    ///   · 卡名 / 副卡名 / 子类别 / 组织 / 效果文 —— 印刷文本原样；
    ///   · 类别 / 领域 / 颜色 —— 枚举值翻成**中文名**后再拼进来（搜"角色""心灵""红"都能命中）。
    ///
    /// 【Web 安全】只做 ASCII 折叠与 `StringBuilder` 拼接，不碰 ICU / 文化敏感 API。
    /// </summary>
    public static class CardSearchText
    {
        /// <summary>类别位序对应的中文名（下标＝位偏移，与 `CardCategory` 一致）。</summary>
        public static readonly string[] CategoryNames = { "角色", "事务", "附属", "任务", "地区", "指示物" };

        /// <summary>颜色枚举序对应的中文名（与 `CardColor` 同序：棕黄白绿灰紫蓝黑红）。</summary>
        public static readonly string[] ColorNames = { "棕", "黄", "白", "绿", "灰", "紫", "蓝", "黑", "红" };

        /// <summary>领域枚举序对应的中文名（与 `MagicDomain` 同序：心灵神圣星空死亡鲜血）。</summary>
        public static readonly string[] DomainNames = { "心灵", "神圣", "星空", "死亡", "鲜血" };

        /// <summary>
        /// 把一条索引条目拼成"全字段检索文本"（已 ASCII 折叠、词间用空格分隔）。
        /// **只追加上下文，不做去重**：重复片段不影响子串命中，反而省一次哈希。
        /// </summary>
        public static string BuildBlob(Script.Net.DeckSearchIndexEntry e)
        {
            if (e == null) return "";
            var sb = new StringBuilder(96);

            Append(sb, e.FileStem);
            Append(sb, e.UID);
            Append(sb, e.CardName);
            Append(sb, e.SubCardName);
            Append(sb, e.Organization);
            Append(sb, e.EffectText);

            if (e.SubCategories != null)
                for (int i = 0; i < e.SubCategories.Count; i++) Append(sb, e.SubCategories[i]);

            // 类别：位掩码逐位翻中文名（复合卡两段都拼进来，"角色""附属"都能搜到）
            int mask = e.CategoryFlagValue;
            for (int bit = 0; bit < CategoryNames.Length; bit++)
                if ((mask & (1 << bit)) != 0) Append(sb, CategoryNames[bit]);

            if (e.MagicDomains != null)
                for (int i = 0; i < e.MagicDomains.Count; i++)
                {
                    int d = e.MagicDomains[i];
                    if (d >= 0 && d < DomainNames.Length) Append(sb, DomainNames[d]);
                }

            if (e.Colors != null)
                for (int i = 0; i < e.Colors.Count; i++)
                {
                    int c = e.Colors[i];
                    if (c >= 0 && c < ColorNames.Length) Append(sb, ColorNames[c]);
                }

            return sb.ToString();
        }

        /// <summary>追加一段（折叠后）文本；空白段跳过，段间补一个空格分隔。</summary>
        private static void Append(StringBuilder sb, string raw)
        {
            if (string.IsNullOrEmpty(raw)) return;
            string t = WebSafeText.ToLowerAscii(WebSafeText.TrimAscii(raw));
            if (t.Length == 0) return;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(t);
        }
    }
}
