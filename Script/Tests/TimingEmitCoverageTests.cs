using System;
using System.Collections.Generic;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;

namespace Script.Tests
{
    /// <summary>
    /// 【覆盖度·批3③】触发时机（`EffectTiming`）的接线覆盖审计。
    ///
    /// 要防的问题（腾讯文档里「该触发没触发」那一类，B-JC061-1 / B-JC037-1 / B-JC083-1 …）：
    /// 卡上挂了一个时机，但引擎里**没有任何地方广播这个事件** ⇒ 该效果在生产路径上永远不会发生，
    /// 而所有现有用例都不会红（用例多半直接 `ResolveEffect` 驱动，绕过了触发收集）。
    ///
    /// 判据：
    ///  ① 卡数据里实际用到的每一个「事件型」时机，源码里必须存在对应的 `Emit(GameEvent.X)`；
    ///  ② 豁免集（持续 / 静止 / 激活 / 事务卡专属路径）必须与实测「无 Emit 的时机」**完全一致**
    ///     —— 多一项（悄悄豁免）或少一项（已接线却没删豁免）都红；
    ///  ③ 覆盖看板（只打印）：每个时机的"卡数"，供人工判断哪一类触发投入不足。
    ///
    /// 2026-10-29 实测基线：事件型时机 **18/18 全部有 Emit**，无 Emit 的 5 个全是非事件型。
    /// 也就是说本判据当前**抓不到现存 bug**，它的作用是"新增时机忘了接线时立刻红"。
    ///
    /// 边界：本判据只证明"引擎会广播这个事件"，**不证明**"这张卡的触发条件、来源区、作用域写对了"
    /// （B-JC061-1 的真实根因是"挂了语义不对的时机"，广播是好的）。那一层只能靠真实卡行为用例。
    /// </summary>
    public class TimingEmitCoverageTests : TestRunner
    {
        /// <summary>
        /// 【稳定性·2026-11-17】本套件要装载 `Cards/Data/PlayerCards/JC/` 下**全部 135 个 `.tres`**，
        /// 循环里逐个丢弃包装 ⇒ 一批可终结的 `RefCounted`。若把终结留给 GC 在任意分配点触发，
        /// 会命中 Godot 的 RefCounted 终结器竞态（`gchandle.is_released()` → `0xC000001D`，进程直接死，
        /// C# 侧拦不住，连报告都来不及落盘）。实测 `--tier=fast` 固定崩在本套件里。
        ///
        /// 两道处置缺一不可：
        ///  · **减少产生**：装载改为套件级缓存，每轮只装一次（**405 → 135 次 Load**，见 `CollectUsedTimings`）；
        ///  · **钉住时机**：本开关把终结钉在"用例刚结束、引擎仍健在"的确定位置。
        /// 只留本开关（无缓存）时仍有余量风险；只留缓存（无本开关）时单批 135 个包装仍可能落在危险分配点。
        /// </summary>
        protected override bool CollectBetweenCases => true;

        /// <summary>
        /// 不需要 `Emit(GameEvent…)` 的时机 —— 它们不走触发总线：
        ///  · `Continuous` / `Static`：持续与静止效果，进注册表实时生效，**不入堆叠、不广播**；
        ///  · `CharacterActivated` / `AttachmentActivated`：激活能力，玩家主动发动，由 `ActivateAbility` 走；
        ///  · `OnSorceryCast`：事务卡打出即结算，走 `EffectEngine.ResolveSorcery` 专属路径（见枚举注释的 TODO）；
        ///  · `ContinuousDirect`【2026-10-30·JC034】"持续能力的直接结算"：不是总线事件，而是由**时机消费点**
        ///    （`CombatManager` 在战斗对抗伤害分配完成后）直接调 `EffectEngine.RunContinuousDirectAsync`。
        ///    它故意**不**广播 `GameEvent`（否则就变回触发管线），故没有、也不该有 `Emit`。
        /// </summary>
        private static readonly HashSet<string> NonEventTimings = new HashSet<string>
        {
            "Continuous",
            "Static",
            "CharacterActivated",
            "AttachmentActivated",
            "OnSorceryCast",
            "ContinuousDirect",
        };

        private const string CardDir = "res://Cards/Data/PlayerCards/JC/";

        // —— 套件级装载缓存（2026-11-17 根治「每用例重载」）——
        // 三个用例原先各调一次 `CollectUsedTimings` ⇒ 3×135＝405 次 `ResourceLoader.Load`。
        // 现在整轮只装一次（135 次）。缓存里**只放纯数据**（string → int），绝不持有 `PlayerCardData`
        // ⇒ 不延长任何 `RefCounted` 的生命周期，终结仍归 GC 与 `CollectBetweenCases` 管。
        private static Dictionary<string, int> _usedTimingsCache;
        private static int _usedTimingsCacheCards;
        private static int _usedTimingsCacheFiles;
        private static int _loadAttempts;   // 累计 `ResourceLoader.Load` 调用次数（判据用，不是缓存）

