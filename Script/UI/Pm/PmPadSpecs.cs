using System;
using System.Collections.Generic;

namespace Script.UI.Pm
{
    /// <summary>槽位类型：决定面板用哪种控件、产出什么 token。</summary>
    public enum PmSlotKind
    {
        /// <summary>`1|2`（P1/P2）。</summary>
        Player,
        /// <summary>卡牌引用——面板**一律产出实例 UID**（编号会让 `move/attach/seal` 随机挑一张）。</summary>
        Card,
        /// <summary>地区槽位号（1 起）。</summary>
        Area,
        /// <summary>正整数。</summary>
        Count,
        /// <summary>`TurnManager.TurnPhase` 枚举名。</summary>
        Step,
        /// <summary>固定候选（值即 token）。</summary>
        Enum,
        /// <summary>自由文本（如地区编号 `DQ001`；不校验，交给服务端判定）。</summary>
        Text,
        /// <summary>
        /// **卡号**（`JC015` 这种"编号"文本）。与 <see cref="Card"/> 的区别是**不给「选卡」按钮**：
        /// 卡号槽服务端要的是编号，点场上卡填进来的是 `inst_x`，填了必然被拒（`draw` / `setassetfromdeck`
        /// 的 code 槽就是这种），所以它只能是手填输入框。
        /// </summary>
        Code,
        /// <summary>
        /// 【2026-11-30·用户口径】**卡或地区**：`attach` / `seal` 的目标槽。
        ///
        /// 用户原话：「合并面板内多个附属到目标的命令，只留下一个，点击选卡允许选择卡片或者地区卡，
        /// 选择地区卡则自动填入地区，并且需要后续解析自动解析为结附属于地区。封印也类似」。
        ///
        /// 于是 `attach` / `seal` 各只剩**一条**命令、一个「选卡」按钮，落点两可：
        ///  · 点中一张卡 ⇒ 填实例 UID ⇒ 拼 `attach &lt;附属&gt; &lt;宿主UID&gt;`；
        ///  · 点中地区卡/地区槽 ⇒ 填 `地区 N`（<see cref="PmPadSpecs.AreaRefToken"/>）
        ///    ⇒ 拼 `attacharea &lt;附属&gt; &lt;N&gt;`（封印同理 `sealarea`）。
        /// 手敲 `3` 这种纯数字也认（<see cref="PmPadSpecs.TryParseAreaRef"/>）。
        /// </summary>
        CardOrArea,
    }

    /// <summary>一个槽位的声明（schema 的最小单位）。</summary>
    public sealed class PmSlot
    {
        public readonly string Key;
        public readonly PmSlotKind Kind;
        public readonly string Label;
        public readonly bool Optional;
        /// <summary>Enum 的候选 token（顺序即下拉顺序）。</summary>
        public readonly string[] Values;
        /// <summary>Enum 的显示文案；null = 直接用 Values。</summary>
        public readonly string[] Labels;
        /// <summary>候选值随"当前地区数"变化（`move` 的目标下拉）。</summary>
        public readonly bool AreaAware;
        public readonly string Placeholder;
        /// <summary>
        /// 在**同一分支内**排第几条视觉行（0 起，默认 0）。
        /// **版面纪律**：一个分支就是一行；只有 `move` 因为四个控件挤不下才拆成两行
        /// （第二行不带「执行」按钮，靠缩进对齐）。分支（如 `draw` 的抽牌 / 找牌）不靠 `Row`，
        /// 而是各自成为独立的 <see cref="PmAction"/> —— 它们各有自己的「执行」按钮。
        /// </summary>
        public readonly int Row;

        /// <summary>
        /// 【2026-11-20·用户口径】槽位的**默认值**（null/空 = 不预填）。
        ///
        /// 只给"每次调试都要敲同一个值"的槽位用：
        ///  · `draw` 抽牌数量 / `setassetfromdeck` 张数 ⇒ **10**（跑通一张卡的流程常常要抽一沓牌 / 铺一桌资产）；
        ///  · `damage` / `damagearea` / `trauma` / `traumaarea` 的点数 ⇒ **1**（一次一家一点是常态）；
        ///  · `jumpto` 的步骤 ⇒ **`ActionFirst`（先手行动）**，下拉框按它选默认项（见 `SelectOptionDefault`）。
        ///
        /// 与 <see cref="Placeholder"/> 的区别：placeholder 是**灰字提示**（`LineEdit.Text` 仍为空，
        /// `CollectValues` 读不到）；默认值是**真填进控件**的值，一打开面板就是有效参数。
        /// 故默认值只能放在"留空即省略"的**可选槽**上，否则会把"用户本来就想留空"的语义占掉。
        /// </summary>
        public readonly string Default;

