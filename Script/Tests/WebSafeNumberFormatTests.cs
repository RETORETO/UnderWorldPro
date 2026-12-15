using System.Text;
using Godot;
using Script.IO;

namespace Script.Tests
{
    /// <summary>
    /// 【Web 数字格式化红线 · 2026-11-10】
    ///
    /// 背景（用户报障）：Web 版与桌面版联机对战，桌面版第一次派遣暗藏时，**Web 版整块冻住、倒计时不再刷新**。
    ///
    /// 这类"桌面端完全正常、只有浏览器里出事"的问题，本工程已经定性过一次（见 `Script/IO/WebSafeText.cs`
    /// 类头）：**会碰 `NumberFormatInfo` / `CultureInfo.CurrentCulture` 的托管 API 一调就让 wasm 进程
    /// abort**，表现为画面整块冻死（`try/catch` 拦不住、拿不到异常文本，`InvariantGlobalization` 也照样崩）。
    /// 已确认必崩的写法：不带 StringComparison 的 `StartsWith`、`ToLower()`、**格式化负数**。
    ///
    /// 本轮补的第 4 类：**标准数值格式串**（`ToString("F2")`、`$"{x:F2}"`）。
    /// 浮点格式化即便值是正数也要取 `NumberFormatInfo.NumberDecimalSeparator` ——
    /// 与"负整数取 NegativeSign"是同一条 ICU 路径，同样必崩。
    /// 而它恰好藏在**每份快照都会算一次**的分区签名里（`SigAreas` 的蒙版色），
    /// 属于最容易把浏览器拖死的位置之一。
    ///
    /// 本套件的定位：`WebSafeText.Int/Float` 的行为等价性 + 把"不许写回去"钉在上述热路径上。
    ///
    /// 🔴 契约测试必须先剔掉整行注释再断言：`Contains("$\"调 {")` 会被注释里的示例命中，
    /// 把代码改回危险写法、只在注释里留一句说明，就会假绿。
    /// </summary>
    public class WebSafeNumberFormatTests : TestRunner
    {
        public void TestSmallIntegerCacheBoundaries()
        {
            foreach (int value in new[] { -33, -32, -31, 0, 255, 256, 257, int.MaxValue })
                Assert.AreEqual(value.ToString(), WebSafeText.Int(value), "ASCII integer");
            foreach (int value in new[] { -32, 0, 256 })
                Assert.IsTrue(ReferenceEquals(WebSafeText.Int(value), WebSafeText.Int(value)), "Reuse cached integer");
        }

        // ==================== 行为：安全写法与原生写法等价 ====================

        /// <summary>非负值：`WebSafeText.Int` 与 `int.ToString()` 必须逐字相同（换写法的前提，桌面端外观不变）。</summary>
        public void Test安全写法_非负值与原生输出一致()
        {
            for (int v = 0; v <= 300; v++)
                Assert.AreEqual(v.ToString(), WebSafeText.Int(v),
                    "非负 " + v + " 的输出必须与 int.ToString() 完全一致");
        }

        /// <summary>负值：必须能原样给出负号 —— 这正是原生写法在 Web 上崩掉的那一步。</summary>
        public void Test安全写法_负值可原样输出()
        {
            Assert.AreEqual("-1", WebSafeText.Int(-1), "负一");
            Assert.AreEqual("-12", WebSafeText.Int(-12), "负十二");
            Assert.AreEqual("-100", WebSafeText.Int(-100), "负一百");
            // -int.MinValue 会溢出 ⇒ 实现内部用 long 承接，这里钉住边界
            Assert.AreEqual("-2147483648", WebSafeText.Int(int.MinValue), "int.MinValue");
        }

        public void Test安全解析_整数边界与溢出()
        {
            Assert.IsTrue(WebSafeText.TryParseInt("-2147483648", out int minimum));
            Assert.AreEqual(int.MinValue, minimum);
            Assert.IsTrue(WebSafeText.TryParseInt("+2147483647", out int maximum));
            Assert.AreEqual(int.MaxValue, maximum);
            Assert.IsFalse(WebSafeText.TryParseInt("-2147483649", out _));
            Assert.IsFalse(WebSafeText.TryParseInt("2147483648", out _));
        }

        /// <summary>浮点：正数不能带小数点（这才是原生浮点格式化的差异点），且同样支持负数。</summary>
        public void Test安全写法_浮点不带多余小数点()
        {
            Assert.AreEqual("1200", WebSafeText.Float(1200f), "整数值不应输出 1200.000");
            Assert.AreEqual("1.25", WebSafeText.Float(1.25f), "两位小数");
            Assert.AreEqual("-3.14", WebSafeText.Float(-3.14f), "负数浮点");
            Assert.AreEqual("0", WebSafeText.Float(0f), "零");
        }

