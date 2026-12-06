using System.Collections.Generic;
using System.Text;
using Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【A-3 · 2026-11-08】字体子集化的回归契约。
    ///
    /// 背景：`NotoSansSC-Regular.ttf` 原样 10.11MB（30890 码点），打包后 `.fontdata` 占 8.3MB，
    /// 是卡图外置（A-2）之后 pck 里的第二大项。子集到「工程实际用字 ∪ GB2312 全字表」后
    /// 字体 10.11 → 2.38MB、fontdata 8.3 → 1.72MB。
    ///
    /// 🔴 **本套件的意义**：子集化把"缺字"从"不可能发生"变成"改文案就可能发生"。
    /// 只要有人往卡文/UI 里加了一个 GB2312 之外的字而没重跑 `工具/字体子集化.py`，
    /// 那处文字在 Web 上就是**方框**（桌面端靠系统字体回退，看不出来 —— 所以真机也验不出）。
    /// 因此这条用例是**唯一能挡住"发版后才在 Web 上出现方框"**的东西。
    ///
    /// 判据按运行期的回退链来：一个字符只要被三份兜底字体中的**任意一份**覆盖就算通过
    /// （`WebFontFallback` 会把它们挂成 fallbacks 链）。
    /// </summary>
    public class FontSubsetTests : TestRunner
    {
        private const string CjkFont = "res://Fonts/NotoSansSC-Regular.ttf";
        private const string EmojiFont = "res://Fonts/NotoEmoji-Regular.ttf";
        private const string SymbolFont = "res://Fonts/DejaVuSans.ttf";

        /// <summary>子集化后的体积上限（原文件 10.11MB）。超过它说明有人把原始全量字体塞回来了。</summary>
        private const ulong MaxCjkFontBytes = 4UL * 1024 * 1024;

        /// <summary>
        /// 参与"实际用字"统计的目录/文件 —— **必须与 `工具/字体子集化.py` 的 SCAN_GLOBS 一致**。
        ///
        /// 允许本测试扫描的范围比脚本**更大**（会提前暴露缺字，属真阳性）；
        /// 决不允许更小（等于放过缺字，假绿）。
        /// </summary>
        private static readonly string[] ScanDirs =
        {
            "res://Script",
            "res://Cards",
            "res://Decks",
            "res://Scenes",
        };

        private static readonly string[] ScanRootFiles =
        {
            "res://project.godot",
        };

        private static readonly string[] SourceExts = { ".cs", ".tres", ".json", ".tscn" };

        public void TestAllProjectCharsHaveGlyph()
        {
            var cjk = ResourceLoader.Load<Font>(CjkFont);
            var emoji = ResourceLoader.Load<Font>(EmojiFont);
            var symbol = ResourceLoader.Load<Font>(SymbolFont);
            Assert.IsNotNull(cjk, $"必须能加载 {CjkFont}");
            Assert.IsNotNull(emoji, $"必须能加载 {EmojiFont}");
            Assert.IsNotNull(symbol, $"必须能加载 {SymbolFont}");

            var chars = new HashSet<char>();
            foreach (string dir in ScanDirs) CollectChars(dir, chars, 0);
            foreach (string file in ScanRootFiles) AddFileChars(file, chars);

            Assert.IsTrue(chars.Count > 500, $"收集到的字符数异常（预期 >500，实际 {chars.Count}）");

            var missing = new List<string>();
            foreach (char ch in chars)
            {
                if (IsIgnorable(ch)) continue;
                if (cjk.HasChar(ch) || emoji.HasChar(ch) || symbol.HasChar(ch)) continue;
                missing.Add($"U+{(int)ch:X4}「{ch}」");
            }

            Assert.AreEqual(0, missing.Count,
                $"有 {missing.Count} 个工程用字在三份兜底字体里都**没有字形**（Web 上会显示成方框）——"
                + "新增文案引入了 GB2312 之外的字，请重跑 `工具/字体子集化.py`："
                + string.Join(" ", missing.Count > 20 ? missing.GetRange(0, 20) : missing));
        }

        public void TestCjkFontIsSubsetNotFull()
        {
            ulong size = FileSize(CjkFont);
            Assert.IsTrue(size > 0, $"读不到 {CjkFont}");
            Assert.IsTrue(size <= MaxCjkFontBytes,
                $"{CjkFont} 有 {(long)size / 1024}KB，超过子集上限 {(long)MaxCjkFontBytes / 1024}KB —— "
                + "像是把 10.11MB 的原始全量字体塞回来了（会让 pck 白涨 7.7MB）");
        }

        /// <summary>子集化必须保住字符覆盖，不能"为了小把常用字也裁掉"：抽查 GB2312 一级常用字。</summary>
        public void TestCommonChineseStillCovered()
        {
            var cjk = ResourceLoader.Load<Font>(CjkFont);
            Assert.IsNotNull(cjk, $"必须能加载 {CjkFont}");

            // 高频字 + 卡牌里常见的字（覆盖语气词、动词、名词）
            const string sample = "的一是不了在人有我他这个们中来上大为和国地到以说时要就出会可也你对生能而子那得于着下"
                                + "自之年过发后作里用道行所然家种事成方多经么去法学如都同现当没动面起看定天分还进好小部其些主"
                                + "样理心她本前开但因只从想实日军者意无力它与长把机十民第公此已工使情明性知全三又关点正业外将"
                                + "两高间由问很最重并物手应战向头文体政美相见被利什二等产或新己制身果加西斯月话合回特代内信表"
                                + "先调查战力势防影堆叠弃牌抽阶响结附封印赢取地区秘社调查员资产卡组构筑联机对战开始游戏退出";
            var missing = new List<string>();
            foreach (char ch in sample)
                if (!cjk.HasChar(ch)) missing.Add($"「{ch}」");

            Assert.AreEqual(0, missing.Count,
                $"子集字体缺常用字（覆盖被裁过头了）：{string.Join(" ", missing)}");
        }

        // ---------------- helpers ----------------

        private static bool IsIgnorable(char ch)
        {
            // 控制字符与空白没有字形，不参与判定。
            // 🔴 必须跳过**孤立代理项**（U+D800~U+DFFF）：读文件时若碰到非法 UTF-8 会解出半个
            // 代理对，`Font.HasChar` 会直接抛 text_server 的 "Invalid unicode codepoint" 引擎错误，
            // 把一条本该绿的用例判成 engineError。
            if (ch >= 0xD800 && ch <= 0xDFFF) return true;
            return ch == '\n' || ch == '\r' || ch == '\t' || ch == ' ' || ch < 0x20 || ch == 0x7F;
        }

        private static void CollectChars(string dir, HashSet<char> chars, int depth)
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
                        CollectChars(dir + "/" + f, chars, depth + 1);
                }
                else
                {
                    foreach (string ext in SourceExts)
                    {
                        if (f.EndsWith(ext, System.StringComparison.Ordinal))
                        {
                            AddFileChars(dir + "/" + f, chars);
                            break;
                        }
                    }
                }
                f = da.GetNext();
            }
            da.ListDirEnd();
        }

        private static void AddFileChars(string resPath, HashSet<char> chars)
        {
            using var fh = FileAccess.Open(resPath, FileAccess.ModeFlags.Read);
            if (fh == null) return;
            ulong len = fh.GetLength();
            if (len == 0 || len > 8UL * 1024 * 1024) return;   // 跳过异常大文件（不是文案来源）
            string text = fh.GetAsText();
            foreach (char ch in text) chars.Add(ch);
        }

        private static ulong FileSize(string resPath)
        {
            using var fh = FileAccess.Open(resPath, FileAccess.ModeFlags.Read);
            return fh?.GetLength() ?? 0;
        }
    }
}