        /// <summary>
        /// 【2026-11-30·用户口径】数量槽**允许负数**（负数＝扣减）。
        ///
        /// 只给 `placemarker` 用：「放 3 个时间标志」与「扣 3 个时间标志」是同一个调试动作的两向，
        /// 拆成两条命令反而要记两个名字。伤害/创伤/张数这类槽仍必须是正整数
        /// （规则上不存在"负数点伤害"），故这是**槽位级**开关而不是全局放宽。
        /// 只影响 `−` / `+` 步进（可跨过 0）；手敲负数在任何数量槽都是自由的，由拼装器逐个判定。
        /// </summary>
        public readonly bool Signed;

        public PmSlot(string key, PmSlotKind kind, string label, bool optional = false,
                      string[] values = null, string[] labels = null, bool areaAware = false,
                      string placeholder = null, int row = 0, string defaultValue = null,
                      bool signed = false)
        {
            Key = key;
            Kind = kind;
            Label = label;
            Optional = optional;
            Values = values;
            Labels = labels;
            AreaAware = areaAware;
            Placeholder = placeholder;
            Row = row < 0 ? 0 : row;
            Default = defaultValue;
            Signed = signed;
        }
    }

    /// <summary>
    /// 【一条命令的一个分支】＝ 面板上的一行：前面一个「执行」按钮，后面跟着它自己的参数。
    ///
    /// 为什么分支要拆成独立 action 而不是"同一张卡里多排一行"：
    ///   `draw` 既承担"抽 N 张"也承担"按编号找 1 张"，两者参数集合**互斥**（数量 vs 卡号）。
    ///   共用一个按钮就必须靠"填了哪个就按哪个走"来猜，一旦用户两个都填了就是歧义；
    ///   拆开以后每行一个按钮，点哪行发哪条，语义由行本身承担。
    /// </summary>
    public sealed class PmAction
    {
        /// <summary>分支键（同一 `Cmd` 内唯一；拼装器按它分派，也是槽位行键的一部分）。</summary>
        public readonly string Variant;
        /// <summary>行首短标签（**只有多分支的命令才显示**，如 `抽牌` / `找牌`）。</summary>
        public readonly string Label;
        public readonly PmSlot[] Slots;
        /// <summary>破坏性分支：按钮描红。</summary>
        public readonly bool Danger;

        public PmAction(string variant, string label, PmSlot[] slots = null, bool danger = false)
        {
            Variant = variant;
            Label = label;
            Slots = slots ?? Array.Empty<PmSlot>();
            Danger = danger;
        }

        /// <summary>该分支占几条视觉行（= 最大 `PmSlot.Row` + 1；无槽位＝1）。</summary>
        public int RowCount
        {
            get
            {
                if (Slots.Length == 0) return 1;
                int max = 0;
                foreach (var s in Slots) if (s.Row > max) max = s.Row;
                return max + 1;
            }
        }
    }

    /// <summary>一条命令 = 一张指令卡；卡里可以有多个分支（每个分支一行 + 一个「执行」）。</summary>
    public sealed class PmSpec
    {
        public readonly string Cmd;
        public readonly string Title;
        public readonly string Group;
        public readonly PmAction[] Actions;
        public readonly string Help;
        /// <summary>整张卡都是破坏性的（`reset` / `snaprestore`）。</summary>
        public readonly bool Danger;

        public PmSpec(string cmd, string group, string title, PmAction[] actions, string help, bool danger = false)
        {
            Cmd = cmd;
            Group = group;
            Title = title;
            Actions = actions != null && actions.Length > 0
                ? actions
                : new[] { new PmAction("run", null) };
            Help = help;
            Danger = danger;
        }

        /// <summary>有多个分支 ⇒ 每行前面要标出这一行干什么（否则两个「执行」长得一样）。</summary>
        public bool IsBranch => Actions.Length > 1;

        public PmAction Main => Actions[0];

        /// <summary>整张卡占几条视觉行（各分支行数之和）。</summary>
        public int RowCount
        {
            get { int n = 0; foreach (var a in Actions) n += a.RowCount; return n; }
        }

        public bool HasSlots
        {
            get { foreach (var a in Actions) if (a.Slots.Length > 0) return true; return false; }
        }
    }

