using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace Script.Tests
{
    /// <summary>
    /// 【测试宿主·分片】把"选中的套件"按**实测耗时**均分成 N 片，`--shard=1/4` 取第 1 片。
    ///
    /// <para>
    /// **为什么不能按套件个数或用例数均分**：耗时分布极不均匀。2026-11-05 全量实测：
    /// 240 个套件 708.8s，其中 `GuiInputSmokeTests`（11 例 / 105s）、`ChoiceWindowContractsTests`（15 例 / 97s）、
    /// `LocalMatchFlowTests`（9 例 / 48s）、`ChoiceLifecycleTests`（5 例 / 25s）——
    /// **这 4 个套件 40 个用例就占了 39% 的时间**。按用例数均分会让它们随机落进某一片，
    /// 那一片比别人慢一倍，分片就失去意义。按耗时做 LPT（最长优先、塞进当前最空的片）才能对齐。
    /// </para>
    ///
    /// <para>
    /// **权重为什么是"提交进仓库的文件"而不是"跑完现记"**：分片必须**跨机确定性**——
    /// CI 上 4 个 runner 各跑 `--shard=i/4`，四份权重不一致就会出现"某套件跑了两遍、某套件没人跑"，
    /// 而那种缺口正是分片最容易引入的假绿。所以权重固定取自 `Script/Tests/suite-weights.json`（入库），
    /// 由 `工具/更新套件权重.py` 从最近一次全量报告刷新。
    /// 权重过期只会让分片**不均衡**（慢一点），不会让套件漏跑或重跑 —— 兜底见 <see cref="Pick"/> 的断言。
    /// </para>
    ///
    /// <para>
    /// **并行注意**：分片本身不并行。本项目的联机/本地对局用例各自绑**固定端口**
    /// （`ChoiceLifecycleTests` 18981、`GuiInputSmokeTests` 18990 …），
    /// 两个 Godot 进程同时跑会 `EADDRINUSE`。要并行必须先给端口加偏移量，
    /// 而 GUI 判据对机器负载敏感（见 `GuiInputSmokeTests` 里"单跑绿、全量偶发红"的注释），
    /// 所以默认不做并行。分片的用途是：**把 12 分钟切成若干段，按需要跑其中一段**，
    /// 以及给未来的 CI 多机分发留出口。
    /// </para>
    /// </summary>
    public static class ShardPlanner
    {
        /// <summary>分片数上限：防止 `--shard=1/999` 这类输入把 240 个套件切成 240 片。</summary>
        public const int MaxShards = 16;

        /// <summary>权重文件（入库，随仓库分发）。缺文件/坏文件时退回统一权重。</summary>
        public const string WeightsPath = "res://Script/Tests/suite-weights.json";

        /// <summary>
        /// 没有权重记录的套件按此估算（毫秒）。权重文件收录所有实测 &gt;0ms 的套件，
        /// 所以这里的缺省只兜底两种情况：套件本次实测为 0ms，或新套件尚未跑过全量刷新权重。
        /// 注意：fast 层预算审计会把整层 WeightOf 累加（见 TestTierAuditTests），
        /// 故缺省值**不能**承担"短套件估算"的职责——那会把 14 个实测几百毫秒的套件
        /// 放大成 400ms 各一份、虚增近 5 秒把门禁顶红（2026-11-28 的教训）。
        /// </summary>
        public const int DefaultWeightMs = 400;

        private static Dictionary<string, int> _weights;
        private static string _weightsWarning;
        private static int _totalMs;

        /// <summary>
        /// 权重文件记录的全量实测总耗时（毫秒）。0＝文件里没写这一项（手工小文件）。
        /// <para>
        /// 用途：把"fast 层该多快"从**绝对毫秒**改成**占全量的比例**（见
        /// <see cref="TestTiers.FastBudgetRatio"/>）。同一份名单换一台慢 1.4 倍的机器跑，
        /// 绝对耗时从 10.7s 涨到 16.1s，占比却只从 0.75% 走到 0.83% —— 绝对值判据会把
        /// "机器变慢"误报成"名单被塞重"（2026-12-01 全量就是这么红的）。
        /// </para>
        /// </summary>
        public static int TotalWeightMs
        {
            get { EnsureLoaded(); return _totalMs; }
        }

        /// <summary>上次加载时的告警（权重文件缺失/解析失败时为非空），供宿主打印一次。</summary>
        public static string LoadWarning
        {
            get { EnsureLoaded(); return _weightsWarning; }
        }

        /// <summary>某个套件的估算耗时（毫秒）。</summary>
        public static int WeightOf(string suiteName)
        {
            EnsureLoaded();
            if (suiteName != null && _weights != null && _weights.TryGetValue(suiteName, out int ms) && ms > 0)
                return ms;
            return DefaultWeightMs;
        }

        /// <summary>
        /// 取出第 <paramref name="index"/>（1 起）片。<paramref name="order"/> 是各套件的注册序号，
        /// 同时用于**稳定排序**（权重相同时按注册序，保证跨机一致）和**片内保序**
        /// （片内仍按注册序跑，与全量跑的相对顺序一致，避免"分片跑得通、全量跑不通"这类隔离假象）。
        /// </summary>
        public static List<T> Pick<T>(IReadOnlyList<T> selected, int index, int count, Func<T, string> nameOf, Func<T, int> order)
        {
            if (count <= 1) return new List<T>(selected);
            if (index < 1 || index > count)
                throw new ArgumentOutOfRangeException(nameof(index), $"--shard 的第几片必须在 1~{count} 之间");

            var items = new List<(T item, int weight, int ord)>(selected.Count);
            foreach (var s in selected) items.Add((s, WeightOf(nameOf(s)), order(s)));
            // 稳定：权重降序，同权重按注册序。List.Sort 不稳定，所以显式带上 ord 作为第二键。
            items.Sort((a, b) => a.weight != b.weight ? b.weight.CompareTo(a.weight) : a.ord.CompareTo(b.ord));

            var bins = new List<T>[count];
            var loads = new int[count];
            for (int i = 0; i < count; i++) bins[i] = new List<T>();

            foreach (var it in items)
            {
                int best = 0;
                for (int i = 1; i < count; i++)
                    if (loads[i] < loads[best]) best = i;      // 平局取最小下标 ⇒ 确定性
                bins[best].Add(it.item);
                loads[best] += it.weight;
            }

            var mine = bins[index - 1];
            // TestRunner 没有重写 Equals/GetHashCode ⇒ 默认比较器就是引用比较，正合此用（同实例同序）。
            var ordOf = new Dictionary<T, int>();
            foreach (var it in items) ordOf[it.item] = it.ord;
            mine.Sort((a, b) => ordOf[a].CompareTo(ordOf[b]));
            return mine;

            // 注意：这里**不做**"片内再均衡"或"溢出重分配"，LPT 的结论就是结论。
            // 分片的正确性由外部工具核对（见 build-and-test.sh 的 --verify-shards）：
            // 各片并集必须等于全集、交集必须为空 —— 那才是"没漏跑"的证据，不靠算法自称正确。
        }

        /// <summary>估算某片的总耗时（毫秒），仅用于打印。</summary>
        public static int EstimateMs<T>(IReadOnlyList<T> shard, Func<T, string> nameOf)
        {
            int sum = 0;
            foreach (var s in shard) sum += WeightOf(nameOf(s));
            return sum;
        }

        private static void EnsureLoaded()
        {
            if (_weights != null) return;
            _weights = new Dictionary<string, int>(StringComparer.Ordinal);
            try
            {
                string text = ReadAllText(WeightsPath);
                if (string.IsNullOrEmpty(text))
                {
                    _weightsWarning = $"[test] 分片权重文件缺失（{WeightsPath}），按统一 {DefaultWeightMs}ms 估算 —— 分片仍正确但可能不均衡";
                    return;
                }
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    _weightsWarning = $"[test] 分片权重文件格式不对（期望对象），按统一 {DefaultWeightMs}ms 估算";
                    return;
                }
                // 权重在 {"weights": {...}} 里；也接受平铺的 {"套件名": ms}（手工小文件）。
                JsonElement table = doc.RootElement;
                if (doc.RootElement.TryGetProperty("totalMs", out var totalEl)
                    && totalEl.ValueKind == JsonValueKind.Number
                    && totalEl.TryGetInt32(out int totalMs) && totalMs > 0)
                    _totalMs = totalMs;
                if (doc.RootElement.TryGetProperty("weights", out var nested) && nested.ValueKind == JsonValueKind.Object)
                    table = nested;
                foreach (var p in table.EnumerateObject())
                {
                    if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out int ms) && ms > 0)
                        _weights[p.Name] = ms;
                }
                if (_weights.Count == 0)
                    _weightsWarning = $"[test] 分片权重文件里没有读到任何套件耗时（键名对不上？），按统一 {DefaultWeightMs}ms 估算";
            }
            catch (Exception e)
            {
                _weightsWarning = $"[test] 分片权重文件读取失败（{e.Message}），按统一 {DefaultWeightMs}ms 估算";
            }
        }

        private static string ReadAllText(string resPath)
        {
            if (FileAccess.FileExists(resPath)) return FileAccess.GetFileAsString(resPath);
            string abs = ProjectSettings.GlobalizePath(resPath);
            return System.IO.File.Exists(abs) ? System.IO.File.ReadAllText(abs) : null;
        }
    }
}
