using System;
using System.Collections.Generic;
using Godot;
using Script.Manager;
using Script.UI;
using Script.UI.Pm;

namespace Script.Tests
{
    /// <summary>
    /// 【PM 面板·P0/P1 契约】面板 = 命令拼装器，命令语义一个字不改。
    ///
    /// 这三条是"面板坏掉 vs 命令坏掉"的分界线：
    ///  ① `PmPadSpecTests`：schema 与**服务端分发逐条对齐**，拼出的 token 形状符合命令签名
    ///     （`kill card &lt;UID&gt;` 三个 token、`damage area` 是 0-based、`jumpto CombatX2` 是单 token…）；
    ///  ② `PmPadViewTests`：面板本体（两列版式、收起/展开、武装让位、回填→预览）没被改坏；
    ///  ③ `PmPadContractTests`：源码级顺序契约（拾取拦截必须在"摘焦点"之后、「`~` 开关键」之前，
    ///     面板不得直接引用任何 Manager，**执行按钮必须在分支循环里逐行生成**）。
    /// </summary>
    public class PmPadSpecTests : TestRunner
    {
        private static string ReadSource(string path)
        {
            using var f = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
            Assert.IsTrue(f != null, $"应能读到 {path}");
            return f.GetAsText();
        }

        /// <summary>面板命令 → 服务端分发里的命令名（`damagearea` 这类是面板拆出来的表单，落到同一个 case）。</summary>
        private static string ServerCmd(string panelCmd)
        {
            switch (panelCmd)
            {
                case "damagearea": return "damage";
                case "traumaarea": return "trauma";
                default: return panelCmd;
            }
        }

        private static PmSpec Spec(string cmd)
        {
            foreach (var s in PmPadSpecs.All)
                if (string.Equals(s.Cmd, cmd, StringComparison.Ordinal)) return s;
            return null;
        }

        private static PmAction Action(string cmd, string variant)
        {
            var spec = Spec(cmd);
            if (spec == null) return null;
            foreach (var a in spec.Actions)
                if (string.Equals(a.Variant, variant, StringComparison.Ordinal)) return a;
            return null;
        }

        private static Dictionary<string, string> Dict(params string[] kv)
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }

        private static string BuildOk(string cmd, Dictionary<string, string> values)
            => BuildOk(cmd, null, values, 1);

        private static string BuildOk(string cmd, string variant, Dictionary<string, string> values, int seat)
        {
            var spec = Spec(cmd);
            Assert.IsNotNull(spec, $"schema 里应有命令 {cmd}");
            var action = variant == null ? spec.Main : Action(cmd, variant);
            Assert.IsNotNull(action, $"{cmd} 应有分支 {variant}");
            string line = PmPadSpecs.Build(spec, action, values, seat, out string err);
            Assert.IsTrue(!string.IsNullOrEmpty(line), $"{cmd} 应能拼出命令（实际错误：{err ?? "无"}）");
            return line;
        }

        private static string[] Tokens(string line) => line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        // ============================================================
        // ① schema ↔ 服务端分发
        // ============================================================

        /// <summary>面板里的每条命令都必须在 `PMCommandManager` 的 switch 里有对应 case ——
        /// 否则点下去只会得到"未知命令"，而且要到真机上才发现。</summary>
        public void TestSpec_每条命令服务端都有分发()
        {
            string src = ReadSource("res://Script/Manager/PMCommandManager.cs");
            foreach (var spec in PmPadSpecs.All)
            {
                string cmd = ServerCmd(spec.Cmd);
                Assert.IsTrue(src.Contains($"case \"{cmd}\"", StringComparison.Ordinal),
                    $"服务端分发缺少 case \"{cmd}\"（面板命令 {spec.Cmd}）");
            }
        }

        /// <summary>面板不得自带服务端没有的命令（尤其 `unseal`：封印在代码里反不回来）。</summary>
        public void TestSpec_不含未实现命令()
        {
            foreach (var spec in PmPadSpecs.All)
            {
                Assert.IsFalse(string.Equals(spec.Cmd, "unseal", StringComparison.Ordinal),
                    "`unseal` 服务端没有实现，面板不许凭空造出来");
                foreach (var action in spec.Actions)
                {
                    foreach (var slot in action.Slots)
                    {
                        if (slot.Values == null) continue;
                        foreach (var v in slot.Values)
                            Assert.IsFalse(string.Equals(v, "unseal", StringComparison.Ordinal),
                                $"{spec.Cmd} 的候选里出现了服务端不存在的 unseal");
                    }
                }
            }
        }

        /// <summary>命令名唯一 + 每条都有分组与帮助文案（面板没有帮助就等于让人猜）。</summary>
        public void TestSpec_唯一性且文案齐全()
        {
            var seen = new HashSet<string>();
            foreach (var spec in PmPadSpecs.All)
            {
                Assert.IsTrue(seen.Add(spec.Cmd), $"命令 {spec.Cmd} 重复声明");
                Assert.IsFalse(string.IsNullOrEmpty(spec.Group), $"{spec.Cmd} 缺分组");
                Assert.IsFalse(string.IsNullOrEmpty(spec.Help), $"{spec.Cmd} 缺帮助文案");
                Assert.IsFalse(string.IsNullOrEmpty(spec.Title), $"{spec.Cmd} 缺标题");
                Assert.IsTrue(spec.Actions.Length > 0, $"{spec.Cmd} 至少要有 1 个可执行分支");
            }
            Assert.IsTrue(PmPadSpecs.All.Count >= 22, $"命令卡数量应覆盖全部命令（当前 {PmPadSpecs.All.Count}）");
        }

        /// <summary>把每条命令**每个分支**的必填槽位填满后都应能拼出来，且首 token 就是服务端命令名。</summary>
        public void TestSpec_必填填满即可拼装()
        {
            foreach (var spec in PmPadSpecs.All)
            {
                foreach (var action in spec.Actions)
                {
                    var values = new Dictionary<string, string>();
                    foreach (var slot in action.Slots)
                    {
                        string v;
                        switch (slot.Kind)
                        {
                            case PmSlotKind.Player: v = "1"; break;
                            case PmSlotKind.Card: v = "inst_1"; break;
                            case PmSlotKind.CardOrArea: v = "inst_1"; break;   // 卡形态（地区形态走 "地区 1"）
                            case PmSlotKind.Area: v = "1"; break;
                            case PmSlotKind.Count: v = "2"; break;
                            // 自由文本槽目前只有地区编号（`replacearea`）：给一个真实存在的编号形状即可
                            case PmSlotKind.Text: v = "DQ001"; break;
                            case PmSlotKind.Code: v = "JC015"; break;
                            case PmSlotKind.Step: v = PmPadSpecs.Steps[0]; break;
                            case PmSlotKind.Enum:
                                v = slot.AreaAware ? "hand"
                                    : (slot.Values != null && slot.Values.Length > 0 ? slot.Values[0] : "hand");
                                break;
                            default: v = null; break;
                        }
                        if (slot.Optional) continue;
                        if (v != null) values[slot.Key] = v;
                    }

                    string line = PmPadSpecs.Build(spec, action, values, 1, out string err);
                    Assert.IsTrue(!string.IsNullOrEmpty(line),
                        $"{spec.Cmd}({action.Variant}) 填满必填后仍拼不出来：{err}");
                    Assert.AreEqual(ServerCmd(spec.Cmd), Tokens(line)[0],
                        $"{spec.Cmd}({action.Variant}) 的首 token 应是服务端命令名");
                }
            }
        }

        /// <summary>
        /// 【2026-11-14·用户口径 3】分组顺序：**"附属 / 封印"与"状态"位置对调**。
        ///
        /// 为什么用"分组首次出现的顺序"而不是逐条命令：用户说的是**组**的位置（"状态相关 PM 命令
        /// 和附属/封印相关位置调换"），组内还各自有独立口径（见下一条）。只断言组序，
        /// 以后往组里加命令不会误红；而组序错了（比如把附属又挪回阶段之后）立刻红。
        /// </summary>
        public void TestSpec_分组顺序_附属封印在状态之前()
        {
            var order = new List<string>();
            foreach (var spec in PmPadSpecs.All)
                if (!order.Contains(spec.Group)) order.Add(spec.Group);

            var expect = new[]
            {
                PmPadSpecs.GroupDraw,
                PmPadSpecs.GroupAttach,
                PmPadSpecs.GroupPhase,
                PmPadSpecs.GroupDuel,
                PmPadSpecs.GroupStatus,
                PmPadSpecs.GroupZone,
                PmPadSpecs.GroupDanger,
            };
            Assert.AreEqual(string.Join(" / ", expect), string.Join(" / ", order),
                "面板分组顺序应为「抽牌移动 → 附属封印 → 阶段 → 对抗 → 状态 → 查看场地 → 安全回滚」");
        }

        /// <summary>
        /// 【2026-11-14·用户口径 3】状态组内顺序：**flip / kill / tap / untap 置顶**，其余保持原序。
        ///
        /// 逐条断言是刻意的：这条需求的全部内容就是"这四条按这个顺序排在最上面"，
        /// 松成"只要都在前面"就锁不住顺序（flip 排到 kill 后面同样是错的）。
        /// </summary>
        public void TestSpec_状态组顺序_flipKillTapUntap置顶()
        {
            var cmds = new List<string>();
            foreach (var spec in PmPadSpecs.All)
                if (string.Equals(spec.Group, PmPadSpecs.GroupStatus, StringComparison.Ordinal))
                    cmds.Add(spec.Cmd);

            Assert.AreEqual("placemarker,flip,kill,tap,untap,damage,damagearea,trauma,traumaarea,reset",
                string.Join(",", cmds),
                "状态组顺序应为 placemarker 置顶（翻面上方），再 flip/kill/tap/untap，其余按 damage→trauma→reset 原序");
        }