    /// <summary>
    /// 【PM 面板·命令 schema 与拼装器】——`PMCommandManager` 的唯一"客户端镜像"。
    ///
    /// 四条硬纪律（改本文件前先读）：
    ///  1. **不新增命令、不改命令语义**：本类的唯一产出是一行**文本**，交给
    ///     `ArenaOl.SendPMBatch → DebugCommand 意图 → PMCommandManager.TryExecuteCommand`。
    ///     本类不得引用任何 Manager，也不得自己结算任何效果。
    ///  2. **token 顺序以代码为准，不以旧文档为准**：`attach/attacharea/seal/sealarea`
    ///     是**不带玩家参数**的；`damage area` 的索引是 **0-based**，而 `move` 的目标地区号是
    ///     **1-based** ⇒ 面板显示一律 1-based，只在拼串时 -1，把这个坑挡在 UI 之外。
    ///  3. **版面：一个分支一行，一行一个「执行」按钮**。同时承担多种职责的命令（`draw` 抽牌 / 找牌、
    ///     `setassetfromdeck` 按张数 / 按卡号、`attach`/`seal` 到卡 / 到地区）必须拆成多个
    ///     <see cref="PmAction"/>，**不许共用一个按钮**去猜用户的意图。
    ///     唯一允许分支内再拆视觉行的是 `move`（4 个控件装不下一行，第二行不带按钮、缩进对齐）。
    ///  4. **Web 安全**：只用 `StringComparison.Ordinal` / `WebSafeText`，禁 `ToLower*`、无参
    ///     `StartsWith`、`OrdinalIgnoreCase`、`Char.IsDigit`。
    /// </summary>
    public static class PmPadSpecs
    {
        // ==================== 分组（面板列内的小标题） ====================
        public const string GroupDraw = "抽牌 / 移动";
        public const string GroupStatus = "状态（伤害 · 治疗 · 消灭）";
        public const string GroupPhase = "阶段";
        /// <summary>【2026-11-29·用户口径】隐秘对抗重新进面板，单独成组（它既不是"状态"也不是"阶段"）。</summary>
        public const string GroupDuel = "对抗";
        public const string GroupAttach = "附属 / 封印";
        public const string GroupZone = "查看 / 场地";
        public const string GroupDanger = "安全 / 回滚";

        /// <summary>`jumpto` 的步骤名（= `TurnManager.TurnPhase` 枚举名，顺序与枚举一致）。</summary>
        public static readonly string[] Steps =
        {
            "StartReset", "StartPrepare", "StartDraw", "ActionFirst", "ActionSecond", "PreCombat",
            "CombatInvestigation", "CombatStrength", "CombatPower",
            "EndCleanup", "EndRecover", "EndPassTurn", "Mulligan",
        };

        /// <summary>
        /// 【2026-11-20·用户口径】`Steps` 的中文显示名（**与 `Steps` 同序一一对应**）。
        ///
        /// 只作用于**下拉框里看到的那一行字**：命令 token 仍是英文枚举名（服务端
        /// `PMCommandManager` 认的就是 `PreCombat` 这类拼写），底部预览/实际发出的命令也照旧是英文，
        /// 只有"选项"换中文 —— 否则玩家要在 `CombatInvestigation` / `CombatStrength` / `CombatPower`
        /// 三条长英文里分辨步骤，还得先背下来才知道哪个是调查对抗。
        ///
        /// 【2026-11-20·用户口径】`PreCombat` 显示为 **「机动轮」**（引擎内部/日志里叫"对抗前优先权窗口"，
        /// 但玩家在面板上认的名字是机动轮 —— 这个窗口就是打【机动】的时机）。
        /// </summary>
        public static readonly string[] StepLabels =
        {
            "重置步骤", "准备步骤", "抓牌步骤", "先手行动", "后手行动", "机动轮",
            "调查对抗", "战斗对抗", "势力对抗",
            "结束步骤", "恢复步骤", "移交先手", "开局调度",
        };

        private static readonly PmSlot PlayerSlot = new PmSlot("player", PmSlotKind.Player, "玩家", false);
        private static readonly PmSlot CardSlot = new PmSlot("card", PmSlotKind.Card, "卡", false, placeholder: "UID");

        private static List<PmSpec> _all;

        /// <summary>全部指令卡（首次访问时构建；顺序即面板顺序）。</summary>
        public static List<PmSpec> All => _all ?? (_all = BuildAll());

