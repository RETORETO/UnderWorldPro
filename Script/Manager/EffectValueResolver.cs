using Godot;
using Script.Data.Cards;
using Script.Data.Effects;
using Script.Enums;
using Script.Game.Entities;

namespace Script.Manager
{
    /// <summary>
    /// 【K1·动态数值 X】取值表达式的**唯一求值实现**（用户 2026-09 口径）。
    ///
    /// 卡文里的"X"由 `EffectData.ValueExpr` 声明，动作参数里用占位符 `$X`（见 `EffectAction.Args`）。
    /// 已登记的表达式（**未登记的写法一律 fail-closed**：视为求值失败 → 该效果不发动，并告警，避免"拼错字段名静默算成 0/全量"）：
    ///
    /// | 写法 | 含义 | 例 |
    /// |---|---|---|
    /// | `事件数量` | **本次触发事件携带的数量**（`TriggerContext.ExtraInt`，如"本次弃牌的总张数"） | JC040「遏制X，X＝此次弃牌的数量」 |
    /// | `计数:区域:区域名:类别:阵营[:子类别]` | 某区域内的卡数（区域：`墓地/手牌/资产/争夺区/附属区/秘社/封印区`；类别：`角色/附属/法术/任意`；阵营：`自己/对手/双方`；**可选第 6 段＝子类别过滤**，空＝不筛） | JC097「袭击X，X＝你墓地中角色牌的数量」／JZ018-5「防御力等于本方仙灵角色数量」 |
    /// | `计数:区域:区:类别:阵营:子类别列表:范围[:排除自身]` | 新七/八段：范围为全部/本地区/目标地区；子类别 OR 且每卡一次；地区缺失 Fail；旧五/六段不变 | JZ069、WM006、WM060 |
    /// | `计数:卡上标志:标志名:对象[:死亡快照]` | 某卡上的标志数（对象：`自身/目标`）；**可选第 5 段 `死亡快照`**＝快照仍对应当前身份（`DeathCounterVersion==VersionId`）时读死亡瞬间值，否则读实时值（供"代价已把卡送进墓地"的卡用；缺省四段＝只读实时值） | JC045「其上每有一个时间标志…」类／BH032·XG021「X＝推进标志数量」（代价层牺牲后读快照） |
    /// | `计数:地区标志:阵营:地区` | 某地区的势力标志数（阵营：`自己/对手`；地区：`本地区/目标地区`） | JC048 类 |
    /// | `计数:结附附属:子类别名:对象` | **结附在该卡上**的该子类别附属数（子类别名留空＝数所有附属；对象：`自身/目标`） | LC030「每有一个武器附属结附于其上…」 |
    /// | `计数:已毁灭地区` | 场上**已毁灭**的地区数（该地区卡上有毁灭标志） | JZ033「每有一个已毁灭的地区，费用减少2」 |
    /// | `计数:角色按图标:图标清单:阵营` | **争夺区正面角色**中"具有指定能力图标（任一）"的**张数**（图标清单 `,`/`+`/`\|` 分隔＝或；阵营 `本方/敌方/双方`；印刷值＋授予值） | XG031③「每有一个具有［黑眼］或［白眼］图标的敌方角色…」 |
    /// | `玩家选择` | **玩家输入的数值**（**已实现**：`EffectEngine` 弹数值输入窗 → 回调写回 `ValueContext.PlayerChosenValue` 并**重入结算**；未取值／无 UI → fail-closed 不发动） | JC083「选择一个数字」（0～20）/ JC055② 同类 |
    ///
    /// **X=0 的语义（用户 2026-09 明确，含 A39 修正）**：`X` 求值为 **0 时"**数量型**效果不算发动"
    /// （数量型＝计数/事件数量，由调用方按 `DynamicValueState.Blocked` 处理）；
    /// 但**"猜测值"型的 `玩家选择` 允许 0**（JC083 要猜"印刷费用为 0 的牌"，范围由 `EffectData.ValueMin/Max` 声明，
    /// `ValueMin=0` 时 X=0 合法且照常结算）——见 §7.4b A31/A39 与 `玩家选择` 分支。
    /// </summary>
    public static class EffectValueResolver
    {
        /// <summary>动作参数里的占位符（会被替换为求值结果）。</summary>
        public const string Placeholder = "$X";

        /// <summary>取值上下文（求值所需的对局信息）。</summary>
        public struct ValueContext
        {
            public CardInstance Source;        // 效果来源卡（"自己"＝其控制者，"自身"＝它）
            public CardInstance Target;        // 本次结算的目标卡（"目标"）
            public string TargetAreaId;        // 本次结算的目标地区（"目标地区"）
            public int EventAmount;            // 本次事件携带的数量（-1 = 无）
            /// <summary>
            /// 【跨动作取值·用户 2026-10-31】**同一条效果内、本动作之前那一条动作的实际结果数量**
            /// （-1＝之前没有产生数量的动作）。例：XQ050「额外费用：牺牲一个资产 … X 为你所牺牲的资产的印刷费用」
            /// —— X 取的是**上一条动作（牺牲）产出的那张卡**，不是目标、也不是事件数量。
            /// 由 `EffectEngine` 在每条动作执行后写入（`RecordActionOutcome`）。
            /// </summary>
            /// <summary>【跨动作取值】上一条动作的实际结果数量（配合 `HasLastActionAmount`；
            /// 用 bool 而非"-1 哨兵"，避免 `default(ValueContext)` 把 0 误读成"上一条动作数量为 0"）。</summary>
            public int LastActionAmount;
            /// <summary>【跨动作取值】是否已记录上一条动作的数量。</summary>
            public bool HasLastActionAmount;
            /// <summary>【跨动作取值】上一条动作**产出的卡**（牺牲/消灭/弃牌/检索选中的那张）；null＝无。</summary>
            public CardInstance LastActionCard;
            public int? LastActionCardPrintedCost;
            /// <summary>【跨动作取值】上一条动作的动词（诊断/告警用）。</summary>
            public string LastActionVerb;
            /// <summary>
            /// 【WM060·2026-11-28】**触发那一刻的来源控制者**（0＝未提供 ⇒ 回落实时 `Source.ControllerId`）。
            ///
            /// 为什么要有：`计数:区域:…:自己` 的阵营基准原先直读 `Source.ControllerId`，而 `EffectController`
            /// 已经改用触发快照 —— 于是同一条效果"筛谁"和"放给谁"读了两个不同基准（WM060「本地区的其他本方罪犯」：
            /// 触发后来源被夺控/离场，人数按新控制者算、落点按原发动seat算，两边都可能错）。
            /// 只由 `EffectEngine` 在带快照的结算链里填；测试/直调的 `ValueContext` 不填 ⇒ 逐字沿用实时值。
            /// </summary>
            public int SourceControllerAtTrigger;
            /// <summary>
            /// 【WM060·2026-11-28】**触发那一刻来源所在地区**（null/空＝未提供 ⇒ 回落实时 `Source.ZoneDetailId`）。
            /// 「本地区」的参照物必须是发动那一刻的地区，不是结算时的实时位置（同 `SourceAreaDeclaredAsLocal` 口径）。
            /// </summary>
            public string SourceAreaAtTrigger;
            /// <summary>【K1】**玩家已选择的数值**（`玩家选择` 型）。由 `EffectEngine` 在数值输入窗回调后写入并重入结算
            /// （见 `ResolveEffect` 的前置取值步骤）。**必须同时置 `HasPlayerChosenValue=true`**：
            /// 本结构是 struct，默认值 0 无法与"玩家选择 0"区分（JC083 允许选 0）。</summary>
            public int PlayerChosenValue;
            /// <summary>【K1】是否已取得玩家的选择（false＝未取值 → `玩家选择` fail-closed）。</summary>
            public bool HasPlayerChosenValue;
            /// <summary>
            /// 【MSWM02·2026-12-01】**本次发动支付的"牌作代价"**（`CardCostSpec` 选中的第一张；null＝无）。
            /// 卡文形态：「本次对抗中你获得+X，X 等于**你所弃掉的牌之印刷费用**」——
            /// 代价在入堆栈前付清，取值在结算期，故由引擎记录后经本字段传入。
            /// </summary>
            public int? PaidCardPrintedCost;