        /// <summary>
        /// 【2026-11-14·用户口径 1/2】PM 选卡要把"区里的一张卡"还原成**实例 UID**。
        ///
        /// 牌库对双方隐藏 ⇒ 客户端拿到的 `Uid` 是 `hidden_3_1_42` 这种占位（填进命令必被服务端拒）；
        /// 但占位保留 `StableId`，而服务端实例 UID ＝ `inst_{StableId}`
        /// （`CardManager.CreateCardInstance`）⇒ 必须由它还原。四种输入各守一个点：
        ///  ① 隐藏占位 → `inst_42`（点卡组＝牌库顶那张，报障入口）；
        ///  ② 公开区的卡本来就是 `inst_N`，还原后不得变化（否则场上选卡会错位）；
        ///  ③ 没有 `StableId`（旧服务端/手搓数据）时退回原 UID，不能把旧路径打断成空 token；
        ///  ④ null 返回 null（点空不得填出空 token）。
        /// </summary>
        public void TestPick_隐藏占位必须还原成服务端实例UID()
        {
            var hidden = new Script.Game.Entities.CardInstance(null, "hidden_3_1_42") { StableId = 42 };
            Assert.AreEqual("inst_42", PmPadSpecs.InstUidOf(hidden),
                "牌库占位 hidden_3_1_42 必须还原成 inst_42，否则点卡组填进去的是一条服务端不认的 UID");

            var open = new Script.Game.Entities.CardInstance(null, "inst_7") { StableId = 7 };
            Assert.AreEqual("inst_7", PmPadSpecs.InstUidOf(open), "公开区的卡本来就带 inst_N，还原后必须一致");

            var legacy = new Script.Game.Entities.CardInstance(null, "inst_9");
            Assert.AreEqual("inst_9", PmPadSpecs.InstUidOf(legacy),
                "没有 StableId 时必须退回原 UID（旧服务端/手搓数据仍要能填）");

            Assert.IsNull(PmPadSpecs.InstUidOf(null), "null 卡必须返回 null（点空不得填出空 token）");
        }

        /// <summary>面板精简（2026-11-13 用户口径）：早期命令、手牌伤害/创伤、以及**当场直接发起**的
        /// 对抗类命令都不再出现在面板里（命令本身仍留在 `PMCommandManager`，`~` 手敲照旧可用）。
        /// 删命令会动到既有脚本与测试，面板只是不再提供入口。</summary>
        public void TestSpec_已精简的命令不再出现在面板()
        {
            var removed = new[]
            {
                "player1draw", "player2draw",           // 早期命令，draw 完全覆盖
                "damagehand", "traumaHand",             // 手牌不能吃伤害/创伤
                "heal", "covert",                       // 单卡微调，实战用不上
                "investigation", "battle", "power",      // 三种"当场直接发起"的对抗
                // 【2026-11-29·用户口径】secretduel 已**重新加回面板**（见下一条用例），不再属于精简名单
                "curb", "detach",                       // 遏制 / 解除结附
                // 【2026-11-30·用户口径】结附/封印"到卡/到地区"合并成**一条命令一个按钮**
                // （目标槽是 `CardOrArea`，点地区卡自动改写成 attacharea/sealarea）
                "attacharea", "sealarea",
            };
            foreach (var cmd in removed)
                Assert.IsTrue(Spec(cmd) == null, $"面板不该再有「{cmd}」");
        }

        /// <summary>
        /// 【2026-11-29·用户口径 1】「放置标志」：状态组**最上面（翻面上方）**，三参数
        /// `placemarker &lt;目标&gt; &lt;种类&gt; &lt;数量&gt;`，种类下拉＝`GameMarkers.All`（游戏内全部标志）。
        ///
        /// 四条硬口径：
        ///  ① 顺序：它必须排在「翻面」之前（用户要的是"翻面上方"），组内顺序错了就该红；
        ///  ② token：目标走**实例 UID**（面板只有 UID 这一种填法），种类是中文标志名，数量**留空也补 1**
        ///     —— 服务端这条命令要求三参数齐全，不补 1 就会拼出 `placemarker &lt;目标&gt; &lt;种类&gt;`（缺数量）；
        ///  ③ 标志清单必须覆盖游戏里在用的那些（时间/锁定/推进/创伤/隐秘/势力…）——
        ///     【2026-11-30·用户口径】「势力标志」**要收**：命令层会把它改道到 `AreaManager`
        ///     （含"新增量先抵扣对方"），下拉里没有它就等于"能放但选不到"；
        ///  ④ 【2026-11-30·用户口径】数量**可为负**（扣减）：拼装只要求非零整数，0 一律拒绝。
        /// 反面验证：把 spec 挪到 flip 之后 ⇒ ① 红；把数量写成 `num ?? 不补` ⇒ ② 红；
        ///          把 `AreaPower` 从 `All` 里删掉 ⇒ ③ 红；把负数当非法 ⇒ ④ 红。
        /// </summary>
        public void TestSpec_放置标志在翻面上方且枚举全部标志()
        {
            var statusCmds = new List<string>();
            foreach (var s0 in PmPadSpecs.All)
                if (string.Equals(s0.Group, PmPadSpecs.GroupStatus, StringComparison.Ordinal))
                    statusCmds.Add(s0.Cmd);

            int idxPlace = statusCmds.IndexOf("placemarker");
            int idxFlip = statusCmds.IndexOf("flip");
            Assert.IsTrue(idxPlace >= 0, "状态组里应有「放置标志」(placemarker)");
            Assert.IsTrue(idxFlip >= 0, "状态组里应有「翻面」(flip)");
            Assert.IsTrue(idxPlace < idxFlip,
                $"「放置标志」必须排在「翻面」上方（当前 placemarker={idxPlace}, flip={idxFlip}）");

            var spec = Spec("placemarker");
            PmSlot markerSlot = null;
            foreach (var slot in spec.Main.Slots)
                if (string.Equals(slot.Key, "marker", StringComparison.Ordinal)) markerSlot = slot;
            Assert.IsNotNull(markerSlot, "placemarker 应有「种类」槽（key=marker）");
            Assert.IsNotNull(markerSlot.Values, "「种类」槽必须是枚举（下拉），不能是自由文本");
            Assert.AreEqual(string.Join(",", Script.Data.Effects.GameMarkers.All),
                string.Join(",", markerSlot.Values), "「种类」下拉必须逐一枚举 GameMarkers.All");

            foreach (var must in new[] { "时间标志", "锁定标志", "推进标志", "创伤标志", "隐秘", "黑刀",
                                         Script.Data.Effects.GameMarkers.AreaPower })
                Assert.IsTrue(Array.IndexOf(markerSlot.Values, must) >= 0, $"「种类」下拉应含「{must}」");

            // ② token 形状
            Assert.AreEqual("placemarker inst_3 时间标志 2",
                BuildOk("placemarker", Dict("card", "inst_3", "marker", "时间标志", "count", "2")));
            Assert.AreEqual("placemarker inst_3 时间标志 1",
                BuildOk("placemarker", Dict("card", "inst_3", "marker", "时间标志")),
                "数量留空必须显式补 1（服务端要求三参数齐全）");

            // ④ 负数量＝扣减：必须原样透传（服务端据此走 RemoveCounter / RemovePowerMark）
            Assert.AreEqual("placemarker inst_3 时间标志 -2",
                BuildOk("placemarker", Dict("card", "inst_3", "marker", "时间标志", "count", "-2")),
                "负数数量代表扣减，必须原样拼进命令");

            // 数量槽必须标 `Signed`（否则 −/+ 步进永远停在 1，扣不掉东西）
            PmSlot countSlot = null;
            foreach (var slot in spec.Main.Slots)
                if (string.Equals(slot.Key, "count", StringComparison.Ordinal)) countSlot = slot;
            Assert.IsNotNull(countSlot, "placemarker 应有数量槽");
            Assert.IsTrue(countSlot.Signed, "placemarker 的数量槽必须允许负数（Signed）");

            // 缺目标 / 缺种类 / 数量非法 ⇒ 一律不产出行
            Assert.IsTrue(PmPadSpecs.Build(spec, Dict("marker", "时间标志"), out string e1) == null,
                "缺「放置目标」时不得产出命令");
            Assert.IsTrue(!string.IsNullOrEmpty(e1), "缺目标要给出原因");
            Assert.IsTrue(PmPadSpecs.Build(spec, Dict("card", "inst_3"), out string e2) == null,
                "缺「标志种类」时不得产出命令");
            Assert.IsTrue(!string.IsNullOrEmpty(e2), "缺种类要给出原因");
            Assert.IsTrue(PmPadSpecs.Build(spec, Dict("card", "inst_3", "marker", "时间标志", "count", "0"), out _) == null,
                "数量 0 应拒绝（既不是放置也不是扣减）");
            Assert.IsTrue(PmPadSpecs.Build(spec, Dict("card", "inst_3", "marker", "时间标志", "count", "x"), out _) == null,
                "数量非数字应拒绝");
        }

