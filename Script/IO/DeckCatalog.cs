using System;
using System.Collections.Generic;
using System.Text;
using Godot;

namespace Script.IO
{
    /// <summary>
    /// 【大厅/房间 UI · 增量 C】**卡组目录清单**：枚举玩家卡组与内置卡组，供房间页/组卡器下拉框使用。
    ///
    /// 两个目录，语义不同：
    ///  · <see cref="DeckDir"/>（`res://Decks`）＝**内置卡组**，随 pck 分发、**只读**；
    ///  · <see cref="UserDeckDir"/>（`user://Decks`）＝**玩家卡组**，可写。桌面落用户数据目录，Web 落 IndexedDB。
    ///
    /// 🔴【2026-11-13 报障修复】此前组卡器**把卡组写进 `res://Decks`**，而导出包里 `res://` 是 pck 内部、
    /// 只读：`FileAccess.Open(..., Write)` 直接返回 null，于是 Web 版表现为"点保存没反应、卡组消失"
    /// （桌面导出其实一样坏，只是平时都在编辑器里跑、`res://` 恰好可写，从没暴露）。
    /// 现在写入一律走 `user://Decks`，读取时**两个目录合并**，同名以用户版优先（玩家改过内置卡组就覆盖它）。
    ///
    ///  · 卡组文件＝目录下的 `*.json`（与 <see cref="DeckListLoader"/> 读取格式一致）；
    ///  · 返回**按文件名排序**的全路径列表，显示名取不含扩展名的文件名；
    ///  · 目录打不开时返回空列表，调用方回退到 <see cref="DefaultDeckPath"/>。
    /// </summary>
    public static class DeckCatalog
    {
        /// <summary>内置卡组目录（pck 内，只读）。</summary>
        public const string DeckDir = "res://Decks";

        /// <summary>玩家卡组目录（可写；Web 上由引擎映射到 IndexedDB）。</summary>
        public const string UserDeckDir = "user://Decks";

        /// <summary>
        /// 【账号 · 2026-11-13】**云端卡组的本地镜像**（`user://CloudDecks`）。
        ///
        /// 它**不是真源**：真源在服务端账号档案里。这里只是"同步下来的一份缓存"，作用有两个：
        ///  ① 组卡器/房间页的卡组清单是**同步读取**的（下拉框构建时不能等网络往返）；
        ///  ② 断网时玩家仍能看到自己云端有哪些卡组（只是改不了）。
        /// 由 `CloudDeckCache` 在每次同步/保存后整体覆写；未登录时目录会被清空（游客不能用云端卡组）。
        /// </summary>
        public const string CloudDeckDir = "user://CloudDecks";

        /// <summary>兜底卡组（目录为空/不可读时使用；与单机默认一致）。</summary>
        public const string DefaultDeckPath = DeckDir + "/default_deck.json";

        /// <summary>卡组的来源（界面要显示，玩家据此知道"删了会不会丢"）。</summary>
        public enum DeckSource
        {
            /// <summary>云端（账号里那份；换设备也在）。</summary>
            Cloud = 0,
            /// <summary>本地（这台设备上的，未登录或未同步）。</summary>
            Local = 1,
            /// <summary>随包内置（只读，删不掉）。</summary>
            Builtin = 2,
        }

        /// <summary>该路径属于哪一类来源。</summary>
        public static DeckSource SourceOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return DeckSource.Builtin;
            if (path.StartsWith(CloudDeckDir + "/", StringComparison.Ordinal)) return DeckSource.Cloud;
            if (path.StartsWith(UserDeckDir + "/", StringComparison.Ordinal)) return DeckSource.Local;
            return DeckSource.Builtin;
        }

