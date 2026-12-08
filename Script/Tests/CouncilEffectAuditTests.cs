using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;

namespace Script.Tests
{
    /// <summary>
    /// 【2026-10-31】秘社（MSJC）效果整体审计 —— 把玩家卡那几套"卡面 ↔ 实现"自动护栏平移到秘社。
    ///
    /// 背景：秘社效果与玩家卡效果**走同一套 `EffectData`**，但既有自动护栏全部只扫
    /// `res://Cards/Data/PlayerCards/JC/`（`JCCardTextAuditTests` / `JCEffectSelfAuditTests` /
    /// `ModalityConsistencyAuditTests` / `TimingEmitCoverageTests`），秘社侧只有逐卡手写用例
    /// （`CouncilEffectTests` / `CouncilEffectBatch2Tests`）⇒ 改一张秘社脚本时**没有系统性拦截**，
    /// 只能靠人玩到才报（A57 的"忘了 `Target = null` ⇒ 能力永远不可发动"就是这么踩出来的）。
    ///
    /// 本套件把 17 张秘社卡全部扫一遍，按"卡面文本 ↔ 脚本装载"比对：
    ///  ① 结构卫生：每个激活选项恰一条 `CouncilActivated` 效果、行动窗口、横置代价、费用、EffectId 唯一；
    ///  ② 行动行 ↔ 选项一一对应（数量与费用）——卡文写了几条能力、每条多少费，脚本必须一一对上；
    ///  ③ 目标通道与卡文一致：`Target`（玩家选卡）/ `NeedsAreaTarget`（选地区）不得多也不得少，
    ///    含 A57 防呆"无目标能力必须显式 `Target = null`"（`EffectData.Target` **默认非 null**，
    ///     忘了清空 ⇒ `CanActivateCouncil` 会按"需要选目标"判，能力永远不可发动）；
    ///  ④ "每局游戏只能发动一次" ⇒ `MaxUsesPerGame = 1`（反之不得误标）；
    ///  ⑤ 构筑限制（≥N 张【X】/ 只能包含白名单 / 非X非中立 ≤N 张）与卡文一致；
    ///  ⑥ 初始手牌数；
    ///  ⑦ 持续 / 开局 / 首回合触发必须在卡文里有依据（且反之：卡文有、脚本不能漏）；
    ///  ⑧ 条件谓词已登记到 `EffectEngine.EvaluateCondition`，动作动词在 `EffectEngine` 有执行分支。
    ///
    /// 纪律：违规项**全量收集**后统一断言（不是只报第一条）；确属"卡文如此"的例外写进
    /// <see cref="Exemptions"/>（键＝`UID前缀|判据|词`，值＝理由），保证可审计。
    /// </summary>
    public class CouncilEffectAuditTests : TestRunner
    {
        private const string Dir = "res://Cards/Data/CouncilCards/";

        /// <summary>
        /// 当前秘社卡总数（MSJC001~017 ＋ MSLC01~06 ＋ MSBQ01~04 ＋ MSCQ01~02 ＋ MSJZ01~04 ＋ MSWM01~04）。
        /// 【2026-11-08 LC 秘社批1】目录改为**递归**（`JC/` ＋ `LC/`），扫少了会让整批判据"永远绿"，故显式校验。
        /// 【2026-11-12 秘社数据批】BQ/CQ/JZ/WM 四个分包的数据入库，23 → 37（新增 14 张只建 `.tres`，效果未做）。
        /// 新增秘社卡时**必须**同步改这个数（只许按"实际增加"上调，下调要写理由）。
        /// </summary>
        private const int ExpectedCardCount = 38;

        /// <summary>
        /// 【2026-11-12 秘社数据批】**只有 `.tres` 数据、效果尚未实现**的秘社卡：`UID前缀` → 缺口摘要。
        ///
        /// 为什么要有这张表：BQ/CQ/JZ/WM 四个分包共 14 张秘社卡先入库（卡文 / 构筑限制 / 初始手牌 / 副名），
        /// 效果（`ActivationOptions` ＋ 持续/触发通道）留待后续批次。若不给它们登记，
        /// 判据①②⑦ 会把"卡文有行动行、脚本零选项"当成漏做 —— 那是**已知的待办**而不是缺陷。
        ///
        /// 防腐：判据① 会反向断言"登记在这里的卡**必须**没有任何激活选项"——
        /// 一旦某张卡把效果做上了却忘了删本表，立刻红（防止本表变成长期的假绿遮羞布）。
        /// **实现一张就删一条**，并同步 `文档/进度与核查/效果台账/秘社卡.md`。
        /// </summary>
        private static readonly Dictionary<string, string> PendingCards = new()
        {
        };

        /// <summary>
        /// 【2026-11-12 秘社数据批】**构筑限制句式现有模型表达不了**的卡：`UID前缀` → 理由。
        ///
        /// 只允许登记"模型缺语义"，不能用来掩盖"写错了"。这两张的 `.tres` 因此 `Restrictions` 为空，
        /// 构筑界面不会提示也不会拦截（已知缺口，见 `文档/设计/秘社/秘社构筑限制模型扩展设计稿.md`）。
        /// </summary>
        private static readonly Dictionary<string, string> RestrictionExemptions = new()
        {
            { "MSBQ04", "『只能包含任意一个颜色派系和中立派系的牌』＝任选一色 + 中立，模型只有固定白名单，无「任选一色」语义" },
        };

        /// <summary>豁免表：`UID前缀|判据|词` → 理由。</summary>
        private static readonly Dictionary<string, string> Exemptions = new()
        {
            { "MSJC010|split|行动",
              "卡文『目标角色**获得或失去**灵体能力』按**两个激活选项**表达（秘社选项窗天然二选一，"
              + "与 MSJC010 脚本注释同口径）⇒ 选项数比行动行数多 1，属有意拆分" },
        };

        /// <summary>
        /// 卡文一行能力对应**多个**激活选项的登记表：`UID前缀` → { 行动行下标(0 基): 拆出的选项数 }。
        /// 未登记而数量不符 ⇒ 判据②直接红（防止"漏做一条能力"被静默吞掉）。
        /// </summary>
        private static readonly Dictionary<string, Dictionary<int, int>> SplitRows = new()
        {
            { "MSJC010", new Dictionary<int, int> { { 1, 2 } } },   // 第 2 行『获得或失去灵体』拆 2 个选项
        };

        /// <summary>
        /// 【LC 秘社批1·2026-11-08】**战役模式专用、对战中无法生效**的行动行登记表：
        /// `UID前缀` → { 行动行下标(0 基): 理由 }。
        ///
        /// 为什么要有这张表：洛城（LC）秘社里有一批能力的资源/状态只在**洛城惊变战役**里存在
        /// （威胁进度、名誉点、支线剧情、危机方手牌区、黄昏界域指示物…），官方 FAQ 逐张明写
        /// "在对战中无法生效"。按项目先例（LC029 名誉点）这些能力**明确省略、不补假资源**，
        /// 于是"卡文 2 行、脚本 1 个选项"是**已登记的口径**而不是漏做。
        ///
        /// 纪律：登记必须给**理由**（写清是哪一条战役资源 / 哪句 FAQ），
        /// 且**只能登记"整行"**——不能用它来掩盖"某行做了但做错了"（那由判据②③④逐条抓）。
        /// </summary>
        private static readonly Dictionary<string, Dictionary<int, string>> CampaignOnlyRows = new()
        {
            { "MSLC04", new Dictionary<int, string>
                {
                    { 0, "『威胁进度-1』：官方 FAQ「威胁进度为洛城惊变战役模式专用，故圣公会一行动能力在对战中无法生效」" },
                } },
            { "MSLC03", new Dictionary<int, string>
                {
                    // 下标＝**行动行序号**（`AbilityRows` 的下标，不是整段卡文的行号）：
                    // 本卡卡文的两条行动行是「行动1 支援牌库洗牌」「行动 支付2名誉点或3…」，前者是第 0 条。
                    { 0, "『行动1，横置：将**支援牌库**洗牌』：支援牌库是洛城惊变战役专属牌堆，对战没有该牌堆 ⇒ 无对象可洗" },
                } },
        };

