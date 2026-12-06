using System.Collections.Generic;

namespace Script.Data.Cards
{
    /// <summary>
    /// 【构筑规则 · 同名张数】**唯一实现**（规则文本见 `文档/规则书/04_构筑和游戏准备.md` §4.1.1）。
    ///
    /// 规则（用户 2026-10-31 定稿）：
    ///  1. 卡组内**同名牌合计**最多 <see cref="MaxCopiesPerName"/> 张（默认 3）——按 `CardName` 聚合，
    ///     **不是**按模板路径：卡库存在跨编号同名卡（钟摆祭司 / 阿瓦隆隐士 / 鲜血），按路径计数会漏。
    ///  2. 牌面带「唯一」（`PlayerCardData.IsUnique`）⇒ 该卡名最多 <see cref="MaxCopiesPerNameUnique"/> 张（1）。
    ///     唯一比 3 张更严，命中唯一即以唯一为准。
    ///  3. 卡文声明"构筑时在牌组中的数量没有限制"（`PlayerCardData.UnlimitedDeckCopies`，如 JC125 无知路人）
    ///     ⇒ 该**卡名**完全豁免以上两条（同名其他编号的牌一并豁免，与卡文措辞一致）。
    ///
    /// 消费点（**共用同一份判定，禁止两端各写一份**）：
    ///  · 客户端卡组构筑界面 `DeckBuilder.RefreshCopyLimitView`（只提示，确认后仍可保存）；
    ///  · 服务端房间 `GameDeckValidator`（硬拦截：不能准备、不能开始对局）。
    ///
    /// 注意：本类**只管玩家卡**（`PlayerCardData`）。秘社、地区卡不入主牌组，不参与同名统计；
    /// 秘社自身的构筑限制（颜色/额度）走 `CouncilCardData.Restrictions`，与本类并列、互不替代。
    /// </summary>
    public static class DeckCopyLimit
    {
        /// <summary>同名牌默认张数上限。</summary>
        public const int MaxCopiesPerName = 3;

        /// <summary>「唯一」牌的同名牌张数上限（覆盖默认上限）。</summary>
        public const int MaxCopiesPerNameUnique = 1;

        /// <summary>
        /// 一个"卡名"分组的统计结果。`Inspect` 返回**全部分组**（含合法项），
        /// 供 UI 展示进度、供校验器挑出违规项。
        /// </summary>
        public sealed class NameGroup
        {
            /// <summary>聚合键＝卡名（卡名为空时回退 UID，避免空白名被并成一组）。</summary>
            public readonly string Name;
            /// <summary>该卡名合计张数（已按份数展开）。</summary>
            public int Count;
            /// <summary>该卡名适用的上限（唯一 ⇒ 1，其余 ⇒ 3；数量不限的牌此值仅作参考）。</summary>
            public int Limit = MaxCopiesPerName;
            /// <summary>该卡名下有牌面带「唯一」。</summary>
            public bool Unique;
            /// <summary>该卡名下有牌声明"构筑时数量没有限制"。</summary>
            public bool Unlimited;

            public NameGroup(string name) { Name = name; }

            /// <summary>是否违规：数量不限的名牌永不违规；其余按 Count &gt; Limit 判。</summary>
            public bool IsViolation => !Unlimited && Count > Limit;

            /// <summary>面向玩家的文案（与 `CouncilRestriction.Describe` 同风格：当前 N 张 / 上限 M 张）。</summary>
            public string Describe()
            {
                return Unique
                    ? $"唯一牌「{Name}」共 {Count} 张，上限 {Limit} 张"
                    : $"同名牌「{Name}」共 {Count} 张，上限 {Limit} 张";
            }
        }

        /// <summary>
        /// 统计并按"违规优先、张数降序、卡名字典序"排序（顺序确定，便于 UI/报错文案稳定）。
        /// 传入列表应为**已按份数展开**的玩家卡（构筑规则按实际张数统计）。
        /// </summary>
        public static List<NameGroup> Inspect(IEnumerable<PlayerCardData> cards)
            => Inspect(cards, null);

        /// <summary>
        /// 【BQ 批4A·MSBQ03】带秘社上下文的同名张数统计：除卡面自身的 `UnlimitedDeckCopies` 外，
        /// 秘社 `UnlimitedCopyCardNames` 声明的卡名同样免除 3 张/唯一上限限制。
        /// </summary>
        public static List<NameGroup> Inspect(IEnumerable<PlayerCardData> cards, IEnumerable<CouncilCardData> councils)
        {
            var groups = new List<NameGroup>();
            if (cards == null) return groups;

            HashSet<string> councilUnlimited = null;
            if (councils != null)
            {
                foreach (var council in councils)
                {
                    if (council?.UnlimitedCopyCardNames == null || council.UnlimitedCopyCardNames.Count == 0) continue;
                    councilUnlimited ??= new HashSet<string>(System.StringComparer.Ordinal);
                    foreach (var name in council.UnlimitedCopyCardNames)
                        if (!string.IsNullOrWhiteSpace(name)) councilUnlimited.Add(name);
                }
            }

            var index = new Dictionary<string, NameGroup>();
            foreach (var card in cards)
            {
                if (card == null) continue;
                string key = string.IsNullOrWhiteSpace(card.CardName) ? (card.UID ?? "") : card.CardName;
                if (!index.TryGetValue(key, out var g))
                {
                    g = new NameGroup(key);
                    index[key] = g;
                    groups.Add(g);
                }
                g.Count++;
                if (card.IsUnique) g.Unique = true;
                if (card.UnlimitedDeckCopies || (councilUnlimited != null && councilUnlimited.Contains(key)))
                    g.Unlimited = true;
            }

            // 上限必须在**统计完之后**定：唯一标记可能出现在同名的另一张牌上（跨编号同名）。
            foreach (var g in groups) g.Limit = g.Unique ? MaxCopiesPerNameUnique : MaxCopiesPerName;

            groups.Sort(Compare);
            return groups;
        }

        /// <summary>只取违规项的可读文案（空列表＝全部合法）。服务端/客户端报错都用它。</summary>
        public static List<string> Describe(IEnumerable<PlayerCardData> cards)
            => Describe(cards, null);

        public static List<string> Describe(IEnumerable<PlayerCardData> cards, IEnumerable<CouncilCardData> councils)
        {
            var texts = new List<string>();
            foreach (var g in Inspect(cards, councils))
                if (g.IsViolation) texts.Add(g.Describe());
            return texts;
        }

        /// <summary>是否有违规（等价于 `Describe(...).Count &gt; 0`，供只关心布尔的调用方）。</summary>
        public static bool HasViolation(IEnumerable<PlayerCardData> cards)
            => HasViolation(cards, null);

        public static bool HasViolation(IEnumerable<PlayerCardData> cards, IEnumerable<CouncilCardData> councils)
        {
            foreach (var g in Inspect(cards, councils))
                if (g.IsViolation) return true;
            return false;
        }

        /// <summary>
        /// 排序比较器：违规项在前 → 张数降序 → 卡名字典序（用 `CompareOrdinal`，**不碰 JSON/ICU 全局化比较器**，
        /// Web 运行时对 `StringComparer.CurrentCulture` 等文化敏感路径不稳定）。
        /// </summary>
        private static int Compare(NameGroup a, NameGroup b)
        {
            int va = a.IsViolation ? 0 : 1, vb = b.IsViolation ? 0 : 1;
            if (va != vb) return va - vb;
            if (a.Count != b.Count) return b.Count - a.Count;
            return string.CompareOrdinal(a.Name, b.Name);
        }
    }
}
