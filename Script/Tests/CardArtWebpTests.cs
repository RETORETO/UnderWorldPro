using System.Collections.Generic;
using System.Text;
using Godot;
using Script.Data.Cards;
using Script.Enums;
using Script.IO;
using Script.UI;

namespace Script.Tests
{
    /// <summary>
    /// 【A-1 / W1 · 2026-11-07；A-1b · 2026-11-08 画质回补】卡图转 WebP 的回归契约。
    ///
    /// 背景：`Cards/Image` 原本 521MB（PlayerCards 单目录 506MB，单张 300KB~2MB，
    /// 最大 2070×2820），而卡牌在屏幕上的显示尺寸只有 140×196（悬浮 1.18 倍）。
    /// A-1 全部转成 WebP（长边 ≤512、q=78）后 508.6MB → 26.8MB（-95%）。
    ///
    /// 【A-1b 为什么要回到 640】真机复验报"清晰度有所下降"。40 张逐像素量化（PSNR 对原图）：
    ///   改造前 512→导入 512/q78 = 37.54dB ／ A-1 现状 512q78→导入 448/q85 = 34.78dB（-2.8dB）
    /// 掉的主因不是 WebP，而是**同一张图被有损压了两遍**（源 q78 一遍 + 导入 q85 又一遍），
    /// 且导入阶段 `process/size_limit=448` 把 512 又缩掉 12.5%。改为源 640/q86 + 导入不缩放后
    /// 37.98dB（回到并略超改造前），代价 26.8MB → 43.9MB。
    /// 🔴 所以**改源图分辨率必须同步改 `.import` 的 `size_limit`**，否则导入会把大头吃掉、白转。
    ///
    /// 本套件钉死四件事，防止"改了代码没转图"或"新卡图又用回 jpg/超大分辨率"：
    ///  1. 卡池索引里**每一张**玩家卡的 `CardArtPath.ForPlayer` 都能在磁盘上取到图（扩展名 .webp）；
    ///  2. 秘社卡 / 地区卡（卡表 `CardImagePath` 是唯一真源）全部指向 .webp 且真实存在；
    ///  3. 卡图目录里不得再残留 .jpg；抽样卡图长边必须落在 [MinLongEdge, MaxLongEdge] 区间；
    ///  4. 源码契约：`CardArtPath` / `CardUI` 的卡图解析里不得再写字面量 `.jpg`
    ///     （`card_back.jpg` 是 UI 卡背贴图，不在卡图范围，单独放行）。
    ///
    /// 【2026-11-20 资源边界】不止管格式，还管**目录边界**：`Cards/Image` 只放卡图
    /// （每张卡一张、按卡号归档、Web 端外置按需拉），共享图元与界面贴图一律在 `Assets/`。
    /// 新增两条用例：根层不得出现卡图以外的东西；`res://Assets/` 的每个字面量必须真实存在。
    /// </summary>
    public class CardArtWebpTests : TestRunner
    {
        private const string ArtRoot = "res://Cards/Image/";
        private static readonly string[] CardArtSubDirs = { "PlayerCards", "CouncilCards", "AreaCards" };

        /// <summary>卡图长边上限（= 工具/卡图转WebP.py 的 MAX_EDGE，也等于导入的 size_limit）。</summary>
        public const int MaxLongEdge = 640;

        /// <summary>
        /// 长边下限：低于它说明有人为了省体积又压回小图。显示侧最大需求是整卡浮层
        /// 260×364 在 2 倍屏下的 520×728（长边 728），640 已是非常接近的折中，
        /// 再往下（如旧的 448）就会在 2 倍屏上看出糊。
        /// </summary>
        public const int MinLongEdge = 480;