        // ==================== 契约：热路径必须走安全写法 ====================

        /// <summary>
        /// 卡面四项数值（调查/战斗/势力/防御）都可能被减益压成负数 ⇒ 必须走 `SafeNum`。
        /// 这两段分别在 `Setup` 与 `RefreshStats` 里，是每张卡进场/每次快照都要跑的路径。
        /// </summary>
        public void Test契约_卡面四项数值必须走安全写法()
        {
            string src = StripCommentLines(Read("res://Script/UI/CardUI.cs"));

            Assert.IsTrue(src.Contains("SafeNum("), "CardUI 必须存在 SafeNum 转发（唯一安全写法）");
            Assert.IsFalse(src.Contains("$\"调 {"), "卡面「调查」不得用插值直接拼（负数在 Web 上会 abort）");
            Assert.IsFalse(src.Contains("$\"战 {"), "卡面「战斗」不得用插值直接拼");
            Assert.IsFalse(src.Contains("$\"势 {"), "卡面「势力」不得用插值直接拼");
            Assert.IsFalse(src.Contains("$\"防 {"), "卡面「防御」不得用插值直接拼");

            // 反向：光删掉插值还不够，得确认真的改成了 SafeNum 调用
            Assert.IsTrue(src.Contains("\"调 \" + SafeNum("), "「调查」必须改成 \"调 \" + SafeNum(...)");
            Assert.IsTrue(src.Contains("\"战 \" + SafeNum("), "「战斗」必须改成 \"战 \" + SafeNum(...)");
            Assert.IsTrue(src.Contains("\"势 \" + SafeNum("), "「势力」必须改成 \"势 \" + SafeNum(...)");
            Assert.IsTrue(src.Contains("\"防 \" + SafeNum("), "「防御」必须改成 \"防 \" + SafeNum(...)");
        }

        /// <summary>争夺区合计条（调查/战斗/势力）同样可被减益压成负数。</summary>
        public void Test契约_地区合计条必须走安全写法()
        {
            string src = StripCommentLines(Read("res://Script/UI/AreaSlot.cs"));

            Assert.IsFalse(src.Contains("$\"调查：{s.inv}"),
                "地区合计条不得用插值直接拼（三项都可能为负）");
            Assert.IsTrue(src.Contains("WebSafeText.Int(s.inv)"), "调查合计必须走 WebSafeText.Int");
            Assert.IsTrue(src.Contains("WebSafeText.Int(s.bat)"), "战斗合计必须走 WebSafeText.Int");
            Assert.IsTrue(src.Contains("WebSafeText.Int(s.pow)"), "势力合计必须走 WebSafeText.Int");
        }

        /// <summary>
        /// 地区结构签名不拼接统计值，数值标签使用安全整数格式。
        /// </summary>
        public void Test契约_分区签名不得使用浮点格式串()
        {
            string src = StripCommentLines(Read("res://Script/UI/ArenaOl.cs"));
            string body = Slice(src, "private string SigAreas(", "private string SigAreaZone(");
            Assert.IsTrue(body.Length > 200, "没切到 SigAreas 方法体（方法改名了？契约测试需要跟着改）");

            Assert.IsFalse(body.Contains("ToString(\"F2\")"),
                "SigAreas 不得用 ToString(\"F2\")：浮点格式串要取 NumberDecimalSeparator ⇒ Web 上 abort");
            Assert.IsFalse(body.Contains(":F2}"), "SigAreas 不得用 :F2 插值格式");
            Assert.IsFalse(body.Contains("GetAreaStats("), "统计不参与地区结构签名");
            string slot = StripCommentLines(Read("res://Script/UI/AreaSlot.cs"));
            foreach (var stat in new[] { "inv", "bat", "pow" })
                Assert.IsTrue(slot.Contains("WebSafeText.Int(s." + stat + ")"), "地区统计必须走 WebSafeText.Int");
        }

        /// <summary>
        /// 逐卡签名里的 `ComputeClientCostMod` 是费用修正，**可以为负**（减费），
        /// 而 `StringBuilder.Append(int)` 对负数同样要取 NegativeSign。
        /// </summary>
        public void Test契约_联机激活未选玩家和模式的负值日志安全()
        {
            string src = StripCommentLines(Read("res://Script/Manager/TurnManager.cs"));
            Assert.IsFalse(src.Contains("目标玩家={targetPlayerId}"), "XQ032 选择标志代价后目标玩家仍可为 -1");
            Assert.IsFalse(src.Contains("modeIndex={modeIndex}"), "未选模式时编号为 -1");
        }