        /// <summary>递归收集目录下所有 .cs 的文本（只用于扫 `Emit(` 调用点）。</summary>
        private static void CollectSources(string dirPath, List<string> sink)
        {
            var dir = DirAccess.Open(dirPath);
            if (dir == null) return;
            foreach (var f in dir.GetFiles())
            {
                if (!f.EndsWith(".cs", StringComparison.Ordinal)) continue;
                var fa = FileAccess.Open(dirPath + "/" + f, FileAccess.ModeFlags.Read);
                if (fa == null) continue;
                sink.Add(fa.GetAsText());
                fa.Close();
            }
            foreach (var sub in dir.GetDirectories())
            {
                if (sub == "." || sub == "..") continue;
                CollectSources(dirPath + "/" + sub, sink);
            }
        }

        /// <summary>从源码里提取"被真正 Emit 过的事件名"。注释行不算（`//` 开头的行直接跳过）。</summary>
        private static HashSet<string> CollectEmittedEvents(out int filesScanned)
        {
            var sources = new List<string>();
            CollectSources("res://Script/Manager", sources);
            CollectSources("res://Script/Game", sources);
            CollectSources("res://Cards/Effects", sources);
            filesScanned = sources.Count;

            var set = new HashSet<string>();
            foreach (var src in sources)
            {
                foreach (var raw in src.Split('\n'))
                {
                    int cmt = raw.IndexOf("//", StringComparison.Ordinal);
                    string line = cmt >= 0 ? raw.Substring(0, cmt) : raw;
                    if (line.IndexOf("Emit(", StringComparison.Ordinal) < 0) continue;
                    int p = 0;
                    while (true)
                    {
                        int at = line.IndexOf("GameEvent.", p, StringComparison.Ordinal);
                        if (at < 0) break;
                        int s = at + "GameEvent.".Length;
                        int e = s;
                        while (e < line.Length && (char.IsLetterOrDigit(line[e]) || line[e] == '_')) e++;
                        if (e > s) set.Add(line.Substring(s, e - s));
                        p = e;
                    }
                }
            }
            return set;
        }

        /// <summary>
        /// 用运行时对象统计"卡数据里实际用到的时机"⇒ 时机名 → 用到它的卡数。
        /// 结果**套件级缓存**：同一进程内卡数据只读不变，重复装载纯属浪费（且是崩溃来源）。
        /// 缓存只保留纯数据，不保留任何 Godot 对象。
        /// </summary>
        private static Dictionary<string, int> CollectUsedTimings(out int cardsScanned)
        {
            // 幂等；保持"每次取值都保证效果注册表就绪"的旧语义（缓存命中路径也要走）。
            Cards.Effects.AllEffects.RegisterAll();

            if (_usedTimingsCache != null)
            {
                cardsScanned = _usedTimingsCacheCards;
                return _usedTimingsCache;
            }

            var used = new Dictionary<string, int>();
            cardsScanned = 0;
            int files = 0;
            var dir = DirAccess.Open(CardDir);
            Assert.IsNotNull(dir, $"无法打开卡目录 {CardDir}");
            if (dir == null) return used;

            foreach (var file in dir.GetFiles())
            {
                if (!file.EndsWith(".tres", StringComparison.Ordinal)) continue;
                files++;
                _loadAttempts++;
                var tmpl = ResourceLoader.Load<PlayerCardData>(CardDir + file);
                if (tmpl == null) continue;
                CardEffectFactory.EnsureEffects(tmpl);
                cardsScanned++;
                var seen = new HashSet<string>();
                if (tmpl.EffectDataList == null) continue;
                foreach (var e in tmpl.EffectDataList)
                {
                    if (e == null) continue;
                    string name = e.Timing.ToString();
                    if (seen.Add(name)) used[name] = used.TryGetValue(name, out int n) ? n + 1 : 1;
                }
            }

            // 只缓存"真的扫到了东西"的结果：目录打不开／全空时不留缓存，
            // 免得把一次失败焊成后续用例的"恒绿"。
            if (files > 0 && cardsScanned > 0)
            {
                _usedTimingsCache = used;
                _usedTimingsCacheCards = cardsScanned;
                _usedTimingsCacheFiles = files;
            }
            return used;
        }