            public ZoneManager ZoneManager;
            public CardManager CardManager;
            public PlayerManager PlayerManager;
            public AreaManager AreaManager;
        }

        /// <summary>求值结果。</summary>
        public enum ValueEvalResult
        {
            NoExpr,   // 该效果没有声明动态值（不参与）
            Ok,       // 求值成功
            Fail,     // 表达式未登记 / 依赖未实现 → 调用方按"不发动"处理（fail-closed）
        }

        /// <summary>求值。`value` 仅在返回 `Ok` 时有效。</summary>
        public static ValueEvalResult Evaluate(string expr, in ValueContext ctx, out int value, out string reason)
        {
            value = 0;
            reason = null;
            if (string.IsNullOrWhiteSpace(expr)) return ValueEvalResult.NoExpr;

            string e = expr.Trim();
            if (e == "牺牲额外费用数量")
            {
                if (ctx.Source == null || ctx.Source.ExtraSacrificedCount < 0)
                { reason = "未支付多张牺牲额外费用"; return ValueEvalResult.Fail; }
                value = ctx.Source.ExtraSacrificedCount; return ValueEvalResult.Ok;
            }
            if (e.StartsWith("计数:死亡标志:", System.StringComparison.Ordinal))
            {
                var p = e.Split(':');
                var dead = p.Length == 4 && p[3] == "自身" ? ctx.Source : null;
                if (dead == null || !dead.CurrentZone.IsGraveyardLike() || dead.DeathCounterVersion != dead.VersionId)
                { reason = "死亡标志快照失效"; return ValueEvalResult.Fail; }
                dead.CountersAtDeath.TryGetValue(p[2], out value); return ValueEvalResult.Ok;
            }
            if (e == "代价牌印刷费用" || e == "印刷费用:代价牌")
            {
                if (!ctx.PaidCardPrintedCost.HasValue)
                { reason = "本次发动没有牌作代价（或代价牌无模板）"; return ValueEvalResult.Fail; }
                value = ctx.PaidCardPrintedCost.Value;
                if (value < 0) value = 0;          // 不可直接打出（Cost<0）按 0 计，与隐秘对抗算分同口径
                return ValueEvalResult.Ok;
            }
            if (e.StartsWith("本方核心角色:印刷费用", System.StringComparison.Ordinal))
            {
                var parts = e.Split(':');
                var core = ctx.ZoneManager?.GetCoreCharacter(ctx.SourceControllerAtTrigger > 0
                    ? ctx.SourceControllerAtTrigger : ctx.Source?.EffectiveControllerId ?? 0);
                if (parts.Length is < 2 or > 3 || parts[1] != "印刷费用"
                    || core?.BaseTemplate is not PlayerCardData printed || printed.Cost < 0
                    || (parts.Length == 3 && printed.SubCardName != parts[2]))
                {
                    reason = "没有符合条件并具有印刷费用的本方核心角色";
                    return ValueEvalResult.Fail;
                }
                value = printed.Cost;
                return ValueEvalResult.Ok;
            }
            if (e == "事件数量")
            {
                if (ctx.EventAmount < 0) { reason = "本次事件未携带数量（ExtraInt 缺失）"; return ValueEvalResult.Fail; }
                value = ctx.EventAmount;
                return ValueEvalResult.Ok;
            }
            // 【JC055②】`代价数量`：X ＝ 本次激活**已支付的"移除标志"数量**（由 `CashCounterCost`/分配支付写入
            // `StackEntry.EventAmount` 后经结算下发，与 `事件数量` 共用同一条透传通路）。
            // 用途：JC055 安妮斯朵拉「行动：自本方卡牌上移除 **X** 个时间标志：本回合中，你打出的下一张
            // 灾难牌的所需费用减少 **X**」。
            if (e == "代价数量" || e == "已付代价数量")
            {
                if (ctx.EventAmount < 0) { reason = "本次未携带『代价数量』（该效果需先支付按数量计费的代价）"; return ValueEvalResult.Fail; }
                value = ctx.EventAmount;
                return ValueEvalResult.Ok;
            }
            if (e == "玩家选择")
            {
                // 【K1】玩家在**数值输入窗**里给出的数字（JC083「选择一个数字」；用户口径 A31：0～20）。
                // 由 `EffectEngine` 弹窗前置于待续结算上下文、回调后写回本字段并重入结算；
                // 未提供（无 UI / 未走前置取值）→ fail-closed：该效果不发动。
                if (!ctx.HasPlayerChosenValue)
                {
                    reason = "『玩家选择』尚未取值（无 UI 或未经数值输入窗）";
                    return ValueEvalResult.Fail;
                }
                value = ctx.PlayerChosenValue;
                return ValueEvalResult.Ok;
            }
            // 显式新前缀，不改变已有计数语法。加算/乘算：整数:子表达式。
            if (e.StartsWith("加算:", System.StringComparison.Ordinal) || e.StartsWith("乘算:", System.StringComparison.Ordinal))
            {
                var operands = e.Split(new[] { ':' }, 3);
                if (operands.Length != 3 || !int.TryParse(operands[1], out int n))
                { reason = "算术参数非法"; return ValueEvalResult.Fail; }
                var result = Evaluate(operands[2], in ctx, out int inner, out reason);
                if (result != ValueEvalResult.Ok) return result;
                long computed = operands[0] == "加算" ? (long)inner + n : (long)inner * n;
                if (computed < int.MinValue || computed > int.MaxValue)
                { reason = "算术结果溢出"; return ValueEvalResult.Fail; }
                value = (int)computed; return ValueEvalResult.Ok;
            }
            if (e.StartsWith("计数:有标志角色:", System.StringComparison.Ordinal))
            {
                var operands = e.Split(':');
                if (operands.Length != 4 || operands[2] != "全场" || string.IsNullOrWhiteSpace(operands[3]) || ctx.ZoneManager == null)
                { reason = "标志角色计数参数非法"; return ValueEvalResult.Fail; }
                foreach (var c in ctx.ZoneManager.GetZoneCards(CardZone.AreaZone, 0))
                    if (c != null && !c.IsDying && (c.IsCovert || (c.EffectiveCategoryFlag & CardCategory.Character) != 0)
                        && c.Counters.TryGetValue(operands[3], out int have) && have > 0) value++;
                return ValueEvalResult.Ok;
            }
            // 【NP60·2026-11-17】`计数:角色按图标:黑眼,白眼:敌方`
            // —— **争夺区正面角色**中"具有指定能力图标（任一）"的**张数**（不是图标总数）。
            // 与 `TargetRestriction.HasAbilityIcon` 共用 `IconCountRule.CountOnCard`（印刷值 ＋ 授予账本），
            // 故"运行期获得图标"也算、且天然不数先手值（`IconToAttribute` 把六种图标分开折属性）。
            // 阵营段：`本方/自己`、`敌方/对手`、`双方`。只数角色（`CategoryFlag` 含 Character）且**非暗藏者**
            // （暗藏者的效果休眠，与 `IconCountRule.CountForPlayer` 同口径）。
            // 消费点：XG031③「每有一个具有［黑眼］或［白眼］图标的敌方角色…费用减少1」。
            if (e.StartsWith("计数:角色按图标:", System.StringComparison.Ordinal))
            {
                var ops = e.Split(':');
                if (ops.Length != 4 || string.IsNullOrWhiteSpace(ops[2]) || ctx.ZoneManager == null || ctx.Source == null)
                { reason = "角色按图标计数参数非法"; return ValueEvalResult.Fail; }
                if (!IconCountRule.TryParseIconList(ops[2].Replace('|', ','), out var wantIcons, out var badIcon))
                { reason = $"未登记的能力图标「{badIcon}」"; return ValueEvalResult.Fail; }
                string side = ops[3].Trim();
                if (side != "本方" && side != "自己" && side != "敌方" && side != "对手" && side != "双方")
                { reason = $"未登记的阵营「{side}」（支持 本方/敌方/双方）"; return ValueEvalResult.Fail; }
                int self = ctx.Source.ControllerId;
                if (self is not (1 or 2)) { reason = "来源卡没有有效控制者"; return ValueEvalResult.Fail; }
                for (int pid = 1; pid <= 2; pid++)
                {
                    bool friendly = pid == self;
                    if ((side == "本方" || side == "自己") && !friendly) continue;
                    if ((side == "敌方" || side == "对手") && friendly) continue;
                    foreach (var c in ctx.ZoneManager.GetZoneCards(CardZone.AreaZone, pid))
                    {
                        if (c == null || c.IsHidden || c.IsDying) continue;
                        if (c.IsCovert) continue;                                  // 暗藏者不提供图标
                        var tmpl = c.PlayerTemplate;
                        if (tmpl == null || (tmpl.CategoryFlag & CardCategory.Character) == 0) continue;
                        if (IconCountRule.CountOnCard(c, wantIcons) > 0) value++;
                    }
                }
                return ValueEvalResult.Ok;
            }
            // 【NP61·2026-11-18】`计数:操控:阵营:子类别列表[:排除自身]`
            // —— "**你操控的**具有指定子类别的对象数量"（跨区域：争夺区角色 ＋ 附属区附属 ＋ 计分区虚拟附属）。
            // 与 `计数:区域:…` 的分工见 `ControlledPermanentCountRule` 类注释：卡文问"你操控的"而不是"某区域内的"。
            // 必须排在下面的 `计数:` 总分发**之前**（否则会被 `EvaluateCount` 当成未知区域拒掉）。
            // 消费点：WM006「X 等于你所操控的其他互联网、媒体、工程师数量之和」；
            // CQ039 在计分区时由 `VirtualAttachments` 贡献 1（用户 2026-11-18 裁定：虚拟附属不在场）。
            if (e.StartsWith("计数:操控:", System.StringComparison.Ordinal))
                return ControlledPermanentCountRule.Evaluate(e.Split(':'), in ctx, out value, out reason);

            if (e.StartsWith("计数:", System.StringComparison.Ordinal))
                return EvaluateCount(e, in ctx, out value, out reason);

            // 【跨动作取值·用户 2026-10-31】"X 为你所牺牲的资产的印刷费用"一类：
            // X 取自**同一效果内上一条动作**的产物，故必须在动作序列执行时（而不是效果开始时）求值——
            // 见 `EffectEngine.SubstituteValueArgs` 的按动作重算分支。
            if (e == "上一条动作数量" || e == "上一动作数量")
            {
                if (!ctx.HasLastActionAmount)
                {
                    reason = "上一条动作没有产生数量（该动词未登记『动作结果』或本次是首个动作）";
                    return ValueEvalResult.Fail;
                }
                value = ctx.LastActionAmount;
                return ValueEvalResult.Ok;
            }
            if (e.StartsWith("上一条动作卡:", System.StringComparison.Ordinal))
                return EvaluateLastActionCard(e.Substring("上一条动作卡:".Length).Trim(), in ctx, out value, out reason);

            // 【隐秘对抗】卡面「隐秘：+N」的隐秘能力值（`PlayerCardData.SecretValue`）。
            // 用途：隐秘对抗比较点数＝印刷费用 + 隐秘能力值（规则书 12.2）。
            if (e == "隐秘能力值" || e.StartsWith("隐秘能力值:", System.StringComparison.Ordinal))
            {
                string who = e.Length > "隐秘能力值".Length ? e.Substring("隐秘能力值".Length + 1).Trim() : "自身";
                var c = who == "目标" ? (ctx.Target ?? ctx.Source) : ctx.Source;
                if (c?.PlayerTemplate == null) { reason = $"『{who}』卡为空，无法读取隐秘能力值"; return ValueEvalResult.Fail; }
                value = c.PlayerTemplate.SecretValue;
                return ValueEvalResult.Ok;
            }

            reason = $"未登记的取值表达式「{expr}」（请检查 ValueExpr 写法）";
            return ValueEvalResult.Fail;
        }

