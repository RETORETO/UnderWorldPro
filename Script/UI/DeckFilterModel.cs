using System.Collections.Generic;
using Script.IO;
using Script.Net;

namespace Script.UI
{
    /// <summary>
    /// 【卡组编辑器】卡池检索条件容器 + 匹配引擎。
    ///
    /// 语义（用户 2026-10-17 拍板）：
    ///   · 文本类（卡名 / 副卡名 / 子类别）= 子串包含，ASCII 折叠、序数比较；
    ///   · 类别 = `CardCategory` **位掩码按位包含**（选"角色"可命中 `角色|附属` 的复合卡）；
    ///   · 魔法领域 = 卡牌领域集合包含所选值；可选"无领域"；
    ///   · 忠诚 = **AND 组合**，且要求卡牌该忠诚点数 **≥** 输入值；
    ///   · 7 属性 = **≥** 语义（输入 N 表示"该属性 ≥ N"；留空不筛）；
    ///     防御为 -1（无防御）的卡天然不满足任何非负阈值，故无需特判；
    ///   · 独有卡 = 复选，勾选后只要 `UniqueField` 非空（ASCII 判空）。
    ///   所有条件之间以及（由 DeckBuilder 组合的）编号条件之间都是 **AND**。
    ///
    /// 【2026-11-29 用户口径】新增三组条件（面板位置见 DeckBuilder.BuildFilterPanel）：
    ///   · <see cref="KeywordQuery"/> = **顶部搜索框**的全字段全文检索（卡号/卡名/副卡名/类别/领域/
    ///     颜色/组织/子类别/效果文任一处命中即可），空格分隔多词、词间 AND；
    ///   · <see cref="PackPrefix"/> = 高级筛选的「卡包」下拉（基础 JC / 序曲 XQ / 洛城 LC / 间奏 JZ /
    ///     帷幕 WM / 星光 XG / 传奇 CQ / 霸权 BQ / 霸回 BH）；
    ///   · <see cref="CostSlots"/> = 费用档位，默认全选，只显示选中的档位。
    /// 【2026-12-01 用户口径】费用档位由「1..6 + 7+」改成**每个真实费用各一档**：
    ///   `无费用 · 0 · 1 … 9 · 19`（10~18 卡池没有该费用的卡，不设档；19 是唯一存在的超高档位）。
    ///
    /// Web 安全：只用 <see cref="WebSafeText"/> 的 ASCII 折叠 / 判空，字符串只做序数 `Contains`，
    /// 绝不碰 ICU / 文化敏感 API。所有"需要折叠"的串都在 <see cref="PrepareForSearch"/> 里折一次。
    /// </summary>
    public class DeckFilterModel
    {
        // —— 域值哨兵 ——
        /// <summary>领域不限。</summary>
        public const int DomainAny = -2;
        /// <summary>仅"无领域"。</summary>
        public const int DomainNone = -1;

        // —— 属性下标（对应 MinAttr 数组）——
        public const int AttrInvestigation = 0;
        public const int AttrStrength = 1;
        public const int AttrPower = 2;
        public const int AttrDefense = 3;
        public const int AttrFsInvestigation = 4;
        public const int AttrFsStrength = 5;
        public const int AttrFsPower = 6;
        public const int AttrCount = 7;

        /// <summary>编号/文件名子串（沿用原 SearchBox）。匹配由 <see cref="MatchesUid"/> 负责。</summary>
        public string UidQuery = "";

        /// <summary>
        /// 【2026-11-29 用户口径】**顶部搜索框**的关键字（全字段全文检索）。
        ///
        /// 与 <see cref="NameQuery"/>（高级筛选里的「卡名」框）分工：
        ///   · 本字段 = 顶部那个大搜索框：卡号/卡名/副卡名/类别/领域/颜色/组织/子类别/效果文**任一命中**；
        ///   · <see cref="NameQuery"/> = 高级筛选的「卡名」框：只匹配卡名（子串）。
        /// 两者同时填写时是 **AND**（互不吞并）。
        ///
        /// 词间用空格分隔，语义为 **AND**（每个词都能在某处找到）；匹配走索引里预算好的
        /// `SearchBlobFold`（见 <see cref="Script.IO.CardSearchText"/>）。
        /// </summary>
        public string KeywordQuery = "";

        /// <summary>卡名子串（中文，子串匹配）。</summary>
        public string NameQuery = "";

        /// <summary>印刷副卡名子串。</summary>
        public string SubCardNameQuery = "";