        /// <summary>
        /// 枚举**三**个目录下的卡组全路径。顺序即优先级：云端 ＞ 本地 ＞ 内置。
        ///
        /// 去重口径（用户已确认）：
        ///  · **云端与本地「名字相同且内容（JSON）也完全相同」⇒ 只显示云端那份**（玩家看到的是"一份"，
        ///    不会因为两边都有而出现两个一模一样的选择）；
        ///  · 名字相同但内容不同 ⇒ **两份都显示**（这不是重复，是两个不同版本的卡组；同步时服务端会给
        ///    云端那份自动改名，同步完名字就不再相同了）；
        ///  · 内置卡组：只要有同名（云端或本地）就在列表里隐去，保持"玩家改过内置卡组就覆盖它"的老行为。
        /// </summary>
        public static List<string> ListDeckPaths()
        {
            var cloud = ScanDir(CloudDeckDir);
            var local = ScanDir(UserDeckDir);
            var builtin = ScanDir(DeckDir);

            var list = new List<string>(cloud.Count + local.Count + builtin.Count);
            var takenNames = new HashSet<string>(StringComparer.Ordinal);

            // ① 云端：全部保留
            foreach (string p in cloud)
            {
                takenNames.Add(DisplayName(p));
                list.Add(p);
            }

            // ② 本地：与云端同名时比内容，完全相同就隐去
            int hiddenDuplicates = 0;
            foreach (string p in local)
            {
                string name = DisplayName(p);
                if (takenNames.Contains(name) && JsonEquals(p, FirstPathWithName(cloud, name)))
                {
                    hiddenDuplicates++;
                    continue;
                }
                takenNames.Add(name);
                list.Add(p);
            }

            // ③ 内置：只补"名字还没出现过的"
            int builtinAdded = 0;
            foreach (string p in builtin)
            {
                if (takenNames.Add(DisplayName(p))) { list.Add(p); builtinAdded++; }
            }

            // 排序仍用只折叠 ASCII 的安全比较器（见下方历史说明，中文名 + OrdinalIgnoreCase ⇒ wasm abort）
            WebSafeText.SortIgnoreCaseAscii(list);

            GD.Print($"[DeckCatalog] 卡组清单：云端 {WebSafeText.Int(cloud.Count)}"
                + $" + 本地 {WebSafeText.Int(local.Count - hiddenDuplicates)}（与云端完全一致隐去 {WebSafeText.Int(hiddenDuplicates)}）"
                + $" + 内置 {WebSafeText.Int(builtinAdded)}");
            return list;
        }

        /// <summary>
        /// 【账号 · 2026-11-13】把 <see cref="ListDeckPaths"/> 的结果**按来源分组**，顺序固定为
        /// 云端 → 本地 → 内置（＝真源优先级），组内保持原有的名字序。
        ///
        /// 为什么分组要放在 IO 层而不是界面里各写一遍 `if (SourceOf(p) == …)`：
        /// 组卡器、房间页、以后可能还有的"云端卡组管理"都要这份分组，规则一散就会出现
        /// "组卡器把某份算成云端、删除时又按本地删"这类对不上的事故。
        /// 空组也会返回（调用方自己决定要不要显示"云端 0"），这样组序永远稳定。
        /// </summary>
        public static List<KeyValuePair<DeckSource, List<string>>> GroupBySource()
        {
            var groups = new List<KeyValuePair<DeckSource, List<string>>>
            {
                new KeyValuePair<DeckSource, List<string>>(DeckSource.Cloud, new List<string>()),
                new KeyValuePair<DeckSource, List<string>>(DeckSource.Local, new List<string>()),
                new KeyValuePair<DeckSource, List<string>>(DeckSource.Builtin, new List<string>()),
            };

            foreach (string p in ListDeckPaths())
            {
                switch (SourceOf(p))
                {
                    case DeckSource.Cloud: groups[0].Value.Add(p); break;
                    case DeckSource.Local: groups[1].Value.Add(p); break;
                    default: groups[2].Value.Add(p); break;
                }
            }
            return groups;
        }

        /// <summary>只列本地卡组（`user://Decks`）—— 登录后自动同步上传的就是这些。</summary>
        public static List<string> ListLocalDeckPaths() => ScanDir(UserDeckDir);

        /// <summary>只列云端镜像（`user://CloudDecks`）。</summary>
        public static List<string> ListCloudDeckPaths() => ScanDir(CloudDeckDir);

        /// <summary>扫描一个目录下的 `*.json`（不排序、不去重）。目录不存在返回空列表。</summary>
        private static List<string> ScanDir(string dirPath)
        {
            var result = new List<string>();
            var dir = DirAccess.Open(dirPath);
            if (dir == null)
            {
                // user://Decks、user://CloudDecks 在玩家第一次保存/同步之前并不存在，属正常，不打错误刷日志
                if (string.Equals(dirPath, DeckDir, StringComparison.Ordinal))
                    GD.PrintErr($"[DeckCatalog] 无法打开内置卡组目录：{dirPath}（导出构建请把 Decks/*.json 加入导出过滤）");
                return result;
            }

            int guard = 0;
            dir.ListDirBegin();
            string name = dir.GetNext();
            while (!string.IsNullOrEmpty(name))
            {
                if (++guard > 5000) { GD.PrintErr("[DeckCatalog] 目录项过多，提前中断"); break; }
                bool isDir = dir.CurrentIsDir();
                // EndsWith 的 OrdinalIgnoreCase 在比较区间含非 ASCII 时同样会落到 ICU（见 WebSafeText 类头），
                // 目录里存在中文名文件时这是真风险 ⇒ 统一用只折叠 ASCII 的安全版本。
                if (!isDir && WebSafeText.EndsWithIgnoreCaseAscii(name, ".json"))
                    result.Add(dirPath + "/" + name);
                name = dir.GetNext();
            }
            dir.ListDirEnd();
            return result;
        }