        /// <summary>某张卡的某条行动行是否登记为"战役专用"。</summary>
        private static bool IsCampaignOnly(string prefix, int rowIndex)
            => CampaignOnlyRows.TryGetValue(prefix, out var rows) && rows.ContainsKey(rowIndex);

        /// <summary>条件谓词白名单（与 `JCEffectSelfAuditTests.Predicates` 同源，`EffectEngine.EvaluateCondition` 为准）。</summary>
        /// <summary>
        /// 【MSWM04④·2026-12-01】无横置代价的秘社激活能力白名单（卡文本身就没有"横置"）：
        /// MSWM04④"行动0：从你手中打出一张印刷费用≤X的牌，或令一个…角色现身…"——费用 0、不横置，
        /// 只有"每回合一次"。新增同类能力在此登记并注明卡文出处。
        /// </summary>
        private static readonly HashSet<string> TapCostExemptEffectIds = new()
        {
            "MSWM04_4_FreePlayOrUncover",
            // 【CQ-F05】MSCQ01 水月「行动2：在水月上放置一个卜卦标志」——卡文无横置代价
            "MSCQ01_1_PlaceDivination",
            // 修格斯的快速行动只支付名誉点。
            "MSBQ02_4_NextCommandDiscount",
        };

        /// <summary>条件谓词白名单（与 `JCEffectSelfAuditTests.Predicates` 同源，`EffectEngine.EvaluateCondition` 为准）。</summary>
        private static readonly HashSet<string> Predicates = new()
        {
            "Always", "已横置", "具有先手标志", "先手标志", "HostIsCouncil", "HostIsCharacter",
            "成功封印", "心灵领域忠诚≥2（资产区心心）", "PlayedSorcery", "OpponentHandLe3",
            "WinnerIsSelf", "WinnerInSameArea", "TriggerBySelf", "WinnerIsSelfInSameArea",
            "WinnerIsSelfInSameAreaWithSelfParticipating",
            "DiedAnyCharacter", "DiedAllyCharacter", "WinnerIsSelfWithAllySubCategoryInCombatArea",
            "AreaMarkerAtLeast", "HandAtLeast", "GraveyardAtLeast", "DiedAllySpiritCharacter", "DiedVampireCharacter",
            "DiedWithCounter", "EnemyPowerMarkRemovedThisTurn", "DiscardByEnemy", "DiscardCausedByEnemy", "RenownMajority",
            "SourceAbilityUsedThisTurn", "WinnerIsSelfAndAbilityUsed", "RenownMajorityInSameArea",
            // 【XQ 批H3·2026-11-02】与 `JCEffectSelfAuditTests` 同一份白名单：「位于有本方/敌方势力标志的地区」
            "AreaMarkOwner",
            // 【XQ 批J·2026-11-03】场上/本卡上的标志计数（同 `JCEffectSelfAuditTests`）
            "BoardMarkerAtLeast", "CardMarkerAtLeast",
            // 【LC 秘社批1·2026-11-08】MSLC04②「若其所在地区上没有势力标志」/ MSLC01③「若敌方角色数量大于本方角色」
            "地区无势力标志", "敌方角色多于本方",
            // 【LC 秘社批2·2026-11-08】MSLC03②「若该地区没有本方角色」/ MSLC05 持续「手牌数量比对手多」
            "地区无本方角色", "手牌多于对手",
            // 【WM 秘社批·2026-12-01】MSWM01④「若本方秘社上没有【暴露】」——秘社标志计数/相等
            // （`EffectEngine.EvaluateCondition` 早已登记这两条，本表只是漏登）
            "CouncilMarkEquals", "CouncilMarkAtLeast", "CouncilMarkBelow",
            // 【CQ-F05】MSCQ01 水月「若水月上有卜卦标志」——来源卡上标志数量门槛
            "CardMarkerAtLeast",
        };

        // ==================== 加载与解析 ====================

        private sealed class CouncilCard
        {
            public string File;
            public string Uid;
            public string Prefix;
            public CouncilCardData Data;
            public string Text;                  // 卡文（已剔除 FAQ 段）
            public List<string> Rows = new();    // "行动"能力行
        }

        private static List<CouncilCard> LoadAll()
        {
            var list = new List<CouncilCard>();
            // 【LC 秘社批1·2026-11-08】目录**递归**收集：秘社数据现在分 `JC/` 与 `LC/` 两个子目录，
            // 非递归只扫根目录会让新组织的秘社卡**完全没有结构审计**（判据永远绿＝假绿）。
            var paths = Script.IO.ResourceDirScan.TresRecursive(Dir);
            Assert.IsTrue(paths != null && paths.Count > 0,
                $"无法从秘社卡目录 {Dir} 收集到 .tres（扫空会让本套件永远绿）");
            foreach (var path in paths)
            {
                if (string.IsNullOrEmpty(path) || !path.EndsWith(".tres", StringComparison.Ordinal)) continue;
                var data = ResourceLoader.Load<CouncilCardData>(path);
                if (data == null) continue;
                string text = RulesText(data.CardText);
                list.Add(new CouncilCard
                {
                    File = System.IO.Path.GetFileName(path),   // 只留文件名：UID 一致性判据按"文件名＝UID.tres"
                    Uid = data.UID,
                    Prefix = PrefixOf(data.UID, path),
                    Data = data,
                    Text = text,
                    Rows = AbilityRows(text),
                });
            }
            list.Sort((a, b) => string.CompareOrdinal(a.File, b.File));
            return list;
        }

        /// <summary>剔除 FAQ 段（FAQ 里的解释文字常提到"目标/必须"等词，会造成误报）。</summary>
        private static string RulesText(string cardText)
        {
            if (string.IsNullOrEmpty(cardText)) return "";
            int faq = cardText.IndexOf("FAQ", StringComparison.Ordinal);
            if (faq < 0) faq = cardText.IndexOf("FAQ：", StringComparison.Ordinal);
            return (faq >= 0 ? cardText.Substring(0, faq) : cardText).Trim();
        }