        /// <summary>
        /// 【跨动作取值】`上一条动作卡:属性` —— 读取上一条动作产出的那张卡的属性。
        ///  · `印刷费用`/`战力`/`调查`/`势力`＝**模板印刷值**（`PlayerTemplate.*`）。
        ///  · `防御力`/`当前防御力`＝**实例防御**（`CardInstance.CurrentDefense`，含光环/修正）。
        /// </summary>
        private static ValueEvalResult EvaluateLastActionCard(string prop, in ValueContext ctx,
            out int value, out string reason)
        {
            value = 0;
            reason = null;
            if ((prop == "印刷费用" || prop == "费用") && ctx.LastActionCardPrintedCost.HasValue)
            {
                value = ctx.LastActionCardPrintedCost.Value;
                return ValueEvalResult.Ok;
            }
            if (ctx.LastActionCard?.PlayerTemplate == null)
            {
                reason = "上一条动作没有产出卡（或该卡已失去模板）→ 无法取其印刷值";
                return ValueEvalResult.Fail;
            }
            var t = ctx.LastActionCard.PlayerTemplate;
            switch (prop)
            {
                case "印刷费用": case "费用": value = t.Cost; break;
                case "战力": value = t.Strength; break;
                case "调查": value = t.Investigation; break;
                case "势力": case "力量": value = t.Power; break;
                // 【DQ005·2026-11】实例防御（动态值，含光环/修正/形态覆盖），不是模板印刷防御。
                case "防御力": case "当前防御力": value = ctx.LastActionCard.CurrentDefense; break;
                default:
                    reason = $"未登记的卡面属性「{prop}」（支持 印刷费用/战力/调查/势力/防御力）";
                    return ValueEvalResult.Fail;
            }
            return ValueEvalResult.Ok;
        }

