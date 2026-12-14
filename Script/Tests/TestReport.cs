using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Script.Tests
{
    /// <summary>
    /// 【测试宿主·退出码】约定：外部（CI / AI / 脚本）只看这个数字，不需要解析中文日志。
    /// 0=全绿；1=有用例失败或套件崩溃；2=参数/套件数不符（少跑或多跑）；3=报告写盘失败。
    /// </summary>
    public static class ExitCodes
    {
        public const int Ok = 0;
        public const int Failed = 1;
        public const int Config = 2;
        public const int ReportWriteFailed = 3;
    }

    /// <summary>
    /// 单条用例记录（失败 / 异常 / 套件崩溃 / 已知缺陷未修 / 疑似已修）。
    /// 与 <see cref="TestRunner"/> 的 `_failures` 不同：那个只装"算失败"的，本结构把
    /// "已知缺陷未修（[KNOWN]）"和"疑似已修（[FIXED?]）"也留下痕迹，便于监控豁免/缺陷不退化。
    /// </summary>
    public sealed class TestFailureRecord
    {
        /// <summary>套件名（由 TestsRunner 汇总时回填）。</summary>
        public string Suite { get; set; }
        /// <summary>用例方法名；套件级异常为 `&lt;suite&gt;`。</summary>
        public string Case { get; set; }
        /// <summary>fail | error | crash | knownFailed | fixedSuspect</summary>
        public string Kind { get; set; }
        public string Message { get; set; }
    }

    /// <summary>
    /// 【S10.2】单条用例的执行结果（**通过也记**）。
    /// 与 <see cref="TestFailureRecord"/> 的分工：那个只留"需要人看"的异常项；本结构是完整流水，
    /// 供证据判定回答"这条场景在这轮到底跑过没有、跑的是哪条用例、结果如何"。
    /// </summary>
    public sealed class CaseResult
    {
        /// <summary>用例方法名。</summary>
        public string Name { get; set; }
        /// <summary>passed | fail | error | knownFailed | fixedSuspect</summary>
        public string Status { get; set; }
        public long DurationMs { get; set; }
        /// <summary>该方法用 [Scenario] 声明覆盖的场景 ID；空则不参与任何场景的证据。</summary>
        public List<string> Scenarios { get; set; }
        public List<FixedEffectTrace> EffectTraces { get; set; }
    }

    /// <summary>单个套件的汇总。</summary>
    public sealed class SuiteReport
    {
        public string Name { get; set; }
        /// <summary>该套件声明的用例总数（反射发现的 Test* 方法数）。</summary>
        public int Cases { get; set; }
        /// <summary>纯通过数（不含 [KNOWN]/[FIXED?]）。</summary>
        public int Passed { get; set; }
        public int Failed { get; set; }
        public int KnownFailed { get; set; }
        public int FixedSuspects { get; set; }
        public long DurationMs { get; set; }
        /// <summary>ok | crashed</summary>
        public string Status { get; set; } = "ok";
        public string Error { get; set; }
        /// <summary>
        /// 【S10.2】逐用例结果（v3 新增）。此前只有聚合数字与失败项，外部无法判断
        /// "某个 [Scenario] 绑定的用例这轮究竟有没有执行" ⇒ 场景证据无法落地。
        /// </summary>
        public List<CaseResult> Methods { get; set; } = new List<CaseResult>();
    }

    /// <summary>
    /// 【种子扫描】单个种子下的汇总。<see cref="TestReport.SeedRuns"/> 的元素。
    /// 用途：一眼看出"某个用例是不是只在特定牌序下才成立"——同一条用例在种子里红、在种子里又绿，
    /// 说明它依赖牌序（测试脆弱或真顺序缺陷），而不是稳定逻辑错误。
    /// </summary>
    public sealed class SeedReport
    {
        public int Seed { get; set; }
        /// <summary>该种子下算失败的用例数（不含 [KNOWN]）。</summary>
        public int CasesFailed { get; set; }
        public int CasesKnownFailed { get; set; }
        public long DurationMs { get; set; }
        /// <summary>失败用例的「套件.用例」列表，便于直接复制到 --only 里复现。</summary>
        public List<string> FailedCases { get; set; } = new List<string>();
    }

    /// <summary>
    /// 【测试宿主·机器可读摘要】整轮测试的结果 DTO，序列化为 JSON 落盘。
    ///
    /// 设计动机：此前唯一结论是 stdout 里的一行中文（`&gt;&gt;&gt; 全部逻辑正确性测试通过`），
    /// 于是"跑完了没""少跑了没""已知缺陷多了几条"全都无法用工具判断。本结构把这四件事变成字段：
    ///   - <see cref="Ok"/> / <see cref="ExitCode"/>：结果与退出码（OS 级二值信号，不会被日志截断影响）；
    ///   - <see cref="RunningSuites"/> vs <see cref="SelectedSuites"/>：防"少跑"（漏注册/过滤写错）；
    ///   - <see cref="CasesKnownFailed"/>：已知缺陷数，上升即审计退化信号；
    ///   - <see cref="CurrentSuite"/>：每跑一个套件前覆写，**超时被杀时能定位卡在哪个套件**。
    ///
    /// 纪律：本文件只依赖 System.Text.Json（纯托管），不引用 Godot，可被外部工具复用。
    /// </summary>
    public sealed class TestReport
    {
        /// <summary>报告格式版本（改字段语义时 +1，外部工具据此兼容）。
        /// v2（2026-11-05）：新增 `engineErrors`（**参与 ok 判定**）、`engineWarnings`、`seeds`、`seedRuns`。
        /// v3（2026-11-15）：新增 `suites[].methods[]`（逐用例结果，含 [Scenario] 声明），供场景级证据判定。</summary>
        public int SchemaVersion { get; set; } = 3;
        public string AssemblyId { get; set; } = typeof(TestReport).Assembly.ManifestModule.ModuleVersionId.ToString();

        /// <summary>running（进行中/被超时杀掉）| completed | suiteError</summary>
        public string Status { get; set; } = "running";

        public bool Ok { get; set; }
        public int ExitCode { get; set; }

        public string StartedAt { get; set; }
        public long DurationMs { get; set; }

        /// <summary>代码里注册的套件总数（runners.Count）。</summary>
        public int RegisteredSuites { get; set; }
        /// <summary>经 --only 过滤后应当运行的套件数。</summary>
        public int SelectedSuites { get; set; }
        /// <summary>实际跑完的套件数。与 SelectedSuites 不等 ⇒ 少跑，判失败。</summary>
        public int RunningSuites { get; set; }
        public int CrashedSuites { get; set; }

        /// <summary>本次跑的片号（1 起）；0 = 未分片、跑的是全集。</summary>
        public int ShardIndex { get; set; }
        /// <summary>分片总数；1 = 未分片。</summary>
        public int ShardCount { get; set; } = 1;

        public int CasesPassed { get; set; }
        public int CasesFailed { get; set; }
        public int CasesKnownFailed { get; set; }
        public int CasesFixedSuspects { get; set; }

        /// <summary>
        /// 引擎错误条数（`USER ERROR` / `SCRIPT ERROR` / `SHADER ERROR`，已扣除白名单）。
        /// **非 0 即判失败**：这类输出说明逻辑跑完了但引擎在报错（空引用、重复连接、资源缺失…），
        /// 传统断言看不见它们，是"测试全绿而真机报障"的主要来源之一。
        /// 明细在 <see cref="Failures"/> 里，Kind=`engineError`。
        /// </summary>
        public int EngineErrors { get; set; }

        /// <summary>本轮实际用到的种子（空＝未开种子扫描）。顺序即执行顺序。</summary>
        public List<int> Seeds { get; set; }
        /// <summary>按种子分组的汇总（仅种子扫描模式填充）。</summary>
        public List<SeedReport> SeedRuns { get; set; }

        /// <summary>进度标记：当前正在跑的套件；正常结束后为 null。</summary>
        public string CurrentSuite { get; set; }

        /// <summary>
        /// 进度标记：当前正在跑的**用例**；正常结束后为 null。
        /// 用于"进程被原生崩溃打死"（Godot RefCounted 终结器 FATAL → 0xC000001D）这种
        /// C# 侧任何 try/catch 都来不及执行的场景——此时报告里最后一条 `currentCase` 就是案发现场。
        /// </summary>
        public string CurrentCase { get; set; }
        /// <summary>--only 的原始串（便于回看这一轮到底跑了什么）。</summary>
        public string Filter { get; set; }

        public string GodotVersion { get; set; }

        public List<SuiteReport> Suites { get; set; } = new List<SuiteReport>();
        /// <summary>算失败的记录（fail / error / crash）。**不含** [KNOWN]/[FIXED?]**，避免"全绿但 failures 非空"的自相矛盾。</summary>
        public List<TestFailureRecord> Failures { get; set; } = new List<TestFailureRecord>();
        /// <summary>不计失败但必须可见的记录（knownFailed / fixedSuspect）。数量上升＝审计在退化。</summary>
        public List<TestFailureRecord> Notes { get; set; } = new List<TestFailureRecord>();
        /// <summary>
        /// 引擎**警告**（`WARNING:`，如负例用例故意触发 fail-closed 兜底日志）。
        /// 与 <see cref="Notes"/> 分开：Notes 的条数是"审计退化"信号，不该被引擎噪音污染。
        /// </summary>
        public List<TestFailureRecord> EngineWarnings { get; set; } = new List<TestFailureRecord>();

        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        public string ToJson() => JsonSerializer.Serialize(this, Options);

        /// <summary>
        /// 写盘：自动建目录、UTF-8 **无 BOM**（避免外部 JSON 解析器读到 BOM 报错）。
        /// 失败只回报错误串，不抛异常 —— 报告写不出来不应把测试本身判红，
        /// 由调用方决定用退出码 3 表达"工具无法读取结果"。
        /// </summary>
        public bool WriteTo(string path, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(path))
            {
                error = "报告路径为空";
                return false;
            }
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, ToJson(), new UTF8Encoding(false));
                return true;
            }
            catch (Exception ex)
            {
                error = $"{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }
    }
}