        private static string FirstPathWithName(List<string> paths, string displayName)
        {
            foreach (string p in paths)
                if (string.Equals(DisplayName(p), displayName, StringComparison.Ordinal)) return p;
            return null;
        }

        /// <summary>
        /// 两个卡组文件的**内容**是否逐字一致。
        /// 只在"名字相同"时才调用（绝大多数情况一次都不读盘），所以代价可以忽略。
        /// 任一侧读不出来时按"不同"处理 —— 宁可多显示一份，也不能把玩家真正的卡组藏起来。
        /// </summary>
        private static bool JsonEquals(string pathA, string pathB)
        {
            if (string.IsNullOrEmpty(pathA) || string.IsNullOrEmpty(pathB)) return false;
            string a = ReadAllTextSafe(pathA);
            string b = ReadAllTextSafe(pathB);
            if (a == null || b == null) return false;
            return string.Equals(a, b, StringComparison.Ordinal);
        }

        private static string ReadAllTextSafe(string path)
        {
            try
            {
                using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
                return f?.GetAsText();
            }
            catch (Exception) { return null; }
        }

        /// <summary>玩家卡组目录是否存在；不存在则递归创建。返回创建/检查结果。</summary>
        public static Error EnsureUserDeckDir()
        {
            if (DirAccess.DirExistsAbsolute(UserDeckDir)) return Error.Ok;
            var err = DirAccess.MakeDirRecursiveAbsolute(UserDeckDir);
            if (err != Error.Ok && err != Error.AlreadyExists)
                GD.PrintErr($"[DeckCatalog] 无法创建玩家卡组目录 {UserDeckDir}：{err}");
            return err;
        }

        /// <summary>
        /// 组卡器保存路径：**永远**落在 <see cref="UserDeckDir"/> 下（按显示名覆盖同名文件）。
        /// 名字里的非法文件名字符会被替换成下划线，因此"改个名字再存"会生成新文件，符合预期。
        /// </summary>
        public static string SavePath(string displayName)
        {
            return UserDeckDir + "/" + SanitizeFileName(displayName) + ".json";
        }

        /// <summary>该路径是否是玩家目录里的卡组（即"可覆盖/可删除"的那一类）。</summary>
        public static bool IsUserDeck(string path)
        {
            return !string.IsNullOrEmpty(path) && path.StartsWith(UserDeckDir + "/", StringComparison.Ordinal);
        }

        /// <summary>该路径是否是云端卡组的本地镜像（只由同步逻辑写，玩家不能直接改）。</summary>
        public static bool IsCloudDeck(string path)
        {
            return !string.IsNullOrEmpty(path) && path.StartsWith(CloudDeckDir + "/", StringComparison.Ordinal);
        }

        /// <summary>云端镜像里某份卡组的文件路径（同步时写入用）。</summary>
        public static string CloudPath(string displayName)
            => CloudDeckDir + "/" + SanitizeFileName(displayName) + ".json";

        /// <summary>确保云端镜像目录存在。</summary>
        public static Error EnsureCloudDeckDir()
        {
            if (DirAccess.DirExistsAbsolute(CloudDeckDir)) return Error.Ok;
            var err = DirAccess.MakeDirRecursiveAbsolute(CloudDeckDir);
            if (err != Error.Ok && err != Error.AlreadyExists)
                GD.PrintErr($"[DeckCatalog] 无法创建云端卡组镜像目录 {CloudDeckDir}：{err}");
            return err;
        }

        /// <summary>
        /// 【账号】**切换账号/退出登录时必须清空云端镜像**。
        /// 不清的话，A 的卡组会出现在 B 的列表里 —— 这是最容易做的"数据串号"事故，
        /// 而且看起来完全像正常数据（玩家会以为官方把他的卡组搞混了）。
        /// </summary>
        public static int ClearCloudDecks()
        {
            var dir = DirAccess.Open(CloudDeckDir);
            if (dir == null) return 0;

            int removed = 0;
            dir.ListDirBegin();
            string name = dir.GetNext();
            int guard = 0;
            while (!string.IsNullOrEmpty(name))
            {
                if (++guard > 5000) break;
                if (!dir.CurrentIsDir() && WebSafeText.EndsWithIgnoreCaseAscii(name, ".json"))
                {
                    if (dir.Remove(name) == Error.Ok) removed++;
                    else GD.PrintErr($"[DeckCatalog] 删除云端镜像失败：{name}");
                }
                name = dir.GetNext();
            }
            dir.ListDirEnd();
            return removed;
        }