        private static ValueEvalResult EvaluateCount(string e, in ValueContext ctx, out int value, out string reason)
        {
            value = 0;
            reason = null;
            var parts = e.Split(':');
            // 新七/八段语法独立分支；既有五/六段路径逐字保留。
            if (parts.Length >= 7 && parts[1] == "区域")
                return ScopedZoneCountRule.Evaluate(parts, in ctx, out value, out reason);
            // 计数:区域:墓地:角色:自己
            // 【⑯·2026-11-11】可选第 6 段＝**子类别过滤**：`计数:区域:争夺区:角色:自己:仙灵`
            // （JZ018-5「冬将军的防御力等于本方仙灵角色数量」）。缺省不筛 ⇒ 旧写法逐字不变。
            if (parts.Length >= 5 && parts[1] == "区域")
                return CountZone(parts[2], parts[3], parts[4], parts.Length >= 6 ? parts[5] : "",
                                 in ctx, out value, out reason);
            // 【P3·K5】计数:地区内卡上标志:时间标志:本地区 —— 某**地区内所有卡**上的该标志之和
            // （JC048 诅咒沙漏「然后该地区每有一个时间标志，就对位于该地区的所有角色造成1点伤害」；
            //  与条件谓词 `AreaMarkerAtLeast` 共用同一统计实现，避免两处口径分叉）
            if (parts.Length >= 4 && parts[1] == "地区内卡上标志")
                return CountCardCountersInArea(parts[2], parts[3], in ctx, out value, out reason);
            // 【XQ 批J·2026-11-03】计数:场上卡上标志:时间标志 —— **场上所有卡**（不分地区、不分阵营）上的该标志之和。
            // 用户 2026-11-03 口径（XQ019「你只能在场上有四个或更多时间标志时发动此能力」）：
            // 「场上所有时间标志要检查所有**角色卡 / 地区卡 / 秘社卡 / 附属卡**上的时间标志」
            // —— 与 `地区内卡上标志` 的分工：后者限"某一个地区内"，本式是**全场**（跨地区、含秘社）。
            if (parts.Length >= 3 && parts[1] == "场上卡上标志")
                return EvaluateMarkersOnBoard(parts[2], in ctx, out value, out reason);
            if (parts.Length >= 4 && parts[1] == "本方附属角色")
                return CountFriendlyCharactersWithMatchingAttachment(string.Join(":", parts, 2, parts.Length - 2),
                    in ctx, out value, out reason);
            // 计数:卡上标志:时间标志:自身[:死亡快照]
            if (parts.Length >= 4 && parts[1] == "卡上标志")
            {
                // 【NP25·C3·2026-11-20】可选第 5 段 `死亡快照`（与 `计数:图标:…:死亡快照` 同名同义）。
                //
                // 为什么要它：附属「行动，牺牲<本卡>：…」的代价在**入堆叠之前**支付（用户 2026-11-20 裁定
                // 「**附属允许在代价层 Sacrifice**」，通道＝`ActivateCondition="牺牲本卡"`），
                // 结算发生在卡**已进墓地之后** —— 而进墓地 `ResetToBaseState()` 会 `_counters.Clear()`
                // ⇒ 只读实时值得到 X=0（不报错、不失败，效果看着发动了却"什么都没找到"）。
                // 快照由 `CardManager.ResolveDeath` 在死亡广播**之前**抓（与 `AttachedTo`/关键词同一时点）。
                //
                // 缺省（4 段）＝实时值：既有写法逐字不变，不给别人悄悄换口径。
                bool atDeath = false;
                if (parts.Length >= 5)
                {
                    if (parts[4] != "死亡快照")
                    {
                        reason = $"`计数:卡上标志` 的第 5 段「{parts[4]}」未登记（只支持 `死亡快照`）";
                        return ValueEvalResult.Fail;
                    }
                    atDeath = true;
                }
                return CountCardCounter(parts[2], parts[3], atDeath, in ctx, out value, out reason);
            }
            // 计数:地区标志:自己:本地区
            if (parts.Length >= 4 && parts[1] == "地区标志")
                return CountAreaMark(parts[2], parts[3], in ctx, out value, out reason);
            // 【WM081-3·2026-11-30】计数:封印牌:本地区附属:<名称> —— **本地区**「名为该名称的本方附属」
            // 上封印着的牌数之和（WM081 井中厉鬼「X 等于本地区上名为枯井的本方附属上所封印着的卡牌数量」）。
            // 与 `计数:封印牌:自身`（只有一张卡）与 `计数:秘社封印牌`（秘社上的封印）都不同：
            // 这里要按**地区**聚合**多张**同名附属，故必须排在下面那条"按卡计数"之前。
            if (parts.Length >= 4 && parts[1] == "封印牌" && parts[2] == "本地区附属")
                return CountSealedOnLocalAttachments(parts[3], in ctx, out value, out reason);
            // 【P3·F】计数:封印牌:自身 —— 被封印在该卡上的牌数
            if (parts.Length >= 3 && parts[1] == "封印牌")
                return CountSealedOnSelf(parts[2], in ctx, out value, out reason);
            // 【隐秘对抗·2026-10-31】计数:秘社标志:隐秘:自己 —— 某方秘社上【隐秘】/【暴露】标志数
            // （WM024「X＝敌方秘社上【暴露】标志的数量」/ WM025「X＝本方秘社上【隐秘】的数量」/ WM051 +1）
            if (parts.Length >= 4 && parts[1] == "秘社标志")
                return CountCouncilMark(parts[2], parts[3], in ctx, out value, out reason);
            // 计数:秘社封印牌:自己[:筛选串] —— **封印在该方秘社上**的牌数（BQ001/BQ006/WM081，多张秘社累计）
            // 可选第 4 段起（可含冒号，如 `名称:精神锚点`）走 `DeckSearchFilter.Matches` 过滤，3 段旧写法完全向后兼容。
            if (parts.Length >= 3 && parts[1] == "秘社封印牌")
            {
                string filter = parts.Length >= 4
                    ? string.Join(":", parts, 3, parts.Length - 3).Trim()
                    : "";
                return CountCouncilSealed(parts[2], filter, in ctx, out value, out reason);
            }
            // 【LC 批B·2026-11-07·LC030 J·罗伯茨】计数:结附附属:武器:自身 —— **结附在该卡上**的指定子类别附属数
            // （「每有一个**武器附属**结附于其上，J·罗伯茨就获得［黑刀］和 1 防御力」）。
            // 与 `计数:封印牌:自身` 的分工：那是"封印"集合，本式是"结附"集合（`AttachedCards`）。
            // 子类别判定走 `HasSubCategory`（含形态改写/持续改写后的**有效**类别），不读模板印刷值。
            if (parts.Length >= 4 && parts[1] == "结附附属")
                return CountAttachedSub(parts[2], parts[3], in ctx, out value, out reason);
            if (parts.Length == 3 && parts[1] == "角色附属" && parts[2] == "本方")
                return CountControlledCharacterAttachments(in ctx, out value, out reason);
            // 【毁灭地区·2026-11-09 用户口径】计数:已毁灭地区 —— **场上已毁灭的地区数量**
            // （JZ033「每有一个已毁灭的地区，费用减少2」/ JZ042「…减少4」的取数口）。
            // 唯一统计实现＝`AreaManager.GetDestroyedAreaUids`（内部按 `IsAreaDestroyed` 逐地区判标志）。
            if (parts.Length >= 2 && parts[1] == "已毁灭地区")
                return CountDestroyedAreas(in ctx, out value, out reason);
            // 【WM 批B·2026-11-09】计数:图标:黑刀,白刀:自身|目标|本方|敌方 —— **能力图标数量之和**。
            // 卡文：WM017「X 等于该本方角色的［黑刀］和［白刀］能力图标数量之和」、
            //       WM073「X 为该角色上［黑眼］和［白眼］能力图标的数量之和加1」。
            // 口径与 DQ020 的 `图标:` 参数**同一实现**（`IconCountRule`：印刷值 ＋ 授予账本；
            // 玩家级只看争夺区/本方控制/正面/角色）。图标名拼错 ⇒ **Fail**（不许回落 0，
            // 否则"该角色确实没有图标"与"名字写错"会得到同一个 0）。
            // ⚠ WM073 的「**加1**」与「每个目标各自算 X」**不在本表达式范围内**：取值表达式没有算术段，
            //   且该卡还要 传闻 ＋ 逐目标取值，属 C 类机制卡，别拿本表达式硬凑（凑出来的写法会把 X 算成全员总量）。
            // 【NP62·2026-11-17】可选的**第 5 段** `印刷`：只数卡面印刷的图标，不数运行期授予的。
            // 卡文依据：XG048「X 为该牌**能力栏内印刷的**［黑刀］和［白刀］能力图标数量之和」。
            // 缺省（4 段）＝印刷＋授予，既有写法逐字不变。
            // 只对 `自身/来源/目标` 开放：`本方/敌方` 是玩家级求和，卡文里没有"印刷"这种口径，
            // 硬塞进来会得到一个没人定义过的数，故显式 Fail 而不是悄悄忽略。
            if (parts.Length >= 4 && parts[1] == "图标")
            {
                bool printedOnly = false;
                bool atDeath = false;
                if (parts.Length >= 5)
                {
                    if (parts[4] == "印刷") printedOnly = true;
                    else if (parts[4] == "死亡快照") atDeath = true;
                    else
                    {
                        reason = $"`计数:图标` 的第 5 段「{parts[4]}」未登记（只支持 `印刷` / `死亡快照`）";
                        return ValueEvalResult.Fail;
                    }
                }
                return CountIcons(parts[2], parts[3], printedOnly, atDeath, in ctx, out value, out reason);
            }

            reason = $"无法解析的计数表达式「{e}」";
            return ValueEvalResult.Fail;
        }

