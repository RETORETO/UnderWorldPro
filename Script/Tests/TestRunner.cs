using System;
using System.Collections.Generic;
using System.Text;
using Godot;

namespace Script.Tests
{
    /// <summary>
    /// 轻量测试基础设施：不依赖 NUnit / xUnit，可直接在 Godot 编辑器内由 TestsRunner 节点调用。
    /// 每个测试方法返回结果字符串（空=通过，非空=失败明细）。
    /// </summary>
    public abstract partial class TestRunner
    {
        // Node.Dispose 释放托管绑定，未挂入场景树的原生节点仍需 Free。
        protected readonly struct StandaloneNode : IDisposable
        {
            private readonly Node _node;
            public StandaloneNode(Node node) => _node = node;
            public void Dispose()
            {
                if (ReferenceEquals(CardManager.Instance, _node)) CardManager.Instance = null;
                if (GodotObject.IsInstanceValid(_node)) _node.Free();
            }
        }

        // 只接管用例明确登记的独立对象。场景树和 GameInitializer 自己拥有的子节点不在这里登记。
        private readonly Stack<IDisposable> _fixtures = new();
        protected T OwnFixture<T>(T instance) where T : class, IDisposable
        {
            _fixtures.Push(instance is Node node ? new StandaloneNode(node) : instance);
            return instance;
        }

        private void InvokeCase(System.Reflection.MethodInfo method)
        {
            try { method.Invoke(this, null); }
            finally
            {
                while (_fixtures.TryPop(out var fixture)) fixture.Dispose();
            }
        }

        protected readonly List<string> _failures = new();
        protected readonly List<string> _passed = new();

        /// <summary>
        /// 结构化用例记录：除"失败"外，还保留 `[KNOWN]`（已知缺陷未修）与 `[FIXED?]`（疑似已修）两类。
        /// 动机：`Report()` 的中文输出里，这两类都被算进"通过"，导致"通过 120 / 失败 0"可能掩盖 5 个确认缺陷。
        /// 本列表只给 `TestsRunner` 汇总成 JSON 用，不改动任何断言语义。
        /// </summary>
        protected readonly List<TestFailureRecord> _records = new();

        /// <summary>
        /// 【S10.2】逐用例完整流水（通过也记）。只有它能让"某条 [Scenario] 这轮到底跑没跑"可判定；
        /// `_passed` 只有名字、`_records` 只有异常项，都不够。
        /// </summary>
        protected readonly List<CaseResult> _caseResults = new();

        /// <summary>本轮逐用例结果（供 <c>TestsRunner</c> 汇总进报告）。</summary>
        public IReadOnlyList<CaseResult> CaseResults => _caseResults;

        /// <summary>纯通过用例数（不含 [KNOWN]/[FIXED?]）。</summary>
        public int NormalPassCount { get; private set; }
        /// <summary>标记为已知缺陷、本轮仍失败的用例数（不计入失败，但必须可见）。</summary>
        public int KnownFailedCount { get; private set; }
        /// <summary>标记为已知缺陷、本轮却通过的用例数（提示可摘标记）。</summary>
        public int FixedSuspectCount { get; private set; }
        /// <summary>本轮该套件耗时（毫秒）。</summary>
        public long DurationMs { get; private set; }
        /// <summary>套件级异常信息（`RunAll` 自身抛出时由 TestsRunner 回填；null=未崩溃）。</summary>
        public string CrashMessage { get; set; }

        public IReadOnlyList<TestFailureRecord> Records => _records;
        public int FailureCount => _failures.Count;

        /// <summary>
        /// 当前正在运行的用例名（跑完/未开始为 null）。
        ///
        /// 【为什么需要】某些缺陷会让**进程被原生崩溃打死**（例如 Godot 的 RefCounted finalizer
        /// 在已释放对象上跑，`gchandle.is_released()` FATAL → 0xC000001D），此时 C# 侧的
        /// try/catch 和报告落盘都来不及执行，只能靠"崩溃前最后写下的字段"定位。
        /// `TestsRunner` 会在每次变化时把该值顺手刷进报告文件。
        /// </summary>
        public string CurrentCaseName { get; private set; }

        /// <summary>用例开始时的回调（TestsRunner 用来把 `CurrentCaseName` 刷进报告，覆盖原生崩溃场景）。</summary>
        public Action<string> OnCaseStart { get; set; }