        /// <summary>子类别子串（对数组任一元素命中即可）。</summary>
        public string SubCategoryQuery = "";

        /// <summary>类别位掩码；0 = 不筛。</summary>
        public int CategoryMask = 0;

        /// <summary>魔法领域过滤；<see cref="DomainAny"/> = 不限，<see cref="DomainNone"/> = 仅无领域，0..4 = 指定领域。</summary>
        public int DomainFilter = DomainAny;

        /// <summary>颜色过滤；-1 = 不限，0..8 = 指定颜色（对应 <c>CardColor</c>，卡牌 Colors 列表包含即命中）。</summary>
        public int ColorFilter = -1;

        /// <summary>
        /// 组织过滤；空 = 不限，<see cref="OrganizationNone"/> = 仅"无组织"，
        /// 否则按序数**精确匹配**（下拉项来自索引里去重后的组织名）。
        /// </summary>
        public string OrganizationQuery = "";

        /// <summary>
        /// 【2026-11-20】组织下拉第二项「无」的哨兵：命中 `Organization` 为空的卡。
        /// 用控制字符而不是中文字面量——真实组织名不可能等于它，避免"某个派系恰好叫无"的歧义；
        /// 比较一律序数（Web 无 ICU）。
        /// </summary>
        public const string OrganizationNone = "\u0001";

        /// <summary>忠诚条件（AND 组合）。</summary>
        public List<LoyaltyCond> Loyalties = new List<LoyaltyCond>();

        /// <summary>7 个属性的下限；-1 = 不筛。顺序见 Attr* 常量。</summary>
        public int[] MinAttr = new int[AttrCount] { -1, -1, -1, -1, -1, -1, -1 };

        /// <summary>仅独有卡。</summary>
        public bool UniqueOnly = false;

        /// <summary>
        /// 【2026-11-29 用户口径】**卡包**过滤：空串 = 不限，否则是卡包前缀
        /// （`JC/XQ/LC/JZ/WM/XG/CQ/BQ/BH`，见 <see cref="CardCode.PackCodes"/>）。
        /// 匹配口径＝索引文件名（`jc001_xxx`）以该前缀开头；指示物 `TK` 不属于任何卡包 ⇒ 选中任一卡包时被排除。
        /// </summary>
        public string PackPrefix = "";

        // —— 【2026-12-01 用户口径】费用档位：**每个真实费用各一档**，无费用排最前 ——
        // 档位值（显示顺序＝唯一真源）：
        //   · 负值（-1）＝「无费用」＝ `Cost < 0`（不可直接打出 / 指示物），图元取 `Cost/x.webp`；
        //   · 0..9 ＝ 该费用的卡；
        //   · 19 ＝ 卡池里唯一存在的超高档位（JZ042 末日钟降临）；10~18 无卡，不设档。
        // 旧口径（1..6 + 「7+」）已废：用户要求"增加所有费用筛选"，且档位必须与 Cost/ 图元一一对应。
        /// <summary>费用档位的费用值（显示顺序：无费用 → 0..9 → 19）。</summary>
        public static readonly int[] CostSlotValues = { -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 19 };

        /// <summary>档位总数（＝<see cref="CostSlotValues"/> 长度）。</summary>
        public static int CostSlotCount => CostSlotValues.Length;

        /// <summary>
        /// 当前**参与筛选**的档位数（从第 0 档起算，永远是前缀）。UI 宽度放不下时从**最高费用**端裁掉
        /// （见 `DeckBuilder.FitCostBar`）：超出的档位既不显示、也不参与筛选 —— 见 <see cref="CostAccepted"/>。
        /// </summary>
        public int ActiveCostSlotCount { get; set; } = CostSlotValues.Length;

        /// <summary>各费用档位是否选中；默认**全选**（＝不按费用筛）。长度＝<see cref="CostSlotCount"/>。</summary>
        public readonly bool[] CostSlots = NewAllCostSlotsSelected();

        private static bool[] NewAllCostSlotsSelected()
        {
            var a = new bool[CostSlotValues.Length];
            for (int i = 0; i < a.Length; i++) a[i] = true;
            return a;
        }

        /// <summary>第 <paramref name="i"/> 档的费用值（-1 ＝ 无费用）；越界返回 <see cref="int.MinValue"/>。</summary>
        public static int CostSlotValue(int i)
            => (i >= 0 && i < CostSlotValues.Length) ? CostSlotValues[i] : int.MinValue;