        /// <summary>
        /// 【WM 批B·2026-11-09】`计数:图标:图标清单:主体` —— 能力图标数量之和。
        /// `主体` 四取值：
        ///  · `自身`／`来源`＝效果来源卡；`目标`＝本次结算的目标卡（缺省回落来源）；
        ///  · `本方`／`敌方`＝**某玩家的全部正面角色**之和（范围与 DQ020 同源：争夺区＋受控＋正面＋角色）。
        /// 图标清单写法：`黑刀,白刀` / `黑眼+白眼`（逗号、加号、顿号、空格都认）。
        /// 未登记的图标名 ⇒ `Fail`（**不能**安静返回 0：0 是合法结果，拼错不是）。
        /// `printedOnly`（＝第 5 段 `印刷`）：只数卡面印刷值，不数运行期授予（`NP62`/XG048）。
        /// </summary>
        private static ValueEvalResult CountIcons(string iconList, string subject, bool printedOnly, bool atDeath,
            in ValueContext ctx, out int value, out string reason)
        {
            value = 0;
            reason = null;
            if (!IconCountRule.TryParseIconList(iconList, out var icons, out string bad))
            {
                reason = $"`计数:图标` 里的图标名「{bad}」未登记（支持 黑眼/白眼/黑刀/白刀/黑星/白星）";
                return ValueEvalResult.Fail;
            }

            // `死亡快照` 只对单卡成立（"该卡死亡瞬间的图标数"）；玩家级求和没有这个时点，显式 Fail。
            if (atDeath && (subject == "本方" || subject == "敌方"))
            {
                reason = $"`计数:图标:…:{subject}:死亡快照` 未定义（死亡快照只对单张卡成立）";
                return ValueEvalResult.Fail;
            }
            if (atDeath && printedOnly)
            {
                reason = "`计数:图标` 的 `印刷` 与 `死亡快照` 不能同时声明";
                return ValueEvalResult.Fail;
            }

            switch (subject)
            {
                case "自身":
                case "来源":
                {
                    if (ctx.Source == null) { reason = "「自身」卡为空，无法统计图标"; return ValueEvalResult.Fail; }
                    value = printedOnly ? IconCountRule.CountPrintedOnCard(ctx.Source, icons)
                        : atDeath ? IconCountRule.CountOnCardAtDeath(ctx.Source, icons)
                        : IconCountRule.CountOnCard(ctx.Source, icons);
                    return ValueEvalResult.Ok;
                }
                case "目标":
                {
                    var c = ctx.Target ?? ctx.Source;
                    if (c == null) { reason = "「目标」卡为空，无法统计图标"; return ValueEvalResult.Fail; }
                    value = printedOnly ? IconCountRule.CountPrintedOnCard(c, icons)
                        : atDeath ? IconCountRule.CountOnCardAtDeath(c, icons)
                        : IconCountRule.CountOnCard(c, icons);
                    return ValueEvalResult.Ok;
                }
                case "本方":
                case "敌方":
                {
                    // 玩家级求和没有"印刷"这一口径（卡文未定义），显式 Fail 而不是退回印刷＋授予。
                    if (printedOnly)
                    {
                        reason = $"`计数:图标:…:{subject}:印刷` 未定义（玩家级求和只按『印刷＋授予』统计）";
                        return ValueEvalResult.Fail;
                    }
                    int selfId = ctx.Source?.ControllerId ?? -1;
                    if (selfId <= 0) { reason = $"「{subject}」需要来源卡的控制者，当前无法确定"; return ValueEvalResult.Fail; }
                    if (ctx.CardManager == null) { reason = "CardManager 未注入，无法统计玩家图标"; return ValueEvalResult.Fail; }
                    int pid = subject == "本方" ? selfId : (selfId == 1 ? 2 : 1);
                    value = IconCountRule.CountForPlayer(pid, icons, ctx.CardManager);
                    return ValueEvalResult.Ok;
                }
                default:
                    reason = $"`计数:图标` 的主体「{subject}」未登记（支持 自身/目标/本方/敌方）";
                    return ValueEvalResult.Fail;
            }
        }

        /// <summary>
        /// 【毁灭地区·2026-11-09】`计数:已毁灭地区` —— 场上已毁灭的地区数。
        /// 「已毁灭」＝该地区卡实例上有毁灭标志（`AreaManager.IsAreaDestroyed`），
        /// 与 `DestroyArea` 动词、谓词 `AreaDestroyed` 共用同一判据，不在这里重数 Counters。
        /// </summary>
        private static ValueEvalResult CountDestroyedAreas(in ValueContext ctx, out int value, out string reason)
        {
            value = 0;
            reason = null;
            var areaManager = ctx.AreaManager;
            if (areaManager == null) { reason = "AreaManager 未注入，无法统计已毁灭地区"; return ValueEvalResult.Fail; }
            // 走 `AreaManager.CountDestroyedAreas`（既有唯一实现），不在这里再数一遍清单长度。
            value = areaManager.CountDestroyedAreas();
            return ValueEvalResult.Ok;
        }

