using Godot;

namespace Script.IO
{
    /// <summary>
    /// 【临时诊断】`--wp-trace` 开关下的细粒度进度埋点。
    ///
    /// 为什么需要它：Web 端的失败形式是 **.NET wasm abort**（`Aborted()` + `RuntimeError: unreachable`），
    /// 那是运行时进程级中止——**托管异常与 `try/catch` 都兜不住**，所以只会留下"最后一条打印"这一条线索。
    /// 桌面端同一段代码正常，说明差异在 wasm 的托管实现细节（全球化/ICU 一族），光读代码猜不准。
    /// 有了它就能把"最后一条打印"精确到某一张卡的某一步。
    ///
    /// 只在命令行带 `--wp-trace` 时输出，正常对局零开销（一次静态布尔判断）。
    /// 定位完成后应连同埋点一起移除，或保留但保持默认关闭。
    /// </summary>
    public static class WebTrace
    {
        private static int _enabled = -1;

        public static bool Enabled
        {
            get
            {
                if (_enabled < 0)
                {
                    bool on = false;
                    try
                    {
                        var args = OS.GetCmdlineArgs();
                        if (args != null)
                            for (int i = 0; i < args.Length; i++)
                                if (args[i] == "--wp-trace") { on = true; break; }
                    }
                    catch { on = false; }
                    _enabled = on ? 1 : 0;
                }
                return _enabled == 1;
            }
        }

        /// <summary>打一条进度。参数只用 ASCII 字面量 + 正数/字符串（避免格式化路径本身成为崩点）。</summary>
        public static void Mark(string where) => Mark(where, null);

        public static void Mark(string where, string detail)
        {
            if (!Enabled) return;
            GD.Print(detail == null ? "[TRACE] " + where : "[TRACE] " + where + " " + detail);
        }
    }
}