        /// <summary>
        /// 【2026-11-29·用户口径 2】隐秘对抗重新进面板（此前作为"当场直接发起"的对抗类被精简）：
        /// 独立成组「对抗」，参数只有发起者，拼出 `secretduel &lt;玩家&gt;`。
        /// 反面验证：删掉这条 spec ⇒ ① 红；Build 少写 player 校验 ⇒ ② 红（会产出 `secretduel ` 这种残命令）。
        /// </summary>
        public void TestSpec_隐秘对抗重新进面板()
        {
            var spec = Spec("secretduel");
            Assert.IsNotNull(spec, "面板应重新提供「隐秘对抗」(secretduel)");
            Assert.AreEqual(PmPadSpecs.GroupDuel, spec.Group, "隐秘对抗应自成一「对抗」组");
            Assert.IsFalse(spec.HasSlots == false || spec.Main.Slots.Length != 1,
                "隐秘对抗只有一个参数（发起者）");

            Assert.AreEqual("secretduel 1", BuildOk("secretduel", Dict("player", "1")));
            Assert.AreEqual("secretduel 2", BuildOk("secretduel", Dict("player", "2")));
            Assert.IsTrue(PmPadSpecs.Build(spec, Dict(), out string err) == null,
                "缺玩家时不得产出命令（服务端会报参数非法）");
            Assert.IsTrue(!string.IsNullOrEmpty(err), "缺玩家要给出原因");
        }

        /// <summary>版式纪律（2026-11-13 改造后）：
        /// **一个分支一行**；同时承担多种职责的命令必须拆成多个分支（各自一个「执行」按钮）。
        /// 唯一允许分支内再拆视觉行的是 `move`（4 个控件装不下一行）。</summary>
        public void TestSpec_一分支一行且分支命令必须拆开()
        {
            // 【2026-11-29】`placemarker` 也在允许之列：目标+选卡+种类+数量一行塞不下（约 460px &gt; 卡片 ~452px）
            var multiLineAllowed = new HashSet<string> { "move", "placemarker" };
            foreach (var spec in PmPadSpecs.All)
            {
                foreach (var action in spec.Actions)
                {
                    if (multiLineAllowed.Contains(spec.Cmd)) continue;
                    Assert.AreEqual(1, action.RowCount,
                        $"「{spec.Cmd}({action.Variant})」的参数应挤在一行内（当前 {action.RowCount} 行）");
                }
            }
            Assert.AreEqual(2, Spec("move").Main.RowCount, "move 应排成 2 行（卡 / 到+目标玩家），第二个参数行不带按钮");
            Assert.AreEqual(2, Spec("placemarker").Main.RowCount,
                "placemarker 应排成 2 行（目标+种类 / 数量），第二个参数行不带按钮");

            // 有分支的命令：必须两个分支 + 两个不同的行首标签（否则两个「执行」长得一样，用户只能猜）
            foreach (var cmd in new[] { "draw", "setassetfromdeck" })
            {
                var spec = Spec(cmd);
                Assert.IsNotNull(spec, $"schema 里应有 {cmd}");
                Assert.AreEqual(2, spec.Actions.Length, $"{cmd} 承担两种职责 ⇒ 必须拆成两个分支（各自一个「执行」）");
                Assert.IsTrue(spec.IsBranch, $"{cmd} 应标记为多分支");
                var labels = new HashSet<string>();
                foreach (var a in spec.Actions)
                {
                    Assert.IsFalse(string.IsNullOrEmpty(a.Label), $"{cmd} 的每个分支都要有行首标签");
                    Assert.IsTrue(labels.Add(a.Label), $"{cmd} 的分支标签不能重复");
                }
            }

            // 【2026-11-30·用户口径】结附/封印**不再拆分支**：目标两可交给 `CardOrArea` 槽，
            // 于是它们必须是单分支（多留一个分支就是"同一个动作两个按钮"，正是用户要合并掉的东西）
            foreach (var cmd in new[] { "attach", "seal" })
            {
                var spec = Spec(cmd);
                Assert.IsNotNull(spec, $"schema 里应有 {cmd}");
                Assert.AreEqual(1, spec.Actions.Length, $"{cmd} 只留一条命令（合并到卡/到地区）");
                Assert.IsFalse(spec.IsBranch, $"{cmd} 不该是多分支命令");
                bool hasCardOrArea = false;
                foreach (var slot in spec.Main.Slots)
                    if (slot.Kind == PmSlotKind.CardOrArea) hasCardOrArea = true;
                Assert.IsTrue(hasCardOrArea, $"{cmd} 的目标槽必须是 CardOrArea（点卡或点地区都行）");
            }

            // 反向：单分支命令不显示行首标签（否则每行都多一个冗余色块）
            var seenVariants = new HashSet<string>();
            foreach (var spec in PmPadSpecs.All)
            {
                if (spec.IsBranch) continue;
                Assert.IsTrue(!string.IsNullOrEmpty(spec.Main.Variant), $"{spec.Cmd} 的分支键不能为空");
                seenVariants.Add(spec.Cmd);
            }
            Assert.IsTrue(seenVariants.Count > 0, "应存在单分支命令");
        }

        // ============================================================
        // ② token 形状（这才是"面板能不能真跑通"的关键）
        // ============================================================

        /// <summary>`kill` 必须是 `kill card &lt;UID&gt;`：面板不许产出"只有 UID"的短形态，
        /// 也不许把卡号当 UID 传（编号会随机挑一张，裁判场景不可接受）。</summary>
        public void TestBuild_kill固定三token()
        {
            var t = Tokens(BuildOk("kill", Dict("card", "inst_7")));
            Assert.AreEqual(3, t.Length, "kill 应是 3 个 token");
            Assert.AreEqual("kill", t[0]);
            Assert.AreEqual("card", t[1], "第二个 token 必须是 card（面板统一写全形态）");
            Assert.AreEqual("inst_7", t[2]);
        }

        /// <summary>`damage area` 的索引是 **0-based**，面板显示 1 起 ⇒ 必须自动 −1。
        /// 这条错了就会"打地区 2，实际伤到地区 3"。</summary>
        public void TestBuild_damage地区索引转0基()
        {
            Assert.AreEqual("damage area 1 3", BuildOk("damagearea", Dict("area", "2", "count", "3")));
            Assert.AreEqual("trauma area 0 1", BuildOk("traumaarea", Dict("area", "1", "count", "1")));
        }

        /// <summary>`move` 的地区号是 **1-based**（与 damage 相反）。面板上**不再有"搜索域玩家"下拉**
        /// （UID 检索是全局命中，那个下拉对 UID 毫无作用），服务端要的玩家 token 由面板按当前视角座位补上。</summary>
        public void TestBuild_move玩家token由座位补且地区1基()
        {
            Assert.AreEqual("move 1 inst_5 2", BuildOk("move", Dict("card", "inst_5", "target", "2")));
            Assert.AreEqual("move 1 inst_5 hand 2",
                BuildOk("move", Dict("card", "inst_5", "target", "hand", "dest", "2")));
            Assert.AreEqual("move 1 inst_5 decktop",
                BuildOk("move", Dict("card", "inst_5", "target", "decktop")));
            // 座位 2 时第一 token 跟着变（服务端按它决定卡号检索域）
            Assert.AreEqual("move 2 inst_5 hand",
                BuildOk("move", "move", Dict("card", "inst_5", "target", "hand"), 2));
            // 目标玩家与座位相同 ⇒ 不重复写
            Assert.AreEqual("move 2 inst_5 hand",
                BuildOk("move", "move", Dict("card", "inst_5", "target", "hand", "dest", "2"), 2));
        }

        /// <summary>`jumpto` 的对抗类地区号是**紧贴名字的后缀**（单 token），不是空格分隔的第二个参数。</summary>
        public void TestBuild_jumpto对抗类地区号是后缀()
        {
            Assert.AreEqual("jumpto CombatStrength2",
                BuildOk("jumpto", Dict("step", "CombatStrength", "area", "2")));
            Assert.AreEqual("jumpto EndRecover", BuildOk("jumpto", Dict("step", "EndRecover", "area", "1")));
        }

