using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using Script.IO;
using Script.Enums;

namespace Script.Tests
{
    /// <summary>
    /// 【W-3 · 2026-11-13】Web 版"卡组存不下来"的回归契约。
    ///
    /// 报障：玩家在浏览器里组好卡组点「保存」，界面毫无反应，退出重进卡组消失。
    ///
    /// 根因（不是 Web 特有，是**导出包**特有）：组卡器把卡组写进 `res://Decks/…`。
    /// 编辑器里跑时 `res://` 指向工程目录、恰好可写，所以开发期从未暴露；
    /// 一旦导出（Web 或桌面），`res://` 变成 pck 内部、**只读** ——
    /// `FileAccess.Open(path, Write)` 返回 null，旧代码只 `PushError` 就 `return`，
    /// 于是"点了保存 = 什么都没发生"，玩家还以为存上了。
    ///
    /// 修法：写入一律 `user://Decks`（桌面＝用户数据目录，Web＝IndexedDB），
    /// 读取时两个目录合并、同名（显示名）以用户版优先；`Save` 改为返回 bool，
    /// 失败必须让玩家看见（不再静默）。
    ///
    /// 本套件钉死：
    ///  1. 保存路径**不得**落在 `res://`（这是本条报障的直接判据）；
    ///  2. 保存会自动建目录，且能原样读回（往返一致）；
    ///  3. 清单同时列出用户卡组与内置卡组，同名时取用户版；
    ///  4. 源码契约：组卡器里不得再出现 `res://Decks` 字面量（剔注释后扫描）；
    ///  5. 文件名清洗对中文/非法字符/空名都要给出确定结果。
    /// </summary>
    public class DeckStorageTests : TestRunner
    {
        private const string ProbeName = "__ts_deck_storage_probe__";
        private const string CollisionName = "__ts_default_deck_collision__";

        // ---------------- 1. 保存路径 ----------------

        public void Test保存路径必须落在user目录()
        {
            string p = DeckCatalog.SavePath("我的卡组");
            Assert.IsTrue(p.StartsWith(DeckCatalog.UserDeckDir + "/", StringComparison.Ordinal),
                "保存路径必须在 user://Decks 下，实际：" + p);
            Assert.IsFalse(p.StartsWith("res://", StringComparison.Ordinal),
                "保存路径落进 res:// 就是本条报障的根因（导出包里只读，写入必然静默失败），实际：" + p);
            Assert.IsTrue(p.EndsWith(".json", StringComparison.Ordinal), "卡组文件后缀必须是 .json，实际：" + p);
        }

        public void Test用户卡组判定()
        {
            Assert.IsTrue(DeckCatalog.IsUserDeck(DeckCatalog.SavePath("x")), "user://Decks 下的应判为用户卡组");
            Assert.IsFalse(DeckCatalog.IsUserDeck(DeckCatalog.DefaultDeckPath), "res://Decks 下的是内置卡组，不得判为用户卡组");
        }

        // ---------------- 2. 往返 ----------------

        public void Test保存后目录自动创建且能读回()
        {
            string path = DeckCatalog.SavePath(ProbeName);
            try
            {
                var deck = new DeckList { DeckName = "探针卡组" };
                deck.Cards.Add(new DeckList.DeckEntry
                {
                    TemplatePath = "res://Cards/Data/PlayerCards/BH/BH001_xunilangyouzhe.tres",
                    Copies = 3,
                });
                deck.Councils.Add(new DeckList.DeckEntry
                {
                    TemplatePath = "res://Cards/Data/CouncilCards/JC/MSJC009_mishe.tres",
                    Copies = 1,
                });

                bool ok = DeckListLoader.Save(deck, path);
                Assert.IsTrue(ok, "保存必须返回 true（false 意味着玩家会看到失败提示）");
                Assert.IsTrue(FileAccess.FileExists(path), "保存后文件必须真的存在：" + path);

                var back = DeckListLoader.Load(path);
                Assert.IsNotNull(back, "刚保存的卡组必须能读回");
                Assert.AreEqual("探针卡组", back.DeckName, "卡组名必须原样往返");
                Assert.AreEqual(1, back.Cards.Count, "卡牌条目数必须原样往返");
                Assert.AreEqual(3, back.Cards[0].Copies, "份数必须原样往返");
                Assert.AreEqual(1, back.Councils.Count, "秘社条目必须原样往返");
            }
            finally
            {
                RemoveIfExists(path);
            }
        }

        // ---------------- 3. 清单合并 + 用户优先 ----------------