        /// <summary>
        /// **原始素材本身就小于 <see cref="MinLongEdge"/>** 的卡（13 张）。
        /// `工具/卡图转WebP.py` 只缩小、不放大，所以它们的尺寸就是上限；
        /// 这不是转图遗漏，补到高清原图后请从这里删掉对应条目（同 `KnownMissingArt` 的纪律）。
        /// </summary>
        private static readonly string[] KnownSmallArt =
        {
            "DQ011_lasiweijiasi",  // 404
            "DQ098_liekounv",      // 404
            "DQ099_shouchangguiying", // 404
            "LCP001_wuzhiluren",   // 451
            "TK001_xingshi",       // 400
            "TK002_huanghunjieyu", // 400
            "TK003_jingcha",       // 400
            "TK005_mengyan",       // 400
            "TK006_xianlingdoushi",// 400
            "TK007_xianshoubiaozhi", // 188 —— 全库最小，2 倍屏下必然糊
            "TK008_xiejiaotu",     // 381
            "TK009_zhongbaijisi",  // 400
            "TK012_wangzhan",      // 288
        };

        /// <summary>
        /// 【2026-11-12 秘社数据批，2026-11-14 已全部补齐】**曾**暂无卡图的秘社卡名单。
        ///
        /// 当时 BQ/CQ/JZ/WM 四个分包 14 张只有 `.tres` 数据，`CardImagePath` 留空、
        /// `CardUI` 显示占位卡背。2026-11-14 官方卡图到位后已全部转成 .webp 并写回卡表，
        /// 因此本名单**清空**。保留空数组是为了让下面的防腐断言继续生效：
        /// 将来若新增秘社卡而漏配卡图，请在这里登记，别把断言删掉。
        ///
        /// 凛冬王廷复用盛夏王廷的双面印刷图，已从名单移除。
        /// </summary>
        private static readonly string[] KnownMissingCouncilArt = System.Array.Empty<string>();

        /// <summary>本仓库**从未提供卡图**的卡（不是 A-1 转图漏掉的：它们在 git 历史里就没有 jpg）。
        /// 卡没图时 `CardUI` 会显示占位卡背，属既定缺口；一旦补齐卡图，请把它们从这里删掉，
        /// 否则这条用例会继续放行"有卡图却不生效"的情况。
        ///
        /// 【2026-12-05】TK004／TK010／TK013 的 webp 已到位（`Cards/Image/PlayerCards/TK/` 实测存在），
        /// 名单清空。保留空数组是为了让下面的防腐断言继续生效。
        /// </summary>
        private static readonly string[] KnownMissingArt = System.Array.Empty<string>();

        /// <summary>玩家卡：索引里每一张都必须能按约定拼出 webp 并真实存在（已声明无卡图的除外）。</summary>
        public void TestPlayerCardArtAllExistAsWebp()
        {
            Assert.IsTrue(CardSearchIndex.EnsureLoaded(), "卡池索引必须可加载（Cards/card_index.json）");
            Assert.IsTrue(CardSearchIndex.Count > 600, "卡池索引条目数异常（预期 667 左右）");

            var missing = new List<string>();
            var known = new HashSet<string>(KnownMissingArt);
            int checkedCount = 0, knownHit = 0;
            foreach (var card in CardSearchIndex.Cards)
            {
                checkedCount++;
                string path = CardArtPath.ForPlayer(card.UID);
                bool ok = path != null
                          && path.EndsWith(CardArtPath.Ext, System.StringComparison.Ordinal)
                          && ResourceLoader.Exists(path);
                if (ok) continue;
                if (known.Contains(card.UID)) { knownHit++; continue; }
                missing.Add($"{card.UID} → {path ?? "null"}");
            }

            Assert.AreEqual(KnownMissingArt.Length, knownHit,
                $"「既定无卡图」名单与实际不符（名单 {KnownMissingArt.Length}，实际命中 {knownHit}）——"
                + "有卡的已补图就请从 KnownMissingArt 里删掉对应条目");
            Assert.AreEqual(0, missing.Count,
                $"有 {missing.Count}/{checkedCount} 张玩家卡取不到 .webp 卡图（A-1 转图遗漏 或 新卡没转）："
                + string.Join(" | ", missing.Count > 12 ? missing.GetRange(0, 12) : missing));
        }