        /// <summary>
        /// 是否在每个**用例**之后主动回收一次（默认 false，只靠`TestsRunner` 的套件级回收）。
        ///
        /// 【什么时候要开】套件里每个用例都会建大量 Godot 对象（节点 / 贴图 / WebSocket peer），
        /// 而用例之间又没有套件边界那种"确定时机的终结器排空"，终结就可能落在后续用例的
        /// 任意分配点上 ⇒ 命中 Godot 的 RefCounted 终结竞态，表现为**偶发原生崩溃**
        /// （`gchandle.is_released()` FATAL / 0xC000001D，退出码 132，C# 侧完全没机会记录）。
        /// `LocalMatchFlowTests` 实测：开套件级回收时 4 跑 2 崩（与改动无关，基线同样复现）。
        ///
        /// 代价是每个用例多一次完整 GC（毫秒级），故默认关闭，只给"重对象套件"按需打开。
        /// </summary>
        protected virtual bool CollectBetweenCases => false;

        /// <summary>
        /// 【MVC 收口·测试隔离】每个测试方法运行前，重新实例化 EffectEngine 单例。
        /// EffectEngine 由 static class 改为实例后，测试环境不再自动持有实例；此处为每个测试
        /// 提供一个全新实例（8 个对局状态集合随旧实例丢弃），彻底隔离测试间状态污染，
        /// 替代旧架构下各测试手写 `EffectEngine.Instance.ResetAll()` 的隔离方式。
        /// </summary>
        protected void EnsureFreshEffectEngine()
        {
            var ee = new Script.Manager.EffectEngine();
            ee.ResetAll();
        }