        public void Test清单同时列出用户与内置卡组()
        {
            string path = DeckCatalog.SavePath(ProbeName);
            try
            {
                DeckListLoader.Save(new DeckList { DeckName = ProbeName }, path);

                var paths = DeckCatalog.ListDeckPaths();
                bool hasUser = false;
                bool hasBuiltin = false;
                foreach (var p in paths)
                {
                    if (string.Equals(p, path, StringComparison.Ordinal)) hasUser = true;
                    if (p.StartsWith(DeckCatalog.DeckDir + "/", StringComparison.Ordinal)) hasBuiltin = true;
                }

                Assert.IsTrue(hasUser, "清单里必须包含用户刚保存的卡组（否则组卡器下拉框看不到它）");
                Assert.IsTrue(hasBuiltin, "清单里必须仍包含内置卡组（否则 Web 版一个新玩家会看到空列表）");
            }
            finally
            {
                RemoveIfExists(path);
            }
        }

        public void Test同名卡组以用户版优先()
        {
            // 用一个内置卡组的显示名造冲突：用户目录里放一份同名文件，
            // 清单里该名字只应出现一次，且指向 user://（否则玩家改过的版本永远读不到）。
            string display = DeckCatalog.DisplayName(DeckCatalog.DefaultDeckPath);   // "default_deck"
            string probe = DeckCatalog.SavePath(display);
            byte[] backup = FileAccess.FileExists(probe) ? FileAccess.GetFileAsBytes(probe) : null;
            try
            {
                DeckListLoader.Save(new DeckList { DeckName = display }, probe);

                var paths = DeckCatalog.ListDeckPaths();
                int hits = 0;
                string hitPath = null;
                foreach (var p in paths)
                {
                    if (string.Equals(DeckCatalog.DisplayName(p), display, StringComparison.Ordinal))
                    {
                        hits++;
                        hitPath = p;
                    }
                }

                Assert.AreEqual(1, hits, "同名卡组在清单里只能出现一次（否则下拉框里会看到两个一样的名字）");
                Assert.IsTrue(DeckCatalog.IsUserDeck(hitPath), "同名时应取用户版，实际取到：" + hitPath);
            }
            finally
            {
                if (backup != null)
                {
                    using var f = FileAccess.Open(probe, FileAccess.ModeFlags.Write);
                    if (f != null) f.StoreBuffer(backup);
                }
                else RemoveIfExists(probe);
            }
        }

        // ---------------- 4. 源码契约 ----------------

        public void Test契约_组卡器不得把卡组写进res目录()
        {
            string src = StripCommentLines(Read("res://Script/UI/DeckBuilder.cs"));
            Assert.IsFalse(src.Contains("res://Decks", StringComparison.Ordinal),
                "DeckBuilder 里不得再出现 res://Decks：导出包里 res:// 只读，写进去必然静默失败（本条报障的根因）。"
                + "写入请走 DeckCatalog.SavePath（user://Decks）。");
        }

        public void Test契约_保存失败必须能被告知()
        {
            // 旧实现 Save 返回 void，失败只 PushError ⇒ UI 无从判断，只能装作成功了。
            string src = StripCommentLines(Read("res://Script/IO/DeckListLoader.cs"));
            Assert.IsTrue(src.Contains("public static bool Save(", StringComparison.Ordinal),
                "DeckListLoader.Save 必须返回 bool，调用方才能把失败提示给玩家");
        }

        /// <summary>
        /// 【2026-11-13 报障】卡组库面板开着时，鼠标在面板上**不得**触发卡组卡的悬浮预览。
        ///
        /// 机理：悬浮命中是"鼠标点 ∩ 卡组框里各组节点的 GlobalRect"，面板浮在它们上面，
        /// 两者在屏幕坐标上重叠 ⇒ 悬停在卡组名上，底下的卡片照样弹整卡预览（看起来像预览穿透面板）。
        /// 这条只能靠源码契约守：无头跑不出来（要真鼠标 + 真渲染）。
        /// </summary>
        public void Test契约_卡组库面板开着时不得触发卡组卡悬浮()
        {
            string src = StripCommentLines(Read("res://Script/UI/DeckBuilder.cs"));

            int hover = src.IndexOf("private void UpdateDeckHover", StringComparison.Ordinal);
            Assert.IsTrue(hover >= 0, "找不到 UpdateDeckHover（本契约的锚点）");
            string body = src.Substring(hover, Math.Min(1600, src.Length - hover));

            int guard = body.IndexOf("if (_deckLoadPanel != null && _deckLoadOpen", StringComparison.Ordinal);
            Assert.IsTrue(guard >= 0,
                "悬浮解析必须先看「卡组库面板是否开着」：否则鼠标在面板上时仍会命中底下的卡组卡");
            int poolGuard = body.IndexOf("if (_poolPanel != null", guard, StringComparison.Ordinal);
            Assert.IsTrue(poolGuard > guard, "卡组库面板的悬浮拦截须先于卡池面板检查");
            string libraryGuard = body.Substring(guard, poolGuard - guard);
            int hit = libraryGuard.IndexOf("_deckLoadPanel.GetGlobalRect().HasPoint(GetGlobalMousePosition())", StringComparison.Ordinal);
            int hide = libraryGuard.IndexOf("_hoverPreview.HidePreview();", StringComparison.Ordinal);
            int stop = libraryGuard.IndexOf("return;", StringComparison.Ordinal);
            Assert.IsTrue(hit >= 0 && hide > hit && stop > hide,
                "卡组库面板打开且鼠标命中时，必须关闭预览并中止本次悬浮解析");
        }