        /// <summary>① 事件型时机必须真的被 Emit（否则该卡在生产路径上永远不会触发）。</summary>
        public void TestTiming_事件型时机必须有广播点()
        {
            var emitted = CollectEmittedEvents(out int files);
            Assert.IsTrue(files >= 100, $"源码扫描应覆盖 ≥100 个文件（实际 {files}）：扫空会让判据永远绿");
            Assert.IsTrue(emitted.Count >= 15,
                $"应扫出 ≥15 个被 Emit 的事件（实际 {emitted.Count}）：解析失效会让判据永远绿");

            var used = CollectUsedTimings(out int cards);
            Assert.IsTrue(cards >= 100, $"应扫到 ≥100 张 JC 卡（实际 {cards}）");

            var missing = new List<string>();
            foreach (var kv in used)
            {
                string timing = kv.Key;
                if (NonEventTimings.Contains(timing)) continue;
                if (!emitted.Contains(timing))
                    missing.Add($"{timing}（{kv.Value} 张卡在用）");
            }

            Assert.AreEqual(0, missing.Count,
                "以下时机被卡数据使用，但**源码里没有任何对应的 Emit** ⇒ 这些卡的触发在生产路径上永远不会发生"
                + "（用例若用 `ResolveEffect` 直接驱动，照样全绿）：\n  " + string.Join("\n  ", missing));
        }

        /// <summary>② 豁免集必须与实测一致：多一项＝悄悄豁免，少一项＝已接线却没删豁免。</summary>
        public void TestTiming_豁免集必须与实测一致()
        {
            var emitted = CollectEmittedEvents(out _);
            var used = CollectUsedTimings(out _);

            var actuallyNoEmit = new HashSet<string>();
            foreach (var kv in used)
                if (!emitted.Contains(kv.Key)) actuallyNoEmit.Add(kv.Key);

            var extra = new List<string>();     // 豁免了但实测有 Emit
            foreach (var t in NonEventTimings)
                if (!actuallyNoEmit.Contains(t))
                    extra.Add($"{t}（已豁免，但" + (emitted.Contains(t) ? "有 Emit" : "卡未使用") + "）");

            var lack = new List<string>();      // 实测无 Emit 却不在豁免集
            foreach (var t in actuallyNoEmit)
                if (!NonEventTimings.Contains(t)) lack.Add(t);

            Assert.AreEqual(0, lack.Count,
                "以下时机实测**没有 Emit** 却不在豁免集里 ⇒ 要么补广播点，要么显式登记为非事件型：\n  "
                + string.Join("\n  ", lack));
            Assert.AreEqual(0, extra.Count,
                "以下时机在豁免集里，但实测**已有 Emit 或已无卡使用** ⇒ 豁免过期，请移出（豁免表是登记表，不是垃圾桶）：\n  "
                + string.Join("\n  ", extra));
        }

        /// <summary>③ 覆盖看板（只打印不失败）：每个时机的卡数，供判断哪类触发投入不足。</summary>
        public void TestTiming_覆盖看板()
        {
            var used = CollectUsedTimings(out int cards);
            var list = new List<KeyValuePair<string, int>>(used);
            list.Sort((a, b) => b.Value.CompareTo(a.Value));
            var sb = new System.Text.StringBuilder();
            sb.Append($"[Timing 看板] JC {cards} 张卡使用的触发时机：");
            foreach (var kv in list) sb.Append($" {kv.Key}={kv.Value}");
            GD.Print(sb.ToString());
            Assert.IsTrue(list.Count >= 10, $"应统计到 ≥10 种时机（实际 {list.Count}）");
        }

        /// <summary>
        /// ④ 全库只在套件级装载一次（防回退）。
        ///
        /// 这条锁的是 2026-11-17 那次 `0xC000001D` 的**成因侧**：三个用例各装载一遍全库
        /// （3×135＝405 次 `ResourceLoader.Load`，每个 `.tres` 的 `RefCounted` 包装在循环里被立刻丢弃），
        /// 终结时机完全不受控。判据不检查"崩溃有没有发生"（那只能靠进程退出码，测试里看不见），
        /// 而是直接锁"装载次数"——它是可观测、可断言的因果上游。
        ///
        /// 负例：去掉 `CollectUsedTimings` 的缓存短路 ⇒ 本用例第二次读取时 Load 次数翻倍 ⇒ 红。
        /// </summary>
        public void TestTiming_全库只装载一次()
        {
            CollectUsedTimings(out int cards);
            int files = _usedTimingsCacheFiles;
            int afterFirst = _loadAttempts;
            Assert.IsTrue(cards >= 100, $"应扫到 ≥100 张 JC 卡（实际 {cards}）：扫空会让判据永远绿");
            Assert.IsTrue(files >= 100, $"应扫到 ≥100 个 `.tres`（实际 {files}）");
            Assert.AreEqual(files, afterFirst,
                $"每个 `.tres` 恰好 Load 一次：目录有 {files} 个文件 ⇒ Load 次数应为 {files}，实际 {afterFirst}");

            CollectUsedTimings(out int cardsAgain);
            Assert.AreEqual(cards, cardsAgain, "第二次读取统计到的卡数应与第一次一致");
            Assert.AreEqual(afterFirst, _loadAttempts,
                $"★第二次读取不得重新装载全库：Load 次数 {afterFirst} → {_loadAttempts}"
                + "（回退成每用例重载＝3×135＝405 次，正是 0xC000001D 的来源）");
        }
    }
}
