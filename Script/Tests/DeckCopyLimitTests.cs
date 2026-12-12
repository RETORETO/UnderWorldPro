using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.IO;
using Script.Net.Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【构筑规则 · 同名张数】门禁（用户 2026-10-31 定稿）：
    ///  1. 卡组内**同名牌合计**最多 3 张；
    ///  2. 牌面带「唯一」⇒ 同名最多 1 张（唯一比 3 张更严）；
    ///  3. 卡文声明"构筑时在牌组中的数量没有限制"的卡名（JC125 / XQ052 同为「无知路人」）可投任意张；
    ///  4. 构筑界面违反**只提示**（`DeckBuilder` 确认后仍可保存），房间内违反**不能准备 / 不能开始**
    ///     （服务端 `GameDeckValidator`，与界面共用 `DeckCopyLimit` 同一份判定）。
    ///
    /// 关键防假绿点：
    ///  · 同名必须按 **CardName** 聚合 —— 卡库存在跨编号同名卡，按模板路径统计会漏（用例 2 同时给出正反两面）；
    ///  · 唯一标记可能落在同名的**另一张牌**上 ⇒ 上限要在"合并统计之后"定（用例 4b）；
    ///  · JC125 的豁免是**卡名级**（同名其他编号一并豁免），且必须真读 `.tres` 字段（用例 5b / 6）。
    /// </summary>
    public class DeckCopyLimitTests : TestRunner
    {
        // ==================== ① 默认上限：每种卡最多 3 张 ====================

        public void Test同名上限_三张合法()
        {
            var a = Probe("dcl_a", "同名探针甲");
            Assert.AreEqual(0, DeckCopyLimit.Describe(Deck((a, 3))).Count,
                "同一卡名 3 张＝上限内，应合法");
        }

        public void Test同名上限_四张违规且跨编号按卡名聚合()
        {
            // 两个**不同模板、同一卡名**：模拟卡库里的跨编号同名卡（钟摆祭司 / 阿瓦隆隐士 / 鲜血）
            var a = Probe("dcl_dup_a", "跨编号同名");
            var b = Probe("dcl_dup_b", "跨编号同名");

            Assert.AreEqual(0, DeckCopyLimit.Describe(Deck((a, 2), (b, 1))).Count,
                "2+1＝3 张，按卡名聚合仍在上限内，应合法");

            var bad = DeckCopyLimit.Describe(Deck((a, 2), (b, 2)));
            Assert.AreEqual(1, bad.Count,
                "跨编号同名合计 4 张必须判违规（若按模板路径统计会得到 2/2 而漏判，本断言即负例防线）");
            Assert.IsTrue(bad[0].Contains("跨编号同名"), $"文案应点名卡名，实际：{bad[0]}");
            Assert.IsTrue(bad[0].Contains("4"), $"文案应给出当前张数 4，实际：{bad[0]}");
            Assert.IsTrue(bad[0].Contains("上限 3 张"), $"文案应给出上限 3 张，实际：{bad[0]}");
        }

        // ==================== ② 唯一：同名最多 1 张 ====================

        public void Test唯一牌_一张合法两张违规()
        {
            var u = Probe("dcl_unique", "唯一探针", isUnique: true);

            Assert.AreEqual(0, DeckCopyLimit.Describe(Deck((u, 1))).Count, "唯一牌 1 张合法");

            var bad = DeckCopyLimit.Describe(Deck((u, 2)));
            Assert.AreEqual(1, bad.Count, "唯一牌 2 张必须违规");
            Assert.IsTrue(bad[0].Contains("唯一"), $"文案应点明「唯一牌」，实际：{bad[0]}");
            Assert.IsTrue(bad[0].Contains("上限 1 张"), $"唯一牌上限应为 1 张，实际：{bad[0]}");
        }

        public void Test唯一牌_上限1覆盖默认3()
        {
            var u = Probe("dcl_unique2", "唯一探针二", isUnique: true);
            var bad = DeckCopyLimit.Describe(Deck((u, 3)));
            Assert.AreEqual(1, bad.Count, "唯一牌 3 张必须违规（唯一上限 1 覆盖默认上限 3）");
        }

        public void Test唯一标记跨编号生效_合并后按1张判()
        {
            // 同名的两张牌里只有一张带「唯一」⇒ 该**卡名**上限变 1
            var plain = Probe("dcl_mix_plain", "混合唯一名");
            var uni = Probe("dcl_mix_uni", "混合唯一名", isUnique: true);

            var bad = DeckCopyLimit.Describe(Deck((plain, 2), (uni, 1)));
            Assert.AreEqual(1, bad.Count,
                "同名中任一牌带「唯一」⇒ 该卡名上限 1，合计 3 张应违规（上限必须在合并统计后定）");
            Assert.IsTrue(bad[0].Contains("上限 1 张"), $"上限应为 1 张，实际：{bad[0]}");
        }

        // ==================== ③ 数量不限：JC125 类卡 ====================

        public void Test数量不限_任意张且按卡名豁免()
        {
            var free = Probe("dcl_free", "不限探针", unlimited: true);
            Assert.AreEqual(0, DeckCopyLimit.Describe(Deck((free, 30))).Count,
                "声明『构筑时数量没有限制』的卡名可投任意张");

            // 卡名级豁免：同名的另一张牌（未声明字段）也一并豁免（卡文口径＝"名称为X的牌"）
            var plainSameName = Probe("dcl_free2", "不限探针");
            Assert.AreEqual(0, DeckCopyLimit.Describe(Deck((free, 5), (plainSameName, 5))).Count,
                "豁免是**卡名级**：同名的其他编号牌一并豁免");
        }

        [Scenario("SCN-JC125-UNLIMITED-COPIES")]
        public void TestJC125真实卡_数据回填且可投任意张()
        {
            var tmpl = ResourceLoader.Load<PlayerCardData>(Jc125Path);
            Assert.IsNotNull(tmpl, $"JC125 模板应存在：{Jc125Path}");
            Assert.AreEqual("无知路人", tmpl.CardName, "JC125 卡名应为『无知路人』");
            Assert.IsTrue(tmpl.UnlimitedDeckCopies,
                "卡文『持续：名称为无知路人的牌，构筑时在牌组中的数量没有限制』必须体现为 UnlimitedDeckCopies=true"
                + "（删掉该字段 ⇒ 本用例必红）");

            Assert.AreEqual(0, DeckCopyLimit.Describe(Deck((Jc125Path, 20))).Count,
                "JC125 可以投入任意张");
        }

        /// <summary>
        /// 【XQ 批H6·2026-11-02 用户裁定】XQ052 **自己也不限张**。
        /// 【2026-11-16】卡名按卡图改正为「无知路人」⇒ 与 JC125 **同一个卡名**、共用同一条卡名级豁免；
        /// 本用例仍然必须红否掉它，因为"回到同名上限 3 张"是一条独立可回归的错误（`UnlimitedDeckCopies` 字段被删就会退化）。
        /// </summary>
        [Scenario("SCN-XQ052-ADMISSION-891B4FF6C1")]
        [Scenario("SCN-XQ052-ADMISSION-DECK")]
        public void TestXQ052真实卡_自己也回填不限张()
        {
            var tmpl = ResourceLoader.Load<PlayerCardData>(Xq052Path);
            Assert.IsNotNull(tmpl, $"XQ052 模板应存在：{Xq052Path}");
            Assert.AreEqual("无知路人", tmpl.CardName,
                "XQ052 卡图印名是『无知路人』⇒ 数据卡名必须与卡图一致（2026-11-16 用户报：检索未命中）");
            Assert.IsTrue(tmpl.UnlimitedDeckCopies,
                "用户 2026-11-02 裁定 XQ052 自身也不限张 ⇒ 必须回填 UnlimitedDeckCopies=true；"
                + "删掉该字段 ⇒ 本用例必红（会退化成同名上限 3）");
            Assert.AreEqual(0, DeckCopyLimit.Describe(Deck((Xq052Path, 20))).Count,
                "XQ052 可以投入任意张");
            Assert.IsFalse(tmpl.IsUnique, "『数量没有限制』与『唯一』互斥，不能同时为真");
        }

        // ==================== ④ 服务端校验器（房间内不能准备/不能开始）====================

        public void Test服务端校验_同名超限被拒()
        {
            var validator = new GameDeckValidator();

            // 基线：仓库自带卡组（19 种 × 3 张＝57 张）必须照旧通过
            var deck = DeckListLoader.Load(DefaultDeckPath);
            Assert.IsNotNull(deck, $"默认卡组应能加载：{DefaultDeckPath}");
            deck.DeckName = "同名基线卡组";
            // 换成"无构筑限制"的探针秘社，隔离秘社限制对同名判定的干扰
            deck.Councils.Clear();
            deck.Councils.Add(new DeckList.DeckEntry { TemplatePath = NoRestrictionCouncilPath, Copies = 1 });

            bool okBase = validator.Validate(DeckListLoader.ToJsonText(deck), null,
                out _, out _, out int baseCount, out string baseError);
            Assert.IsTrue(okBase, $"每名 3 张的默认卡组应通过校验，实际错误：{baseError}");
            Assert.IsTrue(baseCount >= GameDeckValidator.MinDeckCardCount, "基线卡组张数应达下限");

            // 只把第一种卡加到 4 张（其余不动）⇒ 必须被服务端拒绝
            deck.Cards[0].Copies += 1;
            bool okBad = validator.Validate(DeckListLoader.ToJsonText(deck), null,
                out _, out _, out _, out string badError);
            Assert.IsFalse(okBad, "同名 4 张必须被服务端拒绝（房间里不能准备）");
            Assert.IsTrue(badError != null && badError.Contains("同名"),
                $"错误文案应点明同名超限，实际：{badError}");
        }

        [Scenario("SCN-JC125-UNLIMITED-COPIES")]
        public void Test服务端校验_JC125不限张数通过()
        {
            var validator = new GameDeckValidator();
            var deck = new DeckList { DeckName = "无知路人满编" };
            deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = Jc125Path, Copies = 60 });
            deck.Councils.Add(new DeckList.DeckEntry { TemplatePath = NoRestrictionCouncilPath, Copies = 1 });

            bool ok = validator.Validate(DeckListLoader.ToJsonText(deck), null,
                out _, out _, out int count, out string error);
            Assert.IsTrue(ok, $"60 张 JC125 应通过（数量不限，且总张数 ≥ 50），实际错误：{error}");
            Assert.AreEqual(60, count, "张数应统计为 60");
        }

        // ==================== ⑤ 数据门禁：卡文「唯一」⇔ IsUnique ====================

        /// <summary>卡文确实写「唯一」的卡（2026-10-31 逐张核对卡面后回填，全部在 JC 包之外）。</summary>
        private static readonly string[] KnownUniqueUids =
        {
            "BQ015_yuanjing", "BQ112_bingfenggulingqin", "BQ114_dongyuanshaosuo",
            "BQ115_shuimeizhenqu", "CQ036_fangbaogouzhuangtiba", "JZ042_morizhongjianglin",
            "LC014_midalun", "LC015_lianyueheyi", "LC018_fangbaogouzhuangtijiu",
            "WM049_dengtakanhuren", "XG037_meizhimixieer",
        };

        /// <summary>
        /// 卡文出现「唯一」但**不是**关键词的豁免名单（卡名 → 理由）。
        /// 目前为空；将来若有卡文用「唯一」作普通措辞（如"你唯一的目标"），显式登记而不是放宽判据。
        /// </summary>
        private static readonly Dictionary<string, string> UniqueKeywordExempt = new Dictionary<string, string>();

        public void Test卡库数据_卡文唯一必须回填IsUnique()
        {
            var files = AllEmbeddedCardFiles(PlayerCardsRoot);

            // 防假绿①：目录扫描规模。目录读不到 / 递归漏子目录 ⇒ 零样本"通过"，必须先钉住量级。
            Assert.IsTrue(files.Count >= 650,
                $"卡库扫描样本过少（{files.Count} 个 .tres），疑似目录读取或递归失效，本判据不可信");

            var missing = new List<string>();   // 卡文有「唯一」但没标字段 ⇒ 漏回填（漏拦）
            var extra = new List<string>();     // 标了字段但卡文没「唯一」⇒ 误标（多拦）
            var byUid = new Dictionary<string, bool>();
            int uniqueCount = 0;

            foreach (var path in files)
            {
                string uid = System.IO.Path.GetFileNameWithoutExtension(path);
                var tmpl = ResourceLoader.Load<PlayerCardData>(path);
                if (tmpl == null) continue;
                byUid[uid] = tmpl.IsUnique;
                if (tmpl.IsUnique) uniqueCount++;

                bool textHasKeyword = CardBodyText(tmpl).Contains("唯一");
                if (textHasKeyword && !tmpl.IsUnique && !UniqueKeywordExempt.ContainsKey(uid))
                    missing.Add($"{uid}（{tmpl.CardName}）");
                if (!textHasKeyword && tmpl.IsUnique)
                    extra.Add($"{uid}（{tmpl.CardName}）");
            }

            // 防假绿②：已知 11 张必须既被扫到、又标了字段（漏扫某个包目录时这里先红，而不是差异集"恰好为空"）
            foreach (var uid in KnownUniqueUids)
            {
                Assert.IsTrue(byUid.ContainsKey(uid),
                    $"已知唯一牌 {uid} 未被扫描到，卡库遍历有漏（缺哪个包目录就查哪个）");
                Assert.IsTrue(byUid[uid],
                    $"已知唯一牌 {uid} 的 IsUnique 必须为 true（卡面写「唯一」⇒ 构筑同名上限 1）");
            }
            Assert.IsTrue(uniqueCount >= KnownUniqueUids.Length,
                $"已标唯一的卡只有 {uniqueCount} 张，少于已知 {KnownUniqueUids.Length} 张");

            Assert.AreEqual(0, missing.Count,
                "卡文写「唯一」但 IsUnique=false（构筑时会被错误放行到 3 张）：" + string.Join("、", missing));
            Assert.AreEqual(0, extra.Count,
                "IsUnique=true 但卡文没有「唯一」（会误拦到 1 张）：" + string.Join("、", extra));
        }

        /// <summary>
        /// 【XQ 批H6·2026-11-02】「名为 X 的牌，构筑时在牌组中的数量没有限制」⇔ `UnlimitedDeckCopies`。
        /// 两个方向都要卡住：
        ///  · 卡文有措辞、字段没回填 ⇒ **静默漏拦**（构筑时被按同名 3 张拦下，玩家投诉才会发现）；
        ///  · 字段回填了、卡文没写 ⇒ 误放宽（这条目前为空，留着防将来乱填）。
        /// 白名单只有一种合法情况：**前提性豁免**（"若本方秘社为X，则…"）——静态字段表达不了前提条件，登记在案。
        /// </summary>
        public void Test卡库数据_卡文数量不限必须回填UnlimitedDeckCopies()
        {
            var files = AllEmbeddedCardFiles(PlayerCardsRoot);
            Assert.IsTrue(files.Count >= 650,
                $"卡库扫描样本过少（{files.Count} 个 .tres），疑似目录读取或递归失效，本判据不可信");

            var missing = new List<string>();
            var extra = new List<string>();
            int unlimitedCount = 0;

            foreach (var path in files)
            {
                string uid = System.IO.Path.GetFileNameWithoutExtension(path);
                var tmpl = ResourceLoader.Load<PlayerCardData>(path);
                if (tmpl == null) continue;
                if (tmpl.UnlimitedDeckCopies) unlimitedCount++;

                bool textSaysUnlimited = CardBodyText(tmpl).Contains("数量没有限制");
                if (textSaysUnlimited && !tmpl.UnlimitedDeckCopies && !UnlimitedPrereqExempt.ContainsKey(uid))
                    missing.Add($"{uid}（{tmpl.CardName}）");
                if (!textSaysUnlimited && tmpl.UnlimitedDeckCopies)
                    extra.Add($"{uid}（{tmpl.CardName}）");
            }

            // 防假绿：先钉**量级**（漏扫包目录/递归失效时这里先红，而不是差异集恰好为空），再逐张核
            Assert.IsTrue(unlimitedCount >= 2,
                $"全库只扫到 {unlimitedCount} 张 UnlimitedDeckCopies=true，少于已知的 2 张（JC125 / XQ052）");
            foreach (var uid in new[] { "JC125_wuzhiluren", "XQ052_wuzhilurennv" })
                Assert.IsTrue(byUidUnlimited(files, uid),
                    $"已知不限张卡 {uid} 的 UnlimitedDeckCopies 必须为 true");

            Assert.AreEqual(0, missing.Count,
                "卡文写「数量没有限制」但 UnlimitedDeckCopies=false（构筑时会被误拦到 3 张）：" + string.Join("、", missing));
            Assert.AreEqual(0, extra.Count,
                "UnlimitedDeckCopies=true 但卡文没有该措辞（会误放宽）：" + string.Join("、", extra));
        }

        /// <summary>只用于 witness 断言：该 UID 的卡是否存在且字段为真。</summary>
        private static bool byUidUnlimited(List<string> files, string uid)
        {
            foreach (var path in files)
            {
                if (System.IO.Path.GetFileNameWithoutExtension(path) != uid) continue;
                var t = ResourceLoader.Load<PlayerCardData>(path);
                if (t != null && t.UnlimitedDeckCopies) return true;
            }
            return false;
        }

        [Scenario("SCN-XG032-DREAM-MOTHER-COPY-LIMIT")]
        public void TestXG032_仅梦魇主母允许四张贝兰丹娜的抚触()
        {
            const string root = "res://Cards/Data/CouncilCards/WM/";
            var mother = ResourceLoader.Load<CouncilCardData>(root + "MSWM04_mengyanzhumu.tres");
            var other = ResourceLoader.Load<CouncilCardData>(root + "MSWM03_lengshanbang.tres");
            Assert.IsNotNull(mother);
            Assert.IsNotNull(other);
            var cards = Deck(("res://Cards/Data/PlayerCards/XG/XG032_beilandannadefuchu.tres", 4));
            Assert.AreEqual(1, DeckCopyLimit.Describe(cards).Count);
            Assert.AreEqual(1, DeckCopyLimit.Describe(cards, new[] { other }).Count);
            Assert.AreEqual(0, DeckCopyLimit.Describe(cards, new[] { mother }).Count);
            var namesake = Deck((Probe("dcl_belladonna", "贝兰丹娜"), 4));
            Assert.AreEqual(1, DeckCopyLimit.Describe(namesake, new[] { mother }).Count, "只豁免完整同名");
        }

        /// <summary>仅在指定秘社下不限张，由秘社名单处理。静态字段不可无条件放开。</summary>
        private static readonly Dictionary<string, string> UnlimitedPrereqExempt = new Dictionary<string, string>
        {
            { "BQ009_jingshenmaodian", "『若本方秘社为貘组，则名为精神锚点的牌…数量没有限制』——**有条件**的构筑豁免，静态字段表达不了" },
            { "XG032_beilandannadefuchu", "『若本方秘社为梦魇主母，则名为贝兰丹娜的抚触的牌…数量没有限制』——同上" },
        };

        /// <summary>卡面正文（去掉 FAQ 段——FAQ 解释词条时常提到别的关键词，会造成误报）。</summary>
        private static string CardBodyText(PlayerCardData tmpl)
        {
            var sb = new System.Text.StringBuilder();
            if (tmpl?.Effects != null)
                foreach (var line in tmpl.Effects)
                    if (!string.IsNullOrEmpty(line)) sb.Append(line).Append(' ');
            string s = sb.ToString();
            int faq = s.IndexOf("FAQ：", System.StringComparison.Ordinal);
            return faq >= 0 ? s.Substring(0, faq) : s;
        }

        /// <summary>递归收集卡库下所有 `.tres`（`GetFilesAt` 不递归，必须自己下钻子目录）。</summary>
        private static List<string> AllEmbeddedCardFiles(string root)
        {
            var files = new List<string>();
            var pending = new List<string> { root };
            while (pending.Count > 0)
            {
                string cur = pending[pending.Count - 1];
                pending.RemoveAt(pending.Count - 1);
                var dir = global::Godot.DirAccess.Open(cur);
                if (dir == null) continue;
                foreach (var f in dir.GetFiles())
                    if (!string.IsNullOrEmpty(f) && f.EndsWith(".tres")) files.Add(cur + "/" + f);
                foreach (var sub in dir.GetDirectories())
                    if (!string.IsNullOrEmpty(sub) && !sub.StartsWith(".")) pending.Add(cur + "/" + sub);
            }
            files.Sort();
            return files;
        }

        // ==================== 辅助 ====================

        private const string PlayerCardsRoot = "res://Cards/Data/PlayerCards";
        private const string Jc125Path = "res://Cards/Data/PlayerCards/JC/JC125_wuzhiluren.tres";

        /// <summary>【XQ 批H6】XQ052——2026-11-16 起卡名与 JC125 同为「无知路人」（卡图印名）。</summary>
        private const string Xq052Path = "res://Cards/Data/PlayerCards/XQ/XQ052_wuzhilurennv.tres";
        private const string DefaultDeckPath = "res://Decks/default_deck.json";

        /// <summary>
        /// 造一张**独立卡名**的探针模板并写进 `user://`（校验器会做模板存在性检查，必须真能加载）。
        /// 同一 uid 只写一次（`ResourceLoader` 有缓存，重复覆盖会导致"读到旧模板"的假绿）。
        /// </summary>
        private static readonly HashSet<string> _written = new HashSet<string>();

        private static string Probe(string uid, string cardName, bool isUnique = false, bool unlimited = false)
        {
            string path = "user://TS_copylimit_" + uid + ".tres";
            if (_written.Contains(path)) return path;

            var tmpl = new PlayerCardData
            {
                UID = uid,
                CardName = cardName,
                Cost = 1,
                Defense = 1,
                CategoryFlag = Script.Enums.CardCategory.Sorcery,
                IsUnique = isUnique,
                UnlimitedDeckCopies = unlimited,
            };
            ResourceSaver.Save(tmpl, path);
            _written.Add(path);
            return path;
        }

        /// <summary>把 (模板路径, 份数) 展开成"实际张数"的玩家卡列表（构筑规则按张数统计）。</summary>
        private static List<PlayerCardData> Deck(params (string path, int copies)[] entries)
        {
            var list = new List<PlayerCardData>();
            foreach (var (path, copies) in entries)
            {
                var tmpl = ResourceLoader.Load<PlayerCardData>(path);
                Assert.IsNotNull(tmpl, $"探针模板应能加载：{path}");
                for (int i = 0; i < copies; i++) list.Add(tmpl);
            }
            return list;
        }

        private static string _noRestrictionCouncilPath;

        /// <summary>无任何构筑限制的探针秘社（避免秘社限制干扰同名判定）。</summary>
        private static string NoRestrictionCouncilPath
            => _noRestrictionCouncilPath ??= WriteNoRestrictionCouncil();

        private static string WriteNoRestrictionCouncil()
        {
            var council = new CouncilCardData
            {
                UID = "TS_copylimit_council",
                CardName = "无限制探针秘社",
                StartingHandSize = 6,
            };
            const string path = "user://TS_copylimit_council.tres";
            ResourceSaver.Save(council, path);
            return path;
        }
    }
}
