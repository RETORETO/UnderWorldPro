using System;
using System.Collections.Generic;
using Godot;
using Script.Net.Account;

namespace Script.IO
{
    /// <summary>
    /// 【账号 · 2026-11-13】**云端卡组的本地镜像**（`user://CloudDecks`）。
    ///
    /// 为什么要有它（而不是"每次显示卡组列表都去问服务端"）：
    ///  · 组卡器下拉框、房间页的卡组列表都是**同步构建**的，不能等一次网络往返；
    ///  · 断网/服务端重启时，玩家至少还能看见自己云端有哪些卡组（只是改不了）。
    ///
    /// 纪律：
    ///  · 这个目录**只由本类写**，玩家在组卡器里改卡组不会直接落到这里；
    ///  · 切账号/退出登录**必须清空**（<see cref="Clear"/>）—— 否则 A 的卡组会挂在 B 的名单里，
    ///    而且长得和正常数据一模一样，是最难发现的一类串号；
    ///  · 每次同步/保存后整体覆写，不做增量合并：云端才是真源，镜像只是它的一张照片。
    /// </summary>
    public static class CloudDeckCache
    {
        /// <summary>写入/覆盖一份云端镜像。（不主动 syncfs，批量场景由调用方统一刷）</summary>
        public static bool WriteRaw(string name, string json)
        {
            if (string.IsNullOrEmpty(name) || json == null) return false;
            DeckCatalog.EnsureCloudDeckDir();

            string path = DeckCatalog.CloudPath(name);
            try
            {
                using var f = FileAccess.Open(path, FileAccess.ModeFlags.Write);
                if (f == null)
                {
                    GD.PrintErr($"[CloudDeckCache] 无法写入云端镜像：{path}");
                    return false;
                }
                f.StoreString(json);
                f.Flush();
                return true;
            }
            catch (Exception e)
            {
                GD.PrintErr($"[CloudDeckCache] 写入云端镜像异常（{path}）：{e.GetType().Name} {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// 用服务端返回的完整列表**整体覆写**镜像目录（先删干净再写，避免留下去重时误显示的旧文件）。
        /// 返回写入份数。
        /// </summary>
        public static int ReplaceAll(IReadOnlyList<DeckEntryView> decks)
        {
            int removed = DeckCatalog.ClearCloudDecks();
            if (decks == null) return 0;

            int written = 0;
            foreach (var d in decks)
            {
                if (d == null || string.IsNullOrEmpty(d.Name) || d.Json == null) continue;
                if (WriteRaw(d.Name, d.Json)) written++;
            }

            // Web：user:// 是 IndexedDB 上的 IDBFS，写完要 syncfs 才真正落盘（关标签页会丢）
            DeckListLoader.FlushWebUserFs();
            GD.Print($"[CloudDeckCache] 云端镜像已更新：写入 {WebSafeText.Int(written)} 份，清掉旧文件 {WebSafeText.Int(removed)} 个");
            return written;
        }

        /// <summary>删除已由服务端确认移除的一份镜像。不触碰本地卡组。</summary>
        public static bool Remove(string path)
        {
            if (!DeckCatalog.IsCloudDeck(path)) return false;
            var err = DirAccess.RemoveAbsolute(path);
            if (err != Error.Ok && err != Error.FileNotFound) return false;
            DeckCatalog.InvalidateFacets();
            DeckListLoader.FlushWebUserFs();
            return true;
        }

        /// <summary>清空镜像（退出登录 / 切换账号时调用）。</summary>
        public static int Clear()
        {
            int removed = DeckCatalog.ClearCloudDecks();
            if (removed > 0) DeckListLoader.FlushWebUserFs();
            GD.Print($"[CloudDeckCache] 已清空云端镜像（{WebSafeText.Int(removed)} 个文件）");
            return removed;
        }

        /// <summary>
        /// 【账号 · 2026-11-13】**这份账号视图必须看不到云端镜像吗**（口径：游客不能用云端卡组）。
        ///
        /// 为什么不能只靠"登录时 Clear 一次"：
        ///  · 镜像落在 `user://CloudDecks`，Web 上是浏览器的 IndexedDB —— **关标签页也还在**；
        ///  · 正常退出登录会 Clear，但**令牌失效 / 账号被删 / 换设备**这些路径不会走登录应答，
        ///    Hello 直接回一个纯游客身份，而上一任账号的镜像还躺在本机；
        ///  · 结果就是游客在组卡器里能选到别人的云端卡组，而且看起来"就是自己的"。
        /// 所以判据放在 Hello 应答这一刻：**只要不是已绑定密码的账号，就先清空镜像**。
        /// null（老服务端没下发账号视图）同样按游客处理。
        /// </summary>
        public static bool ShouldClearFor(AccountView account)
            => account == null || !account.HasPassword;
    }
}
