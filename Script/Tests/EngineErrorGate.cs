using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【引擎错误门禁】把 Godot 引擎自己报的错（`USER ERROR` / `SCRIPT ERROR` / `SHADER ERROR`）计入测试失败。
    ///
    /// <para>
    /// **为什么需要**：测试只断言"期望值 == 实际值"。但真机里最常见的故障形态并不是断言失败，而是
    /// **逻辑跑完了、只是顺带报了个错**——例如 `Node` 已被释放还去读字段、信号重复连接、
    /// 资源加载失败后走空分支、数组越界被内部 try 吞掉。这类错误在 Godot 里以
    /// `ERROR: ... Condition "..." is true.`（中文日志里是 `USER ERROR:`）的形式出现在 stderr，
    /// 而**测试依旧全绿**。手工手测时玩家看不到这些行，但在编辑器里它们是红色警告。
    /// </para>
    ///
    /// <para>
    /// **做法**：用官方 <see cref="Logger"/>（Godot 4.5+ 的 `OS.AddLogger`）订阅引擎错误流，
    /// 把每一条与"当前正在跑的套件/用例"绑定，收尾时统一判红。这比事后 grep 日志强在**归因**：
    /// 能直接说出"是哪个用例把引擎搞报了错"。
    /// </para>
    ///
    /// <para>
    /// **边界（必须知道）**：Logger 只在测试宿主 `_Ready` 里注册、在 `Quit` 之前注销，
    /// 因此**引擎启动前 / 关闭中**（`ObjectDB instances leaked at exit` 之类）的错误它看不到。
    /// 那部分由 `.workbuddy/tools/build-and-test.sh` 的日志层兜底 grep 负责——两层合起来才是闭环。
    /// </para>
    ///
    /// <para>
    /// **不是所有错误都算失败**：引擎里有一类"已知且无害"的输出（例如 headless 下缺字体回退）。
    /// 这类必须进 <see cref="EngineErrorWhitelist"/> 并写明理由，条目数由
    /// `EngineErrorGateTests` 的基线守住——只许降不许升，防止白名单变成垃圾桶。
    /// </para>
    /// </summary>
    public sealed partial class EngineErrorGate : Logger
    {
        /// <summary>
        /// 自测专用标记：`EngineErrorGateTests` 会**故意**触发一条引擎错误来证明本门禁真的接上了链路。
        /// 带该标记的错误一律不计数（否则"证明门禁有效"本身会让全量变红）。
        /// 生产代码里禁止出现此串。
        /// </summary>
        public const string SelfTestMarker = "ENGINE-ERROR-GATE-SELFTEST";

        /// <summary>单条引擎错误。</summary>
        public sealed class Entry
        {
            /// <summary>0=Error 1=Warning 2=Script 3=Shader（<see cref="Logger.ErrorType"/>）。</summary>
            public int ErrorType;
            public string ErrorTypeName;
            public string File;
            public int Line;
            public string Function;
            /// <summary>失败的断言/条件原文（Godot 的 `code` 参数）。</summary>
            public string Code;
            /// <summary>补充说明（Godot 的 `rationale` 参数）。</summary>
            public string Rationale;
            /// <summary>产生这条错误时正在跑的套件（可能为 null：不在用例内）。</summary>
            public string Suite;
            /// <summary>产生这条错误时正在跑的用例。</summary>
            public string Case;
            /// <summary>命中的白名单理由；null=未豁免。</summary>
            public string WhitelistReason;

            /// <summary>是否计入失败：Error/Script/Shader 算；Warning 不算（Godot 的 WARN_PRINT）。</summary>
            public bool IsFailure => ErrorType != (int)Logger.ErrorType.Warning;

            public string Describe()
            {
                string loc = string.IsNullOrEmpty(File) ? "" : $" @ {File}:{Line}";
                string fn = string.IsNullOrEmpty(Function) ? "" : $" [{Function}]";
                string msg = string.IsNullOrEmpty(Rationale) ? Code : $"{Rationale}｜{Code}";
                return $"{ErrorTypeName}{loc}{fn} {msg}";
            }
        }

        private static EngineErrorGate _current;
        private readonly List<Entry> _entries = new();
        private const int MaxEntries = 500;   // 防某处刷屏把内存吃满；超出只计数不留明细
        private int _overflow;

        /// <summary>当前套件名（由 TestsRunner 在换套件时写入，用于归因）。</summary>
        public static string CurrentSuite { get; set; }
        /// <summary>当前用例名（由 TestsRunner 在换用例时写入）。</summary>
        public static string CurrentCase { get; set; }

        /// <summary>是否已挂上引擎错误流。</summary>
        public static bool Installed => _current != null;

        /// <summary>当前挂着的全局门禁实例（未安装为 null）。给自测用例读取"全局视角收到了什么"。</summary>
        public static EngineErrorGate Current => _current;

        /// <summary>注册全局门禁（重复调用幂等）。</summary>
        public static EngineErrorGate Install()
        {
            if (_current != null) return _current;
            var gate = new EngineErrorGate();
            OS.AddLogger(gate);
            _current = gate;
            return gate;
        }

        /// <summary>注销全局门禁并返回它（内含本轮收集到的全部条目）。未安装时返回 null。</summary>
        public static EngineErrorGate Uninstall()
        {
            var gate = _current;
            if (gate == null) return null;
            try { OS.RemoveLogger(gate); } catch { /* 引擎已进入关闭流程时可能失败，不影响已收集的数据 */ }
            _current = null;
            CurrentSuite = null;
            CurrentCase = null;
            return gate;
        }

        public IReadOnlyList<Entry> Entries => _entries;
        /// <summary>因超出 <see cref="MaxEntries"/> 而未保留明细的条数（>0 说明有地方在刷屏）。</summary>
        public int OverflowCount => _overflow;

        /// <summary>未豁免且算失败的条数。</summary>
        public int FailureCount
        {
            get
            {
                int n = 0;
                foreach (var e in _entries) if (e.IsFailure && e.WhitelistReason == null) n++;
                return n + _overflow;
            }
        }

        public override void _LogError(string function, string file, int line, string code, string rationale,
            bool editorNotify, int errorType, Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            // 自测故意制造的错误不记账（见 SelfTestMarker 注释）。
            // 只对**全局门禁**生效：自测用例自己额外挂的临时实例要能看见这条错误，
            // 否则"证明门禁有效"和"门禁不冤枉正常错误"这两件事没法同时成立。
            if (ReferenceEquals(this, _current) && IsSelfTestNoise(code, rationale))
                return;

            var entry = new Entry
            {
                ErrorType = errorType,
                ErrorTypeName = TypeName(errorType),
                File = file,
                Line = line,
                Function = function,
                Code = code,
                Rationale = rationale,
                Suite = CurrentSuite,
                Case = CurrentCase,
            };
            entry.WhitelistReason = EngineErrorWhitelist.Match(entry);

            if (_entries.Count < MaxEntries) _entries.Add(entry);
            else _overflow++;
        }

        /// <summary>
        /// 普通消息流（`print` / `printerr`）不参与判定，只覆盖 `_LogError`。
        /// 覆盖它是必须的：不实现虚方法时 Godot 的 C# 绑定会走默认实现并打印
        /// "doesn't override a virtual method" 类错误——那反而成为噪音源。
        /// </summary>
        public override void _LogMessage(string message, bool error)
        {
            // 有意留空：判据只看引擎错误流（_LogError），普通打印不应当影响测试结论。
        }

        /// <summary>该条错误是否是自测故意制造的噪音（见 <see cref="SelfTestMarker"/>）。</summary>
        private static bool IsSelfTestNoise(string code, string rationale)
        {
            return (code != null && code.Contains(SelfTestMarker))
                || (rationale != null && rationale.Contains(SelfTestMarker));
        }

        private static string TypeName(int t)
        {
            switch (t)
            {
                case (int)Logger.ErrorType.Error: return "ERROR";
                case (int)Logger.ErrorType.Warning: return "WARNING";
                case (int)Logger.ErrorType.Script: return "SCRIPT ERROR";
                case (int)Logger.ErrorType.Shader: return "SHADER ERROR";
                default: return $"TYPE{t}";
            }
        }
    }

    /// <summary>
    /// 【引擎错误白名单】已知且无害的引擎输出。
    ///
    /// <para>
    /// **纪律**：每条必须写明"为什么这条不该让测试变红"，且必须足够具体（匹配文件/函数/条件原文），
    /// 不允许写 `.*` 这种万能正则。条目数有基线，只许降不许升——想加一条，先证明它真的无害。
    /// 基线由 `EngineErrorGateTests.TestGate_白名单只许收缩` 守住。
    /// </para>
    /// </summary>
    public static class EngineErrorWhitelist
    {
        public sealed class Rule
        {
            /// <summary>对 `文件|函数|条件原文|说明` 四段拼接串做的正则（区分大小写）。</summary>
            public string Pattern;
            /// <summary>为什么这条可以放过。</summary>
            public string Reason;
        }

        /// <summary>当前白名单。本项目现状：只有 1 条，且是负例用例故意制造的。</summary>
        public static readonly Rule[] Rules =
        {
            new Rule
            {
                // 出处：LobbyFlowTests.TestRoomPermissionFlow（DeckJson 里写 res://NoSuchCard.tres）。
                // 该用例的**目的**就是验证"卡组引用了不存在的模板时，房间层要安全拒绝而不是崩"，
                // 所以引擎报 "Cannot open file / Failed loading resource" 是它要观察的事实，不是缺陷。
                // 收紧到具体文件名，避免这条豁免顺带放过别的资源加载失败。
                Pattern = @"NoSuchCard\.tres",
                Reason = "LobbyFlowTests 负例：故意构造引用不存在模板的坏卡组，验证房间层拒绝而非崩溃",
            },
        };

        /// <summary>
        /// 白名单条目数基线：**只许下降**。加白名单前先问自己"这个错真的无害吗"，
        /// 因为绝大多数情况下它指向的是一个真实缺陷。
        /// </summary>
        public const int Baseline = 1;

        /// <summary>命中则返回理由，否则返回 null。</summary>
        public static string Match(EngineErrorGate.Entry e)
        {
            if (Rules.Length == 0) return null;
            string hay = $"{e.File}|{e.Function}|{e.Code}|{e.Rationale}";
            foreach (var r in Rules)
            {
                if (string.IsNullOrEmpty(r.Pattern)) continue;
                try
                {
                    if (Regex.IsMatch(hay, r.Pattern)) return r.Reason ?? "(未写理由)";
                }
                catch (ArgumentException)
                {
                    // 正则写错不该影响测试结论；由 EngineErrorGateTests 的结构检查兜住
                }
            }
            return null;
        }
    }
}