        /// <summary>秘社卡 / 地区卡：卡表 `CardImagePath` 必须指向 webp 且存在（这是它们唯一真源）。</summary>
        public void TestCouncilAndAreaArtAreWebp()
        {
            var bad = new List<string>();
            var tres = new List<string>();
            // 秘社卡表在 Cards/Data/CouncilCards/JC/ 子目录里，必须递归收集。
            CollectTres("res://Cards/Data/CouncilCards", tres, 0);
            CollectTres("res://Cards/Data/AreaCards", tres, 0);
            int total = tres.Count;

            // 【2026-11-12 秘社数据批】暂无卡图的秘社卡放行，但**只放行"确实没图"**：
            // 名单里的条目一旦能取到卡图 ⇒ 说明白名单过期了，必须删条目（同 `KnownMissingArt` 的纪律）。
            // 2026-11-14 起名单为空（14 张已全部补图并接入卡表），本分支仅作将来新增卡的兜底。
            var knownMissing = new HashSet<string>(KnownMissingCouncilArt);
            var stale = new List<string>();
            var seen = new HashSet<string>();

            foreach (string resPath in tres)
            {
                string imagePath = LoadImagePath(resPath);
                bool ok = imagePath != null
                          && imagePath.EndsWith(CardArtPath.Ext, System.StringComparison.Ordinal)
                          && ResourceLoader.Exists(imagePath);
                if (ok) continue;

                string uid = System.IO.Path.GetFileNameWithoutExtension(resPath);
                if (resPath.Contains("/CouncilCards/", System.StringComparison.Ordinal)
                    && knownMissing.Contains(uid))
                {
                    seen.Add(uid);
                    continue;
                }
                bad.Add($"{resPath} → {imagePath ?? "null"}");
            }

            foreach (string uid in KnownMissingCouncilArt)
            {
                if (!seen.Contains(uid))
                    stale.Add($"{uid}（{tres.Count} 张表里没扫到它，或它已经有卡图了）");
            }
            Assert.AreEqual(0, stale.Count,
                "「秘社卡暂无卡图」名单过期 " + stale.Count + " 条（已补图 / 卡被删就请从 KnownMissingCouncilArt 删掉）："
                + string.Join(" | ", stale));

            Assert.IsTrue(total >= 40, $"秘社+地区卡表数量异常（预期 46 左右，实际 {total}）");
            Assert.AreEqual(0, bad.Count,
                $"有 {bad.Count}/{total} 张秘社/地区卡的 CardImagePath 不是可用的 .webp："
                + string.Join(" | ", bad.Count > 12 ? bad.GetRange(0, 12) : bad));
        }

        /// <summary>
        /// `KnownSmallArt` 名单与实际文件必须一致：名单里的卡如果已经补上高清图（长边 ≥ 下限），
        /// 说明白名单过期了 ⇒ 红，提示把条目删掉，否则它会继续放行"该卡清晰度不合格"。
        /// </summary>
        public void TestKnownSmallArtListIsAccurate()
        {
            var stale = new List<string>();
            foreach (string uid in KnownSmallArt)
            {
                string path = CardArtPath.ForPlayer(uid);
                var tex = ResourceLoader.Load<Texture2D>(path);
                if (tex == null)
                {
                    stale.Add($"{uid} → 取不到卡图（{path ?? "null"}）");
                    continue;
                }
                int longEdge = System.Math.Max(tex.GetWidth(), tex.GetHeight());
                if (longEdge >= MinLongEdge)
                    stale.Add($"{uid} = {tex.GetWidth()}×{tex.GetHeight()}（已达标，请从 KnownSmallArt 删除）");
            }
            Assert.AreEqual(0, stale.Count,
                $"KnownSmallArt 名单过期 {stale.Count} 条：" + string.Join(" | ", stale));
        }