        public void Test契约_触发入栈前目标版本未登记也能输出日志()
        {
            string src = StripCommentLines(Read("res://Script/Manager/TurnManager.cs"));
            string body = Slice(src, "private void CaptureTargetSnapshot(", "public void SetTriggerView(");
            Assert.IsTrue(body.Length > 0);
            Assert.IsFalse(body.Contains("{entry.TargetVersionId}"), "XG006 结附秘社后进场触发，入栈前版本为 -1");
            Assert.IsFalse(body.Contains("{entry.SourceControllerSnapshot}"), "无来源时控制者为 -1");
        }

        public void Test契约_逐卡签名费用修正必须走安全写法()
        {
            string src = StripCommentLines(Read("res://Script/UI/ArenaOl.cs"));
            Assert.IsFalse(src.Contains(".Append(ComputeClientCostMod(inst))"),
                "费用修正可为负，不能直接 Append(int)");
            Assert.IsTrue(src.Contains("WebSafeText.Int(ComputeClientCostMod(inst))"),
                "费用修正必须走 WebSafeText.Int");
        }

        // ==================== 契约：倒计时不能被前面的 tick 拖死 ====================

        /// <summary>
        /// `_Process` 里任何一个 tick 抛异常，**本帧后面的 tick 全不执行**，而引擎下一帧会从头再抛一次
        /// ⇒ 画面永久冻在旧快照上。用户报障的"倒计时停止刷新"正是这条链的证据。
        ///
        /// 两处保险缺一不可：
        ///  ① `TickClockSubscription` 排第一位（只上行 ClockSync，不依赖任何本地投影）；
        ///  ② `_Process` 包一层 catch，且**只在 Web 上吞掉**（桌面/无头保持原行为，绝不掩盖真实缺陷）。
        /// </summary>
        public void Test契约_倒计时续订必须排在快照泵之前()
        {
            string src = StripCommentLines(Read("res://Script/UI/ArenaOl.cs"));
            string body = Slice(src, "private void TickFrame(double delta)", "private const float FrameSpikeMs");
            Assert.IsTrue(body.Length > 100, "没切到 TickFrame 方法体");

            int clock = body.IndexOf("TickClockSubscription(delta)", System.StringComparison.Ordinal);
            int pump = body.IndexOf("TickSnapshotAndChoices(delta)", System.StringComparison.Ordinal);
            string dispatch = Slice(src, "private void TickSnapshotAndChoices(double delta)",
                "private bool HasChoicePresentationInProgress()");
            Assert.IsTrue(clock >= 0, "TickFrame 里必须调用 TickClockSubscription");
            Assert.IsTrue(pump >= 0 && dispatch.Contains("PumpSnapshotQueue(delta)"),
                "TickFrame 必须经 TickSnapshotAndChoices 驱动快照泵");
            Assert.IsTrue(clock < pump,
                "TickClockSubscription 必须排在 PumpSnapshotQueue 之前："
                + "否则快照泵一抛异常，倒计时推送就永远断了续订（玩家看到的是\"服务器卡了\"）");
        }

        /// <summary>`_Process` 的兜底只对 Web 生效；桌面/无头必须继续抛出去。</summary>
        public void Test契约_帧内异常兜底只在Web吞掉()
        {
            string src = StripCommentLines(Read("res://Script/UI/ArenaOl.cs"));
            string body = Slice(src, "public override void _Process(double delta)", "private void TickFrame(double delta)");
            Assert.IsTrue(body.Length > 100, "没切到 _Process 方法体");

            Assert.IsTrue(body.Contains("TickFrame(delta)"), "_Process 应只负责包壳，实际 tick 在 TickFrame");
            Assert.IsTrue(body.Contains("catch"), "_Process 必须有 catch");
            Assert.IsTrue(body.Contains("OS.HasFeature(\"web\")"),
                "catch 必须按平台分流：Web 吞掉、其它平台继续抛");
            Assert.IsTrue(body.Contains("throw"), "非 Web 必须 rethrow（否则真实缺陷被永久掩盖）");
            Assert.IsTrue(body.Contains("WatchFrameCost"), "必须保留帧耗时看门狗（定位卡顿帧的唯一手段）");
        }

        // ==================== 契约：日志不得无条件格式化浮点/向量 ====================

