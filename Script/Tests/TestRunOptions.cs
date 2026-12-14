using System;
using System.Collections.Generic;
using System.Linq;

namespace Script.Tests
{
    /// <summary>
    /// 【测试宿主·命令行参数】只解析 `--` 之后的用户参数（Godot 用 `OS.GetCmdlineUserArgs()` 取），
    /// 不参与任何游戏逻辑，仅供 headless / CI / AI 自闭环使用。
    ///
    /// 支持：
    ///   --only=JC021,JC0   只跑"套件名或用例名包含该前缀"的套件（逗号分隔，任一命中即跑）
    ///   --report=&lt;路径&gt;  报告落盘路径（默认 user://test-report.json）
    ///   --list             只列出将被选中的套件与用例数后退出（退出码 0），用于生成"套件↔卡号"对照
    ///   --repeat=N         把选中的套件**整体重跑 N 轮**（默认 1，上限 50），用于暴露"偶现"类缺陷
    ///                      （腾讯文档 JC047「一方地区内没有角色时效果没结算（偶现）」就属于这一类：
    ///                       跑一次必绿，只有重复跑才可能撞上）。轮次之间套件实例各自重建，
    ///                       但**跨套件的静态单例不在隔离范围内** —— 重跑若稳定失败，先怀疑测试隔离而不是业务 bug。
    ///   --seed=N           强制整轮用种子 N（覆盖各用例硬编码的 DebugSeed），见 <see cref="Seeds"/>
    ///   --seeds=1-8,40     同上但扫一串种子（支持 `A-B` 区间与逗号列表，顺序保留、自动去重）
    ///   --shard=1/4        只跑"按实测耗时均分后的第 1 片"（共 4 片），见 <see cref="ShardPlanner"/>
    ///   --tier=fast        只跑某一层（目前仅 `fast`：全库静态门禁，约 5 秒），见 <see cref="TestTiers"/>
    ///
    /// 未知参数一律报错退出（退出码 2），不静默忽略 —— 拼错参数的自动化比没参数更危险。
    /// </summary>
    public sealed class TestRunOptions
    {
        public List<string> Only = new List<string>();
        public string ReportPath;
        public bool ListOnly;
        public int Repeat = 1;
        public string[] BotPair;
        public string BotExperimentPath;
        public string BotPoolPath;
        public string BotGatePath;
        public string ExploreCard;
        public int? ExploreSeat;
        public bool BotFull;
        public bool EffectTrace;
        public bool BotCalibration;
        public Script.Net.Godot.BotDifficulty[] BotDifficulties;
        public int? BotFirstPlayer;

        /// <summary>
        /// 【种子扫描】要跑的种子列表；空＝不干预（各用例用自己硬编码的 DebugSeed）。
        ///
        /// <para>
        /// **为什么需要**：全量用例里 `DebugSeed` 高度集中（71 出现最多，其次 173/7），
        /// 也就是说"2192 个用例"实际只覆盖了极少数几种牌序。规则引擎里大量分支依赖
        /// "手里有没有某张牌 / 牌库顶是什么"，单一牌序下全绿并不能说明换个牌序还成立。
        /// </para>
        ///
        /// <para>
        /// **用法**：`--seeds=1-8` 会把**选中的套件**分别在 8 个种子下各跑一遍，报告里按种子汇总。
        /// 跑全量 × 8 个种子 ≈ 8 倍时间，实际用它时通常配 `--only=` 缩小范围。
        /// 判定沿用同一套：任一（套件,种子）组合失败 ⇒ 退出码非 0。
        /// </para>
        /// </summary>
        public List<int> Seeds = new List<int>();

        /// <summary>
        /// 【分片】只跑第 <see cref="ShardIndex"/> 片（1 起），共 <see cref="ShardCount"/> 片。0/1 = 不分片。
        /// <para>
        /// **用途**：全量跑 12 分钟且随卡片增加线性变长。分片把"全量"切成可在**任何空档**里跑完的小段
        /// （4 片 ≈ 各 3 分钟），也给出未来多机 CI 的出口。
        /// </para>
        /// <para>
        /// **纪律**：分片通过不代表全量通过 —— 分片只减少"这一次跑了多少"，
        /// 不减少"必须有某一时刻所有片都跑过"。见 `制作指南/测试规范.md` §十"什么时候必须跑全量"。
        /// </para>
        /// </summary>
        public int ShardIndex;
        public int ShardCount = 1;

