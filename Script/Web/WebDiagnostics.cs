using Godot;
using Script.IO;
using System.Diagnostics;
using System.Text;

/// <summary>Web 专用。只传事件名、枚举、实例/请求编号和计数，禁止传报文或自由输入。</summary>
internal static class WebDiagnostics
{
    private static ulong _lastMessage;
    internal static string ReceiveAge()
        => _lastMessage == 0 ? "none" : WebSafeText.Int((int)(Time.GetTicksMsec() - _lastMessage));

    [Conditional("GODOT_WEB")]
    internal static void Received() => _lastMessage = Time.GetTicksMsec();

    [Conditional("GODOT_WEB")]
    internal static void Mark(string name, string detail = "")
    {
        // 本工程 Web 导出支持 Eval。严格限制字符集，绝不将来自服务器的字符串当成 JS 执行。
        try
        {
            JavaScriptBridge.Eval("window.uwGameTrace && window.uwGameTrace('" + Token(name, 40)
                + "','" + Token(detail, 360) + "')", true);
        }
        catch (System.Exception) { /* 旧页面、禁用脚本等情况下不能中断对局。 */ }
    }

    private static string Token(string value, int limit)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var clean = new StringBuilder();
        foreach (char c in value)
        {
            if (clean.Length >= limit) break;
            clean.Append(c is >= '0' and <= '9' or >= 'A' and <= 'Z' or >= 'a' and <= 'z'
                or '_' or '.' or '-' or '=' or ' ' ? c : '_');
        }
        return clean.ToString();
    }
}

#if GODOT_WEB && !UWPRO_WEB_RELEASE
// Allocation and time on the Web main thread. Only active in an explicit local audit build.
internal readonly struct FrameAuditSpan : System.IDisposable
{
    private readonly string _name;
    private readonly ulong _time;
    private readonly long _bytes;

    internal FrameAuditSpan(string name)
    {
        if (!WebPerfParams.FrameAudit) return;
        _name = name;
        _time = Time.GetTicksUsec();
        _bytes = System.GC.GetAllocatedBytesForCurrentThread();
    }

    public void Dispose()
    {
        if (_name == null) return;
        long bytes = System.GC.GetAllocatedBytesForCurrentThread() - _bytes;
        ulong micros = Time.GetTicksUsec() - _time;
        WebDiagnostics.Mark(_name, $"{bytes} {micros}");
    }
}
#endif