        /// <summary>费用值 → 档位下标；该费用**没有档位**（10~18、或将来新增的费用）返回 -1。</summary>
        public static int CostSlotIndex(int cost)
        {
            for (int i = 0; i < CostSlotValues.Length; i++)
            {
                int v = CostSlotValues[i];
                if (v < 0 ? cost < 0 : cost == v) return i;
            }
            return -1;
        }

        /// <summary>档位显示名（tooltip / 图元缺失兜底）：负值档＝「无费用」，其余为数值。</summary>
        public static string CostSlotLabel(int i)
        {
            int v = CostSlotValue(i);
            if (v == int.MinValue) return "";
            return v < 0 ? "无费用" : v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>生效档位数（钳到 [0, <see cref="CostSlotCount"/>]）。</summary>
        public int ActiveCostSlots
        {
            get
            {
                int n = ActiveCostSlotCount;
                if (n < 0) return 0;
                return n > CostSlotValues.Length ? CostSlotValues.Length : n;
            }
        }

        /// <summary>是否全部**生效**档位都选中（全选 ＝ 该条件不启用，卡池原样返回）。</summary>
        public bool AllCostSlotsSelected
        {
            get
            {
                int n = ActiveCostSlots;
                for (int i = 0; i < n; i++)
                    if (!CostSlots[i]) return false;
                return true;
            }
        }

        /// <summary>全选 / 全不选（只作用于生效档位）。</summary>
        public void SetAllCostSlots(bool on)
        {
            int n = ActiveCostSlots;
            for (int i = 0; i < n; i++) CostSlots[i] = on;
        }

        /// <summary>反选（只作用于生效档位）。</summary>
        public void InvertCostSlots()
        {
            int n = ActiveCostSlots;
            for (int i = 0; i < n; i++) CostSlots[i] = !CostSlots[i];
        }

        /// <summary>
        /// 某费用是否被档位筛选接受：**没有对应档位 / 档位未生效（被 UI 宽度裁掉）一律放行** ——
        /// 用户口径「界面放不下就剔除展示和筛选逻辑」，即那些费用不再可筛，而不是被静默隐藏。
        /// </summary>
        public bool CostAccepted(int cost)
        {
            int slot = CostSlotIndex(cost);
            if (slot < 0 || slot >= ActiveCostSlots) return true;
            return CostSlots[slot];
        }

        // —— 折叠后的检索词（PrepareForSearch 填充；null 表示该条件不启用）——
        private string _uid;
        // 【2026-11-20 用户口径】卡名/副卡名/子类别支持**多个词**：空格或 `/` 分隔，
        // 语义为 **AND**（全部命中才算命中；顺序无关，"人类/法师" == "法师/人类"）。
        private string[] _nameTokens;
        private string[] _subNameTokens;
        private string[] _subCatTokens;
        /// <summary>顶部搜索框的词（空格分隔，AND；走索引 SearchBlobFold）。</summary>
        private string[] _keywordTokens;
        /// <summary>卡包前缀（已折叠小写；null = 不限）。</summary>
        private string _packFold;

        /// <summary>是否存在任一条"结构化/文本"条件（编号除外）。用于判断要不要走索引过滤。</summary>
        public bool HasStructured =>
            (KeywordQuery != null && KeywordQuery.Length > 0)
            || (NameQuery != null && NameQuery.Length > 0)
            || (SubCardNameQuery != null && SubCardNameQuery.Length > 0)
            || (SubCategoryQuery != null && SubCategoryQuery.Length > 0)
            || CategoryMask != 0
            || DomainFilter != DomainAny
            || ColorFilter >= 0
            || (OrganizationQuery != null && OrganizationQuery.Length > 0)
            || (PackPrefix != null && PackPrefix.Length > 0)
            || !AllCostSlotsSelected
            || (Loyalties != null && Loyalties.Count > 0)
            || UniqueOnly
            || HasAnyMinAttr;

        /// <summary>是否有任一属性下限被设置。</summary>
        public bool HasAnyMinAttr
        {
            get
            {
                for (int i = 0; i < AttrCount; i++)
                    if (MinAttr != null && i < MinAttr.Length && MinAttr[i] >= 0) return true;
                return false;
            }
        }

        /// <summary>
        /// 每次搜索前调用一次：把文本条件折叠成检索词。**必须先调用再逐条 <see cref="Matches"/>**，
        /// 否则文本条件不会生效。
        /// </summary>
        public void PrepareForSearch()
        {
            _uid = FoldOrNull(UidQuery);
            _keywordTokens = SplitTokens(KeywordQuery);
            _packFold = FoldOrNull(PackPrefix);
            _nameTokens = SplitTokens(NameQuery);
            _subNameTokens = SplitTokens(SubCardNameQuery);
            _subCatTokens = SplitTokens(SubCategoryQuery);
        }

        /// <summary>
        /// 把一段查询拆成"与"关系的多个检索词：分隔符＝空格 / Tab / `/`（全角斜杠不额外支持，
        /// 避免给字体子集增字）；逐词折叠小写；空词丢弃。返回 null ＝ 该条件不启用。
        /// 【Web 安全】`Split(char[], StringSplitOptions)` 不做文化比较，`ToLowerAscii` 不用 ICU。
        /// </summary>
        internal static string[] SplitTokens(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            string t = WebSafeText.TrimAscii(s);
            if (string.IsNullOrEmpty(t)) return null;
            string[] raw = t.Split(new[] { ' ', '\t', '/' }, System.StringSplitOptions.RemoveEmptyEntries);
            if (raw == null || raw.Length == 0) return null;
            var tokens = new List<string>(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                string one = WebSafeText.ToLowerAscii(raw[i]);
                if (!string.IsNullOrEmpty(one)) tokens.Add(one);
            }
            return tokens.Count == 0 ? null : tokens.ToArray();
        }

        private static string FoldOrNull(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            string t = WebSafeText.TrimAscii(s);
            if (string.IsNullOrEmpty(t)) return null;
            return WebSafeText.ToLowerAscii(t);
        }

        /// <summary>编号/文件名子串是否命中（空查询 = 视为命中）。</summary>
        public bool MatchesUid(DeckSearchIndexEntry e)
        {
            if (e == null) return false;
            if (_uid == null) return true;
            string stem = e.FileStemFold ?? e.FileStem;
            return stem != null && stem.Contains(_uid);
        }

        /// <summary>结构化条件是否全部满足（不含编号条件；编号由 <see cref="MatchesUid"/> 单独组合）。</summary>
        public bool Matches(DeckSearchIndexEntry e)
        {
            if (e == null) return false;

            // 顶部搜索框：每个词都必须在"全字段检索文本"里出现过（AND；单字也是子串）
            if (_keywordTokens != null && _keywordTokens.Length > 0)
            {
                string blob = e.SearchBlobFold;
                // 索引陈旧（老索引没有 SearchBlobFold）时现场拼一段，保证功能可用而不是静默零结果
                if (blob == null) blob = Script.IO.CardSearchText.BuildBlob(e);
                if (!AllContained(blob, _keywordTokens)) return false;
            }

            // 卡包：索引文件名前缀（`jc001_xxx` 以 `jc` 开头）
            if (_packFold != null)
            {
                string stem = e.FileStemFold ?? e.FileStem;
                if (string.IsNullOrEmpty(stem)) return false;
                if (stem.IndexOf(_packFold, System.StringComparison.Ordinal) != 0) return false;
            }

            // 费用档位：只显示选中的档位。每个真实费用各有档位（含负费用「无费用」）；
            // 没档位（10~18 卡池无此费用）或档位被 UI 宽度裁掉的，一律放行 —— 见 CostAccepted。
            if (!CostAccepted(e.Cost)) return false;

            // 文本条件（多词＝AND；单字/单词仍是原来的子串匹配）
            if (!AllContained(e.NameFold, _nameTokens)) return false;
            if (!AllContained(e.SubCardNameFold, _subNameTokens)) return false;
            // 子类别：每个词都必须命中**某一条**子类别（人类/法师 ⇒ 同时具备人类与法师）
            if (!AllTokensHitAny(e.SubCategoriesFold, _subCatTokens)) return false;

            // 类别：位掩码按位包含
            if (CategoryMask != 0 && (e.CategoryFlagValue & CategoryMask) == 0) return false;

            // 魔法领域
            if (DomainFilter != DomainAny)
            {
                bool none = e.MagicDomains == null || e.MagicDomains.Count == 0;
                if (DomainFilter == DomainNone)
                {
                    if (!none) return false;
                }
                else
                {
                    if (none || !e.MagicDomains.Contains(DomainFilter)) return false;
                }
            }

            // 颜色：卡牌颜色集合包含所选颜色
            if (ColorFilter >= 0 && (e.Colors == null || !e.Colors.Contains(ColorFilter))) return false;

            // 组织：无组织哨兵 / 序数精确匹配（下拉项即索引里的原值）
            if (!string.IsNullOrEmpty(OrganizationQuery))
            {
                string org = e.Organization ?? "";
                if (string.Equals(OrganizationQuery, OrganizationNone, System.StringComparison.Ordinal))
                {
                    if (!WebSafeText.IsNullOrWhiteSpaceAscii(org)) return false;
                }
                else if (!string.Equals(org, OrganizationQuery, System.StringComparison.Ordinal)) return false;
            }

            // 忠诚：AND 组合 + 点数 ≥
            if (Loyalties != null && Loyalties.Count > 0)
            {
                foreach (var c in Loyalties)
                {
                    if (c == null) continue;
                    var list = c.IsColor ? e.ColorLoyalties : e.DomainLoyalties;
                    if (!LoyaltySatisfied(list, c.Value, c.Amount)) return false;
                }
            }

            // 7 属性：≥ 语义（留空跳过）
            if (MinAttr != null)
            {
                if (MinAttr[AttrInvestigation] >= 0 && e.Investigation < MinAttr[AttrInvestigation]) return false;
                if (MinAttr[AttrStrength] >= 0 && e.Strength < MinAttr[AttrStrength]) return false;
                if (MinAttr[AttrPower] >= 0 && e.Power < MinAttr[AttrPower]) return false;
                // 防御：-1（无防御）天然小于任何非负阈值 → 自动被排除，无需特判
                if (MinAttr[AttrDefense] >= 0 && e.Defense < MinAttr[AttrDefense]) return false;
                if (MinAttr[AttrFsInvestigation] >= 0 && e.FirstStrikeInvestigation < MinAttr[AttrFsInvestigation]) return false;
                if (MinAttr[AttrFsStrength] >= 0 && e.FirstStrikeStrength < MinAttr[AttrFsStrength]) return false;
                if (MinAttr[AttrFsPower] >= 0 && e.FirstStrikePower < MinAttr[AttrFsPower]) return false;
            }

            // 独有卡
            if (UniqueOnly && WebSafeText.IsNullOrWhiteSpaceAscii(e.UniqueField)) return false;

            return true;
        }

        // ============================================================
        // 小工具（全部序数，Web 安全）
        // ============================================================
        /// <summary>`haystack` 是否包含 `needle`（两者均已折叠；空 needle 视为不启用，调用方已排除）。</summary>
        private static bool Contains(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(haystack)) return false;
            // string.Contains(string) 默认序数比较，不碰 ICU
            return haystack.Contains(needle);
        }