        /// <summary>
        /// 【分层】只跑某一层（目前仅 `fast`）。null = 不分层。
        /// 与 <see cref="Only"/> 是**交集**：tier 划定范围，only 在其内再筛。
        /// </summary>
        public string Tier;

        public string Error;

        /// <summary>种子个数上限：防止 `--seeds=1-999999` 这类输入把 CI 挂死。</summary>
        public const int MaxSeeds = 64;

        public static TestRunOptions Parse(string[] args)
        {
            var o = new TestRunOptions();
            if (args == null) return o;

            foreach (var raw in args)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var a = raw.Trim();
                if (!a.StartsWith("--", StringComparison.Ordinal)) continue;

                int eq = a.IndexOf('=');
                string key = eq < 0 ? a.Substring(2) : a.Substring(2, eq - 2);
                string val = eq < 0 ? null : a.Substring(eq + 1);

                // 【诊断开关·2026-12-05】这类参数**只影响引擎侧的日志**，不参与选套件，
                // 由 `ArenaOl._Ready` 自己读 `OS.GetCmdlineArgs()` 消费。这里必须放行，
                // 否则 `bash 工具/build-and-test.sh <名> --only=… --wp-animlog` 会被判成
                // 「未知参数」直接 exit 2 —— 动画取证就只剩"改代码再跑"一条路。
                // 只放行确定存在的四个（拼错的仍然报错，保持"拼错比没参数更危险"的纪律）。
                if (key is "wp-animlog" or "wp-timing" or "wp-timing2" or "wp-autopass") continue;

                switch (key.ToLowerInvariant())
                {
                    case "only":
                    case "suite":
                        if (string.IsNullOrEmpty(val))
                        {
                            o.Error = "--only 需要一个前缀，例如 --only=JC021,JC0";
                            return o;
                        }
                        foreach (var t in val.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                            o.Only.Add(t.Trim());
                        break;

                    case "report":
                        if (string.IsNullOrEmpty(val))
                        {
                            o.Error = "--report 需要一个路径";
                            return o;
                        }
                        o.ReportPath = val;
                        break;

                    case "list":
                        o.ListOnly = true;
                        break;

                    case "repeat":
                        if (!int.TryParse(val, out int n) || n < 1 || n > 50)
                        {
                            o.Error = "--repeat 需要 1~50 的整数，例如 --repeat=5";
                            return o;
                        }
                        o.Repeat = n;
                        break;

                    case "seed":
                    case "seeds":
                        if (!TryParseSeeds(val, out var seeds, out string seedErr))
                        {
                            o.Error = seedErr;
                            return o;
                        }
                        o.Seeds = seeds;
                        break;

                    case "bot-gate":
                        if (string.IsNullOrWhiteSpace(val) || o.BotGatePath != null)
                        {
                            o.Error = "--bot-gate 需要一份训练候选配置";
                            return o;
                        }
                        o.BotGatePath = val;
                        break;
                    case "bot-pool":
                        if (string.IsNullOrWhiteSpace(val) || o.BotPoolPath != null)
                        {
                            o.Error = "--bot-pool 需要一个导出路径";
                            return o;
                        }
                        o.BotPoolPath = val;
                        break;
                    case "bot-experiment":
                        if (string.IsNullOrWhiteSpace(val) || o.BotExperimentPath != null)
                        {
                            o.Error = "--bot-experiment 需要一份 JSON 配置文件路径";
                            return o;
                        }
                        o.BotExperimentPath = val;
                        break;
                    case "bot-pair":
                        var pair = val?.Split(',', StringSplitOptions.TrimEntries);
                        if (pair?.Length != 2 || pair.Any(id => !Script.IO.BotDeckCatalog.Profiles.Any(profile => profile.Id == id)))
                        {
                            o.Error = "--bot-pair 需要两个内置 BOT ID，如 white-anglican,green-black-renown";
                            return o;
                        }
                        o.BotPair = pair;
                        break;

                    case "bot-explore":
                        if (string.IsNullOrEmpty(val) || !System.Text.RegularExpressions.Regex.IsMatch(val, @"\A[A-Z]{2,4}[0-9]{2,4}\z"))
                        {
                            o.Error = "--bot-explore 需要牌号，例如 WM008 或 XQ033";
                            return o;
                        }
                        o.ExploreCard = val;
                        break;
                    case "bot-explore-seat":
                        if (val is not ("1" or "2"))
                        {
                            o.Error = "--bot-explore-seat 需要座位 1 或 2";
                            return o;
                        }
                        o.ExploreSeat = val == "1" ? 1 : 2;
                        break;
                    case "effect-trace" when val == null:
                        o.EffectTrace = true;
                        break;
                    case "bot-full":
                        o.BotFull = true;
                        break;

                    case "bot-calibration":
                        o.BotCalibration = true;
                        break;

                    case "bot-difficulty":
                        var difficultyNames = val?.Split(',', StringSplitOptions.TrimEntries);
                        var validDifficulties = Enum.GetNames<Script.Net.Godot.BotDifficulty>();
                        if (difficultyNames == null || difficultyNames.Length is < 1 or > 2 ||
                            difficultyNames.Any(name => !validDifficulties.Contains(name, StringComparer.OrdinalIgnoreCase)))
                        {
                            o.Error = "--bot-difficulty 需要 normal、medium、hard 中的一档或两档";
                            return o;
                        }
                        o.BotDifficulties = new[] { difficultyNames[0], difficultyNames[^1] }
                            .Select(name => Enum.Parse<Script.Net.Godot.BotDifficulty>(name, ignoreCase: true)).ToArray();
                        break;

                    case "bot-first-player":
                        if (val is not ("1" or "2"))
                        {
                            o.Error = "--bot-first-player 需要座位 1 或 2";
                            return o;
                        }
                        o.BotFirstPlayer = int.Parse(val);
                        break;

                    case "shard":
                        if (!TryParseShard(val, out int shardIdx, out int shardCount, out string shardErr))
                        {
                            o.Error = shardErr;
                            return o;
                        }
                        o.ShardIndex = shardIdx;
                        o.ShardCount = shardCount;
                        break;

                    case "tier":
                        if (!TestTiers.IsKnown(val))
                        {
                            o.Error = $"--tier 只支持 {TestTiers.DescribeKnown()}（收到「{val}」）";
                            return o;
                        }
                        o.Tier = val.ToLowerInvariant();
                        break;

                    default:
                        o.Error = $"未知参数：{a}（支持 --only= / --report= / --list / --repeat= / --seed= / --seeds= / --shard= / --tier= / --bot-pool= / --bot-experiment= / --bot-pair= / --bot-full / --bot-calibration / --bot-difficulty= / --bot-first-player=）";
                        return o;
                }
            }
            if ((o.BotPoolPath != null || o.BotGatePath != null) && (o.Only.Count != 1 ||
                o.BotPoolPath != null && (o.BotGatePath != null || o.Only[0] != nameof(BotPoolTests)) ||
                o.BotGatePath != null && o.Only[0] != nameof(BotTrainingGateTests) ||
                o.BotExperimentPath != null || o.BotPair != null || o.BotFull || o.BotCalibration ||
                o.BotDifficulties != null || o.BotFirstPlayer.HasValue || o.ExploreCard != null ||
                o.ExploreSeat.HasValue || o.Seeds.Count != 0 || o.Tier != null || o.ShardCount != 1 ||
                o.Repeat != 1 || o.ListOnly))
                o.Error = "--bot-pool 或 --bot-gate 只允许单次运行各自的专用套件";
            if (o.BotExperimentPath != null && (o.BotPair != null || o.BotFull || o.BotCalibration ||
                o.BotDifficulties != null || o.BotFirstPlayer.HasValue || o.ExploreCard != null ||
                o.ExploreSeat.HasValue || o.Seeds.Count != 0 || o.Tier != null || o.ShardCount != 1))
                o.Error = "--bot-experiment 的卡组、种子、规则与双方策略由配置文件统一指定";
            if (o.ExploreSeat != null && o.ExploreCard == null)
                o.Error = "--bot-explore-seat 需要 --bot-explore";
            if (o.ExploreCard != null && (o.BotPair == null || o.BotCalibration || o.BotDifficulties != null))
                o.Error = "探索需要 --bot-pair，使用普通难度和生产规则，不能与校准或难度参数共用";
            return o;
        }