        /// <summary>运行所有以 Test 开头的方法（无参，返回 void，内部用 Assert）。</summary>
        public void RunAll()
        {
            _failures.Clear();
            _passed.Clear();
            _records.Clear();
            _caseResults.Clear();
            NormalPassCount = 0;
            KnownFailedCount = 0;
            FixedSuspectCount = 0;
            CrashMessage = null;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var methods = GetType().GetMethods();
            // 长批量回归可把 RefCounted 的终结集中到用例间隙，避免和下一局建卡并发。
            bool isolateGc = System.Environment.GetEnvironmentVariable("TEST_CASE_GC") == "1";
            foreach (var m in methods)
            {
                if (!m.Name.StartsWith("Test") || m.GetParameters().Length != 0) continue;
                EnsureFreshEffectEngine();   // 每个测试前重建 EffectEngine 实例，隔离状态
                CurrentCaseName = m.Name;    // 原生崩溃时靠它定位（见 CurrentCaseName 注释）
                try { OnCaseStart?.Invoke(m.Name); } catch { /* 上报失败不影响测试 */ }
                bool known = m.GetCustomAttributes(typeof(KnownDefectAttribute), false).Length > 0;
                var caseSw = System.Diagnostics.Stopwatch.StartNew();
                string caseStatus = "passed";
                List<FixedEffectTrace> traces = null;
                bool deferredGc = false;
                try
                {
#if DEBUG
                    if (isolateGc)
                    {
                        System.GC.WaitForPendingFinalizers();
                        deferredGc = System.GC.TryStartNoGCRegion(128L * 1024 * 1024, disallowFullBlockingGC: true);
                    }
                    // 无场景树的规则测试也会创建原生 Node。只回收本用例创建且仍无父节点的对局。
                    var games = new List<GameInitializer>();
                    var outer = GameInitializer.OnTestGameInitialized;
                    var ready = GameInitializer.OnTestManagersReady;
                    var collect = Script.Manager.TriggerRegistry.OnTestCollected;
                    if (FixedEffectTrace.Enabled)
                    {
                        traces = new();
                        GameInitializer.OnTestManagersReady = game => FixedEffectTrace.Watch(game, traces);
                        Script.Manager.TriggerRegistry.OnTestCollected = e => FixedEffectTrace.Collected(e, traces);
                    }
                    GameInitializer.OnTestGameInitialized = games.Add;
                    try { InvokeCase(m); }
                    finally
                    {
                        GameInitializer.OnTestGameInitialized = outer;
                        GameInitializer.OnTestManagersReady = ready;
                        Script.Manager.TriggerRegistry.OnTestCollected = collect;
                        for (int i = games.Count - 1; i >= 0; i--)
                        {
                            var game = games[i];
                            if (GodotObject.IsInstanceValid(game) && game.GetParent() == null && !game.IsInsideTree())
                                game.Free();
                        }
                    }
#else
                    InvokeCase(m);
#endif
                    if (known)
                    {
                        // 已知缺陷用例**通过了** ⇒ 缺陷多半已修好，提醒摘掉 [KnownDefect]
                        _passed.Add(m.Name);
                        FixedSuspectCount++;
                        caseStatus = "fixedSuspect";
                        _records.Add(new TestFailureRecord
                        {
                            Case = m.Name,
                            Kind = "fixedSuspect",
                            Message = "标记为【已知缺陷】的用例现在通过了，可考虑摘掉 [KnownDefect]",
                        });
                        GD.Print($"[FIXED?] {m.Name}: 标记为【已知缺陷】的用例现在通过了 → " +
                                 $"可考虑摘掉 [KnownDefect]（{GetType().Name}）");
                    }
                    else
                    {
                        _passed.Add(m.Name);
                        NormalPassCount++;
                        caseStatus = "passed";
                    }
                }
                catch (AssertFailedException ex)
                {
                    if (known)
                    {
                        // 已知缺陷：仍失败 ⇒ 不计失败，但保持可见
                        _passed.Add(m.Name);
                        KnownFailedCount++;
                        caseStatus = "knownFailed";
                        _records.Add(new TestFailureRecord
                        {
                            Case = m.Name,
                            Kind = "knownFailed",
                            Message = ex.Message,
                        });
                        GD.Print($"[KNOWN] {m.Name}: 已知缺陷（未修复，不计失败）→ {ex.Message}");
                    }
                    else
                    {
                        _failures.Add($"[FAIL] {m.Name}: {ex.Message}");
                        caseStatus = "fail";
                        _records.Add(new TestFailureRecord
                        {
                            Case = m.Name,
                            Kind = "fail",
                            Message = ex.Message,
                        });
                    }
                }
                catch (Exception ex)
                {
                    var inner = ex is System.Reflection.TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                    // 打印完整堆栈，便于定位异常出处（诊断用；定位后可视情改回精简）
                    var stack = inner.StackTrace?.Replace("\n", " | ") ?? "";
                    // 【2026-10-28 修正】`MethodInfo.Invoke` 会把用例内抛出的异常包成 TargetInvocationException，
                    // 因此上面那个 `catch (AssertFailedException)` **永远不命中** —— 所有断言失败都落在这里，
                    // 被记成"异常 [ERR ]"，`[FAIL]` 这个分类形同虚设。这里按内层类型补一次判定。
                    bool isAssertFailure = inner is AssertFailedException;
                    if (known)
                    {
                        _passed.Add(m.Name);
                        KnownFailedCount++;
                        caseStatus = "knownFailed";
                        _records.Add(new TestFailureRecord
                        {
                            Case = m.Name,
                            Kind = "knownFailed",
                            Message = inner.Message,
                        });
                        GD.Print($"[KNOWN] {m.Name}: 已知缺陷（未修复，不计失败）→ {inner.Message}");
                    }
                    else if (isAssertFailure)
                    {
                        _failures.Add($"[FAIL] {m.Name}: {inner.Message}");
                        caseStatus = "fail";
                        _records.Add(new TestFailureRecord
                        {
                            Case = m.Name,
                            Kind = "fail",
                            Message = inner.Message,
                        });
                    }
                    else
                    {
                        _failures.Add($"[ERR ] {m.Name}: 异常 {inner.GetType().Name}: {inner.Message} @ {stack}");
                        caseStatus = "error";
                        _records.Add(new TestFailureRecord
                        {
                            Case = m.Name,
                            Kind = "error",
                            Message = $"{inner.GetType().Name}: {inner.Message} @ {stack}",
                        });
                    }
                }
                finally
                {
                    // 显式 GC 或分配超过预算时运行时会自行退出 NoGCRegion。
                    if (deferredGc && System.Runtime.GCSettings.LatencyMode == System.Runtime.GCLatencyMode.NoGCRegion)
                        System.GC.EndNoGCRegion();
                }
                if (CollectBetweenCases || isolateGc)
                {
                    // 把 RefCounted 的终结钉在"本用例刚结束、引擎仍健在"的确定位置，
                    // 避免它落到下个用例的任意分配点（见 CollectBetweenCases 说明）。
                    System.GC.Collect();
                    System.GC.WaitForPendingFinalizers();
                }

                // 【S10.2】逐用例落流水（通过也记）：场景证据要能回答"这条用例这轮跑没跑、结果如何"。
                caseSw.Stop();
                var caseScenarios = ScenarioAttribute.Of(m);
                _caseResults.Add(new CaseResult
                {
                    Name = m.Name,
                    Status = caseStatus,
                    DurationMs = caseSw.ElapsedMilliseconds,
                    Scenarios = caseScenarios.Count > 0 ? new List<string>(caseScenarios) : null,
                    EffectTraces = traces?.Count > 0 ? traces : null,
                });
            }
            sw.Stop();
            DurationMs = sw.ElapsedMilliseconds;
            CurrentCaseName = null;
        }