        private static bool AnyContains(List<string> haystacks, string needle)
        {
            if (haystacks == null || haystacks.Count == 0) return false;
            for (int i = 0; i < haystacks.Count; i++)
                if (Contains(haystacks[i], needle)) return true;
            return false;
        }

        /// <summary>所有检索词都必须出现在同一段文字里（AND；tokens 为 null ⇒ 该条件不启用）。</summary>
        private static bool AllContained(string haystack, string[] tokens)
        {
            if (tokens == null || tokens.Length == 0) return true;
            if (string.IsNullOrEmpty(haystack)) return false;
            for (int i = 0; i < tokens.Length; i++)
                if (haystack.IndexOf(tokens[i], System.StringComparison.Ordinal) < 0) return false;
            return true;
        }

        /// <summary>每个检索词都必须命中**某一条**子类别（AND 分配到"任一子类别"上，等价于"同时具备"）。</summary>
        private static bool AllTokensHitAny(List<string> haystacks, string[] tokens)
        {
            if (tokens == null || tokens.Length == 0) return true;
            for (int i = 0; i < tokens.Length; i++)
                if (!AnyContains(haystacks, tokens[i])) return false;
            return true;
        }

        private static bool LoyaltySatisfied(List<LoyaltyEntry> list, int value, int amount)
        {
            if (list == null || list.Count == 0) return false;
            for (int i = 0; i < list.Count; i++)
            {
                var le = list[i];
                if (le != null && le.Value == value && le.Amount >= amount) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// 一条忠诚检索条件：`IsColor` 决定查颜色忠诚列表还是领域忠诚列表，
    /// `Value` 是对应枚举值，`Amount` 是要求达到的最小点数（≥）。
    /// </summary>
    public class LoyaltyCond
    {
        public bool IsColor;
        public int Value;
        public int Amount;
    }
}