        /// <summary>
        /// 【LC 批B·2026-11-07·LC030】`计数:结附附属:子类别名:自身|目标` —— 结附在该卡上的该子类别附属数量。
        /// 子类别名留空（`计数:结附附属::自身`）＝ 数**所有**附属。
        /// </summary>
        private static ValueEvalResult CountAttachedSub(string sub, string subject, in ValueContext ctx,
            out int value, out string reason)
        {
            value = 0;
            reason = null;
            var card = subject == "目标" ? (ctx.Target ?? ctx.Source) : ctx.Source;
            if (card == null) { reason = $"『{subject}』卡为空，无法计数其上附属"; return ValueEvalResult.Fail; }
            var atts = card.AttachedCards;
            if (atts == null) return ValueEvalResult.Ok;   // 无附属 ⇒ 0（不是失败）
            foreach (var a in atts)
            {
                if (a == null) continue;
                if (string.IsNullOrEmpty(sub) || a.HasSubCategory(sub)) value++;
            }
            return ValueEvalResult.Ok;
        }

        private static ValueEvalResult CountControlledCharacterAttachments(in ValueContext ctx,
            out int value, out string reason)
        {
            value = 0;
            reason = null;
            int controller = ctx.Source?.EffectiveControllerId ?? 0;
            if (ctx.ZoneManager == null || controller is not (1 or 2))
            {
                reason = "角色附属计数缺少区域或来源控制者";
                return ValueEvalResult.Fail;
            }
            foreach (var attachment in ctx.ZoneManager.GetZoneCards(CardZone.AttachedZone, controller))
            {
                if (attachment == null || attachment.IsDying || !attachment.IsAttached
                    || (attachment.EffectiveCategoryFlag & CardCategory.Attachment) == 0) continue;
                var host = attachment.AttachedTo;
                if (host != null && !host.IsDying && CardManager.MapInstanceToTargetKind(host) == TargetKind.Character)
                    value++;
            }
            return ValueEvalResult.Ok;
        }

        /// <summary>【P3·K5】**地区内所有卡上某标志之和**（`计数:地区内卡上标志:标志名:地区`）：
        /// 统计 `ZoneDetailId == 该地区` 的全部卡上的该标志（涵盖地区内角色、结附该地区的附属、
        /// 结附于地区内角色的附属——后者的 `ZoneDetailId` 随宿主同步到地区）。
        /// **地区卡自身**（`UID == 地区 UID` 的实例）不计入上面的"地区内卡"，单独计入（2026-11-01 用户口径：
        /// "本地区时间标志"要数 地区的 / 地区内角色的 / 结附于地区的附属的 / 结附于地区内角色的附属的）。
        /// 单一实现（连同 `EffectEngine` 的条件谓词 `AreaMarkerAtLeast` 一起复用）。
        /// 地区写法：`本地区`（来源卡所在地区）/`目标地区`（本次结算的目标地区）。</summary>
        public static int CountMarkersInArea(string areaUid, string marker, CardManager cm)
        {
            if (string.IsNullOrEmpty(areaUid) || string.IsNullOrWhiteSpace(marker) || cm == null) return 0;
            int total = 0;
            foreach (var c in cm.GetAllInstances())
            {
                if (c == null || c.IsDying) continue;
                // 地区卡自身不是"地区内的卡"（它的 ZoneDetailId 是空的）⇒ 跳过，下面单独计
                if (c.AreaTemplate != null) continue;
                if (!string.Equals(c.ZoneDetailId ?? "", areaUid, System.StringComparison.Ordinal)) continue;
                if (c.Counters != null && c.Counters.TryGetValue(marker, out int n) && n > 0) total += n;
            }
            // ① 地区自身：地区卡实例（UID ＝ 地区 UID）上的标志
            var areaCard = cm.GetInstance(areaUid);
            if (areaCard != null && !areaCard.IsDying && areaCard.Counters != null
                && areaCard.Counters.TryGetValue(marker, out int onArea) && onArea > 0)
                total += onArea;
            return total;
        }

        /// <summary>
        /// 【XQ 批J·2026-11-03】**场上所有卡上的某标志之和**（`计数:场上卡上标志:标志名`）。
        /// 用户口径（XQ019「你只能在场上有四个或更多时间标志时发动此能力」）：
        /// 「场上所有时间标志要检查所有**角色卡 / 地区卡 / 秘社卡 / 附属卡**上的时间标志」。
        ///
        /// 与 `CountMarkersInArea` 的分工（别互相替代）：
        ///  · 后者＝**某一个地区内**（争夺区角色 + 结附该地区的附属 + 地区卡自身）；
        ///  · 本方法＝**全场**，跨地区、且**额外包含秘社卡**（秘社不属于任何地区）。
        /// 判"在场上"的口径（4 类，缺一不可，都是玩家能看见的实体）：
        ///  ① 角色 → `CurrentZone == AreaZone`；② 附属 → `AttachedZone`；
        ///  ③ 地区卡 → `AreaTemplate != null`（它的 `CurrentZone` 未必是 AreaZone，故按模板判）；
        ///  ④ 秘社卡 → `CurrentZone == CouncilZone`。
        /// 刻意**不含**手牌/墓地/牌库/封印区/资产区/计分区（那些不是"场上"）。
        /// </summary>
        public static int CountMarkersOnBoard(string marker, CardManager cm)
        {
            if (string.IsNullOrWhiteSpace(marker) || cm == null) return 0;
            int total = 0;
            foreach (var c in cm.GetAllInstances())
            {
                if (c == null || c.IsDying) continue;
                bool onBoard = c.AreaTemplate != null
                               || c.CurrentZone == CardZone.AreaZone
                               || c.CurrentZone == CardZone.AttachedZone
                               || c.CurrentZone == CardZone.CouncilZone;
                if (!onBoard) continue;
                if (c.Counters != null && c.Counters.TryGetValue(marker, out int n) && n > 0) total += n;
            }
            return total;
        }

        /// <summary>取值表达式外壳：`计数:场上卡上标志:时间标志` → `CountMarkersOnBoard`。</summary>
        private static ValueEvalResult EvaluateMarkersOnBoard(string marker, in ValueContext ctx,
            out int value, out string reason)
        {
            value = 0;
            reason = null;
            if (ctx.CardManager == null) { reason = "CardManager 未注入，无法做场上标志计数"; return ValueEvalResult.Fail; }
            if (string.IsNullOrWhiteSpace(marker)) { reason = "标志名为空"; return ValueEvalResult.Fail; }
            value = CountMarkersOnBoard(marker, ctx.CardManager);
            return ValueEvalResult.Ok;
        }

        private static ValueEvalResult CountCardCountersInArea(string marker, string area, in ValueContext ctx,
            out int value, out string reason)
        {
            value = 0;
            reason = null;
            if (ctx.CardManager == null) { reason = "CardManager 未注入，无法做地区内卡上标志计数"; return ValueEvalResult.Fail; }
            string areaUid = area switch
            {
                "目标地区" => ctx.TargetAreaId,
                "本地区" => ctx.Source?.ZoneDetailId ?? ctx.TargetAreaId,
                _ => null,
            };
            if (string.IsNullOrEmpty(areaUid)) { reason = $"无法确定地区（写法「{area}」）"; return ValueEvalResult.Fail; }
            value = CountMarkersInArea(areaUid, marker, ctx.CardManager);
            return ValueEvalResult.Ok;
        }