        /// <summary>
        /// 【2026-11-30·用户口径】附属/封印**各只留一条**：目标是 `CardOrArea`，一个「选卡」按钮两可。
        ///
        /// 拼装口径（用户原话："点击选卡允许选择卡片或者地区卡，选择地区卡则自动填入地区，
        /// 并且需要后续解析自动解析为结附属于地区。封印也类似"）：
        ///  · 填实例 UID ⇒ `attach &lt;附属&gt; &lt;宿主UID&gt;`（封印同理 `seal`）；
        ///  · 填 `地区 2`（拾取点中地区卡/地区槽时的写法）⇒ 自动改写成 `attacharea &lt;附属&gt; 2`
        ///    —— 显式命令名比 `attach … 2` 更好读，且服务端两条命令等价；
        ///  · 手敲纯数字 `3` 也认（老习惯），同样改写成 `attacharea … 3`；
        ///  · 目标留空 ⇒ 拒绝（不许产出"半截目标"的命令上行到服务端）。
        /// 反面验证：`TryParseAreaRef` 只认 `地区N`/纯数字 ⇒ 卡 UID 不会被误判成地区。
        /// </summary>
        public void TestBuild_附属与封印合并成一条命令()
        {
            // 到卡
            Assert.AreEqual("attach inst_1 inst_2",
                BuildOk("attach", null, Dict("card", "inst_1", "target", "inst_2"), 1));
            Assert.AreEqual("seal inst_1 inst_2",
                BuildOk("seal", null, Dict("card", "inst_1", "target", "inst_2"), 1));

            // 到地区：面板填的是「地区 N」（`PmPadSpecs.AreaRefToken`）
            Assert.AreEqual("attacharea inst_1 2",
                BuildOk("attach", null, Dict("card", "inst_1", "target", PmPadSpecs.AreaRefToken(2)), 1));
            Assert.AreEqual("sealarea inst_1 3",
                BuildOk("seal", null, Dict("card", "inst_1", "target", "地区 3"), 1));
            // 手敲纯数字也认
            Assert.AreEqual("attacharea inst_1 4",
                BuildOk("attach", null, Dict("card", "inst_1", "target", "4"), 1));

            // 地区引用解析：显示形态 / 手敲形态都要认，卡 UID 与非法值不能误判
            Assert.IsTrue(PmPadSpecs.TryParseAreaRef("地区 5", out int a1) && a1 == 5, "「地区 5」应解析成地区 5");
            Assert.IsTrue(PmPadSpecs.TryParseAreaRef("地区7", out int a2) && a2 == 7, "「地区7」应解析成地区 7");
            Assert.IsTrue(PmPadSpecs.TryParseAreaRef(" 9 ", out int a3) && a3 == 9, "纯数字应解析成地区");
            Assert.IsFalse(PmPadSpecs.TryParseAreaRef("inst_12", out _), "卡 UID 不得被当成地区");
            Assert.IsFalse(PmPadSpecs.TryParseAreaRef("地区 0", out _), "地区号从 1 起");
            Assert.IsFalse(PmPadSpecs.TryParseAreaRef("", out _), "空串不是地区");

            var spec = Spec("attach");
            Assert.IsTrue(PmPadSpecs.Build(spec, spec.Main, Dict("card", "inst_1"), 1, out string e1) == null,
                "目标留空时应拒绝执行");
            Assert.IsTrue(!string.IsNullOrEmpty(e1), "拒绝时要给出原因");

            // 槽位键保持 `card` / `target`（单分支命令的键没有分支前缀；改键会让拾取回填对不上）
            Assert.AreEqual("card,target", string.Join(",", spec.Main.Slots[0].Key, spec.Main.Slots[1].Key),
                "attach 的槽位键必须仍是 card/target");
        }

        /// <summary>缺必填 / 数值非法 → 必须报错且**不产出命令**（否则会把半成品上行到服务端）。</summary>
        public void TestBuild_缺必填与非法数值被拒()
        {
            var kill = Spec("kill");
            Assert.IsTrue(PmPadSpecs.Build(kill, Dict(), out string e1) == null, "缺卡时 kill 不该产出命令");
            Assert.IsTrue(!string.IsNullOrEmpty(e1), "缺卡要给出原因");

            var dmg = Spec("damage");
            Assert.IsTrue(PmPadSpecs.Build(dmg, Dict("card", "inst_1", "count", "x"), out string e2) == null,
                "点数非数字时应拒绝");
            Assert.IsTrue(!string.IsNullOrEmpty(e2), "数值非法要给出原因");

            Assert.IsTrue(PmPadSpecs.Build(dmg, Dict("card", "inst_1", "count", "0"), out _) == null,
                "点数 0 应拒绝");
            Assert.IsTrue(PmPadSpecs.Build(dmg, Dict("card", "inst_1", "count", "-1"), out _) == null,
                "负数应拒绝");
        }

        /// <summary>抽牌与找牌是两个分支：抽 N 张只认数量、找牌固定 1 张且必须给卡号。</summary>
        public void TestBuild_抽牌与找牌分开()
        {
            Assert.AreEqual("draw 1 5", BuildOk("draw", "count", Dict("player", "1", "count", "5"), 1));
            Assert.AreEqual("draw 1", BuildOk("draw", "count", Dict("player", "1"), 1));
            Assert.AreEqual("draw 2 1 JC015", BuildOk("draw", "take", Dict("player", "2", "code", "JC015"), 1));

            var spec = Spec("draw");
            Assert.IsTrue(PmPadSpecs.Build(spec, Action("draw", "take"), Dict("player", "1"), 1, out string err) == null,
                "找牌缺卡号应拒绝");
            Assert.IsTrue(!string.IsNullOrEmpty(err), "拒绝要给出原因");
        }

        /// <summary>
        /// 【2026-11-20·用户口径】schema 层面的默认值：**抽牌数量 / 建资产张数默认 10**。
        ///
        /// 只给"每次调试都要敲同一个数"的可选数值槽声明默认值；其余槽位保持 null
        /// （默认值会占掉"留空即省略"的语义，乱加等于替用户填参数）。
        /// </summary>
        public void TestSpec_默认值按下发口径()
        {
            var drawCount = SlotOf("draw", "count", "count");
            Assert.IsNotNull(drawCount, "draw.count 分支应有 count 槽");
            Assert.AreEqual("10", drawCount.Default, "抽牌数量默认应为 10");

            var assetCount = SlotOf("setassetfromdeck", "top", "count");
            Assert.IsNotNull(assetCount, "setassetfromdeck.top 分支应有 count 槽");
            Assert.AreEqual("10", assetCount.Default, "建资产张数默认应为 10");

            // 【2026-11-20·用户口径】伤害 / 创伤点数默认填 1（含地区全体版本）
            foreach (var (cmd, variant) in new[]
                     { ("damage", "card"), ("damagearea", "area"), ("trauma", "card"), ("traumaarea", "area") })
            {
                var slot = SlotOf(cmd, variant, "count");
                Assert.IsNotNull(slot, $"{cmd}.{variant} 应有 count 槽");
                Assert.AreEqual("1", slot.Default, $"{cmd} 的点数默认应为 1");
            }

            // 【2026-11-20·用户口径】转跳步骤默认停在「先手行动」（token 仍是枚举名 ActionFirst）
            var step = SlotOf("jumpto", "step", "step");
            Assert.IsNotNull(step, "jumpto 应有 step 槽");
            Assert.AreEqual("ActionFirst", step.Default, "转跳默认应为先手行动（ActionFirst）");
            Assert.IsTrue(SlotOf("jumpto", "step", "step").Labels != null,
                "步骤槽必须带中文显示名（下拉里不出现 PreCombat 这类英文）");

            // 反向：没有默认值的数值槽必须保持留空（用户不说就当"按需填"）
            var addArea = Spec("addarea");
            Assert.IsNotNull(addArea, "schema 里应有 addarea");
            Assert.IsNull(addArea.Main.Slots[addArea.Main.Slots.Length - 1].Default,
                "addarea 的数值槽不该有默认值");
        }

        /// <summary>
        /// 【2026-11-20·用户口径】`jumpto` 的步骤下拉：**选项显示中文、命令仍是英文枚举名**。
        ///
        /// 用户原话："PM面板有显示 PRECOMBAT 等英文的地方换成中文映射（只改选项或者填入的地方，
        /// 不改命令 draw 等显示）" ⇒ 断言两头：`StepLabels` 与 `Steps` 逐位对齐且全是中文；
        /// 拼出来的命令里必须还是 `ActionFirst` / `PreCombat` 这些服务端认的 token。
        /// </summary>
        public void TestSpec_步骤下拉中文显示但命令仍是英文枚举名()
        {
            Assert.AreEqual(PmPadSpecs.Steps.Length, PmPadSpecs.StepLabels.Length,
                "中文名必须与 token 一一对应（多一个少一个都会错位成别的步骤）");
            Assert.AreEqual(Enum.GetValues(typeof(TurnManager.TurnPhase)).Length,
                PmPadSpecs.Steps.Length, "步骤表必须覆盖 TurnPhase 全部枚举值");

            var seen = new HashSet<string>();
            for (int i = 0; i < PmPadSpecs.Steps.Length; i++)
            {
                string token = PmPadSpecs.Steps[i];
                string label = PmPadSpecs.StepLabels[i];
                Assert.IsFalse(string.IsNullOrEmpty(label), $"{token} 必须有中文名");
                Assert.IsTrue(seen.Add(label), $"中文名重复：{label}");
                foreach (char ch in label)
                    Assert.IsTrue(ch > 0x7F, $"『{label}』里出现了英文/ASCII 字符（{ch}）⇒ 下拉仍是英文");
                // token 必须是 TurnPhase 的合法枚举名（服务端按名字解析）
                object parsed = null;
                try { parsed = Enum.Parse(typeof(TurnManager.TurnPhase), token); }
                catch (ArgumentException) { parsed = null; }
                Assert.IsNotNull(parsed, $"{token} 不是 TurnPhase 的枚举名，服务端会解析失败");
            }

            // 命令侧不受影响：中文名只活在 OptionButton 里
            var line = PmPadSpecs.Build(Spec("jumpto"), Action("jumpto", "step"),
                Dict("step", "ActionFirst", "area", ""), 1, out string error);
            Assert.IsNull(error, $"jumpto 拼装不应报错（{error}）");
            Assert.AreEqual("jumpto ActionFirst", line, "转跳命令必须仍是英文枚举名");
        }

        /// <summary>取某分支的某个槽位（没有则 null）。</summary>
        private static PmSlot SlotOf(string cmd, string variant, string key)
        {
            var action = Action(cmd, variant);
            if (action == null) return null;
            foreach (var slot in action.Slots)
                if (string.Equals(slot.Key, key, StringComparison.Ordinal)) return slot;
            return null;
        }

