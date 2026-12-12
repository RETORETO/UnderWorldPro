using Godot;
using System.Collections.Generic;

namespace Script.IO
{
/// <summary>
/// 卡组 JSON 读写器（纯工具，无节点依赖）。
/// 卡组文件结构：
/// {
///   "deckName": "默认对局卡组",
///   "cards":    [ { "templatePath": "res://.../JC001_xxx.tres", "copies": 3 }, ... ],
///   "councils": [ { "templatePath": "res://.../MSJC001_xxx.tres", "copies": 1 } ]
/// }
/// 使用 Godot.FileAccess 读写 res:// 路径（System.IO 无法直接访问资源路径）。
/// </summary>
public static class DeckListLoader
{
    /// <summary>秘社缺失时的兜底默认秘社（与旧 GameInitializer.DefaultCouncilPath 一致）。</summary>
    private const string FallbackCouncilPath = "res://Cards/Data/CouncilCards/JC/MSJC009_mishe.tres";

    /// <summary>
    /// 读取卡组 JSON。councils 为空时自动补一条默认秘社，保证对局始终有秘社可用。
    /// 文件不存在或解析失败时返回 null（调用方应决定兜底策略）。
    /// </summary>
    public static DeckList Load(string path)
    {
        if (!FileAccess.FileExists(path))
        {
            GD.PushError($"[DeckListLoader] 卡组文件不存在: {path}");
            return null;
        }

        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null)
        {
            GD.PushError($"[DeckListLoader] 无法打开卡组文件: {path}");
            return null;
        }

        string text = file.GetAsText();
        var json = Json.ParseString(text);
        if (json.VariantType == Variant.Type.Nil)
        {
            GD.PushError($"[DeckListLoader] 卡组 JSON 解析失败: {path}");
            return null;
        }

        return BuildFromRoot(json.As<Godot.Collections.Dictionary>(), path);
    }

    /// <summary>
    /// 【联机·服务端校验用】从 **JSON 文本**解析卡组（服务端不一定持有客户端本地的卡组文件）。
    /// 语义与 <see cref="Load"/> 完全一致（含"无秘社则补默认秘社"兜底）；解析失败返回 null。
    /// </summary>
    public static DeckList LoadFromText(string jsonText, string sourceLabel = "(inline)")
    {
        if (string.IsNullOrWhiteSpace(jsonText))
        {
            GD.PushError($"[DeckListLoader] 卡组 JSON 为空: {sourceLabel}");
            return null;
        }
        var json = Json.ParseString(jsonText);
        if (json.VariantType != Variant.Type.Nil && json.VariantType == Variant.Type.Dictionary)
            return BuildFromRoot(json.As<Godot.Collections.Dictionary>(), sourceLabel);
        GD.PushError($"[DeckListLoader] 卡组 JSON 解析失败: {sourceLabel}");
        return null;
    }

    /// <summary>把已解析的根字典装配为 `DeckList`（`Load` 与 `LoadFromText` 共用，避免两份解析逻辑）。</summary>
    private static DeckList BuildFromRoot(Godot.Collections.Dictionary root, string sourceLabel)
    {
        var deck = new DeckList();
        if (root.ContainsKey("deckName")) deck.DeckName = root["deckName"].AsString();
        if (root.ContainsKey("coreCharacterPath") && root["coreCharacterPath"].VariantType == Variant.Type.String)
        {
            string corePath = root["coreCharacterPath"].AsString();
            if (!IsIgnoredPlayerCardPath(corePath)) deck.CoreCharacterPath = corePath;
            else deck.ExcludedTemplatePath = corePath;
        }

        if (root.ContainsKey("cards") && root["cards"].VariantType == Variant.Type.Array)
        {
            foreach (var item in root["cards"].As<Godot.Collections.Array>())
            {
                var e = ParseEntry(item);
                if (e == null) continue;
                if (IsIgnoredPlayerCardPath(e.TemplatePath)) deck.ExcludedTemplatePath ??= e.TemplatePath;
                else deck.Cards.Add(e);
            }
        }

        if (root.ContainsKey("councils") && root["councils"].VariantType == Variant.Type.Array)
        {
            var councils = root["councils"].As<Godot.Collections.Array>();
            var first = councils.Count > 0 ? ParseEntry(councils[0]) : null;
            if (first != null)
            {
                first.Copies = 1;
                deck.Councils.Add(first);
            }
        }

        // 兜底：无秘社则补默认，保证 SetupCouncils 有数据
        if (deck.Councils.Count == 0)
        {
            deck.Councils.Add(new DeckList.DeckEntry { TemplatePath = FallbackCouncilPath, Copies = 1 });
        }
        _ = sourceLabel;
        return deck;
    }

    /// <summary>
    /// 把卡组序列化为 JSON **文本**（不落盘）。
    /// 用途：**联机客户端把卡组内联提交给服务端**（服务端不一定持有客户端本机的卡组文件）。
    /// 与 <see cref="Save"/> 使用同一字段名，保证服务端 `LoadFromText` 能解析。
    /// </summary>
    public static string ToJsonText(DeckList deck)
    {
        if (deck == null) return null;
        var root = new Godot.Collections.Dictionary
        {
            ["deckName"] = deck.DeckName,
            ["cards"] = ToArray(deck.Cards),
            ["councils"] = ToArray(deck.Councils),
        };
        if (!string.IsNullOrWhiteSpace(deck.CoreCharacterPath)) root["coreCharacterPath"] = deck.CoreCharacterPath;
        return Json.Stringify(root);
    }