        /// <summary>
        /// 【2026-11-12·Web「派遣暗藏就卡死」根因守门】全仓扫"日志里直接格式化**浮点 / 向量**"的写法。
        ///
        /// 事故经过：`ArenaOl.LogTappedCardSample()` 里写着
        /// `GD.Print($"… Pos={ui.Position} … Rot={ui.RotationDegrees}")`，而且**没有任何开关**——
        /// 它每次重建都跑，但非横置卡全被 `continue` 掉，只有真的存在横置卡时才执行到那句 Print。
        /// 而派遣暗藏的 1 点费用必须靠**横置一张资产**来付（本作没有费用池）⇒ 玩家第一次派遣暗藏，
        /// 恰好是这条 Print 第一次真正执行的时候 ⇒ 浏览器 `Aborted()` + `RuntimeError: unreachable`，
        /// 画面整块冻住。桌面端只是"格式化成功"，所以全部无头单测与桌面联机都是绿的。
        ///
        /// 机理同 `WebSafeText` 类头：向量/浮点格式化要取 `NumberFormatInfo.NumberDecimalSeparator`，
        /// 在魔改版 4.7.2 的 browser-wasm 上直接 abort，`try/catch` 与 `InvariantGlobalization` 都拦不住。
        ///
        /// 白名单**必须逐条给理由**：新加一条就等于"我知道这里在 Web 上会崩/已用开关挡住"。
        /// </summary>
        public void Test契约_日志不得无条件格式化向量与浮点()
        {
            var hits = new System.Collections.Generic.List<string>();
            CollectRiskyLogLines("res://Script", hits, 0);

            // 只有这几类允许留着（都已被开关/调用方式隔离，或根本不是数值）：
            string[] allowed =
            {
                "CardContainer: Pos=",    // AreaSlot.DebugPrint()：手动调用的调试入口，不在任何 tick/重建路径
                "Player1Area: Pos=",      // 同上
                "Player2Area: Pos=",      // 同上
                "[动画][位移]",            // CardMoveAnim：整段被 `Diagnose`（--wp-animlog）包住
                "[动画][追踪开始]",        // CardMoveAnim：同上（`if (Diagnose && …)`）
                "[动画][捕获]",            // ArenaOl：被 `AnimLogEnabled`（--wp-animlog）包住
                "[动画][迁移]",            // ArenaOl：`if (AnimLogEnabled)` 包住
                "[R1][timing]",           // ArenaOl：被 `TimingLogEnabled` 包住
            };

            foreach (string hit in hits)
            {
                bool ok = false;
                for (int i = 0; i < allowed.Length; i++)
                    if (hit.Contains(allowed[i], System.StringComparison.Ordinal)) { ok = true; break; }
                Assert.IsTrue(ok,
                    "日志里直接格式化浮点/向量 ⇒ browser-wasm 上必崩（try/catch 拦不住）：\n  " + hit
                    + "\n改法：数值走 WebSafeText.Int/Float、向量走 PosText(...)，"
                    + "或把整条日志归到 --wp-animlog 之类的开关下并在此登记理由。");
            }

            // 反向：扫描器必须真的还能命中（修完 LogTappedCardSample 后白名单那几条仍在），
            // 否则目录/正则失效就会永远"零命中 = 假绿"。
            Assert.IsTrue(hits.Count > 0, "扫描器零命中 —— 目录遍历或判定失效了（假绿）");
        }

        /// <summary>`LogTappedCardSample` 的两处收口缺一不可：先判开关，且数值不得插值。</summary>
        public void Test契约_横置卡采样日志必须先判开关且不走浮点()
        {
            string src = StripCommentLines(Read("res://Script/UI/ArenaOl.cs"));
            string body = Slice(src, "private void LogTappedCardSample()", "private static string PosText(Vector2 v)");
            Assert.IsTrue(body.Length > 100, "没切到 LogTappedCardSample 方法体（改名了？契约要跟着改）");

            Assert.IsTrue(body.Contains("if (!AnimLogEnabled) return;"),
                "横置卡采样是取证日志，必须先判 --wp-animlog 开关再跑（默认不执行任何几何格式化）");
            Assert.IsFalse(body.Contains("={ui.Position}"), "不得插值 Vector2：要取小数点分隔符 ⇒ Web abort");
            Assert.IsFalse(body.Contains("RotationDegrees}"), "不得插值 float：同上");
            Assert.IsTrue(body.Contains("PosText("), "向量必须走 PosText(...)（逐个取整 + WebSafeText.Int）");
        }

        // ==================== 工具 ====================