        private static List<PmSpec> BuildAll()
        {
            var list = new List<PmSpec>
            {
                // ---------------- 抽牌 / 移动 ----------------
                // 两种职责 ⇒ 两个分支、两个「执行」：抽 N 张 / 按编号找 1 张
                new PmSpec("draw", GroupDraw, "抽牌 / 找牌",
                    new[]
                    {
                        new PmAction("count", "抽牌", new[]
                        {
                            PlayerSlot,
                            // 【2026-11-20·用户口径】抽牌数量默认填 10：调试时最常一次抽一沓，
                            // 默认 1 等于每回都要上手改一次。留空仍按服务端缺省（1 张）。
                            new PmSlot("count", PmSlotKind.Count, "数量", true,
                                placeholder: "留空=1", defaultValue: "10"),
                        }),
                        new PmAction("take", "找牌", new[]
                        {
                            PlayerSlot,
                            new PmSlot("code", PmSlotKind.Code, "卡号", false, placeholder: "JC015"),
                        }),
                    },
                    "找牌＝按编号定向取 1 张（不算抓牌，空库不判负）；抽牌默认 10 张、清空则 1 张"),

                // 4 个控件装不进一行 ⇒ 唯二允许分支内拆行的一条：第二行不带按钮、缩进对齐
                new PmSpec("move", GroupDraw, "移动（拖拽主入口）",
                    new[]
                    {
                        new PmAction("move", null, new[]
                        {
                            CardSlot,
                            new PmSlot("target", PmSlotKind.Enum, "到", false, areaAware: true, row: 1),
                            new PmSlot("dest", PmSlotKind.Player, "目标玩家", true, row: 1),
                        }),
                    },
                    "实例 UID 才不挑错同名卡；目标玩家只对手牌/牌库/资产有意义"),

                new PmSpec("setassetfromdeck", GroupDraw, "批量建资产",
                    new[]
                    {
                        new PmAction("top", "按张数", new[]
                        {
                            PlayerSlot,
                            // 【2026-11-20·用户口径】建资产张数默认 10（同 `draw`：批量铺场是常态，留空仍＝1 张）
                            new PmSlot("count", PmSlotKind.Count, "张数", true,
                                placeholder: "留空=1", defaultValue: "10"),
                        }),
                        new PmAction("code", "按卡号", new[]
                        {
                            PlayerSlot,
                            new PmSlot("code", PmSlotKind.Code, "卡号", false, placeholder: "JC015"),
                        }),
                    },
                    "卡组顶 N 张进资产区（默认 10、清空则 1）；填卡号则按编号取 1 张"),

                new PmSpec("returnhandtodeck", GroupDraw, "手牌全回卡组底",
                    new[] { new PmAction("run", null, new[] { PlayerSlot }) },
                    "按原顺序放回牌库底，不洗牌"),

                // ---------------- 附属 / 封印 ----------------
                // 【2026-11-14·用户口径】"状态"与"附属 / 封印"两组**位置对调**：结附/封印是整备阶段
                // 最常用的动作，挪到第二组；"状态"顺延到阶段之后。组内顺序见下面状态组那段注释。
                //
                // 【2026-11-30·用户口径】**各只留一条**：原先把"到卡"/"到地区"拆成两条命令、两个分支，
                // 用户点「选卡」时还得先想"这是结附到卡还是结附到地区"。现在目标是**一个槽两可**
                // （`CardOrArea`）：点中卡＝宿主、点中地区卡/地区槽＝结附于地区，拼装时自动改写成
                // `attacharea` / `sealarea`（服务端本来就有这两条显式命令，语义与 `attach <卡> <地区号>` 等价）。
                // ⇒ `attacharea` / `sealarea` 两张指令卡从面板移除（命令层保留，`~` 手敲照旧）。
                new PmSpec("attach", GroupAttach, "结附",
                    new[]
                    {
                        new PmAction("run", null, new[]
                        {
                            new PmSlot("card", PmSlotKind.Card, "附属"),
                            // 槽位键仍是 `target`：单分支命令的键是 `attach/target`，回填/武装都用它
                            new PmSlot("target", PmSlotKind.CardOrArea, "宿主/地区", false,
                                placeholder: "UID / 地区"),
                        }),
                    },
                    "宿主可为场上角色/附属/秘社卡；点地区卡＝结附于地区（自动改写成 attacharea）"),

                new PmSpec("seal", GroupAttach, "封印",
                    new[]
                    {
                        new PmAction("run", null, new[]
                        {
                            new PmSlot("card", PmSlotKind.Card, "封印"),
                            new PmSlot("target", PmSlotKind.CardOrArea, "目标/地区", false,
                                placeholder: "UID / 地区"),
                        }),
                    },
                    "目标可为场上角色/秘社卡；点地区卡＝封印于地区（自动改写成 sealarea）"),

                // ---------------- 阶段 ----------------
                new PmSpec("jumpto", GroupPhase, "跳到步骤",
                    new[]
                    {
                        new PmAction("step", null, new[]
                        {
                            // 【2026-11-20·用户口径】下拉显示中文（`StepLabels`），token 仍是枚举名；
                            // 默认停在「先手行动」（ActionFirst）—— 调试最常见的是"直接跳到本方行动开始"。
                            new PmSlot("step", PmSlotKind.Step, "步骤", false,
                                values: Steps, labels: StepLabels, defaultValue: "ActionFirst"),
                            new PmSlot("area", PmSlotKind.Area, "地区", true),
                        }),
                    },
                    "中间经过的步骤一律不结算；地区只给对抗类步骤"),

                // ---------------- 对抗 ----------------
                // 【2026-11-29·用户口径】隐秘对抗重新进面板（此前作为"当场直接发起"的对抗类被精简掉，
                // 只留手敲命令）。面板给的入口与手敲 `secretduel <玩家>` 完全同一条：参数只有发起者。
                new PmSpec("secretduel", GroupDuel, "发起隐秘对抗",
                    new[]
                    {
                        new PmAction("run", null, new[] { PlayerSlot }),
                    },
                    "双方各展示一张手牌，胜者二选一放【隐秘】/【暴露】；参数只决定日志与窗口归属"),

                // ---------------- 状态 ----------------
                // 【2026-11-14·用户口径】组内顺序：**flip / kill / tap / untap 四条整备动作置顶**，
                // 其余（伤害 / 创伤 / 重置）保持原序排在下方。这四张是"把场上一张卡拨成我要的样子"
                // 的常用组合，排在数字类命令前面才不用每次往下找。
                // 【2026-11-29·用户口径】「放置标志」插在**最上面（翻面上方）**：摆盘时先摆标志，
                // 再看它怎么影响翻面/横置/消灭，顺序与摆盘的思考顺序一致。
                new PmSpec("placemarker", GroupStatus, "放置标志",
                    new[]
                    {
                        // 一行塞不下"目标 + 选卡 + 种类 + 数量"（约 460px &gt; 卡片可用 ~452px）⇒
                        // 与 `move` 同款：第二个参数行走 Row=1，不带按钮、缩进对齐。
                        new PmAction("card", null, new[]
                        {
                            // 槽位键必须叫 `card`（拼装口按它取值），但**标签**用「目标」：
                            // 这条命令的卡槽是"标志放在哪张卡上"，写「卡」会让人以为是"要放哪张标志卡"。
                            new PmSlot("card", PmSlotKind.Card, "目标", false, placeholder: "UID"),
                            new PmSlot("marker", PmSlotKind.Enum, "种类", false,
                                values: Script.Data.Effects.GameMarkers.All),
                            // 【2026-11-30·用户口径】数量可为负＝扣减（Signed 让 −/+ 能跨过 0）
                            new PmSlot("count", PmSlotKind.Count, "数量", true,
                                placeholder: "留空=1", defaultValue: "1", row: 1, signed: true),
                        }),
                    },
                    "数量为负＝扣减；势力标志走地区（自动抵扣对方）、隐秘/暴露走秘社（等量抵消）"),

                new PmSpec("flip", GroupStatus, "翻面",
                    new[] { new PmAction("card", null, new[] { CardSlot }) }, "正反都清空指示物/附属/封印"),
                new PmSpec("kill", GroupStatus, "消灭",
                    new[] { new PmAction("card", null, new[] { CardSlot }, danger: true) },
                    "只对场上卡（争夺区/附属区/封印区）有效"),
                new PmSpec("tap", GroupStatus, "横置",
                    new[] { new PmAction("card", null, new[] { CardSlot }) }, "与支付费用横置同一条路径"),
                new PmSpec("untap", GroupStatus, "解除横置",
                    new[] { new PmAction("card", null, new[] { CardSlot }) }, "解除横置"),

                new PmSpec("damage", GroupStatus, "造成伤害",
                    new[]
                    {
                        // 【2026-11-20·用户口径】伤害/创伤点数默认填 1（一次一家一点是常态，省掉每次手敲）
                        new PmAction("card", null, new[] { CardSlot, new PmSlot("count", PmSlotKind.Count, "点数", defaultValue: "1") }),
                    },
                    "对场上卡造成伤害；手牌不能造成伤害"),

                new PmSpec("damagearea", GroupStatus, "地区全体伤害",
                    new[]
                    {
                        new PmAction("area", null, new[]
                        {
                            new PmSlot("area", PmSlotKind.Area, "地区"),
                            new PmSlot("count", PmSlotKind.Count, "点数", defaultValue: "1"),
                        }),
                    },
                    "面板显示 1 起，命令里自动换成 0 起"),

                new PmSpec("trauma", GroupStatus, "造成创伤",
                    new[]
                    {
                        new PmAction("card", null, new[] { CardSlot, new PmSlot("count", PmSlotKind.Count, "点数", defaultValue: "1") }),
                    },
                    "创伤不折减防御力"),

                new PmSpec("traumaarea", GroupStatus, "地区全体创伤",
                    new[]
                    {
                        new PmAction("area", null, new[]
                        {
                            new PmSlot("area", PmSlotKind.Area, "地区"),
                            new PmSlot("count", PmSlotKind.Count, "点数", defaultValue: "1"),
                        }),
                    },
                    "对地区内全部卡造成创伤"),

                new PmSpec("reset", GroupStatus, "重置所有伤害标记", null,
                    "清空全场伤害/创伤", danger: true),

                // ---------------- 查看 / 场地 ----------------
                new PmSpec("list", GroupZone, "列出全场（看 UID）", null,
                    "输出到日志：手牌/地区/墓地 + 防御·伤害·创伤"),

                new PmSpec("deck", GroupZone, "打印卡组",
                    new[] { new PmAction("player", null, new[] { new PmSlot("player", PmSlotKind.Player, "玩家", true) }) },
                    "索引 0 = 牌库顶"),

                new PmSpec("addarea", GroupZone, "新增地区",
                    new[] { new PmAction("count", null, new[] { new PmSlot("count", PmSlotKind.Count, "数量", true, placeholder: "默认 1") }) },
                    "从世界牌库抽地区卡；世界牌库空则无效", danger: true),

                new PmSpec("replacearea", GroupZone, "更换地区（按编号）",
                    new[]
                    {
                        new PmAction("run", null, new[]
                        {
                            new PmSlot("areaNumber", PmSlotKind.Text, "编号", false, placeholder: "DQ001..DQ029"),
                            new PmSlot("area", PmSlotKind.Area, "地区"),
                        }),
                    },
                    "旧地区回卡组底，卡组里该编号的卡进场；没有 ⇒ 无效", danger: true),

                new PmSpec("help", GroupZone, "帮助", null, "把完整命令帮助打到日志"),

                // ---------------- 安全 / 回滚 ----------------
                new PmSpec("snapmark", GroupDanger, "记录快照标记", null,
                    "把当前整局状态记进内存（危险命令前先点一下）"),
                new PmSpec("snaprestore", GroupDanger, "回滚到快照", null,
                    "回到最后一次 snapmark 的状态", danger: true),
            };

            return list;
        }