        public string Report()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"=== {GetType().Name} ===");
            sb.AppendLine($"通过 {_passed.Count} / 失败 {_failures.Count}");
            foreach (var f in _failures) sb.AppendLine(f);
            return sb.ToString();
        }

        public bool AllPassed => _failures.Count == 0;

        /// <summary>
        /// 连续"让过"直到堆叠清空（正常对局由双方让过推进，单测里手动推）。
        ///
        /// 【为什么要收进基类】2026-11-01 起秘社**开局效果也入堆叠**（用户口径：隐士放【隐秘】标志要经过堆叠），
        /// 于是"调完开局效果马上断言标志数"的老用例全部失真。此前每个测试文件各写一份同名辅助，
        /// 这次统一到基类，避免再出现"某处忘了解栈 ⇒ 断言读到入栈前的状态"。
        /// </summary>
        protected static void DrainStack(GameInitializer game, int maxRounds = 80)
        {
            if (game?.TurnManager == null || game.StackManager == null) return;
            for (int i = 0; i < maxRounds && !game.StackManager.IsEmpty; i++)
                game.TurnManager.Pass(game.TurnManager.PriorityPlayerId);
        }

        /// <summary>
        /// 取本局第一个**中性地区**（地区卡自身没有任何效果、也没有"赢取触发"）当夹具。
        ///
        /// <para>
        /// **为什么不能直接取第一个地区**：`SetupInitialAreas` 是从**按 `DebugSeed` 洗牌**的地区牌堆里抽的，
        /// 换个种子就可能抽到带能力的地区，而这些能力会**合法地**改变用例要断言的东西：
        /// DQ016 洛杉矶「声望能力额外触发一次」⇒ 声望触发被正确地复制一条、标志放 2 枚；
        /// DQ022 集体潜意识之海「授予灵体」⇒ 后续伤害被防止、角色不死亡。
        /// 2026-11-05 首次种子扫描实测：25 个行为套件 × 3 个种子，3 条红全是这一条原因。
        /// </para>
        ///
        /// <para>
        /// 这是**选夹具**（挑一个不含干扰规则的地区），不是拿规则源去算期望值——
        /// 后者会让"规则本身写错"同时影响两侧，断言失效。
        /// </para>
        ///
        /// <para>
        /// **限制**：只排除**地区卡自带效果**。「本局其他来源」的干扰（秘社、开局效果）不在此列。
        /// </para>
        /// </summary>
        protected static string PlainAreaFor(GameInitializer game, string failMessage = null)
        {
            var areas = game?.AreaManager?.GetOrderedAreaUids();
            Assert.IsTrue(areas != null && areas.Count > 0, "本局没有初始地区（先 SetupInitialAreas）");
            foreach (var uid in areas)
            {
                var tmpl = game.AreaManager.GetAreaInstance(uid)?.AreaTemplate;
                if (tmpl == null) continue;
                // 排除会造成干扰的三类地区能力：
                //  ① 地区级群体授予（DQ022「本地区角色获得【灵体】」等 ⇒ 会防止伤害）；
                //  ② 「声望能力额外触发一次」（DQ016 ⇒ 声望触发被复制、标志放 2 枚）；
                //  ③ 专属赢取触发（赢取流程会多做一件本用例没预期的事）。
                if (!string.IsNullOrEmpty(tmpl.WinTriggerEffect)) continue;
                if (game.EffectEngine.AreaHasRenownDouble(uid)) continue;

                bool grantsAnything = false;
                var list = tmpl.EffectDataList;
                if (list != null)
                {
                    foreach (var e in list)
                    {
                        if (e == null) continue;
                        if (e.AreaWideGrants || (e.ContinuousGrants != null && e.ContinuousGrants.Count > 0))
                        {
                            grantsAnything = true;
                            break;
                        }
                    }
                }
                if (grantsAnything) continue;
                return uid;
            }
            throw new AssertFailedException(failMessage
                ?? "初置地区全都带会干扰断言的地区能力（没有中性地区可作夹具）；种子扫描时请换种子或改用显式造场");
        }

        /// <summary>
        /// 真机同款鼠标事件：经 `Viewport.PushInput` 走**完整输入管线**（`_Input` → GUI `_GuiInput`）。
        /// 与直接调分配/命中函数（如 `BumpCurbFromFieldForTest` / `PickFromArena(uid)`）的区别是后者绕过
        /// 命中与 GUI ⇒ 测不出"点不到"。`in_local_coords: true` 是关键（见 `GuiInputDriver` 头注释）。
        ///
        /// 已下沉到基类，所有套件可复用；等价于 `GuiInputDriver.Click` 的单键版本。
        /// </summary>
        protected static void PushMouseClick(Node owner, Vector2 pos, MouseButton button)
        {
            GuiInputDriver.Click(owner, pos, button);
        }
    }

    public class AssertFailedException : Exception
    {
        public AssertFailedException(string msg) : base(msg) { }
    }

    /// <summary>
    /// 【已知缺陷锚点】标记一个**当前确实失败**的用例：它记录的是已确认的产品缺陷（不是测试写错），
    /// 在缺陷修好之前**不计入失败**，但会在报告里以 `[KNOWN]` 列出（可见、不隐藏）。
    /// 修好之后该用例会**通过**，报告里以 `[FIXED?]` 提示"可以摘掉这个标记了"。
    ///
    /// 用途：把"层系统改造"这类**大改造的验收锚点**先写进套件，避免"改造完忘了原来为什么改"；
    /// 同时保证主线（全量绿）不被已知缺陷拖红。
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class KnownDefectAttribute : Attribute
    {
        public string Reason { get; }
        public KnownDefectAttribute(string reason) => Reason = reason;
    }

    public static class Assert
    {
        public static void IsTrue(bool cond, string msg = "")
        {
            if (!cond) throw new AssertFailedException(msg.Length == 0 ? "期望 true" : msg);
        }

        public static void IsFalse(bool cond, string msg = "")
        {
            if (cond) throw new AssertFailedException(msg.Length == 0 ? "期望 false" : msg);
        }

        public static void AreEqual<T>(T expected, T actual, string msg = "")
        {
            if (!Equals(expected, actual))
                throw new AssertFailedException($"{(msg.Length == 0 ? "" : msg + " | ")}期望 {expected} 实际 {actual}");
        }

        /// <summary>期望两者**不相等**（用于"必须发生变化"类断言：洗混不得洗出原序、状态必须被改写等）。</summary>
        public static void AreNotEqual<T>(T unexpected, T actual, string msg = "")
        {
            if (Equals(unexpected, actual))
                throw new AssertFailedException($"{(msg.Length == 0 ? "" : msg + " | ")}期望不等于 {unexpected}，实际相同");
        }

        public static void IsNull(object obj, string msg = "")        {
            if (obj != null) throw new AssertFailedException(msg.Length == 0 ? "期望 null" : msg);
        }

        public static void IsNotNull(object obj, string msg = "")
        {
            if (obj == null) throw new AssertFailedException(msg.Length == 0 ? "期望非 null" : msg);
        }

        /// <summary>标记该项为已知待补红线：本次不通过视为预期，仅记录不计入失败。</summary>
        public static void KnownRedline(bool cond, List<string> redlineLog, string note)
        {
            redlineLog.Add($"[REDLINE] {note} (断言结果={cond})");
        }
    }
}