        /// <summary>
        /// 扫出"日志调用里出现浮点/向量格式化"的行（跨行拼接：`GD.Print(` 与插值常分两行写）。
        /// 跳过整行注释与 `Script/Tests`（后者只在无头桌面跑，不会进 wasm）。
        /// </summary>
        private static void CollectRiskyLogLines(string dir, System.Collections.Generic.List<string> hits, int depth)
        {
            if (depth > 8) return;
            using var da = DirAccess.Open(dir);
            if (da == null) return;
            da.ListDirBegin();
            string f = da.GetNext();
            while (!string.IsNullOrEmpty(f))
            {
                if (da.CurrentIsDir())
                {
                    if (!f.StartsWith(".", System.StringComparison.Ordinal)
                        && !string.Equals(f, "Tests", System.StringComparison.Ordinal))
                        CollectRiskyLogLines(dir + "/" + f, hits, depth + 1);
                }
                else if (f.EndsWith(".cs", System.StringComparison.Ordinal))
                {
                    ScanFileForRiskyLogs(dir + "/" + f, hits);
                }
                f = da.GetNext();
            }
            da.ListDirEnd();
        }

        private static void ScanFileForRiskyLogs(string path, System.Collections.Generic.List<string> hits)
        {
            string src = StripCommentLines(Read(path));
            if (src.Length == 0) return;
            string[] lines = src.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (!IsLogCallStart(line)) continue;
                // 跨行拼接：从本行开始，直到出现 ");"（最多 6 行），避免漏掉"函数名一行、插值下一行"的写法
                var sb = new StringBuilder();
                for (int k = i; k < lines.Length && k < i + 6; k++)
                {
                    sb.Append(lines[k].Trim()).Append(' ');
                    if (lines[k].Contains(");", System.StringComparison.Ordinal)) break;
                }
                string call = sb.ToString();
                if (HasRiskyFormat(call)) hits.Add(path + " : " + line.Trim());
            }
        }

        private static bool IsLogCallStart(string line)
            => line.Contains("GD.Print(", System.StringComparison.Ordinal)
            || line.Contains("GD.PrintErr(", System.StringComparison.Ordinal)
            || line.Contains("GD.PushWarning(", System.StringComparison.Ordinal)
            || line.Contains("Console.WriteLine(", System.StringComparison.Ordinal);

        /// <summary>
        /// 判定"这条日志在格式化浮点/向量"。判据是**属性访问 + 闭合大括号**的形态（`…Position}` / `:F2}`），
        /// 以免把 `{spec.ScaleExpr}`（字符串表达式）或 `{batchSize}`（整数，含 "Size}" 字样）误判成数值。
        ///
        /// 已知覆盖边界（别当成"全仓已净"）：变量名直接插值（`$"{rect}"`、`$"{v}"`）只有当名字以 `Rect}`
        /// 收尾时才会命中；`{rect}` 这类小写变量名仍是漏网 —— 所以新增日志**仍然必须靠人**按
        /// `WebSafeText` 类头判断，本守门只负责把"已经踩过的形状"钉死。
        /// </summary>
        private static bool HasRiskyFormat(string call)
        {
            string[] tokens =
            {
                ".Position}", ".RotationDegrees}", ".Degrees}", ".Size}", ".Scale}", ".Basis}",
                "Rect}", "{globalMouse}", ":F0}", ":F1}", ":F2}", ":F3}", ":N0}", ":N1}", ":0.",
            };
            for (int i = 0; i < tokens.Length; i++)
                if (call.Contains(tokens[i], System.StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>剔除整行注释：契约断言在"代码里真的这么写"上，不能被注释里的示例命中。</summary>
        private static string StripCommentLines(string src)
        {
            var sb = new StringBuilder(src.Length);
            foreach (var line in src.Split('\n'))
            {
                if (line.TrimStart().StartsWith("//", System.StringComparison.Ordinal)) continue;
                sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        private static string Read(string resRelative)
        {
            using var f = FileAccess.Open(resRelative, FileAccess.ModeFlags.Read);
            if (f == null) return "";
            return f.GetAsText();
        }

        /// <summary>切出从 `startMarker` 到 `endMarker` 之间的源码（找不到返回空串）。</summary>
        private static string Slice(string src, string startMarker, string endMarker)
        {
            int a = src.IndexOf(startMarker, System.StringComparison.Ordinal);
            if (a < 0) return "";
            int b = src.IndexOf(endMarker, a + startMarker.Length, System.StringComparison.Ordinal);
            if (b < 0) b = src.Length;
            return src.Substring(a, b - a);
        }
    }
}