        // ==================== 命令拼装 ====================

        /// <summary>便利重载（测试/单测用）：取第一个分支，搜索域玩家固定 P1。</summary>
        public static string Build(PmSpec spec, IReadOnlyDictionary<string, string> values, out string error)
            => Build(spec, spec?.Main, values, 1, out error);

        /// <summary>
        /// 把一个**分支**的槽位值拼成一行命令。
        /// 失败时 `error` 说明缺什么；成功返回可直接交给 `PMCommandManager` 的文本。
        ///
        /// `defaultPlayer` 只被 `move` 用：面板上不再放"搜索域玩家"下拉（那个下拉对 UID 检索毫无作用，
        /// 见 `PMCommandManager.TryResolveCard` —— UID 是全局命中，只有**卡号**才按玩家域过滤），
        /// 但服务端签名要求这个 token，故由面板按当前视角座位补上。
        /// </summary>
        public static string Build(PmSpec spec, PmAction action, IReadOnlyDictionary<string, string> values,
                                   int defaultPlayer, out string error)
        {
            error = null;
            if (spec == null) { error = "内部错误：未指定命令"; return null; }
            if (action == null) action = spec.Main;
            string variant = action?.Variant ?? "run";

            string p = Val(values, "player");
            string card = Val(values, "card");
            string target = Val(values, "target");
            string area = Val(values, "area");
            string num = Val(values, "count");
            string code = Val(values, "code");
            string dest = Val(values, "dest");
            string step = Val(values, "step");
            string areaNumber = Val(values, "areaNumber");

            switch (spec.Cmd)
            {
                // ---- 抽牌（两条分支：抽 N 张 / 按编号找 1 张）----
                case "draw":
                    if (p == null) return Missing("玩家", out error);
                    if (string.Equals(variant, "take", StringComparison.Ordinal))
                    {
                        if (code == null) return Missing("卡号", out error);
                        return $"draw {p} 1 {Script.IO.CardCode.Normalize(code)}";
                    }
                    return num == null ? $"draw {p}" : $"draw {p} {num}";

                case "returnhandtodeck":
                    if (p == null) return Missing("玩家", out error);
                    return $"returnhandtodeck {p}";

                case "setassetfromdeck":
                    if (p == null) return Missing("玩家", out error);
                    if (string.Equals(variant, "code", StringComparison.Ordinal))
                    {
                        if (code == null) return Missing("卡号", out error);
                        // 【2026-11-29·用户口径】同 `draw` 找牌：编号可少于三位，拼命令时补 0（`JC1` → `JC001`）
                        return $"setassetfromdeck {p} {Script.IO.CardCode.Normalize(code)}";
                    }
                    // 服务端 `setassetfromdeck` 至少要 3 个 token（张数不能省）⇒ 留空按 1 张发
                    return num == null ? $"setassetfromdeck {p} 1" : $"setassetfromdeck {p} {num}";

                case "move":
                    if (card == null) return Missing("卡", out error);
                    if (target == null) return Missing("目标区域", out error);
                    {
                        // 牌库顶/底已经是**目标本身**（`decktop` / `deckbottom`）：
                        // 服务端 `ExecuteMove` 里 `deckTarget = target is "deck" or "decktop" or "deckbottom"`、
                        // `toTop = target == "decktop"`，所以不需要额外的 top/bottom token。
                        int seat = defaultPlayer == 2 ? 2 : 1;
                        string line = $"move {seat} {card} {target}";
                        if (dest != null && dest != seat.ToString()) line += " " + dest;
                        return line;
                    }

                // ---- 状态 ----
                case "kill":
                    if (card == null) return Missing("卡", out error);
                    return $"kill card {card}";

                case "damage":
                case "trauma":
                    if (card == null) return Missing("卡", out error);
                    if (!RequirePositive(num, "点数", out error)) return null;
                    return $"{spec.Cmd} card {card} {num}";

                case "damagearea":
                case "traumaarea":
                    if (!RequireArea(area, out int areaNo, out error)) return null;
                    if (!RequirePositive(num, "点数", out error)) return null;
                    {
                        string head = spec.Cmd == "damagearea" ? "damage" : "trauma";
                        return $"{head} area {areaNo - 1} {num}";
                    }

                // 手牌不吃伤害/创伤（规则口径）⇒ `damage hand` / `trauma hand` 两个分支已从面板移除

                case "tap":
                case "untap":
                case "flip":
                    if (card == null) return Missing("卡", out error);
                    return $"{spec.Cmd} {card}";

                // 【2026-11-29·用户口径】放置标志：`placemarker <目标> <种类> [数量]`。
                // 数量留空 ⇒ **显式补 1**（服务端这条命令要求三个参数都在，省掉会变成"数量未知"）。
                // 【2026-11-30·用户口径】数量**可为负**＝扣减 ⇒ 只要求"非零整数"。
                case "placemarker":
                    if (card == null) return Missing("放置目标", out error);
                    {
                        string marker = Val(values, "marker");
                        if (marker == null) return Missing("标志种类", out error);
                        string countTok = num ?? "1";
                        if (!RequireNonZero(countTok, "数量", out error)) return null;
                        return $"placemarker {card} {marker} {countTok}";
                    }

                case "reset":
                case "list":
                case "help":
                case "snapmark":
                case "snaprestore":
                    return spec.Cmd;

                case "deck":
                case "printdeck":
                    return p == null ? spec.Cmd : $"{spec.Cmd} {p}";

                case "addarea":
                    return num == null ? "addarea" : $"addarea {num}";

                case "replacearea":
                    if (areaNumber == null) return Missing("地区编号", out error);
                    if (!RequireArea(area, out int swapSlot, out error)) return null;
                    return $"replacearea {areaNumber} {swapSlot}";

                // ---- 阶段 ----
                case "jumpto":
                    if (step == null) return Missing("步骤", out error);
                    // 对抗类步骤的地区号是**紧贴名字的后缀**（jumpto CombatStrength2），不是独立 token
                    if (area != null && step.Length >= 6 && step.StartsWith("Combat", StringComparison.Ordinal))
                        return $"jumpto {step}{area}";
                    return $"jumpto {step}";

                // ---- 对抗 ----
                case "secretduel":
                    if (p == null) return Missing("玩家", out error);
                    return $"secretduel {p}";

                // ---- 附属 / 封印（单条命令，目标两可：卡 / 地区）----
                // 【2026-11-30·用户口径】目标槽是 `CardOrArea`：
                //  · 填 `地区 N`（或手敲纯数字 `N`）⇒ 结附/封印**于地区**，发 `attacharea` / `sealarea`
                //    （服务端有这两条显式命令，等价于 `attach <卡> <地区号>`，但意图更清楚、日志更好读）；
                //  · 其余一律当实例 UID ⇒ 发 `attach` / `seal`。
                // 这样"同一个按钮点卡或点地区"就不会再靠"用户先选对了哪条命令"来决定语义。
                case "attach":
                case "seal":
                    if (card == null) return Missing("卡", out error);
                    if (target == null) return Missing("宿主 / 地区", out error);
                    if (TryParseAreaRef(target, out int attachArea))
                        return $"{spec.Cmd}area {card} {attachArea}";
                    return $"{spec.Cmd} {card} {target}";
            }

            error = $"内部错误：命令「{spec.Cmd}」没有拼装规则";
            return null;
        }