        /// <summary>卡图目录里不得再残留 .jpg（只改了代码没转图 / 新卡图塞了 jpg，都会在这里红）。</summary>
        public void TestNoJpgLeftInCardArtDirs()
        {
            var left = new List<string>();
            foreach (string sub in CardArtSubDirs)
                ScanJpg(ArtRoot + sub, left, 0);
            Assert.AreEqual(0, left.Count,
                $"卡图目录里还有 {left.Count} 个 .jpg（A-1 要求全部转 .webp；若确属遗漏，重跑 工具/卡图转WebP.py）："
                + string.Join(" | ", left.Count > 12 ? left.GetRange(0, 12) : left));
        }

        /// <summary>
        /// 抽样：卡图长边必须落在 [MinLongEdge, MaxLongEdge]。
        /// 超上限 ⇒ 有人把 1808×2576 的原图塞回工程（首屏会被吃光）；
        /// 低于下限 ⇒ 有人又压回小图（2 倍屏整卡浮层会糊，正是 A-1 一次踩过的坑）。
        /// </summary>
        public void TestCardArtLongEdgeWithinBudget()
        {
            Assert.IsTrue(CardSearchIndex.EnsureLoaded(), "卡池索引必须可加载");
            var tooBig = new List<string>();
            var tooSmall = new List<string>();
            var smallKnown = new HashSet<string>(KnownSmallArt);
            int sampled = 0;
            // 等距抽样 40 张，覆盖各个字母前缀
            var cards = CardSearchIndex.Cards;
            int stride = System.Math.Max(1, cards.Count / 40);
            for (int i = 0; i < cards.Count; i += stride)
            {
                string path = CardArtPath.ForPlayer(cards[i].UID);
                var tex = ResourceLoader.Load<Texture2D>(path);
                if (tex == null) continue;
                sampled++;
                int longEdge = System.Math.Max(tex.GetWidth(), tex.GetHeight());
                if (longEdge > MaxLongEdge)
                    tooBig.Add($"{cards[i].UID} = {tex.GetWidth()}×{tex.GetHeight()}");
                else if (longEdge < MinLongEdge && !smallKnown.Contains(cards[i].UID))
                    tooSmall.Add($"{cards[i].UID} = {tex.GetWidth()}×{tex.GetHeight()}");
            }

            Assert.IsTrue(sampled >= 30, $"抽样加载数量异常（预期 ≥30，实际 {sampled}）");
            Assert.AreEqual(0, tooBig.Count,
                $"卡图长边超过 {MaxLongEdge}（A-1b 约定：长边 ≤{MaxLongEdge}）："
                + string.Join(" | ", tooBig.Count > 12 ? tooBig.GetRange(0, 12) : tooBig));
            Assert.AreEqual(0, tooSmall.Count,
                $"卡图长边低于 {MinLongEdge}（清晰度不够，2 倍屏整卡浮层会糊）："
                + string.Join(" | ", tooSmall.Count > 12 ? tooSmall.GetRange(0, 12) : tooSmall));
        }

        /// <summary>
        /// 源码契约：卡图路径解析里不得再写字面量 `.jpg`。
        /// UI 卡背与暗藏占位共用打包贴图，仅允许在 `CardArtPath.CardBack` 声明一次。
        /// </summary>
        public void TestNoJpgLiteralInCardArtResolvers()
        {
            string artPath = StripCommentLines(Read("res://Script/UI/CardArtPath.cs"));
            Assert.AreEqual(1, CountOccurrences(artPath, ".jpg"),
                "CardArtPath 里只允许卡背常量出现一次 .jpg，卡面必须走 CardArtPath.Ext");
            Assert.AreEqual("res://Assets/CardBacks/card_back.jpg", CardArtPath.CardBack,
                "卡背必须使用 Assets 下的打包贴图");
            Assert.IsNotNull(ResourceLoader.Load<Texture2D>(CardArtPath.CardBack), "卡背贴图必须能加载");
            Assert.IsTrue(artPath.Contains("public const string Ext = \".webp\"", System.StringComparison.Ordinal),
                "CardArtPath.Ext 必须仍是 \".webp\"");

            string cardUi = StripCommentLines(Read("res://Script/UI/CardUI.cs"));
            Assert.IsFalse(cardUi.Contains(".jpg", System.StringComparison.Ordinal),
                "CardUI 里不得出现 .jpg 字面量，卡面必须走 CardArtPath.Ext");
            Assert.IsTrue(cardUi.Contains("CardArtPath.CardBack", System.StringComparison.Ordinal),
                "CardUI 应复用 CardArtPath.CardBack");
        }