        private static ValueEvalResult CountZone(string zoneName, string category, string side, string subCategory,
            in ValueContext ctx, out int value, out string reason)
        {
            value = 0;
            reason = null;
            var zm = ctx.ZoneManager;
            if (zm == null) { reason = "ZoneManager 未注入，无法区域计数"; return ValueEvalResult.Fail; }
            if (ctx.Source == null) { reason = "来源卡为空，无法判定『自己/对手』"; return ValueEvalResult.Fail; }

            CardZone? zone = zoneName switch
            {
                "墓地" => CardZone.Graveyard,
                "手牌" => CardZone.Hand,
                "资产" or "资产区" => CardZone.AssetZone,
                "争夺区" => CardZone.AreaZone,
                "附属区" => CardZone.AttachedZone,
                "秘社" => CardZone.CouncilZone,
                "封印区" => CardZone.SealedZone,
                _ => null,
            };
            if (zone == null) { reason = $"未登记的区域名「{zoneName}」"; return ValueEvalResult.Fail; }

            int self = ctx.Source.ControllerId;
            var players = new System.Collections.Generic.List<int>();
            switch (side)
            {
                case "自己": players.Add(self); break;
                case "对手": players.Add(self == 1 ? 2 : 1); break;
                case "双方": players.Add(1); players.Add(2); break;
                default: reason = $"未登记的阵营「{side}」（自己/对手/双方）"; return ValueEvalResult.Fail;
            }

            foreach (var p in players)
                foreach (var c in zone == CardZone.Graveyard ? zm.GetGraveyardCardsForEffect(self, p) : zm.GetZoneCards(zone.Value, p))
                {
                    if (c == null || c.IsHidden) continue;
                    if (!MatchCategory(c, category)) continue;
                    // 【⑯·2026-11-11】可选子类别过滤（空＝不筛，与旧行为一致）；
                    // 走 `HasSubCategory`（含形态改写/持续改写后的**有效**类别），不读模板印刷值。
                    if (!string.IsNullOrWhiteSpace(subCategory) && !c.HasSubCategory(subCategory)) continue;
                    value++;
                }
            return ValueEvalResult.Ok;
        }

        /// <summary>类别筛选：`角色/附属/法术/事务/暗藏者/任意`
        ///（`暗藏者` 按"当前是否背面朝上"计，与印刷类别无关；暗藏只存在于场上，离场即清除）。</summary>
        private static bool MatchCategory(CardInstance c, string category)
        {
            if (category == "任意" || string.IsNullOrEmpty(category)) return true;
            if (category == "暗藏者") return c.IsCovert;
            // 【P3·K4】用**有效类别**（含实例级形态覆盖：JC027 成为"地精角色"后按角色计数）
            var flag = c.EffectiveCategoryFlag;
            return category switch
            {
                "角色" => (flag & CardCategory.Character) != 0,
                "附属" => (flag & CardCategory.Attachment) != 0,
                "法术" or "事务" => (flag & CardCategory.Sorcery) != 0,
                _ => false,
            };
        }

        /// <summary>
        /// 【隐秘对抗·2026-10-31】`计数:秘社标志:标志名:阵营` —— 某方秘社上【隐秘】/【暴露】标志的数量。
        /// 阵营：`自己`/`对手`（以来源卡控制者为"自己"）。秘社未就位 → 0。
        /// </summary>
        private static ValueEvalResult CountCouncilMark(string mark, string side, in ValueContext ctx,
            out int value, out string reason)
        {
            value = 0;
            reason = null;
            if (ctx.Source == null) { reason = "来源卡为空，无法判定『自己/对手』"; return ValueEvalResult.Fail; }
            if (ctx.ZoneManager == null) { reason = "ZoneManager 未注入，无法统计秘社标志"; return ValueEvalResult.Fail; }
            if (side != "自己" && side != "对手")
            {
                reason = $"未登记的阵营「{side}」（自己/对手）";
                return ValueEvalResult.Fail;
            }
            int pid = side == "自己" ? ctx.Source.ControllerId : (ctx.Source.ControllerId == 1 ? 2 : 1);
            value = CouncilMarks.CountFor(ctx.ZoneManager, pid, mark);
            return ValueEvalResult.Ok;
        }

        /// <summary>
        /// 【隐秘对抗·2026-10-31 / BQ001·2026-12】`计数:秘社封印牌:阵营[:筛选串]` —— **封印在某方秘社上**的牌数。
        /// 与 `计数:封印牌:自身`（封印在"这张卡"上）不同：这里统计的是秘社卡上的封印集合
        /// （BQ001「X＝封印在本方秘社上的名为精神锚点之卡牌的数量」/ BQ006 / WM081）。
        /// 可选筛选串走 `DeckSearchFilter.Matches`（缺省空＝统计全部封印牌，原 3 段写法完全向后兼容）。
        /// </summary>
        private static ValueEvalResult CountCouncilSealed(string side, string filter, in ValueContext ctx,
            out int value, out string reason)
        {
            value = 0;
            reason = null;
            if (ctx.Source == null) { reason = "来源卡为空，无法判定『自己/对手』"; return ValueEvalResult.Fail; }
            if (ctx.ZoneManager == null) { reason = "ZoneManager 未注入，无法统计秘社封印牌"; return ValueEvalResult.Fail; }
            if (side != "自己" && side != "对手")
            {
                reason = $"未登记的阵营「{side}」（自己/对手）";
                return ValueEvalResult.Fail;
            }
            int self = ctx.SourceControllerAtTrigger > 0 ? ctx.SourceControllerAtTrigger : ctx.Source.EffectiveControllerId;
            if (self <= 0) { reason = "来源卡控制者无效，无法统计秘社封印牌"; return ValueEvalResult.Fail; }
            int pid = side == "自己" ? self : (self == 1 ? 2 : 1);
            var councils = ctx.ZoneManager.GetZoneCards(Script.Enums.CardZone.CouncilZone, pid);
            if (councils == null) return ValueEvalResult.Ok;
            bool hasFilter = !string.IsNullOrEmpty(filter);
            foreach (var c in councils)
            {
                if (c?.SealedCards == null) continue;
                if (!hasFilter)
                {
                    value += c.SealedCards.Count;
                    continue;
                }
                foreach (var sc in c.SealedCards)
                    if (sc != null && !sc.IsDying && DeckSearchFilter.Matches(filter, sc)) value++;
            }
            return ValueEvalResult.Ok;
        }

        private static ValueEvalResult CountFriendlyCharactersWithMatchingAttachment(string filter, in ValueContext ctx,
            out int value, out string reason)
        {
            value = 0;
            reason = null;
            int seat = ctx.SourceControllerAtTrigger > 0 ? ctx.SourceControllerAtTrigger : ctx.Source?.EffectiveControllerId ?? 0;
            if (seat is not (1 or 2) || ctx.ZoneManager == null)
            {
                reason = "来源控制者或区域管理缺失";
                return ValueEvalResult.Fail;
            }
            foreach (var host in ctx.ZoneManager.GetZoneCards(Script.Enums.CardZone.AreaZone, seat))
            {
                if (!CardManager.IsFaceUpAreaCharacter(host)) continue;
                foreach (var attachment in host.AttachedCards)
                {
                    if (attachment?.CurrentZone != Script.Enums.CardZone.AttachedZone || attachment.IsPlanFaceDown
                        || !ReferenceEquals(attachment.AttachedTo, host) || !DeckSearchFilter.Matches(filter, attachment)) continue;
                    value++;
                    break;
                }
            }
            return ValueEvalResult.Ok;
        }