        // ==================== 内部工具 ====================

        private static string Val(IReadOnlyDictionary<string, string> values, string key)
        {
            if (values == null || key == null) return null;
            if (!values.TryGetValue(key, out var raw) || raw == null) return null;
            var t = raw.Trim();
            return t.Length == 0 ? null : t;
        }

        private static string Missing(string what, out string error)
        {
            error = $"缺「{what}」";
            return null;
        }

        private static bool RequirePositive(string raw, string label, out string error)
        {
            error = null;
            if (raw == null) { error = $"缺「{label}」"; return false; }
            if (!Script.IO.WebSafeText.TryParseInt(raw, out int n) || n <= 0) { error = $"「{label}」必须是正整数（收到「{raw}」）"; return false; }
            return true;
        }

        /// <summary>非零整数（`placemarker` 的数量：正＝放置、负＝扣减）。</summary>
        private static bool RequireNonZero(string raw, string label, out string error)
        {
            error = null;
            if (raw == null) { error = $"缺「{label}」"; return false; }
            if (!Script.IO.WebSafeText.TryParseInt(raw, out int n) || n == 0)
            {
                error = $"「{label}」必须是非零整数（负数＝扣减，收到「{raw}」）";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 【2026-11-30·用户口径】地区引用在 `CardOrArea` 槽里的**显示形态**：`地区 3`。
        ///
        /// 为什么不直接填那个数字：目标槽上一秒还可能是 `inst_37`，直接变成 `3` 读不出"这是地区"，
        /// 用户会以为填错了卡。显示成「地区 3」既有语义、又仍是一行纯文本（可手改）。
        /// 拼装时由 <see cref="TryParseAreaRef"/> 还原成地区号 —— **显示形态与命令 token 解耦**，
        /// 手敲 `3`（老习惯）照样认。
        /// </summary>
        public static string AreaRefToken(int areaNo) => "地区 " + (areaNo < 1 ? 1 : areaNo);

        /// <summary>
        /// 把 `CardOrArea` 槽的文本解析成"地区号"（1 起）：认 `地区 3` / `地区3` / `3` 三种写法。
        /// 返回 false ⇒ 不是地区引用，调用方按**卡牌 UID** 处理（`inst_37` 这类永不与数字冲突）。
        /// </summary>
        public static bool TryParseAreaRef(string raw, out int areaNo)
        {
            areaNo = 0;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            const string prefix = "地区";
            string t = raw.Trim();
            if (t.StartsWith(prefix, StringComparison.Ordinal))
                t = t.Substring(prefix.Length).Trim();
            if (t.Length == 0) return false;
            if (!Script.IO.WebSafeText.TryParseInt(t, out int n) || n < 1) return false;
            areaNo = n;
            return true;
        }

        private static bool RequireArea(string raw, out int areaNo, out string error)
        {
            error = null;
            areaNo = 0;
            if (raw == null) { error = "缺「地区」"; return false; }
            if (!Script.IO.WebSafeText.TryParseInt(raw, out areaNo) || areaNo < 1) { error = $"地区必须是 1 起的整数（收到「{raw}」）"; return false; }
            return true;
        }

        /// <summary>
        /// 【PM 拾取 · 2026-11-14】把"快照/区里的一张卡"还原成 PM 命令认的**实例 UID**。
        ///
        /// 为什么需要这个函数：牌库对**双方**都隐藏（`SnapshotFilter`），客户端拿到的牌库条目
        /// `Uid` 是 `hidden_<zone>_<owner>_<seq>` 占位，直接填进面板必然被服务端拒。
        /// 但占位**保留 `StableId`**，而服务端建实例时 `UID = inst_{StableId}`
        /// （`CardManager.CreateCardInstance`：先 `inst_{_nextUID++}`，再 `StableId = _nextUID - 1`）
        /// ⇒ 由它可精确还原，且是"这张卡"而不是"桶内第几张"（后者一抽牌就整体错位）。
        ///
        /// `StableId` 缺失（旧服务端 / 手搓数据 / 单机路径）才退回原 `Uid`，行为与改造前一致。
        /// </summary>
        public static string InstUidOf(Script.Game.Entities.CardInstance card)
        {
            if (card == null) return null;
            return card.StableId > 0
                ? "inst_" + Script.IO.WebSafeText.Int(card.StableId)
                : card.UID;
        }

        /// <summary>
        /// 把当前地区数转成 `move` 目标下拉的 (值, 文案) 两列。
        ///
        /// **牌库顶/底就是两个目标**（`decktop` / `deckbottom`），不再是"到牌库 + 一个顶/底开关"：
        /// 服务端 `ExecuteMove` 本来就认这两个 token，拆成两个下拉项以后用户少点一次、也不会出现
        /// "选了牌库却忘了改顶/底 ⇒ 默认落底"的意外。地区号仍是 1-based。
        /// </summary>
        public static void BuildMoveTargets(int areaCount, List<string> values, List<string> labels)
        {
            values.Clear();
            labels.Clear();
            int n = areaCount < 0 ? 0 : areaCount;
            for (int i = 1; i <= n; i++)
            {
                values.Add(i.ToString());
                labels.Add($"争夺区 {i}");
            }
            values.Add("hand"); labels.Add("手牌");
            values.Add("grave"); labels.Add("墓地");
            values.Add("decktop"); labels.Add("牌库顶");
            values.Add("deckbottom"); labels.Add("牌库底");
            values.Add("score"); labels.Add("得分区");
            values.Add("asset"); labels.Add("资产区");
        }
    }
}