        /// <summary>
        /// 【2026-11-20 资源边界】`Cards/Image` 根层只允许三棵卡图子树（外加纯文档 .md）。
        ///
        /// 判据不是"看着像不像卡图"，而是**工具链怎么用这棵树**：Web 导出把
        /// `Cards/Image/{PlayerCards,CouncilCards,AreaCards}/*` 排除出 pck、`导出Web版.ps1` 的 5.5 步
        /// 按同样三棵树复制到 `art/`。根层一旦再冒出图（背景/卡背/图标），它们会被一起排除
        /// ⇒ Web 端"首页没背景、卡背变白"，**一句报错都没有**。共享图元请放 `Assets/`。
        /// </summary>
        public void TestCardImageRootHoldsOnlyCardArt()
        {
            var stray = new List<string>();
            using var da = DirAccess.Open(ArtRoot);
            Assert.IsNotNull(da, $"打不开 {ArtRoot}（工程结构异常）");
            da.ListDirBegin();
            string f = da.GetNext();
            while (!string.IsNullOrEmpty(f))
            {
                bool isDir = da.CurrentIsDir();
                bool allowed = f.StartsWith(".", System.StringComparison.Ordinal)
                               || (isDir && System.Array.IndexOf(CardArtSubDirs, f) >= 0)
                               || (!isDir && f.EndsWith(".md", System.StringComparison.Ordinal));
                if (!allowed) stray.Add(f + (isDir ? "/（多余目录）" : "（多余文件）"));
                f = da.GetNext();
            }
            da.ListDirEnd();

            Assert.AreEqual(0, stray.Count,
                "`Cards/Image` 根层只允许 PlayerCards/CouncilCards/AreaCards 三棵卡图子树与 .md 说明，"
                + "多出来的东西会被 Web 导出的卡图外置逻辑一并排除（Web 端静默缺图）；共享图元请放 `Assets/`："
                + string.Join(" | ", stray));
        }

