using System;
using System.IO;
using System.Text;
using Godot;
using Script.Net.Godot;

namespace Script.UI
{
    internal static class BattleFiles
    {
        private const string Extension = ".uwbattle";
        private static string DefaultName => "UWPro-" + DateTime.Now.ToString("yyyyMMdd-HHmmss",
            System.Globalization.CultureInfo.InvariantCulture) + Extension;

        internal static void Export(Control owner, LocalMatchLauncher local, Action<string> notify)
        {
            void Write(Action<string> writer)
            {
                try
                {
                    local.ExportBattle(writer);
                    notify("存档已导出。本局及读档后的对局不计战绩，也不更新挑战进度。");
                }
                catch (Exception e) { notify("导出失败：" + e.Message); }
            }
#if GODOT_WEB
            Write(text => JavaScriptBridge.DownloadBuffer(Encoding.UTF8.GetBytes(text), DefaultName, "application/json"));
#else
            Pick(owner, true, path => Write(text => WriteFile(path, text)));
#endif
        }

        internal static void Import(Control owner, Action<string> loaded, Action<string> error)
        {
#if GODOT_WEB
            // 原生文件选择器读浏览器外部文件。内容始终作为数据读取，不拼入脚本。
            JavaScriptBridge.Eval("""
                (() => {
                    const picker = document.createElement('input');
                    picker.type = 'file';
                    picker.accept = '.uwbattle,application/json';
                    const job = window.uwBattleRead = {};
                    picker.oncancel = () => job.result = 'cancel';
                    picker.onchange = async () => {
                        const file = picker.files[0];
                        if (!file) { job.result = 'cancel'; return; }
                        if (file.size > 4194304) { job.result = 'large'; return; }
                        try { job.result = 'data' + await file.text(); }
                        catch { job.result = 'error'; }
                    };
                    picker.click();
                })()
                """, true);
            // 旧浏览器不一定触发 cancel，下次打开文件选择器时回收旧的轮询。
            if (owner.GetNodeOrNull<Timer>("BattleFileRead") is { } previous)
            {
                previous.Stop();
                owner.RemoveChild(previous);
                previous.QueueFree();
            }
            var timer = new Timer { Name = "BattleFileRead", WaitTime = 0.15 };
            owner.AddChild(timer);
            timer.Timeout += () =>
            {
                using var read = JavaScriptBridge.Eval("window.uwBattleRead?.result ?? ''", true);
                string result = read.AsString();
                if (string.IsNullOrEmpty(result)) return;
                JavaScriptBridge.Eval("delete window.uwBattleRead", true);
                timer.Stop();
                timer.QueueFree();
                if (result.StartsWith("data", StringComparison.Ordinal)) loaded(result[4..]);
                else if (result != "cancel") error(result == "large" ? "存档超过 4 MB。" : "无法读取存档。");
            };
            timer.Start();
#else
            Pick(owner, false, path =>
            {
                try
                {
                    loaded(ReadFile(path));
                }
                catch (Exception e) { error("读取失败：" + e.Message); }
            });
#endif
        }

#if !GODOT_WEB
        internal static string ReadFile(string path)
        {
            if (new FileInfo(path).Length > BattleSave.MaxBytes)
                throw new InvalidDataException("存档超过 4 MB。");
            return File.ReadAllText(path, Encoding.UTF8);
        }

        internal static void WriteFile(string path, string text)
        {
            if (!path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请使用 .uwbattle 扩展名。");
            // 写完才替换，避免磁盘空间不足时损坏已有存档。
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                File.Move(temp, path, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        private static void Pick(Control owner, bool save, Action<string> selected)
        {
            var dialog = new FileDialog
            {
                Title = save ? "导出单人存档（本局将不计战绩）" : "导入单人存档",
                Access = FileDialog.AccessEnum.Filesystem,
                FileMode = save ? FileDialog.FileModeEnum.SaveFile : FileDialog.FileModeEnum.OpenFile,
                Filters = new[] { "*" + Extension + " ; UWPro 单人对战存档" },
                UseNativeDialog = true,
            };
            owner.AddChild(dialog);
            if (save) dialog.CurrentFile = DefaultName;
            dialog.Canceled += dialog.QueueFree;
            dialog.FileSelected += path =>
            {
                dialog.QueueFree();
                if (owner.IsInsideTree()) selected(path);
            };
            dialog.PopupCenteredRatio(0.75f);
        }
#endif
    }
}