        /// <summary>
        /// 解析种子串：`71` / `1-8` / `1,3,5-7` / `1-8,40`。区间含两端，保留书写顺序并去重。
        /// 任何一段不合法都整体失败（不静默跳过——跳过会让"扫了 8 个种子"实际只跑了 3 个）。
        /// </summary>
        public static bool TryParseSeeds(string val, out List<int> seeds, out string error)
        {
            seeds = new List<int>();
            error = null;
            if (string.IsNullOrWhiteSpace(val))
            {
                error = "--seeds 需要一个种子或区间，例如 --seeds=1-8 或 --seed=71";
                return false;
            }

            foreach (var rawPart in val.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string part = rawPart.Trim();
                if (part.Length == 0) continue;

                int dash = part.IndexOf('-', 1);   // 允许负号？不允许：从下标 1 起找，'-5' 会被当作非法
                if (dash < 0)
                {
                    if (!int.TryParse(part, out int one) || one < 0)
                    {
                        error = $"--seeds 里的「{part}」不是合法种子（需为非负整数，如 71）";
                        return false;
                    }
                    if (!seeds.Contains(one)) seeds.Add(one);
                }
                else
                {
                    string a = part.Substring(0, dash).Trim();
                    string b = part.Substring(dash + 1).Trim();
                    if (!int.TryParse(a, out int from) || !int.TryParse(b, out int to) || from < 0 || to < from)
                    {
                        error = $"--seeds 里的「{part}」不是合法区间（需形如 1-8，且左 ≤ 右、均为非负）";
                        return false;
                    }
                    if (to - from + 1 > MaxSeeds)
                    {
                        error = $"--seeds 区间「{part}」跨越 {to - from + 1} 个种子，上限 {MaxSeeds}";
                        return false;
                    }
                    for (int s = from; s <= to; s++)
                        if (!seeds.Contains(s)) seeds.Add(s);
                }

                if (seeds.Count > MaxSeeds)
                {
                    error = $"--seeds 展开后共 {seeds.Count} 个种子，上限 {MaxSeeds}";
                    seeds.Clear();
                    return false;
                }
            }

            if (seeds.Count == 0)
            {
                error = "--seeds 没有解析出任何种子";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 解析分片串：`1/4`。第几片从 1 起、总数上限 <see cref="ShardPlanner.MaxShards"/>。
        /// 越界一律报错 —— `--shard=0/4` 静默当成"跑第 1 片"会让两片跑同一批套件、另一片没人跑。
        /// </summary>
        public static bool TryParseShard(string val, out int index, out int count, out string error)
        {
            index = 0; count = 1; error = null;
            if (string.IsNullOrWhiteSpace(val))
            {
                error = "--shard 需要形如 1/4 的值（第几片/共几片）";
                return false;
            }
            var parts = val.Split('/');
            if (parts.Length != 2 ||
                !int.TryParse(parts[0].Trim(), out index) ||
                !int.TryParse(parts[1].Trim(), out count))
            {
                error = $"--shard 里的「{val}」格式不对（需形如 1/4）";
                return false;
            }
            if (count < 1 || count > ShardPlanner.MaxShards)
            {
                error = $"--shard 的总片数需在 1~{ShardPlanner.MaxShards} 之间（收到 {count}）";
                return false;
            }
            if (index < 1 || index > count)
            {
                error = $"--shard 的第几片需在 1~{count} 之间（收到 {index}）";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 判断某套件是否被选中：套件名命中，或该套件下任一用例方法名命中（任一 token 命中即选中）。
        /// 加"用例名"是为了覆盖"套件名不含卡号但用例名含卡号"的情形（如 P3MultiTargetTests 里的 JC021 用例）。
        /// </summary>
        public bool Matches(string suiteName, string[] caseNames)
        {
            if (Only.Count == 0) return true;
            foreach (var token in Only)
            {
                if (string.IsNullOrEmpty(token)) continue;
                if (suiteName != null && suiteName.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                if (caseNames == null) continue;
                foreach (var c in caseNames)
                    if (c != null && c.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
            }
            return false;
        }
    }
}
