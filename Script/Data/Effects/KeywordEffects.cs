using Godot;
using Godot.Collections;
using Script.Enums;

namespace Script.Data.Effects
{
    /// <summary>
    /// 单动作关键词效果库（KeywordEffects）。
    ///
    /// 将"机动""公开"等单动作关键词封装为可复用的工厂方法，供各卡脚本直接引用，
    /// 避免每张带相同关键词的卡都手写一遍重复结构，也便于统一语义与后续维护。
    ///
    /// 设计约定：
    ///  - 每个方法返回一个【新构造】的 EffectData（含其 TargetSpec / Actions 子对象），
    ///    调用方直接 EffectDataList.Add(KeywordEffects.Xxx()) 即可；
    ///  - 方法默认不带 EffectId（由调用方按"卡号_序号_关键词"规范补写），降低耦合；
    ///  - 后续若关键词语义演化（如"创伤袭击"作为整体动作），在此处新增对应方法，
    ///    而非在每张卡里解析两个关键词。
    /// </summary>
    public static class KeywordEffects
    {
        /// <summary>进场时强制放置护盾标志，标志的消费由公共目标规则处理。</summary>
        public static EffectData Shield(int amount) => new()
        {
            CardText = $"护盾{amount}",
            Timing = EffectTiming.EnterTrigger,
            Forced = true,
            Actions = new Array<EffectAction>
            {
                new() { Verb = ActionVerb.PlaceCounter, Args = new Array<string> { GameMarkers.Shield, amount.ToString(), "自身" } },
            },
            Duration = "瞬时",
        };

        /// <summary>
        /// 【P3·K13】"**触发类**关键词"→ 其触发形态的模板（供**运行期授予**的关键字参与触发收集）。
        ///
        /// 背景：卡面固有的关键词由卡脚本写进 `EffectDataList`，触发收集时自然扫到；
        /// 而**运行期授予**的关键字（如 JC024 授予【机动】、JC089 授予【威名】）没有对应的 EffectData，
        /// 收集阶段会漏掉它。`TriggerRegistry` 用本表在收集时**合成**该关键词的触发效果，
        /// 与卡面效果走同一条收集路径（生效区 / 暗藏模式 / 条件判定都照常）。
        ///
        /// 只登记"关键词本身就等价于一条触发效果"的词：
        ///  · `机动` → `ManeuverTrigger`（对抗前窗口，选择另一地区移动过去）；
        ///  · `威名` → `OnCombatWon`（战斗对抗获胜，在本地区放置一个势力标志）；
        ///  · `智谋` → `OnInvestigationWon`（调查对抗获胜，在本地区放置一个势力标志）；
        ///  · `声望` → `OnPowerCombatEnded`（**每次势力对抗结算完毕**，本地区声望角色较多的一方放置一个势力标志）。
        /// 不在表内的（`袭击` 由收集阶段的**按来源逐条独立收集**单独处理，见 `TriggerRegistry`）一律不经本通道，避免重复结算。
        ///
        /// 【2026-09 用户口径·声望改触发】**声望从"引擎级立即结算"改为"触发效果"**（与威名同款，走本表）：
        /// 用户口径原文："声望是触发效果……应为势力对抗结算后**触发**声望，参考威名（但是不需要势力对抗获胜，
        /// 只需要计算声望角色数量）"。故本表新增 `声望`，同时**删除**原先在势力对抗出口直接调用
        /// `RenownRule.ApplyIfMajority` 的立即结算路径（否则会各放一次 = 重复）。
        /// </summary>
        private static readonly System.Collections.Generic.Dictionary<string, EffectData> _triggerTemplates = new()
        {
            { "机动", Maneuver() },
            { "威名", WeiMing() },
            { "智谋", ZhiMou() },
            { "声望", Renown() },
            // 【传闻·2026-11-09】关键词「传闻」本身就是一条触发效果（见 `Famous()`）。
            // 与上面三条的唯一差别：它是**卡面固有**关键词，不要求卡脚本再写一条同名 EffectData
            // （模板带 `CollectOnInherentKeyword = true`，由 `TriggerRegistry` 的"固有关键词触发"通道收集）。
            { "传闻", Famous() },
        };

        /// <summary>见 <see cref="_triggerTemplates"/>：运行期授予的关键字 → 触发形态模板（只读遍历用）。</summary>
        public static System.Collections.Generic.Dictionary<string, EffectData> RuntimeTriggerTemplates()
            => _triggerTemplates;