    /// <summary>
    /// 将卡组序列化写回 JSON 文件（覆盖式）。
    ///
    /// 🔴 路径必须是**可写**的（`user://`，或编辑器里的 `res://`）。导出包里的 `res://` 是 pck 内部、
    /// 只读 —— 写进去会拿不到文件句柄。这条以前没人发现，是因为平时都在编辑器里跑、`res://` 恰好可写；
    /// 一旦导出（Web 或桌面），组卡器的"保存"就变成静默失败。
    /// </summary>
    /// <returns>true＝已写入；false＝失败（调用方必须提示玩家，不能装作存上了）。</returns>
    public static bool Save(DeckList deck, string path)
    {
        EnsureDirOf(path);

        string text = ToJsonText(deck);
        {
            using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write);
            if (file == null)
            {
                GD.PushError($"[DeckListLoader] 无法写入卡组文件: {path}"
                    + "（导出包里的 res:// 只读，玩家卡组必须写 user://）");
                return false;
            }
            file.StoreString(text);
            file.Flush();
        }   // ← 离开作用域即关闭句柄，下面的 IndexedDB 同步才拿得到完整内容

        // 【2026-11-13】Web 上 user:// 是 IndexedDB 上的 IDBFS：写进内存 FS 之后还要 syncfs 才真正落盘。
        // 引擎在页面卸载时会同步一次，但"直接关标签页 / 手机切后台被回收"根本等不到那一步 ⇒ 主动催一次。
        FlushWebUserFs();

        GD.Print($"[DeckListLoader] 卡组已保存: {path}（卡 {deck.TotalCardCount} 张 / 秘社 {deck.TotalCouncilCount} 张）");
        return true;
    }

    /// <summary>确保 <paramref name="path"/> 的父目录存在（`user://Decks` 在首次保存前并不存在）。</summary>
    private static void EnsureDirOf(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        int slash = path.LastIndexOf('/');
        if (slash <= 0) return;
        string dir = path.Substring(0, slash);
        if (DirAccess.DirExistsAbsolute(dir)) return;
        var err = DirAccess.MakeDirRecursiveAbsolute(dir);
        if (err != Error.Ok && err != Error.AlreadyExists)
            GD.PrintErr($"[DeckListLoader] 无法创建目录 {dir}：{err}");
    }

    /// <summary>
    /// Web 专用：把内存文件系统同步到 IndexedDB。
    /// 非 Web 平台直接返回；Web 上即使 `syncfs` 不可用也只是少一层保险，不影响本次写入。
    /// </summary>
    public static void FlushWebUserFs()
    {
        if (!OS.HasFeature("web")) return;
        try
        {
            // 无痕模式 / 禁用站点数据时这里会是 false —— 那种情况下写进去的卡组关页面就没，
            // 必须让玩家知道（否则又是一次"存了但没了"的报障）。
            GD.Print("[DeckListLoader] Web 文件系统可持久化：" + (OS.IsUserfsPersistent() ? "是" : "否（无痕模式或禁用了站点数据）"));

            // FS 在 emscripten 的 MODULARIZE 模式下不一定是全局，两种形态都兜住
            JavaScriptBridge.Eval(
                "(function(){try{var fs=(typeof FS!=='undefined')?FS:((typeof Module!=='undefined'&&Module.FS)?Module.FS:null);"
                + "if(!fs||!fs.syncfs)return 0;fs.syncfs(false,function(e){if(e)console.warn('[UWPro] syncfs failed',e);});return 1;}"
                + "catch(e){return -1;}})()",
                true);
        }
        catch (System.Exception e)
        {
            GD.PrintErr("[DeckListLoader] IndexedDB 同步调用失败（不影响本次写入）：" + e.Message);
        }
    }

    // ---- 内部辅助 ----

    internal static bool IsIgnoredPlayerCardPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        string stem = System.IO.Path.GetFileNameWithoutExtension(path);
        return path.Contains("/PlayerCards/TK/", System.StringComparison.Ordinal)
            || stem.StartsWith("TK", System.StringComparison.Ordinal)
            || stem.StartsWith("ZH", System.StringComparison.Ordinal);
    }

    private static DeckList.DeckEntry ParseEntry(Variant item)
    {
        if (item.VariantType != Variant.Type.Dictionary) return null;
        var d = item.As<Godot.Collections.Dictionary>();
        var entry = new DeckList.DeckEntry();
        if (d.ContainsKey("templatePath")) entry.TemplatePath = d["templatePath"].AsString();
        if (d.ContainsKey("copies")) entry.Copies = (int)d["copies"].As<long>();
        if (string.IsNullOrEmpty(entry.TemplatePath)) return null;
        if (entry.Copies < 1) entry.Copies = 1;
        return entry;
    }

    private static Godot.Collections.Array ToArray(List<DeckList.DeckEntry> entries)
    {
        var arr = new Godot.Collections.Array();
        foreach (var e in entries)
        {
            arr.Add(new Godot.Collections.Dictionary
            {
                ["templatePath"] = e.TemplatePath,
                ["copies"] = e.Copies,
            });
        }
        return arr;
    }
}

}