        /// <summary>
        /// 【2026-11-20】`Script/` 与 `Scenes/` 里每个 `res://Assets/` 字面量都必须真实存在。
        ///
        /// 剥离贴图最容易犯的错是"只改了一半路径"：`BackdropHelper` 加载失败只打一条 Warning
        /// 然后**静默退化成纯色底**，人眼只会觉得"背景没换"，测试也不会红。这里做一次全量存在性核对
        /// （纯静态：只拼字符串 + `ResourceLoader.Exists`，不实例化场景）。
        /// </summary>
        public void TestAssetsPathsResolve()
        {
            var files = new List<string>();
            CollectSources("res://Script", files, 0);
            CollectSources("res://Scenes", files, 0);
            Assert.IsTrue(files.Count > 50, $"源码扫描数量异常（预期上百，实际 {files.Count}）");

            var missing = new List<string>();
            var seen = new HashSet<string>();
            foreach (string file in files)
            {
                string src = Read(file);
                int at = 0;
                while (true)
                {
                    int hit = src.IndexOf("res://Assets/", at, System.StringComparison.Ordinal);
                    if (hit < 0) break;
                    at = hit + 1;
                    // 只吃 res 路径合法字符（ASCII 字母/数字/_ . / -）。**不能**用"到引号/空格为止"：
                    // 日志与提示文案里常写成 "……scene_04.jpg（压暗 0.58）"，中文括号不是空白，
                    // 会一路吃进提示语，变成一条永远不存在的路径。
                    // 从 `res://Assets/` 之后开始吃：冒号不在 `IsResPathChar` 里，
                    // 若从 hit 起算会立刻停在 ':' 上，得到空路径 ⇒ 整条用例空转（实测踩过）。
                    int end = hit + "res://Assets/".Length;
                    while (end < src.Length && IsResPathChar(src[end])) end++;
                    string path = src.Substring(hit, end - hit);
                    // 目录（`res://Assets/` 这种纯前缀，出现在注释与说明文案里）没有扩展名，不参与核对
                    if (path.EndsWith("/", System.StringComparison.Ordinal)) continue;
                    if (System.IO.Path.GetExtension(path).Length <= 1) continue;
                    if (!seen.Add(path)) continue;
                    if (!ResourceLoader.Exists(path)) missing.Add($"{path}  ←  {file}");
                }
            }

            Assert.AreEqual(0, missing.Count,
                $"有 {missing.Count} 个 res://Assets/ 路径取不到资源（改路径改了一半 / 素材没导入）："
                + string.Join(" | ", missing.Count > 12 ? missing.GetRange(0, 12) : missing));
        }

        /// <summary>
        /// 【2026-11-20 口径纠正】`Assets/Icons/Color/` 的图元名必须按 `CardColor` 颜色枚举，
        /// **不得再出现组织／派系名**（早期规则把颜色与组织混用，图元曾叫 `weimushouwang.webp` 等；
        /// 目录同日先叫 `ColorLoyalty/`、后更正为 `Color/`，见下）。
        ///
        /// 判据不是"文件看着对不对"，而是这套键将来会被代码按颜色直接拼路径取图
        /// （`res://Assets/Icons/Color/{color}.webp`）。一旦有人按派系名放文件，
        /// 运行时取图会静默失败，且构筑界面已确认是颜色属性的主要显示点，影响面大。
        /// 目录按**属性名**（`Color`）而非用途名（`ColorLoyalty`）命名，与 `Domain/` 对称：
        /// 同一张颜色图既用于颜色忠诚显示，也用于卡面/筛选/统计条的颜色显示。
        /// 故在此钉死：顶层目录存在、每个 `CardColor` 都有图、目录内无多余文件。
        /// 2026-12-01 起 Brown 也有图元，但只作中立表现，不参与忠诚结算。
        /// </summary>
        public void TestColorIconsUseColorNames()
        {
            const string dir = "res://Assets/Icons/Color/";
            using var da = DirAccess.Open(dir);
            Assert.IsNotNull(da, $"缺少顶层目录 {dir}（颜色图元不得再挂在 Faction/Loyalty 或 ColorLoyalty 下）");

            var found = new List<string>();
            da.ListDirBegin();
            string f = da.GetNext();
            while (!string.IsNullOrEmpty(f))
            {
                // .import 是 Godot 给每张 .webp 生成的同目录伴生文件，不参与命名口径核对。
                if (!da.CurrentIsDir() && f.EndsWith(".webp", System.StringComparison.Ordinal)) found.Add(f);
                f = da.GetNext();
            }
            da.ListDirEnd();

            // 期望集合：CardColor 全部枚举值。
            // Brown 于 2026-12-01 起有 brown.webp（仅中立表现，不产生忠诚需求），故也必须在册。
            var expected = new List<string>();
            foreach (CardColor c in System.Enum.GetValues(typeof(CardColor)))
                expected.Add(c.ToString().ToLowerInvariant() + ".webp");

            var missing = new List<string>();
            foreach (string want in expected)
                if (found.IndexOf(want) < 0) missing.Add(want);
            Assert.AreEqual(0, missing.Count,
                "颜色图元缺失（需按 CardColor 枚举值命名、无损 WebP）：" + string.Join(" | ", missing));

            var extra = new List<string>();
            foreach (string got in found)
                if (expected.IndexOf(got) < 0) extra.Add(got);
            Assert.AreEqual(0, extra.Count,
                "颜色图元目录出现多余文件——若按组织/派系名命名请改用 CardColor 颜色名："
                + string.Join(" | ", extra));
        }