        /// <summary>
        /// 把卡组名变成安全文件名。
        ///
        /// 不用 `System.IO.Path.GetInvalidFileNameChars()`：wasm 上 System.IO 的实现与桌面不一致
        /// （本工程已有先例），这里用固定字符集，行为在所有平台完全一致。
        /// 同时去掉控制字符、首尾空白与结尾的点（Windows 不允许 `xxx.` 结尾）。
        /// </summary>
        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "卡组";

            var sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                bool bad = c < ' ' || c == '\\' || c == '/' || c == ':' || c == '*' || c == '?'
                        || c == '"' || c == '<' || c == '>' || c == '|';
                sb.Append(bad ? '_' : c);
            }
            string s = sb.ToString().Trim().TrimEnd('.');
            return string.IsNullOrEmpty(s) ? "卡组" : s;
        }

        /// <summary>列表为空时给出可用路径：优先默认卡组，其次目录里的第一个，最后仍是默认路径。</summary>
        public static string ResolveInitialDeck(IReadOnlyList<string> available, string preferred)
        {
            if (!string.IsNullOrEmpty(preferred) && FileAccess.FileExists(preferred)) return preferred;
            if (available != null && available.Count > 0)
            {
                // 【2026-10-13】原为 string.Equals(..., OrdinalIgnoreCase)：两侧都是含中文的 res:// 路径，
                // 比较到第 13 个字符就会跌进 ICU 路径 -> Web 上 abort。改用 ASCII 折叠的安全比较。
                foreach (var p in available) if (WebSafeText.EqualsIgnoreCaseAscii(p, DefaultDeckPath)) return p;
                return available[0];
            }
            return DefaultDeckPath;
        }

        /// <summary>
        /// 下拉框里的显示文本：**名字 + 来源**。
        /// 来源是玩家最需要知道的一件事 —— "云端"表示换设备也在，"本地"表示只在这台机器，
        /// "内置"表示随包样例。没有这个后缀，玩家删掉本地那份会以为云端那份也没了。
        /// </summary>
        public static string LabelOf(string path)
        {
            string name = DisplayName(path);
            switch (SourceOf(path))
            {
                case DeckSource.Cloud: return name + "（云端）";
                case DeckSource.Local: return name + "（本地）";
                default: return name + "（内置）";
            }
        }

        /// <summary>显示名＝不含扩展名的文件名（下拉框展示用）。</summary>
        public static string DisplayName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "（无）";

            int slash = path.LastIndexOf('/');
            string file = slash >= 0 ? path.Substring(slash + 1) : path;
            int dot = file.LastIndexOf('.');
            return dot > 0 ? file.Substring(0, dot) : file;
        }

        // ============================================================
        // 【2026-11-29 · 卡组清单颜色筛选】卡组"属于哪些颜色"
        //   口径＝卡组里每张卡**自身**的 `Colors` 取并集（不是打出所需的颜色忠诚）；
        //   位掩码 bit = (int)CardColor（棕 0 / 黄 1 / … / 红 8）。
        // 为什么要缓存：清单每次展开/改筛选都要重建，逐个卡组读 JSON + 逐张查模板
        //   是几十次文件 IO；缓存后只在保存/删除时失效（`InvalidateFacets`）。
        // ============================================================
        private static readonly Dictionary<string, int> ColorMaskCache =
            new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>卡组构成里出现过的颜色（位掩码）。读不到文件时返回 0（任何颜色筛选都不命中）。</summary>
        public static int ColorMaskOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return 0;
            if (ColorMaskCache.TryGetValue(path, out int cached)) return cached;

            int mask = 0;
            // 文件已被删掉（例如刚在清单里删完、缓存还没失效）：直接 0，别再走 Load 打一条错误日志
            if (!FileAccess.FileExists(path))
            {
                ColorMaskCache[path] = 0;
                return 0;
            }
            var deck = DeckListLoader.Load(path);
            if (deck != null)
            {
                foreach (var entry in deck.Cards)
                {
                    var data = CardTemplateLookup.LoadPlayerByPath(entry.TemplatePath);
                    if (data?.Colors == null) continue;
                    foreach (var c in data.Colors) mask |= 1 << (int)c;
                }
            }
            ColorMaskCache[path] = mask;
            return mask;
        }

        /// <summary>清单内容变了（保存/删除/云端同步）后调用：清掉颜色缓存。</summary>
        public static void InvalidateFacets()
        {
            ColorMaskCache.Clear();
        }
    }
}