        // ---------------- 5. 文件名清洗 ----------------

        public void Test文件名清洗()
        {
            Assert.AreEqual("卡组", DeckCatalog.SanitizeFileName(null), "空名必须给出兜底名，不能拼出 \"/.json\"");
            Assert.AreEqual("卡组", DeckCatalog.SanitizeFileName("   "), "全空白同样兜底");

            string dirty = DeckCatalog.SanitizeFileName("a/b\\c:d*e?f\"g<h>i|j");
            foreach (char bad in new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' })
                Assert.IsFalse(dirty.IndexOf(bad) >= 0, "非法文件名字符必须被替换，残留：" + dirty);

            Assert.AreEqual("我的卡组", DeckCatalog.SanitizeFileName("我的卡组"), "中文名不得被改动");
            Assert.AreEqual("v1.2", DeckCatalog.SanitizeFileName("v1.2"), "中间的点是合法文件名字符，不得被替换");
            Assert.AreEqual("卡组x", DeckCatalog.SanitizeFileName("卡组x..."), "结尾的点必须去掉（Windows 不允许 `xxx.` 结尾）");
        }

        // ---------------- 辅助 ----------------

        private static void RemoveIfExists(string path)
        {
            if (FileAccess.FileExists(path)) DirAccess.RemoveAbsolute(path);
        }

        private static string Read(string resPath)
        {
            using var f = FileAccess.Open(resPath, FileAccess.ModeFlags.Read);
            return f == null ? "" : f.GetAsText();
        }

        private static string StripCommentLines(string src)
        {
            var sb = new StringBuilder(src.Length);
            foreach (var line in src.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>
        /// 【2026-11-29】卡组清单的「颜色」筛选口径＝卡组里每张卡**自身**的 `Colors` 取并集
        /// （不是打出所需的颜色忠诚）。用一张已知的紫卡组探针守门：
        ///   ① 紫色必在掩码里；② 无关颜色不在；③ 删掉文件后缓存的掩码不会"阴魂不散"
        ///   （`InvalidateFacets` 后重算为 0）。
        /// 反面验证：若改成读 `ColorLoyaltyRequirements`，紫卡的忠诚需求为空 ⇒ ① 立刻红。
        /// </summary>
        public void Test卡组颜色掩码按卡牌自身颜色()
        {
            const string probe = "__ts_deck_color_probe__";
            const string purpleCard = "res://Cards/Data/PlayerCards/BH/BH046_sixushuimu.tres";
            string path = DeckCatalog.SavePath(probe);

            var deck = new DeckList { DeckName = probe };
            deck.Cards.Add(new DeckList.DeckEntry { TemplatePath = purpleCard, Copies = 2 });
            Assert.IsTrue(DeckListLoader.Save(deck, path), "探针卡组应能写入");

            try
            {
                int mask = DeckCatalog.ColorMaskOf(path);
                Assert.IsTrue((mask & (1 << (int)CardColor.Purple)) != 0, "紫卡 ⇒ 掩码必须含紫");
                Assert.IsTrue((mask & (1 << (int)CardColor.Red)) == 0, "没有红卡 ⇒ 掩码不得含红");
                Assert.IsTrue((mask & (1 << (int)CardColor.Yellow)) == 0, "没有黄卡 ⇒ 掩码不得含黄");

                // 缓存命中后再删：InvalidateFacets 之后应重算出"读不到 ⇒ 0"
                Assert.AreEqual(mask, DeckCatalog.ColorMaskOf(path), "同一份卡组掩码应稳定（走缓存）");
                DirAccess.RemoveAbsolute(path);
                DeckCatalog.InvalidateFacets();
                Assert.AreEqual(0, DeckCatalog.ColorMaskOf(path), "文件已删 ⇒ 掩码应重算为 0（不得读旧缓存）");
            }
            finally
            {
                if (FileAccess.FileExists(path)) DirAccess.RemoveAbsolute(path);
                DeckCatalog.InvalidateFacets();
            }
        }
    }
}