        /// <summary>
        /// 【P3·F】"其上封印牌"计数（`计数:封印牌:自身`）：被封印在**该卡**上的牌数（JC109 每张封印牌 → 黑刀）。
        /// </summary>
        private static ValueEvalResult CountSealedOnSelf(string subject, in ValueContext ctx,
            out int value, out string reason)
        {
            value = 0;
            reason = null;
            var card = subject == "目标" ? (ctx.Target ?? ctx.Source) : ctx.Source;
            if (card == null) { reason = "来源卡为空，无法计数其上封印牌"; return ValueEvalResult.Fail; }
            value = card.SealedCards?.Count ?? 0;
            return ValueEvalResult.Ok;
        }

        /// <summary>
        /// 【WM081-3·2026-11-30】`计数:封印牌:本地区附属:&lt;名称&gt;`——
        /// **本地区**「名为该名称的**本方**附属」上封印着的牌数**之和**（多张同名附属累加）。
        ///
        /// 口径：
        ///  · 「本地区」和「本方」优先取效果记录的来源地区与控制者，封印数量仍在求值时按当前场面统计。
        ///  · 无快照的调用按来源当前地区与有效控制者取值，无参照地区时求值失败。
        ///  · `AttachedTo == null` 表示附属结附于地区，保持地区附属的筛选口径。
        ///  · 只数**正面**附属（暗藏者不提供任何统计，与全局口径一致）。
        /// </summary>
        private static ValueEvalResult CountSealedOnLocalAttachments(string name, in ValueContext ctx,
            out int value, out string reason)
        {
            value = 0;
            reason = null;
            var src = ctx.Source;
            if (src == null || ctx.ZoneManager == null)
            {
                reason = "缺少来源卡或区域管理，无法统计本地区附属上的封印牌";
                return ValueEvalResult.Fail;
            }
            string area = ctx.SourceAreaAtTrigger ?? src.ZoneDetailId;
            if (string.IsNullOrEmpty(area))
            {
                reason = "本次效果没有可参照的来源地区，无法统计附属的封印牌";
                return ValueEvalResult.Fail;
            }
            int controller = ctx.SourceControllerAtTrigger > 0 ? ctx.SourceControllerAtTrigger : src.EffectiveControllerId;
            int sum = 0;
            foreach (var c in ctx.ZoneManager.GetZoneCards(CardZone.AttachedZone, 0, area))
            {
                if (c == null || c.IsDying || c.IsCovert) continue;
                if (c.AttachedTo != null) continue;                       // 只算结附于**地区**的附属
                if (c.EffectiveControllerId != controller) continue;
                if (!string.Equals(c.PlayerTemplate?.CardName, name, System.StringComparison.Ordinal)) continue;
                sum += c.SealedCards?.Count ?? 0;
            }
            value = sum;
            return ValueEvalResult.Ok;
        }

        /// <summary>「某卡**身上**某标志的数量」（`计数:卡上标志:<标志名>:自身|目标[:死亡快照]`）。
        ///
        /// <para>`atDeath=true`（第 5 段写 `死亡快照`）时，**快照仍对应当前身份**就优先读快照
        /// （`DeathCounterVersion == VersionId`，与 `计数:死亡标志` 的判据同源）；否则读实时值。</para>
        ///
        /// <para>为什么需要"否则读实时值"：同一个效果在**两个时刻**求值 —— 激活门禁那一刻卡还在场
        /// （没有快照，必须读实时值，否则 X 恒 0 ⇒ 门禁判「动态值无法确定」⇒ 能力永远不可发动），
        /// 结算那一刻卡已被代价送进墓地（`Counters` 已 `ResetToBaseState` 清空，必须读快照）。
        /// 两条都走同一份数据位，卡文件不必为两个时刻写两套表达式。</para>
        ///
        /// <para>`atDeath=false`（缺省四段）＝只读实时值，既有写法逐字不变。</para>
        /// </summary>
        private static ValueEvalResult CountCardCounter(string marker, string subject, bool atDeath,
            in ValueContext ctx, out int value, out string reason)
        {
            value = 0;
            reason = null;
            if (subject == "己方秘社" || subject == "本方秘社" || subject == "对手秘社")
            {
                if (ctx.Source == null) { reason = "来源卡为空，无法判定秘社归属"; return ValueEvalResult.Fail; }
                if (ctx.ZoneManager == null) { reason = "ZoneManager 未注入，无法统计秘社卡上标志"; return ValueEvalResult.Fail; }
                int self = ctx.SourceControllerAtTrigger > 0 ? ctx.SourceControllerAtTrigger : ctx.Source.EffectiveControllerId;
                if (self <= 0) { reason = "来源卡控制者无效，无法定位秘社"; return ValueEvalResult.Fail; }
                int pid = subject == "对手秘社" ? (self == 1 ? 2 : 1) : self;
                var council = CouncilMarks.GetCouncil(ctx.ZoneManager, pid);
                if (council == null) return ValueEvalResult.Ok;
                value = council.Counters != null && council.Counters.TryGetValue(marker, out var cn) ? cn : 0;
                return ValueEvalResult.Ok;
            }
            var card = subject == "目标" ? ctx.Target : ctx.Source;
            if (card == null) { reason = $"『{subject}』卡为空，无法计数标志"; return ValueEvalResult.Fail; }
            if (atDeath
                && card.DeathCounterVersion == card.VersionId
                && card.CountersAtDeath != null
                && card.CountersAtDeath.TryGetValue(marker, out var atDeathValue))
            {
                value = atDeathValue;
                return ValueEvalResult.Ok;
            }
            value = card.Counters != null && card.Counters.TryGetValue(marker, out var n) ? n : 0;
            return ValueEvalResult.Ok;
        }

        private static ValueEvalResult CountAreaMark(string side, string areaName, in ValueContext ctx,
            out int value, out string reason)
        {
            value = 0;
            reason = null;
            if (ctx.Source == null) { reason = "来源卡为空，无法判定『自己/对手』"; return ValueEvalResult.Fail; }
            var areaManager = ctx.AreaManager;
            if (areaManager == null) { reason = "AreaManager 未注入，无法地区标志计数"; return ValueEvalResult.Fail; }

            string areaUid = areaName == "目标地区"
                ? (ctx.TargetAreaId ?? "")
                : (ctx.Source.ZoneDetailId ?? "");
            if (string.IsNullOrEmpty(areaUid)) { reason = $"『{areaName}』推不出地区 UID"; return ValueEvalResult.Fail; }

            int self = ctx.Source.ControllerId;
            int player = side == "对手" ? (self == 1 ? 2 : 1) : self;
            if (side != "对手" && side != "自己") { reason = $"未登记的阵营「{side}」（自己/对手）"; return ValueEvalResult.Fail; }
            value = areaManager.GetPowerMark(areaUid, player);
            return ValueEvalResult.Ok;
        }
    }
}