        // ---------------- helpers ----------------

        private static string LoadImagePath(string resPath)
        {
            if (resPath.Contains("/CouncilCards/", System.StringComparison.Ordinal))
                return ResourceLoader.Load<CouncilCardData>(resPath)?.CardImagePath;
            return ResourceLoader.Load<AreaCardData>(resPath)?.CardImagePath;
        }

        private static void CollectTres(string dir, List<string> hits, int depth)
        {
            if (depth > 4) return;
            using var da = DirAccess.Open(dir);
            if (da == null) return;
            da.ListDirBegin();
            string f = da.GetNext();
            while (!string.IsNullOrEmpty(f))
            {
                if (da.CurrentIsDir())
                {
                    if (!f.StartsWith(".", System.StringComparison.Ordinal))
                        CollectTres(dir + "/" + f, hits, depth + 1);
                }
                else if (f.EndsWith(".tres", System.StringComparison.Ordinal))
                {
                    hits.Add(dir + "/" + f);
                }
                f = da.GetNext();
            }
            da.ListDirEnd();
        }

        /// <summary>`res://` 路径里允许出现的字符（ASCII 单字节集，不含中文标点与空白）。</summary>
        private static bool IsResPathChar(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')
                   || c == '_' || c == '.' || c == '/' || c == '-';
        }

        /// <summary>递归收集目录下的 .cs / .tscn（只收源码与场景，不碰素材）。</summary>
        private static void CollectSources(string dir, List<string> hits, int depth)
        {
            if (depth > 8) return;
            using var da = DirAccess.Open(dir);
            if (da == null) return;
            da.ListDirBegin();
            string f = da.GetNext();
            while (!string.IsNullOrEmpty(f))
            {
                if (da.CurrentIsDir())
                {
                    if (!f.StartsWith(".", System.StringComparison.Ordinal))
                        CollectSources(dir + "/" + f, hits, depth + 1);
                }
                else if (f.EndsWith(".cs", System.StringComparison.Ordinal)
                         || f.EndsWith(".tscn", System.StringComparison.Ordinal))
                {
                    hits.Add(dir + "/" + f);
                }
                f = da.GetNext();
            }
            da.ListDirEnd();
        }

        private static void ScanJpg(string dir, List<string> hits, int depth)
        {
            using var da = DirAccess.Open(dir);
            if (da == null) return;
            da.ListDirBegin();
            string f = da.GetNext();
            while (!string.IsNullOrEmpty(f))
            {
                if (da.CurrentIsDir())
                {
                    if (!f.StartsWith(".", System.StringComparison.Ordinal))
                        ScanJpg(dir + "/" + f, hits, depth + 1);
                }
                else if (f.EndsWith(".jpg", System.StringComparison.Ordinal))
                {
                    hits.Add(dir.Replace("res://Cards/Image/", "") + "/" + f);
                }
                f = da.GetNext();
            }
            da.ListDirEnd();
        }

        private static int CountOccurrences(string src, string token)
        {
            int n = 0, at = 0;
            while (true)
            {
                int hit = src.IndexOf(token, at, System.StringComparison.Ordinal);
                if (hit < 0) return n;
                n++;
                at = hit + token.Length;
            }
        }

        private static string StripCommentLines(string src)
        {
            var sb = new StringBuilder(src.Length);
            foreach (var line in src.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", System.StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        private static string Read(string resRelative)
        {
            using var f = FileAccess.Open(resRelative, FileAccess.ModeFlags.Read);
            if (f == null) return "";
            return f.GetAsText();
        }
    }
}