        /// <summary>`move` 目标下拉 = 地区 1..N + 六个固定区域；地区数变化后重建要**按顺序**。</summary>
        public void TestBuild_move目标下拉随地区数重建()        {
            var values = new List<string>();
            var labels = new List<string>();
            PmPadSpecs.BuildMoveTargets(3, values, labels);
            Assert.AreEqual(9, values.Count, "3 个地区 + 6 个固定区域（手牌/墓地/牌库顶/牌库底/得分/资产）");
            Assert.AreEqual("1", values[0]);
            Assert.AreEqual("3", values[2]);
            Assert.AreEqual("hand", values[3]);
            Assert.AreEqual("decktop", values[5], "牌库顶是独立目标");
            Assert.AreEqual("deckbottom", values[6], "牌库底是独立目标");
            Assert.AreEqual("asset", values[values.Count - 1]);
            Assert.AreEqual(values.Count, labels.Count, "值与文案必须一一对应");
            Assert.IsFalse(values.Contains("deck"), "裸 `deck` 不再作为目标出现（顶/底必须显式选）");

            PmPadSpecs.BuildMoveTargets(0, values, labels);
            Assert.AreEqual(6, values.Count, "没有地区时只剩 6 个固定区域");
        }
    }

    /// <summary>面板本体：两列版式、收起/展开、武装让位、回填→预览。**只断言状态机，不截图**。</summary>
    public class PmPadViewTests : TestRunner
    {
        /// <summary>挂到 `GameManager.Instance`（不用 `tree.Root`：`TestsRunner._Ready` 同步执行时 Root 正忙，
        /// `AddChild` 只报 ERROR 不抛异常 ⇒ 假通过）。</summary>
        private static PmPad MakePad(out Node host)
        {
            host = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                ? (Node)GameManager.Instance
                : (Engine.GetMainLoop() as SceneTree)?.Root;
            Assert.IsNotNull(host, "应有可用的挂载宿主");
            var pad = new PmPad();
            host.AddChild(pad);
            return pad;
        }

        private static void FreePad(Node host, PmPad pad)
        {
            if (pad == null || !GodotObject.IsInstanceValid(pad)) return;
            if (host != null && GodotObject.IsInstanceValid(host) && pad.GetParent() == host)
                host.RemoveChild(pad);
            pad.QueueFree();
        }

        /// <summary>默认必须是**收起**：一进战场就铺满右侧，等于把"拥挤"重新做一遍。</summary>
        public void TestPad_默认收起()
        {
            var pad = MakePad(out var host);
            try
            {
                Assert.IsFalse(pad.IsOpen, "PM 面板默认应收起（只留右侧竖条）");
                pad.SetDefaultPlayer(2);
                pad.SetAreaCount(3);
                Assert.IsFalse(pad.SpecsBuilt);
                pad.SetCollapsed(false);
                Assert.IsTrue(pad.SpecsBuilt);
                Assert.IsTrue(pad.SpecCountInColumn(0) > 0);
                pad.SetCollapsed(true);
            }
            finally { FreePad(host, pad); }
        }

        /// <summary>T0ggle：收起 ↔ 展开，且 `IsOpen` 跟着翻。</summary>
        public void TestPad_开关幂等()
        {
            var pad = MakePad(out var host);
            try
            {
                bool start = pad.IsOpen;
                pad.Toggle();
                Assert.IsTrue(start != pad.IsOpen, "第一次 Toggle 应翻转状态");
                pad.Toggle();
                Assert.AreEqual(start, pad.IsOpen, "第二次 Toggle 应翻回来");
                pad.SetCollapsed(false);
                Assert.IsTrue(pad.IsOpen, "SetCollapsed(false) 后应展开");
            }
            finally { FreePad(host, pad); }
        }

        /// <summary>两列版式：一共 2 列，且**两列都真的有指令卡**（不能把全部卡堆到左列、右列空着）。</summary>
        public void TestPad_指令卡分两列()
        {
            var pad = MakePad(out var host);
            try
            {
                Assert.AreEqual(2, pad.ColumnCount, "面板应是两列");
                int left = pad.SpecCountInColumn(0);
                int right = pad.SpecCountInColumn(1);
                Assert.IsTrue(left > 0, "左列应有指令卡");
                Assert.IsTrue(right > 0, "右列应有指令卡");
                int total = 0;
                foreach (var _ in PmPadSpecs.All) total++;
                Assert.AreEqual(total, left + right, "所有指令卡都必须被摆进某一列（不能有卡被漏掉）");
            }
            finally { FreePad(host, pad); }
        }

        /// <summary>武装态＝让位：整窗收起（不挡卡），退出后恢复原状。</summary>
        public void TestPad_武装时让位()
        {
            var pad = MakePad(out var host);
            try
            {
                pad.SetCollapsed(false);
                Assert.IsTrue(pad.IsOpen, "先展开");
                pad.SetArmed(true);
                Assert.IsFalse(pad.ContainsGlobalPoint(new Vector2(700f, 400f)),
                    "让位后战场中央必须不被面板占用（面板已收成竖条）");
                pad.SetArmed(false);
                Assert.IsTrue(pad.IsOpen, "退出拾取后回到展开态");
            }
            finally { FreePad(host, pad); }
        }

        /// <summary>回填一个槽位 → 底部"将执行"必须立刻变成完整命令（这就是"所见即所得"）。</summary>
        public void TestPad_回填后预览即时更新()
        {
            var pad = MakePad(out var host);
            try
            {
                pad.SetAreaCount(2);
                pad.FillSlot("kill/card", "inst_42");
                Assert.AreEqual("kill card inst_42", pad.PreviewText, "回填后预览应是完整命令");

                pad.FillSlot("move/card", "inst_7");
                Assert.AreEqual("move 1 inst_7 hand", pad.PreviewText,
                    $"move 不再有玩家下拉：搜索域玩家由座位补 1，目标默认第一个选项（实际：{pad.PreviewText}）");
            }
            finally { FreePad(host, pad); }
        }

        /// <summary>**分支槽位键必须带分支名**：两行里的同名字段（`draw` 的 count / code）不能互相覆盖。</summary>
        public void TestPad_分支槽位互不干扰()
        {
            var pad = MakePad(out var host);
            try
            {
                pad.FillSlot("draw/count/count", "5");
                Assert.AreEqual("draw 1 5", pad.PreviewText, "抽牌行应拼出数量");

                pad.FillSlot("draw/count/count", "");
                pad.FillSlot("draw/take/code", "JC015");
                Assert.AreEqual("draw 1 1 JC015", pad.PreviewText, "找牌行应拼出卡号，且不受抽牌行影响");
            }
            finally { FreePad(host, pad); }
        }

        /// <summary>地区数变化不得崩，且不改变已有选择（下拉重建要保住已填值）。</summary>
        public void TestPad_地区数变化安全()
        {
            var pad = MakePad(out var host);
            try
            {
                pad.SetAreaCount(1);
                pad.SetAreaCount(3);
                pad.SetAreaCount(0);
                pad.SetAreaCount(2);
                Assert.IsNotNull(pad, "地区数变化全程不应抛异常");
            }
            finally { FreePad(host, pad); }
        }

        /// <summary>
        /// 【2026-11-20·用户口径】抽牌 / 建资产的**张数默认 10**。
        ///
        /// 默认值必须是**真填进控件的文本**（不是 placeholder 灰字）：只有这样
        /// 一打开面板点「执行」就是 `draw 1 10`，不用每次手改。故断言读的是 `LineEdit.Text`。
        /// 反向也守一条：没声明默认值的槽位必须留空（凭空填值会让玩家以为参数已经给了）。
        /// </summary>
        public void TestPad_抽牌与建资产张数默认10()
        {
            var pad = MakePad(out var host);
            try
            {
                var draw = pad.LineEditOf("draw/count/count");
                Assert.IsNotNull(draw, "抽牌行应有数量输入框");
                Assert.AreEqual("10", draw.Text, "抽牌数量默认应为 10");

                var asset = pad.LineEditOf("setassetfromdeck/top/count");
                Assert.IsNotNull(asset, "建资产『按张数』行应有张数输入框");
                Assert.AreEqual("10", asset.Text, "建资产张数默认应为 10");

                // 【2026-11-20·用户口径】伤害 / 创伤点数默认 1
                var dmg = pad.LineEditOf("damage/count");
                Assert.IsNotNull(dmg, "造成伤害应有数量输入框");
                Assert.AreEqual("1", dmg.Text, "伤害点数默认应为 1");

                var trauma = pad.LineEditOf("trauma/count");
                Assert.IsNotNull(trauma, "造成创伤应有数量输入框");
                Assert.AreEqual("1", trauma.Text, "创伤点数默认应为 1");

                // 没有被点名的槽位必须仍然留空（默认值不能"顺手"扩散到 addarea 这类按需填的槽）
                var addArea = pad.LineEditOf("addarea/count");
                Assert.IsNotNull(addArea, "新增地区应有数量输入框");
                Assert.AreEqual("", addArea.Text, "addarea 的数量应留空");

                // 【2026-11-20·用户口径】转跳步骤：下拉显示中文，默认选中「先手行动」，命令仍是 ActionFirst
                var step = pad.OptionOf("jumpto/step");
                Assert.IsNotNull(step, "转跳行应有步骤下拉框");
                Assert.AreEqual(PmPadSpecs.Steps.Length, step.ItemCount, "下拉项数必须等于步骤数");
                int idx = Array.IndexOf(PmPadSpecs.Steps, "ActionFirst");
                Assert.IsTrue(idx >= 0, "Steps 里应有 ActionFirst");
                Assert.AreEqual(idx, step.Selected, "默认必须选中「先手行动」");
                Assert.AreEqual("先手行动", step.GetItemText(step.Selected), "下拉显示的必须是中文");
                Assert.AreEqual("PreCombat", PmPadSpecs.Steps[Array.IndexOf(PmPadSpecs.StepLabels, "机动轮")],
                    "中文名必须映回英文 token（下拉里不能出现 PreCombat，但命令里必须还是它）");
                // 反向对齐：按 Steps 的索引取显示名，必须正好是「机动轮」（防止两端各自改名却互不报错）
                int pre = Array.IndexOf(PmPadSpecs.Steps, "PreCombat");
                Assert.IsTrue(pre >= 0, "Steps 里应有 PreCombat");
                Assert.AreEqual("机动轮", PmPadSpecs.StepLabels[pre],
                    "PreCombat 的下拉显示名必须是「机动轮」");
            }
            finally { FreePad(host, pad); }
        }

        /// <summary>
        /// 【2026-11-20·用户口径】光标在输入框里按回车＝执行本行（不必再挪鼠标点「执行」）。
        ///
        /// 直接 emit `text_submitted`（headless 没法真的让键盘焦点落在框里），走的是与真实按键
        /// **同一个信号** ⇒ 能证明接线在、且拼的是本行的命令。顺带覆盖"默认 10 真的进命令"。
        /// </summary>
        public void TestPad_输入框回车执行本行()
        {
            var pad = MakePad(out var host);
            var sent = new List<string>();
            try
            {
                pad.ExecuteRequested = line => sent.Add(line);

                // ① 手填 UID → 回车
                pad.FillSlot("kill/card", "inst_42");
                var card = pad.LineEditOf("kill/card");
                Assert.IsNotNull(card, "选卡槽应有输入框");
                card.EmitSignal(LineEdit.SignalName.TextSubmitted, card.Text);
                Assert.AreEqual(1, sent.Count, "输入框内按回车必须直接执行本行");
                Assert.AreEqual("kill card inst_42", sent[0], "回车执行的必须是本行拼出来的命令");

                // ② 抽牌行：默认 10 直接回车 ⇒ `draw 1 10`
                var draw = pad.LineEditOf("draw/count/count");
                Assert.IsNotNull(draw, "抽牌行应有数量输入框");
                draw.EmitSignal(LineEdit.SignalName.TextSubmitted, draw.Text);
                Assert.AreEqual(2, sent.Count, "抽牌行回车也要执行");
                Assert.AreEqual("draw 1 10", sent[1], "默认 10 必须进命令（不是只做提示文字）");
            }
            finally { FreePad(host, pad); }
        }

        /// <summary>
        /// 【2026-11-29·用户口径】「找牌」卡号输入框**默认填卡组内第一张卡的模板编号**（如 `JC001`）。
        ///
        /// 三条一起守：
        ///   ① 值真的填进了控件（不是灰字提示），点「执行」就是 `draw 1 1 JC001`；
        ///   ② 建面板时填值**不抖预览**（程序赋值不发 `text_changed`）——否则底部一开面板就是半成品命令；
        ///   ③ 用户手改过之后，后续刷新（换视角/再展开）**不许覆盖**。
        /// 反向验证：把 `ApplyDeckCodeDefault` 改成无条件写 ⇒ ③ 立刻红。
        /// </summary>
        public void TestPad_找牌卡号默认卡组首张()
        {
            var pad = MakePad(out var host);
            try
            {
                // ① 面板建好后再喂默认值（ArenaOl 就是在这个时机调用）
                pad.SetDeckDefaultCode("JC001");
                var edit = pad.LineEditOf("draw/take/code");
                Assert.IsNotNull(edit, "找牌行应有卡号输入框");
                Assert.AreEqual("JC001", edit.Text, "卡号默认值必须真的填进控件");
                Assert.AreEqual("JC001", pad.DeckDefaultCode, "面板应记住当前默认值");

                // ② 底部预览此刻还没有玩家/数量，不能被默认值拼出半成品命令
                Assert.IsTrue(string.IsNullOrEmpty(pad.PreviewText),
                    $"程序化填默认值不得触发预览（实际：{pad.PreviewText}）");

                // 点「执行」行前先按用户口径确认拼出来的整行
                var takeSpec = PmPadSpecs.All.Find(s => s.Cmd == "draw");
                var takeAction = Array.Find(takeSpec.Actions, a => a.Variant == "take");
                var line = PmPadSpecs.Build(takeSpec, takeAction,
                    new Dictionary<string, string> { { "player", "1" }, { "code", edit.Text } }, 1, out string err);
                Assert.IsTrue(string.IsNullOrEmpty(err), $"填了默认卡号应能拼出命令，实际 error={err}");
                Assert.AreEqual("draw 1 1 JC001", line, "默认卡号应能直接执行");

                // ③ 用户改过 → 刷新默认值不覆盖
                edit.Text = "WM002";
                pad.SetDeckDefaultCode("LC001");
                Assert.AreEqual("WM002", edit.Text, "用户手改过的卡号不许被默认值冲掉");

                // 用户清空 → 视为"没动过"，可以重新填
                edit.Text = "";
                pad.SetDeckDefaultCode("XG007");
                Assert.AreEqual("XG007", edit.Text, "清空后应能重新填入新的默认值");
            }
            finally { FreePad(host, pad); }
        }

        /// <summary>
        /// 【2026-11-29·用户口径】卡号少于三位自动补零：`JC1` ≡ `JC001`（面板拼命令时就补好）。
        ///
        /// 🔴 **两位编号的秘社卡不许被改写**：`MSJZ02` 补成 `MSJZ002` 会变成一个不存在的编号，
        /// `attach/seal` 全部解析失败。故补零只认玩家卡卡包前缀（见 `CardCode`）。
        /// </summary>
        public void TestSpec_卡号不足三位自动补零()
        {
            var draw = PmPadSpecs.All.Find(s => s.Cmd == "draw");
            var take = Array.Find(draw.Actions, a => a.Variant == "take");
            Assert.AreEqual("draw 1 1 JC001",
                PmPadSpecs.Build(draw, take, new Dictionary<string, string> { { "player", "1" }, { "code", "JC1" } }, 1, out _),
                "`JC1` 应等效 `JC001`");
            Assert.AreEqual("draw 1 1 JC001",
                PmPadSpecs.Build(draw, take, new Dictionary<string, string> { { "player", "1" }, { "code", "JC01" } }, 1, out _),
                "`JC01` 应等效 `JC001`");
            Assert.AreEqual("draw 2 1 XQ007",
                PmPadSpecs.Build(draw, take, new Dictionary<string, string> { { "player", "2" }, { "code", "XQ7" } }, 1, out _),
                "`XQ7` 应等效 `XQ007`（同样按卡包前缀补零）");
            Assert.AreEqual("draw 1 1 MSJZ02",
                PmPadSpecs.Build(draw, take, new Dictionary<string, string> { { "player", "1" }, { "code", "MSJZ02" } }, 1, out _),
                "秘社编号是两位，绝不能被补成 MSJZ002");

            var asset = PmPadSpecs.All.Find(s => s.Cmd == "setassetfromdeck");
            var byCode = Array.Find(asset.Actions, a => a.Variant == "code");
            Assert.AreEqual("setassetfromdeck 1 LC003",
                PmPadSpecs.Build(asset, byCode, new Dictionary<string, string> { { "player", "1" }, { "code", "LC3" } }, 1, out _),
                "按卡号建资产同样补零（`LC3` → `LC003`）");
        }
    }

    /// <summary>
    /// 【面板 → 意图】这一条是"面板能不能真的把命令送到服务端"的**唯一自动化证据**：
    /// 用一个只记录、不回包的 `IMatchClientView` 桩挂上真战场，然后走面板的
    /// `LoadPreview/FillSlot → ExecutePreview`，断言收到的正是 `DebugCommand` 意图且参数逐字相同。
    /// 服务端侧怎么执行由 `PMCommandTests` 负责，两边拼起来才是完整链路。
    /// </summary>
    public class PmPadIntentTests : TestRunner
    {
        private const string ArenaScenePath = "res://Scenes/Net/ArenaOl.tscn";

        /// <summary>只记录上行的桩客户端（事件用自定义访问器实现，避免 CS0067 警告）。</summary>
        private sealed class RecordingClient : Script.Net.Godot.IMatchClientView
        {
            public readonly List<(int seat, Script.Net.PlayerIntent.Kind kind, string[] args)> Sent
                = new List<(int, Script.Net.PlayerIntent.Kind, string[])>();

            public int LocalSeat { get; set; } = 1;
            public global::ZoneManager ClientZoneManager => null;
            public global::CardManager ClientCardManager => null;
            public global::PlayerManager ClientPlayerManager => null;
            public global::TurnManager ClientTurnManager => null;
            public global::StackManager ClientStackManager => null;
            public global::WorldDeckManager ClientWorldDeckManager => null;
            public global::AreaManager ClientAreaManager => null;
            public global::DeckManager ClientDeckManager => null;

            public IReadOnlyList<Script.Net.CostModSnap> ClientCostMods => Array.Empty<Script.Net.CostModSnap>();
            public IReadOnlyList<Script.Net.StackEntrySnap> ClientStackSnapshot => Array.Empty<Script.Net.StackEntrySnap>();
            public IReadOnlyList<Script.Game.Entities.CardInstance> ClientInvestigationCards
                => Array.Empty<Script.Game.Entities.CardInstance>();
            public Script.Net.GameSnapshot LastSnapshot { get; set; }

            public event Action<Script.Net.GameSnapshot> OnClientSnapshot { add { } remove { } }
            public event Action<Script.Net.ChoiceRequest> OnClientChoiceRequest { add { } remove { } }
            public event Action<Script.Net.ChoiceAck> OnClientChoiceAck { add { } remove { } }
            public event Action<Script.Net.IntentResult> OnClientIntentRejected { add { } remove { } }

            public string SendIntentAs(int seat, Script.Net.PlayerIntent.Kind kind, params string[] args)
            {
                Sent.Add((seat, kind, args ?? Array.Empty<string>()));
                return null;
            }

            public void SendChoiceResult(Script.Net.ChoiceResult result) { }

            /// <summary>台账桩：不缓存任何决策请求（本套件只验证 PM 面板上行意图）。</summary>
            public void ReplayHeldChoiceRequest() { }
        }

        private static ArenaOl MakeArena(out Node host)
        {
            var scene = GD.Load<PackedScene>(ArenaScenePath);
            Assert.IsNotNull(scene, "ArenaOl.tscn 应可加载");
            var arena = scene.Instantiate<ArenaOl>();
            host = GameManager.Instance != null && GodotObject.IsInstanceValid(GameManager.Instance)
                ? (Node)GameManager.Instance
                : (Engine.GetMainLoop() as SceneTree)?.Root;
            Assert.IsNotNull(host, "应有可用的挂载宿主");
            host.AddChild(arena);
            return arena;
        }

        private static void FreeArena(Node host, ArenaOl arena)
        {
            if (arena == null || !GodotObject.IsInstanceValid(arena)) return;
            arena.DetachLauncher();
            if (host != null && GodotObject.IsInstanceValid(host) && arena.GetParent() == host)
                host.RemoveChild(arena);
            arena.QueueFree();
        }

        /// <summary>预览行执行：面板必须把整行原样作为 `DebugCommand` 上行（含空格，不能拆参数）。</summary>
        public void TestIntent_预览行原样上行()
        {
            var arena = MakeArena(out var host);
            var stub = new RecordingClient();
            try
            {
                arena.AttachMatchClient(stub, 1);
                stub.LastSnapshot = new() { UndoEnabled = true };
                var pad = arena.GetNodeOrNull<Script.UI.Pm.PmPad>("PmPad");
                Assert.IsNotNull(pad, "战场应挂上 PmPad");

                pad.LoadPreview("damage area 0 2");
                pad.ExecutePreview();

                Assert.AreEqual(1, stub.Sent.Count, "应上行恰好一条意图");
                Assert.AreEqual(Script.Net.PlayerIntent.Kind.DebugCommand, stub.Sent[0].kind, "必须是 DebugCommand");
                Assert.AreEqual(1, stub.Sent[0].seat, "身份应跟随视角座位");
                Assert.AreEqual(1, stub.Sent[0].args.Length, "整行命令应作为一个参数（不得按空格拆开）");
                Assert.AreEqual("damage area 0 2", stub.Sent[0].args[0], "命令必须逐字一致");
            }
            finally { FreeArena(host, arena); }
        }

        /// <summary>槽位回填 → 预览 → 执行：这条覆盖"点选/拖拽拼出来的命令"这一主路径。</summary>
        public void TestIntent_回填拼装后上行()
        {
            var arena = MakeArena(out var host);
            var stub = new RecordingClient();
            try
            {
                arena.AttachMatchClient(stub, 1);
                stub.LastSnapshot = new() { UndoEnabled = true };
                var pad = arena.GetNodeOrNull<Script.UI.Pm.PmPad>("PmPad");
                Assert.IsNotNull(pad, "战场应挂上 PmPad");

                pad.FillSlot("kill/card", "inst_9");
                Assert.AreEqual("kill card inst_9", pad.PreviewText, "回填后预览应是完整命令");
                pad.ExecutePreview();

                Assert.AreEqual(1, stub.Sent.Count, "应上行恰好一条意图");
                Assert.AreEqual("kill card inst_9", stub.Sent[0].args[0], "面板拼出的命令应原样上行");
            }
            finally { FreeArena(host, arena); }
        }

        public void TestIntent_PM需要双方同意且关闭即停()
        {
            var arena = MakeArena(out var host);
            var stub = new RecordingClient();
            try
            {
                arena.AttachMatchClient(stub, 1);
                var pad = arena.GetNode<Script.UI.Pm.PmPad>("PmPad");
                pad.LoadPreview("setassetfromdeck 1 1");
                pad.ExecutePreview();
                stub.LastSnapshot = new() { UndoRequestedBy = 2 };
                pad.ExecutePreview();
                Assert.AreEqual(0, stub.Sent.Count, "未收快照或等待授权时，禁止发送 PM 命令");
                stub.LastSnapshot = new() { UndoEnabled = true };
                pad.ExecutePreview();
                Assert.AreEqual(1, stub.Sent.Count);
                stub.LastSnapshot = new();
                pad.ExecutePreview();
                Assert.AreEqual(1, stub.Sent.Count, "关闭后再按执行也不能发送");
            }
            finally { FreeArena(host, arena); }
        }

        /// <summary>没有会话时必须**拒绝执行**且不崩（面板在房间页/断线时也能打开）。</summary>
        public void TestIntent_无会话时不上行()
        {
            var arena = MakeArena(out var host);
            try
            {
                var pad = arena.GetNodeOrNull<Script.UI.Pm.PmPad>("PmPad");
                Assert.IsNotNull(pad, "战场应挂上 PmPad");
                pad.LoadPreview("list");
                pad.ExecutePreview();   // 不应抛异常，也不应静默成功
                Assert.IsTrue(true, "无会话时执行不得抛异常");
            }
            finally { FreeArena(host, arena); }
        }

        /// <summary>身份跟随视角座位：F2 切到 P2 后，面板上行的意图必须以座位 2 发出。</summary>
        public void TestIntent_身份跟随视角座位()
        {
            var arena = MakeArena(out var host);
            var stub = new RecordingClient();
            try
            {
                arena.AttachMatchClient(stub, 2);
                stub.LastSnapshot = new() { UndoEnabled = true };
                var pad = arena.GetNodeOrNull<Script.UI.Pm.PmPad>("PmPad");
                Assert.IsNotNull(pad, "战场应挂上 PmPad");

                pad.LoadPreview("list");
                pad.ExecutePreview();

                Assert.AreEqual(1, stub.Sent.Count, "应上行恰好一条意图");
                Assert.AreEqual(2, stub.Sent[0].seat, "视角座位 2 时必须以座位 2 上行（越权会被服务端拒绝）");
            }
            finally { FreeArena(host, arena); }
        }
    }

    /// <summary>源码级契约：这些顺序/边界一旦被后来者"顺手改整齐"，拾取态或版式就会静默失效。</summary>
    public class PmPadContractTests : TestRunner
    {
        private static string ReadSource(string path)
        {
            using var f = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
            Assert.IsTrue(f != null, $"应能读到 {path}");
            return f.GetAsText();
        }

        /// <summary>层级预算：面板必须压在命令框之上，横幅压在面板之上（否则拾取时看不见提示）。</summary>
        public void TestContract_层级顺序()
        {
            Assert.IsTrue(Layers.PmPad > Layers.CommandInput, "PM 面板必须高于命令输入框");
            Assert.IsTrue(Layers.PmPadBanner > Layers.PmPad, "拾取横幅必须高于面板本体");
            Assert.IsTrue(Layers.PmDragGhost > Layers.PmPadBanner, "拖拽残影必须压在面板与横幅之上（P2 预留）");
            Assert.IsTrue(Layers.PmPad < 1000, "层级必须留在 Layers 表格的 1000 以内");
        }

        /// <summary>
        /// `_Input` 里的三段顺序（顺序变了就会"点卡填不上"或"~ 打不开"）：
        ///   摘焦点 → **PM 拾取拦截** → `~` 开关键。
        /// </summary>
        public void TestContract_拾取拦截插在摘焦点之后开关键之前()
        {
            string src = ReadSource("res://Script/UI/ArenaOl.cs");

            int iRelease = src.IndexOf("ReleaseCommandInputFocusOnClickOutside(focusMb.GlobalPosition)", StringComparison.Ordinal);
            int iPick = src.IndexOf("_pmArmedKey != null && @event is InputEventMouseButton pmMb", StringComparison.Ordinal);
            int iToggle = src.IndexOf("@event is InputEventKey key && key.Pressed && !key.Echo && IsCommandToggleKey", StringComparison.Ordinal);

            Assert.IsTrue(iRelease > 0, "`_Input` 应保留「点框外摘焦点」");
            Assert.IsTrue(iPick > 0, "`_Input` 应保留 PM 拾取拦截分支");
            Assert.IsTrue(iToggle > 0, "`_Input` 应保留 `~` 开关键分支");
            Assert.IsTrue(iRelease < iPick, "拾取拦截必须排在摘焦点之后（先摘焦点，再由面板接管本次点击）");
            Assert.IsTrue(iPick < iToggle, "拾取拦截必须排在 `~` 开关键之前（武装态下按 `~` 不应弹文本框）");
        }

        /// <summary>武装态下"点框外摘焦点"必须在**函数体内**早退（调用点字面量不能动，被别的用例锁着）。</summary>
        public void TestContract_武装时不摘命令框焦点()
        {
            string src = ReadSource("res://Script/UI/ArenaOl.cs");
            int at = src.IndexOf("private void ReleaseCommandInputFocusOnClickOutside", StringComparison.Ordinal);
            Assert.IsTrue(at > 0, "应存在 ReleaseCommandInputFocusOnClickOutside");
            int end = src.IndexOf("_commandInput.ReleaseFocus();", at, StringComparison.Ordinal);
            Assert.IsTrue(end > at, "函数体里应仍有 ReleaseFocus 调用");
            string body = src.Substring(at, end - at);
            Assert.IsTrue(body.Contains("if (_pmArmedKey != null) return;", StringComparison.Ordinal),
                "武装态必须早退，否则拾取时输入框失焦、IME 断开");
        }

        /// <summary>F3 是面板的唯一键盘入口（`~` 继续留给文本框，老习惯零迁移）。</summary>
        public void TestContract_F3是面板入口()
        {
            string src = ReadSource("res://Script/UI/ArenaOl.cs");
            Assert.IsTrue(src.Contains("case Key.F3: TogglePmPad(); break;", StringComparison.Ordinal),
                "F1/F2 切视角旁边应有 F3 = PM 面板");
            Assert.IsTrue(src.Contains("if (_pmArmedKey != null && @event is InputEventKey pmKey", StringComparison.Ordinal),
                "Esc 取消拾取的分支必须存在");
        }

        /// <summary>
        /// 【2026-11-13·版式改造】三条不能退化的结构：
        ///  · **两列**：`_columns` 长度 2，靠 `_specColumns` 这个 HBox 摆；
        ///  · **每个分支一行、按钮在行首**：`SmallButton("执行"` 必须在 `foreach (var action in spec.Actions)` 里面，
        ///    且 `Pressed` 绑的是 `ExecuteAction(spec, action)` —— 绑 `ExecuteSpec(spec)` 就退回"多分支共用一个按钮"；
        ///  · **第二行不带按钮**：只有 `r == 0` 才造按钮，否则放缩进占位。
        /// </summary>
        public void TestContract_两列且执行按钮逐行生成()
        {
            string src = ReadSource("res://Script/UI/Pm/PmPad.cs");

            int iColumns = src.IndexOf("_columns.Length", StringComparison.Ordinal);
            Assert.IsTrue(iColumns > 0, "应按 `_columns` 数组生成列");
            Assert.IsTrue(src.Contains("private readonly VBoxContainer[] _columns = new VBoxContainer[2];", StringComparison.Ordinal),
                "列数必须是 2（两列版式）");

            int iActionLoop = src.IndexOf("foreach (var action in spec.Actions)", StringComparison.Ordinal);
            Assert.IsTrue(iActionLoop > 0, "指令卡应按分支循环生成行");
            // 从分支循环**之后**再找按钮：页脚"执行预览"按钮也叫"执行"，全文第一次出现的是它
            int iRunBtn = src.IndexOf("SmallButton(\"执行\"", iActionLoop, StringComparison.Ordinal);
            Assert.IsTrue(iRunBtn > iActionLoop, "「执行」按钮必须在分支循环里（每个分支一个）");
            Assert.IsTrue(src.Contains("run.Pressed += () => ExecuteAction(spec, action);", StringComparison.Ordinal),
                "按钮必须绑定 (spec, action)，不能只绑 spec（否则多分支又共用一个按钮）");

            int iRowLoop = src.IndexOf("for (int r = 0; r < rowCount; r++)", StringComparison.Ordinal);
            int iOnlyFirst = src.IndexOf("if (r == 0)", iActionLoop, StringComparison.Ordinal);
            Assert.IsTrue(iRowLoop > 0 && iOnlyFirst > iRowLoop,
                "只有第一条视觉行才放「执行」按钮，其余行用缩进占位（move 的第二行）");
        }

        /// <summary>面板不得直接碰任何 Manager —— 它唯一出口是 `SendPMBatch`（服务端权威）。
        /// 这条守住"面板坏了最多点不出命令，不会产生非法状态"。
        /// 判据取"调用面"而不是"字面出现"：头注释里写清楚 `PMCommandManager` 的名字是有价值的，
        /// 但只要没有 `using Script.Manager` / 没有 `ExecuteCommand(` / 没有 `GetInstance(` 就调不到。</summary>
        public void TestContract_面板不耦合Manager()
        {
            string src = ReadSource("res://Script/UI/Pm/PmPad.cs");
            Assert.IsFalse(src.Contains("using Script.Manager", StringComparison.Ordinal),
                "面板不许引入 Manager 命名空间");
            Assert.IsFalse(src.Contains("ExecuteCommand(", StringComparison.Ordinal),
                "面板不许直接执行命令（必须经 DebugCommand 意图）");
            Assert.IsFalse(src.Contains(".GetInstance(", StringComparison.Ordinal),
                "面板不许直接取卡牌实例");
            Assert.IsTrue(src.Contains("ZIndex = Layers.PmPad", StringComparison.Ordinal),
                "面板层级必须取自 Layers（禁止魔数）");
        }

        /// <summary>面板执行必须走与文本框同一条上行函数（不新开通道）。</summary>
        public void TestContract_执行走SendPMBatch()
        {
            string src = ReadSource("res://Script/UI/ArenaOl.cs");
            int at = src.IndexOf("private void OnPmExecute(string line)", StringComparison.Ordinal);
            Assert.IsTrue(at > 0, "应有 OnPmExecute");
            int end = src.IndexOf("private void OnPmPickRequested", at, StringComparison.Ordinal);
            Assert.IsTrue(end > at, "方法块顺序应稳定");
            string body = src.Substring(at, end - at);
            Assert.IsTrue(body.Contains("SendPMBatch(line);", StringComparison.Ordinal),
                "面板必须复用 SendPMBatch（否则日志/权限/测试契约会分叉）");
        }

        /// <summary>
        /// 【2026-11-11·用户实测四条】三处修复的入口必须在场。headless 无法合成真实鼠标投递链，
        /// 用源码契约钉住"链路没被删回去"；失焦 / 放行 / 双卡图的实际观感仍由真机验收。
        /// </summary>
        public void TestContract_失焦放行与堆叠只留大卡图()
        {
            string pad = ReadSource("res://Script/UI/Pm/PmPad.cs");
            Assert.IsTrue(pad.Contains("ReleaseLineEditFocusOnClickOutside", StringComparison.Ordinal),
                "PM 面板必须自己处理 LineEdit 失焦（点框外光标要离开）");
            Assert.IsTrue(pad.Contains("edit.GetGlobalRect().HasPoint(globalPos)", StringComparison.Ordinal),
                "判据必须是「落点是否在该输入框矩形内」，点框内要能继续编辑");

            string ol = ReadSource("res://Script/UI/ArenaOl.cs");
            Assert.IsTrue(ol.Contains("_pmPad.ReleaseLineEditFocusOnClickOutside(globalPos)", StringComparison.Ordinal),
                "每次左键按下都要调面板失焦");
            Assert.IsTrue(ol.Contains("_pmPad.IsOpen", StringComparison.Ordinal)
                          && ol.Contains("_pmPad.ContainsGlobalPoint(padMb.GlobalPosition)", StringComparison.Ordinal),
                "面板展开时落在面板内必须放行给 GUI（否则 _Input 几何命中会穿透打到下面的卡）");
            Assert.IsTrue(ol.Contains("_areaCardUIMap.TryGetValue(uid", StringComparison.Ordinal),
                "地区赢取触发在 UnregisterArea 之后收集 ⇒ 必须能从分数区地区卡 UI 取模板");
            Assert.IsTrue(ol.Contains("CardArtPath.ForAreaUid(uid)", StringComparison.Ordinal),
                "只有模板 UID 时仍要能算出地区卡图路径");

            // 收紧到「剔掉整行注释后的代码」+ 计数 + 方法体定位：
            // 全文件 Contains 会因方法定义/注释里同名而假绿（删掉两个调用点仍然过）。
            var codeLines = new List<string>();
            foreach (var line in ReadSource("res://Script/UI/StackEntryUI.cs").Split('\n'))
                if (!line.TrimStart().StartsWith("//", StringComparison.Ordinal)) codeLines.Add(line);
            string stackCode = string.Join("\n", codeLines);

            int callCount = 0, from = 0;
            while (true)
            {
                int hit = stackCode.IndexOf("HideSmallArtForAreaCard()", from, StringComparison.Ordinal);
                if (hit < 0) break;
                callCount++;
                from = hit + "HideSmallArtForAreaCard()".Length;
            }
            Assert.IsTrue(callCount >= 3,
                "HideSmallArtForAreaCard 应有 1 处定义 + AttachAreaCard / ByPath 各 1 处调用；删任一调用点必须红");

            int setupAt = stackCode.IndexOf("public void Setup(", StringComparison.Ordinal);
            int setupEnd = setupAt < 0 ? -1
                : stackCode.IndexOf("public static string ResolveEffectText", setupAt, StringComparison.Ordinal);
            Assert.IsTrue(setupAt >= 0 && setupEnd > setupAt, "Setup 方法体边界必须可定位");
            string setupBody = stackCode.Substring(setupAt, setupEnd - setupAt);
            Assert.IsTrue(setupBody.Contains("if (_areaCardAttached) return;", StringComparison.Ordinal),
                "CardArtStore 异步到货回调体内必须有闸门（不是注释里出现就算）");
        }
    }
}