        /// <summary>卡文里的"行动…"行（简繁都认；"持续/触发/初始手牌"不算行动行）。</summary>
        private static List<string> AbilityRows(string text)
        {
            var rows = new List<string>();
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("行动", StringComparison.Ordinal) || line.StartsWith("行動", StringComparison.Ordinal)
                    || line.StartsWith("快速行动", StringComparison.Ordinal) || line.StartsWith("快速行動", StringComparison.Ordinal))
                    rows.Add(line);
            }
            return rows;
        }

        private static string PrefixOf(string uid, string file)
        {
            string s = string.IsNullOrEmpty(uid) ? file : uid;
            int i = s.IndexOf('_');
            return i > 0 ? s.Substring(0, i) : s;
        }

        /// <summary>行动行的费用：取第一个『：』之前的第一个阿拉伯数字（"行动，2，横置" ⇒ 2；"行动3，横置" ⇒ 3）。</summary>
        private static int RowCost(string row)
        {
            int colon = row.IndexOf('：');
            if (colon < 0) colon = row.IndexOf(':');
            string head = colon > 0 ? row.Substring(0, colon) : row;

            // 【LC 秘社批2·2026-11-08】二选一费用「支付2【名誉点】**或**3」（MSLC03）：
            // 卡文里第一个数字是**名誉点**，真正的费用在"或"之后 ⇒ 取后一个，否则会误报"卡文费用 2"。
            var alt = Regex.Match(head, @"支付\s*\d+\s*【名[誉譽][点點]】\s*或\s*(\d+)");
            if (alt.Success) return int.Parse(alt.Groups[1].Value);

            var m = Regex.Match(Regex.Replace(head, @"支付\s*\d+\s*【名[誉譽][点點]】", ""), @"\d+");
            return m.Success ? int.Parse(m.Value) : 0;
        }

        private static int RowRequiredRenown(string row)
        {
            int colon = row.IndexOf('：');
            if (colon < 0) colon = row.IndexOf(':');
            string head = colon > 0 ? row.Substring(0, colon) : row;
            var renown = Regex.Match(head, @"支付\s*(\d+)\s*【名[誉譽][点點]】");
            return renown.Success && !head.Substring(renown.Index + renown.Length).TrimStart().StartsWith("或", StringComparison.Ordinal)
                ? int.Parse(renown.Groups[1].Value) : 0;
        }

        /// <summary>
        /// 行内"玩家要选一个地区"的目标跨度（`目标…地区`）。
        ///
        /// 【LC 秘社批2·2026-11-08】原先只认字面「选择目标地区」。新三张卡暴露出两个必须放宽的点：
        ///  · 地区名可能带修饰词：「选择目标**城市**地区」「…且**位于**目标城市地区」；
        ///  · 句式不限于"选择目标"：「**在**目标地区上生成…」（MSLC05）。
        /// 于是改成"目标…地区"通配，但必须排除两类**不是玩家选地区**的写法：
        ///  ① 跨度里含卡类名词（角色/牌/附属）——MSJC016②「选择目标地区，令你墓地中的
        ///    **目标【死】领域的角色牌**正面进场并置于该地区」里，后半句的目标是**那张牌**，
        ///    整段通配会把"牌"和"地区"一起吞掉，连带把"这是卡目标"也误删（曾把 MSJC016 判成
        ///    "卡文没有目标却声明了 Target"）；
        ///  ② 跨度是「…**所在的**地区」——那是**由目标卡当前位置决定的目的地**，玩家没有第二次选地区
        ///    （MSJC014③「将其移动到目标具有锁定标志的角色或暗藏者所在的地区」）。
        /// 跨度不跨标点（`[^，。；、]`）：MSJC014③ 前半「选择目标本方角色，…」会被逗号截断，不会误配。
        /// </summary>
        private static List<Match> AreaTargetSpans(string row)
        {
            var spans = new List<Match>();
            foreach (Match m in Regex.Matches(row, @"目标[^，。；、]*?地区"))
            {
                string span = m.Value;
                if (span.Contains("角色", StringComparison.Ordinal)) continue;
                if (span.Contains("牌", StringComparison.Ordinal)) continue;
                if (span.Contains("附属", StringComparison.Ordinal)) continue;
                if (span.Contains("所在的", StringComparison.Ordinal)) continue;
                spans.Add(m);
            }
            return spans;
        }

        /// <summary>行动行是否要求"选择目标地区"（选地区通道 `NeedsAreaTarget`）。</summary>
        private static bool RowExpectsArea(string row) => AreaTargetSpans(row).Count > 0;

        /// <summary>
        /// 行动行是否要求"选一张卡/一位玩家"（`Target` 通道）。
        /// 判法：把**地区目标跨度**剔掉后仍出现"目标" ⇒ 这句里另有卡/玩家目标。
        /// 【LC 秘社批1·2026-11-08】补一条形态："**横置一个本方僧侣**"（MSLC04②）——
        /// 卡文用"一个本方<n>角色"表达"由玩家挑一个本方角色"，没有"目标"二字，
        /// 但数据里必须给 `Target`（否则玩家没有可选项）。既有 17 张 JC 秘社卡文里没有这个形态，
        /// 故扩这一条不会改变任何旧判定的结论。
        /// </summary>
        private static bool RowExpectsCard(string row)
        {
            string stripped = row;
            var spans = AreaTargetSpans(row);
            for (int i = spans.Count - 1; i >= 0; i--)   // 从后往前删，避免下标位移
                stripped = stripped.Remove(spans[i].Index, spans[i].Length);
            return stripped.Contains("目标", StringComparison.Ordinal)
               || row.Contains("横置一个本方", StringComparison.Ordinal);
        }

        private static string Exempt(string prefix, string kind, string word)
            => Exemptions.TryGetValue(prefix + "|" + kind + "|" + word, out var reason) ? reason : null;

        /// <summary>把每个激活选项的 EffectData 摊平（`Where`＝"选项N"）。</summary>
        private static IEnumerable<(string Where, EffectData E)> OptionEffects(CouncilCard c)
        {
            for (int i = 0; i < c.Data.ActivationOptions.Count; i++)
            {
                var opt = c.Data.ActivationOptions[i];
                if (opt?.EffectDataList == null) continue;
                foreach (var e in opt.EffectDataList)
                    if (e != null) yield return ($"选项{i + 1}", e);
            }
        }

        /// <summary>
        /// 按 `SplitRows` 展开后的（卡文行，行下标）配对——**战役专用行不参与配对**
        /// （`CampaignOnlyRows` 已登记"这一行不做"，它不该再要求一个激活选项）。
        /// </summary>
        private static List<(string Row, int RowIndex)> ExpandedRows(CouncilCard c)
        {
            var outp = new List<(string, int)>();
            SplitRows.TryGetValue(c.Prefix, out var splits);
            for (int i = 0; i < c.Rows.Count; i++)
            {
                if (IsCampaignOnly(c.Prefix, i)) continue;
                int dup = splits != null && splits.TryGetValue(i, out var n) ? Math.Max(1, n) : 1;
                for (int k = 0; k < dup; k++) outp.Add((c.Rows[i], i));
            }
            return outp;
        }

        private static void AssertNoViolations(List<string> violations, string header)
            => Assert.IsTrue(violations.Count == 0,
                header + "发现 " + violations.Count + " 条违规：\n  " + string.Join("\n  ", violations));

        // ==================== ① 结构卫生 ====================

        /// <summary>
        /// 判据①：每张秘社卡可加载、有激活选项；每个选项恰 1 条 `CouncilActivated` 效果，且
        /// 行动窗口 / 横置代价 / 费用 / EffectId 齐备且唯一；持续类列表不得混入激活时机。
        /// </summary>
        public void TestAudit_秘社包_结构与加载()
        {
            var cards = LoadAll();
            var violations = new List<string>();
            var idOwner = new Dictionary<string, string>();

            if (cards.Count != ExpectedCardCount)
                violations.Add($"应扫到 {ExpectedCardCount} 张秘社卡，实际 {cards.Count} 张（扫少/扫空会让判据永远绿）");

            foreach (var c in cards)
            {
                if (string.IsNullOrEmpty(c.Uid))
                    violations.Add($"{c.File}：UID 为空");
                else if (!c.File.StartsWith(c.Uid + ".", StringComparison.Ordinal))
                    violations.Add($"{c.File}：文件名与 UID『{c.Uid}』不一致（约定 文件名＝UID.tres）");

                // 【2026-11-12 秘社数据批】只建了数据、效果未做的卡（`PendingCards`）：
                // 反向断言"必须零选项"——做上了效果就得把本表条目删掉，否则本表会长期掩盖真实现。
                if (PendingCards.TryGetValue(c.Prefix, out string pendingWhy))
                {
                    int optCount = c.Data.ActivationOptions?.Count ?? 0;
                    if (optCount > 0)
                        violations.Add($"{c.Prefix}：`PendingCards` 里登记为「效果未做」，但已经有 {optCount} 个激活选项"
                            + $"⇒ 效果已实现，请从 `PendingCards` 删除该条（原登记理由：{pendingWhy}）");
                    continue;
                }

                if (c.Data.ActivationOptions == null || c.Data.ActivationOptions.Count == 0)
                {
                    // 【LC 秘社批1·2026-11-08】两种**合法**的"零选项"：
                    //  ① 卡文根本没有"行动N"行（纯持续/触发型，如 MSLC02 加利福尼亚猎团）；
                    //  ② 卡文有行动行但**全部**登记为战役专用（`CampaignOnlyRows`）。
                    // 其余情形仍然红：有行动行却不给选项＝漏做能力。
                    bool noActionRows = c.Rows.Count == 0;
                    bool allCampaignOnly = c.Rows.Count > 0;
                    for (int i = 0; i < c.Rows.Count; i++)
                        if (!IsCampaignOnly(c.Prefix, i)) { allCampaignOnly = false; break; }
                    if (!noActionRows && !allCampaignOnly)
                        violations.Add($"{c.Prefix}：没有任何激活选项，但卡文有 {c.Rows.Count} 条行动行"
                            + "（漏做能力；确为战役专用请登记 `CampaignOnlyRows`）");
                    continue;
                }

                for (int i = 0; i < c.Data.ActivationOptions.Count; i++)
                {
                    var opt = c.Data.ActivationOptions[i];
                    string where = $"{c.Prefix} 选项{i + 1}";
                    if (opt == null) { violations.Add($"{where}：选项为 null"); continue; }
                    if (string.IsNullOrWhiteSpace(opt.OptionName))
                        violations.Add($"{where}：`OptionName` 为空（秘社选项窗会显示空条目）");

                    var effects = opt.EffectDataList ?? new Godot.Collections.Array<EffectData>();
                    var activatedList = new List<EffectData>();
                    foreach (var e in effects)
                        if (e != null && e.Timing == EffectTiming.CouncilActivated) activatedList.Add(e);
                    // 【2026-11-01 放宽·用户口径"获得或失去"】允许**一个选项多条效果**：
                    // 服务端 `CanActivateEffect` 逐条判定、投影 `EnumerateActivationEffects` 逐条下发、
                    // 玩家点哪条就上行哪个 `EffectId`，最终只会入堆叠一条 ⇒ 不存在"扣费/结算语义错乱"。
                    // 但**必须**给出 `ChildLabels`（与效果同序同数）：视图靠它渲染二级二选一窗；
                    // 缺了玩家只看到一条按钮名字、不知道自己在选什么（实测表现就是"按钮灰/点了没反应"）。
                    if (activatedList.Count == 0)
                    {
                        violations.Add($"{where}：没有 `CouncilActivated` 效果（选项存在但没有任何可发动效果）");
                        continue;
                    }
                    if (activatedList.Count > 1
                        && (opt.ChildLabels == null || opt.ChildLabels.Count != activatedList.Count))
                    {
                        violations.Add($"{where}：一个选项含 {activatedList.Count} 条效果，"
                            + $"但 `ChildLabels` 只有 {opt.ChildLabels?.Count ?? 0} 条"
                            + "（必须与 `EffectDataList` 同序同数，供视图渲染二级二选一）");
                    }

                    foreach (var eff in activatedList)
                    {
                        if (!eff.ActivateWindow.Contains("行动", StringComparison.Ordinal))
                            violations.Add($"{where}：`ActivateWindow`＝『{eff.ActivateWindow}』不含『行动』"
                                + "（缺窗口会被门禁判成不可发动）");
                        if (string.IsNullOrEmpty(eff.ActivateCondition) || !eff.ActivateCondition.Contains("横置", StringComparison.Ordinal))
                        {
                            // 【MSWM04④·2026-12-01】豁免：卡文"行动0：…"**没有横置代价**（费用 0、不横置，
                            // 只有"每回合一次"）——逐卡白名单，新增无横置能力的秘社卡在此登记并写明出处。
                            if (!TapCostExemptEffectIds.Contains(eff.EffectId))
                                violations.Add($"{where}：`ActivateCondition`＝『{eff.ActivateCondition}』未声明『横置本角色』"
                                    + "（卡文全部带『横置』，漏写会免掉横置代价）");
                        }
                        if (eff.Cost < 0)
                            violations.Add($"{where}：`Cost`＝{eff.Cost}（费用须为非负数；"
                                + "费用只写在 EffectData.Cost，门禁与扣费都读它）");
                        if (string.IsNullOrEmpty(eff.EffectId))
                            violations.Add($"{where}：`EffectId` 为空（次数上限/日志/快照都按它记账，必须唯一非空）");
                        else if (!eff.EffectId.StartsWith(c.Prefix + "_", StringComparison.Ordinal))
                            violations.Add($"{where}：`EffectId`『{eff.EffectId}』未以『{c.Prefix}_』开头（命名约定）");
                        else if (idOwner.TryGetValue(eff.EffectId, out var owner))
                            violations.Add($"{where}：`EffectId`『{eff.EffectId}』与 {owner} 重复（次数上限会互相干扰）");
                        else idOwner[eff.EffectId] = c.Prefix;

                        if (eff.Actions == null || eff.Actions.Count == 0)
                            violations.Add($"{where}：`Actions` 为空（该能力发动后什么都不做）");
                        if (eff.Target != null && eff.Target.Kind == TargetKind.None && !eff.NeedsAreaTarget)
                            violations.Add($"{where}：`Target` 非 null 但 `Kind = None`"
                                + "（A57 陷阱：默认值是非 null 的 TargetSpec，无目标能力必须**显式** `Target = null`）");
                        if (eff.Forced)
                            violations.Add($"{where}：激活能力标了 `Forced = true`"
                                + "（秘社能力由玩家主动发动，`Forced` 只决定**触发**能否在排序窗被放弃；"
                                + "误标会让发动语义与实际不符）");
                    }
                }

                // 持续 / 开局 / 首回合列表：不得混入激活时机（否则会被当"可发动能力"漏出）
                void CheckList(string name, Godot.Collections.Array<EffectData> list)
                {
                    if (list == null) return;
                    foreach (var e in list)
                    {
                        if (e == null) continue;
                        if (e.Timing == EffectTiming.CouncilActivated)
                            violations.Add($"{c.Prefix} {name}：`EffectId`『{e.EffectId}』用了 `CouncilActivated`"
                                + "（该列表是持续/触发通道，混入激活时机会被当第二条可发动能力）");
                        if (string.IsNullOrEmpty(e.EffectId))
                            violations.Add($"{c.Prefix} {name}：`EffectId` 为空");
                    }
                }
                CheckList("StaticEffectList", c.Data.StaticEffectList);
                CheckList("OpeningEffectList", c.Data.OpeningEffectList);
                CheckList("TurnStartEffectList", c.Data.TurnStartEffectList);
            }

            AssertNoViolations(violations, "秘社结构审计");
        }

        // ==================== ② 行动行 ↔ 选项 ====================

        /// <summary>
        /// 判据②：卡文"行动…"行数（含登记的拆分）＝激活选项数，且逐条费用一致。
        /// 依据：卡文是唯一权威；行数少于选项＝多做了能力，多于选项＝漏做了能力。
        /// </summary>
        public void TestAudit_秘社包_卡文行动行与选项对应()
        {
            var violations = new List<string>();
            foreach (var c in LoadAll())
            {
                if (PendingCards.ContainsKey(c.Prefix)) continue;   // 数据占位卡：效果未做，由 `PendingCards` 登记
                var pairs = ExpandedRows(c);
                var opts = c.Data.ActivationOptions;
                if (opts == null) opts = new Godot.Collections.Array<CouncilActivationOption>();

                if (pairs.Count != opts.Count)
                {
                    if (Exempt(c.Prefix, "split", "行动") == null)
                        violations.Add($"{c.Prefix}：卡文行动行 {c.Rows.Count} 条（扣除战役专用与展开后 {pairs.Count}），"
                            + $"脚本具 {opts.Count} 个激活选项 ⇒ 数量不符"
                            + "（漏做/多做能力；确为『一句话拆多选项』请登记 SplitRows，"
                            + "确为战役专用请登记 CampaignOnlyRows）");
                    continue;
                }

                for (int i = 0; i < pairs.Count; i++)
                {
                    int want = RowCost(pairs[i].Row);
                    var eff = opts[i]?.EffectDataList?.Count > 0 ? opts[i].EffectDataList[0] : null;
                    if (eff == null) continue;
                    if (eff.Cost != want)
                        violations.Add($"{c.Prefix} 选项{i + 1}：卡文费用 {want}，脚本 `Cost = {eff.Cost}`"
                            + $"（卡文行：{Shorten(pairs[i].Row)}）");
                    int requiredRenown = RowRequiredRenown(pairs[i].Row);
                    if (eff.RenownCost != requiredRenown)
                        violations.Add($"{c.Prefix} 选项{i + 1}：卡文必付名誉点 {requiredRenown}，脚本 `RenownCost = {eff.RenownCost}`");
                    bool printedFast = pairs[i].Row.StartsWith("快速", StringComparison.Ordinal);
                    if (printedFast == Script.Manager.ActivateEligibility.NeedsActionWindow(eff.ActivateWindow))
                        violations.Add($"{c.Prefix} 选项{i + 1}：卡文与脚本的行动窗口不一致（{eff.ActivateWindow}）");
                }
            }
            AssertNoViolations(violations, "秘社行动行↔选项审计");
        }

        // ==================== ③ 目标通道 ====================

        /// <summary>
        /// 判据③：卡文写"选择目标地区" ⇒ `NeedsAreaTarget = true`（且未写则不得为 true）；
        /// 卡文写"目标…（角色/玩家/暗藏者/墓中牌）" ⇒ `Target` 非空、Kind 非 None、需要玩家选；
        /// 卡文没写目标 ⇒ 不得留下"需要玩家选目标"的 `Target`（A57 防呆）。
        /// 例外：`NeedsSelection = false` 的 `Target` 是**群体集合声明**（如"所选地区内所有本方角色"），
        /// 不是玩家选卡，允许与"只选了地区"共存（MSJC011②）。
        /// </summary>
        public void TestAudit_秘社包_目标通道与卡文一致()
        {
            var violations = new List<string>();
            foreach (var c in LoadAll())
            {
                var pairs = ExpandedRows(c);
                var opts = c.Data.ActivationOptions ?? new Godot.Collections.Array<CouncilActivationOption>();
                if (pairs.Count != opts.Count) continue;   // 数量不符已由判据②报，这里不重复

                for (int i = 0; i < pairs.Count; i++)
                {
                    var opt = opts[i];
                    var eff = opt?.EffectDataList?.Count > 0 ? opt.EffectDataList[0] : null;
                    if (eff == null) continue;

                    string row = pairs[i].Row;
                    string where = $"{c.Prefix} 选项{i + 1}";
                    bool wantArea = RowExpectsArea(row);
                    bool wantCard = RowExpectsCard(row) && !row.Contains("若其结附的目标是", StringComparison.Ordinal);
                    if (!string.IsNullOrEmpty(eff.TapCharacterCostFilter))
                    {
                        int colon = row.IndexOfAny(new[] { '：', ':' });
                        if (colon < 0 || !row.Substring(0, colon).Contains("横置一个本方", StringComparison.Ordinal))
                            violations.Add($"{where}：卡文的发动代价未要求横置本方角色，却声明了 TapCharacterCostFilter");
                        if (colon >= 0) wantCard = RowExpectsCard(row.Substring(colon + 1));
                    }

                    if (wantArea && !eff.NeedsAreaTarget)
                        violations.Add($"{where}：卡文『选择目标地区』但未声明 `NeedsAreaTarget`（玩家选不了地区）");
                    if (!wantArea && eff.NeedsAreaTarget)
                        violations.Add($"{where}：卡文没有『选择目标地区』却声明了 `NeedsAreaTarget`（多要一次选地区）");

                    if (wantCard)
                    {
                        // 【2026-11-01·批次五】多目标槽（`TargetSlots`）是**合法的卡目标通道**：
                        // 卡文"选择目标本方角色，将其移动到目标具有锁定标志的角色或暗藏者所在的地区"
                        // 要两个独立目标，单 `Target` 表达不了（用户口径：哨兵②两槽都要在入堆叠前取）。
                        bool hasSlots = eff.TargetSlots != null && eff.TargetSlots.Count > 0
                            && eff.TargetSlots[0]?.Spec != null
                            && eff.TargetSlots[0].Spec.Kind != TargetKind.None;
                        if (hasSlots) continue;

                        if (eff.Target == null || eff.Target.Kind == TargetKind.None)
                            violations.Add($"{where}：卡文『目标…』但 `Target` 与 `TargetSlots` 都为空（玩家没有可选项）");
                        else if (!eff.Target.NeedsSelection)
                            violations.Add($"{where}：卡文要求玩家选目标，但 `Target.NeedsSelection = false`");
                    }
                    else if (eff.Target != null && eff.Target.NeedsSelection)
                    {
                        violations.Add($"{where}：卡文没有目标，但 `Target` 仍要求玩家选卡"
                            + $"（A57 陷阱：必须显式 `Target = null`；卡文行：{Shorten(row)}）");
                    }
                }
            }
            AssertNoViolations(violations, "秘社目标通道审计");
        }

        // ==================== ④ 每局一次 ====================

        /// <summary>判据④：卡文"该能力每局游戏只能发动一次" ⇒ `MaxUsesPerGame = 1`；没写则不得误标。</summary>
        public void TestAudit_秘社包_每局一次与卡文一致()
        {
            var violations = new List<string>();
            foreach (var c in LoadAll())
            {
                var pairs = ExpandedRows(c);
                var opts = c.Data.ActivationOptions ?? new Godot.Collections.Array<CouncilActivationOption>();
                if (pairs.Count != opts.Count) continue;

                for (int i = 0; i < pairs.Count; i++)
                {
                    var eff = opts[i]?.EffectDataList?.Count > 0 ? opts[i].EffectDataList[0] : null;
                    if (eff == null) continue;
                    bool once = pairs[i].Row.Contains("每局游戏只能发动一次", StringComparison.Ordinal)
                             || pairs[i].Row.Contains("每局遊戲只能發動一次", StringComparison.Ordinal);
                    if (once && eff.MaxUsesPerGame != 1)
                        violations.Add($"{c.Prefix} 选项{i + 1}：卡文『每局游戏只能发动一次』但 `MaxUsesPerGame = {eff.MaxUsesPerGame}`");
                    if (!once && eff.MaxUsesPerGame != 0)
                        violations.Add($"{c.Prefix} 选项{i + 1}：卡文未写每局一次，却声明 `MaxUsesPerGame = {eff.MaxUsesPerGame}`");
                }
            }
            AssertNoViolations(violations, "秘社每局一次审计");
        }

        // ==================== ⑤ 构筑限制 ====================

        private static CardColor? ColorOf(string name) => name switch
        {
            "棕" => CardColor.Brown,
            "黄" => CardColor.Yellow,
            "白" => CardColor.White,
            "绿" => CardColor.Green,
            "灰" => CardColor.Gray,
            "紫" => CardColor.Purple,
            "蓝" => CardColor.Blue,
            "黑" => CardColor.Black,
            "红" => CardColor.Red,
            "中立" => CardColor.Brown,
            _ => null,
        };

        /// <summary>
        /// 白名单卡文里的派系色列表：`只能包含【A】和【B】派系` / MSLC06 的单派系写法
        /// `只能包含【中立】派系` 都支持（第二捕获组可选）。
        /// </summary>
        private static IEnumerable<string> AllowColorsOf(Match allow)
        {
            if (allow.Groups.Count > 1 && allow.Groups[1].Success) yield return allow.Groups[1].Value;
            if (allow.Groups.Count > 2 && allow.Groups[2].Success) yield return allow.Groups[2].Value;
        }

        /// <summary>
        /// 判据⑤：构筑限制三种句式与 `.tres` 一致：
        ///  · "需包含 N 张或更多【X】派系的牌" ⇒ 数量模式（FilterByColor + RequiredCount）；
        ///  · "只能包含【A】和【B】派系的牌" ⇒ 白名单模式（AllowedColors ⊇ {A,B}，中立＝Brown）；
        ///  · "非【A】且非【中立】…不能超过 N 张" ⇒ 白名单 + `ExceptionMaxCount = N`。
        /// 卡文没有任何"构筑时"字样 ⇒ 不得声明限制（反之亦然）。
        /// </summary>
        public void TestAudit_秘社包_构筑限制与卡文一致()
        {
            var violations = new List<string>();
            foreach (var c in LoadAll())
            {
                // 模型缺语义的构筑句式（MSBQ04 任选一色）：
                // 已登记豁免，其 `.tres` 的 `Restrictions` 为空（构筑界面不提示也不拦截，属已知缺口）。
                if (RestrictionExemptions.ContainsKey(c.Prefix)) continue;

                string text = c.Text;
                var rs = c.Data.Restrictions ?? new Godot.Collections.Array<CouncilRestriction>();
                bool hasText = text.Contains("构筑时", StringComparison.Ordinal);

                if (!hasText)
                {
                    if (rs.Count > 0) violations.Add($"{c.Prefix}：卡文无构筑限制，却声明了 {rs.Count} 条 `Restrictions`");
                    continue;
                }
                if (rs.Count == 0)
                {
                    violations.Add($"{c.Prefix}：卡文有构筑限制，却没有任何 `Restrictions`（构筑界面不会提示/拦截）");
                    continue;
                }
                var r = rs[0];
                if (r == null) { violations.Add($"{c.Prefix}：`Restrictions[0]` 为 null"); continue; }

                var need = Regex.Match(text, @"需包含(\d+)张或更多【([^】]+)】派系的牌");
                var needSubtitle = Regex.Match(text, @"需至少包含(\d+)张副名为([^。\n]+)的牌");
                // 【2026-11-12 秘社数据批】色列表由"两个固定捕获组"改为**通配色名列表**：
                // 新批次出现三种旧正则吃不下的写法，全都指向同一语义（白名单派系集合）：
                //  · 逗号/顿号分隔三色：MSBQ01「【蓝】，【绿】和【中立】」、MSBQ02/03「【灰】、【红】和【中立】」；
                //  · 无分隔连写三色：MSWM01「【蓝】【黄】【中立】」、MSWM02「【灰】【黄】【中立】」；
                //  · 并列用"或"：MSCQ02「【红】或【中立】」（白名单 OR 语义与"和"等价）。
                // 所以只锚定"只能包含 … 派系的牌"这段区间，再把区间内所有【X】都当色名取出来。
                var allowHead = Regex.Match(text, @"只能包含([^。\n]*?)派系的牌");
                var allowColors = new List<string>();
                if (allowHead.Success)
                    foreach (Match cm in Regex.Matches(allowHead.Groups[1].Value, @"【([^】]+)】"))
                        allowColors.Add(cm.Groups[1].Value);
                var cap = Regex.Match(text, @"非【([^】]+)】且非【([^】]+)】派系的牌不能超过(\d+)张");

                if (need.Success)
                {
                    int n = int.Parse(need.Groups[1].Value);
                    var color = ColorOf(need.Groups[2].Value);
                    if (r.UseWhitelist)
                        violations.Add($"{c.Prefix}：卡文是『需包含 N 张』数量要求，脚本却用白名单模式");
                    else
                    {
                        if (!r.FilterByColor) violations.Add($"{c.Prefix}：数量限制未设 `FilterByColor`");
                        if (color != null && r.TargetColor != color.Value)
                            violations.Add($"{c.Prefix}：卡文【{need.Groups[2].Value}】，脚本 `TargetColor = {r.TargetColor}`");
                        if (r.Comparison != CouncilRestriction.ComparisonType.GreaterOrEqual)
                            violations.Add($"{c.Prefix}：卡文『N 张或更多』⇒ 应为 `GreaterOrEqual`，实际 `{r.Comparison}`");
                        if (r.RequiredCount != n)
                            violations.Add($"{c.Prefix}：卡文需 ≥{n} 张，脚本 `RequiredCount = {r.RequiredCount}`");
                    }
                }
                else if (needSubtitle.Success)
                {
                    if (r.UseWhitelist || r.Comparison != CouncilRestriction.ComparisonType.GreaterOrEqual
                        || r.RequiredCount != int.Parse(needSubtitle.Groups[1].Value)
                        || r.RequiredSubtitle != needSubtitle.Groups[2].Value)
                        violations.Add($"{c.Prefix}：副名数量限制与卡文不符");
                }
                else if (allowColors.Count > 0)
                {
                    if (!r.UseWhitelist)
                        violations.Add($"{c.Prefix}：卡文『只能包含…』要求白名单模式，脚本 `UseWhitelist = false`");
                    else
                    {
                        foreach (var g in allowColors)
                        {
                            var col = ColorOf(g);
                            if (col == null) { violations.Add($"{c.Prefix}：无法识别的派系色『{g}』"); continue; }
                            if (r.AllowedColors == null || !r.AllowedColors.Contains(col.Value))
                                violations.Add($"{c.Prefix}：白名单缺少卡文要求的【{g}】（`AllowedColors` 未含 {col}）");
                        }
                        if (text.Contains("以及其他派系", StringComparison.Ordinal)
                            && (r.ExceptionRules == null || r.ExceptionRules.Count == 0))
                            violations.Add($"{c.Prefix}：卡文有『以及其他派系…』例外，但 `ExceptionRules` 为空");
                        if (!cap.Success && r.ExceptionMaxCount != 0)
                            violations.Add($"{c.Prefix}：卡文没有『不能超过 N 张』，却设 `ExceptionMaxCount = {r.ExceptionMaxCount}`");
                    }
                }
                else if (!cap.Success)
                {
                    violations.Add($"{c.Prefix}：卡文构筑句式未识别，本判据无法校验（请扩充正则或登记豁免）");
                }

                if (cap.Success)
                {
                    var color = ColorOf(cap.Groups[1].Value);
                    int n = int.Parse(cap.Groups[3].Value);
                    if (!r.UseWhitelist)
                        violations.Add($"{c.Prefix}：卡文『非X且非中立 ≤N』要求白名单模式，脚本 `UseWhitelist = false`");
                    else
                    {
                        if (color != null && (r.AllowedColors == null || !r.AllowedColors.Contains(color.Value)))
                            violations.Add($"{c.Prefix}：卡文允许【{cap.Groups[1].Value}】，`AllowedColors` 未含 {color}");
                        if (r.AllowedColors == null || !r.AllowedColors.Contains(CardColor.Brown))
                            violations.Add($"{c.Prefix}：卡文『非中立』⇒ 中立（Brown）必须在 `AllowedColors` 里");
                        if (r.ExceptionMaxCount != n)
                            violations.Add($"{c.Prefix}：卡文上限 {n} 张，脚本 `ExceptionMaxCount = {r.ExceptionMaxCount}`");
                    }
                }
            }
            AssertNoViolations(violations, "秘社构筑限制审计");
        }

        // ==================== ⑥ 初始手牌 ====================

        /// <summary>判据⑥：卡文"初始手牌：N" ⇒ `StartingHandSize = N`。</summary>
        public void TestAudit_秘社包_初始手牌与卡文一致()
        {
            var violations = new List<string>();
            foreach (var c in LoadAll())
            {
                // 【2026-11-12 秘社数据批】MSJZ03 末日钟卡面写「不能作为初始秘社牌」⇒ 卡文没有『初始手牌：N』一行，
                // 起手数对它无意义（`StartingHandSize` 保持模型默认值 6，永不生效）。
                if (!c.Data.CanBeInitialCouncil) continue;

                var m = Regex.Match(c.Text, @"初始手牌[：:](\d+)");
                if (!m.Success)
                {
                    violations.Add($"{c.Prefix}：卡文未找到『初始手牌：N』（卡面一定有，缺了说明 CardText 抄漏）");
                    continue;
                }
                int n = int.Parse(m.Groups[1].Value);
                if (c.Data.StartingHandSize != n)
                    violations.Add($"{c.Prefix}：卡文初始手牌 {n}，脚本 `StartingHandSize = {c.Data.StartingHandSize}`"
                        + "（起手数直接影响开局，且双方各按自己秘社取）");
            }
            AssertNoViolations(violations, "秘社初始手牌审计");
        }

        // ==================== ⑦ 持续 / 开局 / 首回合 ====================

        /// <summary>
        /// 判据⑦：非激活通道必须"卡文有依据"，且卡文有依据时脚本不能漏：
        ///  · "持续：你从牌库底抓牌" ⇔ `DrawFromBottom`；
        ///  · "在每局游戏开始时" ⇔ `OpeningEffectList` 非空（且时机是持续通道）；
        ///  · "第一个回合的准备步骤开始时" ⇔ `TurnStartEffectList` 非空（且时机＝`OnTurnStarted`）；
        ///  · "…额外具有…类别" ⇔ 有静态授予，或有在行动结算时登记的本局授予。
        /// </summary>
        public void TestAudit_秘社包_持续与触发效果有卡文依据()
        {
            var violations = new List<string>();
            foreach (var c in LoadAll())
            {
                // 【2026-11-12 秘社数据批】数据占位卡（`PendingCards`）的持续/触发通道尚未实现，
                // 由判据① 的"must 零选项"反向断言守门，这里不重复报。
                if (PendingCards.ContainsKey(c.Prefix)) continue;

                string text = c.Text;
                bool textBottom = text.Contains("从牌库底抓牌", StringComparison.Ordinal);
                if (textBottom != c.Data.DrawFromBottom)
                    violations.Add($"{c.Prefix}：卡文{Flag(textBottom)}『从牌库底抓牌』，脚本 `DrawFromBottom = {c.Data.DrawFromBottom}`");

                bool textOpening = text.Contains("在每局游戏开始时", StringComparison.Ordinal)
                    || text.Contains("在游戏开始时", StringComparison.Ordinal);
                bool hasOpening = c.Data.OpeningEffectList != null && c.Data.OpeningEffectList.Count > 0;
                if (textOpening != hasOpening)
                    violations.Add($"{c.Prefix}：卡文{Flag(textOpening)}『在每局游戏开始时…』，`OpeningEffectList` {(hasOpening ? "非空" : "为空")}");
                if (c.Data.OpeningEffectList != null)
                    foreach (var e in c.Data.OpeningEffectList)
                        if (e != null && e.Timing != EffectTiming.Continuous)
                            violations.Add($"{c.Prefix} 开局效果『{e.EffectId}』：时机应为 `Continuous`（开局一次性执行），"
                                + $"实际 `{e.Timing}`");

                bool textTurnStart = text.Contains("第一个回合的准备步骤开始时", StringComparison.Ordinal);
                bool hasTurnStart = c.Data.TurnStartEffectList != null && c.Data.TurnStartEffectList.Count > 0;
                if (textTurnStart != hasTurnStart)
                    violations.Add($"{c.Prefix}：卡文{Flag(textTurnStart)}『第一个回合的准备步骤开始时…』，"
                        + $"`TurnStartEffectList` {(hasTurnStart ? "非空" : "为空")}");
                if (c.Data.TurnStartEffectList != null)
                    foreach (var e in c.Data.TurnStartEffectList)
                    {
                        if (e == null) continue;
                        if (e.Timing != EffectTiming.OnTurnStarted)
                            violations.Add($"{c.Prefix} 首回合触发『{e.EffectId}』：时机应为 `OnTurnStarted`，实际 `{e.Timing}`");
                        // 模态：卡文写『强制触发』才 `Forced = true`（JC045/JC052/JC056 就是这么栽的）
                        bool forcedText = text.Contains("强制触发", StringComparison.Ordinal);
                        if (forcedText != e.Forced)
                            violations.Add($"{c.Prefix} 首回合触发『{e.EffectId}』：模态不符——"
                                + $"卡文{(forcedText ? "有" : "无")}『强制触发』，脚本 `Forced = {e.Forced}`");
                    }

                // 【LC 秘社批1·2026-11-08】`StaticEffectList` 现在承担**两类**内容，判据必须分开看：
                //  · `CouncilStatic != null` ⇒ 静态授予（卡文『…额外具有…』）；
                //  · `Timing` 为事件时机（`OnAreaWon` 等）且 `Actions` 非空 ⇒ **事件型触发**（卡文『触发：…』），
                //    由 `TriggerRegistry.CollectCouncilEventTriggers` 收集（MSLC02 加利福尼亚猎团）。
                // 旧判据把它们当同一件事，导致"有触发但没写『额外具有』"被误报。
                bool hasStaticGrant = false, hasEventTrigger = false;
                foreach (var e in c.Data.StaticEffectList ?? new Godot.Collections.Array<EffectData>())
                {
                    if (e == null) continue;
                    if (e.CouncilStatic != null) hasStaticGrant = true;
                    else if (e.Actions != null && e.Actions.Count > 0) hasEventTrigger = true;
                }

                bool textStatic = text.Contains("额外具有", StringComparison.Ordinal);
                bool hasActivationGrant = c.Data.ActivationOptions?.Any(option =>
                    option?.EffectDataList?.Any(e => e?.Actions?.Any(
                        action => action?.Verb == ActionVerb.GrantSubCategoryToOwned) == true) == true) == true;
                if (textStatic != (hasStaticGrant || hasActivationGrant))
                    violations.Add($"{c.Prefix}：卡文{Flag(textStatic)}『…额外具有…』，"
                        + $"脚本中的静态或行动授予{Flag(hasStaticGrant || hasActivationGrant)}");

                if (hasEventTrigger && !text.Contains("触发", StringComparison.Ordinal))
                    violations.Add($"{c.Prefix}：`StaticEffectList` 里有事件型触发，但卡文完全没有『触发』字样"
                        + "（可能是把持续/触发张冠李戴了）");
            }
            AssertNoViolations(violations, "秘社持续/触发通道审计");
        }

        private static string Flag(bool b) => b ? "有" : "无";

        // ==================== ⑧ 谓词 / 动词登记 ====================

        /// <summary>
        /// 判据⑧：条件谓词必须在 `EffectEngine.EvaluateCondition` 白名单内；
        /// 动作动词必须在 `EffectEngine.cs` 里出现过（即存在执行分支）。
        /// 依据：未登记谓词会静默恒假（效果永不发生），未实现动词会静默空转。
        /// </summary>
        public void TestAudit_秘社包_谓词与动词已登记()
        {
            var violations = new List<string>();
            string engineSrc = ReadSource("res://Script/Manager/EffectEngine.cs");

            foreach (var c in LoadAll())
            {
                foreach (var (where, e) in OptionEffects(c))
                {
                    void CheckPredicate(string pred, string which)
                    {
                        if (string.IsNullOrEmpty(pred) || pred == "Always") return;
                        if (Predicates.Contains(pred)) return;
                        violations.Add($"{c.Prefix} {where}：{which}『{pred}』未登记到 `EffectEngine.EvaluateCondition`"
                            + "（未登记谓词恒假 ⇒ 效果永不发生；新增谓词请同步白名单）");
                    }
                    CheckPredicate(e.Condition?.Predicate, "条件谓词");
                    CheckPredicate(e.Condition?.BranchPredicate, "分支谓词");

                    if (e.Actions == null) continue;
                    foreach (var a in e.Actions)
                    {
                        if (a == null) continue;
                        string token = "ActionVerb." + a.Verb;
                        if (!engineSrc.Contains(token, StringComparison.Ordinal))
                            violations.Add($"{c.Prefix} {where}：动作 `{a.Verb}` 在 `EffectEngine.cs` 里找不到执行分支"
                                + "（未实现动词会静默空转）");
                    }
                }

                // 非激活通道的动作同样要能执行
                foreach (var list in new[] { c.Data.StaticEffectList, c.Data.OpeningEffectList, c.Data.TurnStartEffectList })
                {
                    if (list == null) continue;
                    foreach (var e in list)
                    {
                        if (e?.Actions == null) continue;
                        foreach (var a in e.Actions)
                        {
                            if (a == null) continue;
                            string token = "ActionVerb." + a.Verb;
                            if (!engineSrc.Contains(token, StringComparison.Ordinal))
                                violations.Add($"{c.Prefix} 效果『{e.EffectId}』：动作 `{a.Verb}` 在 `EffectEngine.cs` 里找不到执行分支");
                        }
                    }
                }
            }

            AssertNoViolations(violations, "秘社谓词/动词登记审计");
        }

        // ==================== ⑨ 独有检索筛选串 ====================

        /// <summary>
        /// 判据⑨：卡文『从你的牌库中寻找一张【X】独有牌』⇒ 该选项必须有 `Search`，
        /// 且筛选串同时含『独有』与『组织:X』。
        /// 依据：筛选串写错组织名/漏写『独有』会**静默检索空**——能力"能发动、但永远找不到牌"，
        /// 现有行为用例只测原语，测不到这层字符串。
        /// </summary>
        public void TestAudit_秘社包_独有检索参数与卡文一致()
        {
            var violations = new List<string>();
            int checkedRows = 0;

            foreach (var c in LoadAll())
            {
                var pairs = ExpandedRows(c);
                var opts = c.Data.ActivationOptions ?? new Godot.Collections.Array<CouncilActivationOption>();
                if (pairs.Count != opts.Count) continue;

                for (int i = 0; i < pairs.Count; i++)
                {
                    var m = Regex.Match(pairs[i].Row, @"寻找一张【([^】]+)】独有牌");
                    if (!m.Success) continue;
                    checkedRows++;
                    string org = m.Groups[1].Value;
                    string where = $"{c.Prefix} 选项{i + 1}";
                    var eff = opts[i]?.EffectDataList?.Count > 0 ? opts[i].EffectDataList[0] : null;

                    EffectAction search = null;
                    if (eff?.Actions != null)
                        foreach (var a in eff.Actions)
                            if (a != null && a.Verb == ActionVerb.Search) search = a;

                    if (search == null)
                    {
                        violations.Add($"{where}：卡文『寻找一张【{org}】独有牌』但没有 `Search` 动作");
                        continue;
                    }
                    string filter = search.Args != null && search.Args.Count > 0 ? search.Args[0] : "";
                    if (!filter.Contains("独有", StringComparison.Ordinal))
                        violations.Add($"{where}：检索筛选串『{filter}』缺『独有』（会检索出非独有牌）");
                    if (!filter.Contains("组织:" + org, StringComparison.Ordinal))
                        violations.Add($"{where}：检索筛选串『{filter}』未限定『组织:{org}』（与卡文【{org}】不符）");
                }
            }

            Assert.IsTrue(checkedRows >= 8,
                $"应至少命中 8 张『独有检索』秘社（实际 {checkedRows}）——判据空转等于没写");
            AssertNoViolations(violations, "秘社独有检索审计");
        }

        private static string ReadSource(string resPath)
        {
            using var fa = FileAccess.Open(resPath, FileAccess.ModeFlags.Read);
            return fa?.GetAsText() ?? "";
        }

        private static string Shorten(string s)
            => string.IsNullOrEmpty(s) ? "" : (s.Length <= 40 ? s : s.Substring(0, 40) + "…");
    }
}