        /// <summary>
        /// 机动（Maneuver）：对抗阶段开始时（ManeuverTrigger），选择另一地区并将角色移动过去。
        /// 对应卡文："机动（在对抗阶段开始时，你可以将该角色移动至另一个地区。）"
        /// 由 TurnManager 在对抗前 Emit(ManeuverTrigger) → TriggerRegistry 收为 ManeuverTrigger，
        /// 引擎推导目标地区（IsAreaTarget），由 EffectEngine.Instance.ExecuteVerb 的 Move 执行机动移动。
        /// </summary>
        /// <param name="forced">是否强制（默认 false，玩家可选）。</param>
        public static EffectData Maneuver(bool forced = false)
        {
            return new EffectData
            {
                Timing = EffectTiming.ManeuverTrigger,
                Forced = forced,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Area,
                    NeedsSelection = true
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.Move }
                },
                Duration = "瞬时",
                // 【2026-10·提示文字】选地区窗的提示由数据给出（不再硬编码在 UI 里）。
                Hint = "将移动至该地区",
                // 【2026-11·精确卡文】排序窗/堆叠区显示"这条触发是哪句卡文"：
                // 关键字的印刷卡文就是括注这一句，由模板统一给出（各卡不必重复填写）。
                CardText = "机动（在对抗阶段开始时，你可以将该角色移动至另一个地区。）",
                FaqNote = "玩家可选",
                // 结算前校验来源卡版本号未变：离场/翻面/进手牌/进墓地则跳过结算（争夺区→争夺区移动不影响）。
                RequireSourceVersionUnchanged = true
            };
        }

        /// <summary>
        /// 公开（Public）：手牌区常驻关键字"公开"，约束该卡在手牌时不可被派遣为暗藏者。
        /// 对应卡文："公开（该角色不能被秘密派遣为暗藏者）"
        /// 由 RegisterContinuous 按 HandZone 生效；ContinuousGrants 授予"公开"关键字。
        /// 运行期可通过 PlayerCardData.HasInherentKeyword("公开") 实际判定，
        /// 而非从文本判断——效果失效（授予被移除）时判定自然为 false。
        /// </summary>
        /// <param name="effectId">【2026-11-25】可选效果 ID。不传＝旧行为（导出为 `Effects/&lt;无ID&gt;#n`，
        /// 该节点因此无法按 `cardUid + nodePath` 单独登记受管／承诺）；需要单独验收的卡传自己的 ID。</param>
        public static EffectData Public(string effectId = null)
        {
            return new EffectData
            {
                EffectId = effectId,
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.HandZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：公开（不可用此卡进行派遣暗藏行动）",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "公开", Amount = 1 }
                }
            };
        }

        /// <summary>
        /// 不能被装备结附（CannotBeAttached）：静止/禁止效果（D19-⑤），角色在争夺区常驻生效。
        /// 对应卡文："不能被装备结附"。
        /// 与公开不同——这是规则约束（非关键字授予），挂在 CardInstance.StaticFlags，
        /// 由 RegisterPersistent 置位、离场/封印清位；附属结附结算处读取 HasStaticFlag 拒绝结附。
        /// </summary>
        public static EffectData CannotBeAttached()
        {
            return new EffectData
            {
                Timing = EffectTiming.Static,
                Scope = ZoneScope.AreaZone,
                Duration = "常驻",
                StaticEffects = new Array<StaticEffect>
                {
                    new StaticEffect { Kind = StaticKind.CannotBeAttached, Param = "" }
                }
            };
        }

        /// <summary>
        /// 袭击（Strike）：现身触发（UncoverTrigger）关键词——角色从暗藏者状态现身进场并进场成功后触发，
        /// 对【同一 AREASLOT 内】的某一角色造成 amount 点伤害。
        /// 对应卡文："袭击N（现身进场成功后，对同一地区的目标角色造成 N 点伤害）"。
        /// 触发链路：CardManager.RevealCard → TriggerEmitPoints.UncoverTrigger → 引擎收该卡 UncoverTrigger 效果
        ///           → 入堆叠 → 双方让过 → ResolveEffect，执行 DealDamage。
        /// 目标约束（由引擎自动保证，无需在工厂里手写过滤）：
        ///  - 仅同 AREASLOT：GetLocalZoneTargets 取来源卡所在 SLOT 下全部争夺区，天然限定"同一地区"；
        ///  - 仅角色、排除暗藏者与附属：TargetKind.Character 映射时过滤掉 Covert（暗藏者）与 Attachment（附属）。
        /// 现身触发自身限制（D40）保证只收集"巨型蝙蝠自身"的现身效果，不波及他人。
        /// 注意：DealDamage 执行器已在 EffectEngine.Instance.ExecuteVerb 落地（EffectEngine.Instance.cs:276）。
        /// </summary>
        /// <param name="amount">伤害点数（默认 1，即"袭击1"）。</param>
        public static EffectData Strike(int amount = 1)
        {
            return new EffectData
            {
                EffectId = "",   // 调用方按"卡号_序号_关键词"规范补写，如 "JC030_1_strike"
                Timing = EffectTiming.UncoverTrigger,
                IsStrike = true,          // 【K13】标记为"袭击"：收集阶段**每条来源各自成一个触发**（2026-11 修正：不再求和合并）
                StrikeAmount = amount,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,   // 仅角色：自动排除暗藏者(Covert)与附属(Attachment)
                    NeedsSelection = true,         // 需玩家指明同 AREASLOT 内的目标角色
                    CanTargetSelf = true,          // 袭击可指定自身为目标（JC030 现身袭击可打自己）
                    IsLocalZone = true             // 规则⑥：限定本地区（同 AREASLOT），结算前目标/来源移动地区即丢失
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { amount.ToString() } }
                },
                Duration = "瞬时",
                CardText = $"袭击{amount}（当该角色现身进场时，你可以令其对目标位于相同地区的角色造成{amount}点伤害。）",
                FaqNote = "现身进场成功后触发；仅能选择同一地区的敌方/友方角色目标，不包括附属与暗藏者。"
            };
        }

        /// <summary>
        /// 【WM024·2026-11-28】**「袭击 X」——点数由取值表达式在结算时算出**（动态袭击）。
        ///
        /// 与 <see cref="Strike"/> 的唯一差别：`Args[0]` 写占位符 `$X` 而不是字面量，
        /// 数值由 `ValueExpr`（`amountExpr`）求出。卡文出处：WM024 阿剌穆特杀手
        /// 「现身触发：**袭击X**，X等于敌方秘社上【暴露】标志的数量」。
        ///
        /// 为什么不复用 `StrikeExpression` 之外的路：
        ///  · `StrikeAmount` 是 `int`，写不出「按数量缩放」；`$X` 是引擎既有的动作参数占位符
        ///    （`SubstituteValueArgs` 在每条动作执行前替换），`DealDamage` 的 `Args[0]` 天然吃它。
        ///  · `StrikeAmount` 仍填 `fallbackAmount`：它只作**展示/叠加口径**用（收集与结算都不读它做门禁），
        ///    真正的点数一律以 `$X` 为准。
        ///
        /// ⚠ fail-closed 的两个落点（都沿用既有机制，不要另写）：
        ///  · **收集期**：`TriggerRegistry` 对带 `ValueExpr` 的效果调 `EvaluateDynamicValue`，
        ///    `Blocked`（求值失败，或 X=0 且未声明 `AllowZeroValue`）⇒ **整条不收集**（「袭击0」不发动）；
        ///    求值成功则**当场锁定**（写进 `StackEffectInstance.EventAmount`），见下方 S05 说明。
        ///  · **结算期**：`$X` 替换失败 ⇒ `DealDamage` 取不到整数，按 1 点兜底（`parsedDmg` 失败分支）。
        ///
        /// 【S05·2026-12-03】**X 在收集时锁定，结算期不再重算**。理由：现身触发是**一个完整效果**，
        /// 先按触发那一刻的 X 打这一下、再看这一下有没有打死声望角色（后半段的抓牌条件依赖前半段的结果）。
        /// 若结算期重算，响应窗口里对手把【暴露】从 2 降到 0 会让整次袭击变成"不发动"（玩家看到"袭击消失了"），
        /// 反向加暴露则凭空多打。锁定经 `EventAmount` 送到结算期（袭击不使用"事件携带数量"这个通道）。
        /// 锁定只发生在**触发收集**路径；直接 `ResolveEffect`（无事件上下文，`eventAmount = -1`）仍按表达式求值。
        /// </summary>
        /// <param name="amountExpr">取值表达式（语法同 `EffectValueResolver`），如 `计数:秘社标志:暴露:对手`。</param>
        /// <param name="fallbackAmount">`StrikeAmount` 的展示值（不参与求值）。</param>
        public static EffectData StrikeExpr(string amountExpr, int fallbackAmount = 1)
        {
            return new EffectData
            {
                EffectId = "",   // 调用方补写，如 "WM024_2_UncoverStrike"
                Timing = EffectTiming.UncoverTrigger,
                IsStrike = true,
                StrikeAmount = fallbackAmount,
                ValueExpr = amountExpr,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = true,
                    IsLocalZone = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { "$X" } },
                },
                Duration = "瞬时",
                CardText = "袭击X（现身进场成功后，对同一地区的目标角色造成X点伤害；X由该卡声明）",
                FaqNote = "动态袭击：X 在**收集（触发入栈）时**锁定、结算期不再重算；X=0 时该袭击不发动。"
            };
        }

        /// <summary>
        /// 【LC 批B4·2026-11-07】**「创伤袭击 N」** —— 与 <see cref="Strike"/> 完全同构，
        /// 唯一差别是**伤害类型改为创伤**：「袭击 1，但造成的是创伤而不是普通伤害」。
        ///
        /// 用户 2026-11-07 口径（原话）："**创伤袭击1代表这是一个造成创伤而不是普通伤害的袭击1**"。
        /// 这否掉了另一种读法（"袭击1 ＋ 额外1创伤"＝两段伤害）——那样会有 2 点效果量。
        ///
        /// 触发收集走的是 `IsStrike` / `StrikeAmount` 那套（现身进场时逐来源各自成一个触发），
        /// 只有 `DealDamage` 的第二个参数从缺省（伤害）变成 `"创伤"`。
        /// 现只有 LC002 程安国「黄雀」与 JZ010 伯劳两张卡使用。
        /// </summary>
        public static EffectData TraumaStrike(int amount = 1)
        {
            return new EffectData
            {
                EffectId = "",   // 调用方补写，如 "LC002_3_TraumaStrike1"
                Timing = EffectTiming.UncoverTrigger,
                IsStrike = true,
                StrikeAmount = amount,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    CanTargetSelf = true,
                    IsLocalZone = true,
                },
                Actions = new Array<EffectAction>
                {
                    // ⚠ 与 `Strike` 的唯一差别：第二参数 `"创伤"`
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { amount.ToString(), "创伤" } },
                },
                Duration = "瞬时",
                CardText = $"创伤袭击{amount}（当该角色现身进场时，你可以令其对目标位于相同地区的角色造成{amount}点创伤。）",
                FaqNote = "与「袭击N」同构，区别只在**造成的是创伤**而不是伤害；创伤不受「防止伤害」类效果拦截。",
            };
        }

        /// <summary>
        /// 【K13】以既有"袭击"效果为模板，生成一个**伤害＝amount** 的袭击效果。
        /// ⚠ **2026-11 修正后收集路径不再调用本方法**：袭击已改为"**每个来源各自独立触发**"
        /// （卡面自带逐条收集、运行期授予按 `GrantedStrikeAmounts` 逐条合成），不再求和合并。
        /// 本方法仅为兼容/测试保留；新代码请直接用 `Strike(amount)`。
        /// </summary>
        public static EffectData StrikeWithAmount(EffectData template, int amount)
        {
            var prototype = template ?? Strike(1);
            return new EffectData
            {
                EffectId = (string.IsNullOrEmpty(prototype.EffectId) ? "袭击" : prototype.EffectId) + "_merged",
                Timing = EffectTiming.UncoverTrigger,
                IsStrike = true,
                StrikeAmount = amount,
                Condition = prototype.Condition ?? new EffectCondition { Predicate = "Always" },
                Target = prototype.Target,
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.DealDamage, Args = new Array<string> { amount.ToString() } },
                },
                Duration = string.IsNullOrEmpty(prototype.Duration) ? "瞬时" : prototype.Duration,
                Scope = prototype.Scope,
                TriggerCovertMode = prototype.TriggerCovertMode,
                RequireSourceVersionUnchanged = prototype.RequireSourceVersionUnchanged,
                FaqNote = $"袭击{amount}（由卡面自带袭击与运行期授予的袭击**叠加**合并而来）",
            };
        }

        /// <summary>
        /// 威名（WeiMing）：战斗对抗获胜触发关键词——当本卡控制者赢得一场战斗对抗（Strength 类型）后，
        /// 在【本地区】（威名卡当前所在地区，= source.ZoneDetailId）放置一个本方势力标志。
        /// 对应卡文："威名（当你在一场战斗中获胜时，在该地区放置一个势力标记。）"
        /// 【2026-10 用户口径】**横置的角色不提供其词条 ⇒ 本卡须未横置才触发**（`RequireSourceUntapped`，与声望同办）。
        /// 触发链路：CombatManager.ResolveWinner（战斗类型）→ TriggerEmitPoints.OnCombatWon 广播
        ///           → TriggerRegistry 收为 OnCombatWon（按"在场威名卡"各自注入 source）
        ///           → 条件 WinnerIsSelfInSameArea 判定：
        ///                 ① 本卡控制者 == 战斗获胜方（WinnerIsSelf）；
        ///                 ② 本卡所在地区 == 战斗获胜地区（WinnerInSameArea，Y 方案：跨地区卡收集阶段即不入栈）
        ///           → 入堆叠（排序窗口）→ 双方让过 → ResolveEffect，执行 PlaceToken(势力标志,1,威名)。
        /// 去重（广播窗口）：同一控制者在同一地区、**单次战斗对抗（一次 `OnCombatWon` 广播）内只放 1 枚**
        /// （`TriggerEmitPoints.OnCombatWon` 广播前 `BeginPlacementDedupWindow(PlacementDedupTags.WeiMing)`
        /// 清该标签的桶；`EffectEngine.PlaceToken` 按桶查重）。
        /// 非强制触发（Forced=false，对应卡文"可以"/"当…时"可选结算）；放置落点取 source.ZoneDetailId（与 JC035 同款）。
        /// </summary>
        public static EffectData WeiMing()
        {
            return new EffectData
            {
                EffectId = "",   // 调用方按"卡号_序号_关键词"规范补写，如 "JC018_2_WeiMing"
                Timing = EffectTiming.OnCombatWon,
                // 复合谓词：WinnerIsSelf(控制者==胜者) ∧ WinnerInSameArea(本地区==获胜地区)。
                // 仅 WinnerInSameArea 会让"敌方在本卡地区获胜"误触发，故需复合。
                Condition = new EffectCondition { Predicate = "WinnerIsSelfInSameArea" },
                Target = new TargetSpec
                {
                    // 无显式目标：PlaceToken 落点取 source.ZoneDetailId（威名卡所在地区），
                    // 与 JC035 的附属结附地区落点同源，由引擎自动绑定来源卡所在地区。
                    Kind = TargetKind.None,
                    NeedsSelection = false
                },
                Actions = new Array<EffectAction>
                {
                    // Args[0]=势力标志类型；Args[1]=数量；Args[2]=去重标签（`PlacementDedupTags.WeiMing`；
                    // 非空即启用去重 ⇒ 单次战斗对抗内每控制者每地区只放 1 枚）。
                    new EffectAction { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "势力标志", "1", PlacementDedupTags.WeiMing } }
                },
                Forced = false,  // 非强制触发（威名=可选结算）
                Duration = "瞬时",
                // 【2026-11·精确卡文】威名的印刷卡文（各卡不必重复填写）。
                CardText = "威名：当你在一场战斗中获胜时，在该地区放置一个势力标志。",
                // 【2026-10 用户口径】横置的角色不提供其词条 ⇒ 威名须**未横置**才触发（与声望同办）。
                RequireSourceUntapped = true,
                FaqNote = "战斗对抗获胜后在本地区放置一个势力标志；同一控制者同一地区单次战斗只放 1 枚（广播窗口去重）；未横置才触发；非强制。"
            };
        }

        /// <summary>
        /// 智谋（ZhiMou）：调查对抗获胜触发关键词——完全对齐 <see cref="WeiMing"/>，
        /// 仅前提改为赢得一场调查对抗（Investigation 类型）后，在【本地区】（智谋卡当前所在地区，= source.ZoneDetailId）
        /// 放置一个本方势力标志。
        /// 对应用户裁定：与威名同口径——横置角色不能触发（`RequireSourceUntapped`）、非强制（`Forced=false`）、
        /// 同一控制者同一地区单次调查对抗内只放 1 枚（`PlacementDedupTags.ZhiMou` 广播窗口去重）。
        /// </summary>
        public static EffectData ZhiMou()
        {
            return new EffectData
            {
                EffectId = "",   // 调用方按"卡号_序号_关键词"规范补写，如 "BH001_1b_ZhiMou"
                Timing = EffectTiming.OnInvestigationWon,
                Condition = new EffectCondition { Predicate = "WinnerIsSelfInSameArea" },
                Target = new TargetSpec
                {
                    Kind = TargetKind.None,
                    NeedsSelection = false
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "势力标志", "1", PlacementDedupTags.ZhiMou } }
                },
                Forced = false,
                Duration = "瞬时",
                CardText = "智谋：当你在一场调查对抗中获胜时，在该地区放置一个势力标志。",
                RequireSourceUntapped = true,
                FaqNote = "调查对抗获胜后在本地区放置一个势力标志；同一控制者同一地区单次调查对抗只放 1 枚（广播窗口去重）；未横置才触发；非强制。"
            };
        }

        // ==================== 【P3】词条规则（2026-09 用户给出完整规则文本） ====================

        /// <summary>
        /// 【P3】隐匿（Stealth）= 持续关键字：**该角色不能从手牌付费正面打出到争夺区**。
        /// 用户规则：仅限制"从手牌付费正面打出到争夺区"这一种方式；其他进入争夺区的方式（秘密派遣、效果放置…）不受限制。
        /// 实现：授予 `Keyword="隐匿"`；`TurnManager.PlayCard` 与 `PlayerCardData.HasInherentKeyword` 双向判定
        /// （印在卡面上的隐匿走"模板固有"，运行期授予的走 `HasKeyword`）。
        /// </summary>
        public static EffectData Stealth()
        {
            return new EffectData
            {
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.HandZone,   // 手牌期即需生效（打出门禁发生在手牌）
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：隐匿（不能从手牌付费正面打出到争夺区）",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "隐匿", Amount = 1 }
                }
            };
        }

        /// <summary>
        /// 【P3】撤回（Withdraw）= 持续关键字：**一个地区被赢取时，拥有撤回能力的卡回到 OWNER 手牌，而不是牌库底**。
        /// 实现：授予 `Keyword="撤回"`；由 `AreaManager.ResolveAreaWon` 的"步骤3 区内卡归位"分支消费
        /// （带撤回的顶层卡、以及带撤回的附属卡，都改走 `返回手牌`）。
        /// </summary>
        public static EffectData Withdraw()
        {
            return new EffectData
            {
                Timing = EffectTiming.Continuous,
                // 【XQ 批C·2026-10-31 修复】原先写死 `Scope = ZoneScope.AreaZone`，于是**结附类**的撤回全部失效：
                // 附属的实际区域是 `AttachedZone`（结附角色/秘社）或 `AttachedZone` 且 `AttachedTo == null`
                //（结附地区，由 `ZoneManager.AttachAndRegister(card, null, areaUid)` 放进去），
                // `ScopeMatchesZone(AreaZone, AttachedZone) == false` ⇒ 持续效果不登记 ⇒ 关键词没授上
                // ⇒ `AreaManager.HasWithdraw` 恒 false，赢取地区时被当普通卡送回牌库底（JC116 同理，一直没被发现）。
                // 改为不声明（`Specified`）⇒ 走 `GetDefaultScope`：**附属 → AttachTarget、角色 → AreaZone**，
                // 两类撤回卡各自落在自己的实际区域上，行为对角色卡完全不变。
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：撤回（地区被赢取时回 OWNER 手牌而非牌库底）",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "撤回", Amount = 1 }
                }
            };
        }

        /// <summary>
        /// 【P3】非资产（NonAsset）= 持续关键字：**拥有非资产效果的卡不能被用于【建立资产】基础行动**。
        /// 例外：可以通过其他效果变为资产（形态转换为"成为资产"不在本词条范围内）。
        /// 实现：授予 `Keyword="非资产"`；由 `TurnManager.EstablishAsset` 的门禁消费。
        /// </summary>
        public static EffectData NonAsset()
        {
            return new EffectData
            {
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.HandZone,   // 手牌期即需生效（建立资产是手牌 → 资产区的行动）
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：非资产（不能用于建立资产基础行动）",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "非资产", Amount = 1 }
                }
            };
        }

        /// <summary>
        /// 【P3】屏障（Barrier）= 持续关键字：**不能被敌方卡牌或能力指定为目标**。
        /// 用户补充：一张卡若先被效果/卡牌指定为目标、之后才获得屏障，则结算时视为目标不合法
        /// （由 `TargetValidity.Check` 的结算复检天然覆盖）。
        /// 实现：授予 `Keyword="屏障"`（或实例标记 `HasGuard`）；判定收口在 `TargetValidity` 一处，
        /// 取目标阶段（`CardManager.MatchesRule/MatchesSpec`）与结算复检（`TargetValidity.Check`）共用同一实现。
        /// </summary>
        public static EffectData Barrier()
        {
            return new EffectData
            {
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：屏障（不能被敌方卡牌或能力指定为目标）",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "屏障", Amount = 1 }
                }
            };
        }

        /// <summary>
        /// 【JZ 批C1·2026-11-10】**迟缓**＝持续关键字：**该角色横置进场**（卡面括注就是这个意思，
        /// 见 JZ049「迟缓（该角色横置进场）」、TK001 行尸、WM011、BQ099）。
        ///
        /// 触发点唯一收口＝`ZoneManager.MoveToArea`（**唯一进场出口**，覆盖打出/现身/效果置入/衍生物生成），
        /// 判定在 `SlowKeywordRule.ShouldEnterTapped`：模板固有（`HasInherentKeyword`）∪ 运行期授予（`HasKeyword`）。
        /// 时机＝`FireMoved` **之后**、`EnterTrigger` **之前**：
        ///  · 之后：这一步才会重算光环（`OnPostMove → ReevaluateAuras`），否则 JZ017②那种
        ///    "光环给本地区【死】角色授予迟缓"在本卡进场那一帧还没授上，等于永远不生效；
        ///  · 之前：进场触发看到的状态必须已经是"横置"（卡文括注的就是进场状态）。
        /// 争夺区→争夺区的机动**不重新横置**（不是进场，`fromZone == AreaZone` 不进该分支）。
        /// 只对**角色**生效：附属/地区没有"横置"语义。
        /// </summary>
        public static EffectData Slow()
        {
            return new EffectData
            {
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：迟缓（该角色横置进场）",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = Script.Manager.SlowKeywordRule.Keyword, Amount = 1 }
                }
            };
        }

        /// <summary>
        /// 【LC 批B4·2026-11-08】**混乱**＝持续关键字：具有混乱的角色**进入地区时随机决定落点**。
        ///
        /// 用户 2026-11-07 口径：「不论有没有选择目标地区，还是现身触发，还是通过别的卡置入地区，
        /// 都随机进入地区（**还是有概率随机进入原本的地区**）」。
        /// 判定收口＝`ConfusionEntryRule`（在 `ZoneManager.MoveToArea` 这个**唯一进场出口**调用）；
        /// 本方法只负责把关键字挂到卡上，**不重复实现规则**。
        ///
        /// ⚠ 进场那一帧 `RegisterPersistent` 还没跑，故 `ConfusionEntryRule.HasConfusion` 必须同时读
        ///    `PlayerCardData.HasInherentKeyword`（模板层）——本效果正是模板层的声明来源。
        /// </summary>
        public static EffectData Confusion()
        {
            return new EffectData
            {
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "混乱（进入地区时随机决定进入哪个地区）",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "混乱", Amount = 1 }
                },
                CardText = "混乱（该角色进入地区时，随机决定其进入哪个地区；有概率仍是原本的地区）。",
                FaqNote = "持续效果；覆盖所有进场路径（打出选地区 / 现身 / 其它卡置入）；"
                        + "不能随机进入戒严地区；因混乱进入仅有自身单独存在的地区须消灭自身。",
            };
        }

        /// <summary>
        /// 【P3】杀伤 N（Kill）= 持续属性：**参与战斗对抗并获胜时，该次战斗对抗造成的可分配伤害 +N**；多个杀伤角色可累加。
        /// 实现：授予 `Attribute="杀伤"` 计 N（属性通道随快照投影，客户端/服务端同解）；
        /// `CombatManager` 在战斗对抗结算时把获胜方**本地区参与战斗的角色**的杀伤值求和，加到可分配伤害上。
        /// </summary>
        /// <param name="amount">杀伤点数（卡文"杀伤1"/"杀伤2"）。</param>
        public static EffectData Kill(int amount = 1)
        {
            return new EffectData
            {
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = $"关键字：杀伤{amount}（参与战斗对抗并获胜时，可分配伤害 +{amount}）",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "杀伤", Amount = amount }
                }
            };
        }

        /// <summary>
        /// 【LC·2026-11-07】创伤 N（Trauma）= 持续属性：**参与战斗对抗并获胜时，可把最多 N 点战斗伤害改为创伤**；
        /// 一个地区内多个创伤角色**数值叠加**（用户口径）。
        ///
        /// 实现：沿用「杀伤 N」同一条属性通道 —— 授予 `Attribute="创伤"` 计 N（随快照投影，客户端/服务端同解）；
        /// `CombatManager` 在战斗对抗结算时把获胜方**本地区参与战斗的角色**的创伤值求和，
        /// 作为"本次可转换创伤上限"随战斗对抗窗口下发（`ChoiceRequest.TraumaCapacity`），
        /// 由玩家在窗口里用 `-/＋` 把伤害划转成创伤（守恒与置灰判据见 `TraumaAllocationRule`）。
        ///
        /// ⚠ 与「杀伤 N」的差别：杀伤是**增加**可分配总点数，创伤是从**已有的**总点数里**划转**
        /// （创伤可分配 + 伤害可分配 = 获胜总点数，见《原语需求-LC》§七 7.1）。
        /// ⚠ 创伤**不是伤害**（规则书 §13.1）：永久保留、与伤害**并计**死亡判定、不被"防止伤害"拦截
        /// ⇒ 落地走 `DealDamageToInstance(..., isTrauma: true)`，与普通伤害分流。
        /// </summary>
        /// <param name="amount">创伤点数（卡文"创伤1"/"创伤3"）。</param>
        public static EffectData Trauma(int amount = 1)
        {
            return new EffectData
            {
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = $"关键字：创伤{amount}（参与战斗对抗并获胜时，可把最多 {amount} 点战斗伤害改为创伤）",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "创伤", Amount = amount }
                }
            };
        }

        /// <summary>
        /// 【LC·2026-11-07】护卫 N（Guard）= 持续属性：**对手分配战斗伤害时，必须先给本卡分满 N 点伤害，
        /// 才能把伤害分给其他卡**；一地区多个护卫卡 ⇒ 每个都填满各自 N 点。
        ///
        /// 用户 2026-11-07 逐条拍板（原文见《原语需求-LC》§二「护卫 N」行）：
        ///  · **只约束「伤害」**——创伤可以无视护卫分配；
        ///  · **横置也生效**（只要在争夺区就拦），与 `KillBonus`/`TraumaCapacity` 的"未横置＝参与战斗"口径**不同**；
        ///  · **不互锁**：护卫卡自己永远可以收伤害（见 `GuardAllocationRule`），
        ///    且只有"合法承伤目标"才进判据集合（不能承伤的护卫不进，否则真的锁死——典型是
        ///    `XG044 街垒`：`Defense=-1` ⇒ `HasDefense=false` ⇒ 现在根本不在候选里，
    ///    它的「可视同角色般被分配战斗伤害」属于该卡自己的持续效果，**不是**护卫的通用语义）。
        ///
        /// 实现：与「杀伤 N」「创伤 N」同一条**属性通道**（`Attribute="护卫"`）——
        /// `CombatManager.GuardNeeds` 在开窗时按"败方在该地区的合法承伤目标"逐卡读这个属性，
        /// 与 `OptionUids` 同序下发给窗口（`ChoiceRequest.GuardAmounts`），
        /// 判据一律走 `GuardAllocationRule`（UI 灰按钮 + 服务端整批复检）。
        /// </summary>
        /// <param name="amount">护卫点数（卡文"护卫1"/"护卫2"）。</param>
        public static EffectData Guard(int amount = 1)
        {
            return new EffectData
            {
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = $"关键字：护卫{amount}（对手分配战斗伤害时，须先给本卡分满 {amount} 点）",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Attribute", Value = "护卫", Amount = amount }
                }
            };
        }

        /// <summary>
        /// 【P3】声望（Renown）= 触发效果（用户 2026-09 规则文本，**第二轮口径**）：
        /// **每次势力对抗结算完毕**（含平局/败方；JC067「本地区额外进行一次势力对抗」追加的那次**同样触发**），
        /// 由该地区中**拥有较多声望角色的一方**触发，给该地区添加一个势力标志；
        /// **同一次势力对抗内多个声望角色也只添加 1 枚**（广播窗口去重，与威名同款）；
        /// **不依赖势力对抗获胜**（平局/败方只要声望角色更多就触发）。
        /// 实现：`Timing = OnPowerCombatEnded`（触发点＝`TurnManager` 每次势力对抗结算完毕广播）
        ///       ＋ 条件谓词 `RenownMajorityInSameArea`（该卡控制者在该地区的声望角色数 **严格多于** 对手，
        ///         且**来源卡就在该对抗地区内**——地区级规则）
        ///       ＋ `PlaceToken{势力标志,1,<see cref="PlacementDedupTags.Renown"/>}`。
        /// 口径（2026-10 用户口径）：**必须未横置**（横置的角色不提供其词条 ⇒ 既不计数也不触发；`RequireSourceUntapped`
        /// ＋ `RenownRule.CountRenownCharacters` 跳过横置者）、**不要求参与该次对抗**，只要在该地区即可；双方相等/均为 0 → 不触发。
        /// 注：卡面原文"一个地区的所有对抗结束后…未横置…"被本口径覆盖（用户 2026-09 第二轮口径优先）。
        /// </summary>
        public static EffectData Renown()
        {
            return new EffectData
            {
                EffectId = "",   // 调用方按"卡号_序号_词缀"规范补写
                Timing = EffectTiming.OnPowerCombatEnded,
                Condition = new EffectCondition { Predicate = "RenownMajorityInSameArea" },   // 【BUG 修复】必须"来源在该对抗地区内"（地区级规则）
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    // Args[2]=去重标签（`PlacementDedupTags.Renown`；非空即启用去重 ⇒ 单次势力对抗内只放 1 枚）
                    new EffectAction { Verb = ActionVerb.PlaceToken, Args = new Array<string> { "势力标志", "1", PlacementDedupTags.Renown } }
                },
                Forced = false,   // "由拥有较多声望角色的一方触发"——非强制（可放弃）
                Duration = "瞬时",
                // 【2026-11·精确卡文】声望的印刷卡文（各卡不必重复填写）。
                CardText = "声望（当一个地区的所有对抗结束后，在该地区上若你比对手操控更多未横置的声望角色，"
                         + "则你可以在该地区额外放置一个本方势力标志。）",
                // 【2026-10 用户口径】横置的角色不提供其词条 ⇒ 声望须**未横置**才触发（计数同样不含横置者）。
                RequireSourceUntapped = true,
                FaqNote = "每次势力对抗结束后，本地区声望角色较多的一方放置一个势力标志（多个声望只放一个；只计未横置的声望角色）。"
            };
        }

        /// <summary>
        /// 【传闻·2026-11-09 用户口径】关键词「传闻」的**触发形态**：
        /// 「触发效果：带传闻的卡**被效果从手牌或卡组丢弃进墓地**时触发，以场上一个角色为目标，
        ///   墓地这张卡封印到该角色身上。」
        ///
        /// 实现要点（三条都是刻意的）：
        ///  · 时机＝`OnEnterGraveyard`（触点 `ZoneManager.MoveToGraveyard` ＝进墓地唯一出口）⇒ 消灭/弃置/磨牌全覆盖；
        ///  · **来源区门禁**＝`EnterGraveyardFromZones = "手牌,牌库"`：触发那一刻卡已在墓地，
        ///    只有 `TriggerContext.PreviousZone` 才能区分"从手牌/牌库丢的"。
        ///    场上角色死亡、神器被消灭等"不进墓地就不该发"的路径天然被这条排除；
        ///  · 主体＝`Seal{"自身","目标"}`：把**墓地里的这张牌自己**取出并封印到所选角色上
        ///    （`SealAndReport` → `SealCard` → `MoveToSealedZone`，内部 `RemoveFromAllZones` 会把它移出墓地）。
        ///
        /// `Forced = false`：卡文只写"触发"，没有"强制/必须"——按 2026-11-09 定的模态口径，
        /// 只写"触发："的效果可以在排序窗放弃（十问 §三-3）。
        /// `AllAreas = true`：「场上一个角色」不限本地区（与 JC105 同款口径）。
        /// </summary>
        public static EffectData Famous()
        {
            return new EffectData
            {
                EffectId = "",   // 调用方按"卡号_序号_关键词"规范补写（关键词合成通道会自动覆盖）
                Timing = EffectTiming.OnEnterGraveyard,
                Scope = ZoneScope.Graveyard,       // 卡已在墓地，必须显式声明生效区（否则被"效果只在场上"红线拦掉）
                CollectOnInherentKeyword = true,   // 卡面固有该关键词即生效，不要求卡脚本另写一条
                EnterGraveyardFromZones = "手牌,牌库",
                Forced = false,
                Target = new TargetSpec
                {
                    Kind = TargetKind.Character,
                    NeedsSelection = true,
                    AllAreas = true,
                },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.Seal,
                        Args = new Array<string> { "自身", "目标" },
                    },
                },
                Duration = "瞬时",
                Hint = "将此牌封印在该角色上",
                CardText = "传闻（当此牌被从手牌或牌库置入墓地时，将此牌封印在目标角色上。）",
                // 结算时来源卡必须仍在"触发时的那个状态"（还在墓地）——被别的效果先挪走就不再封印。
                RequireSourceVersionUnchanged = true,
                FaqNote = "用户 2026-11-09 口径：触发效果；被效果从手牌/卡组置入墓地时触发，"
                        + "以场上一名角色为目标，墓地这张牌封印到该角色身上。",
            };
        }

        /// <summary>
        /// 【P4】声望的**关键字形式**（只授予 `Keyword="声望"`，不挂卡级触发）。
        ///
        /// 【2026-09 用户口径·声望改触发】**规则本体已改为触发效果**（与威名同款，见 `Renown()`）：
        /// 该触发由 `_triggerTemplates` 按关键字 `声望` **合成**（`TriggerRegistry` 收集时），
        /// 或由卡面显式声明的 `Renown()` 条目收集；**不再**有引擎级"立即结算"。
        /// 因此卡面印"声望"时，应同时：
        ///  · 用本方法宣告关键字（供计数 `RenownRule.CountRenownCharacters` 与其他"声望角色"规则使用）；
        ///  · 显式添加 `Renown()` 触发条目（卡面固有关键字不会被 `_triggerTemplates` 通道重复合成，
        ///    见 `TriggerRegistry` 的 `tmpl.HasInherentKeyword` 跳过）。
        /// </summary>
        public static EffectData RenownKeyword()
        {
            return new EffectData
            {
                EffectId = "",   // 调用方按"卡号_序号_关键词"规范补写
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：声望（势力对抗结束后，本地区声望角色较多的一方 +1 势力标志）",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "声望", Amount = 1 }
                }
            };
        }

        /// <summary>
        /// 【P4】领袖（Leader）= 持续关键字 + **规则级唯一性约束**（用户 2026-09 规则文本）：
        /// **同一控制者在场上至多 1 个拥有【领袖】的角色**；一个领袖进场后若超限，**立刻**由该控制者
        /// 选一个（含刚进场的那个）**牺牲**——该牺牲是规则性结算，**不入堆叠**、不可响应；
        /// **进场触发照常生效**（进场触发在进场时已收集入堆叠，不因规则牺牲而撤销）。
        /// 实现：授予 `Keyword="领袖"`；由 `LeaderRule.EnforceOnEntry` 在进场触点
        /// （`ZoneManager.MoveToArea` → `OnCardEnteredArea`）消费；决策路径见 `LeaderRule`。
        /// </summary>
        public static EffectData Leader()
        {
            return new EffectData
            {
                EffectId = "",   // 调用方按"卡号_序号_关键词"规范补写
                Timing = EffectTiming.Continuous,
                Scope = ZoneScope.AreaZone,
                ContinuousPrereq = "常驻",
                ContinuousEffect = "关键字：领袖（同一控制者在场上至多 1 个领袖；超限立刻选一个牺牲）",
                Duration = "常驻",
                ContinuousGrants = new Array<EffectGrant>
                {
                    new EffectGrant { Kind = "Keyword", Value = "领袖", Amount = 1 }
                }
            };
        }

        /// <summary>
        /// 【P3】XX标志X（如"时间标志1""锁定标志1""哲人石标志1"）= **强制进场触发**：
        /// 卡片进场后触发，给触发这个效果的卡**本身**添加 X 个 XX 标志。
        /// 实现：`EnterTrigger` + `Forced=true` + `PlaceCounter{标志名, X, "自身"}`；
        /// 经 `CardManager.AddCounter` 收口（广播 `OnMarkerPlaced`）。
        /// </summary>
        /// <param name="markerName">标志名（如"时间标志"）。</param>
        /// <param name="amount">数量 X。</param>
        /// <param name="effectId">【2026-11-25】可选效果 ID；不传＝旧行为（导出为 `Effects/&lt;无ID&gt;#n`）。</param>
        public static EffectData Marker(string markerName, int amount = 1, string effectId = null)
        {
            return new EffectData
            {
                EffectId = effectId,
                Timing = EffectTiming.EnterTrigger,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.PlaceCounter,
                        Args = new Array<string> { markerName, amount.ToString(), "自身" }
                    }
                },
                Forced = true,   // "强制进场触发"
                Duration = "瞬时",
                // 【2026-11·精确卡文】"时间标志N"这类关键字的印刷写法就是一个词条本身，
                // 直接在排序窗里照抄词条对玩家没有信息量 ⇒ 写成"进场时实际发生了什么"。
                CardText = $"进场强制触发：放置 {amount} 个{markerName}。",
                FaqNote = $"进场后强制给本卡放置 {amount} 个{markerName}。"
            };
        }

        /// <summary>
        /// 【神秘学博弈·规则书 §12.7】命名手牌行动能力：
        /// 对应卡文「神秘学博弈N。（手牌行动N，从你手中弃掉此牌：进行一次隐秘对抗。）」
        /// 以及额外代价变体（如 BH040「神秘学博弈·牺牲一个角色（手牌行动，牺牲一个角色，从你手中弃掉此牌：进行一次隐秘对抗。）」）。
        ///
        /// 规则口径（严格对齐全部 13 张 `.tres` 原文与《第12章 隐秘对抗》§12.7）：
        ///  · `神秘学博弈N` 的 N 为手牌行动费用（`Cost = cost`），不附带隐秘对抗展示牌加成；
        ///  · 如未来某卡明确写出展示牌加成，可通过 <paramref name="shownBonus"/> 声明（默认 0，严格绑定本次对抗参数，绝不经时效栈泄漏至后续对抗）；
        ///  · 代价（费用 / 额外牺牲代价 / `ActivateCondition = "弃置本卡"`）均在入堆叠前支付，弃自身走 `TurnManager.DiscardCards(..., byEffect: false)` 移墓并广播 `OnDiscard`；
        ///  · 适用于角色、事务、附属全部手牌卡型（`Scope = ZoneScope.HandZone` ＋ `Timing = CharacterActivated`）。
        /// </summary>
        public static EffectData MysticGambit(int cost = 2, string effectId = "",
            SacrificeCostSpec sacrificeCost = null, string cardText = null, string faqNote = null,
            int shownBonus = 0)
        {
            var duelArgs = new Array<string>();
            if (shownBonus != 0)
                duelArgs.Add($"加成|自己||{(shownBonus > 0 ? "+" : "")}{shownBonus}");

            string defaultCardText = sacrificeCost != null
                ? "神秘学博弈·牺牲一个角色（手牌行动，牺牲一个角色，从你手中弃掉此牌：进行一次隐秘对抗。）"
                : $"神秘学博弈{cost}。（手牌行动{cost}，从你手中弃掉此牌：进行一次隐秘对抗。）";
            string defaultFaqNote = sacrificeCost != null
                ? "手牌行动：牺牲一个本方正面角色并从手牌弃置本卡作为代价（入栈前付清，广播 OnDiscard），随后进行一次隐秘对抗。"
                : $"手牌行动{cost}：支付 {cost} 费并从手牌弃置本卡作为代价（入栈前付清，广播 OnDiscard），随后进行一次隐秘对抗。";

            return new EffectData
            {
                EffectId = effectId ?? "",
                Timing = EffectTiming.CharacterActivated,
                Scope = ZoneScope.HandZone,
                ActivateWindow = "行动",
                ActivateCondition = "弃置本卡",
                Cost = cost,
                SacrificeCost = sacrificeCost,
                Forced = false,
                RequireSourceVersionUnchanged = false,
                Condition = new EffectCondition { Predicate = "Always" },
                Target = new TargetSpec { Kind = TargetKind.None, NeedsSelection = false },
                Actions = new Array<EffectAction>
                {
                    new EffectAction
                    {
                        Verb = ActionVerb.SecretDuel,
                        Args = duelArgs,
                    },
                },
                Duration = "瞬时",
                CardText = string.IsNullOrEmpty(cardText) ? defaultCardText : cardText,
                FaqNote = string.IsNullOrEmpty(faqNote) ? defaultFaqNote : faqNote,
            };
        }
    }
}
